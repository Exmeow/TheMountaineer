using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static TheMountaineer.DslVisual;

namespace TheMountaineer;

internal sealed class DslDialogueEffect
{
    internal const float Pulse1End = 0.27f;
    internal const float GapEnd = 0.35f;
    internal const float Pulse2LockAt = 0.52f;
    internal const float AnimDuration = 0.62f;
    private const float FadeOutDuration = 0.42f;
    private const float HeadYOffset = 6.0f;
    private const float HudYOffset = 34f;
    private const string GlitchGlyphs = "#/:|-+=[]";

    private static readonly Color SteadyColor = new(0.80f, 0.98f, 1f, 1f);
    private static readonly Color HotColor = new(0.96f, 1f, 1f, 1f);
    private static readonly Color GlowColor = new(0.14f, 0.84f, 1f, 0.36f);
    private static readonly Color GhostColor = new(0.24f, 0.78f, 1f, 0.56f);
    private static readonly Color ScanBeamColor = new(0.84f, 1f, 1f, 0.88f);
    private static readonly Color TearColor = new(0.60f, 0.98f, 1f, 0.78f);

    private static Texture2D? holoScanlineTex;
    private static Sprite? whitePixelSprite;
    private static Sprite? worldScanlineSprite;

    private readonly Body body;
    private readonly PlayerCamera camera;

    private GameObject? worldRoot;
    private TextMeshPro? worldGlow;
    private TextMeshPro? worldGhost;
    private TextMeshPro? worldMain;
    private SpriteRenderer? worldScanOverlay;
    private SpriteRenderer? worldScanBeam;
    private SpriteRenderer? worldTearA;
    private SpriteRenderer? worldTearB;

    private GameObject? hudRoot;
    private TextMeshProUGUI? hudGlow;
    private TextMeshProUGUI? hudGhost;
    private TextMeshProUGUI? hudMain;
    private RawImage? hudScanOverlay;
    private RectTransform? hudScanOverlayRect;
    private Image? hudScanBeam;
    private RectTransform? hudScanBeamRect;
    private Image? hudTearA;
    private RectTransform? hudTearARect;
    private Image? hudTearB;
    private RectTransform? hudTearBRect;
    private Vector2 hudBasePos;

    private string targetText = string.Empty;
    private float age;
    private float holdDuration = -1f;
    private float fadeRemaining = -1f;
    private bool visible;
    private uint lineSeed = 1u;

    internal bool IsVisible => visible;
    internal bool IsAnimating => visible && age < AnimDuration;
    internal bool IsFinished => !visible;

    internal DslDialogueEffect(Body body, PlayerCamera camera)
    {
        this.body = body;
        this.camera = camera;
        EnsureProceduralAssets();
        CreateWorldObjects();
        CreateHudObjects();
        SetRenderersActive(false);
    }

    internal void ShowLine(string text, float holdSeconds) => Show(text, Mathf.Max(AnimDuration + 0.4f, holdSeconds));

    internal void ShowPersistentLine(string text) => Show(text, -1f);

    private void Show(string text, float duration)
    {
        targetText = text;
        age = 0f;
        holdDuration = duration;
        fadeRemaining = -1f;
        visible = true;
        lineSeed = unchecked(lineSeed * 1664525u + 1013904223u);
        SetRenderersActive(true);
        ApplyFrame();
    }

    internal void BeginFadeOut()
    {
        if (!visible || fadeRemaining >= 0f) return;
        fadeRemaining = FadeOutDuration;
    }

    internal void Clear()
    {
        visible = false;
        targetText = string.Empty;
        fadeRemaining = -1f;
        if (camera && camera.charTalkText) camera.charTalkText.canvasRenderer.SetAlpha(1f);
        if (body && body.talker && body.talker.text) body.talker.text.renderer.forceRenderingOff = false;
        SetRenderersActive(false);
    }

