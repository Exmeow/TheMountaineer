using System.Collections.Generic;
using UnityEngine;

namespace TheMountaineer;

internal static class BulletTimeAudio
{
    private static readonly List<AudioSource> music = new();
    private static readonly Dictionary<AudioSource, (float Base, float Applied)> pitches = new();
    internal static float Factor => Mathf.Lerp(1f, DslProgress.BulletRate, DslBulletTime.VisualAmount);

    internal static void OverridePitch()
    {
        if (DslBulletTime.VisualAmount > 0f) SetMixer(WorldGeneration.world);
    }

    private static void SetMixer(WorldGeneration world)
    {
        if (!world || !world.soundMixerGroup) return;
        float vanilla = Mathf.Lerp(Time.timeScale, 1f, 0.66f);
        world.soundMixerGroup.audioMixer.SetFloat("GlobalPitch", Mathf.Lerp(vanilla, DslProgress.BulletRate, DslBulletTime.VisualAmount));
    }

    internal static void Update(WorldGeneration world)
    {
        if (DslBulletTime.VisualAmount <= 0f) { Restore(world); return; }
        SetMixer(world);
        if (MusicManager.main)
        {
            MusicManager.main.GetComponentsInChildren(true, music);
            foreach (var source in music) Scale(source);
        }
        Scale(world.caveAudio);
        Scale(world.rainLoopSource);
        Scale(world.earthquakeSource);
        if (PlayerCamera.main)
        {
            Scale(PlayerCamera.main.windSource);
            Scale(PlayerCamera.main.underWaterSource);
        }
    }

    private static void Scale(AudioSource source)
    {
        if (!source || source.outputAudioMixerGroup) return;
        float original = source.pitch;
        if (pitches.TryGetValue(source, out var last) && Mathf.Approximately(original, last.Applied)) original = last.Base;
        source.pitch = original * Factor;
        pitches[source] = (original, source.pitch);
    }

    internal static void Restore(WorldGeneration world)
    {
        foreach (var entry in pitches)
            if (entry.Key && Mathf.Approximately(entry.Key.pitch, entry.Value.Applied)) entry.Key.pitch = entry.Value.Base;
        pitches.Clear();
        music.Clear();
        SetMixer(world);
    }
}
