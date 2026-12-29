using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using DesktopPet.Wpf;

namespace DesktopPet
{
    internal enum PomodoroPresetMode
    {
        Classic,
        Progressive,
        Campus45,
        Deep52,
        Custom
    }

    internal sealed class PomodoroStepConfig
    {
        public string Phase { get; set; } = "focus"; // "focus" | "short" | "long"
        public int Minutes { get; set; } = 25;

        public PomodoroStepConfig Clone()
        {
            return new PomodoroStepConfig { Phase = Phase, Minutes = Minutes };
        }
    }

    internal sealed class DesktopPetPreset
    {
        public string Name { get; set; } = "";
        public string SkinPath { get; set; } = "";
        public string LitematicPath { get; set; } = "";
        public string BeaconColor { get; set; } = "cyan";
        public string RedstoneLampMode { get; set; } = "wave";
        public string AiPersona { get; set; } = "";

        public DesktopPetPreset Clone() { return (DesktopPetPreset)MemberwiseClone(); }
    }

    internal sealed class MultiPetSlotConfig
    {
        public string SlotKey { get; set; } = "";
        public string SkinPath { get; set; } = "";
        public string PoseOverride { get; set; } = "follow"; // "follow" | McPetPose enum name

        public MultiPetSlotConfig Clone() { return (MultiPetSlotConfig)MemberwiseClone(); }
    }

    internal sealed class PetProfile
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string SkinPath { get; set; } = "";
        public int BedrockTextureIndex { get; set; }
        public double Left { get; set; } = double.NaN;
        public double Top { get; set; } = double.NaN;
        public string AiPersona { get; set; } = "";
        /// <summary>绑定女仆自动生成人设前的原人设；解除绑定时还原，手改人设后清空。</summary>
        public string AiPersonaBeforeMaid { get; set; } = "";
        /// <summary>当前 AiPersona 是否由女仆自动生成。用户在设置页手改或点预设后置 false，解除绑定时不再还原。</summary>
        public bool AiPersonaFromMaid { get; set; }
        public bool Visible { get; set; } = true;
        public bool McSceneEnabled { get; set; } = true;
        public string McLightingMode { get; set; } = "auto";
        public string McScenePreset { get; set; } = "litematic";
        public string McLitematicPath { get; set; } = "";
        public string McBeaconColor { get; set; } = "cyan";
        public string McRedstoneLampMode { get; set; } = "wave";
        public string PoseOverride { get; set; } = "follow";
        public string McSavePath { get; set; } = "";
        public string McMaidUuid { get; set; } = "";
        public string McMaidName { get; set; } = "";
        public List<MultiPetSlotConfig> MultiPetSlots { get; set; } = new List<MultiPetSlotConfig>();

