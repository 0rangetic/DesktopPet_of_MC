using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ModernWpf;

namespace DesktopPet.Wpf
{
    public partial class PetQuickMenuWindow : Window
    {
        internal sealed class QuickActionOption
        {
            public string Label { get; set; }
            public bool IsSelected { get; set; }
            public string Group { get; set; }
            public string TagKey { get; set; }
            public bool IsHeader { get; set; }
            public Action OnClick { get; set; }
        }

        private readonly string mcSavePath;
        private readonly Func<McMaidSnapshot> getSnapshot;
        private readonly Func<List<McSnackItem>> getSnacks;
        private readonly Func<string, Task<McFeedResult>> feedSnackAsync;
        private readonly Func<List<QuickActionOption>> getPoseOptions;
        private readonly Func<List<QuickActionOption>> getMoreOptions;
        private readonly Func<string> getFocusLabel;
        private readonly bool isPomodoroActive;
        private readonly System.Windows.Threading.DispatcherTimer moreHoverTimer;
        private bool suppressDeactivateClose;
        private int snackListGeneration;

        internal Action ChatRequested;
        internal Action ToggleSceneRequested;
        internal Action PomodoroToggleRequested;
        internal Action PomodoroExtendRequested;
        internal Action PomodoroResetRequested;
        internal Action SettingsRequested;
        internal Action SpawnPetRequested;
        internal Action HidePetRequested;

        internal PetQuickMenuWindow(
            string petDisplayName,
            string mcSavePath,
            bool sceneEnabled,
            bool canToggleScene,
            Func<string> getFocusLabel,
            Func<McMaidSnapshot> getSnapshot,
            Func<List<McSnackItem>> getSnacks,
            Func<string, Task<McFeedResult>> feedSnackAsync,
            Func<List<QuickActionOption>> getPoseOptions,
            Func<List<QuickActionOption>> getMoreOptions,
            bool isPomodoroActive = false,
            string closeActionMode = "ask")
        {
            this.mcSavePath = mcSavePath;
            this.getFocusLabel = getFocusLabel;
            this.getSnapshot = getSnapshot;
            this.getSnacks = getSnacks;
            this.feedSnackAsync = feedSnackAsync;
            this.getPoseOptions = getPoseOptions;
            this.getMoreOptions = getMoreOptions;
            this.isPomodoroActive = isPomodoroActive;

            InitializeComponent();
            ApplyTheme();
            ThemeEngine.ThemeChanged += OnThemeEngineChanged;

            moreHoverTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(220)
            };
            moreHoverTimer.Tick += (s, e) =>
            {
                moreHoverTimer.Stop();
                if (IsVisible && MainMenuPanel.Visibility == Visibility.Visible && MoreFooterBtn != null && MoreFooterBtn.IsMouseOver)
                {
                    ShowPanel(MorePanel);
                    RebuildOptionList(MoreListHost, this.getMoreOptions != null ? this.getMoreOptions() : null);
                }
            };

            SceneTileBtn.IsEnabled = canToggleScene;
            SceneTileLabel.Text = sceneEnabled ? "收起场景" : "展开场景";
            string focusText = getFocusLabel != null ? getFocusLabel() : "开始专注";
            FocusTileLabel.Text = focusText;
            if (FocusModeToggleLabel != null) FocusModeToggleLabel.Text = focusText;

            string closeText = "✕ 关闭桌宠";
            if (string.Equals(closeActionMode, "exit", StringComparison.OrdinalIgnoreCase)) closeText = "✕ 退出程序";
            else if (string.Equals(closeActionMode, "hide", StringComparison.OrdinalIgnoreCase)) closeText = "✕ 隐藏桌宠";
            if (ClosePetFooterBtn != null) ClosePetFooterBtn.Content = closeText;
            if (FocusClosePetFooterBtn != null) FocusClosePetFooterBtn.Content = closeText;

            RefreshStatusCard(petDisplayName, getSnapshot != null ? getSnapshot() : null);
            if (isPomodoroActive)
            {
                if (StatusBadgeText != null) StatusBadgeText.Text = "专注中";
                ShowPanel(PomodoroFocusPanel);
            }
            else
            {
                ShowPanel(MainMenuPanel);
            }
        }