    internal void Tick(float unscaledDt)
    {
        if (!visible) return;
        if (!body || !camera)
        {
            Clear();
            return;
        }

        age += unscaledDt;

        if (holdDuration >= 0f && fadeRemaining < 0f && age >= holdDuration)
            fadeRemaining = FadeOutDuration;

        if (fadeRemaining >= 0f)
        {
            fadeRemaining -= unscaledDt;
            if (fadeRemaining <= 0f)
            {
                Clear();
                return;
            }
        }

        ApplyFrame();
    }

    internal void Dispose()
    {
        Clear();
        if (worldRoot) UnityEngine.Object.Destroy(worldRoot);
        if (hudRoot) UnityEngine.Object.Destroy(hudRoot);
        worldRoot = null;
        worldGlow = null;
        worldMain = null;
        worldGhost = null;
        worldScanOverlay = null;
        worldScanBeam = null;
        worldTearA = null;
        worldTearB = null;
        hudRoot = null;
        hudGlow = null;
        hudMain = null;
        hudGhost = null;
        hudScanOverlay = null;
        hudScanOverlayRect = null;
        hudScanBeam = null;
        hudScanBeamRect = null;
        hudTearA = null;
        hudTearARect = null;
        hudTearB = null;
        hudTearBRect = null;
        visible = false;
    }

