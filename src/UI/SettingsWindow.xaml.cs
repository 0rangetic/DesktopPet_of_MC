using System;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ModernWpf;

namespace DesktopPet.Wpf
{
    public partial class SettingsWindow : Window
    {
        private readonly DesktopPetController controller;
        private readonly DesktopPetView settingsView;
        private readonly Action<DesktopPetConfig> onConfigChanged;
        private bool syncingThemeCombo;
        private bool syncingAccentCombo;
        private bool syncingDynamicBg;
        private bool updatingAccentText;
        private Color customAccentColor = Color.FromRgb(0x3B, 0x8C, 0xE8);

        public bool AllowClose { get; set; }

        internal SettingsWindow(DesktopPetController controller)
        {
            this.controller = controller;
            InitializeComponent();
            settingsView = new DesktopPetView(controller);
            RootHost.Children.Add(settingsView);
            settingsView.CurrentCardChanged += OnCurrentCardChanged;
            UpdateNavHighlight("CardAppearance");
            SyncThemePresetCombo(controller.Config.UiThemePreset);
            SyncAccentCombo(controller.Config.UiAccentMode);
            SyncDynamicBgCheck(controller.Config.UiDynamicBackground);
            UpdateThemeButtonText();
            UpdateLiquidBackdropState();
            ThemeEngine.ThemeChanged += OnThemeEngineChanged;
            onConfigChanged = cfg => Dispatcher.BeginInvoke(new Action(() =>
            {
                SyncThemePresetCombo(cfg.UiThemePreset);
                SyncAccentCombo(cfg.UiAccentMode);
                SyncDynamicBgCheck(cfg.UiDynamicBackground);
                UpdateThemeButtonText();
                UpdateLiquidBackdropState();
            }));
            controller.ConfigChanged += onConfigChanged;
            IsVisibleChanged += (s, e) =>
            {
                settingsView?.SetActive(IsVisible);
                UpdateLiquidBackdropState();
                if (!IsVisible) MinecraftSkinRenderer.CompactLohIfIdle();
            };
            StateChanged += (s, e) => UpdateLiquidBackdropState();
        }

        protected override void OnClosed(EventArgs e)
        {
            ThemeEngine.ThemeChanged -= OnThemeEngineChanged;
            if (controller != null && onConfigChanged != null)
                controller.ConfigChanged -= onConfigChanged;
            base.OnClosed(e);
        }

