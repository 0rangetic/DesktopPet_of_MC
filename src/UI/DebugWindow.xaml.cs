using System;
using System.Diagnostics;
using System.IO;
using System.Windows;

namespace DesktopPet.Wpf
{
    public partial class DebugWindow : Window
    {
        private readonly DesktopPetController controller;
        private bool suppressEvents;

        internal DebugWindow(DesktopPetController controller)
        {
            this.controller = controller ?? throw new ArgumentNullException(nameof(controller));
            InitializeComponent();

            DataDirText.Text = "当前数据目录：" + DesktopPetStore.ConfigFolder +
                               (Program.DebugSandboxMode ? "（沙盒隔离模式）" : "（与正式版共享数据目录，调试 MC 联动更方便）");
            SyncCheckboxes();

            controller.ConfigChanged += OnControllerConfigChanged;
            Closed += delegate
            {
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

        private async void OnSimPomodoroClick(object sender, RoutedEventArgs e)
        {
            try { AppendOutput(await controller.DebugSimulatePomodoroCompleteAsync()); }
            catch (Exception ex) { AppendOutput("错误 => " + ex.Message); }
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
            try { AppendOutput(await controller.DebugInjectFootprintAsync("outing", "和女仆一起踏入了下界探险")); }
            catch (Exception ex) { AppendOutput("错误 => " + ex.Message); }
        }

        private async void OnInjectEndClick(object sender, RoutedEventArgs e)
        {
            try { AppendOutput(await controller.DebugInjectFootprintAsync("home", "独自前往末地探险，女仆在家里留守等你")); }
            catch (Exception ex) { AppendOutput("错误 => " + ex.Message); }
        }

        private async void OnInjectDeathClick(object sender, RoutedEventArgs e)
        {
            try { AppendOutput(await controller.DebugInjectFootprintAsync("home", "在冒险中不小心阵亡了")); }
            catch (Exception ex) { AppendOutput("错误 => " + ex.Message); }
        }

        private async void OnProbeMcClick(object sender, RoutedEventArgs e)
        {
            try { AppendOutput("MC /status => " + await controller.DebugProbeMcStatusAsync()); }
            catch (Exception ex) { AppendOutput("错误 => " + ex.Message); }
        }

        private async void OnCaptureHomeClick(object sender, RoutedEventArgs e)
        {
            try
            {
                var res = await controller.CaptureAndApplyHomeSnapshotAsync("");
                AppendOutput("家园拓印 => " + res.Item2);
            }
            catch (Exception ex) { AppendOutput("错误 => " + ex.Message); }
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
            try
            {
                var res = await controller.SendManualLetterAsync("", "debug");
                AppendOutput("测试手信 => " + res.Item2);
            }
            catch (Exception ex) { AppendOutput("错误 => " + ex.Message); }
        }

        private async void OnSyncLettersClick(object sender, RoutedEventArgs e)
        {
            try { AppendOutput(await controller.SyncLettersNowAsync(quietOnEmpty: false)); }
            catch (Exception ex) { AppendOutput("错误 => " + ex.Message); }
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
