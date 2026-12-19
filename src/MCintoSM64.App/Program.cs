using Avalonia;
using MCintoSM64.Core.App;

namespace MCintoSM64.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // set up the log before the window exists: a crash before or during
        // start-up must still leave its trace in editor.log
        Log.Setup(AppPaths.LogDir());
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("unhandled: " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("unobserved task: " + e.Exception);
            e.SetObserved();
        };
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
