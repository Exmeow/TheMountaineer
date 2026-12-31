using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace TheMountaineer;

internal static class EndingCare
{
    internal static void Install(Harmony harmony)
    {
        foreach (var method in new[] { "Dismember", "Dislocate", "BreakBone", "ImpactDamage" })
            PatchSet.Add(harmony, PatchSet.Method(typeof(Limb), method), typeof(EndingCare), nameof(AllowInjury), "prefix");
        PatchSet.Add(harmony, PatchSet.Method(typeof(SelfHarmer), "AttemptHarm"), typeof(EndingCare), nameof(AllowHarm), "prefix");
        foreach (var action in new[] { "Attack", "UseItemInHand", "UseItem", "ThrowItem", "PickUpItem", "WearWearable" })
            PatchSet.Add(harmony, PatchSet.Method(typeof(Body), action), typeof(EndingCare), nameof(AllowItemAction), "prefix");
        PatchSet.Add(harmony, PatchSet.Method(typeof(PlayerCamera), "HandleAttacks"), typeof(EndingCare), nameof(AllowCombatInput), "prefix");
        PatchSet.Add(harmony, PatchSet.Method(typeof(PlayerCamera), "HandleUnconsciousScreen"), typeof(EndingCare), nameof(AllowCombatInput), "prefix");
        PatchSet.Add(harmony, PatchSet.Method(typeof(TerminalScript), "OnUse"), typeof(EndingCare), nameof(UseTerminal), "prefix");
        PatchSet.Add(harmony, PatchSet.Method(typeof(PlayerCamera), "HandleStartDragging"), typeof(EndingCare), nameof(Interact), "prefix");
        PatchSet.Add(harmony, PatchSet.Method(typeof(PlayerCamera), "HandleBuildingHover"), typeof(EndingCare), nameof(TerminalTitle), "postfix");
        PatchSet.Add(harmony, PatchSet.Iterator(typeof(PlayerCamera), "DoAlertDelayed"), typeof(EndingCare), nameof(AllowLayerNotice), "prefix");
        PatchSet.Add(harmony, PatchSet.Method(typeof(MusicManager), "PlaySong"), typeof(EndingCare), nameof(AllowLayerMusic), "prefix");
        foreach (var stage in new[] { "prefix", "postfix" })
            PatchSet.Add(harmony, PatchSet.Method(typeof(Body), "Update"), typeof(EndingCare), nameof(Protect), stage);
    }

    private static bool AllowLayerMusic() => !EndingRoom.Active;
    private static bool AllowLayerNotice() => !EndingRoom.Active;
    private static void TerminalTitle(BuildingEntity build)
    {
        if (EndingRoom.Current is { Ready: true } room && build.gameObject == room.Terminal.gameObject)
            GlobalDark.main.SetTooltip((build.fullName, GlobalDark.main.tooltipText.Item2.TrimStart('\n')));
    }
    private static bool Interact(PlayerCamera __instance, System.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult> uiCasts, UsableObject usableObject)
    {
        if (!EndingRoom.Active || __instance != PlayerCamera.main || uiCasts.Count != 0) return true;
        var room=EndingRoom.Current!;
        if (!room.Ready || PauseHandler.paused || !__instance.body.conscious || MinigameBase.main.currentMinigame) return true;
        var terminal=room.Terminal;
        if (usableObject!=terminal && !terminal.GetComponent<Collider2D>().OverlapPoint(Camera.main.ScreenToWorldPoint(Input.mousePosition))) return true;
        if (Vector2.Distance(__instance.body.transform.position,terminal.transform.position)>=10*terminal.rangeMultiplier) return true;
        terminal.SendMessage("OnUse");
        __instance.PlayUISound(PlayerCamera.UISoundType.Click,1f);
        return false;
    }
    private static bool UseTerminal(TerminalScript __instance)
    {
        if (!EndingRoom.Active || !__instance.transform.IsChildOf(EndingRoom.Current!.transform)) return true;
        if (!PauseHandler.paused && PlayerCamera.main.body.conscious && !MinigameBase.main.currentMinigame) EndingPrompt.News();
        return false;
    }
    private static bool AllowItemAction(Body __instance) => !EndingRoom.Active || !PlayerCamera.main || __instance != PlayerCamera.main.body;
    private static bool AllowCombatInput(PlayerCamera __instance) => !EndingRoom.Active || __instance != PlayerCamera.main;
    private static bool AllowHarm(SelfHarmer __instance) => !EndingRoom.Active || __instance != PlayerCamera.main.body.harmer;
    private static bool AllowInjury(Limb __instance) => !EndingRoom.Active || __instance.body != PlayerCamera.main.body;

