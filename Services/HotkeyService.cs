/* MIT License · Copyright (c) 2026 Elena Me · SiaMotion (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Runtime.InteropServices;

namespace SiaMotion.Services;

/// <summary>
/// Глобальная горячая клавиша через message-only окно. Работает, пока настройки
/// закрыты: WM_HOTKEY приходит в отдельный поток, а не в форму.
/// </summary>
internal sealed class HotkeyService : IDisposable
{
    private const int HotkeyId = 0x5347;

    private readonly object _gate = new();
    private readonly ManualResetEventSlim _ready = new(false);
    private Thread? _thread;
    private IntPtr _window;
    private NativeMethods.WndProc? _wndProc;
    private string _className = string.Empty;
    private uint _modifiers;
    private uint _virtualKey;
    private volatile bool _registered;
    private volatile string _error = string.Empty;

    public event EventHandler? Pressed;

    public bool IsRegistered => _registered;

    public string LastError => _error;

    public string Gesture { get; private set; } = string.Empty;

    public bool TryRegister(string gesture)
    {
        Stop();

        if (!TryParse(gesture, out var modifiers, out var virtualKey, out var parseError))
        {
            _error = parseError;
            _registered = false;
            Log.Write("горячая клавиша: " + parseError);
            return false;
        }

        _modifiers = modifiers;
        _virtualKey = virtualKey;
        Gesture = gesture.Trim();
        _error = string.Empty;
        _registered = false;
        _ready.Reset();

        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "SiaMotion.Hotkey",
        };
        if (OperatingSystem.IsWindows())
        {
            _thread.SetApartmentState(ApartmentState.STA);
        }

        _thread.Start();

        if (!_ready.Wait(2000))
        {
            _error = "поток горячей клавиши не ответил";
            _registered = false;
            Log.Write("горячая клавиша: " + _error);
            return false;
        }

        if (!_registered)
        {
            Log.Write("горячая клавиша не зарегистрирована: " + _error);
            return false;
        }

        Log.Write("горячая клавиша: " + Gesture);
        return true;
    }

    public void Stop()
    {
        Thread? thread;
        IntPtr window;
        lock (_gate)
        {
            thread = _thread;
            window = _window;
            _thread = null;
            _window = IntPtr.Zero;
            _registered = false;
        }

        if (window != IntPtr.Zero)
        {
            NativeMethods.PostMessage(window, NativeMethods.WmClose, IntPtr.Zero, IntPtr.Zero);
        }

        if (thread is not null && thread.IsAlive)
        {
            thread.Join(1500);
        }
    }

    public void Dispose()
    {
        Stop();
        _ready.Dispose();
    }

    private void Run()
    {
        try
        {
            _wndProc = WndProc;
            _className = "SiaMotionHotkey_" + Guid.NewGuid().ToString("N");
            var windowClass = new NativeMethods.WndClassEx
            {
                CbSize = (uint)Marshal.SizeOf<NativeMethods.WndClassEx>(),
                LpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                HInstance = NativeMethods.GetModuleHandle(null),
                LpszClassName = _className,
            };

            NativeMethods.RegisterClassEx(ref windowClass);
            var window = NativeMethods.CreateWindowEx(0, _className, string.Empty, 0, 0, 0, 0, 0,
                NativeMethods.HwndMessage, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (window == IntPtr.Zero)
            {
                _error = "не создано окно горячей клавиши, код " + Marshal.GetLastWin32Error();
                _ready.Set();
                return;
            }

            lock (_gate)
            {
                _window = window;
            }

            if (!NativeMethods.RegisterHotKey(window, HotkeyId, _modifiers | NativeMethods.ModNoRepeat, _virtualKey))
            {
                _error = "клавиша занята другой программой, код " + Marshal.GetLastWin32Error();
                NativeMethods.DestroyWindow(window);
                lock (_gate)
                {
                    _window = IntPtr.Zero;
                }

                _ready.Set();
                return;
            }

            _registered = true;
            _ready.Set();

            while (NativeMethods.GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
            {
                NativeMethods.TranslateMessage(ref message);
                NativeMethods.DispatchMessage(ref message);
            }

            NativeMethods.UnregisterHotKey(window, HotkeyId);
            NativeMethods.DestroyWindow(window);
        }
        catch (Exception exception)
        {
            _error = exception.Message;
            Log.Error("поток горячей клавиши", exception);
            _ready.Set();
        }
        finally
        {
            lock (_gate)
            {
                _window = IntPtr.Zero;
            }

            _registered = false;
        }
    }

    private IntPtr WndProc(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (message == NativeMethods.WmHotkey)
        {
            Log.Write("WM_HOTKEY");
            Pressed?.Invoke(this, EventArgs.Empty);
            return IntPtr.Zero;
        }

        if (message == NativeMethods.WmClose)
        {
            NativeMethods.PostQuitMessage(0);
            return IntPtr.Zero;
        }

        return NativeMethods.DefWindowProc(hWnd, message, wParam, lParam);
    }

    public static bool TryParse(string gesture, out uint modifiers, out uint virtualKey, out string error)
    {
        modifiers = 0;
        virtualKey = 0;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(gesture))
        {
            error = "пустая горячая клавиша";
            return false;
        }

        var parts = gesture.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            error = "пустая горячая клавиша";
            return false;
        }

        for (var index = 0; index < parts.Length - 1; index++)
        {
            switch (parts[index].ToUpperInvariant())
            {
                case "CTRL":
                case "CONTROL":
                    modifiers |= NativeMethods.ModControl;
                    break;
                case "ALT":
                    modifiers |= NativeMethods.ModAlt;
                    break;
                case "SHIFT":
                    modifiers |= NativeMethods.ModShift;
                    break;
                case "WIN":
                case "WINDOWS":
                    modifiers |= NativeMethods.ModWin;
                    break;
                default:
                    error = "неизвестный модификатор: " + parts[index];
                    return false;
            }
        }

        var key = parts[^1].ToUpperInvariant();
        if (key.Length == 1 && key[0] is >= 'A' and <= 'Z' or >= '0' and <= '9')
        {
            virtualKey = key[0];
            return true;
        }

        if (key.StartsWith('F') && int.TryParse(key[1..], out var function) && function is >= 1 and <= 12)
        {
            virtualKey = (uint)(0x70 + function - 1);
            return true;
        }

        virtualKey = key switch
        {
            "SPACE" => 0x20,
            "TAB" => 0x09,
            "ESC" or "ESCAPE" => 0x1B,
            "ENTER" or "RETURN" => 0x0D,
            "PRINTSCREEN" or "PRTSC" => 0x2C,
            "INSERT" => 0x2D,
            "DELETE" or "DEL" => 0x2E,
            "HOME" => 0x24,
            "END" => 0x23,
            "PAGEUP" or "PGUP" => 0x21,
            "PAGEDOWN" or "PGDN" => 0x22,
            "UP" => 0x26,
            "DOWN" => 0x28,
            "LEFT" => 0x25,
            "RIGHT" => 0x27,
            _ => 0,
        };

        if (virtualKey == 0)
        {
            error = "неизвестная клавиша: " + parts[^1];
            return false;
        }

        return true;
    }
}
