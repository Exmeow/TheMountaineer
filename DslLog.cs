using System.Linq;
using UnityEngine;

namespace TheMountaineer;

internal sealed class DslLog : MonoBehaviour
{
    internal string Text = "";

    private static readonly int[] FirstLayer = { 1, 2, 2, 3, 3, 4, 5, 6, 6, 7, 7, 7 };
    private static readonly string[] Entries = StoryText.ReadStrings("DslLogs");

    internal static string Pick(int layer, uint siteSeed)
    {
        var pool = Enumerable.Range(0, FirstLayer.Length)
            .Where(i => layer >= FirstLayer[i] && layer < FirstLayer[i] + 3).ToArray();
        var rng = new System.Random(unchecked((int)(siteSeed ^ 0x71ab34efU)));
        return Entries[pool[rng.Next(pool.Length)]];
    }
}
