using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DesktopPet
{
    /// <summary>
    /// 轻量级播放器进程音频节拍分析器：自动匹配正在运行的音乐播放器进程（QQ音乐 / 网易云 / 酷狗 / 酷我 /
    /// Spotify / Apple Music / 洛雪 / foobar2000 / MusicBee），捕获其进程树音频，
    /// 输出实时能量与低频鼓点脉冲供桌宠弹簧动画使用。
    /// </summary>
    internal sealed class DesktopPetAudioMeter : IDisposable
    {
        private readonly object lifecycle = new object();
        private CancellationTokenSource cts;
        private Thread worker;
        private int sessionGeneration;
        private volatile bool enabled;
        private volatile float sensitivity = 1.25f;
        private volatile float energy;
        private volatile float beatImpulse;
        private volatile int sectionState; // -1=主歌/舒缓, 0=常规, 1=副歌/高潮 Drop
        private volatile bool netEaseActive;
        private volatile string statusText = "未启动";
        private readonly object bandsLock = new object();
        private readonly float[] bands = new float[6];

        public float Energy { get { return energy; } }
        public float BeatImpulse { get { return beatImpulse; } }
        public int SectionState { get { return sectionState; } }
        public bool NetEaseActive { get { return netEaseActive; } }
        public string StatusText { get { return statusText; } }

        public void CopyBands(float[] dest)
        {
            if (dest == null || dest.Length == 0) return;
            lock (bandsLock)
            {
                int n = Math.Min(dest.Length, bands.Length);
                for (int i = 0; i < n; i++) dest[i] = bands[i];
            }
        }

        /// <summary>
        /// 基于当前能量与低频脉冲输出保守的听感参考摘要；特征不够明显时返回空串，避免误判干扰 AI 锐评。
        /// </summary>
        public string GetAtmosphereSummary()
        {
            if (!enabled || !netEaseActive) return "";

            float e = energy;
            float b = beatImpulse;
            float[] bandSnap = new float[6];
            CopyBands(bandSnap);

            var tags = new System.Collections.Generic.List<string>(2);
            if (e >= 0.65f) tags.Add("当前片段偏响亮");
            else if (e <= 0.14f) tags.Add("当前片段偏轻柔");

            float low = bandSnap[0] + bandSnap[1];
            float high = bandSnap[4] + bandSnap[5];
            if (b >= 0.60f || (low > 0.45f && low > high * 1.6f))
            {
                tags.Add("鼓点较明显");
            }

            return tags.Count == 0 ? "" : string.Join("、", tags);
        }

        public float Sensitivity
        {
            get { return sensitivity; }
            set { sensitivity = Math.Max(0.3f, Math.Min(3.0f, value)); }
        }

        public void SetEnabled(bool active)
        {
            CancellationTokenSource oldCts = null;
            Thread oldWorker = null;

            lock (lifecycle)
            {
                if (enabled == active) return;
                enabled = active;
                DetachWorkerLocked(out oldCts, out oldWorker);
            }

            WaitAndDisposeWorker(oldCts, oldWorker);

            if (!active) return;

            lock (lifecycle)
            {
                if (!enabled) return;
                if (worker != null || cts != null)
                {
                    DetachWorkerLocked(out oldCts, out oldWorker);
                }
            }
            if (oldCts != null || oldWorker != null)
            {
                WaitAndDisposeWorker(oldCts, oldWorker);
            }

            lock (lifecycle)
            {
                if (!enabled) return;
                int gen = Interlocked.Increment(ref sessionGeneration);
                cts = new CancellationTokenSource();
                var token = cts.Token;
                worker = new Thread(() => RunLoop(token, gen))
                {
                    IsBackground = true,
                    Name = "DesktopPetAudioMeter"
                };
                worker.SetApartmentState(ApartmentState.MTA);
                worker.Start();
            }
        }

        private void DetachWorkerLocked(out CancellationTokenSource oldCts, out Thread oldWorker)
        {
            Interlocked.Increment(ref sessionGeneration);
            oldCts = cts;
            oldWorker = worker;
            cts = null;
            worker = null;

            if (oldCts != null)
            {
                try { oldCts.Cancel(); } catch { }
            }

            ResetMeters();
            if (!enabled)
                statusText = "已关闭节奏联动";
        }

        private void ResetMeters()
        {
            energy = 0f;
            beatImpulse = 0f;
            sectionState = 0;
            netEaseActive = false;
            lock (bandsLock) { for (int i = 0; i < bands.Length; i++) bands[i] = 0f; }
        }

        private static void WaitAndDisposeWorker(CancellationTokenSource oldCts, Thread oldWorker)
        {
            if (oldWorker != null && Thread.CurrentThread != oldWorker)
            {
                try { oldWorker.Join(1500); } catch { }
            }
            if (oldCts != null)
            {
                try { oldCts.Dispose(); } catch { }
            }
        }

        private bool IsCurrentSession(CancellationToken token, int gen)
        {
            return !token.IsCancellationRequested && Volatile.Read(ref sessionGeneration) == gen;
        }

        private void RunLoop(CancellationToken token, int gen)
        {
            bool supportsProcessLoopback = true;
            try
            {
                supportsProcessLoopback = ProcessAudioCapture.WindowsBuild >= 20348;
            }
            catch
            {
                supportsProcessLoopback = false;
            }

            if (!supportsProcessLoopback)
            {
                if (IsCurrentSession(token, gen))
                    statusText = "当前系统低于 Win11 Build 20348，仅按播放状态律动";
                return;
            }

            while (IsCurrentSession(token, gen))
            {
                string playerName;
                int pid = FindMusicPlayerPid(out playerName);
                if (pid <= 0)
                {
                    if (IsCurrentSession(token, gen))
                    {
                        energy = 0f;
                        beatImpulse = 0f;
                        netEaseActive = false;
                        statusText = "等待音乐播放器启动（QQ音乐 / 网易云 / 酷狗）…";
                    }
                    if (WaitCancel(token, 1500)) break;
                    continue;
                }

                try
                {
                    CaptureProcessLoop(pid, playerName, token, gen);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    if (IsCurrentSession(token, gen))
                    {
                        energy = 0f;
                        beatImpulse = 0f;
                        netEaseActive = false;
                        statusText = "音频监听重试中：" + ex.Message;
                    }
                    if (WaitCancel(token, 2000)) break;
                }
            }
        }

        private void CaptureProcessLoop(int pid, string playerName, CancellationToken token, int gen)
        {
            var format = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
            using (var client = ProcessAudioCapture.Activate(pid))
            {
                client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.Loopback, 400000, 0, format, Guid.Empty);
                using (var capture = client.AudioCaptureClient)
                {
                    client.Start();
                    if (IsCurrentSession(token, gen))
                        statusText = "已连接 " + playerName + " 音频流 (PID " + pid + ")";

                    // 简易一阶低通滤波器提取低频鼓点（约 180Hz 截止）
                    float lowpass = 0f;
                    const float lpAlpha = 0.025f;
                    float bassAvg = 0.01f;
                    float smoothEnergy = 0f;
                    float smoothBeat = 0f;
                    float shortEnergyAvg = 0.15f; // ~1.5s 窗口
                    float longEnergyAvg = 0.15f;  // ~15s 窗口
                    long silentTicks = 0;
                    int pidCheckCounter = 0;
                    const int FftSize = 512;
                    float[] fftRing = new float[FftSize];
                    int fftWritePos = 0;
                    float[] fftRe = new float[FftSize];
                    float[] fftIm = new float[FftSize];
                    float[] smoothBands = new float[6];
                    float[] sampleBuffer = null; // 线程私有复用缓冲，避免每包音频分配

                    try
                    {
                        while (IsCurrentSession(token, gen))
                        {
                            int packetFrames = capture.GetNextPacketSize();
                            if (packetFrames <= 0)
                            {
                                smoothEnergy *= 0.90f;
                                smoothBeat *= 0.86f;
                                if (IsCurrentSession(token, gen))
                                {
                                    energy = smoothEnergy;
                                    beatImpulse = smoothBeat;
                                    lock (bandsLock)
                                    {
                                        for (int b = 0; b < 6; b++)
                                        {
                                            smoothBands[b] *= 0.86f;
                                            bands[b] = smoothBands[b];
                                        }
                                    }
                                    silentTicks++;
                                    if (silentTicks > 45) netEaseActive = false;
                                }

                                pidCheckCounter++;
                                if (pidCheckCounter >= 120)
                                {
                                    pidCheckCounter = 0;
                                    if (!IsProcessAlive(pid)) break;
                                }
                                Thread.Sleep(15);
                                continue;
                            }

                            while (packetFrames > 0 && IsCurrentSession(token, gen))
                            {
                                int numFrames;
                                AudioClientBufferFlags flags;
                                IntPtr dataPtr = capture.GetBuffer(out numFrames, out flags);
                                try
                                {
                                    if (numFrames > 0)
                                    {
                                        if ((flags & AudioClientBufferFlags.Silent) != 0 || dataPtr == IntPtr.Zero)
                                        {
                                            smoothEnergy *= 0.88f;
                                            smoothBeat *= 0.84f;
                                        }
                                        else
                                        {
                                            int totalSamples = numFrames * 2;
                                            if (sampleBuffer == null || sampleBuffer.Length < totalSamples)
                                                sampleBuffer = new float[totalSamples];
                                            Marshal.Copy(dataPtr, sampleBuffer, 0, totalSamples);

                                            double sumSq = 0;
                                            double bassSq = 0;
                                            for (int i = 0; i < totalSamples; i += 2)
                                            {
                                                float mono = (sampleBuffer[i] + sampleBuffer[i + 1]) * 0.5f;
                                                sumSq += mono * mono;
                                                lowpass += lpAlpha * (mono - lowpass);
                                                bassSq += lowpass * lowpass;
                                                fftRing[fftWritePos] = mono;
                                                fftWritePos = (fftWritePos + 1) & (FftSize - 1);
                                            }

                                            UpdateSpectrumBands(fftRing, fftWritePos, fftRe, fftIm, smoothBands, sensitivity);
                                            if (IsCurrentSession(token, gen))
                                            {
                                                lock (bandsLock)
                                                {
                                                    for (int b = 0; b < 6; b++) bands[b] = smoothBands[b];
                                                }
                                            }

                                            float rms = (float)Math.Sqrt(sumSq / numFrames);
                                            float bassRms = (float)Math.Sqrt(bassSq / numFrames);

                                            float sens = sensitivity;
                                            float scaledEnergy = Math.Min(1f, rms * 4.5f * sens);
                                            smoothEnergy = smoothEnergy * 0.65f + scaledEnergy * 0.35f;

                                            // 主歌/副歌 Drop 实时能量对比（短期 1.5s vs 长期 15s）
                                            shortEnergyAvg = shortEnergyAvg * 0.965f + smoothEnergy * 0.035f;
                                            longEnergyAvg = longEnergyAvg * 0.996f + smoothEnergy * 0.004f;
                                            float refLong = Math.Max(0.08f, longEnergyAvg);
                                            if (shortEnergyAvg > 0.32f && shortEnergyAvg > refLong * 1.32f)
                                                sectionState = 1; // 副歌/高潮 Drop
                                            else if (shortEnergyAvg < 0.22f && shortEnergyAvg < refLong * 0.72f)
                                                sectionState = -1; // 主歌/舒缓
                                            else
                                                sectionState = 0;

                                            bassAvg = bassAvg * 0.94f + bassRms * 0.06f;
                                            float ratio = bassRms / Math.Max(0.004f, bassAvg);
                                            float rawBeat = 0f;
                                            if (bassRms > 0.012f && ratio > 1.22f)
                                            {
                                                rawBeat = Math.Min(1f, (ratio - 1.15f) * 1.1f * sens);
                                            }
                                            smoothBeat = Math.Max(rawBeat, smoothBeat * 0.78f);

                                            if (rms > 0.002f)
                                            {
                                                silentTicks = 0;
                                                netEaseActive = true;
                                            }
                                            else
                                            {
                                                silentTicks++;
                                                if (silentTicks > 45) netEaseActive = false;
                                            }
                                        }
                                    }
                                }
                                finally
                                {
                                    capture.ReleaseBuffer(numFrames);
                                }

                                if (IsCurrentSession(token, gen))
                                {
                                    energy = smoothEnergy;
                                    beatImpulse = smoothBeat;
                                }
                                packetFrames = capture.GetNextPacketSize();
                            }
                        }
                    }
                    finally
                    {
                        try { client.Stop(); } catch { }
                    }
                }
            }
        }

        private static void UpdateSpectrumBands(float[] ring, int writePos, float[] re, float[] im, float[] smoothBands, float sens)
        {
            const int N = 512;
            for (int i = 0; i < N; i++)
            {
                float w = 0.5f * (1f - (float)Math.Cos(2.0 * Math.PI * i / (N - 1))); // Hann window
                re[i] = ring[(writePos + i) & (N - 1)] * w;
                im[i] = 0f;
            }

            // In-place Radix-2 Cooley-Tukey FFT
            for (int i = 1, j = 0; i < N; i++)
            {
                int bit = N >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j)
                {
                    float tr = re[i]; re[i] = re[j]; re[j] = tr;
                }
            }
            for (int len = 2; len <= N; len <<= 1)
            {
                double ang = -2.0 * Math.PI / len;
                float wlenR = (float)Math.Cos(ang), wlenI = (float)Math.Sin(ang);
                for (int i = 0; i < N; i += len)
                {
                    float wr = 1f, wi = 0f;
                    int half = len >> 1;
                    for (int j = 0; j < half; j++)
                    {
                        float ur = re[i + j], ui = im[i + j];
                        float vr = re[i + j + half] * wr - im[i + j + half] * wi;
                        float vi = re[i + j + half] * wi + im[i + j + half] * wr;
                        re[i + j] = ur + vr; im[i + j] = ui + vi;
                        re[i + j + half] = ur - vr; im[i + j + half] = ui - vi;
                        float nwr = wr * wlenR - wi * wlenI;
                        wi = wr * wlenI + wi * wlenR;
                        wr = nwr;
                    }
                }
            }

            // 44100 / 512 ≈ 86.1 Hz per bin; 6 logarithmic bands with high-freq compensation
            int[] edges = { 1, 2, 4, 10, 24, 58, 140 };
            float[] gains = { 1.0f, 1.35f, 1.8f, 2.5f, 3.6f, 5.2f };
            for (int b = 0; b < 6; b++)
            {
                float sum = 0f;
                int cnt = edges[b + 1] - edges[b];
                for (int k = edges[b]; k < edges[b + 1]; k++)
                {
                    sum += (float)Math.Sqrt(re[k] * re[k] + im[k] * im[k]);
                }
                float mag = (sum / Math.Max(1, cnt)) * (0.045f * gains[b] * sens);
                float val = Math.Min(1f, mag);
                // 快起慢落 (Attack / Decay)
                smoothBands[b] = val > smoothBands[b]
                    ? (smoothBands[b] * 0.35f + val * 0.65f)
                    : (smoothBands[b] * 0.84f + val * 0.16f);
            }
        }

        private static int FindMusicPlayerPid(out string playerName)
        {
            playerName = "";
            var targets = new[]
            {
                Tuple.Create("QQMusic", "QQ音乐"),
                Tuple.Create("cloudmusic", "网易云音乐"),
                Tuple.Create("KuGou", "酷狗音乐"),
                Tuple.Create("kwmusic", "酷我音乐"),
                Tuple.Create("Spotify", "Spotify"),
                Tuple.Create("AppleMusic", "Apple Music"),
                Tuple.Create("lx-music-desktop", "洛雪音乐"),
                Tuple.Create("foobar2000", "foobar2000"),
                Tuple.Create("MusicBee", "MusicBee")
            };

            foreach (var target in targets)
            {
                try
                {
                    var procs = System.Diagnostics.Process.GetProcessesByName(target.Item1);
                    if (procs == null || procs.Length == 0) continue;
                    int fallbackPid = 0;
                    int matchedPid = 0;
                    foreach (var p in procs)
                    {
                        try
                        {
                            if (fallbackPid == 0) fallbackPid = p.Id;
                            if (matchedPid == 0 && p.MainWindowHandle != IntPtr.Zero)
                                matchedPid = p.Id;
                        }
                        catch { }
                        finally { p.Dispose(); }
                    }
                    if (matchedPid > 0)
                    {
                        playerName = target.Item2;
                        return matchedPid;
                    }
                    if (fallbackPid > 0)
                    {
                        playerName = target.Item2;
                        return fallbackPid;
                    }
                }
                catch { }
            }
            return 0;
        }

        private static bool IsProcessAlive(int pid)
        {
            try
            {
                using (var p = System.Diagnostics.Process.GetProcessById(pid))
                    return !p.HasExited;
            }
            catch
            {
                return false;
            }
        }

        private static bool WaitCancel(CancellationToken token, int ms)
        {
            return token.WaitHandle.WaitOne(ms);
        }

        public void Dispose()
        {
            CancellationTokenSource oldCts;
            Thread oldWorker;
            lock (lifecycle)
            {
                enabled = false;
                DetachWorkerLocked(out oldCts, out oldWorker);
            }
            WaitAndDisposeWorker(oldCts, oldWorker);
        }
    }
}
