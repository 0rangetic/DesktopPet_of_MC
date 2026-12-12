using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace DesktopPet.Wpf
{
    /// <summary>
    /// 桌宠 AI 陪听对话服务：使用独立本地 OpenAI 兼容接口配置
    /// (%LOCALAPPDATA%\DesktopPet\ai-config.json)，并注入当前播放曲目与番茄钟上下文。
    /// </summary>
    internal sealed class DesktopPetAiService
    {
        public const string DefaultPersona = "你是一个住在用户 Windows 桌面上的二次元音乐桌宠，性格活泼温柔、说话简短灵动（每次回复控制在 1-2 句、45 字以内），喜欢陪用户一起听音乐和专注学习。";

        private sealed class PetMemoryData
        {
            public string Summary { get; set; } = "";
            public int TurnsSinceSummary { get; set; }
            public List<Dictionary<string, string>> History { get; set; } = new List<Dictionary<string, string>>();
        }

        private const int MaxHistoryMessages = 20; // 10 轮对话
        private const int SummarizeEveryTurns = 4;
        private const int MaxSummaryLength = 300;

        private readonly object memoryLock = new object();
        private int memoryGeneration;
        private static readonly object aiConfigFileLock = new object();
        private readonly Dictionary<string, PetMemoryData> memories =
            new Dictionary<string, PetMemoryData>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> summarizingPets =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly DesktopPetLyricProvider lyricProvider = new DesktopPetLyricProvider();
        private readonly OfflineChatResponder offlineResponder = new OfflineChatResponder();

        public DesktopPetAiService()
        {
            LoadMemories();
        }

        // 锐评切入视角轮换，避免每次同结构导致回复套路化
        private static readonly object commentAngleLock = new object();
        private static int commentAngleIndex = 0;
        private static readonly string[] CommentAngles =
        {
            "就此刻唱到的内容给个真实反应，像被戳中了一样脱口而出",
            "从这首歌名联想点画面或场景，随口吐槽一句",
            "拿我的听歌习惯开个无伤大雅的小玩笑",
            "像自己嘀咕一样，说个听着歌冒出来的小念头"
        };

        // 歌词提取诊断，供 UI 消息记录展示（每次锐评触发）。
        public event Action<string> LyricDiagnostic;

        private static string LocalAiConfigPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    @"DeskCraft\ai-config.json");
            }
        }

        private static string LocalMemoryPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    @"DeskCraft\ai-memory.json");
            }
        }

        private static string NormalizePetId(string petId)
        {
            return string.IsNullOrWhiteSpace(petId) ? "default" : petId.Trim();
        }

        private PetMemoryData GetOrCreateMemoryUnlocked(string petKey)
        {
            PetMemoryData mem;
            if (!memories.TryGetValue(petKey, out mem))
            {
                mem = new PetMemoryData();
                memories[petKey] = mem;
            }
            if (mem.History == null) mem.History = new List<Dictionary<string, string>>();
            if (mem.Summary == null) mem.Summary = "";
            return mem;
        }

        private void LoadMemories()
        {
            lock (memoryLock)
            {
                memories.Clear();
                try
                {
                    if (!File.Exists(LocalMemoryPath)) return;
                    string json = File.ReadAllText(LocalMemoryPath, Encoding.UTF8);
                    if (string.IsNullOrWhiteSpace(json)) return;
                    var root = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
                    if (root == null) return;
                    object petsObj;
                    if (!root.TryGetValue("pets", out petsObj)) return;
                    var pets = petsObj as Dictionary<string, object>;
                    if (pets == null) return;

                    foreach (var kv in pets)
                    {
                        var item = kv.Value as Dictionary<string, object>;
                        if (item == null) continue;
                        var data = new PetMemoryData
                        {
                            Summary = ReadAny(item, "summary"),
                            TurnsSinceSummary = ReadInt(item, "turnsSinceSummary", 0)
                        };
                        object histObj;
                        if (item.TryGetValue("history", out histObj))
                        {
                            var arr = histObj as object[];
                            if (arr != null)
                            {
                                foreach (var elem in arr)
                                {
                                    var msgDict = elem as Dictionary<string, object>;
                                    if (msgDict == null) continue;
                                    string role = ReadAny(msgDict, "role");
                                    string content = ReadAny(msgDict, "content");
                                    if (!string.IsNullOrEmpty(role) && !string.IsNullOrEmpty(content))
                                    {
                                        data.History.Add(new Dictionary<string, string>
                                        {
                                            { "role", role },
                                            { "content", content }
                                        });
                                    }
                                }
                            }
                        }
                        while (data.History.Count > MaxHistoryMessages)
                            data.History.RemoveRange(0, 2);
                        memories[NormalizePetId(kv.Key)] = data;
                    }
                }
                catch (Exception ex)
                {
                    DesktopPetLogger.Warn("AI 记忆", "读取 ai-memory.json 失败，已退回空记忆", ex);
                    memories.Clear();
                }
            }
        }

        private void SaveMemoriesUnlocked()
        {
            try
            {
                var pets = new Dictionary<string, object>();
                foreach (var kv in memories)
                {
                    pets[kv.Key] = new Dictionary<string, object>
                    {
                        { "summary", kv.Value.Summary ?? "" },
                        { "turnsSinceSummary", kv.Value.TurnsSinceSummary },
                        { "history", kv.Value.History ?? new List<Dictionary<string, string>>() }
                    };
                }
                var root = new Dictionary<string, object>
                {
                    { "version", 1 },
                    { "pets", pets }
                };
                string dir = Path.GetDirectoryName(LocalMemoryPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(LocalMemoryPath, new JavaScriptSerializer().Serialize(root), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Warn("AI 记忆", "保存 ai-memory.json 失败", ex);
            }
        }

        private static string LyricDiagnosticLogPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    @"DeskCraft\lyric-diagnostic.log");
            }
        }

        private static void AppendLyricDiagnosticLog(string message)
        {
            // 统一写入按大小轮转的运行日志，避免独立日志文件无限增长
            DesktopPetLogger.Info("歌词诊断", message);
        }

        public void ClearHistory(string petId = null)
        {
            lock (memoryLock)
            {
                memoryGeneration++;
                if (string.IsNullOrWhiteSpace(petId))
                    memories.Clear();
                else
                    memories.Remove(NormalizePetId(petId));
                SaveMemoriesUnlocked();
            }
        }

        public static bool IsLocalAiConfigured()
        {
            string _, __, ___;
            bool isUnconfigured;
            string cfgErr = LoadAiEndpoint(out _, out __, out ___, out isUnconfigured);
            return cfgErr == null && !isUnconfigured;
        }

        public bool IsAiConfigured()
        {
            return IsLocalAiConfigured();
        }

        public Task<Tuple<bool, string>> ReactToPatAsync(
            double intensity,
            int rapidCount,
            string persona,
            PomodoroStateSnapshot pomodoroSnap,
            string listeningSummary = null,
            string audioAtmosphere = null,
            string bondContext = null,
            string petId = null)
        {
            return Task.Run(() =>
            {
                if (!IsAiConfigured())
                    return Tuple.Create(false, "");

                string stage = intensity < 0.35 ? "刚认识不久、还有点拘谨"
                    : (intensity > 0.70 ? "非常亲近、喜欢黏着对方" : "比较熟悉、日常相处融洽");

                var prompt = new StringBuilder();
                prompt.Append("（用户刚刚用鼠标左键摸了摸你的头；当前亲密阶段：").Append(stage);
                if (rapidCount >= 5)
                    prompt.Append("；而且已经连续摸了 ").Append(rapidCount).Append(" 下");
                prompt.Append("）\n");
                prompt.Append("请用你的人设随口给出 1 句简短可爱的反应（控制在 25 字以内，口语化，不要解释）。");

                return ChatInternal(prompt.ToString(), persona, pomodoroSnap, listeningSummary, audioAtmosphere, bondContext, petId, false);
            });
        }

        public Task<Tuple<bool, string>> ChatAsync(
            string userMessage,
            string persona,
            PomodoroStateSnapshot pomodoroSnap,
            string listeningSummary = null,
            string audioAtmosphere = null,
            string bondContext = null,
            string petId = null)
        {
            return Task.Run(() => ChatInternal(userMessage, persona, pomodoroSnap, listeningSummary, audioAtmosphere, bondContext, petId, true));
        }

        public Task<Tuple<bool, string>> CommentCurrentSongAsync(
            string persona,
            PomodoroStateSnapshot pomodoroSnap,
            string listeningSummary = null,
            string audioAtmosphere = null,
            string bondContext = null,
            string petId = null)
        {
            return Task.Run(() =>
            {
                string _, __, ___;
                bool isUnconfigured;
                string cfgErr = LoadAiEndpoint(out _, out __, out ___, out isUnconfigured);
                if (cfgErr != null && isUnconfigured)
                {
                    return Tuple.Create(false, "未配置 API Key，锐评歌曲功能已禁用。请在设置中填写 API Key。");
                }

                var snap = NetEaseTransport.GetTrackSnapshot();
                if (string.IsNullOrEmpty(snap.DisplayName))
                {
                    return ChatInternal("我现在还没放歌，用你的性格提醒我放一首好听的歌吧！", persona, pomodoroSnap, listeningSummary, audioAtmosphere, bondContext, petId, false);
                }

                string lyricSnippet = lyricProvider.GetCurrentLyricSnippet(snap);
                string diag = "曲目=" + snap.DisplayName + "；" + lyricProvider.LastDiagnostic;
                LyricDiagnostic?.Invoke(diag);
                AppendLyricDiagnosticLog(diag);

                int angle;
                lock (commentAngleLock)
                {
                    angle = commentAngleIndex++ % CommentAngles.Length;
                }

                var prompt = new StringBuilder();
                prompt.Append("（我们正一起听《").Append(snap.DisplayName).Append("》");
                if (!string.IsNullOrEmpty(lyricSnippet))
                {
                    prompt.Append("，刚好唱到「").Append(lyricSnippet).Append("」");
                }
                if (!string.IsNullOrEmpty(listeningSummary))
                {
                    prompt.Append("；").Append(listeningSummary);
                }
                if (string.IsNullOrEmpty(lyricSnippet) && !string.IsNullOrEmpty(audioAtmosphere))
                {
                    prompt.Append("；音频粗略参考（可能不准）：").Append(audioAtmosphere);
                }
                prompt.Append("）\n");
                // 身份交给 system 里的人设（绑定女仆时是女仆角色），这里只管这一轮怎么接话
                prompt.Append("这一轮只接一句闲聊，别写乐评、别打分。").Append(CommentAngles[angle]);
                prompt.Append("。像平时聊天那样随口说一句，口语化、带点你自己的小情绪。");

                return ChatInternal(prompt.ToString(), persona, pomodoroSnap, listeningSummary, audioAtmosphere, bondContext, petId, false);
            });
        }

        private Tuple<bool, string> ChatInternal(
            string userMessage,
            string persona,
            PomodoroStateSnapshot pomodoroSnap,
            string listeningSummary,
            string audioAtmosphere,
            string bondContext,
            string petId,
            bool recordToHistory)
        {
            string apiKey = "";
            string baseUrl = "";
            string model = "";
            try
            {
                string cfgErr = LoadAiEndpoint(out baseUrl, out model, out apiKey, out bool isUnconfigured);
                if (cfgErr != null)
                {
                    if (isUnconfigured)
                    {
                        var offlineTrack = NetEaseTransport.GetTrackSnapshot();
                        string offlineReply = offlineResponder.Reply(userMessage, pomodoroSnap, offlineTrack, bondContext);
                        DesktopPetLogger.Info("AI 离线回退", "未配置 API Key，已使用内置离线回复。");
                        return Tuple.Create(true, offlineReply);
                    }
                    DesktopPetLogger.Warn("AI 请求", cfgErr);
                    return Tuple.Create(false, cfgErr);
                }

                string petKey = NormalizePetId(petId);
                string summarySnapshot;
                List<Dictionary<string, string>> historySnapshot;
                lock (memoryLock)
                {
                    var mem = GetOrCreateMemoryUnlocked(petKey);
                    summarySnapshot = mem.Summary;
                    historySnapshot = new List<Dictionary<string, string>>(mem.History.Count);
                    foreach (var item in mem.History)
                        historySnapshot.Add(new Dictionary<string, string>(item));
                }

                var track = NetEaseTransport.GetTrackSnapshot();
                var ctx = new StringBuilder();
                ctx.Append(string.IsNullOrWhiteSpace(persona) ? DefaultPersona : persona.Trim());
                if (!string.IsNullOrWhiteSpace(bondContext))
                {
                    ctx.Append("\n[关系与心情] ").Append(bondContext.Trim());
                }
                if (!string.IsNullOrWhiteSpace(summarySnapshot))
                {
                    ctx.Append("\n[长期记忆] 关于用户和你们之前的共同记忆：").Append(summarySnapshot.Trim());
                }
                ctx.Append("\n[当前状态] 时间：");
                ctx.Append(DateTime.Now.ToString("HH:mm"));
                if (!string.IsNullOrEmpty(track.DisplayName))
                {
                    ctx.Append("；当前播放");
                    ctx.Append(track.IsPlaying ? "正在播放：" : "已暂停：");
                    ctx.Append(track.DisplayName);
                }
                if (!string.IsNullOrEmpty(audioAtmosphere))
                {
                    ctx.Append("；音频弱参考（可能不准，仅作背景参考）：");
                    ctx.Append(audioAtmosphere);
                }
                if (!string.IsNullOrEmpty(listeningSummary))
                {
                    ctx.Append("；");
                    ctx.Append(listeningSummary);
                }
                if (pomodoroSnap != null && pomodoroSnap.Phase != PomodoroPhase.Idle)
                {
                    ctx.Append("；番茄钟：");
                    ctx.Append(pomodoroSnap.CapsuleText);
                }

                var messages = new List<Dictionary<string, string>>
                {
                    new Dictionary<string, string> { { "role", "system" }, { "content", ctx.ToString() } }
                };
                messages.AddRange(historySnapshot);
                messages.Add(new Dictionary<string, string> { { "role", "user" }, { "content", userMessage } });

                string reply = SendChatCompletion(baseUrl, model, apiKey, messages, 1.1, 4096);
                if (string.IsNullOrWhiteSpace(reply))
                    return Tuple.Create(false, "AI 接口返回内容为空。");

                reply = reply.Trim();
                if (recordToHistory)
                {
                    bool shouldSummarize = false;
                    int capturedGen = 0;
                    lock (memoryLock)
                    {
                        var mem = GetOrCreateMemoryUnlocked(petKey);
                        mem.History.Add(new Dictionary<string, string> { { "role", "user" }, { "content", userMessage } });
                        mem.History.Add(new Dictionary<string, string> { { "role", "assistant" }, { "content", reply } });
                        while (mem.History.Count > MaxHistoryMessages) mem.History.RemoveRange(0, 2);
                        mem.TurnsSinceSummary++;
                        SaveMemoriesUnlocked();

                        if (mem.TurnsSinceSummary >= SummarizeEveryTurns && !summarizingPets.Contains(petKey))
                        {
                            summarizingPets.Add(petKey);
                            capturedGen = memoryGeneration;
                            shouldSummarize = true;
                        }
                    }

                    if (shouldSummarize)
                    {
                        string capturedUrl = baseUrl;
                        string capturedModel = model;
                        string capturedKey = apiKey;
                        Task.Run(() => UpdateLongTermMemoryBackground(petKey, capturedUrl, capturedModel, capturedKey, capturedGen));
                    }
                }

                return Tuple.Create(true, reply);
            }
            catch (WebException wex)
            {
                string detail = SanitizeSecret(wex.Message, apiKey);
                try
                {
                    using (var errResp = wex.Response)
                    {
                        if (errResp != null)
                        {
                            using (var respStream = errResp.GetResponseStream())
                            {
                                string errBody = ReadTextBounded(respStream, 4096);
                                if (!string.IsNullOrWhiteSpace(errBody))
                                    detail = errBody.Length > 140 ? errBody.Substring(0, 140) : errBody;
                            }
                        }
                    }
                }
                catch { }
                string msg = "AI 请求失败：" + SanitizeSecret(detail, apiKey);
                DesktopPetLogger.Error("AI 请求",
                    "接口=" + baseUrl + "；模型=" + model + "；" + msg);
                return Tuple.Create(false, msg);
            }
            catch (Exception ex)
            {
                string safeErr = SanitizeSecret(ex.Message, apiKey);
                DesktopPetLogger.Error("AI 请求", "AI 对话异常（接口=" + baseUrl + "；模型=" + model + "）：" + safeErr);
                return Tuple.Create(false, "AI 对话异常：" + safeErr);
            }
        }

        private static string SendChatCompletion(
            string baseUrl,
            string model,
            string apiKey,
            List<Dictionary<string, string>> messages,
            double temperature,
            int maxTokens)
        {
            var payload = new Dictionary<string, object>
            {
                { "model", model },
                { "messages", messages },
                { "temperature", temperature },
                { "top_p", 0.92 },
                { "presence_penalty", 0.4 },
                { "max_tokens", maxTokens }
            };

            var serializer = new JavaScriptSerializer();
            string bodyJson = serializer.Serialize(payload);
            string endpoint = baseUrl.TrimEnd('/') + "/chat/completions";

            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var req = (HttpWebRequest)WebRequest.Create(endpoint);
            req.Method = "POST";
            req.ContentType = "application/json; charset=utf-8";
            req.Timeout = 60000;
            req.ReadWriteTimeout = 60000;
            if (!string.IsNullOrEmpty(apiKey))
                req.Headers["Authorization"] = "Bearer " + apiKey;

            byte[] bodyBytes = Encoding.UTF8.GetBytes(bodyJson);
            req.ContentLength = bodyBytes.Length;
            using (var reqStream = req.GetRequestStream())
                reqStream.Write(bodyBytes, 0, bodyBytes.Length);

            string respText;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var respStream = resp.GetResponseStream())
                respText = ReadTextBounded(respStream, 2 * 1024 * 1024);

            var root = serializer.DeserializeObject(respText) as Dictionary<string, object>;
            return ExtractReply(root);
        }

        private void UpdateLongTermMemoryBackground(string petKey, string baseUrl, string model, string apiKey, int capturedGen)
        {
            try
            {
                string oldSummary;
                List<Dictionary<string, string>> recentHistory;
                lock (memoryLock)
                {
                    if (capturedGen != memoryGeneration) return;
                    var mem = GetOrCreateMemoryUnlocked(petKey);
                    oldSummary = mem.Summary ?? "";
                    recentHistory = new List<Dictionary<string, string>>(mem.History.Count);
                    foreach (var item in mem.History)
                        recentHistory.Add(new Dictionary<string, string>(item));
                }

                if (recentHistory.Count == 0) return;

                var sb = new StringBuilder();
                if (!string.IsNullOrWhiteSpace(oldSummary))
                    sb.Append("【已有长期记忆】\n").Append(oldSummary).Append("\n\n");
                sb.Append("【近期对话记录】\n");
                foreach (var item in recentHistory)
                {
                    string role = item.ContainsKey("role") && item["role"] == "assistant" ? "桌宠" : "用户";
                    string content = item.ContainsKey("content") ? item["content"] : "";
                    sb.Append(role).Append("：").Append(content).Append("\n");
                }
                sb.Append("\n请把上述信息提炼合并成一份简洁的长期记忆（300字以内），只保留对日后陪伴有价值的事实：用户的称呼/性格/习惯、最近在忙的事、喜欢的音乐风格、聊过的梗或约定。去掉寒暄废话，用简短陈述句直接输出，不要加标题或客套。");

                var messages = new List<Dictionary<string, string>>
                {
                    new Dictionary<string, string> { { "role", "system" }, { "content", "你是记忆整理助手，只输出精炼后的客观记忆摘要。" } },
                    new Dictionary<string, string> { { "role", "user" }, { "content", sb.ToString() } }
                };

                string newSummary = SendChatCompletion(baseUrl, model, apiKey, messages, 0.3, 600);
                if (string.IsNullOrWhiteSpace(newSummary)) return;
                newSummary = newSummary.Trim();
                if (newSummary.Length > MaxSummaryLength)
                    newSummary = newSummary.Substring(0, MaxSummaryLength);

                lock (memoryLock)
                {
                    if (capturedGen != memoryGeneration) return;
                    var mem = GetOrCreateMemoryUnlocked(petKey);
                    mem.Summary = newSummary;
                    mem.TurnsSinceSummary = 0;
                    SaveMemoriesUnlocked();
                }
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Warn("AI 记忆", "后台提炼长期记忆失败：" + SanitizeSecret(ex.Message, apiKey));
            }
            finally
            {
                lock (memoryLock)
                {
                    summarizingPets.Remove(petKey);
                }
            }
        }

        internal static byte[] ReadBytesBounded(Stream stream, int maxBytes)
        {
            if (stream == null || maxBytes <= 0) return Array.Empty<byte>();
            var buf = new byte[8192];
            using (var ms = new MemoryStream())
            {
                int read;
                while ((read = stream.Read(buf, 0, buf.Length)) > 0)
                {
                    if (ms.Length + read > maxBytes)
                        throw new InvalidDataException("数据大小超过上限 (" + maxBytes + " 字节)");
                    ms.Write(buf, 0, read);
                }
                return ms.ToArray();
            }
        }

        internal static string ReadTextBounded(Stream stream, int maxBytes)
        {
            if (stream == null || maxBytes <= 0) return "";
            var buf = new byte[4096];
            using (var ms = new MemoryStream())
            {
                int remaining = maxBytes;
                while (remaining > 0)
                {
                    int read = stream.Read(buf, 0, Math.Min(buf.Length, remaining));
                    if (read <= 0) break;
                    ms.Write(buf, 0, read);
                    remaining -= read;
                }
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        private static string SanitizeSecret(string text, string secret)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(secret)) return text;
            return text.Replace(secret, "***");
        }

        private static string ExtractReply(Dictionary<string, object> root)
        {
            if (root == null) return null;
            object choicesObj;
            if (!root.TryGetValue("choices", out choicesObj)) return null;
            var choices = choicesObj as object[];
            if (choices == null || choices.Length == 0) return null;
            var first = choices[0] as Dictionary<string, object>;
            if (first == null) return null;
            object msgObj;
            if (!first.TryGetValue("message", out msgObj)) return null;
            var msg = msgObj as Dictionary<string, object>;
            if (msg == null) return null;
            object contentObj;
            return msg.TryGetValue("content", out contentObj) ? Convert.ToString(contentObj) : null;
        }

        public static void LoadLocalAiConfig(out string baseUrl, out string model, out string apiKey)
        {
            baseUrl = ""; model = ""; apiKey = "";
            try
            {
                if (!File.Exists(LocalAiConfigPath)) return;
                string json = File.ReadAllText(LocalAiConfigPath, Encoding.UTF8);
                var dict = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
                if (dict == null) return;

                baseUrl = ReadAny(dict, "url", "base_url", "baseUrl", "api_base", "endpoint");
                model = ReadAny(dict, "model", "model_name", "modelName");
                string secretB64 = ReadAny(dict, "secret");
                if (!string.IsNullOrEmpty(secretB64))
                {
                    try
                    {
                        byte[] encrypted = Convert.FromBase64String(secretB64);
                        byte[] plain = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
                        apiKey = Encoding.UTF8.GetString(plain).Trim();
                    }
                    catch { }
                }
                if (string.IsNullOrEmpty(apiKey))
                {
                    apiKey = ReadAny(dict, "api_key", "apiKey", "key");
                    if (!string.IsNullOrEmpty(apiKey))
                    {
                        try { SaveLocalAiConfig(baseUrl, model, apiKey); } catch { }
                    }
                }
            }
            catch { }
        }

        public static void SaveLocalAiConfig(string baseUrl, string model, string apiKey)
        {
            lock (aiConfigFileLock)
            {
                string dir = Path.GetDirectoryName(LocalAiConfigPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                var dict = new Dictionary<string, object>();
                dict["url"] = (baseUrl ?? "").Trim();
                dict["model"] = (model ?? "").Trim();

                string trimmedKey = (apiKey ?? "").Trim();
                if (!string.IsNullOrEmpty(trimmedKey))
                {
                    byte[] plain = Encoding.UTF8.GetBytes(trimmedKey);
                    byte[] encrypted = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
                    dict["secret"] = Convert.ToBase64String(encrypted);
                }
                else
                {
                    dict["secret"] = "";
                }

                string json = new JavaScriptSerializer().Serialize(dict);
                string tmpPath = LocalAiConfigPath + ".tmp";
                File.WriteAllText(tmpPath, json, new UTF8Encoding(false));
                File.Copy(tmpPath, LocalAiConfigPath, true);
                try { File.Delete(tmpPath); } catch { }
            }
        }

        private static string LoadAiEndpoint(out string baseUrl, out string model, out string apiKey, out bool isUnconfigured)
        {
            lock (aiConfigFileLock)
            {
                baseUrl = ""; model = ""; apiKey = ""; isUnconfigured = false;
                if (!File.Exists(LocalAiConfigPath))
                {
                    isUnconfigured = true;
                    return "尚未配置 AI 接口：请在设置面板「AI 陪听与聊天」中填写接口地址、模型与 API Key。";
                }

                return TryLoadAiEndpointFromFile(LocalAiConfigPath, out baseUrl, out model, out apiKey, out isUnconfigured);
            }
        }

        private static string TryLoadAiEndpointFromFile(string path, out string baseUrl, out string model, out string apiKey, out bool isUnconfigured)
        {
            baseUrl = ""; model = ""; apiKey = ""; isUnconfigured = false;
            try
            {
                string json;
                lock (aiConfigFileLock)
                {
                    json = File.ReadAllText(path, Encoding.UTF8);
                }
                var dict = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
                if (dict == null) return "AI 配置文件格式无效。";

                baseUrl = ReadAny(dict, "url", "base_url", "baseUrl", "api_base", "endpoint");
                model = ReadAny(dict, "model", "model_name", "modelName");
                string secretB64 = ReadAny(dict, "secret");
                if (!string.IsNullOrEmpty(secretB64))
                {
                    try
                    {
                        byte[] encrypted = Convert.FromBase64String(secretB64);
                        byte[] plain = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
                        apiKey = Encoding.UTF8.GetString(plain).Trim();
                    }
                    catch (Exception ex)
                    {
                        return "解密 API Key 失败：" + ex.Message;
                    }
                }
                if (string.IsNullOrEmpty(apiKey))
                {
                    apiKey = ReadAny(dict, "api_key", "apiKey", "key");
                    if (!string.IsNullOrEmpty(apiKey))
                    {
                        try { SaveLocalAiConfig(baseUrl, model, apiKey); } catch { }
                    }
                }

                if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(model))
                {
                    isUnconfigured = true;
                    return "AI 接口地址或模型为空，请在设置面板「AI 陪听与聊天」中补全配置。";
                }

                Uri parsedUri;
                if (!Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out parsedUri))
                    return "AI 接口地址格式无效，请填写完整的 URL（如 https://api.openai.com/v1）。";

                bool isHttps = string.Equals(parsedUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
                bool isLocalHttp = string.Equals(parsedUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) && parsedUri.IsLoopback;
                if (!isHttps && !isLocalHttp)
                    return "出于传输安全考虑，AI 接口仅支持 HTTPS 地址（或本机回环 http://localhost / 127.0.0.1）。";

                baseUrl = parsedUri.AbsoluteUri.TrimEnd('/');
                if (string.IsNullOrWhiteSpace(apiKey))
                {
                    isUnconfigured = true;
                    return "未配置 API Key，请在设置面板「AI 陪听与聊天」中填写 API Key。";
                }
                return null;
            }
            catch (Exception ex)
            {
                return "读取 AI 配置失败：" + ex.Message;
            }
        }

        private static int ReadInt(Dictionary<string, object> dict, string key, int fallback)
        {
            object value;
            if (!dict.TryGetValue(key, out value) || value == null) return fallback;
            try { return Convert.ToInt32(value, System.Globalization.CultureInfo.InvariantCulture); } catch { return fallback; }
        }

        private static string ReadAny(Dictionary<string, object> dict, params string[] keys)
        {
            foreach (string k in keys)
            {
                object v;
                if (dict.TryGetValue(k, out v) && v != null)
                {
                    string s = Convert.ToString(v).Trim();
                    if (!string.IsNullOrEmpty(s)) return s;
                }
            }
            return "";
        }
    }
}
