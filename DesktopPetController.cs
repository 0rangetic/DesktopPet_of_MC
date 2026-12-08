using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Interop;
using System.Windows.Threading;

namespace DesktopPet.Wpf
{
    internal sealed class DesktopPetController : IDisposable
    {
        private readonly DesktopPetAudioMeter audioMeter = new DesktopPetAudioMeter();
        private readonly DesktopPetAiService aiService = new DesktopPetAiService();
        private readonly PomodoroTimerService pomodoro;
        private readonly PetLifeService life;
        private readonly PetBondService bond;
        private readonly DispatcherTimer bondTimer;
        private readonly DispatcherTimer trackPollTimer;
        private readonly object historyLock = new object();
        private readonly List<string> recentTracks = new List<string>();
        private string lastTrackKey = "";
        private string lastTrackDisplay = "";
        private double lastPositionSec;
        private int currentLoopCount = 1;
        private string lastAccentTrackKey = "";
        private System.Windows.Media.Color? lastAppliedUiAccent;
        private bool hasAppliedUiAccent;
        private int accentPollBusy;
        private readonly Dispatcher uiDispatcher;
        private DesktopPetConfig config;
        private readonly Dictionary<string, DesktopPetWindow> petWindows = new Dictionary<string, DesktopPetWindow>(StringComparer.OrdinalIgnoreCase);
        // 运行时合体状态：guestId -> hostId（不写盘，重启自动恢复独立窗口）
        private readonly Dictionary<string, string> mergedGuests = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // 记录宿主做客前的场景开关状态，分开到剩最后一人时自动恢复
        private readonly Dictionary<string, bool> hostPreMergeSceneState = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        public event Action<string, string, string> ReportTask;
        public event Action<DesktopPetConfig> ConfigChanged;
        public event Action<PomodoroStateSnapshot> PomodoroChanged;
        public event Action OpenPageRequested;
        public event Action<System.Windows.Media.Color?> UiAccentChanged;

        public DesktopPetConfig Config { get { return config.Clone(); } }

        /// <summary>关系状态服务：设置页读「相处 N 天 · 等级」，也可重置单只。</summary>
        public PetBondService Bond { get { return bond; } }
        public PomodoroTimerService Pomodoro { get { return pomodoro; } }
        public string LifeDescription { get { return life != null ? life.DescribeNow() : ""; } }
        public DesktopPetAudioMeter AudioMeter { get { return audioMeter; } }
        public bool IsPetVisible
        {
            get
            {
                foreach (var w in petWindows.Values)
                {
                    if (w != null && w.IsVisible) return true;
                }
                return false;
            }
        }

        public DesktopPetController()
        {
            uiDispatcher = Dispatcher.CurrentDispatcher;
            config = DesktopPetStore.Load();
            pomodoro = new PomodoroTimerService(config);
            pomodoro.StateChanged += OnPomodoroStateChanged;
            pomodoro.NotifyTask += (t, s, d) => ReportTask?.Invoke(t, s, d);
            pomodoro.PetBubbleRequested += ShowBubble;
            aiService.LyricDiagnostic += msg => ReportTask?.Invoke("歌词提取诊断", "完成", msg);

            trackPollTimer = new DispatcherTimer(DispatcherPriority.Background);
            trackPollTimer.Interval = TimeSpan.FromSeconds(4);
            trackPollTimer.Tick += (s, e) => RefreshTrackAndAccentAsync();

            life = new PetLifeService(config);
            life.ContextProvider = GetLifeContext;
            life.BlockChanged += OnLifeBlockChanged;
            life.EventFired += OnLifeEventFired;

            // 关系状态：1 分钟一次轻量回落，不进渲染循环
            bond = new PetBondService();
            bond.Enabled = config.StateEnabled;
            bondTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(1) };
            bondTimer.Tick += delegate
            {
                bond.Tick(TimeSpan.FromMinutes(1));
            };

            DesktopPetLogger.Info("桌宠", "控制器就绪：启用=" + config.Enabled
                + "，桌宠数=" + (config.Pets != null ? config.Pets.Count : 0));
            StartGlobalHotkey();
        }

        // ── 全局热键：一键隐藏/恢复全部桌宠（对应「桌宠碍事」这类反馈的最直接解法）──
        private const int HotkeyId = 0x0D51;
        private const int WM_HOTKEY = 0x0312;
        private const int MOD_ALT = 0x0001;
        private const int MOD_CONTROL = 0x0002;
        private const int MOD_SHIFT = 0x0004;
        private const int MOD_NOREPEAT = 0x4000;

        // 候选组合：首个注册成功的即为当前热键（Ctrl+Alt+P 常被输入法/显卡工具占用）
        private static readonly int[] HotkeyMods = { MOD_CONTROL | MOD_ALT, MOD_CONTROL | MOD_ALT, MOD_CONTROL | MOD_ALT, MOD_CONTROL | MOD_ALT | MOD_SHIFT };
        private static readonly int[] HotkeyKeys = { 0x50, 0x48, 0x44, 0x50 };
        private static readonly string[] HotkeyLabels = { "Ctrl+Alt+P", "Ctrl+Alt+H", "Ctrl+Alt+D", "Ctrl+Alt+Shift+P" };

        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, int fsModifiers, int vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private HwndSource hotkeySource;
        private string activeHotkeyLabel = "";

        /// <summary>当前实际注册成功的热键组合（供托盘提示显示），注册失败时为空。</summary>
        internal string HotkeyLabel { get { return activeHotkeyLabel; } }

