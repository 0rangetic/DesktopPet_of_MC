using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace DesktopPet.Wpf
{
    /// <summary>
    /// 单只桌宠的关系状态。
    /// 只存两个真正需要跨会话累积的量：亲密度与心情；
    /// 精力、无聊、专注都由作息与番茄钟现算，存了就要维护衰减与 UI，纯负担。
    /// </summary>
    internal sealed class PetBondState
    {
        public double Bond { get; set; }
        public double Mood { get; set; } = 0.5;
        public DateTime FirstMeetUtc { get; set; } = DateTime.UtcNow;
        public DateTime LastInteractUtc { get; set; } = DateTime.UtcNow;
        public int PatCount { get; set; }
        public int ChatCount { get; set; }
        /// <summary>是否已经主动打过招呼。只用于「初次见面」那一句，避免每次启动都弹。</summary>
        public bool Greeted { get; set; }
    }

    /// <summary>
    /// 亲密度与心情的持久化。
    /// 单独一个文件、按 petId 分块，因为 pet-life.json 在日期变化时会整体作废，不能复用。
    /// </summary>
    internal sealed class PetBondService
    {
        private const string FileName = "pet-bond.json";
        private const double BondCap = 100.0;

        /// <summary>单次摸头的亲密度权重。边际递减，约十几天日常使用贴近上限。</summary>
        private const double PatWeight = 2.4;
        /// <summary>一次 AI 对话比摸头更「有内容」，权重更高。</summary>
        private const double ChatWeight = 6.0;

        private readonly Dictionary<string, PetBondState> states =
            new Dictionary<string, PetBondState>(StringComparer.OrdinalIgnoreCase);

        private readonly string path;
        private readonly JavaScriptSerializer serializer = new JavaScriptSerializer();

        /// <summary>关系系统总开关。关掉后行为完全回到没有状态时的样子。</summary>
        internal bool Enabled { get; set; } = true;

        internal PetBondService()
        {
            path = Path.Combine(DesktopPetStore.ConfigFolder, FileName);
            Load();
        }

        internal PetBondState Get(string petId)
        {
            if (string.IsNullOrWhiteSpace(petId)) return new PetBondState();
            PetBondState state;
            if (states.TryGetValue(petId, out state)) return state;
            state = new PetBondState();
            states[petId] = state;
            Save();
            return state;
        }

        /// <summary>记录一次互动。返回更新后的状态，供调用方即时调整表现。</summary>
        internal PetBondState RecordPat(string petId)
        {
            return Record(petId, PatWeight, true);
        }

        internal PetBondState RecordChat(string petId)
        {
            return Record(petId, ChatWeight, false);
        }

        private PetBondState Record(string petId, double weight, bool isPat)
        {
            var state = Get(petId);
            if (Enabled)
            {
                // 边际递减：越接近上限，单次收益越小，避免三天打满后彻底失去变化感
                state.Bond = Math.Min(BondCap, state.Bond + weight * (1.0 - state.Bond / BondCap));
                state.Mood = Math.Min(1.0, state.Mood + (isPat ? 0.12 : 0.18));
            }
            state.LastInteractUtc = DateTime.UtcNow;
            if (isPat) state.PatCount++; else state.ChatCount++;
            Save();
            return state;
        }

        /// <summary>心情向中位缓慢回落。由 1 分钟一次的轻量定时器驱动，不进渲染循环。</summary>
        internal void Tick(TimeSpan elapsed)
        {
            if (!Enabled || elapsed.TotalSeconds <= 0) return;
            double k = 1.0 - Math.Exp(-elapsed.TotalHours / 4.0);
            bool dirty = false;
            foreach (var state in states.Values)
            {
                double next = state.Mood + (0.5 - state.Mood) * k;
                if (Math.Abs(next - state.Mood) > 0.0005)
                {
                    state.Mood = next;
                    dirty = true;
                }
            }
            if (dirty) Save();
        }

        /// <summary>设置页用的只读文案，例如「相处 12 天 · 熟悉」。</summary>
        internal string Describe(string petId)
        {
            var state = Get(petId);
            int days = Math.Max(1, (int)(DateTime.UtcNow.Date - state.FirstMeetUtc.Date).TotalDays + 1);
            return "相处 " + days + " 天 · " + TierName(state.Bond);
        }

        /// <summary>给 AI 注入的关系与心情描述（包含语气提示）。</summary>
        internal string DescribeForAi(string petId)
        {
            if (!Enabled) return null;
            var state = Get(petId);
            int days = Math.Max(1, (int)(DateTime.UtcNow.Date - state.FirstMeetUtc.Date).TotalDays + 1);
            string tier = TierName(state.Bond);
            string moodText = state.Mood < 0.35 ? "有点低落"
                : state.Mood < 0.65 ? "平静"
                : state.Mood < 0.85 ? "不错"
                : "很开心";
            string toneHint = tier == "亲近"
                ? "非常熟稔亲近，语气自然亲昵，可以像老朋友一样直接吐槽或撒娇"
                : tier == "熟悉"
                    ? "已经比较熟了，语气轻松随意，可以偶尔开点小玩笑"
                    : "刚认识不久，语气自然礼貌带点好奇，不要过于自来熟";

            return "相处 " + days + " 天，关系：" + tier + "，心情：" + moodText
                + "，聊过 " + state.ChatCount + " 次（" + toneHint + "）";
        }

        internal static string TierName(double bond)
        {
            if (bond >= 70) return "亲近";
            if (bond >= 30) return "熟悉";
            return "陌生";
        }

        /// <summary>
        /// 摸头反馈的强度：返回 0–1。
        /// 低亲密度时反应短促（像被陌生人碰），高亲密度时停留更久。
        /// </summary>
        internal double PatIntensity(string petId)
        {
            if (!Enabled) return 0.5;
            var state = Get(petId);
            double bond = Math.Max(0.0, Math.Min(BondCap, state.Bond)) / BondCap;
            double mood = Math.Max(0.0, Math.Min(1.0, state.Mood));
            return Math.Max(0.0, Math.Min(1.0, bond * 0.75 + mood * 0.25));
        }

        /// <summary>标记已主动打过招呼。</summary>
        internal void MarkGreeted(string petId)
        {
            var state = Get(petId);
            if (state.Greeted) return;
            state.Greeted = true;
            Save();
        }

        /// <summary>是否该主动打招呼：没有互动过、且没打过招呼。</summary>
        internal bool ShouldGreet(string petId)
        {
            if (!Enabled) return false;
            var state = Get(petId);
            return !state.Greeted && state.PatCount == 0 && state.ChatCount == 0;
        }

        internal void Reset(string petId)
        {
            if (string.IsNullOrWhiteSpace(petId)) return;
            if (states.Remove(petId))
            {
                Save();
                DesktopPetLogger.Info("关系", "已重置桌宠关系：" + petId);
            }
        }

        private void Load()
        {
            try
            {
                if (!File.Exists(path)) return;
                string json = File.ReadAllText(path, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(json)) return;
                var root = serializer.Deserialize<Dictionary<string, object>>(json);
                if (root == null) return;
                object petsObj;
                if (!root.TryGetValue("pets", out petsObj)) return;
                var pets = petsObj as Dictionary<string, object>;
                if (pets == null) return;

                foreach (var kv in pets)
                {
                    var item = kv.Value as Dictionary<string, object>;
                    if (item == null) continue;
                    var state = new PetBondState
                    {
                        Bond = Math.Max(0.0, Math.Min(BondCap, ReadDouble(item, "bond", 0))),
                        Mood = Math.Max(0.0, Math.Min(1.0, ReadDouble(item, "mood", 0.5))),
                        PatCount = ReadInt(item, "patCount", 0),
                        ChatCount = ReadInt(item, "chatCount", 0),
                        Greeted = ReadBool(item, "greeted", false),
                        FirstMeetUtc = ReadDate(item, "firstMeetUtc", DateTime.UtcNow),
                        LastInteractUtc = ReadDate(item, "lastInteractUtc", DateTime.UtcNow)
                    };
                    states[kv.Key] = state;
                }
            }
            catch (Exception ex)
            {
                // 文件损坏或格式变更时退回空状态，不阻断启动
                DesktopPetLogger.Warn("关系", "读取 pet-bond.json 失败，已退回空状态", ex);
                states.Clear();
            }
        }

        private void Save()
        {
            try
            {
                var pets = new Dictionary<string, object>();
                foreach (var kv in states)
                {
                    pets[kv.Key] = new Dictionary<string, object>
                    {
                        { "bond", Math.Round(kv.Value.Bond, 3) },
                        { "mood", Math.Round(kv.Value.Mood, 4) },
                        { "firstMeetUtc", kv.Value.FirstMeetUtc.ToString("o", CultureInfo.InvariantCulture) },
                        { "lastInteractUtc", kv.Value.LastInteractUtc.ToString("o", CultureInfo.InvariantCulture) },
                        { "patCount", kv.Value.PatCount },
                        { "chatCount", kv.Value.ChatCount },
                        { "greeted", kv.Value.Greeted }
                    };
                }
                var root = new Dictionary<string, object>
                {
                    { "version", 1 },
                    { "pets", pets }
                };
                Directory.CreateDirectory(DesktopPetStore.ConfigFolder);
                File.WriteAllText(path, serializer.Serialize(root), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Warn("关系", "保存 pet-bond.json 失败", ex);
            }
        }

        private static double ReadDouble(Dictionary<string, object> dict, string key, double fallback)
        {
            object value;
            if (!dict.TryGetValue(key, out value) || value == null) return fallback;
            try { return Convert.ToDouble(value, CultureInfo.InvariantCulture); } catch { return fallback; }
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

        private static DateTime ReadDate(Dictionary<string, object> dict, string key, DateTime fallback)
        {
            object value;
            if (!dict.TryGetValue(key, out value) || value == null) return fallback;
            DateTime parsed;
            if (DateTime.TryParse(value.ToString(), CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out parsed))
            {
                return parsed;
            }
            return fallback;
        }
    }
}
