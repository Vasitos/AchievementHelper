using System.Globalization;
using AchievementHelper.Localization;
using AchievementHelper.Models;
using AchievementHelper.Services;

namespace AchievementHelper.ViewModels;

/// <summary>
/// Checklist state and commands for collectibles, powers, or multi-step story achievements,
/// shared by the main window, the main overlay, and the separate checklist overlay.
/// </summary>
public sealed partial class MainViewModel
{
    private ChecklistGenerator _checklistGenerator = null!;
    private Func<SteamGame, AchievementItem, AchievementGuide, CancellationToken, Task<ChecklistSourceBundle>>? _checklistHarvester;
    private Dictionary<string, CollectibleChecklist> _checklists = new(StringComparer.OrdinalIgnoreCase);
    private CollectibleChecklist? _currentChecklist;
    private CancellationTokenSource? _checklistCts;
    private bool _isGeneratingChecklist;
    private string? _checklistError;
    private string _checklistFilterText = string.Empty;
    private bool _showOnlyPendingChecklistItems;
    private string _importChecklistUrlInput = string.Empty;
    private string _newChecklistItemText = string.Empty;

    public AsyncRelayCommand GenerateChecklistCommand { get; private set; } = null!;
    public AsyncRelayCommand ImportChecklistFromUrlCommand { get; private set; } = null!;
    public RelayCommand ImportReferenceLinkCommand { get; private set; } = null!;
    public RelayCommand AddManualChecklistItemCommand { get; private set; } = null!;
    public RelayCommand ToggleChecklistItemCommand { get; private set; } = null!;

    private void InitializeChecklist(ChecklistGenerator? checklistGenerator)
    {
        _checklistGenerator = checklistGenerator ?? new ChecklistGenerator(_guideService.AskAiAsync);
        _checklistHarvester = checklistGenerator is null ? _guideService.HarvestChecklistSourcesAsync : null;
        GenerateChecklistCommand = new AsyncRelayCommand(GenerateChecklistAsync, () => CanGenerateChecklist && !IsGeneratingChecklist);
        ImportChecklistFromUrlCommand = new AsyncRelayCommand(ImportChecklistFromUrlAsync, () => SelectedGame is not null && SelectedAchievement is not null && !IsGeneratingChecklist && !string.IsNullOrWhiteSpace(ImportChecklistUrlInput));
        ImportReferenceLinkCommand = new RelayCommand(p => { if (p is string url && !string.IsNullOrWhiteSpace(url)) { ImportChecklistUrlInput = url; ImportChecklistFromUrlCommand.Execute(null); } });
        AddManualChecklistItemCommand = new RelayCommand(_ => AddManualChecklistItem(), _ => SelectedGame is not null && SelectedAchievement is not null && !string.IsNullOrWhiteSpace(NewChecklistItemText));
        ToggleChecklistItemCommand = new RelayCommand(p => ToggleChecklistItem(p as ChecklistItem));
    }

    public CollectibleChecklist? CurrentChecklist { get => _currentChecklist; private set { if (SetProperty(ref _currentChecklist, value)) NotifyChecklistPropertiesChanged(); } }
    public bool HasChecklist => CurrentChecklist is { Items.Count: > 0 };
    public bool IsGeneratingChecklist { get => _isGeneratingChecklist; private set { if (SetProperty(ref _isGeneratingChecklist, value)) { GenerateChecklistCommand.RaiseCanExecuteChanged(); ImportChecklistFromUrlCommand.RaiseCanExecuteChanged(); } } }
    public string? ChecklistError { get => _checklistError; private set { if (SetProperty(ref _checklistError, value)) OnPropertyChanged(nameof(HasChecklistError)); } }
    public bool HasChecklistError => !string.IsNullOrWhiteSpace(ChecklistError);
    public bool CanGenerateChecklist => SelectedGame is not null && SelectedAchievement is { Guide: { Sources.Count: > 0 } };
    public string ChecklistButtonLabel => HasChecklist ? L.T("Regenerar checklist") : L.T("Generar checklist");
    public string ChecklistProgressText => CurrentChecklist is { Items.Count: > 0 } l ? $"{l.DoneCount}/{l.Items.Count}" : string.Empty;
    public string ChecklistSourceNotice => CurrentChecklist is { UsedAi: false } ? L.T("Extraído directamente de las guías encontradas.") : L.T("Generado por IA a partir de las fuentes; puede tener errores.");
    public IReadOnlyList<GuideSourceLink> ChecklistReferenceLinks => CurrentChecklist?.ReferenceLinks ?? [];
    public bool HasChecklistReferenceLinks => ChecklistReferenceLinks.Count > 0;
    public string ChecklistFilterText { get => _checklistFilterText; set { if (SetProperty(ref _checklistFilterText, value ?? string.Empty)) OnPropertyChanged(nameof(FilteredChecklistItems)); } }
    public bool ShowOnlyPendingChecklistItems { get => _showOnlyPendingChecklistItems; set { if (SetProperty(ref _showOnlyPendingChecklistItems, value)) OnPropertyChanged(nameof(FilteredChecklistItems)); } }
    public string ImportChecklistUrlInput { get => _importChecklistUrlInput; set { if (SetProperty(ref _importChecklistUrlInput, value ?? string.Empty)) ImportChecklistFromUrlCommand.RaiseCanExecuteChanged(); } }
    public string NewChecklistItemText { get => _newChecklistItemText; set { if (SetProperty(ref _newChecklistItemText, value ?? string.Empty)) AddManualChecklistItemCommand.RaiseCanExecuteChanged(); } }
    public bool HasChecklistSteamHint => !string.IsNullOrEmpty(ChecklistSteamHint);
    public bool HasChecklistCoverageNotice => !string.IsNullOrEmpty(ChecklistCoverageNotice);
    public IReadOnlyList<ChecklistItem> OverlayPendingChecklistItems => CurrentChecklist?.Items.Where(i => !i.Done).ToList() ?? [];
    public bool HasOverlayPendingChecklistItems => OverlayPendingChecklistItems.Count > 0;

