using AchievementHelper.Services;
using Avalonia;

namespace AchievementHelper;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
                App.LogCrash(ex);
        };

        if (args is [AppUpdater.InstallArgument, var oldProgram, var processId, var next] && int.TryParse(processId, out var id))
        {
            AppUpdater.Install(Environment.ProcessPath!, oldProgram, id, restart: next == "restart");
            return 0;
        }

        return AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
    }
}
