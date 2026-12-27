using AchievementHelper.Services;
using AchievementHelper.Services.Platform;
using AchievementHelper.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;

namespace AchievementHelper;

public sealed partial class App : Application
{
    private static readonly string CrashLogPath = Path.Combine(AppPaths.DataDirectory, "crash.log");

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            Dispatcher.UIThread.UnhandledException += OnDispatcherUnhandledException;

            var platform = PlatformServices.Create();
            var window = new MainWindow();
            window.DataContext = new MainViewModel(
                new SettingsService(secrets: platform.Secrets),
                new SteamService(),
                platform.SteamLocator,
                new AvaloniaDesktopInteraction(window));
            desktop.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogCrash(e.Exception);
        e.Handled = true;
        new Window
        {
            Title = "Achievement Helper - Error",
            Width = 520,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Content = new SelectableTextBlock
            {
                Margin = new Thickness(20),
                TextWrapping = TextWrapping.Wrap,
                Text = $"Ocurrió un error inesperado al iniciar o usar la aplicación:\n\n{e.Exception.Message}\n\nRevisa el registro en {CrashLogPath}"
            }
        }.Show();
    }

    public static void LogCrash(Exception ex)
    {
        try
        {
            AppPaths.CreatePrivateDirectory(AppPaths.DataDirectory);
            File.AppendAllText(
                CrashLogPath,
                $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] {ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // Ignore logging failures
        }
    }
}
