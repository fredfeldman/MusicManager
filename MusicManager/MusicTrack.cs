namespace MusicManager
{
    public class MusicTrack
    {
        public string Title { get; set; } = string.Empty;
        public string Artist { get; set; } = string.Empty;
        public string Album { get; set; } = string.Empty;
        public string Genre { get; set; } = string.Empty;
        public string FilePath { get; set; } = string.Empty;
        public TimeSpan Duration { get; set; }
        public int Year { get; set; }
        public int TrackNumber { get; set; }
        public byte[]? AlbumArt { get; set; }

        /// <summary>The duration for display, or a dash while it is unknown.</summary>
        public string DurationText => Duration > TimeSpan.Zero ? FormatTime(Duration) : "–";

        public static string FormatTime(TimeSpan time) =>
            time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time:mm\\:ss}" : time.ToString(@"m\:ss");

        public override string ToString()
        {
            return $"{Artist} - {Title}";
        }
    }
}
