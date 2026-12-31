using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace TheMountaineer;

internal static class PeakWorld
{
    private static PeakTerrain? terrain;
    private static GameObject? scenery;
    internal static readonly Dictionary<string, AudioClip> Music = new();
    internal static PeakShockwaveAudioPlayer? Shockwave { get; private set; }
    private static readonly List<(Transform Transform, Vector3 Position)> shiftedBorders = new();
    private static readonly List<Image> hiddenLoadingArt = new();
    private static Image? enabledLoadingBackdrop;
    internal static float? SummitX => terrain?.SummitX;
    internal static bool OnSummit(float x, float metres) => terrain?.OnSummit(x, metres) == true;
    internal static byte[]? Backwall => terrain?.Backwall;
    internal static byte[]? WallThresholds => terrain?.WallThresholds;
    internal static readonly HashSet<RectInt> Shelters = new();

    internal static bool AddShelter(RectInt area)
    {
        if (terrain == null || !Shelters.Add(area)) return false;
        terrain.AddShelter(area.xMin, area.yMin, area.xMax, area.yMax, PeakRoute.Seed);
        SkySystem.UploadPeakWall();
        return true;
    }

    internal static void Release()
    {
        if (scenery) Object.Destroy(scenery);
        scenery = null;
        foreach (var (border, original) in shiftedBorders)
            if (border) border.position = original;
        shiftedBorders.Clear();
        terrain = null;
        Shelters.Clear();
        PeakEmp.Reset();
        PeakStory.Release();
        Shockwave = null;
        foreach (var clip in Music.Values) Object.Destroy(clip);
        Music.Clear();
        PeakMoodles.Release();
        RestoreLoadingArt();
        SkySystem.UploadPeakWall();
    }

    internal static void HideLoadingArt(WorldGeneration world)
    {
        var loading = world.loadingObject;
        var backdrop = loading.GetComponent<Image>();
        if (!backdrop.enabled)
        {
            enabledLoadingBackdrop = backdrop;
            backdrop.enabled = true;
        }
        foreach (var image in loading.GetComponentsInChildren<Image>(true))
        {
            if (image.gameObject == loading || !image.enabled) continue;
            hiddenLoadingArt.Add(image);
            image.enabled = false;
        }
    }

    private static void RestoreLoadingArt()
    {
        foreach (var image in hiddenLoadingArt)
            if (image) image.enabled = true;
        hiddenLoadingArt.Clear();
        if (enabledLoadingBackdrop) enabledLoadingBackdrop!.enabled = false;
        enabledLoadingBackdrop = null;
    }

    private static IEnumerator Generate(WorldGeneration world)
    {
        world.SetLoadingText("gencreatingterrain");
        yield return null;
        bool highCoverage = WorldGeneration.runSettings.TryGetValue(RunOptions.WallCoverage, out var coverage) && coverage is 1;
        terrain = PeakTerrain.Generate(WorldSetup.Blocks(world), PeakRoute.Seed, highCoverage);
        var rng = new System.Random(unchecked((int)PeakRoute.Seed ^ 138323));
        float caveChunks = world.chunkWidth * (PeakTerrain.BaseRows / (float)WorldGeneration.CHUNKSIZE);
        for (int i = 0; i < Mathf.CeilToInt(28 * caveChunks); i++)
        {
            bool algae = i >= 10 * caveChunks;
            FluidManager.main.StartFill(new Vector2Int(rng.Next(2, PeakTerrain.Width - 2), rng.Next(1, PeakTerrain.BaseRows)),
                algae ? (byte)2 : (byte)1, algae ? 128 : 400);
            if (i % 256 == 255) yield return null;
        }
        SkySystem.UploadPeakWall();
        CreateScenery(world);
        if (TeamDsl.Enabled && TogetherBridge.IsRunning && TeamEnding.Dedicated) yield break;
        foreach (var name in new[] { "summit_wind", "EMP_end", "earth_warp" })
            yield return ExternalAudioLoader.LoadVorbis($"Peak/{name}.ogg", clip => Music.Add(name, clip));
        var shockwave = scenery!.AddComponent<PeakShockwaveAudioPlayer>();
        yield return shockwave.Load();
        Shockwave = shockwave;
    }

