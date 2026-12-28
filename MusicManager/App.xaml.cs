using System.Windows;
using UILibrary.Wpf.Controls;

namespace MusicManager
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            try
            {
                MainWindow = new MainWindow();
                MainWindow.Show();
            }
            catch (Exception ex)
            {
                UiMessage.Show(null, $"Music Manager could not open your library.\n\n{ex.Message}", "Music Manager", Tone.Danger);
                Shutdown(1);
            }
        }
    }
}
