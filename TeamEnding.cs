using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using LiteNetLib;
using Together;
using UnityEngine;

namespace TheMountaineer;

internal static class TeamEnding
{
    private enum Phase : byte { Climb, Transit, Facility, Epilogue }
    private enum Progress : byte { Loading, Waking, Awake, Released, Finished }
    private const string State = "themountaineer.ending", Report = "themountaineer.ending.progress";
    private static Phase phase;
    private static Progress reported;
    private static class Players
    {
        internal static readonly Dictionary<ScavPlayer, Progress> ProgressByPlayer = new();
        internal static readonly Dictionary<knetid, byte> Waiting = new();
        internal static readonly HashSet<ScavPlayer> Readers = new();
    }
    internal static bool WaitingForReaders => Players.Readers.Count != 0;
    private static double arrival, nextSend;
    private static bool firstOpen, secondOpen, returning;
    internal static bool FirstUnlocked { get; private set; }
    internal static bool SecondUnlocked { get; private set; }
    internal static bool DoorOpen(bool entrance) => entrance ? firstOpen : secondOpen;
    internal static bool Dedicated => Net.IsDedicatedServer;
    internal static bool InFlight => phase == Phase.Transit;
    internal static bool InEpilogue => phase == Phase.Epilogue;
    internal static IEnumerable<Body> Bodies() => ScavPlayer.BodyToPlayerDict.Keys;
    internal static bool Admitted(Body body) =>
        ScavPlayer.BodyToPlayerDict.TryGetValue(body, out var player) && Players.ProgressByPlayer.ContainsKey(player);
    internal static void PlaceLocalOnBed(Vector2 position) => ScavPlayer.LocalPlayer.netBody.SetBodyPosition(position);
    internal static string LocalName() => ScavPlayer.LocalPlayer.playerName;

    internal static void KeepTerminalLocal(GameObject terminal) =>
        terminal.AddComponent<KrokoshaScavMultiGameObjectNetworkTracker_FORCEIGNORE>();
    internal static void Install(Harmony h)
    {
        h.CreateReversePatcher(PatchSet.Method(typeof(MinigameBase), nameof(MinigameBase.StartMinigame)),
            new HarmonyMethod(typeof(EndingPrompt), nameof(EndingPrompt.StartLocal))).Patch();
        h.CreateReversePatcher(PatchSet.Method(typeof(MinigameBase), nameof(MinigameBase.EndMinigame)),
            new HarmonyMethod(typeof(EndingPrompt), nameof(EndingPrompt.EndLocal))).Patch();
        if (System.Environment.GetCommandLineArgs().Contains("-tm-mountaineer"))
            PatchSet.Add(h, PatchSet.Method(typeof(CharacterSelectWait), nameof(CharacterSelectWait.HostBeginNewRun)),
                typeof(TeamEnding), nameof(SelectDedicatedRun), "prefix");
        h.Patch(AccessTools.Method(typeof(CharacterHealthStateSyncPacket), "Apply", new[] { typeof(Body) }),
            prefix: new HarmonyMethod(typeof(TeamEnding), nameof(PreserveWake)));
        h.Patch(AccessTools.PropertyGetter(typeof(Together.UIManager), nameof(Together.UIManager.IsServerGameplayPaused)),
            postfix: new HarmonyMethod(typeof(TeamEnding), nameof(HideFilmPause)));
        PatchSet.Add(h, PatchSet.Method(typeof(IKHandle), "Update"), typeof(TeamEnding), nameof(HasChunkRenderer), "prefix");
        ScavPlayer.OnPlayerLeft += OnLeave;
        foreach (var name in new[] { "HostBeginNewRun", "HostBeginLoadRun", "HostBeginTutorialPick" })
            PatchSet.Add(h, PatchSet.Method(typeof(CharacterSelectWait), name), typeof(TeamEnding), nameof(CanStartRun), "prefix");
        PatchSet.Add(h, PatchSet.Method(typeof(Multiplayer), nameof(Multiplayer._JustDisconnect)),
            typeof(TeamEnding), nameof(ClearReaders), "prefix");
        Multiplayer.RegisterCustomClientReceiver(State, reader =>
        {
            if (!Net.IsClient || !Mode.Selected || !WorldGeneration.world) return;
            phase = (Phase)reader.GetByte();
            FirstUnlocked = reader.GetBool();
            SecondUnlocked = reader.GetBool();
            firstOpen = reader.GetBool();
            secondOpen = reader.GetBool();
        });
        Multiplayer.RegisterCustomServerReceiver(Report, (player, reader) =>
        {
            if (Net.IsServer && (Mode.Selected || WaitingForReaders) && reader.AvailableBytes == 1)
                Record(player, (Progress)reader.GetByte());
        });
        PatchSet.Add(h, PatchSet.Method(typeof(CharacterSelectWait), nameof(CharacterSelectWait.TryResolveSavedSpecies)),
            typeof(TeamEnding), nameof(DeferReturningPlayer), "postfix");
        PatchSet.Add(h, PatchSet.Method(typeof(CharacterSelectWait), nameof(CharacterSelectWait.Server_CompleteLateJoin)),
            typeof(TeamEnding), nameof(AllowJoin), "prefix");
        PatchSet.Add(h, PatchSet.Method(typeof(WorldGeneration), "OnDestroy"), typeof(TeamEnding), nameof(Reset), "postfix");
    }

