using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Windows.Forms;

namespace LumaTray.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ColorVisionMode
{
    None = 0,
    ProtanopiaCorrect = 1,
    DeuteranopiaCorrect = 2,
    TritanopiaCorrect = 3,
    ProtanopiaSimulate = 4,
    DeuteranopiaSimulate = 5,
    TritanopiaSimulate = 6
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AppProfileAction
{
    ApplyPreset = 0,
    BypassEffect = 1
}

public sealed class AppProfileRule
{
    public string ProcessName { get; set; } = string.Empty;
    public AppProfileAction Action { get; set; } = AppProfileAction.ApplyPreset;
    public string? PresetName { get; set; }
    public bool Enabled { get; set; } = true;

    public AppProfileRule Clone() => new()
    {
        ProcessName = ProcessName,
        Action = Action,
        PresetName = PresetName,
        Enabled = Enabled
    };

    public override string ToString()
    {
        string prefix = Enabled ? "" : "[Off] ";
        string target = Action == AppProfileAction.BypassEffect
            ? "Bypass Effect (OFF)"
            : $"Preset: {PresetName ?? "(None)"}";
        return $"{prefix}{ProcessName}  ->  {target}";
    }
}

public sealed class ScheduleConfig
{
    public bool Enabled { get; set; } = false;
    public bool UseSunriseSunset { get; set; } = false;
    public string DayPresetName { get; set; } = "Balanced Desktop";
    public string NightPresetName { get; set; } = "Night Warm";
    public string DayStartTime { get; set; } = "07:00";
    public string NightStartTime { get; set; } = "20:00";
    public double Latitude { get; set; } = 37.7749;
    public double Longitude { get; set; } = -122.4194;
    public int FadeDurationMinutes { get; set; } = 15;

    public ScheduleConfig Clamped() => new()
    {
        Enabled = Enabled,
        UseSunriseSunset = UseSunriseSunset,
        DayPresetName = string.IsNullOrWhiteSpace(DayPresetName) ? "Balanced Desktop" : DayPresetName.Trim(),
        NightPresetName = string.IsNullOrWhiteSpace(NightPresetName) ? "Night Warm" : NightPresetName.Trim(),
        DayStartTime = NormalizeTimeString(DayStartTime, "07:00"),
        NightStartTime = NormalizeTimeString(NightStartTime, "20:00"),
        Latitude = double.IsFinite(Latitude) ? Math.Clamp(Latitude, -89.0, 89.0) : 37.7749,
        Longitude = double.IsFinite(Longitude) ? Math.Clamp(Longitude, -180.0, 180.0) : -122.4194,
        FadeDurationMinutes = Math.Clamp(FadeDurationMinutes, 1, 60)
    };

    public static string NormalizeTimeString(string? input, string fallback)
    {
        if (TimeSpan.TryParse(input, out TimeSpan ts) && ts >= TimeSpan.Zero && ts < TimeSpan.FromDays(1))
        {
            return $"{ts.Hours:00}:{ts.Minutes:00}";
        }
        return fallback;
    }
}

public sealed class HotkeyBinding
{
    public bool Control { get; set; } = true;
    public bool Alt { get; set; } = true;
    public bool Shift { get; set; } = false;
    public bool Win { get; set; } = false;
    public Keys Key { get; set; } = Keys.None;

    public HotkeyBinding() { }

    public HotkeyBinding(bool ctrl, bool alt, bool shift, Keys key)
    {
        Control = ctrl;
        Alt = alt;
        Shift = shift;
        Key = key;
    }

    public uint ToWin32Modifiers()
    {
        uint mods = 0;
        if (Alt) mods |= 0x0001;
        if (Control) mods |= 0x0002;
        if (Shift) mods |= 0x0004;
        if (Win) mods |= 0x0008;
        return mods;
    }

    public bool IsValid => Key != Keys.None && (Control || Alt || Shift || Win);

    public HotkeyBinding Clone() => new()
    {
        Control = Control,
        Alt = Alt,
        Shift = Shift,
        Win = Win,
        Key = Key
    };

    public override string ToString()
    {
        if (Key == Keys.None)
        {
            return "(Disabled)";
        }

        var parts = new List<string>(4);
        if (Control) parts.Add("Ctrl");
        if (Alt) parts.Add("Alt");
        if (Shift) parts.Add("Shift");
        if (Win) parts.Add("Win");
        parts.Add(Key.ToString());
        return string.Join("+", parts);
    }
}

public sealed class HotkeyConfig
{
    public bool Enabled { get; set; } = true;
    public HotkeyBinding ToggleEffect { get; set; } = new(true, true, false, Keys.L);
    public HotkeyBinding CycleStarredPreset { get; set; } = new(true, true, false, Keys.P);
    public HotkeyBinding BrightnessUp { get; set; } = new(true, true, false, Keys.Up);
    public HotkeyBinding BrightnessDown { get; set; } = new(true, true, false, Keys.Down);
    public HotkeyBinding TempWarmer { get; set; } = new(true, true, false, Keys.Left);
    public HotkeyBinding TempCooler { get; set; } = new(true, true, false, Keys.Right);

    public HotkeyConfig Normalized() => new()
    {
        Enabled = Enabled,
        ToggleEffect = (ToggleEffect ?? new HotkeyBinding(true, true, false, Keys.L)).Clone(),
        CycleStarredPreset = (CycleStarredPreset ?? new HotkeyBinding(true, true, false, Keys.P)).Clone(),
        BrightnessUp = (BrightnessUp ?? new HotkeyBinding(true, true, false, Keys.Up)).Clone(),
        BrightnessDown = (BrightnessDown ?? new HotkeyBinding(true, true, false, Keys.Down)).Clone(),
        TempWarmer = (TempWarmer ?? new HotkeyBinding(true, true, false, Keys.Left)).Clone(),
        TempCooler = (TempCooler ?? new HotkeyBinding(true, true, false, Keys.Right)).Clone()
    };
}

public sealed class DisplayInfo
{
    public string DeviceName { get; init; } = string.Empty;
    public string FriendlyName { get; init; } = string.Empty;
    public bool IsPrimary { get; init; }
    public IntPtr HMonitor { get; init; }

    public override string ToString() => FriendlyName;
}
