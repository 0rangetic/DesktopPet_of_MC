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

        // 本地结束提示音效播放器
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
                WaitingTrackName = "",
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
            if (phase == PomodoroPhase.Idle) return;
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

            string action = config.FocusEndAction ?? "notify_only";
            if (string.Equals(action, "play_sound", StringComparison.OrdinalIgnoreCase))
            {
                string soundErr = PlayAlertSound(config.TargetSongInput, out bool usedCustomFile);
                if (soundErr != null)
                {
                    NotifyTask?.Invoke("番茄钟", "部分失败", "专注完成，但自定义音效播放失败：" + soundErr);
                }
                else
                {
                    string extra = usedCustomFile
                        ? "已播放提示音效：" + Path.GetFileName(config.TargetSongInput.Trim())
                        : "已播放系统提示音。";
                    NotifyTask?.Invoke("番茄钟", "完成", "专注完成！今日已完成 " + config.TodayCompletedPomodoros + " 个番茄。" + extra);
                }
            }
            else
            {
                NotifyTask?.Invoke("番茄钟", "完成", "专注完成！今日已完成 " + config.TodayCompletedPomodoros + " 个番茄。");
            }
            AdvanceStep();
        }

        public string TestAlertSound(string filePath)
        {
            string err = PlayAlertSound(filePath, out bool usedCustomFile);
            if (err != null) return "播放失败：" + err;
            return usedCustomFile ? "正在试听：" + Path.GetFileName(filePath.Trim()) : "已播放系统提示音（未指定自定义音频文件）";
        }

        private string PlayAlertSound(string filePath, out bool usedCustomFile)
        {
            usedCustomFile = false;
            string trimmed = (filePath ?? "").Trim();
            if (!string.IsNullOrEmpty(trimmed) && File.Exists(trimmed))
            {
                usedCustomFile = true;
                return PlayLocalTargetAudio(trimmed);
            }

            StopLocalTargetAudio();
            try
            {
                System.Media.SystemSounds.Exclamation.Play();
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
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
            ResetCore();
        }
    }
}
