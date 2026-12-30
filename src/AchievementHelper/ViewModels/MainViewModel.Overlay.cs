using AchievementHelper.Localization;
using AchievementHelper.Models;
using AchievementHelper.Services;
using AchievementHelper.Services.Platform;

namespace AchievementHelper.ViewModels;

/// <summary>
/// State of the overlay (and optional separate checklist overlay) that floats over the game.
/// </summary>
public sealed partial class MainViewModel
{
    // The modes are saved in Spanish, like the other options that the code compares.
    public const string OverlayModeAnchored = "Anclado";
    public const string OverlayModePending = "Pendientes";
    public const string OverlayModeGuide = "Guía";
    public const string OverlayModeNotes = "Notas";

    private static readonly string[] OverlayModes = [OverlayModeAnchored, OverlayModePending, OverlayModeGuide, OverlayModeNotes];

    // Geometry and shortcuts are owned by the windows; the ViewModel keeps them to persist with the rest.
    private AppSettings _overlayStore = new();
    private bool _isOverlayVisible;
    private string _overlayMode = OverlayModeGuide;
    private double _overlayOpacity = AppSettings.DefaultOverlayOpacity;
    private bool _isOverlayOpacityOpen;
    private bool _overlayClickThrough;
    private bool _wantsClickThrough;
    private bool _canClickThrough;
    private bool _isOverlayLocked;
    private bool _isOverlayFolded;
    private bool _followActiveGame = true;
    private bool _autoOpenOverlayOnGameStart = true;
    private bool _showBorderlessOverlayHint = true;
    private bool _isBorderlessHintOpen;
    private bool _enableOverlayHotkeys;
    private string? _overlayNotice;
    private string _toggleOverlayHotkeyInput = "Ctrl+Alt+O";
    private string _clickThroughHotkeyInput = "Ctrl+Alt+P";
    private string? _overlayHotkeyStatus;
    private CancellationTokenSource? _overlaySaveCts;

    // Optional separate checklist overlay window.
    private bool _separateChecklistOverlay;
    private bool _isChecklistOverlayVisible;
    private double _checklistOverlayOpacity = AppSettings.DefaultOverlayOpacity;
    private bool _isChecklistOverlayOpacityOpen;
    private bool _isChecklistOverlayLocked;
    private bool _isChecklistOverlayFolded;

    public RelayCommand ToggleOverlayCommand { get; private set; } = null!;
    public RelayCommand ToggleClickThroughCommand { get; private set; } = null!;
    public RelayCommand ToggleOverlayOpacityCommand { get; private set; } = null!;
    public RelayCommand ToggleOverlayLockCommand { get; private set; } = null!;
    public RelayCommand ToggleOverlayFoldCommand { get; private set; } = null!;
    public RelayCommand SetOverlayModeCommand { get; private set; } = null!;
    public RelayCommand SelectOverlayAchievementCommand { get; private set; } = null!;
    public RelayCommand DismissOverlayNoticeCommand { get; private set; } = null!;
    public RelayCommand DismissBorderlessHintCommand { get; private set; } = null!;
    public RelayCommand NeverShowBorderlessHintCommand { get; private set; } = null!;
    public RelayCommand ResetOverlayLayoutCommand { get; private set; } = null!;
    public RelayCommand ApplyOverlayHotkeysCommand { get; private set; } = null!;
    public RelayCommand ToggleSeparateChecklistOverlayCommand { get; private set; } = null!;
    public RelayCommand ToggleChecklistOverlayCommand { get; private set; } = null!;
    public RelayCommand ToggleChecklistOverlayOpacityCommand { get; private set; } = null!;
    public RelayCommand ToggleChecklistOverlayLockCommand { get; private set; } = null!;
    public RelayCommand ToggleChecklistOverlayFoldCommand { get; private set; } = null!;

    public event Action? OverlayLayoutResetRequested;
    public event Action? OverlayHotkeysChanged;