    private static void CreateScenery(WorldGeneration world)
    {
        scenery = new GameObject("Peak scenery");
        scenery.transform.SetParent(world.transform, false);
        int ground = LayerMask.NameToLayer("Ground");
        for (int side = -1; side <= 1; side += 2)
        {
            var boundary = new GameObject("Peak lateral boundary") { layer = ground };
            boundary.transform.SetParent(scenery.transform, false);
            boundary.transform.position = new Vector2(side * (world.halfWidth + 0.5f), 0f);
            boundary.AddComponent<BoxCollider2D>().size = new Vector2(1f, world.height + 128f);
        }
        foreach (var renderer in Object.FindObjectsOfType<SpriteRenderer>())
        {
            if (!renderer.name.StartsWith("Square", StringComparison.Ordinal)) continue;
            Bounds bounds = renderer.bounds;
            float y = Mathf.Abs(bounds.center.y);
            if (bounds.size.x < 900f || y < 450f || y > 1050f) continue;
            var border = renderer.transform;
            shiftedBorders.Add((border, border.position));
            float targetY = Mathf.Sign(bounds.center.y) * (world.halfHeight + bounds.extents.y);
            border.position += Vector3.up * (targetY - bounds.center.y);
        }
    }

    private static IEnumerator PlaceEntities(WorldGeneration world)
    {
        yield return null;
        var map = terrain!;
        foreach (var (x, firstAir, anchor) in map.Ropes)
        {
            var top = world.BlockToWorldPos(new Vector2Int(x, anchor)) + Vector2.down * 0.5f;
            var bottom = world.BlockToWorldPos(new Vector2Int(x, firstAir)) - Vector2.up * 0.5f;
            var rope = Utils.Create("climbingropeextended", top, 0f);
            var climb = rope.GetComponent<Climbable>();
            climb.points.Add(bottom);
            climb.points.Add(top);
            rope.transform.GetChild(0).localScale = new Vector2(1f, (top.y - bottom.y) / 25f);
        }
        float density = world.totalLootRarity * (PeakTerrain.BaseRows / (float)PeakTerrain.Height);
        var med = Resources.Load<GameObject>("medcrate");
        var container = Resources.Load<GameObject>("containercrate");
        var food = Resources.Load<GameObject>("foodbox");
        foreach (var (prefab, min, max) in new[] { (med, 0.18f, 0.2f), (container, 0.05f, 0.07f), (food, 0.10f, 0.13f) })
            world.DistributeEntities(prefab, min * density, max * density, 3f, 180f);
        world.DistributeEntities(Resources.Load<GameObject>("dropcapsule"), 0.12f * density, 0.13f * density, 1f, 180f);
        var rng = new System.Random(unchecked((int)PeakRoute.Seed ^ 821922));
        foreach (var (x, y, roll) in map.Ledges)
        {
            if (y < PeakTerrain.BaseRows || rng.NextDouble() >= 0.35 * world.totalLootRarity ||
                Physics2D.OverlapBox(world.BlockToWorldPos(new Vector2Int(x, y + 1)), new Vector2(3f, 3f), 0f, LayerMask.GetMask("Ground"))) continue;
            Object.Instantiate(roll < 0.52 ? med : roll < 0.685 ? container : food, world.BlockToWorldPos(new Vector2Int(x, y + 1)), Quaternion.identity);
        }
        var bandage = Resources.Load<GameObject>("bandage");
        int attempts = Mathf.CeilToInt(world.chunkWidth * world.chunkHeight * 0.25f * density);
        int mask = LayerMask.GetMask("Ground");
        for (int i = 0; i < attempts; i++)
        {
            Vector2 pos = world.BlockToWorldPos(new Vector2Int(rng.Next(3, PeakTerrain.Width - 3), rng.Next(16, PeakTerrain.BaseRows)));
            if (Physics2D.OverlapPoint(pos, mask)) continue;
            var hit = Physics2D.Raycast(pos, Vector2.down, WorldGeneration.CHUNKSIZE, mask);
            if (hit) Object.Instantiate(bandage, hit.point + Vector2.up, Quaternion.Euler(0, 0, rng.Next(360)))
                .GetComponent<Item>().condition = rng.Next(1, 4) * 0.33f;
        }
    }

