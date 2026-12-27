using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopPet.Wpf
{
    internal sealed partial class MinecraftSkinRenderer
    {
        public void SetBlockTextureDir(string dir)
        {
            string normalized = (dir ?? "").Trim();
            if (string.Equals(normalized, loadedBlockDir, StringComparison.OrdinalIgnoreCase)) return;
            loadedBlockDir = normalized;
            jsonModelLoader.SetAssetRootFromBlockTextureDir(loadedBlockDir);
            if (!string.Equals(sharedBlockTexDir, loadedBlockDir, StringComparison.OrdinalIgnoreCase))
            {
                sharedBlockTexCache.Clear();
                sharedBlockTexDir = loadedBlockDir;
            }
            fireFrames = null;
            soulFireFrames = null;
            cachedScene = null;
        }

        private static Tex2D GetOrLoadBedrockTexture(BedrockModelData model, List<Tex2D> cache, int idx)
        {
            if (model == null || cache == null || idx < 0) return null;
            int maxCount = Math.Max(model.TextureNames.Count, Math.Max(model.TexturePngBytes.Count, model.TexturePaths.Count));
            if (idx >= maxCount) return null;
            while (cache.Count <= idx) cache.Add(null);

            Tex2D existing = cache[idx];
            if (existing != null) return existing;

            byte[] png = idx < model.TexturePngBytes.Count ? model.TexturePngBytes[idx] : null;
            Tex2D loaded = null;
            if (png != null && png.Length > 0)
            {
                loaded = LoadTextureBytes(png);
            }
            else if (idx < model.TexturePaths.Count && !string.IsNullOrEmpty(model.TexturePaths[idx]))
            {
                loaded = LoadTextureFile(model.TexturePaths[idx]);
            }
            if (loaded != null) cache[idx] = loaded;
            return loaded;
        }

        private Tex2D GetBlockTex(string name, byte fallbackR, byte fallbackG, byte fallbackB, bool tintGrass = false, string overlayName = null)
        {
            string cacheKey = name + "|" + tintGrass + "|" + (overlayName ?? "");
            Tex2D cached;
            if (sharedBlockTexCache.TryGetValue(cacheKey, out cached)) return cached;

            Tex2D tex = null;
            byte[] pngBytes;
            if (BlockTextureAssetStore.TryReadBlockPng(loadedBlockDir, name, out pngBytes))
            {
                tex = LoadTextureBytes(pngBytes, cropVerticalStrip: true);
                if (tex != null && tintGrass)
                {
                    // 原版草地嫩绿染色 (#7CBD6B)
                    tex = CloneWithTint(tex, 0.49f, 0.75f, 0.42f);
                }
                if (tex != null && !string.IsNullOrEmpty(overlayName))
                {
                    byte[] ovBytes;
                    if (BlockTextureAssetStore.TryReadBlockPng(loadedBlockDir, overlayName, out ovBytes))
                    {
                        var ov = LoadTextureBytes(ovBytes, cropVerticalStrip: true);
                        if (ov != null && ov.W == tex.W && ov.H == tex.H)
                        {
                            var tintedOv = CloneWithTint(ov, 0.49f, 0.75f, 0.42f);
                            tex = AlphaComposite(tex, tintedOv);
                        }
                    }
                }
            }

            if (tex == null) tex = MakeSolidTex(fallbackR, fallbackG, fallbackB);
            sharedBlockTexCache.Set(cacheKey, tex);
            return tex;
        }

        private Tex2D GetBlockTexTinted(string name, byte fallbackR, byte fallbackG, byte fallbackB, float tr, float tg, float tb)
        {
            string cacheKey = string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}|tint:{1:0.##},{2:0.##},{3:0.##}", name, tr, tg, tb);
            Tex2D cached;
            if (sharedBlockTexCache.TryGetValue(cacheKey, out cached)) return cached;

            Tex2D tex = null;
            byte[] pngBytes;
            if (BlockTextureAssetStore.TryReadBlockPng(loadedBlockDir, name, out pngBytes))
            {
                tex = LoadTextureBytes(pngBytes, cropVerticalStrip: true);
                if (tex != null) tex = CloneWithTint(tex, tr, tg, tb);
            }

            if (tex == null) tex = MakeSolidTex(fallbackR, fallbackG, fallbackB);
            sharedBlockTexCache.Set(cacheKey, tex);
            return tex;
        }

        private static bool TryGetFoliageTint(string id, out float tr, out float tg, out float tb)
        {
            tr = tg = tb = 1f;
            if (string.IsNullOrEmpty(id)) return false;
            if (id == "cherry_leaves" || id == "azalea_leaves" || id == "flowering_azalea_leaves" || id == "pale_oak_leaves")
                return false;
            if (id == "spruce_leaves")
            {
                tr = 0.38f; tg = 0.60f; tb = 0.38f;
                return true;
            }
            if (id == "birch_leaves")
            {
                tr = 0.50f; tg = 0.65f; tb = 0.33f;
                return true;
            }
            if (id.EndsWith("_leaves", StringComparison.Ordinal))
            {
                tr = 0.47f; tg = 0.72f; tb = 0.30f;
                return true;
            }
            if (id == "short_grass" || id == "grass" || id == "tall_grass" ||
                id == "fern" || id == "large_fern" || id == "vine" ||
                id == "lily_pad" || id == "sugar_cane")
            {
                tr = 0.49f; tg = 0.75f; tb = 0.42f;
                return true;
            }
            return false;
        }

        private static void GetPlantFallbackColor(string id, out byte r, out byte g, out byte b)
        {
            switch (id)
            {
                case "dandelion":
                case "sunflower":
                case "wildflowers": r = 245; g = 210; b = 65; return;
                case "poppy":
                case "red_tulip":
                case "rose_bush": r = 215; g = 55; b = 55; return;
                case "blue_orchid": r = 65; g = 185; b = 235; return;
                case "cornflower": r = 75; g = 120; b = 225; return;
                case "allium":
                case "lilac": r = 185; g = 110; b = 210; return;
                case "pink_tulip":
                case "peony":
                case "pink_petals": r = 235; g = 145; b = 185; return;
                case "orange_tulip":
                case "torchflower": r = 240; g = 135; b = 45; return;
                case "azure_bluet":
                case "white_tulip":
                case "oxeye_daisy":
                case "lily_of_the_valley": r = 235; g = 238; b = 242; return;
                case "wither_rose": r = 55; g = 45; b = 48; return;
                default: r = 95; g = 165; b = 75; return;
            }
        }


        private static void UpdateSolidTexAlpha(Tex2D tex, byte r, byte g, byte b, byte a)
        {
            tex.Bgra[0] = b;
            tex.Bgra[1] = g;
            tex.Bgra[2] = r;
            tex.Bgra[3] = a;
        }


        private static Tex2D MakeSolidTexAlpha(byte r, byte g, byte b, byte a)
        {
            return new Tex2D { Bgra = new byte[] { b, g, r, a }, W = 1, H = 1 };
        }


        private void ResolveBlockTextures(LitematicBlock block, out Tex2D top, out Tex2D bottom, out Tex2D side, out Tex2D front, out byte frontFaceBit)
        {
            front = null;
            frontFaceBit = 0;
            string fullName = block != null ? block.Name : "";
            string id = (fullName ?? "").Replace("minecraft:", "").Trim().ToLowerInvariant();
            if (id.EndsWith("_door"))
            {
                string half = block != null ? block.GetProp("half", "lower").ToLowerInvariant() : "lower";
                string suffix = half == "upper" ? "_top" : "_bottom";
                top = bottom = side = GetBlockTex(id + suffix, 158, 122, 78);
                return;
            }
            if (id == "furnace" || id == "blast_furnace" || id == "smoker")
            {
                top = GetBlockTex(id + "_top", 130, 130, 134);
                bottom = (id == "smoker" && TryBlockFileExists("smoker_bottom"))
                    ? GetBlockTex("smoker_bottom", 122, 122, 126)
                    : top;
                side = GetBlockTex(id + "_side", 122, 122, 126);
                bool lit = block != null && string.Equals(block.GetProp("lit", "false"), "true", StringComparison.OrdinalIgnoreCase);
                string frontName = lit ? (id + "_front_on") : (id + "_front");
                front = TryBlockFileExists(frontName) ? GetBlockTex(frontName, 118, 118, 122) : side;
                string facing = block != null ? block.GetProp("facing", "north").ToLowerInvariant() : "north";
                frontFaceBit = facing == "south" ? (byte)1
                    : facing == "north" ? (byte)2
                    : facing == "east" ? (byte)4
                    : facing == "west" ? (byte)8
                    : (byte)2;
                return;
            }
            if (id == "candle" || id.EndsWith("_candle"))
            {
                bool lit = block != null && string.Equals(block.GetProp("lit", "false"), "true", StringComparison.OrdinalIgnoreCase);
                string texName = (lit && TryBlockFileExists(id + "_lit")) ? (id + "_lit") : id;
                var raw = GetBlockTex(texName, 235, 222, 190);
                side = CropBlockSubTex(raw, 0, 8, 2, 6);
                top = CropBlockSubTex(raw, 0, 6, 2, 2);
                bottom = CropBlockSubTex(raw, 0, 14, 2, 2);
                return;
            }
            if (MinecraftBlockGeometry.IsDoublePlant(id))
            {
                bool isUpper = block != null && string.Equals(block.GetProp("half", "lower"), "upper", StringComparison.OrdinalIgnoreCase);
                string texName;
                if (id == "sunflower")
                {
                    texName = isUpper
                        ? (TryBlockFileExists("sunflower_front") ? "sunflower_front" : "sunflower_top")
                        : "sunflower_bottom";
                }
                else
                {
                    texName = id + (isUpper ? "_top" : "_bottom");
                }
                byte pr, pg, pb;
                GetPlantFallbackColor(id, out pr, out pg, out pb);
                float tr, tg, tb;
                Tex2D plantTex = TryGetFoliageTint(id, out tr, out tg, out tb)
                    ? GetBlockTexTinted(texName, pr, pg, pb, tr, tg, tb)
                    : GetBlockTex(texName, pr, pg, pb);
                top = bottom = side = plantTex;
                return;
            }
            ResolveBlockTextures(fullName, out top, out bottom, out side);
        }

        private Tex2D ResolvePottedPlantTexture(string plantId)
        {
            if (string.IsNullOrEmpty(plantId)) return null;
            if (plantId == "cactus") return GetBlockTex("cactus_side", 65, 130, 50);
            if (plantId == "bamboo") return GetBlockTex("bamboo_stalk", 105, 165, 55);
            if (plantId == "azalea_bush") return GetBlockTex("azalea_plant", 100, 155, 70);
            if (plantId == "flowering_azalea_bush") return GetBlockTex("flowering_azalea_side", 160, 110, 185);
            byte pr, pg, pb;
            GetPlantFallbackColor(plantId, out pr, out pg, out pb);
            float tr, tg, tb;
            if (TryGetFoliageTint(plantId, out tr, out tg, out tb))
                return GetBlockTexTinted(plantId, pr, pg, pb, tr, tg, tb);
            return GetBlockTex(plantId, pr, pg, pb);
        }

        private void ResolveBlockTextures(string fullName, out Tex2D top, out Tex2D bottom, out Tex2D side)
        {
            string id = (fullName ?? "").Replace("minecraft:", "").Trim().ToLowerInvariant();
            if (id == "grass_block")
            {
                top = GetBlockTex("grass_block_top", 124, 189, 107, tintGrass: true);
                side = GetBlockTex("grass_block_side", 134, 96, 67, tintGrass: false, overlayName: "grass_block_side_overlay");
                bottom = GetBlockTex("dirt", 134, 96, 67);
                return;
            }
            if (id == "bookshelf")
            {
                top = bottom = GetBlockTex("oak_planks", 168, 134, 86);
                side = GetBlockTex("bookshelf", 142, 108, 68);
                return;
            }
            if (id == "enchanting_table")
            {
                top = GetBlockTex("enchanting_table_top", 150, 40, 50);
                side = GetBlockTex("enchanting_table_side", 45, 35, 65);
                bottom = GetBlockTex("enchanting_table_bottom", 30, 25, 45);
                return;
            }
            if (id == "jukebox")
            {
                top = GetBlockTex("jukebox_top", 104, 68, 48);
                side = bottom = GetBlockTex("jukebox_side", 96, 60, 42);
                return;
            }
            if (id == "crafting_table")
            {
                top = GetBlockTex("crafting_table_top", 168, 120, 76);
                side = GetBlockTex("crafting_table_side", 150, 108, 68);
                bottom = GetBlockTex("oak_planks", 168, 134, 86);
                return;
            }
            if (id == "quartz_block")
            {
                top = GetBlockTex("quartz_block_top", 236, 232, 224);
                side = GetBlockTex("quartz_block_side", 232, 228, 220);
                bottom = GetBlockTex("quartz_block_bottom", 232, 228, 220);
                return;
            }
            if (id == "smooth_quartz")
            {
                top = bottom = side = GetBlockTex("quartz_block_bottom", 236, 232, 224);
                return;
            }
            if (id == "quartz_pillar")
            {
                top = bottom = GetBlockTex("quartz_pillar_top", 234, 230, 222);
                side = GetBlockTex("quartz_pillar", 230, 226, 218);
                return;
            }
            if (id.EndsWith("_carpet"))
            {
                string wool = id.Substring(0, id.Length - 7) + "_wool";
                top = bottom = side = GetBlockTex(wool, 220, 200, 210);
                return;
            }
            if (id.EndsWith("_slab"))
            {
                string baseName = ResolveDerivedTexName(id.Substring(0, id.Length - 5));
                if (id == "smooth_stone_slab")
                {
                    top = bottom = GetBlockTex("smooth_stone", 160, 160, 160);
                    side = GetBlockTex("smooth_stone_slab_side", 155, 155, 155);
                }
                else
                {
                    top = bottom = side = GetBlockTex(baseName, 168, 134, 86);
                }
                return;
            }
            if (id.EndsWith("_stairs"))
            {
                string baseName = ResolveDerivedTexName(id.Substring(0, id.Length - 7));
                top = bottom = side = GetBlockTex(baseName, 168, 134, 86);
                return;
            }
            if (id.EndsWith("_fence_gate"))
            {
                string baseName = ResolveDerivedTexName(id.Substring(0, id.Length - 11));
                top = bottom = side = GetBlockTex(baseName, 156, 120, 76);
                return;
            }
            if (id.EndsWith("_fence"))
            {
                string baseName = ResolveDerivedTexName(id.Substring(0, id.Length - 6));
                top = bottom = side = GetBlockTex(baseName, 156, 120, 76);
                return;
            }
            if (id.EndsWith("_wall"))
            {
                string baseName = ResolveDerivedTexName(id.Substring(0, id.Length - 5));
                top = bottom = side = GetBlockTex(baseName, 145, 145, 145);
                return;
            }
            if (id.EndsWith("_trapdoor"))
            {
                top = bottom = side = GetBlockTex(id, 150, 115, 72);
                return;
            }
            if (id.EndsWith("_glass_pane"))
            {
                string glassName = id.Substring(0, id.Length - 5);
                top = bottom = side = GetBlockTex(glassName, 200, 232, 245);
                return;
            }
            if (id == "glass_pane")
            {
                top = bottom = side = GetBlockTex("glass", 210, 235, 245);
                return;
            }
            if (id == "iron_bars")
            {
                top = bottom = side = GetBlockTex("iron_bars", 130, 136, 142);
                return;
            }
            if (id.EndsWith("_pressure_plate") || id.EndsWith("_button"))
            {
                string baseName = id.EndsWith("_button")
                    ? id.Substring(0, id.Length - 7)
                    : id.Substring(0, id.Length - 15);
                if (TryBlockFileExists(baseName + "_planks")) baseName += "_planks";
                top = bottom = side = GetBlockTex(baseName, 160, 145, 120);
                return;
            }
            if (id == "lantern")
            {
                var raw = GetBlockTex("lantern", 245, 195, 95);
                side = CropBlockSubTex(raw, 0, 2, 6, 7);
                top = bottom = CropBlockSubTex(raw, 0, 9, 6, 6);
                return;
            }
            if (id == "soul_lantern")
            {
                var raw = GetBlockTex("soul_lantern", 95, 225, 235);
                side = CropBlockSubTex(raw, 0, 2, 6, 7);
                top = bottom = CropBlockSubTex(raw, 0, 9, 6, 6);
                return;
            }
            if (id == "torch" || id == "wall_torch")
            {
                var raw = GetBlockTex("torch", 255, 205, 95);
                side = CropBlockSubTex(raw, 7, 6, 2, 10);
                top = bottom = CropBlockSubTex(raw, 7, 6, 2, 2);
                return;
            }
            if (id == "soul_torch" || id == "soul_wall_torch")
            {
                var raw = GetBlockTex("soul_torch", 95, 230, 240);
                side = CropBlockSubTex(raw, 7, 6, 2, 10);
                top = bottom = CropBlockSubTex(raw, 7, 6, 2, 2);
                return;
            }
            if (id == "redstone_torch" || id == "redstone_wall_torch")
            {
                var raw = GetBlockTex("redstone_torch", 235, 65, 55);
                side = CropBlockSubTex(raw, 7, 6, 2, 10);
                top = bottom = CropBlockSubTex(raw, 7, 6, 2, 2);
                return;
            }
            if (id == "grindstone")
            {
                side = GetBlockTex("grindstone_side", 136, 136, 140);
                top = bottom = GetBlockTex("grindstone_round", 150, 150, 154);
                return;
            }
            if (id == "water")
            {
                Tex2D raw;
                if (!sharedBlockTexCache.TryGetValue("water_tinted", out raw))
                {
                    var wTex = GetBlockTex("water_still", 62, 118, 225);
                    raw = CloneWithTintAndAlpha(wTex, 0.28f, 0.54f, 0.98f, 175);
                    sharedBlockTexCache.Set("water_tinted", raw);
                }
                top = bottom = side = raw;
                return;
            }
            if (id == "lava")
            {
                top = bottom = side = GetBlockTex("lava_still", 238, 108, 32);
                return;
            }
            if (id == "chest" || id == "trapped_chest")
            {
                top = bottom = side = GetBlockTex("oak_planks", 168, 122, 62);
                return;
            }
            if (id == "ender_chest")
            {
                top = bottom = side = GetBlockTex("obsidian", 32, 46, 52);
                return;
            }
            if (id == "candle" || id.EndsWith("_candle"))
            {
                top = bottom = side = GetBlockTex(id, 235, 222, 190);
                return;
            }
            if (id == "fire")
            {
                top = bottom = side = GetBlockTex("fire_0", 255, 145, 35);
                return;
            }
            if (id == "soul_fire")
            {
                top = bottom = side = GetBlockTex("soul_fire_0", 75, 220, 240);
                return;
            }
            if (id == "lever")
            {
                top = bottom = side = GetBlockTex("cobblestone", 128, 128, 128);
                return;
            }
            if (id.EndsWith("_wall_sign") || id.EndsWith("_hanging_sign") || id.EndsWith("_sign"))
            {
                int idx = id.IndexOf("_wall_sign");
                if (idx < 0) idx = id.IndexOf("_hanging_sign");
                if (idx < 0) idx = id.IndexOf("_sign");
                string wood = idx > 0 ? id.Substring(0, idx) + "_planks" : "oak_planks";
                top = bottom = side = GetBlockTex(wood, 168, 134, 86);
                return;
            }
            if (id.EndsWith("_log"))
            {
                top = bottom = GetBlockTex(id + "_top", 140, 110, 75);
                side = GetBlockTex(id, 100, 75, 48);
                return;
            }
            if (MinecraftBlockGeometry.IsFlowerPot(id))
            {
                var rawPot = GetBlockTex("flower_pot", 140, 82, 62);
                side = bottom = CropBlockSubTex(rawPot, 5, 10, 6, 6);
                top = GetBlockTex("dirt", 134, 96, 67);
                return;
            }
            float ftr, ftg, ftb;
            if (TryGetFoliageTint(id, out ftr, out ftg, out ftb))
            {
                byte fr = (byte)(ftr * 185f);
                byte fg = (byte)(ftg * 195f);
                byte fb = (byte)(ftb * 185f);
                top = bottom = side = GetBlockTexTinted(id, fr, fg, fb, ftr, ftg, ftb);
                return;
            }
            if (MinecraftBlockGeometry.IsCrossPlant(id) || MinecraftBlockGeometry.IsGroundPetal(id))
            {
                byte pr, pg, pb;
                GetPlantFallbackColor(id, out pr, out pg, out pb);
                top = bottom = side = GetBlockTex(id, pr, pg, pb);
                return;
            }
            top = bottom = side = GetBlockTex(id, 165, 175, 185);
        }

        private static Tex2D CropBlockSubTex(Tex2D src, int x16, int y16, int w16, int h16)
        {
            if (src == null || src.Bgra == null || src.W < 16 || src.H < 16) return src;
            int scale = Math.Max(1, src.W / 16);
            int sx = Math.Max(0, x16 * scale);
            int sy = Math.Max(0, y16 * scale);
            int sw = Math.Min(src.W - sx, w16 * scale);
            int sh = Math.Min(src.H - sy, h16 * scale);
            if (sw <= 0 || sh <= 0) return src;

            byte[] dst = new byte[sw * sh * 4];
            for (int row = 0; row < sh; row++)
            {
                int srcOff = ((sy + row) * src.W + sx) * 4;
                int dstOff = row * sw * 4;
                Buffer.BlockCopy(src.Bgra, srcOff, dst, dstOff, sw * 4);
            }
            return new Tex2D { Bgra = dst, W = sw, H = sh };
        }

        private string ResolveDerivedTexName(string baseName)
        {
            if (baseName.StartsWith("waxed_", StringComparison.Ordinal))
                baseName = baseName.Substring(6);
            if (baseName == "purpur") return "purpur_block";
            if (baseName == "quartz" || baseName == "smooth_quartz") return "quartz_block_top";
            if (baseName == "sandstone" || baseName == "smooth_sandstone") return "sandstone_top";
            if (baseName == "red_sandstone" || baseName == "smooth_red_sandstone") return "red_sandstone_top";
            if (TryBlockFileExists(baseName)) return baseName;
            if (TryBlockFileExists(baseName + "_planks")) return baseName + "_planks";
            if (TryBlockFileExists(baseName + "s")) return baseName + "s";
            if (TryBlockFileExists(baseName + "_block_top")) return baseName + "_block_top";
            if (TryBlockFileExists(baseName + "_top")) return baseName + "_top";
            return baseName;
        }

        private bool TryBlockFileExists(string name)
        {
            return BlockTextureAssetStore.Exists(loadedBlockDir, name);
        }


        private static Tex2D DecodeBitmapToTex2D(BitmapSource src, bool cropVerticalStrip)
        {
            var formatted = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
            int w = formatted.PixelWidth, h = formatted.PixelHeight;
            // 原版动态贴图（如 sea_lantern 16x80）垂直拼帧，仅在方块贴图路径裁剪首帧正方形
            int cropH = (cropVerticalStrip && h > w && w >= 8 && (h % w == 0)) ? w : h;
            byte[] pixels = new byte[w * cropH * 4];
            formatted.CopyPixels(new Int32Rect(0, 0, w, cropH), pixels, w * 4, 0);
            return new Tex2D { Bgra = pixels, W = w, H = cropH };
        }

        private static Tex2D[] DecodeBitmapToFrames(BitmapSource src)
        {
            var formatted = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
            int w = formatted.PixelWidth, h = formatted.PixelHeight;
            if (h > w && w >= 8 && (h % w == 0))
            {
                int count = h / w;
                var frames = new Tex2D[count];
                int stride = w * 4;
                for (int i = 0; i < count; i++)
                {
                    byte[] pixels = new byte[w * w * 4];
                    formatted.CopyPixels(new Int32Rect(0, i * w, w, w), pixels, stride, 0);
                    frames[i] = new Tex2D { Bgra = pixels, W = w, H = w };
                }
                return frames;
            }
            byte[] single = new byte[w * h * 4];
            formatted.CopyPixels(new Int32Rect(0, 0, w, h), single, w * 4, 0);
            return new[] { new Tex2D { Bgra = single, W = w, H = h } };
        }

        private static Tex2D LoadTextureBytes(byte[] pngBytes, bool cropVerticalStrip = false)
        {
            if (pngBytes == null || pngBytes.Length == 0) return null;
            try
            {
                using (var ms = new MemoryStream(pngBytes))
                {
                    var src = new BitmapImage();
                    src.BeginInit();
                    src.CacheOption = BitmapCacheOption.OnLoad;
                    src.StreamSource = ms;
                    src.EndInit();
                    src.Freeze();
                    return DecodeBitmapToTex2D(src, cropVerticalStrip);
                }
            }
            catch { return null; }
        }


        private Tex2D[] GetFireFrames(bool soul)
        {
            if (soul && soulFireFrames != null) return soulFireFrames;
            if (!soul && fireFrames != null) return fireFrames;

            Tex2D[] loaded = null;
            byte[] pngBytes;
            if (BlockTextureAssetStore.TryReadBlockPng(loadedBlockDir, soul ? "soul_fire_0" : "fire_0", out pngBytes))
            {
                loaded = LoadAnimatedTextureFramesFromBytes(pngBytes);
            }
            if (loaded == null || loaded.Length == 0)
            {
                loaded = new[] { soul ? MakeSolidTex(75, 220, 240) : MakeSolidTex(255, 145, 35) };
            }
            if (soul) soulFireFrames = loaded;
            else fireFrames = loaded;
            return loaded;
        }

        private static Tex2D[] LoadAnimatedTextureFramesFromBytes(byte[] pngBytes)
        {
            if (pngBytes == null || pngBytes.Length == 0) return null;
            try
            {
                using (var ms = new MemoryStream(pngBytes))
                {
                    var src = new BitmapImage();
                    src.BeginInit();
                    src.CacheOption = BitmapCacheOption.OnLoad;
                    src.StreamSource = ms;
                    src.EndInit();
                    src.Freeze();
                    return DecodeBitmapToFrames(src);
                }
            }
            catch { return null; }
        }

        private static Tex2D[] LoadAnimatedTextureFrames(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            try
            {
                var src = new BitmapImage();
                src.BeginInit();
                src.CacheOption = BitmapCacheOption.OnLoad;
                src.UriSource = new Uri(path, UriKind.Absolute);
                src.EndInit();
                src.Freeze();
                return DecodeBitmapToFrames(src);
            }
            catch { return null; }
        }

        private static Tex2D LoadTextureFile(string path, bool cropVerticalStrip = true)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            try
            {
                var src = new BitmapImage();
                src.BeginInit();
                src.CacheOption = BitmapCacheOption.OnLoad;
                src.UriSource = new Uri(path, UriKind.Absolute);
                src.EndInit();
                src.Freeze();
                return DecodeBitmapToTex2D(src, cropVerticalStrip);
            }
            catch { return null; }
        }

        private static Tex2D CloneWithTintAndAlpha(Tex2D src, float tr, float tg, float tb, byte alpha)
        {
            byte[] dst = new byte[src.Bgra.Length];
            for (int i = 0; i < dst.Length; i += 4)
            {
                dst[i] = ClampByte(src.Bgra[i] * tb);
                dst[i + 1] = ClampByte(src.Bgra[i + 1] * tg);
                dst[i + 2] = ClampByte(src.Bgra[i + 2] * tr);
                dst[i + 3] = alpha;
            }
            return new Tex2D { Bgra = dst, W = src.W, H = src.H };
        }

        private static Tex2D CloneWithTint(Tex2D src, float tr, float tg, float tb)
        {
            byte[] dst = new byte[src.Bgra.Length];
            for (int i = 0; i < dst.Length; i += 4)
            {
                dst[i] = ClampByte(src.Bgra[i] * tb);
                dst[i + 1] = ClampByte(src.Bgra[i + 1] * tg);
                dst[i + 2] = ClampByte(src.Bgra[i + 2] * tr);
                dst[i + 3] = src.Bgra[i + 3];
            }
            return new Tex2D { Bgra = dst, W = src.W, H = src.H };
        }

        private static Tex2D AlphaComposite(Tex2D bottom, Tex2D top)
        {
            byte[] dst = new byte[bottom.Bgra.Length];
            Buffer.BlockCopy(bottom.Bgra, 0, dst, 0, dst.Length);
            for (int i = 0; i < dst.Length; i += 4)
            {
                byte a = top.Bgra[i + 3];
                if (a > 20)
                {
                    dst[i] = top.Bgra[i];
                    dst[i + 1] = top.Bgra[i + 1];
                    dst[i + 2] = top.Bgra[i + 2];
                    dst[i + 3] = 255;
                }
            }
            return new Tex2D { Bgra = dst, W = bottom.W, H = bottom.H };
        }

        private static Tex2D MakeSolidTex(byte r, byte g, byte b)
        {
            return new Tex2D { Bgra = new byte[] { b, g, r, 255 }, W = 1, H = 1 };
        }

        private static byte ClampByte(float v)
        {
            if (v <= 0f) return 0;
            if (v >= 255f) return 255;
            return (byte)v;
        }
    }
}
