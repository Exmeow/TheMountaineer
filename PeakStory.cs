using System.Collections.Generic;
using UnityEngine;

namespace TheMountaineer;

internal sealed class PeakStory
{
    private static PeakStory? current;
    private readonly Queue<string> messages = new();
    private readonly AudioSource wind, farewell;
    private DslDialogueEffect? radio;
    private bool arrived, warned, directed, critical, recovered, crossed, paused;
    private bool monologue;
    internal static bool HasPriority => current is { } story && (story.monologue || story.recovered ||
        story.radio?.IsFinished == false || story.messages.Count > 0);
    private float gap = 0.8f;

    private PeakStory(WorldGeneration world)
    {
        wind = Source(world, "summit_wind", true);
        wind.volume = 0f;
        wind.outputAudioMixerGroup = world.soundMixerGroup;
        farewell = Source(world, "EMP_end", false);
    }

    internal static AudioSource Source(WorldGeneration world, string name, bool loop)
    {
        var go = new GameObject("Peak " + name);
        go.transform.SetParent(world.transform, false);
        var source = go.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = loop;
        source.bypassReverbZones = true;
        source.clip = PeakWorld.Music[name];
        return source;
    }

    internal static void Unload(AudioSource source)
    {
        if (!source) return;
        source.Stop();
        Object.Destroy(source.gameObject);
    }

    internal static void Release()
    {
        SummitFilm.Release();
        if (current == null) return;
        current.radio?.Dispose();
        Unload(current.wind);
        Unload(current.farewell);
        current = null;
    }

    internal static void LastStand()
    {
        var story = current ??= new PeakStory(WorldGeneration.world);
        story.messages.Clear();
        story.radio?.Clear();
        story.recovered = true;
        story.critical = true;
        story.gap = 0.6f;
    }

    internal static void Tick()
    {
        var world = WorldGeneration.world;
        var camera = PlayerCamera.main;
        if (!PeakRoute.IsPeakWorld(world) || !world.worldExists || world.generatingWorld || !camera || !camera.body)
        {
            if (current != null) Release();
            return;
        }
        if (!camera.body.alive && !(TogetherBridge.IsRunning && TeamEnding.InFlight)) { Release(); return; }
        (current ??= new PeakStory(world)).Update(world, camera, camera.body);
    }

    internal static float WindGain(float metres) => (Mathf.Pow(10f, Mathf.InverseLerp(450f, 500f, metres)) - 1f) / 9f;

    internal static bool NeedsDirection(float metres, float offsetMetres) =>
        metres > 175f && metres < 250f && Mathf.Abs(offsetMetres) > 75f;

    private void Mix(float metres, float elapsed)
    {
        float gain = WindGain(metres) * (1f - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(18.013f, 30.013f, elapsed)));
        wind.volume = Mathf.MoveTowards(wind.volume, gain, Time.unscaledDeltaTime * 0.32f);
        if (wind.volume > 0 && !wind.isPlaying) wind.Play();
        if (wind.volume == 0 && wind.isPlaying) wind.Stop();
        farewell.volume = MusicManager.main.origVolume * (1f - Mathf.Clamp01(elapsed / 1.4f));
    }

    private void Pause(bool value)
    {
        if (paused == value) return;
        paused = value;
        if (value) { wind.Pause(); farewell.Pause(); }
        else { wind.UnPause(); farewell.UnPause(); }
    }

    private void Queue(string key)
    {
        foreach (string message in StoryText.Admin[key]) messages.Enqueue(message);
    }

    private void Update(WorldGeneration world, PlayerCamera camera, Body body)
    {
        float metres = PeakEmp.BodyMetres(world, body);
        if (SummitFilm.Active)
        {
            SummitFilm.Tick();
            if (!SummitFilm.Active) return;
            Pause(SummitFilm.Paused);
            if (!paused) Mix(metres, SummitFilm.Elapsed);
            return;
        }
        Pause(PauseHandler.paused);
        if (paused) return;
        Mix(metres, 0);
        if (!crossed && PeakMoodles.Stage >= 4)
        {
            crossed = true;
            farewell.Play();
            messages.Clear();
            radio?.BeginFadeOut();
            Queue("leaveEmp");
        }
        if (!crossed && !warned && PeakEmp.BodyStrength(world, body) > 0)
        {
            warned = true;
            Queue("enterEmp");
        }
        if (!critical && body.isCriticallyDying)
        {
            critical = true;
            Queue("critical");
        }
        if (!(TogetherBridge.IsRunning && TeamEnding.InFlight) && (!body.conscious || camera.lastStandPanel.activeSelf || world.cutsceneActive)) return;
        if (SummitFilm.AtSummit(body, metres))
        {
            radio ??= new DslDialogueEffect(body, camera);
            radio.Clear();
            DslSequence.SilencePlayerTalker(camera);
            SummitFilm.Begin(world, camera, radio);
            return;
        }
        if (recovered)
        {
            recovered = false;
            Queue("lastStand");
        }
        if (radio != null && !radio.IsFinished)
        {
            radio.Tick(Time.unscaledDeltaTime);
            if (radio.IsFinished) gap = (float)DslProgress.DialogueInterLineGap;
            return;
        }
        if (monologue)
        {
            if (body.talker && !body.talker.FinishedTalking()) return;
            monologue = false;
        }
        gap -= Time.unscaledDeltaTime;
        if (gap > 0 || DslAbilities.IsOverseerActive(world)) return;
        if (!arrived)
        {
            arrived = true;
            if (!warned && !crossed && body.talker)
            {
                monologue = true;
                DslSequence.SayStoryLine(body, StoryText.Monologue("peak", body)[0]);
                return;
            }
        }
        if (!crossed && !directed && messages.Count == 0 && NeedsDirection(metres, body.transform.position.x * FlowRules.MetresPerUnit))
        {
            directed = true;
            Queue(body.transform.position.x > 0 ? "directionLeft" : "directionRight");
        }
        if (messages.Count == 0) return;
        string message = messages.Dequeue();
        radio ??= new DslDialogueEffect(body, camera);
        DslSequence.SilencePlayerTalker(camera);
        DslAudio.PlayDialogue(world);
        radio.ShowLine(message, DslProgress.DialogueHoldSeconds(message));
    }
}
