using System.Text;
using System.Text.RegularExpressions;

namespace MusicManager
{
    public enum RenameState { Change, NoChange, Problem }

    /// <summary>What a rename would do to one file.</summary>
    public record RenameItem(MusicTrack Track, string CurrentName, string NewName, string Folder, RenameState State, string Status,
        bool LosesDetails = false)
    {
        public string Source => Track.DetailsSource;
        public string NewPath => Folder + NewName;
    }

    /// <summary>
    /// Works out new file names from track details. This only makes suggestions: the files are renamed
    /// by <see cref="MusicLibrary.RenameTracksAsync"/>.
    /// </summary>
    public partial class RenamePlanner(IReadOnlyList<MusicTrack> tracks, IEnumerable<MusicTrack> library)
    {
        public const string DefaultPattern = "{artist} - {title}";

        public const string FileNotFound = "File not found";

        private const int MaxNameLength = 255;
        private const int MaxPathLength = 259;

        private static readonly Dictionary<string, (string Description, Func<MusicTrack, string> Value)> Fields =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["title"] = ("title", t => t.Title),
                ["artist"] = ("artist", t => Known(t.Artist, MusicTrack.UnknownArtist)),
                ["albumartist"] = ("album artist", t => t.AlbumArtist.Length > 0 ? t.AlbumArtist : Known(t.Artist, MusicTrack.UnknownArtist)),
                ["album"] = ("album", t => Known(t.Album, MusicTrack.UnknownAlbum)),
                ["genre"] = ("genre", t => Known(t.Genre, MusicTrack.UnknownGenre)),
                ["year"] = ("year", t => t.Year > 0 ? t.Year.ToString() : string.Empty),
                ["track"] = ("track number", t => t.TrackNumber > 0 ? t.TrackNumber.ToString("00") : string.Empty),
                ["disc"] = ("disc number", t => t.DiscNumber > 0 ? t.DiscNumber.ToString() : string.Empty)
            };

        // Includes tracks whose file is missing, because two tracks can't have the same path.
        private readonly HashSet<string> libraryPaths =
            library.Select(t => t.FilePath).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // The names in each folder, read once so that editing the pattern stays fast.
        private readonly Dictionary<string, HashSet<string>?> folderContents = new(StringComparer.OrdinalIgnoreCase);

        public static string FieldList => string.Join("  ", Fields.Keys.Select(name => $"{{{name}}}"));

        /// <summary>Returns what is wrong with a pattern, or null if it can be used.</summary>
        public static string? Validate(string pattern)
        {
            var fields = Field().Matches(pattern);
            var unknown = fields.FirstOrDefault(m => !Fields.ContainsKey(m.Groups[1].Value));
            if (unknown != null) return $"{unknown.Value} is not a known field.";

            var text = Field().Replace(pattern, string.Empty);
            if (text.Contains('{') || text.Contains('}')) return "A { or } is missing its other half.";
            if (fields.Count == 0) return "Use at least one field, such as {title}.";
            if (text.Contains('\\') || text.Contains('/')) return "Folders can't be used in the pattern, only file names.";
            var invalid = text.IndexOfAny(Path.GetInvalidFileNameChars());
            return invalid >= 0 ? $"File names can't contain {text[invalid]}" : null;
        }

        /// <summary>Plans every track. Reads folder listings, so call it on a background thread, one call at a time.</summary>
        public List<RenameItem> Plan(string pattern, CancellationToken cancellationToken = default)
        {
            if (Validate(pattern) is { } error) throw new ArgumentException(error, nameof(pattern));

            var items = new List<RenameItem>(tracks.Count);
            foreach (var track in tracks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                items.Add(PlanTrack(track, pattern));
            }

            // Two files can't both get the same name.
            var clashes = items.Where(i => i.State == RenameState.Change)
                .GroupBy(i => i.NewPath, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .SelectMany(g => g)
                .ToHashSet(ReferenceEqualityComparer.Instance);
            return items.ConvertAll(i => clashes.Contains(i)
                ? i with { State = RenameState.Problem, Status = "Same name as another track" }
                : i);
        }

        private RenameItem PlanTrack(MusicTrack track, string pattern)
        {
            var currentName = Path.GetFileName(track.FilePath);
            // Kept exactly as it was scanned, so that the next scan recognizes the renamed file.
            var folder = track.FilePath[..^currentName.Length];

            var existing = GetFolderContents(folder);
            if (existing == null || !existing.Contains(currentName))
                return Item(string.Empty, RenameState.Problem, FileNotFound);

            var missing = new List<string>();
            var stem = Field().Replace(pattern, match =>
            {
                var (description, value) = Fields[match.Groups[1].Value];
                var text = MakeSafe(value(track));
                if (text.Length == 0) missing.Add(description);
                return text;
            });
            if (missing.Count > 0)
                return Item(string.Empty, RenameState.Problem, $"No {string.Join(", ", missing.Distinct())}");

            stem = Spaces().Replace(stem, " ").Trim();
            if (ReservedName().IsMatch(stem)) stem = "_" + stem;

            var extension = Path.GetExtension(currentName);
            if (extension.Length == 0) stem = stem.TrimEnd('.', ' ');
            var newName = stem + extension;

            if (newName == currentName)
                return Item(newName, RenameState.NoChange, "Already named this way");
            if (newName.Length > MaxNameLength || folder.Length + newName.Length > MaxPathLength)
                return Item(newName, RenameState.Problem, "Name is too long");
            // Changing only upper and lower case is fine: the existing file is this one.
            if (!newName.Equals(currentName, StringComparison.OrdinalIgnoreCase) &&
                (existing.Contains(newName) || libraryPaths.Contains(folder + newName)))
                return Item(newName, RenameState.Problem, "Name is already in use");
            if (TrackIdentifier.WouldLoseDetails(track, folder + newName))
                return Item(newName, RenameState.Change, "Would lose some details") with { LosesDetails = true };
            return Item(newName, RenameState.Change, "Would be renamed");

            RenameItem Item(string name, RenameState state, string status) =>
                new(track, currentName, name, folder, state, status);
        }

        private HashSet<string>? GetFolderContents(string folder)
        {
            if (folderContents.TryGetValue(folder, out var names)) return names;

            try
            {
                names = Directory.EnumerateFileSystemEntries(folder).Select(p => Path.GetFileName(p))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                names = null;
            }

            return folderContents[folder] = names;
        }

        /// <summary>Replaces the characters Windows does not allow in file names.</summary>
        private static string MakeSafe(string value)
        {
            var result = new StringBuilder(value.Length);
            foreach (var c in value)
            {
                switch (c)
                {
                    case '/' or '\\' or '|': result.Append('-'); break;
                    case ':': result.Append(" -"); break;
                    case '"': result.Append('\''); break;
                    case '?' or '*' or '<' or '>' or < ' ': break;
                    default: result.Append(c); break;
                }
            }

            return result.ToString().Trim();
        }

        private static string Known(string value, string placeholder) => value == placeholder ? string.Empty : value;

        [GeneratedRegex(@"\{([^{}]*)\}")]
        private static partial Regex Field();

        [GeneratedRegex(@"\s{2,}")]
        private static partial Regex Spaces();

        [GeneratedRegex(@"^(?:con|prn|aux|nul|com\d|lpt\d)(?:\.|$)", RegexOptions.IgnoreCase)]
        private static partial Regex ReservedName();
    }
}
