/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SiaMotion.Controls;
using SiaMotion.Models;
using SiaMotion.Services;
using SiaMotion.Webp;

namespace SiaMotion;

/// <summary>
/// Главное окно SiaMotion по Стандарту №2: своя тематическая шапка, три языка, четыре темы,
/// акцентная внешняя рамка, канонический подвал, именованный канал \\.\pipe\sia.motion.
/// Здесь же живут рабочие настройки записи: окно, пресет, параметры кадра и кнопка записи.
/// </summary>
public partial class MainWindow : Window, INotifyPropertyChanged
{
    private static readonly (string Button, string Id)[] ThemeButtons =
    {
        ("ThemeLumaButton", "luma-1"),
        ("ThemeVectraButton", "vectra-9"),
        ("ThemeKiberButton", "kiber-7"),
        ("ThemeQubitButton", "qubit-11"),
    };

    private const string MaxIconGeometry = "M5 5h14v14H5z";
    private const string RestoreIconGeometry = "M9 9h10v10H9z M5 15V5h10";
    private const string DefaultHotkey = "Ctrl+Alt+M";

    private readonly AppSettingsStore _store = new();
    private readonly AppSettings _settings;
    private readonly WindowEnumerator _windows = new();
    private readonly RecordingService _recorder;
    private readonly HotkeyService _hotkey = new();
    private readonly TrayService _tray;
    private readonly ApiServer _api;
    private readonly PipeServer _pipe;
    private readonly DispatcherTimer _pipePulseTimer;
    private readonly DateTime _startedAt = DateTime.Now;

    private SettingsWindow? _settingsWindow;
    private WindowTarget? _selectedWindow;
    private PresetItem _selectedPreset = null!;
    private int _fps;
    private int _width;
    private int _height;
    private int _autoSave;
    private bool _applyingPreset;
    private string _hotkeyText = DefaultHotkey;
    private string _outputFolder = "WEBP";
    private bool _privateShowcase;
    private string _hotkeyStatus = string.Empty;
    private string _error = string.Empty;
    private string _lastSavedPath = string.Empty;
    private bool _isRecording;
    private bool _isProcessing;
    private int _frames;
    private TimeSpan _elapsed;
    private int _targetWidth;
    private int _targetHeight;
    private bool _startedHidden;
    private bool _autoConvertMp4;
    private string _audioPath = string.Empty;
    private string _mp4Path = string.Empty;
    private int _mp4Percent;
    private bool _isConvertingMp4;

    private int _pipeCommandCount;
    private int _pipeConnections;
    private bool _pipeActive;
    private string _pipeLastCommand = string.Empty;

    public new event PropertyChangedEventHandler? PropertyChanged;

    public Localizer Loc => Localizer.Instance;

    internal RecordingService Recorder => _recorder;

    public ObservableCollection<WindowTarget> Windows { get; } = new();

    public ObservableCollection<PresetItem> Presets { get; } = new();

    public MainWindow()
    {
        AvaloniaXamlLoader.Load(this);

        _settings = _store.Load();
        _fps = Math.Clamp(_settings.Fps, 1, 30);
        _width = Math.Clamp(_settings.Width, 0, 4096);
        _height = Math.Clamp(_settings.Height, 0, 4096);
        _autoSave = Math.Clamp(_settings.AutoSaveSeconds, 0, 3600);
        _hotkeyText = string.IsNullOrWhiteSpace(_settings.Hotkey) ? DefaultHotkey : _settings.Hotkey;
        _outputFolder = string.IsNullOrWhiteSpace(_settings.OutputFolder) ? "WEBP" : _settings.OutputFolder;
        _autoConvertMp4 = _settings.AutoConvertMp4;
        _audioPath = _settings.AudioPath ?? string.Empty;

        foreach (var preset in WebpPresets.All)
        {
            Presets.Add(new PresetItem(preset));
        }
        _selectedPreset = Presets.FirstOrDefault(p => string.Equals(p.Id, _settings.Preset, StringComparison.OrdinalIgnoreCase))
                          ?? Presets[0];
        // Привязки ставим после загрузки appsettings.json и списка пресетов, иначе NumericUpDown и ComboBox
        // успевают прочитать нули и пустой SelectedItem до заполнения полей.
        DataContext = this;

        WindowChrome.ApplyWorkAreaFit(this, 1320, 880, 1080, 680);

        if (this.FindControl<TextBlock>("VersionText") is { } versionText)
        {
            versionText.Text = $"v{AppConfig.Version} · {AppConfig.Build}";
        }

        _recorder = new RecordingService(new ClientAreaCapture(), _windows);
        _recorder.StateChanged += OnRecorderStateChanged;
        _hotkey.Pressed += OnHotkeyPressed;

        _tray = new TrayService(this);
        _tray.Start();

        _pipePulseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        _pipePulseTimer.Tick += (_, _) =>
        {
            _pipePulseTimer.Stop();
            _pipeActive = false;
            UpdatePipeStatus();
        };
        _pipe = new PipeServer(RuntimeSettings.ReadPipeName());
        _pipe.Activity += OnPipeActivity;
        _pipe.ConnectionsChanged += OnPipeConnectionsChanged;
        _pipe.Start(HandlePipeAsync);

        _api = new ApiServer(this, RuntimeSettings.Current.Port);
        _api.Start();

        RuntimeSettings.Changed += OnRuntimeSettingsChanged;
        ThemeManager.Changed += OnThemeChanged;
        Localizer.Instance.PropertyChanged += OnLocalizerChanged;

        RefreshWindows();
        UpdateActive();
        ApplyAppearance();
        ApplyHotkey(quiet: true);
        UpdateSelectionUi();
        UpdateRecordUi();
        UpdatePipeStatus();
    }

    // ------------------------------------------------------------------ привязки данных

