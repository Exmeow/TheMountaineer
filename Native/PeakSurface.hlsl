float empImpact(float phase) {
    return smoothstep(0.0, 0.012, phase) * exp(-phase * 22.0) * (1.0 - smoothstep(0.10, 0.16, phase));
}

float empArc(float phase, float strength) {
    float age = phase * 6.0;
    float rise = pow(smoothstep(0.72, 1.0, phase), 1.8) * 0.58;
    float fall = lerp(0.58, 1.0, smoothstep(0.0, 0.035, age)) * pow(saturate(1.0 - smoothstep(0.08, 1.15, age)), 1.6);
    return max(rise, fall) * strength;
}

float surfaceHash(int2 q) {
    uint x = asuint(q.x) * 1664525u + 1013904223u;
    uint y = asuint(q.y) * 2246822519u + 3266489917u;
    uint h = x ^ (y + 0x9e3779b9u);
    h ^= h >> 16u;
    h *= 2246822519u;
    h ^= h >> 13u;
    h *= 3266489917u;
    h ^= h >> 16u;
    return float(h & 0x00ffffffu) * (1.0 / 16777216.0);
}

float surfaceNoise(float2 p) {
    int2 i = int2(floor(p));
    float2 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(surfaceHash(i), surfaceHash(i + int2(1, 0)), f.x),
                lerp(surfaceHash(i + int2(0, 1)), surfaceHash(i + int2(1, 1)), f.x), f.y);
}

float3 evalEmpSurfaceDischarge(float2 worldPos, float2 screenUv, float depth, float arcEnv, float impact, float t) {
    const float pi = 3.14159265;
    float2 p = (floor(worldPos * 8.0) + 0.5) * 0.125;
    float2 q = p * 0.032 + (screenUv - 0.5) * (0.42 * depth);
    float jt = floor(t * 56.0);
    q += (float2(surfaceNoise(q * 11.0 + float2(0.0, jt * 3.17)),
                 surfaceNoise(q * 11.0 + float2(jt * 2.71, 5.3))) - 0.5) * 0.014;

    float modN = surfaceNoise(float2(depth * 1.4 + t * 0.55, t * 0.85));
    float nZoneA = surfaceNoise(q * 2.4 + float2(-t * 0.24, t * 0.62));
    float nZoneB = surfaceNoise(q * 2.4 + float2(-t * 0.24, t * 0.62 + 2.7));
    float zoneA = 0.5 - 0.5 * sin(nZoneA * pi * lerp(3.2, 5.2, modN) - modN * 1.8 + t * 11.4);
    float zoneB = 0.5 + 0.5 * sin(nZoneB * pi * lerp(5.2, 3.2, zoneA) + modN * 0.2 + t * 11.4);
    float zone = pow(saturate(zoneA * min(zoneB + 0.40, 1.0)), lerp(2.25, 1.35, impact));

    float pocket = surfaceNoise(q * 2.6 + float2(t * 0.48, -t * 0.64)) * 0.6 + zoneA * 0.4;
    float threshold = lerp(0.92, 0.08, pow(saturate(arcEnv), 0.75));
    float w1 = 0.5 - 0.5 * sin(surfaceNoise(q * 5.5 + float2(t * 0.55, t * 0.90)) * pi * lerp(5.6, 4.2, modN) + zone * 3.0 + t * 20.5 + depth * 1.6);
    float w2 = 0.5 + 0.5 * sin(surfaceNoise(q * 8.2 + float2(t * 0.78, t * 1.35)) * pi * (4.2 + w1) - zone * 2.4 + t * 16.4 - depth * 2.8);
    float w3 = 0.5 - 0.5 * sin(surfaceNoise(q * 13.0 + float2(-t * 0.36, t * 1.72)) * pi * (4.8 - w2) + t * 24.8 + depth * 2.2);
    float combined = saturate(1.0 - (1.0 - w1) * (1.0 - w2) * (1.0 - w3));
    float power = lerp(110000.0, 5200.0, saturate(arcEnv * (0.55 + 0.45 * impact)));
    float arc = pow(combined, power) * pow(max(zone, 0.0001), lerp(0.65, 0.22, arcEnv))
              * smoothstep(threshold, threshold + 0.08, pocket);

    float hit = smoothstep(0.38, 0.56, arc);
    float hot = smoothstep(0.66, 0.88, arc) * smoothstep(0.30, 0.85, impact);
    float alpha = hit * lerp(0.40, 0.19, depth);
    return lerp(float3(0.06, 0.96, 1.06), float3(2.4, 3.0, 3.4), hot) * pow(alpha, 2.2) * lerp(1.0, 1.55, impact);
}
