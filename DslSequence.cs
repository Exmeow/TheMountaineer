using System.Runtime.CompilerServices;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheMountaineer;

internal static partial class DslSequence
{
    internal const string SaveField = "theMountaineerDslHealthSystem";
    private static readonly RunSettingBool SavedModule = new(SaveField);
    internal const float FinalFadeSeconds = 8f;
    internal const float EntrySeconds = 3f, BlurSeconds = 3f;
    private const float OpenAt = BlurSeconds, RevealDelay = 1f, UnlockDelay = 2f;
    private const float LoopRampSeconds = 0.08f, AbilityLoopFadeSeconds = 0.25f;
    private static readonly ConditionalWeakTable<WorldGeneration, RunState> runs = new();

    private sealed class RunState
    {
        internal bool Started;
        internal double StartedAt, OpenedAt = -1.0, RevealedAt = -1.0;
        internal double BlurStartedAt = double.NegativeInfinity;
        internal AudioSource? Loop;
        internal DslIntrusionEffect? Intrusion;
        internal bool LoopStarted;
        internal double LoopStartedAt = -1.0;
        internal float AbilityLoopVolume;
        internal Sprite? VanillaFace;
        internal Color BaseFaceColor;
        internal Color VanillaLabelColor;
        internal Vector3 BasePosition;
        internal RectTransform? Module;
        internal Sprite? ModuleFace;
        internal DslAbilityHost? AbilityHost;
        internal DslAbilityPanelView? AbilityView;
        internal DslClockGlitchEffect? ClockGlitch;
        internal DslOverseerEffect? Overseer;
        internal LayerStory? Story;
        internal CanvasGroup? PanelInput;
        internal bool WasInteractable, BlocksPointer;
    }

    internal static void Install(Harmony harmony)
    {
        DslSensor.Install(harmony);
        PatchSet.Add(harmony, PatchSet.Method(typeof(BlueHeart), "Cutscene"), typeof(DslSequence), nameof(OnHeartRise), "prefix");
        foreach (string name in new[] { nameof(PlayerCamera.OpenCraftScreen), nameof(PlayerCamera.ToggleTradeMenu),
                     nameof(PlayerCamera.OpenItemCustomizer), "HandleDragging" })
            PatchSet.Add(harmony, PatchSet.Method(typeof(PlayerCamera), name), typeof(DslSequence), nameof(AllowActions), "prefix");
        PatchSet.Add(harmony, PatchSet.Method(typeof(PlayerCamera), nameof(PlayerCamera.HandleInput)), typeof(DslSequence), nameof(HandleInput), "prefix");
        PatchSet.Add(harmony, PatchSet.Method(typeof(ConsoleScript), "Update"), typeof(DslSequence), nameof(BeforeConsole), "prefix");
        PatchSet.Add(harmony, PatchSet.Method(typeof(ConsoleScript), "Update"), typeof(DslSequence), nameof(AfterConsole), "postfix");
        PatchSet.Add(harmony, PatchSet.Method(typeof(PlayerCamera), nameof(PlayerCamera.ToggleWoundView)), typeof(DslSequence), nameof(AllowHealthToggle), "prefix");
        PatchSet.Add(harmony, PatchSet.Method(typeof(PlayerCamera), nameof(PlayerCamera.ToggleWoundView)), typeof(DslSequence), nameof(AfterHealthToggle), "postfix");
        PatchSet.Add(harmony, PatchSet.Method(typeof(WoundView), "LayerTimerDisplay"), typeof(DslSequence), nameof(ShowModule), "postfix");
        PatchSet.Add(harmony, PatchSet.Method(typeof(WorldGeneration), "OnDestroy"), typeof(DslSequence), nameof(Release), "postfix");
        PatchSet.Add(harmony, PatchSet.Method(typeof(RunSettings), nameof(RunSettings.GetSetting)), typeof(DslSequence), nameof(GetSavedSetting), "prefix");
        PatchSet.Add(harmony, PatchSet.Method(typeof(RunSettings), nameof(RunSettings.GetSetting)), typeof(DslSequence), nameof(GetAbilitySetting), "prefix");
    }

    private static bool GetSavedSetting(string name, ref RunSetting __result)
    {
        if (name != SaveField) return true;
        __result = SavedModule;
        return false;
    }

    private static bool GetAbilitySetting(string name, ref RunSetting __result)
    {
        if (!DslAbilities.HasSetting(name)) return true;
        __result = DslAbilities.Setting(name);
        return false;
    }

