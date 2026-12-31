using System;
using System.Collections.Generic;

namespace TheMountaineer;

internal sealed class PeakTerrain
{
    internal const int ChunkWidth = 16, ChunkHeight = 27;
    internal const int Width = ChunkWidth * 64, Height = ChunkHeight * 64;
    internal const int SummitRow = 1667, BaseRows = 667;
    private const int LastProfileRow = 1666, CliffBase = 640, CaveFadeEnd = 750;
    private const double WallTop = 425, WallFade = 12, ClimbFade = 22, TopFade = 16;
    private const double Outcrop = 0.25, FloatingRock = 0.50;
    private const ushort Air = 0, Gabbro = 38, Limestone = 19, Marble = 18, Heavy = 30, Granite = 17, Concrete = 5;

    internal const int WallRows = 1457;
    internal readonly byte[] WallThresholds = new byte[Width * Height];
    internal readonly byte[] Backwall = new byte[Width * Height];
    internal readonly List<(int X, int FirstAir, int Anchor)> Ropes = new List<(int, int, int)>();
    internal readonly List<(int X, int Y, double Roll)> Ledges = new List<(int, int, double)>();
    internal float SummitX { get; private set; }
    private readonly int[] summitSurface = new int[Width];

    internal bool OnSummit(float x, float metres)
    {
        if (Math.Abs(x - SummitX) * FlowRules.MetresPerUnit > 25f) return false;
        float above = metres / FlowRules.MetresPerUnit - summitSurface[Floor(x + Width * .5)];
        return above >= 0 && above <= 4f;
    }

    internal struct Row
    {
        internal bool HasCore;
        internal float SolidL, SolidR, WallL, WallR, ClimbL, ClimbR;
    }

    internal static PeakTerrain Generate(ushort[,] blocks, uint seed, bool highCoverage = false)
    {
        if (blocks.GetLength(0) != Width || blocks.GetLength(1) != Height)
            throw new ArgumentException("Peak terrain requires a 1024 × 1728 block grid.", nameof(blocks));
        Array.Clear(blocks, 0, blocks.Length);
        var peak = new PeakTerrain();
        Row[] profile = BuildProfile(seed);
        peak.SummitX = (profile[LastProfileRow].SolidL + profile[LastProfileRow].SolidR - Width) * 0.5f;
        peak.WriteBackwall(profile, seed, highCoverage);
        WriteCaves(blocks, profile, seed);
        WriteCore(blocks, profile, seed);
        WriteFlanks(blocks, profile, seed);
        peak.PlaceShelves(blocks, profile, seed);
        for (int x = 0; x < Width; x++)
        {
            int y = SummitRow + (int)TopFade;
            while (y > LastProfileRow - 8 && blocks[x, y] == Air) y--;
            peak.summitSurface[x] = y + 1;
        }
        return peak;
    }

    internal static Row[] BuildProfile(uint seed)
    {
        var profile = new Row[LastProfileRow + 1];
        for (int y = 0; y < profile.Length; y++)
        {
            ref Row row = ref profile[y];
            double m = y * 0.3;
            double cx = Width * 0.5 + (Fbm(y * 0.0022, 3.1, seed + 11, 2) - 0.5) * 18 * Smoothstep(155, 265, m);
            double edgeL = (Fbm(y * 0.011, 7.3, seed + 23, 2) - 0.5) * 10;
            double edgeR = (Fbm(y * 0.011, 19.7, seed + 29, 2) - 0.5) * 10;
            double half = 0;
            if (m >= 148)
            {
                row.HasCore = true;
                const double shoulder = 58;
                if (m < 205) half = Lerp(2, 186, Math.Pow((m - 148) / 57, 0.58));
                else if (m < 320) half = 186 - 22 * Math.Sin((m - 205) / 115 * Math.PI);
                else if (m < 349) half = 186 + shoulder * Math.Pow(Smoothstep(320, 349, m), 1.38);
                else if (m < 352)
                {
                    double u = (m - 349) / 3;
                    half = 186 + shoulder * (1 - 0.10 * u * u);
                }
                else if (m <= 358) half = 186 + shoulder * 0.90 * (1 - Smoothstep(352, 358, m));
                else half = Lerp(186, 204, (m - 358) / 142);
                half = Math.Max(2, half + (Fbm(y * 0.017, 41.2, seed + 37, 2) - 0.5) * 4.5 * Smoothstep(148, 162, m));
                row.SolidL = (float)Math.Clamp(cx - half + edgeL * 0.55, 10, Width - 11);
                row.SolidR = (float)Math.Clamp(cx + half + edgeR * 0.55, 10, Width - 11);
            }
            const double climb = 70, wall = 40;
            if (m < 172)
            {
                row.ClimbL = row.WallL = 2;
                row.ClimbR = row.WallR = Width - 3;
            }
            else if (m < 238)
            {
                double t = Smoothstep(172, 238, m);
                double curve = Math.Pow(t, 0.65), reference = m >= 205 ? half : 186;
                double climbHalf = Lerp(Width * 0.5 - 2, reference + climb, curve);
                double wallHalf = Lerp(Width * 0.5 - 2, reference + wall, curve);
                row.ClimbL = (float)Math.Clamp(cx - climbHalf + edgeL * t, 2, Width - 3);
                row.ClimbR = (float)Math.Clamp(cx + climbHalf + edgeR * t, 2, Width - 3);
                row.WallL = (float)Math.Clamp(cx - wallHalf + edgeL * t, 2, Width - 3);
                row.WallR = (float)Math.Clamp(cx + wallHalf + edgeR * t, 2, Width - 3);
            }
            else
            {
                double u = (m - 349) / 14;
                double flare = Math.Exp(-u * u) * 8;
                row.ClimbL = (float)Math.Clamp(cx - (half + climb + flare) + edgeL, 4, Width - 5);
                row.ClimbR = (float)Math.Clamp(cx + (half + climb + flare) + edgeR, 4, Width - 5);
                row.WallL = (float)Math.Clamp(cx - (half + wall + flare * 0.6) + edgeL * 0.85, 4, Width - 5);
                row.WallR = (float)Math.Clamp(cx + (half + wall + flare * 0.6) + edgeR * 0.85, 4, Width - 5);
            }
        }
        return profile;
    }

