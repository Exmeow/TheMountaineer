using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace TheMountaineer;

internal static class PeakSurvival
{
    internal const int ShelterSize = 12;

    internal static void Install(Harmony harmony)
    {
        var owner = typeof(PeakSurvival);
        PatchSet.Add(harmony, PatchSet.Method(typeof(WorldGeneration), nameof(WorldGeneration.GetRunSettingFloat)),
            owner, nameof(InfectionChance), "prefix");
        PatchSet.Add(harmony, PatchSet.Method(typeof(Body), "HandleBody"), owner, nameof(PatchBody), "transpiler");
        PatchSet.Add(harmony, PatchSet.Method(typeof(Body), nameof(Body.TryLastStand)),
            owner, nameof(PatchLastStand), "transpiler");
    }

    private static bool InfectionChance(string name, ref float __result)
    {
        if (name != "infectionchance" || !PeakRoute.IsPeak) return true;
        __result = 0f;
        return false;
    }

    private static void InfectFromSickness(Limb limb, bool infected)
    {
        if (!PeakRoute.IsPeak) limb.infected = infected;
    }

    private static IEnumerable<CodeInstruction> PatchBody(IEnumerable<CodeInstruction> instructions)
    {
        var codes = instructions.ToList();
        var infection = AccessTools.Field(typeof(Limb), nameof(Limb.infected));
        var store = codes.Single(code => code.StoresField(infection));
        store.opcode = OpCodes.Call;
        store.operand = PatchSet.Method(typeof(PeakSurvival), nameof(InfectFromSickness));

        var tried = AccessTools.Field(typeof(Body), nameof(Body.triedRollingLastStand));
        var load = codes.Single(code => code.LoadsField(tried));
        load.opcode = OpCodes.Call;
        load.operand = PatchSet.Method(typeof(PeakSurvival), nameof(LastStandAlreadyTried));
        return codes;
    }

    private static bool GuaranteeLastStand(Body body) => PeakRoute.IsPeak && !body.succesfullyRolledLastStand;

    private static bool LastStandAlreadyTried(Body body) =>
        body.triedRollingLastStand && !GuaranteeLastStand(body);

    private static float LastStandThreshold(float vanilla, Body body) => GuaranteeLastStand(body) ? 2f : vanilla;

    private static IEnumerable<CodeInstruction> PatchLastStand(IEnumerable<CodeInstruction> instructions)
    {
        var codes = instructions.ToList();
        var evaluate = PatchSet.Method(typeof(AnimationCurve), nameof(AnimationCurve.Evaluate));
        var success = AccessTools.Field(typeof(Body), nameof(Body.succesfullyRolledLastStand));
        InsertAfter(codes.Single(code => code.Calls(evaluate)), nameof(LastStandThreshold));
        InsertAfter(codes.Single(code => code.StoresField(success)), nameof(RescueAfterLastStand));
        return codes;

        void InsertAfter(CodeInstruction anchor, string method) => codes.InsertRange(codes.IndexOf(anchor) + 1, new[]
        {
            new CodeInstruction(OpCodes.Ldarg_0),
            new CodeInstruction(OpCodes.Call, PatchSet.Method(typeof(PeakSurvival), method))
        });
    }

    private static void RescueAfterLastStand(Body body)
    {
        var world = WorldGeneration.world;
        if (PeakRoute.IsPeakWorld(world) && PlayerCamera.main && PlayerCamera.main.body == body)
            PeakStory.LastStand();
        if (!world || !PeakRoute.IsPeakWorld(world) || world.generatingWorld || !world.worldExists || TogetherBridge.IsClient ||
            PeakEmp.BodyStrength(world, body) <= 0f || PeakWorld.Backwall is not { } wall) return;
        Physics2D.SyncTransforms();
        var pose = new Bounds(body.transform.position, Vector3.zero);
        bool exposed = PeakEmp.IsExposedCell(wall, world.WorldToBlockPos(pose.center));
        Include(body.col);
        foreach (var limb in body.limbs)
        {
            if (!limb || limb.dismembered) continue;
            pose.Encapsulate(limb.transform.position);
            Include(limb.GetComponent<Collider2D>());
        }
        if (!exposed) return;

        var centre = world.WorldToBlockPos(pose.center);
        var min = Vector2Int.Min(centre - Vector2Int.one * (ShelterSize / 2), world.WorldToBlockPos(pose.min) - Vector2Int.one * 3);
        var max = Vector2Int.Max(centre + Vector2Int.one * (ShelterSize / 2), world.WorldToBlockPos(pose.max) + Vector2Int.one * 4);
        var area = new RectInt(min, max - min);
        if (PeakWorld.AddShelter(area)) TogetherBridge.BroadcastShelter(area);

        void Include(Collider2D collider)
        {
            if (!collider || !collider.isActiveAndEnabled) return;
            pose.Encapsulate(collider.bounds);
            if (!exposed) exposed = PeakEmp.Measure(collider, wall).Exposed > 0;
        }
    }
}
