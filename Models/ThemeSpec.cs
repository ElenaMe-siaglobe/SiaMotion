/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;

namespace SiaMotion.Models;

/// <summary>Палитра, геометрия и шрифты темы из themes/*.json (Стандарт №2).</summary>
public sealed class ThemeSpec
{
    public string Id { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public int Order { get; init; }
    public bool IsHud { get; init; }
    public IReadOnlyList<string> Aliases { get; init; } = Array.Empty<string>();
    public string Bg { get; init; } = "#FFFFFF";
    public string Panel { get; init; } = "#FFFFFF";
    public string PanelAlt { get; init; } = "#F2F5F9";
    public string SliderTrack { get; init; } = "#E5EBF3";
    public string Line { get; init; } = "#D8E1EC";
    public string LineStrong { get; init; } = "#BCC8D6";
    public string BorderBlock { get; init; } = "#8A9BAE";
    public string Text { get; init; } = "#16202A";
    public string Muted { get; init; } = "#536273";
    public string Accent { get; init; } = "#2563EB";
    public string AccentHover { get; init; } = "#1D4ED8";
    public string AccentSoft { get; init; } = "#E8F0FF";
    public string AccentText { get; init; } = "#FFFFFF";
    public string Blue { get; init; } = "#2563EB";
    public string Green { get; init; } = "#15803D";
    public string GreenSoft { get; init; } = "#E7F6EC";
    public string Warn { get; init; } = "#A16207";
    public string Alarm { get; init; } = "#DC2626";
    public string AlarmSoft { get; init; } = "#FDE8E8";
    public string Header { get; init; } = "#FFFFFF";
    public string HeaderText { get; init; } = "#16202A";
    public string InputBg { get; init; } = "#F8FAFC";
    public string Selection { get; init; } = "#552563EB";
    public string PrimaryBg { get; init; } = "#2563EB";
    public string PrimaryFg { get; init; } = "#FFFFFF";
    public string PrimaryBorder { get; init; } = "#2563EB";
    public string PrimaryHoverBg { get; init; } = "#1D4ED8";
    public string PrimaryHoverBorder { get; init; } = "#1D4ED8";
    public string LogoFg { get; init; } = "#FFFFFF";
    public string Monospace { get; init; } = "Cascadia Mono, Consolas, Segoe UI";
    public string UiFont { get; init; } = "Segoe UI";
    public double CardRadius { get; init; } = 12;
    public double ButtonRadius { get; init; } = 10;
    public double CardBorderThickness { get; init; } = 1.5;
    public double WindowBorderThickness { get; init; } = 1.5;
    public double SliderTrackThickness { get; init; } = 12;
    public double SliderThumbSize { get; init; } = 24;
}
