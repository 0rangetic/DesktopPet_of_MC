using System;
using System.Collections.Generic;
using System.Globalization;

namespace DesktopPet.Wpf
{
    internal enum BedrockActionKind
    {
        Persistent,
        OneShot
    }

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
        private static readonly Dictionary<string, string> DisplayLabels =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                // 内置动作（自然语言）
                { "idle", "🌸 自然待机" },
                { "idle2", "🌸 悠闲站立" },
                { "walk", "🚶 悠闲散步" },
                { "run", "🏃 欢快小跑" },
                { "jump", "🎉 开心蹦跳" },
                { "sit", "🪑 乖巧坐下" },
                { "chair", "🛋 坐椅休息" },
                { "sleep", "😴 趴着打盹" },
                { "beg", "🦊 摇尾撒娇" },
                { "swing_hand", "👋 挥手互动" },
                { "game_win", "🙌 举手欢呼" },
                { "game_lost", "🥺 垂耳委屈" },
                { "picnic", "🧺 野餐坐姿" },
                { "gomoku", "⚫ 下棋坐姿" },
                { "computer", "💻 桌前小憩" },
                { "keyboard", "🎹 敲键盘" },
                // 酒狐原创扩展动作
                { "custom_wave", "👋 热情招手" },
                { "custom_sway_dance", "💃 音乐摇摆舞" },
                { "custom_spin_dance", "🌀 原地转圈舞" },
                { "custom_stretch", "🙆 伸个大懒腰" },
                { "custom_curious", "🧐 歪头好奇" },
                { "custom_clap", "👏 拍手鼓掌" },
                { "custom_bow", "🙇 优雅鞠躬" },
                { "custom_tail_wag", "✨ 得意摇大尾" },
                { "custom_cheer", "🙌 举手欢呼" },
                { "custom_pout", "🥺 垂耳委屈" }
            };

        private static readonly HashSet<string> OneShotActionNames =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "custom_wave", "custom_stretch", "custom_bow", "custom_clap",
                "custom_cheer", "custom_curious", "custom_breakthrough", "jump", "swing_hand"
            };

        private static readonly HashSet<string> PersistentActionNames =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "idle", "idle2", "walk", "run", "sit", "chair", "sleep", "beg",
                "custom_tail_wag", "custom_pout", "custom_sway_dance", "custom_spin_dance",
                "picnic", "gomoku", "computer", "keyboard"
            };

        internal static BedrockActionKind GetActionKind(BedrockModelData model, string animName)
        {
            string raw = (animName ?? "").Trim();
            if (raw.Length == 0) return BedrockActionKind.Persistent;
            if (OneShotActionNames.Contains(raw)) return BedrockActionKind.OneShot;
            if (PersistentActionNames.Contains(raw)) return BedrockActionKind.Persistent;

            if (model != null && model.Animations.TryGetValue(raw, out var anim) && anim != null)
            {
                if (string.Equals(anim.Loop, "loop", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(anim.Loop, "true", StringComparison.OrdinalIgnoreCase))
                    return BedrockActionKind.Persistent;
            }
            return BedrockActionKind.OneShot;
        }

        internal static float GetOneShotDuration(BedrockModelData model, string animName)
        {
            string raw = (animName ?? "").Trim();
            if (string.Equals(raw, "jump", StringComparison.OrdinalIgnoreCase))
                return 1.5f; // 连跳 2 下后落回

            if (model != null && model.Animations.TryGetValue(raw, out var anim) && anim != null && anim.Length > 0.1f)
                return anim.Length;
            return 2.0f;
        }

        internal static string GetDisplayLabel(string animName)
        {
            string raw = (animName ?? "").Trim();
            if (raw.Length == 0) return "🎭 未命名动作";

            string mapped;
            if (DisplayLabels.TryGetValue(raw, out mapped)) return mapped;

            string lower = raw.ToLowerInvariant();
            if (lower.StartsWith("dance", StringComparison.Ordinal))
            {
                string suffix = raw.Substring(5).Trim('_', '-', ' ');
                if (suffix.Length == 0) return "💃 舞蹈";
                int num;
                if (int.TryParse(suffix, NumberStyles.Integer, CultureInfo.InvariantCulture, out num))
                    return "💃 舞蹈 " + num;
                return "💃 舞蹈 (" + suffix + ")";
            }
            if (lower.StartsWith("extra", StringComparison.Ordinal))
            {
                string suffix = raw.Substring(5).Trim('_', '-', ' ');
                return string.IsNullOrEmpty(suffix) ? "✨ 专属动作" : "✨ 专属动作 " + suffix;
            }
            if (lower.StartsWith("action", StringComparison.Ordinal))
            {
                string suffix = raw.Substring(6).Trim('_', '-', ' ');
                return string.IsNullOrEmpty(suffix) ? "🎭 动作" : "🎭 动作 " + suffix;
            }

            if (ContainsCjk(raw)) return "✨ " + raw;

            string pretty = raw.Replace('_', ' ').Replace('-', ' ').Trim();
            if (pretty.StartsWith("custom ", StringComparison.OrdinalIgnoreCase))
                pretty = pretty.Substring(7).Trim();
            return "🎭 " + pretty;
        }

        private static bool ContainsCjk(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c >= '\u4e00' && c <= '\u9fff') return true;
            }
            return false;
        }

        private readonly Dictionary<string, BedrockBonePose> reusablePoseMap =
            new Dictionary<string, BedrockBonePose>(StringComparer.OrdinalIgnoreCase);

        private static readonly string[] CandWalk = { "walk", "run", "idle" };
        private static readonly string[] CandSit = { "sit", "chair", "idle" };
        private static readonly string[] CandSleep = { "sleep", "sit", "idle" };
        private static readonly string[] CandWave = { "custom_wave", "swing_hand", "extra0", "idle" };
        private static readonly string[] CandPat = { "beg", "custom_tail_wag", "extra0", "idle" };
        private static readonly string[] CandMusic = { "dance3", "dance4", "dance1", "custom_sway_dance", "beg", "idle" };
        private static readonly string[] CandSpin = { "dance1", "dance2", "custom_spin_dance", "custom_sway_dance", "idle" };
        private static readonly string[] CandDj = { "keyboard", "dance4", "custom_sway_dance", "custom_clap", "idle" };
        private static readonly string[] CandJump = { "custom_cheer", "jump", "extra6", "custom_clap", "idle" };
        private static readonly string[] CandClap = { "custom_clap", "custom_cheer", "extra0", "action3", "idle" };
        private static readonly string[] CandBow = { "custom_bow", "action4", "beg", "idle" };
        private static readonly string[] CandSalute = { "action5", "extra1", "custom_wave", "idle" };
        private static readonly string[] CandStretch = { "custom_stretch", "idle2", "action6", "idle" };
        private static readonly string[] CandCurious = { "custom_curious", "extra2", "idle2", "idle" };
        private static readonly string[] CandThink = { "chair", "gomoku", "custom_curious", "idle" };
        private static readonly string[] CandHighFive = { "custom_clap", "custom_wave", "idle" };
        private static readonly string[] CandChatting = { "custom_curious", "beg", "idle" };
        private static readonly string[] CandCircleHold = { "custom_sway_dance", "idle" };
        private static readonly string[] CandDefault = { "idle", "gui" };

        internal static string ResolveAnimationName(BedrockModelData model, McPetPose pose)
        {
            if (model == null || model.Animations.Count == 0) return null;

            string[] candidates;
            switch (pose)
            {
                case McPetPose.Walk:
                    candidates = CandWalk;
                    break;
                case McPetPose.SitSwing:
                case McPetPose.CircleSit:
                    candidates = CandSit;
                    break;
                case McPetPose.Sleep:
                case McPetPose.CircleNap:
                    candidates = CandSleep;
                    break;
                case McPetPose.Wave:
                    candidates = CandWave;
                    break;
                case McPetPose.Pat:
                    candidates = CandPat;
                    break;
                case McPetPose.Music:
                    candidates = CandMusic;
                    break;
                case McPetPose.SpinDance:
                    candidates = CandSpin;
                    break;
                case McPetPose.DjBeat:
                case McPetPose.StageSolo:
                    candidates = CandDj;
                    break;
                case McPetPose.JumpCheer:
                    candidates = CandJump;
                    break;
                case McPetPose.Clap:
                    candidates = CandClap;
                    break;
                case McPetPose.Bow:
                    candidates = CandBow;
                    break;
                case McPetPose.Salute:
                    candidates = CandSalute;
                    break;
                case McPetPose.Stretch:
                    candidates = CandStretch;
                    break;
                case McPetPose.Curious:
                    candidates = CandCurious;
                    break;
                case McPetPose.Think:
                    candidates = CandThink;
                    break;
                case McPetPose.HighFive:
                    candidates = CandHighFive;
                    break;
                case McPetPose.Chatting:
                    candidates = CandChatting;
                    break;
                case McPetPose.CircleHold:
                    candidates = CandCircleHold;
                    break;
                default:
                    candidates = CandDefault;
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

            bool hasCustomWave = model.Animations.ContainsKey("custom_wave");
            BedrockAnimation sitAnim, chairAnim;
            model.Animations.TryGetValue("sit", out sitAnim);
            model.Animations.TryGetValue("chair", out chairAnim);

            foreach (var name in model.Animations.Keys)
            {
                if (IsInternalOrModAnimation(name)) continue;

                // 已有循环招手时隐藏原版 0.375s 单次挥手，避免菜单重复且播完定格
                if (hasCustomWave && string.Equals(name, "swing_hand", StringComparison.OrdinalIgnoreCase))
                    continue;

                // 酒狐内置 gomoku/picnic 与 sit 完全一致、computer 与 chair 完全一致时去重
                if (sitAnim != null &&
                    (string.Equals(name, "gomoku", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(name, "picnic", StringComparison.OrdinalIgnoreCase)) &&
                    AreAnimationsEquivalent(sitAnim, model.Animations[name]))
                    continue;

                if (chairAnim != null &&
                    string.Equals(name, "computer", StringComparison.OrdinalIgnoreCase) &&
                    AreAnimationsEquivalent(chairAnim, model.Animations[name]))
                    continue;

                result.Add(name);
            }

            result.Sort((a, b) =>
            {
                int ra = AnimationPriority(a);
                int rb = AnimationPriority(b);
                if (ra != rb) return ra.CompareTo(rb);
                return string.Compare(GetDisplayLabel(a), GetDisplayLabel(b), StringComparison.CurrentCultureIgnoreCase);
            });
            return result;
        }

        private static readonly string[] InternalAnimPrefixes =
        {
            "tac:", "carryon:", "vehicle$", "pre_parallel", "parallel",
            "head:", "ladder_", "swim", "climb", "use_", "ride", "sneak", "game_"
        };
        private static readonly string[] InternalAnimExacts =
            { "gui", "death", "attacked", "fly", "elytra_fly", "boat", "custom_breakthrough" };

        private static bool IsInternalOrModAnimation(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return true;
            string n = name.Trim().ToLowerInvariant();

            for (int i = 0; i < InternalAnimPrefixes.Length; i++)
            {
                if (n.StartsWith(InternalAnimPrefixes[i], StringComparison.Ordinal)) return true;
            }
            for (int i = 0; i < InternalAnimExacts.Length; i++)
            {
                if (n == InternalAnimExacts[i]) return true;
            }
            return false;
        }

        private static bool AreAnimationsEquivalent(BedrockAnimation a, BedrockAnimation b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null) return false;
            if (Math.Abs(a.Length - b.Length) > 1e-4f) return false;
            if (!string.Equals(a.Loop ?? "", b.Loop ?? "", StringComparison.OrdinalIgnoreCase)) return false;
            if (a.TracksByName.Count != b.TracksByName.Count) return false;

            foreach (var kv in a.TracksByName)
            {
                BedrockBoneTrack tb;
                if (!b.TracksByName.TryGetValue(kv.Key, out tb)) return false;
                if (!AreChannelsEquivalent(kv.Value.Rotation, tb.Rotation)) return false;
                if (!AreChannelsEquivalent(kv.Value.Position, tb.Position)) return false;
                if (!AreChannelsEquivalent(kv.Value.Scale, tb.Scale)) return false;
            }
            return true;
        }

        private static bool AreChannelsEquivalent(List<BedrockKeyframe> a, List<BedrockKeyframe> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                var ka = a[i];
                var kb = b[i];
                if (Math.Abs(ka.Time - kb.Time) > 1e-4f) return false;
                if (ka.HasConst != kb.HasConst) return false;
                if (ka.HasConst)
                {
                    if (Math.Abs(ka.X - kb.X) > 1e-3f ||
                        Math.Abs(ka.Y - kb.Y) > 1e-3f ||
                        Math.Abs(ka.Z - kb.Z) > 1e-3f)
                        return false;
                }
                else
                {
                    if (!string.Equals(ka.XExpr ?? "", kb.XExpr ?? "", StringComparison.Ordinal) ||
                        !string.Equals(ka.YExpr ?? "", kb.YExpr ?? "", StringComparison.Ordinal) ||
                        !string.Equals(ka.ZExpr ?? "", kb.ZExpr ?? "", StringComparison.Ordinal))
                        return false;
                }
            }
            return true;
        }

        private static int AnimationPriority(string name)
        {
            string n = (name ?? "").ToLowerInvariant();
            string[] order =
            {
                // 互动与日常
                "idle", "idle2", "custom_wave", "swing_hand", "beg", "custom_tail_wag",
                "custom_curious", "custom_stretch", "custom_bow", "custom_clap",
                // 舞蹈与情绪
                "custom_sway_dance", "custom_spin_dance", "jump", "custom_cheer", "custom_pout",
                "walk", "run",
                // 休息姿态
                "sit", "chair", "sleep",
                "picnic", "gomoku", "computer", "keyboard"
            };
            for (int i = 0; i < order.Length; i++)
            {
                if (n == order[i]) return i;
            }
            if (n.StartsWith("custom_", StringComparison.Ordinal)) return 30;
            if (n.StartsWith("dance", StringComparison.Ordinal)) return 40;
            if (n.StartsWith("extra", StringComparison.Ordinal)) return 50;
            if (n.StartsWith("action", StringComparison.Ordinal)) return 60;
            return 70;
        }

        internal static void NormalizeAndInjectCustomAnimations(BedrockModelData model)
        {
            if (model == null) return;

            // 修复部分模型 idle 未标记 loop 导致 24s 后定格的问题
            BedrockAnimation idleAnim;
            if (model.Animations.TryGetValue("idle", out idleAnim) && idleAnim != null)
            {
                if (!string.Equals(idleAnim.Loop, "loop", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(idleAnim.Loop, "true", StringComparison.OrdinalIgnoreCase))
                {
                    idleAnim.Loop = "loop";
                }
            }

            var boneByName = new Dictionary<string, BedrockBone>(StringComparer.OrdinalIgnoreCase);
            foreach (var root in model.RootBones)
                CollectBones(root, boneByName);

            bool hasStandardHumanoidRig =
                boneByName.ContainsKey("Head") &&
                (boneByName.ContainsKey("UpBody") || boneByName.ContainsKey("UpperBody")) &&
                boneByName.ContainsKey("LeftArm") &&
                boneByName.ContainsKey("RightArm");

            if (!hasStandardHumanoidRig) return;

            InjectIfMissing(model, BuildWaveAnimation(boneByName));
            InjectIfMissing(model, BuildSwayDanceAnimation(boneByName));
            InjectIfMissing(model, BuildSpinDanceAnimation(boneByName));
            InjectIfMissing(model, BuildStretchAnimation(boneByName));
            InjectIfMissing(model, BuildCuriousAnimation(boneByName));
            InjectIfMissing(model, BuildClapAnimation(boneByName));
            InjectIfMissing(model, BuildBowAnimation(boneByName));
            InjectIfMissing(model, BuildCheerAnimation(boneByName));
            InjectIfMissing(model, BuildPoutAnimation(boneByName));
            InjectIfMissing(model, BuildBreakthroughAnimation(boneByName));
            if (boneByName.ContainsKey("Tail"))
                InjectIfMissing(model, BuildTailWagAnimation(boneByName));

            model.AmbientParallels.Clear();
            foreach (var kv in model.Animations)
            {
                PrecompileAnimationMolang(kv.Value);
                string n = kv.Key;
                if (!n.StartsWith("pre_parallel", StringComparison.OrdinalIgnoreCase) &&
                    !n.StartsWith("parallel", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (IsSafeAmbientParallel(kv.Value))
                    model.AmbientParallels.Add(kv.Value);
            }
        }

        private static readonly Dictionary<string, Func<float, float>> CompiledMolangCache =
            new Dictionary<string, Func<float, float>>(StringComparer.Ordinal);
        private static readonly Func<float, float> ZeroFunc = t => 0f;

        private static void PrecompileAnimationMolang(BedrockAnimation anim)
        {
            if (anim == null) return;
            foreach (var track in anim.TracksByUuid.Values)
            {
                PrecompileChannel(track.Rotation);
                PrecompileChannel(track.Position);
                PrecompileChannel(track.Scale);
            }
        }

        private static void PrecompileChannel(List<BedrockKeyframe> list)
        {
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                var kf = list[i];
                if (kf == null || kf.HasConst) continue;
                kf.XFunc = CompileMolangCached(kf.XExpr);
                kf.YFunc = CompileMolangCached(kf.YExpr);
                kf.ZFunc = CompileMolangCached(kf.ZExpr);
            }
        }

        private static Func<float, float> CompileMolangCached(string expr)
        {
            if (string.IsNullOrWhiteSpace(expr)) return ZeroFunc;
            string key = expr.Trim();
            Func<float, float> cached;
            if (CompiledMolangCache.TryGetValue(key, out cached)) return cached;
            if (CompiledMolangCache.Count > 2048) CompiledMolangCache.Clear();

            float direct;
            if (float.TryParse(key, NumberStyles.Float, CultureInfo.InvariantCulture, out direct))
            {
                float safe = (float.IsNaN(direct) || float.IsInfinity(direct)) ? 0f : direct;
                cached = t => safe;
                CompiledMolangCache[key] = cached;
                return cached;
            }

            try
            {
                int pos = 0;
                var compiled = CompileExpr(key, ref pos);
                cached = t =>
                {
                    float v = compiled(t);
                    return (float.IsNaN(v) || float.IsInfinity(v)) ? 0f : v;
                };
            }
            catch
            {
                cached = ZeroFunc;
            }
            CompiledMolangCache[key] = cached;
            return cached;
        }

        private static Func<float, float> CompileExpr(string s, ref int pos)
        {
            var left = CompileTerm(s, ref pos);
            while (true)
            {
                SkipWs(s, ref pos);
                if (pos >= s.Length) break;
                char op = s[pos];
                if (op != '+' && op != '-') break;
                pos++;
                var right = CompileTerm(s, ref pos);
                var l = left;
                var r = right;
                left = op == '+' ? (Func<float, float>)(t => l(t) + r(t)) : (t => l(t) - r(t));
            }
            return left;
        }

        private static Func<float, float> CompileTerm(string s, ref int pos)
        {
            var left = CompileFactor(s, ref pos);
            while (true)
            {
                SkipWs(s, ref pos);
                if (pos >= s.Length) break;
                char op = s[pos];
                if (op != '*' && op != '/') break;
                pos++;
                var right = CompileFactor(s, ref pos);
                var l = left;
                var r = right;
                if (op == '*') left = t => l(t) * r(t);
                else left = t => { float rv = r(t); return Math.Abs(rv) > 1e-6f ? l(t) / rv : 0f; };
            }
            return left;
        }

        private static Func<float, float> CompileFactor(string s, ref int pos)
        {
            SkipWs(s, ref pos);
            if (pos >= s.Length) return ZeroFunc;

            if (s[pos] == '+') { pos++; return CompileFactor(s, ref pos); }
            if (s[pos] == '-') { pos++; var innerNeg = CompileFactor(s, ref pos); return t => -innerNeg(t); }

            if (s[pos] == '(')
            {
                pos++;
                var inner = CompileExpr(s, ref pos);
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
                {
                    float c = num;
                    return t => c;
                }
                return ZeroFunc;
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
                    var arg = CompileExpr(s, ref pos);
                    SkipWs(s, ref pos);
                    if (pos < s.Length && s[pos] == ')') pos++;
                    const float Deg2Rad = (float)(Math.PI / 180.0);
                    if (ident == "math.sin") return t => (float)Math.Sin(arg(t) * Deg2Rad);
                    if (ident == "math.cos") return t => (float)Math.Cos(arg(t) * Deg2Rad);
                    if (ident == "math.abs") return t => Math.Abs(arg(t));
                    return ZeroFunc;
                }
                if (ident == "query.anim_time" || ident == "q.anim_time") return t => t;
                return ZeroFunc;
            }

            pos++;
            return ZeroFunc;
        }

        private static void CollectBones(BedrockBone bone, Dictionary<string, BedrockBone> map)
        {
            if (bone == null) return;
            if (!string.IsNullOrEmpty(bone.Name) && !map.ContainsKey(bone.Name))
                map[bone.Name] = bone;
            foreach (var child in bone.Children)
                CollectBones(child, map);
        }

        private static void InjectIfMissing(BedrockModelData model, BedrockAnimation anim)
        {
            if (model == null || anim == null || string.IsNullOrEmpty(anim.Name)) return;
            if (!model.Animations.ContainsKey(anim.Name) && anim.TracksByUuid.Count > 0)
                model.Animations[anim.Name] = anim;
        }

        private static BedrockBoneTrack GetOrCreateTrack(BedrockAnimation anim, Dictionary<string, BedrockBone> bones, string boneName)
        {
            BedrockBone bone;
            if (!bones.TryGetValue(boneName, out bone)) return null;
            BedrockBoneTrack track;
            if (anim.TracksByName.TryGetValue(boneName, out track)) return track;
            track = new BedrockBoneTrack
            {
                BoneUuid = bone.Uuid ?? boneName,
                BoneName = bone.Name ?? boneName
            };
            anim.TracksByUuid[track.BoneUuid] = track;
            anim.TracksByName[track.BoneName] = track;
            return track;
        }

        private static void AddRotKey(BedrockAnimation anim, Dictionary<string, BedrockBone> bones, string boneName, float time, float x, float y, float z)
        {
            var track = GetOrCreateTrack(anim, bones, boneName);
            if (track == null) return;
            track.Rotation.Add(new BedrockKeyframe { Time = time, HasConst = true, X = x, Y = y, Z = z });
        }

        private static void AddPosKey(BedrockAnimation anim, Dictionary<string, BedrockBone> bones, string boneName, float time, float x, float y, float z)
        {
            var track = GetOrCreateTrack(anim, bones, boneName);
            if (track == null) return;
            track.Position.Add(new BedrockKeyframe { Time = time, HasConst = true, X = x, Y = y, Z = z });
        }

        private static void AddSmileExpression(BedrockAnimation anim, Dictionary<string, BedrockBone> bones)
        {
            AddPosKey(anim, bones, "weixiao", 0f, 0f, 0f, -1f);
            AddPosKey(anim, bones, "weixiao", anim.Length, 0f, 0f, -1f);
        }

        private static void AddTailWave(BedrockAnimation anim, Dictionary<string, BedrockBone> bones, float length, int cycles, float baseAmp)
        {
            string[] tailBones = { "Tail", "Tail2", "Tail3", "Tail4", "Tail5", "Tail6", "Tail7" };
            float[] weights = { 1.0f, 0.45f, 0.25f, 0.15f, 0.08f, 0.05f, 0.03f };
            int steps = Math.Max(8, cycles * 8);
            for (int i = 0; i < tailBones.Length; i++)
            {
                string tb = tailBones[i];
                if (!bones.ContainsKey(tb)) continue;
                float amp = baseAmp * weights[i];
                float phase = i * 0.45f;
                for (int s = 0; s <= steps; s++)
                {
                    float frac = s / (float)steps;
                    float t = frac * length;
                    float angle = (float)Math.Sin(frac * Math.PI * 2.0 * cycles - phase) * amp;
                    AddRotKey(anim, bones, tb, t, 0f, angle, 0f);
                }
            }
        }

        private static BedrockAnimation BuildWaveAnimation(Dictionary<string, BedrockBone> bones)
        {
            var anim = new BedrockAnimation { Name = "custom_wave", Loop = "once", Length = 2.2f };
            string torso = bones.ContainsKey("UpBody") ? "UpBody" : "UpperBody";

            // 三段式：自然垂手起势 -> 高举右手向外侧（+X）挥动 2 下 -> 平滑放下回正；肘部仅绕 X 轴自然屈伸
            AddRotKey(anim, bones, "RightArm", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "RightArm", 0.35f, -138f, 0f, -28f);
            AddRotKey(anim, bones, "RightArm", 0.75f, -144f, 0f, -46f);
            AddRotKey(anim, bones, "RightArm", 1.15f, -138f, 0f, -26f);
            AddRotKey(anim, bones, "RightArm", 1.55f, -144f, 0f, -46f);
            AddRotKey(anim, bones, "RightArm", 1.85f, -138f, 0f, -28f);
            AddRotKey(anim, bones, "RightArm", 2.2f, 0f, 0f, 0f);

            AddRotKey(anim, bones, "RightForeArm", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 0.35f, -18f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 0.75f, -42f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 1.15f, -18f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 1.55f, -42f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 1.85f, -18f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 2.2f, 0f, 0f, 0f);

            AddRotKey(anim, bones, "LeftArm", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "LeftArm", 0.35f, 0f, 0f, -8f);
            AddRotKey(anim, bones, "LeftArm", 1.15f, 4f, 0f, -12f);
            AddRotKey(anim, bones, "LeftArm", 1.85f, 0f, 0f, -8f);
            AddRotKey(anim, bones, "LeftArm", 2.2f, 0f, 0f, 0f);

            AddRotKey(anim, bones, torso, 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, torso, 0.35f, 0f, 0f, -2f);
            AddRotKey(anim, bones, torso, 1.15f, -2f, 4f, 3f);
            AddRotKey(anim, bones, torso, 1.85f, 0f, 0f, -2f);
            AddRotKey(anim, bones, torso, 2.2f, 0f, 0f, 0f);

            AddRotKey(anim, bones, "Head", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "Head", 0.35f, -3f, -6f, -6f);
            AddRotKey(anim, bones, "Head", 1.15f, -5f, 4f, -10f);
            AddRotKey(anim, bones, "Head", 1.85f, -3f, -6f, -6f);
            AddRotKey(anim, bones, "Head", 2.2f, 0f, 0f, 0f);

            AddSmileExpression(anim, bones);
            AddTailWave(anim, bones, anim.Length, 1, 10f);
            return anim;
        }

        private static BedrockAnimation BuildSwayDanceAnimation(Dictionary<string, BedrockBone> bones)
        {
            var anim = new BedrockAnimation { Name = "custom_sway_dance", Loop = "loop", Length = 1.6f };
            string torso = bones.ContainsKey("UpBody") ? "UpBody" : "UpperBody";

            // 身体随拍上下轻弹
            AddPosKey(anim, bones, "AllBody", 0.0f, 0f, 0f, 0f);
            AddPosKey(anim, bones, "AllBody", 0.4f, 0f, 0.9f, 0f);
            AddPosKey(anim, bones, "AllBody", 0.8f, 0f, 0f, 0f);
            AddPosKey(anim, bones, "AllBody", 1.2f, 0f, 0.9f, 0f);
            AddPosKey(anim, bones, "AllBody", 1.6f, 0f, 0f, 0f);

            // 上身左右摇摆
            AddRotKey(anim, bones, torso, 0.0f, 0f, 0f, -9f);
            AddRotKey(anim, bones, torso, 0.4f, -3f, -6f, 0f);
            AddRotKey(anim, bones, torso, 0.8f, 0f, 0f, 9f);
            AddRotKey(anim, bones, torso, 1.2f, -3f, 6f, 0f);
            AddRotKey(anim, bones, torso, 1.6f, 0f, 0f, -9f);

            // 头部反向轻晃
            AddRotKey(anim, bones, "Head", 0.0f, 2f, 5f, 6f);
            AddRotKey(anim, bones, "Head", 0.4f, -4f, 0f, 0f);
            AddRotKey(anim, bones, "Head", 0.8f, 2f, -5f, -6f);
            AddRotKey(anim, bones, "Head", 1.2f, -4f, 0f, 0f);
            AddRotKey(anim, bones, "Head", 1.6f, 2f, 5f, 6f);

            // 双臂交替节奏摆动
            AddRotKey(anim, bones, "LeftArm", 0.0f, -35f, 0f, -22f);
            AddRotKey(anim, bones, "LeftArm", 0.8f, -72f, 10f, -34f);
            AddRotKey(anim, bones, "LeftArm", 1.6f, -35f, 0f, -22f);
            AddRotKey(anim, bones, "LeftForeArm", 0.0f, -28f, 0f, 0f);
            AddRotKey(anim, bones, "LeftForeArm", 0.8f, -62f, 0f, 0f);
            AddRotKey(anim, bones, "LeftForeArm", 1.6f, -28f, 0f, 0f);

            AddRotKey(anim, bones, "RightArm", 0.0f, -72f, -10f, 34f);
            AddRotKey(anim, bones, "RightArm", 0.8f, -35f, 0f, 22f);
            AddRotKey(anim, bones, "RightArm", 1.6f, -72f, -10f, 34f);
            AddRotKey(anim, bones, "RightForeArm", 0.0f, -62f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 0.8f, -28f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 1.6f, -62f, 0f, 0f);

            // 狐耳轻晃（收敛幅值避免与 parallel2 叠加擦发）
            AddRotKey(anim, bones, "Left_ear", 0.0f, 0f, 0f, -5f);
            AddRotKey(anim, bones, "Left_ear", 0.8f, 0f, 0f, 6f);
            AddRotKey(anim, bones, "Left_ear", 1.6f, 0f, 0f, -5f);
            AddRotKey(anim, bones, "Right_ear", 0.0f, 0f, 0f, -6f);
            AddRotKey(anim, bones, "Right_ear", 0.8f, 0f, 0f, 5f);
            AddRotKey(anim, bones, "Right_ear", 1.6f, 0f, 0f, -6f);

            AddSmileExpression(anim, bones);
            AddTailWave(anim, bones, anim.Length, 1, 14f);
            return anim;
        }

        private static BedrockAnimation BuildSpinDanceAnimation(Dictionary<string, BedrockBone> bones)
        {
            var anim = new BedrockAnimation { Name = "custom_spin_dance", Loop = "loop", Length = 2.4f };

            // 360° 顺滑旋转 + 轻盈起伏
            AddRotKey(anim, bones, "AllBody", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "AllBody", 0.6f, 0f, 90f, 0f);
            AddRotKey(anim, bones, "AllBody", 1.2f, 0f, 180f, 0f);
            AddRotKey(anim, bones, "AllBody", 1.8f, 0f, 270f, 0f);
            AddRotKey(anim, bones, "AllBody", 2.4f, 0f, 360f, 0f);

            AddPosKey(anim, bones, "AllBody", 0.0f, 0f, 0f, 0f);
            AddPosKey(anim, bones, "AllBody", 0.6f, 0f, 0.8f, 0f);
            AddPosKey(anim, bones, "AllBody", 1.2f, 0f, 0f, 0f);
            AddPosKey(anim, bones, "AllBody", 1.8f, 0f, 0.8f, 0f);
            AddPosKey(anim, bones, "AllBody", 2.4f, 0f, 0f, 0f);

            // 双臂舒展侧抬
            AddRotKey(anim, bones, "LeftArm", 0.0f, -15f, 0f, -52f);
            AddRotKey(anim, bones, "LeftArm", 1.2f, -22f, 0f, -64f);
            AddRotKey(anim, bones, "LeftArm", 2.4f, -15f, 0f, -52f);
            AddRotKey(anim, bones, "RightArm", 0.0f, -15f, 0f, 52f);
            AddRotKey(anim, bones, "RightArm", 1.2f, -22f, 0f, 64f);
            AddRotKey(anim, bones, "RightArm", 2.4f, -15f, 0f, 52f);

            AddRotKey(anim, bones, "Head", 0.0f, -6f, 0f, -4f);
            AddRotKey(anim, bones, "Head", 1.2f, -8f, 0f, 4f);
            AddRotKey(anim, bones, "Head", 2.4f, -6f, 0f, -4f);

            AddSmileExpression(anim, bones);
            AddTailWave(anim, bones, anim.Length, 2, 12f);
            return anim;
        }

        private static BedrockAnimation BuildStretchAnimation(Dictionary<string, BedrockBone> bones)
        {
            var anim = new BedrockAnimation { Name = "custom_stretch", Loop = "once", Length = 3.2f };
            string torso = bones.ContainsKey("UpBody") ? "UpBody" : "UpperBody";

            AddRotKey(anim, bones, torso, 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, torso, 1.0f, -12f, 0f, 0f);
            AddRotKey(anim, bones, torso, 1.8f, -14f, 0f, 0f);
            AddRotKey(anim, bones, torso, 2.6f, -3f, 0f, 0f);
            AddRotKey(anim, bones, torso, 3.2f, 0f, 0f, 0f);

            AddRotKey(anim, bones, "Head", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "Head", 1.0f, -14f, 0f, 0f);
            AddRotKey(anim, bones, "Head", 1.8f, -16f, 0f, 3f);
            AddRotKey(anim, bones, "Head", 2.6f, 2f, 0f, 0f);
            AddRotKey(anim, bones, "Head", 3.2f, 0f, 0f, 0f);

            // 高举过头时反转 Rz，双臂向外舒展远离头部不交叉
            AddRotKey(anim, bones, "LeftArm", 0.0f, 0f, 0f, -8f);
            AddRotKey(anim, bones, "LeftArm", 1.0f, -148f, 0f, 32f);
            AddRotKey(anim, bones, "LeftArm", 1.8f, -155f, 0f, 38f);
            AddRotKey(anim, bones, "LeftArm", 2.6f, -20f, 0f, -12f);
            AddRotKey(anim, bones, "LeftArm", 3.2f, 0f, 0f, -8f);

            AddRotKey(anim, bones, "RightArm", 0.0f, 0f, 0f, 8f);
            AddRotKey(anim, bones, "RightArm", 1.0f, -148f, 0f, -32f);
            AddRotKey(anim, bones, "RightArm", 1.8f, -155f, 0f, -38f);
            AddRotKey(anim, bones, "RightArm", 2.6f, -20f, 0f, 12f);
            AddRotKey(anim, bones, "RightArm", 3.2f, 0f, 0f, 8f);

            AddRotKey(anim, bones, "LeftForeArm", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "LeftForeArm", 1.0f, -14f, 0f, 0f);
            AddRotKey(anim, bones, "LeftForeArm", 1.8f, -16f, 0f, 0f);
            AddRotKey(anim, bones, "LeftForeArm", 2.6f, -6f, 0f, 0f);
            AddRotKey(anim, bones, "LeftForeArm", 3.2f, 0f, 0f, 0f);

            AddRotKey(anim, bones, "RightForeArm", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 1.0f, -14f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 1.8f, -16f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 2.6f, -6f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 3.2f, 0f, 0f, 0f);

            AddPosKey(anim, bones, "AllBody", 0.0f, 0f, 0f, 0f);
            AddPosKey(anim, bones, "AllBody", 1.4f, 0f, 0.7f, 0f);
            AddPosKey(anim, bones, "AllBody", 2.6f, 0f, 0f, 0f);
            AddPosKey(anim, bones, "AllBody", 3.2f, 0f, 0f, 0f);

            AddSmileExpression(anim, bones);
            AddTailWave(anim, bones, anim.Length, 1, 8f);
            return anim;
        }

        private static BedrockAnimation BuildCuriousAnimation(Dictionary<string, BedrockBone> bones)
        {
            var anim = new BedrockAnimation { Name = "custom_curious", Loop = "once", Length = 2.6f };
            string torso = bones.ContainsKey("UpBody") ? "UpBody" : "UpperBody";

            AddRotKey(anim, bones, "Head", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "Head", 0.45f, -3f, -8f, 16f);
            AddRotKey(anim, bones, "Head", 1.05f, -3f, -8f, 16f);
            AddRotKey(anim, bones, "Head", 1.55f, -2f, 8f, -14f);
            AddRotKey(anim, bones, "Head", 2.15f, -2f, 8f, -14f);
            AddRotKey(anim, bones, "Head", 2.6f, 0f, 0f, 0f);

            AddRotKey(anim, bones, torso, 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, torso, 0.75f, 3f, -4f, 4f);
            AddRotKey(anim, bones, torso, 1.85f, 3f, 4f, -4f);
            AddRotKey(anim, bones, torso, 2.6f, 0f, 0f, 0f);

            AddRotKey(anim, bones, "LeftArm", 0.0f, -10f, 0f, -6f);
            AddRotKey(anim, bones, "LeftArm", 1.3f, -18f, 6f, -10f);
            AddRotKey(anim, bones, "LeftArm", 2.6f, -10f, 0f, -6f);
            AddRotKey(anim, bones, "RightArm", 0.0f, -10f, 0f, 6f);
            AddRotKey(anim, bones, "RightArm", 1.3f, -18f, -6f, 10f);
            AddRotKey(anim, bones, "RightArm", 2.6f, -10f, 0f, 6f);

            // 单侧狐耳轮流轻抖（收敛至 ±6°）
            AddRotKey(anim, bones, "Left_ear", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "Left_ear", 0.55f, 0f, 0f, 6f);
            AddRotKey(anim, bones, "Left_ear", 0.85f, 0f, 0f, -2f);
            AddRotKey(anim, bones, "Left_ear", 2.6f, 0f, 0f, 0f);

            AddRotKey(anim, bones, "Right_ear", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "Right_ear", 1.65f, 0f, 0f, -6f);
            AddRotKey(anim, bones, "Right_ear", 1.95f, 0f, 0f, 2f);
            AddRotKey(anim, bones, "Right_ear", 2.6f, 0f, 0f, 0f);

            AddTailWave(anim, bones, anim.Length, 1, 8f);
            return anim;
        }

        private static BedrockAnimation BuildClapAnimation(Dictionary<string, BedrockBone> bones)
        {
            var anim = new BedrockAnimation { Name = "custom_clap", Loop = "once", Length = 1.9f };

            // 三段式：自然垂手起势 -> 胸前轻快拍手 3 下 -> 平滑放下回正；肘部仅做纯 X 轴屈伸
            AddRotKey(anim, bones, "LeftArm", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "LeftArm", 0.25f, -52f, 6f, -10f);
            AddRotKey(anim, bones, "LeftArm", 0.50f, -58f, 16f, -2f);
            AddRotKey(anim, bones, "LeftArm", 0.75f, -52f, 6f, -10f);
            AddRotKey(anim, bones, "LeftArm", 1.00f, -58f, 16f, -2f);
            AddRotKey(anim, bones, "LeftArm", 1.25f, -52f, 6f, -10f);
            AddRotKey(anim, bones, "LeftArm", 1.50f, -58f, 16f, -2f);
            AddRotKey(anim, bones, "LeftArm", 1.9f, 0f, 0f, 0f);

            AddRotKey(anim, bones, "RightArm", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "RightArm", 0.25f, -52f, -6f, 10f);
            AddRotKey(anim, bones, "RightArm", 0.50f, -58f, -16f, 2f);
            AddRotKey(anim, bones, "RightArm", 0.75f, -52f, -6f, 10f);
            AddRotKey(anim, bones, "RightArm", 1.00f, -58f, -16f, 2f);
            AddRotKey(anim, bones, "RightArm", 1.25f, -52f, -6f, 10f);
            AddRotKey(anim, bones, "RightArm", 1.50f, -58f, -16f, 2f);
            AddRotKey(anim, bones, "RightArm", 1.9f, 0f, 0f, 0f);

            AddRotKey(anim, bones, "LeftForeArm", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "LeftForeArm", 0.25f, -52f, 0f, 0f);
            AddRotKey(anim, bones, "LeftForeArm", 0.50f, -64f, 0f, 0f);
            AddRotKey(anim, bones, "LeftForeArm", 0.75f, -52f, 0f, 0f);
            AddRotKey(anim, bones, "LeftForeArm", 1.00f, -64f, 0f, 0f);
            AddRotKey(anim, bones, "LeftForeArm", 1.25f, -52f, 0f, 0f);
            AddRotKey(anim, bones, "LeftForeArm", 1.50f, -64f, 0f, 0f);
            AddRotKey(anim, bones, "LeftForeArm", 1.9f, 0f, 0f, 0f);

            AddRotKey(anim, bones, "RightForeArm", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 0.25f, -52f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 0.50f, -64f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 0.75f, -52f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 1.00f, -64f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 1.25f, -52f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 1.50f, -64f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 1.9f, 0f, 0f, 0f);

            AddRotKey(anim, bones, "Head", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "Head", 0.50f, 5f, 0f, -3f);
            AddRotKey(anim, bones, "Head", 1.00f, 5f, 0f, 3f);
            AddRotKey(anim, bones, "Head", 1.50f, 4f, 0f, -2f);
            AddRotKey(anim, bones, "Head", 1.9f, 0f, 0f, 0f);

            AddPosKey(anim, bones, "AllBody", 0.0f, 0f, 0f, 0f);
            AddPosKey(anim, bones, "AllBody", 0.50f, 0f, 0.55f, 0f);
            AddPosKey(anim, bones, "AllBody", 0.75f, 0f, 0f, 0f);
            AddPosKey(anim, bones, "AllBody", 1.00f, 0f, 0.55f, 0f);
            AddPosKey(anim, bones, "AllBody", 1.25f, 0f, 0f, 0f);
            AddPosKey(anim, bones, "AllBody", 1.50f, 0f, 0.55f, 0f);
            AddPosKey(anim, bones, "AllBody", 1.9f, 0f, 0f, 0f);

            AddSmileExpression(anim, bones);
            AddTailWave(anim, bones, anim.Length, 1, 12f);
            return anim;
        }

        private static BedrockAnimation BuildBowAnimation(Dictionary<string, BedrockBone> bones)
        {
            var anim = new BedrockAnimation { Name = "custom_bow", Loop = "once", Length = 2.8f };
            string torso = bones.ContainsKey("UpBody") ? "UpBody" : "UpperBody";

            AddRotKey(anim, bones, torso, 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, torso, 0.8f, 20f, 0f, 0f);
            AddRotKey(anim, bones, torso, 1.8f, 20f, 0f, 0f);
            AddRotKey(anim, bones, torso, 2.8f, 0f, 0f, 0f);

            AddRotKey(anim, bones, "Head", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "Head", 0.8f, 10f, 0f, 0f);
            AddRotKey(anim, bones, "Head", 1.8f, 10f, 0f, 0f);
            AddRotKey(anim, bones, "Head", 2.8f, 0f, 0f, 0f);

            // 双臂自然垂落微前收
            AddRotKey(anim, bones, "LeftArm", 0.0f, 0f, 0f, -6f);
            AddRotKey(anim, bones, "LeftArm", 0.8f, -14f, 0f, -12f);
            AddRotKey(anim, bones, "LeftArm", 1.8f, -14f, 0f, -12f);
            AddRotKey(anim, bones, "LeftArm", 2.8f, 0f, 0f, -6f);

            AddRotKey(anim, bones, "RightArm", 0.0f, 0f, 0f, 6f);
            AddRotKey(anim, bones, "RightArm", 0.8f, -14f, 0f, 12f);
            AddRotKey(anim, bones, "RightArm", 1.8f, -14f, 0f, 12f);
            AddRotKey(anim, bones, "RightArm", 2.8f, 0f, 0f, 6f);

            AddRotKey(anim, bones, "LeftForeArm", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "LeftForeArm", 0.8f, -20f, 0f, 0f);
            AddRotKey(anim, bones, "LeftForeArm", 1.8f, -20f, 0f, 0f);
            AddRotKey(anim, bones, "LeftForeArm", 2.8f, 0f, 0f, 0f);

            AddRotKey(anim, bones, "RightForeArm", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 0.8f, -20f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 1.8f, -20f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 2.8f, 0f, 0f, 0f);

            // 裙摆与尾巴防穿模补偿
            AddRotKey(anim, bones, "FrontClothe", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "FrontClothe", 0.8f, -20f, 0f, 0f);
            AddRotKey(anim, bones, "FrontClothe", 1.8f, -20f, 0f, 0f);
            AddRotKey(anim, bones, "FrontClothe", 2.8f, 0f, 0f, 0f);

            AddRotKey(anim, bones, "BackClothe", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "BackClothe", 0.8f, -10f, 0f, 0f);
            AddRotKey(anim, bones, "BackClothe", 1.8f, -10f, 0f, 0f);
            AddRotKey(anim, bones, "BackClothe", 2.8f, 0f, 0f, 0f);

            AddRotKey(anim, bones, "LeftClothe", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "LeftClothe", 0.8f, -10f, 0f, 0f);
            AddRotKey(anim, bones, "LeftClothe", 1.8f, -10f, 0f, 0f);
            AddRotKey(anim, bones, "LeftClothe", 2.8f, 0f, 0f, 0f);

            AddRotKey(anim, bones, "RightClothe", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "RightClothe", 0.8f, -10f, 0f, 0f);
            AddRotKey(anim, bones, "RightClothe", 1.8f, -10f, 0f, 0f);
            AddRotKey(anim, bones, "RightClothe", 2.8f, 0f, 0f, 0f);

            AddRotKey(anim, bones, "Tail", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "Tail", 0.8f, -16f, 0f, 0f);
            AddRotKey(anim, bones, "Tail", 1.8f, -16f, 0f, 0f);
            AddRotKey(anim, bones, "Tail", 2.8f, 0f, 0f, 0f);

            AddSmileExpression(anim, bones);
            return anim;
        }

        private static BedrockAnimation BuildCheerAnimation(Dictionary<string, BedrockBone> bones)
        {
            var anim = new BedrockAnimation { Name = "custom_cheer", Loop = "once", Length = 2.0f };

            // 三段式：自然站姿起势 -> 起跳 V 字高举欢呼 2 下 -> 落稳放手回正
            AddPosKey(anim, bones, "AllBody", 0.0f, 0f, 0f, 0f);
            AddPosKey(anim, bones, "AllBody", 0.30f, 0f, 1.0f, 0f);
            AddPosKey(anim, bones, "AllBody", 0.70f, 0f, 0f, 0f);
            AddPosKey(anim, bones, "AllBody", 1.10f, 0f, 1.0f, 0f);
            AddPosKey(anim, bones, "AllBody", 1.55f, 0f, 0f, 0f);
            AddPosKey(anim, bones, "AllBody", 2.0f, 0f, 0f, 0f);

            // 双臂 V 字向外高举，肘部仅纯 X 轴微屈
            AddRotKey(anim, bones, "LeftArm", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "LeftArm", 0.30f, -138f, 0f, 38f);
            AddRotKey(anim, bones, "LeftArm", 0.70f, -132f, 0f, 32f);
            AddRotKey(anim, bones, "LeftArm", 1.10f, -142f, 0f, 44f);
            AddRotKey(anim, bones, "LeftArm", 1.55f, -136f, 0f, 36f);
            AddRotKey(anim, bones, "LeftArm", 2.0f, 0f, 0f, 0f);

            AddRotKey(anim, bones, "RightArm", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "RightArm", 0.30f, -138f, 0f, -38f);
            AddRotKey(anim, bones, "RightArm", 0.70f, -132f, 0f, -32f);
            AddRotKey(anim, bones, "RightArm", 1.10f, -142f, 0f, -44f);
            AddRotKey(anim, bones, "RightArm", 1.55f, -136f, 0f, -36f);
            AddRotKey(anim, bones, "RightArm", 2.0f, 0f, 0f, 0f);

            AddRotKey(anim, bones, "LeftForeArm", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "LeftForeArm", 0.30f, -20f, 0f, 0f);
            AddRotKey(anim, bones, "LeftForeArm", 0.70f, -12f, 0f, 0f);
            AddRotKey(anim, bones, "LeftForeArm", 1.10f, -25f, 0f, 0f);
            AddRotKey(anim, bones, "LeftForeArm", 1.55f, -15f, 0f, 0f);
            AddRotKey(anim, bones, "LeftForeArm", 2.0f, 0f, 0f, 0f);

            AddRotKey(anim, bones, "RightForeArm", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 0.30f, -20f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 0.70f, -12f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 1.10f, -25f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 1.55f, -15f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 2.0f, 0f, 0f, 0f);

            AddRotKey(anim, bones, "Head", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "Head", 0.30f, -6f, 0f, -3f);
            AddRotKey(anim, bones, "Head", 1.10f, -8f, 0f, 3f);
            AddRotKey(anim, bones, "Head", 2.0f, 0f, 0f, 0f);

            AddSmileExpression(anim, bones);
            AddTailWave(anim, bones, anim.Length, 1, 16f);
            return anim;
        }

        private static BedrockAnimation BuildPoutAnimation(Dictionary<string, BedrockBone> bones)
        {
            var anim = new BedrockAnimation { Name = "custom_pout", Loop = "loop", Length = 2.4f };

            AddRotKey(anim, bones, "Head", 0.0f, 8f, 0f, -4f);
            AddRotKey(anim, bones, "Head", 1.2f, 10f, 0f, 5f);
            AddRotKey(anim, bones, "Head", 2.4f, 8f, 0f, -4f);

            // 垂耳委屈
            AddRotKey(anim, bones, "Left_ear", 0.0f, 8f, 0f, -8f);
            AddRotKey(anim, bones, "Left_ear", 1.2f, 10f, 0f, -6f);
            AddRotKey(anim, bones, "Left_ear", 2.4f, 8f, 0f, -8f);
            AddRotKey(anim, bones, "Right_ear", 0.0f, 8f, 0f, 8f);
            AddRotKey(anim, bones, "Right_ear", 1.2f, 10f, 0f, 6f);
            AddRotKey(anim, bones, "Right_ear", 2.4f, 8f, 0f, 8f);

            // 双臂轻收身前，肘部纯 X 轴屈伸
            AddRotKey(anim, bones, "LeftArm", 0.0f, -26f, 10f, -6f);
            AddRotKey(anim, bones, "LeftArm", 1.2f, -28f, 10f, -8f);
            AddRotKey(anim, bones, "LeftArm", 2.4f, -26f, 10f, -6f);
            AddRotKey(anim, bones, "RightArm", 0.0f, -26f, -10f, 6f);
            AddRotKey(anim, bones, "RightArm", 1.2f, -28f, -10f, 8f);
            AddRotKey(anim, bones, "RightArm", 2.4f, -26f, -10f, 6f);

            AddRotKey(anim, bones, "LeftForeArm", 0.0f, -72f, 0f, 0f);
            AddRotKey(anim, bones, "LeftForeArm", 1.2f, -76f, 0f, 0f);
            AddRotKey(anim, bones, "LeftForeArm", 2.4f, -72f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 0.0f, -72f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 1.2f, -76f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 2.4f, -72f, 0f, 0f);

            AddPosKey(anim, bones, "kongju", 0.0f, 0f, 0f, -1f);
            AddPosKey(anim, bones, "kongju", anim.Length, 0f, 0f, -1f);
            return anim;
        }

        private static BedrockAnimation BuildBreakthroughAnimation(Dictionary<string, BedrockBone> bones)
        {
            // 方案3 · 破屏调皮得意：落地微蹲蓄势 -> 得意挺胸微展双臂 + 微笑 + 7节狐尾欢快摇摆 -> 平滑回正
            var anim = new BedrockAnimation { Name = "custom_breakthrough", Loop = "once", Length = 1.8f };
            string torso = bones.ContainsKey("UpBody") ? "UpBody" : "UpperBody";

            AddPosKey(anim, bones, "AllBody", 0.0f, 0f, -0.6f, 0f);
            AddPosKey(anim, bones, "AllBody", 0.25f, 0f, 0.35f, 0f);
            AddPosKey(anim, bones, "AllBody", 1.45f, 0f, 0.2f, 0f);
            AddPosKey(anim, bones, "AllBody", 1.8f, 0f, 0f, 0f);

            AddRotKey(anim, bones, torso, 0.0f, 6f, 0f, 0f);
            AddRotKey(anim, bones, torso, 0.28f, -6f, -5f, -3f);
            AddRotKey(anim, bones, torso, 0.85f, -7f, 5f, 3f);
            AddRotKey(anim, bones, torso, 1.42f, -5f, -4f, -2f);
            AddRotKey(anim, bones, torso, 1.8f, 0f, 0f, 0f);

            AddRotKey(anim, bones, "Head", 0.0f, 4f, 0f, 0f);
            AddRotKey(anim, bones, "Head", 0.28f, -5f, 6f, 5f);
            AddRotKey(anim, bones, "Head", 0.85f, -6f, -6f, -5f);
            AddRotKey(anim, bones, "Head", 1.42f, -4f, 5f, 4f);
            AddRotKey(anim, bones, "Head", 1.8f, 0f, 0f, 0f);

            // 双臂得意轻展，肘部仅做纯 X 轴微屈
            AddRotKey(anim, bones, "LeftArm", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "LeftArm", 0.28f, 8f, 0f, -22f);
            AddRotKey(anim, bones, "LeftArm", 0.85f, 14f, 0f, -28f);
            AddRotKey(anim, bones, "LeftArm", 1.42f, 10f, 0f, -24f);
            AddRotKey(anim, bones, "LeftArm", 1.8f, 0f, 0f, 0f);

            AddRotKey(anim, bones, "RightArm", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "RightArm", 0.28f, 8f, 0f, 22f);
            AddRotKey(anim, bones, "RightArm", 0.85f, 14f, 0f, 28f);
            AddRotKey(anim, bones, "RightArm", 1.42f, 10f, 0f, 24f);
            AddRotKey(anim, bones, "RightArm", 1.8f, 0f, 0f, 0f);

            AddRotKey(anim, bones, "LeftForeArm", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "LeftForeArm", 0.28f, -12f, 0f, 0f);
            AddRotKey(anim, bones, "LeftForeArm", 1.42f, -12f, 0f, 0f);
            AddRotKey(anim, bones, "LeftForeArm", 1.8f, 0f, 0f, 0f);

            AddRotKey(anim, bones, "RightForeArm", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 0.28f, -12f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 1.42f, -12f, 0f, 0f);
            AddRotKey(anim, bones, "RightForeArm", 1.8f, 0f, 0f, 0f);

            // 狐耳轻颤
            AddRotKey(anim, bones, "Left_ear", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "Left_ear", 0.35f, 0f, 0f, 6f);
            AddRotKey(anim, bones, "Left_ear", 0.90f, 0f, 0f, -4f);
            AddRotKey(anim, bones, "Left_ear", 1.8f, 0f, 0f, 0f);

            AddRotKey(anim, bones, "Right_ear", 0.0f, 0f, 0f, 0f);
            AddRotKey(anim, bones, "Right_ear", 0.35f, 0f, 0f, -6f);
            AddRotKey(anim, bones, "Right_ear", 0.90f, 0f, 0f, 4f);
            AddRotKey(anim, bones, "Right_ear", 1.8f, 0f, 0f, 0f);

            AddSmileExpression(anim, bones);
            AddTailWave(anim, bones, anim.Length, 2, 22f);
            return anim;
        }

        private static BedrockAnimation BuildTailWagAnimation(Dictionary<string, BedrockBone> bones)
        {
            var anim = new BedrockAnimation { Name = "custom_tail_wag", Loop = "loop", Length = 1.2f };
            string torso = bones.ContainsKey("UpBody") ? "UpBody" : "UpperBody";

            AddRotKey(anim, bones, torso, 0.0f, -5f, -4f, -3f);
            AddRotKey(anim, bones, torso, 0.6f, -5f, 4f, 3f);
            AddRotKey(anim, bones, torso, 1.2f, -5f, -4f, -3f);

            AddRotKey(anim, bones, "Head", 0.0f, -4f, 5f, 4f);
            AddRotKey(anim, bones, "Head", 0.6f, -4f, -5f, -4f);
            AddRotKey(anim, bones, "Head", 1.2f, -4f, 5f, 4f);

            AddRotKey(anim, bones, "LeftArm", 0.0f, 10f, 0f, -18f);
            AddRotKey(anim, bones, "LeftArm", 0.6f, 16f, 0f, -24f);
            AddRotKey(anim, bones, "LeftArm", 1.2f, 10f, 0f, -18f);

            AddRotKey(anim, bones, "RightArm", 0.0f, 16f, 0f, 24f);
            AddRotKey(anim, bones, "RightArm", 0.6f, 10f, 0f, 18f);
            AddRotKey(anim, bones, "RightArm", 1.2f, 16f, 0f, 24f);

            AddRotKey(anim, bones, "Left_ear", 0.0f, 0f, 0f, -5f);
            AddRotKey(anim, bones, "Left_ear", 0.6f, 0f, 0f, 6f);
            AddRotKey(anim, bones, "Left_ear", 1.2f, 0f, 0f, -5f);
            AddRotKey(anim, bones, "Right_ear", 0.0f, 0f, 0f, -6f);
            AddRotKey(anim, bones, "Right_ear", 0.6f, 0f, 0f, 5f);
            AddRotKey(anim, bones, "Right_ear", 1.2f, 0f, 0f, -6f);

            AddSmileExpression(anim, bones);
            AddTailWave(anim, bones, anim.Length, 1, 24f);
            return anim;
        }

        internal Dictionary<string, BedrockBonePose> SampleWithAmbientParallels(
            BedrockModelData model, BedrockAnimation mainAnim, float time)
        {
            reusablePoseMap.Clear();
            SampleInto(mainAnim, time, reusablePoseMap, additive: false);
            if (model == null || model.AmbientParallels.Count == 0) return reusablePoseMap;

            var parallels = model.AmbientParallels;
            for (int i = 0; i < parallels.Count; i++)
            {
                SampleInto(parallels[i], time, reusablePoseMap, additive: true);
            }
            return reusablePoseMap;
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
            SampleInto(anim, time, result, additive: false);
            return result;
        }

        private static void SampleInto(BedrockAnimation anim, float time,
            Dictionary<string, BedrockBonePose> target, bool additive)
        {
            if (anim == null || anim.TracksByUuid.Count == 0) return;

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

                if (additive)
                {
                    AddPose(target, track.BoneUuid, bp);
                    if (!string.IsNullOrEmpty(track.BoneName) &&
                        !string.Equals(track.BoneName, track.BoneUuid, StringComparison.OrdinalIgnoreCase))
                        AddPose(target, track.BoneName, bp);
                }
                else
                {
                    target[track.BoneUuid] = bp;
                    if (!string.IsNullOrEmpty(track.BoneName) && !target.ContainsKey(track.BoneName))
                        target[track.BoneName] = bp;
                }
            }
        }

        private static void AddPose(Dictionary<string, BedrockBonePose> target, string key, BedrockBonePose delta)
        {
            BedrockBonePose existing;
            if (target.TryGetValue(key, out existing))
            {
                existing.Rx += delta.Rx;
                existing.Ry += delta.Ry;
                existing.Rz += delta.Rz;
                existing.Px += delta.Px;
                existing.Py += delta.Py;
                existing.Pz += delta.Pz;
                existing.Sx *= delta.Sx;
                existing.Sy *= delta.Sy;
                existing.Sz *= delta.Sz;
                target[key] = existing;
            }
            else
            {
                target[key] = delta;
            }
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
            if (kf.XFunc == null) kf.XFunc = CompileMolangCached(kf.XExpr);
            if (kf.YFunc == null) kf.YFunc = CompileMolangCached(kf.YExpr);
            if (kf.ZFunc == null) kf.ZFunc = CompileMolangCached(kf.ZExpr);
            x = kf.XFunc(animTime);
            y = kf.YFunc(animTime);
            z = kf.ZFunc(animTime);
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
