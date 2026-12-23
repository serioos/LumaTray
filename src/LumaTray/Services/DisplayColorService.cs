using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using LumaTray.Models;

namespace LumaTray.Services;

public sealed class DisplayColorService : IDisposable
{
    private readonly object _syncLock = new();
    private readonly Dictionary<string, NativeMethods.GammaRamp> _originalGammaRamps = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _modifiedGammaDevices = new(StringComparer.OrdinalIgnoreCase);
    private List<string> _cachedDisplayDevices = [];
    private NativeMethods.GammaRamp? _fallbackPrimaryRamp;
    private bool _magnificationInitialized;
    private bool _disposed;

    private bool _hasApplied;
    private bool _lastAppliedEnabled;
    private ColorSettings _lastAppliedSettings = ColorSettings.Neutral();
    private bool _lastMatrixOk = true;
    private bool _lastGammaOk = true;
    private bool _hasActiveMatrixEffect;
    private bool _hasModifiedGamma;
    private bool _fallbackGammaApplied;
    private float[]? _lastAppliedMatrix;

    private volatile string _lastStatusNote = "Ready";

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

    public string LastStatusNote => _lastStatusNote;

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
            // Do not capture or touch GDI gamma ramps on startup until non-neutral gamma is actually requested.
            // This avoids capturing a stale ramp or fighting Windows 11 Night Light / ACM / ICC profiles.
            _lastStatusNote = _magnificationInitialized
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

            ColorSettings clamped = settings.Clamped();

            if (!enabled)
            {
                if (_hasActiveMatrixEffect || _hasModifiedGamma || (forceReapply && _lastAppliedEnabled))
                {
                    ResetToSystemDefaultsLocked();
                }

                _hasApplied = true;
                _lastAppliedEnabled = false;
                _lastAppliedSettings = clamped;
                _lastMatrixOk = _magnificationInitialized;
                _lastGammaOk = true;
                _lastStatusNote = "Effect bypassed (native display)";
                return;
            }

            bool matrixNeutral = clamped.IsMatrixNeutral();
            bool gammaNeutral = IsGammaNeutral(clamped.Gamma);

            bool needMatrixUpdate = forceReapply || !_hasApplied || !_lastAppliedEnabled || !_lastAppliedSettings.MatrixEquals(clamped);
            bool needGammaUpdate = forceReapply || !_hasApplied || !_lastAppliedEnabled || !_lastAppliedSettings.GammaEquals(clamped);

            bool matrixOk = _lastMatrixOk;
            if (_magnificationInitialized)
            {
                if (matrixNeutral)
                {
                    if (_hasActiveMatrixEffect)
                    {
                        float[] identity = ColorMatrixMath.BuildIdentityMatrix();
                        var effect = new NativeMethods.MagColorEffect { Transform = identity };
                        matrixOk = NativeMethods.MagSetFullscreenColorEffect(ref effect);
                        if (matrixOk)
                        {
                            _hasActiveMatrixEffect = false;
                            _lastAppliedMatrix = null;
                        }
                    }
                    else
                    {
                        matrixOk = true;
                    }
                }
                else if (needMatrixUpdate)
                {
                    float[] matrix = ColorMatrixMath.BuildColorEffectMatrix(clamped);
                    if (forceReapply && _hasActiveMatrixEffect && IsCurrentDwmMatrixEqualLocked(matrix))
                    {
                        matrixOk = true;
                        _lastAppliedMatrix = matrix;
                    }
                    else
                    {
                        var effect = new NativeMethods.MagColorEffect { Transform = matrix };
                        matrixOk = NativeMethods.MagSetFullscreenColorEffect(ref effect);
                        if (matrixOk)
                        {
                            _hasActiveMatrixEffect = true;
                            _lastAppliedMatrix = matrix;
                        }
                    }
                }
            }
            else
            {
                matrixOk = false;
            }

            bool gammaOk = _lastGammaOk;
            if (gammaNeutral)
            {
                if (_hasModifiedGamma)
                {
                    RestoreOriginalGammaRampsLocked();
                }
                gammaOk = true;
            }
            else if (needGammaUpdate)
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

            List<string> newDevices = EnumerateActiveDisplayDevices();
            bool topologyChanged = !AreDeviceListsEqual(_cachedDisplayDevices, newDevices);
            _cachedDisplayDevices = newDevices;

            // Prune disconnected monitors from saved gamma state
            var activeSet = new HashSet<string>(newDevices, StringComparer.OrdinalIgnoreCase);
            PruneDisconnectedDevicesLocked(activeSet);

            if (!_hasApplied || !_lastAppliedEnabled)
            {
                return;
            }

            // When topology did not actually change (e.g., Windows 11 Night Light toggling on/off,
            // color profile changes, or mode transitions), DO NOT overwrite the GDI gamma LUT with
            // a stale baseline ramp, as that directly fights Night Light and causes flickering.
            if (!topologyChanged)
            {
                VerifyAndRestoreMatrixIfLostLocked();
                return;
            }

            // Genuine monitor plug/unplug: capture baseline for newly attached displays (only if gamma is active)
            // and reapply active effects.
            if (!IsGammaNeutral(_lastAppliedSettings.Gamma))
            {
                CaptureOriginalGammaRampsLocked(_cachedDisplayDevices, clearExisting: false);
            }

