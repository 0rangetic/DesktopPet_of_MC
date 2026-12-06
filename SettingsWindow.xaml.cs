using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using ModernWpf;

namespace DesktopPet.Wpf
{
    public partial class SettingsWindow : Window
    {
        private readonly DesktopPetController controller;
        private bool syncingAccentCombo;

        public bool AllowClose { get; set; }

        internal SettingsWindow(DesktopPetController controller)
        {
            this.controller = controller;
            InitializeComponent();
            RootHost.Children.Add(new DesktopPetView(controller));
            UpdateThemeButtonText();
            SyncAccentCombo(controller.Config.UiAccentMode);
            ThemeManager.Current.ActualApplicationThemeChanged += (s, e) => UpdateThemeButtonText();
            controller.ConfigChanged += cfg => Dispatcher.BeginInvoke(new Action(() => SyncAccentCombo(cfg.UiAccentMode)));
        }

        private void SyncAccentCombo(string mode)
        {
            if (AccentModeCombo == null) return;
            syncingAccentCombo = true;
            try
            {
                string target = string.IsNullOrWhiteSpace(mode) ? "album" : mode.Trim();
                ComboBoxItem matched = null;
                foreach (var obj in AccentModeCombo.Items)
                {
                    if (obj is ComboBoxItem item && string.Equals(Convert.ToString(item.Tag), target, StringComparison.OrdinalIgnoreCase))
                    {
                        matched = item;
                        break;
                    }
                }
                AccentModeCombo.SelectedItem = matched ?? AccentModeCombo.Items[0];
            }
            finally
            {
                syncingAccentCombo = false;
            }
        }

        private void OnAccentModeChanged(object sender, SelectionChangedEventArgs e)
        {
            if (syncingAccentCombo || controller == null) return;
            if (AccentModeCombo.SelectedItem is ComboBoxItem item)
            {
                string mode = Convert.ToString(item.Tag);
                var cfg = controller.Config;
                if (!string.Equals(cfg.UiAccentMode, mode, StringComparison.OrdinalIgnoreCase))
                {
                    cfg.UiAccentMode = mode;
                    controller.ApplyConfig(cfg, true);
                }
            }
        }

        private void OnThemeToggleClick(object sender, RoutedEventArgs e)
        {
            (Application.Current as App)?.ToggleTheme();
            UpdateThemeButtonText();
        }

        private void OnOpenLogClick(object sender, RoutedEventArgs e)
        {
            LogWindow.ShowWindow(this);
        }

        private void UpdateThemeButtonText()
        {
            if (ThemeToggleButton == null) return;
            bool isDark = ThemeManager.Current.ActualApplicationTheme == ApplicationTheme.Dark;
            ThemeToggleButton.Content = isDark ? "☀ 浅色模式" : "🌙 深色模式";
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!AllowClose)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            base.OnClosing(e);
        }
    }
}
