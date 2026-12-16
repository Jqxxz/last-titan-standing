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
    public int Roof;               // 0 none, 1 antenna, 2 rooftop unit, 3 water tower, 4 spire
    public int Parent = -1;
    public bool Landmark;
    public Vector3 Min => new(Pos.X - W / 2, Pos.Y, Pos.Z - D / 2);
    public Vector3 Max => new(Pos.X + W / 2, Pos.Y + H, Pos.Z + D / 2);
    public int Idx(int ix, int iy, int iz) => (iy * NZ + iz) * NX + ix;
    public Vector3 ChunkCenter(int ix, int iy, int iz)
        => new(Pos.X - W / 2 + (ix + 0.5f) * CW, Pos.Y + (iy + 0.5f) * CH - SinkY, Pos.Z - D / 2 + (iz + 0.5f) * CD);
}

public class Prop
{
    public int Kind;   // 0 car, 1 tree, 2 lamp, 3 container, 4 pine
    public Vector3 Pos;
    public float Yaw, R, H;
    public Vector3 Col;
    public bool Alive = true;
}

/// <summary>The city: terrain, ocean, destructible buildings and props, plus damage, raycast and contact queries.</summary>
public static class World
{
    public const float CityHalf = 714f;
    public const float WaterLevel = -4f;
    public const float MapHalf = 2100f;
    public static readonly List<Building> Buildings = new();
    public static readonly List<Prop> Props = new();
    static readonly List<(Vector3 pos, Vector3 size, Vector3 col)> rubble = new();
    static readonly List<(Vector3 pos, float size, float life)> scorches = new();
    static readonly List<(Vector3 pos, Vector3 size, Vector3 col, int type)> statics = new();

    /// <summary>pos, points, label (may be null), big event</summary>
    public static Action<Vector3, int, string, bool> OnScore;
    public static bool ScoreToPlayer = true;
    static void Score(Vector3 p, int pts, string label, bool big) { if (ScoreToPlayer) OnScore?.Invoke(p, pts, label, big); }

    // spatial grid
    const float Cell = 64f;
    const float GridOrigin = -2240f;
    const int GridN = 70;
    static List<int>[] gridB, gridP;
    static int[] stampB = Array.Empty<int>();
    static int stampCounter;

    public static int BuildingsStanding => Buildings.Count(b => !b.Gone && !b.Collapsing);

    // ---------------- terrain ----------------
    public static float Height(float x, float z)
    {
        float ocean = MX.Smooth(-760f, -1000f, x);
        float edge = MathF.Max(x, MathF.Abs(z));
        float hill = MX.Smooth(740f, 1200f, edge) * (35f + 120f * MX.Fbm(x * 0.0022f + 10f, z * 0.0022f + 3f));
        hill *= 1 - ocean;
        float beach = x < -714f ? MX.Smooth(-714f, -770f, x) * 3f : 0f;
        return hill - ocean * 40f - beach;
    }

    public static Vector3 Normal(float x, float z)
    {
        float e = 3f;
        return Vector3.Normalize(new Vector3(Height(x - e, z) - Height(x + e, z), 2 * e, Height(x, z - e) - Height(x, z + e)));
    }

