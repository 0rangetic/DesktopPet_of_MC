using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Threading;
using DesktopPet.Wpf;

namespace DesktopPet
{
    /// <summary>
    /// 作息活动类型：决定默认姿态与是否允许开口。
    /// </summary>
    internal static class LifeActivities
    {
        public const string Sleep = "sleep";
        public const string Wake = "wake";
        public const string Study = "study";
        public const string Meal = "meal";
        public const string Relax = "relax";
        public const string Play = "play";
        public const string Late = "late";

        public static readonly Tuple<string, string>[] Options =
        {
            Tuple.Create(Sleep, "睡觉"),
            Tuple.Create(Wake, "起床"),
            Tuple.Create(Study, "学习"),
            Tuple.Create(Meal, "吃饭"),
            Tuple.Create(Relax, "放松"),
            Tuple.Create(Play, "玩耍"),
            Tuple.Create(Late, "犯困")
        };

        public static bool IsValid(string activity)
        {
            if (string.IsNullOrWhiteSpace(activity)) return false;
            string a = activity.Trim().ToLowerInvariant();
            return Options.Any(o => o.Item1 == a);
        }

        public static string Normalize(string activity)
        {
            if (string.IsNullOrWhiteSpace(activity)) return Study;
            string a = activity.Trim().ToLowerInvariant();
            return IsValid(a) ? a : Study;
        }

        public static string Label(string activity)
        {
            string a = Normalize(activity);
            foreach (var o in Options)
            {
                if (o.Item1 == a) return o.Item2;
            }
            return "学习";
        }

        /// <summary>该活动下桌宠的默认姿态（用户未指定姿态时使用）。</summary>
        public static McPetPose DefaultPose(string activity)
        {
            switch (Normalize(activity))
            {
                case Sleep: return McPetPose.Sleep;
                case Late: return McPetPose.Sleep;
                case Wake: return McPetPose.Idle;
                case Study: return McPetPose.Think;
                case Meal: return McPetPose.SitSwing;
                case Relax: return McPetPose.Idle;
                case Play: return McPetPose.Walk;
                default: return McPetPose.Idle;
            }
        }

        /// <summary>睡觉与犯困时段完全静默，不弹任何气泡、不做随机事件。</summary>
        public static bool IsQuiet(string activity)
        {
            string a = Normalize(activity);
            return a == Sleep || a == Late;
        }

        public static List<LifeBlockConfig> CreateDefaultSchedule()
        {
            return new List<LifeBlockConfig>
            {
                new LifeBlockConfig { StartMinutes = 30,   EndMinutes = 450,  Activity = Sleep },  // 00:30-07:30
                new LifeBlockConfig { StartMinutes = 450,  EndMinutes = 510,  Activity = Wake },   // 07:30-08:30
                new LifeBlockConfig { StartMinutes = 510,  EndMinutes = 720,  Activity = Study },  // 08:30-12:00
                new LifeBlockConfig { StartMinutes = 720,  EndMinutes = 840,  Activity = Meal },   // 12:00-14:00
                new LifeBlockConfig { StartMinutes = 840,  EndMinutes = 1080, Activity = Study },  // 14:00-18:00
                new LifeBlockConfig { StartMinutes = 1080, EndMinutes = 1170, Activity = Meal },   // 18:00-19:30
                new LifeBlockConfig { StartMinutes = 1170, EndMinutes = 1380, Activity = Study },  // 19:30-23:00
                new LifeBlockConfig { StartMinutes = 1380, EndMinutes = 30,   Activity = Late }    // 23:00-00:30（跨零点）
            };
        }

        internal static string FormatMinutes(int minutes)
        {
            int m = ((minutes % 1440) + 1440) % 1440;
            return (m / 60).ToString("00", CultureInfo.InvariantCulture) + ":" +
                   (m % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        internal static bool TryParseMinutes(string text, out int minutes)
        {
            minutes = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string t = text.Trim().Replace('：', ':');
            TimeSpan ts;
            if (TimeSpan.TryParse(t, CultureInfo.InvariantCulture, out ts) &&
                ts.TotalMinutes >= 0 && ts.TotalMinutes < 1440)
            {
                minutes = (int)Math.Round(ts.TotalMinutes);
                return true;
            }
            // 兼容 0730 / 730 这类纯数字写法
            int digits;
            if (t.Length >= 3 && t.Length <= 4 && int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out digits))
            {
                int h = digits / 100;
                int m = digits % 100;
                if (h < 24 && m < 60)
                {
                    minutes = h * 60 + m;
                    return true;
                }
            }
            return false;
        }
    }

