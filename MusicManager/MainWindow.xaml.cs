using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace MusicManager
{
    public partial class MainWindow : FluentWindow
    {
        public static readonly RoutedCommand FocusSearchCommand = new();
        public static readonly RoutedCommand PlayPauseCommand = new();

        private readonly AppSettings appSettings;
        private readonly MusicDatabase musicDatabase;
        private readonly MusicLibrary musicLibrary;
        private readonly AudioPlayer audioPlayer = new();
        private readonly ICollectionView trackView;
        private readonly DispatcherTimer searchTimer;

        private readonly NavigationNode libraryNode = new("Music Library") { IsSelected = true };
        private readonly NavigationNode artistsNode = new("Artists") { IsExpanded = true };
        private readonly NavigationNode albumsNode = new("Albums");
        private readonly NavigationNode genresNode = new("Genres");

        private Func<MusicTrack, bool>? nodeFilter;
        private string searchText = string.Empty;
        private MusicTrack? currentTrack;
        private CancellationTokenSource? busyCancellation;
        private bool isUpdatingTree;
        private bool isUpdatingPosition;
        private bool isDraggingPosition;

        public MainWindow()
        {
            appSettings = AppSettings.Load();
            musicDatabase = new MusicDatabase();
            musicLibrary = new MusicLibrary(musicDatabase);

            InitializeComponent();
            SystemThemeWatcher.Watch(this);

            audioPlayer.StateChanged += (_, _) => UpdatePlayer();
            audioPlayer.PositionChanged += (_, _) => UpdatePosition();
            audioPlayer.PlaybackEnded += (_, _) => StatusText.Text = "Playback finished";

            searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            searchTimer.Tick += (_, _) => ApplySearch();

            trackView = new ListCollectionView((System.Collections.IList)musicLibrary.Tracks) { Filter = IsTrackVisible };
            TrackGrid.ItemsSource = trackView;
            LibraryTree.ItemsSource = new[] { libraryNode, artistsNode, albumsNode, genresNode };

            VolumeSlider.Value = appSettings.DefaultVolume;
            audioPlayer.SetVolume(appSettings.DefaultVolume);

            RefreshLibrary();
            RestoreLastTrack();
        }

        // ----- Library view -----

        private bool IsTrackVisible(object item)
        {
            var track = (MusicTrack)item;
            return (nodeFilter == null || nodeFilter(track)) &&
                (searchText.Length == 0 ||
                 Matches(track.Title) || Matches(track.Artist) || Matches(track.Album) || Matches(track.Genre));

            bool Matches(string value) => value.Contains(searchText, StringComparison.CurrentCultureIgnoreCase);
        }

        /// <summary>Updates the tree and the list after the library has changed.</summary>
        private void RefreshLibrary()
        {
            isUpdatingTree = true;
            UpdateChildren(artistsNode, t => t.Artist);
            UpdateChildren(albumsNode, t => t.Album);
            UpdateChildren(genresNode, t => t.Genre);
            isUpdatingTree = false;

            RefreshTracks();
        }

        /// <summary>Adds and removes only what changed, so the selection and scroll position are kept.</summary>
        private void UpdateChildren(NavigationNode parent, Func<MusicTrack, string> property)
        {
            var names = musicLibrary.Tracks.Select(property)
                .Where(name => !string.IsNullOrEmpty(name))
                .Distinct()
                .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            var wanted = names.ToHashSet();

            for (var i = parent.Children.Count - 1; i >= 0; i--)
            {
                var child = parent.Children[i];
                if (wanted.Contains(child.Name)) continue;

                if (child.IsSelected)
                {
                    // The selected entry is gone, so go back to the whole library.
                    libraryNode.IsSelected = true;
                    nodeFilter = null;
                }

                parent.Children.RemoveAt(i);
            }

            var existing = parent.Children.Select(c => c.Name).ToHashSet();
            for (var i = 0; i < names.Count; i++)
            {
                var name = names[i];
                if (!existing.Contains(name))
                {
                    parent.Children.Insert(i, new NavigationNode(name, t => property(t) == name));
                }
            }
        }

        private void RefreshTracks()
        {
            var selectedTrack = TrackGrid.SelectedItem;
            trackView.Refresh();
            if (selectedTrack != null && trackView.Contains(selectedTrack))
            {
                TrackGrid.SelectedItem = selectedTrack;
            }

            var visible = TrackGrid.Items.Count;
            var total = musicLibrary.Tracks.Count;
            TrackCountText.Text = visible == total ? CountTracks(total) : $"{visible:N0} of {CountTracks(total)}";

            EmptyState.Visibility = visible == 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyStateButton.Visibility = total == 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyStateText.Text = total == 0 ? "Your library is empty" : "No tracks match your search";
        }

        private static string CountTracks(int count) => count == 1 ? "1 track" : $"{count:N0} tracks";

        private void LibraryTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (isUpdatingTree || e.NewValue is not NavigationNode node) return;

            nodeFilter = node.Filter;
            RefreshTracks();
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            searchTimer.Stop();
            searchTimer.Start();
        }

        private void ApplySearch()
        {
            searchTimer.Stop();
            searchText = SearchBox.Text.Trim();
            RefreshTracks();
        }

        private void FocusSearch_Executed(object sender, ExecutedRoutedEventArgs e)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
        }

        // ----- Adding, rescanning and cleaning up -----

        private async void AddFolder_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog { Title = "Select a folder containing music files" };
            if (dialog.ShowDialog(this) == true)
            {
                await ScanFoldersAsync([dialog.FolderName]);
            }
        }

        private async void AddFiles_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Filter = "Audio Files|*.mp3;*.wav;*.wma;*.m4a;*.aac|All Files|*.*",
                Multiselect = true
            };
            if (dialog.ShowDialog(this) != true) return;

            await RunBusyAsync("Adding files...", async _ =>
            {
                var tracks = await Task.Run(() => dialog.FileNames.Select(f => TrackIdentifier.Identify(f)).ToList());
                await musicLibrary.AddTracksAsync(tracks);
                RefreshLibrary();
                StatusText.Text = $"Added {CountTracks(tracks.Count)}";
            });
        }

        private async void ScanDefaultFolder_Click(object sender, RoutedEventArgs e)
        {
            var folder = appSettings.DefaultMusicFolder;
            if (string.IsNullOrEmpty(folder))
            {
                await ShowMessageAsync("No default folder", "No default music folder is set. Please set one in Preferences.");
            }
            else if (!Directory.Exists(folder))
            {
                await ShowMessageAsync("Folder not found", $"The default music folder does not exist:\n{folder}");
            }
            else
            {
                await ScanFoldersAsync([folder]);
            }
        }

        private async void RescanLibrary_Click(object sender, RoutedEventArgs e)
        {
            List<string> locations;
            try
            {
                locations = musicDatabase.GetScanLocations();
            }
            catch (Exception ex)
            {
                await ShowMessageAsync("Something went wrong", ex.Message);
                return;
            }

            if (locations.Count == 0)
            {
                await ShowMessageAsync("Nothing to rescan", "No folders have been scanned yet. Please add a folder first.");
                return;
            }

            await ScanFoldersAsync(locations);
        }

        private Task ScanFoldersAsync(IReadOnlyList<string> folders)
        {
            return RunBusyAsync("Scanning...", async cancellationToken =>
            {
                var progress = CreateProgress();
                var found = 0;
                var unavailable = new List<string>();
                foreach (var folder in folders)
                {
                    var tracks = await Task.Run(() => Directory.Exists(folder)
                        ? MusicScanner.ScanFolder(folder, progress, cancellationToken)
                        : null);
                    if (tracks == null)
                    {
                        unavailable.Add(folder);
                        continue;
                    }

                    cancellationToken.ThrowIfCancellationRequested();
                    await musicLibrary.AddTracksAsync(tracks);
                    musicDatabase.AddScanLocation(folder);
                    found += tracks.Count;
                    RefreshLibrary();
                }

                StatusText.Text = folders.Count == 1
                    ? $"Found {CountTracks(found)} in {folders[0]}"
                    : $"Found {CountTracks(found)} in {folders.Count - unavailable.Count} folders";

                if (unavailable.Count > 0)
                {
                    await ShowMessageAsync("Some folders were skipped",
                        $"These folders are not available right now:\n{string.Join("\n", unavailable)}");
                }
            });
        }

        private async void IdentifyTracks_Click(object sender, RoutedEventArgs e)
        {
            await RunBusyAsync("Identifying...", async cancellationToken =>
            {
                var progress = CreateProgress();
                var paths = musicLibrary.Tracks.Select(t => t.FilePath).ToList();
                var identified = await Task.Run(() =>
                    MusicScanner.IdentifyTracks(paths, musicDatabase.GetScanLocations(), progress, cancellationToken));
                cancellationToken.ThrowIfCancellationRequested();

                await musicLibrary.AddTracksAsync(identified);
                RefreshLibrary();

                var opened = identified.Where(t => !t.TagsUnavailable).ToList();
                var tagged = opened.Count(t => t.DetailsSource != TrackIdentifier.FromName);
                var skipped = paths.Count - opened.Count;
                StatusText.Text = $"Found tags in {tagged:N0} of {CountTracks(paths.Count)}" +
                    (skipped > 0 ? $"; {skipped:N0} could not be opened" : string.Empty);
            });
        }

        private void PreviewRenaming_Click(object sender, RoutedEventArgs e)
        {
            var tracks = TrackGrid.Items.Cast<MusicTrack>().ToList();
            if (tracks.Count == 0)
            {
                StatusText.Text = "There are no tracks in the list to rename";
                return;
            }

            new RenamePreviewWindow(tracks, appSettings) { Owner = this }.ShowDialog();
        }

        private Progress<string> CreateProgress()
        {
            var operation = busyCancellation;
            return new Progress<string>(message =>
            {
                // A late report must not replace the final message.
                if (operation != null && busyCancellation == operation) StatusText.Text = message;
            });
        }

        private async void CleanupMissingFiles_Click(object sender, RoutedEventArgs e)
        {
            await RunBusyAsync("Looking for missing files...", async cancellationToken =>
            {
                var (missing, unavailable) = await musicLibrary.FindMissingTracksAsync();
                cancellationToken.ThrowIfCancellationRequested();

                var skipped = unavailable == 0 ? string.Empty
                    : $"\n\n{CountTracks(unavailable)} on a disconnected drive will be kept.";
                if (missing.Count == 0)
                {
                    StatusText.Text = "No missing files found";
                    await ShowMessageAsync("Nothing to clean up", $"No missing files were found.{skipped}");
                    return;
                }

                var confirmed = await ConfirmAsync("Clean up missing files",
                    $"Remove {CountTracks(missing.Count)} with no file on disk? The play counts are removed too.{skipped}",
                    "Remove");
                if (!confirmed)
                {
                    StatusText.Text = "Cleanup cancelled";
                    return;
                }

                await musicLibrary.RemoveTracksAsync(missing);
                RefreshLibrary();
                StatusText.Text = $"Removed {CountTracks(missing.Count)}";
            });
        }

        /// <summary>Runs one library operation at a time, with progress, cancel and error reporting.</summary>
        private async Task RunBusyAsync(string message, Func<CancellationToken, Task> action)
        {
            if (busyCancellation != null) return;

            using var cancellation = new CancellationTokenSource();
            busyCancellation = cancellation;
            SetBusy(true);
            StatusText.Text = message;

            try
            {
                await action(cancellation.Token);
            }
            catch (OperationCanceledException)
            {
                StatusText.Text = "Cancelled";
            }
            catch (Exception ex)
            {
                StatusText.Text = "Something went wrong";
                await ShowMessageAsync("Something went wrong", ex.Message);
            }
            finally
            {
                busyCancellation = null;
                SetBusy(false);
            }
        }

        private void SetBusy(bool isBusy)
        {
            BusyPanel.Visibility = isBusy ? Visibility.Visible : Visibility.Collapsed;
            CancelButton.IsEnabled = isBusy;
            foreach (var control in new UIElement[]
                { AddFolderMenuItem, AddFilesMenuItem, ScanDefaultMenuItem, RescanMenuItem, CleanupMenuItem,
                  IdentifyMenuItem, RenamePreviewMenuItem, EmptyStateButton })
            {
                control.IsEnabled = !isBusy;
            }
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            CancelButton.IsEnabled = false;
            busyCancellation?.Cancel();
        }

        // ----- Playback -----

        private void TrackGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            // Ignore double-clicks on headers, scroll bars and empty space.
            var element = e.OriginalSource as DependencyObject;
            while (element is not null and not DataGridRow)
            {
                element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
            }

            if (element is DataGridRow { Item: MusicTrack track })
            {
                PlayTrack(track);
            }
        }

        private void TrackGrid_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && e.OriginalSource is DataGridCell && TrackGrid.SelectedItem is MusicTrack track)
            {
                PlayTrack(track);
                e.Handled = true;
            }
        }

        private void PlayPause_Click(object sender, RoutedEventArgs e) => PlayPause();

        private void PlayPause_Executed(object sender, ExecutedRoutedEventArgs e) => PlayPause();

        private void PlayPause()
        {
            switch (audioPlayer.State)
            {
                case PlaybackState.Playing:
                    TryPlayback(audioPlayer.Pause);
                    break;
                case PlaybackState.Paused:
                    TryPlayback(audioPlayer.Play);
                    break;
                default:
                    if ((TrackGrid.SelectedItem as MusicTrack ?? currentTrack) is { } track)
                        PlayTrack(track);
                    else
                        StatusText.Text = "Select a track to play";
                    break;
            }
        }

        private void PlayTrack(MusicTrack track)
        {
            currentTrack = track;
            var started = TryPlayback(() =>
            {
                audioPlayer.Load(track.FilePath);
                audioPlayer.Play();
            });
            if (!started) return;

            try
            {
                musicLibrary.UpdatePlayCount(track.FilePath);
            }
            catch (Exception ex)
            {
                StatusText.Text = $"The play count could not be saved: {ex.Message}";
            }
        }

        private bool TryPlayback(Action action)
        {
            try
            {
                action();
                StatusText.Text = audioPlayer.State.ToString();
                return true;
            }
            catch (Exception ex)
            {
                audioPlayer.Stop();
                StatusText.Text = "Playback failed";
                _ = ShowMessageAsync("This track can't be played", ex.Message);
                return false;
            }
        }

        private void Stop_Click(object sender, RoutedEventArgs e)
        {
            audioPlayer.Stop();
            StatusText.Text = "Stopped";
        }

        private void UpdatePlayer()
        {
            var isLoaded = audioPlayer.State != PlaybackState.Stopped;
            var isPlaying = audioPlayer.State == PlaybackState.Playing;
            var action = isPlaying ? "Pause" : "Play";

            PlayPauseButton.Icon = new SymbolIcon(isPlaying ? SymbolRegular.Pause24 : SymbolRegular.Play24);
            PlayPauseButton.ToolTip = $"{action} (Ctrl+Space)";
            AutomationProperties.SetName(PlayPauseButton, action);

            StopButton.IsEnabled = isLoaded;
            PositionSlider.IsEnabled = isLoaded;
            CurrentTrackText.Text = isLoaded ? currentTrack?.ToString() : "No track loaded";
            DurationText.Text = MusicTrack.FormatTime(audioPlayer.Duration);
            UpdatePosition();
        }

        private void UpdatePosition()
        {
            if (isDraggingPosition) return;

            isUpdatingPosition = true;
            PositionSlider.Maximum = Math.Max(1, audioPlayer.Duration.TotalSeconds);
            PositionSlider.Value = audioPlayer.Position.TotalSeconds;
            isUpdatingPosition = false;
            PositionText.Text = MusicTrack.FormatTime(audioPlayer.Position);
        }

        private void PositionSlider_DragStarted(object sender, System.Windows.Controls.Primitives.DragStartedEventArgs e)
        {
            isDraggingPosition = true;
        }

        private void PositionSlider_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
        {
            isDraggingPosition = false;
            SeekToSlider();
        }

        private void PositionSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (isUpdatingPosition) return;

            // While dragging, only preview the time and seek once the thumb is released.
            if (isDraggingPosition)
                PositionText.Text = MusicTrack.FormatTime(TimeSpan.FromSeconds(e.NewValue));
            else
                SeekToSlider();
        }

        private void SeekToSlider()
        {
            if (audioPlayer.State != PlaybackState.Stopped)
            {
                TryPlayback(() => audioPlayer.Seek(TimeSpan.FromSeconds(PositionSlider.Value)));
            }
        }

        private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            audioPlayer.SetVolume((int)Math.Round(e.NewValue));
        }

        private void RestoreLastTrack()
        {
            if (!appSettings.RememberLastPosition || appSettings.LastTrackPath == null) return;

            var track = musicLibrary.Tracks.FirstOrDefault(t => t.FilePath == appSettings.LastTrackPath);
            if (track == null) return;

            currentTrack = track;
            try
            {
                audioPlayer.Load(track.FilePath, TimeSpan.FromSeconds(appSettings.LastPositionSeconds));
            }
            catch (Exception)
            {
                // The file may have been moved since. Starting without it is fine.
                currentTrack = null;
            }
        }

        // ----- Preferences, dialogs and closing -----

        private void Preferences_Click(object sender, RoutedEventArgs e)
        {
            var previousVolume = appSettings.DefaultVolume;
            if (new PreferencesWindow(appSettings) { Owner = this }.ShowDialog() != true) return;

            // Leave the current volume alone unless the default was changed.
            if (appSettings.DefaultVolume != previousVolume)
            {
                VolumeSlider.Value = appSettings.DefaultVolume;
            }

            StatusText.Text = "Preferences saved";
        }

        private Task ShowMessageAsync(string title, string message)
        {
            // A closed window cannot own a dialog, for example when a scan fails during exit.
            if (!IsVisible) return Task.CompletedTask;

            return new Wpf.Ui.Controls.MessageBox { Owner = this, Title = title, Content = message, CloseButtonText = "OK" }
                .ShowDialogAsync();
        }

        private async Task<bool> ConfirmAsync(string title, string message, string confirmText)
        {
            var result = await new Wpf.Ui.Controls.MessageBox
            {
                Owner = this,
                Title = title,
                Content = message,
                PrimaryButtonText = confirmText,
                CloseButtonText = "Cancel"
            }.ShowDialogAsync();
            return result == Wpf.Ui.Controls.MessageBoxResult.Primary;
        }

        private void Exit_Click(object sender, RoutedEventArgs e) => Close();

        private void Window_Closing(object? sender, CancelEventArgs e)
        {
            busyCancellation?.Cancel();

            var remember = appSettings.RememberLastPosition && audioPlayer.State != PlaybackState.Stopped;
            appSettings.LastTrackPath = remember ? currentTrack?.FilePath : null;
            appSettings.LastPositionSeconds = remember ? audioPlayer.Position.TotalSeconds : 0;
            try
            {
                appSettings.Save();
            }
            catch (Exception)
            {
                // Losing the last position is not worth blocking the exit.
            }

            audioPlayer.Dispose();
        }
    }
}
