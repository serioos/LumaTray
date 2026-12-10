using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using LumaTray.Models;

namespace LumaTray.Services;

public sealed class DisplayColorService : IDisposable
{
    private readonly Dictionary<string, NativeMethods.GammaRamp> _originalGammaRamps = new(StringComparer.OrdinalIgnoreCase);
    private NativeMethods.GammaRamp? _fallbackPrimaryRamp;
    private bool _magnificationInitialized;
    private bool _disposed;

    public bool IsMagnificationAvailable => _magnificationInitialized;
    public string LastStatusNote { get; private set; } = "Ready";

    public void Initialize()
    {
        _magnificationInitialized = NativeMethods.MagInitialize();
        CaptureOriginalGammaRamps();
        LastStatusNote = _magnificationInitialized
            ? "Hardware color matrix & gamma ready"
            : "Magnification API unavailable; gamma-only fallback active";
    }

    public void Apply(ColorSettings settings, bool enabled)
    {
        if (_disposed)
        {
            return;
        }

        if (!enabled)
        {
            ResetToSystemDefaults();
            LastStatusNote = "Effect bypassed (native display)";
            return;
        }

        ColorSettings clamped = settings.Clamped();
        bool matrixOk = true;
        bool gammaOk = true;

        if (_magnificationInitialized)
        {
            float[] matrix = clamped.IsNeutral()
                ? ColorMatrixMath.BuildIdentityMatrix()
                : ColorMatrixMath.BuildColorEffectMatrix(clamped);

            var effect = new NativeMethods.MagColorEffect { Transform = matrix };
            matrixOk = NativeMethods.MagSetFullscreenColorEffect(ref effect);
        }

        gammaOk = ApplyGammaToAllDisplays(clamped.Gamma);

        if (matrixOk && gammaOk)
        {
            LastStatusNote = clamped.IsNeutral() ? "Neutral display output" : "Active on display";
        }
        else if (!gammaOk && matrixOk)
        {
            LastStatusNote = "Color matrix active (gamma locked by display driver/HDR)";
        }
        else if (!matrixOk && gammaOk)
        {
            LastStatusNote = "Gamma active (color matrix unavailable)";
        }
        else
        {
            LastStatusNote = "Display driver blocked adjustment";
        }
    }

    public void ResetToSystemDefaults()
    {
        if (_magnificationInitialized)
        {
            var identity = new NativeMethods.MagColorEffect
            {
                Transform = ColorMatrixMath.BuildIdentityMatrix()
            };
            NativeMethods.MagSetFullscreenColorEffect(ref identity);
        }

        RestoreOriginalGammaRamps();
    }

    private void CaptureOriginalGammaRamps()
    {
        _originalGammaRamps.Clear();
        List<string> devices = EnumerateActiveDisplayDevices();

        foreach (string deviceName in devices)
        {
            IntPtr hdc = NativeMethods.CreateDC("DISPLAY", deviceName, null, IntPtr.Zero);
            if (hdc == IntPtr.Zero)
            {
                continue;
            }

            try
            {
                var ramp = CreateEmptyRamp();
                if (NativeMethods.GetDeviceGammaRamp(hdc, ref ramp))
                {
                    _originalGammaRamps[deviceName] = ramp;
                }
            }
            finally
            {
                NativeMethods.DeleteDC(hdc);
            }
        }

        if (_originalGammaRamps.Count == 0)
        {
            IntPtr hdc = NativeMethods.GetDC(IntPtr.Zero);
            if (hdc != IntPtr.Zero)
            {
                try
                {
                    var ramp = CreateEmptyRamp();
                    if (NativeMethods.GetDeviceGammaRamp(hdc, ref ramp))
                    {
                        _fallbackPrimaryRamp = ramp;
                    }
                }
                finally
                {
                    NativeMethods.ReleaseDC(IntPtr.Zero, hdc);
                }
            }
        }
    }

