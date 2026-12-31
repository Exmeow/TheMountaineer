using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static TheMountaineer.DslVisual;

namespace TheMountaineer;

internal sealed class DslProtocolDestroyEffect
{
    internal const float BuildUpStart = 0.90f;
    internal const float OverloadRampAt = 3.15f;
    internal const float CriticalPeakAt = 4.80f;
    internal const float BreakAt = 5.10f;
    internal const float UnlockAt = 6.60f;
    internal const float Duration = 9.60f;

    private const float LeftInset = PixelStep * 4f;
    private const float RightInset = PixelStep * 4f;
    private const float TopInset = 0f;
    private const float BottomInset = PixelStep * 4f;
    private const float TickHz = 24f;
    private const string GlyphPool = "0123456789ABCDEFHLMNRSTX#/%-|:";
    private const string BlackoutObjectName = "DSL_MSN_Blackout";

    private static readonly Color32 OverloadGreen = new(92, 245, 138, 255);
    private static readonly Color32 OverloadCyan = new(110, 248, 232, 255);
    private static readonly Color32 HotBurstWhite = new(244, 255, 250, 255);
    private static readonly Color32 ScanCoreColor = new(220, 255, 240, 245);
    private static readonly Color32 ScanTrailColor = new(74, 238, 172, 105);
    private static readonly Color32 TearStripColor = new(182, 255, 224, 215);
    private static readonly Color32 TearDarkColor = new(6, 18, 16, 210);

    private static Sprite? deadGlassSprite;
    private static Texture2D? scanlineTexture;

    private readonly RectTransform timerRect;
    private readonly Image? timerFace;
    private readonly TextMeshProUGUI? topText;
    private readonly TextMeshProUGUI? bottomText;
    private readonly TextMeshProUGUI? dslBarText;
    private readonly Vector3 basePosition;
    private readonly Color baseFaceColor;
    private readonly Color baseTopColor;
    private readonly Color baseBottomColor;
    private readonly string origTopText;
    private readonly string origBottomText;
    private readonly float glassWidth;
    private readonly float glassHeight;
    private readonly Action? onBreak;
    private readonly Action? onUnlock;

    private GameObject? overlayRoot;
    private Image? glassTintImage;
    private RawImage? rasterImage;
    private RectTransform? scanCoreRect;
    private Image? scanCoreImage;
    private RectTransform? scanTrailRect;
    private Image? scanTrailImage;
    private RectTransform? tearARect;
    private Image? tearAImage;
    private RectTransform? tearBRect;
    private Image? tearBImage;
    private RectTransform? tearCRect;
    private Image? tearCImage;
    private Image? burstFlashImage;
    private RectTransform? collapseLineRect;
    private Image? collapseLineImage;
    private RectTransform? collapseGlowRect;
    private Image? collapseGlowImage;

    private bool broken;
    private bool unlocked;
    private bool finished;

    internal bool IsUnlocked => unlocked;
    internal bool IsFinished => finished;

    internal DslProtocolDestroyEffect(
        RectTransform timerRect,
        TextMeshProUGUI? topText,
        TextMeshProUGUI? bottomText,
        TextMeshProUGUI? dslBarText,
        Action? onBreak,
        Action? onUnlock)
    {
        this.timerRect = timerRect;
        timerFace = timerRect.GetComponent<Image>();
        this.topText = topText;
        this.bottomText = bottomText;
        this.dslBarText = dslBarText;
        this.onBreak = onBreak;
        this.onUnlock = onUnlock;

        basePosition = timerRect.localPosition;
        baseFaceColor = timerFace ? timerFace!.color : Color.white;
        baseTopColor = topText ? topText!.color : Color.white;
        baseBottomColor = bottomText ? bottomText!.color : Color.white;
        origTopText = topText && !string.IsNullOrEmpty(topText!.text) ? topText.text : "   (RETURN--BASE)";
        origBottomText = bottomText && !string.IsNullOrEmpty(bottomText!.text) ? bottomText.text : "CARGOACQ-MSN-CARGO";

        glassWidth = Mathf.Max(PixelStep * 4f, timerRect.rect.width - LeftInset - RightInset);
        glassHeight = Mathf.Max(PixelStep * 4f, timerRect.rect.height - TopInset - BottomInset);

        EnsureProceduralAssets();
        CreateOverlays();
        Update(0f);
    }

