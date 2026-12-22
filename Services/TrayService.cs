/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using SiaMotion.Models;

namespace SiaMotion.Services;

/// <summary>Трей по Стандарту №2: локализованное меню, красная иконка записи и быстрые действия.</summary>
internal sealed class TrayService : IDisposable
{
    private const int MaxWindowItems = 16;

    private readonly MainWindow _window;
    private readonly RecordingService _recorder;
    private TrayIcons? _trayIcons;
    private TrayIcon? _tray;
    private bool _recording;
    private bool _processing;
    private bool _rebuilding;
    private bool _disposed;

    public TrayService(MainWindow window)
    {
        _window = window;
        _recorder = window.Recorder;
    }

    private static Localizer Loc => Localizer.Instance;

    public void Start()
    {
        CreateTray();
        _recorder.StateChanged += OnRecorderStateChanged;
        _window.PropertyChanged += OnWindowPropertyChanged;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _recorder.StateChanged -= OnRecorderStateChanged;
        _window.PropertyChanged -= OnWindowPropertyChanged;

        if (_tray is not null)
        {
            try
            {
                _tray.IsVisible = false;
                _trayIcons?.Remove(_tray);
                _tray.Dispose();
            }
            catch
            {
                // Трей мог уже исчезнуть.
            }

            _tray = null;
        }
    }

    private void CreateTray()
    {
        try
        {
            _tray = new TrayIcon
            {
                ToolTipText = Loc["tray.ready"],
                Menu = BuildMenu(),
                IsVisible = true,
            };

            ApplyIcon(false);
            _tray.Clicked += (_, _) => Dispatcher.UIThread.Post(_window.ShowMainWindow);

            if (Application.Current is { } app)
            {
                _trayIcons = new TrayIcons();
                TrayIcon.SetIcons(app, _trayIcons);
                _trayIcons.Add(_tray);
            }

            Log.Write("трей создан");
        }
        catch (Exception exception)
        {
            Log.Error("трей не создан", exception);
        }
    }

    private NativeMenu BuildMenu()
    {
        var menu = new NativeMenu();

        var open = new NativeMenuItem(Loc["tray.open"]);
        open.Click += (_, _) => Dispatcher.UIThread.Post(_window.ShowMainWindow);
        menu.Add(open);

        var settings = new NativeMenuItem(Loc["tray.settings"]);
        settings.Click += (_, _) => Dispatcher.UIThread.Post(_window.ShowSettings);
        menu.Add(settings);

        menu.Add(new NativeMenuItemSeparator());

        var record = new NativeMenuItem(_processing
            ? Loc["main.processing"]
            : (_recording ? Loc["tray.stop"] : Loc["tray.start"]));
        record.IsEnabled = !_processing;
        record.Click += (_, _) => Dispatcher.UIThread.Post(_window.ToggleRecording);
        menu.Add(record);

        menu.Add(new NativeMenuItemSeparator());

        var header = new NativeMenuItem(_recording ? Loc["tray.window_header_recording"] : Loc["tray.window_header"]);
        header.IsEnabled = false;
        menu.Add(header);

        var selected = _window.SelectedWindow;
        var windows = _window.Windows;
        if (windows.Count == 0)
        {
            var empty = new NativeMenuItem(Loc["tray.windows_empty"]);
            empty.IsEnabled = false;
            menu.Add(empty);
        }
        else
        {
            foreach (var window in windows.Take(MaxWindowItems))
            {
                var item = new NativeMenuItem((selected is not null && selected.Handle == window.Handle ? "● " : "   ") + Shorten(window.Title));
                item.Click += (_, _) => Dispatcher.UIThread.Post(() =>
                {
                    _window.SelectedWindow = window;
                    RebuildMenu();
                });
                menu.Add(item);
            }

            if (windows.Count > MaxWindowItems)
            {
                var more = new NativeMenuItem(Loc.Format("tray.more_fmt", windows.Count - MaxWindowItems));
                more.IsEnabled = false;
                menu.Add(more);
            }
        }

        var refresh = new NativeMenuItem(Loc["tray.refresh"]);
        refresh.Click += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            _window.RefreshWindows();
            RebuildMenu();
        });
        menu.Add(refresh);

        menu.Add(new NativeMenuItemSeparator());

        var folder = new NativeMenuItem(Loc["tray.open_folder"]);
        folder.Click += (_, _) => Dispatcher.UIThread.Post(_window.OpenOutputFolder);
        menu.Add(folder);

        var exit = new NativeMenuItem(Loc["tray.exit"]);
        exit.Click += (_, _) => Dispatcher.UIThread.Post(_window.Close);
        menu.Add(exit);

        return menu;
    }

    public void RebuildMenu()
    {
        if (_rebuilding || _tray is null || _disposed) return;
        _rebuilding = true;
        try
        {
            _tray.Menu = BuildMenu();
        }
        finally
        {
            _rebuilding = false;
        }
    }

    private void OnRecorderStateChanged(object? sender, RecorderSnapshot snapshot) =>
        Dispatcher.UIThread.Post(() =>
        {
            var wasRecording = _recording;
            var wasProcessing = _processing;
            _recording = snapshot.IsRecording;
            _processing = snapshot.IsProcessing;
            if (_tray is not null)
            {
                _tray.ToolTipText = _processing
                    ? Loc["tray.processing"]
                    : (_recording
                        ? Loc.Format("tray.recording_fmt", snapshot.Frames)
                        : Loc["tray.ready"]);
            }

            if (wasRecording != _recording)
            {
                ApplyIcon(_recording);
            }

            if (wasRecording != _recording || wasProcessing != _processing)
            {
                RebuildMenu();
            }
        });

    private void OnWindowPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(MainWindow.SelectedWindow))
        {
            RebuildMenu();
        }
    }

    private void ApplyIcon(bool recording)
    {
        if (_tray is null) return;

        var file = Path.Combine(AppConfig.BaseDirectory, "Assets", recording ? "tray-recording.ico" : "tray.ico");
        if (!File.Exists(file)) return;

        try
        {
            // Windows кэширует значок по GUID и NIM_MODIFY может соврать успехом.
            // Снимаем и ставим заново, чтобы красная иконка действительно сменилась.
            _tray.IsVisible = false;
            _tray.Icon = new WindowIcon(file);
            _tray.IsVisible = true;
        }
        catch (Exception exception)
        {
            Log.Error("иконка трея", exception);
        }
    }

    private static string Shorten(string title) =>
        title.Length <= 64 ? title : title[..61] + "…";
}
