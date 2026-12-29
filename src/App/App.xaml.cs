using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Media;
using System.Windows.Threading;
using ModernWpf;
using Application = System.Windows.Application;
using Color = System.Windows.Media.Color;

[assembly: InternalsVisibleTo("DeskCraft.Tests")]

namespace DesktopPet.Wpf
{
    internal static class Program
    {
        /// <summary>以 --logs 启动时只打开日志窗口，不加载桌宠与托盘（应急排查用）。</summary>
        internal static bool LogOnlyMode;

        /// <summary>以 --autostart 启动（由 Run 键拉起）：延迟显形、不抢焦点。</summary>
        internal static bool AutoStartMode;

        /// <summary>是否处于开发者调试模式（Debug 编译默认开启，或由 --debug 启用）。</summary>
        internal static bool DebugMode
#if DEBUG
            = true;
#else
            = false;
#endif

        /// <summary>沙盒调试模式（--debug-sandbox）：数据读写隔离到 %LOCALAPPDATA%\DeskCraft_Debug。</summary>
        internal static bool DebugSandboxMode;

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
                    else if (string.Equals(arg, "--debug", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(arg, "-debug", StringComparison.OrdinalIgnoreCase))
                    {
                        DebugMode = true;
                    }
                    else if (string.Equals(arg, "--debug-sandbox", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(arg, "-debug-sandbox", StringComparison.OrdinalIgnoreCase))
                    {
                        DebugMode = true;
                        DebugSandboxMode = true;
                    }
                }
            }