    static Mesh BuildTerrain()
    {
        int n = 176; float size = 4400f, step = size / n, o = -size / 2;
        int vc = (n + 1) * (n + 1);
        var v = new float[vc * 3]; var nr = new float[vc * 3]; var uv = new float[vc * 2];
        for (int j = 0; j <= n; j++)
            for (int i = 0; i <= n; i++)
            {
                int k = j * (n + 1) + i;
                float x = o + i * step, z = o + j * step;
                float h = Height(x, z);
                v[k * 3] = x; v[k * 3 + 1] = h; v[k * 3 + 2] = z;
                var nn = Normal(x, z);
                nr[k * 3] = nn.X; nr[k * 3 + 1] = nn.Y; nr[k * 3 + 2] = nn.Z;
                uv[k * 2] = i / (float)n; uv[k * 2 + 1] = j / (float)n;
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

    static readonly Vector3[] Palette =
    {
        new(0.55f, 0.53f, 0.50f), new(0.62f, 0.55f, 0.45f), new(0.46f, 0.27f, 0.21f), new(0.22f, 0.27f, 0.33f),
        new(0.32f, 0.37f, 0.43f), new(0.70f, 0.69f, 0.66f), new(0.40f, 0.38f, 0.36f), new(0.52f, 0.42f, 0.34f)
    };

    public static void Generate(int seed)
    {
        rng = new Random(seed);
        Buildings.Clear(); Props.Clear(); rubble.Clear(); scorches.Clear(); statics.Clear();
        if (Renderer.TerrainMissing) Renderer.SetTerrain(BuildTerrain());

        for (int bx = 0; bx < 10; bx++)
            for (int bz = 0; bz < 10; bz++)
            {
                float cx = -630 + bx * 140, cz = -630 + bz * 140;
                float down = 1 - MX.Sat(MathF.Sqrt(cx * cx + cz * cz) / 760f);
                if (bx == 0) { Harbor(cx, cz); continue; }
                if (bx == 5 && bz == 5) { Landmark(cx, cz); continue; }
                if (rng.NextDouble() < 0.09 && down < 0.7f) { Park(cx, cz); continue; }
                Block(cx, cz, down);
            }

        // ships and piers in the harbour
        for (int i = 0; i < 3; i++)
        {
            float z = -420 + i * 420;
            statics.Add((new Vector3(-815, -0.5f, z), new Vector3(110, 3, 22), new Vector3(0.35f, 0.3f, 0.26f), Shaders.Rubble));
            for (int k = 0; k < 5; k++) statics.Add((new Vector3(-770 - k * 22, -10, z + 9), new Vector3(2.5f, 18, 2.5f), new Vector3(0.25f, 0.22f, 0.2f), 0));
            if (i != 1)
            {
                int hull = AddBuilding(new Vector3(-830, -9, z + 34), 120, 22, 18, new Vector3(0.28f, 0.12f, 0.1f), Shaders.Metal, 0);
                var cab = AddBuilding(new Vector3(-870, 9, z + 34), 22, 18, 20, new Vector3(0.82f, 0.8f, 0.76f), Shaders.Building, 1);
                Buildings[cab].Parent = hull;
                for (int c = 0; c < 4; c++)
                    statics.Add((new Vector3(-835 + c * 16, 12, z + 34), new Vector3(14, 6, 18), Palette[rng.Next(8)] * 0.9f, 0));
            }
        }

        // outer forest
        for (int i = 0; i < 900; i++)
        {
            float x = RR(-MapHalf, MapHalf), z = RR(-MapHalf, MapHalf);
            if (MathF.Max(x, MathF.Abs(z)) < 760 || x < -700) continue;
            float h = Height(x, z);
            if (Normal(x, z).Y < 0.82f) continue;
            float s = RR(0.8f, 1.6f);
            Props.Add(new Prop { Kind = 4, Pos = new Vector3(x, h, z), R = 4 * s, H = 18 * s, Col = new Vector3(0.12f, 0.2f, 0.1f) * RR(0.8f, 1.2f) });
        }

        // cars and lamps along the streets
        for (int r = 0; r <= 10; r++)
        {
            float line = -700 + r * 140;
            for (float t = -690; t < 690; t += 35)
            {
                if (MathF.Abs(MathF.IEEERemainder(t + 700, 140)) < 18) continue;
                foreach (var side in new[] { -16f, 16f })
                {
                    AddLamp(new Vector3(line + side, 0, t));
                    AddLamp(new Vector3(t, 0, line + side));
                }
            }
            for (int k = 0; k < 38; k++)
            {
                float t = RR(-690, 690);
                if (MathF.Abs(MathF.IEEERemainder(t + 700, 140)) < 18) continue;
                float lane = (rng.NextDouble() < 0.5 ? -1 : 1) * RR(3.5f, 10f);
                var col = CarColor();
                if (rng.NextDouble() < 0.5) Props.Add(new Prop { Kind = 0, Pos = new Vector3(line + lane, 0, t), Yaw = lane > 0 ? 0 : MathF.PI, R = 3, H = 2.6f, Col = col });
                else Props.Add(new Prop { Kind = 0, Pos = new Vector3(t, 0, line + lane), Yaw = lane > 0 ? MathF.PI / 2 : -MathF.PI / 2, R = 3, H = 2.6f, Col = col });
            }
        }

        BuildGrid();
        Log.Write($"World generated: {Buildings.Count} buildings, {Props.Count} props");
    }

    static Vector3 CarColor()
    {
        Vector3[] c = { new(0.6f, 0.05f, 0.05f), new(0.08f, 0.12f, 0.35f), new(0.75f, 0.75f, 0.75f), new(0.06f, 0.06f, 0.07f), new(0.8f, 0.65f, 0.1f), new(0.3f, 0.32f, 0.33f) };
        return c[rng.Next(c.Length)];
    }

    static void AddLamp(Vector3 p) => Props.Add(new Prop { Kind = 2, Pos = p, R = 1, H = 9, Col = new Vector3(0.2f) });

    static int AddBuilding(Vector3 basePos, float w, float d, float h, Vector3 col, int mat, int roof)
    {
        var b = new Building { Pos = basePos, W = w, D = d, H = h, Col = col, Mat = mat, Roof = roof, Seed = (float)rng.NextDouble() };
        b.NX = Math.Clamp((int)MathF.Round(w / 15f), 1, 4);
        b.NZ = Math.Clamp((int)MathF.Round(d / 15f), 1, 4);
        b.NY = Math.Clamp((int)MathF.Round(h / 11f), 1, 20);
        b.CW = w / b.NX; b.CD = d / b.NZ; b.CH = h / b.NY;
        b.Total = b.Alive = b.NX * b.NY * b.NZ;
        b.ChunkHp = 70f + h * 0.35f;
        b.Hp = new float[b.Total];
        Array.Fill(b.Hp, b.ChunkHp);
        Buildings.Add(b);
        return Buildings.Count - 1;
    }

    static void Block(float cx, float cz, float down)
    {
        int pattern = down > 0.55f ? rng.Next(0, 3) : rng.Next(1, 4);
        int div = pattern switch { 0 => 1, 1 => 2, 2 => 2, _ => 3 };
        float inner = 108f, lot = inner / div;
        for (int i = 0; i < div; i++)
            for (int j = 0; j < div; j++)
            {
                if (div > 1 && rng.NextDouble() < 0.12) { // small plaza with trees
                    var pc = new Vector3(cx - inner / 2 + (i + 0.5f) * lot, 0, cz - inner / 2 + (j + 0.5f) * lot);
                    for (int t = 0; t < 3; t++) Props.Add(new Prop { Kind = 1, Pos = pc + new Vector3(RR(-12, 12), 0, RR(-12, 12)), R = 3, H = 10, Col = new Vector3(0.14f, 0.25f, 0.1f) });
                    continue;
                }
                float m = RR(3, 8);
                float w = lot - m * 2 - RR(0, lot * 0.25f), d = lot - m * 2 - RR(0, lot * 0.25f);
                var c = new Vector3(cx - inner / 2 + (i + 0.5f) * lot, 0, cz - inner / 2 + (j + 0.5f) * lot);
                float hmax = MX.Lerp(30, 175, down * down) * (div == 1 ? 1.15f : div == 2 ? 0.85f : 0.55f);
                float h = MathF.Max(14, RR(0.45f, 1f) * hmax);
                var col = Palette[rng.Next(Palette.Length)] * RR(0.85f, 1.1f);
                int roof = h > 110 ? (rng.NextDouble() < 0.5 ? 4 : 1) : rng.Next(0, 4);
                AddBuilding(c, w, d, h, col, Shaders.Building, roof);
            }
    }

    static void Park(float cx, float cz)
    {
        statics.Add((new Vector3(cx, 0.15f, cz), new Vector3(110, 0.3f, 110), new Vector3(0.16f, 0.26f, 0.1f), Shaders.Foliage));
        statics.Add((new Vector3(cx + RR(-20, 20), 0.2f, cz + RR(-20, 20)), new Vector3(34, 0.3f, 22), new Vector3(0.05f, 0.12f, 0.16f), Shaders.Plain));
        for (int i = 0; i < 26; i++)
        {
            var p = new Vector3(cx + RR(-50, 50), 0, cz + RR(-50, 50));
            Props.Add(new Prop { Kind = 1, Pos = p, R = 3.5f, H = RR(9, 15), Col = new Vector3(0.13f, 0.24f, 0.09f) * RR(0.8f, 1.2f) });
        }
    }

    static void Landmark(float cx, float cz)
    {
        statics.Add((new Vector3(cx, 0.2f, cz), new Vector3(110, 0.4f, 110), new Vector3(0.28f, 0.27f, 0.26f), Shaders.Plain));
        int t = AddBuilding(new Vector3(cx, 0, cz), 16, 16, 260, new Vector3(0.5f, 0.5f, 0.52f), Shaders.Metal, 4);
        Buildings[t].Landmark = true;
        Buildings[t].ChunkHp = 220; Array.Fill(Buildings[t].Hp, 220f);
        for (int i = 0; i < 4; i++)
        {
            float a = i * MathF.PI / 2 + MathF.PI / 4;
            AddBuilding(new Vector3(cx + MathF.Cos(a) * 36, 0, cz + MathF.Sin(a) * 36), 22, 22, 26, new Vector3(0.6f, 0.58f, 0.55f), Shaders.Building, 2);
        }
    }

    static void Harbor(float cx, float cz)
    {
        // warehouses
        for (int i = 0; i < 2; i++)
            AddBuilding(new Vector3(cx + RR(-15, 25), 0, cz - 28 + i * 56), RR(40, 60), RR(26, 36), RR(12, 20), new Vector3(0.3f, 0.36f, 0.4f) * RR(0.8f, 1.2f), Shaders.Metal, 2);
        // container stacks on the beach
        for (int i = 0; i < 14; i++)
        {
            var p = new Vector3(cx - 75 - RR(0, 25), 0, cz + RR(-55, 55));
            Vector3[] cc = { new(0.6f, 0.15f, 0.1f), new(0.1f, 0.3f, 0.5f), new(0.15f, 0.4f, 0.2f), new(0.7f, 0.5f, 0.1f) };
            int stack = rng.Next(1, 4);
            for (int s = 0; s < stack; s++)
                Props.Add(new Prop { Kind = 3, Pos = p + Vector3.UnitY * (s * 2.8f + World.Height(p.X, p.Z)), Yaw = MathF.PI / 2, R = 7, H = 2.8f, Col = cc[rng.Next(4)] });
        }
        // gantry crane
        if (rng.NextDouble() < 0.7)
        {
            int cr = AddBuilding(new Vector3(cx - 95, 0, cz + RR(-40, 40)), 8, 8, 70, new Vector3(0.85f, 0.45f, 0.08f), Shaders.Metal, 5);
            Buildings[cr].ChunkHp = 50; Array.Fill(Buildings[cr].Hp, 50f);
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
                var plist = gridP[gz * GridN + gx];
                foreach (int pi in plist)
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
        int n = Effects.Quality == 0 ? 2 : 3;
        for (int i = 0; i < n; i++)
            Debris.Spawn(cc + MX.RUnit() * b.CW * 0.25f, away * MX.R(8, 22) + MX.RUnit() * 6 + Vector3.UnitY * MX.R(2, 10), chunk * MX.R(0.28f, 0.45f), b.Col, b.Mat, b.Seed);
        Effects.Dust(cc, MathF.Max(b.CW, b.CH) * 0.7f, 3);
        if (MX.Chance(0.3f)) Effects.Sparks(cc, 6, 25, new Color(255, 220, 160, 255));
        if (MX.Chance(0.12f)) Effects.AddFire(cc, MX.R(4, 8), MX.R(10, 25));
        Score(cc, 25 + (int)(b.H / 4), null, false);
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
                    // unsupported: falls as one big piece
                    b.Hp[k] = 0; b.Alive--;
                    var cc = b.ChunkCenter(ix, iy, iz);
                    var outward = Vector3.Normalize(MX.Flat(cc - b.Pos) + MX.RUnit() * 0.5f + new Vector3(0.01f, 0, 0));
                    if (Debris.Count < 700)
                        Debris.Spawn(cc, outward * MX.R(2, 7) + Vector3.UnitY * MX.R(-2, 3), new Vector3(b.CW, b.CH, b.CD) * 0.96f, b.Col, b.Mat, b.Seed, true, 20);
                    else Effects.Dust(cc, b.CW, 4);
                    Score(cc, 25 + (int)(b.H / 4), null, false);
                }
            }
        if (b.Alive <= b.Total * 0.42f) StartCollapse(bi, b);
    }

    static void StartCollapse(int bi, Building b)
    {
        if (b.Collapsing) return;
        b.Collapsing = true; b.SinkV = 2f;
        int pts = (int)Math.Clamp(b.W * b.D * b.H / 120f, 400, 12000);
        string label = b.Landmark ? "LANDMARK TOPPLED" : b.Mat == Shaders.Metal && b.Pos.Y < -1 ? "SHIP SUNK" : b.H > 100 ? "SKYSCRAPER TOPPLED" : "BUILDING DESTROYED";
        if (b.Landmark) pts = 15000;
        Score(b.Pos + Vector3.UnitY * b.H * 0.5f, pts, label, true);
        Sfx.Play(Snd.Crumble, 1f, 0.7f, b.Pos, 0.05f);
        Effects.Dust(b.Pos + Vector3.UnitY * 4, MathF.Max(b.W, b.D) * 0.8f, 18);
        for (int i = 0; i < Buildings.Count; i++)
            if (Buildings[i].Parent == bi && !Buildings[i].Collapsing) StartCollapse(i, Buildings[i]);
    }

    static void DestroyProp(Prop p, Vector3 from)
    {
        p.Alive = false;
        switch (p.Kind)
        {
            case 0:
                if (MX.Chance(0.5f)) { Effects.Explosion(p.Pos + Vector3.UnitY * 2, 4, MX.Chance(0.4f)); Sfx.Play(Snd.Explosion, 0.5f, MX.R(1.2f, 1.5f), p.Pos, 0.08f); }
                Debris.Spawn(p.Pos + Vector3.UnitY * 2, Vector3.Normalize(MX.Flat(p.Pos - from) + Vector3.UnitY) * MX.R(10, 25), new Vector3(4.5f, 1.4f, 2f), p.Col, Shaders.Metal, 0);
                Score(p.Pos, 25, null, false);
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
                    // count solid chunks in contact at body height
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
                        DamageBuilding(bi, b, new Vector3(feet.X, feet.Y + height * 0.35f, feet.Z), radius * 1.1f, dps * dt, DmgSrc.Body);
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
    /// <summary>Marches a ray through the city. Returns hit distance (or maxDist) and whether it hit something solid.</summary>
    public static float Raycast(Vector3 o, Vector3 d, float maxDist, out bool hit)
    {
        hit = false;
        float step = 3f;
        for (float t = 0; t < maxDist; t += step)
        {
            var p = o + d * t;
            if (p.Y < Height(p.X, p.Z) || p.Y < WaterLevel - 2) { hit = true; return t; }
            if (MathF.Abs(p.X) > 900 && MathF.Abs(p.Z) > 900) continue;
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

    /// <summary>Removes buildings and props near a point (menu staging).</summary>
    public static void ClearAround(Vector3 c, float r)
    {
        foreach (var b in Buildings) if (MX.FlatDist(b.Pos, c) < r + MathF.Max(b.W, b.D) * 0.5f) b.Gone = true;
        foreach (var p in Props) if (MX.FlatDist(p.Pos, c) < r * 0.5f) p.Alive = false;
    }

    public static void AddScorch(Vector3 p, float size)
    {
        if (scorches.Count > 160) scorches.RemoveAt(0);
        scorches.Add((p with { Y = Height(p.X, p.Z) + 0.35f }, size, 60f));
    }

    // ---------------- update & draw ----------------
    public static void Update(float dt, float time)
    {
        foreach (var b in Buildings)
        {
            if (!b.Collapsing || b.Gone) continue;
            b.SinkV = MathF.Min(b.SinkV + dt * 9f, 34f);
            b.SinkY += b.SinkV * dt;
            if (MX.Chance(dt * 18))
            {
                var e = b.Pos + new Vector3(MX.R(-b.W / 2, b.W / 2), 2, MX.R(-b.D / 2, b.D / 2));
                Effects.Dust(e, MathF.Max(b.W, b.D) * 0.5f, 2);
            }
            if (MX.Chance(dt * 6) && Debris.Count < 600)
            {
                var top = b.Pos + new Vector3(MX.R(-b.W / 2, b.W / 2), MathF.Max(2, b.H - b.SinkY), MX.R(-b.D / 2, b.D / 2));
                Debris.Spawn(top, MX.RUnit() * 10 + Vector3.UnitY * 5, new Vector3(b.CW, b.CH, b.CD) * MX.R(0.3f, 0.5f), b.Col, b.Mat, b.Seed);
            }
            if (b.SinkY >= b.H)
            {
                b.Gone = true;
                Effects.Dust(b.Pos + Vector3.UnitY * 3, MathF.Max(b.W, b.D) * 0.9f, 10);
                int n = 3 + (int)(b.W * b.D / 600);
                for (int i = 0; i < n && rubble.Count < 1500; i++)
                {
                    var s = new Vector3(MX.R(0.3f, 0.6f) * b.W, MX.R(2, 3 + b.H * 0.05f), MX.R(0.3f, 0.6f) * b.D);
                    rubble.Add((b.Pos + new Vector3(MX.R(-b.W / 3, b.W / 3), s.Y * 0.3f, MX.R(-b.D / 3, b.D / 3)), s, b.Col * 0.6f));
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
        Renderer.Add(MeshKind.Terrain, Matrix4x4.Identity, Vector3.One, Shaders.Ground);
        Renderer.Add(MeshKind.Ocean, MX.Box(new Vector3(cam.X, WaterLevel, cam.Z), new Vector3(7000, 1, 7000)), new Vector3(1), Shaders.Water);

        foreach (var s in statics) Renderer.Box(s.pos, s.size, s.col, s.type);
        foreach (var r in rubble) Renderer.Box(r.pos, r.size, r.col, Shaders.Rubble);

        float blink = MathF.Sin(time * 3f) > 0.3f ? 3f : 0.2f;
        foreach (var b in Buildings)
        {
            if (b.Gone) continue;
            var center = b.Pos + new Vector3(0, b.H * 0.5f, 0);
            var to = center - cam;
            float dist = to.Length();
            if (dist > 2900) continue;
            if (dist > b.H + 120 && Vector3.Dot(to / dist, camFwd) < 0.15f) continue;

            if (b.Intact && !b.Collapsing)
            {
                Renderer.Box(center, new Vector3(b.W, b.H, b.D), b.Col, b.Mat, 0, b.Seed);
                var top = b.Pos + Vector3.UnitY * b.H;
                switch (b.Roof)
                {
                    case 1:
                        Renderer.Limb(MeshKind.Cyl, top, top + Vector3.UnitY * b.H * 0.18f, 0.6f, new Vector3(0.3f), Shaders.Metal);
                        Renderer.Part(MeshKind.Sphere, top + Vector3.UnitY * b.H * 0.18f, Quaternion.Identity, new Vector3(1.6f), new Vector3(1f, 0.1f, 0.05f), Shaders.Emissive, blink);
                        break;
                    case 2:
                        Renderer.Box(top + new Vector3(b.W * 0.15f, 2.5f, -b.D * 0.1f), new Vector3(b.W * 0.35f, 5, b.D * 0.3f), b.Col * 0.7f, Shaders.Plain);
                        break;
                    case 3:
                        Renderer.Limb(MeshKind.Cyl, top + new Vector3(-b.W * 0.2f, 3, 0), top + new Vector3(-b.W * 0.2f, 9, 0), 3.2f, new Vector3(0.35f, 0.25f, 0.18f), Shaders.Plain);
                        Renderer.Limb(MeshKind.Cone, top + new Vector3(-b.W * 0.2f, 9, 0), top + new Vector3(-b.W * 0.2f, 12, 0), 3.6f, new Vector3(0.3f, 0.22f, 0.16f), Shaders.Plain);
                        break;
                    case 5:
                        // harbour crane: boom reaching over the water, counterweight and cab
                        Renderer.Box(top + new Vector3(-22, -3, 0), new Vector3(70, 3.5f, 3.5f), b.Col, Shaders.Metal);
                        Renderer.Box(top + new Vector3(10, -6, 0), new Vector3(8, 7, 7), new Vector3(0.25f), Shaders.Metal);
                        Renderer.Box(top + new Vector3(-4, -9, 0), new Vector3(6, 5, 6), new Vector3(0.75f, 0.75f, 0.7f), Shaders.Building, 0, 0.3f);
                        Renderer.Limb(MeshKind.Cyl, top + new Vector3(-52, -3, 0), top + new Vector3(-52, -40, 0), 0.25f, new Vector3(0.2f), Shaders.Metal);
                        Renderer.Box(top + new Vector3(-52, -42, 0), new Vector3(10, 2.6f, 3), new Vector3(0.1f, 0.3f, 0.55f), Shaders.Metal);
                        Renderer.Part(MeshKind.Sphere, top + new Vector3(-56, -1, 0), Quaternion.Identity, new Vector3(1.4f), new Vector3(1f, 0.1f, 0.05f), Shaders.Emissive, blink);
                        break;
                    case 4:
                        Renderer.Limb(MeshKind.Cone, top, top + Vector3.UnitY * b.H * 0.22f, MathF.Min(b.W, b.D) * 0.3f, b.Col * 0.9f, Shaders.Metal);
                        Renderer.Part(MeshKind.Sphere, top + Vector3.UnitY * b.H * 0.22f, Quaternion.Identity, new Vector3(2f), new Vector3(1f, 0.1f, 0.05f), Shaders.Emissive, blink);
                        break;
                }
            }
            else
            {
                var size = new Vector3(b.CW, b.CH, b.CD);
                float jx = b.Collapsing ? MathF.Sin(time * 40 + b.Seed * 10) * 0.6f : 0;
                for (int iy = 0; iy < b.NY; iy++)
                {
                    if (b.Pos.Y + (iy + 1) * b.CH - b.SinkY < Height(b.Pos.X, b.Pos.Z) - 2) continue;
                    for (int iz = 0; iz < b.NZ; iz++)
                        for (int ix = 0; ix < b.NX; ix++)
                        {
                            if (b.Hp[b.Idx(ix, iy, iz)] <= 0) continue;
                            var cc = b.ChunkCenter(ix, iy, iz); cc.X += jx;
                            float dmg = b.Hp[b.Idx(ix, iy, iz)] / b.ChunkHp;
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
            float maxD = p.Kind == 4 ? 2600 : 1100;
            if (d2 > maxD * maxD) continue;
            if (d2 > 3600 && Vector3.Dot(to, camFwd) < 0) continue;
            switch (p.Kind)
            {
                case 0:
                    Renderer.BoxYaw(p.Pos + Vector3.UnitY * 0.9f, p.Yaw, new Vector3(2f, 1.2f, 4.6f), p.Col, Shaders.Metal);
                    Renderer.BoxYaw(p.Pos + Vector3.UnitY * 1.9f, p.Yaw, new Vector3(1.8f, 0.9f, 2.4f), p.Col * 0.6f, Shaders.Metal);
                    if (d2 < 500 * 500)
                        Renderer.BoxYaw(p.Pos + Vector3.UnitY * 0.9f + MX.Fwd(p.Yaw) * 2.35f, p.Yaw, new Vector3(1.8f, 0.3f, 0.1f), new Vector3(1f, 0.95f, 0.8f), Shaders.Emissive, 2.2f);
                    break;
                case 1:
                    Renderer.Limb(MeshKind.Cyl, p.Pos, p.Pos + Vector3.UnitY * p.H * 0.5f, 0.6f, new Vector3(0.22f, 0.15f, 0.1f));
                    Renderer.Part(MeshKind.Sphere, p.Pos + Vector3.UnitY * p.H * 0.7f, Quaternion.Identity, new Vector3(p.R * 2.2f, p.H * 0.6f, p.R * 2.2f), p.Col, Shaders.Foliage);
                    break;
                case 2:
                    Renderer.Limb(MeshKind.Cyl, p.Pos, p.Pos + Vector3.UnitY * p.H, 0.2f, new Vector3(0.18f), Shaders.Metal);
                    Renderer.Box(p.Pos + Vector3.UnitY * p.H, new Vector3(0.9f, 0.35f, 0.9f), new Vector3(1f, 0.78f, 0.45f), Shaders.Emissive, 2.5f);
                    break;
                case 3:
                    Renderer.BoxYaw(p.Pos + Vector3.UnitY * 1.4f, p.Yaw, new Vector3(2.6f, 2.7f, 12f), p.Col, Shaders.Metal);
                    break;
                case 4:
                    Renderer.Limb(MeshKind.Cyl, p.Pos - Vector3.UnitY, p.Pos + Vector3.UnitY * p.H * 0.3f, 0.7f, new Vector3(0.2f, 0.14f, 0.1f));
                    Renderer.Limb(MeshKind.Cone, p.Pos + Vector3.UnitY * p.H * 0.2f, p.Pos + Vector3.UnitY * p.H, p.R, p.Col, Shaders.Foliage);
                    break;
            }
        }
    }

    public static void DrawDecals()
    {
        foreach (var s in scorches)
            Renderer.GroundDecal(Renderer.ShadowTex, s.pos, s.size, new Color((byte)0, (byte)0, (byte)0, (byte)(220 * MX.Sat(s.life / 10f))));
    }
}
