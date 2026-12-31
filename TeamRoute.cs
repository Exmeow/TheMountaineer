using System.Collections.Generic;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using Together;
using UnityEngine;

namespace TheMountaineer;

internal static class TeamRoute
{
    private const string Channel = "themountaineer.cargo";
    private static WorldGeneration? owner;
    private static double nextSync;
    internal static double? HackStart { get; private set; }
    private static bool cargo;
    internal static bool Broken { get; private set; }
    internal static bool ExitReady => Broken && ServerMain.CheckIfEnoughPeopleAreAtLayerFinish();

    internal static void Install(Harmony h)
    {
        TeamEnding.Install(h);
        PatchSet.Add(h, PatchSet.Method(typeof(PlayerCheckpoint), nameof(PlayerCheckpoint.WriteBlueprintList)),
            typeof(TeamRoute), nameof(WriteCheckpoint), "postfix");
        PatchSet.Add(h, PatchSet.Method(typeof(PlayerCheckpoint), nameof(PlayerCheckpoint.ReadBlueprintList)),
            typeof(TeamRoute), nameof(ReadCheckpoint), "postfix");
        PatchSet.Add(h, PatchSet.Method(typeof(WorldGeneration), "GenerateWorld"),
            typeof(TeamRoute), nameof(RestoreSettings), "prefix");
        Multiplayer.RegisterCustomClientReceiver(Channel, reader =>
        {
            if (!Net.IsClient || !Mode.Active || !DslSequence.LayerTen(WorldGeneration.world)) return;
            Bind(WorldGeneration.world);
            cargo = true;
            if (reader.GetBool()) Break(WorldGeneration.world);
            else if (reader.GetBool()) HackStart ??= Time.unscaledTimeAsDouble + reader.GetFloat();
        });
        var pod = AccessTools.TypeByName("Together.CargoDrillPod_MultiplayerPatch");
        foreach (string name in new[] { "RealOnUse", "TryMarkReady", "UpdatePrefix", "StartPrefix" })
            PatchSet.Add(h, PatchSet.Method(pod, name), typeof(TeamRoute), nameof(AllowPod), "prefix");
    }

    private const string Checkpoint = "theMountaineerTeam";
    private static DslLayout? savedLayout;
    private static JObject? pendingSettings;

    private static void WriteCheckpoint(IDictionary<string, object> __0)
    {
        var world = WorldGeneration.world;
        if (!Net.IsServer || !world || !Mode.Active || EndingRoom.Active) return;
        var data = new JObject { ["version"] = 1 };
        foreach (var pair in WorldGeneration.runSettings)
            if (pair.Key == DslSequence.SaveField || DslAbilities.HasSetting(pair.Key))
                data[pair.Key] = JToken.FromObject(pair.Value);
        bool midLayer = __0.TryGetValue("LEVEL", out var level) && level is true;
        if (PeakRoute.IsPeak) data["peak"] = PeakRoute.Seed;
        else if (!midLayer && PeakRoute.EntranceAvailable(world))
            data["peak"] = TerrainRules.MapSeed(WorldSetup.Blocks(world));
        else if (midLayer && DslSequence.LayerTen(world))
        {
            data["cargo"] = cargo;
            data["broken"] = Broken;
        }
        else if (midLayer && DslStructures.Eligible(world) && TogetherBridge.TrySkySeed(out uint generation)
            && TogetherBridge.TryGetDslLayout(world.biomeDepth, generation, out var layout))
        {
            var words = new JArray();
            TogetherBridge.WriteLayout(layout!, value => words.Add(value));
            data["layout"] = words;
        }
        __0[Checkpoint] = data;
    }

