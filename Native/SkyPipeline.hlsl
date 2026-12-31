#include "TheMountaineerSky.hlsl"
#include "PeakSurface.hlsl"
#include "PeakStorm.hlsl"

#ifndef TM_TEST_RESOLVE
Texture2D<float4> TestCloudTex : register(t2);
#endif
SamplerState LinearWrap : register(s3);

float4 AtmospherePs(Vert i) : SV_Target {
    float2 uv = float2(i.uv.x, 1.0 - i.uv.y);
    float3 rd = screenToDir(uv, Aspect), sunDir = screenToDir(SunUV, Aspect);
    float camH = 50.0 + 22000.0 * pow(max(1e-4, saturate(AtmAlt)), 2.2);
    float3 skyCol, sunTrans;
    computeAtmosphere(float3(0.0, camH, 0.0), rd, sunDir, AtmDensity, AtmAlt, Rain, Storm, skyCol, sunTrans);
    return float4(skyCol, sunTrans.g);
}

float4 CloudPs(Vert i) : SV_Target {
    float2 uv = float2(i.uv.x, 1.0 - i.uv.y);
    float3 rd = normalize(float3((uv.x - 0.5) * Aspect * 0.92, (uv.y - CamPitch) * 0.86 + 0.015 * (1.0 - CloudSeaFactor), -1.0));
    float3 sunDir = screenToDir(SunUV, Aspect);
    float dayVis = smoothstep(-0.085, 0.13, sunDir.y);
    float sunsetAmt = smoothstep(-0.065, 0.025, sunDir.y) * (1.0 - smoothstep(0.05, 0.25, sunDir.y));
    return marchVolumetricClouds(uv, rd, sunDir, dayVis, sunsetAmt);
}


float4 sampleCloudVolumeLut(float3 p, float lod, float coverShift, float stormMix) {
    float h = length(p) - CLOUD_RP;
    if (h <= CLOUD_H_BOT || h >= CLOUD_H_TOP) return 0.0;
    float hn = (h - CLOUD_H_BOT) / (CLOUD_H_TOP - CLOUD_H_BOT);
    float2 xz = p.xz * 0.255 + CloudWind * 0.90 + float2(hn * 0.26, -hn * 0.16);

    float nMacro = Tex0.SampleLevel(LinearWrap, xz * (0.52 / 16.0), lod * 1.96).r;

    float towerMaskMax = smoothstep(0.22, 0.80, nMacro * 0.56 + 0.44);
    float localTopMax = min(1.0, lerp(0.36, 1.00, towerMaskMax) + stormMix * 0.12);
    if (hn >= localTopMax + 0.04) return 0.0;

    float seaBlanket = 0.22 * CloudSeaFactor * (1.0 - smoothstep(0.20, 0.65, hn));
    float baseThresh = coverShift - seaBlanket;
    float altErode = smoothstep(0.26, 0.96, hn) * 0.18;
    float fineWeight = 0.08 * (1.0 - smoothstep(0.02, 0.38, lod));
    if (nMacro * 0.50 + 0.38 + 0.5 * fineWeight + 0.06 <= baseThresh + altErode) return 0.0;

    float2 uvPuff = (xz * 1.44 + CloudWind * 0.34 + float2(hn * 0.68, -hn * 0.44)) * (1.0 / 16.0);
    float nPuff = Tex0.SampleLevel(LinearWrap, uvPuff, lod * 2.8).g;
    float nFine = fineWeight > 0.004
        ? Tex0.SampleLevel(LinearWrap, (xz * 2.65 + CloudWind * 0.48 + float2(hn * 1.8, hn * 1.4)) * (1.0 / 32.0), lod * 1.6).b
        : 0.5;

    float towerMask = smoothstep(0.22, 0.80, nMacro * 0.56 + nPuff * 0.44);
    float localTop = min(1.0, lerp(0.36, 1.00, towerMask) + stormMix * 0.12);
    float topSoft = lerp(0.30, 0.44, lod);
    float vProf = smoothstep(0.0, 0.18, hn) * (1.0 - smoothstep(localTop - topSoft, localTop + 0.04, hn));
    if (vProf <= 0.001) return 0.0;

    float shape = nMacro * 0.50 + nPuff * 0.38 + (nFine - 0.5) * fineWeight + 0.06;
    float d = smoothstep(baseThresh + altErode, baseThresh + altErode + lerp(0.24, 0.38, lod), shape) * vProf;
    d *= lerp(0.68, 1.0, d);
    d = saturate(d * lerp(1.24, 1.54, CloudSeaFactor));
    return float4(d, hn, nMacro, nPuff);
}

