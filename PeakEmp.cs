using System;
using UnityEngine;

namespace TheMountaineer;

internal static class PeakEmp
{
    internal const float Period = 6f;
    internal const float CameraSwayDuration = 1.2f;
    internal const float HarmonicUnlockMetres = 200f;
    private const float RecoverySeconds = 1.15f;
    private const float BaseScreenFloor = 0.10f;
    private const float BaseAudioDb = -18f;
    private const float FadeOutAudioDb = -48f;
    private static double age;
    private static float crestStrength, crestExposure;
    private static int crestSequence;
    private static bool hasHostClock;
    private static float timeUntilSync;
    private static PlayerCamera? swayedCamera;
    private static Vector2 appliedCameraOffset;

    internal static void Reset()
    {
        age = 0;
        crestStrength = crestExposure = 0f;
        crestSequence = 0;
        hasHostClock = false;
        timeUntilSync = 0f;
        if (swayedCamera) StripCameraSway(swayedCamera!);
        swayedCamera = null;
        appliedCameraOffset = Vector2.zero;
    }

    internal static float StrengthAt(float metres) =>
        SkyRules.Smoothstep(90f, 120f, metres) * (1f - SkyRules.Smoothstep(360f, 400f, metres));

    internal static float ScreenStrengthAt(float metres)
    {
        float rise = Mathf.Lerp(BaseScreenFloor, 1f, SkyRules.Smoothstep(90f, 120f, metres));
        float fall = 1f - SkyRules.Smoothstep(360f, 400f, metres);
        return rise * fall;
    }

    internal static float AudioGainAt(float metres)
    {
        if (metres >= 400f) return 0f;
        if (metres <= 90f) return DbToLinear(BaseAudioDb);
        if (metres < 120f) return DbToLinear(Mathf.Lerp(BaseAudioDb, 0f, SkyRules.Smoothstep(90f, 120f, metres)));
        if (metres <= 360f) return 1f;
        float t = SkyRules.Smoothstep(360f, 400f, metres);
        return DbToLinear(Mathf.Lerp(0f, FadeOutAudioDb, t)) * (1f - SkyRules.Smoothstep(0.92f, 1f, t));
    }

    internal static bool ForcedSheltered(float metres) => metres < 90f;

    internal static float Phase => (float)(age / Period);
    internal static int CrestSequence => crestSequence;
    internal static double ClockTime => (double)crestSequence * Period + age;
    internal static bool ClockReady => !TogetherBridge.IsClient || hasHostClock;
    internal static bool SurfaceActive => age > Period * 0.72f || age < RecoverySeconds;

    internal static float VisualAltitudeKm(float metres)
    {
        if (metres < 100f) return Mathf.Lerp(11.45f, 12.2f, metres / 100f);
        if (metres <= 400f) return Mathf.Lerp(12.2f, 15f, (metres - 100f) / 300f);
        return Mathf.Lerp(15f, 16.55f, (metres - 400f) / 100f);
    }

    internal static void Tick(WorldGeneration world, float deltaTime)
    {
        if ((TogetherBridge.IsRunning && TeamEnding.InFlight) || !PeakRoute.IsPeakWorld(world) || world.generatingWorld || !world.worldExists) return;
        if (TogetherBridge.IsClient)
        {
            if (hasHostClock) age = Math.Min(age + deltaTime, Period - 0.001f);
            return;
        }

        age += deltaTime;
        bool crest = age >= Period;
        if (crest)
        {
            crestSequence += (int)(age / Period);
            age %= Period;
        }
        bool host = TogetherBridge.IsServer;
        if (host && (crest || (timeUntilSync -= deltaTime) <= 0f))
        {
            TogetherBridge.BroadcastEmpClock(crestSequence, (float)age);
            timeUntilSync = 0.75f;
        }
        if (!crest || PeakWorld.Backwall is not { } wall) return;

        Physics2D.SyncTransforms();
        var body = PlayerCamera.main && !(host && TeamDsl.Enabled && TeamEnding.Dedicated) ? PlayerCamera.main.body : null;
        MeasureLocalCrest(world, body, wall, applyDamage: true);
        if (host) TogetherBridge.StrikeRemotePlayers(world, body, wall);
        DrainDroppedBatteries(world, wall);
    }

    internal static void SyncClock(WorldGeneration world, int sequence, float elapsed)
    {
        if (world.generatingWorld || !world.worldExists || sequence < crestSequence || !(elapsed >= 0f && elapsed < Period)) return;
        bool newCrest = sequence > crestSequence;
        bool playCrest = newCrest && (hasHostClock || elapsed < 0.25f) && elapsed < CameraSwayDuration;
        hasHostClock = true;
        crestSequence = sequence;
        age = elapsed;
        if (!newCrest) return;
        crestStrength = crestExposure = 0f;
        if (!playCrest || !PlayerCamera.main || PeakWorld.Backwall is not { } wall) return;
        Physics2D.SyncTransforms();
        MeasureLocalCrest(world, PlayerCamera.main.body, wall, applyDamage: false);
    }

