using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace TheMountaineer;

internal static class CUCoreLibBridge
{
    internal const string Id = "net.cucorelib";

    internal static void Install(Harmony harmony, Assembly assembly)
    {
        var chunk = assembly.GetType("CUCoreLib.Networking.MultiplayerTileChunk", true)!;
        PatchSet.Add(harmony, PatchSet.Method(chunk, "Apply"), typeof(WoodenScaffold), nameof(WoodenScaffold.DecodeTiles), "transpiler");
        var patches = assembly.GetType("CUCoreLib.Patches.SaveSystemPatches", true)!;
        harmony.Patch(PatchSet.Method(patches, "TupleListToDic_Prefix"),
            prefix: new HarmonyMethod(typeof(CUCoreLibBridge), nameof(KeepProgress)),
            postfix: new HarmonyMethod(typeof(CUCoreLibBridge), nameof(RestoreProgress)));
    }

    private static void KeepProgress(ref List<(string, string)> __0, out List<(string, string)>? __state)
    {
        __state = __0?.FindAll(entry => DslSequence.IsProgressSetting(entry.Item1));
        if (__state is { Count: > 0 })
            __0 = __0!.FindAll(entry => !DslSequence.IsProgressSetting(entry.Item1));
    }

    private static void RestoreProgress(List<(string, string)> __0, List<(string, string)>? __state)
    {
        if (__state is { Count: > 0 }) __0.AddRange(__state);
    }
}
