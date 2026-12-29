using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
namespace DesktopPet.Wpf
{
    public partial class DesktopPetView
    {
        private string transientMcStatusNote = "";

        private void SyncMcMaidUi(PetProfile activePet)
        {
            if (McSavePathBox == null || McMaidCombo == null || McSyncStatusText == null) return;

            string savePath = activePet != null ? (activePet.McSavePath ?? "") : "";
            string boundUuid = activePet != null ? (activePet.McMaidUuid ?? "") : "";
            if (!McSavePathBox.IsKeyboardFocusWithin) McSavePathBox.Text = savePath;

            var maids = controller != null ? controller.McSync.GetAllCachedMaids() : new List<McMaidSnapshot>();
            if (maids.Count == 0 && !string.IsNullOrWhiteSpace(savePath))
            {
                maids = McMaidSyncService.ScanSaveBackups(savePath);
            }

            McMaidCombo.Items.Clear();
            foreach (var m in maids)
            {
                var item = new ComboBoxItem { Content = m.DisplayLabel, Tag = m };
                McMaidCombo.Items.Add(item);
                if (!string.IsNullOrWhiteSpace(boundUuid) &&
                    string.Equals(m.Uuid, boundUuid, StringComparison.OrdinalIgnoreCase))
                {
                    McMaidCombo.SelectedItem = item;
                }
            }

            if (string.IsNullOrWhiteSpace(boundUuid))
            {
                McSyncStatusText.Text = maids.Count > 0
                    ? "已扫描到 " + maids.Count + " 位女仆，请在上方下拉框选择绑定。"
                    : "尚未绑定 MC 女仆。请先选择存档目录并点击「扫描女仆」。";
            }
            else
            {
                string status = controller != null ? controller.GetMcMaidStatusText(activePet.Id) : "";
                int snackCount = controller != null ? controller.McSync.GetPantrySnacks().Sum(s => s.Count) : 0;
                McSyncStatusText.Text = (string.IsNullOrWhiteSpace(status) ? "已绑定：" + boundUuid : status)
                    + " · 桌面零食袋存量：" + snackCount + " 份";
            }

            if (DesktopLetterBoxCheck != null && controller != null)
            {
                DesktopLetterBoxCheck.IsChecked = controller.Config.DesktopLetterBoxEnabled;
            }
            if (!string.IsNullOrWhiteSpace(transientMcStatusNote))
            {
                McSyncStatusText.Text = transientMcStatusNote.StartsWith("正在扫描", StringComparison.Ordinal)
                    ? transientMcStatusNote
                    : (McSyncStatusText.Text + "\n" + transientMcStatusNote);
            }
            RefreshPassportStatusText();
        }