    private static void MeasureLocalCrest(WorldGeneration world, Body? body, byte[] wall, bool applyDamage)
    {
        crestStrength = crestExposure = 0f;
        if (!body || !body!.alive) return;
        float metres = BodyMetres(world, body);
        crestStrength = ScreenStrengthAt(metres);
        float damageStrength = StrengthAt(metres);
        if (damageStrength <= 0f) return;
        crestExposure = applyDamage ? Strike(body, wall, damageStrength) : MeasureExposure(body, wall);
    }

    internal static float BodyMetres(WorldGeneration world, Body body) =>
        (body.transform.position.y + world.halfHeight) * FlowRules.MetresPerUnit;

    internal static float BodyStrength(WorldGeneration world, Body body) =>
        StrengthAt(BodyMetres(world, body));

    internal static bool IsSheltered(float metres, Body body, byte[] wall) =>
        ForcedSheltered(metres) || !IsHeadExposed(body, wall);

    internal static SkyNative.EmpFrame Pressure(WorldGeneration world)
    {
        if (age < RecoverySeconds && crestStrength > 0f)
        {
            return new SkyNative.EmpFrame
            {
                Age = (float)age, Strength = crestStrength, Exposure = crestExposure,
                Interference = crestExposure > 0f ? Mathf.Lerp(0.1f, 1f, crestExposure) : 0f
            };
        }
        if (age <= Period * 0.76f || !PlayerCamera.main) return default;
        var body = PlayerCamera.main.body;
        var wall = PeakWorld.Backwall;
        if (!body || !body.alive || wall == null) return default;
        float metres = BodyMetres(world, body);
        float buildup = SkyRules.Smoothstep(0.76f, 0.995f, Phase);
        float strength = ScreenStrengthAt(metres);
        float cover = IsSheltered(metres, body, wall) ? 0.68f : 1f;
        return strength > 0f ? new SkyNative.EmpFrame
        {
            Buildup = Mathf.Pow(buildup, 1.35f) * strength * cover
        } : default;
    }

    internal static Vector2 CameraSway()
    {
        if (!PeakRoute.IsPeak || crestStrength <= 0f || age >= CameraSwayDuration) return Vector2.zero;
        float t = (float)age;
        float envelope = Mathf.Exp(-t * 2.15f) * (1f - SkyRules.Smoothstep(0.82f, CameraSwayDuration, t));
        float scale = crestStrength * Mathf.Lerp(0.72f, 1f, crestExposure) * envelope;
        float sign = (crestSequence & 1) == 0 ? -1f : 1f;
        return new Vector2(1.9f * Mathf.Sin(t * 12.4f) * sign, -0.9f * Mathf.Sin(t * 9.6f)) * scale;
    }

    internal static void StripCameraSway(PlayerCamera camera)
    {
        if (swayedCamera != camera) return;
        camera.transform.position -= (Vector3)appliedCameraOffset;
        swayedCamera = null;
        appliedCameraOffset = Vector2.zero;
    }

    internal static void ApplyCameraSway(PlayerCamera camera)
    {
        if (camera != PlayerCamera.main || !PeakRoute.IsPeakWorld(WorldGeneration.world)) return;
        var offset = CameraSway() * PlayerCamera.screenShakeMult;
        if (offset == Vector2.zero) return;
        camera.transform.position += (Vector3)offset;
        swayedCamera = camera;
        appliedCameraOffset = offset;
    }

    private static float DbToLinear(float db) => Mathf.Pow(10f, db / 20f);

    private static bool IsHeadExposed(Body body, byte[] wall)
    {
        foreach (var head in body.limbs)
        {
            if (!head || !head.isHead || head.dismembered) continue;
            var pos = head.transform.position;
            int x = Mathf.FloorToInt(pos.x + PeakTerrain.Width * 0.5f);
            int y = Mathf.FloorToInt(pos.y + PeakTerrain.Height * 0.5f);
            if ((uint)x < PeakTerrain.Width && (uint)y < PeakTerrain.Height && wall[y * PeakTerrain.Width + x] == 0)
                return true;
            break;
        }
        return false;
    }