    internal static int RiftSeed(uint seed) => (int)((seed ^ 0x9e3779b9u) % 997u) + 1;

    private void WriteBackwall(Row[] profile, uint seed, bool highCoverage)
    {
        double innerFade = highCoverage ? 37 : 45;
        double outerFade = highCoverage ? 78 : 71;
        var raw = new float[Width * WallRows];
        var topWave = new double[Width];
        uint edgeSeed = unchecked(seed + 8191u);
        uint riftSeed = (uint)RiftSeed(seed);
        for (int x = 0; x < Width; x++)
            topWave[x] = (Noise(x / 32.0, 5, edgeSeed + 41u) - 0.5) * 4;
        for (int y = 0; y < WallRows; y++)
        {
            Row row = profile[y];
            double m = y * 0.3;
            double shoulderOffset = (m - 344) / 15;
            double shoulder = Math.Exp(-shoulderOffset * shoulderOffset);
            double pull = Smoothstep(172, 225, m) * (20 + 10 * shoulder);
            double left = row.HasCore ? Math.Min(row.SolidL - 6.0, row.WallL + pull) : row.WallL + pull;
            double right = row.HasCore ? Math.Max(row.SolidR + 6.0, row.WallR - pull) : row.WallR - pull;
            double span = 34 + (Noise(y / 28.0, 2, edgeSeed) - 0.5) * 14;
            double sideFade = Smoothstep(195, 225, m);
            double flankFade = row.HasCore ? Smoothstep(212, 220, m) : 0;
            double caveMix = Smoothstep(168, 212, m);
            for (int x = Math.Max(0, Floor(left - span - 2)); x <= Math.Min(Width - 1, Ceiling(right + span + 2)); x++)
            {
                double center = x + 0.5;
                double outside = Math.Max(left - center, center - right);
                double sideDist = Math.Min(center - 2, Width - 2 - center);
                double fromCore = Math.Max(row.SolidL - center, center - row.SolidR);
                double open = Math.Max(Smoothstep(0, span, outside), (1 - Smoothstep(0, 12, sideDist)) * sideFade);
                open = Math.Max(open, Smoothstep(WallTop + topWave[x], WallTop + WallFade, m));
                open = Math.Max(open, flankFade * Smoothstep(54, 57, fromCore));
                if (open >= 0.999) continue;
                double target = row.HasCore && center >= row.SolidL && center <= row.SolidR ? 0.735 : 0.55 - 0.045 * shoulder;
                double localBase = Lerp(0.55, target, caveMix);
                double mid = Lerp(localBase, 0.42, Smoothstep(0, 0.68, open));
                raw[y * Width + x] = (float)(mid * (1 - Smoothstep(0.55, 1, open)));
            }

            if (!row.HasCore || m <= 200) continue;
            double onset = Smoothstep(200, 225, m);
            for (int side = -1; side <= 1; side += 2)
            {
                double edge = side < 0 ? row.SolidL : row.SolidR;
                for (int i = 30; i <= 85; i++)
                {
                    int x = Floor(edge + side * i);
                    if (x < 2 || x >= Width - 2) continue;
                    double d = side * (x + 0.5 - edge);
                    double band = Smoothstep(30, innerFade, d) * (1 - Smoothstep(outerFade, 85, d));
                    double top = 1 - Smoothstep(WallTop + topWave[x], WallTop + WallFade, m);
                    double warp = Noise(x / 23.0, y / 19.0, seed + 30121) - 0.5;
                    double mass = Noise((x + 7 * warp) / 12, y / 19.0, seed + 30133);
                    double vein = Noise(x / 5.0, y / 7.0, seed + 30139);
                    double field = 0.8 * mass + 0.2 * vein + 0.09 * Cave(x * 0.88, y, seed + 23011, seed + 2777);
                    if (highCoverage) field += Lerp(.2658, .0825, Smoothstep(41, 57, d));
                    float fragment = (float)(0.69 * Smoothstep(0.50, 0.67, field) * band * onset * top);
                    int k = y * Width + x;
                    raw[k] = Math.Max(raw[k], fragment);
                }
            }
        }

        var samples = new byte[raw.Length];
        var fieldFloor = new ushort[raw.Length];
        var visited = new bool[raw.Length];
        var queue = new int[raw.Length];
        Sample(raw);
        Prune(1, raw);
        for (int k = 0; k < raw.Length; k++)
            WallThresholds[k] = (byte)MathF.Round(255f * raw[k]);

        do Sample(null);
        while (Prune(1, null) | Prune(2, null));
        for (int k = 0; k < samples.Length; k++)
            Backwall[k] = samples[k] >= 2 ? (byte)1 : (byte)0;

        void Sample(float[]? original)
        {
            for (int k = 0; k < samples.Length; k++)
            {
                samples[k] = SampleWallRock(WallThresholds, k % Width, k / Width, riftSeed,
                    original == null ? -1f : original[k], out float minField);
                fieldFloor[k] = (ushort)MathF.Round(Math.Clamp(minField, 0f, 1f) * 65535f);
            }
        }

        bool Prune(int rockSamples, float[]? original)
        {
            bool changed = false;
            Array.Clear(visited, 0, visited.Length);
            for (int k = 0; k < visited.Length; k++)
            {
                if (visited[k] || samples[k] < rockSamples) continue;
                visited[k] = true;
                queue[0] = k;
                int count = 1, minX = Width, maxX = 0, minY = WallRows, maxY = 0;
                for (int i = 0; i < count; i++)
                {
                    int x = queue[i] % Width, y = queue[i] / Width;
                    minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
                    minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
                    for (int ny = Math.Max(0, y - 1); ny < Math.Min(WallRows, y + 2); ny++)
                    for (int nx = Math.Max(0, x - 1); nx < Math.Min(Width, x + 2); nx++)
                    {
                        int n = ny * Width + nx;
                        if (visited[n] || samples[n] < rockSamples) continue;
                        visited[n] = true;
                        queue[count++] = n;
                    }
                }
                if (count >= 12 && maxX - minX >= 2 && maxY - minY >= 2) continue;
                for (int i = 0; i < count; i++)
                {
                    int cell = queue[i], x = cell % Width, y = cell / Width;
                    if (original != null) original[cell] = 0;
                    else if (WallThresholds[cell] != 0)
                    {
                        WallThresholds[cell] = 0;
                        changed = true;
                    }
                    for (int ny = Math.Max(0, y - 1); ny < Math.Min(WallRows, y + 2); ny++)
                    for (int nx = Math.Max(0, x - 1); nx < Math.Min(Width, x + 2); nx++)
                    {
                        int n = ny * Width + nx;
                        if (samples[n] >= rockSamples) continue;
                        float cap = MathF.Max(0f, fieldFloor[n] / 65535f - 0.025f);
                        if (original != null) original[n] = MathF.Min(original[n], cap);
                        else if (WallThresholds[n] != 0)
                        {
                            WallThresholds[n] = (byte)Math.Min(WallThresholds[n] - 1, (int)(cap * 255f));
                            changed = true;
                        }
                    }
                }
            }
            return changed;
        }
    }

