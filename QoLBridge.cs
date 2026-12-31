using System;
using System.Reflection;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;

namespace TheMountaineer;

internal static class QoLBridge
{
    internal const string Id = "org.bepinex.plugins.qol_unknown";
    private static TMP_InputField? width, height;

    internal static void Install(Harmony harmony, Assembly assembly)
    {
        MethodInfo Method(string type, string name) =>
            PatchSet.Method(assembly.GetType("QoL_Unknown." + type, true)!, name);
        void Patch(string type, string name, string hook, string kind = "prefix") =>
            PatchSet.Add(harmony, Method(type, name), typeof(QoLBridge), hook, kind);

        Patch("SafeSpawnPatcher", "FinishWorldGeneration_Prefix", nameof(AllowSpawn));
        Patch("LayerTransitionPatcher", "TickDrillPodPanel", nameof(KeepUpperExit), "postfix");
        PatchSet.Add(harmony, Method("LayerTransitionPatcher", "RegenerateWorld_Prefix"),
            typeof(PeakRoute), nameof(PeakRoute.SaveCall), "transpiler");
        Patch("WorldSizePatcher", "Resolve", nameof(ResolveSize));
        Patch("WorldSettingsRegistry", "BuildRows", nameof(BindSizes), "postfix");
        Patch("SaveInspectorDocument", "WriteRunSettingsToRoot", nameof(ReadProgress));
        Patch("SaveInspectorDocument", "WriteRunSettingsToRoot", nameof(WriteProgress), "postfix");
        Patch("SaveManager", "CanAutosave", nameof(AllowMidSave));
        Patch("SaveSaveMenuPatcher", "DoSave", nameof(AllowMidSave));
        Patch("SaveSlotListView", "CreateRow", nameof(ExcludeSave));
        Patch("InDepthSave", "IsSupportedWorld", nameof(AllowMidSave));
        PatchSet.Add(harmony, PatchSet.Method(typeof(ConsoleScript), "RegisterAllCommands"),
            typeof(QoLBridge), nameof(GuardSaveCommand), "postfix");
        Patch("RadlinePatcher", "IsDisabled", nameof(KeepBarrier), "postfix");
        Patch("ExitConfirmationPatcher", "ShouldSkipExitConfirmation", nameof(KeepDisconnect), "postfix");
        Patch("CameraZoomPatcher", "HandleCameraPositionPrefix", nameof(AllowZoom));
    }

    private static void ReadProgress(object __instance, out JArray? __state) =>
        __state = Traverse.Create(__instance).Property("Root").GetValue<JObject>()["runSettings"] as JArray;

    private static void WriteProgress(object __instance, JArray? __state)
    {
        if (__state == null) return;
        var root = Traverse.Create(__instance).Property("Root").GetValue<JObject>();
        var settings = (JArray)root["runSettings"]!;
        foreach (var entry in __state)
            if (entry is JObject item && item["Item1"]?.Value<string>() is string name && DslSequence.IsProgressSetting(name))
                settings.Add(item);
    }

    private static bool AllowSpawn() => !Mode.Up;

    private static void KeepUpperExit(ref bool __result)
    {
        if (Mode.Up) __result = true;
    }

    private static bool ResolveSize(uint __1, ref uint __result)
    {
        if (!Mode.Selected) return true;
        __result = __1;
        return false;
    }

    private static void BindSizes(RectTransform __0)
    {
        width = __0.Find("QoLWorldSetting_qol_layer_chunk_width").GetComponentInChildren<TMP_InputField>(true);
        height = __0.Find("QoLWorldSetting_qol_layer_chunk_height").GetComponentInChildren<TMP_InputField>(true);
        RefreshSizes(RunOptions.Selected(PreRunScript.instance.runSettings));
    }

    internal static void RefreshSizes(bool selected)
    {
        if (!width || !height) return;
        width!.interactable = height!.interactable = !selected;
        float alpha = selected ? .45f : 1f;
        width.transform.parent.GetChild(0).GetComponent<TextMeshProUGUI>().alpha = alpha;
        height.transform.parent.GetChild(0).GetComponent<TextMeshProUGUI>().alpha = alpha;
    }

    private static bool AllowMidSave() => !WorldGeneration.world || !Mode.Selected;

    private static void ExcludeSave(ref bool __4)
    {
        if (!AllowMidSave()) __4 = true;
    }

    private static void GuardSaveCommand()
    {
        var command = ConsoleScript.SearchExact("saveandquit");
        var save = command.action;
        command.action = args =>
        {
            if (AllowMidSave()) save(args);
        };
    }

    private static void KeepBarrier(ref bool __result)
    {
        if (DslSequence.LayerTen(WorldGeneration.world)) __result = false;
    }

    private static void KeepDisconnect(ref bool __result)
    {
        if (Disconnect.Available) __result = false;
    }

    private static bool AllowZoom() => !SummitFilm.Active && !EndingRoom.InEpilogue;
}
