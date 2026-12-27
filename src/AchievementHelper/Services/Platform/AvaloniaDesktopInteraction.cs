using System.Diagnostics;
using System.Text;
using AchievementHelper.Localization;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;

namespace AchievementHelper.Services.Platform;

/// <summary>
/// Desktop actions for Windows and Linux. Avalonia and .NET already pick the native mechanism of each system.
/// </summary>
public sealed class AvaloniaDesktopInteraction(Window topLevel) : IDesktopInteraction
{
    // .NET uses the shell on Windows and xdg-open on Linux.
    public void OpenUri(string uri) => Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose();

    public Task CopyTextAsync(string text) => topLevel.Clipboard?.SetTextAsync(text) ?? Task.CompletedTask;

    public void Close() => topLevel.Close();

    public async Task<string?> SaveTextAsync(string title, string suggestedFileName, string content)
    {
        using var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedFileName,
            DefaultExtension = "md",
            ShowOverwritePrompt = true,
            FileTypeChoices =
            [
                new FilePickerFileType("Markdown (*.md)") { Patterns = ["*.md"] },
                new FilePickerFileType(L.T("Texto (*.txt)")) { Patterns = ["*.txt"] }
            ]
        });
        if (file is null)
            return null;

        await using var stream = await file.OpenWriteAsync();
        await using var writer = new StreamWriter(stream, Encoding.UTF8);
        await writer.WriteAsync(content);
        return file.TryGetLocalPath() ?? file.Name;
    }
}