    internal void AddShelter(int left, int bottom, int right, int top, uint seed)
    {
        uint salt = (uint)RiftSeed(seed);
        for (int y = Math.Max(0, bottom); y < Math.Min(top, WallRows); y++)
        for (int x = Math.Max(0, left); x < Math.Min(right, Width); x++)
        {
            float dx = Math.Max(0f, 4.5f - Math.Min(x - left, right - 1 - x));
            float dy = Math.Max(0f, 4.5f - Math.Min(y - bottom, top - 1 - y));
            float edge = MathF.Sqrt(dx * dx + dy * dy);
            float erosion = 2.4f * VNoise(x * .46f, y * .46f, salt) + Hash21i(x, y, salt);
            byte fill = edge <= 2.2f ? byte.MaxValue :
                (byte)MathF.Round(255f * (1f - SkyRules.Smoothstep(3.6f, 6.8f, edge + erosion)));
            int k = y * Width + x;
            WallThresholds[k] = Math.Max(WallThresholds[k], fill);
        }
        for (int y = Math.Max(0, bottom - 1); y < Math.Min(top + 1, WallRows); y++)
        for (int x = Math.Max(0, left - 1); x < Math.Min(right + 1, Width); x++)
            if (SampleWallRock(WallThresholds, x, y, salt) >= 2) Backwall[y * Width + x] = 1;
    }

