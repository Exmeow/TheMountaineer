using System;

namespace TheMountaineer;

internal readonly struct RgbColor
{
    public readonly float R;
    public readonly float G;
    public readonly float B;
    public readonly float A;

    public RgbColor(float r, float g, float b, float a = 1f)
    {
        R = r;
        G = g;
        B = b;
        A = a;
    }

    public static RgbColor Lerp(RgbColor a, RgbColor b, float t)
    {
        float u = Math.Clamp(t, 0f, 1f);
        return new RgbColor(
            a.R + (b.R - a.R) * u,
            a.G + (b.G - a.G) * u,
            a.B + (b.B - a.B) * u,
            a.A + (b.A - a.A) * u);
    }
}

internal readonly struct Vec4
{
    public readonly float X;
    public readonly float Y;
    public readonly float Z;
    public readonly float W;

    public Vec4(float x, float y, float z, float w)
    {
        X = x;
        Y = y;
        Z = z;
        W = w;
    }
}

internal readonly struct BloomTuning
{
    public readonly float Threshold;
    public readonly float Intensity;
    public readonly float Scatter;
    public readonly float Clamp;
    public readonly RgbColor Tint;
    public readonly float DirtIntensity;

    public BloomTuning(float threshold, float intensity, float scatter, float clamp, RgbColor tint, float dirtIntensity)
    {
        Threshold = threshold;
        Intensity = intensity;
        Scatter = scatter;
        Clamp = clamp;
        Tint = tint;
        DirtIntensity = dirtIntensity;
    }
}

internal readonly struct ColorAdjustmentsTuning
{
    public readonly float PostExposure;
    public readonly float Contrast;
    public readonly RgbColor ColorFilter;
    public readonly float HueShift;
    public readonly float Saturation;

    public ColorAdjustmentsTuning(float postExposure, float contrast, RgbColor colorFilter, float hueShift, float saturation)
    {
        PostExposure = postExposure;
        Contrast = contrast;
        ColorFilter = colorFilter;
        HueShift = hueShift;
        Saturation = saturation;
    }
}

internal readonly struct WhiteBalanceTuning
{
    public readonly float Temperature;
    public readonly float Tint;

    public WhiteBalanceTuning(float temperature, float tint)
    {
        Temperature = temperature;
        Tint = tint;
    }
}

internal readonly struct ShadowsMidtonesHighlightsTuning
{
    public readonly Vec4 Shadows;
    public readonly Vec4 Midtones;
    public readonly Vec4 Highlights;

    public ShadowsMidtonesHighlightsTuning(Vec4 shadows, Vec4 midtones, Vec4 highlights)
    {
        Shadows = shadows;
        Midtones = midtones;
        Highlights = highlights;
    }
}

internal static class PostProcessRules
{
    private const float UnquantizedPosterizeStepCount = 65536f;
    private const float ZeroSharpenStamina = 1.08f;
    private const float FatigueSharpenScale = 0.35f;
    private const float NightVisionScale = 0.30f;
    private const float NightVisionMax = 0.08f;
    private const float BloomThresholdMin = 1.05f;
    private const float BloomIntensityScale = 0.045f;
    private const float BloomIntensityMin = 0.25f;
    private const float BloomIntensityMax = 0.50f;
    private const float BloomScatterMax = 0.45f;
    private const float BloomClampMin = 2.0f;
    private const float BloomTintMix = 0.55f;
    private const float ExposureNegativeScale = 0.45f;
    private const float ExposureMin = -0.12f;
    private const float ContrastScale = 0.45f;
    private const float ColorFilterMix = 0.45f;
    private const float HueShiftScale = 0.35f;
    private const float SaturationScale = 0.55f;
    private const float SaturationMin = -8f;
    private const float SaturationMax = 12f;
    private const float WhiteBalanceTempScale = 0.45f;
    private const float WhiteBalanceTintScale = 0.38f;
    private const float SmhColorMix = 0.50f;
    private const float SmhHighlightColorMix = 0.35f;
    private const float SmhShadowLiftScale = 0.22f;
    private const float SmhShadowLiftMin = -0.06f;
    private const float SmhShadowLiftMax = 0.09f;
    private const float SmhMidtoneScale = 0.30f;
    private const float SmhMidtoneLimit = 0.06f;
    private const float SmhHighlightScale = 0.25f;
    private const float SmhHighlightMin = -0.05f;
    private const float FilmGrainScale = 0.20f;
    private const float FilmGrainMax = 0.25f;
    private const float ChromaticAberrationScale = 0.20f;
    private const float ChromaticAberrationMax = 0.06f;
    private const float VignetteIntensityScale = 0.45f;
    private const float VignetteIntensityMax = 0.16f;
    private const float VignetteColorMix = 0.50f;