    internal static bool IsProgressSetting(string name) => name == SaveField || DslAbilities.HasSetting(name);

    internal static bool HasModule(WorldGeneration world) => world && Mode.Selected &&
        WorldGeneration.runSettings.TryGetValue(SaveField, out var value) && value is true;

    internal static void Restore(WorldGeneration world)
    {
        if (world && Mode.Selected) WorldGeneration.runSettings[SaveField] = true;
    }

    internal static bool IsPresentationLocked(WorldGeneration world) =>
        EndingRoom.Active ||
        world && runs.TryGetValue(world, out var state) &&
        (state.PanelInput != null || state.Intrusion != null || (state.Started && state.RevealedAt < 0.0)) || InCutscene(world);

    internal static bool InCutscene(WorldGeneration world)
    {
        if (!world || !Mode.Active) return false;
        var camera = PlayerCamera.main;
        return world.cutsceneActive || (camera && camera.body && (camera.body.forceNoMovement ||
            (camera.lastStandPanel && camera.lastStandPanel.activeSelf))) ||
            (runs.TryGetValue(world, out var state) && (state.Started || state.Story?.Effect?.IsUnlocked == false));
    }

    private static void OnHeartRise() => StopAbilities(WorldGeneration.world);

    internal static void StopAbilities(WorldGeneration world)
    {
        if (!world || !Mode.Active) return;
        DslAbilities.CancelHoldSound(world);
        DslAbilities.SetClockActive(world, false, false);
        DslBulletTime.End(world, unload: true);
        EndOverseer(world, false);
        GetAbilityView(world)?.OnHealthPanelClosed();
    }

    internal static DslAbilityPanelView? GetAbilityView(WorldGeneration world) =>
        world && runs.TryGetValue(world, out var state) ? state.AbilityView : null;

    internal static DslClockGlitchEffect? GetClockGlitch(WorldGeneration world) =>
        world && runs.TryGetValue(world, out var state) ? state.ClockGlitch : null;

    internal static DslOverseerEffect? GetOverseer(WorldGeneration world) =>
        world && runs.TryGetValue(world, out var state) ? state.Overseer : null;

    private static bool AllowActions() => !DslAbilities.IsOverseerActive(WorldGeneration.world);

    private static bool BeforeConsole(ConsoleScript __instance, out Vector2? __state)
    {
        __state = AllowActions() ? null : __instance.freecamPos;
        return !EndingPrompt.Open;
    }

    private static void AfterConsole(ConsoleScript __instance, Vector2? __state)
    {
        if (__state.HasValue && !AllowActions()) __instance.freecamPos = __state.Value;
    }

    private static void LockBody(PlayerCamera camera)
    {
        camera.radialOpen = false;
        camera.wantsJumpInput = false;
        camera.timeHeldThrow = 0f;
        camera.body.moveDir = Vector2.zero;
        camera.body.crouching = false;
        camera.body.eyeCloseTime = Mathf.Max(camera.body.eyeCloseTime, 0.15f);
    }

    private static bool HandleInput(PlayerCamera __instance)
    {
        if (EndingPrompt.Open)
        {
            __instance.body.moveDir = Vector2.zero;
            if ((!EndingPrompt.ReadingNews || PauseHandler.paused) && Input.GetKeyDown(KeyBinds.GetBind("pause"))) PauseHandler.TogglePause();
            return false;
        }
        var world = WorldGeneration.world;
        if (world && runs.TryGetValue(world, out var state) && state.Story?.Effect?.IsUnlocked == false)
        {
            if (__instance.body) __instance.body.moveDir = Vector2.zero;
            return false;
        }
        if (AllowActions()) return true;
        if (__instance.body) LockBody(__instance);
        var console = ConsoleScript.instance;
        if (console && console.active) return false;
        if (Input.GetKeyDown(KeyBinds.GetBind("pause"))) PauseHandler.TogglePause();
        if (!PauseHandler.paused && console)
        {
            static float Held(string action, KeyCode key, KeyCode arrow) =>
                Input.GetKey(key) || Input.GetKey(arrow) || Input.GetKey(KeyBinds.GetBind(action)) ? 1f : 0f;
            var direction = new Vector2(
                Held("right", KeyCode.D, KeyCode.RightArrow) - Held("left", KeyCode.A, KeyCode.LeftArrow),
                Held("up", KeyCode.W, KeyCode.UpArrow) - Held("down", KeyCode.S, KeyCode.DownArrow));
            console.freecamPos += direction.normalized * (60f * Time.unscaledDeltaTime);
        }
        ClampCamera(WorldGeneration.world);
        return false;
    }

