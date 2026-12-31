namespace TheMountaineer;

internal static class ScaffoldRules
{
    internal const ushort Block = 0x6BF7;
    internal static ushort Decode(ushort id) => id == (Block & 255) ? Block : id;
    internal static float Remaining(float condition) => condition - .05f <= .001f ? 0f : condition - .05f;
}
