namespace MusicManager
{
    /// <summary>The in-memory library. Changes are saved on a background thread; call from the UI thread.</summary>
    public class MusicLibrary
    {
        private readonly MusicDatabase database;
        private readonly List<MusicTrack> tracks;

        public IReadOnlyList<MusicTrack> Tracks => tracks;

        public MusicLibrary(MusicDatabase db)
        {
            database = db;
            tracks = db.GetAllTracks();
            SortTracks();
        }

        public async Task AddTracksAsync(IReadOnlyCollection<MusicTrack> newTracks)
        {
            var byPath = tracks.ToDictionary(t => t.FilePath);

            // A file that can't be opened right now keeps the details it already has.
            newTracks = newTracks.Where(t => !t.TagsUnavailable || !byPath.ContainsKey(t.FilePath)).ToList();
            await Task.Run(() => database.AddTracks(newTracks));

            // The last entry wins, so overlapping scan folders do not create duplicates.
            foreach (var track in newTracks)
            {
                byPath[track.FilePath] = track;
            }

            tracks.Clear();
            tracks.AddRange(byPath.Values);
            SortTracks();
        }

        public async Task RemoveTracksAsync(IReadOnlyCollection<MusicTrack> tracksToRemove)
        {
            var paths = tracksToRemove.Select(t => t.FilePath).ToHashSet();
            await Task.Run(() => database.RemoveTracks(paths));
            tracks.RemoveAll(t => paths.Contains(t.FilePath));
        }

        /// <summary>
        /// Finds tracks whose file is gone. Tracks on a drive or share that is not available right now
        /// are only counted, because their files probably still exist.
        /// </summary>
        public Task<(List<MusicTrack> Missing, int Unavailable)> FindMissingTracksAsync()
        {
            var snapshot = tracks.ToList();
            return Task.Run(() =>
            {
                var missing = new List<MusicTrack>();
                var unavailable = 0;
                var availableRoots = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

                foreach (var track in snapshot)
                {
                    var root = Path.GetPathRoot(track.FilePath) ?? string.Empty;
                    if (!availableRoots.TryGetValue(root, out var isAvailable))
                    {
                        availableRoots[root] = isAvailable = Directory.Exists(root);
                    }

                    if (!isAvailable)
                        unavailable++;
                    else if (!File.Exists(track.FilePath))
                        missing.Add(track);
                }

                return (missing, unavailable);
            });
        }

        public void UpdatePlayCount(string filePath)
        {
            database.UpdatePlayCount(filePath);
        }

        private void SortTracks()
        {
            var sorted = tracks
                .OrderBy(t => t.Artist, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(t => t.Album, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(t => t.DiscNumber)
                .ThenBy(t => t.TrackNumber)
                .ThenBy(t => t.Title, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            tracks.Clear();
            tracks.AddRange(sorted);
        }
    }
}
