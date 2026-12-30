using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace licinm.Services;

public sealed class AppSettings
{
    public string? LastDeviceId { get; set; }
    public string? LastDeviceName { get; set; }
    public bool AutoTakeOverOnStartup { get; set; }
    public bool StartWithWindows { get; set; }
    public bool CloseToTray { get; set; } = true;
    public bool AutoRepairSilence { get; set; }
    public bool PeriodicUpdateCheck { get; set; } = true;
    public bool AutoUpdate { get; set; }
    public DateTimeOffset? LastUpdateCheckUtc { get; set; }

    [JsonIgnore]
    public bool IsNewProfile { get; set; }
}

public static class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string DirectoryPath { get; } = Storage.Prepare(string.Empty);
    public static string FilePath => Path.Combine(DirectoryPath, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath, Encoding.UTF8), JsonOptions) ?? new AppSettings();
            return new AppSettings { IsNewProfile = true };
        }
        catch (Exception ex)
        {
            Log.Write("Settings load failed, using defaults: " + ex.Message);
        }
        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions), new UTF8Encoding(false));
            File.Move(temp, FilePath, true);
        }
        catch (Exception ex)
        {
            Log.Write("Settings save failed: " + ex.Message);
        }
    }
}
