using System.Collections;
using HarmonyLib;
using UnityEngine;

namespace TheMountaineer;

internal sealed partial class EndingRoom
{
    internal bool Ready { get; private set; }

    internal static void Enter(WorldGeneration world, PlayerCamera camera)
    {
        if (Active) return;
        DslSequence.StopAbilities(world);
        var room = Create();
        room.BeginSilence();
        room.player = camera;
        room.body = camera.body;
        room.eligible = room.body.skills.INT >= 17;
        room.items = room.body.GetAllItemsThorough().Count != 0;
        room.StartCoroutine(room.ChangeLayer(world));
    }

    private static EndingRoom Create()
    {
        PeakWorld.Release();
        var root = new GameObject("TM Facility");
        root.transform.position = new Vector3(-EndX/16f,0,0);
        return Current = root.AddComponent<EndingRoom>();
    }

    internal static void EnterServer(WorldGeneration world)
    {
        var room = Create();
        room.enabled = false;
        room.StartCoroutine(room.ServerLayer(world));
    }

    private IEnumerator ServerLayer(WorldGeneration world)
    {
        world.StopAllCoroutines();
        world.ResetLayerModifiers();
        yield return Allocate(world, null);
        BuildShell(world, world.tiles);
        first = Door(264,48);
        second = Door(856,56);
        Ready = true;
    }

    private static IEnumerator Allocate(WorldGeneration world, TMPro.TMP_Text? status)
    {
        foreach (var blood in FindObjectsOfType<GroundBlood>(true))
            Destroy(blood.gameObject);
        var clear = world.Clear();
        while (clear.MoveNext())
        {
            world.loadingObject.SetActive(false);
            if (status) status!.text = world.loadingText.text;
            yield return clear.Current;
            if (!TogetherBridge.IsClient) continue;
            var grid = world.worldGrid.transform;
            var budget = System.Diagnostics.Stopwatch.StartNew();
            for (int i = grid.childCount - 1; i >= 0; i--)
            {
                Destroy(grid.GetChild(i).gameObject);
                if (budget.ElapsedMilliseconds < 10) continue;
                yield return null;
                budget.Restart();
            }
        }
        world.biomeDepth = 11;
        var allocate = (IEnumerator)AccessTools.Method(typeof(WorldGeneration), "InstantiateWorld")
            .Invoke(world, new object[]{false});
        while (allocate.MoveNext())
        {
            world.loadingObject.SetActive(false);
            if (status) status!.text = world.loadingText.text;
            yield return allocate.Current;
        }
        world.allowEarthquakes = world.forceRain = false;
        if (TogetherBridge.IsRunning) RadiationLine.line.gameObject.SetActive(false);
        world.layerTimeSpent = 0;
        world.timeSinceFinishedGeneration = 10;
    }

    private IEnumerator ChangeLayer(WorldGeneration world)
    {
        world.StopAllCoroutines();
        MusicManager.main.StopSong();
        world.ResetLayerModifiers();
        BeginBlackout();
        var status=CornerText(world);
        player.OnBecameConscious();
        player.blackAmount = 1;
        player.consciousnessFade.color = Color.clear;
        player.depthMeter.SetActive(false);
        world.savePanel.SetActive(false);
        body.forceNoMovement = true;
        Time.timeScale = 0;
        var music = StartCoroutine(PrepareMusic());
        yield return Allocate(world, status);
        world.SetFog(0);
        FluidManager.main.RenderFluids();
        player.volume.profile = world.tutorialProfile;
        Camera.main.clearFlags = CameraClearFlags.SolidColor;
        Camera.main.backgroundColor=Color.black;
        Traverse.Create(player).Field("alertTime").SetValue(0f);
        world.SetLoadingText("gencreatingterrain");
        status.text=world.loadingText.text;
        yield return null;
        yield return music;
        Build(player);
        world.UpdateChunkVisibility();
        Destroy(status.gameObject);
        body.forceWalk = body.forceNoMovement = false;
        Time.timeScale = 1;
        Ready = true;
    }
}
