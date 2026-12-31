using HarmonyLib;
using UnityEngine;
using Speed = PlayerCamera.SpeedType;

namespace TheMountaineer;

internal static class DslBulletTime
{
    private static WorldGeneration? owner;
    private static int layer;
    internal static bool IsActive => owner != null;
    internal static bool IsApplying { get; private set; }
    internal static float VisualAmount { get; private set; }
    internal static float VisualPhase { get; private set; }
    internal static bool Owns(WorldGeneration world) => IsActive && owner == world;
    internal static bool Eligible(WorldGeneration world) => DslAbilities.CanObserve(world) && (!TogetherBridge.IsRunning || TeamDsl.Enabled) &&
        !PlayerCamera.main.body.sleeping && !PlayerCamera.main.body.isDying && !PlayerCamera.main.body.isCriticallyDying;

    internal static void Install(Harmony h)
    {
        var speed = PatchSet.Method(typeof(PlayerCamera), "SetTimeScale");
        PatchSet.Add(h, speed, typeof(DslBulletTime), nameof(AllowSpeed), "prefix");
        PatchSet.Add(h, speed, typeof(DslBulletTime), nameof(Refresh), "postfix");
        PatchSet.Add(h, PatchSet.Method(typeof(PlayerCamera), "HandleTimescaleIcons"), typeof(DslBulletTime), nameof(Hud), "postfix");
        PatchSet.Add(h, PatchSet.Method(typeof(PlayerCamera), "HandleAmbientSound"), typeof(BulletTimeAudio), nameof(BulletTimeAudio.OverridePitch), "postfix");
    }

    internal static void Begin(WorldGeneration world)
    {
        if (IsActive || (!TogetherBridge.IsRunning && !Eligible(world))) return;
        owner = world;
        layer = world.biomeDepth;
        if (PlayerCamera.main && PlayerCamera.main.curTimeScale is Speed.Fast or Speed.SuperFast)
            PlayerCamera.main.SetTimeScale(Speed.Normal, false, true);
        Refresh();
        DslAudio.PlayBullet(world, true);
    }

    private static bool AllowSpeed(Speed speed) => speed is Speed.Normal or Speed.Paused ||
        (!DslSequence.SpeedLocked && !DslProgress.IgnoreSpeed(IsActive, speed is Speed.Fast or Speed.SuperFast));
    private static void Hud(PlayerCamera __instance)
    {
        if (IsApplying && !PauseHandler.paused) __instance.timescaleText.text = StoryText.Get("speed");
    }

    private static void Refresh()
    {
        if (!IsActive) return;
        var world = owner!;
        bool shared = TogetherBridge.IsRunning;
        if (layer != world.biomeDepth || !Mode.Active || world.generatingWorld ||
            (!shared && (!Eligible(world) || PlayerCamera.main.curTimeScale is Speed.DyingFast or Speed.UnconsciousFast)))
        {
            End(world);
            return;
        }
        var speed = shared ? Speed.Normal : PlayerCamera.main.curTimeScale;
        if (!DslProgress.ApplySpeed(IsActive, !shared && PauseHandler.paused || speed == Speed.Paused, speed == Speed.Slowmo))
        {
            ReleaseTime();
            return;
        }
        IsApplying = true;
        Time.timeScale = DslProgress.BulletRate;
        Time.fixedDeltaTime = 0.004f;
    }

    private static void ReleaseTime()
    {
        if (!IsApplying) return;
        IsApplying = false;
        if (Time.timeScale == DslProgress.BulletRate) Time.timeScale = 1f;
        if (Time.fixedDeltaTime == 0.004f) Time.fixedDeltaTime = 0.02f;
    }

    internal static void End(WorldGeneration world, bool unload = false)
    {
        if (ReferenceEquals(owner, world))
        {
            owner = null;
            ReleaseTime();
            if (!unload && world) DslAudio.PlayBullet(world, false);
        }
        if (unload && !IsActive)
        {
            VisualAmount = VisualPhase = 0f;
            BulletTimeAudio.Restore(world);
        }
    }

    internal static void Tick(WorldGeneration world)
    {
        Refresh();
        if (!IsApplying && VisualAmount <= 0f) return;
        float dt = Time.unscaledDeltaTime;
        VisualAmount = Mathf.MoveTowards(VisualAmount, IsApplying ? 1f : 0f, dt / 0.22f);
        VisualPhase += dt;
        BulletTimeAudio.Update(world);
    }
}