    private bool ApplyGammaToAllDisplays(double gamma)
    {
        if (Math.Abs(gamma - ColorSettings.DefaultGamma) < 0.005)
        {
            RestoreOriginalGammaRamps();
            return true;
        }

        List<string> devices = EnumerateActiveDisplayDevices();
        bool anyApplied = false;

        foreach (string deviceName in devices)
        {
            IntPtr hdc = NativeMethods.CreateDC("DISPLAY", deviceName, null, IntPtr.Zero);
            if (hdc == IntPtr.Zero)
            {
                continue;
            }

            try
            {
                NativeMethods.GammaRamp? baseline = _originalGammaRamps.TryGetValue(deviceName, out var saved)
                    ? saved
                    : null;

                var ramp = ColorMatrixMath.BuildGammaRamp(gamma, baseline);
                if (NativeMethods.SetDeviceGammaRamp(hdc, ref ramp))
                {
                    anyApplied = true;
                }
            }
            finally
            {
                NativeMethods.DeleteDC(hdc);
            }
        }

        if (!anyApplied)
        {
            IntPtr hdc = NativeMethods.GetDC(IntPtr.Zero);
            if (hdc != IntPtr.Zero)
            {
                try
                {
                    var ramp = ColorMatrixMath.BuildGammaRamp(gamma, _fallbackPrimaryRamp);
                    anyApplied = NativeMethods.SetDeviceGammaRamp(hdc, ref ramp);
                }
                finally
                {
                    NativeMethods.ReleaseDC(IntPtr.Zero, hdc);
                }
            }
        }

        return anyApplied;
    }

    private void RestoreOriginalGammaRamps()
    {
        if (_originalGammaRamps.Count > 0)
        {
            foreach (var kvp in _originalGammaRamps)
            {
                IntPtr hdc = NativeMethods.CreateDC("DISPLAY", kvp.Key, null, IntPtr.Zero);
                if (hdc == IntPtr.Zero)
                {
                    continue;
                }

                try
                {
                    var ramp = kvp.Value.Clone();
                    NativeMethods.SetDeviceGammaRamp(hdc, ref ramp);
                }
                finally
                {
                    NativeMethods.DeleteDC(hdc);
                }
            }

            return;
        }

        if (_fallbackPrimaryRamp.HasValue)
        {
            IntPtr hdc = NativeMethods.GetDC(IntPtr.Zero);
            if (hdc != IntPtr.Zero)
            {
                try
                {
                    var ramp = _fallbackPrimaryRamp.Value.Clone();
                    NativeMethods.SetDeviceGammaRamp(hdc, ref ramp);
                }
                finally
                {
                    NativeMethods.ReleaseDC(IntPtr.Zero, hdc);
                }
            }
        }
    }

    private static List<string> EnumerateActiveDisplayDevices()
    {
        var result = new List<string>();
        uint deviceIndex = 0;

        while (true)
        {
            var device = new NativeMethods.DisplayDevice
            {
                cb = Marshal.SizeOf<NativeMethods.DisplayDevice>()
            };

            if (!NativeMethods.EnumDisplayDevices(null, deviceIndex, ref device, 0))
            {
                break;
            }

            bool isAttached = (device.StateFlags & NativeMethods.DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) != 0;
            bool isMirroring = (device.StateFlags & NativeMethods.DISPLAY_DEVICE_MIRRORING_DRIVER) != 0;

            if (isAttached && !isMirroring && !string.IsNullOrWhiteSpace(device.DeviceName))
            {
                result.Add(device.DeviceName);
            }

            deviceIndex++;
        }

        return result;
    }

    private static NativeMethods.GammaRamp CreateEmptyRamp() => new()
    {
        Red = new ushort[256],
        Green = new ushort[256],
        Blue = new ushort[256]
    };

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            ResetToSystemDefaults();
        }
        finally
        {
            if (_magnificationInitialized)
            {
                NativeMethods.MagUninitialize();
                _magnificationInitialized = false;
            }
        }
    }
}
