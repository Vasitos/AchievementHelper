using AchievementHelper.Services;
using AchievementHelper.Services.Platform;
using AchievementHelper.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace AchievementHelper;

/// <summary>
/// Optional independent overlay window for collectible checklists, with its own geometry, opacity, lock and fold controls.
/// </summary>
public sealed partial class ChecklistOverlayWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly PlatformServices _platform;
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(800) };
    private bool _clickThroughApplied;
    private bool _isPlacing;
    private bool _allowClose;

    public ChecklistOverlayWindow(MainViewModel viewModel, PlatformServices platform)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _platform = platform;
        DataContext = viewModel;
        WindowStartupLocation = WindowStartupLocation.Manual;

        DragBar.PointerPressed += (_, e) =>
        {
            if (!_viewModel.IsChecklistOverlayLocked && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                BeginMoveDrag(e);
        };
        ResizeGrip.PointerPressed += (_, e) =>
        {
            if (!_viewModel.IsChecklistOverlayLocked && !_viewModel.IsChecklistOverlayFolded && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                BeginResizeDrag(WindowEdge.SouthEast, e);
        };
        PositionChanged += (_, _) => ScheduleGeometrySave();

        _saveTimer.Tick += (_, _) => SaveGeometryNow();
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        viewModel.OverlayLayoutResetRequested += OnOverlayLayoutReset;
    }

    public void Shutdown()
    {
        _saveTimer.Stop();
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.OverlayLayoutResetRequested -= OnOverlayLayoutReset;
        _allowClose = true;
        Close();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            _viewModel.IsChecklistOverlayVisible = false;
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
            case nameof(MainViewModel.IsChecklistOverlayVisible):
                if (_viewModel.IsChecklistOverlayVisible)
                    ShowOverlay();
                else
                    HideOverlay();
                break;
            case nameof(MainViewModel.IsOverlayClickThrough):
                ApplyClickThrough();
                break;
            case nameof(MainViewModel.IsChecklistOverlayLocked):
            case nameof(MainViewModel.IsChecklistOverlayFolded):
                ApplyLockAndFoldState();
                break;
        }
    }

    private void ShowOverlay()
    {
        Place();
        if (!IsVisible)
            Show();
        ApplyClickThrough();
    }

    private void HideOverlay()
    {
        SaveGeometryNow();
        if (IsVisible)
            Hide();
    }

    private void ApplyLockAndFoldState()
    {
        DragBar.Cursor = _viewModel.IsChecklistOverlayLocked ? Cursor.Default : new Cursor(StandardCursorType.SizeAll);
        CanResize = !_viewModel.IsChecklistOverlayLocked && !_viewModel.IsChecklistOverlayFolded;

        _isPlacing = true;
        try
        {
            if (_viewModel.IsChecklistOverlayFolded)
            {
                MinHeight = OverlayLayout.FoldedHeight;
                Height = OverlayLayout.FoldedHeight;
            }
            else
            {
                MinHeight = OverlayLayout.ChecklistMinHeight;
                var (_, _, _, savedHeight) = _viewModel.ChecklistOverlayGeometry;
                Height = Math.Max(savedHeight, OverlayLayout.ChecklistMinHeight);
            }
        }
        finally
        {
            _isPlacing = false;
        }
    }

    private void Place()
    {
        _isPlacing = true;
        try
        {
            var (x, y, width, height) = _viewModel.ChecklistOverlayGeometry;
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
                (int)(OverlayLayout.ChecklistMinWidth * scale),
                (int)(OverlayLayout.ChecklistMinHeight * scale));
            Position = new PixelPoint(fitted.X, fitted.Y);
            MinWidth = OverlayLayout.ChecklistMinWidth;
            Width = fitted.Width / scale;
            if (_viewModel.IsChecklistOverlayFolded)
            {
                MinHeight = OverlayLayout.FoldedHeight;
                Height = OverlayLayout.FoldedHeight;
            }
            else
            {
                MinHeight = OverlayLayout.ChecklistMinHeight;
                Height = fitted.Height / scale;
            }

            DragBar.Cursor = _viewModel.IsChecklistOverlayLocked ? Cursor.Default : new Cursor(StandardCursorType.SizeAll);
            CanResize = !_viewModel.IsChecklistOverlayLocked && !_viewModel.IsChecklistOverlayFolded;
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
        var wanted = _viewModel.IsOverlayClickThrough;
        if (!wanted && !_clickThroughApplied)
            return;

        var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (_platform.Overlay.SetClickThrough(handle, wanted))
            _clickThroughApplied = wanted;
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

        var w = Math.Max((int)(ClientSize.Width > 0 ? ClientSize.Width : Width), OverlayLayout.ChecklistMinWidth);
        var (_, _, _, savedHeight) = _viewModel.ChecklistOverlayGeometry;
        var h = _viewModel.IsChecklistOverlayFolded
            ? Math.Max(savedHeight, OverlayLayout.ChecklistMinHeight)
            : Math.Max((int)(ClientSize.Height > 0 ? ClientSize.Height : Height), OverlayLayout.ChecklistMinHeight);
        _viewModel.SaveChecklistOverlayGeometry(Position.X, Position.Y, w, h);
    }
}
