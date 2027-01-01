using System.Linq;
using LiteNetLib;
using LiteNetLib.Utils;
using Together;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

namespace TheMountaineer;

internal static class WoodenScaffold
{
    internal const string Id = "themountaineer_wooden_scaffolding";
    private static string Name => StoryText.Get("scaffold");
    private static string Description => StoryText.Get("scaffoldDesc");
    private static GameObject? prefab;

    internal static void Install(Harmony h)
    {
        void Patch(Type type, string target, string method, string kind = "prefix") =>
            PatchSet.Add(h, PatchSet.Method(type, target), typeof(WoodenScaffold), method, kind);
        Patch(typeof(Item), nameof(Item.SetupItems), nameof(RegisterItem), "postfix");
        Patch(typeof(Locale), nameof(Locale.GetItem), nameof(Translate));
        PatchSet.Add(h, AccessTools.Method(typeof(Resources), "Load", new[] { typeof(string), typeof(Type) }),
            typeof(WoodenScaffold), nameof(Load), "prefix");
        Patch(typeof(Recipes), nameof(Recipes.SetUpRecipes), nameof(RegisterRecipe), "postfix");
        Patch(typeof(Recipes), nameof(Recipes.RandomRecipeIndex), nameof(ExcludeOrdinaryBlueprint), "postfix");
        Patch(typeof(Recipe), "get_visible", nameof(Allowed));
        Patch(typeof(Recipe), nameof(Recipe.TryMake), nameof(Allowed));
        Patch(typeof(Recipe), nameof(Recipe.GetItemsForRecipe), nameof(Allowed));
        Patch(typeof(WorldGeneration), "Awake", nameof(RegisterTile), "postfix");
        Patch(typeof(WorldGeneration), nameof(WorldGeneration.GetBlockInfo), nameof(Info));
        Patch(typeof(WorldGeneration), nameof(WorldGeneration.GenerateObjectAtPosFast), nameof(SparseTiles), "transpiler");
    }

    private static bool Translate(string __0, ref string __result)
    {
        if (__0 != Id && __0 != Id + "dsc") return true;
        __result = __0 == Id ? Name : Description;
        return false;
    }

