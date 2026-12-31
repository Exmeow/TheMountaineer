using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace TheMountaineer;

internal static class DslAudio
{
    private const float InnerRange = 4f, OuterRange = 96f;
    internal static AudioClip Sensor { get; private set; } = null!;
    internal static AudioClip? Beep { get; private set; }
    internal static AudioClip? Panel { get; private set; }
    internal static AudioClip? Processing { get; private set; }
    internal static AudioClip? MetadataLoop { get; private set; }
    internal static AudioClip? Success { get; private set; }
    internal static AudioClip? Off { get; private set; }
    internal static AudioClip? BulletStart, BulletEnd;
    internal static AudioSource? PlayBullet(WorldGeneration world, bool enabled) =>
        PlayOneShot(world, enabled ? BulletStart : BulletEnd, true);

    internal static AudioClip? Hack { get; private set; }
    internal static AudioClip? Dialogue { get; private set; }
    internal static AudioClip? HackComplete { get; private set; }
    internal static AudioSource? PlayDialogue(WorldGeneration world, bool cleanup = true) => PlayOneShot(world, Dialogue, cleanup);
    internal static AudioSource? PlayHackComplete(WorldGeneration world) => PlayOneShot(world, HackComplete, true);
    internal static IEnumerator Load()
    {
        Sensor = ExternalAudioLoader.TryLoadWav(Path.Combine("DSL", "sensor.wav")) ?? throw new InvalidDataException("DSL/sensor.wav");
        Hack = ExternalAudioLoader.TryLoadWav(Path.Combine("DSL", "hack.wav"));
        Processing = ExternalAudioLoader.TryLoadWav(Path.Combine("DSL", "processing.wav"));
        Success = ExternalAudioLoader.TryLoadWav(Path.Combine("DSL", "success.wav"));
        Off = ExternalAudioLoader.TryLoadWav(Path.Combine("DSL", "off.wav"));
        BulletStart = ExternalAudioLoader.TryLoadWav(Path.Combine("DSL", "bullet_time_start.wav"));
        BulletEnd = ExternalAudioLoader.TryLoadWav(Path.Combine("DSL", "bullet_time_end.wav"));
        yield return ExternalAudioLoader.LoadVorbis("DSL/beep.ogg", clip => Beep = clip);
        yield return ExternalAudioLoader.LoadVorbis("DSL/beep_loop.ogg", clip => Panel = clip);
        Dialogue = ExternalAudioLoader.TryLoadWav(Path.Combine("DSL", "dialogue.wav"));
        yield return ExternalAudioLoader.LoadVorbis("DSL/hack_complete.ogg", clip => HackComplete = clip);
        yield return ExternalAudioLoader.LoadVorbis("DSL/processing.ogg", clip => MetadataLoop = clip);
    }

    internal static float Gain(float distance)
    {
        float remaining = 1f - Mathf.InverseLerp(InnerRange, OuterRange, distance);
        return remaining * remaining;
    }

    internal static void UpdateBeep(AudioSource source, Vector2 relative)
    {
        source.volume = Gain(relative.magnitude);
        source.panStereo = Mathf.Clamp(relative.x / Mathf.Max(InnerRange, relative.magnitude), -1f, 1f);
    }

    internal static void PlayCargoRinging(WorldGeneration world)
    {
        var clip = Resources.Load<AudioClip>("Sounds/blueheartsfx");
        const float flashCue = 5f;
        var go = new GameObject("DSL cargo ringing");
        go.transform.SetParent(world.transform, false);
        var source = go.AddComponent<AudioSource>();
        source.clip = clip;
        source.bypassReverbZones = true;
        source.timeSamples = Mathf.RoundToInt(flashCue * clip.frequency);
        source.Play();
        go.AddComponent<PlayedSound>();
    }

    internal static AudioSource? PlayHack(WorldGeneration world)
    {
        if (!Hack) return null;
        var go = new GameObject("DSL hack sound");
        go.transform.SetParent(world.transform, false);
        var source = go.AddComponent<AudioSource>();
        source.clip = Hack;
        source.loop = false;
        source.outputAudioMixerGroup = world.soundMixerGroup;
        source.Play();
        go.AddComponent<PlayedSound>();
        return source;
    }

    internal static AudioSource? EnsurePanelLoop(WorldGeneration world)
    {
        var existing = world.transform.Find("DSL panel sound");
        var source = existing ? existing!.GetComponent<AudioSource>() : null;
        if (!source)
        {
            var go = new GameObject("DSL panel sound");
            go.transform.SetParent(world.transform, false);
            source = go.AddComponent<AudioSource>();
            source.loop = true;
            source.volume = 0f;
            source.outputAudioMixerGroup = null;
        }
        if (!source!.clip && Panel) source.clip = Panel;
        if (source.clip && !source.isPlaying) source.Play();
        return source;
    }

    internal static AudioSource? PlayProcessing(WorldGeneration world) => PlayOneShot(world, Processing, false);
    internal static AudioSource? PlaySuccess(WorldGeneration world) => PlayOneShot(world, Success, true);
    internal static AudioSource? PlayOff(WorldGeneration world) => PlayOneShot(world, Off, true);

    private static AudioSource? PlayOneShot(WorldGeneration world, AudioClip? clip, bool cleanup)
    {
        if (!clip) return null;
        var go = new GameObject("DSL ability sound");
        go.transform.SetParent(world.transform, false);
        var source = go.AddComponent<AudioSource>();
        source.clip = clip;
        source.loop = false;
        source.outputAudioMixerGroup = null;
        source.Play();
        if (cleanup) go.AddComponent<PlayedSound>();
        return source;
    }

}
