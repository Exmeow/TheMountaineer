using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace TheMountaineer;

internal static class DslStructures
{
    internal const ushort Scaffolding = 21, Leaves = 25, Ice = 27;
    internal const int FrameSize = 8;
    internal const int LeafReach = 5, FootprintSize = 2 * LeafReach + FrameSize;
    private const int VerticalMargin = 40;
    private const float SitesPerChunk = 0.032f;
    private const int IceOrder = -8900;
    internal static readonly Vector2Int HalfFrame = Vector2Int.one * (FrameSize / 2);
    private static Sprite? baseSprite, emittingSprite;
    private static Material? unlit;

    internal static bool Eligible(WorldGeneration world) => Mode.Active && world.biomeDepth >= 0 && world.biomeDepth <= 8;

    internal static void Install(Harmony harmony)
    {
        var world = typeof(WorldGeneration);
        PatchSet.Add(harmony, PatchSet.Method(world, "WorldPlaceChip"), typeof(DslStructures), nameof(ReplaceChip), "prefix");
        PatchSet.Add(harmony, PatchSet.Method(world, "Update"), typeof(DslStructures), nameof(DisableMerc), "prefix");
        PatchSet.Add(harmony, PatchSet.Method(world, "UpdateAllBackgroundColors"), typeof(DslStructures), nameof(RefreshIceTint), "postfix");
        PatchSet.Add(harmony, PatchSet.Method(typeof(SurvivorNote), "Start"), typeof(DslStructures), nameof(InitializeNote), "prefix");
    }

    private static void DisableMerc(WorldGeneration __instance)
    {
        if (!Mode.Active) return;
        __instance.canStartMercRun = false;
        __instance.isMercRun = false;
    }

    private static bool ReplaceChip(WorldGeneration __instance, ref IEnumerator __result)
    {
        if (!Mode.Active) return true;
        DisableMerc(__instance);
        __result = Eligible(__instance) && (!TogetherBridge.IsRunning || TogetherBridge.PeakReady)
            ? Place(__instance) : Array.Empty<object>().GetEnumerator();
        return false;
    }

    private static void RefreshIceTint(WorldGeneration __instance)
    {
        if (__instance.worldGrid && __instance.worldGrid.GetComponentInChildren<DslBackdrop>() is { } backdrop)
            backdrop.SetBackgroundColor(__instance.GetBackgroundColor());
    }

    internal static uint SiteSeed(ushort[,] blocks, int biome) =>
        unchecked(TerrainRules.MapSeed(blocks) ^ ((uint)biome * 0x9e3779b9u) ^ 0x44534c31u);

