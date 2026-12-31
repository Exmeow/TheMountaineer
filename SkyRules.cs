using System;
using System.Globalization;

namespace TheMountaineer;

internal readonly struct SunState
{
    public readonly float CycleSeconds;
    public readonly string PhaseName;
    public readonly float SunX;
    public readonly float SunY;
    public readonly float DayFactor;

    public SunState(float cycleSeconds, string phaseName, float sunX, float sunY, float dayFactor)
    {
        CycleSeconds = cycleSeconds;
        PhaseName = phaseName;
        SunX = sunX;
        SunY = sunY;
        DayFactor = dayFactor;
    }
}
internal readonly struct LightningFlash
{
    public readonly float X;
    public readonly float Y;
    public readonly float Radius;
    public readonly float Intensity;
    public readonly int Slot;
    public readonly float EventTime;
    public readonly bool Triggered;

    public LightningFlash(float x, float y, float radius, float intensity, int slot = 0, float eventTime = 0f, bool triggered = false)
    {
        X = x;
        Y = y;
        Radius = radius;
        Intensity = intensity;
        Slot = slot;
        EventTime = eventTime;
        Triggered = triggered;
    }
}

internal readonly struct LightningState
{
    public readonly LightningFlash FarA;
    public readonly LightningFlash FarB;
    public readonly LightningFlash Near;
    public readonly float CaveFlash;

    public LightningState(LightningFlash farA, LightningFlash farB, LightningFlash near, float caveFlash)
    {
        FarA = farA;
        FarB = farB;
        Near = near;
        CaveFlash = caveFlash;
    }
}

internal readonly struct CloudState
{
    public readonly float CamKm, Pitch, SeaFactor, SeaElevation, HorizonY, SunScreenY, BelowStorm;

    public CloudState(int layer, float h, float atmAlt, float sunY, float belowStorm, bool peak = false)
    {
        if (peak) CamKm = 11.35f;
        else if (layer == 10) CamKm = SkyRules.Lerp(10.10f, 11.35f, SkyRules.Smoothstep(0f, 0.65f, h));
        else if (layer == 11) CamKm = SkyRules.Lerp(0.20f, 0.65f, h);
        else if (atmAlt < 0.667f)
        {
            float t = atmAlt / 0.667f;
            CamKm = SkyRules.Lerp(0.20f, 2.85f, t * t * 0.35f + t * 0.65f);
        }
        else if (atmAlt < 0.778f) CamKm = SkyRules.Lerp(2.85f, 4.75f, (atmAlt - 0.667f) / 0.111f);
        else if (atmAlt < 0.889f) CamKm = SkyRules.Lerp(4.75f, 7.60f, (atmAlt - 0.778f) / 0.111f);
        else CamKm = SkyRules.Lerp(7.60f, 10.10f, (atmAlt - 0.889f) / 0.111f);
        Pitch = 0.44f * SkyRules.Smoothstep(0.71f, 0.83f, layer == 10 ? 1f : atmAlt);
        float rCam = 185f + CamKm;
        float cosDip = 191f / rCam;
        HorizonY = rCam > 191f
            ? SkyRules.Clamp(Pitch - (float)Math.Sqrt(Math.Max(0f, 1f - cosDip * cosDip)) / cosDip / 0.86f, 0.05f, 0.65f)
            : 0.44f;
        SeaFactor = SkyRules.Smoothstep(5f, 6.2f, CamKm);
        SeaElevation = SkyRules.Clamp((CamKm - 6f) / 5.35f, 0f, 1f);
        float sunHorizon = SeaFactor * HorizonY;
        SunScreenY = SkyRules.Lerp(sunY, sunHorizon + sunY * (1f - sunHorizon), SeaFactor);
        BelowStorm = belowStorm;
    }
}