    internal static byte SampleWallRock(byte[] thresholds, int x, int y, uint riftSeed) =>
        SampleWallRock(thresholds, x, y, riftSeed, -1f, out _);

    private static byte SampleWallRock(byte[] thresholds, int x, int y, uint riftSeed, float raw, out float minField)
    {
        minField = 1f;
        if (y >= WallRows || raw >= 0f && raw <= 0.004f) return 0;
        byte solid = 0;
        for (int i = 0; i < 4; i++)
        {
            float sx = x + 0.25f + 0.5f * (i & 1), sy = y + 0.25f + 0.5f * (i >> 1);
            float th = raw >= 0f ? raw : SampleWallThreshold(thresholds, sx, sy);
            if (th <= 0.004f) continue;
            float f = EvalPeakRiftField(sx - Width * 0.5f, sy - Height * 0.5f, riftSeed, th);
            minField = MathF.Min(minField, f);
            if (f < th) solid++;
        }
        return solid;
    }

    private static float SampleWallThreshold(byte[] thresholds, float x, float y)
    {
        float gx = Math.Clamp(x - 0.5f, 0f, Width - 1), gy = Math.Clamp(y - 0.5f, 0f, Height - 1);
        int x0 = (int)gx, y0 = (int)gy, x1 = Math.Min(x0 + 1, Width - 1), y1 = Math.Min(y0 + 1, Height - 1);
        const float unit = 1f / 255f;
        float a = SkyRules.Lerp(thresholds[y0 * Width + x0] * unit, thresholds[y0 * Width + x1] * unit, gx - x0);
        float b = SkyRules.Lerp(thresholds[y1 * Width + x0] * unit, thresholds[y1 * Width + x1] * unit, gx - x0);
        return SkyRules.Lerp(a, b, gy - y0);
    }


    private static float Hash21i(int x, int y, uint salt)
    {
        unchecked
        {
            uint h = ((uint)x * 1664525u + 1013904223u) ^ ((uint)y * 2246822519u + 3266489917u + salt * 2654435761u + 0x9e3779b9u);
            h = (h ^ (h >> 16)) * 2246822519u;
            h = (h ^ (h >> 13)) * 3266489917u;
            return ((h ^ (h >> 16)) & 0x00ffffffu) * (1f / 16777216f);
        }
    }

    private static float VNoise(float x, float y, uint salt)
    {
        int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
        float fx = x - ix, fy = y - iy;
        fx = fx * fx * (3f - 2f * fx);
        fy = fy * fy * (3f - 2f * fy);
        float a = SkyRules.Lerp(Hash21i(ix, iy, salt), Hash21i(ix + 1, iy, salt), fx);
        float b = SkyRules.Lerp(Hash21i(ix, iy + 1, salt), Hash21i(ix + 1, iy + 1, salt), fx);
        return SkyRules.Lerp(a, b, fy);
    }