    private static void ClampCamera(WorldGeneration world)
    {
        var console = ConsoleScript.instance;
        var lens = Camera.main;
        if (!console || !lens) return;
        float x = Mathf.Max(0f, world.halfWidth - lens.orthographicSize * lens.aspect);
        float y = Mathf.Max(0f, world.halfHeight - lens.orthographicSize);
        console.freecamPos = new Vector2(Mathf.Clamp(console.freecamPos.x, -x, x), Mathf.Clamp(console.freecamPos.y, -y, y));
    }

    internal static void BeginOverseer(WorldGeneration world)
    {
        if (!DslAbilities.CanActivate(world, DslAbilityId.Overseer) || !runs.TryGetValue(world, out var state) ||
            state.AbilityView == null || state.Overseer?.IsActive == true) return;
        var camera = PlayerCamera.main;
        var view = state.AbilityView;
        var canvas = camera.woundView.GetComponentInParent<Canvas>().rootCanvas;
        state.Overseer ??= new DslOverseerEffect(canvas, DslAbilities.Overseer, () => EndOverseer(world, true),
            () => view.IsOpen ? view.GetNodeWorldPosition(DslAbilityId.Overseer) : null);
        var start = view.GetNodeWorldPosition(DslAbilityId.Overseer);
        if (camera.tradeMenu.activeSelf) camera.ToggleTradeMenu();
        if (camera.itemCustomizer.activeSelf) camera.CloseItemCustomizer();
        if (camera.craftingPanel.activeSelf) camera.OpenCraftScreen();
        if (camera.woundView.activeSelf) camera.ToggleWoundView(false);
        state.Overseer.BeginActive(start);
        if (TeamDsl.Enabled && TogetherBridge.IsClient) TeamDsl.Toggle(DslAbilityId.Overseer, true);
        view.SetSuppressedNode(DslAbilityId.Overseer);
        DslAudio.PlaySuccess(world);
        camera.isFreecam = true;
        if (ConsoleScript.instance) ConsoleScript.instance.freecamPos = camera.transform.position;
        LockBody(camera);
    }

    internal static void EndOverseer(WorldGeneration world, bool reopen)
    {
        var effect = GetOverseer(world);
        if (effect == null || !effect.IsActive) return;
        var camera = PlayerCamera.main;
        reopen &= DslAbilities.CanObserve(world);
        if (camera)
        {
            camera.isFreecam = false;
            camera.radialOpen = false;
            if (camera.body)
            {
                var position = camera.body.transform.position;
                position.z = camera.transform.position.z;
                camera.transform.position = position;
                if (camera.body.eyeCloseTime <= 0.25f) camera.body.eyeCloseTime = 0f;
            }
        }
        if (TeamDsl.Enabled && TogetherBridge.IsClient) TeamDsl.Toggle(DslAbilityId.Overseer, false);
        effect.BeginDeactivate(returnToRing: reopen, triggerFlash: true);
        var view = GetAbilityView(world);
        if (!reopen) { view?.SetSuppressedNode(null); return; }
        DslAudio.PlayOff(world);
        if (!camera.woundView.activeSelf) camera.ToggleWoundView(false);
        view?.OpenImmediate();
    }
    internal static void TriggerCoreEffects(WorldGeneration world)
    {
        if (!world || !Mode.Selected) return;
        var state = runs.GetOrCreateValue(world);
        state.BlurStartedAt = Time.timeAsDouble;
        DslAudio.PlayCargoRinging(world);
    }

    internal static void OnCoreConsumed(WorldGeneration world)
    {
        if (!world || !Mode.Selected) return;
        DslAbilities.Reward(world);
        if (TeamDsl.Enabled && TogetherBridge.IsRunning && TeamEnding.Dedicated)
        {
            if (!HasModule(world)) BeginCutscene(world);
            return;
        }
        TriggerCoreEffects(world);
        if (!HasModule(world)) BeginCutscene(world);
    }

    internal static bool Activate(WorldGeneration world)
    {
        if (!world || !Mode.Selected || HasModule(world)) return false;
        TriggerCoreEffects(world);
        BeginCutscene(world);
        return true;
    }

