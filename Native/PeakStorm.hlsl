void evalEmpStorm(float3 rd, float dayVis, out float3 behind, out float3 front) {
    behind = 0.0;
    front = 0.0;
    [branch] if (EmpVisibility <= 0.002) return;

    const float bottom = 12.2, top = 15.0;
    float rCam = CLOUD_RP + EmpAltitudeKm;
    float rTop = CLOUD_RP + top;
    float rBot = CLOUD_RP + bottom;
    float2 hitTop = intersectCloudSphere(rCam, rd, rTop);
    float2 hitBot = intersectCloudSphere(rCam, rd, rBot);
    float t0;
    if (rCam <= rTop) {
        if (hitTop.y <= 0.05) return;
        float botStart = hitBot.y > 0.0 ? min(hitBot.y, hitTop.y - 0.05) : 0.05;
        float below = 1.0 - smoothstep(rBot - 0.90, rBot + 0.35, rCam);
        t0 = lerp(0.05, max(0.05, botStart), below);
    } else {
        if (hitTop.x <= 0.0) return;
        t0 = hitTop.x;
    }
    float span = min(hitTop.y - t0, 105.0);
    if (span <= 0.02) return;

    float rCloudCam = CLOUD_RP + CamCloudKm;
    float rCloudTop = CLOUD_RP + CLOUD_H_TOP;
    float2 hitCloud = intersectCloudSphere(rCloudCam, rd, rCloudTop);
    float tCloud = rCloudCam <= rCloudTop ? 0.0 : hitCloud.x > 0.0 ? hitCloud.x : 1e6;
    float inside = smoothstep(bottom - 0.65, bottom + 0.55, EmpAltitudeKm)
                 * (1.0 - smoothstep(top - 0.55, top + 0.65, EmpAltitudeKm));
    float above = smoothstep(top - 0.35, top + 0.65, EmpAltitudeKm);
    float prev = 0.0;
    [loop] for (int i = 0; i < 24; ++i) {
        float next = pow((i + 1) / 24.0, 1.25);
        float t = t0 + 0.5 * (prev + next) * span;
        float dt = (next - prev) * span;
        prev = next;
        float3 p = float3(0.0, rCam, 0.0) + rd * t;
        float h = saturate((length(p) - rBot) / (top - bottom));
        float envelope = sin(h * 3.14159265);
        if (envelope <= 0.001) continue;
        envelope = pow(abs(envelope), 0.85);

        float ahead = max(0.0, -p.z);
        float wave = frac((ahead + p.x * p.x * 0.0085) / 32.0 + EmpPhase);
        float leading = min(wave, 1.0 - wave) * 14.5;
        float precursorDist = (wave - 0.90) * 24.0;
        float crest = exp(-leading * leading);
        float wake = exp(-wave * 5.6) * smoothstep(0.0, 0.04, wave);
        float precursor = exp(-precursorDist * precursorDist) * 0.60;

        float2 noiseUv = float2(p.x * 0.055, ahead * 0.042 + Time * 0.14);
        float turb = fbmCloud(noiseUv * 1.4 + float2(0.0, h * 1.9));
        float filaments = fbmCloud(float2(p.x * 0.17 + turb * 0.9, h * 4.2 - Time * 0.65));
        float streak = smoothstep(0.38, 0.80, filaments);
        float band = 0.82 + 0.18 * sin(h * 24.0 + ahead * 0.80 - Time * 4.5);
        float fade = exp(-t * lerp(0.012, 0.020, inside));
        float energy = crest * (1.20 + 0.80 * streak) + wake * (0.34 + 0.36 * turb) + precursor * (0.45 + 0.80 * streak);
        energy *= envelope * fade * (1.0 + inside * 1.15 * exp(-ahead * 0.10)) * band;
        float3 tint = lerp(float3(0.01, 0.22, 0.56), float3(0.02, 0.88, 1.00), saturate(wake * 1.35 + precursor));
        tint = lerp(tint, float3(0.62, 1.00, 1.00), saturate(crest * (0.72 + 0.35 * streak)));
        float ambient = envelope * (0.028 + 0.032 * turb) * fade * (0.50 + 0.35 * inside + 0.55 * above);
        float3 light = (tint * energy * 0.44 + float3(0.01, 0.28, 0.48) * ambient) * (dt / 10.5);
        float nearSide = 1.0 - smoothstep(tCloud - 4.0, tCloud + 4.0, t);
        front += light * nearSide;
        behind += light * (1.0 - nearSide);
    }

    float buildup = EmpStrength * smoothstep(0.76, 0.995, EmpPhase);
    float impact = EmpStrength * empImpact(EmpPhase);
    if (inside > 0.01 && max(buildup, impact) > 0.0) {
        float horizon = exp(-abs(rd.y) * 4.5);
        float arc = smoothstep(0.58, 0.86, fbmCloud(float2(rd.x * 6.5, rd.y * 12.0 - Time * 3.2))) * horizon;
        front += float3(0.10, 0.90, 1.00) * (buildup * 0.14 * (0.25 + 0.75 * arc) * inside);
        front += float3(0.28, 0.96, 1.00) * (impact * (0.32 + 0.72 * horizon + 0.55 * arc) * inside);
    }
    float scale = EmpVisibility * lerp(1.0, 0.62, dayVis * (1.0 - inside * 0.65));
    front *= scale;
    behind *= scale;
}
