using System.Windows;
using UILibrary.Wpf.Controls;

namespace MusicManager
{
    public partial class PreferencesWindow : UiWindow
    {
        private readonly AppSettings settings;

        public PreferencesWindow(AppSettings settings)
        {
            InitializeComponent();
            this.settings = settings;

            FolderBox.Text = settings.DefaultMusicFolder;
            DefaultVolumeSlider.Value = settings.DefaultVolume;
            RememberPositionBox.IsChecked = settings.RememberLastPosition;
        }

        private void OK_Click(object sender, RoutedEventArgs e)
        {
            var previous = (settings.DefaultMusicFolder, settings.DefaultVolume, settings.RememberLastPosition);

            settings.DefaultMusicFolder = FolderBox.Text.Trim();
            settings.DefaultVolume = (int)DefaultVolumeSlider.Value;
            settings.RememberLastPosition = RememberPositionBox.IsChecked == true;

            try
            {
                settings.Save();
                DialogResult = true;
            }
            catch (Exception ex)
            {
                (settings.DefaultMusicFolder, settings.DefaultVolume, settings.RememberLastPosition) = previous;
                UiMessage.Show(this, ex.Message, "Preferences", Tone.Danger);
            }
        }
    }
}