    internal sealed class LifeBlockConfig
    {
        public int StartMinutes { get; set; } = 0;
        public int EndMinutes { get; set; } = 0;
        public string Activity { get; set; } = LifeActivities.Study;
        public string Pose { get; set; } = "auto"; // "auto" | McPetPose enum name

        public LifeBlockConfig Clone()
        {
            return new LifeBlockConfig
            {
                StartMinutes = StartMinutes,
                EndMinutes = EndMinutes,
                Activity = Activity,
                Pose = Pose
            };
        }

        internal McPetPose ResolvePose()
        {
            if (!string.IsNullOrWhiteSpace(Pose) &&
                !string.Equals(Pose, "auto", StringComparison.OrdinalIgnoreCase))
            {
                McPetPose parsed;
                if (Enum.TryParse(Pose, true, out parsed)) return parsed;
            }
            return LifeActivities.DefaultPose(Activity);
        }
    }

    internal sealed class LifeBlockState
    {
        public string Activity { get; set; } = LifeActivities.Study;
        public string Label { get; set; } = "";
        public McPetPose Pose { get; set; } = McPetPose.Idle;
        public bool Quiet { get; set; }
        public bool HasBlock { get; set; }
        public int BlockIndex { get; set; } = -1;
        public int StartMinutes { get; set; }
        public int EndMinutes { get; set; }

        public string RangeText
        {
            get
            {
                if (!HasBlock) return "自由时间";
                return LifeActivities.FormatMinutes(StartMinutes) + "–" + LifeActivities.FormatMinutes(EndMinutes);
            }
        }
    }

    internal sealed class LifeRuntimeContext
    {
        public bool PetVisible { get; set; }
        public bool MusicPlaying { get; set; }
        public PomodoroPhase Phase { get; set; } = PomodoroPhase.Idle;
    }

    internal sealed class LifeEvent
    {
        public string Id { get; set; } = "";
        public bool IsBubble { get; set; }
        public McPetPose Pose { get; set; } = McPetPose.Curious;
        public string Text { get; set; } = "";
        public double Seconds { get; set; } = 4.0;
    }

    /// <summary>
    /// 作息调度 + 随机事件：按分钟表切换桌宠默认状态，并在低频配额内投放小动作与自言自语。
    /// 专注中只允许无声小动作；睡觉/犯困时段完全静默。
    /// </summary>
    internal sealed class PetLifeService : IDisposable
    {
        private sealed class EventDef
        {
            public string Id;
            public bool IsBubble;
            public McPetPose Pose;
            public string[] Texts;
            public string OnlyActivity;
            public int CooldownMinutes;
        }

        private static readonly EventDef[] PoseEvents =
        {
            new EventDef { Id = "pose_stretch", Pose = McPetPose.Stretch, CooldownMinutes = 45 },
            new EventDef { Id = "pose_curious", Pose = McPetPose.Curious, CooldownMinutes = 25 },
            new EventDef { Id = "pose_wave",    Pose = McPetPose.Wave,    CooldownMinutes = 60 },
            new EventDef { Id = "pose_clap",    Pose = McPetPose.Clap,    CooldownMinutes = 50 },
            new EventDef { Id = "pose_bow",     Pose = McPetPose.Bow,     CooldownMinutes = 90 },
            new EventDef { Id = "pose_salute",  Pose = McPetPose.Salute,  CooldownMinutes = 90 },
            new EventDef { Id = "pose_walk",    Pose = McPetPose.Walk,    CooldownMinutes = 35 },
            new EventDef { Id = "pose_sit",     Pose = McPetPose.SitSwing, CooldownMinutes = 40 },
            new EventDef { Id = "pose_think",   Pose = McPetPose.Think,   CooldownMinutes = 55 }
        };

