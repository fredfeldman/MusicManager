# Music Manager

> ⚠️ **Status: Early Development** — Features are incomplete and subject to change.

A Windows desktop application for managing and playing a local music collection, built with .NET 10, WPF and UILibrary.

## Features (Current)

- **Music Library** — Browse tracks organized by Artist, Album, and Genre in a tree view
- **Track Identification** — Reads title, artist, album, genre, year, track and disc numbers and duration from tags, and falls back to file and folder names. **File → Identify Tracks** reads them again for the whole library
- **Renaming Files** — **File → Rename Files** previews new names for the listed files under a pattern such as `{track} - {title}`, points out clashes and missing details, and renames them once you confirm. Existing files are never replaced
- **Undo Rename** — The Rename Files window can undo the last rename, even after a restart; use it again to go further back
- **SQLite Database** — Persistent storage of your music collection across sessions
- **Folder Scanning** — Scan a folder (and subfolders) to import music files into the library
- **Default Folder Scan** — One-click scan of a configured default music folder
- **Rescan Library** — Rescan all previously added locations to pick up new files
- **Cleanup Missing Files** — Remove database entries for files that no longer exist on disk (tracks on disconnected drives are kept)
- **Search** — Filter the track list in real time by title, artist, album, or genre
- **Playback** — Play, pause, and stop tracks using the Windows MCI audio engine
- **Volume Control** — Adjust playback volume with a track bar
- **Position Seeking** — Scrub through a track using the position track bar
- **Light, Dark and High Contrast Themes** — Follows the Windows setting
- **Preferences** — Configure default music folder, volume, and playback options

## Supported File Formats

| Format | Extension |
|--------|-----------|
| MP3    | `.mp3`    |
| WAV    | `.wav`    |
| WMA    | `.wma`    |
| MPEG-4 Audio | `.m4a` |
| AAC    | `.aac`    |

## Getting Started

### Prerequisites

- Windows 10 or later
- [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (the .NET 10 SDK to build from source)

### Build from Source

```bash
git clone https://github.com/fredfeldman/MusicManager.git
cd MusicManager
dotnet build
dotnet run --project MusicManager
```

### First Use

1. Launch the application
2. Open **File → Preferences** and set your **Default Music Folder**
3. Click **File → Scan Default Folder** to import your music library
4. Double-click any track in the list to begin playback

## Project Structure

```
MusicManager/
├── App.xaml / App.xaml.cs           # Startup and theme
├── MainWindow.xaml / .xaml.cs       # Main application window
├── PreferencesWindow.xaml / .xaml.cs # Preferences dialog
├── RenameWindow.xaml / .xaml.cs    # Previews, applies and undoes renames
├── NavigationNode.cs                # Entry in the library tree
├── MusicDatabase.cs                 # SQLite database access layer
├── MusicLibrary.cs                  # In-memory library with database integration
├── MusicScanner.cs                  # Scans folders and creates MusicTrack objects
├── TrackIdentifier.cs               # Reads tags, or guesses from file and folder names
├── RenamePlanner.cs                 # Works out new file names
├── MusicTrack.cs                    # Track data model
├── AudioPlayer.cs                   # Playback via Windows MCI (winmm.dll)
├── AppSettings.cs                   # JSON-based settings persistence
└── MusicManager.csproj              # Project file (.NET 10, WPF)
```

## Keyboard Shortcuts

| Key | Action |
|-----|--------|
| `Enter` | Play the selected track |
| `Ctrl+Space` | Play / pause |
| `Ctrl+F` | Search |

## Data Storage

| File | Location |
|------|----------|
| Database | `%AppData%\MusicManager\music.db` |
| Settings | `%AppData%\MusicManager\settings.json` |

## Dependencies

| Package | Version | Purpose |
|---------|---------|---------|
| [Microsoft.Data.Sqlite](https://www.nuget.org/packages/Microsoft.Data.Sqlite) | 10.0.16 | SQLite database access |
| [TagLibSharp](https://www.nuget.org/packages/TagLibSharp) | 2.3.0 | Reading tags (LGPL-2.1) |
| [UILibrary.Wpf](https://github.com/fredfeldman/UILibrary) | 0.17.0 | Themed controls and message windows (GPL-3.0-or-later) |

UILibrary is not on nuget.org. Its packages are in the `packages` folder, and `nuget.config` points to them, so `dotnet build` works without further setup.

## Planned Features

- [ ] Editing tags
- [ ] Playlist creation and management
- [ ] Next / Previous track navigation
- [ ] Shuffle and repeat modes
- [ ] Album art display
- [ ] Play count and recently played views
- [ ] Drag-and-drop file import
- [ ] Export / import library data

## Known Limitations

- Renaming changes file names only; tags are never written and files are not moved to other folders
- Playlists and other programs that refer to a file by its old name are not updated
- Tags of files that exist only in the cloud (such as OneDrive) are not read, because that would download them
- Playback uses the Windows MCI engine (`winmm.dll`) and is Windows-only
- No queue or playlist playback; tracks must be double-clicked individually

## License

Copyright (C) 2026 fredfeldman

This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public License as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version. It comes WITHOUT ANY WARRANTY. The full text is in [LICENSE](LICENSE). SPDX: `GPL-3.0-or-later`.
