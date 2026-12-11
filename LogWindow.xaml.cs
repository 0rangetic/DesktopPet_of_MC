using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace DesktopPet.Wpf
{
    /// <summary>
    /// 运行日志查看窗口：显示 %LOCALAPPDATA%\DesktopPet\logs 下最新日志的尾部内容，
    /// 支持刷新、复制全部和打开日志文件夹，方便分发后让用户把日志发回来定位问题。
    /// </summary>
    public partial class LogWindow : Window
    {
        private const int MaxLines = 800;

        private static LogWindow current;
        private readonly DispatcherTimer refreshTimer;
        private DispatcherTimer copyResetTimer;
        private string lastText = string.Empty;
        private long lastFileLength = -1;

        private LogWindow()
        {
            InitializeComponent();
            EnvironmentText.Text = DesktopPetLogger.EnvironmentSummary;
            PathText.Text = "日志位置：" + DesktopPetLogger.LogFolder;

            refreshTimer = new DispatcherTimer(DispatcherPriority.Background);
            refreshTimer.Interval = TimeSpan.FromSeconds(2);
            refreshTimer.Tick += (s, e) => Reload(false);

            Loaded += (s, e) =>
            {
                Reload(true);
                refreshTimer.Start();
            };
            IsVisibleChanged += (s, e) =>
            {
                if (IsVisible) refreshTimer.Start();
                else refreshTimer.Stop();
            };
            Closed += (s, e) =>
            {
                refreshTimer.Stop();
                copyResetTimer?.Stop();
                if (ReferenceEquals(current, this)) current = null;
            };
        }

        internal static void ShowWindow(Window owner = null)
        {
            if (current == null)
            {
                current = new LogWindow();
            }
            if (!current.IsVisible) current.Show();
            if (current.WindowState == WindowState.Minimized) current.WindowState = WindowState.Normal;
            current.Activate();
            current.Reload(true);
        }

        private void Reload(bool force)
        {
            // 用户正在选中文字时先别刷新，避免把选择清掉
            if (!force && LogBox != null && LogBox.SelectionLength > 0) return;

            // 文件没变化就不重复读盘
            long length = 0;
            try
            {
                var fi = new FileInfo(DesktopPetLogger.ResolveExistingLogPath());
                if (fi.Exists) length = fi.Length;
            }
            catch
            {
            }
            if (!force && length == lastFileLength && !string.IsNullOrEmpty(lastText)) return;
            lastFileLength = length;

            string[] lines = DesktopPetLogger.ReadTail(MaxLines);
            string text = string.Join(Environment.NewLine, lines);
            if (!force && string.Equals(text, lastText, StringComparison.Ordinal)) return;
            lastText = text;
            if (string.IsNullOrEmpty(text)) text = "（暂无日志）";

            int firstVisible = 0;
            try { firstVisible = LogBox.GetFirstVisibleLineIndex(); } catch { }

            LogBox.Text = text;

            bool follow = AutoFollowCheck == null || AutoFollowCheck.IsChecked != false;
            if (follow)
            {
                LogBox.ScrollToEnd();
            }
            else if (firstVisible > 0)
            {
                try
                {
                    int target = Math.Min(firstVisible, Math.Max(0, LogBox.LineCount - 1));
                    LogBox.ScrollToLine(target);
                }
                catch
                {
                }
            }
        }

        private void OnRefreshClick(object sender, RoutedEventArgs e)
        {
            Reload(true);
        }

        private void OnOpenFolderClick(object sender, RoutedEventArgs e)
        {
            try
            {
                Directory.CreateDirectory(DesktopPetLogger.LogFolder);
                Process.Start("explorer.exe", "\"" + DesktopPetLogger.LogFolder + "\"");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法打开日志文件夹：" + ex.Message, "运行日志",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void OnCopyClick(object sender, RoutedEventArgs e)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("=== DeskCraft 运行日志（" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "）===");
                sb.AppendLine("环境：" + DesktopPetLogger.EnvironmentSummary);
                sb.AppendLine("日志文件：" + DesktopPetLogger.ResolveExistingLogPath());
                sb.AppendLine();
                sb.Append(LogBox.Text ?? string.Empty);
                Clipboard.SetText(sb.ToString());
                CopyButton.Content = "已复制";
                if (copyResetTimer == null)
                {
                    copyResetTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                    copyResetTimer.Tick += (s2, e2) =>
                    {
                        copyResetTimer.Stop();
                        CopyButton.Content = "复制全部";
                    };
                }
                copyResetTimer.Stop();
                copyResetTimer.Start();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "复制失败，可直接用「打开文件夹」把日志文件发出来。\n" + ex.Message,
                    "运行日志", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void OnClearClick(object sender, RoutedEventArgs e)
        {
            var result = MessageBox.Show(this,
                "清空当前日志文件？建议先「复制全部」或「打开文件夹」备份需要的部分。",
                "清空日志", MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (result != MessageBoxResult.OK) return;

            DesktopPetLogger.ClearCurrentLog();
            DesktopPetLogger.Info("日志窗口", "用户清空了当前日志文件。");
            Reload(true);
        }

        private void OnAutoFollowChanged(object sender, RoutedEventArgs e)
        {
            bool follow = AutoFollowCheck.IsChecked != false;
            if (follow && LogBox != null) LogBox.ScrollToEnd();
        }

        private void OnAutoRefreshChanged(object sender, RoutedEventArgs e)
        {
            if (refreshTimer == null) return;
            if (AutoRefreshCheck.IsChecked != false) refreshTimer.Start();
            else refreshTimer.Stop();
        }
    }
}
