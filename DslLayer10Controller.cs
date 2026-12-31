using System.Collections.Generic;
using UnityEngine;

namespace TheMountaineer;

internal static partial class DslSequence
{
    private static readonly HarmonyLib.AccessTools.FieldRef<Talker, string> TalkerCurrentStringField =
        HarmonyLib.AccessTools.FieldRefAccess<Talker, string>("currentString");

    private sealed class LayerStory
    {
        internal readonly DslProgress Progress = new();
        internal float? BarrierY;
        internal double? Start, NextLine;
        internal DslProtocolDestroyEffect? Effect;
        internal DslDialogueEffect? Dialogue;
        internal int Line;
        internal bool Treating;
        internal bool WaitingGap;
        internal bool RefusalQueued;
        internal int Reply;
        internal bool Replying;
        internal RectTransform? Speech;
        internal Vector3 SpeechScale;
    }

    internal static bool LayerTen(WorldGeneration world) => world && Mode.Active &&
        DslProgress.Stationary(Mode.Selected, world.biomeDepth, PeakRoute.IsPeakWorld(world));

    internal static bool ProtocolDestroyed(WorldGeneration world) => LayerTen(world) &&
        (TeamDsl.Enabled && TogetherBridge.IsRunning ? TeamRoute.Broken :
            runs.TryGetValue(world, out var state) && state.Story?.Progress.Destroyed == true);

    internal static bool SuppressPlayerSpeech(WorldGeneration world)
    {
        if (EndingRoom.Active) return true;
        if (PeakRoute.IsPeakWorld(world)) return PeakStory.HasPriority || SummitFilm.Active;
        return LayerTen(world) && runs.TryGetValue(world, out var state) && state.Story is { } story &&
            (story.Progress.SuppressPlayerSpeech || story.Replying || story.RefusalQueued);
    }

    private static List<string>? scriptedLine;
    internal static bool AllowOrdinaryTalk(Talker __instance) => !PlayerCamera.main ||
        __instance.body != PlayerCamera.main.body || !SuppressPlayerSpeech(WorldGeneration.world);
    internal static bool AllowPlayerTalk(Talker __instance, List<string> __0) =>
        ReferenceEquals(__0, scriptedLine) || AllowOrdinaryTalk(__instance);

    internal static void SayStoryLine(Body body, string line)
    {
        SilencePlayerTalker(PlayerCamera.main);
        scriptedLine = new List<string> { line };
        try { body.talker.Talk(scriptedLine, null, true, true); }
        finally { scriptedLine = null; }
    }

    internal static DslResolutionState ResolutionState(WorldGeneration world) =>
        LayerTen(world) && runs.TryGetValue(world, out var state) ? state.Story?.Progress.Success switch
        {
            true => DslResolutionState.Succeeded,
            false => DslResolutionState.Failed,
            _ => DslResolutionState.Normal
        } : DslResolutionState.Normal;

    internal static bool AllowPod()
    {
        var world = WorldGeneration.world;
        if (!LayerTen(world) || !PlayerCamera.main || !PlayerCamera.main.body || !PlayerCamera.main.body.hasCargo) return true;
        var story = runs.GetOrCreateValue(world).Story ??= new LayerStory();
        if (TeamDsl.Enabled && TogetherBridge.IsRunning)
            return !TeamRoute.Broken && !TeamRoute.HackStart.HasValue && DslAbilities.Resolution < 1f;
        story.Progress.Acquire(DslAbilities.Resolution);
        return story.Progress.AllowPod;
    }

    internal static bool UsePod()
    {
        if (AllowPod()) return true;
        runs.GetOrCreateValue(WorldGeneration.world).Story!.RefusalQueued = true;
        return false;
    }

