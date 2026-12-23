using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Wpf.Ui.Controls;

namespace MusicManager
{
    /// <summary>Shows what files would be called under a naming pattern. It has no way to rename them.</summary>
    public partial class RenamePreviewWindow : FluentWindow
    {
        private static readonly string[] Presets =
        [
            RenamePlanner.DefaultPattern,
            "{track} - {title}",
            "{track} - {artist} - {title}",
            "{artist} - {album} - {track} - {title}",
            "{disc}-{track} {title}"
        ];

        private readonly AppSettings settings;
        private readonly RenamePlanner planner;
        private readonly DispatcherTimer patternTimer;
        private readonly CancellationTokenSource closing = new();
        private List<RenameItem> items = [];
        private bool isPlanning;
        private bool planAgain;

        public RenamePreviewWindow(IReadOnlyList<MusicTrack> tracks, AppSettings settings)
        {
            this.settings = settings;
            planner = new RenamePlanner(tracks);
            patternTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            patternTimer.Tick += async (_, _) => await UpdatePreviewAsync();

            InitializeComponent();
            PatternBox.ItemsSource = Presets;
            PatternBox.Text = settings.RenamePattern;
            _ = UpdatePreviewAsync();
        }

        private void PatternBox_TextChanged(object sender, TextChangedEventArgs e)
        {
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
                    PatternHelp.Text = error ?? $"Fields: {RenamePlanner.FieldList}";
                    PatternHelp.SetResourceReference(ForegroundProperty,
                        error == null ? "TextFillColorSecondaryBrush" : "SystemFillColorCriticalBrush");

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
                    NotIdentifiedBar.IsOpen = items.Any(i => i.Source.Length == 0 && i.Status != RenamePlanner.FileNotFound);
                    ShowItems();
                    SummaryText.Text = $"{Count(RenameState.Change)} would be renamed, " +
                        $"{Count(RenameState.NoChange)} already match, {Count(RenameState.Problem)} need attention";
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

        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        private void Window_Closed(object? sender, EventArgs e)
        {
            patternTimer.Stop();
            closing.Cancel();
        }
    }
}
