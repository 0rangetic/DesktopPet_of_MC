using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace DesktopPet.Wpf
{
    /// <summary>
    /// 原版 Minecraft blockstates/*.json + models/block/*.json 通用模型解析器。
    /// 若资源目录中存在 blockstates 与 models/block，则按方块状态自动解析几何与主贴图；
    /// 否则返回 false，由内置几何回退接管。
    /// </summary>
    internal sealed class MinecraftBlockModelLoader
    {
        private sealed class ParsedModel
        {
            public Dictionary<string, string> Textures = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public List<ModelElement> Elements = new List<ModelElement>();
        }

        private sealed class ModelElement
        {
            public float Fx, Fy, Fz;
            public float Tx, Ty, Tz;
            public float RotX, RotY, RotZ;
            public bool HasRotation;
        }

        private readonly JavaScriptSerializer serializer = new JavaScriptSerializer();
        private readonly Dictionary<string, Dictionary<string, object>> blockstateCache =
            new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ParsedModel> modelCache =
            new Dictionary<string, ParsedModel>(StringComparer.OrdinalIgnoreCase);

        private string blockstatesDir = "";
        private string modelsBlockDir = "";

        public bool HasJsonModels
        {
            get
            {
                return !string.IsNullOrEmpty(blockstatesDir) &&
                       !string.IsNullOrEmpty(modelsBlockDir) &&
                       Directory.Exists(blockstatesDir) &&
                       Directory.Exists(modelsBlockDir);
            }
        }

        public void SetAssetRootFromBlockTextureDir(string blockTexDir)
        {
            string nextStates = "";
            string nextModels = "";

            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(blockTexDir))
            {
                try
                {
                    string basePath = blockTexDir.Trim();
                    if (basePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        string zipDir = Path.GetDirectoryName(basePath);
                        if (!string.IsNullOrEmpty(zipDir))
                        {
                            candidates.Add(zipDir);
                            string zipParent = Path.GetFullPath(Path.Combine(zipDir, ".."));
                            candidates.Add(zipParent);
                        }
                    }
                    else
                    {
                        string parent1 = Path.GetFullPath(Path.Combine(basePath, ".."));
                        candidates.Add(parent1);
                        string parent2 = Path.GetFullPath(Path.Combine(basePath, "..", ".."));
                        candidates.Add(parent2);
                    }
                }
                catch { }
            }
            string appAssets = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "assets");
            candidates.Add(appAssets);

            foreach (string root in candidates)
            {
                string bs = Path.Combine(root, "blockstates");
                string mb = Path.Combine(root, "models", "block");
                if (Directory.Exists(bs) && Directory.Exists(mb))
                {
                    nextStates = bs;
                    nextModels = mb;
                    break;
                }
            }

            if (!string.Equals(blockstatesDir, nextStates, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(modelsBlockDir, nextModels, StringComparison.OrdinalIgnoreCase))
            {
                blockstatesDir = nextStates;
                modelsBlockDir = nextModels;
                blockstateCache.Clear();
                modelCache.Clear();
            }
        }

        public bool TryResolve(LitematicBlock block, out BlockGeometryResult geom, out string primaryTexName)
        {
            geom = default(BlockGeometryResult);
            primaryTexName = null;
            if (!HasJsonModels || block == null || string.IsNullOrWhiteSpace(block.Name)) return false;

            string id = StripNs(block.Name);
            var bs = LoadBlockstate(id);
            if (bs == null) return false;

            var applied = new List<Tuple<string, int, int>>();
            object variantsObj;
            if (bs.TryGetValue("variants", out variantsObj))
            {
                var variants = variantsObj as Dictionary<string, object>;
                if (variants != null)
                {
                    object matched = MatchVariant(variants, block);
                    CollectApplyEntries(matched, applied);
                }
            }

            object multipartObj;
            if (applied.Count == 0 && bs.TryGetValue("multipart", out multipartObj))
            {
                var parts = multipartObj as object[];
                if (parts != null)
                {
                    foreach (var pObj in parts)
                    {
                        var mp = pObj as Dictionary<string, object>;
                        if (mp == null) continue;
                        object whenObj;
                        if (mp.TryGetValue("when", out whenObj) && !MatchWhen(whenObj as Dictionary<string, object>, block))
                            continue;
                        object applyObj;
                        if (mp.TryGetValue("apply", out applyObj))
                            CollectApplyEntries(applyObj, applied);
                    }
                }
            }

            if (applied.Count == 0) return false;

            var outParts = new List<BlockBoxPart>();
            string firstTex = null;

            foreach (var entry in applied)
            {
                var model = LoadResolvedModel(entry.Item1, 0);
                if (model == null) continue;

                if (string.IsNullOrEmpty(firstTex))
                    firstTex = PickPrimaryTexture(model.Textures);

                float rxState = entry.Item2 * (float)(Math.PI / 180.0);
                float ryState = -entry.Item3 * (float)(Math.PI / 180.0);
                bool hasStateRot = entry.Item2 != 0 || entry.Item3 != 0;

                foreach (var el in model.Elements)
                {
                    float cx = (el.Fx + el.Tx) * 0.5f / 16f;
                    float cy = (el.Fy + el.Ty) * 0.5f / 16f;
                    float cz = (el.Fz + el.Tz) * 0.5f / 16f;
                    float sx = Math.Max(0.01f, Math.Abs(el.Tx - el.Fx) / 16f);
                    float sy = Math.Max(0.01f, Math.Abs(el.Ty - el.Fy) / 16f);
                    float sz = Math.Max(0.01f, Math.Abs(el.Tz - el.Fz) / 16f);

                    float px = cx - 0.5f;
                    float py = cy - 0.5f;
                    float pz = cz - 0.5f;

                    if (entry.Item2 != 0)
                    {
                        float c = (float)Math.Cos(rxState), s = (float)Math.Sin(rxState);
                        float ny = py * c - pz * s;
                        float nz = py * s + pz * c;
                        py = ny; pz = nz;
                    }
                    if (entry.Item3 != 0)
                    {
                        float c = (float)Math.Cos(ryState), s = (float)Math.Sin(ryState);
                        float nx = px * c + pz * s;
                        float nz = -px * s + pz * c;
                        px = nx; pz = nz;
                    }

                    outParts.Add(new BlockBoxPart
                    {
                        Cx = px + 0.5f,
                        Cy = py + 0.5f,
                        Cz = pz + 0.5f,
                        Sx = sx,
                        Sy = sy,
                        Sz = sz,
                        RotX = el.RotX + rxState,
                        RotY = el.RotY + ryState,
                        RotZ = el.RotZ,
                        HasRotation = el.HasRotation || hasStateRot
                    });
                }
            }

            if (outParts.Count == 0) return false;

            bool transparent = MinecraftBlockGeometry.IsTransparentMaterial(id);
            bool emissive = MinecraftBlockGeometry.IsEmissiveMaterial(id);
            bool isFullCube = !transparent && outParts.Count == 1 &&
                              outParts[0].Sx >= 0.999f && outParts[0].Sy >= 0.999f && outParts[0].Sz >= 0.999f;

            geom = new BlockGeometryResult
            {
                Parts = outParts.ToArray(),
                IsFullCube = isFullCube,
                IsTransparent = transparent,
                IsEmissive = emissive
            };
            primaryTexName = firstTex;
            return true;
        }

        private Dictionary<string, object> LoadBlockstate(string id)
        {
            Dictionary<string, object> cached;
            if (blockstateCache.TryGetValue(id, out cached)) return cached;

            string file = Path.Combine(blockstatesDir, id + ".json");
            Dictionary<string, object> result = null;
            if (File.Exists(file))
            {
                try
                {
                    result = serializer.DeserializeObject(File.ReadAllText(file, Encoding.UTF8)) as Dictionary<string, object>;
                }
                catch { }
            }
            blockstateCache[id] = result;
            return result;
        }

        private ParsedModel LoadResolvedModel(string modelRef, int depth)
        {
            if (string.IsNullOrWhiteSpace(modelRef) || depth > 16) return null;
            string cleanRef = StripModelNs(modelRef);

            ParsedModel cached;
            if (modelCache.TryGetValue(cleanRef, out cached)) return cached;

            string file = Path.Combine(modelsBlockDir, cleanRef + ".json");
            if (!File.Exists(file))
            {
                modelCache[cleanRef] = null;
                return null;
            }

            try
            {
                var dict = serializer.DeserializeObject(File.ReadAllText(file, Encoding.UTF8)) as Dictionary<string, object>;
                if (dict == null) return null;

                var merged = new ParsedModel();
                object parentObj;
                if (dict.TryGetValue("parent", out parentObj) && parentObj != null)
                {
                    var parent = LoadResolvedModel(Convert.ToString(parentObj), depth + 1);
                    if (parent != null)
                    {
                        foreach (var kv in parent.Textures)
                            merged.Textures[kv.Key] = kv.Value;
                        merged.Elements.AddRange(parent.Elements);
                    }
                }

                object texObj;
                if (dict.TryGetValue("textures", out texObj))
                {
                    var texDict = texObj as Dictionary<string, object>;
                    if (texDict != null)
                    {
                        foreach (var kv in texDict)
                        {
                            if (kv.Value != null)
                                merged.Textures[kv.Key] = Convert.ToString(kv.Value);
                        }
                    }
                }

                object elemObj;
                if (dict.TryGetValue("elements", out elemObj))
                {
                    var arr = elemObj as object[];
                    if (arr != null)
                    {
                        merged.Elements.Clear();
                        foreach (var e in arr)
                        {
                            var ed = e as Dictionary<string, object>;
                            if (ed == null) continue;
                            float[] from = ReadVec3(ed, "from");
                            float[] to = ReadVec3(ed, "to");
                            if (from == null || to == null) continue;

                            var el = new ModelElement
                            {
                                Fx = from[0], Fy = from[1], Fz = from[2],
                                Tx = to[0], Ty = to[1], Tz = to[2]
                            };

                            object rotObj;
                            if (ed.TryGetValue("rotation", out rotObj))
                            {
                                var rd = rotObj as Dictionary<string, object>;
                                if (rd != null)
                                {
                                    string axis = rd.ContainsKey("axis") ? Convert.ToString(rd["axis"]) : "";
                                    float ang = rd.ContainsKey("angle") ? Convert.ToSingle(rd["angle"], CultureInfo.InvariantCulture) : 0f;
                                    float rad = ang * (float)(Math.PI / 180.0);
                                    if (axis == "x") { el.RotX = rad; el.HasRotation = true; }
                                    else if (axis == "y") { el.RotY = -rad; el.HasRotation = true; }
                                    else if (axis == "z") { el.RotZ = rad; el.HasRotation = true; }
                                }
                            }
                            merged.Elements.Add(el);
                        }
                    }
                }

                modelCache[cleanRef] = merged;
                return merged;
            }
            catch
            {
                modelCache[cleanRef] = null;
                return null;
            }
        }

        private static object MatchVariant(Dictionary<string, object> variants, LitematicBlock block)
        {
            object fallback = null;
            foreach (var kv in variants)
            {
                if (string.IsNullOrEmpty(kv.Key))
                {
                    fallback = kv.Value;
                    continue;
                }
                bool allMatch = true;
                string[] pairs = kv.Key.Split(',');
                foreach (string pair in pairs)
                {
                    int eq = pair.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = pair.Substring(0, eq).Trim();
                    string v = pair.Substring(eq + 1).Trim();
                    if (!string.Equals(block.GetProp(k), v, StringComparison.OrdinalIgnoreCase))
                    {
                        allMatch = false;
                        break;
                    }
                }
                if (allMatch) return kv.Value;
            }
            return fallback;
        }

        private static bool MatchWhen(Dictionary<string, object> when, LitematicBlock block)
        {
            if (when == null) return true;
            object orObj;
            if (when.TryGetValue("OR", out orObj))
            {
                var arr = orObj as object[];
                if (arr != null)
                {
                    foreach (var sub in arr)
                    {
                        if (MatchWhen(sub as Dictionary<string, object>, block)) return true;
                    }
                    return false;
                }
            }

            foreach (var kv in when)
            {
                if (kv.Key == "OR") continue;
                string expected = Convert.ToString(kv.Value) ?? "";
                string actual = block.GetProp(kv.Key) ?? "";
                bool ok = false;
                foreach (string opt in expected.Split('|'))
                {
                    if (string.Equals(actual, opt.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        ok = true;
                        break;
                    }
                }
                if (!ok) return false;
            }
            return true;
        }

        private static void CollectApplyEntries(object applyObj, List<Tuple<string, int, int>> output)
        {
            if (applyObj == null) return;
            var arr = applyObj as object[];
            if (arr != null && arr.Length > 0)
            {
                AddSingleApply(arr[0] as Dictionary<string, object>, output);
                return;
            }
            AddSingleApply(applyObj as Dictionary<string, object>, output);
        }

        private static int SafeToInt(object v)
        {
            if (v == null) return 0;
            if (v is int i) return i;
            if (v is long l) return (int)l;
            if (v is double d && !double.IsNaN(d) && !double.IsInfinity(d)) return (int)Math.Round(d);
            int parsed;
            return int.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed) ? parsed : 0;
        }

        private static void AddSingleApply(Dictionary<string, object> dict, List<Tuple<string, int, int>> output)
        {
            if (dict == null) return;
            object modelObj;
            if (!dict.TryGetValue("model", out modelObj) || modelObj == null) return;
            int x = dict.ContainsKey("x") ? SafeToInt(dict["x"]) : 0;
            int y = dict.ContainsKey("y") ? SafeToInt(dict["y"]) : 0;
            output.Add(Tuple.Create(Convert.ToString(modelObj), x, y));
        }

        private static string PickPrimaryTexture(Dictionary<string, string> textures)
        {
            if (textures == null || textures.Count == 0) return null;
            string[] preferred = { "all", "side", "front", "top", "texture", "particle" };
            foreach (string key in preferred)
            {
                string val;
                if (textures.TryGetValue(key, out val))
                {
                    string resolved = ResolveTexVar(textures, val);
                    if (!string.IsNullOrEmpty(resolved)) return resolved;
                }
            }
            foreach (var kv in textures)
            {
                string resolved = ResolveTexVar(textures, kv.Value);
                if (!string.IsNullOrEmpty(resolved)) return resolved;
            }
            return null;
        }

        private static string ResolveTexVar(Dictionary<string, string> textures, string val)
        {
            for (int i = 0; i < 8 && !string.IsNullOrEmpty(val); i++)
            {
                if (!val.StartsWith("#", StringComparison.Ordinal))
                {
                    string clean = val.Replace("minecraft:", "").Trim();
                    if (clean.StartsWith("block/", StringComparison.OrdinalIgnoreCase))
                        clean = clean.Substring(6);
                    return clean;
                }
                string nextKey = val.Substring(1);
                if (!textures.TryGetValue(nextKey, out val)) return null;
            }
            return null;
        }

        private static float[] ReadVec3(Dictionary<string, object> dict, string key)
        {
            object obj;
            if (!dict.TryGetValue(key, out obj)) return null;
            var arr = obj as object[];
            if (arr == null || arr.Length < 3) return null;
            return new[]
            {
                Convert.ToSingle(arr[0], CultureInfo.InvariantCulture),
                Convert.ToSingle(arr[1], CultureInfo.InvariantCulture),
                Convert.ToSingle(arr[2], CultureInfo.InvariantCulture)
            };
        }

        private static string StripNs(string name)
        {
            int colon = name.IndexOf(':');
            return (colon >= 0 ? name.Substring(colon + 1) : name).Trim().ToLowerInvariant();
        }

        private static string StripModelNs(string modelRef)
        {
            string s = modelRef.Replace("minecraft:", "").Trim();
            if (s.StartsWith("block/", StringComparison.OrdinalIgnoreCase))
                s = s.Substring(6);
            return s;
        }
    }
}
