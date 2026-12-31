using System;
using System.Collections.Generic;
using HarmonyLib;
using System.Reflection;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Tilemaps;

namespace TheMountaineer;

internal static class SkySystem
{
    internal static float CycleTime { get; private set; } = 180f;
    internal static float TimeSpeed { get; private set; } = 1f;
    internal static float RainTime { get; private set; } = 4f;
    internal static float AnimTime { get; private set; }
    internal static float CloudWindX { get; private set; }
    internal static float CloudWindY { get; private set; }
    internal static float RainScroll { get; private set; }
    internal static int RiftSeed { get; private set; } = 42;
    internal static int WeatherSeed { get; private set; }
    internal static float EffectiveTimeSpeed => TogetherBridge.IsRunning ? 1f : TimeSpeed;
    internal static float? RainNoiseOverride { get; private set; }
    internal static float? EffectiveRainNoiseOverride => TogetherBridge.IsRunning ? null : RainNoiseOverride;
    internal static bool HasHostSync { get; private set; }
    internal static int HostSyncCount { get; private set; }
    internal static SkyEnvironment LastEnv { get; set; } = SkyRules.Evaluate(0, 0.08f, 180f, 4f);
    internal static SkyEnvironment Evaluate(WorldGeneration world, float height) => SkyRules.Evaluate(world.biomeDepth, height,
        CycleTime, RainTime, animTime: AnimTime, weatherSeed: WeatherSeed, rainNoiseOverride: EffectiveRainNoiseOverride,
        peak: PeakRoute.IsPeakWorld(world), rainy: world.forceRain && Mode.Active);
    internal static string NativeStateText => controller != null ? controller.NativeStateText : StoryText.Get("init");
    internal static bool CanPlayFilm => controller != null && controller.Native != null && controller.Native.Status() > 0;
    internal static string SyncStatusText =>
        !TogetherBridge.IsRunning ? StoryText.Get("solo") :
        !TogetherBridge.SkySyncReady ? StoryText.Get("notReady") :
        TogetherBridge.IsServer ? StoryText.Format("host", TogetherBridge.OtherClientCount) :
        HasHostSync ? StoryText.Format("client", HostSyncCount) : StoryText.Get("wait");

    private static SkyController? controller;
    private static ushort[,]? seededBlocks;
    private static int seededDepth = -1;
    private static bool weatherSeedInitialized;
    private static bool pendingNewRun;
    private static ushort[,]? wallholeCleanedBlocks;
    private static int wallholeCleanedDepth = -1;
    private static readonly object[] getRtIdArgs = new object[3];

    internal static void UploadPeakWall() => controller?.Native?.UploadPeakWall(PeakWorld.WallThresholds);

    internal static bool SetCycleTime(float seconds)
    {
        if (TogetherBridge.IsRunning) return false;
        CycleTime = SkyRules.WrapCycle(seconds);
        return true;
    }

    internal static bool SetTimeSpeed(float speed)
    {
        if (TogetherBridge.IsRunning) return false;
        TimeSpeed = SkyRules.Clamp(speed, 0f, 1000f);
        return true;
    }

    internal static bool SetRainNoiseOverride(float? value)
    {
        if (TogetherBridge.IsRunning) return false;
        RainNoiseOverride = value.HasValue ? SkyRules.Clamp(value.Value, 0f, 1f) : null;
        return true;
    }

    internal static void NotifyMainMenu()
    {
        pendingNewRun = true;
        weatherSeedInitialized = false;
        seededBlocks = null;
        seededDepth = -1;
        wallholeCleanedBlocks = null;
        wallholeCleanedDepth = -1;
        HasHostSync = false;
        HostSyncCount = 0;
        PostProcessSystem.PruneDestroyedEntries();
        controller?.ResetAudio();
    }

    internal static void ResetMultiplayerSyncIfOffline()
    {
        if (!TogetherBridge.IsRunning && (HasHostSync || HostSyncCount != 0))
        {
            HasHostSync = false;
            HostSyncCount = 0;
        }
    }

    internal static void ApplyHostSync(int biomeDepth, int riftSeed, int weatherSeed, float cycleTime, float rainTime, float animTime, float cloudWindX, float cloudWindY, float rainScroll)
    {
        if (float.IsNaN(cycleTime) || float.IsInfinity(cycleTime) ||
            float.IsNaN(rainTime) || float.IsInfinity(rainTime) ||
            float.IsNaN(animTime) || float.IsInfinity(animTime) ||
            float.IsNaN(cloudWindX) || float.IsInfinity(cloudWindX) ||
            float.IsNaN(cloudWindY) || float.IsInfinity(cloudWindY) ||
            float.IsNaN(rainScroll) || float.IsInfinity(rainScroll))
            return;

        if (riftSeed > 0 && WorldGeneration.world != null && WorldGeneration.world.biomeDepth == biomeDepth)
            RiftSeed = riftSeed;
        WeatherSeed = weatherSeed;
        weatherSeedInitialized = true;
        pendingNewRun = false;
        float wrappedCycle = SkyRules.WrapCycle(cycleTime);
        float wrappedRain = SkyRules.WrapPositive(rainTime, 4096f);
        float dCycle = SkyRules.WrapDelta(wrappedCycle, CycleTime, SkyRules.CycleDurationSeconds);
        float dRain = SkyRules.WrapDelta(wrappedRain, RainTime, 4096f);
        float dAnim = animTime - AnimTime;

        if (!HasHostSync || Math.Abs(dCycle) > 0.35f || Math.Abs(dAnim) > 0.35f || Math.Abs(dRain) > 0.05f)
        {
            CycleTime = wrappedCycle;
            RainTime = wrappedRain;
            AnimTime = animTime;
            CloudWindX = cloudWindX;
            CloudWindY = cloudWindY;
            RainScroll = rainScroll;
        }
        else
        {
            const float k = 0.35f;
            CycleTime = SkyRules.WrapCycle(CycleTime + dCycle * k);
            RainTime = SkyRules.WrapPositive(RainTime + dRain * k, 4096f);
            AnimTime += dAnim * k;
            CloudWindX = SkyRules.Lerp(CloudWindX, cloudWindX, k);
            CloudWindY = SkyRules.Lerp(CloudWindY, cloudWindY, k);
            RainScroll = SkyRules.Lerp(RainScroll, rainScroll, k);
        }

        HasHostSync = true;
        HostSyncCount++;
    }