float sampleCloudShadowLut(float3 p, float shadowLod, float coverShift, float stormMix) {
    float h = length(p) - CLOUD_RP;
    if (h <= CLOUD_H_BOT || h >= CLOUD_H_TOP) return 0.0;
    float hn = (h - CLOUD_H_BOT) / (CLOUD_H_TOP - CLOUD_H_BOT);
    float2 xz = p.xz * 0.255 + CloudWind * 0.90 + float2(hn * 0.26, -hn * 0.16);

    float nMacro = Tex0.SampleLevel(LinearWrap, xz * (0.52 / 16.0), shadowLod * 1.96).r;

    float towerMaskMax = smoothstep(0.22, 0.80, nMacro * 0.56 + 0.44);
    float localTopMax = min(1.0, lerp(0.36, 1.00, towerMaskMax) + stormMix * 0.12);
    if (hn >= localTopMax + 0.04) return 0.0;

    float seaBlanket = 0.22 * CloudSeaFactor * (1.0 - smoothstep(0.20, 0.65, hn));
    float baseThresh = coverShift - seaBlanket;
    float altErode = smoothstep(0.26, 0.96, hn) * 0.18;
    if (nMacro * 0.50 + 0.44 <= baseThresh + altErode) return 0.0;

    float2 uvPuff = (xz * 1.44 + CloudWind * 0.34 + float2(hn * 0.68, -hn * 0.44)) * (1.0 / 16.0);
    float nPuff = Tex0.SampleLevel(LinearWrap, uvPuff, shadowLod * 2.8).g;

    float towerMask = smoothstep(0.22, 0.80, nMacro * 0.56 + nPuff * 0.44);
    float localTop = min(1.0, lerp(0.36, 1.00, towerMask) + stormMix * 0.12);
    float topSoft = lerp(0.30, 0.44, shadowLod);
    float vProf = smoothstep(0.0, 0.18, hn) * (1.0 - smoothstep(localTop - topSoft, localTop + 0.04, hn));
    if (vProf <= 0.001) return 0.0;

    float shape = nMacro * 0.50 + nPuff * 0.38 + 0.06;
    float d = smoothstep(baseThresh + altErode, baseThresh + altErode + lerp(0.24, 0.38, shadowLod), shape) * vProf;
    d *= lerp(0.68, 1.0, d);
    return saturate(d * lerp(1.24, 1.54, CloudSeaFactor));
}

float flashHash(float2 xy, float r, uint salt) {
    int2 q = int2(floor(xy * 4096.0 + 0.5)) + int2(int(floor(r * 1024.0 + 0.5)), 0);
    return hash21i(q, salt);
}

struct FlashSeg3D {
    float3 a;
    float3 b;
    float3 center;
    float radius;
    float halfLen;
    float intensity;
    float active;
};

float3 clampToCloudShell(float3 p, float minH, float maxH) {
    float r = max(length(p), 1e-3);
    float targetR = clamp(r, CLOUD_RP + minH, CLOUD_RP + maxH);
    return p * (targetR / r);
}

