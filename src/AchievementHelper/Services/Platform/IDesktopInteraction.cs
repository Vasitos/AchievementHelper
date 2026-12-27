namespace AchievementHelper.Services.Platform;

/// <summary>
/// Desktop actions the ViewModel needs without knowing the UI toolkit.
/// </summary>
public interface IDesktopInteraction
{
    /// <summary>Opens a web page or a steam:// link with the program registered for it.</summary>
    void OpenUri(string uri);

    Task CopyTextAsync(string text);

    /// <summary>Closes the app.</summary>
    void Close();

    /// <summary>Asks where to save and writes the file. Returns its name, or null if the user cancels.</summary>
    Task<string?> SaveTextAsync(string title, string suggestedFileName, string content);
}
