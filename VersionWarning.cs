using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TheMountaineer;

internal static class VersionWarning
{
    internal const string Game = "1.1.0";
    internal static readonly Version Together = new(5, 5, 11);
    internal static readonly Version QoL = new(1, 1, 9);
    internal static readonly Version CuSaveManager = new(1, 4, 0);

    internal static IEnumerator Check(string game, Version? together, Version? qol, Version? manager, IEnumerable<string> installed)
    {
        yield return null;
        int unknown = 0;
        foreach (string id in installed)
            if (id is not (Plugin.Id or "net.cucorelib" or "CasualtiesMP" or QoLBridge.Id or CuSaveManagerBridge.Id)) unknown++;
        Plugin.Log.LogInfo($"Casualties Unknown {game}; Together {together?.ToString() ?? "not installed"}; QoL Unknown {qol?.ToString() ?? "not installed"}; CuSaveManager {manager?.ToString() ?? "not installed"}");
        var lines = new List<string>(5);
        if (game != Game)
            lines.Add(StoryText.Format("wrongGameVersion", game, Game));
        if (together != null && together != Together)
            lines.Add(StoryText.Format("wrongTogetherVersion", together, Together));
        if (qol != null && qol != QoL)
            lines.Add(StoryText.Format("wrongQoLVersion", qol, QoL));
        if (manager != null && manager != CuSaveManager)
            lines.Add(StoryText.Format("wrongCuSaveManagerVersion", manager, CuSaveManager));
        if (unknown > 0) lines.Add(StoryText.Format("unknownMods", unknown));
        if (lines.Count == 0) yield break;

        string message = string.Join("\n", lines);
        Plugin.Log.LogWarning(message);
        if (Application.isBatchMode) yield break;
        yield return Show(message, lines.Count);
    }

    private static IEnumerator Show(string message, int count)
    {
        while (!PreRunScript.instance) yield return null;
        yield return null;
        var menu = PreRunScript.instance;
        var root = new GameObject("The Mountaineer Version Warning", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = short.MaxValue;
        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = .5f;
        var shade = root.AddComponent<Image>();
        shade.color = new Color(0, 0, 0, .8f);

        Image Box(Transform parent, string name, float width, float height, float y, Color color)
        {
            var image = new GameObject(name, typeof(Image)).GetComponent<Image>();
            image.transform.SetParent(parent, false);
            image.rectTransform.sizeDelta = new Vector2(width, height);
            image.rectTransform.anchoredPosition = Vector2.up * y;
            image.color = color;
            return image;
        }

        TextMeshProUGUI Label(Transform parent, string value, float size, float y, Color color)
        {
            var text = new GameObject("Text", typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
            text.transform.SetParent(parent, false);
            text.font = menu.versionText.font;
            text.fontSize = size;
            text.richText = false;
            text.raycastTarget = false;
            text.alignment = TextAlignmentOptions.Center;
            text.color = color;
            text.text = value;
            text.rectTransform.sizeDelta = new Vector2(((RectTransform)parent).sizeDelta.x - 32, 64);
            text.rectTransform.anchoredPosition = Vector2.up * y;
            return text;
        }

        float extra = Mathf.Max(0, count - 3) * 22f;
        var frame = Box(root.transform, "Frame", 1100, 400 + extra * 2, 0, Color.white);
        var panel = Box(frame.transform, "Panel", 1094, 394 + extra * 2, 0, new Color32(12, 14, 18, 255));
        Label(panel.transform, StoryText.Get("versionWarning"), 40, 133 + extra, Color.white);
        var details = Label(panel.transform, message, 26, 37, Color.white);
        details.rectTransform.sizeDelta = new Vector2(1040, 112 + extra * 2);
        Label(panel.transform, StoryText.Get("versionRisk"), 26, -47 - extra, new Color32(255, 76, 76, 255));
        var ok = Box(panel.transform, "OK", 190, 58, -131 - extra, Color.white);
        Label(ok.transform, StoryText.Get("versionOk"), 26, 0, Color.black);
        var button = ok.gameObject.AddComponent<Button>();
        button.targetGraphic = ok;
        button.onClick.AddListener(() => UnityEngine.Object.Destroy(root));
        button.Select();
    }
}
