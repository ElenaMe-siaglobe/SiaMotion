/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;
using SiaMotion.Controls;
using SiaMotion.Services;

namespace SiaMotion;

/// <summary>
/// Немодальная форма настроек SiaMotion по Стандарту №2 (эталон SiaBlank):
/// широкие карточки «Общие параметры» → «Отображение» → «Ярлык и трей» → «О программе»,
/// два слайдера Slider.aged в ряд, два чекбокса в ряд, живые темы и три языка.
/// </summary>
public partial class SettingsWindow : Window
{
    private const double TitleBarHeight = 56;
    private const string MaxIconGeometry = "M5 5h14v14H5z";
    private const string RestoreIconGeometry = "M9 9h10v10H9z M5 15V5h10";
    private readonly MainWindow _owner;
    private readonly double _heightAtScaleOne;
    private bool _loading = true;

    public Localizer Loc => Localizer.Instance;
    private Slider FontSliderCtl => this.FindControl<Slider>("FontSlider")!;
    private Slider ZoomSliderCtl => this.FindControl<Slider>("ZoomSlider")!;
    private CheckBox StartInTrayCheckCtl => this.FindControl<CheckBox>("StartInTrayCheck")!;
    private CheckBox OpenMaximizedCheckCtl => this.FindControl<CheckBox>("OpenMaximizedCheck")!;
    private TextBlock FontValueTextCtl => this.FindControl<TextBlock>("FontValueText")!;
    private TextBlock ZoomValueTextCtl => this.FindControl<TextBlock>("ZoomValueText")!;