    private void ApplyFrame()
    {
        float fadeAlpha = fadeRemaining >= 0f ? Mathf.Clamp01(fadeRemaining / FadeOutDuration) : 1f;
        bool panelOpen = (camera.woundView && camera.woundView.activeSelf) || (camera.tradeMenu && camera.tradeMenu.activeSelf);

        float t = SummitFilm.Active ? SummitFilm.Elapsed : Time.unscaledTime;
        uint steadyTick = (uint)Mathf.FloorToInt(t * 24f);
        uint steadyH = Hash(steadyTick * 19u ^ lineSeed);

        float holoPulse = 0.93f + 0.07f * Mathf.Sin(t * 9.5f);
        bool microGlitch = age >= AnimDuration && fadeRemaining < 0f && (steadyH & 63u) == 0u;

        string display = targetText;
        float mainAlpha = fadeAlpha * holoPulse;
        float jitterX = microGlitch ? (((steadyH & 128u) != 0u ? 1f : -1f) * 0.045f) : 0f;
        float jitterY = 0f;
        float ghostOffset = 0.045f + 0.015f * Mathf.Sin(t * 4.2f) + (microGlitch ? 0.06f : 0f);
        float ghostAlpha = (microGlitch ? 0.42f : 0.24f) * fadeAlpha;
        float glowAlpha = GlowColor.a * (0.82f + 0.18f * Mathf.Sin(t * 5.2f)) * fadeAlpha;
        Color coreColor = SteadyColor;

        float scanBeamFrac = -1f;
        float scanBeamAlpha = 0f;
        float tearIntensity = microGlitch ? 0.35f : 0f;
        uint vfxHash = steadyH;

        if (age < AnimDuration)
        {
            uint tick = (uint)Mathf.FloorToInt(age * 36f);
            uint h = Hash(tick * 41u ^ lineSeed);
            vfxHash = h;

            if (age < Pulse1End)
            {
                float p = age / Pulse1End;
                float kick = Mathf.Exp(-Mathf.Pow((age - 0.07f) / 0.032f, 2f));
                float corruptRate = Mathf.Lerp(0.30f, 0.07f, p);
                display = BuildGlitchedText(targetText, corruptRate, h);
                jitterX = ((((h & 7u) / 3.5f) - 1f) * (0.10f + 0.16f * kick));
                jitterY = ((((h >> 4) & 3u) / 1.5f) - 1f) * 0.035f;
                ghostOffset = 0.14f * (1f - p * 0.35f) + 0.10f * kick;
                ghostAlpha = GhostColor.a * (0.70f + 0.30f * kick) * fadeAlpha;
                coreColor = Color.Lerp(HotColor, SteadyColor, p * 0.55f);
                scanBeamFrac = 1f - p;
                scanBeamAlpha = (0.75f + 0.25f * kick) * fadeAlpha;
                tearIntensity = 0.85f * (1f - p * 0.3f) + 0.25f * kick;
            }
            else if (age < GapEnd)
            {
                float gp = (age - Pulse1End) / (GapEnd - Pulse1End);
                float dip = 1f - 0.55f * Mathf.Sin(gp * Mathf.PI);
                mainAlpha *= dip;
                ghostOffset = 0.06f;
                ghostAlpha = GhostColor.a * 0.32f * dip * fadeAlpha;
                coreColor = SteadyColor;
                scanBeamFrac = 0.5f;
                scanBeamAlpha = 0.35f * fadeAlpha;
                tearIntensity = 0.30f;
            }
            else if (age < Pulse2LockAt)
            {
                float p2 = (age - GapEnd) / (Pulse2LockAt - GapEnd);
                float burst = Mathf.Exp(-Mathf.Pow((age - 0.38f) / 0.026f, 2f));
                if (burst > 0.22f)
                    display = BuildGlitchedText(targetText, 0.14f * burst, h);
                jitterX = ((((h & 7u) / 3.5f) - 1f) * 0.11f * burst);
                ghostOffset = 0.05f + 0.09f * (1f - p2);
                ghostAlpha = GhostColor.a * (0.55f * (1f - p2) + 0.30f * burst) * fadeAlpha;
                coreColor = Color.Lerp(HotColor, SteadyColor, p2);
                scanBeamFrac = p2;
                scanBeamAlpha = (0.65f * (1f - p2) + 0.35f * burst) * fadeAlpha;
                tearIntensity = 0.65f * burst + 0.25f * (1f - p2);
            }
            else
            {
                float settle = (age - Pulse2LockAt) / (AnimDuration - Pulse2LockAt);
                coreColor = Color.Lerp(HotColor, SteadyColor, 0.65f + 0.35f * settle);
                ghostOffset = Mathf.Lerp(0.06f, 0.045f, settle);
                ghostAlpha = Mathf.Lerp(0.38f, 0.24f, settle) * fadeAlpha;
            }
        }
        else if (fadeRemaining >= 0f)
        {
            float fp = 1f - fadeAlpha;
            ghostOffset += fp * 0.08f;
            tearIntensity = fp * 0.45f;
        }

        coreColor.a = mainAlpha;
        Color gCol = new(GhostColor.r, GhostColor.g, GhostColor.b, ghostAlpha);
        Color glowCol = new(GlowColor.r, GlowColor.g, GlowColor.b, glowAlpha);

        if (worldRoot != null && worldMain != null && worldGhost != null && worldGlow != null)
        {
            worldRoot.SetActive(!panelOpen);
            if (!panelOpen)
            {
                Vector3 anchor = ComputeWorldAnchor();
                worldRoot.transform.position = anchor + new Vector3(jitterX, jitterY, 0f);
                worldMain.text = display;
                worldMain.color = coreColor;

                worldGlow.text = display;
                worldGlow.color = glowCol;
                worldGlow.transform.localPosition = new Vector3(0f, -0.02f, 0.02f);

                worldGhost.enabled = ghostAlpha > 0.02f;
                if (worldGhost.enabled)
                {
                    worldGhost.transform.localPosition = new Vector3(ghostOffset, 0.015f, 0.01f);
                    worldGhost.text = display;
                    worldGhost.color = gCol;
                }

                UpdateWorldHoloOverlays(fadeAlpha, scanBeamFrac, scanBeamAlpha, tearIntensity, vfxHash);
            }
        }

        if (hudRoot != null && hudMain != null && hudGhost != null && hudGlow != null)
        {
            hudRoot.SetActive(panelOpen);
            if (camera.charTalkText) camera.charTalkText.canvasRenderer.SetAlpha(panelOpen ? 0f : 1f);
            if (body.talker && body.talker.text) body.talker.text.renderer.forceRenderingOff = true;
            if (panelOpen)
            {
                var rt = (RectTransform)hudRoot.transform;
                rt.anchoredPosition = hudBasePos + new Vector2(jitterX * 42f, jitterY * 42f);
                hudMain.text = display;
                hudMain.color = coreColor;

                hudGlow.text = display;
                hudGlow.color = glowCol;
                hudGlow.rectTransform.anchoredPosition = new Vector2(0f, -2f);

                hudGhost.enabled = ghostAlpha > 0.02f;
                if (hudGhost.enabled)
                {
                    hudGhost.rectTransform.anchoredPosition = new Vector2(ghostOffset * 52f, 1.5f);
                    hudGhost.text = display;
                    hudGhost.color = gCol;
                }

                UpdateHudHoloOverlays(fadeAlpha, scanBeamFrac, scanBeamAlpha, tearIntensity, vfxHash);
            }
        }
    }

