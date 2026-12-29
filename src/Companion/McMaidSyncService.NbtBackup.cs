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
        private static readonly Dictionary<string, Tuple<string, DateTime, McMaidSnapshot>> BackupDatCache =
            new Dictionary<string, Tuple<string, DateTime, McMaidSnapshot>>(StringComparer.OrdinalIgnoreCase);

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
    }
}
