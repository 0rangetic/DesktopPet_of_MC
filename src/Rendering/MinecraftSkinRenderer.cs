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
    internal sealed partial class MinecraftSkinRenderer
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

    }
}
