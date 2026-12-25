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
    public partial class DesktopPetView : UserControl
    {
        private readonly DesktopPetController controller;
        private readonly DispatcherTimer statusTimer;
        private DispatcherTimer sliderDebounceTimer;
        private bool eventsSubscribed;
        private bool syncingUi = true;
        private string selectedPetId = "";
        private string cachedLitematicPath = "";
        private DateTime cachedLitematicMtimeUtc = DateTime.MinValue;
        private string cachedLitematicSummary = "";
        private string lastLifeBlocksFingerprint = "";
        private string transientMcStatusNote = "";

        internal DesktopPetView(DesktopPetController petController)
        {
            controller = petController ?? throw new ArgumentNullException(nameof(petController));
            InitializeComponent();
            SubscribeControllerEvents();

            statusTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            statusTimer.Tick += delegate { RefreshLiveStatus(); };

            Loaded += delegate
            {
                SetActive(true);
                UpdateCurrentCard();
            };
            Unloaded += delegate
            {
                SetActive(false);
            };
        }

        internal void SetActive(bool active)
        {
            if (active)
            {
                SubscribeControllerEvents();
                SyncFromConfig(controller.Config);
                OnPomodoroChanged(controller.Pomodoro.GetSnapshot());
                RefreshLiveStatus();
                if (!statusTimer.IsEnabled) statusTimer.Start();
            }
            else
            {
                statusTimer.Stop();
                sliderDebounceTimer?.Stop();
                UnsubscribeControllerEvents();
            }
        }

        private void SubscribeControllerEvents()
        {
            if (eventsSubscribed) return;
            controller.ConfigChanged += OnControllerConfigChanged;
            controller.PomodoroChanged += OnPomodoroChanged;
            eventsSubscribed = true;
        }

        private void UnsubscribeControllerEvents()
        {
            if (!eventsSubscribed) return;
            controller.ConfigChanged -= OnControllerConfigChanged;
            controller.PomodoroChanged -= OnPomodoroChanged;
            eventsSubscribed = false;
        }

        // ===== 设置页导航：跳转到指定卡片 + 滚动时上报当前所在卡片 =====

        /// <summary>当前滚动位置对应的卡片名，供外部导航条高亮。</summary>
        public event Action<string> CurrentCardChanged;

        private static readonly string[] CardOrder =
        {
            "CardAppearance", "CardRhythm", "CardPomodoro", "CardAi", "CardLife", "CardMc"
        };

        private string currentCardName = "";
        private bool scrollingToCard;

        private FrameworkElement GetCardElement(string name)
        {
            switch (name)
            {
                case "CardAppearance": return CardAppearance;
                case "CardRhythm": return CardRhythm;
                case "CardPomodoro": return CardPomodoro;
                case "CardAi": return CardAi;
                case "CardLife": return CardLife;
                case "CardMc": return CardMc;
                default: return null;
            }
        }

        private UIElement GetFlashElement(string name)
        {
            switch (name)
            {
                case "CardAppearance": return CardAppearanceFlash;
                case "CardRhythm": return CardRhythmFlash;
                case "CardPomodoro": return CardPomodoroFlash;
                case "CardAi": return CardAiFlash;
                case "CardLife": return CardLifeFlash;
                case "CardMc": return CardMcFlash;
                default: return null;
            }
        }

        /// <summary>滚动到指定卡片，顶部留出少量余量，并让卡片边框闪一下作为到位提示。</summary>
        public void ScrollToCard(string cardName)
        {
            var target = GetCardElement(cardName);
            if (target == null || PageScroll == null) return;

            try
            {
                var transform = target.TransformToAncestor(PageScroll);
                if (transform == null) return;
                var pos = transform.Transform(new Point(0, 0));
                double offset = Math.Max(0, PageScroll.VerticalOffset + pos.Y - 16);

                scrollingToCard = true;
                PageScroll.ScrollToVerticalOffset(offset);
                FlashCard(cardName);
                SetCurrentCard(cardName);
            }
            catch (InvalidOperationException)
            {
                // 卡片尚未完成布局时忽略本次跳转
            }
            finally
            {
                scrollingToCard = false;
            }
        }

        private void FlashCard(string cardName)
        {
            var flash = GetFlashElement(cardName) as UIElement;
            if (flash == null) return;

            var anim = new System.Windows.Media.Animation.DoubleAnimation
            {
                From = 0.55,
                To = 0.0,
                Duration = new Duration(TimeSpan.FromMilliseconds(900)),
                EasingFunction = new System.Windows.Media.Animation.CubicEase
                {
                    EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut
                }
            };
            flash.BeginAnimation(UIElement.OpacityProperty, anim);
        }

        private void SetCurrentCard(string cardName)
        {
            if (string.Equals(currentCardName, cardName, StringComparison.Ordinal)) return;
            currentCardName = cardName;
            var handler = CurrentCardChanged;
            if (handler != null) handler(cardName);
        }

        private void OnPageScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (scrollingToCard) return;
            UpdateCurrentCard();
        }

        private void UpdateCurrentCard()
        {
            if (PageScroll == null || !PageScroll.IsLoaded) return;

            try
            {
                // 已滚到底部时直接判定为最后一张，否则末卡顶部永远够不到视口顶端
                if (PageScroll.ScrollableHeight > 0 &&
                    PageScroll.VerticalOffset >= PageScroll.ScrollableHeight - 2)
                {
                    SetCurrentCard(CardOrder[CardOrder.Length - 1]);
                    return;
                }

                double probe = PageScroll.VerticalOffset + 96;
                string found = CardOrder[0];
                foreach (var name in CardOrder)
                {
                    var card = GetCardElement(name);
                    if (card == null) continue;
                    var transform = card.TransformToAncestor(PageScroll);
                    if (transform == null) continue;
                    double top = PageScroll.VerticalOffset + transform.Transform(new Point(0, 0)).Y;
                    if (top <= probe) found = name;
                    else break;
                }
                SetCurrentCard(found);
            }
            catch (InvalidOperationException)
            {
                // 布局未完成时跳过本次计算
            }
        }

        private void OnControllerConfigChanged(DesktopPetConfig cfg)
        {
            Dispatcher.BeginInvoke(new Action(() => SyncFromConfig(cfg)));
        }

        private void SyncFromConfig(DesktopPetConfig cfg)
        {
            if (cfg == null) return;
            syncingUi = true;
            try
            {
                TogglePetButton.Content = cfg.Enabled ? "隐藏桌宠" : "开启桌宠";

                SizeSlider.Value = cfg.SizePx;
                SizeValueText.Text = Math.Round(cfg.SizePx).ToString(CultureInfo.InvariantCulture) + "px";
                OpacitySlider.Value = Math.Round(cfg.Opacity * 100);
                OpacityValueText.Text = Math.Round(cfg.Opacity * 100).ToString(CultureInfo.InvariantCulture) + "%";
                SensitivitySlider.Value = cfg.AudioSensitivity;
                SensitivityValueText.Text = cfg.AudioSensitivity.ToString("0.00", CultureInfo.InvariantCulture) + "x";
                if (RenderResolutionCombo != null)
                {
                    string resTag = cfg.RenderResolution.ToString(CultureInfo.InvariantCulture);
                    foreach (ComboBoxItem item in RenderResolutionCombo.Items)
                    {
                        if (string.Equals(item.Tag as string, resTag, StringComparison.Ordinal))
                        {
                            RenderResolutionCombo.SelectedItem = item;
                            break;
                        }
                    }
                }

                AudioReactiveCheck.IsChecked = cfg.AudioReactive;
                AutoChorusDanceCheck.IsChecked = cfg.AutoChorusDance;
                HideOnFullscreenCheck.IsChecked = cfg.HideOnFullscreen;
                AutoStartCheck.IsChecked = cfg.AutoStart;
                HotkeyBox.Text = DesktopPetController.FormatHotkey(cfg.HotkeyMods, cfg.HotkeyKey);
                if (CloseActionModeCombo != null)
                {
                    string closeTag = string.IsNullOrWhiteSpace(cfg.CloseActionMode) ? "ask" : cfg.CloseActionMode.Trim().ToLowerInvariant();
                    foreach (ComboBoxItem item in CloseActionModeCombo.Items)
                    {
                        if (string.Equals(item.Tag as string, closeTag, StringComparison.OrdinalIgnoreCase))
                        {
                            CloseActionModeCombo.SelectedItem = item;
                            break;
                        }
                    }
                }
                if (StateEnabledCheck != null) StateEnabledCheck.IsChecked = cfg.StateEnabled;
                ClickThroughCheck.IsChecked = cfg.ClickThrough;
                var activePet = GetSelectedPet(cfg);
                if (BondStatusText != null && activePet != null && controller != null)
                    BondStatusText.Text = controller.Bond.Describe(activePet.Id);
                SyncMcMaidUi(activePet);
                if (ActivePetCombo != null)
                {
                    ActivePetCombo.Items.Clear();
                    if (cfg.Pets != null)
                    {
                        foreach (var p in cfg.Pets)
                        {
                            string displayName = p.Visible ? p.Name : (p.Name + "（已隐藏）");
                            var pItem = new ComboBoxItem { Content = displayName, Tag = p.Id };
                            ActivePetCombo.Items.Add(pItem);
                            if (activePet != null && string.Equals(p.Id, activePet.Id, StringComparison.OrdinalIgnoreCase))
                            {
                                ActivePetCombo.SelectedItem = pItem;
                            }
                        }
                    }
                }
                if (ToggleActivePetVisibleButton != null)
                {
                    bool isSingle = cfg.Pets == null || cfg.Pets.Count <= 1;
                    bool isShowing = isSingle ? (cfg.Enabled && (activePet == null || activePet.Visible)) : (activePet != null && activePet.Visible);
                    ToggleActivePetVisibleButton.IsEnabled = activePet != null;
                    ToggleActivePetVisibleButton.Content = isShowing ? "隐藏当前" : "显示当前";
                }
                if (RemoveActivePetButton != null)
                {
                    RemoveActivePetButton.IsEnabled = cfg.Pets != null && cfg.Pets.Count > 1;
                }
                if (PetPoseOverrideCombo != null)
                {
                    string targetPose = activePet != null && !string.IsNullOrWhiteSpace(activePet.PoseOverride)
                        ? activePet.PoseOverride
                        : "follow";
                    foreach (ComboBoxItem item in PetPoseOverrideCombo.Items)
                    {
                        if (string.Equals(item.Tag as string, targetPose, StringComparison.OrdinalIgnoreCase))
                        {
                            PetPoseOverrideCombo.SelectedItem = item;
                            break;
                        }
                    }
                }

                McSceneEnabledCheck.IsChecked = activePet != null ? activePet.McSceneEnabled : cfg.McSceneEnabled;
                McScenePresetCombo.Items.Clear();
                string activeLitematicPath = activePet != null ? activePet.McLitematicPath : cfg.McLitematicPath;
                if (cfg.McLitematicLibrary != null && cfg.McLitematicLibrary.Count > 0)
                {
                    foreach (var p in cfg.McLitematicLibrary)
                    {
                        var item = new ComboBoxItem { Tag = p, Content = Path.GetFileName(p), ToolTip = p };
                        McScenePresetCombo.Items.Add(item);
                        if (string.Equals(p, activeLitematicPath, StringComparison.OrdinalIgnoreCase))
                            McScenePresetCombo.SelectedItem = item;
                    }
                }
                else
                {
                    var emptyItem = new ComboBoxItem { Tag = "", Content = "（暂无投影，请先导入）" };
                    McScenePresetCombo.Items.Add(emptyItem);
                    McScenePresetCombo.SelectedItem = emptyItem;
                }
                string activeBeaconColor = activePet != null ? activePet.McBeaconColor : cfg.McBeaconColor;
                string activeLampMode = activePet != null ? activePet.McRedstoneLampMode : cfg.McRedstoneLampMode;
                foreach (ComboBoxItem item in McBeaconColorCombo.Items)
                {
                    if (string.Equals(Convert.ToString(item.Tag), activeBeaconColor, StringComparison.OrdinalIgnoreCase))
                    {
                        McBeaconColorCombo.SelectedItem = item;
                        break;
                    }
                }
                foreach (ComboBoxItem item in McRedstoneLampCombo.Items)
                {
                    if (string.Equals(Convert.ToString(item.Tag), activeLampMode, StringComparison.OrdinalIgnoreCase))
                    {
                        McRedstoneLampCombo.SelectedItem = item;
                        break;
                    }
                }
                McBlockDirText.Text = string.IsNullOrWhiteSpace(cfg.McBlockTextureDir)
                    ? "方块材质目录：未设置（使用内置像素色块）"
                    : "方块材质目录：" + cfg.McBlockTextureDir;
                UpdateLitematicSummary(activeLitematicPath);
                RefreshMultiPetSlotsUi(cfg, activePet);
                string activePersona = activePet != null ? activePet.AiPersona : cfg.AiPersona;
                if (!AiPersonaBox.IsKeyboardFocusWithin)
                {
                    AiPersonaBox.Text = string.IsNullOrWhiteSpace(activePersona)
                        ? DesktopPetAiService.DefaultPersona
                        : activePersona;
                }
                string aiUrl, aiModel, aiKey;
                DesktopPetAiService.LoadLocalAiConfig(out aiUrl, out aiModel, out aiKey);
                AiBaseUrlBox.Text = aiUrl ?? "";
                AiModelBox.Text = aiModel ?? "";
                AiApiKeyBox.Password = aiKey ?? "";
                AiConfigStatusText.Text = string.IsNullOrWhiteSpace(aiKey)
                    ? "未配置 API Key（当前使用内置离线聊天）"
                    : "已加载本地配置";
                RefreshPresetCombo(cfg);

                if (!FocusMinutesBox.IsKeyboardFocusWithin)
                    FocusMinutesBox.Text = cfg.FocusMinutes.ToString(CultureInfo.InvariantCulture);
                if (!ShortBreakMinutesBox.IsKeyboardFocusWithin)
                    ShortBreakMinutesBox.Text = cfg.ShortBreakMinutes.ToString(CultureInfo.InvariantCulture);
                if (!LongBreakMinutesBox.IsKeyboardFocusWithin)
                    LongBreakMinutesBox.Text = cfg.LongBreakMinutes.ToString(CultureInfo.InvariantCulture);
                if (!TargetSongBox.IsKeyboardFocusWithin)
                    TargetSongBox.Text = cfg.TargetSongInput ?? "";

                string preset = (cfg.PomodoroPreset ?? "classic").Trim().ToLowerInvariant();
                foreach (ComboBoxItem item in PomodoroPresetCombo.Items)
                {
                    if (string.Equals(Convert.ToString(item.Tag), preset, StringComparison.OrdinalIgnoreCase))
                    {
                        PomodoroPresetCombo.SelectedItem = item;
                        break;
                    }
                }
                if (!CustomStepsBox.IsKeyboardFocusWithin)
                    CustomStepsBox.Text = BuildCustomStepsText(cfg);
                RefreshPresetHint(preset);

                foreach (ComboBoxItem item in FocusEndActionCombo.Items)
                {
                    if (string.Equals(Convert.ToString(item.Tag), cfg.FocusEndAction, StringComparison.OrdinalIgnoreCase))
                    {
                        FocusEndActionCombo.SelectedItem = item;
                        break;
                    }
                }
                TargetSongPanel.Visibility = string.Equals(cfg.FocusEndAction, "play_sound", StringComparison.OrdinalIgnoreCase)
                    ? Visibility.Visible : Visibility.Collapsed;

                UpdateTargetSongHint(cfg.TargetSongInput);
                UpdateSkinSummary(activePet != null ? activePet.SkinPath : cfg.SkinPath);
                TodayStatsText.Text = "今日完成：" + cfg.TodayCompletedPomodoros + " 颗（累计 " + cfg.TotalCompletedPomodoros + "）";
                RefreshLifeBlocksUi(cfg);
            }
            finally
            {
                syncingUi = false;
            }
        }

        private void UpdateSkinSummary(string skinPath)
        {
            if (string.IsNullOrWhiteSpace(skinPath))
            {
                SkinPathText.Text = "尚未导入 Minecraft 皮肤，点击下方按钮导入 .png";
                return;
            }
            SkinPathText.Text = "Minecraft 3D 皮肤：" + skinPath;
        }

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

        private void RefreshLiveStatus()
        {
            var meter = controller.AudioMeter;
            AudioStatusText.Text = "音频监听：" + meter.StatusText;
            if (LifeNowText != null)
            {
                LifeNowText.Text = "现在：" + controller.LifeDescription;
            }
        }

        private void CommitConfig(Action<DesktopPetConfig> mutator)
        {
            if (syncingUi || !IsInitialized || controller == null) return;
            var cfg = controller.Config;
            mutator(cfg);
            controller.ApplyConfig(cfg, true);
        }

        // 多开后，皮肤/投影/槽位/灯光等属于每一只桌宠自己；
        // 同时镜像到全局配置，作为下一次「召唤新桌宠」的默认模板。
        private void CommitPetConfig(Action<DesktopPetConfig, PetProfile> mutator)
        {
            if (syncingUi || !IsInitialized || controller == null) return;
            var cfg = controller.Config;
            var pet = GetSelectedPet(cfg);
            if (pet == null) return;
            mutator(cfg, pet);
            MirrorPetDefaults(cfg, pet);
            controller.ApplyConfig(cfg, true);
        }

        private static void MirrorPetDefaults(DesktopPetConfig cfg, PetProfile pet)
        {
            cfg.SkinPath = pet.SkinPath ?? "";
            cfg.AiPersona = pet.AiPersona ?? "";
            cfg.McSceneEnabled = pet.McSceneEnabled;
            cfg.McScenePreset = string.IsNullOrWhiteSpace(pet.McScenePreset) ? "litematic" : pet.McScenePreset;
            cfg.McLitematicPath = pet.McLitematicPath ?? "";
            cfg.McBeaconColor = string.IsNullOrWhiteSpace(pet.McBeaconColor) ? "cyan" : pet.McBeaconColor;
            cfg.McRedstoneLampMode = string.IsNullOrWhiteSpace(pet.McRedstoneLampMode) ? "wave" : pet.McRedstoneLampMode;
            cfg.PoseOverride = string.IsNullOrWhiteSpace(pet.PoseOverride) ? "follow" : pet.PoseOverride;
            cfg.MultiPetSlots = pet.MultiPetSlots != null
                ? pet.MultiPetSlots.Where(s => s != null).Select(s => s.Clone()).ToList()
                : new System.Collections.Generic.List<MultiPetSlotConfig>();
        }

        private void OnTogglePetClick(object sender, RoutedEventArgs e)
        {
            controller.TogglePet();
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

        private void OnImportMinecraftSkinClick(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "选择 Minecraft 皮肤 (.png) 或 Blockbench/YSM/Bedrock 模型 (.bbmodel/.json)",
                Filter = "Minecraft 皮肤 / 模型 (*.png;*.bbmodel;*.json)|*.png;*.bbmodel;*.json|Minecraft 皮肤 (*.png)|*.png|Blockbench / Bedrock 模型 (*.bbmodel;*.json)|*.bbmodel;*.json"
            };
            if (dlg.ShowDialog() == true)
            {
                CommitPetConfig((cfg, pet) =>
                {
                    pet.SkinPath = dlg.FileName;
                    pet.BedrockTextureIndex = 0;
                    cfg.Enabled = true;
                });
            }
        }

        private void OnMojangUsernameKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                e.Handled = true;
                OnFetchMojangSkinClick(sender, e);
            }
        }

        private async void OnFetchMojangSkinClick(object sender, RoutedEventArgs e)
        {
            if (controller == null || MojangUsernameBox == null || FetchMojangSkinButton == null) return;
            string username = (MojangUsernameBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(username))
            {
                if (MojangSkinStatusText != null)
                {
                    MojangSkinStatusText.Text = "请先输入正版玩家 ID。";
                    MojangSkinStatusText.Visibility = Visibility.Visible;
                }
                return;
            }

            FetchMojangSkinButton.IsEnabled = false;
            if (MojangSkinStatusText != null)
            {
                MojangSkinStatusText.Text = "正在从 Mojang 拉取「" + username + "」的皮肤…";
                MojangSkinStatusText.Visibility = Visibility.Visible;
            }

            try
            {
                var res = await MojangSkinFetcher.FetchAsync(username);
                if (!IsLoaded || controller == null) return;

                if (res != null && res.Success)
                {
                    CommitPetConfig((cfg, pet) =>
                    {
                        pet.SkinPath = res.FilePath;
                        pet.BedrockTextureIndex = 0;
                        if (cfg.Pets != null && cfg.Pets.Count > 0 && cfg.Pets[0] == pet)
                        {
                            cfg.SkinPath = res.FilePath;
                            cfg.BedrockTextureIndex = 0;
                        }
                        cfg.Enabled = true;
                    });
                    if (MojangSkinStatusText != null)
                    {
                        MojangSkinStatusText.Text = "✔ 已拉取并应用正版皮肤：" + res.CanonicalName + "（已缓存到本地，后续可离线使用）";
                        MojangSkinStatusText.Visibility = Visibility.Visible;
                    }
                    DesktopPetLogger.Info("皮肤", "已拉取正版玩家皮肤：" + res.CanonicalName + " -> " + res.FilePath);
                }
                else
                {
                    string err = res != null && !string.IsNullOrEmpty(res.Error) ? res.Error : "拉取正版皮肤失败。";
                    if (MojangSkinStatusText != null)
                    {
                        MojangSkinStatusText.Text = "✘ " + err;
                        MojangSkinStatusText.Visibility = Visibility.Visible;
                    }
                    DesktopPetLogger.Warn("皮肤", "拉取正版皮肤失败（" + username + "）：" + err);
                }
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Error("皮肤", "拉取正版皮肤异常", ex);
                if (MojangSkinStatusText != null)
                {
                    MojangSkinStatusText.Text = "✘ 拉取皮肤异常：" + ex.Message;
                    MojangSkinStatusText.Visibility = Visibility.Visible;
                }
            }
            finally
            {
                if (FetchMojangSkinButton != null) FetchMojangSkinButton.IsEnabled = true;
            }
        }

        private void UpdateLitematicSummary(string path)
        {
            if (McLitematicStatusText == null) return;
            if (string.IsNullOrWhiteSpace(path))
            {
                McLitematicStatusText.Text = "Litematica 投影：未导入（最大支持 6×6×6，可放盔甲架标注人物站位，滚轮放缩/右键旋转）";
                return;
            }
            DateTime mtime = DateTime.MinValue;
            try { if (File.Exists(path)) mtime = File.GetLastWriteTimeUtc(path); } catch { }
            if (string.Equals(cachedLitematicPath, path, StringComparison.OrdinalIgnoreCase) &&
                cachedLitematicMtimeUtc == mtime &&
                !string.IsNullOrEmpty(cachedLitematicSummary))
            {
                McLitematicStatusText.Text = cachedLitematicSummary;
                return;
            }
            string err;
            var model = LitematicParser.Load(path, out err);
            cachedLitematicPath = path;
            cachedLitematicMtimeUtc = mtime;
            cachedLitematicSummary = model == null
                ? ("Litematica 投影加载失败：" + err)
                : ("Litematica 投影：" + Path.GetFileName(path) + "（" + model.Summary + "）");
            McLitematicStatusText.Text = cachedLitematicSummary;
        }

        private void OnImportLitematicClick(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "选择 Litematica 投影文件（最大 6×6×6）",
                Filter = "Litematica 投影 (*.litematic)|*.litematic|所有文件|*.*"
            };
            if (dlg.ShowDialog() == true)
            {
                string err;
                var model = LitematicParser.Load(dlg.FileName, out err);
                if (model == null)
                {
                    MessageBox.Show(err, "导入 Litematica 投影失败", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                CommitPetConfig((cfg, pet) =>
                {
                    pet.McSceneEnabled = true;
                    pet.McScenePreset = "litematic";
                    pet.McLitematicPath = dlg.FileName;
                    if (cfg.McLitematicLibrary == null) cfg.McLitematicLibrary = new System.Collections.Generic.List<string>();
                    if (!cfg.McLitematicLibrary.Exists(p => string.Equals(p, dlg.FileName, StringComparison.OrdinalIgnoreCase)))
                        cfg.McLitematicLibrary.Add(dlg.FileName);
                    cfg.Enabled = true;
                });
            }
        }

        private void OnPersonaPresetClick(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            string prompt = btn != null ? Convert.ToString(btn.Tag) : "";
            if (string.IsNullOrWhiteSpace(prompt)) return;
            AiPersonaBox.Text = prompt;
            CommitPetConfig((cfg, pet) =>
            {
                pet.AiPersona = prompt;
                // 用户主动换人设：不再算女仆自动生成，解除绑定时也不还原
                pet.AiPersonaFromMaid = false;
                pet.AiPersonaBeforeMaid = "";
            });
        }

        private void OnAiPersonaLostFocus(object sender, RoutedEventArgs e)
        {
            if (syncingUi || !IsInitialized || controller == null) return;
            string text = (AiPersonaBox.Text ?? "").Trim();
            CommitPetConfig((cfg, pet) =>
            {
                // 失焦不代表改过：内容没变就别动，否则只是点一下别处就会把「女仆自动生成」标记洗掉
                if (string.Equals((pet.AiPersona ?? "").Trim(), text, StringComparison.Ordinal)) return;
                pet.AiPersona = text;
                pet.AiPersonaFromMaid = false;
                pet.AiPersonaBeforeMaid = "";
            });
        }

        private void OnSaveAiConfigClick(object sender, RoutedEventArgs e)
        {
            try
            {
                DesktopPetAiService.SaveLocalAiConfig(AiBaseUrlBox.Text, AiModelBox.Text, AiApiKeyBox.Password);
                AiConfigStatusText.Text = string.IsNullOrWhiteSpace(AiApiKeyBox.Password)
                    ? "已保存（未填 API Key，当前使用内置离线聊天）"
                    : "已保存";
            }
            catch (Exception ex)
            {
                AiConfigStatusText.Text = "保存失败：" + ex.Message;
            }
        }

        private void OnClearAiHistoryClick(object sender, RoutedEventArgs e)
        {
            controller.ClearAiHistory();
        }

        private void OnMcEffectComboChanged(object sender, SelectionChangedEventArgs e)
        {
            if (syncingUi || !IsInitialized || controller == null) return;
            var bc = McBeaconColorCombo != null ? McBeaconColorCombo.SelectedItem as ComboBoxItem : null;
            var rl = McRedstoneLampCombo != null ? McRedstoneLampCombo.SelectedItem as ComboBoxItem : null;
            CommitPetConfig((cfg, pet) =>
            {
                if (bc != null) pet.McBeaconColor = Convert.ToString(bc.Tag);
                if (rl != null) pet.McRedstoneLampMode = Convert.ToString(rl.Tag);
            });
        }

        private void OnRemoveLitematicClick(object sender, RoutedEventArgs e)
        {
            var cfg = controller.Config;
            var pet = GetSelectedPet(cfg);
            string currentPath = pet != null ? pet.McLitematicPath : cfg.McLitematicPath;
            if (string.IsNullOrWhiteSpace(currentPath)) return;
            CommitPetConfig((c, p) =>
            {
                if (c.McLitematicLibrary != null)
                    c.McLitematicLibrary.RemoveAll(path => string.Equals(path, currentPath, StringComparison.OrdinalIgnoreCase));
                p.McLitematicPath = (c.McLitematicLibrary != null && c.McLitematicLibrary.Count > 0)
                    ? c.McLitematicLibrary[0]
                    : "";
            });
        }

        private void RefreshPresetCombo(DesktopPetConfig cfg)
        {
            if (PresetCombo == null) return;
            PresetCombo.Items.Clear();
            if (cfg.Presets != null && cfg.Presets.Count > 0)
            {
                foreach (var p in cfg.Presets)
                    PresetCombo.Items.Add(new ComboBoxItem { Tag = p.Name, Content = p.Name });
                PresetCombo.SelectedIndex = 0;
            }
            else
            {
                PresetCombo.Items.Add(new ComboBoxItem { Tag = "", Content = "（暂无保存组合）" });
                PresetCombo.SelectedIndex = 0;
            }
        }

        private void OnSavePresetClick(object sender, RoutedEventArgs e)
        {
            string name = (PresetNameBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(name))
            {
                MessageBox.Show("请先在右侧输入框填写组合名称或盔甲架命名牌编号（如 1、2）。", "保存组合", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            CommitPetConfig((cfg, pet) =>
            {
                if (cfg.Presets == null) cfg.Presets = new System.Collections.Generic.List<DesktopPetPreset>();
                cfg.Presets.RemoveAll(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
                cfg.Presets.Add(new DesktopPetPreset
                {
                    Name = name,
                    SkinPath = pet.SkinPath,
                    LitematicPath = pet.McLitematicPath,
                    BeaconColor = pet.McBeaconColor,
                    RedstoneLampMode = pet.McRedstoneLampMode,
                    AiPersona = pet.AiPersona
                });
            });
            PresetNameBox.Text = "";
        }

        private void OnApplyPresetClick(object sender, RoutedEventArgs e)
        {
            var item = PresetCombo.SelectedItem as ComboBoxItem;
            string name = item != null ? Convert.ToString(item.Tag) : "";
            if (string.IsNullOrEmpty(name)) return;
            var preset = controller.Config.Presets?.Find(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
            if (preset == null) return;
            CommitPetConfig((cfg, pet) => ApplyPresetToPet(pet, preset));
        }

        private void OnDeletePresetClick(object sender, RoutedEventArgs e)
        {
            var item = PresetCombo.SelectedItem as ComboBoxItem;
            string name = item != null ? Convert.ToString(item.Tag) : "";
            if (string.IsNullOrEmpty(name)) return;
            CommitConfig(cfg => cfg.Presets?.RemoveAll(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)));
        }

        private static void ApplyPresetToPet(PetProfile pet, DesktopPetPreset preset)
        {
            if (!string.IsNullOrWhiteSpace(preset.SkinPath)) pet.SkinPath = preset.SkinPath;
            if (!string.IsNullOrWhiteSpace(preset.LitematicPath)) pet.McLitematicPath = preset.LitematicPath;
            if (!string.IsNullOrWhiteSpace(preset.BeaconColor)) pet.McBeaconColor = preset.BeaconColor;
            if (!string.IsNullOrWhiteSpace(preset.RedstoneLampMode)) pet.McRedstoneLampMode = preset.RedstoneLampMode;
            if (!string.IsNullOrWhiteSpace(preset.AiPersona)) pet.AiPersona = preset.AiPersona;
            pet.McSceneEnabled = true;
            pet.McScenePreset = "litematic";
        }

        private void TryAutoMatchArmorStandPreset(DesktopPetConfig cfg, PetProfile pet, string litematicPath)
        {
            if (string.IsNullOrWhiteSpace(litematicPath) || cfg.Presets == null || cfg.Presets.Count == 0) return;
            string err;
            var model = LitematicParser.Load(litematicPath, out err);
            if (model == null || string.IsNullOrWhiteSpace(model.ArmorStandName)) return;
            var match = cfg.Presets.Find(p => string.Equals(p.Name, model.ArmorStandName, StringComparison.OrdinalIgnoreCase));
            if (match != null)
            {
                ApplyPresetToPet(pet, match);
                pet.McLitematicPath = litematicPath;
                controller.ShowBubble("✨ 已按盔甲架 [" + model.ArmorStandName + "] 自动切换角色组合！");
            }
        }

        private static readonly Tuple<string, string>[] SlotPoseOptions =
        {
            Tuple.Create("follow", "跟随全局"),
            Tuple.Create("SitSwing", "坐下晃腿"),
            Tuple.Create("JumpCheer", "欢呼跳跃"),
            Tuple.Create("SpinDance", "原地转圈舞"),
            Tuple.Create("Stretch", "伸懒腰"),
            Tuple.Create("Walk", "踏步走"),
            Tuple.Create("Curious", "歪头好奇"),
            Tuple.Create("DjBeat", "节奏打碟摇摆"),
            Tuple.Create("Salute", "敬礼"),
            Tuple.Create("Clap", "鼓掌"),
            Tuple.Create("Bow", "鞠躬致意"),
            Tuple.Create("Wave", "挥手打招呼"),
            Tuple.Create("Think", "托腮思考"),
            Tuple.Create("Sleep", "贴地打瞌睡")
        };

        private void RefreshMultiPetSlotsUi(DesktopPetConfig cfg, PetProfile pet)
        {
            if (MultiPetSlotsPanel == null || MultiPetSlotsHost == null || MultiPetSyncModeCombo == null) return;
            // 已归档隐藏，保留内部控件与逻辑供后续 DLC 复用
            MultiPetSlotsPanel.Visibility = Visibility.Collapsed;
            if (cfg != null) return;

            foreach (ComboBoxItem item in MultiPetSyncModeCombo.Items)
            {
                if (string.Equals(Convert.ToString(item.Tag), cfg.MultiPetSyncMode, StringComparison.OrdinalIgnoreCase))
                {
                    MultiPetSyncModeCombo.SelectedItem = item;
                    break;
                }
            }

            string litematicPath = pet != null ? pet.McLitematicPath : cfg.McLitematicPath;
            var slots = pet != null ? pet.MultiPetSlots : cfg.MultiPetSlots;
            string mainSkin = pet != null ? pet.SkinPath : cfg.SkinPath;

            if (string.IsNullOrWhiteSpace(litematicPath) || !File.Exists(litematicPath))
            {
                MultiPetSlotsPanel.Visibility = Visibility.Collapsed;
                MultiPetSlotsHost.Children.Clear();
                return;
            }

            string err;
            var model = LitematicParser.Load(litematicPath, out err);
            if (model == null || model.ArmorStands == null || model.ArmorStands.Count <= 1)
            {
                MultiPetSlotsPanel.Visibility = Visibility.Collapsed;
                MultiPetSlotsHost.Children.Clear();
                return;
            }

            MultiPetSlotsPanel.Visibility = Visibility.Visible;
            MultiPetSlotsHeaderText.Text = "同框角色槽位（当前投影共 " + model.ArmorStands.Count + " 个盔甲架）";
            MultiPetSlotsHost.Children.Clear();

            for (int idx = 0; idx < model.ArmorStands.Count; idx++)
            {
                var stand = model.ArmorStands[idx];
                string slotKey = stand.SlotKey;
                bool isMainSlot = idx == 0;
                var slotCfg = slots != null
                    ? slots.Find(s => string.Equals(s.SlotKey, slotKey, StringComparison.OrdinalIgnoreCase))
                    : null;

                string effectiveSkin = slotCfg != null && !string.IsNullOrWhiteSpace(slotCfg.SkinPath)
                    ? slotCfg.SkinPath
                    : (isMainSlot ? mainSkin : "");
                string poseOverride = slotCfg != null && !string.IsNullOrWhiteSpace(slotCfg.PoseOverride)
                    ? slotCfg.PoseOverride : "follow";

                var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var label = new TextBlock
                {
                    Text = isMainSlot ? ("槽位 " + slotKey + " (主角)") : ("槽位 " + slotKey),
                    FontSize = 12.5,
                    FontWeight = isMainSlot ? FontWeights.SemiBold : FontWeights.Normal,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(label, 0);
                row.Children.Add(label);

                var skinText = new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(effectiveSkin) ? (isMainSlot ? "默认皮肤" : "空气（不显示）") : Path.GetFileName(effectiveSkin),
                    ToolTip = string.IsNullOrWhiteSpace(effectiveSkin) ? (isMainSlot ? "使用默认皮肤" : "当前为空位（空气），不会渲染角色") : effectiveSkin,
                    FontSize = 12,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(6, 0, 8, 0)
                };
                Grid.SetColumn(skinText, 1);
                row.Children.Add(skinText);

                var pickBtn = new Button
                {
                    Content = "选皮肤",
                    Padding = new Thickness(10, 3, 10, 3),
                    Margin = new Thickness(0, 0, 6, 0),
                    FontSize = 12
                };
                pickBtn.Click += delegate
                {
                    var dlg = new OpenFileDialog
                    {
                        Title = "为槽位 [" + slotKey + "] 选择 Minecraft 皮肤 (.png)",
                        Filter = "Minecraft 皮肤 PNG|*.png|所有文件|*.*"
                    };
                    if (dlg.ShowDialog() == true)
                    {
                        CommitPetConfig((c, p) =>
                        {
                            var sc = GetOrCreateSlotConfig(p, slotKey);
                            sc.SkinPath = dlg.FileName;
                            if (isMainSlot) p.SkinPath = dlg.FileName;
                        });
                    }
                };
                Grid.SetColumn(pickBtn, 2);
                row.Children.Add(pickBtn);

                var presetCombo = new ComboBox
                {
                    Width = 115,
                    Margin = new Thickness(0, 0, 6, 0),
                    FontSize = 12,
                    ToolTip = "从已保存的角色预设快速套用皮肤"
                };
                presetCombo.Items.Add(new ComboBoxItem { Tag = "", Content = "套用预设…" });
                if (cfg.Presets != null)
                {
                    foreach (var p in cfg.Presets)
                    {
                        if (!string.IsNullOrWhiteSpace(p.SkinPath))
                            presetCombo.Items.Add(new ComboBoxItem { Tag = p.SkinPath, Content = p.Name });
                    }
                }
                presetCombo.SelectedIndex = 0;
                presetCombo.SelectionChanged += delegate
                {
                    if (syncingUi) return;
                    var sel = presetCombo.SelectedItem as ComboBoxItem;
                    string skinPath = sel != null ? Convert.ToString(sel.Tag) : "";
                    if (string.IsNullOrWhiteSpace(skinPath)) return;
                    CommitPetConfig((c, p) =>
                    {
                        var sc = GetOrCreateSlotConfig(p, slotKey);
                        sc.SkinPath = skinPath;
                        if (isMainSlot) p.SkinPath = skinPath;
                    });
                };
                Grid.SetColumn(presetCombo, 3);
                row.Children.Add(presetCombo);

                var poseCombo = new ComboBox
                {
                    Width = 110,
                    FontSize = 12,
                    ToolTip = "设置该槽位的独立动作（默认跟随全局动作轮盘）"
                };
                foreach (var opt in SlotPoseOptions)
                {
                    var item = new ComboBoxItem { Tag = opt.Item1, Content = opt.Item2 };
                    poseCombo.Items.Add(item);
                    if (string.Equals(opt.Item1, poseOverride, StringComparison.OrdinalIgnoreCase))
                        poseCombo.SelectedItem = item;
                }
                if (poseCombo.SelectedItem == null && poseCombo.Items.Count > 0) poseCombo.SelectedIndex = 0;
                poseCombo.SelectionChanged += delegate
                {
                    if (syncingUi) return;
                    var sel = poseCombo.SelectedItem as ComboBoxItem;
                    string poseTag = sel != null ? Convert.ToString(sel.Tag) : "follow";
                    CommitPetConfig((c, p) =>
                    {
                        var sc = GetOrCreateSlotConfig(p, slotKey);
                        sc.PoseOverride = poseTag;
                    });
                };
                Grid.SetColumn(poseCombo, 4);
                row.Children.Add(poseCombo);

                if (!isMainSlot)
                {
                    var clearBtn = new Button
                    {
                        Content = "清空",
                        Padding = new Thickness(8, 3, 8, 3),
                        Margin = new Thickness(6, 0, 0, 0),
                        FontSize = 12,
                        IsEnabled = slotCfg != null && !string.IsNullOrWhiteSpace(slotCfg.SkinPath),
                        ToolTip = "清空该槽位皮肤，恢复为空气"
                    };
                    clearBtn.Click += delegate
                    {
                        CommitPetConfig((c, p) =>
                        {
                            if (p.MultiPetSlots != null)
                                p.MultiPetSlots.RemoveAll(s => s != null && string.Equals(s.SlotKey, slotKey, StringComparison.OrdinalIgnoreCase));
                        });
                    };
                    Grid.SetColumn(clearBtn, 5);
                    row.Children.Add(clearBtn);
                }

                MultiPetSlotsHost.Children.Add(row);
            }
        }

        private static MultiPetSlotConfig GetOrCreateSlotConfig(PetProfile pet, string slotKey)
        {
            if (pet.MultiPetSlots == null) pet.MultiPetSlots = new System.Collections.Generic.List<MultiPetSlotConfig>();
            var existing = pet.MultiPetSlots.Find(s => string.Equals(s.SlotKey, slotKey, StringComparison.OrdinalIgnoreCase));
            if (existing != null) return existing;
            var created = new MultiPetSlotConfig { SlotKey = slotKey, SkinPath = "", PoseOverride = "follow" };
            pet.MultiPetSlots.Add(created);
            return created;
        }

        // ---------- 生活作息表编辑 ----------

        private static readonly Tuple<string, string>[] LifePoseOptions =
        {
            Tuple.Create("auto", "自动（按活动）"),
            Tuple.Create("Idle", "站立待机"),
            Tuple.Create("Think", "托腮思考"),
            Tuple.Create("SitSwing", "坐下晃腿"),
            Tuple.Create("Walk", "踏步走"),
            Tuple.Create("Curious", "歪头好奇"),
            Tuple.Create("Stretch", "伸懒腰"),
            Tuple.Create("Wave", "挥手打招呼"),
            Tuple.Create("Clap", "鼓掌"),
            Tuple.Create("Bow", "鞠躬致意"),
            Tuple.Create("Salute", "敬礼"),
            Tuple.Create("DjBeat", "节奏摇摆"),
            Tuple.Create("Music", "听歌"),
            Tuple.Create("Sleep", "贴地打瞌睡")
        };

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

        private void OnMultiPetSyncModeChanged(object sender, SelectionChangedEventArgs e)
        {
            if (syncingUi || !IsInitialized || controller == null || MultiPetSyncModeCombo == null) return;
            var item = MultiPetSyncModeCombo.SelectedItem as ComboBoxItem;
            string tag = item != null ? Convert.ToString(item.Tag) : "synced";
            CommitConfig(cfg => cfg.MultiPetSyncMode = tag);
        }

        private void OnMcScenePresetChanged(object sender, SelectionChangedEventArgs e)
        {
            if (syncingUi || !IsInitialized || controller == null || McScenePresetCombo == null) return;
            var item = McScenePresetCombo.SelectedItem as ComboBoxItem;
            string path = item != null ? Convert.ToString(item.Tag) : "";
            if (string.IsNullOrWhiteSpace(path)) return;
            CommitPetConfig((cfg, pet) =>
            {
                pet.McScenePreset = "litematic";
                pet.McLitematicPath = path;
                pet.McSceneEnabled = true;
                TryAutoMatchArmorStandPreset(cfg, pet, path);
            });
        }

        private void OnBrowseMcBlockDirClick(object sender, RoutedEventArgs e)
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = "选择包含 grass_block_top.png / jukebox_top.png 等原版方块贴图的 textures\\block 目录";
                if (!string.IsNullOrWhiteSpace(controller.Config.McBlockTextureDir) && Directory.Exists(controller.Config.McBlockTextureDir))
                    dlg.SelectedPath = controller.Config.McBlockTextureDir;
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    CommitConfig(cfg => cfg.McBlockTextureDir = dlg.SelectedPath);
                }
            }
        }

        private void OnSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (syncingUi || !IsInitialized || controller == null) return;
            if (SizeSlider == null || OpacitySlider == null || SensitivitySlider == null) return;
            if (SizeValueText != null) SizeValueText.Text = Math.Round(SizeSlider.Value).ToString(CultureInfo.InvariantCulture) + "px";
            if (OpacityValueText != null) OpacityValueText.Text = Math.Round(OpacitySlider.Value).ToString(CultureInfo.InvariantCulture) + "%";
            if (SensitivityValueText != null) SensitivityValueText.Text = SensitivitySlider.Value.ToString("0.00", CultureInfo.InvariantCulture) + "x";

            if (sliderDebounceTimer == null)
            {
                sliderDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
                sliderDebounceTimer.Tick += delegate
                {
                    sliderDebounceTimer.Stop();
                    if (controller == null || SizeSlider == null || OpacitySlider == null || SensitivitySlider == null) return;
                    CommitConfig(cfg =>
                    {
                        cfg.SizePx = SizeSlider.Value;
                        cfg.Opacity = OpacitySlider.Value / 100.0;
                        cfg.AudioSensitivity = SensitivitySlider.Value;
                    });
                };
            }
            sliderDebounceTimer.Stop();
            sliderDebounceTimer.Start();
        }

        private void OnCloseActionModeChanged(object sender, SelectionChangedEventArgs e)
        {
            if (syncingUi || !IsInitialized || controller == null || CloseActionModeCombo == null) return;
            var item = CloseActionModeCombo.SelectedItem as ComboBoxItem;
            string mode = item != null ? Convert.ToString(item.Tag) : "ask";
            if (!string.IsNullOrWhiteSpace(mode))
            {
                CommitConfig(cfg => cfg.CloseActionMode = mode);
            }
        }

        private void OnRenderResolutionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (syncingUi || !IsInitialized || controller == null || RenderResolutionCombo == null) return;
            var item = RenderResolutionCombo.SelectedItem as ComboBoxItem;
            int res;
            if (item != null && int.TryParse(item.Tag as string, out res))
            {
                CommitConfig(cfg => cfg.RenderResolution = res);
            }
        }

        // 热键录入：焦点在输入框时按下组合键即录入。不校验组合是否"合理"，只靠试注册判断是否被占用。
        private void OnHotkeyBoxKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            var key = e.Key;
            if (key == System.Windows.Input.Key.System) key = e.SystemKey;
            if (key == System.Windows.Input.Key.ImeProcessed) key = e.ImeProcessedKey;

            if (key == System.Windows.Input.Key.Tab)
            {
                e.Handled = false;
                return;
            }
            e.Handled = true; // 别让按键在输入框里产生副作用
            if (syncingUi || controller == null) return;

            if (key == System.Windows.Input.Key.Escape)
            {
                HotkeyStatusText.Text = "已取消热键录入";
                System.Windows.Input.Keyboard.ClearFocus();
                return;
            }

            // 只按了修饰键：继续等主键
            if (key == System.Windows.Input.Key.LeftCtrl || key == System.Windows.Input.Key.RightCtrl
                || key == System.Windows.Input.Key.LeftAlt || key == System.Windows.Input.Key.RightAlt
                || key == System.Windows.Input.Key.LeftShift || key == System.Windows.Input.Key.RightShift
                || key == System.Windows.Input.Key.LWin || key == System.Windows.Input.Key.RWin
                || key == System.Windows.Input.Key.None) return;

            var m = System.Windows.Input.Keyboard.Modifiers;
            int mods = 0;
            if ((m & System.Windows.Input.ModifierKeys.Alt) != 0) mods |= 0x0001;
            if ((m & System.Windows.Input.ModifierKeys.Control) != 0) mods |= 0x0002;
            if ((m & System.Windows.Input.ModifierKeys.Shift) != 0) mods |= 0x0004;
            if ((m & System.Windows.Input.ModifierKeys.Windows) != 0) mods |= 0x0008;

            bool isFunctionKey = key >= System.Windows.Input.Key.F1 && key <= System.Windows.Input.Key.F24;
            if (mods == 0 && !isFunctionKey)
            {
                HotkeyStatusText.Text = "⚠ 请配合 Ctrl / Alt / Shift / Win 修饰键，或使用 F1–F24";
                return;
            }

            int vk = System.Windows.Input.KeyInterop.VirtualKeyFromKey(key);
            if (vk == 0) return;

            string err = controller.TrySetHotkey(mods, vk);
            string label = DesktopPetController.FormatHotkey(mods, vk);
            if (string.IsNullOrEmpty(err))
            {
                HotkeyBox.Text = label;
                HotkeyStatusText.Text = "✔ 已生效：" + label;
            }
            else
            {
                HotkeyStatusText.Text = "✘ " + err + "，已保留原热键"
                    + (string.IsNullOrEmpty(controller.HotkeyLabel) ? "（原热键也不可用，当前无全局热键）" : "：" + controller.HotkeyLabel);
            }
        }

        private void OnBehaviorCheckChanged(object sender, RoutedEventArgs e)
        {
            if (syncingUi || !IsInitialized || controller == null) return;
            if (AudioReactiveCheck == null || HideOnFullscreenCheck == null || ClickThroughCheck == null) return;
            bool autoStart = AutoStartCheck != null && AutoStartCheck.IsChecked == true;
            CommitPetConfig((cfg, pet) =>
            {
                cfg.AudioReactive = AudioReactiveCheck.IsChecked == true;
                cfg.AlbumColorSync = false;
                if (AutoChorusDanceCheck != null) cfg.AutoChorusDance = AutoChorusDanceCheck.IsChecked == true;
                cfg.HideOnFullscreen = HideOnFullscreenCheck.IsChecked == true;
                cfg.ClickThrough = ClickThroughCheck.IsChecked == true;
                cfg.AutoStart = autoStart;
                if (StateEnabledCheck != null) cfg.StateEnabled = StateEnabledCheck.IsChecked == true;
                if (McSceneEnabledCheck != null)
                    pet.McSceneEnabled = McSceneEnabledCheck.IsChecked == true;
            });
            // 配置写完才动注册表；写不进去就把开关弹回去，别让用户以为已经生效
            if (AutoStartCheck != null)
            {
                string autoStartError = AutoStartService.Apply(autoStart);
                if (!string.IsNullOrEmpty(autoStartError))
                {
                    DesktopPetLogger.Warn("自启动", "开机启动不可用：" + autoStartError);
                    if (autoStart)
                    {
                        syncingUi = true;
                        AutoStartCheck.IsChecked = false;
                        syncingUi = false;
                        CommitPetConfig((fallback, fallbackPet) => { fallback.AutoStart = false; });
                    }
                }
            }
        }

        private void OnResetBondClick(object sender, RoutedEventArgs e)
        {
            if (controller == null) return;
            var pet = GetSelectedPet(controller.Config);
            if (pet == null) return;
            controller.Bond.Reset(pet.Id);
            if (BondStatusText != null) BondStatusText.Text = controller.Bond.Describe(pet.Id);
        }

        private void OnResetPositionClick(object sender, RoutedEventArgs e)
        {
            controller.ResetPosition();
        }

        private PetProfile GetSelectedPet(DesktopPetConfig cfg)
        {
            if (cfg == null || cfg.Pets == null || cfg.Pets.Count == 0) return null;
            if (!string.IsNullOrWhiteSpace(selectedPetId))
            {
                var found = cfg.Pets.Find(p => string.Equals(p.Id, selectedPetId, StringComparison.OrdinalIgnoreCase));
                if (found != null) return found;
            }
            selectedPetId = cfg.Pets[0].Id;
            return cfg.Pets[0];
        }

        private void OnActivePetChanged(object sender, SelectionChangedEventArgs e)
        {
            if (syncingUi || ActivePetCombo == null) return;
            var item = ActivePetCombo.SelectedItem as ComboBoxItem;
            string pid = item != null ? item.Tag as string : null;
            if (string.IsNullOrWhiteSpace(pid)) return;
            selectedPetId = pid;
            SyncFromConfig(controller.Config);
        }

        private void OnSpawnNewPetClicked(object sender, RoutedEventArgs e)
        {
            controller?.SpawnNewPet();
            var cfg = controller?.Config;
            if (cfg != null && cfg.Pets != null && cfg.Pets.Count > 0)
            {
                selectedPetId = cfg.Pets[cfg.Pets.Count - 1].Id;
                SyncFromConfig(cfg);
            }
        }

        private void OnToggleActivePetVisibleClicked(object sender, RoutedEventArgs e)
        {
            if (controller == null) return;
            var cfg = controller.Config;
            var activePet = GetSelectedPet(cfg);
            if (activePet == null) return;
            if (cfg.Pets == null || cfg.Pets.Count <= 1)
            {
                controller.SetPetEnabled(!cfg.Enabled, true);
            }
            else
            {
                controller.TogglePetVisible(activePet.Id);
            }
        }

        private void OnRemoveActivePetClicked(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(selectedPetId)) return;
            controller?.RemovePet(selectedPetId);
            selectedPetId = "";
            SyncFromConfig(controller?.Config);
        }

        private void OnPetPoseOverrideChanged(object sender, SelectionChangedEventArgs e)
        {
            if (syncingUi || PetPoseOverrideCombo == null || controller == null) return;
            var item = PetPoseOverrideCombo.SelectedItem as ComboBoxItem;
            string pose = item != null ? item.Tag as string : "follow";
            CommitPetConfig((cfg, pet) => pet.PoseOverride = pose ?? "follow");
        }

        private void OnTestBubbleClick(object sender, RoutedEventArgs e)
        {
            if (!controller.Config.Enabled) controller.SetPetEnabled(true, true);
            controller.ShowBubble("🐾 嘿！我正听着歌陪你呢~");
        }

        private void SyncMcMaidUi(PetProfile activePet)
        {
            if (McSavePathBox == null || McMaidCombo == null || McSyncStatusText == null) return;

            string savePath = activePet != null ? (activePet.McSavePath ?? "") : "";
            string boundUuid = activePet != null ? (activePet.McMaidUuid ?? "") : "";
            if (!McSavePathBox.IsKeyboardFocusWithin) McSavePathBox.Text = savePath;

            var maids = controller != null ? controller.McSync.GetAllCachedMaids() : new List<McMaidSnapshot>();
            if (maids.Count == 0 && !string.IsNullOrWhiteSpace(savePath))
            {
                maids = McMaidSyncService.ScanSaveBackups(savePath);
            }

            McMaidCombo.Items.Clear();
            foreach (var m in maids)
            {
                var item = new ComboBoxItem { Content = m.DisplayLabel, Tag = m };
                McMaidCombo.Items.Add(item);
                if (!string.IsNullOrWhiteSpace(boundUuid) &&
                    string.Equals(m.Uuid, boundUuid, StringComparison.OrdinalIgnoreCase))
                {
                    McMaidCombo.SelectedItem = item;
                }
            }

            if (string.IsNullOrWhiteSpace(boundUuid))
            {
                McSyncStatusText.Text = maids.Count > 0
                    ? "已扫描到 " + maids.Count + " 位女仆，请在上方下拉框选择绑定。"
                    : "尚未绑定 MC 女仆。请先选择存档目录并点击「扫描女仆」。";
            }
            else
            {
                string status = controller != null ? controller.GetMcMaidStatusText(activePet.Id) : "";
                int snackCount = controller != null ? controller.McSync.GetPantrySnacks().Sum(s => s.Count) : 0;
                McSyncStatusText.Text = (string.IsNullOrWhiteSpace(status) ? "已绑定：" + boundUuid : status)
                    + " · 桌面零食袋存量：" + snackCount + " 份";
            }

            if (DesktopLetterBoxCheck != null && controller != null)
            {
                DesktopLetterBoxCheck.IsChecked = controller.Config.DesktopLetterBoxEnabled;
            }
            if (!string.IsNullOrWhiteSpace(transientMcStatusNote))
            {
                McSyncStatusText.Text = transientMcStatusNote.StartsWith("正在扫描", StringComparison.Ordinal)
                    ? transientMcStatusNote
                    : (McSyncStatusText.Text + "\n" + transientMcStatusNote);
            }
            RefreshPassportStatusText();
        }

        private void OnBrowseMcSaveClick(object sender, RoutedEventArgs e)
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = "选择 Minecraft 存档文件夹（包含 level.dat 和 data\\maid_backups 的目录）";
                if (!string.IsNullOrWhiteSpace(McSavePathBox?.Text) && Directory.Exists(McSavePathBox.Text))
                {
                    dlg.SelectedPath = McSavePathBox.Text;
                }
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    McSavePathBox.Text = dlg.SelectedPath;
                    CommitPetConfig((cfg, pet) => pet.McSavePath = dlg.SelectedPath);
                    OnScanMcMaidsClick(sender, e);
                }
            }
        }

        private async void OnScanMcMaidsClick(object sender, RoutedEventArgs e)
        {
            if (controller == null) return;
            try
            {
                string savePath = McSavePathBox != null ? McSavePathBox.Text.Trim() : "";
                transientMcStatusNote = "正在扫描 MC 实时桥接与存档备份…";
                CommitPetConfig((cfg, pet) => pet.McSavePath = savePath);
                if (McSyncStatusText != null) McSyncStatusText.Text = transientMcStatusNote;
                await controller.RefreshMcSyncAsync();
                transientMcStatusNote = "";
                if (controller == null || !IsLoaded) return;
                var activePet = GetSelectedPet(controller.Config);
                syncingUi = true;
                try
                {
                    SyncMcMaidUi(activePet);
                }
                finally
                {
                    syncingUi = false;
                }
            }
            catch (Exception ex)
            {
                transientMcStatusNote = "";
                DesktopPetLogger.Error("MC 同步", "扫描女仆存档失败", ex);
                if (McSyncStatusText != null) McSyncStatusText.Text = "扫描失败：" + ex.Message;
            }
        }

        private void OnMcMaidSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (syncingUi || McMaidCombo == null || controller == null) return;
            var item = McMaidCombo.SelectedItem as ComboBoxItem;
            var maid = item != null ? item.Tag as McMaidSnapshot : null;
            if (maid == null) return;

            string savePath = McSavePathBox != null ? McSavePathBox.Text.Trim() : "";
            string matchedSkin = null;
            int matchedTexIdx = 0;
            string skinNote = "";
            if (McSyncSkinOnBindCheck != null && McSyncSkinOnBindCheck.IsChecked == true)
            {
                McMaidSyncService.TryResolveSkinForMaid(maid, savePath, controller.Config, out matchedSkin, out matchedTexIdx, out skinNote);
            }

            string matchedPersona = null;
            string personaNote = "";
            if (McSyncPersonaOnBindCheck != null && McSyncPersonaOnBindCheck.IsChecked == true)
            {
                McMaidSyncService.TryBuildPersonaForMaid(maid, out matchedPersona, out personaNote);
            }

            string bindNote = string.Join("\n", new[] { skinNote, personaNote }.Where(s => !string.IsNullOrWhiteSpace(s)));
            transientMcStatusNote = bindNote;
            CommitPetConfig((cfg, pet) =>
            {
                pet.McSavePath = savePath;
                pet.McMaidUuid = maid.Uuid;
                pet.McMaidName = maid.Name;
                if (!string.IsNullOrWhiteSpace(matchedSkin))
                {
                    pet.SkinPath = matchedSkin;
                    pet.BedrockTextureIndex = matchedTexIdx;
                    if (cfg.Pets != null && cfg.Pets.Count > 0 && cfg.Pets[0] == pet)
                    {
                        cfg.SkinPath = matchedSkin;
                        cfg.BedrockTextureIndex = matchedTexIdx;
                    }
                }
                if (!string.IsNullOrWhiteSpace(matchedPersona))
                {
                    // 只在「当前人设不是女仆生成的」时记一次备份，换绑别的女仆不会把原人设覆盖掉
                    if (!pet.AiPersonaFromMaid) pet.AiPersonaBeforeMaid = pet.AiPersona ?? "";
                    pet.AiPersona = matchedPersona;
                    pet.AiPersonaFromMaid = true;
                }
            });
            controller.Bond.SyncFromMcFavorability(GetSelectedPet(controller.Config).Id, maid.Favorability);
            syncingUi = true;
            try
            {
                SyncFromConfig(controller.Config);
            }
            finally
            {
                syncingUi = false;
                transientMcStatusNote = "";
            }
        }

        private void OnUnbindMcMaidClick(object sender, RoutedEventArgs e)
        {
            if (controller == null) return;
            CommitPetConfig((cfg, pet) =>
            {
                pet.McMaidUuid = "";
                pet.McMaidName = "";
                // 人设若是女仆自动生成的，解除绑定时还原成绑定前的那个
                if (pet.AiPersonaFromMaid)
                {
                    pet.AiPersona = pet.AiPersonaBeforeMaid ?? "";
                    pet.AiPersonaFromMaid = false;
                }
                pet.AiPersonaBeforeMaid = "";
            });
            syncingUi = true;
            try
            {
                if (McMaidCombo != null) McMaidCombo.SelectedItem = null;
                SyncMcMaidUi(GetSelectedPet(controller.Config));
            }
            finally
            {
                syncingUi = false;
            }
        }

        private void OnPassportExpanderExpanded(object sender, RoutedEventArgs e)
        {
            RefreshPassportStatusText();
        }

        private void OnRefreshPassportClick(object sender, RoutedEventArgs e)
        {
            RefreshPassportStatusText();
        }

        private async void OnExportPassportClick(object sender, RoutedEventArgs e)
        {
            if (controller == null) return;
            SetPassportButtonsEnabled(false);
            if (McPassportStatusText != null) McPassportStatusText.Text = "正在转出手中魂符…";
            try
            {
                var res = await controller.ExportPassportAsync();
                ShowPassportActionResult(res);
            }
            finally
            {
                SetPassportButtonsEnabled(true);
            }
        }

        private async void OnImportPassportClick(object sender, RoutedEventArgs e)
        {
            if (controller == null) return;
            SetPassportButtonsEnabled(false);
            if (McPassportStatusText != null) McPassportStatusText.Text = "正在转入当前存档…";
            try
            {
                var res = await controller.ImportPassportAsync();
                ShowPassportActionResult(res);
            }
            finally
            {
                SetPassportButtonsEnabled(true);
            }
        }

        private void SetPassportButtonsEnabled(bool enabled)
        {
            if (McPassportExportBtn != null) McPassportExportBtn.IsEnabled = enabled;
            if (McPassportImportBtn != null) McPassportImportBtn.IsEnabled = enabled;
            if (McPassportRefreshBtn != null) McPassportRefreshBtn.IsEnabled = enabled;
        }

        private void ShowPassportActionResult(McPassportActionResult res)
        {
            if (McPassportStatusText == null) return;
            if (res == null)
            {
                McPassportStatusText.Text = "操作未返回结果。";
                return;
            }
            if (res.Ok)
            {
                RefreshPassportStatusText(res.Message);
                return;
            }
            var sb = new System.Text.StringBuilder();
            sb.Append(string.IsNullOrWhiteSpace(res.Message) ? "操作失败。" : res.Message);
            if (res.Blockers != null && res.Blockers.Count > 0)
            {
                foreach (var b in res.Blockers)
                {
                    sb.AppendLine().Append("  • ").Append(b);
                }
            }
            McPassportStatusText.Text = sb.ToString();
        }

        private void RefreshPassportStatusText(string prefixMessage = null)
        {
            if (McPassportStatusText == null || controller == null) return;
            var p = controller.ReadPassport();
            string summary;
            if (p == null || string.IsNullOrWhiteSpace(p.Status))
            {
                summary = "当前跨次元魂符槽位为空。";
            }
            else
            {
                string stateLabel = string.Equals(p.Status, "stored", StringComparison.OrdinalIgnoreCase)
                    ? "待转入（魂符中）"
                    : "已消耗（已迁入 " + (string.IsNullOrWhiteSpace(p.TargetWorld) ? "新世界" : p.TargetWorld) + "）";
                string name = string.IsNullOrWhiteSpace(p.MaidName) ? "未命名女仆" : p.MaidName;
                summary = $"住着：{name} | 好感：{p.Favorability} | 来源世界：{p.SourceWorld} | 状态：{stateLabel}";
            }
            McPassportStatusText.Text = string.IsNullOrWhiteSpace(prefixMessage)
                ? summary
                : prefixMessage + "\n" + summary;
        }

        private async void OnCaptureHomeSnapshotClick(object sender, RoutedEventArgs e)
        {
            if (controller == null) return;
            if (McCaptureSnapshotBtn != null) McCaptureSnapshotBtn.IsEnabled = false;
            if (McSnapshotStatusText != null) McSnapshotStatusText.Text = "正在扫描女仆周围 9×7×9 小屋…";
            try
            {
                var pet = GetSelectedPet(controller.Config);
                var res = await controller.CaptureAndApplyHomeSnapshotAsync(pet != null ? pet.Id : "");
                if (McSnapshotStatusText != null) McSnapshotStatusText.Text = res.Item2;
                if (res.Item1) SyncFromConfig(controller.Config);
            }
            finally
            {
                if (McCaptureSnapshotBtn != null) McCaptureSnapshotBtn.IsEnabled = true;
            }
        }

        private void OnDesktopLetterBoxChanged(object sender, RoutedEventArgs e)
        {
            if (syncingUi || controller == null || DesktopLetterBoxCheck == null) return;
            bool enabled = DesktopLetterBoxCheck.IsChecked == true;
            controller.SetDesktopLetterBoxEnabled(enabled);
            if (McLetterStatusText != null)
            {
                McLetterStatusText.Text = enabled
                    ? "已在 Windows 桌面创建带《成书》图标的「DeskCraft 次元信箱」。"
                    : "已关闭桌面信箱同步（内部备份目录仍完整保留）。";
            }
        }

        private async void OnSendManualLetterClick(object sender, RoutedEventArgs e)
        {
            if (controller == null) return;
            if (McSendLetterBtn != null) McSendLetterBtn.IsEnabled = false;
            if (McLetterStatusText != null) McLetterStatusText.Text = "正在书写跨次元《成书》手信…";
            try
            {
                var pet = GetSelectedPet(controller.Config);
                var res = await controller.SendManualLetterAsync(pet != null ? pet.Id : "", "manual");
                if (McLetterStatusText != null) McLetterStatusText.Text = res.Item2;
            }
            finally
            {
                if (McSendLetterBtn != null) McSendLetterBtn.IsEnabled = true;
            }
        }

        private async void OnSyncLettersClick(object sender, RoutedEventArgs e)
        {
            if (controller == null) return;
            if (McSyncLetterBtn != null) McSyncLetterBtn.IsEnabled = false;
            if (McLetterStatusText != null) McLetterStatusText.Text = "正在同步 MC 来信与桌面回信…";
            try
            {
                string msg = await controller.SyncLettersNowAsync(quietOnEmpty: false);
                if (McLetterStatusText != null) McLetterStatusText.Text = msg;
            }
            finally
            {
                if (McSyncLetterBtn != null) McSyncLetterBtn.IsEnabled = true;
            }
        }

        private void OnOpenLetterBoxFolderClick(object sender, RoutedEventArgs e)
        {
            if (controller == null) return;
            string dir = controller.Letters.GetActiveDisplayFolder(controller.Config.DesktopLetterBoxEnabled);
            System.Diagnostics.Process.Start("explorer.exe", "\"" + dir + "\"");
        }
    }
}
