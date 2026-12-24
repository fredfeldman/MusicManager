using System.Windows;
using Wpf.Ui.Controls;

namespace MusicManager
{
    public static class Dialogs
    {
        public static Task ShowMessageAsync(Window owner, string title, string message)
        {
            // A closed window cannot own a dialog, for example when a scan fails during exit.
            if (!owner.IsVisible) return Task.CompletedTask;

            return new Wpf.Ui.Controls.MessageBox { Owner = owner, Title = title, Content = message, CloseButtonText = "OK" }
                .ShowDialogAsync();
        }

        public static async Task<bool> ConfirmAsync(Window owner, string title, string message, string confirmText)
        {
            var result = await new Wpf.Ui.Controls.MessageBox
            {
                Owner = owner,
                Title = title,
                Content = message,
                PrimaryButtonText = confirmText,
                CloseButtonText = "Cancel"
            }.ShowDialogAsync();
            return result == Wpf.Ui.Controls.MessageBoxResult.Primary;
        }
    }
}
