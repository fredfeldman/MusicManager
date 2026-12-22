using System.Diagnostics;

namespace MusicManager
{
    public static class MusicScanner
    {
        private static readonly HashSet<string> SupportedExtensions =
            new(StringComparer.OrdinalIgnoreCase) { ".mp3", ".wav", ".wma", ".m4a", ".aac" };

        private static readonly EnumerationOptions ScanOptions = new()
        {
            RecurseSubdirectories = true,
            // One protected subfolder must not abort the whole scan.
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.None
        };

        /// <summary>Finds the music files below a folder. Safe to call on a background thread.</summary>
        public static List<MusicTrack> ScanFolder(string folderPath, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
        {
            var tracks = new List<MusicTrack>();
            var sinceReport = Stopwatch.StartNew();

            foreach (var file in Directory.EnumerateFiles(folderPath, "*", ScanOptions))
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!SupportedExtensions.Contains(Path.GetExtension(file)))
                    continue;

                tracks.Add(CreateTrack(file));

                if (sinceReport.ElapsedMilliseconds >= 100)
                {
                    progress?.Report($"Scanning... {tracks.Count:N0} tracks found");
                    sinceReport.Restart();
                }
            }

            return tracks;
        }

        /// <summary>Creates a track from its file name, which may use the "Artist - Title" format.</summary>
        public static MusicTrack CreateTrack(string filePath)
        {
            // In a full implementation, you'd use TagLib# or similar to read ID3 tags
            var fileName = Path.GetFileNameWithoutExtension(filePath);

            var track = new MusicTrack
            {
                FilePath = filePath,
                Title = fileName,
                Artist = "Unknown Artist",
                Album = "Unknown Album",
                Genre = "Unknown"
            };

            var parts = fileName.Split(" - ", 2);
            if (parts.Length == 2)
            {
                track.Artist = parts[0].Trim();
                track.Title = parts[1].Trim();
            }

            return track;
        }
    }
}