FlashSeg3D buildFlashSegment3D(float4 fp, float3 ro, float rCam, bool isNear) {
    FlashSeg3D seg;
    seg.a = 0.0; seg.b = 0.0; seg.center = 0.0;
    seg.radius = 1.0; seg.halfLen = 1.0; seg.intensity = 0.0; seg.active = 0.0;
    if (fp.w <= 0.002) return seg;

    float s0 = flashHash(fp.xy, fp.z, isNear ? 107u : 37u);
    float s1 = flashHash(fp.xy, fp.z, isNear ? 211u : 73u);
    float s2 = flashHash(fp.xy, fp.z, isNear ? 331u : 149u);

    float3 rdF = normalize(float3((fp.x - 0.5) * Aspect * 0.92,
                                  (fp.y - CamPitch) * 0.86 + 0.015 * (1.0 - CloudSeaFactor),
                                  -1.0));
    float2 hTop = intersectCloudSphere(rCam, rdF, CLOUD_RP + CLOUD_H_TOP);
    float2 hBot = intersectCloudSphere(rCam, rdF, CLOUD_RP + CLOUD_H_BOT);
    float tAnchor = 10.0;

    if (CamCloudKm < CLOUD_H_BOT) {
        if (!(hBot.y > 0.0 && hTop.y > hBot.y)) {
            rdF = normalize(float3(rdF.x, max(rdF.y, 0.08), rdF.z));
            hTop = intersectCloudSphere(rCam, rdF, CLOUD_RP + CLOUD_H_TOP);
            hBot = intersectCloudSphere(rCam, rdF, CLOUD_RP + CLOUD_H_BOT);
        }
        float t0 = max(0.0, hBot.y);
        float t1 = min(hTop.y, t0 + 18.0);
        float depthFrac = isNear ? lerp(0.18, 0.45, s0) : lerp(0.32, 0.72, s0);
        tAnchor = lerp(t0, max(t0 + 0.6, t1), depthFrac);
        tAnchor = min(tAnchor, isNear ? 12.0 : 34.0);
    } else if (CamCloudKm <= CLOUD_H_TOP) {
        float tMax = hBot.x > 0.0 ? hBot.x : (hTop.y > 0.0 ? hTop.y : 16.0);
        float tDesired = isNear ? lerp(2.8, 7.2, s0) : lerp(7.5, 19.0, s0);
        tAnchor = clamp(tDesired, 1.5, max(2.0, min(tMax, 22.0)));
    } else {
        if (!(hTop.x > 0.0 && hTop.y > hTop.x)) {
            float ratio = min(1.0, (CLOUD_RP + CLOUD_H_TOP) / rCam);
            float tangY = -sqrt(max(0.0, 1.0 - ratio * ratio));
            rdF = normalize(float3(rdF.x, min(rdF.y, tangY - 0.035), rdF.z));
            hTop = intersectCloudSphere(rCam, rdF, CLOUD_RP + CLOUD_H_TOP);
            hBot = intersectCloudSphere(rCam, rdF, CLOUD_RP + CLOUD_H_BOT);
        }
        float t0 = max(0.0, hTop.x);
        float tExit = hBot.x > hTop.x ? hBot.x : hTop.y;
        float t1 = min(tExit, t0 + 15.0);
        float depthFrac = isNear ? lerp(0.35, 0.62, s0) : lerp(0.45, 0.80, s0);
        tAnchor = lerp(t0, max(t0 + 0.8, t1), depthFrac);
        tAnchor = min(tAnchor, 56.0);
    }

    float3 center = clampToCloudShell(ro + rdF * tAnchor, CLOUD_H_BOT + 0.35, CLOUD_H_TOP - 0.45);
    float3 upDir = normalize(center);
    float3 rawEast = cross(float3(0.0, 0.0, -1.0), upDir);
    float3 east = rawEast * rsqrt(max(dot(rawEast, rawEast), 1e-6));
    float3 north = cross(upDir, east);

    float ang = s1 * 6.2831853;
    float tilt = (s2 - 0.5) * 0.40;
    float3 segDir = normalize(east * cos(ang) + north * sin(ang) + upDir * tilt);
    float rNorm = isNear ? saturate(fp.z / 0.44) : saturate(fp.z / 0.23);
    float halfLen = isNear ? lerp(1.2, 2.6, rNorm) : lerp(0.9, 1.8, rNorm);
    float radius = isNear ? lerp(5.0, 8.8, rNorm) : lerp(3.4, 6.6, rNorm);

    seg.center = center;
    seg.a = clampToCloudShell(center - segDir * halfLen, CLOUD_H_BOT + 0.25, CLOUD_H_TOP - 0.35);
    seg.b = clampToCloudShell(center + segDir * halfLen, CLOUD_H_BOT + 0.25, CLOUD_H_TOP - 0.35);
    seg.halfLen = halfLen;
    seg.radius = radius;
    seg.intensity = fp.w;
    seg.active = 1.0;
    return seg;
}

bool rayNearFlash(float3 ro, float3 rd, float tStart, float tEnd, FlashSeg3D f) {
    if (f.active < 0.5) return false;
    float tProj = clamp(dot(f.center - ro, rd), tStart, tEnd);
    float3 dv = (ro + rd * tProj) - f.center;
    float maxR = f.radius * 2.8 + f.halfLen;
    return dot(dv, dv) < maxR * maxR;
}