    private static void ReplyToContact(LayerStory story, Body body)
    {
        if (!story.Replying && !story.RefusalQueued) return;
        if (!body.conscious || !body.talker || PauseHandler.paused) return;
        if (story.Replying && !body.talker.FinishedTalking()) return;
        var lines = StoryText.Monologue("contact", body);
        if (story.Reply < lines.Length) SayStoryLine(body, lines[story.Reply++]);
        else if (story.RefusalQueued)
        {
            story.RefusalQueued = false;
            story.Replying = true;
            SayStoryLine(body, StoryText.Monologue("refuse", body)[0]);
        }
        else story.Replying = false;
    }
    internal static bool UpdateBarrier(RadiationLine __instance)
    {
        var world = WorldGeneration.world;
        if (!LayerTen(world) || !world.worldExists || world.generatingWorld) return true;
        var story = runs.GetOrCreateValue(world).Story ??= new LayerStory();
        if (ProtocolDestroyed(world)) return false;
        if (!story.BarrierY.HasValue)
        {
            if (!BlueHeart.main) return false;
            story.BarrierY = BlueHeart.main.transform.position.y + DslProgress.BarrierOffsetUnits;
        }
        __instance.transform.position = Vector3.up * story.BarrierY.Value;
        if (!__instance.active) __instance.Activate();
        if (!PlayerCamera.main || !PlayerCamera.main.body) return false;
        var body = PlayerCamera.main.body;
        float depth = DslProgress.Exposure(body.transform.position.y, story.BarrierY.Value);
        if (depth > 0)
        {
            body.radiationSickness += depth * Time.deltaTime * 0.03f;
            body.eyeScareTime = 1f;
            PlayerCamera.main.SetIrradiateIntensity(depth * 0.05f);
        }
        return false;
    }

    internal static void SilencePlayerTalker(PlayerCamera camera)
    {
        var talker = camera.body ? camera.body.talker : null;
        if (talker != null)
        {
            TalkerCurrentStringField(talker) = string.Empty;
            if (talker.text) talker.text.text = string.Empty;
            talker.lastStringProgress = -1;
            talker.Skip();
        }
        if (camera.charTalkText) camera.charTalkText.text = string.Empty;
    }

    private static void LockPanel(RunState state, PlayerCamera camera)
    {
        state.PanelInput = camera.woundView.GetComponent<CanvasGroup>() ?? camera.woundView.AddComponent<CanvasGroup>();
        state.WasInteractable = state.PanelInput.interactable;
        state.BlocksPointer = state.PanelInput.blocksRaycasts;
        state.PanelInput.interactable = false;
        state.PanelInput.blocksRaycasts = false;
    }

    private static void TickStory(WorldGeneration world, RunState state)
    {
        var camera = PlayerCamera.main;
        if (!camera || !camera.body) return;
        var story = state.Story ??= new LayerStory();
        if (!story.Speech && camera.charTalkText)
        {
            story.Speech = camera.charTalkText.rectTransform;
            story.SpeechScale = story.Speech.localScale;
            story.Speech.localScale *= 0.72f;
        }
        if (!camera.body.hasCargo) return;
        bool shared = TeamDsl.Enabled && TogetherBridge.IsRunning;
        if (shared && TeamRoute.Broken && !TeamRoute.HackStart.HasValue)
        {
            story.Progress.Acquire(1f);
            story.Progress.Break();
            story.Progress.FinishDialogue();
            return;
        }
        if (shared && !TeamRoute.HackStart.HasValue) return;
        story.Progress.Acquire(shared ? 1f : DslAbilities.Resolution);
        if (story.Progress.AllowPod || state.Started) return;
        if (story.Progress.DialogueFinished)
        {
            ReplyToContact(story, camera.body);
            return;
        }
        if (story.Progress.SuppressPlayerSpeech) SilencePlayerTalker(camera);
        double now = Time.unscaledTimeAsDouble;
        if (story.Effect == null)
        {
            if (!camera.body.alive || !camera.body.conscious ||
                (camera.blindingImage && camera.blindingImage.gameObject.activeInHierarchy && camera.blindingImage.color.a > 0f)) return;
            story.Start ??= shared ? TeamRoute.HackStart : now + 0.6;
            if (now < story.Start) return;
            if (DslAbilities.IsOverseerActive(world)) EndOverseer(world, false);
            if (!camera.woundView.activeSelf) camera.ToggleWoundView(false);
            if (!camera.woundView.activeSelf) return;
            var view = camera.woundView.GetComponent<WoundView>();
            ShowModule(view);
            LockPanel(state, camera);
            if (!shared) story.Start = now;
            state.AbilityView?.SetResolutionBarExternalOverride(true);
            DslAudio.PlayHackComplete(world);
            story.Effect = new DslProtocolDestroyEffect((RectTransform)view.timeTextBottom.transform.parent,
                view.timeTextBar, view.timeTextBottom, state.AbilityView?.ResolutionBarText,
                () =>
                {
                    story.Progress.Break();
                    if (RadiationLine.line)
                    {
                        RadiationLine.line.Deactivate();
                        RadiationLine.line.transform.position = Vector3.up * (world.halfHeight + 100f);
                    }
                },
                () => { Unlock(state); story.NextLine = Time.unscaledTimeAsDouble + 1.0; });
        }
        if (!story.Effect.IsFinished && !story.Effect.Update((float)(now - story.Start!.Value)))
            state.AbilityView?.SetResolutionBarExternalOverride(false);
        if (story.NextLine.HasValue && camera.body.alive) TickDialogue(world, story, camera, now);
    }

