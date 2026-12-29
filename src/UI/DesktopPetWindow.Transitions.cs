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
        private DispatcherTimer entranceTimer;
        private DispatcherTimer walkMergeTimer;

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
