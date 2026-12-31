using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace TheMountaineer;

internal sealed class DslSensor
{
    private static readonly List<ElderThornbackBehaviour> elders = new();
    private static readonly AccessTools.FieldRef<ElderThornbackBehaviour, int> Stage =
        AccessTools.FieldRefAccess<ElderThornbackBehaviour, int>("stage");

    internal static void Install(Harmony h)
    {
        var type = typeof(ElderThornbackBehaviour);
        PatchSet.Add(h, PatchSet.Method(type, "Start"), typeof(DslSensor), nameof(Register), "postfix");
        PatchSet.Add(h, PatchSet.Method(type, "OnDestroy"), typeof(DslSensor), nameof(Remove), "prefix");
    }

    private static void Register(ElderThornbackBehaviour __instance) => elders.Add(__instance);
    private static void Remove(ElderThornbackBehaviour __instance) => elders.Remove(__instance);

    internal static Transform? NearestElder(Vector2 centre)
    {
        Transform? nearest = null;
        float best = float.PositiveInfinity;
        foreach (var elder in elders)
        {
            if (Stage(elder) == 2 || elder.GetComponent<BuildingEntity>().health <= 0f) continue;
            var at = elder.transform;
            float distance = ((Vector2)at.position - centre).sqrMagnitude;
            if (distance >= best) continue;
            nearest = at;
            best = distance;
        }
        return nearest;
    }

    private const int Size = 21;
    private readonly RawImage arrow;
    private readonly Texture2D texture;
    private readonly Color32[] pixels = new Color32[Size * Size];
    private readonly Color32 fill;
    private Transform? target;
    private float position, start, elapsed, duration, phase, blink;
    private int angle = int.MinValue;
    private Vector2 edge;
    private float tint;

    internal DslSensor(RectTransform parent, string name, Color32 color)
    {
        fill = color;
        texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
        arrow = new GameObject(name, typeof(RawImage)).GetComponent<RawImage>();
        arrow.transform.SetParent(parent, false);
        arrow.texture = texture;
        arrow.raycastTarget = false;
        arrow.enabled = false;
    }

    internal void Dispose() => UnityEngine.Object.Destroy(texture);

    internal void Hide()
    {
        target = null;
        arrow.enabled = false;
        tint = 0f;
    }

    internal bool Track(Transform? next, Camera camera, Vector2 size, float dt)
    {
        float fade = 1f - Mathf.Exp(-dt / .082f);
        Vector2 direction = next ? (Vector2)camera.WorldToViewportPoint(next!.position) * 2f - Vector2.one : Vector2.zero;
        float extent = Mathf.Max(Mathf.Abs(direction.x), Mathf.Abs(direction.y));
        if (extent < 1f)
        {
            target = null;
            arrow.enabled = false;
            tint = Mathf.Lerp(tint, 0f, fade);
            return false;
        }

        float x = Mathf.Max(0f, Mathf.Abs(direction.x) - 1f) * camera.aspect;
        float y = Mathf.Max(0f, Mathf.Abs(direction.y) - 1f);
        float metres = Mathf.Sqrt(x * x + y * y) * camera.orthographicSize * .3f;
        float range = Mathf.InverseLerp(10f, 125f, metres);
        tint = Mathf.Lerp(tint, Mathf.SmoothStep(1f, .08f, range), fade);

        float end = Border(direction / extent, size);
        bool appearing = ReferenceEquals(target, null);
        if (target != next)
        {
            start = position;
            elapsed = phase = 0f;
            duration = appearing ? 0f : .19f + .23f * Mathf.Abs(Delta(start, end, size)) / (size.x + size.y);
            target = next;
        }
        elapsed += dt;
        position = elapsed < duration ? start + Delta(start, end, size) * Mathf.SmoothStep(0f, 1f, elapsed / duration) : end;
        edge = Point(position, size);

        var clip = DslAudio.Sensor;
        float interval = Mathf.Lerp((float)clip.samples / clip.frequency, 6f, Mathf.Pow(range, 1.65f));
        if (metres > 125f || appearing) phase = 0f;
        else phase += dt / interval;
        bool pulse = appearing || phase >= 1f;
        if (pulse) phase %= 1f;
        blink = pulse ? phase * interval : blink + dt;
        arrow.enabled = !(blink >= .024f && blink < .052f || blink >= .080f && blink < .108f);
        return pulse;
    }

    private static float Border(Vector2 direction, Vector2 size)
    {
        Vector2 p = Vector2.Scale(direction + Vector2.one, size) * .5f;
        if (Mathf.Abs(direction.x) >= 1f) return direction.x > 0f ? size.x + p.y : 2f * (size.x + size.y) - p.y;
        return direction.y < 0f ? p.x : 2f * size.x + size.y - p.x;
    }

    private static float Delta(float from, float to, Vector2 size)
    {
        float half = size.x + size.y;
        return Mathf.Repeat(to - from + half, 2f * half) - half;
    }

    private static Vector2 Point(float distance, Vector2 size)
    {
        float p = Mathf.Repeat(distance, 2f * (size.x + size.y));
        if (p < size.x) return new Vector2(p, 0f);
        p -= size.x;
        if (p < size.y) return new Vector2(size.x, p);
        p -= size.y;
        return p < size.x ? new Vector2(size.x - p, size.y) : new Vector2(0f, size.x + size.y - p);
    }

    internal float Influence(Vector2 point)
    {
        if (tint < .001f) return 0f;
        float sq = (point - edge).sqrMagnitude;
        return sq >= 116f * 116f ? 0f : tint * (1f - SkyRules.Smoothstep(15f, 116f, Mathf.Sqrt(sq)));
    }

    internal void Place(Vector2 size, float scale, DslSensor? other = null)
    {
        if (!arrow.enabled) return;
        Vector2 ray = edge - size * .5f;
        float inset = 16f;
        if (ray.y > 0f) inset += 21f * (1f - SkyRules.Smoothstep(23f, 44f, Mathf.Abs(ray.x)));
        if (other != null && other.target && (edge - other.edge).sqrMagnitude < 22f * 22f) inset += 18f;
        float ratio = Mathf.Max(Mathf.Abs(ray.x) / (size.x * .5f - inset), Mathf.Abs(ray.y) / (size.y * .5f - inset));
        arrow.rectTransform.sizeDelta = Vector2.one * (Size * scale);
        arrow.rectTransform.anchoredPosition = ray * (scale / ratio);
        int degrees = Mathf.RoundToInt(Mathf.Atan2(ray.y, ray.x) * Mathf.Rad2Deg);
        if (angle == degrees) return;
        angle = degrees;
        float c = Mathf.Cos(angle * Mathf.Deg2Rad), s = Mathf.Sin(angle * Mathf.Deg2Rad);
        Array.Clear(pixels, 0, pixels.Length);
        for (int y = -9; y <= 9; ++y)
        for (int x = -9; x <= 9; ++x)
        {
            int u = Mathf.RoundToInt(x * c + y * s);
            int v = Mathf.Abs(Mathf.RoundToInt(y * c - x * s));
            if (v > 7 || u + v < 2 || u + v > 5) continue;
            int i = (y + 10) * Size + x + 10;
            for (int j = -1; j <= 1; ++j)
            for (int k = -1; k <= 1; ++k)
                if (pixels[i + j * Size + k].a == 0) pixels[i + j * Size + k] = Color.white;
            pixels[i] = fill;
        }
        texture.SetPixels32(pixels);
        texture.Apply(false);
    }
}
