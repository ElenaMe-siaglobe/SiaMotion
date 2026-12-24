/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion.Webp (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using Sdcb.SimdCodecs.Abstractions;
using Sdcb.SimdCodecs.Webp;
using SkiaSharp;

namespace SiaMotion.Webp;

public sealed record WebpOptimizeOptions(int MaxWidth, int Fps, int MaxSeconds, bool TrimIdle, int Quality = 82);

public sealed record WebpOptimizeResult(int Frames, int Width, int Height, TimeSpan Duration, long Bytes);

/// <summary>
/// Финальная обработка записи: убирает неподвижные начало и хвост, прореживает
/// кадры до частоты пресета, при необходимости уменьшает ширину и заново
/// упаковывает анимированный WebP. Оригинал не трогает.
/// </summary>
public static class WebpOptimizer
{
    /// <summary>Качество итоговых кадров WebP: 0–100, чем больше — тем чётче текст и крупнее файл.</summary>
    public const int DefaultQuality = 82;

    public static WebpOptimizeResult Optimize(
        string inputPath,
        string outputPath,
        WebpOptimizeOptions options,
        Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!File.Exists(inputPath))
        {
            throw new FileNotFoundException("Нет входного WebP.", inputPath);
        }

        var bytes = File.ReadAllBytes(inputPath);
        var source = WebpDecoder.DecodeAnimation(bytes);
        if (source.Frames.Count == 0)
        {
            throw new InvalidOperationException("Во входном WebP нет кадров.");
        }

        var count = source.Frames.Count;
        var hashes = new ulong[count];
        for (var i = 0; i < count; i++)
        {
            hashes[i] = Hash(source.Frames[i].Rgba);
        }

        var first = 0;
        var last = count - 1;
        if (options.TrimIdle)
        {
            for (var i = 1; i < count; i++)
            {
                if (hashes[i] == hashes[i - 1]) continue;
                first = Math.Max(0, i - 2);
                break;
            }

            for (var i = count - 2; i >= 0; i--)
            {
                if (hashes[i] == hashes[i + 1]) continue;
                last = Math.Min(count - 1, i + 2);
                break;
            }
        }

        var starts = new long[count];
        long clock = 0;
        for (var i = 0; i < count; i++)
        {
            starts[i] = clock;
            clock += Math.Max(10, source.Frames[i].DurationMs);
        }

        var start = starts[first];
        var end = starts[last] + Math.Max(10, source.Frames[last].DurationMs);
        if (options.MaxSeconds > 0)
        {
            end = Math.Min(end, start + options.MaxSeconds * 1000L);
        }

        var targetWidth = source.CanvasWidth;
        var targetHeight = source.CanvasHeight;
        if (options.MaxWidth > 0 && options.MaxWidth < targetWidth)
        {
            targetWidth = options.MaxWidth;
            targetHeight = Math.Max(1, (int)Math.Round(source.CanvasHeight * (targetWidth / (double)source.CanvasWidth)));
        }

        var quality = Math.Clamp(options.Quality, 1, 100);
        var fps = options.Fps > 0 ? options.Fps : 15;
        var interval = 1000.0 / fps;
        // Допуск на округление длительностей WebP до миллисекунд: при 30 FPS
        // кадры приходят с шагом 33 мс вместо 33.333 мс. Без допуска optimizer
        // считал каждый второй кадр «ещё рано» и выбрасывал половину 30-FPS записи.
        var dueTolerance = interval * 0.25;
        var written = 0;
        long pending = 0;
        long writtenMs = 0;
        ulong? lastWritten = null;
        var debug = Environment.GetEnvironmentVariable("SIA_MOTION_DEBUG") == "1";
        if (debug)
        {
            log?.Invoke($"DEBUG: source={count}, first={first}, last={last}, start={start}, end={end}, interval={interval}, sourceTotal={clock}");
        }

        using var output = File.Create(outputPath);
        var writer = new WebpAnimationEncoder(targetWidth, targetHeight, new WebpAnimationEncodeOptions
        {
            Mode = WebpAnimationMode.Lossy,
            Quality = quality,
            LossyEffort = 4,
            LoopCount = source.LoopCount,
        });
        var nextTime = (double)start;

        for (var i = first; i <= last; i++)
        {
            var frameStart = starts[i];
            if (frameStart >= end)
            {
                break;
            }

            var duration = Math.Max(10, source.Frames[i].DurationMs);
            pending += duration;
            var isLast = i == last || frameStart + duration >= end;
            var due = frameStart + dueTolerance >= nextTime;
            if (!due && !isLast)
            {
                continue;
            }

            if (!isLast && hashes[i] == lastWritten)
            {
                nextTime += interval;
                continue;
            }

            using var original = ToBitmap(source.Frames[i].Rgba, source.CanvasWidth, source.CanvasHeight);
            using var frameBitmap = Resize(original, targetWidth, targetHeight);
            if (debug)
            {
                log?.Invoke($"DEBUG write i={i}, frameStart={frameStart}, pending={pending}, next={nextTime}");
            }

            writer.AddFrame(frameBitmap.GetPixelSpan(), PixelFormat.Rgba32, TimeSpan.FromMilliseconds(Math.Max(10, pending)));
            writtenMs += Math.Max(10, pending);

            lastWritten = hashes[i];
            pending = 0;
            written++;
            nextTime = frameStart + interval;
        }

        writer.Encode(output);
        output.Flush();

        var result = new WebpOptimizeResult(
            written,
            targetWidth,
            targetHeight,
            TimeSpan.FromMilliseconds(writtenMs),
            new FileInfo(outputPath).Length);
        log?.Invoke($"WebP: {source.Frames.Count} → {written} кадров, {targetWidth}×{targetHeight}, качество {quality}, " +
                    $"{Math.Round(result.Duration.TotalSeconds, 1)} с, {Math.Round(result.Bytes / 1024.0 / 1024.0, 2)} МБ");
        return result;
    }

    private static ulong Hash(byte[] rgba)
    {
        var span = rgba.AsSpan();
        var step = Math.Max(4, (span.Length / 24000) / 4 * 4);
        var hash = 1469598103934665603UL;
        for (var i = 0; i < span.Length; i += step)
        {
            hash ^= span[i];
            hash *= 1099511628211UL;
        }

        return hash;
    }

    private static SKBitmap ToBitmap(byte[] rgba, int width, int height)
    {
        var expected = width * height * 4;
        if (rgba.Length < expected)
        {
            throw new InvalidOperationException("Кадр WebP меньше заявленного размера холста.");
        }

        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        var bitmap = new SKBitmap(info);
        var row = width * 4;
        var target = bitmap.GetPixelSpan();
        for (var y = 0; y < height; y++)
        {
            rgba.AsSpan(y * row, row).CopyTo(target.Slice(y * bitmap.RowBytes, row));
        }

        return bitmap;
    }

    private static SKBitmap Resize(SKBitmap source, int width, int height)
    {
        if (source.Width == width && source.Height == height)
        {
            return source.Copy();
        }

        return source.Resize(
            new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
    }
}