        private void OnThemeEngineChanged()
        {
            Dispatcher.BeginInvoke(new Action(ApplyTheme));
        }

        protected override void OnClosed(EventArgs e)
        {
            moreHoverTimer?.Stop();
            ThemeEngine.ThemeChanged -= OnThemeEngineChanged;
            base.OnClosed(e);
        }

        private static bool IsDarkTheme()
        {
            return ThemeManager.Current.ActualApplicationTheme == ApplicationTheme.Dark;
        }

        private void ApplyTheme()
        {
            var p = ThemeEngine.CurrentPreset ?? ThemeEngine.Presets[0];
            Color accent = ThemeEngine.CurrentEffectiveAccent;
            bool isDark = p.IsDark;

            Resources["QmRootBg"] = new SolidColorBrush(p.QmRootBg);
            Resources["QmRootBorder"] = new SolidColorBrush(p.QmRootBorder);
            Resources["QmCardBg"] = new SolidColorBrush(p.SubCardBg);
            Resources["QmBarTrackBg"] = new SolidColorBrush(isDark ? Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x18, p.TextPrimary.R, p.TextPrimary.G, p.TextPrimary.B));
            Resources["QmTileBg"] = new SolidColorBrush(p.QmTileBg);
            Resources["QmTileBorder"] = new SolidColorBrush(p.SubCardBorder);
            Resources["QmTileHoverBg"] = new SolidColorBrush(isDark ? Color.FromArgb(0x38, accent.R, accent.G, accent.B) : ThemeEngine.MixColor(accent, Colors.White, 0.14));
            Resources["QmTileHoverBorder"] = new SolidColorBrush(Color.FromArgb(isDark ? (byte)0x80 : (byte)0x68, accent.R, accent.G, accent.B));
            Resources["QmTilePressBg"] = new SolidColorBrush(isDark ? Color.FromArgb(0x24, accent.R, accent.G, accent.B) : ThemeEngine.MixColor(accent, Colors.White, 0.22));
            Resources["QmFooterBg"] = new SolidColorBrush(isDark ? Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x0E, p.TextPrimary.R, p.TextPrimary.G, p.TextPrimary.B));
            Resources["QmFooterHoverBg"] = new SolidColorBrush(isDark ? Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x1A, p.TextPrimary.R, p.TextPrimary.G, p.TextPrimary.B));
            Resources["QmSubBtnBg"] = new SolidColorBrush(p.QmTileBg);
            Resources["QmSubBtnHoverBg"] = new SolidColorBrush(p.QmTileHoverBg);
            Resources["QmTextPrimary"] = new SolidColorBrush(p.TextPrimary);
            Resources["QmTextSecondary"] = new SolidColorBrush(p.TextSecondary);
            Resources["QmTextMuted"] = new SolidColorBrush(p.TextMuted);
            Resources["QmFavLabel"] = new SolidColorBrush(isDark ? Color.FromRgb(0xF9, 0xA8, 0xD4) : Color.FromRgb(0xC2, 0x29, 0x67));
            Resources["QmHungerLabel"] = new SolidColorBrush(isDark ? Color.FromRgb(0xFC, 0xD3, 0x4D) : Color.FromRgb(0xB4, 0x53, 0x09));
            Resources["QmHpLabel"] = new SolidColorBrush(isDark ? Color.FromRgb(0x86, 0xEF, 0xAC) : Color.FromRgb(0x15, 0x80, 0x3D));
            if (RootShadow != null)
            {
                RootShadow.Opacity = p.FloatingShadowOpacity;
            }
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public int dwFlags;
        }

        private Rect GetWorkAreaDipAt(Point dipPoint)
        {
            try
            {
                DpiScale dpi = VisualTreeHelper.GetDpi(this);
                double sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
                double sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
                var pt = new POINT { X = (int)Math.Round(dipPoint.X * sx), Y = (int)Math.Round(dipPoint.Y * sy) };
                IntPtr mon = MonitorFromPoint(pt, 2 /* MONITOR_DEFAULTTONEAREST */);
                var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
                if (mon != IntPtr.Zero && GetMonitorInfo(mon, ref mi))
                {
                    return new Rect(
                        mi.rcWork.Left / sx,
                        mi.rcWork.Top / sy,
                        (mi.rcWork.Right - mi.rcWork.Left) / sx,
                        (mi.rcWork.Bottom - mi.rcWork.Top) / sy);
                }
            }
            catch { }
            return SystemParameters.WorkArea;
        }

        public void PositionNear(Point screenPoint)
        {
            UpdateLayout();
            double w = ActualWidth > 0 ? ActualWidth : 292;
            double h = ActualHeight > 0 ? ActualHeight : 300;
            Rect work = GetWorkAreaDipAt(screenPoint);

            double left = screenPoint.X + 10;
            if (left + w > work.Right - 8) left = screenPoint.X - w - 10;
            if (left < work.Left + 8) left = work.Left + 8;

            double top = screenPoint.Y - h * 0.35;
            if (top + h > work.Bottom - 8) top = work.Bottom - h - 8;
            if (top < work.Top + 8) top = work.Top + 8;

            Left = left;
            Top = top;
        }

        private void RefreshStatusCard(string fallbackPetName, McMaidSnapshot snap)
        {
            bool isDark = IsDarkTheme();
            if (snap == null)
            {
                PetTitleText.Text = string.IsNullOrWhiteSpace(fallbackPetName) ? "桌宠" : fallbackPetName;
                StatusBadge.Background = new SolidColorBrush(isDark ? Color.FromArgb(45, 148, 163, 184) : Color.FromArgb(36, 100, 116, 139));
                StatusBadgeText.Text = "未绑定 MC";
                StatusBadgeText.Foreground = new SolidColorBrush(isDark ? Color.FromRgb(203, 213, 225) : Color.FromRgb(71, 85, 105));
                MaidBarsPanel.Visibility = Visibility.Collapsed;
                UnboundHintText.Visibility = Visibility.Visible;
                return;
            }

            MaidBarsPanel.Visibility = Visibility.Visible;
            UnboundHintText.Visibility = Visibility.Collapsed;

            string title = !string.IsNullOrWhiteSpace(snap.Name) ? snap.Name
                : (!string.IsNullOrWhiteSpace(snap.ModelId) ? snap.ModelId.Replace("geckolib:", "") : fallbackPetName);
            PetTitleText.Text = title;

            if (snap.FromLiveBridge)
            {
                StatusBadge.Background = new SolidColorBrush(isDark ? Color.FromArgb(65, 34, 197, 94) : Color.FromArgb(40, 22, 163, 74));
                StatusBadgeText.Text = "MC 在线";
                StatusBadgeText.Foreground = new SolidColorBrush(isDark ? Color.FromRgb(134, 239, 172) : Color.FromRgb(21, 128, 61));
            }
            else
            {
                StatusBadge.Background = new SolidColorBrush(isDark ? Color.FromArgb(55, 56, 189, 248) : Color.FromArgb(38, 2, 132, 199));
                StatusBadgeText.Text = "桌面陪伴中";
                StatusBadgeText.Foreground = new SolidColorBrush(isDark ? Color.FromRgb(186, 230, 253) : Color.FromRgb(3, 105, 161));
            }

            int nextThreshold = snap.FavorabilityLevel >= 3 ? 384 : (snap.FavorabilityLevel == 2 ? 384 : (snap.FavorabilityLevel == 1 ? 192 : 64));
            double favRatio = Math.Max(0.0, Math.Min(1.0, snap.Favorability / (double)nextThreshold));
            FavBarFillCol.Width = new GridLength(favRatio, GridUnitType.Star);
            FavBarRestCol.Width = new GridLength(Math.Max(0.0, 1.0 - favRatio), GridUnitType.Star);
            FavValueText.Text = string.Format(CultureInfo.InvariantCulture, "Lv{0} {1}/{2}", snap.FavorabilityLevel, snap.Favorability, nextThreshold);

            double hungerRatio = Math.Max(0.0, Math.Min(1.0, snap.Hunger / 20.0));
            HungerBarFillCol.Width = new GridLength(hungerRatio, GridUnitType.Star);
            HungerBarRestCol.Width = new GridLength(Math.Max(0.0, 1.0 - hungerRatio), GridUnitType.Star);
            HungerBarFill.Background = snap.Hunger <= 4
                ? new SolidColorBrush(Color.FromRgb(239, 68, 68))
                : new SolidColorBrush(Color.FromRgb(245, 158, 11));
            HungerValueText.Text = snap.Hunger + "/20";

            double maxHp = Math.Max(snap.MaxHealth > 0 ? snap.MaxHealth : 20.0, snap.Health);
            double hpRatio = Math.Max(0.0, Math.Min(1.0, snap.Health / maxHp));
            HpBarFillCol.Width = new GridLength(hpRatio, GridUnitType.Star);
            HpBarRestCol.Width = new GridLength(Math.Max(0.0, 1.0 - hpRatio), GridUnitType.Star);
            HpValueText.Text = string.Format(CultureInfo.InvariantCulture, "{0:0.#}/{1:0.#}", snap.Health, maxHp);
        }

        private static UIElement CreateSnackIconImage(string itemId, System.Windows.Media.Imaging.BitmapImage bmp)
        {
            var img = new Image
            {
                Source = bmp,
                Width = 22,
                Height = 22,
                Stretch = Stretch.Uniform
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.NearestNeighbor);
            if ((itemId ?? "").IndexOf("enchanted_", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                img.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Color.FromRgb(192, 132, 252),
                    BlurRadius = 8,
                    ShadowDepth = 0,
                    Opacity = 0.9
                };
            }
            return img;
        }

        private void RebuildSnackList()
        {
            int gen = ++snackListGeneration;
            SnackListHost.Children.Clear();
            var snacks = getSnacks != null ? getSnacks() : new List<McSnackItem>();
            int total = snacks.Sum(s => s.Count);
            PantryCountText.Text = "共 " + total + " 份";

            if (snacks.Count == 0)
            {
                EmptySnackHint.Visibility = Visibility.Visible;
                return;
            }
            EmptySnackHint.Visibility = Visibility.Collapsed;

            bool isDark = IsDarkTheme();
            var pendingIcons = new List<Tuple<string, Border>>();
            foreach (var snack in snacks)
            {
                string capturedId = snack.ItemId;
                int favGain = Math.Max(1, snack.Nutrition / 2);

                var row = new Border
                {
                    Background = new SolidColorBrush(isDark ? Color.FromArgb(32, 255, 255, 255) : Color.FromArgb(200, 243, 245, 248)),
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(9, 7, 9, 7),
                    Margin = new Thickness(0, 0, 0, 6)
                };

                var dock = new DockPanel();

                // 左侧食物图标（优先命中缓存的 MC 贴图，未命中先用 Emoji 占位并异步批量预加载）
                var iconBox = new Border
                {
                    Width = 28,
                    Height = 28,
                    CornerRadius = new CornerRadius(6),
                    Background = new SolidColorBrush(isDark ? Color.FromArgb(26, 255, 255, 255) : Color.FromArgb(20, 0, 0, 0)),
                    Margin = new Thickness(0, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                bool isCached;
                var bmp = McMaidSyncService.TryGetCachedMcItemIcon(snack.ItemId, out isCached);
                if (bmp != null)
                {
                    iconBox.Child = CreateSnackIconImage(snack.ItemId, bmp);
                }
                else
                {
                    iconBox.Child = new TextBlock
                    {
                        Text = McMaidSyncService.GetFallbackFoodEmoji(snack.ItemId),
                        FontSize = 15,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    if (!isCached && !string.IsNullOrWhiteSpace(mcSavePath))
                    {
                        pendingIcons.Add(Tuple.Create(snack.ItemId, iconBox));
                    }
                }
                DockPanel.SetDock(iconBox, Dock.Left);
                dock.Children.Add(iconBox);

                var feedBtn = new Button
                {
                    Content = "投喂",
                    Padding = new Thickness(10, 4, 10, 4),
                    FontSize = 11.5,
                    Style = (Style)FindResource("FooterBtnStyle"),
                    Background = new SolidColorBrush(isDark ? Color.FromArgb(95, 245, 158, 11) : Color.FromRgb(217, 119, 6)),
                    Foreground = Brushes.White,
                    VerticalAlignment = VerticalAlignment.Center
                };
                DockPanel.SetDock(feedBtn, Dock.Right);
                feedBtn.Click += async delegate
                {
                    if (feedSnackAsync == null) return;
                    suppressDeactivateClose = true;
                    feedBtn.IsEnabled = false;
                    try
                    {
                        var res = await feedSnackAsync(capturedId);
                        if (res != null && res.Success)
                        {
                            RefreshStatusCard(PetTitleText.Text, res.UpdatedSnapshot ?? (getSnapshot != null ? getSnapshot() : null));
                            RebuildSnackList();
                        }
                    }
                    catch (Exception ex)
                    {
                        DesktopPetLogger.Error("快捷菜单", "投喂零食异常", ex);
                    }
                    finally
                    {
                        suppressDeactivateClose = false;
                        feedBtn.IsEnabled = true;
                    }
                };
                dock.Children.Add(feedBtn);

                var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                info.Children.Add(new TextBlock
                {
                    Text = snack.DisplayName + " ×" + snack.Count,
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = new SolidColorBrush(isDark ? Color.FromRgb(248, 250, 252) : Color.FromRgb(30, 36, 43)),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                info.Children.Add(new TextBlock
                {
                    Text = "+" + snack.Nutrition + " 饱食 · +" + favGain + " 好感",
                    FontSize = 10.5,
                    Foreground = new SolidColorBrush(isDark ? Color.FromRgb(253, 224, 71) : Color.FromRgb(180, 83, 9)),
                    Margin = new Thickness(0, 1, 0, 0)
                });
                dock.Children.Add(info);

                row.Child = dock;
                SnackListHost.Children.Add(row);
            }

            if (pendingIcons.Count > 0)
            {
                string capturedSavePath = mcSavePath;
                var missingIds = pendingIcons.Select(p => p.Item1).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                Task.Run(() => McMaidSyncService.PreloadMcItemIcons(missingIds, capturedSavePath))
                    .ContinueWith(_ =>
                    {
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (gen != snackListGeneration || !IsLoaded) return;
                            foreach (var pair in pendingIcons)
                            {
                                bool cachedFlag;
                                var loadedBmp = McMaidSyncService.TryGetCachedMcItemIcon(pair.Item1, out cachedFlag);
                                if (loadedBmp != null)
                                {
                                    pair.Item2.Child = CreateSnackIconImage(pair.Item1, loadedBmp);
                                }
                            }
                        }));
                    });
            }
        }

        /// <summary>过滤所有 Unicode Emoji、变体选择符与零宽连接符，防止 WPF 渲染成黑白轮廓。</summary>
        internal static string StripEmoji(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var sb = new System.Text.StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (char.IsHighSurrogate(ch))
                {
                    if (i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) i++;
                    continue;
                }
                if (char.IsLowSurrogate(ch)) continue;
                int code = ch;
                if (code == 0x200D || code == 0xFE0E || code == 0xFE0F || code == 0x20E3) continue;
                if (code >= 0x2600 && code <= 0x27BF) continue; // 杂项符号与装饰符
                if (code >= 0x2B00 && code <= 0x2BFF) continue; // 杂项符号箭头
                if (code == 0x21BA || code == 0x21BB || code == 0x23F0 || code == 0x23F1 || code == 0x23F3 || code == 0x23F9 || code == 0x23FA || code == 0x231A || code == 0x231B) continue;
                sb.Append(ch);
            }
            string cleaned = sb.ToString().Trim();
            while (cleaned.Contains("  ")) cleaned = cleaned.Replace("  ", " ");
            return cleaned;
        }

        private static Brush CreateLightOrbBrush(string key)
        {
            var brush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 1)
            };
            switch ((key ?? "").ToLowerInvariant())
            {
                case "day":
                    brush.GradientStops.Add(new GradientStop(Color.FromRgb(0xFF, 0xF5, 0xCC), 0.0));
                    brush.GradientStops.Add(new GradientStop(Color.FromRgb(0xF6, 0xB7, 0x3C), 1.0));
                    break;
                case "sunset":
                    brush.GradientStops.Add(new GradientStop(Color.FromRgb(0xFF, 0xB4, 0x8A), 0.0));
                    brush.GradientStops.Add(new GradientStop(Color.FromRgb(0xEC, 0x6A, 0x9C), 1.0));
                    break;
                case "night":
                    brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x52, 0x63, 0xC8), 0.0));
                    brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x2B, 0x22, 0x56), 1.0));
                    break;
                default: // auto
                    brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x88, 0xC9, 0xFF), 0.0));
                    brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x7C, 0x6C, 0xE6), 1.0));
                    break;
            }
            brush.Freeze();
            return brush;
        }

        private void RebuildOptionList(StackPanel host, List<QuickActionOption> options)
        {
            host.Children.Clear();
            if (options == null || options.Count == 0) return;

            var p = ThemeEngine.CurrentPreset ?? ThemeEngine.Presets[0];
            bool isDark = p.IsDark;
            Color accent = ThemeEngine.CurrentEffectiveAccent;
            var softBg = Application.Current.TryFindResource("PetAccentSoftBrush") as Brush
                ?? new SolidColorBrush(isDark ? Color.FromArgb(65, accent.R, accent.G, accent.B) : Color.FromArgb(40, accent.R, accent.G, accent.B));
            var softFg = Application.Current.TryFindResource("PetOnAccentSoftBrush") as Brush;
            var softBorder = Application.Current.TryFindResource("PetAccentBorderBrush") as Brush;
            var accentBrush = Application.Current.TryFindResource("PetAccentBrush") as Brush
                ?? new SolidColorBrush(accent);
            var mutedBrush = TryFindResource("QmTextMuted") as Brush
                ?? new SolidColorBrush(p.TextMuted);

            var lightOptions = options.Where(o => string.Equals(o.Group, "lighting", StringComparison.OrdinalIgnoreCase)).ToList();
            if (lightOptions.Count > 0)
            {
                host.Children.Add(new TextBlock
                {
                    Text = "光影氛围",
                    FontSize = 11,
                    Foreground = mutedBrush,
                    Margin = new Thickness(2, 0, 0, 5)
                });
                var grid = new System.Windows.Controls.Primitives.UniformGrid
                {
                    Columns = 2,
                    Margin = new Thickness(0, 0, 0, 8)
                };
                for (int i = 0; i < lightOptions.Count; i++)
                {
                    var opt = lightOptions[i];
                    var captured = opt;
                    var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                    row.Children.Add(new System.Windows.Shapes.Ellipse
                    {
                        Width = 10,
                        Height = 10,
                        Fill = CreateLightOrbBrush(opt.TagKey),
                        Margin = new Thickness(0, 0, 7, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    });
                    row.Children.Add(new TextBlock
                    {
                        Text = StripEmoji(opt.Label),
                        FontSize = 12,
                        VerticalAlignment = VerticalAlignment.Center,
                        FontWeight = opt.IsSelected ? FontWeights.SemiBold : FontWeights.Normal
                    });

                    var btn = new Button
                    {
                        Style = (Style)FindResource("SubListBtnStyle"),
                        Content = row,
                        Padding = new Thickness(10, 7, 8, 7),
                        Margin = new Thickness((i % 2 == 0) ? 0 : 3, 0, (i % 2 == 0) ? 3 : 0, 6)
                    };
                    if (opt.IsSelected)
                    {
                        btn.Background = softBg;
                        if (softFg != null) btn.Foreground = softFg;
                        if (softBorder != null)
                        {
                            btn.BorderBrush = softBorder;
                            btn.BorderThickness = new Thickness(1);
                        }
                    }
                    btn.Click += delegate
                    {
                        Close();
                        captured.OnClick?.Invoke();
                    };
                    grid.Children.Add(btn);
                }
                host.Children.Add(grid);
            }

            foreach (var opt in options.Where(o => !string.Equals(o.Group, "lighting", StringComparison.OrdinalIgnoreCase)))
            {
                if (opt.IsHeader)
                {
                    host.Children.Add(new TextBlock
                    {
                        Text = opt.Label,
                        FontSize = 10.5,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = (Brush)FindResource("QmTextMuted"),
                        Margin = new Thickness(6, host.Children.Count > 0 ? 8 : 2, 6, 3)
                    });
                    continue;
                }
                var captured = opt;
                bool isDanger = string.Equals(opt.TagKey, "danger", StringComparison.OrdinalIgnoreCase);

                var dot = new System.Windows.Shapes.Ellipse
                {
                    Width = 6,
                    Height = 6,
                    Margin = new Thickness(0, 0, 9, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                if (opt.IsSelected)
                {
                    dot.Fill = accentBrush;
                }
                else if (isDanger)
                {
                    dot.Fill = new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44));
                }
                else
                {
                    dot.Fill = new SolidColorBrush(Color.FromArgb(0x88, p.TextMuted.R, p.TextMuted.G, p.TextMuted.B));
                }

                var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                content.Children.Add(dot);
                content.Children.Add(new TextBlock
                {
                    Text = StripEmoji(opt.Label),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    FontWeight = opt.IsSelected ? FontWeights.SemiBold : FontWeights.Normal
                });

                var btn = new Button
                {
                    Style = (Style)FindResource("SubListBtnStyle"),
                    Content = content
                };
                if (opt.IsSelected)
                {
                    btn.Background = softBg;
                    if (softFg != null) btn.Foreground = softFg;
                    if (softBorder != null)
                    {
                        btn.BorderBrush = softBorder;
                        btn.BorderThickness = new Thickness(1);
                    }
                }
                else if (isDanger)
                {
                    btn.Foreground = new SolidColorBrush(isDark ? Color.FromRgb(0xFC, 0xA5, 0xA5) : Color.FromRgb(0xC8, 0x28, 0x28));
                }
                btn.Click += delegate
                {
                    Close();
                    captured.OnClick?.Invoke();
                };
                host.Children.Add(btn);
            }
        }

        private void ShowPanel(StackPanel target)
        {
            MainMenuPanel.Visibility = target == MainMenuPanel ? Visibility.Visible : Visibility.Collapsed;
            if (PomodoroFocusPanel != null)
                PomodoroFocusPanel.Visibility = target == PomodoroFocusPanel ? Visibility.Visible : Visibility.Collapsed;
            FeedPanel.Visibility = target == FeedPanel ? Visibility.Visible : Visibility.Collapsed;
            PosePanel.Visibility = target == PosePanel ? Visibility.Visible : Visibility.Collapsed;
            MorePanel.Visibility = target == MorePanel ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnMoreBtnMouseEnter(object sender, MouseEventArgs e)
        {
            if (moreHoverTimer != null && MainMenuPanel.Visibility == Visibility.Visible)
            {
                moreHoverTimer.Stop();
                moreHoverTimer.Start();
            }
        }

        private void OnMoreBtnMouseLeave(object sender, MouseEventArgs e)
        {
            moreHoverTimer?.Stop();
        }

        private void OnPomodoroExtendClick(object sender, RoutedEventArgs e)
        {
            Close();
            PomodoroExtendRequested?.Invoke();
        }

        private void OnPomodoroResetClick(object sender, RoutedEventArgs e)
        {
            Close();
            PomodoroResetRequested?.Invoke();
        }

        private void OnFeedTileClick(object sender, RoutedEventArgs e)
        {
            ShowPanel(FeedPanel);
            RebuildSnackList();
        }

        private void OnPoseTileClick(object sender, RoutedEventArgs e)
        {
            ShowPanel(PosePanel);
            RebuildOptionList(PoseListHost, getPoseOptions != null ? getPoseOptions() : null);
        }

        private void OnMoreMenuClick(object sender, RoutedEventArgs e)
        {
            ShowPanel(MorePanel);
            RebuildOptionList(MoreListHost, getMoreOptions != null ? getMoreOptions() : null);
        }

        private void OnBackToMainClick(object sender, RoutedEventArgs e)
        {
            ShowPanel(MainMenuPanel);
        }

        private void OnChatTileClick(object sender, RoutedEventArgs e) { Close(); ChatRequested?.Invoke(); }
        private void OnSceneTileClick(object sender, RoutedEventArgs e) { Close(); ToggleSceneRequested?.Invoke(); }

        private void OnPomodoroTileClick(object sender, RoutedEventArgs e)
        {
            PomodoroToggleRequested?.Invoke();
            Close();
        }

        private void OnSettingsTileClick(object sender, RoutedEventArgs e) { Close(); SettingsRequested?.Invoke(); }
        private void OnSpawnPetClick(object sender, RoutedEventArgs e) { Close(); SpawnPetRequested?.Invoke(); }
        private void OnHidePetClick(object sender, RoutedEventArgs e) { Close(); HidePetRequested?.Invoke(); }

        private void OnWindowDeactivated(object sender, EventArgs e)
        {
            if (suppressDeactivateClose) return;
            try { Close(); } catch { }
        }

        private void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                try { Close(); } catch { }
            }
        }
    }
}
