using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static TheMountaineer.DslVisual;

namespace TheMountaineer;

internal sealed class DslIntrusionEffect
{
    internal static string TargetText => StoryText.Get("module");
    internal const float SyncDropAt = 0.35f;
    internal const float LockAt = 0.40f;
    internal const float FlashPeakEnd = 0.48f;
    internal const float Duration = 0.65f;

    internal static readonly Color32 SteadyLabelColor = new(92, 245, 255, 255);
    private static readonly Color32 DimSyncLabel = new(38, 122, 138, 255);
    private static readonly Color32 HotWhiteCyan = new(235, 255, 255, 255);

    private static readonly Color32 DimSyncFaceTint = new(142, 206, 218, 255);
    private static readonly Color32 ScanCoreColor = new(210, 255, 255, 235);
    private static readonly Color32 ScanTrailColor = new(64, 235, 255, 78);
    private static readonly Color32 TearStripColor = new(165, 252, 255, 185);
    private static readonly Color32 LockGlassColor = new(185, 255, 255, 255);
    private static readonly Color32 LockFlareColor = new(245, 255, 255, 255);

    private const string GlyphPool = "0123456789ABCDEFHLMNRSTX#/%-|:";
    private const float LeftInset = PixelStep * 4f;
    private const float RightInset = PixelStep * 4f;
    private const float TopInset = 0f;
    private const float BottomInset = PixelStep * 4f;
    private const float TickHz = 24f;

    private readonly RectTransform module;
    private readonly Image face;
    private readonly TextMeshProUGUI label;
    private readonly Sprite vanillaFace;
    private readonly Sprite cyanFace;
    private readonly Color baseFaceColor;
    private readonly Color32 vanillaLabelColor;
    private readonly Vector3 basePosition;
    private readonly float glassWidth;
    private readonly float glassHeight;

    private GameObject? overlayRoot;
    private RectTransform? scanCoreRect;
    private Image? scanCoreImage;
    private RectTransform? scanTrailRect;
    private Image? scanTrailImage;
    private RectTransform? tearRect;
    private Image? tearImage;
    private Image? lockGlassImage;
    private RectTransform? lockFlareRect;
    private Image? lockFlareImage;

    private int lastTick = -1;
    private bool finished;

    private DslIntrusionEffect(
        RectTransform module,
        Image face,
        TextMeshProUGUI label,
        Sprite vanillaFace,
        Sprite cyanFace,
        Color baseFaceColor,
        Color vanillaLabelColor,
        Vector3 basePosition)
    {
        this.module = module;
        this.face = face;
        this.label = label;
        this.vanillaFace = vanillaFace;
        this.cyanFace = cyanFace;
        this.baseFaceColor = baseFaceColor;
        this.vanillaLabelColor = vanillaLabelColor;
        this.basePosition = basePosition;
        glassWidth = module.rect.width - LeftInset - RightInset;
        glassHeight = module.rect.height - TopInset - BottomInset;
        CreateOverlays();
        Update(0f);
    }

    internal static DslIntrusionEffect Start(
        RectTransform module,
        Image face,
        TextMeshProUGUI label,
        Sprite vanillaFace,
        Sprite cyanFace,
        Color baseFaceColor,
        Color vanillaLabelColor,
        Vector3 basePosition) =>
        new(module, face, label, vanillaFace, cyanFace, baseFaceColor, vanillaLabelColor, basePosition);

    internal bool IsFinished => finished;

    internal bool Update(float age)
    {
        if (finished) return false;
        if (!module || !face || !label)
        {
            Finish();
            return false;
        }

        if (age >= Duration)
        {
            Finish();
            return false;
        }

        float clampedAge = Mathf.Max(0f, age);
        if (clampedAge < SyncDropAt)
        {
            UpdateInjection(clampedAge);
        }
        else if (clampedAge < LockAt)
        {
            UpdateSyncDrop();
        }
        else
        {
            UpdateLockAndSettle(clampedAge);
        }

        return true;
    }

    internal void Finish()
    {
        if (finished) return;
        finished = true;

        if (overlayRoot)
        {
            Object.Destroy(overlayRoot);
            overlayRoot = null;
        }

        if (module) module.localPosition = basePosition;
        if (face)
        {
            face.overrideSprite = cyanFace;
            face.color = baseFaceColor;
        }
        if (label)
        {
            label.text = TargetText;
            label.color = SteadyLabelColor;
        }
    }