        private void OnBrowseMcSaveClick(object sender, RoutedEventArgs e)
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = "选择 Minecraft 存档文件夹（包含 level.dat 和 data\\maid_backups 的目录）";
                if (!string.IsNullOrWhiteSpace(McSavePathBox?.Text) && Directory.Exists(McSavePathBox.Text))
                {
                    dlg.SelectedPath = McSavePathBox.Text;
                }
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    McSavePathBox.Text = dlg.SelectedPath;
                    CommitPetConfig((cfg, pet) => pet.McSavePath = dlg.SelectedPath);
                    OnScanMcMaidsClick(sender, e);
                }
            }
        }

        private async void OnScanMcMaidsClick(object sender, RoutedEventArgs e)
        {
            if (controller == null) return;
            try
            {
                string savePath = McSavePathBox != null ? McSavePathBox.Text.Trim() : "";
                transientMcStatusNote = "正在扫描 MC 实时桥接与存档备份…";
                CommitPetConfig((cfg, pet) => pet.McSavePath = savePath);
                if (McSyncStatusText != null) McSyncStatusText.Text = transientMcStatusNote;
                await controller.RefreshMcSyncAsync();
                transientMcStatusNote = "";
                if (controller == null || !IsLoaded) return;
                var activePet = GetSelectedPet(controller.Config);
                syncingUi = true;
                try
                {
                    SyncMcMaidUi(activePet);
                }
                finally
                {
                    syncingUi = false;
                }
            }
            catch (Exception ex)
            {
                transientMcStatusNote = "";
                DesktopPetLogger.Error("MC 同步", "扫描女仆存档失败", ex);
                if (McSyncStatusText != null) McSyncStatusText.Text = "扫描失败：" + ex.Message;
            }
        }

        private void OnMcMaidSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (syncingUi || McMaidCombo == null || controller == null) return;
            var item = McMaidCombo.SelectedItem as ComboBoxItem;
            var maid = item != null ? item.Tag as McMaidSnapshot : null;
            if (maid == null) return;

            string savePath = McSavePathBox != null ? McSavePathBox.Text.Trim() : "";
            string matchedSkin = null;
            int matchedTexIdx = 0;
            string skinNote = "";
            if (McSyncSkinOnBindCheck != null && McSyncSkinOnBindCheck.IsChecked == true)
            {
                McMaidSyncService.TryResolveSkinForMaid(maid, savePath, controller.Config, out matchedSkin, out matchedTexIdx, out skinNote);
            }

            string matchedPersona = null;
            string personaNote = "";
            if (McSyncPersonaOnBindCheck != null && McSyncPersonaOnBindCheck.IsChecked == true)
            {
                McMaidSyncService.TryBuildPersonaForMaid(maid, out matchedPersona, out personaNote);
            }

            string bindNote = string.Join("\n", new[] { skinNote, personaNote }.Where(s => !string.IsNullOrWhiteSpace(s)));
            transientMcStatusNote = bindNote;
            CommitPetConfig((cfg, pet) =>
            {
                pet.McSavePath = savePath;
                pet.McMaidUuid = maid.Uuid;
                pet.McMaidName = maid.Name;
                if (!string.IsNullOrWhiteSpace(matchedSkin))
                {
                    pet.SkinPath = matchedSkin;
                    pet.BedrockTextureIndex = matchedTexIdx;
                    if (cfg.Pets != null && cfg.Pets.Count > 0 && cfg.Pets[0] == pet)
                    {
                        cfg.SkinPath = matchedSkin;
                        cfg.BedrockTextureIndex = matchedTexIdx;
                    }
                }
                if (!string.IsNullOrWhiteSpace(matchedPersona))
                {
                    // 只在「当前人设不是女仆生成的」时记一次备份，换绑别的女仆不会把原人设覆盖掉
                    if (!pet.AiPersonaFromMaid) pet.AiPersonaBeforeMaid = pet.AiPersona ?? "";
                    pet.AiPersona = matchedPersona;
                    pet.AiPersonaFromMaid = true;
                }
            });
            controller.Bond.SyncFromMcFavorability(GetSelectedPet(controller.Config).Id, maid.Favorability);
            syncingUi = true;
            try
            {
                SyncFromConfig(controller.Config);
            }
            finally
            {
                syncingUi = false;
                transientMcStatusNote = "";
            }
        }

        private void OnUnbindMcMaidClick(object sender, RoutedEventArgs e)
        {
            if (controller == null) return;
            CommitPetConfig((cfg, pet) =>
            {
                pet.McMaidUuid = "";
                pet.McMaidName = "";
                // 人设若是女仆自动生成的，解除绑定时还原成绑定前的那个
                if (pet.AiPersonaFromMaid)
                {
                    pet.AiPersona = pet.AiPersonaBeforeMaid ?? "";
                    pet.AiPersonaFromMaid = false;
                }
                pet.AiPersonaBeforeMaid = "";
            });
            syncingUi = true;
            try
            {
                if (McMaidCombo != null) McMaidCombo.SelectedItem = null;
                SyncMcMaidUi(GetSelectedPet(controller.Config));
            }
            finally
            {
                syncingUi = false;
            }
        }

        private void OnPassportExpanderExpanded(object sender, RoutedEventArgs e)
        {
            RefreshPassportStatusText();
        }

        private void OnRefreshPassportClick(object sender, RoutedEventArgs e)
        {
            RefreshPassportStatusText();
        }

        private async void OnExportPassportClick(object sender, RoutedEventArgs e)
        {
            if (controller == null) return;
            SetPassportButtonsEnabled(false);
            if (McPassportStatusText != null) McPassportStatusText.Text = "正在转出手中魂符…";
            try
            {
                var res = await controller.ExportPassportAsync();
                ShowPassportActionResult(res);
            }
            finally
            {
                SetPassportButtonsEnabled(true);
            }
        }

        private async void OnImportPassportClick(object sender, RoutedEventArgs e)
        {
            if (controller == null) return;
            SetPassportButtonsEnabled(false);
            if (McPassportStatusText != null) McPassportStatusText.Text = "正在转入当前存档…";
            try
            {
                var res = await controller.ImportPassportAsync();
                ShowPassportActionResult(res);
            }
            finally
            {
                SetPassportButtonsEnabled(true);
            }
        }

        private void SetPassportButtonsEnabled(bool enabled)
        {
            if (McPassportExportBtn != null) McPassportExportBtn.IsEnabled = enabled;
            if (McPassportImportBtn != null) McPassportImportBtn.IsEnabled = enabled;
            if (McPassportRefreshBtn != null) McPassportRefreshBtn.IsEnabled = enabled;
        }

        private void ShowPassportActionResult(McPassportActionResult res)
        {
            if (McPassportStatusText == null) return;
            if (res == null)
            {
                McPassportStatusText.Text = "操作未返回结果。";
                return;
            }
            if (res.Ok)
            {
                RefreshPassportStatusText(res.Message);
                return;
            }
            var sb = new System.Text.StringBuilder();
            sb.Append(string.IsNullOrWhiteSpace(res.Message) ? "操作失败。" : res.Message);
            if (res.Blockers != null && res.Blockers.Count > 0)
            {
                foreach (var b in res.Blockers)
                {
                    sb.AppendLine().Append("  • ").Append(b);
                }
            }
            McPassportStatusText.Text = sb.ToString();
        }

        private void RefreshPassportStatusText(string prefixMessage = null)
        {
            if (McPassportStatusText == null || controller == null) return;
            var p = controller.ReadPassport();
            string summary;
            if (p == null || string.IsNullOrWhiteSpace(p.Status))
            {
                summary = "当前跨次元魂符槽位为空。";
            }
            else
            {
                string stateLabel = string.Equals(p.Status, "stored", StringComparison.OrdinalIgnoreCase)
                    ? "待转入（魂符中）"
                    : "已消耗（已迁入 " + (string.IsNullOrWhiteSpace(p.TargetWorld) ? "新世界" : p.TargetWorld) + "）";
                string name = string.IsNullOrWhiteSpace(p.MaidName) ? "未命名女仆" : p.MaidName;
                summary = $"住着：{name} | 好感：{p.Favorability} | 来源世界：{p.SourceWorld} | 状态：{stateLabel}";
            }
            McPassportStatusText.Text = string.IsNullOrWhiteSpace(prefixMessage)
                ? summary
                : prefixMessage + "\n" + summary;
        }

        private async void OnCaptureHomeSnapshotClick(object sender, RoutedEventArgs e)
        {
            if (controller == null) return;
            if (McCaptureSnapshotBtn != null) McCaptureSnapshotBtn.IsEnabled = false;
            if (McSnapshotStatusText != null) McSnapshotStatusText.Text = "正在扫描女仆周围 9×7×9 小屋…";
            try
            {
                var pet = GetSelectedPet(controller.Config);
                var res = await controller.CaptureAndApplyHomeSnapshotAsync(pet != null ? pet.Id : "");
                if (McSnapshotStatusText != null) McSnapshotStatusText.Text = res.Item2;
                if (res.Item1) SyncFromConfig(controller.Config);
            }
            finally
            {
                if (McCaptureSnapshotBtn != null) McCaptureSnapshotBtn.IsEnabled = true;
            }
        }

        private void OnDesktopLetterBoxChanged(object sender, RoutedEventArgs e)
        {
            if (syncingUi || controller == null || DesktopLetterBoxCheck == null) return;
            bool enabled = DesktopLetterBoxCheck.IsChecked == true;
            controller.SetDesktopLetterBoxEnabled(enabled);
            if (McLetterStatusText != null)
            {
                McLetterStatusText.Text = enabled
                    ? "已在 Windows 桌面创建带《成书》图标的「DeskCraft 次元信箱」。"
                    : "已关闭桌面信箱同步（内部备份目录仍完整保留）。";
            }
        }

        private async void OnSendManualLetterClick(object sender, RoutedEventArgs e)
        {
            if (controller == null) return;
            if (McSendLetterBtn != null) McSendLetterBtn.IsEnabled = false;
            if (McLetterStatusText != null) McLetterStatusText.Text = "正在书写跨次元《成书》手信…";
            try
            {
                var pet = GetSelectedPet(controller.Config);
                var res = await controller.SendManualLetterAsync(pet != null ? pet.Id : "", "manual");
                if (McLetterStatusText != null) McLetterStatusText.Text = res.Item2;
            }
            finally
            {
                if (McSendLetterBtn != null) McSendLetterBtn.IsEnabled = true;
            }
        }

        private async void OnSyncLettersClick(object sender, RoutedEventArgs e)
        {
            if (controller == null) return;
            if (McSyncLetterBtn != null) McSyncLetterBtn.IsEnabled = false;
            if (McLetterStatusText != null) McLetterStatusText.Text = "正在同步 MC 来信与桌面回信…";
            try
            {
                string msg = await controller.SyncLettersNowAsync(quietOnEmpty: false);
                if (McLetterStatusText != null) McLetterStatusText.Text = msg;
            }
            finally
            {
                if (McSyncLetterBtn != null) McSyncLetterBtn.IsEnabled = true;
            }
        }

        private void OnOpenLetterBoxFolderClick(object sender, RoutedEventArgs e)
        {
            if (controller == null) return;
            string dir = controller.Letters.GetActiveDisplayFolder(controller.Config.DesktopLetterBoxEnabled);
            System.Diagnostics.Process.Start("explorer.exe", "\"" + dir + "\"");
        }
    }
}
