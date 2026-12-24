/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
namespace SiaMotion.Models;

/// <summary>
/// Технические параметры пресета: предельный размер, частота, длительность, обрезка пауз, качество WebP.
/// Названия и описания для интерфейса живут в lang/*.json по ключу preset.&lt;id&gt;.name / .purpose.
/// Width/Height = 0 — взять размер выбранного окна; NoUpscale не позволяет растягивать меньшее окно.
/// </summary>
public sealed record WebpPreset(
    string Id,
    int Width,
    int Height,
    int Fps,
    int MaxSeconds,
    bool TrimIdle,
    int Quality = 82,
    bool NoUpscale = false)
{
    public string LocKey => Id.Replace('-', '_');
}

public static class WebpPresets
{
    // Для сайта — несколько размеров с разными FPS, длительностью и качеством.
    // Размер задан по ширине: высота сохраняет пропорции окна. Меньшее окно не растягивается,
    // поэтому запись окна с шириной не больше предела остаётся пиксель в пиксель.
    public static readonly WebpPreset Site = new("site", 1920, 0, 15, 30, true, 90, true);
    public static readonly WebpPreset Smooth30 = new("smooth30", 1920, 0, 30, 30, true, 96, true);
    public static readonly WebpPreset SiteWide = new("site-1600", 1600, 0, 15, 30, true, 90, true);
    public static readonly WebpPreset SiteHd = new("site-1280", 1280, 0, 12, 20, true, 88, true);
    public static readonly WebpPreset SitePortrait = new("site-portrait", 1080, 0, 15, 30, true, 90, true);
    public static readonly WebpPreset SiteCompact = new("site-960", 960, 0, 10, 15, true, 86, true);
    public static readonly WebpPreset Documentation = new("docs", 1600, 0, 12, 30, true, 90, true);
    public static readonly WebpPreset Chat = new("chat", 960, 0, 12, 10, true, 86, true);
    public static readonly WebpPreset Full = new("full", 0, 0, 15, 0, false, 90, false);
    public static readonly WebpPreset Custom = new("custom", 0, 0, 15, 0, false, 82, false);

    public static IReadOnlyList<WebpPreset> All { get; } = new[]
    {
        Site, Smooth30, SiteWide, SiteHd, SitePortrait, SiteCompact, Documentation, Chat, Full, Custom,
    };

    public static WebpPreset Find(string? id) =>
        All.FirstOrDefault(preset => string.Equals(preset.Id, id, StringComparison.OrdinalIgnoreCase)) ?? Site;
}
