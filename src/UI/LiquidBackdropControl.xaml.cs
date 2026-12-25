using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace DesktopPet.Wpf
{
    /// <summary>
    /// 柔雾蒙版后的动态液体光团背景控件（GPU 合成径向渐变，窗口隐藏/最小化可完全暂停零占用）。
    /// </summary>
    public partial class LiquidBackdropControl : UserControl
    {
        private readonly DispatcherTimer animTimer;
        private double phaseSec;
        private DateTime lastTickUtc = DateTime.UtcNow;
        private bool isRunning;

        public LiquidBackdropControl()
        {
            InitializeComponent();
            animTimer = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(33) // ~30 fps 柔和漂移
            };
            animTimer.Tick += OnAnimTick;

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            SizeChanged += OnControlSizeChanged;
            ApplyPalette();
            UpdatePositions(0);
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            ThemeEngine.ThemeChanged += OnThemeChanged;
            ApplyPalette();
            UpdatePositions(phaseSec);
            if (isRunning && !animTimer.IsEnabled)
            {
                lastTickUtc = DateTime.UtcNow;
                animTimer.Start();
            }
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            ThemeEngine.ThemeChanged -= OnThemeChanged;
            animTimer.Stop();
        }

        private void OnThemeChanged()
        {
            Dispatcher.BeginInvoke(new Action(ApplyPalette));
        }

        private void OnControlSizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdatePositions(phaseSec);
        }

        public void SetRunning(bool running)
        {
            isRunning = running;
            if (running && IsLoaded)
            {
                ApplyPalette();
                UpdatePositions(phaseSec);
                if (!animTimer.IsEnabled)
                {
                    lastTickUtc = DateTime.UtcNow;
                    animTimer.Start();
                }
            }
            else
            {
                animTimer.Stop();
            }
        }

        private void ApplyPalette()
        {
            var p = ThemeEngine.CurrentPreset ?? ThemeEngine.Presets[0];
            Color accent = ThemeEngine.CurrentEffectiveAccent;

            double peakAlpha = p.IsDark ? 0.56 : 0.62;
            double midAlpha = p.IsDark ? 0.24 : 0.28;

            Blob1.Fill = CreateBlobBrush(p.LiquidBlob1, peakAlpha, midAlpha);
            Blob2.Fill = CreateBlobBrush(p.LiquidBlob2, peakAlpha, midAlpha);
            Blob3.Fill = CreateBlobBrush(p.LiquidBlob3, peakAlpha * 0.92, midAlpha * 0.90);
            Blob4.Fill = CreateBlobBrush(accent, peakAlpha * 0.85, midAlpha * 0.85);

            var maskBrush = new SolidColorBrush(p.LiquidOverlayColor);
            maskBrush.Freeze();
            FrostMask.Background = maskBrush;
        }

        private static RadialGradientBrush CreateBlobBrush(Color color, double peakAlpha, double midAlpha)
        {
            byte a0 = (byte)Math.Max(0, Math.Min(255, Math.Round(peakAlpha * 255.0)));
            byte a1 = (byte)Math.Max(0, Math.Min(255, Math.Round(midAlpha * 255.0)));
            var brush = new RadialGradientBrush
            {
                Center = new Point(0.5, 0.5),
                GradientOrigin = new Point(0.5, 0.5),
                RadiusX = 0.5,
                RadiusY = 0.5
            };
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(a0, color.R, color.G, color.B), 0.0));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(a1, color.R, color.G, color.B), 0.52));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1.0));
            brush.Freeze();
            return brush;
        }

        private void OnAnimTick(object sender, EventArgs e)
        {
            DateTime now = DateTime.UtcNow;
            double dt = (now - lastTickUtc).TotalSeconds;
            lastTickUtc = now;
            if (dt <= 0 || dt > 0.5) dt = 0.033;
            phaseSec += dt;
            UpdatePositions(phaseSec);
        }

        private void UpdatePositions(double t)
        {
            double w = ActualWidth > 10 ? ActualWidth : 1060;
            double h = ActualHeight > 10 ? ActualHeight : 780;

            const double twoPi = Math.PI * 2.0;

            // 4 条不同周期的利萨如轨道 + 缓慢呼吸缩放
            double w1 = twoPi / 11.0;
            Blob1Move.X = w * (0.18 + 0.22 * Math.Sin(t * w1)) - 280;
            Blob1Move.Y = h * (0.20 + 0.18 * Math.Cos(t * w1 * 0.85)) - 280;
            double s1 = 1.0 + 0.08 * Math.Sin(t * w1 * 0.7);
            Blob1Scale.ScaleX = s1;
            Blob1Scale.ScaleY = s1 * 0.94;

            double w2 = twoPi / 14.0;
            Blob2Move.X = w * (0.78 + 0.18 * Math.Cos(t * w2 + 1.1)) - 250;
            Blob2Move.Y = h * (0.26 + 0.22 * Math.Sin(t * w2 * 0.78 + 0.4)) - 250;
            double s2 = 1.0 + 0.09 * Math.Cos(t * w2 * 0.65);
            Blob2Scale.ScaleX = s2 * 1.04;
            Blob2Scale.ScaleY = s2;

            double w3 = twoPi / 17.0;
            Blob3Move.X = w * (0.70 + 0.24 * Math.Sin(t * w3 + 2.3)) - 230;
            Blob3Move.Y = h * (0.78 + 0.18 * Math.Cos(t * w3 * 0.92 + 1.5)) - 230;
            double s3 = 1.0 + 0.08 * Math.Sin(t * w3 * 0.8 + 0.9);
            Blob3Scale.ScaleX = s3;
            Blob3Scale.ScaleY = s3 * 1.05;

            double w4 = twoPi / 21.0;
            Blob4Move.X = w * (0.24 + 0.24 * Math.Cos(t * w4 + 3.0)) - 210;
            Blob4Move.Y = h * (0.74 + 0.20 * Math.Sin(t * w4 * 0.75 + 2.2)) - 210;
            double s4 = 1.0 + 0.07 * Math.Cos(t * w4 * 0.9 + 1.2);
            Blob4Scale.ScaleX = s4 * 1.06;
            Blob4Scale.ScaleY = s4;
        }
    }
}
