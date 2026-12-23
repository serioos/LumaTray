using System;
using System.Collections.Generic;

namespace LumaTray.Models;

public sealed class AppConfig
{
    public const string AllDisplaysTarget = "ALL";

    public bool EffectEnabled { get; set; } = true;
    public bool StartMinimized { get; set; } = false;
    public string? ActivePresetName { get; set; } = "Neutral (Default)";
    public ColorSettings CurrentSettings { get; set; } = ColorSettings.Neutral();

    // Per-display targeting & sync
    public string SelectedDisplayId { get; set; } = AllDisplaysTarget;
    public Dictionary<string, ColorSettings> PerDisplaySettings { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // UI polish & tray behavior
    public bool SmoothFadeEnabled { get; set; } = true;
    public int SmoothFadeMs { get; set; } = 150;
    public bool TrayWheelBrightnessEnabled { get; set; } = true;
    public bool AdvancedDrawerExpanded { get; set; } = false;

    // Starred built-in preset names (custom presets store IsStarred directly)
    public List<string> StarredBuiltInPresets { get; set; } =
    [
        "Balanced Desktop",
        "Gaming",
        "Vibrant Color",
        "Night Warm"
    ];

    // Automation
    public bool AutoProfilesEnabled { get; set; } = false;
    public List<AppProfileRule> AppProfiles { get; set; } = [];
    public ScheduleConfig Schedule { get; set; } = new();
    public HotkeyConfig Hotkeys { get; set; } = new();
}