float3 evalFlash3D(float3 p, float3 rd, float d, float hn, float nMacro, float nPuff,
                   float shadowLod, float coverShift, float effStorm,
                   FlashSeg3D f, float3 coreCol, float3 scatterCol, float gain) {
    float3 ab = f.b - f.a;
    float abLen2 = max(dot(ab, ab), 1e-4);
    float proj = saturate(dot(p - f.a, ab) / abLen2);
    float3 q = f.a + ab * proj;
    float3 toFlash = q - p;
    float dist2 = dot(toFlash, toFlash);
    float maxR = f.radius * 2.75;
    if (dist2 >= maxR * maxR) return 0.0;

    float dist = sqrt(max(dist2, 1e-5));
    float normD = dist / max(f.radius * 0.62, 0.25);
    float atten = exp(-dist / (f.radius * 1.12)) / (1.0 + normD * normD);
    float strength = atten * f.intensity * gain;
    if (strength < 0.006) return 0.0;

    float3 dirToFlash = toFlash / dist;
    float3 pMid = p + dirToFlash * min(dist * 0.52, 1.35);
    float dFlash = sampleCloudShadowLut(pMid, shadowLod, coverShift, effStorm);
    float tauL = (d * 0.42 + dFlash * 1.45) * min(dist, 2.8) * 0.92;
    float directGlow = exp(-tauL * 2.25);
    float multiScatter = exp(-tauL * 0.44);
    float flashPhase = lerp(0.58, 1.90, saturate(hgPhase(dot(rd, dirToFlash), 0.52) * 2.8));
    float capShield = smoothstep(0.50, 0.94, hn) * smoothstep(0.30, 0.82, d);
    float crease = smoothstep(0.18, 0.80, nPuff);
    float thinGap = 1.0 - smoothstep(0.24, 0.80, nMacro);
    float volumeMod = lerp(0.30, 1.45, crease) * (0.45 + thinGap) * (1.0 - 0.82 * capShield);
    return (coreCol * (directGlow * 1.10) + scatterCol * (multiScatter * 1.15)) * strength * flashPhase * volumeMod;
}

