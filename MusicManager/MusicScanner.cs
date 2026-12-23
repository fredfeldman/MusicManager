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

                tracks.Add(TrackIdentifier.Identify(file, folderPath));

                if (sinceReport.ElapsedMilliseconds >= 100)
                {
                    progress?.Report($"Scanning... {tracks.Count:N0} tracks found");
                    sinceReport.Restart();
                }
            }

            return tracks;
        }

        /// <summary>Reads the details of known tracks again. Files that are gone are left out.</summary>
        public static List<MusicTrack> IdentifyTracks(IReadOnlyCollection<string> filePaths, IReadOnlyCollection<string> libraryRoots,
            IProgress<string>? progress = null, CancellationToken cancellationToken = default)
        {
            var tracks = new List<MusicTrack>();
            var sinceReport = Stopwatch.StartNew();
            var done = 0;

            foreach (var file in filePaths)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (File.Exists(file))
                {
                    // The outermost folder leaves the most artist and album folders to work with.
                    var root = libraryRoots.Where(r => IsInside(file, r)).MinBy(r => r.Length);
                    tracks.Add(TrackIdentifier.Identify(file, root));
                }

                done++;
                if (sinceReport.ElapsedMilliseconds >= 100)
                {
                    progress?.Report($"Identifying... {done:N0} of {filePaths.Count:N0} tracks");
                    sinceReport.Restart();
                }
            }

            return tracks;
        }

        private static bool IsInside(string file, string folder) =>
            file.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            file.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && Path.EndsInDirectorySeparator(folder);
    }
}