    private static bool GenerateTerrain(WorldGeneration __instance, ref IEnumerator __result)
    {
        if (!PeakRoute.IsPeakWorld(__instance)) return true;
        __result = Generate(__instance);
        return false;
    }
    private static bool GenerateEntities(WorldGeneration __instance, ref IEnumerator __result)
    {
        if (!PeakRoute.IsPeakWorld(__instance)) return true;
        __result = PlaceEntities(__instance);
        return false;
    }
    private static bool SkipIterator(ref IEnumerator __result)
    {
        if (!PeakRoute.IsPeak) return true;
        __result = Array.Empty<object>().GetEnumerator();
        return false;
    }
    private static bool NotPeak() => !PeakRoute.IsPeak;
    private static void RestoreEnvironment(WorldGeneration __instance, ref IEnumerator __result)
    {
        if (PeakRoute.IsPeakWorld(__instance)) __result = WorldSetup.After(__result, () => __instance.currentTempCurve = 1);
    }
    private static void Finish(WorldGeneration __instance, ref IEnumerator __result)
    {
        if (!PeakRoute.IsPeakWorld(__instance)) return;
        __result = WorldSetup.After(__result, () =>
        {
            RestoreLoadingArt();
            if (MusicManager.main) MusicManager.main.StopSong();
            __instance.caveAudio.Stop();
            if (WWMRLight.inst) WWMRLight.inst.light.enabled = false;
        });
    }

    private static bool HoldQuake(WorldGeneration world)
    {
        if (!PeakRoute.IsPeakWorld(world) && !EndingRoom.Active)
            return Mode.Selected && TogetherBridge.IsRunning && (world.generatingWorld || !world.worldExists);
        world.earthquakeTime = world.earthquakeIntensity = 0f;
        world.earthquakeSource.volume = 0f;
        return true;
    }

    internal static void PatchQuake(List<CodeInstruction> codes, ILGenerator generator)
    {
        var delay = AccessTools.Field(typeof(WorldGeneration), nameof(WorldGeneration.earthquakeDelay));
        var fungus = AccessTools.Field(typeof(WorldGeneration), nameof(WorldGeneration.fungusRainIntensity));
        int start = codes.FindIndex(c => c.LoadsField(delay)) - 2;
        int end = codes.FindIndex(c => c.StoresField(fungus)) - 2;
        if (start < 0 || end <= start || codes[start].opcode != OpCodes.Ldarg_0 || codes[end].opcode != OpCodes.Ldarg_0)
            throw new InvalidOperationException("Peak: earthquake update boundaries changed.");
        var skip = generator.DefineLabel();
        ((IList)AccessTools.Field(typeof(CodeInstruction), "labels").GetValue(codes[end])).Add(skip);
        var load = new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(codes[start]);
        codes.InsertRange(start, new[] { load, new CodeInstruction(OpCodes.Call, PatchSet.Method(typeof(PeakWorld), nameof(HoldQuake))), new CodeInstruction(OpCodes.Brtrue, skip) });
    }

    private static void AnnounceLayer(PlayerCamera camera, string text, bool sound) =>
        camera.DoAlert(PeakRoute.IsPeak ? StoryText.Format("peakAlert",Locale.GetOther("layer"),11,StoryText.Get("peak")) : text, sound);

    private static IEnumerable<CodeInstruction> SkipBlueHeartEffects(IEnumerable<CodeInstruction> instructions)
    {
        var codes = instructions.ToList();
        var depth = AccessTools.Field(typeof(WorldGeneration), nameof(WorldGeneration.biomeDepth));
        int count = 0;
        for (int i = 0; i + 1 < codes.Count; i++)
            if (codes[i].LoadsField(depth) && codes[i + 1].LoadsConstant(PeakRoute.Biome))
            {
                codes[i].opcode = OpCodes.Call;
                codes[i].operand = PatchSet.Method(typeof(PeakRoute), nameof(PeakRoute.NonPeakBiome));
                count++;
            }
        var alert = PatchSet.Method(typeof(PlayerCamera), nameof(PlayerCamera.DoAlert));
        foreach (var layerAlert in codes.Where(c => c.Calls(alert)))
        {
            layerAlert.opcode = OpCodes.Call;
            layerAlert.operand = PatchSet.Method(typeof(PeakWorld), nameof(AnnounceLayer));
        }
        if (count == 0) throw new InvalidOperationException("Peak: inherited depth-9 effects changed.");
        return codes;
    }

