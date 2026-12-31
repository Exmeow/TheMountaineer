cbuffer EmpFrame : register(b0) {
    float Age, Strength, Exposure, Buildup;
    float Interference, Time, SurfacePhase, SurfaceStrength;
    float2 EmpCamWorld, EmpViewWorldSize;
    float EmpYSign, BlurOnly, BulletTimeAmount, BulletTimePhase;
    float WarpTime;
    float2 DestinationStar;
    float WarpActive;
    float2 CargoUV;
    float WarpAspect, WarpPixelPerfect;
    float4 CargoOrigins[32];
    float2 FilmGrid;
    float FilmZoom, FilmReserved;
};

#include "PeakSurface.hlsl"
Texture2D<float4> Scene : register(t0);
Texture2D<float4> Terrain : register(t1);
SamplerState LinearClamp : register(s0);

static const float Recovery = 1.15;
static const float PeakBlurRadius = 0.056;

float3 SceneAt(float2 uv) {
    return Scene.SampleLevel(LinearClamp, uv, 0).rgb;
}

float4 EmpSurfacePs(float4 position : SV_Position, float2 uv : TEXCOORD0) : SV_Target {
    float coverage = Terrain.Load(int3(position.xy, 0)).a;
    float arcEnv = empArc(SurfacePhase, SurfaceStrength) * 0.78;
    float3 arc = 0.0;
    [branch] if (coverage > 0.0 && arcEnv > 0.001) {
        float2 screenUv = float2(uv.x, (uv.y - 0.5) * EmpYSign + 0.5);
        float2 worldPos = EmpCamWorld + (screenUv - 0.5) * EmpViewWorldSize;
        arc = evalEmpSurfaceDischarge(worldPos, screenUv, 0.08, arcEnv, empImpact(SurfacePhase), Time) * coverage;
    }
    return float4(arc, 0.0);
}
float EmpHash(int2 q, uint salt) {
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

float3 SplitAt(float2 uv, float split) {
    return float3(SceneAt(uv - float2(split, 0)).r, SceneAt(uv).g, SceneAt(uv + float2(split, 0)).b);
}

float3 SampleHoriz(float2 uv, float radius, float split) {
    float3 color = SceneAt(uv);
    if (radius > 0.0) {
        static const float weights[6] = {0.18, 0.15, 0.12, 0.08, 0.04, 0.02};
        color = SplitAt(uv, split) * weights[0];
        [unroll] for (int i = 1; i <= 5; ++i) {
            float2 dx = float2(radius * (i / 5.0), 0.0);
            color += (SplitAt(uv - dx, split) + SplitAt(uv + dx, split)) * weights[i];
        }
    } else if (split > 0.0) {
        color = SplitAt(uv, split);
    }
    return color;
}

float TearOffset(float y) {
    int ta = int(floor(Time * 48.0)), tb = int(floor(Time * 30.0));
    int rowA = int(floor(y * 58.0)), rowB = int(floor(y * 17.0));
    float a = step(0.84, EmpHash(int2(rowA, ta), 0u));
    float b = step(0.87, EmpHash(int2(rowB, tb), 7u));
    return a * (EmpHash(int2(rowA + 13, ta), 13u) - 0.5) * 0.095
         + b * (EmpHash(int2(rowB + 29, tb), 29u) - 0.5) * 0.065;
}

float3 ElectronicNoise(float2 uv, float2 resolution) {
    int ta = int(floor(Time * 45.0)), tb = int(floor(Time * 28.0));
    int rowA = int(floor(uv.y * 56.0)), rowB = int(floor(uv.y * 17.0));
    int seg = int(floor(uv.x * 7.0 + EmpHash(int2(rowA, ta), 0u) * 4.0));
    float barA = step(0.83, EmpHash(int2(rowA, ta), 0u)) * step(0.28, EmpHash(int2(rowA * 3 + seg, ta + 19), 19u));
    float barB = step(0.88, EmpHash(int2(rowB, tb + 5), 5u));
    float hot = step(0.955, EmpHash(int2(rowA, ta + 41), 41u)) * barA;
    float bandA = pow(saturate(1.0 - abs(frac(uv.y * 1.35 - Time * 3.8) * 2.0 - 1.0)), 5.0);
    float bandB = pow(saturate(1.0 - abs(frac(uv.y * 2.60 + Time * 6.4) * 2.0 - 1.0)), 7.0);
    float scan = sin(uv.y * resolution.y * 1.45 - Time * 72.0) * 0.5 + 0.5;
    int ts = int(floor(Time * 52.0));
    int2 snowCell = int2(floor(uv * resolution)) + ts * int2(14, 29);
    float snow = EmpHash(snowCell, 53u);
    return float3(0.18, 0.96, 1.00) * (barA * 0.28 + barB * 0.16 + bandA * 0.18 + bandB * 0.12 + scan * 0.045)
         + float3(0.85, 0.98, 1.00) * (hot * 0.38)
         + float3(0.65, 0.95, 1.00) * ((snow - 0.5) * 0.24 + step(0.955, snow) * 0.34);
}

float3 ApplyBulletTimeGrade(float3 baseColor, float2 uv, float2 warpedUv, float bt, float phase, float ratio) {
    float2 d = uv - 0.5;
    float2 normD = d * 2.0;
    float r = length(normD);
    float edgeMask = smoothstep(0.32, 1.25, r);
    float edgePow = pow(edgeMask, 1.35);

    float2 dir = d / max(length(d), 1e-4);
    float pulse = 1.0 + 0.045 * sin(phase * 2.4);

    float blurSpan = 0.032 * bt * edgePow * pulse;
    float3 radialColor = baseColor;
    if (blurSpan > 0.0004) {
        static const float wTap[5] = { 0.30, 0.24, 0.19, 0.15, 0.12 };
        radialColor = baseColor * wTap[0];
        [unroll] for (int i = 1; i <= 4; ++i) {
            float t = i / 4.0;
            float2 tapUv = saturate(warpedUv - dir * (blurSpan * t));
            radialColor += SceneAt(tapUv) * wTap[i];
        }
    }

    float chroma = 0.0082 * bt * edgeMask * edgeMask * pulse;
    if (chroma > 0.0002) {
        float2 splitVec = dir * float2(chroma, chroma * ratio);
        float rCh = SceneAt(saturate(warpedUv + splitVec)).r;
        float bCh = SceneAt(saturate(warpedUv - splitVec)).b;
        radialColor.r = lerp(radialColor.r, rCh, 0.65 * edgeMask);
        radialColor.b = lerp(radialColor.b, bCh, 0.72 * edgeMask);
    }

    float3 color = lerp(baseColor, radialColor, saturate(bt * (0.25 + 0.75 * edgeMask)));

    float luma = dot(color, float3(0.299, 0.587, 0.114));
    float3 cool = lerp(color, float3(luma, luma, luma), 0.24) * float3(0.74, 1.07, 1.13);
    float3 cyanLift = float3(0.010, 0.048, 0.056) * saturate(1.0 - luma * 0.65);
    float3 graded = cool + cyanLift * (0.72 + 0.45 * edgeMask);
    color = lerp(color, graded, bt * (0.68 + 0.24 * edgeMask));

    float vignette = smoothstep(0.54, 1.38, r) * 0.30 * bt;
    color = lerp(color, color * float3(0.32, 0.72, 0.80), vignette);
    return max(0.0, color);
}

float4 EmpPs(float4 position : SV_Position, float2 uv : TEXCOORD0) : SV_Target {
    uint w, h;
    Scene.GetDimensions(w, h);
    float ratio = float(h) / float(w);

    float bt = saturate(BulletTimeAmount);
    float2 sampleUv = uv;
    if (bt > 0.0001) {
        float2 d = uv - 0.5;
        float r = length(d * 2.0);
        float edgeMask = smoothstep(0.30, 1.28, r);
        float stretch = (0.125 + 0.008 * sin(BulletTimePhase * 2.4)) * bt * edgeMask * edgeMask;
        sampleUv = saturate(0.5 + d * (1.0 - stretch));
    }

    float3 color;
    if (BlurOnly > 0.0) {
        float edgeGain = 0.82 + 0.84 * abs(sampleUv.x - 0.5);
        float split = PeakBlurRadius * 0.32 * BlurOnly * edgeGain * ratio;
        color = SampleHoriz(sampleUv, PeakBlurRadius * BlurOnly * ratio, split);
    } else if (Strength <= 0.0) {
        float jx = sin(Time * 78.0) * 0.55 + sin(Time * 123.0 + 1.7) * 0.45;
        float jy = cos(Time * 71.0 + 0.8) * 0.55 + sin(Time * 113.0 + 2.4) * 0.45;
        color = SceneAt(saturate(sampleUv + float2(jx * ratio, jy) * (0.0155 * Buildup)));
    } else {
        float attack = smoothstep(0.0, 0.014, Age);
        float shake = attack * exp(-Age * 4.4) * (1.0 - smoothstep(0.50, 0.82, Age));
        float blur = attack * exp(-Age * 3.8) * (1.0 - smoothstep(0.46, 0.78, Age));
        float split = attack * exp(-Age * 3.1) * (1.0 - smoothstep(0.58, 0.98, Age));
        float punch = attack * exp(-Age * 9.0) * (1.0 - smoothstep(0.20, 0.36, Age));
        float ghostSep = smoothstep(0.012, 0.075, Age) * exp(-max(0.0, Age - 0.06) * 1.95) * (1.0 - smoothstep(0.76, Recovery, Age));
        float ghostAlpha = smoothstep(0.010, 0.065, Age) * (1.0 - smoothstep(0.56, Recovery, Age));

        float2 baseUv = (sampleUv - 0.5) * (1.0 - lerp(0.024, 0.042, Exposure) * Strength * punch) + 0.5;
        float waveX = sin(Age * 155.0) * 0.62 + sin(Age * 242.0 + 1.1) * 0.38;
        float waveY = cos(Age * 185.0 + 0.4) * 0.14;
        baseUv += float2(waveX * ratio, waveY) * (lerp(0.68, 1.0, Exposure) * 0.038 * Strength * shake);
        baseUv = saturate(baseUv);
        float interference = Interference * Strength * attack * exp(-Age * 2.2) * (1.0 - smoothstep(0.68, Recovery, Age));
        if (interference > 0.0) baseUv.x = saturate(baseUv.x + TearOffset(sampleUv.y) * interference);

        float blurRadius = lerp(0.65, 1.0, Exposure) * PeakBlurRadius * Strength * blur * ratio;
        float edgeGain = 0.82 + 0.84 * abs(sampleUv.x - 0.5);
        float splitX = lerp(0.48, 1.0, Exposure) * 0.040 * Strength * split * edgeGain * ratio;
        color = SampleHoriz(baseUv, blurRadius, splitX);

        float sep = lerp(0.65, 1.0, Exposure) * 0.052 * Strength * ghostSep * ratio;
        float ghostMix = lerp(0.42, 0.56, Exposure) * Strength * ghostAlpha;
        if (ghostMix > 0.001 && sep > 0.0002) {
            float2 dx = float2(sep, 0.0);
            float3 nearL = SceneAt(baseUv - dx * 0.55), nearR = SceneAt(baseUv + dx * 0.55);
            float3 farL = SceneAt(baseUv - dx), farR = SceneAt(baseUv + dx);
            float3 ghost = (nearL + nearR) * 0.28 + (farL + farR) * 0.22;
            ghost.rb = lerp(ghost.rb, float2(farL.r, farR.b), 0.24 * split);
            color = lerp(color, ghost, ghostMix);
        }
        float edge = length((sampleUv - 0.5) * float2(1.45, 1.25));
        float vignette = smoothstep(0.42, 1.05, edge) * lerp(0.32, 0.48, Exposure) * Strength * max(blur * 0.9, ghostAlpha * 0.55);
        color *= 1.0 - vignette;
        if (interference > 0.0) color += interference * ElectronicNoise(sampleUv, float2(w, h));
    }

    if (bt > 0.0001)
        color = ApplyBulletTimeGrade(color, uv, sampleUv, bt, BulletTimePhase, ratio);

    return float4(max(0.0, color), 1.0);
}