    internal bool Update(float age)
    {
        if (finished) return false;
        if (!timerRect)
        {
            Finish();
            return false;
        }

        float t = Mathf.Max(0f, age);

        if (!broken && t >= BreakAt)
        {
            broken = true;
            ApplyBlackout(timerRect, topText, bottomText);
            KeepOverlayAboveBlackout();
            onBreak?.Invoke();
        }

        if (!unlocked && t >= UnlockAt)
        {
            unlocked = true;
            onUnlock?.Invoke();
        }

        if (t >= Duration)
        {
            Finish();
            return false;
        }

        if (t < BuildUpStart)
            UpdatePreBeat(t);
        else if (t < BreakAt)
            UpdateBuildUp(t);
        else
            UpdatePostBreak(t);

        return true;
    }

    internal void Finish()
    {
        if (finished) return;
        finished = true;

        if (!broken)
        {
            broken = true;
            if (timerRect) ApplyBlackout(timerRect, topText, bottomText);
            onBreak?.Invoke();
        }
        if (!unlocked)
        {
            unlocked = true;
            onUnlock?.Invoke();
        }

        if (overlayRoot)
        {
            UnityEngine.Object.Destroy(overlayRoot);
            overlayRoot = null;
        }

        if (timerRect)
        {
            timerRect.localPosition = basePosition;
            if (timerFace) timerFace!.color = baseFaceColor;
            ApplyBlackout(timerRect, topText, bottomText);
        }
        if (dslBarText != null) dslBarText.color = OverloadGreen;
    }

    internal static void ApplyBlackout(RectTransform timerRect, TextMeshProUGUI? topText, TextMeshProUGUI? bottomText)
    {
        if (!timerRect) return;
        EnsureProceduralAssets();

        if (topText)
        {
            topText!.text = string.Empty;
            topText.enabled = false;
        }
        if (bottomText)
        {
            bottomText!.text = string.Empty;
            bottomText.enabled = false;
        }

        var existing = timerRect.Find(BlackoutObjectName);
        Image img;
        RectTransform rt;
        if (!existing)
        {
            var go = new GameObject(BlackoutObjectName, typeof(RectTransform), typeof(Image));
            rt = (RectTransform)go.transform;
            rt.SetParent(timerRect, false);
            img = go.GetComponent<Image>();
            img.raycastTarget = false;
        }
        else
        {
            rt = (RectTransform)existing;
            img = existing.GetComponent<Image>() ?? existing.gameObject.AddComponent<Image>();
            existing.gameObject.SetActive(true);
        }

        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(LeftInset, BottomInset);
        rt.offsetMax = new Vector2(-RightInset, -TopInset);
        img.sprite = deadGlassSprite;
        img.type = Image.Type.Simple;
        img.color = Color.white;
    }

    private void KeepOverlayAboveBlackout()
    {
        if (overlayRoot != null) overlayRoot.transform.SetAsLastSibling();
    }

    private void UpdatePreBeat(float t)
    {
        timerRect.localPosition = basePosition;
        HideTransientOverlays();
        if (dslBarText != null)
        {
            float pulse = 0.5f + 0.5f * Mathf.Sin(t * 7f);
            dslBarText.color = Color32.Lerp(OverloadGreen, HotBurstWhite, pulse * 0.25f);
        }
    }