    internal static void SetHostStateForTest(int weatherSeed, float cycleTime, float rainTime, float animTime)
    {
        WeatherSeed = weatherSeed;
        weatherSeedInitialized = true;
        pendingNewRun = false;
        CycleTime = SkyRules.WrapCycle(cycleTime);
        RainTime = SkyRules.WrapPositive(rainTime, 4096f);
        AnimTime = animTime;
    }

    internal static void Initialize(Transform pluginRoot)
    {
        if (controller != null) return;
        var go = new GameObject("TheMountaineer_SkyController");
        go.transform.SetParent(pluginRoot, false);
        controller = go.AddComponent<SkyController>();
    }

    internal static void Shutdown()
    {
        if (controller != null)
        {
            UnityEngine.Object.Destroy(controller.gameObject);
            controller = null;
        }
    }

    internal static bool IsSkyActive(out WorldGeneration world)
    {
        world = WorldGeneration.world;
        return world != null && !world.generatingWorld && world.worldExists && world.renderChunks != null && Mode.Active;
    }

    internal static void SuppressVanillaWallholesForWorld(WorldGeneration world)
    {
        if (!Mode.Active) return;
        ushort[,] blocks = WorldSetup.Blocks(world);
        if (ReferenceEquals(blocks, wallholeCleanedBlocks) && wallholeCleanedDepth == world.biomeDepth)
            return;
        wallholeCleanedBlocks = blocks;
        wallholeCleanedDepth = world.biomeDepth;
        SuppressVanillaWallholes();
    }
    internal static void SuppressVanillaWallholes()
    {
        if (!Mode.Active) return;
        var sprites = UnityEngine.Object.FindObjectsByType<SpriteRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (var sr in sprites)
        {
            if (sr == null || sr.sprite == null) continue;
            if (!string.Equals(sr.sprite.name, "wallholes", StringComparison.OrdinalIgnoreCase)) continue;
            sr.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(sr.gameObject);
        }
    }

    internal static void RefreshSeed(WorldGeneration world)
    {
        ushort[,] blocks = WorldSetup.Blocks(world);
        if (ReferenceEquals(blocks, seededBlocks) && seededDepth == world.biomeDepth && weatherSeedInitialized && !pendingNewRun)
            return;
        seededBlocks = blocks;
        seededDepth = world.biomeDepth;
        unchecked
        {
            bool shared = TogetherBridge.TrySkySeed(out uint mapHash);
            if (!shared && blocks != null)
            {
                int w = blocks.GetLength(0);
                int ht = blocks.GetLength(1);
                mapHash = (mapHash ^ (uint)w) * 16777619u;
                mapHash = (mapHash ^ (uint)ht) * 16777619u;
                if (w > 0 && ht > 0)
                {
                    int stepX = Math.Max(1, w / 16);
                    int stepY = Math.Max(1, ht / 16);
                    for (int x = stepX / 2; x < w; x += stepX)
                        for (int y = stepY / 2; y < ht; y += stepY)
                            mapHash = (mapHash ^ blocks[x, y]) * 16777619u;
                }
            }
            uint layerHash = mapHash ^ (uint)(world.biomeDepth * 2654435761u);
            RiftSeed = (int)(layerHash % 997u) + 1;

            if (!weatherSeedInitialized || pendingNewRun)
            {
                int derivedWeatherSeed = (int)(mapHash & 0x7fffffffu);
                if (derivedWeatherSeed == 0) derivedWeatherSeed = 1;
                if (!TogetherBridge.IsClient || !HasHostSync)
                {
                    WeatherSeed = derivedWeatherSeed;
                    if (pendingNewRun)
                    {
                        CycleTime = 180f;
                        RainTime = 4f;
                        AnimTime = 0f;
                        CloudWindX = 0f;
                        CloudWindY = 0f;
                        RainScroll = 0f;
                    }
                }
                weatherSeedInitialized = true;
                pendingNewRun = false;
            }
        }
    }

    internal static void AdvanceTime(float dt, SkyEnvironment env)
    {
        float scaledDt = dt * EffectiveTimeSpeed;
        CycleTime = SkyRules.WrapCycle(CycleTime + scaledDt);
        AnimTime += scaledDt;
        RainTime = SkyRules.WrapPositive(RainTime + scaledDt * SkyRules.RainTimeRate, 4096f);
        float windDt = scaledDt / 3f;
        CloudWindX += windDt * (0.045f + env.Rain * 0.04f + env.Storm * 0.065f);
        CloudWindY += windDt * (0.016f + env.Storm * 0.018f);
        RainScroll += scaledDt * (1.0f + env.Storm * 0.55f);
    }


    private static readonly Type LayerBatch = AccessTools.TypeByName("UnityEngine.Rendering.Universal.LayerBatch");
    private static readonly FieldInfo LightStats = AccessTools.Field(LayerBatch, "lightStats") ?? throw new MissingFieldException(LayerBatch.FullName, "lightStats");
    private static readonly MethodInfo GetRtId = PatchSet.Method(LayerBatch, "GetRTId");
    private static readonly FieldInfo TotalLights = StatsField("totalLights");
    private static readonly FieldInfo BlendStylesUsed = StatsField("blendStylesUsed");
    private static readonly FieldInfo BlendStylesWithLights = StatsField("blendStylesWithLights");
    private static readonly MethodInfo RendererData = AccessTools.PropertyGetter(AccessTools.TypeByName("UnityEngine.Rendering.Universal.IRenderPass2D"), "rendererData")
        ?? throw new MissingMemberException("IRenderPass2D.rendererData");
    private static readonly MethodInfo HdrScale = AccessTools.PropertyGetter(RendererData.ReturnType, "hdrEmulationScale")
        ?? throw new MissingMemberException("Renderer2DData.hdrEmulationScale");

    private static FieldInfo StatsField(string name) =>
        AccessTools.Field(LightStats.FieldType, name) ?? throw new MissingFieldException(LightStats.FieldType.FullName, name);

