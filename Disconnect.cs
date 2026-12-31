using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace TheMountaineer;

internal sealed class Disconnect : MonoBehaviour
{
    private static readonly Sprite[] frames = new Sprite[4];
    private static readonly float[] pitches = { 1f, .75f, .6f, .35f };
    private static Disconnect? current;
    internal static bool Active => current != null;
    internal static bool Available => EndingRoom.Active || PeakRoute.IsPeakWorld(WorldGeneration.world)
        || DslSequence.ProtocolDestroyed(WorldGeneration.world);

    private float volume;
    private bool paused;
    private double deadline;
    private AudioClip? clip;

    internal static void Install(Harmony h)
    {
        void Hook(string target, string patch, string kind) =>
            PatchSet.Add(h, PatchSet.Method(typeof(PauseHandler), target), typeof(Disconnect), patch, kind);
        Hook(nameof(PauseHandler.Update), nameof(Refresh), "postfix");
        Hook(nameof(PauseHandler.ResetQuitPressed), nameof(ResetButton), "postfix");
        Hook(nameof(PauseHandler.TryQuit), nameof(Press), "prefix");
        Hook(nameof(PauseHandler.TogglePause), nameof(AllowToggle), "prefix");
    }

    private static bool AllowToggle() => !Active;

    private static void Refresh(PauseHandler __instance)
    {
        if (!__instance.isPaused || Active || !Available) return;
        if (!frames[0] || __instance.quitButton.sprite != frames[Mathf.Clamp(__instance.timesQuitPressed, 0, 3)])
            ResetButton(__instance);
    }

    private static void ResetButton(PauseHandler __instance)
    {
        if (Active || !Available) return;
        __instance.timesQuitPressed = 0;
        Show(__instance, 0);
        var tip = __instance.quitButton.GetComponent<UITooltip>();
        tip.skipLocale = true;
        tip.tipName = StoryText.Get("disconnect");
        tip.tipDesc = string.Empty;
    }

    private static void Show(PauseHandler menu, int index)
    {
        if (!frames[index]) frames[index] = WoodenScaffold.Art("disconnect_" + index, 100, Vector2.one * .5f);
        menu.quitButton.color = Color.white;
        menu.quitButton.sprite = frames[index];
    }

    private static bool Press(PauseHandler __instance)
    {
        if (Active) return false;
        if (!Available) return true;
        Refresh(__instance);
        int step = ++__instance.timesQuitPressed;
        if (step < 4)
        {
            PlayerCamera.PlayUISound("selfharmtap", pitches[step - 1]);
            Show(__instance, step);
            return false;
        }

        var screen = new GameObject("Disconnect", typeof(RectTransform), typeof(Canvas), typeof(Image), typeof(GraphicRaycaster));
        var canvas = screen.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = short.MaxValue;
        screen.GetComponent<Image>().color = Color.black;
        current = screen.AddComponent<Disconnect>();
        current.Begin();
        if (TeamDsl.Enabled && TogetherBridge.IsRunning) TeamLife.DisconnectLocal();
        return false;
    }

    private void Begin()
    {
        deadline = Time.realtimeSinceStartupAsDouble + 3;
        volume = EndingRoom.Current?.DisconnectVolume ?? AudioListener.volume;
        paused = AudioListener.pause;
        PlayerCamera.main.body.consciousness = 0;
        AudioListener.volume = 0;
        AudioListener.pause = true;
        var tap = Sound.Play("selfharmtap", Vector2.zero, true, false, null, volume, pitches[3], true, true);
        if (tap) tap.ignoreListenerPause = tap.ignoreListenerVolume = true;
        clip = ExternalAudioLoader.TryLoadWav("Ending/disconnect.wav");
        if (!clip) return;
        var source = gameObject.AddComponent<AudioSource>();
        source.ignoreListenerVolume = source.ignoreListenerPause = true;
        source.volume = volume;
        source.clip = clip;
        source.Play();
    }

    private void LateUpdate()
    {
        PlayerCamera.main.body.consciousness = 0;
        AudioListener.volume = 0;
        if (Time.realtimeSinceStartupAsDouble < deadline) return;
        enabled = false;
        if (TeamDsl.Enabled && TogetherBridge.IsRunning)
        {
            Destroy(gameObject);
            return;
        }
        PlayerCamera.main.ToMainMenu();
    }

    private void OnDestroy()
    {
        current = null;
        AudioListener.pause = paused;
        AudioListener.volume = volume;
        if (TeamDsl.Enabled && TogetherBridge.IsRunning) TeamLife.Spectate();
        else Time.timeScale = 1;
        if (clip) Destroy(clip);
    }
}