    internal static Sprite Art(string name, float ppu, Vector2 pivot)
    {
        using var stream = typeof(WoodenScaffold).Assembly.GetManifestResourceStream("TheMountaineer." + name + ".png")!;
        using var bytes = new System.IO.MemoryStream();
        stream.CopyTo(bytes);
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        if (!texture.LoadImage(bytes.ToArray())) throw new InvalidOperationException(name);
        texture.filterMode = FilterMode.Point;
        texture.wrapMode = TextureWrapMode.Clamp;
        var sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), pivot, ppu);
        sprite.name = name;
        return sprite;
    }

    private static bool Load(string __0, Type __1, ref Object __result)
    {
        if (__0 != Id || (__1 != typeof(Object) && __1 != typeof(GameObject))) return true;
        if (!prefab)
        {
            var root = new GameObject("TM item templates");
            root.SetActive(false);
            Object.DontDestroyOnLoad(root);
            prefab = Object.Instantiate(Resources.Load<GameObject>("scaffoldingpack"), root.transform);
            prefab.name = Id;
            prefab.GetComponent<Item>().id = Id;
            var renderer = prefab.GetComponent<SpriteRenderer>();
            var original = renderer.sprite;
            renderer.sprite = Art("wooden_scaffolding_item", 10f / original.bounds.size.x, original.pivot / original.rect.size);
        }
        __result = prefab!;
        return false;
    }

    private static void RegisterItem()
    {
        var info = new ItemInfo
        {
            fullName = Name, description = Description, category = "utility", tags = "placeable",
            weight = .8f, scaleWeightWithCondition = true, combineable = true, value = 5,
            rec = new Recognition(0), usable = true, usableWithLMB = true, usableOnLimb = false,
            destroyAtZeroCondition = true, useAction = Place, slotRotation = 0f
        };
        info.SetTags();
        Item.GlobalItems.Add(Id, info);
    }

    private static void Place(Body body, Item item)
    {
        if (TeamDsl.Enabled && TogetherBridge.IsClient) return;
        PlaceAt(body, item, body.targetLookPos - body.transform.position);
    }

    internal static void PlaceAt(Body body, Item item, Vector2 direction)
    {
        if (!body.canPlaceBlock || item.condition <= 0) return;
        var world = WorldGeneration.world;
        var origin = body.transform.position;
        Vector2 target = (Vector2)origin + direction.normalized * 5f;
        var hit = Physics2D.Linecast(origin, target, LayerMask.GetMask("Ground"));
        if (hit) target = hit.point + hit.normal * .2f;
        var cell = world.WorldToBlockPos(target);
        if ((uint)cell.x >= world.width || (uint)cell.y >= world.height || world.GetBlock(cell) != 0) return;
        world.SetBlock(cell, ScaffoldRules.Block);
        item.condition = ScaffoldRules.Remaining(item.condition);
        if (item.condition == 0) body.attackCooldown = .5f;
        body.armsAnimator.Play("ArmsSwing", -1, 0f);
        Sound.Play("wood", target, false, true, null, 1f, 1f, false, false);
    }

    private static bool Allowed(Recipe __instance) => __instance.result.id != Id || Mode.Active;
    private static void ExcludeOrdinaryBlueprint(ref int __result)
    {
        if (!Allowed(Recipes.recipes[__result])) __result = Recipes.RandomRecipeIndex();
    }
    private static void RegisterRecipe()
    {
        var items = new List<RecipeItem>();
        for (int i = 0; i < 5; i++) items.Add(new RecipeItem(0f) { specific = true, specificId = "woodpanel" });
        items.Add(new RecipeItem(1f) { quality = new CraftingQuality("nails", 5f), destroyItem = false });
        items.Add(new RecipeItem(0f) { quality = "cutting", destroyItem = false });
        items.Add(new RecipeItem(0f) { quality = "hammering", destroyItem = false });
        foreach (var item in items) item.ignoredId = Id;
        Recipes.recipes.Add(new Recipe
        {
            INT = 7, category = Recipes.RecipeCategory.Utilities, index = Recipes.recipes.Count,
            result = new RecipeResult { id = Id }, items = items
        });
    }

    private static void RegisterTile(WorldGeneration __instance)
    {
        ref var tiles = ref __instance.tiles;
        if (tiles.Length <= ScaffoldRules.Block) Array.Resize(ref tiles, ScaffoldRules.Block + 1);
        if (tiles[ScaffoldRules.Block] || tiles[ScaffoldRules.Block & 255])
            throw new InvalidOperationException("Wooden scaffold tile or Together byte ID occupied");
        var tile = Object.Instantiate((Tile)tiles[21]);
        tile.name = Id;
        tile.sprite = Art("wooden_scaffolding", 8, tile.sprite.pivot / tile.sprite.rect.size);
        tiles[ScaffoldRules.Block] = tile;
    }

    private static bool Info(ushort __0, ref BlockInfo __result)
    {
        if (__0 != ScaffoldRules.Block) return true;
        __result = new BlockInfo { name = Name, health = 80, hitsound = "wood", stepsound = "Wood",
            noVariation = true, metallic = false, sleep = Body.SleepQuality.Mediocre };
        return false;
    }

    private static void IndexTile(Dictionary<TileBase, ushort> map, TileBase tile, ushort index)
    {
        map.TryAdd(tile, index);
    }

    private static IEnumerable<CodeInstruction> SparseTiles(IEnumerable<CodeInstruction> instructions)
    {
        var add = AccessTools.Method(typeof(Dictionary<TileBase, ushort>), "Add");
        foreach (var op in instructions)
        {
            if (op.Calls(add)) { op.opcode = OpCodes.Call; op.operand = PatchSet.Method(typeof(WoodenScaffold), nameof(IndexTile)); }
            yield return op;
        }
    }

    internal static void InstallTogether(Harmony h, Assembly assembly)
    {
        foreach (var (type, method) in new[] { ("SavesystemPatch", "DeserializeWorldBlocks"),
            ("WorldChunkSync", "ClientReceiver_WorldTilemapChunk") })
            PatchSet.Add(h, PatchSet.Method(assembly.GetType("Together." + type, true)!, method),
                typeof(WoodenScaffold), nameof(DecodeTiles), "transpiler");
    }

    internal static IEnumerable<CodeInstruction> DecodeTiles(IEnumerable<CodeInstruction> instructions)
    {
        foreach (var op in instructions)
        {
            if (op.operand is MethodInfo m && m.DeclaringType == typeof(ushort[,]) && m.Name == "Set")
                yield return new CodeInstruction(OpCodes.Call, PatchSet.Method(typeof(ScaffoldRules), nameof(ScaffoldRules.Decode)));
            yield return op;
        }
    }
}

internal static class TeamScaffold
{
    private const string Channel = "themountaineer.scaffold.place";

    internal static void Install(Harmony harmony)
    {
        Multiplayer.RegisterCustomServerReceiver(Channel, Receive);
        PatchSet.Add(harmony, PatchSet.Method(typeof(Body_UseItemInHand_MultiplayerPatch), "AnnouncePredictedUse"),
            typeof(TeamScaffold), nameof(Request), "prefix");
    }

    private static bool Request(ushort __0)
    {
        if (!Net.IsClient || !NetObjectRegistry.TryGetSyncInfoLive(new knetid(__0), out var info) ||
            !info.item || info.item.id != WoodenScaffold.Id) return true;
        var body = ScavPlayer.LocalPlayer.body;
        if (!body || !body.canPlaceBlock) return false;
        Vector2 direction = (body.targetLookPos - body.transform.position).normalized;
        var writer = Multiplayer.CreateNamedWriter(Channel);
        writer.Put((byte)WorldGeneration.world.biomeDepth);
        writer.Put(__0);
        writer.Put(direction.x);
        writer.Put(direction.y);
        Net.Client_Send(DeliveryMethod.ReliableOrdered, writer);
        return false;
    }

    private static void Receive(ScavPlayer player, NetDataReader reader)
    {
        var world = WorldGeneration.world;
        var body = player.body;
        if (!Mode.Active || !world.worldExists || world.generatingWorld || EndingRoom.Active || SummitFilm.Active ||
            !body || !body.conscious || reader.AvailableBytes != 11 || reader.GetByte() != world.biomeDepth ||
            !NetObjectRegistry.TryGetSyncInfoLive(new knetid(reader.GetUShort()), out var info)) return;
        var item = info.item;
        if (!item || item.id != WoodenScaffold.Id || !body.GetAllItemsThorough().Contains(item)) return;
        var direction = new Vector2(reader.GetFloat(), reader.GetFloat());
        if (!(direction.sqrMagnitude is > .99f and < 1.01f)) return;
        WoodenScaffold.PlaceAt(body, item, direction);
    }
}