float4 marchVolumetricCloudsLut3D(float3 rd, float3 sunDir, float dayVis, float sunsetAmt) {
    float rCam = CLOUD_RP + CamCloudKm;
    float3 ro = float3(0.0, rCam, 0.0);
    float2 hTop = intersectCloudSphere(rCam, rd, CLOUD_RP + CLOUD_H_TOP);
    float2 hBot = intersectCloudSphere(rCam, rd, CLOUD_RP + CLOUD_H_BOT);
    float tStart = 0.0, tEnd = -1.0;
    if (CamCloudKm < CLOUD_H_BOT) {
        if (hBot.y > 0.0 && hTop.y > hBot.y) { tStart = max(0.0, hBot.y); tEnd = hTop.y; }
    } else if (CamCloudKm <= CLOUD_H_TOP) {
        tStart = 0.005;
        if (hBot.x > 0.0) tEnd = hBot.x;
        else if (hTop.y > 0.0) tEnd = hTop.y;
    } else if (hTop.x > 0.0 && hTop.y > hTop.x) {
        tStart = hTop.x;
        tEnd = hBot.x > hTop.x ? hBot.x : hTop.y;
    }
    float aboveTopMix = smoothstep(5.4, 6.6, CamCloudKm);
    float maxDist = lerp(48.0, 92.0, aboveTopMix);
    float maxMarchLen = lerp(20.0, 26.0, aboveTopMix);
    float insideFactor = smoothstep(2.85, 3.75, CamCloudKm) * (1.0 - smoothstep(4.85, 5.90, CamCloudKm));
    bool hasVolumeSpan = tEnd > tStart + 0.01 && tStart < maxDist;
    if (hasVolumeSpan) tEnd = min(tEnd, tStart + maxMarchLen);
    if (!hasVolumeSpan && insideFactor <= 0.004) return float4(0.0, 0.0, 0.0, 1.0);

    float effStorm = max(Storm, BelowStorm * CloudSeaFactor);
    float cloudStrength = saturate(CloudBase + Rain * 0.48 + effStorm * 0.28 + insideFactor * 0.28);
    float coverShift = lerp(0.56, 0.26, cloudStrength) - effStorm * 0.08;

    float3 sunLightDay = lerp(float3(1.22, 1.24, 1.28), float3(1.58, 0.50, 0.15), sunsetAmt);
    float3 ambTopDay = lerp(float3(0.40, 0.58, 0.88), float3(0.48, 0.22, 0.34), sunsetAmt);
    float3 ambBotDay = lerp(float3(0.11, 0.19, 0.35), float3(0.15, 0.07, 0.20), sunsetAmt);
    float3 nightTop = float3(0.025, 0.042, 0.076), nightBot = float3(0.004, 0.007, 0.016);
    float rainDim = max(Rain, BelowStorm * CloudSeaFactor * 0.72);
    sunLightDay = lerp(sunLightDay, lerp(float3(0.28, 0.33, 0.42), float3(0.52, 0.28, 0.24), sunsetAmt), rainDim * 0.72);
    ambTopDay = lerp(ambTopDay, float3(0.10, 0.14, 0.22), rainDim * 0.75);
    ambBotDay = lerp(ambBotDay, float3(0.028, 0.042, 0.072), rainDim * 0.82);
    sunLightDay = lerp(sunLightDay, lerp(float3(0.12, 0.16, 0.24), float3(0.36, 0.20, 0.20), sunsetAmt), effStorm * 0.68);
    ambTopDay = lerp(ambTopDay, float3(0.042, 0.060, 0.105), effStorm * 0.76);
    ambBotDay = lerp(ambBotDay, float3(0.009, 0.014, 0.026), effStorm * 0.86);

    float phase = lerp(hgPhase(dot(rd, sunDir), 0.58), hgPhase(dot(rd, sunDir), -0.22), 0.34);
    float phaseBoost = clamp(phase * 3.6, 0.52, 2.35);
    float sunAzS = pow(max(1e-4, dot(safeNorm2(rd.xz), safeNorm2(sunDir.xz))), 2.2);

    float belowCloud = 1.0 - smoothstep(CLOUD_H_BOT - 0.35, CLOUD_H_BOT + 0.65, CamCloudKm);
    float nearSurge = pow(smoothstep(0.55, 0.98, NearFlash.w), 2.0) * belowCloud;

    FlashSeg3D fA = buildFlashSegment3D(FarFlashA, ro, rCam, false);
    FlashSeg3D fB = buildFlashSegment3D(FarFlashB, ro, rCam, false);
    FlashSeg3D fN = buildFlashSegment3D(NearFlash, ro, rCam, true);
    bool hitA = hasVolumeSpan && rayNearFlash(ro, rd, tStart, tEnd, fA);
    bool hitB = hasVolumeSpan && rayNearFlash(ro, rd, tStart, tEnd, fB);
    bool hitN = hasVolumeSpan && rayNearFlash(ro, rd, tStart, tEnd, fN);
    bool hasAnyHitFlash = hitA || hitB || hitN;

    float farGainA = lerp(1.95, 2.75, CloudSeaFactor);
    float farGainB = lerp(1.85, 2.60, CloudSeaFactor);
    float nearGain = 2.15 + belowCloud * (2.0 + 8.0 * smoothstep(0.65, 1.0, NearFlash.w));

    float3 accumLight = 0.0;
    float trans = 1.0;
    if (hasVolumeSpan) {
        float3 sunStepDir = normalize(float3(sunDir.x, max(0.18, sunDir.y + 0.10), sunDir.z));
        float grazeFactor = 1.0 / max(0.14, abs(rd.y));
        float marchLen = tEnd - tStart;
        bool hasSunlight = dayVis > 0.002;
        const float drama = 1.0;
        float afterglow = smoothstep(-0.055, 0.02, SunUV.y) * (1.0 - smoothstep(0.09, 0.24, SunUV.y))
                        * (1.0 - Rain) * (1.0 - BelowStorm * CloudSeaFactor);
        [loop]
        for (int j = 0; j < 40; ++j) {
            if (trans < 0.016) break;
            float u = (float(j) + 0.5) / 40.0;
            float t = tStart + marchLen * (0.52 * u + 0.48 * u * u);
            float dt = marchLen * (0.52 + 0.96 * u) / 40.0;
            float lod = saturate((t * grazeFactor - 12.0) / 96.0);
            float3 p = ro + rd * t;
            float4 data = sampleCloudVolumeLut(p, lod, coverShift, effStorm);
            float d = data.x;
            if (d > 0.002) {
                d *= 1.0 - smoothstep(0.84, 1.0, u);
                float hn = data.y;
                float shadowLod = saturate(lod + 0.35);
                float3 ambNight = lerp(nightBot, nightTop, smoothstep(0.12, 0.90, hn));
                float3 stepCol = ambNight;
                if (hasSunlight) {
                    float nearD = sampleCloudShadowLut(p + sunStepDir * 0.18, lod, coverShift, effStorm);
                    float midD = sampleCloudShadowLut(p + sunStepDir * 0.62, saturate(lod + 0.12), coverShift, effStorm);
                    float farD = sampleCloudShadowLut(p + sunStepDir * 1.45, shadowLod, coverShift, effStorm);
                    float tailD = sampleCloudShadowLut(p + sunStepDir * 2.85, saturate(lod + 0.55), coverShift, effStorm);
                    float depth = nearD * 0.38 + midD * 0.64 + farD * 1.06 + tailD * 1.32;
                    float light = exp(-depth * lerp(4.8, 6.4, drama));
                    float facing = clamp((d - nearD) * 3.0, -0.5, 0.5);
                    float rim = (1.0 - smoothstep(0.025, 0.28, d)) * light;
                    float direct = light * (1.12 + facing) * (0.50 + 0.64 * smoothstep(0.10, 0.80, hn));
                    direct *= 0.52 + (phaseBoost - 0.52) * (0.25 + rim * (1.35 + drama));
                    float occlusion = saturate(d * 0.65 + nearD * 0.35 + (1.0 - light) * 0.42);
                    float3 ambient = lerp(ambBotDay, ambTopDay, smoothstep(0.08, 0.86, hn));
                    ambient *= 1.0 - occlusion * (0.37 + 0.18 * drama) * (1.0 - 0.75 * rainDim);
                    float excess = max(0.0, direct - 0.95);
                    direct = min(direct, 0.95) + excess / (1.0 + excess * 0.85);
                    float3 daylight = ambient + sunLightDay * float3(1.05, 0.99, 0.90) * direct;
                    if (afterglow > 0.0) {
                        float3 skylight = lerp(float3(0.18, 0.075, 0.30), float3(0.48, 0.22, 0.51), hn);
                        float3 bounce = skylight * (1.0 - 0.18 * occlusion);
                        float3 edge = lerp(float3(1.32, 0.23, 0.32), float3(1.85, 0.62, 0.14), sunAzS * rim);
                        float3 twilight = bounce + edge * direct + float3(0.30, 0.05, 0.04) * light;
                        daylight = lerp(daylight, twilight, afterglow * 0.82);
                    }
                    stepCol = lerp(ambNight, daylight, dayVis);
                }

                if (hasAnyHitFlash) {
                    if (hitA) stepCol += evalFlash3D(p, rd, d, hn, data.z, data.w, shadowLod, coverShift, effStorm, fA,
                                                     float3(0.95, 0.98, 1.00), float3(0.30, 0.54, 1.00), farGainA);
                    if (hitB) stepCol += evalFlash3D(p, rd, d, hn, data.z, data.w, shadowLod, coverShift, effStorm, fB,
                                                     float3(0.95, 0.98, 1.00), float3(0.34, 0.56, 1.00), farGainB);
                    if (hitN) stepCol += evalFlash3D(p, rd, d, hn, data.z, data.w, shadowLod, coverShift, effStorm, fN,
                                                     float3(0.98, 0.99, 1.00), float3(0.44, 0.66, 1.00), nearGain);
                }
                if (nearSurge > 0.002) {
                    float baseBounce = lerp(1.0, 0.35, hn);
                    stepCol += lerp(float3(0.62, 0.78, 1.00), float3(0.98, 0.99, 1.00), nearSurge) * (nearSurge * 7.5 * baseBounce);
                }

                float distHaze = 1.0 - exp(-t * lerp(0.020, 0.013, SeaElevation));
                float3 hazeDay = lerp(float3(0.46, 0.70, 1.02), float3(1.18, 0.50, 0.22), sunsetAmt * (0.40 + 0.60 * sunAzS));
                hazeDay = lerp(hazeDay, float3(0.16, 0.24, 0.38), effStorm * 0.65);
                float3 hazeCol = lerp(float3(0.012, 0.022, 0.044), hazeDay, dayVis);
                float hazeAmt = distHaze * lerp(0.55, 0.24, smoothstep(0.45, 1.0, SeaElevation));
                stepCol = lerp(stepCol, hazeCol, hazeAmt);

                float stepAlpha = 1.0 - exp(-d * lerp(0.86, 1.18, CloudSeaFactor) * dt);
                accumLight += trans * stepCol * stepAlpha;
                trans *= 1.0 - stepAlpha;
            }
        }
    }

    if (insideFactor > 0.004) {
        float deepFloor = (1.0 - smoothstep(-0.22, 0.05, rd.y)) * (1.0 - smoothstep(4.95, 5.85, CamCloudKm));
        float mistStrength = saturate(insideFactor * (0.46 + 0.34 * Rain) + deepFloor * 0.88);
        mistStrength = min(mistStrength, 0.96);
        float mistVis = mistStrength * trans;
        float3 fogDay = lerp(ambBotDay * 1.35, ambTopDay * 1.10 + sunLightDay * 0.25 * sunAzS, smoothstep(-0.20, 0.35, rd.y));
        float3 fogCol = lerp(nightBot * 1.5, fogDay, dayVis);
        if (NearFlash.w > 0.002) fogCol += float3(0.55, 0.74, 1.00) * (NearFlash.w * 0.85);
        accumLight += fogCol * mistVis;
        trans = max(0.005, trans - mistVis);
    }

    float totalAlpha = 1.0 - trans;
    if (CamCloudKm < CLOUD_H_BOT) {
        float horizonFade = smoothstep(0.015, 0.14, rd.y);
        horizonFade = lerp(horizonFade, 1.0, smoothstep(2.85, CLOUD_H_BOT, CamCloudKm));
        totalAlpha *= horizonFade; accumLight *= horizonFade;
    }
    float clampedAlpha = clamp(totalAlpha, 0.0, 0.995);
    return float4(accumLight, 1.0 - clampedAlpha * 0.85);
}

