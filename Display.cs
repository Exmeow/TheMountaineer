using System;
using UnityEngine;

namespace TheMountaineer;

internal static class Display
{
    internal static bool UrgentRadiation(RadiationLine line) =>
        DslProgress.Urgent(line.active, DslSequence.LayerTen(WorldGeneration.world));
    internal static void RadiationVisual(RadiationLine __instance)
    {
        Vector3 scale = __instance.transform.localScale;
        scale.y = Math.Abs(scale.y);
        __instance.transform.localScale = scale;
        foreach (Transform child in __instance.transform)
        {
            Vector3 pos = child.localPosition;
            pos.y = Math.Abs(pos.y) * (Mode.Up && !DslSequence.LayerTen(WorldGeneration.world) ? -1f : 1f);
            child.localPosition = pos;
        }
    }

    internal static void Scanner(ScannerScript __instance)
    {
        if (!Mode.Active) return;
        var line = __instance.scanLine;
        var flip = new Vector3(1f, -1f, 1f);
        __instance.scanBack.localScale = flip;
        __instance.scanCenter.localScale = flip;
        line.localScale = flip;
        line.anchoredPosition = Vector2.Scale(line.anchoredPosition, flip);
    }

    internal static float MarkerY(float worldY, float barHeight)
    {
        var world = WorldGeneration.world;
        return (worldY - world.halfHeight) / world.height * barHeight;
    }

    private static void PlaceMarker(RectTransform marker, float worldY)
    {
        float height = ((RectTransform)marker.parent).rect.height;
        Vector2 pos = marker.anchoredPosition;
        pos.y = MarkerY(worldY, height);
        marker.anchoredPosition = pos;
    }

    internal static void DepthMarkers(PlayerCamera __instance)
    {
        if (!Mode.Active) return;
        PlaceMarker(__instance.depthLine, __instance.body.transform.position.y);
        if (!RadiationLine.line.active) return;
        var marker = __instance.radDepthLine;
        PlaceMarker(marker, RadiationLine.line.transform.position.y);
        if (DslSequence.LayerTen(WorldGeneration.world) &&
            Math.Abs(marker.anchoredPosition.y - __instance.depthLine.anchoredPosition.y) < 24f)
            marker.anchoredPosition += Vector2.left * 72f;
    }

}
