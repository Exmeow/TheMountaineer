using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace TheMountaineer;

internal static class DslAbilities
{
    internal const string MetadataField = "theMountaineerDslMetadata";
    internal const string AbilitiesField = "theMountaineerDslAbilities";

    internal static readonly DslAbilitySpec Clock = new(
        DslAbilityId.Clock,
        StoryText.Get("clock"),
        "TheMountaineer.clock.png",
        new Color32(232, 185, 35, 255),
        new Color32(92, 67, 14, 255),
        new Color32(138, 101, 22, 255));

    internal static readonly DslAbilitySpec Overseer = new(
        DslAbilityId.Overseer, StoryText.Get("overseer"), "TheMountaineer.oversee.png",
        new Color32(34, 102, 224, 255), new Color32(16, 42, 98, 255), new Color32(52, 132, 248, 255));
    internal static readonly DslAbilitySpec BulletTime = new(
        DslAbilityId.BulletTime, StoryText.Get("bullet"), "TheMountaineer.bullet_time.png",
        new Color32(168, 88, 242, 255), new Color32(66, 30, 104, 255), new Color32(192, 122, 255, 255));
    internal static readonly DslAbilitySpec[] Registry = { Clock, Overseer, BulletTime };

    private static readonly RunSettingFloat SavedMetadata = new(MetadataField);
    private static readonly RunSettingFloat SavedAbilities = new(AbilitiesField);
    private static readonly ConditionalWeakTable<WorldGeneration, State> states = new();

    private sealed class State
    {
        internal float Metadata;
        internal int UnlockedMask;
        internal int ActiveMask;
        internal AudioSource? ProcessingSound;
        internal bool SuspendedRadiation;
        internal Vector3 SuspendedRadiationPos;
        internal List<Renderer>? HiddenRadiationRenderers;
        internal float SavedLayerTime;
        internal bool PausedLayerTime;
        internal readonly List<DslAbilitySpec> UnlockedCache = new();
        internal int CachedMask = -1;
    }

    internal static void Install(Harmony harmony)
    {
        PatchSet.Add(harmony, PatchSet.Method(typeof(WorldGeneration), "Update"), typeof(DslAbilities), nameof(BeforeWorldUpdate), "prefix");
        PatchSet.Add(harmony, PatchSet.Method(typeof(WorldGeneration), "Update"), typeof(DslAbilities), nameof(AfterWorldUpdate), "postfix");
        PatchSet.Add(harmony, PatchSet.Method(typeof(WorldGeneration), "OnDestroy"), typeof(DslAbilities), nameof(Release), "postfix");
        PatchSet.Add(harmony, PatchSet.Method(typeof(RadiationLine), nameof(RadiationLine.Activate)), typeof(DslAbilities), nameof(AllowRadiationActivate), "prefix");
        PatchSet.Add(harmony, PatchSet.Method(typeof(RadiationLine), nameof(RadiationLine.Deactivate)), typeof(DslAbilities), nameof(OnRadiationDeactivate), "postfix");
    }

    private static readonly RunSettingFloat SavedResolution = new(DslProgress.Field);
    internal static bool HasSetting(string name) => name == MetadataField || name == AbilitiesField ||
        name == DslProgress.Field || name == MetadataItem.RemainingField;
    internal static RunSetting Setting(string name) => name == MetadataField ? SavedMetadata :
        name == DslProgress.Field ? SavedResolution : name == MetadataItem.RemainingField ? MetadataItem.SavedRemaining : SavedAbilities;
    internal static float Resolution => Mode.Selected ? DslProgress.Read(WorldGeneration.runSettings) : 0f;
    internal static bool IsMetadataConsuming(WorldGeneration world) => !PauseHandler.paused &&
        DslProgress.Consuming(GetMetadata(world), IsClockActive(world) && HasActiveLayerTimer(world),
            IsOverseerActive(world) && CanObserve(world), DslBulletTime.IsApplying);

    private static State Get(WorldGeneration world)
    {
        var state = states.GetOrCreateValue(world);
        if (WorldGeneration.runSettings.TryGetValue(MetadataField, out var m) && m is float f)
            state.Metadata = Mathf.Max(0f, f);
        if (WorldGeneration.runSettings.TryGetValue(AbilitiesField, out var a) && a is float mask)
            state.UnlockedMask = Mathf.RoundToInt(mask);
        return state;
    }

