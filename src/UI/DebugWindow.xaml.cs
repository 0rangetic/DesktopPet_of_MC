using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace DesktopPet.Wpf
{
    public partial class DebugWindow : Window
    {
        private readonly DesktopPetController controller;
        private readonly DispatcherTimer diagTimer;
        private bool suppressEvents;

        internal DebugWindow(DesktopPetController controller)
        {
            this.controller = controller ?? throw new ArgumentNullException(nameof(controller));
            InitializeComponent();

            DataDirText.Text = "当前数据目录：" + DesktopPetStore.ConfigFolder +
                               (Program.DebugSandboxMode ? "（沙盒隔离模式）" : "（与正式版共享数据目录，调试 MC 联动更方便）");
            SyncCheckboxes();

            diagTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            diagTimer.Tick += delegate { RefreshPerchDiagnostic(); };
            diagTimer.Start();
            RefreshPerchDiagnostic();

            controller.ConfigChanged += OnControllerConfigChanged;
            Closed += delegate
            {
                diagTimer.Stop();
                controller.ConfigChanged -= OnControllerConfigChanged;
            };
        }

        private void OnControllerConfigChanged(DesktopPetConfig cfg)
        {
            Dispatcher.BeginInvoke(new Action(SyncCheckboxes));
        }

        private void SyncCheckboxes()
        {
            suppressEvents = true;
            try
            {
                var cfg = controller.Config;
                PerchToggleCheck.IsChecked = cfg.WindowPerchEnabled;
                DebugLetterBoxCheck.IsChecked = cfg.DesktopLetterBoxEnabled;
            }
            finally
            {
                suppressEvents = false;
            }
        }

        private void AppendOutput(string msg)
        {
            string line = "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + msg + Environment.NewLine;
            DebugOutputBox.AppendText(line);
            DebugOutputBox.ScrollToEnd();
        }

        private void RefreshPerchDiagnostic()
        {
            var cfg = controller.Config;
            double sz = Math.Max(220, cfg.SizePx + 50);
            double sh = Math.Max(230, cfg.SizePx + 90);
            var d = WindowPerchService.EvaluateForeground(sz, sh);

            var sb = new StringBuilder();
            sb.AppendLine("停靠开关: " + (cfg.WindowPerchEnabled ? "开启" : "关闭") + " | 系统空闲: " + d.IdleSeconds.ToString("0.0") + " s");
            sb.AppendLine("前景句柄: 0x" + d.Hwnd.ToInt64().ToString("X") + " | PID: " + d.ProcessId);
            sb.AppendLine("窗口标题: " + (string.IsNullOrEmpty(d.Title) ? "(无)" : d.Title));
            sb.AppendLine("窗口类名: " + (string.IsNullOrEmpty(d.ClassName) ? "(无)" : d.ClassName));
            sb.AppendLine("有效目标: " + (d.IsValidTarget ? "是" : "否（" + d.ExcludeReason + "）"));
            if (d.IsValidTarget)
            {
                sb.AppendLine($"窗口DIP: ({d.WindowDipRect.Left:0}, {d.WindowDipRect.Top:0}, {d.WindowDipRect.Width:0}×{d.WindowDipRect.Height:0}) | DPI: {d.DpiScaleX:0.##}×");
                sb.AppendLine($"工作区DIP: ({d.WorkAreaDip.Left:0}, {d.WorkAreaDip.Top:0}, {d.WorkAreaDip.Width:0}×{d.WorkAreaDip.Height:0})");
                sb.AppendLine($"停靠坐标: ({d.TargetLeft:0.0}, {d.TargetTop:0.0}) | 模式: {(d.DockedInsideTitleBar ? "标题栏内侧避让" : "窗沿上方露台")}");
            }
            PerchDiagText.Text = sb.ToString();
        }

        private async void OnSimPomodoroClick(object sender, RoutedEventArgs e)
        {
            AppendOutput(await controller.DebugSimulatePomodoroCompleteAsync());
        }

        private void OnAddDays7Click(object sender, RoutedEventArgs e)
        {
            AppendOutput(controller.DebugAddBondDays(7));
        }

        private void OnAddDays30Click(object sender, RoutedEventArgs e)
        {
            AppendOutput(controller.DebugAddBondDays(30));
        }

        private void OnResetPatCooldownClick(object sender, RoutedEventArgs e)
        {
            AppendOutput(controller.DebugResetPatCooldown());
        }

        private async void OnInjectNetherClick(object sender, RoutedEventArgs e)
        {
            AppendOutput(await controller.DebugInjectFootprintAsync("outing", "和女仆一起踏入了下界探险"));
        }

        private async void OnInjectEndClick(object sender, RoutedEventArgs e)
        {
            AppendOutput(await controller.DebugInjectFootprintAsync("home", "独自前往末地探险，女仆在家里留守等你"));
        }

        private async void OnInjectDeathClick(object sender, RoutedEventArgs e)
        {
            AppendOutput(await controller.DebugInjectFootprintAsync("home", "在冒险中不小心阵亡了"));
        }

        private void OnPerchToggleChanged(object sender, RoutedEventArgs e)
        {
            if (suppressEvents) return;
            controller.SetWindowPerchEnabled(PerchToggleCheck.IsChecked == true);
            AppendOutput("窗沿停靠已切换为：" + (PerchToggleCheck.IsChecked == true));
        }

        private void OnRefreshPerchClick(object sender, RoutedEventArgs e)
        {
            RefreshPerchDiagnostic();
        }

        private async void OnProbeMcClick(object sender, RoutedEventArgs e)
        {
            AppendOutput("MC /status => " + await controller.DebugProbeMcStatusAsync());
        }

        private async void OnCaptureHomeClick(object sender, RoutedEventArgs e)
        {
            var res = await controller.CaptureAndApplyHomeSnapshotAsync("");
            AppendOutput("家园拓印 => " + res.Item2);
        }

        private void OnLetterBoxToggleChanged(object sender, RoutedEventArgs e)
        {
            if (suppressEvents) return;
            bool on = DebugLetterBoxCheck.IsChecked == true;
            controller.SetDesktopLetterBoxEnabled(on);
            AppendOutput("桌面《成书》图标信箱已" + (on ? "开启并刷新图标" : "关闭"));
        }

        private async void OnSendTestLetterClick(object sender, RoutedEventArgs e)
        {
            var res = await controller.SendManualLetterAsync("", "debug");
            AppendOutput("测试手信 => " + res.Item2);
        }

        private async void OnSyncLettersClick(object sender, RoutedEventArgs e)
        {
            AppendOutput(await controller.SyncLettersNowAsync(quietOnEmpty: false));
        }

        private void OnOpenDataDirClick(object sender, RoutedEventArgs e)
        {
            Directory.CreateDirectory(DesktopPetStore.ConfigFolder);
            Process.Start("explorer.exe", "\"" + DesktopPetStore.ConfigFolder + "\"");
        }

        private void OnOpenLetterDirClick(object sender, RoutedEventArgs e)
        {
            string dir = controller.Letters.GetActiveDisplayFolder(controller.Config.DesktopLetterBoxEnabled);
            Process.Start("explorer.exe", "\"" + dir + "\"");
        }

        private void OnOpenLogWindowClick(object sender, RoutedEventArgs e)
        {
            LogWindow.ShowWindow(this);
        }
    }
}
