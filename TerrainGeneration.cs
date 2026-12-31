using UnityEngine;

namespace TheMountaineer;

internal static class TerrainGeneration
{
    private static ushort[,]? oriented;
    private static object? terrainIterator;

    internal static void BeginTerrain(object __instance)
    {
        if (ReferenceEquals(terrainIterator, __instance)) return;
        terrainIterator = __instance;
        oriented = null;
    }

    internal static void BeforeStructures()
    {
        if (!Mode.Active) return;
        var world = WorldGeneration.world;
        var blocks = WorldSetup.Blocks(world);
        if (ReferenceEquals(oriented, blocks)) return;
        oriented = blocks;

        if (!TerrainRules.Mirrors(world.biomeDepth)) return;
        TerrainRules.MirrorVertical(blocks);
        TerrainRules.MirrorVertical(FluidManager.main.fluid);
        if (world.biomeDepth == 2) ReflectMarbleBackgrounds();
        if (world.biomeDepth == 7 && HarmonyLib.Traverse.Create(world).Field("tilemapback").GetValue<UnityEngine.Tilemaps.Tilemap>() is { } background)
        {
            var grid = background.transform;
            var position = grid.position;
            position.y = -position.y;
            grid.position = position;
            var scale = grid.localScale;
            scale.y = -scale.y;
            grid.localScale = scale;
        }

        world.UpdateWorld();
        foreach (var collider in world.worldGrid.GetComponentsInChildren<UnityEngine.Tilemaps.TilemapCollider2D>())
        {
            uint previous = collider.maximumTileChangeCount;
            collider.maximumTileChangeCount = 0;
            try { collider.ProcessTilemapChanges(); }
            finally { collider.maximumTileChangeCount = previous; }
        }
    }

    internal static GameObject CreateCrystal(string id, Vector2 position, float rotation)
    {
        if (Mode.Active && WorldGeneration.world.biomeDepth == 7)
        {
            position.y = -position.y;
            rotation = 180f - rotation;
        }
        return Utils.Create(id, position, rotation);
    }

    internal static Vector2Int StructureFromWorld(WorldGeneration world, Vector2 position)
    {
        Vector2Int cell = world.WorldToBlockPos(position);
        if (Mode.Active && world.biomeDepth == 9) cell.y = (int)world.height - cell.y - 1;
        return cell;
    }

    internal static Vector2Int CrystalAnchor(int x, int y) =>
        new Vector2Int(x, Mode.Active && WorldGeneration.world.biomeDepth == 7 ? 4 : y);
    private static void ReflectMarbleBackgrounds()
    {
        foreach (var transform in Object.FindObjectsOfType<Transform>())
        {
            if (transform.parent != null || transform.name != "marbleBackground(Clone)") continue;
            ReflectDecoration(transform);
            foreach (var sprite in transform.GetComponentsInChildren<SpriteRenderer>(true)) sprite.flipX = !sprite.flipX;
        }
    }

    private static void ReflectDecoration(Transform transform)
    {
        var position = transform.position;
        position.y = -position.y;
        transform.position = position;
        transform.rotation = Quaternion.Euler(0f, 0f, 180f - transform.eulerAngles.z);
    }
}