internal readonly struct SkyEnvironment
{
    public readonly int Layer;
    public readonly float LayerHeight;
    public readonly float AtmAlt;
    public readonly bool IsSpace;
    public readonly float AtmDensity;
    public readonly float CloudAltFactor;
    public readonly CloudState Cloud;
    public readonly float RawRainNoise;
    public readonly float NoiseRain;
    public readonly float Rain;
    public readonly string RainRule;
    public readonly float Storm;
    public readonly LightningState Lightning;
    public readonly SunState Sun;
    public readonly float EffSunStrength;
    public readonly float EffSunReach;
    public readonly float EffSunRadius;
    public readonly float SunTintR;
    public readonly float SunTintG;
    public readonly float SunTintB;
    public readonly float RiftLightStrength;
    public readonly float RiftAmbientStrength;
    public readonly float RiftLightSpread;
    public readonly float RiftLightR;
    public readonly float RiftLightG;
    public readonly float RiftLightB;
    public readonly float LightningRiftStrength;
    public readonly float LightningAmbientStrength;

    public SkyEnvironment(
        int layer, float layerHeight, float atmAlt, bool isSpace, float atmDensity, float cloudAltFactor,
        CloudState cloud, float rawRainNoise, float noiseRain, float rain, string rainRule,
        float storm, LightningState lightning,
        SunState sun,
        float effSunStrength, float effSunReach, float effSunRadius,
        float sunTintR, float sunTintG, float sunTintB,
        float riftLightStrength, float riftAmbientStrength, float riftLightSpread,
        float riftLightR, float riftLightG, float riftLightB,
        float lightningRiftStrength, float lightningAmbientStrength)
    {
        Layer = layer;
        LayerHeight = layerHeight;
        AtmAlt = atmAlt;
        IsSpace = isSpace;
        AtmDensity = atmDensity;
        CloudAltFactor = cloudAltFactor;
        Cloud = cloud;
        RawRainNoise = rawRainNoise;
        NoiseRain = noiseRain;
        Rain = rain;
        RainRule = rainRule;
        Storm = storm;
        Lightning = lightning;
        Sun = sun;
        EffSunStrength = effSunStrength;
        EffSunReach = effSunReach;
        EffSunRadius = effSunRadius;
        SunTintR = sunTintR;
        SunTintG = sunTintG;
        SunTintB = sunTintB;
        RiftLightStrength = riftLightStrength;
        RiftAmbientStrength = riftAmbientStrength;
        RiftLightSpread = riftLightSpread;
        RiftLightR = riftLightR;
        RiftLightG = riftLightG;
        RiftLightB = riftLightB;
        LightningRiftStrength = lightningRiftStrength;
        LightningAmbientStrength = lightningAmbientStrength;
    }
}

public static class SkyRules
{
    public const float CycleDurationSeconds = 1200f;
    public const float DefaultRainThreshold = 0.54f;
    public const float RainTimeRate = 0.0105f;
    public const float DefaultLayer7Rain = 0.50f;
    public const float StormRainStart = 0.75f;
    public const float DefaultCloudBase = 0.48f;
    public const float DefaultRiftDensity = 0.38f;
    public const float DefaultRiftCrack = 0.78f;
    private const float DefaultSunStrength = 0.85f;
    private const float DefaultSunReach = 0.48f;
    private const float DefaultSunRadius = 0.15f;
    private const float DefaultRiftLightStrength = 1.35f;
    private const float DefaultRiftAmbientStrength = 0.14f;
    private const float DefaultLightningRiftStrength = 1.65f;
    private const float DefaultLightningAmbientStrength = 0.16f;