        private void OnThemeEngineChanged()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                UpdateThemeButtonText();
                UpdateLiquidBackdropState();
            }));
        }

        private void SyncDynamicBgCheck(bool enabled)
        {
            if (DynamicBgCheck == null) return;
            syncingDynamicBg = true;
            try
            {
                DynamicBgCheck.IsChecked = enabled;
            }
            finally
            {
                syncingDynamicBg = false;
            }
        }

        private void OnDynamicBgChanged(object sender, RoutedEventArgs e)
        {
            if (syncingDynamicBg || controller == null) return;
            bool enabled = DynamicBgCheck.IsChecked == true;
            (Application.Current as App)?.SetDynamicBackground(enabled);
            UpdateLiquidBackdropState();
        }

        private void UpdateLiquidBackdropState()
        {
            if (LiquidBackdrop == null) return;
            bool enabled = controller != null ? controller.Config.UiDynamicBackground : ThemeEngine.IsDynamicBackgroundEnabled;
            LiquidBackdrop.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
            LiquidBackdrop.SetRunning(enabled && IsVisible && WindowState != WindowState.Minimized);
        }

        // ===== 设置页导航 =====

        private void OnNavItemClick(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            if (btn == null || settingsView == null) return;
            var cardName = btn.Tag as string;
            if (string.IsNullOrEmpty(cardName)) return;
            settingsView.ScrollToCard(cardName);
        }

        private void OnCurrentCardChanged(string cardName)
        {
            Dispatcher.BeginInvoke(new Action(() => UpdateNavHighlight(cardName)));
        }

        private void UpdateNavHighlight(string cardName)
        {
            var active = TryFindResource("NavItemActiveStyle") as Style;
            var normal = TryFindResource("NavItemStyle") as Style;
            if (active == null || normal == null) return;

            foreach (var btn in new[] { NavAppearance, NavRhythm, NavPomodoro, NavAi, NavLife, NavMc })
            {
                if (btn == null) continue;
                bool isCurrent = string.Equals(btn.Tag as string, cardName, StringComparison.Ordinal);
                btn.Style = isCurrent ? active : normal;
            }
        }

        private void SyncThemePresetCombo(string presetId)
        {
            if (ThemePresetCombo == null) return;
            syncingThemeCombo = true;
            try
            {
                string target = ThemeEngine.NormalizePresetId(presetId);
                foreach (var obj in ThemePresetCombo.Items)
                {
                    if (obj is ComboBoxItem item &&
                        string.Equals(Convert.ToString(item.Tag), target, StringComparison.OrdinalIgnoreCase))
                    {
                        ThemePresetCombo.SelectedItem = item;
                        return;
                    }
                }
                if (ThemePresetCombo.Items.Count > 0) ThemePresetCombo.SelectedIndex = 0;
            }
            finally
            {
                syncingThemeCombo = false;
            }
        }

        private void OnThemePresetChanged(object sender, SelectionChangedEventArgs e)
        {
            if (syncingThemeCombo || controller == null) return;
            if (ThemePresetCombo.SelectedItem is ComboBoxItem item)
            {
                string presetId = Convert.ToString(item.Tag);
                (Application.Current as App)?.ApplyThemePreset(presetId);
            }
        }

        private void SyncAccentCombo(string mode)
        {
            if (AccentModeCombo == null) return;
            syncingAccentCombo = true;
            try
            {
                string target = string.IsNullOrWhiteSpace(mode) || string.Equals(mode, "album", StringComparison.OrdinalIgnoreCase)
                    ? "theme"
                    : mode.Trim();
                ComboBoxItem matched = null;
                ComboBoxItem customItem = null;
                foreach (var obj in AccentModeCombo.Items)
                {
                    if (obj is ComboBoxItem item)
                    {
                        string tag = Convert.ToString(item.Tag);
                        if (string.Equals(tag, "custom", StringComparison.OrdinalIgnoreCase))
                        {
                            customItem = item;
                        }
                        else if (string.Equals(tag, target, StringComparison.OrdinalIgnoreCase))
                        {
                            matched = item;
                            break;
                        }
                    }
                }

                if (matched != null)
                {
                    AccentModeCombo.SelectedItem = matched;
                    SetCustomPanelVisible(false);
                }
                else if (TryParseAccentHex(target, out Color parsed))
                {
                    customAccentColor = parsed;
                    AccentModeCombo.SelectedItem = customItem ?? AccentModeCombo.Items[0];
                    SetCustomPanelVisible(true);
                    if (AccentHexBox != null && AccentHexBox.IsKeyboardFocusWithin)
                        UpdateAccentSwatch();
                    else
                        UpdateAccentPreview();
                }
                else
                {
                    AccentModeCombo.SelectedItem = AccentModeCombo.Items[0];
                    SetCustomPanelVisible(false);
                }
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
                if (string.Equals(mode, "custom", StringComparison.OrdinalIgnoreCase))
                {
                    SetCustomPanelVisible(true);
                    UpdateAccentPreview();
                    string hex = FormatHex(customAccentColor);
                    ApplyAccentHex(hex);
                    return;
                }

                SetCustomPanelVisible(false);
                var cfg = controller.Config;
                if (!string.Equals(cfg.UiAccentMode, mode, StringComparison.OrdinalIgnoreCase))
                {
                    cfg.UiAccentMode = mode;
                    controller.ApplyConfig(cfg, true);
                }
            }
        }

        private void SetCustomPanelVisible(bool visible)
        {
            if (CustomAccentPanel != null)
            {
                CustomAccentPanel.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void OnChooseAccentClick(object sender, RoutedEventArgs e)
        {
            using (var dialog = new System.Windows.Forms.ColorDialog
            {
                FullOpen = true,
                AnyColor = true,
                Color = System.Drawing.Color.FromArgb(customAccentColor.R, customAccentColor.G, customAccentColor.B)
            })
            {
                if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                customAccentColor = Color.FromRgb(dialog.Color.R, dialog.Color.G, dialog.Color.B);
            }

            UpdateAccentPreview();
            ApplyAccentHex(FormatHex(customAccentColor));
        }

        private void OnAccentHexChanged(object sender, TextChangedEventArgs e)
        {
            if (syncingAccentCombo || updatingAccentText || controller == null) return;
            string raw = (AccentHexBox.Text ?? "").Trim();
            string hexDigits = raw.StartsWith("#", StringComparison.Ordinal) ? raw.Substring(1) : raw;
            if (!TryParseAccentHex(raw, out Color parsed))
            {
                AccentHexBox.BorderBrush = new SolidColorBrush(Color.FromRgb(0xE7, 0x6F, 0x51));
                return;
            }

            customAccentColor = parsed;
            AccentHexBox.ClearValue(BorderBrushProperty);
            UpdateAccentSwatch();
            if (hexDigits.Length == 6)
            {
                ApplyAccentHex(FormatHex(parsed));
            }
        }

        private void OnAccentHexLostFocus(object sender, RoutedEventArgs e)
        {
            if (syncingAccentCombo || updatingAccentText) return;
            UpdateAccentPreview();
        }

        private void OnAccentHexKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (TryParseAccentHex(AccentHexBox.Text, out Color parsed))
            {
                customAccentColor = parsed;
                UpdateAccentPreview();
                ApplyAccentHex(FormatHex(parsed));
            }
        }

        private void ApplyAccentHex(string hex)
        {
            if (controller == null) return;
            var cfg = controller.Config;
            if (!string.Equals(cfg.UiAccentMode, hex, StringComparison.OrdinalIgnoreCase))
            {
                cfg.UiAccentMode = hex;
                controller.ApplyConfig(cfg, true);
            }
        }

        private void UpdateAccentPreview()
        {
            UpdateAccentSwatch();
            if (AccentHexBox == null) return;
            updatingAccentText = true;
            try
            {
                AccentHexBox.Text = FormatHex(customAccentColor);
                AccentHexBox.ClearValue(BorderBrushProperty);
            }
            finally
            {
                updatingAccentText = false;
            }
        }

        private void UpdateAccentSwatch()
        {
            if (AccentSwatch != null)
            {
                AccentSwatch.Background = new SolidColorBrush(customAccentColor);
            }
        }

        private static string FormatHex(Color c)
        {
            return string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
        }

        private static bool TryParseAccentHex(string text, out Color color)
        {
            color = default(Color);
            if (string.IsNullOrWhiteSpace(text)) return false;
            string s = text.Trim();
            if (s.StartsWith("#", StringComparison.Ordinal)) s = s.Substring(1);
            if (s.Length == 3)
            {
                s = new string(new[] { s[0], s[0], s[1], s[1], s[2], s[2] });
            }
            if (s.Length != 6) return false;
            if (!int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb)) return false;
            color = Color.FromRgb((byte)((rgb >> 16) & 0xFF), (byte)((rgb >> 8) & 0xFF), (byte)(rgb & 0xFF));
            return true;
        }

        private void OnThemeToggleClick(object sender, RoutedEventArgs e)
        {
            (Application.Current as App)?.ToggleTheme();
            UpdateThemeButtonText();
        }

        private void OnOpenLogClick(object sender, RoutedEventArgs e)
        {
            LogWindow.ShowWindow(null);
        }

        private void UpdateThemeButtonText()
        {
            if (ThemeToggleButton == null) return;
            bool isDark = ThemeEngine.CurrentPreset != null
                ? ThemeEngine.CurrentPreset.IsDark
                : ThemeManager.Current.ActualApplicationTheme == ApplicationTheme.Dark;
            ThemeToggleButton.Content = isDark ? "切浅色" : "切深色";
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
