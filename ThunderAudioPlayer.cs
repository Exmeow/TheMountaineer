using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;

namespace TheMountaineer;

internal sealed class ThunderAudioPlayer : MonoBehaviour
{
    private const int MaximumVoices = 2;
    private const float LateCueTolerance = 0.75f;
    private readonly AudioSource[] voices = new AudioSource[MaximumVoices];
    private readonly AudioClip?[] clips = new AudioClip[3];
    private readonly List<ScheduledCue> pending = new List<ScheduledCue>(MaximumVoices);
    private bool initialized;
    private int currentSeed;
    private int farASlot, farBSlot, nearSlot;
    private float previousAnimTime;
    private float nextFarTime = float.NegativeInfinity;
    private float nextNearTime = float.NegativeInfinity;

    private readonly struct ScheduledCue
    {
        public readonly ThunderCue Cue;
        public readonly float PlayAt;
        public ScheduledCue(ThunderCue cue) { Cue = cue; PlayAt = cue.EventTime + cue.Delay; }
    }

    internal void Initialize()
    {
        for (int i = 0; i < voices.Length; i++)
        {
            voices[i] = gameObject.AddComponent<AudioSource>();
            voices[i].playOnAwake = false;
            voices[i].loop = false;
            voices[i].spatialBlend = 0f;
            voices[i].dopplerLevel = 0f;
        }

        StartCoroutine(ExternalAudioLoader.LoadVorbis("Thunder/far_large_thunder.ogg", clip => clips[(int)ThunderClipKind.FarLarge] = clip));
        StartCoroutine(ExternalAudioLoader.LoadVorbis("Thunder/thunder1.ogg", clip => clips[(int)ThunderClipKind.NearShort] = clip));
        StartCoroutine(ExternalAudioLoader.LoadVorbis("Thunder/thunder2.ogg", clip => clips[(int)ThunderClipKind.NearWide] = clip));
    }

    internal void Tick(SkyEnvironment env, int weatherSeed, float animTime, AudioMixerGroup? output)
    {
        if (TogetherBridge.IsClient && !SkySystem.HasHostSync)
        {
            Suspend();
            return;
        }

        for (int i = 0; i < voices.Length; i++) voices[i].outputAudioMixerGroup = output;
        if (!initialized || weatherSeed != currentSeed || animTime < previousAnimTime - 0.25f)
        {
            ResetSequence(env, weatherSeed, animTime);
            return;
        }

        ProcessChannel(env.Lightning.FarA, ThunderChannel.FarA, env, weatherSeed, ref farASlot, animTime);
        ProcessChannel(env.Lightning.FarB, ThunderChannel.FarB, env, weatherSeed, ref farBSlot, animTime);
        ProcessChannel(env.Lightning.Near, ThunderChannel.Near, env, weatherSeed, ref nearSlot, animTime);
        previousAnimTime = animTime;
        PlayDue(animTime);
    }

    internal void Reset()
    {
        Suspend();
        initialized = false;
        currentSeed = 0;
        nextFarTime = float.NegativeInfinity;
        nextNearTime = float.NegativeInfinity;
    }

    internal void Suspend()
    {
        foreach (var source in voices) source.Stop();
        pending.Clear();
    }

    private void ResetSequence(SkyEnvironment env, int weatherSeed, float animTime)
    {
        Suspend();
        currentSeed = weatherSeed;
        farASlot = env.Lightning.FarA.Slot;
        farBSlot = env.Lightning.FarB.Slot;
        nearSlot = env.Lightning.Near.Slot;
        previousAnimTime = animTime;
        nextFarTime = float.NegativeInfinity;
        nextNearTime = float.NegativeInfinity;
        initialized = true;
    }

    private void ProcessChannel(LightningFlash flash, ThunderChannel channel, SkyEnvironment env, int seed, ref int lastSlot, float animTime)
    {
        if (flash.Slot <= lastSlot) return;
        lastSlot = flash.Slot;
        if (!flash.Triggered || !ThunderAudioRules.TryCreateCue(seed, flash.Slot, channel, flash.EventTime, flash.X,
                env.Storm, env.AtmDensity, env.Cloud.SeaFactor, env.Cloud.BelowStorm, env.Layer, out var cue))
            return;

        if (cue.IsNear)
        {
            if (cue.EventTime < nextNearTime) return;
            nextNearTime = cue.EventTime + cue.Delay + cue.Cooldown;
        }
        else
        {
            if (cue.EventTime < nextFarTime) return;
            nextFarTime = cue.EventTime + cue.Delay + cue.Cooldown;
        }
        if (cue.EventTime + cue.Delay < animTime - LateCueTolerance || pending.Count + CountPlayingVoices() >= MaximumVoices)
            return;
        pending.Add(new ScheduledCue(cue));
    }

    private int CountPlayingVoices()
    {
        int count = 0;
        foreach (var source in voices) if (source.isPlaying) count++;
        return count;
    }

    private void PlayDue(float animTime)
    {
        while (pending.Count > 0)
        {
            int earliest = 0;
            for (int i = 1; i < pending.Count; i++)
                if (pending[i].PlayAt < pending[earliest].PlayAt) earliest = i;
            ScheduledCue scheduled = pending[earliest];
            if (scheduled.PlayAt > animTime) return;
            pending.RemoveAt(earliest);

            AudioSource? source = null;
            foreach (var candidate in voices)
                if (!candidate.isPlaying) { source = candidate; break; }
            if (source == null) continue;

            var clip = clips[(int)scheduled.Cue.Clip];
            if (clip == null) continue;
            source.clip = clip;
            source.volume = scheduled.Cue.Volume;
            source.pitch = scheduled.Cue.Pitch;
            source.panStereo = scheduled.Cue.Pan;
            source.Play();
        }
    }

    private void OnDestroy()
    {
        Suspend();
        foreach (var source in voices) Destroy(source);
        foreach (var clip in clips) if (clip != null) Destroy(clip);
    }
}