    private static void BeginCutscene(WorldGeneration world)
    {
        var state = runs.GetOrCreateValue(world);
        Restore(world);
        state.Started = true;
        state.StartedAt = Time.timeAsDouble;
        NormalizeSpeed(PlayerCamera.main);
    }

    internal static bool SpeedLocked
    {
        get
        {
            var world = WorldGeneration.world;
            return world && runs.TryGetValue(world, out var state) && state.Started;
        }
    }

    internal static void TickServerSpeed()
    {
        var world = WorldGeneration.world;
        if (!world || !runs.TryGetValue(world, out var state) || !state.Started) return;
        if (Time.timeAsDouble - state.StartedAt >= OpenAt + RevealDelay + UnlockDelay)
            state.Started = false;
        else NormalizeSpeed(null);
    }

    private static void NormalizeSpeed(PlayerCamera? camera)
    {
        if (Time.timeScale == 0f || Time.timeScale == 1f) return;
        if (camera && !TogetherBridge.IsRunning) camera!.SetTimeScale(PlayerCamera.SpeedType.Normal, false, true);
        else if (!TogetherBridge.IsClient) Time.timeScale = 1f;
    }

    internal static float Blur(WorldGeneration world)
    {
        if (!world || !runs.TryGetValue(world, out var state) || double.IsNegativeInfinity(state.BlurStartedAt)) return 0f;
        float remaining = Mathf.Clamp01(1f - (float)((Time.timeAsDouble - state.BlurStartedAt) / BlurSeconds));
        return remaining * remaining;
    }

    internal static void Tick()
    {
        var world = WorldGeneration.world;
        if (!world || !Mode.Selected) return;
        MetadataItem.UpdateAudio(world);
        if (LayerTen(world) && world.worldExists && !world.generatingWorld)
            TickStory(world, runs.GetOrCreateValue(world));
        else if (runs.TryGetValue(world, out var previous) && previous.Story != null)
            EndStory(previous);
        bool hasState = runs.TryGetValue(world, out var state);
        if (!hasState && !HasModule(world)) return;
        state ??= runs.GetOrCreateValue(world);

        double now = Time.timeAsDouble;
        float unscaledDt = Time.unscaledDeltaTime;
        var camera = PlayerCamera.main;
        if (state.Overseer != null)
        {
            if (state.Overseer.IsActive)
            {
                if (!DslAbilities.CanObserve(world)) EndOverseer(world, false);
                else
                {
                    LockBody(camera);
                    ClampCamera(world);
                }
            }
            state.Overseer.Tick(unscaledDt);
            state.AbilityView?.SetSuppressedNode(state.Overseer.IsFloatingNodeVisible ? DslAbilityId.Overseer : null);
        }
        bool panelOpen = camera && camera.woundView && camera.woundView.activeSelf;

        if (state.Started)
            TickCutscene(world, state, camera, now);

        float cutsceneLoopVol = 0f;
        if (state.LoopStarted)
        {
            float loopAge = (float)(Time.unscaledTimeAsDouble - state.LoopStartedAt);
            if (loopAge >= 0f && loopAge < 15f)
            {
                float ramp = Mathf.Clamp01(loopAge / LoopRampSeconds);
                cutsceneLoopVol = ramp * LoopVolume(loopAge);
            }
        }

        bool wantAbilityLoop = DslAbilities.AnyActive(world) && panelOpen;
        float fadeStep = AbilityLoopFadeSeconds > 0f ? unscaledDt / AbilityLoopFadeSeconds : 1f;
        state.AbilityLoopVolume = Mathf.MoveTowards(state.AbilityLoopVolume, wantAbilityLoop ? 1f : 0f, fadeStep);

        if (HasModule(world) && (!state.Started || state.LoopStarted))
        {
            state.Loop = DslAudio.EnsurePanelLoop(world);
            if (state.Loop)
                state.Loop!.volume = Mathf.Max(cutsceneLoopVol, state.AbilityLoopVolume);
        }

        if (state.AbilityView != null)
        {
            if (!panelOpen)
            {
                state.AbilityView.OnHealthPanelClosed();
            }
            else
            {
                bool chromeAllowed = state.Intrusion == null ||
                    (state.RevealedAt >= 0.0 && (float)(now - state.RevealedAt) >= DslIntrusionEffect.LockAt);
                state.AbilityView.SetChromeAllowed(chromeAllowed);
                state.AbilityView.Tick(unscaledDt);
            }
        }

        if (state.ClockGlitch != null && !(DslAbilities.IsClockActive(world) && DslAbilities.HasActiveLayerTimer(world)))
            state.ClockGlitch.SetActive(false);
    }