    internal static float UnquantizedPosterizeSteps => UnquantizedPosterizeStepCount;

    internal static readonly RgbColor White = new(1f, 1f, 1f, 1f);
    internal static readonly RgbColor Black = new(0f, 0f, 0f, 1f);


    internal static float AdjustStaminaForSharpen(float vanillaStamina)
    {
        float fatigue = Math.Max(0f, 1f - vanillaStamina);
        return ZeroSharpenStamina - fatigue * FatigueSharpenScale;
    }

    internal static float AdjustNightVision(float vanillaNightVis) =>
        Math.Clamp(vanillaNightVis * NightVisionScale, 0f, NightVisionMax);

    internal static BloomTuning TuneBloom(float threshold, float intensity, float scatter, float clamp, RgbColor tint)
    {
        float newThreshold = Math.Max(threshold, BloomThresholdMin);
        float newIntensity = intensity <= 0f
            ? 0f
            : Math.Clamp(intensity * BloomIntensityScale, BloomIntensityMin, BloomIntensityMax);
        float newScatter = Math.Min(scatter, BloomScatterMax);
        float newClamp = Math.Max(clamp, BloomClampMin);
        RgbColor newTint = RgbColor.Lerp(White, tint, BloomTintMix);
        return new BloomTuning(newThreshold, newIntensity, newScatter, newClamp, new RgbColor(newTint.R, newTint.G, newTint.B, 1f), 0f);
    }

    internal static ColorAdjustmentsTuning TuneColorAdjustments(
        float postExposure,
        float contrast,
        RgbColor colorFilter,
        float hueShift,
        float saturation)
    {
        float newExposure = postExposure >= 0f
            ? 0f
            : Math.Clamp(postExposure * ExposureNegativeScale, ExposureMin, 0f);
        float newContrast = contrast * ContrastScale;
        RgbColor newFilter = RgbColor.Lerp(White, colorFilter, ColorFilterMix);
        float newHue = hueShift * HueShiftScale;
        float newSat = Math.Clamp(saturation * SaturationScale, SaturationMin, SaturationMax);
        return new ColorAdjustmentsTuning(
            newExposure,
            newContrast,
            new RgbColor(newFilter.R, newFilter.G, newFilter.B, 1f),
            newHue,
            newSat);
    }

    internal static WhiteBalanceTuning TuneWhiteBalance(float temperature, float tint) =>
        new(temperature * WhiteBalanceTempScale, tint * WhiteBalanceTintScale);

    internal static ShadowsMidtonesHighlightsTuning TuneShadowsMidtonesHighlights(
        Vec4 shadows,
        Vec4 midtones,
        Vec4 highlights)
    {
        Vec4 s = LerpSmhColor(shadows, SmhColorMix, Math.Clamp(shadows.W * SmhShadowLiftScale, SmhShadowLiftMin, SmhShadowLiftMax));
        Vec4 m = LerpSmhColor(midtones, SmhColorMix, Math.Clamp(midtones.W * SmhMidtoneScale, -SmhMidtoneLimit, SmhMidtoneLimit));
        Vec4 h = LerpSmhColor(highlights, SmhHighlightColorMix, Math.Clamp(highlights.W * SmhHighlightScale, SmhHighlightMin, 0f));
        return new ShadowsMidtonesHighlightsTuning(s, m, h);
    }

    internal static float TuneFilmGrain(float vanillaIntensity) =>
        Math.Clamp(vanillaIntensity * FilmGrainScale, 0f, FilmGrainMax);

    internal static float TuneChromaticAberration(float vanillaIntensity) =>
        Math.Clamp(vanillaIntensity * ChromaticAberrationScale, 0f, ChromaticAberrationMax);

    internal static float TuneVignetteIntensity(float vanillaIntensity) =>
        Math.Clamp(vanillaIntensity * VignetteIntensityScale, 0f, VignetteIntensityMax);

    internal static RgbColor TuneVignetteColor(RgbColor vanillaColor)
    {
        RgbColor muted = RgbColor.Lerp(Black, vanillaColor, VignetteColorMix);
        return new RgbColor(muted.R, muted.G, muted.B, 1f);
    }

    private static Vec4 LerpSmhColor(Vec4 vanilla, float colorMix, float w) =>
        new(
            1f + (vanilla.X - 1f) * colorMix,
            1f + (vanilla.Y - 1f) * colorMix,
            1f + (vanilla.Z - 1f) * colorMix,
            w);
}
