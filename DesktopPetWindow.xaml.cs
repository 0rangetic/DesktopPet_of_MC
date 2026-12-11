using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace DesktopPet.Wpf
{
    public partial class DesktopPetWindow : Window
    {
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hwnd, int index);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hwnd, int index, int newStyle);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public int dwFlags;
        }

        private const int MONITOR_DEFAULTTONEAREST = 2;

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        private DesktopPetConfig config;
        private readonly DesktopPetAudioMeter audioMeter;
        private readonly PomodoroTimerService pomodoro;
        private readonly DispatcherTimer animTimer;
        private readonly DispatcherTimer bubbleTimer;
        private readonly DispatcherTimer presenceTimer;
        private readonly Random rng = new Random();

        // 关系状态：按 petId 取，窗口自己不持有数据
        private readonly string petId = "";
        private readonly PetBondService bondService;

        private readonly MinecraftSkinRenderer mcRenderer = new MinecraftSkinRenderer();
        private readonly float[] spectrumBands = new float[6];
        private McPetPose? lockedMcPose;
        private string lockedBedrockAnim;
        private bool isAiThinking;
        private string loadedSkinPath;
        private Color? currentThemeAccent;

        // 主歌/副歌 Drop 自动演出编排防抖状态
        private McPetPose autoMusicPose = McPetPose.Music;
        private double nextAutoPoseSwitchAt;

        // 生活作息与随机事件状态
        private LifeBlockState lifeBlock;
        private McPetPose? lifeEventPose;
        private double lifeEventUntil;

        // 弹簧物理与动画状态
        private double animPhase;
        private double springScaleY = 1.0;
        private double springVelY;
        private double dragSwingAngle;
        private Point dragLastScreen;
        private double happyUntil;
        /// <summary>下一次「自己想做点什么」的时间。用真实时钟，不受帧率影响。</summary>
        private DateTime nextIdleActUtc = DateTime.MinValue;
        /// <summary>被摸时的姿态：陌生阶段用 Curious（拘谨地打量），熟悉之后才用 Pat（享受）。</summary>
        private McPetPose patPose = McPetPose.Pat;
        private double heartStartPhase = -10.0;
        private PomodoroPhase currentPomodoroPhase = PomodoroPhase.Idle;
        private bool isPomodoroPaused;
        private DispatcherTimer chatAutoHideTimer;
        private bool isDragging;
        private Point dragStartScreen;
        private bool movedDuringDrag;
        private bool isOrbiting;
        private bool movedDuringOrbit;
        private Point orbitStartScreen;
        private Point orbitLastScreen;
        private bool hiddenByFullscreen;
        private bool hiddenByUser;
        private bool hiddenByMerge;
        private bool isMergingTransition;
        private int pendingTierNotice;
        private bool pendingFocusCelebrate;
        private static readonly HashSet<DesktopPetWindow> VisibleWindows = new HashSet<DesktopPetWindow>();
        private DateTime lastTickUtc = DateTime.MinValue;
        private DispatcherTimer entranceTimer;
        private DispatcherTimer walkMergeTimer;
        private DispatcherTimer wheelSaveTimer;

        public event Action<double, double> PositionCommitted;
        public event Action<double, double> DragFinished;
        public event Action<double> SizeCommitted;
        public event Action OpenSettingsRequested;
        public event Action ToggleClickThroughRequested;
        public event Action ToggleSceneRequested;
        public event Action<string> LightingModeChanged;
        public event Action<string> MultiPetSyncModeChanged;
        public event Action<string> VisitPetRequested;
        public event Action<string> SplitGuestRequested;
        public event Action HidePetRequested;
        public event Action RemovePetRequested;
        public event Action SpawnCompanionRequested;
        public event Action<string> AiChatSubmitted;
        public event Action AiCommentSongRequested;
#pragma warning disable 67
        public event Action<string> PomodoroPresetChangeRequested;