    private static float EvalPeakRiftField(float x, float y, uint seed, float threshold)
    {
        x = (MathF.Floor(x * 8f) + 0.5f) * 0.125f;
        y = (MathF.Floor(y * 8f) + 0.5f) * 0.125f;
        float cx = VNoise(x * 0.062f + 3.1f, y * 0.062f + 3.1f, seed + 11u) - 0.5f;
        float cy = VNoise(x * 0.062f + 19.7f, y * 0.062f + 19.7f, seed + 23u) - 0.5f;
        float mx = VNoise(x * 0.190f + 7.4f, y * 0.190f + 7.4f, seed + 37u) - 0.5f;
        float my = VNoise(x * 0.190f + 41.2f, y * 0.190f + 41.2f, seed + 53u) - 0.5f;
        float kx = VNoise(x * 0.600f + 11.3f, y * 0.600f + 11.3f, seed + 71u) - 0.5f;
        float ky = VNoise(x * 0.600f + 29.8f, y * 0.600f + 29.8f, seed + 89u) - 0.5f;
        float keep = SkyRules.Smoothstep(0.36f, 0.64f, threshold);
        float wx = x + cx * 5.8f + mx * 1.9f + kx * (0.65f * keep);
        float wy = y + cy * 5.8f + my * 1.9f + ky * (0.65f * keep);
        float b1 = VNoise(wx * 0.068f, wy * 0.068f, seed + 101u);
        float b2 = VNoise(wx * 0.145f + 13.7f, wy * 0.145f + 13.7f, seed + 131u);
        float coarse = b1 * 0.61f + b2 * 0.39f;
        if (keep == 0f) return coarse;
        float b3 = VNoise(wx * 0.300f + 27.1f, wy * 0.300f + 27.1f, seed + 163u);
        float breach = SkyRules.Lerp(coarse, b1 * 0.52f + b2 * 0.33f + b3 * 0.15f, keep);
        if (keep <= 0.001f) return breach;

        float ax = x + cx * 5.2f + mx * 1.5f + kx * 0.42f;
        float ay = y + cy * 5.2f + my * 1.5f + ky * 0.42f;
        float bx = x + cx * 4.5f + mx * 1.3f + kx * 0.38f;
        float by = y + cy * 4.5f + my * 1.3f + ky * 0.38f;
        float r1 = Math.Clamp(1f - MathF.Abs(2f * VNoise((0.927f * ax - 0.375f * ay) * 0.042f + 5.2f,
            (0.375f * ax + 0.927f * ay) * 0.135f + 5.2f, seed + 197u) - 1f), 0f, 1f);
        float r2 = Math.Clamp(1f - MathF.Abs(2f * VNoise((0.829f * bx + 0.559f * by) * 0.056f + 17.8f,
            (-0.559f * bx + 0.829f * by) * 0.175f + 17.8f, seed + 229u) - 1f), 0f, 1f);
        float env = SkyRules.Smoothstep(0.32f, 0.66f, b1 * 0.72f + b2 * 0.28f);
        float crack1 = r1 * r1 * r1 * MathF.Sqrt(r1) * (0.62f + 0.38f * env);
        float r2sq = r2 * r2;
        float crack2 = r2sq * r2sq * r2 * (0.42f + 0.58f * env);
        float sat = VNoise(wx * 0.36f + 63.4f, wy * 0.36f + 63.4f, seed + 263u) * SkyRules.Smoothstep(0.40f, 0.64f, b1) * 0.88f;
        float f = MathF.Max(breach, MathF.Max(crack1, crack2 * 0.90f) * (0.7476f * keep));
        f = MathF.Max(f, sat * (0.84f * keep));
        return f + (VNoise(x * 0.78f + 91.2f, y * 0.78f + 91.2f, seed + 293u) - 0.5f) * (0.042f * keep);
    }

    private static void WriteCaves(ushort[,] blocks, Row[] profile, uint seed)
    {
        for (int y = 0; y < CaveFadeEnd; y++)
        {
            Row row = profile[y];
            double fade = 1 - Smoothstep(BaseRows - 25, CaveFadeEnd, y);
            if (fade <= 0.01) break;
            double threshold = Lerp(-0.46, -0.715, fade);
            int first = Math.Max(2, Floor(row.ClimbL - ClimbFade));
            int last = Math.Min(Width - 3, Ceiling(row.ClimbR + ClimbFade));
            for (int x = first; x <= last; x++)
            {
                if (row.HasCore && x > row.SolidL + 2 && x < row.SolidR - 2) continue;
                if (y < 12 && Math.Abs(x - Width / 2) < 16) continue;
                if (Cave(x, y, seed + 1337, seed + 2777) > Lerp(threshold, 0.8, EdgeLoss(row, x, y))) blocks[x, y] = Gabbro;
            }
        }
    }

