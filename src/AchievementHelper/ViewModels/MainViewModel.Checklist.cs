using System.Globalization;
using AchievementHelper.Localization;
using AchievementHelper.Models;
using AchievementHelper.Services;

namespace AchievementHelper.ViewModels;

/// <summary>
/// Collectible checklist state and commands for the selected achievement, shared by the main window and the overlay.
/// </summary>
public sealed partial class MainViewModel
{
    private ChecklistGenerator _checklistGenerator = null!;
    private Dictionary<string, CollectibleChecklist> _checklists = new(StringComparer.OrdinalIgnoreCase);
    private CollectibleChecklist? _currentChecklist;
    private bool _isGeneratingChecklist;
    private string? _checklistError;

    public AsyncRelayCommand GenerateChecklistCommand { get; private set; } = null!;
    public RelayCommand ToggleChecklistItemCommand { get; private set; } = null!;

    private void InitializeChecklist(ChecklistGenerator? checklistGenerator)
    {
        _checklistGenerator = checklistGenerator ?? new ChecklistGenerator(new AiGuideSummarizer(_steamService.Http));
        GenerateChecklistCommand = new AsyncRelayCommand(GenerateChecklistAsync, () => CanGenerateChecklist && !IsGeneratingChecklist);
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
                GenerateChecklistCommand.RaiseCanExecuteChanged();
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

    public bool CanGenerateChecklist =>
        SelectedGame is not null
        && SelectedAchievement is { } achievement
        && ChecklistGenerator.LooksCollectible(achievement)
        && achievement.Guide is { Sources.Count: > 0 }
        && !string.Equals(AiProvider, AiGuideSummarizer.ProviderNone, StringComparison.OrdinalIgnoreCase);

    public string ChecklistProgressText =>
        CurrentChecklist is { Items.Count: > 0 } list
            ? $"{list.DoneCount}/{list.Items.Count}"
            : string.Empty;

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
        ChecklistError = null;
        if (SelectedGame is null || SelectedAchievement is null)
        {
            CurrentChecklist = null;
            OnPropertyChanged(nameof(CanGenerateChecklist));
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
        OnPropertyChanged(nameof(ChecklistSteamHint));
        OnPropertyChanged(nameof(HasChecklistSteamHint));
        GenerateChecklistCommand.RaiseCanExecuteChanged();
    }

    private async Task GenerateChecklistAsync()
    {
        if (SelectedGame is null || SelectedAchievement is not { Guide: { } guide } achievement)
            return;

        ChecklistError = null;
        IsGeneratingChecklist = true;
        try
        {
            var generated = await _checklistGenerator.GenerateAsync(SelectedGame.AppId, achievement, guide, BuildCurrentSettings());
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

            var key = SettingsService.BuildCacheKey(SelectedGame.AppId, achievement.ApiName);
            _checklists[key] = generated;
            await _settingsService.SaveChecklistAsync(generated);
            CurrentChecklist = generated;
        }
        catch (AiSummaryException ex)
        {
            ChecklistError = ex.Message;
        }
        catch (Exception ex)
        {
            ChecklistError = L.T("No se pudo crear la checklist: {0}", ex.Message);
        }
        finally
        {
            IsGeneratingChecklist = false;
        }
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
        OnPropertyChanged(nameof(ChecklistProgressText));
        OnPropertyChanged(nameof(ChecklistSteamHint));
        OnPropertyChanged(nameof(HasChecklistSteamHint));
        OnPropertyChanged(nameof(OverlayPendingChecklistItems));
        OnPropertyChanged(nameof(HasOverlayPendingChecklistItems));
        OnPropertyChanged(nameof(CanGenerateChecklist));
        GenerateChecklistCommand.RaiseCanExecuteChanged();
    }
}