    private static void TickCutscene(WorldGeneration world, RunState state, PlayerCamera? camera, double now)
    {
        NormalizeSpeed(camera);
        if (state.RevealedAt >= 0.0)
        {
            float revealAge = (float)(now - state.RevealedAt);
            if (state.Intrusion != null && !state.Intrusion.Update(revealAge)) state.Intrusion = null;
            if (!state.LoopStarted && revealAge >= DslIntrusionEffect.LockAt)
            {
                state.LoopStarted = true;
                state.LoopStartedAt = Time.unscaledTimeAsDouble;
                state.Loop = DslAudio.EnsurePanelLoop(world);
            }
        }

        if (now - state.StartedAt < OpenAt || !camera || !camera!.body) return;
        if (!camera.body.alive || !camera.body.conscious || !world.worldExists || world.generatingWorld || world.cutsceneActive)
        {
            state.Intrusion?.Finish();
            state.Intrusion = null;
            if (!camera.body.alive || state.RevealedAt >= 0.0) state.LoopStarted = true;
            Unlock(state);
            if (!camera.body.alive || state.RevealedAt >= 0.0) state.Started = false;
            else state.OpenedAt = -1.0;
            return;
        }

        if (state.OpenedAt < 0.0)
        {
            if (!camera.woundView.activeSelf) camera.ToggleWoundView();
            if (!camera.woundView.activeSelf) return;
            state.OpenedAt = now;
            LockPanel(state, camera);
        }

        if (state.RevealedAt < 0.0 && now - state.OpenedAt >= RevealDelay)
        {
            state.RevealedAt = now;
            var view = camera.woundView.GetComponent<WoundView>();
            ShowModule(view);
            DslAudio.PlayHack(world);
            if (state.Module && state.VanillaFace && state.ModuleFace)
            {
                var module = state.Module!;
                var label = module.GetChild(view.timeTextBottom.transform.GetSiblingIndex()).GetComponent<TextMeshProUGUI>();
                var face = module.GetComponent<Image>();
                state.AbilityView?.SetChromeAllowed(false);
                state.Intrusion = DslIntrusionEffect.Start(module, face, label, state.VanillaFace!, state.ModuleFace!, state.BaseFaceColor, state.VanillaLabelColor, state.BasePosition);
            }
        }

        if (state.RevealedAt >= 0.0 && now - state.RevealedAt >= UnlockDelay)
        {
            Unlock(state);
            if (state.LoopStarted && state.Intrusion == null)
                state.Started = false;
        }
    }

    internal static float LoopVolume(float age)
    {
        float left = Mathf.Clamp01((15f - age) / 5f);
        return Mathf.Log10(1f + 9f * left);
    }

    private static bool AllowHealthToggle(PlayerCamera __instance)
    {
        var world = WorldGeneration.world;
        if (!AllowActions()) return false;
        return !world || !__instance.body || !__instance.body.alive || !__instance.body.conscious ||
            !runs.TryGetValue(world, out var state) || !state.PanelInput;
    }

    private static void AfterHealthToggle(PlayerCamera __instance)
    {
        var world = WorldGeneration.world;
        if (!world || !__instance || !__instance.woundView) return;
        if (!__instance.woundView.activeSelf && runs.TryGetValue(world, out var state))
            state.AbilityView?.OnHealthPanelClosed();
    }

    private static void Unlock(RunState state)
    {
        if (state.PanelInput)
        {
            state.PanelInput!.interactable = state.WasInteractable;
            state.PanelInput.blocksRaycasts = state.BlocksPointer;
        }
        state.PanelInput = null;
    }

