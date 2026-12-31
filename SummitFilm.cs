using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TheMountaineer;

internal sealed class SummitFilm
{
    internal const float Launch = 35.467091f;
    private const float Countdown = 30.012545f;
    internal static readonly float[] CueTimes =
    {
        0.558f, 4.921636f, 11.467091f, 18.012545f, 22.376182f, 27.830727f,
        Countdown, 31.103455f, 32.194364f, 33.285273f, 34.376182f
    };
    private const float FirstReply = 18.012545f + .45f;
    internal const float Duration = 113f;
    private static SummitFilm? active;
    internal static bool Active => active != null;
    internal static float Elapsed => active?.elapsed ?? 0f;
    internal static bool InFlight => Elapsed >= Launch;
    internal static bool Paused => active?.paused == true;
    private static readonly Action<PlayerCamera> Follow = AccessTools.MethodDelegate<Action<PlayerCamera>>(
        PatchSet.Method(typeof(PlayerCamera), "HandleCameraPosition"));

    private readonly WorldGeneration world;
    private readonly PlayerCamera camera;
    private readonly AudioSource track;
    private AudioSource? dialogue;
    private readonly List<(CanvasGroup group, float alpha, bool interactable, bool blocks, bool added)> hud = new();
    private readonly DslDialogueEffect radio;
    private readonly Vector2 initialView;
    private readonly bool originalListenerPause, originalCursor;
    private float elapsed, lastSample, staleTime;
    private bool paused, silent, returning;
    private int cue = -1, catalogueWidth;
    private Vector2 star;
    private bool watching;

    internal static void Install(Harmony h)
    {
        PatchSet.Add(h, PatchSet.Method(typeof(PlayerCamera), "Update"), typeof(SummitFilm), nameof(FilmCamera), "prefix");
        PatchSet.Add(h, PatchSet.Method(typeof(PlayerCamera), nameof(PlayerCamera.SetTimeScale)), typeof(SummitFilm), nameof(AllowSpeed), "prefix");
        PatchSet.Add(h, AccessTools.PropertyGetter(typeof(PauseHandler), nameof(PauseHandler.disallowPause)),
            typeof(SummitFilm), nameof(AllowFilmPause), "postfix");
    }

    internal static bool AtSummit(Body body, float metres)
    {
        if (TogetherBridge.IsRunning) return TeamEnding.InFlight && SkySystem.CanPlayFilm;
        return StandingAtSummit(body, metres) && SkySystem.CanPlayFilm;
    }

    internal static bool StandingAtSummit(Body body, float metres)
    {
        return body.alive && body.conscious && body.hasCargo && body.grounded && !body.currentClimbable &&
            !body.forceNoMovement && !body.sleeping && Mathf.Abs(body.rb.velocity.y) <= .5f &&
            PeakWorld.OnSummit(body.transform.position.x, metres);
    }

    internal static void Begin(WorldGeneration world, PlayerCamera camera, DslDialogueEffect radio)
    {
        DslSequence.StopAbilities(world);
        if (camera.woundView.activeSelf) camera.ToggleWoundView(false);
        if (camera.craftingPanel.activeSelf) camera.OpenCraftScreen();
        if (camera.itemCustomizer.activeSelf) camera.CloseItemCustomizer();
        if (camera.tradeMenu.activeSelf) camera.ToggleTradeMenu();
        camera.SetTimeScale(PlayerCamera.SpeedType.Normal, false, true);
        active = new SummitFilm(world, camera, radio);
    }

    private SummitFilm(WorldGeneration world, PlayerCamera camera, DslDialogueEffect radio)
    {
        this.world = world;
        this.camera = camera;
        initialView = camera.transform.position;
        originalCursor = Cursor.visible;
        originalListenerPause = AudioListener.pause;
        this.radio = radio;
        foreach (Transform child in camera.mainCanvas.transform)
        {
            if (child == PauseHandler.main.pauseContainer.transform) continue;
            var group = child.GetComponent<CanvasGroup>();
            bool added = !group;
            if (added) group = child.gameObject.AddComponent<CanvasGroup>();
            hud.Add((group, group.alpha, group.interactable, group.blocksRaycasts, added));
            group.blocksRaycasts = group.interactable = false;
        }
        track = PeakStory.Source(world, "earth_warp", false);
        track.ignoreListenerPause = true;
        track.priority = 0;
        track.volume = MusicManager.main.origVolume;
        silent = !track.clip;
        if (!silent) track.PlayScheduled(AudioSettings.dspTime + .05);
        camera.radialOpen = camera.wantsJumpInput = false;
        camera.isFreecam = false;
        camera.dragItem = null;
        camera.dragImage.enabled = false;
        camera.body.crouching = false;
        camera.timeHeldThrow = 0;
        camera.body.moveDir = Vector2.zero;
        camera.body.SetVelocity(Vector2.zero);
        camera.body.forceNoMovement = world.cutsceneActive = true;
        Cursor.visible = false;
        Plugin.Log.LogInfo("登山者：峰顶传送开始。");
    }

