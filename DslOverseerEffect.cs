using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TheMountaineer;

internal sealed class DslOverseerEffect
{
    private const int TexWidth = 192;
    private const int TexHeight = 108;
    private const float MistUpdateInterval = 1f / 30f;

    private const float PixelStep = 3f;
    private const float NodeDiameter = 96f;
    private const float IconSize = 48f;
    private const float TopDockOffsetY = -74f;
    private const float FlyToTopDuration = 0.28f;
    private const float ReturnFlightDuration = 0.26f;
    private const float AuraFadeInSpeed = 3.4f;
    private const float AuraFadeOutSpeed = 4.5f;
    private const float FlashDuration = 0.24f;

    private static readonly Color32 DeepNavy = new(7, 22, 62, 255);
    private static readonly Color32 RoyalBlue = new(24, 78, 186, 255);
    private static readonly Color32 ElectricCyan = new(96, 206, 255, 255);
    private static readonly Color32 IceHighlight = new(184, 242, 255, 255);
    private static readonly Color32 FlashTint = new(175, 232, 255, 255);
    private static readonly Color32 ScanlineTint = new(230, 250, 255, 255);
    private static readonly Color32 IconShadowColor = new(8, 12, 22, 165);

    private readonly struct EdgeSample
    {
        internal readonly int PixelIndex;
        internal readonly float U;
        internal readonly float V;
        internal readonly float EdgeWeight;
        internal readonly float CornerWeight;

        internal EdgeSample(int pixelIndex, float u, float v, float edgeWeight, float cornerWeight)
        {
            PixelIndex = pixelIndex;
            U = u;
            V = v;
            EdgeWeight = edgeWeight;
            CornerWeight = cornerWeight;
        }
    }

    private enum DockPhase
    {
        Hidden,
        FlyingToTop,
        DockedTop,
        ReturningToRing,
    }

    private readonly RectTransform canvasRect;
    private readonly DslAbilitySpec spec;
    private readonly Action onTopButtonClicked;
    private readonly Func<Vector2?> getRingTargetWorldPos;

    private readonly GameObject root;
    private readonly RectTransform rootRect;
    private readonly RawImage mistImage;
    private readonly Texture2D mistTexture;
    private readonly Color32[] mistPixels;
    private readonly EdgeSample[] edgeSamples;
    private readonly DslSensor core, elder;
    private readonly AudioSource sensor;
    private DslBackdrop? backdrop;
    private float scanTime;
    private Vector2 scanSize;

    private readonly Image flashImage;
    private readonly RectTransform scanTopRect;
    private readonly Image scanTopImage;
    private readonly RectTransform scanBottomRect;
    private readonly Image scanBottomImage;

    private readonly GameObject dockRoot;
    private readonly RectTransform dockRect;
    private readonly Image dockPulseImage;
    private readonly Image dockArcImage;
    private readonly Image dockDiscImage;
    private readonly Image dockRimImage;
    private readonly Image dockIconImage;

    private DockPhase dockPhase = DockPhase.Hidden;
    private bool active;
    private bool hovered;
    private float auraAlpha;
    private float mistTime;
    private float mistAccum;
    private float flightElapsed;
    private Vector2 flightStartPos;
    private float arcAngle;
    private float pulseTimer;
    private float flashRemaining;
    private bool disposed;

    internal bool IsActive => active;
    internal bool IsFloatingNodeVisible => dockPhase != DockPhase.Hidden;
    internal bool IsReturningToRing => dockPhase == DockPhase.ReturningToRing;
    internal float AuraAlpha => auraAlpha;
    internal float FlashRemaining => flashRemaining;
    internal RectTransform? TopDockRect => dockRect;