    private static string[] Lines => StoryText.Admin["contact"];

    private static IEnumerable<Item> Contents(Item item)
    {
        if (!item.container) yield break;
        foreach (Transform child in item.container.transform)
            if (child.TryGetComponent<Item>(out var nested)) yield return nested;
    }

    private static string TreatmentId(Item item)
    {
        if (!item.TryGetComponent<WaterContainerItem>(out var liquid)) return item.id;
        if (liquid.HasLiquid("procoagulant")) return "bloodcoagulant";
        if (liquid.HasLiquid("woundglue")) return "woundglue";
        return string.Empty;
    }

    internal static bool HasTreatment(Body body) => DslProgress.HasTreatment(body.GetSurfaceInventoryItems(), TreatmentId, Contents);

    private static void TickDialogue(WorldGeneration world, LayerStory story, PlayerCamera camera, double now)
    {
        story.Dialogue?.Tick(Time.unscaledDeltaTime);
        if (now < story.NextLine) return;
        var body = camera.body;
        var dialogue = story.Dialogue ??= new DslDialogueEffect(body, camera);
        if (story.Treating && !dialogue.IsAnimating)
        {
            float rate = body.bloodToLiters(body.totalBleedSpeed * body.bloodScale) * 60f;
            if (DslProgress.WaitForTreatment(rate, HasTreatment(body))) return;
            story.Treating = false;
            dialogue.BeginFadeOut();
        }
        if (!dialogue.IsFinished) return;
        if (story.Line == Lines.Length)
        {
            story.NextLine = null;
            story.WaitingGap = false;
            story.Progress.FinishDialogue();
            story.Replying = true;
            dialogue.Dispose();
            story.Dialogue = null;
            return;
        }
        if (story.Line > 0 && !story.WaitingGap)
        {
            story.WaitingGap = true;
            story.NextLine = now + DslProgress.DialogueInterLineGap;
            return;
        }
        story.WaitingGap = false;
        DslAudio.PlayDialogue(world);
        story.Treating = story.Line == 1 && HasTreatment(body);
        if (story.Treating) dialogue.ShowPersistentLine(StoryText.Admin["treatment"][0]);
        else dialogue.ShowLine(Lines[story.Line], DslProgress.DialogueHoldSeconds(Lines[story.Line]));
        story.Line++;
    }

    private static void EndStory(RunState state)
    {
        if (state.Story?.Speech != null) state.Story.Speech.localScale = state.Story.SpeechScale;
        state.Story?.Dialogue?.Dispose();
        state.Story?.Effect?.Finish();
        state.AbilityView?.SetResolutionBarExternalOverride(false);
        state.Story = null;
    }
}
