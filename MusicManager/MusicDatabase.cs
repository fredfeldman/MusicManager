using Microsoft.Data.Sqlite;

namespace MusicManager
{
    /// <summary>A rename that can still be undone.</summary>
    public record RenamedFile(long Id, string OldPath, string NewPath, DateTime RenamedAt);

    public class MusicDatabase
    {
        private readonly string connectionString;

        public MusicDatabase()
        {
            var dbPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "MusicManager",
                "music.db");

            var directory = Path.GetDirectoryName(dbPath);
            if (directory != null && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            connectionString = $"Data Source={dbPath}";
            InitializeDatabase();
        }

        private void InitializeDatabase()
        {
            using var connection = new SqliteConnection(connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = @"
                CREATE TABLE IF NOT EXISTS Tracks (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    FilePath TEXT NOT NULL UNIQUE,
                    Title TEXT NOT NULL,
                    Artist TEXT,
                    Album TEXT,
                    Genre TEXT,
                    Year INTEGER,
                    TrackNumber INTEGER,
                    Duration INTEGER,
                    DateAdded TEXT NOT NULL,
                    LastPlayed TEXT,
                    PlayCount INTEGER DEFAULT 0
                );

                CREATE INDEX IF NOT EXISTS idx_tracks_artist ON Tracks(Artist);
                CREATE INDEX IF NOT EXISTS idx_tracks_album ON Tracks(Album);
                CREATE INDEX IF NOT EXISTS idx_tracks_genre ON Tracks(Genre);
                CREATE INDEX IF NOT EXISTS idx_tracks_filepath ON Tracks(FilePath);

                CREATE TABLE IF NOT EXISTS Playlists (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Name TEXT NOT NULL UNIQUE,
                    DateCreated TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS PlaylistTracks (
                    PlaylistId INTEGER NOT NULL,
                    TrackId INTEGER NOT NULL,
                    Position INTEGER NOT NULL,
                    FOREIGN KEY (PlaylistId) REFERENCES Playlists(Id) ON DELETE CASCADE,
                    FOREIGN KEY (TrackId) REFERENCES Tracks(Id) ON DELETE CASCADE,
                    PRIMARY KEY (PlaylistId, TrackId)
                );

                CREATE TABLE IF NOT EXISTS ScanLocations (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    FolderPath TEXT NOT NULL UNIQUE,
                    LastScanned TEXT
                );

                CREATE TABLE IF NOT EXISTS RenameHistory (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    BatchId INTEGER NOT NULL,
                    OldPath TEXT NOT NULL,
                    NewPath TEXT NOT NULL,
                    RenamedAt TEXT NOT NULL
                );
            ";
            command.ExecuteNonQuery();

            // Added after the first release, so older databases do not have these yet.
            AddColumnIfMissing(connection, "AlbumArtist", "TEXT NOT NULL DEFAULT ''");
            AddColumnIfMissing(connection, "DiscNumber", "INTEGER NOT NULL DEFAULT 0");
            AddColumnIfMissing(connection, "DetailsSource", "TEXT NOT NULL DEFAULT ''");
        }

        private static void AddColumnIfMissing(SqliteConnection connection, string name, string definition)
        {
            var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM pragma_table_info('Tracks') WHERE name = @Name";
            command.Parameters.AddWithValue("@Name", name);
            if ((long)command.ExecuteScalar()! > 0) return;

            command.CommandText = $"ALTER TABLE Tracks ADD COLUMN {name} {definition}";
            command.ExecuteNonQuery();
        }

        public void AddTracks(IEnumerable<MusicTrack> tracks)
        {
            using var connection = new SqliteConnection(connectionString);
            connection.Open();

            using var transaction = connection.BeginTransaction();
            try
            {
                foreach (var track in tracks)
                {
                    var command = connection.CreateCommand();
                    command.Transaction = transaction;
                    command.CommandText = @"
                        INSERT INTO Tracks (FilePath, Title, Artist, Album, Genre, Year, TrackNumber, Duration, DateAdded, AlbumArtist, DiscNumber, DetailsSource)
                        VALUES (@FilePath, @Title, @Artist, @Album, @Genre, @Year, @TrackNumber, @Duration, @DateAdded, @AlbumArtist, @DiscNumber, @DetailsSource)
                        ON CONFLICT(FilePath) DO UPDATE SET
                            Title = @Title,
                            Artist = @Artist,
                            Album = @Album,
                            Genre = @Genre,
                            Year = @Year,
                            TrackNumber = @TrackNumber,
                            Duration = @Duration,
                            AlbumArtist = @AlbumArtist,
                            DiscNumber = @DiscNumber,
                            DetailsSource = @DetailsSource
                    ";

                    command.Parameters.AddWithValue("@FilePath", track.FilePath);
                    command.Parameters.AddWithValue("@Title", track.Title ?? string.Empty);
                    command.Parameters.AddWithValue("@Artist", track.Artist ?? string.Empty);
                    command.Parameters.AddWithValue("@Album", track.Album ?? string.Empty);
                    command.Parameters.AddWithValue("@Genre", track.Genre ?? string.Empty);
                    command.Parameters.AddWithValue("@Year", track.Year);
                    command.Parameters.AddWithValue("@TrackNumber", track.TrackNumber);
                    command.Parameters.AddWithValue("@Duration", (long)track.Duration.TotalSeconds);
                    command.Parameters.AddWithValue("@AlbumArtist", track.AlbumArtist);
                    command.Parameters.AddWithValue("@DiscNumber", track.DiscNumber);
                    command.Parameters.AddWithValue("@DetailsSource", track.DetailsSource);
                    command.Parameters.AddWithValue("@DateAdded", DateTime.Now.ToString("o"));

                    command.ExecuteNonQuery();
                }

                transaction.Commit();
            }
            catch
            {
                transaction.Rollback();
                throw;
            }
        }

        public List<MusicTrack> GetAllTracks()
        {
            var tracks = new List<MusicTrack>();

            using var connection = new SqliteConnection(connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = @"
                SELECT FilePath, Title, Artist, Album, Genre, Year, TrackNumber, Duration, AlbumArtist, DiscNumber, DetailsSource
                FROM Tracks
                ORDER BY Artist, Album, TrackNumber, Title
            ";

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                tracks.Add(new MusicTrack
                {
                    FilePath = reader.GetString(0),
                    Title = reader.GetString(1),
                    Artist = reader.GetString(2),
                    Album = reader.GetString(3),
                    Genre = reader.GetString(4),
                    Year = reader.GetInt32(5),
                    TrackNumber = reader.GetInt32(6),
                    Duration = TimeSpan.FromSeconds(reader.GetInt64(7)),
                    AlbumArtist = reader.GetString(8),
                    DiscNumber = reader.GetInt32(9),
                    DetailsSource = reader.GetString(10)
                });
            }

            return tracks;
        }

        public void RemoveTracks(IEnumerable<string> filePaths)
        {
            using var connection = new SqliteConnection(connectionString);
            connection.Open();

            using var transaction = connection.BeginTransaction();
            foreach (var filePath in filePaths)
            {
                var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "DELETE FROM Tracks WHERE FilePath = @FilePath";
                command.Parameters.AddWithValue("@FilePath", filePath);
                command.ExecuteNonQuery();
            }

            transaction.Commit();
        }

        /// <summary>Returns the number to record the next group of renames under, so they can be undone together.</summary>
        public long GetNextRenameBatch()
        {
            using var connection = new SqliteConnection(connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = "SELECT COALESCE(MAX(BatchId), 0) + 1 FROM RenameHistory";
            return (long)command.ExecuteScalar()!;
        }

        /// <summary>The files of the most recent rename that has not been undone, in the order they were renamed.</summary>
        public List<RenamedFile> GetLastRename()
        {
            var files = new List<RenamedFile>();

            using var connection = new SqliteConnection(connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = @"
                SELECT Id, OldPath, NewPath, RenamedAt
                FROM RenameHistory
                WHERE BatchId = (SELECT MAX(BatchId) FROM RenameHistory)
                ORDER BY Id
            ";

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                files.Add(new RenamedFile(reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
                    DateTime.Parse(reader.GetString(3), null, System.Globalization.DateTimeStyles.RoundtripKind)));
            }

            return files;
        }

        /// <summary>Renames a file and records it. Never replaces an existing file.</summary>
        public void RenameFile(long batchId, string oldPath, string newPath)
        {
            MoveFile(oldPath, newPath, command =>
            {
                command.CommandText = @"
                    INSERT INTO RenameHistory (BatchId, OldPath, NewPath, RenamedAt)
                    VALUES (@BatchId, @From, @To, @RenamedAt)
                ";
                command.Parameters.AddWithValue("@BatchId", batchId);
                command.Parameters.AddWithValue("@RenamedAt", DateTime.Now.ToString("o"));
            });
        }

        /// <summary>Gives a renamed file its old name back. Never replaces an existing file.</summary>
        public void UndoRename(RenamedFile file)
        {
            MoveFile(file.NewPath, file.OldPath, command =>
            {
                command.CommandText = "DELETE FROM RenameHistory WHERE Id = @Id";
                command.Parameters.AddWithValue("@Id", file.Id);
            });
        }

        /// <summary>Drops a rename that can't be undone because the file is gone.</summary>
        public void ForgetRename(RenamedFile file)
        {
            using var connection = new SqliteConnection(connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM RenameHistory WHERE Id = @Id";
            command.Parameters.AddWithValue("@Id", file.Id);
            command.ExecuteNonQuery();
        }

        /// <summary>Moves the file, its track and the history together, so that a failure changes none of them.</summary>
        private void MoveFile(string from, string to, Action<SqliteCommand> prepareHistory)
        {
            using var connection = new SqliteConnection(connectionString);
            connection.Open();
            using var transaction = connection.BeginTransaction();

            var track = connection.CreateCommand();
            track.Transaction = transaction;
            track.CommandText = "UPDATE Tracks SET FilePath = @To WHERE FilePath = @From";
            track.Parameters.AddWithValue("@From", from);
            track.Parameters.AddWithValue("@To", to);
            track.ExecuteNonQuery();

            var history = connection.CreateCommand();
            history.Transaction = transaction;
            prepareHistory(history);
            history.Parameters.AddWithValue("@From", from);
            history.Parameters.AddWithValue("@To", to);
            history.ExecuteNonQuery();

            File.Move(from, to, overwrite: false);
            try
            {
                transaction.Commit();
            }
            catch
            {
                File.Move(to, from, overwrite: false);
                throw;
            }
        }

        public void UpdatePlayCount(string filePath)
        {
            using var connection = new SqliteConnection(connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = @"
                UPDATE Tracks 
                SET PlayCount = PlayCount + 1, LastPlayed = @LastPlayed
                WHERE FilePath = @FilePath
            ";
            command.Parameters.AddWithValue("@FilePath", filePath);
            command.Parameters.AddWithValue("@LastPlayed", DateTime.Now.ToString("o"));
            command.ExecuteNonQuery();
        }

        public void AddScanLocation(string folderPath)
        {
            using var connection = new SqliteConnection(connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = @"
                INSERT INTO ScanLocations (FolderPath, LastScanned)
                VALUES (@FolderPath, @LastScanned)
                ON CONFLICT(FolderPath) DO UPDATE SET LastScanned = @LastScanned
            ";
            command.Parameters.AddWithValue("@FolderPath", folderPath);
            command.Parameters.AddWithValue("@LastScanned", DateTime.Now.ToString("o"));
            command.ExecuteNonQuery();
        }

        public List<string> GetScanLocations()
        {
            var locations = new List<string>();

            using var connection = new SqliteConnection(connectionString);
            connection.Open();

            var command = connection.CreateCommand();
            command.CommandText = "SELECT FolderPath FROM ScanLocations";

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                locations.Add(reader.GetString(0));
            }

            return locations;
        }
    }
}
