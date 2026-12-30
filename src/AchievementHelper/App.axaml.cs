using AchievementHelper.Localization;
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
            var settings = new SettingsService(secrets: platform.Secrets);
            var steam = new SteamService();
            var updater = new AppUpdater(steam.Http, platform.UpdateAssetName, AppPaths.DataDirectory, Environment.ProcessPath, UpdateCheckerService.CurrentVersion);
            updater.DeleteOldDownloads();
            desktop.Exit += (_, _) =>
            {
                try
                {
                    updater.InstallOnExit();
                }
                catch (Exception ex)
                {
                    LogCrash(ex); // The app still closes, and the update is tried again next time.
                }
            };

            L.Use(settings.ReadLanguage());
            desktop.MainWindow = CreateWindow();

            MainWindow CreateWindow()
            {
                var window = new MainWindow();
                var viewModel = new MainViewModel(settings, steam, platform.SteamLocator, new AvaloniaDesktopInteraction(window), updater);
                window.DataContext = viewModel;
                // Create overlay windows lazily on first use so cold startup touches zero overlay/Win32 APIs.
                OverlayWindow? overlay = null;
                ChecklistOverlayWindow? checklistOverlay = null;
                void EnsureOverlay()
                {
                    overlay ??= new OverlayWindow(viewModel, platform, hotkeyHost: window);
                }
                void EnsureChecklistOverlay()
                {
                    checklistOverlay ??= new ChecklistOverlayWindow(viewModel, platform);
                }
                viewModel.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName is nameof(MainViewModel.IsOverlayVisible) && viewModel.IsOverlayVisible)
                    {
                        var createdNow = overlay is null;
                        EnsureOverlay();
                        if (createdNow)
                        {
                            // Replay visibility so the newly constructed window opens immediately.
                            viewModel.IsOverlayVisible = false;
                            viewModel.IsOverlayVisible = true;
                        }
                    }
                    else if (e.PropertyName is nameof(MainViewModel.EnableOverlayHotkeys) && viewModel.EnableOverlayHotkeys)
                    {
                        EnsureOverlay();
                    }
                    else if (e.PropertyName is nameof(MainViewModel.IsChecklistOverlayVisible) && viewModel.IsChecklistOverlayVisible)
                    {
                        var createdNow = checklistOverlay is null;
                        EnsureChecklistOverlay();
                        if (createdNow)
                        {
                            viewModel.IsChecklistOverlayVisible = false;
                            viewModel.IsChecklistOverlayVisible = true;
                        }
                    }
                };
                // Automatically opens the overlay in its last saved position when a Steam game starts.
                var launchWatcher = new GameLaunchWatcher();
                var isCheckingLaunch = false;
                var launchTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                launchTimer.Tick += async (_, _) =>
                {
                    if (isCheckingLaunch || !viewModel.AutoOpenOverlayOnGameStart)
                        return;
                    isCheckingLaunch = true;
                    try
                    {
                        var running = await Task.Run(platform.Foreground.GetRunningSteamAppIds);
                        var launchedAppId = launchWatcher.Update(running);
                        if (launchedAppId is int appId)
                            viewModel.OnGameLaunched(appId);
                    }
                    catch
                    {
                        // Ignore transient Steam registry errors.
                    }
                    finally
                    {
                        isCheckingLaunch = false;
                    }
                };
                launchTimer.Start();

                window.Closed += (_, _) =>
                {
                    launchTimer.Stop();
                    overlay?.Shutdown();
                    checklistOverlay?.Shutdown();
                };
                // The views read their texts once, so another language needs a new window.
                viewModel.LanguageChanged += () =>
                {
                    // Release hotkeys before constructing the replacement overlay.
                    launchTimer.Stop();
                    overlay?.Shutdown();
                    checklistOverlay?.Shutdown();
                    L.Use(viewModel.Language);
                    var next = CreateWindow();
                    next.WindowStartupLocation = WindowStartupLocation.Manual;
                    (next.Position, next.Width, next.Height, next.WindowState) = (window.Position, window.Width, window.Height, window.WindowState);
                    desktop.MainWindow = next;
                    next.Show();
                    window.Close();
                };
                return window;
            }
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
                Text = L.T("Ocurrió un error inesperado al iniciar o usar la aplicación:\n\n{0}\n\nRevisa el registro en {1}", e.Exception.Message, CrashLogPath)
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
