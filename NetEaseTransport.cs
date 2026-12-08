using System;
using System.IO;
using System.Threading;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace DesktopPet
{
    internal enum NetEasePlaybackState
    {
        Unknown,
        Playing,
        NotPlaying
    }

    internal sealed class NetEaseTrackSnapshot
    {
        public bool SessionAvailable;
        public NetEasePlaybackState State;
        public string Title = "";
        public string Artist = "";
        public bool HasTimeline;
        public TimeSpan Position;
        public TimeSpan EndTime;

        public bool IsPlaying { get { return State == NetEasePlaybackState.Playing; } }

        public string TrackKey
        {
            get
            {
                if (string.IsNullOrWhiteSpace(Title) && string.IsNullOrWhiteSpace(Artist)) return "";
                return (Title ?? "").Trim() + "|" + (Artist ?? "").Trim();
            }
        }

        public string DisplayName
        {
            get
            {
                if (string.IsNullOrWhiteSpace(Title)) return "";
                return string.IsNullOrWhiteSpace(Artist) ? Title.Trim() : Title.Trim() + " - " + Artist.Trim();
            }
        }
    }

    // Pausing the NetEase client itself is done through the system media session
    // (GlobalSystemMediaTransportControls). The media key is not used because a foreground
    // game or another player can own it, and the session also tells us whether NetEase was
    // actually playing before we touch it.
    internal static class NetEaseTransport
    {
        internal static NetEasePlaybackState GetPlaybackState()
        {
            try {
                var manager = Await(GlobalSystemMediaTransportControlsSessionManager.RequestAsync(), 1500);
                var session = FindSession(manager);
                if (session == null) return NetEasePlaybackState.NotPlaying;
                var info = session.GetPlaybackInfo();
                if (info == null) return NetEasePlaybackState.Unknown;
                switch (info.PlaybackStatus) {
                    case GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing:
                    case GlobalSystemMediaTransportControlsSessionPlaybackStatus.Changing:
                        return NetEasePlaybackState.Playing;
                    case GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused:
                    case GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped:
                    case GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed:
                        return NetEasePlaybackState.NotPlaying;
                    default:
                        return NetEasePlaybackState.Unknown;
                }
            } catch { return NetEasePlaybackState.Unknown; }
        }

        internal static bool TrySetPlayback(bool play)
        {
            try {
                var manager = Await(GlobalSystemMediaTransportControlsSessionManager.RequestAsync(), 1500);
                var session = FindSession(manager);
                if (session == null) return false;
                return Await(play ? session.TryPlayAsync() : session.TryPauseAsync(), 1500);
            } catch { return false; }
        }

        internal static bool TryNextTrack()
        {
            try {
                var manager = Await(GlobalSystemMediaTransportControlsSessionManager.RequestAsync(), 1500);
                var session = FindSession(manager);
                if (session == null) return false;
                return Await(session.TrySkipNextAsync(), 1500);
            } catch { return false; }
        }

        internal static bool TryPreviousTrack()
        {
            try {
                var manager = Await(GlobalSystemMediaTransportControlsSessionManager.RequestAsync(), 1500);
                var session = FindSession(manager);
                if (session == null) return false;
                return Await(session.TrySkipPreviousAsync(), 1500);
            } catch { return false; }
        }

        private static readonly object FallbackClockLock = new object();
        private static string _fallbackTrackKey = "";
        private static NetEasePlaybackState _fallbackLastState = NetEasePlaybackState.NotPlaying;
        private static DateTime _fallbackPlayStartUtc = DateTime.UtcNow;
        private static TimeSpan _fallbackAccumulated = TimeSpan.Zero;

        // 媒体属性查询偶发超时/空结果时复用最近一次有效标题，避免 TrackKey 抖动重置进度时钟。
        private static string _lastGoodTitle = "";
        private static string _lastGoodArtist = "";
        private static DateTime _lastGoodTrackUtc = DateTime.MinValue;

        internal static NetEaseTrackSnapshot GetTrackSnapshot()
        {
            var result = new NetEaseTrackSnapshot { State = NetEasePlaybackState.NotPlaying };
            try {
                var manager = Await(GlobalSystemMediaTransportControlsSessionManager.RequestAsync(), 1200);
                var session = FindSession(manager);
                if (session == null) return result;
                result.SessionAvailable = true;

                var info = session.GetPlaybackInfo();
                if (info != null) {
                    switch (info.PlaybackStatus) {
                        case GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing:
                        case GlobalSystemMediaTransportControlsSessionPlaybackStatus.Changing:
                            result.State = NetEasePlaybackState.Playing;
                            break;
                        case GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused:
                        case GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped:
                        case GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed:
                            result.State = NetEasePlaybackState.NotPlaying;
                            break;
                        default:
                            result.State = NetEasePlaybackState.Unknown;
                            break;
                    }
                }

                try {
                    var media = Await(session.TryGetMediaPropertiesAsync(), 1000);
                    if (media != null) {
                        result.Title = media.Title ?? "";
                        result.Artist = media.Artist ?? "";
                    }
                } catch { }
                if (!string.IsNullOrWhiteSpace(result.Title)) {
                    lock (FallbackClockLock) {
                        _lastGoodTitle = result.Title;
                        _lastGoodArtist = result.Artist;
                        _lastGoodTrackUtc = DateTime.UtcNow;
                    }
                } else if (DateTime.UtcNow - _lastGoodTrackUtc <= TimeSpan.FromSeconds(20)) {
                    result.Title = _lastGoodTitle;
                    result.Artist = _lastGoodArtist;
                }

                try {
                    var timeline = session.GetTimelineProperties();
                    if (timeline != null) {
                        result.EndTime = timeline.EndTime;
                        // 部分播放器（含网易云）只上报 Position、不上报 EndTime。
                        // 原实现把 EndTime > 0 当作硬前提，导致有效进度被整体丢弃。
                        if (timeline.Position > TimeSpan.Zero || timeline.EndTime > TimeSpan.Zero) {
                            result.HasTimeline = true;
                            TimeSpan pos = timeline.Position;
                            if (result.State == NetEasePlaybackState.Playing &&
                                timeline.LastUpdatedTime > DateTimeOffset.MinValue) {
                                TimeSpan delta = DateTimeOffset.Now - timeline.LastUpdatedTime;
                                // 外推只补偿短暂延迟；时间戳过旧时直接采用，避免进度跳到歌尾。
                                if (delta > TimeSpan.Zero && delta <= TimeSpan.FromSeconds(15)) {
                                    pos += delta;
                                }
                            }
                            if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
                            if (result.EndTime > TimeSpan.Zero && pos > result.EndTime) pos = result.EndTime;
                            result.Position = pos;
                        }
                    }
                } catch { }

                TimeSpan fallbackPos = UpdateAndGetFallbackPosition(result.TrackKey, result.State);
                if ((!result.HasTimeline || result.Position <= TimeSpan.Zero) && fallbackPos > TimeSpan.Zero) {
                    result.HasTimeline = true;
                    result.Position = fallbackPos;
                }
            } catch {
                result.State = NetEasePlaybackState.Unknown;
            }
            return result;
        }

        private static TimeSpan UpdateAndGetFallbackPosition(string trackKey, NetEasePlaybackState state)
        {
            lock (FallbackClockLock) {
                DateTime now = DateTime.UtcNow;
                if (string.IsNullOrEmpty(trackKey)) {
                    _fallbackTrackKey = "";
                    _fallbackLastState = NetEasePlaybackState.NotPlaying;
                    _fallbackAccumulated = TimeSpan.Zero;
                    return TimeSpan.Zero;
                }

                if (!string.Equals(_fallbackTrackKey, trackKey, StringComparison.OrdinalIgnoreCase)) {
                    _fallbackTrackKey = trackKey;
                    _fallbackAccumulated = TimeSpan.Zero;
                    _fallbackPlayStartUtc = now;
                    _fallbackLastState = state;
                    return TimeSpan.Zero;
                }

                // Unknown 只是采样瞬间拿不到状态，不应被误判为暂停/恢复而重置计时基准。
                var effective = state == NetEasePlaybackState.Unknown ? _fallbackLastState : state;
                if (_fallbackLastState == NetEasePlaybackState.Playing && effective != NetEasePlaybackState.Playing) {
                    _fallbackAccumulated += now - _fallbackPlayStartUtc;
                } else if (_fallbackLastState != NetEasePlaybackState.Playing && effective == NetEasePlaybackState.Playing) {
                    _fallbackPlayStartUtc = now;
                }
                _fallbackLastState = effective;

                return effective == NetEasePlaybackState.Playing
                    ? _fallbackAccumulated + (now - _fallbackPlayStartUtc)
                    : _fallbackAccumulated;
            }
        }

        internal static bool TryGetCurrentAlbumAccentColor(out byte r, out byte g, out byte b)
        {
            r = 110; g = 235; b = 255;
            try
            {
                var manager = Await(GlobalSystemMediaTransportControlsSessionManager.RequestAsync(), 1200);
                var session = FindSession(manager);
                if (session == null) return false;
                var media = Await(session.TryGetMediaPropertiesAsync(), 1000);
                if (media == null || media.Thumbnail == null) return false;

                using (var winrtStream = Await(media.Thumbnail.OpenReadAsync(), 1200))
                using (var netStream = winrtStream.AsStreamForRead())
                using (var ms = new MemoryStream())
                {
                    netStream.CopyTo(ms);
                    ms.Position = 0;
                    using (var bmp = new System.Drawing.Bitmap(ms))
                    {
                        return ExtractVibrantColor(bmp, out r, out g, out b);
                    }
                }
            }
            catch
            {
                return false;
            }
        }

        private static bool ExtractVibrantColor(System.Drawing.Bitmap bmp, out byte outR, out byte outG, out byte outB)
        {
            outR = 110; outG = 235; outB = 255;
            int stepX = Math.Max(1, bmp.Width / 24);
            int stepY = Math.Max(1, bmp.Height / 24);

            double sumR = 0, sumG = 0, sumB = 0, sumW = 0;
            for (int y = 0; y < bmp.Height; y += stepY)
            {
                for (int x = 0; x < bmp.Width; x += stepX)
                {
                    var c = bmp.GetPixel(x, y);
                    if (c.A < 128) continue;
                    int max = Math.Max(c.R, Math.Max(c.G, c.B));
                    int min = Math.Min(c.R, Math.Min(c.G, c.B));
                    float lum = (max + min) / 510f;
                    float sat = max == 0 ? 0f : (max - min) / (float)max;
                    // 偏向鲜艳、非过暗非过白的应援主色
                    if (lum < 0.12f || lum > 0.92f) continue;
                    double w = 0.15 + sat * sat * 3.2;
                    sumR += c.R * w;
                    sumG += c.G * w;
                    sumB += c.B * w;
                    sumW += w;
                }
            }
            if (sumW <= 0.01) return false;

            float fr = (float)(sumR / sumW);
            float fg = (float)(sumG / sumW);
            float fb = (float)(sumB / sumW);
            // 适度提亮，确保在深色/浅色桌面上作为光柱与霓虹染色足够鲜亮
            float fmax = Math.Max(1f, Math.Max(fr, Math.Max(fg, fb)));
            float boost = fmax < 210f ? (230f / fmax) : 1.05f;
            outR = (byte)Math.Min(255, Math.Max(40, (int)(fr * boost)));
            outG = (byte)Math.Min(255, Math.Max(40, (int)(fg * boost)));
            outB = (byte)Math.Min(255, Math.Max(40, (int)(fb * boost)));
            return true;
        }

        private static GlobalSystemMediaTransportControlsSession FindSession(
            GlobalSystemMediaTransportControlsSessionManager manager)
        {
            if (manager == null) return null;
            string[] preferred = { "qqmusic", "cloudmusic", "kugou" };
            var sessions = manager.GetSessions();
            foreach (var keyword in preferred)
            {
                foreach (var session in sessions)
                {
                    var id = session.SourceAppUserModelId;
                    if (!string.IsNullOrEmpty(id) && id.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                        return session;
                }
            }
            return manager.GetCurrentSession();
        }

        private static T Await<T>(IAsyncOperation<T> operation, int timeoutMilliseconds)
        {
            if (operation == null) throw new InvalidOperationException("系统媒体控制不可用。");
            var deadline = unchecked(Environment.TickCount + timeoutMilliseconds);
            while (operation.Status == AsyncStatus.Started) {
                if (unchecked(Environment.TickCount - deadline) > 0) throw new TimeoutException("系统媒体控制超时。");
                Thread.Sleep(10);
            }
            if (operation.Status != AsyncStatus.Completed)
                throw new InvalidOperationException("系统媒体控制未完成：" + operation.Status);
            return operation.GetResults();
        }
    }
}
