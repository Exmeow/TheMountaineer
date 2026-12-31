using System;
using System.Collections;
using UnityEngine;

namespace TheMountaineer;

internal sealed class PeakShockwaveAudioPlayer : MonoBehaviour
{
    private const int VoicesPerCycle = 4;
    private const float MixHeadroom = 0.31622777f;
    private const float ShockwaveGain = 2f;
    private const double DspLead = 0.025;
    private readonly AudioSource[] voices = new AudioSource[2 * VoicesPerCycle];
    private readonly AudioLowPassFilter[] filters = new AudioLowPassFilter[2 * VoicesPerCycle];
    private readonly AudioClip[] normal = new AudioClip[4], harmonic = new AudioClip[3], percussion = new AudioClip[3];
    private AudioClip bassNote = null!, bassNoise = null!;
    private int cycle = -1;
    private bool crossed200m, useHarmonic;
    private float mixGain, cutoff;
    private readonly AudioClip?[] stems = new AudioClip?[2 * VoicesPerCycle];
    private readonly double[] stemStartTimes = new double[2 * VoicesPerCycle];
    private bool playbackEnabled;
    private float playbackRate;

    internal IEnumerator Load()
    {
        IEnumerator Variants(string prefix, AudioClip[] clips)
        {
            for (int i = 0; i < clips.Length; i++)
                yield return ExternalAudioLoader.LoadVorbis($"Shockwave/{prefix}{i + 1:00}.ogg", clip => clips[i] = clip);
        }
        yield return Variants("blow", normal);
        yield return Variants("harmonic", harmonic);
        yield return Variants("perc", percussion);
        yield return ExternalAudioLoader.LoadVorbis("Shockwave/bassNote.ogg", clip => bassNote = clip);
        yield return ExternalAudioLoader.LoadVorbis("Shockwave/bassNoise.ogg", clip => bassNoise = clip);

        for (int i = 0; i < voices.Length; ++i)
        {
            var voice = new GameObject("EMP shockwave voice");
            voice.transform.SetParent(transform, false);
            var source = voices[i] = voice.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.mute = true;
            source.spatialBlend = 0f;
            source.dopplerLevel = 0f;
            filters[i] = voice.AddComponent<AudioLowPassFilter>();
            filters[i].lowpassResonanceQ = 1f;
            var room = voice.AddComponent<AudioReverbFilter>();
            room.reverbPreset = AudioReverbPreset.User;
            room.dryLevel = 0f;
            room.room = -2000f;
            room.decayTime = 1.35f;
            room.reflectionsDelay = 0.03f;
            room.reverbDelay = 0.03f;
        }
    }

    internal void Tick(WorldGeneration world, Body body, byte[] wall)
    {
        int sequence = PeakEmp.CrestSequence;
        if (sequence < cycle) Reset();
        float metres = PeakEmp.BodyMetres(world, body);
        crossed200m |= metres > PeakEmp.HarmonicUnlockMetres;
        bool sheltered = PeakEmp.IsSheltered(metres, body, wall);
        float gain = PeakEmp.AudioGainAt(metres) * MixHeadroom * ShockwaveGain * (sheltered ? 0.58f : 1f);
        float lowpass = sheltered ? 1150f : 22000f;
        float targetRate = DslBulletTime.IsApplying ? DslProgress.BulletRate : 1f;
        float compensation = 1f;
        if ((DslBulletTime.IsApplying || DslBulletTime.VisualAmount > 0f) &&
            world.soundMixerGroup.audioMixer.GetFloat("GlobalPitch", out float pitch) && pitch > 0f)
            compensation = targetRate / pitch;
        float blend = cycle < 0 ? 1f : 1f - Mathf.Exp(-Time.unscaledDeltaTime / 0.025f);
        mixGain = Mathf.Lerp(mixGain, gain, blend);
        cutoff = Mathf.Lerp(cutoff, lowpass, blend);
        for (int i = 0; i < voices.Length; ++i)
        {
            voices[i].outputAudioMixerGroup = world.soundMixerGroup;
            voices[i].volume = mixGain;
            voices[i].pitch = compensation;
            filters[i].cutoffFrequency = cutoff;
        }
        bool newCycle = sequence != cycle;
        if (newCycle)
        {
            if (cycle >= 0 && crossed200m) useHarmonic = true;
            cycle = sequence;
            SelectCycle();
        }

        float rate = targetRate;
        if (Time.timeScale != rate || PauseHandler.paused)
        {
            if (playbackEnabled) StopPlayback();
            return;
        }

        bool resuming = !playbackEnabled || rate != playbackRate;
        if (!resuming && !newCycle) return;
        playbackEnabled = true;
        playbackRate = rate;

        double dspTime = AudioSettings.dspTime;
        int slot = (cycle & 1) * VoicesPerCycle;
        int begin = resuming ? 0 : slot;
        int end = resuming ? voices.Length : slot + VoicesPerCycle;
        for (int i = begin; i < end; ++i) ScheduleStem(i, dspTime, dspTime + DspLead);
    }

    private void SelectCycle()
    {
        int slot = (cycle & 1) * VoicesPerCycle;
        double start = (double)cycle * PeakEmp.Period + PeakEmp.Period - (useHarmonic ? 5.990175 : 5.900477);
        var impacts = useHarmonic ? harmonic : normal;
        Select(slot, impacts[UnityEngine.Random.Range(0, impacts.Length)], 0.0);
        Select(slot + 1, percussion[UnityEngine.Random.Range(0, percussion.Length)], 0.061703);
        Select(slot + 2, bassNote, useHarmonic ? 0.079233 : 0.161917);
        Select(slot + 3, useHarmonic ? null : bassNoise, 0.16182);

        void Select(int index, AudioClip? clip, double offset)
        {
            stems[index] = clip;
            stemStartTimes[index] = start + offset;
        }
    }

    private void ScheduleStem(int index, double dspTime, double earliest)
    {
        var source = voices[index];
        source.Stop();
        var clip = source.clip = stems[index];
        if (!clip) return;

        double start = DslProgress.DspStart(dspTime, PeakEmp.ClockTime, stemStartTimes[index], playbackRate);
        double playAt = Math.Max(start, earliest);
        double sample = DslProgress.Sample(playAt, start, playbackRate, clip!.frequency);
        if (sample >= clip.samples) return;
        source.timeSamples = (int)sample;
        source.mute = false;
        source.PlayScheduled(playAt);
    }

    private void StopPlayback()
    {
        foreach (var voice in voices)
        {
            voice.mute = true;
            voice.Stop();
        }
        playbackEnabled = false;
    }

    internal void Reset()
    {
        if (cycle < 0) return;
        StopPlayback();
        foreach (var voice in voices) voice.clip = null;
        Array.Clear(stems, 0, stems.Length);
        cycle = -1;
        crossed200m = useHarmonic = false;
    }

    private void OnDestroy()
    {
        foreach (var clip in normal) Destroy(clip);
        foreach (var clip in harmonic) Destroy(clip);
        foreach (var clip in percussion) Destroy(clip);
        Destroy(bassNote);
        Destroy(bassNoise);
    }
}
