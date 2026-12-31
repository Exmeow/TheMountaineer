using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace TheMountaineer;

internal static class CuSaveManagerBridge
{
    internal const string Id = "com.casualtiesUnknown.saveManager";
    private static Action clearPending = null!, clearQoLPosition = null!;
    private static MethodInfo listSlots = null!, cancel = null!;
    private static Func<int> runId = null!;

    private static bool Climbing => WorldGeneration.world && Mode.Selected;
    private static bool BlockRollback => Climbing &&
        (TogetherBridge.IsRunning || SummitFilm.Active || EndingRoom.Active || Disconnect.Active);

    internal static void Install(Harmony harmony, Assembly assembly)
    {
        Type TypeOf(string name) => assembly.GetType("CasualtiesUnknown.SaveManager." + name, true)!;
        MethodInfo Method(string type, string name) => PatchSet.Method(TypeOf(type), name);
        void Patch(string type, string name, string hook, string kind = "prefix") =>
            PatchSet.Add(harmony, Method(type, name), typeof(CuSaveManagerBridge), hook, kind);

        clearPending = AccessTools.MethodDelegate<Action>(Method("PendingLoadContext", "ClearAll"));
        clearQoLPosition = AccessTools.MethodDelegate<Action>(Method("QolBridge", "ClearPendingLoadPosition"));
        listSlots = Method("SaveStore", "ListSlots");
        runId = AccessTools.MethodDelegate<Func<int>>(Method("SaveStore", "ComputeCurrentRunId"));
        cancel = Method("RollbackController", "Cancel");

        Patch("RunSettingsBridge", "IsKnownSetting", nameof(IncludeProgress), "postfix");
        Patch("SaveStore", "IsPlayerAtLayerBoundary", nameof(AtExit), "postfix");
        Patch("GameSaveBridge", "CanSnapshotCurrentLayer", nameof(AllowSnapshot));
        Patch("PauseQuitButtonReplacer", "ShouldReplace", nameof(AllowSnapshot));
        Patch("SelfSpawnPatcher", "OnFinishWorldGenerationCompleted", nameof(AllowSnapshot));
        Patch("LayerModifierSnapshot", "CurrentActiveIndex", nameof(SkipModifier), "postfix");
        PatchSet.Add(harmony, PatchSet.Method(typeof(SaveSystem), nameof(SaveSystem.TryLoadGame)),
            typeof(CuSaveManagerBridge), nameof(ResetSpawn), "postfix");

        Patch("Plugin", "SaveSlotForGameSaveExit", nameof(AllowBackup));
        PatchSet.Add(harmony, AccessTools.Method(TypeOf("SaveStore"), "PersistCurrentSaveForContinue", Type.EmptyTypes),
            typeof(CuSaveManagerBridge), nameof(AllowBackup), "prefix");
        Patch("Plugin", "LoadFromSlot", nameof(AllowLoad));
        Patch("RollbackController", "IsDying", nameof(AllowDeathCheck));
        Patch("RollbackController", "StartRollback", nameof(AllowLoad));
        Patch("RollbackController", "TickCountdown", nameof(CheckCountdown));
        Patch("SaveStore", "FindLatestRollbackTarget", nameof(FindCheckpoint));
    }

    private static void IncludeProgress(string __0, ref bool __result)
    {
        if (__0 == DslSequence.SaveField || DslAbilities.HasSetting(__0)) __result = true;
    }

    private static void AtExit(ref bool __result)
    {
        if (!Climbing || TogetherBridge.IsRunning) return;
        var world = WorldGeneration.world;
        var camera = PlayerCamera.main;
        __result = Mode.Up && camera && camera.body &&
            (world.biomeDepth != PeakRoute.Biome || PeakRoute.EntranceAvailable(world)) &&
            camera.body.transform.position.y > world.halfHeight - FlowRules.ExitDistanceUnits;
    }

    private static bool AllowSnapshot() => !Climbing;
    private static bool AllowBackup() => !Climbing || !TogetherBridge.IsRunning;
    private static bool AllowDeathCheck() => !BlockRollback;

    private static void SkipModifier(ref int __result)
    {
        if (Climbing) __result = -2;
    }

    private static void ResetSpawn()
    {
        if (!Climbing) return;
        clearPending();
        clearQoLPosition();
    }

    private static bool AllowLoad(object __0) => !BlockRollback && (!Climbing || IsCheckpoint(__0));

    private static bool CheckCountdown(object __instance)
    {
        if (!BlockRollback) return true;
        cancel.Invoke(__instance, new object?[] { null });
        return false;
    }

    private static bool FindCheckpoint(object __instance, ref object? __result)
    {
        if (!Climbing) return true;
        int current = runId();
        if (current == 0 || BlockRollback) return false;
        foreach (object slot in (IEnumerable)listSlots.Invoke(__instance, null))
        {
            var item = Traverse.Create(slot);
            if (item.Property("Sidecar").Property("RunId").GetValue<int>() != current ||
                item.Property("File").GetValue<FileInfo>().Name.StartsWith("beforeLoad-", StringComparison.Ordinal)) continue;
            if (!IsCheckpoint(slot)) continue;
            __result = slot;
            break;
        }
        return false;
    }

    private static bool IsCheckpoint(object slot)
    {
        var item = Traverse.Create(slot);
        var sidecar = item.Property("Sidecar");
        if (sidecar.Property("IsMultiplayer").GetValue<bool>() || sidecar.Property("HasPlayerPos").GetValue<bool>()) return false;
        string path = item.Property("FullSlotPath").GetValue<string>();
        try
        {
            var save = JObject.Parse(SaveSystem.Unzip(File.ReadAllBytes(path)));
            int layer = sidecar.Property("Biome").GetValue<int>();
            if ((int?)save["biome"] != layer || save["body"] is not JObject || save["runSettings"] is not JArray settings) return false;
            if (PeakRoute.ReadRoute(save).HasValue) return true;
            return layer is >= 1 and <= 10 && settings.OfType<JObject>().Any(entry =>
                (string?)entry["Item1"] == FlowRules.Setting && (bool?)entry["Item2"] == true);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or FormatException or
            InvalidCastException or OverflowException or ArgumentException or UnauthorizedAccessException)
        {
            Plugin.Log.LogWarning($"CuSaveManager: {Path.GetFileName(path)}: {ex.Message}");
            return false;
        }
    }
}
