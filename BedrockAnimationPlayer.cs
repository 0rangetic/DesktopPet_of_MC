using System;
using System.Collections.Generic;
using System.Globalization;

namespace DesktopPet.Wpf
{
    internal struct BedrockBonePose
    {
        public float Rx, Ry, Rz;
        public float Px, Py, Pz;
        public float Sx, Sy, Sz;

        public static BedrockBonePose Identity
        {
            get { return new BedrockBonePose { Sx = 1f, Sy = 1f, Sz = 1f }; }
        }
    }

    /// <summary>
    /// 播放 `.bbmodel` 关键帧动画（支持线性插值与常用 Molang 表达式）。
    /// </summary>
    internal sealed class BedrockAnimationPlayer
    {
        internal static string ResolveAnimationName(BedrockModelData model, McPetPose pose)
        {
            if (model == null || model.Animations.Count == 0) return null;

            string[] candidates;
            switch (pose)
            {
                case McPetPose.Walk:
                    candidates = new[] { "walk", "run", "idle" };
                    break;
                case McPetPose.SitSwing:
                case McPetPose.CircleSit:
                    candidates = new[] { "sit", "chair", "idle" };
                    break;
                case McPetPose.Sleep:
                case McPetPose.CircleNap:
                    candidates = new[] { "sleep", "sit", "idle" };
                    break;
                case McPetPose.Wave:
                    candidates = new[] { "swing_hand", "extra0", "idle" };
                    break;
                case McPetPose.Pat:
                    candidates = new[] { "beg", "extra0", "idle" };
                    break;
                case McPetPose.Music:
                    candidates = new[] { "dance3", "dance4", "dance1", "idle" };
                    break;
                case McPetPose.SpinDance:
                    candidates = new[] { "dance1", "dance2", "dance3", "idle" };
                    break;
                case McPetPose.DjBeat:
                case McPetPose.StageSolo:
                    candidates = new[] { "keyboard", "dance4", "dance3", "idle" };
                    break;
                case McPetPose.JumpCheer:
                    candidates = new[] { "jump", "extra6", "extra0", "idle" };
                    break;
                case McPetPose.Clap:
                    candidates = new[] { "extra0", "action3", "swing_hand", "idle" };
                    break;
                case McPetPose.Bow:
                    candidates = new[] { "action4", "beg", "idle" };
                    break;
                case McPetPose.Salute:
                    candidates = new[] { "action5", "extra1", "idle" };
                    break;
                case McPetPose.Stretch:
                    candidates = new[] { "idle2", "action6", "idle" };
                    break;
                case McPetPose.Curious:
                    candidates = new[] { "extra2", "idle2", "idle" };
                    break;
                case McPetPose.Think:
                    candidates = new[] { "gomoku", "chair", "idle2", "idle" };
                    break;
                case McPetPose.HighFive:
                case McPetPose.Chatting:
                case McPetPose.CircleHold:
                    candidates = new[] { "idle" };
                    break;
                default:
                    candidates = new[] { "idle", "gui" };
                    break;
            }

            foreach (string name in candidates)
            {
                if (model.Animations.ContainsKey(name)) return name;
            }
            if (model.Animations.ContainsKey("idle")) return "idle";
            foreach (var k in model.Animations.Keys) return k;
            return null;
        }

        internal static List<string> GetPlayableAnimations(BedrockModelData model)
        {
            var result = new List<string>();
            if (model == null || model.Animations.Count == 0) return result;

            foreach (var name in model.Animations.Keys)
            {
                if (IsInternalOrModAnimation(name)) continue;
                result.Add(name);
            }

            result.Sort((a, b) =>
            {
                int ra = AnimationPriority(a);
                int rb = AnimationPriority(b);
                if (ra != rb) return ra.CompareTo(rb);
                return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
            });
            return result;
        }

        private static bool IsInternalOrModAnimation(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return true;
            string n = name.Trim().ToLowerInvariant();
            string[] prefixes =
            {
                "tac:", "carryon:", "vehicle$", "pre_parallel", "parallel",
                "head:", "ladder_", "swim", "climb", "use_", "ride", "sneak", "game_"
            };
            foreach (string p in prefixes)
            {
                if (n.StartsWith(p, StringComparison.Ordinal)) return true;
            }
            string[] exacts = { "gui", "death", "attacked", "fly", "elytra_fly", "boat" };
            foreach (string e in exacts)
            {
                if (n == e) return true;
            }
            return false;
        }

        private static int AnimationPriority(string name)
        {
            string n = (name ?? "").ToLowerInvariant();
            string[] order =
            {
                "idle", "idle2", "walk", "run", "sit", "chair", "sleep",
                "swing_hand", "beg", "picnic", "gomoku", "keyboard"
            };
            for (int i = 0; i < order.Length; i++)
            {
                if (n == order[i]) return i;
            }
            if (n.StartsWith("dance", StringComparison.Ordinal)) return 20;
            if (n.StartsWith("extra", StringComparison.Ordinal)) return 30;
            if (n.StartsWith("action", StringComparison.Ordinal)) return 40;
            return 50;
        }