        private static readonly EventDef[] BubbleEvents =
        {
            new EventDef
            {
                Id = "say_tired", IsBubble = true, CooldownMinutes = 70,
                Texts = new[] { "坐太久了，站起来走两步？", "腰要断了哦，起来晃一下。", "已经盯着屏幕很久了。" }
            },
            new EventDef
            {
                Id = "say_water", IsBubble = true, CooldownMinutes = 90,
                Texts = new[] { "喝口水吧，我盯着呢。", "水杯空了吧？", "补充点水分，脑子会转得快点。" }
            },
            new EventDef
            {
                Id = "say_song", IsBubble = true, CooldownMinutes = 80,
                Texts = new[] { "这歌有点上头。", "这首我记住了。", "耳朵要怀孕了。" }
            },
            new EventDef
            {
                Id = "say_bored", IsBubble = true, CooldownMinutes = 100,
                Texts = new[] { "有点无聊…你忙你的。", "我就安静待着。", "发呆中，勿扰。" }
            },
            new EventDef
            {
                Id = "say_proud", IsBubble = true, CooldownMinutes = 120,
                Texts = new[] { "今天进度不错嘛。", "稳，就这样。", "感觉你今天状态挺好的。" }
            },
            new EventDef
            {
                Id = "say_window", IsBubble = true, CooldownMinutes = 180,
                Texts = new[] { "窗外好像变天了。", "光线变了，抬头看看？" }
            },
            new EventDef
            {
                Id = "say_late", IsBubble = true, CooldownMinutes = 150, OnlyActivity = LifeActivities.Study,
                Texts = new[] { "这个点了还在学？", "再撑一会儿就去睡吧。", "熬夜会变笨的。" }
            },
            new EventDef
            {
                Id = "say_meal", IsBubble = true, CooldownMinutes = 120, OnlyActivity = LifeActivities.Meal,
                Texts = new[] { "吃得香吗？", "别边吃边看屏幕。", "我闻到你外卖的味道了。" }
            }
        };

        private readonly DispatcherTimer tickTimer;
        private readonly Random rng = new Random();
        private readonly Dictionary<string, DateTime> lastFiredAt = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private readonly object fileLock = new object();

        private DesktopPetConfig config;
        private LifeBlockState current = new LifeBlockState();
        private DateTime nextPoseAt = DateTime.MinValue;
        private DateTime nextBubbleAt = DateTime.MinValue;
        private int bubblesToday;
        private string stateDate = "";
        private bool disposed;

        public event Action<LifeBlockState> BlockChanged;
        public event Action<LifeEvent> EventFired;

        public Func<LifeRuntimeContext> ContextProvider { get; set; }

        public PetLifeService(DesktopPetConfig initialConfig)
        {
            config = initialConfig != null ? initialConfig.Clone() : new DesktopPetConfig();
            LoadState();

            tickTimer = new DispatcherTimer(DispatcherPriority.Background);
            tickTimer.Interval = TimeSpan.FromSeconds(20);
            tickTimer.Tick += delegate { Tick(); };

            current = ResolveBlock(DateTime.Now);
            ScheduleNext(DateTime.UtcNow, true);
        }

        public LifeBlockState Current { get { return current; } }

        public void Start()
        {
            if (disposed) return;
            if (config != null && !config.LifeScheduleEnabled) return;
            tickTimer.Start();
        }

        public void Stop()
        {
            tickTimer.Stop();
        }

        public void UpdateConfig(DesktopPetConfig next)
        {
            if (next == null) return;
            string previousFrequency = Frequency;
            config = next.Clone();
            var now = DateTime.Now;

            var block = ResolveBlock(now);
            if (!SameBlock(block, current))
            {
                current = block;
                var handler = BlockChanged;
                if (handler != null) handler(current);
            }

            // 只有频率变化才重置投放计时，避免拖动滑杆等频繁改配置把事件一直往后推
            if (!string.Equals(previousFrequency, Frequency, StringComparison.Ordinal))
                ScheduleNext(DateTime.UtcNow, false);

            if (config.LifeScheduleEnabled) tickTimer.Start();
            else tickTimer.Stop();
        }

        /// <summary>设置界面用的实时描述。</summary>
        public string DescribeNow()
        {
            var now = DateTime.Now;
            var block = ResolveBlock(now);
            string prefix = LifeActivities.FormatMinutes((int)now.TimeOfDay.TotalMinutes);
            if (!block.HasBlock) return prefix + " · 自由时间";
            return prefix + " · " + block.Label + "（" + block.RangeText + "）";
        }

        private static bool SameBlock(LifeBlockState a, LifeBlockState b)
        {
            if (a == null || b == null) return false;
            return a.HasBlock == b.HasBlock
                && a.BlockIndex == b.BlockIndex
                && a.Activity == b.Activity
                && a.Pose == b.Pose
                && a.Quiet == b.Quiet
                && a.StartMinutes == b.StartMinutes
                && a.EndMinutes == b.EndMinutes;
        }