    private static void PreserveWake(ref CharacterHealthStateSyncPacket __instance, Body __0)
    {
        if (phase == Phase.Facility && Net.IsClient && EndingRoom.Current is { Ready: true, AwakeFully: false }
            && PlayerCamera.main && __0 == PlayerCamera.main.body && __0.alive)
            __instance.consciousness = __0.consciousness;
    }

    private static void SelectDedicatedRun()
    {
        if (!Net.IsDedicatedServer || !PreRunScript.instance) return;
        PreRunScript.instance.runSettings[FlowRules.Setting] = true;
        PreRunScript.instance.UpdateAllSettingDisplays();
    }

    private static void Reset()
    {
        if (Net.IsServer && InEpilogue)
            foreach (var player in ScavPlayer.AllPlayers)
                if (CharacterSelectWait.IsPendingLateJoin(player.playerId)) ReturnWaitingPlayer(player.playerId);
        phase = Phase.Climb;
        reported = Progress.Loading;
        firstOpen = secondOpen = FirstUnlocked = SecondUnlocked = returning = false;
        Players.ProgressByPlayer.Clear();
        Players.Waiting.Clear();
        nextSend = 0;
    }

    private static bool CanSpawn => phase == Phase.Climb ||
        (phase == Phase.Facility && EndingRoom.Current is { Ready: true });

    private static void DeferReturningPlayer(ScavPlayer __0, byte __1, ref bool __result)
    {
        if (!__result || CanSpawn || !Net.IsServer || !__0.LateJoin) return;
        if (!InEpilogue) Players.Waiting[__0.playerId] = __1;
        __result = false;
    }

    private static bool AllowJoin(knetid __0, byte __1)
    {
        if (CanSpawn) return true;
        if (!CharacterSelectWait.IsPendingLateJoin(__0)) return false;
        if (InEpilogue) ReturnWaitingPlayer(__0);
        else Players.Waiting.TryAdd(__0, __1);
        return false;
    }

    private static void ReturnWaitingPlayer(knetid id)
    {
        var pending = (HashSet<knetid>)AccessTools.Field(typeof(CharacterSelectWait), "_pendingLateJoin").GetValue(null);
        if (!pending.Remove(id)) return;
        var writer = Net.CreateWriter(NetmsgId.CLIENT_CharSelectProgress);
        writer.PutArray(System.Array.Empty<knetid>());
        writer.Put(-1);
        Net.Server_SendToClients(DeliveryMethod.ReliableOrdered, writer, new[] { id });
    }

    private static void Record(ScavPlayer player, Progress value)
    {
        if (value == Progress.Finished)
        {
            Players.Readers.Remove(player);
            return;
        }
        if (!player || !player.body || value <= Players.ProgressByPlayer.GetValueOrDefault(player)) return;
        if (phase != Phase.Facility || !player.body.alive || value > Progress.Released) return;
        if (!player.IsLocal && !Players.ProgressByPlayer.ContainsKey(player))
        {
            EndingCare.Admit(player.body);
            player.Server_TeleportCharacter(EndingRoom.Current!.At(80, 207));
        }
        Players.ProgressByPlayer[player] = value;
    }

    private static void Notify(Progress value)
    {
        if (value <= reported) return;
        reported = value;
        if (Net.IsServer) Record(ScavPlayer.LocalPlayer, value);
        else
        {
            var writer = Multiplayer.CreateNamedWriter(Report);
            writer.Put((byte)value);
            Net.Client_Send(DeliveryMethod.ReliableOrdered, writer);
        }
    }

    private static void HideFilmPause(ref bool __result)
    {
        if (InFlight || (EndingRoom.Active && !EndingRoom.Current!.Ready)) __result = false;
    }

    private static bool HasChunkRenderer() => EndingRoom.Current is not { Ready: false };

    private static void OnLeave(ScavPlayer player)
    {
        Players.Readers.Remove(player);
        Players.ProgressByPlayer.Remove(player);
        Players.Waiting.Remove(player.playerId);
    }

    private static bool CanStartRun() => !WaitingForReaders;
    private static void ClearReaders() => Players.Readers.Clear();