    private Vector3 ComputeWorldAnchor() =>
        body.limbs[0].transform.position + Vector3.up * HeadYOffset + Vector3.back * 2.6f;

    private void UpdateWorldHoloOverlays(float fadeAlpha, float scanBeamFrac, float scanBeamAlpha, float tearIntensity, uint h)
    {
        if (worldMain == null) return;
        worldMain.ForceMeshUpdate(false, false);
        Bounds b = worldMain.textBounds;
        float w = Mathf.Max(2.2f, b.size.x + 0.6f);
        float ht = Mathf.Max(0.75f, b.size.y + 0.28f);
        Vector3 center = b.size.sqrMagnitude > 0.001f ? b.center : Vector3.zero;

        if (worldScanOverlay != null)
        {
            worldScanOverlay.enabled = fadeAlpha > 0.02f;
            float scrollY = Mathf.Repeat((SummitFilm.Active ? SummitFilm.Elapsed : Time.unscaledTime) * 0.45f, 0.18f) - 0.09f;
            worldScanOverlay.transform.localPosition = new Vector3(center.x, center.y + scrollY, -0.02f);
            worldScanOverlay.transform.localScale = new Vector3(w, ht / worldScanOverlay.sprite.bounds.size.y, 1f);
            worldScanOverlay.color = new Color(0.55f, 0.96f, 1f, 0.20f * fadeAlpha);
        }

        if (worldScanBeam != null)
        {
            bool showBeam = scanBeamFrac >= 0f && scanBeamAlpha > 0.02f;
            worldScanBeam.enabled = showBeam;
            if (showBeam)
            {
                float y = center.y + Mathf.Lerp(-ht * 0.52f, ht * 0.52f, scanBeamFrac);
                worldScanBeam.transform.localPosition = new Vector3(center.x, y, -0.03f);
                worldScanBeam.transform.localScale = new Vector3(w * 1.06f, 0.11f, 1f);
                worldScanBeam.color = new Color(ScanBeamColor.r, ScanBeamColor.g, ScanBeamColor.b, scanBeamAlpha);
            }
        }

        UpdateWorldTear(worldTearA, center, w, ht, h, tearIntensity, fadeAlpha, 0);
        UpdateWorldTear(worldTearB, center, w, ht, Hash(h ^ 0x9e3779b9u), tearIntensity * 0.85f, fadeAlpha, 1);
    }

