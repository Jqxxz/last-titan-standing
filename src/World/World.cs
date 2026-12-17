using System.Numerics;
using Raylib_cs;

namespace LastTitan;

public enum DmgSrc { Melee, Breath, Stomp, Body, Explosion, Enemy, Military, Pulse }

public class Building
{
    public Vector3 Pos;            // centre of footprint at base height
    public float W, D, H;
    public int NX, NZ, NY;
    public float CW, CD, CH;
    public float[] Hp;
    public float ChunkHp;
    public bool Intact = true, Collapsing, Gone;
    public int Alive, Total;
    public float SinkY, SinkV;
    public Vector3 Col;
    public float Seed;
    public int Mat = Shaders.Building;
    public int Roof;               // 0 none, 1 antenna, 2 rooftop units, 3 water tower, 4 spire, 5 crane, 6 helipad, 7 lit crown, 8 billboard, 9 lattice tower
    public int Parent = -1;
    public List<int> Children;
    public bool Landmark;
    public Vector3 Min => new(Pos.X - W / 2, Pos.Y, Pos.Z - D / 2);
    public Vector3 Max => new(Pos.X + W / 2, Pos.Y + H, Pos.Z + D / 2);
    public int Idx(int ix, int iy, int iz) => (iy * NZ + iz) * NX + ix;
    public Vector3 ChunkCenter(int ix, int iy, int iz)
        => new(Pos.X - W / 2 + (ix + 0.5f) * CW, Pos.Y + (iy + 0.5f) * CH - SinkY, Pos.Z - D / 2 + (iz + 0.5f) * CD);
}

public class Prop
{
    public int Kind;   // 0 car, 1 tree, 2 lamp, 3 container, 4 pine, 5 bus, 6 fuel tank
    public Vector3 Pos;
    public float Yaw, R, H;
    public Vector3 Col;
    public bool Alive = true;
}

/// <summary>The city: terrain, river, ocean, destructible buildings and props, plus damage, raycast and contact queries.</summary>
public static class World
{
    // layout: a 3 km x 3 km street grid (120 m pitch, every third line an avenue), ocean to the west, hills around
    public const float CityHalf = 1500f;
    public const float Pitch = 120f;
    public const int Lines = 26;
    public const float WaterLevel = -4f;
    public const float MapHalf = 3300f;
    public const float PlayHalf = 2900f;
    public static readonly List<Building> Buildings = new();
    public static readonly List<Prop> Props = new();
    static readonly List<(Vector3 pos, Vector3 size, Vector3 col)> rubble = new();
    static readonly List<(Vector3 pos, float size, float life)> scorches = new();
    static readonly List<(Vector3 pos, Vector3 size, Vector3 col, int type)> statics = new();
    public static Vector3 Landmark;

    public static Action<Vector3, int, string, bool> OnScore;
    public static bool ScoreToPlayer = true;
    static void Score(Vector3 p, int pts, string label, bool big) { if (ScoreToPlayer) OnScore?.Invoke(p, pts, label, big); }

    const float Cell = 64f;
    const float GridOrigin = -3400f;
    const int GridN = 107;
    static List<int>[] gridB, gridP;
    static int[] stampB = Array.Empty<int>();
    static int stampCounter;

    public static int BuildingsStanding => Buildings.Count(b => !b.Gone && !b.Collapsing);
    public static float LineX(int k) => -CityHalf + k * Pitch;
    public static float RoadHalf(int k) => k % 3 == 0 ? 15f : 10f;

    // ---------------- terrain ----------------
    public static float RiverZ(float x) => 260f + 170f * MathF.Sin(x / 520f + 0.6f);

    public static float Height(float x, float z)
    {
        float ocean = MX.Smooth(-1560f, -1820f, x);
        float edge = MathF.Max(x, MathF.Abs(z));
        float hill = MX.Smooth(1540f, 2200f, edge) * (50f + 240f * MX.Fbm(x * 0.0012f + 10f, z * 0.0012f + 3f));
        hill *= 1 - ocean;
        float beach = x < -1512f ? MX.Smooth(-1512f, -1575f, x) * 3f : 0f;
        float rd = MathF.Abs(z - RiverZ(x));
        float river = x < 1560f && x > -1600f ? MX.Smooth(58f, 34f, rd) * 13f : 0f;
        return hill - ocean * 42f - beach - river;
    }

    public static Vector3 Normal(float x, float z)
    {
        float e = 3f;
        return Vector3.Normalize(new Vector3(Height(x - e, z) - Height(x + e, z), 2 * e, Height(x, z - e) - Height(x, z + e)));
    }

    static int terrainLo = -1;