        private void StartGlobalHotkey()
        {
            try
            {
                // 消息专用窗口：不依赖任何桌宠窗口，全部隐藏时热键依然有效
                var parameters = new HwndSourceParameters("DesktopPetHotkeySink")
                {
                    Width = 0,
                    Height = 0,
                    WindowStyle = 0,
                    ParentWindow = new IntPtr(-3) // HWND_MESSAGE
                };
                hotkeySource = new HwndSource(parameters);
                hotkeySource.AddHook(HotkeyWndProc);

                for (int i = 0; i < HotkeyLabels.Length; i++)
                {
                    if (RegisterHotKey(hotkeySource.Handle, HotkeyId, HotkeyMods[i] | MOD_NOREPEAT, HotkeyKeys[i]))
                    {
                        activeHotkeyLabel = HotkeyLabels[i];
                        DesktopPetLogger.Info("热键", "全局热键已注册：" + activeHotkeyLabel + " 隐藏/恢复全部桌宠");
                        return;
                    }
                    DesktopPetLogger.Warn("热键", HotkeyLabels[i] + " 注册失败（已被其他程序占用），尝试下一个组合");
                }
                DesktopPetLogger.Warn("热键", "所有候选组合均被占用，全局热键不可用；托盘菜单仍可隐藏桌宠");
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Error("热键", "全局热键初始化失败", ex);
            }
        }

        private void StopGlobalHotkey()
        {
            try
            {
                if (hotkeySource == null) return;
                UnregisterHotKey(hotkeySource.Handle, HotkeyId);
                hotkeySource.RemoveHook(HotkeyWndProc);
                hotkeySource.Dispose();
                hotkeySource = null;
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Warn("热键", "注销全局热键失败", ex);
            }
        }