    private static void UpdateWorldTear(SpriteRenderer? sr, Vector3 center, float w, float ht, uint h, float intensity, float fadeAlpha, int salt)
    {
        if (sr == null) return;
        bool show = intensity > 0.12f && (((h >> (salt * 3)) & 3u) != 0u);
        sr.enabled = show;
        if (!show) return;

        float sw = w * (0.28f + ((h >> 4) & 7u) / 7f * 0.62f);
        float sh = 0.065f + (((h >> 2) & 1u) == 0u ? 0f : 0.05f);
        float ox = ((((h >> 8) & 15u) / 15f) - 0.5f) * Mathf.Max(0.1f, w - sw);
        float oy = ((((h >> 12) & 15u) / 15f) - 0.5f) * ht;
        sr.transform.localPosition = new Vector3(center.x + ox, center.y + oy, -0.025f);
        sr.transform.localScale = new Vector3(sw, sh, 1f);
        sr.color = new Color(TearColor.r, TearColor.g, TearColor.b, TearColor.a * Mathf.Clamp01(intensity) * fadeAlpha);
    }

    private void UpdateHudHoloOverlays(float fadeAlpha, float scanBeamFrac, float scanBeamAlpha, float tearIntensity, uint h)
    {
        if (hudMain == null) return;
        hudMain.ForceMeshUpdate(false, false);
        Bounds b = hudMain.textBounds;
        float w = Mathf.Max(180f, b.size.x + 36f);
        float ht = Mathf.Max(42f, b.size.y + 18f);
        Vector2 center = b.size.sqrMagnitude > 1f ? new Vector2(b.center.x, b.center.y) : Vector2.zero;

        if (hudScanOverlay != null && hudScanOverlayRect != null)
        {
            hudScanOverlay.enabled = fadeAlpha > 0.02f;
            hudScanOverlayRect.anchoredPosition = center;
            hudScanOverlayRect.sizeDelta = new Vector2(w, ht);
            float scroll = Mathf.Repeat(Time.unscaledTime * 1.4f, 1f);
            hudScanOverlay.uvRect = new Rect(0f, scroll, 1f, Mathf.Max(3f, ht / 7f));
            hudScanOverlay.color = new Color(0.55f, 0.96f, 1f, 0.22f * fadeAlpha);
        }

        if (hudScanBeam != null && hudScanBeamRect != null)
        {
            bool showBeam = scanBeamFrac >= 0f && scanBeamAlpha > 0.02f;
            hudScanBeam.enabled = showBeam;
            if (showBeam)
            {
                float y = center.y + Mathf.Lerp(-ht * 0.5f, ht * 0.5f, scanBeamFrac);
                hudScanBeamRect.anchoredPosition = new Vector2(center.x, y);
                hudScanBeamRect.sizeDelta = new Vector2(w * 1.05f, 5f);
                hudScanBeam.color = new Color(ScanBeamColor.r, ScanBeamColor.g, ScanBeamColor.b, scanBeamAlpha);
            }
        }

        UpdateHudTear(hudTearA, hudTearARect, center, w, ht, h, tearIntensity, fadeAlpha, 0);
        UpdateHudTear(hudTearB, hudTearBRect, center, w, ht, Hash(h ^ 0x9e3779b9u), tearIntensity * 0.85f, fadeAlpha, 1);
    }

    private static void UpdateHudTear(Image? img, RectTransform? rt, Vector2 center, float w, float ht, uint h, float intensity, float fadeAlpha, int salt)
    {
        if (img == null || rt == null) return;
        bool show = intensity > 0.12f && (((h >> (salt * 3)) & 3u) != 0u);
        img.enabled = show;
        if (!show) return;

        float sw = w * (0.25f + ((h >> 4) & 7u) / 7f * 0.65f);
        float sh = (((h >> 2) & 1u) == 0u) ? 3f : 6f;
        float ox = ((((h >> 8) & 15u) / 15f) - 0.5f) * Mathf.Max(4f, w - sw);
        float oy = ((((h >> 12) & 15u) / 15f) - 0.5f) * ht;
        rt.anchoredPosition = new Vector2(center.x + ox, center.y + oy);
        rt.sizeDelta = new Vector2(sw, sh);
        img.color = new Color(TearColor.r, TearColor.g, TearColor.b, TearColor.a * Mathf.Clamp01(intensity) * fadeAlpha);
    }

