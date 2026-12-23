namespace MusicManager
{
    public class MusicTrack
    {
        public const string UnknownArtist = "Unknown Artist";
        public const string UnknownAlbum = "Unknown Album";
        public const string UnknownGenre = "Unknown";

        public string Title { get; set; } = string.Empty;
        public string Artist { get; set; } = string.Empty;
        public string AlbumArtist { get; set; } = string.Empty;
        public string Album { get; set; } = string.Empty;
        public string Genre { get; set; } = string.Empty;
        public string FilePath { get; set; } = string.Empty;
        public TimeSpan Duration { get; set; }
        public int Year { get; set; }
        public int TrackNumber { get; set; }
        public int DiscNumber { get; set; }
        public byte[]? AlbumArt { get; set; }

        /// <summary>Where the details came from. Empty for tracks saved before tags were read.</summary>
        public string DetailsSource { get; set; } = string.Empty;

        /// <summary>The file could not be opened just now, so known details should not be replaced. Not saved.</summary>
        public bool TagsUnavailable { get; set; }

        public string YearText => Year > 0 ? Year.ToString() : string.Empty;
        public string TrackNumberText => TrackNumber > 0 ? TrackNumber.ToString() : string.Empty;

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
