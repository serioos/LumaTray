using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace LumaTray.Services;

/// <summary>
/// Optional low-level mouse wheel hook that detects scrolling directly over the LumaTray system tray icon
/// (anchored by recent NotifyIcon.MouseMove coordinates) to adjust brightness on the fly.
/// </summary>
public sealed class TrayWheelHookService : IDisposable
{
    private const long HoverFreshnessMs = 2500;
    private const int HoverRadiusPx = 28;

    private readonly NativeMethods.LowLevelMouseProc _hookProc;
    private IntPtr _hookHandle = IntPtr.Zero;
    private bool _disposed;

    private long _lastTrayHoverTick;
    private Point _lastTrayHoverPoint;

    public event Action<int>? TrayWheelScrolled;

    public bool IsInstalled => _hookHandle != IntPtr.Zero;

    public TrayWheelHookService()
    {
        _hookProc = HookCallback;
    }

    public void RecordTrayHover(Point screenPoint)
    {
        _lastTrayHoverPoint = screenPoint;
        _lastTrayHoverTick = Environment.TickCount64;
    }

    public void SetEnabled(bool enabled)
    {
        if (_disposed)
        {
            return;
        }

        if (enabled && _hookHandle == IntPtr.Zero)
        {
            IntPtr hMod = NativeMethods.GetModuleHandle(null);
            _hookHandle = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _hookProc, hMod, 0);
        }
        else if (!enabled && _hookHandle != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }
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
                if (dx <= HoverRadiusPx && dy <= HoverRadiusPx)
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
