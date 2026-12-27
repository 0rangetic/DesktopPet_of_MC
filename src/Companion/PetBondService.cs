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
        /// <summary>最近一次累计音乐陪伴奖励的本地日期（yyyy-MM-dd）。</summary>
        public string MusicRewardDate { get; set; }
        /// <summary>当日已获得音乐陪伴奖励的次数。</summary>
        public int MusicRewardCountToday { get; set; }
        /// <summary>当前周期累计的有效听歌分钟数。</summary>
        public int MusicAccompanyMinutes { get; set; }
        /// <summary>已记录的关系档位（0=陌生, 1=熟悉, 2=亲近），用于跨档升级提示。</summary>
        public int NotifiedTier { get; set; }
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
        /// <summary>完成一次番茄钟专注的亲密度权重。</summary>
        private const double FocusWeight = 8.0;
        /// <summary>每满 10 分钟有效音乐陪伴的亲密度权重。</summary>
        private const double MusicWeight = 2.0;
        private const int MusicMinutesPerReward = 10;
        private const int MusicDailyCap = 6;
        private const int PatRewardCooldownSec = 30;

        private readonly object syncLock = new object();
        private readonly Dictionary<string, PetBondState> states =
            new Dictionary<string, PetBondState>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, DateTime> lastPatRewardUtc =
            new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

        private readonly string path;
        private readonly JavaScriptSerializer serializer = new JavaScriptSerializer();
        private bool moodDirtyPendingSave;
        private DateTime lastTickSaveUtc = DateTime.UtcNow;
        private double lastSavedMoodSum = double.NaN;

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
            lock (syncLock)
            {
                PetBondState state;
                if (states.TryGetValue(petId, out state)) return state;
                state = new PetBondState();
                states[petId] = state;
                Save();
                return state;
            }
        }

        /// <summary>记录一次互动。返回更新后的状态，供调用方即时调整表现。</summary>
        internal PetBondState RecordPat(string petId)
        {
            int unused;
            return RecordPat(petId, out unused);
        }

        internal PetBondState RecordPat(string petId, out int upgradedTier)
        {
            upgradedTier = 0;
            var state = Get(petId);
            DateTime now = DateTime.UtcNow;
            bool allowReward = true;
            lock (syncLock)
            {
                if (!string.IsNullOrWhiteSpace(petId))
                {
                    DateTime lastReward;
                    if (lastPatRewardUtc.TryGetValue(petId, out lastReward) &&
                        (now - lastReward).TotalSeconds < PatRewardCooldownSec)
                    {
                        allowReward = false;
                    }
                }

                if (Enabled && allowReward)
                {
                    state.Bond = Math.Min(BondCap, state.Bond + PatWeight * (1.0 - state.Bond / BondCap));
                    state.Mood = Math.Min(1.0, state.Mood + 0.12);
                    if (!string.IsNullOrWhiteSpace(petId)) lastPatRewardUtc[petId] = now;
                    upgradedTier = CheckTierUpgrade(state);
                }
            }
            state.LastInteractUtc = now;
            state.PatCount++;
            Save();
            return state;
        }

        internal PetBondState RecordChat(string petId)
        {
            int unused;
            return RecordChat(petId, out unused);
        }

        internal PetBondState RecordChat(string petId, out int upgradedTier)
        {
            upgradedTier = 0;
            var state = Get(petId);
            if (Enabled)
            {
                state.Bond = Math.Min(BondCap, state.Bond + ChatWeight * (1.0 - state.Bond / BondCap));
                state.Mood = Math.Min(1.0, state.Mood + 0.18);
                upgradedTier = CheckTierUpgrade(state);
            }
            state.LastInteractUtc = DateTime.UtcNow;
            state.ChatCount++;
            Save();
            return state;
        }

        /// <summary>成功完成一次番茄钟专注的陪伴奖励。</summary>
        internal PetBondState RecordFocusComplete(string petId, out int upgradedTier)
        {
            upgradedTier = 0;
            var state = Get(petId);
            if (Enabled)
            {
                state.Bond = Math.Min(BondCap, state.Bond + FocusWeight * (1.0 - state.Bond / BondCap));
                state.Mood = Math.Min(1.0, state.Mood + 0.22);
                upgradedTier = CheckTierUpgrade(state);
            }
            state.LastInteractUtc = DateTime.UtcNow;
            Save();
            return state;
        }

        /// <summary>
        /// 累计 1 分钟有效音乐陪伴（播放中且桌宠可见）。
        /// 满 10 分钟奖励一次（每日上限 6 次），返回本次是否触发了奖励。
        /// </summary>
        internal bool RecordMusicMinute(string petId, out int upgradedTier)
        {
            upgradedTier = 0;
            if (!Enabled) return false;
            var state = Get(petId);
            string today = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (!string.Equals(state.MusicRewardDate, today, StringComparison.Ordinal))
            {
                state.MusicRewardDate = today;
                state.MusicRewardCountToday = 0;
                state.MusicAccompanyMinutes = 0;
            }
            if (state.MusicRewardCountToday >= MusicDailyCap) return false;

            state.MusicAccompanyMinutes++;
            bool rewarded = false;
            if (state.MusicAccompanyMinutes >= MusicMinutesPerReward)
            {
                state.MusicAccompanyMinutes -= MusicMinutesPerReward;
                state.MusicRewardCountToday++;
                state.Bond = Math.Min(BondCap, state.Bond + MusicWeight * (1.0 - state.Bond / BondCap));
                state.Mood = Math.Min(1.0, state.Mood + 0.08);
                upgradedTier = CheckTierUpgrade(state);
                rewarded = true;
            }
            Save();
            return rewarded;
        }

        private int CheckTierUpgrade(PetBondState state)
        {
            int currentTier = TierLevel(state.Bond);
            if (currentTier > state.NotifiedTier)
            {
                state.NotifiedTier = currentTier;
                return currentTier;
            }
            return 0;
        }

        /// <summary>心情向中位缓慢回落。由 1 分钟一次的轻量定时器驱动，不进渲染循环；合并写盘降低 SSD 频写。</summary>
        internal void Tick(TimeSpan elapsed)
        {
            if (!Enabled || elapsed.TotalSeconds <= 0) return;
            double k = 1.0 - Math.Exp(-elapsed.TotalHours / 4.0);
            lock (syncLock)
            {
                bool changed = false;
                double moodSum = 0.0;
                foreach (var state in states.Values)
                {
                    double next = state.Mood + (0.5 - state.Mood) * k;
                    if (Math.Abs(next - state.Mood) > 0.0005)
                    {
                        state.Mood = next;
                        changed = true;
                    }
                    moodSum += state.Mood;
                }
                if (changed) moodDirtyPendingSave = true;
                if (moodDirtyPendingSave)
                {
                    DateTime now = DateTime.UtcNow;
                    bool deltaEnough = double.IsNaN(lastSavedMoodSum) || Math.Abs(moodSum - lastSavedMoodSum) >= 0.02;
                    if (deltaEnough || (now - lastTickSaveUtc).TotalMinutes >= 10.0)
                    {
                        lastSavedMoodSum = moodSum;
                        lastTickSaveUtc = now;
                        moodDirtyPendingSave = false;
                        Save();
                    }
                }
            }
        }

        internal void Flush()
        {
            lock (syncLock)
            {
                if (moodDirtyPendingSave)
                {
                    moodDirtyPendingSave = false;
                    lastTickSaveUtc = DateTime.UtcNow;
                    Save();
                }
            }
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

        internal static int TierLevel(double bond)
        {
            if (bond >= 70) return 2;
            if (bond >= 30) return 1;
            return 0;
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

        internal void SyncFromMcFavorability(string petId, int mcFavorability)
        {
            if (!Enabled || string.IsNullOrWhiteSpace(petId)) return;
            var state = Get(petId);
            double mapped = McMaidSyncService.MapFavorabilityToDesktopBond(mcFavorability);
            if (Math.Abs(state.Bond - mapped) > 0.2)
            {
                state.Bond = mapped;
                state.NotifiedTier = TierLevel(state.Bond);
                Save();
            }
        }

        internal void DebugAddDays(string petId, int days)
        {
            if (days == 0) return;
            lock (syncLock)
            {
                string key = string.IsNullOrWhiteSpace(petId) ? "default" : petId.Trim();
                PetBondState s;
                if (!states.TryGetValue(key, out s))
                {
                    s = new PetBondState();
                    states[key] = s;
                }
                s.FirstMeetUtc = s.FirstMeetUtc.AddDays(-days);
                Save();
            }
        }

        internal void Reset(string petId)
        {
            if (string.IsNullOrWhiteSpace(petId)) return;
            lock (syncLock)
            {
                lastPatRewardUtc.Remove(petId);
                if (states.Remove(petId))
                {
                    Save();
                    DesktopPetLogger.Info("关系", "已重置桌宠关系：" + petId);
                }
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
                    double bondVal = Math.Max(0.0, Math.Min(BondCap, ReadDouble(item, "bond", 0)));
                    int defaultTier = TierLevel(bondVal);
                    var state = new PetBondState
                    {
                        Bond = bondVal,
                        Mood = Math.Max(0.0, Math.Min(1.0, ReadDouble(item, "mood", 0.5))),
                        PatCount = ReadInt(item, "patCount", 0),
                        ChatCount = ReadInt(item, "chatCount", 0),
                        Greeted = ReadBool(item, "greeted", false),
                        FirstMeetUtc = ReadDate(item, "firstMeetUtc", DateTime.UtcNow),
                        LastInteractUtc = ReadDate(item, "lastInteractUtc", DateTime.UtcNow),
                        MusicRewardDate = ReadString(item, "musicRewardDate", null),
                        MusicRewardCountToday = Math.Max(0, ReadInt(item, "musicRewardCountToday", 0)),
                        MusicAccompanyMinutes = Math.Max(0, ReadInt(item, "musicAccompanyMinutes", 0)),
                        NotifiedTier = Math.Max(defaultTier, ReadInt(item, "notifiedTier", defaultTier))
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
            lock (syncLock)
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
                            { "greeted", kv.Value.Greeted },
                            { "musicRewardDate", kv.Value.MusicRewardDate ?? string.Empty },
                            { "musicRewardCountToday", kv.Value.MusicRewardCountToday },
                            { "musicAccompanyMinutes", kv.Value.MusicAccompanyMinutes },
                            { "notifiedTier", kv.Value.NotifiedTier }
                        };
                    }
                    var root = new Dictionary<string, object>
                    {
                        { "version", 1 },
                        { "pets", pets }
                    };
                    Directory.CreateDirectory(DesktopPetStore.ConfigFolder);
                    string tmp = path + ".tmp";
                    File.WriteAllText(tmp, serializer.Serialize(root), new UTF8Encoding(false));
                    File.Copy(tmp, path, true);
                    try { File.Delete(tmp); } catch { }
                }
                catch (Exception ex)
                {
                    DesktopPetLogger.Warn("关系", "保存 pet-bond.json 失败", ex);
                }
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

        private static string ReadString(Dictionary<string, object> dict, string key, string fallback)
        {
            object value;
            if (!dict.TryGetValue(key, out value) || value == null) return fallback;
            return value.ToString();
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
