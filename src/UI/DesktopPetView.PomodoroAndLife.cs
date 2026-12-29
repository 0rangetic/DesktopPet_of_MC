using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
namespace DesktopPet.Wpf
{
    public partial class DesktopPetView
    {
        private string lastLifeBlocksFingerprint = "";

        private void UpdateTargetSongHint(string input)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                TargetSongResolvedText.Text = "未指定自定义文件，专注结束时将播放系统默认提示音。";
                return;
            }
            if (File.Exists(input.Trim()))
            {
                TargetSongResolvedText.Text = "已选择提示音效：" + Path.GetFileName(input.Trim());
            }
            else
            {
                TargetSongResolvedText.Text = "未找到该音频文件，专注结束时将回退播放系统提示音。";
            }
        }

        private void OnPomodoroChanged(PomodoroStateSnapshot snap)
        {
            if (snap == null) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (snap.Phase == PomodoroPhase.Idle)
                {
                    PomodoroClockText.Text = PomodoroStateSnapshot.FormatClock(TimeSpan.FromMinutes(controller.Pomodoro.GetFirstFocusMinutes()));
                    PomodoroPhaseHintText.Text = string.IsNullOrEmpty(snap.StatusHint)
                        ? "随时启动专注，倒计时胶囊将同步显示在桌宠下方。"
                        : snap.StatusHint;
                    PauseResumeButton.Content = "暂停";
                    PauseResumeButton.IsEnabled = false;
                }
                else
                {
                    PomodoroClockText.Text = PomodoroStateSnapshot.FormatClock(snap.Remaining);
                    string label = snap.Phase == PomodoroPhase.Focus ? "正在专注中" : (snap.Phase == PomodoroPhase.LongBreak ? "长休息中" : "短休息中");
                    if (!string.IsNullOrEmpty(snap.StepLabel)) label += " · " + snap.StepLabel;
                    PomodoroPhaseHintText.Text = string.IsNullOrEmpty(snap.StatusHint) ? label : snap.StatusHint;
                    PauseResumeButton.Content = snap.IsPaused ? "▶ 继续" : "暂停";
                    PauseResumeButton.IsEnabled = true;
                }
                TodayStatsText.Text = "今日完成：" + snap.TodayCompleted + " 颗（累计 " + snap.TotalCompleted + "）";
            }));
        }


        private void OnStartFocusClick(object sender, RoutedEventArgs e)
        {
            SavePomodoroInputs();
            if (!controller.Config.Enabled) controller.SetPetEnabled(true, true);
            controller.Pomodoro.StartFocus();
        }

        private void OnPauseResumeClick(object sender, RoutedEventArgs e)
        {
            controller.Pomodoro.TogglePause();
        }

        private void OnStartShortBreakClick(object sender, RoutedEventArgs e)
        {
            SavePomodoroInputs();
            if (!controller.Config.Enabled) controller.SetPetEnabled(true, true);
            controller.Pomodoro.StartBreak(false);
        }

        private void OnResetPomodoroClick(object sender, RoutedEventArgs e)
        {
            controller.Pomodoro.Reset();
        }

        private void OnPomodoroFieldChanged(object sender, RoutedEventArgs e)
        {
            if (syncingUi) return;
            SavePomodoroInputs();
        }

        private void OnPresetChanged(object sender, SelectionChangedEventArgs e)
        {
            if (syncingUi) return;
            var item = PomodoroPresetCombo.SelectedItem as ComboBoxItem;
            string tag = item != null ? Convert.ToString(item.Tag) : "classic";
            CommitConfig(cfg => cfg.PomodoroPreset = tag);
            RefreshPresetHint(tag);
        }

        private void OnExtendFocusClick(object sender, RoutedEventArgs e)
        {
            controller.Pomodoro.ExtendFocus(5);
        }

        private static string BuildCustomStepsText(DesktopPetConfig cfg)
        {
            var steps = cfg.CustomPomodoroSteps ?? new System.Collections.Generic.List<PomodoroStepConfig>();
            if (steps.Count == 0) return "25,5";
            var parts = new System.Collections.Generic.List<string>();
            foreach (var s in steps)
            {
                string p = string.Equals(s.Phase, "short", StringComparison.OrdinalIgnoreCase) ? "S"
                    : string.Equals(s.Phase, "long", StringComparison.OrdinalIgnoreCase) ? "L" : "F";
                parts.Add(p + s.Minutes);
            }
            return string.Join(",", parts);
        }

        private static System.Collections.Generic.List<PomodoroStepConfig> ParseCustomSteps(string text)
        {
            var result = new System.Collections.Generic.List<PomodoroStepConfig>();
            if (string.IsNullOrWhiteSpace(text)) return result;
            string[] parts = text.Split(new[] { ',', '，' }, StringSplitOptions.RemoveEmptyEntries);
            bool expectFocus = true;
            foreach (var raw in parts)
            {
                string token = raw.Trim();
                if (token.Length == 0) continue;
                string phase = expectFocus ? "focus" : "short";
                int minutes;
                char first = char.ToUpperInvariant(token[0]);
                if (first == 'F' || first == 'S' || first == 'L')
                {
                    phase = first == 'F' ? "focus" : first == 'S' ? "short" : "long";
                    token = token.Substring(1).Trim();
                }
                if (int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out minutes) && minutes > 0)
                {
                    result.Add(new PomodoroStepConfig { Phase = phase, Minutes = Math.Min(180, minutes) });
                    expectFocus = false;
                }
            }
            return result;
        }

        private void RefreshPresetHint(string preset)
        {
            if (PresetHintText == null || CustomStepsPanel == null) return;
            CustomStepsPanel.Visibility = string.Equals(preset, "custom", StringComparison.OrdinalIgnoreCase)
                ? Visibility.Visible : Visibility.Collapsed;
            switch (preset)
            {
                case "progressive":
                    PresetHintText.Text = "破冰 10 → 3 → 15 → 3 → 25 → 15，逐步进入状态。";
                    break;
                case "campus45":
                    PresetHintText.Text = "45 分钟专注 + 10 分钟休息，贴合校园作息。";
                    break;
                case "deep52":
                    PresetHintText.Text = "52 分钟心流 + 17 分钟深休（DeskTime 高效节律）。";
                    break;
                case "custom":
                    PresetHintText.Text = "用「F专注/S短休/L长休 + 分钟」逗号分隔，如 F25,S5,F45,L15。";
                    break;
                default:
                    PresetHintText.Text = "经典 25/5，每 4 轮一次长休（时长见下方，可在下方修改）。";
                    break;
            }
        }

        private void SavePomodoroInputs()
        {
            CommitConfig(cfg =>
            {
                int focus, sBreak, lBreak;
                if (int.TryParse(FocusMinutesBox.Text.Trim(), out focus)) cfg.FocusMinutes = focus;
                if (int.TryParse(ShortBreakMinutesBox.Text.Trim(), out sBreak)) cfg.ShortBreakMinutes = sBreak;
                if (int.TryParse(LongBreakMinutesBox.Text.Trim(), out lBreak)) cfg.LongBreakMinutes = lBreak;
                cfg.TargetSongInput = TargetSongBox.Text.Trim();
                var parsed = ParseCustomSteps(CustomStepsBox.Text);
                if (parsed.Count >= 2) cfg.CustomPomodoroSteps = parsed;
            });
            UpdateTargetSongHint(TargetSongBox.Text);
        }

        private void OnFocusEndActionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (syncingUi) return;
            var item = FocusEndActionCombo.SelectedItem as ComboBoxItem;
            string tag = item != null ? Convert.ToString(item.Tag) : "notify_only";
            TargetSongPanel.Visibility = string.Equals(tag, "play_sound", StringComparison.OrdinalIgnoreCase)
                ? Visibility.Visible : Visibility.Collapsed;
            CommitConfig(cfg => cfg.FocusEndAction = tag);
        }

        private void OnBrowseTargetAudioClick(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "选择专注结束后的提示音效",
                Filter = "音频文件|*.wav;*.mp3;*.wma;*.m4a;*.aac|所有文件|*.*"
            };
            if (dlg.ShowDialog() == true)
            {
                TargetSongBox.Text = dlg.FileName;
                SavePomodoroInputs();
            }
        }

        private void OnTestTargetSongClick(object sender, RoutedEventArgs e)
        {
            SavePomodoroInputs();
            string status = controller.Pomodoro.TestAlertSound(TargetSongBox.Text.Trim());
            TargetSongResolvedText.Text = status;
        }


        private void RefreshLifeBlocksUi(DesktopPetConfig cfg)
        {
            if (LifeBlocksHost == null || LifeEnabledCheck == null || LifeFrequencyCombo == null) return;

            LifeEnabledCheck.IsChecked = cfg.LifeScheduleEnabled;
            string freq = (cfg.LifeEventFrequency ?? "low").Trim().ToLowerInvariant();
            foreach (ComboBoxItem item in LifeFrequencyCombo.Items)
            {
                if (string.Equals(Convert.ToString(item.Tag), freq, StringComparison.OrdinalIgnoreCase))
                {
                    LifeFrequencyCombo.SelectedItem = item;
                    break;
                }
            }

            var blocks = cfg.LifeBlocks ?? new System.Collections.Generic.List<LifeBlockConfig>();
            string fingerprint = string.Join("|", blocks.Select(b => b == null ? "" : (b.StartMinutes + "-" + b.EndMinutes + ":" + b.Activity + ":" + b.Pose)));
            if (string.Equals(fingerprint, lastLifeBlocksFingerprint, StringComparison.Ordinal) &&
                LifeBlocksHost.Children.Count == blocks.Count)
            {
                return;
            }
            if (LifeBlocksHost.IsKeyboardFocusWithin) return;

            lastLifeBlocksFingerprint = fingerprint;
            LifeBlocksHost.Children.Clear();
            for (int i = 0; i < blocks.Count; i++)
            {
                LifeBlocksHost.Children.Add(BuildLifeRow(blocks[i], i, blocks.Count));
            }
        }

        private FrameworkElement BuildLifeRow(LifeBlockConfig block, int index, int total)
        {
            var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var startBox = new TextBox
            {
                Text = LifeActivities.FormatMinutes(block.StartMinutes),
                Width = 76,
                Margin = new Thickness(0, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "开始时间，例如 08:30"
            };
            startBox.LostFocus += delegate { CommitLifeBlockTime(index, startBox, true); };
            Grid.SetColumn(startBox, 0);
            row.Children.Add(startBox);

            var endBox = new TextBox
            {
                Text = LifeActivities.FormatMinutes(block.EndMinutes),
                Width = 76,
                Margin = new Thickness(0, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "结束时间；小于开始时间表示跨零点"
            };
            endBox.LostFocus += delegate { CommitLifeBlockTime(index, endBox, false); };
            Grid.SetColumn(endBox, 1);
            row.Children.Add(endBox);

            string activity = LifeActivities.Normalize(block.Activity);
            var actCombo = new ComboBox
            {
                Width = 124,
                Margin = new Thickness(0, 0, 10, 0),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            };
            foreach (var opt in LifeActivities.Options)
            {
                var item = new ComboBoxItem { Tag = opt.Item1, Content = opt.Item2 };
                actCombo.Items.Add(item);
                if (string.Equals(opt.Item1, activity, StringComparison.OrdinalIgnoreCase))
                    actCombo.SelectedItem = item;
            }
            if (actCombo.SelectedItem == null && actCombo.Items.Count > 0) actCombo.SelectedIndex = 0;
            actCombo.SelectionChanged += delegate
            {
                if (syncingUi) return;
                var sel = actCombo.SelectedItem as ComboBoxItem;
                if (sel == null) return;
                string next = Convert.ToString(sel.Tag);
                CommitConfig(c =>
                {
                    var b = SafeLifeBlock(c, index);
                    if (b != null) b.Activity = next;
                });
            };
            Grid.SetColumn(actCombo, 2);
            row.Children.Add(actCombo);

            string pose = string.IsNullOrWhiteSpace(block.Pose) ? "auto" : block.Pose.Trim();
            var poseCombo = new ComboBox
            {
                Width = 136,
                Margin = new Thickness(0, 0, 10, 0),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "该时段的默认姿态；选「自动」则按活动类型推断"
            };
            foreach (var opt in LifePoseOptions)
            {
                var item = new ComboBoxItem { Tag = opt.Item1, Content = opt.Item2 };
                poseCombo.Items.Add(item);
                if (string.Equals(opt.Item1, pose, StringComparison.OrdinalIgnoreCase))
                    poseCombo.SelectedItem = item;
            }
            if (poseCombo.SelectedItem == null && poseCombo.Items.Count > 0) poseCombo.SelectedIndex = 0;
            poseCombo.SelectionChanged += delegate
            {
                if (syncingUi) return;
                var sel = poseCombo.SelectedItem as ComboBoxItem;
                if (sel == null) return;
                string next = Convert.ToString(sel.Tag);
                CommitConfig(c =>
                {
                    var b = SafeLifeBlock(c, index);
                    if (b != null) b.Pose = next;
                });
            };
            Grid.SetColumn(poseCombo, 3);
            row.Children.Add(poseCombo);

            string hint = "";
            if (block.StartMinutes > block.EndMinutes) hint = "跨零点";
            if (LifeActivities.IsQuiet(block.Activity))
                hint = hint.Length > 0 ? hint + " · 静默不弹气泡" : "静默：不弹气泡、不做随机事件";

            var hintText = new TextBlock
            {
                Text = hint,
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 8, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            var hintBrush = TryFindResource("SystemControlForegroundBaseMediumLowBrush") as Brush;
            if (hintBrush != null) hintText.Foreground = hintBrush;
            Grid.SetColumn(hintText, 4);
            row.Children.Add(hintText);

            var delBtn = new Button
            {
                Content = "删除",
                Padding = new Thickness(10, 3, 10, 3),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                IsEnabled = total > 1
            };
            delBtn.Click += delegate
            {
                delBtn.IsEnabled = false;
                CommitConfig(c =>
                {
                    if (c.LifeBlocks != null && c.LifeBlocks.Count > 1 && index < c.LifeBlocks.Count)
                        c.LifeBlocks.RemoveAt(index);
                });
            };
            Grid.SetColumn(delBtn, 5);
            row.Children.Add(delBtn);

            return row;
        }

        private static LifeBlockConfig SafeLifeBlock(DesktopPetConfig cfg, int index)
        {
            if (cfg == null || cfg.LifeBlocks == null || index < 0 || index >= cfg.LifeBlocks.Count) return null;
            return cfg.LifeBlocks[index];
        }

        private void CommitLifeBlockTime(int index, TextBox box, bool isStart)
        {
            if (syncingUi) return;
            var cfg = controller.Config;
            var block = SafeLifeBlock(cfg, index);
            if (block == null) return;

            int minutes;
            if (!LifeActivities.TryParseMinutes(box.Text, out minutes))
            {
                box.Text = LifeActivities.FormatMinutes(isStart ? block.StartMinutes : block.EndMinutes);
                return;
            }
            if (isStart) block.StartMinutes = minutes;
            else block.EndMinutes = minutes;
            controller.ApplyConfig(cfg, true);
        }

        private void OnLifeSettingChanged(object sender, RoutedEventArgs e)
        {
            if (syncingUi) return;
            bool enabled = LifeEnabledCheck.IsChecked == true;
            CommitConfig(cfg => cfg.LifeScheduleEnabled = enabled);
        }

        private void OnLifeFrequencyChanged(object sender, SelectionChangedEventArgs e)
        {
            if (syncingUi) return;
            var item = LifeFrequencyCombo.SelectedItem as ComboBoxItem;
            string tag = item != null ? Convert.ToString(item.Tag) : "low";
            CommitConfig(cfg => cfg.LifeEventFrequency = tag);
        }

        private void OnAddLifeBlockClick(object sender, RoutedEventArgs e)
        {
            CommitConfig(cfg =>
            {
                if (cfg.LifeBlocks == null) cfg.LifeBlocks = new System.Collections.Generic.List<LifeBlockConfig>();
                int start = 8 * 60;
                if (cfg.LifeBlocks.Count > 0)
                {
                    start = cfg.LifeBlocks.OrderBy(b => b.StartMinutes).Last().EndMinutes;
                }
                cfg.LifeBlocks.Add(new LifeBlockConfig
                {
                    StartMinutes = start,
                    EndMinutes = (start + 60) % 1440,
                    Activity = LifeActivities.Study,
                    Pose = "auto"
                });
            });
        }

        private void OnResetLifeBlocksClick(object sender, RoutedEventArgs e)
        {
            CommitConfig(cfg => cfg.LifeBlocks = LifeActivities.CreateDefaultSchedule());
        }

    }
}
