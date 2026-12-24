/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Sdcb.SimdCodecs.Webp;

namespace SiaMotion.Services;

internal sealed record Mp4ConversionOptions(string? AudioPath = null, int Fps = 30, int Crf = 18);

internal sealed record Mp4ConversionResult(
    string OutputPath,
    int Frames,
    int Width,
    int Height,
    TimeSpan VideoDuration,
    TimeSpan AudioDuration,
    TimeSpan OutputDuration,
    bool HasAudio,
    long Bytes);

/// <summary>
/// WebP → MP4 (H.264 / yuv420p) через локальный ffmpeg.exe. Анимированный WebP
/// декодируется управляемым WebpAnimationDecoder и передаётся в ffmpeg кадрами
/// raw RGBA: так не требуется поддержка ANIM/ANMF самим ffmpeg. На выходе
/// постоянные 30 FPS. При наличии MP3 длительности выравниваются:
/// недостающее видео держит последний кадр, короткая озвучка дополняется тишиной.
/// </summary>
internal static class Mp4Converter
{
    public const int DefaultFps = 30;
    private static readonly Regex DurationRx = new(
        @"Duration:\s*(?<h>\d+):(?<m>\d+):(?<s>\d+(?:[.,]\d+)?)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string ResolveFfmpeg()
    {
        var environment = Environment.GetEnvironmentVariable("SIA_MOTION_FFMPEG");
        if (!string.IsNullOrWhiteSpace(environment) && File.Exists(environment)) return environment;

        foreach (var candidate in new[]
                 {
                     Path.Combine(AppConfig.BaseDirectory, "ffmpeg.exe"),
                     Path.Combine(AppConfig.BaseDirectory, "tools", "ffmpeg.exe"),
                 })
        {
            if (File.Exists(candidate)) return candidate;
        }

        throw new FileNotFoundException("Не найден ffmpeg.exe рядом с SiaMotion. Положите ffmpeg.exe в папку программы.");
    }

    public static string DefaultOutputPath(string inputWebp, bool overwrite = false)
    {
        var full = Path.GetFullPath(inputWebp);
        var folder = Path.GetDirectoryName(full) ?? AppConfig.BaseDirectory;
        var stem = Path.GetFileNameWithoutExtension(full);
        var candidate = Path.Combine(folder, stem + ".mp4");
        if (overwrite) return candidate;
        var ordinal = 2;
        while (File.Exists(candidate))
        {
            candidate = Path.Combine(folder, stem + "-" + ordinal + ".mp4");
            ordinal++;
        }
        return candidate;
    }

    public static Mp4ConversionResult Convert(
        string inputWebp,
        string outputMp4,
        Mp4ConversionOptions? options = null,
        Action<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        options ??= new Mp4ConversionOptions();
        if (!File.Exists(inputWebp)) throw new FileNotFoundException("Нет входного WebP.", inputWebp);
        if (!string.Equals(Path.GetExtension(inputWebp), ".webp", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Входной файл должен быть .webp.");
        var fps = Math.Clamp(options.Fps, 1, 60);
        var crf = Math.Clamp(options.Crf, 0, 51);
        var audio = string.IsNullOrWhiteSpace(options.AudioPath) ? null : Path.GetFullPath(options.AudioPath);
        if (audio is not null)
        {
            if (!File.Exists(audio)) throw new FileNotFoundException("Нет файла озвучки MP3.", audio);
            if (!string.Equals(Path.GetExtension(audio), ".mp3", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Озвучка должна быть в формате .mp3.");
        }

        var sourcePath = Path.GetFullPath(inputWebp);
        var targetPath = Path.GetFullPath(outputMp4);
        if (string.Equals(sourcePath, targetPath, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Выходной MP4 не может совпадать с исходным WebP.");
        var ffmpeg = ResolveFfmpeg();

        var bytes = File.ReadAllBytes(sourcePath);
        WebpAnimationDecoder? animation = null;
        WebpImage? still = null;
        int width;
        int height;
        double videoMs;
        try
        {
            animation = new WebpAnimationDecoder(bytes);
            if (animation.FrameCount <= 0) throw new InvalidOperationException("Во входном WebP нет кадров.");
            width = animation.CanvasWidth;
            height = animation.CanvasHeight;
            videoMs = 0;
            foreach (var frame in animation.Frames) videoMs += Math.Max(10, frame.DurationMs);
        }
        catch (Exception animationError) when (animationError is not OperationCanceledException)
        {
            animation = null;
            still = WebpDecoder.Decode(bytes);
            width = still.Width;
            height = still.Height;
            videoMs = 2000;
        }

        if (width <= 0 || height <= 0 || (long)width * height > 67_108_864)
            throw new InvalidOperationException("Неподдерживаемый размер кадров WebP.");

        var audioMs = audio is null ? 0.0 : ProbeDurationMs(ffmpeg, audio);
        var targetMs = Math.Max(videoMs, audioMs);
        var frames = Math.Max(1, (int)Math.Ceiling(targetMs * fps / 1000.0 - 1e-7));
        var outputSeconds = frames / (double)fps;
        Directory.CreateDirectory(Path.GetDirectoryName(targetPath) ?? AppConfig.BaseDirectory);
        var tempPath = targetPath + ".tmp.mp4";
        try
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
            var psi = new ProcessStartInfo
            {
                FileName = ffmpeg,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardErrorEncoding = Encoding.UTF8,
                StandardOutputEncoding = Encoding.UTF8,
            };
            foreach (var arg in new[]
                     {
                         "-hide_banner", "-loglevel", "error", "-y",
                         "-f", "rawvideo", "-pix_fmt", "rgba",
                         "-video_size", width.ToString(CultureInfo.InvariantCulture) + "x" + height.ToString(CultureInfo.InvariantCulture),
                         "-framerate", fps.ToString(CultureInfo.InvariantCulture), "-i", "pipe:0",
                     }) psi.ArgumentList.Add(arg);
            if (audio is not null)
            {
                psi.ArgumentList.Add("-i");
                psi.ArgumentList.Add(audio);
            }

            foreach (var arg in new[]
                     {
                         "-map", "0:v:0",
                     }) psi.ArgumentList.Add(arg);
            if (audio is not null)
            {
                foreach (var arg in new[] { "-map", "1:a:0" }) psi.ArgumentList.Add(arg);
            }
            foreach (var arg in new[]
                     {
                         "-vf", "scale=trunc(iw/2)*2:trunc(ih/2)*2",
                         "-c:v", "libx264", "-preset", "medium", "-crf", crf.ToString(CultureInfo.InvariantCulture),
                         "-profile:v", "high", "-pix_fmt", "yuv420p",
                         "-r", fps.ToString(CultureInfo.InvariantCulture), "-g", (fps * 2).ToString(CultureInfo.InvariantCulture),
                     }) psi.ArgumentList.Add(arg);
            if (audio is not null)
            {
                var whole = outputSeconds.ToString("0.######", CultureInfo.InvariantCulture);
                foreach (var arg in new[]
                         {
                             "-af", "apad=whole_dur=" + whole,
                             "-c:a", "aac", "-b:a", "192k", "-ar", "48000", "-ac", "2",
                         }) psi.ArgumentList.Add(arg);
            }
            else
            {
                psi.ArgumentList.Add("-an");
            }
            foreach (var arg in new[]
                     {
                         "-t", outputSeconds.ToString("0.######", CultureInfo.InvariantCulture),
                         "-movflags", "+faststart", tempPath,
                     }) psi.ArgumentList.Add(arg);

            using var process = Process.Start(psi) ?? throw new InvalidOperationException("Не удалось запустить ffmpeg.");
            var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
            var input = process.StandardInput.BaseStream;
            var canvas = animation is null ? null : new byte[width * height * 4];
            var decoded = -1;
            var nextFrameAt = 0.0;
            var stillRgba = still?.Rgba;
            var writeBytes = width * height * 4;
            var lastPercent = -1;
            try
            {
                for (var index = 0; index < frames; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    byte[] rgba;
                    if (animation is not null)
                    {
                        var timeMs = index * 1000.0 / fps;
                        while (animation is not null && (decoded < 0 || (timeMs >= nextFrameAt && decoded + 1 < animation.FrameCount)))
                        {
                            if (!animation.TryDecodeNextFrame(canvas, out var info, cancellationToken)) break;
                            decoded = info.Index;
                            nextFrameAt = info.TimestampMs + Math.Max(10, info.DurationMs);
                        }
                        rgba = canvas!;
                    }
                    else
                    {
                        rgba = stillRgba ?? throw new InvalidOperationException("Нет декодированного кадра WebP.");
                    }

                    if (rgba.Length < writeBytes)
                        throw new InvalidOperationException("Кадр WebP меньше заявленного холста.");
                    input.Write(rgba, 0, writeBytes);
                    var percent = Math.Clamp((index + 1) * 99 / frames, 1, 99);
                    if (percent != lastPercent)
                    {
                        lastPercent = percent;
                        progress?.Invoke(percent);
                    }
                }
                input.Close();
                var stderr = stderrTask.GetAwaiter().GetResult();
                if (!process.WaitForExit(120_000))
                {
                    try { process.Kill(true); } catch { }
                    throw new TimeoutException("ffmpeg не завершил сборку MP4 за 120 секунд.");
                }
                if (process.ExitCode != 0)
                {
                    var reason = string.Join(" ", stderr.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).TakeLast(4));
                    throw new InvalidOperationException("ffmpeg вернул код " + process.ExitCode + ": " + reason);
                }
            }
            catch
            {
                try
                {
                    if (!process.HasExited) process.Kill(true);
                }
                catch
                {
                    // Процесс уже завершён.
                }
                throw;
            }

            if (!File.Exists(tempPath) || new FileInfo(tempPath).Length == 0)
                throw new InvalidOperationException("ffmpeg не создал итоговый MP4.");
            File.Move(tempPath, targetPath, overwrite: true);
            progress?.Invoke(100);
            return new Mp4ConversionResult(
                targetPath,
                frames,
                width,
                height,
                TimeSpan.FromMilliseconds(videoMs),
                TimeSpan.FromMilliseconds(audioMs),
                TimeSpan.FromSeconds(outputSeconds),
                audio is not null,
                new FileInfo(targetPath).Length);
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath)) File.Delete(tempPath);
            }
            catch
            {
                // Временный файл уберётся позже.
            }
        }
    }

    private static double ProbeDurationMs(string ffmpeg, string path)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ffmpeg,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var arg in new[] { "-hide_banner", "-i", path }) psi.ArgumentList.Add(arg);
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Не удалось запустить ffmpeg для проверки MP3.");
        var error = process.StandardError.ReadToEnd();
        if (!process.WaitForExit(15_000))
        {
            try { process.Kill(true); } catch { }
            throw new TimeoutException("ffmpeg не ответил при определении длительности MP3.");
        }
        var match = DurationRx.Match(error);
        if (!match.Success) throw new InvalidOperationException("Не удалось определить длительность MP3: " + Path.GetFileName(path));
        var hours = int.Parse(match.Groups["h"].Value, CultureInfo.InvariantCulture);
        var minutes = int.Parse(match.Groups["m"].Value, CultureInfo.InvariantCulture);
        var seconds = double.Parse(match.Groups["s"].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
        return ((hours * 60 + minutes) * 60 + seconds) * 1000.0;
    }
}