    private static void ShowModule(WoundView __instance)
    {
        var world = WorldGeneration.world;
        if (!world || !Mode.Selected) return;
        var timer = (RectTransform)__instance.timeTextBottom.transform.parent;
        var state = runs.GetOrCreateValue(world);
        if (EndingRoom.Active)
        {
            DslProtocolDestroyEffect.ApplyBlackout(timer, __instance.timeTextBar, __instance.timeTextBottom);
            state.AbilityView?.Dispose();
            state.AbilityView = null;
            if (!state.Module)
            {
                state.Module = Object.Instantiate(timer, timer.parent, false);
                state.Module.name = "DSL-H-SYST";
                state.Module.localPosition = timer.localPosition - Vector3.up * timer.rect.height * timer.localScale.y;
            }
            var moduleRect = state.Module!;
            foreach (var panel in new[]{timer,moduleRect})
            {
                var group=panel.GetComponent<CanvasGroup>() ?? panel.gameObject.AddComponent<CanvasGroup>();
                group.interactable=group.blocksRaycasts=false;
            }
            foreach (var graphic in moduleRect.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
            foreach (var text in moduleRect.GetComponentsInChildren<TextMeshProUGUI>(true)) text.enabled = false;
            DslProtocolDestroyEffect.ApplyBlackout(moduleRect, null, null);
            return;
        }
        if (ProtocolDestroyed(world) && state.Story?.Effect?.IsFinished == true)
            DslProtocolDestroyEffect.ApplyBlackout(timer, __instance.timeTextBar, __instance.timeTextBottom);

        state.ClockGlitch ??= new DslClockGlitchEffect(timer, __instance.timeTextBar, __instance.timeTextBottom);
        bool clockActive = DslAbilities.IsClockActive(world) && DslAbilities.HasActiveLayerTimer(world);
        state.ClockGlitch.SetActive(clockActive);
        if (clockActive)
        {
            float remaining = Mathf.Max(world.maxTimePerLayer - world.layerTimeSpent, 0f);
            state.ClockGlitch.ApplyDisplay(remaining, world.maxTimePerLayer, Time.unscaledDeltaTime);
        }

        if (!HasModule(world)) return;
        if ((state.Started && state.RevealedAt < 0.0) || state.Module) return;

        var clone = Object.Instantiate(timer.gameObject, timer.parent, false);
        clone.name = "DSL-H-SYST";
        var module = state.Module = (RectTransform)clone.transform;
        module.SetSiblingIndex(timer.GetSiblingIndex() + 1);
        module.localPosition = timer.localPosition - (Vector3)(Vector2.up * timer.rect.height * timer.localScale.y);
        var label = clone.transform.GetChild(__instance.timeTextBottom.transform.GetSiblingIndex()).GetComponent<TextMeshProUGUI>();
        foreach (Transform child in clone.transform)
            if (child != label.transform) child.gameObject.SetActive(false);
        foreach (var graphic in clone.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
        state.VanillaLabelColor = label.color;
        label.text = DslIntrusionEffect.TargetText;
        label.alignment = TextAlignmentOptions.BottomRight;
        label.color = DslIntrusionEffect.SteadyLabelColor;
        var face = clone.GetComponent<Image>();
        state.VanillaFace = face.overrideSprite ? face.overrideSprite : face.sprite;
        state.BaseFaceColor = face.color;
        state.BasePosition = module.localPosition;
        if (!state.ModuleFace) state.ModuleFace = LoadCyanFace(state.VanillaFace!);
        face.overrideSprite = state.ModuleFace;

        state.AbilityHost ??= new DslAbilityHost(world);
        state.AbilityView = new DslAbilityPanelView(__instance, timer, module, face, label, state.BaseFaceColor, state.AbilityHost);
    }

    private static Sprite LoadCyanFace(Sprite source)
    {
        using var stream = typeof(DslSequence).Assembly.GetManifestResourceStream("TheMountaineer.DSL_screenTime.png")!;
        using var buffer = new System.IO.MemoryStream();
        stream.CopyTo(buffer);
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false)
        {
            filterMode = source.texture.filterMode,
            wrapMode = source.texture.wrapMode,
        };
        ImageConversion.LoadImage(texture, buffer.ToArray());
        return Sprite.Create(texture, source.rect, source.pivot / source.rect.size, source.pixelsPerUnit, 0, SpriteMeshType.FullRect, source.border);
    }

    private static void Release(WorldGeneration __instance)
    {
        if (!runs.TryGetValue(__instance, out var state)) return;
        if (state.Story != null) EndStory(state);
        Unlock(state);
        state.Intrusion?.Finish();
        state.Intrusion = null;
        if (state.Overseer?.IsActive == true && PlayerCamera.main) PlayerCamera.main.isFreecam = false;
        state.Overseer?.Dispose();
        state.AbilityView?.Dispose();
        state.AbilityView = null;
        state.ClockGlitch?.Dispose();
        state.ClockGlitch = null;
        if (state.ModuleFace)
        {
            Object.Destroy(state.ModuleFace!.texture);
            Object.Destroy(state.ModuleFace);
        }
        runs.Remove(__instance);
    }
}
