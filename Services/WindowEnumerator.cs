/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Text;
using SiaMotion.Models;

namespace SiaMotion.Services;

/// <summary>Список видимых окон верхнего уровня для трея и формы настроек.</summary>
internal sealed class WindowEnumerator
{
    private static readonly HashSet<string> IgnoredClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow",
    };

    public IReadOnlyList<WindowTarget> List()
    {
        var result = new List<WindowTarget>();
        var ownProcess = Environment.ProcessId;

        NativeMethods.EnumWindows((handle, _) =>
        {
            if (!NativeMethods.IsWindowVisible(handle))
            {
                return true;
            }

            var length = NativeMethods.GetWindowTextLength(handle);
            if (length <= 0)
            {
                return true;
            }

            var title = new StringBuilder(length + 1);
            NativeMethods.GetWindowText(handle, title, title.Capacity);
            var text = title.ToString().Trim();
            if (text.Length == 0 || IsServiceTitle(text))
            {
                return true;
            }

            var className = new StringBuilder(256);
            NativeMethods.GetClassName(handle, className, className.Capacity);
            var cls = className.ToString();
            if (IgnoredClasses.Contains(cls))
            {
                return true;
            }

            NativeMethods.GetWindowThreadProcessId(handle, out var processId);
            if (processId == ownProcess)
            {
                return true;
            }

            NativeMethods.GetClientRect(handle, out var rect);
            result.Add(new WindowTarget(handle, text, cls, Math.Max(0, rect.Width), Math.Max(0, rect.Height)));
            return true;
        }, IntPtr.Zero);

        return result
            .OrderBy(window => window.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public WindowTarget? FindByTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        var wanted = title.Trim();
        var windows = List();
        return windows.FirstOrDefault(window => string.Equals(window.Title, wanted, StringComparison.CurrentCultureIgnoreCase))
               ?? windows.FirstOrDefault(window => window.Title.Contains(wanted, StringComparison.CurrentCultureIgnoreCase));
    }

    public bool TryGetClientSize(IntPtr handle, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (!NativeMethods.IsWindow(handle) || !NativeMethods.GetClientRect(handle, out var rect))
        {
            return false;
        }

        width = Math.Max(0, rect.Width);
        height = Math.Max(0, rect.Height);
        return width > 0 && height > 0;
    }

    /// <summary>Свёрнутое окно перед записью разворачиваем: иначе клиентская область пустая.</summary>
    public bool EnsureVisible(IntPtr handle)
    {
        if (!NativeMethods.IsWindow(handle))
        {
            return false;
        }

        if (NativeMethods.IsIconic(handle))
        {
            NativeMethods.ShowWindow(handle, NativeMethods.SwRestore);
            Thread.Sleep(250);
        }

        return NativeMethods.IsWindow(handle);
    }

    private static bool IsServiceTitle(string title) =>
        title.StartsWith("Default IME", StringComparison.OrdinalIgnoreCase) ||
        title.StartsWith("MSCTFIME UI", StringComparison.OrdinalIgnoreCase) ||
        title.StartsWith("GDI+ Window", StringComparison.OrdinalIgnoreCase);
}
