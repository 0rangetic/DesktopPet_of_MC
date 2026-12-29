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

    }
}
