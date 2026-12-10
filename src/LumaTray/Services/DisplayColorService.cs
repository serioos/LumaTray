using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using LumaTray.Models;

namespace LumaTray.Services;

public sealed class DisplayColorService : IDisposable
{
    private readonly object _syncLock = new();
    private readonly Dictionary<string, NativeMethods.GammaRamp> _originalGammaRamps = new(StringComparer.OrdinalIgnoreCase);
    private List<string> _cachedDisplayDevices = [];
    private NativeMethods.GammaRamp? _fallbackPrimaryRamp;
    private bool _magnificationInitialized;
    private bool _disposed;

    private bool _hasApplied;
    private bool _lastAppliedEnabled;
    private ColorSettings _lastAppliedSettings = ColorSettings.Neutral();
    private bool _lastMatrixOk;
    private bool _lastGammaOk = true;
    private bool _fallbackGammaApplied;

    public bool IsMagnificationAvailable
    {
        get
        {
            lock (_syncLock)
            {
                return _magnificationInitialized;
            }
        }
    }

    public string LastStatusNote { get; private set; } = "Ready";

    public void Initialize()
    {
        lock (_syncLock)
        {
            if (_disposed)
            {
                return;
            }

            _magnificationInitialized = NativeMethods.MagInitialize();
            _cachedDisplayDevices = EnumerateActiveDisplayDevices();
            CaptureOriginalGammaRampsLocked(_cachedDisplayDevices, clearExisting: true);
            LastStatusNote = _magnificationInitialized
                ? "Hardware color matrix & gamma ready"
                : "Magnification API unavailable; gamma-only fallback active";
        }
    }

    public void Apply(ColorSettings settings, bool enabled, bool forceReapply = false)
    {
        lock (_syncLock)
        {
            if (_disposed)
            {
                return;
            }

            if (!enabled)
            {
                if (forceReapply || !_hasApplied || _lastAppliedEnabled)
                {
                    ResetToSystemDefaultsLocked();
                    _hasApplied = true;
                    _lastAppliedEnabled = false;
                    _lastAppliedSettings = settings.Clamped();
                }

                LastStatusNote = "Effect bypassed (native display)";
                return;
            }

            ColorSettings clamped = settings.Clamped();
            bool needMatrixUpdate = forceReapply || !_hasApplied || !_lastAppliedEnabled || !_lastAppliedSettings.MatrixEquals(clamped);
            bool needGammaUpdate = forceReapply || !_hasApplied || !_lastAppliedEnabled || !_lastAppliedSettings.GammaEquals(clamped);

            bool matrixOk = _lastMatrixOk;
            if (_magnificationInitialized)
            {
                if (needMatrixUpdate)
                {
                    float[] matrix = clamped.IsMatrixNeutral()
                        ? ColorMatrixMath.BuildIdentityMatrix()
                        : ColorMatrixMath.BuildColorEffectMatrix(clamped);

                    var effect = new NativeMethods.MagColorEffect { Transform = matrix };
                    matrixOk = NativeMethods.MagSetFullscreenColorEffect(ref effect);
                }
            }
            else
            {
                matrixOk = false;
            }

            bool gammaOk = _lastGammaOk;
            if (needGammaUpdate)
            {
                gammaOk = ApplyGammaToAllDisplaysLocked(clamped.Gamma);
            }

            _hasApplied = true;
            _lastAppliedEnabled = true;
            _lastAppliedSettings = clamped;
            _lastMatrixOk = matrixOk;
            _lastGammaOk = gammaOk;

            UpdateStatusNoteLocked(clamped, matrixOk, gammaOk);
        }
    }

    public void OnDisplayTopologyChanged()
    {
        lock (_syncLock)
        {
            if (_disposed)
            {
                return;
            }

            _cachedDisplayDevices = EnumerateActiveDisplayDevices();
            CaptureOriginalGammaRampsLocked(_cachedDisplayDevices, clearExisting: false);

            if (_hasApplied)
            {
                Apply(_lastAppliedSettings, _lastAppliedEnabled, forceReapply: true);
            }
        }
    }

