using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace DesktopPet.Wpf
{
    internal enum PetExitStyle
    {
        EnderPearl,   // 默认：丢出原版末影珍珠 -> 飞远消失 -> 稍等 -> 紫粉传送特效+原版音效
        CreeperBoom   // 预留方案A：苦力怕充能闪烁 + 像素烟雾炸屏
    }

    public partial class DesktopPetWindow : Window
    {
        private const int GWL_STYLE = -16;
        private const int GWL_EXSTYLE = -20;
        private const int WS_CAPTION = 0x00C00000;
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_TOOLWINDOW = 0x00000080;

        [DllImport("user32.dll")]
        private static extern bool IsZoomed(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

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

        // 入场/离场 MC 方块裂纹与像素粒子状态
        private sealed class FxParticle
        {
            public UIElement Visual;
            public double X, Y, Vx, Vy, Gravity, Rot, VRot, Life, MaxLife;
        }
        private readonly List<FxParticle> fxParticles = new List<FxParticle>();
        private bool isPlayingExit;
        private static BitmapImage[] cachedDestroyStages;
        private static bool destroyStagesSearched;
        private static BitmapImage cachedEnderPearl;
        private static bool enderPearlSearched;
        private static string cachedEnderSoundPath;
        private static bool enderSoundSearched;
        private static readonly int[] StandardRenderResolutions = { 512, 768, 1024, 1536, 2048 };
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
        private IntPtr cachedHwnd;
        private DpiScale cachedDpiScale = new DpiScale(1.0, 1.0);
        private bool hasCachedDpi;
        private bool isClampingPosition;
        private static uint cachedWpPid;
        private static bool cachedWpResult;
        private static DateTime cachedWpExpiryUtc = DateTime.MinValue;

        public event Action<double, double> PositionCommitted;
        public event Action<double, double> DragFinished;
        public event Action<double> SizeCommitted;
        public event Action OpenSettingsRequested;
        public event Action OpenDebugRequested;
#pragma warning disable 67
        public event Action ToggleClickThroughRequested;
#pragma warning restore 67
        public event Action ToggleSceneRequested;
        public event Action<string> LightingModeChanged;
        public event Action<string> MultiPetSyncModeChanged;
        public event Action<string> VisitPetRequested;
        public event Action<string> SplitGuestRequested;
        public event Action HidePetRequested;
#pragma warning disable 67
        public event Action RemovePetRequested;
#pragma warning restore 67
        public event Action SpawnCompanionRequested;
        public event Action<string> AiChatSubmitted;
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
            SourceInitialized += delegate
            {
                cachedHwnd = new WindowInteropHelper(this).Handle;
                RefreshCachedDpi();
            };
            LocationChanged += delegate
            {
                RefreshCachedDpi();
                ClampToScreenBounds();
            };
            DpiChanged += delegate { RefreshCachedDpi(); };
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        }

        private void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                RefreshCachedDpi();
                ClampToScreenBounds();
            }), DispatcherPriority.Background);
        }

        /// <summary>全链路屏幕边界兜底：将桌宠窗口严格限制在虚拟屏幕可见范围内。</summary>
        private void ClampToScreenBounds()
        {
            if (isClampingPosition) return;

            double pw = Width > 0 ? Width : (ActualWidth > 0 ? ActualWidth : 240.0);
            double ph = Height > 0 ? Height : (ActualHeight > 0 ? ActualHeight : 270.0);

            double vLeft = SystemParameters.VirtualScreenLeft;
            double vTop = SystemParameters.VirtualScreenTop;
            double vWidth = SystemParameters.VirtualScreenWidth;
            double vHeight = SystemParameters.VirtualScreenHeight;
            if (vWidth <= 0 || vHeight <= 0)
            {
                var fallback = SystemParameters.WorkArea;
                vLeft = fallback.Left;
                vTop = fallback.Top;
                vWidth = fallback.Width;
                vHeight = fallback.Height;
            }

            double keepX = Math.Min(pw * 0.40, 72.0);
            double keepY = Math.Min(ph * 0.40, 72.0);
            double minX = vLeft - (pw - keepX);
            double maxX = vLeft + vWidth - keepX;
            double minY = vTop - (ph - keepY);
            double maxY = vTop + vHeight - keepY;

            double curLeft = Left;
            double curTop = Top;
            double targetLeft;
            double targetTop;
            if (double.IsNaN(curLeft) || double.IsInfinity(curLeft) ||
                double.IsNaN(curTop) || double.IsInfinity(curTop))
            {
                var work = SystemParameters.WorkArea;
                targetLeft = Math.Max(minX, Math.Min(maxX, work.Right - pw - 22));
                targetTop = Math.Max(minY, Math.Min(maxY, work.Bottom - ph - 8));
            }
            else
            {
                targetLeft = Math.Max(minX, Math.Min(maxX, curLeft));
                targetTop = Math.Max(minY, Math.Min(maxY, curTop));
            }

            if (Math.Abs(targetLeft - curLeft) > 0.5 || Math.Abs(targetTop - curTop) > 0.5)
            {
                isClampingPosition = true;
                try
                {
                    Left = targetLeft;
                    Top = targetTop;
                }
                finally
                {
                    isClampingPosition = false;
                }
            }
        }

        private void RefreshCachedDpi()
        {
            try
            {
                DpiScale dpi = VisualTreeHelper.GetDpi(this);
                if (dpi.DpiScaleX > 0 && dpi.DpiScaleY > 0)
                {
                    cachedDpiScale = dpi;
                    hasCachedDpi = true;
                }
            }
            catch { }
        }

        private DpiScale GetCachedDpi()
        {
            if (!hasCachedDpi) RefreshCachedDpi();
            return cachedDpiScale;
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
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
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
                RefreshEffectiveResolution();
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
                TrimSharedScratchToVisibleWindows();
            }
        }

        private static void TrimSharedScratchToVisibleWindows()
        {
            int maxDim = 0;
            foreach (var w in VisibleWindows)
            {
                if (w != null && w.mcRenderer != null && w.mcRenderer.RenderResolution > maxDim)
                    maxDim = w.mcRenderer.RenderResolution;
            }
            MinecraftSkinRenderer.TrimScratchBuffers(maxDim);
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
                w.RefreshEffectiveResolution();
            }
            TrimSharedScratchToVisibleWindows();
        }

        /// <summary>按当前窗口物理尺寸与可见桌宠数自动推导渲染分辨率（受限于用户配置上限，消除小窗超采样与多开LOH爆炸）。</summary>
        private int ComputeEffectiveRenderResolution()
        {
            int userMax = config != null ? config.RenderResolution : 768;
            if (userMax != 512 && userMax != 768 && userMax != 1024 && userMax != 1536 && userMax != 2048)
                userMax = 768;

            DpiScale dpi = GetCachedDpi();
            double dpiScale = dpi.DpiScaleX > 0 ? Math.Max(dpi.DpiScaleX, dpi.DpiScaleY) : 1.0;

            double sizePx = config != null ? Math.Max(110.0, config.SizePx) : 190.0;
            double needed = sizePx * dpiScale * 1.5;
            int target = 512;
            for (int i = 0; i < StandardRenderResolutions.Length; i++)
            {
                if (StandardRenderResolutions[i] >= needed)
                {
                    target = StandardRenderResolutions[i];
                    break;
                }
                target = StandardRenderResolutions[i];
            }

            if (target > userMax) target = userMax;

            int visCount = VisibleWindows.Count;
            if (visCount >= 4 && target > 512) target = 512;
            else if (visCount >= 2 && target > 768) target = 768;

            return target;
        }

        private void RefreshEffectiveResolution()
        {
            if (mcRenderer == null) return;
            int eff = ComputeEffectiveRenderResolution();
            if (mcRenderer.SetResolution(eff))
            {
                if (CustomPetImage != null)
                    CustomPetImage.Source = IsVisible ? mcRenderer.Bitmap : null;
            }
            if (!IsVisible)
            {
                if (CustomPetImage != null) CustomPetImage.Source = null;
                mcRenderer.ReleaseBitmap();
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
                if (IsVisible)
                {
                    PlayExitAnimation(() =>
                    {
                        if (hiddenByUser) Hide();
                    }, PetExitStyle.EnderPearl);
                }
                else
                {
                    Hide();
                }
            }
            else if (!hiddenByMerge)
            {
                bool wasHidden = !IsVisible || isPlayingExit;
                CancelTransitionAnimations();
                if (!IsVisible) Show();
                if (wasHidden) PlayEntranceAnimation();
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
                ClampToScreenBounds();
            }

            ApplyWindowStyles();
            RefreshEffectiveResolution();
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
            Color effective = color ?? ThemeEngine.CurrentEffectiveAccent;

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
            ClampToScreenBounds();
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
                    RefreshEffectiveResolution();
                    TrimSharedScratchToVisibleWindows();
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
            if (cachedHwnd == IntPtr.Zero)
                cachedHwnd = new WindowInteropHelper(this).Handle;
            if (cachedHwnd == IntPtr.Zero) return;
            int exStyle = GetWindowLong(cachedHwnd, GWL_EXSTYLE);
            exStyle |= WS_EX_TOOLWINDOW;
            if (config.ClickThrough) exStyle |= WS_EX_TRANSPARENT;
            else exStyle &= ~WS_EX_TRANSPARENT;
            SetWindowLong(cachedHwnd, GWL_EXSTYLE, exStyle);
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

            // 低动态自适应降帧：交互/音乐/入离场动画保持满帧，Idle/Focus/Sleep 平滑降至 15/11fps
            int count = VisibleWindows.Count;
            int baseMs = count <= 1 ? 33 : (count == 2 ? 45 : (count == 3 ? 60 : 75));
            bool activeAnim = isDragging || isOrbiting || musicPlaying || isAiThinking ||
                              animPhase < happyUntil || isPlayingExit ||
                              entranceTimer != null || walkMergeTimer != null;
            int targetMs;
            if (activeAnim)
            {
                targetMs = baseMs;
            }
            else if (mcPose == McPetPose.Sleep)
            {
                targetMs = Math.Min(95, Math.Max(baseMs, 90));
            }
            else if (mcPose == McPetPose.Idle || mcPose == McPetPose.Focus)
            {
                targetMs = Math.Min(95, Math.Max(baseMs, 66));
            }
            else
            {
                targetMs = baseMs;
            }
            var targetInterval = TimeSpan.FromMilliseconds(targetMs);
            if (animTimer.Interval != targetInterval) animTimer.Interval = targetInterval;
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
                if (cachedHwnd == IntPtr.Zero)
                    cachedHwnd = new WindowInteropHelper(this).Handle;
                if (fg == IntPtr.Zero || fg == cachedHwnd) return;

                if (IsShellOrWallpaperWindow(fg))
                {
                    if (hiddenByFullscreen)
                    {
                        hiddenByFullscreen = false;
                        Visibility = Visibility.Visible;
                    }
                    return;
                }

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
                    DpiScale dpi = GetCachedDpi();
                    double sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
                    double sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
                    isFs = w >= SystemParameters.PrimaryScreenWidth * sx - 2 &&
                           h >= SystemParameters.PrimaryScreenHeight * sy - 2 &&
                           rc.Left <= 2 && rc.Top <= 2;
                }

                if (isFs && IsMaximizedWithCaption(fg))
                    isFs = false;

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

        private static bool IsShellOrWallpaperWindow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            try
            {
                var clsBuf = new StringBuilder(128);
                int len = GetClassName(hwnd, clsBuf, clsBuf.Capacity);
                string cls = len > 0 ? clsBuf.ToString() : "";
                if (string.Equals(cls, "Progman", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(cls, "WorkerW", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(cls, "Shell_TrayWnd", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(cls, "Shell_SecondaryTrayWnd", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(cls, "Windows.UI.Core.CoreWindow", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                return IsWallpaperEngineProcess(pid);
            }
            catch
            {
                return false;
            }
        }

        private static bool IsWallpaperEngineProcess(uint pid)
        {
            if (pid == 0) return false;
            DateTime now = DateTime.UtcNow;
            if (pid == cachedWpPid && now < cachedWpExpiryUtc)
                return cachedWpResult;

            bool isWp = false;
            try
            {
                using (Process proc = Process.GetProcessById((int)pid))
                {
                    string name = proc.ProcessName ?? "";
                    isWp = string.Equals(name, "wallpaper32", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(name, "wallpaper64", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(name, "webwallpaper32", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(name, "ui32", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch
            {
                isWp = false;
            }

            cachedWpPid = pid;
            cachedWpResult = isWp;
            cachedWpExpiryUtc = now.AddSeconds(10.0);
            return isWp;
        }

        private static bool IsMaximizedWithCaption(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            try
            {
                return IsZoomed(hwnd) && (GetWindowLong(hwnd, GWL_STYLE) & WS_CAPTION) == WS_CAPTION;
            }
            catch
            {
                return false;
            }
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
            ClampToScreenBounds();
        }

        /// <summary>把当前光标位置换算成窗口所在的 DIP 坐标系，供拖曳使用。</summary>
        private Point GetCursorDipPoint()
        {
            POINT pt;
            if (!GetCursorPos(out pt)) return isOrbiting ? orbitLastScreen : dragLastScreen;
            DpiScale dpi = GetCachedDpi();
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
            pomodoro?.TogglePause();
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
                BuildMoreQuickOptions,
                currentPomodoroPhase != PomodoroPhase.Idle,
                config != null ? config.CloseActionMode : "ask");

            quick.ChatRequested += OpenChatInputBar;
            quick.ToggleSceneRequested += () => ToggleSceneRequested?.Invoke();
            quick.PomodoroToggleRequested += () =>
            {
                if (currentPomodoroPhase == PomodoroPhase.Idle) pomodoro?.StartFocus();
                else pomodoro?.TogglePause();
            };
            quick.PomodoroExtendRequested += () => pomodoro?.ExtendFocus(5);
            quick.PomodoroResetRequested += () => pomodoro?.Reset();
            quick.SettingsRequested += () => OpenSettingsRequested?.Invoke();
            quick.SpawnPetRequested += () => SpawnCompanionRequested?.Invoke();
            quick.HidePetRequested += () => (Application.Current as App)?.HandleClosePetAction(() => HidePetRequested?.Invoke());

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
                        mcRenderer.ClearBedrockOneShot();
                    }
                });

                var oneShots = new List<string>();
                var persistents = new List<string>();
                foreach (string animName in mcRenderer.BedrockPlayableAnimations)
                {
                    if (mcRenderer.GetBedrockActionKind(animName) == BedrockActionKind.OneShot)
                        oneShots.Add(animName);
                    else
                        persistents.Add(animName);
                }

                if (oneShots.Count > 0)
                {
                    list.Add(new PetQuickMenuWindow.QuickActionOption
                    {
                        Label = "一次性动作（播完自动恢复）",
                        IsHeader = true
                    });
                    foreach (string animName in oneShots)
                    {
                        string captured = animName;
                        list.Add(new PetQuickMenuWindow.QuickActionOption
                        {
                            Label = FormatBedrockAnimLabel(animName),
                            IsSelected = false,
                            OnClick = () =>
                            {
                                mcRenderer.PlayBedrockOneShot(captured);
                            }
                        });
                    }
                }

                if (persistents.Count > 0)
                {
                    list.Add(new PetQuickMenuWindow.QuickActionOption
                    {
                        Label = "持续姿态（保持当前状态）",
                        IsHeader = true
                    });
                    foreach (string animName in persistents)
                    {
                        string captured = animName;
                        list.Add(new PetQuickMenuWindow.QuickActionOption
                        {
                            Label = FormatBedrockAnimLabel(animName),
                            IsSelected = string.Equals(lockedBedrockAnim, animName, StringComparison.OrdinalIgnoreCase),
                            OnClick = () =>
                            {
                                mcRenderer.ClearBedrockOneShot();
                                lockedBedrockAnim = captured;
                                mcRenderer.BedrockAnimationOverride = captured;
                            }
                        });
                    }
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
                    poses.Add(Tuple.Create("多人：击掌互动", (McPetPose?)McPetPose.HighFive));
                    poses.Add(Tuple.Create("多人：面对面聊天", (McPetPose?)McPetPose.Chatting));
                    poses.Add(Tuple.Create("多人：C 位主唱与伴舞", (McPetPose?)McPetPose.StageSolo));
                    poses.Add(Tuple.Create("多人：围坐聊天", (McPetPose?)McPetPose.CircleSit));
                    poses.Add(Tuple.Create("多人：围圈牵手", (McPetPose?)McPetPose.CircleHold));
                    poses.Add(Tuple.Create("多人：一起打盹", (McPetPose?)McPetPose.CircleNap));
                }
                poses.AddRange(new[]
                {
                    Tuple.Create("坐下晃腿", (McPetPose?)McPetPose.SitSwing),
                    Tuple.Create("欢呼跳跃", (McPetPose?)McPetPose.JumpCheer),
                    Tuple.Create("原地转圈舞", (McPetPose?)McPetPose.SpinDance),
                    Tuple.Create("伸懒腰", (McPetPose?)McPetPose.Stretch),
                    Tuple.Create("踏步走", (McPetPose?)McPetPose.Walk),
                    Tuple.Create("歪头好奇", (McPetPose?)McPetPose.Curious),
                    Tuple.Create("节奏打碟摇摆", (McPetPose?)McPetPose.DjBeat),
                    Tuple.Create("敬礼", (McPetPose?)McPetPose.Salute),
                    Tuple.Create("鼓掌", (McPetPose?)McPetPose.Clap),
                    Tuple.Create("鞠躬致意", (McPetPose?)McPetPose.Bow),
                    Tuple.Create("挥手打招呼", (McPetPose?)McPetPose.Wave),
                    Tuple.Create("托腮思考", (McPetPose?)McPetPose.Think),
                    Tuple.Create("贴地打瞌睡", (McPetPose?)McPetPose.Sleep)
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
            if (Program.DebugMode)
            {
                list.Add(new PetQuickMenuWindow.QuickActionOption
                {
                    Label = "[DEBUG] 开发者调试面板",
                    OnClick = () => OpenDebugRequested?.Invoke()
                });
            }
            if (currentPomodoroPhase != PomodoroPhase.Idle)
            {
                list.Add(new PetQuickMenuWindow.QuickActionOption
                {
                    Label = "停止 / 重置番茄钟",
                    OnClick = () => pomodoro?.Reset()
                });
                if (currentPomodoroPhase == PomodoroPhase.Focus || currentPomodoroPhase == PomodoroPhase.ShortBreak || currentPomodoroPhase == PomodoroPhase.LongBreak)
                {
                    list.Add(new PetQuickMenuWindow.QuickActionOption
                    {
                        Label = "心流顺延 +5 分钟",
                        OnClick = () => pomodoro?.ExtendFocus(5)
                    });
                }
            }

            string curLight = string.IsNullOrWhiteSpace(config.McLightingMode) ? "auto" : config.McLightingMode.Trim().ToLowerInvariant();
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
                list.Add(new PetQuickMenuWindow.QuickActionOption
                {
                    Group = "lighting",
                    TagKey = modeKey,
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
                        Label = "去找 " + target.Item2 + " 玩",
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
                        Label = "放回伙伴：" + guest.Item2,
                        OnClick = () => SplitGuestRequested?.Invoke(guestId)
                    });
                }
            }

            list.Add(new PetQuickMenuWindow.QuickActionOption
            {
                Label = "重置 3D 视角与缩放",
                OnClick = () => mcRenderer.ResetCameraOrbit()
            });
            return list;
        }


        private static string FormatBedrockAnimLabel(string animName)
        {
            return PetQuickMenuWindow.StripEmoji(BedrockAnimationPlayer.GetDisplayLabel(animName));
        }

        private void CancelTransitionAnimations()
        {
            if (entranceTimer != null)
            {
                entranceTimer.Stop();
                entranceTimer = null;
            }
            isPlayingExit = false;
            fxParticles.Clear();
            if (FxCanvas != null)
            {
                FxCanvas.Children.Clear();
                FxCanvas.Visibility = Visibility.Collapsed;
            }
            if (PetStage != null) PetStage.Opacity = 1.0;
            if (PetScaleTransform != null)
            {
                PetScaleTransform.ScaleX = 1.0;
                PetScaleTransform.ScaleY = 1.0;
            }
            if (PetTranslateTransform != null)
            {
                PetTranslateTransform.X = 0.0;
                PetTranslateTransform.Y = 0.0;
            }
        }

        private void GetFxCenter(out double cx, out double cy, out double crackSize)
        {
            double w = FxCanvas != null && FxCanvas.ActualWidth > 10 ? FxCanvas.ActualWidth : Math.Max(180, Width);
            double h = FxCanvas != null && FxCanvas.ActualHeight > 10 ? FxCanvas.ActualHeight : Math.Max(160, Height - 40);
            cx = w * 0.5;
            cy = h * 0.56;
            double petW = CustomPetImage != null && CustomPetImage.Width > 40 ? CustomPetImage.Width : 200;
            crackSize = Math.Max(110, Math.Min(190, petW * 0.62));
        }

        private BitmapImage[] EnsureDestroyStagesLoaded()
        {
            if (destroyStagesSearched && cachedDestroyStages != null) return cachedDestroyStages;
            destroyStagesSearched = true;

            string configuredDir = config != null ? config.McBlockTextureDir : "";
            try
            {
                if (BlockTextureAssetStore.Exists(configuredDir, "destroy_stage_0"))
                {
                    var frames = new BitmapImage[10];
                    int ok = 0;
                    for (int i = 0; i < 10; i++)
                    {
                        byte[] bytes;
                        if (!BlockTextureAssetStore.TryReadBlockPng(configuredDir, "destroy_stage_" + i, out bytes))
                            continue;
                        using (var ms = new MemoryStream(bytes))
                        {
                            var bi = new BitmapImage();
                            bi.BeginInit();
                            bi.StreamSource = ms;
                            bi.CacheOption = BitmapCacheOption.OnLoad;
                            bi.EndInit();
                            bi.Freeze();
                            frames[i] = bi;
                            ok++;
                        }
                    }
                    if (ok >= 6)
                    {
                        cachedDestroyStages = frames;
                        return cachedDestroyStages;
                    }
                }
            }
            catch { }
            finally
            {
                BlockTextureAssetStore.ReleaseArchive();
            }

            return null;
        }

        private UIElement BuildDestroyOverlayVisual(double size, int stage)
        {
            int s = Math.Max(0, Math.Min(9, stage));
            var stages = EnsureDestroyStagesLoaded();
            if (stages != null && stages[s] != null)
            {
                var img = new Image
                {
                    Source = stages[s],
                    Width = size,
                    Height = size,
                    Stretch = Stretch.Uniform,
                    Opacity = 0.88 + s * 0.012
                };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.NearestNeighbor);
                return img;
            }

            // 极端兜底：纯透明底黑色像素折线裂纹（不画任何实心方块底面）
            var canvas = new Canvas { Width = size, Height = size };
            var crackBrush = new SolidColorBrush(Color.FromArgb((byte)Math.Min(230, 120 + s * 12), 20, 20, 20));
            double stroke = 2.0 + s * 0.25;
            Point c = new Point(size * 0.5, size * 0.5);
            Point[] rays =
            {
                new Point(size * 0.14, size * 0.12),
                new Point(size * 0.86, size * 0.18),
                new Point(size * 0.10, size * 0.82),
                new Point(size * 0.84, size * 0.84),
                new Point(size * 0.48, size * 0.06),
                new Point(size * 0.56, size * 0.94),
                new Point(size * 0.06, size * 0.48),
                new Point(size * 0.92, size * 0.52)
            };
            int rayCount = Math.Min(rays.Length, s + 1);
            double reach = Math.Min(1.0, 0.30 + s * 0.08);
            for (int i = 0; i < rayCount; i++)
            {
                var pl = new Polyline { Stroke = crackBrush, StrokeThickness = stroke, StrokeLineJoin = PenLineJoin.Miter };
                Point target = rays[i];
                Point mid = new Point(
                    c.X + (target.X - c.X) * reach * 0.5 + (i % 2 == 0 ? 5 : -5),
                    c.Y + (target.Y - c.Y) * reach * 0.5 + (i % 2 == 0 ? -4 : 5));
                Point end = new Point(c.X + (target.X - c.X) * reach, c.Y + (target.Y - c.Y) * reach);
                pl.Points.Add(c);
                pl.Points.Add(mid);
                pl.Points.Add(end);
                canvas.Children.Add(pl);
            }
            return canvas;
        }

        private static UIElement BuildMiniCreeperVisual(double size, bool flashWhite)
        {
            var grid = new Canvas { Width = size, Height = size };
            Color bodyColor = flashWhite ? Color.FromRgb(255, 255, 255) : Color.FromRgb(76, 175, 80);
            Color darkColor = flashWhite ? Color.FromRgb(230, 245, 230) : Color.FromRgb(30, 42, 30);

            grid.Children.Add(new Rectangle
            {
                Width = size,
                Height = size,
                Fill = new SolidColorBrush(bodyColor),
                Stroke = new SolidColorBrush(Color.FromArgb(180, 20, 40, 20)),
                StrokeThickness = 1.5
            });

            // 8x8 经典苦力怕脸像素
            double px = size / 8.0;
            int[,] face =
            {
                { 1, 2 }, { 2, 2 }, { 1, 3 }, { 2, 3 },
                { 5, 2 }, { 6, 2 }, { 5, 3 }, { 6, 3 },
                { 3, 4 }, { 4, 4 },
                { 2, 5 }, { 3, 5 }, { 4, 5 }, { 5, 5 },
                { 2, 6 }, { 3, 6 }, { 4, 6 }, { 5, 6 },
                { 2, 7 }, { 5, 7 }
            };
            var faceBrush = new SolidColorBrush(darkColor);
            for (int i = 0; i < face.GetLength(0); i++)
            {
                var r = new Rectangle { Width = px + 0.4, Height = px + 0.4, Fill = faceBrush };
                Canvas.SetLeft(r, face[i, 0] * px);
                Canvas.SetTop(r, face[i, 1] * px);
                grid.Children.Add(r);
            }
            return grid;
        }

        private void SpawnPixelBurst(double cx, double cy, int count, Color[] palette,
            double minSpeed, double maxSpeed, double gravity, double lifeSec)
        {
            if (FxCanvas == null || palette == null || palette.Length == 0) return;
            for (int i = 0; i < count; i++)
            {
                double sz = 4.5 + rng.NextDouble() * 5.5;
                double ang = rng.NextDouble() * Math.PI * 2.0;
                double spd = minSpeed + rng.NextDouble() * (maxSpeed - minSpeed);
                double vx = Math.Cos(ang) * spd;
                double vy = Math.Sin(ang) * spd - gravity * 0.22;
                var rect = new Rectangle
                {
                    Width = sz,
                    Height = sz,
                    Fill = new SolidColorBrush(palette[rng.Next(palette.Length)]),
                    RenderTransformOrigin = new Point(0.5, 0.5)
                };
                var rot = new RotateTransform(rng.NextDouble() * 90.0);
                rect.RenderTransform = rot;
                Canvas.SetLeft(rect, cx - sz * 0.5);
                Canvas.SetTop(rect, cy - sz * 0.5);
                FxCanvas.Children.Add(rect);

                fxParticles.Add(new FxParticle
                {
                    Visual = rect,
                    X = cx - sz * 0.5,
                    Y = cy - sz * 0.5,
                    Vx = vx,
                    Vy = vy,
                    Gravity = gravity,
                    Rot = rot.Angle,
                    VRot = (rng.NextDouble() - 0.5) * 420.0,
                    Life = 0.0,
                    MaxLife = lifeSec * (0.75 + rng.NextDouble() * 0.45)
                });
            }
        }

        private void StepFxParticles(double dt)
        {
            for (int i = fxParticles.Count - 1; i >= 0; i--)
            {
                var p = fxParticles[i];
                p.Life += dt;
                if (p.Life >= p.MaxLife)
                {
                    FxCanvas.Children.Remove(p.Visual);
                    fxParticles.RemoveAt(i);
                    continue;
                }
                p.Vy += p.Gravity * dt;
                p.X += p.Vx * dt;
                p.Y += p.Vy * dt;
                p.Rot += p.VRot * dt;
                Canvas.SetLeft(p.Visual, p.X);
                Canvas.SetTop(p.Visual, p.Y);
                if (p.Visual.RenderTransform is RotateTransform rt)
                    rt.Angle = p.Rot;
                double alpha = 1.0 - Math.Pow(p.Life / p.MaxLife, 1.8);
                p.Visual.Opacity = Math.Max(0.0, Math.Min(1.0, alpha));
            }
        }

        /// <summary>
        /// 入场动画（纯粹原屏幕 MC 裂纹破屏）：destroy_stage_0→9 4下敲裂桌面 -> 碎屑爆开 -> 酒狐弹性跃出 + 得意摇大尾。
        /// </summary>
        internal void PlayEntranceAnimation(string bubbleText = null)
        {
            CancelTransitionAnimations();

            double targetOpacity = config != null ? config.Opacity : 1.0;
            Opacity = targetOpacity;
            PetStage.Opacity = 0.0;
            FxCanvas.Visibility = Visibility.Visible;

            double cx, cy, crackSize;
            GetFxCenter(out cx, out cy, out crackSize);

            Color[] shardPalette =
            {
                Color.FromArgb(220, 245, 248, 255),
                Color.FromArgb(210, 200, 208, 220),
                Color.FromArgb(200, 130, 138, 150),
                Color.FromArgb(200, 75, 82, 92),
                Color.FromArgb(220, 255, 198, 218)
            };

            UIElement crackVisual = null;
            int lastStage = -1;
            int hitCount = 0;
            bool shattered = false;
            const double crackDuration = 1.05;
            const double totalDuration = 1.50;
            DateTime startUtc = DateTime.UtcNow;
            DateTime prevUtc = startUtc;

            entranceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            entranceTimer.Tick += delegate
            {
                DateTime now = DateTime.UtcNow;
                double elapsed = (now - startUtc).TotalSeconds;
                double dt = Math.Max(0.008, Math.Min(0.05, (now - prevUtc).TotalSeconds));
                prevUtc = now;

                if (elapsed < crackDuration)
                {
                    int stage;
                    if (elapsed < 0.24) stage = elapsed < 0.12 ? 0 : 1;
                    else if (elapsed < 0.52) stage = elapsed < 0.38 ? 2 : 4;
                    else if (elapsed < 0.80) stage = elapsed < 0.66 ? 5 : 7;
                    else stage = elapsed < 0.92 ? 8 : 9;

                    if (stage != lastStage)
                    {
                        lastStage = stage;
                        if (crackVisual != null) FxCanvas.Children.Remove(crackVisual);
                        crackVisual = BuildDestroyOverlayVisual(crackSize, stage);
                        FxCanvas.Children.Add(crackVisual);
                    }

                    double shakeAmp = 0.0;
                    if (elapsed >= 0.02 && hitCount == 0) { hitCount = 1; SpawnPixelBurst(cx, cy, 6, shardPalette, 55, 120, 240, 0.36); }
                    if (elapsed >= 0.24 && hitCount == 1) { hitCount = 2; SpawnPixelBurst(cx, cy, 7, shardPalette, 65, 140, 260, 0.38); }
                    if (elapsed >= 0.52 && hitCount == 2) { hitCount = 3; SpawnPixelBurst(cx, cy, 7, shardPalette, 75, 155, 280, 0.40); }
                    if (elapsed >= 0.80 && hitCount == 3) { hitCount = 4; SpawnPixelBurst(cx, cy, 8, shardPalette, 85, 170, 300, 0.42); }

                    double[] hits = { 0.02, 0.24, 0.52, 0.80 };
                    foreach (double ht in hits)
                    {
                        double since = elapsed - ht;
                        if (since >= 0.0 && since < 0.12)
                            shakeAmp = Math.Max(shakeAmp, (1.0 - since / 0.12) * 5.0);
                    }
                    double shakeX = shakeAmp > 0.01 ? Math.Sin(elapsed * 120.0) * shakeAmp : 0.0;
                    double shakeY = shakeAmp > 0.01 ? Math.Cos(elapsed * 98.0) * shakeAmp * 0.65 : 0.0;

                    if (crackVisual != null)
                    {
                        Canvas.SetLeft(crackVisual, cx - crackSize * 0.5 + shakeX);
                        Canvas.SetTop(crackVisual, cy - crackSize * 0.5 + shakeY);
                    }
                    StepFxParticles(dt);
                    return;
                }

                if (!shattered)
                {
                    shattered = true;
                    if (crackVisual != null)
                    {
                        FxCanvas.Children.Remove(crackVisual);
                        crackVisual = null;
                    }
                    SpawnPixelBurst(cx, cy, 26, shardPalette, 105, 240, 340, 0.46);
                }

                StepFxParticles(dt);

                double q = Math.Max(0.0, Math.Min(1.0, (elapsed - crackDuration) / (totalDuration - crackDuration)));
                double easeOut = 1.0 - Math.Pow(1.0 - q, 3.0);
                // 弹性跃出：0.50 -> 1.08 -> 1.0
                double scale = q < 0.72
                    ? (0.50 + (1.08 - 0.50) * (1.0 - Math.Pow(1.0 - q / 0.72, 2.5)))
                    : (1.08 - 0.08 * ((q - 0.72) / 0.28));
                double ty = q < 0.72
                    ? (20.0 - 25.0 * easeOut)
                    : (-5.0 * (1.0 - (q - 0.72) / 0.28));

                PetStage.Opacity = Math.Min(1.0, q * 2.5);
                PetScaleTransform.ScaleX = scale;
                PetScaleTransform.ScaleY = scale;
                PetTranslateTransform.Y = ty;

                if (elapsed >= totalDuration)
                {
                    CancelTransitionAnimations();
                    springVelY -= 1.2;

                    bool quiet = (lifeBlock != null && lifeBlock.Quiet) || currentPomodoroPhase == PomodoroPhase.Focus;
                    if (!quiet)
                    {
                        // 方案3 · 调皮得意：破屏落地直接得意微笑 + 摇大尾
                        if (mcRenderer.IsBedrockModel)
                        {
                            mcRenderer.PlayBedrockOneShot("custom_breakthrough");
                        }
                        else
                        {
                            PlayLifePose(McPetPose.JumpCheer, 1.8);
                        }
                        ShowLifeBubble(string.IsNullOrEmpty(bubbleText) ? "嘿嘿，把屏幕挖穿啦~" : bubbleText, 2.4);
                    }
                }
            };
            entranceTimer.Start();
        }

        private BitmapImage EnsureEnderPearlLoaded()
        {
            if (enderPearlSearched && cachedEnderPearl != null) return cachedEnderPearl;
            enderPearlSearched = true;

            var candidatePaths = new List<string>();
            if (config != null && !string.IsNullOrWhiteSpace(config.McBlockTextureDir))
            {
                var parent = Directory.GetParent(config.McBlockTextureDir);
                if (parent != null)
                    candidatePaths.Add(System.IO.Path.Combine(parent.FullName, "item", "ender_pearl.png"));
            }

            string dir = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 5 && !string.IsNullOrEmpty(dir); i++)
            {
                candidatePaths.Add(System.IO.Path.Combine(dir, "assets", "item", "ender_pearl.png"));
                var parent = Directory.GetParent(dir);
                dir = parent != null ? parent.FullName : null;
            }

            foreach (string fp in candidatePaths)
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(fp) || !File.Exists(fp)) continue;
                    var bi = new BitmapImage();
                    bi.BeginInit();
                    bi.UriSource = new Uri(fp, UriKind.Absolute);
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.EndInit();
                    bi.Freeze();
                    cachedEnderPearl = bi;
                    return cachedEnderPearl;
                }
                catch { }
            }
            return null;
        }

        private void PlayEnderTeleportSound()
        {
            try
            {
                if (!enderSoundSearched || string.IsNullOrEmpty(cachedEnderSoundPath))
                {
                    enderSoundSearched = true;
                    string dir = AppDomain.CurrentDomain.BaseDirectory;
                    for (int i = 0; i < 5 && !string.IsNullOrEmpty(dir); i++)
                    {
                        string cand = System.IO.Path.Combine(dir, "assets", "sound", "ender_teleport.wav");
                        if (File.Exists(cand))
                        {
                            cachedEnderSoundPath = cand;
                            break;
                        }
                        var parent = Directory.GetParent(dir);
                        dir = parent != null ? parent.FullName : null;
                    }
                }
                if (!string.IsNullOrEmpty(cachedEnderSoundPath) && File.Exists(cachedEnderSoundPath))
                {
                    using (var sp = new System.Media.SoundPlayer(cachedEnderSoundPath))
                    {
                        sp.Play();
                    }
                }
            }
            catch { }
        }

        /// <summary>
        /// 离场动画：默认 EnderPearl（丢出原版末影珍珠飞远 -> 稍等 -> 紫粉传送特效 + 原版音效），预留 CreeperBoom。
        /// </summary>
        internal void PlayExitAnimation(Action onCompleted, PetExitStyle style = PetExitStyle.EnderPearl)
        {
            if (!IsVisible)
            {
                onCompleted?.Invoke();
                return;
            }

            CancelTransitionAnimations();
            isPlayingExit = true;
            FxCanvas.Visibility = Visibility.Visible;

            double cx, cy, crackSize;
            GetFxCenter(out cx, out cy, out crackSize);

            Color[] portalPalette =
            {
                Color.FromRgb(217, 70, 239),
                Color.FromRgb(168, 85, 247),
                Color.FromRgb(240, 171, 252),
                Color.FromRgb(126, 34, 206),
                Color.FromRgb(233, 213, 255)
            };
            Color[] creeperPalette =
            {
                Color.FromRgb(245, 245, 245),
                Color.FromRgb(210, 210, 210),
                Color.FromRgb(165, 165, 165),
                Color.FromRgb(92, 184, 92)
            };

            bool burstDone = false;
            UIElement pearlOrCreeper = null;
            RotateTransform pearlRot = null;
            double nextTrailAt = 0.04;
            bool lastFlash = false;
            double splitTime = style == PetExitStyle.CreeperBoom ? 0.36 : 0.78;
            double totalDuration = style == PetExitStyle.CreeperBoom ? 0.72 : 1.18;
            DateTime startUtc = DateTime.UtcNow;
            DateTime prevUtc = startUtc;

            entranceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            entranceTimer.Tick += delegate
            {
                DateTime now = DateTime.UtcNow;
                double elapsed = (now - startUtc).TotalSeconds;
                double dt = Math.Max(0.008, Math.Min(0.05, (now - prevUtc).TotalSeconds));
                prevUtc = now;

                if (style == PetExitStyle.EnderPearl)
                {
                    const double flyEnd = 0.58;
                    double canvasW = FxCanvas.ActualWidth > 0 ? FxCanvas.ActualWidth : Width;
                    double canvasH = FxCanvas.ActualHeight > 0 ? FxCanvas.ActualHeight : Height;
                    double pearlSize = Math.Max(30, Math.Min(40, crackSize * 0.26));
                    double sx = cx + 8;
                    double sy = cy - 6;
                    double ex = Math.Min(canvasW - pearlSize * 0.65, cx + Math.Min(86, crackSize * 0.55));
                    double ey = Math.Max(pearlSize * 0.65 + 16.0, cy - Math.Min(72, crackSize * 0.45));
                    double arcPeak = Math.Max(10.0, Math.Min(32.0, Math.Min(sy, ey) - pearlSize * 0.65));

                    if (elapsed < flyEnd)
                    {
                        if (pearlOrCreeper == null)
                        {
                            var bmp = EnsureEnderPearlLoaded();
                            if (bmp != null)
                            {
                                var img = new Image
                                {
                                    Source = bmp,
                                    Width = pearlSize,
                                    Height = pearlSize,
                                    Stretch = Stretch.Uniform,
                                    RenderTransformOrigin = new Point(0.5, 0.5)
                                };
                                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.NearestNeighbor);
                                pearlRot = new RotateTransform(0);
                                img.RenderTransform = pearlRot;
                                pearlOrCreeper = img;
                            }
                            else
                            {
                                // 贴图缺失时兜底绘制发光末影珍珠圆球，保证不会丢珠
                                var orb = new System.Windows.Shapes.Ellipse
                                {
                                    Width = pearlSize * 0.85,
                                    Height = pearlSize * 0.85,
                                    Fill = new RadialGradientBrush(
                                        Color.FromRgb(124, 242, 224),
                                        Color.FromRgb(16, 84, 78)),
                                    Stroke = new SolidColorBrush(Color.FromRgb(6, 40, 38)),
                                    StrokeThickness = 1.5,
                                    RenderTransformOrigin = new Point(0.5, 0.5)
                                };
                                pearlRot = new RotateTransform(0);
                                orb.RenderTransform = pearlRot;
                                pearlOrCreeper = orb;
                            }
                            FxCanvas.Children.Add(pearlOrCreeper);
                        }

                        double p = elapsed / flyEnd;
                        double px = sx + (ex - sx) * p;
                        double py = sy + (ey - sy) * p - Math.Sin(p * Math.PI) * arcPeak;
                        if (pearlOrCreeper != null)
                        {
                            double drawSize = pearlOrCreeper is FrameworkElement fe && fe.Width > 0 ? fe.Width : pearlSize;
                            Canvas.SetLeft(pearlOrCreeper, px - drawSize * 0.5);
                            Canvas.SetTop(pearlOrCreeper, py - drawSize * 0.5);
                            if (pearlRot != null) pearlRot.Angle = p * 320.0;
                            if (elapsed >= 0.44)
                            {
                                double fade = 1.0 - (elapsed - 0.44) / (flyEnd - 0.44);
                                pearlOrCreeper.Opacity = Math.Max(0.0, Math.Min(1.0, fade));
                            }
                        }
                        if (elapsed >= nextTrailAt)
                        {
                            nextTrailAt += 0.05;
                            SpawnPixelBurst(px, py, 3, portalPalette, 18, 48, -25, 0.34);
                        }
                        StepFxParticles(dt);
                        return;
                    }

                    // 珍珠飞远消失
                    if (pearlOrCreeper != null)
                    {
                        FxCanvas.Children.Remove(pearlOrCreeper);
                        pearlOrCreeper = null;
                    }

                    // 阶段2（0.36 ~ 0.56s）：原地等一小会
                    if (elapsed < splitTime)
                    {
                        StepFxParticles(dt);
                        return;
                    }

                    // 阶段3（0.56 ~ 0.95s）：原版传送音效 + 紫粉传送粒子瞬移消失
                    if (!burstDone)
                    {
                        burstDone = true;
                        PlayEnderTeleportSound();
                        SpawnPixelBurst(cx, cy, 26, portalPalette, 65, 195, -55, 0.42);
                    }

                    double tHide = Math.Max(0.0, Math.Min(1.0, (elapsed - splitTime) / 0.16));
                    PetScaleTransform.ScaleX = 1.0 - 0.45 * tHide;
                    PetScaleTransform.ScaleY = tHide < 0.45
                        ? (1.0 + 0.18 * (tHide / 0.45))
                        : (1.18 - 0.43 * ((tHide - 0.45) / 0.55));
                    PetStage.Opacity = Math.Max(0.0, 1.0 - tHide * 1.15);
                    StepFxParticles(dt);
                }
                else
                {
                    // 预留方案A：苦力怕充能闪烁 + 像素烟雾炸屏
                    double cSize = Math.Max(52, crackSize * 0.46);
                    if (elapsed < splitTime)
                    {
                        double p = elapsed / splitTime;
                        bool flash = ((int)(elapsed * 18.0) % 2) == 1;
                        if (pearlOrCreeper == null || flash != lastFlash)
                        {
                            lastFlash = flash;
                            if (pearlOrCreeper != null) FxCanvas.Children.Remove(pearlOrCreeper);
                            pearlOrCreeper = BuildMiniCreeperVisual(cSize, flash);
                            pearlOrCreeper.RenderTransformOrigin = new Point(0.5, 0.5);
                            FxCanvas.Children.Add(pearlOrCreeper);
                        }
                        double cScale = 0.85 + 0.47 * p;
                        pearlOrCreeper.RenderTransform = new ScaleTransform(cScale, cScale);
                        Canvas.SetLeft(pearlOrCreeper, cx - cSize * 0.5 + Math.Sin(elapsed * 90.0) * 2.5);
                        Canvas.SetTop(pearlOrCreeper, cy + cSize * 0.1 - cSize * 0.5);
                        return;
                    }

                    if (!burstDone)
                    {
                        burstDone = true;
                        if (pearlOrCreeper != null)
                        {
                            FxCanvas.Children.Remove(pearlOrCreeper);
                            pearlOrCreeper = null;
                        }
                        SpawnPixelBurst(cx, cy, 26, creeperPalette, 120, 260, 120, 0.42);
                    }

                    double q = Math.Max(0.0, Math.Min(1.0, (elapsed - splitTime) / (totalDuration - splitTime)));
                    double scale = 1.0 - 0.75 * q;
                    PetScaleTransform.ScaleX = scale;
                    PetScaleTransform.ScaleY = scale;
                    PetStage.Opacity = Math.Max(0.0, 1.0 - q * 1.45);
                    StepFxParticles(dt);
                }

                if (elapsed >= totalDuration)
                {
                    CancelTransitionAnimations();
                    onCompleted?.Invoke();
                }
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