    public WindowTarget? SelectedWindow
    {
        get => _selectedWindow;
        set
        {
            _selectedWindow = value;
            OnPropertyChanged();
            if (value is not null)
            {
                _settings.WindowTitle = value.Title;
                _store.Save(_settings);
            }
            UpdateSelectionUi();
        }
    }

    public PresetItem SelectedPreset
    {
        get => _selectedPreset;
        set
        {
            if (value is null || ReferenceEquals(_selectedPreset, value)) return;
            _selectedPreset = value;
            OnPropertyChanged();
            _settings.Preset = value.Id;
            if (value.Id != "custom")
            {
                _applyingPreset = true;
                _fps = Math.Clamp(value.Spec.Fps, 1, 30);
                _width = Math.Clamp(value.Spec.Width, 0, 4096);
                _height = Math.Clamp(value.Spec.Height, 0, 4096);
                _autoSave = Math.Clamp(value.Spec.MaxSeconds, 0, 3600);
                _settings.Fps = _fps;
                _settings.Width = _width;
                _settings.Height = _height;
                _settings.AutoSaveSeconds = _autoSave;
                _applyingPreset = false;
                OnPropertyChanged(nameof(FpsText));
                OnPropertyChanged(nameof(WidthText));
                OnPropertyChanged(nameof(HeightText));
                OnPropertyChanged(nameof(AutoSaveText));
            }
            _store.Save(_settings);
            UpdateSelectionUi();
        }
    }

