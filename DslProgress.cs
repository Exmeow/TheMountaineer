using System;
using System.Collections.Generic;

namespace TheMountaineer;

internal sealed class DslProgress
{
    internal const string Field = "theMountaineerDslResolution";
    internal static float Read(Dictionary<string, object> settings) =>
        settings.TryGetValue(Field, out var raw) && raw is float f && f > 0 ? Math.Min(f, 1f) : 0f;

    internal static void Reward(Dictionary<string, object> settings) =>
        settings[Field] = Math.Min(1f, Read(settings) + 1f / 9f);

    internal static bool Consuming(float metadata, bool clock, bool overseer, bool bullet = false) =>
        metadata > 0 && (clock || overseer || bullet);

    internal static int UnlockNext(int mask, int count)
    {
        for (int i = 0; i < count; i++)
            if ((mask & (1 << i)) == 0) return mask | (1 << i);
        return mask;
    }

    internal const float BulletRate = 0.2f;
    internal static float Drain(float clockDuration, bool observing, bool bullet, int remoteObservers = 0) =>
        (clockDuration > 0 ? 120f / clockDuration : 0f) + ((observing ? 1 : 0) + remoteObservers) * (bullet ? 1f : .2f) + (bullet ? 1f : 0f);
    internal static bool IgnoreSpeed(bool armed, bool fast) => armed && fast;
    internal static bool ApplySpeed(bool armed, bool paused, bool slowmo) => armed && !paused && !slowmo;
    internal static double DspStart(double dsp, double world, double start, float rate) => dsp + (start - world) / rate;
    internal static double Sample(double playAt, double start, float rate, int frequency) => (playAt - start) * rate * frequency;

    internal static bool Probe(string[] args, bool selected, Action consume)
    {
        int count = 1;
        if (!selected || args.Length > 2 || (args.Length == 2 && (!int.TryParse(args[1], out count) || count < 1 || count > 100))) return false;
        for (int i = 0; i < count; i++) consume();
        return true;
    }

    internal static bool HasTreatment<T>(IEnumerable<T> items, Func<T, string> id, Func<T, IEnumerable<T>> children)
    {
        foreach (var item in items)
        {
            if (id(item) is "bandage" or "rippeddressing" or "medicalsuture" or "tourniquet" or
                "adhesivebandage" or "analgesicgauze" or "alginate" or "rag" or "sterilizedbandage" or
                "plasticbandage" or "musharm" or "bulbskin" or "woundglue" or "bloodcoagulant" or "clottingmush" or "lrd" ||
                HasTreatment(children(item), id, children)) return true;
        }
        return false;
    }

    internal static bool WaitForTreatment(float litresPerMinute, bool supplies) => supplies && litresPerMinute >= 0.01f;
    internal static bool Stationary(bool selected, int depth, bool peak) => selected && depth == 9 && !peak;
    internal static bool Urgent(bool active, bool stationary) => active && !stationary;
    internal static bool CanSuspend(bool clock, bool stationary) => clock && !stationary;
    internal const float BarrierOffsetMeters = 50f;
    internal const float BarrierOffsetUnits = BarrierOffsetMeters / FlowRules.MetresPerUnit;
    internal static float Exposure(float playerY, float lineY) => Math.Clamp(playerY - lineY, 0f, 10f);
    internal static float DialogueHoldSeconds(string line) => Math.Clamp(3.6f + line.Length * 0.14f, 5.5f, 8.5f);
    internal const double DialogueInterLineGap = 1.4;
    internal bool? Success { get; private set; }
    internal bool Destroyed { get; private set; }
    internal bool DialogueFinished { get; private set; }
    internal bool AllowPod => Success != true;
    internal bool SuppressPlayerSpeech => Success == true && !DialogueFinished;
    internal void Acquire(float resolution) => Success ??= resolution >= 1f;
    internal void Break() => Destroyed = Success == true;
    internal void FinishDialogue() { if (Success == true) DialogueFinished = true; }
}