    private void UpdateBuildUp(float t)
    {
        float p = Mathf.Clamp01((t - BuildUpStart) / (BreakAt - BuildUpStart));
        float ramp = p * p;
        float critical = Mathf.Clamp01((t - CriticalPeakAt) / (BreakAt - CriticalPeakAt));
        uint tick = (uint)Mathf.FloorToInt(t * TickHz);
        uint h = Hash(tick * 37u + 13u);

        float jitterChance = Mathf.Lerp(0.16f, 0.90f, ramp);
        if (((h & 255u) / 255f) < jitterChance)
        {
            int maxSteps = critical > 0f ? 2 : 1;
            int dx = (int)(h % (uint)(maxSteps * 2 + 1)) - maxSteps;
            timerRect.localPosition = basePosition + new Vector3(dx * PixelStep, 0f, 0f);
        }
        else
        {
            timerRect.localPosition = basePosition;
        }

        if (dslBarText != null)
        {
            float pulse = 0.5f + 0.5f * Mathf.Sin(t * Mathf.Lerp(8f, 28f, ramp));
            dslBarText.color = Color32.Lerp(OverloadGreen, HotBurstWhite, pulse * (0.25f + 0.60f * ramp));
        }

        float corruptProb = Mathf.Lerp(0.08f, 0.92f, ramp);
        if (topText != null)
        {
            topText.enabled = true;
            topText.text = CorruptString(origTopText, corruptProb, h ^ 0x51u);
            Color32 c = Color32.Lerp(baseTopColor, critical > 0f ? HotBurstWhite : OverloadCyan, ramp * 0.88f);
            if (critical > 0f && ((h >> 11) & 3u) == 0u) c = HotBurstWhite;
            topText.color = c;
        }
        if (bottomText != null)
        {
            bottomText.enabled = true;
            bottomText.text = CorruptString(origBottomText, corruptProb * 0.92f, h ^ 0xA7u);
            bottomText.color = Color32.Lerp(baseBottomColor, OverloadGreen, ramp * 0.85f);
        }

        if (timerFace != null) timerFace.color = baseFaceColor;

        if (glassTintImage != null)
        {
            byte a = (byte)Mathf.RoundToInt(Mathf.Lerp(18f, 138f, ramp) + critical * 65f);
            Color32 tint = Color32.Lerp(OverloadGreen, OverloadCyan, critical * 0.65f);
            glassTintImage.color = new Color32(tint.r, tint.g, tint.b, a);
            glassTintImage.enabled = true;
        }

        if (rasterImage != null)
        {
            rasterImage.enabled = true;
            float scroll = Mathf.Repeat((t - BuildUpStart) * Mathf.Lerp(1.8f, 7.5f, ramp), 1f);
            rasterImage.uvRect = new Rect(0f, scroll, 1f, glassHeight / (PixelStep * 2f));
            rasterImage.color = new Color(0.65f, 1f, 0.92f, Mathf.Lerp(0.14f, 0.52f, ramp));
        }

        float sweepSpeed = Mathf.Lerp(1.2f, 4.8f, ramp);
        float sweepPhase = Mathf.Repeat((t - BuildUpStart) * sweepSpeed, 1f);
        float scanY = SnapPixel(Mathf.Lerp(BottomInset, BottomInset + glassHeight - PixelStep, sweepPhase));
        if (scanCoreRect != null && scanCoreImage != null)
        {
            scanCoreRect.anchoredPosition = new Vector2(LeftInset, scanY);
            scanCoreRect.sizeDelta = new Vector2(glassWidth, PixelStep * (critical > 0f ? 2f : 1f));
            scanCoreImage.color = new Color32(ScanCoreColor.r, ScanCoreColor.g, ScanCoreColor.b,
                (byte)Mathf.RoundToInt(Mathf.Lerp(95f, 245f, ramp)));
            scanCoreImage.enabled = true;
        }
        if (scanTrailRect != null && scanTrailImage != null)
        {
            float trailH = PixelStep * (2f + 3f * ramp);
            float trailY = Mathf.Max(BottomInset, scanY - trailH);
            scanTrailRect.anchoredPosition = new Vector2(LeftInset, trailY);
            scanTrailRect.sizeDelta = new Vector2(glassWidth, Mathf.Max(PixelStep, scanY - trailY));
            scanTrailImage.color = new Color32(ScanTrailColor.r, ScanTrailColor.g, ScanTrailColor.b,
                (byte)Mathf.RoundToInt(Mathf.Lerp(38f, 138f, ramp)));
            scanTrailImage.enabled = true;
        }

        UpdateTearStrip(tearARect, tearAImage, h, ramp > 0.12f && ((h >> 9) & 3u) != 0u, ramp, dark: false);
        UpdateTearStrip(tearBRect, tearBImage, Hash(h ^ 0x9e3779b9u), t >= OverloadRampAt && ((h >> 13) & 1u) == 0u, ramp, dark: false);
        UpdateTearStrip(tearCRect, tearCImage, Hash(h ^ 0x85ebca6bu), t >= OverloadRampAt && ((h >> 15) & 3u) == 0u, ramp, dark: true);

        if (burstFlashImage != null) burstFlashImage.enabled = false;
        if (collapseLineImage != null) collapseLineImage.enabled = false;
        if (collapseGlowImage != null) collapseGlowImage.enabled = false;
    }

