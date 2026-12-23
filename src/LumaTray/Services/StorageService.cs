using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using LumaTray.Models;

namespace LumaTray.Services;

public sealed class StorageService
{
    public const int MaxPresetNameLength = 48;
    public const int MaxPresetDescriptionLength = 120;

    private static readonly string[] ColorSettingsKeys =
    [
        nameof(ColorSettings.Brightness),
        nameof(ColorSettings.Contrast),
        nameof(ColorSettings.Saturation),
        nameof(ColorSettings.Hue),
        nameof(ColorSettings.Gamma),
        nameof(ColorSettings.ColorTemperature),
        nameof(ColorSettings.Tint),
        nameof(ColorSettings.RedGain),
        nameof(ColorSettings.GreenGain),
        nameof(ColorSettings.BlueGain),
        nameof(ColorSettings.BlackLevel),
        nameof(ColorSettings.Vibrance),
        nameof(ColorSettings.Grayscale),
        nameof(ColorSettings.ColorVisionMode)
    ];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public string DataDirectory { get; }
    private string ConfigPath => Path.Combine(DataDirectory, "settings.json");
    private string PresetsPath => Path.Combine(DataDirectory, "presets.json");

    public StorageService()
    {
        DataDirectory = ResolvePortableDataDirectory();
    }

    private static string ResolvePortableDataDirectory()
    {
        string portableDir = Path.Combine(AppContext.BaseDirectory, "data");
        if (TryEnsureWritableDirectory(portableDir))
        {
            return portableDir;
        }

        string localAppDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LumaTray");
        if (TryEnsureWritableDirectory(localAppDataDir))
        {
            return localAppDataDir;
        }

        string tempDir = Path.Combine(Path.GetTempPath(), "LumaTray");
        TryEnsureWritableDirectory(tempDir);
        return tempDir;
    }

