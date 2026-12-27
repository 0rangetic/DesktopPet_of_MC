using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopPet.Wpf
{
    internal enum McPetPose
    {
        Idle,
        Music,
        Focus,
        Sleep,
        Pat,
        Drag,
        SitSwing,
        JumpCheer,
        SpinDance,
        Salute,
        Clap,
        Bow,
        Wave,
        Think,
        Stretch,
        Walk,
        Curious,
        DjBeat,
        HighFive,
        Chatting,
        StageSolo,
        CircleSit,
        CircleHold,
        CircleNap
    }

    /// <summary>
    /// 升级版纯 C# Minecraft 3D 渲染器：
    /// 1) 1024x1024 原生高分辨率软件光栅化渲染，边缘清晰、贴图像素锐利；
    /// 2) 全骨骼指数阻尼平滑过渡 (Pose Blending)，状态切换无瞬移；
    /// 3) 自然动作库（微蹲踏步律动、坐姿打盹、待机随机张望/挥手、蔚蓝档案式拎起扑腾）；
    /// 4) 原版方块材质直读 + 方块化 3D 迷你场景（支持 Litematic 静态场景缓存与红石灯/信标联动）。
    /// </summary>
    internal sealed class MinecraftSkinRenderer
    {
        private struct Vec3
        {
            public float X, Y, Z;
            public Vec3(float x, float y, float z) { X = x; Y = y; Z = z; }
            public static Vec3 operator +(Vec3 a, Vec3 b) { return new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z); }
            public static Vec3 operator -(Vec3 a, Vec3 b) { return new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z); }
            public static Vec3 Cross(Vec3 a, Vec3 b)
            {
                return new Vec3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
            }
        }

        private struct Mat3
        {
            public float M00, M01, M02, M10, M11, M12, M20, M21, M22;

            public static Mat3 RotX(float a)
            {
                float c = (float)Math.Cos(a), s = (float)Math.Sin(a);
                return new Mat3 { M00 = 1, M11 = c, M12 = -s, M21 = s, M22 = c };
            }
            public static Mat3 RotY(float a)
            {
                float c = (float)Math.Cos(a), s = (float)Math.Sin(a);
                return new Mat3 { M00 = c, M02 = s, M11 = 1, M20 = -s, M22 = c };
            }
            public static Mat3 RotZ(float a)
            {
                float c = (float)Math.Cos(a), s = (float)Math.Sin(a);
                return new Mat3 { M00 = c, M01 = -s, M10 = s, M11 = c, M22 = 1 };
            }
            public static Mat3 Mul(Mat3 a, Mat3 b)
            {
                return new Mat3
                {
                    M00 = a.M00 * b.M00 + a.M01 * b.M10 + a.M02 * b.M20,
                    M01 = a.M00 * b.M01 + a.M01 * b.M11 + a.M02 * b.M21,
                    M02 = a.M00 * b.M02 + a.M01 * b.M12 + a.M02 * b.M22,
                    M10 = a.M10 * b.M00 + a.M11 * b.M10 + a.M12 * b.M20,
                    M11 = a.M10 * b.M01 + a.M11 * b.M11 + a.M12 * b.M21,
                    M12 = a.M10 * b.M02 + a.M11 * b.M12 + a.M12 * b.M22,
                    M20 = a.M20 * b.M00 + a.M21 * b.M10 + a.M22 * b.M20,
                    M21 = a.M20 * b.M01 + a.M21 * b.M11 + a.M22 * b.M21,
                    M22 = a.M20 * b.M02 + a.M21 * b.M12 + a.M22 * b.M22
                };
            }
            public Vec3 Transform(Vec3 v)
            {
                return new Vec3(
                    M00 * v.X + M01 * v.Y + M02 * v.Z,
                    M10 * v.X + M11 * v.Y + M12 * v.Z,
                    M20 * v.X + M21 * v.Y + M22 * v.Z);
            }
        }

        private struct ProjVert { public float X, Y, Z, InvZ; }

        private sealed class Tex2D
        {
            public byte[] Bgra;
            public int W, H;
        }

        private struct SceneBlock
        {
            public Vec3 Center;
            public Vec3 Size;
            public Tex2D Top, Bottom, Side;
        }

        private sealed class CachedSceneBlock
        {
            public LitematicBlock Source;
            public float BaseX, BaseY, BaseZ; // 方块最小角世界坐标
            public float CenterX, CenterY, CenterZ;
            public float HalfW, HalfH, HalfD;
            public bool IsBeacon;
            public bool IsRedstoneLamp;
            public bool IsLantern;
            public bool IsEmissive;
            public bool IsFullCube;
            public bool IsFluid;
            public bool IsFire;
            public bool IsSoulFire;
            public bool IsCrossPlant;
            public bool IsFlowerPot;
            public bool IsTransparent;
            public int LampOrderIndex;
            public byte VisibleFaceMask; // bit 0..5: Front(+Z), Back(-Z), Right(+X), Left(-X), Top(+Y), Bottom(-Y)
            public byte FrontFaceBit;    // bit 0..3 matching Facing (+Z=1, -Z=2, +X=4, -X=8)
            public bool IsIndoor;
            public float BlockLightLevel;
            public float AoFactor;
            public BlockBoxPart[] Parts;
            public Tex2D Top, Bottom, Side, Front, PottedPlantTex;
        }

        private sealed class CachedLitematicScene
        {
            public LitematicModel Model;
            public string BlockDir;
            public CachedSceneBlock[] OpaqueBlocks;
            public CachedSceneBlock[] TransparentBlocks;
            public CachedSceneBlock[] StaticOpaqueBlocks;
            public CachedSceneBlock[] StaticTransparentBlocks;
            public CachedSceneBlock[] DynamicBlocks;
            public Dictionary<long, uint> BeaconStainedColorMap;
            public int LampCount;
            public int MinLampX, MaxLampX, MinLampY, MaxLampY, MinLampZ, MaxLampZ;
            public float BoundsCenterX, BoundsCenterY, BoundsCenterZ, BoundsRadius;
            public Tex2D LampOnTex, LampOffTex;
            public Tex2D BeaconObsidianTex, BeaconCoreTex, BeaconGlassTex;
            public Tex2D LanternCapTex;
        }

        private struct BeaconBeamEntry
        {
            public Vec3 Origin;
            public byte R, G, B;
        }

        private sealed class LruCache<TKey, TValue>
        {
            private readonly int capacity;
            private readonly Dictionary<TKey, LinkedListNode<KeyValuePair<TKey, TValue>>> map;
            private readonly LinkedList<KeyValuePair<TKey, TValue>> list = new LinkedList<KeyValuePair<TKey, TValue>>();

            public LruCache(int capacity, IEqualityComparer<TKey> comparer = null)
            {
                this.capacity = Math.Max(1, capacity);
                map = new Dictionary<TKey, LinkedListNode<KeyValuePair<TKey, TValue>>>(this.capacity, comparer);
            }

            public int Count { get { return map.Count; } }

            public bool TryGetValue(TKey key, out TValue value)
            {
                LinkedListNode<KeyValuePair<TKey, TValue>> node;
                if (map.TryGetValue(key, out node))
                {
                    list.Remove(node);
                    list.AddFirst(node);
                    value = node.Value.Value;
                    return true;
                }
                value = default(TValue);
                return false;
            }

            public void Set(TKey key, TValue value)
            {
                LinkedListNode<KeyValuePair<TKey, TValue>> node;
                if (map.TryGetValue(key, out node))
                {
                    node.Value = new KeyValuePair<TKey, TValue>(key, value);
                    list.Remove(node);
                    list.AddFirst(node);
                    return;
                }
                if (map.Count >= capacity && list.Last != null)
                {
                    var tail = list.Last;
                    list.RemoveLast();
                    map.Remove(tail.Value.Key);
                }
                var newNode = new LinkedListNode<KeyValuePair<TKey, TValue>>(new KeyValuePair<TKey, TValue>(key, value));
                list.AddFirst(newNode);
                map[key] = newNode;
            }

            public void Clear()
            {
                map.Clear();
                list.Clear();
            }
        }

        private sealed class LoadedSkin
        {
            public Tex2D Tex;
            public int UvScale = 1;
            public bool IsLegacy64x32;
            public bool IsSlimArm;
            public string Path;
            public BedrockModelData BedrockModel;
            public List<Tex2D> BedrockTextures;
        }

        private sealed class PoseState
        {
            public bool Initialized;
            public float HeadPitch, HeadYaw, HeadRoll;
            public float RArmX, RArmZ, LArmX, LArmZ;
            public float RLegX, LLegX;
            public float BodyX, BodyY, BodyZ, BodyPitch, BodyRoll, BodyYaw;
            public double NextGlanceAt, GlanceUntil;
            public float GlanceYaw;
        }

        private static bool IsFormationPose(McPetPose pose)
        {
            return pose == McPetPose.HighFive ||
                   pose == McPetPose.Chatting ||
                   pose == McPetPose.StageSolo ||
                   pose == McPetPose.CircleSit ||
                   pose == McPetPose.CircleHold ||
                   pose == McPetPose.CircleNap;
        }

        private static McPetPose FallbackSinglePose(McPetPose pose)
        {
            switch (pose)
            {
                case McPetPose.HighFive: return McPetPose.Wave;
                case McPetPose.Chatting: return McPetPose.Think;
                case McPetPose.StageSolo: return McPetPose.JumpCheer;
                case McPetPose.CircleSit: return McPetPose.SitSwing;
                case McPetPose.CircleHold: return McPetPose.SpinDance;
                case McPetPose.CircleNap: return McPetPose.Sleep;
                default: return pose;
            }
        }

        // 角色皮肤
        private Tex2D skinTex;
        private int uvScale = 1;
        private bool isLegacy64x32;
        private bool isSlimArm;
        private string loadedSkinPath;

        // 多角色同框配置与缓存
        private string multiPetSyncMode = "synced";
        private readonly LruCache<string, LoadedSkin> extraSkinCache = new LruCache<string, LoadedSkin>(16, StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, MultiPetSlotConfig> slotConfigMap = new Dictionary<string, MultiPetSlotConfig>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, DesktopPetPreset> presetNameMap = new Dictionary<string, DesktopPetPreset>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, PoseState> slotPoseStates = new Dictionary<string, PoseState>(StringComparer.OrdinalIgnoreCase);
        private readonly List<MultiPetSlotConfig> reusableGuestSlots = new List<MultiPetSlotConfig>();

        // 方块材质库与 Litematica 投影
        private string loadedBlockDir;
        private static readonly LruCache<string, Tex2D> sharedBlockTexCache = new LruCache<string, Tex2D>(512, StringComparer.OrdinalIgnoreCase);
        private static string sharedBlockTexDir;
        private static byte[] sharedSsBgra;
        private static float[] sharedSsZBuf;
        private static int sharedSsDim;
        private static int sharedLastSsW;
        private static DateTime lastLohCompactUtc = DateTime.MinValue;
        private static int sharedDirtyMinY = 0;
        private static int sharedDirtyMaxY = -1;
        private int frameMinY;
        private int frameMaxY = -1;
        private int prevOutMinY;
        private int prevOutMaxY = -1;
        private readonly MinecraftBlockModelLoader jsonModelLoader = new MinecraftBlockModelLoader();
        private Tex2D[] fireFrames;
        private Tex2D[] soulFireFrames;
        private LitematicModel loadedLitematic;
        private string loadedLitematicPath;
        private CachedLitematicScene cachedScene;
        private readonly List<BeaconBeamEntry> reusableBeaconBeams = new List<BeaconBeamEntry>();
        private readonly List<Tex2D> reusablePrevBedrockTextures = new List<Tex2D>();
        private byte[] bakedSceneBgra;
        private float[] bakedSceneZBuf;
        private CachedLitematicScene bakedSceneRef;
        private int bakedW;
        private int bakedH;
        private int bakedMinY;
        private int bakedMaxY = -1;
        private float bakedPitch;
        private float bakedYaw;
        private float bakedZoom;
        private float bakedDayW;
        private float bakedSunsetW;
        private float bakedNightW;
        private DateTime bakedTuneWriteUtc;
        private readonly Tex2D reusableInnerBeamTex = new Tex2D { Bgra = new byte[4], W = 1, H = 1 };
        private readonly Tex2D reusableOuterBeamTex = new Tex2D { Bgra = new byte[4], W = 1, H = 1 };

        // 原生高分辨率渲染缓冲（默认 2048x2048，支持 1024 / 1536 / 2048 动态切换）
        private int outW;
        private int outH;
        private int ssW;
        private int ssH;
        private byte[] ssBgra;
        private float[] ssZBuf;
        private WriteableBitmap bitmap;

        // Bedrock (.bbmodel) 骨骼树与关键帧动画状态
        private BedrockModelData bedrockModel;
        private readonly List<Tex2D> bedrockTextures = new List<Tex2D>();
        private int activeBedrockTextureIndex;
        private string[] bedrockPlayableAnimations = new string[0];
        private readonly BedrockAnimationPlayer bedrockAnimPlayer = new BedrockAnimationPlayer();
        private string bedrockOneShotAnim;
        private float bedrockOneShotStartTime = -1f;
        private float bedrockOneShotDuration;
        private string lastAutoBedrockAnim;
        private float lastAutoBedrockAnimStartTime = -1f;

        // 帧级相机参数缓存，避免每个面片重复计算距离与字符串比较
        private float frameCamDist = 110f;
        private float frameFov = 1850f;
        private float frameHalfW = 384f;
        private float frameCenterY = 392f;

        // 骨骼平滑插值当前状态 (Pose Blending)
        private readonly PoseState mainPoseState = new PoseState();
        private float curCamYaw;
        private double lastRenderTime;

        // 待机随机小动作状态机
        private readonly Random rng = new Random();
        private double nextIdleFidgetAt = 4.5;
        private double fidgetUntil;
        private int fidgetType; // 1=轻挥右手打招呼, 2=左右好奇张望
        private float cometHead;

        public WriteableBitmap Bitmap { get { return bitmap; } }
        public int RenderResolution { get { return outW; } }
        public bool HasSkin { get { return skinTex != null || bedrockModel != null; } }
        public bool IsBedrockModel { get { return bedrockModel != null; } }
        public string BedrockAnimationOverride { get; set; }
        public IReadOnlyList<string> BedrockPlayableAnimations { get { return bedrockPlayableAnimations; } }

        internal BedrockActionKind GetBedrockActionKind(string animName)
        {
            return BedrockAnimationPlayer.GetActionKind(bedrockModel, animName);
        }

        public void PlayBedrockOneShot(string animName, float? durationOverride = null)
        {
            if (bedrockModel == null || string.IsNullOrWhiteSpace(animName)) return;
            if (!bedrockModel.Animations.ContainsKey(animName)) return;
            bedrockOneShotAnim = animName;
            bedrockOneShotStartTime = -1f;
            bedrockOneShotDuration = durationOverride ?? BedrockAnimationPlayer.GetOneShotDuration(bedrockModel, animName);
        }

        public void ClearBedrockOneShot()
        {
            bedrockOneShotAnim = null;
            bedrockOneShotStartTime = -1f;
            bedrockOneShotDuration = 0f;
        }
        public int ActiveBedrockTextureIndex
        {
            get { return activeBedrockTextureIndex; }
            set
            {
                int next = Math.Max(0, value);
                if (next != activeBedrockTextureIndex)
                {
                    // 释放不再使用的外部变体贴图槽位（保留主贴图 0，避免多面片回退重新读取）
                    int old = activeBedrockTextureIndex;
                    if (old > 0 && bedrockModel != null && old < bedrockTextures.Count &&
                        old < bedrockModel.TexturePaths.Count && !string.IsNullOrEmpty(bedrockModel.TexturePaths[old]))
                    {
                        bedrockTextures[old] = null;
                        CompactLohIfIdle();
                    }
                    activeBedrockTextureIndex = next;
                }
            }
        }
        public IReadOnlyList<string> BedrockTextureNames
        {
            get
            {
                return bedrockModel != null
                    ? (IReadOnlyList<string>)bedrockModel.TextureNames
                    : new string[0];
            }
        }
        public bool SceneEnabled { get; set; } = true;
        public string ScenePreset { get; set; } = "auto";
        public string LightingMode { get; set; } = "auto";
        public bool IsLargeScene
        {
            get
            {
                return SceneEnabled && loadedLitematic != null &&
                    (loadedLitematic.SizeX > 6 || loadedLitematic.SizeY > 6 || loadedLitematic.SizeZ > 6);
            }
        }
        public string BeaconColor { get; set; } = "cyan";

        private sealed class LightingTuneParams
        {
            public float NightOutdoorR = 0.42f;
            public float NightOutdoorG = 0.50f;
            public float NightOutdoorB = 0.72f;
            public float NightIndoorR = 0.46f;
            public float NightIndoorG = 0.42f;
            public float NightIndoorB = 0.40f;
            public float SunsetOutdoorR = 1.08f;
            public float SunsetOutdoorG = 0.78f;
            public float SunsetOutdoorB = 0.58f;
            public float SunsetIndoorR = 0.90f;
            public float SunsetIndoorG = 0.80f;
            public float SunsetIndoorB = 0.70f;
            public float DayIndoorScale = 0.92f;
            public float BlockLightRadius = 5.0f;
            public float BlockLightR = 1.15f;
            public float BlockLightG = 0.88f;
            public float BlockLightB = 0.52f;
            public float BlockLightStrength = 0.95f;
            public float EmissiveMinBright = 1.08f;
            public float PetMinBrightness = 0.62f;
        }

        private readonly LightingTuneParams lightingTune = new LightingTuneParams();
        private DateTime lastTunePollUtc = DateTime.MinValue;
        private DateTime lastTuneWriteUtc = DateTime.MinValue;
        private float curLightR = 1f, curLightG = 1f, curLightB = 1f;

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
        public string RedstoneLampMode { get; set; } = "wave";
        public bool AlbumColorSync { get; set; } = true;
        public bool HasAlbumAccent { get; private set; }
        public byte AlbumR { get; private set; } = 110;
        public byte AlbumG { get; private set; } = 235;
        public byte AlbumB { get; private set; } = 255;
        private Tex2D tintedLampOnTex;
        private int tintedLampKey;

        public void SetAlbumAccent(byte r, byte g, byte b)
        {
            AlbumR = r; AlbumG = g; AlbumB = b;
            HasAlbumAccent = true;
        }

        public void ClearAlbumAccent()
        {
            HasAlbumAccent = false;
        }
        public float UserYawOffset { get; set; }
        public float UserPitchOffset { get; set; }
        public float UserZoom { get; set; } = 1.0f;
        public LitematicModel CurrentLitematic { get { return loadedLitematic; } }

        public void ResetCameraOrbit()
        {
            UserYawOffset = 0f;
            UserPitchOffset = 0f;
            UserZoom = 1.0f;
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

        private void EnsureScratchBuffers(int dim)
        {
            if (dim <= 0) dim = 768;
            int needPixels = dim * dim;
            int needBytes = needPixels * 4;
            if (sharedSsBgra == null || sharedSsZBuf == null ||
                sharedSsBgra.Length < needBytes || sharedSsZBuf.Length < needPixels)
            {
                sharedSsBgra = new byte[needBytes];
                sharedSsZBuf = new float[needPixels];
                sharedSsDim = dim;
                sharedLastSsW = dim;
                sharedDirtyMinY = 0;
                sharedDirtyMaxY = -1;
            }
            ssBgra = sharedSsBgra;
            ssZBuf = sharedSsZBuf;
        }

        internal static void CompactLohIfIdle()
        {
            DateTime now = DateTime.UtcNow;
            if ((now - lastLohCompactUtc).TotalSeconds < 10.0) return;
            lastLohCompactUtc = now;
            try
            {
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(2, GCCollectionMode.Forced, blocking: false);
            }
            catch { }
        }

        internal static void TrimScratchBuffers(int activeMaxDim)
        {
            if (activeMaxDim <= 0)
            {
                if (sharedSsBgra != null || sharedSsZBuf != null)
                {
                    sharedSsBgra = null;
                    sharedSsZBuf = null;
                    sharedSsDim = 0;
                    sharedLastSsW = 0;
                    sharedDirtyMinY = 0;
                    sharedDirtyMaxY = -1;
                    CompactLohIfIdle();
                }
                return;
            }

            if (sharedSsDim > activeMaxDim && sharedSsDim >= 1024)
            {
                int needPixels = activeMaxDim * activeMaxDim;
                int needBytes = needPixels * 4;
                sharedSsBgra = new byte[needBytes];
                sharedSsZBuf = new float[needPixels];
                sharedSsDim = activeMaxDim;
                sharedLastSsW = activeMaxDim;
                sharedDirtyMinY = 0;
                sharedDirtyMaxY = -1;
                CompactLohIfIdle();
            }
        }

        private void InvalidateBakedScene(bool freeBuffers = false)
        {
            bakedSceneRef = null;
            bakedMaxY = -1;
            bakedMinY = 0;
            if (freeBuffers)
            {
                bakedSceneBgra = null;
                bakedSceneZBuf = null;
            }
        }

        public bool SetResolution(int resolution)
        {
            if (resolution != 512 && resolution != 768 && resolution != 1024 && resolution != 1536 && resolution != 2048)
                resolution = 768;
            if (outW == resolution && bitmap != null)
            {
                EnsureScratchBuffers(resolution);
                return false;
            }

            int prevOutW = outW;
            outW = resolution;
            outH = resolution;
            ssW = resolution;
            ssH = resolution;
            InvalidateBakedScene(freeBuffers: true);
            EnsureScratchBuffers(resolution);
            bitmap = new WriteableBitmap(outW, outH, 96, 96, PixelFormats.Bgra32, null);
            prevOutMinY = 0;
            prevOutMaxY = -1;
            if (prevOutW > resolution && prevOutW >= 1024)
                CompactLohIfIdle();
            return true;
        }

        public WriteableBitmap EnsureBitmap()
        {
            if (bitmap == null)
            {
                SetResolution(outW > 0 ? outW : 768);
            }
            return bitmap;
        }

        public void ReleaseBitmap()
        {
            bitmap = null;
            InvalidateBakedScene(freeBuffers: true);
            prevOutMinY = 0;
            prevOutMaxY = -1;
        }

        public void Release()
        {
            bitmap = null;
            InvalidateBakedScene(freeBuffers: true);
            prevOutMinY = 0;
            prevOutMaxY = -1;
            cachedScene = null;
            extraSkinCache.Clear();
            fireFrames = null;
            soulFireFrames = null;
        }

        public void SetMultiPetConfig(string syncMode, List<MultiPetSlotConfig> slots, List<DesktopPetPreset> presets)
        {
            multiPetSyncMode = string.Equals(syncMode, "staggered", StringComparison.OrdinalIgnoreCase) ? "staggered" : "synced";
            slotConfigMap.Clear();
            if (slots != null)
            {
                foreach (var s in slots)
                {
                    if (s != null && !string.IsNullOrWhiteSpace(s.SlotKey))
                        slotConfigMap[s.SlotKey.Trim()] = s;
                }
            }
            presetNameMap.Clear();
            if (presets != null)
            {
                foreach (var p in presets)
                {
                    if (p != null && !string.IsNullOrWhiteSpace(p.Name))
                        presetNameMap[p.Name.Trim()] = p;
                }
            }
        }

        private LoadedSkin GetOrLoadExtraSkin(string path)
        {
            string normalized = (path ?? "").Trim();
            if (string.IsNullOrEmpty(normalized) || !File.Exists(normalized)) return null;
            LoadedSkin cached;
            if (extraSkinCache.TryGetValue(normalized, out cached)) return cached;

            if (BedrockModelLoader.IsBedrockModelFile(normalized))
            {
                var model = BedrockModelLoader.LoadModel(normalized);
                if (model == null || model.TextureNames.Count == 0) return null;
                var texList = new List<Tex2D>(model.TextureNames.Count);
                for (int i = 0; i < model.TextureNames.Count; i++) texList.Add(null);
                if (GetOrLoadBedrockTexture(model, texList, 0) == null) return null;
                var bbLoaded = new LoadedSkin
                {
                    Path = normalized,
                    BedrockModel = model,
                    BedrockTextures = texList
                };
                extraSkinCache.Set(normalized, bbLoaded);
                return bbLoaded;
            }

            var tex = LoadTextureFile(normalized);
            if (tex == null || tex.W < 64 || tex.H < 32) return null;
            int scale = Math.Max(1, tex.W / 64);
            bool legacy = tex.H == tex.W / 2;
            bool slim = false;
            if (!legacy)
            {
                int tx = Math.Min(tex.W - 1, 55 * scale);
                int ty = Math.Min(tex.H - 1, 20 * scale);
                slim = tex.Bgra[(ty * tex.W + tx) * 4 + 3] < 20;
            }
            var loaded = new LoadedSkin
            {
                Tex = tex,
                UvScale = scale,
                IsLegacy64x32 = legacy,
                IsSlimArm = slim,
                Path = normalized
            };
            extraSkinCache.Set(normalized, loaded);
            return loaded;
        }

        public bool LoadSkin(string path)
        {
            string normalized = (path ?? "").Trim();
            if (string.Equals(normalized, loadedSkinPath, StringComparison.OrdinalIgnoreCase) &&
                (skinTex != null || bedrockModel != null))
                return true;

            loadedSkinPath = normalized;
            skinTex = null;
            bedrockModel = null;
            bedrockTextures.Clear();
            activeBedrockTextureIndex = 0;
            BedrockAnimationOverride = null;
            ClearBedrockOneShot();
            lastAutoBedrockAnim = null;
            lastAutoBedrockAnimStartTime = -1f;
            bedrockPlayableAnimations = new string[0];

            if (string.IsNullOrEmpty(normalized) || !File.Exists(normalized)) return false;

            if (extraSkinCache.Count >= 16) extraSkinCache.Clear();

            if (BedrockModelLoader.IsBedrockModelFile(normalized))
            {
                var model = BedrockModelLoader.LoadModel(normalized);
                if (model == null || model.TextureNames.Count == 0) return false;
                for (int i = 0; i < model.TextureNames.Count; i++) bedrockTextures.Add(null);
                if (GetOrLoadBedrockTexture(model, bedrockTextures, 0) == null) return false;
                bedrockModel = model;
                bedrockPlayableAnimations = BedrockAnimationPlayer.GetPlayableAnimations(model).ToArray();
                return true;
            }

            var tex = LoadTextureFile(normalized);
            if (tex == null || tex.W < 64 || tex.H < 32) return false;

            skinTex = tex;
            uvScale = Math.Max(1, tex.W / 64);
            isLegacy64x32 = tex.H == tex.W / 2;
            if (!isLegacy64x32)
            {
                int tx = Math.Min(tex.W - 1, 55 * uvScale);
                int ty = Math.Min(tex.H - 1, 20 * uvScale);
                isSlimArm = tex.Bgra[(ty * tex.W + tx) * 4 + 3] < 20;
            }
            else isSlimArm = false;

            return true;
        }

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
                tex = LoadTextureBytes(pngBytes);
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
                        var ov = LoadTextureBytes(ovBytes);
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
                tex = LoadTextureBytes(pngBytes);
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

        public void Render(McPetPose pose, double time, float energy, float beat, double lookX, double lookY, float[] spectrumBands = null)
        {
            if (skinTex == null && bedrockModel == null) return;

            float dt = lastRenderTime > 0 ? (float)Math.Max(0.008, Math.Min(0.08, time - lastRenderTime)) : 0.033f;
            lastRenderTime = time;
            float t = (float)time;

            // 待机随机小动作
            if (pose == McPetPose.Idle && time >= nextIdleFidgetAt)
            {
                fidgetType = rng.Next(1, 3);
                fidgetUntil = time + 2.2;
                nextIdleFidgetAt = time + 5.0 + rng.NextDouble() * 5.0;
            }

            // 计算主角色目标骨骼姿态（单人模式时多人/双人阵型动作自动平滑降级）
            float tgtCamYaw;
            StepPoseState(mainPoseState, pose, dt, t, time, energy, beat, lookX, lookY, 0, 1, true, out tgtCamYaw);
            float blend = mainPoseState.Initialized ? (1f - (float)Math.Exp(-11.5 * dt)) : 1f;
            curCamYaw += (tgtCamYaw - curCamYaw) * blend;

            if (bitmap == null) EnsureBitmap();
            EnsureScratchBuffers(outW);

            // 仅清零上一帧实际绘制过的脏行（invZ ZBuffer 以 0f 代表最远背景，可直接 Array.Clear）
            if (sharedDirtyMaxY >= sharedDirtyMinY)
            {
                int prevW = sharedLastSsW > 0 ? sharedLastSsW : ssW;
                int maxRows = prevW > 0 ? (ssZBuf.Length / prevW) : 0;
                int clearStart = Math.Max(0, sharedDirtyMinY);
                int clearEnd = Math.Min(maxRows - 1, sharedDirtyMaxY);
                if (clearEnd >= clearStart)
                {
                    int zOffset = clearStart * prevW;
                    int zCount = (clearEnd - clearStart + 1) * prevW;
                    if (zOffset + zCount <= ssZBuf.Length) Array.Clear(ssZBuf, zOffset, zCount);
                    else Array.Clear(ssZBuf, 0, ssZBuf.Length);

                    int bOffset = zOffset * 4;
                    int bCount = zCount * 4;
                    if (bOffset + bCount <= ssBgra.Length) Array.Clear(ssBgra, bOffset, bCount);
                    else Array.Clear(ssBgra, 0, ssBgra.Length);
                }
            }
            sharedLastSsW = ssW;
            frameMinY = ssH;
            frameMaxY = -1;

            bool isLitematic = SceneEnabled && string.Equals(ScenePreset, "litematic", StringComparison.OrdinalIgnoreCase) && loadedLitematic != null;
            if (isLitematic && (cachedScene == null || !ReferenceEquals(cachedScene.Model, loadedLitematic) || !string.Equals(cachedScene.BlockDir, loadedBlockDir ?? "", StringComparison.OrdinalIgnoreCase)))
            {
                cachedScene = BuildLitematicSceneCache(loadedLitematic);
            }
            // 帧级缓存相机投影参数，避免每面片重复字符串比较
            frameCamDist = isLitematic
                ? (cachedScene != null ? Math.Max(220f, cachedScene.BoundsRadius * 3.15f) : 220f)
                : 110f;
            float frameZoom = Math.Max(0.35f, Math.Min(4.0f, UserZoom));
            frameFov = 1850f * (ssW / 1024f) * frameZoom;
            frameHalfW = ssW * 0.5f;
            frameCenterY = ssH * 0.51f;

            float basePitch = isLitematic ? 0.34f : 0.22f;
            float pitch = Math.Max(-0.65f, Math.Min(0.95f, basePitch + UserPitchOffset));
            Mat3 camRot = Mat3.Mul(Mat3.RotX(pitch), Mat3.RotY(curCamYaw + UserYawOffset));
            Vec3 camCenter = (isLitematic && cachedScene != null)
                ? new Vec3(cachedScene.BoundsCenterX, cachedScene.BoundsCenterY, cachedScene.BoundsCenterZ)
                : new Vec3(0f, 14.5f, 0f);

            // 1. 渲染 MC 迷你场景（拖拽拎起时隐藏底座，营造被拎离地面的立体感）
            if (SceneEnabled && pose != McPetPose.Drag)
            {
                RenderMiniScene(pose, t, energy, beat, spectrumBands, camRot, camCenter);
            }
            ApplyPetLightTint();

            // 2. 渲染 3D 角色（支持单角色或多盔甲架同框）
            if (isLitematic && loadedLitematic != null && loadedLitematic.ArmorStands != null && loadedLitematic.ArmorStands.Count > 1)
            {
                const float B = 16f;
                int standCount = loadedLitematic.ArmorStands.Count;
                float sumX = 0f, sumY = 0f, sumZ = 0f;
                for (int i = 0; i < standCount; i++)
                {
                    var stand = loadedLitematic.ArmorStands[i];
                    sumX += (stand.X - loadedLitematic.AnchorX) * B;
                    sumY += (stand.Y - loadedLitematic.AnchorY) * B;
                    sumZ += (stand.Z - loadedLitematic.AnchorZ) * B;
                }
                float centerX = sumX / standCount;
                float centerY = sumY / standCount;
                float centerZ = sumZ / standCount;

                Tex2D mainTex = skinTex;
                int mainUvScale = uvScale;
                bool mainLegacy = isLegacy64x32;
                bool mainSlim = isSlimArm;

                reusableGuestSlots.Clear();
                foreach (var kv in slotConfigMap)
                {
                    if (kv.Key.StartsWith("guest:", StringComparison.OrdinalIgnoreCase) && kv.Value != null)
                        reusableGuestSlots.Add(kv.Value);
                }
                int guestIdx = 0;

                try
                {
                    for (int i = 0; i < standCount; i++)
                    {
                        var stand = loadedLitematic.ArmorStands[i];
                        MultiPetSlotConfig slotCfg = null;
                        slotConfigMap.TryGetValue(stand.SlotKey, out slotCfg);

                        // 解析该槽位皮肤：槽位指定皮肤 -> 命名牌匹配预设 -> 1号位回退主皮肤 / 2+号位默认空气或合体访客
                        LoadedSkin slotSkin = null;
                        if (slotCfg != null && !string.IsNullOrWhiteSpace(slotCfg.SkinPath))
                            slotSkin = GetOrLoadExtraSkin(slotCfg.SkinPath);
                        if (slotSkin == null && !string.IsNullOrWhiteSpace(stand.Name))
                        {
                            DesktopPetPreset matchedPreset;
                            if (presetNameMap.TryGetValue(stand.Name.Trim(), out matchedPreset) && !string.IsNullOrWhiteSpace(matchedPreset.SkinPath))
                                slotSkin = GetOrLoadExtraSkin(matchedPreset.SkinPath);
                        }

                        if (i > 0 && slotSkin == null)
                        {
                            if (guestIdx < reusableGuestSlots.Count)
                            {
                                var guestCfg = reusableGuestSlots[guestIdx++];
                                if (!string.IsNullOrWhiteSpace(guestCfg.SkinPath))
                                    slotSkin = GetOrLoadExtraSkin(guestCfg.SkinPath);
                            }
                            else
                            {
                                // 未配置独立皮肤、未匹配预设且无合体访客时，默认为空气不画分身
                                continue;
                            }
                        }

                        if (slotSkin != null)
                        {
                            skinTex = slotSkin.Tex;
                            uvScale = slotSkin.UvScale;
                            isLegacy64x32 = slotSkin.IsLegacy64x32;
                            isSlimArm = slotSkin.IsSlimArm;
                        }
                        else
                        {
                            skinTex = mainTex;
                            uvScale = mainUvScale;
                            isLegacy64x32 = mainLegacy;
                            isSlimArm = mainSlim;
                        }

                        // 解析该槽位动作：拎起/摸头全员响应；否则检查槽位动作覆盖
                        McPetPose charPose = pose;
                        bool isOverride = false;
                        if (pose != McPetPose.Drag && pose != McPetPose.Pat && slotCfg != null &&
                            !string.IsNullOrWhiteSpace(slotCfg.PoseOverride) &&
                            !string.Equals(slotCfg.PoseOverride, "follow", StringComparison.OrdinalIgnoreCase))
                        {
                            McPetPose parsedPose;
                            if (Enum.TryParse(slotCfg.PoseOverride, true, out parsedPose))
                            {
                                charPose = parsedPose;
                                isOverride = true;
                            }
                        }

                        // 齐舞 vs 轻微错峰相位偏移
                        float charT = (!isOverride && !IsFormationPose(charPose) &&
                                       string.Equals(multiPetSyncMode, "staggered", StringComparison.OrdinalIgnoreCase))
                            ? (t + i * 0.42f) : t;

                        PoseState st;
                        if (!slotPoseStates.TryGetValue(stand.SlotKey, out st))
                        {
                            st = new PoseState();
                            slotPoseStates[stand.SlotKey] = st;
                        }
                        float unusedCamYaw;
                        StepPoseState(st, charPose, dt, charT, time, energy, beat, lookX, lookY, i, standCount, false, out unusedCamYaw);

                        bool useFormation = IsFormationPose(charPose) && pose != McPetPose.Drag && pose != McPetPose.Pat;
                        float offX = useFormation ? (centerX + st.BodyX) : ((stand.X - loadedLitematic.AnchorX) * B + st.BodyX);
                        float offY = useFormation ? centerY : (stand.Y - loadedLitematic.AnchorY) * B;
                        float offZ = useFormation ? (centerZ + st.BodyZ) : ((stand.Z - loadedLitematic.AnchorZ) * B + st.BodyZ);
                        Vec3 worldOffset = pose == McPetPose.Drag ? new Vec3(offX, 0f, offZ) : new Vec3(offX, offY, offZ);

                        float totalYaw = useFormation ? st.BodyYaw : (stand.YawRad + st.BodyYaw);
                        Mat3 cRot = camRot;
                        if (Math.Abs(totalYaw) > 1e-4f) cRot = Mat3.Mul(cRot, Mat3.RotY(totalYaw));
                        if (Math.Abs(st.BodyPitch) > 1e-4f) cRot = Mat3.Mul(cRot, Mat3.RotX(st.BodyPitch));

                        Vec3 cCenter = camCenter - worldOffset;
                        if (Math.Abs(totalYaw) > 1e-4f) cCenter = Mat3.RotY(-totalYaw).Transform(cCenter);
                        if (Math.Abs(st.BodyPitch) > 1e-4f) cCenter = Mat3.RotX(-st.BodyPitch).Transform(cCenter);

                        if (slotSkin != null && slotSkin.BedrockModel != null)
                        {
                            RenderBedrockModel(charPose, charT, energy, beat, lookX, lookY, st.BodyY, cRot, cCenter,
                                slotSkin.BedrockModel, slotSkin.BedrockTextures, 0, false);
                        }
                        else if (slotSkin == null && bedrockModel != null)
                        {
                            RenderBedrockModel(charPose, charT, energy, beat, lookX, lookY, st.BodyY, cRot, cCenter);
                        }
                        else if (skinTex != null)
                        {
                            DrawCharacterParts(st.HeadPitch, st.HeadYaw, st.HeadRoll, st.RArmX, st.RArmZ, st.LArmX, st.LArmZ,
                                st.RLegX, st.LLegX, st.BodyY, st.BodyRoll, cRot, cCenter);
                        }
                    }
                }
                finally
                {
                    skinTex = mainTex;
                    uvScale = mainUvScale;
                    isLegacy64x32 = mainLegacy;
                    isSlimArm = mainSlim;
                }
            }
            else
            {
                float anchorYaw = (isLitematic && loadedLitematic != null && loadedLitematic.HasArmorStand)
                    ? loadedLitematic.AnchorYawRad : 0f;
                float totalCharYaw = anchorYaw + mainPoseState.BodyYaw;
                Mat3 charCamRot = Math.Abs(totalCharYaw) > 1e-4f
                    ? Mat3.Mul(camRot, Mat3.RotY(totalCharYaw))
                    : camRot;
                Vec3 charCamCenter = Math.Abs(totalCharYaw) > 1e-4f
                    ? Mat3.RotY(-totalCharYaw).Transform(camCenter)
                    : camCenter;
                if (bedrockModel != null)
                {
                    RenderBedrockModel(pose, t, energy, beat, lookX, lookY, mainPoseState.BodyY, charCamRot, charCamCenter);
                }
                else
                {
                    DrawCharacterParts(mainPoseState.HeadPitch, mainPoseState.HeadYaw, mainPoseState.HeadRoll,
                        mainPoseState.RArmX, mainPoseState.RArmZ, mainPoseState.LArmX, mainPoseState.LArmZ,
                        mainPoseState.RLegX, mainPoseState.LLegX, mainPoseState.BodyY, mainPoseState.BodyRoll, charCamRot, charCamCenter);
                }
            }

            curLightR = curLightG = curLightB = 1f;

            // 3. 仅提交本帧与上一帧的并集脏行到 WriteableBitmap
            sharedDirtyMinY = frameMinY;
            sharedDirtyMaxY = frameMaxY;

            bool hasCur = frameMaxY >= frameMinY;
            bool hasPrev = prevOutMaxY >= prevOutMinY;
            if (hasCur || hasPrev)
            {
                int copyMinY = hasCur && hasPrev
                    ? Math.Min(frameMinY, prevOutMinY)
                    : (hasCur ? frameMinY : prevOutMinY);
                int copyMaxY = hasCur && hasPrev
                    ? Math.Max(frameMaxY, prevOutMaxY)
                    : (hasCur ? frameMaxY : prevOutMaxY);
                copyMinY = Math.Max(0, copyMinY);
                copyMaxY = Math.Min(outH - 1, copyMaxY);
                if (copyMaxY >= copyMinY)
                {
                    int rows = copyMaxY - copyMinY + 1;
                    bitmap.WritePixels(new Int32Rect(0, copyMinY, outW, rows), ssBgra, outW * 4, copyMinY * outW * 4);
                }
            }
            prevOutMinY = frameMinY;
            prevOutMaxY = frameMaxY;
        }

        private void DrawCharacterParts(float headPitch, float headYaw, float headRoll,
            float rArmX, float rArmZ, float lArmX, float lArmZ,
            float rLegX, float lLegX, float by, float bodyRoll,
            Mat3 charCamRot, Vec3 charCamCenter)
        {
            float armW = isSlimArm ? 3f : 4f;
            float armPivotX = 4f + armW * 0.5f;

            // Head (8x8x8)
            DrawSkinBox(8, 8, 8, 0, 0, 0f, new Vec3(0, 4, 0), new Vec3(0, 24 + by, 0), headPitch, headYaw, headRoll, charCamRot, charCamCenter);
            DrawSkinBox(8, 8, 8, 32, 0, 0.5f, new Vec3(0, 4, 0), new Vec3(0, 24 + by, 0), headPitch, headYaw, headRoll, charCamRot, charCamCenter);

            // Body (8x12x4)
            DrawSkinBox(8, 12, 4, 16, 16, 0f, new Vec3(0, 0, 0), new Vec3(0, 18 + by, 0), 0, 0, bodyRoll, charCamRot, charCamCenter);
            if (!isLegacy64x32)
                DrawSkinBox(8, 12, 4, 16, 32, 0.25f, new Vec3(0, 0, 0), new Vec3(0, 18 + by, 0), 0, 0, bodyRoll, charCamRot, charCamCenter);

            // Right Arm (-X)
            DrawSkinBox(armW, 12, 4, 40, 16, 0f, new Vec3(0, -4, 0), new Vec3(-armPivotX, 22 + by, 0), rArmX, 0, rArmZ, charCamRot, charCamCenter);
            if (!isLegacy64x32)
                DrawSkinBox(armW, 12, 4, 40, 32, 0.25f, new Vec3(0, -4, 0), new Vec3(-armPivotX, 22 + by, 0), rArmX, 0, rArmZ, charCamRot, charCamCenter);

            // Left Arm (+X)
            int lArmU = isLegacy64x32 ? 40 : 32;
            int lArmV = isLegacy64x32 ? 16 : 48;
            DrawSkinBox(armW, 12, 4, lArmU, lArmV, 0f, new Vec3(0, -4, 0), new Vec3(armPivotX, 22 + by, 0), lArmX, 0, lArmZ, charCamRot, charCamCenter);
            if (!isLegacy64x32)
                DrawSkinBox(armW, 12, 4, 48, 48, 0.25f, new Vec3(0, -4, 0), new Vec3(armPivotX, 22 + by, 0), lArmX, 0, lArmZ, charCamRot, charCamCenter);

            // Right Leg (-X)
            DrawSkinBox(4, 12, 4, 0, 16, 0f, new Vec3(0, -6, 0), new Vec3(-2, 12 + by, 0), rLegX, 0, 0, charCamRot, charCamCenter);
            if (!isLegacy64x32)
                DrawSkinBox(4, 12, 4, 0, 32, 0.25f, new Vec3(0, -6, 0), new Vec3(-2, 12 + by, 0), rLegX, 0, 0, charCamRot, charCamCenter);

            // Left Leg (+X)
            int lLegU = isLegacy64x32 ? 0 : 16;
            int lLegV = isLegacy64x32 ? 16 : 48;
            DrawSkinBox(4, 12, 4, lLegU, lLegV, 0f, new Vec3(0, -6, 0), new Vec3(2, 12 + by, 0), lLegX, 0, 0, charCamRot, charCamCenter);
            if (!isLegacy64x32)
                DrawSkinBox(4, 12, 4, 0, 48, 0.25f, new Vec3(0, -6, 0), new Vec3(2, 12 + by, 0), lLegX, 0, 0, charCamRot, charCamCenter);
        }

        private void StepPoseState(PoseState st, McPetPose pose, float dt, float t, double time, float energy, float beat,
            double lookX, double lookY, int slotIdx, int slotCount, bool isMainSingle, out float tgtCamYaw)
        {
            if (isMainSingle || slotCount <= 1)
                pose = FallbackSinglePose(pose);

            float tgtHeadPitch = (float)(-lookY * 0.25);
            float tgtHeadYaw = (float)(-lookX * 0.38);
            float tgtHeadRoll = 0f;
            float tgtRArmX = 0f, tgtRArmZ = -0.07f;
            float tgtLArmX = 0f, tgtLArmZ = 0.07f;
            float tgtRLegX = 0f, tgtLLegX = 0f;
            float tgtBodyX = 0f, tgtBodyY = 0f, tgtBodyZ = 0f;
            float tgtBodyPitch = 0f, tgtBodyRoll = 0f, tgtBodyYaw = 0f;
            tgtCamYaw = 0.30f;
            bool instantYaw = false;
            bool isOdd = (slotIdx % 2) == 1;

            switch (pose)
            {
                case McPetPose.Music:
                {
                    float speed = 5.4f;
                    float wave = (float)Math.Sin(t * speed);
                    float pulse = Math.Min(1f, beat * 1.15f);
                    tgtBodyY = -pulse * 1.35f + Math.Abs(wave) * 0.45f;
                    tgtBodyRoll = wave * (0.04f + energy * 0.04f);
                    tgtHeadRoll = wave * (0.12f + pulse * 0.10f);
                    tgtHeadPitch = -0.04f + pulse * 0.14f;
                    tgtRArmX = -0.35f + wave * (0.38f + energy * 0.35f);
                    tgtLArmX = -0.35f - wave * (0.38f + energy * 0.35f);
                    tgtRArmZ = -0.14f - pulse * 0.12f;
                    tgtLArmZ = 0.14f + pulse * 0.12f;
                    tgtRLegX = wave * (0.16f + energy * 0.16f);
                    tgtLLegX = -tgtRLegX;
                    tgtCamYaw = 0.28f + (float)Math.Sin(t * 1.6f) * 0.12f;
                    break;
                }
                case McPetPose.Drag:
                {
                    tgtBodyY = 2.0f;
                    tgtHeadPitch = 0.16f;
                    tgtHeadRoll = (float)Math.Sin(t * 12f) * 0.12f;
                    tgtRArmX = -2.25f + (float)Math.Sin(t * 14f) * 0.22f;
                    tgtLArmX = -2.25f - (float)Math.Sin(t * 14f) * 0.22f;
                    tgtRArmZ = -0.42f;
                    tgtLArmZ = 0.42f;
                    tgtRLegX = (float)Math.Sin(t * 16f) * 0.62f;
                    tgtLLegX = -tgtRLegX;
                    tgtCamYaw = 0.16f;
                    break;
                }
                case McPetPose.Pat:
                {
                    tgtBodyY = (float)Math.Abs(Math.Sin(t * 8f)) * 0.9f;
                    tgtHeadPitch = -0.20f;
                    tgtHeadRoll = (float)Math.Sin(t * 7.5f) * 0.16f;
                    tgtRArmX = -1.35f + (float)Math.Sin(t * 9.5f) * 0.28f;
                    tgtLArmX = -1.35f - (float)Math.Sin(t * 9.5f) * 0.28f;
                    tgtRArmZ = -0.26f;
                    tgtLArmZ = 0.26f;
                    tgtCamYaw = 0.22f;
                    break;
                }
                case McPetPose.Focus:
                {
                    tgtBodyY = -10.0f;
                    tgtRLegX = -1.52f;
                    tgtLLegX = -1.52f;
                    tgtHeadPitch = 0.16f + (float)Math.Sin(t * 1.8f) * 0.03f;
                    tgtHeadYaw = (float)(-lookX * 0.18);
                    tgtRArmX = -0.78f + (float)Math.Sin(t * 6.5f) * 0.08f;
                    tgtLArmX = -0.78f - (float)Math.Sin(t * 6.5f) * 0.08f;
                    tgtRArmZ = -0.05f;
                    tgtLArmZ = 0.05f;
                    tgtCamYaw = 0.28f;
                    break;
                }
                case McPetPose.Sleep:
                {
                    tgtBodyY = -10.0f;
                    tgtRLegX = -1.52f;
                    tgtLLegX = -1.52f;
                    tgtHeadPitch = 0.34f + (float)Math.Sin(t * 1.3f) * 0.09f;
                    tgtHeadYaw = 0.06f;
                    tgtHeadRoll = 0.11f;
                    tgtRArmX = -0.22f;
                    tgtLArmX = -0.22f;
                    tgtRArmZ = -0.10f;
                    tgtLArmZ = 0.10f;
                    tgtCamYaw = 0.32f;
                    break;
                }
                case McPetPose.SitSwing:
                {
                    tgtBodyY = -10.0f;
                    tgtRLegX = -1.52f + (float)Math.Sin(t * 4.2f) * 0.24f;
                    tgtLLegX = -1.52f - (float)Math.Sin(t * 4.2f) * 0.24f;
                    tgtHeadRoll = (float)Math.Sin(t * 2.1f) * 0.10f;
                    tgtRArmX = -0.25f; tgtLArmX = -0.25f;
                    tgtRArmZ = -0.14f; tgtLArmZ = 0.14f;
                    break;
                }
                case McPetPose.JumpCheer:
                {
                    float hop = (float)Math.Abs(Math.Sin(t * 7.2f));
                    tgtBodyY = hop * 4.8f;
                    tgtHeadPitch = -0.16f;
                    tgtRArmX = -2.65f + (float)Math.Sin(t * 14f) * 0.18f;
                    tgtLArmX = -2.65f - (float)Math.Sin(t * 14f) * 0.18f;
                    tgtRArmZ = 0.28f; tgtLArmZ = -0.28f;
                    tgtRLegX = hop * 0.25f; tgtLLegX = -hop * 0.25f;
                    break;
                }
                case McPetPose.SpinDance:
                {
                    tgtBodyY = (float)Math.Abs(Math.Sin(t * 5.0f)) * 1.6f;
                    tgtBodyYaw = (t * 2.6f) % (float)(Math.PI * 2.0);
                    instantYaw = true;
                    tgtHeadRoll = (float)Math.Sin(t * 5.0f) * 0.14f;
                    tgtRArmX = -1.25f; tgtLArmX = -1.25f;
                    tgtRArmZ = -0.65f; tgtLArmZ = 0.65f;
                    tgtRLegX = (float)Math.Sin(t * 5.0f) * 0.28f;
                    tgtLLegX = -tgtRLegX;
                    break;
                }
                case McPetPose.Salute:
                {
                    tgtHeadPitch = -0.05f;
                    tgtRArmX = -2.25f; tgtRArmZ = 0.35f;
                    tgtLArmX = 0.05f; tgtLArmZ = 0.06f;
                    break;
                }
                case McPetPose.Clap:
                {
                    float clap = (float)Math.Abs(Math.Sin(t * 9.5f));
                    tgtHeadRoll = (float)Math.Sin(t * 4.75f) * 0.08f;
                    tgtRArmX = -1.15f; tgtLArmX = -1.15f;
                    tgtRArmZ = 0.12f + clap * 0.34f;
                    tgtLArmZ = -0.12f - clap * 0.34f;
                    break;
                }
                case McPetPose.Bow:
                {
                    tgtHeadPitch = 0.55f;
                    tgtBodyY = -1.2f;
                    tgtRArmX = 0.35f; tgtLArmX = 0.35f;
                    tgtRArmZ = -0.10f; tgtLArmZ = 0.10f;
                    break;
                }
                case McPetPose.Wave:
                {
                    tgtHeadRoll = -0.12f;
                    tgtRArmX = -2.15f;
                    tgtRArmZ = 0.35f + (float)Math.Sin(t * 11f) * 0.32f;
                    tgtLArmX = 0.08f; tgtLArmZ = 0.08f;
                    break;
                }
                case McPetPose.Think:
                {
                    tgtHeadPitch = -0.10f;
                    tgtHeadRoll = 0.14f + (float)Math.Sin(t * 2.0f) * 0.03f;
                    tgtRArmX = -0.95f; tgtRArmZ = -0.08f;
                    tgtLArmX = -0.10f; tgtLArmZ = 0.10f;
                    break;
                }
                case McPetPose.Stretch:
                {
                    // 6.5 秒舒展伸懒腰：缓缓抬起 -> 停留约 3 秒微晃 -> 缓缓放下
                    float p = t % 6.5f;
                    float factor = 0f;
                    if (p < 1.2f) factor = 0.5f - 0.5f * (float)Math.Cos(Math.PI * (p / 1.2f));
                    else if (p < 4.2f) factor = 1.0f;
                    else if (p < 5.4f) factor = 0.5f + 0.5f * (float)Math.Cos(Math.PI * ((p - 4.2f) / 1.2f));
                    float holdSway = factor > 0.85f ? (float)Math.Sin(t * 2.2f) * 0.08f * factor : 0f;
                    tgtBodyY = factor * 0.9f;
                    tgtHeadPitch = -0.18f * factor;
                    tgtHeadRoll = holdSway * 0.6f;
                    tgtRArmX = -2.55f * factor - 0.10f;
                    tgtLArmX = -2.55f * factor - 0.10f;
                    tgtRArmZ = -0.32f * factor;
                    tgtLArmZ = 0.32f * factor;
                    break;
                }
                case McPetPose.Walk:
                {
                    float cyc = (float)Math.Sin(t * 5.2f);
                    tgtBodyY = Math.Abs(cyc) * 0.7f;
                    tgtHeadPitch = 0.06f;
                    tgtRLegX = cyc * 0.55f;
                    tgtLLegX = -cyc * 0.55f;
                    tgtRArmX = -cyc * 0.48f;
                    tgtLArmX = cyc * 0.48f;
                    break;
                }
                case McPetPose.Curious:
                {
                    float sway = (float)Math.Sin(t * 2.0f);
                    tgtHeadRoll = 0.18f + sway * 0.04f;
                    tgtHeadYaw = sway * 0.24f;
                    tgtRArmX = -0.08f; tgtLArmX = -0.08f;
                    tgtRArmZ = -0.14f; tgtLArmZ = 0.14f;
                    break;
                }
                case McPetPose.DjBeat:
                {
                    float nod = (float)Math.Sin(t * 5.0f);
                    float side = (float)Math.Sin(t * 2.5f);
                    tgtBodyY = -Math.Abs(nod) * 0.5f;
                    tgtBodyRoll = side * 0.12f;
                    tgtHeadPitch = Math.Max(0f, nod) * 0.26f;
                    tgtHeadRoll = side * 0.10f;
                    tgtRArmX = -1.55f + nod * 0.22f; tgtRArmZ = -0.45f;
                    tgtLArmX = -1.55f - nod * 0.22f; tgtLArmZ = 0.45f;
                    break;
                }
                case McPetPose.HighFive:
                {
                    float cycle = (t * 2.2f) % (float)(Math.PI * 2.0);
                    float hit = (float)Math.Pow(Math.Max(0.0, Math.Sin(cycle)), 3.0);
                    int pairIdx = slotIdx / 2;
                    float pairZ = pairIdx * 18.0f;
                    tgtBodyYaw = isOdd ? 1.30f : -1.30f;
                    tgtBodyX = isOdd ? (-13.2f - hit * 1.5f) : (13.2f + hit * 1.5f);
                    tgtBodyZ = pairZ + (isOdd ? -5.2f : 5.2f);
                    tgtBodyY = hit * 1.1f;
                    tgtHeadPitch = -0.08f * hit;
                    tgtRArmX = -1.60f - hit * 0.50f;
                    tgtRArmZ = 0.15f - hit * 0.15f;
                    tgtLArmX = 0.12f; tgtLArmZ = 0.10f;
                    break;
                }
                case McPetPose.Chatting:
                {
                    int pairIdx = slotIdx / 2;
                    tgtBodyX = isOdd ? -11.0f : 11.0f;
                    tgtBodyZ = pairIdx * 18.0f;
                    tgtBodyYaw = isOdd ? 0.95f : -0.95f;
                    bool turn = Math.Sin(t * 0.9f) > 0.0;
                    bool speaking = isOdd ? !turn : turn;
                    if (speaking)
                    {
                        tgtHeadPitch = (float)Math.Sin(t * 6.0f) * 0.10f;
                        tgtRArmX = -0.85f + (float)Math.Sin(t * 4.5f) * 0.25f;
                        tgtLArmX = -0.55f - (float)Math.Cos(t * 4.5f) * 0.18f;
                    }
                    else
                    {
                        tgtHeadRoll = 0.16f;
                        tgtHeadPitch = (float)Math.Sin(t * 2.5f) * 0.08f;
                        tgtRArmX = -0.15f; tgtLArmX = -0.15f;
                    }
                    break;
                }
                case McPetPose.StageSolo:
                {
                    int soloIdx = ((int)(t / 3.5f)) % slotCount;
                    if (slotIdx == soloIdx)
                    {
                        tgtBodyX = 0f;
                        tgtBodyZ = 4.0f;
                        tgtBodyY = (float)Math.Abs(Math.Sin(t * 5.0f)) * 1.6f;
                        tgtBodyYaw = (t * 2.8f) % (float)(Math.PI * 2.0);
                        instantYaw = true;
                        tgtRArmX = -1.45f; tgtLArmX = -1.45f;
                        tgtRArmZ = 0.45f; tgtLArmZ = -0.45f;
                    }
                    else
                    {
                        float ang = (float)(Math.PI * 2.0 * slotIdx) / slotCount;
                        tgtBodyX = slotCount == 2 ? (isOdd ? -11.0f : 11.0f) : (float)Math.Sin(ang) * 16.0f;
                        tgtBodyZ = slotCount == 2 ? 0f : (float)Math.Cos(ang) * 16.0f;
                        tgtBodyYaw = slotCount == 2 ? (isOdd ? 0.75f : -0.75f) : (ang + (float)Math.PI);
                        float clap = (float)Math.Abs(Math.Sin(t * 9.0f));
                        tgtRArmX = -1.15f; tgtLArmX = -1.15f;
                        tgtRArmZ = 0.12f + clap * 0.34f;
                        tgtLArmZ = -0.12f - clap * 0.34f;
                    }
                    break;
                }
                case McPetPose.CircleSit:
                {
                    float ang = (float)(Math.PI * 2.0 * slotIdx) / slotCount;
                    float radius = 14.0f + slotCount * 2.2f;
                    tgtBodyX = (float)Math.Sin(ang) * radius;
                    tgtBodyZ = (float)Math.Cos(ang) * radius;
                    tgtBodyYaw = ang + (float)Math.PI;
                    tgtBodyY = -10.0f;
                    float swing = (float)Math.Sin(t * 3.0f + slotIdx * 0.9f);
                    tgtRLegX = -1.52f + swing * 0.14f;
                    tgtLLegX = -1.52f - swing * 0.14f;
                    tgtHeadYaw = (float)Math.Sin(t * 1.1f + slotIdx * 2.1f) * 0.35f;
                    tgtHeadRoll = (float)Math.Sin(t * 1.8f + slotIdx) * 0.08f;
                    tgtRArmX = -0.25f; tgtLArmX = -0.25f;
                    tgtRArmZ = -0.18f; tgtLArmZ = 0.18f;
                    break;
                }
                case McPetPose.CircleHold:
                {
                    float baseAng = (float)(Math.PI * 2.0 * slotIdx) / slotCount;
                    float ang = baseAng + t * 1.05f;
                    float spread = slotCount == 2 ? 0.75f : (slotCount == 3 ? 0.95f : 1.10f);
                    float halfSpan = 2.0f + 12.0f * (float)Math.Sin(spread);
                    float radius = halfSpan / (float)Math.Sin(Math.PI / slotCount);
                    tgtBodyX = (float)Math.Sin(ang) * radius;
                    tgtBodyZ = (float)Math.Cos(ang) * radius;
                    tgtBodyYaw = ang + (float)Math.PI;
                    instantYaw = true;
                    float hop = (float)Math.Abs(Math.Sin(t * 4.4f + slotIdx * 0.4f));
                    tgtBodyY = hop * 1.2f;
                    tgtHeadRoll = (float)Math.Sin(t * 2.2f + slotIdx) * 0.10f;
                    tgtRArmX = -0.22f; tgtLArmX = -0.22f;
                    tgtRArmZ = -spread; tgtLArmZ = spread;
                    tgtRLegX = (float)Math.Sin(t * 4.4f + slotIdx) * 0.28f;
                    tgtLLegX = -tgtRLegX;
                    break;
                }
                case McPetPose.CircleNap:
                {
                    tgtBodyPitch = -(float)(Math.PI * 0.5);
                    tgtBodyY = 4.0f;
                    tgtRArmX = -0.05f; tgtLArmX = -0.05f;
                    tgtRLegX = Math.Max(0f, (float)Math.Sin(t * 2.0f + slotIdx * 2.1f)) * -0.15f;
                    tgtLLegX = Math.Max(0f, (float)Math.Cos(t * 1.8f + slotIdx * 1.4f)) * -0.12f;
                    if (slotCount == 2)
                    {
                        tgtBodyX = isOdd ? -8.5f : 8.5f;
                        tgtBodyZ = 14.0f;
                        tgtBodyYaw = 0f;
                        tgtRArmZ = isOdd ? -0.42f : -0.20f;
                        tgtLArmZ = isOdd ? 0.20f : 0.42f;
                        // 加入轻微错峰相位差，无需同时机械转头
                        float phaseOffset = isOdd ? 0.38f : 0f;
                        float p = (t + phaseOffset) % 5.8f;
                        float glance = 0f;
                        if (p > 1.8f && p < 3.9f)
                            glance = (float)Math.Sin(((p - 1.8f) / 2.1f) * Math.PI);
                        tgtHeadYaw = (isOdd ? 0.95f : -0.95f) * glance;
                        tgtHeadRoll = (isOdd ? -0.18f : 0.18f) * glance;
                    }
                    else
                    {
                        float ang = (float)(Math.PI * 2.0 * slotIdx) / slotCount;
                        float innerGap = 4.5f + slotCount * 1.4f;
                        float radius = 32.0f + innerGap;
                        tgtBodyX = (float)Math.Sin(ang) * radius;
                        tgtBodyZ = (float)Math.Cos(ang) * radius;
                        tgtBodyYaw = ang;
                        tgtRArmZ = -0.52f;
                        tgtLArmZ = 0.52f;
                        // 随机事件转头：大多数时间安静仰望，偶尔随机向左右转头停留片刻再回正
                        if (st.NextGlanceAt <= 0.0)
                            st.NextGlanceAt = time + 1.5 + rng.NextDouble() * 4.0;
                        if (time >= st.NextGlanceAt)
                        {
                            float dir = rng.NextDouble() < 0.5 ? -1f : 1f;
                            st.GlanceYaw = dir * (0.45f + (float)rng.NextDouble() * 0.35f);
                            st.GlanceUntil = time + 1.2 + rng.NextDouble() * 1.1;
                            st.NextGlanceAt = st.GlanceUntil + 2.5 + rng.NextDouble() * 4.5;
                        }
                        if (time < st.GlanceUntil)
                        {
                            tgtHeadYaw = st.GlanceYaw;
                            tgtHeadRoll = -st.GlanceYaw * 0.15f;
                        }
                        else
                        {
                            tgtHeadYaw = 0f;
                            tgtHeadRoll = 0f;
                        }
                    }
                    break;
                }
                default: // Idle
                {
                    float breathe = (float)Math.Sin(t * 2.1f);
                    tgtBodyY = breathe * 0.25f;
                    tgtRArmX = breathe * 0.05f;
                    tgtLArmX = -breathe * 0.05f;
                    tgtRArmZ = -0.06f - breathe * 0.02f;
                    tgtLArmZ = 0.06f + breathe * 0.02f;
                    if (isMainSingle && time < fidgetUntil)
                    {
                        if (fidgetType == 1)
                        {
                            tgtRArmX = -1.85f;
                            tgtRArmZ = -0.35f + (float)Math.Sin(t * 10f) * 0.22f;
                            tgtHeadRoll = -0.10f;
                        }
                        else if (fidgetType == 2)
                        {
                            tgtHeadYaw = (float)Math.Sin(t * 3.0f) * 0.42f;
                        }
                    }
                    break;
                }
            }

            float blend = st.Initialized ? (1f - (float)Math.Exp(-11.5 * dt)) : 1f;
            st.Initialized = true;
            st.HeadPitch += (tgtHeadPitch - st.HeadPitch) * blend;
            st.HeadYaw += (tgtHeadYaw - st.HeadYaw) * blend;
            st.HeadRoll += (tgtHeadRoll - st.HeadRoll) * blend;
            st.RArmX += (tgtRArmX - st.RArmX) * blend;
            st.RArmZ += (tgtRArmZ - st.RArmZ) * blend;
            st.LArmX += (tgtLArmX - st.LArmX) * blend;
            st.LArmZ += (tgtLArmZ - st.LArmZ) * blend;
            st.RLegX += (tgtRLegX - st.RLegX) * blend;
            st.LLegX += (tgtLLegX - st.LLegX) * blend;
            st.BodyX += (tgtBodyX - st.BodyX) * blend;
            st.BodyY += (tgtBodyY - st.BodyY) * blend;
            st.BodyZ += (tgtBodyZ - st.BodyZ) * blend;
            st.BodyPitch += (tgtBodyPitch - st.BodyPitch) * blend;
            st.BodyRoll += (tgtBodyRoll - st.BodyRoll) * blend;
            if (instantYaw) st.BodyYaw = tgtBodyYaw;
            else st.BodyYaw += (tgtBodyYaw - st.BodyYaw) * blend;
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

        private static void UpdateSolidTexAlpha(Tex2D tex, byte r, byte g, byte b, byte a)
        {
            tex.Bgra[0] = b;
            tex.Bgra[1] = g;
            tex.Bgra[2] = r;
            tex.Bgra[3] = a;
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
            if (string.IsNullOrEmpty(name)) return false;
            string n = name.ToLowerInvariant();
            return n.Contains("sea_lantern") || n.Contains("glowstone") || n.Contains("lantern") ||
                   n.Contains("froglight") || n.Contains("shroomlight") || n.Contains("end_rod");
        }

        private static Tex2D MakeSolidTexAlpha(byte r, byte g, byte b, byte a)
        {
            return new Tex2D { Bgra = new byte[] { b, g, r, a }, W = 1, H = 1 };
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

        private static SceneBlock MakeGridCube(float cx, float cy, float cz, float size, Tex2D top, Tex2D bottom, Tex2D side)
        {
            return new SceneBlock
            {
                Center = new Vec3(cx, cy, cz),
                Size = new Vec3(size, size, size),
                Top = top,
                Bottom = bottom,
                Side = side
            };
        }

        private void DrawTexturedBlock(SceneBlock b, Mat3 rot, Mat3 camRot, Vec3 camCenter, bool emissive = false)
        {
            float hw = b.Size.X * 0.5f, hh = b.Size.Y * 0.5f, hd = b.Size.Z * 0.5f;
            Vec3 p = b.Center;

            float sf = emissive ? 1.06f : 0.96f, sb = emissive ? 1.04f : 0.80f;
            float sr = emissive ? 1.05f : 0.88f, sl = emissive ? 1.05f : 0.85f;
            float st = emissive ? 1.08f : 1.04f, sbot = emissive ? 1.00f : 0.70f;
            DrawFullTexQuad(new Vec3(-hw, hh, hd), new Vec3(hw, hh, hd), new Vec3(hw, -hh, hd), new Vec3(-hw, -hh, hd), b.Side, sf, rot, p, camRot, camCenter);
            DrawFullTexQuad(new Vec3(hw, hh, -hd), new Vec3(-hw, hh, -hd), new Vec3(-hw, -hh, -hd), new Vec3(hw, -hh, -hd), b.Side, sb, rot, p, camRot, camCenter);
            DrawFullTexQuad(new Vec3(hw, hh, hd), new Vec3(hw, hh, -hd), new Vec3(hw, -hh, -hd), new Vec3(hw, -hh, hd), b.Side, sr, rot, p, camRot, camCenter);
            DrawFullTexQuad(new Vec3(-hw, hh, -hd), new Vec3(-hw, hh, hd), new Vec3(-hw, -hh, hd), new Vec3(-hw, -hh, -hd), b.Side, sl, rot, p, camRot, camCenter);
            DrawFullTexQuad(new Vec3(-hw, hh, -hd), new Vec3(hw, hh, -hd), new Vec3(hw, hh, hd), new Vec3(-hw, hh, hd), b.Top, st, rot, p, camRot, camCenter);
            DrawFullTexQuad(new Vec3(-hw, -hh, hd), new Vec3(hw, -hh, hd), new Vec3(hw, -hh, -hd), new Vec3(-hw, -hh, -hd), b.Bottom, sbot, rot, p, camRot, camCenter);
        }

        private float GetCurrentCamDist()
        {
            bool isLitematic = SceneEnabled && string.Equals(ScenePreset, "litematic", StringComparison.OrdinalIgnoreCase) && loadedLitematic != null;
            return isLitematic
                ? (cachedScene != null ? Math.Max(220f, cachedScene.BoundsRadius * 3.15f) : 220f)
                : 110f;
        }

        private void DrawCrossPlant(float centerX, float baseY, float centerZ, float width, float height, Tex2D tex, Mat3 camRot, Vec3 camCenter)
        {
            if (tex == null) return;
            float r = width * 0.5f * 0.70710678f;
            Vec3 pivot = new Vec3(centerX, baseY + height * 0.5f, centerZ);
            float hh = height * 0.5f;
            Mat3 identity = Mat3.RotY(0f);

            // 平面 1（东北-西南对角，正反双面）
            DrawFullTexQuad(new Vec3(-r, hh, -r), new Vec3(r, hh, r), new Vec3(r, -hh, r), new Vec3(-r, -hh, -r), tex, 0.98f, identity, pivot, camRot, camCenter);
            DrawFullTexQuad(new Vec3(r, hh, r), new Vec3(-r, hh, -r), new Vec3(-r, -hh, -r), new Vec3(r, -hh, r), tex, 0.98f, identity, pivot, camRot, camCenter);

            // 平面 2（西北-东南对角，正反双面）
            DrawFullTexQuad(new Vec3(-r, hh, r), new Vec3(r, hh, -r), new Vec3(r, -hh, -r), new Vec3(-r, -hh, r), tex, 0.94f, identity, pivot, camRot, camCenter);
            DrawFullTexQuad(new Vec3(r, hh, -r), new Vec3(-r, hh, r), new Vec3(-r, -hh, r), new Vec3(r, -hh, -r), tex, 0.94f, identity, pivot, camRot, camCenter);
        }

        private void DrawFullTexQuad(Vec3 v0, Vec3 v1, Vec3 v2, Vec3 v3, Tex2D tex, float shade, Mat3 rot, Vec3 pivot, Mat3 camRot, Vec3 camCenter)
        {
            if (tex == null) return;
            Vec3 c0 = camRot.Transform((pivot + rot.Transform(v0)) - camCenter);
            Vec3 c1 = camRot.Transform((pivot + rot.Transform(v1)) - camCenter);
            Vec3 c2 = camRot.Transform((pivot + rot.Transform(v2)) - camCenter);
            Vec3 c3 = camRot.Transform((pivot + rot.Transform(v3)) - camCenter);
            Vec3 n = Vec3.Cross(c1 - c0, c2 - c0);
            if (n.X * (-c0.X) + n.Y * (-c0.Y) + n.Z * (frameCamDist - c0.Z) >= 0f) return;

            ProjVert p0 = Project(c0), p1 = Project(c1), p2 = Project(c2), p3 = Project(c3);
            RasterTriangle(p0, p1, p2, 0f, 0f, 1f, 0f, 1f, 1f, tex, 0, 0, tex.W, tex.H, shade);
            RasterTriangle(p0, p2, p3, 0f, 0f, 1f, 1f, 0f, 1f, tex, 0, 0, tex.W, tex.H, shade);
        }

        private void RenderBedrockModel(McPetPose pose, float t, float energy, float beat, double lookX, double lookY,
            float bodyYOffset, Mat3 charCamRot, Vec3 charCamCenter,
            BedrockModelData modelOverride = null, List<Tex2D> texturesOverride = null,
            int textureIndexOverride = -1, bool allowAnimOverride = true)
        {
            BedrockModelData prevModel = bedrockModel;
            int prevTexIdx = activeBedrockTextureIndex;
            bool hasOverride = modelOverride != null && texturesOverride != null && texturesOverride.Count > 0;
            if (hasOverride)
            {
                reusablePrevBedrockTextures.Clear();
                reusablePrevBedrockTextures.AddRange(bedrockTextures);
                bedrockModel = modelOverride;
                bedrockTextures.Clear();
                bedrockTextures.AddRange(texturesOverride);
                if (textureIndexOverride >= 0) activeBedrockTextureIndex = textureIndexOverride;
            }

            try
            {
                if (bedrockModel == null || bedrockTextures.Count == 0) return;

                string animName = null;
                float sampleTime = t;

                if (allowAnimOverride && !string.IsNullOrEmpty(bedrockOneShotAnim) &&
                    bedrockModel.Animations.ContainsKey(bedrockOneShotAnim))
                {
                    if (bedrockOneShotStartTime < 0f) bedrockOneShotStartTime = t;
                    float elapsed = Math.Max(0f, t - bedrockOneShotStartTime);
                    if (elapsed < bedrockOneShotDuration)
                    {
                        animName = bedrockOneShotAnim;
                        sampleTime = elapsed;
                    }
                    else
                    {
                        ClearBedrockOneShot();
                    }
                }

                if (string.IsNullOrEmpty(animName))
                {
                    animName = allowAnimOverride && !string.IsNullOrEmpty(BedrockAnimationOverride) &&
                        bedrockModel.Animations.ContainsKey(BedrockAnimationOverride)
                        ? BedrockAnimationOverride
                        : BedrockAnimationPlayer.ResolveAnimationName(bedrockModel, pose);

                    if (allowAnimOverride && !string.IsNullOrEmpty(animName))
                    {
                        if (!string.Equals(lastAutoBedrockAnim, animName, StringComparison.OrdinalIgnoreCase))
                        {
                            lastAutoBedrockAnim = animName;
                            lastAutoBedrockAnimStartTime = t;
                        }
                        BedrockAnimation trackAnim;
                        if (bedrockModel.Animations.TryGetValue(animName, out trackAnim) &&
                            !string.Equals(trackAnim.Loop, "loop", StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(trackAnim.Loop, "true", StringComparison.OrdinalIgnoreCase))
                        {
                            sampleTime = Math.Max(0f, t - lastAutoBedrockAnimStartTime);
                        }
                    }
                }

                Dictionary<string, BedrockBonePose> bonePoses = null;
                if (!string.IsNullOrEmpty(animName))
                {
                    BedrockAnimation anim;
                    if (bedrockModel.Animations.TryGetValue(animName, out anim))
                        bonePoses = bedrockAnimPlayer.SampleWithAmbientParallels(bedrockModel, anim, sampleTime);
                }

                const float modelScale = 0.80f;
                Mat3 rootRot = Mat3.RotY((float)Math.PI);
                Vec3 rootPos = new Vec3(0f, 0f, 0f);
                Vec3 zeroPivot = new Vec3(0f, 0f, 0f);

                foreach (var rootBone in bedrockModel.RootBones)
                {
                    RenderBedrockBone(rootBone, zeroPivot, rootPos, rootRot, modelScale, bonePoses, lookX, lookY, charCamRot, charCamCenter);
                }
            }
            finally
            {
                if (hasOverride)
                {
                    bedrockModel = prevModel;
                    bedrockTextures.Clear();
                    bedrockTextures.AddRange(reusablePrevBedrockTextures);
                    reusablePrevBedrockTextures.Clear();
                    activeBedrockTextureIndex = prevTexIdx;
                }
            }
        }

        private void RenderBedrockBone(BedrockBone bone, Vec3 parentPivot, Vec3 parentWorldPos, Mat3 parentWorldRot,
            float modelScale, Dictionary<string, BedrockBonePose> bonePoses, double lookX, double lookY,
            Mat3 charCamRot, Vec3 charCamCenter, int depth = 0)
        {
            if (bone == null || !bone.Visible || depth > 64) return;

            BedrockBonePose bp = BedrockBonePose.Identity;
            if (bonePoses != null)
            {
                BedrockBonePose found;
                if (bonePoses.TryGetValue(bone.Uuid, out found) ||
                    (!string.IsNullOrEmpty(bone.Name) && bonePoses.TryGetValue(bone.Name, out found)))
                {
                    bp = found;
                }
            }

            const float Deg2Rad = (float)(Math.PI / 180.0);
            // Bedrock 动画关键帧的 X/Y 旋转与 X 位移符号与右手系相反
            float rx = (bone.RotX - bp.Rx) * Deg2Rad;
            float ry = (bone.RotY - bp.Ry) * Deg2Rad;
            float rz = (bone.RotZ + bp.Rz) * Deg2Rad;

            if (string.Equals(bone.Name, "Head", StringComparison.OrdinalIgnoreCase))
            {
                rx += (float)(-lookY * 0.25);
                ry += (float)(-lookX * 0.38);
            }

            Vec3 localOffset = new Vec3(
                (bone.PivotX - parentPivot.X - bp.Px) * modelScale,
                (bone.PivotY - parentPivot.Y + bp.Py) * modelScale,
                (bone.PivotZ - parentPivot.Z + bp.Pz) * modelScale);

            Vec3 worldPos = parentWorldPos + parentWorldRot.Transform(localOffset);
            Mat3 worldRot = parentWorldRot;
            if (Math.Abs(rx) > 1e-5f || Math.Abs(ry) > 1e-5f || Math.Abs(rz) > 1e-5f)
            {
                Mat3 localRot = Mat3.RotX(rx);
                if (Math.Abs(ry) > 1e-5f) localRot = Mat3.Mul(Mat3.RotY(ry), localRot);
                if (Math.Abs(rz) > 1e-5f) localRot = Mat3.Mul(Mat3.RotZ(rz), localRot);
                worldRot = Mat3.Mul(parentWorldRot, localRot);
            }

            Vec3 curPivot = new Vec3(bone.PivotX, bone.PivotY, bone.PivotZ);
            foreach (var cube in bone.Cubes)
            {
                DrawBedrockCube(cube, curPivot, worldPos, worldRot, modelScale, bp, charCamRot, charCamCenter);
            }

            foreach (var child in bone.Children)
            {
                RenderBedrockBone(child, curPivot, worldPos, worldRot, modelScale, bonePoses, lookX, lookY, charCamRot, charCamCenter, depth + 1);
            }
        }

        private void DrawBedrockCube(BedrockCube cube, Vec3 bonePivot, Vec3 boneWorldPos, Mat3 boneWorldRot,
            float modelScale, BedrockBonePose bp, Mat3 charCamRot, Vec3 charCamCenter)
        {
            if (cube == null || !cube.Visible) return;

            float sx = modelScale * bp.Sx;
            float sy = modelScale * bp.Sy;
            float sz = modelScale * bp.Sz;
            float inf = cube.Inflate;

            float x0 = (cube.FromX - inf - cube.PivotX) * sx;
            float y0 = (cube.FromY - inf - cube.PivotY) * sy;
            float z0 = (cube.FromZ - inf - cube.PivotZ) * sz;
            float x1 = (cube.ToX + inf - cube.PivotX) * sx;
            float y1 = (cube.ToY + inf - cube.PivotY) * sy;
            float z1 = (cube.ToZ + inf - cube.PivotZ) * sz;

            Vec3 cubeRelPivot = new Vec3(
                (cube.PivotX - bonePivot.X) * sx,
                (cube.PivotY - bonePivot.Y) * sy,
                (cube.PivotZ - bonePivot.Z) * sz);
            Vec3 cubeWorldPos = boneWorldPos + boneWorldRot.Transform(cubeRelPivot);
            Mat3 cubeWorldRot = boneWorldRot;
            if (Math.Abs(cube.RotX) > 1e-5f || Math.Abs(cube.RotY) > 1e-5f || Math.Abs(cube.RotZ) > 1e-5f)
            {
                const float Deg2Rad = (float)(Math.PI / 180.0);
                Mat3 cubeRot = Math.Abs(cube.RotX) > 1e-5f ? Mat3.RotX(cube.RotX * Deg2Rad) : Mat3.RotX(0f);
                if (Math.Abs(cube.RotY) > 1e-5f) cubeRot = Mat3.Mul(Mat3.RotY(cube.RotY * Deg2Rad), cubeRot);
                if (Math.Abs(cube.RotZ) > 1e-5f) cubeRot = Mat3.Mul(Mat3.RotZ(cube.RotZ * Deg2Rad), cubeRot);
                cubeWorldRot = Mat3.Mul(boneWorldRot, cubeRot);
            }

            DrawBedrockQuad(new Vec3(x0, y1, z1), new Vec3(x1, y1, z1), new Vec3(x1, y0, z1), new Vec3(x0, y0, z1),
                cube.South, 1.00f, cubeWorldRot, cubeWorldPos, charCamRot, charCamCenter);
            DrawBedrockQuad(new Vec3(x1, y1, z0), new Vec3(x0, y1, z0), new Vec3(x0, y0, z0), new Vec3(x1, y0, z0),
                cube.North, 0.88f, cubeWorldRot, cubeWorldPos, charCamRot, charCamCenter);
            DrawBedrockQuad(new Vec3(x1, y1, z1), new Vec3(x1, y1, z0), new Vec3(x1, y0, z0), new Vec3(x1, y0, z1),
                cube.East, 0.90f, cubeWorldRot, cubeWorldPos, charCamRot, charCamCenter);
            DrawBedrockQuad(new Vec3(x0, y1, z0), new Vec3(x0, y1, z1), new Vec3(x0, y0, z1), new Vec3(x0, y0, z0),
                cube.West, 0.90f, cubeWorldRot, cubeWorldPos, charCamRot, charCamCenter);
            DrawBedrockQuad(new Vec3(x0, y1, z0), new Vec3(x1, y1, z0), new Vec3(x1, y1, z1), new Vec3(x0, y1, z1),
                cube.Up, 1.05f, cubeWorldRot, cubeWorldPos, charCamRot, charCamCenter);
            DrawBedrockQuad(new Vec3(x0, y0, z1), new Vec3(x1, y0, z1), new Vec3(x1, y0, z0), new Vec3(x0, y0, z0),
                cube.Down, 0.74f, cubeWorldRot, cubeWorldPos, charCamRot, charCamCenter);
        }

        private void DrawBedrockQuad(Vec3 v0, Vec3 v1, Vec3 v2, Vec3 v3, BedrockFaceUv face, float shade,
            Mat3 worldRot, Vec3 worldPos, Mat3 camRot, Vec3 camCenter)
        {
            if (!face.Enabled || bedrockModel == null) return;
            int texIdx = activeBedrockTextureIndex > 0 ? activeBedrockTextureIndex : face.TextureIndex;
            if (texIdx < 0 || texIdx >= bedrockTextures.Count) texIdx = 0;
            Tex2D tex = GetOrLoadBedrockTexture(bedrockModel, bedrockTextures, texIdx);
            if (tex == null && texIdx != 0) tex = GetOrLoadBedrockTexture(bedrockModel, bedrockTextures, 0);
            if (tex == null) return;

            Vec3 c0 = camRot.Transform((worldPos + worldRot.Transform(v0)) - camCenter);
            Vec3 c1 = camRot.Transform((worldPos + worldRot.Transform(v1)) - camCenter);
            Vec3 c2 = camRot.Transform((worldPos + worldRot.Transform(v2)) - camCenter);
            Vec3 c3 = camRot.Transform((worldPos + worldRot.Transform(v3)) - camCenter);
            Vec3 n = Vec3.Cross(c1 - c0, c2 - c0);
            if (n.X * (-c0.X) + n.Y * (-c0.Y) + n.Z * (frameCamDist - c0.Z) >= 0f) return;

            float invW = 1f / Math.Max(1, bedrockModel.TexWidth);
            float invH = 1f / Math.Max(1, bedrockModel.TexHeight);
            float u1 = face.U1 * invW;
            float v1t = face.V1 * invH;
            float u2 = face.U2 * invW;
            float v2t = face.V2 * invH;

            ProjVert p0 = Project(c0), p1 = Project(c1), p2 = Project(c2), p3 = Project(c3);
            RasterTriangle(p0, p1, p2, u1, v1t, u2, v1t, u2, v2t, tex, 0, 0, tex.W, tex.H, shade);
            RasterTriangle(p0, p2, p3, u1, v1t, u2, v2t, u1, v2t, tex, 0, 0, tex.W, tex.H, shade);
        }

        private static Tex2D LoadTextureBytes(byte[] pngBytes)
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

                    var formatted = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
                    int w = formatted.PixelWidth, h = formatted.PixelHeight;
                    byte[] pixels = new byte[w * h * 4];
                    formatted.CopyPixels(new Int32Rect(0, 0, w, h), pixels, w * 4, 0);
                    return new Tex2D { Bgra = pixels, W = w, H = h };
                }
            }
            catch { return null; }
        }

        private void DrawSkinBox(float w, float h, float d, int uvX, int uvY, float inflate,
            Vec3 offset, Vec3 pivot, float rx, float ry, float rz, Mat3 camRot, Vec3 camCenter)
        {
            float hw = w * 0.5f + inflate, hh = h * 0.5f + inflate, hd = d * 0.5f + inflate;
            float ox = offset.X, oy = offset.Y, oz = offset.Z;
            Mat3 boneRot = Mat3.Mul(Mat3.RotY(ry), Mat3.Mul(Mat3.RotX(rx), Mat3.RotZ(rz)));
            int iw = (int)w, ih = (int)h, id = (int)d;

            DrawSkinQuad(new Vec3(ox - hw, oy + hh, oz + hd), new Vec3(ox + hw, oy + hh, oz + hd), new Vec3(ox + hw, oy - hh, oz + hd), new Vec3(ox - hw, oy - hh, oz + hd),
                (uvX + id) * uvScale, (uvY + id) * uvScale, iw * uvScale, ih * uvScale, 1.00f, boneRot, pivot, camRot, camCenter);
            DrawSkinQuad(new Vec3(ox + hw, oy + hh, oz - hd), new Vec3(ox - hw, oy + hh, oz - hd), new Vec3(ox - hw, oy - hh, oz - hd), new Vec3(ox + hw, oy - hh, oz - hd),
                (uvX + id + iw + id) * uvScale, (uvY + id) * uvScale, iw * uvScale, ih * uvScale, 0.82f, boneRot, pivot, camRot, camCenter);
            DrawSkinQuad(new Vec3(ox + hw, oy + hh, oz + hd), new Vec3(ox + hw, oy + hh, oz - hd), new Vec3(ox + hw, oy - hh, oz - hd), new Vec3(ox + hw, oy - hh, oz + hd),
                (uvX + id + iw) * uvScale, (uvY + id) * uvScale, id * uvScale, ih * uvScale, 0.90f, boneRot, pivot, camRot, camCenter);
            DrawSkinQuad(new Vec3(ox - hw, oy + hh, oz - hd), new Vec3(ox - hw, oy + hh, oz + hd), new Vec3(ox - hw, oy - hh, oz + hd), new Vec3(ox - hw, oy - hh, oz - hd),
                uvX * uvScale, (uvY + id) * uvScale, id * uvScale, ih * uvScale, 0.88f, boneRot, pivot, camRot, camCenter);
            DrawSkinQuad(new Vec3(ox - hw, oy + hh, oz - hd), new Vec3(ox + hw, oy + hh, oz - hd), new Vec3(ox + hw, oy + hh, oz + hd), new Vec3(ox - hw, oy + hh, oz + hd),
                (uvX + id) * uvScale, uvY * uvScale, iw * uvScale, id * uvScale, 1.05f, boneRot, pivot, camRot, camCenter);
            DrawSkinQuad(new Vec3(ox - hw, oy - hh, oz + hd), new Vec3(ox + hw, oy - hh, oz + hd), new Vec3(ox + hw, oy - hh, oz - hd), new Vec3(ox - hw, oy - hh, oz - hd),
                (uvX + id + iw) * uvScale, uvY * uvScale, iw * uvScale, id * uvScale, 0.72f, boneRot, pivot, camRot, camCenter);
        }

        private void DrawSkinQuad(Vec3 v0, Vec3 v1, Vec3 v2, Vec3 v3, int u0Px, int v0Px, int uwPx, int vhPx,
            float shade, Mat3 boneRot, Vec3 pivot, Mat3 camRot, Vec3 camCenter)
        {
            if (skinTex == null) return;
            Vec3 c0 = camRot.Transform((pivot + boneRot.Transform(v0)) - camCenter);
            Vec3 c1 = camRot.Transform((pivot + boneRot.Transform(v1)) - camCenter);
            Vec3 c2 = camRot.Transform((pivot + boneRot.Transform(v2)) - camCenter);
            Vec3 c3 = camRot.Transform((pivot + boneRot.Transform(v3)) - camCenter);
            Vec3 n = Vec3.Cross(c1 - c0, c2 - c0);
            if (n.X * (-c0.X) + n.Y * (-c0.Y) + n.Z * (frameCamDist - c0.Z) >= 0f) return;

            ProjVert p0 = Project(c0), p1 = Project(c1), p2 = Project(c2), p3 = Project(c3);
            RasterTriangle(p0, p1, p2, 0f, 0f, 1f, 0f, 1f, 1f, skinTex, u0Px, v0Px, uwPx, vhPx, shade);
            RasterTriangle(p0, p2, p3, 0f, 0f, 1f, 1f, 0f, 1f, skinTex, u0Px, v0Px, uwPx, vhPx, shade);
        }

        private ProjVert Project(Vec3 cp)
        {
            float zc = Math.Max(20f, frameCamDist - cp.Z);
            float invZ = 1f / zc;
            return new ProjVert
            {
                X = frameHalfW + cp.X * invZ * frameFov,
                Y = frameCenterY - cp.Y * invZ * frameFov,
                Z = cp.Z,
                InvZ = invZ
            };
        }

        private void RasterTriangle(ProjVert p0, ProjVert p1, ProjVert p2,
            float tu0, float tv0, float tu1, float tv1, float tu2, float tv2,
            Tex2D tex, int u0Px, int v0Px, int uwPx, int vhPx, float shade)
        {
            int minX = Math.Max(0, (int)Math.Floor(Math.Min(p0.X, Math.Min(p1.X, p2.X))));
            int maxX = Math.Min(ssW - 1, (int)Math.Ceiling(Math.Max(p0.X, Math.Max(p1.X, p2.X))));
            int minY = Math.Max(0, (int)Math.Floor(Math.Min(p0.Y, Math.Min(p1.Y, p2.Y))));
            int maxY = Math.Min(ssH - 1, (int)Math.Ceiling(Math.Max(p0.Y, Math.Max(p1.Y, p2.Y))));
            if (minX > maxX || minY > maxY) return;
            if (minY < frameMinY) frameMinY = minY;
            if (maxY > frameMaxY) frameMaxY = maxY;

            float denom = (p1.Y - p2.Y) * (p0.X - p2.X) + (p2.X - p1.X) * (p0.Y - p2.Y);
            if (Math.Abs(denom) < 1e-6f) return;
            float invDenom = 1f / denom;

            // 将纹理宽高提前合并到透视校正重心坐标系数中，减少内层循环乘法
            float p0u = tu0 * uwPx * p0.InvZ, p0v = tv0 * vhPx * p0.InvZ;
            float p1u = tu1 * uwPx * p1.InvZ, p1v = tv1 * vhPx * p1.InvZ;
            float p2u = tu2 * uwPx * p2.InvZ, p2v = tv2 * vhPx * p2.InvZ;
            byte[] tBgra = tex.Bgra;
            byte[] dstBgra = ssBgra;
            float[] zBuf = ssZBuf;
            int tw = tex.W, th = tex.H;
            int w = ssW;

            float sB = shade * curLightB;
            float sG = shade * curLightG;
            float sR = shade * curLightR;

            float dw0dx = (p1.Y - p2.Y) * invDenom;
            float dw0dy = (p2.X - p1.X) * invDenom;
            float dw1dx = (p2.Y - p0.Y) * invDenom;
            float dw1dy = (p0.X - p2.X) * invDenom;
            float dw2dx = -dw0dx - dw1dx;
            float dw2dy = -dw0dy - dw1dy;

            float dinvZdx = dw0dx * p0.InvZ + dw1dx * p1.InvZ + dw2dx * p2.InvZ;
            float duZdx = dw0dx * p0u + dw1dx * p1u + dw2dx * p2u;
            float dvZdx = dw0dx * p0v + dw1dx * p1v + dw2dx * p2v;

            float baseX = minX + 0.5f;
            float baseY = minY + 0.5f;
            float rowW0 = ((p1.Y - p2.Y) * (baseX - p2.X) + (p2.X - p1.X) * (baseY - p2.Y)) * invDenom;
            float rowW1 = ((p2.Y - p0.Y) * (baseX - p2.X) + (p0.X - p2.X) * (baseY - p2.Y)) * invDenom;
            float rowW2 = 1f - rowW0 - rowW1;
            int spanW = maxX - minX;

            const float eps = -1e-3f;
            for (int y = minY; y <= maxY; y++, rowW0 += dw0dy, rowW1 += dw1dy, rowW2 += dw2dy)
            {
                // 解析求 3 条边不等式 w_i + dw_idx * t >= eps 在 [0, spanW] 上的交集，直接跳过空白像素
                float tMin = 0f;
                float tMax = spanW;

                if (Math.Abs(dw0dx) > 1e-8f)
                {
                    float t = (eps - rowW0) / dw0dx;
                    if (dw0dx > 0f) { if (t > tMin) tMin = t; }
                    else { if (t < tMax) tMax = t; }
                }
                else if (rowW0 < eps) continue;

                if (Math.Abs(dw1dx) > 1e-8f)
                {
                    float t = (eps - rowW1) / dw1dx;
                    if (dw1dx > 0f) { if (t > tMin) tMin = t; }
                    else { if (t < tMax) tMax = t; }
                }
                else if (rowW1 < eps) continue;

                if (Math.Abs(dw2dx) > 1e-8f)
                {
                    float t = (eps - rowW2) / dw2dx;
                    if (dw2dx > 0f) { if (t > tMin) tMin = t; }
                    else { if (t < tMax) tMax = t; }
                }
                else if (rowW2 < eps) continue;

                if (tMin > tMax) continue;

                int xStartOff = (int)Math.Floor(tMin);
                if (xStartOff < 0) xStartOff = 0;
                int xEndOff = (int)Math.Ceiling(tMax);
                if (xEndOff > spanW) xEndOff = spanW;
                if (xStartOff > xEndOff) continue;

                int xStart = minX + xStartOff;
                int xEnd = minX + xEndOff;

                float w0 = rowW0 + dw0dx * xStartOff;
                float w1 = rowW1 + dw1dx * xStartOff;
                float w2 = rowW2 + dw2dx * xStartOff;
                float invZ = w0 * p0.InvZ + w1 * p1.InvZ + w2 * p2.InvZ;
                float uZ = w0 * p0u + w1 * p1u + w2 * p2u;
                float vZ = w0 * p0v + w1 * p1v + w2 * p2v;
                int idx = y * w + xStart;

                for (int x = xStart; x <= xEnd; x++, idx++, w0 += dw0dx, w1 += dw1dx, w2 += dw2dx, invZ += dinvZdx, uZ += duZdx, vZ += dvZdx)
                {
                    if (w0 < eps || w1 < eps || w2 < eps) continue;
                    if (invZ <= 1e-9f || invZ <= zBuf[idx]) continue;

                    float zRecip = 1f / invZ;
                    int tx = u0Px + (int)(uZ * zRecip);
                    int ty = v0Px + (int)(vZ * zRecip);
                    if (tx < 0) tx = 0; else if (tx >= tw) tx = tw - 1;
                    if (ty < 0) ty = 0; else if (ty >= th) ty = th - 1;

                    int sIdx = (ty * tw + tx) * 4;
                    byte srcA = tBgra[sIdx + 3];
                    if (srcA <= 20) continue;

                    int dIdx = idx * 4;
                    if (srcA >= 245 || dstBgra[dIdx + 3] == 0)
                    {
                        zBuf[idx] = invZ;
                        dstBgra[dIdx] = ClampByte(tBgra[sIdx] * sB);
                        dstBgra[dIdx + 1] = ClampByte(tBgra[sIdx + 1] * sG);
                        dstBgra[dIdx + 2] = ClampByte(tBgra[sIdx + 2] * sR);
                        dstBgra[dIdx + 3] = srcA;
                    }
                    else
                    {
                        // 半透明像素（染色玻璃/冰等）Alpha 混合
                        float a = srcA / 255f;
                        float invA = 1f - a;
                        dstBgra[dIdx] = ClampByte(tBgra[sIdx] * sB * a + dstBgra[dIdx] * invA);
                        dstBgra[dIdx + 1] = ClampByte(tBgra[sIdx + 1] * sG * a + dstBgra[dIdx + 1] * invA);
                        dstBgra[dIdx + 2] = ClampByte(tBgra[sIdx + 2] * sR * a + dstBgra[dIdx + 2] * invA);
                        dstBgra[dIdx + 3] = 255;
                    }
                }
            }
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
            catch { return null; }
        }

        private static Tex2D LoadTextureFile(string path)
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

                var formatted = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
                int w = formatted.PixelWidth, h = formatted.PixelHeight;
                // 原版动态贴图（如 sea_lantern 16x80）垂直拼帧，自动裁剪首帧正方形
                int cropH = (h > w && w >= 8 && (h % w == 0)) ? w : h;
                byte[] pixels = new byte[w * cropH * 4];
                formatted.CopyPixels(new Int32Rect(0, 0, w, cropH), pixels, w * 4, 0);
                return new Tex2D { Bgra = pixels, W = w, H = cropH };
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
