using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;

namespace Aerisflow.Native;

/// <summary>
/// Detects system menus and flyouts (Start, Win+X, taskbar context menu, tray
/// overflow, quick settings, notification center) so lightning can avoid shaking
/// a covered window. These surfaces are deliberately excluded from drift landing:
/// their reported rectangles contain transparent margins and a bank there would
/// look suspended over the interface. Win+X and taskbar context menus are still
/// detected here only to suppress lightning and drift landing; snow itself is
/// drawn over them like over every other window.
/// </summary>
public sealed class SystemPopupWatcher
{
    // Unambiguous menu/flyout classes. These exist only while a menu is open.
    private static readonly HashSet<string> MenuClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "#32768",
        "Xaml_WindowedPopupClass",
        "Microsoft.UI.Content.PopupWindowSiteBridge",
        "PopupHost",
        "NotifyIconOverflowWindow",
    };

    // Shell windows that are often present all the time. They count as a popup
    // only while topmost, otherwise the overlay would sit behind every window
    // for the whole session (snow visible only along window edges).
    private static readonly HashSet<string> ShellPopupClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "ApplicationManager_ImmersiveShellWindow",
        "Shell_InputSwitchTopLevelWindow",
        "MultitaskingViewFrame",
        "TaskListThumbnailWnd",
        "Windows.Internal.Shell.TabProxyWindow",
        "Windows.UI.Composition.DesktopWindowContentBridge",
    };

    // Shell hosts for Start / Search / quick settings / notification center.
    private static readonly HashSet<string> PopupProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "startmenuexperiencehost", "searchhost", "searchexperiencehost", "searchapp",
        "searchui", "shellexperiencehost", "sihost", "shelltabproxy",
    };

    private static readonly HashSet<string> NotPopups = new(StringComparer.OrdinalIgnoreCase)
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW", "CabinetWClass",
    };

    private readonly Dictionary<uint, string> _processNames = new();
    private readonly NativeMethods.EnumWindowsCallback _callback;
    private IntPtr _own;
    private IntPtr _popup;
    private bool _found;
    private long _hiddenUntil;

    /// <summary>True while a system popup is open (including a brief grace period).</summary>
    public bool IsOpen => Environment.TickCount64 < _hiddenUntil;

    /// <summary>Lowest matching popup currently open, kept for diagnostics and lightning suppression.</summary>
    public IntPtr ActivePopup => IsOpen ? _popup : IntPtr.Zero;

    public SystemPopupWatcher()
    {
        _callback = Scan;
    }

    public void Check(IntPtr ownHwnd)
    {
        _own = ownHwnd;
        _found = false;
        try { NativeMethods.EnumWindows(_callback, IntPtr.Zero); } catch { }
        if (_found) _hiddenUntil = Environment.TickCount64 + 400;
    }

    private bool Scan(IntPtr hwnd, IntPtr lParam)
    {
        if (hwnd == IntPtr.Zero || hwnd == _own) return true;
        if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsIconic(hwnd)) return true;
        if (!NativeMethods.GetWindowRect(hwnd, out var rect)) return true;
        if (rect.Right - rect.Left < 24 || rect.Bottom - rect.Top < 20) return true;
        if (NativeMethods.DwmGetWindowAttributeInt(
            hwnd, NativeMethods.DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;

        NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0) return true;

        // Our own tray flyout must cover snow too, but without hiding the layer.
        // A hidden message-only host has IsWindowVisible == false and is skipped.
        if (pid == NativeMethods.GetCurrentProcessId())
        {
            _found = true;
            _popup = hwnd;
            return true;
        }

        string className = ClassName(hwnd);
        if (NotPopups.Contains(className)) return true;

        string processName = ProcessName(pid);
        bool popup = MenuClasses.Contains(className)
                  || ShellPopupClasses.Contains(className)
                  || PopupProcesses.Contains(processName);
        if (!popup) return true;

        // EnumWindows walks top-to-bottom: keep the last match for diagnostics.
        // Menus are not special-cased for rendering; they only suppress lightning.
        _found = true;
        _popup = hwnd;
        return true;
    }

    private string ProcessName(uint pid)
    {
        if (_processNames.TryGetValue(pid, out string? cached)) return cached;
        string name;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            name = process.ProcessName;
        }
        catch
        {
            name = string.Empty;
        }
        if (_processNames.Count > 256) _processNames.Clear();
        _processNames[pid] = name;
        return name;
    }

    private static string ClassName(IntPtr hwnd)
    {
        var buffer = new StringBuilder(128);
        int length = NativeMethods.GetClassNameW(hwnd, buffer, buffer.Capacity);
        return length > 0 ? buffer.ToString(0, length) : string.Empty;
    }
}