    private static void Save(State state)
    {
        WorldGeneration.runSettings[MetadataField] = state.Metadata;
        WorldGeneration.runSettings[AbilitiesField] = (float)state.UnlockedMask;
    }

    internal static float GetMetadata(WorldGeneration world) => world && Mode.Selected ? Get(world).Metadata : 0f;

    internal static int DisplayedMetadata(WorldGeneration world)
    {
        float value = GetMetadata(world);
        return value > 0f ? Mathf.CeilToInt(value) : 0;
    }

    internal static bool IsUnlocked(WorldGeneration world, DslAbilityId id) =>
        world && Mode.Selected && (Get(world).UnlockedMask & (1 << (int)id)) != 0;

    internal static IReadOnlyList<DslAbilitySpec> Unlocked(WorldGeneration world)
    {
        if (!world || !Mode.Selected) return System.Array.Empty<DslAbilitySpec>();
        var state = Get(world);
        if (state.CachedMask != state.UnlockedMask)
        {
            state.CachedMask = state.UnlockedMask;
            state.UnlockedCache.Clear();
            foreach (var spec in Registry)
            {
                if ((state.UnlockedMask & (1 << (int)spec.Id)) != 0)
                    state.UnlockedCache.Add(spec);
            }
        }
        return state.UnlockedCache;
    }

    internal static void Reward(WorldGeneration world)
    {
        if (!world || !Mode.Selected || (TeamDsl.Enabled && TogetherBridge.IsClient)) return;
        var state = Get(world);
        state.Metadata += Random.Range(25f, 30f);
        DslProgress.Reward(WorldGeneration.runSettings);

        state.UnlockedMask = DslProgress.UnlockNext(state.UnlockedMask, Registry.Length);
        Save(state);
    }

    internal static bool HasActiveLayerTimer(WorldGeneration world) =>
        Mode.Active &&
        world &&
        world.worldExists &&
        !world.generatingWorld &&
        world.biomeOverride == WorldGeneration.OverrideSceneType.None &&
        world.biomeDepth < 9 &&
        world.maxTimePerLayer > 0f &&
        !WorldGeneration.unchipped &&
        !(PlayerCamera.main && PlayerCamera.main.body && PlayerCamera.main.body.hasCargo);

    internal static bool AnyActive(WorldGeneration world) => IsClockActive(world) || IsOverseerActive(world) || DslBulletTime.Owns(world);
    internal static bool IsOverseerActive(WorldGeneration world) => DslSequence.GetOverseer(world)?.IsActive == true;

    internal static bool CanObserve(WorldGeneration world)
    {
        var camera = PlayerCamera.main;
        return Mode.Active && world && world.worldExists && !world.generatingWorld && !DslSequence.InCutscene(world) &&
            world.biomeOverride == WorldGeneration.OverrideSceneType.None && camera && camera.body &&
            camera.body.alive && camera.body.conscious;
    }

    internal static bool CanActivate(WorldGeneration world, DslAbilityId id) =>
        !RunOptions.AbilitiesDisabled && !DslSequence.IsPresentationLocked(world) && IsUnlocked(world, id) && GetMetadata(world) > 0f &&
        (id switch
        {
            DslAbilityId.Clock => HasActiveLayerTimer(world),
            DslAbilityId.Overseer => CanObserve(world),
            DslAbilityId.BulletTime => DslBulletTime.Eligible(world),
            _ => false
        });

    internal static bool IsClockActive(WorldGeneration world) =>
        world && Mode.Active && (Get(world).ActiveMask & (1 << (int)DslAbilityId.Clock)) != 0;

    internal static bool IsSuspendedRadiation(WorldGeneration world) =>
        world && Mode.Active && Get(world).SuspendedRadiation;

    internal static void StartHoldSound(WorldGeneration world)
    {
        if (!world || !Mode.Active) return;
        var state = Get(world);
        StopHoldSound(state);
        state.ProcessingSound = DslAudio.PlayProcessing(world);
    }

    internal static void CancelHoldSound(WorldGeneration world)
    {
        if (!world) return;
        if (states.TryGetValue(world, out var state))
            StopHoldSound(state);
    }

