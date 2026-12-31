using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static TheMountaineer.DslVisual;

namespace TheMountaineer;

internal sealed class DslClockGlitchEffect
{
    private const float LeftInset = PixelStep * 4f;
    private const float RightInset = PixelStep * 4f;
    private const float TopInset = 0f;
    private const float BottomInset = PixelStep * 4f;
    private const float BurstDuration = 0.28f;

    private static readonly Color32 CyanText = new(92, 245, 255, 255);
    private static readonly Color32 HotCyanText = new(235, 255, 255, 255);
    private static readonly Color32 CyanCrosstalk = new(46, 176, 196, 255);
    private static readonly Color32 CyanScanColor = new(210, 255, 255, 225);
    private static readonly Color32 CyanTearColor = new(92, 245, 255, 145);
    private static readonly Color32 BrightCyanTearColor = new(195, 254, 255, 175);
    private static readonly Color32 CyanTintColor = new(64, 235, 255, 34);

    private static readonly char[] GlitchChars = { '/', '#', '-', ':', 'X', '=' };

    private readonly RectTransform timerRect;
    private readonly TextMeshProUGUI topText;
    private readonly TextMeshProUGUI bottomText;
    private readonly Vector3 basePosition;
    private readonly Color baseTopColor;
    private readonly Color baseBottomColor;
    private readonly float glassWidth;
    private readonly float glassHeight;

    private GameObject? overlayRoot;
    private Image? tintImage;
    private RectTransform? scanRect;
    private Image? scanImage;
    private RectTransform? tearRect;
    private Image? tearImage;

    private float age;
    private float nextGlitchAt = 0.45f;
    private float glitchEndAt;
    private uint glitchSeed = 1u;
    private bool active;

    internal DslClockGlitchEffect(RectTransform timerRect, TextMeshProUGUI topText, TextMeshProUGUI bottomText)
    {
        this.timerRect = timerRect;
        this.topText = topText;
        this.bottomText = bottomText;
        basePosition = timerRect.localPosition;
        baseTopColor = topText.color;
        baseBottomColor = bottomText.color;
        glassWidth = Mathf.Max(PixelStep * 4f, timerRect.rect.width - LeftInset - RightInset);
        glassHeight = Mathf.Max(PixelStep * 4f, timerRect.rect.height - TopInset - BottomInset);
    }

    internal bool IsActive => active;

    internal void SetActive(bool enabled)
    {
        if (active == enabled) return;
        active = enabled;
        if (active)
        {
            age = 0f;
            nextGlitchAt = 0.42f;
            glitchEndAt = 0f;
            EnsureOverlay();
        }
        else
        {
            CleanupOverlay();
            RestoreTimer();
        }
    }

    internal void ApplyDisplay(float remainingSeconds, float maxSeconds, float unscaledDt)
    {
        if (!active || !timerRect || !topText || !bottomText) return;

        age += unscaledDt;
        if (age >= nextGlitchAt)
        {
            glitchSeed = Hash(glitchSeed + 19u + (uint)Mathf.FloorToInt(age * 60f));
            glitchEndAt = age + 0.055f + ((glitchSeed & 7u) / 7f) * 0.055f;
            nextGlitchAt = glitchEndAt + 0.38f + (((glitchSeed >> 4) & 15u) / 15f) * 0.82f;
        }

        bool inBurst = age < BurstDuration;
        bool inGlitch = inBurst || age < glitchEndAt;
        uint tickHash = Hash((uint)Mathf.FloorToInt(age * 24f) + glitchSeed);

        float frac = maxSeconds > 0f ? Mathf.Clamp01(remainingSeconds / maxSeconds) : 0f;
        int barLen = remainingSeconds > 0f ? Mathf.Clamp(Mathf.CeilToInt(frac * 17f), 1, 17) : 17;
        string bar = remainingSeconds > 0f ? new string('X', barLen) : "XXXXXXXXXXXXXXXXX";
        string timeText = remainingSeconds > 0f
            ? TimeSpan.FromSeconds(remainingSeconds).ToString("hh\\:mm\\:ss") + " | MSN-CARGO"
            : "00:00:00 | CLK-HOLD";

        if (inGlitch)
        {
            bar = CorruptBar(bar, tickHash, remainingSeconds <= 0f);
            if (((tickHash >> 8) & 3u) == 0u)
                bar = ((tickHash >> 10) & 1u) == 0u ? "  (CLK--DESYNC)  " : "  [ERR-CLOCK]    ";
            if (((tickHash >> 12) & 3u) == 0u)
                timeText = timeText.Replace(':', ((tickHash >> 14) & 1u) == 0u ? ';' : ' ');
        }

        topText.text = bar;
        bottomText.text = timeText;

        bool cyanFlicker = inGlitch && ((tickHash >> 16) & 3u) == 0u;
        Color32 textColor = inBurst
            ? Color32.Lerp(HotCyanText, CyanText, age / BurstDuration)
            : cyanFlicker ? CyanCrosstalk : CyanText;
        topText.color = textColor;
        bottomText.color = textColor;

        if (inBurst)
        {
            int dx = ((int)(tickHash & 3u) - 1);
            timerRect.localPosition = basePosition + new Vector3(dx * PixelStep, 0f, 0f);
        }
        else if (inGlitch && ((tickHash >> 18) & 1u) == 0u)
        {
            int dx = ((tickHash >> 19) & 1u) == 0u ? 1 : -1;
            timerRect.localPosition = basePosition + new Vector3(dx * PixelStep, 0f, 0f);
        }
        else
        {
            timerRect.localPosition = basePosition;
        }

        UpdateOverlay(inBurst, inGlitch, tickHash);
    }

