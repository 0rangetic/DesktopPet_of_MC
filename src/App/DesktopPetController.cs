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
        private readonly McMaidSyncService mcSync = new McMaidSyncService();
        private readonly CrossDimLetterService letterService = new CrossDimLetterService();
        private readonly DispatcherTimer bondTimer;
        private readonly DispatcherTimer mcSyncTimer;
        private readonly Dictionary<string, DateTime> lastMcWarnUtc = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private DateTime lastBondTickUtc = DateTime.UtcNow;
        private string lastPassportSignature;
        private int lastCompletedPomodoros;
        private string lastAppliedThemeKey = "";
        private System.Windows.Media.Color? lastAppliedUiAccent;
        private bool hasAppliedUiAccent;
        private readonly Dispatcher uiDispatcher;
        private DesktopPetConfig config;
        private readonly Dictionary<string, DesktopPetWindow> petWindows = new Dictionary<string, DesktopPetWindow>(StringComparer.OrdinalIgnoreCase);
        // 运行时合体状态：guestId -> hostId（不写盘，重启自动恢复独立窗口）
        private readonly Dictionary<string, string> mergedGuests = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // 记录宿主做客前的场景开关状态，分开到剩最后一人时自动恢复
        private readonly Dictionary<string, bool> hostPreMergeSceneState = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        // 合体动画过渡中占位，防止互吃或超容并发合并
        private readonly HashSet<string> mergingPets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // 正在进行 AI 对话/锐评的桌宠 ID，避免并发请求写乱记忆
        private readonly HashSet<string> aiChatInFlight = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public event Action<string, string, string> ReportTask;
        public event Action<DesktopPetConfig> ConfigChanged;
        public event Action<PomodoroStateSnapshot> PomodoroChanged;
        public event Action OpenPageRequested;
        public event Action OpenDebugRequested;
        public event Action<System.Windows.Media.Color?> UiAccentChanged;
        public event Action<string, string> UiThemeChanged;

        public DesktopPetConfig Config { get { return config.Clone(); } }

        /// <summary>关系状态服务：设置页读「相处 N 天 · 等级」，也可重置单只。</summary>
        public PetBondService Bond { get { return bond; } }
        public McMaidSyncService McSync { get { return mcSync; } }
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

            life = new PetLifeService(config);
            life.ContextProvider = GetLifeContext;
            life.BlockChanged += OnLifeBlockChanged;
            life.EventFired += OnLifeEventFired;

            // 关系状态：1 分钟一次轻量回落 + 有效音乐陪伴计时，不进渲染循环
            lastCompletedPomodoros = config.TotalCompletedPomodoros;
            bond = new PetBondService();
            bond.Enabled = config.StateEnabled;
            bondTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(1) };
            bondTimer.Tick += delegate
            {
                if (!IsPetVisible) return;
                DateTime now = DateTime.UtcNow;
                TimeSpan elapsed = now - lastBondTickUtc;
                lastBondTickUtc = now;
                bond.Tick(elapsed);
                mcSync.TickOfflineHunger(elapsed);

                // 仅在正常 1 分钟节奏（过滤休眠/锁屏跳变）且桌宠可见并播放音乐时累计有效陪伴时长
                if (elapsed > TimeSpan.Zero && elapsed <= TimeSpan.FromMinutes(2))
                {
                    foreach (var kv in petWindows)
                    {
                        var w = kv.Value;
                        if (w == null || !w.IsVisible || !w.IsMusicPlaying) continue;
                        int upgradedTier;
                        bool musicRewarded = bond.RecordMusicMinute(kv.Key, out upgradedTier);
                        if (musicRewarded)
                        {
                            string maidUuid = GetBoundMaidUuid(kv.Key);
                            if (!string.IsNullOrEmpty(maidUuid))
                            {
                                var _ = ApplyMcFavorabilityDeltaAsync(kv.Key, maidUuid, 1, isPat: false, showFeedback: false);
                            }
                        }
                        if (upgradedTier > 0) w.NotifyTierUp(upgradedTier);
                    }
                }
            };

            mcSyncTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(15) };
            mcSyncTimer.Tick += async (s, e) =>
            {
                if (!IsPetVisible) return;
                try { await RefreshMcSyncAsync(); }
                catch (Exception ex) { DesktopPetLogger.Error("MC 同步", "定时刷新异常", ex); }
            };
            mcSyncTimer.Start();
            var _initMc = RefreshMcSyncAsync();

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
        private const int MOD_WIN = 0x0008;
        private const int MOD_NOREPEAT = 0x4000;

        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, int fsModifiers, int vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private HwndSource hotkeySource;
        private string activeHotkeyLabel = "";

        /// <summary>当前实际注册成功的热键组合（供托盘提示显示），注册失败时为空。</summary>
        internal string HotkeyLabel { get { return activeHotkeyLabel; } }

        /// <summary>把修饰键位 + 虚拟键码转成「Ctrl+Alt+P」这样的显示文本。</summary>
        internal static string FormatHotkey(int mods, int vk)
        {
            var parts = new List<string>();
            if ((mods & MOD_CONTROL) != 0) parts.Add("Ctrl");
            if ((mods & MOD_ALT) != 0) parts.Add("Alt");
            if ((mods & MOD_SHIFT) != 0) parts.Add("Shift");
            if ((mods & MOD_WIN) != 0) parts.Add("Win");
            parts.Add(System.Windows.Input.KeyInterop.KeyFromVirtualKey(vk).ToString());
            return string.Join("+", parts);
        }

        /// <summary>
        /// 设置页调用：试注册新热键（冲突检测就是试注册——Windows 没有「查询是否被占用」的接口）。
        /// 成功则写入配置并生效；失败则恢复旧热键，返回错误文本。无需校验组合是否合理，用户说了算。
        /// </summary>
        internal string TrySetHotkey(int mods, int vk)
        {
            if (hotkeySource == null) return "热键窗口未就绪";
            IntPtr h = hotkeySource.Handle;
            UnregisterHotKey(h, HotkeyId);
            if (RegisterHotKey(h, HotkeyId, mods | MOD_NOREPEAT, vk))
            {
                activeHotkeyLabel = FormatHotkey(mods, vk);
                DesktopPetLogger.Info("热键", "热键已改为：" + activeHotkeyLabel);
                config.HotkeyMods = mods;
                config.HotkeyKey = vk;
                ApplyConfig(config, true);
                return "";
            }
            // 新组合被占用：把旧的拿回来
            if (config.HotkeyKey != 0 && RegisterHotKey(h, HotkeyId, config.HotkeyMods | MOD_NOREPEAT, config.HotkeyKey))
                activeHotkeyLabel = FormatHotkey(config.HotkeyMods, config.HotkeyKey);
            else
                activeHotkeyLabel = "";
            DesktopPetLogger.Warn("热键", FormatHotkey(mods, vk) + " 注册失败（已被其他程序占用）");
            return FormatHotkey(mods, vk) + " 已被其他程序占用";
        }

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

                // 只尝试用户配置的这一个组合，不再自动退让；被占用就留空，用户去设置页换
                string label = FormatHotkey(config.HotkeyMods, config.HotkeyKey);
                if (RegisterHotKey(hotkeySource.Handle, HotkeyId, config.HotkeyMods | MOD_NOREPEAT, config.HotkeyKey))
                {
                    activeHotkeyLabel = label;
                    DesktopPetLogger.Info("热键", "全局热键已注册：" + label + " 隐藏/恢复全部桌宠");
                    return;
                }
                DesktopPetLogger.Warn("热键", label + " 注册失败（已被其他程序占用），全局热键不可用；请在设置页更换，托盘菜单仍可隐藏桌宠");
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
                if (mergedGuests.ContainsKey(kv.Key)) continue;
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
            RefreshRuntimeActivity();
            ReportTask?.Invoke("DeskCraft", "完成",
                anyVisible ? "已隐藏全部桌宠（" + label + "）" : "已恢复全部桌宠（" + label + "）");
        }

        private bool HasAnyActivePetWindow()
        {
            foreach (var w in petWindows.Values)
            {
                if (w != null && w.IsVisible && !w.IsHiddenByUser) return true;
            }
            return false;
        }

        /// <summary>统一门控后台音频采集与定时轮询：运行态全部桌宠隐藏时自动暂停，恢复可见时立刻重启。</summary>
        private void RefreshRuntimeActivity()
        {
            bool active = config.Enabled && HasAnyActivePetWindow();
            audioMeter.Sensitivity = (float)config.AudioSensitivity;
            audioMeter.SetEnabled(active && config.AudioReactive);

            if (active)
            {
                if (!bondTimer.IsEnabled)
                {
                    lastBondTickUtc = DateTime.UtcNow;
                    bondTimer.Start();
                }
                if (!mcSyncTimer.IsEnabled) mcSyncTimer.Start();
            }
            else
            {
                bondTimer.Stop();
                mcSyncTimer.Stop();
            }
        }

        public void InitializeOnStartup()
        {
            DesktopPetLogger.Info("桌宠", "开始启动初始化。");
            bool allPetsHidden = config.Pets != null && config.Pets.Count > 0 && config.Pets.All(p => p == null || !p.Visible);
            if (!config.Enabled || allPetsHidden)
            {
                if (allPetsHidden)
                {
                    var firstPet = config.Pets.FirstOrDefault(p => p != null);
                    if (firstPet != null) firstPet.Visible = true;
                }
                DesktopPetLogger.Info("桌宠", "检测到启动时所有桌宠均处于隐藏状态，已自动恢复显示第一个桌宠。");
                SetPetEnabled(true, true);
            }
            else
            {
                SetPetEnabled(true, false);
            }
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
            SyncActiveWindow(true);
            if (enabled)
            {
                // 从托盘/热键显式开启时，清掉「用户主动隐藏」标记，确保桌宠真的回到桌面上（跳过合体做客中的访客）
                foreach (var kv in petWindows)
                {
                    if (mergedGuests.ContainsKey(kv.Key)) continue;
                    var win = kv.Value;
                    if (win != null && win.IsHiddenByUser) win.SetHiddenByUser(false);
                }
            }
            RefreshRuntimeActivity();
            ConfigChanged?.Invoke(config.Clone());
            ReportTask?.Invoke("DeskCraft", "完成", enabled ? "DeskCraft 桌宠已开启。" : "DeskCraft 桌宠已隐藏。");
        }

        public void RefreshUiAccent()
        {
            string presetId = ThemeEngine.NormalizePresetId(config.UiThemePreset);
            string mode = (config.UiAccentMode ?? "theme").Trim();
            string themeKey = presetId + "|" + mode + "|" + (config.UiDynamicBackground ? "1" : "0");
            var preset = ThemeEngine.GetPreset(presetId);
            System.Windows.Media.Color effective = ThemeEngine.ResolveEffectiveAccent(preset, mode);
            System.Windows.Media.Color? nextColor = effective;

            if (!hasAppliedUiAccent || !string.Equals(lastAppliedThemeKey, themeKey, StringComparison.OrdinalIgnoreCase) || !Nullable.Equals(lastAppliedUiAccent, nextColor))
            {
                hasAppliedUiAccent = true;
                lastAppliedThemeKey = themeKey;
                lastAppliedUiAccent = nextColor;
                UiThemeChanged?.Invoke(presetId, mode);
                UiAccentChanged?.Invoke(nextColor);
                ForEachPetWindow(w => w.ApplyThemeAccent(nextColor));
            }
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

        private void ForPetWindowAnyVisibility(string petId, Action<DesktopPetWindow> action)
        {
            if (action == null) return;
            if (string.IsNullOrWhiteSpace(petId))
            {
                ForEachPetWindow(action);
                return;
            }
            DesktopPetWindow win;
            if (petWindows.TryGetValue(petId, out win) && win != null)
                action(win);
        }

        private string ResolveEffectivePetId(string petId)
        {
            if (!string.IsNullOrWhiteSpace(petId)) return petId.Trim();
            if (config.Pets != null)
            {
                foreach (var p in config.Pets)
                {
                    if (p == null || string.IsNullOrWhiteSpace(p.Id) || !p.Visible) continue;
                    DesktopPetWindow w;
                    if (petWindows.TryGetValue(p.Id, out w) && w != null && w.IsVisible) return p.Id;
                }
                foreach (var p in config.Pets)
                {
                    if (p != null && !string.IsNullOrWhiteSpace(p.Id)) return p.Id;
                }
            }
            return "pet_default";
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
            petId = ResolveEffectivePetId(petId);
            if (aiChatInFlight.Contains(petId))
            {
                ShowBubbleToPet("还在想上一句呢，稍等一下~", petId);
                return;
            }
            aiChatInFlight.Add(petId);
            try
            {
                string audioAtmosphere = audioMeter.GetAtmosphereSummary();
                string persona = ResolveAiPersona(petId);
                string bondContext = bond.DescribeForAi(petId);
                string maidUuid = GetBoundMaidUuid(petId);
                string mcDesc = !string.IsNullOrEmpty(maidUuid) ? mcSync.DescribeForAi(maidUuid) : null;
                if (!string.IsNullOrEmpty(mcDesc))
                    bondContext = string.IsNullOrEmpty(bondContext) ? mcDesc : (bondContext + "；" + mcDesc);
                string diaryDesc = mcSync.DescribeCrossDiaryForAi();
                if (!string.IsNullOrEmpty(diaryDesc))
                    bondContext = string.IsNullOrEmpty(bondContext) ? diaryDesc : (bondContext + "；" + diaryDesc);

                int nowHour = DateTime.Now.Hour;
                if (nowHour >= 23 || nowHour <= 4)
                    mcSync.RecordDesktopNote("昨晚熬夜到 " + DateTime.Now.ToString("HH:mm") + " 还在桌面上陪着");

                ForPetWindow(petId, w => w.SetAiThinking(true));
                ShowBubbleToPet("💭 思考中…", petId);
                var res = await aiService.ChatAsync(userText.Trim(), persona, pomodoro.GetSnapshot(), null, audioAtmosphere, bondContext, petId);
                ForPetWindowAnyVisibility(petId, w => w.SetAiThinking(false));
                if (res.Item1)
                {
                    int upgradedTier;
                    bond.RecordChat(petId, out upgradedTier);
                    if (!string.IsNullOrEmpty(maidUuid))
                    {
                        var _ = ApplyMcFavorabilityDeltaAsync(petId, maidUuid, 2, isPat: false, showFeedback: false);
                    }
                    ForPetWindow(petId, w =>
                    {
                        w.TriggerHappyReaction();
                        if (upgradedTier > 0) w.NotifyTierUp(upgradedTier);
                    });
                    ShowBubbleToPet(res.Item2, petId);
                }
                else
                {
                    ShowBubbleToPet(res.Item2, petId);
                    ReportTask?.Invoke("桌宠 AI 对话", "失败", res.Item2);
                }
            }
            catch (Exception ex)
            {
                ForPetWindowAnyVisibility(petId, w => w.SetAiThinking(false));
                DesktopPetLogger.Error("桌宠 AI", "SendAiChatAsync 异常", ex);
                ShowBubbleToPet("对话出了点小状况，请稍后再试。", petId);
            }
            finally
            {
                aiChatInFlight.Remove(petId);
                ForPetWindowAnyVisibility(petId, w => w.SetAiThinking(false));
            }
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

        public void HideSinglePet(string petId)
        {
            if (config.Pets == null || config.Pets.Count <= 1)
            {
                SetPetEnabled(false, true);
                return;
            }
            if (string.IsNullOrWhiteSpace(petId)) return;
            var pet = config.Pets.Find(p => string.Equals(p.Id, petId, StringComparison.OrdinalIgnoreCase));
            if (pet == null) return;
            if (pet.Visible) TogglePetVisible(pet.Id);
        }

        public void TogglePetVisible(string petId)
        {
            if (config.Pets == null || string.IsNullOrWhiteSpace(petId)) return;
            var pet = config.Pets.Find(p => string.Equals(p.Id, petId, StringComparison.OrdinalIgnoreCase));
            if (pet == null) return;
            pet.Visible = !pet.Visible;
            if (pet.Visible && !config.Enabled)
            {
                config.Enabled = true;
            }
            if (!pet.Visible)
            {
                SplitAllGuestsOfHost(pet.Id);
                mergedGuests.Remove(pet.Id);
            }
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
            SplitAllGuestsOfHost(petId);
            mergedGuests.Remove(petId);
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
                winCfg.BedrockTextureIndex = pet.BedrockTextureIndex;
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
                CloseAllPetWindows(true);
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
                    SplitAllGuestsOfHost(pet.Id);
                    mergedGuests.Remove(pet.Id);
                    if (win != null)
                    {
                        petWindows.Remove(pet.Id);
                        if (win.IsVisible)
                        {
                            var closing = win;
                            closing.PlayExitAnimation(() =>
                            {
                                try { closing.Close(); } catch { }
                            }, PetExitStyle.EnderPearl);
                        }
                        else
                        {
                            try { win.Close(); } catch { }
                        }
                    }
                    continue;
                }

                if (mergedGuests.ContainsKey(pet.Id))
                {
                    if (win != null) win.SetMergedHidden(true);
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
                        win.SizeCommitted += size =>
                        {
                            var updated = config.Clone();
                            updated.SizePx = size;
                            ApplyConfig(updated, true);
                        };
                        win.OpenSettingsRequested += () => OpenPageRequested?.Invoke();
                        win.OpenDebugRequested += () => OpenDebugRequested?.Invoke();
                        win.ToggleClickThroughRequested += () =>
                        {
                            var updated = config.Clone();
                            updated.ClickThrough = !updated.ClickThrough;
                            ApplyConfig(updated, true);
                            ReportTask?.Invoke("DeskCraft", "完成", updated.ClickThrough ? "已开启鼠标穿透，可在「DeskCraft」设置页面关闭。" : "已关闭鼠标穿透。");
                        };
                        win.ToggleSceneRequested += () => TogglePetScene(capturedId);
                        win.LightingModeChanged += mode =>
                        {
                            var updated = config.Clone();
                            updated.McLightingMode = string.IsNullOrWhiteSpace(mode) ? "auto" : mode.Trim().ToLowerInvariant();
                            ApplyConfig(updated, false);
                        };
                        win.MultiPetSyncModeChanged += mode =>
                        {
                            var updated = config.Clone();
                            updated.MultiPetSyncMode = string.Equals(mode, "staggered", StringComparison.OrdinalIgnoreCase) ? "staggered" : "synced";
                            ApplyConfig(updated, true);
                        };
                        win.VisitPetRequested += targetId => StartMergeSequence(capturedId, targetId);
                        win.SplitGuestRequested += guestId => SplitGuest(guestId);
                        win.GetVisitTargets = () => GetVisitTargetsFor(capturedId);
                        win.GetMergedGuests = () => GetMergedGuestsFor(capturedId);
                        win.HidePetRequested += () => HideSinglePet(capturedId);
                        win.RemovePetRequested += () => RemovePet(capturedId);
                        win.SpawnCompanionRequested += SpawnNewPet;
                        win.AiChatSubmitted += text => SendAiChatAsync(text, capturedId);
                        win.GetMcStatusSummary = () => GetMcMaidStatusText(capturedId);
                        win.GetMcMaidSnapshot = () => GetMcMaidSnapshot(capturedId);
                        win.GetMcPantrySnacks = () => mcSync.GetPantrySnacks();
                        win.FeedMcSnackRequested = itemId => { var _ = FeedPetFromMcPantryAsync(capturedId, itemId); };
                        win.FeedMcSnackAsync = itemId => FeedPetFromMcPantryAsync(capturedId, itemId);
                        win.PetPatted += () => OnPetPattedForMc(capturedId);
                        win.PetPattedDetailed += (intensity, rapidCount) => TryTriggerAiPatReactionAsync(capturedId, intensity, rapidCount);
                        win.PomodoroPresetChangeRequested += preset =>
                        {
                            var updated = config.Clone();
                            updated.PomodoroPreset = (preset ?? "classic").Trim().ToLowerInvariant();
                            ApplyConfig(updated, true);
                            ReportTask?.Invoke("番茄钟", "完成", "专注节奏已切换，倒计时已重新开始。");
                        };
                        win.BedrockTextureChangeRequested += texIdx =>
                        {
                            var updated = config.Clone();
                            if (updated.Pets != null)
                            {
                                var target = updated.Pets.FirstOrDefault(p => p != null && string.Equals(p.Id, capturedId, StringComparison.OrdinalIgnoreCase));
                                if (target != null)
                                {
                                    target.BedrockTextureIndex = Math.Max(0, texIdx);
                                    if (updated.Pets.Count > 0 && updated.Pets[0] == target)
                                        updated.BedrockTextureIndex = target.BedrockTextureIndex;
                                }
                            }
                            ApplyConfig(updated, false);
                        };
                        win.WindowPerchChanged += enabled => SetWindowPerchEnabled(enabled);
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
                SplitAllGuestsOfHost(id);
                mergedGuests.Remove(id);
                var closingWin = petWindows[id];
                petWindows.Remove(id);
                if (closingWin != null && closingWin.IsVisible)
                {
                    closingWin.PlayExitAnimation(() =>
                    {
                        try { closingWin.Close(); } catch { }
                    }, PetExitStyle.EnderPearl);
                }
                else
                {
                    try { closingWin?.Close(); } catch { }
                }
            }
            RefreshRuntimeActivity();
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
                if (snap.TotalCompleted > lastCompletedPomodoros)
                {
                    lastCompletedPomodoros = snap.TotalCompleted;
                    DesktopPetStore.Save(config);
                    foreach (var kv in petWindows)
                    {
                        var w = kv.Value;
                        if (w == null || !w.IsVisible) continue;
                        int upgradedTier;
                        bond.RecordFocusComplete(kv.Key, out upgradedTier);
                        string maidUuid = GetBoundMaidUuid(kv.Key);
                        if (!string.IsNullOrEmpty(maidUuid))
                        {
                            var _ = ApplyMcFavorabilityDeltaAsync(kv.Key, maidUuid, 3, isPat: false, showFeedback: false);
                        }
                        w.NotifyFocusCompleted(upgradedTier);
                    }
                    var _b1 = mcSync.QueueDesktopBlessingAsync("homeward_bound", 600, "在桌面完成了 1 个专注番茄钟");
                    var _b2 = mcSync.QueueDesktopBlessingAsync("maid_blessing", 600, null);
                    ShowBubble("✨ 专注完成！已为 MC 角色送上「归心似箭」与「女仆的祝福」~");
                }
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

        private void SplitAllGuestsOfHost(string hostId)
        {
            if (string.IsNullOrWhiteSpace(hostId)) return;
            var guests = mergedGuests
                .Where(kv => string.Equals(kv.Value, hostId, StringComparison.OrdinalIgnoreCase))
                .Select(kv => kv.Key)
                .ToList();
            foreach (var gid in guests)
            {
                SplitGuest(gid);
            }
        }

        private void StartMergeSequence(string guestId, string hostId)
        {
            if (string.Equals(guestId, hostId, StringComparison.OrdinalIgnoreCase)) return;
            if (mergingPets.Contains(guestId) || mergingPets.Contains(hostId)) return;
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

            mergingPets.Add(guestId);
            mergingPets.Add(hostId);

            double sideOffset = guestWin.Left < hostWin.Left ? -guestWin.ActualWidth * 0.45 : hostWin.ActualWidth * 0.45;
            double targetLeft = hostWin.Left + sideOffset;
            double targetTop = hostWin.Top;

            guestWin.WalkToAndFadeOut(targetLeft, targetTop, "来找你玩啦！", () =>
            {
                mergingPets.Remove(guestId);
                mergingPets.Remove(hostId);

                DesktopPetWindow curHost, curGuest;
                if (!petWindows.TryGetValue(hostId, out curHost) || curHost == null || !curHost.IsVisible ||
                    mergedGuests.ContainsKey(hostId) || GetHostGuestCount(hostId) >= GetHostGuestCapacity(hostId))
                {
                    if (petWindows.TryGetValue(guestId, out curGuest) && curGuest != null)
                    {
                        curGuest.SetMergedHidden(false);
                        curGuest.Show();
                    }
                    return;
                }

                guestWin.SetMergedHidden(true);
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
                curHost.PlayBouncePop("欢迎来做客~");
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
                guestWin.SetMergedHidden(false);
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

        internal void PlayExitAllAndThen(Action onDone, PetExitStyle style = PetExitStyle.EnderPearl)
        {
            CloseAllPetWindows(true, onDone, style);
        }

        private void CloseAllPetWindows(bool animate = false, Action onAllClosed = null, PetExitStyle style = PetExitStyle.EnderPearl)
        {
            mergedGuests.Clear();
            hostPreMergeSceneState.Clear();
            mergingPets.Clear();
            var snapshot = petWindows.Values.Where(w => w != null).ToList();
            petWindows.Clear();

            if (!animate)
            {
                foreach (var w in snapshot)
                {
                    try { w.Close(); } catch { }
                }
                onAllClosed?.Invoke();
                return;
            }

            var visible = snapshot.Where(w => w.IsVisible).ToList();
            foreach (var w in snapshot)
            {
                if (!w.IsVisible)
                {
                    try { w.Close(); } catch { }
                }
            }

            if (visible.Count == 0)
            {
                onAllClosed?.Invoke();
                return;
            }

            bool finished = false;
            int remaining = visible.Count;
            DispatcherTimer fallbackTimer = null;

            Action completeOnce = () =>
            {
                if (finished) return;
                finished = true;
                if (fallbackTimer != null)
                {
                    fallbackTimer.Stop();
                    fallbackTimer = null;
                }
                foreach (var w in visible)
                {
                    try { w.Close(); } catch { }
                }
                onAllClosed?.Invoke();
            };

            fallbackTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1400) };
            fallbackTimer.Tick += delegate { completeOnce(); };
            fallbackTimer.Start();

            foreach (var w in visible)
            {
                var closing = w;
                closing.PlayExitAnimation(() =>
                {
                    try { closing.Close(); } catch { }
                    remaining--;
                    if (remaining <= 0) completeOnce();
                }, style);
            }
        }

        private string GetBoundMaidUuid(string petId)
        {
            if (config.Pets == null || string.IsNullOrWhiteSpace(petId)) return "";
            var pet = config.Pets.FirstOrDefault(p => p != null && string.Equals(p.Id, petId, StringComparison.OrdinalIgnoreCase));
            return pet != null && !string.IsNullOrWhiteSpace(pet.McMaidUuid) ? pet.McMaidUuid.Trim() : "";
        }

        public McMaidSnapshot GetMcMaidSnapshot(string petId)
        {
            string maidUuid = GetBoundMaidUuid(petId);
            if (string.IsNullOrEmpty(maidUuid)) return null;
            return mcSync.GetCachedMaid(maidUuid);
        }

        public string GetMcMaidStatusText(string petId)
        {
            string maidUuid = GetBoundMaidUuid(petId);
            if (string.IsNullOrEmpty(maidUuid)) return "";
            var snap = mcSync.GetCachedMaid(maidUuid);
            if (snap == null) return "🔗 已绑定 MC 女仆（等待同步…）";
            string title = !string.IsNullOrWhiteSpace(snap.Name) ? snap.Name : (!string.IsNullOrWhiteSpace(snap.ModelId) ? snap.ModelId.Replace("geckolib:", "") : "女仆");
            string mode = snap.FromLiveBridge ? "在线" : "休假";
            return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "🦊 {0} ({1}) · Lv{2} 好感 {3} · 饱食 {4}/20 · 血量 {5:0.#}/{6:0.#}",
                title, mode, snap.FavorabilityLevel, snap.Favorability, snap.Hunger, snap.Health, snap.MaxHealth);
        }

        private int mcSyncBusy;

        public async System.Threading.Tasks.Task RefreshMcSyncAsync()
        {
            if (Interlocked.Exchange(ref mcSyncBusy, 1) == 1) return;
            try
            {
                var savePaths = (config.Pets ?? new List<PetProfile>())
                    .Where(p => p != null && !string.IsNullOrWhiteSpace(p.McSavePath))
                    .Select(p => p.McSavePath)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                await mcSync.RefreshAsync(savePaths);

                if (config.Pets == null) return;
                foreach (var pet in config.Pets)
                {
                    if (pet == null || string.IsNullOrWhiteSpace(pet.McMaidUuid)) continue;
                    var snap = mcSync.GetCachedMaid(pet.McMaidUuid);
                    if (snap == null) continue;

                    bond.SyncFromMcFavorability(pet.Id, snap.Favorability);

                    // 低饱食或低血量轻提示（30 分钟冷却，且仅在窗口可见时）
                    DesktopPetWindow win;
                    if (petWindows.TryGetValue(pet.Id, out win) && win != null && win.IsVisible)
                    {
                        bool lowHunger = snap.Hunger <= 4;
                        bool lowHp = snap.MaxHealth > 0 && snap.Health < snap.MaxHealth * 0.4;
                        if (lowHunger || lowHp)
                        {
                            DateTime lastWarn;
                            if (!lastMcWarnUtc.TryGetValue(pet.Id, out lastWarn) || (DateTime.UtcNow - lastWarn).TotalMinutes >= 30)
                            {
                                lastMcWarnUtc[pet.Id] = DateTime.UtcNow;
                                string msg = lowHp
                                    ? "呜…MC 里血量有点低了，喂点好吃的吧~"
                                    : "肚子咕咕叫啦…右键「投喂零食」给我吃点东西吧~";
                                win.ShowLifeBubble(msg, 4.0);
                            }
                        }
                    }
                }

                var freshFootprints = await mcSync.PullNewMcFootprintsAsync();
                if (freshFootprints != null && freshFootprints.Count > 0)
                {
                    var latest = freshFootprints[freshFootprints.Count - 1];
                    string bubble = string.Equals(latest.Track, "outing", StringComparison.OrdinalIgnoreCase)
                        ? "✨ 刚刚在 MC 里" + latest.Summary + "，下次还要一起去呀~"
                        : "🏠 刚刚看到你在 MC 里" + latest.Summary + "，我就在这里守着你呢~";
                    ShowBubble(bubble);
                }

                CheckPassportTransition();
                await SyncLettersNowAsync(quietOnEmpty: true);
                await CheckMilestoneAutoLetterAsync();
            }
            finally
            {
                Interlocked.Exchange(ref mcSyncBusy, 0);
            }
        }

        internal McPassportInfo ReadPassport()
        {
            return mcSync.ReadPassport();
        }

        internal System.Threading.Tasks.Task<McPassportActionResult> ExportPassportAsync()
        {
            return mcSync.ExportPassportAsync();
        }

        internal System.Threading.Tasks.Task<McPassportActionResult> ImportPassportAsync()
        {
            return mcSync.ImportPassportAsync();
        }

        private void CheckPassportTransition()
        {
            var p = mcSync.ReadPassport();
            string curSig = p == null ? "none" : (p.Status ?? "") + "|" + (p.ExportedAt ?? "");
            if (lastPassportSignature == null)
            {
                lastPassportSignature = curSig;
                return;
            }
            if (string.Equals(lastPassportSignature, curSig, StringComparison.Ordinal)) return;

            bool wasStored = lastPassportSignature.StartsWith("stored|", StringComparison.OrdinalIgnoreCase);
            lastPassportSignature = curSig;

            if (p != null && string.Equals(p.Status, "stored", StringComparison.OrdinalIgnoreCase))
            {
                string maidName = string.IsNullOrWhiteSpace(p.MaidName) ? "她" : p.MaidName;
                ForEachVisibleWindow(w => w.PlayEntranceAnimation(maidName + "已经收进跨次元魂符啦，下个世界见~"));
                mcSync.RecordDesktopNote("刚把" + maidName + "收进跨次元魂符，准备跨存档搬家");
            }
            else if (wasStored && p != null && string.Equals(p.Status, "consumed", StringComparison.OrdinalIgnoreCase))
            {
                ShowBubble("搬家完成~在新世界也请多关照");
                string maidName = string.IsNullOrWhiteSpace(p.MaidName) ? "女仆" : p.MaidName;
                mcSync.RecordDesktopNote("已在新世界迎回" + maidName);
            }
        }

        private async System.Threading.Tasks.Task<McFeedResult> FeedPetFromMcPantryAsync(string petId, string itemId)
        {
            string maidUuid = GetBoundMaidUuid(petId);
            if (string.IsNullOrEmpty(maidUuid))
            {
                ShowBubbleToPet("还没有在设置页绑定 MC 女仆哦~", petId);
                return new McFeedResult { Success = false, Error = "未绑定 MC 女仆" };
            }
            McFeedResult res = await mcSync.FeedMaidFromPantryAsync(maidUuid, itemId);
            if (res.Success)
            {
                if (res.UpdatedSnapshot != null) bond.SyncFromMcFavorability(petId, res.UpdatedSnapshot.Favorability);
                ForPetWindow(petId, w =>
                {
                    w.TriggerHappyReaction();
                    w.ShowFloatingFeedback("+" + res.Nutrition + " 饱食  +" + res.FavDelta + " 好感 ♥",
                        System.Windows.Media.Color.FromRgb(253, 224, 71));
                    w.ShowLifeBubble(res.IsOnline
                        ? "啊呜~ " + res.FoodName + "好好吃！好感和饱食度都涨啦~"
                        : "啊呜~ 吃掉 " + res.FoodName + " 啦，下次进 MC 会自动同步过去~", 3.5);
                });
            }
            else
            {
                ShowBubbleToPet(string.IsNullOrEmpty(res.Error) ? "零食袋空啦，去 MC 次元箱补点货吧~" : res.Error, petId);
            }
            return res;
        }

        private const double AiPatCooldownSeconds = 45.0;
        private readonly Dictionary<string, DateTime> lastAiPatUtc =
            new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private readonly Random patAiRng = new Random();

        private async void TryTriggerAiPatReactionAsync(string petId, double intensity, int rapidCount)
        {
            if (!aiService.IsAiConfigured()) return;

            string key = string.IsNullOrWhiteSpace(petId) ? "default" : petId.Trim();
            DateTime now = DateTime.UtcNow;
            DateTime last;
            if (lastAiPatUtc.TryGetValue(key, out last) && (now - last).TotalSeconds < AiPatCooldownSeconds)
                return;

            if (rapidCount < 5 && patAiRng.NextDouble() >= 0.40)
                return;

            lastAiPatUtc[key] = now;
            try
            {
                string audioAtmosphere = audioMeter.GetAtmosphereSummary();
                string persona = ResolveAiPersona(petId);
                string bondContext = bond.DescribeForAi(petId);
                string maidUuid = GetBoundMaidUuid(petId);
                string mcDesc = !string.IsNullOrEmpty(maidUuid) ? mcSync.DescribeForAi(maidUuid) : null;
                if (!string.IsNullOrEmpty(mcDesc))
                    bondContext = string.IsNullOrEmpty(bondContext) ? mcDesc : (bondContext + "；" + mcDesc);
                string diaryDesc = mcSync.DescribeCrossDiaryForAi();
                if (!string.IsNullOrEmpty(diaryDesc))
                    bondContext = string.IsNullOrEmpty(bondContext) ? diaryDesc : (bondContext + "；" + diaryDesc);

                var res = await aiService.ReactToPatAsync(intensity, rapidCount, persona, pomodoro.GetSnapshot(), null, audioAtmosphere, bondContext, petId);
                if (res != null && res.Item1 && !string.IsNullOrWhiteSpace(res.Item2))
                {
                    ShowBubbleToPet(res.Item2, petId);
                }
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Warn("AI 摸头回应", ex.Message);
            }
        }

        private async void OnPetPattedForMc(string petId)
        {
            string maidUuid = GetBoundMaidUuid(petId);
            if (string.IsNullOrEmpty(maidUuid)) return;
            await ApplyMcFavorabilityDeltaAsync(petId, maidUuid, 1, isPat: true, showFeedback: true);
        }

        private async System.Threading.Tasks.Task ApplyMcFavorabilityDeltaAsync(string petId, string maidUuid, int delta, bool isPat, bool showFeedback)
        {
            try
            {
                int applied = await mcSync.QueueFavorabilityDeltaAsync(maidUuid, delta, isPat);
                if (applied <= 0) return;
                var snap = mcSync.GetCachedMaid(maidUuid);
                if (snap != null) bond.SyncFromMcFavorability(petId, snap.Favorability);
                if (showFeedback)
                {
                    ForPetWindow(petId, w => w.ShowFloatingFeedback("+" + applied + " 好感 ♥",
                        System.Windows.Media.Color.FromRgb(249, 168, 212)));
                }
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Warn("MC同步", "更新好感度失败", ex);
            }
        }

        internal CrossDimLetterService Letters { get { return letterService; } }

        internal void SetDesktopLetterBoxEnabled(bool enabled)
        {
            if (config.DesktopLetterBoxEnabled != enabled)
            {
                var updated = config.Clone();
                updated.DesktopLetterBoxEnabled = enabled;
                ApplyConfig(updated, false);
            }
            letterService.EnsureDesktopLetterBox(enabled);
        }

        internal async Task<Tuple<bool, string>> CaptureAndApplyHomeSnapshotAsync(string petId)
        {
            var pet = (config.Pets ?? new List<PetProfile>())
                .FirstOrDefault(p => p != null && string.Equals(p.Id, petId, StringComparison.OrdinalIgnoreCase))
                ?? (config.Pets != null && config.Pets.Count > 0 ? config.Pets[0] : null);
            string targetPetId = pet != null ? pet.Id : "";
            string maidUuid = pet != null ? (pet.McMaidUuid ?? "") : "";

            var res = await mcSync.CaptureHomeSnapshotAsync(maidUuid, 4);
            string snapshotPath = string.IsNullOrWhiteSpace(res.FilePath) ? McMaidSyncService.HomeSnapshotPath : res.FilePath;
            if (!File.Exists(snapshotPath))
            {
                return Tuple.Create(false, string.IsNullOrWhiteSpace(res.Message) ? "未找到家园拓印快照。" : res.Message);
            }

            var updated = config.Clone();
            updated.McSceneEnabled = true;
            updated.McScenePreset = "litematic";
            if (!updated.McLitematicLibrary.Any(x => string.Equals(x, snapshotPath, StringComparison.OrdinalIgnoreCase)))
            {
                updated.McLitematicLibrary.Insert(0, snapshotPath);
            }

            var targetPet = updated.Pets.FirstOrDefault(p => p != null && string.Equals(p.Id, targetPetId, StringComparison.OrdinalIgnoreCase));
            if (targetPet != null)
            {
                targetPet.McSceneEnabled = true;
                targetPet.McScenePreset = "litematic";
                targetPet.McLitematicPath = snapshotPath;
            }
            if (updated.Pets.Count == 0 || (targetPet != null && updated.Pets[0] == targetPet))
            {
                updated.McLitematicPath = snapshotPath;
            }

            ApplyConfig(updated, false);
            string tip = res.Ok ? res.Message : (res.Message + "（已为你加载本地上次拓印）");
            ShowBubbleToPet(res.Ok ? "🏠 已经把 MC 里的小屋拓印搬上桌面啦~" : "🏠 已加载上次保留的 MC 小屋拓印~", targetPetId);
            return Tuple.Create(true, tip);
        }

        internal async Task<Tuple<bool, string>> SendManualLetterAsync(string petId, string reason = "manual")
        {
            var pet = (config.Pets ?? new List<PetProfile>())
                .FirstOrDefault(p => p != null && string.Equals(p.Id, petId, StringComparison.OrdinalIgnoreCase))
                ?? (config.Pets != null && config.Pets.Count > 0 ? config.Pets[0] : null);
            string pid = pet != null ? pet.Id : "default";
            string maidName = pet != null && !string.IsNullOrWhiteSpace(pet.McMaidName) ? pet.McMaidName : (pet != null ? pet.Name : "桌面伴侣");
            var bondState = bond.Get(pid);
            int days = Math.Max(1, (int)(DateTime.UtcNow - bondState.FirstMeetUtc).TotalDays + 1);
            var footprints = mcSync.GetRecentFootprintSummaries();
            string persona = ResolveAiPersona(pid);

            var res = await letterService.CreateAndSendLetterAsync(
                pid, maidName, days, footprints, reason, config.DesktopLetterBoxEnabled, mcSync, aiService, persona);
            if (res.Item1)
            {
                ShowBubbleToPet("✉ " + res.Item2, pid);
            }
            return res;
        }

        internal async Task<string> SyncLettersNowAsync(bool quietOnEmpty = false)
        {
            var syncRes = await letterService.SyncIncomingLettersAsync(config.DesktopLetterBoxEnabled, mcSync);
            int incoming = syncRes.FromMcLetters.Count;
            int replies = syncRes.SentDesktopReplies.Count;

            if (incoming > 0)
            {
                var latest = syncRes.FromMcLetters[incoming - 1];
                string preview = latest.Pages != null && latest.Pages.Count > 0 ? latest.Pages[0] : "";
                if (preview.Length > 34) preview = preview.Substring(0, 34) + "…";
                ShowBubble("✉ 收到来自 MC 的《" + latest.Title + "》：" + preview);
            }
            if (replies > 0)
            {
                ShowBubble("📖 已读到你的桌面回信《" + syncRes.SentDesktopReplies[replies - 1] + "》，已同步成原版《成书》寄往 MC~");
            }

            if (!quietOnEmpty && incoming == 0 && replies == 0)
            {
                return "暂无新的 MC 来信或桌面回信。";
            }
            return $"已同步：MC来信 {incoming} 封，桌面回信 {replies} 封。";
        }

        private async Task CheckMilestoneAutoLetterAsync()
        {
            try
            {
                var pet = config.Pets != null && config.Pets.Count > 0 ? config.Pets[0] : null;
                string pid = pet != null ? pet.Id : "default";
                var bondState = bond.Get(pid);
                int days = Math.Max(1, (int)(DateTime.UtcNow - bondState.FirstMeetUtc).TotalDays + 1);
                var fps = mcSync.GetRecentFootprintSummaries();
                string reason;
                if (letterService.TryCheckMilestoneAutoLetter(days, fps.Count, out reason))
                {
                    await SendManualLetterAsync(pid, reason);
                }
            }
            catch { }
        }

        // ── 开发者调试辅助（仅 DebugWindow 调用）──

        internal async Task<string> DebugSimulatePomodoroCompleteAsync()
        {
            var updated = config.Clone();
            updated.TodayCompletedPomodoros++;
            updated.TotalCompletedPomodoros++;
            ApplyConfig(updated, false);
            await mcSync.QueueDesktopBlessingAsync("homeward_bound", 600, "刚刚完成了一次桌面专注");
            await mcSync.QueueDesktopBlessingAsync("maid_blessing", 600, "刚刚完成了一次桌面专注");
            ShowBubble("🍅 [调试] 已模拟番茄钟完成，并推送跨次元祝福！");
            return $"今日番茄={updated.TodayCompletedPomodoros}，总计={updated.TotalCompletedPomodoros}，已入队归心似箭+女仆祝福。";
        }

        internal string DebugAddBondDays(int days)
        {
            string pid = (config.Pets != null && config.Pets.Count > 0) ? config.Pets[0].Id : "default";
            bond.DebugAddDays(pid, days);
            var st = bond.Get(pid);
            int totalDays = Math.Max(1, (int)(DateTime.UtcNow - st.FirstMeetUtc).TotalDays + 1);
            return $"陪伴天数已推进 +{days} 天，当前累计第 {totalDays} 天。";
        }

        internal string DebugResetPatCooldown()
        {
            mcSync.DebugResetPatCooldown();
            return "已清零 MC 摸头 10 分钟冷却与今日摸头/同步配额。";
        }

        internal async Task<string> DebugInjectFootprintAsync(string track, string summary)
        {
            mcSync.DebugInjectFootprint(track, summary);
            var fresh = await mcSync.PullNewMcFootprintsAsync();
            if (fresh != null && fresh.Count > 0)
            {
                var latest = fresh[fresh.Count - 1];
                ShowBubble("✨ [调试足迹] " + latest.Summary);
            }
            return "已注入调试足迹：" + summary;
        }

        internal Task<string> DebugProbeMcStatusAsync()
        {
            return mcSync.ProbeStatusAsync();
        }

        internal void SetWindowPerchEnabled(bool enabled)
        {
            if (config.WindowPerchEnabled == enabled) return;
            var updated = config.Clone();
            updated.WindowPerchEnabled = enabled;
            ApplyConfig(updated, true);
            if (enabled)
            {
                ShowBubble("已开启窗沿停靠，我会蹲在活动窗口右上角陪你~");
            }
        }

        public void Dispose()
        {
            bondTimer.Stop();
            if (mcSyncTimer != null) mcSyncTimer.Stop();
            StopGlobalHotkey();
            CloseAllPetWindows(false);
            bond.Flush();
            mcSync.Flush();
            BlockTextureAssetStore.ReleaseArchive();
            life.Dispose();
            audioMeter.Dispose();
            pomodoro.Dispose();
        }
    }
}