    internal static bool ShouldInjectRiftLight(CameraData camData, out SkyNative? native)
    {
        native = controller != null ? controller.Native : null;
        if (SummitFilm.InFlight || native == null || !IsSkyActive(out _)) return false;
        if (camData.cameraType != CameraType.Game || camData.renderType != CameraRenderType.Base ||
            !camData.isDefaultViewport || camData.camera == null || !camData.camera.CompareTag("MainCamera") || !camData.camera.orthographic)
            return false;
        var env = LastEnv;
        return env.RiftLightStrength > 0.0005f || env.RiftAmbientStrength > 0.0005f ||
               env.LightningRiftStrength > 0.0005f || env.LightningAmbientStrength > 0.0005f;
    }

    internal static void BeforeRenderLights(object[] __args)
    {
        var renderingData = (RenderingData)__args[1];
        if (!ShouldInjectRiftLight(renderingData.cameraData, out _)) return;
        var batch = __args[4];
        var stats = LightStats.GetValue(batch);
        if ((int)TotalLights.GetValue(stats) < 1) TotalLights.SetValue(stats, 1);
        BlendStylesUsed.SetValue(stats, (uint)BlendStylesUsed.GetValue(stats) | 1u);
        BlendStylesWithLights.SetValue(stats, (uint)BlendStylesWithLights.GetValue(stats) | 1u);
        LightStats.SetValue(batch, stats);
    }

    internal static void AfterRenderLights(object[] __args)
    {
        var renderingData = (RenderingData)__args[1];
        if (!ShouldInjectRiftLight(renderingData.cameraData, out var native)) return;
        var cmd = (CommandBuffer)__args[2];
        var rtDesc = (RenderTextureDescriptor)__args[5];
        var rendererData = RendererData.Invoke(__args[0], null);
        float hdrScale = Math.Max(0.01f, (float)HdrScale.Invoke(rendererData, null));

        getRtIdArgs[0] = cmd;
        getRtIdArgs[1] = rtDesc;
        getRtIdArgs[2] = 0;
        var rTId = (RenderTargetIdentifier)GetRtId.Invoke(__args[4], getRtIdArgs);
        bool flipped = renderingData.cameraData.IsCameraProjectionMatrixFlipped();
        var env = LastEnv;
        var frame = new SkyNative.RiftLightFrame
        {
            R = env.RiftLightR,
            G = env.RiftLightG,
            B = env.RiftLightB,
            RiftStrength = env.RiftLightStrength,
            AmbientStrength = env.RiftAmbientStrength,
            InvHdrScale = 1f / hdrScale,
            Flipped = flipped ? 1 : 0,
            DebugMode = 0f,
            LightningRiftStrength = env.LightningRiftStrength,
            LightningAmbientStrength = env.LightningAmbientStrength
        };
        IntPtr packet = native!.PrepareRiftLight(ref frame);
        if (packet == IntPtr.Zero) return;

        cmd.SetRenderTarget(rTId, RenderBufferLoadAction.Load, RenderBufferStoreAction.Store, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
        cmd.SetViewport(new Rect(0, 0, rtDesc.width, rtDesc.height));
        cmd.IssuePluginEventAndData(native!.RiftLightEvent, 0, packet);
    }
}

internal sealed class SkyRendererFeature : ScriptableRendererFeature
{
    internal SkyController? Owner;
    public override void Create() { }
    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData data) => Owner?.AddPasses(renderer, ref data);
}

internal sealed class SkyController : MonoBehaviour
{
    private readonly HashSet<List<ScriptableRendererFeature>> attached = new();
    private SkyNative? native;
    internal SkyNative? Native => native;
    private SkyRendererFeature? feature;
    private SkyPrePass? skyPass;
    private SunShaftPostPass? sunPass;
    private EmpPostPass? empPass;
    private FieldInfo? rendererFeaturesField;
    private ScriptableRenderer? lastRenderer;
    private GameObject? quadGo;
    private Mesh? quadMesh;
    private Material? quadMaterial;
    private MeshRenderer? quadRenderer;
    private AudioSource? windAudio;
    private ThunderAudioPlayer? thunderAudio;
    private int lastNativeStatus;
    private string? initError;
    private double lastBroadcastTime = -10.0;
    private int lastBroadcastClients = -1;
    private int lastBroadcastDepth = -1;

    internal string NativeStateText =>
        initError != null ? StoryText.Format("failed", initError) :
        native == null ? StoryText.Get("disabled") :
        lastNativeStatus > 0 ? StoryText.Format("ok", lastNativeStatus) :
        lastNativeStatus < 0 ? StoryText.Format("error", lastNativeStatus) : StoryText.Get("ready");

    private void Awake()
    {
        if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11)
        {
            Plugin.Log.LogWarning($"登山者天空：当前图形 API 为 {SystemInfo.graphicsDeviceType}，仅支持 Direct3D11。");
            return;
        }
        CreateThunderAudio();
        try
        {
            native = new SkyNative();
            native.UploadPeakWall(PeakWorld.WallThresholds);
            rendererFeaturesField = typeof(ScriptableRenderer).GetField("m_RendererFeatures", BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new MissingFieldException("ScriptableRenderer.m_RendererFeatures");
            skyPass = new SkyPrePass(this, native);
            sunPass = new SunShaftPostPass(native);
            empPass = new EmpPostPass(native);
            feature = ScriptableObject.CreateInstance<SkyRendererFeature>();
            feature.hideFlags = HideFlags.DontSave;
            feature.Owner = this;
            CreateDisplayQuad();
            CreateWindAudio();
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
            Plugin.Log.LogInfo("登山者天空：D3D11 原生天空、算法混合裂隙与太阳辉光通道已就绪。");
        }
        catch (Exception ex)
        {
            initError = ex.Message;
            CleanupResources();
            Plugin.Log.LogError($"登山者天空初始化失败：{ex}");
        }
    }

