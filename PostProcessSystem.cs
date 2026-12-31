using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace TheMountaineer;

internal static class PostProcessSystem
{
    private static readonly int PosterizeStepsId = Shader.PropertyToID("_PosterizeSteps");
    private static readonly int StaminaId = Shader.PropertyToID("_Stamina");
    private static readonly int NightVisAmountId = Shader.PropertyToID("_NightVisAmount");
    private static readonly AccessTools.FieldRef<float[]> BiomeProfileNoise =
        AccessTools.StaticFieldRefAccess<float[]>(AccessTools.Field(typeof(WorldGeneration), "biomeProfileNoise"));

    private static readonly Dictionary<VolumeProfile, VolumeProfile> CleanBySource = new();
    private static readonly Dictionary<VolumeProfile, VolumeProfile> SourceByOwned = new();
    private static readonly List<VolumeProfile> PruneScratch = new();

    private static bool initialized;

    private static VolumeProfile? lastSyncedClean;
    private static VolumeProfile? lastSyncedSource;
    private static int lastSyncedDepth = int.MinValue;
    private static bool lastSyncedBloomEnabled;
    private static float lastSyncedFilmGrain = float.NaN;

    private static Material? trackedScreenPass;
    private static bool hasTrackedPosterize;
    private static float vanillaPosterize;
    private static float appliedPosterize;
    private static bool hasTrackedStamina;
    private static float vanillaStamina;
    private static float appliedStamina;
    private static bool hasTrackedNightVis;
    private static float vanillaNightVis;
    private static float appliedNightVis;

    internal static bool Enabled { get; private set; } = true;
    internal static bool IsActive => Enabled && Mode.Active;

    internal static bool IsOwnedProfile(VolumeProfile? profile) =>
        profile != null && SourceByOwned.ContainsKey(profile);

    internal static VolumeProfile? GetActiveProfile(Volume? volume) =>
        volume == null ? null : (volume.HasInstantiatedProfile() ? volume.profile : volume.sharedProfile);