    internal static string DecryptText(float age)
    {
        if (age >= SyncDropAt) return TargetText;

        int tick = Mathf.Max(0, Mathf.FloorToInt(age * TickHz));
        float progress = Mathf.Clamp01((age - 0.03f) / (SyncDropAt - 0.04f));
        int lockedCount = Mathf.Clamp(Mathf.FloorToInt(progress * (TargetText.Length + 1)), 0, TargetText.Length);

        var chars = new char[TargetText.Length];
        for (int i = 0; i < TargetText.Length; ++i)
        {
            if (i < lockedCount)
            {
                chars[i] = TargetText[i];
                continue;
            }

            uint h = Hash((uint)(tick * 31 + i * 17 + 7));
            if (TargetText[i] == '-')
                chars[i] = (h & 3u) == 0u ? '/' : '-';
            else
                chars[i] = GlyphPool[(int)(h % (uint)GlyphPool.Length)];
        }

        return new string(chars);
    }

    private void UpdateInjection(float age)
    {
        float t = Mathf.Clamp01(age / SyncDropAt);
        int tick = Mathf.FloorToInt(age * TickHz);
        uint h = Hash((uint)(tick + 1));

        if (tick != lastTick)
        {
            lastTick = tick;
            float burst = age >= 0.04f && age <= 0.34f ? 1f : 0.4f;
            int dxPixels = ((int)(h & 7u) - 3);
            if (Mathf.Abs(dxPixels) > 2) dxPixels = dxPixels > 0 ? 2 : -2;
            if (burst < 0.5f) dxPixels = Mathf.Clamp(dxPixels, -1, 1);
            int dyPixels = ((h >> 4) & 7u) == 0u ? (((h >> 7) & 1u) == 0u ? 1 : -1) : 0;
            module.localPosition = basePosition + new Vector3(dxPixels * PixelStep, dyPixels * PixelStep, 0f);

            label.text = DecryptText(age);

            bool useCyanFace = t >= 0.65f || (t >= 0.25f && ((h >> 9) & 3u) != 0u) || ((h >> 11) & 7u) == 0u;
            face.overrideSprite = useCyanFace ? cyanFace : vanillaFace;
            face.color = ((h >> 14) & 7u) == 0u ? Color.Lerp(baseFaceColor, HotWhiteCyan, 0.25f) : baseFaceColor;

            Color32 labelTint = t < 0.22f
                ? (((h >> 17) & 1u) == 0u ? vanillaLabelColor : SteadyLabelColor)
                : (((h >> 17) & 3u) == 0u ? HotWhiteCyan : SteadyLabelColor);
            label.color = labelTint;

            bool showTear = age >= 0.05f && ((h >> 20) & 3u) != 0u;
            if (tearImage && tearRect)
            {
                tearImage!.enabled = showTear;
                if (showTear)
                {
                    float tearNorm = ((h >> 22) & 15u) / 15f;
                    float tearY = SnapPixel(Mathf.Lerp(-glassHeight * 0.42f, glassHeight * 0.42f, tearNorm));
                    float tearH = ((h >> 26) & 1u) == 0u ? PixelStep : PixelStep * 2f;
                    tearRect!.anchoredPosition = new Vector2(0f, tearY);
                    tearRect.sizeDelta = new Vector2(glassWidth, tearH);
                    tearImage.color = TearStripColor;
                }
            }
        }

        float steppedT = Mathf.Clamp01(t + Mathf.Sin(t * Mathf.PI * 5f) * 0.025f);
        float scanY = SnapPixel(Mathf.Lerp(glassHeight * 0.5f - PixelStep, -glassHeight * 0.5f + PixelStep, steppedT));
        if (scanCoreImage && scanCoreRect)
        {
            scanCoreImage!.enabled = true;
            scanCoreRect!.anchoredPosition = new Vector2(0f, scanY);
            scanCoreRect.sizeDelta = new Vector2(glassWidth, PixelStep * 2f);
            scanCoreImage.color = ScanCoreColor;
        }
        if (scanTrailImage && scanTrailRect)
        {
            scanTrailImage!.enabled = true;
            float trailH = PixelStep * 4f;
            scanTrailRect!.anchoredPosition = new Vector2(0f, Mathf.Min(glassHeight * 0.5f - trailH * 0.5f, scanY + trailH * 0.5f + PixelStep));
            scanTrailRect.sizeDelta = new Vector2(glassWidth, trailH);
            scanTrailImage.color = ScanTrailColor;
        }
        SetLockOverlays(false, 0f, 0f);
    }