    private void CreateDisplayQuad()
    {
        var shader = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
        if (shader == null || !shader.isSupported)
            throw new InvalidOperationException("Universal Render Pipeline/2D/Sprite-Unlit-Default shader unavailable.");

        quadMesh = new Mesh { name = "TheMountaineer_SkyQuadMesh", hideFlags = HideFlags.DontSave };
        quadMesh.vertices = new[]
        {
            new Vector3(-0.5f, -0.5f, 0f),
            new Vector3( 0.5f, -0.5f, 0f),
            new Vector3( 0.5f,  0.5f, 0f),
            new Vector3(-0.5f,  0.5f, 0f)
        };
        quadMesh.uv = new[]
        {
            new Vector2(0f, 1f),
            new Vector2(1f, 1f),
            new Vector2(1f, 0f),
            new Vector2(0f, 0f)
        };
        quadMesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
        quadMesh.RecalculateBounds();

        quadMaterial = CoreUtils.CreateEngineMaterial(shader);
        quadMaterial.hideFlags = HideFlags.DontSave;
        quadMaterial.color = Color.white;

        quadGo = new GameObject("TheMountaineer_SkyQuad");
        quadGo.transform.SetParent(transform, false);
        quadGo.layer = 0;
        var mf = quadGo.AddComponent<MeshFilter>();
        mf.sharedMesh = quadMesh;
        quadRenderer = quadGo.AddComponent<MeshRenderer>();
        quadRenderer.sharedMaterial = quadMaterial;
        quadRenderer.sortingOrder = -9000;
        quadRenderer.shadowCastingMode = ShadowCastingMode.Off;
        quadRenderer.receiveShadows = false;
        quadGo.SetActive(false);
    }

    private void CreateWindAudio()
    {
        windAudio = gameObject.AddComponent<AudioSource>();
        windAudio.clip = Resources.Load<GameObject>("Special/wallholes").GetComponent<AudioSource>().clip;
        windAudio.loop = true;
        windAudio.spatialBlend = 0f;
        windAudio.playOnAwake = false;
        windAudio.volume = 0f;
    }

    private void CreateThunderAudio()
    {
        thunderAudio = gameObject.AddComponent<ThunderAudioPlayer>();
        thunderAudio.Initialize();
    }

    internal void ResetAudio()
    {
        thunderAudio?.Reset();
        PeakWorld.Shockwave?.Reset();
    }

    private void Update()
    {
        SkySystem.ResetMultiplayerSyncIfOffline();
        if (native != null)
        {
            int st = native.Status();
            if (st != lastNativeStatus && st != 0)
            {
                if (st < 0) Plugin.Log.LogWarning($"登山者天空 D3D11 状态异常：HRESULT 0x{st:X8}; {native.Diagnostics}");
                else if (lastNativeStatus == 0) Plugin.Log.LogInfo("登山者天空 D3D11 首帧渲染成功。");
                lastNativeStatus = st;
            }
        }

        if (PreRunScript.instance != null)
        {
            SkySystem.NotifyMainMenu();
            lastBroadcastClients = -1;
            lastBroadcastDepth = -1;
            SetInactive();
            return;
        }

        if (!SkySystem.IsSkyActive(out var world))
        {
            SetInactive();
            return;
        }

        SkySystem.RefreshSeed(world);
        SkySystem.SuppressVanillaWallholesForWorld(world);
        var cam = Camera.main;
        float layerHeight = cam != null && cam.orthographic
            ? Mathf.Clamp01((cam.transform.position.y + world.halfHeight) / Mathf.Max(1f, world.height))
            : 0.5f;

        var env = SkySystem.Evaluate(world, layerHeight);
        SkySystem.AdvanceTime(Time.deltaTime, env);
        env = SkySystem.Evaluate(world, layerHeight);
        SkySystem.LastEnv = env;

        if (TogetherBridge.IsServer && TogetherBridge.SkySyncReady)
        {
            int clients = TogetherBridge.OtherClientCount;
            double now = Time.realtimeSinceStartupAsDouble;
            if (clients > 0 && (clients != lastBroadcastClients || world.biomeDepth != lastBroadcastDepth || now - lastBroadcastTime >= 0.75))
            {
                if (TogetherBridge.BroadcastSkyState(world.biomeDepth, SkySystem.RiftSeed, SkySystem.WeatherSeed, SkySystem.CycleTime, SkySystem.RainTime, SkySystem.AnimTime, SkySystem.CloudWindX, SkySystem.CloudWindY, SkySystem.RainScroll))
                {
                    lastBroadcastTime = now;
                    lastBroadcastClients = clients;
                    lastBroadcastDepth = world.biomeDepth;
                }
            }
            else if (clients == 0)
            {
                lastBroadcastClients = 0;
            }
        }

        if (native == null || cam == null || !cam.orthographic)
        {
            SetInactive();
            return;
        }

        thunderAudio?.Tick(env, SkySystem.WeatherSeed, SkySystem.AnimTime, world.soundMixerGroup);
        UpdateWindAudio(env);
    }

    private void LateUpdate()
    {
        if (native == null) return;
        if (!SkySystem.IsSkyActive(out var world))
        {
            SetInactive();
            return;
        }
        var cam = Camera.main;
        if (cam == null || !cam.orthographic)
        {
            SetInactive();
            return;
        }
        if (!SummitFilm.InFlight && PeakRoute.IsPeakWorld(world) && PeakEmp.ClockReady && PlayerCamera.main &&
            PlayerCamera.main.body is { } body && body && PeakWorld.Backwall is { } wall)
            PeakWorld.Shockwave?.Tick(world, body, wall);
        else PeakWorld.Shockwave?.Reset();
        PositionQuadForCamera(cam);
        if (lastRenderer == null) AttachToCamera(cam);
    }

    private void SetInactive()
    {
        thunderAudio?.Suspend();
        PeakWorld.Shockwave?.Reset();

        if (quadGo != null && quadGo.activeSelf) quadGo.SetActive(false);
        if (windAudio != null && windAudio.isPlaying)
        {
            windAudio.volume = 0f;
            windAudio.Stop();
        }
    }

