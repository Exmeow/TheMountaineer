using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;

namespace TheMountaineer;

internal static class MetadataItem
{
    internal const string Id = "themountaineer_metadata";
    internal const string RemainingField = "theMountaineerMetadataSeconds";
    internal static readonly RunSettingFloat SavedRemaining = new(RemainingField);
    private static GameObject? prefab;
    private static AudioSource? loop;
    private static bool describedAsUnlocked;

    internal static float Remaining => WorldGeneration.runSettings != null &&
        WorldGeneration.runSettings.TryGetValue(RemainingField, out var value) && value is float seconds ? seconds : 0f;

    internal static void Install(Harmony h)
    {
        void Patch(System.Type type, string target, string method, string kind = "prefix") =>
            PatchSet.Add(h, PatchSet.Method(type, target), typeof(MetadataItem), method, kind);
        Patch(typeof(Item), nameof(Item.SetupItems), nameof(Register), "postfix");
        Patch(typeof(Locale), nameof(Locale.GetItem), nameof(Translate));
        PatchSet.Add(h, AccessTools.Method(typeof(Resources), "Load", new[] {typeof(string), typeof(System.Type)}),
            typeof(MetadataItem), nameof(Load), "prefix");
        Patch(typeof(WorldGeneration), "Start", nameof(StartRun));
        Patch(typeof(WorldGeneration), "OnDestroy", nameof(EndRun));
        Patch(typeof(PlayerCamera), "TryPerformUIActions", nameof(Drop));
    }

    private static string Description(bool unlocked) => StoryText.Get("metadataIntro") + "\n" +
        StoryText.Get(unlocked ? "metadataUse" : "metadataLocked");

    private static bool Translate(string __0, ref string __result)
    {
        if (__0 != Id && __0 != Id + "dsc") return true;
        __result = __0 == Id ? StoryText.Get("metadataItem") : Description(DslSequence.HasModule(WorldGeneration.world));
        return false;
    }

    private static void Register()
    {
        describedAsUnlocked = false;
        var info = new ItemInfo
        {
            fullName = StoryText.Get("metadataItem"), description = Description(false),
            category = "utility", weight = .05f, value = 35, rec = new Recognition(11)
        };
        info.SetTags();
        Item.GlobalItems.Add(Id, info);
    }

    private static void StartRun()
    {
        var pool = ItemLootPool.pool["utility"];
        pool.RemoveAll(id => id == Id);
        if (Mode.Selected) pool.Add(Id);
        RefreshDescription(WorldGeneration.world);
    }

    private static void EndRun()
    {
        ItemLootPool.pool["utility"].Remove(Id);
        loop = null;
    }

    private static bool Load(string __0, System.Type __1, ref Object __result)
    {
        if (__0 != Id || (__1 != typeof(Object) && __1 != typeof(GameObject))) return true;
        if (!prefab)
        {
            var root = new GameObject("DSL item template");
            root.SetActive(false);
            Object.DontDestroyOnLoad(root);
            prefab = Object.Instantiate(Resources.Load<GameObject>("titaniumsheet"), root.transform);
            prefab.name = Id;
            prefab.GetComponent<Item>().id = Id;
            var sprite = WoodenScaffold.Art("DSL_chip", 8f, Vector2.one * .5f);
            prefab.GetComponent<SpriteRenderer>().sprite = sprite;
            if (prefab.TryGetComponent<BoxCollider2D>(out var box))
            {
                box.offset = Vector2.zero;
                box.size = sprite.bounds.size;
            }
        }
        __result = prefab!;
        return false;
    }

    private static bool Drop(PlayerCamera __instance, List<RaycastResult> __0, ref bool __result)
    {
        var item = __instance.dragItem;
        if (!item || item.id != Id || __0.Count == 0 || !Mode.Active || PauseHandler.paused ||
            !__instance.woundView.activeSelf || !__instance.body.conscious) return true;
        var world = WorldGeneration.world;
        var view = DslSequence.GetAbilityView(world);
        if (view == null || !view.IsDropTarget(__0[0].gameObject) || !DslSequence.HasModule(world) ||
            DslSequence.IsPresentationLocked(world)) return true;

        if (TeamDsl.Enabled && TogetherBridge.IsClient) TeamDsl.RequestChip(item);
        else Consume(__instance.body, item);
        __result = true;
        return false;
    }

    internal static void Consume(Body body, Item item)
    {
        if (body.HoldingItem(item)) body.DropItem(item);
        else if (item.ParentContainer()) item.ParentContainer().UnloadItem(item);
        Object.Destroy(item.gameObject);
        WorldGeneration.runSettings[RemainingField] = Remaining + 10f;
    }

    internal static float Advance(WorldGeneration world, float dt)
    {
        float before = Remaining;
        if (before <= 0 || !world.worldExists || world.generatingWorld || !DslSequence.HasModule(world)) return 0;
        float after = Mathf.Max(0, before - dt);
        WorldGeneration.runSettings[RemainingField] = after;
        return 2f * (before - after);
    }

    private static void RefreshDescription(WorldGeneration world)
    {
        bool unlocked = DslSequence.HasModule(world);
        if (describedAsUnlocked == unlocked) return;
        Item.GetItem(Id).description = Description(unlocked);
        describedAsUnlocked = unlocked;
    }

    internal static void UpdateAudio(WorldGeneration world)
    {
        RefreshDescription(world);
        if (Remaining > 0 && Mode.Active && world.worldExists && !world.generatingWorld && DslAudio.MetadataLoop)
        {
            if (!loop)
            {
                var go = new GameObject("DSL metadata processing");
                go.transform.SetParent(world.transform, false);
                loop = go.AddComponent<AudioSource>();
                loop.clip = DslAudio.MetadataLoop;
                loop.loop = true;
                loop.Play();
            }
            loop!.volume = 1;
            if (PauseHandler.paused || Time.timeScale <= 0) loop.Pause();
            else if (!loop.isPlaying) loop.UnPause();
        }
        else if (loop)
        {
            loop!.volume = Mathf.MoveTowards(loop.volume, 0, Time.unscaledDeltaTime * 5);
            if (loop.volume == 0)
            {
                Object.Destroy(loop.gameObject);
                loop = null;
            }
        }
    }
}
