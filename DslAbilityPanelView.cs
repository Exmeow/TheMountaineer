using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.UI;
using static TheMountaineer.DslVisual;

namespace TheMountaineer;

internal enum DslAbilityId
{
    Clock = 0,
    Overseer = 1,
    BulletTime = 2,
}

internal readonly struct DslAbilitySpec
{
    internal readonly DslAbilityId Id;
    internal readonly string Code;
    internal readonly string IconResource;
    internal readonly Color32 ThemeColor;
    internal readonly Color32 StandbyColor;
    internal readonly Color32 HoverColor;

    internal DslAbilitySpec(
        DslAbilityId id,
        string code,
        string iconResource,
        Color32 themeColor,
        Color32 standbyColor,
        Color32 hoverColor)
    {
        Id = id;
        Code = code;
        IconResource = iconResource;
        ThemeColor = themeColor;
        StandbyColor = standbyColor;
        HoverColor = hoverColor;
    }
}

internal enum DslResolutionState
{
    Normal = 0,
    Failed = 1,
    Succeeded = 2,
}

internal interface IDslAbilityHost
{
    float Metadata { get; }
    int DisplayedMetadata { get; }
    bool IsMetadataConsuming { get; }
    bool IsRecharging { get; }
    float Resolution { get; }
    DslResolutionState ResolutionState { get; }
    IReadOnlyList<DslAbilitySpec> UnlockedAbilities { get; }
    bool IsInputLocked { get; }
    float HoldDuration { get; }
    bool IsAbilityActive(DslAbilityId id);
    bool CanActivateAbility(DslAbilityId id);
    void OnHoldStart(DslAbilityId id);
    void OnHoldCancel(DslAbilityId id);
    void OnActivateAbility(DslAbilityId id);
    void OnDeactivateAbility(DslAbilityId id);
}

internal sealed class DslAbilityPanelView
{
    private const float GlassLeftInset = PixelStep * 4f;

    private const float PanelTransitionSpeed = 2.1f;
    private const float DimFactor = 0.75f;
    private const float OrbitRadius = 168f;
    private const float NodeDiameter = 96f;
    private const float IconSize = 48f;
    private const int CutoutBit = 1 << 6;

    private static readonly Color32 DividerColor = new(56, 178, 194, 210);
    private static readonly Color32 DividerActiveColor = new(135, 248, 255, 245);
    private static readonly Color32 MetadataColor = new(92, 245, 255, 255);
    private static readonly Color32 MetadataWarnColor = new(255, 196, 86, 255);
    private static readonly Color32 ResolutionSuccessColor = new(92, 245, 138, 255);
    private const int ResolutionBarSlots = 17;
    internal const string PanelTooltipTitle = "\u200B";
    internal static string PanelTooltipDesc => StoryText.Get("panel");
    private static readonly Color32 PressedFaceTint = new(176, 214, 224, 255);

    private static readonly Color32 OrbitRingColor = new(74, 212, 228, 86);
    private static readonly Color32 DisabledDiscColor = new(54, 58, 64, 235);
    private static readonly Color32 DisabledRimColor = new(104, 112, 122, 200);
    private static readonly Color32 DisabledIconColor = new(165, 172, 180, 175);
    private static readonly Color32 IconShadowColor = new(12, 10, 8, 150);

    private static readonly AccessTools.FieldRef<WoundView, List<GameObject>> IconObjField =
        AccessTools.FieldRefAccess<WoundView, List<GameObject>>("iconObj");

    private static readonly Dictionary<string, Sprite> WhiteIconCache = new();
    private static Sprite? discSprite;
    private static Sprite? rimSprite;
    private static Sprite? chargeRingSprite;
    private static Sprite? activeArcSprite;
    private static Sprite? orbitRingSprite;
    private static Sprite? pulseRingSprite;
    private static Sprite? nodeCutoutSprite;
    private static Material? cutoutWriteMaterial;
    private static Material? orbitRingStencilMaterial;
    private static Material? cutoutClearMaterial;

    private readonly WoundView woundView;
    private readonly Transform limbParent;
    private readonly RectTransform timerRect;
    private readonly RectTransform moduleRect;
    private readonly Image moduleFace;
    private readonly TextMeshProUGUI moduleLabel;
    private readonly Color baseModuleFaceColor;
    private readonly IDslAbilityHost host;

    private readonly TextMeshProUGUI metadataText;
    private readonly TextMeshProUGUI resolutionBarText;
    private readonly Image dividerImage;
    private readonly ModuleButtonHandler moduleButton;
    private readonly UITooltip moduleTooltip;
    private readonly GameObject overlayRoot;
    private readonly RectTransform overlayRect;
    private readonly RectTransform cutoutLayer;
    private readonly Image orbitRingImage;

    private readonly List<AbilityNodeView> nodes = new();
    private readonly HashSet<Graphic> dimmedGraphics = new();
    private readonly List<Graphic> scratchGraphics = new();

    private bool panelTargetOpen;
    private float panelProgress;
    private bool limbsHidden;
    private bool modulePressed;
    private bool chromeAllowed = true;
    private float metadataWarnTimer;
    private int lastDisplayedMetadata = int.MinValue;
    private bool lastDotHidden;
    private bool lastRowHidden;
    internal bool IsDropTarget(GameObject target) => chromeAllowed && moduleRect && moduleRect.gameObject.activeInHierarchy && target.transform.IsChildOf(moduleRect);
    private int lastUnlockedSignature = -1;
    private bool resolutionBarExternalOverride;

