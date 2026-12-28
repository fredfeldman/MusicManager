using System.Text.RegularExpressions;

namespace MusicManager
{
    /// <summary>
    /// Works out artist, album and so on from the tags in a file. Anything the tags leave out is taken
    /// from the file and folder names. Files are only ever opened for reading.
    /// </summary>
    public static partial class TrackIdentifier
    {
        public const string FromTags = "Tags";
        public const string FromTagsAndName = "Tags and file name";
        public const string FromName = "File name";

        // Opening a file that only exists in the cloud (OneDrive and similar) would download it.
        private const FileAttributes CloudOnly = FileAttributes.Offline | (FileAttributes)0x00440000;

        /// <param name="libraryRoot">Folders below this one may be used as artist and album names.</param>
        public static MusicTrack Identify(string filePath, string? libraryRoot = null)
        {
            var track = new MusicTrack { FilePath = filePath };
            ReadTags(track);
            var hasTags = track.Title.Length > 0 || track.Artist.Length > 0 || track.Album.Length > 0;

            var guess = GuessFromPath(filePath, libraryRoot);
            var usedGuess = false;
            track.Title = Fill(track.Title, guess.Title);
            track.Artist = Fill(track.Artist, guess.Artist);
            track.Album = Fill(track.Album, guess.Album);
            if (track.TrackNumber == 0) track.TrackNumber = guess.TrackNumber;
            if (track.DiscNumber == 0) track.DiscNumber = guess.DiscNumber;

            track.DetailsSource = !hasTags ? FromName : usedGuess ? FromTagsAndName : FromTags;
            if (track.Artist.Length == 0) track.Artist = MusicTrack.UnknownArtist;
            if (track.Album.Length == 0) track.Album = MusicTrack.UnknownAlbum;
            if (track.Genre.Length == 0) track.Genre = MusicTrack.UnknownGenre;
            return track;

            string Fill(string fromTag, string fromName)
            {
                if (fromTag.Length > 0 || fromName.Length == 0) return fromTag;
                usedGuess = true;
                return fromName;
            }
        }

        /// <summary>
        /// Whether a new name leaves out something that is known only from the current file name. The next
        /// scan could not find it again.
        /// </summary>
        public static bool WouldLoseDetails(MusicTrack track, string newPath)
        {
            if (track.DetailsSource == FromTags) return false;

            var before = GuessFromPath(track.FilePath, null);
            var after = GuessFromPath(newPath, null);
            return Loses(track.Title, before.Title, after.Title) ||
                Loses(track.Artist, before.Artist, after.Artist) ||
                Loses(track.Album, before.Album, after.Album) ||
                before.TrackNumber > 0 && track.TrackNumber == before.TrackNumber && after.TrackNumber != before.TrackNumber ||
                before.DiscNumber > 0 && track.DiscNumber == before.DiscNumber && after.DiscNumber != before.DiscNumber;

            static bool Loses(string current, string before, string after) =>
                before.Length > 0 && current == before && after != before;
        }

        private static void ReadTags(MusicTrack track)
        {
            try
            {
                if ((File.GetAttributes(track.FilePath) & CloudOnly) != 0)
                {
                    track.TagsUnavailable = true;
                    return;
                }

                using var source = new ReadOnlyFile(track.FilePath);
                using var file = TagLib.File.Create(source);
                var tag = file.Tag;
                track.Title = Clean(tag.Title);
                track.Album = Clean(tag.Album);
                track.Genre = Clean(tag.JoinedGenres);
                track.Year = (int)Math.Min(tag.Year, 9999);
                track.TrackNumber = (int)Math.Min(tag.Track, 9999);
                track.DiscNumber = (int)Math.Min(tag.Disc, 9999);
                track.Duration = file.Properties?.Duration ?? TimeSpan.Zero;

                // ID3v2.3 separates names with a slash, which also splits names such as AC/DC.
                var isOldId3 = file.GetTag(TagLib.TagTypes.Id3v2) is TagLib.Id3v2.Tag { Version: < 4 };
                var separator = isOldId3 ? "/" : "; ";
                track.Artist = Clean(string.Join(separator, tag.Performers));
                track.AlbumArtist = Clean(string.Join(separator, tag.AlbumArtists));

                // Most programs store the artist and album of a WAV file where TagLib# does not look for them.
                if (file.GetTag(TagLib.TagTypes.RiffInfo) is TagLib.Riff.InfoTag info)
                {
                    if (track.Artist.Length == 0) track.Artist = Clean(info.GetValuesAsStrings("IART").FirstOrDefault());
                    if (track.Album.Length == 0) track.Album = Clean(info.GetValuesAsStrings("IPRD").FirstOrDefault());
                }

                if (track.Artist.Length == 0) track.Artist = track.AlbumArtist;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                track.TagsUnavailable = true;
            }
            catch (Exception)
            {
                // Damaged or unsupported tags must not stop a scan. The file name is used instead.
            }
        }

