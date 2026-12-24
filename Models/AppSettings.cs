/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
namespace SiaMotion.Models;

/// <summary>Рабочие настройки рядом с EXE. Имя программы и версия здесь не живут.</summary>
public sealed class AppSettings
{
    public int Fps { get; set; } = 10;

    /// <summary>0 — высота пропорционально ширине.</summary>
    public int Width { get; set; } = 480;

    public int Height { get; set; }

    /// <summary>0 — автосохранение выключено.</summary>
    public int AutoSaveSeconds { get; set; } = 15;

    public string Preset { get; set; } = "site";

    public string Hotkey { get; set; } = "Ctrl+Alt+M";

    public string WindowTitle { get; set; } = string.Empty;

    public string OutputFolder { get; set; } = "WEBP";

    /// <summary>0 — бесконечный цикл анимации WebP.</summary>
    public int LoopCount { get; set; }

    /// <summary>После остановки записи автоматически собрать MP4 из исходного WebP.</summary>
    public bool AutoConvertMp4 { get; set; }

    /// <summary>Необязательный MP3 для озвучки MP4; пусто — видео без звука.</summary>
    public string AudioPath { get; set; } = string.Empty;
}
