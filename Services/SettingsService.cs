using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Clicky.Services;

public sealed class SettingsService
{
    private static readonly string SettingsDirectory =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Clicky");

    private static readonly string SettingsFilePath =
        Path.Combine(SettingsDirectory, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private ClickySettings _current = new();

    public ClickySettings Current => _current;

    public bool HasValidConfiguration =>
        !string.IsNullOrWhiteSpace(_current.BedrockAbskKey)
        && !string.IsNullOrWhiteSpace(_current.BedrockRegion);

    public void Load()
    {
        if (!File.Exists(SettingsFilePath))
        {
            _current = new ClickySettings();
            return;
        }

        try
        {
            var json = File.ReadAllText(SettingsFilePath);
            _current = JsonSerializer.Deserialize<ClickySettings>(json, JsonOptions) ?? new ClickySettings();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Settings] Failed to load: {ex.Message}");
            _current = new ClickySettings();
        }
    }

    public void Save(ClickySettings settings)
    {
        _current = settings;

        try
        {
            Directory.CreateDirectory(SettingsDirectory);
            var json = JsonSerializer.Serialize(_current, JsonOptions);
            File.WriteAllText(SettingsFilePath, json);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Settings] Failed to save: {ex.Message}");
        }
    }
}

public sealed class ClickySettings
{
    public string BedrockAbskKey { get; set; } = "";
    public string BedrockRegion { get; set; } = "ap-south-1";
}