    private static int ExposureWeight(Limb limb) => limb.isHead ? 3 : limb.isVital || limb.isAbdomen ? 2 : 1;
    private static float MeasureExposure(Body body, byte[] wall, float[]? direct = null, float strength = 0f)
    {
        var limbs = body.limbs;
        float weightedExposure = 0f;
        int totalWeight = 0;
        for (int i = 0; i < limbs.Length; ++i)
        {
            var limb = limbs[i];
            if (!limb || limb.dismembered) continue;
            var area = Measure(limb.GetComponent<Collider2D>(), wall);
            if (area.Total <= 0) continue;
            float exposure = Mathf.Clamp01((float)(area.Exposed / area.Total));
            int weight = ExposureWeight(limb);
            weightedExposure += exposure * weight;
            totalWeight += weight;
            if (direct != null) direct[i] = strength * exposure;
        }
        return totalWeight > 0 ? weightedExposure / totalWeight : 0f;
    }

    internal static float Strike(Body body, byte[] wall, float strength, Action<float, float, float, float, float[], float[]>? send = null)
    {
        if (strength <= 0f) return 0f;
        var limbs = body.limbs;
        var direct = new float[limbs.Length];
        float exposureRatio = MeasureExposure(body, wall, direct, strength);
        if (exposureRatio <= 0f) return 0f;
        var damage = (float[])direct.Clone();
        SpreadDamage(limbs, damage);

        float muscle = UnityEngine.Random.Range(20f, 40f);
        float skin = UnityEngine.Random.Range(16f, 32f);
        float pain = UnityEngine.Random.Range(34f, 68f);
        float bodyScale = strength * exposureRatio;
        ApplyHit(body, bodyScale, muscle, skin, pain, damage, direct);
        DrainCarriedBatteries(body, damage);
        send?.Invoke(bodyScale, muscle, skin, pain, damage, direct);
        return exposureRatio;
    }

    internal static void SpreadDamage(Limb[] limbs, float[] damage)
    {
        for (int pass = 1; pass < limbs.Length; ++pass)
        {
            bool changed = false;
            for (int i = 0; i < limbs.Length; ++i)
            {
                if (!limbs[i] || limbs[i].dismembered) continue;
                foreach (var neighbor in limbs[i].connectedLimbs)
                {
                    if (!neighbor || neighbor.dismembered) continue;
                    int j = Array.IndexOf(limbs, neighbor);
                    if (j < 0) continue;
                    if (damage[j] < damage[i] * 0.25f)
                    {
                        damage[j] = damage[i] * 0.25f;
                        changed = true;
                    }
                    if (damage[i] < damage[j] * 0.25f)
                    {
                        damage[i] = damage[j] * 0.25f;
                        changed = true;
                    }
                }
            }
            if (!changed) break;
        }
    }

    private static void ApplyHit(Body body, float bodyScale, float muscle, float skin, float pain, float[] damage, float[] direct)
    {
        float exposed = 0f, throughArmor = 0f;
        for (int i = 0; i < damage.Length; ++i)
        {
            var limb = body.limbs[i];
            float scale = damage[i];
            if (scale <= 0f || !limb || limb.dismembered) continue;
            float armor = limb.GetArmorReduction();
            scale /= armor;
            float contribution = direct[i] * ExposureWeight(limb);
            exposed += contribution;
            throughArmor += contribution / armor;
            limb.muscleHealth = Mathf.Max(0f, limb.muscleHealth - muscle * scale);
            limb.skinHealth = Mathf.Max(0f, limb.skinHealth - skin * scale);
            limb.pain = Mathf.Min(100f, limb.pain + pain * scale);
            if (limb.infected && direct[i] > 0f)
            {
                limb.infectionAmount = Mathf.Max(0f, limb.infectionAmount - 70f * direct[i]);
                if (limb.infectionAmount <= 0f) limb.infected = false;
            }
        }
        float shockScale = exposed > 0f ? bodyScale * (throughArmor / exposed) : 0f;
        body.shock = Mathf.Min(100f, body.shock + 10.5f * shockScale);
        body.adrenaline = Mathf.Min(100f, body.adrenaline + 16f * bodyScale);
        const double gyPerUnit = 0.3;
        double currentGy = Math.Max(0f, body.radiationSickness) * gyPerUnit;
        double baseDoseGy = Math.Pow(Math.Pow(currentGy, 1.5) + 40.0, 2.0 / 3.0) - currentGy;
        body.radiationSickness = (float)Math.Min(100.0, (currentGy + baseDoseGy * bodyScale) / gyPerUnit);
    }

    internal static void ReceiveDamage(float bodyScale, float muscle, float skin, float pain, float[] damage, float[] direct)
    {
        if (!PlayerCamera.main || !PlayerCamera.main.body) return;
        var body = PlayerCamera.main.body;
        if (body.alive && damage.Length == body.limbs.Length && direct.Length == damage.Length)
            ApplyHit(body, bodyScale, muscle, skin, pain, damage, direct);
    }

    private const float BatteryLoss = 1f / 3f;

    private static bool IsCharged(Item item) => item && item.condition > 0f &&
        ((item.battery && item.battery.hasBattery) || item.Stats is BatteryInfo);

