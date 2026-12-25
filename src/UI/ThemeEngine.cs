using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using ModernWpf;

namespace DesktopPet.Wpf
{
    /// <summary>单个清新插画风主题预设的完整色板定义。</summary>
    internal sealed class UiThemePresetInfo
    {
        public string Id { get; set; }
        public string DisplayName { get; set; }
        public string Emoji { get; set; }
        public bool IsDark { get; set; }

        public Color PageStart { get; set; }
        public Color PageMid { get; set; }
        public Color PageEnd { get; set; }

        public Color SidebarBg { get; set; }
        public Color SidebarBorder { get; set; }

        public Color CardBg { get; set; }
        public Color CardBorder { get; set; }
        public Color SubCardBg { get; set; }
        public Color SubCardBorder { get; set; }

        public Color HeroStart { get; set; }
        public Color HeroMid { get; set; }
        public Color HeroEnd { get; set; }

        public Color TextPrimary { get; set; }
        public Color TextSecondary { get; set; }
        public Color TextMuted { get; set; }

        public Color DefaultAccent { get; set; }

        public Color InputBg { get; set; }
        public Color InputHoverBg { get; set; }
        public Color InputFocusBg { get; set; }

        public Color FloatingBg { get; set; }
        public double FloatingShadowOpacity { get; set; }

        public Color QmRootBg { get; set; }
        public Color QmRootBorder { get; set; }
        public Color QmTileBg { get; set; }
        public Color QmTileHoverBg { get; set; }
        public Color CardShadowColor { get; set; }
        public double CardShadowOpacity { get; set; }

        public Color LiquidBlob1 { get; set; }
        public Color LiquidBlob2 { get; set; }
        public Color LiquidBlob3 { get; set; }
        public Color LiquidOverlayColor { get; set; }
    }

    /// <summary>统一主题引擎：管理 5 套清新柔和插画风预设（3 浅 + 2 深）与强调色联动派生。</summary>
    internal static class ThemeEngine
    {
        internal const string DefaultPresetId = "sakura_cream";
        internal const string DefaultLightPresetId = "sakura_cream";
        internal const string DefaultDarkPresetId = "starry_lavender";

        internal static event Action ThemeChanged;