    internal static void Finish()
    {
        if (reported == Progress.Finished) return;
        Notify(Progress.Finished);
        EndingRoom.Current!.StopAllCoroutines();
        UIInGame.StopSpectatorMode();
        NetObjectRegistry.UnregisterAllObjectsButKeepInventory();
        Multiplayer.showMultiplayerMenu = true;
        UnityEngine.SceneManagement.SceneManager.LoadScene("PreGen");
    }

    private static void Publish()
    {
        if (TogetherBridge.OtherClientCount == 0) return;
        var writer = Multiplayer.CreateNamedWriter(State);
        writer.Put((byte)phase);
        writer.Put(FirstUnlocked);
        writer.Put(SecondUnlocked);
        writer.Put(firstOpen);
        writer.Put(secondOpen);
        Net.Server_SendToClientsVeryReliable(writer, ServerMain.AllClientIdsExceptHost);
    }

    private static bool OnSummit(ScavPlayer p) => p.body && SummitFilm.StandingAtSummit(p.body,
        PeakEmp.BodyMetres(WorldGeneration.world, p.body));

    internal static void Tick(WorldGeneration world)
    {
        if (returning || world.generatingWorld || !world.worldExists) return;
        double now = Time.realtimeSinceStartupAsDouble;
        if (phase == Phase.Climb)
        {
            if (!Net.IsServer || !PeakRoute.IsPeak ||
                !ServerMain.CheckIfCanFinishLayerCustomCondition(OnSummit, out _, out _)) return;
            phase = Phase.Transit;
            arrival = now + SummitFilm.Duration;
            Publish();
        }
        if (InFlight)
        {
            if (!Net.IsDedicatedServer && PauseHandler.paused) PauseHandler.TogglePause();
            if (!Net.IsServer || now < arrival) return;
            phase = Phase.Facility;
            if (Multiplayer.rules.CanReviveOnNextLevel())
                foreach (var p in ScavPlayer.AllPlayers.ToArray())
                    if (p.body && !p.body.alive) p.Server_RespawnCharacter(Vector2.zero, true);
            Publish();
        }
        if (!EndingRoom.Active)
        {
            if (Net.IsDedicatedServer) EndingRoom.EnterServer(world);
            else if (PlayerCamera.main && PlayerCamera.main.body) EndingRoom.Enter(world, PlayerCamera.main);
            return;
        }
        var room = EndingRoom.Current!;
        if (!room.Ready) return;
        if (!Net.IsDedicatedServer && PlayerCamera.main && PlayerCamera.main.body && PlayerCamera.main.body.alive)
            Notify(room.Released ? Progress.Released : room.AwakeFully ? Progress.Awake : Progress.Waking);
        if (!Net.IsServer || now < nextSend) return;
        if (Net.IsDedicatedServer) room.SyncDoors();
        nextSend = now + .1;
        if (Players.Waiting.Count != 0)
        {
            foreach (var pair in Players.Waiting) CharacterSelectWait.Server_CompleteLateJoin(pair.Key, pair.Value);
            Players.Waiting.Clear();
        }
        if (InEpilogue)
        {
            if (Net.IsDedicatedServer && !WaitingForReaders)
            {
                returning = true;
                TeamLife.ReturnToLobby();
            }
            return;
        }

        int count = 0;
        bool awake = true, done = true, nearFirst = false, nearSecond = false, exit = false;
        foreach (var player in ScavPlayer.AllPlayers)
        {
            var body = player.body;
            if (Net.IsDedicatedServer && player.IsLocal) continue;
            if (!body)
            {
                if (Players.ProgressByPlayer.ContainsKey(player)) awake = done = false;
                continue;
            }
            if (!body.alive) continue;
            count++;
            var status = Players.ProgressByPlayer.GetValueOrDefault(player);
            awake &= status >= Progress.Awake && body.consciousness >= 100f;
            done &= status >= Progress.Released;
            if (status < Progress.Awake || !body.col) continue;
            nearFirst |= room.NearDoor(true, body);
            nearSecond |= room.NearDoor(false, body);
            exit |= body.transform.position.x >= room.At(EndingRoom.Handoff, 0).x;
        }
        FirstUnlocked |= count > 0 && awake;
        SecondUnlocked |= FirstUnlocked && count > 0 && done;
        firstOpen |= FirstUnlocked && nearFirst;
        secondOpen |= SecondUnlocked && nearSecond;
        if (secondOpen && exit)
        {
            phase = Phase.Epilogue;
            foreach (var player in ScavPlayer.AllPlayers)
                if (player.body && player.body.alive && !(Net.IsDedicatedServer && player.IsLocal))
                    Players.Readers.Add(player);
        }
        Publish();
    }
}