    internal static List<Vector2Int> FindSites(ushort[,] blocks, byte[,] liquid, int chunkSize, float lootRarity, uint seed, Vector2Int? entrance)
    {
        var random = new System.Random(unchecked((int)seed));
        var sites = new List<Vector2Int>();
        int width = blocks.GetLength(0), height = blocks.GetLength(1);
        for (int cy = 0; cy < height; cy += chunkSize)
        for (int cx = 0; cx < width; cx += chunkSize)
        {
            if (random.NextDouble() >= SitesPerChunk * lootRarity) continue;
            int xMin = Math.Max(cx, LeafReach), xMax = Math.Min(cx + chunkSize, width - FrameSize - LeafReach + 1);
            int yMin = Math.Max(cy, VerticalMargin), yMax = Math.Min(cy + chunkSize, height - FrameSize - VerticalMargin + 1);
            if (xMin >= xMax || yMin >= yMax) continue;
            Vector2Int? fallback = null;
            for (int attempt = 0; attempt < 64; ++attempt)
            {
                var at = new Vector2Int(random.Next(xMin, xMax), random.Next(yMin, yMax));
                if (entrance is Vector2Int entry && at.x >= entry.x - 36 - FrameSize - LeafReach && at.x <= entry.x + 36 + LeafReach &&
                    at.y >= entry.y - 36 - FrameSize - LeafReach && at.y <= entry.y + 36 + LeafReach) continue;
                if (!Fits(at) || sites.Exists(other => Math.Abs(at.x - other.x) < FootprintSize && Math.Abs(at.y - other.y) < FootprintSize))
                    continue;
                fallback ??= at;
                if (!NearCaveWall(at)) continue;
                fallback = at;
                break;
            }
            if (fallback is Vector2Int site) sites.Add(site);
        }
        return sites;

        bool Fits(Vector2Int at)
        {
            for (int x = at.x; x < at.x + FrameSize; ++x)
            for (int y = at.y; y < at.y + FrameSize; ++y)
                if (blocks[x, y] != 0 || liquid[x, y] != 0) return false;
            return true;
        }

        bool NearCaveWall(Vector2Int at)
        {
            for (int offset = 1; offset <= LeafReach; ++offset)
            for (int row = 1; row < FrameSize; row += 3)
                if (blocks[at.x - offset, at.y + row] != 0 || blocks[at.x + FrameSize - 1 + offset, at.y + row] != 0 ||
                    blocks[at.x + row, at.y - offset] != 0 || blocks[at.x + row, at.y + FrameSize - 1 + offset] != 0)
                    return true;
            return false;
        }
    }

    internal static bool IsFrame(int x, int y) => x == 0 || y == 0 || x == FrameSize - 1 || y == FrameSize - 1;
    internal static bool IsPanel(int x, int y) => x >= 3 && y >= 3 && x <= 4 && y <= 4;

    private static IEnumerator Place(WorldGeneration world)
    {
        var blocks = WorldSetup.Blocks(world);
        TogetherBridge.TrySkySeed(out uint generation);
        DslLayout? layout;
        if (TogetherBridge.IsClient)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 25.0;
            while (!TogetherBridge.TryGetDslLayout(world.biomeDepth, generation, out layout))
            {
                if (!TogetherBridge.IsClient || Time.realtimeSinceStartupAsDouble >= deadline)
                {
                    Plugin.Log.LogWarning("DSL: timed out waiting for the host layout.");
                    yield break;
                }
                yield return null;
            }
        }
        else if (TeamDsl.Enabled && TogetherBridge.IsServer && TeamRoute.TakeLayout(world, generation) is { } restored)
        {
            layout = restored;
            TogetherBridge.PublishDslLayout(layout);
        }
        else
        {
            var liquid = FluidManager.main.fluid;
            uint seed = SiteSeed(blocks, world.biomeDepth);
            var entrance = world.biomeDepth == 0 ? WorldSetup.PreparedLandingCell(world) : null;
            var anchors = FindSites(blocks, liquid, WorldGeneration.CHUNKSIZE, world.totalLootRarity, seed, entrance);
            var sites = anchors.ConvertAll(at => new DslSite(at, MakeLeaves(blocks, liquid, at, seed)));
            layout = new DslLayout(world.biomeDepth, generation, seed, sites);
            if (TogetherBridge.IsServer) TogetherBridge.PublishDslLayout(layout);
        }

        Plugin.Log.LogInfo($"DSL: layer {world.biomeDepth + 1}, {layout!.Sites.Count} structures.");
        if (layout.Consumed.Count > 0) DslSequence.Restore(world);
        if (layout.Sites.Count == 0) yield break;

        var root = new GameObject("DSL structures");
        root.transform.SetParent(world.worldGrid.transform, false);
        var backdrop = root.AddComponent<DslBackdrop>();
        backdrop.Layout = layout;
        var ice = new GameObject("Background ice", typeof(Tilemap), typeof(TilemapRenderer));
        ice.transform.SetParent(root.transform, false);
        ice.transform.position = world.BlockToWorldPos(Vector2Int.zero) - Vector2.one * 0.5f;
        var renderer = ice.GetComponent<TilemapRenderer>();
        renderer.sharedMaterial = world.defaultMat;
        renderer.sortingOrder = IceOrder;
        backdrop.Ice = ice.GetComponent<Tilemap>();
        backdrop.SetBackgroundColor(world.GetBackgroundColor());