        internal static readonly IReadOnlyList<UiThemePresetInfo> Presets = new List<UiThemePresetInfo>
        {
            new UiThemePresetInfo
            {
                Id = "sakura_cream",
                DisplayName = "樱雪奶霜",
                Emoji = "🌸",
                IsDark = false,
                PageStart = Hex("#FFF4F8"),
                PageMid = Hex("#FDF8F3"),
                PageEnd = Hex("#FFF9F6"),
                SidebarBg = Hex("#EBFFFAFC"),
                SidebarBorder = Hex("#F0DCE4"),
                CardBg = Hex("#FFFFFF"),
                CardBorder = Hex("#F0DDE5"),
                SubCardBg = Hex("#FDF5F8"),
                SubCardBorder = Hex("#F3E3EA"),
                HeroStart = Hex("#FFEFF5"),
                HeroMid = Hex("#FFFFFF"),
                HeroEnd = Hex("#FFF3EA"),
                TextPrimary = Hex("#2E2228"),
                TextSecondary = Hex("#7B6670"),
                TextMuted = Hex("#9A848F"),
                DefaultAccent = Hex("#E86F8C"),
                InputBg = Hex("#FFF9FB"),
                InputHoverBg = Hex("#FFFFFF"),
                InputFocusBg = Hex("#FFFFFF"),
                FloatingBg = Hex("#F2FFFBFD"),
                FloatingShadowOpacity = 0.18,
                QmRootBg = Hex("#F5FFFCFD"),
                QmRootBorder = Hex("#EED9E2"),
                QmTileBg = Hex("#FDF3F7"),
                QmTileHoverBg = Hex("#FFFFFF"),
                CardShadowColor = Hex("#D87C98"),
                CardShadowOpacity = 0.10,
                LiquidBlob1 = Hex("#FFB3C9"),
                LiquidBlob2 = Hex("#FFD2B8"),
                LiquidBlob3 = Hex("#DEC4FF"),
                LiquidOverlayColor = Hex("#B0FFF7FA")
            },
            new UiThemePresetInfo
            {
                Id = "mint_sky",
                DisplayName = "薄荷晴空",
                Emoji = "🌿",
                IsDark = false,
                PageStart = Hex("#EFFAF7"),
                PageMid = Hex("#F2F9FE"),
                PageEnd = Hex("#F6FCF9"),
                SidebarBg = Hex("#EBF7FDFC"),
                SidebarBorder = Hex("#D4EAE5"),
                CardBg = Hex("#FFFFFF"),
                CardBorder = Hex("#D6ECE8"),
                SubCardBg = Hex("#F1FAF8"),
                SubCardBorder = Hex("#DCEEEB"),
                HeroStart = Hex("#E6F8F4"),
                HeroMid = Hex("#FFFFFF"),
                HeroEnd = Hex("#E9F4FD"),
                TextPrimary = Hex("#1C2E2C"),
                TextSecondary = Hex("#5A7471"),
                TextMuted = Hex("#7C9693"),
                DefaultAccent = Hex("#2AA89B"),
                InputBg = Hex("#F7FCFB"),
                InputHoverBg = Hex("#FFFFFF"),
                InputFocusBg = Hex("#FFFFFF"),
                FloatingBg = Hex("#F2FAFEFD"),
                FloatingShadowOpacity = 0.18,
                QmRootBg = Hex("#F5FAFEFD"),
                QmRootBorder = Hex("#CFE7E2"),
                QmTileBg = Hex("#ECF8F5"),
                QmTileHoverBg = Hex("#FFFFFF"),
                CardShadowColor = Hex("#2AA89B"),
                CardShadowOpacity = 0.10,
                LiquidBlob1 = Hex("#8BE8DC"),
                LiquidBlob2 = Hex("#A8D8FF"),
                LiquidBlob3 = Hex("#B7F0C4"),
                LiquidOverlayColor = Hex("#B0F4FCFA")
            },
            new UiThemePresetInfo
            {
                Id = "azure_breeze",
                DisplayName = "晴蓝海风",
                Emoji = "☁️",
                IsDark = false,
                PageStart = Hex("#ECF5FF"),
                PageMid = Hex("#F2F8FF"),
                PageEnd = Hex("#F7FBFF"),
                SidebarBg = Hex("#EBF5FAFF"),
                SidebarBorder = Hex("#CFE2FA"),
                CardBg = Hex("#FFFFFF"),
                CardBorder = Hex("#D2E4FB"),
                SubCardBg = Hex("#F0F6FE"),
                SubCardBorder = Hex("#DCEBFC"),
                HeroStart = Hex("#E4F1FF"),
                HeroMid = Hex("#FFFFFF"),
                HeroEnd = Hex("#EAF5FF"),
                TextPrimary = Hex("#1B2A3E"),
                TextSecondary = Hex("#5A6F8A"),
                TextMuted = Hex("#7F95B0"),
                DefaultAccent = Hex("#3B8CE8"),
                InputBg = Hex("#F7FBFF"),
                InputHoverBg = Hex("#FFFFFF"),
                InputFocusBg = Hex("#FFFFFF"),
                FloatingBg = Hex("#F2F8FBFF"),
                FloatingShadowOpacity = 0.18,
                QmRootBg = Hex("#F5F8FBFF"),
                QmRootBorder = Hex("#C9DFF8"),
                QmTileBg = Hex("#EDF5FE"),
                QmTileHoverBg = Hex("#FFFFFF"),
                CardShadowColor = Hex("#3B8CE8"),
                CardShadowOpacity = 0.11,
                LiquidBlob1 = Hex("#8AC8FF"),
                LiquidBlob2 = Hex("#9AE6F5"),
                LiquidBlob3 = Hex("#C6C4FF"),
                LiquidOverlayColor = Hex("#B0F2F8FF")
            },
            new UiThemePresetInfo
            {
                Id = "starry_lavender",
                DisplayName = "星夜薰衣草",
                Emoji = "🌌",
                IsDark = true,
                PageStart = Hex("#161526"),
                PageMid = Hex("#1E1B34"),
                PageEnd = Hex("#18172A"),
                SidebarBg = Hex("#EB1C1930"),
                SidebarBorder = Hex("#332E54"),
                CardBg = Hex("#23203B"),
                CardBorder = Hex("#3A3460"),
                SubCardBg = Hex("#1B1830"),
                SubCardBorder = Hex("#302B50"),
                HeroStart = Hex("#2E2754"),
                HeroMid = Hex("#23203B"),
                HeroEnd = Hex("#2B2248"),
                TextPrimary = Hex("#F3EFFC"),
                TextSecondary = Hex("#B0A8D1"),
                TextMuted = Hex("#8C84B2"),
                DefaultAccent = Hex("#A58BFF"),
                InputBg = Hex("#1A172E"),
                InputHoverBg = Hex("#282445"),
                InputFocusBg = Hex("#151326"),
                FloatingBg = Hex("#F01E1B32"),
                FloatingShadowOpacity = 0.42,
                QmRootBg = Hex("#F51F1C35"),
                QmRootBorder = Hex("#403A6B"),
                QmTileBg = Hex("#2B2748"),
                QmTileHoverBg = Hex("#363159"),
                CardShadowColor = Hex("#060510"),
                CardShadowOpacity = 0.36,
                LiquidBlob1 = Hex("#6D4CE6"),
                LiquidBlob2 = Hex("#3869D4"),
                LiquidBlob3 = Hex("#B057B8"),
                LiquidOverlayColor = Hex("#AA171528")
            },
            new UiThemePresetInfo
            {
                Id = "twilight_moss",
                DisplayName = "暮林萤火",
                Emoji = "🌲",
                IsDark = true,
                PageStart = Hex("#131D1B"),
                PageMid = Hex("#192824"),
                PageEnd = Hex("#14211E"),
                SidebarBg = Hex("#EB162320"),
                SidebarBorder = Hex("#2D463F"),
                CardBg = Hex("#1D2E2A"),
                CardBorder = Hex("#324D45"),
                SubCardBg = Hex("#162320"),
                SubCardBorder = Hex("#2A413B"),
                HeroStart = Hex("#203A33"),
                HeroMid = Hex("#1D2E2A"),
                HeroEnd = Hex("#25382C"),
                TextPrimary = Hex("#EAF6F2"),
                TextSecondary = Hex("#9CBAB0"),
                TextMuted = Hex("#799B90"),
                DefaultAccent = Hex("#42D3AA"),
                InputBg = Hex("#15221F"),
                InputHoverBg = Hex("#223631"),
                InputFocusBg = Hex("#111C19"),
                FloatingBg = Hex("#F0182622"),
                FloatingShadowOpacity = 0.42,
                QmRootBg = Hex("#F5192824"),
                QmRootBorder = Hex("#37554C"),
                QmTileBg = Hex("#243934"),
                QmTileHoverBg = Hex("#2E4842"),
                CardShadowColor = Hex("#040C0A"),
                CardShadowOpacity = 0.36,
                LiquidBlob1 = Hex("#26B38E"),
                LiquidBlob2 = Hex("#1D7A72"),
                LiquidBlob3 = Hex("#C4A54B"),
                LiquidOverlayColor = Hex("#AA141E1C")
            }
        };