    private void SetRenderersActive(bool active)
    {
        if (worldRoot != null) worldRoot.SetActive(active);
        if (hudRoot != null) hudRoot.SetActive(active);
    }

    private void CreateWorldObjects()
    {
        var source = body && body.talker ? body.talker.text : null;
        if (source == null) return;

        worldRoot = new GameObject("DSL_DialogueWorld");
        worldGlow = CloneWorldText(source, worldRoot.transform, "Glow", 1, 1.02f);
        worldGhost = CloneWorldText(source, worldRoot.transform, "Ghost", 2, 1f);
        worldMain = CloneWorldText(source, worldRoot.transform, "Main", 3, 1f);

        int layerId = source.sortingLayerID;
        int baseOrder = source.sortingOrder;
        worldScanOverlay = CreateWorldSprite(worldRoot.transform, "HoloScanlines", worldScanlineSprite!, layerId, baseOrder + 4);
        worldScanBeam = CreateWorldSprite(worldRoot.transform, "ScanBeam", whitePixelSprite!, layerId, baseOrder + 5);
        worldTearA = CreateWorldSprite(worldRoot.transform, "TearA", whitePixelSprite!, layerId, baseOrder + 6);
        worldTearB = CreateWorldSprite(worldRoot.transform, "TearB", whitePixelSprite!, layerId, baseOrder + 6);
    }

    private static TextMeshPro CloneWorldText(TextMeshPro source, Transform parent, string name, int orderOffset, float scale)
    {
        var clone = UnityEngine.Object.Instantiate(source.gameObject, parent, false);
        clone.name = name;
        clone.transform.localPosition = Vector3.zero;
        clone.transform.localScale = source.transform.localScale * scale;
        var tmp = clone.GetComponent<TextMeshPro>();
        tmp.renderer.enabled = true;
        tmp.renderer.forceRenderingOff = false;
        tmp.text = string.Empty;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.sortingOrder = source.sortingOrder + orderOffset;
        tmp.color = SteadyColor;
        return tmp;
    }