    private static void AllowFilmPause(ref bool __result)
    {
        if (active != null && active.world.cutsceneActive && !active.world.generatingWorld &&
            !active.camera.didDeathScreen && !active.camera.selfDestructActive)
            __result = false;
    }

    private static bool AllowSpeed() => !Active;
    private static bool FilmCamera(PlayerCamera __instance)
    {
        if (active == null || active.camera != __instance) return true;
        if (!TogetherBridge.IsRunning && Input.GetKeyDown(KeyBinds.GetBind("pause"))) PauseHandler.TogglePause();
        if (!PauseHandler.paused && !InFlight)
        {
            __instance.body.idleTime = 0f;
            float u = Mathf.SmoothStep(0, 1, Elapsed / 5.6f);
            var target = (Vector2)__instance.body.transform.position + Vector2.up * (Camera.main.orthographicSize * .42f);
            __instance.customLookPos = Vector2.Lerp(active.initialView, target, u);
            Follow(__instance);
        }
        return false;
    }

    private void SyncPause()
    {
        if (paused == PauseHandler.paused) return;
        paused = PauseHandler.paused;
        Cursor.visible = paused;
        if (paused) track.Pause();
        else
        {
            track.volume = MusicManager.main.origVolume;
            track.UnPause();
        }
    }

    private void ApplyClock()
    {
        bool frozen = paused || elapsed >= Launch;
        Time.timeScale = frozen ? 0f : 1f;
        AudioListener.pause = frozen || originalListenerPause;
    }

    internal static void Tick()
    {
        if (active == null || active.returning) return;
        active.SyncPause();
        if (Paused)
        {
            active.ApplyClock();
            if (active.watching) active.camera.body.overrideLookTime = 1f;
        }
        else active.Advance();
    }

    private void Advance()
    {
        float previous = elapsed;
        if (!silent)
        {
            float sample = track.timeSamples / (float)track.clip.frequency;
            float dt = Time.unscaledDeltaTime;
            if (sample > lastSample)
            {
                float predicted = elapsed + dt;
                float error = sample - predicted;
                if (lastSample == 0f || Mathf.Abs(error) > .1f)
                    elapsed = Mathf.Max(elapsed, sample);
                else
                    elapsed = predicted + Mathf.Clamp(error * .12f, -.05f * dt, .05f * dt);
                lastSample = sample;
                staleTime = 0f;
            }
            else if (!track.isPlaying && elapsed > Duration - .25f) elapsed = Duration;
            else if ((staleTime += dt) > 1f)
            {
                Plugin.Log.LogWarning("峰顶音频时钟停止，改用独立演出时钟。");
                track.Stop();
                silent = true;
            }
            else if (lastSample > 0f && track.isPlaying)
                elapsed = Mathf.Max(elapsed, Mathf.Min(elapsed + dt, lastSample + .05f));
        }
        if (silent) elapsed += Time.unscaledDeltaTime;
        ApplyClock();
        if (previous < 1.3f)
        {
            float fade = 1f - Mathf.SmoothStep(0, 1, elapsed / 1.3f);
            foreach (var item in hud)
                if (item.group) item.group.alpha = item.alpha * fade;
        }
        if (elapsed < Launch)
        {
            if (elapsed >= FirstReply) WatchPortal(Camera.main);
            var lines = StoryText.Warp;
            int next = cue;
            while (next + 1 < lines.Length && elapsed >= CueTimes[next + 1]) next++;
            if (next != cue)
            {
                cue = next;
                if (CueTimes[cue] < Countdown)
                {
                    if (dialogue) dialogue!.Play();
                    else dialogue = DslAudio.PlayDialogue(world, cleanup: false);
                }
                radio.ShowPersistentLine(lines[cue]);
            }
            radio.Tick(elapsed - previous);
        }
        else if (previous < Launch)
        {
            radio.Clear();
            StopWatching();
        }
        if (elapsed < Duration) return;
        returning = true;
        if (!TogetherBridge.IsRunning) EndingRoom.Enter(world, camera);
    }