    private static void StopHoldSound(State state)
    {
        if (state.ProcessingSound)
        {
            state.ProcessingSound!.Stop();
            Object.Destroy(state.ProcessingSound.gameObject);
        }
        state.ProcessingSound = null;
    }

    internal static void SetClockActive(WorldGeneration world, bool active, bool playSound = true)
    {
        if (!world || !Mode.Active) return;
        var state = Get(world);
        int bit = 1 << (int)DslAbilityId.Clock;
        bool wasActive = (state.ActiveMask & bit) != 0;
        if (wasActive == active) return;

        if (active)
        {
            state.ActiveMask |= bit;
            SuspendRadiation(world, state);
            if (playSound) DslAudio.PlaySuccess(world);
        }
        else
        {
            state.ActiveMask &= ~bit;
            ResumeRadiation(state);
            if (playSound) DslAudio.PlayOff(world);
        }
    }

    private static void SuspendRadiation(WorldGeneration world, State state)
    {
        if (!DslProgress.CanSuspend(IsClockActive(world), DslSequence.LayerTen(world))) return;
        var line = RadiationLine.line;
        if (!line || !line.active) return;

        state.SuspendedRadiation = true;
        state.SuspendedRadiationPos = line.transform.position;
        line.active = false;
        line.transform.position = (Mode.Up ? Vector3.down : Vector3.up) * (world.halfHeight + 2f);

        var renderers = line.GetComponentsInChildren<Renderer>(false);
        if (renderers.Length > 0)
        {
            state.HiddenRadiationRenderers ??= new List<Renderer>();
            state.HiddenRadiationRenderers.Clear();
            foreach (var r in renderers)
            {
                if (!r.enabled) continue;
                r.enabled = false;
                state.HiddenRadiationRenderers.Add(r);
            }
        }
        if (PlayerCamera.main) PlayerCamera.main.SetIrradiateIntensity(0f);
    }

    private static void ResumeRadiation(State state)
    {
        RestoreHiddenRadiationRenderers(state);
        if (!state.SuspendedRadiation) return;
        state.SuspendedRadiation = false;

        var line = RadiationLine.line;
        if (!line) return;
        line.transform.position = state.SuspendedRadiationPos;
        line.active = true;
    }

    private static void RestoreHiddenRadiationRenderers(State state)
    {
        if (state.HiddenRadiationRenderers == null) return;
        foreach (var r in state.HiddenRadiationRenderers)
        {
            if (r) r.enabled = true;
        }
        state.HiddenRadiationRenderers.Clear();
    }

    internal static void Tick(WorldGeneration world, float dt)
    {
        if (!world || !Mode.Active) return;
        bool observing = IsOverseerActive(world);
        if (observing && !CanObserve(world))
        {
            DslSequence.EndOverseer(world, false);
            observing = false;
        }
        bool clock = IsClockActive(world);
        bool timed = clock && HasActiveLayerTimer(world);
        if (clock && !timed && !world.generatingWorld && world.worldExists) SetClockActive(world, false);
        bool shared = TeamDsl.Enabled && TogetherBridge.IsRunning;
        if (shared && TogetherBridge.IsClient) return;
        if ((!shared && PauseHandler.paused) || Time.timeScale <= 0f || dt <= 0f) return;
        int remote = shared ? TeamDsl.RemoteObservers(world) : 0;
        float drain = DslProgress.Drain(timed ? world.maxTimePerLayer : 0f, observing, DslBulletTime.IsApplying, remote);
        float received = MetadataItem.Advance(world, dt);
        if (drain <= 0f && received == 0f) return;
        var state = Get(world);
        state.Metadata = Mathf.Max(0f, state.Metadata + received - dt * drain * RunOptions.CostMultiplier);
        Save(state);
        if (state.Metadata > 0f) return;
        if (clock) SetClockActive(world, false);
        DslBulletTime.End(world);
        if (observing) DslSequence.EndOverseer(world, CanObserve(world));
    }

