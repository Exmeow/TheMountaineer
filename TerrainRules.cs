namespace TheMountaineer;

internal static class TerrainRules
{
    internal static bool Mirrors(int biome) => biome >= 0 && biome <= 8 && biome != 5;

    internal static void MirrorVertical<T>(T[,] cells)
    {
        int width = cells.GetLength(0), height = cells.GetLength(1);
        for (int x = 0; x < width; x++)
        for (int y = 0; y < height / 2; y++)
        {
            int opposite = height - y - 1;
            T value = cells[x, y];
            cells[x, y] = cells[x, opposite];
            cells[x, opposite] = value;
        }
    }


    internal static uint MapSeed(ushort[,] cells)
    {
        uint seed = 2166136261u;
        for (int x = 0; x < cells.GetLength(0); x += 17)
        for (int y = 0; y < cells.GetLength(1); y += 19)
            seed = unchecked((seed ^ cells[x, y]) * 16777619u);
        return seed;
    }

}
