using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace TheMountaineer;

internal static class PeakMoodles
{
    internal const string DoomIcon = "themountaineer_impendingdoom";
    internal const string OriginalDoomIcon = "impendingdoom";
    internal const string StormIcon = "themountaineer_electromagneticstorm";
    internal const string PlanetIcon = "themountaineer_abandonedplanet";
    internal const float FarewellUnlockMetres = 400f;
    private static WorldGeneration? owner;
    private static int stage;

    internal static int Stage => stage;

    internal static void Install(Harmony harmony)
    {
        PatchSet.Add(harmony, PatchSet.Method(typeof(MoodleManager), "Awake"), typeof(PeakMoodles), nameof(RegisterIcons), "postfix");
        PatchSet.Add(harmony, PatchSet.Method(typeof(MoodleManager), "AddAllMoodles"), typeof(PeakMoodles), nameof(InsertAfterImpendingDoom), "transpiler");
        PatchSet.Add(harmony, PatchSet.Method(typeof(WorldGeneration), "Update"), typeof(PeakMoodles), nameof(AdvanceFromWorld), "postfix");
        PatchSet.Add(harmony, PatchSet.Method(typeof(Body), "Update"), typeof(PeakMoodles), nameof(ClearPressureBeforeUpdate), "prefix");
        PatchSet.Add(harmony, PatchSet.Method(typeof(Body), "Update"), typeof(PeakMoodles), nameof(ClearPressureAfterUpdate), "postfix");
        PatchSet.Add(harmony, PatchSet.Method(typeof(MoodleManager), "AddMoodle"), typeof(PeakMoodles), nameof(SuppressPressureMoodle), "prefix");
    }

    internal static void Release()
    {
        owner = null;
        stage = 0;
    }

    private static void RegisterIcons(MoodleManager __instance)
    {
        __instance.icons[DoomIcon] = __instance.icons[OriginalDoomIcon];
        LoadIcon(__instance, StormIcon, "shockwave.png");
        LoadIcon(__instance, PlanetIcon, "planet.png");
    }

    private static void LoadIcon(MoodleManager manager, string key, string fileName)
    {
        string path = Path.Combine(Plugin.Directory, "Moodles", fileName);
        var bytes = File.ReadAllBytes(path);
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false)
        {
            name = key + "Texture",
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.DontSave
        };
        try
        {
            if (!ImageConversion.LoadImage(texture, bytes, false))
                throw new InvalidDataException($"Unity could not decode {path}.");
            var sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f), 33.3333f);
            sprite.name = key;
            sprite.hideFlags = HideFlags.DontSave;
            manager.icons[key] = sprite;
        }
        catch
        {
            UnityEngine.Object.Destroy(texture);
            throw;
        }
    }

    private static bool Advance(WorldGeneration world, Body body)
    {
        if (!body.alive) return false;
        if (!ReferenceEquals(owner, world))
        {
            owner = world;
            stage = 0;
        }

        int previous = stage;
        if (stage < 1) stage = 1;

        float metres = PeakEmp.BodyMetres(world, body);
        if (stage < 2 && PeakEmp.BodyStrength(world, body) > 0f) stage = 2;
        if (stage < 3 && metres > PeakEmp.HarmonicUnlockMetres)
        {
            stage = 3;
            body.happiness += 25f;
        }
        if (stage < 4 && metres > FarewellUnlockMetres && PeakEmp.StrengthAt(metres) <= 0f)
        {
            stage = 4;
            body.happiness += 50f;
        }
        return stage != previous;
    }

    internal static void AdvanceFromWorld(WorldGeneration __instance)
    {
        if (__instance.generatingWorld || !__instance.worldExists || !PeakRoute.IsPeakWorld(__instance)) return;
        var body = PlayerCamera.main ? PlayerCamera.main.body : null;
        var manager = MoodleManager.main;
        if (!body || !manager || !Advance(__instance, body!)) return;
        manager!.UpdateMoodles();
    }

    private static IEnumerable<CodeInstruction> InsertAfterImpendingDoom(IEnumerable<CodeInstruction> instructions)
    {
        var codes = instructions.ToList();
        var unchipped = AccessTools.PropertyGetter(typeof(WorldGeneration), nameof(WorldGeneration.unchipped));
        var cardiacArrest = AccessTools.PropertyGetter(typeof(Body), nameof(Body.inCardiacArrest));
        for (int i = 0; i + 4 < codes.Count; i++)
        {
            if (!codes[i].Calls(unchipped) || !codes[i + 4].Calls(cardiacArrest)) continue;
            codes.InsertRange(i, new[]
            {
                new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(codes[i]),
                new CodeInstruction(OpCodes.Call, PatchSet.Method(typeof(PeakMoodles), nameof(AddStageMoodle)))
            });
            return codes;
        }
        throw new InvalidOperationException("Peak: could not find the Moodle slot after impending doom.");
    }

    private static void AddStageMoodle(MoodleManager manager)
    {
        var world = WorldGeneration.world;
        if (!world || !PeakRoute.IsPeakWorld(world)) return;

        switch (stage)
        {
            case 1:
                manager.AddMoodle(1, DoomIcon, StoryText.Get("stage1"), StoryText.Get("stageDesc1"), false, false);
                break;
            case 2:
                manager.AddMoodle(3, StormIcon, StoryText.Get("stage2"), StoryText.Get("stageDesc2"), true, false);
                break;
            case 3:
                manager.AddMoodle(3, PlanetIcon, StoryText.Get("stage3"), StoryText.Get("stageDesc3"), true, false);
                break;
            case 4:
                manager.AddMoodle(7, PlanetIcon, StoryText.Get("stage4"), StoryText.Get("stageDesc4"), false, false);
                break;
        }
    }

    private static bool PressureDisabled => Mode.Active && (WorldGeneration.world.biomeDepth == 8 || WorldGeneration.world.biomeDepth == PeakRoute.Biome);

    private static void ClearPressureBeforeUpdate(Body __instance)
    {
        if (PressureDisabled) __instance.barotrauma = 0f;
    }

    private static void ClearPressureAfterUpdate(Body __instance)
    {
        if (PressureDisabled) __instance.barotrauma = 0f;
    }

    private static bool SuppressPressureMoodle(string icon) => !(PressureDisabled && icon == nameof(Body.barotrauma));
}
