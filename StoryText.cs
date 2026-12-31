using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace TheMountaineer;

internal static class StoryText
{
    private static readonly Newtonsoft.Json.Linq.JObject Defaults = LoadLanguage(true);
    private static readonly Newtonsoft.Json.Linq.JObject Local = LoadLanguage(false);
    private static readonly Dictionary<string,string> Builtin = Defaults["UI"]!.ToObject<Dictionary<string,string>>()!;
    private static readonly Dictionary<string,string> Ui = Read<Dictionary<string,string>>("UI", (_,_) => true);
    internal static string Get(string key) => Ui.TryGetValue(key,out var value) && !string.IsNullOrWhiteSpace(value) ? value : Builtin[key];
    internal static readonly string[] Epilogue = ReadStrings("Epilogue")
        .Select(page => page.Replace("\r\n", "\n").Replace("\n\n", "\n<>\n")).ToArray();
    internal static string Format(string key, params object[] values)
    {
        try { return string.Format(Get(key),values); }
        catch (System.FormatException) { return string.Format(Builtin[key],values); }
    }
    internal static readonly Dictionary<string, string[]> Alexia = ReadLines("Alexia");
    internal static readonly string[] News = Read<string[]>("News", (items, defaults) =>
        items.Length == defaults.Length && items.Select((article, i) => !string.IsNullOrWhiteSpace(article) &&
            article.Split(new[] {'\r','\n'}, StringSplitOptions.RemoveEmptyEntries).Length >= (i == 0 ? 5 : 3)).All(ok => ok));
    internal static readonly Dictionary<string, string[]> Admin = ReadLines("Administrator");
    private static readonly Dictionary<string, string[]> Player = ReadLines("Protagonist");
    private static readonly Dictionary<string, string[]> Observer = ReadLines("Observer");
    internal static readonly string[] Warp = ReadStrings("EarthWarp");

    internal static string[] ReadStrings(string name) => Read<string[]>(name, (lines, defaults) =>
        lines.Length == defaults.Length && !lines.Any(string.IsNullOrWhiteSpace));

    private static Dictionary<string, string[]> ReadLines(string name) => Read<Dictionary<string, string[]>>(name,
        (lines, defaults) => defaults.All(pair => lines.TryGetValue(pair.Key, out var list) && list != null &&
            list.Length == pair.Value.Length && !list.Any(string.IsNullOrWhiteSpace) &&
            (name != "Alexia" || list.Zip(pair.Value, SameMarkers).All(valid => valid))));

    private static bool SameMarkers(string text, string original)
    {
        foreach (string token in new[] { "{pause}", "{name}" })
            if (text.Split(new[] {token}, StringSplitOptions.None).Length !=
                original.Split(new[] {token}, StringSplitOptions.None).Length) return false;
        return true;
    }

    private static T Read<T>(string name, Func<T, T, bool> valid) where T : class
    {
        var defaults = Defaults[name]!.ToObject<T>()!;
        try
        {
            var data = Local[name]?.ToObject<T>();
            if (data != null && valid(data, defaults)) return data;
        }
        catch (JsonException ex) { Plugin.Log.LogWarning(ex.Message); }
        Plugin.Log.LogWarning($"Lang/lang.json: invalid {name}, using embedded version.");
        return defaults;
    }

    private static Newtonsoft.Json.Linq.JObject LoadLanguage(bool embedded)
    {
        var assembly = typeof(StoryText).Assembly;
        if (!embedded)
        {
            try
            {
                string path = Path.Combine(Path.GetDirectoryName(assembly.Location)!, "Lang", "lang.json");
                return Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(path));
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                Plugin.Log.LogWarning(ex.Message);
                return Defaults;
            }
        }
        using var reader = new StreamReader(assembly.GetManifestResourceStream("Lang.lang.json")!);
        return Newtonsoft.Json.Linq.JObject.Parse(reader.ReadToEnd());
    }

    internal static string[] Monologue(string key, Body body) => Player[key + (body.charType switch
    {
        1 => ".MILKY", 2 => ".DUNE", _ => ".EXP"
    })];

    internal static bool PauseQuote(ref string __result)
    {
        var world = WorldGeneration.world;
        if (EndingRoom.Active)
        {
            var lines = Observer["facility"];
            __result = lines[UnityEngine.Random.Range(0, lines.Length)];
            return false;
        }
        if (!Mode.Active || !PlayerCamera.main || !PlayerCamera.main.body || !PlayerCamera.main.body.hasCargo) return true;
        bool peak = PeakRoute.IsPeakWorld(world);
        if (!peak && DslSequence.ResolutionState(world) != DslResolutionState.Succeeded) return true;
        if (peak && PeakMoodles.Stage >= 4) __result = Observer["silence"][0];
        else
        {
            var cargo = Observer["cargo"];
            int index = UnityEngine.Random.Range(0, cargo.Length + (peak ? Observer["peak"].Length : 0));
            __result = index < cargo.Length ? cargo[index] : Observer["peak"][index - cargo.Length];
        }
        return false;
    }
}
