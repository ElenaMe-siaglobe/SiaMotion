/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace SiaMotion.Controls;

/// <summary>
/// Карточка темы: фон, рамка и внутренние отступы только из токенов темы.
/// В HUD-режиме VECTRA-9 на всех четырёх углах зажигаются акцентные уголки с мягким ореолом.
/// </summary>
public sealed class ThemeCard : Decorator
{
    public static readonly StyledProperty<IBrush?> FillProperty =
        AvaloniaProperty.Register<ThemeCard, IBrush?>(nameof(Fill));

    public static readonly StyledProperty<IBrush?> StrokeProperty =
        AvaloniaProperty.Register<ThemeCard, IBrush?>(nameof(Stroke));

    public static readonly StyledProperty<IBrush?> AccentProperty =
        AvaloniaProperty.Register<ThemeCard, IBrush?>(nameof(Accent));

    public static readonly StyledProperty<double> StrokeThicknessProperty =
        AvaloniaProperty.Register<ThemeCard, double>(nameof(StrokeThickness), 1.5);

    public static readonly StyledProperty<CornerRadius> RadiusProperty =
        AvaloniaProperty.Register<ThemeCard, CornerRadius>(nameof(Radius), new CornerRadius(14));

    public static new readonly StyledProperty<Thickness> PaddingProperty =
        AvaloniaProperty.Register<ThemeCard, Thickness>(nameof(Padding));

    public static readonly StyledProperty<bool> HudModeProperty =
        AvaloniaProperty.Register<ThemeCard, bool>(nameof(HudMode));

    static ThemeCard()
    {
        AffectsRender<ThemeCard>(FillProperty, StrokeProperty, AccentProperty, StrokeThicknessProperty, RadiusProperty, HudModeProperty);
        AffectsMeasure<ThemeCard>(PaddingProperty);
    }

    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public IBrush? Accent { get => GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    public double StrokeThickness { get => GetValue(StrokeThicknessProperty); set => SetValue(StrokeThicknessProperty, value); }
    public CornerRadius Radius { get => GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }
    public new Thickness Padding { get => GetValue(PaddingProperty); set => SetValue(PaddingProperty, value); }
    public bool HudMode { get => GetValue(HudModeProperty); set => SetValue(HudModeProperty, value); }

    protected override Size MeasureOverride(Size availableSize)
    {
        var padding = Padding;
        var child = Child;
        if (child is null)
        {
            return new Size(padding.Left + padding.Right, padding.Top + padding.Bottom);
        }

        double innerWidth = Math.Max(0, availableSize.Width - padding.Left - padding.Right);
        double innerHeight = Math.Max(0, availableSize.Height - padding.Top - padding.Bottom);
        child.Measure(new Size(innerWidth, innerHeight));
        return new Size(child.DesiredSize.Width + padding.Left + padding.Right, child.DesiredSize.Height + padding.Top + padding.Bottom);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var padding = Padding;
        Child?.Arrange(new Rect(padding.Left, padding.Top, Math.Max(0, finalSize.Width - padding.Left - padding.Right), Math.Max(0, finalSize.Height - padding.Top - padding.Bottom)));
        return finalSize;
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (bounds.Width <= 0 || bounds.Height <= 0) return;

        var rect = bounds.Deflate(1);
        if (Fill is not null) context.DrawRectangle(Fill, null, new RoundedRect(rect, Radius));
        if (Stroke is not null && StrokeThickness > 0)
            context.DrawRectangle(null, new Pen(Stroke, StrokeThickness), new RoundedRect(rect, Radius));

        if (!HudMode || Accent is not ISolidColorBrush accent || bounds.Width < 32 || bounds.Height < 32) return;

        var color = accent.Color;
        var core = new SolidColorBrush(color);
        var innerGlow = new SolidColorBrush(Color.FromArgb(92, color.R, color.G, color.B));
        var outerGlow = new SolidColorBrush(Color.FromArgb(30, color.R, color.G, color.B));
        var corePen = new Pen(core, 2.25);
        var innerPen = new Pen(innerGlow, 5);
        var outerPen = new Pen(outerGlow, 9);
        double width = bounds.Width;
        double height = bounds.Height;
        const double inset = 1.5;
        const double length = 19;
        const double dot = 2.4;

        void Corner(Point vertex, Vector horizontal, Vector vertical)
        {
            foreach (var direction in new[] { horizontal, vertical })
            {
                var end = vertex + direction * length;
                context.DrawLine(outerPen, vertex, end);
                context.DrawLine(innerPen, vertex, end);
                context.DrawLine(corePen, vertex, end);
            }
            context.DrawEllipse(core, null, vertex, dot, dot);
        }

        // Четыре угла: лучи каждого направлены внутрь карточки; ядро яркое, ореол мягкий.
        Corner(new Point(inset, inset), new Vector(1, 0), new Vector(0, 1));
        Corner(new Point(width - inset, inset), new Vector(-1, 0), new Vector(0, 1));
        Corner(new Point(width - inset, height - inset), new Vector(-1, 0), new Vector(0, -1));
        Corner(new Point(inset, height - inset), new Vector(1, 0), new Vector(0, -1));
    }
}
