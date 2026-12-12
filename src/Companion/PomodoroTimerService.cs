using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Threading;

namespace DesktopPet
{
    internal enum PomodoroPhase
    {
        Idle,
        Focus,
        WaitingSongEnd,
        ShortBreak,
        LongBreak
    }

    internal sealed class PomodoroStep
    {
        public PomodoroPhase Phase;
        public int Minutes;
        public string Label = "";
        public bool IsIcebreaker;
    }

    internal static class PomodoroStepBuilder
    {
        public static List<PomodoroStep> Build(DesktopPetConfig config)
        {
            var steps = new List<PomodoroStep>();
            string preset = (config.PomodoroPreset ?? "classic").Trim().ToLowerInvariant();
            switch (preset)
            {
                case "progressive":
                    steps.Add(new PomodoroStep { Phase = PomodoroPhase.Focus, Minutes = 10, Label = "破冰 1/3", IsIcebreaker = true });
                    steps.Add(new PomodoroStep { Phase = PomodoroPhase.ShortBreak, Minutes = 3, Label = "热身休息" });
                    steps.Add(new PomodoroStep { Phase = PomodoroPhase.Focus, Minutes = 15, Label = "进阶 2/3" });
                    steps.Add(new PomodoroStep { Phase = PomodoroPhase.ShortBreak, Minutes = 3, Label = "短暂休息" });
                    steps.Add(new PomodoroStep { Phase = PomodoroPhase.Focus, Minutes = 25, Label = "冲刺 3/3" });
                    steps.Add(new PomodoroStep { Phase = PomodoroPhase.LongBreak, Minutes = 15, Label = "完成长休" });
                    break;

                case "campus45":
                    steps.Add(new PomodoroStep { Phase = PomodoroPhase.Focus, Minutes = 45, Label = "45 分钟专注" });
                    steps.Add(new PomodoroStep { Phase = PomodoroPhase.ShortBreak, Minutes = 10, Label = "10 分钟休息" });
                    break;

                case "deep52":
                    steps.Add(new PomodoroStep { Phase = PomodoroPhase.Focus, Minutes = 52, Label = "52 分钟心流" });
                    steps.Add(new PomodoroStep { Phase = PomodoroPhase.ShortBreak, Minutes = 17, Label = "17 分钟深休" });
                    break;

                case "custom":
                    var custom = config.CustomPomodoroSteps ?? new List<PomodoroStepConfig>();
                    foreach (var s in custom)
                    {
                        if (s == null) continue;
                        PomodoroPhase ph = PomodoroPhase.Focus;
                        if (string.Equals(s.Phase, "short", StringComparison.OrdinalIgnoreCase)) ph = PomodoroPhase.ShortBreak;
                        else if (string.Equals(s.Phase, "long", StringComparison.OrdinalIgnoreCase)) ph = PomodoroPhase.LongBreak;
                        steps.Add(new PomodoroStep { Phase = ph, Minutes = Math.Max(1, s.Minutes) });
                    }
                    for (int i = 0; i < steps.Count; i++)
                        steps[i].Label = "自定义 " + (i + 1) + "/" + steps.Count;
                    break;

                default:
                    int interval = Math.Max(2, config.LongBreakInterval);
                    for (int i = 1; i <= interval; i++)
                    {
                        steps.Add(new PomodoroStep
                        {
                            Phase = PomodoroPhase.Focus,
                            Minutes = Math.Max(1, config.FocusMinutes),
                            Label = "第 " + i + " 轮"
                        });
                        bool isLong = i == interval;
                        steps.Add(new PomodoroStep
                        {
                            Phase = isLong ? PomodoroPhase.LongBreak : PomodoroPhase.ShortBreak,
                            Minutes = Math.Max(1, isLong ? config.LongBreakMinutes : config.ShortBreakMinutes),
                            Label = isLong ? "长休" : "短休"
                        });
                    }
                    break;
            }

            if (steps.Count == 0)
            {
                steps.Add(new PomodoroStep { Phase = PomodoroPhase.Focus, Minutes = 25, Label = "第 1 轮" });
                steps.Add(new PomodoroStep { Phase = PomodoroPhase.ShortBreak, Minutes = 5, Label = "短休" });
            }
            return steps;
        }
    }