    private static SpriteRenderer CreateWorldSprite(Transform parent, string name, Sprite sprite, int sortingLayerId, int sortingOrder)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sprite;
        sr.sortingLayerID = sortingLayerId;
        sr.sortingOrder = sortingOrder;
        sr.enabled = false;
        return sr;
    }

    private void CreateHudObjects()
    {
        var source = camera ? camera.charTalkText : null;
        if (source == null) return;

        var parent = source.transform.parent;
        if (!parent) return;

        hudRoot = new GameObject("DSL_DialogueHud", typeof(RectTransform));
        var rt = (RectTransform)hudRoot.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = source.rectTransform.anchorMin;
        rt.anchorMax = source.rectTransform.anchorMax;
        rt.pivot = source.rectTransform.pivot;
        rt.sizeDelta = source.rectTransform.sizeDelta;
        rt.localScale = Vector3.one * 0.72f;
        hudBasePos = source.rectTransform.anchoredPosition + Vector2.up * HudYOffset;
        rt.anchoredPosition = hudBasePos;
        rt.SetAsLastSibling();

        hudGlow = CloneHudText(source, rt, "Glow", 1.02f);
        hudGhost = CloneHudText(source, rt, "Ghost", 1f);
        hudMain = CloneHudText(source, rt, "Main", 1f);

        var scanGo = new GameObject("HoloScanlines", typeof(RectTransform), typeof(RawImage));
        hudScanOverlayRect = (RectTransform)scanGo.transform;
        hudScanOverlayRect.SetParent(rt, false);
        hudScanOverlayRect.anchorMin = hudScanOverlayRect.anchorMax = hudScanOverlayRect.pivot = new Vector2(0.5f, 0.5f);
        hudScanOverlay = scanGo.GetComponent<RawImage>();
        hudScanOverlay.texture = holoScanlineTex;
        hudScanOverlay.raycastTarget = false;
        hudScanOverlay.enabled = false;

        hudScanBeam = CreateHudStrip(rt, "ScanBeam", out hudScanBeamRect);
        hudTearA = CreateHudStrip(rt, "TearA", out hudTearARect);
        hudTearB = CreateHudStrip(rt, "TearB", out hudTearBRect);
    }

    private static TextMeshProUGUI CloneHudText(TextMeshProUGUI source, RectTransform parent, string name, float scale)
    {
        var clone = UnityEngine.Object.Instantiate(source.gameObject, parent, false);
        clone.name = name;
        var rt = (RectTransform)clone.transform;
        rt.localScale = Vector3.one * scale;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        var tmp = clone.GetComponent<TextMeshProUGUI>();
        tmp.enabled = true;
        tmp.text = string.Empty;
        tmp.raycastTarget = false;
        tmp.color = SteadyColor;
        return tmp;
    }

    private static Image CreateHudStrip(RectTransform parent, string name, out RectTransform rect)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        var img = go.GetComponent<Image>();
        img.raycastTarget = false;
        img.enabled = false;
        return img;
    }

    private static void EnsureProceduralAssets()
    {
        if (!holoScanlineTex)
        {
            var tex = new Texture2D(2, 4, TextureFormat.RGBA32, false)
            {
                name = "DslHoloScanline",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Repeat,
                hideFlags = HideFlags.DontSave,
            };
            var px = new Color32[8];
            for (int y = 0; y < 4; ++y)
            {
                Color32 c = y == 0
                    ? new Color32(190, 252, 255, 165)
                    : y == 2
                        ? new Color32(0, 36, 48, 80)
                        : new Color32(0, 0, 0, 0);
                px[y * 2] = c;
                px[y * 2 + 1] = c;
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            holoScanlineTex = tex;
        }

        if (!whitePixelSprite)
        {
            var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false)
            {
                name = "DslHoloPixel",
                filterMode = FilterMode.Point,
                hideFlags = HideFlags.DontSave,
            };
            tex.SetPixel(0, 0, Color.white);
            tex.Apply(false, false);
            whitePixelSprite = Sprite.Create(tex, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0.5f), 1f, 0, SpriteMeshType.FullRect);
            whitePixelSprite.hideFlags = HideFlags.DontSave;
        }

        if (!worldScanlineSprite)
        {
            const int h = 24;
            var tex = new Texture2D(2, h, TextureFormat.RGBA32, false)
            {
                name = "DslWorldHoloScanlines",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontSave,
            };
            var px = new Color32[2 * h];
            for (int y = 0; y < h; ++y)
            {
                Color32 c = (y % 4) == 0
                    ? new Color32(180, 250, 255, 150)
                    : (y % 4) == 2
                        ? new Color32(0, 36, 52, 70)
                        : new Color32(0, 0, 0, 0);
                px[y * 2] = c;
                px[y * 2 + 1] = c;
            }
            tex.SetPixels32(px);
            tex.Apply(false, false);
            worldScanlineSprite = Sprite.Create(tex, new Rect(0, 0, 2, h), new Vector2(0.5f, 0.5f), 2f);
            worldScanlineSprite.hideFlags = HideFlags.DontSave;
        }
    }

    private static string BuildGlitchedText(string text, float rate, uint seed)
    {
        if (rate <= 0f || string.IsNullOrEmpty(text)) return text;
        var chars = text.ToCharArray();
        for (int i = 0; i < chars.Length; ++i)
        {
            char c = chars[i];
            if (char.IsWhiteSpace(c) || c == '“' || c == '”' || c == '…' || c == '。' || c == '，') continue;
            uint h = Hash(seed + (uint)(i * 31 + 5));
            if (((h & 255u) / 255f) < rate)
                chars[i] = GlitchGlyphs[(int)((h >> 8) % (uint)GlitchGlyphs.Length)];
        }
        return new string(chars);
    }
}
