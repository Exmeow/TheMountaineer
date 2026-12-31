
cbuffer SkyFrame : register(b0) {
    float2 SunUV;
    float  Aspect;
    float  Time;

    float  AtmAlt;
    float  AtmDensity;
    float  CloudFactor;
    float  CloudBase;

    float  Rain;
    float  CamCloudKm;
    float  CamPitch;
    float  CloudSeaFactor;

    float2 CamWorld;
    float2 ViewWorldSize;

    float  RiftSeed;
    float  RiftDensity;
    float  RiftCrack;
    float  SpaceOpenBias;
    float  Pixelate;
    float2 CloudWind;
    float  RiftLightSpread;
    float  SpaceOpenSlope;
    float  Storm;
    float  RainScroll;
    float  BelowStorm;

    float4 FarFlashA;
    float4 FarFlashB;
    float4 NearFlash;
    float2 SunScreenUV;
    float  SeaElevation;
    float  Peak;
    float  EmpAltitudeKm;
    float  EmpPhase;
    float  EmpStrength;
    float  EmpVisibility;
    float WarpTime;
    float2 DestinationStar;
    float WarpActive;
};

cbuffer SunFrame : register(b0) {
    float2 Sun;
    float  SunAspect;
    float  Radius;

    float3 Tint;
    float  Strength;

    float  Reach;
    float  Debug;
    int    Samples;
    int    Flipped;

    int4   Crop;
    float2 Grid;
    float2 SunCamWorld;

    float2 SunViewWorldSize;
    float  SunRiftSeed;
    float  SunRiftDensity;

    float  SunRiftCrack;
    float  SunSpaceOpenBias;
    float  SunSpaceOpenSlope;
    float  SunPeak;
};

cbuffer RiftLightFrame : register(b0) {
    float3 RiftLightColor;
    float  RiftLightStrength;

    float  RiftAmbientStrength;
    float  RiftInvHdrScale;
    float  RiftBlurStepX;
    float  RiftBlurStepY;

    int    RiftLightFlipped;
    float  RiftLightDebug;
    float  RiftLightningStrength;
    float  RiftLightningAmbient;
};

Texture2D<float4> Tex0 : register(t0);
Texture2D<float4> Tex1 : register(t1);
Texture2D<float> PeakWallTex : register(t3);
SamplerState LinearClamp  : register(s0);
SamplerState LinearMirror : register(s1);
SamplerState PointClamp   : register(s2);
#ifdef TM_TEST_RESOLVE
Texture2D<float4> TestCloudTex : register(t2);
#endif

struct Vert {
    float4 position : SV_Position;
    float2 uv       : TEXCOORD0;
};