        var shader = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
        if (!unlit) unlit = new Material(shader);
        baseSprite ??= LoadSprite("DSL_base", compensateBackground: true);
        emittingSprite ??= LoadSprite("DSL_emitting");
        var notePrefab = Resources.Load<GameObject>("LoreNote");
        foreach (var site in layout.Sites)
        {
            var at = site.Anchor;
            if (!FitsWorld(at, blocks.GetLength(0), blocks.GetLength(1))) continue;
            for (int i = 0; i < FootprintSize * FootprintSize; ++i)
                if ((site.Leaves[i / 32] & (1 << (i % 32))) != 0)
                    blocks[at.x - LeafReach + i % FootprintSize, at.y - LeafReach + i / FootprintSize] = Leaves;
            for (int y = 0; y < FrameSize; ++y)
            for (int x = 0; x < FrameSize; ++x)
            {
                bool frame = IsFrame(x, y);
                blocks[at.x + x, at.y + y] = frame ? Scaffolding : (ushort)0;
                if (!frame && !IsPanel(x, y)) backdrop.Ice.SetTile(new Vector3Int(at.x + x, at.y + y, 0), world.tiles[Ice]);
            }

            var panel = new GameObject("DSL panel");
            panel.transform.SetParent(root.transform, false);
            panel.transform.position = world.BlockToWorldPos(at + HalfFrame) - Vector2.one * 0.5f;
            var baseArt = AddSprite(panel.transform, baseSprite, world.defaultMat, IceOrder + 1);
            var emitting = AddSprite(panel.transform, emittingSprite, unlit!, IceOrder + 2);
            backdrop.Add(site.Anchor, baseArt, emitting);

            var position = world.BlockToWorldPos(at + new Vector2Int(FrameSize - 2, 1));
            var note = UnityEngine.Object.Instantiate(notePrefab, position, Quaternion.identity, root.transform);
            var building = note.GetComponent<BuildingEntity>();
            building.skipDescriptionSet = true;
            building.description = StoryText.Get("log");
            note.AddComponent<DslLog>().Text = DslLog.Pick(layout.Biome + 1, LeafSeed(layout.Seed, at));
        }
    }

    private static bool InitializeNote(SurvivorNote __instance, ref string ___loreString)
    {
        if (!__instance.TryGetComponent<DslLog>(out var log)) return true;
        ___loreString = log.Text;
        return false;
    }

    internal const int LeafWords = (FootprintSize * FootprintSize + 31) / 32;

    internal static bool FitsWorld(Vector2Int anchor, int width, int height) => anchor.x >= LeafReach && anchor.y >= LeafReach &&
        anchor.x <= width - FrameSize - LeafReach && anchor.y <= height - FrameSize - LeafReach;

    private static uint LeafSeed(uint seed, Vector2Int at) => unchecked(seed ^ ((uint)at.x * 0x9e3779b9u) ^ ((uint)at.y * 0x85ebca6bu));

    private static int[] MakeLeaves(ushort[,] blocks, byte[,] liquid, Vector2Int at, uint seed)
    {
        var leaves = new int[LeafWords];
        var seen = new bool[FootprintSize, FootprintSize];
        seed = LeafSeed(seed, at);
        var open = new Queue<Vector2Int>();
        for (int y = 0; y < FrameSize; ++y)
        for (int x = 0; x < FrameSize; ++x)
            if (IsFrame(x, y)) open.Enqueue(new Vector2Int(x, y));
        float nx = (seed & 0xffff) * 0.013f, ny = (seed >> 16) * 0.013f;
        while (open.Count > 0)
        {
            var cell = open.Dequeue();
            Visit(cell.x - 1, cell.y);
            Visit(cell.x + 1, cell.y);
            Visit(cell.x, cell.y - 1);
            Visit(cell.x, cell.y + 1);
        }
        return leaves;

        void Visit(int x, int y)
        {
            int ix = x + LeafReach, iy = y + LeafReach;
            if ((uint)ix >= FootprintSize || (uint)iy >= FootprintSize || seen[ix, iy]) return;
            seen[ix, iy] = true;
            if ((uint)x < FrameSize && (uint)y < FrameSize) return;
            if (blocks[at.x + x, at.y + y] != 0 || liquid[at.x + x, at.y + y] != 0) return;
            float u = (x - 3.5f) / 6.8f, v = (y - 3.5f) / 7.5f;
            float noise = (Mathf.PerlinNoise(nx + x * 0.16f, ny + y * 0.16f) - 0.5f) * 1.45f +
                (Mathf.PerlinNoise(nx + 37f + x * 0.37f, ny + y * 0.37f) - 0.5f) * 0.35f;
            if (u * u + v * v > 1f + noise) return;
            int i = iy * FootprintSize + ix;
            leaves[i / 32] |= 1 << (i % 32);
            open.Enqueue(new Vector2Int(x, y));
        }
    }

    private static Sprite LoadSprite(string name, bool compensateBackground = false)
    {
        using var stream = typeof(DslStructures).Assembly.GetManifestResourceStream($"TheMountaineer.{name}.png")!;
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = name, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
        if (!ImageConversion.LoadImage(texture, buffer.ToArray(), !compensateBackground) || texture.width != 16 || texture.height != 16)
            throw new InvalidDataException($"{name}.png must be a 16×16 PNG.");
        if (compensateBackground)
        {
            const float referenceTint = 0.5f;
            bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            float gain = 1f / (linear ? Mathf.GammaToLinearSpace(referenceTint) : referenceTint);
            var pixels = texture.GetPixels();
            for (int i = 0; i < pixels.Length; ++i)
            {
                Color pixel = linear ? pixels[i].linear : pixels[i];
                pixels[i] = new Color(pixel.r * gain, pixel.g * gain, pixel.b * gain, pixel.a);
            }
            UnityEngine.Object.Destroy(texture);
            texture = new Texture2D(16, 16, TextureFormat.RGBAHalf, false, true)
                { name = name, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            texture.SetPixels(pixels);
            texture.Apply(false, true);
        }
        var sprite = Sprite.Create(texture, new Rect(0f, 0f, 16f, 16f), Vector2.one * 0.5f, 8f, 0, SpriteMeshType.FullRect);
        sprite.name = name;
        return sprite;
    }

    private static SpriteRenderer AddSprite(Transform parent, Sprite sprite, Material material, int order)
    {
        var renderer = new GameObject(sprite.name).AddComponent<SpriteRenderer>();
        renderer.transform.SetParent(parent, false);
        renderer.sprite = sprite;
        renderer.sharedMaterial = material;
        renderer.sortingOrder = order;
        return renderer;
    }
}