    internal sealed class PomodoroStateSnapshot
    {
        public PomodoroPhase Phase;
        public bool IsPaused;
        public TimeSpan Remaining;
        public TimeSpan TotalDuration;
        public int CompletedInCycle;
        public int TodayCompleted;
        public int TotalCompleted;
        public string WaitingTrackName;
        public string StatusHint;
        public string StepLabel = "";

        public string CapsuleText
        {
            get
            {
                string label = string.IsNullOrEmpty(StepLabel) ? "" : " · " + StepLabel;
                switch (Phase)
                {
                    case PomodoroPhase.Focus:
                        return (IsPaused ? "⏸ 专注 " : "🍅 专注 ") + FormatClock(Remaining) + label;
                    case PomodoroPhase.WaitingSongEnd:
                        return "🎵 等本曲播完切歌…" + label;
                    case PomodoroPhase.ShortBreak:
                        return (IsPaused ? "⏸ 短休 " : "☕ 短休 ") + FormatClock(Remaining) + label;
                    case PomodoroPhase.LongBreak:
                        return (IsPaused ? "⏸ 长休 " : "🌙 长休 ") + FormatClock(Remaining) + label;
                    default:
                        return "";
                }
            }
        }

        internal static string FormatClock(TimeSpan ts)
        {
            if (ts < TimeSpan.Zero) ts = TimeSpan.Zero;
            int totalMinutes = (int)ts.TotalMinutes;
            return totalMinutes.ToString("00") + ":" + ts.Seconds.ToString("00");
        }
    }

    internal sealed class PomodoroTimerService : IDisposable
    {
        private readonly DispatcherTimer tickTimer;
        private readonly Stopwatch phaseStopwatch = new Stopwatch();
        private DesktopPetConfig config;
        private PomodoroPhase phase = PomodoroPhase.Idle;
        private bool isPaused;
        private TimeSpan remaining = TimeSpan.Zero;
        private TimeSpan phaseStartRemaining = TimeSpan.Zero;
        private TimeSpan totalDuration = TimeSpan.Zero;
        private int completedInCycle;

        // 预设步骤队列
        private readonly List<PomodoroStep> currentSteps = new List<PomodoroStep>();
        private int currentStepIndex = -1;
        private string activeStepLabel = "";
        private string activePresetKey = "classic";
        private bool isQueueMode;
        private bool icebreakerJustCompleted;

        // “等当前歌曲播完后自动切歌”检测上下文
        private string waitingTrackKey = "";
        private string waitingTrackName = "";
        private TimeSpan waitingLastPos = TimeSpan.Zero;
        private DateTime waitingStartedAt = DateTime.MinValue;
        private int waitingCheckBusy;
        private bool disposed;

        // 本地目标音频播放器（若用户指定的目标歌曲是本地文件）
        private MediaPlayer localMediaPlayer;

        public event Action<PomodoroStateSnapshot> StateChanged;
        public event Action<string, string, string> NotifyTask;
        public event Action<string> PetBubbleRequested;

        public PomodoroTimerService(DesktopPetConfig initialConfig)
        {
            config = (initialConfig ?? new DesktopPetConfig()).Clone();
            activePresetKey = (config.PomodoroPreset ?? "classic").Trim().ToLowerInvariant();
            tickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            tickTimer.Tick += OnTick;
        }

        public string PresetKey { get { return activePresetKey; } }

        /// <summary>当前预设首个专注阶段的分钟数，供待机时钟显示。</summary>
        public int GetFirstFocusMinutes()
        {
            var steps = PomodoroStepBuilder.Build(config);
            return steps.Count > 0 ? Math.Max(1, steps[0].Minutes) : Math.Max(1, config.FocusMinutes);
        }

        public void UpdateConfig(DesktopPetConfig next)
        {
            if (next == null) return;
            string nextPreset = (next.PomodoroPreset ?? "classic").Trim().ToLowerInvariant();
            if (phase != PomodoroPhase.Idle &&
                !string.Equals(nextPreset, activePresetKey, StringComparison.OrdinalIgnoreCase))
            {
                // 切换模式时若正在计时，先重置，避免队列索引与阶段错乱
                ResetCore();
                EmitState("模式已切换，番茄钟已重置");
                PetBubbleRequested?.Invoke("🔄 专注模式已切换，我们重新开始吧~");
            }
            config = next.Clone();
            activePresetKey = (config.PomodoroPreset ?? "classic").Trim().ToLowerInvariant();
            EmitState("");
        }