float4 CloudLutPs(Vert i) : SV_Target {
    float2 uv = float2(i.uv.x, 1.0 - i.uv.y);
    float3 rd = normalize(float3((uv.x - 0.5) * Aspect * 0.92, (uv.y - CamPitch) * 0.86 + 0.015 * (1.0 - CloudSeaFactor), -1.0));
    float3 sunDir = screenToDir(SunUV, Aspect);
    float dayVis = smoothstep(-0.085, 0.13, sunDir.y);
    float sunsetAmt = smoothstep(-0.065, 0.025, sunDir.y) * (1.0 - smoothstep(0.05, 0.25, sunDir.y));
    return marchVolumetricCloudsLut3D(rd, sunDir, dayVis, sunsetAmt);
}

float4 composeFullSky(float2 topDownUv) {
    float2 uv = float2(topDownUv.x, 1.0 - topDownUv.y);
    float3 sunDir = screenToDir(SunUV, Aspect);

    float4 atmosphere = Tex0.SampleLevel(LinearClamp, topDownUv, 0);
    float3 skyCol = atmosphere.rgb;
    float sunTransG = atmosphere.a;

    float dayVis = smoothstep(-0.085, 0.13, sunDir.y);
    float sunsetAmt = smoothstep(-0.065, 0.025, sunDir.y) * (1.0 - smoothstep(0.05, 0.25, sunDir.y));
    float3 rdCloud = normalize(float3((uv.x - 0.5) * Aspect * 0.92, (uv.y - CamPitch) * 0.86 + 0.015 * (1.0 - CloudSeaFactor), -1.0));
    float sunAzS = pow(max(1e-4, dot(safeNorm2(rdCloud.xz), safeNorm2(sunDir.xz))), 2.2);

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

    float3 empBehind, empFront;
    evalEmpStorm(rdCloud, dayVis, empBehind, empFront);
    col = col * (1.0 - 0.24 * EmpStrength * smoothstep(0.76, 0.995, EmpPhase)) + empBehind;

    float2 dSun = (celestialUv - SunScreenUV) * float2(Aspect, 1.0);
    float distSun = length(dSun);
    float sunRadius = lerp(0.022, 0.028, AtmDensity);
    float edgeSoft = lerp(0.0022, 0.0085, AtmDensity);
    float sunDisc = 1.0 - smoothstep(sunRadius - edgeSoft, sunRadius + edgeSoft, distSun);
    float haloTight = exp(-distSun * lerp(34.0, 11.0, AtmDensity)) * lerp(0.14, 0.52, AtmDensity);
    float haloWide = exp(-distSun * 4.8) * 0.16 * AtmDensity;
    float3 atmSunCol = lerp(float3(1.0, 0.36, 0.10), float3(1.0, 0.95, 0.84), saturate(sunTransG * 1.25));
    float3 sunCol = lerp(float3(1.0, 0.97, 0.92), atmSunCol, AtmDensity);
    float sunAboveBottom = smoothstep(-0.06, -0.005, SunUV.y);
    float sunRainDim = (1.0 - 0.85 * Rain) * (1.0 - 0.90 * Storm);

    float4 clouds = TestCloudTex.SampleLevel(LinearClamp, topDownUv, 0);
    float cloudTrans = clouds.a;
    float cloudAlpha = saturate((1.0 - cloudTrans) / 0.85);
    float transmission = 1.0 - cloudAlpha;
    float discVis = solarDiscVisibility(transmission);
    float haloVis = transmission * smoothstep(0.08, 0.92, transmission);
    float solar = sunDisc * 2.8 * discVis + (haloTight + haloWide) * sunAboveBottom * haloVis;
    col = col * transmission + clouds.rgb + sunCol * solar * sunRainDim * smoothstep(-0.08, 0.02, SunUV.y);
    col = col * (1.0 - min(max(empFront.g, empFront.b) * 0.42, 0.62)) + empFront;

    float belowCloud = 1.0 - smoothstep(CLOUD_H_BOT - 0.35, CLOUD_H_BOT + 0.65, CamCloudKm);
    float nearPeak = smoothstep(0.82, 0.985, NearFlash.w);
    float skyWhiteout = pow(nearPeak, 4.0) * belowCloud;

    if (NearFlash.w > 0.002 && belowCloud > 0.01) {
        col += float3(0.60, 0.76, 1.00) * (NearFlash.w * belowCloud * 0.16 * (0.30 + 0.70 * (1.0 - cloudAlpha)));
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
        float rainFlash = NearFlash.w * (0.55 + 1.15 * belowCloud) + (FarFlashA.w + FarFlashB.w) * 0.18;
        rainTint += float3(0.80, 0.91, 1.00) * rainFlash;
        col = lerp(col, col + rainTint * (0.45 + 0.18 * Storm), rainMask);
        if (gustSheet > 0.001) {
            float3 mistCol = lerp(float3(0.02, 0.03, 0.06), float3(0.06, 0.08, 0.13), dayLit)
                           + float3(0.32, 0.44, 0.62) * rainFlash;
            col = lerp(col, mistCol, gustSheet);
        }
    }

    if (skyWhiteout > 0.001) {
        col += float3(0.95, 0.975, 1.00) * (skyWhiteout * 24.0);
    }

    float3 mapped = acesFilm(max(col, 0.0));
    return float4(mapped, cloudTrans);
}

