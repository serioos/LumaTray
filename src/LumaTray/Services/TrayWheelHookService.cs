using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace LumaTray.Services;

/// <summary>
/// Optional low-level mouse wheel hook that detects scrolling directly over the LumaTray system tray icon
/// (anchored by recent NotifyIcon.MouseMove coordinates and verified against taskbar/tray window classes)
/// to adjust brightness on the fly.
/// </summary>
public sealed class TrayWheelHookService : IDisposable
{
    private const long HoverFreshnessMs = 2500;
    private const int BaseHoverRadiusPx = 28;

    private readonly NativeMethods.LowLevelMouseProc _hookProc;
    private readonly StringBuilder _classNameBuffer = new(64);
    private IntPtr _hookHandle = IntPtr.Zero;
    private bool _disposed;

    private long _lastTrayHoverTick;
    private Point _lastTrayHoverPoint;
    private int _hoverRadiusPx = BaseHoverRadiusPx;

    public event Action<int>? TrayWheelScrolled;

    public bool IsInstalled => _hookHandle != IntPtr.Zero;

    public TrayWheelHookService()
    {
        _hookProc = HookCallback;
    }

    public void RecordTrayHover(Point screenPoint, float dpiScale = 1.0f)
    {
        _lastTrayHoverPoint = screenPoint;
        _hoverRadiusPx = Math.Max(BaseHoverRadiusPx, (int)Math.Round(BaseHoverRadiusPx * Math.Clamp(dpiScale, 1.0f, 4.0f)));
        _lastTrayHoverTick = Environment.TickCount64;
    }

    public bool SetEnabled(bool enabled)
    {
        if (_disposed)
        {
            return false;
        }

        if (enabled && _hookHandle == IntPtr.Zero)
        {
            IntPtr hMod = NativeMethods.GetModuleHandle(null);
            _hookHandle = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _hookProc, hMod, 0);
            return _hookHandle != IntPtr.Zero;
        }

        if (!enabled && _hookHandle != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }

        return !enabled || _hookHandle != IntPtr.Zero;
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && wParam == (IntPtr)NativeMethods.WM_MOUSEWHEEL)
        {
            long now = Environment.TickCount64;
            if ((now - _lastTrayHoverTick) <= HoverFreshnessMs)
            {
                var info = Marshal.PtrToStructure<NativeMethods.MsllHookStruct>(lParam);
                int dx = Math.Abs(info.Pt.X - _lastTrayHoverPoint.X);
                int dy = Math.Abs(info.Pt.Y - _lastTrayHoverPoint.Y);
                if (dx <= _hoverRadiusPx && dy <= _hoverRadiusPx && IsPointOverTaskbarOrTray(info.Pt))
                {
                    _lastTrayHoverTick = now;
                    short wheelDelta = (short)((info.MouseData >> 16) & 0xFFFF);
                    int steps = wheelDelta > 0 ? 1 : (wheelDelta < 0 ? -1 : 0);
                    if (steps != 0)
                    {
                        TrayWheelScrolled?.Invoke(steps);
                        return (IntPtr)1; // Consume wheel event over tray icon
                    }
                }
            }
        }

        return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    private bool IsPointOverTaskbarOrTray(NativeMethods.PointStruct pt)
    {
        IntPtr hwnd = NativeMethods.WindowFromPoint(pt);
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        IntPtr root = NativeMethods.GetAncestor(hwnd, NativeMethods.GA_ROOT);
        if (root == IntPtr.Zero)
        {
            root = hwnd;
        }

        _classNameBuffer.Clear();
        int len = NativeMethods.GetClassName(root, _classNameBuffer, _classNameBuffer.Capacity);
        if (len <= 0)
        {
            return false;
        }

        string cls = _classNameBuffer.ToString();
        return string.Equals(cls, "Shell_TrayWnd", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(cls, "Shell_SecondaryTrayWnd", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(cls, "NotifyIconOverflowWindow", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(cls, "TopLevelWindowForOverflowXamlIsland", StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_hookHandle != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }
    }
}
