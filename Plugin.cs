using System;
using System.Linq;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace TheMountaineer;

[BepInPlugin(Id, "The Mountaineer", "2027.01.01.4")]
[BepInDependency("CasualtiesMP", BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency(QoLBridge.Id, BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency(CuSaveManagerBridge.Id, BepInDependency.DependencyFlags.SoftDependency)]
[BepInDependency(CUCoreLibBridge.Id, BepInDependency.DependencyFlags.SoftDependency)]
public sealed class Plugin : BaseUnityPlugin
{
    public const string Id = "exmeow.themountaineer";
    internal static readonly string Directory = System.IO.Path.GetDirectoryName(typeof(Plugin).Assembly.Location)!;
    internal static ManualLogSource Log = null!;
    private Harmony? harmony;
    private void Awake()
    {
        Log = Logger;
        BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue("CasualtiesMP", out var together);
        BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue(QoLBridge.Id, out var qol);
        BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue(CuSaveManagerBridge.Id, out var manager);
        BepInEx.Bootstrap.Chainloader.PluginInfos.TryGetValue(CUCoreLibBridge.Id, out var core);
        VersionWarning.Check(this, Application.version, together?.Metadata.Version, qol?.Metadata.Version,
            manager?.Metadata.Version, core?.Metadata.Version);
        harmony = new Harmony(Id);
        try
        {
            PatchSet.Install(harmony);
            DslStructures.Install(harmony);
            DslSequence.Install(harmony);
            DslAbilities.Install(harmony);
            RunOptions.Install(harmony);
            PeakRoute.Install(harmony);
            PeakWorld.Install(harmony);
            PeakMoodles.Install(harmony);
            PeakSurvival.Install(harmony);
            SummitFilm.Install(harmony);
            EndingCare.Install(harmony);
            EndingPrompt.Install(harmony);
            if (together != null) TogetherBridge.Install(harmony, together);
            if (qol?.Metadata.Version == VersionWarning.QoL) QoLBridge.Install(harmony, qol.Instance.GetType().Assembly);
            if (manager?.Metadata.Version == VersionWarning.CuSaveManager) CuSaveManagerBridge.Install(harmony, manager.Instance.GetType().Assembly);
            if (core?.Metadata.Version == VersionWarning.CUCoreLib) CUCoreLibBridge.Install(harmony, core.Instance.GetType().Assembly);
            Mode.Register();
            StartCoroutine(DslAudio.Load());
            SkySystem.Initialize(transform);
            PostProcessSystem.Initialize();
            SkyConsole.TryRegisterCommands();
            Logger.LogInfo("登山者：流程、地形方向与 D3D11 天空/裂隙/辉光补丁已加载。");
        }
        catch (Exception ex)
        {
            SkyConsole.Reset();
            PostProcessSystem.Shutdown();
            SkySystem.Shutdown();
            harmony.UnpatchSelf();
            Logger.LogError($"登山者初始化失败：{ex}");
            throw;
        }
    }
    private void Update() => SkyConsole.TryRegisterCommands();
    private void LateUpdate()
    {
        bool network = TeamDsl.Enabled && TogetherBridge.IsRunning;
        if (network) TeamRoute.Tick();
        bool dedicated = network && TeamEnding.Dedicated;
        if (!dedicated) PostProcessSystem.SyncCurrentFrame();
        if (EndingRoom.Active) return;
        if (!dedicated) DslSequence.Tick();
        else DslSequence.TickServerSpeed();
        if (network && TogetherBridge.IsServer) TeamDsl.Publish();
        if (!dedicated) PeakStory.Tick();
    }
    private void OnDestroy()
    {
        PeakStory.Release();
        SkyConsole.Reset();
        PostProcessSystem.Shutdown();
        SkySystem.Shutdown();
        harmony?.UnpatchSelf();
    }
}

internal static class Mode
{
    internal static bool Selected => WorldGeneration.runSettings != null &&
        WorldGeneration.runSettings.TryGetValue(FlowRules.Setting, out var selected) && selected is bool b && b;
    internal static bool Active => !EndingRoom.Active && WorldGeneration.world != null && FlowRules.Applies(Selected,
        WorldGeneration.world.biomeDepth, WorldGeneration.world.biomeOverride == WorldGeneration.OverrideSceneType.None);
    internal static bool Up => Active && FlowRules.GoesUp(WorldGeneration.world.biomeDepth);

    internal static void Register()
    {
        if (!RunSettings.settingTypes.Any(s => s.name == FlowRules.Setting))
        {
            int index = RunSettings.settingTypes.FindIndex(s => s.name == "endless");
            RunSettings.settingTypes.Insert(index + 1, new RunSettingBool(FlowRules.Setting));
            RunSettings.settingTypes.Insert(index + 2, new RunSettingDropdown(RunOptions.WallCoverage, new[] { "normal", "high" })
            {
                divider = "themountaineer"
            });
            RunSettings.settingTypes.Insert(index + 3, new RunSettingBool(RunOptions.DisableAbilities));
            RunSettings.settingTypes.Insert(index + 4, new RunSettingFloat(RunOptions.MetadataCost)
            {
                limits = new RangeF(.2f, 3f),
                postfix = "x"
            });
        }
        var defaults = RunSettings.GetPreset("normal").presetValues;
        defaults[FlowRules.Setting] = false;
        defaults[RunOptions.WallCoverage] = 0;
        defaults[RunOptions.DisableAbilities] = false;
        defaults[RunOptions.MetadataCost] = 1f;
    }
    internal static bool Translate(string __0, ref string __result)
    {
        string? key = __0 switch
        {
            "runset" + FlowRules.Setting => "mode",
            "runset" + FlowRules.Setting + "dsc" => "modeDescription",
            "rundivthemountaineer" => "modeSettings",
            "runset" + RunOptions.WallCoverage => "wallCoverage",
            "runset" + RunOptions.WallCoverage + "dsc" => "wallCoverageDescription",
            "runset" + RunOptions.WallCoverage + "normal" => "wallNormal",
            "runset" + RunOptions.WallCoverage + "high" => "wallHigh",
            "runset" + RunOptions.DisableAbilities => "disableAbilities",
            "runset" + RunOptions.DisableAbilities + "dsc" => "disableAbilitiesDescription",
            "runset" + RunOptions.MetadataCost => "metadataCost",
            "runset" + RunOptions.MetadataCost + "dsc" => "metadataCostDescription",
            _ => null
        };
        if (key == null) return true;
        __result = StoryText.Get(key);
        return false;
    }
}

internal static class Flow
{
    internal static Vector3 ReversePosition(Transform transform)
    {
        Vector3 p = transform.position;
        if (Mode.Active) p.y = -p.y;
        return p;
    }
    internal static Vector3 UpPosition(Transform transform)
    {
        Vector3 p = transform.position;
        if (Mode.Up) p.y = -p.y;
        return p;
    }
    internal static void SetUpPosition(Transform transform, Vector3 p)
    {
        if (Mode.Up) p.y = -p.y;
        transform.position = p;
    }
    internal static Vector3 Behind()
    {
        return Mode.Up ? Vector3.up : Vector3.down;
    }
    internal static float AheadRange(float min, float max)
    {
        var world = WorldGeneration.world;
        if (PeakRoute.IsPeakWorld(world) && Mathf.Abs(min + world.halfHeight) < 0.01f)
            return UnityEngine.Random.Range(min, PeakTerrain.BaseRows - (float)world.halfHeight);
        if (Mode.Up && PlayerCamera.main != null && PlayerCamera.main.body != null &&
            Mathf.Abs(min + world.halfHeight) < 0.01f)
        {
            float gap = PlayerCamera.main.body.transform.position.y - max;
            if (Mathf.Abs(gap - 5f) < 0.01f || Mathf.Abs(gap - 100f) < 0.01f)
            {
                min = Mathf.Min(world.halfHeight, max + gap * 2f);
                max = world.halfHeight;
            }
        }
        return UnityEngine.Random.Range(min, max);
    }
    internal static float AheadClamp(float value, float min, float max)
    {
        if (Mode.Up && Mathf.Abs(min + WorldGeneration.world.halfHeight) < 0.01f)
        {
            float gap = PlayerCamera.main.body.transform.position.y - max;
            if (Mathf.Abs(gap - 5f) < 0.01f)
            {
                min = max + 10f;
                max = WorldGeneration.world.halfHeight;
            }
        }
        return Mathf.Clamp(value, min, max);
    }
    internal static void FinishLiquid(FluidManager fluid, int x, int y, byte kind)
    {
        if (Mode.Active)
        {
            Vector2Int p = WorldGeneration.world.WorldToBlockPos(PlayerCamera.main.body.transform.position);
            if (Mathf.Abs(x - p.x) > 16 || Mathf.Abs(y - p.y) > 16) return;
        }
        fluid.SetLiquid(x, y, kind);
    }
    internal static void SetTerrain(ushort[,] grid, int x, int y, ushort value)
    {
        if (Mode.Active)
        {
            int biome = WorldGeneration.world.biomeDepth;
            if (biome == 9 && value == 39) return;
            if (biome == 10 && y < 4) value = 0;
        }
        grid[x, y] = value;
    }
}