    public SettingsWindow(MainWindow owner)
    {
        AvaloniaXamlLoader.Load(this);
        DataContext = this;
        WindowChrome.ApplyWorkAreaFit(this, 940, 712, 760, 600);
        _heightAtScaleOne = Height;
        _owner = owner;
        var titleBar = this.FindControl<Border>("TitleBar");
        if (titleBar is not null) WindowChrome.AttachDrag(this, titleBar);

        var cfg = RuntimeSettings.Current;
        this.FindControl<TextBlock>("AboutVersionText")!.Text = $"v{AppConfig.Version} · {AppConfig.Build}";
        this.FindControl<TextBlock>("UpdateStatusText")!.Text = Loc["settings.update_note"];
        FontSliderCtl.Value = cfg.FontSize;
        ZoomSliderCtl.Value = cfg.Zoom;
        StartInTrayCheckCtl.IsChecked = cfg.StartInTray;
        OpenMaximizedCheckCtl.IsChecked = cfg.OpenMaximized;
        UpdateLabels();
        UpdateActive();

        FontSliderCtl.ValueChanged += (_, _) => OnScaleChanged();
        ZoomSliderCtl.ValueChanged += (_, _) => OnScaleChanged();
        StartInTrayCheckCtl.PropertyChanged += (_, e) => { if (e.Property == ToggleButton.IsCheckedProperty && !_loading) OnOptionChanged(); };
        OpenMaximizedCheckCtl.PropertyChanged += (_, e) => { if (e.Property == ToggleButton.IsCheckedProperty && !_loading) OnOptionChanged(); };
        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty && this.FindControl<Avalonia.Controls.Shapes.Path>("SettingsMaxIcon") is { } icon)
            {
                icon.Data = StreamGeometry.Parse(WindowState == WindowState.Maximized ? RestoreIconGeometry : MaxIconGeometry);
            }
        };
        ThemeManager.Changed += OnAppearanceChanged;
        RuntimeSettings.Changed += OnRuntimeSettingsChanged;
        Localizer.Instance.PropertyChanged += OnLocalizerChanged;
        Closed += (_, _) =>
        {
            ThemeManager.Changed -= OnAppearanceChanged;
            RuntimeSettings.Changed -= OnRuntimeSettingsChanged;
            Localizer.Instance.PropertyChanged -= OnLocalizerChanged;
        };
        Opened += (_, _) => ApplyScale();
        _loading = false;
        ApplyScale();
    }

    private void OnAppearanceChanged() => Dispatcher.UIThread.Post(UpdateActive);

    private void OnRuntimeSettingsChanged() => Dispatcher.UIThread.Post(() =>
    {
        SyncControlsFromRuntime();
        UpdateLabels();
        UpdateActive();
        ApplyScale();
    });

    private void SyncControlsFromRuntime()
    {
        var cfg = RuntimeSettings.Current;
        bool previousLoading = _loading;
        _loading = true;
        try
        {
            if (Math.Abs(FontSliderCtl.Value - cfg.FontSize) > 0.01) FontSliderCtl.Value = cfg.FontSize;
            if (Math.Abs(ZoomSliderCtl.Value - cfg.Zoom) > 0.001) ZoomSliderCtl.Value = cfg.Zoom;
            if (StartInTrayCheckCtl.IsChecked != cfg.StartInTray) StartInTrayCheckCtl.IsChecked = cfg.StartInTray;
            if (OpenMaximizedCheckCtl.IsChecked != cfg.OpenMaximized) OpenMaximizedCheckCtl.IsChecked = cfg.OpenMaximized;
        }
        finally
        {
            _loading = previousLoading;
        }
    }

    private void OnLocalizerChanged(object? sender, PropertyChangedEventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        if (this.FindControl<TextBlock>("UpdateStatusText") is { } status) status.Text = Loc["settings.update_note"];
    });

    private void UpdateActive()
    {
        string lang = Localizer.Instance.Language;
        SetChoice("SettingsLangRuButton", lang == "ru");
        SetChoice("SettingsLangEnButton", lang == "en");
        SetChoice("SettingsLangZhButton", lang == "zh");

        string theme = ThemeManager.Current.Id;
        var themeButtons = new (string Button, string Id)[]
        {
            ("SettingsThemeLumaButton", "luma-1"),
            ("SettingsThemeVectraButton", "vectra-9"),
            ("SettingsThemeKiberButton", "kiber-7"),
            ("SettingsThemeQubitButton", "qubit-11"),
        };
        foreach (var (buttonName, id) in themeButtons)
        {
            if (this.FindControl<Button>(buttonName) is not { } button) continue;
            var spec = ThemeManager.Find(id);
            button.Content = spec?.DisplayName ?? "";
            button.IsVisible = spec is not null;
            button.Classes.Set("active", theme.Equals(id, StringComparison.OrdinalIgnoreCase));
        }
    }

    private void SetChoice(string buttonName, bool active)
    {
        if (this.FindControl<Button>(buttonName) is { } button) button.Classes.Set("active", active);
    }

    private void UpdateLabels()
    {
        var cfg = RuntimeSettings.Current;
        FontValueTextCtl.Text = Loc.Format("settings.px_fmt", cfg.FontSize);
        ZoomValueTextCtl.Text = Loc.Format("settings.percent_fmt", Math.Round(cfg.Zoom * 100));
    }

    private void OnScaleChanged()
    {
        if (_loading) return;
        int font = Math.Clamp((int)Math.Round(FontSliderCtl.Value), 14, 32);
        double zoom = Math.Clamp(Math.Round(ZoomSliderCtl.Value / 0.05) * 0.05, 0.8, 1.4);
        RuntimeSettings.Update(state =>
        {
            state.FontSize = font;
            state.Zoom = zoom;
        });
        UpdateLabels();
        _owner.ApplyAppearance();
        ApplyScale();
    }

    private void OnOptionChanged()
    {
        RuntimeSettings.Update(state =>
        {
            state.StartInTray = StartInTrayCheckCtl.IsChecked == true;
            state.OpenMaximized = OpenMaximizedCheckCtl.IsChecked == true;
        });
    }

    private void ApplyScale()
    {
        double scale = Math.Clamp(RuntimeSettings.Current.Zoom, 0.8, 1.4);
        var host = this.FindControl<LayoutTransformControl>("SettingsScaleHost");
        if (host is not null)
            host.LayoutTransform = Math.Abs(scale - 1.0) < 0.001 ? null : new ScaleTransform(scale, scale);
        if (WindowState != WindowState.Normal || _loading) return;

        double contentAtScaleOne = Math.Max(0, _heightAtScaleOne - TitleBarHeight);
        double desired = TitleBarHeight + contentAtScaleOne * scale;
        double minHeight = Math.Max(1, MinHeight);
        double max = Math.Max(minHeight, WindowChrome.WorkAreaHeightLimit(this));
        double target = Math.Clamp(desired, minHeight, max);
        double oldHeight = Height;
        if (Math.Abs(target - oldHeight) <= 0.5) return;
        Height = target;
        if (IsVisible)
        {
            var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary ?? Screens.All.FirstOrDefault();
            double scaling = screen?.Scaling is > 0 ? screen.Scaling : 1.0;
            int shift = (int)Math.Round((target - oldHeight) * scaling / 2.0);
            Position = new PixelPoint(Position.X, Position.Y - shift);
        }
    }

    private void OnLanguageClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string code }) _owner.SelectLanguage(code);
    }

    private void OnThemeClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id }) _owner.SelectTheme(id);
    }

    private void OnUpdateClick(object? sender, RoutedEventArgs e)
    {
        if (this.FindControl<TextBlock>("UpdateStatusText") is { } status) status.Text = Loc["settings.update_started"];
    }

    private void OnMinimizeClick(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximizeClick(object? sender, RoutedEventArgs e) => WindowChrome.ToggleMaximize(this);
    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
    private void OnOpenSiteClick(object? sender, RoutedEventArgs e) => OpenUrl("https://siaplc.ru");
    private void OnOpenAuthorClick(object? sender, RoutedEventArgs e) => OpenUrl("https://vk.ru/siaplc");

    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { /* ссылка не критична для работы */ }
    }
}
