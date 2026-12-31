using System;
using System.Collections.Generic;

namespace TheMountaineer;

internal static class EntrancePassage
{
    private static readonly (int X, int Y)[] Directions = { (0, 1), (-1, 0), (1, 0), (0, -1) };

    internal static int Open(ushort[,] blocks, byte[,] liquids, Landing landing)
    {
        var path = Find(blocks, liquids, landing, true);
        if (path == null) throw new InvalidOperationException("No passage from the boundary landing to a natural cave.");
        int removed = 0;
        foreach (var point in path)
        for (int dx = -2; dx <= 2; dx++)
        for (int dy = -3; dy <= 3; dy++)
        {
            int x = point.X + dx, y = point.Y + dy;
            if (blocks[x, y] != 0) removed++;
            blocks[x, y] = 0;
            liquids[x, y] = 0;
        }
        return removed;
    }

    internal static bool HasRoute(ushort[,] blocks, byte[,] liquids, Landing landing) => Find(blocks, liquids, landing, false) != null;

    private static List<(int X, int Y)>? Find(ushort[,] blocks, byte[,] liquids, Landing landing, bool allowDig)
    {
        int height = blocks.GetLength(1), low = landing.Floor + 4;
        int reach = Math.Min(height - 4, landing.Floor + 64);
        for (int top = Math.Min(height - 4, landing.Floor + 128); ; top = Math.Min(height - 4, top + 128))
        {
            var path = Search(blocks, liquids, landing.X, low, top, reach, allowDig);
            if (path != null || top == height - 4) return path;
        }
    }

    private static List<(int X, int Y)>? Search(ushort[,] blocks, byte[,] liquids,
        int startX, int low, int top, int reach, bool allowDig)
    {
        int width = blocks.GetLength(0), rows = top - low + 1, length = width * rows;
        var air = new bool[length];
        var diggable = new bool[length];
        var goal = new bool[length];
        var queue = new Queue<int>();
        for (int x = 10; x < width - 10; x++)
        for (int y = low; y <= top; y++)
        {
            bool clear = true, canDig = true;
            for (int dx = -2; dx <= 2; dx++)
            for (int dy = -3; dy <= 3; dy++)
            {
                clear &= blocks[x + dx, y + dy] == 0 && liquids[x + dx, y + dy] == 0;
                canDig &= blocks[x + dx, y + dy] != 14;
            }
            int index = x * rows + y - low;
            air[index] = clear;
            diggable[index] = canDig;
            if (clear && y >= reach) { goal[index] = true; queue.Enqueue(index); }
        }
        while (queue.Count != 0)
        {
            int index = queue.Dequeue(), x = index / rows, y = index % rows;
            foreach (var direction in Directions)
            {
                int nx = x + direction.X, ny = y + direction.Y;
                if (nx < 10 || nx >= width - 10 || ny < 0 || ny >= rows) continue;
                int next = nx * rows + ny;
                if (goal[next] || !air[next]) continue;
                goal[next] = true;
                queue.Enqueue(next);
            }
        }

        int start = startX * rows;
        var parent = new int[length];
        Array.Fill(parent, -2);
        parent[start] = -1;
        queue.Enqueue(start);
        while (queue.Count != 0)
        {
            int index = queue.Dequeue(), x = index / rows, y = index % rows;
            if (goal[index])
            {
                var path = new List<(int X, int Y)>();
                for (int cell = index; cell != -1; cell = parent[cell]) path.Add((cell / rows, cell % rows + low));
                return path;
            }
            foreach (var direction in Directions)
            {
                int nx = x + direction.X, ny = y + direction.Y;
                if (nx < 10 || nx >= width - 10 || ny < 0 || ny >= rows) continue;
                int next = nx * rows + ny;
                if (parent[next] != -2 || !(allowDig ? diggable[next] : air[next])) continue;
                parent[next] = index;
                queue.Enqueue(next);
            }
        }
        return null;
    }
}
