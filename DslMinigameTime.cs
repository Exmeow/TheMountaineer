using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TheMountaineer;

internal static class DslMinigameTime
{
    private static double elapsed;
    private static bool Frozen => PauseHandler.paused || Time.timeScale <= 0f;
    internal static float Delta() => Frozen ? 0f : DslBulletTime.IsApplying ? Time.unscaledDeltaTime : Time.deltaTime;
    internal static float MinigameTime() => (float)elapsed;
    private static void Advance() => elapsed += Delta();
    private static bool AcceptInput() => !Frozen;

    internal static void Install(Harmony h)
    {
        void Replace(System.Type type, string name) => PatchSet.Add(h, PatchSet.Method(type, name), typeof(DslMinigameTime), nameof(Rewrite), "transpiler");
        foreach (var type in new[] { typeof(MinigameBase), typeof(AEDMinigame), typeof(AmputationMinigame),
            typeof(CargoMinigame), typeof(DislocationMinigame), typeof(LockpingMinigame), typeof(ManualDefibMinigame),
            typeof(SelfHarmMinigame), typeof(ShrapnelMinigame), typeof(SyringeMinigame) }) Replace(type, "Update");
        Replace(typeof(MinigameBase), "ActiveMinigameUpdate");
        Replace(typeof(MinigameBase), "GetMousePos");
        Replace(typeof(WoundView), "UpdateView");
        PatchSet.Add(h, PatchSet.Method(typeof(MinigameBase), "Update"), typeof(DslMinigameTime), nameof(Advance), "prefix");
        PatchSet.Add(h, PatchSet.Method(typeof(MinigameBase), "ActiveMinigameUpdate"), typeof(DslMinigameTime), nameof(AcceptInput), "prefix");
    }

    private static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions)
    {
        var delta = AccessTools.PropertyGetter(typeof(Time), "deltaTime");
        var time = AccessTools.PropertyGetter(typeof(Time), "time");
        foreach (var code in instructions)
        {
            if (code.Calls(delta)) code.operand = PatchSet.Method(typeof(DslMinigameTime), nameof(Delta));
            else if (code.Calls(time)) code.operand = PatchSet.Method(typeof(DslMinigameTime), nameof(MinigameTime));
            yield return code;
        }
    }
}