    private static uint BarrelRows(WorldGeneration world) => PeakRoute.IsPeakWorld(world) ?
        (PeakTerrain.BaseRows + 63u) / 64u : world.chunkHeight;
    private static IEnumerable<CodeInstruction> LimitBarrels(IEnumerable<CodeInstruction> instructions)
    {
        var height = AccessTools.Field(typeof(WorldGeneration), nameof(WorldGeneration.chunkHeight));
        var codes = instructions.ToList();
        var code = codes.Single(c => c.LoadsField(height));
        code.opcode = OpCodes.Call;
        code.operand = PatchSet.Method(typeof(PeakWorld), nameof(BarrelRows));
        return codes;
    }

    private static void UpdateEmp(WorldGeneration __instance) => PeakEmp.Tick(__instance, Time.deltaTime);
    private static void StripCameraSway(PlayerCamera __instance) => PeakEmp.StripCameraSway(__instance);
    private static void ApplyCameraSway(PlayerCamera __instance) => PeakEmp.ApplyCameraSway(__instance);

    private static bool AllowSpecificModifier(int index) => !Mode.Active ||
        (uint)index >= LayerModifier.availableModifiers.Length || LayerModifier.availableModifiers[index] is not UnchippedModifier;

    private static void FilterUnchippedModifier(out LayerModifier[]? __state)
    {
        __state = null;
        if (!Mode.Active) return;
        __state = LayerModifier.availableModifiers;
        LayerModifier.availableModifiers = __state.Where(m => m is not UnchippedModifier).ToArray();
    }

    private static void RestoreLayerModifiers(LayerModifier[]? __state)
    {
        if (__state != null) LayerModifier.availableModifiers = __state;
    }

    internal static void Install(Harmony h)
    {
        void Patch(Type target, string method, string patch, string kind = "prefix") =>
            PatchSet.Add(h, PatchSet.Method(target, method), typeof(PeakWorld), patch, kind);
        var world = typeof(WorldGeneration);
        Patch(world, "WorldGenerateTerrain", nameof(GenerateTerrain));
        Patch(world, "WorldPlaceEntities", nameof(GenerateEntities));
        Patch(world, "WorldGenerateWorldBorders", nameof(SkipIterator));
        Patch(world, "WorldPreprocess", nameof(RestoreEnvironment), "postfix");
        Patch(world, "FinishWorldGeneration", nameof(Finish), "postfix");
        Patch(world, "Update", nameof(UpdateEmp), "postfix");
        Patch(typeof(PlayerCamera), "HandleCameraPosition", nameof(StripCameraSway));
        Patch(typeof(PlayerCamera), "HandleCameraPosition", nameof(ApplyCameraSway), "postfix");
        Patch(world, "ApplyLayerModifiers", nameof(NotPeak));
        Patch(world, "ApplyLayerModifiers", nameof(FilterUnchippedModifier));
        Patch(world, "ApplyLayerModifiers", nameof(RestoreLayerModifiers), "finalizer");
        Patch(world, "ApplySpecificModifier", nameof(AllowSpecificModifier));
        Patch(world, "DistributeMiniBarrels", nameof(LimitBarrels), "transpiler");
        Patch(typeof(MusicManager), "PlayLayerSong", nameof(NotPeak));
        Patch(typeof(Body), "HandlePeriodicChecks", nameof(SkipBlueHeartEffects), "transpiler");
        PatchSet.Add(h, PatchSet.Iterator(world, "FinishWorldGeneration"), typeof(PeakWorld), nameof(SkipBlueHeartEffects), "transpiler");
    }
}
