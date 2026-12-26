using System.Windows;
using Microsoft.Win32;
using UILibrary.Wpf.Controls;
using UILibrary.Wpf.Theming;

namespace MusicManager
{
    public partial class App : Application
    {
        private string? currentTheme;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            ApplyWindowsTheme();
            SystemEvents.UserPreferenceChanged += SystemEvents_UserPreferenceChanged;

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

        protected override void OnExit(ExitEventArgs e)
        {
            SystemEvents.UserPreferenceChanged -= SystemEvents_UserPreferenceChanged;
            base.OnExit(e);
        }

        private void SystemEvents_UserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            // Not always raised on the UI thread
            Dispatcher.BeginInvoke(ApplyWindowsTheme);
        }

        /// <summary>Follows the light, dark or high contrast setting of Windows.</summary>
        private void ApplyWindowsTheme()
        {
            const string key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
            var isDark = Registry.GetValue(key, "AppsUseLightTheme", 1) is 0;
            var theme = SystemParameters.HighContrast ? ThemeManager.HighContrastDark
                : isDark ? ThemeManager.ModernDark : ThemeManager.ModernLight;
            if (theme == currentTheme) return;

            currentTheme = theme;
            ThemeManager.Apply(this, theme);
        }
    }
}
