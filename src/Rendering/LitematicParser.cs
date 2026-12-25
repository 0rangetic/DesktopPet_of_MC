using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace DesktopPet.Wpf
{
    internal sealed class LitematicBlock
    {
        public static readonly IReadOnlyDictionary<string, string> EmptyProperties =
            new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

        public int X, Y, Z;
        public string Name;
        public IReadOnlyDictionary<string, string> Properties = EmptyProperties;
        public string StateKey = "";

        public string GetProp(string key, string defaultValue = "")
        {
            if (string.IsNullOrEmpty(key) || Properties == null) return defaultValue;
            string val;
            return Properties.TryGetValue(key, out val) && !string.IsNullOrEmpty(val) ? val : defaultValue;
        }
    }

    internal sealed class LitematicArmorStand
    {
        public float X, Y, Z;
        public float YawRad;
        public string Name = "";
        public int? NumericSlot;
        public string SlotKey = "1";
    }

    internal sealed class LitematicModel
    {
        public string FilePath;
        public string Name;
        public int SizeX, SizeY, SizeZ;
        public List<LitematicBlock> Blocks = new List<LitematicBlock>();
        public Dictionary<long, LitematicBlock> BlockLookup = new Dictionary<long, LitematicBlock>();
        public HashSet<long> SolidLookup = new HashSet<long>();
        public List<LitematicArmorStand> ArmorStands = new List<LitematicArmorStand>();
        public bool HasArmorStand;
        public float AnchorX, AnchorY, AnchorZ;
        public float AnchorYawRad;
        public string ArmorStandName = "";

        public string Summary
        {
            get
            {
                string anchor;
                if (ArmorStands != null && ArmorStands.Count > 1)
                {
                    var names = new List<string>(ArmorStands.Count);
                    foreach (var s in ArmorStands) names.Add(s.SlotKey);
                    anchor = "检测到 " + ArmorStands.Count + " 个同框盔甲架 [" + string.Join(", ", names.ToArray()) + "]";
                }
                else if (HasArmorStand)
                {
                    anchor = string.IsNullOrEmpty(ArmorStandName) ? "已按盔甲架精准定位" : "盔甲架 [" + ArmorStandName + "] 定位";
                }
                else
                {
                    anchor = "自动居中定位";
                }
                return SizeX + "×" + SizeY + "×" + SizeZ + " · " + Blocks.Count + " 块方块 · " + anchor;
            }
        }

        public static long PackCoord(int x, int y, int z)
        {
            return ((long)(x + 32768) & 0xFFFFFFFFL) << 32
                 | (((long)(y + 32768) & 0xFFFFL) << 16)
                 | ((long)(z + 32768) & 0xFFFFL);
        }
    }

    /// <summary>
    /// 纯 C# 轻量级 Litematica (.litematic) 投影解析器：
    /// 支持 GZip + NBT 全类型解析、负维度区域偏移、6x6x6 尺寸校验与盔甲架锚点识别。
    /// </summary>
    internal static class LitematicParser
    {
        public const int MaxDimension = 64;

        public static LitematicModel Load(string filePath, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                error = "投影文件不存在。";
                return null;
            }

            if (string.Equals(Path.GetExtension(filePath), ".json", StringComparison.OrdinalIgnoreCase))
            {
                return LoadHomeSnapshotJson(filePath, out error);
            }

            try
            {
                byte[] raw;
                using (var fs = File.OpenRead(filePath))
                using (var gz = new GZipStream(fs, CompressionMode.Decompress))
                {
                    raw = DesktopPetAiService.ReadBytesBounded(gz, 64 * 1024 * 1024);
                }

                var reader = new NbtReader(raw);
                var root = reader.ReadRoot();
                if (root == null)
                {
                    error = "无效的 NBT 投影文件。";
                    return null;
                }

                var model = new LitematicModel { FilePath = filePath, Name = Path.GetFileNameWithoutExtension(filePath) };
                var meta = GetCompound(root, "Metadata");
                if (meta != null)
                {
                    string metaName = GetString(meta, "Name");
                    if (!string.IsNullOrWhiteSpace(metaName)) model.Name = metaName;
                    var enc = GetCompound(meta, "EnclosingSize");
                    if (enc != null)
                    {
                        model.SizeX = Math.Abs(GetInt(enc, "x"));
                        model.SizeY = Math.Abs(GetInt(enc, "y"));
                        model.SizeZ = Math.Abs(GetInt(enc, "z"));
                    }
                }

                var regions = GetCompound(root, "Regions");
                if (regions == null || regions.Count == 0)
                {
                    error = "投影文件中没有找到任何方块区域 (Regions)。";
                    return null;
                }

                int minX = int.MaxValue, minY = int.MaxValue, minZ = int.MaxValue;
                int maxX = int.MinValue, maxY = int.MinValue, maxZ = int.MinValue;
                var rawStands = new List<Tuple<int, LitematicArmorStand>>();
                int standSeq = 0;

                foreach (var kv in regions)
                {
                    var reg = kv.Value as Dictionary<string, object>;
                    if (reg == null) continue;

                    var sz = GetCompound(reg, "Size");
                    var pos = GetCompound(reg, "Position");
                    if (sz == null) continue;

                    int sx = GetInt(sz, "x"), sy = GetInt(sz, "y"), szz = GetInt(sz, "z");
                    if (sx == int.MinValue || sy == int.MinValue || szz == int.MinValue) continue;
                    int ax = Math.Abs(sx), ay = Math.Abs(sy), az = Math.Abs(szz);
                    if (ax == 0 || ay == 0 || az == 0) continue;
                    long volume = (long)ax * ay * az;
                    if (volume > 2_000_000L)
                    {
                        error = "投影区域体积过大。";
                        return null;
                    }

                    int px = pos != null ? GetInt(pos, "x") : 0;
                    int py = pos != null ? GetInt(pos, "y") : 0;
                    int pz = pos != null ? GetInt(pos, "z") : 0;
                    int ox = px + (sx < 0 ? sx + 1 : 0);
                    int oy = py + (sy < 0 ? sy + 1 : 0);
                    int oz = pz + (szz < 0 ? szz + 1 : 0);

                    var palette = GetList(reg, "BlockStatePalette");
                    var states = reg.ContainsKey("BlockStates") ? reg["BlockStates"] as long[] : null;
                    if (palette != null && states != null && palette.Count > 0)
                    {
                        var parsedPalette = new ParsedPaletteEntry[palette.Count];
                        for (int pi = 0; pi < palette.Count; pi++)
                            parsedPalette[pi] = ParsePaletteEntry(palette[pi] as Dictionary<string, object>);

                        int bits = Math.Max(2, BitLength(palette.Count - 1));
                        ulong mask = (1UL << bits) - 1UL;

                        for (long idx = 0; idx < volume; idx++)
                        {
                            long bitIdx = idx * bits;
                            long longIdx = bitIdx >> 6;
                            int bitOff = (int)(bitIdx & 63);
                            if (longIdx < 0 || longIdx >= states.Length) break;

                            ulong val = unchecked((ulong)states[longIdx]) >> bitOff;
                            if (bitOff + bits > 64 && longIdx + 1 < states.Length)
                                val |= unchecked((ulong)states[longIdx + 1]) << (64 - bitOff);

                            int pIdx = (int)(val & mask);
                            if (pIdx < 0 || pIdx >= parsedPalette.Length) continue;

                            var pe = parsedPalette[pIdx];
                            string bName = pe.Name;
                            if (string.IsNullOrEmpty(bName) ||
                                bName == "minecraft:air" || bName == "minecraft:cave_air" || bName == "minecraft:void_air" ||
                                bName == "minecraft:barrier" || bName == "minecraft:structure_void" || bName == "minecraft:light")
                                continue;

                            int lx = (int)(idx % ax);
                            int lz = (int)((idx / ax) % az);
                            int ly = (int)(idx / ((long)ax * az));
                            int wx = ox + lx, wy = oy + ly, wz = oz + lz;

                            var block = new LitematicBlock
                            {
                                X = wx,
                                Y = wy,
                                Z = wz,
                                Name = bName,
                                Properties = pe.Properties,
                                StateKey = pe.StateKey
                            };
                            long packed = LitematicModel.PackCoord(wx, wy, wz);
                            model.Blocks.Add(block);
                            model.BlockLookup[packed] = block;
                            if (IsFullOpaqueCube(block)) model.SolidLookup.Add(packed);

                            if (wx < minX) minX = wx; if (wx > maxX) maxX = wx;
                            if (wy < minY) minY = wy; if (wy > maxY) maxY = wy;
                            if (wz < minZ) minZ = wz; if (wz > maxZ) maxZ = wz;
                        }
                    }

                    // 查找全部盔甲架实体锚点（支持多角色同框）
                    var entities = GetList(reg, "Entities");
                    if (entities != null)
                    {
                        foreach (var item in entities)
                        {
                            var ent = item as Dictionary<string, object>;
                            if (ent == null) continue;
                            string eid = GetString(ent, "id") ?? "";
                            if (eid.IndexOf("armor_stand", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                var epos = GetList(ent, "Pos");
                                if (epos != null && epos.Count >= 3)
                                {
                                    float yawRad = 0f;
                                    var erot = GetList(ent, "Rotation");
                                    if (erot != null && erot.Count >= 1)
                                    {
                                        // MC Yaw: 0=+Z(南), 90=-X(西), 180=-Z(北), -90=+X(东)
                                        float yawDeg = Convert.ToSingle(erot[0]);
                                        yawRad = (float)(-yawDeg * Math.PI / 180.0);
                                    }
                                    string cname = ParseArmorStandCustomName(ent);
                                    int parsedNum;
                                    int? numSlot = null;
                                    if (!string.IsNullOrWhiteSpace(cname) &&
                                        int.TryParse(cname.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out parsedNum))
                                    {
                                        numSlot = parsedNum;
                                    }
                                    rawStands.Add(Tuple.Create(standSeq++, new LitematicArmorStand
                                    {
                                        X = Convert.ToSingle(epos[0]) + px,
                                        Y = Convert.ToSingle(epos[1]) + py,
                                        Z = Convert.ToSingle(epos[2]) + pz,
                                        YawRad = yawRad,
                                        Name = cname ?? "",
                                        NumericSlot = numSlot
                                    }));
                                }
                            }
                        }
                    }
                }

                if (model.Blocks.Count == 0)
                {
                    error = "投影中没有包含任何可见方块。";
                    return null;
                }

                model.SizeX = Math.Max(model.SizeX, maxX - minX + 1);
                model.SizeY = Math.Max(model.SizeY, maxY - minY + 1);
                model.SizeZ = Math.Max(model.SizeZ, maxZ - minZ + 1);

                if (rawStands.Count > 0)
                {
                    // 排序：纯数字命名牌按整数升序排前面，其余按出现顺序排后面
                    rawStands.Sort((a, b) =>
                    {
                        bool aNum = a.Item2.NumericSlot.HasValue;
                        bool bNum = b.Item2.NumericSlot.HasValue;
                        if (aNum && bNum)
                        {
                            int cmp = a.Item2.NumericSlot.Value.CompareTo(b.Item2.NumericSlot.Value);
                            return cmp != 0 ? cmp : a.Item1.CompareTo(b.Item1);
                        }
                        if (aNum) return -1;
                        if (bNum) return 1;
                        return a.Item1.CompareTo(b.Item1);
                    });

                    var usedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    float sumX = 0f, sumZ = 0f, minStandY = float.MaxValue;
                    for (int i = 0; i < rawStands.Count; i++)
                    {
                        var st = rawStands[i].Item2;
                        string baseKey = !string.IsNullOrWhiteSpace(st.Name)
                            ? st.Name.Trim()
                            : (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                        string key = baseKey;
                        int dup = 2;
                        while (usedKeys.Contains(key))
                        {
                            key = baseKey + "#" + dup;
                            dup++;
                        }
                        usedKeys.Add(key);
                        st.SlotKey = key;
                        model.ArmorStands.Add(st);
                        sumX += st.X;
                        sumZ += st.Z;
                        if (st.Y < minStandY) minStandY = st.Y;
                    }

                    model.HasArmorStand = true;
                    model.AnchorX = sumX / model.ArmorStands.Count;
                    model.AnchorY = model.ArmorStands.Count == 1 ? model.ArmorStands[0].Y : minStandY;
                    model.AnchorZ = sumZ / model.ArmorStands.Count;
                    model.AnchorYawRad = model.ArmorStands[0].YawRad;
                    model.ArmorStandName = model.ArmorStands[0].Name ?? "";
                }
                else
                {
                    model.HasArmorStand = false;
                    float cx = (minX + maxX + 1) * 0.5f;
                    float cz = (minZ + maxZ + 1) * 0.5f;
                    int icx = (int)Math.Floor(cx), icz = (int)Math.Floor(cz);
                    float topY = minY;
                    foreach (var b in model.Blocks)
                    {
                        if (b.X == icx && b.Z == icz)
                        {
                            float h = GetBlockHeight(b);
                            if (b.Y + h > topY) topY = b.Y + h;
                        }
                    }
                    model.AnchorX = cx;
                    model.AnchorY = topY;
                    model.AnchorZ = cz;
                }

                return model;
            }
            catch (Exception ex)
            {
                error = "解析投影失败：" + ex.Message;
                return null;
            }
        }

        private static LitematicModel LoadHomeSnapshotJson(string filePath, out string error)
        {
            error = null;
            try
            {
                string json = File.ReadAllText(filePath, Encoding.UTF8);
                var ser = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };
                var root = ser.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null)
                {
                    error = "无效的家园快照 JSON。";
                    return null;
                }

                string maidName = root.ContainsKey("maidName") && root["maidName"] != null ? root["maidName"].ToString() : "";
                string world = root.ContainsKey("world") && root["world"] != null ? root["world"].ToString() : "";
                var model = new LitematicModel
                {
                    FilePath = filePath,
                    Name = string.IsNullOrWhiteSpace(maidName)
                        ? (string.IsNullOrWhiteSpace(world) ? "家园拓印" : world + " 拓印")
                        : (maidName + "的小屋拓印"),
                    SizeX = root.ContainsKey("sizeX") ? Convert.ToInt32(root["sizeX"]) : 9,
                    SizeY = root.ContainsKey("sizeY") ? Convert.ToInt32(root["sizeY"]) : 7,
                    SizeZ = root.ContainsKey("sizeZ") ? Convert.ToInt32(root["sizeZ"]) : 9
                };

                var blocksArr = root.ContainsKey("blocks") ? root["blocks"] as object[] : null;
                if (blocksArr == null || blocksArr.Length == 0)
                {
                    error = "家园快照中没有包含任何方块。";
                    return null;
                }

                int maxX = 0, maxY = 0, maxZ = 0;
                foreach (var item in blocksArr)
                {
                    var bObj = item as Dictionary<string, object>;
                    if (bObj == null) continue;
                    int x = bObj.ContainsKey("x") ? Convert.ToInt32(bObj["x"]) : 0;
                    int y = bObj.ContainsKey("y") ? Convert.ToInt32(bObj["y"]) : 0;
                    int z = bObj.ContainsKey("z") ? Convert.ToInt32(bObj["z"]) : 0;
                    string bName = bObj.ContainsKey("name") && bObj["name"] != null ? bObj["name"].ToString() : "";
                    if (string.IsNullOrWhiteSpace(bName) ||
                        bName == "minecraft:air" || bName == "minecraft:cave_air" || bName == "minecraft:void_air" ||
                        bName == "minecraft:barrier" || bName == "minecraft:structure_void" || bName == "minecraft:light")
                        continue;

                    var props = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    var keyParts = new List<string>();
                    var pObj = bObj.ContainsKey("props") ? bObj["props"] as Dictionary<string, object> : null;
                    if (pObj != null)
                    {
                        var sortedKeys = new List<string>(pObj.Keys);
                        sortedKeys.Sort(StringComparer.Ordinal);
                        foreach (string pk in sortedKeys)
                        {
                            string pv = pObj[pk] != null ? pObj[pk].ToString() : "";
                            props[pk] = pv;
                            keyParts.Add(pk + "=" + pv);
                        }
                    }

                    var block = new LitematicBlock
                    {
                        X = x,
                        Y = y,
                        Z = z,
                        Name = bName,
                        Properties = props.Count == 0
                            ? LitematicBlock.EmptyProperties
                            : new ReadOnlyDictionary<string, string>(props),
                        StateKey = string.Join(",", keyParts)
                    };
                    long packed = LitematicModel.PackCoord(x, y, z);
                    model.Blocks.Add(block);
                    model.BlockLookup[packed] = block;
                    if (IsFullOpaqueCube(block)) model.SolidLookup.Add(packed);

                    if (x > maxX) maxX = x;
                    if (y > maxY) maxY = y;
                    if (z > maxZ) maxZ = z;
                }

                if (model.Blocks.Count == 0)
                {
                    error = "家园快照中没有包含任何可见方块。";
                    return null;
                }

                model.SizeX = Math.Max(model.SizeX, maxX + 1);
                model.SizeY = Math.Max(model.SizeY, maxY + 1);
                model.SizeZ = Math.Max(model.SizeZ, maxZ + 1);

                var anchor = root.ContainsKey("anchor") ? root["anchor"] as Dictionary<string, object> : null;
                if (anchor != null)
                {
                    float ax = anchor.ContainsKey("x") ? Convert.ToSingle(anchor["x"]) : model.SizeX * 0.5f;
                    float ay = anchor.ContainsKey("y") ? Convert.ToSingle(anchor["y"]) : 2f;
                    float az = anchor.ContainsKey("z") ? Convert.ToSingle(anchor["z"]) : model.SizeZ * 0.5f;
                    float yawDeg = anchor.ContainsKey("yawDeg") ? Convert.ToSingle(anchor["yawDeg"]) : 0f;
                    float yawRad = (float)(-yawDeg * Math.PI / 180.0);
                    string aName = anchor.ContainsKey("name") && anchor["name"] != null ? anchor["name"].ToString() : maidName;

                    model.HasArmorStand = true;
                    model.AnchorX = ax;
                    model.AnchorY = ay;
                    model.AnchorZ = az;
                    model.AnchorYawRad = yawRad;
                    model.ArmorStandName = aName;
                    model.ArmorStands.Add(new LitematicArmorStand
                    {
                        X = ax,
                        Y = ay,
                        Z = az,
                        YawRad = yawRad,
                        Name = aName,
                        NumericSlot = 1,
                        SlotKey = "1"
                    });
                }

                return model;
            }
            catch (Exception ex)
            {
                error = "解析家园快照失败：" + ex.Message;
                return null;
            }
        }

        public static float GetBlockHeight(LitematicBlock block)
        {
            if (block == null) return 1f;
            string blockName = block.Name;
            if (!string.IsNullOrEmpty(blockName) && blockName.EndsWith("_slab", StringComparison.OrdinalIgnoreCase))
            {
                string t = block.GetProp("type", "bottom");
                if (string.Equals(t, "double", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(t, "top", StringComparison.OrdinalIgnoreCase))
                    return 1f;
                return 0.5f;
            }
            return GetBlockHeight(blockName);
        }

        public static float GetBlockHeight(string blockName)
        {
            if (string.IsNullOrEmpty(blockName)) return 1f;
            if (blockName.EndsWith("enchanting_table", StringComparison.OrdinalIgnoreCase)) return 0.75f;
            if (blockName.EndsWith("_carpet", StringComparison.OrdinalIgnoreCase)) return 0.0625f;
            if (blockName.EndsWith("_slab", StringComparison.OrdinalIgnoreCase)) return 0.5f;
            if (blockName.EndsWith("_pressure_plate", StringComparison.OrdinalIgnoreCase)) return 0.0625f;
            return 1f;
        }

        public static bool IsFullOpaqueCube(LitematicBlock block)
        {
            if (block == null || string.IsNullOrEmpty(block.Name)) return false;
            string n = block.Name.ToLowerInvariant();
            if (n.EndsWith("_slab"))
                return string.Equals(block.GetProp("type"), "double", StringComparison.OrdinalIgnoreCase);
            return IsFullOpaqueCube(block.Name);
        }

        public static bool IsFullOpaqueCube(string blockName)
        {
            if (string.IsNullOrEmpty(blockName)) return false;
            string n = blockName.ToLowerInvariant();
            int colon = n.IndexOf(':');
            string shortId = (colon >= 0 ? n.Substring(colon + 1) : n).Trim();
            if (MinecraftBlockGeometry.IsCrossPlant(shortId) ||
                MinecraftBlockGeometry.IsGroundPetal(shortId) ||
                MinecraftBlockGeometry.IsFlowerPot(shortId))
                return false;
            if (n.EndsWith("enchanting_table") || n.EndsWith("beacon") || n.EndsWith("_carpet") ||
                n.EndsWith("_slab") || n.EndsWith("_stairs") || n.EndsWith("_door") ||
                n.EndsWith("_trapdoor") || n.EndsWith("_fence") || n.EndsWith("_fence_gate") ||
                n.EndsWith("_wall") || n.EndsWith("_button") || n.EndsWith("_pressure_plate") ||
                n.EndsWith("_sign") || n.EndsWith("_wall_sign") || n.EndsWith("_hanging_sign") ||
                n.EndsWith("lever") || n.EndsWith("torch") || n.EndsWith("lantern") ||
                n.EndsWith("grindstone") || n.EndsWith("candle") || n.EndsWith("fire") || n.Contains("chest"))
                return false;
            if (n.Contains("glass") || n.Contains("leaves") || n.Contains("ice") || n.Contains("water") ||
                n.Contains("lava") || n.Contains("iron_bars") || n.Contains("pane") || n.Contains("bars") ||
                n.Contains("chain") || n.Contains("slime") || n.Contains("honey") || n.Contains("vine") ||
                n.Contains("ladder") || n.Contains("rail") || n.Contains("end_rod"))
                return false;
            return true;
        }

        private struct ParsedPaletteEntry
        {
            public string Name;
            public IReadOnlyDictionary<string, string> Properties;
            public string StateKey;
        }

        private static ParsedPaletteEntry ParsePaletteEntry(Dictionary<string, object> pEntry)
        {
            if (pEntry == null)
                return new ParsedPaletteEntry { Name = null, Properties = LitematicBlock.EmptyProperties, StateKey = "" };

            string bName = GetString(pEntry, "Name") ?? "";
            var propsObj = GetCompound(pEntry, "Properties");
            if (propsObj == null || propsObj.Count == 0)
            {
                return new ParsedPaletteEntry
                {
                    Name = bName,
                    Properties = LitematicBlock.EmptyProperties,
                    StateKey = bName
                };
            }

            var dict = new Dictionary<string, string>(propsObj.Count, StringComparer.OrdinalIgnoreCase);
            var keys = new List<string>(propsObj.Count);
            foreach (var kv in propsObj)
            {
                if (string.IsNullOrEmpty(kv.Key) || kv.Value == null) continue;
                string val = Convert.ToString(kv.Value, System.Globalization.CultureInfo.InvariantCulture);
                if (val == null) continue;
                dict[kv.Key] = val.Trim();
                keys.Add(kv.Key);
            }

            if (keys.Count == 0)
            {
                return new ParsedPaletteEntry
                {
                    Name = bName,
                    Properties = LitematicBlock.EmptyProperties,
                    StateKey = bName
                };
            }

            keys.Sort(StringComparer.Ordinal);
            var sb = new StringBuilder(bName.Length + keys.Count * 12);
            sb.Append(bName).Append('[');
            for (int i = 0; i < keys.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(keys[i]).Append('=').Append(dict[keys[i]]);
            }
            sb.Append(']');

            return new ParsedPaletteEntry
            {
                Name = bName,
                Properties = new ReadOnlyDictionary<string, string>(dict),
                StateKey = sb.ToString()
            };
        }

        private static string ParseArmorStandCustomName(Dictionary<string, object> ent)
        {
            if (ent == null) return "";
            object raw;
            if (!ent.TryGetValue("CustomName", out raw) || raw == null) return "";
            if (raw is Dictionary<string, object> comp)
            {
                string t = GetString(comp, "text");
                if (!string.IsNullOrWhiteSpace(t)) return t.Trim();
            }
            string s = Convert.ToString(raw);
            if (string.IsNullOrWhiteSpace(s)) return "";
            s = s.Trim();
            if (s.StartsWith("{", StringComparison.Ordinal) && s.Contains("\"text\""))
            {
                try
                {
                    var m = System.Text.RegularExpressions.Regex.Match(s, "\"text\"\\s*:\\s*\"([^\"]+)\"");
                    if (m.Success) return m.Groups[1].Value.Trim();
                }
                catch { }
            }
            return s.Trim('"', '\'');
        }

        private static int BitLength(int value)
        {
            int bits = 0;
            while (value > 0) { bits++; value >>= 1; }
            return bits;
        }

        private static Dictionary<string, object> GetCompound(Dictionary<string, object> d, string key)
        {
            object v; return d != null && d.TryGetValue(key, out v) ? v as Dictionary<string, object> : null;
        }

        private static List<object> GetList(Dictionary<string, object> d, string key)
        {
            object v; return d != null && d.TryGetValue(key, out v) ? v as List<object> : null;
        }

        private static string GetString(Dictionary<string, object> d, string key)
        {
            object v; return d != null && d.TryGetValue(key, out v) ? v as string : null;
        }

        private static int GetInt(Dictionary<string, object> d, string key)
        {
            object v; return d != null && d.TryGetValue(key, out v) && v != null ? Convert.ToInt32(v) : 0;
        }

        private sealed class NbtReader
        {
            private readonly byte[] data;
            private int pos;

            public NbtReader(byte[] raw) { data = raw; }

            public Dictionary<string, object> ReadRoot()
            {
                byte tag = ReadByte();
                if (tag != 10) return null;
                ReadString();
                return ReadPayload(10) as Dictionary<string, object>;
            }

            private void EnsureBytes(long count)
            {
                if (count < 0 || count > data.Length - pos)
                    throw new InvalidDataException("NBT 数据长度越界。");
            }

            private object ReadPayload(byte tag, int depth = 0)
            {
                if (depth > 64) throw new InvalidDataException("NBT 嵌套层数过深。");
                switch (tag)
                {
                    case 1: return (sbyte)ReadByte();
                    case 2: return ReadShort();
                    case 3: return ReadInt();
                    case 4: return ReadLong();
                    case 5: return ReadFloat();
                    case 6: return ReadDouble();
                    case 7:
                    {
                        int len = ReadInt();
                        EnsureBytes(len);
                        var arr = new byte[len];
                        Buffer.BlockCopy(data, pos, arr, 0, len);
                        pos += len;
                        return arr;
                    }
                    case 8: return ReadString();
                    case 9:
                    {
                        byte elemType = ReadByte();
                        int len = ReadInt();
                        if (len < 0 || len > data.Length - pos)
                            throw new InvalidDataException("NBT List 长度越界。");
                        var list = new List<object>(Math.Min(len, 4096));
                        for (int i = 0; i < len; i++) list.Add(ReadPayload(elemType, depth + 1));
                        return list;
                    }
                    case 10:
                    {
                        var dict = new Dictionary<string, object>(StringComparer.Ordinal);
                        while (pos < data.Length)
                        {
                            byte ct = ReadByte();
                            if (ct == 0) break;
                            string name = ReadString();
                            dict[name] = ReadPayload(ct, depth + 1);
                        }
                        return dict;
                    }
                    case 11:
                    {
                        int len = ReadInt();
                        EnsureBytes((long)len * 4);
                        var arr = new int[len];
                        for (int i = 0; i < len; i++) arr[i] = ReadInt();
                        return arr;
                    }
                    case 12:
                    {
                        int len = ReadInt();
                        EnsureBytes((long)len * 8);
                        var arr = new long[len];
                        for (int i = 0; i < len; i++) arr[i] = ReadLong();
                        return arr;
                    }
                    default:
                        throw new InvalidDataException("未知 NBT Tag：" + tag);
                }
            }

            private byte ReadByte() { EnsureBytes(1); return data[pos++]; }
            private short ReadShort() { EnsureBytes(2); short v = (short)((data[pos] << 8) | data[pos + 1]); pos += 2; return v; }
            private int ReadInt() { EnsureBytes(4); int v = (data[pos] << 24) | (data[pos + 1] << 16) | (data[pos + 2] << 8) | data[pos + 3]; pos += 4; return v; }
            private long ReadLong()
            {
                long hi = (uint)ReadInt();
                long lo = (uint)ReadInt();
                return (hi << 32) | lo;
            }
            private float ReadFloat()
            {
                EnsureBytes(4);
                byte[] b = { data[pos + 3], data[pos + 2], data[pos + 1], data[pos] };
                pos += 4;
                return BitConverter.ToSingle(b, 0);
            }
            private double ReadDouble()
            {
                EnsureBytes(8);
                byte[] b = { data[pos + 7], data[pos + 6], data[pos + 5], data[pos + 4], data[pos + 3], data[pos + 2], data[pos + 1], data[pos] };
                pos += 8;
                return BitConverter.ToDouble(b, 0);
            }
            private string ReadString()
            {
                EnsureBytes(2);
                int len = (data[pos] << 8) | data[pos + 1];
                pos += 2;
                EnsureBytes(len);
                string s = Encoding.UTF8.GetString(data, pos, len);
                pos += len;
                return s;
            }
        }
    }
}