        public PomodoroStateSnapshot GetSnapshot(string statusHint = "")
        {
            return new PomodoroStateSnapshot
            {
                Phase = phase,
                IsPaused = isPaused,
                Remaining = remaining,
                TotalDuration = totalDuration,
                CompletedInCycle = completedInCycle,
                TodayCompleted = config.TodayCompletedPomodoros,
                TotalCompleted = config.TotalCompletedPomodoros,
                WaitingTrackName = waitingTrackName,
                StatusHint = statusHint ?? "",
                StepLabel = activeStepLabel
            };
        }

        public void StartFocus()
        {
            StopLocalTargetAudio();
            currentSteps.Clear();
            currentSteps.AddRange(PomodoroStepBuilder.Build(config));
            currentStepIndex = -1;
            completedInCycle = 0;
            isQueueMode = true;
            icebreakerJustCompleted = false;
            AdvanceStep();
            EmitState("专注已开始 (" + currentSteps[currentStepIndex].Minutes + " 分钟)");
            NotifyTask?.Invoke("番茄钟", "开始", "专注倒计时已开始：" + currentSteps[currentStepIndex].Minutes + " 分钟。");
        }

        public void StartBreak(bool longBreak)
        {
            StopLocalTargetAudio();
            isQueueMode = false;
            currentStepIndex = -1;
            activeStepLabel = longBreak ? "手动长休" : "手动短休";
            BeginPhase(longBreak ? PomodoroPhase.LongBreak : PomodoroPhase.ShortBreak,
                       longBreak ? config.LongBreakMinutes : config.ShortBreakMinutes);
            EmitState((longBreak ? "长休" : "短休") + "已开始 (" + (longBreak ? config.LongBreakMinutes : config.ShortBreakMinutes) + " 分钟)");
            PetBubbleRequested?.Invoke(longBreak ? "🌙 辛苦啦！进入 " + config.LongBreakMinutes + " 分钟长休息~" : "☕ 休息 " + config.ShortBreakMinutes + " 分钟，起来伸个懒腰吧！");
        }

        /// <summary>心流顺延：在当前专注阶段追加时长，不打断状态。</summary>
        public void ExtendFocus(int minutes)
        {
            if (phase != PomodoroPhase.Focus || minutes <= 0) return;
            TimeSpan extra = TimeSpan.FromMinutes(minutes);
            totalDuration += extra;
            if (isPaused)
            {
                remaining += extra;
            }
            else
            {
                phaseStartRemaining += extra;
                TimeSpan computed = phaseStartRemaining - phaseStopwatch.Elapsed;
                remaining = computed > TimeSpan.Zero ? computed : TimeSpan.Zero;
            }
            EmitState("专注顺延 " + minutes + " 分钟");
            PetBubbleRequested?.Invoke("⏳ 专注延长 " + minutes + " 分钟，心流继续~");
            NotifyTask?.Invoke("番茄钟", "进行中", "当前专注阶段已顺延 " + minutes + " 分钟。");
        }

        public void TogglePause()
        {
            if (phase == PomodoroPhase.Idle || phase == PomodoroPhase.WaitingSongEnd) return;
            if (!isPaused)
            {
                TimeSpan current = phaseStartRemaining - phaseStopwatch.Elapsed;
                remaining = current > TimeSpan.Zero ? current : TimeSpan.Zero;
                phaseStopwatch.Stop();
                isPaused = true;
            }
            else
            {
                phaseStartRemaining = remaining;
                phaseStopwatch.Restart();
                isPaused = false;
            }
            EmitState(isPaused ? "已暂停" : "已继续");
        }

        public void Reset()
        {
            ResetCore();
            EmitState("已重置");
        }

        public void TriggerWaitingSwitchNow()
        {
            if (phase != PomodoroPhase.WaitingSongEnd) return;
            ExecuteTargetSongSwitchAndAdvance("已手动提前切换目标歌曲。");
        }

