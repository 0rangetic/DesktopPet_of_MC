using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DesktopPet
{
    /// <summary>
    /// 轻量级系统总音频节拍分析器：通过 WASAPI Loopback 捕获系统默认输出设备的音频流，
    /// 输出实时能量、低频鼓点脉冲与 6 频段频谱供桌宠弹簧动画及舞台红石灯使用。
    /// </summary>
    internal sealed class DesktopPetAudioMeter : IDisposable
    {
        private const int FftSize = 512;
        private static readonly float[] HannWindow;
        private static readonly int[] FftBitRev;
        private static readonly float[] FftStageCos;
        private static readonly float[] FftStageSin;
        private static readonly int[] BandEdges = { 1, 2, 4, 10, 24, 58, 140 };
        private static readonly float[] BandGains = { 1.0f, 1.35f, 1.8f, 2.5f, 3.6f, 5.2f };

        static DesktopPetAudioMeter()
        {
            HannWindow = new float[FftSize];
            FftBitRev = new int[FftSize];
            for (int i = 0; i < FftSize; i++)
            {
                HannWindow[i] = 0.5f * (1f - (float)Math.Cos(2.0 * Math.PI * i / (FftSize - 1)));
                int j = 0;
                int x = i;
                for (int bit = FftSize >> 1; bit > 0; bit >>= 1)
                {
                    j = (j << 1) | (x & 1);
                    x >>= 1;
                }
                FftBitRev[i] = j;
            }

            const int stages = 9; // log2(512)
            FftStageCos = new float[stages];
            FftStageSin = new float[stages];
            for (int s = 0; s < stages; s++)
            {
                int len = 2 << s;
                double ang = -2.0 * Math.PI / len;
                FftStageCos[s] = (float)Math.Cos(ang);
                FftStageSin[s] = (float)Math.Sin(ang);
            }
        }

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
        /// 基于当前能量与低频脉冲输出保守的听感参考摘要；特征不够明显时返回空串，避免误判干扰 AI 对话。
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

            ScheduleDisposeWorker(oldCts, oldWorker);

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
                ScheduleDisposeWorker(oldCts, oldWorker);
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

        private static void ScheduleDisposeWorker(CancellationTokenSource oldCts, Thread oldWorker)
        {
            if (oldCts == null && oldWorker == null) return;
            ThreadPool.QueueUserWorkItem(_ => WaitAndDisposeWorker(oldCts, oldWorker));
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
            while (IsCurrentSession(token, gen))
            {
                try
                {
                    CaptureSystemLoop(token, gen);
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
                        statusText = "系统音频监听重试中：" + ex.Message;
                    }
                    if (WaitCancel(token, 2000)) break;
                }
            }
        }

        private void CaptureSystemLoop(CancellationToken token, int gen)
        {
            using (var enumerator = new MMDeviceEnumerator())
            using (var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
            using (var client = device.AudioClient)
            {
                var format = client.MixFormat;
                int channels = Math.Max(1, format.Channels);
                bool isFloat = format.Encoding == WaveFormatEncoding.IeeeFloat
                    || (format is WaveFormatExtensible ext && ext.SubFormat == new Guid("00000003-0000-0010-8000-00aa00389b71"));
                int bytesPerSample = Math.Max(2, format.BitsPerSample / 8);

                client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.Loopback, 400000, 0, format, Guid.Empty);
                using (var capture = client.AudioCaptureClient)
                {
                    client.Start();
                    if (IsCurrentSession(token, gen))
                        statusText = "已连接系统总音频流";

                    // 简易一阶低通滤波器提取低频鼓点（约 180Hz 截止）
                    float lowpass = 0f;
                    const float lpAlpha = 0.025f;
                    float bassAvg = 0.01f;
                    float smoothEnergy = 0f;
                    float smoothBeat = 0f;
                    float shortEnergyAvg = 0.15f; // ~1.5s 窗口
                    float longEnergyAvg = 0.15f;  // ~15s 窗口
                    long silentTicks = 0;
                    bool bandsZeroedInSilence = false;
                    float[] fftRing = new float[FftSize];
                    int fftWritePos = 0;
                    float[] fftRe = new float[FftSize];
                    float[] fftIm = new float[FftSize];
                    float[] smoothBands = new float[6];
                    float[] sampleBuffer = null; // 线程私有复用缓冲，避免每包音频分配
                    short[] pcm16Buffer = null;

                    try
                    {
                        while (IsCurrentSession(token, gen))
                        {
                            int packetFrames = capture.GetNextPacketSize();
                            if (packetFrames <= 0)
                            {
                                bool inDeepSilence = silentTicks > 45 && smoothEnergy < 1e-4f && smoothBeat < 1e-4f;
                                if (inDeepSilence)
                                {
                                    if (!bandsZeroedInSilence && IsCurrentSession(token, gen))
                                    {
                                        smoothEnergy = 0f;
                                        smoothBeat = 0f;
                                        energy = 0f;
                                        beatImpulse = 0f;
                                        netEaseActive = false;
                                        lock (bandsLock)
                                        {
                                            for (int b = 0; b < 6; b++)
                                            {
                                                smoothBands[b] = 0f;
                                                bands[b] = 0f;
                                            }
                                        }
                                        bandsZeroedInSilence = true;
                                    }
                                    Thread.Sleep(50);
                                    continue;
                                }

                                smoothEnergy *= 0.90f;
                                smoothBeat *= 0.86f;
                                if (smoothEnergy < 1e-4f) smoothEnergy = 0f;
                                if (smoothBeat < 1e-4f) smoothBeat = 0f;
                                if (IsCurrentSession(token, gen))
                                {
                                    energy = smoothEnergy;
                                    beatImpulse = smoothBeat;
                                    lock (bandsLock)
                                    {
                                        for (int b = 0; b < 6; b++)
                                        {
                                            smoothBands[b] *= 0.86f;
                                            if (smoothBands[b] < 1e-4f) smoothBands[b] = 0f;
                                            bands[b] = smoothBands[b];
                                        }
                                    }
                                    silentTicks++;
                                    if (silentTicks > 45) netEaseActive = false;
                                }

                                Thread.Sleep(15);
                                continue;
                            }

                            bool hadAudibleSamples = false;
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
                                            if (smoothEnergy < 1e-4f) smoothEnergy = 0f;
                                            if (smoothBeat < 1e-4f) smoothBeat = 0f;
                                            silentTicks++;
                                            if (silentTicks > 45 && IsCurrentSession(token, gen)) netEaseActive = false;
                                        }
                                        else
                                        {
                                            int totalSamples = numFrames * channels;
                                            if (sampleBuffer == null || sampleBuffer.Length < totalSamples)
                                                sampleBuffer = new float[totalSamples];

                                            if (isFloat)
                                            {
                                                Marshal.Copy(dataPtr, sampleBuffer, 0, totalSamples);
                                            }
                                            else if (bytesPerSample == 2)
                                            {
                                                if (pcm16Buffer == null || pcm16Buffer.Length < totalSamples)
                                                    pcm16Buffer = new short[totalSamples];
                                                Marshal.Copy(dataPtr, pcm16Buffer, 0, totalSamples);
                                                for (int s = 0; s < totalSamples; s++)
                                                    sampleBuffer[s] = pcm16Buffer[s] / 32768f;
                                            }
                                            else
                                            {
                                                Array.Clear(sampleBuffer, 0, totalSamples);
                                            }

                                            double sumSq = 0;
                                            double bassSq = 0;
                                            for (int i = 0; i < totalSamples; i += channels)
                                            {
                                                float mono = channels >= 2
                                                    ? (sampleBuffer[i] + sampleBuffer[i + 1]) * 0.5f
                                                    : sampleBuffer[i];
                                                sumSq += mono * mono;
                                                lowpass += lpAlpha * (mono - lowpass);
                                                bassSq += lowpass * lowpass;
                                                fftRing[fftWritePos] = mono;
                                                fftWritePos = (fftWritePos + 1) & (FftSize - 1);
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
                                                bandsZeroedInSilence = false;
                                                hadAudibleSamples = true;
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

                            if (hadAudibleSamples && IsCurrentSession(token, gen))
                            {
                                UpdateSpectrumBands(fftRing, fftWritePos, fftRe, fftIm, smoothBands, sensitivity);
                                lock (bandsLock)
                                {
                                    for (int b = 0; b < 6; b++) bands[b] = smoothBands[b];
                                }
                            }
                            else if (!bandsZeroedInSilence && IsCurrentSession(token, gen))
                            {
                                bool anyNonZero = false;
                                lock (bandsLock)
                                {
                                    for (int b = 0; b < 6; b++)
                                    {
                                        smoothBands[b] *= 0.86f;
                                        if (smoothBands[b] < 1e-4f) smoothBands[b] = 0f;
                                        else anyNonZero = true;
                                        bands[b] = smoothBands[b];
                                    }
                                }
                                if (!anyNonZero && silentTicks > 45 && smoothEnergy < 1e-4f && smoothBeat < 1e-4f)
                                    bandsZeroedInSilence = true;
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
            const int N = FftSize;
            for (int i = 0; i < N; i++)
            {
                re[FftBitRev[i]] = ring[(writePos + i) & (N - 1)] * HannWindow[i];
                im[i] = 0f;
            }

            // In-place Radix-2 Cooley-Tukey FFT（复用预计算旋转因子与位反转表，零分配）
            int stage = 0;
            for (int len = 2; len <= N; len <<= 1, stage++)
            {
                float wlenR = FftStageCos[stage];
                float wlenI = FftStageSin[stage];
                int half = len >> 1;
                for (int i = 0; i < N; i += len)
                {
                    float wr = 1f, wi = 0f;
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
            for (int b = 0; b < 6; b++)
            {
                float sum = 0f;
                int start = BandEdges[b];
                int end = BandEdges[b + 1];
                int cnt = end - start;
                for (int k = start; k < end; k++)
                {
                    sum += (float)Math.Sqrt(re[k] * re[k] + im[k] * im[k]);
                }
                float mag = (sum / Math.Max(1, cnt)) * (0.045f * BandGains[b] * sens);
                float val = Math.Min(1f, mag);
                // 快起慢落 (Attack / Decay)
                smoothBands[b] = val > smoothBands[b]
                    ? (smoothBands[b] * 0.35f + val * 0.65f)
                    : (smoothBands[b] * 0.84f + val * 0.16f);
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
