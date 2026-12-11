using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Media;
using System.Windows.Threading;
using ModernWpf;
using Application = System.Windows.Application;
using Color = System.Windows.Media.Color;

namespace DesktopPet.Wpf
{
    internal static class Program
    {
        /// <summary>以 --logs 启动时只打开日志窗口，不加载桌宠与托盘（应急排查用）。</summary>
        internal static bool LogOnlyMode;

        /// <summary>以 --autostart 启动（由 Run 键拉起）：延迟显形、不抢焦点。</summary>
        internal static bool AutoStartMode;

        [STAThread]
        internal static void Main(string[] args)
        {
            if (args != null)
            {
                foreach (string arg in args)
                {
                    if (string.Equals(arg, "--logs", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(arg, "-logs", StringComparison.OrdinalIgnoreCase))
                    {
                        LogOnlyMode = true;
                    }
                    else if (string.Equals(arg, "--autostart", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(arg, "-autostart", StringComparison.OrdinalIgnoreCase))
                    {
                        AutoStartMode = true;
                    }
                }
            }

            bool createdNew = true;
            Mutex mutex = null;
            if (!LogOnlyMode)
            {
                mutex = new Mutex(true, @"Local\DesktopPetStandaloneMutex", out createdNew);
                if (!createdNew)
                {
                    System.Windows.MessageBox.Show(
                        "DeskCraft 已在后台运行，可在系统托盘图标中打开设置或锐评当前歌曲。",
                        "DeskCraft",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    mutex.Dispose();
                    return;
                }
            }

            try
            {
                var app = new App();
                app.InitializeComponent();
                app.Run();
            }
            finally
            {
                if (mutex != null)
                {
                    if (createdNew) mutex.ReleaseMutex();
                    mutex.Dispose();
                }
            }
        }
    }

    public partial class App : Application
    {
        private DesktopPetController controller;
        private SettingsWindow settingsWindow;
        private NotifyIcon trayIcon;
        private ToolStripMenuItem togglePetMenuItem;
        private ToolStripMenuItem petsListMenuItem;
        private bool crashDialogShown;
        private Color? currentUiAccent;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            InstallCrashHandlers();
            if (Program.LogOnlyMode)
            {
                ShutdownMode = ShutdownMode.OnLastWindowClose;
                DesktopPetLogger.Info("启动", "以 --logs 应急模式启动，仅显示运行日志窗口。");
                LogWindow.ShowWindow(null);
                return;
            }

            if (Program.AutoStartMode)
            {
                // 开机瞬间磁盘与 CPU 都在争抢，立刻创建窗口既卡又抢焦点；
                // 延迟 10 秒后显形，观感上更像「开机一会儿它才醒」。
                DesktopPetLogger.Info("启动", "以 --autostart 模式启动，延迟 10 秒后创建桌宠。");
                var delay = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(10) };
                delay.Tick += delegate
                {
                    delay.Stop();
                    StartDesktopPet();
                };
                delay.Start();
                return;
            }

            StartDesktopPet();
        }

        /// <summary>创建桌宠运行环境（主题、控制器、托盘与窗口）。正常启动与 --autostart 延迟后共用。</summary>
        private void StartDesktopPet()
        {
            DesktopPetLogger.Info("启动", "DeskCraft 开始启动 " + DesktopPetLogger.EnvironmentSummary);
            DesktopPetLogger.Info("启动", "程序目录=" + AppDomain.CurrentDomain.BaseDirectory);
            DesktopPetLogger.Info("启动", "配置目录=" + DesktopPetStore.ConfigFolder);

            ThemeManager.Current.ApplicationTheme = null;
            ThemeManager.Current.ActualApplicationThemeChanged += (s, args) => ApplyCardBrushes();
            ApplyCardBrushes();

            controller = new DesktopPetController();
            controller.OpenPageRequested += () => Dispatcher.BeginInvoke(new Action(ShowSettingsWindow));
            controller.ConfigChanged += cfg => Dispatcher.BeginInvoke(new Action(() => UpdateTrayMenu(cfg)));
            controller.UiAccentChanged += color => Dispatcher.BeginInvoke(new Action(() =>
            {
                currentUiAccent = color;
                ThemeManager.Current.AccentColor = color;
                ApplyCardBrushes();
            }));
            controller.ReportTask += (task, status, detail) =>
            {
                bool failed = string.Equals(status, "失败", StringComparison.Ordinal) ||
                              string.Equals(status, "部分失败", StringComparison.Ordinal);
                string logText = "[" + status + "] " + task + "：" + (detail ?? "");
                if (failed) DesktopPetLogger.Warn("任务", logText);
                else DesktopPetLogger.Info("任务", logText);

                if (failed)
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (trayIcon != null && !string.IsNullOrWhiteSpace(detail))
                        {
                            trayIcon.ShowBalloonTip(3500, task, detail, ToolTipIcon.Warning);
                        }
                    }));
                }
            };

            InitTrayIcon();
            controller.InitializeOnStartup();
            UpdateTrayMenu(controller.Config);

            // 每次启动校正一次注册表路径：用户搬动安装目录后，Run 项会跟着修好
            if (controller.Config.AutoStart)
            {
                AutoStartService.Enable();
            }

            // 开机自启时不弹设置窗，避免开机就被一个窗口糊在脸上
            if (!controller.Config.Enabled && !Program.AutoStartMode)
            {
                ShowSettingsWindow();
            }
        }

        private void InstallCrashHandlers()
        {
            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += (s, args) =>
            {
                DesktopPetLogger.Error("崩溃", "AppDomain 未处理异常（进程可能退出）", args.ExceptionObject as Exception);
            };
            TaskScheduler.UnobservedTaskException += (s, args) =>
            {
                DesktopPetLogger.Error("崩溃", "未观察的后台任务异常", args.Exception);
                args.SetObserved();
            };
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            DesktopPetLogger.Error("崩溃", "UI 线程未处理异常：" + e.Exception.Message, e.Exception);
            e.Handled = true;

            // 连续异常只提示一次，避免弹窗风暴；后续仍完整写日志
            if (crashDialogShown) return;
            crashDialogShown = true;

            try
            {
                string detail = e.Exception.Message ?? "";
                if (detail.Length > 300) detail = detail.Substring(0, 300) + "…";
                var result = System.Windows.MessageBox.Show(
                    "程序遇到一个错误，已记录到运行日志。\n\n" + detail + "\n\n是否现在打开日志查看？",
                    "DeskCraft",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                if (result == MessageBoxResult.Yes) ShowLogWindow();
            }
            catch
            {
            }
        }

        private void ShowLogWindow()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(ShowLogWindow));
                return;
            }
            try
            {
                LogWindow.ShowWindow(settingsWindow);
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Error("日志窗口", "打开日志窗口失败", ex);
            }
        }

        private void OpenLogFolder()
        {
            try
            {
                Directory.CreateDirectory(DesktopPetLogger.LogFolder);
                System.Diagnostics.Process.Start("explorer.exe", "\"" + DesktopPetLogger.LogFolder + "\"");
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Error("日志窗口", "打开日志文件夹失败", ex);
            }
        }

        internal void ToggleTheme()
        {
            var next = ThemeManager.Current.ActualApplicationTheme == ApplicationTheme.Dark
                ? ApplicationTheme.Light
                : ApplicationTheme.Dark;
            ThemeManager.Current.ApplicationTheme = next;
            ApplyCardBrushes();
        }

        private static double RelativeLuminance(Color c)
        {
            double Linearize(byte v)
            {
                double s = v / 255.0;
                return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Linearize(c.R) + 0.7152 * Linearize(c.G) + 0.0722 * Linearize(c.B);
        }

        private static Color MixColor(Color a, Color b, double p)
        {
            double q = 1.0 - p;
            byte Clamp(double v) => (byte)Math.Max(0, Math.Min(255, Math.Round(v)));
            return Color.FromRgb(
                Clamp(a.R * p + b.R * q),
                Clamp(a.G * p + b.G * q),
                Clamp(a.B * p + b.B * q));
        }

        private static Color GetOnAccentColor(Color acc)
        {
            double lum = RelativeLuminance(acc);
            double onBlack = (lum + 0.05) / 0.05;
            double onWhite = 1.05 / (lum + 0.05);
            return onBlack >= onWhite ? Color.FromRgb(0x1A, 0x19, 0x17) : Color.FromRgb(0xFF, 0xFF, 0xFF);
        }

        private void ApplyCardBrushes()
        {
            bool isDark = ThemeManager.Current.ActualApplicationTheme == ApplicationTheme.Dark;

            // 日间：xeve 暖工业亚麻 (#F5F4F0 / #EEEDE8 / #1A1917)
            // 夜间：B 暖墨护眼 (#211F1B / #2B2823 / #EDE6D9)
            Color page = isDark ? Color.FromRgb(0x21, 0x1F, 0x1B) : Color.FromRgb(0xF5, 0xF4, 0xF0);
            Color card = isDark ? Color.FromRgb(0x2B, 0x28, 0x23) : Color.FromRgb(0xEE, 0xED, 0xE8);
            Color ink = isDark ? Color.FromRgb(0xED, 0xE6, 0xD9) : Color.FromRgb(0x1A, 0x19, 0x17);
            Color border = isDark ? MixColor(ink, card, 0.14) : Color.FromRgb(0xD0, 0xCF, 0xC8);

            Resources["PetWindowBackgroundBrush"] = new SolidColorBrush(page);
            Resources["PetGlassCardBrush"] = new SolidColorBrush(card);
            Resources["PetGlassCardBorderBrush"] = new SolidColorBrush(border);
            Resources["PetGlassCardGlowBrush"] = isDark
                ? (System.Windows.Media.Brush)new LinearGradientBrush(
                    new GradientStopCollection
                    {
                        new GradientStop(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF), 0.0),
                        new GradientStop(Color.FromArgb(0x04, 0xFF, 0xFF, 0xFF), 0.26),
                        new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.55)
                    },
                    new System.Windows.Point(0, 0),
                    new System.Windows.Point(0, 1))
                : System.Windows.Media.Brushes.Transparent;
            Resources["PetTextPrimaryBrush"] = new SolidColorBrush(ink);
            Resources["PetTextSecondaryBrush"] = new SolidColorBrush(MixColor(ink, card, 0.62));

            // 二级强调色 & WCAG 按钮对比色自动派生
            Color effAccent = currentUiAccent ?? ThemeManager.Current.ActualAccentColor;
            double softPct = isDark ? 0.22 : 0.14;
            Color onAccent = GetOnAccentColor(effAccent);

            Resources["PetAccentSoftBrush"] = new SolidColorBrush(MixColor(effAccent, card, softPct));
            Resources["PetAccentBorderBrush"] = new SolidColorBrush(Color.FromArgb(0x59, effAccent.R, effAccent.G, effAccent.B));
            Resources["PetOnAccentSoftBrush"] = new SolidColorBrush(MixColor(effAccent, ink, 0.25));
            Resources["PetOnAccentBrush"] = new SolidColorBrush(onAccent);
            Resources["AccentButtonForeground"] = new SolidColorBrush(onAccent);
            Resources["AccentButtonForegroundPointerOver"] = new SolidColorBrush(onAccent);
            Resources["AccentButtonForegroundPressed"] = new SolidColorBrush(onAccent);

            Resources["TextControlBackground"] = new SolidColorBrush(
                isDark ? Color.FromRgb(0x25, 0x22, 0x1E) : Color.FromRgb(0xF8, 0xF7, 0xF4));
            Resources["TextControlBackgroundPointerOver"] = new SolidColorBrush(
                isDark ? Color.FromRgb(0x31, 0x2D, 0x28) : Color.FromRgb(0xFF, 0xFF, 0xFF));
            Resources["TextControlBackgroundFocused"] = new SolidColorBrush(
                isDark ? Color.FromRgb(0x1E, 0x1C, 0x18) : Color.FromRgb(0xFF, 0xFF, 0xFF));
            Resources["ComboBoxBackground"] = new SolidColorBrush(
                isDark ? Color.FromRgb(0x25, 0x22, 0x1E) : Color.FromRgb(0xF8, 0xF7, 0xF4));
            Resources["ComboBoxBackgroundPointerOver"] = new SolidColorBrush(
                isDark ? Color.FromRgb(0x31, 0x2D, 0x28) : Color.FromRgb(0xFF, 0xFF, 0xFF));
            Resources["ComboBoxBackgroundPressed"] = new SolidColorBrush(
                isDark ? Color.FromRgb(0x21, 0x1F, 0x1B) : Color.FromRgb(0xE6, 0xE4, 0xDC));
        }

        private void InitTrayIcon()
        {
            Icon icon = SystemIcons.Application;
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("DesktopPet.AppIcon.ico"))
                {
                    if (s != null) icon = new Icon(s);
                }
            }
            catch { }

            var menu = new ContextMenuStrip();
            togglePetMenuItem = new ToolStripMenuItem("🐾 开启/隐藏桌宠", null, (s, e) => controller?.TogglePet());
            var spawnPetItem = new ToolStripMenuItem("➕ 召唤新桌宠", null, (s, e) => controller?.SpawnNewPet());
            petsListMenuItem = new ToolStripMenuItem("👥 桌宠列表");
            var commentItem = new ToolStripMenuItem("🎵 锐评歌曲", null, (s, e) => controller?.CommentCurrentSongAsync());
            var settingsItem = new ToolStripMenuItem("⚙ 打开设置与番茄钟", null, (s, e) => ShowSettingsWindow());
            var logItem = new ToolStripMenuItem("📜 查看运行日志", null, (s, e) => ShowLogWindow());
            var logFolderItem = new ToolStripMenuItem("📂 打开日志文件夹", null, (s, e) => OpenLogFolder());
            var exitItem = new ToolStripMenuItem("✕ 退出桌宠", null, (s, e) => ExitApp());

            menu.Opening += (s, e) =>
            {
                bool aiReady = DesktopPetAiService.IsLocalAiConfigured();
                commentItem.Enabled = aiReady;
                commentItem.ToolTipText = aiReady ? "" : "未配置 API Key，锐评歌曲已禁用";
            };

            menu.Items.Add(togglePetMenuItem);
            menu.Items.Add(spawnPetItem);
            menu.Items.Add(petsListMenuItem);
            menu.Items.Add(commentItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(settingsItem);
            menu.Items.Add(logItem);
            menu.Items.Add(logFolderItem);
            menu.Items.Add(exitItem);

            trayIcon = new NotifyIcon
            {
                Icon = icon,
                Text = "DeskCraft",
                Visible = true,
                ContextMenuStrip = menu
            };
            // 把实际生效的热键组合写进托盘提示，避免用户不知道 Ctrl+Alt+P 已被占用后换成了哪个
            UpdateTrayTooltipText();
            trayIcon.DoubleClick += (s, e) => ShowSettingsWindow();
        }

        private void UpdateTrayTooltipText()
        {
            if (trayIcon == null) return;
            string hotkey = controller != null ? controller.HotkeyLabel : "";
            string tip = string.IsNullOrEmpty(hotkey) ? "DeskCraft" : ("DeskCraft（" + hotkey + " 隐藏/恢复）");
            if (tip.Length > 63) tip = tip.Substring(0, 63);
            trayIcon.Text = tip;
        }

        private void UpdateTrayMenu(DesktopPetConfig cfg)
        {
            if (togglePetMenuItem == null || cfg == null) return;
            togglePetMenuItem.Text = cfg.Enabled ? "🐾 隐藏全部桌宠" : "🐾 开启桌宠";
            UpdateTrayTooltipText();

            if (petsListMenuItem != null)
            {
                var oldItems = new System.Collections.Generic.List<ToolStripItem>();
                foreach (ToolStripItem old in petsListMenuItem.DropDownItems) oldItems.Add(old);
                petsListMenuItem.DropDownItems.Clear();
                foreach (var old in oldItems)
                {
                    try { old.Dispose(); } catch { }
                }

                if (cfg.Pets != null && cfg.Pets.Count > 0)
                {
                    foreach (var pet in cfg.Pets)
                    {
                        if (pet == null) continue;
                        string pid = pet.Id;
                        var item = new ToolStripMenuItem(pet.Name)
                        {
                            Checked = pet.Visible
                        };
                        item.Click += (s, e) => controller?.TogglePetVisible(pid);
                        petsListMenuItem.DropDownItems.Add(item);
                    }
                }
            }
        }

        private void ShowSettingsWindow()
        {
            if (controller == null) return;
            if (settingsWindow == null)
            {
                settingsWindow = new SettingsWindow(controller);
            }
            if (!settingsWindow.IsVisible)
            {
                settingsWindow.Show();
            }
            if (settingsWindow.WindowState == WindowState.Minimized)
            {
                settingsWindow.WindowState = WindowState.Normal;
            }
            settingsWindow.Activate();
        }

        private void ExitApp()
        {
            DesktopPetLogger.Info("退出", "用户从托盘退出程序。");
            // 「退出」= 本次开机不再自动拉起：移除 Run 项，但保留用户偏好 AutoStart=true，
            // 下次手动启动时启动流程会自动写回，避免变成「退出后再也起不来」。
            if (controller != null && controller.Config.AutoStart)
            {
                AutoStartService.Disable();
            }
            if (trayIcon != null)
            {
                trayIcon.Visible = false;
                trayIcon.Dispose();
                trayIcon = null;
            }
            if (settingsWindow != null)
            {
                settingsWindow.AllowClose = true;
                settingsWindow.Close();
                settingsWindow = null;
            }
            if (controller != null)
            {
                controller.Dispose();
                controller = null;
            }
            Shutdown();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            DesktopPetLogger.Info("退出", "程序已退出。");
            if (trayIcon != null)
            {
                trayIcon.Visible = false;
                trayIcon.Dispose();
                trayIcon = null;
            }
            if (controller != null)
            {
                controller.Dispose();
                controller = null;
            }
            base.OnExit(e);
        }
    }
}
