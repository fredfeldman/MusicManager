using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using UILibrary.Wpf.Controls;

namespace MusicManager
{
    /// <summary>Previews new file names, renames the files once confirmed, and undoes the last rename.</summary>
    public partial class RenameWindow : UiWindow
    {
        private static readonly string[] Presets =
        [
            RenamePlanner.DefaultPattern,
            "{track} - {title}",
            "{track} - {artist} - {title}",
            "{artist} - {album} - {track} - {title}",
            "{disc}-{track} {title}"
        ];

        private readonly MusicLibrary library;
        private readonly IReadOnlyList<MusicTrack> tracks;
        private readonly AppSettings settings;
        private readonly Func<string?> getLoadedFile;
        private readonly Action stopPlayback;
        private readonly DispatcherTimer patternTimer;
        private readonly CancellationTokenSource closing = new();

        private RenamePlanner planner;
        private List<RenameItem> items = [];
        private List<RenamedFile> lastRename = [];
        private CancellationTokenSource? busyCancellation;
        private bool isPlanning;
        private bool planAgain;
        private bool isPreviewCurrent;

        /// <param name="getLoadedFile">Returns the file the player has open, which Windows would refuse to rename.</param>
        public RenameWindow(MusicLibrary library, IReadOnlyList<MusicTrack> tracks, AppSettings settings,
            Func<string?> getLoadedFile, Action stopPlayback)
        {
            this.library = library;
            this.tracks = tracks;
            this.settings = settings;
            this.getLoadedFile = getLoadedFile;
            this.stopPlayback = stopPlayback;
            planner = new RenamePlanner(tracks, library.Tracks);
            lastRename = library.GetLastRename();
            patternTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            patternTimer.Tick += async (_, _) => await UpdatePreviewAsync();

            InitializeComponent();
            PatternBox.HelperText = $"Fields: {RenamePlanner.FieldList}";
            PatternBox.ItemsSource = Presets;
            PatternBox.Text = settings.RenamePattern;
            UpdateButtons();
            _ = UpdatePreviewAsync();
        }

        // ----- Preview -----

        private void PatternBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            // Only names that are on screen may be applied.
            isPreviewCurrent = false;
            UpdateButtons();
            patternTimer.Stop();
            patternTimer.Start();
        }

        private async Task UpdatePreviewAsync()
        {
            patternTimer.Stop();
            if (isPlanning)
            {
                planAgain = true;
                return;
            }

            isPlanning = true;
            try
            {
                do
                {
                    planAgain = false;
                    var pattern = PatternBox.Text;
                    var error = RenamePlanner.Validate(pattern);
                    PatternBox.ErrorText = error;

                    if (error != null)
                    {
                        items = [];
                        ShowItems();
                        SummaryText.Text = "Fix the pattern to see a preview";
                        continue;
                    }

                    SummaryText.Text = "Working out names...";
                    items = await Task.Run(() => planner.Plan(pattern, closing.Token));
                    settings.RenamePattern = pattern;
                    NotIdentifiedBar.Visibility = items.Any(i => i.Source.Length == 0 && i.Status != RenamePlanner.FileNotFound)
                        ? Visibility.Visible : Visibility.Collapsed;
                    ShowItems();
                    SummaryText.Text = $"{Count(RenameState.Change)} would be renamed, " +
                        $"{Count(RenameState.NoChange)} already match, {Count(RenameState.Problem)} need attention";
                    isPreviewCurrent = pattern == PatternBox.Text;
                }
                while (planAgain);
            }
            catch (OperationCanceledException)
            {
                // The window was closed.
            }
            catch (Exception ex)
            {
                SummaryText.Text = $"The preview failed: {ex.Message}";
            }
            finally
            {
                isPlanning = false;
                UpdateButtons();
            }

            string Count(RenameState state) => items.Count(i => i.State == state).ToString("N0");
        }

        private void ShowBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowItems();

        private void ShowItems()
        {
            // Raised once while the window is still loading
            if (PreviewGrid == null) return;

            PreviewGrid.ItemsSource = ShowBox.SelectedIndex switch
            {
                1 => items.Where(i => i.State == RenameState.Change).ToList(),
                2 => items.Where(i => i.State == RenameState.Problem).ToList(),
                _ => items
            };
        }

        private void PreviewGrid_LoadingRow(object? sender, DataGridRowEventArgs e)
        {
            e.Row.ToolTip = (e.Row.Item as RenameItem)?.Folder;
        }

        // ----- Renaming and undo -----

        private async void Rename_Click(object sender, RoutedEventArgs e)
        {
            var changes = items.Where(i => i.State == RenameState.Change).ToList();
            if (!isPreviewCurrent || busyCancellation != null || changes.Count == 0) return;

            var message = $"{CountFiles(changes.Count)} on your disk will get the new names from the preview. " +
                "You can undo this afterwards.";
            var losing = changes.Count(i => i.LosesDetails);
            if (losing > 0)
            {
                message += $"\n\n{CountFiles(losing)} would lose details, such as the artist, that are only in the current name.";
            }

            var paths = changes.Select(i => i.Track.FilePath).ToList();
            message += PlaybackNote(paths);
            if (!UiMessage.Confirm(this, message, "Rename files", $"Rename {CountFiles(changes.Count)}")) return;

            await RunBusyAsync("Renaming", "Renamed", paths, library.RenameTracksAsync, changes);
        }

