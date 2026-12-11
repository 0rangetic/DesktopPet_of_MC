using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace DesktopPet.Wpf
{
    internal struct BedrockFaceUv
    {
        public bool Enabled;
        public float U1, V1, U2, V2;
        public int TextureIndex;
    }

    internal sealed class BedrockCube
    {
        public string Uuid;
        public float FromX, FromY, FromZ;
        public float ToX, ToY, ToZ;
        public float Inflate;
        public float PivotX, PivotY, PivotZ;
        public float RotX, RotY, RotZ;
        public bool Visible = true;
        public BedrockFaceUv North, South, East, West, Up, Down;
    }

    internal sealed class BedrockBone
    {
        public string Uuid;
        public string Name;
        public float PivotX, PivotY, PivotZ;
        public float RotX, RotY, RotZ;
        public bool Visible = true;
        public readonly List<BedrockCube> Cubes = new List<BedrockCube>();
        public readonly List<BedrockBone> Children = new List<BedrockBone>();
    }

    internal sealed class BedrockKeyframe
    {
        public float Time;
        public string XExpr;
        public string YExpr;
        public string ZExpr;
        public bool HasConst;
        public float X, Y, Z;
    }

    internal sealed class BedrockBoneTrack
    {
        public string BoneUuid;
        public string BoneName;
        public readonly List<BedrockKeyframe> Rotation = new List<BedrockKeyframe>();
        public readonly List<BedrockKeyframe> Position = new List<BedrockKeyframe>();
        public readonly List<BedrockKeyframe> Scale = new List<BedrockKeyframe>();
    }

    internal sealed class BedrockAnimation
    {
        public string Name;
        public string Loop;
        public float Length;
        public readonly Dictionary<string, BedrockBoneTrack> TracksByUuid =
            new Dictionary<string, BedrockBoneTrack>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, BedrockBoneTrack> TracksByName =
            new Dictionary<string, BedrockBoneTrack>(StringComparer.OrdinalIgnoreCase);
    }

    internal sealed class BedrockModelData
    {
        public int TexWidth = 64;
        public int TexHeight = 64;
        public readonly List<string> TextureNames = new List<string>();
        public readonly List<byte[]> TexturePngBytes = new List<byte[]>();
        public readonly List<BedrockBone> RootBones = new List<BedrockBone>();
        public readonly Dictionary<string, BedrockAnimation> Animations =
            new Dictionary<string, BedrockAnimation>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 解析 Blockbench `.bbmodel`（Bedrock 骨骼树 + 内嵌贴图 + 关键帧动画）。
    /// </summary>
    internal static class BedrockModelLoader
    {
        internal static BedrockModelData LoadBbmodel(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(json)) return null;

                var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                var root = serializer.Deserialize<Dictionary<string, object>>(json);
                if (root == null) return null;

                var model = new BedrockModelData();

                // 1. 分辨率
                var res = GetDict(root, "resolution");
                if (res != null)
                {
                    model.TexWidth = Math.Max(1, (int)Math.Round(GetFloat(res, "width", 64f)));
                    model.TexHeight = Math.Max(1, (int)Math.Round(GetFloat(res, "height", 64f)));
                }

                // 2. 内嵌贴图
                var textures = GetList(root, "textures");
                if (textures != null)
                {
                    foreach (var tObj in textures)
                    {
                        var tDict = tObj as Dictionary<string, object>;
                        if (tDict == null) continue;
                        string name = GetString(tDict, "name", "texture.png");
                        string src = GetString(tDict, "source", "");
                        byte[] bytes = DecodeDataUrlPng(src);
                        model.TextureNames.Add(name);
                        model.TexturePngBytes.Add(bytes);
                    }
                }

                // 3. 方块元素表（按 uuid 索引）
                var cubeMap = new Dictionary<string, BedrockCube>(StringComparer.OrdinalIgnoreCase);
                var elements = GetList(root, "elements");
                if (elements != null)
                {
                    foreach (var eObj in elements)
                    {
                        var eDict = eObj as Dictionary<string, object>;
                        if (eDict == null) continue;
                        var cube = ParseCube(eDict);
                        if (cube != null && !string.IsNullOrEmpty(cube.Uuid))
                            cubeMap[cube.Uuid] = cube;
                    }
                }

                // 4. 骨骼树（outliner）
                var outliner = GetList(root, "outliner");
                if (outliner != null)
                {
                    var orphanRoot = new BedrockBone { Uuid = "__root_orphans", Name = "__root_orphans" };
                    foreach (var node in outliner)
                    {
                        if (node is string uuid)
                        {
                            BedrockCube c;
                            if (cubeMap.TryGetValue(uuid, out c) && c.Visible)
                                orphanRoot.Cubes.Add(c);
                        }
                        else if (node is Dictionary<string, object> boneDict)
                        {
                            var bone = ParseBone(boneDict, cubeMap);
                            if (bone != null) model.RootBones.Add(bone);
                        }
                    }
                    if (orphanRoot.Cubes.Count > 0)
                        model.RootBones.Add(orphanRoot);
                }

                // 5. 关键帧动画
                var anims = GetList(root, "animations");
                if (anims != null)
                {
                    foreach (var aObj in anims)
                    {
                        var aDict = aObj as Dictionary<string, object>;
                        if (aDict == null) continue;
                        var anim = ParseAnimation(aDict);
                        if (anim != null && !string.IsNullOrEmpty(anim.Name))
                            model.Animations[anim.Name] = anim;
                    }
                }

                return model;
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Warn("模型", "解析 .bbmodel 失败：" + path, ex);
                return null;
            }
        }

        private static BedrockCube ParseCube(Dictionary<string, object> dict)
        {
            string uuid = GetString(dict, "uuid", "");
            if (string.IsNullOrEmpty(uuid)) return null;

            bool visible = GetBool(dict, "visibility", true);
            var cube = new BedrockCube
            {
                Uuid = uuid,
                Visible = visible,
                Inflate = GetFloat(dict, "inflate", 0f)
            };

            ReadVec3(GetList(dict, "from"), out cube.FromX, out cube.FromY, out cube.FromZ);
            ReadVec3(GetList(dict, "to"), out cube.ToX, out cube.ToY, out cube.ToZ);
            ReadVec3(GetList(dict, "origin"), out cube.PivotX, out cube.PivotY, out cube.PivotZ);
            ReadVec3(GetList(dict, "rotation"), out cube.RotX, out cube.RotY, out cube.RotZ);

            var faces = GetDict(dict, "faces");
            if (faces != null)
            {
                cube.North = ParseFaceUv(GetDict(faces, "north"));
                cube.South = ParseFaceUv(GetDict(faces, "south"));
                cube.East = ParseFaceUv(GetDict(faces, "east"));
                cube.West = ParseFaceUv(GetDict(faces, "west"));
                cube.Up = ParseFaceUv(GetDict(faces, "up"));
                cube.Down = ParseFaceUv(GetDict(faces, "down"));
            }

            if (!cube.North.Enabled && !cube.South.Enabled && !cube.East.Enabled &&
                !cube.West.Enabled && !cube.Up.Enabled && !cube.Down.Enabled)
            {
                cube.Visible = false;
            }

            return cube;
        }

        private static BedrockFaceUv ParseFaceUv(Dictionary<string, object> face)
        {
            if (face == null) return default(BedrockFaceUv);
            var uvList = GetList(face, "uv");
            if (uvList == null || uvList.Count < 4) return default(BedrockFaceUv);

            object texObj;
            int texIdx = 0;
            if (face.TryGetValue("texture", out texObj))
            {
                if (texObj == null) return default(BedrockFaceUv);
                texIdx = Math.Max(0, ToInt(texObj, 0));
            }
            else
            {
                return default(BedrockFaceUv);
            }

            float u1 = ToFloat(uvList[0], 0f);
            float v1 = ToFloat(uvList[1], 0f);
            float u2 = ToFloat(uvList[2], 0f);
            float v2 = ToFloat(uvList[3], 0f);
            if (Math.Abs(u2 - u1) < 1e-4f || Math.Abs(v2 - v1) < 1e-4f)
                return default(BedrockFaceUv);

            return new BedrockFaceUv
            {
                Enabled = true,
                U1 = u1,
                V1 = v1,
                U2 = u2,
                V2 = v2,
                TextureIndex = texIdx
            };
        }

        private static BedrockBone ParseBone(Dictionary<string, object> dict, Dictionary<string, BedrockCube> cubeMap)
        {
            var bone = new BedrockBone
            {
                Uuid = GetString(dict, "uuid", ""),
                Name = GetString(dict, "name", "bone"),
                Visible = GetBool(dict, "visibility", true)
            };
            ReadVec3(GetList(dict, "origin"), out bone.PivotX, out bone.PivotY, out bone.PivotZ);
            ReadVec3(GetList(dict, "rotation"), out bone.RotX, out bone.RotY, out bone.RotZ);

            var children = GetList(dict, "children");
            if (children != null)
            {
                foreach (var child in children)
                {
                    if (child is string uuid)
                    {
                        BedrockCube c;
                        if (cubeMap.TryGetValue(uuid, out c) && c.Visible)
                            bone.Cubes.Add(c);
                    }
                    else if (child is Dictionary<string, object> subDict)
                    {
                        var subBone = ParseBone(subDict, cubeMap);
                        if (subBone != null) bone.Children.Add(subBone);
                    }
                }
            }

            return bone;
        }

        private static BedrockAnimation ParseAnimation(Dictionary<string, object> dict)
        {
            string name = GetString(dict, "name", "");
            if (string.IsNullOrEmpty(name)) return null;

            var anim = new BedrockAnimation
            {
                Name = name,
                Loop = GetString(dict, "loop", "once"),
                Length = Math.Max(0f, GetFloat(dict, "length", 0f))
            };

            var animators = GetDict(dict, "animators");
            if (animators != null)
            {
                foreach (var kv in animators)
                {
                    var aDict = kv.Value as Dictionary<string, object>;
                    if (aDict == null) continue;
                    string type = GetString(aDict, "type", "bone");
                    if (!string.IsNullOrEmpty(type) && !string.Equals(type, "bone", StringComparison.OrdinalIgnoreCase))
                        continue;

                    var track = new BedrockBoneTrack
                    {
                        BoneUuid = kv.Key,
                        BoneName = GetString(aDict, "name", kv.Key)
                    };

                    var kfs = GetList(aDict, "keyframes");
                    if (kfs != null)
                    {
                        foreach (var kfObj in kfs)
                        {
                            var kfDict = kfObj as Dictionary<string, object>;
                            if (kfDict == null) continue;
                            string channel = GetString(kfDict, "channel", "");
                            var dpList = GetList(kfDict, "data_points");
                            if (dpList == null || dpList.Count == 0) continue;
                            var dp = dpList[0] as Dictionary<string, object>;
                            if (dp == null) continue;

                            var kf = new BedrockKeyframe
                            {
                                Time = Math.Max(0f, GetFloat(kfDict, "time", 0f)),
                                XExpr = ReadExpr(dp, "x"),
                                YExpr = ReadExpr(dp, "y"),
                                ZExpr = ReadExpr(dp, "z")
                            };

                            float cx, cy, cz;
                            if (TryParseFloat(kf.XExpr, out cx) &&
                                TryParseFloat(kf.YExpr, out cy) &&
                                TryParseFloat(kf.ZExpr, out cz))
                            {
                                kf.HasConst = true;
                                kf.X = cx;
                                kf.Y = cy;
                                kf.Z = cz;
                            }

                            if (string.Equals(channel, "rotation", StringComparison.OrdinalIgnoreCase))
                                track.Rotation.Add(kf);
                            else if (string.Equals(channel, "position", StringComparison.OrdinalIgnoreCase))
                                track.Position.Add(kf);
                            else if (string.Equals(channel, "scale", StringComparison.OrdinalIgnoreCase))
                                track.Scale.Add(kf);
                        }
                    }

                    Comparison<BedrockKeyframe> byTime = (a, b) => a.Time.CompareTo(b.Time);
                    track.Rotation.Sort(byTime);
                    track.Position.Sort(byTime);
                    track.Scale.Sort(byTime);

                    if (track.Rotation.Count > 0 || track.Position.Count > 0 || track.Scale.Count > 0)
                    {
                        anim.TracksByUuid[track.BoneUuid] = track;
                        if (!string.IsNullOrEmpty(track.BoneName))
                            anim.TracksByName[track.BoneName] = track;
                    }
                }
            }

            return anim;
        }

        private static byte[] DecodeDataUrlPng(string src)
        {
            if (string.IsNullOrWhiteSpace(src)) return null;
            try
            {
                int comma = src.IndexOf(',');
                string b64 = comma >= 0 ? src.Substring(comma + 1) : src;
                return Convert.FromBase64String(b64);
            }
            catch
            {
                return null;
            }
        }

        private static void ReadVec3(ArrayList list, out float x, out float y, out float z)
        {
            x = y = z = 0f;
            if (list == null || list.Count < 3) return;
            x = ToFloat(list[0], 0f);
            y = ToFloat(list[1], 0f);
            z = ToFloat(list[2], 0f);
        }

        private static string ReadExpr(Dictionary<string, object> dict, string key)
        {
            object v;
            if (!dict.TryGetValue(key, out v) || v == null) return "0";
            if (v is string s) return string.IsNullOrWhiteSpace(s) ? "0" : s.Trim();
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        private static bool TryParseFloat(string s, out float value)
        {
            return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        private static Dictionary<string, object> GetDict(Dictionary<string, object> dict, string key)
        {
            object v;
            return dict.TryGetValue(key, out v) ? v as Dictionary<string, object> : null;
        }

        private static ArrayList GetList(Dictionary<string, object> dict, string key)
        {
            object v;
            return dict.TryGetValue(key, out v) ? v as ArrayList : null;
        }

        private static string GetString(Dictionary<string, object> dict, string key, string fallback)
        {
            object v;
            return dict.TryGetValue(key, out v) && v != null ? v.ToString() : fallback;
        }

        private static bool GetBool(Dictionary<string, object> dict, string key, bool fallback)
        {
            object v;
            if (!dict.TryGetValue(key, out v) || v == null) return fallback;
            try { return Convert.ToBoolean(v, CultureInfo.InvariantCulture); } catch { return fallback; }
        }

        private static float GetFloat(Dictionary<string, object> dict, string key, float fallback)
        {
            object v;
            return dict.TryGetValue(key, out v) ? ToFloat(v, fallback) : fallback;
        }

        private static float ToFloat(object v, float fallback)
        {
            if (v == null) return fallback;
            try { return Convert.ToSingle(v, CultureInfo.InvariantCulture); } catch { return fallback; }
        }

        private static int ToInt(object v, int fallback)
        {
            if (v == null) return fallback;
            try { return Convert.ToInt32(v, CultureInfo.InvariantCulture); } catch { return fallback; }
        }
    }
}
