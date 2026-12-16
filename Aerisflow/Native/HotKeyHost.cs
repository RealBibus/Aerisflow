using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;

namespace Aerisflow.Native;

/// <summary>
/// Registers a global hotkey on a hidden WPF window. WPF keeps pumping the window
/// messages even though the window is never shown, so WM_HOTKEY arrives reliably
/// with no extra WinForms message loop.
/// </summary>
public sealed class HotKeyHost : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint MOD_WIN = 0x0008;
    private const int HotKeyId = 0x4145;

    private readonly Window _host;
    private IntPtr _hwnd;
    private bool _registered;
    private bool _disposed;

    public event Action? HotkeyPressed;

    public string Current { get; private set; } = "";

    public HotKeyHost()
    {
        _host = new Window
        {
            WindowStyle = WindowStyle.None,
            ShowInTaskbar = false,
            ShowActivated = false,
            Width = 1,
            Height = 1,
            Left = -100,
            Top = -100,
            Opacity = 0,
            Focusable = false,
            IsTabStop = false,
            Background = null,
        };
        _host.SourceInitialized += OnSourceInitialized;
        new WindowInteropHelper(_host).EnsureHandle();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(_host).Handle;
        var source = HwndSource.FromHwnd(_hwnd);
        source?.AddHook(WndProc);
        if (!string.IsNullOrEmpty(Current)) Register(Current);
    }

    public bool TrySet(string combo)
    {
        if (_disposed) return false;
        if (_hwnd == IntPtr.Zero)
        {
            Current = combo;
            return true;
        }
        return Register(combo);
    }

    private bool Register(string combo)
    {
        string previous = Current;
        bool hadPrevious = _registered;
        Unregister();

        if (TryParse(combo, out uint mods, out Keys key)
        && RegisterHotKey(_hwnd, HotKeyId, mods, (uint)key))
        {
            Current = combo;
            _registered = true;
            return true;
        }

        // A conflicting combination must not silently disable the old one.
        if (hadPrevious && TryParse(previous, out uint oldMods, out Keys oldKey)
        && RegisterHotKey(_hwnd, HotKeyId, oldMods, (uint)oldKey))
        {
            _registered = true;
        }
        return false;
    }

    private void Unregister()
    {
        if (_registered && _hwnd != IntPtr.Zero)
        {
            UnregisterHotKey(_hwnd, HotKeyId);
            _registered = false;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && wParam.ToInt32() == HotKeyId)
        {
            HotkeyPressed?.Invoke();
            handled = true;
        }
        return IntPtr.Zero;
    }

    public static bool TryParse(string? combo, out uint mods, out Keys key)
    {
        mods = 0;
        key = Keys.None;
        if (string.IsNullOrWhiteSpace(combo)) return false;

        foreach (string raw in combo.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                mods |= MOD_CONTROL;
                break;
                case "alt":
                mods |= MOD_ALT;
                break;
                case "shift":
                mods |= MOD_SHIFT;
                break;
                case "win":
                case "windows":
                mods |= MOD_WIN;
                break;
                default:
                    if (!Enum.TryParse(raw, true, out key) || key == Keys.None) return false;
                    break;
            }
        }
        return key != Keys.None && mods != 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Unregister();
        if (_hwnd != IntPtr.Zero)
        {
            var source = HwndSource.FromHwnd(_hwnd);
            source?.RemoveHook(WndProc);
            _hwnd = IntPtr.Zero;
        }
        try { _host.Close(); } catch { }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