        internal static UiThemePresetInfo CurrentPreset { get; private set; } = Presets[0];
        internal static Color CurrentEffectiveAccent { get; private set; } = Presets[0].DefaultAccent;
        internal static bool IsDynamicBackgroundEnabled { get; private set; }

        internal static string NormalizePresetId(string presetId)
        {
            if (string.IsNullOrWhiteSpace(presetId)) return DefaultPresetId;
            string trimmed = presetId.Trim();
            return Presets.Any(p => string.Equals(p.Id, trimmed, StringComparison.OrdinalIgnoreCase))
                ? Presets.First(p => string.Equals(p.Id, trimmed, StringComparison.OrdinalIgnoreCase)).Id
                : DefaultPresetId;
        }

        internal static UiThemePresetInfo GetPreset(string presetId)
        {
            string normalized = NormalizePresetId(presetId);
            return Presets.First(p => string.Equals(p.Id, normalized, StringComparison.OrdinalIgnoreCase));
        }

        internal static Color ResolveEffectiveAccent(UiThemePresetInfo preset, string accentMode)
        {
            string mode = (accentMode ?? "theme").Trim();
            if (string.Equals(mode, "system", StringComparison.OrdinalIgnoreCase))
            {
                return ThemeManager.Current.ActualAccentColor;
            }
            if (mode.StartsWith("#", StringComparison.Ordinal) && TryParseHex(mode, out Color parsed))
            {
                return parsed;
            }
            return preset.DefaultAccent;
        }

        internal static Color Apply(ResourceDictionary resources, string presetId, string accentMode, bool dynamicBackground = false)
        {
            var preset = GetPreset(presetId);
            CurrentPreset = preset;
            IsDynamicBackgroundEnabled = dynamicBackground;

            // 先同步 ModernWpf 明暗主题，再设置强调色
            ApplicationTheme targetAppTheme = preset.IsDark ? ApplicationTheme.Dark : ApplicationTheme.Light;
            if (ThemeManager.Current.ApplicationTheme != targetAppTheme)
            {
                ThemeManager.Current.ApplicationTheme = targetAppTheme;
            }

            string mode = (accentMode ?? "theme").Trim();
            Color effAccent;
            if (string.Equals(mode, "system", StringComparison.OrdinalIgnoreCase))
            {
                ThemeManager.Current.AccentColor = null;
                effAccent = ThemeManager.Current.ActualAccentColor;
            }
            else if (mode.StartsWith("#", StringComparison.Ordinal) && TryParseHex(mode, out Color customColor))
            {
                ThemeManager.Current.AccentColor = customColor;
                effAccent = customColor;
            }
            else
            {
                ThemeManager.Current.AccentColor = preset.DefaultAccent;
                effAccent = preset.DefaultAccent;
            }

            CurrentEffectiveAccent = effAccent;

            if (resources != null)
            {
                ApplyBrushesToResources(resources, preset, effAccent, dynamicBackground);
            }

            ThemeChanged?.Invoke();
            return effAccent;
        }

