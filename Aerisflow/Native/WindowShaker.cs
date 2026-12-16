using System;
using System.Collections.Generic;
using System.Text;

namespace Aerisflow.Native;

/// <summary>
/// Briefly nudges the window a lightning bolt struck, then puts it back exactly
/// where it was. Only ordinary application windows are touched: shell windows,
/// our own windows, minimized/maximized windows and tiny utility windows are
/// ignored so a storm can never rearrange the desktop.
/// </summary>
public sealed class WindowShaker : IDisposable
{
    private const uint MoveFlags =
        NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER |
        NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER;

    private static readonly HashSet<string> DeniedClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
        "#32768", "tooltips_class32", "NotifyIconOverflowWindow",
        "Xaml_WindowedPopupClass", "XamlExplorerHostIslandWindow",
        "ApplicationManager_ImmersiveShellWindow", "MultitaskingViewFrame",
        "TaskListThumbnailWnd", "ForegroundStaging", "Shell_InputSwitchTopLevelWindow",
        "Windows.UI.Composition.DesktopWindowContentBridge", "Windows.Internal.Shell.TabProxyWindow",
        "DesktopWindowXamlSource", "CicMarshalWndClass", "MSCTFIME UI", "Default IME", "IME",
    };

    private sealed class Shake
    {
        public IntPtr Hwnd;
        public NativeMethods.RECT Origin;
        public double Time;
        public double Duration;
        public double Amplitude;
    }

    private readonly object _gate = new object();
    private readonly Dictionary<IntPtr, Shake> _active = new Dictionary<IntPtr, Shake>();
    private bool _disposed;

    public void Strike(IntPtr hwnd, double strength)
    {
        if (hwnd == IntPtr.Zero || _disposed) return;
        if (NativeMethods.IsIconic(hwnd) || NativeMethods.IsZoomed(hwnd)) return;
        if (NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid) != 0 && pid == NativeMethods.GetCurrentProcessId()) return;

        string className = ClassName(hwnd);
        if (DeniedClasses.Contains(className)) return;
        if (!NativeMethods.GetWindowRect(hwnd, out var origin)) return;
        // Use the visible frame, not the inflated GetWindowRect borders, as the
        // anchor. Otherwise restoring after a strike leaves the window shifted by
        // the invisible resize margin and the snow tracker sees a false edge.
        if (NativeMethods.DwmGetWindowAttribute(
                hwnd,
                NativeMethods.DWMWA_EXTENDED_FRAME_BOUNDS,
                out var frame,
                System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.RECT>()) == 0
            && frame.Right > frame.Left && frame.Bottom > frame.Top)
        {
            origin = frame;
        }
        if (origin.Right - origin.Left < 100 || origin.Bottom - origin.Top < 70) return;

        double power = Math.Clamp(strength, 0, 1);
        lock (_gate)
        {
            if (_active.ContainsKey(hwnd)) return;
            _active[hwnd] = new Shake
            {
                Hwnd = hwnd,
                Origin = origin,
                Duration = 0.36 + 0.18 * power,
                Amplitude = 2.5 + 4.5 * power,
            };
        }
    }

    /// <summary>Advances every active shake. Call from a short UI-timer tick.</summary>
    public void Tick(double dt)
    {
        if (dt <= 0 || _disposed) return;
        List<IntPtr>? finished = null;

        lock (_gate)
        {
            foreach (var pair in _active)
            {
                var shake = pair.Value;
                shake.Time += dt;
                if (shake.Time >= shake.Duration)
                {
                    (finished ??= new List<IntPtr>()).Add(pair.Key);
                    continue;
                }

                double progress = shake.Time / shake.Duration;
                double decay = (1.0 - progress) * (1.0 - progress);
                double phase = shake.Time * 58.0;
                int dx = (int)Math.Round(Math.Sin(phase) * shake.Amplitude * decay);
                int dy = (int)Math.Round(Math.Sin(phase * 0.77 + 1.2) * shake.Amplitude * 0.55 * decay);
                NativeMethods.SetWindowPos(
                    shake.Hwnd, IntPtr.Zero,
                    shake.Origin.Left + dx, shake.Origin.Top + dy,
                    0, 0, MoveFlags);
            }

            if (finished != null)
            {
                foreach (IntPtr hwnd in finished)
                {
                    Restore(_active[hwnd]);
                    _active.Remove(hwnd);
                }
            }
        }
    }

    private static void Restore(Shake shake)
    {
        NativeMethods.SetWindowPos(
            shake.Hwnd, IntPtr.Zero,
            shake.Origin.Left, shake.Origin.Top, 0, 0, MoveFlags);
    }

    private static string ClassName(IntPtr hwnd)
    {
        var buffer = new StringBuilder(128);
        int length = NativeMethods.GetClassNameW(hwnd, buffer, buffer.Capacity);
        return length > 0 ? buffer.ToString(0, length) : string.Empty;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var shake in _active.Values) Restore(shake);
            _active.Clear();
        }
    }
}
