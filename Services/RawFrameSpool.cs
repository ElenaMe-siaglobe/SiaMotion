/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using Sdcb.SimdCodecs.Abstractions;
using Sdcb.SimdCodecs.Webp;

namespace SiaMotion.Services;

/// <summary>
/// Быстрый сырой спулер кадров для плавного 30 FPS пресета. Во время записи
/// синхронно только BGRA-кадр и метка времени пишутся на диск (без WebP-кодирования),
/// поэтому таймер кадров не блокируется медленным lossless-энкодером. После остановки
/// спулер переводится в lossless WebP с effort 0; из него уже строятся итоговый WebP
/// и MP4 (H.264 получает исходные кадры без промежуточного lossy-сжатия).
/// Формат: int magic, int width, int height; записи [long timestampMsFromStart][BGRA строки];
/// в конце — long endMs (общая длительность записи от первого кадра до остановки).
/// </summary>
internal sealed class RawFrameSpool : IDisposable
{
    private const int Magic = 0x46524D53; // "SMRF"
    private const int HeaderBytes = 12;
    private readonly int _width;
    private readonly int _height;
    private readonly FileStream _stream;
    private readonly BinaryWriter _writer;
    private readonly long _firstTicks;
    private bool _completed;

    public string Path { get; }
    public int Frames { get; private set; }

    public RawFrameSpool(string path, int width, int height, DateTime firstCapturedUtc)
    {
        _width = width;
        _height = height;
        _firstTicks = firstCapturedUtc.Ticks;
        Path = path;
        _stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 20,
            FileOptions.SequentialScan);
        _writer = new BinaryWriter(_stream, System.Text.Encoding.UTF8, leaveOpen: true);
        _writer.Write(Magic);
        _writer.Write(width);
        _writer.Write(height);
    }

    public void AddFrame(byte[] bgra, int stride, DateTime capturedUtc)
    {
        if (_completed) throw new InvalidOperationException("Спулер кадров уже закрыт.");
        var rowBytes = _width * 4;
        if (bgra.Length < stride * _height || stride < rowBytes)
            throw new ArgumentException("Кадр не совпадает с размером спулера.");
        var offsetMs = Math.Max(0L, (capturedUtc.Ticks - _firstTicks) / TimeSpan.TicksPerMillisecond);
        _writer.Write(offsetMs);
        for (var y = 0; y < _height; y++) _writer.Write(bgra, y * stride, rowBytes);
        Frames++;
    }

    public void Complete(DateTime stoppedUtc)
    {
        if (_completed) return;
        var endMs = Math.Max(0L, (stoppedUtc.Ticks - _firstTicks) / TimeSpan.TicksPerMillisecond);
        _writer.Write(endMs);
        _writer.Flush();
        _completed = true;
    }

    public void Dispose()
    {
        if (!_completed) Complete(DateTime.UtcNow);
        _writer.Dispose();
        _stream.Dispose();
    }

    /// <summary>Собрать lossless WebP (effort 0 — быстро) из сырого спулера. Возвращает число кадров.</summary>
    public static int ToLosslessWebp(string spoolPath, string outputWebp, Action<string>? log = null)
    {
        using var stream = new FileStream(spoolPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20,
            FileOptions.SequentialScan);
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: false);
        if (stream.Length < HeaderBytes + sizeof(long) || reader.ReadInt32() != Magic)
            throw new InvalidOperationException("Повреждён сырой спулер кадров.");
        var width = reader.ReadInt32();
        var height = reader.ReadInt32();
        if (width <= 0 || height <= 0 || (long)width * height > 67_108_864)
            throw new InvalidOperationException("Некорректный размер в спулере кадров.");
        var frameBytes = checked(width * height * 4);
        var recordBytes = sizeof(long) + frameBytes;
        var payload = stream.Length - HeaderBytes - sizeof(long);
        if (payload <= 0 || payload % recordBytes != 0)
            throw new InvalidOperationException("Неполный сырой спулер кадров.");
        var count = (int)(payload / recordBytes);
        var endMs = 0L;
        // Конечная метка лежит после последней записи: запоминаем её и возвращаемся к началу данных.
        stream.Position = stream.Length - sizeof(long);
        endMs = reader.ReadInt64();
        stream.Position = HeaderBytes;

        using var output = File.Create(outputWebp);
        var encoder = new WebpAnimationEncoder(width, height, new WebpAnimationEncodeOptions
        {
            Mode = WebpAnimationMode.Lossless,
            Quality = 100,
            LosslessEffort = 0,
            LoopCount = 0,
        });
        var buffer = new byte[frameBytes];
        var stamp = reader.ReadInt64();
        for (var i = 0; i < count; i++)
        {
            stream.ReadExactly(buffer, 0, frameBytes);
            long nextStamp;
            if (i + 1 < count)
                nextStamp = reader.ReadInt64();
            else
                nextStamp = endMs;
            var duration = Math.Max(10L, nextStamp - stamp);
            encoder.AddFrame(buffer, PixelFormat.Bgra32, TimeSpan.FromMilliseconds(duration));
            stamp = nextStamp;
        }
        encoder.Encode(output);
        output.Flush();
        log?.Invoke($"raw-спулер: {count} кадров → lossless WebP effort 0, {width}×{height}, {new FileInfo(outputWebp).Length / 1024.0 / 1024.0:0.00} МБ");
        return count;
    }
}
