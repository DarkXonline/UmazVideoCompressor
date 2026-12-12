using System.Text.Json;

namespace UmazVideoCompressor;

internal sealed class AppSettings
{
    public decimal TargetValue { get; set; } = 10m;
    public string Unit { get; set; } = "MB";
    public EncoderKind Encoder { get; set; } = EncoderKind.Cpu;
    public Codec Codec { get; set; } = Codec.H264;
    public bool AutoDownscale { get; set; } = true;

    private static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "UmazVideoCompressor",
        "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json);
                if (loaded is not null)
                {
                    if (loaded.TargetValue < 0.1m || loaded.TargetValue > 100000m)
                        loaded.TargetValue = 10m;
                    if (loaded.Unit != "MB" && loaded.Unit != "GB")
                        loaded.Unit = "MB";
                    return loaded;
                }
            }
        }
        catch
        {
            // Ignore any load errors and fall back to defaults
        }

        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(SettingsPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(SettingsPath, json);
        }
        catch
        {
            // Ignore save errors
        }
    }
}