        public PetProfile Clone()
        {
            var copy = (PetProfile)MemberwiseClone();
            copy.MultiPetSlots = MultiPetSlots != null ? MultiPetSlots.Select(s => s.Clone()).ToList() : new List<MultiPetSlotConfig>();
            return copy;
        }
    }

    internal sealed class DesktopPetConfig
    {
        public bool Enabled { get; set; }
        public string SkinPath { get; set; } = "";
        public int BedrockTextureIndex { get; set; }
        public double SizePx { get; set; } = 190;
        public int RenderResolution { get; set; } = 768;
        public double Opacity { get; set; } = 0.98;
        public double Left { get; set; } = double.NaN;
        public double Top { get; set; } = double.NaN;
        public bool ClickThrough { get; set; }
        public bool HideOnFullscreen { get; set; } = true;
        /// <summary>开机自启动（写 HKCU Run 项，启动时延迟 10 秒显形且不抢焦点）。默认关闭，不替用户决定。</summary>
        public bool AutoStart { get; set; }
        /// <summary>隐藏/恢复全部桌宠的全局热键：修饰键位（Alt=1 Ctrl=2 Shift=4 Win=8）+ 虚拟键码。默认 Ctrl+Alt+P。</summary>
        public int HotkeyMods { get; set; } = 0x0003;
        public int HotkeyKey { get; set; } = 0x50;
        /// <summary>关系系统总开关。关掉后摸头反应与台词回到无状态时的样子。</summary>
        public bool StateEnabled { get; set; } = true;
        public bool AudioReactive { get; set; } = true;
        public double AudioSensitivity { get; set; } = 1.25;
        public bool AlbumColorSync { get; set; } = false;
        public string UiThemePreset { get; set; } = "sakura_cream";
        public string UiAccentMode { get; set; } = "theme"; // "theme" | "system" | "#RRGGBB"
        public bool UiDynamicBackground { get; set; } = false;
        public string CloseActionMode { get; set; } = "ask"; // "ask" | "hide" | "exit"
        public bool AutoChorusDance { get; set; } = true;
        public bool McSceneEnabled { get; set; } = true;
        public string McLightingMode { get; set; } = "auto";
        public string McScenePreset { get; set; } = "litematic";
        public string McBlockTextureDir { get; set; } = "";
        public string McLitematicPath { get; set; } = "";
        public List<string> McLitematicLibrary { get; set; } = new List<string>();
        public string McBeaconColor { get; set; } = "cyan"; // "white" | "cyan" | "pink" | "purple" | "gold" | "green" | "rainbow"
        public string McRedstoneLampMode { get; set; } = "wave"; // "wave" | "meter" | "sparkle" | "off"
        public string AiPersona { get; set; } = "";
        public List<DesktopPetPreset> Presets { get; set; } = new List<DesktopPetPreset>();
        public string MultiPetSyncMode { get; set; } = "synced"; // "synced" (齐舞/完全同步) | "staggered" (轻微错峰)
        public List<MultiPetSlotConfig> MultiPetSlots { get; set; } = new List<MultiPetSlotConfig>();
        public string PoseOverride { get; set; } = "follow";
        public List<PetProfile> Pets { get; set; } = new List<PetProfile>();

        // 番茄钟设置
        public int FocusMinutes { get; set; } = 25;
        public int ShortBreakMinutes { get; set; } = 5;
        public int LongBreakMinutes { get; set; } = 15;
        public int LongBreakInterval { get; set; } = 4;
        public string FocusEndAction { get; set; } = "notify_only"; // "notify_only" | "play_sound"
        public string TargetSongInput { get; set; } = "";
        public string TargetSongLabel { get; set; } = "";

        // 多模式节奏预设
        public string PomodoroPreset { get; set; } = "classic"; // classic | progressive | campus45 | deep52 | custom
        public List<PomodoroStepConfig> CustomPomodoroSteps { get; set; } = new List<PomodoroStepConfig>();

        // 专注统计
        public string TodayDate { get; set; } = "";
        public int TodayCompletedPomodoros { get; set; }
        public int TotalCompletedPomodoros { get; set; }

        // 生活作息与随机事件
        public bool LifeScheduleEnabled { get; set; } = true;
        public string LifeEventFrequency { get; set; } = "low"; // low | mid | high
        public List<LifeBlockConfig> LifeBlocks { get; set; } = new List<LifeBlockConfig>();

        // 桌面《成书》信箱
        public bool DesktopLetterBoxEnabled { get; set; }

        internal DesktopPetConfig Clone()
        {
            var copy = (DesktopPetConfig)MemberwiseClone();
            copy.McLitematicLibrary = McLitematicLibrary != null ? new List<string>(McLitematicLibrary) : new List<string>();
            copy.Presets = Presets != null ? Presets.Select(p => p.Clone()).ToList() : new List<DesktopPetPreset>();
            copy.MultiPetSlots = MultiPetSlots != null ? MultiPetSlots.Select(s => s.Clone()).ToList() : new List<MultiPetSlotConfig>();
            copy.Pets = Pets != null ? Pets.Select(p => p.Clone()).ToList() : new List<PetProfile>();
            copy.CustomPomodoroSteps = CustomPomodoroSteps != null ? CustomPomodoroSteps.Select(s => s.Clone()).ToList() : new List<PomodoroStepConfig>();
            copy.LifeBlocks = LifeBlocks != null ? LifeBlocks.Select(b => b.Clone()).ToList() : new List<LifeBlockConfig>();
            return copy;
        }

        internal void Normalize()
        {
            SkinPath = DesktopPetStore.SanitizeMinecraftSkinPath(SkinPath);
            BedrockTextureIndex = Math.Max(0, BedrockTextureIndex);
            if (double.IsNaN(SizePx) || double.IsInfinity(SizePx)) SizePx = 190;
            SizePx = Math.Max(110, Math.Min(1000, SizePx));
            if (RenderResolution != 512 && RenderResolution != 768 &&
                RenderResolution != 1024 && RenderResolution != 1536 && RenderResolution != 2048)
                RenderResolution = 768;
            if (double.IsNaN(Opacity) || double.IsInfinity(Opacity)) Opacity = 0.98;
            Opacity = Math.Max(0.25, Math.Min(1.0, Opacity));
            if (double.IsNaN(AudioSensitivity) || double.IsInfinity(AudioSensitivity)) AudioSensitivity = 1.25;
            AudioSensitivity = Math.Max(0.3, Math.Min(3.0, AudioSensitivity));
            FocusMinutes = Math.Max(1, Math.Min(180, FocusMinutes));
            ShortBreakMinutes = Math.Max(1, Math.Min(60, ShortBreakMinutes));
            LongBreakMinutes = Math.Max(1, Math.Min(90, LongBreakMinutes));
            LongBreakInterval = Math.Max(2, Math.Min(10, LongBreakInterval));
            AlbumColorSync = false;
            TargetSongInput = (TargetSongInput ?? "").Trim();
            TargetSongLabel = (TargetSongLabel ?? "").Trim();
            if (string.Equals(FocusEndAction, "play_sound", StringComparison.OrdinalIgnoreCase))
            {
                FocusEndAction = "play_sound";
            }
            else if (string.Equals(FocusEndAction, "switch_after_song", StringComparison.OrdinalIgnoreCase) &&
                     !string.IsNullOrWhiteSpace(TargetSongInput) && File.Exists(TargetSongInput))
            {
                FocusEndAction = "play_sound";
            }
            else
            {
                FocusEndAction = "notify_only";
            }

            // 多模式节奏预设校验
            string preset = (PomodoroPreset ?? "classic").Trim().ToLowerInvariant();
            if (preset != "classic" && preset != "progressive" && preset != "campus45" &&
                preset != "deep52" && preset != "custom")
                preset = "classic";
            PomodoroPreset = preset;
            if (CustomPomodoroSteps == null) CustomPomodoroSteps = new List<PomodoroStepConfig>();
            var normalizedSteps = new List<PomodoroStepConfig>();
            foreach (var s in CustomPomodoroSteps)
            {
                if (s == null) continue;
                string ph = (s.Phase ?? "focus").Trim().ToLowerInvariant();
                if (ph != "focus" && ph != "short" && ph != "long") ph = "focus";
                normalizedSteps.Add(new PomodoroStepConfig
                {
                    Phase = ph,
                    Minutes = Math.Max(1, Math.Min(180, s.Minutes))
                });
            }
            if (normalizedSteps.Count == 0)
            {
                normalizedSteps.Add(new PomodoroStepConfig { Phase = "focus", Minutes = 25 });
                normalizedSteps.Add(new PomodoroStepConfig { Phase = "short", Minutes = 5 });
            }
            CustomPomodoroSteps = normalizedSteps;

            // 生活作息校验：时间归一到 0-1439，姿态非法回退 auto，空表补默认模板
            string freq = (LifeEventFrequency ?? "low").Trim().ToLowerInvariant();
            if (freq != "low" && freq != "mid" && freq != "high") freq = "low";
            LifeEventFrequency = freq;
            if (LifeBlocks == null) LifeBlocks = new List<LifeBlockConfig>();
            var normalizedBlocks = new List<LifeBlockConfig>();
            foreach (var b in LifeBlocks)
            {
                if (b == null) continue;
                int start = ((b.StartMinutes % 1440) + 1440) % 1440;
                int end = ((b.EndMinutes % 1440) + 1440) % 1440;
                if (start == end) continue;
                string pose = (b.Pose ?? "auto").Trim();
                if (string.Equals(pose, "auto", StringComparison.OrdinalIgnoreCase))
                {
                    pose = "auto";
                }
                else
                {
                    McPetPose parsed;
                    pose = Enum.TryParse(pose, true, out parsed) ? parsed.ToString() : "auto";
                }
                normalizedBlocks.Add(new LifeBlockConfig
                {
                    StartMinutes = start,
                    EndMinutes = end,
                    Activity = LifeActivities.Normalize(b.Activity),
                    Pose = pose
                });
            }
            if (normalizedBlocks.Count == 0) normalizedBlocks = LifeActivities.CreateDefaultSchedule();
            LifeBlocks = normalizedBlocks.OrderBy(b => b.StartMinutes).ToList();

            McScenePreset = "litematic";
            McBlockTextureDir = (McBlockTextureDir ?? "").Trim();
            bool validBlockSrc = !string.IsNullOrEmpty(McBlockTextureDir) &&
                (Directory.Exists(McBlockTextureDir) ||
                 (McBlockTextureDir.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && File.Exists(McBlockTextureDir)));
            if (!validBlockSrc)
            {
                string bundledSrc = BlockTextureAssetStore.FindBundledSource();
                if (!string.IsNullOrEmpty(bundledSrc))
                    McBlockTextureDir = bundledSrc;
            }
            McLitematicPath = (McLitematicPath ?? "").Trim();
            if (McLitematicLibrary == null) McLitematicLibrary = new List<string>();
            var dedup = new List<string>();
            foreach (var p in McLitematicLibrary)
            {
                string trimmed = (p ?? "").Trim();
                if (!string.IsNullOrEmpty(trimmed) && !dedup.Any(x => string.Equals(x, trimmed, StringComparison.OrdinalIgnoreCase)))
                    dedup.Add(trimmed);
            }
            if (dedup.Count == 0)
            {
                string bundledSchemDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "assets", "schematics");
                if (Directory.Exists(bundledSchemDir))
                {
                    foreach (var f in Directory.GetFiles(bundledSchemDir, "*.litematic"))
                        dedup.Add(f);
                }
            }
            if (string.IsNullOrEmpty(McLitematicPath) || !File.Exists(McLitematicPath))
            {
                string preferred = dedup.FirstOrDefault(x => string.Equals(Path.GetFileName(x), "67.litematic", StringComparison.OrdinalIgnoreCase))
                    ?? dedup.FirstOrDefault(File.Exists);
                if (!string.IsNullOrEmpty(preferred))
                    McLitematicPath = preferred;
            }
            if (!string.IsNullOrEmpty(McLitematicPath) && !dedup.Any(x => string.Equals(x, McLitematicPath, StringComparison.OrdinalIgnoreCase)))
                dedup.Insert(0, McLitematicPath);
            McLitematicLibrary = dedup;
            if (string.IsNullOrWhiteSpace(McBeaconColor)) McBeaconColor = "cyan";
            if (string.IsNullOrWhiteSpace(McRedstoneLampMode)) McRedstoneLampMode = "wave";
            UiThemePreset = ThemeEngine.NormalizePresetId(UiThemePreset);
            UiAccentMode = (UiAccentMode ?? "theme").Trim();
            if (string.IsNullOrEmpty(UiAccentMode) || string.Equals(UiAccentMode, "album", StringComparison.OrdinalIgnoreCase))
                UiAccentMode = "theme";
            string closeMode = (CloseActionMode ?? "ask").Trim().ToLowerInvariant();
            if (closeMode != "ask" && closeMode != "hide" && closeMode != "exit") closeMode = "ask";
            CloseActionMode = closeMode;
            AiPersona = (AiPersona ?? "").Trim();
            if (!string.Equals(MultiPetSyncMode, "staggered", StringComparison.OrdinalIgnoreCase))
                MultiPetSyncMode = "synced";
            else
                MultiPetSyncMode = "staggered";
            if (Presets == null) Presets = new List<DesktopPetPreset>();
            foreach (var p in Presets)
            {
                if (p == null) continue;
                p.SkinPath = DesktopPetStore.SanitizeMinecraftSkinPath(p.SkinPath);
            }
            if (Pets == null) Pets = new List<PetProfile>();
            var dedupPets = new List<PetProfile>();
            foreach (var pet in Pets)
            {
                if (pet == null) continue;
                string pid = string.IsNullOrWhiteSpace(pet.Id) ? Guid.NewGuid().ToString("N").Substring(0, 8) : pet.Id.Trim();
                if (dedupPets.Any(x => string.Equals(x.Id, pid, StringComparison.OrdinalIgnoreCase))) continue;

                string name = string.IsNullOrWhiteSpace(pet.Name) ? "" : pet.Name.Trim();
                if (string.IsNullOrWhiteSpace(name) ||
                    dedupPets.Exists(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)))
                {
                    int nameIndex = 1;
                    do
                    {
                        name = "桌宠 " + nameIndex++;
                    }
                    while (dedupPets.Exists(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)));
                }

                dedupPets.Add(new PetProfile
                {
                    Id = pid,
                    Name = name,
                    SkinPath = DesktopPetStore.SanitizeMinecraftSkinPath(pet.SkinPath),
                    BedrockTextureIndex = Math.Max(0, pet.BedrockTextureIndex),
                    Left = double.IsInfinity(pet.Left) ? double.NaN : pet.Left,
                    Top = double.IsInfinity(pet.Top) ? double.NaN : pet.Top,
                    AiPersona = pet.AiPersona ?? "",
                    AiPersonaBeforeMaid = pet.AiPersonaBeforeMaid ?? "",
                    AiPersonaFromMaid = pet.AiPersonaFromMaid,
                    Visible = pet.Visible,
                    McSceneEnabled = pet.McSceneEnabled,
                    McScenePreset = string.IsNullOrWhiteSpace(pet.McScenePreset) ? "litematic" : pet.McScenePreset,
                    McLitematicPath = pet.McLitematicPath ?? "",
                    McBeaconColor = string.IsNullOrWhiteSpace(pet.McBeaconColor) ? "cyan" : pet.McBeaconColor,
                    McRedstoneLampMode = string.IsNullOrWhiteSpace(pet.McRedstoneLampMode) ? "wave" : pet.McRedstoneLampMode,
                    PoseOverride = string.IsNullOrWhiteSpace(pet.PoseOverride) ? "follow" : pet.PoseOverride,
                    McSavePath = (pet.McSavePath ?? "").Trim(),
                    McMaidUuid = (pet.McMaidUuid ?? "").Trim(),
                    McMaidName = (pet.McMaidName ?? "").Trim(),
                    MultiPetSlots = NormalizeMultiPetSlots(pet.MultiPetSlots)
                });
            }
            if (dedupPets.Count == 0)
            {
                dedupPets.Add(new PetProfile
                {
                    Id = "pet_default",
                    Name = "桌宠 1",
                    SkinPath = SkinPath,
                    BedrockTextureIndex = BedrockTextureIndex,
                    Left = Left,
                    Top = Top,
                    AiPersona = AiPersona ?? "",
                    Visible = true,
                    McSceneEnabled = McSceneEnabled,
                    McScenePreset = McScenePreset ?? "litematic",
                    McLitematicPath = McLitematicPath ?? "",
                    McBeaconColor = McBeaconColor ?? "cyan",
                    McRedstoneLampMode = McRedstoneLampMode ?? "wave",
                    PoseOverride = "follow",
                    MultiPetSlots = NormalizeMultiPetSlots(MultiPetSlots)
                });
            }
            // 系统默认名称统一从 1 开始连续编号；用户自定义名称保持不变。
            var reservedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in dedupPets)
            {
                if (p != null && !IsAutoPetName(p.Name)) reservedNames.Add(p.Name);
            }
            int autoIndex = 1;
            foreach (var p in dedupPets)
            {
                if (p == null || !IsAutoPetName(p.Name)) continue;
                string candidate;
                do
                {
                    candidate = "桌宠 " + autoIndex++;
                }
                while (reservedNames.Contains(candidate));
                p.Name = candidate;
                reservedNames.Add(candidate);
            }

            Pets = dedupPets;
            MultiPetSlots = NormalizeMultiPetSlots(MultiPetSlots);

            string today = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (!string.Equals(TodayDate, today, StringComparison.Ordinal))
            {
                TodayDate = today;
                TodayCompletedPomodoros = 0;
            }
            if (TodayCompletedPomodoros < 0) TodayCompletedPomodoros = 0;
            if (TotalCompletedPomodoros < TodayCompletedPomodoros) TotalCompletedPomodoros = TodayCompletedPomodoros;
        }

        /// <summary>
        /// 统一清洗多桌宠槽位：剔除空槽位与空槽位键、按 SlotKey 去重、把非 Minecraft 皮肤的旧图片路径清空。
        /// 配置级槽位与每只桌宠各自的嵌套槽位共用此逻辑——旧版本可能在嵌套槽位里存过普通图片/差分路径，
        /// 之前只做 Clone 会导致升级后这些路径原样保留并被当作皮肤贴图使用。
        /// </summary>
        private static List<MultiPetSlotConfig> NormalizeMultiPetSlots(List<MultiPetSlotConfig> slots)
        {
            var result = new List<MultiPetSlotConfig>();
            if (slots == null) return result;
            foreach (var s in slots)
            {
                if (s == null || string.IsNullOrWhiteSpace(s.SlotKey)) continue;
                string slotKey = s.SlotKey.Trim();
                if (result.Any(x => string.Equals(x.SlotKey, slotKey, StringComparison.OrdinalIgnoreCase))) continue;
                result.Add(new MultiPetSlotConfig
                {
                    SlotKey = slotKey,
                    SkinPath = DesktopPetStore.SanitizeMinecraftSkinPath(s.SkinPath),
                    PoseOverride = string.IsNullOrWhiteSpace(s.PoseOverride) ? "follow" : s.PoseOverride.Trim()
                });
            }
            return result;
        }

        private static bool IsAutoPetName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            string trimmed = name.Trim();
            return string.Equals(trimmed, "主桌宠", StringComparison.OrdinalIgnoreCase) ||
                   Regex.IsMatch(trimmed, @"^桌宠\s+\d+$");
        }
    }

    internal static class DesktopPetStore
    {
        private static readonly object Sync = new object();

        internal static string ConfigFolder
        {
            get
            {
                string folderName = Program.DebugSandboxMode ? "DeskCraft_Debug" : "DeskCraft";
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), folderName);
            }
        }

        internal static string ConfigPath
        {
            get { return Path.Combine(ConfigFolder, "desktop-pet.json"); }
        }

        internal static string BackupConfigPath
        {
            get { return Path.Combine(ConfigFolder, "desktop-pet.json.bak"); }
        }

        internal static DesktopPetConfig Load()
        {
            lock (Sync)
            {
                DesktopPetConfig cfg = TryLoadFromFile(ConfigPath);
                if (cfg != null) return cfg;

                cfg = TryLoadFromFile(BackupConfigPath);
                if (cfg != null) return cfg;

                var fallback = new DesktopPetConfig();
                fallback.Normalize();
                return fallback;
            }
        }

        private static DesktopPetConfig TryLoadFromFile(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                string json = File.ReadAllText(path, Encoding.UTF8);
                var serializer = new JavaScriptSerializer();
                var dict = serializer.DeserializeObject(json) as Dictionary<string, object>;
                if (dict == null) return null;

                var cfg = new DesktopPetConfig();
                cfg.Enabled = ReadBool(dict, "Enabled", cfg.Enabled);
                cfg.SkinPath = ReadString(dict, "SkinPath", cfg.SkinPath);
                cfg.BedrockTextureIndex = ReadInt(dict, "BedrockTextureIndex", cfg.BedrockTextureIndex);
                cfg.SizePx = ReadDouble(dict, "SizePx", cfg.SizePx);
                cfg.RenderResolution = ReadInt(dict, "RenderResolution", cfg.RenderResolution);
                cfg.Opacity = ReadDouble(dict, "Opacity", cfg.Opacity);
                cfg.Left = ReadNullableDouble(dict, "Left");
                cfg.Top = ReadNullableDouble(dict, "Top");
                cfg.ClickThrough = ReadBool(dict, "ClickThrough", cfg.ClickThrough);
                cfg.HideOnFullscreen = ReadBool(dict, "HideOnFullscreen", cfg.HideOnFullscreen);
                cfg.AutoStart = ReadBool(dict, "AutoStart", cfg.AutoStart);
            cfg.HotkeyMods = ReadInt(dict, "HotkeyMods", cfg.HotkeyMods);
            cfg.HotkeyKey = ReadInt(dict, "HotkeyKey", cfg.HotkeyKey);
                cfg.StateEnabled = ReadBool(dict, "StateEnabled", cfg.StateEnabled);
                cfg.AudioReactive = ReadBool(dict, "AudioReactive", cfg.AudioReactive);
                cfg.AudioSensitivity = ReadDouble(dict, "AudioSensitivity", cfg.AudioSensitivity);
                cfg.AlbumColorSync = ReadBool(dict, "AlbumColorSync", cfg.AlbumColorSync);
                cfg.UiThemePreset = ReadString(dict, "UiThemePreset", cfg.UiThemePreset);
                cfg.UiAccentMode = ReadString(dict, "UiAccentMode", cfg.UiAccentMode);
                cfg.UiDynamicBackground = ReadBool(dict, "UiDynamicBackground", cfg.UiDynamicBackground);
                cfg.CloseActionMode = ReadString(dict, "CloseActionMode", cfg.CloseActionMode);
                cfg.AutoChorusDance = ReadBool(dict, "AutoChorusDance", cfg.AutoChorusDance);
                cfg.McSceneEnabled = ReadBool(dict, "McSceneEnabled", cfg.McSceneEnabled);
                cfg.McLightingMode = ReadString(dict, "McLightingMode", cfg.McLightingMode);
                cfg.McScenePreset = ReadString(dict, "McScenePreset", cfg.McScenePreset);
                cfg.McBlockTextureDir = ReadString(dict, "McBlockTextureDir", cfg.McBlockTextureDir);
                cfg.McLitematicPath = ReadString(dict, "McLitematicPath", cfg.McLitematicPath);
                cfg.McLitematicLibrary = ReadStringList(dict, "McLitematicLibrary");
                cfg.McBeaconColor = ReadString(dict, "McBeaconColor", cfg.McBeaconColor);
                cfg.McRedstoneLampMode = ReadString(dict, "McRedstoneLampMode", cfg.McRedstoneLampMode);
                cfg.AiPersona = ReadString(dict, "AiPersona", cfg.AiPersona);
                cfg.Presets = ReadPresets(dict, "Presets");
                cfg.MultiPetSyncMode = ReadString(dict, "MultiPetSyncMode", cfg.MultiPetSyncMode);
                cfg.MultiPetSlots = ReadMultiPetSlots(dict, "MultiPetSlots");
                cfg.Pets = ReadPets(dict, "Pets");
                cfg.FocusMinutes = ReadInt(dict, "FocusMinutes", cfg.FocusMinutes);
                cfg.ShortBreakMinutes = ReadInt(dict, "ShortBreakMinutes", cfg.ShortBreakMinutes);
                cfg.LongBreakMinutes = ReadInt(dict, "LongBreakMinutes", cfg.LongBreakMinutes);
                cfg.LongBreakInterval = ReadInt(dict, "LongBreakInterval", cfg.LongBreakInterval);
                cfg.FocusEndAction = ReadString(dict, "FocusEndAction", cfg.FocusEndAction);
                cfg.TargetSongInput = ReadString(dict, "TargetSongInput", cfg.TargetSongInput);
                cfg.TargetSongLabel = ReadString(dict, "TargetSongLabel", cfg.TargetSongLabel);
                cfg.PomodoroPreset = ReadString(dict, "PomodoroPreset", cfg.PomodoroPreset);
                cfg.CustomPomodoroSteps = ReadPomodoroSteps(dict, "CustomPomodoroSteps");
                cfg.TodayDate = ReadString(dict, "TodayDate", cfg.TodayDate);
                cfg.TodayCompletedPomodoros = ReadInt(dict, "TodayCompletedPomodoros", cfg.TodayCompletedPomodoros);
                cfg.TotalCompletedPomodoros = ReadInt(dict, "TotalCompletedPomodoros", cfg.TotalCompletedPomodoros);
                cfg.LifeScheduleEnabled = ReadBool(dict, "LifeScheduleEnabled", cfg.LifeScheduleEnabled);
                cfg.LifeEventFrequency = ReadString(dict, "LifeEventFrequency", cfg.LifeEventFrequency);
                cfg.LifeBlocks = ReadLifeBlocks(dict, "LifeBlocks");
                cfg.DesktopLetterBoxEnabled = ReadBool(dict, "DesktopLetterBoxEnabled", cfg.DesktopLetterBoxEnabled);
                cfg.Normalize();
                return cfg;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 无 BOM UTF-8 原子写入：先写同目录临时文件，再用 File.Replace（或首次 File.Move）替换目标文件，
        /// 避免强杀/断电造成 0 字节或半截 JSON。失败时清理临时文件并重抛异常供调用方记录日志。
        /// </summary>
        internal static void WriteAllTextAtomic(string path, string content, string backupPath = null)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmpPath = path + ".tmp." + Guid.NewGuid().ToString("N").Substring(0, 8);
            try
            {
                File.WriteAllText(tmpPath, content ?? "", new UTF8Encoding(false));
                if (File.Exists(path))
                {
                    File.Replace(tmpPath, path, backupPath, true);
                }
                else
                {
                    File.Move(tmpPath, path);
                }
            }
            catch
            {
                try
                {
                    if (File.Exists(tmpPath)) File.Delete(tmpPath);
                }
                catch { }
                throw;
            }
        }

        internal static string Save(DesktopPetConfig config)
        {
            if (config == null) return "配置为空。";
            lock (Sync)
            {
                try
                {
                    config.Normalize();
                    Directory.CreateDirectory(ConfigFolder);
                    var payload = new Dictionary<string, object>
                    {
                        { "Enabled", config.Enabled },
                        { "SkinPath", config.SkinPath },
                        { "BedrockTextureIndex", config.BedrockTextureIndex },
                        { "SizePx", Math.Round(config.SizePx, 1) },
                        { "RenderResolution", config.RenderResolution },
                        { "Opacity", Math.Round(config.Opacity, 3) },
                        { "Left", double.IsNaN(config.Left) || double.IsInfinity(config.Left) ? (object)null : Math.Round(config.Left, 1) },
                        { "Top", double.IsNaN(config.Top) || double.IsInfinity(config.Top) ? (object)null : Math.Round(config.Top, 1) },
                        { "ClickThrough", config.ClickThrough },
                        { "HideOnFullscreen", config.HideOnFullscreen },
                        { "AutoStart", config.AutoStart },
                { "HotkeyMods", config.HotkeyMods },
                { "HotkeyKey", config.HotkeyKey },
                        { "StateEnabled", config.StateEnabled },
                        { "AudioReactive", config.AudioReactive },
                        { "AudioSensitivity", Math.Round(config.AudioSensitivity, 2) },
                        { "AlbumColorSync", config.AlbumColorSync },
                        { "UiThemePreset", config.UiThemePreset ?? "sakura_cream" },
                        { "UiAccentMode", config.UiAccentMode ?? "theme" },
                        { "UiDynamicBackground", config.UiDynamicBackground },
                        { "CloseActionMode", config.CloseActionMode ?? "ask" },
                        { "AutoChorusDance", config.AutoChorusDance },
                        { "McSceneEnabled", config.McSceneEnabled },
                        { "McLightingMode", config.McLightingMode ?? "auto" },
                        { "McScenePreset", config.McScenePreset },
                        { "McBlockTextureDir", config.McBlockTextureDir },
                        { "McLitematicPath", config.McLitematicPath },
                        { "McLitematicLibrary", config.McLitematicLibrary ?? new List<string>() },
                        { "McBeaconColor", config.McBeaconColor },
                        { "McRedstoneLampMode", config.McRedstoneLampMode },
                        { "AiPersona", config.AiPersona },
                        { "Presets", (config.Presets ?? new List<DesktopPetPreset>()).Select(p => new Dictionary<string, object>
                            {
                                { "Name", p.Name ?? "" },
                                { "SkinPath", p.SkinPath ?? "" },
                                { "LitematicPath", p.LitematicPath ?? "" },
                                { "BeaconColor", p.BeaconColor ?? "cyan" },
                                { "RedstoneLampMode", p.RedstoneLampMode ?? "wave" },
                                { "AiPersona", p.AiPersona ?? "" }
                            }).ToList() },
                        { "MultiPetSyncMode", config.MultiPetSyncMode ?? "synced" },
                        { "MultiPetSlots", (config.MultiPetSlots ?? new List<MultiPetSlotConfig>()).Select(s => new Dictionary<string, object>
                            {
                                { "SlotKey", s.SlotKey ?? "" },
                                { "SkinPath", s.SkinPath ?? "" },
                                { "PoseOverride", s.PoseOverride ?? "follow" }
                            }).ToList() },
                        { "Pets", (config.Pets ?? new List<PetProfile>()).Select(p => new Dictionary<string, object>
                            {
                                { "Id", p.Id ?? "" },
                                { "Name", p.Name ?? "" },
                                { "SkinPath", p.SkinPath ?? "" },
                                { "BedrockTextureIndex", p.BedrockTextureIndex },
                                { "Left", double.IsNaN(p.Left) || double.IsInfinity(p.Left) ? (object)null : Math.Round(p.Left, 1) },
                                { "Top", double.IsNaN(p.Top) || double.IsInfinity(p.Top) ? (object)null : Math.Round(p.Top, 1) },
                                { "AiPersona", p.AiPersona ?? "" },
                                { "AiPersonaBeforeMaid", p.AiPersonaBeforeMaid ?? "" },
                                { "AiPersonaFromMaid", p.AiPersonaFromMaid },
                                { "Visible", p.Visible },
                                { "McSceneEnabled", p.McSceneEnabled },
                                { "McScenePreset", p.McScenePreset ?? "litematic" },
                                { "McLitematicPath", p.McLitematicPath ?? "" },
                                { "McBeaconColor", p.McBeaconColor ?? "cyan" },
                                { "McRedstoneLampMode", p.McRedstoneLampMode ?? "wave" },
                                { "PoseOverride", p.PoseOverride ?? "follow" },
                                { "McSavePath", p.McSavePath ?? "" },
                                { "McMaidUuid", p.McMaidUuid ?? "" },
                                { "McMaidName", p.McMaidName ?? "" },
                                { "MultiPetSlots", (p.MultiPetSlots ?? new List<MultiPetSlotConfig>()).Select(s => new Dictionary<string, object>
                                    {
                                        { "SlotKey", s.SlotKey ?? "" },
                                        { "SkinPath", s.SkinPath ?? "" },
                                        { "PoseOverride", s.PoseOverride ?? "follow" }
                                    }).ToList() }
                            }).ToList() },
                        { "FocusMinutes", config.FocusMinutes },
                        { "ShortBreakMinutes", config.ShortBreakMinutes },
                        { "LongBreakMinutes", config.LongBreakMinutes },
                        { "LongBreakInterval", config.LongBreakInterval },
                        { "FocusEndAction", config.FocusEndAction },
                        { "TargetSongInput", config.TargetSongInput },
                        { "TargetSongLabel", config.TargetSongLabel },
                        { "PomodoroPreset", config.PomodoroPreset },
                        { "CustomPomodoroSteps", (config.CustomPomodoroSteps ?? new List<PomodoroStepConfig>()).Select(s => new Dictionary<string, object>
                            {
                                { "Phase", s.Phase ?? "focus" },
                                { "Minutes", s.Minutes }
                            }).ToList() },
                        { "TodayDate", config.TodayDate },
                        { "TodayCompletedPomodoros", config.TodayCompletedPomodoros },
                        { "TotalCompletedPomodoros", config.TotalCompletedPomodoros },
                        { "LifeScheduleEnabled", config.LifeScheduleEnabled },
                        { "LifeEventFrequency", config.LifeEventFrequency ?? "low" },
                        { "DesktopLetterBoxEnabled", config.DesktopLetterBoxEnabled },
                        { "LifeBlocks", (config.LifeBlocks ?? new List<LifeBlockConfig>()).Select(b => new Dictionary<string, object>
                            {
                                { "StartMinutes", b.StartMinutes },
                                { "EndMinutes", b.EndMinutes },
                                { "Activity", b.Activity ?? LifeActivities.Study },
                                { "Pose", b.Pose ?? "auto" }
                            }).ToList() }
                    };
                    string json = new JavaScriptSerializer().Serialize(payload);
                    WriteAllTextAtomic(ConfigPath, json, BackupConfigPath);
                    return null;
                }
                catch (Exception ex)
                {
                    return ex.Message;
                }
            }
        }

        /// <summary>
        /// 校验并清理皮肤路径，仅保留有效的 Minecraft 皮肤 PNG（64×64 / 128×128 / 64×32 等 1:1 或 2:1 比例）。
        /// 旧版 Live2D 模型、普通图片或差分文件夹路径将被安全清空。
        /// </summary>
        internal static string SanitizeMinecraftSkinPath(string path)
        {
            string trimmed = (path ?? "").Trim();
            return IsValidMinecraftSkinPath(trimmed) ? trimmed : "";
        }

        internal static bool IsValidMinecraftSkinPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            string trimmed = path.Trim();
            if (BedrockModelLoader.IsBedrockModelFile(trimmed))
            {
                try { return File.Exists(trimmed) && new FileInfo(trimmed).Length > 16; }
                catch { return false; }
            }
            if (!trimmed.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) return false;
            if (!File.Exists(trimmed)) return false;

            try
            {
                using (var fs = new FileStream(trimmed, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (fs.Length < 24) return false;
                    byte[] header = new byte[24];
                    int read = 0;
                    while (read < 24)
                    {
                        int n = fs.Read(header, read, 24 - read);
                        if (n <= 0) return false;
                        read += n;
                    }
                    // PNG 魔数 + IHDR 块标识
                    if (header[0] != 0x89 || header[1] != 0x50 || header[2] != 0x4E || header[3] != 0x47 ||
                        header[4] != 0x0D || header[5] != 0x0A || header[6] != 0x1A || header[7] != 0x0A ||
                        header[12] != (byte)'I' || header[13] != (byte)'H' || header[14] != (byte)'D' || header[15] != (byte)'R')
                    {
                        return false;
                    }
                    int width = (header[16] << 24) | (header[17] << 16) | (header[18] << 8) | header[19];
                    int height = (header[20] << 24) | (header[21] << 16) | (header[22] << 8) | header[23];
                    if (width < 64 || height < 32) return false;
                    return width == height || width == height * 2;
                }
            }
            catch
            {
                return false;
            }
        }

        private static bool ReadBool(Dictionary<string, object> dict, string key, bool fallback)
        {
            object value;
            if (!dict.TryGetValue(key, out value) || value == null) return fallback;
            try { return Convert.ToBoolean(value, CultureInfo.InvariantCulture); } catch { return fallback; }
        }

        private static int ReadInt(Dictionary<string, object> dict, string key, int fallback)
        {
            object value;
            if (!dict.TryGetValue(key, out value) || value == null) return fallback;
            try { return Convert.ToInt32(value, CultureInfo.InvariantCulture); } catch { return fallback; }
        }

        private static double ReadDouble(Dictionary<string, object> dict, string key, double fallback)
        {
            object value;
            if (!dict.TryGetValue(key, out value) || value == null) return fallback;
            try { return Convert.ToDouble(value, CultureInfo.InvariantCulture); } catch { return fallback; }
        }

        private static double ReadNullableDouble(Dictionary<string, object> dict, string key)
        {
            object value;
            if (!dict.TryGetValue(key, out value) || value == null) return double.NaN;
            try { return Convert.ToDouble(value, CultureInfo.InvariantCulture); } catch { return double.NaN; }
        }

        private static List<DesktopPetPreset> ReadPresets(Dictionary<string, object> dict, string key)
        {
            var result = new List<DesktopPetPreset>();
            object value;
            if (!dict.TryGetValue(key, out value) || value == null) return result;
            var arr = value as object[];
            if (arr != null)
            {
                foreach (var item in arr)
                {
                    var d = item as Dictionary<string, object>;
                    if (d == null) continue;
                    string name = ReadString(d, "Name", "").Trim();
                    if (string.IsNullOrEmpty(name)) continue;
                    result.Add(new DesktopPetPreset
                    {
                        Name = name,
                        SkinPath = ReadString(d, "SkinPath", ""),
                        LitematicPath = ReadString(d, "LitematicPath", ""),
                        BeaconColor = ReadString(d, "BeaconColor", "cyan"),
                        RedstoneLampMode = ReadString(d, "RedstoneLampMode", "wave"),
                        AiPersona = ReadString(d, "AiPersona", "")
                    });
                }
            }
            return result;
        }

        private static List<PomodoroStepConfig> ReadPomodoroSteps(Dictionary<string, object> dict, string key)
        {
            var result = new List<PomodoroStepConfig>();
            object value;
            if (!dict.TryGetValue(key, out value) || value == null) return result;
            var arr = value as object[];
            if (arr == null) return result;
            foreach (var item in arr)
            {
                var d = item as Dictionary<string, object>;
                if (d == null) continue;
                result.Add(new PomodoroStepConfig
                {
                    Phase = ReadString(d, "Phase", "focus"),
                    Minutes = ReadInt(d, "Minutes", 25)
                });
            }
            return result;
        }

        private static List<LifeBlockConfig> ReadLifeBlocks(Dictionary<string, object> dict, string key)
        {
            var result = new List<LifeBlockConfig>();
            object value;
            if (!dict.TryGetValue(key, out value) || value == null) return result;
            var arr = value as object[];
            if (arr == null) return result;
            foreach (var item in arr)
            {
                var d = item as Dictionary<string, object>;
                if (d == null) continue;
                result.Add(new LifeBlockConfig
                {
                    StartMinutes = ReadInt(d, "StartMinutes", 0),
                    EndMinutes = ReadInt(d, "EndMinutes", 0),
                    Activity = ReadString(d, "Activity", LifeActivities.Study),
                    Pose = ReadString(d, "Pose", "auto")
                });
            }
            return result;
        }

        private static List<PetProfile> ReadPets(Dictionary<string, object> dict, string key)
        {
            var result = new List<PetProfile>();
            object value;
            if (!dict.TryGetValue(key, out value) || value == null) return result;
            var arr = value as object[];
            if (arr == null) return result;
            foreach (var item in arr)
            {
                var d = item as Dictionary<string, object>;
                if (d == null) continue;
                string pid = ReadString(d, "Id", "");
                if (string.IsNullOrWhiteSpace(pid)) pid = Guid.NewGuid().ToString("N").Substring(0, 8);
                result.Add(new PetProfile
                {
                    Id = pid,
                    Name = ReadString(d, "Name", ""),
                    SkinPath = ReadString(d, "SkinPath", ""),
                    BedrockTextureIndex = ReadInt(d, "BedrockTextureIndex", 0),
                    Left = ReadDouble(d, "Left", double.NaN),
                    Top = ReadDouble(d, "Top", double.NaN),
                    AiPersona = ReadString(d, "AiPersona", ""),
                    AiPersonaBeforeMaid = ReadString(d, "AiPersonaBeforeMaid", ""),
                    AiPersonaFromMaid = ReadBool(d, "AiPersonaFromMaid", false),
                    Visible = ReadBool(d, "Visible", true),
                    McSceneEnabled = ReadBool(d, "McSceneEnabled", true),
                    McScenePreset = ReadString(d, "McScenePreset", "litematic"),
                    McLitematicPath = ReadString(d, "McLitematicPath", ""),
                    McBeaconColor = ReadString(d, "McBeaconColor", "cyan"),
                    McRedstoneLampMode = ReadString(d, "McRedstoneLampMode", "wave"),
                    PoseOverride = ReadString(d, "PoseOverride", "follow"),
                    McSavePath = ReadString(d, "McSavePath", ""),
                    McMaidUuid = ReadString(d, "McMaidUuid", ""),
                    McMaidName = ReadString(d, "McMaidName", ""),
                    MultiPetSlots = ReadMultiPetSlots(d, "MultiPetSlots")
                });
            }
            return result;
        }

        private static List<MultiPetSlotConfig> ReadMultiPetSlots(Dictionary<string, object> dict, string key)
        {
            var result = new List<MultiPetSlotConfig>();
            object value;
            if (!dict.TryGetValue(key, out value) || value == null) return result;
            var arr = value as object[];
            if (arr != null)
            {
                foreach (var item in arr)
                {
                    var d = item as Dictionary<string, object>;
                    if (d == null) continue;
                    string sk = ReadString(d, "SlotKey", "").Trim();
                    if (string.IsNullOrEmpty(sk)) continue;
                    result.Add(new MultiPetSlotConfig
                    {
                        SlotKey = sk,
                        SkinPath = ReadString(d, "SkinPath", ""),
                        PoseOverride = ReadString(d, "PoseOverride", "follow")
                    });
                }
            }
            return result;
        }

        private static List<string> ReadStringList(Dictionary<string, object> dict, string key)
        {
            var result = new List<string>();
            object value;
            if (!dict.TryGetValue(key, out value) || value == null) return result;
            var arr = value as object[];
            if (arr != null)
            {
                foreach (var item in arr)
                {
                    string s = Convert.ToString(item, CultureInfo.InvariantCulture);
                    if (!string.IsNullOrWhiteSpace(s)) result.Add(s.Trim());
                }
            }
            return result;
        }

        private static string ReadString(Dictionary<string, object> dict, string key, string fallback)
        {
            object value;
            if (!dict.TryGetValue(key, out value) || value == null) return fallback;
            return Convert.ToString(value, CultureInfo.InvariantCulture) ?? fallback;
        }
    }
}
