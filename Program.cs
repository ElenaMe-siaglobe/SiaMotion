/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using Avalonia;
using SiaMotion.Services;

namespace SiaMotion;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (MotionCli.TryRun(args))
        {
            return;
        }

        var port = AppConfig.Port;

        if (!SingleInstance.TryAcquire())
        {
            Log.Write("вторая копия: просим первую показать окно");
            SingleInstance.ShowFirst(port);
            return;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("НЕОБРАБОТАННОЕ: " + e.ExceptionObject);
        Log.Write("старт, версия " + AppConfig.Version + ", порт " + port);

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception exception)
        {
            Log.Write("СТАРТ: " + exception);
            throw;
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