internal sealed class DslLayout
{
    internal readonly int Biome;
    internal readonly uint Generation, Seed;
    internal readonly List<DslSite> Sites;
    internal readonly HashSet<Vector2Int> Consumed = new();

    internal DslLayout(int biome, uint generation, uint seed, List<DslSite> sites) =>
        (Biome, Generation, Seed, Sites) = (biome, generation, seed, sites);
}

internal readonly struct DslSite
{
    internal readonly Vector2Int Anchor;
    internal readonly int[] Leaves;

    internal DslSite(Vector2Int anchor, int[] leaves) => (Anchor, Leaves) = (anchor, leaves);
}

internal enum DslFlash
{
    Pulse, Final, FirstDiscovery
}

internal struct DslFlashClock
{
    private float secondsSinceFlash;
    internal bool Armed { get; private set; }

    internal DslFlash? Advance(float elapsed, float interval, float untilArmed)
    {
        float untilFlash = Mathf.Max(0f, interval - secondsSinceFlash);
        bool consume = Armed || untilArmed < untilFlash;
        Armed |= untilArmed <= elapsed;
        secondsSinceFlash += elapsed;
        if (untilFlash > elapsed) return null;
        secondsSinceFlash = 0f;
        return consume ? DslFlash.Final : DslFlash.Pulse;
    }
}

