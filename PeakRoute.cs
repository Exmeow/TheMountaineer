using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace TheMountaineer;

internal static class PeakRoute
{
    internal const int Biome = 9;
    internal const int GeneratorVersion = 1;
    private const int FallbackBiome = 10, SaveVersion = 1;
    private const string SaveField = "themountaineerRoute";
    private static WorldGeneration? owner;
    private static uint? pending, active, writingSave, readingSave;
    private static uint originalWidth, originalHeight;
    internal static uint? JoiningSeed;
    private static bool originalAllowEarthquakes;
    private static readonly AccessTools.FieldRef<WorldGeneration, bool> DoingRegen =
        AccessTools.FieldRefAccess<WorldGeneration, bool>("doingRegen");

    internal static bool IsPeak => IsPeakWorld(WorldGeneration.world);
    internal static bool IsPeakWorld(WorldGeneration world) => active.HasValue && ReferenceEquals(owner, world) && Mode.Active;
    internal static uint Seed => active ?? throw new InvalidOperationException("No active Peak route.");

    internal static bool EntranceAvailable(WorldGeneration world) => world.biomeDepth == Biome && Mode.Active &&
        !IsPeakWorld(world) && (!TogetherBridge.IsRunning || TogetherBridge.PeakReady) &&
        (TeamDsl.Enabled && TogetherBridge.IsRunning ? TeamRoute.Broken :
            DslSequence.ProtocolDestroyed(world) && PlayerCamera.main && PlayerCamera.main.body &&
            PlayerCamera.main.body.hasCargo && PlayerCamera.main.body.alive);

    private static bool AllowExitClick(WorldGeneration __instance)
    {
        if (EndingRoom.Active) return false;
        var world = __instance;
        return world.biomeDepth != Biome || !Mode.Active || (EntranceAvailable(world) && !DoingRegen(world) &&
            !world.generatingWorld && world.worldExists && (TeamDsl.Enabled && TogetherBridge.IsServer ? TeamRoute.ExitReady :
            PlayerCamera.main.body.transform.position.y > world.halfHeight - FlowRules.ExitDistanceUnits));
    }

    private static void ForgetWorld(WorldGeneration __instance)
    {
        if (!ReferenceEquals(owner, __instance)) return;
        PeakWorld.Release();
        owner = null;
        active = pending = null;
    }

    internal static void Queue(WorldGeneration world, uint seed)
    {
        owner = world;
        pending = seed;
        PeakWorld.HideLoadingArt(world);
    }

    internal static bool TryPendingSeed(WorldGeneration world, out uint seed)
    {
        seed = pending.GetValueOrDefault();
        return ReferenceEquals(owner, world) && pending.HasValue;
    }

    private static IEnumerator Continue(WorldGeneration world, bool twice)
    {
        if (!twice && EntranceAvailable(world)) Queue(world, TerrainRules.MapSeed(WorldSetup.Blocks(world)));
        return world.RegenerateWorld(twice);
    }

    private static void SetNextBiome(WorldGeneration world, int biome)
    {
        world.biomeDepth = ReferenceEquals(owner, world) && pending.HasValue ? Biome : biome;
    }

    private static void Allocate(WorldGeneration __instance)
    {
        if (TogetherBridge.IsClient && JoiningSeed is uint seed)
        {
            JoiningSeed = null;
            Queue(__instance, seed);
        }
        else if (!TogetherBridge.IsClient) JoiningSeed = null;
        var world = __instance;
        if (!ReferenceEquals(owner, world)) return;
        if (active.HasValue)
        {
            PeakWorld.Release();
            world.chunkWidth = originalWidth;
            world.chunkHeight = originalHeight;
            world.allowEarthquakes = originalAllowEarthquakes;
        }
        active = pending;
        pending = null;
        if (!active.HasValue) return;
        originalWidth = world.chunkWidth;
        originalHeight = world.chunkHeight;
        originalAllowEarthquakes = world.allowEarthquakes;
        world.allowEarthquakes = false;
        world.biomeDepth = Biome;
        world.chunkWidth = PeakTerrain.ChunkWidth;
        world.chunkHeight = PeakTerrain.ChunkHeight;
    }

