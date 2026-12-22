/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
namespace SiaMotion.Services;

/// <summary>Один журнал на программу: SiaMotion.log рядом с EXE.</summary>
internal static class Log
{
    private static readonly object Gate = new();

    private static string Path_
    {
        get
        {
            var primary = System.IO.Path.Combine(AppConfig.BaseDirectory, "SiaMotion.log");
            try
            {
                File.AppendAllText(primary, string.Empty);
                return primary;
            }
            catch
            {
                var fallback = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "SiaGlobe",
                    AppConfig.ProgramId);
                Directory.CreateDirectory(fallback);
                return System.IO.Path.Combine(fallback, "SiaMotion.log");
            }
        }
    }

    public static string FilePath => Path_;

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                File.AppendAllText(Path_,
                    "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + message + Environment.NewLine);
            }
        }
        catch
        {
            // Журнал не должен ронять программу.
        }
    }

    public static void Error(string message, Exception? exception = null) =>
        Write(message + (exception is null ? string.Empty : ": " + exception));
}
