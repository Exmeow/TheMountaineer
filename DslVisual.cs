using UnityEngine;
using UnityEngine.UI;

namespace TheMountaineer;

internal static class DslVisual
{
    internal const float PixelStep = 3f;

    internal static float SnapPixel(float value) => Mathf.Round(value / PixelStep) * PixelStep;

    internal static Color MultiplyColor(Color a, Color32 b) =>
        new(a.r * (b.r / 255f), a.g * (b.g / 255f), a.b * (b.b / 255f), a.a * (b.a / 255f));

    internal static Image CreateSolidImage(RectTransform parent, string name, Vector2 size, out RectTransform rect)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = size;
        var image = go.GetComponent<Image>();
        image.raycastTarget = false;
        return image;
    }

    internal static Image CreateStrip(RectTransform parent, string name, Vector2 size, out RectTransform rect)
    {
        var image = CreateSolidImage(parent, name, size, out rect);
        image.enabled = false;
        return image;
    }

    internal static uint Hash(uint x)
    {
        x ^= x >> 16;
        x *= 0x7feb352du;
        x ^= x >> 15;
        x *= 0x846ca68bu;
        x ^= x >> 16;
        return x;
    }
}