    private static bool TryEnsureWritableDirectory(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            string probe = Path.Combine(path, $".write_test_{Guid.NewGuid():N}");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public AppConfig LoadConfig()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                string json = File.ReadAllText(ConfigPath);
                AppConfig? config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                if (config is not null)
                {
                    config.CurrentSettings = (config.CurrentSettings ?? ColorSettings.Neutral()).Clamped();
                    config.SelectedDisplayId = string.IsNullOrWhiteSpace(config.SelectedDisplayId)
                        ? AppConfig.AllDisplaysTarget
                        : config.SelectedDisplayId.Trim();
                    config.SmoothFadeMs = Math.Clamp(config.SmoothFadeMs <= 0 ? 150 : config.SmoothFadeMs, 50, 1000);

                    var cleanPerDisplay = new Dictionary<string, ColorSettings>(StringComparer.OrdinalIgnoreCase);
                    if (config.PerDisplaySettings is not null)
                    {
                        foreach (KeyValuePair<string, ColorSettings> kvp in config.PerDisplaySettings)
                        {
                            if (!string.IsNullOrWhiteSpace(kvp.Key) && kvp.Value is not null)
                            {
                                cleanPerDisplay[kvp.Key.Trim()] = kvp.Value.Clamped();
                            }
                        }
                    }
                    config.PerDisplaySettings = cleanPerDisplay;

                    config.StarredBuiltInPresets = (config.StarredBuiltInPresets ?? [])
                        .Where(s => !string.IsNullOrWhiteSpace(s))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();

                    var seenProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var cleanProfiles = new List<AppProfileRule>();
                    foreach (AppProfileRule? r in config.AppProfiles ?? [])
                    {
                        if (r is null || string.IsNullOrWhiteSpace(r.ProcessName))
                        {
                            continue;
                        }

                        string cleanExe = Path.GetFileName(r.ProcessName.Trim());
                        if (string.IsNullOrWhiteSpace(cleanExe) || !seenProcesses.Add(cleanExe))
                        {
                            continue;
                        }

                        AppProfileAction validAction = Enum.IsDefined(typeof(AppProfileAction), r.Action)
                            ? r.Action
                            : AppProfileAction.ApplyPreset;

                        cleanProfiles.Add(new AppProfileRule
                        {
                            ProcessName = cleanExe,
                            Action = validAction,
                            PresetName = string.IsNullOrWhiteSpace(r.PresetName) ? null : r.PresetName.Trim(),
                            Enabled = r.Enabled
                        });
                    }
                    config.AppProfiles = cleanProfiles;

                    config.Schedule = (config.Schedule ?? new ScheduleConfig()).Clamped();
                    config.Hotkeys = (config.Hotkeys ?? new HotkeyConfig()).Normalized();
                    return config;
                }
            }
        }
        catch
        {
            // Fall through to default config if file is corrupt
        }

        return new AppConfig();
    }

    public bool SaveConfig(AppConfig config)
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            string json = JsonSerializer.Serialize(config, JsonOptions);
            WriteAllTextAtomic(ConfigPath, json);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public List<ColorPreset> LoadCustomPresets()
    {
        try
        {
            if (File.Exists(PresetsPath))
            {
                string json = File.ReadAllText(PresetsPath);
                List<ColorPreset>? loaded = JsonSerializer.Deserialize<List<ColorPreset>>(json, JsonOptions);
                if (loaded is not null)
                {
                    return SanitizeCustomPresets(loaded);
                }
            }
        }
        catch
        {
            // Fall through to empty list
        }

        return [];
    }

    public List<ColorPreset> SaveCustomPresets(IEnumerable<ColorPreset> customPresets)
    {
        Directory.CreateDirectory(DataDirectory);
        List<ColorPreset> sanitized = SanitizeCustomPresets(customPresets);
        string json = JsonSerializer.Serialize(sanitized, JsonOptions);
        WriteAllTextAtomic(PresetsPath, json);
        return sanitized;
    }

    public void ExportPresetsToFile(string filePath, IEnumerable<ColorPreset> presets)
    {
        var envelope = new PresetExportEnvelope
        {
            App = "LumaTray",
            SchemaVersion = 2,
            ExportedUtc = DateTime.UtcNow,
            Presets = presets.Select(p =>
            {
                var copy = p.Clone();
                copy.IsBuiltIn = false;
                copy.Settings = copy.Settings.Clamped();
                return copy;
            }).ToList()
        };

        string json = JsonSerializer.Serialize(envelope, JsonOptions);
        WriteAllTextAtomic(filePath, json);
    }

    public List<ColorPreset> ImportPresetsFromFile(string filePath)
    {
        string json = File.ReadAllText(filePath);
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        var imported = new List<ColorPreset>();

        if (root.ValueKind == JsonValueKind.Array)
        {
            List<ColorPreset>? list = root.Deserialize<List<ColorPreset>>(JsonOptions);
            if (list is not null)
            {
                imported.AddRange(list);
            }
        }
        else if (root.ValueKind == JsonValueKind.Object)
        {
            if (HasPropertyIgnoreCase(root, nameof(PresetExportEnvelope.Presets)))
            {
                PresetExportEnvelope? envelope = root.Deserialize<PresetExportEnvelope>(JsonOptions);
                if (envelope?.Presets is not null)
                {
                    imported.AddRange(envelope.Presets);
                }
            }
            else if (HasPropertyIgnoreCase(root, nameof(ColorPreset.Settings)))
            {
                ColorPreset? single = root.Deserialize<ColorPreset>(JsonOptions);
                if (single is not null)
                {
                    imported.Add(single);
                }
            }
            else if (HasAnyColorSettingsProperty(root))
            {
                ColorSettings? raw = root.Deserialize<ColorSettings>(JsonOptions);
                if (raw is not null)
                {
                    imported.Add(new ColorPreset
                    {
                        Name = Path.GetFileNameWithoutExtension(filePath),
                        Description = "Imported preset",
                        Settings = raw
                    });
                }
            }
        }

        return SanitizeCustomPresets(imported);
    }

    private static bool HasPropertyIgnoreCase(JsonElement obj, string propertyName)
    {
        foreach (JsonProperty prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasAnyColorSettingsProperty(JsonElement obj)
    {
        foreach (JsonProperty prop in obj.EnumerateObject())
        {
            foreach (string key in ColorSettingsKeys)
            {
                if (string.Equals(prop.Name, key, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static void WriteAllTextAtomic(string targetPath, string content)
    {
        string? directory = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string tempPath = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tempPath, content);

            const int maxAttempts = 3;
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    File.Move(tempPath, targetPath, overwrite: true);
                    break;
                }
                catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException) && attempt < maxAttempts)
                {
                    Thread.Sleep(25 * attempt);
                }
            }
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
                // Ignore cleanup error
            }
            throw;
        }
    }

    private static List<ColorPreset> SanitizeCustomPresets(IEnumerable<ColorPreset> presets)
    {
        var result = new List<ColorPreset>();
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (ColorPreset preset in presets)
        {
            if (preset is null || string.IsNullOrWhiteSpace(preset.Name))
            {
                continue;
            }

            string cleanName = preset.Name.Trim();
            if (cleanName.Length > MaxPresetNameLength)
            {
                cleanName = cleanName[..MaxPresetNameLength].TrimEnd();
            }

            if (string.IsNullOrWhiteSpace(cleanName) || !seenNames.Add(cleanName))
            {
                continue;
            }

            string cleanDesc = preset.Description?.Trim() ?? string.Empty;
            if (cleanDesc.Length > MaxPresetDescriptionLength)
            {
                cleanDesc = cleanDesc[..MaxPresetDescriptionLength].TrimEnd();
            }

            result.Add(new ColorPreset
            {
                Name = cleanName,
                Description = cleanDesc,
                IsStarred = preset.IsStarred,
                IsBuiltIn = false,
                Settings = (preset.Settings ?? ColorSettings.Neutral()).Clamped()
            });
        }

        return result;
    }
}
