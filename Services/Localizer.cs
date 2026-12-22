/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace SiaMotion.Services;

/// <summary>Словарь пользовательских строк lang/{ru,en,zh}.json с живым переключением.</summary>
public sealed class Localizer : INotifyPropertyChanged
{
    public static Localizer Instance { get; } = new();
    private readonly Dictionary<string, Dictionary<string, string>> _languages = new(StringComparer.OrdinalIgnoreCase);
    private string _language = "ru";

    public string Language => _language;
    public event PropertyChangedEventHandler? PropertyChanged;

    private Localizer() { }

    public void Initialize(string directory)
    {
        _languages.Clear();
        foreach (string code in new[] { "ru", "en", "zh" })
        {
            string path = Path.Combine(directory, code + ".json");
            if (!File.Exists(path))
            {
                continue;
            }
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                var strings = new Dictionary<string, string>(StringComparer.Ordinal);
                if (doc.RootElement.TryGetProperty("strings", out var block))
                {
                    foreach (var prop in block.EnumerateObject())
                    {
                        strings[prop.Name] = prop.Value.GetString() ?? prop.Name;
                    }
                }
                _languages[code] = strings;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine($"Словарь {code}.json не загружен: {error.Message}");
            }
        }
    }

    public string this[string key]
    {
        get
        {
            if (_languages.TryGetValue(_language, out var table) && table.TryGetValue(key, out string? value))
            {
                return value;
            }
            if (_languages.TryGetValue("ru", out var ru) && ru.TryGetValue(key, out string? fallback))
            {
                return fallback;
            }
            return key;
        }
    }

    public string Format(string key, params object[] args)
    {
        string format = this[key];
        try
        {
            return string.Format(CultureInfo.InvariantCulture, format, args);
        }
        catch (FormatException)
        {
            return format;
        }
    }

    public IReadOnlyList<string> Languages
    {
        get
        {
            var list = new List<string>(3);
            foreach (string code in new[] { "ru", "en", "zh" })
            {
                if (_languages.ContainsKey(code)) list.Add(code);
            }
            foreach (string code in _languages.Keys)
            {
                if (!list.Contains(code)) list.Add(code);
            }
            return list;
        }
    }

    public bool HasLanguage(string code) => _languages.ContainsKey(code);

    public void SetLanguage(string code, bool persist = true)
    {
        string normalized = (code ?? "").Trim().ToLowerInvariant();
        if (!_languages.ContainsKey(normalized))
        {
            return;
        }
        _language = normalized;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Language"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        if (persist)
        {
            RuntimeSettings.Update(state => state.Language = normalized);
        }
    }
}