        private LifeBlockState ResolveBlock(DateTime now)
        {
            var state = new LifeBlockState();
            if (config != null && !config.LifeScheduleEnabled) return state;
            var blocks = config != null ? config.LifeBlocks : null;
            if (blocks == null || blocks.Count == 0) return state;

            int minutes = (int)now.TimeOfDay.TotalMinutes;
            for (int i = 0; i < blocks.Count; i++)
            {
                var b = blocks[i];
                if (b == null) continue;
                bool hit = b.StartMinutes <= b.EndMinutes
                    ? minutes >= b.StartMinutes && minutes < b.EndMinutes
                    : minutes >= b.StartMinutes || minutes < b.EndMinutes; // 跨零点
                if (!hit) continue;

                state.HasBlock = true;
                state.BlockIndex = i;
                state.Activity = LifeActivities.Normalize(b.Activity);
                state.Label = LifeActivities.Label(b.Activity);
                state.Pose = b.ResolvePose();
                state.Quiet = LifeActivities.IsQuiet(b.Activity);
                state.StartMinutes = b.StartMinutes;
                state.EndMinutes = b.EndMinutes;
                return state;
            }
            return state;
        }

        private void Tick()
        {
            if (disposed) return;
            var now = DateTime.Now;
            var utcNow = DateTime.UtcNow;

            string today = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (!string.Equals(stateDate, today, StringComparison.Ordinal))
            {
                stateDate = today;
                bubblesToday = 0;
                lastFiredAt.Clear();
            }

            var block = ResolveBlock(now);
            if (!SameBlock(block, current))
            {
                current = block;
                var handler = BlockChanged;
                if (handler != null) handler(current);
                ScheduleNext(utcNow, false);
            }

            if (config == null || !config.LifeScheduleEnabled) return;
            if (block.Quiet) return;

            var ctx = ContextProvider != null ? ContextProvider() : new LifeRuntimeContext();
            if (ctx == null || !ctx.PetVisible) return;

            if (utcNow >= nextPoseAt)
            {
                // 音乐律动期间不打断舞步；专注期间允许无声小动作。
                if (!ctx.MusicPlaying)
                {
                    var ev = PickEvent(PoseEvents, utcNow, block.Activity);
                    if (ev != null)
                    {
                        lastFiredAt[ev.Id] = utcNow;
                        var handler = EventFired;
                        if (handler != null)
                        {
                            handler(new LifeEvent
                            {
                                Id = ev.Id,
                                IsBubble = false,
                                Pose = ev.Pose,
                                Seconds = 3.0 + rng.NextDouble() * 2.5
                            });
                        }
                    }
                }
                nextPoseAt = utcNow.AddMinutes(RandomBetween(PoseIntervalMin, PoseIntervalMax));
            }

            if (utcNow >= nextBubbleAt)
            {
                bool allowed = ctx.Phase == PomodoroPhase.Idle && bubblesToday < BubbleQuota;
                if (allowed)
                {
                    var ev = PickEvent(BubbleEvents, utcNow, block.Activity);
                    if (ev != null)
                    {
                        lastFiredAt[ev.Id] = utcNow;
                        bubblesToday++;
                        SaveState(now);
                        var handler = EventFired;
                        if (handler != null)
                        {
                            handler(new LifeEvent
                            {
                                Id = ev.Id,
                                IsBubble = true,
                                Text = ev.Texts[rng.Next(ev.Texts.Length)],
                                Seconds = 4.5
                            });
                        }
                    }
                }
                nextBubbleAt = utcNow.AddMinutes(RandomBetween(BubbleIntervalMin, BubbleIntervalMax));
            }
        }

        private EventDef PickEvent(EventDef[] pool, DateTime now, string activity)
        {
            var candidates = new List<EventDef>();
            foreach (var def in pool)
            {
                if (!string.IsNullOrEmpty(def.OnlyActivity) &&
                    !string.Equals(def.OnlyActivity, activity, StringComparison.OrdinalIgnoreCase))
                    continue;
                DateTime last;
                if (lastFiredAt.TryGetValue(def.Id, out last) &&
                    (now - last).TotalMinutes < def.CooldownMinutes)
                    continue;
                candidates.Add(def);
            }
            if (candidates.Count == 0) return null;
            return candidates[rng.Next(candidates.Count)];
        }