        private IntPtr HotkeyWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != WM_HOTKEY || wParam.ToInt32() != HotkeyId) return IntPtr.Zero;
            handled = true;
            try
            {
                ToggleAllPetsVisible();
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Error("热键", "热键切换桌宠可见性失败", ex);
            }
            return IntPtr.Zero;
        }

        private void ToggleAllPetsVisible()
        {
            if (petWindows.Count == 0)
            {
                // 之前被完全关闭：热键负责重新拉起
                SetPetEnabled(true, false);
                return;
            }
            bool anyVisible = petWindows.Any(kv => kv.Value != null && kv.Value.IsVisible && !mergedGuests.ContainsKey(kv.Key));
            foreach (var kv in petWindows)
            {
                if (kv.Value == null) continue;
                if (!anyVisible && mergedGuests.ContainsKey(kv.Key)) continue;
                try
                {
                    kv.Value.SetHiddenByUser(anyVisible);
                }
                catch (Exception ex)
                {
                    DesktopPetLogger.Warn("热键", "切换单个桌宠可见性失败", ex);
                }
            }
            string label = string.IsNullOrEmpty(activeHotkeyLabel) ? "热键" : activeHotkeyLabel;
            ReportTask?.Invoke("音乐桌宠", "完成",
                anyVisible ? "已隐藏全部桌宠（" + label + "）" : "已恢复全部桌宠（" + label + "）");
        }

        public void InitializeOnStartup()
        {
            DesktopPetLogger.Info("桌宠", "开始启动初始化。");
            if (config.Enabled)
            {
                SetPetEnabled(true, false);
            }
            UpdateTrackPollTimerState();
            RefreshUiAccent();
            life.UpdateConfig(config);
            life.Start();
            if (!bondTimer.IsEnabled) bondTimer.Start();
        }

        public void ApplyConfig(DesktopPetConfig next, bool persist = true)
        {
            if (next == null) return;
            config = next.Clone();
            config.Normalize();

            if (persist)
            {
                string err = DesktopPetStore.Save(config);
                if (err != null) ReportTask?.Invoke("桌宠设置", "部分失败", "配置保存失败：" + err);
            }

            pomodoro.UpdateConfig(config);
            bond.Enabled = config.StateEnabled;
            audioMeter.Sensitivity = (float)config.AudioSensitivity;
            audioMeter.SetEnabled(config.Enabled && config.AudioReactive);
            UpdateTrackPollTimerState();
            life.UpdateConfig(config);

            SyncActiveWindow(false);
            RefreshUiAccent();
            ConfigChanged?.Invoke(config.Clone());
        }

        public void SetPetEnabled(bool enabled, bool persist = true)
        {
            config.Enabled = enabled;
            if (persist)
            {
                string err = DesktopPetStore.Save(config);
                if (err != null) ReportTask?.Invoke("桌宠开关", "部分失败", "配置保存失败：" + err);
            }

            audioMeter.Sensitivity = (float)config.AudioSensitivity;
            audioMeter.SetEnabled(config.Enabled && config.AudioReactive);
            UpdateTrackPollTimerState();
            SyncActiveWindow(true);
            if (enabled)
            {
                // 从托盘/热键显式开启时，清掉「用户主动隐藏」标记，确保桌宠真的回到桌面上
                foreach (var win in petWindows.Values)
                {
                    if (win != null && win.IsHiddenByUser) win.SetHiddenByUser(false);
                }
            }
            ConfigChanged?.Invoke(config.Clone());
            ReportTask?.Invoke("音乐桌宠", "完成", enabled ? "桌面音乐桌宠已开启。" : "桌面音乐桌宠已隐藏。");
        }

        private void UpdateTrackPollTimerState()
        {
            bool needPoll = config.Enabled || string.Equals(config.UiAccentMode, "album", StringComparison.OrdinalIgnoreCase);
            if (needPoll) trackPollTimer.Start();
            else trackPollTimer.Stop();
        }

        public void RefreshUiAccent(NetEaseTrackSnapshot snap = null)
        {
            RefreshTrackAndAccentAsync(forceAccentRefresh: true, providedSnap: snap);
        }

        private void RefreshTrackAndAccentAsync(bool forceAccentRefresh = false, NetEaseTrackSnapshot providedSnap = null)
        {
            if (Interlocked.Exchange(ref accentPollBusy, 1) == 1) return;
            string mode = (config.UiAccentMode ?? "album").Trim();
            bool shouldUpdateHistory = config.Enabled;

            Task.Run(() =>
            {
                try
                {
                    var current = providedSnap ?? NetEaseTransport.GetTrackSnapshot();
                    if (shouldUpdateHistory)
                    {
                        UpdateListeningHistory(current);
                    }

                    System.Windows.Media.Color? nextColor = null;
                    bool shouldNotifyAccent = false;

                    if (string.Equals(mode, "system", StringComparison.OrdinalIgnoreCase))
                    {
                        nextColor = null;
                        lastAccentTrackKey = "";
                        shouldNotifyAccent = forceAccentRefresh || !hasAppliedUiAccent || lastAppliedUiAccent.HasValue;
                    }
                    else if (mode.StartsWith("#", StringComparison.Ordinal))
                    {
                        try
                        {
                            var obj = System.Windows.Media.ColorConverter.ConvertFromString(mode);
                            if (obj is System.Windows.Media.Color c) nextColor = c;
                        }
                        catch { nextColor = null; }
                        lastAccentTrackKey = "";
                        shouldNotifyAccent = forceAccentRefresh || !hasAppliedUiAccent || !Nullable.Equals(lastAppliedUiAccent, nextColor);
                    }
                    else
                    {
                        string trackKey = current != null ? (current.TrackKey ?? "") : "";
                        if (string.IsNullOrEmpty(trackKey))
                        {
                            lastAccentTrackKey = "";
                            nextColor = null;
                            shouldNotifyAccent = forceAccentRefresh || !hasAppliedUiAccent || lastAppliedUiAccent.HasValue;
                        }
                        else if (forceAccentRefresh || !hasAppliedUiAccent || !string.Equals(trackKey, lastAccentTrackKey, StringComparison.Ordinal))
                        {
                            byte r, g, b;
                            if (NetEaseTransport.TryGetCurrentAlbumAccentColor(out r, out g, out b))
                            {
                                lastAccentTrackKey = trackKey;
                                nextColor = System.Windows.Media.Color.FromRgb(r, g, b);
                                shouldNotifyAccent = true;
                            }
                            else if (!hasAppliedUiAccent)
                            {
                                nextColor = null;
                                shouldNotifyAccent = true;
                            }
                        }
                    }

                    if (shouldNotifyAccent && (!hasAppliedUiAccent || !Nullable.Equals(lastAppliedUiAccent, nextColor) || forceAccentRefresh))
                    {
                        hasAppliedUiAccent = true;
                        lastAppliedUiAccent = nextColor;
                        uiDispatcher.BeginInvoke(new Action(() =>
                        {
                            UiAccentChanged?.Invoke(nextColor);
                            ForEachPetWindow(w => w.ApplyThemeAccent(nextColor));
                        }));
                    }
                }
                finally
                {
                    Interlocked.Exchange(ref accentPollBusy, 0);
                }
            });
        }

        public void TogglePet()
        {
            SetPetEnabled(!config.Enabled, true);
        }

        public void ResetPosition()
        {
            config.Left = double.NaN;
            config.Top = double.NaN;

            // 多开时每只桌宠都要回到默认区域，并错开一点避免完全重叠。
            if (config.Pets != null && config.Pets.Count > 0)
            {
                var work = System.Windows.SystemParameters.WorkArea;
                double width = Math.Max(220, config.SizePx + 50);
                double height = Math.Max(230, config.SizePx + 90);
                double virtualLeft = System.Windows.SystemParameters.VirtualScreenLeft;
                double virtualTop = System.Windows.SystemParameters.VirtualScreenTop;

                for (int i = 0; i < config.Pets.Count; i++)
                {
                    var pet = config.Pets[i];
                    if (pet == null) continue;
                    pet.Left = Math.Max(virtualLeft + 8, work.Right - width - 22 - i * 48);
                    pet.Top = Math.Max(virtualTop + 8, work.Bottom - height - 8 - i * 36);
                }
            }

            DesktopPetStore.Save(config);
            SyncActiveWindow(true);
            ConfigChanged?.Invoke(config.Clone());
        }

        public void ShowBubble(string text)
        {
            ForEachVisibleWindow(w => w.ShowBubble(text));
        }

        private void ShowBubbleToPet(string text, string petId)
        {
            ForPetWindow(petId, w => w.ShowBubble(text));
        }

        private void ForPetWindow(string petId, Action<DesktopPetWindow> action)
        {
            if (string.IsNullOrWhiteSpace(petId))
            {
                ForEachVisibleWindow(action);
                return;
            }
            DesktopPetWindow win;
            if (petWindows.TryGetValue(petId, out win) && win != null && win.IsVisible)
                action(win);
        }

        private string ResolveAiPersona(string petId)
        {
            var pet = config.Pets != null && !string.IsNullOrWhiteSpace(petId)
                ? config.Pets.Find(p => string.Equals(p.Id, petId, StringComparison.OrdinalIgnoreCase))
                : null;
            return pet != null && !string.IsNullOrWhiteSpace(pet.AiPersona) ? pet.AiPersona : config.AiPersona;
        }

        public void ClearAiHistory()
        {
            aiService.ClearHistory();
            ReportTask?.Invoke("桌宠 AI", "完成", "已清空桌宠对话记忆。");
        }

        public async void SendAiChatAsync(string userText, string petId = null)
        {
            if (string.IsNullOrWhiteSpace(userText)) return;
            var snap = NetEaseTransport.GetTrackSnapshot();
            UpdateListeningHistory(snap);
            string listeningSummary = BuildListeningContextSummary(snap);
            string audioAtmosphere = audioMeter.GetAtmosphereSummary();
            string persona = ResolveAiPersona(petId);
            string bondContext = bond.DescribeForAi(petId);

            ForPetWindow(petId, w => w.SetAiThinking(true));
            ShowBubbleToPet("💭 思考中…", petId);
            var res = await aiService.ChatAsync(userText.Trim(), persona, pomodoro.GetSnapshot(), listeningSummary, audioAtmosphere, bondContext, petId);
            ForPetWindow(petId, w => w.SetAiThinking(false));
            if (res.Item1)
            {
                ForPetWindow(petId, w => w.TriggerHappyReaction());
                ShowBubbleToPet(res.Item2, petId);
            }
            else
            {
                ShowBubbleToPet(res.Item2, petId);
                ReportTask?.Invoke("桌宠 AI 对话", "失败", res.Item2);
            }
        }

        public async void CommentCurrentSongAsync(string petId = null)
        {
            if (!config.Enabled) SetPetEnabled(true, true);
            var snap = NetEaseTransport.GetTrackSnapshot();
            UpdateListeningHistory(snap);
            string listeningSummary = BuildListeningContextSummary(snap);
            string audioAtmosphere = audioMeter.GetAtmosphereSummary();
            string persona = ResolveAiPersona(petId);
            string bondContext = bond.DescribeForAi(petId);

            ForPetWindow(petId, w => w.SetAiThinking(true));
            ShowBubbleToPet("🎵 正在听这首歌…", petId);
            var res = await aiService.CommentCurrentSongAsync(persona, pomodoro.GetSnapshot(), listeningSummary, audioAtmosphere, bondContext, petId);
            ForPetWindow(petId, w => w.SetAiThinking(false));
            if (res.Item1)
            {
                ForPetWindow(petId, w => w.TriggerHappyReaction());
                ShowBubbleToPet(res.Item2, petId);
            }
            else
            {
                ShowBubbleToPet(res.Item2, petId);
                ReportTask?.Invoke("桌宠 AI 锐评", "失败", res.Item2);
            }
        }

        private void UpdateListeningHistory(NetEaseTrackSnapshot snap)
        {
            if (snap == null || string.IsNullOrWhiteSpace(snap.TrackKey)) return;
            lock (historyLock)
            {
                if (!string.Equals(lastTrackKey, snap.TrackKey, StringComparison.Ordinal))
                {
                    if (!string.IsNullOrWhiteSpace(lastTrackDisplay))
                    {
                        if (recentTracks.Count == 0 || !string.Equals(recentTracks[recentTracks.Count - 1], lastTrackDisplay, StringComparison.Ordinal))
                        {
                            recentTracks.Add(lastTrackDisplay);
                            while (recentTracks.Count > 4) recentTracks.RemoveAt(0);
                        }
                    }
                    lastTrackKey = snap.TrackKey;
                    lastTrackDisplay = snap.DisplayName;
                    currentLoopCount = 1;
                    lastPositionSec = snap.HasTimeline ? snap.Position.TotalSeconds : 0;
                    if (!string.IsNullOrWhiteSpace(snap.DisplayName))
                    {
                        DesktopPetLogger.Info("播放", "切歌：" + snap.DisplayName + " | 状态=" + snap.State
                            + " | 总长=" + (snap.HasTimeline ? snap.EndTime.TotalSeconds.ToString("F0") + "s" : "未知"));
                    }
                    return;
                }

                if (snap.HasTimeline)
                {
                    double posSec = snap.Position.TotalSeconds;
                    if (lastPositionSec - posSec >= 20.0 && posSec < 15.0)
                    {
                        currentLoopCount++;
                    }
                    lastPositionSec = posSec;
                }
            }
        }

        private string BuildListeningContextSummary(NetEaseTrackSnapshot current)
        {
            if (current == null || string.IsNullOrWhiteSpace(current.DisplayName)) return "";
            var sb = new StringBuilder();
            lock (historyLock)
            {
                if (recentTracks.Count > 0)
                {
                    sb.Append("最近切歌轨迹：");
                    for (int i = 0; i < recentTracks.Count; i++)
                    {
                        sb.Append("《").Append(recentTracks[i]).Append("》→ ");
                    }
                    sb.Append("当前《").Append(current.DisplayName).Append("》");
                }
                if (currentLoopCount >= 2)
                {
                    if (sb.Length > 0) sb.Append("；");
                    sb.Append("已单曲循环 ").Append(currentLoopCount).Append(" 遍");
                }
            }

            if (current.HasTimeline && current.EndTime.TotalSeconds > 10.0)
            {
                double ratio = current.Position.TotalSeconds / current.EndTime.TotalSeconds;
                string stage = ratio < 0.18 ? "刚开头" : (ratio > 0.82 ? "快结束了" : "听到一半");
                if (sb.Length > 0) sb.Append("；");
                sb.Append("当前进度：").Append(stage);
            }

            return sb.ToString();
        }

        public void SpawnNewPet()
        {
            if (config.Pets == null) config.Pets = new List<PetProfile>();
            var basePet = config.Pets.Count > 0 ? config.Pets[config.Pets.Count - 1] : null;
            double offset = 60;
            double nextLeft = (basePet != null && !double.IsNaN(basePet.Left)) ? basePet.Left + offset : double.NaN;
            double nextTop = (basePet != null && !double.IsNaN(basePet.Top)) ? basePet.Top + offset : double.NaN;
            var newPet = new PetProfile
            {
                Id = "pet_" + Guid.NewGuid().ToString("N").Substring(0, 8),
                Name = GenerateUniquePetName(config.Pets),
                SkinPath = basePet != null ? basePet.SkinPath : config.SkinPath,
                Left = nextLeft,
                Top = nextTop,
                AiPersona = basePet != null ? basePet.AiPersona : config.AiPersona,
                Visible = true,
                // 新增桌宠默认不带场景：一只宠一个「家」在叙事上更自洽，也避免每多一只就多一份场景渲染。
                // 想要场景的用户可在设置页对任意一只手动开启，能力没有削减。
                McSceneEnabled = false,
                McScenePreset = basePet != null ? basePet.McScenePreset : config.McScenePreset,
                McLitematicPath = basePet != null ? basePet.McLitematicPath : config.McLitematicPath,
                McBeaconColor = basePet != null ? basePet.McBeaconColor : config.McBeaconColor,
                McRedstoneLampMode = basePet != null ? basePet.McRedstoneLampMode : config.McRedstoneLampMode,
                PoseOverride = basePet != null ? basePet.PoseOverride : "follow",
                MultiPetSlots = basePet != null && basePet.MultiPetSlots != null
                    ? basePet.MultiPetSlots.Select(s => s.Clone()).ToList()
                    : (config.MultiPetSlots != null ? config.MultiPetSlots.Select(s => s.Clone()).ToList() : new List<MultiPetSlotConfig>())
            };
            config.Pets.Add(newPet);
            if (!config.Enabled) config.Enabled = true;
            string saveError = DesktopPetStore.Save(config);
            if (saveError != null) DesktopPetLogger.Warn("桌宠", "新增桌宠后保存配置失败：" + saveError);
            DesktopPetLogger.Info("桌宠", "新增桌宠 " + newPet.Name + "（" + newPet.Id + "），当前共 " + config.Pets.Count + " 只。");
            SyncActiveWindow(false);
            ConfigChanged?.Invoke(config.Clone());
        }

        private static string GenerateUniquePetName(List<PetProfile> pets)
        {
            int index = 1;
            string candidate;
            do
            {
                candidate = "桌宠 " + index++;
            }
            while (pets != null && pets.Exists(p => p != null &&
                string.Equals(p.Name, candidate, StringComparison.OrdinalIgnoreCase)));
            return candidate;
        }

        public void TogglePetVisible(string petId)
        {
            if (config.Pets == null || string.IsNullOrWhiteSpace(petId)) return;
            var pet = config.Pets.Find(p => string.Equals(p.Id, petId, StringComparison.OrdinalIgnoreCase));
            if (pet == null) return;
            pet.Visible = !pet.Visible;
            DesktopPetStore.Save(config);
            SyncActiveWindow(false);
            ConfigChanged?.Invoke(config.Clone());
        }

        public void RemovePet(string petId)
        {
            if (config.Pets == null || string.IsNullOrWhiteSpace(petId)) return;
            if (config.Pets.Count <= 1)
            {
                SetPetEnabled(false, true);
                return;
            }
            config.Pets.RemoveAll(p => string.Equals(p.Id, petId, StringComparison.OrdinalIgnoreCase));
            DesktopPetStore.Save(config);
            SyncActiveWindow(false);
            ConfigChanged?.Invoke(config.Clone());
        }

        private DesktopPetConfig BuildWindowConfig(PetProfile pet)
        {
            var winCfg = config.Clone();
            if (pet != null)
            {
                winCfg.SkinPath = pet.SkinPath;
                winCfg.Left = pet.Left;
                winCfg.Top = pet.Top;
                winCfg.AiPersona = pet.AiPersona;
                winCfg.McSceneEnabled = pet.McSceneEnabled;
                winCfg.McScenePreset = pet.McScenePreset;
                winCfg.McLitematicPath = pet.McLitematicPath;
                winCfg.McBeaconColor = pet.McBeaconColor;
                winCfg.McRedstoneLampMode = pet.McRedstoneLampMode;
                winCfg.PoseOverride = pet.PoseOverride ?? "follow";
                // 静态同框槽位配置已归档留作后续 DLC，当前只注入运行时合体访客，避免覆盖来串门的角色
                winCfg.MultiPetSlots = new List<MultiPetSlotConfig>();

                foreach (var kv in mergedGuests)
                {
                    if (!string.Equals(kv.Value, pet.Id, StringComparison.OrdinalIgnoreCase)) continue;
                    var guest = config.Pets != null ? config.Pets.FirstOrDefault(p => p != null && string.Equals(p.Id, kv.Key, StringComparison.OrdinalIgnoreCase)) : null;
                    if (guest == null) continue;
                    winCfg.MultiPetSlots.Add(new MultiPetSlotConfig
                    {
                        SlotKey = "guest:" + guest.Id,
                        SkinPath = guest.SkinPath,
                        PoseOverride = "follow"
                    });
                }
            }
            return winCfg;
        }

        private void SyncActiveWindow(bool placeWindow)
        {
            if (!config.Enabled)
            {
                CloseAllPetWindows();
                return;
            }

            if (config.Pets == null || config.Pets.Count == 0)
            {
                config.Normalize();
            }

            var activeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pet in config.Pets)
            {
                if (pet == null || string.IsNullOrWhiteSpace(pet.Id)) continue;
                activeIds.Add(pet.Id);

                DesktopPetWindow win;
                petWindows.TryGetValue(pet.Id, out win);

                if (!pet.Visible)
                {
                    mergedGuests.Remove(pet.Id);
                    if (win != null)
                    {
                        try { win.Close(); } catch { }
                        petWindows.Remove(pet.Id);
                    }
                    continue;
                }

                if (mergedGuests.ContainsKey(pet.Id))
                {
                    if (win != null && win.IsVisible) win.Hide();
                    continue;
                }

                var winCfg = BuildWindowConfig(pet);
                if (win == null)
                {
                    string capturedId = pet.Id;
                    try
                    {
                        win = new DesktopPetWindow(pet.Id, winCfg, audioMeter, pomodoro, bond);
                        win.PositionCommitted += (left, top) => OnPetPositionCommitted(capturedId, left, top);
                        win.DragFinished += (cx, cy) => HandlePetDragFinished(capturedId, cx, cy);
                        win.OpenSettingsRequested += () => OpenPageRequested?.Invoke();
                        win.ToggleClickThroughRequested += () =>
                        {
                            var updated = config.Clone();
                            updated.ClickThrough = !updated.ClickThrough;
                            ApplyConfig(updated, true);
                            ReportTask?.Invoke("音乐桌宠", "完成", updated.ClickThrough ? "已开启鼠标穿透，可在「桌宠与番茄钟」页面关闭。" : "已关闭鼠标穿透。");
                        };
                        win.ToggleSceneRequested += () => TogglePetScene(capturedId);
                        win.LightingModeChanged += mode =>
                        {
                            var updated = config.Clone();
                            updated.McLightingMode = string.IsNullOrWhiteSpace(mode) ? "auto" : mode.Trim().ToLowerInvariant();
                            ApplyConfig(updated, false);
                        };
                        win.VisitPetRequested += targetId => StartMergeSequence(capturedId, targetId);
                        win.SplitGuestRequested += guestId => SplitGuest(guestId);
                        win.GetVisitTargets = () => GetVisitTargetsFor(capturedId);
                        win.GetMergedGuests = () => GetMergedGuestsFor(capturedId);
                        win.HidePetRequested += () => RemovePet(capturedId);
                        win.SpawnCompanionRequested += SpawnNewPet;
                        win.AiChatSubmitted += text => SendAiChatAsync(text, capturedId);
                        win.AiCommentSongRequested += () => CommentCurrentSongAsync(capturedId);
                        win.PomodoroPresetChangeRequested += preset =>
                        {
                            var updated = config.Clone();
                            updated.PomodoroPreset = (preset ?? "classic").Trim().ToLowerInvariant();
                            ApplyConfig(updated, true);
                            ReportTask?.Invoke("番茄钟", "完成", "专注节奏已切换，倒计时已重新开始。");
                        };
                        win.UpdatePomodoroState(pomodoro.GetSnapshot());
                        win.ApplyThemeAccent(lastAppliedUiAccent);
                        win.ApplyLifeBlock(life.Current);
                        petWindows[pet.Id] = win;
                        win.Show();
                        DesktopPetLogger.Info("桌宠", "创建桌宠窗口：" + pet.Name + "（" + pet.Id + "）");
                    }
                    catch (Exception ex)
                    {
                        // 单只桌宠创建失败不应拖垮整次启动，记录后继续处理其它桌宠
                        win = null;
                        petWindows.Remove(pet.Id);
                        DesktopPetLogger.Error("桌宠", "创建桌宠窗口失败：" + pet.Name + "（" + pet.Id + "）", ex);
                        ReportTask?.Invoke("桌宠创建", "部分失败", "「" + pet.Name + "」窗口创建失败，详见运行日志。");
                    }
                }
                else
                {
                    win.ApplyConfig(winCfg, placeWindow);
                    win.ApplyThemeAccent(lastAppliedUiAccent);
                    win.ApplyLifeBlock(life.Current);
                    if (!win.IsVisible && !win.IsHiddenByUser) win.Show();
                }
            }

            var toRemove = new List<string>();
            foreach (var kv in petWindows)
            {
                if (!activeIds.Contains(kv.Key)) toRemove.Add(kv.Key);
            }
            foreach (var id in toRemove)
            {
                try { petWindows[id].Close(); } catch { }
                petWindows.Remove(id);
            }
        }

        private void OnPetPositionCommitted(string petId, double left, double top)
        {
            if (config.Pets != null)
            {
                var pet = config.Pets.Find(p => string.Equals(p.Id, petId, StringComparison.OrdinalIgnoreCase));
                if (pet != null)
                {
                    pet.Left = left;
                    pet.Top = top;
                }
                if (config.Pets.Count > 0 && string.Equals(config.Pets[0].Id, petId, StringComparison.OrdinalIgnoreCase))
                {
                    config.Left = left;
                    config.Top = top;
                }
            }
            else
            {
                config.Left = left;
                config.Top = top;
            }
            DesktopPetStore.Save(config);
        }

        private void OnPomodoroStateChanged(PomodoroStateSnapshot snap)
        {
            if (snap != null)
            {
                config.TodayCompletedPomodoros = snap.TodayCompleted;
                config.TotalCompletedPomodoros = snap.TotalCompleted;
            }
            ForEachPetWindow(w => w.UpdatePomodoroState(snap));
            PomodoroChanged?.Invoke(snap);
        }

        private void OnLifeBlockChanged(LifeBlockState state)
        {
            ForEachPetWindow(w => w.ApplyLifeBlock(state));
        }

        private void OnLifeEventFired(LifeEvent ev)
        {
            if (ev == null) return;
            var win = GetPrimaryWindow();
            if (win == null) return;
            if (ev.IsBubble) win.ShowLifeBubble(ev.Text, ev.Seconds);
            else win.PlayLifePose(ev.Pose, ev.Seconds);
        }

        /// <summary>随机事件只由第一只可见桌宠出声，避免多开时同时说话。</summary>
        private DesktopPetWindow GetPrimaryWindow()
        {
            if (config.Pets != null)
            {
                foreach (var p in config.Pets)
                {
                    if (p == null || !p.Visible) continue;
                    DesktopPetWindow w;
                    if (petWindows.TryGetValue(p.Id, out w) && w != null && w.IsVisible) return w;
                }
            }
            foreach (var w in petWindows.Values)
            {
                if (w != null && w.IsVisible) return w;
            }
            return null;
        }

        private LifeRuntimeContext GetLifeContext()
        {
            var w = GetPrimaryWindow();
            if (w == null) return new LifeRuntimeContext { PetVisible = false };
            return new LifeRuntimeContext
            {
                PetVisible = true,
                MusicPlaying = w.IsMusicPlaying,
                Phase = w.CurrentPomodoroPhase
            };
        }

        private void ForEachPetWindow(Action<DesktopPetWindow> action)
        {
            if (action == null) return;
            foreach (var w in petWindows.Values)
            {
                if (w != null) action(w);
            }
        }

        private void ForEachVisibleWindow(Action<DesktopPetWindow> action)
        {
            if (action == null) return;
            foreach (var w in petWindows.Values)
            {
                if (w != null && w.IsVisible) action(w);
            }
        }

        private int GetHostGuestCount(string hostId)
        {
            int count = 0;
            foreach (var v in mergedGuests.Values)
            {
                if (string.Equals(v, hostId, StringComparison.OrdinalIgnoreCase)) count++;
            }
            return count;
        }

        private int GetHostGuestCapacity(string hostId)
        {
            if (config.Pets == null) return 0;
            var hostPet = config.Pets.FirstOrDefault(p => p != null && string.Equals(p.Id, hostId, StringComparison.OrdinalIgnoreCase));
            if (hostPet == null || string.IsNullOrWhiteSpace(hostPet.McLitematicPath) || !System.IO.File.Exists(hostPet.McLitematicPath))
                return 0;
            string err;
            var model = LitematicParser.Load(hostPet.McLitematicPath, out err);
            if (model == null || model.ArmorStands == null) return 0;
            return Math.Max(0, model.ArmorStands.Count - 1);
        }

        private void TogglePetScene(string petId)
        {
            var updated = config.Clone();
            if (updated.Pets != null)
            {
                var pet = updated.Pets.FirstOrDefault(p => p != null && string.Equals(p.Id, petId, StringComparison.OrdinalIgnoreCase));
                if (pet != null)
                {
                    // 有伙伴做客中不允许关闭场景
                    if (pet.McSceneEnabled && GetHostGuestCount(petId) > 0) return;

                    pet.McSceneEnabled = !pet.McSceneEnabled;
                    if (updated.Pets[0] != null && string.Equals(updated.Pets[0].Id, petId, StringComparison.OrdinalIgnoreCase))
                    {
                        updated.McSceneEnabled = pet.McSceneEnabled;
                    }
                }
            }
            ApplyConfig(updated, false);
        }

        private List<Tuple<string, string, bool>> GetVisitTargetsFor(string selfId)
        {
            var list = new List<Tuple<string, string, bool>>();
            if (config.Pets == null) return list;
            foreach (var p in config.Pets)
            {
                if (p == null || !p.Visible || string.Equals(p.Id, selfId, StringComparison.OrdinalIgnoreCase)) continue;
                if (mergedGuests.ContainsKey(p.Id)) continue;
                DesktopPetWindow w;
                if (petWindows.TryGetValue(p.Id, out w) && w != null && w.IsVisible)
                {
                    bool canJoin = GetHostGuestCount(p.Id) < GetHostGuestCapacity(p.Id);
                    list.Add(Tuple.Create(p.Id, string.IsNullOrWhiteSpace(p.Name) ? p.Id : p.Name, canJoin));
                }
            }
            return list;
        }

        private List<Tuple<string, string>> GetMergedGuestsFor(string hostId)
        {
            var list = new List<Tuple<string, string>>();
            if (config.Pets == null) return list;
            foreach (var kv in mergedGuests)
            {
                if (!string.Equals(kv.Value, hostId, StringComparison.OrdinalIgnoreCase)) continue;
                var guest = config.Pets.FirstOrDefault(p => p != null && string.Equals(p.Id, kv.Key, StringComparison.OrdinalIgnoreCase));
                string name = guest != null && !string.IsNullOrWhiteSpace(guest.Name) ? guest.Name : kv.Key;
                list.Add(Tuple.Create(kv.Key, name));
            }
            return list;
        }

        private void HandlePetDragFinished(string guestId, double cx, double cy)
        {
            if (mergedGuests.ContainsKey(guestId)) return;
            foreach (var kv in petWindows)
            {
                if (string.Equals(kv.Key, guestId, StringComparison.OrdinalIgnoreCase)) continue;
                if (mergedGuests.ContainsKey(kv.Key)) continue;
                var hostWin = kv.Value;
                if (hostWin == null || !hostWin.IsVisible) continue;

                double hx = hostWin.Left + hostWin.ActualWidth * 0.5;
                double hy = hostWin.Top + hostWin.ActualHeight * 0.5;
                double dist = Math.Sqrt((cx - hx) * (cx - hx) + (cy - hy) * (cy - hy));
                if (dist < 150.0)
                {
                    StartMergeSequence(guestId, kv.Key);
                    return;
                }
            }
        }

        private void StartMergeSequence(string guestId, string hostId)
        {
            if (string.Equals(guestId, hostId, StringComparison.OrdinalIgnoreCase)) return;
            if (mergedGuests.ContainsKey(guestId) || mergedGuests.ContainsKey(hostId)) return;
            // 若 guest 自身已是宿主，暂不套娃合并
            if (mergedGuests.Values.Any(v => string.Equals(v, guestId, StringComparison.OrdinalIgnoreCase))) return;

            DesktopPetWindow guestWin, hostWin;
            if (!petWindows.TryGetValue(guestId, out guestWin) || guestWin == null) return;
            if (!petWindows.TryGetValue(hostId, out hostWin) || hostWin == null || !hostWin.IsVisible) return;

            int cap = GetHostGuestCapacity(hostId);
            if (GetHostGuestCount(hostId) >= cap)
            {
                guestWin.PlayBouncePop(cap <= 0 ? "那边场景没有空位啦~" : "那边已经坐满啦~");
                return;
            }

            double sideOffset = guestWin.Left < hostWin.Left ? -guestWin.ActualWidth * 0.45 : hostWin.ActualWidth * 0.45;
            double targetLeft = hostWin.Left + sideOffset;
            double targetTop = hostWin.Top;

            guestWin.WalkToAndFadeOut(targetLeft, targetTop, "来找你玩啦！", () =>
            {
                mergedGuests[guestId] = hostId;
                // 仅在合并瞬间帮宿主自动展开场景，之后右键「收起/展开场景」可自由切换
                if (config.Pets != null)
                {
                    var hostPet = config.Pets.FirstOrDefault(p => p != null && string.Equals(p.Id, hostId, StringComparison.OrdinalIgnoreCase));
                    if (hostPet != null)
                    {
                        if (!hostPreMergeSceneState.ContainsKey(hostId))
                            hostPreMergeSceneState[hostId] = hostPet.McSceneEnabled;
                        hostPet.McSceneEnabled = true;
                        if (config.Pets[0] != null && string.Equals(config.Pets[0].Id, hostId, StringComparison.OrdinalIgnoreCase))
                            config.McSceneEnabled = true;
                    }
                }
                RefreshSinglePetWindow(hostId);
                hostWin.PlayBouncePop("欢迎来做客~");
            });
        }

        private void SplitGuest(string guestId)
        {
            string hostId;
            if (!mergedGuests.TryGetValue(guestId, out hostId)) return;
            mergedGuests.Remove(guestId);

            bool stillHasGuests = mergedGuests.Values.Any(v => string.Equals(v, hostId, StringComparison.OrdinalIgnoreCase));
            bool prevScene;
            if (!stillHasGuests && hostPreMergeSceneState.TryGetValue(hostId, out prevScene))
            {
                hostPreMergeSceneState.Remove(hostId);
                if (config.Pets != null)
                {
                    var hostPet = config.Pets.FirstOrDefault(p => p != null && string.Equals(p.Id, hostId, StringComparison.OrdinalIgnoreCase));
                    if (hostPet != null)
                    {
                        hostPet.McSceneEnabled = prevScene;
                        if (config.Pets[0] != null && string.Equals(config.Pets[0].Id, hostId, StringComparison.OrdinalIgnoreCase))
                            config.McSceneEnabled = prevScene;
                    }
                }
            }

            RefreshSinglePetWindow(hostId);

            DesktopPetWindow hostWin, guestWin;
            petWindows.TryGetValue(hostId, out hostWin);
            if (petWindows.TryGetValue(guestId, out guestWin) && guestWin != null)
            {
                if (hostWin != null)
                {
                    guestWin.Left = hostWin.Left + Math.Max(140.0, hostWin.ActualWidth * 0.72);
                    guestWin.Top = hostWin.Top;
                }
                guestWin.Show();
                guestWin.PlayEntranceAnimation("下次再来玩~");
            }
        }

        private void RefreshSinglePetWindow(string petId)
        {
            if (config.Pets == null) return;
            var pet = config.Pets.FirstOrDefault(p => p != null && string.Equals(p.Id, petId, StringComparison.OrdinalIgnoreCase));
            DesktopPetWindow win;
            if (pet != null && petWindows.TryGetValue(petId, out win) && win != null)
            {
                win.ApplyConfig(BuildWindowConfig(pet), false);
            }
        }

        private void CloseAllPetWindows()
        {
            mergedGuests.Clear();
            hostPreMergeSceneState.Clear();
            foreach (var w in petWindows.Values)
            {
                try { if (w != null) w.Close(); } catch { }
            }
            petWindows.Clear();
        }

        public void Dispose()
        {
            trackPollTimer.Stop();
            bondTimer.Stop();
            StopGlobalHotkey();
            CloseAllPetWindows();
            life.Dispose();
            audioMeter.Dispose();
            pomodoro.Dispose();
        }
    }
}