    private static void ReadCheckpoint(JObject __0)
    {
        var world = WorldGeneration.world;
        if (!Net.IsServer || !world || __0[Checkpoint] is not JObject data || (int?)data["version"] != 1) return;
        Bind(world);
        pendingSettings = data;
        if (data["peak"] is JToken peak)
        {
            TogetherBridge.RestoreTeamPeak(world, (uint)peak);
            return;
        }
        if (__0["LEVEL"]?.Value<bool>() != true) return;
        cargo = (bool?)data["cargo"] == true;
        Broken = (bool?)data["broken"] == true;
        if (data["layout"] is not JArray words || words.Count < 4) return;
        int count = (int)words[3];
        if ((uint)count > 2048 || words.Count != 4 + count * (3 + DslStructures.LeafWords)) return;
        int index = 0;
        savedLayout = TogetherBridge.ReadLayout(() => (int)words[index++]);
    }

    internal static void RestoreSettings()
    {
        if (pendingSettings == null || owner != WorldGeneration.world) return;
        foreach (var pair in pendingSettings)
        {
            if (pair.Key == DslSequence.SaveField) WorldGeneration.runSettings[pair.Key] = (bool)pair.Value!;
            else if (DslAbilities.HasSetting(pair.Key)) WorldGeneration.runSettings[pair.Key] = (float)pair.Value!;
        }
        pendingSettings = null;
    }

    internal static DslLayout? TakeLayout(WorldGeneration world, uint generation)
    {
        var layout = savedLayout;
        savedLayout = null;
        if (owner != world || layout == null || layout.Biome != world.biomeDepth) return null;
        var restored = new DslLayout(layout.Biome, generation, layout.Seed, layout.Sites);
        restored.Consumed.UnionWith(layout.Consumed);
        return restored;
    }

    private static bool AllowPod() => !TogetherBridge.IsRunning || !DslSequence.LayerTen(WorldGeneration.world) ||
        !(Broken || DslAbilities.Resolution >= 1f);

    private static void Bind(WorldGeneration world)
    {
        if (owner == world) return;
        owner = world;
        pendingSettings = null;
        savedLayout = null;
        cargo = Broken = false;
        HackStart = null;
        nextSync = 0;
    }

    private static void Break(WorldGeneration world)
    {
        Broken = true;
        if (!RadiationLine.line || !RadiationLine.line.active) return;
        RadiationLine.line.Deactivate();
        RadiationLine.line.transform.position = Vector3.up * (world.halfHeight + 100f);
    }

    internal static void Tick()
    {
        var world = WorldGeneration.world;
        if (world && Mode.Selected) TeamEnding.Tick(world);
        if (!Mode.Active || !world.worldExists || world.generatingWorld || world.biomeDepth != PeakRoute.Biome) return;
        Bind(world);
        if (!Net.IsServer) return;
        var players = ScavPlayer.BodyToPlayerDict;
        if (PeakRoute.IsPeak) cargo = Broken = true;
        if (!cargo)
        {
            foreach (var body in players.Keys)
                if (body && body.hasCargo) { cargo = true; break; }
            if (!cargo) return;
        }
        foreach (var entry in players)
        {
            var body = entry.Key;
            if (!body || !body.alive || body.hasCargo || !body.cargo) continue;
            body.hasCargo = true;
            body.cargo.SetActive(true);
            entry.Value.Server_RemindPlayersCurrentState();
        }
        if (PeakRoute.IsPeak) return;
        if (Broken && RadiationLine.line && RadiationLine.line.active) Break(world);
        double now = Time.unscaledTimeAsDouble;
        if (!Broken && DslAbilities.Resolution >= 1f && !world.cutsceneActive)
        {
            if (!HackStart.HasValue)
            {
                HackStart = now + .6;
                nextSync = 0;
            }
            if (now >= HackStart.Value + DslProtocolDestroyEffect.BreakAt) { Break(world); nextSync = 0; }
        }
        if (now < nextSync || TogetherBridge.OtherClientCount == 0) return;
        nextSync = now + .5;
        var writer = Multiplayer.CreateNamedWriter(Channel);
        writer.Put(Broken);
        if (!Broken)
        {
            writer.Put(HackStart.HasValue);
            if (HackStart.HasValue) writer.Put((float)(HackStart.Value - now));
        }
        Net.Server_SendToClientsVeryReliable(writer, ServerMain.AllClientIdsExceptHost);
    }
}
