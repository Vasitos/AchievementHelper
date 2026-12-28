using AchievementHelper.Localization;
using AchievementHelper.Models;

namespace AchievementHelper.ViewModels;

/// <summary>
/// State of the overlay that floats over the game. The window itself is in <c>OverlayWindow</c>.
/// </summary>
public sealed partial class MainViewModel
{
    // The modes are saved in Spanish, like the other options that the code compares.
    public const string OverlayModeAnchored = "Anclado";
    public const string OverlayModePending = "Pendientes";
    public const string OverlayModeGuide = "Guía";

    private static readonly string[] OverlayModes = [OverlayModeAnchored, OverlayModePending, OverlayModeGuide];

    // Geometry and shortcuts are owned by the window; the ViewModel only keeps them to save them with the rest.
    private AppSettings _overlayStore = new();
    private bool _isOverlayVisible;
    private string _overlayMode = OverlayModeGuide;
    private double _overlayOpacity = AppSettings.DefaultOverlayOpacity;
    private bool _overlayClickThrough;
    private bool _wantsClickThrough;
    private bool _canClickThrough;
    private bool _followActiveGame = true;
    private string? _overlayNotice;
    private CancellationTokenSource? _overlaySaveCts;

    public RelayCommand ToggleOverlayCommand { get; private set; } = null!;
    public RelayCommand ToggleClickThroughCommand { get; private set; } = null!;
    public RelayCommand SetOverlayModeCommand { get; private set; } = null!;
    public RelayCommand SelectOverlayAchievementCommand { get; private set; } = null!;
    public RelayCommand DismissOverlayNoticeCommand { get; private set; } = null!;

    private void InitializeOverlay()
    {
        ToggleOverlayCommand = new RelayCommand(_ => IsOverlayVisible = !IsOverlayVisible);
        ToggleClickThroughCommand = new RelayCommand(_ => IsOverlayClickThrough = !IsOverlayClickThrough);
        SetOverlayModeCommand = new RelayCommand(param => OverlayMode = param as string ?? OverlayModeGuide);
        SelectOverlayAchievementCommand = new RelayCommand(param =>
        {
            if (param is AchievementItem item)
            {
                SelectedAchievement = item;
                OverlayMode = OverlayModeGuide;
            }
        });
        DismissOverlayNoticeCommand = new RelayCommand(_ => OverlayNotice = null);
    }

    public bool IsOverlayVisible
    {
        get => _isOverlayVisible;
        set => SetProperty(ref _isOverlayVisible, value);
    }

    /// <summary>"Anclado", "Pendientes" or "Guía".</summary>
    public string OverlayMode
    {
        get => _overlayMode;
        set
        {
            var mode = Array.IndexOf(OverlayModes, value) >= 0 ? value : OverlayModeGuide;
            if (!SetProperty(ref _overlayMode, mode))
                return;
            OnPropertyChanged(nameof(IsOverlayModeAnchored));
            OnPropertyChanged(nameof(IsOverlayModePending));
            OnPropertyChanged(nameof(IsOverlayModeGuide));
            // The guide of the anchored achievement needs it to be the selected one, so its guide is loaded.
            if (mode != OverlayModePending && SelectedAchievement is null && OverlayAnchoredAchievement is { } anchored)
                SelectedAchievement = anchored;
            SaveOverlaySettings();
        }
    }

    // The mode buttons bind two ways. A click on the checked one must not leave it unchecked, so the buttons are refreshed.
    public bool IsOverlayModeAnchored
    {
        get => OverlayMode == OverlayModeAnchored;
        set => ChooseOverlayMode(value, OverlayModeAnchored);
    }

    public bool IsOverlayModePending
    {
        get => OverlayMode == OverlayModePending;
        set => ChooseOverlayMode(value, OverlayModePending);
    }

    public bool IsOverlayModeGuide
    {
        get => OverlayMode == OverlayModeGuide;
        set => ChooseOverlayMode(value, OverlayModeGuide);
    }