    private void WatchPortal(Camera lens)
    {
        var body = camera.body;
        float turn = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(Launch - .44f, Launch, elapsed));
        Vector2 uv = Vector2.Lerp(FindStar(lens.aspect), new Vector2(.5f, .5f), turn);
        Vector2 point = lens.ViewportToWorldPoint(uv);
        float torsoX = body.limbs[1].transform.position.x;
        if (!watching && body.isRight != (point.x > torsoX)) body.SwitchDir();
        point.x = body.isRight ? Mathf.Max(point.x, torsoX + .02f) : Mathf.Min(point.x, torsoX - .02f);
        body.overrideLookPos = point;
        body.overrideLookTime = 1f;
        watching = true;
    }

    private void StopWatching()
    {
        if (watching && camera && camera.body) camera.body.overrideLookTime = 0f;
        watching = false;
    }

    private static float Hash(int x, int y)
    {
        unchecked
        {
            uint h = (uint)(x+1024)*1664525u + (uint)(y+2048)*1013904223u;
            h ^= h >> 16; h *= 2246822519u; h ^= h >> 13; h *= 3266489917u; h ^= h >> 16;
            return (h & 0xffffffu) / 16777216f;
        }
    }

    private Vector2 FindStar(float aspect)
    {
        int width = Mathf.FloorToInt(316 * aspect + .5f);
        if (width == catalogueWidth) return star;
        catalogueWidth = width;
        float best = float.PositiveInfinity;
        var aim = new Vector2(.75f, .7f);
        for (int x = width / 36; x <= width / 18; x++)
        for (int y = 9; y <= 16; y++)
        {
            if (Hash(x+301,y+77) <= .962f) continue;
            var uv = new Vector2((x*18+3.5f+Mathf.Floor(Hash(x+17,y+5)*12))/width,
                (y*18+3.5f+Mathf.Floor(Hash(x+53,y+89)*12))/316);
            float distance = (uv-aim).sqrMagnitude;
            if (distance >= best || uv.x > .95f || uv.y > .94f) continue;
            star = uv;
            best = distance;
        }
        if (best > .0064f)
        {
            for (int x = width*6/10; x < width*9/10; x++)
            for (int y = 182; y < 280; y++)
            {
                if (Hash(x+13,y+91) < .999f) continue;
                var uv = new Vector2((x+.5f)/width, (y+.5f)/316);
                float distance = (uv-aim).sqrMagnitude;
                if (distance < best) { star = uv; best = distance; }
            }
        }
        return star;
    }

    internal static void Prepare(ref SkyNative.SkyFrame frame)
    {
        Vector2 target = active!.FindStar(frame.Aspect);
        frame.WarpActive = 1;
        frame.WarpTime = Elapsed;
        frame.StarX = target.x;
        frame.StarY = target.y;
    }

    internal static void Prepare(ref SkyNative.EmpFrame frame, Camera lens)
    {
        Vector2 target = active!.FindStar(lens.aspect);
        frame.WarpActive = 1;
        frame.WarpTime = Elapsed;
        frame.Aspect = lens.aspect;
        frame.StarX = target.x;
        frame.StarY = target.y;
        var body = active.camera.body;
        var chest = lens.WorldToViewportPoint(body.cargo ? body.cargo.transform.position : body.transform.position);
        frame.CargoX = chest.x;
        frame.CargoY = chest.y;
    }

    internal static void Release()
    {
        var film = active;
        if (film == null) return;
        active = null;
        Time.timeScale = 1;
        AudioListener.pause = film.originalListenerPause;
        Cursor.visible = film.originalCursor;
        if (film.world) film.world.cutsceneActive = false;
        if (film.camera && film.camera.body) film.camera.body.forceNoMovement = false;
        foreach (var item in film.hud)
        {
            if (!item.group) continue;
            item.group.alpha = item.alpha;
            item.group.interactable = item.interactable;
            item.group.blocksRaycasts = item.blocks;
            if (item.added) Object.Destroy(item.group);
        }
        film.StopWatching();
        if (film.dialogue) Object.Destroy(film.dialogue!.gameObject);
        PeakStory.Unload(film.track);
    }
}