        private async void Undo_Click(object sender, RoutedEventArgs e)
        {
            if (busyCancellation != null || lastRename.Count == 0) return;

            var files = lastRename;
            var paths = files.Select(f => f.NewPath).ToList();
            var message = $"{CountFiles(files.Count)} renamed on {files[0].RenamedAt:g} will get the previous name back." +
                PlaybackNote(paths);
            if (!UiMessage.Confirm(this, message, "Undo last rename", "Undo rename")) return;

            await RunBusyAsync("Undoing", "Restored", paths, library.UndoRenameAsync, files);
        }

        private async Task RunBusyAsync<T>(string activity, string doneText, IReadOnlyCollection<string> paths,
            Func<IReadOnlyList<T>, IProgress<int>, CancellationToken, Task<RenameResult>> action, IReadOnlyList<T> files)
        {
            if (IsLoadedIn(paths)) stopPlayback();

            using var cancellation = new CancellationTokenSource();
            busyCancellation = cancellation;
            UpdateButtons();
            SummaryText.Text = $"{activity}...";
            var progress = new Progress<int>(done =>
            {
                if (busyCancellation == cancellation)
                    SummaryText.Text = $"{activity}... {done:N0} of {CountFiles(files.Count)}";
            });

            string title, message;
            var tone = Tone.Neutral;
            try
            {
                var result = await action(files, progress, cancellation.Token);
                var skipped = files.Count - result.Done - result.Failures.Count;
                title = result.Failures.Count > 0 ? "Some files were skipped" : cancellation.IsCancellationRequested && skipped > 0 ? "Cancelled" : "Done";
                message = $"{doneText} {CountFiles(result.Done)}.";
                if (skipped > 0) message += $" {CountFiles(skipped)} left as before.";
                if (result.Failures.Count > 0)
                {
                    tone = Tone.Warning;
                    const int shown = 8;
                    message += $"\n\nNot changed:\n{string.Join("\n", result.Failures.Take(shown))}";
                    if (result.Failures.Count > shown) message += $"\n...and {result.Failures.Count - shown:N0} more";
                }
            }
            catch (Exception ex)
            {
                title = "Something went wrong";
                message = ex.Message;
                tone = Tone.Danger;
            }

            busyCancellation = null;
            await RefreshAsync();
            UiMessage.Show(this, message, title, tone);
        }

        /// <summary>Starts from the files as they are now.</summary>
        private async Task RefreshAsync()
        {
            isPreviewCurrent = false;
            planner = new RenamePlanner(tracks, library.Tracks);
            try
            {
                lastRename = library.GetLastRename();
            }
            catch (Exception)
            {
                lastRename = [];
            }

            UpdateButtons();
            await UpdatePreviewAsync();
        }

        private bool IsLoadedIn(IEnumerable<string> paths) =>
            getLoadedFile() is { } loaded && paths.Contains(loaded, StringComparer.OrdinalIgnoreCase);

        private string PlaybackNote(IEnumerable<string> paths) =>
            IsLoadedIn(paths) ? "\n\nPlayback will stop, because the current track is one of them." : string.Empty;

        private static string CountFiles(int count) => count == 1 ? "1 file" : $"{count:N0} files";

        private void UpdateButtons()
        {
            var isBusy = busyCancellation != null;
            var changes = items.Count(i => i.State == RenameState.Change);

            BusyPanel.Visibility = isBusy ? Visibility.Visible : Visibility.Collapsed;
            CancelButton.IsEnabled = isBusy;
            PatternBox.IsEnabled = !isBusy;
            CloseButton.IsEnabled = !isBusy;
            UndoButton.IsEnabled = !isBusy && lastRename.Count > 0;
            UndoButton.ToolTip = lastRename.Count > 0
                ? $"{CountFiles(lastRename.Count)} renamed on {lastRename[0].RenamedAt:g}"
                : "Nothing to undo";
            RenameButton.IsEnabled = !isBusy && isPreviewCurrent && changes > 0;
            RenameButton.Content = isPreviewCurrent && changes > 0 ? $"Rename {CountFiles(changes)}..." : "Rename...";
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            CancelButton.IsEnabled = false;
            busyCancellation?.Cancel();
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        private void Window_Closing(object? sender, CancelEventArgs e)
        {
            if (busyCancellation == null) return;

            // Stop after the current file and report what was done, instead of closing halfway.
            e.Cancel = true;
            busyCancellation.Cancel();
        }

        private void Window_Closed(object? sender, EventArgs e)
        {
            patternTimer.Stop();
            closing.Cancel();
        }
    }
}