    private void UpdateWindAudio(SkyEnvironment env)
    {
        if (windAudio == null) return;
        if (env.IsSpace || env.AtmDensity <= 0.01f)
        {
            if (windAudio.isPlaying)
            {
                windAudio.volume = Mathf.MoveTowards(windAudio.volume, 0f, Time.unscaledDeltaTime * 0.6f);
                if (windAudio.volume <= 0.001f) windAudio.Stop();
            }
            return;
        }
        float targetVol = (0.055f + env.Rain * 0.08f + env.Storm * 0.045f) * env.AtmDensity;
        if (!windAudio.isPlaying) windAudio.Play();
        windAudio.volume = Mathf.MoveTowards(windAudio.volume, targetVol, Time.unscaledDeltaTime * 0.25f);
        windAudio.pitch = BulletTimeAudio.Factor * Mathf.Lerp(0.95f, 1.18f, Mathf.Clamp01(env.Rain + env.Storm * 0.25f));
    }

    internal void PositionQuadForCamera(Camera camera)
    {
        if (quadGo == null || quadMaterial == null) return;
        float viewH = camera.orthographicSize * 2f;
        float viewW = viewH * camera.aspect;
        var pos = camera.transform.position;
        quadGo.transform.position = new Vector3(pos.x, pos.y, 0f);
        quadGo.transform.localScale = new Vector3(viewW, viewH, 1f);
        if (!quadGo.activeSelf) quadGo.SetActive(true);
    }

    internal void SetQuadTexture(Texture? tex)
    {
        if (quadMaterial != null && quadMaterial.mainTexture != tex)
            quadMaterial.mainTexture = tex;
    }

    private void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
    {
        if (!IsEligibleCamera(camera)) return;
        PositionQuadForCamera(camera);
        AttachToCamera(camera);
    }

    private bool IsEligibleCamera(Camera camera) =>
        native != null && feature != null && SkySystem.IsSkyActive(out _) &&
        camera.cameraType == CameraType.Game && camera.orthographic && camera.CompareTag("MainCamera");

    private void AttachToCamera(Camera camera)
    {
        if (feature == null || rendererFeaturesField == null) return;
        if (!camera.TryGetComponent<UniversalAdditionalCameraData>(out var cameraData)) return;
        var renderer = cameraData.scriptableRenderer;
        if (renderer == null || ReferenceEquals(renderer, lastRenderer) || renderer.GetType().Name != "Renderer2D") return;
        if (rendererFeaturesField.GetValue(renderer) is List<ScriptableRendererFeature> features)
        {
            if (attached.Add(features)) features.Add(feature);
            lastRenderer = renderer;
        }
    }

    internal void AddPasses(ScriptableRenderer renderer, ref RenderingData data)
    {
        if (native == null || skyPass == null || sunPass == null) return;
        var camData = data.cameraData;
        if (camData.cameraType != CameraType.Game || camData.renderType != CameraRenderType.Base ||
            !camData.isDefaultViewport || !camData.camera.CompareTag("MainCamera") || !camData.camera.orthographic)
            return;
        if (EndingRoom.Active) data.cameraData.postProcessEnabled = false;
        if (!SkySystem.IsSkyActive(out var world))
        {
            SetInactive();
            return;
        }
        if (SummitFilm.InFlight && empPass != null)
        {
            var flight = new SkyNative.EmpFrame();
            data.cameraData.postProcessEnabled = false;
            data.cameraData.antialiasing = AntialiasingMode.None;
            SummitFilm.Prepare(ref flight, camData.camera);
            empPass.SetFrame(world, flight);
            renderer.EnqueuePass(empPass);
            return;
        }
        PositionQuadForCamera(camData.camera);
        skyPass.SetWorld(world);
        sunPass.SetWorld(world);
        renderer.EnqueuePass(skyPass);
        if (SkySystem.LastEnv.EffSunStrength > 0.001f)
            renderer.EnqueuePass(sunPass);
        float dslBlur = DslSequence.Blur(world);
        bool peak = PeakRoute.IsPeakWorld(world);
        if (empPass != null && (peak || dslBlur > 0f || DslBulletTime.VisualAmount > 0.0001f))
        {
            var pressure = peak ? PeakEmp.Pressure(world) : default;
            pressure.BlurOnly = dslBlur;
            pressure.BulletTimeAmount = DslBulletTime.VisualAmount;
            pressure.BulletTimePhase = DslBulletTime.VisualPhase;
            var camera = camData.camera;
            var pos = camera.transform.position;
            float surfaceStrength = peak && PeakEmp.SurfaceActive
                ? PeakEmp.StrengthAt((pos.y + world.halfHeight) * FlowRules.MetresPerUnit) : 0f;
            if (peak && SummitFilm.Active) SummitFilm.Prepare(ref pressure, camera);
            if (pressure.WarpActive > 0f || pressure.Strength > 0f || pressure.Buildup > 0f || surfaceStrength > 0.001f || dslBlur > 0f || DslBulletTime.VisualAmount > 0.0001f)
            {
                pressure.Time = SkySystem.AnimTime;
                pressure.SurfaceStrength = surfaceStrength;
                pressure.SurfacePhase = PeakEmp.Phase;
                empPass.SetFrame(world, pressure);
                renderer.EnqueuePass(empPass);
            }
        }
    }

    private void OnDestroy()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
        CleanupResources();
    }

    private void CleanupResources()
    {
        if (feature != null)
        {
            foreach (var features in attached) features.Remove(feature);
            attached.Clear();
            Destroy(feature);
            feature = null;
        }
        skyPass?.Dispose();
        skyPass = null;
        sunPass?.Dispose();
        sunPass = null;
        empPass?.Dispose();
        empPass = null;
        if (thunderAudio != null) { Destroy(thunderAudio); thunderAudio = null; }
        if (quadGo != null) { Destroy(quadGo); quadGo = null; }
        if (quadMesh != null) { Destroy(quadMesh); quadMesh = null; }
        if (quadMaterial != null) { CoreUtils.Destroy(quadMaterial); quadMaterial = null; }
        lastRenderer = null;
        native = null;
    }
}

internal sealed class EmpPostPass : ScriptableRenderPass, IDisposable
{
    private readonly SkyNative native;
    private readonly TerrainMask terrain = new();
    private WorldGeneration? world;
    private RTHandle? scene, terrainMask;
    private IntPtr scenePtr, terrainPtr;
    private RenderTexture? lastTarget;
    private IntPtr targetPtr;
    private SkyNative.EmpFrame frame;

