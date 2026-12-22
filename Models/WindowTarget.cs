/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
namespace SiaMotion.Models;

/// <summary>Окно, выбранное для записи. Заголовок — только для человека.</summary>
public sealed record WindowTarget(IntPtr Handle, string Title, string ClassName, int Width, int Height)
{
    public string Display => $"{Title} · {Width}×{Height}";

    public override string ToString() => Display;
}