    private void InitializeOverlay()
    {
        ToggleOverlayCommand = new RelayCommand(_ => IsOverlayVisible = !IsOverlayVisible);
        ToggleClickThroughCommand = new RelayCommand(_ => IsOverlayClickThrough = !IsOverlayClickThrough);
        ToggleOverlayOpacityCommand = new RelayCommand(_ => IsOverlayOpacityOpen = !IsOverlayOpacityOpen);
        ToggleOverlayLockCommand = new RelayCommand(_ => IsOverlayLocked = !IsOverlayLocked);
        ToggleOverlayFoldCommand = new RelayCommand(_ => IsOverlayFolded = !IsOverlayFolded);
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
        DismissBorderlessHintCommand = new RelayCommand(_ => IsBorderlessHintOpen = false);
        NeverShowBorderlessHintCommand = new RelayCommand(_ =>
        {
            IsBorderlessHintOpen = false;
            ShowBorderlessOverlayHint = false;
        });
        ResetOverlayLayoutCommand = new RelayCommand(_ => ResetOverlayLayout());
        ApplyOverlayHotkeysCommand = new RelayCommand(_ => ApplyOverlayHotkeys());
        ToggleSeparateChecklistOverlayCommand = new RelayCommand(_ => SeparateChecklistOverlay = !SeparateChecklistOverlay);
        ToggleChecklistOverlayCommand = new RelayCommand(_ => IsChecklistOverlayVisible = !IsChecklistOverlayVisible);
        ToggleChecklistOverlayOpacityCommand = new RelayCommand(_ => IsChecklistOverlayOpacityOpen = !IsChecklistOverlayOpacityOpen);
        ToggleChecklistOverlayLockCommand = new RelayCommand(_ => IsChecklistOverlayLocked = !IsChecklistOverlayLocked);
        ToggleChecklistOverlayFoldCommand = new RelayCommand(_ => IsChecklistOverlayFolded = !IsChecklistOverlayFolded);
    }

