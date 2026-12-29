using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace DesktopPet.Wpf
{
    internal sealed class McMaidSnapshot
    {
        public string Uuid { get; set; } = "";
        public string Name { get; set; } = "";
        public string ModelId { get; set; } = "";
        public bool IsYsm { get; set; }
        public string YsmModelId { get; set; } = "";
        public string YsmModelTexture { get; set; } = "";
        public int Favorability { get; set; }
        public int FavorabilityLevel { get; set; }
        public int Hunger { get; set; }
        public double Health { get; set; }
        public double MaxHealth { get; set; } = 20.0;
        public int Experience { get; set; }
        public string Task { get; set; } = "";
        public bool Sitting { get; set; }
        public bool IsHome { get; set; }
        public bool FromLiveBridge { get; set; }
        public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;

        public string DisplayLabel
        {
            get
            {
                string title = !string.IsNullOrWhiteSpace(Name) ? Name
                    : !string.IsNullOrWhiteSpace(YsmModelId) ? YsmModelId
                    : !string.IsNullOrWhiteSpace(ModelId) ? ModelId
                    : Uuid;
                return string.Format(CultureInfo.InvariantCulture,
                    "{0} · Lv{1} 好感 {2} · 饱食 {3}/20",
                    title, FavorabilityLevel, Favorability, Hunger);
            }
        }
    }

    internal sealed class McSnackItem
    {
        public string ItemId { get; set; } = "";
        public string DisplayName { get; set; } = "";
        public int Count { get; set; }
        public int Nutrition { get; set; } = 4;
        public double Saturation { get; set; } = 0.4;
    }

    internal sealed class McPendingAction
    {
        public string MaidUuid { get; set; } = "";
        public string Type { get; set; } = "fav"; // "fav" | "feed"
        public int FavDelta { get; set; }
        public int Nutrition { get; set; }
        public double Saturation { get; set; }
        public int RetryCount { get; set; }
    }

    internal sealed class McFootprintItem
    {
        public string Time { get; set; } = "";
        public string Track { get; set; } = "home"; // "home" | "outing"
        public string Summary { get; set; } = "";
    }

    internal sealed class McPendingBlessing
    {
        public string Type { get; set; } = "";
        public int DurationSec { get; set; } = 600;
        public string Reason { get; set; } = "";
    }

    internal sealed class McPassportInfo
    {
        public int Version { get; set; }
        public string Status { get; set; } = "";
        public string MaidName { get; set; } = "";
        public string ModelId { get; set; } = "";
        public bool IsYsm { get; set; }
        public string YsmModelId { get; set; } = "";
        public int Favorability { get; set; }
        public int Experience { get; set; }
        public string SourceWorld { get; set; } = "";
        public string ExportedAt { get; set; } = "";
        public string ConsumedAt { get; set; } = "";
        public string TargetWorld { get; set; } = "";
        public string McVersion { get; set; } = "";
        public string TlmVersion { get; set; } = "";
    }

    internal sealed class McPassportActionResult
    {
        public bool Ok { get; set; }
        public string Message { get; set; } = "";
        public List<string> Blockers { get; set; } = new List<string>();
    }

    internal sealed class McFeedResult
    {
        public bool Success { get; set; }
        public string FoodName { get; set; } = "";
        public int Nutrition { get; set; }
        public int FavDelta { get; set; }
        public bool IsOnline { get; set; }
        public string Error { get; set; } = "";
        public McMaidSnapshot UpdatedSnapshot { get; set; }
    }

    /// <summary>
    /// MC 1.20.1 车万女仆双向同步服务：
    /// 1. 在线时直连 Forge 桥接 Mod (127.0.0.1:28945) 实时读写；
    /// 2. 离线时降级读取存档 data\maid_backups 最新 NBT 快照；
    /// 3. 维护桌面零食袋 (mc-snack-pantry.json) 与离线待同步账本 (mc-pending-deltas.json)。
    /// </summary>
    internal sealed partial class McMaidSyncService
    {
        private const string BridgeBaseUrl = "http://127.0.0.1:28945";
        private const int HttpTimeoutMs = 800;
        private const int DailyFavSyncCap = 12;
        private const int DailyPatFavCap = 3;
        private const int PatFavCooldownSec = 600;
        private const int MaxPendingRetries = 5;
        private const string PendingFileName = "mc-pending-deltas.json";
        private const string PantryFileName = "mc-snack-pantry.json";
        private const string SyncQuotaFileName = "mc-sync-quota.json";
        private const string OfflineHungerFileName = "mc-offline-hunger.json";
        private const double OfflineHungerMinutesPerPoint = 45.0;

        private readonly object syncLock = new object();
        private readonly SemaphoreSlim flushLock = new SemaphoreSlim(1, 1);

        private static JavaScriptSerializer CreateSerializer()
        {
            return new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
        }
        private readonly Dictionary<string, McMaidSnapshot> cachedMaids =
            new Dictionary<string, McMaidSnapshot>(StringComparer.OrdinalIgnoreCase);
        private readonly List<McPendingAction> pendingActions = new List<McPendingAction>();
        private readonly Dictionary<string, int> dailyFavSent = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> dailyPatFavSent = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, DateTime> lastPatFavUtc = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, double> offlineHungerByUuid = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> lastSavedOfflineHungerInt = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private bool offlineHungerDirty;
        private DateTime lastOfflineHungerSaveUtc = DateTime.UtcNow;
        private DateTime nextOfflineProbeUtc = DateTime.MinValue;
        private string dailyQuotaDate = "";

        public bool IsMcOnline { get; private set; }
        public string LiveWorldName { get; private set; } = "";
        public DateTime LastSyncUtc { get; private set; }

        public McMaidSyncService()
        {
            LoadPendingActions();
            LoadQuota();
            LoadOfflineHunger();
        }

        public static int ComputeFavorabilityLevel(int fav)
        {
            if (fav >= 384) return 3;
            if (fav >= 192) return 2;
            if (fav >= 64) return 1;
            return 0;
        }

        public static string GetFavorabilityLevelName(int level)
        {
            switch (level)
            {
                case 3: return "满好感";
                case 2: return "亲近";
                case 1: return "熟悉";
                default: return "陌生";
            }
        }

        public static double MapFavorabilityToDesktopBond(int fav)
        {
            if (fav <= 0) return 0.0;
            if (fav >= 384) return 100.0;
            return Math.Round(fav / 384.0 * 100.0, 2);
        }

        public McMaidSnapshot GetCachedMaid(string maidUuid)
        {
            if (string.IsNullOrWhiteSpace(maidUuid)) return null;
            lock (syncLock)
            {
                McMaidSnapshot snap;
                return cachedMaids.TryGetValue(maidUuid, out snap) ? snap : null;
            }
        }

        public List<McMaidSnapshot> GetAllCachedMaids()
        {
            lock (syncLock)
            {
                return cachedMaids.Values
                    .OrderByDescending(m => m.Favorability)
                    .ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
        }

        public async Task<List<McMaidSnapshot>> RefreshAsync(IEnumerable<string> savePaths)
        {
            List<McMaidSnapshot> live = null;
            DateTime nowUtc = DateTime.UtcNow;
            bool shouldProbe = IsMcOnline || nowUtc >= nextOfflineProbeUtc;
            if (shouldProbe)
            {
                live = await TryFetchLiveMaidsAsync().ConfigureAwait(false);
            }
            if (live != null)
            {
                IsMcOnline = true;
                nextOfflineProbeUtc = DateTime.MinValue;
                LastSyncUtc = DateTime.UtcNow;
                lock (syncLock)
                {
                    cachedMaids.Clear();
                    foreach (var m in live)
                    {
                        if (!string.IsNullOrWhiteSpace(m.Uuid))
                        {
                            cachedMaids[m.Uuid] = m;
                            offlineHungerByUuid[m.Uuid] = Math.Max(0.0, Math.Min(20.0, m.Hunger));
                        }
                    }
                    SaveOfflineHunger();
                }
                await FlushPendingToMcAsync().ConfigureAwait(false);
                return live;
            }

            if (shouldProbe)
            {
                // 连续离线后将 HTTP 探活间隔平滑退避至 30s，减少无意义的异常展开与端口探测
                nextOfflineProbeUtc = nowUtc.AddSeconds(30);
            }
            IsMcOnline = false;
            LiveWorldName = "";
            var offlineList = new List<McMaidSnapshot>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (savePaths != null)
            {
                foreach (string rawPath in savePaths)
                {
                    if (string.IsNullOrWhiteSpace(rawPath)) continue;
                    foreach (var m in ScanSaveBackups(rawPath.Trim()))
                    {
                        if (seen.Add(m.Uuid))
                            offlineList.Add(m);
                    }
                }
            }

            if (offlineList.Count > 0)
            {
                LastSyncUtc = DateTime.UtcNow;
                lock (syncLock)
                {
                    bool hungerChanged = false;
                    foreach (var m in offlineList)
                    {
                        double trackedHunger;
                        if (offlineHungerByUuid.TryGetValue(m.Uuid, out trackedHunger))
                        {
                            m.Hunger = Math.Max(0, Math.Min(20, (int)Math.Round(trackedHunger)));
                        }
                        else
                        {
                            offlineHungerByUuid[m.Uuid] = Math.Max(0.0, Math.Min(20.0, m.Hunger));
                            hungerChanged = true;
                        }
                        cachedMaids[m.Uuid] = m;
                    }
                    if (hungerChanged) SaveOfflineHunger();
                }
            }

            return offlineList;
        }

        private static string ResolvePantryPath()
        {
            string primary = Path.Combine(DesktopPetStore.ConfigFolder, PantryFileName);
            string legacy = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DesktopPet",
                PantryFileName);
            bool hasPrimary = File.Exists(primary);
            bool hasLegacy = !string.Equals(primary, legacy, StringComparison.OrdinalIgnoreCase) && File.Exists(legacy);
            if (hasPrimary && hasLegacy)
            {
                return File.GetLastWriteTimeUtc(legacy) > File.GetLastWriteTimeUtc(primary) ? legacy : primary;
            }
            if (hasLegacy && !hasPrimary) return legacy;
            return primary;
        }

        public List<McSnackItem> GetPantrySnacks()
        {
            var result = new List<McSnackItem>();
            string path = ResolvePantryPath();
            if (!File.Exists(path)) return result;

            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
                var root = CreateSerializer().Deserialize<Dictionary<string, object>>(json);
                if (root == null) return result;
                object itemsObj;
                if (!root.TryGetValue("items", out itemsObj)) return result;
                var arr = itemsObj as object[];
                if (arr == null)
                {
                    var listObj = itemsObj as System.Collections.ArrayList;
                    if (listObj != null) arr = listObj.ToArray();
                }
                if (arr == null) return result;

                foreach (object entry in arr)
                {
                    var dict = entry as Dictionary<string, object>;
                    if (dict == null) continue;
                    int count = ReadInt(dict, "count", 0);
                    if (count <= 0) continue;
                    result.Add(new McSnackItem
                    {
                        ItemId = ReadStr(dict, "itemId", ""),
                        DisplayName = ReadStr(dict, "displayName", ReadStr(dict, "itemId", "零食")),
                        Count = count,
                        Nutrition = Math.Max(1, ReadInt(dict, "nutrition", 4)),
                        Saturation = Math.Max(0.1, ReadDouble(dict, "saturation", 0.4))
                    });
                }
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Warn("MC同步", "读取桌面零食袋失败", ex);
            }
            return result;
        }

        public void TickOfflineHunger(TimeSpan elapsed)
        {
            if (IsMcOnline || elapsed <= TimeSpan.Zero || elapsed > TimeSpan.FromMinutes(2)) return;
            double drop = elapsed.TotalMinutes / OfflineHungerMinutesPerPoint;
            if (drop <= 0) return;

            lock (syncLock)
            {
                if (offlineHungerByUuid.Count == 0) return;
                bool intChanged = false;
                bool anyChanged = false;
                foreach (string uuid in offlineHungerByUuid.Keys.ToList())
                {
                    double cur = offlineHungerByUuid[uuid];
                    if (cur <= 0.0) continue;
                    double next = Math.Max(0.0, cur - drop);
                    offlineHungerByUuid[uuid] = next;
                    anyChanged = true;
                    int nextInt = Math.Max(0, Math.Min(20, (int)Math.Round(next)));
                    int prevSavedInt;
                    if (!lastSavedOfflineHungerInt.TryGetValue(uuid, out prevSavedInt) || prevSavedInt != nextInt)
                    {
                        intChanged = true;
                    }
                    McMaidSnapshot snap;
                    if (cachedMaids.TryGetValue(uuid, out snap) && !snap.FromLiveBridge)
                    {
                        snap.Hunger = nextInt;
                    }
                }
                if (anyChanged) offlineHungerDirty = true;
                if (offlineHungerDirty && (intChanged || (DateTime.UtcNow - lastOfflineHungerSaveUtc).TotalMinutes >= 10.0))
                {
                    SaveOfflineHunger();
                }
            }
        }

        public void Flush()
        {
            lock (syncLock)
            {
                if (offlineHungerDirty)
                {
                    SaveOfflineHunger();
                }
            }
        }

        public async Task<McFeedResult> FeedMaidFromPantryAsync(string maidUuid, string itemId)
        {
            if (string.IsNullOrWhiteSpace(maidUuid) || string.IsNullOrWhiteSpace(itemId))
                return new McFeedResult { Success = false, Error = "未绑定女仆" };

            McSnackItem consumed = ConsumeOneSnack(itemId);
            if (consumed == null)
            {
                return new McFeedResult { Success = false, Error = "零食数量不足" };
            }

            int favDelta = Math.Max(1, consumed.Nutrition / 2);

            if (IsMcOnline)
            {
                var updated = await PostFeedAsync(maidUuid, consumed.Nutrition, consumed.Saturation, favDelta).ConfigureAwait(false);
                if (updated != null)
                {
                    lock (syncLock)
                    {
                        cachedMaids[updated.Uuid] = updated;
                        offlineHungerByUuid[updated.Uuid] = Math.Max(0.0, Math.Min(20.0, updated.Hunger));
                        SaveOfflineHunger();
                    }
                    return new McFeedResult
                    {
                        Success = true,
                        FoodName = consumed.DisplayName,
                        Nutrition = consumed.Nutrition,
                        FavDelta = favDelta,
                        IsOnline = true,
                        UpdatedSnapshot = updated
                    };
                }
            }

            // MC 离线或未加载该女仆：记入待同步账本 + 乐观更新本地状态
            EnqueueAction(new McPendingAction
            {
                MaidUuid = maidUuid,
                Type = "feed",
                Nutrition = consumed.Nutrition,
                Saturation = consumed.Saturation,
                FavDelta = favDelta
            });

            McMaidSnapshot snapSnapshot = null;
            lock (syncLock)
            {
                double curH = offlineHungerByUuid.ContainsKey(maidUuid) ? offlineHungerByUuid[maidUuid] : 0.0;
                double nextH = Math.Min(20.0, curH + consumed.Nutrition);
                offlineHungerByUuid[maidUuid] = nextH;
                SaveOfflineHunger();

                McMaidSnapshot snap;
                if (cachedMaids.TryGetValue(maidUuid, out snap))
                {
                    snap.Hunger = Math.Max(0, Math.Min(20, (int)Math.Round(nextH)));
                    snap.Favorability = Math.Min(384, snap.Favorability + favDelta);
                    snap.FavorabilityLevel = ComputeFavorabilityLevel(snap.Favorability);
                    snapSnapshot = snap;
                }
            }
            return new McFeedResult
            {
                Success = true,
                FoodName = consumed.DisplayName,
                Nutrition = consumed.Nutrition,
                FavDelta = favDelta,
                IsOnline = false,
                UpdatedSnapshot = snapSnapshot
            };
        }

        public async Task<int> QueueFavorabilityDeltaAsync(string maidUuid, int delta, bool isPat = false)
        {
            if (string.IsNullOrWhiteSpace(maidUuid) || delta <= 0) return 0;

            int allowed;
            lock (syncLock)
            {
                ResetQuotaIfNewDayLocked();
                if (isPat)
                {
                    DateTime now = DateTime.UtcNow;
                    DateTime lastPat;
                    if (lastPatFavUtc.TryGetValue(maidUuid, out lastPat) &&
                        (now - lastPat).TotalSeconds < PatFavCooldownSec)
                    {
                        return 0;
                    }
                    int patUsed;
                    dailyPatFavSent.TryGetValue(maidUuid, out patUsed);
                    int patAvail = Math.Max(0, DailyPatFavCap - patUsed);
                    if (patAvail <= 0) return 0;
                    delta = Math.Min(delta, patAvail);
                }

                allowed = ConsumeDailySyncQuotaLocked(maidUuid, delta, saveImmediately: !isPat);
                if (allowed <= 0) return 0;

                if (isPat)
                {
                    int patUsed;
                    dailyPatFavSent.TryGetValue(maidUuid, out patUsed);
                    dailyPatFavSent[maidUuid] = patUsed + allowed;
                    lastPatFavUtc[maidUuid] = DateTime.UtcNow;
                    SaveQuota();
                }
            }

            if (IsMcOnline)
            {
                var updated = await PostFavorabilityAsync(maidUuid, allowed).ConfigureAwait(false);
                if (updated != null)
                {
                    lock (syncLock) { cachedMaids[updated.Uuid] = updated; }
                    return allowed;
                }
            }

            EnqueueAction(new McPendingAction
            {
                MaidUuid = maidUuid,
                Type = "fav",
                FavDelta = allowed
            });

            lock (syncLock)
            {
                McMaidSnapshot snap;
                if (cachedMaids.TryGetValue(maidUuid, out snap))
                {
                    snap.Favorability = Math.Min(384, snap.Favorability + allowed);
                    snap.FavorabilityLevel = ComputeFavorabilityLevel(snap.Favorability);
                }
            }

            return allowed;
        }

        public string DescribeForAi(string maidUuid)
        {
            var snap = GetCachedMaid(maidUuid);
            if (snap == null) return null;

            string mode = snap.FromLiveBridge ? "MC 实时在线" : "MC 离线休假中（饱食度与血量已暂停消耗）";
            string lvName = GetFavorabilityLevelName(snap.FavorabilityLevel);
            string taskName = string.IsNullOrWhiteSpace(snap.Task) ? "空闲/待命" : snap.Task.Replace("touhou_little_maid:", "");
            return string.Format(CultureInfo.InvariantCulture,
                "{0}；女仆名={1}，好感度={2}/384（Lv{3} {4}），饱食度={5}/20，血量={6:0.#}/{7:0.#}，当前工作={8}",
                mode,
                string.IsNullOrWhiteSpace(snap.Name) ? "女仆" : snap.Name,
                snap.Favorability,
                snap.FavorabilityLevel,
                lvName,
                snap.Hunger,
                snap.Health,
                snap.MaxHealth,
                taskName);
        }

        private const int BridgePort = 28945;

        private static bool IsBridgePortListening()
        {
            try
            {
                var listeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
                for (int i = 0; i < listeners.Length; i++)
                {
                    if (listeners[i].Port == BridgePort) return true;
                }
            }
            catch { }
            return false;
        }

        private async Task<List<McMaidSnapshot>> TryFetchLiveMaidsAsync()
        {
            if (!IsBridgePortListening()) return null;
            try
            {
                string json = await HttpRequestAsync("GET", BridgeBaseUrl + "/maids", null).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(json)) return null;
                var root = CreateSerializer().Deserialize<Dictionary<string, object>>(json);
                if (root == null) return null;

                LiveWorldName = ReadStr(root, "world", "");
                object maidsObj;
                if (!root.TryGetValue("maids", out maidsObj)) return new List<McMaidSnapshot>();

                var list = new List<McMaidSnapshot>();
                var arr = maidsObj as object[];
                if (arr == null)
                {
                    var al = maidsObj as System.Collections.ArrayList;
                    if (al != null) arr = al.ToArray();
                }
                if (arr == null) return list;

                foreach (object item in arr)
                {
                    var d = item as Dictionary<string, object>;
                    if (d == null) continue;
                    int fav = ReadInt(d, "favorability", 0);
                    list.Add(new McMaidSnapshot
                    {
                        Uuid = ReadStr(d, "uuid", ""),
                        Name = ReadStr(d, "name", ""),
                        ModelId = ReadStr(d, "modelId", ""),
                        IsYsm = ReadBool(d, "isYsm", false),
                        YsmModelId = ReadStr(d, "ysmModelId", ""),
                        YsmModelTexture = ReadStr(d, "ysmModelTexture", ""),
                        Favorability = fav,
                        FavorabilityLevel = ReadInt(d, "favorabilityLevel", ComputeFavorabilityLevel(fav)),
                        Hunger = ReadInt(d, "hunger", 0),
                        Health = ReadDouble(d, "health", 20.0),
                        MaxHealth = ReadDouble(d, "maxHealth", 20.0),
                        Experience = ReadInt(d, "experience", 0),
                        Task = ReadStr(d, "task", ""),
                        Sitting = ReadBool(d, "sitting", false),
                        IsHome = ReadBool(d, "isHome", false),
                        FromLiveBridge = true,
                        UpdatedUtc = DateTime.UtcNow
                    });
                }
                return list;
            }
            catch
            {
                return null;
            }
        }

        private async Task<McMaidSnapshot> PostFavorabilityAsync(string uuid, int delta)
        {
            try
            {
                var payload = CreateSerializer().Serialize(new Dictionary<string, object>
                {
                    { "uuid", uuid },
                    { "delta", delta }
                });
                string json = await HttpRequestAsync("POST", BridgeBaseUrl + "/maid/favorability", payload).ConfigureAwait(false);
                return ParseSingleMaidResponse(json);
            }
            catch
            {
                return null;
            }
        }

        private async Task<McMaidSnapshot> PostFeedAsync(string uuid, int nutrition, double saturation, int favDelta)
        {
            try
            {
                var payload = CreateSerializer().Serialize(new Dictionary<string, object>
                {
                    { "uuid", uuid },
                    { "nutrition", nutrition },
                    { "saturation", saturation },
                    { "favorabilityDelta", favDelta }
                });
                string json = await HttpRequestAsync("POST", BridgeBaseUrl + "/maid/feed", payload).ConfigureAwait(false);
                return ParseSingleMaidResponse(json);
            }
            catch
            {
                return null;
            }
        }

        private McMaidSnapshot ParseSingleMaidResponse(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            var root = CreateSerializer().Deserialize<Dictionary<string, object>>(json);
            if (root == null) return null;
            object maidObj;
            if (!root.TryGetValue("maid", out maidObj)) return null;
            var d = maidObj as Dictionary<string, object>;
            if (d == null) return null;
            int fav = ReadInt(d, "favorability", 0);
            return new McMaidSnapshot
            {
                Uuid = ReadStr(d, "uuid", ""),
                Name = ReadStr(d, "name", ""),
                ModelId = ReadStr(d, "modelId", ""),
                IsYsm = ReadBool(d, "isYsm", false),
                YsmModelId = ReadStr(d, "ysmModelId", ""),
                YsmModelTexture = ReadStr(d, "ysmModelTexture", ""),
                Favorability = fav,
                FavorabilityLevel = ReadInt(d, "favorabilityLevel", ComputeFavorabilityLevel(fav)),
                Hunger = ReadInt(d, "hunger", 0),
                Health = ReadDouble(d, "health", 20.0),
                MaxHealth = ReadDouble(d, "maxHealth", 20.0),
                Experience = ReadInt(d, "experience", 0),
                Task = ReadStr(d, "task", ""),
                Sitting = ReadBool(d, "sitting", false),
                IsHome = ReadBool(d, "isHome", false),
                FromLiveBridge = true,
                UpdatedUtc = DateTime.UtcNow
            };
        }

        private async Task FlushPendingToMcAsync()
        {
            if (!await flushLock.WaitAsync(0).ConfigureAwait(false)) return;
            List<McPendingAction> batch;
            var failed = new List<McPendingAction>();
            int sentIndex = 0;
            try
            {
                lock (pendingActions)
                {
                    if (pendingActions.Count == 0) return;
                    batch = new List<McPendingAction>(pendingActions);
                    // 先从内存队列移出，防止发送期间新入队的动作被覆盖或原地修改正在发送的对象；
                    // 此时不写盘，若发送中途进程崩溃，磁盘账本仍保留原条目。
                    pendingActions.Clear();
                }

                try
                {
                    for (; sentIndex < batch.Count; sentIndex++)
                    {
                        var act = batch[sentIndex];
                        McMaidSnapshot res = act.Type == "feed"
                            ? await PostFeedAsync(act.MaidUuid, act.Nutrition, act.Saturation, act.FavDelta).ConfigureAwait(false)
                            : await PostFavorabilityAsync(act.MaidUuid, act.FavDelta).ConfigureAwait(false);

                        if (res != null)
                        {
                            lock (syncLock) { cachedMaids[res.Uuid] = res; }
                        }
                        else
                        {
                            act.RetryCount++;
                            if (act.RetryCount < MaxPendingRetries)
                            {
                                failed.Add(act);
                            }
                            else
                            {
                                DesktopPetLogger.Warn("MC同步",
                                    "离线动作连续失败已达上限（" + MaxPendingRetries + "次），已丢弃死信："
                                    + act.Type + " / " + act.MaidUuid + " / fav=" + act.FavDelta);
                            }
                        }
                    }
                }
                finally
                {
                    // 异常中断时，未尝试发送的后续条目原样放回（不增加重试计数）
                    for (int i = sentIndex; i < batch.Count; i++)
                    {
                        failed.Add(batch[i]);
                    }

                    lock (pendingActions)
                    {
                        // 仅把失败/未发条目合并回当前队列，绝不 Clear() 抹掉发送期间新入队的动作
                        foreach (var f in failed)
                        {
                            if (f.Type == "fav")
                            {
                                var existing = pendingActions.FirstOrDefault(a =>
                                    a.Type == "fav" && string.Equals(a.MaidUuid, f.MaidUuid, StringComparison.OrdinalIgnoreCase));
                                if (existing != null)
                                {
                                    existing.FavDelta += f.FavDelta;
                                    continue;
                                }
                            }
                            pendingActions.Add(f);
                        }
                        SavePendingActions();
                    }
                }
            }
            finally
            {
                flushLock.Release();
            }
        }

        private void EnqueueAction(McPendingAction action)
        {
            lock (pendingActions)
            {
                if (action.Type == "fav")
                {
                    var existing = pendingActions.FirstOrDefault(a =>
                        a.Type == "fav" && string.Equals(a.MaidUuid, action.MaidUuid, StringComparison.OrdinalIgnoreCase));
                    if (existing != null)
                    {
                        existing.FavDelta += action.FavDelta;
                        SavePendingActions();
                        return;
                    }
                }
                pendingActions.Add(action);
                SavePendingActions();
            }
        }

        private void ResetQuotaIfNewDayLocked()
        {
            string today = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (!string.Equals(dailyQuotaDate, today, StringComparison.Ordinal))
            {
                dailyQuotaDate = today;
                dailyFavSent.Clear();
                dailyPatFavSent.Clear();
            }
        }

        private int ConsumeDailySyncQuota(string maidUuid, int requested)
        {
            lock (syncLock)
            {
                return ConsumeDailySyncQuotaLocked(maidUuid, requested, saveImmediately: true);
            }
        }

        private int ConsumeDailySyncQuotaLocked(string maidUuid, int requested, bool saveImmediately)
        {
            ResetQuotaIfNewDayLocked();
            int used;
            dailyFavSent.TryGetValue(maidUuid, out used);
            int avail = Math.Max(0, DailyFavSyncCap - used);
            int take = Math.Min(avail, requested);
            if (take > 0)
            {
                dailyFavSent[maidUuid] = used + take;
                if (saveImmediately) SaveQuota();
            }
            return take;
        }

        private McSnackItem ConsumeOneSnack(string itemId)
        {
            string path = ResolvePantryPath();
            if (!File.Exists(path)) return null;

            lock (syncLock)
            {
                try
                {
                    string json = File.ReadAllText(path, Encoding.UTF8);
                    var root = CreateSerializer().Deserialize<Dictionary<string, object>>(json);
                    if (root == null) return null;
                    object itemsObj;
                    if (!root.TryGetValue("items", out itemsObj)) return null;

                    var list = new List<Dictionary<string, object>>();
                    var arr = itemsObj as object[];
                    if (arr == null)
                    {
                        var al = itemsObj as System.Collections.ArrayList;
                        if (al != null) arr = al.ToArray();
                    }
                    if (arr == null) return null;

                    McSnackItem picked = null;
                    foreach (object entry in arr)
                    {
                        var dict = entry as Dictionary<string, object>;
                        if (dict == null) continue;
                        string id = ReadStr(dict, "itemId", "");
                        int count = ReadInt(dict, "count", 0);
                        if (picked == null && string.Equals(id, itemId, StringComparison.OrdinalIgnoreCase) && count > 0)
                        {
                            picked = new McSnackItem
                            {
                                ItemId = id,
                                DisplayName = ReadStr(dict, "displayName", id),
                                Count = count - 1,
                                Nutrition = Math.Max(1, ReadInt(dict, "nutrition", 4)),
                                Saturation = Math.Max(0.1, ReadDouble(dict, "saturation", 0.4))
                            };
                            count--;
                            dict["count"] = count;
                        }
                        if (count > 0) list.Add(dict);
                    }

                    if (picked == null) return null;
                    root["items"] = list;
                    root["updatedAtUtc"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                    DesktopPetStore.WriteAllTextAtomic(path, CreateSerializer().Serialize(root));
                    return picked;
                }
                catch (Exception ex)
                {
                    DesktopPetLogger.Warn("MC同步", "扣减桌面零食库存失败", ex);
                    return null;
                }
            }
        }

        private static async Task<string> HttpRequestAsync(string method, string url, string jsonBody)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = method;
            req.Timeout = HttpTimeoutMs;
            req.ReadWriteTimeout = HttpTimeoutMs;
            // .NET Framework 4.8 中 HttpWebRequest.Timeout 对 GetRequestStreamAsync/GetResponseAsync 不生效，
            // 必须配合 CancellationTokenSource 注册 req.Abort()，避免 MC 主线程卡顿时长期挂起锁死同步。
            using (var cts = new CancellationTokenSource(HttpTimeoutMs))
            using (cts.Token.Register(() => { try { req.Abort(); } catch { } }))
            {
                if (jsonBody != null)
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(jsonBody);
                    req.ContentType = "application/json; charset=utf-8";
                    req.ContentLength = bytes.Length;
                    using (var stream = await req.GetRequestStreamAsync().ConfigureAwait(false))
                    {
                        await stream.WriteAsync(bytes, 0, bytes.Length, cts.Token).ConfigureAwait(false);
                    }
                }
                using (var resp = (HttpWebResponse)await req.GetResponseAsync().ConfigureAwait(false))
                using (var stream = resp.GetResponseStream())
                {
                    return DesktopPetAiService.ReadTextBounded(stream, 2 * 1024 * 1024);
                }
            }
        }


        private void LoadPendingActions()
        {
            try
            {
                string path = Path.Combine(DesktopPetStore.ConfigFolder, PendingFileName);
                if (!File.Exists(path)) return;
                string json = File.ReadAllText(path, Encoding.UTF8);
                var list = CreateSerializer().Deserialize<List<McPendingAction>>(json);
                if (list != null) pendingActions.AddRange(list);
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Warn("MC同步", "读取离线待同步队列失败", ex);
            }
        }

        private void SavePendingActions()
        {
            try
            {
                string path = Path.Combine(DesktopPetStore.ConfigFolder, PendingFileName);
                DesktopPetStore.WriteAllTextAtomic(path, CreateSerializer().Serialize(pendingActions));
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Warn("MC同步", "保存离线待同步队列失败", ex);
            }
        }

        private void LoadQuota()
        {
            try
            {
                string path = Path.Combine(DesktopPetStore.ConfigFolder, SyncQuotaFileName);
                if (!File.Exists(path)) return;
                var d = CreateSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path, Encoding.UTF8));
                if (d == null) return;
                dailyQuotaDate = ReadStr(d, "date", "");
                object sentObj;
                if (d.TryGetValue("sent", out sentObj) && sentObj is Dictionary<string, object> sentDict)
                {
                    foreach (var kv in sentDict)
                        dailyFavSent[kv.Key] = Convert.ToInt32(kv.Value, CultureInfo.InvariantCulture);
                }
                object patSentObj;
                if (d.TryGetValue("patSent", out patSentObj) && patSentObj is Dictionary<string, object> patSentDict)
                {
                    foreach (var kv in patSentDict)
                        dailyPatFavSent[kv.Key] = Convert.ToInt32(kv.Value, CultureInfo.InvariantCulture);
                }
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Warn("MC同步", "读取同步配额失败", ex);
            }
        }

        private void SaveQuota()
        {
            try
            {
                string path = Path.Combine(DesktopPetStore.ConfigFolder, SyncQuotaFileName);
                var root = new Dictionary<string, object>
                {
                    { "date", dailyQuotaDate },
                    { "sent", dailyFavSent },
                    { "patSent", dailyPatFavSent }
                };
                DesktopPetStore.WriteAllTextAtomic(path, CreateSerializer().Serialize(root));
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Warn("MC同步", "保存同步配额失败", ex);
            }
        }

        private void LoadOfflineHunger()
        {
            try
            {
                string path = Path.Combine(DesktopPetStore.ConfigFolder, OfflineHungerFileName);
                if (!File.Exists(path)) return;
                var d = CreateSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path, Encoding.UTF8));
                if (d == null) return;
                foreach (var kv in d)
                {
                    double v = Convert.ToDouble(kv.Value, CultureInfo.InvariantCulture);
                    offlineHungerByUuid[kv.Key] = Math.Max(0.0, Math.Min(20.0, v));
                }
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Warn("MC同步", "读取离线饱食度失败", ex);
            }
        }

        private void SaveOfflineHunger()
        {
            try
            {
                string path = Path.Combine(DesktopPetStore.ConfigFolder, OfflineHungerFileName);
                var outDict = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                lastSavedOfflineHungerInt.Clear();
                foreach (var kv in offlineHungerByUuid)
                {
                    outDict[kv.Key] = Math.Round(kv.Value, 3);
                    lastSavedOfflineHungerInt[kv.Key] = Math.Max(0, Math.Min(20, (int)Math.Round(kv.Value)));
                }
                offlineHungerDirty = false;
                lastOfflineHungerSaveUtc = DateTime.UtcNow;
                DesktopPetStore.WriteAllTextAtomic(path, CreateSerializer().Serialize(outDict));
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Warn("MC同步", "保存离线饱食度失败", ex);
            }
        }

        private static int ReadInt(Dictionary<string, object> dict, string key, int fallback)
        {
            object v;
            if (!dict.TryGetValue(key, out v) || v == null) return fallback;
            try { return Convert.ToInt32(v, CultureInfo.InvariantCulture); } catch { return fallback; }
        }

        private static double ReadDouble(Dictionary<string, object> dict, string key, double fallback)
        {
            object v;
            if (!dict.TryGetValue(key, out v) || v == null) return fallback;
            try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { return fallback; }
        }

        private static bool ReadBool(Dictionary<string, object> dict, string key, bool fallback)
        {
            object v;
            if (!dict.TryGetValue(key, out v) || v == null) return fallback;
            try { return Convert.ToBoolean(v, CultureInfo.InvariantCulture); } catch { return fallback; }
        }

        private static string ReadStr(Dictionary<string, object> dict, string key, string fallback)
        {
            object v;
            if (!dict.TryGetValue(key, out v) || v == null) return fallback;
            return v.ToString();
        }

    }
}