    internal DslOverseerEffect(
        Canvas canvas,
        DslAbilitySpec spec,
        Action onTopButtonClicked,
        Func<Vector2?> getRingTargetWorldPos)
    {
        this.canvasRect = (RectTransform)canvas.transform;
        this.spec = spec;
        this.onTopButtonClicked = onTopButtonClicked;
        this.getRingTargetWorldPos = getRingTargetWorldPos;

        DslAbilityPanelView.EnsureProceduralSprites();

        root = new GameObject("DSL Overseer Overlay", typeof(RectTransform));
        rootRect = (RectTransform)root.transform;
        rootRect.SetParent(canvasRect, false);
        rootRect.anchorMin = Vector2.zero;
        rootRect.anchorMax = Vector2.one;
        rootRect.offsetMin = Vector2.zero;
        rootRect.offsetMax = Vector2.zero;
        rootRect.SetAsFirstSibling();

        mistTexture = new Texture2D(TexWidth, TexHeight, TextureFormat.RGBA32, false)
        {
            name = "DslOverseerMist",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.DontSave,
        };
        mistPixels = new Color32[TexWidth * TexHeight];
        edgeSamples = BuildEdgeSamples();

        var mistGo = new GameObject("EdgeMist", typeof(RectTransform), typeof(RawImage));
        var mistRect = (RectTransform)mistGo.transform;
        mistRect.SetParent(rootRect, false);
        mistRect.anchorMin = Vector2.zero;
        mistRect.anchorMax = Vector2.one;
        mistRect.offsetMin = Vector2.zero;
        mistRect.offsetMax = Vector2.zero;
        mistImage = mistGo.GetComponent<RawImage>();
        mistImage.texture = mistTexture;
        mistImage.raycastTarget = false;
        mistImage.color = new Color(1f, 1f, 1f, 0f);
        mistImage.enabled = false;
        core = new DslSensor(rootRect, "Core", new Color32(83, 255, 161, 255));
        elder = new DslSensor(rootRect, "Elder", new Color32(255, 80, 87, 255));
        sensor = root.AddComponent<AudioSource>();
        sensor.playOnAwake = false;
        sensor.clip = DslAudio.Sensor;
        sensor.volume = .9f;

        flashImage = CreateStretchImage(rootRect, "ReturnFlash");
        flashImage.color = new Color(1f, 1f, 1f, 0f);
        flashImage.enabled = false;

        scanTopImage = CreateBandImage(rootRect, "ReturnScanTop", out scanTopRect);
        scanBottomImage = CreateBandImage(rootRect, "ReturnScanBottom", out scanBottomRect);

        dockRoot = new GameObject("DSL Overseer Dock", typeof(RectTransform));
        dockRect = (RectTransform)dockRoot.transform;
        dockRect.SetParent(rootRect, false);
        dockRect.anchorMin = new Vector2(0.5f, 0.5f);
        dockRect.anchorMax = new Vector2(0.5f, 0.5f);
        dockRect.pivot = new Vector2(0.5f, 0.5f);
        dockRect.sizeDelta = new Vector2(NodeDiameter, NodeDiameter);

        dockPulseImage = CreateNodeImage(dockRect, "Pulse", DslAbilityPanelView.PulseRingSprite, new Vector2(NodeDiameter + 24f, NodeDiameter + 24f));
        dockPulseImage.enabled = false;

        dockArcImage = CreateNodeImage(dockRect, "ActiveArc", DslAbilityPanelView.ActiveArcSprite, new Vector2(NodeDiameter + 24f, NodeDiameter + 24f));

        dockDiscImage = CreateNodeImage(dockRect, "Disc", DslAbilityPanelView.DiscSprite, new Vector2(NodeDiameter, NodeDiameter));
        dockDiscImage.raycastTarget = true;

        dockRimImage = CreateNodeImage(dockRect, "Rim", DslAbilityPanelView.RimSprite, new Vector2(NodeDiameter, NodeDiameter));

        var iconSprite = DslAbilityPanelView.LoadWhitePixelIcon(spec.IconResource);
        var shadowImage = CreateNodeImage(dockRect, "IconShadow", iconSprite, new Vector2(IconSize, IconSize));
        shadowImage.rectTransform.anchoredPosition = new Vector2(PixelStep, -PixelStep);
        shadowImage.color = IconShadowColor;

        dockIconImage = CreateNodeImage(dockRect, "Icon", iconSprite, new Vector2(IconSize, IconSize));
        dockIconImage.color = Color.white;

        var handler = dockDiscImage.gameObject.AddComponent<TopDockButtonHandler>();
        handler.Bind(this);

        dockRoot.SetActive(false);
        root.SetActive(false);
    }

