/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
namespace SiaMotion.Models;

/// <summary>Снимок состояния записи для формы, трея и API.</summary>
public sealed record RecorderSnapshot(
    bool IsRecording,
    bool IsProcessing,
    int Frames,
    TimeSpan Elapsed,
    int Width,
    int Height,
    string OutputPath,
    string? Error,
    string Message,
    string Mp4Path = "",
    int Mp4Percent = 0,
    bool IsConvertingMp4 = false)
{
    public static RecorderSnapshot Idle(string message = "готов") =>
        new(false, false, 0, TimeSpan.Zero, 0, 0, string.Empty, null, message);
}