    internal EmpPostPass(SkyNative native)
    {
        this.native = native;
        renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing - 1;
        ConfigureInput(ScriptableRenderPassInput.Color);
    }

    internal void SetFrame(WorldGeneration world, SkyNative.EmpFrame frame)
    {
        this.world = world;
        this.frame = frame;
    }

    public override void Execute(ScriptableRenderContext context, ref RenderingData data)
    {
        var target = data.cameraData.renderer.cameraColorTargetHandle;
        if (target?.rt == null) return;
        var desc = target.rt.descriptor;
        if (desc.msaaSamples != 1 || desc.dimension != TextureDimension.Tex2D || desc.useDynamicScale) return;
        desc.depthStencilFormat = GraphicsFormat.None;
        desc.depthBufferBits = 0;
        if (RenderingUtils.ReAllocateIfNeeded(ref scene, desc, FilterMode.Bilinear, TextureWrapMode.Clamp, name: "_TheMountaineerEmpScene"))
            scenePtr = scene!.rt.GetNativeTexturePtr();
        if (lastTarget != target.rt)
        {
            lastTarget = target.rt;
            targetPtr = lastTarget.GetNativeTexturePtr();
        }
        var camera = data.cameraData.camera;
        bool drawGround = frame.SurfaceStrength > 0.001f && world != null && terrain.Collect(world, camera, new Rect(0f, 0f, 1f, 1f));
        if (drawGround)
        {
            var maskDesc = new RenderTextureDescriptor(desc.width, desc.height, GraphicsFormat.R8G8B8A8_UNorm, 0);
            if (RenderingUtils.ReAllocateIfNeeded(ref terrainMask, maskDesc, FilterMode.Point, TextureWrapMode.Clamp, name: "_TheMountaineerEmpTerrain"))
                terrainPtr = terrainMask!.rt.GetNativeTexturePtr();
        }
        if (drawGround || (frame.WarpActive > 0f && !SummitFilm.InFlight))
        {
            var pos = camera.transform.position;
            frame.CamX = pos.x;
            frame.CamY = pos.y;
            frame.ViewH = 2f * camera.orthographicSize;
            frame.ViewW = frame.ViewH * desc.width / desc.height;
        }
        frame.YSign = data.cameraData.IsCameraProjectionMatrixFlipped() ? 1f : -1f;
        if (frame.WarpActive > 0f)
            frame.PixelPerfect = camera.TryGetComponent<UnityEngine.Experimental.Rendering.Universal.PixelPerfectCamera>(out var pixels)
                && pixels.isActiveAndEnabled ? 1f : 0f;
        if (frame.WarpActive <= 0f && !drawGround && frame.Strength <= 0f && frame.Buildup <= 0f && frame.BlurOnly <= 0f && frame.BulletTimeAmount <= 0.0001f) return;

        IntPtr packet = native.PrepareEmp(scenePtr, targetPtr, drawGround ? terrainPtr : IntPtr.Zero, ref frame);
        if (packet == IntPtr.Zero) return;

        var cb = CommandBufferPool.Get("TheMountaineer EMP");
        try
        {
            if (drawGround)
            {
                terrain.Draw(cb, terrainMask!, desc.width, desc.height);
                cb.SetRenderTarget(target.nameID, RenderBufferLoadAction.Load, RenderBufferStoreAction.Store);
            }
            if (frame.WarpActive == 0f || frame.WarpTime < SummitFilm.Launch)
                cb.CopyTexture(target.nameID, scene!.nameID);
            cb.IssuePluginEventAndData(native.EmpEvent, 0, packet);
            context.ExecuteCommandBuffer(cb);
        }
        finally { CommandBufferPool.Release(cb); }
    }

    public void Dispose()
    {
        scene?.Release();
        terrainMask?.Release();
        terrain.Dispose();
    }
}

internal sealed class SkyPrePass : ScriptableRenderPass, IDisposable
{
    private readonly SkyController owner;
    private readonly SkyNative native;
    private WorldGeneration? world;
    private RTHandle? compositeRt;
    private IntPtr compositePtr;
    private Texture? cachedRainTex;
    private IntPtr rainPtr;

    internal SkyPrePass(SkyController owner, SkyNative native)
    {
        this.owner = owner;
        this.native = native;
        renderPassEvent = RenderPassEvent.BeforeRenderingOpaques;
    }

    internal void SetWorld(WorldGeneration current)
    {
        world = current;
        var mat = current.skyMaterial;
        if (mat != null)
        {
            var r = mat.GetTexture("_RainTex");
            if (!ReferenceEquals(r, cachedRainTex))
            {
                cachedRainTex = r;
                rainPtr = r != null ? r.GetNativeTexturePtr() : IntPtr.Zero;
            }
        }
    }
    public override void OnCameraSetup(CommandBuffer cmd, ref RenderingData data)
    {
        var camDesc = data.cameraData.cameraTargetDescriptor;
        int w = Math.Max(64, camDesc.width);
        int h = Math.Max(64, camDesc.height);
        var rtDesc = new RenderTextureDescriptor(w, h, GraphicsFormat.R16G16B16A16_SFloat, 0);
        if (RenderingUtils.ReAllocateIfNeeded(ref compositeRt, rtDesc, FilterMode.Point, TextureWrapMode.Clamp, name: "_TheMountaineerSkyComposite"))
            compositePtr = compositeRt!.rt.GetNativeTexturePtr();
        if (compositeRt?.rt != null) owner.SetQuadTexture(compositeRt.rt);
    }