    static Mesh BuildTerrain(int n = 250)
    {
        float size = MapHalf * 2, step = size / n, o = -MapHalf;
        int vc = (n + 1) * (n + 1);
        var v = new float[vc * 3]; var nr = new float[vc * 3]; var uv = new float[vc * 2];
        for (int j = 0; j <= n; j++)
            for (int i = 0; i <= n; i++)
            {
                int k = j * (n + 1) + i;
                float x = o + i * step, z = o + j * step;
                v[k * 3] = x; v[k * 3 + 1] = Height(x, z); v[k * 3 + 2] = z;
                var nn = Normal(x, z);
                nr[k * 3] = nn.X; nr[k * 3 + 1] = nn.Y; nr[k * 3 + 2] = nn.Z;
            }
        var idx = new ushort[n * n * 6]; int c = 0;
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                ushort a = (ushort)(j * (n + 1) + i), b = (ushort)(a + 1), d = (ushort)(a + n + 1), e = (ushort)(d + 1);
                idx[c++] = a; idx[c++] = d; idx[c++] = b;
                idx[c++] = b; idx[c++] = d; idx[c++] = e;
            }
        return Renderer.BuildMesh(v, nr, uv, idx);
    }

    // ---------------- generation ----------------
    static Random rng;
    static float RR(float a, float b) => a + (float)rng.NextDouble() * (b - a);
    static bool Ch(double p) => rng.NextDouble() < p;

    static readonly Vector3[] Concrete =
    {
        new(0.58f, 0.56f, 0.53f), new(0.66f, 0.6f, 0.5f), new(0.47f, 0.3f, 0.24f), new(0.72f, 0.71f, 0.68f),
        new(0.42f, 0.41f, 0.4f), new(0.55f, 0.47f, 0.38f), new(0.62f, 0.64f, 0.66f), new(0.5f, 0.5f, 0.55f)
    };
    static readonly Vector3[] GlassFrame =
    {
        new(0.55f, 0.6f, 0.65f), new(0.3f, 0.34f, 0.38f), new(0.62f, 0.62f, 0.6f), new(0.2f, 0.24f, 0.3f), new(0.45f, 0.5f, 0.48f)
    };

    /// <summary>Picks a building seed that makes the facade shader use the given style (0 punched, 1 curtain wall, 2 small windows, 3 fins, 4 ribbons).</summary>
    static float SeedFor(int style) => (rng.Next(0, 7) + (style + RR(0.1f, 0.9f)) / 5f) / 7.13f;

    static float Potential(float x, float z)
    {
        float g(float cx, float cz, float peak, float sig) { float d2 = (x - cx) * (x - cx) + (z - cz) * (z - cz); return peak * MathF.Exp(-d2 / (2 * sig * sig)); }
        float p = MathF.Max(g(260, -260, 470, 360), MathF.Max(g(-640, 520, 290, 300), g(820, 760, 230, 280)));
        p = MathF.Max(p, g(-60, -980, 170, 260));
        return p + 18 + 26 * MX.Fbm(x * 0.004f + 3, z * 0.004f + 7);
    }

    public static void Generate(int seed)
    {
        rng = new Random(seed);
        Buildings.Clear(); Props.Clear(); rubble.Clear(); scorches.Clear(); statics.Clear(); blasts.Clear();
        if (Renderer.TerrainMissing) { Renderer.SetTerrain(BuildTerrain()); terrainLo = Renderer.Register(BuildTerrain(90)); }

        int parkA = 13, parkB = 9; // a big central park spanning 2x2 blocks
        for (int bx = 0; bx < Lines - 1; bx++)
            for (int bz = 0; bz < Lines - 1; bz++)
            {
                float x0 = LineX(bx) + RoadHalf(bx) + 4, x1 = LineX(bx + 1) - RoadHalf(bx + 1) - 4;
                float z0 = LineX(bz) + RoadHalf(bz) + 4, z1 = LineX(bz + 1) - RoadHalf(bz + 1) - 4;
                float cx = (x0 + x1) / 2, cz = (z0 + z1) / 2;
                if (MathF.Abs(cz - RiverZ(cx)) < 95) { RiverBank(x0, x1, z0, z1); continue; }
                if (bx == 0) { Harbor(x0, x1, z0, z1); continue; }
                if ((bx == parkA || bx == parkA + 1) && (bz == parkB || bz == parkB + 1)) { Park(x0, x1, z0, z1, bx == parkA && bz == parkB); continue; }
                if (bx == 17 && bz == 16) { LatticeTower(cx, cz); continue; }
                float pot = Potential(cx, cz);
                if (pot < 70 && Ch(0.05)) { Park(x0, x1, z0, z1, false); continue; }
                Block(x0, x1, z0, z1, pot);
            }

        Bridges();
        Ships();
        StreetLife();
        Forest();
        foreach (var b in Buildings) b.Children = null;
        for (int i = 0; i < Buildings.Count; i++)
            if (Buildings[i].Parent >= 0) (Buildings[Buildings[i].Parent].Children ??= new List<int>()).Add(i);
        BuildGrid();
        Log.Write($"World generated: {Buildings.Count} buildings, {Props.Count} props, {statics.Count} statics");
    }

    static int AddBuilding(Vector3 basePos, float w, float d, float h, Vector3 col, int mat, int roof, float seed = -1, float chunkSize = 15f)
    {
        var b = new Building { Pos = basePos, W = w, D = d, H = h, Col = col, Mat = mat, Roof = roof, Seed = seed >= 0 ? seed : (float)rng.NextDouble() };
        b.NX = Math.Clamp((int)MathF.Round(w / chunkSize), 1, 5);
        b.NZ = Math.Clamp((int)MathF.Round(d / chunkSize), 1, 5);
        b.NY = Math.Clamp((int)MathF.Round(h / 12f), 1, 40);
        b.CW = w / b.NX; b.CD = d / b.NZ; b.CH = h / b.NY;
        b.Total = b.Alive = b.NX * b.NY * b.NZ;
        b.ChunkHp = 70f + MathF.Min(h, 300) * 0.3f;
        b.Hp = new float[b.Total];
        Array.Fill(b.Hp, b.ChunkHp);
        Buildings.Add(b);
        return Buildings.Count - 1;
    }

    static void Block(float x0, float x1, float z0, float z1, float pot)
    {
        float bw = x1 - x0, bd = z1 - z0;
        int nx, nz;
        if (pot > 190) { nx = rng.Next(1, 3); nz = rng.Next(1, 3); }
        else if (pot > 80) { nx = 2; nz = rng.Next(2, 4); }
        else { nx = rng.Next(3, 5); nz = rng.Next(3, 5); }
        if (Ch(0.5)) (nx, nz) = (nz, nx);
        float lw = bw / nx, ld = bd / nz;
        for (int i = 0; i < nx; i++)
            for (int j = 0; j < nz; j++)
            {
                float lx = x0 + (i + 0.5f) * lw, lz = z0 + (j + 0.5f) * ld;
                float localPot = Potential(lx, lz);
                if (nx * nz > 4 && Ch(0.07))
                {
                    for (int t = 0; t < 2; t++) Props.Add(new Prop { Kind = 1, Pos = new Vector3(lx + RR(-6, 6), 0, lz + RR(-6, 6)), R = 3, H = RR(8, 12), Col = new Vector3(0.13f, 0.24f, 0.1f) * RR(0.8f, 1.2f) });
                    continue;
                }
                float m = nx * nz > 6 ? RR(1, 2.5f) : RR(2.5f, 6);
                float w = lw - m * 2, d = ld - m * 2;
                float h = MathF.Max(9, localPot * RR(0.4f, 1.05f));
                if (nx * nz > 6) h = MathF.Min(h, RR(12, 46));
                Lot(new Vector3(lx, 0, lz), w, d, h);
            }
    }

    static void Lot(Vector3 c, float w, float d, float h)
    {
        if (h > 85)
        {
            // podium + tower (+ setback crown)
            bool glass = Ch(0.75);
            int style = glass ? (Ch(0.7) ? 1 : 4) : rng.Next(0, 4);
            var col = glass ? GlassFrame[rng.Next(GlassFrame.Length)] * RR(0.9f, 1.1f) : Concrete[rng.Next(Concrete.Length)] * RR(0.9f, 1.1f);
            float podH = RR(10, 22);
            int pod = AddBuilding(c, w, d, podH, Concrete[rng.Next(Concrete.Length)] * 0.9f, Shaders.Building, 2, SeedFor(Ch(0.5) ? 4 : 0));
            float tw = w * RR(0.58f, 0.82f), td = d * RR(0.58f, 0.82f);
            if (h > 220) { float sq = MathF.Min(tw, td); tw = td = sq * RR(0.95f, 1.1f); }
            float towerH = h - podH;
            float crownH = h > 160 && Ch(0.65) ? towerH * RR(0.14f, 0.24f) : 0;
            int roof = h > 300 ? (Ch(0.5) ? 4 : 7) : Ch(0.3) ? 6 : Ch(0.5) ? 1 : 7;
            float seed = SeedFor(style);
            int tower = AddBuilding(c + Vector3.UnitY * podH, tw, td, towerH - crownH, col, Shaders.Building, crownH > 0 ? 2 : roof, seed);
            Buildings[tower].Parent = pod;
            Buildings[tower].ChunkHp *= 1.2f; Array.Fill(Buildings[tower].Hp, Buildings[tower].ChunkHp);
            if (crownH > 0)
            {
                float k = RR(0.62f, 0.8f);
                int crown = AddBuilding(c + Vector3.UnitY * (h - crownH), tw * k, td * k, crownH, col * 0.95f, Shaders.Building, roof, seed);
                Buildings[crown].Parent = tower;
            }
        }
        else
        {
            int style = h > 40 ? rng.Next(0, 5) : (Ch(0.5) ? 0 : 2);
            var col = Concrete[rng.Next(Concrete.Length)] * RR(0.85f, 1.12f);
            int roof = h > 40 ? (Ch(0.6) ? 2 : Ch(0.3) ? 3 : 1) : (Ch(0.05) ? 8 : Ch(0.12) ? 3 : Ch(0.7) ? 2 : 0);
            AddBuilding(c, w, d, h, col, Shaders.Building, roof, SeedFor(style));
        }
    }

    static void Park(float x0, float x1, float z0, float z1, bool pond)
    {
        float cx = (x0 + x1) / 2, cz = (z0 + z1) / 2, w = x1 - x0 + 8, d = z1 - z0 + 8;
        statics.Add((new Vector3(cx, 0.15f, cz), new Vector3(w, 0.3f, d), new Vector3(0.15f, 0.24f, 0.09f), Shaders.Foliage));
        if (pond) statics.Add((new Vector3(x1 + 6, 0.22f, z1 + 6), new Vector3(70, 0.3f, 50), new Vector3(0.6f), Shaders.Glass));
        int n = (int)(w * d / 260);
        for (int i = 0; i < n; i++)
        {
            var p = new Vector3(RR(x0, x1), 0, RR(z0, z1));
            Props.Add(new Prop { Kind = 1, Pos = p, R = RR(3, 4.5f), H = RR(9, 16), Col = new Vector3(0.12f, 0.22f, 0.09f) * RR(0.75f, 1.25f) });
        }
    }

    static void RiverBank(float x0, float x1, float z0, float z1)
    {
        // promenade trees along the embankment, low buildings away from the water
        for (float x = x0; x < x1; x += 14)
            foreach (float z in new[] { z0 + 4, z1 - 4 })
                if (MathF.Abs(z - RiverZ(x)) > 60) Props.Add(new Prop { Kind = 1, Pos = new Vector3(x + RR(-2, 2), 0, z), R = 3, H = RR(8, 11), Col = new Vector3(0.14f, 0.25f, 0.1f) });
        for (int i = 0; i < 3; i++)
        {
            float x = RR(x0 + 10, x1 - 10), z = RR(z0 + 10, z1 - 10);
            if (MathF.Abs(z - RiverZ(x)) > 75) AddBuilding(new Vector3(x, 0, z), RR(14, 22), RR(14, 22), RR(10, 24), Concrete[rng.Next(Concrete.Length)], Shaders.Building, 2, SeedFor(0));
        }
    }

    static void Bridges()
    {
        for (int k = 1; k < Lines - 1; k++)
        {
            if (k % 3 != 0 && k % 2 != 0) continue;
            float x = LineX(k), z = RiverZ(x), hw = RoadHalf(k) + 3;
            int p1 = AddBuilding(new Vector3(x, -14, z - 26), 8, 8, 13.5f, new Vector3(0.4f), Shaders.Concrete, 0);
            int p2 = AddBuilding(new Vector3(x, -14, z + 26), 8, 8, 13.5f, new Vector3(0.4f), Shaders.Concrete, 0);
            int deck = AddBuilding(new Vector3(x, -0.5f, z), hw * 2, 120, 2.6f, new Vector3(0.36f, 0.36f, 0.38f), Shaders.Concrete, 0, -1, 20);
            Buildings[deck].Parent = p1;
            statics.Add((new Vector3(x - hw, 1.4f, z), new Vector3(0.6f, 1.2f, 120), new Vector3(0.7f, 0.2f, 0.15f), Shaders.Metal));
            statics.Add((new Vector3(x + hw, 1.4f, z), new Vector3(0.6f, 1.2f, 120), new Vector3(0.7f, 0.2f, 0.15f), Shaders.Metal));
        }
    }

    static void LatticeTower(float cx, float cz)
    {
        statics.Add((new Vector3(cx, 0.2f, cz), new Vector3(96, 0.4f, 96), new Vector3(0.3f, 0.29f, 0.28f), Shaders.Concrete));
        int t = AddBuilding(new Vector3(cx, 0, cz), 34, 34, 330, new Vector3(0.9f, 0.32f, 0.12f), Shaders.Metal, 9, -1, 34);
        var b = Buildings[t];
        b.Landmark = true; b.ChunkHp = 260; Array.Fill(b.Hp, 260f);
        Landmark = new Vector3(cx, 0, cz);
        for (int i = 0; i < 4; i++)
        {
            float a = i * MathF.PI / 2 + MathF.PI / 4;
            Props.Add(new Prop { Kind = 1, Pos = new Vector3(cx + MathF.Cos(a) * 44, 0, cz + MathF.Sin(a) * 44), R = 4, H = 12, Col = new Vector3(0.14f, 0.24f, 0.1f) });
        }
    }

    static void Harbor(float x0, float x1, float z0, float z1)
    {
        float cx = (x0 + x1) / 2, cz = (z0 + z1) / 2;
        AddBuilding(new Vector3(cx + 18, 0, cz + RR(-15, 15)), RR(36, 50), RR(26, 40), RR(12, 20), new Vector3(0.32f, 0.38f, 0.42f) * RR(0.8f, 1.2f), Shaders.Metal, 2, -1, 18);
        for (int i = 0; i < 12; i++)
        {
            var p = new Vector3(x0 - RR(10, 40), 0, RR(z0, z1));
            if (Height(p.X, p.Z) < -1) continue;
            Vector3[] cc = { new(0.62f, 0.16f, 0.1f), new(0.1f, 0.3f, 0.52f), new(0.15f, 0.42f, 0.2f), new(0.72f, 0.52f, 0.1f), new(0.85f, 0.85f, 0.82f) };
            int stack = rng.Next(1, 4);
            var col = cc[rng.Next(cc.Length)];
            for (int s = 0; s < stack; s++)
                Props.Add(new Prop { Kind = 3, Pos = p + Vector3.UnitY * (s * 2.8f + Height(p.X, p.Z)), Yaw = MathF.PI / 2, R = 7, H = 2.8f, Col = s == 0 ? col : cc[rng.Next(cc.Length)] });
        }
        if (Ch(0.6))
        {
            // fuel depot: tanks that go up in a chain reaction
            for (int i = 0; i < 4; i++)
                for (int j = 0; j < 2; j++)
                {
                    var p = new Vector3(cx - 28 + j * 21, 0, cz - 36 + i * 22);
                    if (Height(p.X, p.Z) < -1) continue;
                    p.Y = Height(p.X, p.Z);
                    Props.Add(new Prop { Kind = 6, Pos = p, R = 8.5f, H = RR(10, 14), Col = new Vector3(0.82f, 0.82f, 0.78f) });
                }
        }
        if (Ch(0.75))
        {
            int cr = AddBuilding(new Vector3(-1530, 0, RR(z0, z1)), 8, 8, 72, new Vector3(0.85f, 0.45f, 0.08f), Shaders.Metal, 5, -1, 8);
            Buildings[cr].ChunkHp = 55; Array.Fill(Buildings[cr].Hp, 55f);
        }
    }

    static void Ships()
    {
        for (int i = 0; i < 5; i++)
        {
            float z = -1100 + i * 520 + RR(-60, 60);
            if (MathF.Abs(z - RiverZ(-1600)) < 140) continue;
            statics.Add((new Vector3(-1610, -0.5f, z), new Vector3(110, 3, 22), new Vector3(0.33f, 0.3f, 0.26f), Shaders.Concrete));
            for (int k = 0; k < 5; k++) statics.Add((new Vector3(-1565 - k * 22, -10, z + 9), new Vector3(2.5f, 18, 2.5f), new Vector3(0.25f, 0.22f, 0.2f), 0));
            if (i % 2 == 0)
            {
                float sz = z + 40;
                int hull = AddBuilding(new Vector3(-1640, -9, sz), 130, 22, 18, new Vector3(0.3f, 0.12f, 0.1f), Shaders.Metal, 0, -1, 20);
                int cab = AddBuilding(new Vector3(-1690, 9, sz), 22, 18, 22, new Vector3(0.85f, 0.83f, 0.78f), Shaders.Building, 1, SeedFor(0));
                Buildings[cab].Parent = hull;
                for (int c = 0; c < 5; c++)
                    statics.Add((new Vector3(-1648 + c * 15, 12, sz), new Vector3(13, 6, 18), Concrete[rng.Next(8)] * 0.9f, 0));
            }
        }
    }

    static void StreetLife()
    {
        Vector3 CarCol()
        {
            Vector3[] c = { new(0.6f, 0.05f, 0.05f), new(0.08f, 0.12f, 0.35f), new(0.78f, 0.78f, 0.78f), new(0.05f, 0.05f, 0.06f), new(0.85f, 0.7f, 0.1f), new(0.3f, 0.32f, 0.33f), new(0.9f, 0.9f, 0.88f) };
            return c[rng.Next(c.Length)];
        }
        for (int k = 0; k < Lines; k++)
        {
            float line = LineX(k), hw = RoadHalf(k);
            bool avenue = k % 3 == 0;
            for (float t = -CityHalf + 10; t < CityHalf - 10; t += avenue ? 22 : 48)
            {
                float rem = MathF.Abs(MathF.IEEERemainder(t + CityHalf, Pitch));
                if (rem < 20) continue;
                foreach (float sd in new[] { -1f, 1f })
                {
                    float off = sd * (hw + 2.2f);
                    if (avenue)
                    {
                        AddProp(new Prop { Kind = 1, Pos = new Vector3(line + off, 0, t), R = 2.6f, H = RR(8, 11), Col = new Vector3(0.14f, 0.26f, 0.1f) * RR(0.8f, 1.2f) });
                        AddProp(new Prop { Kind = 1, Pos = new Vector3(t, 0, line + off), R = 2.6f, H = RR(8, 11), Col = new Vector3(0.14f, 0.26f, 0.1f) * RR(0.8f, 1.2f) });
                    }
                    else if (((int)(t / 48) + (sd > 0 ? 1 : 0)) % 2 == 0)
                    {
                        AddProp(new Prop { Kind = 2, Pos = new Vector3(line + off, 0, t), R = 1, H = 9, Col = new Vector3(0.2f) });
                        AddProp(new Prop { Kind = 2, Pos = new Vector3(t, 0, line + off), R = 1, H = 9, Col = new Vector3(0.2f) });
                    }
                }
            }
            int cars = avenue ? 60 : 34;
            for (int c = 0; c < cars; c++)
            {
                float t = RR(-CityHalf + 10, CityHalf - 10);
                if (MathF.Abs(MathF.IEEERemainder(t + CityHalf, Pitch)) < 20) continue;
                float lane = (Ch(0.5) ? -1 : 1) * RR(2.5f, hw - 2);
                bool bus = Ch(0.06);
                var pr = new Prop { Kind = bus ? 5 : 0, R = bus ? 6 : 3, H = bus ? 3.5f : 2.6f, Col = bus ? new Vector3(0.15f, 0.45f, 0.3f) : CarCol() };
                if (Ch(0.5)) { pr.Pos = new Vector3(line + lane, 0, t); pr.Yaw = lane > 0 ? 0 : MathF.PI; }
                else { pr.Pos = new Vector3(t, 0, line + lane); pr.Yaw = lane > 0 ? MathF.PI / 2 : -MathF.PI / 2; }
                AddProp(pr);
            }
        }
    }

    static void AddProp(Prop p)
    {
        if (MathF.Abs(p.Pos.Z - RiverZ(p.Pos.X)) < 48 && Height(p.Pos.X, p.Pos.Z) < -0.5f) return;
        if (Height(p.Pos.X, p.Pos.Z) < -1) return;
        Props.Add(p);
    }

    static void Forest()
    {
        for (int i = 0; i < 2200; i++)
        {
            float x = RR(-MapHalf, MapHalf), z = RR(-MapHalf, MapHalf);
            if (MathF.Max(x, MathF.Abs(z)) < 1560 || x < -1500) continue;
            float h = Height(x, z);
            if (Normal(x, z).Y < 0.8f) continue;
            float s = RR(0.9f, 1.8f);
            Props.Add(new Prop { Kind = 4, Pos = new Vector3(x, h, z), R = 4 * s, H = 18 * s, Col = new Vector3(0.1f, 0.18f, 0.09f) * RR(0.8f, 1.2f) });
        }
    }

    static void BuildGrid()
    {
        gridB = new List<int>[GridN * GridN];
        gridP = new List<int>[GridN * GridN];
        for (int i = 0; i < gridB.Length; i++) { gridB[i] = new List<int>(); gridP[i] = new List<int>(); }
        for (int i = 0; i < Buildings.Count; i++)
        {
            var b = Buildings[i];
            var mn = b.Min; var mx = b.Max;
            for (int gx = GX(mn.X); gx <= GX(mx.X); gx++)
                for (int gz = GX(mn.Z); gz <= GX(mx.Z); gz++)
                    gridB[gz * GridN + gx].Add(i);
        }
        for (int i = 0; i < Props.Count; i++)
            gridP[GX(Props[i].Pos.Z) * GridN + GX(Props[i].Pos.X)].Add(i);
        stampB = new int[Buildings.Count];
    }

    static int GX(float v) => Math.Clamp((int)((v - GridOrigin) / Cell), 0, GridN - 1);

    // ---------------- damage ----------------
    /// <summary>Damages everything in a sphere. Returns the number of chunks/props destroyed.</summary>
    public static int Damage(Vector3 c, float r, float dmg, DmgSrc src)
    {
        int destroyed = 0;
        stampCounter++;
        int x0 = GX(c.X - r), x1 = GX(c.X + r), z0 = GX(c.Z - r), z1 = GX(c.Z + r);
        for (int gz = z0; gz <= z1; gz++)
            for (int gx = x0; gx <= x1; gx++)
            {
                foreach (int bi in gridB[gz * GridN + gx])
                {
                    if (stampB[bi] == stampCounter) continue;
                    stampB[bi] = stampCounter;
                    var b = Buildings[bi];
                    if (b.Gone || b.Collapsing) continue;
                    destroyed += DamageBuilding(bi, b, c, r, dmg, src);
                }
                foreach (int pi in gridP[gz * GridN + gx])
                {
                    var p = Props[pi];
                    if (!p.Alive) continue;
                    var pc = p.Pos + Vector3.UnitY * p.H * 0.5f;
                    if (Vector3.Distance(pc, c) < r + p.R) { DestroyProp(p, c); destroyed++; }
                }
            }
        return destroyed;
    }

    static float BoxDist(Vector3 p, Vector3 center, Vector3 half)
    {
        var d = Vector3.Abs(p - center) - half;
        return Vector3.Max(d, Vector3.Zero).Length();
    }

    static int DamageBuilding(int bi, Building b, Vector3 c, float r, float dmg, DmgSrc src)
    {
        if (BoxDist(c, (b.Min + b.Max) * 0.5f, (b.Max - b.Min) * 0.5f) > r) return 0;
        int destroyed = 0;
        var half = new Vector3(b.CW, b.CH, b.CD) * 0.5f;
        int iy0 = Math.Clamp((int)((c.Y - r - b.Pos.Y) / b.CH), 0, b.NY - 1);
        int iy1 = Math.Clamp((int)((c.Y + r - b.Pos.Y) / b.CH), 0, b.NY - 1);
        float mul = src == DmgSrc.Breath ? 1.1f : src == DmgSrc.Body ? 0.8f : 1f;
        for (int iy = iy0; iy <= iy1; iy++)
            for (int iz = 0; iz < b.NZ; iz++)
                for (int ix = 0; ix < b.NX; ix++)
                {
                    int k = b.Idx(ix, iy, iz);
                    if (b.Hp[k] <= 0) continue;
                    var cc = b.ChunkCenter(ix, iy, iz);
                    float d = BoxDist(c, cc, half);
                    if (d > r) continue;
                    b.Hp[k] -= dmg * mul * (1 - 0.5f * d / r);
                    b.Intact = false;
                    if (b.Hp[k] <= 0)
                    {
                        b.Hp[k] = 0; b.Alive--; destroyed++;
                        ChunkBreak(b, cc, c);
                    }
                }
        if (destroyed > 0) Structural(bi, b);
        return destroyed;
    }

    static void ChunkBreak(Building b, Vector3 cc, Vector3 from)
    {
        var away = cc - from; away.Y = MathF.Max(away.Y, 0); if (away.LengthSquared() < 0.01f) away = MX.RUnit();
        away = Vector3.Normalize(away);
        var chunk = new Vector3(b.CW, b.CH, b.CD);
        int n = Effects.Quality == 0 ? 2 : 4;
        for (int i = 0; i < n; i++)
            Debris.Spawn(cc + MX.RUnit() * b.CW * 0.25f, away * MX.R(8, 24) + MX.RUnit() * 7 + Vector3.UnitY * MX.R(2, 12), chunk * MX.R(0.2f, 0.42f), b.Col * 0.55f, Shaders.Rubble, b.Seed);
        Effects.Dust(cc, MathF.Max(b.CW, b.CH) * 0.75f, 4);
        Effects.Glass(cc, away, MathF.Max(b.CW, b.CH));
        if (MX.Chance(0.3f)) Effects.Sparks(cc, 8, 28, new Color(255, 220, 160, 255));
        if (MX.Chance(0.14f)) Effects.AddFire(cc, MX.R(4, 9), MX.R(12, 28));
        Score(cc, 25 + (int)(MathF.Min(b.Pos.Y + b.H, 300) / 4), null, false);
        Sfx.Play(Snd.Crumble, 0.45f, MX.R(0.8f, 1.2f), cc, 0.12f);
    }

    static void Structural(int bi, Building b)
    {
        for (int iz = 0; iz < b.NZ; iz++)
            for (int ix = 0; ix < b.NX; ix++)
            {
                bool broken = false;
                for (int iy = 0; iy < b.NY; iy++)
                {
                    int k = b.Idx(ix, iy, iz);
                    if (b.Hp[k] <= 0) { broken = true; continue; }
                    if (!broken) continue;
                    b.Hp[k] = 0; b.Alive--;
                    var cc = b.ChunkCenter(ix, iy, iz);
                    var outward = Vector3.Normalize(MX.Flat(cc - b.Pos) + MX.RUnit() * 0.5f + new Vector3(0.01f, 0, 0));
                    if (Debris.Count < 800)
                        Debris.Spawn(cc, outward * MX.R(2, 7) + Vector3.UnitY * MX.R(-2, 3), new Vector3(b.CW, b.CH, b.CD) * 0.96f, b.Col, b.Mat, b.Seed, true, 20);
                    else Effects.Dust(cc, b.CW, 4);
                    Score(cc, 25 + (int)(MathF.Min(b.Pos.Y + b.H, 300) / 4), null, false);
                }
            }
        if (b.Children != null && b.Alive < b.Total * 0.85f)
            foreach (int c in b.Children) if (!Buildings[c].Collapsing && !Buildings[c].Gone) StartCollapse(c, Buildings[c]);
        if (b.Alive <= b.Total * 0.42f) StartCollapse(bi, b);
    }

    static void StartCollapse(int bi, Building b)
    {
        if (b.Collapsing) return;
        b.Collapsing = true; b.SinkV = 2f;
        float top = b.Pos.Y + b.H;
        int pts = (int)Math.Clamp(b.W * b.D * b.H / 120f, 400, 16000);
        string label = b.Landmark ? "LANDMARK TOPPLED" : b.Mat == Shaders.Metal && b.Pos.Y < -1 ? "SHIP SUNK" : b.Mat == Shaders.Concrete ? "BRIDGE DESTROYED" : top > 250 ? "SUPERTALL TOPPLED" : top > 100 ? "SKYSCRAPER TOPPLED" : "BUILDING DESTROYED";
        if (b.Landmark) pts = 25000;
        Score(b.Pos + Vector3.UnitY * b.H * 0.5f, pts, label, true);
        Sfx.Play(Snd.Crumble, 1f, top > 150 ? 0.55f : 0.75f, b.Pos, 0.05f);
        Effects.CollapseCloud(b.Pos with { Y = MathF.Max(b.Pos.Y, Height(b.Pos.X, b.Pos.Z)) }, MathF.Max(b.W, b.D), b.H);
        if (b.Children != null) foreach (int c in b.Children) if (!Buildings[c].Collapsing) StartCollapse(c, Buildings[c]);
    }

    static void DestroyProp(Prop p, Vector3 from)
    {
        p.Alive = false;
        switch (p.Kind)
        {
            case 0:
            case 5:
                if (MX.Chance(0.5f)) { Effects.Explosion(p.Pos + Vector3.UnitY * 2, 4, MX.Chance(0.4f)); Sfx.Play(Snd.Explosion, 0.5f, MX.R(1.2f, 1.5f), p.Pos, 0.08f); }
                Debris.Spawn(p.Pos + Vector3.UnitY * 2, Vector3.Normalize(MX.Flat(p.Pos - from) + Vector3.UnitY) * MX.R(10, 25), p.Kind == 5 ? new Vector3(2.6f, 3, 11) : new Vector3(1.9f, 1.4f, 4.5f), p.Col, Shaders.Metal, 0);
                Score(p.Pos, p.Kind == 5 ? 60 : 25, null, false);
                break;
            case 1:
            case 4:
                Effects.Dust(p.Pos + Vector3.UnitY * p.H * 0.6f, p.R * 1.5f, 3, new Color(50, 80, 35, 200));
                Debris.Spawn(p.Pos + Vector3.UnitY * p.H * 0.5f, MX.RUnit() * 6 + Vector3.UnitY * 6, new Vector3(1.2f, p.H * 0.8f, 1.2f), new Vector3(0.25f, 0.18f, 0.12f), Shaders.Plain, 0);
                Score(p.Pos, 5, null, false);
                break;
            case 2:
                Effects.Sparks(p.Pos + Vector3.UnitY * p.H, 8, 15, new Color(255, 240, 180, 255));
                Score(p.Pos, 3, null, false);
                break;
            case 3:
                Debris.Spawn(p.Pos + Vector3.UnitY * 1.5f, MX.RUnit() * 14 + Vector3.UnitY * 10, new Vector3(12, 2.6f, 2.6f), p.Col, Shaders.Metal, 0);
                Score(p.Pos, 15, null, false);
                break;
            case 6:
                blasts.Add((p.Pos + Vector3.UnitY * p.H * 0.5f, MX.R(0.08f, 0.3f), ScoreToPlayer));
                break;
        }
    }

    /// <summary>Continuous contact damage from a titan's body. Returns how many solid chunks it is pushing through.</summary>
    public static int BodyContact(Vector3 feet, float radius, float height, float dps, float dt)
    {
        int touching = 0;
        stampCounter++;
        int x0 = GX(feet.X - radius), x1 = GX(feet.X + radius), z0 = GX(feet.Z - radius), z1 = GX(feet.Z + radius);
        for (int gz = z0; gz <= z1; gz++)
            for (int gx = x0; gx <= x1; gx++)
            {
                foreach (int bi in gridB[gz * GridN + gx])
                {
                    if (stampB[bi] == stampCounter) continue;
                    stampB[bi] = stampCounter;
                    var b = Buildings[bi];
                    if (b.Gone || b.Collapsing) continue;
                    var mn = b.Min; var mx = b.Max;
                    float cx = MX.Clamp(feet.X, mn.X, mx.X), cz = MX.Clamp(feet.Z, mn.Z, mx.Z);
                    float dx = feet.X - cx, dz = feet.Z - cz;
                    if (dx * dx + dz * dz > radius * radius) continue;
                    if (feet.Y > mx.Y || feet.Y + height < mn.Y) continue;
                    int iy0 = Math.Clamp((int)((feet.Y - b.Pos.Y) / b.CH), 0, b.NY - 1);
                    int iy1 = Math.Clamp((int)((feet.Y + height * 0.7f - b.Pos.Y) / b.CH), 0, b.NY - 1);
                    bool any = false;
                    for (int iy = iy0; iy <= iy1 && !any; iy++)
                        for (int iz = 0; iz < b.NZ && !any; iz++)
                            for (int ix = 0; ix < b.NX && !any; ix++)
                                if (b.Hp[b.Idx(ix, iy, iz)] > 0)
                                {
                                    var cc = b.ChunkCenter(ix, iy, iz);
                                    if (MathF.Abs(cc.X - feet.X) < radius + b.CW / 2 && MathF.Abs(cc.Z - feet.Z) < radius + b.CD / 2) any = true;
                                }
                    if (any)
                    {
                        touching++;
                        DamageBuilding(bi, b, new Vector3(feet.X, MathF.Max(feet.Y, b.Pos.Y) + height * 0.35f, feet.Z), radius * 1.1f, dps * dt, DmgSrc.Body);
                    }
                }
                foreach (int pi in gridP[gz * GridN + gx])
                {
                    var p = Props[pi];
                    if (!p.Alive) continue;
                    if (MX.FlatDist(p.Pos, feet) < radius * 0.8f + p.R && p.Pos.Y < feet.Y + height) DestroyProp(p, feet);
                }
            }
        return touching;
    }

    // ---------------- queries ----------------
    public static float Raycast(Vector3 o, Vector3 d, float maxDist, out bool hit)
    {
        hit = false;
        float step = 3f;
        for (float t = 0; t < maxDist; t += step)
        {
            var p = o + d * t;
            if (p.Y < Height(p.X, p.Z) || p.Y < WaterLevel - 2) { hit = true; return t; }
            if (MathF.Abs(p.X) > CityHalf + 250 || MathF.Abs(p.Z) > CityHalf + 250 || p.Y > 520) continue;
            var cell = gridB[GX(p.Z) * GridN + GX(p.X)];
            foreach (int bi in cell)
            {
                var b = Buildings[bi];
                if (b.Gone || b.Collapsing) continue;
                var mn = b.Min; var mx = b.Max;
                if (p.X < mn.X || p.X > mx.X || p.Z < mn.Z || p.Z > mx.Z || p.Y < mn.Y || p.Y > mx.Y) continue;
                if (b.Intact) { hit = true; return t; }
                int ix = Math.Clamp((int)((p.X - mn.X) / b.CW), 0, b.NX - 1);
                int iy = Math.Clamp((int)((p.Y - mn.Y) / b.CH), 0, b.NY - 1);
                int iz = Math.Clamp((int)((p.Z - mn.Z) / b.CD), 0, b.NZ - 1);
                if (b.Hp[b.Idx(ix, iy, iz)] > 0) { hit = true; return t; }
            }
        }
        return maxDist;
    }

    public static void ClearAround(Vector3 c, float r)
    {
        foreach (var b in Buildings) if (MX.FlatDist(b.Pos, c) < r + MathF.Max(b.W, b.D) * 0.5f) b.Gone = true;
        foreach (var p in Props) if (MX.FlatDist(p.Pos, c) < r * 0.5f) p.Alive = false;
    }

    public static void AddScorch(Vector3 p, float size, float strength = 1f)
    {
        if (scorches.Count > 260) scorches.RemoveAt(0);
        scorches.Add((p with { Y = Height(p.X, p.Z) + 0.35f }, size, 60f * strength));
    }

    // ---------------- update & draw ----------------
    static readonly List<(Vector3 pos, float t, bool score)> blasts = new();

    public static void Update(float dt, float time)
    {
        // fuel tank chain reactions
        for (int i = blasts.Count - 1; i >= 0; i--)
        {
            var bl = blasts[i]; bl.t -= dt; blasts[i] = bl;
            if (bl.t > 0) continue;
            blasts.RemoveAt(i);
            Effects.Explosion(bl.pos, 20);
            Effects.AddFire(bl.pos with { Y = Height(bl.pos.X, bl.pos.Z) }, 12, 14);
            Effects.AddFlash(bl.pos, 220, new Vector3(3f, 1.6f, 0.5f), 0.6f);
            Effects.AddRing(bl.pos with { Y = Height(bl.pos.X, bl.pos.Z) + 1 }, 70, 0.7f, new Vector3(1f, 0.55f, 0.2f));
            Debris.Spawn(bl.pos + Vector3.UnitY * 6, MX.RUnit() * 20 + Vector3.UnitY * 50, new Vector3(6, 2, 6), new Vector3(0.5f, 0.5f, 0.48f), Shaders.Metal, 0);
            Sfx.Play(Snd.BigExplosion, 0.9f, MX.R(0.8f, 1.05f), bl.pos, 0.05f);
            CameraRig.ShakeAt(bl.pos, 0.7f);
            bool prev = ScoreToPlayer; ScoreToPlayer = bl.score;
            Score(bl.pos, 600, "FUEL TANK DETONATED", true);
            Damage(bl.pos, 40, 500, DmgSrc.Explosion);
            ScoreToPlayer = prev;
        }

        foreach (var b in Buildings)
        {
            if (!b.Collapsing || b.Gone) continue;
            b.SinkV = MathF.Min(b.SinkV + dt * 9f, 38f);
            b.SinkY += b.SinkV * dt;
            float topNow = b.Pos.Y + b.H - b.SinkY;
            if (MX.Chance(dt * 22))
            {
                var e = new Vector3(b.Pos.X + MX.R(-b.W / 2, b.W / 2), MathF.Max(b.Pos.Y, Height(b.Pos.X, b.Pos.Z)) + 2, b.Pos.Z + MX.R(-b.D / 2, b.D / 2));
                Effects.Dust(e, MathF.Max(b.W, b.D) * 0.55f, 2);
            }
            if (MX.Chance(dt * 4)) Effects.Dust(new Vector3(b.Pos.X, topNow, b.Pos.Z), MathF.Max(b.W, b.D) * 0.4f, 1);
            if (MX.Chance(dt * 7) && Debris.Count < 700)
            {
                var top = new Vector3(b.Pos.X + MX.R(-b.W / 2, b.W / 2), MathF.Max(b.Pos.Y + 2, topNow), b.Pos.Z + MX.R(-b.D / 2, b.D / 2));
                Debris.Spawn(top, MX.RUnit() * 12 + Vector3.UnitY * 6, new Vector3(b.CW, b.CH, b.CD) * MX.R(0.25f, 0.5f), b.Col, b.Mat, b.Seed);
            }
            if (b.SinkY >= b.H)
            {
                b.Gone = true;
                float gy = MathF.Max(b.Pos.Y, Height(b.Pos.X, b.Pos.Z));
                Effects.Dust(new Vector3(b.Pos.X, gy + 3, b.Pos.Z), MathF.Max(b.W, b.D) * 0.9f, 10);
                if (b.Pos.Y < 1)
                {
                    int n = 3 + (int)(b.W * b.D / 500);
                    for (int i = 0; i < n && rubble.Count < 2500; i++)
                    {
                        var s = new Vector3(MX.R(0.3f, 0.6f) * b.W, MX.R(2, 3 + MathF.Min(b.H, 200) * 0.05f), MX.R(0.3f, 0.6f) * b.D);
                        rubble.Add((new Vector3(b.Pos.X + MX.R(-b.W / 3, b.W / 3), gy + s.Y * 0.3f, b.Pos.Z + MX.R(-b.D / 3, b.D / 3)), s, b.Col * 0.55f));
                    }
                }
            }
        }
        for (int i = scorches.Count - 1; i >= 0; i--)
        {
            var s = scorches[i];
            s.life -= dt; scorches[i] = s;
            if (s.life <= 0) scorches.RemoveAt(i);
        }
    }

    public static void Submit(Vector3 cam, Vector3 camFwd, float time)
    {
        if (Renderer.LowQ && terrainLo >= 0) Renderer.Add(terrainLo, Matrix4x4.Identity, Vector3.One, Shaders.Ground);
        else Renderer.Add(MeshKind.Terrain, Matrix4x4.Identity, Vector3.One, Shaders.Ground);
        var oceanM = MX.Box(new Vector3(cam.X, WaterLevel, cam.Z), new Vector3(12000, 1, 12000));
        if (Renderer.LowQ) Renderer.Add(Renderer.OceanLo, oceanM, new Vector3(1), Shaders.Water);
        else Renderer.Add(MeshKind.Ocean, oceanM, new Vector3(1), Shaders.Water);

        foreach (var s in statics)
            if (Vector3.DistanceSquared(s.pos, cam) < 3200f * 3200f * Renderer.EffDist * Renderer.EffDist && View.Visible(s.pos, s.size.Length() * 0.5f)) Renderer.Box(s.pos, s.size, s.col, s.type);
        foreach (var r in rubble) if (View.Visible(r.pos, r.size.X + r.size.Z)) Renderer.Box(r.pos, r.size, r.col, Shaders.Rubble);

        float blink = MathF.Sin(time * 3f) > 0.3f ? 3f : 0.2f;
        foreach (var b in Buildings)
        {
            if (b.Gone) continue;
            var center = b.Pos + new Vector3(0, b.H * 0.5f, 0);
            var to = center - cam;
            float dist = to.Length();
            if (dist > 5200 * Renderer.EffDist) continue;
            float rad = MathF.Max(b.H, MathF.Max(b.W, b.D)) * 0.6f;
            if (!View.Visible(center, MathF.Sqrt(b.W * b.W + b.H * b.H + b.D * b.D) * 0.5f + (b.Roof == 4 || b.Roof == 9 ? b.H * 0.3f : 0))) continue;

            if (b.Intact && !b.Collapsing)
            {
                if (b.Roof == 9) { LatticeTowerDraw(b, time, blink); continue; }
                Renderer.Box(center, new Vector3(b.W, b.H, b.D), b.Col, b.Mat, 0, b.Seed);
                var top = b.Pos + Vector3.UnitY * b.H;
                if (b.Mat == Shaders.Building && dist < (Renderer.LowQ ? 450 : 2600))
                    Renderer.Box(top + Vector3.UnitY * 0.6f, new Vector3(b.W + 0.6f, 1.2f, b.D + 0.6f), b.Col * 0.55f, Shaders.Concrete);
                if (dist < (Renderer.LowQ ? 700 : 3000)) Roof(b, top, dist, time, blink);
            }
            else
            {
                var size = new Vector3(b.CW, b.CH, b.CD);
                float jx = b.Collapsing ? MathF.Sin(time * 40 + b.Seed * 10) * 0.6f : 0;
                float lean = b.Collapsing ? MathF.Min(b.SinkY / MathF.Max(b.H, 1), 0.3f) * (b.Seed > 0.5f ? 1 : -1) : 0;
                float gy = Height(b.Pos.X, b.Pos.Z);
                for (int iy = 0; iy < b.NY; iy++)
                {
                    if (b.Pos.Y + (iy + 1) * b.CH - b.SinkY < gy - 2) continue;
                    for (int iz = 0; iz < b.NZ; iz++)
                        for (int ix = 0; ix < b.NX; ix++)
                        {
                            int k = b.Idx(ix, iy, iz);
                            if (b.Hp[k] <= 0) continue;
                            var cc = b.ChunkCenter(ix, iy, iz);
                            cc.X += jx + lean * (iy + 0.5f) * b.CH * 0.15f;
                            float dmg = b.Hp[k] / b.ChunkHp;
                            Renderer.Box(cc, size * (0.97f + 0.03f * dmg), b.Col * (0.6f + 0.4f * dmg), b.Mat, 0, b.Seed);
                        }
                }
            }
        }

        foreach (var p in Props)
        {
            if (!p.Alive) continue;
            var to = p.Pos - cam;
            float d2 = to.LengthSquared();
            float maxD = (p.Kind == 4 ? 4200 : p.Kind == 1 ? 1300 : p.Kind == 2 ? 700 : 1000) * Renderer.EffDist;
            if (Renderer.LowQ && (p.Kind == 2 || p.Kind == 4 && d2 > 900f * 900f || p.Kind == 1 && d2 > 450f * 450f)) continue;
            if (d2 > maxD * maxD) continue;
            if (!View.Visible(p.Pos + Vector3.UnitY * p.H * 0.5f, MathF.Max(p.R, p.H))) continue;
            DrawProp(p, d2);
        }
    }

    static void Roof(Building b, Vector3 top, float dist, float time, float blink)
    {
        float tall = b.Pos.Y + b.H;
        switch (b.Roof)
        {
            case 1:
                Renderer.Limb(MeshKind.Cyl, top, top + Vector3.UnitY * MathF.Min(b.H * 0.18f, 40), 0.7f, new Vector3(0.3f), Shaders.Metal);
                Renderer.Part(MeshKind.Sphere, top + Vector3.UnitY * MathF.Min(b.H * 0.18f, 40), Quaternion.Identity, new Vector3(1.8f), new Vector3(1f, 0.1f, 0.05f), Shaders.Emissive, blink);
                break;
            case 2:
                if (dist > 1500) break;
                for (int i = 0; i < 3; i++)
                {
                    float fx = (MX.Hash(b.Seed * 91, i) - 0.5f) * b.W * 0.6f, fz = (MX.Hash(i, b.Seed * 57) - 0.5f) * b.D * 0.6f;
                    float s = 3 + MX.Hash(b.Seed, i * 3) * 5;
                    Renderer.Box(top + new Vector3(fx, s * 0.4f, fz), new Vector3(s, s * 0.8f, s * 1.2f), new Vector3(0.45f, 0.45f, 0.47f), Shaders.Metal);
                }
                break;
            case 3:
                Renderer.Limb(MeshKind.Cyl, top + new Vector3(-b.W * 0.2f, 3, 0), top + new Vector3(-b.W * 0.2f, 9, 0), 3.2f, new Vector3(0.38f, 0.27f, 0.2f), Shaders.Plain);
                Renderer.Limb(MeshKind.Cone, top + new Vector3(-b.W * 0.2f, 9, 0), top + new Vector3(-b.W * 0.2f, 12, 0), 3.6f, new Vector3(0.3f, 0.22f, 0.16f), Shaders.Plain);
                for (int i = 0; i < 4; i++) Renderer.Limb(MeshKind.Cyl, top + new Vector3(-b.W * 0.2f + (i % 2 * 2 - 1) * 2.4f, 0, (i / 2 * 2 - 1) * 2.4f), top + new Vector3(-b.W * 0.2f + (i % 2 * 2 - 1) * 2.2f, 3.2f, (i / 2 * 2 - 1) * 2.2f), 0.25f, new Vector3(0.2f), Shaders.Metal);
                break;
            case 4:
                Renderer.Limb(MeshKind.Cone, top, top + Vector3.UnitY * MathF.Min(b.H * 0.25f, 90), MathF.Min(b.W, b.D) * 0.32f, b.Col * 0.9f, Shaders.Metal);
                Renderer.Part(MeshKind.Sphere, top + Vector3.UnitY * MathF.Min(b.H * 0.25f, 90), Quaternion.Identity, new Vector3(2.4f), new Vector3(1f, 0.1f, 0.05f), Shaders.Emissive, blink);
                break;
            case 5:
                Renderer.Box(top + new Vector3(-22, -3, 0), new Vector3(70, 3.5f, 3.5f), b.Col, Shaders.Metal);
                Renderer.Box(top + new Vector3(10, -6, 0), new Vector3(8, 7, 7), new Vector3(0.25f), Shaders.Metal);
                Renderer.Box(top + new Vector3(-4, -9, 0), new Vector3(6, 5, 6), new Vector3(0.75f, 0.75f, 0.7f), Shaders.Building, 0, 0.3f);
                Renderer.Limb(MeshKind.Cyl, top + new Vector3(-52, -3, 0), top + new Vector3(-52, -40, 0), 0.25f, new Vector3(0.2f), Shaders.Metal);
                Renderer.Box(top + new Vector3(-52, -42, 0), new Vector3(10, 2.6f, 3), new Vector3(0.1f, 0.3f, 0.55f), Shaders.Metal);
                Renderer.Part(MeshKind.Sphere, top + new Vector3(-56, -1, 0), Quaternion.Identity, new Vector3(1.4f), new Vector3(1f, 0.1f, 0.05f), Shaders.Emissive, blink);
                break;
            case 6:
                {
                    float r = MathF.Min(b.W, b.D) * 0.38f;
                    Renderer.Part(MeshKind.Cyl, top, Quaternion.Identity, new Vector3(r * 2, 0.6f, r * 2), new Vector3(0.22f), Shaders.Concrete);
                    Renderer.AddGlow(MeshKind.Tube, MX.Compose(top + Vector3.UnitY * 0.4f, Quaternion.Identity, new Vector3(r * 1.9f, 0.4f, r * 1.9f)), new Vector3(1f, 0.85f, 0.3f), 1.2f);
                    break;
                }
            case 7:
                {
                    // illuminated crown: stepped tiers with glowing bands
                    float w = b.W, d = b.D;
                    for (int i = 0; i < 3; i++)
                    {
                        float k = 0.85f - i * 0.2f;
                        Renderer.Box(top + Vector3.UnitY * (2.5f + i * 5), new Vector3(w * k, 5, d * k), b.Col * 0.8f, Shaders.Metal);
                        Renderer.Box(top + Vector3.UnitY * (4.9f + i * 5), new Vector3(w * k + 0.4f, 0.5f, d * k + 0.4f), new Vector3(0.75f, 0.9f, 1f), Shaders.Emissive, 2f);
                    }
                    Renderer.Limb(MeshKind.Cyl, top + Vector3.UnitY * 15, top + Vector3.UnitY * 45, 0.6f, new Vector3(0.6f), Shaders.Metal);
                    Renderer.Part(MeshKind.Sphere, top + Vector3.UnitY * 45, Quaternion.Identity, new Vector3(2f), new Vector3(1f, 0.1f, 0.05f), Shaders.Emissive, blink);
                    break;
                }
            case 8:
                if (dist > 1600) break;
                {
                    float hue = MX.Hash(b.Seed * 13, 3);
                    var c = hue < 0.33f ? new Vector3(1f, 0.25f, 0.4f) : hue < 0.66f ? new Vector3(0.3f, 0.8f, 1f) : new Vector3(1f, 0.75f, 0.2f);
                    Renderer.Box(top + new Vector3(0, 3.5f, b.D * 0.3f), new Vector3(b.W * 0.55f, 4.5f, 0.5f), c, Shaders.Emissive, 0.9f + 0.2f * MathF.Sin(time * 2 + b.Seed * 10));
                    Renderer.Limb(MeshKind.Cyl, top + new Vector3(-b.W * 0.3f, 0, b.D * 0.3f), top + new Vector3(-b.W * 0.3f, 2, b.D * 0.3f), 0.3f, new Vector3(0.2f), Shaders.Metal);
                    break;
                }
        }
        if (tall > 160 && b.Roof != 4 && b.Roof != 7 && b.Roof != 1)
            Renderer.Part(MeshKind.Sphere, top + new Vector3(b.W * 0.45f, 1.5f, b.D * 0.45f), Quaternion.Identity, new Vector3(1.4f), new Vector3(1f, 0.1f, 0.05f), Shaders.Emissive, blink);
    }

    static void LatticeTowerDraw(Building b, float time, float blink)
    {
        var c = b.Pos;
        float H = b.H;
        Vector3 Leg(int i, float h)
        {
            float t = h / H;
            float half = MX.Lerp(32f, 3.5f, MathF.Pow(t, 0.7f));
            float sx = (i & 1) == 0 ? -1 : 1, sz = (i & 2) == 0 ? -1 : 1;
            return c + new Vector3(sx * half, h, sz * half);
        }
        var red = new Vector3(0.9f, 0.3f, 0.1f); var white = new Vector3(0.9f, 0.88f, 0.84f);
        int levels = 14;
        for (int l = 0; l < levels; l++)
        {
            float h0 = l * H / levels, h1 = (l + 1) * H / levels;
            var col = l % 2 == 0 ? red : white;
            for (int i = 0; i < 4; i++)
            {
                Renderer.Limb(MeshKind.Cyl, Leg(i, h0), Leg(i, h1), MX.Lerp(1.6f, 0.6f, h0 / H), col, Shaders.Metal);
                int j = i switch { 0 => 1, 1 => 3, 3 => 2, _ => 0 };
                Renderer.Limb(MeshKind.Cyl, Leg(i, h0), Leg(j, h1), 0.35f, col, Shaders.Metal);
                Renderer.Limb(MeshKind.Cyl, Leg(j, h0), Leg(i, h1), 0.35f, col, Shaders.Metal);
                Renderer.Limb(MeshKind.Cyl, Leg(i, h1), Leg(j, h1), 0.4f, col, Shaders.Metal);
            }
            // warm illumination along the legs
            for (int i = 0; i < 4; i++) Renderer.Part(MeshKind.Sphere, Leg(i, h1), Quaternion.Identity, new Vector3(1.3f), new Vector3(1f, 0.6f, 0.25f), Shaders.Emissive, 2.2f);
        }
        foreach (var (h, s) in new[] { (H * 0.38f, 26f), (H * 0.74f, 13f) })
        {
            Renderer.Box(c + Vector3.UnitY * h, new Vector3(s, 9, s), new Vector3(0.75f, 0.76f, 0.78f), Shaders.Building, 0, 0.21f);
            Renderer.Box(c + Vector3.UnitY * (h + 5), new Vector3(s + 1, 1, s + 1), new Vector3(1f, 0.8f, 0.5f), Shaders.Emissive, 1.6f);
        }
        Renderer.Limb(MeshKind.Cyl, c + Vector3.UnitY * H, c + Vector3.UnitY * (H + 45), 0.9f, white, Shaders.Metal);
        Renderer.Part(MeshKind.Sphere, c + Vector3.UnitY * (H + 45), Quaternion.Identity, new Vector3(2.4f), new Vector3(1f, 0.1f, 0.05f), Shaders.Emissive, blink);
        Renderer.AddLight(c + Vector3.UnitY * H * 0.4f, 160, new Vector3(1f, 0.55f, 0.25f) * 0.8f);
    }

    static void DrawProp(Prop p, float d2)
    {
        switch (p.Kind)
        {
            case 0:
                Renderer.Add(d2 < 220 * 220 && !Renderer.LowQ ? Meshes.Car : Meshes.CarLo, MX.BoxYaw(p.Pos, p.Yaw, Vector3.One), p.Col, Shaders.Metal);
                if (d2 < 500 * 500 && !Renderer.LowQ)
                {
                    var f = MX.Fwd(p.Yaw); var r = MX.Right(p.Yaw);
                    Renderer.Box(p.Pos + Vector3.UnitY * 0.8f + f * 2.3f + r * 0.65f, new Vector3(0.35f), new Vector3(1f, 0.95f, 0.85f), Shaders.Emissive, 3f);
                    Renderer.Box(p.Pos + Vector3.UnitY * 0.8f + f * 2.3f - r * 0.65f, new Vector3(0.35f), new Vector3(1f, 0.95f, 0.85f), Shaders.Emissive, 3f);
                    Renderer.Box(p.Pos + Vector3.UnitY * 0.85f - f * 2.3f, new Vector3(1.5f, 0.2f, 0.1f), new Vector3(1f, 0.1f, 0.05f), Shaders.Emissive, 2f);
                }
                break;
            case 5:
                Renderer.BoxYaw(p.Pos + Vector3.UnitY * 1.9f, p.Yaw, new Vector3(2.5f, 3.2f, 11f), p.Col, Shaders.Metal);
                Renderer.BoxYaw(p.Pos + Vector3.UnitY * 2.3f, p.Yaw, new Vector3(2.55f, 1.0f, 10f), new Vector3(0.9f, 0.9f, 0.7f), Shaders.Emissive, 1.2f);
                break;
            case 1:
                Renderer.Add(Renderer.LowQ ? Meshes.TreeVLo : d2 < 260 * 260 ? Meshes.Tree : Meshes.TreeLo, MX.Compose(p.Pos, MX.YawQ(p.Pos.X * 0.37f), new Vector3(p.R / 3.2f, p.H / 11f, p.R / 3.2f)), Tint(p.Col, new Vector3(0.15f, 0.27f, 0.11f)), Shaders.Foliage);
                break;
            case 2:
                Renderer.Limb(MeshKind.Cyl, p.Pos, p.Pos + Vector3.UnitY * p.H, 0.18f, new Vector3(0.18f), Shaders.Metal);
                Renderer.Box(p.Pos + Vector3.UnitY * p.H, new Vector3(0.8f, 0.3f, 0.8f), new Vector3(1f, 0.82f, 0.55f), Shaders.Emissive, 2.8f);
                break;
            case 3:
                Renderer.BoxYaw(p.Pos + Vector3.UnitY * 1.4f, p.Yaw, new Vector3(2.6f, 2.7f, 12f), p.Col, Shaders.Metal);
                break;
            case 6:
                Renderer.Limb(MeshKind.Cyl, p.Pos, p.Pos + Vector3.UnitY * p.H, p.R, p.Col, Shaders.Metal);
                Renderer.Limb(MeshKind.Cyl, p.Pos + Vector3.UnitY * p.H * 0.62f, p.Pos + Vector3.UnitY * p.H * 0.78f, p.R * 1.02f, new Vector3(0.75f, 0.12f, 0.08f), Shaders.Metal);
                Renderer.Part(MeshKind.Sphere, p.Pos + Vector3.UnitY * p.H, Quaternion.Identity, new Vector3(p.R, p.R * 0.25f, p.R), p.Col * 0.95f, Shaders.Metal);
                break;
            case 4:
                Renderer.Add(d2 < 700 * 700 && !Renderer.LowQ ? Meshes.Pine : Meshes.PineLo, MX.Compose(p.Pos, MX.YawQ(p.Pos.Z * 0.31f), new Vector3(p.R / 4f, p.H / 18f, p.R / 4f)), Tint(p.Col, new Vector3(0.1f, 0.19f, 0.09f)), Shaders.Foliage);
                break;
        }
    }

    static Vector3 Tint(Vector3 c, Vector3 basis) => Vector3.Clamp(c / basis * 0.85f, Vector3.Zero, Vector3.One);

    public static void DrawDecals()
    {
        foreach (var s in scorches)
            Renderer.GroundDecal(Renderer.ShadowTex, s.pos, s.size, new Color((byte)0, (byte)0, (byte)0, (byte)(220 * MX.Sat(s.life / 10f))));
    }
}
