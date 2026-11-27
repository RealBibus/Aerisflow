using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using Aerisflow.Native;

namespace Aerisflow;

public sealed class WindowTracker
{
    private sealed class TrackedWindow
    {
        public IntPtr Hwnd;
        public string ClassName = string.Empty;
        public bool Topmost;
    }

    private static readonly HashSet<string> IgnoredClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "tooltips_class32",
        "SysShadow",
        "EdgeUiInputTopWndClass",
        "EdgeUiInputWndClass",
        "ApplicationManager_ImmersiveShellWindow",
        "Internet Explorer_Hidden",
        "XamlExplorerHostIslandWindow",
        "MultitaskingViewFrame",
        "TaskListThumbnailWnd",
        "ForegroundStaging",
        "TopLevelWindowForOverflowXamlIsland",
        "NotifyIconOverflowWindow",
        "Xaml_WindowedPopupClass",
        "Windows.UI.Core.CoreWindow",
        "PopupHost",
        "Shell_InputSwitchTopLevelWindow",
        "Windows.Internal.Shell.TabProxyWindow",
        "Windows.UI.Composition.DesktopWindowContentBridge",
        "CicMarshalWndClass",
        "MSCTFIME UI",
        "Default IME",
        "IME",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
    };

    // Taskbar, Start and shell flyouts are drawn over by the UIAccess overlay,
    // but they must never be landing surfaces: their DWM rectangles include
    // transparent margins, so a bank on the rectangle appears to float over the
    // UI. They are detected by SystemPopupWatcher instead.
    private static readonly HashSet<string> SystemSurfaceClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Xaml_WindowedPopupClass",
        "PopupHost",
        "NotifyIconOverflowWindow",
        "XamlExplorerHostIslandWindow",
        "ApplicationManager_ImmersiveShellWindow",
        "TopLevelWindowForOverflowXamlIsland",
        "Windows.UI.Core.CoreWindow",
        "Windows.UI.Composition.DesktopWindowContentBridge",
        "Windows.Internal.Shell.TabProxyWindow",
    };

    // On Windows 11 the Win-key panel belongs to SearchHost rather than
    // StartMenuExperienceHost. Exclude these hosts by process as well: their
    // class names change between builds, and none of them is a real ledge.
    private static readonly HashSet<string> PopupProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "startmenuexperiencehost", "searchhost", "searchexperiencehost", "searchapp",
        "searchui", "shellexperiencehost", "sihost", "shelltabproxy",
    };

    private static readonly Dictionary<uint, string> _processNames = new Dictionary<uint, string>();

    private readonly IntPtr _overlayHwnd;
    private readonly int _monitorLeft;
    private readonly int _monitorTop;
    private readonly double _dipPerPixel;
    private readonly List<TrackedWindow> _tracked = new List<TrackedWindow>();
    private readonly List<WindowRect> _windows = new List<WindowRect>();

    public IReadOnlyList<WindowRect> Windows => _windows;

    public WindowTracker(IntPtr overlayHwnd, int monitorLeft, int monitorTop, double dipPerPixel)
    {
        _overlayHwnd = overlayHwnd;
        _monitorLeft = monitorLeft;
        _monitorTop = monitorTop;
        _dipPerPixel = dipPerPixel;
        Refresh();
    }

    public void Start()
    {
        Refresh();
    }

    public void Stop()
    {
        // Hosts call this when their render loop ends; no owned timer remains.
    }

    /// <summary>
    /// Re-reads geometry every frame. DWM frame insets are deliberately recomputed
    /// here instead of being cached: a window can be moved, restored or restyled
    /// between updates, and stale insets used to leave only thin edge strips where
    /// snow was allowed to land.
    /// </summary>
    public void Poll()
    {
        _windows.Clear();
        foreach (var tracked in _tracked)
        {
            if (!NativeMethods.IsWindowVisible(tracked.Hwnd)) continue;
            if (NativeMethods.IsIconic(tracked.Hwnd)) continue;
            if (!NativeMethods.GetWindowRect(tracked.Hwnd, out var r)) continue;

            if (NativeMethods.DwmGetWindowAttribute(
                    tracked.Hwnd,
                    NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS,
                    out var frame,
                    System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.RECT>()) == 0
                && frame.Right > frame.Left && frame.Bottom > frame.Top)
            {
                r.Left = frame.Left;
                r.Top = frame.Top;
                r.Right = frame.Right;
                r.Bottom = frame.Bottom;
            }
            AddWindow(tracked, r);
        }
    }

    public void Refresh()
    {
        var found = new List<TrackedWindow>();
        NativeMethods.EnumWindows((hwnd, lParam) =>
        {
            var tracked = Describe(hwnd);
            if (tracked != null) found.Add(tracked);
            return true;
        }, IntPtr.Zero);

        _tracked.Clear();
        _tracked.AddRange(found);
        Poll();
    }

    private void AddWindow(TrackedWindow tracked, NativeMethods.RECT r)
    {
        if (r.Right - r.Left < 2 || r.Bottom - r.Top < 2) return;
        if (r.Bottom <= -30000 || r.Right <= -30000) return;

        _windows.Add(new WindowRect
        {
            Handle = tracked.Hwnd,
            ClassName = tracked.ClassName,
            Topmost = tracked.Topmost,
            Left = (r.Left - _monitorLeft) * _dipPerPixel,
            Top = (r.Top - _monitorTop) * _dipPerPixel,
            Right = (r.Right - _monitorLeft) * _dipPerPixel,
            Bottom = (r.Bottom - _monitorTop) * _dipPerPixel,
        });
    }

    private TrackedWindow? Describe(IntPtr hwnd)
    {
        if (hwnd == _overlayHwnd) return null;
        if (!NativeMethods.IsWindowVisible(hwnd)) return null;
        if (NativeMethods.IsIconic(hwnd)) return null;

        // Our own flyout/hotkey host must never collect snow or be shaken.
        if (NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid) != 0
        && pid == NativeMethods.GetCurrentProcessId()) return null;

        if (NativeMethods.DwmGetWindowAttributeInt(hwnd, NativeMethods.DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 && cloaked != 0)
        {
            return null;
        }

        var exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        var className = ClassName(hwnd);
        string processName = ProcessNameOf(pid);

        // Snow still falls over these shell surfaces, but they are not ledges.
        // Their reported bounds include invisible glass/shadow margins, and a
        // bank placed there looks like it is floating over the interface.
        if (SystemSurfaceClasses.Contains(className) || PopupProcesses.Contains(processName)) return null;

        if ((exStyle & NativeMethods.WS_EX_TRANSPARENT) != 0) return null;

        if (IgnoredClasses.Contains(className)) return null;

        if (!NativeMethods.GetWindowRect(hwnd, out var plain)) return null;
        if (plain.Right - plain.Left < 2 || plain.Bottom - plain.Top < 2) return null;

        return new TrackedWindow
        {
            Hwnd = hwnd,
            ClassName = className,
            Topmost = (exStyle & NativeMethods.WS_EX_TOPMOST) != 0,
        };
    }

    private static string ProcessNameOf(uint pid)
    {
        if (pid == 0) return string.Empty;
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
        var buffer = new StringBuilder(256);
        var length = NativeMethods.GetClassNameW(hwnd, buffer, buffer.Capacity);
        return length > 0 ? buffer.ToString(0, length) : string.Empty;
    }
}