    internal static void Admit(Body body)
    {
        if (body.harmer)
        {
            body.harmer.StopAllCoroutines();
            body.harmer.enabled = body.harmer.harming = false;
            body.harmer.timeWasStill = 0;
            if (body.harmer.scarySource) body.harmer.scarySource.Stop();
        }
        foreach (var item in body.GetAllWearables()) { body.DropWearable(item); Object.Destroy(item.gameObject); }
        foreach (var item in body.GetAllItems()) { body.DropItem(item); Object.Destroy(item.gameObject); }
        body.RemoveCargo();
        var missing = body.limbs.Where(l => l.dismembered || l.prostheticInfo.hasProsthetic).ToArray();
        float weight = body.weightOffset, mood = body.happiness;
        body.Heal(true);
        body.snowAmount = 0f;
        foreach (var limb in body.limbs) limb.furBloodAmount = 0f;
        body.weightOffset = weight;
        body.happiness = mood;
        foreach (var limb in missing)
        {
            if (limb.dismembered) limb.Reattach();
            var info = new Limb.ProstheticInfo { hasProsthetic=true, itemId="peo", forceChange=.25f,
                armorChange=.6f, destroyItem="titaniumsheet", appearancePath="Sprites/peooverlay", maxHoles=20, r=.361f,g=.729f,b=.729f };
            AccessTools.Method(typeof(Limb), "ApplyProstheticValues").Invoke(limb, new object[] { info });
        }
        body.sleeping = false;
        body.SetVelocity(Vector2.zero);
        body.consciousness = 0;
    }

    private static void Protect(Body __instance)
    {
        if (!EndingRoom.Active) return;
        bool local = PlayerCamera.main && __instance == PlayerCamera.main.body;
        if (!local && !(TogetherBridge.IsServer && TeamEnding.Admitted(__instance))) return;
        if (TogetherBridge.IsRunning && (!__instance.alive || __instance.brainHealth <= 0)) return;
        var b = __instance;
        if (local) EndingRoom.Current!.PreventIdleSit();
        b.energy = 100;
        b.hunger = Mathf.Max(80,b.hunger);
        b.thirst = Mathf.Max(80,b.thirst);
        b.bloodVolume = Mathf.Max(90,b.bloodVolume);
        b.bloodOxygen = Mathf.Max(95,b.bloodOxygen);
        b.bloodPressure = Mathf.Clamp(b.bloodPressure,110,130);
        b.temperature = Mathf.Clamp(b.temperature,36.5f,37.5f);
        b.brainHealth = TogetherBridge.IsRunning ? 100f : Mathf.Max(95, b.brainHealth);
        b.radiationSickness = b.sicknessAmount = b.internalBleeding = 0;
        b.venomCurrent = b.venomTotal = b.venomFake = b.septicShock = 0;
        b.barotrauma = b.painShock = b.badSleepAmount = 0;
        b.sleeping = false;
        foreach (var limb in b.limbs)
        {
            limb.muscleHealth = Mathf.Max(90,limb.muscleHealth);
            limb.skinHealth = Mathf.Max(90,limb.skinHealth);
            limb.pain = Mathf.Min(10,limb.pain);
            limb.bleedAmount = limb.infectionAmount = 0;
            limb.infected = false;
        }
        if (!local) return;
        if (Disconnect.Active) b.consciousness = 0;
        else if (EndingRoom.Current!.AwakeFully) b.consciousness = 100;
    }
}
