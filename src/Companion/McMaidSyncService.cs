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
    internal sealed class McMaidSyncService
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
        private static readonly Dictionary<string, Tuple<string, DateTime, McMaidSnapshot>> BackupDatCache =
            new Dictionary<string, Tuple<string, DateTime, McMaidSnapshot>>(StringComparer.OrdinalIgnoreCase);
        private DateTime cachedDiaryWriteUtc = DateTime.MinValue;
        private Dictionary<string, object> cachedDiaryRoot;
        private DateTime cachedPassportWriteUtc = DateTime.MinValue;
        private McPassportInfo cachedPassportInfo;
        private bool cachedPassportExists;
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

        public static List<McMaidSnapshot> ScanSaveBackups(string savePath)
        {
            var list = new List<McMaidSnapshot>();
            if (string.IsNullOrWhiteSpace(savePath)) return list;

            string backupsDir = Path.Combine(savePath, "data", "maid_backups");
            if (!Directory.Exists(backupsDir)) return list;

            foreach (string playerDir in Directory.GetDirectories(backupsDir))
            {
                foreach (string maidDir in Directory.GetDirectories(playerDir))
                {
                    string maidUuid = Path.GetFileName(maidDir);
                    FileInfo latest = new DirectoryInfo(maidDir)
                        .GetFiles("*.dat")
                        .OrderByDescending(f => f.LastWriteTimeUtc)
                        .FirstOrDefault();
                    if (latest == null) continue;

                    string cacheKey = maidDir;
                    DateTime mtime = latest.LastWriteTimeUtc;
                    McMaidSnapshot snap = null;
                    lock (BackupDatCache)
                    {
                        Tuple<string, DateTime, McMaidSnapshot> hit;
                        if (BackupDatCache.TryGetValue(cacheKey, out hit) &&
                            string.Equals(hit.Item1, latest.FullName, StringComparison.OrdinalIgnoreCase) &&
                            hit.Item2 == mtime)
                        {
                            snap = hit.Item3;
                        }
                    }
                    if (snap == null)
                    {
                        snap = ParseMaidBackupDat(latest.FullName, maidUuid);
                        if (snap != null)
                        {
                            lock (BackupDatCache)
                            {
                                BackupDatCache[cacheKey] = Tuple.Create(latest.FullName, mtime, snap);
                            }
                        }
                    }
                    if (snap != null) list.Add(snap);
                }
            }
            return list;
        }

        private static McMaidSnapshot ParseMaidBackupDat(string filePath, string fallbackUuid)
        {
            try
            {
                byte[] raw;
                using (var fs = File.OpenRead(filePath))
                using (var gz = new GZipStream(fs, CompressionMode.Decompress))
                {
                    raw = DesktopPetAiService.ReadBytesBounded(gz, 32 * 1024 * 1024);
                }

                int off = 0;
                if (raw.Length < 4 || raw[0] != 10) return null;
                off = 1;
                ReadNbtString(raw, ref off); // root name
                var root = ReadNbtCompound(raw, ref off);

                int fav = GetNbtInt(root, "MaidFavorability", 0);
                int hunger = GetNbtInt(root, "MaidHunger", 0);
                double health = GetNbtDouble(root, "Health", 20.0);
                int exp = GetNbtInt(root, "MaidExperience", 0);
                string modelId = GetNbtString(root, "ModelId", "");
                bool isYsm = GetNbtInt(root, "IsYsmModel", 0) != 0;
                string ysmId = GetNbtString(root, "YsmModelId", "");
                string ysmTex = GetNbtString(root, "YsmModelTexture", "");
                string task = GetNbtString(root, "MaidTask", "");
                bool sitting = GetNbtInt(root, "Sitting", 0) != 0;
                bool isHome = GetNbtInt(root, "MaidIsHome", 0) != 0;
                string customName = ParseJsonTextName(GetNbtString(root, "CustomName", ""));
                if (string.IsNullOrWhiteSpace(customName))
                    customName = ParseJsonTextName(GetNbtString(root, "YsmModelName", ""));

                double fallbackMaxHp = 20.0 + favLevelBonusHp(ComputeFavorabilityLevel(fav));
                double maxHp = ReadNbtMaxHealth(root, fallbackMaxHp);
                double roundedHealth = Math.Round(health, 1);
                double roundedMaxHp = Math.Round(Math.Max(maxHp, roundedHealth), 1);

                return new McMaidSnapshot
                {
                    Uuid = fallbackUuid,
                    Name = customName,
                    ModelId = modelId,
                    IsYsm = isYsm,
                    YsmModelId = ysmId,
                    YsmModelTexture = ysmTex,
                    Favorability = fav,
                    FavorabilityLevel = ComputeFavorabilityLevel(fav),
                    Hunger = hunger,
                    Health = roundedHealth,
                    MaxHealth = roundedMaxHp,
                    Experience = exp,
                    Task = task,
                    Sitting = sitting,
                    IsHome = isHome,
                    FromLiveBridge = false,
                    UpdatedUtc = File.GetLastWriteTimeUtc(filePath)
                };
            }
            catch
            {
                return null;
            }
        }

        private static double favLevelBonusHp(int lv)
        {
            if (lv == 1) return 20.0;
            if (lv == 2) return 40.0;
            if (lv >= 3) return 60.0;
            return 0.0;
        }

        private static double ReadNbtMaxHealth(Dictionary<string, object> root, double fallback)
        {
            if (root == null) return fallback;
            object attrsObj;
            if (!root.TryGetValue("Attributes", out attrsObj)) return fallback;
            var attrs = attrsObj as List<object>;
            if (attrs == null) return fallback;

            foreach (var item in attrs)
            {
                var attr = item as Dictionary<string, object>;
                if (attr == null) continue;
                string name = GetNbtString(attr, "Name", "");
                if (!string.Equals(name, "minecraft:generic.max_health", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(name, "generic.max_health", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                double baseVal = GetNbtDouble(attr, "Base", fallback);
                double addSum = 0.0;
                double mulBaseSum = 0.0;
                double mulTotal = 1.0;

                object modsObj;
                if (attr.TryGetValue("Modifiers", out modsObj))
                {
                    var mods = modsObj as List<object>;
                    if (mods != null)
                    {
                        foreach (var modItem in mods)
                        {
                            var mod = modItem as Dictionary<string, object>;
                            if (mod == null) continue;
                            int op = GetNbtInt(mod, "Operation", 0);
                            double amount = GetNbtDouble(mod, "Amount", 0.0);
                            if (op == 0) addSum += amount;
                            else if (op == 1) mulBaseSum += amount;
                            else if (op == 2) mulTotal *= (1.0 + amount);
                        }
                    }
                }

                double total = (baseVal + addSum) * (1.0 + mulBaseSum) * mulTotal;
                return total > 0.0 ? total : fallback;
            }

            return fallback;
        }

        private static string ParseJsonTextName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            if (!raw.StartsWith("{", StringComparison.Ordinal)) return raw;
            try
            {
                var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(raw);
                object t;
                if (d != null && d.TryGetValue("text", out t) && t != null)
                    return t.ToString();
            }
            catch { }
            return "";
        }

        #region Minimal NBT Reader
        private static Dictionary<string, object> ReadNbtCompound(byte[] buf, ref int off)
        {
            var dict = new Dictionary<string, object>(StringComparer.Ordinal);
            while (off < buf.Length)
            {
                byte tag = buf[off++];
                if (tag == 0) break;
                string name = ReadNbtString(buf, ref off);
                dict[name] = ReadNbtPayload(tag, buf, ref off);
            }
            return dict;
        }

        private static object ReadNbtPayload(byte tag, byte[] buf, ref int off)
        {
            switch (tag)
            {
                case 1: return (sbyte)buf[off++];
                case 2: { short v = (short)((buf[off] << 8) | buf[off + 1]); off += 2; return v; }
                case 3: { int v = (buf[off] << 24) | (buf[off + 1] << 16) | (buf[off + 2] << 8) | buf[off + 3]; off += 4; return v; }
                case 4: { long v = ((long)ReadNbtIntRaw(buf, off) << 32) | (uint)ReadNbtIntRaw(buf, off + 4); off += 8; return v; }
                case 5: { byte[] tmp = { buf[off + 3], buf[off + 2], buf[off + 1], buf[off] }; off += 4; return BitConverter.ToSingle(tmp, 0); }
                case 6: { byte[] tmp = { buf[off + 7], buf[off + 6], buf[off + 5], buf[off + 4], buf[off + 3], buf[off + 2], buf[off + 1], buf[off] }; off += 8; return BitConverter.ToDouble(tmp, 0); }
                case 7: { int len = ReadNbtIntRaw(buf, off); off += 4 + len; return null; }
                case 8: return ReadNbtString(buf, ref off);
                case 9:
                {
                    byte elemTag = buf[off++];
                    int len = ReadNbtIntRaw(buf, off); off += 4;
                    if (elemTag == 10)
                    {
                        var list = new List<object>(Math.Max(0, len));
                        for (int i = 0; i < len; i++) list.Add(ReadNbtPayload(elemTag, buf, ref off));
                        return list;
                    }
                    for (int i = 0; i < len; i++) ReadNbtPayload(elemTag, buf, ref off);
                    return null;
                }
                case 10: return ReadNbtCompound(buf, ref off);
                case 11: { int len = ReadNbtIntRaw(buf, off); off += 4 + len * 4; return null; }
                case 12: { int len = ReadNbtIntRaw(buf, off); off += 4 + len * 8; return null; }
                default: return null;
            }
        }

        private static int ReadNbtIntRaw(byte[] buf, int off)
        {
            return (buf[off] << 24) | (buf[off + 1] << 16) | (buf[off + 2] << 8) | buf[off + 3];
        }

        private static string ReadNbtString(byte[] buf, ref int off)
        {
            int len = (buf[off] << 8) | buf[off + 1];
            off += 2;
            string s = Encoding.UTF8.GetString(buf, off, len);
            off += len;
            return s;
        }

        private static int GetNbtInt(Dictionary<string, object> dict, string key, int fallback)
        {
            object v;
            if (!dict.TryGetValue(key, out v) || v == null) return fallback;
            try { return Convert.ToInt32(v, CultureInfo.InvariantCulture); } catch { return fallback; }
        }

        private static double GetNbtDouble(Dictionary<string, object> dict, string key, double fallback)
        {
            object v;
            if (!dict.TryGetValue(key, out v) || v == null) return fallback;
            try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { return fallback; }
        }

        private static string GetNbtString(Dictionary<string, object> dict, string key, string fallback)
        {
            object v;
            if (!dict.TryGetValue(key, out v) || v == null) return fallback;
            return v.ToString();
        }
        #endregion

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

        private static readonly KeyValuePair<string, string>[] ModelAliases = new[]
        {
            new KeyValuePair<string, string>("winefox", "酒狐"),
            new KeyValuePair<string, string>("reimu", "灵梦"),
            new KeyValuePair<string, string>("marisa", "魔理沙"),
            new KeyValuePair<string, string>("sakuya", "咲夜"),
            new KeyValuePair<string, string>("remilia", "蕾米莉亚"),
            new KeyValuePair<string, string>("flandre", "芙兰"),
            new KeyValuePair<string, string>("koishi", "恋恋"),
            new KeyValuePair<string, string>("sanae", "早苗"),
            new KeyValuePair<string, string>("youmu", "妖梦"),
            new KeyValuePair<string, string>("yuyuko", "幽幽子"),
            new KeyValuePair<string, string>("cirno", "琪露诺")
        };

        // 车万角色性格速写，key 与 ModelAliases 对应，用于绑定后自动生成 AI 人设。
        // 未收录的角色（例如 winefox 酒狐）走通用人设，不硬编性格。
        private static readonly KeyValuePair<string, string>[] CharacterTraits = new[]
        {
            new KeyValuePair<string, string>("reimu", "博丽神社的巫女，认真负责但有点随性，偶尔爱吐槽"),
            new KeyValuePair<string, string>("marisa", "爱搞研究的魔法使，元气直率、想到就说"),
            new KeyValuePair<string, string>("sakuya", "红魔馆的女仆长，冷静利落、做事一丝不苟，偶尔冷幽默"),
            new KeyValuePair<string, string>("remilia", "红魔馆的大小姐，傲娇威严，说话带点居高临下"),
            new KeyValuePair<string, string>("flandre", "红魔馆的二小姐，天真活泼、好奇心很重"),
            new KeyValuePair<string, string>("koishi", "总是无意识的少女，天然、说话跳脱"),
            new KeyValuePair<string, string>("sanae", "守矢神社的巫女，温柔认真，偶尔有点偶像包袱"),
            new KeyValuePair<string, string>("youmu", "冥界的庭师，尽责认真、有点天然"),
            new KeyValuePair<string, string>("yuyuko", "冥界的亡灵公主，悠闲优雅、很爱吃"),
            new KeyValuePair<string, string>("cirno", "冰之妖精，元气满满、自信过头")
        };

        /// <summary>
        /// 按绑定女仆的角色生成 AI 人设。识别不到具体车万角色时，退回按女仆名生成的通用人设。
        /// 只负责「生成文本」，是否覆盖当前人设由调用方决定。
        /// </summary>
        public static bool TryBuildPersonaForMaid(McMaidSnapshot maid, out string persona, out string note)
        {
            persona = null;
            note = "";
            if (maid == null) return false;

            var keywords = new List<string>();
            AddKeyword(keywords, maid.YsmModelId);
            AddKeyword(keywords, StripNamespace(maid.ModelId));
            AddKeyword(keywords, maid.Name);

            string displayName = string.IsNullOrWhiteSpace(maid.Name) ? "" : maid.Name.Trim();

            foreach (var trait in CharacterTraits)
            {
                string zh = "";
                foreach (var alias in ModelAliases)
                {
                    if (string.Equals(alias.Key, trait.Key, StringComparison.OrdinalIgnoreCase))
                    {
                        zh = alias.Value ?? "";
                        break;
                    }
                }

                bool hit = keywords.Any(k =>
                    k.IndexOf(trait.Key, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (!string.IsNullOrEmpty(zh) && k.IndexOf(zh, StringComparison.OrdinalIgnoreCase) >= 0));
                if (!hit) continue;

                string roleName = string.IsNullOrEmpty(zh) ? trait.Key : zh;
                persona = string.Format(CultureInfo.InvariantCulture,
                    "你是用户在 Minecraft 存档里的车万女仆「{0}」（{1}），{2}。现在你住在用户的 Windows 桌面上，陪用户听歌和专注，说话简短灵动（每次回复 1-2 句、45 字以内），始终保持这个角色的语气。",
                    string.IsNullOrEmpty(displayName) ? roleName : displayName,
                    roleName,
                    trait.Value);
                note = "已按角色「" + roleName + "」自动生成人设";
                return true;
            }

            persona = string.Format(CultureInfo.InvariantCulture,
                "你是用户在 Minecraft 存档里的女仆「{0}」，性格随和、有点小脾气。现在你住在用户的 Windows 桌面上，陪用户听歌和专注，说话简短灵动（每次回复 1-2 句、45 字以内）。",
                string.IsNullOrEmpty(displayName) ? "女仆" : displayName);
            note = "未识别到具体车万角色，已按女仆名生成通用人设";
            return true;
        }

        public static bool TryResolveSkinForMaid(
            McMaidSnapshot maid,
            string savePath,
            DesktopPetConfig cfg,
            out string matchedSkinPath,
            out int matchedTexIndex,
            out string matchNote)
        {
            matchedSkinPath = null;
            matchedTexIndex = 0;
            matchNote = "";
            if (maid == null) return false;

            var keywords = new List<string>();
            AddKeyword(keywords, maid.YsmModelId);
            AddKeyword(keywords, StripNamespace(maid.ModelId));
            AddKeyword(keywords, maid.Name);

            foreach (var kw in keywords.ToList())
            {
                foreach (var alias in ModelAliases)
                {
                    if (kw.IndexOf(alias.Key, StringComparison.OrdinalIgnoreCase) >= 0) AddKeyword(keywords, alias.Value);
                    if (kw.IndexOf(alias.Value, StringComparison.OrdinalIgnoreCase) >= 0) AddKeyword(keywords, alias.Key);
                }
            }

            if (keywords.Count == 0)
            {
                matchNote = "女仆未包含可匹配的模型标识";
                return false;
            }

            var candidateFiles = new List<string>();
            var candidateDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (cfg != null)
            {
                if (!string.IsNullOrWhiteSpace(cfg.SkinPath) && File.Exists(cfg.SkinPath))
                {
                    candidateFiles.Add(cfg.SkinPath);
                    candidateDirs.Add(Path.GetDirectoryName(cfg.SkinPath));
                }
                if (cfg.Pets != null)
                {
                    foreach (var p in cfg.Pets)
                    {
                        if (p != null && !string.IsNullOrWhiteSpace(p.SkinPath) && File.Exists(p.SkinPath))
                        {
                            candidateFiles.Add(p.SkinPath);
                            candidateDirs.Add(Path.GetDirectoryName(p.SkinPath));
                        }
                    }
                }
                if (cfg.Presets != null)
                {
                    foreach (var pr in cfg.Presets)
                    {
                        if (pr != null && !string.IsNullOrWhiteSpace(pr.SkinPath) && File.Exists(pr.SkinPath))
                        {
                            candidateFiles.Add(pr.SkinPath);
                            candidateDirs.Add(Path.GetDirectoryName(pr.SkinPath));
                        }
                    }
                }
            }

            // 从存档路径向上推导 MC 版本目录，扫描 tlm_custom_pack / YSM 自定义目录
            if (!string.IsNullOrWhiteSpace(savePath))
            {
                try
                {
                    var saveDir = new DirectoryInfo(savePath.Trim());
                    var savesParent = saveDir.Parent;
                    var mcRoot = savesParent != null ? savesParent.Parent : null;
                    if (mcRoot != null && mcRoot.Exists)
                    {
                        string tlmCustom = Path.Combine(mcRoot.FullName, "tlm_custom_pack");
                        if (Directory.Exists(tlmCustom)) candidateDirs.Add(tlmCustom);
                        string ysmCustom = Path.Combine(mcRoot.FullName, "config", "yes_steve_model", "custom");
                        if (Directory.Exists(ysmCustom)) candidateDirs.Add(ysmCustom);
                    }
                }
                catch { }
            }

            // 优先从车万女仆 maid_model.json 清单精确解析（支持 winefox_blue 等共用模型+换皮变体）
            if (!string.IsNullOrWhiteSpace(maid.ModelId) &&
                TryResolveFromMaidModelManifest(maid, candidateDirs, out matchedSkinPath, out matchedTexIndex, out matchNote))
            {
                return true;
            }

            foreach (string dir in candidateDirs)
            {
                try
                {
                    if (!Directory.Exists(dir)) continue;
                    bool isModModelPackDir =
                        dir.IndexOf("tlm_custom_pack", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        dir.IndexOf("yes_steve_model", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        dir.IndexOf(Path.DirectorySeparatorChar + "touhou_little_maid" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) >= 0;

                    foreach (string f in Directory.GetFiles(dir, "*.bbmodel", SearchOption.AllDirectories))
                        candidateFiles.Add(f);

                    foreach (string f in Directory.GetFiles(dir, "*.json", SearchOption.AllDirectories))
                    {
                        string fname = Path.GetFileName(f);
                        if (string.Equals(fname, "maid_model.json", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(fname, "maid_chair.json", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(fname, "maid_sound.json", StringComparison.OrdinalIgnoreCase))
                            continue;
                        if (f.IndexOf(Path.DirectorySeparatorChar + "models" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) >= 0)
                            candidateFiles.Add(f);
                    }

                    // 不把车万女仆/YSM 模型包内的 UV 贴图 .png 当成 64x64 玩家皮肤候选
                    if (!isModModelPackDir)
                    {
                        foreach (string f in Directory.GetFiles(dir, "*.png", SearchOption.AllDirectories))
                            candidateFiles.Add(f);
                    }
                }
                catch { }
            }

            var dedup = candidateFiles
                .Where(f => !string.IsNullOrWhiteSpace(f) && File.Exists(f))
                .Where(f => !(f.EndsWith(".png", StringComparison.OrdinalIgnoreCase) &&
                              (f.IndexOf("tlm_custom_pack", StringComparison.OrdinalIgnoreCase) >= 0 ||
                               f.IndexOf("yes_steve_model", StringComparison.OrdinalIgnoreCase) >= 0)))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(f => f.EndsWith(".bbmodel", StringComparison.OrdinalIgnoreCase) ? 2
                    : f.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .ToList();

            string matchedFile = dedup.FirstOrDefault(file =>
            {
                string fileName = Path.GetFileNameWithoutExtension(file);
                return keywords.Any(k => string.Equals(fileName, k, StringComparison.OrdinalIgnoreCase));
            }) ?? dedup.FirstOrDefault(file =>
            {
                string fileName = Path.GetFileNameWithoutExtension(file);
                return keywords.Any(k => fileName.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0);
            });

            if (!string.IsNullOrEmpty(matchedFile))
            {
                matchedSkinPath = matchedFile;
                if (BedrockModelLoader.IsBedrockModelFile(matchedFile) && !string.IsNullOrWhiteSpace(maid.YsmModelTexture))
                {
                    try
                    {
                        var modelData = BedrockModelLoader.LoadModel(matchedFile);
                        if (modelData != null && modelData.TextureNames.Count > 0)
                        {
                            string texKey = Path.GetFileNameWithoutExtension(StripNamespace(maid.YsmModelTexture));
                            for (int i = 0; i < modelData.TextureNames.Count; i++)
                            {
                                if (modelData.TextureNames[i].IndexOf(texKey, StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    matchedTexIndex = i;
                                    break;
                                }
                            }
                        }
                    }
                    catch { }
                }
                matchNote = "已自动同步皮肤：" + Path.GetFileName(matchedFile);
                return true;
            }

            matchNote = "未在本地或 MC 自定义包中找到匹配「" + keywords[0] + "」的皮肤文件，保留当前皮肤";
            return false;
        }

        private static bool TryResolveFromMaidModelManifest(
            McMaidSnapshot maid,
            IEnumerable<string> candidateDirs,
            out string matchedSkinPath,
            out int matchedTexIndex,
            out string matchNote)
        {
            matchedSkinPath = null;
            matchedTexIndex = 0;
            matchNote = "";
            if (maid == null || string.IsNullOrWhiteSpace(maid.ModelId) || candidateDirs == null) return false;

            string targetModelId = maid.ModelId.Trim();
            var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var manifestPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string dir in candidateDirs)
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;
                    foreach (string f in Directory.GetFiles(dir, "maid_model.json", SearchOption.AllDirectories))
                        manifestPaths.Add(f);
                }
                catch { }
            }

            foreach (string manifestPath in manifestPaths)
            {
                try
                {
                    string json = File.ReadAllText(manifestPath, Encoding.UTF8);
                    var root = CreateSerializer().Deserialize<Dictionary<string, object>>(json);
                    if (root == null) continue;
                    object listObj;
                    if (!root.TryGetValue("model_list", out listObj)) continue;
                    var modelList = listObj as object[];
                    if (modelList == null)
                    {
                        var al = listObj as System.Collections.ArrayList;
                        if (al != null) modelList = al.ToArray();
                    }
                    if (modelList == null) continue;

                    string nsDir = Path.GetDirectoryName(manifestPath);
                    string defaultNs = !string.IsNullOrEmpty(nsDir) ? Path.GetFileName(nsDir) : "";
                    string assetsDir = !string.IsNullOrEmpty(nsDir) ? Path.GetDirectoryName(nsDir) : "";
                    if (string.IsNullOrEmpty(assetsDir) || !Directory.Exists(assetsDir)) continue;

                    foreach (var entryObj in modelList)
                    {
                        var entry = entryObj as Dictionary<string, object>;
                        if (entry == null) continue;
                        string entryId = GetDictStr(entry, "model_id");
                        if (!string.Equals(entryId, targetModelId, StringComparison.OrdinalIgnoreCase)) continue;

                        string rawModelRef = GetDictStr(entry, "model");
                        string modelPath = ResolveResourceRefPath(assetsDir, defaultNs, rawModelRef,
                            "models/entity/" + StripNamespace(entryId) + ".json");
                        if (string.IsNullOrEmpty(modelPath) || !File.Exists(modelPath)) continue;

                        string rawTexRef = GetDictStr(entry, "texture");
                        string texFileName = !string.IsNullOrWhiteSpace(rawTexRef)
                            ? Path.GetFileName(StripNamespace(rawTexRef).Replace('/', Path.DirectorySeparatorChar))
                            : StripNamespace(entryId) + ".png";

                        matchedSkinPath = modelPath;
                        matchedTexIndex = 0;

                        try
                        {
                            var modelData = BedrockModelLoader.LoadModel(modelPath);
                            if (modelData != null && modelData.TextureNames.Count > 0)
                            {
                                for (int i = 0; i < modelData.TextureNames.Count; i++)
                                {
                                    if (string.Equals(modelData.TextureNames[i], texFileName, StringComparison.OrdinalIgnoreCase))
                                    {
                                        matchedTexIndex = i;
                                        break;
                                    }
                                }
                            }
                        }
                        catch { }

                        matchNote = "已自动同步皮肤：" + Path.GetFileName(modelPath) +
                            (matchedTexIndex > 0 ? "（" + texFileName + "）" : "");
                        return true;
                    }
                }
                catch { }
            }

            return false;
        }

        private static string GetDictStr(Dictionary<string, object> dict, string key)
        {
            object v;
            return dict != null && dict.TryGetValue(key, out v) && v != null ? v.ToString().Trim() : "";
        }

        private static string ResolveResourceRefPath(string assetsDir, string defaultNs, string resourceRef, string fallbackRelPath)
        {
            string ns = defaultNs;
            string rel = fallbackRelPath;
            if (!string.IsNullOrWhiteSpace(resourceRef))
            {
                int colon = resourceRef.IndexOf(':');
                if (colon >= 0)
                {
                    ns = resourceRef.Substring(0, colon).Trim();
                    rel = resourceRef.Substring(colon + 1).Trim();
                }
                else
                {
                    rel = resourceRef.Trim();
                }
            }
            if (string.IsNullOrEmpty(ns) || string.IsNullOrEmpty(rel)) return null;
            return Path.Combine(assetsDir, ns, rel.Replace('/', Path.DirectorySeparatorChar));
        }

        private static string StripNamespace(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return "";
            int idx = id.IndexOf(':');
            return idx >= 0 ? id.Substring(idx + 1).Trim() : id.Trim();
        }

        private static void AddKeyword(List<string> list, string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return;
            string s = raw.Trim();
            if (s.Length < 2) return;
            if (!list.Any(x => string.Equals(x, s, StringComparison.OrdinalIgnoreCase)))
                list.Add(s);
        }

        private static readonly Dictionary<string, System.Windows.Media.Imaging.BitmapImage> itemIconCache =
            new Dictionary<string, System.Windows.Media.Imaging.BitmapImage>(StringComparer.OrdinalIgnoreCase);

        public static System.Windows.Media.Imaging.BitmapImage TryGetCachedMcItemIcon(string itemId, out bool isCached)
        {
            if (string.IsNullOrWhiteSpace(itemId))
            {
                isCached = true;
                return null;
            }
            lock (itemIconCache)
            {
                System.Windows.Media.Imaging.BitmapImage cached;
                if (itemIconCache.TryGetValue(itemId, out cached))
                {
                    isCached = true;
                    return cached;
                }
            }
            isCached = false;
            return null;
        }

        public static void PreloadMcItemIcons(IEnumerable<string> itemIds, string savePath)
        {
            if (itemIds == null) return;

            var missing = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            lock (itemIconCache)
            {
                foreach (string id in itemIds)
                {
                    if (string.IsNullOrWhiteSpace(id) || !seen.Add(id)) continue;
                    if (!itemIconCache.ContainsKey(id)) missing.Add(id);
                }
            }
            if (missing.Count == 0) return;

            var loadedMap = new Dictionary<string, System.Windows.Media.Imaging.BitmapImage>(StringComparer.OrdinalIgnoreCase);
            foreach (string id in missing) loadedMap[id] = null;

            try
            {
                if (!string.IsNullOrWhiteSpace(savePath))
                {
                    var saveDir = new DirectoryInfo(savePath.Trim());
                    var savesParent = saveDir.Parent;
                    var mcRoot = savesParent != null ? savesParent.Parent : null;
                    if (mcRoot != null && mcRoot.Exists)
                    {
                        string jarPath = Path.Combine(mcRoot.FullName, mcRoot.Name + ".jar");
                        if (!File.Exists(jarPath))
                        {
                            jarPath = Directory.GetFiles(mcRoot.FullName, "*.jar").FirstOrDefault();
                        }
                        if (!string.IsNullOrEmpty(jarPath) && File.Exists(jarPath))
                        {
                            using (var fs = File.OpenRead(jarPath))
                            using (var zip = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Read))
                            {
                                foreach (string id in missing)
                                {
                                    string cleanName = StripNamespace(id);
                                    if (string.IsNullOrEmpty(cleanName)) continue;
                                    if (string.Equals(cleanName, "enchanted_golden_apple", StringComparison.OrdinalIgnoreCase))
                                        cleanName = "golden_apple";

                                    string entryPath = "assets/minecraft/textures/item/" + cleanName + ".png";
                                    var entry = zip.GetEntry(entryPath);
                                    if (entry == null) continue;

                                    using (var es = entry.Open())
                                    using (var ms = new MemoryStream(DesktopPetAiService.ReadBytesBounded(es, 2 * 1024 * 1024)))
                                    {
                                        var bmp = new System.Windows.Media.Imaging.BitmapImage();
                                        bmp.BeginInit();
                                        bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                                        bmp.StreamSource = ms;
                                        bmp.EndInit();
                                        bmp.Freeze();
                                        loadedMap[id] = bmp;
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            lock (itemIconCache)
            {
                foreach (var kv in loadedMap)
                {
                    itemIconCache[kv.Key] = kv.Value;
                }
            }
        }

        public static System.Windows.Media.Imaging.BitmapImage TryLoadMcItemIcon(string itemId, string savePath)
        {
            if (string.IsNullOrWhiteSpace(itemId)) return null;
            bool isCached;
            var cached = TryGetCachedMcItemIcon(itemId, out isCached);
            if (isCached) return cached;

            PreloadMcItemIcons(new[] { itemId }, savePath);
            return TryGetCachedMcItemIcon(itemId, out isCached);
        }

        public static string GetFallbackFoodEmoji(string itemId)
        {
            string s = (itemId ?? "").ToLowerInvariant();
            if (s.Contains("apple")) return "🍎";
            if (s.Contains("cake") || s.Contains("pie")) return "🍰";
            if (s.Contains("bread")) return "🍞";
            if (s.Contains("cookie")) return "🍪";
            if (s.Contains("carrot")) return "🥕";
            if (s.Contains("melon")) return "🍉";
            if (s.Contains("berry") || s.Contains("berries")) return "🫐";
            if (s.Contains("potato")) return "🥔";
            if (s.Contains("cod") || s.Contains("salmon") || s.Contains("fish")) return "🐟";
            if (s.Contains("stew") || s.Contains("soup")) return "🥣";
            if (s.Contains("honey") || s.Contains("sugar")) return "🍯";
            if (s.Contains("beef") || s.Contains("pork") || s.Contains("mutton") || s.Contains("chicken") || s.Contains("rabbit") || s.Contains("steak")) return "🍖";
            return "🍱";
        }

        // ==================== 跨次元日记与原创Buff ====================

        private const string CrossDiaryFileName = "mc-cross-diary.json";
        private const string CrossDiaryReadFileName = "mc-cross-diary-read.txt";
        private readonly object diaryLock = new object();

        private static string CrossDiaryDir
        {
            get { return DesktopPetStore.ConfigFolder; }
        }

        private static string CrossDiaryPath
        {
            get { return Path.Combine(CrossDiaryDir, CrossDiaryFileName); }
        }

        private static string CrossDiaryReadPath
        {
            get { return Path.Combine(CrossDiaryDir, CrossDiaryReadFileName); }
        }

        public async Task QueueDesktopBlessingAsync(string blessingType, int durationSec, string desktopNote)
        {
            if (string.IsNullOrWhiteSpace(blessingType) || durationSec <= 0) return;

            bool sentLive = false;
            try
            {
                string payload = CreateSerializer().Serialize(new Dictionary<string, object>
                {
                    { "type", blessingType.Trim() },
                    { "durationSec", durationSec },
                    { "note", desktopNote ?? "" }
                });
                string resp = await HttpRequestAsync("POST", BridgeBaseUrl + "/bless", payload).ConfigureAwait(false);
                if (!string.IsNullOrEmpty(resp) && resp.IndexOf("\"ok\":true", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    sentLive = true;
                }
            }
            catch { }

            if (sentLive) return;

            // 离线或桥接暂未升级时写入共享 JSON，待玩家下次进 MC 自动发放
            lock (diaryLock)
            {
                var root = LoadCrossDiaryRawUnlocked();
                var blessings = GetOrCreateList(root, "pendingBlessings");
                blessings.Add(new Dictionary<string, object>
                {
                    { "type", blessingType.Trim() },
                    { "durationSec", durationSec },
                    { "reason", desktopNote ?? "" }
                });
                if (blessings.Count > 10) blessings.RemoveAt(0);

                if (!string.IsNullOrWhiteSpace(desktopNote))
                {
                    AppendDesktopNoteUnlocked(root, desktopNote.Trim());
                }
                SaveCrossDiaryRawUnlocked(root);
            }
        }

        public void RecordDesktopNote(string note)
        {
            if (string.IsNullOrWhiteSpace(note)) return;
            lock (diaryLock)
            {
                var root = LoadCrossDiaryRawUnlocked();
                AppendDesktopNoteUnlocked(root, note.Trim());
                SaveCrossDiaryRawUnlocked(root);
            }
        }

        public async Task<List<McFootprintItem>> PullNewMcFootprintsAsync()
        {
            List<McFootprintItem> all = null;
            if (IsMcOnline)
            {
                try
                {
                    string json = await HttpRequestAsync("GET", BridgeBaseUrl + "/diary", null).ConfigureAwait(false);
                    if (!string.IsNullOrEmpty(json))
                    {
                        var obj = CreateSerializer().Deserialize<Dictionary<string, object>>(json);
                        if (obj != null && obj.TryGetValue("footprints", out object fpObj))
                        {
                            all = ParseFootprints(fpObj);
                        }
                    }
                }
                catch { }
            }

            if (all == null)
            {
                lock (diaryLock)
                {
                    var root = LoadCrossDiaryRawUnlocked();
                    if (root.TryGetValue("mcFootprints", out object fpObj))
                    {
                        all = ParseFootprints(fpObj);
                    }
                }
            }

            if (all == null || all.Count == 0) return new List<McFootprintItem>();

            string lastSeenTime = "";
            try
            {
                if (File.Exists(CrossDiaryReadPath))
                    lastSeenTime = (File.ReadAllText(CrossDiaryReadPath, Encoding.UTF8) ?? "").Trim();
            }
            catch { }

            var fresh = new List<McFootprintItem>();
            string newestTime = lastSeenTime;
            foreach (var item in all)
            {
                if (string.IsNullOrWhiteSpace(item.Summary)) continue;
                if (string.IsNullOrEmpty(lastSeenTime) || string.CompareOrdinal(item.Time ?? "", lastSeenTime) > 0)
                {
                    fresh.Add(item);
                    if (string.CompareOrdinal(item.Time ?? "", newestTime) > 0)
                        newestTime = item.Time ?? "";
                }
            }

            if (fresh.Count > 0 && !string.IsNullOrEmpty(newestTime))
            {
                try
                {
                    Directory.CreateDirectory(CrossDiaryDir);
                    File.WriteAllText(CrossDiaryReadPath, newestTime, Encoding.UTF8);
                }
                catch { }
            }

            return fresh;
        }

        public string DescribeCrossDiaryForAi()
        {
            List<McFootprintItem> all = null;
            lock (diaryLock)
            {
                var root = LoadCrossDiaryRawUnlocked();
                if (root.TryGetValue("mcFootprints", out object fpObj))
                {
                    all = ParseFootprints(fpObj);
                }
            }
            if (all == null || all.Count == 0) return null;

            int start = Math.Max(0, all.Count - 3);
            var sb = new StringBuilder();
            for (int i = start; i < all.Count; i++)
            {
                if (sb.Length > 0) sb.Append("；");
                sb.Append(all[i].Summary);
            }
            return sb.Length > 0 ? "[MC跨次元记忆] 最近发生过：" + sb : null;
        }

        private Dictionary<string, object> LoadCrossDiaryRawUnlocked()
        {
            try
            {
                if (File.Exists(CrossDiaryPath))
                {
                    DateTime mtime = File.GetLastWriteTimeUtc(CrossDiaryPath);
                    if (cachedDiaryRoot != null && mtime == cachedDiaryWriteUtc)
                        return cachedDiaryRoot;
                    string raw = File.ReadAllText(CrossDiaryPath, Encoding.UTF8);
                    var dict = CreateSerializer().Deserialize<Dictionary<string, object>>(raw);
                    if (dict != null)
                    {
                        cachedDiaryRoot = dict;
                        cachedDiaryWriteUtc = mtime;
                        return dict;
                    }
                }
                else
                {
                    cachedDiaryRoot = null;
                    cachedDiaryWriteUtc = DateTime.MinValue;
                }
            }
            catch { }
            return new Dictionary<string, object>();
        }

        private void SaveCrossDiaryRawUnlocked(Dictionary<string, object> root)
        {
            try
            {
                root["updatedAt"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                DesktopPetStore.WriteAllTextAtomic(CrossDiaryPath, CreateSerializer().Serialize(root));
                cachedDiaryRoot = root;
                cachedDiaryWriteUtc = File.GetLastWriteTimeUtc(CrossDiaryPath);
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Warn("MC同步", "保存跨次元日记失败", ex);
            }
        }

        private static System.Collections.ArrayList GetOrCreateList(Dictionary<string, object> root, string key)
        {
            if (root.TryGetValue(key, out object obj) && obj is System.Collections.ArrayList arr) return arr;
            var created = new System.Collections.ArrayList();
            root[key] = created;
            return created;
        }

        private static void AppendDesktopNoteUnlocked(Dictionary<string, object> root, string note)
        {
            var notes = GetOrCreateList(root, "desktopNotes");
            notes.Add(note);
            while (notes.Count > 5) notes.RemoveAt(0);
        }

        private static List<McFootprintItem> ParseFootprints(object fpObj)
        {
            var result = new List<McFootprintItem>();
            if (!(fpObj is System.Collections.IEnumerable seq)) return result;
            foreach (var el in seq)
            {
                if (!(el is Dictionary<string, object> d)) continue;
                string time = d.TryGetValue("time", out object tObj) ? Convert.ToString(tObj, CultureInfo.InvariantCulture) : "";
                string track = d.TryGetValue("track", out object trObj) ? Convert.ToString(trObj, CultureInfo.InvariantCulture) : "home";
                string summary = d.TryGetValue("summary", out object sObj) ? Convert.ToString(sObj, CultureInfo.InvariantCulture) : "";
                if (!string.IsNullOrWhiteSpace(summary))
                {
                    result.Add(new McFootprintItem { Time = time ?? "", Track = track ?? "home", Summary = summary });
                }
            }
            return result;
        }

        private static string PassportPath
        {
            get { return Path.Combine(CrossDiaryDir, "maid-passport.json"); }
        }

        public McPassportInfo ReadPassport()
        {
            try
            {
                if (!File.Exists(PassportPath))
                {
                    cachedPassportExists = false;
                    cachedPassportInfo = null;
                    cachedPassportWriteUtc = DateTime.MinValue;
                    return null;
                }
                DateTime mtime = File.GetLastWriteTimeUtc(PassportPath);
                if (cachedPassportExists && mtime == cachedPassportWriteUtc)
                    return cachedPassportInfo;
                string raw = File.ReadAllText(PassportPath, Encoding.UTF8);
                var dict = CreateSerializer().Deserialize<Dictionary<string, object>>(raw);
                if (dict == null) return null;
                var info = new McPassportInfo
                {
                    Version = ReadInt(dict, "version", 1),
                    Status = ReadStr(dict, "status", ""),
                    MaidName = ReadStr(dict, "maidName", ""),
                    ModelId = ReadStr(dict, "modelId", ""),
                    IsYsm = ReadBool(dict, "isYsm", false),
                    YsmModelId = ReadStr(dict, "ysmModelId", ""),
                    Favorability = ReadInt(dict, "favorability", 0),
                    Experience = ReadInt(dict, "experience", 0),
                    SourceWorld = ReadStr(dict, "sourceWorld", ""),
                    ExportedAt = ReadStr(dict, "exportedAt", ""),
                    ConsumedAt = ReadStr(dict, "consumedAt", ""),
                    TargetWorld = ReadStr(dict, "targetWorld", ""),
                    McVersion = ReadStr(dict, "mcVersion", ""),
                    TlmVersion = ReadStr(dict, "tlmVersion", "")
                };
                cachedPassportExists = true;
                cachedPassportWriteUtc = mtime;
                cachedPassportInfo = info;
                return info;
            }
            catch
            {
                return null;
            }
        }

        public Task<McPassportActionResult> ExportPassportAsync()
        {
            return PostPassportActionAsync("/passport/export");
        }

        public Task<McPassportActionResult> ImportPassportAsync()
        {
            return PostPassportActionAsync("/passport/import");
        }

        private async Task<McPassportActionResult> PostPassportActionAsync(string path)
        {
            try
            {
                string raw = await HttpRequestAsync("POST", BridgeBaseUrl + path, "{}").ConfigureAwait(false);
                var dict = CreateSerializer().Deserialize<Dictionary<string, object>>(raw);
                if (dict == null)
                {
                    return new McPassportActionResult { Ok = false, Message = "桥接返回了空响应。" };
                }
                bool ok = ReadBool(dict, "ok", false);
                string msg = ok ? ReadStr(dict, "message", "") : ReadStr(dict, "error", "");
                if (string.IsNullOrWhiteSpace(msg)) msg = ReadStr(dict, "message", "");
                var blockers = new List<string>();
                if (dict.TryGetValue("blockers", out object bObj) && bObj is System.Collections.IEnumerable seq)
                {
                    foreach (var item in seq)
                    {
                        string s = Convert.ToString(item, CultureInfo.InvariantCulture);
                        if (!string.IsNullOrWhiteSpace(s)) blockers.Add(s);
                    }
                }
                return new McPassportActionResult { Ok = ok, Message = msg ?? "", Blockers = blockers };
            }
            catch
            {
                return new McPassportActionResult
                {
                    Ok = false,
                    Message = "MC 未运行或桥接 Mod 未加载（请确认已安装 desktoppet-bridge-1.2.0.jar 并进入存档）。"
                };
            }
        }

        public sealed class McHomeSnapshotResult
        {
            public bool Ok { get; set; }
            public string Message { get; set; } = "";
            public string FilePath { get; set; } = "";
            public int BlockCount { get; set; }
            public string SizeLabel { get; set; } = "";
            public string MaidName { get; set; } = "";
        }

        public static string HomeSnapshotPath
        {
            get { return Path.Combine(DesktopPetStore.ConfigFolder, "home-snapshot.json"); }
        }

        public async Task<string> ProbeStatusAsync()
        {
            try
            {
                string raw = await HttpRequestAsync("GET", BridgeBaseUrl + "/status", null).ConfigureAwait(false);
                return string.IsNullOrWhiteSpace(raw) ? "空响应" : raw;
            }
            catch (Exception ex)
            {
                return "未连接: " + ex.Message;
            }
        }

        public async Task<McHomeSnapshotResult> CaptureHomeSnapshotAsync(string maidUuid, int radius = 4)
        {
            try
            {
                var body = new Dictionary<string, object>
                {
                    { "maidUuid", maidUuid ?? "" },
                    { "radius", Math.Max(2, Math.Min(5, radius)) }
                };
                string raw = await HttpRequestAsync("POST", BridgeBaseUrl + "/home/snapshot", CreateSerializer().Serialize(body)).ConfigureAwait(false);
                var dict = CreateSerializer().Deserialize<Dictionary<string, object>>(raw);
                if (dict == null)
                {
                    return new McHomeSnapshotResult { Ok = false, Message = "桥接返回空响应。" };
                }
                bool ok = ReadBool(dict, "ok", false);
                string msg = ok ? ReadStr(dict, "message", "") : ReadStr(dict, "error", "");
                if (string.IsNullOrWhiteSpace(msg)) msg = ReadStr(dict, "message", "");
                string path = ReadStr(dict, "path", HomeSnapshotPath);
                if (string.IsNullOrWhiteSpace(path)) path = HomeSnapshotPath;
                return new McHomeSnapshotResult
                {
                    Ok = ok,
                    Message = msg ?? "",
                    FilePath = path,
                    BlockCount = ReadInt(dict, "blockCount", 0),
                    SizeLabel = ReadStr(dict, "size", ""),
                    MaidName = ReadStr(dict, "maidName", "")
                };
            }
            catch
            {
                if (File.Exists(HomeSnapshotPath))
                {
                    return new McHomeSnapshotResult
                    {
                        Ok = false,
                        Message = "MC 未在线，无法实时扫描（本地保留有上次拓印快照）。",
                        FilePath = HomeSnapshotPath
                    };
                }
                return new McHomeSnapshotResult
                {
                    Ok = false,
                    Message = "MC 未运行或桥接 Mod 未加载（需要 desktoppet-bridge-1.2.0.jar）。"
                };
            }
        }

        public void DebugResetPatCooldown()
        {
            lock (syncLock)
            {
                lastPatFavUtc.Clear();
                dailyPatFavSent.Clear();
                dailyFavSent.Clear();
                SaveQuota();
            }
        }

        public void DebugInjectFootprint(string track, string summary)
        {
            if (string.IsNullOrWhiteSpace(summary)) return;
            lock (diaryLock)
            {
                try
                {
                    var root = LoadCrossDiaryRawUnlocked();
                    var fps = GetOrCreateList(root, "mcFootprints");
                    fps.Add(new Dictionary<string, object>
                    {
                        { "time", DateTime.UtcNow.ToString("O") },
                        { "track", string.IsNullOrWhiteSpace(track) ? "home" : track },
                        { "summary", summary.Trim() }
                    });
                    while (fps.Count > 12) fps.RemoveAt(0);
                    SaveCrossDiaryRawUnlocked(root);
                }
                catch (Exception ex)
                {
                    DesktopPetLogger.Warn("MC同步", "注入调试足迹失败", ex);
                }
            }
        }

        public List<string> GetRecentFootprintSummaries()
        {
            var res = new List<string>();
            lock (diaryLock)
            {
                try
                {
                    var root = LoadCrossDiaryRawUnlocked();
                    var fps = GetOrCreateList(root, "mcFootprints");
                    foreach (var item in fps)
                    {
                        if (item is Dictionary<string, object> d)
                        {
                            string s = ReadStr(d, "summary", "");
                            if (!string.IsNullOrWhiteSpace(s)) res.Add(s);
                        }
                    }
                }
                catch { }
            }
            return res;
        }

        public async Task<bool> SendLetterToMcAsync(string id, string title, string author, List<string> pages, string reason)
        {
            try
            {
                var body = new Dictionary<string, object>
                {
                    { "id", id ?? Guid.NewGuid().ToString("N") },
                    { "title", title ?? "跨次元来信" },
                    { "author", author ?? "桌面伴侣" },
                    { "pages", pages ?? new List<string>() },
                    { "reason", reason ?? "" }
                };
                string raw = await HttpRequestAsync("POST", BridgeBaseUrl + "/letters/send", CreateSerializer().Serialize(body)).ConfigureAwait(false);
                var dict = CreateSerializer().Deserialize<Dictionary<string, object>>(raw);
                return dict != null && ReadBool(dict, "ok", false);
            }
            catch
            {
                return false;
            }
        }
    }
}
