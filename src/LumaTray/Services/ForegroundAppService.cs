using System;
using System.IO;
using System.Text;

namespace LumaTray.Services;

/// <summary>
/// Lightweight foreground window executable detector for Per-App Auto-Profiles.
/// </summary>
public static class ForegroundAppService
{
    public static string? GetForegroundProcessExeName()
    {
        IntPtr hwnd = NativeMethods.GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
        {
            return null;
        }

        _ = NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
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
            var sb = new StringBuilder(512);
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
