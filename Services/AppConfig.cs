/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Diagnostics;
using System.Text.Json;
using SiaMotion.Models;

namespace SiaMotion.Services;

/// <summary>Идентичность и пути программы. Имя и версия — из своего EXE.</summary>
internal static class AppConfig
{
    public const string ProgramId = "SiaMotion";

    public const string ProgramExe = "SiaMotion.exe";

    public static string BaseDirectory => AppContext.BaseDirectory;

    public static string Version
    {
        get
        {
            try
            {
                var info = FileVersionInfo.GetVersionInfo(Path.Combine(BaseDirectory, ProgramExe));
                var text = info.ProductVersion ?? string.Empty;
                var plus = text.IndexOf('+');
                if (plus > 0) text = text[..plus];
                return string.IsNullOrWhiteSpace(text) ? "0.0.0" : text;
            }
            catch
            {
                return "0.0.0";
            }
        }
    }

    public static string Build =>
#if DEBUG
        "debug";
#else
        "release";
#endif

    public static int Port { get; } = ReadPort();

    public static string SettingsPath => Path.Combine(BaseDirectory, "appsettings.json");

    /// <summary>
    /// Токен API. Обычно в профиле пользователя; если процесс запущен с чужим
    /// окружением (systemprofile), остаётся запасной путь рядом с EXE.
    /// </summary>
    public static IReadOnlyList<string> TokenPaths
    {
        get
        {
            var paths = new List<string>();
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (IsUsableProfilePath(local))
            {
                paths.Add(Path.Combine(local, "SiaGlobe", ProgramId, "api.token"));
            }

            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (IsUsableProfilePath(profile))
            {
                var profileLocal = Path.Combine(profile, "AppData", "Local", "SiaGlobe", ProgramId, "api.token");
                if (!paths.Contains(profileLocal, StringComparer.OrdinalIgnoreCase))
                {
                    paths.Add(profileLocal);
                }
            }

            var common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            if (!string.IsNullOrWhiteSpace(common))
            {
                paths.Add(Path.Combine(common, "SiaGlobe", ProgramId, "api.token"));
            }

            return paths;
        }
    }

    public static string TokenPath => TokenPaths[0];

    public static string DefaultOutputFolder => Path.Combine(BaseDirectory, "WEBP");

    public static string ResolveOutputFolder(string folder)
    {
        var text = string.IsNullOrWhiteSpace(folder) ? "WEBP" : folder.Trim();
        return Path.IsPathRooted(text) ? text : Path.Combine(BaseDirectory, text);
    }

    /// <summary>
    /// Имя новой записи: локальные дата и время начала записи — ГГГГ-ММ-ДД_ЧЧ-ММ-СС.webp.
    /// Существующие файлы не перезаписываются: при совпадении секунды добавляется -2, -3…
    /// </summary>
    public static string NewRecordingPath(string folder, DateTime? moment = null)
    {
        var stamp = (moment ?? DateTime.Now).ToString("yyyy-MM-dd_HH-mm-ss");
        var ordinal = 1;
        while (true)
        {
            var suffix = ordinal == 1 ? string.Empty : "-" + ordinal;
            var name = stamp + suffix + ".webp";
            var candidate = Path.Combine(folder, name);
            var raw = Path.Combine(folder, stamp + suffix + ".raw.webp");
            if (!File.Exists(candidate) && !File.Exists(raw))
            {
                return candidate;
            }

            ordinal++;
        }
    }

    private static int ReadPort()
    {
        try
        {
            var path = Path.Combine(BaseDirectory, "config.json");
            if (!File.Exists(path)) return 48847;
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            return document.RootElement.TryGetProperty("port", out var port) && port.TryGetInt32(out var value)
                ? value
                : 48847;
        }
        catch
        {
            return 48847;
        }
    }

    private static bool IsUsableProfilePath(string? path) =>
        !string.IsNullOrWhiteSpace(path) &&
        !path.Contains("systemprofile", StringComparison.OrdinalIgnoreCase) &&
        !path.Contains("Windows\\System32", StringComparison.OrdinalIgnoreCase);
}
