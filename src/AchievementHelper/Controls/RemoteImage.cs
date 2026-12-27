using System.Collections.Concurrent;
using System.Net;
using AchievementHelper.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace AchievementHelper.Controls;

/// <summary>
/// Attached property that loads an http(s) picture into an <see cref="Image"/> without blocking the UI.
/// </summary>
public static class RemoteImage
{
    public static readonly AttachedProperty<string?> UrlProperty =
        AvaloniaProperty.RegisterAttached<Image, string?>("Url", typeof(RemoteImage));

    private static readonly AttachedProperty<CancellationTokenSource?> LoadProperty =
        AvaloniaProperty.RegisterAttached<Image, CancellationTokenSource?>("Load", typeof(RemoteImage));

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(20),
        MaxResponseContentBufferSize = 20 * 1024 * 1024
    };

    private static readonly SteamArtwork Artwork = new(Http);

    // Weak references: a big library must not keep every cover in memory.
    private static readonly ConcurrentDictionary<string, WeakReference<Bitmap>> Cache = new();

    static RemoteImage()
    {
        UrlProperty.Changed.AddClassHandler<Image>((image, e) => _ = LoadAsync(image, e.NewValue as string));
    }

    public static string? GetUrl(Image image) => image.GetValue(UrlProperty);
    public static void SetUrl(Image image, string? value) => image.SetValue(UrlProperty, value);

    public static bool IsSupportedUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private static async Task LoadAsync(Image image, string? url)
    {
        // List rows are reused while scrolling, so a new URL cancels the previous download.
        image.GetValue(LoadProperty)?.Cancel();
        image.SetValue(LoadProperty, null);
        image.Source = null;
        RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
        if (url is null || !IsSupportedUrl(url))
            return;

        if (Cache.TryGetValue(url, out var cached) && cached.TryGetTarget(out var hit))
        {
            image.Source = hit;
            return;
        }

        var cts = new CancellationTokenSource();
        image.SetValue(LoadProperty, cts);
        try
        {
            var bytes = await DownloadAsync(url, cts.Token);
            var bitmap = await Task.Run(() => new Bitmap(new MemoryStream(bytes)), cts.Token);
            Cache[url] = new WeakReference<Bitmap>(bitmap);
            if (!cts.IsCancellationRequested)
                image.Source = bitmap;
        }
        catch
        {
            // A missing or damaged picture leaves the placeholder background.
        }
    }

    private static async Task<byte[]> DownloadAsync(string url, CancellationToken ct)
    {
        try
        {
            return await Http.GetByteArrayAsync(url, ct);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            if (await Artwork.FindAsync(url, ct) is not { } found)
                throw;
            return await Http.GetByteArrayAsync(found, ct);
        }
    }
}