    private static void SaveAtExit()
    {
        var world = WorldGeneration.world;
        writingSave = EntranceAvailable(world) ? TerrainRules.MapSeed(WorldSetup.Blocks(world)) : null;
        try { SaveSystem.SaveGame(); }
        finally { writingSave = null; }
    }

    private static byte[] ZipSave(string json)
    {
        if (!writingSave.HasValue) return SaveSystem.Zip(json);
        var save = JObject.Parse(json);
        var body = (JObject)save["body"]!;
        body[nameof(Body.hasCargo)] = true;
        var settings = (JArray)save["runSettings"]!;
        foreach (var entry in settings.Where(entry => (string?)entry["Item1"] == FlowRules.Setting).ToArray()) entry.Remove();
        save[SaveField] = new JObject
        {
            ["version"] = SaveVersion, ["stage"] = "peak", ["seed"] = writingSave.Value, ["generatorVersion"] = GeneratorVersion,
        };
        return SaveSystem.Zip(save.ToString(Formatting.None));
    }

    internal static uint? ReadRoute(JObject save)
    {
        JToken? route = save[SaveField];
        if (route == null) return null;
        if (route is not JObject || !JToken.DeepEquals(route["version"], new JValue(SaveVersion)) ||
            (string?)route["stage"] != "peak" || !JToken.DeepEquals(route["generatorVersion"], new JValue(GeneratorVersion)))
            throw new InvalidDataException(StoryText.Get("saveVersion"));
        if ((int?)save["biome"] != FallbackBiome || save["runSettings"] is not JArray ||
            (bool?)save["body"]?[nameof(Body.hasCargo)] != true || route["seed"]?.Type != JTokenType.Integer ||
            !uint.TryParse((string?)route["seed"], out uint seed))
            throw new InvalidDataException(StoryText.Get("saveRoute"));
        return seed;
    }

    private static bool CheckLoadAtMenu(string fileName)
    {
        try
        {
            ReadRoute(JObject.Parse(SaveSystem.Unzip(File.ReadAllBytes(fileName))));
            return true;
        }
        catch (InvalidDataException ex)
        {
            Plugin.Log.LogWarning(ex.Message);
            if (ConsoleScript.instance) ConsoleScript.instance.Alert(ex.Message);
            return false;
        }
        catch (Exception ex) when (ex is JsonException or IOException or FormatException or OverflowException or ArgumentException)
        {
            return true;
        }
    }

    private static JObject ParseSave(JObject save)
    {
        readingSave = null;
        var seed = ReadRoute(save);
        if (seed.HasValue)
            ((JArray)save["runSettings"]!).Add(new JObject { ["Item1"] = FlowRules.Setting, ["Item2"] = true });
        readingSave = seed;
        return save;
    }

    private static void RestorePeakRoute()
    {
        if (readingSave is not uint seed) return;
        readingSave = null;
        PlayerCamera.main.body.cargo.SetActive(true);
        Queue(WorldGeneration.world, seed);
    }

    private static void ResetRead() => readingSave = null;

    private static int ExitBiome(WorldGeneration world) => EndingRoom.Active ? Biome :
        EntranceAvailable(world) ? -1 : world.biomeDepth;
    internal static int NonPeakBiome(WorldGeneration world) => IsPeakWorld(world) ? -1 : world.biomeDepth;

    internal static void PatchExitTest(IList<CodeInstruction> codes)
    {
        var depth = AccessTools.Field(typeof(WorldGeneration), nameof(WorldGeneration.biomeDepth));
        var alive = AccessTools.PropertyGetter(typeof(Body), nameof(Body.alive));
        var check = Enumerable.Range(0, codes.Count - 1).Single(i => codes[i].LoadsField(depth) && codes[i + 1].LoadsConstant(Biome) &&
            codes.Skip(i + 2).Take(8).Any(c => c.Calls(alive)));
        codes[check].opcode = OpCodes.Call;
        codes[check].operand = PatchSet.Method(typeof(PeakRoute), nameof(ExitBiome));
    }

