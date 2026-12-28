using AchievementHelper.Localization;
using AchievementHelper.Services;
using AchievementHelper.Services.Platform;
using AchievementHelper.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace AchievementHelper;

/// <summary>
/// The window that floats over the game: always on top, movable, resizable, foldable and see-through.
/// It never touches the game: it is a normal window, so it works over windowed and borderless games only.
/// </summary>
public sealed partial class OverlayWindow : Window
{
    private const int ToggleHotkeyId = 1;
    private const int ClickThroughHotkeyId = 2;

    private readonly MainViewModel _viewModel;
    private readonly PlatformServices _platform;
    private readonly DispatcherTimer _followTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(800) };
    private ActiveGameTracker? _tracker;
    private bool _isCheckingForeground;
    private bool _isPlacing;
    private bool _allowClose;

    public OverlayWindow(MainViewModel viewModel, PlatformServices platform)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _platform = platform;
        DataContext = viewModel;
        WindowStartupLocation = WindowStartupLocation.Manual;

        DragBar.PointerPressed += (_, e) =>
        {
            if (!_viewModel.IsOverlayLocked && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                BeginMoveDrag(e);
        };
        ResizeGrip.PointerPressed += (_, e) =>
        {
            if (!_viewModel.IsOverlayLocked && !_viewModel.IsOverlayFolded && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                BeginResizeDrag(WindowEdge.SouthEast, e);
        };
        PositionChanged += (_, _) => ScheduleGeometrySave();

        _followTimer.Tick += async (_, _) => await FollowForegroundGameAsync();
        _saveTimer.Tick += (_, _) => SaveGeometryNow();
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        viewModel.OverlayLayoutResetRequested += OnOverlayLayoutReset;
        viewModel.OverlayHotkeysChanged += RegisterHotkeys;
        RegisterHotkeys();
    }

    /// <summary>Releases the shortcuts and really closes the window. Closing it by hand only hides it.</summary>
    public void Shutdown()
    {
        _followTimer.Stop();
        _saveTimer.Stop();
        _platform.Overlay.UnregisterAll(IntPtr.Zero);
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.OverlayLayoutResetRequested -= OnOverlayLayoutReset;
        _viewModel.OverlayHotkeysChanged -= RegisterHotkeys;
        _allowClose = true;
        Close();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            _viewModel.IsOverlayVisible = false;
        }

        base.OnClosing(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ClientSizeProperty)
            ScheduleGeometrySave();
    }

    private void OnOverlayLayoutReset()
    {
        if (IsVisible)
            Place();
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.IsOverlayVisible):
                if (_viewModel.IsOverlayVisible)
                    ShowOverlay();
                else
                    HideOverlay();
                break;
            case nameof(MainViewModel.IsOverlayClickThrough):
                ApplyClickThrough();
                break;
            case nameof(MainViewModel.IsOverlayLocked):
                ApplyLockAndFoldState();
                break;
            case nameof(MainViewModel.IsOverlayFolded):
                ApplyLockAndFoldState();
                break;
            case nameof(MainViewModel.FollowActiveGame) when _viewModel.FollowActiveGame && _tracker?.ActiveAppId is int appId:
                _viewModel.OnActiveGameChanged(appId);
                break;
            case nameof(MainViewModel.ToggleOverlayHotkey):
                RegisterHotkeys();
                break;
        }
    }

    private void ShowOverlay()
    {
        Place();
        _tracker = new ActiveGameTracker(LocalSteamLibraryService.GetInstalledGameFolders(_platform.SteamLocator), _platform.Foreground.PathComparison);
        if (!IsVisible)
            Show();
        ApplyClickThrough();
        _followTimer.Start();
    }

    private void HideOverlay()
    {
        _followTimer.Stop();
        SaveGeometryNow();
        if (IsVisible)
            Hide();
    }

    private void ApplyLockAndFoldState()
    {
        DragBar.Cursor = _viewModel.IsOverlayLocked ? Cursor.Default : new Cursor(StandardCursorType.SizeAll);
        CanResize = !_viewModel.IsOverlayLocked && !_viewModel.IsOverlayFolded;

        _isPlacing = true;
        try
        {
            if (_viewModel.IsOverlayFolded)
            {
                MinHeight = OverlayLayout.FoldedHeight;
                Height = OverlayLayout.FoldedHeight;
            }
            else
            {
                MinHeight = OverlayLayout.MinHeight;
                var (_, _, _, savedHeight) = _viewModel.OverlayGeometry;
                Height = Math.Max(savedHeight, OverlayLayout.MinHeight);
            }
        }
        finally
        {
            _isPlacing = false;
        }
    }

    /// <summary>Puts the window where it was, or back on a visible screen if its monitor is gone.</summary>
    private void Place()
    {
        _isPlacing = true;
        try
        {
            var (x, y, width, height) = _viewModel.OverlayGeometry;
            var allScreens = Screens?.All ?? [];
            var targetScreen = (x is int px && y is int py)
                ? allScreens.FirstOrDefault(s => px >= s.WorkingArea.X && px < s.WorkingArea.X + s.WorkingArea.Width && py >= s.WorkingArea.Y && py < s.WorkingArea.Y + s.WorkingArea.Height)
                : null;
            targetScreen ??= allScreens.FirstOrDefault();
            var scale = targetScreen?.Scaling > 0 ? targetScreen.Scaling : (RenderScaling > 0 ? RenderScaling : 1.0);
            var screens = allScreens
                .Select(s => (s.WorkingArea.X, s.WorkingArea.Y, s.WorkingArea.Width, s.WorkingArea.Height))
                .ToList();
            var fitted = OverlayLayout.Clamp(
                x, y,
                (int)(width * scale), (int)(height * scale),
                screens,
                (int)(OverlayLayout.MinWidth * scale),
                (int)(OverlayLayout.MinHeight * scale));
            Position = new PixelPoint(fitted.X, fitted.Y);
            MinWidth = OverlayLayout.MinWidth;
            Width = fitted.Width / scale;
            if (_viewModel.IsOverlayFolded)
            {
                MinHeight = OverlayLayout.FoldedHeight;
                Height = OverlayLayout.FoldedHeight;
            }
            else
            {
                MinHeight = OverlayLayout.MinHeight;
                Height = fitted.Height / scale;
            }

            DragBar.Cursor = _viewModel.IsOverlayLocked ? Cursor.Default : new Cursor(StandardCursorType.SizeAll);
            CanResize = !_viewModel.IsOverlayLocked && !_viewModel.IsOverlayFolded;
        }
        finally
        {
            _isPlacing = false;
        }
    }

    private void ApplyClickThrough()
    {
        if (!IsVisible)
            return;
        var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        var wanted = _viewModel.IsOverlayClickThrough;
        if (!_platform.Overlay.SetClickThrough(handle, wanted) && wanted)
        {
            _viewModel.IsOverlayClickThrough = false;
            _viewModel.OverlayNotice = L.T("Este sistema no permite dejar pasar los clics.");
        }
    }

    private void RegisterHotkeys()
    {
        var interop = _platform.Overlay;
        interop.UnregisterAll(IntPtr.Zero);
        if (!interop.SupportsGlobalHotkeys)
        {
            _viewModel.SetCanClickThrough(false);
            _viewModel.OverlayNotice = L.T("Este sistema no permite atajos globales: usa los botones del overlay.");
            return;
        }

        var failedHotkeys = new List<string>();
        if (!interop.TryRegisterHotkey(IntPtr.Zero, ToggleHotkeyId, _viewModel.ToggleOverlayHotkey, () => Dispatcher.UIThread.Post(() => _viewModel.ToggleOverlayCommand.Execute(null))))
            failedHotkeys.Add(_viewModel.ToggleOverlayHotkey);

        var canClickThrough = interop.TryRegisterHotkey(IntPtr.Zero, ClickThroughHotkeyId, _viewModel.ClickThroughHotkey, () => Dispatcher.UIThread.Post(() => _viewModel.ToggleClickThroughCommand.Execute(null)));
        if (!canClickThrough)
            failedHotkeys.Add(_viewModel.ClickThroughHotkey);

        _viewModel.OverlayNotice = failedHotkeys.Count > 0
            ? L.T("No se pudo registrar el atajo {0}: otro programa ya lo usa.", string.Join(", ", failedHotkeys))
            : null;
        _viewModel.SetCanClickThrough(canClickThrough);
    }

    private async Task FollowForegroundGameAsync()
    {
        if (_isCheckingForeground || _tracker is null || !_viewModel.FollowActiveGame || !_viewModel.IsOverlayVisible)
            return;

        _isCheckingForeground = true;
        try
        {
            var path = await Task.Run(_platform.Foreground.GetForegroundExecutablePath);
            if (!_viewModel.FollowActiveGame || !_viewModel.IsOverlayVisible)
                return;
            var isOwn = _platform.Foreground.IsCurrentProcess(path);
            var now = _tracker.Update(path, isOwn);
            if (!isOwn && now is int appId)
                _viewModel.OnActiveGameChanged(appId);
        }
        catch
        {
            // The system could not say which window is in front. The active game stays as it was.
        }
        finally
        {
            _isCheckingForeground = false;
        }
    }

    private void ScheduleGeometrySave()
    {
        if (_isPlacing || !IsVisible)
            return;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveGeometryNow()
    {
        _saveTimer.Stop();
        if (!IsVisible)
            return;

        var w = Math.Max((int)(ClientSize.Width > 0 ? ClientSize.Width : Width), OverlayLayout.MinWidth);
        // Never overwrite the saved expanded height while folded.
        var (_, _, _, savedHeight) = _viewModel.OverlayGeometry;
        var h = _viewModel.IsOverlayFolded
            ? Math.Max(savedHeight, OverlayLayout.MinHeight)
            : Math.Max((int)(ClientSize.Height > 0 ? ClientSize.Height : Height), OverlayLayout.MinHeight);
        _viewModel.SaveOverlayGeometry(Position.X, Position.Y, w, h);
    }
}
