using System;
using System.Collections;
using HarmonyLib;
using System.Collections.Generic;
using UnityEngine;

namespace TheMountaineer;

internal static class WorldSetup
{
    private static readonly AccessTools.FieldRef<WorldGeneration, ushort[,]> BlocksField =
        AccessTools.FieldRefAccess<WorldGeneration, ushort[,]>("worldBlocks");
    internal static ushort[,] Blocks(WorldGeneration w) => BlocksField(w);
    private static ushort[,]? prepared;
    private static Vector2 landing;
    private static int biome;
    private static readonly Dictionary<int, Vector2> landings = new Dictionary<int, Vector2>();

    internal static Vector2Int? PreparedLandingCell(WorldGeneration world) =>
        ReferenceEquals(prepared, Blocks(world)) && biome == world.biomeDepth ? world.WorldToBlockPos(landing) : null;

    internal static IEnumerator After(IEnumerator original, Action action)
    {
        try { while (original.MoveNext()) yield return original.Current; }
        finally { (original as IDisposable)?.Dispose(); }
        action();
    }
    internal static void TerrainFinished(ref IEnumerator __result) => __result = After(__result, Prepare);
    internal static void EntitiesFinished(ref IEnumerator __result) => __result = After(__result, FinishSafety);

    internal static void Prepare()
    {
        prepared = null;
        landings.Clear();
        if (!Mode.Active) return;
        var w = WorldGeneration.world;
        biome = w.biomeDepth;
        landing = MakeLanding(w, 0);
        prepared = Blocks(w);
        landings[0] = landing;
        if (biome == 10)
        {
            for (int x = 8; x < w.width - 8; x++)
            for (int y = 0; y < 4; y++) Blocks(w)[x, y] = 0;
        }
        Plugin.Log.LogInfo($"登山者：第 {biome + 1} 层入口 {landing}，方向 {(biome < 10 ? "向上" : "向下")}。");
    }
    private static Vector2 MakeLanding(WorldGeneration w, int offset)
    {
        var blocks = Blocks(w);
        var liquids = FluidManager.main.fluid;
        Landing p = LandingPlanner.Find(blocks, liquids, biome, (int)w.halfWidth + offset);
        for (int x = p.X - 5; x <= p.X + 5; x++)
        {
            if (p.NeedsPlatform) blocks[x, p.Floor] = 5;
            for (int y = Math.Max(0, p.Floor); y <= p.Floor + 12; y++)
            {
                if (p.OnBoundary || (p.NeedsPlatform && y > p.Floor)) blocks[x, y] = 0;
                liquids[x, y] = 0;
            }
        }
        if (biome >= 1 && biome <= 9)
            EntrancePassage.Open(blocks, liquids, p);
        return w.BlockToWorldPos(new Vector2Int(p.X, p.Floor + 3));
    }
    internal static Vector2 GetLanding(float preferredWorldX)
    {
        var w = WorldGeneration.world;
        if (!ReferenceEquals(prepared, Blocks(w)) || biome != w.biomeDepth) Prepare();
        int key = Mathf.RoundToInt(preferredWorldX);
        if (landings.TryGetValue(key, out Vector2 existing)) return existing;
        Vector2 chosen = MakeLanding(w, key);
        landings[key] = chosen;
        if (!TogetherBridge.IsClient) CleanLanding(w, chosen);
        w.UpdateWorld();
        return chosen;
    }
    internal static bool PlaceBody(Body __instance)
    {
        if (!Mode.Active || TogetherBridge.IsClient) return true;
        __instance.transform.position = GetLanding(0f);
        __instance.SetVelocity(Vector2.zero);
        if (PlayerCamera.main != null && PlayerCamera.main.body == __instance)
            PlayerCamera.main.transform.position = __instance.transform.position;
        return false;
    }
    internal static void FinishSafety()
    {
        if (!Mode.Active || TogetherBridge.IsClient) return;
        var w = WorldGeneration.world;
        foreach (Vector2 point in landings.Values) CleanLanding(w, point);
    }
    private static void CleanLanding(WorldGeneration w, Vector2 point)
    {
        var center = w.WorldToBlockPos(point);
        for (int x = Math.Max(0, center.x - 5); x <= Math.Min((int)w.width - 1, center.x + 5); x++)
        for (int y = Math.Max(0, center.y - 4); y <= Math.Min((int)w.height - 1, center.y + 7); y++)
        {
            FluidManager.main.SetLiquid(x, y, 0);
            if (Blocks(w)[x, y] == 36) w.SetBlock(new Vector2Int(x, y), 1);
        }
    }
    internal static bool Arrow(ArrowGuide __instance, Vector3 ___origPos, SpriteRenderer ___spriteRenderer)
    {
        if (!Mode.Active) return true;
        bool up = Mode.Up;
        if (up) ___origPos.y = -___origPos.y;
        __instance.transform.position = ___origPos + Vector3.up * Mathf.Sin(Time.time);
        ___spriteRenderer.flipY = up;
        ___spriteRenderer.enabled = !PeakRoute.IsPeak && (WorldGeneration.world.biomeDepth != PeakRoute.Biome || PeakRoute.EntranceAvailable(WorldGeneration.world));
        return false;
    }
}
