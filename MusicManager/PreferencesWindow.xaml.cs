using System.Windows;
using Microsoft.Win32;
using Wpf.Ui.Controls;

namespace MusicManager
{
    public partial class PreferencesWindow : FluentWindow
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

        private void Browse_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog { Title = "Select the default music folder" };
            if (Directory.Exists(FolderBox.Text))
            {
                dialog.InitialDirectory = FolderBox.Text;
            }

            if (dialog.ShowDialog(this) == true)
            {
                FolderBox.Text = dialog.FolderName;
            }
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
                System.Windows.MessageBox.Show(this, ex.Message, "Preferences",
                    System.Windows.MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