    private static void WriteCore(ushort[,] blocks, Row[] profile, uint seed)
    {
        uint mat = seed + 5501, frac = seed + 6607, gran = seed + 7717;
        var surface = new int[Width];
        for (int x = 0; x < Width; x++) surface[x] = SummitRow + Round((Fbm(x * 0.032, 1.7, mat, 2) - 0.5) * 5);
        for (int y = 494; y < profile.Length; y++)
        {
            Row row = profile[y];
            for (int x = Floor(row.SolidL); x <= Ceiling(row.SolidR); x++)
            {
                if (y > surface[x]) continue;
                double side = Math.Min(x - (double)row.SolidL, row.SolidR - (double)x);
                double bottom = y * 0.3 < 214 ? (y - 493) * 0.85 : 999;
                double edge = Math.Min(side, Math.Min(surface[x] - y, bottom));
                double d = edge + (Fbm(x * 0.022, y * 0.022, mat) - 0.5) * 14
                    + Cellular(x * 0.065, y * 0.065, frac) * 24 * 0.55
                    + (Fbm(x * 0.11, y * 0.11, mat + 313, 2) - 0.5) * 14;
                double chunk = Fbm(x * 0.085, y * 0.085, frac + 99);
                double cell = Math.Clamp((Cellular(x * 0.11, y * 0.11, frac + 211) + 0.85) * 1.15, 0, 1);
                double mix = chunk * 0.55 + cell * 0.33 + Hash(x, y, frac + 503) * 0.12;
                const int crust = 8, limestone = crust + 20, marble = crust + 44;
                ushort block;
                if (d < crust - 4) block = d > crust - 9 && mix < 0.18 ? Limestone : Gabbro;
                else if (d < crust + 12) block = mix < Smoothstep(crust - 4, crust + 12, d) ? Limestone : Gabbro;
                else if (d < limestone - 6) block = mix > 0.86 ? Gabbro : mix < 0.16 ? Marble : Limestone;
                else if (d < limestone + 16) block = mix < Smoothstep(limestone - 6, limestone + 16, d) ? Marble : Limestone;
                else if (d < marble - 6)
                    block = mix > 0.85 ? Limestone : mix < 0.18 ? (Fbm(x * 0.06, y * 0.06, gran) > 0.48 ? Heavy : Granite) : Marble;
                else if (d < marble + 22)
                    block = mix >= Smoothstep(marble - 6, marble + 22, d) ? Marble : Fbm(x * 0.06, y * 0.06, gran) > 0.48 ? Heavy : Granite;
                else
                {
                    double core = Fbm(x * 0.055, y * 0.055, gran) + Cellular(x * 0.060, y * 0.060, gran + 41) * 0.32;
                    block = core < 0.05 && chunk > 0.56 ? Marble : core > 0.40 ? Heavy : Granite;
                }
                blocks[x, y] = block;
            }
        }
    }

    private static void WriteFlanks(ushort[,] blocks, Row[] profile, uint seed)
    {
        double grown = Lerp(0.70, 0.54, Outcrop), floating = Lerp(-0.64, -0.78, FloatingRock);
        for (int y = CliffBase; y < SummitRow + TopFade; y++)
        {
            Row row = profile[Math.Min(y, LastProfileRow)];
            double entry = 1 - Smoothstep(CliffBase, CaveFadeEnd, y);
            for (int side = -1; side <= 1; side += 2)
            {
                Edges(row, side, out double inner, out double outer);
                double end = outer + side * ClimbFade, span = Math.Max(12, Math.Abs(outer - inner));
                int first = Math.Max(2, Floor(Math.Min(inner, end))), last = Math.Min(Width - 3, Ceiling(Math.Max(inner, end)));
                for (int x = first; x <= last; x++)
                {
                    if (blocks[x, y] != Air) continue;
                    double u = Math.Abs(x - inner) / span, loss = EdgeLoss(row, x, y);
                    double warp = y + (Fbm(x * 0.036, y * 0.036, seed + 19333, 2) - 0.5) * 10;
                    double strata = Fbm(x * 0.044, warp * 0.15, seed + 12007);
                    double crags = Fbm((x + side * y * 0.28) * 0.082, y * 0.072, seed + 15101, 2);
                    double attach = Math.Pow(Math.Clamp(1 - u / 0.56, 0, 1), 1.55);
                    double fracture = Fbm(x * 0.024, y * 0.048, seed + 15178, 2);
                    double score = strata * 0.65 + crags * 0.35 + attach * 0.17 - Smoothstep(0.44, 0.72, fracture) * 0.24;
                    if (score > Lerp(grown, 1.18, loss) || Cave(x * 0.88, y, seed + 23011, seed + 2777) >
                        Lerp(floating + 0.48 * Math.Max(1 - Smoothstep(0.26, 0.60, u), entry), 0.8, loss)) blocks[x, y] = Gabbro;
                }
            }
        }
    }