    private AbilityNodeView? hoveredNode;
    private AbilityNodeView? holdingNode;
    private float holdElapsed;

    internal bool IsOpen => panelTargetOpen;
    internal bool IsVisible => panelProgress > 0.001f;
    internal float Progress => panelProgress;

    internal DslAbilityPanelView(
        WoundView woundView,
        RectTransform timerRect,
        RectTransform moduleRect,
        Image moduleFace,
        TextMeshProUGUI moduleLabel,
        Color baseModuleFaceColor,
        IDslAbilityHost host)
    {
        this.woundView = woundView;
        limbParent = woundView.limbImages[0].transform.parent;
        this.timerRect = timerRect;
        this.moduleRect = moduleRect;
        this.moduleFace = moduleFace;
        this.moduleLabel = moduleLabel;
        this.baseModuleFaceColor = baseModuleFaceColor;
        this.host = host;

        EnsureProceduralSprites();

        metadataText = CreateMetadataLabel(moduleRect, moduleLabel);
        dividerImage = CreateDivider(moduleRect, moduleLabel);

        int barIndex = woundView.timeTextBar.transform.GetSiblingIndex();
        resolutionBarText = moduleRect.GetChild(barIndex).GetComponent<TextMeshProUGUI>();
        resolutionBarText.gameObject.SetActive(true);
        resolutionBarText.raycastTarget = false;
        resolutionBarText.color = Color.white;

        moduleFace.raycastTarget = true;
        moduleButton = moduleRect.gameObject.GetComponent<ModuleButtonHandler>()
            ?? moduleRect.gameObject.AddComponent<ModuleButtonHandler>();
        moduleButton.Bind(this);

        moduleTooltip = moduleRect.gameObject.GetComponent<UITooltip>()
            ?? moduleRect.gameObject.AddComponent<UITooltip>();
        moduleTooltip.skipLocale = true;
        moduleTooltip.tipName = PanelTooltipTitle;
        moduleTooltip.tipDesc = PanelTooltipDesc;
        overlayRoot = new GameObject("DSL Ability Panel", typeof(RectTransform));
        overlayRect = (RectTransform)overlayRoot.transform;
        overlayRect.SetParent(woundView.transform, false);
        overlayRect.anchorMin = new Vector2(0.5f, 0.5f);
        overlayRect.anchorMax = new Vector2(0.5f, 0.5f);
        overlayRect.pivot = new Vector2(0.5f, 0.5f);
        overlayRect.anchoredPosition = ComputeLimbCenter(woundView);
        overlayRect.sizeDelta = new Vector2(OrbitRadius * 2.8f, OrbitRadius * 2.8f);

        cutoutLayer = (RectTransform)new GameObject("CutoutLayer", typeof(RectTransform)).transform;
        cutoutLayer.SetParent(overlayRect, false);
        cutoutLayer.sizeDelta = overlayRect.sizeDelta;
        orbitRingImage = CreatePixelImage(overlayRect, "OrbitRing", orbitRingSprite!, new Vector2(OrbitRadius * 2f + 12f, OrbitRadius * 2f + 12f));
        orbitRingImage.material = orbitRingStencilMaterial;
        orbitRingImage.maskable = false;

        var clear = CreateSolidImage(overlayRect, "CutoutClear", Vector2.one * (OrbitRadius + NodeDiameter) * 2f, out _);
        clear.material = cutoutClearMaterial;
        clear.maskable = false;

        overlayRoot.SetActive(false);
        RefreshMetadataText(force: true);
        SyncUnlockedNodes();
    }

    internal TextMeshProUGUI ResolutionBarText => resolutionBarText;

    internal void SetResolutionBarExternalOverride(bool external) => resolutionBarExternalOverride = external;

    internal void SetChromeAllowed(bool allowed)
    {
        chromeAllowed = allowed;
        ApplyModuleElementVisibility();
    }

    private DslAbilityId? suppressedNode;

    internal void OpenImmediate()
    {
        panelTargetOpen = true;
        panelProgress = 1f;
        Tick(0f);
    }

    internal Vector2? GetNodeWorldPosition(DslAbilityId id)
    {
        foreach (var node in nodes)
            if (node.Spec.Id == id) return node.Rect.position;
        return null;
    }

    internal void SetSuppressedNode(DslAbilityId? id)
    {
        if (suppressedNode == id) return;
        suppressedNode = id;
        foreach (var node in nodes)
        {
            bool visible = node.Spec.Id != id;
            node.Root.SetActive(visible);
            node.Cutout.enabled = visible && panelProgress > 0.001f;
        }
    }
    internal void OnHealthPanelClosed()
    {
        CancelHold(notifyHost: true);
        modulePressed = false;
        panelTargetOpen = false;
        panelProgress = 0f;
        hoveredNode = null;

        if (overlayRoot) overlayRoot.SetActive(false);
        RestoreDimmedGraphics();
        if (limbsHidden) SetLimbsHidden(false, resetFadeIn: false);
        ApplyModuleElementVisibility();
    }

