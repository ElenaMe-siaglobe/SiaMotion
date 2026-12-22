/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Security.Cryptography;

namespace SiaMotion.Services;

/// <summary>Локальный токен управляющих методов API. В ответы и журнал не попадает.</summary>
internal static class ApiToken
{
    public static string? Read()
    {
        foreach (var path in AppConfig.TokenPaths)
        {
            try
            {
                if (!File.Exists(path)) continue;
                var text = File.ReadAllText(path).Trim();
                if (text.Length >= 32) return text;
            }
            catch
            {
                // Следующий кандидат.
            }
        }

        return null;
    }

    public static string Ensure()
    {
        var existing = Read();
        if (existing is not null)
        {
            return existing;
        }

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        foreach (var path in AppConfig.TokenPaths)
        {
            try
            {
                var folder = Path.GetDirectoryName(path);
                if (!string.IsNullOrWhiteSpace(folder)) Directory.CreateDirectory(folder);
                File.WriteAllText(path, token);
                Log.Write("API-токен: " + path);
                return token;
            }
            catch
            {
                // Профиль может быть недоступен — пробуем следующий путь.
            }
        }

        Log.Write("API-токен не сохранён ни в один путь; управляющие методы будут недоступны извне");
        return token;
    }
}