    public string? ChecklistCoverageNotice =>
        CurrentChecklist is { Items.Count: > 0 } list && SelectedAchievement is not null
        && ChecklistGenerator.DetectExpectedCount(SelectedAchievement, SelectedAchievement.Guide) is int exp && list.Items.Count < exp
            ? L.T("Se encontraron {0} de ~{1} ítems en las fuentes. Puedes pulsar «+» en una guía de abajo o pegar una URL para completar los que faltan.", list.Items.Count, exp)
            : null;

    public IReadOnlyList<ChecklistItem> FilteredChecklistItems
    {
        get
        {
            if (CurrentChecklist is not { Items.Count: > 0 } list) return [];
            IEnumerable<ChecklistItem> items = ShowOnlyPendingChecklistItems ? list.Items.Where(i => !i.Done) : list.Items;
            var q = ChecklistFilterText.Trim();
            return (q.Length > 0 ? items.Where(i => i.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || i.Area.Contains(q, StringComparison.OrdinalIgnoreCase) || i.Hint.Contains(q, StringComparison.OrdinalIgnoreCase)) : items).ToList();
        }
    }

    public string? ChecklistSteamHint =>
        SelectedAchievement is { HasProgress: true } a
            ? L.T("Steam indica {0}/{1}", a.ProgressCurrent!.Value.ToString("0.##", CultureInfo.InvariantCulture), a.ProgressMax!.Value.ToString("0.##", CultureInfo.InvariantCulture))
            : CurrentChecklist is { SteamCounter: int c, SteamCounterTarget: > 0 and int t } ? L.T("Steam indica {0}/{1}", c, t) : null;

    private async Task LoadChecklistsAsync()
    {
        _checklists = await _settingsService.LoadChecklistsAsync();
        RefreshChecklistState();
    }

    private void RefreshChecklistState()
    {
        _checklistCts?.Cancel();
        ChecklistError = null;
        _checklistFilterText = string.Empty;
        OnPropertyChanged(nameof(ChecklistFilterText));

        if (SelectedGame is not null && SelectedAchievement is not null
            && _checklists.TryGetValue(SettingsService.BuildCacheKey(SelectedGame.AppId, SelectedAchievement.ApiName), out var list))
        {
            if (SelectedAchievement.IsUnlocked) foreach (var item in list.Items) item.Done = true;
            if (ReferenceEquals(CurrentChecklist, list)) NotifyChecklistPropertiesChanged(); else CurrentChecklist = list;
        }
        else CurrentChecklist = null;

        NotifyChecklistPropertiesChanged();
    }

    private Task GenerateChecklistAsync() => SelectedAchievement is { Guide: { } guide }
        ? RunChecklistWorkflowAsync(
            (game, ach, siblings, ct) => _checklistHarvester is not null
                ? HarvestAndGenerateAsync(game, ach, siblings, () => _checklistHarvester(game, ach, guide, ct), ct)
                : _checklistGenerator.GenerateAsync(game.AppId, ach, guide, BuildCurrentSettings(), ct),
            appendOnly: false,
            emptyError: L.T("No se pudo crear la checklist a partir de las fuentes de esta guía."),
            formatError: msg => L.T("No se pudo crear la checklist: {0}", msg))
        : Task.CompletedTask;

    private Task ImportChecklistFromUrlAsync()
    {
        var url = ImportChecklistUrlInput.Trim();
        return url.Length == 0 ? Task.CompletedTask : RunChecklistWorkflowAsync(
            async (game, ach, siblings, ct) =>
            {
                var bundle = await _guideService.HarvestChecklistFromUrlAsync(url, ach, ct);
                if (bundle is null) { ChecklistError = L.T("No se pudo leer ninguna lista desde ese enlace."); return null; }
                return await _checklistGenerator.GenerateFromBundleAsync(game.AppId, ach, bundle, BuildCurrentSettings(), siblings, ct);
            },
            appendOnly: true,
            emptyError: L.T("No se encontraron ítems válidos en ese enlace."),
            formatError: msg => L.T("No se pudo importar la checklist: {0}", msg),
            onSuccess: () => ImportChecklistUrlInput = string.Empty);
    }