float4 RiftResolvePs(Vert i) : SV_Target {
    float2 skyUv = float2(i.uv.x, 1.0 - i.uv.y);
    float2 worldPos = CamWorld + (skyUv - 0.5) * ViewWorldSize;
    float2 rift = evalWorldRift(worldPos, Peak, RiftSeed, RiftDensity, RiftCrack, SpaceOpenBias, SpaceOpenSlope);
    if (rift.x > 0.5) {
        return float4(composeFullSky(i.uv).rgb, 1.0);
    }
    float wallAlpha = 1.0 - rift.y;
    if (Peak > 0.5 && EmpStrength > 0.001) {
        float arcEnv = empArc(EmpPhase, EmpStrength) * 0.65;
        float3 arc = 0.0;
        [branch] if (arcEnv > 0.001)
            arc = evalEmpSurfaceDischarge(worldPos, skyUv, 0.64, arcEnv, empImpact(EmpPhase), Time) * rift.y;
        float arcAlpha = saturate(max(arc.r, max(arc.g, arc.b)));
        float alpha = wallAlpha + (1.0 - wallAlpha) * arcAlpha;
        return float4(arc / max(alpha, 0.001), alpha);
    }
    return float4(0.0, 0.0, 0.0, wallAlpha);
}

float4 ResolveRawPs(Vert i) : SV_Target {
    return composeFullSky(i.uv);
}
