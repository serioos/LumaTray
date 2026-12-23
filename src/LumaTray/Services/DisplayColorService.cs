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
    private readonly float[] _scratchMatrix = new float[25];
    private readonly float[] _scratchIdentity = ColorMatrixMath.BuildIdentityMatrix();
    private NativeMethods.GammaRamp _scratchRamp = CreateEmptyRamp();

    private List<string> _cachedDisplayDevices = [];
    private List<DisplayInfo> _cachedDisplays = [];
    private NativeMethods.GammaRamp? _fallbackPrimaryRamp;
    private bool _magnificationInitialized;
    private bool _disposed;

    private bool _hasApplied;
    private bool _lastAppliedEnabled;
    private bool _lastAppliedPerDisplayMode;
    private ColorSettings _lastAppliedSettings = ColorSettings.Neutral();
    private Dictionary<string, ColorSettings> _lastAppliedPerDisplay = new(StringComparer.OrdinalIgnoreCase);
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

    public IReadOnlyList<DisplayInfo> GetActiveDisplays(bool refresh = false)
    {
        lock (_syncLock)
        {
            if (refresh || _cachedDisplays.Count == 0)
            {
                _cachedDisplays = EnumerateDisplayInfos();
                _cachedDisplayDevices = [];
                foreach (DisplayInfo d in _cachedDisplays)
                {
                    _cachedDisplayDevices.Add(d.DeviceName);
                }
            }

            return _cachedDisplays.ToArray();
        }
    }

    public void Initialize()
    {
        lock (_syncLock)
        {
            if (_disposed)
            {
                return;
            }

            _magnificationInitialized = NativeMethods.MagInitialize();
            _cachedDisplays = EnumerateDisplayInfos();
            _cachedDisplayDevices = [];
            foreach (DisplayInfo d in _cachedDisplays)
            {
                _cachedDisplayDevices.Add(d.DeviceName);
            }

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
            bool switchedMode = _lastAppliedPerDisplayMode;
            _lastAppliedPerDisplayMode = false;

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

            bool needMatrixUpdate = forceReapply || switchedMode || !_hasApplied || !_lastAppliedEnabled || !_lastMatrixOk || !_lastAppliedSettings.MatrixEquals(clamped);
            bool needGammaUpdate = forceReapply || switchedMode || !_hasApplied || !_lastAppliedEnabled || !_lastGammaOk || !_lastAppliedSettings.GammaEquals(clamped);

            bool matrixOk = _lastMatrixOk;
            if (_magnificationInitialized)
            {
                if (matrixNeutral)
                {
                    if (_hasActiveMatrixEffect)
                    {
                        var effect = new NativeMethods.MagColorEffect { Transform = _scratchIdentity };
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
                    ColorMatrixMath.BuildColorEffectMatrix(clamped, _scratchMatrix);
                    if (forceReapply && _hasActiveMatrixEffect && IsCurrentDwmMatrixEqualLocked(_scratchMatrix))
                    {
                        matrixOk = true;
                        SaveLastAppliedMatrixLocked(_scratchMatrix);
                    }
                    else
                    {
                        var effect = new NativeMethods.MagColorEffect { Transform = _scratchMatrix };
                        matrixOk = NativeMethods.MagSetFullscreenColorEffect(ref effect);
                        if (matrixOk)
                        {
                            _hasActiveMatrixEffect = true;
                            SaveLastAppliedMatrixLocked(_scratchMatrix);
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

    /// <summary>
    /// Applies independent per-monitor settings via each monitor's dedicated 256-entry hardware LUT
    /// (Gamma, Color Temp, Tint, RGB Gain, Contrast, Black Level, Brightness), clearing any desktop-wide
    /// fullscreen Magnification matrix so monitors do not interfere with each other.
    /// Uses per-monitor dirty tracking to avoid redundant GDI calls on unchanged displays.
    /// </summary>
    public void ApplyPerDisplay(IReadOnlyDictionary<string, ColorSettings> perDisplaySettings, bool enabled, bool forceReapply = false)
    {
        lock (_syncLock)
        {
            if (_disposed)
            {
                return;
            }

            bool switchedMode = !_lastAppliedPerDisplayMode;
            bool wasEnabled = _lastAppliedEnabled;
            Dictionary<string, ColorSettings> previousPerDisplay = _lastAppliedPerDisplay;

            _lastAppliedPerDisplayMode = true;
            var nextPerDisplay = new Dictionary<string, ColorSettings>(perDisplaySettings.Count, StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, ColorSettings> kvp in perDisplaySettings)
            {
                nextPerDisplay[kvp.Key] = kvp.Value.Clamped();
            }

            if (!enabled)
            {
                if (_hasActiveMatrixEffect || _hasModifiedGamma || (forceReapply && wasEnabled))
                {
                    ResetToSystemDefaultsLocked();
                }

                _lastAppliedPerDisplay = nextPerDisplay;
                _hasApplied = true;
                _lastAppliedEnabled = false;
                _lastMatrixOk = _magnificationInitialized;
                _lastGammaOk = true;
                _lastStatusNote = "Effect bypassed (native display)";
                return;
            }

            // Clear desktop-wide Magnification matrix so each display can be tuned independently
            if (_magnificationInitialized && _hasActiveMatrixEffect)
            {
                var identity = new NativeMethods.MagColorEffect { Transform = _scratchIdentity };
                if (NativeMethods.MagSetFullscreenColorEffect(ref identity))
                {
                    _hasActiveMatrixEffect = false;
                    _lastAppliedMatrix = null;
                }
            }

            if (_cachedDisplayDevices.Count == 0)
            {
                _cachedDisplays = EnumerateDisplayInfos();
                _cachedDisplayDevices = [];
                foreach (DisplayInfo d in _cachedDisplays)
                {
                    _cachedDisplayDevices.Add(d.DeviceName);
                }
            }

            bool anyNonNeutral = false;
            foreach (string deviceName in _cachedDisplayDevices)
            {
                if (nextPerDisplay.TryGetValue(deviceName, out ColorSettings? s) && !s.IsLutNeutral())
                {
                    anyNonNeutral = true;
                    break;
                }
            }

            if (!anyNonNeutral)
            {
                if (_hasModifiedGamma)
                {
                    RestoreOriginalGammaRampsLocked();
                }

                _lastAppliedPerDisplay = nextPerDisplay;
                _hasApplied = true;
                _lastAppliedEnabled = true;
                _lastMatrixOk = true;
                _lastGammaOk = true;
                _lastStatusNote = "Per-display mode (neutral output)";
                return;
            }

            if (!_hasModifiedGamma)
            {
                CaptureOriginalGammaRampsLocked(_cachedDisplayDevices, clearExisting: true);
            }
            else
            {
                CaptureOriginalGammaRampsLocked(_cachedDisplayDevices, clearExisting: false);
            }

            bool anyUpdated = false;
            bool allAttemptedSucceeded = true;

            foreach (string deviceName in _cachedDisplayDevices)
            {
                ColorSettings devSettings = nextPerDisplay.TryGetValue(deviceName, out ColorSettings? found)
                    ? found
                    : ColorSettings.Neutral();

                bool hadPrev = previousPerDisplay.TryGetValue(deviceName, out ColorSettings? prevSettings);
                bool needUpdate = forceReapply || switchedMode || !_hasApplied || !wasEnabled || !_lastGammaOk ||
                                  !hadPrev || !devSettings.LutEquals(prevSettings);

                if (!needUpdate)
                {
                    continue;
                }

                IntPtr hdc = NativeMethods.CreateDC("DISPLAY", deviceName, null, IntPtr.Zero);
                if (hdc == IntPtr.Zero)
                {
                    allAttemptedSucceeded = false;
                    continue;
                }

                try
                {
                    NativeMethods.GammaRamp? baseline = _originalGammaRamps.TryGetValue(deviceName, out var saved)
                        ? saved
                        : null;

                    if (devSettings.IsLutNeutral() && baseline.HasValue)
                    {
                        CopyRamp(baseline.Value, ref _scratchRamp);
                    }
                    else
                    {
                        ColorMatrixMath.BuildPerMonitorLutRamp(devSettings, baseline, ref _scratchRamp);
                    }

                    if (NativeMethods.SetDeviceGammaRamp(hdc, ref _scratchRamp))
                    {
                        anyUpdated = true;
                        if (devSettings.IsLutNeutral())
                        {
                            _modifiedGammaDevices.Remove(deviceName);
                        }
                        else
                        {
                            _modifiedGammaDevices.Add(deviceName);
                        }
                    }
                    else
                    {
                        allAttemptedSucceeded = false;
                    }
                }
                finally
                {
                    NativeMethods.DeleteDC(hdc);
                }
            }

            if (_modifiedGammaDevices.Count > 0)
            {
                _hasModifiedGamma = true;
            }

            bool gammaOk = anyUpdated || (allAttemptedSucceeded && _modifiedGammaDevices.Count > 0);
            _lastAppliedPerDisplay = nextPerDisplay;
            _hasApplied = true;
            _lastAppliedEnabled = true;
            _lastMatrixOk = true;
            _lastGammaOk = gammaOk;
            _lastStatusNote = gammaOk
                ? "Per-display hardware LUT active"
                : "Per-display LUT blocked by display driver/HDR";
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

            List<DisplayInfo> newInfos = EnumerateDisplayInfos();
            var newDevices = new List<string>(newInfos.Count);
            foreach (DisplayInfo d in newInfos)
            {
                newDevices.Add(d.DeviceName);
            }

            bool topologyChanged = !AreDeviceListsEqual(_cachedDisplayDevices, newDevices);
            _cachedDisplays = newInfos;
            _cachedDisplayDevices = newDevices;

            var activeSet = new HashSet<string>(newDevices, StringComparer.OrdinalIgnoreCase);
            PruneDisconnectedDevicesLocked(activeSet);

            if (!_hasApplied || !_lastAppliedEnabled)
            {
                return;
            }

            if (!topologyChanged)
            {
                if (!_lastAppliedPerDisplayMode)
                {
                    VerifyAndRestoreMatrixIfLostLocked();
                }
                return;
            }

            if (_lastAppliedPerDisplayMode)
            {
                CaptureOriginalGammaRampsLocked(_cachedDisplayDevices, clearExisting: false);
                ApplyPerDisplay(_lastAppliedPerDisplay, _lastAppliedEnabled, forceReapply: true);
                return;
            }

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

            if (_lastAppliedPerDisplayMode)
            {
                if (includeGamma)
                {
                    ApplyPerDisplay(_lastAppliedPerDisplay, _lastAppliedEnabled, forceReapply: true);
                }
                return;
            }

            if (!includeGamma)
            {
                VerifyAndRestoreMatrixIfLostLocked();
                return;
            }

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

    private void SaveLastAppliedMatrixLocked(float[] source)
    {
        _lastAppliedMatrix ??= new float[25];
        Array.Copy(source, _lastAppliedMatrix, 25);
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
            var identity = new NativeMethods.MagColorEffect { Transform = _scratchIdentity };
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
            _cachedDisplays = EnumerateDisplayInfos();
            _cachedDisplayDevices = [];
            foreach (DisplayInfo d in _cachedDisplays)
            {
                _cachedDisplayDevices.Add(d.DeviceName);
            }
        }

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

                ColorMatrixMath.BuildGammaRamp(gamma, baseline, ref _scratchRamp);
                if (NativeMethods.SetDeviceGammaRamp(hdc, ref _scratchRamp))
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
                    ColorMatrixMath.BuildGammaRamp(gamma, _fallbackPrimaryRamp, ref _scratchRamp);
                    anyApplied = NativeMethods.SetDeviceGammaRamp(hdc, ref _scratchRamp);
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
                if (_originalGammaRamps.TryGetValue(deviceName, out var saved))
                {
                    CopyRamp(saved, ref _scratchRamp);
                }
                else
                {
                    ColorMatrixMath.BuildGammaRamp(ColorSettings.DefaultGamma, null, ref _scratchRamp);
                }

                if (NativeMethods.SetDeviceGammaRamp(hdc, ref _scratchRamp))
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
                    if (_fallbackPrimaryRamp.HasValue)
                    {
                        CopyRamp(_fallbackPrimaryRamp.Value, ref _scratchRamp);
                    }
                    else
                    {
                        ColorMatrixMath.BuildGammaRamp(ColorSettings.DefaultGamma, null, ref _scratchRamp);
                    }
                    NativeMethods.SetDeviceGammaRamp(hdc, ref _scratchRamp);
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

    private static List<DisplayInfo> EnumerateDisplayInfos()
    {
        HashSet<string> internalDevices = QueryInternalPanelDeviceNames();
        var result = new List<DisplayInfo>();
        int monitorNumber = 1;

        NativeMethods.MonitorEnumProc callback = (IntPtr hMonitor, IntPtr _, ref NativeMethods.Rect _, IntPtr _) =>
        {
            var info = new NativeMethods.MonitorInfoEx
            {
                cbSize = Marshal.SizeOf<NativeMethods.MonitorInfoEx>()
            };

            if (NativeMethods.GetMonitorInfo(hMonitor, ref info) && !string.IsNullOrWhiteSpace(info.szDevice))
            {
                bool isPrimary = (info.dwFlags & NativeMethods.MONITORINFOF_PRIMARY) != 0;
                bool isInternal = internalDevices.Contains(info.szDevice);
                string monitorName = ResolveMonitorFriendlyString(info.szDevice);
                string primaryTag = isPrimary ? " [Primary]" : string.Empty;
                string label = string.IsNullOrWhiteSpace(monitorName)
                    ? $"Monitor {monitorNumber}{primaryTag}"
                    : $"Monitor {monitorNumber}: {monitorName}{primaryTag}";

                result.Add(new DisplayInfo
                {
                    DeviceName = info.szDevice,
                    FriendlyName = label,
                    IsPrimary = isPrimary,
                    IsInternal = isInternal,
                    HMonitor = hMonitor
                });
                monitorNumber++;
            }

            return true;
        };

        NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
        GC.KeepAlive(callback);

        if (result.Count == 0)
        {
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
                bool isPrimary = (device.StateFlags & NativeMethods.DISPLAY_DEVICE_PRIMARY_DEVICE) != 0;

                if (isAttached && !isMirroring && !string.IsNullOrWhiteSpace(device.DeviceName))
                {
                    string primaryTag = isPrimary ? " [Primary]" : string.Empty;
                    result.Add(new DisplayInfo
                    {
                        DeviceName = device.DeviceName,
                        FriendlyName = $"Monitor {monitorNumber}{primaryTag}",
                        IsPrimary = isPrimary,
                        IsInternal = internalDevices.Contains(device.DeviceName),
                        HMonitor = IntPtr.Zero
                    });
                    monitorNumber++;
                }

                deviceIndex++;
            }
        }

        return result;
    }

    private static HashSet<string> QueryInternalPanelDeviceNames()
    {
        var internalSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (NativeMethods.GetDisplayConfigBufferSizes(
                    NativeMethods.QDC_ONLY_ACTIVE_PATHS,
                    out uint pathCount,
                    out uint modeCount) != 0 || pathCount == 0)
            {
                return internalSet;
            }

            var paths = new NativeMethods.DisplayConfigPathInfo[pathCount];
            var modes = new NativeMethods.DisplayConfigModeInfo[modeCount];
            if (NativeMethods.QueryDisplayConfig(
                    NativeMethods.QDC_ONLY_ACTIVE_PATHS,
                    ref pathCount,
                    paths,
                    ref modeCount,
                    modes,
                    IntPtr.Zero) != 0)
            {
                return internalSet;
            }

            for (int i = 0; i < pathCount; i++)
            {
                uint tech = paths[i].TargetInfo.OutputTechnology;
                bool isInternal = tech == NativeMethods.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_INTERNAL ||
                                  tech == NativeMethods.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_DISPLAYPORT_EMBEDDED ||
                                  tech == NativeMethods.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_UDI_EMBEDDED ||
                                  tech == NativeMethods.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_LVDS;
                if (!isInternal)
                {
                    continue;
                }

                var sourceName = new NativeMethods.DisplayConfigSourceDeviceName
                {
                    Header = new NativeMethods.DisplayConfigDeviceInfoHeader
                    {
                        Type = NativeMethods.DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME,
                        Size = (uint)Marshal.SizeOf<NativeMethods.DisplayConfigSourceDeviceName>(),
                        AdapterId = paths[i].SourceInfo.AdapterId,
                        Id = paths[i].SourceInfo.Id
                    }
                };

                if (NativeMethods.DisplayConfigGetDeviceInfo(ref sourceName) == 0 &&
                    !string.IsNullOrWhiteSpace(sourceName.ViewGdiDeviceName))
                {
                    internalSet.Add(sourceName.ViewGdiDeviceName);
                }
            }
        }
        catch
        {
            // Fall back safely if QueryDisplayConfig is unavailable
        }

        return internalSet;
    }

    private static string ResolveMonitorFriendlyString(string deviceName)
    {
        var mon = new NativeMethods.DisplayDevice
        {
            cb = Marshal.SizeOf<NativeMethods.DisplayDevice>()
        };

        if (NativeMethods.EnumDisplayDevices(deviceName, 0, ref mon, 0) &&
            !string.IsNullOrWhiteSpace(mon.DeviceString))
        {
            string s = mon.DeviceString.Trim();
            if (!string.Equals(s, "Generic PnP Monitor", StringComparison.OrdinalIgnoreCase))
            {
                return s;
            }
        }

        return string.Empty;
    }

    private static NativeMethods.GammaRamp CreateEmptyRamp() => new()
    {
        Red = new ushort[256],
        Green = new ushort[256],
        Blue = new ushort[256]
    };

    private static void CopyRamp(NativeMethods.GammaRamp source, ref NativeMethods.GammaRamp destination)
    {
        Array.Copy(source.Red, destination.Red, 256);
        Array.Copy(source.Green, destination.Green, 256);
        Array.Copy(source.Blue, destination.Blue, 256);
    }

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