internal sealed class DslBackdrop : MonoBehaviour
{
    internal Tilemap Ice = null!;
    internal DslLayout Layout = null!;
    private readonly Dictionary<Vector2Int, Core> cores = new();
    private readonly List<Body> players = new();

    private sealed class Core
    {
        internal readonly SpriteRenderer BaseArt, Glow;
        internal AudioSource? Beep;
        internal float Fade, FadeSeconds;
        internal DslFlashClock Clock;
        internal double FinalAt;
        internal Dictionary<Body, float> Inside = new(), NextInside = new();

        internal Core(SpriteRenderer baseArt, SpriteRenderer glow) => (BaseArt, Glow) = (baseArt, glow);
    }

    internal const float FarInterval = 8f, NearInterval = 0.25f, DetectionRadius = 64f;
    private const float FlashOpacity = 0.90f, FinalFadeSeconds = 8f;

    internal Transform? NearestCore(Vector2 centre)
    {
        Transform? nearest = null;
        float best = float.PositiveInfinity;
        foreach (var pair in cores)
        {
            if (Layout.Consumed.Contains(pair.Key)) continue;
            var at = pair.Value.Glow.transform;
            float distance = ((Vector2)at.position - centre).sqrMagnitude;
            if (distance >= best) continue;
            nearest = at;
            best = distance;
        }
        return nearest;
    }

    internal static float FlashInterval(float distance) =>
        Mathf.Lerp(NearInterval, FarInterval, Mathf.InverseLerp(1f, DetectionRadius, distance));

    internal void SetBackgroundColor(Color tint)
    {
        Ice.color = tint;
        foreach (var core in cores.Values) core.BaseArt.color = tint;
    }

    internal void Add(Vector2Int anchor, SpriteRenderer baseArt, SpriteRenderer emitting)
    {
        var core = new Core(baseArt, emitting);
        cores.Add(anchor, core);
        baseArt.color = Ice.color;
        if (Layout.Consumed.Contains(anchor)) HideGlow(core);
        else UpdateGlow(core, 0f);
    }

    private static void UpdateGlow(Core core, float fade) =>
        core.Glow.color = new Color(1f, 1f, 1f, FlashOpacity * fade * fade);

    private static void HideGlow(Core core)
    {
        UpdateGlow(core, 0f);
        core.Glow.enabled = false;
        core.Glow.sprite = null;
    }

    private static Vector2 BeepOffset(Core core, Body? listener) =>
        listener ? core.Glow.transform.position - listener!.transform.position : Vector2.one * 100f;

    private static void PlayBeep(WorldGeneration world, Core core, Vector2 offset)
    {
        if (!DslAudio.Beep || DslAudio.Gain(offset.magnitude) <= 0f) return;
        if (!core.Beep)
        {
            core.Beep = core.BaseArt.transform.parent.gameObject.AddComponent<AudioSource>();
            core.Beep.clip = DslAudio.Beep;
            core.Beep.outputAudioMixerGroup = world.soundMixerGroup;
        }
        DslAudio.UpdateBeep(core.Beep!, offset);
        core.Beep!.Play();
    }

    internal void ReceiveFlash(WorldGeneration world, Vector2Int anchor, DslFlash flash, float pulseSeconds)
    {
        if (!cores.TryGetValue(anchor, out var core) || Layout.Consumed.Contains(anchor)) return;
        var local = PlayerCamera.main ? PlayerCamera.main.body : null;
        Flash(world, anchor, core, flash, pulseSeconds, BeepOffset(core, local));
    }