    public void ReapplyCurrentState()
    {
        lock (_syncLock)
        {
            if (_disposed || !_hasApplied)
            {
                return;
            }

            Apply(_lastAppliedSettings, _lastAppliedEnabled, forceReapply: true);
        }
    }

    public void ResetToSystemDefaults()
    {
        lock (_syncLock)
        {
            ResetToSystemDefaultsLocked();
        }
    }

    private void ResetToSystemDefaultsLocked()
    {
        if (_magnificationInitialized)
        {
            var identity = new NativeMethods.MagColorEffect
            {
                Transform = ColorMatrixMath.BuildIdentityMatrix()
            };
            NativeMethods.MagSetFullscreenColorEffect(ref identity);
        }

        RestoreOriginalGammaRampsLocked();
    }

    private void UpdateStatusNoteLocked(ColorSettings clamped, bool matrixOk, bool gammaOk)
    {
        if (!_magnificationInitialized)
        {
            LastStatusNote = gammaOk
                ? "Gamma-only mode (Magnification API unavailable)"
                : "Display driver blocked adjustment";
            return;
        }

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

    private void CaptureOriginalGammaRampsLocked(List<string> devices, bool clearExisting)
    {
        if (clearExisting)
        {
            _originalGammaRamps.Clear();
        }

        foreach (string deviceName in devices)
        {
            if (!clearExisting && _originalGammaRamps.ContainsKey(deviceName))
            {
                continue;
            }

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

        if (_originalGammaRamps.Count == 0 && !_fallbackPrimaryRamp.HasValue)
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

    private bool ApplyGammaToAllDisplaysLocked(double gamma)
    {
        if (Math.Abs(gamma - ColorSettings.DefaultGamma) < 0.005)
        {
            RestoreOriginalGammaRampsLocked();
            return true;
        }

        if (_cachedDisplayDevices.Count == 0)
        {
            _cachedDisplayDevices = EnumerateActiveDisplayDevices();
        }

        bool anyApplied = false;

        foreach (string deviceName in _cachedDisplayDevices)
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
                    if (anyApplied)
                    {
                        _fallbackGammaApplied = true;
                    }
                }
                finally
                {
                    NativeMethods.ReleaseDC(IntPtr.Zero, hdc);
                }
            }
        }

        return anyApplied;
    }

    private void RestoreOriginalGammaRampsLocked()
    {
        var targets = new HashSet<string>(_originalGammaRamps.Keys, StringComparer.OrdinalIgnoreCase);
        foreach (string activeDevice in EnumerateActiveDisplayDevices())
        {
            targets.Add(activeDevice);
        }

        bool anyRestored = false;
        foreach (string deviceName in targets)
        {
            IntPtr hdc = NativeMethods.CreateDC("DISPLAY", deviceName, null, IntPtr.Zero);
            if (hdc == IntPtr.Zero)
            {
                continue;
            }

            try
            {
                NativeMethods.GammaRamp ramp = _originalGammaRamps.TryGetValue(deviceName, out var saved)
                    ? saved.Clone()
                    : ColorMatrixMath.BuildGammaRamp(ColorSettings.DefaultGamma, null);

                if (NativeMethods.SetDeviceGammaRamp(hdc, ref ramp))
                {
                    anyRestored = true;
                }
            }
            finally
            {
                NativeMethods.DeleteDC(hdc);
            }
        }

        if (!anyRestored && (_fallbackPrimaryRamp.HasValue || _fallbackGammaApplied))
        {
            IntPtr hdc = NativeMethods.GetDC(IntPtr.Zero);
            if (hdc != IntPtr.Zero)
            {
                try
                {
                    NativeMethods.GammaRamp ramp = _fallbackPrimaryRamp.HasValue
                        ? _fallbackPrimaryRamp.Value.Clone()
                        : ColorMatrixMath.BuildGammaRamp(ColorSettings.DefaultGamma, null);
                    NativeMethods.SetDeviceGammaRamp(hdc, ref ramp);
                    _fallbackGammaApplied = false;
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
        lock (_syncLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            try
            {
                ResetToSystemDefaultsLocked();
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
}