        private static void ApplyBrushesToResources(ResourceDictionary resources, UiThemePresetInfo p, Color effAccent, bool dynamicBackground)
        {
            Color WithAlpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);

            resources["PetWindowBackgroundBrush"] = CreateLinearBrush(p.PageStart, p.PageMid, p.PageEnd, 0.52);
            if (dynamicBackground)
            {
                byte sideA = p.IsDark ? (byte)0xC8 : (byte)0xCC;
                byte cardA = p.IsDark ? (byte)0xD8 : (byte)0xE0;
                byte subA = p.IsDark ? (byte)0xCC : (byte)0xD2;
                byte heroA = p.IsDark ? (byte)0xDC : (byte)0xDE;

                resources["PetSidebarBackgroundBrush"] = FreezeBrush(WithAlpha(p.SidebarBg, sideA));
                resources["PetGlassCardBrush"] = FreezeBrush(WithAlpha(p.CardBg, cardA));
                resources["PetSubCardBrush"] = FreezeBrush(WithAlpha(p.SubCardBg, subA));
                resources["PetHeroBackgroundBrush"] = CreateLinearBrush(
                    WithAlpha(p.HeroStart, heroA),
                    WithAlpha(p.HeroMid, heroA),
                    WithAlpha(p.HeroEnd, heroA),
                    0.56);
            }
            else
            {
                resources["PetSidebarBackgroundBrush"] = FreezeBrush(p.SidebarBg);
                resources["PetGlassCardBrush"] = FreezeBrush(p.CardBg);
                resources["PetSubCardBrush"] = FreezeBrush(p.SubCardBg);
                resources["PetHeroBackgroundBrush"] = CreateLinearBrush(p.HeroStart, p.HeroMid, p.HeroEnd, 0.56);
            }
            resources["PetSidebarBorderBrush"] = FreezeBrush(p.SidebarBorder);
            resources["PetGlassCardBorderBrush"] = FreezeBrush(p.CardBorder);
            resources["PetSubCardBorderBrush"] = FreezeBrush(p.SubCardBorder);

