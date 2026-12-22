/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.ComponentModel;
using SiaMotion.Models;
using SiaMotion.Services;

namespace SiaMotion;

/// <summary>Стабильный элемент списка пресетов: технические параметры из WebpPreset, подписи из lang/*.json.</summary>
public sealed class PresetItem : INotifyPropertyChanged
{
    public PresetItem(WebpPreset spec)
    {
        Spec = spec;
    }

    public WebpPreset Spec { get; }

    public string Id => Spec.Id;

    public string Name => Localizer.Instance["preset." + Spec.LocKey + ".name"];

    public string Purpose => Localizer.Instance["preset." + Spec.LocKey + ".purpose"];

    public event PropertyChangedEventHandler? PropertyChanged;

    public void Refresh()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Purpose)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    public override string ToString() => Name;
}