    internal static void Initialize()
    {
        if (initialized) return;
        initialized = true;
        RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    internal static void SetEnabled(bool enabled)
    {
        if (Enabled == enabled) return;
        Enabled = enabled;
        SyncCurrentFrame();
    }

    internal static void SyncCurrentFrame()
    {
        var cam = PlayerCamera.main;
        if (cam == null) return;
        SyncCamera(cam);
    }

    internal static void PruneDestroyedEntries()
    {
        if (CleanBySource.Count == 0 && SourceByOwned.Count == 0) return;

        PruneScratch.Clear();
        foreach (var kv in CleanBySource)
        {
            if (!kv.Key || !kv.Value)
                PruneScratch.Add(kv.Key);
        }
        for (int i = 0; i < PruneScratch.Count; i++)
        {
            var deadSource = PruneScratch[i];
            if (CleanBySource.TryGetValue(deadSource, out var orphanClone))
            {
                CleanBySource.Remove(deadSource);
                if (orphanClone != null)
                {
                    SourceByOwned.Remove(orphanClone);
                    DestroyOwnedProfile(orphanClone);
                }
            }
        }

        PruneScratch.Clear();
        foreach (var kv in SourceByOwned)
        {
            if (!kv.Key || !kv.Value)
                PruneScratch.Add(kv.Key);
        }
        for (int i = 0; i < PruneScratch.Count; i++)
        {
            var deadOwned = PruneScratch[i];
            SourceByOwned.Remove(deadOwned);
            if (deadOwned != null)
                DestroyOwnedProfile(deadOwned);
        }
        PruneScratch.Clear();
    }

    internal static void Shutdown()
    {
        if (initialized)
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            initialized = false;
        }

        try
        {
            var cam = PlayerCamera.main;
            var world = WorldGeneration.world;
            if (cam != null)
            {
                if (cam.volume != null)
                {
                    VolumeProfile? active = GetActiveProfile(cam.volume);
                    if (IsOwnedProfile(active))
                        RestoreVolume(cam.volume, active!, world);
                }
                if (cam.mainScreenPass != null)
                    RestoreScreenPassOverrides(cam.mainScreenPass);
            }

            foreach (var clone in SourceByOwned.Keys)
                DestroyOwnedProfile(clone);
        }
        finally
        {
            SourceByOwned.Clear();
            CleanBySource.Clear();
            PruneScratch.Clear();
            ClearDynamicSyncCache();
            ClearTrackedScreenPass();
        }
    }


    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        PruneDestroyedEntries();
        ClearDynamicSyncCache();
        ClearTrackedScreenPass();
    }

    private static void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
    {
        if (camera == null || camera.cameraType != CameraType.Game || !camera.CompareTag("MainCamera"))
            return;
        SyncCurrentFrame();
    }


    private static void SyncCamera(PlayerCamera cam)
    {
        var world = WorldGeneration.world;
        if (cam.volume != null)
        {
            VolumeProfile? active = GetActiveProfile(cam.volume);
            if (IsActive && world != null)
            {
                VolumeProfile? source = ResolveSourceProfile(active, world);
                if (source != null)
                {
                    VolumeProfile clean = GetOrCreateCleanProfile(source);
                    SyncDynamicSettings(world, source, clean);
                    if (!ReferenceEquals(active, clean))
                        cam.volume.profile = clean;
                }
            }
            else if (IsOwnedProfile(active))
            {
                RestoreVolume(cam.volume, active!, world);
            }
        }

        if (cam.mainScreenPass != null)
        {
            if (IsActive)
                ApplyScreenPassOverrides(cam.mainScreenPass);
            else
                RestoreScreenPassOverrides(cam.mainScreenPass);
        }
    }

    private static void RestoreVolume(Volume volume, VolumeProfile owned, WorldGeneration? world)
    {
        VolumeProfile? original = ResolveRestoreProfile(owned, world);
        if (original != null)
            volume.profile = original;
        ClearDynamicSyncCache();
    }

    private static VolumeProfile? ResolveSourceProfile(VolumeProfile? active, WorldGeneration world)
    {
        if (active != null && !IsOwnedProfile(active))
            return active;
        if (active != null && SourceByOwned.TryGetValue(active, out var remembered) && remembered != null)
            return remembered;
        return ResolveVanillaProfile(world);
    }

    private static VolumeProfile? ResolveRestoreProfile(VolumeProfile owned, WorldGeneration? world)
    {
        if (SourceByOwned.TryGetValue(owned, out var original) && original != null)
            return original;
        return world != null ? ResolveVanillaProfile(world) : null;
    }

    private static VolumeProfile? ResolveVanillaProfile(WorldGeneration world)
    {
        if (world.biomeOverride == WorldGeneration.OverrideSceneType.Tutorial)
            return world.tutorialProfile;
        if (world.biomeProfiles == null || world.biomeDepth < 0 || world.biomeDepth >= world.biomeProfiles.Length)
            return null;
        return world.biomeProfiles[world.biomeDepth];
    }

    private static VolumeProfile GetOrCreateCleanProfile(VolumeProfile source)
    {
        if (CleanBySource.TryGetValue(source, out var cached) && cached != null)
            return cached;

        PruneDestroyedEntries();

        VolumeProfile clone = ScriptableObject.CreateInstance<VolumeProfile>();
        clone.name = source.name + "_MountaineerClean";
        clone.hideFlags = HideFlags.DontSave;

        if (source.components != null)
        {
            for (int i = 0; i < source.components.Count; i++)
            {
                VolumeComponent orig = source.components[i];
                if (orig == null) continue;
                VolumeComponent copy = UnityEngine.Object.Instantiate(orig);
                copy.name = orig.name;
                copy.hideFlags = HideFlags.DontSave;
                TuneComponent(copy);
                clone.components.Add(copy);
            }
        }

        CleanBySource[source] = clone;
        SourceByOwned[clone] = source;
        return clone;
    }

    private static void DestroyOwnedProfile(VolumeProfile? clone)
    {
        if (clone == null) return;
        if (clone.components != null)
        {
            for (int i = 0; i < clone.components.Count; i++)
            {
                if (clone.components[i] != null)
                    UnityEngine.Object.Destroy(clone.components[i]);
            }
        }
        UnityEngine.Object.Destroy(clone);
    }


    private static void ApplyScreenPassOverrides(Material mat)
    {
        if (!ReferenceEquals(trackedScreenPass, mat))
        {
            ClearTrackedScreenPass();
            trackedScreenPass = mat;
        }

        if (mat.HasProperty(PosterizeStepsId))
        {
            float current = mat.GetFloat(PosterizeStepsId);
            if (!hasTrackedPosterize || !ApproximatelyEqual(current, appliedPosterize))
                vanillaPosterize = current;
            appliedPosterize = PostProcessRules.UnquantizedPosterizeSteps;
            hasTrackedPosterize = true;
            if (!ApproximatelyEqual(current, appliedPosterize))
                mat.SetFloat(PosterizeStepsId, appliedPosterize);
        }

        if (mat.HasProperty(StaminaId))
        {
            float current = mat.GetFloat(StaminaId);
            if (!hasTrackedStamina || !ApproximatelyEqual(current, appliedStamina))
                vanillaStamina = current;
            appliedStamina = PostProcessRules.AdjustStaminaForSharpen(vanillaStamina);
            hasTrackedStamina = true;
            if (!ApproximatelyEqual(current, appliedStamina))
                mat.SetFloat(StaminaId, appliedStamina);
        }

        if (mat.HasProperty(NightVisAmountId))
        {
            float current = mat.GetFloat(NightVisAmountId);
            if (!hasTrackedNightVis || !ApproximatelyEqual(current, appliedNightVis))
                vanillaNightVis = current;
            appliedNightVis = PostProcessRules.AdjustNightVision(vanillaNightVis);
            hasTrackedNightVis = true;
            if (!ApproximatelyEqual(current, appliedNightVis))
                mat.SetFloat(NightVisAmountId, appliedNightVis);
        }
    }

    private static void RestoreScreenPassOverrides(Material mat)
    {
        if (!ReferenceEquals(trackedScreenPass, mat)) return;

        if (hasTrackedPosterize && mat.HasProperty(PosterizeStepsId) &&
            ApproximatelyEqual(mat.GetFloat(PosterizeStepsId), appliedPosterize))
        {
            mat.SetFloat(PosterizeStepsId, vanillaPosterize);
        }

        if (hasTrackedStamina && mat.HasProperty(StaminaId) &&
            ApproximatelyEqual(mat.GetFloat(StaminaId), appliedStamina))
        {
            mat.SetFloat(StaminaId, vanillaStamina);
        }

        if (hasTrackedNightVis && mat.HasProperty(NightVisAmountId) &&
            ApproximatelyEqual(mat.GetFloat(NightVisAmountId), appliedNightVis))
        {
            mat.SetFloat(NightVisAmountId, vanillaNightVis);
        }

        ClearTrackedScreenPass();
    }

    private static void ClearTrackedScreenPass()
    {
        trackedScreenPass = null;
        hasTrackedPosterize = false;
        hasTrackedStamina = false;
        hasTrackedNightVis = false;
    }

    private static bool ApproximatelyEqual(float a, float b) => Math.Abs(a - b) <= 1e-4f;


    private static void TuneComponent(VolumeComponent component)
    {
        switch (component)
        {
            case Bloom bloom:
                TuneBloom(bloom);
                break;
            case ColorAdjustments colorAdjustments:
                TuneColorAdjustments(colorAdjustments);
                break;
            case WhiteBalance whiteBalance:
                TuneWhiteBalance(whiteBalance);
                break;
            case ShadowsMidtonesHighlights smh:
                TuneShadowsMidtonesHighlights(smh);
                break;
            case FilmGrain filmGrain:
                if (filmGrain.intensity.overrideState)
                    filmGrain.intensity.value = PostProcessRules.TuneFilmGrain(filmGrain.intensity.value);
                break;
            case ChromaticAberration ca:
                if (ca.intensity.overrideState)
                    ca.intensity.value = PostProcessRules.TuneChromaticAberration(ca.intensity.value);
                break;
            case Vignette vignette:
                if (vignette.intensity.overrideState)
                    vignette.intensity.value = PostProcessRules.TuneVignetteIntensity(vignette.intensity.value);
                if (vignette.color.overrideState)
                    vignette.color.value = ToColor(PostProcessRules.TuneVignetteColor(ToRgb(vignette.color.value)));
                break;
        }
    }

    private static void TuneBloom(Bloom bloom)
    {
        BloomTuning tuned = PostProcessRules.TuneBloom(
            bloom.threshold.value,
            bloom.intensity.value,
            bloom.scatter.value,
            bloom.clamp.value,
            ToRgb(bloom.tint.value));

        bloom.threshold.Override(tuned.Threshold);
        bloom.intensity.Override(tuned.Intensity);
        bloom.scatter.Override(tuned.Scatter);
        bloom.clamp.Override(tuned.Clamp);
        if (bloom.tint.overrideState)
            bloom.tint.value = ToColor(tuned.Tint);

        bloom.dirtTexture.overrideState = false;
        bloom.dirtTexture.value = null;
        bloom.dirtIntensity.Override(tuned.DirtIntensity);
    }

    private static void TuneColorAdjustments(ColorAdjustments ca)
    {
        ColorAdjustmentsTuning tuned = PostProcessRules.TuneColorAdjustments(
            ca.postExposure.overrideState ? ca.postExposure.value : 0f,
            ca.contrast.overrideState ? ca.contrast.value : 0f,
            ca.colorFilter.overrideState ? ToRgb(ca.colorFilter.value) : PostProcessRules.White,
            ca.hueShift.overrideState ? ca.hueShift.value : 0f,
            ca.saturation.overrideState ? ca.saturation.value : 0f);

        if (ca.postExposure.overrideState)
            ca.postExposure.value = tuned.PostExposure;
        if (ca.contrast.overrideState)
            ca.contrast.value = tuned.Contrast;
        if (ca.colorFilter.overrideState)
            ca.colorFilter.value = ToColor(tuned.ColorFilter);
        if (ca.hueShift.overrideState)
            ca.hueShift.value = tuned.HueShift;
        if (ca.saturation.overrideState)
            ca.saturation.value = tuned.Saturation;
    }

    private static void TuneWhiteBalance(WhiteBalance wb)
    {
        WhiteBalanceTuning tuned = PostProcessRules.TuneWhiteBalance(
            wb.temperature.overrideState ? wb.temperature.value : 0f,
            wb.tint.overrideState ? wb.tint.value : 0f);

        if (wb.temperature.overrideState)
            wb.temperature.value = tuned.Temperature;
        if (wb.tint.overrideState)
            wb.tint.value = tuned.Tint;
    }

    private static void TuneShadowsMidtonesHighlights(ShadowsMidtonesHighlights smh)
    {
        ShadowsMidtonesHighlightsTuning tuned = PostProcessRules.TuneShadowsMidtonesHighlights(
            ToVec4(smh.shadows.value),
            ToVec4(smh.midtones.value),
            ToVec4(smh.highlights.value));

        if (smh.shadows.overrideState)
            smh.shadows.value = ToVector4(tuned.Shadows);
        if (smh.midtones.overrideState)
            smh.midtones.value = ToVector4(tuned.Midtones);
        if (smh.highlights.overrideState)
            smh.highlights.value = ToVector4(tuned.Highlights);
    }


    private static void SyncDynamicSettings(WorldGeneration world, VolumeProfile source, VolumeProfile clean)
    {
        bool bloomEnabled = Settings.Get<SettingBool>("bloom").value;
        float filmGrainSetting = Mathf.Clamp01(Settings.Get<SettingFloat>("filmgrain").value);

        if (ReferenceEquals(lastSyncedClean, clean) &&
            ReferenceEquals(lastSyncedSource, source) &&
            lastSyncedDepth == world.biomeDepth &&
            lastSyncedBloomEnabled == bloomEnabled &&
            ApproximatelyEqual(lastSyncedFilmGrain, filmGrainSetting))
        {
            return;
        }

        if (clean.TryGet<Bloom>(out var bloom))
            bloom.active = bloomEnabled;

        if (clean.TryGet<FilmGrain>(out var grain))
        {
            float baseNoise = ResolveBaseFilmGrain(world, source);
            grain.intensity.Override(PostProcessRules.TuneFilmGrain(baseNoise) * filmGrainSetting);
        }

        lastSyncedClean = clean;
        lastSyncedSource = source;
        lastSyncedDepth = world.biomeDepth;
        lastSyncedBloomEnabled = bloomEnabled;
        lastSyncedFilmGrain = filmGrainSetting;
    }

    private static void ClearDynamicSyncCache()
    {
        lastSyncedClean = null;
        lastSyncedSource = null;
        lastSyncedDepth = int.MinValue;
        lastSyncedFilmGrain = float.NaN;
    }

    private static float ResolveBaseFilmGrain(WorldGeneration world, VolumeProfile source)
    {
        if (ReferenceEquals(source, ResolveVanillaProfile(world)))
            return BiomeProfileNoise()[world.biomeDepth];
        return source.TryGet<FilmGrain>(out var srcGrain) ? srcGrain.intensity.value : 0f;
    }

    private static RgbColor ToRgb(Color c) => new(c.r, c.g, c.b, c.a);
    private static Color ToColor(RgbColor c) => new(c.R, c.G, c.B, c.A);
    private static Vec4 ToVec4(Vector4 v) => new(v.x, v.y, v.z, v.w);
    private static Vector4 ToVector4(Vec4 v) => new(v.X, v.Y, v.Z, v.W);
}
