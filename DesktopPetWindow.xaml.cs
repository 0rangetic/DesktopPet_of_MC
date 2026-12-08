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
        private bool isDragging;
        private Point dragStartScreen;
        private bool movedDuringDrag;
        private bool isOrbiting;
        private bool movedDuringOrbit;
        private Point orbitStartScreen;
        private Point orbitLastScreen;
        private bool hiddenByFullscreen;
        private bool hiddenByUser;
        private bool isMergingTransition;
        private DispatcherTimer entranceTimer;
        private DispatcherTimer walkMergeTimer;

        public event Action<double, double> PositionCommitted;
        public event Action<double, double> DragFinished;
        public event Action OpenSettingsRequested;
        public event Action ToggleClickThroughRequested;
        public event Action ToggleSceneRequested;
        public event Action<string> LightingModeChanged;
        public event Action<string> VisitPetRequested;
        public event Action<string> SplitGuestRequested;
        public event Action HidePetRequested;
        public event Action SpawnCompanionRequested;
        public event Action<string> AiChatSubmitted;
        public event Action AiCommentSongRequested;
        public event Action<string> PomodoroPresetChangeRequested;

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

            animTimer = new DispatcherTimer(DispatcherPriority.Render)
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
            };

            Loaded += OnLoaded;
            Closed += OnClosed;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            ApplyWindowStyles();
            ApplyConfig(config, true);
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
                if (!hiddenByUser) Visibility = Visibility.Visible;
            }
        }

        private void OnClosed(object sender, EventArgs e)
        {
            animTimer.Stop();
            bubbleTimer.Stop();
            presenceTimer.Stop();
        }

        private void OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            // 看不见就不渲染：隐藏（托盘/热键/全屏）时停掉动画定时器，避免后台白烧 CPU；恢复可见时立即接上
            if (IsVisible)
            {
                if (!animTimer.IsEnabled) animTimer.Start();
            }
            else
            {
                animTimer.Stop();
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
            else
            {
                Show();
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
        }

        internal void UpdatePomodoroState(PomodoroStateSnapshot snap)
        {
            if (snap == null) return;
            currentPomodoroPhase = snap.Phase;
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
            double nextSize = Math.Max(110.0, Math.Min(480.0, config.SizePx * factor));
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
            e.Handled = true;
        }

        private void OnChatInputKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                SubmitChatInput();
            }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                ChatInputBar.Visibility = Visibility.Collapsed;
            }
        }

        private void OnChatSendClick(object sender, RoutedEventArgs e)
        {
            SubmitChatInput();
        }

        private void SubmitChatInput()
        {
            string text = (ChatInputBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(text)) return;
            ChatInputBox.Text = "";
            ChatInputBar.Visibility = Visibility.Collapsed;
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
            const double dt = 0.033;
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
            POINT pt;
            if (GetCursorPos(out pt))
            {
                double cx = Left + Width * 0.5;
                double cy = Top + Height * 0.5;
                lookX = Math.Max(-1.0, Math.Min(1.0, (pt.X - cx) / 300.0));
                lookY = Math.Max(-1.0, Math.Min(1.0, (pt.Y - cy) / 300.0));
            }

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
            // 用户主动隐藏（热键）优先：全屏状态变化不得把它重新弹出来
            if (hiddenByUser) return;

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
                    isFs = w >= SystemParameters.PrimaryScreenWidth - 2 && h >= SystemParameters.PrimaryScreenHeight - 2 &&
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
            if (config.ClickThrough) return;
            isDragging = true;
            movedDuringDrag = false;
            dragStartScreen = GetCursorDipPoint();
            dragLastScreen = dragStartScreen;
            RootCanvas.CaptureMouse();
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

            if (movedDuringDrag)
            {
                springVelY -= 2.4;
                PositionCommitted?.Invoke(Left, Top);
                DragFinished?.Invoke(Left + ActualWidth * 0.5, Top + ActualHeight * 0.5);
            }
            else
            {
                double intensity = bondService != null ? bondService.PatIntensity(petId) : 0.5;
                if (bondService != null) bondService.RecordPat(petId);
                // 陌生阶段不是「躲」，是「拘谨地打量」：用 Curious 而非 Pat，且时长不至于让人以为没触发
                patPose = intensity < 0.35 ? McPetPose.Curious : McPetPose.Pat;
                happyUntil = animPhase + (1.4 + intensity * 1.4);
                heartStartPhase = animPhase;
                springVelY -= 2.2;
                ShowBubble(PickPatLine(intensity), 3.2);
            }
        }

        /// <summary>
        /// 它自己的小心思：隔一分多钟自己想做点什么，而不是一直等人来摸。
        /// 专注、安静时段、放歌、被拖动、AI 说话时一律不打扰——错过就在下一轮再来。
        /// </summary>
        private void TryIdleAct()
        {
            if (DateTime.UtcNow < nextIdleActUtc) return;
            // 先排下一次：被过滤条件拦下时不至于每帧重试
            nextIdleActUtc = DateTime.UtcNow.AddSeconds(45 + rng.NextDouble() * 75);

            if (currentPomodoroPhase == PomodoroPhase.Focus) return;
            if (lifeBlock != null && lifeBlock.Quiet) return;
            if (IsMusicPlaying) return;
            if (isDragging || isAiThinking) return;
            if (!IsVisible) return;

            switch (rng.Next(3))
            {
                case 0:
                    PlayLifePose(McPetPose.Curious, 3.0);
                    if (rng.NextDouble() < 0.30) ShowLifeBubble("嗯…有什么新鲜事吗", 3.0);
                    break;
                case 1:
                    PlayLifePose(McPetPose.Think, 4.0);
                    break;
                default:
                    PlayLifePose(McPetPose.Stretch, 4.0);
                    if (rng.NextDouble() < 0.25) ShowLifeBubble("唔——伸展一下", 2.5);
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
            var greetTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            greetTimer.Tick += delegate
            {
                greetTimer.Stop();
                if (bondService.ShouldGreet(petId))
                {
                    bondService.MarkGreeted(petId);
                    ShowBubble("你好呀，我是刚搬来的…（摸摸头试试？）", 5.0);
                }
            };
            greetTimer.Start();
        }

        /// <summary>按亲密度取摸头台词：陌生时警惕短促，亲近时才说黏人的话。</summary>
        private string PickPatLine(double intensity)
        {
            if (intensity < 0.35)
            {
                // 陌生不等于冷漠：疑问句是「好奇」，不是「不认识你」
                string[] distant =
                {
                    "…嗯？（歪头看了看你）",
                    "你好呀…你是？",
                    "（有点好奇地打量你）",
                    "…可以再摸一次吗？"
                };
                return distant[rng.Next(distant.Length)];
            }
            if (intensity > 0.7)
            {
                string[] close = { "嘿嘿…最喜欢被你摸了", "再摸一会儿也可以哦 ♪", "今天也要一直陪着我" };
                return close[rng.Next(close.Length)];
            }
            string[] normal =
            {
                "摸摸头~ 听歌心情会变好哦 ♪",
                "嘿嘿，今天也要元气满满！",
                "右键我可以开动作轮盘、AI 聊天或番茄钟~",
                "节奏不错，一起摇起来！"
            };
            return normal[rng.Next(normal.Length)];
        }

        private void OnCapsuleMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (currentPomodoroPhase == PomodoroPhase.WaitingSongEnd) pomodoro?.TriggerWaitingSwitchNow();
            else pomodoro?.TogglePause();
        }

        private void OnPetMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (config.ClickThrough) return;
            isOrbiting = true;
            movedDuringOrbit = false;
            orbitStartScreen = GetCursorDipPoint();
            orbitLastScreen = orbitStartScreen;
            RootCanvas.CaptureMouse();
            e.Handled = true;
        }

        private void OnPetMouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (isOrbiting)
            {
                isOrbiting = false;
                if (RootCanvas.IsMouseCaptured) RootCanvas.ReleaseMouseCapture();
                if (movedDuringOrbit)
                {
                    e.Handled = true;
                    return;
                }
            }
            if (config.ClickThrough) return;
            var menu = new ContextMenu
            {
                PlacementTarget = RootCanvas,
                Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint
            };

            var mergedGuests = GetMergedGuests != null ? GetMergedGuests() : null;
            bool hasGuests = mergedGuests != null && mergedGuests.Count > 0;

            var toggleSceneItem = new MenuItem
            {
                Header = hasGuests && config.McSceneEnabled
                    ? "🏞 收起场景（有伙伴做客中）"
                    : (config.McSceneEnabled ? "🏞 收起场景" : "🏞 展开场景"),
                IsEnabled = !(hasGuests && config.McSceneEnabled)
            };
            toggleSceneItem.Click += delegate { ToggleSceneRequested?.Invoke(); };
            menu.Items.Add(toggleSceneItem);

            var lightMenu = new MenuItem { Header = "🌤 生态光影" };
            string curLightMode = string.IsNullOrWhiteSpace(config.McLightingMode) ? "auto" : config.McLightingMode.Trim().ToLowerInvariant();
            var lightModes = new[]
            {
                Tuple.Create("auto", "跟随时间"),
                Tuple.Create("day", "白天"),
                Tuple.Create("sunset", "黄昏"),
                Tuple.Create("night", "夜晚")
            };
            foreach (var lm in lightModes)
            {
                string modeKey = lm.Item1;
                var lmItem = new MenuItem
                {
                    Header = lm.Item2,
                    IsCheckable = true,
                    IsChecked = string.Equals(curLightMode, modeKey, StringComparison.OrdinalIgnoreCase)
                };
                lmItem.Click += delegate { LightingModeChanged?.Invoke(modeKey); };
                lightMenu.Items.Add(lmItem);
            }
            menu.Items.Add(lightMenu);

            var visitTargets = GetVisitTargets != null ? GetVisitTargets() : null;
            if (visitTargets != null && visitTargets.Count > 0)
            {
                var visitMenu = new MenuItem { Header = "🚶 去找 TA 玩" };
                foreach (var target in visitTargets)
                {
                    string targetId = target.Item1;
                    bool canJoin = target.Item3;
                    var item = new MenuItem
                    {
                        Header = canJoin ? target.Item2 : (target.Item2 + "（已满）"),
                        IsEnabled = canJoin
                    };
                    if (canJoin) item.Click += delegate { VisitPetRequested?.Invoke(targetId); };
                    visitMenu.Items.Add(item);
                }
                menu.Items.Add(visitMenu);
            }

            if (hasGuests)
            {
                var splitMenu = new MenuItem { Header = "👋 分开玩" };
                foreach (var guest in mergedGuests)
                {
                    string guestId = guest.Item1;
                    var item = new MenuItem { Header = "放回 " + guest.Item2 };
                    item.Click += delegate { SplitGuestRequested?.Invoke(guestId); };
                    splitMenu.Items.Add(item);
                }
                menu.Items.Add(splitMenu);
            }

            menu.Items.Add(new Separator());

            var poseMenu = new MenuItem { Header = "🎭 动作轮盘" };
            AddPoseMenuItem(poseMenu, "自动（随音乐主歌/副歌编排）", null);
            poseMenu.Items.Add(new Separator());
            AddPoseMenuItem(poseMenu, "🪑 坐下晃腿", McPetPose.SitSwing);
            AddPoseMenuItem(poseMenu, "🎉 欢呼跳跃", McPetPose.JumpCheer);
            AddPoseMenuItem(poseMenu, "💃 原地转圈舞", McPetPose.SpinDance);
            AddPoseMenuItem(poseMenu, "🙆 伸懒腰", McPetPose.Stretch);
            AddPoseMenuItem(poseMenu, "🚶 踏步走", McPetPose.Walk);
            AddPoseMenuItem(poseMenu, "🧐 歪头好奇", McPetPose.Curious);
            AddPoseMenuItem(poseMenu, "🎧 节奏打碟摇摆", McPetPose.DjBeat);
            AddPoseMenuItem(poseMenu, "🫡 敬礼", McPetPose.Salute);
            AddPoseMenuItem(poseMenu, "👏 鼓掌", McPetPose.Clap);
            AddPoseMenuItem(poseMenu, "🙇 鞠躬致意", McPetPose.Bow);
            AddPoseMenuItem(poseMenu, "👋 挥手打招呼", McPetPose.Wave);
            AddPoseMenuItem(poseMenu, "🤔 托腮思考", McPetPose.Think);
            AddPoseMenuItem(poseMenu, "😴 贴地打瞌睡", McPetPose.Sleep);
            poseMenu.Items.Add(new Separator());
            AddPoseMenuItem(poseMenu, "🙌 双人：右手击掌", McPetPose.HighFive);
            AddPoseMenuItem(poseMenu, "💬 双人：面对面闲聊", McPetPose.Chatting);
            AddPoseMenuItem(poseMenu, "🌟 双人：轮流 Solo + 鼓掌", McPetPose.StageSolo);
            poseMenu.Items.Add(new Separator());
            AddPoseMenuItem(poseMenu, "🤝 多人：围圈拉手转圈", McPetPose.CircleHold);
            AddPoseMenuItem(poseMenu, "🪑 多人：围在一起坐下", McPetPose.CircleSit);
            AddPoseMenuItem(poseMenu, "🛌 多人：围在一起躺下", McPetPose.CircleNap);
            menu.Items.Add(poseMenu);

            var resetOrbit = new MenuItem { Header = "↺ 重置 3D 视角与缩放" };
            resetOrbit.Click += delegate { mcRenderer.ResetCameraOrbit(); };
            menu.Items.Add(resetOrbit);
            menu.Items.Add(new Separator());

            var chatItem = new MenuItem { Header = "💬 和桌宠聊天" };
            chatItem.Click += delegate
            {
                ChatInputBar.Visibility = Visibility.Visible;
                Activate();
                ChatInputBox.Focus();
            };
            menu.Items.Add(chatItem);

            var commentSong = new MenuItem { Header = "🎵 AI 锐评正在听的歌" };
            commentSong.Click += delegate { AiCommentSongRequested?.Invoke(); };
            menu.Items.Add(commentSong);
            menu.Items.Add(new Separator());

            var pomoItem = new MenuItem
            {
                Header = currentPomodoroPhase == PomodoroPhase.Idle
                    ? "🍅 开始专注 (" + (pomodoro != null ? pomodoro.GetFirstFocusMinutes() : 25) + " 分钟)"
                    : "⏹ 停止/重置番茄钟"
            };
            pomoItem.Click += delegate
            {
                if (currentPomodoroPhase == PomodoroPhase.Idle) pomodoro?.StartFocus();
                else pomodoro?.Reset();
            };
            menu.Items.Add(pomoItem);

            var presetMenu = new MenuItem { Header = "🎯 专注节奏" };
            var presetDefs = new[]
            {
                new[] { "classic", "经典 25/5" },
                new[] { "progressive", "渐进破冰 10-3-15-3-25-15" },
                new[] { "campus45", "校园 45/10" },
                new[] { "deep52", "深度心流 52/17" },
                new[] { "custom", "自定义序列" }
            };
            string currentPreset = (config.PomodoroPreset ?? "classic").Trim().ToLowerInvariant();
            foreach (var def in presetDefs)
            {
                string key = def[0];
                var presetItem = new MenuItem
                {
                    Header = string.Equals(key, currentPreset, StringComparison.OrdinalIgnoreCase)
                        ? "✓ " + def[1] : def[1]
                };
                presetItem.Click += delegate { PomodoroPresetChangeRequested?.Invoke(key); };
                presetMenu.Items.Add(presetItem);
            }
            menu.Items.Add(presetMenu);

            if (currentPomodoroPhase == PomodoroPhase.Focus || currentPomodoroPhase == PomodoroPhase.ShortBreak ||
                currentPomodoroPhase == PomodoroPhase.LongBreak)
            {
                var extendItem = new MenuItem { Header = "⏳ 心流顺延 +5 分钟" };
                extendItem.Click += delegate { pomodoro?.ExtendFocus(5); };
                menu.Items.Add(extendItem);
            }

            if (currentPomodoroPhase == PomodoroPhase.WaitingSongEnd)
            {
                var switchNow = new MenuItem { Header = "🎶 立即切换到目标歌曲" };
                switchNow.Click += delegate { pomodoro?.TriggerWaitingSwitchNow(); };
                menu.Items.Add(switchNow);
            }

            menu.Items.Add(new Separator());

            var playPause = new MenuItem { Header = "⏯ 播放 / 暂停" };
            playPause.Click += delegate
            {
                var state = NetEaseTransport.GetPlaybackState();
                NetEaseTransport.TrySetPlayback(state != NetEasePlaybackState.Playing);
            };
            menu.Items.Add(playPause);

            var nextTrack = new MenuItem { Header = "⏭ 下一首" };
            nextTrack.Click += delegate { NetEaseTransport.TryNextTrack(); };
            menu.Items.Add(nextTrack);
            menu.Items.Add(new Separator());

            var clickThrough = new MenuItem { Header = "👻 开启鼠标穿透（需在工具箱关闭）" };
            clickThrough.Click += delegate { ToggleClickThroughRequested?.Invoke(); };
            menu.Items.Add(clickThrough);

            var spawnItem = new MenuItem { Header = "➕ 召唤新伙伴" };
            spawnItem.Click += delegate { SpawnCompanionRequested?.Invoke(); };
            menu.Items.Add(spawnItem);

            var settingsItem = new MenuItem { Header = "⚙ 打开桌宠与番茄钟页面" };
            settingsItem.Click += delegate { OpenSettingsRequested?.Invoke(); };
            menu.Items.Add(settingsItem);

            var hideItem = new MenuItem { Header = "✕ 暂时隐藏桌宠" };
            hideItem.Click += delegate { HidePetRequested?.Invoke(); };
            menu.Items.Add(hideItem);

            Activate();
            menu.IsOpen = true;
            e.Handled = true;
        }

        private void AddPoseMenuItem(MenuItem parent, string header, McPetPose? pose)
        {
            bool selected = (!pose.HasValue && !lockedMcPose.HasValue) ||
                            (pose.HasValue && lockedMcPose.HasValue && pose.Value == lockedMcPose.Value);
            var item = new MenuItem { Header = (selected ? "✓ " : "") + header };
            item.Click += delegate { lockedMcPose = pose; };
            parent.Items.Add(item);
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
                    Opacity = 1.0;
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
                Opacity = ease;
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
                    Opacity = 1.0;
                    isMergingTransition = false;
                    onCompleted?.Invoke();
                    return;
                }

                Opacity = Math.Max(0.0, 1.0 - fp);
            };
            walkMergeTimer.Start();
        }
    }
}