        private void ScheduleNext(DateTime now, bool initial)
        {
            if (initial)
            {
                nextPoseAt = now.AddMinutes(RandomBetween(2, 6));
                nextBubbleAt = now.AddMinutes(RandomBetween(5, 10));
            }
            else
            {
                nextPoseAt = now.AddMinutes(RandomBetween(PoseIntervalMin, PoseIntervalMax));
                nextBubbleAt = now.AddMinutes(RandomBetween(BubbleIntervalMin, BubbleIntervalMax));
            }
        }

        private string Frequency
        {
            get
            {
                string f = config != null ? (config.LifeEventFrequency ?? "low") : "low";
                f = f.Trim().ToLowerInvariant();
                return f == "mid" || f == "high" ? f : "low";
            }
        }

        private int PoseIntervalMin
        {
            get { return Frequency == "high" ? 3 : Frequency == "mid" ? 5 : 9; }
        }

        private int PoseIntervalMax
        {
            get { return Frequency == "high" ? 7 : Frequency == "mid" ? 11 : 18; }
        }

        private int BubbleIntervalMin
        {
            get { return Frequency == "high" ? 8 : Frequency == "mid" ? 16 : 28; }
        }

        private int BubbleIntervalMax
        {
            get { return Frequency == "high" ? 16 : Frequency == "mid" ? 30 : 50; }
        }

        private int BubbleQuota
        {
            get { return Frequency == "high" ? 36 : Frequency == "mid" ? 20 : 10; }
        }

        private int RandomBetween(int min, int max)
        {
            if (max <= min) return min;
            return rng.Next(min, max + 1);
        }

        // ---------- 运行时状态持久化（独立文件，避免与主配置互相覆盖） ----------

        private static string StatePath
        {
            get { return Path.Combine(DesktopPetStore.ConfigFolder, "pet-life.json"); }
        }

        private void LoadState()
        {
            try
            {
                if (!File.Exists(StatePath)) return;
                string json = File.ReadAllText(StatePath, Encoding.UTF8);
                var serializer = new JavaScriptSerializer();
                var dict = serializer.DeserializeObject(json) as Dictionary<string, object>;
                if (dict == null) return;

                object dateObj;
                if (dict.TryGetValue("Date", out dateObj) && dateObj != null)
                    stateDate = Convert.ToString(dateObj, CultureInfo.InvariantCulture) ?? "";
                if (!string.Equals(stateDate, DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), StringComparison.Ordinal))
                    return;

                object countObj;
                if (dict.TryGetValue("BubblesToday", out countObj) && countObj != null)
                {
                    try { bubblesToday = Convert.ToInt32(countObj, CultureInfo.InvariantCulture); }
                    catch { bubblesToday = 0; }
                }

                object firedObj;
                if (dict.TryGetValue("LastFired", out firedObj))
                {
                    var fired = firedObj as Dictionary<string, object>;
                    if (fired != null)
                    {
                        foreach (var kv in fired)
                        {
                            DateTime ts;
                            if (DateTime.TryParse(Convert.ToString(kv.Value, CultureInfo.InvariantCulture),
                                CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out ts))
                                lastFiredAt[kv.Key] = ts;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Warn("作息", "读取 pet-life.json 失败，已退回空状态", ex);
            }
        }

        private void SaveState(DateTime now)
        {
            lock (fileLock)
            {
                try
                {
                    Directory.CreateDirectory(DesktopPetStore.ConfigFolder);
                    var fired = new Dictionary<string, object>();
                    foreach (var kv in lastFiredAt)
                        fired[kv.Key] = kv.Value.ToString("o", CultureInfo.InvariantCulture);

                    var payload = new Dictionary<string, object>
                    {
                        { "Date", now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) },
                        { "BubblesToday", bubblesToday },
                        { "LastFired", fired }
                    };
                    string json = new JavaScriptSerializer().Serialize(payload);
                    DesktopPetStore.WriteAllTextAtomic(StatePath, json);
                }
                catch (Exception ex)
                {
                    DesktopPetLogger.Warn("作息", "保存 pet-life.json 失败", ex);
                }
            }
        }

        public void Dispose()
        {
            disposed = true;
            tickTimer.Stop();
        }
    }
}