    private void Flash(WorldGeneration world, Vector2Int anchor, Core core, DslFlash flash, float pulseSeconds, Vector2 offset)
    {
        core.Fade = 1f;
        core.FadeSeconds = flash == DslFlash.Pulse ? pulseSeconds : FinalFadeSeconds;
        if (flash != DslFlash.Pulse)
        {
            Layout.Consumed.Add(anchor);
            core.FinalAt = Time.unscaledTimeAsDouble;
            core.Inside.Clear();
            core.NextInside.Clear();
        }
        UpdateGlow(core, 1f);
        if (flash != DslFlash.Pulse)
        {
            if (core.Beep) core.Beep!.Stop();
            DslSequence.OnCoreConsumed(world);
        }
        else PlayBeep(world, core, offset);
    }

    private void LateUpdate()
    {
        var world = WorldGeneration.world;
        if (!world || world.generatingWorld || !world.worldExists) return;
        bool paused = Time.timeScale <= 0f;
        bool authority = !TogetherBridge.IsClient;
        float elapsed = Time.unscaledDeltaTime;
        double now = Time.unscaledTimeAsDouble;
        Body? local = PlayerCamera.main ? PlayerCamera.main.body : null;
        if (authority && !paused)
        {
            players.Clear();
            TogetherBridge.CollectDslPlayers(players, local);
        }

        foreach (var pair in cores)
        {
            var (anchor, core) = (pair.Key, pair.Value);
            if (!core.Glow.enabled) continue;
            Vector2 offset = BeepOffset(core, local);
            if (core.Beep) DslAudio.UpdateBeep(core.Beep!, offset);
            if (Layout.Consumed.Contains(anchor))
            {
                float fade = 1f - (float)((now - core.FinalAt) / core.FadeSeconds);
                if (fade > 0f) UpdateGlow(core, fade);
                else HideGlow(core);
                continue;
            }
            if (paused) continue;
            if (core.Fade > 0f)
            {
                core.Fade = Mathf.Max(0f, core.Fade - elapsed / core.FadeSeconds);
                UpdateGlow(core, core.Fade);
            }
            if (!authority) continue;

            Vector2 position = core.Glow.transform.position;
            float distanceSquared = DetectionRadius * DetectionRadius;
            float untilArmed = float.PositiveInfinity;
            core.NextInside.Clear();
            float halfInterior = DslStructures.FrameSize * 0.5f - 1f;
            foreach (var player in players)
            {
                Vector2 delta = (Vector2)player.transform.position - position;
                distanceSquared = Mathf.Min(distanceSquared, delta.sqrMagnitude);
                if (core.Clock.Armed || world.cutsceneActive || Mathf.Abs(delta.x) >= halfInterior || Mathf.Abs(delta.y) >= halfInterior) continue;
                core.Inside.TryGetValue(player, out float elapsedInside);
                core.NextInside[player] = elapsedInside + elapsed;
                untilArmed = Mathf.Min(untilArmed, DslSequence.EntrySeconds - elapsedInside);
            }
            (core.Inside, core.NextInside) = (core.NextInside, core.Inside);

            float interval = FlashInterval(Mathf.Sqrt(distanceSquared));
            var flash = core.Clock.Advance(elapsed, interval, untilArmed);
            if (!flash.HasValue) continue;
            if (flash == DslFlash.Final && !DslSequence.HasModule(world)) flash = DslFlash.FirstDiscovery;
            float pulseSeconds = interval * 0.75f;
            Flash(world, anchor, core, flash.Value, pulseSeconds, offset);
            TogetherBridge.BroadcastDslFlash(Layout, anchor, flash.Value, pulseSeconds);
        }
    }
}
