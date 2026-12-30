using System.Globalization;
using System.Text.RegularExpressions;
using AchievementHelper.Localization;

namespace AchievementHelper.ViewModels;

/// <summary>
/// Per-game notepad ("Notas") shared live between the main window tab and the overlay tab,
/// with quick formatting actions (bullets, auto-numbered lists, checkboxes, headings, codes) and debounced persistence.
/// </summary>
public sealed partial class MainViewModel
{
    private Dictionary<string, string> _gameNotes = new(StringComparer.OrdinalIgnoreCase);
    private string _currentGameNote = string.Empty;
    private bool _isGameNotePreviewMode;
    private string _gameNoteStatus = string.Empty;
    private CancellationTokenSource? _gameNoteSaveCts;
    private bool _suppressGameNoteSave;

    public RelayCommand InsertNoteFormatCommand { get; private set; } = null!;
    public RelayCommand ToggleGameNotePreviewCommand { get; private set; } = null!;

    private void InitializeGameNotes()
    {
        InsertNoteFormatCommand = new RelayCommand(p => InsertNoteFormat(p as string ?? string.Empty), _ => SelectedGame is not null);
        ToggleGameNotePreviewCommand = new RelayCommand(_ => IsGameNotePreviewMode = !IsGameNotePreviewMode);
    }

    public string CurrentGameNote
    {
        get => _currentGameNote;
        set
        {
            if (!SetProperty(ref _currentGameNote, value ?? string.Empty))
                return;
            OnPropertyChanged(nameof(HasCurrentGameNote));
            if (!_suppressGameNoteSave && SelectedGame is { } game)
                ScheduleGameNoteSave(game.AppId, _currentGameNote);
        }
    }

    public bool HasCurrentGameNote => !string.IsNullOrWhiteSpace(CurrentGameNote);

    public bool IsGameNotePreviewMode
    {
        get => _isGameNotePreviewMode;
        set => SetProperty(ref _isGameNotePreviewMode, value);
    }

    public string GameNoteStatus
    {
        get => _gameNoteStatus;
        private set => SetProperty(ref _gameNoteStatus, value);
    }

    private async Task LoadGameNotesAsync()
    {
        _gameNotes = await _settingsService.LoadGameNotesAsync();
        RefreshGameNoteState();
    }

    private void RefreshGameNoteState()
    {
        _gameNoteSaveCts?.Cancel();
        GameNoteStatus = string.Empty;
        _suppressGameNoteSave = true;
        try
        {
            if (SelectedGame is { } game && _gameNotes.TryGetValue(game.AppId.ToString(CultureInfo.InvariantCulture), out var saved))
                CurrentGameNote = saved;
            else
                CurrentGameNote = string.Empty;
        }
        finally
        {
            _suppressGameNoteSave = false;
        }

        InsertNoteFormatCommand.RaiseCanExecuteChanged();
    }

    /// <summary>Appends a formatted line (bullet, next sequential number, checkbox, heading, or code snippet) to the game note.</summary>
    public void InsertNoteFormat(string kind)
    {
        if (SelectedGame is null)
            return;

        IsGameNotePreviewMode = false;
        var current = CurrentGameNote;
        var prefix = current.Length == 0 || current.EndsWith('\n') ? string.Empty : "\n";

        var insertion = kind switch
        {
            "bullet" => "- ",
            "number" => $"{FindNextNumber(current)}. ",
            "checkbox" => "- [ ] ",
            "heading" => "## ",
            "code" => L.T("Código: "),
            _ => string.Empty
        };

        if (insertion.Length == 0)
            return;

        CurrentGameNote = current + prefix + insertion;
    }

    private static int FindNextNumber(string text)
    {
        var last = 0;
        foreach (Match m in NumberedLineRegex().Matches(text ?? string.Empty))
        {
            if (int.TryParse(m.Groups["n"].Value, out var n))
                last = n;
        }

        return last + 1;
    }

    private void ScheduleGameNoteSave(int appId, string content)
    {
        var key = appId.ToString(CultureInfo.InvariantCulture);
        if (string.IsNullOrWhiteSpace(content))
            _gameNotes.Remove(key);
        else
            _gameNotes[key] = content;

        _gameNoteSaveCts?.Cancel();
        var cts = _gameNoteSaveCts = new CancellationTokenSource();
        _ = SaveGameNoteDebouncedAsync(appId, content, cts.Token);
    }

    private async Task SaveGameNoteDebouncedAsync(int appId, string content, CancellationToken ct)
    {
        try
        {
            await Task.Delay(350, ct).ConfigureAwait(false);
            await _settingsService.SaveGameNoteAsync(appId, content, ct).ConfigureAwait(false);
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (!ct.IsCancellationRequested && SelectedGame?.AppId == appId)
                    GameNoteStatus = L.T("Guardado");
            });
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer typing.
        }
    }

    [GeneratedRegex(@"^\s*(?<n>\d{1,3})\.\s", RegexOptions.Multiline)]
    private static partial Regex NumberedLineRegex();
}
