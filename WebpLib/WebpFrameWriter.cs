/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion.Webp (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using Sdcb.SimdCodecs.Abstractions;
using Sdcb.SimdCodecs.Webp;

namespace SiaMotion.Webp;

/// <summary>
/// Мост между Win32-кадром (BGRA, верхняя строка сверху) и WebpAnimationEncoder.
/// Наружу отдаём только байты: приложение не должно видеть внутренние типы кодека.
/// </summary>
public sealed class WebpFrameWriter : IDisposable
{
    private readonly WebpAnimationEncoder _encoder;
    private readonly Stream _output;
    private readonly int _width;
    private readonly int _height;
    private bool _completed;

    public WebpFrameWriter(
        Stream output,
        int width,
        int height,
        int loopCount = 0,
        bool lossless = false,
        int quality = WebpOptimizer.DefaultQuality)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (width is < 1 or > 16384 || height is < 1 or > 16384)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Размер кадра WebP должен быть от 1 до 16384 пикселей.");
        }

        _output = output;
        _width = width;
        _height = height;
        var options = new WebpAnimationEncodeOptions
        {
            Mode = lossless ? WebpAnimationMode.Lossless : WebpAnimationMode.Lossy,
            Quality = Math.Clamp(quality, 1, 100),
            LossyEffort = 4,
            LosslessEffort = 4,
            LoopCount = loopCount,
        };
        _encoder = new WebpAnimationEncoder(width, height, options);
    }

    public int Width => _width;

    public int Height => _height;

    /// <summary>Добавить один кадр BGRA. Размер обязан совпадать с размером холста.</summary>
    public void AddFrame(byte[] bgra, int stride, TimeSpan delay)
    {
        ArgumentNullException.ThrowIfNull(bgra);
        if (_completed)
        {
            throw new InvalidOperationException("Анимация WebP уже завершена.");
        }

        var rowBytes = _width * 4;
        if (stride < rowBytes || bgra.Length < stride * _height)
        {
            throw new ArgumentException("Кадр не совпадает с размером холста WebP.", nameof(bgra));
        }

        var canvas = new byte[rowBytes * _height];
        for (var y = 0; y < _height; y++)
        {
            var source = bgra.AsSpan(y * stride, rowBytes);
            var target = canvas.AsSpan(y * rowBytes, rowBytes);
            source.CopyTo(target);
            // GDI отдаёт 32-битный DIB с нулевым альфа-каналом. Запись окна непрозрачна,
            // поэтому перед кодированием принудительно выставляем полную альфу.
            for (var i = 3; i < target.Length; i += 4)
            {
                target[i] = 255;
            }
        }

        _encoder.AddFrame(canvas, PixelFormat.Bgra32, delay);
    }

    public void Complete()
    {
        if (_completed)
        {
            return;
        }

        _encoder.Encode(_output);
        _output.Flush();
        _completed = true;
    }

    public void Dispose()
    {
        if (!_completed)
        {
            try
            {
                Complete();
            }
            catch
            {
                // Пустой или уже сломанный файл не должен скрывать исходную ошибку.
            }

            _completed = true;
        }
    }
}