        private readonly object waitingLock = new object();
        private int waitingGen;

        private void ResetCore()
        {
            tickTimer.Stop();
            phaseStopwatch.Reset();
            StopLocalTargetAudio();
            phase = PomodoroPhase.Idle;
            isPaused = false;
            remaining = TimeSpan.Zero;
            phaseStartRemaining = TimeSpan.Zero;
            totalDuration = TimeSpan.Zero;
            lock (waitingLock)
            {
                waitingGen++;
                waitingTrackKey = "";
                waitingTrackName = "";
                waitingLastPos = TimeSpan.Zero;
            }
            activeStepLabel = "";
            currentStepIndex = -1;
            currentSteps.Clear();
            isQueueMode = false;
            icebreakerJustCompleted = false;
        }

        private void BeginPhase(PomodoroPhase nextPhase, int minutes)
        {
            phase = nextPhase;
            isPaused = false;
            int mins = Math.Max(1, minutes);
            totalDuration = TimeSpan.FromMinutes(mins);
            remaining = totalDuration;
            phaseStartRemaining = totalDuration;
            phaseStopwatch.Restart();
            lock (waitingLock)
            {
                waitingGen++;
                waitingTrackKey = "";
                waitingTrackName = "";
                waitingLastPos = TimeSpan.Zero;
            }
            tickTimer.Start();
        }

        private void AdvanceStep()
        {
            if (currentSteps.Count == 0) return;
            currentStepIndex = (currentStepIndex + 1) % currentSteps.Count;
            if (currentStepIndex == 0) completedInCycle = 0;
            PomodoroStep step = currentSteps[currentStepIndex];
            if (step.Phase == PomodoroPhase.Focus) StopLocalTargetAudio();
            activeStepLabel = step.Label ?? "";
            BeginPhase(step.Phase, step.Minutes);

            if (step.Phase == PomodoroPhase.Focus)
            {
                PetBubbleRequested?.Invoke("🍅 专注模式开启！这 " + step.Minutes + " 分钟我陪你一起静心~" + (step.IsIcebreaker ? " 先从小目标开始，稳稳的~" : ""));
            }
            else if (step.Phase == PomodoroPhase.LongBreak)
            {
                PetBubbleRequested?.Invoke("🌙 辛苦啦！进入 " + step.Minutes + " 分钟长休息~");
            }
            else if (icebreakerJustCompleted)
            {
                PetBubbleRequested?.Invoke("🎉 热身完成！休息 " + step.Minutes + " 分钟，接下来挑战 15 分钟~");
                icebreakerJustCompleted = false;
            }
            else
            {
                PetBubbleRequested?.Invoke("☕ 休息 " + step.Minutes + " 分钟，起来伸个懒腰吧！");
            }
            EmitState(activeStepLabel);
        }

        private void AdvanceAfterBreak()
        {
            if (isQueueMode)
            {
                AdvanceStep();
                return;
            }
            StopLocalTargetAudio();
            tickTimer.Stop();
            phase = PomodoroPhase.Idle;
            isPaused = false;
            phaseStartRemaining = TimeSpan.Zero;
            activeStepLabel = "";
            EmitState("休息结束，准备下一轮专注");
            PetBubbleRequested?.Invoke("✨ 休息时间到啦！随时可以开启下一轮专注~");
            NotifyTask?.Invoke("番茄钟", "完成", "休息时间结束，准备开始下一轮专注。");
        }

        private void OnTick(object sender, EventArgs e)
        {
            if (phase == PomodoroPhase.Idle || isPaused) return;

            if (phase == PomodoroPhase.WaitingSongEnd)
            {
                PollWaitingSongEnd();
                return;
            }

            TimeSpan computed = phaseStartRemaining - phaseStopwatch.Elapsed;
            remaining = computed > TimeSpan.Zero ? computed : TimeSpan.Zero;
            if (remaining > TimeSpan.Zero)
            {
                EmitState("");
                return;
            }

            remaining = TimeSpan.Zero;
            phaseStopwatch.Reset();
            if (phase == PomodoroPhase.Focus)
            {
                OnFocusCompleted();
            }
            else if (phase == PomodoroPhase.ShortBreak || phase == PomodoroPhase.LongBreak)
            {
                AdvanceAfterBreak();
            }
        }

