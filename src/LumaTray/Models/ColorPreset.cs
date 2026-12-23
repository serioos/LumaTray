using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace LumaTray.Models;

public sealed class ColorPreset
{
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool IsStarred { get; set; } = true;

    [JsonIgnore]
    public bool IsBuiltIn { get; set; }

    public ColorSettings Settings { get; set; } = new();

    public ColorPreset Clone() => new()
    {
        Name = Name,
        Description = Description,
        IsStarred = IsStarred,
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
            IsStarred = false,
            Settings = ColorSettings.Neutral()
        },
        new ColorPreset
        {
            Name = "Balanced Desktop",
            Description = "Crisp, comfortable all-day clarity with gentle warmth.",
            IsBuiltIn = true,
            IsStarred = true,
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
            IsStarred = true,
            Settings = new ColorSettings
            {
                Brightness = 4,
                Contrast = 112,
                Saturation = 115,
                Vibrance = 20,
                BlackLevel = 5,
                Hue = 0,
                Gamma = 1.12,
                ColorTemperature = 6700
            }
        },
        new ColorPreset
        {
            Name = "Visibility",
            Description = "Boosted contrast and shadow lift for dark scenes and bright rooms.",
            IsBuiltIn = true,
            IsStarred = false,
            Settings = new ColorSettings
            {
                Brightness = 8,
                Contrast = 118,
                Saturation = 95,
                BlackLevel = 8,
                Hue = 0,
                Gamma = 1.22,
                ColorTemperature = 6500
            }
        },
        new ColorPreset
        {
            Name = "Vibrant Color",
            Description = "Punchy, vivid vibrance for media while protecting skin tones.",
            IsBuiltIn = true,
            IsStarred = true,
            Settings = new ColorSettings
            {
                Brightness = 2,
                Contrast = 108,
                Saturation = 112,
                Vibrance = 38,
                Hue = 0,
                Gamma = 1.02,
                ColorTemperature = 6600
            }
        },
        new ColorPreset
        {
            Name = "Night Warm",
            Description = "Relaxed warm amber tone with softer contrast for evening use.",
            IsBuiltIn = true,
            IsStarred = true,
            Settings = new ColorSettings
            {
                Brightness = -6,
                Contrast = 96,
                Saturation = 94,
                Hue = 0,
                Gamma = 0.96,
                ColorTemperature = 4200
            }
        },
        new ColorPreset
        {
            Name = "Reading (Mono)",
            Description = "Distraction-free warm grayscale tuned for long reading sessions.",
            IsBuiltIn = true,
            IsStarred = false,
            Settings = new ColorSettings
            {
                Brightness = -2,
                Contrast = 104,
                Saturation = 100,
                Grayscale = 100,
                Hue = 0,
                Gamma = 1.00,
                ColorTemperature = 5400
            }
        }
    ];
}

public sealed class PresetExportEnvelope
{
    public string App { get; set; } = "LumaTray";
    public int SchemaVersion { get; set; } = 2;
    public DateTime ExportedUtc { get; set; } = DateTime.UtcNow;
    public List<ColorPreset> Presets { get; set; } = [];
}
