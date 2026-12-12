using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace DesktopPet.Wpf
{
    /// <summary>
    /// 桌宠 AI 陪听歌词提供器：按当前播放歌名与进度从网易云公开接口拉取 LRC 歌词并截取当下片段，带内存缓存与短超时降级。
    /// </summary>
    internal sealed class DesktopPetLyricProvider
    {
        private const int MaxCacheEntries = 24;
        private const int HttpTimeoutMs = 2500;
        private const int MaxSnippetChars = 140;

        private static readonly Regex LrcTagRegex = new Regex(@"\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]", RegexOptions.Compiled);
        private static readonly Regex MetadataLineRegex = new Regex(
            @"^(作词|作曲|编曲|制作人|混音|母带|录[音制]|和声|吉他|贝斯|鼓|弦乐|监制|出品|词|曲|Lyricist|Composer|Arranger)\s*[:：]",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private sealed class LyricLine
        {
            public double TimeSeconds;
            public string Text;
        }

        private sealed class CacheEntry
        {
            public List<LyricLine> Lines;
            public List<string> PlainLines;
        }

        private readonly object cacheLock = new object();
        private readonly Dictionary<string, CacheEntry> cache = new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);
        private readonly LinkedList<string> lruOrder = new LinkedList<string>();

        // 最近一次提取的诊断信息，供 UI 消息记录展示，便于定位进度/选行错误。
        private string lastDiagnostic = "";
        public string LastDiagnostic { get { return lastDiagnostic; } }

        public string GetCurrentLyricSnippet(NetEaseTrackSnapshot track)
        {
            lastDiagnostic = "未开始";
            if (track == null || string.IsNullOrWhiteSpace(track.Title))
            {
                lastDiagnostic = "无曲目快照或标题为空";
                return "";
            }
            string key = track.TrackKey;
            if (string.IsNullOrEmpty(key))
            {
                lastDiagnostic = "TrackKey 为空";
                return "";
            }

            CacheEntry entry = GetOrFetch(key, track.Title, track.Artist);
            if (entry == null)
            {
                lastDiagnostic = "歌词缓存条目为空";
                return "";
            }

            var diag = new StringBuilder();
            diag.Append("曲目=").Append(track.DisplayName)
                .Append("；状态=").Append(track.State)
                .Append("；时间轴=").Append(track.HasTimeline)
                .Append("；进度=").Append(track.Position.TotalSeconds.ToString("F1")).Append("s")
                .Append("；总长=").Append(track.EndTime.TotalSeconds.ToString("F1")).Append("s");

            int lineCount = entry.Lines != null ? entry.Lines.Count : 0;
            int plainCount = entry.PlainLines != null ? entry.PlainLines.Count : 0;
            diag.Append("；带时歌词行=").Append(lineCount).Append("；纯文本行=").Append(plainCount);

            List<string> picked = new List<string>();
            var pickedWithTime = new List<string>();
            int selectedIdx = -1;
            if (lineCount > 0)
            {
                if (track.HasTimeline && track.Position > TimeSpan.Zero)
                {
                    double posSec = track.Position.TotalSeconds + 0.5;
                    int idx = -1;
                    for (int i = 0; i < lineCount; i++)
                    {
                        if (entry.Lines[i].TimeSeconds <= posSec) idx = i;
                        else break;
                    }
                    if (idx < 0) idx = 0;
                    selectedIdx = idx;

                    int start = Math.Max(0, idx - 1);
                    int end = Math.Min(lineCount - 1, start + 3);
                    for (int i = start; i <= end; i++)
                    {
                        picked.Add(entry.Lines[i].Text);
                        pickedWithTime.Add("[" + entry.Lines[i].TimeSeconds.ToString("F1") + "s]" + entry.Lines[i].Text);
                    }
                }
                else
                {
                    int take = Math.Min(3, lineCount);
                    for (int i = 0; i < take; i++)
                    {
                        picked.Add(entry.Lines[i].Text);
                        pickedWithTime.Add("[" + entry.Lines[i].TimeSeconds.ToString("F1") + "s]" + entry.Lines[i].Text);
                    }
                }
            }
            else if (plainCount > 0)
            {
                int take = Math.Min(3, plainCount);
                for (int i = 0; i < take; i++)
                {
                    picked.Add(entry.PlainLines[i]);
                    pickedWithTime.Add(entry.PlainLines[i]);
                }
            }

            diag.Append("；命中行=").Append(selectedIdx);
            if (pickedWithTime.Count > 0)
                diag.Append("；选中原文=").Append(string.Join(" | ", pickedWithTime));

            if (picked.Count == 0)
            {
                lastDiagnostic = diag.Append("；结果=空").ToString();
                return "";
            }
            string joined = string.Join(" / ", picked);
            if (joined.Length > MaxSnippetChars)
            {
                joined = joined.Substring(0, MaxSnippetChars - 1) + "…";
            }
            lastDiagnostic = diag.Append("；注入AI=").Append(joined).ToString();
            return joined;
        }

        private CacheEntry GetOrFetch(string key, string title, string artist)
        {
            lock (cacheLock)
            {
                CacheEntry cached;
                if (cache.TryGetValue(key, out cached))
                {
                    lruOrder.Remove(key);
                    lruOrder.AddFirst(key);
                    return cached;
                }
            }

            CacheEntry fetched = FetchFromNetease(title, artist);
            lock (cacheLock)
            {
                if (!cache.ContainsKey(key))
                {
                    cache[key] = fetched;
                    lruOrder.AddFirst(key);
                    while (lruOrder.Count > MaxCacheEntries)
                    {
                        string oldest = lruOrder.Last.Value;
                        lruOrder.RemoveLast();
                        cache.Remove(oldest);
                    }
                }
                return cache[key];
            }
        }

        private static CacheEntry FetchFromNetease(string title, string artist)
        {
            try
            {
                string query = string.IsNullOrWhiteSpace(artist) ? title.Trim() : (title.Trim() + " " + artist.Trim());
                string searchUrl = "https://music.163.com/api/search/get/web?s=" + Uri.EscapeDataString(query) + "&type=1&limit=3";
                string searchJson = HttpGet(searchUrl);
                if (string.IsNullOrWhiteSpace(searchJson)) return new CacheEntry();

                var serializer = new JavaScriptSerializer();
                var searchRoot = serializer.DeserializeObject(searchJson) as Dictionary<string, object>;
                long songId = ExtractBestSongId(searchRoot, title, artist);
                if (songId <= 0) return new CacheEntry();

                string lyricUrl = "https://music.163.com/api/song/lyric?id=" + songId + "&lv=1&tv=-1";
                string lyricJson = HttpGet(lyricUrl);
                if (string.IsNullOrWhiteSpace(lyricJson)) return new CacheEntry();

                var lyricRoot = serializer.DeserializeObject(lyricJson) as Dictionary<string, object>;
                string rawLrc = ExtractRawLrc(lyricRoot);
                if (string.IsNullOrWhiteSpace(rawLrc)) return new CacheEntry();

                return ParseLrc(rawLrc);
            }
            catch
            {
                return new CacheEntry();
            }
        }

        private static string HttpGet(string url)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Timeout = HttpTimeoutMs;
            req.ReadWriteTimeout = HttpTimeoutMs;
            req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36";
            req.Referer = "https://music.163.com/";
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var stream = resp.GetResponseStream())
            {
                return DesktopPetAiService.ReadTextBounded(stream, 1024 * 1024);
            }
        }

        private static long ExtractBestSongId(Dictionary<string, object> root, string title, string artist)
        {
            if (root == null) return 0;
            object resultObj;
            if (!root.TryGetValue("result", out resultObj)) return 0;
            var result = resultObj as Dictionary<string, object>;
            if (result == null) return 0;
            object songsObj;
            if (!result.TryGetValue("songs", out songsObj)) return 0;
            var songs = songsObj as object[];
            if (songs == null || songs.Length == 0) return 0;

            long firstId = 0;
            string normTitle = (title ?? "").Trim();
            string normArtist = (artist ?? "").Trim();

            foreach (var item in songs)
            {
                var song = item as Dictionary<string, object>;
                if (song == null) continue;
                object idObj;
                if (!song.TryGetValue("id", out idObj)) continue;
                long id;
                if (!long.TryParse(Convert.ToString(idObj), out id) || id <= 0) continue;
                if (firstId == 0) firstId = id;

                string name = song.ContainsKey("name") ? Convert.ToString(song["name"]) ?? "" : "";
                bool titleMatch = !string.IsNullOrEmpty(normTitle) &&
                                  name.IndexOf(normTitle, StringComparison.OrdinalIgnoreCase) >= 0;
                if (titleMatch && string.IsNullOrEmpty(normArtist)) return id;

                if (titleMatch && song.ContainsKey("artists"))
                {
                    var artists = song["artists"] as object[];
                    if (artists != null)
                    {
                        foreach (var aObj in artists)
                        {
                            var aDict = aObj as Dictionary<string, object>;
                            string aName = (aDict != null && aDict.ContainsKey("name")) ? Convert.ToString(aDict["name"]) ?? "" : "";
                            if (!string.IsNullOrEmpty(aName) &&
                                (normArtist.IndexOf(aName, StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 aName.IndexOf(normArtist, StringComparison.OrdinalIgnoreCase) >= 0))
                            {
                                return id;
                            }
                        }
                    }
                }
            }
            return firstId;
        }

        private static string ExtractRawLrc(Dictionary<string, object> root)
        {
            if (root == null) return "";
            object lrcObj;
            if (!root.TryGetValue("lrc", out lrcObj)) return "";
            var lrc = lrcObj as Dictionary<string, object>;
            if (lrc == null) return "";
            object textObj;
            return lrc.TryGetValue("lyric", out textObj) ? Convert.ToString(textObj) ?? "" : "";
        }

        private static CacheEntry ParseLrc(string rawLrc)
        {
            var timed = new List<LyricLine>();
            var plain = new List<string>();

            string[] rawLines = rawLrc.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            foreach (string rawLine in rawLines)
            {
                if (string.IsNullOrWhiteSpace(rawLine)) continue;
                var matches = LrcTagRegex.Matches(rawLine);
                string text = LrcTagRegex.Replace(rawLine, "").Trim();
                // 跳过纯标签或作词作曲信息行
                if (string.IsNullOrWhiteSpace(text) || text.StartsWith("[")) continue;
                if (MetadataLineRegex.IsMatch(text)) continue;

                if (matches.Count > 0)
                {
                    foreach (Match m in matches)
                    {
                        int min, sec;
                        if (!int.TryParse(m.Groups[1].Value, out min) || !int.TryParse(m.Groups[2].Value, out sec)) continue;
                        double frac = 0;
                        if (m.Groups[3].Success)
                        {
                            string fStr = m.Groups[3].Value;
                            int fVal;
                            if (int.TryParse(fStr, out fVal))
                            {
                                frac = fStr.Length == 3 ? fVal / 1000.0 : (fStr.Length == 2 ? fVal / 100.0 : fVal / 10.0);
                            }
                        }
                        timed.Add(new LyricLine
                        {
                            TimeSeconds = min * 60.0 + sec + frac,
                            Text = text
                        });
                    }
                }
                else
                {
                    plain.Add(text);
                }
            }

            timed.Sort((a, b) => a.TimeSeconds.CompareTo(b.TimeSeconds));
            return new CacheEntry
            {
                Lines = timed,
                PlainLines = plain
            };
        }
    }
}