    public bool IsOverlayVisible
    {
        get => _isOverlayVisible;
        set
        {
            if (!SetProperty(ref _isOverlayVisible, value))
                return;
            if (value)
            {
                if (ShowBorderlessOverlayHint)
                    IsBorderlessHintOpen = true;
                if (SeparateChecklistOverlay)
                    IsChecklistOverlayVisible = true;
            }
            else
            {
                IsBorderlessHintOpen = false;
                IsOverlayOpacityOpen = false;
                if (SeparateChecklistOverlay)
                    IsChecklistOverlayVisible = false;
            }
        }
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
            OnPropertyChanged(nameof(IsOverlayModeNotes));
            // The guide of the anchored achievement needs it to be the selected one, so its guide is loaded.
            if (mode is OverlayModeAnchored or OverlayModeGuide && SelectedAchievement is null && OverlayAnchoredAchievement is { } anchored)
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

    public bool IsOverlayModeNotes
    {
        get => OverlayMode == OverlayModeNotes;
        set => ChooseOverlayMode(value, OverlayModeNotes);
    }

    private void ChooseOverlayMode(bool isChecked, string mode)
    {
        if (isChecked)
            OverlayMode = mode;
        OnPropertyChanged(nameof(IsOverlayModeAnchored));
        OnPropertyChanged(nameof(IsOverlayModePending));
        OnPropertyChanged(nameof(IsOverlayModeGuide));
        OnPropertyChanged(nameof(IsOverlayModeNotes));
    }

    /// <summary>Between 0.3 and 1.0.</summary>
    public double OverlayOpacity
    {
        get => _overlayOpacity;
        set
        {
            if (SetProperty(ref _overlayOpacity, OverlayLayout.ClampOpacity(value)))
            {
                OnPropertyChanged(nameof(OverlayOpacityPercentText));
                SaveOverlaySettings();
            }
        }
    }

    public string OverlayOpacityPercentText => $"{(int)Math.Round(OverlayOpacity * 100)}%";

    public bool IsOverlayOpacityOpen
    {
        get => _isOverlayOpacityOpen;
        set => SetProperty(ref _isOverlayOpacityOpen, value);
    }

    public bool CanClickThrough => _canClickThrough;

    /// <summary>
    /// Clicks go through the overlay to the game. It can only be turned on when the shortcut that turns it off is registered,
    /// or the user could not reach the overlay again.
    /// </summary>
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

    /// <summary>Locks the overlay position and size so clicks/scrolling cannot drag or resize it by accident.</summary>
    public bool IsOverlayLocked
    {
        get => _isOverlayLocked;
        set
        {
            if (SetProperty(ref _isOverlayLocked, value))
                SaveOverlaySettings();
        }
    }

    /// <summary>Collapses the overlay into a slim header bar with an unfold button.</summary>
    public bool IsOverlayFolded
    {
        get => _isOverlayFolded;
        set
        {
            if (!SetProperty(ref _isOverlayFolded, value))
                return;
            if (value)
                IsOverlayOpacityOpen = false;
            SaveOverlaySettings();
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

    /// <summary>Automatically opens the overlay in its last saved position when a Steam game starts.</summary>
    public bool AutoOpenOverlayOnGameStart
    {
        get => _autoOpenOverlayOnGameStart;
        set
        {
            if (SetProperty(ref _autoOpenOverlayOnGameStart, value))
                SaveOverlaySettings();
        }
    }

    /// <summary>Whether to show the borderless-window reminder pop-up each time the overlay opens.</summary>
    public bool ShowBorderlessOverlayHint
    {
        get => _showBorderlessOverlayHint;
        set
        {
            if (SetProperty(ref _showBorderlessOverlayHint, value))
                SaveOverlaySettings();
        }
    }

    public bool IsBorderlessHintOpen
    {
        get => _isBorderlessHintOpen;
        set => SetProperty(ref _isBorderlessHintOpen, value);
    }

    /// <summary>Opt-in global keyboard shortcuts. Off by default so the app never registers global hotkeys on startup.</summary>
    public bool EnableOverlayHotkeys
    {
        get => _enableOverlayHotkeys;
        set
        {
            if (!SetProperty(ref _enableOverlayHotkeys, value))
                return;
            if (!value)
            {
                SetCanClickThrough(false);
                OverlayNotice = null;
            }
            SaveOverlaySettings(immediate: true);
            OverlayHotkeysChanged?.Invoke();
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

    public string ToggleOverlayHotkeyInput
    {
        get => _toggleOverlayHotkeyInput;
        set => SetProperty(ref _toggleOverlayHotkeyInput, value);
    }

    public string ClickThroughHotkeyInput
    {
        get => _clickThroughHotkeyInput;
        set => SetProperty(ref _clickThroughHotkeyInput, value);
    }

    public string? OverlayHotkeyStatus
    {
        get => _overlayHotkeyStatus;
        private set
        {
            if (SetProperty(ref _overlayHotkeyStatus, value))
                OnPropertyChanged(nameof(HasOverlayHotkeyStatus));
        }
    }

    public bool HasOverlayHotkeyStatus => !string.IsNullOrEmpty(OverlayHotkeyStatus);

    public (int? X, int? Y, int Width, int Height) OverlayGeometry =>
        (_overlayStore.OverlayX, _overlayStore.OverlayY, _overlayStore.OverlayWidth, _overlayStore.OverlayHeight);

    // Separate checklist overlay properties.
    public bool SeparateChecklistOverlay
    {
        get => _separateChecklistOverlay;
        set
        {
            if (!SetProperty(ref _separateChecklistOverlay, value))
                return;
            OnPropertyChanged(nameof(ShowEmbeddedChecklistInOverlay));
            if (value && IsOverlayVisible)
                IsChecklistOverlayVisible = true;
            else if (!value)
                IsChecklistOverlayVisible = false;
            SaveOverlaySettings();
        }
    }

    public bool ShowEmbeddedChecklistInOverlay => HasChecklist && !SeparateChecklistOverlay;

    public bool IsChecklistOverlayVisible
    {
        get => _isChecklistOverlayVisible;
        set
        {
            if (!SetProperty(ref _isChecklistOverlayVisible, value))
                return;
            if (!value)
                IsChecklistOverlayOpacityOpen = false;
        }
    }

    public double ChecklistOverlayOpacity
    {
        get => _checklistOverlayOpacity;
        set
        {
            if (SetProperty(ref _checklistOverlayOpacity, OverlayLayout.ClampOpacity(value)))
            {
                OnPropertyChanged(nameof(ChecklistOverlayOpacityPercentText));
                SaveOverlaySettings();
            }
        }
    }

    public string ChecklistOverlayOpacityPercentText => $"{(int)Math.Round(ChecklistOverlayOpacity * 100)}%";

    public bool IsChecklistOverlayOpacityOpen
    {
        get => _isChecklistOverlayOpacityOpen;
        set => SetProperty(ref _isChecklistOverlayOpacityOpen, value);
    }

    public bool IsChecklistOverlayLocked
    {
        get => _isChecklistOverlayLocked;
        set
        {
            if (SetProperty(ref _isChecklistOverlayLocked, value))
                SaveOverlaySettings();
        }
    }

    public bool IsChecklistOverlayFolded
    {
        get => _isChecklistOverlayFolded;
        set
        {
            if (!SetProperty(ref _isChecklistOverlayFolded, value))
                return;
            if (value)
                IsChecklistOverlayOpacityOpen = false;
            SaveOverlaySettings();
        }
    }

    public (int? X, int? Y, int Width, int Height) ChecklistOverlayGeometry =>
        (_overlayStore.ChecklistOverlayX, _overlayStore.ChecklistOverlayY, _overlayStore.ChecklistOverlayWidth, _overlayStore.ChecklistOverlayHeight);

    public string OverlayGameName => SelectedGame?.Name ?? string.Empty;

    /// <summary>Missing achievements, pinned first and then the easiest ones.</summary>
    public IReadOnlyList<AchievementItem> OverlayPendingAchievements =>
        OwnedScopeAchievements
            .Where(a => !a.IsUnlocked && (ShowDlcAchievements || !a.IsDlc))
            .OrderByDescending(a => a.IsPinned)
            .ThenByDescending(a => a.GlobalUnlockPercent ?? -1)
            .ToList();

    /// <summary>The first pinned missing achievement, or the selected one while none is pinned.</summary>
    public AchievementItem? OverlayAnchoredAchievement =>
        OwnedScopeAchievements.FirstOrDefault(a => a is { IsPinned: true, IsUnlocked: false } && (ShowDlcAchievements || !a.IsDlc))
        ?? (SelectedAchievement is { IsUnlocked: false } selected && !selected.IsUnownedDlc ? selected : null);

    /// <summary>The achievement whose guide the overlay shows.</summary>
    public AchievementItem? OverlayGuideAchievement => SelectedAchievement ?? OverlayAnchoredAchievement;

    public bool HasOverlayAnchored => OverlayAnchoredAchievement is not null;
    public bool HasOverlayGuideAchievement => OverlayGuideAchievement is not null;
    public bool HasNoOverlayPending => OverlayPendingAchievements.Count == 0;

    /// <summary>Looks up a known game name for the given Steam AppId (used to match foreground window titles).</summary>
    public string? FindGameName(int appId) =>
        _userLibraryGames.FirstOrDefault(g => g.AppId == appId)?.Name
        ?? DisplayedGames.FirstOrDefault(g => g.AppId == appId)?.Name;

    /// <summary>Changes the game when the one in front is another one. Does nothing when the user chose to pick the game by hand.</summary>
    public void OnActiveGameChanged(int appId)
    {
        if (!FollowActiveGame || SelectedGame?.AppId == appId)
            return;
        var game = _userLibraryGames.FirstOrDefault(g => g.AppId == appId) ?? DisplayedGames.FirstOrDefault(g => g.AppId == appId);
        if (game is not null)
            SelectedGame = game;
    }

    /// <summary>Called when a Steam game starts while the app is open: selects the game and opens the overlay in its last saved position.</summary>
    public void OnGameLaunched(int appId)
    {
        if (!AutoOpenOverlayOnGameStart)
            return;
        var game = _userLibraryGames.FirstOrDefault(g => g.AppId == appId) ?? DisplayedGames.FirstOrDefault(g => g.AppId == appId);
        if (game is not null && SelectedGame?.AppId != appId)
            SelectedGame = game;
        if (!IsOverlayVisible)
            IsOverlayVisible = true;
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

    public void SaveChecklistOverlayGeometry(int x, int y, int width, int height)
    {
        (_overlayStore.ChecklistOverlayX, _overlayStore.ChecklistOverlayY, _overlayStore.ChecklistOverlayWidth, _overlayStore.ChecklistOverlayHeight) = (x, y, width, height);
        SaveOverlaySettings(immediate: true);
    }

    /// <summary>Restores both overlays to their default size, centered position, unlocked and unfolded state.</summary>
    public void ResetOverlayLayout()
    {
        _overlayStore.OverlayX = null;
        _overlayStore.OverlayY = null;
        _overlayStore.OverlayWidth = OverlayLayout.DefaultWidth;
        _overlayStore.OverlayHeight = OverlayLayout.DefaultHeight;
        _overlayStore.ChecklistOverlayX = null;
        _overlayStore.ChecklistOverlayY = null;
        _overlayStore.ChecklistOverlayWidth = OverlayLayout.DefaultChecklistWidth;
        _overlayStore.ChecklistOverlayHeight = OverlayLayout.DefaultChecklistHeight;
        _isOverlayLocked = false;
        _isOverlayFolded = false;
        _isChecklistOverlayLocked = false;
        _isChecklistOverlayFolded = false;
        _overlayOpacity = AppSettings.DefaultOverlayOpacity;
        _checklistOverlayOpacity = AppSettings.DefaultOverlayOpacity;
        foreach (var name in new[]
        {
            nameof(IsOverlayLocked), nameof(IsOverlayFolded), nameof(OverlayOpacity), nameof(OverlayOpacityPercentText),
            nameof(IsChecklistOverlayLocked), nameof(IsChecklistOverlayFolded), nameof(ChecklistOverlayOpacity), nameof(ChecklistOverlayOpacityPercentText)
        })
            OnPropertyChanged(name);

        SaveOverlaySettings(immediate: true);
        OverlayLayoutResetRequested?.Invoke();
    }

    /// <summary>Resets all overlay preferences and geometry to factory defaults (used by ClearAllDataAsync).</summary>
    private void ResetOverlayToDefaults()
    {
        var defaults = new AppSettings();
        LoadOverlaySettings(defaults);
        _overlayClickThrough = false;
        _isOverlayOpacityOpen = false;
        _isChecklistOverlayOpacityOpen = false;
        _isBorderlessHintOpen = false;
        _overlayHotkeyStatus = null;
        OnPropertyChanged(nameof(IsOverlayClickThrough));
        OnPropertyChanged(nameof(IsOverlayOpacityOpen));
        OnPropertyChanged(nameof(IsChecklistOverlayOpacityOpen));
        OnPropertyChanged(nameof(IsBorderlessHintOpen));
        OnPropertyChanged(nameof(OverlayHotkeyStatus));
        OnPropertyChanged(nameof(HasOverlayHotkeyStatus));
        IsChecklistOverlayVisible = false;
        IsOverlayVisible = false;
        OverlayLayoutResetRequested?.Invoke();
        OverlayHotkeysChanged?.Invoke();
    }

    private void ApplyOverlayHotkeys()
    {
        var toggle = ToggleOverlayHotkeyInput?.Trim() ?? string.Empty;
        var click = ClickThroughHotkeyInput?.Trim() ?? string.Empty;
        if (!OverlayHotkey.TryParse(toggle, out _) || !OverlayHotkey.TryParse(click, out _))
        {
            OverlayHotkeyStatus = L.T("Formato de atajo no válido. Usa algo como Ctrl+Alt+O.");
            return;
        }

        if (string.Equals(toggle, click, StringComparison.OrdinalIgnoreCase))
        {
            OverlayHotkeyStatus = L.T("Los dos atajos no pueden ser iguales.");
            return;
        }

        _overlayStore.ToggleOverlayHotkey = toggle;
        _overlayStore.ClickThroughHotkey = click;
        OverlayHotkeyStatus = L.T("Atajos guardados.");
        OnPropertyChanged(nameof(ToggleOverlayHotkey));
        OnPropertyChanged(nameof(ClickThroughHotkey));
        SaveOverlaySettings(immediate: true);
        OverlayHotkeysChanged?.Invoke();
    }

    private void LoadOverlaySettings(AppSettings settings)
    {
        _overlayStore = settings;
        _overlayMode = Array.IndexOf(OverlayModes, settings.OverlayMode) >= 0 ? settings.OverlayMode : OverlayModeGuide;
        _overlayOpacity = OverlayLayout.ClampOpacity(settings.OverlayOpacity);
        _isOverlayLocked = settings.OverlayLocked;
        _isOverlayFolded = settings.OverlayFolded;
        _followActiveGame = settings.FollowActiveGame;
        _autoOpenOverlayOnGameStart = settings.AutoOpenOverlayOnGameStart;
        _showBorderlessOverlayHint = settings.ShowBorderlessOverlayHint;
        _enableOverlayHotkeys = settings.EnableOverlayHotkeys;
        _toggleOverlayHotkeyInput = string.IsNullOrWhiteSpace(settings.ToggleOverlayHotkey) ? "Ctrl+Alt+O" : settings.ToggleOverlayHotkey;
        _clickThroughHotkeyInput = string.IsNullOrWhiteSpace(settings.ClickThroughHotkey) ? "Ctrl+Alt+P" : settings.ClickThroughHotkey;
        _overlayStore.ToggleOverlayHotkey = _toggleOverlayHotkeyInput;
        _overlayStore.ClickThroughHotkey = _clickThroughHotkeyInput;
        _separateChecklistOverlay = settings.SeparateChecklistOverlay;
        _checklistOverlayOpacity = OverlayLayout.ClampOpacity(settings.ChecklistOverlayOpacity);
        _isChecklistOverlayLocked = settings.ChecklistOverlayLocked;
        _isChecklistOverlayFolded = settings.ChecklistOverlayFolded;
        // Click-through starts off. The window turns it on again only after it has its shortcut.
        _wantsClickThrough = settings.OverlayClickThrough;
        foreach (var name in new[]
        {
            nameof(OverlayMode), nameof(OverlayOpacity), nameof(OverlayOpacityPercentText),
            nameof(IsOverlayLocked), nameof(IsOverlayFolded), nameof(FollowActiveGame), nameof(AutoOpenOverlayOnGameStart),
            nameof(ShowBorderlessOverlayHint), nameof(EnableOverlayHotkeys), nameof(IsOverlayModeAnchored), nameof(IsOverlayModePending),
            nameof(IsOverlayModeGuide), nameof(IsOverlayModeNotes), nameof(ToggleOverlayHotkey), nameof(ClickThroughHotkey),
            nameof(ToggleOverlayHotkeyInput), nameof(ClickThroughHotkeyInput),
            nameof(SeparateChecklistOverlay), nameof(ShowEmbeddedChecklistInOverlay),
            nameof(ChecklistOverlayOpacity), nameof(ChecklistOverlayOpacityPercentText),
            nameof(IsChecklistOverlayLocked), nameof(IsChecklistOverlayFolded)
        })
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
        target.OverlayLocked = _isOverlayLocked;
        target.OverlayFolded = _isOverlayFolded;
        target.FollowActiveGame = _followActiveGame;
        target.AutoOpenOverlayOnGameStart = _autoOpenOverlayOnGameStart;
        target.ShowBorderlessOverlayHint = _showBorderlessOverlayHint;
        target.EnableOverlayHotkeys = _enableOverlayHotkeys;
        target.SeparateChecklistOverlay = _separateChecklistOverlay;
        target.ChecklistOverlayX = _overlayStore.ChecklistOverlayX;
        target.ChecklistOverlayY = _overlayStore.ChecklistOverlayY;
        target.ChecklistOverlayWidth = _overlayStore.ChecklistOverlayWidth;
        target.ChecklistOverlayHeight = _overlayStore.ChecklistOverlayHeight;
        target.ChecklistOverlayOpacity = _checklistOverlayOpacity;
        target.ChecklistOverlayLocked = _isChecklistOverlayLocked;
        target.ChecklistOverlayFolded = _isChecklistOverlayFolded;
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
        OnPropertyChanged(nameof(ShowEmbeddedChecklistInOverlay));
    }
}
