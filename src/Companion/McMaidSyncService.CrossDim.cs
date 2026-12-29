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
    internal sealed partial class McMaidSyncService
    {
        private DateTime cachedDiaryWriteUtc = DateTime.MinValue;
        private Dictionary<string, object> cachedDiaryRoot;
        private DateTime cachedPassportWriteUtc = DateTime.MinValue;
        private McPassportInfo cachedPassportInfo;
        private bool cachedPassportExists;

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
