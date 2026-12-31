using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace TheMountaineer;

internal static class SkyConsole
{
    private static void WriteLog(string message)
    {
        var console = ConsoleScript.instance;
        if (console != null)
            console.ExecuteCommand("log " + message);
        else
            Plugin.Log.LogInfo(message);
    }

    private static bool registered;

    internal static void Reset() => registered = false;

    internal static void TryRegisterCommands()
    {
        if (registered) return;
        if (ConsoleScript.Commands == null || ConsoleScript.Commands.Count == 0) return;
        RegisterCommands();
        registered = true;
    }

    internal static void RegisterCommands()
    {
        AddIfMissing(new Command("tmending", StoryText.Get("endingHelp"), args =>
        {
            var world = WorldGeneration.world;
            var camera = PlayerCamera.main;
            if (args.Length != 1 || TogetherBridge.IsRunning || !Mode.Active || !world.worldExists ||
                world.generatingWorld || !camera || !camera.body || !camera.body.alive ||
                world.cutsceneActive || (MinigameBase.main && MinigameBase.main.currentMinigame))
            {
                WriteLog(StoryText.Get("endingUnavailable"));
                return;
            }
            EndingRoom.Enter(world, camera);
        }, null));
        AddIfMissing(new Command("dslprobe", "Consume DSL probes (optional count 1..100).", args =>
        {
            var world = WorldGeneration.world;
            if (!DslProgress.Probe(args, world && Mode.Selected, () => DslSequence.OnCoreConsumed(world)))
                WriteLog(StoryText.Get("probe"));
        }, null));
        AddIfMissing(new Command(
            "skyinfo",
            "Outputs all current Mountaineer sky shader, atmosphere, rain, rift, and sunlight parameters.",
            _ =>
            {
                if (!Mode.Active)
                {
                    WriteLog(StoryText.Format("inactive", SkyRules.FormatMMSS(SkySystem.CycleTime), SkySystem.CycleTime, SkySystem.EffectiveTimeSpeed, SkySystem.SyncStatusText, SkySystem.NativeStateText));
                    return;
                }
                SkyEnvironment env = SkySystem.LastEnv;
                WriteLog(StoryText.Format("sky", env.Layer, env.LayerHeight * 100f, StoryText.Get(env.Sun.PhaseName), SkyRules.FormatMMSS(env.Sun.CycleSeconds), env.Sun.CycleSeconds, SkySystem.EffectiveTimeSpeed, SkySystem.SyncStatusText));
                WriteLog(StoryText.Format("sun", env.Sun.SunX, env.Cloud.SunScreenY, env.AtmAlt, env.AtmDensity * 100f, env.Cloud.CamKm, env.Cloud.SeaFactor * 100f, SkyRules.DefaultCloudBase));
                string noiseTag = SkySystem.EffectiveRainNoiseOverride.HasValue ? StoryText.Get("fixed") : "";
                WriteLog(StoryText.Format("rain", env.Rain, StoryText.Format(env.RainRule, SkyRules.DefaultLayer7Rain), SkySystem.WeatherSeed, env.RawRainNoise, noiseTag, SkyRules.DefaultRainThreshold, SkySystem.RainTime, env.Cloud.BelowStorm * 100f));
                WriteLog(StoryText.Format("storm", env.Storm * 100f, env.Lightning.FarA.Intensity, env.Lightning.FarB.Intensity, env.Lightning.Near.Intensity, env.Lightning.CaveFlash));
                WriteLog(StoryText.Format("rift", SkySystem.RiftSeed, SkyRules.DefaultRiftDensity, SkyRules.DefaultRiftCrack));
                WriteLog(StoryText.Format("sunlight", env.EffSunStrength, env.EffSunReach, env.EffSunRadius, env.SunTintR, env.SunTintG, env.SunTintB, SkySystem.NativeStateText));
                WriteLog(StoryText.Format("light", env.RiftLightStrength, env.RiftAmbientStrength, env.RiftLightSpread, env.RiftLightR, env.RiftLightG, env.RiftLightB, env.LightningRiftStrength, env.LightningAmbientStrength));
            },
            null));

        var timeAutofill = new Dictionary<int, List<string>>
        {
            [0] = new List<string> { "sunrise", "day", "noon", "sunset", "night", "reset" }
        };
        AddIfMissing(new Command(
            "skytime",
            "Sets sky shader cycle time only (seconds 0..1200, MM:SS, or sunrise/day/noon/sunset/night). Does not affect game mechanics.",
            args =>
            {
                if (TogetherBridge.IsRunning)
                {
                    WriteLog(StoryText.Get("offline"));
                    return;
                }
                if (args.Length < 2)
                {
                    SunState cur = SkyRules.EvaluateSun(SkySystem.CycleTime);
                    WriteLog(StoryText.Format("timeHelp", SkyRules.FormatMMSS(cur.CycleSeconds), cur.CycleSeconds, StoryText.Get(cur.PhaseName)));
                    return;
                }
                if (!SkyRules.TryParseSkyTime(args[1], out float sec))
                {
                    WriteLog(StoryText.Format("badTime", args[1]));
                    return;
                }
                SkySystem.SetCycleTime(sec);
                SunState next = SkyRules.EvaluateSun(SkySystem.CycleTime);
                WriteLog(StoryText.Format("setTime", SkyRules.FormatMMSS(next.CycleSeconds), next.CycleSeconds, StoryText.Get(next.PhaseName)));
            },
            timeAutofill,
            ("time", "Seconds (0..1200), MM:SS, or sunrise/day/noon/sunset/night")));

        var speedAutofill = new Dictionary<int, List<string>>
        {
            [0] = new List<string> { "0", "1", "5", "15", "60", "120" }
        };
        AddIfMissing(new Command(
            "skyspeed",
            "Sets sky shader time progression multiplier (0 pauses sky, 1 is real-time 20-min cycle). Does not affect game mechanics.",
            args =>
            {
                if (TogetherBridge.IsRunning)
                {
                    WriteLog(StoryText.Get("offline"));
                    return;
                }
                if (args.Length < 2)
                {
                    WriteLog(StoryText.Format("speedHelp", SkySystem.TimeSpeed));
                    return;
                }
                if (!float.TryParse(args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float mult) ||
                    float.IsNaN(mult) || float.IsInfinity(mult) || mult < 0f || mult > 1000f)
                {
                    WriteLog(StoryText.Format("badSpeed", args[1]));
                    return;
                }
                SkySystem.SetTimeSpeed(mult);
                WriteLog(StoryText.Format("setSpeed", SkySystem.TimeSpeed));
            },
            speedAutofill,
            ("multiplier", "Time speed multiplier (0..1000, default 1)")));

        var rainNoiseAutofill = new Dictionary<int, List<string>>
        {
            [0] = new List<string> { "off", "0", "0.5", "0.7", "0.85", "0.95" }
        };
        AddIfMissing(new Command(
            "skyrainnoise",
            "Overrides the weather rain noise output (0..1) for Mountaineer sky, or 'off' to restore automatic Perlin noise. Disabled in multiplayer.",
            args =>
            {
                if (TogetherBridge.IsRunning)
                {
                    WriteLog(StoryText.Get("offline"));
                    return;
                }
                if (args.Length < 2)
                {
                    string state = SkySystem.RainNoiseOverride.HasValue
                        ? StoryText.Format("manualNoise", SkySystem.RainNoiseOverride.Value)
                        : StoryText.Format("autoNoise", SkySystem.LastEnv.RawRainNoise);
                    WriteLog(StoryText.Format("noiseHelp", state, SkyRules.DefaultRainThreshold));
                    return;
                }
                if (!SkyRules.TryParseRainNoise(args[1], out float? parsed))
                {
                    WriteLog(StoryText.Format("badNoise", args[1]));
                    return;
                }
                SkySystem.SetRainNoiseOverride(parsed);
                if (parsed.HasValue)
                    WriteLog(StoryText.Format("setNoise", parsed.Value));
                else
                    WriteLog(StoryText.Get("resetNoise"));
            },
            rainNoiseAutofill,
            ("value", "Rain noise output (0..1) or 'off'")));

        var postAutofill = new Dictionary<int, List<string>>
        {
            [0] = new List<string> { "on", "off" }
        };
        AddIfMissing(new Command(
            "skypost",
            "Toggle Mountaineer post-processing cleanup (restrained Bloom, unquantized color, soft biome tint).",
            args =>
            {
                if (args.Length < 2)
                {
                    WriteLog(StoryText.Format("postHelp", StoryText.Get(PostProcessSystem.Enabled ? "on" : "off"), StoryText.Get(PostProcessSystem.IsActive ? "yes" : "no")));
                    return;
                }
                string token = args[1].Trim().ToLowerInvariant();
                if (token is "on" or "1" or "true")
                {
                    PostProcessSystem.SetEnabled(true);
                    WriteLog(StoryText.Get("postOn"));
                }
                else if (token is "off" or "0" or "false")
                {
                    PostProcessSystem.SetEnabled(false);
                    WriteLog(StoryText.Get("postOff"));
                }
                else
                {
                    WriteLog(StoryText.Format("badPost", args[1]));
                }
            },
            postAutofill,
            ("state", "on or off")));
    }

    private static void AddIfMissing(Command cmd)
    {
        if (!ConsoleScript.Commands.Any(c => string.Equals(c.name, cmd.name, StringComparison.OrdinalIgnoreCase)))
            ConsoleScript.Commands.Add(cmd);
    }
}
