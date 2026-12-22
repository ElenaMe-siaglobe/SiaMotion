/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using SiaMotion.Models;

namespace SiaMotion.Services;

/// <summary>appsettings.json рядом с EXE: FPS, размер, таймер, горячая клавиша, папка.</summary>
internal sealed class AppSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(AppConfig.SettingsPath))
            {
                var fresh = new AppSettings();
                Save(fresh);
                return fresh;
            }

            var json = File.ReadAllText(AppConfig.SettingsPath, Encoding.UTF8);
            return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
        }
        catch (Exception exception)
        {
            Log.Error("appsettings.json не прочитан, беру значения по умолчанию", exception);
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        try
        {
            var json = JsonSerializer.Serialize(settings, JsonOptions);
            var temp = AppConfig.SettingsPath + ".tmp";
            File.WriteAllText(temp, json, new UTF8Encoding(false));
            File.Move(temp, AppConfig.SettingsPath, true);
        }
        catch (Exception exception)
        {
            Log.Error("appsettings.json не сохранён", exception);
        }
    }
}