    private void UpdatePostBreak(float t)
    {
        float dt = t - BreakAt;
        uint tick = (uint)Mathf.FloorToInt(dt * 30f);
        uint h = Hash(tick * 53u + 7u);

        ApplyBlackout(timerRect, topText, bottomText);
        KeepOverlayAboveBlackout();
        if (timerFace != null) timerFace.color = baseFaceColor;

        if (dt < 0.28f)
        {
            float fade = 1f - dt / 0.28f;
            int recoilSteps = dt < 0.10f ? 2 : 1;
            int dx = ((h & 1u) == 0u ? recoilSteps : -recoilSteps);
            timerRect.localPosition = basePosition + new Vector3(dx * PixelStep * (fade > 0.35f ? 1f : 0f), 0f, 0f);

            if (burstFlashImage != null)
            {
                burstFlashImage.enabled = true;
                byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(fade * 1.25f) * 255f);
                var burst = Color32.Lerp(OverloadCyan, HotBurstWhite, fade);
                burst.a = a;
                burstFlashImage.color = burst;
            }
            UpdateTearStrip(tearARect, tearAImage, h, true, fade, dark: false);
            UpdateTearStrip(tearBRect, tearBImage, Hash(h ^ 0x7f4a7c15u), true, fade, dark: true);
            if (tearCImage != null) tearCImage.enabled = false;
        }
        else
        {
            timerRect.localPosition = basePosition;
            if (burstFlashImage != null) burstFlashImage.enabled = false;
            if (tearAImage != null) tearAImage.enabled = false;
            if (tearBImage != null) tearBImage.enabled = false;
            if (tearCImage != null) tearCImage.enabled = false;
        }

        if (scanCoreImage != null) scanCoreImage.enabled = false;
        if (scanTrailImage != null) scanTrailImage.enabled = false;
        if (glassTintImage != null) glassTintImage.enabled = false;
        if (rasterImage != null) rasterImage.enabled = false;