    private void PlaceShelves(ushort[,] blocks, Row[] profile, uint seed)
    {
        double Next()
        {
            seed += 0x6D2B79F5u;
            uint t = (seed ^ (seed >> 15)) * (1 | seed);
            t = (t + (t ^ (t >> 7)) * (61 | t)) ^ t;
            return (t ^ (t >> 14)) * (1.0 / 4294967296);
        }
        void Spur(double inner, int length, int top, int side)
        {
            int root = 4 + Floor(Next() * 7), tip = 1 + Floor(Next() * 2);
            double tilt = (Next() - 0.46) * 0.20;
            uint local = (uint)(Next() * 100000);
            for (int i = 0; i <= length + 2; i++)
            {
                int x = Round(inner + side * (i - 2));
                if (x < 2 || x >= Width - 2) continue;
                int jitter = Round(i * tilt + (Noise(x * 0.24, top * 0.15, local) - 0.5) * 2.6);
                int y = Math.Min(SummitRow, top + jitter);
                double under = (Noise(x * 0.20, top * 0.20, local + 511) - 0.38) * 3.5;
                int thick = Math.Max(1, Round(Lerp(root, tip, Math.Pow(Math.Min((double)i / length, 1), 0.72)) + under));
                for (int dy = 0; dy < thick; dy++)
                {
                    int yy = y - dy;
                    if (yy >= 0 && blocks[x, yy] == Air && dy + 0.5 < thick * (1 - EdgeLoss(profile[Math.Min(yy, LastProfileRow)], x, yy)))
                        blocks[x, yy] = Gabbro;
                }
            }
        }
        void Beam(int x0, int x1, int y)
        {
            int first = Math.Max(2, Math.Min(x0, x1)), last = Math.Min(Width - 3, Math.Max(x0, x1));
            for (int yy = y - 1; yy <= y; yy++)
                if (EdgeLoss(profile[yy], first, yy) > 0.5 || EdgeLoss(profile[yy], last, yy) > 0.5) return;
            for (int x = first; x <= last; x++) blocks[x, y] = blocks[x, y - 1] = Concrete;
        }
        int spanY = SummitRow - CliffBase;
        for (int side = -1; side <= 1; side += 2)
        {
            int count = Round(Lerp(28, 76, Outcrop));
            for (int i = 0; i < count; i++)
            {
                int y = CliffBase + Floor(Next() * (spanY - 6));
                Edges(profile[y], side, out double inner, out double outer);
                int reach = Round(Lerp(12, Math.Max(12, Math.Abs(outer - inner)) * 0.56, Math.Pow(Next(), 0.72)));
                Spur(inner, reach, y, side);
            }
            for (int i = 0; i < 14; i++)
            {
                int y = CliffBase + 10 + Floor(Next() * (spanY - 16));
                Edges(profile[y], side, out double inner, out double outer);
                double span = Math.Max(12, Math.Abs(outer - inner));
                if (Next() < 0.6)
                {
                    int reach = Round(Lerp(10, Math.Min(28, span * 0.5), Next()));
                    Beam(Round(inner - side * 2), Round(inner + side * reach), y);
                }
                else
                {
                    double center = inner + side * Lerp(0.38, 0.82, Next()) * span;
                    int half = 4 + Floor(Next() * 6);
                    Beam(Round(center - half), Round(center + half), y);
                }
            }
            for (int tries = 0, placed = 0; tries < 280 && placed < 16; tries++)
            {
                int y = CliffBase + 12 + Floor(Next() * (spanY - 20));
                Edges(profile[y], side, out double inner, out double outer);
                int x = Round(Lerp(inner, outer, Lerp(0.10, 0.88, Next())));
                if (blocks[x, y] != Air) continue;
                int top = y;
                while (top < SummitRow && top - y < 32 && blocks[x, top] == Air) top++;
                if (top >= SummitRow || blocks[x, top] == Air) continue;
                int length = 11 + Floor(Next() * 19), bottom = top - 1;
                while (bottom > CliffBase && top - bottom < length && blocks[x, bottom] == Air) bottom--;
                if (top - bottom < 8 || Ropes.Exists(r => Math.Abs(r.X - x) < 14 && Math.Abs(r.Anchor - top) < 35)) continue;
                Ropes.Add((x, bottom + 1, top));
                placed++;
            }
            for (int tries = 0, placed = 0; tries < 320 && placed < 12; tries++)
            {
                int y = CliffBase + 8 + Floor(Next() * (spanY - 12));
                Edges(profile[y], side, out double inner, out double outer);
                int x = Round(Lerp(inner, outer, Lerp(0.10, 0.90, Next())));
                if (blocks[x, y] != Air) continue;
                int floor = y;
                while (floor > CliffBase && y - floor < 22 && blocks[x, floor - 1] == Air) floor--;
                if (floor <= CliffBase || blocks[x, floor - 1] == Air || blocks[x, floor + 1] != Air || blocks[x, floor + 2] != Air) continue;
                Ledges.Add((x, floor, Next()));
                placed++;
            }
        }
        for (int i = 0; i < 65; i++)
        {
            int y = 24 + Floor(Next() * (BaseRows - 36)), x = 24 + Floor(Next() * (Width - 48));
            Row row = profile[y];
            if (row.HasCore && x >= row.SolidL - 4 && x <= row.SolidR + 4 || blocks[x, y] != Air) continue;
            int half = 5 + Floor(Next() * 11);
            Beam(x - half, x + half, y);
        }
        Ropes.RemoveAll(r => !HasClearRope(blocks, r.X, r.FirstAir, r.Anchor));
        Ledges.RemoveAll(p => blocks[p.X, p.Y] != Air || blocks[p.X, p.Y + 1] != Air || blocks[p.X, p.Y + 2] != Air);
    }

