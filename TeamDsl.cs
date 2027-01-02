using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using LiteNetLib;
using LiteNetLib.Utils;
using Together;
using UnityEngine;

namespace TheMountaineer;

internal static class TeamDsl
{
    private const string State = "themountaineer.dsl.state", Command = "themountaineer.dsl.action";
    private const byte Chip = 3;
    internal static bool Enabled { get; private set; }
    private static readonly HashSet<Body> observers = new();
    private static double nextSync;
    private static bool CanUse(Body b) => b && b.alive && b.conscious;

    internal static void Install()
    {
        Multiplayer.RegisterCustomServerReceiver(Command, Receive);
        Multiplayer.RegisterCustomClientReceiver(State, Read);
        Enabled = true;
    }

    private static void Receive(ScavPlayer player, NetDataReader reader)
    {
        var world = WorldGeneration.world;
        if (!Mode.Active || !world.worldExists || world.generatingWorld || !CanUse(player.body) ||
            reader.AvailableBytes < 2 || reader.GetByte() != world.biomeDepth) return;
        byte action = reader.GetByte();
        var body = player.body;
        if (action == Chip)
        {
            if (reader.AvailableBytes != 2 || !DslSequence.HasModule(world) ||
                !NetObjectRegistry.TryGetSyncInfoLive(new knetid(reader.GetUShort()), out var info)) return;
            Item item = info.item;
            if (item && item.id == MetadataItem.Id && body.GetAllItemsThorough().Contains(item))
                MetadataItem.Consume(body, item);
        }
        else if (action < Chip && reader.AvailableBytes == 1)
            Apply(body, (DslAbilityId)action, reader.GetBool());
        nextSync = 0;
    }

    private static NetDataWriter Request(byte action)
    {
        var writer = Multiplayer.CreateNamedWriter(Command);
        writer.Put((byte)WorldGeneration.world.biomeDepth);
        writer.Put(action);
        return writer;
    }

    internal static void RequestChip(Item item)
    {
        if (!NetObjectRegistry.TryGetSyncInfo(item, out var info)) return;
        var writer = Request(Chip);
        writer.Put(info.syncId.id);
        Net.Client_Send(DeliveryMethod.ReliableOrdered, writer);
    }

    internal static void Toggle(DslAbilityId id, bool active)
    {
        if (Net.IsServer)
        {
            Apply(ScavPlayer.LocalPlayer.body, id, active);
            nextSync = 0;
            return;
        }
        var writer = Request((byte)id);
        writer.Put(active);
        Net.Client_Send(DeliveryMethod.ReliableOrdered, writer);
    }

    private static void Apply(Body body, DslAbilityId id, bool active)
    {
        var world = WorldGeneration.world;
        if (!CanUse(body) || !DslAbilities.IsUnlocked(world, id) ||
            (active && (RunOptions.AbilitiesDisabled || DslAbilities.GetMetadata(world) <= 0))) return;
        switch (id)
        {
            case DslAbilityId.Overseer:
                if (active) observers.Add(body);
                else observers.Remove(body);
                break;
            case DslAbilityId.Clock:
                if (!active || DslAbilities.HasActiveLayerTimer(world)) DslAbilities.SetClockActive(world, active);
                break;
            case DslAbilityId.BulletTime:
                if (active) DslBulletTime.Begin(world);
                else DslBulletTime.End(world);
                break;
        }
    }

    internal static int RemoteObservers(WorldGeneration world)
    {
        if (DslBulletTime.IsActive && !ScavPlayer.BodyToPlayerDict.Keys.Any(CanUse))
            DslBulletTime.End(world);
        observers.RemoveWhere(b => !CanUse(b) || !ScavPlayer.BodyToPlayerDict.ContainsKey(b));
        return observers.Count;
    }

    internal static void Publish()
    {
        var world = WorldGeneration.world;
        if (!Mode.Active || world.generatingWorld || !world.worldExists || DslAbilities.GetMetadata(world) <= 0)
            observers.Clear();
        if (!Mode.Active || world.generatingWorld || !world.worldExists || TogetherBridge.OtherClientCount == 0 ||
            Time.realtimeSinceStartupAsDouble < nextSync) return;
        nextSync = Time.realtimeSinceStartupAsDouble + .15;
        var writer = Multiplayer.CreateNamedWriter(State);
        writer.Put((byte)world.biomeDepth);
        writer.Put(DslAbilities.Resolution);
        writer.Put(DslAbilities.GetMetadata(world));
        writer.Put((float)WorldGeneration.runSettings.GetValueOrDefault(DslAbilities.AbilitiesField, 0f));
        writer.Put(MetadataItem.Remaining);
        writer.Put(DslAbilities.IsClockActive(world));
        writer.Put(DslBulletTime.Owns(world));
        writer.Put(DslSequence.HasModule(world));
        Net.Server_SendToClientsVeryReliable(writer, ServerMain.AllClientIdsExceptHost);
    }

    private static void Read(NetDataReader reader)
    {
        var world = WorldGeneration.world;
        if (!Net.IsClient || !Mode.Active || world.generatingWorld || reader.GetByte() != world.biomeDepth) return;
        var settings = WorldGeneration.runSettings;
        settings[DslProgress.Field] = reader.GetFloat();
        settings[DslAbilities.MetadataField] = reader.GetFloat();
        settings[DslAbilities.AbilitiesField] = reader.GetFloat();
        settings[MetadataItem.RemainingField] = reader.GetFloat();
        DslAbilities.SetClockActive(world, reader.GetBool());
        if (reader.GetBool()) DslBulletTime.Begin(world);
        else DslBulletTime.End(world);
        if (reader.AvailableBytes > 0 && reader.GetBool()) DslSequence.Restore(world);
        if (DslAbilities.GetMetadata(world) <= 0) DslSequence.EndOverseer(world, false);
    }
}