        internal Dictionary<string, BedrockBonePose> SampleWithAmbientParallels(
            BedrockModelData model, BedrockAnimation mainAnim, float time)
        {
            var result = Sample(mainAnim, time);
            if (model == null || model.Animations.Count == 0) return result;

            foreach (var kv in model.Animations)
            {
                string n = kv.Key;
                if (!n.StartsWith("pre_parallel", StringComparison.OrdinalIgnoreCase) &&
                    !n.StartsWith("parallel", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!IsSafeAmbientParallel(kv.Value)) continue;

                var extra = Sample(kv.Value, time);
                foreach (var bk in extra)
                {
                    BedrockBonePose existing;
                    if (result.TryGetValue(bk.Key, out existing))
                    {
                        existing.Rx += bk.Value.Rx;
                        existing.Ry += bk.Value.Ry;
                        existing.Rz += bk.Value.Rz;
                        existing.Px += bk.Value.Px;
                        existing.Py += bk.Value.Py;
                        existing.Pz += bk.Value.Pz;
                        existing.Sx *= bk.Value.Sx;
                        existing.Sy *= bk.Value.Sy;
                        existing.Sz *= bk.Value.Sz;
                        result[bk.Key] = existing;
                    }
                    else
                    {
                        result[bk.Key] = bk.Value;
                    }
                }
            }
            return result;
        }

        private static bool IsSafeAmbientParallel(BedrockAnimation anim)
        {
            if (anim == null || anim.TracksByUuid.Count == 0) return false;
            bool hasAmbientBone = false;
            foreach (var track in anim.TracksByUuid.Values)
            {
                string bn = (track.BoneName ?? "").ToLowerInvariant();
                if (bn == "allbody" || bn == "mroot" || bn == "gui" ||
                    bn.StartsWith("background", StringComparison.Ordinal) ||
                    bn == "效果" || bn == "mask")
                {
                    return false;
                }
                if (bn.Contains("ear") || bn.Contains("tail") || bn.Contains("hair") ||
                    bn.Contains("eyelid") || bn.Contains("eyebrow") ||
                    bn.Contains("eyedot") || bn.Contains("foxeye"))
                {
                    hasAmbientBone = true;
                }
            }
            return hasAmbientBone;
        }

        internal Dictionary<string, BedrockBonePose> Sample(BedrockAnimation anim, float time)
        {
            var result = new Dictionary<string, BedrockBonePose>(StringComparer.OrdinalIgnoreCase);
            if (anim == null || anim.TracksByUuid.Count == 0) return result;

            if (float.IsNaN(time) || float.IsInfinity(time)) time = 0f;
            float t = Math.Max(0f, time);
            if (anim.Length > 1e-4f)
            {
                if (string.Equals(anim.Loop, "loop", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(anim.Loop, "true", StringComparison.OrdinalIgnoreCase))
                    t = t % anim.Length;
                else
                    t = Math.Min(t, anim.Length);
            }

            foreach (var kv in anim.TracksByUuid)
            {
                var track = kv.Value;
                var bp = BedrockBonePose.Identity;
                if (track.Rotation.Count > 0)
                    SampleChannel(track.Rotation, t, 0f, out bp.Rx, out bp.Ry, out bp.Rz);
                if (track.Position.Count > 0)
                    SampleChannel(track.Position, t, 0f, out bp.Px, out bp.Py, out bp.Pz);
                if (track.Scale.Count > 0)
                    SampleChannel(track.Scale, t, 1f, out bp.Sx, out bp.Sy, out bp.Sz);

                result[track.BoneUuid] = bp;
                if (!string.IsNullOrEmpty(track.BoneName) && !result.ContainsKey(track.BoneName))
                    result[track.BoneName] = bp;
            }

            return result;
        }

        private static void SampleChannel(List<BedrockKeyframe> list, float t, float defaultVal,
            out float x, out float y, out float z)
        {
            x = y = z = defaultVal;
            int n = list.Count;
            if (n == 0) return;

            if (n == 1 || t <= list[0].Time)
            {
                EvalKeyframe(list[0], t, out x, out y, out z);
                return;
            }
            if (t >= list[n - 1].Time)
            {
                EvalKeyframe(list[n - 1], t, out x, out y, out z);
                return;
            }

            int lo = 0, hi = n - 1;
            while (lo + 1 < hi)
            {
                int mid = (lo + hi) >> 1;
                if (list[mid].Time <= t) lo = mid;
                else hi = mid;
            }

            var k0 = list[lo];
            var k1 = list[hi];
            float dt = k1.Time - k0.Time;
            float alpha = dt > 1e-5f ? (t - k0.Time) / dt : 0f;

            float x0, y0, z0, x1, y1, z1;
            EvalKeyframe(k0, t, out x0, out y0, out z0);
            EvalKeyframe(k1, t, out x1, out y1, out z1);

            x = x0 + (x1 - x0) * alpha;
            y = y0 + (y1 - y0) * alpha;
            z = z0 + (z1 - z0) * alpha;
        }

        private static void EvalKeyframe(BedrockKeyframe kf, float animTime, out float x, out float y, out float z)
        {
            if (kf.HasConst)
            {
                x = kf.X;
                y = kf.Y;
                z = kf.Z;
                return;
            }
            x = EvalMolang(kf.XExpr, animTime);
            y = EvalMolang(kf.YExpr, animTime);
            z = EvalMolang(kf.ZExpr, animTime);
        }

        internal static float EvalMolang(string expr, float animTime)
        {
            if (string.IsNullOrWhiteSpace(expr)) return 0f;
            float direct;
            if (float.TryParse(expr, NumberStyles.Float, CultureInfo.InvariantCulture, out direct))
                return float.IsNaN(direct) || float.IsInfinity(direct) ? 0f : direct;

            try
            {
                int pos = 0;
                string s = expr.Trim();
                float val = ParseExpr(s, ref pos, animTime);
                return float.IsNaN(val) || float.IsInfinity(val) ? 0f : val;
            }
            catch
            {
                return 0f;
            }
        }

        private static void SkipWs(string s, ref int pos)
        {
            while (pos < s.Length && char.IsWhiteSpace(s[pos])) pos++;
        }

        private static float ParseExpr(string s, ref int pos, float animTime)
        {
            float left = ParseTerm(s, ref pos, animTime);
            while (true)
            {
                SkipWs(s, ref pos);
                if (pos >= s.Length) break;
                char op = s[pos];
                if (op != '+' && op != '-') break;
                pos++;
                float right = ParseTerm(s, ref pos, animTime);
                left = op == '+' ? left + right : left - right;
            }
            return left;
        }

        private static float ParseTerm(string s, ref int pos, float animTime)
        {
            float left = ParseFactor(s, ref pos, animTime);
            while (true)
            {
                SkipWs(s, ref pos);
                if (pos >= s.Length) break;
                char op = s[pos];
                if (op != '*' && op != '/') break;
                pos++;
                float right = ParseFactor(s, ref pos, animTime);
                if (op == '*') left *= right;
                else left = Math.Abs(right) > 1e-6f ? left / right : 0f;
            }
            return left;
        }

        private static float ParseFactor(string s, ref int pos, float animTime)
        {
            SkipWs(s, ref pos);
            if (pos >= s.Length) return 0f;

            if (s[pos] == '+') { pos++; return ParseFactor(s, ref pos, animTime); }
            if (s[pos] == '-') { pos++; return -ParseFactor(s, ref pos, animTime); }

            if (s[pos] == '(')
            {
                pos++;
                float inner = ParseExpr(s, ref pos, animTime);
                SkipWs(s, ref pos);
                if (pos < s.Length && s[pos] == ')') pos++;
                return inner;
            }

            if (char.IsDigit(s[pos]) || s[pos] == '.')
            {
                int start = pos;
                while (pos < s.Length && (char.IsDigit(s[pos]) || s[pos] == '.')) pos++;
                if (pos < s.Length && (s[pos] == 'e' || s[pos] == 'E'))
                {
                    pos++;
                    if (pos < s.Length && (s[pos] == '+' || s[pos] == '-')) pos++;
                    while (pos < s.Length && char.IsDigit(s[pos])) pos++;
                }
                float num;
                if (float.TryParse(s.Substring(start, pos - start), NumberStyles.Float, CultureInfo.InvariantCulture, out num)
                    && !float.IsNaN(num) && !float.IsInfinity(num))
                    return num;
                return 0f;
            }

            if (char.IsLetter(s[pos]) || s[pos] == '_')
            {
                int start = pos;
                while (pos < s.Length && (char.IsLetterOrDigit(s[pos]) || s[pos] == '.' || s[pos] == '_')) pos++;
                string ident = s.Substring(start, pos - start).ToLowerInvariant();
                SkipWs(s, ref pos);
                if (pos < s.Length && s[pos] == '(')
                {
                    pos++;
                    float arg = ParseExpr(s, ref pos, animTime);
                    SkipWs(s, ref pos);
                    if (pos < s.Length && s[pos] == ')') pos++;
                    const float Deg2Rad = (float)(Math.PI / 180.0);
                    if (ident == "math.sin") return (float)Math.Sin(arg * Deg2Rad);
                    if (ident == "math.cos") return (float)Math.Cos(arg * Deg2Rad);
                    if (ident == "math.abs") return Math.Abs(arg);
                    return 0f;
                }
                if (ident == "query.anim_time" || ident == "q.anim_time") return animTime;
                return 0f;
            }

            pos++;
            return 0f;
        }
    }
}