    internal void Tick(float unscaledDt)
    {
        if (!woundView || !moduleRect) return;

        if (!woundView.gameObject.activeInHierarchy)
        {
            if (panelProgress > 0f || panelTargetOpen || limbsHidden || modulePressed || holdingNode != null)
                OnHealthPanelClosed();
            return;
        }

        if (host.IsInputLocked && (panelTargetOpen || modulePressed || holdingNode != null))
        {
            CancelHold(notifyHost: true);
            modulePressed = false;
            panelTargetOpen = false;
        }

        RefreshMetadataText(force: false);
        SyncUnlockedNodes();

        if (metadataWarnTimer > 0f)
            metadataWarnTimer = Mathf.Max(0f, metadataWarnTimer - unscaledDt);

        float target = panelTargetOpen ? 1f : 0f;
        float previous = panelProgress;
        panelProgress = Mathf.MoveTowards(panelProgress, target, unscaledDt * PanelTransitionSpeed);

        if (panelProgress > 0.001f)
        {
            if (!overlayRoot.activeSelf)
            {
                overlayRect.anchoredPosition = ComputeLimbCenter(woundView);
                overlayRoot.SetActive(true);
            }
            if (!limbsHidden) SetLimbsHidden(true, resetFadeIn: false);
            else KeepLimbsSuppressed();

            ApplyUiDimming(Utils.InOutCubic(panelProgress));
            UpdateOverlayVisuals(unscaledDt);
        }
        else
        {
            if (previous > 0.001f || overlayRoot.activeSelf)
            {
                CancelHold(notifyHost: true);
                overlayRoot.SetActive(false);
                RestoreDimmedGraphics();
                if (limbsHidden) SetLimbsHidden(false, resetFadeIn: true);
            }
        }

        UpdateModuleChromeVisuals();
    }

    internal void Dispose()
    {
        OnHealthPanelClosed();
        if (overlayRoot) UnityEngine.Object.Destroy(overlayRoot);
        if (metadataText) UnityEngine.Object.Destroy(metadataText.gameObject);
        if (dividerImage) UnityEngine.Object.Destroy(dividerImage.gameObject);
        if (moduleButton) UnityEngine.Object.Destroy(moduleButton);
        if (moduleTooltip) UnityEngine.Object.Destroy(moduleTooltip);
    }

    internal void HandleModulePointerDown()
    {
        if (host.IsInputLocked) return;
        modulePressed = true;
        ApplyModuleElementVisibility();
    }

    internal void HandleModulePointerUp(PointerEventData eventData)
    {
        if (!modulePressed) return;
        modulePressed = false;
        ApplyModuleElementVisibility();

        if (host.IsInputLocked) return;
        if (RectTransformUtility.RectangleContainsScreenPoint(moduleRect, eventData.position, eventData.pressEventCamera))
        {
            panelTargetOpen = !panelTargetOpen;
            if (!panelTargetOpen) CancelHold(notifyHost: true);
            if (PlayerCamera.main)
                PlayerCamera.main.PlayUISound(PlayerCamera.UISoundType.MiniClick, 0.85f);
        }
    }

    internal void HandleNodePointerEnter(AbilityNodeView node)
    {
        hoveredNode = node;
    }

    internal void HandleNodePointerExit(AbilityNodeView node)
    {
        if (hoveredNode == node) hoveredNode = null;
        if (holdingNode == node) CancelHold(notifyHost: true);
    }

    internal void HandleNodePointerDown(AbilityNodeView node)
    {
        if (!panelTargetOpen || host.IsInputLocked) return;

        if (host.IsAbilityActive(node.Spec.Id))
        {
            node.TriggerDeactivateFlash();
            host.OnDeactivateAbility(node.Spec.Id);
            return;
        }

        if (!host.CanActivateAbility(node.Spec.Id))
        {
            node.TriggerRejectShake();
            metadataWarnTimer = 0.45f;
            if (PlayerCamera.main)
                PlayerCamera.main.PlayUISound(PlayerCamera.UISoundType.MiniClick, 0.55f);
            return;
        }

        CancelHold(notifyHost: true);
        holdingNode = node;
        holdElapsed = 0f;
        host.OnHoldStart(node.Spec.Id);
    }

    internal void HandleNodePointerUp(AbilityNodeView node)
    {
        if (holdingNode == node) CancelHold(notifyHost: true);
    }

    private void CancelHold(bool notifyHost)
    {
        if (holdingNode == null) return;
        var prev = holdingNode;
        holdingNode = null;
        holdElapsed = 0f;
        prev.SetChargeProgress(0f);
        if (notifyHost) host.OnHoldCancel(prev.Spec.Id);
    }

    private void RefreshMetadataText(bool force)
    {
        int displayed = Mathf.Max(0, host.DisplayedMetadata);
        bool recharging = host.IsRecharging;
        bool low = Mathf.Sin(Time.unscaledTime * 18f) <= 0f;
        bool rowHidden = recharging && low;
        bool dotHidden = !recharging && host.IsMetadataConsuming && low;
        if (!force && displayed == lastDisplayedMetadata && dotHidden == lastDotHidden && rowHidden == lastRowHidden) return;
        lastRowHidden = rowHidden;
        lastDisplayedMetadata = displayed;
        lastDotHidden = dotHidden;
        if (metadataText)
        {
            string label = StoryText.Format("metadataDisplay", displayed, StoryText.Get("metadata"),
                dotHidden ? "<alpha=#00>" : "", dotHidden ? "</alpha>" : "");
            metadataText.text = rowHidden ? "<alpha=#00>" + label + "</alpha>" : label;
        }
    }

