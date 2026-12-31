using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using LiteNetLib;
using Together;
using UnityEngine;

namespace TheMountaineer;

internal static class TeamLife
{
    private const string DisconnectRequest = "themountaineer.disconnect";
    private const string Recruit = "themountaineer.recruit";
    private static Body? replacing;

    internal static void Install(Harmony h)
    {
        PatchSet.Add(h, PatchSet.Method(typeof(CharacterSelectWait), "UpdateChipBar"), typeof(TeamLife), nameof(AllowChipBar), "prefix");
        PatchSet.Add(h, PatchSet.Method(typeof(CharacterSelectWait), nameof(CharacterSelectWait.ChipToReport)),
            typeof(TeamLife), nameof(ChooseChip), "prefix");
        h.Patch(AccessTools.Method(typeof(WorldMP), nameof(WorldMP.ApplyRunSettings), new[] { typeof(Dictionary<string, object>) }),
            postfix: new HarmonyMethod(typeof(TeamLife), nameof(LockWorldChip)));
        PatchSet.Add(h, PatchSet.Method(typeof(WorldMP), "ApplyPlayerChip"), typeof(TeamLife), nameof(LockReportedChip), "prefix");
        foreach (var type in new[] { typeof(ScavPlayer), typeof(NetBody), typeof(WorldGeneration) })
            PatchSet.Add(h, PatchSet.Method(type, "SetUnchipped"), typeof(TeamLife), nameof(LockChip), "prefix");
        h.Patch(AccessTools.PropertyGetter(typeof(ScavPlayer), nameof(ScavPlayer.CameraViewPos)),
            prefix: new HarmonyMethod(typeof(TeamLife), nameof(HasCamera)));
        PatchSet.Add(h, PatchSet.Method(AccessTools.TypeByName("Together.MedicalSync"), "UpdateCPREffects"),
            typeof(TeamLife), nameof(RefreshDetachedPlayers), "prefix");
        PatchSet.Add(h, PatchSet.Method(typeof(SavesystemPatch), nameof(SavesystemPatch.WriteSaveForBody)),
            typeof(TeamLife), nameof(EnsureCheckpointFolder), "prefix");
        PatchSet.Add(h, PatchSet.Method(typeof(ServerMain), "ServerReceiver__PlayerTalkerSay"),
            typeof(TeamLife), nameof(HasSpeaker), "prefix");
        Multiplayer.RegisterCustomServerReceiver(DisconnectRequest, (player, _) => DisconnectPlayer(player));
        Multiplayer.RegisterCustomClientReceiver(Recruit, reader =>
        {
            if (!Net.IsClient || !Mode.Selected || !ScavPlayer.TryGetPlayerFromClientId(
                new knetid(reader.GetUShort()), out var player) || !player.body || !player.IsLocal) return;
            Rebuild(player);
        });
        var trader = AccessTools.TypeByName("Together.PlayerCamera_ToggleTradeMenu_MultiplayerPatch");
        PatchSet.Add(h, PatchSet.Method(trader, "PerformRecruit"), typeof(TeamLife), nameof(RecruitBody), "transpiler");
        foreach (var name in new[] { nameof(CharacterSpawn.ServerRebuildBodyIfSpeciesMismatch), nameof(CharacterSpawn.ClientRebuildLocalBodyIfNeeded) })
            PatchSet.Add(h, PatchSet.Method(typeof(CharacterSpawn), name), typeof(TeamLife), nameof(RebuildSameSpecies), "transpiler");
    }

    private static bool AllowChipBar(PreRunScript __0, GameObject? ____chipBar)
    {
        if (!Net.IsRunning || !__0 || !RunOptions.Selected(__0.runSettings)) return true;
        if (____chipBar) ____chipBar!.SetActive(false);
        return false;
    }

    private static bool ChooseChip(ref bool __result)
    {
        if (!Net.IsRunning || !RunOptions.Selected(WorldMP.runSettings)) return true;
        __result = false;
        return false;
    }

    private static void LockWorldChip(Dictionary<string, object> __0)
    {
        if (Net.IsRunning && RunOptions.Selected(__0)) __0["unchipped"] = false;
    }

    private static void LockReportedChip(ref bool __1) => LockChip(ref __1);

    private static void LockChip(ref bool __0)
    {
        if (Net.IsRunning && Mode.Selected) __0 = false;
    }

    private static bool HasCamera(ScavPlayer __instance, ref Vector2 __result)
    {
        if (!EndingRoom.Active || __instance.BasePlayer != null) return true;
        __result = __instance.body ? (Vector2)__instance.body.transform.position : Vector2.zero;
        return false;
    }

    private static void RefreshDetachedPlayers()
    {
        if (Mode.Selected && ScavPlayer.AllLivingPlayers.Exists(p => !p || !p.body))
            SharedMain.ForceUpdatePlayerLists();
    }