        private static string Clean(string? value) =>
            value == null ? string.Empty : WhitespaceOrControl().Replace(value, " ").Trim();

        private static MusicTrack GuessFromPath(string filePath, string? libraryRoot)
        {
            var guess = new MusicTrack();
            var name = Path.GetFileNameWithoutExtension(filePath).Trim();

            var number = LeadingNumber().Match(name);
            if (number.Success)
            {
                guess.TrackNumber = int.Parse(number.Groups["track"].Value);
                if (number.Groups["disc"].Success) guess.DiscNumber = int.Parse(number.Groups["disc"].Value);
                name = number.Groups["rest"].Value;
            }

            var parts = name.Split(" - ", StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            // "Artist - 03 - Title" or "Artist - Album - 03 - Title"
            var numberIndex = number.Success ? -1 : Array.FindIndex(parts, p => p.Length <= 2 && p.All(char.IsAsciiDigit));
            if (numberIndex > 0 && numberIndex < parts.Length - 1)
            {
                guess.Artist = parts[0];
                guess.Album = string.Join(" - ", parts[1..numberIndex]);
                guess.TrackNumber = int.Parse(parts[numberIndex]);
                guess.Title = string.Join(" - ", parts[(numberIndex + 1)..]);
            }
            else if (parts.Length >= 2)
            {
                guess.Artist = parts[0];
                guess.Title = string.Join(" - ", parts[1..]);
            }
            else
            {
                guess.Title = name;
            }

            // A numbered file is probably part of an album folder. Other folders could be anything.
            if (guess.TrackNumber > 0 && libraryRoot != null)
            {
                GuessFromFolders(guess, filePath, libraryRoot);
            }

            return guess;
        }

        /// <summary>Reads "Artist\Album", "Artist - Album" and "Album\CD 1" folders below the library root.</summary>
        private static void GuessFromFolders(MusicTrack guess, string filePath, string libraryRoot)
        {
            var relative = Path.GetRelativePath(libraryRoot, Path.GetDirectoryName(filePath)!);
            if (relative == "." || relative.StartsWith("..") || Path.IsPathRooted(relative)) return;

            var folders = relative.Split(Path.DirectorySeparatorChar).ToList();
            var disc = DiscFolder().Match(folders[^1]);
            if (disc.Success)
            {
                if (guess.DiscNumber == 0) guess.DiscNumber = int.Parse(disc.Groups[1].Value);
                folders.RemoveAt(folders.Count - 1);
                if (folders.Count == 0) return;
            }

            var album = folders[^1];
            var artist = folders.Count >= 2 ? folders[^2] : string.Empty;
            if (album.Split(" - ", 2, StringSplitOptions.TrimEntries) is [{ Length: > 0 } first, { Length: > 0 } second])
            {
                (artist, album) = (first, second);
            }

            if (guess.Album.Length == 0) guess.Album = album;
            if (guess.Artist.Length == 0) guess.Artist = artist;
        }

        // "01 Title", "1. Title", "12 - Title" and "2-05 Title", but not "99 Problems" or "50 Cent - ..."
        [GeneratedRegex(@"^(?:(?<disc>\d)-(?<track>\d\d)\s+|(?<track>0\d)[\s._-]+|(?<track>\d{1,2})(?:[.)]\s+|\s+-\s+))(?<rest>\S.*)$")]
        private static partial Regex LeadingNumber();

        [GeneratedRegex(@"^(?:cd|disc|disk)\s*(\d{1,2})$", RegexOptions.IgnoreCase)]
        private static partial Regex DiscFolder();

        [GeneratedRegex(@"[\s\p{Cc}]+")]
        private static partial Regex WhitespaceOrControl();

        /// <summary>Gives TagLib# a file it cannot write to.</summary>
        private sealed class ReadOnlyFile(string path) : TagLib.File.IFileAbstraction, IDisposable
        {
            public string Name => path;

            public Stream ReadStream { get; } =
                new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

            public Stream WriteStream => throw new NotSupportedException("Music files are opened read-only.");

            public void CloseStream(Stream stream) => stream.Dispose();

            // TagLib# does not close the file when it is damaged.
            public void Dispose() => ReadStream.Dispose();
        }
    }
}