    public static float Clamp(float x, float lo, float hi) => Math.Clamp(x, lo, hi);
    public static float Lerp(float a, float b, float t) => a + (b - a) * t;
    public static float Smoothstep(float e0, float e1, float x)
    {
        float t = Clamp((x - e0) / Math.Max(1e-5f, e1 - e0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    public static float WrapPositive(float value, float period)
    {
        float t = value % period;
        return t < 0f ? t + period : t;
    }

    public static float WrapCycle(float seconds) => WrapPositive(seconds, CycleDurationSeconds);

    public static float WrapDelta(float target, float current, float period)
    {
        float d = (target - current) % period;
        if (d > period * 0.5f) d -= period;
        else if (d < -period * 0.5f) d += period;
        return d;
    }

    private static float Hash1D(int i, int seed = 0)
    {
        unchecked
        {
            uint x = ((uint)i ^ ((uint)seed * 2654435761u)) * 374761393u;
            x = (x ^ (x >> 13)) * 1274126177u;
            x ^= x >> 16;
            return ((x & 0x7fffffffu) / (float)0x7fffffffu) * 2f - 1f;
        }
    }

    private static float Fade(float t) => t * t * t * (t * (t * 6f - 15f) + 10f);

    public static float Perlin1D(float x, int seed = 0)
    {
        int i0 = (int)Math.Floor(x);
        float f = x - i0;
        float g0 = Hash1D(i0, seed);
        float g1 = Hash1D(i0 + 1, seed);
        float d0 = g0 * f;
        float d1 = g1 * (f - 1f);
        return d0 + (d1 - d0) * Fade(f);
    }

    public static float WeatherNoise(float rainTime, int weatherSeed = 0)
    {
        int octSeed = weatherSeed == 0 ? 0 : unchecked(weatherSeed ^ 0x517cc1b7);
        float n = Perlin1D(rainTime * 0.14f, weatherSeed) * 0.72f + Perlin1D(rainTime * 0.37f + 19.3f, octSeed) * 0.28f;
        return Clamp(n * 1.15f + 0.5f, 0f, 1f);
    }

    internal static float RainFromNoise(float noise, float threshold)
    {
        const float gain = 6.41f;
        return Clamp((noise - threshold) * gain, 0f, 1f);
    }

    internal static float StormFromRain(float rain) =>
        Clamp((rain - StormRainStart) / (1f - StormRainStart), 0f, 1f);

    private static float StormSlotHash(int slot, int salt)
    {
        unchecked
        {
            uint x = ((uint)slot ^ (uint)salt) * 374761393u;
            x = (x ^ (x >> 13)) * 1274126177u;
            x ^= x >> 16;
            return x / 4294967295f;
        }
    }

    private static LightningFlash EvalLightningChannel(
        float storm, float animTime, float slotLen, int salt, float probScale,
        float yMin, float yMax, float rMin, float rMax, float ampScale, float duration, float burstEnv, float timeOffset)
    {
        if (storm <= 0.001f)
            return new LightningFlash(0.5f, 0.5f, rMin, 0f);
        float channelTime = animTime + timeOffset;
        int slot = (int)Math.Floor(channelTime / slotLen);
        float localT = channelTime - slot * slotLen;
        float trigProb = Clamp(storm * probScale * burstEnv, 0f, 0.94f);
        if (StormSlotHash(slot, salt + 11) > trigProb)
            return new LightningFlash(0.5f, 0.5f, rMin, 0f, slot);
        float delay = StormSlotHash(slot, salt + 29) * Math.Max(0.05f, slotLen - duration - 0.12f);
        float eventTime = slot * slotLen + delay - timeOffset;
        float dt = localT - delay;
        bool hasRestrike = StormSlotHash(slot, salt + 47) > 0.32f;
        float reDelay = Lerp(0.068f, 0.135f, StormSlotHash(slot, salt + 61));
        float reAmp = Lerp(0.55f, 0.95f, StormSlotHash(slot, salt + 73));
        float x = Lerp(0.10f, 0.90f, StormSlotHash(slot, salt + 113));
        float y = Lerp(yMin, yMax, StormSlotHash(slot, salt + 127));
        float radius = Lerp(rMin, rMax, StormSlotHash(slot, salt + 139));
        if (dt < 0f || dt > duration)
            return new LightningFlash(x, y, radius, 0f, slot, eventTime, true);

        float rise = Smoothstep(0f, 0.022f, dt);
        float mainPulse = rise * (float)Math.Exp(-dt * (8.5f / (duration / 0.30f)));
        float secPulse = 0f;
        if (hasRestrike && dt > reDelay)
        {
            float rdt = dt - reDelay;
            secPulse = Smoothstep(0f, 0.016f, rdt) * (float)Math.Exp(-rdt * (9.5f / (duration / 0.30f))) * reAmp;
        }
        float micro = 0.86f + 0.14f * (float)Math.Sin(dt * 95f + StormSlotHash(slot, salt + 89) * 6.28f);
        float env = Math.Min(1.25f, Math.Max(mainPulse, secPulse) * micro);
        float energy = Lerp(0.55f, 1f, StormSlotHash(slot, salt + 101)) * (0.45f + 0.55f * storm);
        return new LightningFlash(x, y, radius, env * energy * ampScale, slot, eventTime, true);
    }

    internal static LightningState EvaluateLightning(float storm, float animTime, float rainTime, int weatherSeed = 0, float belowStorm = 0f, float aboveSea = 0f, float seaHorizonY = 0.44f, float caveFlashRetention = 1f)
    {
        if (Math.Max(storm, belowStorm * aboveSea) <= 0.001f)
        {
            return new LightningState(
                new LightningFlash(0.28f, 0.24f, 0.18f, 0f),
                new LightningFlash(0.76f, 0.28f, 0.16f, 0f),
                new LightningFlash(0.52f, 0.64f, 0.36f, 0f),
                0f);
        }
        int burstSeed = weatherSeed == 0 ? 0 : unchecked(weatherSeed ^ 0x2c9277b5);
        int saltMix = weatherSeed == 0 ? 0 : unchecked((int)((uint)weatherSeed * 0x45d9f3bu));
        float burstEnv = Clamp(0.62f + 0.55f * Perlin1D(animTime * 0.12f + rainTime * 0.35f + 7.3f, burstSeed), 0.20f, 1.15f);
        bool sea = aboveSea > 0.35f;
        float farStorm = sea ? Math.Max(storm, belowStorm * aboveSea) : storm;
        float yMin = sea ? 0.025f : 0.14f;
        float yMax = sea ? Math.Max(0.075f, seaHorizonY * 0.80f) : 0.42f;
        float yMaxB = sea ? Math.Max(0.085f, seaHorizonY * 0.86f) : 0.46f;
        float rMin = sea ? 0.10f : 0.14f, rMax = sea ? 0.20f : 0.23f;
        var farA = EvalLightningChannel(farStorm, animTime, 1.55f, 1013 ^ saltMix, 0.76f, yMin, yMax, rMin, rMax, sea ? 1.15f : 0.85f, 0.28f, burstEnv, 0f);
        var farB = EvalLightningChannel(farStorm, animTime, 2.25f, 2081 ^ saltMix, 0.62f, yMin, yMaxB, rMin * 0.92f, rMax * 0.92f, sea ? 1.05f : 0.75f, 0.26f, burstEnv, 0.73f);
        var near = EvalLightningChannel(storm, animTime, 3.20f, 4099 ^ saltMix, 0.54f, 0.42f, 0.84f, 0.30f, 0.44f, 1.45f, 0.38f, burstEnv, 0.31f);
        float caveFlash = Clamp(near.Intensity * 0.82f + (farA.Intensity + farB.Intensity) * 0.12f, 0f, 1.65f) * caveFlashRetention;
        return new LightningState(farA, farB, near, caveFlash);
    }

    internal static SunState EvaluateSun(float cycleSeconds)
    {
        float t = WrapCycle(cycleSeconds);
        string phase;
        float sunX, sunY, dayFactor;
        if (t < 90f)
        {
            phase = "sunrise";
            float u = t / 90f;
            sunX = Lerp(0.26f, 0.30f, u);
            sunY = Lerp(-0.04f, 0.17f, Smoothstep(0f, 1f, u));
            dayFactor = Smoothstep(-0.04f, 0.14f, sunY);
        }
        else if (t < 690f)
        {
            phase = "day";
            float u = (t - 90f) / 600f;
            sunX = Lerp(0.30f, 0.70f, u);
            float arc = (float)Math.Sin(u * Math.PI);
            sunY = 0.17f + 0.61f * (float)Math.Pow(Math.Max(0f, arc), 0.85);
            dayFactor = 1f;
        }
        else if (t < 780f)
        {
            phase = "sunset";
            float u = (t - 690f) / 90f;
            sunX = Lerp(0.70f, 0.74f, u);
            sunY = Lerp(0.17f, -0.04f, Smoothstep(0f, 1f, u));
            dayFactor = Smoothstep(-0.04f, 0.14f, sunY);
        }
        else
        {
            phase = "night";
            float u = (t - 780f) / 420f;
            sunX = Lerp(0.74f, 0.26f, u);
            sunY = -0.04f - 0.26f * (float)Math.Sin(u * Math.PI);
            dayFactor = 0f;
        }
        return new SunState(t, phase, sunX, sunY, dayFactor);
    }

    internal static SkyEnvironment Evaluate(
        int biomeDepth,
        float layerHeight,
        float cycleSeconds,
        float rainTime,
        float animTime = 0f,
        int weatherSeed = 0,
        float? rainNoiseOverride = null, bool peak = false, bool rainy = false)
    {
        int layer = peak ? 11 : Math.Max(1, Math.Min(11, biomeDepth + 1));
        float h = Clamp(layerHeight, 0f, 1f);

        float atmAlt;
        if (peak) atmAlt = 1f;
        else if (layer <= 9) atmAlt = ((layer - 1) + h) / 9f;
        else if (layer == 10) atmAlt = 1f;
        else atmAlt = h / 9f;

        bool isSpace = peak || layer == 10;
        float atmDensity = isSpace ? 0f : (1f - Smoothstep(0.84f, 1f, atmAlt));
        SunState sun = EvaluateSun(cycleSeconds);
        var cloud = new CloudState(layer, h, atmAlt, sun.SunY, 0f, peak);
        float cloudAltFactor = isSpace ? 0f : (1f - Smoothstep(5.4f, 6.4f, cloud.CamKm));

        float rawNoise = rainNoiseOverride.HasValue
            ? Clamp(rainNoiseOverride.Value, 0f, 1f)
            : WeatherNoise(rainTime, weatherSeed);
        float noiseRain = RainFromNoise(rawNoise, DefaultRainThreshold);
        float rain;
        string rainRule;
        if (layer == 7 || rainy)
        {
            rain = Math.Max(DefaultLayer7Rain, noiseRain);
            rainRule = layer == 7 ? "rain7" : "rainForced";
        }
        else if (layer <= 5)
        {
            rain = noiseRain;
            rainRule = "rainNormal";
        }
        else if (layer == 6)
        {
            rain = 0f;
            rainRule = "rain6";
        }
        else if (layer == 8)
        {
            rain = noiseRain * (1f - h);
            rainRule = "rain8";
        }
        else if (layer == 9 || layer == 10)
        {
            rain = 0f;
            rainRule = layer == 10 ? "rain10" : "rain9";
        }
        else
        {
            rain = 0f;
            rainRule = "rain11";
        }
        float storm = StormFromRain(rain) * Smoothstep(0.08f, 0.40f, cloudAltFactor);
        cloud = new CloudState(layer, h, atmAlt, sun.SunY, StormFromRain(noiseRain), peak);
        LightningState lightning = peak ? default : EvaluateLightning(storm, animTime, rainTime, weatherSeed, cloud.BelowStorm, cloud.SeaFactor, cloud.HorizonY, 1f - Smoothstep(5.4f, 6f, cloud.CamKm));



        float altGlowScale = isSpace ? 0f : (float)Math.Pow(atmDensity, 0.85) * (1f - 0.55f * Smoothstep(0.35f, 0.92f, atmAlt));
        float rainGlowAtten = (1f - 0.72f * rain) * (1f - 0.85f * storm);
        float sunElevFade = Smoothstep(-0.045f, 0.06f, sun.SunY);
        float effStrength = DefaultSunStrength * altGlowScale * rainGlowAtten * sunElevFade;
        float effReach = DefaultSunReach * Lerp(0.28f, 1f, (float)Math.Pow(atmDensity, 0.65));
        float effRadius = DefaultSunRadius * Lerp(0.30f, 1f, (float)Math.Pow(atmDensity, 0.60));

        float sunsetTintMix = Smoothstep(-0.04f, 0.04f, sun.SunY) * (1f - Smoothstep(0.08f, 0.28f, sun.SunY));
        float tintR = 1f;
        float tintG = Lerp(0.95f, 0.56f, sunsetTintMix);
        float tintB = Lerp(0.84f, 0.26f, sunsetTintMix);

        float sunRiseRamp = Smoothstep(-0.04f, 0.17f, sun.SunY);
        float sunNoonLift = 0.58f + 0.42f * Smoothstep(0.14f, 0.65f, sun.SunY);
        float sunLit = sunRiseRamp * sunNoonLift;
        float rainLightAtten = (1f - 0.62f * rain) * (1f - 0.45f * storm);
        float spaceSolarBoost = Lerp(1.18f, 1f, atmDensity);
        float riftLightStrength = DefaultRiftLightStrength * sunLit * rainLightAtten * spaceSolarBoost;
        float riftAmbientStrength = DefaultRiftAmbientStrength * sunLit * rainLightAtten * atmDensity;
        float riftLightSpread = Lerp(0.68f, 1f, atmDensity);

        float warmMix = sunsetTintMix * (0.25f + 0.75f * atmDensity);
        float baseR = Lerp(1.00f, 0.90f, atmDensity);
        float baseG = Lerp(0.99f, 0.95f, atmDensity);
        float baseB = Lerp(0.96f, 1.00f, atmDensity);
        float riftLightR = Lerp(baseR, 1.00f, warmMix);
        float riftLightG = Lerp(baseG, 0.58f, warmMix);
        float riftLightB = Lerp(baseB, 0.30f, warmMix);
        float rainCool = Clamp(rain * 0.72f + storm * 0.28f, 0f, 1f);
        riftLightR = Lerp(riftLightR, 0.56f, rainCool);
        riftLightG = Lerp(riftLightG, 0.66f, rainCool);
        riftLightB = Lerp(riftLightB, 0.84f, rainCool);

        float lightningRiftStrength = DefaultLightningRiftStrength * lightning.CaveFlash;
        float lightningAmbientStrength = DefaultLightningAmbientStrength * lightning.CaveFlash * atmDensity;

        return new SkyEnvironment(
            layer, h, atmAlt, isSpace, atmDensity, cloudAltFactor,
            cloud, rawNoise, noiseRain, rain, rainRule,
            storm, lightning,
            sun,
            effStrength, effReach, effRadius,
            tintR, tintG, tintB,
            riftLightStrength, riftAmbientStrength, riftLightSpread,
            riftLightR, riftLightG, riftLightB,
            lightningRiftStrength, lightningAmbientStrength);
    }

    public static string FormatMMSS(float cycleSeconds)
    {
        int total = (int)Math.Floor(WrapCycle(cycleSeconds));
        int m = total / 60;
        int s = total % 60;
        return $"{m:00}:{s:00}";
    }

    public static bool TryParseSkyTime(string token, out float seconds)
    {
        seconds = 0f;
        if (string.IsNullOrWhiteSpace(token)) return false;
        string lower = token.Trim().ToLowerInvariant();
        switch (lower)
        {
            case "sunrise":
            case "dawn":
            case "日出":
                seconds = 45f;
                return true;
            case "day":
            case "morning":
            case "白天":
                seconds = 180f;
                return true;
            case "noon":
            case "midday":
            case "正午":
                seconds = 390f;
                return true;
            case "sunset":
            case "dusk":
            case "日落":
                seconds = 735f;
                return true;
            case "night":
            case "midnight":
            case "夜晚":
                seconds = 980f;
                return true;
            case "reset":
                seconds = 180f;
                return true;
        }
        int colon = lower.IndexOf(':');
        if (colon > 0 && colon < lower.Length - 1)
        {
            if (int.TryParse(lower.Substring(0, colon), NumberStyles.Integer, CultureInfo.InvariantCulture, out int mm) &&
                float.TryParse(lower.Substring(colon + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out float ss) &&
                mm >= 0 && ss >= 0f && ss < 60f)
            {
                seconds = WrapCycle(mm * 60f + ss);
                return true;
            }
            return false;
        }
        if (float.TryParse(lower, NumberStyles.Float, CultureInfo.InvariantCulture, out float raw) && !float.IsNaN(raw) && !float.IsInfinity(raw))
        {
            seconds = WrapCycle(raw);
            return true;
        }
        return false;
    }

    public static bool TryParseRainNoise(string token, out float? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(token)) return false;
        string trimmed = token.Trim();
        if (string.Equals(trimmed, "off", StringComparison.OrdinalIgnoreCase))
        {
            value = null;
            return true;
        }
        if (float.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out float raw) &&
            !float.IsNaN(raw) && !float.IsInfinity(raw) && raw >= 0f && raw <= 1f)
        {
            value = raw;
            return true;
        }
        return false;
    }
}