    // Числовые поля — обычные тематические TextBox (без серых спиннеров Fluent NumericUpDown).
    // Значение фиксируется по потере фокуса; недопустимый ввод возвращает прежнее число.
    public string FpsText
    {
        get => _fps.ToString(CultureInfo.InvariantCulture);
        set
        {
            if (!int.TryParse((value ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            {
                OnPropertyChanged();
                return;
            }
            int next = Math.Clamp(parsed, 1, 30);
            if (next == _fps) { OnPropertyChanged(); return; }
            _fps = next;
            _settings.Fps = next;
            OnPropertyChanged();
            MarkCustom();
            _store.Save(_settings);
            UpdateSelectionUi();
        }
    }

    public string WidthText
    {
        get => _width.ToString(CultureInfo.InvariantCulture);
        set
        {
            if (!int.TryParse((value ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            {
                OnPropertyChanged();
                return;
            }
            int next = Math.Clamp(parsed, 0, 4096);
            if (next == _width) { OnPropertyChanged(); return; }
            _width = next;
            _settings.Width = next;
            OnPropertyChanged();
            MarkCustom();
            _store.Save(_settings);
            UpdateSelectionUi();
        }
    }

    public string HeightText
    {
        get => _height.ToString(CultureInfo.InvariantCulture);
        set
        {
            if (!int.TryParse((value ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            {
                OnPropertyChanged();
                return;
            }
            int next = Math.Clamp(parsed, 0, 4096);
            if (next == _height) { OnPropertyChanged(); return; }
            _height = next;
            _settings.Height = next;
            OnPropertyChanged();
            MarkCustom();
            _store.Save(_settings);
            UpdateSelectionUi();
        }
    }

    public string AutoSaveText
    {
        get => _autoSave.ToString(CultureInfo.InvariantCulture);
        set
        {
            if (!int.TryParse((value ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            {
                OnPropertyChanged();
                return;
            }
            int next = Math.Clamp(parsed, 0, 3600);
            if (next == _autoSave) { OnPropertyChanged(); return; }
            _autoSave = next;
            _settings.AutoSaveSeconds = next;
            OnPropertyChanged();
            MarkCustom();
            _store.Save(_settings);
            UpdateSelectionUi();
        }
    }

    public string HotkeyText
    {
        get => _hotkeyText;
        set
        {
            var next = value ?? string.Empty;
            if (_hotkeyText == next) return;
            _hotkeyText = next;
            _settings.Hotkey = next;
            _store.Save(_settings);
            OnPropertyChanged();
        }
    }

    public string OutputFolder
    {
        get => _privateShowcase ? "WEBP · путь скрыт для витрины" : _outputFolder;
        set
        {
            var next = string.IsNullOrWhiteSpace(value) ? "WEBP" : value.Trim();
            if (_outputFolder == next) return;
            _outputFolder = next;
            _settings.OutputFolder = next;
            _store.Save(_settings);
            OnPropertyChanged();
            OnPropertyChanged(nameof(OutputFolderFull));
            UpdateFileUi();
        }
    }

    public string OutputFolderFull => AppConfig.ResolveOutputFolder(_outputFolder);

    /// <summary>Галочка «Сразу конвертировать в MP4 после остановки записи».</summary>
    public bool AutoConvertMp4
    {
        get => _autoConvertMp4;
        set
        {
            if (_autoConvertMp4 == value) return;
            _autoConvertMp4 = value;
            _settings.AutoConvertMp4 = value;
            _store.Save(_settings);
            OnPropertyChanged();
        }
    }

    /// <summary>Необязательный MP3 для озвучки: используется автоконвертацией и ручной кнопкой.</summary>
    public string AudioPath
    {
        get => _privateShowcase ? "" : _audioPath;
        set
        {
            var next = (value ?? string.Empty).Trim();
            if (_audioPath == next) return;
            _audioPath = next;
            _settings.AudioPath = next;
            _store.Save(_settings);
            OnPropertyChanged();
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private void MarkCustom()
    {
        if (_applyingPreset || _selectedPreset.Id == "custom") return;
        _selectedPreset = Presets.First(p => p.Id == "custom");
        _settings.Preset = "custom";
        OnPropertyChanged(nameof(SelectedPreset));
    }

    // ------------------------------------------------------------------ оболочка: язык, тема, масштаб

    private void UpdateActive()
    {
        string lang = Localizer.Instance.Language;
        SetActiveClass("LangRuButton", lang == "ru");
        SetActiveClass("LangEnButton", lang == "en");
        SetActiveClass("LangZhButton", lang == "zh");
        UpdateThemeButtons();
    }

    private void SetActiveClass(string buttonName, bool active)
    {
        if (this.FindControl<Button>(buttonName) is { } button) button.Classes.Set("active", active);
    }

    private void UpdateThemeButtons()
    {
        string theme = ThemeManager.Current.Id;
        foreach (var (buttonName, id) in ThemeButtons)
        {
            if (this.FindControl<Button>(buttonName) is not { } button) continue;
            var spec = ThemeManager.Find(id);
            button.Content = spec?.DisplayName ?? "";
            button.IsVisible = spec is not null;
            button.Classes.Set("active", theme.Equals(id, StringComparison.OrdinalIgnoreCase));
        }
    }

    private void OnLangClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string code }) SelectLanguage(code);
    }

    /// <summary>Общий вход смены языка для шапки и формы настроек.</summary>
    public void SelectLanguage(string code)
    {
        if (!Localizer.Instance.HasLanguage(code)) return;
        Localizer.Instance.SetLanguage(code);
        RefreshLocalized();
    }

    private void OnThemeClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id }) SelectTheme(id);
    }

    /// <summary>Общий вход смены темы для шапки и формы настроек.</summary>
    public void SelectTheme(string id)
    {
        var spec = ThemeManager.Find(id);
        if (spec is null) return;
        ThemeManager.Apply(spec.Id);
        UpdateThemeButtons();
    }

    private void OnRuntimeSettingsChanged() => Dispatcher.UIThread.Post(ApplyAppearance);

    private void OnThemeChanged() => Dispatcher.UIThread.Post(UpdateThemeButtons);

    private void OnLocalizerChanged(object? sender, PropertyChangedEventArgs e) =>
        Dispatcher.UIThread.Post(RefreshLocalized);

    /// <summary>Перерисовать все динамические подписи после смены языка или темы.</summary>
    private void RefreshLocalized()
    {
        UpdateActive();
        foreach (var preset in Presets) preset.Refresh();
        UpdateSelectionUi();
        UpdateRecordUi();
        UpdatePipeStatus();
        if (this.FindControl<TextBlock>("HotkeyStatusText") is { } hotkey)
        {
            hotkey.Text = _hotkey.IsRegistered
                ? Loc.Format("main.hotkey_ok_fmt", _hotkey.Gesture)
                : Loc.Format("main.hotkey_fail_fmt", _hotkey.LastError);
        }
        _tray.RebuildMenu();
    }

    /// <summary>Размер шрифта задаёт базовый коэффициент, масштаб интерфейса — множитель.</summary>
    public void ApplyAppearance()
    {
        var host = this.FindControl<LayoutTransformControl>("UiScaleHost");
        if (host is null) return;
        double scale = RuntimeSettings.Current.UiScale;
        host.LayoutTransform = Math.Abs(scale - 1.0) < 0.001 ? null : new ScaleTransform(scale, scale);
    }

    // ------------------------------------------------------------------ выбор окна, пресет, результат

    public void RefreshWindows()
    {
        var previousHandle = _selectedWindow?.Handle ?? IntPtr.Zero;
        var list = _windows.List();
        Windows.Clear();
        foreach (var window in list) Windows.Add(window);

        WindowTarget? match = null;
        if (previousHandle != IntPtr.Zero)
        {
            match = list.FirstOrDefault(window => window.Handle == previousHandle);
        }
        if (match is null && !string.IsNullOrWhiteSpace(_settings.WindowTitle))
        {
            match = list.FirstOrDefault(window =>
                window.Title.Contains(_settings.WindowTitle, StringComparison.CurrentCultureIgnoreCase));
        }

        SelectedWindow = match;
        UpdateSelectionUi();
        _tray.RebuildMenu();
    }

    private void OnRefreshWindowsClick(object? sender, RoutedEventArgs e) => RefreshWindows();

    private void UpdateSelectionUi()
    {
        if (this.FindControl<TextBlock>("WindowInfoText") is { } info)
        {
            info.Text = _selectedWindow is null
                ? Loc.Format("main.window_count_fmt", Windows.Count)
                : Loc.Format("main.window_selected_fmt", _selectedWindow.Title, _selectedWindow.Width, _selectedWindow.Height);
        }
        if (this.FindControl<TextBlock>("OutputPlanText") is { } plan)
        {
            plan.Text = BuildOutputPlan();
        }
        UpdateFileUi();
    }

    /// <summary>Фактический размер, который получится у выбранного окна, и признак точного совпадения 1:1.</summary>
    private string BuildOutputPlan()
    {
        var window = _selectedWindow;
        if (window is null || window.Width <= 0 || window.Height <= 0)
        {
            return _width <= 0 && _height <= 0
                ? Loc["plan.choose_window_1to1"]
                : Loc["plan.choose_window"];
        }

        var sourceWidth = window.Width;
        var sourceHeight = window.Height;
        var width = _width;
        var height = _height;
        var noUpscale = _selectedPreset.Spec.NoUpscale;
        if (width <= 0 && height <= 0)
        {
            width = sourceWidth;
            height = sourceHeight;
        }
        else if (width <= 0)
        {
            if (noUpscale && height >= sourceHeight)
            {
                width = sourceWidth;
                height = sourceHeight;
            }
            else
            {
                width = Math.Max(1, (int)Math.Round(sourceWidth * (height / (double)sourceHeight)));
            }
        }
        else if (height <= 0)
        {
            if (noUpscale && width >= sourceWidth)
            {
                width = sourceWidth;
                height = sourceHeight;
            }
            else
            {
                height = Math.Max(1, (int)Math.Round(sourceHeight * (width / (double)sourceWidth)));
            }
        }
        else if (noUpscale)
        {
            var scale = Math.Min(1.0, Math.Min(width / (double)sourceWidth, height / (double)sourceHeight));
            width = Math.Max(1, (int)Math.Round(sourceWidth * scale));
            height = Math.Max(1, (int)Math.Round(sourceHeight * scale));
        }

        if (width == sourceWidth && height == sourceHeight)
        {
            return Loc.Format("plan.one_to_one_fmt", width, height);
        }

        var direction = width > sourceWidth || height > sourceHeight ? Loc["plan.up"] : Loc["plan.down"];
        return Loc.Format("plan.scaled_fmt", width, height, sourceWidth, sourceHeight, direction) + " " + Loc["plan.hint"];
    }

    private void UpdateFileUi()
    {
        if (this.FindControl<TextBlock>("NextFileText") is { } next && !_isRecording)
        {
            if (_privateShowcase)
            {
                next.Text = "новый файл .webp · путь скрыт для витрины";
            }
            else
            {
                try
                {
                    next.Text = AppConfig.NewRecordingPath(OutputFolderFull);
                }
                catch
                {
                    next.Text = OutputFolderFull;
                }
            }
        }
        if (this.FindControl<TextBlock>("LastSavedText") is { } last)
        {
            last.Text = _privateShowcase
                ? (string.IsNullOrWhiteSpace(_lastSavedPath) ? Loc["main.no_saved"] : "сохранено · путь скрыт для витрины")
                : (string.IsNullOrWhiteSpace(_lastSavedPath)
                    ? Loc["main.no_saved"]
                    : Loc.Format("main.last_saved_fmt", _lastSavedPath));
        }
    }

    /// <summary>
    /// Режим витринного кадра: скрыть из отображаемых строк личные пути/MP3, не меняя
    /// фактические настройки записи. Для API/канала: {"cmd":"showcase_privacy","enabled":true}.
    /// </summary>
    public void SetShowcasePrivacy(bool enabled)
    {
        _privateShowcase = enabled;
        OnPropertyChanged(nameof(AudioPath));
        OnPropertyChanged(nameof(OutputFolder));
        OnPropertyChanged(nameof(OutputFolderFull));
        UpdateFileUi();
        UpdateRecordUi();
    }

    // ------------------------------------------------------------------ запись

    private void OnRecorderStateChanged(object? sender, RecorderSnapshot snapshot) =>
        Dispatcher.UIThread.Post(() => ApplySnapshot(snapshot));

    private void ApplySnapshot(RecorderSnapshot snapshot)
    {
        _isRecording = snapshot.IsRecording;
        _isProcessing = snapshot.IsProcessing;
        _frames = snapshot.Frames;
        _elapsed = snapshot.Elapsed;
        _targetWidth = snapshot.Width;
        _targetHeight = snapshot.Height;
        _mp4Path = snapshot.Mp4Path;
        _mp4Percent = snapshot.Mp4Percent;
        _isConvertingMp4 = snapshot.IsConvertingMp4;
        if (!string.IsNullOrWhiteSpace(snapshot.OutputPath) && !snapshot.IsRecording && !snapshot.IsProcessing)
        {
            _lastSavedPath = snapshot.OutputPath;
        }
        if (snapshot.Error is not null)
        {
            _error = snapshot.Error;
        }
        else if (snapshot.IsRecording || !string.IsNullOrWhiteSpace(snapshot.OutputPath))
        {
            _error = string.Empty;
        }
        UpdateRecordUi();
    }

    private void UpdateRecordUi()
    {
        if (this.FindControl<Button>("RecordButton") is { } button)
        {
            button.IsEnabled = !_isProcessing;
            button.Content = _isProcessing ? Loc["main.busy"] : (_isRecording ? Loc["main.stop"] : Loc["main.start"]);
        }
        if (this.FindControl<TextBlock>("StatusText") is { } status)
        {
            status.Text = _isProcessing
                ? (_isConvertingMp4 ? Loc.Format("main.mp4_converting_fmt", _mp4Percent) : Loc["main.processing_state"])
                : (_isRecording
                    ? Loc["main.recording_state"]
                    : (!string.IsNullOrWhiteSpace(_error)
                        ? Loc.Format("main.error_fmt", _error)
                        : (string.IsNullOrWhiteSpace(_lastSavedPath) ? Loc["main.ready"] : Loc["main.saved_state"])));
        }
        if (this.FindControl<TextBlock>("ProgressText") is { } progress)
        {
            if (_frames <= 0 && _targetWidth <= 0)
            {
                progress.Text = string.Empty;
            }
            else
            {
                var text = Loc.Format("main.frames_fmt", _frames) + " · " +
                           Loc.Format("main.elapsed_fmt", $"{(int)_elapsed.TotalMinutes:00}:{_elapsed.Seconds:00}");
                if (_targetWidth > 0 && _targetHeight > 0)
                {
                    text += " · " + Loc.Format("main.size_fmt", _targetWidth, _targetHeight);
                }
                progress.Text = text;
            }
        }
        if (this.FindControl<TextBlock>("Mp4StatusText") is { } mp4Status)
        {
            mp4Status.Text = _isConvertingMp4
                ? Loc.Format("main.mp4_converting_fmt", _mp4Percent)
                : (!string.IsNullOrWhiteSpace(_mp4Path)
                    ? Loc.Format("main.mp4_ready_fmt", _mp4Path)
                    : Loc["main.mp4_idle"]);
        }
        UpdateFileUi();
        if (_isRecording && this.FindControl<TextBlock>("NextFileText") is { } next && _recorder.Snapshot.OutputPath.Length > 0)
        {
            next.Text = _privateShowcase ? "идёт запись · путь скрыт для витрины" : _recorder.Snapshot.OutputPath;
        }
    }

    public void ToggleRecording()
    {
        if (_recorder.IsRecording) StopRecording();
        else StartRecording(null);
    }

    /// <summary>
    /// Начать запись с текущим пресетом; title — необязательный заголовок окна.
    /// autoConvertMp4 и audioPath — необязательные переопределения для команд ИИ;
    /// они сразу отражаются в тех же полях, что и ручные переключатели окна.
    /// </summary>
    public void StartRecording(string? title = null, bool? autoConvertMp4 = null, string? audioPath = null)
    {
        if (_recorder.IsProcessing)
        {
            _error = Loc["msg.processing_wait"];
            UpdateRecordUi();
            return;
        }

        if (_recorder.IsRecording)
        {
            StopRecording();
            return;
        }

        if (autoConvertMp4.HasValue) AutoConvertMp4 = autoConvertMp4.Value;
        if (audioPath is not null) AudioPath = audioPath;

        if (title is "self" or "@self" or "siamotion" or "SiaMotion")
        {
            var own = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (own != IntPtr.Zero && _windows.TryGetClientSize(own, out var ownWidth, out var ownHeight))
            {
                SelectedWindow = new WindowTarget(own, "SiaMotion", "SiaMotion", ownWidth, ownHeight);
            }
        }
        else if (!string.IsNullOrWhiteSpace(title))
        {
            var found = _windows.FindByTitle(title);
            if (found is not null) SelectedWindow = found;
        }

        var target = _selectedWindow;
        if (target is null || !_windows.TryGetClientSize(target.Handle, out _, out _))
        {
            target = _windows.FindByTitle(_settings.WindowTitle);
            if (target is not null) SelectedWindow = target;
        }

        if (target is null)
        {
            _error = Loc["msg.window_not_selected"];
            UpdateRecordUi();
            return;
        }

        try
        {
            Directory.CreateDirectory(OutputFolderFull);
            var preset = _selectedPreset.Spec;
            var wantMp4 = _autoConvertMp4;
            var optimize = preset.Id is not ("custom" or "full") || wantMp4;
            var optimizeOptions = optimize
                ? new WebpOptimizeOptions(preset.Width, _fps, preset.MaxSeconds, preset.TrimIdle, preset.Quality)
                : null;
            var options = new RecorderOptions(
                _fps,
                _width,
                _height,
                _autoSave,
                _settings.LoopCount,
                optimize,
                optimizeOptions,
                preset.Quality,
                preset.NoUpscale,
                wantMp4,
                string.IsNullOrWhiteSpace(_audioPath) ? null : _audioPath,
                preset.Id == "smooth30");
            var output = AppConfig.NewRecordingPath(OutputFolderFull);
            _recorder.Start(target, options, output);
            _error = string.Empty;
            _lastSavedPath = string.Empty;
            ApplySnapshot(_recorder.Snapshot);
            if (this.FindControl<TextBlock>("NextFileText") is { } next)
            {
                next.Text = _privateShowcase ? "идёт запись · путь скрыт для витрины" : output;
            }
        }
        catch (Exception exception)
        {
            _error = exception.Message;
            Log.Error("старт записи", exception);
            UpdateRecordUi();
        }
    }

    public void StopRecording()
    {
        try
        {
            _recorder.StopAndSave("вручную");
            ApplySnapshot(_recorder.Snapshot);
        }
        catch (Exception exception)
        {
            _error = exception.Message;
            Log.Error("остановка записи", exception);
            UpdateRecordUi();
        }
    }

    /// <summary>
    /// Ручная конвертация выбранного .webp в .mp4 (кнопка окна, HTTP API, pipe, CLI).
    /// audioPath = null — взять текущий AudioPath из настроек; "" — явно без звука.
    /// Возвращает путь будущего MP4 или пустую строку при ошибке (текст в ApiErrorText).
    /// </summary>
    public string StartManualConversion(string inputWebp, string? audioPath = null, string? outputMp4 = null, int fps = Mp4Converter.DefaultFps)
    {
        _mp4Path = string.Empty;
        _mp4Percent = 0;
        _isConvertingMp4 = false;
        if (_recorder.IsRecording)
        {
            _error = Loc["msg.mp4_stop_recording_first"];
            UpdateRecordUi();
            return string.Empty;
        }
        if (audioPath is not null) AudioPath = audioPath;
        try
        {
            _error = string.Empty;
            var output = _recorder.StartManualConversion(
                inputWebp,
                string.IsNullOrWhiteSpace(_audioPath) ? null : _audioPath,
                string.IsNullOrWhiteSpace(outputMp4) ? null : outputMp4,
                fps);
            ApplySnapshot(_recorder.Snapshot);
            return output;
        }
        catch (Exception exception)
        {
            _error = exception.Message;
            Log.Error("старт конвертации MP4", exception);
            UpdateRecordUi();
            return string.Empty;
        }
    }

    private async void OnPickAudioClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = Loc["main.pick_audio_title"],
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType(Loc["main.mp3_filetype"]) { Patterns = new[] { "*.mp3" } },
                },
            });
            var path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
            if (!string.IsNullOrWhiteSpace(path)) AudioPath = path;
        }
        catch (Exception exception)
        {
            _error = exception.Message;
            Log.Error("выбор MP3", exception);
            UpdateRecordUi();
        }
    }

    private void OnClearAudioClick(object? sender, RoutedEventArgs e) => AudioPath = string.Empty;

    private async void OnConvertWebpClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = Loc["main.pick_webp_title"],
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType(Loc["main.webp_filetype"]) { Patterns = new[] { "*.webp" } },
                },
            });
            var path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
            if (!string.IsNullOrWhiteSpace(path)) StartManualConversion(path);
        }
        catch (Exception exception)
        {
            _error = exception.Message;
            Log.Error("выбор WebP для MP4", exception);
            UpdateRecordUi();
        }
    }

    private void OnRecordClick(object? sender, RoutedEventArgs e) => ToggleRecording();

    private void OnHotkeyPressed(object? sender, EventArgs e) => Dispatcher.UIThread.Post(ToggleRecording);

    private void OnApplyHotkeyClick(object? sender, RoutedEventArgs e)
    {
        ApplyHotkey(quiet: false);
    }

    private void ApplyHotkey(bool quiet)
    {
        var registered = _hotkey.TryRegister(_hotkeyText);
        _hotkeyStatus = registered
            ? Loc.Format("main.hotkey_ok_fmt", _hotkey.Gesture)
            : Loc.Format("main.hotkey_fail_fmt", _hotkey.LastError);
        if (this.FindControl<TextBlock>("HotkeyStatusText") is { } status) status.Text = _hotkeyStatus;
        if (registered)
        {
            _error = string.Empty;
        }
        else if (!quiet)
        {
            _error = _hotkeyStatus;
            UpdateRecordUi();
        }
    }

    public void OpenOutputFolder()
    {
        try
        {
            Directory.CreateDirectory(OutputFolderFull);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + OutputFolderFull + "\"")
            {
                UseShellExecute = true,
            });
        }
        catch (Exception exception)
        {
            Log.Error("открыть папку WEBP", exception);
        }
    }

    private void OnOpenFolderClick(object? sender, RoutedEventArgs e) => OpenOutputFolder();

    // ------------------------------------------------------------------ шапка, окно, настройки

    private void OnHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.Source is Visual source)
        {
            for (Visual? current = source; current is not null && !ReferenceEquals(current, sender); current = current.GetVisualParent())
            {
                if (current is Button || current is ComboBox || current is TextBox) return;
            }
        }
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }
        BeginMoveDrag(e);
    }

    private void OnMinimizeClick(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeClick(object? sender, RoutedEventArgs e) => ToggleMaximize();

    private void ToggleMaximize() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        UpdateMaxIcon();
        if (RuntimeSettings.Current.OpenMaximized) WindowState = WindowState.Maximized;
        if (RuntimeSettings.Current.StartInTray && !_startedHidden)
        {
            _startedHidden = true;
            Hide();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        RuntimeSettings.Changed -= OnRuntimeSettingsChanged;
        ThemeManager.Changed -= OnThemeChanged;
        Localizer.Instance.PropertyChanged -= OnLocalizerChanged;
        _recorder.StateChanged -= OnRecorderStateChanged;
        _hotkey.Pressed -= OnHotkeyPressed;
        _pipePulseTimer.Stop();
        _pipe.Activity -= OnPipeActivity;
        _pipe.ConnectionsChanged -= OnPipeConnectionsChanged;
        _pipe.Dispose();
        _api.Dispose();
        _tray.Dispose();
        _hotkey.Dispose();
        _recorder.Dispose();
        _settingsWindow?.Close();
        base.OnClosed(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty) UpdateMaxIcon();
    }

    private void UpdateMaxIcon()
    {
        if (this.FindControl<Avalonia.Controls.Shapes.Path>("MaxIcon") is { } maxIcon)
        {
            maxIcon.Data = StreamGeometry.Parse(WindowState == WindowState.Maximized ? RestoreIconGeometry : MaxIconGeometry);
        }
    }

    private void OnUpdateClick(object? sender, RoutedEventArgs e)
    {
        var updater = System.IO.Path.Combine(AppContext.BaseDirectory, "SiaUpdater.exe");
        if (File.Exists(updater))
        {
            try
            {
                Process.Start(new ProcessStartInfo(updater) { UseShellExecute = true });
                return;
            }
            catch (Exception exception)
            {
                Log.Error("запуск SiaUpdater", exception);
            }
        }
        if (this.FindControl<TextBlock>("StatusText") is { } status) status.Text = Loc["settings.update_started"];
    }

    private void OnSettingsClick(object? sender, RoutedEventArgs e) => ShowSettings();

    /// <summary>Настройки — обычная немодальная форма: только Show(), без ShowDialog().</summary>
    public void ShowSettings()
    {
        if (_settingsWindow is { IsVisible: true })
        {
            _settingsWindow.Activate();
            return;
        }

        var window = new SettingsWindow(this);
        _settingsWindow = window;
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_settingsWindow, window)) _settingsWindow = null;
        };
        window.Show();
        window.Activate();
    }

    public bool IsSettingsOpen => _settingsWindow is { IsVisible: true };

    /// <summary>Показать главное окно (из трея, API или канала).</summary>
    public void ShowMainWindow()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    private void OnOpenSiteClick(object? sender, RoutedEventArgs e) => OpenUrl("https://siaplc.ru");

    private void OnOpenAuthorClick(object? sender, RoutedEventArgs e) => OpenUrl("https://vk.ru/siaplc");

    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { /* ссылка не критична для работы */ }
    }

    // ------------------------------------------------------------------ HTTP API: снимок состояния и действия

    public IReadOnlyList<WindowTarget> ApiWindows() => Windows.ToList();

    public object ApiState()
    {
        var snapshot = _recorder.Snapshot;
        return new
        {
            ok = true,
            app = AppConfig.ProgramId,
            version = AppConfig.Version,
            window = _selectedWindow?.Title ?? string.Empty,
            recording = _recorder.IsRecording,
            processing = _recorder.IsProcessing,
            frames = snapshot.Frames,
            elapsedSeconds = (int)snapshot.Elapsed.TotalSeconds,
            lastFile = _lastSavedPath,
            error = _error,
            fps = _fps,
            width = _targetWidth,
            height = _targetHeight,
            autoSaveSeconds = _autoSave,
            preset = _selectedPreset.Id,
            theme = ThemeManager.Current.Id,
            language = Localizer.Instance.Language,
            autoConvertMp4 = _autoConvertMp4,
            audioPath = _audioPath,
            mp4Path = _mp4Path,
            mp4Percent = _mp4Percent,
            convertingMp4 = _isConvertingMp4,
        };
    }

    public string ApiErrorText => _error;

    // ------------------------------------------------------------------ именованный канал \\.\pipe\sia.motion

    private void OnPipeActivity(string command)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnPipeActivity(command));
            return;
        }
        _pipeCommandCount++;
        _pipeLastCommand = command;
        _pipeActive = true;
        _pipePulseTimer.Stop();
        _pipePulseTimer.Start();
        UpdatePipeStatus();
    }

    private void OnPipeConnectionsChanged(int count)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnPipeConnectionsChanged(count));
            return;
        }
        _pipeConnections = count;
    }

    private void UpdatePipeStatus()
    {
        if (this.FindControl<TextBlock>("PipeStatusText") is not { } status) return;
        status.Text = _pipeActive && _pipeLastCommand.Length > 0
            ? Loc.Format("pipe.status_active_fmt", _pipe.PipeName, _pipeLastCommand)
            : Loc.Format("pipe.status_listening_fmt", _pipe.PipeName);
        if (this.FindControl<TextBlock>("PipeCountText") is { } count)
        {
            count.Text = Loc.Format("pipe.command_count_fmt", _pipeCommandCount);
        }
        if (this.FindControl<Ellipse>("PipeDot") is { } dot)
        {
            dot.Classes.Set("active", _pipeActive);
        }
    }

    private Task<JsonObject> HandlePipeAsync(JsonObject request, CancellationToken cancellationToken)
        => OnUiAsync(() => ExecutePipeCommand(request));

    private static Task<T> OnUiAsync<T>(Func<T> action)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            return Task.FromResult(action());
        }
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Dispatcher.UIThread.Post(() =>
        {
            try { tcs.TrySetResult(action()); }
            catch (Exception error) { tcs.TrySetException(error); }
        });
        return tcs.Task;
    }

    private JsonObject ExecutePipeCommand(JsonObject request)
    {
        string cmd = TryString(request, "cmd").Trim().ToLowerInvariant();
        switch (cmd)
        {
            case "ping":
                return new JsonObject
                {
                    ["ok"] = true,
                    ["pong"] = true,
                    ["program"] = AppConfig.ProgramId,
                    ["version"] = AppConfig.Version,
                    ["pid"] = Environment.ProcessId,
                    ["pipe"] = _pipe.FullName,
                };

            case "version":
                return new JsonObject
                {
                    ["ok"] = true,
                    ["program"] = AppConfig.ProgramId,
                    ["version"] = AppConfig.Version,
                    ["pid"] = Environment.ProcessId,
                    ["pipe"] = _pipe.FullName,
                };

            case "state":
            case "info":
                return BuildPipeState();

            case "show":
            case "window":
            {
                var state = BuildPipeState();
                ShowMainWindow();
                state["shown"] = true;
                return state;
            }

            case "set_theme":
            case "theme":
            {
                string theme = Arg(request, "theme", "id", "value");
                if (!ThemeManager.Has(theme))
                {
                    return ErrorState(Loc.Format("msg.unknown_theme_fmt", theme));
                }
                SelectTheme(ThemeManager.Resolve(theme).Id);
                return BuildPipeState();
            }

            case "set_language":
            case "set_lang":
            case "language":
            case "lang":
            {
                string language = Arg(request, "language", "lang", "code", "value").ToLowerInvariant();
                if (!Localizer.Instance.HasLanguage(language))
                {
                    return ErrorState(Loc.Format("msg.unknown_language_fmt", language));
                }
                SelectLanguage(language);
                return BuildPipeState();
            }

            case "settings":
            {
                ShowSettings();
                return new JsonObject { ["ok"] = true, ["settings_open"] = IsSettingsOpen };
            }

            case "settings_close":
            {
                _settingsWindow?.Close();
                return new JsonObject { ["ok"] = true, ["settings_open"] = IsSettingsOpen };
            }

            case "screenshot":
            {
                string path = Arg(request, "path", "file", "out");
                string target = Arg(request, "window", "target");
                return SaveScreenshot(path, target.Equals("settings", StringComparison.OrdinalIgnoreCase));
            }

            case "showcase_privacy":
            case "privacy":
            {
                var enabled = OptionalBool(request, "enabled", "privacy", "value") ?? true;
                SetShowcasePrivacy(enabled);
                return BuildPipeState();
            }

            case "record_start":
            case "start":
            {
                StartRecording(
                    Arg(request, "window", "windowTitle", "title"),
                    OptionalBool(request, "autoConvertMp4", "convertMp4", "autoConvert", "auto_convert_mp4"),
                    OptionalString(request, "audioPath", "audio", "mp3", "audio_path"));
                return BuildPipeState();
            }

            case "record_stop":
            case "stop":
            {
                StopRecording();
                return BuildPipeState();
            }

            case "record_toggle":
            {
                ToggleRecording();
                return BuildPipeState();
            }

            case "preset":
            case "set_preset":
            {
                string id = Arg(request, "preset", "id", "value");
                var item = Presets.FirstOrDefault(p => p.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
                if (item is null)
                {
                    return ErrorState(Loc.Format("msg.unknown_preset_fmt", id));
                }
                SelectedPreset = item;
                return BuildPipeState();
            }

            case "runtime":
            case "set_runtime":
            {
                RuntimeSettings.Update(state =>
                {
                    if (request["font_size"] is JsonValue fontValue && fontValue.TryGetValue<int>(out int font))
                    {
                        state.FontSize = Math.Clamp(font, 14, 32);
                    }
                    if (request["zoom"] is JsonValue zoomValue && zoomValue.TryGetValue<double>(out double zoom))
                    {
                        state.Zoom = Math.Clamp(Math.Round(zoom / 0.05) * 0.05, 0.8, 1.4);
                    }
                    if (request["start_in_tray"] is JsonValue trayValue && trayValue.TryGetValue<bool>(out bool startInTray))
                    {
                        state.StartInTray = startInTray;
                    }
                    if (request["open_maximized"] is JsonValue maxValue && maxValue.TryGetValue<bool>(out bool openMaximized))
                    {
                        state.OpenMaximized = openMaximized;
                    }
                });
                return BuildPipeState();
            }

            case "convert":
            case "convert_mp4":
            case "mp4":
            case "make_mp4":
            {
                int fps = Mp4Converter.DefaultFps;
                if (request["fps"] is JsonValue fpsValue && fpsValue.TryGetValue<int>(out int parsedFps))
                {
                    fps = parsedFps;
                }
                var output = StartManualConversion(
                    Arg(request, "input", "inputWebp", "input_webp", "webp", "file", "path"),
                    OptionalString(request, "audioPath", "audio", "audio_path", "mp3"),
                    OptionalString(request, "out", "output", "outputPath", "output_path"),
                    fps);
                var state = BuildPipeState();
                if (output.Length == 0)
                {
                    state["ok"] = false;
                    state["error"] = _error;
                }
                else
                {
                    state["output_path"] = output;
                }
                return state;
            }

            default:
                return ErrorState(Loc.Format("msg.unknown_command_fmt", cmd));
        }
    }

    private JsonObject ErrorState(string error) => new() { ["ok"] = false, ["error"] = error };

    private JsonObject BuildPipeState()
    {
        string theme = ThemeManager.Current.Id;
        string language = Localizer.Instance.Language;
        var themeIds = new JsonArray();
        foreach (var item in ThemeManager.Themes) themeIds.Add(item.Id);
        var languageIds = new JsonArray();
        foreach (string code in Localizer.Instance.Languages) languageIds.Add(code);
        var snapshot = _recorder.Snapshot;

        return new JsonObject
        {
            ["ok"] = true,
            ["program"] = AppConfig.ProgramId,
            ["version"] = AppConfig.Version,
            ["pid"] = Environment.ProcessId,
            ["uptime_s"] = Math.Round((DateTime.Now - _startedAt).TotalSeconds, 1),
            ["theme"] = theme,
            ["theme_name"] = ThemeManager.Current.DisplayName,
            ["themes"] = themeIds,
            ["language"] = language,
            ["language_name"] = Loc["lang." + language + "_tip"],
            ["languages"] = languageIds,
            ["font_size"] = RuntimeSettings.Current.FontSize,
            ["zoom"] = RuntimeSettings.Current.Zoom,
            ["ui_scale"] = Math.Round(RuntimeSettings.Current.UiScale, 2),
            ["start_in_tray"] = RuntimeSettings.Current.StartInTray,
            ["open_maximized"] = RuntimeSettings.Current.OpenMaximized,
            ["settings_open"] = IsSettingsOpen,
            ["recording"] = _recorder.IsRecording,
            ["privacy"] = _privateShowcase,
            ["processing"] = _recorder.IsProcessing,
            ["frames"] = snapshot.Frames,
            ["elapsed_seconds"] = (int)snapshot.Elapsed.TotalSeconds,
            ["window"] = _selectedWindow?.Title ?? string.Empty,
            ["windows"] = Windows.Count,
            ["preset"] = _selectedPreset.Id,
            ["auto_convert_mp4"] = _autoConvertMp4,
            ["audio_path"] = _audioPath,
            ["mp4_path"] = _mp4Path,
            ["mp4_percent"] = _mp4Percent,
            ["converting_mp4"] = _isConvertingMp4,
            ["fps"] = _fps,
            ["width"] = _targetWidth,
            ["height"] = _targetHeight,
            ["auto_save_seconds"] = _autoSave,
            ["last_file"] = _lastSavedPath,
            ["error"] = _error,
            ["status"] = this.FindControl<TextBlock>("StatusText")?.Text ?? "",
            ["pipe"] = new JsonObject
            {
                ["name"] = _pipe.FullName,
                ["listening"] = _pipe.IsListening,
                ["active"] = _pipeActive,
                ["requests"] = _pipeCommandCount,
                ["connections"] = _pipeConnections,
                ["last_command"] = _pipeLastCommand,
            },
        };
    }

    private JsonObject SaveScreenshot(string? requestedPath, bool settingsWindow = false)
    {
        try
        {
            var path = string.IsNullOrWhiteSpace(requestedPath)
                ? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "SiaMotion-" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss") + ".png")
                : requestedPath;
            var directory = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
            Visual target = settingsWindow && _settingsWindow is not null ? _settingsWindow : this;
            int pixelWidth = Math.Max(1, (int)Math.Round(target.Bounds.Width));
            int pixelHeight = Math.Max(1, (int)Math.Round(target.Bounds.Height));
            using var bitmap = new RenderTargetBitmap(new PixelSize(pixelWidth, pixelHeight), new Vector(96, 96));
            bitmap.Render(target);
            bitmap.Save(path);
            return new JsonObject
            {
                ["ok"] = true,
                ["path"] = path,
                ["width"] = pixelWidth,
                ["height"] = pixelHeight,
            };
        }
        catch (Exception exception)
        {
            Log.Error("снимок окна", exception);
            return ErrorState(exception.Message);
        }
    }

    private static string Arg(JsonObject request, params string[] keys)
    {
        foreach (string key in keys)
        {
            if (request[key] is JsonValue value && value.TryGetValue<string>(out string? text) && !string.IsNullOrWhiteSpace(text))
            {
                return text.Trim();
            }
        }
        return "";
    }

    private static string TryString(JsonObject request, string key)
    {
        if (request[key] is JsonValue value && value.TryGetValue<string>(out string? text))
        {
            return text;
        }
        if (request[key] is JsonNode node)
        {
            return node.ToString();
        }
        return "";
    }

    private static string? OptionalString(JsonObject request, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (request[key] is JsonValue value && value.TryGetValue<string>(out string? text))
            {
                return (text ?? string.Empty).Trim();
            }
        }
        return null;
    }

    private static bool? OptionalBool(JsonObject request, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (request[key] is JsonValue value)
            {
                if (value.TryGetValue<bool>(out bool flag)) return flag;
                if (value.TryGetValue<string>(out string? text) &&
                    bool.TryParse(text, out bool parsed)) return parsed;
                if (value.TryGetValue<int>(out int number)) return number != 0;
            }
        }
        return null;
    }
}