    private void ApplyModuleElementVisibility()
    {
        bool show = chromeAllowed && !modulePressed;
        if (metadataText) metadataText.enabled = show;
        if (dividerImage) dividerImage.enabled = show;
        if (resolutionBarText) resolutionBarText.enabled = show;
        if (moduleLabel && chromeAllowed) moduleLabel.enabled = !modulePressed;

        if (moduleFace && chromeAllowed)
            moduleFace.color = modulePressed ? MultiplyColor(baseModuleFaceColor, PressedFaceTint) : baseModuleFaceColor;
    }

    private void UpdateModuleChromeVisuals()
    {
        if (!chromeAllowed) return;
        if (modulePressed)
        {
            ApplyModuleElementVisibility();
            return;
        }

        bool vanillaFlashHigh = Mathf.Sin(Time.unscaledTime * 20f) > 0f;
        Color critRed = woundView && woundView.critTextColor.a > 0.01f ? woundView.critTextColor : Color.red;

        if (metadataText)
        {
            metadataText.enabled = true;
            bool exhaustedInPanel = host.DisplayedMetadata <= 0 && (panelTargetOpen || panelProgress > 0.001f);
            if (exhaustedInPanel)
            {
                Color c = vanillaFlashHigh ? critRed : (Color)MetadataColor;
                c.a = 1f;
                metadataText.color = c;
            }
            else if (metadataWarnTimer > 0f)
            {
                float flash = Mathf.PingPong(metadataWarnTimer * 18f, 1f);
                metadataText.color = Color32.Lerp(MetadataColor, MetadataWarnColor, flash);
            }
            else
            {
                metadataText.color = MetadataColor;
            }
        }

        float res = Mathf.Clamp01(host.Resolution);
        int filled = res <= 0f ? 0 : Mathf.Clamp(Mathf.RoundToInt(res * ResolutionBarSlots), 1, ResolutionBarSlots);
        var state = host.ResolutionState;
        resolutionBarText.text = state == DslResolutionState.Succeeded
            ? new string('X', ResolutionBarSlots)
            : (filled > 0 ? new string('X', filled) : string.Empty);

        resolutionBarText.enabled = true;
        if (!resolutionBarExternalOverride)
        {
            switch (state)
            {
                case DslResolutionState.Failed:
                    Color failColor = critRed;
                    failColor.a = vanillaFlashHigh ? 1f : 0f;
                    resolutionBarText.color = failColor;
                    break;
                case DslResolutionState.Succeeded:
                    resolutionBarText.color = ResolutionSuccessColor;
                    break;
                default:
                    resolutionBarText.color = Color.white;
                    break;
            }
        }

        if (dividerImage)
        {
            dividerImage.enabled = true;
            float pulse = panelTargetOpen ? 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 5f) : 0f;
            dividerImage.color = Color32.Lerp(DividerColor, DividerActiveColor, pulse);
        }

