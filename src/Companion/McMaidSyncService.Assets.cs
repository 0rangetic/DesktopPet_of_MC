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

    }
}
