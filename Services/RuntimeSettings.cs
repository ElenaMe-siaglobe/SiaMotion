/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SiaMotion.Services;

/// <summary>Рабочие настройки оболочки рядом с EXE: тема, язык, масштаб, трей. Версия — только из сборки.</summary>
public sealed class RuntimeState
{
    [JsonPropertyName("port")] public int Port { get; set; } = 48847;
    [JsonPropertyName("theme")] public string Theme { get; set; } = "luma-1";
    [JsonPropertyName("language")] public string Language { get; set; } = "ru";
    [JsonPropertyName("font_size")] public int FontSize { get; set; } = 20;
    [JsonPropertyName("zoom")] public double Zoom { get; set; } = 1.0;
    [JsonPropertyName("start_in_tray")] public bool StartInTray { get; set; }
    [JsonPropertyName("open_maximized")] public bool OpenMaximized { get; set; }

    [JsonIgnore]
    public double UiScale => Math.Clamp(Zoom, 0.8, 1.4) * (Math.Clamp(FontSize, 14, 32) / 20.0);
}

public static class RuntimeSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public static RuntimeState Current { get; private set; } = new();
    public static string ConfigPath => Path.Combine(AppContext.BaseDirectory, "config.json");
    public static event Action? Changed;

    /// <summary>Имя именованного канала: из config.json (pipe_name), по умолчанию sia.motion.</summary>
    public static string ReadPipeName()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                using var document = JsonDocument.Parse(File.ReadAllText(ConfigPath));
                if (document.RootElement.TryGetProperty("pipe_name", out var value)
                    && value.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(value.GetString()))
                {
                    return value.GetString()!.Trim();
                }
            }
        }
        catch
        {
            // битый config.json — используем имя канала по умолчанию
        }

        return "sia.motion";
    }

    public static void Load()
    {
        var state = new RuntimeState();
        try
        {
            if (File.Exists(ConfigPath))
            {
                state = JsonSerializer.Deserialize<RuntimeState>(File.ReadAllText(ConfigPath), JsonOptions) ?? new RuntimeState();
            }
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"config.json не прочитан: {error.Message}");
        }

        state.Port = state.Port > 0 ? state.Port : 48847;
        state.Theme = string.IsNullOrWhiteSpace(state.Theme) ? "luma-1" : state.Theme.Trim();
        state.Language = string.IsNullOrWhiteSpace(state.Language) ? "ru" : state.Language.Trim().ToLowerInvariant();
        state.FontSize = Math.Clamp(state.FontSize, 14, 32);
        state.Zoom = Math.Clamp(state.Zoom, 0.8, 1.4);
        Current = state;
    }

    public static void Update(Action<RuntimeState> mutate)
    {
        mutate(Current);
        Save();
        Changed?.Invoke();
    }

    public static void Save()
    {
        try
        {
            File.WriteAllText(ConfigPath, JsonSerializer.Serialize(Current, JsonOptions));
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"config.json не сохранён: {error.Message}");
        }
    }
}
