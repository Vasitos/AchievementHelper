using System.Runtime.CompilerServices;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using AchievementHelper.Localization;
using AchievementHelper.Models;
using AchievementHelper.Services;
using AchievementHelper.Services.Platform;
using Avalonia.Threading;

namespace AchievementHelper.ViewModels;

public enum AchievementFilterTab
{
    Missing,
    Unlocked,
    All,
    Notes
}

/// <summary>
/// Main ViewModel coordinating Steam profile connection, game selection, achievement separation,
/// and free mini-guide extraction with source links.
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly SettingsService _settingsService;
    private readonly SteamService _steamService;
    private readonly ISteamLocator _steamLocator;
    private readonly IDesktopInteraction _desktop;
    private readonly AchievementGuideService _guideService;
    private readonly UpdateCheckerService _updateChecker;
    private readonly AppUpdater? _updater;
    private readonly DispatcherTimer _autoRefreshTimer;
    private readonly DispatcherTimer _toastTimer;

    private List<SteamGame> _userLibraryGames = new();
    private HashSet<int> _installedAppIds = new();
    private List<AchievementItem> _allAchievements = new();
    private CancellationTokenSource? _achievementsCts;
    private CancellationTokenSource? _guideCts;
    private CancellationTokenSource? _batchGuidesCts;

    private string _steamProfileInput = string.Empty;
    private string _steamApiKey = string.Empty;
    private string _resolvedSteamId64 = string.Empty;
    private SteamAccount? _connectedAccount;
    private bool _isSettingsExpanded = true;

    private string _aiProvider = AiGuideSummarizer.ProviderNone;
    private string _geminiApiKey = string.Empty;
    private string _geminiModel = "gemini-3.1-flash-lite";
    private string _openRouterApiKey = string.Empty;
    private string _openRouterModel = AiGuideSummarizer.DefaultOpenRouterModel;
    private string _openAiEndpoint = string.Empty;
    private string _openAiApiKey = string.Empty;
    private string _openAiModel = string.Empty;
    private string _aiStatus = string.Empty;
    private bool _isAiConnected;
    private CancellationTokenSource? _aiTestCts;
    private CancellationTokenSource? _aiModelsCts;
    private IReadOnlyList<string> _aiModels = [];
    private string _ollamaEndpoint = "http://localhost:11434";
    private string _ollamaModel = "llama3.2";

    private string _gameSearchQuery = string.Empty;
    private SteamGame? _selectedGame;
    private bool _isBusyGames;
    private bool _isBusyAchievements;
    private bool _isBatchFetchingGuides;

    private AchievementFilterTab _selectedTab = AchievementFilterTab.Missing;
    private string _achievementFilterText = string.Empty;
    private bool _onlyHiddenFilter;
    private bool _showDlcAchievements = true;
    private bool _selectedGameHasDlc;
    private IReadOnlyList<SteamDlcInfo> _selectedGameDlcs = [];
    private string _selectedSortOption = "Más fáciles primero (% global alto)";
    private AchievementItem? _selectedAchievement;

    private string _statusMessage = L.T("Configura tu perfil de Steam para comenzar.");
    private string? _errorMessage;
    private bool _needsApiKey;
    private bool _isShowingStoreResults;
    private bool _onlyInstalledGamesFilter;
    private bool _isAlwaysOnTop;
    private bool _isCompactMode;
    private bool _isGamesPanelOpen = true;
    private bool _isAutoRefreshEnabled;
    private string _selectedTagFilter = "Todas";
    private string _friendProfileInput = string.Empty;
    private string _friendComparisonSummary = string.Empty;
    private bool _isFriendCompareExpanded;
    private string _toastMessage = string.Empty;
    private bool _showApiKeys;
    private AppUpdateInfo? _availableUpdate;
    private bool _isUpdateReady;
    private string _updateStatus = string.Empty;
    private bool _autoUpdate = true;
    private string _language = string.Empty;
    private string _settingsTab = "account";
    private bool _areSettingsLoaded;

    public MainViewModel(
        SettingsService settingsService,
        SteamService steamService,
        ISteamLocator steamLocator,
        IDesktopInteraction desktop,
        AppUpdater? updater = null,
        ChecklistGenerator? checklistGenerator = null)
    {
        _steamLocator = steamLocator;
        _desktop = desktop;
        _updater = updater;
        _settingsService = settingsService;
        _steamService = steamService;
        InitializeOverlay();
        DetectedAccounts = LocalSteamLibraryService.GetAccounts(steamLocator);
        _guideService = new AchievementGuideService(_steamService, _settingsService);
        InitializeChecklist(checklistGenerator);
        InitializeGameNotes();
        _updateChecker = new UpdateCheckerService(_steamService.Http);
        _autoRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        _autoRefreshTimer.Tick += async (_, _) =>
        {
            if (IsAutoRefreshEnabled && SelectedGame is not null && !IsBusyAchievements)
                await LoadAchievementsForSelectedGameAsync(SelectedGame, preserveSelection: true);
        };
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            ToastMessage = string.Empty;
        };

        SortOptions = new[]
        {
            "Más fáciles primero (% global alto)",
            "Más difíciles / raros primero (% global bajo)",
            "Alfabético (A - Z)",
            "Fecha de desbloqueo (recientes)"
        };

        TagFilterOptions = new[] { "Todas", "Solo fijados", "Perdible", "Multijugador", "DLC" };
        AchievementTagOptions = new[] { "", "Perdible", "Multijugador", "DLC" };

        AiProviderOptions = new[]
        {
            AiGuideSummarizer.ProviderNone,
            AiGuideSummarizer.ProviderOpenRouter,
            AiGuideSummarizer.ProviderOpenAiCompatible,
            AiGuideSummarizer.ProviderGemini,
            AiGuideSummarizer.ProviderOllama
        };

        ToggleSettingsCommand = new RelayCommand(_ => IsSettingsExpanded = !IsSettingsExpanded);
        SelectSettingsTabCommand = new RelayCommand(param => SettingsTab = param as string ?? "account");
        CheckForUpdatesCommand = new AsyncRelayCommand(CheckForUpdatesAsync);
        UpdateCommand = new AsyncRelayCommand(UpdateAsync);
        ToggleAlwaysOnTopCommand = new RelayCommand(_ => IsAlwaysOnTop = !IsAlwaysOnTop);
        ToggleCompactModeCommand = new RelayCommand(_ => IsCompactMode = !IsCompactMode);
        ToggleGamesPanelCommand = new RelayCommand(_ => IsGamesPanelOpen = !IsGamesPanelOpen);
        ToggleAutoRefreshCommand = new RelayCommand(_ => IsAutoRefreshEnabled = !IsAutoRefreshEnabled);
        ToggleFriendCompareCommand = new RelayCommand(_ => IsFriendCompareExpanded = !IsFriendCompareExpanded);
        ClearAllDataCommand = new AsyncRelayCommand(ClearAllDataAsync);
        DismissErrorCommand = new RelayCommand(_ => ErrorMessage = null);
        ClearGameSearchCommand = new RelayCommand(_ =>
        {
            GameSearchQuery = string.Empty;
            ShowLibraryGames();
        });
        ClearAchievementFiltersCommand = new RelayCommand(_ => ClearAchievementFilters());
        OpenStorePageCommand = new RelayCommand(_ =>
        {
            if (SelectedGame is not null)
                OpenExternalUrl($"https://store.steampowered.com/app/{SelectedGame.AppId}");
        });
        ConnectAndLoadGamesCommand = new AsyncRelayCommand(ConnectAndLoadGamesAsync);
        UseDetectedAccountCommand = new RelayCommand(param =>
        {
            if (param is not string steamId || !ConnectAndLoadGamesCommand.CanExecute(null))
                return;
            SteamProfileInput = steamId;
            ConnectAndLoadGamesCommand.Execute(null);
        });
        SaveAiSettingsCommand = new AsyncRelayCommand(SaveAiSettingsAsync);
        SearchStoreGamesCommand = new AsyncRelayCommand(SearchStoreGamesAsync);
        ShowLibraryGamesCommand = new RelayCommand(_ => ShowLibraryGames());
        ShowHomeCommand = new RelayCommand(_ =>
        {
            ShowLibraryGames();
            SelectedGame = null;
        });
        SelectGameCommand = new RelayCommand(param => SelectedGame = param as SteamGame);
        LaunchGameCommand = new RelayCommand(_ => LaunchSelectedGame(), _ => SelectedGame is not null);
        SelectTabCommand = new RelayCommand(param =>
        {
            if (param is AchievementFilterTab tab)
                SelectedTab = tab;
            else if (param is string s && Enum.TryParse<AchievementFilterTab>(s, out var parsed))
                SelectedTab = parsed;
        });
        RefreshSelectedGuideCommand = new AsyncRelayCommand(RefreshSelectedGuideAsync, () => SelectedGame is not null && SelectedAchievement is not null);
        FetchAllMissingGuidesCommand = new AsyncRelayCommand(FetchAllMissingGuidesAsync, () => MissingCount > 0 && SelectedGame is not null && !IsBatchFetchingGuides);
        CancelBatchGuidesCommand = new RelayCommand(_ => _batchGuidesCts?.Cancel(), _ => IsBatchFetchingGuides);
        ExportMissingGuidesCommand = new AsyncRelayCommand(ExportMissingGuidesAsync, () => MissingCount > 0 && SelectedGame is not null);
        TogglePinAchievementCommand = new AsyncRelayCommand(TogglePinSelectedAchievementAsync, () => SelectedGame is not null && SelectedAchievement is not null);
        SetAchievementTagCommand = new RelayCommand(param => _ = SetSelectedAchievementTagAsync(param as string ?? string.Empty));
        CompareWithFriendCommand = new AsyncRelayCommand(CompareWithFriendAsync, () => SelectedGame is not null && !string.IsNullOrWhiteSpace(FriendProfileInput));
        ClearFriendComparisonCommand = new RelayCommand(_ => ClearFriendComparison());
        TranslateGuideCommand = new RelayCommand(_ => TranslateSelectedGuide(), _ => SelectedAchievement?.Guide is not null);
        OpenUrlCommand = new RelayCommand(param => OpenExternalUrl(param as string));
        CopyUrlCommand = new RelayCommand(param => _ = CopyTextToClipboardAsync(param as string));
    }

    public ObservableCollection<SteamGame> DisplayedGames { get; } = new();
    /// <summary>Games on the home shelf. Limited because its covers are not virtualized.</summary>
    public IEnumerable<SteamGame> ShelfGames => DisplayedGames.Take(24).ToList();
    public ObservableCollection<AchievementItem> DisplayedAchievements { get; } = new();
    /// <summary>Steam accounts found on this computer, offered so the user does not have to type a profile.</summary>
    public IReadOnlyList<SteamAccount> DetectedAccounts { get; }
    public IReadOnlyList<string> SortOptions { get; }
    public IReadOnlyList<string> TagFilterOptions { get; }
    public IReadOnlyList<string> AchievementTagOptions { get; }
    public IReadOnlyList<string> AiProviderOptions { get; }

    public RelayCommand ToggleSettingsCommand { get; }
    public RelayCommand SelectSettingsTabCommand { get; }
    public AsyncRelayCommand CheckForUpdatesCommand { get; }
    public AsyncRelayCommand UpdateCommand { get; }
    public RelayCommand ToggleAlwaysOnTopCommand { get; }
    public RelayCommand ToggleCompactModeCommand { get; }
    public RelayCommand ToggleGamesPanelCommand { get; }
    public RelayCommand ToggleAutoRefreshCommand { get; }
    public RelayCommand ToggleFriendCompareCommand { get; }
    public AsyncRelayCommand ClearAllDataCommand { get; }
    public RelayCommand DismissErrorCommand { get; }
    public RelayCommand ClearGameSearchCommand { get; }
    public RelayCommand ClearAchievementFiltersCommand { get; }
    public RelayCommand OpenStorePageCommand { get; }
    public AsyncRelayCommand ConnectAndLoadGamesCommand { get; }
    public RelayCommand UseDetectedAccountCommand { get; }
    public AsyncRelayCommand SaveAiSettingsCommand { get; }
    public AsyncRelayCommand SearchStoreGamesCommand { get; }
    public RelayCommand ShowLibraryGamesCommand { get; }
    public RelayCommand ShowHomeCommand { get; }
    public RelayCommand SelectGameCommand { get; }
    public RelayCommand LaunchGameCommand { get; }
    public RelayCommand SelectTabCommand { get; }
    public AsyncRelayCommand RefreshSelectedGuideCommand { get; }
    public AsyncRelayCommand FetchAllMissingGuidesCommand { get; }
    public RelayCommand CancelBatchGuidesCommand { get; }
    public AsyncRelayCommand ExportMissingGuidesCommand { get; }
    public AsyncRelayCommand TogglePinAchievementCommand { get; }
    public RelayCommand SetAchievementTagCommand { get; }
    public AsyncRelayCommand CompareWithFriendCommand { get; }
    public RelayCommand ClearFriendComparisonCommand { get; }
    public RelayCommand TranslateGuideCommand { get; }
    public RelayCommand OpenUrlCommand { get; }
    public RelayCommand CopyUrlCommand { get; }

    public string SteamProfileInput
    {
        get => _steamProfileInput;
        set => SetProperty(ref _steamProfileInput, value);
    }

    public string SteamApiKey
    {
        get => _steamApiKey;
        set => SetProperty(ref _steamApiKey, value);
    }

    public string ResolvedSteamId64
    {
        get => _resolvedSteamId64;
        set
        {
            if (SetProperty(ref _resolvedSteamId64, value))
                OnPropertyChanged(nameof(HasConnectedProfile));
                OnPropertyChanged(nameof(AccountTooltip));
                OnPropertyChanged(nameof(ProfileUrl));
        }
    }

    /// <summary>Name and picture shown in the header.</summary>
    public SteamAccount? ConnectedAccount
    {
        get => _connectedAccount;
        private set => SetProperty(ref _connectedAccount, value);
    }

    public bool HasConnectedProfile => !string.IsNullOrWhiteSpace(ResolvedSteamId64);

    public string ProfileUrl => $"https://steamcommunity.com/profiles/{ResolvedSteamId64}";

    public string AccountTooltip => HasConnectedProfile
        ? L.T("Abrir los ajustes. Conectado con SteamID {0}", ResolvedSteamId64)
        : L.T("Abrir los ajustes");

    public bool IsSettingsExpanded
    {
        get => _isSettingsExpanded;
        set => SetProperty(ref _isSettingsExpanded, value);
    }

    public string AiProvider
    {
        get => _aiProvider;
        set
        {
            if (SetAiField(ref _aiProvider, value))
            {
                OnPropertyChanged(nameof(IsGeminiSelected));
                OnPropertyChanged(nameof(IsOpenRouterSelected));
                OnPropertyChanged(nameof(IsOpenAiCompatibleSelected));
                OnPropertyChanged(nameof(IsOllamaSelected));
                OnPropertyChanged(nameof(CanGenerateChecklist));
                GenerateChecklistCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Result of the last connection test, shown next to the fields.</summary>
    public string AiStatus
    {
        get => _aiStatus;
        private set => SetProperty(ref _aiStatus, value);
    }

    public bool IsAiConnected
    {
        get => _isAiConnected;
        private set => SetProperty(ref _isAiConnected, value);
    }

    /// <summary>The last result is no longer true after a change, so it is removed.</summary>
    private bool SetAiField(ref string field, string value, [CallerMemberName] string? propertyName = null)
    {
        if (!SetProperty(ref field, value, propertyName))
            return false;
        _aiTestCts?.Cancel();
        IsAiConnected = false;
        AiStatus = string.Empty;
        if (propertyName is not (nameof(GeminiModel) or nameof(OpenRouterModel) or nameof(OpenAiModel) or nameof(OllamaModel)))
        {
            // Another service, address or key can have other models.
            _aiModelsCts?.Cancel();
            _aiModelsCts = null;
            AiModels = [];
        }
        return true;
    }

    /// <summary>Models of the chosen service. The user can also write one that is not here.</summary>
    public IReadOnlyList<string> AiModels
    {
        get => _aiModels;
        private set => SetProperty(ref _aiModels, value);
    }

    /// <summary>Asks for the models when the user opens the list, once for each service, address and key.</summary>
    public async Task LoadAiModelsAsync()
    {
        if (AiModels.Count > 0 || _aiModelsCts is not null)
            return;

        var cts = _aiModelsCts = new CancellationTokenSource();
        AiStatus = L.T("Buscando modelos...");
        try
        {
            var models = await _guideService.ListAiModelsAsync(BuildCurrentSettings(), cts.Token);
            if (cts.IsCancellationRequested)
                return;
            AiModels = models;
            AiStatus = string.Empty;
        }
        catch (OperationCanceledException)
        {
            // The user changed the service, which already removed the status.
        }
        catch (AiSummaryException ex)
        {
            if (!cts.IsCancellationRequested)
                AiStatus = ex.Message;
        }
        finally
        {
            if (_aiModelsCts == cts)
                _aiModelsCts = null;
        }
    }

    public bool IsGeminiSelected => string.Equals(AiProvider, AiGuideSummarizer.ProviderGemini, StringComparison.OrdinalIgnoreCase);
    public bool IsOpenRouterSelected => string.Equals(AiProvider, AiGuideSummarizer.ProviderOpenRouter, StringComparison.OrdinalIgnoreCase);
    public bool IsOpenAiCompatibleSelected => string.Equals(AiProvider, AiGuideSummarizer.ProviderOpenAiCompatible, StringComparison.OrdinalIgnoreCase);
    public bool IsOllamaSelected => string.Equals(AiProvider, AiGuideSummarizer.ProviderOllama, StringComparison.OrdinalIgnoreCase);

    public string GeminiApiKey
    {
        get => _geminiApiKey;
        set => SetAiField(ref _geminiApiKey, value);
    }

    public string GeminiModel
    {
        get => _geminiModel;
        set => SetAiField(ref _geminiModel, value);
    }

    public string OpenRouterApiKey
    {
        get => _openRouterApiKey;
        set => SetAiField(ref _openRouterApiKey, value);
    }

    public string OpenRouterModel
    {
        get => _openRouterModel;
        set => SetAiField(ref _openRouterModel, value);
    }

    public string OpenAiEndpoint
    {
        get => _openAiEndpoint;
        set => SetAiField(ref _openAiEndpoint, value);
    }

    public string OpenAiApiKey
    {
        get => _openAiApiKey;
        set => SetAiField(ref _openAiApiKey, value);
    }

    public string OpenAiModel
    {
        get => _openAiModel;
        set => SetAiField(ref _openAiModel, value);
    }

    public string OllamaEndpoint
    {
        get => _ollamaEndpoint;
        set => SetAiField(ref _ollamaEndpoint, value);
    }

    public string OllamaModel
    {
        get => _ollamaModel;
        set => SetAiField(ref _ollamaModel, value);
    }

    public bool ShowApiKeys
    {
        get => _showApiKeys;
        set => SetProperty(ref _showApiKeys, value);
    }

    public string GameSearchQuery
    {
        get => _gameSearchQuery;
        set
        {
            if (SetProperty(ref _gameSearchQuery, value))
            {
                OnPropertyChanged(nameof(HasGameSearchQuery));
                if (!_isShowingStoreResults)
                    ApplyGameFilter();
            }
        }
    }

    public bool HasGameSearchQuery => !string.IsNullOrWhiteSpace(GameSearchQuery) || IsShowingStoreResults;

    public bool IsShowingStoreResults
    {
        get => _isShowingStoreResults;
        set
        {
            if (SetProperty(ref _isShowingStoreResults, value))
                OnPropertyChanged(nameof(HasGameSearchQuery));
        }
    }

    public bool OnlyInstalledGamesFilter
    {
        get => _onlyInstalledGamesFilter;
        set
        {
            if (SetProperty(ref _onlyInstalledGamesFilter, value) && !IsShowingStoreResults)
                ApplyGameFilter();
        }
    }

    public bool IsAlwaysOnTop
    {
        get => _isAlwaysOnTop;
        set => SetProperty(ref _isAlwaysOnTop, value);
    }

    public bool IsCompactMode
    {
        get => _isCompactMode;
        set
        {
            if (SetProperty(ref _isCompactMode, value))
            {
                OnPropertyChanged(nameof(WindowMinWidth));
                OnPropertyChanged(nameof(IsGamesPanelVisible));
            }
        }
    }

    public bool IsGamesPanelOpen
    {
        get => _isGamesPanelOpen;
        set
        {
            if (SetProperty(ref _isGamesPanelOpen, value))
                OnPropertyChanged(nameof(IsGamesPanelVisible));
        }
    }

    public bool IsGamesPanelVisible => IsGamesPanelOpen && !IsCompactMode;

    public double WindowMinWidth => IsCompactMode ? 720 : 1020;

    public bool IsFriendCompareExpanded
    {
        get => _isFriendCompareExpanded;
        set => SetProperty(ref _isFriendCompareExpanded, value);
    }

    public string ToastMessage
    {
        get => _toastMessage;
        set
        {
            if (SetProperty(ref _toastMessage, value))
                OnPropertyChanged(nameof(HasToast));
        }
    }

    public bool HasToast => !string.IsNullOrWhiteSpace(ToastMessage);

    public bool HasActiveFilters =>
        !string.IsNullOrWhiteSpace(AchievementFilterText) ||
        OnlyHiddenFilter ||
        (SelectedGameHasDlc && !ShowDlcAchievements) ||
        !string.Equals(SelectedTagFilter, "Todas", StringComparison.OrdinalIgnoreCase);

    public bool IsAutoRefreshEnabled
    {
        get => _isAutoRefreshEnabled;
        set
        {
            if (SetProperty(ref _isAutoRefreshEnabled, value))
            {
                if (value) _autoRefreshTimer.Start();
                else _autoRefreshTimer.Stop();
            }
        }
    }

    public string SelectedTagFilter
    {
        get => _selectedTagFilter;
        set
        {
            if (SetProperty(ref _selectedTagFilter, value))
            {
                OnPropertyChanged(nameof(HasActiveFilters));
                ApplyAchievementFilterAndSort();
            }
        }
    }

    public string FriendProfileInput
    {
        get => _friendProfileInput;
        set
        {
            if (SetProperty(ref _friendProfileInput, value))
                CompareWithFriendCommand.RaiseCanExecuteChanged();
        }
    }

    public string FriendComparisonSummary
    {
        get => _friendComparisonSummary;
        set
        {
            if (SetProperty(ref _friendComparisonSummary, value))
                OnPropertyChanged(nameof(HasFriendComparison));
        }
    }

    public bool HasFriendComparison => !string.IsNullOrWhiteSpace(FriendComparisonSummary);

    public AppUpdateInfo? AvailableUpdate
    {
        get => _availableUpdate;
        set
        {
            if (SetProperty(ref _availableUpdate, value))
            {
                OnPropertyChanged(nameof(HasAvailableUpdate));
                OnPropertyChanged(nameof(UpdateButtonText));
            }
        }
    }

    /// <summary>The new version is downloaded and checked. It installs when the app closes.</summary>
    public bool IsUpdateReady
    {
        get => _isUpdateReady;
        private set
        {
            if (SetProperty(ref _isUpdateReady, value))
                OnPropertyChanged(nameof(UpdateButtonText));
        }
    }

    public string UpdateButtonText => IsUpdateReady
        ? L.T("Reiniciar y actualizar")
        : L.T("Nueva versión {0}", AvailableUpdate?.LatestVersion);

    public string UpdateStatus
    {
        get => _updateStatus;
        private set => SetProperty(ref _updateStatus, value);
    }

    public string VersionText => L.T("Versión {0}", UpdateCheckerService.CurrentVersion);

    public bool AutoUpdate
    {
        get => _autoUpdate;
        set
        {
            if (!SetProperty(ref _autoUpdate, value) || !_areSettingsLoaded)
                return;
            _ = SaveSettingsAsync(BuildCurrentSettings());
            if (value)
            {
                _ = CheckForUpdatesAsync();
                return;
            }
            _updater?.Discard();
            IsUpdateReady = false;
            UpdateStatus = string.Empty;
        }
    }

    /// <summary>Codes of <see cref="LanguageOptions"/>, in the same order.</summary>
    private static readonly string[] LanguageCodes = [string.Empty, L.Spanish, L.English, L.Japanese];

    /// <summary>Each language is written in its own language, so its speakers can find it.</summary>
    public IReadOnlyList<string> LanguageOptions { get; } = [L.T("El del sistema"), "Español", "English", "日本語"];

    /// <summary>Chosen language, or empty to follow the system.</summary>
    public string Language => _language;

    public event Action? LanguageChanged;

    public int LanguageIndex
    {
        get => Math.Max(0, Array.IndexOf(LanguageCodes, _language));
        set
        {
            // The list sets -1 while it is being removed from the window.
            if (value >= 0 && value < LanguageCodes.Length && SetProperty(ref _language, LanguageCodes[value]) && _areSettingsLoaded)
                _ = ChangeLanguageAsync();
        }
    }

    private async Task ChangeLanguageAsync()
    {
        await SaveSettingsAsync(BuildCurrentSettings());
        // This ViewModel is replaced by a new one, so its background work must end.
        _achievementsCts?.Cancel();
        _guideCts?.Cancel();
        _batchGuidesCts?.Cancel();
        IsAutoRefreshEnabled = false;
        LanguageChanged?.Invoke();
    }

    /// <summary>Open tab of the settings: "account", "ai" or "app".</summary>
    public string SettingsTab
    {
        get => _settingsTab;
        set => SetProperty(ref _settingsTab, value);
    }

    public bool HasAvailableUpdate => AvailableUpdate is not null;

    public SteamGame? SelectedGame
    {
        get => _selectedGame;
        set
        {
            if (SetProperty(ref _selectedGame, value))
            {
                RefreshChecklistState();
                RefreshGameNoteState();
                OnPropertyChanged(nameof(HasSelectedGame));
                OnPropertyChanged(nameof(ListedGame));
                LaunchGameCommand.RaiseCanExecuteChanged();
                RefreshSelectedGuideCommand.RaiseCanExecuteChanged();
                FetchAllMissingGuidesCommand.RaiseCanExecuteChanged();
                ExportMissingGuidesCommand.RaiseCanExecuteChanged();
                CompareWithFriendCommand.RaiseCanExecuteChanged();
                ClearFriendComparison();
                // The achievements of the last game must not be seen, pinned or given a guide as if they were of this one.
                _achievementsCts?.Cancel();
                IsBusyAchievements = false;
                SelectedAchievement = null;
                _allAchievements = [];
                _selectedGameDlcs = [];
                SelectedGameHasDlc = false;
                NotifyAchievementSummaryChanged();
                ApplyAchievementFilterAndSort();
                if (value is not null)
                    _ = LoadAchievementsForSelectedGameAsync(value);
            }
        }
    }

    /// <summary>The open game for the list, which clears its selection when a search hides it. The game stays open.</summary>
    public SteamGame? ListedGame
    {
        get => SelectedGame is not null && DisplayedGames.Contains(SelectedGame) ? SelectedGame : null;
        set
        {
            if (value is not null)
                SelectedGame = value;
        }
    }

    public bool HasSelectedGame => SelectedGame is not null;

    public bool IsBusyGames
    {
        get => _isBusyGames;
        set
        {
            if (SetProperty(ref _isBusyGames, value))
                OnPropertyChanged(nameof(IsAnyBusy));
        }
    }

    public bool IsBusyAchievements
    {
        get => _isBusyAchievements;
        set
        {
            if (SetProperty(ref _isBusyAchievements, value))
                OnPropertyChanged(nameof(IsAnyBusy));
        }
    }

    public bool IsBatchFetchingGuides
    {
        get => _isBatchFetchingGuides;
        set
        {
            if (SetProperty(ref _isBatchFetchingGuides, value))
            {
                OnPropertyChanged(nameof(IsAnyBusy));
                FetchAllMissingGuidesCommand.RaiseCanExecuteChanged();
                CancelBatchGuidesCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsAnyBusy => IsBusyGames || IsBusyAchievements || IsBatchFetchingGuides;

    public AchievementFilterTab SelectedTab
    {
        get => _selectedTab;
        set
        {
            if (SetProperty(ref _selectedTab, value))
            {
                OnPropertyChanged(nameof(IsMissingTabSelected));
                OnPropertyChanged(nameof(IsUnlockedTabSelected));
                OnPropertyChanged(nameof(IsAllTabSelected));
                OnPropertyChanged(nameof(IsNotesTabSelected));
                ApplyAchievementFilterAndSort();
            }
        }
    }

    public bool IsMissingTabSelected => SelectedTab == AchievementFilterTab.Missing;
    public bool IsUnlockedTabSelected => SelectedTab == AchievementFilterTab.Unlocked;
    public bool IsAllTabSelected => SelectedTab == AchievementFilterTab.All;
    public bool IsNotesTabSelected => SelectedTab == AchievementFilterTab.Notes;

    public string AchievementFilterText
    {
        get => _achievementFilterText;
        set
        {
            if (SetProperty(ref _achievementFilterText, value))
            {
                OnPropertyChanged(nameof(HasActiveFilters));
                ApplyAchievementFilterAndSort();
            }
        }
    }

    public bool OnlyHiddenFilter
    {
        get => _onlyHiddenFilter;
        set
        {
            if (SetProperty(ref _onlyHiddenFilter, value))
            {
                OnPropertyChanged(nameof(HasActiveFilters));
                ApplyAchievementFilterAndSort();
            }
        }
    }

    /// <summary>True when the selected game has DLCs listed on Steam or any achievement identified as DLC.</summary>
    public bool SelectedGameHasDlc
    {
        get => _selectedGameHasDlc;
        private set
        {
            if (SetProperty(ref _selectedGameHasDlc, value))
                OnPropertyChanged(nameof(HasActiveFilters));
        }
    }

    /// <summary>Shows or hides DLC achievements (unowned DLCs are always hidden automatically).</summary>
    public bool ShowDlcAchievements
    {
        get => _showDlcAchievements;
        set
        {
            if (SetProperty(ref _showDlcAchievements, value))
            {
                OnPropertyChanged(nameof(HasActiveFilters));
                NotifyOverlayChanged();
                ApplyAchievementFilterAndSort();
            }
        }
    }

    public string SelectedSortOption
    {
        get => _selectedSortOption;
        set
        {
            if (SetProperty(ref _selectedSortOption, value))
                ApplyAchievementFilterAndSort();
        }
    }

    public AchievementItem? SelectedAchievement
    {
        get => _selectedAchievement;
        set
        {
            if (SetProperty(ref _selectedAchievement, value))
            {
                OnPropertyChanged(nameof(HasSelectedAchievement));
                NotifyOverlayChanged();
                RefreshChecklistState();
                RefreshSelectedGuideCommand.RaiseCanExecuteChanged();
                TogglePinAchievementCommand.RaiseCanExecuteChanged();
                TranslateGuideCommand.RaiseCanExecuteChanged();
                if (value is not null && SelectedGame is not null && value.Guide is null or { AiFailed: true } && !value.IsLoadingGuide)
                    _ = LoadGuideForAchievementAsync(SelectedGame, value, forceRefresh: false);
            }
        }
    }

    public bool HasSelectedAchievement => SelectedAchievement is not null;

    private IEnumerable<AchievementItem> OwnedScopeAchievements => _allAchievements.Where(a => !a.IsUnownedDlc);

    public int TotalCount => OwnedScopeAchievements.Count();
    public int UnlockedCount => OwnedScopeAchievements.Count(a => a.IsUnlocked);
    public int MissingCount => OwnedScopeAchievements.Count(a => !a.IsUnlocked);
    public double CompletionPercent => TotalCount == 0 ? 0.0 : (UnlockedCount * 100.0 / TotalCount);

    public string MissingTabHeader => L.T("Faltantes ({0})", MissingCount);
    public string UnlockedTabHeader => L.T("Desbloqueados ({0})", UnlockedCount);
    public string AllTabHeader => L.T("Todos ({0})", TotalCount);

    public string ProgressSummaryText => TotalCount == 0
        ? L.T("Selecciona un juego para ver tus logros.")
        : L.T("{0} / {1} logros desbloqueados ({2}%) • Te faltan {3}", UnlockedCount, TotalCount, CompletionPercent.ToString("0.0", CultureInfo.InvariantCulture), MissingCount);

    public string StatusMessage
    {
        get => _statusMessage;
        set => SetProperty(ref _statusMessage, value);
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        set
        {
            NeedsApiKey = false;
            if (SetProperty(ref _errorMessage, value))
                OnPropertyChanged(nameof(HasError));
        }
    }

    /// <summary>The current error would be solved with an API key, so the banner offers the guide to get one.</summary>
    public bool NeedsApiKey
    {
        get => _needsApiKey;
        private set => SetProperty(ref _needsApiKey, value);
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public async Task InitializeAsync()
    {
        _installedAppIds = LocalSteamLibraryService.GetInstalledAppIds(_steamLocator, out _);

        var settings = await _settingsService.LoadSettingsAsync();
        SteamProfileInput = settings.SteamProfileInput;
        SteamApiKey = settings.SteamApiKey;
        AiProvider = string.IsNullOrWhiteSpace(settings.AiProvider) ? AiGuideSummarizer.ProviderNone : settings.AiProvider;
        GeminiApiKey = settings.GeminiApiKey;
        GeminiModel = string.IsNullOrWhiteSpace(settings.GeminiModel) ? "gemini-3.1-flash-lite" : settings.GeminiModel;
        OllamaEndpoint = string.IsNullOrWhiteSpace(settings.OllamaEndpoint) ? "http://localhost:11434" : settings.OllamaEndpoint;
        OllamaModel = string.IsNullOrWhiteSpace(settings.OllamaModel) ? "llama3.2" : settings.OllamaModel;

        OpenRouterApiKey = settings.OpenRouterApiKey;
        var hasOpenAi = !string.IsNullOrWhiteSpace(settings.OpenAiEndpoint) || !string.IsNullOrWhiteSpace(settings.OpenAiApiKey);
        OpenAiEndpoint = hasOpenAi ? settings.OpenAiEndpoint : AppSettings.DefaultOpenAiEndpoint;
        OpenAiApiKey = settings.OpenAiApiKey;
        OpenAiModel = hasOpenAi ? settings.OpenAiModel : AppSettings.DefaultOpenAiModel;
        OpenRouterModel = string.IsNullOrWhiteSpace(settings.OpenRouterModel) ? AiGuideSummarizer.DefaultOpenRouterModel : settings.OpenRouterModel;
        AutoUpdate = settings.AutoUpdate;
        LanguageIndex = Array.IndexOf(LanguageCodes, settings.Language);
        LoadOverlaySettings(settings);
        await LoadChecklistsAsync();
        await LoadGameNotesAsync();
        _areSettingsLoaded = true;
        _ = CheckForUpdatesAsync();

        // Instant startup from local library cache
        var cachedGames = await _settingsService.LoadLibraryCacheAsync();
        if (cachedGames.Count > 0)
        {
            MarkInstalledGames(cachedGames);
            _userLibraryGames = cachedGames;
            ApplyGameFilter();
        }

        if (!string.IsNullOrWhiteSpace(SteamProfileInput))
        {
            IsSettingsExpanded = false;
            await ConnectAndLoadGamesAsync();

            // The user can open a game from the saved list while Steam answers.
            if (SelectedGame is null && settings.LastSelectedAppId is int lastAppId)
            {
                var match = DisplayedGames.FirstOrDefault(g => g.AppId == lastAppId);
                if (match is not null)
                    SelectedGame = match;
            }
        }
    }

    private async Task CheckForUpdatesAsync()
    {
        UpdateStatus = L.T("Buscando actualizaciones...");
        try
        {
            AvailableUpdate = await _updateChecker.CheckForUpdateAsync();
        }
        catch
        {
            UpdateStatus = L.T("No se pudo comprobar si hay una versión nueva.");
            return;
        }

        if (AvailableUpdate is null)
            UpdateStatus = L.T("Tienes la última versión.");
        else if (AutoUpdate && _updater?.CanInstall(AvailableUpdate) == true)
            await DownloadUpdateAsync(_updater, AvailableUpdate);
        else
            UpdateStatus = L.T("Hay una versión nueva: {0}.", AvailableUpdate.LatestVersion);
    }

    /// <summary>The button of the header: restarts, downloads, or opens the page if the app cannot replace itself.</summary>
    private async Task UpdateAsync()
    {
        if (AvailableUpdate is null)
            return;
        if (_updater?.CanInstall(AvailableUpdate) != true)
        {
            OpenExternalUrl(AvailableUpdate.ReleaseUrl);
            return;
        }

        if (!IsUpdateReady && !await DownloadUpdateAsync(_updater, AvailableUpdate))
        {
            OpenExternalUrl(AvailableUpdate.ReleaseUrl);
            return;
        }
        _updater.RestartRequested = true;
        _desktop.Close();
    }

    private async Task<bool> DownloadUpdateAsync(AppUpdater updater, AppUpdateInfo update)
    {
        UpdateStatus = L.T("Descargando la versión {0}...", update.LatestVersion);
        try
        {
            await updater.DownloadAsync(update);
            IsUpdateReady = true;
            UpdateStatus = L.T("La versión {0} está lista. Se instalará al cerrar la app.", update.LatestVersion);
            return true;
        }
        catch
        {
            UpdateStatus = L.T("No se pudo descargar la versión {0}. Se intentará de nuevo al abrir la app.", update.LatestVersion);
            return false;
        }
    }

    private async Task ConnectAndLoadGamesAsync()
    {
        ErrorMessage = null;
        if (string.IsNullOrWhiteSpace(SteamProfileInput))
        {
            ErrorMessage = L.T("Introduce tu SteamID64, enlace de perfil o nombre de usuario de Steam.");
            return;
        }

        IsBusyGames = true;
        StatusMessage = L.T("Conectando con Steam y cargando biblioteca...");
        try
        {
            var steamId = await _steamService.ResolveSteamId64Async(SteamProfileInput, SteamApiKey);
            ResolvedSteamId64 = steamId;
            _ = LoadConnectedAccountAsync(steamId);

            await SaveSettingsAsync(BuildCurrentSettings());

            _installedAppIds = LocalSteamLibraryService.GetInstalledAppIds(_steamLocator, out _);
            var (games, isLocal) = await LoadGamesAsync(steamId);
            MarkInstalledGames(games);
            _userLibraryGames = games;
            if (games.Count > 0)
                await _settingsService.SaveLibraryCacheAsync(games);

            _isShowingStoreResults = false;
            OnPropertyChanged(nameof(IsShowingStoreResults));
            // The account or the key can be another one, so the open game is loaded again.
            var openAppId = SelectedGame?.AppId;
            SelectedGame = null;
            ApplyGameFilter();
            SelectedGame = DisplayedGames.FirstOrDefault(g => g.AppId == openAppId);

            // Without games the user still needs the settings: the API key or another account.
            IsSettingsExpanded = _userLibraryGames.Count == 0;
            if (IsSettingsExpanded)
                SettingsTab = "account";
            var hasKey = !string.IsNullOrWhiteSpace(SteamApiKey);
            if (_userLibraryGames.Count == 0 && !hasKey)
            {
                ErrorMessage = L.T("No se pudo cargar tu biblioteca: Steam no la entrega sin una API Key y en este PC no hay datos de esa cuenta.");
                NeedsApiKey = true;
            }

            StatusMessage = isLocal
                ? L.T("Conectado ({0}). {1} juegos leídos de Steam en este PC.{2}", steamId, _userLibraryGames.Count, (hasKey ? "" : L.T(" Con una API Key verás también los que no has jugado.")))
                : _userLibraryGames.Count > 0
                ? L.T("Conectado ({0}). {1} juegos encontrados en tu biblioteca.", steamId, _userLibraryGames.Count)
                : !hasKey
                ? L.T("Conectado ({0}). Añade una API Key o busca un juego por nombre.", steamId)
                : L.T("Conectado ({0}). Tu lista de juegos está vacía o en privado; usa el buscador de arriba para buscar cualquier juego por nombre o AppID.", steamId);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            StatusMessage = L.T("No se pudo conectar con Steam.");
        }
        finally
        {
            IsBusyGames = false;
        }
    }

    private async Task LoadConnectedAccountAsync(string steamId)
    {
        // Until Steam answers: the name saved on this computer, or the SteamID.
        if (ConnectedAccount?.SteamId64 != steamId)
            ConnectedAccount = DetectedAccounts.FirstOrDefault(a => a.SteamId64 == steamId) ?? new SteamAccount(steamId, steamId);
        var profile = await _steamService.GetProfileAsync(steamId);
        if (profile is not null && ResolvedSteamId64 == steamId)
            ConnectedAccount = profile;
    }

    /// <summary>Asks Steam first. Without an answer, uses what the Steam client keeps on this computer.</summary>
    private async Task<(List<SteamGame> Games, bool IsLocal)> LoadGamesAsync(string steamId)
    {
        try
        {
            var games = await _steamService.GetUserGamesAsync(steamId, SteamApiKey);
            if (games.Count > 0)
                return (games, false);
        }
        catch
        {
            var games = await LoadLocalGamesAsync(steamId);
            if (games.Count == 0)
                throw;
            return (games, true);
        }

        var local = await LoadLocalGamesAsync(steamId);
        return (local, local.Count > 0);
    }

    private async Task<List<SteamGame>> LoadLocalGamesAsync(string steamId)
    {
        var played = await Task.Run(() => LocalSteamLibraryService.GetPlayedGames(_steamLocator, steamId));
        var names = await _steamService.GetStoreNamesAsync(played.Select(g => g.AppId));
        return played
            // Steam's own tools are installed but never played, and they are not in the store.
            .Where(g => names.ContainsKey(g.AppId) || (g.Name.Length > 0 && g.PlaytimeMinutes > 0))
            .Select(g => new SteamGame { AppId = g.AppId, Name = names.GetValueOrDefault(g.AppId, g.Name), PlaytimeMinutes = g.PlaytimeMinutes })
            .ToList();
    }

    private async Task<(List<AchievementItem> Items, bool IsLocal)> LoadAchievementsAsync(int appId, CancellationToken ct)
    {
        try
        {
            return (await _steamService.GetGameAchievementsAsync(ResolvedSteamId64, appId, SteamApiKey, ct), false);
        }
        catch when (!ct.IsCancellationRequested)
        {
            var steamId = ResolvedSteamId64;
            var items = await Task.Run(() => LocalSteamLibraryService.GetAchievements(_steamLocator, steamId, appId), ct);
            if (items.Count == 0)
                throw;

            var percentages = await _steamService.GetGlobalPercentagesAsync(appId, ct);
            foreach (var item in items)
                item.GlobalUnlockPercent = percentages.TryGetValue(item.ApiName, out var percent) ? percent : null;
            return (items, true);
        }
    }

    private async Task SearchStoreGamesAsync()
    {
        ErrorMessage = null;
        if (string.IsNullOrWhiteSpace(GameSearchQuery))
        {
            ShowLibraryGames();
            return;
        }

        IsBusyGames = true;
        StatusMessage = L.T("Buscando '{0}' en la tienda de Steam...", GameSearchQuery);
        try
        {
            var hits = await _steamService.SearchSteamStoreGamesAsync(GameSearchQuery);
            IsShowingStoreResults = true;
            ReplaceDisplayedGames(hits);

            StatusMessage = hits.Count > 0
                ? L.T("Se encontraron {0} juegos en Steam para '{1}'.", hits.Count, GameSearchQuery)
                : L.T("No se encontraron juegos en Steam para '{0}'.", GameSearchQuery);
        }
        catch (Exception ex)
        {
            ErrorMessage = L.T("Error al buscar en Steam Store: {0}", ex.Message);
        }
        finally
        {
            IsBusyGames = false;
        }
    }

    private void ShowLibraryGames()
    {
        IsShowingStoreResults = false;
        ApplyGameFilter();
    }

    private void ReplaceDisplayedGames(IEnumerable<SteamGame> games)
    {
        DisplayedGames.Clear();
        OnPropertyChanged(nameof(ListedGame));
        foreach (var g in games)
            DisplayedGames.Add(g.AppId == SelectedGame?.AppId ? SelectedGame : g);
        OnPropertyChanged(nameof(ListedGame));
        OnPropertyChanged(nameof(ShelfGames));
    }

    private void ApplyGameFilter()
    {
        var query = GameSearchQuery.Trim();
        IEnumerable<SteamGame> filtered = _userLibraryGames;

        if (OnlyInstalledGamesFilter)
            filtered = filtered.Where(g => g.IsInstalled);

        if (!string.IsNullOrEmpty(query))
        {
            filtered = filtered.Where(g =>
                g.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                g.AppId.ToString(CultureInfo.InvariantCulture).Contains(query, StringComparison.Ordinal));
        }

        ReplaceDisplayedGames(filtered.OrderByDescending(g => g.IsInstalled).ThenByDescending(g => g.PlaytimeMinutes));
    }

    private void MarkInstalledGames(List<SteamGame> games)
    {
        foreach (var g in games)
            g.IsInstalled = _installedAppIds.Contains(g.AppId);
    }

    /// <param name="preserveSelection">For the automatic refresh: keeps what the user sees, also when Steam fails.</param>
    private async Task LoadAchievementsForSelectedGameAsync(SteamGame game, bool preserveSelection = false)
    {
        if (string.IsNullOrWhiteSpace(ResolvedSteamId64))
        {
            ErrorMessage = L.T("Primero conecta tu perfil de Steam para comprobar tus logros.");
            return;
        }

        _achievementsCts?.Cancel();
        _achievementsCts = new CancellationTokenSource();
        var ct = _achievementsCts.Token;

        if (!preserveSelection)
            ErrorMessage = null;
        IsBusyAchievements = true;
        StatusMessage = L.T("Descargando logros de {0}...", game.Name);

        try
        {
            var achievementsTask = LoadAchievementsAsync(game.AppId, ct);
            var dlcsTask = _steamService.GetGameDlcsAsync(game.AppId, ct);
            await Task.WhenAll(achievementsTask, dlcsTask);
            var (items, isLocal) = await achievementsTask;
            if (ct.IsCancellationRequested) return;

            // Attach locally cached guides and user pins/tags
            var cache = await _settingsService.LoadGuidesCacheAsync(ct);
            var notes = await _settingsService.LoadNotesAsync(ct);
            foreach (var item in items)
            {
                var key = SettingsService.BuildCacheKey(game.AppId, item.ApiName);
                if (cache.TryGetValue(key, out var guide) && guide.Language == L.Language)
                    item.Guide = guide;
                if (notes.TryGetValue(key, out var note))
                {
                    item.IsPinned = note.IsPinned;
                    item.UserTag = note.Tag;
                }
            }

            var ownedTickets = LocalSteamLibraryService.GetOwnedAppTicketIds(_steamLocator, ResolvedSteamId64);
            var resolvedDlcs = DlcAchievementDetector.ResolveOwnership(game.AppId, await dlcsTask, ownedTickets);
            _selectedGameDlcs = resolvedDlcs;
            SelectedGameHasDlc = DlcAchievementDetector.ApplyDlcMetadata(game.Name, resolvedDlcs, items);

            ct.ThrowIfCancellationRequested();

            // Read now: the user can choose another achievement or compare with a friend while Steam answers.
            var prevApiName = preserveSelection ? SelectedAchievement?.ApiName : null;
            var previous = _allAchievements.ToLookup(a => a.ApiName, StringComparer.OrdinalIgnoreCase);
            foreach (var item in items)
                item.FriendUnlocked = previous[item.ApiName].FirstOrDefault()?.FriendUnlocked;

            ErrorMessage = null;
            _allAchievements = items;
            NotifyAchievementSummaryChanged();
            UpdateFriendSummary();

            await SaveSettingsAsync(BuildCurrentSettings(game), ct);
            ct.ThrowIfCancellationRequested();

            if (!preserveSelection)
                SelectedTab = MissingCount > 0 ? AchievementFilterTab.Missing : AchievementFilterTab.Unlocked;

            ApplyAchievementFilterAndSort();

            SelectedAchievement = !string.IsNullOrEmpty(prevApiName)
                ? DisplayedAchievements.FirstOrDefault(a => a.ApiName == prevApiName) ?? DisplayedAchievements.FirstOrDefault()
                : DisplayedAchievements.FirstOrDefault();

            StatusMessage = MissingCount > 0
                ? L.T("{0}: {1} completados, te faltan {2} logros.", game.Name, UnlockedCount, MissingCount)
                : L.T("¡Felicidades! Tienes el 100% de los logros de {0} ({1}/{2}).", game.Name, UnlockedCount, TotalCount);
            if (isLocal)
                StatusMessage += L.T(" Datos de Steam en este PC.");
        }
        catch when (ct.IsCancellationRequested)
        {
            // Ignore superseded load
        }
        catch (Exception) when (preserveSelection)
        {
            StatusMessage = L.T("No se pudieron actualizar los logros de {0}. Se intentará de nuevo en un minuto.", game.Name);
        }
        catch (Exception ex)
        {
            _allAchievements = new List<AchievementItem>();
            NotifyAchievementSummaryChanged();
            ApplyAchievementFilterAndSort();
            ErrorMessage = ex is OperationCanceledException ? L.T("Steam tardó demasiado en responder. Inténtalo de nuevo.") : ex.Message;
            NeedsApiKey = ex is SteamDataException && string.IsNullOrWhiteSpace(SteamApiKey);
            StatusMessage = L.T("No se pudieron cargar los logros de {0}.", game.Name);
        }
        finally
        {
            if (!ct.IsCancellationRequested)
                IsBusyAchievements = false;
        }
    }

    public void ApplyAchievementFilterAndSort()
    {
        IEnumerable<AchievementItem> query = OwnedScopeAchievements;

        query = SelectedTab switch
        {
            AchievementFilterTab.Missing => query.Where(a => !a.IsUnlocked),
            AchievementFilterTab.Unlocked => query.Where(a => a.IsUnlocked),
            _ => query
        };

        if (OnlyHiddenFilter)
            query = query.Where(a => a.IsHidden);

        if (!ShowDlcAchievements)
            query = query.Where(a => !a.IsDlc);

        query = SelectedTagFilter switch
        {
            "Solo fijados" => query.Where(a => a.IsPinned),
            "DLC" => query.Where(a => a.IsDlc || string.Equals(a.UserTag, "DLC", StringComparison.OrdinalIgnoreCase)),
            "Perdible" or "Multijugador" => query.Where(a => string.Equals(a.UserTag, SelectedTagFilter, StringComparison.OrdinalIgnoreCase)),
            _ => query
        };

        if (!string.IsNullOrWhiteSpace(AchievementFilterText))
        {
            var term = AchievementFilterText.Trim();
            query = query.Where(a =>
                a.DisplayName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                a.DisplayNameEnglish.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                a.Description.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        query = SelectedSortOption switch
        {
            "Más difíciles / raros primero (% global bajo)" => query
                .OrderByDescending(a => a.IsPinned)
                .ThenBy(a => a.GlobalUnlockPercent ?? double.MaxValue)
                .ThenBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase),
            "Alfabético (A - Z)" => query
                .OrderByDescending(a => a.IsPinned)
                .ThenBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase),
            "Fecha de desbloqueo (recientes)" => query
                .OrderByDescending(a => a.IsPinned)
                .ThenByDescending(a => a.UnlockTime ?? DateTimeOffset.MinValue)
                .ThenBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase),
            _ => query
                .OrderByDescending(a => a.IsPinned)
                .ThenByDescending(a => a.GlobalUnlockPercent ?? -1.0)
                .ThenBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase)
        };

        var prevSelected = SelectedAchievement;
        DisplayedAchievements.Clear();
        foreach (var item in query)
            DisplayedAchievements.Add(item);

        if (prevSelected is not null && DisplayedAchievements.Contains(prevSelected))
            SelectedAchievement = prevSelected;
    }

    private Task RefreshSelectedGuideAsync()
    {
        if (SelectedGame is null || SelectedAchievement is null)
            return Task.CompletedTask;

        return LoadGuideForAchievementAsync(SelectedGame, SelectedAchievement, forceRefresh: true);
    }

    private async Task LoadGuideForAchievementAsync(SteamGame game, AchievementItem achievement, bool forceRefresh)
    {
        _guideCts?.Cancel();
        _guideCts = new CancellationTokenSource();
        var ct = _guideCts.Token;

        achievement.GuideError = null;
        achievement.IsLoadingGuide = true;
        try
        {
            var guide = await _guideService.GetGuideForAchievementAsync(game, achievement, forceRefresh, BuildCurrentSettings(), ct);
            if (!ct.IsCancellationRequested)
            {
                achievement.Guide = guide;
                TranslateGuideCommand.RaiseCanExecuteChanged();
                RefreshChecklistState();
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by another selection
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested)
                achievement.GuideError = L.T("No se pudo cargar la guía: {0}", ex.Message);
        }
        finally
        {
            achievement.IsLoadingGuide = false;
        }
    }

    private async Task FetchAllMissingGuidesAsync()
    {
        if (SelectedGame is null)
            return;

        var missing = OwnedScopeAchievements.Where(a => !a.IsUnlocked && !a.HasGuide).ToList();
        if (missing.Count == 0)
        {
            StatusMessage = L.T("Todos los logros faltantes ya tienen su guía cargada.");
            return;
        }

        _batchGuidesCts?.Cancel();
        _batchGuidesCts = new CancellationTokenSource();
        var ct = _batchGuidesCts.Token;

        IsBatchFetchingGuides = true;
        var game = SelectedGame;
        int done = 0;

        try
        {
            foreach (var ach in missing)
            {
                ct.ThrowIfCancellationRequested();
                done++;
                StatusMessage = L.T("Buscando guía {0} de {1}: {2}...", done, missing.Count, ach.DisplayName);

                ach.IsLoadingGuide = true;
                try
                {
                    ach.Guide = await _guideService.GetGuideForAchievementAsync(game, ach, forceRefresh: false, BuildCurrentSettings(), ct);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    ach.GuideError = ex.Message;
                }
                finally
                {
                    ach.IsLoadingGuide = false;
                }

                await Task.Delay(450, ct);
            }

            StatusMessage = L.T("¡Listo! Se cargaron guías para {0} logros faltantes de {1}.", done, game.Name);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = L.T("Búsqueda masiva detenida ({0} de {1} procesados).", done, missing.Count);
        }
        finally
        {
            IsBatchFetchingGuides = false;
        }
    }

    private async Task ExportMissingGuidesAsync()
    {
        if (SelectedGame is null)
            return;

        var missing = OwnedScopeAchievements.Where(a => !a.IsUnlocked).ToList();
        if (missing.Count == 0)
            return;

        var safeName = string.Concat(SelectedGame.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var sb = new StringBuilder();
        sb.AppendLine(L.T("# Logros faltantes — {0} (AppID {1})", SelectedGame.Name, SelectedGame.AppId));
        sb.AppendLine();
        sb.AppendLine(L.T("Progreso: **{0} / {1}** ({2}%) • Faltan **{3}**", UnlockedCount, TotalCount, CompletionPercent.ToString("0.0", CultureInfo.InvariantCulture), MissingCount));
        sb.AppendLine();

        foreach (var ach in missing)
        {
            sb.AppendLine($"## ☐ {ach.DisplayName}");
            if (ach.HasDifferentEnglishName)
                sb.AppendLine(L.T("*Nombre en inglés:* {0}", ach.DisplayNameEnglish));
            sb.AppendLine(L.T("- **Rareza global:** {0}", ach.RarityLabel));
            sb.AppendLine(L.T("- **Descripción:** {0}", ach.EffectiveDescription));

            if (ach.Guide is not null)
            {
                sb.AppendLine();
                sb.AppendLine(L.T("### Pequeña guía"));
                sb.AppendLine(ach.Guide.SummaryText);

                if (ach.Guide.Sources.Count > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine(L.T("**Fuentes:**"));
                    foreach (var src in ach.Guide.Sources)
                        sb.AppendLine($"- [{src.Title}]({src.Url}) ({src.SourceName})");
                }
            }
            sb.AppendLine();
            sb.AppendLine("---");
            sb.AppendLine();
        }

        var savedAs = await _desktop.SaveTextAsync(
            L.T("Exportar logros faltantes y guías"),
            L.T("Logros_Faltantes_{0}.md", safeName),
            sb.ToString());
        if (savedAs is not null)
            StatusMessage = L.T("Checklist exportado en {0}", savedAs);
    }

    private void LaunchSelectedGame()
    {
        if (SelectedGame is null)
            return;
        OpenUri(SelectedGame.PlaySteamUrl);
    }

    private async Task TogglePinSelectedAchievementAsync()
    {
        if (SelectedGame is null || SelectedAchievement is null)
            return;

        SelectedAchievement.IsPinned = !SelectedAchievement.IsPinned;
        await _settingsService.SaveNoteAsync(
            SelectedGame.AppId,
            SelectedAchievement.ApiName,
            new AchievementNote { IsPinned = SelectedAchievement.IsPinned, Tag = SelectedAchievement.UserTag });
        SelectedGameHasDlc = DlcAchievementDetector.ApplyDlcMetadata(SelectedGame.Name, _selectedGameDlcs, _allAchievements);
        NotifyAchievementSummaryChanged();
        ApplyAchievementFilterAndSort();
    }

    private async Task SetSelectedAchievementTagAsync(string tag)
    {
        if (SelectedGame is null || SelectedAchievement is null)
            return;

        SelectedAchievement.UserTag = string.Equals(SelectedAchievement.UserTag, tag, StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : tag;

        await _settingsService.SaveNoteAsync(
            SelectedGame.AppId,
            SelectedAchievement.ApiName,
            new AchievementNote { IsPinned = SelectedAchievement.IsPinned, Tag = SelectedAchievement.UserTag });
        SelectedGameHasDlc = DlcAchievementDetector.ApplyDlcMetadata(SelectedGame.Name, _selectedGameDlcs, _allAchievements);
        NotifyAchievementSummaryChanged();
        ApplyAchievementFilterAndSort();
    }

    private async Task CompareWithFriendAsync()
    {
        if (SelectedGame is null || string.IsNullOrWhiteSpace(FriendProfileInput))
            return;

        ErrorMessage = null;
        StatusMessage = L.T("Comparando logros de {0} con '{1}'...", SelectedGame.Name, FriendProfileInput.Trim());
        try
        {
            var game = SelectedGame;
            var friendId = await _steamService.ResolveSteamId64Async(FriendProfileInput, SteamApiKey);
            var friendItems = await _steamService.GetGameAchievementsAsync(friendId, game.AppId, SteamApiKey);
            if (SelectedGame != game)
                return;
            var lookup = friendItems.ToDictionary(a => a.ApiName, a => a.IsUnlocked, StringComparer.OrdinalIgnoreCase);

            foreach (var item in _allAchievements)
                item.FriendUnlocked = lookup.TryGetValue(item.ApiName, out bool unlocked) && unlocked;

            UpdateFriendSummary();
            StatusMessage = L.T("Comparación completada ({0}).", FriendComparisonSummary);
        }
        catch (Exception ex)
        {
            ErrorMessage = L.T("No se pudo comparar con el amigo: {0}", ex.Message);
        }
    }

    private void UpdateFriendSummary()
    {
        if (_allAchievements.Any(a => a.HasFriendComparison))
            FriendComparisonSummary = L.T("Amigo: {0}/{1} • Faltan a ambos: {2}", _allAchievements.Count(a => a.FriendUnlocked == true), _allAchievements.Count, _allAchievements.Count(a => !a.IsUnlocked && a.FriendUnlocked != true));
    }

    private void ClearFriendComparison()
    {
        FriendComparisonSummary = string.Empty;
        foreach (var item in _allAchievements)
            item.FriendUnlocked = null;
    }

    private void TranslateSelectedGuide()
    {
        var text = SelectedAchievement?.Guide?.SummaryText;
        if (string.IsNullOrWhiteSpace(text))
            return;

        var trimmed = text.Length > 1500 ? text[..1500] : text;
        var url = $"https://translate.google.com/?sl=auto&tl={L.Language}&text={Uri.EscapeDataString(trimmed)}";
        OpenExternalUrl(url);
    }

    private async Task SaveAiSettingsAsync()
    {
        if (!await SaveSettingsAsync(BuildCurrentSettings()))
            return;
        ShowToast(L.T("Configuración de IA guardada"));
        if (AiProvider == AiGuideSummarizer.ProviderNone)
        {
            StatusMessage = L.T("IA desactivada (modo 100% sin IA).");
            return;
        }

        StatusMessage = L.T("Configuración de IA guardada ({0}). Pulsa 'Actualizar' en un logro para regenerar su guía.", L.T(AiProvider));
        using var cts = _aiTestCts = new CancellationTokenSource();
        IsAiConnected = false;
        AiStatus = L.T("Probando la conexión...");
        try
        {
            await _guideService.TestAiAsync(BuildCurrentSettings(), cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            IsAiConnected = true;
            AiStatus = L.T("Conexión correcta. La IA ya puede resumir tus guías.");
        }
        catch (OperationCanceledException)
        {
            // The user changed a field during the test, which already removed the status.
        }
        catch (AiSummaryException ex)
        {
            if (!cts.IsCancellationRequested)
                AiStatus = ex.Message;
        }
        finally
        {
            _aiTestCts = null;
        }
    }

    private async Task ClearAllDataAsync()
    {
        await _settingsService.ClearAllDataAsync();
        SteamProfileInput = string.Empty;
        SteamApiKey = string.Empty;
        SettingsTab = "account";
        ResolvedSteamId64 = string.Empty;
        ConnectedAccount = null;
        var defaults = new AppSettings();
        AiProvider = defaults.AiProvider;
        OpenAiEndpoint = defaults.OpenAiEndpoint;
        OpenAiModel = defaults.OpenAiModel;
        GeminiApiKey = string.Empty;
        OpenRouterApiKey = string.Empty;
        OpenAiApiKey = string.Empty;
        _userLibraryGames.Clear();
        _allAchievements.Clear();
        _selectedGameDlcs = [];
        SelectedGameHasDlc = false;
        ShowDlcAchievements = true;
        _checklists.Clear();
        _gameNotes.Clear();
        DisplayedGames.Clear();
        OnPropertyChanged(nameof(ShelfGames));
        DisplayedAchievements.Clear();
        SelectedGame = null;
        SelectedAchievement = null;
        RefreshChecklistState();
        RefreshGameNoteState();
        ResetOverlayToDefaults();
        ErrorMessage = null;
        FriendProfileInput = string.Empty;
        ClearFriendComparison();
        NotifyAchievementSummaryChanged();
        IsSettingsExpanded = true;
        ShowToast(L.T("Datos locales borrados"));
        StatusMessage = L.T("Configura tu perfil de Steam para comenzar.");
    }

    private void ClearAchievementFilters()
    {
        AchievementFilterText = string.Empty;
        OnlyHiddenFilter = false;
        ShowDlcAchievements = true;
        SelectedTagFilter = "Todas";
    }

    private void ShowToast(string message)
    {
        ToastMessage = message;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private async Task<bool> SaveSettingsAsync(AppSettings settings, CancellationToken ct = default)
    {
        if (await _settingsService.SaveSettingsAsync(settings, ct))
            return true;
        ErrorMessage = L.T("No se pudieron cifrar tus API keys, así que los ajustes no se guardaron.");
        return false;
    }

    private AppSettings BuildCurrentSettings(SteamGame? gameOverride = null)
    {
        var g = gameOverride ?? SelectedGame;
        var settings = new AppSettings
        {
            SteamProfileInput = SteamProfileInput.Trim(),
            SteamApiKey = SteamApiKey.Trim(),
            LastSelectedAppId = g?.AppId,
            LastSelectedGameName = g?.Name,
            AiProvider = AiProvider,
            GeminiApiKey = GeminiApiKey.Trim(),
            GeminiModel = string.IsNullOrWhiteSpace(GeminiModel) ? "gemini-3.1-flash-lite" : GeminiModel.Trim(),
            OpenRouterApiKey = OpenRouterApiKey.Trim(),
            OpenAiEndpoint = OpenAiEndpoint.Trim(),
            OpenAiApiKey = OpenAiApiKey.Trim(),
            OpenAiModel = OpenAiModel.Trim(),
            OpenRouterModel = string.IsNullOrWhiteSpace(OpenRouterModel) ? AiGuideSummarizer.DefaultOpenRouterModel : OpenRouterModel.Trim(),
            Language = _language,
            AutoUpdate = AutoUpdate,
            OllamaEndpoint = string.IsNullOrWhiteSpace(OllamaEndpoint) ? "http://localhost:11434" : OllamaEndpoint.Trim(),
            OllamaModel = string.IsNullOrWhiteSpace(OllamaModel) ? "llama3.2" : OllamaModel.Trim()
        };
        ApplyOverlaySettings(settings);
        return settings;
    }

    private void NotifyAchievementSummaryChanged()
    {
        NotifyOverlayChanged();
        OnPropertyChanged(nameof(TotalCount));
        OnPropertyChanged(nameof(UnlockedCount));
        OnPropertyChanged(nameof(MissingCount));
        OnPropertyChanged(nameof(CompletionPercent));
        OnPropertyChanged(nameof(MissingTabHeader));
        OnPropertyChanged(nameof(UnlockedTabHeader));
        OnPropertyChanged(nameof(AllTabHeader));
        OnPropertyChanged(nameof(ProgressSummaryText));
        FetchAllMissingGuidesCommand.RaiseCanExecuteChanged();
        ExportMissingGuidesCommand.RaiseCanExecuteChanged();
    }

    private void OpenExternalUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return;

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return;
        }

        OpenUri(uri.AbsoluteUri);
    }

    private void OpenUri(string uri)
    {
        try
        {
            _desktop.OpenUri(uri);
        }
        catch (Exception ex)
        {
            ErrorMessage = L.T("No se pudo abrir {0}: {1}", uri, ex.Message);
        }
    }

    private async Task CopyTextToClipboardAsync(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        await _desktop.CopyTextAsync(text);
        ShowToast(L.T("Enlace copiado al portapapeles"));
        StatusMessage = L.T("Enlace copiado al portapapeles");
    }
}