        private void OnFocusCompleted()
        {
            if (currentStepIndex >= 0 && currentStepIndex < currentSteps.Count &&
                currentSteps[currentStepIndex].IsIcebreaker)
            {
                icebreakerJustCompleted = true;
            }
            completedInCycle++;
            config.Normalize();
            config.TodayCompletedPomodoros++;
            config.TotalCompletedPomodoros++;

            string action = config.FocusEndAction ?? "notify";
            if (string.Equals(action, "pause", StringComparison.OrdinalIgnoreCase))
            {
                Task.Run(() =>
                {
                    bool paused = NetEaseTransport.TrySetPlayback(false);
                    string msg = paused ? "专注完成，已自动暂停音乐播放。" : "专注完成（未检测到正在播放的音乐会话）。";
                    tickTimer.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (disposed) return;
                        NotifyTask?.Invoke("番茄钟", "完成", msg);
                    }));
                });
                AdvanceStep();
                return;
            }

            if (string.Equals(action, "switch_after_song", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(config.TargetSongInput))
            {
                EnterWaitingSongEndMode();
                return;
            }

            NotifyTask?.Invoke("番茄钟", "完成", "专注完成！今日已完成 " + config.TodayCompletedPomodoros + " 个番茄。");
            AdvanceStep();
        }

        private void EnterWaitingSongEndMode()
        {
            phase = PomodoroPhase.WaitingSongEnd;
            isPaused = false;
            lock (waitingLock)
            {
                waitingGen++;
                waitingStartedAt = DateTime.UtcNow;
                waitingTrackKey = "";
                waitingTrackName = "";
                waitingLastPos = TimeSpan.Zero;
            }
            EmitState("专注完成，正在等待当前歌曲播放结束…");
            PetBubbleRequested?.Invoke("🎵 专注完成！等这首歌播完就自动切到你的休息曲~");
            NotifyTask?.Invoke("番茄钟", "进行中", "专注已完成，正在等待当前歌曲播完后自动切歌。");

            // 立即采样当前曲目快照
            PollWaitingSongEnd();
        }

        private void PollWaitingSongEnd()
        {
            if (Interlocked.Exchange(ref waitingCheckBusy, 1) == 1) return;
            int capturedGen;
            lock (waitingLock) capturedGen = waitingGen;
            Task.Run(() =>
            {
                try
                {
                    var snap = NetEaseTransport.GetTrackSnapshot();
                    bool shouldSwitch = false;
                    string reason = "";
                    string displayTrackName = "";

                    lock (waitingLock)
                    {
                        if (capturedGen != waitingGen) return;

                        if (!snap.SessionAvailable || !snap.IsPlaying)
                        {
                            shouldSwitch = true;
                            reason = "当前未在播放音乐，立即切换到目标歌曲。";
                        }
                        else if (string.IsNullOrEmpty(waitingTrackKey))
                        {
                            waitingTrackKey = snap.TrackKey;
                            waitingTrackName = snap.DisplayName;
                            waitingLastPos = snap.Position;
                            if (snap.HasTimeline && (snap.EndTime - snap.Position).TotalSeconds <= 1.2)
                            {
                                shouldSwitch = true;
                                reason = "当前歌曲即将结束，自动切换到目标歌曲。";
                            }
                        }
                        else
                        {
                            if (!string.IsNullOrEmpty(snap.TrackKey) &&
                                !string.Equals(snap.TrackKey, waitingTrackKey, StringComparison.Ordinal))
                            {
                                shouldSwitch = true;
                                reason = "检测到原曲目《" + waitingTrackName + "》已播完，自动切换目标歌曲。";
                            }
                            else if (snap.HasTimeline && snap.EndTime > TimeSpan.FromSeconds(5) &&
                                     (snap.EndTime - snap.Position).TotalSeconds <= 1.2)
                            {
                                shouldSwitch = true;
                                reason = "当前曲目《" + waitingTrackName + "》已播放至结尾，自动切换目标歌曲。";
                            }
                            else if (snap.HasTimeline && waitingLastPos > TimeSpan.FromSeconds(15) &&
                                     snap.Position < TimeSpan.FromSeconds(3))
                            {
                                shouldSwitch = true;
                                reason = "检测到单曲循环回绕，自动切换目标歌曲。";
                            }
                            else if (snap.HasTimeline)
                            {
                                waitingLastPos = snap.Position;
                            }
                        }

                        if (!shouldSwitch && waitingStartedAt != DateTime.MinValue &&
                            (DateTime.UtcNow - waitingStartedAt) >= TimeSpan.FromMinutes(15))
                        {
                            shouldSwitch = true;
                            reason = "等待当前歌曲结束已超过 15 分钟，已自动切换目标歌曲。";
                        }
                        displayTrackName = waitingTrackName;
                    }

                    if (shouldSwitch)
                    {
                        tickTimer.Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (disposed || phase != PomodoroPhase.WaitingSongEnd) return;
                            lock (waitingLock)
                            {
                                if (capturedGen != waitingGen) return;
                            }
                            ExecuteTargetSongSwitchAndAdvance(reason);
                        }));
                    }
                    else
                    {
                        tickTimer.Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (disposed || phase != PomodoroPhase.WaitingSongEnd) return;
                            lock (waitingLock)
                            {
                                if (capturedGen != waitingGen) return;
                            }
                            EmitState(string.IsNullOrEmpty(displayTrackName)
                                ? "正在等待当前歌曲播完…"
                                : "等待播完：《" + displayTrackName + "》");
                        }));
                    }
                }
                finally
                {
                    Interlocked.Exchange(ref waitingCheckBusy, 0);
                }
            });
        }

        private void ExecuteTargetSongSwitchAndAdvance(string reason)
        {
            string target = (config.TargetSongInput ?? "").Trim();
            string songId = DesktopPetStore.ExtractNetEaseSongId(target);

            if (!string.IsNullOrEmpty(songId))
            {
                SongNavigation.OpenSong(songId, (task, status, detail) =>
                {
                    NotifyTask?.Invoke("番茄钟切歌", status, reason + " " + detail);
                });
                PetBubbleRequested?.Invoke("🎶 本曲播完啦！已为你切到专属休息曲~");
            }
            else if (File.Exists(target))
            {
                Task.Run(() => NetEaseTransport.TrySetPlayback(false));
                string err = PlayLocalTargetAudio(target);
                if (err != null)
                    NotifyTask?.Invoke("番茄钟切歌", "失败", "无法播放目标本地音频：" + err);
                else
                    NotifyTask?.Invoke("番茄钟切歌", "完成", reason + " 已暂停当前音乐并播放本地音频：" + Path.GetFileName(target));
                PetBubbleRequested?.Invoke("🎶 本曲播完啦！正在为你播放本地休息曲~");
            }
            else
            {
                NotifyTask?.Invoke("番茄钟切歌", "部分失败", "未找到有效的目标歌曲（请选择存在的本地音频文件，或填写歌曲 ID/链接）。");
            }

            if (isQueueMode) AdvanceStep();
            else
            {
                tickTimer.Stop();
                phase = PomodoroPhase.Idle;
                isPaused = false;
                phaseStartRemaining = TimeSpan.Zero;
                activeStepLabel = "";
                EmitState("已切换到目标歌曲");
            }
        }

        private string PlayLocalTargetAudio(string filePath)
        {
            StopLocalTargetAudio();
            try
            {
                localMediaPlayer = new MediaPlayer();
                localMediaPlayer.Open(new Uri(Path.GetFullPath(filePath), UriKind.Absolute));
                localMediaPlayer.Play();
                return null;
            }
            catch (Exception ex)
            {
                StopLocalTargetAudio();
                return ex.Message;
            }
        }

        public void StopLocalTargetAudio()
        {
            try
            {
                if (localMediaPlayer != null)
                {
                    localMediaPlayer.Stop();
                    localMediaPlayer.Close();
                }
            }
            catch { }
            localMediaPlayer = null;
        }

        private void EmitState(string hint)
        {
            StateChanged?.Invoke(GetSnapshot(hint));
        }

        public void Dispose()
        {
            disposed = true;
            ResetCore();
        }
    }
}