    private static bool HasClearRope(ushort[,] blocks, int x, int first, int anchor)
    {
        for (int y = first; y < anchor; y++) if (blocks[x, y] != Air) return false;
        return true;
    }

    private static void Edges(Row row, int side, out double inner, out double outer)
    {
        inner = side < 0 ? row.SolidL : row.SolidR;
        outer = side < 0 ? row.ClimbL : row.ClimbR;
    }

    private static double EdgeLoss(Row row, int x, int y)
    {
        double center = x + 0.5;
        double loss = Math.Max(Smoothstep(0, ClimbFade, Math.Max(row.ClimbL - center, center - row.ClimbR)),
            Smoothstep(SummitRow, SummitRow + TopFade, y));
        return loss * loss;
    }

    private static double Cave(double x, int y, uint seed, uint freqSeed)
    {
        double frequency = 0.060 + (Noise(x * 0.00037, y * 0.00037, freqSeed) * 2 - 1) * 0.010;
        x *= frequency;
        double v = y * frequency, result = 0, amp = 1 / 1.75;
        for (uint i = 0; i < 3; i++)
        {
            result += Cellular(x, v, seed + i * 2971) * amp;
            x *= 1.5;
            v *= 1.5;
            amp *= 0.5;
        }
        return result;
    }

    private static double Cellular(double x, double y, uint seed, double jitter = 0.43701595)
    {
        int ix = Floor(x), iy = Floor(y);
        double nearest = 9999;
        for (int cy = iy - 1; cy <= iy + 1; cy++)
        for (int cx = ix - 1; cx <= ix + 1; cx++)
        {
            uint h1 = Mix(cx, cy, seed), h2 = Scramble(h1 ^ 0x517cc1b7u);
            double rx = (h1 ^ (h1 >> 16)) * (2.0 / 4294967296) - 1;
            double ry = (h2 ^ (h2 >> 16)) * (2.0 / 4294967296) - 1;
            double dx = cx + 0.5 + rx * jitter - x, dy = cy + 0.5 + ry * jitter - y;
            nearest = Math.Min(nearest, dx * dx + dy * dy);
        }
        return nearest - 1;
    }

    private static double Fbm(double x, double y, uint seed, int octaves = 3)
    {
        double sum = 0, amp = 0.5, freq = 1, norm = 0;
        for (uint i = 0; i < octaves; i++)
        {
            sum += Noise(x * freq, y * freq, seed + i * 1013) * amp;
            norm += amp;
            amp *= 0.5;
            freq *= 2.02;
        }
        return sum / norm;
    }

    private static double Noise(double x, double y, uint seed)
    {
        int ix = Floor(x), iy = Floor(y);
        double fx = Ease(x - ix), fy = Ease(y - iy);
        double a = Hash(ix, iy, seed), b = Hash(ix + 1, iy, seed), c = Hash(ix, iy + 1, seed), d = Hash(ix + 1, iy + 1, seed);
        return a + (b - a) * fx + (c - a + (a - b - c + d) * fx) * fy;
    }

    private static double Hash(int x, int y, uint seed)
    {
        uint h = Mix(x, y, seed);
        return (h ^ (h >> 16)) * (1.0 / 4294967296);
    }
    private static uint Mix(int x, int y, uint seed) => unchecked(Scramble((uint)x * 374761393u ^ (uint)y * 668265263u ^ seed * 1442695041u));
    private static uint Scramble(uint h) => unchecked((h ^ (h >> 13)) * 1274126177u);
    private static int Floor(double x) => (int)Math.Floor(x);
    private static int Ceiling(double x) => (int)Math.Ceiling(x);
    private static int Round(double x) => Floor(x + 0.5);
    private static double Lerp(double a, double b, double t) => a + (b - a) * t;
    private static double Ease(double t) => t * t * (3 - 2 * t);
    private static double Smoothstep(double a, double b, double x) => Ease(Math.Clamp((x - a) / (b - a), 0, 1));
}
