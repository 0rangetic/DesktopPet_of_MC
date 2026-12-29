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
    internal sealed partial class DesktopPetController
    {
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

                string listeningSummary = await Task.Run(() => SystemMediaSessionReader.GetListeningSummary());
                var res = await aiService.ReactToPatAsync(intensity, rapidCount, persona, pomodoro.GetSnapshot(), listeningSummary, audioAtmosphere, bondContext, petId);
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

    }
}