            bool createdNew = true;
            Mutex mutex = null;
            if (!LogOnlyMode)
            {
                string mutexName = DebugSandboxMode
                    ? @"Local\DesktopPetDebugSandboxMutex"
                    : (DebugMode ? @"Local\DesktopPetDebugMutex" : @"Local\DesktopPetStandaloneMutex");
                mutex = new Mutex(true, mutexName, out createdNew);
                if (!createdNew)
                {
                    System.Windows.MessageBox.Show(
                        "DeskCraft 已在后台运行，可在系统托盘图标中打开设置或查看状态。",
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
        private DebugWindow debugWindow;
        private NotifyIcon trayIcon;
        private ToolStripMenuItem togglePetMenuItem;
        private ToolStripMenuItem petsListMenuItem;
        private bool crashDialogShown;
        private string currentThemePresetId = ThemeEngine.DefaultPresetId;
        private string currentAccentMode = "theme";
        private bool currentDynamicBg;
        private string lastLightPresetId = ThemeEngine.DefaultLightPresetId;
        private string lastDarkPresetId = ThemeEngine.DefaultDarkPresetId;
        private bool isExiting;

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

            ThemeEngine.Apply(Resources, currentThemePresetId, currentAccentMode);

            controller = new DesktopPetController();
            currentThemePresetId = ThemeEngine.NormalizePresetId(controller.Config.UiThemePreset);
            currentAccentMode = (controller.Config.UiAccentMode ?? "theme").Trim();
            currentDynamicBg = controller.Config.UiDynamicBackground;
            TrackLastThemeGroup(currentThemePresetId);
            ApplyCurrentTheme();

            controller.OpenPageRequested += () => Dispatcher.BeginInvoke(new Action(ShowSettingsWindow));
            controller.OpenDebugRequested += () => Dispatcher.BeginInvoke(new Action(ShowDebugWindow));
            controller.ConfigChanged += cfg => Dispatcher.BeginInvoke(new Action(() => UpdateTrayMenu(cfg)));
            controller.UiThemeChanged += (presetId, accentMode) => Dispatcher.BeginInvoke(new Action(() =>
            {
                currentThemePresetId = ThemeEngine.NormalizePresetId(presetId);
                currentAccentMode = (accentMode ?? "theme").Trim();
                currentDynamicBg = controller.Config.UiDynamicBackground;
                TrackLastThemeGroup(currentThemePresetId);
                ApplyCurrentTheme();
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

        private void TrackLastThemeGroup(string presetId)
        {
            var preset = ThemeEngine.GetPreset(presetId);
            if (preset.IsDark) lastDarkPresetId = preset.Id;
            else lastLightPresetId = preset.Id;
        }

        internal void ApplyThemePreset(string presetId)
        {
            string normalized = ThemeEngine.NormalizePresetId(presetId);
            currentThemePresetId = normalized;
            TrackLastThemeGroup(normalized);
            if (controller != null)
            {
                var cfg = controller.Config;
                if (!string.Equals(cfg.UiThemePreset, normalized, StringComparison.OrdinalIgnoreCase))
                {
                    cfg.UiThemePreset = normalized;
                    controller.ApplyConfig(cfg, true);
                    return;
                }
            }
            ApplyCurrentTheme();
        }

        internal void ToggleTheme()
        {
            var current = ThemeEngine.GetPreset(currentThemePresetId);
            string nextId = current.IsDark ? lastLightPresetId : lastDarkPresetId;
            ApplyThemePreset(nextId);
        }

        internal void SetDynamicBackground(bool enabled)
        {
            currentDynamicBg = enabled;
            if (controller != null)
            {
                var cfg = controller.Config;
                if (cfg.UiDynamicBackground != enabled)
                {
                    cfg.UiDynamicBackground = enabled;
                    controller.ApplyConfig(cfg, true);
                    return;
                }
            }
            ApplyCurrentTheme();
        }

        private void ApplyCurrentTheme()
        {
            ThemeEngine.Apply(Resources, currentThemePresetId, currentAccentMode, currentDynamicBg);
        }

        private void InitTrayIcon()
        {
            Icon icon = SystemIcons.Application;
            try
            {
                string exePath = Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                {
                    Icon extracted = Icon.ExtractAssociatedIcon(exePath);
                    if (extracted != null) icon = extracted;
                }
            }
            catch { }

            var menu = new ContextMenuStrip();
            togglePetMenuItem = new ToolStripMenuItem("🐾 开启/隐藏桌宠", null, (s, e) => controller?.TogglePet());
            var spawnPetItem = new ToolStripMenuItem("➕ 召唤新桌宠", null, (s, e) => controller?.SpawnNewPet());
            petsListMenuItem = new ToolStripMenuItem("👥 桌宠列表");
            var settingsItem = new ToolStripMenuItem("⚙ 打开设置与番茄钟", null, (s, e) => ShowSettingsWindow());
            var logItem = new ToolStripMenuItem("📜 查看运行日志", null, (s, e) => ShowLogWindow());
            var logFolderItem = new ToolStripMenuItem("📂 打开日志文件夹", null, (s, e) => OpenLogFolder());
            var exitItem = new ToolStripMenuItem("✕ 退出桌宠", null, (s, e) => ExitApp());

            menu.Items.Add(togglePetMenuItem);
            menu.Items.Add(spawnPetItem);
            menu.Items.Add(petsListMenuItem);
            menu.Items.Add(new ToolStripSeparator());
            if (Program.DebugMode)
            {
                var debugItem = new ToolStripMenuItem("[DEBUG] 开发者调试面板", null, (s, e) => ShowDebugWindow());
                menu.Items.Add(debugItem);
            }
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
            string prefix = Program.DebugMode ? (Program.DebugSandboxMode ? "[DEBUG沙盒] " : "[DEBUG] ") : "";
            string hotkey = controller != null ? controller.HotkeyLabel : "";
            string tip = string.IsNullOrEmpty(hotkey) ? (prefix + "DeskCraft") : (prefix + "DeskCraft（" + hotkey + " 隐藏/恢复）");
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

        private void ShowDebugWindow()
        {
            if (controller == null || !Program.DebugMode) return;
            if (debugWindow == null)
            {
                debugWindow = new DebugWindow(controller);
                debugWindow.Closed += (s, e) => debugWindow = null;
            }
            if (!debugWindow.IsVisible)
            {
                debugWindow.Show();
            }
            if (debugWindow.WindowState == WindowState.Minimized)
            {
                debugWindow.WindowState = WindowState.Normal;
            }
            debugWindow.Activate();
        }

        internal void HandleClosePetAction(Action hideAction)
        {
            string mode = controller != null ? (controller.Config.CloseActionMode ?? "ask").Trim().ToLowerInvariant() : "ask";
            if (mode == "hide")
            {
                hideAction?.Invoke();
                return;
            }
            if (mode == "exit")
            {
                ExitApp();
                return;
            }

            var dlg = new CloseActionDialog();
            if (dlg.ShowDialog() != true || string.IsNullOrEmpty(dlg.SelectedAction))
            {
                return;
            }

            if (dlg.RememberChoice && controller != null)
            {
                var cfg = controller.Config;
                cfg.CloseActionMode = dlg.SelectedAction;
                controller.ApplyConfig(cfg, true);
            }

            if (string.Equals(dlg.SelectedAction, "exit", StringComparison.OrdinalIgnoreCase))
            {
                ExitApp();
            }
            else
            {
                hideAction?.Invoke();
            }
        }

        internal void ExitApp()
        {
            if (isExiting) return;
            isExiting = true;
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
            if (debugWindow != null)
            {
                debugWindow.Close();
                debugWindow = null;
            }
            if (settingsWindow != null)
            {
                settingsWindow.AllowClose = true;
                settingsWindow.Close();
                settingsWindow = null;
            }
            if (controller != null)
            {
                var ctrl = controller;
                ctrl.PlayExitAllAndThen(() =>
                {
                    if (controller == ctrl)
                    {
                        controller.Dispose();
                        controller = null;
                    }
                    Shutdown();
                }, PetExitStyle.EnderPearl);
                return;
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
