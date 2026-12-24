/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using SiaMotion.Webp;
using SiaMotion.Models;

namespace SiaMotion.Services;

/// <summary>Скрытый режим без окна: обработать готовый анимированный WebP по пресету.</summary>
internal static class MotionCli
{
    public static bool TryRun(string[] args)
    {
        if (args.Length > 0 && string.Equals(args[0], "--convert", StringComparison.OrdinalIgnoreCase))
        {
            return RunConvert(args);
        }

        if (args.Length == 0 || !string.Equals(args[0], "--optimize", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            var input = Value(args, "--input") ?? (args.Length > 1 ? args[1] : null);
            if (string.IsNullOrWhiteSpace(input) || !File.Exists(input))
            {
                Log.Write("оптимизация: не найден входной WebP");
                Environment.ExitCode = 2;
                return true;
            }

            var preset = WebpPresets.Find(Value(args, "--preset") ?? "site");
            var output = Value(args, "--out")
                         ?? AppConfig.NewRecordingPath(Path.GetDirectoryName(Path.GetFullPath(input)) ?? AppConfig.BaseDirectory);

            var options = new WebpOptimizeOptions(preset.Width, preset.Fps, preset.MaxSeconds, preset.TrimIdle, preset.Quality);
            Log.Write($"оптимизация: пресет {preset.Id}, {input} → {output}");
            var result = WebpOptimizer.Optimize(input, output, options, Log.Write);
            Log.Write($"оптимизация готова: {result.Frames} кадров, {result.Width}×{result.Height}, " +
                      $"{Math.Round(result.Duration.TotalSeconds, 1)} с, {Math.Round(result.Bytes / 1024.0 / 1024.0, 2)} МБ");
            Environment.ExitCode = 0;
        }
        catch (Exception exception)
        {
            Log.Error("оптимизация WebP", exception);
            Environment.ExitCode = 1;
        }

        return true;
    }

    private static bool RunConvert(string[] args)
    {
        try
        {
            var input = Value(args, "--input") ?? Value(args, "--webp") ?? (args.Length > 1 ? args[1] : null);
            if (string.IsNullOrWhiteSpace(input) || !File.Exists(input))
            {
                Log.Write("MP4: не найден входной WebP");
                Environment.ExitCode = 2;
                return true;
            }

            var audio = Value(args, "--audio") ?? Value(args, "--audio-path") ?? Value(args, "--mp3");
            var output = Value(args, "--out") ?? Value(args, "--output") ?? Mp4Converter.DefaultOutputPath(input);
            var fps = Mp4Converter.DefaultFps;
            var fpsText = Value(args, "--fps");
            if (!string.IsNullOrWhiteSpace(fpsText) && int.TryParse(fpsText, out int parsed)) fps = parsed;
            Log.Write($"MP4 CLI: {input} → {output}" +
                      (string.IsNullOrWhiteSpace(audio) ? ", без звука" : ", MP3 " + audio) + $", {fps} FPS");
            var lastLogged = -1;
            var result = Mp4Converter.Convert(input, output, new Mp4ConversionOptions(audio, fps), percent =>
            {
                var step = percent / 25 * 25;
                if (step != lastLogged && step > 0)
                {
                    lastLogged = step;
                    Log.Write($"MP4 CLI: {step}%");
                }
            });
            Log.Write($"MP4 CLI готов: {result.OutputPath}, {result.Frames} кадров, {result.Width}×{result.Height}, " +
                      $"{result.VideoDuration.TotalSeconds:0.00} с видео, {result.AudioDuration.TotalSeconds:0.00} с аудио, " +
                      $"итог {result.OutputDuration.TotalSeconds:0.00} с, звук {(result.HasAudio ? "есть" : "нет")}, " +
                      $"{Math.Round(result.Bytes / 1024.0 / 1024.0, 2)} МБ");
            Environment.ExitCode = 0;
        }
        catch (Exception exception)
        {
            Log.Error("MP4 CLI", exception);
            Environment.ExitCode = 1;
        }
        return true;
    }

    private static string? Value(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }
}
