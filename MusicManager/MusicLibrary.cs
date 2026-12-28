using System.Diagnostics;

namespace MusicManager
{
    /// <summary>How many files were renamed, and why the others were not.</summary>
    public record RenameResult(int Done, IReadOnlyList<string> Failures);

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

        public List<RenamedFile> GetLastRename() => database.GetLastRename();

        /// <summary>Renames the files on disk. Cancelling stops between files and keeps what was done.</summary>
        public async Task<RenameResult> RenameTracksAsync(IReadOnlyList<RenameItem> items,
            IProgress<int> progress, CancellationToken cancellationToken)
        {
            // Copied here, because the tracks belong to the UI thread.
            var moves = items.Select(i => (From: i.Track.FilePath, To: i.NewPath)).ToList();
            var batchId = await Task.Run(database.GetNextRenameBatch);
            return await MoveFilesAsync(moves, i => database.RenameFile(batchId, moves[i].From, moves[i].To),
                progress, cancellationToken);
        }

        /// <summary>Gives files their previous names back. Files that could not be restored can be tried again.</summary>
        public Task<RenameResult> UndoRenameAsync(IReadOnlyList<RenamedFile> files,
            IProgress<int> progress, CancellationToken cancellationToken)
        {
            var moves = files.Select(f => (From: f.NewPath, To: f.OldPath)).ToList();
            return MoveFilesAsync(moves, i =>
            {
                // Without this, a deleted file would block undoing anything before it. A missing folder may
                // only be a disconnected drive, so that is kept.
                if (!File.Exists(moves[i].From) && Directory.Exists(Path.GetDirectoryName(moves[i].From)))
                {
                    database.ForgetRename(files[i]);
                    throw new FileNotFoundException("The file is no longer there.");
                }

                database.UndoRename(files[i]);
            }, progress, cancellationToken);
        }

        private async Task<RenameResult> MoveFilesAsync(List<(string From, string To)> moves, Action<int> move,
            IProgress<int> progress, CancellationToken cancellationToken)
        {
            var newPaths = new Dictionary<string, string>();
            var failures = new List<string>();

            await Task.Run(() =>
            {
                var sinceReport = Stopwatch.StartNew();
                for (var i = 0; i < moves.Count && !cancellationToken.IsCancellationRequested; i++)
                {
                    try
                    {
                        move(i);
                        newPaths[moves[i].From] = moves[i].To;
                    }
                    catch (Exception ex)
                    {
                        failures.Add($"{Path.GetFileName(moves[i].From)}: {ex.Message}");
                    }

                    if (sinceReport.ElapsedMilliseconds >= 100)
                    {
                        progress.Report(i + 1);
                        sinceReport.Restart();
                    }
                }
            });

            foreach (var track in tracks)
            {
                if (newPaths.TryGetValue(track.FilePath, out var newPath)) track.FilePath = newPath;
            }

            return new RenameResult(newPaths.Count, failures);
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