    internal Vector2 TopDockLocalPosition
    {
        get
        {
            float halfH = canvasRect ? canvasRect.rect.height * 0.5f : 540f;
            return new Vector2(0f, halfH + TopDockOffsetY);
        }
    }

    internal void BeginActive(Vector2? startWorldPos)
    {
        if (disposed) return;
        active = true;
        scanTime = 0f;
        backdrop = WorldGeneration.world.worldGrid.GetComponentInChildren<DslBackdrop>();
        hovered = false;
        pulseTimer = 0.36f;
        flightElapsed = 0f;
        flightStartPos = startWorldPos.HasValue ? WorldToCanvasLocal(startWorldPos.Value) : TopDockLocalPosition;
        dockPhase = startWorldPos.HasValue ? DockPhase.FlyingToTop : DockPhase.DockedTop;

        root.SetActive(true);
        dockRoot.SetActive(true);
        dockRect.anchoredPosition = dockPhase == DockPhase.FlyingToTop ? flightStartPos : TopDockLocalPosition;
        dockRect.localScale = Vector3.one;

        mistImage.enabled = true;
        UpdateMistTexture(mistTime);
    }

    internal void BeginDeactivate(bool returnToRing, bool triggerFlash)
    {
        if (disposed) return;
        active = false;
        core.Hide();
        elder.Hide();
        sensor.Stop();
        hovered = false;

        if (triggerFlash)
        {
            flashRemaining = FlashDuration;
            root.SetActive(true);
        }

        if (returnToRing && dockRoot.activeSelf)
        {
            dockPhase = DockPhase.ReturningToRing;
            flightElapsed = 0f;
            flightStartPos = dockRect.anchoredPosition;
            dockDiscImage.raycastTarget = false;
        }
        else
        {
            dockPhase = DockPhase.Hidden;
            dockRoot.SetActive(false);
        }
    }

    internal void Tick(float unscaledDt)
    {
        if (disposed || !root) return;

        bool paused = PauseHandler.paused;

        float targetAura = active ? 1f : 0f;
        float speed = active ? AuraFadeInSpeed : AuraFadeOutSpeed;
        auraAlpha = Mathf.MoveTowards(auraAlpha, targetAura, unscaledDt * speed);

        if (auraAlpha > 0.002f)
        {
            if (!root.activeSelf) root.SetActive(true);
            mistImage.enabled = true;
            mistImage.color = new Color(1f, 1f, 1f, Utils.OutCubic(auraAlpha));
            if (!paused)
            {
                if (active) Scan(unscaledDt);
                mistTime += unscaledDt;
                mistAccum += unscaledDt;
                if (mistAccum >= MistUpdateInterval)
                {
                    mistAccum %= MistUpdateInterval;
                    UpdateMistTexture(mistTime);
                }
            }
        }
        else if (mistImage.enabled)
        {
            mistImage.enabled = false;
        }

        if (flashRemaining > 0f)
        {
            flashRemaining = Mathf.Max(0f, flashRemaining - unscaledDt);
            UpdateFlashVisuals();
        }
        else if (flashImage.enabled)
        {
            flashImage.enabled = false;
            scanTopImage.enabled = false;
            scanBottomImage.enabled = false;
        }

        UpdateDockNode(unscaledDt, paused);

        if (!active && auraAlpha <= 0.002f && flashRemaining <= 0f && dockPhase == DockPhase.Hidden)
        {
            if (root.activeSelf) root.SetActive(false);
        }
    }

    internal void HandleTopButtonPointerEnter() => hovered = true;
    internal void HandleTopButtonPointerExit() => hovered = false;

    internal void HandleTopButtonClick()
    {
        if (disposed || !active || PauseHandler.paused) return;
        onTopButtonClicked();
    }