            Apply(_lastAppliedSettings, _lastAppliedEnabled, forceReapply: true);
        }
    }

    public void ReapplyCurrentState(bool includeGamma = true)
    {
        lock (_syncLock)
        {
            if (_disposed || !_hasApplied || !_lastAppliedEnabled)
            {
                return;
            }

            if (!includeGamma)
            {
                VerifyAndRestoreMatrixIfLostLocked();
                return;
            }

            // Only force gamma reapply if gamma is actually non-neutral
            if (IsGammaNeutral(_lastAppliedSettings.Gamma))
            {
                VerifyAndRestoreMatrixIfLostLocked();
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

    private void VerifyAndRestoreMatrixIfLostLocked()
    {
        if (!_magnificationInitialized || !_hasActiveMatrixEffect || _lastAppliedMatrix is null)
        {
            return;
        }

        if (IsCurrentDwmMatrixEqualLocked(_lastAppliedMatrix))
        {
            return;
        }

        var effect = new NativeMethods.MagColorEffect { Transform = _lastAppliedMatrix };
        _lastMatrixOk = NativeMethods.MagSetFullscreenColorEffect(ref effect);
        UpdateStatusNoteLocked(_lastAppliedSettings, _lastMatrixOk, _lastGammaOk);
    }

    private bool IsCurrentDwmMatrixEqualLocked(float[] expectedMatrix)
    {
        if (!_magnificationInitialized)
        {
            return false;
        }

        var current = new NativeMethods.MagColorEffect { Transform = new float[25] };
        if (!NativeMethods.MagGetFullscreenColorEffect(ref current))
        {
            return false;
        }

        return ColorMatrixMath.AreMatricesNearlyEqual(current.Transform, expectedMatrix);
    }

    private void ResetToSystemDefaultsLocked()
    {
        if (_magnificationInitialized && _hasActiveMatrixEffect)
        {
            var identity = new NativeMethods.MagColorEffect
            {
                Transform = ColorMatrixMath.BuildIdentityMatrix()
            };
            if (NativeMethods.MagSetFullscreenColorEffect(ref identity))
            {
                _hasActiveMatrixEffect = false;
                _lastAppliedMatrix = null;
            }
        }

        if (_hasModifiedGamma)
        {
            RestoreOriginalGammaRampsLocked();
        }
    }

    private void UpdateStatusNoteLocked(ColorSettings clamped, bool matrixOk, bool gammaOk)
    {
        if (!_magnificationInitialized)
        {
            _lastStatusNote = gammaOk
                ? "Gamma-only mode (Magnification API unavailable)"
                : "Display driver blocked adjustment";
            return;
        }

        if (matrixOk && gammaOk)
        {
            _lastStatusNote = clamped.IsNeutral() ? "Neutral display output" : "Active on display";
        }
        else if (!gammaOk && matrixOk)
        {
            _lastStatusNote = "Color matrix active (gamma locked by display driver/HDR)";
        }
        else if (!matrixOk && gammaOk)
        {
            _lastStatusNote = "Gamma active (color matrix unavailable)";
        }
        else
        {
            _lastStatusNote = "Display driver blocked adjustment";
        }
    }

    private void CaptureOriginalGammaRampsLocked(List<string> devices, bool clearExisting)
    {
        if (clearExisting)
        {
            _originalGammaRamps.Clear();
            _fallbackPrimaryRamp = null;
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
        if (IsGammaNeutral(gamma))
        {
            if (_hasModifiedGamma)
            {
                RestoreOriginalGammaRampsLocked();
            }
            return true;
        }

        if (_cachedDisplayDevices.Count == 0)
        {
            _cachedDisplayDevices = EnumerateActiveDisplayDevices();
        }

        // Capture baseline ramps lazily right before our first gamma modification so we preserve
        // whatever ICC / Night Light state was active instead of holding a stale ramp from app launch.
        if (!_hasModifiedGamma)
        {
            CaptureOriginalGammaRampsLocked(_cachedDisplayDevices, clearExisting: true);
        }
        else
        {
            CaptureOriginalGammaRampsLocked(_cachedDisplayDevices, clearExisting: false);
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
                    _modifiedGammaDevices.Add(deviceName);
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

        if (anyApplied)
        {
            _hasModifiedGamma = true;
        }

        return anyApplied;
    }

    private void RestoreOriginalGammaRampsLocked()
    {
        if (!_hasModifiedGamma && !_fallbackGammaApplied && _modifiedGammaDevices.Count == 0)
        {
            return;
        }

        bool anyRestored = false;
        foreach (string deviceName in _modifiedGammaDevices)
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

        if (!anyRestored && _fallbackGammaApplied)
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
                }
                finally
                {
                    NativeMethods.ReleaseDC(IntPtr.Zero, hdc);
                }
            }
        }

        _hasModifiedGamma = false;
        _fallbackGammaApplied = false;
        _modifiedGammaDevices.Clear();
        _originalGammaRamps.Clear();
        _fallbackPrimaryRamp = null;
    }

    private void PruneDisconnectedDevicesLocked(HashSet<string> activeSet)
    {
        if (_originalGammaRamps.Count > 0)
        {
            var toRemove = new List<string>();
            foreach (string key in _originalGammaRamps.Keys)
            {
                if (!activeSet.Contains(key))
                {
                    toRemove.Add(key);
                }
            }

            foreach (string key in toRemove)
            {
                _originalGammaRamps.Remove(key);
            }
        }

        _modifiedGammaDevices.RemoveWhere(d => !activeSet.Contains(d));
    }

    private static bool IsGammaNeutral(double gamma) =>
        Math.Abs(gamma - ColorSettings.DefaultGamma) < 0.005;

    private static bool AreDeviceListsEqual(List<string> a, List<string> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        for (int i = 0; i < a.Count; i++)
        {
            if (!string.Equals(a[i], b[i], StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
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