    private static IEnumerable<CodeInstruction> ReplaceCall(IEnumerable<CodeInstruction> instructions, MethodInfo from, string to)
    {
        var codes = instructions.ToList();
        var call = codes.Single(c => c.Calls(from));
        call.opcode = OpCodes.Call;
        call.operand = PatchSet.Method(typeof(PeakRoute), to);
        return codes;
    }

    private static IEnumerable<CodeInstruction> ContinueCall(IEnumerable<CodeInstruction> instructions) =>
        ReplaceCall(instructions, PatchSet.Method(typeof(WorldGeneration), "RegenerateWorld"), nameof(Continue));
    internal static IEnumerable<CodeInstruction> SaveCall(IEnumerable<CodeInstruction> instructions) =>
        ReplaceCall(instructions, PatchSet.Method(typeof(SaveSystem), "SaveGame"), nameof(SaveAtExit));
    private static IEnumerable<CodeInstruction> ZipCall(IEnumerable<CodeInstruction> instructions) =>
        ReplaceCall(instructions, PatchSet.Method(typeof(SaveSystem), "Zip"), nameof(ZipSave));
    private static IEnumerable<CodeInstruction> LoadCall(IEnumerable<CodeInstruction> instructions)
    {
        var codes = instructions.ToList();
        var parse = AccessTools.Method(typeof(JObject), nameof(JObject.Parse), new[] { typeof(string) });
        var site = codes.Single(c => c.Calls(parse) || (c.opcode == OpCodes.Call && c.operand is MethodInfo m &&
            m.DeclaringType?.FullName == "CUCoreLib.Patches.SaveSystemPatches" && m.Name == "ParseSave" &&
            m.ReturnType == typeof(JObject) && m.GetParameters() is [{ ParameterType: var input }] && input == typeof(string)));
        codes.Insert(codes.IndexOf(site) + 1, new CodeInstruction(OpCodes.Call, PatchSet.Method(typeof(PeakRoute), nameof(ParseSave))));
        return codes;
    }

    private static IEnumerable<CodeInstruction> Regenerate(IEnumerable<CodeInstruction> instructions)
    {
        var codes = instructions.ToList();
        var depth = AccessTools.Field(typeof(WorldGeneration), nameof(WorldGeneration.biomeDepth));
        var stores = codes.Where(c => c.StoresField(depth)).ToArray();
        if (stores.Length != 2) throw new InvalidOperationException("Peak: next layer assignments changed.");
        foreach (var store in stores)
        {
            store.opcode = OpCodes.Call;
            store.operand = PatchSet.Method(typeof(PeakRoute), nameof(SetNextBiome));
        }
        return codes;
    }

    internal static void Install(Harmony h)
    {
        void Patch(Type target, string method, string patch, string kind = "transpiler") =>
            PatchSet.Add(h, PatchSet.Method(target, method), typeof(PeakRoute), patch, kind);
        var world = typeof(WorldGeneration);
        Patch(world, "ContinueRun", nameof(AllowExitClick), "prefix");
        Patch(world, "ContinueRun", nameof(ContinueCall));
        Patch(world, "SaveAndExit", nameof(AllowExitClick), "prefix");
        Patch(world, "SaveAndExit", nameof(SaveCall));
        Patch(world, "InstantiateWorld", nameof(Allocate), "prefix");
        Patch(world, "OnDestroy", nameof(ForgetWorld), "postfix");
        PatchSet.Add(h, PatchSet.Iterator(world, "RegenerateWorld"), typeof(PeakRoute), nameof(Regenerate), "transpiler");
        Patch(typeof(PreRunScript), "LoadRun", nameof(CheckLoadAtMenu), "prefix");
        Patch(typeof(SaveSystem), "SaveGame", nameof(ZipCall));
        Patch(typeof(SaveSystem), "TryLoadGame", nameof(ResetRead), "prefix");
        Patch(typeof(SaveSystem), "TryLoadGame", nameof(LoadCall));
        Patch(typeof(SaveSystem), "TryLoadGame", nameof(RestorePeakRoute), "postfix");
        Patch(typeof(SaveSystem), "TryLoadGame", nameof(ResetRead), "finalizer");
    }
}
