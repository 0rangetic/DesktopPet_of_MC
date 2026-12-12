using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace DesktopPet.Wpf
{
    internal struct BlockBoxPart
    {
        // 方块局部归一化坐标（0..1 空间，以方块最小角为原点，中心为 0.5, 0.5, 0.5）
        public float Cx, Cy, Cz;
        public float Sx, Sy, Sz;
        // 可选局部旋转（弧度，绕自身中心）
        public float RotX, RotY, RotZ;
        public bool HasRotation;
    }

    internal struct BlockGeometryResult
    {
        public BlockBoxPart[] Parts;
        public bool IsFullCube;
        public bool IsTransparent;
        public bool IsEmissive;
    }

    /// <summary>
    /// Minecraft 方块状态几何解析器：
    /// 根据 BlockState (Name + Properties) 与邻接方块生成原版比例的子盒体组合，
    /// 对不依赖邻接状态的方块按 StateKey 缓存复用，未知方块回退为完整立方体。
    /// </summary>
    internal static class MinecraftBlockGeometry
    {
        private static readonly BlockBoxPart[] FullCubeParts =
        {
            new BlockBoxPart { Cx = 0.5f, Cy = 0.5f, Cz = 0.5f, Sx = 1f, Sy = 1f, Sz = 1f }
        };

        private static readonly ConcurrentDictionary<string, BlockGeometryResult> StaticStateCache =
            new ConcurrentDictionary<string, BlockGeometryResult>(StringComparer.OrdinalIgnoreCase);

        public static BlockGeometryResult Resolve(LitematicBlock block, LitematicModel model)
        {
            if (block == null || string.IsNullOrEmpty(block.Name))
            {
                return new BlockGeometryResult { Parts = FullCubeParts, IsFullCube = true };
            }

            string id = StripNamespace(block.Name);
            bool neighborDependent = IsNeighborConnectedType(id);

            if (!neighborDependent && !string.IsNullOrEmpty(block.StateKey))
            {
                BlockGeometryResult cached;
                if (StaticStateCache.TryGetValue(block.StateKey, out cached))
                    return cached;
            }

            BlockGeometryResult result = BuildGeometry(id, block, model);
            if (!neighborDependent && !string.IsNullOrEmpty(block.StateKey))
            {
                StaticStateCache.TryAdd(block.StateKey, result);
            }
            return result;
        }

        public static bool IsTransparentMaterial(string blockName)
        {
            if (string.IsNullOrEmpty(blockName)) return false;
            string n = blockName.ToLowerInvariant();
            return n.Contains("glass") || n.Contains("ice") || n.Contains("water") ||
                   n.Contains("leaves") || n.Contains("slime") || n.Contains("honey");
        }

        public static bool IsEmissiveMaterial(string blockName)
        {
            if (string.IsNullOrEmpty(blockName)) return false;
            string n = blockName.ToLowerInvariant();
            return n.Contains("sea_lantern") || n.Contains("glowstone") || n.Contains("lantern") ||
                   n.Contains("froglight") || n.Contains("shroomlight") || n.Contains("end_rod") ||
                   n.Contains("torch") || n.Contains("lava");
        }

        private static string StripNamespace(string name)
        {
            int colon = name.IndexOf(':');
            return (colon >= 0 ? name.Substring(colon + 1) : name).Trim().ToLowerInvariant();
        }

        public static bool IsCrossPlant(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            switch (id)
            {
                case "dandelion":
                case "poppy":
                case "blue_orchid":
                case "allium":
                case "azure_bluet":
                case "red_tulip":
                case "orange_tulip":
                case "white_tulip":
                case "pink_tulip":
                case "oxeye_daisy":
                case "cornflower":
                case "lily_of_the_valley":
                case "wither_rose":
                case "torchflower":
                case "closed_eyeblossom":
                case "open_eyeblossom":
                case "sunflower":
                case "lilac":
                case "rose_bush":
                case "peony":
                case "pitcher_plant":
                case "short_grass":
                case "grass":
                case "tall_grass":
                case "fern":
                case "large_fern":
                case "dead_bush":
                case "brown_mushroom":
                case "red_mushroom":
                case "crimson_fungus":
                case "warped_fungus":
                case "crimson_roots":
                case "warped_roots":
                case "nether_sprouts":
                case "sugar_cane":
                case "sweet_berry_bush":
                case "bamboo_sapling":
                case "cobweb":
                case "seagrass":
                case "tall_seagrass":
                case "kelp":
                case "kelp_plant":
                    return true;
            }
            return id.EndsWith("_sapling", StringComparison.Ordinal) ||
                   id.EndsWith("_tulip", StringComparison.Ordinal) ||
                   id.EndsWith("_roots", StringComparison.Ordinal) ||
                   id.EndsWith("_sprouts", StringComparison.Ordinal);
        }

        public static bool IsDoublePlant(string id)
        {
            return id == "sunflower" || id == "lilac" || id == "rose_bush" || id == "peony" ||
                   id == "tall_grass" || id == "large_fern" || id == "pitcher_plant";
        }

        public static bool IsGroundPetal(string id)
        {
            return id == "pink_petals" || id == "wildflowers" || id == "leaf_litter" || id == "lily_pad";
        }

        public static bool IsFlowerPot(string id)
        {
            return !string.IsNullOrEmpty(id) && (id == "flower_pot" || id.StartsWith("potted_", StringComparison.Ordinal));
        }

        private static bool IsNeighborConnectedType(string id)
        {
            return (id.EndsWith("_fence") && !id.EndsWith("_fence_gate")) ||
                   id.EndsWith("_wall") ||
                   id.EndsWith("_glass_pane") ||
                   id == "glass_pane" ||
                   id == "iron_bars";
        }

        private static BlockGeometryResult BuildGeometry(string id, LitematicBlock block, LitematicModel model)
        {
            bool transparent = IsTransparentMaterial(id);
            bool emissive = IsEmissiveMaterial(id);

            // 1. 半砖 (Slab)
            if (id.EndsWith("_slab"))
            {
                string type = block.GetProp("type", "bottom").ToLowerInvariant();
                if (type == "double")
                {
                    return new BlockGeometryResult { Parts = FullCubeParts, IsFullCube = true, IsTransparent = transparent, IsEmissive = emissive };
                }
                float cy = type == "top" ? 0.75f : 0.25f;
                return new BlockGeometryResult
                {
                    Parts = new[] { Box(0.5f, cy, 0.5f, 1f, 0.5f, 1f) },
                    IsFullCube = false,
                    IsTransparent = transparent,
                    IsEmissive = emissive
                };
            }

            // 2. 楼梯 (Stairs)
            if (id.EndsWith("_stairs"))
            {
                return new BlockGeometryResult
                {
                    Parts = BuildStairsParts(block),
                    IsFullCube = false,
                    IsTransparent = transparent,
                    IsEmissive = emissive
                };
            }

            // 3. 栅栏 (Fence)
            if (id.EndsWith("_fence") && !id.EndsWith("_fence_gate"))
            {
                return new BlockGeometryResult
                {
                    Parts = BuildFenceParts(block, model),
                    IsFullCube = false,
                    IsTransparent = false,
                    IsEmissive = emissive
                };
            }

            // 4 & 5. 玻璃板 (Glass Pane) & 铁栏杆 (Iron Bars)
            if (id.EndsWith("_glass_pane") || id == "glass_pane" || id == "iron_bars")
            {
                return new BlockGeometryResult
                {
                    Parts = BuildPaneOrBarsParts(block, model, id == "iron_bars"),
                    IsFullCube = false,
                    IsTransparent = id != "iron_bars",
                    IsEmissive = emissive
                };
            }

            // 6. 活板门 (Trapdoor)
            if (id.EndsWith("_trapdoor"))
            {
                return new BlockGeometryResult
                {
                    Parts = BuildTrapdoorParts(block),
                    IsFullCube = false,
                    IsTransparent = false,
                    IsEmissive = emissive
                };
            }

            // 7. 门 (Door)
            if (id.EndsWith("_door"))
            {
                return new BlockGeometryResult
                {
                    Parts = BuildDoorParts(block),
                    IsFullCube = false,
                    IsTransparent = false,
                    IsEmissive = emissive
                };
            }

            // 8. 栅栏门 (Fence Gate)
            if (id.EndsWith("_fence_gate"))
            {
                return new BlockGeometryResult
                {
                    Parts = BuildFenceGateParts(block),
                    IsFullCube = false,
                    IsTransparent = false,
                    IsEmissive = emissive
                };
            }

            // 9. 墙 (Wall)
            if (id.EndsWith("_wall"))
            {
                return new BlockGeometryResult
                {
                    Parts = BuildWallParts(block, model),
                    IsFullCube = false,
                    IsTransparent = false,
                    IsEmissive = emissive
                };
            }

            // 10. 地毯 (Carpet)
            if (id.EndsWith("_carpet"))
            {
                return new BlockGeometryResult
                {
                    Parts = new[] { Box(0.5f, 1f / 32f, 0.5f, 1f, 1f / 16f, 1f) },
                    IsFullCube = false,
                    IsTransparent = false,
                    IsEmissive = emissive
                };
            }

            // 11. 压力板 (Pressure Plate)
            if (id.EndsWith("_pressure_plate"))
            {
                bool pressed = string.Equals(block.GetProp("powered"), "true", StringComparison.OrdinalIgnoreCase) ||
                               (!string.IsNullOrEmpty(block.GetProp("power")) && block.GetProp("power") != "0");
                float h = pressed ? 0.5f / 16f : 1f / 16f;
                return new BlockGeometryResult
                {
                    Parts = new[] { Box(0.5f, h * 0.5f, 0.5f, 14f / 16f, h, 14f / 16f) },
                    IsFullCube = false,
                    IsTransparent = false,
                    IsEmissive = emissive
                };
            }

            // 12. 按钮 (Button)
            if (id.EndsWith("_button"))
            {
                return new BlockGeometryResult
                {
                    Parts = BuildButtonParts(block),
                    IsFullCube = false,
                    IsTransparent = false,
                    IsEmissive = emissive
                };
            }

            // 13. 拉杆 (Lever)
            if (id == "lever")
            {
                return new BlockGeometryResult
                {
                    Parts = BuildLeverParts(block),
                    IsFullCube = false,
                    IsTransparent = false,
                    IsEmissive = emissive
                };
            }

            // 14. 火把 (Torch / Wall Torch)
            if (id == "torch" || id == "soul_torch" || id == "redstone_torch" ||
                id.EndsWith("_wall_torch") || id == "wall_torch")
            {
                return new BlockGeometryResult
                {
                    Parts = BuildTorchParts(id, block),
                    IsFullCube = false,
                    IsTransparent = false,
                    IsEmissive = true
                };
            }

            // 15. 告示牌 (Sign / Wall Sign / Hanging Sign)
            if (id.EndsWith("_wall_sign") || id.EndsWith("_hanging_sign") || id.EndsWith("_sign"))
            {
                return new BlockGeometryResult
                {
                    Parts = BuildSignParts(id, block),
                    IsFullCube = false,
                    IsTransparent = false,
                    IsEmissive = emissive
                };
            }

            // 16. 灯笼 (Lantern / Soul Lantern)
            if (id == "lantern" || id == "soul_lantern")
            {
                return new BlockGeometryResult
                {
                    Parts = BuildLanternParts(block),
                    IsFullCube = false,
                    IsTransparent = false,
                    IsEmissive = true
                };
            }

            // 17. 砂轮 (Grindstone)
            if (id == "grindstone")
            {
                return new BlockGeometryResult
                {
                    Parts = BuildGrindstoneParts(block),
                    IsFullCube = false,
                    IsTransparent = false,
                    IsEmissive = false
                };
            }

            // 18. 流体 (Water / Lava)
            if (id == "water" || id == "lava")
            {
                bool sameAbove = model != null && model.BlockLookup != null &&
                    model.BlockLookup.TryGetValue(LitematicModel.PackCoord(block.X, block.Y + 1, block.Z), out var aboveBlk) &&
                    StripNamespace(aboveBlk.Name) == id;
                float fh = sameAbove ? 1.0f : 0.875f;
                return new BlockGeometryResult
                {
                    Parts = new[] { Box(0.5f, fh * 0.5f, 0.5f, 1f, fh, 1f) },
                    IsFullCube = false,
                    IsTransparent = id == "water",
                    IsEmissive = id == "lava"
                };
            }

            // 19. 箱子 (Chest / Trapped Chest / Ender Chest)
            if (id == "chest" || id == "trapped_chest" || id == "ender_chest")
            {
                const float p = 1f / 16f;
                return new BlockGeometryResult
                {
                    Parts = new[] { Box(0.5f, 7 * p, 0.5f, 14 * p, 14 * p, 14 * p) },
                    IsFullCube = false,
                    IsTransparent = false,
                    IsEmissive = false
                };
            }

            // 20. 蜡烛 (Candle / *_candle)
            if (id == "candle" || id.EndsWith("_candle"))
            {
                const float p = 1f / 16f;
                int count = 1;
                int.TryParse(block.GetProp("candles", "1"), out count);
                if (count < 1) count = 1;
                if (count > 4) count = 4;
                bool lit = string.Equals(block.GetProp("lit", "false"), "true", StringComparison.OrdinalIgnoreCase);
                var cParts = new List<BlockBoxPart>(count);
                if (count == 1)
                {
                    cParts.Add(Box(0.5f, 3 * p, 0.5f, 2 * p, 6 * p, 2 * p));
                }
                else if (count == 2)
                {
                    cParts.Add(Box(6 * p, 3 * p, 8 * p, 2 * p, 6 * p, 2 * p));
                    cParts.Add(Box(10 * p, 2.5f * p, 7 * p, 2 * p, 5 * p, 2 * p));
                }
                else
                {
                    cParts.Add(Box(6 * p, 3 * p, 6 * p, 2 * p, 6 * p, 2 * p));
                    cParts.Add(Box(10 * p, 2.5f * p, 6 * p, 2 * p, 5 * p, 2 * p));
                    cParts.Add(Box(6 * p, 2 * p, 10 * p, 2 * p, 4 * p, 2 * p));
                    if (count >= 4) cParts.Add(Box(10 * p, 3 * p, 10 * p, 2 * p, 6 * p, 2 * p));
                }
                return new BlockGeometryResult
                {
                    Parts = cParts.ToArray(),
                    IsFullCube = false,
                    IsTransparent = false,
                    IsEmissive = lit
                };
            }

            // 21. 火焰 (Fire / Soul Fire)
            if (id == "fire" || id == "soul_fire")
            {
                return new BlockGeometryResult
                {
                    Parts = new[]
                    {
                        Box(0.5f, 0.45f, 0.5f, 0.9f, 0.9f, 0.06f),
                        Box(0.5f, 0.45f, 0.5f, 0.06f, 0.9f, 0.9f)
                    },
                    IsFullCube = false,
                    IsTransparent = false,
                    IsEmissive = true
                };
            }

            // 22. 贴地花瓣/睡莲 (Pink Petals / Wildflowers / Leaf Litter / Lily Pad)
            if (IsGroundPetal(id))
            {
                return new BlockGeometryResult
                {
                    Parts = new[] { Box(0.5f, 1f / 32f, 0.5f, 1f, 1f / 16f, 1f) },
                    IsFullCube = false,
                    IsTransparent = false,
                    IsEmissive = false
                };
            }

            // 23. 交叉平面植物/花/树苗 (Cross Plant) —— 实际由渲染器走双面交叉平面 DrawCrossPlant
            if (IsCrossPlant(id))
            {
                return new BlockGeometryResult
                {
                    Parts = new[] { Box(0.5f, 0.5f, 0.5f, 0.9f, 1f, 0.9f) },
                    IsFullCube = false,
                    IsTransparent = false,
                    IsEmissive = false
                };
            }

            // 24. 花盆与盆栽 (Flower Pot / Potted Plant)
            if (IsFlowerPot(id))
            {
                const float p = 1f / 16f;
                return new BlockGeometryResult
                {
                    Parts = new[] { Box(0.5f, 3f * p, 0.5f, 6f * p, 6f * p, 6f * p) },
                    IsFullCube = false,
                    IsTransparent = false,
                    IsEmissive = false
                };
            }

            // 兼容原有特殊高度方块：附魔台
            if (id == "enchanting_table")
            {
                return new BlockGeometryResult
                {
                    Parts = new[] { Box(0.5f, 0.375f, 0.5f, 1f, 0.75f, 1f) },
                    IsFullCube = false,
                    IsTransparent = false,
                    IsEmissive = emissive
                };
            }

            // 默认回退：完整立方体
            return new BlockGeometryResult
            {
                Parts = FullCubeParts,
                IsFullCube = true,
                IsTransparent = transparent,
                IsEmissive = emissive
            };
        }

        // ----------------- 各类方块几何生成实现 -----------------

        private static BlockBoxPart[] BuildStairsParts(LitematicBlock block)
        {
            string facing = block.GetProp("facing", "north").ToLowerInvariant();
            string half = block.GetProp("half", "bottom").ToLowerInvariant();
            string shape = block.GetProp("shape", "straight").ToLowerInvariant();
            bool top = half == "top";

            float baseCy = top ? 0.75f : 0.25f;
            float stepCy = top ? 0.25f : 0.75f;
            int rot = FacingToSteps(facing); // 0=north(-Z), 1=east(+X), 2=south(+Z), 3=west(-X)

            var parts = new List<BlockBoxPart>(3);
            parts.Add(Box(0.5f, baseCy, 0.5f, 1f, 0.5f, 1f)); // 半层底座

            // 以 facing=north (-Z) 为基准坐标系构建台阶，再顺时针旋转 rot * 90°
            if (shape == "outer_left")
            {
                parts.Add(RotatePart(0.25f, stepCy, 0.25f, 0.5f, 0.5f, 0.5f, rot));
            }
            else if (shape == "outer_right")
            {
                parts.Add(RotatePart(0.75f, stepCy, 0.25f, 0.5f, 0.5f, 0.5f, rot));
            }
            else if (shape == "inner_left")
            {
                parts.Add(RotatePart(0.5f, stepCy, 0.25f, 1f, 0.5f, 0.5f, rot));
                parts.Add(RotatePart(0.25f, stepCy, 0.75f, 0.5f, 0.5f, 0.5f, rot));
            }
            else if (shape == "inner_right")
            {
                parts.Add(RotatePart(0.5f, stepCy, 0.25f, 1f, 0.5f, 0.5f, rot));
                parts.Add(RotatePart(0.75f, stepCy, 0.75f, 0.5f, 0.5f, 0.5f, rot));
            }
            else
            {
                parts.Add(RotatePart(0.5f, stepCy, 0.25f, 1f, 0.5f, 0.5f, rot));
            }

            return parts.ToArray();
        }

        private static BlockBoxPart[] BuildFenceParts(LitematicBlock block, LitematicModel model)
        {
            const float p = 1f / 16f;
            var parts = new List<BlockBoxPart>(9);
            // 中央 4x16x4 立柱
            parts.Add(Box(0.5f, 0.5f, 0.5f, 4 * p, 1f, 4 * p));

            bool n = ResolveConnection(block, model, "north", 0, -1, ConnectionKind.Fence);
            bool s = ResolveConnection(block, model, "south", 0, 1, ConnectionKind.Fence);
            bool w = ResolveConnection(block, model, "west", -1, 0, ConnectionKind.Fence);
            bool e = ResolveConnection(block, model, "east", 1, 0, ConnectionKind.Fence);

            // 上下两条横杆 (y: 12..15, 6..9)
            if (n)
            {
                parts.Add(Box(0.5f, 13.5f * p, 3 * p, 2 * p, 3 * p, 6 * p));
                parts.Add(Box(0.5f, 7.5f * p, 3 * p, 2 * p, 3 * p, 6 * p));
            }
            if (s)
            {
                parts.Add(Box(0.5f, 13.5f * p, 13 * p, 2 * p, 3 * p, 6 * p));
                parts.Add(Box(0.5f, 7.5f * p, 13 * p, 2 * p, 3 * p, 6 * p));
            }
            if (w)
            {
                parts.Add(Box(3 * p, 13.5f * p, 0.5f, 6 * p, 3 * p, 2 * p));
                parts.Add(Box(3 * p, 7.5f * p, 0.5f, 6 * p, 3 * p, 2 * p));
            }
            if (e)
            {
                parts.Add(Box(13 * p, 13.5f * p, 0.5f, 6 * p, 3 * p, 2 * p));
                parts.Add(Box(13 * p, 7.5f * p, 0.5f, 6 * p, 3 * p, 2 * p));
            }
            return parts.ToArray();
        }

        private static BlockBoxPart[] BuildPaneOrBarsParts(LitematicBlock block, LitematicModel model, bool isIronBars)
        {
            const float p = 1f / 16f;
            var parts = new List<BlockBoxPart>(5);
            parts.Add(Box(0.5f, 0.5f, 0.5f, 2 * p, 1f, 2 * p));

            ConnectionKind kind = isIronBars ? ConnectionKind.IronBars : ConnectionKind.GlassPane;
            bool n = ResolveConnection(block, model, "north", 0, -1, kind);
            bool s = ResolveConnection(block, model, "south", 0, 1, kind);
            bool w = ResolveConnection(block, model, "west", -1, 0, kind);
            bool e = ResolveConnection(block, model, "east", 1, 0, kind);

            if (n) parts.Add(Box(0.5f, 0.5f, 3.5f * p, 2 * p, 1f, 7 * p));
            if (s) parts.Add(Box(0.5f, 0.5f, 12.5f * p, 2 * p, 1f, 7 * p));
            if (w) parts.Add(Box(3.5f * p, 0.5f, 0.5f, 7 * p, 1f, 2 * p));
            if (e) parts.Add(Box(12.5f * p, 0.5f, 0.5f, 7 * p, 1f, 2 * p));

            return parts.ToArray();
        }

        private static BlockBoxPart[] BuildTrapdoorParts(LitematicBlock block)
        {
            const float t = 3f / 16f;
            bool open = string.Equals(block.GetProp("open"), "true", StringComparison.OrdinalIgnoreCase);
            bool top = string.Equals(block.GetProp("half", "bottom"), "top", StringComparison.OrdinalIgnoreCase);
            if (!open)
            {
                return new[] { Box(0.5f, top ? (1f - t * 0.5f) : (t * 0.5f), 0.5f, 1f, t, 1f) };
            }

            // 打开时竖直贴在对应方向（facing 为打开后朝向，板贴在背面）
            string facing = block.GetProp("facing", "north").ToLowerInvariant();
            switch (facing)
            {
                case "south": return new[] { Box(0.5f, 0.5f, t * 0.5f, 1f, 1f, t) };
                case "west": return new[] { Box(1f - t * 0.5f, 0.5f, 0.5f, t, 1f, 1f) };
                case "east": return new[] { Box(t * 0.5f, 0.5f, 0.5f, t, 1f, 1f) };
                default: return new[] { Box(0.5f, 0.5f, 1f - t * 0.5f, 1f, 1f, t) }; // north
            }
        }

        private static BlockBoxPart[] BuildDoorParts(LitematicBlock block)
        {
            const float t = 3f / 16f;
            string facing = block.GetProp("facing", "north").ToLowerInvariant();
            string hinge = block.GetProp("hinge", "left").ToLowerInvariant();
            bool open = string.Equals(block.GetProp("open"), "true", StringComparison.OrdinalIgnoreCase);
            int rot = FacingToSteps(facing);

            // 基准 facing=north (-Z)：关门时门扇贴在 +Z 侧 (cz = 1 - t/2)
            if (!open)
            {
                return new[] { RotatePart(0.5f, 0.5f, 1f - t * 0.5f, 1f, 1f, t, rot) };
            }
            // 开门时绕铰链侧向内摆动 90 度：hinge=left 贴在 -X 侧，hinge=right 贴在 +X 侧
            float cx = hinge == "right" ? (1f - t * 0.5f) : (t * 0.5f);
            return new[] { RotatePart(cx, 0.5f, 0.5f, t, 1f, 1f, rot) };
        }

        private static BlockBoxPart[] BuildFenceGateParts(LitematicBlock block)
        {
            const float p = 1f / 16f;
            string facing = block.GetProp("facing", "north").ToLowerInvariant();
            bool open = string.Equals(block.GetProp("open"), "true", StringComparison.OrdinalIgnoreCase);
            int rot = FacingToSteps(facing);

            var parts = new List<BlockBoxPart>(4);
            // 左右两根门柱
            parts.Add(RotatePart(1f * p, 10.5f * p, 0.5f, 2 * p, 11 * p, 2 * p, rot));
            parts.Add(RotatePart(15f * p, 10.5f * p, 0.5f, 2 * p, 11 * p, 2 * p, rot));
            if (!open)
            {
                parts.Add(RotatePart(0.5f, 10.5f * p, 0.5f, 12 * p, 9 * p, 2 * p, rot));
            }
            else
            {
                // 向外打开的两扇门
                parts.Add(RotatePart(1f * p, 10.5f * p, 11f * p, 2 * p, 9 * p, 6 * p, rot));
                parts.Add(RotatePart(15f * p, 10.5f * p, 11f * p, 2 * p, 9 * p, 6 * p, rot));
            }
            return parts.ToArray();
        }

        private static BlockBoxPart[] BuildWallParts(LitematicBlock block, LitematicModel model)
        {
            const float p = 1f / 16f;
            var parts = new List<BlockBoxPart>(5);

            bool n = ResolveConnection(block, model, "north", 0, -1, ConnectionKind.Wall);
            bool s = ResolveConnection(block, model, "south", 0, 1, ConnectionKind.Wall);
            bool w = ResolveConnection(block, model, "west", -1, 0, ConnectionKind.Wall);
            bool e = ResolveConnection(block, model, "east", 1, 0, ConnectionKind.Wall);

            bool straightOnly = (n && s && !w && !e) || (w && e && !n && !s);
            string upProp = block.GetProp("up");
            bool showPost = string.Equals(upProp, "true", StringComparison.OrdinalIgnoreCase) ||
                            (string.IsNullOrEmpty(upProp) && !straightOnly);

            if (showPost)
                parts.Add(Box(0.5f, 0.5f, 0.5f, 8 * p, 1f, 8 * p));

            if (n) parts.Add(Box(0.5f, 7 * p, 2.5f * p, 6 * p, 14 * p, 5 * p));
            if (s) parts.Add(Box(0.5f, 7 * p, 13.5f * p, 6 * p, 14 * p, 5 * p));
            if (w) parts.Add(Box(2.5f * p, 7 * p, 0.5f, 5 * p, 14 * p, 6 * p));
            if (e) parts.Add(Box(13.5f * p, 7 * p, 0.5f, 5 * p, 14 * p, 6 * p));

            if (parts.Count == 0)
                parts.Add(Box(0.5f, 0.5f, 0.5f, 8 * p, 1f, 8 * p));

            return parts.ToArray();
        }

        private static BlockBoxPart[] BuildButtonParts(LitematicBlock block)
        {
            const float p = 1f / 16f;
            string face = block.GetProp("face", "wall").ToLowerInvariant();
            string facing = block.GetProp("facing", "north").ToLowerInvariant();
            bool powered = string.Equals(block.GetProp("powered"), "true", StringComparison.OrdinalIgnoreCase);
            float thick = powered ? 1 * p : 2 * p;
            int rot = FacingToSteps(facing);

            if (face == "floor")
                return new[] { RotatePart(0.5f, thick * 0.5f, 0.5f, 6 * p, thick, 4 * p, rot) };
            if (face == "ceiling")
                return new[] { RotatePart(0.5f, 1f - thick * 0.5f, 0.5f, 6 * p, thick, 4 * p, rot) };
            // wall
            return new[] { RotatePart(0.5f, 0.5f, 1f - thick * 0.5f, 6 * p, 4 * p, thick, rot) };
        }

        private static BlockBoxPart[] BuildLeverParts(LitematicBlock block)
        {
            const float p = 1f / 16f;
            string face = block.GetProp("face", "wall").ToLowerInvariant();
            string facing = block.GetProp("facing", "north").ToLowerInvariant();
            bool powered = string.Equals(block.GetProp("powered"), "true", StringComparison.OrdinalIgnoreCase);
            int rot = FacingToSteps(facing);
            float tilt = powered ? -0.65f : 0.65f;

            if (face == "floor")
            {
                return new[]
                {
                    RotatePart(0.5f, 1.5f * p, 0.5f, 6 * p, 3 * p, 8 * p, rot),
                    new BlockBoxPart { Cx = 0.5f, Cy = 7 * p, Cz = 0.5f, Sx = 2 * p, Sy = 10 * p, Sz = 2 * p, RotX = tilt, HasRotation = true }
                };
            }
            if (face == "ceiling")
            {
                return new[]
                {
                    RotatePart(0.5f, 14.5f * p, 0.5f, 6 * p, 3 * p, 8 * p, rot),
                    new BlockBoxPart { Cx = 0.5f, Cy = 9 * p, Cz = 0.5f, Sx = 2 * p, Sy = 10 * p, Sz = 2 * p, RotX = -tilt, HasRotation = true }
                };
            }
            // wall
            return new[]
            {
                RotatePart(0.5f, 0.5f, 14.5f * p, 6 * p, 8 * p, 3 * p, rot),
                RotatePartWithTilt(0.5f, 0.5f, 9.5f * p, 2 * p, 2 * p, 10 * p, rot, tilt, 0f)
            };
        }

        private static BlockBoxPart[] BuildGrindstoneParts(LitematicBlock block)
        {
            const float p = 1f / 16f;
            int rot = FacingToSteps(block.GetProp("facing", "north").ToLowerInvariant());
            string face = block.GetProp("face", "floor").ToLowerInvariant();
            if (face == "wall")
            {
                // 贴墙砂轮：轮盘居中，支架向墙面(+Z)伸出
                return new[]
                {
                    RotatePart(2.5f * p, 0.5f, 11 * p, 2 * p, 7 * p, 10 * p, rot),
                    RotatePart(13.5f * p, 0.5f, 11 * p, 2 * p, 7 * p, 10 * p, rot),
                    RotatePart(0.5f, 0.5f, 6 * p, 8 * p, 12 * p, 12 * p, rot)
                };
            }
            if (face == "ceiling")
            {
                // 挂顶砂轮
                return new[]
                {
                    RotatePart(2.5f * p, 11 * p, 0.5f, 2 * p, 10 * p, 7 * p, rot),
                    RotatePart(13.5f * p, 11 * p, 0.5f, 2 * p, 10 * p, 7 * p, rot),
                    RotatePart(0.5f, 6 * p, 0.5f, 8 * p, 12 * p, 12 * p, rot)
                };
            }
            // 落地砂轮（默认）
            return new[]
            {
                RotatePart(2.5f * p, 5 * p, 0.5f, 2 * p, 10 * p, 7 * p, rot),
                RotatePart(13.5f * p, 5 * p, 0.5f, 2 * p, 10 * p, 7 * p, rot),
                RotatePart(0.5f, 10 * p, 0.5f, 8 * p, 12 * p, 12 * p, rot)
            };
        }

        private static BlockBoxPart[] BuildTorchParts(string id, LitematicBlock block)
        {
            const float p = 1f / 16f;
            if (!id.Contains("wall"))
            {
                return new[] { Box(0.5f, 5 * p, 0.5f, 2 * p, 10 * p, 2 * p) };
            }

            string facing = block.GetProp("facing", "north").ToLowerInvariant();
            int rot = FacingToSteps(facing);
            // 墙上火把贴在 +Z 墙面并向前(-Z)倾斜约 22 度
            return new[] { RotatePartWithTilt(0.5f, 8 * p, 12.5f * p, 2 * p, 10 * p, 2 * p, rot, -0.38f, 0f) };
        }

        private static BlockBoxPart[] BuildSignParts(string id, LitematicBlock block)
        {
            const float p = 1f / 16f;
            if (id.EndsWith("_wall_sign"))
            {
                int rot = FacingToSteps(block.GetProp("facing", "north").ToLowerInvariant());
                return new[] { RotatePart(0.5f, 8 * p, 15 * p, 16 * p, 8 * p, 1.5f * p, rot) };
            }
            if (id.EndsWith("_hanging_sign"))
            {
                int rot = FacingToSteps(block.GetProp("facing", "north").ToLowerInvariant());
                return new[]
                {
                    RotatePart(4 * p, 13 * p, 0.5f, 1 * p, 6 * p, 1 * p, rot),
                    RotatePart(12 * p, 13 * p, 0.5f, 1 * p, 6 * p, 1 * p, rot),
                    RotatePart(0.5f, 5 * p, 0.5f, 14 * p, 10 * p, 2 * p, rot)
                };
            }
            // 立式告示牌
            int rotSteps;
            float yaw = 0f;
            if (int.TryParse(block.GetProp("rotation", "0"), out rotSteps))
                yaw = (float)(rotSteps * Math.PI / 8.0);
            return new[]
            {
                Box(0.5f, 4.5f * p, 0.5f, 2 * p, 9 * p, 2 * p),
                new BlockBoxPart { Cx = 0.5f, Cy = 12.5f * p, Cz = 0.5f, Sx = 16 * p, Sy = 8 * p, Sz = 1.5f * p, RotY = yaw, HasRotation = Math.Abs(yaw) > 0.001f }
            };
        }

        private static BlockBoxPart[] BuildLanternParts(LitematicBlock block)
        {
            const float p = 1f / 16f;
            bool hanging = string.Equals(block.GetProp("hanging"), "true", StringComparison.OrdinalIgnoreCase);
            if (hanging)
            {
                return new[]
                {
                    Box(0.5f, 4.5f * p, 0.5f, 6 * p, 7 * p, 6 * p),   // 主灯体 (y: 1..8)
                    Box(0.5f, 9 * p, 0.5f, 4 * p, 2 * p, 4 * p),      // 灯顶盖 (y: 8..10)
                    Box(0.5f, 13 * p, 0.5f, 2 * p, 6 * p, 2 * p)      // 悬挂链 (y: 10..16)
                };
            }
            return new[]
            {
                Box(0.5f, 3.5f * p, 0.5f, 6 * p, 7 * p, 6 * p),       // 落地灯体 (y: 0..7)
                Box(0.5f, 8 * p, 0.5f, 4 * p, 2 * p, 4 * p),          // 灯顶盖 (y: 7..9)
                Box(0.5f, 10 * p, 0.5f, 2 * p, 2 * p, 2 * p)          // 提环 (y: 9..11)
            };
        }

        // ----------------- 辅助方法 -----------------

        private enum ConnectionKind { Fence, Wall, GlassPane, IronBars }

        private static bool ResolveConnection(LitematicBlock block, LitematicModel model, string dirKey, int dx, int dz, ConnectionKind kind)
        {
            string val = block.GetProp(dirKey);
            if (!string.IsNullOrEmpty(val))
            {
                return !string.Equals(val, "false", StringComparison.OrdinalIgnoreCase) &&
                       !string.Equals(val, "none", StringComparison.OrdinalIgnoreCase);
            }

            if (model == null || model.BlockLookup == null) return false;
            LitematicBlock neighbor;
            if (!model.BlockLookup.TryGetValue(LitematicModel.PackCoord(block.X + dx, block.Y, block.Z + dz), out neighbor) || neighbor == null)
                return false;

            if (LitematicParser.IsFullOpaqueCube(neighbor)) return true;

            string nid = StripNamespace(neighbor.Name ?? "");
            switch (kind)
            {
                case ConnectionKind.Fence:
                    return (nid.EndsWith("_fence") && !nid.EndsWith("_fence_gate")) || nid.EndsWith("_fence_gate");
                case ConnectionKind.Wall:
                    return nid.EndsWith("_wall") || nid.EndsWith("_fence_gate") || nid == "iron_bars" || nid.EndsWith("_glass_pane");
                case ConnectionKind.GlassPane:
                case ConnectionKind.IronBars:
                    return nid.EndsWith("_glass_pane") || nid == "glass_pane" || nid == "iron_bars" || nid.EndsWith("_wall");
                default:
                    return false;
            }
        }

        private static int FacingToSteps(string facing)
        {
            switch (facing)
            {
                case "east": return 1;
                case "south": return 2;
                case "west": return 3;
                default: return 0; // north
            }
        }

        private static BlockBoxPart Box(float cx, float cy, float cz, float sx, float sy, float sz)
        {
            return new BlockBoxPart { Cx = cx, Cy = cy, Cz = cz, Sx = sx, Sy = sy, Sz = sz };
        }

        private static BlockBoxPart RotatePart(float cx, float cy, float cz, float sx, float sy, float sz, int steps)
        {
            float dx = cx - 0.5f;
            float dz = cz - 0.5f;
            float rx = dx, rz = dz, rsx = sx, rsz = sz;
            switch (steps & 3)
            {
                case 1: rx = -dz; rz = dx; rsx = sz; rsz = sx; break;  // east (+90°)
                case 2: rx = -dx; rz = -dz; break;                     // south (180°)
                case 3: rx = dz; rz = -dx; rsx = sz; rsz = sx; break;  // west (-90°)
            }
            return new BlockBoxPart { Cx = 0.5f + rx, Cy = cy, Cz = 0.5f + rz, Sx = rsx, Sy = sy, Sz = rsz };
        }

        private static BlockBoxPart RotatePartWithTilt(float cx, float cy, float cz, float sx, float sy, float sz, int steps, float localRotX, float localRotZ)
        {
            var part = RotatePart(cx, cy, cz, sx, sy, sz, steps);
            part.HasRotation = true;
            switch (steps & 3)
            {
                case 1: part.RotZ = -localRotX; part.RotX = localRotZ; break;
                case 2: part.RotX = -localRotX; part.RotZ = -localRotZ; break;
                case 3: part.RotZ = localRotX; part.RotX = -localRotZ; break;
                default: part.RotX = localRotX; part.RotZ = localRotZ; break;
            }
            return part;
        }
    }
}
