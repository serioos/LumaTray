using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using LumaTray.Models;

namespace LumaTray.Services;

/// <summary>
/// Controls physical monitor backlight brightness via DDC/CI (dxva2.dll) for external displays,
/// with automatic fallback to Windows internal laptop LCD backlight IOCTL (\\.\LCD).
/// </summary>
public sealed class HardwareBrightnessService
{
    public sealed class HardwareBrightnessState
    {
        public bool IsSupported { get; init; }
        public int CurrentPercent { get; init; } = 100;
        public string BackendName { get; init; } = "Unavailable";
    }

    public HardwareBrightnessState QueryBrightness(IReadOnlyList<DisplayInfo> displays, string selectedDisplayId)
    {
        bool targetAll = string.Equals(selectedDisplayId, AppConfig.AllDisplaysTarget, StringComparison.OrdinalIgnoreCase);

        foreach (DisplayInfo display in displays)
        {
            if (!targetAll && !string.Equals(display.DeviceName, selectedDisplayId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (TryGetDdcBrightness(display.HMonitor, out int percent))
            {
                return new HardwareBrightnessState
                {
                    IsSupported = true,
                    CurrentPercent = percent,
                    BackendName = "DDC/CI"
                };
            }
        }

        if (TryGetLaptopLcdBrightness(out int lcdPercent))
        {
            return new HardwareBrightnessState
            {
                IsSupported = true,
                CurrentPercent = lcdPercent,
                BackendName = "Internal LCD"
            };
        }

        return new HardwareBrightnessState
        {
            IsSupported = false,
            CurrentPercent = 100,
            BackendName = "Not supported by monitor"
        };
    }

    public bool SetBrightness(IReadOnlyList<DisplayInfo> displays, string selectedDisplayId, int percent)
    {
        int clamped = Math.Clamp(percent, 0, 100);
        bool targetAll = string.Equals(selectedDisplayId, AppConfig.AllDisplaysTarget, StringComparison.OrdinalIgnoreCase);
        bool anySuccess = false;

        foreach (DisplayInfo display in displays)
        {
            if (!targetAll && !string.Equals(display.DeviceName, selectedDisplayId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (TrySetDdcBrightness(display.HMonitor, clamped))
            {
                anySuccess = true;
            }
        }

        if (!anySuccess || targetAll)
        {
            if (TrySetLaptopLcdBrightness(clamped))
            {
                anySuccess = true;
            }
        }

        return anySuccess;
    }

    private static bool TryGetDdcBrightness(IntPtr hMonitor, out int percent)
    {
        percent = 100;
        if (hMonitor == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            if (!NativeMethods.GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint count) || count == 0)
            {
                return false;
            }

            var monitors = new NativeMethods.PhysicalMonitor[count];
            if (!NativeMethods.GetPhysicalMonitorsFromHMONITOR(hMonitor, count, monitors))
            {
                return false;
            }

            try
            {
                for (int i = 0; i < count; i++)
                {
                    if (NativeMethods.GetMonitorBrightness(monitors[i].hPhysicalMonitor, out uint min, out uint cur, out uint max) &&
                        max > min)
                    {
                        double ratio = (cur - min) / (double)(max - min);
                        percent = Math.Clamp((int)Math.Round(ratio * 100.0), 0, 100);
                        return true;
                    }
                }
            }
            finally
            {
                NativeMethods.DestroyPhysicalMonitors(count, monitors);
            }
        }
        catch
        {
            // Ignore DDC/CI driver faults
        }

        return false;
    }

    private static bool TrySetDdcBrightness(IntPtr hMonitor, int percent)
    {
        if (hMonitor == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            if (!NativeMethods.GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint count) || count == 0)
            {
                return false;
            }

            var monitors = new NativeMethods.PhysicalMonitor[count];
            if (!NativeMethods.GetPhysicalMonitorsFromHMONITOR(hMonitor, count, monitors))
            {
                return false;
            }

            bool anySet = false;
            try
            {
                for (int i = 0; i < count; i++)
                {
                    if (NativeMethods.GetMonitorBrightness(monitors[i].hPhysicalMonitor, out uint min, out _, out uint max) &&
                        max > min)
                    {
                        uint target = (uint)Math.Clamp(
                            Math.Round(min + (max - min) * (percent / 100.0)),
                            min,
                            max);
                        if (NativeMethods.SetMonitorBrightness(monitors[i].hPhysicalMonitor, target))
                        {
                            anySet = true;
                        }
                    }
                }
            }
            finally
            {
                NativeMethods.DestroyPhysicalMonitors(count, monitors);
            }

            return anySet;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryGetLaptopLcdBrightness(out int percent)
    {
        percent = 100;
        IntPtr handle = NativeMethods.CreateFile(
            @"\\.\LCD",
            NativeMethods.GENERIC_READ | NativeMethods.GENERIC_WRITE,
            NativeMethods.FILE_SHARE_READ | NativeMethods.FILE_SHARE_WRITE,
            IntPtr.Zero,
            NativeMethods.OPEN_EXISTING,
            0,
            IntPtr.Zero);

        if (handle == IntPtr.Zero || handle == NativeMethods.INVALID_HANDLE_VALUE)
        {
            return false;
        }

        try
        {
            var brightness = new NativeMethods.DisplayBrightness();
            uint size = (uint)Marshal.SizeOf<NativeMethods.DisplayBrightness>();
            if (NativeMethods.DeviceIoControl(
                handle,
                NativeMethods.IOCTL_VIDEO_QUERY_DISPLAY_BRIGHTNESS,
                IntPtr.Zero,
                0,
                ref brightness,
                size,
                out _,
                IntPtr.Zero))
            {
                percent = Math.Clamp((int)brightness.ACBrightness, 0, 100);
                return true;
            }
        }
        catch
        {
            // Not supported
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }

        return false;
    }

    private static bool TrySetLaptopLcdBrightness(int percent)
    {
        IntPtr handle = NativeMethods.CreateFile(
            @"\\.\LCD",
            NativeMethods.GENERIC_READ | NativeMethods.GENERIC_WRITE,
            NativeMethods.FILE_SHARE_READ | NativeMethods.FILE_SHARE_WRITE,
            IntPtr.Zero,
            NativeMethods.OPEN_EXISTING,
            0,
            IntPtr.Zero);

        if (handle == IntPtr.Zero || handle == NativeMethods.INVALID_HANDLE_VALUE)
        {
            return false;
        }

        try
        {
            byte val = (byte)Math.Clamp(percent, 0, 100);
            var brightness = new NativeMethods.DisplayBrightness
            {
                DisplayPolicy = 3, // Both AC and DC
                ACBrightness = val,
                DCBrightness = val
            };
            uint size = (uint)Marshal.SizeOf<NativeMethods.DisplayBrightness>();
            return NativeMethods.DeviceIoControl(
                handle,
                NativeMethods.IOCTL_VIDEO_SET_DISPLAY_BRIGHTNESS,
                ref brightness,
                size,
                IntPtr.Zero,
                0,
                out _,
                IntPtr.Zero);
        }
        catch
        {
            return false;
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }
    }
}
