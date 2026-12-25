using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace DesktopPet.Wpf
{
    internal sealed class WindowPerchDiagnostic
    {
        public IntPtr Hwnd { get; set; }
        public string Title { get; set; } = "";
        public string ClassName { get; set; } = "";
        public uint ProcessId { get; set; }
        public Rect WindowDipRect { get; set; }
        public Rect WorkAreaDip { get; set; }
        public double DpiScaleX { get; set; } = 1.0;
        public double DpiScaleY { get; set; } = 1.0;
        public bool IsValidTarget { get; set; }
        public string ExcludeReason { get; set; } = "";
        public bool HasTargetPos { get; set; }
        public double TargetLeft { get; set; }
        public double TargetTop { get; set; }
        public bool DockedInsideTitleBar { get; set; }
        public double IdleSeconds { get; set; }
    }

    /// <summary>
    /// 窗沿空中露台服务：基于 Win32 公开 API 探测当前前景窗口顶沿坐标，
    /// 并通过 GetLastInputInfo 实现零钩子节奏感知。
    /// </summary>
    internal static class WindowPerchService
    {
        private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
        private const uint MONITOR_DEFAULTTONEAREST = 2;
        private const uint GW_HWNDNEXT = 2;
        private const int GWL_STYLE = -16;
        private const int WS_CAPTION = 0x00C00000;

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

        [DllImport("user32.dll")]
        private static extern bool IsZoomed(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("user32.dll")]
        private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public int dwFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct LASTINPUTINFO
        {
            public uint cbSize;
            public uint dwTime;
        }

        private static readonly StringBuilder TitleBuffer = new StringBuilder(256);
        private static readonly StringBuilder ClassBuffer = new StringBuilder(128);
        private static IntPtr cachedFgHwnd;
        private static RECT cachedFgRect;
        private static DateTime cachedMetaExpiryUtc = DateTime.MinValue;
        private static WindowPerchDiagnostic cachedDiag;
        private static double cachedPetW;
        private static double cachedPetH;

        private static readonly int CurrentProcessId = Process.GetCurrentProcess().Id;

        /// <summary>获取系统自上次键鼠输入以来的空闲秒数（无钩子）。</summary>
        internal static double GetSystemIdleSeconds()
        {
            try
            {
                var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf(typeof(LASTINPUTINFO)) };
                if (!GetLastInputInfo(ref info)) return 0;
                uint now = unchecked((uint)Environment.TickCount);
                uint diffMs = unchecked(now - info.dwTime);
                return diffMs / 1000.0;
            }
            catch
            {
                return 0;
            }
        }

        internal static WindowPerchDiagnostic EvaluateForeground(double petWidthDip, double petHeightDip)
        {
            double idleSec = GetSystemIdleSeconds();
            try
            {
                IntPtr fg = GetForegroundWindow();
                RECT rc = default(RECT);
                bool hasRect = false;
                if (fg != IntPtr.Zero)
                {
                    if (DwmGetWindowAttribute(fg, DWMWA_EXTENDED_FRAME_BOUNDS, out rc, Marshal.SizeOf(typeof(RECT))) == 0 ||
                        GetWindowRect(fg, out rc))
                    {
                        hasRect = true;
                    }
                }

                DateTime nowUtc = DateTime.UtcNow;
                bool sizeSame = Math.Abs(petWidthDip - cachedPetW) < 0.5 && Math.Abs(petHeightDip - cachedPetH) < 0.5;
                if (cachedDiag != null &&
                    fg == cachedFgHwnd &&
                    hasRect &&
                    rc.Left == cachedFgRect.Left && rc.Top == cachedFgRect.Top &&
                    rc.Right == cachedFgRect.Right && rc.Bottom == cachedFgRect.Bottom &&
                    sizeSame &&
                    nowUtc < cachedMetaExpiryUtc)
                {
                    cachedDiag.IdleSeconds = idleSec;
                    return cachedDiag;
                }

                var diag = new WindowPerchDiagnostic { IdleSeconds = idleSec };
                if (!TryEvaluateWindow(fg, petWidthDip, petHeightDip, diag))
                {
                    if (!string.Equals(diag.ExcludeReason, "全屏窗口不打扰", StringComparison.Ordinal))
                    {
                        // 常见场景：用户刚点完右键菜单「停靠窗沿」或操作调试面板时，前景是 DeskCraft 自身/桌面壳/小弹窗；
                        // 沿 Z 序向下回退寻找首个可见的真实应用窗口，避免“点了停靠却毫无反应”。
                        string firstReason = diag.ExcludeReason;
                        IntPtr cursor = fg != IntPtr.Zero ? GetWindow(fg, GW_HWNDNEXT) : IntPtr.Zero;
                        for (int i = 0; i < 40 && cursor != IntPtr.Zero; i++, cursor = GetWindow(cursor, GW_HWNDNEXT))
                        {
                            var cand = new WindowPerchDiagnostic { IdleSeconds = idleSec };
                            if (TryEvaluateWindow(cursor, petWidthDip, petHeightDip, cand))
                            {
                                cand.ExcludeReason = "回退命中（原前景：" + firstReason + "）";
                                diag = cand;
                                break;
                            }
                        }
                    }
                }

                cachedFgHwnd = fg;
                cachedFgRect = rc;
                cachedPetW = petWidthDip;
                cachedPetH = petHeightDip;
                cachedDiag = diag;
                cachedMetaExpiryUtc = nowUtc.AddSeconds(2.0);
                return diag;
            }
            catch (Exception ex)
            {
                return new WindowPerchDiagnostic
                {
                    IdleSeconds = idleSec,
                    ExcludeReason = "探测异常: " + ex.Message
                };
            }
        }

        private static bool TryEvaluateWindow(IntPtr fg, double petWidthDip, double petHeightDip, WindowPerchDiagnostic diag)
        {
            diag.Hwnd = fg;
            if (fg == IntPtr.Zero)
            {
                diag.ExcludeReason = "无前景窗口";
                return false;
            }
            if (!IsWindowVisible(fg))
            {
                diag.ExcludeReason = "窗口不可见";
                return false;
            }
            if (IsIconic(fg))
            {
                diag.ExcludeReason = "窗口已最小化";
                return false;
            }

            uint pid;
            GetWindowThreadProcessId(fg, out pid);
            diag.ProcessId = pid;
            diag.Title = ReadWindowTitle(fg);
            diag.ClassName = ReadWindowClass(fg);

            if (pid == (uint)CurrentProcessId)
            {
                diag.ExcludeReason = "忽略 DeskCraft 自身窗口";
                return false;
            }

            if (IsShellClass(diag.ClassName))
            {
                diag.ExcludeReason = "忽略系统桌面/任务栏壳窗口";
                return false;
            }

            RECT rc;
            if (DwmGetWindowAttribute(fg, DWMWA_EXTENDED_FRAME_BOUNDS, out rc, Marshal.SizeOf(typeof(RECT))) != 0)
            {
                if (!GetWindowRect(fg, out rc))
                {
                    diag.ExcludeReason = "无法读取窗口矩形";
                    return false;
                }
            }

            int physW = rc.Right - rc.Left;
            int physH = rc.Bottom - rc.Top;
            if (physW < 320 || physH < 200)
            {
                diag.ExcludeReason = "窗口过小 (<320x200)";
                return false;
            }

            IntPtr mon = MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            if (mon == IntPtr.Zero || !GetMonitorInfo(mon, ref mi))
            {
                diag.ExcludeReason = "无法读取显示器信息";
                return false;
            }

            // 全屏窗口排除：仅排除真正的无边框全屏（如游戏/全屏视频）；
            // 普通带标题栏的最大化窗口（Browser/IDE/资源管理器）允许停靠在标题栏下方内侧
            const int fsTol = 2;
            bool coversMonitor = rc.Left <= mi.rcMonitor.Left + fsTol &&
                                 rc.Top <= mi.rcMonitor.Top + fsTol &&
                                 rc.Right >= mi.rcMonitor.Right - fsTol &&
                                 rc.Bottom >= mi.rcMonitor.Bottom - fsTol;
            bool hasCaption = (GetWindowLong(fg, GWL_STYLE) & WS_CAPTION) == WS_CAPTION;
            bool isTrueFullscreen = coversMonitor && !(IsZoomed(fg) && hasCaption);
            if (isTrueFullscreen)
            {
                diag.ExcludeReason = "全屏窗口不打扰";
                return false;
            }

            double sx = 1.0, sy = 1.0;
            try
            {
                uint dx, dy;
                if (GetDpiForMonitor(mon, 0 /* MDT_EFFECTIVE_DPI */, out dx, out dy) == 0 && dx > 0 && dy > 0)
                {
                    sx = dx / 96.0;
                    sy = dy / 96.0;
                }
            }
            catch { }

            diag.DpiScaleX = sx;
            diag.DpiScaleY = sy;

            var winDip = new Rect(rc.Left / sx, rc.Top / sy, physW / sx, physH / sy);
            var workDip = new Rect(
                mi.rcWork.Left / sx,
                mi.rcWork.Top / sy,
                (mi.rcWork.Right - mi.rcWork.Left) / sx,
                (mi.rcWork.Bottom - mi.rcWork.Top) / sy);

            diag.WindowDipRect = winDip;
            diag.WorkAreaDip = workDip;
            diag.IsValidTarget = true;

            // 计算右上角露台坐标（留出右上角最小化/最大化/关闭按钮约 150 DIP）
            double pw = Math.Max(80.0, petWidthDip);
            double ph = Math.Max(80.0, petHeightDip);

            double x = winDip.Right - pw - 150.0;
            double minX = Math.Max(workDip.Left + 8.0, winDip.Left + 8.0);
            double maxX = Math.Min(workDip.Right - pw - 8.0, winDip.Right - pw - 8.0);
            if (maxX < minX) maxX = minX;
            x = Math.Max(minX, Math.Min(maxX, x));

            double yAbove = winDip.Top - ph * 0.72;
            double y;
            if (yAbove >= workDip.Top + 4.0)
            {
                y = yAbove;
                diag.DockedInsideTitleBar = false;
            }
            else
            {
                // 窗口贴顶或最大化时改停靠标题栏下方内侧，避免出屏或遮挡关闭按钮
                y = winDip.Top + 34.0;
                diag.DockedInsideTitleBar = true;
            }

            double maxY = Math.Max(workDip.Top + 4.0, workDip.Bottom - ph - 4.0);
            y = Math.Max(workDip.Top + 4.0, Math.Min(maxY, y));

            diag.HasTargetPos = true;
            diag.TargetLeft = x;
            diag.TargetTop = y;
            return true;
        }

        private static bool IsShellClass(string cls)
        {
            if (string.IsNullOrEmpty(cls)) return false;
            return string.Equals(cls, "Progman", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(cls, "WorkerW", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(cls, "Shell_TrayWnd", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(cls, "Shell_SecondaryTrayWnd", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(cls, "Windows.UI.Core.CoreWindow", StringComparison.OrdinalIgnoreCase);
        }

        private static string ReadWindowTitle(IntPtr hwnd)
        {
            TitleBuffer.Clear();
            int len = GetWindowText(hwnd, TitleBuffer, TitleBuffer.Capacity);
            return len > 0 ? TitleBuffer.ToString() : "";
        }

        private static string ReadWindowClass(IntPtr hwnd)
        {
            ClassBuffer.Clear();
            int len = GetClassName(hwnd, ClassBuffer, ClassBuffer.Capacity);
            return len > 0 ? ClassBuffer.ToString() : "";
        }
    }
}
