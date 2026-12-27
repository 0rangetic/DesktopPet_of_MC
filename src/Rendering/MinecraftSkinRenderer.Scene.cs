using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace DesktopPet.Wpf
{
    internal sealed partial class MinecraftSkinRenderer
    {
        private static string LightingTunePath
        {
            get
            {
                return Path.Combine(DesktopPetStore.ConfigFolder, "lighting-tune.json");
            }
        }

        private void PollLightingTune()
        {
            var now = DateTime.UtcNow;
            if ((now - lastTunePollUtc).TotalSeconds < 5.0) return;
            lastTunePollUtc = now;

            try
            {
                string path = LightingTunePath;
                if (!File.Exists(path))
                {
                    string dir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    var defaults = new Dictionary<string, object>
                    {
                        { "NightOutdoorR", lightingTune.NightOutdoorR },
                        { "NightOutdoorG", lightingTune.NightOutdoorG },
                        { "NightOutdoorB", lightingTune.NightOutdoorB },
                        { "NightIndoorR", lightingTune.NightIndoorR },
                        { "NightIndoorG", lightingTune.NightIndoorG },
                        { "NightIndoorB", lightingTune.NightIndoorB },
                        { "SunsetOutdoorR", lightingTune.SunsetOutdoorR },
                        { "SunsetOutdoorG", lightingTune.SunsetOutdoorG },
                        { "SunsetOutdoorB", lightingTune.SunsetOutdoorB },
                        { "SunsetIndoorR", lightingTune.SunsetIndoorR },
                        { "SunsetIndoorG", lightingTune.SunsetIndoorG },
                        { "SunsetIndoorB", lightingTune.SunsetIndoorB },
                        { "DayIndoorScale", lightingTune.DayIndoorScale },
                        { "BlockLightRadius", lightingTune.BlockLightRadius },
                        { "BlockLightR", lightingTune.BlockLightR },
                        { "BlockLightG", lightingTune.BlockLightG },
                        { "BlockLightB", lightingTune.BlockLightB },
                        { "BlockLightStrength", lightingTune.BlockLightStrength },
                        { "EmissiveMinBright", lightingTune.EmissiveMinBright },
                        { "PetMinBrightness", lightingTune.PetMinBrightness }
                    };
                    File.WriteAllText(path, new JavaScriptSerializer().Serialize(defaults), new UTF8Encoding(false));
                    lastTuneWriteUtc = File.GetLastWriteTimeUtc(path);
                    return;
                }

                var writeUtc = File.GetLastWriteTimeUtc(path);
                if (writeUtc == lastTuneWriteUtc) return;
                lastTuneWriteUtc = writeUtc;

                string json = File.ReadAllText(path, Encoding.UTF8);
                var dict = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
                if (dict == null) return;

                lightingTune.NightOutdoorR = ReadTuneFloat(dict, "NightOutdoorR", lightingTune.NightOutdoorR);
                lightingTune.NightOutdoorG = ReadTuneFloat(dict, "NightOutdoorG", lightingTune.NightOutdoorG);
                lightingTune.NightOutdoorB = ReadTuneFloat(dict, "NightOutdoorB", lightingTune.NightOutdoorB);
                lightingTune.NightIndoorR = ReadTuneFloat(dict, "NightIndoorR", lightingTune.NightIndoorR);
                lightingTune.NightIndoorG = ReadTuneFloat(dict, "NightIndoorG", lightingTune.NightIndoorG);
                lightingTune.NightIndoorB = ReadTuneFloat(dict, "NightIndoorB", lightingTune.NightIndoorB);
                lightingTune.SunsetOutdoorR = ReadTuneFloat(dict, "SunsetOutdoorR", lightingTune.SunsetOutdoorR);
                lightingTune.SunsetOutdoorG = ReadTuneFloat(dict, "SunsetOutdoorG", lightingTune.SunsetOutdoorG);
                lightingTune.SunsetOutdoorB = ReadTuneFloat(dict, "SunsetOutdoorB", lightingTune.SunsetOutdoorB);
                lightingTune.SunsetIndoorR = ReadTuneFloat(dict, "SunsetIndoorR", lightingTune.SunsetIndoorR);
                lightingTune.SunsetIndoorG = ReadTuneFloat(dict, "SunsetIndoorG", lightingTune.SunsetIndoorG);
                lightingTune.SunsetIndoorB = ReadTuneFloat(dict, "SunsetIndoorB", lightingTune.SunsetIndoorB);
                lightingTune.DayIndoorScale = ReadTuneFloat(dict, "DayIndoorScale", lightingTune.DayIndoorScale);
                lightingTune.BlockLightRadius = Math.Max(0.5f, ReadTuneFloat(dict, "BlockLightRadius", lightingTune.BlockLightRadius));
                lightingTune.BlockLightR = ReadTuneFloat(dict, "BlockLightR", lightingTune.BlockLightR);
                lightingTune.BlockLightG = ReadTuneFloat(dict, "BlockLightG", lightingTune.BlockLightG);
                lightingTune.BlockLightB = ReadTuneFloat(dict, "BlockLightB", lightingTune.BlockLightB);
                lightingTune.BlockLightStrength = ReadTuneFloat(dict, "BlockLightStrength", lightingTune.BlockLightStrength);
                lightingTune.EmissiveMinBright = ReadTuneFloat(dict, "EmissiveMinBright", lightingTune.EmissiveMinBright);
                lightingTune.PetMinBrightness = ReadTuneFloat(dict, "PetMinBrightness", lightingTune.PetMinBrightness);
            }
            catch { }
        }

        private static float ReadTuneFloat(Dictionary<string, object> dict, string key, float fallback)
        {
            object val;
            if (!dict.TryGetValue(key, out val) || val == null) return fallback;
            try { return Convert.ToSingle(val, System.Globalization.CultureInfo.InvariantCulture); }
            catch { return fallback; }
        }

        private void ResolveTimeOfDayWeights(out float dayW, out float sunsetW, out float nightW)
        {
            string mode = (LightingMode ?? "auto").Trim().ToLowerInvariant();
            if (mode == "day") { dayW = 1f; sunsetW = 0f; nightW = 0f; return; }
            if (mode == "sunset") { dayW = 0f; sunsetW = 1f; nightW = 0f; return; }
            if (mode == "night") { dayW = 0f; sunsetW = 0f; nightW = 1f; return; }

            double h = DateTime.Now.TimeOfDay.TotalHours;
            if (h >= 8.5 && h < 16.5) { dayW = 1f; sunsetW = 0f; nightW = 0f; }
            else if (h >= 16.5 && h < 18.0)
            {
                float t = (float)((h - 16.5) / 1.5);
                dayW = 1f - t; sunsetW = t; nightW = 0f;
            }
            else if (h >= 18.0 && h < 19.5)
            {
                float t = (float)((h - 18.0) / 1.5);
                dayW = 0f; sunsetW = 1f - t; nightW = t;
            }
            else if (h >= 5.5 && h < 7.0)
            {
                float t = (float)((h - 5.5) / 1.5);
                dayW = 0f; sunsetW = t; nightW = 1f - t;
            }
            else if (h >= 7.0 && h < 8.5)
            {
                float t = (float)((h - 7.0) / 1.5);
                dayW = t; sunsetW = 1f - t; nightW = 0f;
            }
            else { dayW = 0f; sunsetW = 0f; nightW = 1f; }
        }

        private void ApplyBlockLightTint(CachedSceneBlock cb, bool emissiveNow, float dayW, float sunsetW, float nightW)
        {
            float baseDay = cb.IsIndoor ? lightingTune.DayIndoorScale : 1f;
            float sR = cb.IsIndoor ? lightingTune.SunsetIndoorR : lightingTune.SunsetOutdoorR;
            float sG = cb.IsIndoor ? lightingTune.SunsetIndoorG : lightingTune.SunsetOutdoorG;
            float sB = cb.IsIndoor ? lightingTune.SunsetIndoorB : lightingTune.SunsetOutdoorB;
            float nR = cb.IsIndoor ? lightingTune.NightIndoorR : lightingTune.NightOutdoorR;
            float nG = cb.IsIndoor ? lightingTune.NightIndoorG : lightingTune.NightOutdoorG;
            float nB = cb.IsIndoor ? lightingTune.NightIndoorB : lightingTune.NightOutdoorB;

            float r = dayW * baseDay + sunsetW * sR + nightW * nR;
            float g = dayW * baseDay + sunsetW * sG + nightW * nG;
            float b = dayW * baseDay + sunsetW * sB + nightW * nB;

            if (cb.BlockLightLevel > 0.001f)
            {
                float warmW = Math.Min(1f, (nightW + sunsetW * 0.5f) * lightingTune.BlockLightStrength * cb.BlockLightLevel);
                r = r + (lightingTune.BlockLightR - r) * warmW;
                g = g + (lightingTune.BlockLightG - g) * warmW;
                b = b + (lightingTune.BlockLightB - b) * warmW;
            }

            if (emissiveNow)
            {
                float minE = lightingTune.EmissiveMinBright;
                if (r < minE) r = minE;
                if (g < minE) g = minE;
                if (b < minE) b = minE;
            }
            else
            {
                r *= cb.AoFactor;
                g *= cb.AoFactor;
                b *= cb.AoFactor;
            }

            curLightR = r;
            curLightG = g;
            curLightB = b;
        }

        private void ApplyPetLightTint()
        {
            if (!SceneEnabled)
            {
                curLightR = curLightG = curLightB = 1f;
                return;
            }
            PollLightingTune();
            float dayW, sunsetW, nightW;
            ResolveTimeOfDayWeights(out dayW, out sunsetW, out nightW);
            float r = dayW + sunsetW * lightingTune.SunsetOutdoorR + nightW * lightingTune.NightOutdoorR;
            float g = dayW + sunsetW * lightingTune.SunsetOutdoorG + nightW * lightingTune.NightOutdoorG;
            float b = dayW + sunsetW * lightingTune.SunsetOutdoorB + nightW * lightingTune.NightOutdoorB;

            float floor = lightingTune.PetMinBrightness;
            curLightR = Math.Max(floor, r);
            curLightG = Math.Max(floor, g);
            curLightB = Math.Max(floor, b);
        }

        public string LoadLitematic(string path)
        {
            string normalized = (path ?? "").Trim();
            if (string.Equals(normalized, loadedLitematicPath, StringComparison.OrdinalIgnoreCase) && loadedLitematic != null)
                return null;
            loadedLitematicPath = normalized;
            cachedScene = null;
            if (string.IsNullOrEmpty(normalized))
            {
                loadedLitematic = null;
                return null;
            }
            string err;
            loadedLitematic = LitematicParser.Load(normalized, out err);
            if (loadedLitematic != null)
                cachedScene = BuildLitematicSceneCache(loadedLitematic);
            return err;
        }

        public MinecraftSkinRenderer()
        {
            outW = 0;
            outH = 0;
            ssW = 0;
            ssH = 0;
        }


        private void RenderMiniScene(McPetPose pose, float time, float energy, float beat, float[] spectrumBands, Mat3 camRot, Vec3 camCenter)
        {
            if (loadedLitematic != null)
            {
                RenderLitematicScene(loadedLitematic, time, energy, beat, spectrumBands, camRot, camCenter);
            }
        }

        private CachedLitematicScene BuildLitematicSceneCache(LitematicModel model)
        {
            const float B = 16f;
            float ax = model.AnchorX, ay = model.AnchorY, az = model.AnchorZ;

            var lamps = new List<LitematicBlock>();
            var lightMap = new Dictionary<long, int>(model.Blocks.Count * 2);
            var bfsQueue = new Queue<long>();
            int minBX = int.MaxValue, maxBX = int.MinValue;
            int minBY = int.MaxValue, maxBY = int.MinValue;
            int minBZ = int.MaxValue, maxBZ = int.MinValue;
            int minLampX = int.MaxValue, maxLampX = int.MinValue;
            int minLampY = int.MaxValue, maxLampY = int.MinValue;
            int minLampZ = int.MaxValue, maxLampZ = int.MinValue;

            foreach (var blk in model.Blocks)
            {
                if (blk.X < minBX) minBX = blk.X; if (blk.X > maxBX) maxBX = blk.X;
                if (blk.Y < minBY) minBY = blk.Y; if (blk.Y > maxBY) maxBY = blk.Y;
                if (blk.Z < minBZ) minBZ = blk.Z; if (blk.Z > maxBZ) maxBZ = blk.Z;
                bool isLamp = blk.Name.EndsWith("redstone_lamp", StringComparison.OrdinalIgnoreCase);
                bool isBeacon = blk.Name.EndsWith("beacon", StringComparison.OrdinalIgnoreCase);
                bool isLantern = !isBeacon && !isLamp && blk.Name.EndsWith("lantern", StringComparison.OrdinalIgnoreCase) && !blk.Name.EndsWith("sea_lantern", StringComparison.OrdinalIgnoreCase);
                if (isLamp || isBeacon || isLantern || IsBfsLightSource(blk))
                {
                    long key = LitematicModel.PackCoord(blk.X, blk.Y, blk.Z);
                    lightMap[key] = 14;
                    bfsQueue.Enqueue(key);
                }

                if (isLamp)
                {
                    lamps.Add(blk);
                    if (blk.X < minLampX) minLampX = blk.X; if (blk.X > maxLampX) maxLampX = blk.X;
                    if (blk.Y < minLampY) minLampY = blk.Y; if (blk.Y > maxLampY) maxLampY = blk.Y;
                    if (blk.Z < minLampZ) minLampZ = blk.Z; if (blk.Z > maxLampZ) maxLampZ = blk.Z;
                }
            }

            // 3D BFS 体素光照传播：遇不透明实体墙阻断，不穿墙溢光
            int[] dx6 = { 1, -1, 0, 0, 0, 0 };
            int[] dy6 = { 0, 0, 1, -1, 0, 0 };
            int[] dz6 = { 0, 0, 0, 0, 1, -1 };
            while (bfsQueue.Count > 0)
            {
                long curKey = bfsQueue.Dequeue();
                int curLvl = lightMap[curKey];
                if (curLvl <= 2) continue;

                int cx = (int)(curKey >> 32) - 32768;
                int cy = (int)((curKey >> 16) & 0xFFFF) - 32768;
                int cz = (int)(curKey & 0xFFFF) - 32768;
                int nextLvl = curLvl - 2;

                for (int d = 0; d < 6; d++)
                {
                    int nx = cx + dx6[d];
                    int ny = cy + dy6[d];
                    int nz = cz + dz6[d];
                    if (nx < minBX - 1 || nx > maxBX + 1 ||
                        ny < minBY - 1 || ny > maxBY + 1 ||
                        nz < minBZ - 1 || nz > maxBZ + 1) continue;

                    long nKey = LitematicModel.PackCoord(nx, ny, nz);
                    int oldLvl;
                    if (lightMap.TryGetValue(nKey, out oldLvl) && oldLvl >= nextLvl) continue;
                    lightMap[nKey] = nextLvl;
                    // 只穿过非实心方块继续传播（实心墙面可被照亮，但不会穿墙）
                    if (!model.SolidLookup.Contains(nKey))
                        bfsQueue.Enqueue(nKey);
                }
            }
            int maxY = maxBY;

            var lampOrder = new Dictionary<long, int>(lamps.Count);
            if (lamps.Count > 0)
            {
                lamps.Sort((a, c) =>
                {
                    double angA = Math.Atan2(a.Z + 0.5 - az, a.X + 0.5 - ax);
                    double angC = Math.Atan2(c.Z + 0.5 - az, c.X + 0.5 - ax);
                    int cmp = angA.CompareTo(angC);
                    if (cmp != 0) return cmp;
                    return a.Y.CompareTo(c.Y);
                });
                for (int i = 0; i < lamps.Count; i++)
                    lampOrder[LitematicModel.PackCoord(lamps[i].X, lamps[i].Y, lamps[i].Z)] = i;
            }

            var opaqueList = new List<CachedSceneBlock>(model.Blocks.Count);
            var transparentList = new List<CachedSceneBlock>();
            float minWX = float.MaxValue, maxWX = float.MinValue;
            float minWY = float.MaxValue, maxWY = float.MinValue;
            float minWZ = float.MaxValue, maxWZ = float.MinValue;
            for (int i = 0; i < model.Blocks.Count; i++)
            {
                var b = model.Blocks[i];
                bool isBeacon = b.Name.EndsWith("beacon", StringComparison.OrdinalIgnoreCase);
                bool isLamp = !isBeacon && b.Name.EndsWith("redstone_lamp", StringComparison.OrdinalIgnoreCase);
                bool isLantern = !isBeacon && !isLamp && b.Name.EndsWith("lantern", StringComparison.OrdinalIgnoreCase) && !b.Name.EndsWith("sea_lantern", StringComparison.OrdinalIgnoreCase);

                float baseX = (b.X - ax) * B;
                float baseY = b.Y * B - ay * B;
                float baseZ = (b.Z - az) * B;
                float cx = baseX + B * 0.5f;
                float cz = baseZ + B * 0.5f;

                string shortId = (b.Name ?? "").Replace("minecraft:", "").Trim().ToLowerInvariant();
                bool isFluid = shortId == "water" || shortId == "lava";
                bool isCrossPlant = MinecraftBlockGeometry.IsCrossPlant(shortId);
                bool isGroundPetal = MinecraftBlockGeometry.IsGroundPetal(shortId);
                bool isFlowerPot = MinecraftBlockGeometry.IsFlowerPot(shortId);

                BlockGeometryResult geom;
                string jsonPrimaryTex = null;
                if (isBeacon || isLamp)
                {
                    geom = new BlockGeometryResult { IsFullCube = true };
                }
                else if (!isFluid && !isCrossPlant && !isGroundPetal && !isFlowerPot && jsonModelLoader.TryResolve(b, out geom, out jsonPrimaryTex))
                {
                    // 已由 MC 原版 blockstates + models JSON 解析
                }
                else
                {
                    geom = MinecraftBlockGeometry.Resolve(b, model);
                }

                float h = LitematicParser.GetBlockHeight(b) * B;
                float cy = baseY + h * 0.5f;

                if (baseX < minWX) minWX = baseX;
                if (baseX + B > maxWX) maxWX = baseX + B;
                if (baseY < minWY) minWY = baseY;
                if (baseY + h > maxWY) maxWY = baseY + h;
                if (baseZ < minWZ) minWZ = baseZ;
                if (baseZ + B > maxWZ) maxWZ = baseZ + B;

                Tex2D top = null, bot = null, side = null, front = null, pottedPlantTex = null;
                byte frontFaceBit = 0;
                if (!isBeacon && !isLamp)
                {
                    ResolveBlockTextures(b, out top, out bot, out side, out front, out frontFaceBit);
                    if (isFlowerPot && shortId.StartsWith("potted_", StringComparison.Ordinal))
                    {
                        pottedPlantTex = ResolvePottedPlantTexture(shortId.Substring(7));
                    }
                    if (!string.IsNullOrEmpty(jsonPrimaryTex) && TryBlockFileExists(jsonPrimaryTex))
                    {
                        var jTex = GetBlockTex(jsonPrimaryTex, 165, 175, 185);
                        if (top == null) top = jTex;
                        if (bot == null) bot = jTex;
                        if (side == null) side = jTex;
                    }
                }

                if (isFluid)
                {
                    bool sameAbove = model.BlockLookup != null &&
                        model.BlockLookup.TryGetValue(LitematicModel.PackCoord(b.X, b.Y + 1, b.Z), out var ab) &&
                        (ab.Name ?? "").Replace("minecraft:", "").Trim().ToLowerInvariant() == shortId;
                    h = (sameAbove ? 1.0f : 0.875f) * B;
                    cy = baseY + h * 0.5f;
                }

                byte faceMask = 0x3F;
                if (!isBeacon && ((geom.IsFullCube && LitematicParser.IsFullOpaqueCube(b)) || isFluid))
                {
                    if (IsOccludingForFace(model, b.X, b.Y, b.Z + 1, isFluid ? shortId : null)) faceMask &= unchecked((byte)~1);
                    if (IsOccludingForFace(model, b.X, b.Y, b.Z - 1, isFluid ? shortId : null)) faceMask &= unchecked((byte)~2);
                    if (IsOccludingForFace(model, b.X + 1, b.Y, b.Z, isFluid ? shortId : null)) faceMask &= unchecked((byte)~4);
                    if (IsOccludingForFace(model, b.X - 1, b.Y, b.Z, isFluid ? shortId : null)) faceMask &= unchecked((byte)~8);
                    if (IsOccludingForFace(model, b.X, b.Y + 1, b.Z, isFluid ? shortId : null)) faceMask &= unchecked((byte)~16);
                    if (IsOccludingForFace(model, b.X, b.Y - 1, b.Z, isFluid ? shortId : null)) faceMask &= unchecked((byte)~32);
                }

                int orderIdx = 0;
                if (isLamp) lampOrder.TryGetValue(LitematicModel.PackCoord(b.X, b.Y, b.Z), out orderIdx);

                bool isIndoor = false;
                for (int yy = b.Y + 1; yy <= maxY; yy++)
                {
                    if (model.SolidLookup.Contains(LitematicModel.PackCoord(b.X, yy, b.Z)))
                    {
                        isIndoor = true;
                        break;
                    }
                }

                int lv;
                float blockLightLevel = lightMap.TryGetValue(LitematicModel.PackCoord(b.X, b.Y, b.Z), out lv)
                    ? (lv / 14f) : 0f;

                int overhangs = 0;
                if (model.SolidLookup.Contains(LitematicModel.PackCoord(b.X + 1, b.Y + 1, b.Z))) overhangs++;
                if (model.SolidLookup.Contains(LitematicModel.PackCoord(b.X - 1, b.Y + 1, b.Z))) overhangs++;
                if (model.SolidLookup.Contains(LitematicModel.PackCoord(b.X, b.Y + 1, b.Z + 1))) overhangs++;
                if (model.SolidLookup.Contains(LitematicModel.PackCoord(b.X, b.Y + 1, b.Z - 1))) overhangs++;
                float aoFactor = Math.Max(0.72f, 1.0f - overhangs * 0.065f);

                var item = new CachedSceneBlock
                {
                    Source = b,
                    BaseX = baseX,
                    BaseY = baseY,
                    BaseZ = baseZ,
                    CenterX = cx,
                    CenterY = cy,
                    CenterZ = cz,
                    HalfW = B * 0.5f,
                    HalfH = h * 0.5f,
                    HalfD = B * 0.5f,
                    IsBeacon = isBeacon,
                    IsRedstoneLamp = isLamp,
                    IsLantern = isLantern,
                    IsEmissive = geom.IsEmissive || IsBlockLitEmissive(b),
                    IsFullCube = geom.IsFullCube,
                    IsFluid = isFluid,
                    IsFire = shortId == "fire",
                    IsSoulFire = shortId == "soul_fire",
                    IsCrossPlant = isCrossPlant,
                    IsFlowerPot = isFlowerPot,
                    IsTransparent = geom.IsTransparent,
                    LampOrderIndex = orderIdx,
                    VisibleFaceMask = faceMask,
                    FrontFaceBit = frontFaceBit,
                    IsIndoor = isIndoor,
                    BlockLightLevel = blockLightLevel,
                    AoFactor = aoFactor,
                    Parts = geom.Parts,
                    Top = top,
                    Bottom = bot,
                    Side = side,
                    Front = front,
                    PottedPlantTex = pottedPlantTex
                };

                if (item.IsTransparent)
                    transparentList.Add(item);
                else
                    opaqueList.Add(item);
            }

            float bcX = minWX < float.MaxValue ? (minWX + maxWX) * 0.5f : 0f;
            float bcY = minWY < float.MaxValue ? (minWY + maxWY) * 0.5f : 8f;
            float bcZ = minWZ < float.MaxValue ? (minWZ + maxWZ) * 0.5f : 0f;
            float bRad = 40f;
            if (minWX < float.MaxValue)
            {
                float spanX = maxWX - minWX;
                float spanY = maxWY - minWY;
                float spanZ = maxWZ - minWZ;
                bRad = 0.5f * (float)Math.Sqrt(spanX * spanX + spanY * spanY + spanZ * spanZ);
            }

            var beaconColorMap = new Dictionary<long, uint>();
            for (int i = 0; i < model.Blocks.Count; i++)
            {
                var blk = model.Blocks[i];
                if (!blk.Name.EndsWith("beacon", StringComparison.OrdinalIgnoreCase)) continue;
                for (int j = 0; j < model.Blocks.Count; j++)
                {
                    var glass = model.Blocks[j];
                    if (glass.X == blk.X && glass.Z == blk.Z && glass.Y > blk.Y &&
                        glass.Name.IndexOf("stained_glass", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        uint packed = 0;
                        if (glass.Name.Contains("pink")) packed = (255u << 16) | (140u << 8) | 190u;
                        else if (glass.Name.Contains("purple") || glass.Name.Contains("magenta")) packed = (195u << 16) | (110u << 8) | 255u;
                        else if (glass.Name.Contains("red")) packed = (255u << 16) | (85u << 8) | 85u;
                        else if (glass.Name.Contains("blue") || glass.Name.Contains("cyan")) packed = (90u << 16) | (205u << 8) | 255u;
                        else if (glass.Name.Contains("yellow") || glass.Name.Contains("orange")) packed = (255u << 16) | (210u << 8) | 80u;
                        else if (glass.Name.Contains("green") || glass.Name.Contains("lime")) packed = (100u << 16) | (240u << 8) | 135u;
                        if (packed != 0)
                        {
                            beaconColorMap[LitematicModel.PackCoord(blk.X, blk.Y, blk.Z)] = packed;
                            break;
                        }
                    }
                }
            }

            var staticOpaqueList = new List<CachedSceneBlock>(opaqueList.Count);
            var staticTransparentList = new List<CachedSceneBlock>(transparentList.Count);
            var dynamicList = new List<CachedSceneBlock>();
            for (int i = 0; i < opaqueList.Count; i++)
            {
                var cb = opaqueList[i];
                if (cb.IsRedstoneLamp || cb.IsBeacon || cb.IsFire || cb.IsSoulFire) dynamicList.Add(cb);
                else staticOpaqueList.Add(cb);
            }
            for (int i = 0; i < transparentList.Count; i++)
            {
                var cb = transparentList[i];
                if (cb.IsRedstoneLamp || cb.IsBeacon || cb.IsFire || cb.IsSoulFire) dynamicList.Add(cb);
                else staticTransparentList.Add(cb);
            }

            var result = new CachedLitematicScene
            {
                Model = model,
                BlockDir = loadedBlockDir ?? "",
                OpaqueBlocks = opaqueList.ToArray(),
                TransparentBlocks = transparentList.ToArray(),
                StaticOpaqueBlocks = staticOpaqueList.ToArray(),
                StaticTransparentBlocks = staticTransparentList.ToArray(),
                DynamicBlocks = dynamicList.ToArray(),
                BeaconStainedColorMap = beaconColorMap,
                LampCount = lamps.Count,
                MinLampX = minLampX,
                MaxLampX = maxLampX,
                MinLampY = minLampY,
                MaxLampY = maxLampY,
                MinLampZ = minLampZ,
                MaxLampZ = maxLampZ,
                BoundsCenterX = bcX,
                BoundsCenterY = bcY,
                BoundsCenterZ = bcZ,
                BoundsRadius = bRad,
                LampOnTex = GetBlockTex("redstone_lamp_on", 235, 195, 115),
                LampOffTex = GetBlockTex("redstone_lamp", 110, 72, 42),
                BeaconObsidianTex = GetBlockTex("obsidian", 24, 18, 36),
                BeaconCoreTex = GetBlockTex("beacon", 115, 225, 215),
                BeaconGlassTex = GetBlockTex("glass", 210, 235, 245),
                LanternCapTex = MakeSolidTexAlpha(58, 64, 76, 255)
            };
            // 所需贴图已全部解码进 sharedBlockTexCache，立刻释放 421KB Zip 内存流与 1112 条目元数据
            BlockTextureAssetStore.ReleaseArchive();
            return result;
        }

        private void RenderLitematicScene(LitematicModel model, float time, float energy, float beat, float[] spectrumBands, Mat3 camRot, Vec3 camCenter)
        {
            // 1:1 真实 MC 比例：1 方块 = 16 皮肤像素单位
            const float B = 16f;
            Mat3 identity = Mat3.RotY(0f);

            if (cachedScene == null ||
                !ReferenceEquals(cachedScene.Model, model) ||
                !string.Equals(cachedScene.BlockDir, loadedBlockDir ?? "", StringComparison.OrdinalIgnoreCase))
            {
                cachedScene = BuildLitematicSceneCache(model);
            }

            var scene = cachedScene;
            reusableBeaconBeams.Clear();

            if (scene.LampCount > 0)
            {
                // 推进彗星光头：平时匀速流转，鼓点强时加速推进
                float stepSpeed = 0.08f + energy * 0.16f + (beat > 0.25f ? beat * 0.35f : 0f);
                cometHead = (cometHead + stepSpeed) % scene.LampCount;
            }

            bool isMeterMode = string.Equals(RedstoneLampMode, "meter", StringComparison.OrdinalIgnoreCase);
            PollLightingTune();
            float dayW, sunsetW, nightW;
            ResolveTimeOfDayWeights(out dayW, out sunsetW, out nightW);

            // 静态场景层 Color+Depth 烘焙与帧间复用：仅在 <=1024 档位常驻，避免 1536/2048 档额外占用 32MB LOH
            bool canUseBake = scene.StaticOpaqueBlocks != null && scene.StaticTransparentBlocks != null &&
                              ssW > 0 && ssH > 0 && ssW <= 1024 && ssH <= 1024;
            if (!canUseBake && (bakedSceneBgra != null || bakedSceneZBuf != null))
            {
                InvalidateBakedScene(freeBuffers: true);
            }
            bool bakeHit = canUseBake &&
                ReferenceEquals(bakedSceneRef, scene) &&
                bakedSceneBgra != null && bakedSceneZBuf != null &&
                bakedW == ssW && bakedH == ssH &&
                Math.Abs(bakedPitch - UserPitchOffset) < 1e-4f &&
                Math.Abs(bakedYaw - (curCamYaw + UserYawOffset)) < 1e-4f &&
                Math.Abs(bakedZoom - UserZoom) < 1e-4f &&
                Math.Abs(bakedDayW - dayW) < 1e-3f &&
                Math.Abs(bakedSunsetW - sunsetW) < 1e-3f &&
                Math.Abs(bakedNightW - nightW) < 1e-3f &&
                bakedTuneWriteUtc == lastTuneWriteUtc;

            if (bakeHit)
            {
                if (bakedMaxY >= bakedMinY)
                {
                    int rows = bakedMaxY - bakedMinY + 1;
                    int pxOff = bakedMinY * ssW;
                    int pxCnt = rows * ssW;
                    Buffer.BlockCopy(bakedSceneBgra, pxOff * 4, ssBgra, pxOff * 4, pxCnt * 4);
                    Buffer.BlockCopy(bakedSceneZBuf, pxOff * 4, ssZBuf, pxOff * 4, pxCnt * 4);
                    if (bakedMinY < frameMinY) frameMinY = bakedMinY;
                    if (bakedMaxY > frameMaxY) frameMaxY = bakedMaxY;
                }
            }
            else if (canUseBake)
            {
                RenderCachedBlockList(scene.StaticOpaqueBlocks, scene, model, time, energy, beat, spectrumBands, isMeterMode, dayW, sunsetW, nightW, identity, camRot, camCenter);
                RenderCachedBlockList(scene.StaticTransparentBlocks, scene, model, time, energy, beat, spectrumBands, isMeterMode, dayW, sunsetW, nightW, identity, camRot, camCenter);

                int needPixels = ssW * ssH;
                int needBytes = needPixels * 4;
                if (bakedSceneBgra == null || bakedSceneBgra.Length != needBytes)
                    bakedSceneBgra = new byte[needBytes];
                if (bakedSceneZBuf == null || bakedSceneZBuf.Length != needPixels)
                    bakedSceneZBuf = new float[needPixels];

                bakedMinY = Math.Max(0, frameMinY);
                bakedMaxY = Math.Min(ssH - 1, frameMaxY);
                if (bakedMaxY >= bakedMinY)
                {
                    int rows = bakedMaxY - bakedMinY + 1;
                    int pxOff = bakedMinY * ssW;
                    int pxCnt = rows * ssW;
                    Buffer.BlockCopy(ssBgra, pxOff * 4, bakedSceneBgra, pxOff * 4, pxCnt * 4);
                    Buffer.BlockCopy(ssZBuf, pxOff * 4, bakedSceneZBuf, pxOff * 4, pxCnt * 4);
                }
                bakedSceneRef = scene;
                bakedW = ssW;
                bakedH = ssH;
                bakedPitch = UserPitchOffset;
                bakedYaw = curCamYaw + UserYawOffset;
                bakedZoom = UserZoom;
                bakedDayW = dayW;
                bakedSunsetW = sunsetW;
                bakedNightW = nightW;
                bakedTuneWriteUtc = lastTuneWriteUtc;
            }
            else
            {
                RenderCachedBlockList(scene.OpaqueBlocks, scene, model, time, energy, beat, spectrumBands, isMeterMode, dayW, sunsetW, nightW, identity, camRot, camCenter);
                RenderCachedBlockList(scene.TransparentBlocks, scene, model, time, energy, beat, spectrumBands, isMeterMode, dayW, sunsetW, nightW, identity, camRot, camCenter);
            }

            if (canUseBake && scene.DynamicBlocks != null && scene.DynamicBlocks.Length > 0)
            {
                RenderCachedBlockList(scene.DynamicBlocks, scene, model, time, energy, beat, spectrumBands, isMeterMode, dayW, sunsetW, nightW, identity, camRot, camCenter);
            }
            curLightR = curLightG = curLightB = 1f;

            // 最后渲染信标旋转光柱（半透明双层光柱，随鼓点微脉动）
            for (int i = 0; i < reusableBeaconBeams.Count; i++)
            {
                var beam = reusableBeaconBeams[i];
                Vec3 origin = beam.Origin;
                float beamH = B * 5.5f;
                float pulse = 1f + beat * 0.25f;
                Mat3 beamRot = Mat3.RotY(time * 1.6f);
                UpdateSolidTexAlpha(reusableInnerBeamTex, beam.R, beam.G, beam.B, 155);
                UpdateSolidTexAlpha(reusableOuterBeamTex, beam.R, beam.G, beam.B, 65);
                DrawTexturedBlock(new SceneBlock { Center = new Vec3(origin.X, origin.Y + beamH * 0.5f, origin.Z), Size = new Vec3(3.4f * pulse, beamH, 3.4f * pulse), Top = reusableInnerBeamTex, Bottom = reusableInnerBeamTex, Side = reusableInnerBeamTex }, beamRot, camRot, camCenter, emissive: true);
                DrawTexturedBlock(new SceneBlock { Center = new Vec3(origin.X, origin.Y + beamH * 0.5f, origin.Z), Size = new Vec3(6.2f * pulse, beamH, 6.2f * pulse), Top = reusableOuterBeamTex, Bottom = reusableOuterBeamTex, Side = reusableOuterBeamTex }, beamRot, camRot, camCenter, emissive: true);
            }
        }

        private void RenderCachedBlockList(
            CachedSceneBlock[] list,
            CachedLitematicScene scene,
            LitematicModel model,
            float time,
            float energy,
            float beat,
            float[] spectrumBands,
            bool isMeterMode,
            float dayW,
            float sunsetW,
            float nightW,
            Mat3 identity,
            Mat3 camRot,
            Vec3 camCenter)
        {
            const float B = 16f;
            for (int i = 0; i < list.Length; i++)
            {
                var cb = list[i];
                var b = cb.Source;

                // 信标三层原版复合结构：黑曜石底座 + 内部信标核心 + 外层玻璃罩 + 记录冲天光柱
                if (cb.IsBeacon)
                {
                    ApplyBlockLightTint(cb, true, dayW, sunsetW, nightW);
                    DrawTexturedBlock(new SceneBlock { Center = new Vec3(cb.CenterX, cb.BaseY + B * 0.09375f, cb.CenterZ), Size = new Vec3(B * 0.75f, B * 0.1875f, B * 0.75f), Top = scene.BeaconObsidianTex, Bottom = scene.BeaconObsidianTex, Side = scene.BeaconObsidianTex }, identity, camRot, camCenter);
                    DrawTexturedBlock(new SceneBlock { Center = new Vec3(cb.CenterX, cb.BaseY + B * 0.50f, cb.CenterZ), Size = new Vec3(B * 0.625f, B * 0.625f, B * 0.625f), Top = scene.BeaconCoreTex, Bottom = scene.BeaconCoreTex, Side = scene.BeaconCoreTex }, identity, camRot, camCenter, emissive: true);
                    DrawTexturedBlock(new SceneBlock { Center = new Vec3(cb.CenterX, cb.BaseY + B * 0.50f, cb.CenterZ), Size = new Vec3(B, B, B), Top = scene.BeaconGlassTex, Bottom = scene.BeaconGlassTex, Side = scene.BeaconGlassTex }, identity, camRot, camCenter);

                    byte br, bg, bb;
                    ResolveBeaconBeamColor(scene, b.X, b.Y, b.Z, time, out br, out bg, out bb);
                    reusableBeaconBeams.Add(new BeaconBeamEntry { Origin = new Vec3(cb.CenterX, cb.BaseY + B * 0.50f, cb.CenterZ), R = br, G = bg, B = bb });
                    continue;
                }

                if ((cb.IsFullCube || cb.IsFluid) && cb.VisibleFaceMask == 0) continue;

                Tex2D top, bot, side;
                bool emissive = cb.IsEmissive;
                float lampGlow = 0f;
                if (cb.IsRedstoneLamp)
                {
                    var onTex = scene.LampOnTex;
                    var offTex = scene.LampOffTex;
                    if (isMeterMode)
                    {
                        float fill = EvaluateSpectrumColumnFill(b, scene.MinLampX, scene.MaxLampX, scene.MinLampY, scene.MaxLampY, scene.MinLampZ, scene.MaxLampZ, energy, spectrumBands);
                        if (fill >= 1.1f)
                        {
                            top = bot = side = onTex;
                            emissive = true;
                            lampGlow = 1f;
                        }
                        else if (fill <= -0.1f)
                        {
                            top = bot = side = offTex;
                            emissive = false;
                            lampGlow = 0f;
                        }
                        else
                        {
                            side = MakeVerticalBlendedLampTex(onTex, offTex, fill);
                            top = fill >= 0.95f ? onTex : offTex;
                            bot = fill >= 0.05f ? onTex : offTex;
                            emissive = true;
                            lampGlow = 1f;
                        }
                    }
                    else
                    {
                        lampGlow = EvaluateRedstoneLampIntensity(b, cb.LampOrderIndex, scene.LampCount, scene.MinLampX, scene.MaxLampX, scene.MinLampY, scene.MaxLampY, scene.MinLampZ, scene.MaxLampZ, model, time, energy, beat, spectrumBands);
                        if (lampGlow > 0.15f)
                        {
                            top = bot = side = onTex;
                            emissive = true;
                        }
                        else
                        {
                            top = bot = side = offTex;
                            emissive = false;
                        }
                    }
                }
                    else if (cb.IsFire || cb.IsSoulFire)
                    {
                        var frames = GetFireFrames(cb.IsSoulFire);
                        int idx = ((int)(time * 16f) & int.MaxValue) % frames.Length;
                        top = bot = side = frames[idx];
                    }
                else
                {
                    top = cb.Top;
                    bot = cb.Bottom;
                    side = cb.Side;
                }

                ApplyBlockLightTint(cb, emissive || cb.IsLantern, dayW, sunsetW, nightW);

                if (cb.IsCrossPlant)
                {
                    DrawCrossPlant(cb.CenterX, cb.BaseY, cb.CenterZ, B * 0.90f, B, cb.Side, camRot, camCenter);
                    continue;
                }

                if (!cb.IsFullCube && !cb.IsFluid && cb.Parts != null && cb.Parts.Length > 0)
                {
                    for (int pi = 0; pi < cb.Parts.Length; pi++)
                    {
                        var part = cb.Parts[pi];
                        var partCenter = new Vec3(
                            cb.BaseX + part.Cx * B,
                            cb.BaseY + part.Cy * B,
                            cb.BaseZ + part.Cz * B);
                        var partSize = new Vec3(part.Sx * B, part.Sy * B, part.Sz * B);
                        Mat3 partRot = identity;
                        if (part.HasRotation)
                        {
                            if (Math.Abs(part.RotY) > 0.001f) partRot = Mat3.Mul(partRot, Mat3.RotY(part.RotY));
                            if (Math.Abs(part.RotX) > 0.001f) partRot = Mat3.Mul(partRot, Mat3.RotX(part.RotX));
                            if (Math.Abs(part.RotZ) > 0.001f) partRot = Mat3.Mul(partRot, Mat3.RotZ(part.RotZ));
                        }
                        Tex2D partTop = top, partBot = bot, partSide = side;
                        bool partEmissive = emissive;
                        if (cb.IsLantern && pi > 0)
                        {
                            partTop = partBot = partSide = scene.LanternCapTex;
                            partEmissive = false;
                        }
                        DrawTexturedBlock(
                            new SceneBlock { Center = partCenter, Size = partSize, Top = partTop, Bottom = partBot, Side = partSide },
                            partRot, camRot, camCenter, partEmissive);
                    }
                    if (cb.IsFlowerPot && cb.PottedPlantTex != null)
                    {
                        DrawCrossPlant(cb.CenterX, cb.BaseY + B * 0.32f, cb.CenterZ, B * 0.62f, B * 0.68f, cb.PottedPlantTex, camRot, camCenter);
                    }
                    continue;
                }

                byte mask = cb.VisibleFaceMask;
                float hw = cb.HalfW, hh = cb.HalfH, hd = cb.HalfD;
                var p = new Vec3(cb.CenterX, cb.CenterY, cb.CenterZ);
                float glowBoost = lampGlow > 0.15f ? (0.58f + lampGlow * 0.52f) : 1.0f;
                float sf = (emissive ? 1.06f : 0.96f) * glowBoost, sb = (emissive ? 1.04f : 0.80f) * glowBoost;
                float sr = (emissive ? 1.05f : 0.88f) * glowBoost, sl = (emissive ? 1.05f : 0.85f) * glowBoost;
                float st = (emissive ? 1.08f : 1.04f) * glowBoost, sbot = (emissive ? 1.00f : 0.70f) * glowBoost;
                byte fbit = cb.FrontFaceBit;
                Tex2D texF = (fbit == 1 && cb.Front != null) ? cb.Front : side;
                Tex2D texB = (fbit == 2 && cb.Front != null) ? cb.Front : side;
                Tex2D texR = (fbit == 4 && cb.Front != null) ? cb.Front : side;
                Tex2D texL = (fbit == 8 && cb.Front != null) ? cb.Front : side;
                if ((mask & 1) != 0) DrawFullTexQuad(new Vec3(-hw, hh, hd), new Vec3(hw, hh, hd), new Vec3(hw, -hh, hd), new Vec3(-hw, -hh, hd), texF, sf, identity, p, camRot, camCenter);
                if ((mask & 2) != 0) DrawFullTexQuad(new Vec3(hw, hh, -hd), new Vec3(-hw, hh, -hd), new Vec3(-hw, -hh, -hd), new Vec3(hw, -hh, -hd), texB, sb, identity, p, camRot, camCenter);
                if ((mask & 4) != 0) DrawFullTexQuad(new Vec3(hw, hh, hd), new Vec3(hw, hh, -hd), new Vec3(hw, -hh, -hd), new Vec3(hw, -hh, hd), texR, sr, identity, p, camRot, camCenter);
                if ((mask & 8) != 0) DrawFullTexQuad(new Vec3(-hw, hh, -hd), new Vec3(-hw, hh, hd), new Vec3(-hw, -hh, hd), new Vec3(-hw, -hh, -hd), texL, sl, identity, p, camRot, camCenter);
                if ((mask & 16) != 0) DrawFullTexQuad(new Vec3(-hw, hh, -hd), new Vec3(hw, hh, -hd), new Vec3(hw, hh, hd), new Vec3(-hw, hh, hd), top, st, identity, p, camRot, camCenter);
                if ((mask & 32) != 0) DrawFullTexQuad(new Vec3(-hw, -hh, hd), new Vec3(hw, -hh, hd), new Vec3(hw, -hh, -hd), new Vec3(-hw, -hh, -hd), bot, sbot, identity, p, camRot, camCenter);
            }
        }


        private static float EvaluateSpectrumColumnFill(LitematicBlock b,
            int minLampX, int maxLampX, int minLampY, int maxLampY, int minLampZ, int maxLampZ,
            float energy, float[] spectrumBands)
        {
            int spanX = maxLampX - minLampX;
            int spanZ = maxLampZ - minLampZ;
            float colNorm = 0f;
            if (spanX >= spanZ && spanX > 0) colNorm = (float)(b.X - minLampX) / spanX;
            else if (spanZ > 0) colNorm = (float)(b.Z - minLampZ) / spanZ;

            float bandEnergy = energy;
            if (spectrumBands != null && spectrumBands.Length > 0)
            {
                int bandIdx = Math.Max(0, Math.Min(spectrumBands.Length - 1, (int)Math.Round(colNorm * (spectrumBands.Length - 1))));
                bandEnergy = spectrumBands[bandIdx];
            }

            int rows = Math.Max(1, maxLampY - minLampY + 1);
            float continuousHeight = Math.Min(rows, bandEnergy * rows * 1.15f);
            int rowIndex = b.Y - minLampY;
            return continuousHeight - rowIndex;
        }

        private static readonly LruCache<long, Tex2D> blendedLampCache = new LruCache<long, Tex2D>(32);

        private static Tex2D MakeVerticalBlendedLampTex(Tex2D onTex, Tex2D offTex, float fill)
        {
            if (onTex == null || offTex == null || onTex.W != offTex.W || onTex.H != offTex.H)
                return fill >= 0.5f ? onTex : offTex;

            int level = Math.Max(0, Math.Min(15, (int)Math.Round(fill * 15f)));
            long key = ((long)onTex.GetHashCode() << 24) ^ ((long)offTex.GetHashCode() << 8) ^ level;
            Tex2D cached;
            if (blendedLampCache.TryGetValue(key, out cached)) return cached;
            float qFill = level / 15f;

            int w = onTex.W, h = onTex.H;
            byte[] dst = new byte[w * h * 4];
            byte[] onB = onTex.Bgra, offB = offTex.Bgra;
            for (int py = 0; py < h; py++)
            {
                // 当前像素在单格内的高度 (0=底部, 1=顶部)，带 0.2 格渐暗过渡带 [fill - 0.1, fill + 0.1]
                float y = (h - 1 - py + 0.5f) / h;
                float t = (qFill + 0.1f - y) / 0.2f;
                if (t < 0f) t = 0f; else if (t > 1f) t = 1f;
                float invT = 1f - t;
                int rowOff = py * w * 4;
                for (int px = 0; px < w; px++)
                {
                    int i = rowOff + px * 4;
                    dst[i] = ClampByte(onB[i] * 1.06f * t + offB[i] * invT);
                    dst[i + 1] = ClampByte(onB[i + 1] * 1.06f * t + offB[i + 1] * invT);
                    dst[i + 2] = ClampByte(onB[i + 2] * 1.06f * t + offB[i + 2] * invT);
                    dst[i + 3] = 255;
                }
            }
            var res = new Tex2D { Bgra = dst, W = w, H = h };
            blendedLampCache.Set(key, res);
            return res;
        }

        private float EvaluateRedstoneLampIntensity(LitematicBlock b, int orderIndex, int totalLamps,
            int minLampX, int maxLampX, int minLampY, int maxLampY, int minLampZ, int maxLampZ,
            LitematicModel model, float time, float energy, float beat, float[] spectrumBands)
        {
            string mode = (RedstoneLampMode ?? "wave").ToLowerInvariant();
            if (mode == "off" || totalLamps <= 0) return 0f;

            if (mode == "meter")
            {
                // 真·多频段 FFT 频谱墙：自动取横向跨度最大的轴(X 或 Z)作为频段列，每列独立跳动 + 顶部无级亮度过渡
                int spanX = maxLampX - minLampX;
                int spanZ = maxLampZ - minLampZ;
                float colNorm = 0f;
                if (spanX >= spanZ && spanX > 0) colNorm = (float)(b.X - minLampX) / spanX;
                else if (spanZ > 0) colNorm = (float)(b.Z - minLampZ) / spanZ;

                float bandEnergy = energy;
                if (spectrumBands != null && spectrumBands.Length > 0)
                {
                    int bandIdx = Math.Max(0, Math.Min(spectrumBands.Length - 1, (int)Math.Round(colNorm * (spectrumBands.Length - 1))));
                    bandEnergy = spectrumBands[bandIdx];
                }

                int rows = Math.Max(1, maxLampY - minLampY + 1);
                float continuousHeight = Math.Min(rows, bandEnergy * rows * 1.15f);
                int rowIndex = b.Y - minLampY; // 0 = 最底层
                float fill = continuousHeight - rowIndex;
                return Math.Max(0f, Math.Min(1f, fill));
            }
            if (mode == "sparkle")
            {
                int hash = Math.Abs((b.X * 73856093) ^ (b.Y * 19349663) ^ (b.Z * 83492791)) % 100;
                float phase = (float)Math.Sin(time * (2.5f + energy * 5f) + hash * 0.17f);
                return phase > (0.45f - energy * 0.55f) ? Math.Min(1f, 0.5f + phase * 0.5f) : 0f;
            }

            // 默认 wave：☄️ 彗星追光（按绕中心顺序逐盏推进 + 100% -> 65% -> 30% -> 0% 平滑余晖，无突兀全亮）
            float behind = (cometHead - orderIndex) % totalLamps;
            if (behind < 0f) behind += totalLamps;
            float tailLen = Math.Max(2.2f, Math.Min(4.5f, totalLamps * 0.35f));
            return behind <= tailLen ? (float)Math.Pow(1f - behind / tailLen, 1.45) : 0f;
        }

        private Tex2D GetAlbumTintedLampOnTex(Tex2D baseOnTex)
        {
            if (!AlbumColorSync || !HasAlbumAccent || baseOnTex == null) return baseOnTex;
            int key = (AlbumR << 16) | (AlbumG << 8) | AlbumB;
            if (tintedLampOnTex != null && tintedLampKey == key && tintedLampOnTex.W == baseOnTex.W && tintedLampOnTex.H == baseOnTex.H)
                return tintedLampOnTex;

            // 将点亮红石灯柔和染上当前专辑应援色（保留灯芯高光层次）
            byte[] src = baseOnTex.Bgra;
            byte[] dst = new byte[src.Length];
            float tr = AlbumR / 255f, tg = AlbumG / 255f, tb = AlbumB / 255f;
            for (int i = 0; i < src.Length; i += 4)
            {
                float lum = (src[i + 2] * 0.299f + src[i + 1] * 0.587f + src[i] * 0.114f) / 255f;
                // 混合 45% 原暖黄质感 + 55% 专辑应援霓虹色
                float nb = src[i] * 0.45f + (lum * 255f * tb) * 0.55f * 1.15f;
                float ng = src[i + 1] * 0.45f + (lum * 255f * tg) * 0.55f * 1.15f;
                float nr = src[i + 2] * 0.45f + (lum * 255f * tr) * 0.55f * 1.15f;
                dst[i] = ClampByte(nb);
                dst[i + 1] = ClampByte(ng);
                dst[i + 2] = ClampByte(nr);
                dst[i + 3] = src[i + 3];
            }
            tintedLampKey = key;
            tintedLampOnTex = new Tex2D { Bgra = dst, W = baseOnTex.W, H = baseOnTex.H };
            return tintedLampOnTex;
        }

        private void ResolveBeaconBeamColor(CachedLitematicScene scene, int bx, int by, int bz, float time, out byte r, out byte g, out byte b)
        {
            uint packed;
            if (scene != null && scene.BeaconStainedColorMap != null &&
                scene.BeaconStainedColorMap.TryGetValue(LitematicModel.PackCoord(bx, by, bz), out packed))
            {
                r = (byte)((packed >> 16) & 0xFF);
                g = (byte)((packed >> 8) & 0xFF);
                b = (byte)(packed & 0xFF);
                return;
            }

            string cfg = (BeaconColor ?? "cyan").ToLowerInvariant();
            if (AlbumColorSync && HasAlbumAccent && cfg != "rainbow")
            {
                r = AlbumR; g = AlbumG; b = AlbumB;
                return;
            }
            switch (cfg)
            {
                case "white": r = 245; g = 250; b = 255; break;
                case "pink": r = 255; g = 135; b = 195; break;
                case "purple": r = 190; g = 115; b = 255; break;
                case "gold": r = 255; g = 212; b = 85; break;
                case "green": r = 95; g = 240; b = 145; break;
                case "rainbow":
                {
                    double h = (time * 0.45) % 1.0;
                    r = (byte)(155 + 100 * Math.Sin(h * 6.283));
                    g = (byte)(155 + 100 * Math.Sin((h + 0.333) * 6.283));
                    b = (byte)(155 + 100 * Math.Sin((h + 0.666) * 6.283));
                    break;
                }
                default: r = 110; g = 235; b = 255; break; // cyan
            }
        }

        private static bool IsBfsLightSource(LitematicBlock blk)
        {
            if (blk == null || string.IsNullOrEmpty(blk.Name)) return false;
            string id = blk.Name.Replace("minecraft:", "").Trim().ToLowerInvariant();
            if (id == "furnace" || id == "blast_furnace" || id == "smoker" ||
                id == "candle" || id.EndsWith("_candle"))
                return false;
            if (id == "campfire" || id == "soul_campfire")
                return string.Equals(blk.GetProp("lit", "false"), "true", StringComparison.OrdinalIgnoreCase);
            return IsEmissiveBlock(blk.Name) || MinecraftBlockGeometry.IsEmissiveMaterial(blk.Name);
        }

        private static bool IsBlockLitEmissive(LitematicBlock blk)
        {
            if (blk == null || string.IsNullOrEmpty(blk.Name)) return false;
            string id = blk.Name.Replace("minecraft:", "").Trim().ToLowerInvariant();
            if (id == "furnace" || id == "blast_furnace" || id == "smoker" ||
                id == "candle" || id.EndsWith("_candle") ||
                id == "campfire" || id == "soul_campfire")
            {
                return string.Equals(blk.GetProp("lit", "false"), "true", StringComparison.OrdinalIgnoreCase);
            }
            return IsEmissiveBlock(blk.Name) || MinecraftBlockGeometry.IsEmissiveMaterial(blk.Name);
        }

        private static bool IsEmissiveBlock(string name)
        {
            return MinecraftBlockGeometry.IsEmissiveMaterial(name);
        }


        private static bool IsOccludingForFace(LitematicModel model, int x, int y, int z, string sameFluidId)
        {
            long key = LitematicModel.PackCoord(x, y, z);
            if (model.SolidLookup.Contains(key)) return true;
            if (!string.IsNullOrEmpty(sameFluidId) && model.BlockLookup != null &&
                model.BlockLookup.TryGetValue(key, out var nb))
            {
                string nbId = (nb.Name ?? "").Replace("minecraft:", "").Trim().ToLowerInvariant();
                if (nbId == sameFluidId) return true;
            }
            return false;
        }

    }
}
