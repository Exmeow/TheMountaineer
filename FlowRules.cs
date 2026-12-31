using System;

namespace TheMountaineer;

internal static class FlowRules
{
    internal const string Setting = "themountaineer_enabled";
    internal static bool Applies(bool selected, int biome, bool ordinaryScene) => selected && ordinaryScene && biome >= 0 && biome <= 10;
    internal static bool GoesUp(int biome) => biome < 10;
    internal const float MetresPerUnit = 0.3f;
    internal const float ExitDistanceUnits = 10f / MetresPerUnit;
    internal static float ExitDistance(bool ascending, float vanilla) => ascending ? ExitDistanceUnits + (vanilla - 3.1f) : vanilla;
    internal static bool AtExit(int biome, float y, float halfHeight) => biome != 9 &&
        (GoesUp(biome) ? y > halfHeight - ExitDistanceUnits : y < -halfHeight + 5f);
    internal static float Progress(int biome, float y, float halfHeight) => GoesUp(biome) ? halfHeight + y : halfHeight - y;
    internal static bool UnsafeFloor(ushort block) => block == 0 || block == 7 || block == 14 || block == 36 || block == 39 || block == 41;
}

internal readonly struct Landing
{
    internal readonly int X;
    internal readonly int Floor;
    internal bool OnBoundary => Floor == -1;
    internal readonly bool NeedsPlatform;
    internal Landing(int x, int floor, bool needsPlatform) { X = x; Floor = floor; NeedsPlatform = needsPlatform; }
}

internal static class LandingPlanner
{
    internal static Landing Find(ushort[,] blocks, byte[,] liquids, int biome, int preferredX)
    {
        int w = blocks.GetLength(0), h = blocks.GetLength(1);
        preferredX = Math.Max(12, Math.Min(w - 13, preferredX));
        if (biome >= 1 && biome <= 9)
        {
            if (TryRange(blocks, liquids, biome, preferredX, -1, -1, true, out Landing boundary)) return boundary;
            for (int y = 0; y <= h - 13; y++)
            {
                if (TryRange(blocks, liquids, biome, preferredX, y, y, false, out Landing natural)) return natural;
                if (TryRange(blocks, liquids, biome, preferredX, y, y, true, out Landing platform)) return platform;
            }
            throw new InvalidOperationException("No safe boundary landing outside infinite rock.");
        }

        int margin = Math.Min(40, h / 8);
        int low = biome == 10 ? h - 48 : margin;
        int high = biome == 10 ? h - 20 : Math.Min(h / 4, margin + 96);
        if (TryRange(blocks, liquids, biome, preferredX, low, high, false, out Landing existing)) return existing;
        if (TryRange(blocks, liquids, biome, preferredX, low, high, true, out Landing fallback)) return fallback;
        throw new InvalidOperationException("No safe landing outside infinite rock.");
    }

    private static bool TryRange(ushort[,] blocks, byte[,] liquids, int biome, int preferredX,
        int low, int high, bool carve, out Landing best)
    {
        int w = blocks.GetLength(0), bestScore = int.MaxValue;
        best = default;
        for (int y = low; y <= high; y++)
        for (int x = 12; x < w - 12; x++)
        {
            if (biome == 5 && Math.Abs(x - w / 2) < w * 0.18f) continue;
            if (biome == 7 && Math.Abs(x - w / 2) > 6) continue;
            if (carve)
            {
                bool canCarve = true;
                for (int dx = -5; dx <= 5 && canCarve; dx++)
                for (int row = Math.Max(0, y); row <= y + 12 && canCarve; row++) canCarve = blocks[x + dx, row] != 14;
                if (!canCarve) continue;
            }
            else
            {
                if (!Clear(blocks, liquids, x, y + 1, 3, 7)) continue;
                bool floor = true;
                for (int dx = -2; dx <= 2; dx++) floor &= !FlowRules.UnsafeFloor(blocks[x + dx, y]);
                if (!floor) continue;
            }
            int score = Math.Abs(x - preferredX) + Math.Abs(y - (biome == 10 ? high : low)) * 4;
            if (score >= bestScore) continue;
            bestScore = score;
            best = new Landing(x, y, carve && y >= 0);
        }
        return bestScore != int.MaxValue;
    }

    private static bool Clear(ushort[,] blocks, byte[,] liquids, int x, int bottom, int radius, int height)
    {
        for (int dx = -radius; dx <= radius; dx++)
        for (int dy = 0; dy < height; dy++)
            if (blocks[x + dx, bottom + dy] != 0 || liquids[x + dx, bottom + dy] != 0) return false;
        return true;
    }
}
