static const float CLOUD_RP = 185.0;
static const float CLOUD_H_BOT = 3.2;
static const float CLOUD_H_TOP = 6.0;

float2 safeNorm2(float2 v) {
    return v * rsqrt(max(dot(v, v), 1e-8));
}

float cloudHash(int2 ip) {
    uint2 q = uint2(ip + int2(131072, 262144));
    uint h = q.x * 1664525u + q.y * 1013904223u;
    h ^= h >> 16u; h *= 2246822519u;
    h ^= h >> 13u; h *= 3266489917u;
    h ^= h >> 16u;
    return float(h & 0x00ffffffu) * (1.0 / 16777216.0);
}
float cloudNoise(float2 p) {
    float2 fl = floor(p);
    int2 c = int2(fl);
    float2 f = p - fl;
    f = f * f * f * (f * (f * 6.0 - 15.0) + 10.0);
    return lerp(lerp(cloudHash(c), cloudHash(c + int2(1, 0)), f.x),
                lerp(cloudHash(c + int2(0, 1)), cloudHash(c + int2(1, 1)), f.x), f.y);
}
float fbmCloudLod(float2 p, float lod) {
    const float2x2 rot = float2x2(0.80, -0.60, 0.60, 0.80);
    float v = 0.54 * cloudNoise(p);
    float wSum = 0.54;
    p = mul(rot, p) * 2.02 + float2(17.1, 9.3);
    float w2 = 0.2592 * (1.0 - smoothstep(0.55, 1.0, lod) * 0.55);
    v += w2 * cloudNoise(p); wSum += w2;
    float w3 = 0.1244 * (1.0 - smoothstep(0.18, 0.88, lod));
    if (w3 > 0.008) {
        p = mul(rot, p) * 2.02 + float2(17.1, 9.3);
        v += w3 * cloudNoise(p); wSum += w3;
        float w4 = 0.0597 * (1.0 - smoothstep(0.0, 0.52, lod));
        if (w4 > 0.006) {
            p = mul(rot, p) * 2.02 + float2(17.1, 9.3);
            v += w4 * cloudNoise(p); wSum += w4;
        }
    }
    return v + (0.9833 - wSum) * 0.5;
}
float2 intersectCloudSphere(float rCam, float3 rd, float radius) {
    float b = rCam * rd.y;
    float c = (rCam - radius) * (rCam + radius);
    float disc = b * b - c;
    if (disc < 0.0) return float2(1e6, -1e6);
    float s = sqrt(max(0.0, disc));
    return float2(-b - s, -b + s);
}
float cloudSeaStarVisibility(float3 rd) {
    float ratio = min(1.0, (CLOUD_RP + CLOUD_H_TOP) / (CLOUD_RP + CamCloudKm));
    float tangentY = -sqrt(max(0.0, 1.0 - ratio * ratio));
    float clearSky = smoothstep(tangentY, tangentY + 0.025, rd.y);
    return lerp(1.0, clearSky, smoothstep(5.8, CLOUD_H_TOP, CamCloudKm));
}
float4 sampleCloudVolume(float3 p, float lod, float coverShift, float stormMix) {
    float h = length(p) - CLOUD_RP;
    if (h <= CLOUD_H_BOT || h >= CLOUD_H_TOP) return 0.0;
    float hn = (h - CLOUD_H_BOT) / (CLOUD_H_TOP - CLOUD_H_BOT);
    float2 xz = p.xz * 0.255 + CloudWind * 0.90 + float2(hn * 0.26, -hn * 0.16);
    float nMacro = fbmCloudLod(xz * 0.52, lod * 0.70);
    float nPuff = fbmCloudLod(xz * 1.44 + CloudWind * 0.34 + float2(8.3, 3.1) + float2(hn * 0.68, -hn * 0.44), lod);
    float fineWeight = 0.08 * (1.0 - smoothstep(0.02, 0.38, lod));
    float nFine = fineWeight > 0.004 ? cloudNoise(xz * 2.65 + CloudWind * 0.48 + float2(hn * 1.8, hn * 1.4)) : 0.5;
    float towerMask = smoothstep(0.22, 0.80, nMacro * 0.56 + nPuff * 0.44);
    float localTop = min(1.0, lerp(0.36, 1.00, towerMask) + stormMix * 0.12);
    float topSoft = lerp(0.30, 0.44, lod);
    float vProf = smoothstep(0.0, 0.18, hn) * (1.0 - smoothstep(localTop - topSoft, localTop + 0.04, hn));
    if (vProf <= 0.001) return 0.0;
    float shape = nMacro * 0.50 + nPuff * 0.38 + (nFine - 0.5) * fineWeight + 0.06;
    float seaBlanket = 0.22 * CloudSeaFactor * (1.0 - smoothstep(0.20, 0.65, hn));
    float baseThresh = coverShift - seaBlanket;
    float altErode = smoothstep(0.26, 0.96, hn) * 0.18;
    float d = smoothstep(baseThresh + altErode, baseThresh + altErode + lerp(0.24, 0.38, lod), shape) * vProf;
    d *= lerp(0.68, 1.0, d);
    d = saturate(d * lerp(1.24, 1.54, CloudSeaFactor));
    return float4(d, hn, nMacro, nPuff);
}
float hgPhase(float cosTheta, float g) {
    float g2 = g * g;
    return (1.0 - g2) / (12.5663706144 * pow(max(0.05, 1.0 + g2 - 2.0 * g * cosTheta), 1.5));
}
float4 marchVolumetricClouds(float2 uv, float3 rd, float3 sunDir, float dayVis, float sunsetAmt) {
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
    if (!hasVolumeSpan && insideFactor <= 0.004) return 0.0;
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
    float farMaskA = 0.0, farCoreA = 0.0, farMaskB = 0.0, farCoreB = 0.0;
    if (FarFlashA.w > 0.002) {
        float2 dA = (uv - FarFlashA.xy) * float2(Aspect * 0.62, lerp(1.42, 2.25, CloudSeaFactor)) / max(0.04, FarFlashA.z);
        float r2 = dot(dA, dA); farCoreA = exp(-r2 * 6.2);
        farMaskA = (farCoreA * 1.35 + exp(-r2 * 1.9) * 0.58 + exp(-r2 * 0.52) * 0.14) * FarFlashA.w;
    }
    if (FarFlashB.w > 0.002) {
        float2 dB = (uv - FarFlashB.xy) * float2(Aspect * 0.62, lerp(1.42, 2.25, CloudSeaFactor)) / max(0.04, FarFlashB.z);
        float r2 = dot(dB, dB); farCoreB = exp(-r2 * 6.2);
        farMaskB = (farCoreB * 1.35 + exp(-r2 * 1.9) * 0.58 + exp(-r2 * 0.52) * 0.14) * FarFlashB.w;
    }
    float nearMask = 0.0, nearCore = 0.0;
    if (NearFlash.w > 0.002) {
        float2 dN = (uv - NearFlash.xy) * float2(Aspect * 0.82, 1.15) / max(0.06, NearFlash.z);
        float r2 = dot(dN, dN); nearCore = exp(-r2 * 3.8);
        nearMask = (nearCore * 1.35 + exp(-r2 * 1.15) * 0.45 + exp(-r2 * 0.38) * 0.22) * NearFlash.w;
    }
    float3 accumLight = 0.0;
    float trans = 1.0;
    if (hasVolumeSpan) {
        float3 sunStepDir = normalize(float3(sunDir.x, max(0.18, sunDir.y + 0.10), sunDir.z));
        float grazeFactor = 1.0 / max(0.14, abs(rd.y));
        float marchLen = tEnd - tStart;
        [loop]
        for (int j = 0; j < 40; ++j) {
            if (trans < 0.016) break;
            float u = (float(j) + 0.5) / 40.0;
            float t = tStart + marchLen * (0.52 * u + 0.48 * u * u);
            float dt = marchLen * (0.52 + 0.96 * u) / 40.0;
            float lod = saturate((t * grazeFactor - 12.0) / 96.0);
            float3 p = ro + rd * t;
            float4 data = sampleCloudVolume(p, lod, coverShift, effStorm);
            float d = data.x;
            if (d > 0.002) {
                d *= 1.0 - smoothstep(0.84, 1.0, u);
                float hn = data.y, nMacro = data.z, nPuff = data.w;
#ifdef TM_TEST_NO_SHADOW
                float sunOptDepth = 0.0;
#else
                float shadowLod = saturate(lod + 0.35);
                float dSun1 = sampleCloudVolume(p + sunStepDir * 0.52, shadowLod, coverShift, effStorm).x;
                float dSun2 = sampleCloudVolume(p + sunStepDir * 1.42, shadowLod, coverShift, effStorm).x;
                float sunOptDepth = (dSun1 * 0.65 + dSun2 * 1.35) * lerp(1.65, 2.25, CloudSeaFactor);
#endif
                float beer = exp(-sunOptDepth * 1.95);
                float powder = 1.0 - 0.54 * exp(-d * 4.2);
                float directLit = beer * lerp(0.60, 1.40, powder) * phaseBoost;
                float3 ambDay = lerp(ambBotDay, ambTopDay, smoothstep(0.08, 0.86, hn));
                float3 ambNight = lerp(nightBot, nightTop, smoothstep(0.12, 0.90, hn));
                float3 stepCol = lerp(ambNight, ambDay + sunLightDay * directLit * (0.36 + 0.64 * smoothstep(0.14, 0.84, hn)), dayVis);
                if (farMaskA + farMaskB + nearMask > 0.002) {
                    float crease = smoothstep(0.18, 0.80, nPuff);
                    float thinGap = 1.0 - smoothstep(0.24, 0.80, nMacro);
                    float capShade = smoothstep(0.54, 0.94, hn) * smoothstep(0.42, 0.88, d);
                    float lMod = lerp(0.20, 1.65, crease) * (0.40 + thinGap) * (1.0 - 0.54 * capShade);
                    if (farMaskA > 0.002) stepCol += lerp(float3(0.44, 0.66, 1.00), float3(0.94, 0.98, 1.00), farCoreA * 0.78) * farMaskA * lMod;
                    if (farMaskB > 0.002) stepCol += lerp(float3(0.48, 0.68, 1.00), float3(0.95, 0.98, 1.00), farCoreB * 0.78) * farMaskB * lMod;
                    if (nearMask > 0.002) stepCol += lerp(float3(0.56, 0.74, 1.00), float3(0.96, 0.99, 1.00), nearCore * 0.82) * nearMask * lMod * 1.18;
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
        accumLight += lerp(nightBot * 1.5, fogDay, dayVis) * mistVis;
        trans = max(0.005, trans - mistVis);
    }
    float totalAlpha = 1.0 - trans;
    if (CamCloudKm < CLOUD_H_BOT) {
        float horizonFade = smoothstep(0.015, 0.14, rd.y);
        totalAlpha *= horizonFade; accumLight *= horizonFade;
    }
    return float4(accumLight, clamp(totalAlpha, 0.0, 0.995));
}
