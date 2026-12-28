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
        if (checklistGenerator is null)
        {
            _checklistGenerator = new ChecklistGenerator(_guideService.AskAiAsync);
            _checklistHarvester = _guideService.HarvestChecklistSourcesAsync;
        }
        else
        {
            _checklistGenerator = checklistGenerator;
            _checklistHarvester = null;
        }

        GenerateChecklistCommand = new AsyncRelayCommand(GenerateChecklistAsync, () => CanGenerateChecklist && !IsGeneratingChecklist);
        ImportChecklistFromUrlCommand = new AsyncRelayCommand(ImportChecklistFromUrlAsync, () => SelectedGame is not null && SelectedAchievement is not null && !IsGeneratingChecklist && !string.IsNullOrWhiteSpace(ImportChecklistUrlInput));
        ImportReferenceLinkCommand = new RelayCommand(param =>
        {
            if (param is string url && !string.IsNullOrWhiteSpace(url))
            {
                ImportChecklistUrlInput = url;
                ImportChecklistFromUrlCommand.Execute(null);
            }
        });
        AddManualChecklistItemCommand = new RelayCommand(_ => AddManualChecklistItem(), _ => SelectedGame is not null && SelectedAchievement is not null && !string.IsNullOrWhiteSpace(NewChecklistItemText));
        ToggleChecklistItemCommand = new RelayCommand(param => ToggleChecklistItem(param as ChecklistItem));
    }

    public CollectibleChecklist? CurrentChecklist
    {
        get => _currentChecklist;
        private set
        {
            if (SetProperty(ref _currentChecklist, value))
                NotifyChecklistPropertiesChanged();
        }
    }

    public bool HasChecklist => CurrentChecklist is { Items.Count: > 0 };

    public bool IsGeneratingChecklist
    {
        get => _isGeneratingChecklist;
        private set
        {
            if (SetProperty(ref _isGeneratingChecklist, value))
            {
                GenerateChecklistCommand.RaiseCanExecuteChanged();
                ImportChecklistFromUrlCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string ImportChecklistUrlInput
    {
        get => _importChecklistUrlInput;
        set
        {
            if (SetProperty(ref _importChecklistUrlInput, value ?? string.Empty))
                ImportChecklistFromUrlCommand.RaiseCanExecuteChanged();
        }
    }

    public string NewChecklistItemText
    {
        get => _newChecklistItemText;
        set
        {
            if (SetProperty(ref _newChecklistItemText, value ?? string.Empty))
                AddManualChecklistItemCommand.RaiseCanExecuteChanged();
        }
    }

    public string? ChecklistError
    {
        get => _checklistError;
        private set
        {
            if (SetProperty(ref _checklistError, value))
                OnPropertyChanged(nameof(HasChecklistError));
        }
    }

    public bool HasChecklistError => !string.IsNullOrWhiteSpace(ChecklistError);

    /// <summary>
    /// Available for any achievement whose guide has sources (collectibles, powers, or multi-step story/decision achievements).
    /// Works even when AI is turned off because structured extraction parses numbered guides directly.
    /// </summary>
    public bool CanGenerateChecklist =>
        SelectedGame is not null
        && SelectedAchievement is { Guide: { Sources.Count: > 0 } };

    public string ChecklistButtonLabel =>
        HasChecklist ? L.T("Regenerar checklist") : L.T("Generar checklist");

    public string ChecklistProgressText =>
        CurrentChecklist is { Items.Count: > 0 } list
            ? $"{list.DoneCount}/{list.Items.Count}"
            : string.Empty;

    public string ChecklistSourceNotice =>
        CurrentChecklist is { UsedAi: false }
            ? L.T("Extraído directamente de las guías encontradas.")
            : L.T("Generado por IA a partir de las fuentes; puede tener errores.");

    public string? ChecklistCoverageNotice
    {
        get
        {
            if (CurrentChecklist is not { Items.Count: > 0 } list || SelectedAchievement is null)
                return null;
            var expected = ChecklistGenerator.DetectExpectedCount(SelectedAchievement, SelectedAchievement.Guide);
            if (expected is int exp && list.Items.Count < exp)
                return L.T("Se encontraron {0} de ~{1} ítems en las fuentes. Puedes pulsar «+» en una guía de abajo o pegar una URL para completar los que faltan.", list.Items.Count, exp);
            return null;
        }
    }

    public bool HasChecklistCoverageNotice => !string.IsNullOrEmpty(ChecklistCoverageNotice);

    public IReadOnlyList<GuideSourceLink> ChecklistReferenceLinks =>
        CurrentChecklist?.ReferenceLinks ?? [];

    public bool HasChecklistReferenceLinks => ChecklistReferenceLinks.Count > 0;

    public string ChecklistFilterText
    {
        get => _checklistFilterText;
        set
        {
            if (SetProperty(ref _checklistFilterText, value ?? string.Empty))
                OnPropertyChanged(nameof(FilteredChecklistItems));
        }
    }

    public bool ShowOnlyPendingChecklistItems
    {
        get => _showOnlyPendingChecklistItems;
        set
        {
            if (SetProperty(ref _showOnlyPendingChecklistItems, value))
                OnPropertyChanged(nameof(FilteredChecklistItems));
        }
    }

    public IReadOnlyList<ChecklistItem> FilteredChecklistItems
    {
        get
        {
            if (CurrentChecklist is not { Items.Count: > 0 } list)
                return [];

            IEnumerable<ChecklistItem> items = list.Items;
            if (ShowOnlyPendingChecklistItems)
                items = items.Where(i => !i.Done);

            var query = ChecklistFilterText.Trim();
            if (query.Length > 0)
            {
                items = items.Where(i =>
                    i.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || i.Area.Contains(query, StringComparison.OrdinalIgnoreCase)
                    || i.Hint.Contains(query, StringComparison.OrdinalIgnoreCase));
            }

            return items.ToList();
        }
    }

    public string? ChecklistSteamHint
    {
        get
        {
            var achievement = SelectedAchievement;
            if (achievement is { HasProgress: true })
            {
                var current = achievement.ProgressCurrent!.Value.ToString("0.##", CultureInfo.InvariantCulture);
                var target = achievement.ProgressMax!.Value.ToString("0.##", CultureInfo.InvariantCulture);
                return L.T("Steam indica {0}/{1}", current, target);
            }

            if (CurrentChecklist is { SteamCounter: int c, SteamCounterTarget: > 0 and int t })
                return L.T("Steam indica {0}/{1}", c, t);

            return null;
        }
    }

    public bool HasChecklistSteamHint => !string.IsNullOrEmpty(ChecklistSteamHint);

    public IReadOnlyList<ChecklistItem> OverlayPendingChecklistItems =>
        CurrentChecklist?.Items.Where(i => !i.Done).ToList() ?? [];

    public bool HasOverlayPendingChecklistItems => OverlayPendingChecklistItems.Count > 0;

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

        if (SelectedGame is null || SelectedAchievement is null)
        {
            CurrentChecklist = null;
            OnPropertyChanged(nameof(CanGenerateChecklist));
            OnPropertyChanged(nameof(ChecklistButtonLabel));
            OnPropertyChanged(nameof(ChecklistSteamHint));
            OnPropertyChanged(nameof(HasChecklistSteamHint));
            GenerateChecklistCommand.RaiseCanExecuteChanged();
            return;
        }

        var key = SettingsService.BuildCacheKey(SelectedGame.AppId, SelectedAchievement.ApiName);
        if (_checklists.TryGetValue(key, out var list))
        {
            if (SelectedAchievement.IsUnlocked)
            {
                foreach (var item in list.Items)
                    item.Done = true;
            }

            if (ReferenceEquals(CurrentChecklist, list))
                NotifyChecklistPropertiesChanged();
            else
                CurrentChecklist = list;
        }
        else
        {
            CurrentChecklist = null;
        }

        OnPropertyChanged(nameof(CanGenerateChecklist));
        OnPropertyChanged(nameof(ChecklistButtonLabel));
        OnPropertyChanged(nameof(ChecklistSteamHint));
        OnPropertyChanged(nameof(HasChecklistSteamHint));
        GenerateChecklistCommand.RaiseCanExecuteChanged();
    }

    private async Task GenerateChecklistAsync()
    {
        var game = SelectedGame;
        var achievement = SelectedAchievement;
        if (game is null || achievement is not { Guide: { } guide })
            return;

        _checklistCts?.Cancel();
        var cts = new CancellationTokenSource();
        _checklistCts = cts;
        var ct = cts.Token;

        ChecklistError = null;
        IsGeneratingChecklist = true;
        try
        {
            CollectibleChecklist? generated;
            var siblingNames = _allAchievements
                .Where(a => !ReferenceEquals(a, achievement))
                .SelectMany(a => new[] { a.DisplayName, a.DisplayNameEnglish })
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .ToList();

            if (_checklistHarvester is not null)
            {
                var bundle = await _checklistHarvester(game, achievement, guide, ct);
                generated = await _checklistGenerator.GenerateFromBundleAsync(game.AppId, achievement, bundle, BuildCurrentSettings(), siblingNames, ct);
            }
            else
            {
                generated = await _checklistGenerator.GenerateAsync(game.AppId, achievement, guide, BuildCurrentSettings(), ct);
            }

            if (ct.IsCancellationRequested || SelectedGame?.AppId != game.AppId || !ReferenceEquals(SelectedAchievement, achievement))
                return;

            if (generated is null)
            {
                ChecklistError = L.T("No se pudo crear la checklist a partir de las fuentes de esta guía.");
                return;
            }

            if (achievement.IsUnlocked)
            {
                foreach (var item in generated.Items)
                    item.Done = true;
            }

            var key = SettingsService.BuildCacheKey(game.AppId, achievement.ApiName);
            if (_checklists.TryGetValue(key, out var existing))
                generated = ChecklistGenerator.MergePreservingProgress(existing, generated, appendOnly: false);

            _checklists[key] = generated;
            await _settingsService.SaveChecklistAsync(generated, ct);
            if (!ct.IsCancellationRequested && SelectedGame?.AppId == game.AppId && ReferenceEquals(SelectedAchievement, achievement))
                CurrentChecklist = generated;
        }
        catch (OperationCanceledException)
        {
            // Superseded by a game or achievement switch.
        }
        catch (AiSummaryException ex)
        {
            if (!ct.IsCancellationRequested && SelectedGame?.AppId == game.AppId && ReferenceEquals(SelectedAchievement, achievement))
                ChecklistError = ex.Message;
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested && SelectedGame?.AppId == game.AppId && ReferenceEquals(SelectedAchievement, achievement))
                ChecklistError = L.T("No se pudo crear la checklist: {0}", ex.Message);
        }
        finally
        {
            if (ReferenceEquals(_checklistCts, cts))
                IsGeneratingChecklist = false;
        }
    }

    private async Task ImportChecklistFromUrlAsync()
    {
        var game = SelectedGame;
        var achievement = SelectedAchievement;
        var url = ImportChecklistUrlInput.Trim();
        if (game is null || achievement is null || string.IsNullOrWhiteSpace(url))
            return;

        _checklistCts?.Cancel();
        var cts = new CancellationTokenSource();
        _checklistCts = cts;
        var ct = cts.Token;

        ChecklistError = null;
        IsGeneratingChecklist = true;
        try
        {
            var bundle = await _guideService.HarvestChecklistFromUrlAsync(url, achievement, ct);
            if (ct.IsCancellationRequested || SelectedGame?.AppId != game.AppId || !ReferenceEquals(SelectedAchievement, achievement))
                return;

            if (bundle is null)
            {
                ChecklistError = L.T("No se pudo leer ninguna lista desde ese enlace.");
                return;
            }

            var siblingNames = _allAchievements
                .Where(a => !ReferenceEquals(a, achievement))
                .SelectMany(a => new[] { a.DisplayName, a.DisplayNameEnglish })
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .ToList();

            var imported = await _checklistGenerator.GenerateFromBundleAsync(game.AppId, achievement, bundle, BuildCurrentSettings(), siblingNames, ct);
            if (ct.IsCancellationRequested || SelectedGame?.AppId != game.AppId || !ReferenceEquals(SelectedAchievement, achievement))
                return;

            if (imported is null)
            {
                ChecklistError = L.T("No se encontraron ítems válidos en ese enlace.");
                return;
            }

            var key = SettingsService.BuildCacheKey(game.AppId, achievement.ApiName);
            var finalChecklist = _checklists.TryGetValue(key, out var existing)
                ? ChecklistGenerator.MergePreservingProgress(existing, imported, appendOnly: true)
                : imported;

            _checklists[key] = finalChecklist;
            await _settingsService.SaveChecklistAsync(finalChecklist, ct);
            if (!ct.IsCancellationRequested && SelectedGame?.AppId == game.AppId && ReferenceEquals(SelectedAchievement, achievement))
            {
                CurrentChecklist = finalChecklist;
                ImportChecklistUrlInput = string.Empty;
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by another selection.
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested && SelectedGame?.AppId == game.AppId && ReferenceEquals(SelectedAchievement, achievement))
                ChecklistError = L.T("No se pudo importar la checklist: {0}", ex.Message);
        }
        finally
        {
            if (ReferenceEquals(_checklistCts, cts))
                IsGeneratingChecklist = false;
        }
    }

    private void AddManualChecklistItem()
    {
        var game = SelectedGame;
        var achievement = SelectedAchievement;
        var text = NewChecklistItemText.Trim();
        if (game is null || achievement is null || text.Length == 0)
            return;

        var key = SettingsService.BuildCacheKey(game.AppId, achievement.ApiName);
        if (!_checklists.TryGetValue(key, out var list))
        {
            list = new CollectibleChecklist
            {
                AppId = game.AppId,
                AchievementApiName = achievement.ApiName,
                UsedAi = false
            };
            _checklists[key] = list;
        }

        list.Items.Add(new ChecklistItem { Name = text, Done = achievement.IsUnlocked });
        NewChecklistItemText = string.Empty;
        if (ReferenceEquals(CurrentChecklist, list))
            NotifyChecklistPropertiesChanged();
        else
            CurrentChecklist = list;
        _ = _settingsService.SaveChecklistAsync(list);
    }

    private void ToggleChecklistItem(ChecklistItem? item)
    {
        if (item is null || CurrentChecklist is null)
            return;

        item.Done = !item.Done;
        NotifyChecklistPropertiesChanged();
        _ = _settingsService.SaveChecklistAsync(CurrentChecklist);
    }

    private void NotifyChecklistPropertiesChanged()
    {
        OnPropertyChanged(nameof(HasChecklist));
        OnPropertyChanged(nameof(ShowEmbeddedChecklistInOverlay));
        OnPropertyChanged(nameof(ChecklistButtonLabel));
        OnPropertyChanged(nameof(ChecklistProgressText));
        OnPropertyChanged(nameof(ChecklistSourceNotice));
        OnPropertyChanged(nameof(ChecklistCoverageNotice));
        OnPropertyChanged(nameof(HasChecklistCoverageNotice));
        OnPropertyChanged(nameof(ChecklistReferenceLinks));
        OnPropertyChanged(nameof(HasChecklistReferenceLinks));
        OnPropertyChanged(nameof(FilteredChecklistItems));
        OnPropertyChanged(nameof(ChecklistSteamHint));
        OnPropertyChanged(nameof(HasChecklistSteamHint));
        OnPropertyChanged(nameof(OverlayPendingChecklistItems));
        OnPropertyChanged(nameof(HasOverlayPendingChecklistItems));
        OnPropertyChanged(nameof(CanGenerateChecklist));
        GenerateChecklistCommand.RaiseCanExecuteChanged();
        ImportChecklistFromUrlCommand.RaiseCanExecuteChanged();
        AddManualChecklistItemCommand.RaiseCanExecuteChanged();
    }
}
