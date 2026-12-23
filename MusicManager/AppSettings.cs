using System.Text.Json;

namespace MusicManager
{
    public class AppSettings
    {
        private static readonly string SettingsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "MusicManager",
            "settings.json");

        public string DefaultMusicFolder { get; set; } = string.Empty;
        public int DefaultVolume { get; set; } = 50;
        public bool RememberLastPosition { get; set; } = true;
        public string RenamePattern { get; set; } = RenamePlanner.DefaultPattern;
        public string? LastTrackPath { get; set; }
        public double LastPositionSeconds { get; set; }

        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    var json = File.ReadAllText(SettingsPath);
                    var settings = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
                    settings.DefaultMusicFolder ??= string.Empty;
                    settings.RenamePattern ??= RenamePlanner.DefaultPattern;
                    settings.DefaultVolume = Math.Clamp(settings.DefaultVolume, 0, 100);
                    return settings;
                }
            }
            catch
            {
                // If loading fails, return default settings
            }
            
            return new AppSettings();
        }

        public void Save()
        {
            try
            {
                var directory = Path.GetDirectoryName(SettingsPath);
                if (directory != null && !Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                var json = JsonSerializer.Serialize(this, new JsonSerializerOptions 
                { 
                    WriteIndented = true 
                });
                File.WriteAllText(SettingsPath, json);
            }
            catch (Exception ex)
            {
                throw new Exception($"Failed to save settings: {ex.Message}", ex);
            }
        }
    }
}
