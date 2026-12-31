using System;
namespace TheMountaineer;

internal enum ThunderChannel : byte
{
    FarA = 0,
    FarB = 1,
    Near = 2
}

internal enum ThunderClipKind : byte
{
    FarLarge = 0,
    NearShort = 1,
    NearWide = 2
}

internal readonly struct ThunderCue
{
    public readonly ThunderClipKind Clip;
    public readonly float EventTime;
    public readonly float Delay;
    public readonly float Volume;
    public readonly float Pitch;
    public readonly float Pan;
    public readonly float Cooldown;
    public readonly bool IsNear;

    public ThunderCue(ThunderClipKind clip, float eventTime, float delay, float volume, float pitch, float pan, float cooldown, bool isNear)
    {
        Clip = clip;
        EventTime = eventTime;
        Delay = delay;
        Volume = volume;
        Pitch = pitch;
        Pan = pan;
        Cooldown = cooldown;
        IsNear = isNear;
    }
}

internal static class ThunderAudioRules
{
    internal static float Sample01(int weatherSeed, int slot, ThunderChannel channel, uint salt)
    {
        unchecked
        {
            uint x = (uint)weatherSeed ^ ((uint)slot * 0x9e3779b9u) ^ ((uint)channel * 0x85ebca6bu) ^ salt;
            x ^= x >> 16;
            x *= 0x7feb352du;
            x ^= x >> 15;
            x *= 0x846ca68bu;
            x ^= x >> 16;
            return (x >> 8) * (1f / 16777216f);
        }
    }

    internal static bool TryCreateCue(
        int weatherSeed, int slot, ThunderChannel channel, float eventTime, float flashX,
        float storm, float atmosphere, float seaFactor, float belowStorm, int layer, out ThunderCue cue)
    {
        cue = default;
        bool near = channel == ThunderChannel.Near;
        float sea = SkyRules.Smoothstep(0.35f, 0.75f, seaFactor);
        if (near && seaFactor > 0.35f) return false;

        float stormLevel = SkyRules.Clamp(Math.Max(storm, belowStorm), 0f, 1f);
        float chance = near ? 0.72f + 0.20f * stormLevel : 0.58f + 0.25f * stormLevel;
        if (Sample01(weatherSeed, slot, channel, 0x243f6a88u) >= chance) return false;

        ThunderClipKind clip;
        float delay;
        if (!near)
        {
            clip = ThunderClipKind.FarLarge;
            delay = SkyRules.Lerp(1.5f, 3.8f, Sample01(weatherSeed, slot, channel, 0x85a308d3u));
        }
        else if (Sample01(weatherSeed, slot, channel, 0x13198a2eu) < 0.5f)
        {
            clip = ThunderClipKind.NearShort;
            delay = SkyRules.Lerp(0.15f, 0.55f, Sample01(weatherSeed, slot, channel, 0x03707344u));
        }
        else
        {
            clip = ThunderClipKind.NearWide;
            delay = SkyRules.Lerp(0.45f, 1.10f, Sample01(weatherSeed, slot, channel, 0xa4093822u));
        }

        float cooldown = near
            ? SkyRules.Lerp(6f, 11f, Sample01(weatherSeed, slot, channel, 0x299f31d0u))
            : SkyRules.Lerp(10f, 18f, Sample01(weatherSeed, slot, channel, 0x082efa98u));
        float baseVolume = near ? 0.58f : 0.38f;
        float heightAttenuation = SkyRules.Lerp(SkyRules.Clamp(atmosphere, 0f, 1f), 0.55f, sea);
        if (layer == 10 && seaFactor <= 0.35f) heightAttenuation = 0f;
        float strikeScale = SkyRules.Lerp(0.76f, 1f, Sample01(weatherSeed, slot, channel, 0x452821e6u));
        float stormScale = 0.76f + 0.24f * stormLevel;
        float volume = baseVolume * heightAttenuation * strikeScale * stormScale;
        float pitch = near
            ? SkyRules.Lerp(0.98f, 1.02f, Sample01(weatherSeed, slot, channel, 0xec4e6c89u))
            : SkyRules.Lerp(0.96f, 1.01f, Sample01(weatherSeed, slot, channel, 0xbe5466cfu));
        float pan = SkyRules.Clamp((flashX - 0.5f) * 0.5f, -0.25f, 0.25f);
        cue = new ThunderCue(clip, eventTime, delay, volume, pitch, pan, cooldown, near);
        return volume > 0.001f;
    }

}