    private static void BeforeWorldUpdate(WorldGeneration __instance)
    {
        if (!Mode.Active || !__instance) return;
        var state = Get(__instance);
        if (!TogetherBridge.IsRunning && DslSequence.InCutscene(__instance) && (AnyActive(__instance) || state.ProcessingSound))
            DslSequence.StopAbilities(__instance);
        state.PausedLayerTime = false;
        if (IsClockActive(__instance) && HasActiveLayerTimer(__instance))
        {
            state.SavedLayerTime = __instance.layerTimeSpent;
            state.PausedLayerTime = true;
        }
    }

    private static void AfterWorldUpdate(WorldGeneration __instance)
    {
        DslBulletTime.Tick(__instance);
        if (!Mode.Active || !__instance)
        {
            if (IsOverseerActive(__instance)) DslSequence.EndOverseer(__instance, false);
            return;
        }
        var state = Get(__instance);
        if (state.PausedLayerTime)
        {
            __instance.layerTimeSpent = state.SavedLayerTime;
            state.PausedLayerTime = false;
        }
        Tick(__instance, Time.deltaTime);
    }

    private static bool AllowRadiationActivate() =>
        DslSequence.LayerTen(WorldGeneration.world) ? !DslSequence.ProtocolDestroyed(WorldGeneration.world) :
        !(Mode.Active && WorldGeneration.world && IsClockActive(WorldGeneration.world));

    private static void OnRadiationDeactivate()
    {
        var world = WorldGeneration.world;
        if (!world || !states.TryGetValue(world, out var state)) return;
        state.SuspendedRadiation = false;
        RestoreHiddenRadiationRenderers(state);
    }

    private static void Release(WorldGeneration __instance)
    {
        DslBulletTime.End(__instance, unload: true);
        if (!states.TryGetValue(__instance, out var state)) return;
        StopHoldSound(state);
        RestoreHiddenRadiationRenderers(state);
        states.Remove(__instance);
    }
}

internal sealed class DslAbilityHost : IDslAbilityHost
{
    private readonly WorldGeneration world;

    internal DslAbilityHost(WorldGeneration world) => this.world = world;

    public float Metadata => DslAbilities.GetMetadata(world);
    public float Resolution => DslAbilities.Resolution;
    public bool IsMetadataConsuming => DslAbilities.IsMetadataConsuming(world);
    public bool IsRecharging => MetadataItem.Remaining > 0;
    public DslResolutionState ResolutionState => DslSequence.ResolutionState(world);
    public int DisplayedMetadata => DslAbilities.DisplayedMetadata(world);
    public IReadOnlyList<DslAbilitySpec> UnlockedAbilities => DslAbilities.Unlocked(world);
    public bool IsInputLocked => DslSequence.IsPresentationLocked(world);
    public float HoldDuration => DslAudio.Processing && DslAudio.Processing!.length > 0.05f ? DslAudio.Processing.length : 1.12f;

    public bool IsAbilityActive(DslAbilityId id) => id switch
    {
        DslAbilityId.Clock => DslAbilities.IsClockActive(world),
        DslAbilityId.Overseer => DslAbilities.IsOverseerActive(world),
        DslAbilityId.BulletTime => DslBulletTime.Owns(world),
        _ => false
    };

    public bool CanActivateAbility(DslAbilityId id) => DslAbilities.CanActivate(world, id);
    public void OnHoldStart(DslAbilityId id) => DslAbilities.StartHoldSound(world);
    public void OnHoldCancel(DslAbilityId id) => DslAbilities.CancelHoldSound(world);
    public void OnActivateAbility(DslAbilityId id) => Toggle(id, true);
    public void OnDeactivateAbility(DslAbilityId id) => Toggle(id, false);

    private void Toggle(DslAbilityId id, bool active)
    {
        DslAbilities.CancelHoldSound(world);
        if (active && !CanActivateAbility(id)) return;
        if (TeamDsl.Enabled && TogetherBridge.IsRunning && id != DslAbilityId.Overseer)
        {
            TeamDsl.Toggle(id, active);
            return;
        }
        switch (id)
        {
            case DslAbilityId.Clock: DslAbilities.SetClockActive(world, active); break;
            case DslAbilityId.Overseer:
                if (active) DslSequence.BeginOverseer(world);
                else DslSequence.EndOverseer(world, true);
                break;
            case DslAbilityId.BulletTime:
                if (active) DslBulletTime.Begin(world);
                else DslBulletTime.End(world);
                break;
        }
    }
}