    private static void EnsureCheckpointFolder(string __0)
    {
        if (Mode.Selected && Net.IsServer && System.IO.Path.GetDirectoryName(__0) is { Length: > 0 } folder)
            System.IO.Directory.CreateDirectory(folder);
    }

    private static bool HasSpeaker(knetid __0) => !Mode.Selected ||
        ScavPlayer.TryGetPlayerAndBodyFromClientId(__0, out _, out _);

    private static IEnumerable<CodeInstruction> RecruitBody(IEnumerable<CodeInstruction> instructions) =>
        instructions.MethodReplacer(PatchSet.Method(typeof(ScavPlayer), nameof(ScavPlayer.Server_RespawnCharacter)),
            PatchSet.Method(typeof(TeamLife), nameof(Respawn)));

    private static IEnumerable<CodeInstruction> RebuildSameSpecies(IEnumerable<CodeInstruction> instructions)
    {
        var species = AccessTools.Field(typeof(Body), nameof(Body.charType));
        bool first = true;
        foreach (var op in instructions)
        {
            if (first && op.LoadsField(species))
            {
                first = false;
                op.opcode = OpCodes.Call;
                op.operand = PatchSet.Method(typeof(TeamLife), nameof(PreviousSpecies));
            }
            yield return op;
        }
        if (first) throw new System.InvalidOperationException("Missing Together species comparison");
    }

    private static int PreviousSpecies(Body body) => body == replacing ? -1 : body.charType;

    private static void Rebuild(ScavPlayer player)
    {
        replacing = player.body;
        try
        {
            if (Net.IsServer) CharacterSpawn.ServerRebuildBodyIfSpeciesMismatch(player);
            else CharacterSpawn.ClientRebuildLocalBodyIfNeeded(player, player.netBody.syncBody, player.selectedCharacter);
        }
        finally { replacing = null; }
    }

    private static void Respawn(ScavPlayer player, Vector2 position, bool transition)
    {
        if (Mode.Active && Net.IsServer && player.body && !player.body.alive)
        {
            var skills = player.body.skills;
            Rebuild(player);
            if (Multiplayer.rules.RespawnKeepSkills)
            {
                var fresh = player.body.skills;
                fresh.STR = skills.STR;
                fresh.RES = skills.RES;
                fresh.INT = skills.INT;
                fresh.expSTR = skills.expSTR;
                fresh.expRES = skills.expRES;
                fresh.expINT = skills.expINT;
                fresh.UpdateExpBoundaries();
            }
            if (!player.IsLocal)
            {
                var writer = Multiplayer.CreateNamedWriter(Recruit);
                writer.Put(player.playerId.id);
                Net.Server_SendToClientsVeryReliable(writer, new[] { player.playerId });
            }
        }
        player.Server_RespawnCharacter(position, transition);
    }

    internal static void DisconnectLocal()
    {
        if (Net.IsServer) DisconnectPlayer(ScavPlayer.LocalPlayer);
        else Net.Client_Send(DeliveryMethod.ReliableOrdered, Multiplayer.CreateNamedWriter(DisconnectRequest));
    }

    private static void DisconnectPlayer(ScavPlayer player)
    {
        if (!Net.IsServer || !player.body || !player.body.alive ||
            !(EndingRoom.Active || PeakRoute.IsPeak || DslSequence.ProtocolDestroyed(WorldGeneration.world))) return;
        player.body.consciousness = 0;
        player.body.brainHealth = 0;
        player.Server_RemindPlayersCurrentState();
        WorldGeneration.world.StartCoroutine(CheckTeamDefeat());
    }

    private static System.Collections.IEnumerator CheckTeamDefeat()
    {
        yield return new WaitForSecondsRealtime(3);
        if (!Net.IsServer || !Mode.Selected) yield break;
        foreach (var player in ScavPlayer.AllPlayers)
            if (player.body && player.body.alive && !(Net.IsDedicatedServer && player.IsLocal)) yield break;
        ReturnToLobby();
    }

    internal static void ReturnToLobby()
    {
        if (!Net.IsDedicatedServer)
        {
            PlayerCamera.main.ToMainMenu();
            return;
        }
        NetObjectRegistry.UnregisterAllObjectsButKeepInventory();
        var writer = Net.CreateWriter(NetmsgId.CLIENT_GoBackToMainMenu);
        writer.Put(0);
        Net.Server_SendToClientsVeryReliable(writer, ServerMain.AllClientIdsExceptHost);
        Multiplayer.showMultiplayerMenu = true;
        UnityEngine.SceneManagement.SceneManager.LoadScene("PreGen");
    }

    internal static void Spectate()
    {
        if (PauseHandler.paused) PauseHandler.TogglePause();
        if (PlayerCamera.main && PlayerCamera.main.body && !PlayerCamera.main.body.alive)
            UIInGame.StartSpectatorMode();
    }
}
