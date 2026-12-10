using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace LumaTray.Models;

public sealed class ColorPreset
{
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;

    [JsonIgnore]
    public bool IsBuiltIn { get; set; }

    public ColorSettings Settings { get; set; } = new();

    public ColorPreset Clone() => new()
    {
        Name = Name,
        Description = Description,
        IsBuiltIn = IsBuiltIn,
        Settings = Settings.Clone()
    };

    public static IReadOnlyList<ColorPreset> CreateBuiltInPresets() =>
    [
        new ColorPreset
        {
            Name = "Neutral (Default)",
            Description = "Unmodified native display color output.",
            IsBuiltIn = true,
            Settings = ColorSettings.Neutral()
        },
        new ColorPreset
        {
            Name = "Balanced Desktop",
            Description = "Crisp, comfortable all-day clarity with gentle warmth.",
            IsBuiltIn = true,
            Settings = new ColorSettings
            {
                Brightness = 0,
                Contrast = 102,
                Saturation = 104,
                Hue = 0,
                Gamma = 1.00,
                ColorTemperature = 6400
            }
        },
        new ColorPreset
        {
            Name = "Gaming",
            Description = "Lifted shadows, sharper contrast, and richer target separation.",
            IsBuiltIn = true,
            Settings = new ColorSettings
            {
                Brightness = 4,
                Contrast = 112,
                Saturation = 122,
                Hue = 0,
                Gamma = 1.12,
                ColorTemperature = 6700
            }
        },
        new ColorPreset
        {
            Name = "Visibility",
            Description = "Boosted contrast and gamma lift for dark scenes and bright rooms.",
            IsBuiltIn = true,
            Settings = new ColorSettings
            {
                Brightness = 8,
                Contrast = 118,
                Saturation = 95,
                Hue = 0,
                Gamma = 1.22,
                ColorTemperature = 6500
            }
        },
        new ColorPreset
        {
            Name = "Vibrant Color",
            Description = "Punchy, vivid saturation for media without clipping highlights.",
            IsBuiltIn = true,
            Settings = new ColorSettings
            {
                Brightness = 2,
                Contrast = 108,
                Saturation = 138,
                Hue = 0,
                Gamma = 1.02,
                ColorTemperature = 6600
            }
        }
    ];
}

public sealed class PresetExportEnvelope
{
    public string App { get; set; } = "LumaTray";
    public int SchemaVersion { get; set; } = 1;
    public DateTime ExportedUtc { get; set; } = DateTime.UtcNow;
    public List<ColorPreset> Presets { get; set; } = [];
}
