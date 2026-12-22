/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using SiaMotion.Webp;

namespace SiaMotion.Models;

public sealed record RecorderOptions(
    int Fps,
    int Width,
    int Height,
    int AutoSaveSeconds,
    int LoopCount,
    bool OptimizeAfter,
    WebpOptimizeOptions? Optimize,
    int Quality = WebpOptimizer.DefaultQuality,
    bool NoUpscale = false);