    public override void Execute(ScriptableRenderContext context, ref RenderingData data)
    {
        if (world == null || compositePtr == IntPtr.Zero || compositeRt?.rt == null) return;
        var camera = data.cameraData.camera;
        int w = compositeRt.rt.width;
        int h = compositeRt.rt.height;
        owner.SetQuadTexture(compositeRt.rt);

        float aspect = w / (float)h;
        float viewH = camera.orthographicSize * 2f;
        float viewW = viewH * aspect;
        float layerHeight = Mathf.Clamp01((camera.transform.position.y + world.halfHeight) / Mathf.Max(1f, world.height));
        var env = SkySystem.Evaluate(world, layerHeight);
        SkySystem.LastEnv = env;

        bool pixelate = Settings.Get<SettingBool>("pixelate").value;
        bool peak = PeakRoute.IsPeakWorld(world);
        float altitude = (camera.transform.position.y + world.halfHeight) * FlowRules.MetresPerUnit;
        var frame = new SkyNative.SkyFrame
        {
            SunX = env.Sun.SunX,
            SunY = env.Sun.SunY,
            Aspect = aspect,
            Time = SkySystem.AnimTime,
            AtmAlt = env.AtmAlt,
            AtmDensity = env.AtmDensity,
            CloudFactor = env.CloudAltFactor,
            CloudBase = SkyRules.DefaultCloudBase,
            Rain = env.Rain,
            CamCloudKm = env.Cloud.CamKm,
            CamPitch = env.Cloud.Pitch,
            CloudSeaFactor = env.Cloud.SeaFactor,
            BelowStorm = env.Cloud.BelowStorm,
            SunScreenX = env.Sun.SunX,
            SunScreenY = env.Cloud.SunScreenY,
            SeaElevation = env.Cloud.SeaElevation,
            Peak = peak ? 1f : 0f,
            EmpAltitudeKm = peak ? PeakEmp.VisualAltitudeKm(altitude) : env.Cloud.CamKm,
            EmpPhase = peak ? PeakEmp.Phase : Mathf.Repeat(SkySystem.AnimTime, PeakEmp.Period) / PeakEmp.Period,
            EmpStrength = peak ? PeakEmp.StrengthAt(altitude) : 0f,
            EmpVisibility = peak ? 1f : SkyRules.Smoothstep(5.8f, 7.2f, env.Cloud.CamKm),
            CamX = camera.transform.position.x,
            CamY = camera.transform.position.y,
            ViewW = viewW,
            ViewH = viewH,
            RiftSeed = peak ? PeakTerrain.RiftSeed(PeakRoute.Seed) : SkySystem.RiftSeed,
            RiftDensity = SkyRules.DefaultRiftDensity,
            RiftCrack = SkyRules.DefaultRiftCrack,
            Pixelate = pixelate ? 1f : 0f,
            CloudWindX = SkySystem.CloudWindX,
            CloudWindY = SkySystem.CloudWindY,
            RiftLightSpread = env.RiftLightSpread,
            Storm = env.Storm,
            RainScroll = SkySystem.RainScroll,
            FarFlashAX = env.Lightning.FarA.X,
            FarFlashAY = env.Lightning.FarA.Y,
            FarFlashARadius = env.Lightning.FarA.Radius,
            FarFlashAIntensity = env.Lightning.FarA.Intensity,
            FarFlashBX = env.Lightning.FarB.X,
            FarFlashBY = env.Lightning.FarB.Y,
            FarFlashBRadius = env.Lightning.FarB.Radius,
            FarFlashBIntensity = env.Lightning.FarB.Intensity,
            NearFlashX = env.Lightning.Near.X,
            NearFlashY = env.Lightning.Near.Y,
            NearFlashRadius = env.Lightning.Near.Radius,
            NearFlashIntensity = env.Lightning.Near.Intensity
        };

        if (peak && SummitFilm.Active) SummitFilm.Prepare(ref frame);
        IntPtr packet = native.PrepareSky(compositePtr, rainPtr, ref frame);
        if (packet == IntPtr.Zero) return;

        var cb = CommandBufferPool.Get("TheMountaineer Sky");
        try
        {
            cb.IssuePluginEventAndData(native.SkyEvent, 0, packet);
            context.ExecuteCommandBuffer(cb);
        }
        finally { CommandBufferPool.Release(cb); }
    }

    public void Dispose()
    {
        compositeRt?.Release();
    }

}

internal sealed class SunShaftPostPass : ScriptableRenderPass, IDisposable
{
    private readonly SkyNative native;
    private readonly TerrainMask terrain = new();
    private WorldGeneration? world;
    private RTHandle? target, terrainMask;
    private IntPtr terrainPtr;

    internal SunShaftPostPass(SkyNative native)
    {
        this.native = native;
        renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing - 1;
        ConfigureInput(ScriptableRenderPassInput.Color);
    }

    internal void SetWorld(WorldGeneration current) => world = current;

    public override void OnCameraSetup(CommandBuffer cmd, ref RenderingData data)
    {
        target = data.cameraData.renderer.cameraColorTargetHandle;
        ConfigureTarget(target);
    }

