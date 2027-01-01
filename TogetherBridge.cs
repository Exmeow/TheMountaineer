using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx;
using HarmonyLib;
using UnityEngine;

namespace TheMountaineer;

internal static class TogetherBridge
{
    private const string SkySyncChannel = "themountaineer.sky.sync";
    private const byte SkySyncProtocol = 2;
    private const string PeakRouteChannel = "themountaineer.peak.route";
    private const byte PeakRouteProtocol = 1;
    private static MethodInfo? sendBeforeRegenerate;
    private const string PeakEmpClockChannel = "themountaineer.peak.emp.clock";
    private const string PeakEmpDamageChannel = "themountaineer.peak.emp.damage.v2";
    private const string PeakLastStandShelterChannel = "themountaineer.peak.laststand.rock";
    private const string DslLayoutChannel = "themountaineer.dsl.layout.v2";
    private const string DslFlashChannel = "themountaineer.dsl.flash.v1";
    private static DslLayout? dslLayout;
    private static FieldInfo? peakPlayers;
    private static PropertyInfo? peakPlayerId;

    private static Assembly? assembly;
    private static PropertyInfo? running, client, otherClientIdsProp;
    private static FieldInfo? worldgenParams, randomState;
    private static MethodInfo? createNamedWriter, sendToClients, putByte, putInt, putFloat, getByte, getInt, getFloat;
    private static object? reliableOrderedDelivery;
    private static bool skySyncReady;
    private static readonly FieldInfo[] randomWords = typeof(UnityEngine.Random.State)
        .GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).OrderBy(f => f.Name).ToArray();
    internal static bool IsRunning => running != null && (bool)running.GetValue(null);
    internal static bool IsClient => IsRunning && client != null && (bool)client.GetValue(null);
    internal static bool IsServer => IsRunning && !IsClient;

    internal static void CollectDslPlayers(List<Body> players, Body? local)
    {
        if (local && local!.alive) players.Add(local);
        if (!IsRunning || peakPlayers?.GetValue(null) is not System.Collections.IDictionary roster) return;
        foreach (object entry in roster.Keys)
            if (entry is Body body && body && body != local && body.alive) players.Add(body);
    }
    internal static bool SkySyncReady => skySyncReady;
    internal static bool PeakReady => sendBeforeRegenerate != null;
    internal static int OtherClientCount
    {
        get
        {
            if (!IsServer || otherClientIdsProp == null) return 0;
            return otherClientIdsProp.GetValue(null) is System.Collections.ICollection col ? col.Count : 0;
        }
    }
    private static Type Type(string name) => assembly!.GetType(name, true)!;
    private static MethodInfo Method(string type, string name) => PatchSet.Method(Type(type), name);
    private static void Patch(Harmony h, string type, string name, string patch, string kind = "transpiler", System.Type? owner = null)
        => PatchSet.Add(h, Method(type, name), owner ?? typeof(TogetherBridge), patch, kind);
    internal static void Install(Harmony h, PluginInfo info)
    {
        assembly = info.Instance.GetType().Assembly;
        WoodenScaffold.InstallTogether(h, assembly);
        running = AccessTools.Property(Type("Together.Net"), "IsRunning");
        client = AccessTools.Property(Type("Together.Net"), "IsClient");
        if (running == null || client == null) throw new MissingMemberException("Together Net status properties missing.");
        worldgenParams = AccessTools.Field(Type("Together.WorldGeneration_GenerateWorld_MultiplayerPatch"), "firstworldgenparams")
            ?? throw new MissingFieldException("Together worldgen snapshot");
        randomState = AccessTools.Field(Type("Together.LastBeforeGenerationState"), "randomstate")
            ?? throw new MissingFieldException("Together worldgen random state");
        Patch(h, "CasualtiesTogetherUtils.Util", "PlaceBody_FindSpawnLocation", nameof(Spawn), "prefix");
        Patch(h, "Together.Body_PlaceBody_MultiplayerPatch", "Postfix", nameof(GroupSpawn));
        Patch(h, "Together.FullgameWorldCompat", "IsAtLayerExit", nameof(PatchSet.ExitChecks), owner: typeof(PatchSet));
        Patch(h, "Together.FullgameWorldCompat", "HasLeftLayerExit", nameof(PatchSet.ExitChecks), owner: typeof(PatchSet));
        Patch(h, "Together.RadiationLine_Update_MultiplayerPatch", "Postfix", nameof(PatchSet.UpY), owner: typeof(PatchSet));
        Patch(h, "Together.ServerMain", "UpdateSyncClientsToClients", nameof(Stragglers));
        Patch(h, "Together.ServerMain", "LateSpawnLocation", nameof(LateSpawn));
        Patch(h, "Together.BlueHeart_MultiplayerPatch", "UpdatePrefix", nameof(PatchSet.ReverseY), owner: typeof(PatchSet));
        Patch(h, "Together.WorldGeneration_PlaceLiquids_GeothermalSpawnRow_MultiplayerPatch", "Prefix", nameof(GeothermalLiquids));
        Patch(h, "Together.WorldGeneration_UpdateWorld_GeothermalSpawnRow_MultiplayerPatch", "InSpawnBand", nameof(SpawnBand), "prefix");
        Patch(h, "Together.WorldGeneration_UpdateWorld_GeothermalSpawnRow_MultiplayerPatch", "ScrubHotRock", nameof(SkipScrub), "prefix");
        Patch(h, "Together.PlayerCamera_LateUpdate_TraderHold", "UpdateSpectatorDepthMeter", nameof(PatchSet.UpY), owner: typeof(PatchSet));
        Patch(h, "Together.PlayerCamera_LateUpdate_TraderHold", "UpdateSpectatorDepthMeter", nameof(SpectatorMarker));
        bool supported = info.Metadata.Version == VersionWarning.Together;
        bool peakSupported = supported || info.Metadata.Version == new Version(5, 5, 6) || info.Metadata.Version == new Version(5, 5, 9);
        RegisterChannels(peakSupported);
        if (peakSupported)
        {
            if (supported)
            {
                TeamScaffold.Install(h);
                TeamDsl.Install();
                TeamLife.Install(h);
                TeamRoute.Install(h);
            }
            InstallPeakCoordinates(h);
            h.Patch(PatchSet.Method(typeof(WorldGeneration), nameof(WorldGeneration.RegenerateWorld)),
                prefix: new HarmonyMethod(PatchSet.Method(typeof(TogetherBridge), nameof(AnnouncePeakRoute))) { priority = Priority.First });
            if (TeamDsl.Enabled)
                Patch(h, "Together.ServerMain", "Server_AnnounceSeed", nameof(AnnounceWorld), "prefix");
            else
            {
                Patch(h, "Together.CharacterSelectWait", "Server_CompleteLateJoin", nameof(AnnounceLatePeakRoute), "prefix");
                Patch(h, "Together.CharacterSelectWait", "Server_CompleteLateJoin", nameof(AnnounceLateDslLayout), "prefix");
            }
            Patch(h, "Together.FullgameWorldCompat", "IsAtLayerExit", nameof(PeakAtExit), "prefix");
            Patch(h, "Together.FullgameWorldCompat", "HasLeftLayerExit", nameof(PeakLeftExit), "prefix");
        }
        Plugin.Log.LogInfo($"登山者：已接入 Together {info.Metadata.Version}，天空同步就绪。");
    }

    private static void InstallPeakCoordinates(Harmony h)
    {
        var packed = Type("Together.Vector2_4byte_512");
        foreach (var method in packed.GetMethods(BindingFlags.Static | BindingFlags.Public)
                     .Where(m => m.Name is "op_Implicit" or "Unclamped"))
            PatchSet.Add(h, method, typeof(TogetherBridge), nameof(PeakCoordinates), "transpiler");
    }

    private static IEnumerable<CodeInstruction> PeakCoordinates(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
    {
        var codes = instructions.ToList();
        var packed = __originalMethod.DeclaringType!;
        var input = __originalMethod.GetParameters().Single().ParameterType;
        bool decode = input == packed;
        var y = AccessTools.Field(input, "y");
        int at = Enumerable.Range(0, codes.Count).Single(i => codes[i].LoadsField(y));
        if (decode && codes[++at].opcode != OpCodes.Conv_R4)
            throw new InvalidOperationException("Together position decoder changed.");
        var scale = PatchSet.Method(typeof(TogetherBridge), decode ? nameof(ExpandPeakY) : nameof(CompressPeakY));
        codes.Insert(at + 1, new CodeInstruction(OpCodes.Call, scale));
        return codes;
    }

    private static float CompressPeakY(float y) => PeakRoute.IsPeak ? y * (512f / (PeakTerrain.Height * 0.5f)) : y;
    private static float ExpandPeakY(float y) => PeakRoute.IsPeak ? y * (PeakTerrain.Height * 0.5f / 512f) : y;
    private static void RegisterChannels(bool peak)
    {
        var mpType = Type("Together.Multiplayer");
        var netType = Type("Together.Net");
        var serverMainType = Type("Together.ServerMain");
        createNamedWriter = mpType.GetMethod("CreateNamedWriter", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);
        var regClient = mpType.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .First(m => m.Name == "RegisterCustomClientReceiver" && m.GetParameters().Length == 2 && m.GetParameters()[0].ParameterType == typeof(string));
        otherClientIdsProp = serverMainType.GetProperty("AllClientIdsExceptHost", BindingFlags.Public | BindingFlags.Static);
        if (createNamedWriter == null || otherClientIdsProp == null)
            throw new MissingMemberException("Together: CreateNamedWriter or AllClientIdsExceptHost");

        var writerType = createNamedWriter.ReturnType;
        putByte = writerType.GetMethod("Put", new[] { typeof(byte) });
        putInt = writerType.GetMethod("Put", new[] { typeof(int) });
        putFloat = writerType.GetMethod("Put", new[] { typeof(float) });

        var actionType = regClient.GetParameters()[1].ParameterType;
        var readerType = actionType.GetGenericArguments()[0];
        getByte = readerType.GetMethod("GetByte", System.Type.EmptyTypes);
        getInt = readerType.GetMethod("GetInt", System.Type.EmptyTypes);
        getFloat = readerType.GetMethod("GetFloat", System.Type.EmptyTypes);

        sendToClients = netType.GetMethods(BindingFlags.Public | BindingFlags.Static)
            .First(m =>
            {
                if (m.Name != "Server_SendToClients") return false;
                var ps = m.GetParameters();
                if (ps.Length != 3) return false;
                var p0 = ps[0].ParameterType.IsByRef ? ps[0].ParameterType.GetElementType()! : ps[0].ParameterType;
                var p1 = ps[1].ParameterType.IsByRef ? ps[1].ParameterType.GetElementType()! : ps[1].ParameterType;
                var p2 = ps[2].ParameterType.IsByRef ? ps[2].ParameterType.GetElementType()! : ps[2].ParameterType;
                return p0.IsEnum && p1 == writerType && p2.IsAssignableFrom(otherClientIdsProp.PropertyType);
            });
        if (putByte == null || putInt == null || putFloat == null || getByte == null || getInt == null || getFloat == null)
            throw new MissingMethodException("Together: incompatible NetDataWriter or NetDataReader");

        var deliveryParam = sendToClients.GetParameters()[0].ParameterType;
        var deliveryEnum = deliveryParam.IsByRef ? deliveryParam.GetElementType()! : deliveryParam;
        reliableOrderedDelivery = Enum.Parse(deliveryEnum, "ReliableOrdered");

        void Register(string channel, string callback)
        {
            var reader = Expression.Parameter(readerType, "reader");
            var handler = PatchSet.Method(typeof(TogetherBridge), callback);
            var call = Expression.Call(handler, Expression.Convert(reader, typeof(object)));
            regClient.Invoke(null, new object[] { channel, Expression.Lambda(actionType, call, reader).Compile() });
        }

        if (peak)
        {
            var playerType = Type("Together.ScavPlayer");
            peakPlayers = AccessTools.Field(playerType, "BodyToPlayerDict") ?? throw new MissingFieldException(playerType.FullName, "BodyToPlayerDict");
            peakPlayerId = AccessTools.Property(playerType, "playerId") ?? throw new MissingMemberException(playerType.FullName, "playerId");
            var send = PatchSet.Method(netType, "Server_SendToClientsVeryReliable");
            Register(PeakRouteChannel, nameof(OnPeakRoutePacket));
            Register(PeakEmpClockChannel, nameof(OnPeakEmpClock));
            Register(PeakEmpDamageChannel, nameof(OnPeakEmpDamage));
            Register(PeakLastStandShelterChannel, nameof(OnPeakLastStandShelter));
            Register(DslLayoutChannel, nameof(OnDslLayout));
            Register(DslFlashChannel, nameof(OnDslFlash));
            sendBeforeRegenerate = send;
        }
        Register(SkySyncChannel, nameof(OnSkySyncPacket));
        skySyncReady = true;
    }

    internal static bool BroadcastSkyState(int biomeDepth, int riftSeed, int weatherSeed, float cycleTime, float rainTime, float animTime, float cloudWindX, float cloudWindY, float rainScroll)
    {
        if (!skySyncReady || !IsServer)
            return false;
        object? clients = otherClientIdsProp!.GetValue(null);
        if (clients is not System.Collections.ICollection col || col.Count == 0)
            return false;
        try
        {
            object writer = createNamedWriter!.Invoke(null, new object[] { SkySyncChannel })!;
            putByte!.Invoke(writer, new object[] { SkySyncProtocol });
            putInt!.Invoke(writer, new object[] { biomeDepth });
            putInt!.Invoke(writer, new object[] { riftSeed });
            putInt!.Invoke(writer, new object[] { weatherSeed });
            putFloat!.Invoke(writer, new object[] { cycleTime });
            putFloat!.Invoke(writer, new object[] { rainTime });
            putFloat!.Invoke(writer, new object[] { animTime });
            putFloat!.Invoke(writer, new object[] { cloudWindX });
            putFloat!.Invoke(writer, new object[] { cloudWindY });
            putFloat!.Invoke(writer, new object[] { rainScroll });
            sendToClients!.Invoke(null, new object[] { reliableOrderedDelivery!, writer, clients });
            return true;
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"登山者：广播天空同步状态失败：{ex.Message}");
            return false;
        }
    }

    private static bool PeakAtExit(Body body, ref bool __result)
    {
        var world = WorldGeneration.world;
        if (!IsRunning || !Mode.Active || !world || world.biomeDepth != PeakRoute.Biome) return true;
        __result = !PeakRoute.IsPeak && (!TeamDsl.Enabled || TeamRoute.Broken) && body && body.alive && body.transform.position.y > world.halfHeight - FlowRules.ExitDistanceUnits;
        return false;
    }

    private static bool PeakLeftExit(Body body, ref bool __result)
    {
        var world = WorldGeneration.world;
        if (!IsRunning || !Mode.Active || !world || world.biomeDepth != PeakRoute.Biome) return true;
        __result = PeakRoute.IsPeak || !body || !body.alive || body.transform.position.y <= world.halfHeight - FlowRules.ExitDistanceUnits - 8f;
        return false;
    }
    private static void AnnouncePeakRoute(WorldGeneration __instance, bool __0)
    {
        if (!IsServer || __0 || __instance.doPod) return;
        if (!PeakRoute.TryPendingSeed(__instance, out uint seed))
        {
            var body = PlayerCamera.main ? PlayerCamera.main.body : null;
            if (!PeakRoute.EntranceAvailable(__instance) || (TeamDsl.Enabled ? !TeamRoute.ExitReady :
                body == null || body.transform.position.y <= __instance.halfHeight - FlowRules.ExitDistanceUnits)) return;
            seed = TerrainRules.MapSeed(WorldSetup.Blocks(__instance));
            PeakRoute.Queue(__instance, seed);
        }
        if (OtherClientCount > 0) SendPeakRoute(seed, false, otherClientIdsProp!.GetValue(null)!);
    }

    internal static void RestoreTeamPeak(WorldGeneration world, uint seed)
    {
        PeakRoute.Queue(world, seed);
        if (OtherClientCount > 0) SendPeakRoute(seed, true, otherClientIdsProp!.GetValue(null)!);
    }

    private static void AnnounceWorld(System.Collections.IEnumerable __0)
    {
        var world = WorldGeneration.world;
        if (!world || !world.worldExists || world.generatingWorld || EndingRoom.Active || __0 == null) return;
        foreach (var id in __0)
        {
            if (PeakRoute.IsPeak) AnnounceLatePeakRoute(id);
            else AnnounceLateDslLayout(id);
        }
    }

    private static void AnnounceLatePeakRoute(object __0)
    {
        if (!IsServer || !PeakRoute.IsPeak) return;
        var ids = SingleRecipient(__0);
        SendPeakRoute(PeakRoute.Seed, true, ids);
    }

    private static void SendPeakRoute(uint seed, bool joining, object recipients)
    {
        object writer = createNamedWriter!.Invoke(null, new object[] { PeakRouteChannel })!;
        putByte!.Invoke(writer, new object[] { PeakRouteProtocol });
        putByte.Invoke(writer, new object[] { joining ? (byte)1 : (byte)0 });
        putInt!.Invoke(writer, new object[] { PeakRoute.GeneratorVersion });
        putInt.Invoke(writer, new object[] { PeakTerrain.Width });
        putInt.Invoke(writer, new object[] { PeakTerrain.Height });
        putInt.Invoke(writer, new object[] { unchecked((int)seed) });
        sendBeforeRegenerate!.Invoke(null, new[] { writer, recipients });
    }

    private static void OnPeakRoutePacket(object reader)
    {
        if (!IsClient || (byte)getByte!.Invoke(reader, null)! != PeakRouteProtocol) return;
        bool joining = (byte)getByte.Invoke(reader, null)! == 1;
        if (
            (int)getInt!.Invoke(reader, null)! != PeakRoute.GeneratorVersion ||
            (int)getInt.Invoke(reader, null)! != PeakTerrain.Width ||
            (int)getInt.Invoke(reader, null)! != PeakTerrain.Height)
        {
            Plugin.Log.LogWarning("登山者：房主的山峰层级版本或尺寸不匹配。");
            return;
        }
        uint seed = unchecked((uint)(int)getInt.Invoke(reader, null)!);
        if (joining)
        {
            if (!WorldGeneration.world) PeakRoute.JoiningSeed = seed;
            else if (!PeakRoute.IsPeak) PeakRoute.Queue(WorldGeneration.world, seed);
        }
        else if (!joining && WorldGeneration.world && Mode.Active && WorldGeneration.world.biomeDepth == PeakRoute.Biome)
            PeakRoute.Queue(WorldGeneration.world, seed);
    }

    internal static bool TryGetDslLayout(int biome, uint generation, out DslLayout? layout)
    {
        layout = dslLayout;
        return layout != null && layout.Biome == biome && layout.Generation == generation;
    }

    internal static void PublishDslLayout(DslLayout layout)
    {
        dslLayout = layout;
        if (OtherClientCount > 0) SendDslLayout(layout, otherClientIdsProp!.GetValue(null)!);
    }

    private static void AnnounceLateDslLayout(object __0)
    {
        var world = WorldGeneration.world;
        if (!IsServer || !world || !DslStructures.Eligible(world) || !TrySkySeed(out uint generation) ||
            !TryGetDslLayout(world.biomeDepth, generation, out var layout)) return;
        SendDslLayout(layout!, SingleRecipient(__0));
    }

    private static void SendDslLayout(DslLayout layout, object recipients)
    {
        object writer = createNamedWriter!.Invoke(null, new object[] { DslLayoutChannel })!;
        void Write(int value) => putInt!.Invoke(writer, new object[] { value });
        WriteLayout(layout, Write);
        sendBeforeRegenerate!.Invoke(null, new[] { writer, recipients });
    }

    internal static void WriteLayout(DslLayout layout, Action<int> Write)
    {
        Write(layout.Biome);
        Write(unchecked((int)layout.Generation));
        Write(unchecked((int)layout.Seed));
        Write(layout.Sites.Count);
        foreach (var site in layout.Sites)
        {
            Write(site.Anchor.x);
            Write(site.Anchor.y);
            Write(layout.Consumed.Contains(site.Anchor) ? 1 : 0);
            foreach (int word in site.Leaves) Write(word);
        }
    }

    private static void OnDslLayout(object reader)
    {
        if (!IsClient) return;
        int Read() => (int)getInt!.Invoke(reader, null)!;
        dslLayout = ReadLayout(Read);
    }

    internal static DslLayout? ReadLayout(Func<int> Read)
    {
        int biome = Read();
        uint generation = unchecked((uint)Read()), seed = unchecked((uint)Read());
        int count = Read();
        if ((uint)biome > 8 || (uint)count > 2048) return null;
        var sites = new List<DslSite>(count);
        var received = new DslLayout(biome, generation, seed, sites);
        for (int i = 0; i < count; ++i)
        {
            var at = new Vector2Int(Read(), Read());
            if (Read() != 0) received.Consumed.Add(at);
            var leaves = new int[DslStructures.LeafWords];
            for (int j = 0; j < leaves.Length; ++j) leaves[j] = Read();
            sites.Add(new DslSite(at, leaves));
        }
        return received;
    }

    internal static void BroadcastDslFlash(DslLayout layout, Vector2Int anchor, DslFlash flash, float pulseSeconds)
    {
        if (!PeakReady || OtherClientCount == 0) return;
        var writer = createNamedWriter!.Invoke(null, new object[] { DslFlashChannel })!;
        void Write(int value) => putInt!.Invoke(writer, new object[] { value });
        Write(layout.Biome);
        Write(unchecked((int)layout.Generation));
        Write(unchecked((int)layout.Seed));
        Write(anchor.x);
        Write(anchor.y);
        Write((int)flash);
        putFloat!.Invoke(writer, new object[] { pulseSeconds });
        sendBeforeRegenerate!.Invoke(null, new[] { writer, otherClientIdsProp!.GetValue(null) });
    }

    private static void OnDslFlash(object reader)
    {
        if (!IsClient) return;
        int Read() => (int)getInt!.Invoke(reader, null)!;
        int biome = Read();
        uint generation = unchecked((uint)Read()), seed = unchecked((uint)Read());
        var anchor = new Vector2Int(Read(), Read());
        var flash = (DslFlash)Read();
        float pulseSeconds = (float)getFloat!.Invoke(reader, null)!;
        if ((uint)flash > (uint)DslFlash.FirstDiscovery || !(pulseSeconds > 0f && pulseSeconds <= DslBackdrop.FarInterval) ||
            !TryGetDslLayout(biome, generation, out var layout) || layout!.Seed != seed) return;
        var world = WorldGeneration.world;
        if (world && Mode.Selected && world.worldGrid && world.worldGrid.GetComponentInChildren<DslBackdrop>() is { } backdrop && backdrop.Layout == layout)
        {
            backdrop.ReceiveFlash(world, anchor, flash, pulseSeconds);
        }
        else if (flash != DslFlash.Pulse && layout!.Sites.Exists(site => site.Anchor == anchor) && layout.Consumed.Add(anchor))
        {
            DslSequence.Restore(world);
        }
    }
    internal static void BroadcastEmpClock(int sequence, float age)
    {
        if (!PeakReady || OtherClientCount == 0) return;
        var writer = CreatePeakStateWriter(PeakEmpClockChannel);
        putInt!.Invoke(writer, new object[] { sequence });
        putFloat!.Invoke(writer, new object[] { age });
        sendBeforeRegenerate!.Invoke(null, new[] { writer, otherClientIdsProp!.GetValue(null) });
        if (age < .75f)
            foreach (var area in PeakWorld.Shelters) BroadcastShelter(area);
    }

    private static object CreatePeakStateWriter(string channel)
    {
        var writer = createNamedWriter!.Invoke(null, new object[] { channel })!;
        putInt!.Invoke(writer, new object[] { unchecked((int)PeakRoute.Seed) });
        return writer;
    }

    internal static void StrikeRemotePlayers(WorldGeneration world, Body? local, byte[] wall)
    {
        if (!PeakReady) return;
        var players = (System.Collections.IDictionary)peakPlayers!.GetValue(null);
        foreach (System.Collections.DictionaryEntry entry in players)
        {
            if (entry.Key is not Body body || !body || body == local || !body.alive) continue;
            var id = peakPlayerId!.GetValue(entry.Value);
            if (id == null) continue;
            void Send(float bodyScale, float muscle, float skin, float pain, float[] damage, float[] direct)
            {
                var writer = CreatePeakStateWriter(PeakEmpDamageChannel);
                foreach (float value in new[] { bodyScale, muscle, skin, pain }) putFloat!.Invoke(writer, new object[] { value });
                putByte!.Invoke(writer, new object[] { (byte)damage.Length });
                foreach (float value in damage) putFloat!.Invoke(writer, new object[] { value });
                foreach (float value in direct) putFloat!.Invoke(writer, new object[] { value });
                SendPeakToPlayer(writer, id);
            }
            PeakEmp.Strike(body, wall, PeakEmp.BodyStrength(world, body), Send);
        }
    }

    internal static void BroadcastShelter(RectInt area)
    {
        if (!IsServer || !PeakReady || OtherClientCount == 0) return;
        var writer = CreatePeakStateWriter(PeakLastStandShelterChannel);
        foreach (int value in new[] { area.x, area.y, area.width, area.height })
            putInt!.Invoke(writer, new object[] { value });
        sendBeforeRegenerate!.Invoke(null, new[] { writer, otherClientIdsProp!.GetValue(null) });
    }
    private static Array SingleRecipient(object id)
    {
        var ids = Array.CreateInstance(id.GetType(), 1);
        ids.SetValue(id, 0);
        return ids;
    }


    private static void SendPeakToPlayer(object writer, object id)
    {
        sendBeforeRegenerate!.Invoke(null, new[] { writer, SingleRecipient(id) });
    }

    private static void OnPeakLastStandShelter(object reader)
    {
        if (!ReadCurrentEmpWorld(reader)) return;
        int Read() => (int)getInt!.Invoke(reader, null)!;
        var area = new RectInt(Read(), Read(), Read(), Read());
        if (area.width < PeakSurvival.ShelterSize || area.width > PeakTerrain.Width ||
            area.height < PeakSurvival.ShelterSize || area.height > PeakTerrain.WallRows ||
            area.x < -area.width || area.x >= PeakTerrain.Width || area.y < -area.height || area.y >= PeakTerrain.WallRows) return;
        PeakWorld.AddShelter(area);
    }

    private static bool ReadCurrentEmpWorld(object reader) => IsClient && PeakRoute.IsPeakWorld(WorldGeneration.world) &&
        !WorldGeneration.world.generatingWorld && WorldGeneration.world.worldExists &&
        unchecked((uint)(int)getInt!.Invoke(reader, null)!) == PeakRoute.Seed;

    private static void OnPeakEmpClock(object reader)
    {
        if (!ReadCurrentEmpWorld(reader)) return;
        int sequence = (int)getInt!.Invoke(reader, null)!;
        float age = (float)getFloat!.Invoke(reader, null)!;
        PeakEmp.SyncClock(WorldGeneration.world, sequence, age);
    }

    private static void OnPeakEmpDamage(object reader)
    {
        if (!ReadCurrentEmpWorld(reader)) return;
        float Read() => (float)getFloat!.Invoke(reader, null)!;
        float bodyScale = Read(), muscle = Read(), skin = Read(), pain = Read();
        var damage = new float[(byte)getByte!.Invoke(reader, null)!];
        for (int i = 0; i < damage.Length; ++i) damage[i] = Read();
        var direct = new float[damage.Length];
        for (int i = 0; i < direct.Length; ++i) direct[i] = Read();
        PeakEmp.ReceiveDamage(bodyScale, muscle, skin, pain, damage, direct);
    }
    private static void OnSkySyncPacket(object reader)
    {
        if (!IsClient || getByte == null || getInt == null || getFloat == null) return;
        try
        {
            byte proto = (byte)getByte.Invoke(reader, null)!;
            if (proto != SkySyncProtocol) return;
            int biomeDepth = (int)getInt.Invoke(reader, null)!;
            int riftSeed = (int)getInt.Invoke(reader, null)!;
            int weatherSeed = (int)getInt.Invoke(reader, null)!;
            float cycleTime = (float)getFloat.Invoke(reader, null)!;
            float rainTime = (float)getFloat.Invoke(reader, null)!;
            float animTime = (float)getFloat.Invoke(reader, null)!;
            float cloudWindX = (float)getFloat.Invoke(reader, null)!;
            float cloudWindY = (float)getFloat.Invoke(reader, null)!;
            float rainScroll = (float)getFloat.Invoke(reader, null)!;
            SkySystem.ApplyHostSync(biomeDepth, riftSeed, weatherSeed, cycleTime, rainTime, animTime, cloudWindX, cloudWindY, rainScroll);
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"登山者：解析房主天空同步包失败：{ex.Message}");
        }
    }
    internal static bool TrySkySeed(out uint seed)
    {
        seed = 2166136261u;
        if (!IsRunning) return false;
        object state = randomState!.GetValue(worldgenParams!.GetValue(null));
        unchecked
        {
            foreach (var word in randomWords)
                seed = (seed ^ (uint)Convert.ToInt64(word.GetValue(state))) * 16777619u;
        }
        return true;
    }
    internal static Vector2 SpectatorPosition(float x, float y)
    {
        if (Mode.Up) y = -((RectTransform)PlayerCamera.main.depthLine.parent).rect.height - y;
        return new Vector2(x, y);
    }
    internal static IEnumerable<CodeInstruction> SpectatorMarker(IEnumerable<CodeInstruction> instructions) =>
        ReplaceVector2Ctor(instructions, nameof(SpectatorPosition), "Together spectator marker");
    internal static Vector2 GroupPosition(float x, float y) => Mode.Active ? WorldSetup.GetLanding(x) : new Vector2(x, y);
    internal static IEnumerable<CodeInstruction> GroupSpawn(IEnumerable<CodeInstruction> instructions) =>
        ReplaceVector2Ctor(instructions, nameof(GroupPosition), "Together group placement");

    private static IEnumerable<CodeInstruction> ReplaceVector2Ctor(IEnumerable<CodeInstruction> instructions, string methodName, string label)
    {
        var ctor = AccessTools.Constructor(typeof(Vector2), new[] { typeof(float), typeof(float) });
        int count = 0;
        foreach (var instruction in instructions)
        {
            if (instruction.opcode == OpCodes.Newobj && Equals(instruction.operand, ctor))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = PatchSet.Method(typeof(TogetherBridge), methodName);
                count++;
            }
            yield return instruction;
        }
        if (count != 1) throw new InvalidOperationException($"{label} changed ({count}).");
    }
    internal static bool Spawn(float x, ref Vector2 __result)
    {
        if (!Mode.Active) return true;
        __result = WorldSetup.GetLanding(x);
        return false;
    }
    internal static bool SkipScrub() => !Mode.Active;
    internal static bool SpawnBand(Vector2 worldPos, ref bool __result)
    {
        if (!Mode.Active) return true;
        var w = WorldGeneration.world;
        __result = w.biomeDepth == 8 && Vector2.Distance(worldPos, WorldSetup.GetLanding(0)) < 18f;
        return false;
    }
    internal static float LiquidRange(float min, float max)
    {
        if (Mode.Up && Mathf.Abs(min + WorldGeneration.world.halfHeight) < 0.01f && max > 0f)
            return UnityEngine.Random.Range(-max, -min);
        return UnityEngine.Random.Range(min, max);
    }
    internal static IEnumerable<CodeInstruction> GeothermalLiquids(IEnumerable<CodeInstruction> instructions)
    {
        var range = AccessTools.Method(typeof(UnityEngine.Random), "Range", new[] { typeof(float), typeof(float) });
        foreach (var c in instructions)
        {
            if (c.Calls(range)) { c.opcode = OpCodes.Call; c.operand = PatchSet.Method(typeof(TogetherBridge), nameof(LiquidRange)); }
            yield return c;
        }
    }
    internal static Vector2 Head(object netBody)
    {
        Vector2 p = (Vector2)AccessTools.Method(netBody.GetType(), "GetHeadPos").Invoke(netBody, null);
        if (Mode.Up) p.y = -p.y;
        return p;
    }
    internal static IEnumerable<CodeInstruction> Stragglers(IEnumerable<CodeInstruction> instructions)
    {
        int count = 0;
        foreach (var c in instructions)
        {
            if (c.operand is MethodInfo m && m.Name == "GetHeadPos" && m.DeclaringType?.FullName == "Together.NetBody")
            { c.opcode = OpCodes.Call; c.operand = PatchSet.Method(typeof(TogetherBridge), nameof(Head)); count++; }
            yield return c;
        }
        if (count != 3) throw new InvalidOperationException($"Together straggler head reads changed ({count}).");
    }
    internal static float ClampLate(float a, float b) => Mode.Up ? Mathf.Max(a, b) : Mathf.Min(a, b);
    internal static IEnumerable<CodeInstruction> LateSpawn(IEnumerable<CodeInstruction> instructions)
    {
        var min = AccessTools.Method(typeof(Mathf), "Min", new[] { typeof(float), typeof(float) });
        int count = 0;
        foreach (var c in instructions)
        {
            if (c.Calls(min)) { c.opcode = OpCodes.Call; c.operand = PatchSet.Method(typeof(TogetherBridge), nameof(ClampLate)); count++; }
            yield return c;
        }
        if (count != 1) throw new InvalidOperationException($"Together late spawn clamp changed ({count}).");
    }
}
