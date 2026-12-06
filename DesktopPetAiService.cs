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

        private readonly object historyLock = new object();
        private readonly List<Dictionary<string, string>> history = new List<Dictionary<string, string>>();
        private readonly DesktopPetLyricProvider lyricProvider = new DesktopPetLyricProvider();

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
                    @"DesktopPet\ai-config.json");
            }
        }

        private static string LyricDiagnosticLogPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    @"DesktopPet\lyric-diagnostic.log");
            }
        }

        private static void AppendLyricDiagnosticLog(string message)
        {
            // 同时写入统一运行日志，分发后排查只要看一份文件
            DesktopPetLogger.Info("歌词诊断", message);
            try
            {
                string path = LyricDiagnosticLogPath;
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + (message ?? "") + Environment.NewLine;
                File.AppendAllText(path, line, Encoding.UTF8);
            }
            catch { }
        }

        public void ClearHistory()
        {
            lock (historyLock) history.Clear();
        }

        public Task<Tuple<bool, string>> ChatAsync(
            string userMessage,
            string persona,
            PomodoroStateSnapshot pomodoroSnap,
            string listeningSummary = null,
            string audioAtmosphere = null)
        {
            return Task.Run(() => ChatInternal(userMessage, persona, pomodoroSnap, listeningSummary, audioAtmosphere));
        }

        public Task<Tuple<bool, string>> CommentCurrentSongAsync(
            string persona,
            PomodoroStateSnapshot pomodoroSnap,
            string listeningSummary = null,
            string audioAtmosphere = null)
        {
            return Task.Run(() =>
            {
                var snap = NetEaseTransport.GetTrackSnapshot();
                if (string.IsNullOrEmpty(snap.DisplayName))
                {
                    return ChatInternal("我现在还没放歌，用你的性格提醒我放一首好听的歌吧！", persona, pomodoroSnap, listeningSummary, audioAtmosphere);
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
                prompt.Append("你是陪我听歌的桌宠，不是点评员。").Append(CommentAngles[angle]);
                prompt.Append("。像平时聊天那样随口说一句，口语化、带点你自己的小情绪。");

                return ChatInternal(prompt.ToString(), persona, pomodoroSnap, listeningSummary, audioAtmosphere);
            });
        }

        private Tuple<bool, string> ChatInternal(
            string userMessage,
            string persona,
            PomodoroStateSnapshot pomodoroSnap,
            string listeningSummary,
            string audioAtmosphere)
        {
            string apiKey = "";
            string baseUrl = "";
            string model = "";
            try
            {
                string cfgErr = LoadAiEndpoint(out baseUrl, out model, out apiKey);
                if (cfgErr != null)
                {
                    DesktopPetLogger.Warn("AI 请求", cfgErr);
                    return Tuple.Create(false, cfgErr);
                }

                var track = NetEaseTransport.GetTrackSnapshot();
                var ctx = new StringBuilder();
                ctx.Append(string.IsNullOrWhiteSpace(persona) ? DefaultPersona : persona.Trim());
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

                lock (historyLock)
                {
                    foreach (var item in history) messages.Add(item);
                }
                messages.Add(new Dictionary<string, string> { { "role", "user" }, { "content", userMessage } });

                var payload = new Dictionary<string, object>
                {
                    { "model", model },
                    { "messages", messages },
                    { "temperature", 1.1 },
                    { "top_p", 0.92 },
                    { "presence_penalty", 0.4 },
                    { "max_tokens", 4096 }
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
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    respText = sr.ReadToEnd();

                var root = serializer.DeserializeObject(respText) as Dictionary<string, object>;
                string reply = ExtractReply(root);
                if (string.IsNullOrWhiteSpace(reply))
                    return Tuple.Create(false, "AI 接口返回内容为空。");

                reply = reply.Trim();
                lock (historyLock)
                {
                    history.Add(new Dictionary<string, string> { { "role", "user" }, { "content", userMessage } });
                    history.Add(new Dictionary<string, string> { { "role", "assistant" }, { "content", reply } });
                    while (history.Count > 12) history.RemoveRange(0, 2);
                }

                return Tuple.Create(true, reply);
            }
            catch (WebException wex)
            {
                string detail = wex.Message;
                try
                {
                    if (wex.Response != null)
                    {
                        using (var sr = new StreamReader(wex.Response.GetResponseStream(), Encoding.UTF8))
                        {
                            string errBody = sr.ReadToEnd();
                            if (!string.IsNullOrWhiteSpace(errBody))
                                detail = errBody.Length > 140 ? errBody.Substring(0, 140) : errBody;
                        }
                    }
                }
                catch { }
                string msg = "AI 请求失败：" + SanitizeSecret(detail, apiKey);
                DesktopPetLogger.Error("AI 请求",
                    "接口=" + baseUrl + "；模型=" + model + "；" + SanitizeSecret(msg, apiKey), wex);
                return Tuple.Create(false, msg);
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Error("AI 请求", "AI 对话异常（接口=" + baseUrl + "；模型=" + model + "）", ex);
                return Tuple.Create(false, "AI 对话异常：" + ex.Message);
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
                    apiKey = ReadAny(dict, "api_key", "apiKey", "key");
            }
            catch { }
        }

        public static void SaveLocalAiConfig(string baseUrl, string model, string apiKey)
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
            File.WriteAllText(LocalAiConfigPath, json, new UTF8Encoding(false));
        }

        private static string LoadAiEndpoint(out string baseUrl, out string model, out string apiKey)
        {
            baseUrl = ""; model = ""; apiKey = "";
            if (!File.Exists(LocalAiConfigPath))
                return "尚未配置 AI 接口：请在设置面板「AI 陪听与聊天」中填写接口地址、模型与 API Key。";

            return TryLoadAiEndpointFromFile(LocalAiConfigPath, out baseUrl, out model, out apiKey);
        }

        private static string TryLoadAiEndpointFromFile(string path, out string baseUrl, out string model, out string apiKey)
        {
            baseUrl = ""; model = ""; apiKey = "";
            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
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
                    apiKey = ReadAny(dict, "api_key", "apiKey", "key");

                if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(model))
                    return "AI 接口地址或模型为空，请在设置面板「AI 陪听与聊天」中补全配置。";

                Uri parsedUri;
                if (!Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out parsedUri))
                    return "AI 接口地址格式无效，请填写完整的 URL（如 https://api.openai.com/v1）。";

                bool isHttps = string.Equals(parsedUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
                bool isLocalHttp = string.Equals(parsedUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) && parsedUri.IsLoopback;
                if (!isHttps && !isLocalHttp)
                    return "出于传输安全考虑，AI 接口仅支持 HTTPS 地址（或本机回环 http://localhost / 127.0.0.1）。";

                baseUrl = parsedUri.AbsoluteUri.TrimEnd('/');
                if (string.IsNullOrWhiteSpace(apiKey))
                    return "未配置 API Key，请在设置面板「AI 陪听与聊天」中填写 API Key。";
                return null;
            }
            catch (Exception ex)
            {
                return "读取 AI 配置失败：" + ex.Message;
            }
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
