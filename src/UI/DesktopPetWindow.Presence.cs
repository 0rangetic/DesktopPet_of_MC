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
    public partial class DesktopPetWindow
    {
        [DllImport("user32.dll")]
        private static extern bool IsZoomed(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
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

        private DpiScale cachedDpiScale = new DpiScale(1.0, 1.0);
        private bool hasCachedDpi;
        private bool isClampingPosition;
        private static uint cachedWpPid;
        private static bool cachedWpResult;
        private static DateTime cachedWpExpiryUtc = DateTime.MinValue;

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

    }
}