    internal void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (root) UnityEngine.Object.Destroy(root);
        if (mistTexture) UnityEngine.Object.Destroy(mistTexture);
        core.Dispose();
        elder.Dispose();
    }

    private void UpdateDockNode(float unscaledDt, bool paused)
    {
        if (dockPhase == DockPhase.Hidden) return;

        if (dockPhase == DockPhase.FlyingToTop)
        {
            flightElapsed += unscaledDt;
            float t = Mathf.Clamp01(flightElapsed / FlyToTopDuration);
            float ease = Utils.OutCubic(t);
            dockRect.anchoredPosition = Vector2.LerpUnclamped(flightStartPos, TopDockLocalPosition, ease);
            dockRect.localScale = Vector3.one * Mathf.Lerp(1.06f, 0.94f, ease);
            dockDiscImage.raycastTarget = t >= 0.45f;
            if (t >= 1f)
            {
                dockPhase = DockPhase.DockedTop;
                dockDiscImage.raycastTarget = true;
            }
        }
        else if (dockPhase == DockPhase.DockedTop)
        {
            dockRect.anchoredPosition = TopDockLocalPosition;
            float hoverScale = hovered && !paused ? 1.02f : 0.94f;
            dockRect.localScale = Vector3.Lerp(dockRect.localScale, Vector3.one * hoverScale, Mathf.Clamp01(unscaledDt * 14f));
            dockDiscImage.raycastTarget = !paused;
        }
        else if (dockPhase == DockPhase.ReturningToRing)
        {
            Vector2? target = getRingTargetWorldPos();
            if (!target.HasValue)
            {
                dockPhase = DockPhase.Hidden;
                dockRoot.SetActive(false);
                return;
            }

            flightElapsed += unscaledDt;
            float t = Mathf.Clamp01(flightElapsed / ReturnFlightDuration);
            float ease = Utils.OutCubic(t);
            dockRect.anchoredPosition = Vector2.LerpUnclamped(flightStartPos, WorldToCanvasLocal(target.Value), ease);
            dockRect.localScale = Vector3.one * Mathf.Lerp(0.94f, 1f, ease);
            if (t >= 1f)
            {
                dockPhase = DockPhase.Hidden;
                dockRoot.SetActive(false);
                return;
            }
        }

        if (!paused) arcAngle = (arcAngle - unscaledDt * 42f) % 360f;
        bool showActiveStyle = dockPhase != DockPhase.ReturningToRing;

        float breathe = 0.92f + 0.08f * Mathf.Sin(Time.unscaledTime * 5f);
        Color baseColor = showActiveStyle ? (Color)spec.ThemeColor : (Color)spec.StandbyColor;
        if (hovered && showActiveStyle && !paused) baseColor = Color.Lerp(baseColor, (Color)spec.HoverColor, 0.55f);
        dockDiscImage.color = new Color(baseColor.r * breathe, baseColor.g * breathe, baseColor.b * breathe, 1f);
        dockRimImage.color = showActiveStyle
            ? Color.Lerp(spec.ThemeColor, Color.white, hovered && !paused ? 0.68f : 0.42f)
            : Color.Lerp(spec.StandbyColor, spec.ThemeColor, 0.45f);
        dockIconImage.color = Color.white;

        dockArcImage.enabled = showActiveStyle;
        if (showActiveStyle)
        {
            dockArcImage.rectTransform.localRotation = Quaternion.Euler(0f, 0f, arcAngle);
            Color ac = Color.Lerp(spec.ThemeColor, IceHighlight, 0.4f);
            ac.a = 0.88f;
            dockArcImage.color = ac;
        }

        if (pulseTimer > 0f)
        {
            pulseTimer = Mathf.Max(0f, pulseTimer - unscaledDt);
            float p = 1f - pulseTimer / 0.36f;
            dockPulseImage.enabled = true;
            dockPulseImage.rectTransform.localScale = Vector3.one * Mathf.Lerp(0.95f, 1.48f, Utils.OutCubic(p));
            Color pc = Color.Lerp(spec.ThemeColor, IceHighlight, 0.65f);
            pc.a = (1f - p) * (1f - p);
            dockPulseImage.color = pc;
        }
        else
        {
            dockPulseImage.enabled = false;
        }
    }

    private void UpdateFlashVisuals()
    {
        float elapsed = FlashDuration - flashRemaining;
        float norm = Mathf.Clamp01(elapsed / FlashDuration);
        float alpha = elapsed < 0.035f
            ? Mathf.Lerp(0.18f, 0.44f, elapsed / 0.035f)
            : 0.44f * (1f - (elapsed - 0.035f) / (FlashDuration - 0.035f)) * (1f - (elapsed - 0.035f) / (FlashDuration - 0.035f));

        flashImage.enabled = alpha > 0.004f;
        Color fc = FlashTint;
        fc.a = alpha;
        flashImage.color = fc;

        float scanAlpha = Mathf.Clamp01(1f - norm * 1.45f) * 0.72f;
        bool showScan = scanAlpha > 0.01f;
        scanTopImage.enabled = showScan;
        scanBottomImage.enabled = showScan;
        if (showScan)
        {
            float halfH = canvasRect ? canvasRect.rect.height * 0.5f : 540f;
            float offsetY = Mathf.Lerp(halfH * 0.92f, halfH * 0.08f, Utils.OutCubic(norm));
            scanTopRect.anchoredPosition = new Vector2(0f, offsetY);
            scanBottomRect.anchoredPosition = new Vector2(0f, -offsetY);
            Color sc = ScanlineTint;
            sc.a = scanAlpha;
            scanTopImage.color = sc;
            scanBottomImage.color = sc;
        }
    }

    private void Scan(float dt)
    {
        scanTime += dt;
        if (scanTime < 1f) return;
        var camera = Camera.main;
        Vector2 centre = camera.transform.position;
        float scale = rootRect.rect.height / 360f;
        scanSize = rootRect.rect.size / scale;
        bool pulse = core.Track(backdrop ? backdrop!.NearestCore(centre) : null, camera, scanSize, dt);
        pulse |= elder.Track(DslSensor.NearestElder(centre), camera, scanSize, dt);
        core.Place(scanSize, scale);
        elder.Place(scanSize, scale, core);
        if (pulse) sensor.PlayOneShot(sensor.clip);
    }

    private void UpdateMistTexture(float t)
    {
        float driftA = t * 0.34f;
        float driftB = t * 0.58f;
        float breathe = 0.94f + 0.06f * Mathf.Sin(t * 1.65f);

        for (int i = 0; i < edgeSamples.Length; ++i)
        {
            ref readonly EdgeSample s = ref edgeSamples[i];

            float n1 = ValueNoise(s.U * 5.2f + driftA, s.V * 3.4f - driftA * 0.65f);
            float n2 = ValueNoise(s.U * 10.5f - driftB * 0.75f + 13.7f, s.V * 7.2f + driftB * 0.55f + 4.3f);
            float wisp = n1 * 0.65f + n2 * 0.35f;

            float localMask = Mathf.Clamp01(s.EdgeWeight * (0.68f + 0.58f * wisp) + s.CornerWeight * (0.28f + 0.22f * n1));
            float smooth = localMask * localMask * (3f - 2f * localMask);
            float alpha = Mathf.Clamp01(smooth * 0.84f * breathe);

            float outerDepth = Mathf.Clamp01((s.EdgeWeight - 0.52f) * 2.1f);
            float ridge = Mathf.Clamp01(Mathf.Pow(wisp, 1.55f) * (1.05f - outerDepth * 0.52f) + s.CornerWeight * n2 * 0.28f);

            float blend = Mathf.Clamp01(.35f + wisp * .7f - outerDepth * .25f);
            Color Palette(Color32 dark, Color32 mid, Color32 light, Color32 ice)
            {
                var color = Color.Lerp(dark, mid, blend);
                color = Color.Lerp(color, light, ridge * .78f);
                return ridge > .68f ? Color.Lerp(color, ice, (ridge - .68f) * 1.45f) : color;
            }

            Color c = Palette(DeepNavy, RoyalBlue, ElectricCyan, IceHighlight);
            Vector2 point = new(s.U * scanSize.x, s.V * scanSize.y);
            float green = core.Influence(point), red = elder.Influence(point);
            if (green + red > 0f)
            {
                Color g = Palette(new(2, 56, 34, 255), new(10, 209, 103, 255), new(94, 255, 173, 255), new(193, 255, 212, 255));
                Color r = Palette(new(69, 5, 18, 255), new(229, 27, 44, 255), new(255, 95, 83, 255), new(255, 206, 197, 255));
                c = Color.Lerp(c, Color.Lerp(g, r, red / (green + red)), green + red);
            }

            mistPixels[s.PixelIndex] = new Color32(
                (byte)Mathf.Clamp(Mathf.RoundToInt(c.r * 255f), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(c.g * 255f), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(c.b * 255f), 0, 255),
                (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255));
        }

        mistTexture.SetPixels32(mistPixels);
        mistTexture.Apply(false, false);
    }

    private static EdgeSample[] BuildEdgeSamples()
    {
        var list = new System.Collections.Generic.List<EdgeSample>(TexWidth * TexHeight / 2);
        for (int y = 0; y < TexHeight; ++y)
        {
            float v = (y + 0.5f) / TexHeight;
            float dy = Mathf.Min(v, 1f - v);
            for (int x = 0; x < TexWidth; ++x)
            {
                float u = (x + 0.5f) / TexWidth;
                float dx = Mathf.Min(u, 1f - u);

                float sideBand = Mathf.Clamp01(1f - dx / 0.115f);
                float vertBand = Mathf.Clamp01(1f - dy / 0.135f);
                float cornerDist = Mathf.Sqrt((dx / 0.25f) * (dx / 0.25f) + (dy / 0.29f) * (dy / 0.29f));
                float cornerPocket = Mathf.Clamp01(1f - cornerDist);
                cornerPocket *= cornerPocket;

                float edgeWeight = Mathf.Max(Mathf.Max(sideBand, vertBand), cornerPocket * 0.95f);
                if (edgeWeight <= 0.008f) continue;

                list.Add(new EdgeSample(y * TexWidth + x, u, v, edgeWeight, cornerPocket));
            }
        }
        return list.ToArray();
    }

    private Vector2 WorldToCanvasLocal(Vector2 worldPos)
    {
        if (!canvasRect) return TopDockLocalPosition;
        Vector3 local = canvasRect.InverseTransformPoint(new Vector3(worldPos.x, worldPos.y, 0f));
        return new Vector2(local.x, local.y);
    }

    private static Image CreateStretchImage(RectTransform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        var img = go.GetComponent<Image>();
        img.raycastTarget = false;
        return img;
    }

    private static Image CreateBandImage(RectTransform parent, string name, out RectTransform rect)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = new Vector2(0f, 0.5f);
        rect.anchorMax = new Vector2(1f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(0f, PixelStep * 2f);
        var img = go.GetComponent<Image>();
        img.raycastTarget = false;
        img.enabled = false;
        return img;
    }

    private static Image CreateNodeImage(RectTransform parent, string name, Sprite? sprite, Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = size;
        var img = go.GetComponent<Image>();
        img.sprite = sprite;
        img.raycastTarget = false;
        return img;
    }

    private static float ValueNoise(float x, float y)
    {
        int x0 = Mathf.FloorToInt(x);
        int y0 = Mathf.FloorToInt(y);
        float fx = x - x0;
        float fy = y - y0;
        float ux = fx * fx * (3f - 2f * fx);
        float uy = fy * fy * (3f - 2f * fy);

        float a = Hash01(x0, y0);
        float b = Hash01(x0 + 1, y0);
        float c = Hash01(x0, y0 + 1);
        float d = Hash01(x0 + 1, y0 + 1);
        return Mathf.Lerp(Mathf.Lerp(a, b, ux), Mathf.Lerp(c, d, ux), uy);
    }

    private static float Hash01(int x, int y)
    {
        uint h = (uint)(x * 374761393) ^ (uint)(y * 668265263);
        h = (h ^ (h >> 13)) * 1274126177u;
        h ^= h >> 16;
        return (h & 0xFFFFu) / 65535f;
    }

    private sealed class TopDockButtonHandler : MonoBehaviour,
        IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
    {
        private DslOverseerEffect? owner;

        internal void Bind(DslOverseerEffect effect) => owner = effect;
        public void OnPointerEnter(PointerEventData eventData) => owner?.HandleTopButtonPointerEnter();
        public void OnPointerExit(PointerEventData eventData) => owner?.HandleTopButtonPointerExit();

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left)
                owner?.HandleTopButtonClick();
        }
    }
}