    private void ChooseOverlayMode(bool isChecked, string mode)
    {
        if (isChecked)
            OverlayMode = mode;
        OnPropertyChanged(nameof(IsOverlayModeAnchored));
        OnPropertyChanged(nameof(IsOverlayModePending));
        OnPropertyChanged(nameof(IsOverlayModeGuide));
    }

    /// <summary>Between 0.3 and 1.0.</summary>
    public double OverlayOpacity
    {
        get => _overlayOpacity;
        set
        {
            if (SetProperty(ref _overlayOpacity, Services.OverlayLayout.ClampOpacity(value)))
                SaveOverlaySettings();
        }
    }

    /// <summary>
    /// Clicks go through the overlay to the game. It can only be turned on when the shortcut that turns it off is registered,
    /// or the user could not reach the overlay again.
    /// </summary>
    public bool CanClickThrough => _canClickThrough;

    public bool IsOverlayClickThrough
    {
        get => _overlayClickThrough;
        set
        {
            if (value && !_canClickThrough)
            {
                OverlayNotice ??= L.T("Para dejar pasar los clics hace falta el atajo {0}, que no está disponible.", ClickThroughHotkey);
                OnPropertyChanged(nameof(IsOverlayClickThrough));
                return;
            }

            if (SetProperty(ref _overlayClickThrough, value))
            {
                _wantsClickThrough = value;
                SaveOverlaySettings();
            }
        }
    }

    /// <summary>The overlay shows the game that is in front instead of the one chosen by hand.</summary>
    public bool FollowActiveGame
    {
        get => _followActiveGame;
        set
        {
            if (SetProperty(ref _followActiveGame, value))
                SaveOverlaySettings();
        }
    }

    public string? OverlayNotice
    {
        get => _overlayNotice;
        set
        {
            if (SetProperty(ref _overlayNotice, value))
                OnPropertyChanged(nameof(HasOverlayNotice));
        }
    }

    public bool HasOverlayNotice => !string.IsNullOrEmpty(OverlayNotice);

    public string ToggleOverlayHotkey => _overlayStore.ToggleOverlayHotkey;
    public string ClickThroughHotkey => _overlayStore.ClickThroughHotkey;

    public (int? X, int? Y, int Width, int Height) OverlayGeometry =>
        (_overlayStore.OverlayX, _overlayStore.OverlayY, _overlayStore.OverlayWidth, _overlayStore.OverlayHeight);

    public string OverlayGameName => SelectedGame?.Name ?? string.Empty;

    /// <summary>Missing achievements, pinned first and then the easiest ones.</summary>
    public IReadOnlyList<AchievementItem> OverlayPendingAchievements =>
        _allAchievements
            .Where(a => !a.IsUnlocked)
            .OrderByDescending(a => a.IsPinned)
            .ThenByDescending(a => a.GlobalUnlockPercent ?? -1)
            .ToList();

    /// <summary>The first pinned missing achievement, or the selected one while none is pinned.</summary>
    public AchievementItem? OverlayAnchoredAchievement =>
        _allAchievements.FirstOrDefault(a => a is { IsPinned: true, IsUnlocked: false })
        ?? (SelectedAchievement is { IsUnlocked: false } selected ? selected : null);

    /// <summary>The achievement whose guide the overlay shows.</summary>
    public AchievementItem? OverlayGuideAchievement => SelectedAchievement ?? OverlayAnchoredAchievement;

    public bool HasOverlayAnchored => OverlayAnchoredAchievement is not null;
    public bool HasOverlayGuideAchievement => OverlayGuideAchievement is not null;
    public bool HasNoOverlayPending => OverlayPendingAchievements.Count == 0;

    /// <summary>Changes the game when the one in front is another one. Does nothing when the user chose to pick the game by hand.</summary>
    public void OnActiveGameChanged(int appId)
    {
        if (!FollowActiveGame || SelectedGame?.AppId == appId)
            return;
        var game = _userLibraryGames.FirstOrDefault(g => g.AppId == appId) ?? DisplayedGames.FirstOrDefault(g => g.AppId == appId);
        if (game is not null)
            SelectedGame = game;
    }

