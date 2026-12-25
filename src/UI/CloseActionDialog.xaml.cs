using System.Windows;
using System.Windows.Input;

namespace DesktopPet.Wpf
{
    public partial class CloseActionDialog : Window
    {
        internal string SelectedAction { get; private set; }
        internal bool RememberChoice => RememberCheck != null && RememberCheck.IsChecked == true;

        internal CloseActionDialog()
        {
            InitializeComponent();
        }

        private void OnHideClick(object sender, RoutedEventArgs e)
        {
            SelectedAction = "hide";
            DialogResult = true;
            Close();
        }

        private void OnExitClick(object sender, RoutedEventArgs e)
        {
            SelectedAction = "exit";
            DialogResult = true;
            Close();
        }

        private void OnCancelClick(object sender, RoutedEventArgs e)
        {
            SelectedAction = null;
            DialogResult = false;
            Close();
        }

        private void OnHeaderMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton == MouseButton.Left && e.ButtonState == MouseButtonState.Pressed)
            {
                try { DragMove(); } catch { }
            }
        }

        private void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                OnCancelClick(sender, e);
            }
        }
    }
}