    public override void Execute(ScriptableRenderContext context, ref RenderingData data)
    {
        if (target?.rt == null || world == null) return;
        var env = SkySystem.LastEnv;
        if (env.EffSunStrength <= 0.001f) return;

        var camera = data.cameraData.camera;
        var desc = target.rt.descriptor;
        if (desc.msaaSamples != 1 || desc.dimension != TextureDimension.Tex2D || desc.useDynamicScale) return;

        bool flipped = data.cameraData.IsCameraProjectionMatrixFlipped();
        float aspect = desc.width / (float)desc.height;
        float sunX = env.Sun.SunX;
        float sunYBottom = env.Cloud.SunScreenY;
        float sunYNative = flipped ? sunYBottom : (1f - sunYBottom);
        float radius = env.EffSunRadius;

        int gridW = (desc.width + 3) / 4;
        int gridH = (desc.height + 3) / 4;
        int left = Mathf.Clamp(Mathf.FloorToInt((sunX - radius / aspect) * gridW) - 2, 0, gridW);
        int right = Mathf.Clamp(Mathf.CeilToInt((sunX + radius / aspect) * gridW) + 2, 0, gridW);
        int top = Mathf.Clamp(Mathf.FloorToInt((sunYNative - radius) * gridH) - 2, 0, gridH);
        int bottom = Mathf.Clamp(Mathf.CeilToInt((sunYNative + radius) * gridH) + 2, 0, gridH);
        int cw = right - left;
        int ch = bottom - top;
        if (cw <= 0 || ch <= 0) return;

        float pad = radius + 0.02f;
        float padX = pad / camera.aspect;
        bool drawGround = terrain.Collect(world, camera, Rect.MinMaxRect(sunX - padX, sunYBottom - pad, sunX + padX, sunYBottom + pad));

        const int samples = 4;
        int maskWidth = cw * samples;
        int maskHeight = ch * samples;
        if (drawGround)
        {
            var maskDesc = new RenderTextureDescriptor(maskWidth, maskHeight, GraphicsFormat.R8G8B8A8_UNorm, 0);
            if (RenderingUtils.ReAllocateIfNeeded(ref terrainMask, maskDesc, FilterMode.Point, TextureWrapMode.Clamp, name: "_TheMountaineerSunTerrain"))
                terrainPtr = terrainMask!.rt.GetNativeTexturePtr();
            if (terrainPtr == IntPtr.Zero) return;
        }

        float viewH = camera.orthographicSize * 2f;
        float viewW = viewH * aspect;
        bool peak = PeakRoute.IsPeakWorld(world);
        var frame = new SkyNative.SunFrame
        {
            SunX = sunX,
            SunY = sunYNative,
            Aspect = aspect,
            Radius = radius,
            R = env.SunTintR,
            G = env.SunTintG,
            B = env.SunTintB,
            Strength = env.EffSunStrength * 1.15f,
            Reach = env.EffSunReach,
            Debug = 0f,
            Samples = samples,
            Flipped = flipped ? 1 : 0,
            CropX = left,
            CropY = top,
            CropW = cw,
            CropH = ch,
            CamX = camera.transform.position.x,
            CamY = camera.transform.position.y,
            ViewW = viewW,
            ViewH = viewH,
            Peak = peak ? 1f : 0f,
            RiftSeed = peak ? PeakTerrain.RiftSeed(PeakRoute.Seed) : SkySystem.RiftSeed,
            RiftDensity = SkyRules.DefaultRiftDensity,
            RiftCrack = SkyRules.DefaultRiftCrack
        };

        var cb = CommandBufferPool.Get("TheMountaineer SunShafts");
        try
        {
            if (drawGround)
            {
                var view = data.cameraData.GetViewMatrix();
                var projection = data.cameraData.GetProjectionMatrix();
                float logicalTop = flipped ? gridH - top - ch : top;
                var crop = Matrix4x4.identity;
                crop.m00 = (float)gridW / cw;
                crop.m11 = (float)gridH / ch;
                crop.m03 = (gridW - 2f * left - cw) / cw;
                crop.m13 = (2f * logicalTop + ch - gridH) / ch;
                cb.SetViewProjectionMatrices(view, crop * projection);
                terrain.Draw(cb, terrainMask!, maskWidth, maskHeight);
                cb.SetViewProjectionMatrices(view, projection);
            }

            cb.SetRenderTarget(target.nameID, RenderBufferLoadAction.Load, RenderBufferStoreAction.Store);
            cb.SetViewport(new Rect(0, 0, desc.width, desc.height));
            IntPtr packet = native.PrepareSun(drawGround ? terrainPtr : IntPtr.Zero, ref frame);
            if (packet != IntPtr.Zero) cb.IssuePluginEventAndData(native.SunEvent, 0, packet);
            context.ExecuteCommandBuffer(cb);
        }
        finally { CommandBufferPool.Release(cb); }
    }

    public void Dispose()
    {
        terrainMask?.Release();
        terrain.Dispose();
    }
}

internal sealed class TerrainMask : IDisposable
{
    private readonly Plane[] planes = new Plane[6];
    private readonly List<TilemapRenderer> ground = new();
    private readonly Material material;

    internal TerrainMask()
    {
        var shader = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
        if (shader == null || !shader.isSupported)
            throw new InvalidOperationException("Sprite-Unlit-Default mask shader unavailable.");
        material = CoreUtils.CreateEngineMaterial(shader);
        material.hideFlags = HideFlags.DontSave;
    }

    internal bool Collect(WorldGeneration world, Camera camera, Rect viewport)
    {
        ground.Clear();
        var chunks = world.renderChunks;
        if (chunks == null || chunks.Length == 0) return false;
        GeometryUtility.CalculateFrustumPlanes(camera, planes);
        float z = -camera.transform.position.z;
        Vector2Int lo = new(int.MaxValue, int.MaxValue), hi = new(int.MinValue, int.MinValue);
        for (int i = 0; i < 4; ++i)
        {
            float vx = Mathf.Clamp01((i & 1) == 0 ? viewport.xMin : viewport.xMax);
            float vy = Mathf.Clamp01((i & 2) == 0 ? viewport.yMin : viewport.yMax);
            Vector3 p = camera.ViewportToWorldPoint(new Vector3(vx, vy, z));
            Vector2Int block = world.WorldToBlockPos(p);
            lo = Vector2Int.Min(lo, block);
            hi = Vector2Int.Max(hi, block);
        }
        int maxX = chunks.GetLength(0) - 1;
        int maxY = chunks.GetLength(1) - 1;
        Vector2Int first = world.BlockToChunkPos(lo - Vector2Int.one);
        Vector2Int last = world.BlockToChunkPos(hi + Vector2Int.one);
        int x0 = Mathf.Clamp(first.x, 0, maxX);
        int x1 = Mathf.Clamp(last.x, 0, maxX);
        int y0 = Mathf.Clamp(first.y, 0, maxY);
        int y1 = Mathf.Clamp(last.y, 0, maxY);
        for (int i = x0; i <= x1; ++i)
            for (int j = y0; j <= y1; ++j)
            {
                var chunk = chunks[i, j];
                if (chunk && chunk.enabled && !chunk.forceRenderingOff && chunk.gameObject.activeInHierarchy &&
                    (camera.cullingMask & (1 << chunk.gameObject.layer)) != 0 && GeometryUtility.TestPlanesAABB(planes, chunk.bounds))
                    ground.Add(chunk);
            }
        return ground.Count != 0;
    }

    internal void Draw(CommandBuffer cb, RTHandle target, int width, int height)
    {
        cb.SetRenderTarget(target.nameID, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store);
        cb.SetViewport(new Rect(0, 0, width, height));
        cb.ClearRenderTarget(false, true, Color.clear);
        foreach (var chunk in ground) cb.DrawRenderer(chunk, material, 0, 0);
    }

    public void Dispose() => CoreUtils.Destroy(material);
}
