using System.Windows;
using Wpf.Ui.Appearance;

namespace MusicManager
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            ApplicationThemeManager.ApplySystemTheme();

            try
            {
                MainWindow = new MainWindow();
                MainWindow.Show();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Music Manager could not open your library.\n\n{ex.Message}",
                    "Music Manager", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
            }
        }
    }
}