Vert Vs(uint i : SV_VertexID) {
    Vert o;
    o.uv = float2((i << 1) & 2, i & 2);
    o.position = float4(o.uv * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
    return o;
}

static const float R0 = 6360e3;
static const float Ra = 6420e3;
static const float Hr = 8000.0;
static const float Hm = 1200.0;
static const float3 bR = float3(5.8e-6, 13.5e-6, 33.1e-6);
static const float3 bMBase = float3(6.5e-6, 6.5e-6, 6.5e-6);
static const float3 bOzone = float3(0.65e-6, 1.881e-6, 0.085e-6);

float3 screenToDir(float2 uv, float aspect) {
    float sx = (uv.x - 0.5) * aspect * 0.92;
    float sy = uv.y * 0.86 + 0.015;
    return normalize(float3(sx, sy, -1.0));
}

float raySphereExit(float3 o, float3 d, float R) {
    float3 v = o - float3(0.0, -R0, 0.0);
    float b = dot(v, d);
    float c = dot(v, v) - R * R;
    float disc = b * b - c;
    if (disc < 0.0) return -1.0;
    float s = sqrt(disc);
    float t1 = -b - s;
    float t2 = -b + s;
    return (t1 >= 0.0) ? t1 : t2;
}

float ozoneDensity(float h) {
    return max(0.0, 1.0 - abs(h - 25000.0) / 15000.0);
}

void computeAtmosphere(float3 ro, float3 rd, float3 sunDir, float densityScale, float atmAlt, float rain, float storm, out float3 skyCol, out float3 sunTrans) {
    skyCol = float3(0.0, 0.0, 0.0);
    sunTrans = float3(1.0, 1.0, 1.0);
    if (densityScale <= 0.0001) return;

    float L = raySphereExit(ro, rd, Ra);
    if (L <= 0.0) return;

    const int STEPS = 8;
    const int SUN_STEPS = 5;
    float dl = L / float(STEPS);

    float mu = dot(rd, sunDir);
    float opmu2 = 1.0 + mu * mu;
    float phaseR = 0.0596831 * opmu2;
    float g = lerp(0.76, 0.50, rain);
    float g2 = g * g;
    float phaseM = 0.1193662 * (1.0 - g2) * opmu2 / ((2.0 + g2) * pow(max(1e-4, 1.0 + g2 - 2.0 * g * mu), 1.5));
    float3 bM = bMBase * (1.0 + rain * 1.6);

    float depthR = 0.0, depthM = 0.0, depthO = 0.0;
    float3 sumR = float3(0.0, 0.0, 0.0), sumM = float3(0.0, 0.0, 0.0);
    float3 C = float3(0.0, -R0, 0.0);

    [unroll]
    for (int i = 0; i < STEPS; ++i) {
        float l = (float(i) + 0.5) * dl;
        float3 p = ro + rd * l;
        float h = max(0.0, length(p - C) - R0);
        float dR = exp(-h / Hr) * dl;
        float dM = exp(-h / Hm) * dl;
        float dO = ozoneDensity(h) * dl;
        depthR += dR;
        depthM += dM;
        depthO += dO;

        float Ls = raySphereExit(p, sunDir, Ra);
        float earthHit = raySphereExit(p, sunDir, R0 - 2000.0);
        bool occludedByPlanet = (sunDir.y < -0.15) && (earthHit > 0.0);

        if (Ls > 0.0 && !occludedByPlanet) {
            float dls = Ls / float(SUN_STEPS);
            float sR = 0.0, sM = 0.0, sO = 0.0;
            [unroll]
            for (int j = 0; j < SUN_STEPS; ++j) {
                float3 ps = p + sunDir * ((float(j) + 0.5) * dls);
                float hs = max(0.0, length(ps - C) - R0);
                sR += exp(-hs / Hr) * dls;
                sM += exp(-hs / Hm) * dls;
                sO += ozoneDensity(hs) * dls;
            }
            float3 tau = bR * (depthR + sR) + bM * 1.15 * (depthM + sM) + bOzone * (depthO + sO);
            float3 att = exp(-tau);
            sumR += att * dR;
            sumM += att * dM;
        }
    }

    float Lsun = raySphereExit(ro, sunDir, Ra);
    if (Lsun > 0.0) {
        float dls = Lsun / 6.0;
        float tR = 0.0, tM = 0.0, tO = 0.0;
        [unroll]
        for (int j = 0; j < 6; ++j) {
            float3 ps = ro + sunDir * ((float(j) + 0.5) * dls);
            float hs = max(0.0, length(ps - C) - R0);
            tR += exp(-hs / Hr) * dls;
            tM += exp(-hs / Hm) * dls;
            tO += ozoneDensity(hs) * dls;
        }
        sunTrans = exp(-(bR * tR + bM * 1.15 * tM + bOzone * tO));
    }

    float sunPower = 9.2;
    float twilightCut = smoothstep(-0.10, -0.005, sunDir.y);
    skyCol = sunPower * (sumR * bR * phaseR + sumM * bM * phaseM * 0.85) * twilightCut * densityScale;

    float sunsetBand = smoothstep(-0.085, 0.025, sunDir.y) * (1.0 - smoothstep(0.045, 0.25, sunDir.y));
    float horizLow = exp(-max(0.0, rd.y) * 6.5);
    float hm = max(0.0, rd.y - 0.14) * 4.2;
    float horizMid = exp(-(hm * hm));
    float az = max(0.0, dot(normalize(float2(rd.x, rd.z)), normalize(float2(sunDir.x, sunDir.z))));
    float sunAzimuth = az * az * sqrt(az);
    float3 lowGrad = lerp(float3(0.42, 0.12, 0.22), float3(1.15, 0.34, 0.07), sunAzimuth);
    float3 midGrad = lerp(float3(0.14, 0.08, 0.24), float3(0.68, 0.20, 0.26), sunAzimuth);
    float clearFactor = (1.0 - 0.62 * rain) * (1.0 - 0.68 * storm);
    skyCol += (lowGrad * horizLow * 0.48 + midGrad * horizMid * 0.20) * sunsetBand * densityScale * clearFactor;

    float altDarken = lerp(1.0, 0.28, smoothstep(0.12, 0.92, atmAlt));
    skyCol *= lerp(1.0, altDarken, smoothstep(0.02, 0.25, sunDir.y));

    float nightness = 1.0 - smoothstep(-0.08, 0.04, sunDir.y);
    float3 nightAir = lerp(float3(0.006, 0.012, 0.028), float3(0.001, 0.003, 0.010), smoothstep(0.0, 0.65, rd.y));
    skyCol += nightAir * nightness * densityScale * (1.0 - 0.45 * rain);

    float luma = dot(skyCol, float3(0.2126, 0.7152, 0.0722));
    float3 rainCol = float3(luma * 0.52, luma * 0.52, luma * 0.52) * float3(0.64, 0.74, 0.88);
    skyCol = lerp(skyCol, rainCol, rain * 0.72);
    float3 thunderCol = float3(luma * 0.11 + 0.002, luma * 0.11 + 0.002, luma * 0.11 + 0.002) * float3(0.36, 0.44, 0.62);
    skyCol = lerp(skyCol, thunderCol, storm * 0.86);
}

float hash21i(int2 q, uint salt) {
    uint x = asuint(q.x) * 1664525u + 1013904223u;
    uint y = asuint(q.y) * 2246822519u + 3266489917u;
    uint h = x ^ (y + salt * 2654435761u + 0x9e3779b9u);
    h ^= h >> 16u;
    h *= 2246822519u;
    h ^= h >> 13u;
    h *= 3266489917u;
    h ^= h >> 16u;
    return float(h & 0x00ffffffu) * (1.0 / 16777216.0);
}

float vnoise(float2 p, uint salt) {
    float2 fl = floor(p);
    int2 i = int2(fl);
    float2 f = p - fl;
    f = f * f * (3.0 - 2.0 * f);
    float a = hash21i(i, salt);
    float b = hash21i(i + int2(1, 0), salt);
    float c = hash21i(i + int2(0, 1), salt);
    float d = hash21i(i + int2(1, 1), salt);
    return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
}

float fbmCloud(float2 p) {
    float v = 0.0;
    float a = 0.54;
    const float2x2 rot = float2x2(0.80, -0.60, 0.60, 0.80);
    [unroll]
    for (int i = 0; i < 4; ++i) {
        v += a * vnoise(p, 0x51a7u + uint(i) * 101u);
        p = mul(rot, p) * 2.02 + float2(17.1, 9.3);
        a *= 0.48;
    }
    return v;
}

float starHash(int2 q) {
    uint2 u = uint2(q + int2(1024, 2048));
    uint h = u.x * 1664525u + u.y * 1013904223u;
    h ^= h >> 16u;
    h *= 2246822519u;
    h ^= h >> 13u;
    h *= 3266489917u;
    h ^= h >> 16u;
    return float(h & 0x00ffffffu) / 16777216.0;
}

float3 renderStars(float2 uv, float aspect, float time, float visibility) {
    if (visibility <= 0.001) return float3(0.0, 0.0, 0.0);

    float2 refGrid = float2(floor(316.0 * aspect + 0.5), 316.0);
    int2 px = int2(floor(uv * refGrid));
    float3 total = float3(0.0, 0.0, 0.0);

    float h1 = starHash(px + int2(13, 91));
    if (h1 > 0.9958) {
        float mag = (h1 - 0.9958) / 0.0042;
        float h2 = starHash(px + int2(731, 199));
        float twinkle = 0.76 + 0.24 * sin(time * (1.0 + h2 * 2.2) + h2 * 40.0);
        float3 starTint = lerp(float3(1.0, 0.74, 0.48), float3(0.72, 0.88, 1.0), h2);
        starTint = lerp(starTint, float3(1.0, 1.0, 1.0), 0.38);
        total += starTint * (0.20 + 0.90 * mag * mag) * twinkle;
    }

    uint2 upx = uint2(max(px, int2(0, 0)));
    int2 cell = int2(upx / 18u);
    int2 local = int2(upx - uint2(cell) * 18u);
    float hb = starHash(cell + int2(301, 77));
    if (hb > 0.962) {
        int2 center = int2(
            int(floor(starHash(cell + int2(17, 5)) * 12.0)) + 3,
            int(floor(starHash(cell + int2(53, 89)) * 12.0)) + 3
        );
        int2 d = abs(local - center);
        float core = (max(d.x, d.y) == 0) ? 1.0 : 0.0;
        float arms = ((d.x + d.y) <= 1) ? 0.34 : 0.0;
        float br = max(core, arms);
        if (br > 0.0) {
            float tintSeed = starHash(cell + int2(191, 43));
            float twinkle = 0.84 + 0.16 * sin(time * 1.6 + tintSeed * 25.0);
            float3 c = lerp(float3(1.0, 0.80, 0.58), float3(0.75, 0.90, 1.0), tintSeed);
            total += c * br * 1.05 * twinkle;
        }
    }

    float2 guv = uv - float2(0.5, 0.5);
    guv.x *= aspect;
    float bd = (guv.y - guv.x * 0.42 + 0.08) * 4.2;
    float band = exp(-(bd * bd));
    float dust = fbmCloud(guv * 3.0 + float2(4.0, 2.0));
    float dustCut = smoothstep(0.36, 0.80, dust);
    float3 milkyWay = float3(0.018, 0.026, 0.046) * band * dustCut * smoothstep(0.40, 1.0, visibility);
    total += milkyWay;

    return total * visibility;
}

float3 acesFilm(float3 x) {
    return saturate((x * (2.51 * x + 0.03)) / (x * (2.43 * x + 0.59) + 0.14));
}

float2 evalProceduralRift(float2 worldPos, float seed, float baseDensity, float crackMix, float spaceOpenBias, float spaceOpenSlope) {
    float2 p = (floor(worldPos * 8.0) + 0.5) * 0.125;
    uint s0 = uint(max(0.0, floor(seed + 0.5)));

    float2 wCoarse = float2(vnoise(p * 0.062 + 3.1, s0 + 11u), vnoise(p * 0.062 + 19.7, s0 + 23u)) - 0.5;
    float2 wMid    = float2(vnoise(p * 0.190 + 7.4, s0 + 37u), vnoise(p * 0.190 + 41.2, s0 + 53u)) - 0.5;
    float2 wChip   = float2(vnoise(p * 0.600 + 11.3, s0 + 71u), vnoise(p * 0.600 + 29.8, s0 + 89u)) - 0.5;
    float2 pw = p + wCoarse * 5.8 + wMid * 1.9 + wChip * 0.65;

    float b1 = vnoise(pw * 0.068, s0 + 101u);
    float b2 = vnoise(pw * 0.145 + 13.7, s0 + 131u);
    float b3 = vnoise(pw * 0.300 + 27.1, s0 + 163u);
    float breach = b1 * 0.52 + b2 * 0.33 + b3 * 0.15;

    float2 q1Base = p + wCoarse * 5.2 + wMid * 1.5 + wChip * 0.42;
    float2 q1 = float2(0.927 * q1Base.x - 0.375 * q1Base.y, 0.375 * q1Base.x + 0.927 * q1Base.y);
    q1 *= float2(0.042, 0.135);
    float r1 = 1.0 - abs(2.0 * vnoise(q1 + 5.2, s0 + 197u) - 1.0);

    float2 q2Base = p + wCoarse * 4.5 + wMid * 1.3 + wChip * 0.38;
    float2 q2 = float2(0.829 * q2Base.x + 0.559 * q2Base.y, -0.559 * q2Base.x + 0.829 * q2Base.y);
    q2 *= float2(0.056, 0.175);
    float r2 = 1.0 - abs(2.0 * vnoise(q2 + 17.8, s0 + 229u) - 1.0);

    float clusterEnv = smoothstep(0.32, 0.66, b1 * 0.72 + b2 * 0.28);
    float r1s = saturate(r1);
    float r1sq = r1s * r1s;
    float crack1 = (r1sq * r1s * sqrt(r1s)) * (0.62 + 0.38 * clusterEnv);
    float r2s = saturate(r2);
    float r2sq = r2s * r2s;
    float crack2 = (r2sq * r2sq * r2s) * (0.42 + 0.58 * clusterEnv);
    float fissure = max(crack1, crack2 * 0.90);

    float satZone = smoothstep(0.40, 0.64, b1);
    float sat = vnoise(pw * 0.36 + 63.4, s0 + 263u) * satZone * 0.88;

    float f = max(breach, fissure * lerp(0.42, 0.84, crackMix));
    f = max(f, sat * 0.84);
    f += (vnoise(p * 0.78 + 91.2, s0 + 293u) - 0.5) * 0.042;
    float baseThresh = lerp(0.79, 0.54, saturate(baseDensity));
    float s = smoothstep(0.0, 1.0, spaceOpenBias + p.y * spaceOpenSlope);
    float midThresh = lerp(baseThresh, 0.38, smoothstep(0.0, 0.72, s));
    float thresh = lerp(midThresh, 0.08, smoothstep(0.62, 1.0, s));

    float d = f - thresh;
    float openMask = step(0.0, d);

    float rimFade = 1.0 - smoothstep(0.86, 0.99, s);
    float rimShade = 1.0;
    if (openMask < 0.5 && rimFade > 0.01) {
        if (d > -0.024 * rimFade) rimShade = 0.28;
        else if (d > -0.052 * rimFade) rimShade = 0.58;
    }
    return float2(openMask, rimShade);
}

float evalPeakRiftField(float2 worldPos, uint seed, float threshold) {
    float2 p = (floor(worldPos * 8.0) + 0.5) * 0.125;
    float2 coarse = float2(vnoise(p * 0.062 + 3.1, seed + 11u), vnoise(p * 0.062 + 19.7, seed + 23u)) - 0.5;
    float2 mid = float2(vnoise(p * 0.190 + 7.4, seed + 37u), vnoise(p * 0.190 + 41.2, seed + 53u)) - 0.5;
    float2 chips = float2(vnoise(p * 0.600 + 11.3, seed + 71u), vnoise(p * 0.600 + 29.8, seed + 89u)) - 0.5;
    float keep = smoothstep(0.36, 0.64, threshold);
    float2 warped = p + coarse * 5.8 + mid * 1.9 + chips * (0.65 * keep);
    float b1 = vnoise(warped * 0.068, seed + 101u);
    float b2 = vnoise(warped * 0.145 + 13.7, seed + 131u);
    float baseField = b1 * 0.61 + b2 * 0.39;
    if (keep == 0.0) return baseField;
    float b3 = vnoise(warped * 0.300 + 27.1, seed + 163u);
    float breach = lerp(baseField, b1 * 0.52 + b2 * 0.33 + b3 * 0.15, keep);
    if (keep <= 0.001) return breach;

    float2 a = p + coarse * 5.2 + mid * 1.5 + chips * 0.42;
    float2 b = p + coarse * 4.5 + mid * 1.3 + chips * 0.38;
    float2 q1 = float2(0.927 * a.x - 0.375 * a.y, 0.375 * a.x + 0.927 * a.y) * float2(0.042, 0.135);
    float2 q2 = float2(0.829 * b.x + 0.559 * b.y, -0.559 * b.x + 0.829 * b.y) * float2(0.056, 0.175);
    float r1 = saturate(1.0 - abs(2.0 * vnoise(q1 + 5.2, seed + 197u) - 1.0));
    float r2 = saturate(1.0 - abs(2.0 * vnoise(q2 + 17.8, seed + 229u) - 1.0));
    float envelope = smoothstep(0.32, 0.66, b1 * 0.72 + b2 * 0.28);
    float crack1 = r1 * r1 * r1 * sqrt(r1) * (0.62 + 0.38 * envelope);
    float r2sq = r2 * r2;
    float crack2 = r2sq * r2sq * r2 * (0.42 + 0.58 * envelope);
    float sat = vnoise(warped * 0.36 + 63.4, seed + 263u) * smoothstep(0.40, 0.64, b1) * 0.88;
    float f = max(breach, max(crack1, crack2 * 0.90) * (0.7476 * keep));
    f = max(f, sat * (0.84 * keep));
    return f + (vnoise(p * 0.78 + 91.2, seed + 293u) - 0.5) * (0.042 * keep);
}

float2 evalPeakRift(float2 worldPos, float seed) {
    float2 cell = worldPos + float2(512.0, 864.0);
    if (any(cell <= 0.0) || cell.x >= 1024.0 || cell.y >= 1457.0) return float2(1.0, 1.0);
    float threshold = PeakWallTex.SampleLevel(LinearClamp, cell / float2(1024.0, 1728.0), 0);
    if (threshold <= 0.004) return float2(1.0, 1.0);
    float d = evalPeakRiftField(worldPos, uint(seed), threshold) - threshold;
    if (d >= 0.0) return float2(1.0, 1.0);
    float fade = smoothstep(0.02, 0.12, threshold);
    float shade = 1.0;
    if (fade > 0.01) shade = d > -0.024 * fade ? 0.28 : d > -0.052 * fade ? 0.58 : 1.0;
    return float2(0.0, shade);
}

float2 evalWorldRift(float2 worldPos, float peak, float seed, float density, float crack, float openBias, float openSlope) {
    float2 rift = float2(1.0, 1.0);
    [branch] if (peak >= 0.5) {
        rift = evalPeakRift(worldPos, seed);
    } else {
        rift = evalProceduralRift(worldPos, seed, density, crack, openBias, openSlope);
    }
    return rift;
}

#include "CloudVolume.hlsl"
#include "WarpLens.hlsl"

float2 CelestialUV(float2 uv) {
    return (WarpActive > 0.5 && WarpTime > CargoAt) ? LensUV(uv, Aspect, WarpTime, DestinationStar) : uv;
}

float4 SkyPs(Vert i) : SV_Target {
    float2 uv = float2(i.uv.x, 1.0 - i.uv.y);
    float3 rd = screenToDir(uv, Aspect);
    float3 sunDir = screenToDir(SunUV, Aspect);

    float altS = saturate(AtmAlt);
    float camH = 50.0 + 22000.0 * pow(max(1e-4, altS), 2.2);
    float3 ro = float3(0.0, camH, 0.0);

    float3 skyCol, sunTrans;
#ifdef TM_TEST_RESOLVE
    float4 atmosphere = Tex0.SampleLevel(LinearClamp, i.uv, 0);
    skyCol = atmosphere.rgb; sunTrans = atmosphere.aaa;
#elif defined(TM_TEST_NO_ATMOSPHERE)
    skyCol = 0.0; sunTrans = 1.0;
#else
    computeAtmosphere(ro, rd, sunDir, AtmDensity, AtmAlt, Rain, Storm, skyCol, sunTrans);
#endif

    float dayVis = smoothstep(-0.085, 0.13, sunDir.y);
    float sunsetAmt = smoothstep(-0.065, 0.025, sunDir.y) * (1.0 - smoothstep(0.05, 0.25, sunDir.y));
    float3 rdCloud = normalize(float3((uv.x - 0.5) * Aspect * 0.92, (uv.y - CamPitch) * 0.86 + 0.015 * (1.0 - CloudSeaFactor), -1.0));
    float3 sunDir3D = screenToDir(SunUV, Aspect);
    float sunAzS = pow(max(1e-4, dot(safeNorm2(rdCloud.xz), safeNorm2(sunDir3D.xz))), 2.2);
    float skyBrightness = dot(skyCol, float3(0.25, 0.60, 0.15));
    float nightMask = 1.0 - smoothstep(-0.08, 0.06, sunDir.y);
    float highAltDayStar = smoothstep(0.84, 0.99, AtmAlt);
    float starVis = saturate(1.0 - skyBrightness * 14.0) * max(nightMask, highAltDayStar);
    starVis = max(starVis, 1.0 - AtmDensity);
    starVis *= (1.0 - smoothstep(0.04, 0.40, Rain) * AtmDensity);
    starVis *= lerp(1.0, smoothstep(0.10, 0.42, uv.y), AtmDensity);
    starVis *= cloudSeaStarVisibility(rdCloud);
    float2 celestialUv = CelestialUV(uv);
    float3 col = skyCol + renderStars(celestialUv, Aspect, Time, starVis);

    float spaceLimb = smoothstep(0.35, 1.0, SeaElevation);
    if (spaceLimb > 0.01) {
        float rCam = CLOUD_RP + CamCloudKm;
        float3 roC = float3(0.0, rCam, 0.0);
        float b = dot(roC, rdCloud);
        float closestR = b < 0.0 ? length(roC - rdCloud * b) : rCam;
        float altAboveTop = max(0.0, closestR - (CLOUD_RP + CLOUD_H_TOP));
        float limbTight = exp(-altAboveTop * lerp(0.65, 1.15, spaceLimb));
        float limbSoft = exp(-altAboveTop * lerp(0.18, 0.34, spaceLimb));
        float3 limbDay = lerp(float3(0.10, 0.38, 1.05), float3(0.36, 0.78, 1.35), limbTight);
        float3 limbSunset = lerp(float3(0.42, 0.16, 0.34), float3(1.28, 0.46, 0.14), sunAzS);
        float3 limbCol = lerp(limbDay, limbSunset, sunsetAmt * 0.88);
        float3 finalLimb = lerp(float3(0.012, 0.025, 0.058), limbCol, dayVis) * (1.0 - 0.30 * BelowStorm);
        col += finalLimb * (limbTight * 0.58 + limbSoft * 0.16) * spaceLimb;
    }
    float2 dSun = (celestialUv - SunScreenUV) * float2(Aspect, 1.0);
    float distSun = length(dSun);
    float sunRadius = lerp(0.022, 0.028, AtmDensity);
    float edgeSoft = lerp(0.0022, 0.0085, AtmDensity);
    float sunDisc = 1.0 - smoothstep(sunRadius - edgeSoft, sunRadius + edgeSoft, distSun);
    float haloTight = exp(-distSun * lerp(34.0, 11.0, AtmDensity)) * lerp(0.14, 0.52, AtmDensity);
    float haloWide = exp(-distSun * 4.8) * 0.16 * AtmDensity;
    float3 atmSunCol = lerp(float3(1.0, 0.36, 0.10), float3(1.0, 0.95, 0.84), saturate(sunTrans.g * 1.25));
    float3 sunCol = lerp(float3(1.0, 0.97, 0.92), atmSunCol, AtmDensity);
    float sunAboveBottom = smoothstep(-0.06, -0.005, SunUV.y);
    float sunRainDim = (1.0 - 0.85 * Rain) * (1.0 - 0.90 * Storm);
    col += sunCol * (sunDisc * 2.8 + (haloTight + haloWide) * sunAboveBottom) * sunRainDim * smoothstep(-0.08, 0.02, SunUV.y);

#ifdef TM_TEST_RESOLVE
    float4 clouds = TestCloudTex.SampleLevel(LinearClamp, i.uv, 0);
#elif defined(TM_TEST_NO_CLOUDS)
    float4 clouds = 0.0;
#else
    float4 clouds = marchVolumetricClouds(uv, rdCloud, sunDir3D, dayVis, sunsetAmt);
#endif
    float cloudAlpha = clouds.a;
    col = col * (1.0 - cloudAlpha) + clouds.rgb;
    if (NearFlash.w > 0.002) {
        float2 dAir = (uv - NearFlash.xy) * float2(Aspect * 0.80, 1.15) / max(0.08, NearFlash.z);
        float airGlow = exp(-dot(dAir, dAir) * 1.35) * 0.14 * CloudFactor;
        col += float3(0.58, 0.74, 1.00) * airGlow * NearFlash.w;
    }

    if (Rain > 0.005) {
        float slant1 = 0.16 + 0.20 * Storm;
        float slant2 = 0.24 + 0.26 * Storm;
        float2 rUv1 = float2(uv.x * 3.8 + uv.y * slant1, uv.y * 3.4 + RainScroll * 3.2);
        float2 rUv2 = float2(uv.x * 6.0 + uv.y * slant2 + 0.41, uv.y * 5.0 + RainScroll * 4.8);
        float r1 = Tex1.SampleLevel(LinearMirror, rUv1, 0).a;
        float r2 = Tex1.SampleLevel(LinearMirror, rUv2, 0).a * (0.50 + 0.22 * Storm);
        float rainRaw = (r1 + r2) * Rain * (0.85 + 0.30 * Storm);

        float gustSheet = 0.0;
        if (Storm > 0.01) {
            float slant3 = 0.34 + 0.22 * Storm;
            float2 rUv3 = float2(uv.x * 2.5 + uv.y * slant3 + 0.19, uv.y * 2.4 + RainScroll * 6.4);
            float r3 = Tex1.SampleLevel(LinearMirror, rUv3, 0).a;
            float gust = 0.55 + 0.45 * fbmCloud(float2(uv.x * 2.8 - Time * 1.15, uv.y * 0.9 + Time * 0.35));
            rainRaw += r3 * Storm * 0.72 * gust;
            float mist = (0.35 + 0.65 * gust) * (1.0 - smoothstep(0.15, 0.95, uv.y));
            gustSheet = mist * Storm * 0.14;
        }

        float rainMask = clamp(rainRaw, 0.0, 0.75 + 0.17 * Storm);
        float dayLit = smoothstep(-0.08, 0.15, sunDir.y);
        float warmRim = smoothstep(-0.06, 0.03, sunDir.y) * (1.0 - smoothstep(0.05, 0.24, sunDir.y));
        float3 rainTint = lerp(float3(0.12, 0.16, 0.24), float3(0.55, 0.62, 0.72), dayLit);
        rainTint = lerp(rainTint, float3(0.75, 0.48, 0.34), warmRim * 0.45 * (1.0 - Storm));
        rainTint = lerp(rainTint, float3(0.16, 0.22, 0.32), Storm * 0.68);
        float2 dRainNear = (uv - NearFlash.xy) * float2(Aspect * 0.72, 1.0) / max(0.12, NearFlash.z);
        float nearRainLit = NearFlash.w * (0.18 + 0.72 * exp(-dot(dRainNear, dRainNear) * 0.95));
        float rainFlash = nearRainLit * 0.70 + (FarFlashA.w + FarFlashB.w) * 0.16;
        rainTint += float3(0.74, 0.88, 1.00) * rainFlash;
        col = lerp(col, col + rainTint * (0.45 + 0.18 * Storm), rainMask);
        if (gustSheet > 0.001) {
            float3 mistCol = lerp(float3(0.02, 0.03, 0.06), float3(0.06, 0.08, 0.13), dayLit) + float3(0.22, 0.32, 0.48) * rainFlash;
            col = lerp(col, mistCol, gustSheet);
        }
    }

    float3 mapped = acesFilm(max(col, 0.0));
    float cloudTrans = 1.0 - cloudAlpha * 0.85;
    return float4(mapped, cloudTrans);
}

float4 RiftPs(Vert i) : SV_Target {
    float2 skyUv = float2(i.uv.x, 1.0 - i.uv.y);
    float2 worldPos = CamWorld + (skyUv - 0.5) * ViewWorldSize;
    float2 rift = evalWorldRift(worldPos, Peak, RiftSeed, RiftDensity, RiftCrack, SpaceOpenBias, SpaceOpenSlope);
    float openMask = rift.x;
    float rimShade = rift.y;
    if (openMask > 0.5) {
        float3 sky = Tex0.SampleLevel(PointClamp, i.uv, 0).rgb;
        return float4(sky, 1.0);
    }
    if (rimShade < 0.999) {
        return float4(0.0, 0.0, 0.0, 1.0 - rimShade);
    }
    return float4(0.0, 0.0, 0.0, 0.0);
}

float solarDiscVisibility(float transmission) {
    return transmission * smoothstep(0.42, 0.96, transmission);
}

float distSun(float2 uv) {
    return length((uv - Sun) * float2(SunAspect, 1.0));
}

float SunMaskPs(Vert i) : SV_Target {
    float r = distSun(i.uv);
    if (r >= Radius) return 0.0;
    int2 cell = int2(i.position.xy) - Crop.xy;
    if (any(cell < 0) || any(cell >= Crop.zw)) return 0.0;

    int2 p = cell * Samples;
    float sum = 0.0;
    float invSamples = 1.0 / float(Samples);
    [loop]
    for (int y = 0; y < Samples; ++y) {
        [loop]
        for (int x = 0; x < Samples; ++x) {
            float terrainA = Tex1.Load(int3(p + int2(x, y), 0)).a;
            if (terrainA >= 0.999) continue;

            float2 nativeUv = (float2(Crop.xy + cell) + (float2(x, y) + 0.5) * invSamples) / Grid;
            float2 skyUv = float2(nativeUv.x, (Flipped != 0) ? nativeUv.y : (1.0 - nativeUv.y));
            float2 worldPos = SunCamWorld + (skyUv - 0.5) * SunViewWorldSize;

            float openMask = evalWorldRift(worldPos, SunPeak, SunRiftSeed, SunRiftDensity, SunRiftCrack, SunSpaceOpenBias, SunSpaceOpenSlope).x;
            if (openMask < 0.5) continue;

            float skyA = Tex0.SampleLevel(LinearClamp, float2(skyUv.x, 1.0 - skyUv.y), 0).a;
            float transmission = saturate((skyA - 0.15) / 0.85);
            float skyVis = smoothstep(0.14, 1.0, 0.15 + 0.85 * solarDiscVisibility(transmission));
            sum += skyVis * (1.0 - terrainA);
        }
    }
    return (sum / float(Samples * Samples)) * (1.0 - smoothstep(Radius * 0.32, Radius, r));
}

float SunScatterPs(Vert i) : SV_Target {
    float r = distSun(i.uv);
    if (r >= Reach + Radius) return 0.0;
    float2 dir = (Sun - i.uv) / max(r, 0.0001);
    float start = max(0.0, r - Radius);
    float end = min(r, Reach);
    float stepWidth = max(0.0, end - start) / 32.0;
    float beam = 0.0;
    [loop]
    for (int j = 0; j < 32; ++j) {
        float d = start + (j + 0.5) * stepWidth;
        float travel = d / max(0.001, Reach);
        float taper = 1.0 - smoothstep(0.58, 1.0, travel);
        float emitter = 0.26 + 0.74 * exp2(-7.0 * max(0.0, r - d) / max(0.01, Radius));
        beam += Tex0.SampleLevel(LinearClamp, i.uv + dir * d, 0).r * exp2(-3.8 * travel) * taper * emitter;
    }
    float localGlow = 0.008 * Tex0.SampleLevel(LinearClamp, i.uv, 0).r;
    return localGlow + beam * stepWidth * (2.5 / max(0.08, Radius));
}

float4 SunCompositePs(Vert i) : SV_Target {
    float v = Tex0.SampleLevel(LinearClamp, i.uv, 0).r;
    return float4(Debug > 0.5 ? v.xxx : Tint * v * Strength, 0.0);
}

static const float RIFT_LIGHT_OVERSCAN = 1.32;

float RiftLightMaskPs(Vert i) : SV_Target {
    float2 texel = float2(abs(ddx(i.uv.x)), abs(ddy(i.uv.y)));
    float sum = 0.0;
    [loop]
    for (int y = 0; y < 2; ++y) {
        [loop]
        for (int x = 0; x < 2; ++x) {
            float2 subUv = i.uv + (float2(x, y) - 0.5) * 0.5 * texel;
            float2 skyUv = (float2(subUv.x, 1.0 - subUv.y) - 0.5) * RIFT_LIGHT_OVERSCAN + 0.5;
            float2 worldPos = CamWorld + (skyUv - 0.5) * ViewWorldSize;
            sum += evalWorldRift(worldPos, Peak, RiftSeed, RiftDensity, RiftCrack, SpaceOpenBias, SpaceOpenSlope).x;
        }
    }
    return sum * 0.25;
}

float RiftLightBlurPs(Vert i) : SV_Target {
    static const float w[7] = {
        0.155291, 0.144220, 0.115521, 0.079812, 0.047544, 0.024429, 0.010828
    };
    float2 stepUv = float2(RiftBlurStepX, RiftBlurStepY);
    float acc = Tex0.SampleLevel(LinearClamp, i.uv, 0).r * w[0];
    [unroll]
    for (int k = 1; k <= 6; ++k) {
        float2 off = stepUv * float(k);
        acc += (Tex0.SampleLevel(LinearClamp, i.uv + off, 0).r +
                Tex0.SampleLevel(LinearClamp, i.uv - off, 0).r) * w[k];
    }
    return acc;
}

float4 RiftLightCompPs(Vert i) : SV_Target {
    float2 topDownUv = float2(i.uv.x, (RiftLightFlipped != 0) ? (1.0 - i.uv.y) : i.uv.y);
    float2 sampleUv = (topDownUv - 0.5) * (1.0 / RIFT_LIGHT_OVERSCAN) + 0.5;
    float core = Tex0.SampleLevel(LinearClamp, sampleUv, 0).r;
    float halo = Tex1.SampleLevel(LinearClamp, sampleUv, 0).r;
    float local = saturate(core * 0.72 + halo * 0.82);
    float3 dayRgb = RiftLightColor * (RiftAmbientStrength + RiftLightStrength * local);
    float flashLocal = saturate(core * 0.65 + halo * 0.98);
    float3 flashRgb = float3(0.76, 0.88, 1.00) * (RiftLightningAmbient + RiftLightningStrength * flashLocal);
    float3 lightRgb = (dayRgb + flashRgb) * RiftInvHdrScale;
    return float4(lightRgb, 0.0);
}