#pragma warning restore 67
        public event Action<int> BedrockTextureChangeRequested;
        public event Action PetPatted;
        public event Action<double, int> PetPattedDetailed;
        private readonly PatReactionPool patPool = new PatReactionPool();
        internal Func<string> GetMcStatusSummary;
        internal Func<McMaidSnapshot> GetMcMaidSnapshot;
        internal Func<List<McSnackItem>> GetMcPantrySnacks;
        internal Action<string> FeedMcSnackRequested;
        internal Func<string, System.Threading.Tasks.Task<McFeedResult>> FeedMcSnackAsync;
        private PetQuickMenuWindow activeQuickMenu;

        public Func<List<Tuple<string, string, bool>>> GetVisitTargets;
        public Func<List<Tuple<string, string>>> GetMergedGuests;

        internal DesktopPetWindow(string petId, DesktopPetConfig initialConfig, DesktopPetAudioMeter meter, PomodoroTimerService timer, PetBondService bond)
        {
            InitializeComponent();
            this.petId = petId ?? "";
            bondService = bond;
            config = (initialConfig ?? new DesktopPetConfig()).Clone();
            audioMeter = meter;
            pomodoro = timer;

            // 开机自启时不抢焦点：用户刚开机往往正要打开浏览器，焦点被桌宠抢走是卸载级别的体验
            if (Program.AutoStartMode) ShowActivated = false;

            animTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(33)
            };
            animTimer.Tick += OnAnimationTick;

            bubbleTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5.5) };
            bubbleTimer.Tick += delegate
            {
                bubbleTimer.Stop();
                BubbleBorder.Visibility = Visibility.Collapsed;
            };

            // 全屏检测独立于渲染定时器：窗口隐藏、渲染停止后仍需继续轮询，否则副屏/全屏状态变化会再也检测不到
            presenceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            presenceTimer.Tick += delegate { CheckFullscreenHide(); };

            IsVisibleChanged += OnIsVisibleChanged;
            RootCanvas.LostMouseCapture += delegate
            {
                isDragging = false;
                isOrbiting = false;
                RefreshAllFrameIntervals();
            };

            Loaded += OnLoaded;
            Closed += OnClosed;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            ApplyWindowStyles();
            ApplyConfig(config, true);
            if (IsVisible) VisibleWindows.Add(this);
            RefreshAllFrameIntervals();
            lastTickUtc = DateTime.MinValue;
            animTimer.Start();
            SyncPresenceTimer();
            ScheduleFirstGreeting();
            nextIdleActUtc = DateTime.UtcNow.AddSeconds(45);
            PlayEntranceAnimation();
        }

        /// <summary>
        /// 全屏自动隐藏被关掉时，连轮询一起停掉——不必为了一个已关闭的功能每秒去查前台窗口。
        /// 重新打开时恢复轮询；若此前正是被全屏隐藏的，顺手把窗口放回来。
        /// </summary>
        private void SyncPresenceTimer()
        {
            if (config != null && config.HideOnFullscreen)
            {
                if (!presenceTimer.IsEnabled) presenceTimer.Start();
                return;
            }

            presenceTimer.Stop();
            if (hiddenByFullscreen)
            {
                hiddenByFullscreen = false;
                if (!hiddenByUser && !hiddenByMerge) Visibility = Visibility.Visible;
            }
        }

        private DispatcherTimer greetTimer;

        private void OnClosed(object sender, EventArgs e)
        {
            VisibleWindows.Remove(this);
            RefreshAllFrameIntervals();
            animTimer?.Stop();
            bubbleTimer?.Stop();
            presenceTimer?.Stop();
            entranceTimer?.Stop();
            walkMergeTimer?.Stop();
            chatAutoHideTimer?.Stop();
            greetTimer?.Stop();
            wheelSaveTimer?.Stop();
            try { activeQuickMenu?.Close(); } catch { }
            activeQuickMenu = null;
            if (CustomPetImage != null) CustomPetImage.Source = null;
            mcRenderer.Release();
        }

        private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            // 看不见就不渲染：隐藏（托盘/热键/全屏）时停掉动画定时器并释放位图缓冲；恢复可见时立即重建并接上
            if (IsVisible)
            {
                VisibleWindows.Add(this);
                RefreshAllFrameIntervals();
                lastTickUtc = DateTime.MinValue;
                mcRenderer.EnsureBitmap();
                if (mcRenderer.HasSkin && CustomPetImage != null)
                    CustomPetImage.Source = mcRenderer.Bitmap;
                if (!animTimer.IsEnabled) animTimer.Start();
            }
            else
            {
                VisibleWindows.Remove(this);
                RefreshAllFrameIntervals();
                animTimer.Stop();
                if (CustomPetImage != null) CustomPetImage.Source = null;
                mcRenderer.ReleaseBitmap();
            }
        }

        private static void RefreshAllFrameIntervals()
        {
            int count = VisibleWindows.Count;
            int baseMs = count <= 1 ? 33 : (count == 2 ? 45 : (count == 3 ? 60 : 75));
            foreach (var w in VisibleWindows)
            {
                if (w == null || w.animTimer == null) continue;
                int ms = (w.isDragging || w.isOrbiting) ? 33 : baseMs;
                var target = TimeSpan.FromMilliseconds(ms);
                if (w.animTimer.Interval != target) w.animTimer.Interval = target;
            }
        }

        /// <summary>全局热键用：整窗隐藏/恢复，并标记为用户主动隐藏，避免全屏轮询把它重新弹出。</summary>
        internal bool IsHiddenByUser { get { return hiddenByUser; } }

        internal void SetHiddenByUser(bool hide)
        {
            hiddenByUser = hide;
            if (hide)
            {
                hiddenByFullscreen = false;
                Hide();
            }
            else if (!hiddenByMerge)
            {
                Show();
            }
        }

        internal void SetMergedHidden(bool merged)
        {
            hiddenByMerge = merged;
            if (merged)
            {
                hiddenByFullscreen = false;
                if (IsVisible) Hide();
            }
        }

        internal void ApplyConfig(DesktopPetConfig next, bool placeWindow)
        {
            if (next == null) return;
            config = next.Clone();
            config.Normalize();
            SyncPresenceTimer();

            double size = config.SizePx;
            Width = Math.Max(220, size + 50);
            Height = Math.Max(230, size + 90);
            CustomPetImage.Width = size;
            CustomPetImage.Height = size;
            Opacity = config.Opacity;

            if (placeWindow)
            {
                if (!double.IsNaN(config.Left) && !double.IsNaN(config.Top) &&
                    config.Left >= SystemParameters.VirtualScreenLeft - 80 &&
                    config.Left <= SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 40 &&
                    config.Top >= SystemParameters.VirtualScreenTop - 80 &&
                    config.Top <= SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 40)
                {
                    Left = config.Left;
                    Top = config.Top;
                }
                else
                {
                    var work = SystemParameters.WorkArea;
                    Left = work.Right - Width - 22;
                    Top = work.Bottom - Height - 8;
                }
            }

            ApplyWindowStyles();
            if (mcRenderer.SetResolution(config.RenderResolution))
            {
                CustomPetImage.Source = IsVisible ? mcRenderer.Bitmap : null;
            }
            if (!IsVisible)
            {
                CustomPetImage.Source = null;
                mcRenderer.ReleaseBitmap();
            }
            mcRenderer.SceneEnabled = config.McSceneEnabled;
            mcRenderer.LightingMode = string.IsNullOrWhiteSpace(config.McLightingMode) ? "auto" : config.McLightingMode;
            mcRenderer.ScenePreset = config.McScenePreset;
            mcRenderer.BeaconColor = config.McBeaconColor;
            mcRenderer.RedstoneLampMode = config.McRedstoneLampMode;
            mcRenderer.AlbumColorSync = true;
            ApplyThemeAccent(currentThemeAccent);
            mcRenderer.SetBlockTextureDir(config.McBlockTextureDir);
            mcRenderer.LoadLitematic(config.McLitematicPath);
            mcRenderer.SetMultiPetConfig(config.MultiPetSyncMode, config.MultiPetSlots, config.Presets);
            if (string.IsNullOrWhiteSpace(config.PoseOverride) ||
                string.Equals(config.PoseOverride, "follow", StringComparison.OrdinalIgnoreCase))
            {
                lockedMcPose = null;
            }
            else
            {
                McPetPose parsedPose;
                if (Enum.TryParse(config.PoseOverride, true, out parsedPose))
                {
                    lockedMcPose = parsedPose;
                }
            }
            ReloadSkinIfNeeded(config.SkinPath);
            mcRenderer.ActiveBedrockTextureIndex = config.BedrockTextureIndex;
        }

        internal void UpdatePomodoroState(PomodoroStateSnapshot snap)
        {
            if (snap == null) return;
            currentPomodoroPhase = snap.Phase;
            isPomodoroPaused = snap.IsPaused;
            string text = snap.CapsuleText;
            if (string.IsNullOrEmpty(text))
            {
                PomodoroCapsule.Visibility = Visibility.Collapsed;
            }
            else
            {
                PomodoroCapsuleText.Text = text;
                PomodoroCapsule.Visibility = Visibility.Visible;
            }
        }

        internal void ShowBubble(string text, double seconds = 5.5)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            BubbleText.Text = text.Trim();
            BubbleBorder.Visibility = Visibility.Visible;
            bubbleTimer.Stop();
            bubbleTimer.Interval = TimeSpan.FromSeconds(Math.Max(2.5, seconds));
            bubbleTimer.Start();
        }

        internal bool IsMusicPlaying
        {
            get { return config != null && config.AudioReactive && audioMeter != null && audioMeter.NetEaseActive; }
        }

        internal PomodoroPhase CurrentPomodoroPhase
        {
            get { return currentPomodoroPhase; }
        }

        /// <summary>接收作息调度结果：决定无音乐、无专注时的默认姿态。</summary>
        internal void ApplyLifeBlock(LifeBlockState state)
        {
            lifeBlock = state;
        }

        /// <summary>随机小动作：只在用户没有主动交互、且没在跟音乐跳舞时生效。</summary>
        internal void PlayLifePose(McPetPose pose, double seconds)
        {
            if (isDragging || isAiThinking) return;
            if (IsMusicPlaying) return;
            lifeEventPose = pose;
            lifeEventUntil = animPhase + Math.Max(1.5, seconds);
        }

        /// <summary>随机自言自语：专注中与睡觉时段不开口。</summary>
        internal void ShowLifeBubble(string text, double seconds)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            if (currentPomodoroPhase == PomodoroPhase.Focus) return;
            if (lifeBlock != null && lifeBlock.Quiet) return;
            ShowBubble(text, seconds);
        }

        internal void TriggerHappyReaction()
        {
            isAiThinking = false;
            patPose = McPetPose.Pat;
            happyUntil = animPhase + 2.0;
            heartStartPhase = animPhase;
            springVelY -= 1.8;
        }

        internal void ShowFloatingFeedback(string text, Color color)
        {
            if (string.IsNullOrWhiteSpace(text) || RootCanvas == null) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var tb = new TextBlock
                {
                    Text = text,
                    FontSize = 13,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(color),
                    IsHitTestVisible = false,
                    Effect = new System.Windows.Media.Effects.DropShadowEffect
                    {
                        Color = Colors.Black,
                        BlurRadius = 5,
                        ShadowDepth = 1,
                        Opacity = 0.85
                    }
                };

                double centerX = Math.Max(40, (RootCanvas.ActualWidth > 0 ? RootCanvas.ActualWidth : 190) * 0.5 - 48);
                double startY = Math.Max(16, (RootCanvas.ActualHeight > 0 ? RootCanvas.ActualHeight : 190) * 0.22);
                Canvas.SetLeft(tb, centerX);
                Canvas.SetTop(tb, startY);
                RootCanvas.Children.Add(tb);

                var moveAnim = new System.Windows.Media.Animation.DoubleAnimation
                {
                    From = startY,
                    To = startY - 38,
                    Duration = TimeSpan.FromMilliseconds(1250),
                    EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut }
                };
                var fadeAnim = new System.Windows.Media.Animation.DoubleAnimation
                {
                    From = 1.0,
                    To = 0.0,
                    BeginTime = TimeSpan.FromMilliseconds(450),
                    Duration = TimeSpan.FromMilliseconds(800)
                };
                fadeAnim.Completed += delegate
                {
                    try { RootCanvas.Children.Remove(tb); } catch { }
                };

                tb.BeginAnimation(Canvas.TopProperty, moveAnim);
                tb.BeginAnimation(OpacityProperty, fadeAnim);
            }));
        }

        internal void NotifyTierUp(int newTier)
        {
            if (newTier <= 0) return;
            if (newTier > pendingTierNotice) pendingTierNotice = newTier;
            TryFlushPendingFeedback();
        }

        internal void NotifyFocusCompleted(int upgradedTier)
        {
            if (upgradedTier > pendingTierNotice) pendingTierNotice = upgradedTier;
            pendingFocusCelebrate = true;
            TryFlushPendingFeedback();
        }

        private bool CanPlayPassiveFeedback()
        {
            return IsVisible
                && !isDragging
                && !isAiThinking
                && !isOrbiting
                && currentPomodoroPhase != PomodoroPhase.Focus
                && !(lifeBlock != null && lifeBlock.Quiet)
                && animPhase >= happyUntil
                && !(lifeEventPose.HasValue && animPhase < lifeEventUntil);
        }

        private bool TryFlushPendingFeedback()
        {
            if (pendingTierNotice <= 0 && !pendingFocusCelebrate) return false;
            if (!CanPlayPassiveFeedback()) return false;

            if (pendingTierNotice > 0)
            {
                int tier = pendingTierNotice;
                pendingTierNotice = 0;
                pendingFocusCelebrate = false;
                if (tier >= 2)
                {
                    PlayLifePose(McPetPose.Wave, 2.8);
                    ShowLifeBubble("在你旁边待着好安心，偶尔打个盹别介意呀", 4.0);
                }
                else
                {
                    PlayLifePose(McPetPose.Wave, 2.8);
                    ShowLifeBubble("好像跟你混熟啦，以后会常朝你挥手哦~", 4.0);
                }
                return true;
            }

            if (pendingFocusCelebrate)
            {
                pendingFocusCelebrate = false;
                PlayLifePose(McPetPose.Wave, 2.6);
                ShowLifeBubble("辛苦啦，这轮专注圆满完成~", 3.8);
                return true;
            }

            return false;
        }

        internal void SetAiThinking(bool thinking)
        {
            isAiThinking = thinking;
        }

        internal void ApplyThemeAccent(Color? color)
        {
            currentThemeAccent = color;
            Color effective = color ?? ModernWpf.ThemeManager.Current.ActualAccentColor;
            ApplyUiAccentBrush(effective.R, effective.G, effective.B);

            bool beaconFollowsTheme = config != null &&
                string.Equals(config.McBeaconColor, "theme", StringComparison.OrdinalIgnoreCase);
            if (beaconFollowsTheme)
            {
                mcRenderer.AlbumColorSync = true;
                mcRenderer.SetAlbumAccent(effective.R, effective.G, effective.B);
            }
            else
            {
                mcRenderer.ClearAlbumAccent();
            }
        }

        private void ApplyUiAccentBrush(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromArgb(200, r, g, b));
            brush.Freeze();
            BubbleBorder.BorderBrush = brush;
            PomodoroCapsule.BorderBrush = brush;
            ChatInputBar.BorderBrush = brush;
        }

        private void OnPetMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (config.ClickThrough) return;
            double factor = e.Delta > 0 ? 1.08 : 0.925;
            double nextSize = Math.Max(110.0, Math.Min(1000.0, config.SizePx * factor));
            if (Math.Abs(nextSize - config.SizePx) < 0.5) return;

            double oldCenterX = Left + Width * 0.5;
            double oldCenterY = Top + Height * 0.5;
            config.SizePx = nextSize;
            Width = Math.Max(220, nextSize + 50);
            Height = Math.Max(230, nextSize + 90);
            CustomPetImage.Width = nextSize;
            CustomPetImage.Height = nextSize;
            Left = oldCenterX - Width * 0.5;
            Top = oldCenterY - Height * 0.5;
            ScheduleWheelSizeCommit();
            e.Handled = true;
        }

        private void ScheduleWheelSizeCommit()
        {
            if (wheelSaveTimer == null)
            {
                wheelSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
                wheelSaveTimer.Tick += delegate
                {
                    wheelSaveTimer.Stop();
                    if (config != null) SizeCommitted?.Invoke(config.SizePx);
                };
            }
            wheelSaveTimer.Stop();
            wheelSaveTimer.Start();
        }

        private void OpenChatInputBar()
        {
            ChatInputBar.Visibility = Visibility.Visible;
            Activate();
            ChatInputBox.Focus();
            ResetChatAutoHideTimer();
        }

        private void CloseChatInputBar()
        {
            if (chatAutoHideTimer != null) chatAutoHideTimer.Stop();
            ChatInputBar.Visibility = Visibility.Collapsed;
        }

        private void ResetChatAutoHideTimer()
        {
            if (chatAutoHideTimer == null)
            {
                chatAutoHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                chatAutoHideTimer.Tick += delegate { CloseChatInputBar(); };
            }
            chatAutoHideTimer.Stop();
            chatAutoHideTimer.Start();
        }

        private void OnChatInputTextChanged(object sender, TextChangedEventArgs e)
        {
            if (ChatInputBar.Visibility == Visibility.Visible) ResetChatAutoHideTimer();
        }

        private void OnChatInputLostFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (ChatInputBar.Visibility != Visibility.Visible) return;
                if (!ChatInputBox.IsKeyboardFocusWithin && !ChatSendBtn.IsMouseOver)
                {
                    CloseChatInputBar();
                }
            }), DispatcherPriority.Background);
        }

        private void OnChatInputKeyDown(object sender, KeyEventArgs e)
        {
            ResetChatAutoHideTimer();
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                SubmitChatInput();
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                CloseChatInputBar();
            }
        }

        private void OnChatSendClick(object sender, RoutedEventArgs e)
        {
            SubmitChatInput();
        }

        private void SubmitChatInput()
        {
            string text = (ChatInputBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(text))
            {
                CloseChatInputBar();
                return;
            }
            ChatInputBox.Text = "";
            CloseChatInputBar();
            AiChatSubmitted?.Invoke(text);
        }

        private void ApplyWindowStyles()
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            int exStyle = GetWindowLong(hwnd, GWL_EXSTYLE);
            exStyle |= WS_EX_TOOLWINDOW;
            if (config.ClickThrough) exStyle |= WS_EX_TRANSPARENT;
            else exStyle &= ~WS_EX_TRANSPARENT;
            SetWindowLong(hwnd, GWL_EXSTYLE, exStyle);
        }

        private void ReloadSkinIfNeeded(string skinPath)
        {
            string normalized = (skinPath ?? "").Trim();
            if (string.Equals(normalized, loadedSkinPath, StringComparison.OrdinalIgnoreCase)) return;
            loadedSkinPath = normalized;

            if (mcRenderer.LoadSkin(normalized))
            {
                lockedMcPose = null;
                lockedBedrockAnim = null;
                mcRenderer.BedrockAnimationOverride = null;
                RenderOptions.SetBitmapScalingMode(CustomPetImage, BitmapScalingMode.HighQuality);
                CustomPetImage.Source = mcRenderer.Bitmap;
                CustomPetImage.Visibility = Visibility.Visible;
                EmptySkinGuide.Visibility = Visibility.Collapsed;
            }
            else
            {
                CustomPetImage.Visibility = Visibility.Collapsed;
                EmptySkinGuide.Visibility = Visibility.Visible;
            }
        }

        private void OnAnimationTick(object sender, EventArgs e)
        {
            DateTime nowUtc = DateTime.UtcNow;
            double dt = lastTickUtc == DateTime.MinValue
                ? 0.033
                : Math.Max(0.016, Math.Min(0.08, (nowUtc - lastTickUtc).TotalSeconds));
            lastTickUtc = nowUtc;
            animPhase += dt;

            if (hiddenByFullscreen) return;

            TryIdleAct();

            float energy = (config.AudioReactive && audioMeter != null) ? audioMeter.Energy : 0f;
            float beat = (config.AudioReactive && audioMeter != null) ? audioMeter.BeatImpulse : 0f;
            bool musicPlaying = config.AudioReactive && audioMeter != null && audioMeter.NetEaseActive;
            int section = (config.AudioReactive && audioMeter != null) ? audioMeter.SectionState : 0;

            double beatScaleFactor = currentPomodoroPhase == PomodoroPhase.Focus ? 0.35 : 1.0;
            bool steadyScene = mcRenderer.IsLargeScene;

            if (steadyScene)
            {
                springVelY = 0;
                springScaleY = 1.0;
            }
            else
            {
                if (beat > 0.22f) springVelY -= beat * 1.45 * beatScaleFactor;
                double targetY = 1.0 + Math.Sin(animPhase * 2.4) * 0.014;
                double accel = (targetY - springScaleY) * 130.0 - springVelY * 12.5;
                springVelY += accel * dt;
                springScaleY = Math.Max(0.84, Math.Min(1.14, springScaleY + springVelY * dt));
            }
            double scaleX = 1.0 + (1.0 - springScaleY) * 0.50;

            if (!isDragging) dragSwingAngle *= 0.84;
            double swayAmp = steadyScene ? 0.0 : (musicPlaying ? (1.5 + energy * 4.2) * beatScaleFactor : 0.6);
            double angle = isDragging ? dragSwingAngle : (Math.Sin(animPhase * 3.8) * swayAmp + dragSwingAngle);

            PetScaleTransform.ScaleX = scaleX;
            PetScaleTransform.ScaleY = springScaleY;
            PetRotateTransform.Angle = angle;
            PetTranslateTransform.Y = (1.0 - springScaleY) * 5.0;

            double heartAge = animPhase - heartStartPhase;
            if (heartAge >= 0 && heartAge < 1.1)
            {
                double p = heartAge / 1.1;
                HeartParticle.Opacity = Math.Sin(p * Math.PI);
                HeartParticle.Margin = new Thickness(Math.Sin(p * 6.0) * 10.0, -8 - p * 34.0, 0, 0);
            }
            else if (HeartParticle.Opacity > 0)
            {
                HeartParticle.Opacity = 0;
            }

            if (!mcRenderer.HasSkin) return;

            // 主歌 ↔ 副歌 Drop 自动演出编排（5 秒防抖冷却）
            if (musicPlaying && config.AutoChorusDance && animPhase >= nextAutoPoseSwitchAt)
            {
                if (section == 1 && autoMusicPose != McPetPose.JumpCheer && autoMusicPose != McPetPose.SpinDance)
                {
                    autoMusicPose = rng.Next(2) == 0 ? McPetPose.JumpCheer : McPetPose.SpinDance;
                    nextAutoPoseSwitchAt = animPhase + 5.5;
                }
                else if (section == -1 && autoMusicPose != McPetPose.SitSwing)
                {
                    autoMusicPose = McPetPose.SitSwing;
                    nextAutoPoseSwitchAt = animPhase + 5.0;
                }
                else if (section == 0 && autoMusicPose != McPetPose.Music)
                {
                    autoMusicPose = McPetPose.Music;
                    nextAutoPoseSwitchAt = animPhase + 4.5;
                }
            }
            else if (!musicPlaying)
            {
                autoMusicPose = McPetPose.Music;
            }

            double lookX = 0, lookY = 0;
            Point pt = GetCursorDipPoint();
            double cx = Left + Width * 0.5;
            double cy = Top + Height * 0.5;
            lookX = Math.Max(-1.0, Math.Min(1.0, (pt.X - cx) / 300.0));
            lookY = Math.Max(-1.0, Math.Min(1.0, (pt.Y - cy) / 300.0));

            McPetPose mcPose = McPetPose.Idle;
            if (isDragging) mcPose = McPetPose.Drag;
            else if (isAiThinking) mcPose = McPetPose.Think;
            else if (animPhase < happyUntil) mcPose = patPose;
            else if (lockedMcPose.HasValue) mcPose = lockedMcPose.Value;
            else if (currentPomodoroPhase == PomodoroPhase.Focus) mcPose = McPetPose.Focus;
            else if (musicPlaying) mcPose = config.AutoChorusDance ? autoMusicPose : McPetPose.Music;
            else if (lifeEventPose.HasValue && animPhase < lifeEventUntil) mcPose = lifeEventPose.Value;
            else if (config.LifeScheduleEnabled && lifeBlock != null && lifeBlock.HasBlock) mcPose = lifeBlock.Pose;
            else if (currentPomodoroPhase == PomodoroPhase.Idle && !config.LifeScheduleEnabled) mcPose = McPetPose.Sleep;

            if (config.AudioReactive && audioMeter != null) audioMeter.CopyBands(spectrumBands);
            else Array.Clear(spectrumBands, 0, spectrumBands.Length);

            mcRenderer.Render(mcPose, animPhase, energy, beat, lookX, lookY, spectrumBands);
        }

        private void CheckFullscreenHide()
        {
            // 用户主动隐藏或合体做客隐藏优先：全屏状态变化不得把它重新弹出来
            if (hiddenByUser || hiddenByMerge) return;

            if (!config.HideOnFullscreen)
            {
                if (hiddenByFullscreen)
                {
                    hiddenByFullscreen = false;
                    Visibility = Visibility.Visible;
                }
                return;
            }

            try
            {
                IntPtr fg = GetForegroundWindow();
                IntPtr self = new WindowInteropHelper(this).Handle;
                if (fg == IntPtr.Zero || fg == self) return;

                RECT rc;
                if (!GetWindowRect(fg, out rc)) return;
                int w = rc.Right - rc.Left;
                int h = rc.Bottom - rc.Top;
                if (w <= 0 || h <= 0) return;

                // 按「前台窗口所在的那台显示器」判定全屏：副屏、负坐标屏也能识别（此前只认主屏原点，副屏全屏不会隐藏）
                bool isFs = false;
                var mi = new MONITORINFO();
                mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
                IntPtr monitor = MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST);
                if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref mi))
                {
                    const int tol = 1;
                    isFs = rc.Left <= mi.rcMonitor.Left + tol &&
                           rc.Top <= mi.rcMonitor.Top + tol &&
                           rc.Right >= mi.rcMonitor.Right - tol &&
                           rc.Bottom >= mi.rcMonitor.Bottom - tol;
                }
                else
                {
                    DpiScale dpi = VisualTreeHelper.GetDpi(this);
                    double sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
                    double sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
                    isFs = w >= SystemParameters.PrimaryScreenWidth * sx - 2 &&
                           h >= SystemParameters.PrimaryScreenHeight * sy - 2 &&
                           rc.Left <= 2 && rc.Top <= 2;
                }

                if (isFs && !hiddenByFullscreen)
                {
                    hiddenByFullscreen = true;
                    Visibility = Visibility.Hidden;
                }
                else if (!isFs && hiddenByFullscreen)
                {
                    hiddenByFullscreen = false;
                    Visibility = Visibility.Visible;
                }
            }
            catch { }
        }

        private void OnPetMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (config.ClickThrough || isOrbiting || isMergingTransition) return;
            isDragging = true;
            movedDuringDrag = false;
            dragStartScreen = GetCursorDipPoint();
            dragLastScreen = dragStartScreen;
            RootCanvas.CaptureMouse();
            RefreshAllFrameIntervals();
        }

        private void OnPetMouseMove(object sender, MouseEventArgs e)
        {
            if (isOrbiting)
            {
                Point current = GetCursorDipPoint();
                double totalDx = current.X - orbitStartScreen.X;
                double totalDy = current.Y - orbitStartScreen.Y;
                if (!movedDuringOrbit && (Math.Abs(totalDx) > 5 || Math.Abs(totalDy) > 5))
                {
                    movedDuringOrbit = true;
                }
                if (movedDuringOrbit)
                {
                    double dx = current.X - orbitLastScreen.X;
                    double dy = current.Y - orbitLastScreen.Y;
                    if (Math.Abs(dx) > 0.5 || Math.Abs(dy) > 0.5)
                    {
                        orbitLastScreen = current;
                        mcRenderer.UserYawOffset += (float)(dx * 0.020);
                        mcRenderer.UserPitchOffset = Math.Max(-0.65f, Math.Min(0.55f, mcRenderer.UserPitchOffset + (float)(dy * 0.014)));
                    }
                }
                return;
            }
            if (!isDragging) return;

            // 关键：窗口 Left/Top 的单位是 DIP，而 PointToScreen / GetCursorPos 返回物理像素。
            // 高 DPI（125%/150%）下直接相减会把位移放大同样的倍数，导致桌宠移动快于鼠标、冲出屏幕。
            Point cur = GetCursorDipPoint();
            double mdx = cur.X - dragStartScreen.X;
            double mdy = cur.Y - dragStartScreen.Y;
            double stepX = cur.X - dragLastScreen.X;
            double stepY = cur.Y - dragLastScreen.Y;
            dragLastScreen = cur;
            if (Math.Abs(mdx) > 4 || Math.Abs(mdy) > 4)
            {
                movedDuringDrag = true;
                double targetSwing = Math.Max(-22.0, Math.Min(22.0, -stepX * 1.15));
                dragSwingAngle = dragSwingAngle * 0.72 + targetSwing * 0.28;
            }

            // 用增量步进而非“起始点 + 总位移”，跨不同缩放比例的显示器时不会跳变。
            if (stepX == 0 && stepY == 0) return;
            Left += stepX;
            Top += stepY;
        }

        /// <summary>把当前光标位置换算成窗口所在的 DIP 坐标系，供拖曳使用。</summary>
        private Point GetCursorDipPoint()
        {
            POINT pt;
            if (!GetCursorPos(out pt)) return isOrbiting ? orbitLastScreen : dragLastScreen;
            DpiScale dpi = VisualTreeHelper.GetDpi(this);
            if (dpi.DpiScaleX <= 0 || dpi.DpiScaleY <= 0) return new Point(pt.X, pt.Y);
            return new Point(pt.X / dpi.DpiScaleX, pt.Y / dpi.DpiScaleY);
        }

        private void OnPetMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!isDragging) return;
            isDragging = false;
            RootCanvas.ReleaseMouseCapture();
            RefreshAllFrameIntervals();

            if (movedDuringDrag)
            {
                springVelY -= 2.4;
                PositionCommitted?.Invoke(Left, Top);
                DragFinished?.Invoke(Left + ActualWidth * 0.5, Top + ActualHeight * 0.5);
            }
            else
            {
                double intensity = bondService != null ? bondService.PatIntensity(petId) : 0.5;
                int upgradedTier = 0;
                if (bondService != null) bondService.RecordPat(petId, out upgradedTier);
                int rapidCount;
                string patLine = patPool.Pick(intensity, IsMusicPlaying, out rapidCount);
                PetPatted?.Invoke();
                PetPattedDetailed?.Invoke(intensity, rapidCount);
                if (upgradedTier > pendingTierNotice) pendingTierNotice = upgradedTier;
                // 陌生阶段不是「躲」，是「拘谨地打量」：用 Curious 而非 Pat，且时长不至于让人以为没触发
                patPose = intensity < 0.35 ? McPetPose.Curious : McPetPose.Pat;
                happyUntil = animPhase + (1.4 + intensity * 1.4);
                heartStartPhase = animPhase;
                springVelY -= 2.2;
                ShowBubble(patLine, 3.2);
            }
        }

        /// <summary>
        /// 它自己的小心思：隔一分多钟自己想做点什么，而不是一直等人来摸。
        /// 专注、安静时段、放歌、被拖动、AI 说话时一律不打扰——错过就在下一轮再来。
        /// </summary>
        private void TryIdleAct()
        {
            if (TryFlushPendingFeedback()) return;
            if (DateTime.UtcNow < nextIdleActUtc) return;
            // 先排下一次：被过滤条件拦下时不至于每帧重试
            nextIdleActUtc = DateTime.UtcNow.AddSeconds(45 + rng.NextDouble() * 75);

            if (currentPomodoroPhase == PomodoroPhase.Focus) return;
            if (lifeBlock != null && lifeBlock.Quiet) return;
            if (IsMusicPlaying) return;
            if (isDragging || isAiThinking) return;
            if (!IsVisible) return;

            int tier = bondService != null ? PetBondService.TierLevel(bondService.Get(petId).Bond) : 0;
            if (tier >= 2 && bondService != null)
            {
                double idleMinutes = (DateTime.UtcNow - bondService.Get(petId).LastInteractUtc).TotalMinutes;
                if (idleMinutes >= 10.0 && rng.NextDouble() < 0.15)
                {
                    PlayLifePose(McPetPose.Sleep, 5.0);
                    if (rng.NextDouble() < 0.30) ShowLifeBubble("呼…稍微眯一会儿", 3.0);
                    return;
                }
            }

            switch (rng.Next(tier >= 1 ? 5 : 3))
            {
                case 0:
                    PlayLifePose(McPetPose.Curious, 3.0);
                    if (rng.NextDouble() < 0.30) ShowLifeBubble("嗯…有什么新鲜事吗", 3.0);
                    break;
                case 1:
                    PlayLifePose(McPetPose.Think, 4.0);
                    break;
                case 2:
                    PlayLifePose(McPetPose.Stretch, 4.0);
                    if (rng.NextDouble() < 0.25) ShowLifeBubble("唔——伸展一下", 2.5);
                    break;
                case 3:
                    PlayLifePose(McPetPose.Wave, 2.6);
                    if (rng.NextDouble() < 0.35) ShowLifeBubble("嗨~在忙什么呢", 2.8);
                    break;
                default:
                    PlayLifePose(McPetPose.SitSwing, 4.5);
                    if (rng.NextDouble() < 0.25) ShowLifeBubble("坐一会儿晃晃腿~", 2.8);
                    break;
            }
        }

        /// <summary>
        /// 初次见面：等 4 秒再开口，避免刚启动就抢注意力。
        /// 这是防「陌生期流失」最直接的一招——第一次启动就让它先说话，而不是等用户来摸。
        /// </summary>
        private void ScheduleFirstGreeting()
        {
            if (bondService == null || !bondService.ShouldGreet(petId)) return;
            greetTimer?.Stop();
            greetTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            greetTimer.Tick += delegate
            {
                greetTimer?.Stop();
                if (bondService.ShouldGreet(petId))
                {
                    bondService.MarkGreeted(petId);
                    ShowBubble("你好呀，我是刚搬来的…（摸摸头试试？）", 5.0);
                }
            };
            greetTimer.Start();
        }

        private void OnCapsuleMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (currentPomodoroPhase == PomodoroPhase.WaitingSongEnd) pomodoro?.TriggerWaitingSwitchNow();
            else pomodoro?.TogglePause();
        }

        private void OnPetMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (config.ClickThrough || isDragging || isMergingTransition) return;
            isOrbiting = true;
            movedDuringOrbit = false;
            orbitStartScreen = GetCursorDipPoint();
            orbitLastScreen = orbitStartScreen;
            RootCanvas.CaptureMouse();
            RefreshAllFrameIntervals();
            e.Handled = true;
        }

        private void OnPetMouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!isOrbiting) return;
            isOrbiting = false;
            RefreshAllFrameIntervals();
            if (RootCanvas.IsMouseCaptured) RootCanvas.ReleaseMouseCapture();
            if (movedDuringOrbit)
            {
                e.Handled = true;
                return;
            }
            if (config.ClickThrough) return;
            OpenQuickMenu();
            e.Handled = true;
        }

        private void OpenQuickMenu()
        {
            try { activeQuickMenu?.Close(); } catch { }

            var mergedGuests = GetMergedGuests != null ? GetMergedGuests() : null;
            bool hasGuests = mergedGuests != null && mergedGuests.Count > 0;
            bool canToggleScene = !(hasGuests && config.McSceneEnabled);

            var boundPet = config.Pets != null
                ? config.Pets.Find(p => string.Equals(p.Id, petId, StringComparison.OrdinalIgnoreCase))
                : null;
            string petDisplay = boundPet != null && !string.IsNullOrWhiteSpace(boundPet.Name) ? boundPet.Name : "桌宠";
            string mcSavePath = boundPet != null ? (boundPet.McSavePath ?? "") : "";

            Func<string> getFocusLabel = () =>
            {
                if (currentPomodoroPhase == PomodoroPhase.Idle) return "开始专注";
                if (currentPomodoroPhase == PomodoroPhase.WaitingSongEnd) return "立即切歌";
                return isPomodoroPaused ? "继续专注" : "暂停专注";
            };

            var quick = new PetQuickMenuWindow(
                petDisplay,
                mcSavePath,
                config.McSceneEnabled,
                canToggleScene,
                getFocusLabel,
                GetMcMaidSnapshot,
                GetMcPantrySnacks,
                FeedMcSnackAsync,
                BuildPoseQuickOptions,
                BuildMoreQuickOptions);

            quick.ChatRequested += OpenChatInputBar;
            quick.ToggleSceneRequested += () => ToggleSceneRequested?.Invoke();
            quick.PomodoroToggleRequested += () =>
            {
                if (currentPomodoroPhase == PomodoroPhase.Idle) pomodoro?.StartFocus();
                else if (currentPomodoroPhase == PomodoroPhase.WaitingSongEnd) pomodoro?.TriggerWaitingSwitchNow();
                else pomodoro?.TogglePause();
            };
            quick.SettingsRequested += () => OpenSettingsRequested?.Invoke();
            quick.SpawnPetRequested += () => SpawnCompanionRequested?.Invoke();
            quick.HidePetRequested += () => HidePetRequested?.Invoke();

            activeQuickMenu = quick;
            quick.PositionNear(GetCursorDipPoint());
            quick.Show();
            quick.Activate();
        }

        private List<PetQuickMenuWindow.QuickActionOption> BuildPoseQuickOptions()
        {
            var list = new List<PetQuickMenuWindow.QuickActionOption>();
            if (mcRenderer.IsBedrockModel)
            {
                list.Add(new PetQuickMenuWindow.QuickActionOption
                {
                    Label = "自动（随状态与音乐切换）",
                    IsSelected = string.IsNullOrEmpty(lockedBedrockAnim),
                    OnClick = () =>
                    {
                        lockedBedrockAnim = null;
                        mcRenderer.BedrockAnimationOverride = null;
                    }
                });
                foreach (string animName in mcRenderer.BedrockPlayableAnimations)
                {
                    string captured = animName;
                    list.Add(new PetQuickMenuWindow.QuickActionOption
                    {
                        Label = FormatBedrockAnimLabel(animName),
                        IsSelected = string.Equals(lockedBedrockAnim, animName, StringComparison.OrdinalIgnoreCase),
                        OnClick = () =>
                        {
                            lockedBedrockAnim = captured;
                            mcRenderer.BedrockAnimationOverride = captured;
                        }
                    });
                }
            }
            else
            {
                var mergedGuests = GetMergedGuests != null ? GetMergedGuests() : null;
                bool hasGuests = mergedGuests != null && mergedGuests.Count > 0;

                var poses = new List<Tuple<string, McPetPose?>>
                {
                    Tuple.Create("自动（随音乐主歌/副歌编排）", (McPetPose?)null)
                };
                if (hasGuests)
                {
                    poses.Add(Tuple.Create("🤝 多人：击掌互动", (McPetPose?)McPetPose.HighFive));
                    poses.Add(Tuple.Create("💬 多人：面对面聊天", (McPetPose?)McPetPose.Chatting));
                    poses.Add(Tuple.Create("🎤 多人：C 位主唱与伴舞", (McPetPose?)McPetPose.StageSolo));
                    poses.Add(Tuple.Create("🪑 多人：围坐聊天", (McPetPose?)McPetPose.CircleSit));
                    poses.Add(Tuple.Create("🫶 多人：围圈牵手", (McPetPose?)McPetPose.CircleHold));
                    poses.Add(Tuple.Create("😴 多人：一起打盹", (McPetPose?)McPetPose.CircleNap));
                }
                poses.AddRange(new[]
                {
                    Tuple.Create("🪑 坐下晃腿", (McPetPose?)McPetPose.SitSwing),
                    Tuple.Create("🎉 欢呼跳跃", (McPetPose?)McPetPose.JumpCheer),
                    Tuple.Create("💃 原地转圈舞", (McPetPose?)McPetPose.SpinDance),
                    Tuple.Create("🙆 伸懒腰", (McPetPose?)McPetPose.Stretch),
                    Tuple.Create("🚶 踏步走", (McPetPose?)McPetPose.Walk),
                    Tuple.Create("🧐 歪头好奇", (McPetPose?)McPetPose.Curious),
                    Tuple.Create("🎧 节奏打碟摇摆", (McPetPose?)McPetPose.DjBeat),
                    Tuple.Create("🫡 敬礼", (McPetPose?)McPetPose.Salute),
                    Tuple.Create("👏 鼓掌", (McPetPose?)McPetPose.Clap),
                    Tuple.Create("🙇 鞠躬致意", (McPetPose?)McPetPose.Bow),
                    Tuple.Create("👋 挥手打招呼", (McPetPose?)McPetPose.Wave),
                    Tuple.Create("🤔 托腮思考", (McPetPose?)McPetPose.Think),
                    Tuple.Create("😴 贴地打瞌睡", (McPetPose?)McPetPose.Sleep)
                });
                foreach (var p in poses)
                {
                    McPetPose? capturedPose = p.Item2;
                    bool selected = (!capturedPose.HasValue && !lockedMcPose.HasValue) ||
                                    (capturedPose.HasValue && lockedMcPose.HasValue && capturedPose.Value == lockedMcPose.Value);
                    list.Add(new PetQuickMenuWindow.QuickActionOption
                    {
                        Label = p.Item1,
                        IsSelected = selected,
                        OnClick = () => { lockedMcPose = capturedPose; }
                    });
                }

                if (hasGuests)
                {
                    string syncMode = config != null ? (config.MultiPetSyncMode ?? "synced") : "synced";
                    bool isStaggered = string.Equals(syncMode, "staggered", StringComparison.OrdinalIgnoreCase);
                    list.Add(new PetQuickMenuWindow.QuickActionOption
                    {
                        Label = "⚡ 节奏：全员齐舞",
                        IsSelected = !isStaggered,
                        OnClick = () => MultiPetSyncModeChanged?.Invoke("synced")
                    });
                    list.Add(new PetQuickMenuWindow.QuickActionOption
                    {
                        Label = "🌊 节奏：错拍波浪舞",
                        IsSelected = isStaggered,
                        OnClick = () => MultiPetSyncModeChanged?.Invoke("staggered")
                    });
                }
            }

            var bedrockTexNames = mcRenderer.BedrockTextureNames;
            if (bedrockTexNames != null && bedrockTexNames.Count > 1)
            {
                int curTex = config != null ? config.BedrockTextureIndex : 0;
                for (int i = 0; i < bedrockTexNames.Count; i++)
                {
                    int capturedIdx = i;
                    string texName = string.IsNullOrWhiteSpace(bedrockTexNames[i]) ? ("贴图 " + (i + 1)) : bedrockTexNames[i];
                    list.Add(new PetQuickMenuWindow.QuickActionOption
                    {
                        Label = "🎨 贴图：" + texName,
                        IsSelected = curTex == i,
                        OnClick = () => BedrockTextureChangeRequested?.Invoke(capturedIdx)
                    });
                }
            }
            return list;
        }

        private List<PetQuickMenuWindow.QuickActionOption> BuildMoreQuickOptions()
        {
            var list = new List<PetQuickMenuWindow.QuickActionOption>();
            if (DesktopPetAiService.IsLocalAiConfigured())
            {
                list.Add(new PetQuickMenuWindow.QuickActionOption
                {
                    Label = "🎵 锐评歌曲",
                    OnClick = () => AiCommentSongRequested?.Invoke()
                });
            }

            if (currentPomodoroPhase != PomodoroPhase.Idle)
            {
                list.Add(new PetQuickMenuWindow.QuickActionOption
                {
                    Label = "⏹ 停止 / 重置番茄钟",
                    OnClick = () => pomodoro?.Reset()
                });
                if (currentPomodoroPhase == PomodoroPhase.Focus || currentPomodoroPhase == PomodoroPhase.ShortBreak || currentPomodoroPhase == PomodoroPhase.LongBreak)
                {
                    list.Add(new PetQuickMenuWindow.QuickActionOption
                    {
                        Label = "⏳ 心流顺延 +5 分钟",
                        OnClick = () => pomodoro?.ExtendFocus(5)
                    });
                }
            }

            string curLight = string.IsNullOrWhiteSpace(config.McLightingMode) ? "auto" : config.McLightingMode.Trim().ToLowerInvariant();
            var lightModes = new[]
            {
                Tuple.Create("auto", "🌤 光影：跟随时间"),
                Tuple.Create("day", "☀ 光影：白天"),
                Tuple.Create("sunset", "🌅 光影：黄昏"),
                Tuple.Create("night", "🌙 光影：夜晚")
            };
            foreach (var lm in lightModes)
            {
                string modeKey = lm.Item1;
                list.Add(new PetQuickMenuWindow.QuickActionOption
                {
                    Label = lm.Item2,
                    IsSelected = string.Equals(curLight, modeKey, StringComparison.OrdinalIgnoreCase),
                    OnClick = () => LightingModeChanged?.Invoke(modeKey)
                });
            }

            var visitTargets = GetVisitTargets != null ? GetVisitTargets() : null;
            if (visitTargets != null)
            {
                foreach (var target in visitTargets)
                {
                    if (!target.Item3) continue;
                    string targetId = target.Item1;
                    list.Add(new PetQuickMenuWindow.QuickActionOption
                    {
                        Label = "🚶 去找 " + target.Item2 + " 玩",
                        OnClick = () => VisitPetRequested?.Invoke(targetId)
                    });
                }
            }

            var mergedGuests = GetMergedGuests != null ? GetMergedGuests() : null;
            if (mergedGuests != null)
            {
                foreach (var guest in mergedGuests)
                {
                    string guestId = guest.Item1;
                    list.Add(new PetQuickMenuWindow.QuickActionOption
                    {
                        Label = "👋 放回伙伴：" + guest.Item2,
                        OnClick = () => SplitGuestRequested?.Invoke(guestId)
                    });
                }
            }

            list.Add(new PetQuickMenuWindow.QuickActionOption
            {
                Label = "↺ 重置 3D 视角与缩放",
                OnClick = () => mcRenderer.ResetCameraOrbit()
            });
            list.Add(new PetQuickMenuWindow.QuickActionOption
            {
                Label = "👻 开启鼠标穿透（设置页可关）",
                OnClick = () => ToggleClickThroughRequested?.Invoke()
            });
            if (config != null && config.Pets != null && config.Pets.Count > 1)
            {
                list.Add(new PetQuickMenuWindow.QuickActionOption
                {
                    Label = "🗑 移除这只桌宠",
                    OnClick = () => RemovePetRequested?.Invoke()
                });
            }
            return list;
        }


        private static string FormatBedrockAnimLabel(string animName)
        {
            string n = (animName ?? "").Trim().ToLowerInvariant();
            if (n.StartsWith("dance", StringComparison.Ordinal)) return "💃 " + animName;
            if (n == "keyboard") return "🎹 " + animName;
            if (n == "sit" || n == "chair") return "🪑 " + animName;
            if (n == "sleep") return "😴 " + animName;
            if (n == "beg") return "🥺 " + animName;
            if (n == "picnic") return "🧺 " + animName;
            if (n == "gomoku") return "⚫ " + animName;
            if (n == "walk" || n == "run") return "🚶 " + animName;
            if (n == "idle" || n == "idle2") return "🌸 " + animName;
            if (n.StartsWith("extra", StringComparison.Ordinal) || n.StartsWith("action", StringComparison.Ordinal))
                return "✨ " + animName;
            return "🎭 " + animName;
        }

        /// <summary>
        /// 入场动画：淡入 + 上浮落位 + 轻果冻回弹，非安静/专注时段顺带挥手或歪头打招呼。
        /// </summary>
        internal void PlayEntranceAnimation(string bubbleText = null)
        {
            if (entranceTimer != null)
            {
                entranceTimer.Stop();
                entranceTimer = null;
            }

            double targetTop = Top;
            double targetOpacity = config != null ? config.Opacity : 1.0;
            double startOffset = 18.0;
            Opacity = 0.0;
            Top = targetTop + startOffset;

            DateTime startUtc = DateTime.UtcNow;
            const double durationSec = 0.55;
            bool greeted = false;

            entranceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            entranceTimer.Tick += delegate
            {
                double p = (DateTime.UtcNow - startUtc).TotalSeconds / durationSec;
                if (p >= 1.0)
                {
                    entranceTimer.Stop();
                    entranceTimer = null;
                    Opacity = targetOpacity;
                    Top = targetTop;
                    springVelY -= 1.4;

                    if (!greeted)
                    {
                        greeted = true;
                        bool quiet = (lifeBlock != null && lifeBlock.Quiet) || currentPomodoroPhase == PomodoroPhase.Focus;
                        if (!quiet)
                        {
                            bool familiar = bondService != null && bondService.PatIntensity(petId) >= 0.35;
                            PlayLifePose(familiar ? McPetPose.Wave : McPetPose.Curious, 2.2);
                            ShowLifeBubble(string.IsNullOrEmpty(bubbleText) ? "我来啦~" : bubbleText, 2.2);
                        }
                    }
                    return;
                }

                double ease = 1.0 - Math.Pow(1.0 - p, 3.0);
                Opacity = targetOpacity * ease;
                Top = targetTop + startOffset * (1.0 - ease);
            };
            entranceTimer.Start();
        }

        internal void PlayBouncePop(string bubbleText = null)
        {
            springVelY -= 1.8;
            if (!string.IsNullOrEmpty(bubbleText))
            {
                ShowLifeBubble(bubbleText, 2.5);
            }
        }

        /// <summary>
        /// 走向目标位置 -> 轻弹跳淡出 -> 隐藏自身并回调合并逻辑。
        /// </summary>
        internal void WalkToAndFadeOut(double targetLeft, double targetTop, string bubbleText, Action onCompleted)
        {
            if (isMergingTransition) return;
            isMergingTransition = true;

            if (walkMergeTimer != null)
            {
                walkMergeTimer.Stop();
                walkMergeTimer = null;
            }

            double startLeft = Left;
            double startTop = Top;
            double dist = Math.Sqrt((targetLeft - startLeft) * (targetLeft - startLeft) + (targetTop - startTop) * (targetTop - startTop));
            double walkDuration = dist > 20.0 ? Math.Min(0.75, Math.Max(0.32, dist / 420.0)) : 0.12;
            const double fadeDuration = 0.32;

            if (dist > 20.0) PlayLifePose(McPetPose.Walk, walkDuration + 0.5);

            DateTime startUtc = DateTime.UtcNow;
            double startOpacity = config != null ? config.Opacity : 1.0;
            bool fadeStarted = false;

            walkMergeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
            walkMergeTimer.Tick += delegate
            {
                double elapsed = (DateTime.UtcNow - startUtc).TotalSeconds;
                if (elapsed < walkDuration)
                {
                    double p = elapsed / walkDuration;
                    double ease = 1.0 - Math.Pow(1.0 - p, 2.0);
                    Left = startLeft + (targetLeft - startLeft) * ease;
                    Top = startTop + (targetTop - startTop) * ease;
                    return;
                }

                if (!fadeStarted)
                {
                    fadeStarted = true;
                    Left = targetLeft;
                    Top = targetTop;
                    springVelY -= 1.5;
                    if (!string.IsNullOrEmpty(bubbleText)) ShowLifeBubble(bubbleText, 1.5);
                }

                double fadeElapsed = elapsed - walkDuration;
                double fp = fadeElapsed / fadeDuration;
                if (fp >= 1.0)
                {
                    walkMergeTimer.Stop();
                    walkMergeTimer = null;
                    Hide();
                    Opacity = startOpacity;
                    isMergingTransition = false;
                    onCompleted?.Invoke();
                    return;
                }

                Opacity = Math.Max(0.0, startOpacity * (1.0 - fp));
            };
            walkMergeTimer.Start();
        }
    }
}
