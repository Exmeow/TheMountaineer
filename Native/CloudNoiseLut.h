#pragma once
#include <cmath>
#include <cstdint>

namespace TmCloudLut {
inline float Hash(int x, int y) {
    const uint32_t qx = static_cast<uint32_t>(x + 131072);
    const uint32_t qy = static_cast<uint32_t>(y + 262144);
    uint32_t h = qx * 1664525u + qy * 1013904223u;
    h ^= h >> 16u; h *= 2246822519u;
    h ^= h >> 13u; h *= 3266489917u;
    h ^= h >> 16u;
    return float(h & 0x00ffffffu) * (1.0f / 16777216.0f);
}

inline float Noise(float u, float v, int a, int b, float offsetX, float offsetY) {
    const float p = float(a) * u - float(b) * v + offsetX;
    const float q = float(b) * u + float(a) * v + offsetY;
    const int ix = int(std::floor(p)), iy = int(std::floor(q));
    float fx = p - float(ix), fy = q - float(iy);
    fx = fx * fx * fx * (fx * (fx * 6.0f - 15.0f) + 10.0f);
    fy = fy * fy * fy * (fy * (fy * 6.0f - 15.0f) + 10.0f);
    const float invDet = 1.0f / float(a * a + b * b);
    auto corner = [&](int cx, int cy) {
        const float dx = float(cx) - offsetX, dy = float(cy) - offsetY;
        const int tu = int(std::floor((float(a) * dx + float(b) * dy) * invDet + 0.5f));
        const int tv = int(std::floor((-float(b) * dx + float(a) * dy) * invDet + 0.5f));
        return Hash(cx - a * tu + b * tv, cy - b * tu - a * tv);
    };
    const float h00 = corner(ix, iy), h10 = corner(ix + 1, iy);
    const float h01 = corner(ix, iy + 1), h11 = corner(ix + 1, iy + 1);
    const float x0 = h00 + (h10 - h00) * fx, x1 = h01 + (h11 - h01) * fx;
    return x0 + (x1 - x0) * fy;
}

inline float Fbm(float u, float v, float baseOffsetX, float baseOffsetY) {
    constexpr int a[]{16, 26, 18, -36};
    constexpr int b[]{0, 19, 63, 127};
    constexpr float weight[]{0.54f, 0.2592f, 0.1244f, 0.0597f};
    float ox = baseOffsetX, oy = baseOffsetY, value = 0.0f;
    for (int octave = 0; octave < 4; ++octave) {
        value += weight[octave] * Noise(u, v, a[octave], b[octave], ox, oy);
        const float nextX = (0.8f * ox - 0.6f * oy) * 2.02f + 17.1f;
        oy = (0.6f * ox + 0.8f * oy) * 2.02f + 9.3f;
        ox = nextX;
    }
    return value;
}
}
