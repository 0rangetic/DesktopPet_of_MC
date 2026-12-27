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
        public Func<float, float> XFunc;
        public Func<float, float> YFunc;
        public Func<float, float> ZFunc;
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
        public readonly List<string> TexturePaths = new List<string>();
        public readonly List<byte[]> TexturePngBytes = new List<byte[]>();
        public readonly List<BedrockBone> RootBones = new List<BedrockBone>();
        public readonly Dictionary<string, BedrockAnimation> Animations =
            new Dictionary<string, BedrockAnimation>(StringComparer.OrdinalIgnoreCase);
        public readonly List<BedrockAnimation> AmbientParallels = new List<BedrockAnimation>();
    }

    /// <summary>
    /// 解析 Blockbench `.bbmodel`（Bedrock 骨骼树 + 内嵌贴图 + 关键帧动画）。
    /// </summary>
    internal static class BedrockModelLoader
    {
        internal static bool IsBedrockModelFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            return path.EndsWith(".bbmodel", StringComparison.OrdinalIgnoreCase) ||
                   path.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
        }

        internal static BedrockModelData LoadModel(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            BedrockModelData model = path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                ? LoadBedrockJson(path)
                : LoadBbmodel(path);
            if (model != null)
            {
                LoadExternalCustomAnimations(path, model);
                BedrockAnimationPlayer.NormalizeAndInjectCustomAnimations(model);
            }
            return model;
        }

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
                        model.TexturePaths.Add(null);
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

        internal static BedrockModelData LoadBedrockJson(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(json)) return null;

                var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                var root = serializer.Deserialize<Dictionary<string, object>>(json);
                if (root == null) return null;

                Dictionary<string, object> geomDict = null;
                int texW = 64;
                int texH = 64;

                // 1.12.0+ 格式: { "format_version": "1.12.0", "minecraft:geometry": [ { "description": {...}, "bones": [...] } ] }
                var geomList = GetList(root, "minecraft:geometry");
                if (geomList != null && geomList.Count > 0)
                {
                    geomDict = geomList[0] as Dictionary<string, object>;
                    if (geomDict != null)
                    {
                        var desc = GetDict(geomDict, "description");
                        if (desc != null)
                        {
                            texW = Math.Max(1, (int)Math.Round(GetFloat(desc, "texture_width", 64f)));
                            texH = Math.Max(1, (int)Math.Round(GetFloat(desc, "texture_height", 64f)));
                        }
                    }
                }
                else
                {
                    // 1.10.0 / 1.8.0 格式: { "format_version": "1.10.0", "geometry.model": { "texturewidth": 128, "textureheight": 128, "bones": [...] } }
                    foreach (var kv in root)
                    {
                        if (kv.Key != null && kv.Key.StartsWith("geometry.", StringComparison.OrdinalIgnoreCase) &&
                            kv.Value is Dictionary<string, object> d)
                        {
                            geomDict = d;
                            texW = Math.Max(1, (int)Math.Round(GetFloat(d, "texturewidth", GetFloat(d, "texture_width", 64f))));
                            texH = Math.Max(1, (int)Math.Round(GetFloat(d, "textureheight", GetFloat(d, "texture_height", 64f))));
                            break;
                        }
                    }
                }

                if (geomDict == null) return null;
                var bonesList = GetList(geomDict, "bones");
                if (bonesList == null || bonesList.Count == 0) return null;

                // 查找配对贴图 (.png)
                string texPath = ResolvePairedTexturePath(path);
                if (string.IsNullOrEmpty(texPath) || !File.Exists(texPath)) return null;
                byte[] texBytes = File.ReadAllBytes(texPath);
                if (texBytes == null || texBytes.Length < 24) return null;

                var model = new BedrockModelData
                {
                    TexWidth = texW,
                    TexHeight = texH
                };
                model.TextureNames.Add(Path.GetFileName(texPath));
                model.TexturePaths.Add(texPath);
                model.TexturePngBytes.Add(texBytes);

                // 仅读取前 24 字节校验 PNG 尺寸，变体贴图采用懒加载（避免启动读取和解码全部 25+ 张换皮贴图）
                try
                {
                    int mainPngW, mainPngH;
                    TryReadPngSize(texBytes, out mainPngW, out mainPngH);
                    string modelDir = Path.GetDirectoryName(path) ?? "";
                    string texDir = Path.GetDirectoryName(texPath);
                    string modelBaseName = Path.GetFileNameWithoutExtension(path);
                    if (!string.IsNullOrEmpty(texDir) && Directory.Exists(texDir) && !string.IsNullOrEmpty(modelBaseName))
                    {
                        var variants = new List<string>(Directory.GetFiles(texDir, modelBaseName + "_*.png", SearchOption.TopDirectoryOnly));
                        variants.Sort(StringComparer.OrdinalIgnoreCase);
                        byte[] headerBuf = new byte[24];
                        foreach (string variantPath in variants)
                        {
                            if (string.Equals(variantPath, texPath, StringComparison.OrdinalIgnoreCase)) continue;
                            string varBase = Path.GetFileNameWithoutExtension(variantPath);
                            if (IsSeparateBedrockModelVariant(modelDir, modelBaseName, varBase)) continue;

                            if (!TryReadPngFileHeader(variantPath, headerBuf)) continue;
                            if (mainPngW > 0 && mainPngH > 0)
                            {
                                int vw, vh;
                                if (!TryReadPngSize(headerBuf, out vw, out vh) || vw != mainPngW || vh != mainPngH)
                                    continue;
                            }
                            model.TextureNames.Add(Path.GetFileName(variantPath));
                            model.TexturePaths.Add(variantPath);
                            model.TexturePngBytes.Add(null);
                        }
                    }
                }
                catch { }

                var boneByName = new Dictionary<string, BedrockBone>(StringComparer.OrdinalIgnoreCase);
                var parsedBones = new List<(BedrockBone Bone, string ParentName)>();

                int boneIdx = 0;
                foreach (var bObj in bonesList)
                {
                    var bDict = bObj as Dictionary<string, object>;
                    if (bDict == null) continue;

                    string bName = GetString(bDict, "name", "bone_" + boneIdx);
                    string parentName = GetString(bDict, "parent", "");
                    bool boneMirror = GetBool(bDict, "mirror", false);
                    float boneInflate = GetFloat(bDict, "inflate", 0f);

                    float bpx, bpy, bpz;
                    ReadVec3(GetList(bDict, "pivot"), out bpx, out bpy, out bpz);
                    float brx, bry, brz;
                    ReadVec3(GetList(bDict, "rotation"), out brx, out bry, out brz);

                    var bone = new BedrockBone
                    {
                        Uuid = "json_" + boneIdx + "_" + bName,
                        Name = bName,
                        PivotX = -bpx,
                        PivotY = bpy,
                        PivotZ = bpz,
                        RotX = -brx,
                        RotY = -bry,
                        RotZ = brz,
                        Visible = !GetBool(bDict, "neverRender", false)
                    };
                    boneIdx++;

                    var cubesList = GetList(bDict, "cubes");
                    if (cubesList != null)
                    {
                        int cubeIdx = 0;
                        foreach (var cObj in cubesList)
                        {
                            var cDict = cObj as Dictionary<string, object>;
                            if (cDict == null) continue;

                            float ox, oy, oz;
                            ReadVec3(GetList(cDict, "origin"), out ox, out oy, out oz);
                            float sx, sy, sz;
                            ReadVec3(GetList(cDict, "size"), out sx, out sy, out sz);

                            float cpx = bpx, cpy = bpy, cpz = bpz;
                            var cPivotList = GetList(cDict, "pivot");
                            if (cPivotList != null && cPivotList.Count >= 3)
                                ReadVec3(cPivotList, out cpx, out cpy, out cpz);

                            float crx = 0f, cry = 0f, crz = 0f;
                            var cRotList = GetList(cDict, "rotation");
                            if (cRotList != null && cRotList.Count >= 3)
                                ReadVec3(cRotList, out crx, out cry, out crz);

                            float inflate = GetFloat(cDict, "inflate", boneInflate);
                            bool mirror = GetBool(cDict, "mirror", boneMirror);

                            var cube = new BedrockCube
                            {
                                Uuid = bone.Uuid + "_c" + cubeIdx++,
                                FromX = -(ox + sx),
                                ToX = -ox,
                                FromY = oy,
                                ToY = oy + sy,
                                FromZ = oz,
                                ToZ = oz + sz,
                                Inflate = inflate,
                                PivotX = -cpx,
                                PivotY = cpy,
                                PivotZ = cpz,
                                RotX = -crx,
                                RotY = -cry,
                                RotZ = crz,
                                Visible = true
                            };

                            ApplyBedrockJsonUv(cube, cDict, sx, sy, sz, mirror);

                            if (!cube.North.Enabled && !cube.South.Enabled && !cube.East.Enabled &&
                                !cube.West.Enabled && !cube.Up.Enabled && !cube.Down.Enabled)
                            {
                                cube.Visible = false;
                            }

                            if (cube.Visible)
                                bone.Cubes.Add(cube);
                        }
                    }

                    if (!boneByName.ContainsKey(bName))
                        boneByName[bName] = bone;
                    parsedBones.Add((bone, parentName));
                }

                var parentOf = new Dictionary<BedrockBone, BedrockBone>();
                foreach (var item in parsedBones)
                {
                    if (!string.IsNullOrEmpty(item.ParentName) &&
                        boneByName.TryGetValue(item.ParentName, out var parentBone) &&
                        !ReferenceEquals(parentBone, item.Bone))
                    {
                        bool createsCycle = false;
                        var cur = parentBone;
                        for (int hops = 0; cur != null && hops < parsedBones.Count; hops++)
                        {
                            if (ReferenceEquals(cur, item.Bone)) { createsCycle = true; break; }
                            parentOf.TryGetValue(cur, out cur);
                        }
                        if (!createsCycle)
                        {
                            parentBone.Children.Add(item.Bone);
                            parentOf[item.Bone] = parentBone;
                            continue;
                        }
                    }
                    model.RootBones.Add(item.Bone);
                }

                ApplyDefaultAnimationVisibility(path, boneByName);
                LoadPairedBedrockAnimations(path, model, boneByName);

                return model.RootBones.Count > 0 ? model : null;
            }
            catch (Exception ex)
            {
                DesktopPetLogger.Warn("模型", "解析 Bedrock .json 失败：" + path, ex);
                return null;
            }
        }

        private static void ApplyBedrockJsonUv(BedrockCube cube, Dictionary<string, object> cDict, float sx, float sy, float sz, bool mirror)
        {
            object uvObj;
            if (!cDict.TryGetValue("uv", out uvObj) || uvObj == null) return;

            if (uvObj is ArrayList uvArr && uvArr.Count >= 2)
            {
                float u = ToFloat(uvArr[0], 0f);
                float v = ToFloat(uvArr[1], 0f);
                int w = Math.Max(0, (int)Math.Floor(Math.Abs(sx)));
                int h = Math.Max(0, (int)Math.Floor(Math.Abs(sy)));
                int d = Math.Max(0, (int)Math.Floor(Math.Abs(sz)));

                cube.East = MakeBoxFace(u, v + d, u + d, v + d + h);
                cube.North = MakeBoxFace(u + d, v + d, u + d + w, v + d + h);
                cube.West = MakeBoxFace(u + d + w, v + d, u + d + w + d, v + d + h);
                cube.South = MakeBoxFace(u + d + w + d, v + d, u + d + w + d + w, v + d + h);
                cube.Up = MakeBoxFace(u + d, v, u + d + w, v + d);
                cube.Down = MakeBoxFace(u + d + w, v + d, u + d + w + w, v);

                if (mirror)
                {
                    var tmp = cube.East;
                    cube.East = cube.West;
                    cube.West = tmp;
                    FlipFaceU(ref cube.North);
                    FlipFaceU(ref cube.South);
                    FlipFaceU(ref cube.East);
                    FlipFaceU(ref cube.West);
                    FlipFaceU(ref cube.Up);
                    FlipFaceU(ref cube.Down);
                }
            }
            else if (uvObj is Dictionary<string, object> uvDict)
            {
                cube.North = ParseJsonPerFaceUv(GetDict(uvDict, "north"));
                cube.South = ParseJsonPerFaceUv(GetDict(uvDict, "south"));
                cube.East = ParseJsonPerFaceUv(GetDict(uvDict, "east"));
                cube.West = ParseJsonPerFaceUv(GetDict(uvDict, "west"));
                cube.Up = ParseJsonPerFaceUv(GetDict(uvDict, "up"));
                cube.Down = ParseJsonPerFaceUv(GetDict(uvDict, "down"));
            }
        }

        private static BedrockFaceUv MakeBoxFace(float u1, float v1, float u2, float v2)
        {
            if (Math.Abs(u2 - u1) < 1e-4f || Math.Abs(v2 - v1) < 1e-4f)
                return default(BedrockFaceUv);
            return new BedrockFaceUv
            {
                Enabled = true,
                U1 = u1,
                V1 = v1,
                U2 = u2,
                V2 = v2,
                TextureIndex = 0
            };
        }

        private static void FlipFaceU(ref BedrockFaceUv face)
        {
            if (!face.Enabled) return;
            float t = face.U1;
            face.U1 = face.U2;
            face.U2 = t;
        }

        private static BedrockFaceUv ParseJsonPerFaceUv(Dictionary<string, object> face)
        {
            if (face == null) return default(BedrockFaceUv);
            var uvList = GetList(face, "uv");
            if (uvList == null || uvList.Count < 2) return default(BedrockFaceUv);

            float u1 = ToFloat(uvList[0], 0f);
            float v1 = ToFloat(uvList[1], 0f);
            float u2, v2;

            var uvSize = GetList(face, "uv_size");
            if (uvSize != null && uvSize.Count >= 2)
            {
                u2 = u1 + ToFloat(uvSize[0], 0f);
                v2 = v1 + ToFloat(uvSize[1], 0f);
            }
            else if (uvList.Count >= 4)
            {
                u2 = ToFloat(uvList[2], 0f);
                v2 = ToFloat(uvList[3], 0f);
            }
            else
            {
                return default(BedrockFaceUv);
            }

            return MakeBoxFace(u1, v1, u2, v2);
        }

        private static string ResolvePairedTexturePath(string jsonPath)
        {
            try
            {
                string dir = Path.GetDirectoryName(jsonPath) ?? "";
                string baseName = Path.GetFileNameWithoutExtension(jsonPath);

                // 1. 标准资源包路径: ...\models\entity\foo.json -> ...\textures\entity\foo.png
                string modelsMarker = Path.DirectorySeparatorChar + "models" + Path.DirectorySeparatorChar;
                string texturesMarker = Path.DirectorySeparatorChar + "textures" + Path.DirectorySeparatorChar;
                int idx = jsonPath.IndexOf(modelsMarker, StringComparison.OrdinalIgnoreCase);
                if (idx >= 0)
                {
                    string texCandidate = jsonPath.Substring(0, idx) + texturesMarker +
                                          jsonPath.Substring(idx + modelsMarker.Length);
                    texCandidate = Path.ChangeExtension(texCandidate, ".png");
                    if (File.Exists(texCandidate)) return texCandidate;

                    string texDir = Path.GetDirectoryName(texCandidate);
                    if (!string.IsNullOrEmpty(texDir) && Directory.Exists(texDir))
                    {
                        var prefixMatch = Directory.GetFiles(texDir, baseName + "*.png", SearchOption.TopDirectoryOnly);
                        if (prefixMatch.Length > 0) return prefixMatch[0];
                    }
                }

                // 2. 同目录同名 .png
                string sameDirPng = Path.Combine(dir, baseName + ".png");
                if (File.Exists(sameDirPng)) return sameDirPng;

                // 3. 向上查找 textures\entity 目录
                var cur = new DirectoryInfo(dir);
                for (int i = 0; i < 4 && cur != null; i++)
                {
                    string entityTexDir = Path.Combine(cur.FullName, "textures", "entity");
                    if (Directory.Exists(entityTexDir))
                    {
                        string exact = Path.Combine(entityTexDir, baseName + ".png");
                        if (File.Exists(exact)) return exact;
                        var prefixMatch = Directory.GetFiles(entityTexDir, baseName + "*.png", SearchOption.TopDirectoryOnly);
                        if (prefixMatch.Length > 0) return prefixMatch[0];
                    }
                    cur = cur.Parent;
                }
            }
            catch { }
            return null;
        }

        private static string ResolvePairedAnimationPath(string jsonPath)
        {
            try
            {
                string dir = Path.GetDirectoryName(jsonPath) ?? "";
                string baseName = Path.GetFileNameWithoutExtension(jsonPath);
                if (string.IsNullOrEmpty(baseName)) return null;

                string[] fileCandidates = { baseName + ".animation.json", baseName + ".main.animation.json" };
                string modelsEntityMarker = Path.DirectorySeparatorChar + "models" + Path.DirectorySeparatorChar + "entity" + Path.DirectorySeparatorChar;
                int idx = jsonPath.IndexOf(modelsEntityMarker, StringComparison.OrdinalIgnoreCase);
                if (idx >= 0)
                {
                    string nsRoot = jsonPath.Substring(0, idx);
                    foreach (string fn in fileCandidates)
                    {
                        string p1 = Path.Combine(nsRoot, "animation", fn);
                        if (File.Exists(p1)) return p1;
                        string p2 = Path.Combine(nsRoot, "animations", fn);
                        if (File.Exists(p2)) return p2;
                    }
                }

                var cur = new DirectoryInfo(dir);
                for (int i = 0; i < 4 && cur != null; i++)
                {
                    foreach (string fn in fileCandidates)
                    {
                        string p1 = Path.Combine(cur.FullName, "animation", fn);
                        if (File.Exists(p1)) return p1;
                        string p2 = Path.Combine(cur.FullName, "animations", fn);
                        if (File.Exists(p2)) return p2;
                    }
                    cur = cur.Parent;
                }
            }
            catch { }
            return null;
        }

        private static bool TryReadPngFileHeader(string path, byte[] buffer)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    int total = 0;
                    while (total < 24)
                    {
                        int n = fs.Read(buffer, total, 24 - total);
                        if (n <= 0) return false;
                        total += n;
                    }
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        private static bool TryReadPngSize(byte[] bytes, out int w, out int h)
        {
            w = 0; h = 0;
            if (bytes == null || bytes.Length < 24) return false;
            if (bytes[0] != 0x89 || bytes[1] != 0x50 || bytes[2] != 0x4E || bytes[3] != 0x47) return false;
            w = (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
            h = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
            return w > 0 && h > 0;
        }

        private static bool IsSeparateBedrockModelVariant(string modelDir, string modelBaseName, string varBase)
        {
            if (string.IsNullOrEmpty(modelDir) || string.IsNullOrEmpty(varBase)) return false;
            if (File.Exists(Path.Combine(modelDir, varBase + ".json"))) return true;

            int lastUnderscore = varBase.LastIndexOf('_');
            if (lastUnderscore > 0 && lastUnderscore < varBase.Length - 1)
            {
                bool allDigits = true;
                for (int i = lastUnderscore + 1; i < varBase.Length; i++)
                {
                    if (!char.IsDigit(varBase[i])) { allDigits = false; break; }
                }
                if (allDigits)
                {
                    string stem = varBase.Substring(0, lastUnderscore);
                    if (!string.Equals(stem, modelBaseName, StringComparison.OrdinalIgnoreCase) &&
                        File.Exists(Path.Combine(modelDir, stem + ".json")))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static void CollectBoneMap(BedrockBone bone, Dictionary<string, BedrockBone> map)
        {
            if (bone == null) return;
            if (!string.IsNullOrEmpty(bone.Name) && !map.ContainsKey(bone.Name))
                map[bone.Name] = bone;
            foreach (var child in bone.Children)
                CollectBoneMap(child, map);
        }

        private static void LoadExternalCustomAnimations(string modelPath, BedrockModelData model)
        {
            if (model == null) return;
            try
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "DeskCraft", "animations");
                if (!Directory.Exists(dir)) return;

                string modelStem = Path.GetFileNameWithoutExtension(modelPath ?? "").Trim().ToLowerInvariant();
                var boneByName = new Dictionary<string, BedrockBone>(StringComparer.OrdinalIgnoreCase);
                foreach (var root in model.RootBones)
                    CollectBoneMap(root, boneByName);

                var files = Directory.GetFiles(dir, "*.animation.json");
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                foreach (string file in files)
                {
                    string fileName = Path.GetFileName(file).ToLowerInvariant();
                    bool matchesCommon = fileName.StartsWith("common", StringComparison.Ordinal);
                    bool matchesModel = !string.IsNullOrEmpty(modelStem) &&
                        fileName.StartsWith(modelStem, StringComparison.Ordinal);
                    if (matchesCommon || matchesModel)
                    {
                        LoadBedrockAnimationFile(file, model, boneByName);
                    }
                }
            }
            catch { }
        }

        private static void LoadPairedBedrockAnimations(string jsonPath, BedrockModelData model, Dictionary<string, BedrockBone> boneByName)
        {
            if (model == null) return;
            string animPath = ResolvePairedAnimationPath(jsonPath);
            if (string.IsNullOrEmpty(animPath) || !File.Exists(animPath)) return;
            LoadBedrockAnimationFile(animPath, model, boneByName);
        }

        private static void LoadBedrockAnimationFile(string animPath, BedrockModelData model, Dictionary<string, BedrockBone> boneByName)
        {
            if (model == null || string.IsNullOrEmpty(animPath) || !File.Exists(animPath)) return;

            try
            {
                string animJson = File.ReadAllText(animPath, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(animJson)) return;
                var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                var root = serializer.Deserialize<Dictionary<string, object>>(animJson);
                if (root == null) return;
                var animations = GetDict(root, "animations");
                if (animations == null) return;

                foreach (var kv in animations)
                {
                    string animName = kv.Key;
                    if (string.IsNullOrWhiteSpace(animName)) continue;
                    var animDict = kv.Value as Dictionary<string, object>;
                    if (animDict == null) continue;

                    string loopMode = "once";
                    object loopObj;
                    if (animDict.TryGetValue("loop", out loopObj) && loopObj != null)
                    {
                        if (loopObj is bool lb) loopMode = lb ? "loop" : "once";
                        else loopMode = Convert.ToString(loopObj, CultureInfo.InvariantCulture) ?? "once";
                    }

                    var anim = new BedrockAnimation
                    {
                        Name = animName,
                        Loop = loopMode,
                        Length = Math.Max(0f, GetFloat(animDict, "animation_length", 0f))
                    };

                    var bones = GetDict(animDict, "bones");
                    if (bones != null)
                    {
                        float maxTime = 0f;
                        foreach (var bkv in bones)
                        {
                            string bName = bkv.Key;
                            var bDict = bkv.Value as Dictionary<string, object>;
                            if (string.IsNullOrWhiteSpace(bName) || bDict == null) continue;

                            BedrockBone bone = null;
                            if (boneByName != null) boneByName.TryGetValue(bName, out bone);

                            var track = new BedrockBoneTrack
                            {
                                BoneUuid = bone != null ? bone.Uuid : bName,
                                BoneName = bName
                            };

                            object rotObj, posObj, scaleObj;
                            if (bDict.TryGetValue("rotation", out rotObj))
                                ParseBedrockChannel(rotObj, track.Rotation, 0f, ref maxTime);
                            if (bDict.TryGetValue("position", out posObj))
                                ParseBedrockChannel(posObj, track.Position, 0f, ref maxTime);
                            if (bDict.TryGetValue("scale", out scaleObj))
                                ParseBedrockChannel(scaleObj, track.Scale, 1f, ref maxTime);

                            if (track.Rotation.Count > 0 || track.Position.Count > 0 || track.Scale.Count > 0)
                            {
                                Comparison<BedrockKeyframe> byTime = (a, b) => a.Time.CompareTo(b.Time);
                                track.Rotation.Sort(byTime);
                                track.Position.Sort(byTime);
                                track.Scale.Sort(byTime);
                                anim.TracksByUuid[track.BoneUuid] = track;
                                anim.TracksByName[track.BoneName] = track;
                            }
                        }
                        if (anim.Length <= 1e-4f && maxTime > 0f) anim.Length = maxTime;
                    }

                    model.Animations[anim.Name] = anim;
                }
            }
            catch { }
        }

        private static void ParseBedrockChannel(object channelObj, List<BedrockKeyframe> target, float defaultVal, ref float maxTime)
        {
            if (channelObj == null) return;

            if (channelObj is Dictionary<string, object> timeDict)
            {
                foreach (var tkv in timeDict)
                {
                    float t;
                    if (!float.TryParse(tkv.Key, NumberStyles.Float, CultureInfo.InvariantCulture, out t)) continue;
                    t = Math.Max(0f, t);
                    if (t > maxTime) maxTime = t;

                    object vecObj = tkv.Value;
                    if (vecObj is Dictionary<string, object> keyObj)
                    {
                        if (keyObj.TryGetValue("post", out var postObj)) vecObj = postObj;
                        else if (keyObj.TryGetValue("vector", out var vObj)) vecObj = vObj;
                    }
                    AddBedrockKeyframeFromValue(t, vecObj, target, defaultVal);
                }
                return;
            }

            AddBedrockKeyframeFromValue(0f, channelObj, target, defaultVal);
        }

        private static void AddBedrockKeyframeFromValue(float time, object valObj, List<BedrockKeyframe> target, float defaultVal)
        {
            if (valObj == null) return;

            string xExpr = null, yExpr = null, zExpr = null;
            if (valObj is IList list && list.Count >= 3)
            {
                xExpr = ExprToString(list[0], defaultVal);
                yExpr = ExprToString(list[1], defaultVal);
                zExpr = ExprToString(list[2], defaultVal);
            }
            else if (valObj is string || valObj is int || valObj is long || valObj is float || valObj is double || valObj is decimal)
            {
                string s = ExprToString(valObj, defaultVal);
                xExpr = s; yExpr = s; zExpr = s;
            }
            else
            {
                return;
            }

            var kf = new BedrockKeyframe
            {
                Time = time,
                XExpr = xExpr,
                YExpr = yExpr,
                ZExpr = zExpr
            };
            float cx, cy, cz;
            if (TryParseFloat(xExpr, out cx) && TryParseFloat(yExpr, out cy) && TryParseFloat(zExpr, out cz))
            {
                kf.HasConst = true;
                kf.X = cx;
                kf.Y = cy;
                kf.Z = cz;
            }
            target.Add(kf);
        }

        private static string ExprToString(object v, float defaultVal)
        {
            if (v == null) return defaultVal.ToString(CultureInfo.InvariantCulture);
            if (v is string s) return s;
            return Convert.ToString(v, CultureInfo.InvariantCulture) ?? defaultVal.ToString(CultureInfo.InvariantCulture);
        }

        private static void ApplyDefaultAnimationVisibility(string jsonPath, Dictionary<string, BedrockBone> boneByName)
        {
            if (boneByName == null || boneByName.Count == 0) return;
            string animPath = ResolvePairedAnimationPath(jsonPath);
            if (string.IsNullOrEmpty(animPath) || !File.Exists(animPath)) return;

            try
            {
                string animJson = File.ReadAllText(animPath, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(animJson)) return;
                var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                var root = serializer.Deserialize<Dictionary<string, object>>(animJson);
                if (root == null) return;
                var animations = GetDict(root, "animations");
                if (animations == null) return;

                foreach (var kv in animations)
                {
                    string animName = kv.Key ?? "";
                    if (!animName.StartsWith("parallel", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(animName, "idle", StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(animName, "main", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var animDict = kv.Value as Dictionary<string, object>;
                    if (animDict == null) continue;
                    var bones = GetDict(animDict, "bones");
                    if (bones == null) continue;

                    foreach (var bkv in bones)
                    {
                        BedrockBone bone;
                        if (!boneByName.TryGetValue(bkv.Key, out bone)) continue;
                        var bDict = bkv.Value as Dictionary<string, object>;
                        if (bDict == null) continue;

                        object scaleObj;
                        if (bDict.TryGetValue("scale", out scaleObj) && IsDefaultScaleHidden(scaleObj))
                        {
                            bone.Visible = false;
                        }
                    }
                }
            }
            catch { }
        }

        private static bool IsDefaultScaleHidden(object scaleObj)
        {
            if (scaleObj == null) return false;

            if (scaleObj is string expr)
            {
                float val;
                return TryEvalSimpleMolang(expr, out val) && Math.Abs(val) < 1e-3f;
            }

            if (scaleObj is ArrayList arr)
            {
                if (arr.Count >= 3)
                {
                    return IsScalarZero(arr[0]) && IsScalarZero(arr[1]) && IsScalarZero(arr[2]);
                }
                if (arr.Count == 1)
                {
                    return IsScalarZero(arr[0]);
                }
                return false;
            }

            if (scaleObj is Dictionary<string, object> dict)
            {
                object kf = null;
                if (!dict.TryGetValue("0.0", out kf) && !dict.TryGetValue("0", out kf))
                {
                    foreach (var kv in dict)
                    {
                        kf = kv.Value;
                        break;
                    }
                }
                if (kf is Dictionary<string, object> kfDict && kfDict.TryGetValue("post", out var postVal))
                {
                    kf = postVal;
                }
                return IsDefaultScaleHidden(kf);
            }

            return IsScalarZero(scaleObj);
        }

        private static bool IsScalarZero(object obj)
        {
            if (obj == null) return false;
            if (obj is string s)
            {
                float v;
                return TryEvalSimpleMolang(s, out v) && Math.Abs(v) < 1e-3f;
            }
            float f = ToFloat(obj, 1f);
            return Math.Abs(f) < 1e-3f;
        }

        private static bool TryEvalSimpleMolang(string expr, out float result)
        {
            result = 1f;
            if (string.IsNullOrWhiteSpace(expr)) return false;

            string s = expr.Trim().ToLowerInvariant()
                .Replace("query.health", "20")
                .Replace("q.health", "20")
                .Replace("query.max_health", "20")
                .Replace("q.max_health", "20")
                .Replace("query.is_sitting", "0")
                .Replace("q.is_sitting", "0")
                .Replace("query.is_sleeping", "0")
                .Replace("q.is_sleeping", "0")
                .Replace("query.is_swimming", "0")
                .Replace("q.is_swimming", "0")
                .Replace("query.is_sneaking", "0")
                .Replace("q.is_sneaking", "0")
                .Replace("query.is_riding", "0")
                .Replace("q.is_riding", "0")
                .Replace("query.is_in_water", "0")
                .Replace("q.is_in_water", "0");

            // 简单三元运算符 cond ? trueVal : falseVal（支持嵌套）
            int qIdx = s.IndexOf('?');
            if (qIdx > 0)
            {
                int depth = 0, cIdx = -1;
                for (int i = qIdx + 1; i < s.Length; i++)
                {
                    if (s[i] == '?') depth++;
                    else if (s[i] == ':')
                    {
                        if (depth == 0) { cIdx = i; break; }
                        depth--;
                    }
                }
                if (cIdx > qIdx)
                {
                    string cond = s.Substring(0, qIdx).Trim();
                    string tPart = s.Substring(qIdx + 1, cIdx - qIdx - 1).Trim();
                    string fPart = s.Substring(cIdx + 1).Trim();
                    bool condVal;
                    if (TryEvalCondition(cond, out condVal))
                    {
                        return TryEvalSimpleMolang(condVal ? tPart : fPart, out result);
                    }
                }
                return false;
            }

            return TryEvalArithmetic(s, out result);
        }

        private static bool TryEvalCondition(string cond, out bool result)
        {
            result = false;
            string[] ops = { "<=", ">=", "==", "!=", "<", ">" };
            foreach (string op in ops)
            {
                int idx = cond.IndexOf(op, StringComparison.Ordinal);
                if (idx > 0)
                {
                    float lhs, rhs;
                    if (!TryEvalArithmetic(cond.Substring(0, idx), out lhs) ||
                        !TryEvalArithmetic(cond.Substring(idx + op.Length), out rhs))
                        return false;

                    switch (op)
                    {
                        case "<=": result = lhs <= rhs; return true;
                        case ">=": result = lhs >= rhs; return true;
                        case "==": result = Math.Abs(lhs - rhs) < 1e-4f; return true;
                        case "!=": result = Math.Abs(lhs - rhs) >= 1e-4f; return true;
                        case "<": result = lhs < rhs; return true;
                        case ">": result = lhs > rhs; return true;
                    }
                }
            }
            float v;
            if (TryEvalArithmetic(cond, out v))
            {
                result = Math.Abs(v) >= 1e-4f;
                return true;
            }
            return false;
        }

        private static bool TryEvalArithmetic(string expr, out float value)
        {
            value = 0f;
            if (string.IsNullOrWhiteSpace(expr)) return false;
            string s = expr.Replace(" ", "");
            int pos = 0;
            if (!TryParseAddSub(s, ref pos, out value)) return false;
            return pos == s.Length;
        }

        private static bool TryParseAddSub(string s, ref int pos, out float value)
        {
            if (!TryParseMulDiv(s, ref pos, out value)) return false;
            while (pos < s.Length && (s[pos] == '+' || s[pos] == '-'))
            {
                char op = s[pos++];
                float rhs;
                if (!TryParseMulDiv(s, ref pos, out rhs)) return false;
                value = op == '+' ? value + rhs : value - rhs;
            }
            return true;
        }

        private static bool TryParseMulDiv(string s, ref int pos, out float value)
        {
            if (!TryParseAtom(s, ref pos, out value)) return false;
            while (pos < s.Length && (s[pos] == '*' || s[pos] == '/'))
            {
                char op = s[pos++];
                float rhs;
                if (!TryParseAtom(s, ref pos, out rhs)) return false;
                if (op == '*') value *= rhs;
                else if (Math.Abs(rhs) > 1e-6f) value /= rhs;
                else return false;
            }
            return true;
        }

        private static bool TryParseAtom(string s, ref int pos, out float value)
        {
            value = 0f;
            if (pos >= s.Length) return false;
            if (s[pos] == '(')
            {
                pos++;
                if (!TryParseAddSub(s, ref pos, out value)) return false;
                if (pos >= s.Length || s[pos] != ')') return false;
                pos++;
                return true;
            }
            int start = pos;
            if (s[pos] == '-' || s[pos] == '+') pos++;
            while (pos < s.Length && (char.IsDigit(s[pos]) || s[pos] == '.')) pos++;
            if (pos == start) return false;
            return float.TryParse(s.Substring(start, pos - start), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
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

        private static BedrockBone ParseBone(Dictionary<string, object> dict, Dictionary<string, BedrockCube> cubeMap, int depth = 0)
        {
            if (depth > 64) return null;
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
                        var subBone = ParseBone(subDict, cubeMap, depth + 1);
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
            return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                && !float.IsNaN(value) && !float.IsInfinity(value);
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
            try
            {
                float f = Convert.ToSingle(v, CultureInfo.InvariantCulture);
                return (float.IsNaN(f) || float.IsInfinity(f)) ? fallback : f;
            }
            catch { return fallback; }
        }

        private static int ToInt(object v, int fallback)
        {
            if (v == null) return fallback;
            try { return Convert.ToInt32(v, CultureInfo.InvariantCulture); } catch { return fallback; }
        }
    }
}