    private void UpdateSyncDrop()
    {
        module.localPosition = basePosition;
        face.overrideSprite = cyanFace;
        face.color = MultiplyColor(baseFaceColor, DimSyncFaceTint);
        label.text = TargetText;
        label.color = DimSyncLabel;

        if (scanCoreImage) scanCoreImage!.enabled = false;
        if (scanTrailImage) scanTrailImage!.enabled = false;
        if (tearImage) tearImage!.enabled = false;
        SetLockOverlays(false, 0f, 0f);
    }

    private void UpdateLockAndSettle(float age)
    {
        module.localPosition = basePosition;
        face.overrideSprite = cyanFace;
        label.text = TargetText;

        if (scanCoreImage) scanCoreImage!.enabled = false;
        if (scanTrailImage) scanTrailImage!.enabled = false;
        if (tearImage) tearImage!.enabled = false;

        if (age < FlashPeakEnd)
        {
            float p = Mathf.Clamp01((age - LockAt) / (FlashPeakEnd - LockAt));
            float flash = 1f - p * p;
            face.color = baseFaceColor;
            label.color = Color32.Lerp(SteadyLabelColor, HotWhiteCyan, flash);
            SetLockOverlays(true, 0.58f * flash, 0.95f * flash);
        }
        else
        {
            float s = Mathf.Clamp01((age - FlashPeakEnd) / (Duration - FlashPeakEnd));
            float glow = (1f - s) * (1f - s);
            face.color = baseFaceColor;
            label.color = Color32.Lerp(SteadyLabelColor, HotWhiteCyan, 0.18f * glow);
            SetLockOverlays(glow > 0.01f, 0.14f * glow, 0f);
        }
    }

    private void SetLockOverlays(bool active, float glassAlpha, float flareAlpha)
    {
        if (lockGlassImage)
        {
            lockGlassImage!.enabled = active && glassAlpha > 0.005f;
            if (lockGlassImage.enabled)
            {
                Color c = LockGlassColor;
                c.a = glassAlpha;
                lockGlassImage.color = c;
            }
        }
        if (lockFlareImage && lockFlareRect)
        {
            lockFlareImage!.enabled = active && flareAlpha > 0.005f;
            if (lockFlareImage.enabled)
            {
                float h = Mathf.Max(PixelStep, SnapPixel(glassHeight * 0.45f * flareAlpha));
                lockFlareRect!.anchoredPosition = Vector2.zero;
                lockFlareRect.sizeDelta = new Vector2(glassWidth, h);
                Color c = LockFlareColor;
                c.a = flareAlpha;
                lockFlareImage.color = c;
            }
        }
    }

    private void CreateOverlays()
    {
        overlayRoot = new GameObject("DSL-H-SYST Intrusion", typeof(RectTransform), typeof(RectMask2D));
        var rootRect = (RectTransform)overlayRoot.transform;
        rootRect.SetParent(module, false);
        rootRect.anchorMin = new Vector2(0.5f, 0.5f);
        rootRect.anchorMax = new Vector2(0.5f, 0.5f);
        rootRect.pivot = new Vector2(0.5f, 0.5f);
        rootRect.anchoredPosition = new Vector2((LeftInset - RightInset) * 0.5f, (BottomInset - TopInset) * 0.5f);
        rootRect.sizeDelta = new Vector2(glassWidth, glassHeight);

        lockGlassImage = CreateStrip(rootRect, "LockGlass", new Vector2(glassWidth, glassHeight), out _);
        scanTrailImage = CreateStrip(rootRect, "ScanTrail", new Vector2(glassWidth, PixelStep * 4f), out scanTrailRect);
        scanCoreImage = CreateStrip(rootRect, "ScanCore", new Vector2(glassWidth, PixelStep * 2f), out scanCoreRect);
        tearImage = CreateStrip(rootRect, "TearStrip", new Vector2(glassWidth, PixelStep), out tearRect);
        lockFlareImage = CreateStrip(rootRect, "LockFlare", new Vector2(glassWidth, PixelStep * 3f), out lockFlareRect);
    }
}
