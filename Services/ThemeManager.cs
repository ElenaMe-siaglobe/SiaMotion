/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using SiaMotion.Models;

namespace SiaMotion.Services;

/// <summary>
/// Загружает themes/*.json и применяет выбранную тему к ресурсам приложения.
/// Цвета, радиусы, толщины рамок и шрифты — только из данных темы (Стандарт №2).
/// </summary>
public static class ThemeManager
{
    private static readonly List<ThemeSpec> _themes = new();
    public static IReadOnlyList<ThemeSpec> Themes => _themes;
    public static ThemeSpec Current { get; private set; } = new();
    public static event Action? Changed;

    public static void Initialize(string directory)
    {
        _themes.Clear();
        if (Directory.Exists(directory))
        {
            foreach (string file in Directory.GetFiles(directory, "*.json").OrderBy(Path.GetFileName))
            {
                try
                {
                    using var document = JsonDocument.Parse(File.ReadAllText(file));
                    JsonElement r = document.RootElement;
                    JsonElement c = r.GetProperty("colors");
                    JsonElement g = r.TryGetProperty("geometry", out var gg) ? gg : default;
                    JsonElement f = r.TryGetProperty("fonts", out var ff) ? ff : default;
                    string Color(string key, string fallback) =>
                        c.TryGetProperty(key, out var value) ? value.GetString() ?? fallback : fallback;
                    double Geo(string key, double fallback) =>
                        g.ValueKind == JsonValueKind.Object && g.TryGetProperty(key, out var value) && value.TryGetDouble(out double d) ? d : fallback;
                    string Font(string key, string fallback) =>
                        f.ValueKind == JsonValueKind.Object && f.TryGetProperty(key, out var value) ? value.GetString() ?? fallback : fallback;

                    var aliases = new List<string>();
                    if (r.TryGetProperty("aliases", out var aliasNode) && aliasNode.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in aliasNode.EnumerateArray())
                        {
                            string? alias = item.GetString();
                            if (!string.IsNullOrWhiteSpace(alias)) aliases.Add(alias.Trim());
                        }
                    }

                    _themes.Add(new ThemeSpec
                    {
                        Id = r.GetProperty("id").GetString() ?? "",
                        DisplayName = r.GetProperty("display_name").GetString() ?? r.GetProperty("id").GetString() ?? "",
                        Order = r.TryGetProperty("order", out var order) && order.TryGetInt32(out int o) ? o : 100,
                        IsHud = r.TryGetProperty("hud", out var hud) && hud.ValueKind == JsonValueKind.True,
                        Aliases = aliases,
                        Bg = Color("bg", "#FFFFFF"),
                        Panel = Color("panel", "#FFFFFF"),
                        PanelAlt = Color("panel_alt", "#F2F5F9"),
                        SliderTrack = Color("slider_track", "#E5EBF3"),
                        Line = Color("line", "#D8E1EC"),
                        LineStrong = Color("line_strong", "#BCC8D6"),
                        BorderBlock = Color("border_block", "#8A9BAE"),
                        Text = Color("text", "#16202A"),
                        Muted = Color("muted", "#536273"),
                        Accent = Color("accent", "#2563EB"),
                        AccentHover = Color("accent_hover", "#1D4ED8"),
                        AccentSoft = Color("accent_soft", "#E8F0FF"),
                        AccentText = Color("accent_text", "#FFFFFF"),
                        Blue = Color("blue", "#2563EB"),
                        Green = Color("green", "#15803D"),
                        GreenSoft = Color("green_soft", "#E7F6EC"),
                        Warn = Color("warn", "#A16207"),
                        Alarm = Color("alarm", "#DC2626"),
                        AlarmSoft = Color("alarm_soft", "#FDE8E8"),
                        Header = Color("header", "#FFFFFF"),
                        HeaderText = Color("header_text", "#16202A"),
                        InputBg = Color("input_bg", "#F8FAFC"),
                        Selection = Color("selection", "#552563EB"),
                        PrimaryBg = Color("primary_bg", "#2563EB"),
                        PrimaryFg = Color("primary_fg", "#FFFFFF"),
                        PrimaryBorder = Color("primary_border", "#2563EB"),
                        PrimaryHoverBg = Color("primary_hover_bg", "#1D4ED8"),
                        PrimaryHoverBorder = Color("primary_hover_border", "#1D4ED8"),
                        LogoFg = Color("logo_fg", "#FFFFFF"),
                        Monospace = Font("monospace", "Cascadia Mono, Consolas, Segoe UI"),
                        UiFont = Font("ui", "Segoe UI"),
                        CardRadius = Geo("card_radius", 12),
                        ButtonRadius = Geo("button_radius", 10),
                        CardBorderThickness = Geo("card_border_thickness", 1.5),
                        WindowBorderThickness = Math.Max(1.0, Geo("window_border_thickness", 1.5)),
                        SliderTrackThickness = Geo("slider_track_thickness", 12),
                        SliderThumbSize = Geo("slider_thumb_size", 24),
                    });
                }
                catch (Exception error)
                {
                    Console.Error.WriteLine($"Тема {Path.GetFileName(file)} не загружена: {error.Message}");
                }
            }
        }
        if (_themes.Count == 0)
        {
            _themes.Add(new ThemeSpec { Id = "luma-1", DisplayName = "LUMA-1" });
        }
        _themes.Sort((a, b) => a.Order.CompareTo(b.Order));
        Current = _themes[0];
    }

    public static ThemeSpec? Find(string? idOrAlias)
    {
        string key = (idOrAlias ?? "").Trim();
        if (key.Length == 0) return null;
        return _themes.FirstOrDefault(t => t.Id.Equals(key, StringComparison.OrdinalIgnoreCase))
            ?? _themes.FirstOrDefault(t => t.DisplayName.Equals(key, StringComparison.OrdinalIgnoreCase))
            ?? _themes.FirstOrDefault(t => t.Aliases.Any(a => a.Equals(key, StringComparison.OrdinalIgnoreCase)));
    }

    public static bool Has(string? idOrAlias) => Find(idOrAlias) is not null;

    public static ThemeSpec Resolve(string? idOrAlias) => Find(idOrAlias) ?? _themes[0];

    private static bool IsDarkBackground(string hex)
    {
        try
        {
            var color = Color.Parse(hex);
            double luminance = (0.2126 * color.R + 0.7152 * color.G + 0.0722 * color.B) / 255.0;
            return luminance < 0.5;
        }
        catch
        {
            return false;
        }
    }

    public static void Apply(string idOrAlias, bool persist = true)
    {
        ThemeSpec t = Resolve(idOrAlias);
        Current = t;
        if (Application.Current is { } app)
        {
            var r = app.Resources;
            r["FlBgBrush"] = Brush(t.Bg);
            r["FlPanelBrush"] = Brush(t.Panel);
            r["FlPanelAltBrush"] = Brush(t.PanelAlt);
            r["FlSliderTrackBrush"] = Brush(t.SliderTrack);
            r["FlLineBrush"] = Brush(t.Line);
            r["FlLineStrongBrush"] = Brush(t.LineStrong);
            r["FlBorderBrush"] = Brush(t.BorderBlock);
            r["FlTextBrush"] = Brush(t.Text);
            r["FlMutedBrush"] = Brush(t.Muted);
            r["FlAccentBrush"] = Brush(t.Accent);
            r["FlAccentHoverBrush"] = Brush(t.AccentHover);
            r["FlAccentSoftBrush"] = Brush(t.AccentSoft);
            r["FlAccentTextBrush"] = Brush(t.AccentText);
            r["FlBlueBrush"] = Brush(t.Blue);
            r["FlGreenBrush"] = Brush(t.Green);
            r["FlGreenSoftBrush"] = Brush(t.GreenSoft);
            r["FlWarnBrush"] = Brush(t.Warn);
            r["FlAlarmBrush"] = Brush(t.Alarm);
            r["FlAlarmSoftBrush"] = Brush(t.AlarmSoft);
            r["FlHeaderBrush"] = Brush(t.Header);
            r["FlHeaderTextBrush"] = Brush(t.HeaderText);
            r["FlInputBgBrush"] = Brush(t.InputBg);
            r["FlSelectionBrush"] = Brush(t.Selection);
            r["FlPrimaryBgBrush"] = Brush(t.PrimaryBg);
            r["FlPrimaryFgBrush"] = Brush(t.PrimaryFg);
            r["FlPrimaryBorderBrush"] = Brush(t.PrimaryBorder);
            r["FlPrimaryHoverBgBrush"] = Brush(t.PrimaryHoverBg);
            r["FlPrimaryHoverBorderBrush"] = Brush(t.PrimaryHoverBorder);
            r["FlLogoFgBrush"] = Brush(t.LogoFg);
            r["FlUiFont"] = new FontFamily(t.UiFont);
            r["FlMonoFont"] = new FontFamily(t.Monospace);
            r["FlCardRadius"] = new CornerRadius(t.CardRadius);
            r["FlButtonRadius"] = new CornerRadius(t.ButtonRadius);
            r["FlCardBorderThickness"] = t.CardBorderThickness;
            r["FlWindowBorderThickness"] = new Thickness(t.WindowBorderThickness);
            double inner = Math.Max(0, t.CardRadius - t.WindowBorderThickness);
            r["FlWindowInnerRadius"] = new CornerRadius(inner);
            r["FlSliderTrackThick"] = t.SliderTrackThickness;
            r["FlSliderThumbSize"] = t.SliderThumbSize;
            r["FlHudMode"] = t.IsHud;
            // Флажковые контролы Fluent (ToggleSwitch, RadioButton) — в цветах темы, без системного синего.
            r["ToggleSwitchFillOn"] = Brush(t.Accent);
            r["ToggleSwitchFillOnPointerOver"] = Brush(t.AccentHover);
            r["ToggleSwitchFillOnPressed"] = Brush(t.AccentHover);
            r["ToggleSwitchFillOnDisabled"] = Brush(t.Muted);
            r["ToggleSwitchStrokeOn"] = Brush(t.Accent);
            r["ToggleSwitchStrokeOnPointerOver"] = Brush(t.AccentHover);
            r["ToggleSwitchStrokeOnPressed"] = Brush(t.AccentHover);
            r["ToggleSwitchStrokeOnDisabled"] = Brush(t.Muted);
            r["ToggleSwitchKnobFillOn"] = Brush(t.LogoFg);
            r["ToggleSwitchKnobFillOnPressed"] = Brush(t.LogoFg);
            r["ToggleSwitchKnobFillOnDisabled"] = Brush(t.Panel);
            r["ToggleSwitchFillOff"] = Brush(t.InputBg);
            r["ToggleSwitchFillOffPointerOver"] = Brush(t.PanelAlt);
            r["ToggleSwitchFillOffPressed"] = Brush(t.PanelAlt);
            r["ToggleSwitchStrokeOff"] = Brush(t.LineStrong);
            r["ToggleSwitchStrokeOffPointerOver"] = Brush(t.Accent);
            r["ToggleSwitchStrokeOffPressed"] = Brush(t.Accent);
            r["ToggleSwitchStrokeOffDisabled"] = Brush(t.Muted);
            r["ToggleSwitchKnobFillOff"] = Brush(t.Text);
            r["ToggleSwitchKnobFillOffPressed"] = Brush(t.Text);
            r["ToggleSwitchKnobFillOffDisabled"] = Brush(t.Muted);
            r["ToggleSwitchContentForeground"] = Brush(t.Text);
            r["ToggleSwitchContainerBackground"] = Brushes.Transparent;
            r["RadioButtonForeground"] = Brush(t.Text);
            r["RadioButtonForegroundPressed"] = Brush(t.Text);
            r["RadioButtonForegroundDisabled"] = Brush(t.Muted);
            r["RadioButtonBackground"] = Brushes.Transparent;
            r["RadioButtonBackgroundPressed"] = Brush(t.AccentSoft);
            r["RadioButtonBackgroundDisabled"] = Brushes.Transparent;
            r["RadioButtonBorderBrush"] = Brush(t.LineStrong);
            r["RadioButtonOuterEllipseFill"] = Brush(t.InputBg);
            r["RadioButtonOuterEllipseCheckedFill"] = Brush(t.Accent);
            r["RadioButtonOuterEllipseCheckedFillPointerOver"] = Brush(t.AccentHover);
            r["RadioButtonOuterEllipseCheckedFillPressed"] = Brush(t.AccentHover);
            r["RadioButtonCheckGlyphFill"] = Brush(t.LogoFg);
            r["RadioButtonCheckGlyphStroke"] = Brush(t.LogoFg);
            // Тёмная палитра без HUD-уголков (QUBIT-11) тоже включает тёмный вариант Fluent-контролов.
            app.RequestedThemeVariant = t.IsHud || IsDarkBackground(t.Bg) ? ThemeVariant.Dark : ThemeVariant.Light;
        }
        if (persist)
        {
            RuntimeSettings.Update(state => state.Theme = t.Id);
        }
        Changed?.Invoke();
    }

    private static SolidColorBrush Brush(string hex) => new(Color.Parse(hex));
}