    private async Task<CollectibleChecklist?> HarvestAndGenerateAsync(
        SteamGame game, AchievementItem ach, List<string> siblings, Func<Task<ChecklistSourceBundle>> harvest, CancellationToken ct) =>
        await _checklistGenerator.GenerateFromBundleAsync(game.AppId, ach, await harvest(), BuildCurrentSettings(), siblings, ct);

    private async Task RunChecklistWorkflowAsync(
        Func<SteamGame, AchievementItem, List<string>, CancellationToken, Task<CollectibleChecklist?>> produce,
        bool appendOnly, string emptyError, Func<string, string> formatError, Action? onSuccess = null)
    {
        var (game, ach) = (SelectedGame, SelectedAchievement);
        if (game is null || ach is null) return;

        _checklistCts?.Cancel();
        var cts = _checklistCts = new CancellationTokenSource();
        var ct = cts.Token;
        ChecklistError = null;
        IsGeneratingChecklist = true;

        bool StillSelected() => !ct.IsCancellationRequested && SelectedGame?.AppId == game.AppId && ReferenceEquals(SelectedAchievement, ach);
        try
        {
            var siblings = _allAchievements.Where(a => !ReferenceEquals(a, ach)).SelectMany(a => new[] { a.DisplayName, a.DisplayNameEnglish }).Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
            var generated = await produce(game, ach, siblings, ct);
            if (!StillSelected()) return;
            if (generated is null) { ChecklistError ??= emptyError; return; }
            if (ach.IsUnlocked) foreach (var item in generated.Items) item.Done = true;

            var key = SettingsService.BuildCacheKey(game.AppId, ach.ApiName);
            var finalChecklist = _checklists.TryGetValue(key, out var existing)
                ? ChecklistGenerator.MergePreservingProgress(existing, generated, appendOnly)
                : generated;

            _checklists[key] = finalChecklist;
            await _settingsService.SaveChecklistAsync(finalChecklist, ct);
            if (StillSelected()) { CurrentChecklist = finalChecklist; onSuccess?.Invoke(); }
        }
        catch (OperationCanceledException) { }
        catch (AiSummaryException ex) { if (StillSelected()) ChecklistError = ex.Message; }
        catch (Exception ex) { if (StillSelected()) ChecklistError = formatError(ex.Message); }
        finally { if (ReferenceEquals(_checklistCts, cts)) IsGeneratingChecklist = false; }
    }

    private void AddManualChecklistItem()
    {
        var (game, ach, text) = (SelectedGame, SelectedAchievement, NewChecklistItemText.Trim());
        if (game is null || ach is null || text.Length == 0) return;

        var key = SettingsService.BuildCacheKey(game.AppId, ach.ApiName);
        if (!_checklists.TryGetValue(key, out var list))
            _checklists[key] = list = new CollectibleChecklist { AppId = game.AppId, AchievementApiName = ach.ApiName, UsedAi = false };

        list.Items.Add(new ChecklistItem { Name = text, Done = ach.IsUnlocked });
        NewChecklistItemText = string.Empty;
        if (ReferenceEquals(CurrentChecklist, list)) NotifyChecklistPropertiesChanged(); else CurrentChecklist = list;
        _ = _settingsService.SaveChecklistAsync(list);
    }

    private void ToggleChecklistItem(ChecklistItem? item)
    {
        if (item is null || CurrentChecklist is null) return;
        item.Done = !item.Done;
        NotifyChecklistPropertiesChanged();
        _ = _settingsService.SaveChecklistAsync(CurrentChecklist);
    }

    private void NotifyChecklistPropertiesChanged()
    {
        foreach (var prop in new[]
        {
            nameof(HasChecklist), nameof(ShowEmbeddedChecklistInOverlay), nameof(ChecklistButtonLabel),
            nameof(ChecklistProgressText), nameof(ChecklistSourceNotice), nameof(ChecklistCoverageNotice),
            nameof(HasChecklistCoverageNotice), nameof(ChecklistReferenceLinks), nameof(HasChecklistReferenceLinks),
            nameof(FilteredChecklistItems), nameof(ChecklistSteamHint), nameof(HasChecklistSteamHint),
            nameof(OverlayPendingChecklistItems), nameof(HasOverlayPendingChecklistItems), nameof(CanGenerateChecklist)
        })
            OnPropertyChanged(prop);
        GenerateChecklistCommand.RaiseCanExecuteChanged();
        ImportChecklistFromUrlCommand.RaiseCanExecuteChanged();
        AddManualChecklistItemCommand.RaiseCanExecuteChanged();
    }
}
