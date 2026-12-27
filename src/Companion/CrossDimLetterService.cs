using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace DesktopPet.Wpf
{
    internal sealed class CrossDimLetterRecord
    {
        public string Id { get; set; } = "";
        public string Title { get; set; } = "";
        public string Author { get; set; } = "";
        public List<string> Pages { get; set; } = new List<string>();
        public string CreatedAt { get; set; } = "";
        public bool ReadByDesktop { get; set; }
    }

    internal sealed class CrossDimLetterSyncResult
    {
        public List<CrossDimLetterRecord> FromMcLetters { get; set; } = new List<CrossDimLetterRecord>();
        public List<string> SentDesktopReplies { get; set; } = new List<string>();
    }

    /// <summary>
    /// 双端《成书》手信服务：
    /// 1) 内部在 ConfigFolder\letters\ 持久留档；
    /// 2) 用户勾选开启后在 Windows 桌面创建带 MC 成书像素图标的「DeskCraft 次元信箱」；
    /// 3) 与 Mod 共享 mc-letters.json 实现离线/在线双向投递原版 written_book。
    /// </summary>
    internal sealed class CrossDimLetterService
    {
        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

        private const uint SHCNE_ASSOCCHANGED = 0x08000000;

        private readonly object syncLock = new object();
        private readonly JavaScriptSerializer serializer = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
        private DateTime cachedLettersWriteUtc = DateTime.MinValue;
        private Dictionary<string, object> cachedLettersRoot;
        private DateTime cachedSyncStateWriteUtc = DateTime.MinValue;
        private SyncStateData cachedSyncState;
        private string cachedDesktopBoxPath;
        private bool cachedDesktopBoxChecked;
        private bool cachedDesktopBoxExists;

        internal static string LettersBackupFolder
        {
            get { return Path.Combine(DesktopPetStore.ConfigFolder, "letters"); }
        }

        internal static string WrittenBookIconPath
        {
            get { return Path.Combine(DesktopPetStore.ConfigFolder, "assets", "written_book.ico"); }
        }

        internal static string DesktopLetterBoxFolder
        {
            get
            {
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                string name = Program.DebugSandboxMode ? "DeskCraft 次元信箱 (Debug)" : "DeskCraft 次元信箱";
                return Path.Combine(desktop, name);
            }
        }

        private static string SharedLettersJsonPath
        {
            get { return Path.Combine(DesktopPetStore.ConfigFolder, "mc-letters.json"); }
        }

        private static string SyncStateJsonPath
        {
            get { return Path.Combine(DesktopPetStore.ConfigFolder, "letter-sync-state.json"); }
        }

        /// <summary>生成 32x32 像素风 MC《成书》图标（PNG-in-ICO）。</summary>
        internal static string EnsureWrittenBookIcon()
        {
            string icoPath = WrittenBookIconPath;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(icoPath));
                if (File.Exists(icoPath) && new FileInfo(icoPath).Length > 100)
                {
                    return icoPath;
                }

                using (var bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
                using (var g = Graphics.FromImage(bmp))
                {
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.Clear(Color.Transparent);

                    // 16x16 像素网格放大 2x 绘制（每格 2x2 px）
                    Action<int, int, int, int, Color> px = (x, y, w, h, c) =>
                    {
                        using (var br = new SolidBrush(c))
                            g.FillRectangle(br, x * 2, y * 2, w * 2, h * 2);
                    };

                    Color outline = Color.FromArgb(255, 62, 22, 18);
                    Color cover = Color.FromArgb(255, 134, 46, 38);
                    Color coverLight = Color.FromArgb(255, 168, 62, 50);
                    Color spine = Color.FromArgb(255, 229, 179, 64);
                    Color page = Color.FromArgb(255, 250, 244, 228);
                    Color pageEdge = Color.FromArgb(255, 214, 202, 176);
                    Color feather = Color.FromArgb(255, 124, 232, 255);
                    Color featherTip = Color.FromArgb(255, 235, 252, 255);

                    // 书本外轮廓与封面
                    px(2, 3, 10, 11, outline);
                    px(3, 4, 8, 9, cover);
                    px(4, 4, 6, 2, coverLight);
                    // 烫金书脊与角饰
                    px(3, 4, 2, 9, spine);
                    px(9, 4, 2, 2, spine);
                    px(9, 11, 2, 2, spine);
                    // 右下书页厚度
                    px(5, 11, 6, 2, page);
                    px(5, 12, 6, 1, pageEdge);
                    px(11, 5, 1, 7, page);
                    // 鹅毛笔点缀（代表手信/成书）
                    px(10, 2, 4, 2, featherTip);
                    px(9, 4, 4, 2, feather);
                    px(8, 6, 3, 2, feather);
                    px(7, 8, 2, 2, spine);

                    using (var pngMs = new MemoryStream())
                    {
                        bmp.Save(pngMs, ImageFormat.Png);
                        byte[] pngBytes = pngMs.ToArray();

                        using (var fs = new FileStream(icoPath, FileMode.Create, FileAccess.Write, FileShare.Read))
                        using (var bw = new BinaryWriter(fs))
                        {
                            // ICONDIR
                            bw.Write((ushort)0); // reserved
                            bw.Write((ushort)1); // type = 1 (ICO)
                            bw.Write((ushort)1); // count = 1
                            // ICONDIRENTRY
                            bw.Write((byte)32);  // width
                            bw.Write((byte)32);  // height
                            bw.Write((byte)0);   // colors
                            bw.Write((byte)0);   // reserved
                            bw.Write((ushort)1); // planes
                            bw.Write((ushort)32);// bpp
                            bw.Write((uint)pngBytes.Length);
                            bw.Write((uint)22);  // offset = 6 + 16
                            bw.Write(pngBytes);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Warn("成书手信", "生成像素成书图标失败", ex);
            }
            return icoPath;
        }

        /// <summary>启用时在桌面创建带《成书》图标的「DeskCraft 次元信箱」文件夹。</summary>
        internal void EnsureDesktopLetterBox(bool enabled)
        {
            Directory.CreateDirectory(LettersBackupFolder);
            if (!enabled) return;

            try
            {
                string boxDir = DesktopLetterBoxFolder;
                Directory.CreateDirectory(boxDir);
                string icoPath = EnsureWrittenBookIcon();
                string iniPath = Path.Combine(boxDir, "desktop.ini");

                string iniContent = "[.ShellClassInfo]\r\n" +
                                    "IconResource=" + icoPath + ",0\r\n" +
                                    "InfoTip=DeskCraft 跨次元《成书》手信箱（放入“回信*.txt”可同步寄往MC）\r\n";

                if (File.Exists(iniPath))
                {
                    File.SetAttributes(iniPath, FileAttributes.Normal);
                }
                File.WriteAllText(iniPath, iniContent, Encoding.Unicode);
                File.SetAttributes(iniPath, FileAttributes.Hidden | FileAttributes.System);
                File.SetAttributes(boxDir, File.GetAttributes(boxDir) | FileAttributes.ReadOnly);

                string readmePath = Path.Combine(boxDir, "使用说明.txt");
                if (!File.Exists(readmePath))
                {
                    File.WriteAllText(readmePath,
                        "这里是 DeskCraft 跨次元《成书》信箱：\r\n" +
                        "1. 她寄给你的信会同步保存为这里的 .txt 文件，同时在 MC 里生成原版《成书》（可摆上讲台或雕纹书架）。\r\n" +
                        "2. 你也可以在这里新建名为“回信.txt”或“回信_日期.txt”的文本文件写几句话，桌宠会自动读到并在 MC 里给你发一本原版《成书》！\r\n",
                        Encoding.UTF8);
                }

                SHChangeNotify(SHCNE_ASSOCCHANGED, 0, IntPtr.Zero, IntPtr.Zero);
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Warn("成书手信", "创建桌面《成书》信箱失败", ex);
            }
        }

        internal string GetActiveDisplayFolder(bool desktopBoxEnabled)
        {
            if (desktopBoxEnabled && Directory.Exists(DesktopLetterBoxFolder))
                return DesktopLetterBoxFolder;
            Directory.CreateDirectory(LettersBackupFolder);
            return LettersBackupFolder;
        }

        internal async Task<Tuple<bool, string>> CreateAndSendLetterAsync(
            string petId,
            string maidName,
            int bondDays,
            List<string> recentFootprints,
            string reason,
            bool desktopBoxEnabled,
            McMaidSyncService mcSync,
            DesktopPetAiService aiService,
            string aiPersona)
        {
            string author = string.IsNullOrWhiteSpace(maidName) ? "桌面伴侣" : maidName.Trim();
            string dateTag = DateTime.Now.ToString("yyyy-MM-dd");
            string title = reason == "migrate" ? (dateTag + " 搬家见字")
                : (reason == "milestone" ? (dateTag + " 陪伴纪念") : (dateTag + " 桌面手记"));

            string body = BuildOfflineLetterBody(author, bondDays, recentFootprints, reason);
            if (aiService != null && aiService.IsAiConfigured())
            {
                try
                {
                    string prompt = "请以" + author + "的口吻写一封100字左右的跨次元短手信（不要使用Markdown符号），背景：陪伴第" +
                                    Math.Max(1, bondDays) + "天" +
                                    (recentFootprints != null && recentFootprints.Count > 0 ? ("，最近MC记忆：" + recentFootprints[recentFootprints.Count - 1]) : "") +
                                    "。温柔自然、简短有生活感。";
                    var aiRes = await aiService.GenerateEphemeralAsync(prompt, aiPersona, null, petId).ConfigureAwait(false);
                    if (aiRes != null && aiRes.Item1 && !string.IsNullOrWhiteSpace(aiRes.Item2))
                    {
                        body = aiRes.Item2.Trim() + "\n\n—— " + author + " · " + DateTime.Now.ToString("MM月dd日 HH:mm");
                    }
                }
                catch { }
            }

            string letterId = "desk-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6);
            var pages = SplitPages(body);

            // 1. 写入桌面/备份 .txt
            SaveTxtCopy(title, author, body, desktopBoxEnabled);

            // 2. 推送到 MC（在线直发，离线入本地 mc-letters.json 队列）
            bool liveSent = false;
            if (mcSync != null)
            {
                liveSent = await mcSync.SendLetterToMcAsync(letterId, title, author, pages, reason).ConfigureAwait(false);
            }
            if (!liveSent)
            {
                QueueLetterOfflineToMc(letterId, title, author, pages, reason);
            }

            string statusMsg = liveSent
                ? "已寄出《" + title + "》，MC 内已生成原版《成书》！"
                : "已写好《" + title + "》（已存信箱，下次进 MC 自动发放原版《成书》）。";
            return Tuple.Create(true, statusMsg);
        }

        internal async Task<CrossDimLetterSyncResult> SyncIncomingLettersAsync(
            bool desktopBoxEnabled,
            McMaidSyncService mcSync)
        {
            var result = new CrossDimLetterSyncResult();

            // A. 读取来自 MC 的未读来信
            List<CrossDimLetterRecord> newFromMc = ClaimUnreadFromMcLetters();
            foreach (var rec in newFromMc)
            {
                string body = rec.Pages != null && rec.Pages.Count > 0 ? string.Join("\n\n", rec.Pages) : "";
                SaveTxtCopy("MC来信_" + rec.Title, rec.Author, body, desktopBoxEnabled);
                result.FromMcLetters.Add(rec);
            }

            // B. 扫描桌面信箱中玩家写的回信（回信*.txt / 给*.txt）；未启用时完全不访问桌面路径
            if (desktopBoxEnabled)
            {
                string boxDir = DesktopLetterBoxFolder;
                if (!cachedDesktopBoxChecked || !string.Equals(cachedDesktopBoxPath, boxDir, StringComparison.OrdinalIgnoreCase))
                {
                    cachedDesktopBoxPath = boxDir;
                    cachedDesktopBoxExists = Directory.Exists(boxDir);
                    cachedDesktopBoxChecked = true;
                }
                if (cachedDesktopBoxExists && Directory.Exists(boxDir))
                {
                    var syncState = LoadSyncState();
                    bool stateChanged = false;
                    var files = new List<string>();
                    try
                    {
                        files.AddRange(Directory.GetFiles(boxDir, "回信*.txt"));
                        files.AddRange(Directory.GetFiles(boxDir, "给*.txt"));
                    }
                    catch { }

                    foreach (string file in files)
                    {
                        try
                        {
                            string name = Path.GetFileName(file);
                            string stamp = File.GetLastWriteTimeUtc(file).ToString("O");
                            if (syncState.ProcessedDesktopReplies.TryGetValue(name, out string prevStamp) &&
                                string.Equals(prevStamp, stamp, StringComparison.Ordinal))
                            {
                                continue;
                            }
                            string text = File.ReadAllText(file, Encoding.UTF8).Trim();
                            if (string.IsNullOrWhiteSpace(text)) continue;

                            string title = Path.GetFileNameWithoutExtension(file);
                            string id = "reply-" + name.GetHashCode().ToString("X8") + "-" + DateTime.UtcNow.ToString("HHmmss");
                            var pages = SplitPages(text);

                            bool live = mcSync != null && await mcSync.SendLetterToMcAsync(id, title, "你（桌面回信）", pages, "player_reply").ConfigureAwait(false);
                            if (!live)
                            {
                                QueueLetterOfflineToMc(id, title, "你（桌面回信）", pages, "player_reply");
                            }

                            syncState.ProcessedDesktopReplies[name] = stamp;
                            stateChanged = true;
                            result.SentDesktopReplies.Add(title);
                        }
                        catch (Exception ex)
                        {
                            DesktopPetLogger.Warn("成书手信", "同步桌面回信失败: " + file, ex);
                        }
                    }

                    if (stateChanged) SaveSyncState(syncState);
                }
            }

            return result;
        }

        internal bool TryCheckMilestoneAutoLetter(int bondDays, int footprintCount, out string milestoneReason)
        {
            milestoneReason = "";
            var state = LoadSyncState();
            DateTime now = DateTime.UtcNow;

            if (bondDays >= 30 && !state.SentMilestones.Contains("day30"))
            {
                milestoneReason = "milestone_day30";
                state.SentMilestones.Add("day30");
                state.LastAutoLetterUtc = now.ToString("O");
                SaveSyncState(state);
                return true;
            }
            if (bondDays >= 7 && !state.SentMilestones.Contains("day7"))
            {
                milestoneReason = "milestone_day7";
                state.SentMilestones.Add("day7");
                state.LastAutoLetterUtc = now.ToString("O");
                SaveSyncState(state);
                return true;
            }

            if (footprintCount >= 3)
            {
                DateTime lastAuto;
                bool hasLast = DateTime.TryParse(state.LastAutoLetterUtc, out lastAuto);
                if (!hasLast || (now - lastAuto.ToUniversalTime()).TotalHours >= 24.0)
                {
                    milestoneReason = "footprint_digest";
                    state.LastAutoLetterUtc = now.ToString("O");
                    SaveSyncState(state);
                    return true;
                }
            }
            return false;
        }

        private void SaveTxtCopy(string title, string author, string body, bool desktopBoxEnabled)
        {
            try
            {
                string safeTitle = SanitizeFileName(string.IsNullOrWhiteSpace(title) ? "手信" : title);
                string fileName = DateTime.Now.ToString("yyyyMMdd_HHmm") + "_" + safeTitle + ".txt";
                string fullText = "【" + title + "】\r\n署名：" + author + "\r\n时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + "\r\n\r\n" + body + "\r\n";

                Directory.CreateDirectory(LettersBackupFolder);
                File.WriteAllText(Path.Combine(LettersBackupFolder, fileName), fullText, Encoding.UTF8);

                if (desktopBoxEnabled)
                {
                    EnsureDesktopLetterBox(true);
                    File.WriteAllText(Path.Combine(DesktopLetterBoxFolder, fileName), fullText, Encoding.UTF8);
                }
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Warn("成书手信", "保存手信副本失败", ex);
            }
        }

        private static string BuildOfflineLetterBody(string author, int bondDays, List<string> footprints, string reason)
        {
            var sb = new StringBuilder();
            if (reason == "migrate")
            {
                sb.AppendLine("搬进新世界啦！");
                sb.AppendLine();
                sb.AppendLine("虽然换了新的存档和风景，但我们一起走过的日子我都好好带着呢。新家的房间也要慢慢布置得暖暖的哦。");
            }
            else if (reason == "milestone_day7" || reason == "milestone_day30")
            {
                sb.AppendLine("不知不觉已经一起走过第 " + Math.Max(1, bondDays) + " 天了。");
                sb.AppendLine();
                sb.AppendLine("不管是开着 MC 一起探险，还是在电脑桌面上安静陪你忙活，只要能待在你身边就很开心。");
            }
            else
            {
                sb.AppendLine("见字如面~");
                sb.AppendLine();
                sb.AppendLine("今天是在桌面陪你度过的第 " + Math.Max(1, bondDays) + " 天。");
                if (footprints != null && footprints.Count > 0)
                {
                    sb.AppendLine("还记得最近在 MC 那边：" + footprints[footprints.Count - 1] + "。");
                }
                else
                {
                    sb.AppendLine("电脑前忙累了记得抬头歇歇眼睛，我在桌面和存档里都会一直守着你。");
                }
            }
            sb.AppendLine();
            sb.Append("—— " + author + " · " + DateTime.Now.ToString("MM月dd日"));
            return sb.ToString();
        }

        private void QueueLetterOfflineToMc(string id, string title, string author, List<string> pages, string reason)
        {
            lock (syncLock)
            {
                try
                {
                    var root = LoadSharedRootUnlocked();
                    var pending = GetDictList(root, "pendingToMc");
                    foreach (var item in pending)
                    {
                        if (item.TryGetValue("id", out object iv) && string.Equals(Convert.ToString(iv), id, StringComparison.Ordinal))
                            return;
                    }
                    pending.Add(new Dictionary<string, object>
                    {
                        { "id", id },
                        { "title", title },
                        { "author", author },
                        { "pages", pages },
                        { "createdAt", DateTime.UtcNow.ToString("O") },
                        { "reason", reason ?? "" }
                    });
                    root["pendingToMc"] = pending;
                    SaveSharedRootUnlocked(root);
                }
                catch (Exception ex)
                {
                    DesktopPetLogger.Warn("成书手信", "写入离线手信队列失败", ex);
                }
            }
        }

        private List<CrossDimLetterRecord> ClaimUnreadFromMcLetters()
        {
            var unread = new List<CrossDimLetterRecord>();
            lock (syncLock)
            {
                try
                {
                    if (!File.Exists(SharedLettersJsonPath)) return unread;
                    var root = LoadSharedRootUnlocked();
                    var list = GetDictList(root, "fromMcToDesktop");
                    bool changed = false;
                    foreach (var d in list)
                    {
                        bool read = d.TryGetValue("readByDesktop", out object rv) && rv is bool rb && rb;
                        if (read) continue;
                        var rec = new CrossDimLetterRecord
                        {
                            Id = d.TryGetValue("id", out object iv) ? Convert.ToString(iv) ?? "" : "",
                            Title = d.TryGetValue("title", out object tv) ? Convert.ToString(tv) ?? "来自MC的手信" : "来自MC的手信",
                            Author = d.TryGetValue("author", out object av) ? Convert.ToString(av) ?? "玩家" : "玩家",
                            CreatedAt = d.TryGetValue("createdAt", out object cv) ? Convert.ToString(cv) ?? "" : "",
                            ReadByDesktop = true
                        };
                        if (d.TryGetValue("pages", out object pv) && pv is System.Collections.IEnumerable seq)
                        {
                            foreach (var p in seq)
                            {
                                string s = Convert.ToString(p);
                                if (!string.IsNullOrWhiteSpace(s)) rec.Pages.Add(s);
                            }
                        }
                        d["readByDesktop"] = true;
                        unread.Add(rec);
                        changed = true;
                    }
                    if (changed) SaveSharedRootUnlocked(root);
                }
                catch (Exception ex)
                {
                    DesktopPetLogger.Warn("成书手信", "读取 MC 来信失败", ex);
                }
            }
            return unread;
        }

        private Dictionary<string, object> LoadSharedRootUnlocked()
        {
            if (File.Exists(SharedLettersJsonPath))
            {
                DateTime mtime = File.GetLastWriteTimeUtc(SharedLettersJsonPath);
                if (cachedLettersRoot != null && mtime == cachedLettersWriteUtc)
                    return cachedLettersRoot;
                string raw = File.ReadAllText(SharedLettersJsonPath, Encoding.UTF8);
                var parsed = serializer.Deserialize<Dictionary<string, object>>(raw);
                if (parsed != null)
                {
                    cachedLettersRoot = parsed;
                    cachedLettersWriteUtc = mtime;
                    return parsed;
                }
            }
            else
            {
                cachedLettersRoot = null;
                cachedLettersWriteUtc = DateTime.MinValue;
            }
            return new Dictionary<string, object>
            {
                { "pendingToMc", new List<object>() },
                { "deliveredToMc", new List<object>() },
                { "fromMcToDesktop", new List<object>() }
            };
        }

        private void SaveSharedRootUnlocked(Dictionary<string, object> root)
        {
            Directory.CreateDirectory(DesktopPetStore.ConfigFolder);
            root["updatedAt"] = DateTime.UtcNow.ToString("O");
            string tmp = SharedLettersJsonPath + ".tmp";
            File.WriteAllText(tmp, serializer.Serialize(root), Encoding.UTF8);
            if (File.Exists(SharedLettersJsonPath))
                File.Replace(tmp, SharedLettersJsonPath, null);
            else
                File.Move(tmp, SharedLettersJsonPath);
            cachedLettersRoot = root;
            cachedLettersWriteUtc = File.GetLastWriteTimeUtc(SharedLettersJsonPath);
        }

        private static List<Dictionary<string, object>> GetDictList(Dictionary<string, object> root, string key)
        {
            var res = new List<Dictionary<string, object>>();
            if (root.TryGetValue(key, out object obj) && obj is System.Collections.IEnumerable seq)
            {
                foreach (var item in seq)
                {
                    if (item is Dictionary<string, object> d) res.Add(d);
                }
            }
            return res;
        }

        private static List<string> SplitPages(string text)
        {
            var pages = new List<string>();
            string remaining = (text ?? "").Trim();
            while (remaining.Length > 210)
            {
                int cut = remaining.LastIndexOf('\n', 210);
                if (cut < 80) cut = 210;
                pages.Add(remaining.Substring(0, cut).Trim());
                remaining = remaining.Substring(cut).Trim();
            }
            if (!string.IsNullOrEmpty(remaining)) pages.Add(remaining);
            if (pages.Count == 0) pages.Add("见字如面。");
            return pages;
        }

        private static string SanitizeFileName(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            return name.Length > 36 ? name.Substring(0, 36) : name;
        }

        private sealed class SyncStateData
        {
            public Dictionary<string, string> ProcessedDesktopReplies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public List<string> SentMilestones = new List<string>();
            public string LastAutoLetterUtc = "";
        }

        private SyncStateData LoadSyncState()
        {
            try
            {
                if (!File.Exists(SyncStateJsonPath))
                {
                    cachedSyncState = null;
                    cachedSyncStateWriteUtc = DateTime.MinValue;
                    return new SyncStateData();
                }
                DateTime mtime = File.GetLastWriteTimeUtc(SyncStateJsonPath);
                if (cachedSyncState != null && mtime == cachedSyncStateWriteUtc)
                    return cachedSyncState;

                var state = new SyncStateData();
                var dict = serializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(SyncStateJsonPath, Encoding.UTF8));
                if (dict == null) return state;
                if (dict.TryGetValue("lastAutoLetterUtc", out object lv)) state.LastAutoLetterUtc = Convert.ToString(lv) ?? "";
                if (dict.TryGetValue("sentMilestones", out object mv) && mv is System.Collections.IEnumerable mseq)
                {
                    foreach (var m in mseq)
                    {
                        string s = Convert.ToString(m);
                        if (!string.IsNullOrWhiteSpace(s)) state.SentMilestones.Add(s);
                    }
                }
                if (dict.TryGetValue("processedReplies", out object pv) && pv is Dictionary<string, object> pd)
                {
                    foreach (var kv in pd)
                    {
                        state.ProcessedDesktopReplies[kv.Key] = Convert.ToString(kv.Value) ?? "";
                    }
                }
                cachedSyncState = state;
                cachedSyncStateWriteUtc = mtime;
                return state;
            }
            catch { }
            return new SyncStateData();
        }

        private void SaveSyncState(SyncStateData state)
        {
            try
            {
                Directory.CreateDirectory(DesktopPetStore.ConfigFolder);
                var payload = new Dictionary<string, object>
                {
                    { "lastAutoLetterUtc", state.LastAutoLetterUtc ?? "" },
                    { "sentMilestones", state.SentMilestones },
                    { "processedReplies", state.ProcessedDesktopReplies }
                };
                File.WriteAllText(SyncStateJsonPath, serializer.Serialize(payload), Encoding.UTF8);
                cachedSyncState = state;
                cachedSyncStateWriteUtc = File.GetLastWriteTimeUtc(SyncStateJsonPath);
            }
            catch { }
        }
    }
}
