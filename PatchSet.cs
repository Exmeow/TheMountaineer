using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace TheMountaineer;

internal static class PatchSet
{
    internal static readonly MethodInfo PositionGet = AccessTools.PropertyGetter(typeof(Transform), "position");
    internal static readonly MethodInfo PositionSet = AccessTools.PropertySetter(typeof(Transform), "position");
    private static readonly FieldInfo Y = AccessTools.Field(typeof(Vector3), "y");
    private static readonly MethodInfo Range = AccessTools.Method(typeof(UnityEngine.Random), "Range", new[] { typeof(float), typeof(float) });
    private static readonly MethodInfo Clamp = AccessTools.Method(typeof(Mathf), "Clamp", new[] { typeof(float), typeof(float), typeof(float) });
    internal static MethodInfo Method(Type type, string name) => AccessTools.Method(type, name) ?? throw new MissingMethodException(type.FullName, name);

    internal static MethodInfo Iterator(Type type, string name)
    {
        Type? iterator = Method(type, name).GetCustomAttribute<IteratorStateMachineAttribute>()?.StateMachineType
            ?? type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).SingleOrDefault(t => t.Name.StartsWith("<" + name + ">", StringComparison.Ordinal));
        return iterator == null ? throw new MissingMethodException(type.FullName, name + ".MoveNext") : Method(iterator, "MoveNext");
    }
    internal static void Add(Harmony h, MethodBase target, Type owner, string method, string kind)
    {
        var patch = new HarmonyMethod(owner, method) { priority = Priority.Last };
        if (kind == "prefix") h.Patch(target, prefix: patch);
        else if (kind == "postfix") h.Patch(target, postfix: patch);
        else if (kind == "finalizer") h.Patch(target, finalizer: patch);
        else h.Patch(target, transpiler: patch);
    }
    internal static void Install(Harmony h)
    {
        WoodenScaffold.Install(h);
        MetadataItem.Install(h);
        Disconnect.Install(h);
        DslBulletTime.Install(h);
        DslMinigameTime.Install(h);
        Add(h, Method(typeof(Locale), "GetOther"), typeof(Mode), nameof(Mode.Translate), "prefix");
        Add(h, Method(typeof(Body), "PlaceBody"), typeof(WorldSetup), nameof(WorldSetup.PlaceBody), "prefix");
        Add(h, Method(typeof(WorldGeneration), "WorldGenerateTerrain"), typeof(WorldSetup), nameof(WorldSetup.TerrainFinished), "postfix");
        Add(h, Iterator(typeof(WorldGeneration), "WorldGenerateTerrain"), typeof(TerrainGeneration), nameof(TerrainGeneration.BeginTerrain), "prefix");
        Add(h, Iterator(typeof(WorldGeneration), "WorldGenerateStructures"), typeof(TerrainGeneration), nameof(TerrainGeneration.BeforeStructures), "prefix");
        Add(h, Method(typeof(WorldGeneration), "WorldPlaceEntities"), typeof(WorldSetup), nameof(WorldSetup.EntitiesFinished), "postfix");
        var renderLights = Method(AccessTools.TypeByName("UnityEngine.Rendering.Universal.RendererLighting"), "RenderLights");
        Add(h, renderLights, typeof(SkySystem), nameof(SkySystem.BeforeRenderLights), "prefix");
        Add(h, renderLights, typeof(SkySystem), nameof(SkySystem.AfterRenderLights), "postfix");
        Add(h, Iterator(typeof(WorldGeneration), "WorldGenerateStructures"), typeof(PatchSet), nameof(StructureAnchors), "transpiler");
        Add(h, Method(typeof(ArrowGuide), "Update"), typeof(WorldSetup), nameof(WorldSetup.Arrow), "prefix");
        Add(h, Method(typeof(ScannerScript), "Start"), typeof(Display), nameof(Display.Scanner), "postfix");
        Add(h, Method(typeof(ScannerScript), "Update"), typeof(PatchSet), nameof(ScannerSweep), "transpiler");
        Add(h, Method(typeof(WorldGeneration), "Update"), typeof(PatchSet), nameof(WorldUpdate), "transpiler");
        Add(h, Method(typeof(WorldGeneration), "ContinueRun"), typeof(PatchSet), nameof(ExitChecks), "transpiler");
        Add(h, Method(typeof(BlueHeart), "Update"), typeof(PatchSet), nameof(ReverseY), "transpiler");
        Add(h, Method(typeof(CrystalBehaviour), "SetUpEffects"), typeof(PatchSet), nameof(UpY), "transpiler");
        Add(h, Iterator(typeof(MusicManager), "AscentMusic"), typeof(PatchSet), nameof(ReverseY), "transpiler");
        foreach (string name in new[] { "PlayerLayerDepthMeters", "PlayerLayerDepthUnits", "RadlineLayerDepthMeters", "RadlineLayerDepthUnits" })
            Add(h, Method(typeof(WorldGeneration), name), typeof(PatchSet), nameof(UpY), "transpiler");
        Add(h, Method(typeof(WoundView), nameof(WoundView.UpdateView)), typeof(PatchSet), nameof(RadiationAlert), "transpiler");
        Add(h, Method(typeof(MusicManager), "Update"), typeof(PatchSet), nameof(RadiationMusic), "transpiler");
        Add(h, Method(typeof(RadiationLine), "Update"), typeof(DslSequence), nameof(DslSequence.UpdateBarrier), "prefix");
        Add(h, Method(typeof(CargoDrillPod), "Update"), typeof(DslSequence), nameof(DslSequence.AllowPod), "prefix");
        Add(h, Method(typeof(CargoDrillPod), nameof(CargoDrillPod.OnUse)), typeof(DslSequence), nameof(DslSequence.UsePod), "prefix");
        Add(h, Method(typeof(Locale), nameof(Locale.GetPauseQuote)), typeof(StoryText), nameof(StoryText.PauseQuote), "prefix");
        Add(h, AccessTools.Method(typeof(Talker), nameof(Talker.Talk), new[] { typeof(List<string>), typeof(Limb), typeof(bool), typeof(bool) })
            ?? throw new MissingMethodException(typeof(Talker).FullName, nameof(Talker.Talk)),
            typeof(DslSequence), nameof(DslSequence.AllowPlayerTalk), "prefix");
        Add(h, Method(typeof(Talker), nameof(Talker.PromptTalk)), typeof(DslSequence), nameof(DslSequence.AllowOrdinaryTalk), "prefix");
        foreach (var type in new[] { typeof(string), typeof(List<string>) })
            Add(h, AccessTools.Method(typeof(Talker), nameof(Talker.TalkDelayed), new[] { typeof(float), type, typeof(Limb), typeof(bool), typeof(bool), typeof(int) }),
                typeof(DslSequence), nameof(DslSequence.AllowOrdinaryTalk), "prefix");
        Add(h, Method(typeof(RadiationLine), "Update"), typeof(PatchSet), nameof(Radiation), "transpiler");
        Add(h, Method(typeof(RadiationLine), "Deactivate"), typeof(PatchSet), nameof(RadiationReset), "transpiler");
        Add(h, Method(typeof(RadiationLine), "Update"), typeof(Display), nameof(Display.RadiationVisual), "postfix");
        Add(h, Method(typeof(RadiationLine), "Deactivate"), typeof(Display), nameof(Display.RadiationVisual), "postfix");
        Add(h, Method(typeof(PlayerCamera), "HandleDepthLine"), typeof(PatchSet), nameof(DepthMeter), "transpiler");
        Add(h, Method(typeof(PlayerCamera), "HandleDepthLine"), typeof(Display), nameof(Display.DepthMarkers), "postfix");
        Add(h, Iterator(typeof(WorldGeneration), "WorldGenerateTerrain"), typeof(PatchSet), nameof(Terrain), "transpiler");
        Add(h, Iterator(typeof(WorldGeneration), "FinishWorldGeneration"), typeof(PatchSet), nameof(Finish), "transpiler");
        Add(h, Method(typeof(WorldGeneration), "DistributeEntities"), typeof(PatchSet), nameof(Distribution), "transpiler");
        Add(h, Method(typeof(WorldGeneration), "DistributeMiniBarrels"), typeof(PatchSet), nameof(Distribution), "transpiler");
        var entities = Iterator(typeof(WorldGeneration), "WorldPlaceEntities");
        Add(h, entities, typeof(PatchSet), nameof(Distribution), "transpiler");
        Add(h, entities, typeof(PatchSet), nameof(Stalactites), "transpiler");
    }

    private static Vector2 ScanDirection() => Mode.Active ? Vector2.up : Vector2.down;

    private static IEnumerable<CodeInstruction> ScannerSweep(IEnumerable<CodeInstruction> instructions)
    {
        var codes = instructions.ToList();
        var down = AccessTools.PropertyGetter(typeof(Vector2), nameof(Vector2.down));
        Swap(codes.Single(c => c.Calls(down)), Method(typeof(PatchSet), nameof(ScanDirection)));
        return codes;
    }

    private static bool SafeCeiling(float hit, float origin, float clearance) =>
        Mode.Up ? hit > origin + clearance && hit + 0.5f < WorldGeneration.world.halfHeight : hit < origin - clearance;

    private static bool SafeIceCeiling(float hit, float halfHeight, float clearance) =>
        SafeCeiling(hit, Mode.Up ? PlayerCamera.main.body.transform.position.y : halfHeight, clearance);

    private static IEnumerable<CodeInstruction> Stalactites(IEnumerable<CodeInstruction> instructions)
    {
        var codes = instructions.ToList();
        foreach (string resource in new[] { "stalactite", "icestalactite" })
        {
            int site = Enumerable.Range(0, codes.Count).Single(i => codes[i].opcode == OpCodes.Ldstr && Equals(codes[i].operand, resource));
            if (site < 3 || codes[site - 1].opcode != OpCodes.Bge_Un || codes[site - 2].opcode != OpCodes.Sub || codes[site - 3].opcode != OpCodes.Ldc_R4)
                throw new InvalidOperationException($"Unexpected {resource} ceiling guard.");
            Swap(codes[site - 2], Method(typeof(PatchSet), resource == "stalactite" ? nameof(SafeCeiling) : nameof(SafeIceCeiling)));
            codes[site - 1].opcode = OpCodes.Brfalse;
        }
        return codes;
    }
    private static void Swap(CodeInstruction code, MethodInfo target) { code.opcode = OpCodes.Call; code.operand = target; }
    internal static List<CodeInstruction> YReads(IEnumerable<CodeInstruction> source, string helper, bool required = true)
    {
        var codes = source.ToList();
        int changes = 0;
        for (int i = 0; i + 1 < codes.Count; i++)
            if (codes[i].Calls(PositionGet) && codes[i + 1].LoadsField(Y))
            { Swap(codes[i], Method(typeof(Flow), helper)); changes++; }
        if (required && changes == 0) throw new InvalidOperationException("Expected a direction-dependent Transform.position.y read.");
        return codes;
    }
    private static int DepthMeterBiome(WorldGeneration world) => Mode.Active ? -1 : world.biomeDepth;

    internal static IEnumerable<CodeInstruction> DepthMeter(IEnumerable<CodeInstruction> instructions)
    {
        var biome = AccessTools.Field(typeof(WorldGeneration), nameof(WorldGeneration.biomeDepth));
        int count = 0;
        foreach (var code in instructions)
        {
            if (code.LoadsField(biome)) { Swap(code, Method(typeof(PatchSet), nameof(DepthMeterBiome))); count++; }
            yield return code;
        }
        if (count != 1) throw new InvalidOperationException($"Expected one HUD depth check, got {count}.");
    }
    internal static IEnumerable<CodeInstruction> ReverseY(IEnumerable<CodeInstruction> instructions) => YReads(instructions, nameof(Flow.ReversePosition));
    internal static IEnumerable<CodeInstruction> UpY(IEnumerable<CodeInstruction> instructions) => YReads(instructions, nameof(Flow.UpPosition));
    internal static IEnumerable<CodeInstruction> WorldUpdate(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var codes = ExitChecks(instructions).ToList();
        PeakRoute.PatchExitTest(codes);
        PeakWorld.PatchQuake(codes, generator);
        for (int i = 0; i < codes.Count; i++)
        {
            var c = codes[i];
            if (c.Calls(AccessTools.PropertyGetter(typeof(Vector3), "down"))) Swap(c, Method(typeof(Flow), nameof(Flow.Behind)));
            if (c.StoresField(AccessTools.Field(typeof(Body), nameof(Body.forceWalk)))) Swap(c, Method(typeof(PatchSet), nameof(SetExitWalk)));
            if (c.Calls(AccessTools.PropertyGetter(typeof(Rigidbody2D), "velocity")) && i + 1 < codes.Count && codes[i + 1].LoadsField(AccessTools.Field(typeof(Vector2), "y"))) Swap(c, Method(typeof(PatchSet), nameof(ReverseVelocity)));
        }
        return codes;
    }
    internal static void SetExitWalk(Body body, bool forceWalk) => body.forceWalk = forceWalk && !Mode.Up;
    internal static float ExitDistance(float vanilla) => FlowRules.ExitDistance(Mode.Up, vanilla);
    internal static IEnumerable<CodeInstruction> ExitChecks(IEnumerable<CodeInstruction> instructions)
    {
        int count = 0;
        foreach (var c in YReads(instructions, nameof(Flow.ReversePosition)))
        {
            yield return c;
            if (c.LoadsConstant(3.1f) || c.LoadsConstant(11.1f))
            {
                yield return new CodeInstruction(OpCodes.Call, Method(typeof(PatchSet), nameof(ExitDistance)));
                count++;
            }
        }
        if (count == 0) throw new InvalidOperationException("Missing layer-exit distance constants.");
    }
    internal static Vector2 ReverseVelocity(Rigidbody2D body)
    {
        var v = body.velocity;
        if (Mode.Active) v.y = -v.y;
        return v;
    }
    private static IEnumerable<CodeInstruction> RadiationMusic(IEnumerable<CodeInstruction> instructions) =>
        RadiationAlert(UpY(instructions));

    private static IEnumerable<CodeInstruction> RadiationAlert(IEnumerable<CodeInstruction> instructions)
    {
        var active = AccessTools.Field(typeof(RadiationLine), nameof(RadiationLine.active));
        foreach (var code in instructions)
        {
            if (code.LoadsField(active)) Swap(code, Method(typeof(Display), nameof(Display.UrgentRadiation)));
            yield return code;
        }
    }
    internal static IEnumerable<CodeInstruction> Radiation(IEnumerable<CodeInstruction> instructions)
    {
        var codes = YReads(instructions, nameof(Flow.UpPosition));
        foreach (var c in codes) if (c.Calls(PositionSet)) Swap(c, Method(typeof(Flow), nameof(Flow.SetUpPosition)));
        return codes;
    }
    internal static IEnumerable<CodeInstruction> RadiationReset(IEnumerable<CodeInstruction> instructions)
    {
        int count = 0;
        foreach (var c in instructions)
        {
            if (c.Calls(PositionSet)) { Swap(c, Method(typeof(Flow), nameof(Flow.SetUpPosition))); count++; }
            yield return c;
        }
        if (count == 0) throw new InvalidOperationException("Missing radiation reset position.");
    }
    internal static IEnumerable<CodeInstruction> Distribution(IEnumerable<CodeInstruction> instructions)
    {
        int count = 0;
        foreach (var c in instructions)
        {
            if (c.Calls(Range)) { Swap(c, Method(typeof(Flow), nameof(Flow.AheadRange))); count++; }
            else if (c.Calls(Clamp)) Swap(c, Method(typeof(Flow), nameof(Flow.AheadClamp)));
            yield return c;
        }
        if (count == 0) throw new InvalidOperationException("Missing entity range calls.");
    }
    internal static IEnumerable<CodeInstruction> Finish(IEnumerable<CodeInstruction> instructions)
    {
        MethodInfo set = AccessTools.Method(typeof(FluidManager), "SetLiquid", new[] { typeof(int), typeof(int), typeof(byte) });
        int count = 0;
        foreach (var c in instructions)
        {
            if (c.Calls(set)) { Swap(c, Method(typeof(Flow), nameof(Flow.FinishLiquid))); count++; }
            yield return c;
        }
        if (count != 1) throw new InvalidOperationException($"Expected one final liquid-clear loop, got {count}.");
    }
    internal static IEnumerable<CodeInstruction> StructureAnchors(IEnumerable<CodeInstruction> instructions)
    {
        var codes = instructions.ToList();
        var fromWorld = Method(typeof(WorldGeneration), "WorldToBlockPos");
        var cell = AccessTools.Constructor(typeof(Vector2Int), new[] { typeof(int), typeof(int) });
        int worldAnchors = 0, crystalAnchors = 0;
        for (int i = 0; i < codes.Count; i++)
        {
            if (codes[i].Calls(fromWorld))
            {
                Swap(codes[i], Method(typeof(TerrainGeneration), nameof(TerrainGeneration.StructureFromWorld)));
                worldAnchors++;
            }
            else if (codes[i].opcode == OpCodes.Newobj && Equals(codes[i].operand, cell) &&
                codes.Skip(i + 1).Take(3).Any(c => c.opcode == OpCodes.Ldstr && Equals(c.operand, "Structures/CrystalSpawnPlatform")))
            {
                Swap(codes[i], Method(typeof(TerrainGeneration), nameof(TerrainGeneration.CrystalAnchor)));
                crystalAnchors++;
            }
        }
        if (worldAnchors == 0 || crystalAnchors != 2)
            throw new InvalidOperationException($"Structure anchor sites changed ({worldAnchors}, {crystalAnchors}).");
        return codes;
    }
    internal static IEnumerable<CodeInstruction> Terrain(IEnumerable<CodeInstruction> instructions)
    {
        var codes = instructions.ToList();
        int count = 0, crystals = 0;
        var createCrystal = AccessTools.Method(typeof(Utils), "Create", new[] { typeof(string), typeof(Vector2), typeof(float) });
        for (int i = 1; i < codes.Count; i++)
            if (codes[i].operand is MethodInfo m && m.DeclaringType == typeof(ushort[,]) && m.Name == "Set" && codes[i - 1].LoadsConstant(39))
            { Swap(codes[i], Method(typeof(Flow), nameof(Flow.SetTerrain))); count++; }
            else if (codes[i].Calls(createCrystal) && i + 1 < codes.Count &&
                codes[i + 1].operand is MethodInfo get && get.DeclaringType == typeof(GameObject) &&
                get.Name == nameof(GameObject.GetComponent) && get.IsGenericMethod && get.ReturnType == typeof(CrystalBehaviour))
            { Swap(codes[i], Method(typeof(TerrainGeneration), nameof(TerrainGeneration.CreateCrystal))); crystals++; }
        if (count != 1) throw new InvalidOperationException($"Expected one mantle assignment, got {count}.");
        if (crystals != 1) throw new InvalidOperationException($"Expected one crystal creation site, got {crystals}.");
        return codes;
    }
}