    internal void Dispose()
    {
        active = false;
        CleanupOverlay();
        RestoreTimer();
    }

    private void UpdateOverlay(bool inBurst, bool inGlitch, uint h)
    {
        if (tintImage)
        {
            tintImage!.enabled = true;
            Color c = CyanTintColor;
            c.a = inBurst ? Mathf.Lerp(0.45f, 0.14f, age / BurstDuration) : 0.13f;
            tintImage.color = c;
        }

        if (scanImage && scanRect)
        {
            scanImage!.enabled = inBurst;
            if (inBurst)
            {
                float t = Mathf.Clamp01(age / BurstDuration);
                float y = SnapPixel(Mathf.Lerp(glassHeight * 0.5f - PixelStep, -glassHeight * 0.5f + PixelStep, t));
                scanRect!.anchoredPosition = new Vector2(0f, y);
                scanRect.sizeDelta = new Vector2(glassWidth, PixelStep * 2f);
                scanImage.color = CyanScanColor;
            }
        }

        if (tearImage && tearRect)
        {
            bool showTear = inGlitch && ((h >> 21) & 1u) == 0u;
            tearImage!.enabled = showTear;
            if (showTear)
            {
                float norm = ((h >> 22) & 15u) / 15f;
                float y = SnapPixel(Mathf.Lerp(-glassHeight * 0.42f, glassHeight * 0.42f, norm));
                tearRect!.anchoredPosition = new Vector2(0f, y);
                tearRect.sizeDelta = new Vector2(glassWidth, PixelStep);
                tearImage.color = ((h >> 26) & 3u) == 0u ? BrightCyanTearColor : CyanTearColor;
            }
        }
    }

    private void EnsureOverlay()
    {
        if (overlayRoot) return;
        overlayRoot = new GameObject("DSL Clock Glitch", typeof(RectTransform), typeof(RectMask2D));
        var rootRect = (RectTransform)overlayRoot.transform;
        rootRect.SetParent(timerRect, false);
        rootRect.anchorMin = rootRect.anchorMax = rootRect.pivot = new Vector2(0.5f, 0.5f);
        rootRect.anchoredPosition = new Vector2((LeftInset - RightInset) * 0.5f, (BottomInset - TopInset) * 0.5f);
        rootRect.sizeDelta = new Vector2(glassWidth, glassHeight);

        tintImage = CreateStrip(rootRect, "CyanTint", new Vector2(glassWidth, glassHeight), out _);
        scanImage = CreateStrip(rootRect, "ScanBar", new Vector2(glassWidth, PixelStep * 2f), out scanRect);
        tearImage = CreateStrip(rootRect, "TearStrip", new Vector2(glassWidth, PixelStep), out tearRect);
    }

    private void CleanupOverlay()
    {
        if (overlayRoot)
        {
            UnityEngine.Object.Destroy(overlayRoot);
            overlayRoot = null;
        }
        tintImage = null;
        scanImage = null;
        scanRect = null;
        tearImage = null;
        tearRect = null;
    }

    private void RestoreTimer()
    {
        if (timerRect) timerRect.localPosition = basePosition;
        if (topText) topText.color = baseTopColor;
        if (bottomText) bottomText.color = baseBottomColor;
    }

    private static string CorruptBar(string bar, uint h, bool expired)
    {
        if (string.IsNullOrEmpty(bar)) return bar;
        var chars = bar.ToCharArray();
        int flips = expired ? 4 : 2;
        for (int i = 0; i < flips; ++i)
        {
            uint s = Hash(h + (uint)(i * 37 + 11));
            int idx = (int)(s % (uint)chars.Length);
            chars[idx] = GlitchChars[(int)((s >> 8) % (uint)GlitchChars.Length)];
        }
        return new string(chars);
    }
}
