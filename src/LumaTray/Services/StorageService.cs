using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using LumaTray.Models;

namespace LumaTray.Services;

public sealed class StorageService
{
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

        // Fallback only if launched from a read-only directory (e.g., Program Files)
        string fallbackDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LumaTray");
        Directory.CreateDirectory(fallbackDir);
        return fallbackDir;
    }

    private static bool TryEnsureWritableDirectory(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            string probe = Path.Combine(path, ".write_test");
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

    public void SaveConfig(AppConfig config)
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            string json = JsonSerializer.Serialize(config, JsonOptions);
            File.WriteAllText(ConfigPath, json);
        }
        catch
        {
            // Ignore transient IO failures during exit/sleep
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

    public void SaveCustomPresets(IEnumerable<ColorPreset> customPresets)
    {
        Directory.CreateDirectory(DataDirectory);
        List<ColorPreset> sanitized = SanitizeCustomPresets(customPresets);
        string json = JsonSerializer.Serialize(sanitized, JsonOptions);
        File.WriteAllText(PresetsPath, json);
    }

    public void ExportPresetsToFile(string filePath, IEnumerable<ColorPreset> presets)
    {
        var envelope = new PresetExportEnvelope
        {
            App = "LumaTray",
            SchemaVersion = 1,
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
        File.WriteAllText(filePath, json);
    }

    public List<ColorPreset> ImportPresetsFromFile(string filePath)
    {
        string json = File.ReadAllText(filePath);
        using JsonDocument doc = JsonDocument.Parse(json);

        var imported = new List<ColorPreset>();

        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            List<ColorPreset>? list = JsonSerializer.Deserialize<List<ColorPreset>>(json, JsonOptions);
            if (list is not null)
            {
                imported.AddRange(list);
            }
        }
        else if (doc.RootElement.ValueKind == JsonValueKind.Object)
        {
            if (doc.RootElement.TryGetProperty("Presets", out _) ||
                doc.RootElement.TryGetProperty("presets", out _))
            {
                PresetExportEnvelope? envelope = JsonSerializer.Deserialize<PresetExportEnvelope>(json, JsonOptions);
                if (envelope?.Presets is not null)
                {
                    imported.AddRange(envelope.Presets);
                }
            }
            else if (doc.RootElement.TryGetProperty("Settings", out _) ||
                     doc.RootElement.TryGetProperty("settings", out _))
            {
                ColorPreset? single = JsonSerializer.Deserialize<ColorPreset>(json, JsonOptions);
                if (single is not null)
                {
                    imported.Add(single);
                }
            }
            else
            {
                // Allow importing a raw ColorSettings JSON file as a preset named after the file
                ColorSettings? raw = JsonSerializer.Deserialize<ColorSettings>(json, JsonOptions);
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
            if (!seenNames.Add(cleanName))
            {
                continue;
            }

            result.Add(new ColorPreset
            {
                Name = cleanName,
                Description = preset.Description?.Trim() ?? string.Empty,
                IsBuiltIn = false,
                Settings = (preset.Settings ?? ColorSettings.Neutral()).Clamped()
            });
        }

        return result;
    }
}