    private static void DrainCarriedBatteries(Body body, float[] damage)
    {
        foreach (var item in body.GetComponentsInChildren<Item>(true))
        {
            if (!IsCharged(item)) continue;
            var slot = item.GetComponentInParent<InventorySlot>(true);
            var limb = slot ? slot.limb : item.GetComponentInParent<Limb>(true);
            if (!limb) continue;
            int index = Array.IndexOf(body.limbs, limb);
            if (index >= 0 && damage[index] > 0f)
                item.condition *= 1f - BatteryLoss * damage[index];
        }
    }

    private static void DrainDroppedBatteries(WorldGeneration world, byte[] wall)
    {
        foreach (var item in Item.allItems)
        {
            if (!IsCharged(item) || !item.gameObject.activeInHierarchy || item.GetComponentInParent<Body>() ||
                item.TryGetParentContainer(out _)) continue;
            Vector2 position = item.transform.position;
            if (StrengthAt((position.y + world.halfHeight) * FlowRules.MetresPerUnit) <= 0f) continue;
            var collider = item.GetComponent<Collider2D>();
            bool exposed = collider && collider.isActiveAndEnabled
                ? Measure(collider, wall).Exposed > 0
                : IsExposedCell(wall, world.WorldToBlockPos(position));
            if (exposed) item.condition *= 1f - BatteryLoss;
        }
    }

    internal static bool IsExposedCell(byte[] wall, Vector2Int cell) =>
        (uint)cell.x < PeakTerrain.Width && (uint)cell.y < PeakTerrain.Height &&
        wall[cell.y * PeakTerrain.Width + cell.x] == 0;

    internal static (double Exposed, double Total) Measure(Collider2D collider, byte[] wall)
    {
        if (!collider.isActiveAndEnabled) return default;
        var mesh = collider.CreateMesh(true, true);
        if (!mesh) return default;
        try
        {
            var vertices = mesh.vertices;
            var indices = mesh.triangles;
            double exposed = 0, total = 0;
            var origin = new Vector2(-PeakTerrain.Width * 0.5f, -PeakTerrain.Height * 0.5f);
            for (int i = 0; i < indices.Length; i += 3)
            {
                Vector2 a = vertices[indices[i]], b = vertices[indices[i + 1]], c = vertices[indices[i + 2]];
                total += Math.Abs(Cross(b - a, c - a)) * 0.5;
                int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x)) - origin.x));
                int x1 = Mathf.Min(PeakTerrain.Width, Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x)) - origin.x));
                int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y)) - origin.y));
                int y1 = Mathf.Min(PeakTerrain.Height, Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y)) - origin.y));
                for (int y = y0; y < y1; ++y)
                for (int x = x0; x < x1; ++x)
                {
                    if (wall[y * PeakTerrain.Width + x] != 0) continue;
                    var corner = origin + new Vector2(x, y);
                    exposed += AreaInCell(a - corner, b - corner, c - corner);
                }
            }
            return (exposed, total);
        }
        finally
        {
            UnityEngine.Object.Destroy(mesh);
        }
    }

    private static double AreaInCell(Vector2 a, Vector2 b, Vector2 c)
    {
        Span<Vector2> polygon = stackalloc Vector2[8];
        Span<Vector2> buffer = stackalloc Vector2[8];
        polygon[0] = a;
        polygon[1] = b;
        polygon[2] = c;
        int count = Clip(polygon.Slice(0, 3), buffer, 0, 0, 1);
        count = Clip(buffer.Slice(0, count), polygon, 0, 1, -1);
        count = Clip(polygon.Slice(0, count), buffer, 1, 0, 1);
        count = Clip(buffer.Slice(0, count), polygon, 1, 1, -1);
        double twiceArea = 0;
        for (int i = 2; i < count; ++i) twiceArea += Cross(polygon[i - 1] - polygon[0], polygon[i] - polygon[0]);
        return Math.Abs(twiceArea) * 0.5;
    }

    private static int Clip(ReadOnlySpan<Vector2> source, Span<Vector2> dest, int axis, float edge, int sign)
    {
        if (source.IsEmpty) return 0;
        int count = 0;
        Vector2 previous = source[source.Length - 1];
        float prevDistance = sign * (previous[axis] - edge);
        foreach (var current in source)
        {
            float distance = sign * (current[axis] - edge);
            if ((distance > 0f && prevDistance < 0f) || (distance < 0f && prevDistance > 0f))
            {
                var point = Vector2.LerpUnclamped(previous, current, prevDistance / (prevDistance - distance));
                point[axis] = edge;
                dest[count++] = point;
            }
            if (distance >= 0f) dest[count++] = current;
            previous = current;
            prevDistance = distance;
        }
        return count;
    }

    private static double Cross(Vector2 a, Vector2 b) => (double)a.x * b.y - (double)a.y * b.x;
}