        if (moduleLabel) moduleLabel.enabled = true;
        if (moduleFace) moduleFace.color = baseModuleFaceColor;
    }

    private void SyncUnlockedNodes()
    {
        var unlocked = host.UnlockedAbilities;
        int sig = unlocked.Count;
        for (int i = 0; i < unlocked.Count; ++i) sig = sig * 31 + (int)unlocked[i].Id + 1;
        if (sig == lastUnlockedSignature) return;
        lastUnlockedSignature = sig;

        CancelHold(notifyHost: true);
        hoveredNode = null;
        for (int i = 0; i < nodes.Count; ++i)
        {
            if (nodes[i].Cutout) UnityEngine.Object.Destroy(nodes[i].Cutout.gameObject);
            if (nodes[i].Root) UnityEngine.Object.Destroy(nodes[i].Root);
        }
        nodes.Clear();

        for (int i = 0; i < unlocked.Count; ++i)
            nodes.Add(new AbilityNodeView(overlayRect, unlocked[i], this));
    }

    private void UpdateOverlayVisuals(float unscaledDt)
    {
        float openAlpha = Utils.InOutCubic(panelProgress);
        float ringScale = 0.65f + 0.35f * Utils.OutCubic(panelProgress);
        float radial = OrbitRadius * ringScale;

        orbitRingImage.rectTransform.localScale = Vector3.one * ringScale;
        Color ringColor = OrbitRingColor;
        ringColor.a *= openAlpha;
        orbitRingImage.color = ringColor;


        if (holdingNode != null)
        {
            if (!panelTargetOpen || !host.CanActivateAbility(holdingNode.Spec.Id))
            {
                CancelHold(notifyHost: true);
            }
            else
            {
                float holdDuration = Mathf.Max(0.15f, host.HoldDuration);
                holdElapsed += unscaledDt;
                float charge = Mathf.Clamp01(holdElapsed / holdDuration);
                holdingNode.SetChargeProgress(charge);

                if (holdElapsed >= holdDuration)
                {
                    var activated = holdingNode;
                    holdingNode = null;
                    holdElapsed = 0f;
                    activated.SetChargeProgress(0f);
                    activated.TriggerActivateBurst();
                    host.OnActivateAbility(activated.Spec.Id);
                }
            }
        }

        int count = nodes.Count;
        for (int i = 0; i < count; ++i)
        {
            var node = nodes[i];
            if (node.Spec.Id == suppressedNode)
            {
                node.Root.SetActive(false);
                node.Cutout.enabled = false;
            }
            float angleDeg = 90f - (360f / Mathf.Max(1, count)) * i;
            float rad = angleDeg * Mathf.Deg2Rad;
            Vector2 dir = new(Mathf.Cos(rad), Mathf.Sin(rad));

            float stagger = count > 1 ? i * 0.08f : 0f;
            float localP = Mathf.Clamp01((panelProgress - stagger * 0.5f) / Mathf.Max(0.2f, 1f - stagger * 0.5f));
            float scale = 0.58f + 0.42f * Utils.InOutQuint(localP);
            float alpha = Utils.InOutCubic(localP);

            bool active = host.IsAbilityActive(node.Spec.Id);
            bool canActivate = active || host.CanActivateAbility(node.Spec.Id);
            bool isHovered = hoveredNode == node;
            bool isHolding = holdingNode == node;

            node.UpdateVisuals(dir * radial, scale, alpha, active, canActivate, isHovered, isHolding, unscaledDt);
        }

    }

    private void SetLimbsHidden(bool hidden, bool resetFadeIn)
    {
        limbsHidden = hidden;
        limbParent.gameObject.SetActive(!hidden);

        if (woundView.specialUseButton && hidden)
            woundView.specialUseButton.SetActive(false);

        SetGeneratedIconsActive(!hidden);

        if (!hidden && resetFadeIn)
        {
            woundView.timeOpen = 0f;
            woundView.UpdateView();
        }
    }

    private void KeepLimbsSuppressed()
    {
        if (limbParent.gameObject.activeSelf) limbParent.gameObject.SetActive(false);

        if (woundView.specialUseButton && woundView.specialUseButton.activeSelf)
            woundView.specialUseButton.SetActive(false);

        SetGeneratedIconsActive(false);
    }

    private void SetGeneratedIconsActive(bool active)
    {
        var icons = IconObjField(woundView);
        for (int i = 0; i < icons.Count; ++i)
            if (icons[i] && icons[i].activeSelf != active)
                icons[i].SetActive(active);
    }

    private void ApplyUiDimming(float t)
    {
        float factor = Mathf.Lerp(1f, DimFactor, Mathf.Clamp01(t));
        Color tint = new(factor, factor, factor, 1f);

        scratchGraphics.Clear();
        woundView.GetComponentsInChildren(true, scratchGraphics);
        for (int i = 0; i < scratchGraphics.Count; ++i)
        {
            var g = scratchGraphics[i];
            if (!g) continue;
            var tr = g.transform;
            if (tr.IsChildOf(moduleRect) || tr.IsChildOf(timerRect) || tr.IsChildOf(overlayRect)) continue;
            if (tr.IsChildOf(limbParent)) continue;

            g.canvasRenderer.SetColor(tint);
            dimmedGraphics.Add(g);
        }
    }

    private void RestoreDimmedGraphics()
    {
        if (dimmedGraphics.Count == 0) return;
        foreach (var g in dimmedGraphics)
            if (g) g.canvasRenderer.SetColor(Color.white);
        dimmedGraphics.Clear();
    }

    private static Vector2 ComputeLimbCenter(WoundView view)
    {
        Vector2 sum = Vector2.zero;
        foreach (var image in view.limbImages)
            sum += (Vector2)view.transform.InverseTransformPoint(image.rectTransform.position);
        Vector2 center = sum / view.limbImages.Length;
        return new Vector2(Mathf.Round(center.x / PixelStep) * PixelStep, Mathf.Round(center.y / PixelStep) * PixelStep);
    }

    private static TextMeshProUGUI CreateMetadataLabel(RectTransform module, TextMeshProUGUI template)
    {
        var go = UnityEngine.Object.Instantiate(template.gameObject, module, false);
        go.name = "DSL Metadata";
        var rect = (RectTransform)go.transform;
        rect.anchorMin = template.rectTransform.anchorMin;
        rect.anchorMax = template.rectTransform.anchorMax;
        rect.pivot = template.rectTransform.pivot;
        rect.localScale = template.rectTransform.localScale;
        rect.sizeDelta = new Vector2(138f, template.rectTransform.sizeDelta.y);
        rect.anchoredPosition = new Vector2(
            -module.rect.width * 0.5f + GlassLeftInset + 78f,
            template.rectTransform.anchoredPosition.y);

        var text = go.GetComponent<TextMeshProUGUI>();
        text.raycastTarget = false;
        text.alignment = TextAlignmentOptions.BottomLeft;
        text.color = MetadataColor;
        text.text = StoryText.Format("metadataDisplay",0,StoryText.Get("metadata"),"","");
        return text;
    }

    private static Image CreateDivider(RectTransform module, TextMeshProUGUI template)
    {
        const float dividerHeight = PixelStep * 5f;
        var go = new GameObject("DSL Divider", typeof(RectTransform), typeof(Image));
        var rect = (RectTransform)go.transform;
        rect.SetParent(module, false);
        rect.anchorMin = template.rectTransform.anchorMin;
        rect.anchorMax = template.rectTransform.anchorMax;
        rect.pivot = template.rectTransform.pivot;
        rect.localScale = template.rectTransform.localScale;

        template.ForceMeshUpdate(true, true);
        Bounds bounds = template.textBounds;
        float dividerX;
        float dividerY;
        if (bounds.size.x > 0.5f && bounds.size.y > 0.5f)
        {
            dividerX = Mathf.Round((template.rectTransform.anchoredPosition.x + bounds.min.x - PixelStep * 4f) / PixelStep) * PixelStep;
            dividerY = template.rectTransform.anchoredPosition.y + bounds.center.y - PixelStep * 0.5f;
        }
        else
        {
            float textWidth = template.GetPreferredValues(DslIntrusionEffect.TargetText).x;
            float rightEdge = template.rectTransform.anchoredPosition.x + template.rectTransform.sizeDelta.x * 0.5f;
            dividerX = Mathf.Round((rightEdge - textWidth - PixelStep * 4f) / PixelStep) * PixelStep;
            dividerY = template.rectTransform.anchoredPosition.y - template.rectTransform.sizeDelta.y * 0.5f + dividerHeight * 0.5f;
        }

        rect.anchoredPosition = new Vector2(dividerX, dividerY);
        rect.sizeDelta = new Vector2(PixelStep, dividerHeight);

        var image = go.GetComponent<Image>();
        image.raycastTarget = false;
        image.color = DividerColor;
        return image;
    }


    private static Image CreatePixelImage(RectTransform parent, string name, Sprite sprite, Vector2 size)
    {
        var image = CreateSolidImage(parent, name, size, out _);
        image.sprite = sprite;
        return image;
    }

    internal static Sprite LoadWhitePixelIcon(string resourceName)
    {
        if (WhiteIconCache.TryGetValue(resourceName, out var cached) && cached) return cached;

        using var stream = typeof(DslAbilityPanelView).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidDataException(resourceName);

        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false)
        {
            name = resourceName,
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.DontSave,
        };
        if (!ImageConversion.LoadImage(tex, ms.ToArray(), false))
        {
            UnityEngine.Object.Destroy(tex);
            throw new InvalidDataException($"Unity could not decode {resourceName}.");
        }

        var pixels = tex.GetPixels32();
        for (int i = 0; i < pixels.Length; ++i)
        {
            if (pixels[i].a == 0) continue;
            pixels[i].r = 255;
            pixels[i].g = 255;
            pixels[i].b = 255;
        }
        tex.SetPixels32(pixels);
        tex.Apply(false, false);

        var sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 16f);
        sprite.name = resourceName;
        sprite.hideFlags = HideFlags.DontSave;
        WhiteIconCache[resourceName] = sprite;
        return sprite;
    }

    internal static Sprite? DiscSprite => discSprite;
    internal static Sprite? RimSprite => rimSprite;
    internal static Sprite? ActiveArcSprite => activeArcSprite;
    internal static Sprite? PulseRingSprite => pulseRingSprite;

    internal static void EnsureProceduralSprites()
    {
        if (!discSprite) discSprite = BuildPixelCircleSprite("DslDisc", 32, 0f, 13.4f, dashed: false);
        if (!rimSprite) rimSprite = BuildPixelCircleSprite("DslRim", 32, 13.4f, 15.2f, dashed: false);
        if (!chargeRingSprite) chargeRingSprite = BuildPixelCircleSprite("DslCharge", 36, 15.5f, 17.5f, dashed: false);
        if (!activeArcSprite) activeArcSprite = BuildPixelCircleSprite("DslActiveArc", 40, 17.5f, 19.2f, dashed: true);
        if (!orbitRingSprite) orbitRingSprite = BuildPixelCircleSprite("DslOrbit", 120, 58.2f, 59.4f, dashed: false);
        if (!pulseRingSprite) pulseRingSprite = BuildPixelCircleSprite("DslPulse", 40, 17.6f, 19.4f, dashed: false);
        if (!nodeCutoutSprite) nodeCutoutSprite = BuildPixelCircleSprite("DslNodeCutout", 32, 0f, 15.2f, dashed: false);

        if (!cutoutWriteMaterial)
        {
            cutoutWriteMaterial = CreateStencilMaterial(CutoutBit, CompareFunction.Always, write: true);
            cutoutWriteMaterial.SetFloat("_UseUIAlphaClip", 1f);
            cutoutWriteMaterial.EnableKeyword("UNITY_UI_ALPHACLIP");
        }
        if (!orbitRingStencilMaterial) orbitRingStencilMaterial = CreateStencilMaterial(CutoutBit, CompareFunction.NotEqual, write: false);
        if (!cutoutClearMaterial) cutoutClearMaterial = CreateStencilMaterial(0, CompareFunction.Always, write: true);
    }

    private static Material CreateStencilMaterial(int reference, CompareFunction comparison, bool write)
    {
        var material = new Material(Graphic.defaultGraphicMaterial) { hideFlags = HideFlags.DontSave };
        material.SetInt("_Stencil", reference);
        material.SetInt("_StencilComp", (int)comparison);
        material.SetInt("_StencilOp", (int)(write ? StencilOp.Replace : StencilOp.Keep));
        material.SetInt("_StencilReadMask", CutoutBit);
        material.SetInt("_StencilWriteMask", write ? CutoutBit : 0);
        if (write) material.SetInt("_ColorMask", 0);
        return material;
    }

    private static Sprite BuildPixelCircleSprite(string name, int size, float innerRadius, float outerRadius, bool dashed)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = name,
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.DontSave,
        };

        var pixels = new Color32[size * size];
        float center = (size - 1) * 0.5f;
        float rIn2 = innerRadius * innerRadius;
        float rOut2 = outerRadius * outerRadius;

        for (int y = 0; y < size; ++y)
        {
            for (int x = 0; x < size; ++x)
            {
                float dx = x - center;
                float dy = y - center;
                float d2 = dx * dx + dy * dy;
                if (d2 < rIn2 || d2 > rOut2) continue;

                if (dashed)
                {
                    float angle = Mathf.Atan2(dy, dx);
                    int sector = Mathf.FloorToInt((angle + Mathf.PI) / (Mathf.PI * 0.25f));
                    if ((sector & 1) != 0) continue;
                }

                pixels[y * size + x] = new Color32(255, 255, 255, 255);
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply(false, false);
        var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
        sprite.name = name;
        sprite.hideFlags = HideFlags.DontSave;
        return sprite;
    }

    internal sealed class AbilityNodeView
    {
        internal readonly DslAbilitySpec Spec;
        internal readonly GameObject Root;
        internal readonly RectTransform Rect;
        internal readonly Image Cutout;

        private readonly CanvasGroup group;
        private readonly Image discImage;
        private readonly Image rimImage;
        private readonly Image chargeImage;
        private readonly Image activeArcImage;
        private readonly Image pulseImage;
        private readonly Image flashImage;
        private readonly Image iconShadowImage;
        private readonly Image iconImage;

        private float chargeProgress;
        private float burstTimer;
        private float deactivateTimer;
        private float rejectTimer;
        private float arcAngle;

        internal AbilityNodeView(RectTransform parent, DslAbilitySpec spec, DslAbilityPanelView owner)
        {
            Spec = spec;
            Root = new GameObject($"DSL Ability {spec.Code}", typeof(RectTransform), typeof(CanvasGroup));
            Rect = (RectTransform)Root.transform;
            Rect.SetParent(parent, false);
            Rect.anchorMin = Rect.anchorMax = Rect.pivot = new Vector2(0.5f, 0.5f);
            Rect.anchoredPosition = Vector2.zero;
            Rect.sizeDelta = new Vector2(NodeDiameter, NodeDiameter);
            group = Root.GetComponent<CanvasGroup>();

            Cutout = CreatePixelImage(owner.cutoutLayer, spec.Code, nodeCutoutSprite!, Rect.sizeDelta);
            Cutout.material = cutoutWriteMaterial;
            Cutout.maskable = false;
            Cutout.color = Color.white;
            Cutout.enabled = false;

            pulseImage = CreatePixelImage(Rect, "Pulse", pulseRingSprite!, new Vector2(NodeDiameter + 24f, NodeDiameter + 24f));
            pulseImage.enabled = false;

            activeArcImage = CreatePixelImage(Rect, "ActiveArc", activeArcSprite!, new Vector2(NodeDiameter + 24f, NodeDiameter + 24f));
            activeArcImage.enabled = false;

            discImage = CreatePixelImage(Rect, "Disc", discSprite!, new Vector2(NodeDiameter, NodeDiameter));
            discImage.raycastTarget = true;

            rimImage = CreatePixelImage(Rect, "Rim", rimSprite!, new Vector2(NodeDiameter, NodeDiameter));

            chargeImage = CreatePixelImage(Rect, "Charge", chargeRingSprite!, new Vector2(NodeDiameter + 12f, NodeDiameter + 12f));
            chargeImage.type = Image.Type.Filled;
            chargeImage.fillMethod = Image.FillMethod.Radial360;
            chargeImage.fillOrigin = (int)Image.Origin360.Top;
            chargeImage.fillClockwise = true;
            chargeImage.fillAmount = 0f;
            chargeImage.enabled = false;

            var iconSprite = LoadWhitePixelIcon(spec.IconResource);
            iconShadowImage = CreateSolidImage(Rect, "IconShadow", new Vector2(IconSize, IconSize), out var shadowRect);
            shadowRect.anchoredPosition = new Vector2(PixelStep, -PixelStep);
            iconShadowImage.sprite = iconSprite;
            iconShadowImage.color = IconShadowColor;

            iconImage = CreateSolidImage(Rect, "Icon", new Vector2(IconSize, IconSize), out _);
            iconImage.sprite = iconSprite;
            iconImage.color = Color.white;

            flashImage = CreatePixelImage(Rect, "Flash", discSprite!, new Vector2(NodeDiameter, NodeDiameter));
            flashImage.enabled = false;

            var handler = discImage.gameObject.AddComponent<AbilityButtonHandler>();
            handler.Bind(owner, this);
        }

        internal void SetChargeProgress(float progress)
        {
            chargeProgress = Mathf.Clamp01(progress);
            chargeImage.enabled = chargeProgress > 0.005f;
            chargeImage.fillAmount = chargeProgress;
        }

        internal void TriggerActivateBurst() => burstTimer = 0.38f;
        internal void TriggerDeactivateFlash() => deactivateTimer = 0.22f;
        internal void TriggerRejectShake() => rejectTimer = 0.28f;

        internal void UpdateVisuals(
            Vector2 basePos,
            float baseScale,
            float alpha,
            bool active,
            bool canActivate,
            bool isHovered,
            bool isHolding,
            float unscaledDt)
        {
            Vector2 jitter = Vector2.zero;
            float scaleMult = 1f;

            if (isHolding)
            {
                scaleMult = Mathf.Lerp(1f, 0.93f, chargeProgress);
                float freq = Mathf.Lerp(18f, 42f, chargeProgress);
                int tick = Mathf.FloorToInt(Time.unscaledTime * freq);
                int dx = ((tick * 17) & 1) == 0 ? 1 : -1;
                if (chargeProgress > 0.25f) jitter = new Vector2(dx * PixelStep * (chargeProgress > 0.7f ? 1f : 0.5f), 0f);
            }
            else if (rejectTimer > 0f)
            {
                rejectTimer = Mathf.Max(0f, rejectTimer - unscaledDt);
                float shake = Mathf.Sin(rejectTimer * 75f) * (rejectTimer / 0.28f);
                jitter = new Vector2(Mathf.Round(shake * 2f) * PixelStep, 0f);
            }

            Rect.anchoredPosition = jitter == Vector2.zero ? basePos : (basePos + jitter).normalized * basePos.magnitude;
            Rect.localScale = Vector3.one * (baseScale * scaleMult);
            Cutout.rectTransform.anchoredPosition = Rect.anchoredPosition;
            Cutout.rectTransform.localScale = Rect.localScale;
            Cutout.enabled = Root.activeSelf && alpha > 0.001f;
            group.alpha = alpha;
            group.blocksRaycasts = alpha > 0.35f;

            if (!canActivate)
            {
                discImage.color = DisabledDiscColor;
                rimImage.color = DisabledRimColor;
                iconImage.color = DisabledIconColor;
            }
            else if (active)
            {
                float pulse = 0.92f + 0.08f * Mathf.Sin(Time.unscaledTime * 5.5f);
                Color c = Spec.ThemeColor;
                discImage.color = new Color(c.r * pulse, c.g * pulse, c.b * pulse, 1f);
                rimImage.color = Color.Lerp(Spec.ThemeColor, Color.white, isHovered ? 0.65f : 0.4f);
                iconImage.color = Color.white;
            }
            else
            {
                Color disc = isHolding
                    ? Color.Lerp(Spec.HoverColor, Spec.ThemeColor, chargeProgress)
                    : isHovered ? Spec.HoverColor : Spec.StandbyColor;
                discImage.color = disc;
                rimImage.color = isHovered || isHolding
                    ? Color.Lerp(Spec.ThemeColor, Color.white, 0.3f)
                    : Color.Lerp(Spec.StandbyColor, Spec.ThemeColor, 0.45f);
                iconImage.color = isHovered || isHolding ? Color.white : new Color(0.92f, 0.94f, 0.96f, 0.92f);
            }

            if (chargeImage.enabled)
                chargeImage.color = Color.Lerp(Spec.ThemeColor, Color.white, 0.55f);

            if (active)
            {
                activeArcImage.enabled = true;
                arcAngle = (arcAngle - unscaledDt * 42f) % 360f;
                activeArcImage.rectTransform.localRotation = Quaternion.Euler(0f, 0f, arcAngle);
                Color ac = Color.Lerp(Spec.ThemeColor, Color.white, 0.35f);
                ac.a = 0.85f;
                activeArcImage.color = ac;
            }
            else
            {
                activeArcImage.enabled = false;
            }

            if (burstTimer > 0f)
            {
                burstTimer = Mathf.Max(0f, burstTimer - unscaledDt);
                float p = 1f - burstTimer / 0.38f;
                pulseImage.enabled = true;
                pulseImage.rectTransform.localScale = Vector3.one * Mathf.Lerp(0.95f, 1.48f, Utils.OutCubic(p));
                Color pc = Color.Lerp(Spec.ThemeColor, Color.white, 0.6f);
                pc.a = (1f - p) * (1f - p);
                pulseImage.color = pc;

                flashImage.enabled = p < 0.45f;
                if (flashImage.enabled)
                {
                    float fp = 1f - p / 0.45f;
                    flashImage.color = new Color(1f, 0.98f, 0.88f, fp * 0.72f);
                }
            }
            else if (deactivateTimer > 0f)
            {
                deactivateTimer = Mathf.Max(0f, deactivateTimer - unscaledDt);
                float p = 1f - deactivateTimer / 0.22f;
                pulseImage.enabled = true;
                pulseImage.rectTransform.localScale = Vector3.one * Mathf.Lerp(1.18f, 0.82f, Utils.OutCubic(p));
                Color pc = Spec.ThemeColor;
                pc.a = (1f - p) * 0.65f;
                pulseImage.color = pc;
                flashImage.enabled = false;
            }
            else
            {
                pulseImage.enabled = false;
                flashImage.enabled = false;
            }
        }
    }

    private sealed class ModuleButtonHandler : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
    {
        private DslAbilityPanelView? owner;

        internal void Bind(DslAbilityPanelView view) => owner = view;

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left) owner?.HandleModulePointerDown();
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left) owner?.HandleModulePointerUp(eventData);
        }
    }

    private sealed class AbilityButtonHandler : MonoBehaviour,
        IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
    {
        private DslAbilityPanelView? owner;
        private AbilityNodeView? node;

        internal void Bind(DslAbilityPanelView view, AbilityNodeView target)
        {
            owner = view;
            node = target;
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            if (node != null) owner?.HandleNodePointerEnter(node);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            if (node != null) owner?.HandleNodePointerExit(node);
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left && node != null) owner?.HandleNodePointerDown(node);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left && node != null) owner?.HandleNodePointerUp(node);
        }
    }
}
