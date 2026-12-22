/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.IO;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using SiaMotion.Services;

namespace SiaMotion;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Порядок как в эталоне SiaBlank: настройки оболочки → словарь языка → тема → главное окно.
            RuntimeSettings.Load();
            Localizer.Instance.Initialize(Path.Combine(AppContext.BaseDirectory, "lang"));
            Localizer.Instance.SetLanguage(RuntimeSettings.Current.Language, persist: false);
            ThemeManager.Initialize(Path.Combine(AppContext.BaseDirectory, "themes"));
            ThemeManager.Apply(RuntimeSettings.Current.Theme, persist: false);

            var main = new MainWindow();
            desktop.MainWindow = main;

            if (Array.Exists(Environment.GetCommandLineArgs(), argument =>
                    argument.Equals("--settings", StringComparison.OrdinalIgnoreCase)))
            {
                main.Opened += (_, _) => Dispatcher.UIThread.Post(main.ShowSettings, DispatcherPriority.Background);
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
