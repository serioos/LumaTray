using System;
using System.IO;
using System.Text;

namespace LumaTray.Services;

/// <summary>
/// Lightweight foreground window executable detector and event-driven WinEventHook watcher for Per-App Auto-Profiles.
/// </summary>
public static class ForegroundAppService
{
    [ThreadStatic]
    private static StringBuilder? _pathBuffer;

    public static (uint Pid, string? ExeName) GetForegroundProcessInfo()
    {
        IntPtr hwnd = NativeMethods.GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
        {
            return (0, null);
        }

        _ = NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0)
        {
            return (0, null);
        }

        string? exe = GetProcessExeNameByPid(pid);
        return (pid, exe);
    }

    public static string? GetForegroundProcessExeName() => GetForegroundProcessInfo().ExeName;

    public static string? GetProcessExeNameByPid(uint pid)
    {
        if (pid == 0)
        {
            return null;
        }

        IntPtr hProc = NativeMethods.OpenProcess(NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProc == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            StringBuilder sb = _pathBuffer ??= new StringBuilder(512);
            sb.Clear();
            uint capacity = (uint)sb.Capacity;
            if (NativeMethods.QueryFullProcessImageName(hProc, 0, sb, ref capacity) && capacity > 0)
            {
                string fullPath = sb.ToString();
                return Path.GetFileName(fullPath);
            }
        }
        catch
        {
            // Access denied or transient process exit
        }
        finally
        {
            NativeMethods.CloseHandle(hProc);
        }

        return null;
    }
}

/// <summary>
/// Event-driven Win32 EVENT_SYSTEM_FOREGROUND watcher (0% idle CPU, instant switching).
/// </summary>
public sealed class ForegroundWindowWatcher : IDisposable
{
    private readonly NativeMethods.WinEventDelegate _callback;
    private IntPtr _hookHandle = IntPtr.Zero;
    private bool _disposed;

    public event Action? ForegroundWindowChanged;

    public bool IsActive => _hookHandle != IntPtr.Zero;

    public ForegroundWindowWatcher()
    {
        _callback = OnWinEvent;
    }

    public bool Start()
    {
        if (_disposed)
        {
            return false;
        }

        if (_hookHandle != IntPtr.Zero)
        {
            return true;
        }

        _hookHandle = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            NativeMethods.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero,
            _callback,
            0,
            0,
            NativeMethods.WINEVENT_OUTOFCONTEXT);

        return _hookHandle != IntPtr.Zero;
    }

    public void Stop()
    {
        if (_hookHandle != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }
    }

    private void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (!_disposed && eventType == NativeMethods.EVENT_SYSTEM_FOREGROUND)
        {
            ForegroundWindowChanged?.Invoke();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
    }
}