            var glowBrush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1)
            };
            if (p.IsDark)
            {
                glowBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF), 0.0));
                glowBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0x06, 0xFF, 0xFF, 0xFF), 0.24));
                glowBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.50));
            }
            else
            {
                glowBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0xD8, 0xFF, 0xFF, 0xFF), 0.0));
                glowBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF), 0.20));
                glowBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.45));
            }
            glowBrush.Freeze();
            resources["PetGlassCardGlowBrush"] = glowBrush;

            byte orbAlpha = p.IsDark ? (byte)0x38 : (byte)0x26;
            var orbBrush = new RadialGradientBrush
            {
                Center = new Point(0.5, 0.5),
                GradientOrigin = new Point(0.5, 0.5),
                RadiusX = 0.5,
                RadiusY = 0.5
            };
            orbBrush.GradientStops.Add(new GradientStop(Color.FromArgb(orbAlpha, effAccent.R, effAccent.G, effAccent.B), 0.0));
            orbBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, effAccent.R, effAccent.G, effAccent.B), 1.0));
            orbBrush.Freeze();
            resources["PetHeroOrbBrush"] = orbBrush;

            resources["PetCardShadowColor"] = p.CardShadowColor;
            resources["PetCardShadowOpacity"] = p.CardShadowOpacity;

            resources["PetTextPrimaryBrush"] = FreezeBrush(p.TextPrimary);
            resources["PetTextSecondaryBrush"] = FreezeBrush(p.TextSecondary);
            resources["PetTextMutedBrush"] = FreezeBrush(p.TextMuted);

            Color accentSoft = p.IsDark
                ? Color.FromArgb(0x33, effAccent.R, effAccent.G, effAccent.B)
                : MixColor(effAccent, Colors.White, 0.14);
            Color accentBorder = Color.FromArgb(p.IsDark ? (byte)0x70 : (byte)0x5C, effAccent.R, effAccent.G, effAccent.B);
            Color onAccentSoft = p.IsDark
                ? MixColor(effAccent, Colors.White, 0.42)
                : MixColor(effAccent, Color.FromRgb(0x1E, 0x1A, 0x1D), 0.62);
            Color onAccent = GetOnAccentColor(effAccent);

            resources["PetAccentBrush"] = FreezeBrush(effAccent);
            resources["PetAccentSoftBrush"] = FreezeBrush(accentSoft);
            resources["PetAccentBorderBrush"] = FreezeBrush(accentBorder);
            resources["PetOnAccentSoftBrush"] = FreezeBrush(onAccentSoft);
            resources["PetOnAccentBrush"] = FreezeBrush(onAccent);

            resources["AccentButtonForeground"] = FreezeBrush(onAccent);
            resources["AccentButtonForegroundPointerOver"] = FreezeBrush(onAccent);
            resources["AccentButtonForegroundPressed"] = FreezeBrush(onAccent);

            // 桌宠悬浮气泡 / 番茄胶囊 / AI聊天栏
            resources["PetFloatingBackgroundBrush"] = FreezeBrush(p.FloatingBg);
            resources["PetFloatingBorderBrush"] = FreezeBrush(Color.FromArgb(p.IsDark ? (byte)0x84 : (byte)0x74, effAccent.R, effAccent.G, effAccent.B));
            resources["PetFloatingTextPrimaryBrush"] = FreezeBrush(p.TextPrimary);
            resources["PetFloatingTextSecondaryBrush"] = FreezeBrush(p.TextSecondary);

            // 输入框与下拉框底色同步
            resources["TextControlBackground"] = FreezeBrush(p.InputBg);
            resources["TextControlBackgroundPointerOver"] = FreezeBrush(p.InputHoverBg);
            resources["TextControlBackgroundFocused"] = FreezeBrush(p.InputFocusBg);
            resources["ComboBoxBackground"] = FreezeBrush(p.InputBg);
            resources["ComboBoxBackgroundPointerOver"] = FreezeBrush(p.InputHoverBg);
            resources["ComboBoxBackgroundPressed"] = FreezeBrush(p.SubCardBg);
        }

        private static LinearGradientBrush CreateLinearBrush(Color start, Color mid, Color end, double midOffset)
        {
            var brush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 1)
            };
            brush.GradientStops.Add(new GradientStop(start, 0.0));
            brush.GradientStops.Add(new GradientStop(mid, midOffset));
            brush.GradientStops.Add(new GradientStop(end, 1.0));
            brush.Freeze();
            return brush;
        }

        private static SolidColorBrush FreezeBrush(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        internal static Color MixColor(Color a, Color b, double ratioA)
        {
            double ratioB = 1.0 - ratioA;
            byte Clamp(double v) => (byte)Math.Max(0, Math.Min(255, Math.Round(v)));
            return Color.FromRgb(
                Clamp(a.R * ratioA + b.R * ratioB),
                Clamp(a.G * ratioA + b.G * ratioB),
                Clamp(a.B * ratioA + b.B * ratioB));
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

        private static Color GetOnAccentColor(Color acc)
        {
            double lum = RelativeLuminance(acc);
            double onBlack = (lum + 0.05) / 0.05;
            double onWhite = 1.05 / (lum + 0.05);
            return onBlack >= onWhite ? Color.FromRgb(0x1A, 0x19, 0x17) : Color.FromRgb(0xFF, 0xFF, 0xFF);
        }

        internal static bool TryParseHex(string text, out Color color)
        {
            color = default(Color);
            if (string.IsNullOrWhiteSpace(text)) return false;
            string s = text.Trim();
            if (s.StartsWith("#", StringComparison.Ordinal)) s = s.Substring(1);
            if (s.Length == 3)
            {
                s = new string(new[] { s[0], s[0], s[1], s[1], s[2], s[2] });
            }
            if (s.Length == 6)
            {
                if (!int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb)) return false;
                color = Color.FromRgb((byte)((rgb >> 16) & 0xFF), (byte)((rgb >> 8) & 0xFF), (byte)(rgb & 0xFF));
                return true;
            }
            if (s.Length == 8)
            {
                if (!uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint argb)) return false;
                color = Color.FromArgb(
                    (byte)((argb >> 24) & 0xFF),
                    (byte)((argb >> 16) & 0xFF),
                    (byte)((argb >> 8) & 0xFF),
                    (byte)(argb & 0xFF));
                return true;
            }
            return false;
        }

        private static Color Hex(string hex)
        {
            return TryParseHex(hex, out Color c) ? c : Colors.Transparent;
        }
    }
}