    /// <summary>The window tells whether the shortcut that turns click-through off could be registered.</summary>
    public void SetCanClickThrough(bool canClickThrough)
    {
        _canClickThrough = canClickThrough;
        OnPropertyChanged(nameof(CanClickThrough));
        if (canClickThrough && _wantsClickThrough && !_overlayClickThrough)
            IsOverlayClickThrough = true;
        else if (!canClickThrough && _overlayClickThrough)
            IsOverlayClickThrough = false;
    }

    public void SaveOverlayGeometry(int x, int y, int width, int height)
    {
        (_overlayStore.OverlayX, _overlayStore.OverlayY, _overlayStore.OverlayWidth, _overlayStore.OverlayHeight) = (x, y, width, height);
        SaveOverlaySettings(immediate: true);
    }

    private void LoadOverlaySettings(AppSettings settings)
    {
        _overlayStore = settings;
        _overlayMode = Array.IndexOf(OverlayModes, settings.OverlayMode) >= 0 ? settings.OverlayMode : OverlayModeGuide;
        _overlayOpacity = Services.OverlayLayout.ClampOpacity(settings.OverlayOpacity);
        _followActiveGame = settings.FollowActiveGame;
        // Click-through starts off. The window turns it on again only after it has its shortcut.
        _wantsClickThrough = settings.OverlayClickThrough;
        foreach (var name in new[] { nameof(OverlayMode), nameof(OverlayOpacity), nameof(FollowActiveGame), nameof(IsOverlayModeAnchored), nameof(IsOverlayModePending), nameof(IsOverlayModeGuide), nameof(ToggleOverlayHotkey), nameof(ClickThroughHotkey) })
            OnPropertyChanged(name);
    }

    private void ApplyOverlaySettings(AppSettings target)
    {
        target.OverlayX = _overlayStore.OverlayX;
        target.OverlayY = _overlayStore.OverlayY;
        target.OverlayWidth = _overlayStore.OverlayWidth;
        target.OverlayHeight = _overlayStore.OverlayHeight;
        target.ToggleOverlayHotkey = _overlayStore.ToggleOverlayHotkey;
        target.ClickThroughHotkey = _overlayStore.ClickThroughHotkey;
        target.OverlayMode = _overlayMode;
        target.OverlayOpacity = _overlayOpacity;
        target.OverlayClickThrough = _wantsClickThrough;
        target.FollowActiveGame = _followActiveGame;
    }

    private void SaveOverlaySettings(bool immediate = false)
    {
        if (!_areSettingsLoaded)
            return;

        _overlaySaveCts?.Cancel();
        if (immediate)
        {
            _ = SaveSettingsAsync(BuildCurrentSettings());
            return;
        }

        var cts = new CancellationTokenSource();
        _overlaySaveCts = cts;
        var snapshot = BuildCurrentSettings();
        _ = SaveOverlaySettingsDebouncedAsync(snapshot, cts.Token);
    }

    private async Task SaveOverlaySettingsDebouncedAsync(AppSettings snapshot, CancellationToken ct)
    {
        try
        {
            await Task.Delay(250, ct).ConfigureAwait(false);
            await SaveSettingsAsync(snapshot).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer change (e.g. dragging the opacity slider).
        }
    }

    private void NotifyOverlayChanged()
    {
        OnPropertyChanged(nameof(OverlayGameName));
        OnPropertyChanged(nameof(OverlayPendingAchievements));
        OnPropertyChanged(nameof(HasNoOverlayPending));
        OnPropertyChanged(nameof(OverlayAnchoredAchievement));
        OnPropertyChanged(nameof(HasOverlayAnchored));
        OnPropertyChanged(nameof(OverlayGuideAchievement));
        OnPropertyChanged(nameof(HasOverlayGuideAchievement));
    }
}