        if (collapseLineRect != null && collapseLineImage != null && collapseGlowRect != null && collapseGlowImage != null)
        {
            if (dt >= 0.16f && dt < 0.78f)
            {
                float cp = (dt - 0.16f) / 0.62f;
                float widthFrac = Mathf.Clamp01(1f - Mathf.Pow(cp, 1.55f));
                float lineW = Mathf.Max(PixelStep * 2f, SnapPixel(glassWidth * widthFrac));
                float lineH = cp < 0.22f ? PixelStep * 2f : PixelStep;
                float cx = LeftInset + (glassWidth - lineW) * 0.5f;
                float cy = BottomInset + (glassHeight - lineH) * 0.5f;
                collapseLineRect.anchoredPosition = new Vector2(SnapPixel(cx), SnapPixel(cy));
                collapseLineRect.sizeDelta = new Vector2(lineW, lineH);
                byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(1.1f - cp) * 250f);
                collapseLineImage.color = new Color32(230, 255, 245, a);
                collapseLineImage.enabled = true;

                float glowH = lineH + PixelStep * 2f;
                collapseGlowRect.anchoredPosition = new Vector2(SnapPixel(cx), SnapPixel(cy - PixelStep));
                collapseGlowRect.sizeDelta = new Vector2(lineW, glowH);
                collapseGlowImage.color = new Color32(84, 240, 200, (byte)Mathf.RoundToInt((1f - cp) * 115f));
                collapseGlowImage.enabled = true;
            }
            else if (dt >= 0.80f && dt < 1.45f && (h & 5u) == 0u)
            {
                float sparkW = SnapPixel(glassWidth * (0.10f + ((h >> 5) & 7u) * 0.04f));
                float sx = LeftInset + SnapPixel(((h >> 9) & 15u) / 15f * Mathf.Max(0f, glassWidth - sparkW));
                float sy = BottomInset + SnapPixel(((h >> 14) & 7u) / 7f * Mathf.Max(0f, glassHeight - PixelStep));
                collapseLineRect.anchoredPosition = new Vector2(sx, sy);
                collapseLineRect.sizeDelta = new Vector2(sparkW, PixelStep);
                collapseLineImage.color = new Color32(145, 245, 215, 135);
                collapseLineImage.enabled = true;
                collapseGlowImage.enabled = false;
            }
            else
            {
                collapseLineImage.enabled = false;
                collapseGlowImage.enabled = false;
            }
        }

        if (dslBarText != null)
        {
            float settle = Mathf.Clamp01(dt / 0.8f);
            dslBarText.color = Color32.Lerp(HotBurstWhite, OverloadGreen, settle);
        }
    }

    private void UpdateTearStrip(RectTransform? rt, Image? img, uint h, bool visible, float intensity, bool dark)
    {
        if (rt == null || img == null) return;
        img.enabled = visible;
        if (!visible) return;

        float stripH = PixelStep * (((h >> 2) & 1u) == 0u ? 1f : 2f);
        float stripW = SnapPixel(glassWidth * (0.28f + ((h >> 4) & 7u) / 7f * 0.68f));
        float x = LeftInset + SnapPixel(((h >> 8) & 15u) / 15f * Mathf.Max(0f, glassWidth - stripW));
        float y = BottomInset + SnapPixel(((h >> 12) & 15u) / 15f * Mathf.Max(0f, glassHeight - stripH));
        rt.anchoredPosition = new Vector2(x, y);
        rt.sizeDelta = new Vector2(stripW, stripH);
        Color32 baseCol = dark ? TearDarkColor : TearStripColor;
        byte a = (byte)Mathf.RoundToInt(Mathf.Lerp(75f, baseCol.a, intensity));
        img.color = new Color32(baseCol.r, baseCol.g, baseCol.b, a);
    }

    private void HideTransientOverlays()
    {
        if (glassTintImage != null) glassTintImage.enabled = false;
        if (rasterImage != null) rasterImage.enabled = false;
        if (scanCoreImage != null) scanCoreImage.enabled = false;
        if (scanTrailImage != null) scanTrailImage.enabled = false;
        if (tearAImage != null) tearAImage.enabled = false;
        if (tearBImage != null) tearBImage.enabled = false;
        if (tearCImage != null) tearCImage.enabled = false;
        if (burstFlashImage != null) burstFlashImage.enabled = false;
        if (collapseLineImage != null) collapseLineImage.enabled = false;
        if (collapseGlowImage != null) collapseGlowImage.enabled = false;
    }

    private void CreateOverlays()
    {
        overlayRoot = new GameObject("DSL_ProtocolDestroyOverlay", typeof(RectTransform));
        var rootRect = (RectTransform)overlayRoot.transform;
        rootRect.SetParent(timerRect, false);
        rootRect.anchorMin = Vector2.zero;
        rootRect.anchorMax = Vector2.one;
        rootRect.offsetMin = Vector2.zero;
        rootRect.offsetMax = Vector2.zero;

        glassTintImage = CreateStrip(rootRect, "GlassTint", LeftInset, BottomInset, glassWidth, glassHeight, new Color32(0, 0, 0, 0), out _);

        var rasterGo = new GameObject("RasterLines", typeof(RectTransform), typeof(RawImage));
        var rasterRt = (RectTransform)rasterGo.transform;
        rasterRt.SetParent(rootRect, false);
        rasterRt.anchorMin = Vector2.zero;
        rasterRt.anchorMax = Vector2.zero;
        rasterRt.pivot = Vector2.zero;
        rasterRt.anchoredPosition = new Vector2(LeftInset, BottomInset);
        rasterRt.sizeDelta = new Vector2(glassWidth, glassHeight);
        rasterImage = rasterGo.GetComponent<RawImage>();
        rasterImage.texture = scanlineTexture;
        rasterImage.raycastTarget = false;

        scanTrailImage = CreateStrip(rootRect, "ScanTrail", LeftInset, BottomInset, glassWidth, PixelStep * 2f, ScanTrailColor, out scanTrailRect);
        scanCoreImage = CreateStrip(rootRect, "ScanCore", LeftInset, BottomInset, glassWidth, PixelStep, ScanCoreColor, out scanCoreRect);
        tearAImage = CreateStrip(rootRect, "TearA", LeftInset, BottomInset, glassWidth * 0.5f, PixelStep, TearStripColor, out tearARect);
        tearBImage = CreateStrip(rootRect, "TearB", LeftInset, BottomInset, glassWidth * 0.4f, PixelStep, TearStripColor, out tearBRect);
        tearCImage = CreateStrip(rootRect, "TearC", LeftInset, BottomInset, glassWidth * 0.35f, PixelStep, TearDarkColor, out tearCRect);
        collapseGlowImage = CreateStrip(rootRect, "CollapseGlow", LeftInset, BottomInset, glassWidth, PixelStep * 3f, ScanTrailColor, out collapseGlowRect);
        collapseLineImage = CreateStrip(rootRect, "CollapseLine", LeftInset, BottomInset, glassWidth, PixelStep, HotBurstWhite, out collapseLineRect);
        burstFlashImage = CreateStrip(rootRect, "BurstFlash", LeftInset, BottomInset, glassWidth, glassHeight, HotBurstWhite, out _);

        HideTransientOverlays();
    }

    private static void EnsureProceduralAssets()
    {
        if (!deadGlassSprite)
        {
            const int w = 110, h = 17;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                name = "DslDeadGlass",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontSave,
            };
            var px = new Color32[w * h];
            for (int y = 0; y < h; ++y)
            {
                for (int x = 0; x < w; ++x)
                {
                    bool innerRim = x == 0 || x == w - 1 || y == 0 || y == h - 1;
                    bool subtleRaster = (y & 1) == 0;
                    px[y * w + x] = innerRim
                        ? new Color32(7, 9, 10, 255)
                        : subtleRaster
                            ? new Color32(11, 15, 16, 255)
                            : new Color32(14, 19, 20, 255);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            deadGlassSprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 1f);
            deadGlassSprite.name = "DslDeadGlass";
            deadGlassSprite.hideFlags = HideFlags.DontSave;
        }

        if (!scanlineTexture)
        {
            var tex = new Texture2D(2, 4, TextureFormat.RGBA32, false)
            {
                name = "DslScanlineTile",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat,
                hideFlags = HideFlags.DontSave,
            };
            var px = new Color32[8];
            for (int y = 0; y < 4; ++y)
            {
                Color32 c = y == 0
                    ? new Color32(255, 255, 255, 140)
                    : y == 2
                        ? new Color32(0, 0, 0, 95)
                        : new Color32(0, 0, 0, 0);
                px[y * 2] = c;
                px[y * 2 + 1] = c;
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            scanlineTexture = tex;
        }
    }

    private static Image CreateStrip(
        RectTransform parent,
        string name,
        float x,
        float y,
        float w,
        float h,
        Color32 color,
        out RectTransform rect)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.zero;
        rect.pivot = Vector2.zero;
        rect.anchoredPosition = new Vector2(x, y);
        rect.sizeDelta = new Vector2(w, h);
        var img = go.GetComponent<Image>();
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    private static string CorruptString(string source, float probability, uint seed)
    {
        if (probability <= 0f || string.IsNullOrEmpty(source)) return source;
        var chars = source.ToCharArray();
        for (int i = 0; i < chars.Length; ++i)
        {
            if (chars[i] == ' ') continue;
            uint h = Hash(seed + (uint)(i * 29 + 11));
            if (((h & 255u) / 255f) < probability)
                chars[i] = GlyphPool[(int)((h >> 8) % (uint)GlyphPool.Length)];
        }
        return new string(chars);
    }
}
