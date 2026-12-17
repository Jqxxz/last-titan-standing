using System.Numerics;
using Raylib_cs;

namespace LastTitan;

/// <summary>Billboard particles, lingering fires, shockwave rings and flashes.</summary>
public static class Effects
{
    struct P
    {
        public Vector3 Pos, Vel;
        public float Life, Max, S0, S1, Rot, RotV, Drag, Grav;
        public Color C0, C1;
        public bool Add;
        public byte Var;      // atlas cell: smoke 0-3; glow 0 soft, 1 flame, 2 streak, 3 hot core
    }

    class Fire { public Vector3 Pos; public float Life, Size, Acc; }
    class Ring { public Vector3 Pos; public float R, MaxR, Life, Max; public Vector3 Col; }
    class FlashL { public Vector3 Pos; public float R, Life, Max; public Vector3 Col; }

    const int MaxP = 6000;
    static readonly P[] ps = new P[MaxP];
    static int count;
    static readonly List<Fire> fires = new();
    static readonly List<Ring> rings = new();
    static readonly List<FlashL> flashes = new();
    static readonly float[] sortKeys = new float[MaxP];
    static readonly int[] sortIdx = new int[MaxP];
    public static int Quality = 2;
    public static int MaxActive = MaxP;
    public static int Count => count;
    public static int FireCount => fires.Count;

    public static void Clear() { count = 0; fires.Clear(); rings.Clear(); flashes.Clear(); molten.Clear(); }

    static float QMul => Renderer.LowQ ? 0.3f : Quality == 0 ? 0.4f : Quality == 1 ? 0.7f : 1f;

    public static void Emit(Vector3 pos, Vector3 vel, float life, float s0, float s1, Color c0, Color c1, bool add, float drag = 0.5f, float grav = 0f, int var = -1)
    {
        if (count >= MaxActive) return;
        ref var p = ref ps[count++];
        p.Var = (byte)(var >= 0 ? var : add ? 0 : MX.RI(0, 4));
        if (Renderer.LowQ && !add) { s0 *= 0.65f; s1 *= 0.65f; }
        p.Pos = pos; p.Vel = vel; p.Life = life; p.Max = life; p.S0 = s0; p.S1 = s1;
        p.C0 = c0; p.C1 = c1; p.Add = add; p.Drag = drag; p.Grav = grav;
        p.Rot = MX.R(0, 6.28f); p.RotV = MX.R(-1f, 1f);
    }

    static int N(float n) => Math.Max(1, (int)(n * QMul));

    // ---------- presets ----------
    public static void Explosion(Vector3 pos, float size, bool withFire = true)
    {
        // white-hot core (kept small so it never slices through the ground as a flat disc)
        float core = MathF.Min(size, 9f);
        Emit(pos + Vector3.UnitY * core * 0.6f, Vector3.Zero, 0.22f, core * 1.5f, core * 2.8f, new Color(255, 250, 230, 255), new Color(255, 160, 60, 0), true, 0, 0, 3);
        // rolling fireball
        for (int i = 0; i < N(14 + size * 0.6f); i++)
            Emit(pos + MX.RUnit() * size * 0.25f, MX.RUnit() * size * MX.R(0.6f, 1.5f) + Vector3.UnitY * size * 0.7f, MX.R(0.45f, 1.0f),
                size * 0.6f, size * 1.6f, new Color(255, 214, 130, 255), new Color(190, 35, 8, 0), true, 2.4f, -size * 0.3f, 1);
        // lit smoke that billows up and lingers
        for (int i = 0; i < N(10 + size * 0.35f); i++)
            Emit(pos + MX.RUnit() * size * 0.3f, MX.RUnit() * size * 0.5f + Vector3.UnitY * size * MX.R(0.5f, 1.2f), MX.R(3f, 6.5f),
                size * 0.7f, size * 2.9f, new Color(70, 60, 56, 215), new Color(38, 36, 36, 0), false, 0.9f, -2f);
        // streaking sparks
        for (int i = 0; i < N(18); i++)
            Emit(pos, MX.RUnit() * size * MX.R(2.5f, 5f) + Vector3.UnitY * size * 2.2f, MX.R(0.6f, 1.5f),
                size * 0.12f, size * 0.04f, new Color(255, 215, 120, 255), new Color(255, 80, 10, 0), true, 0.3f, 40f, 2);
        // flying chunks
        if (size > 3 && Debris.Count < 750)
            for (int i = 0; i < Math.Min(5, (int)(size * 0.4f)); i++)
                Debris.Spawn(pos + MX.RUnit() * size * 0.2f, MX.RUnit() * size * 3 + Vector3.UnitY * size * 3, new Vector3(MX.R(0.6f, 1.6f)), new Vector3(0.2f, 0.18f, 0.17f), Shaders.Rubble, 0, false, MX.R(4, 8));
        AddFlash(pos + Vector3.UnitY * size * 0.5f, size * 9f, new Vector3(2.6f, 1.4f, 0.6f), 0.5f);
        AddRing(pos with { Y = pos.Y + 1 }, size * 2.5f, 0.6f, new Vector3(1f, 0.55f, 0.25f));
        if (withFire && size > 5) AddFire(pos, size * 0.6f, MX.R(8, 20));
    }

    /// <summary>A brief glowing molten mark (additive ground decal).</summary>
    public static void Molten(Vector3 p, float size, Vector3 col)
    {
        if (molten.Count > 90) molten.RemoveAt(0);
        molten.Add((p with { Y = World.Height(p.X, p.Z) + 0.45f }, size, 4f, col));
    }
    static readonly List<(Vector3 pos, float size, float life, Vector3 col)> molten = new();

    public static void DrawMolten()
    {
        if (molten.Count == 0) return;
        Rlgl.DrawRenderBatchActive();
        Raylib.BeginBlendMode(BlendMode.Additive);
        Rlgl.DisableDepthMask();
        foreach (var m in molten)
        {
            float a = MX.Sat(m.life / 4f);
            Renderer.GroundDecal(Renderer.GlowTex, m.pos, m.size, new Color((byte)(255 * MX.Sat(m.col.X)), (byte)(255 * MX.Sat(m.col.Y * 0.8f + 0.2f * a)), (byte)(255 * MX.Sat(m.col.Z)), (byte)(220 * a)));
        }
        Rlgl.DrawRenderBatchActive();
        Rlgl.EnableDepthMask();
        Raylib.EndBlendMode();
    }

    /// <summary>A splash where something heavy hits the water.</summary>
    public static void Splash(Vector3 p, float size)
    {
        for (int i = 0; i < N(10 + size); i++)
            Emit(p with { Y = World.WaterLevel + 1 } + MX.RUnit() * size * 0.3f, MX.RUnit() * size * 0.8f + Vector3.UnitY * MX.R(size * 1.2f, size * 2.6f), MX.R(1.2f, 2.4f),
                size * 0.4f, size * 1.2f, new Color(215, 230, 240, 220), new Color(215, 230, 240, 0), false, 0.5f, 22f);
        AddRing(p with { Y = World.WaterLevel + 0.5f }, size * 3, 1.2f, new Vector3(0.5f, 0.6f, 0.7f));
    }

    public static void AtomicImpact(Vector3 pos, Vector3 col, float size)
    {
        var c0 = new Color((byte)(col.X * 255), (byte)(col.Y * 255), (byte)(col.Z * 255), (byte)255);
        for (int i = 0; i < N(6); i++)
            Emit(pos + MX.RUnit() * size * 0.3f, MX.RUnit() * size * 1.5f + Vector3.UnitY * size, MX.R(0.3f, 0.6f),
                size * 0.6f, size * 1.6f, c0, new Color((byte)40, (byte)80, (byte)255, (byte)0), true, 2f);
        for (int i = 0; i < N(4); i++)
            Emit(pos, MX.RUnit() * size * MX.R(3f, 6f) + Vector3.UnitY * size * 3, MX.R(0.4f, 1f),
                size * 0.1f, 0.2f, new Color(220, 240, 255, 255), new Color(60, 120, 255, 0), true, 0.4f, 50f);
        if (MX.Chance(0.35f))
            Emit(pos, Vector3.UnitY * size * 1.2f + MX.RUnit() * size * 0.3f, MX.R(2f, 3.5f), size * 0.8f, size * 3f,
                new Color(70, 60, 60, 170), new Color(30, 30, 35, 0), false, 0.8f, -3f);
    }

    public static void Dust(Vector3 pos, float radius, int n, Color? col = null)
    {
        var c = col ?? new Color(120, 106, 94, 150);
        for (int i = 0; i < N(n); i++)
        {
            var d = MX.RUnit(); d.Y = MathF.Abs(d.Y) * 0.4f;
            Emit(pos + d * radius * MX.R(0, 0.6f), d * radius * MX.R(0.6f, 1.6f) + Vector3.UnitY * MX.R(2, 10), MX.R(2.5f, 5f),
                radius * 0.4f, radius * MX.R(1.2f, 2.0f), c, new Color(c.R, c.G, c.B, (byte)0), false, 1.4f, -1f);
        }
    }

    public static void Sparks(Vector3 pos, int n, float speed, Color c)
    {
        for (int i = 0; i < N(n); i++)
            Emit(pos, MX.RUnit() * speed * MX.R(0.5f, 1.2f) + Vector3.UnitY * speed * 0.5f, MX.R(0.3f, 0.8f),
                MX.R(0.6f, 1.4f), 0.2f, c, new Color(c.R, (byte)(c.G / 2), (byte)0, (byte)0), true, 0.6f, 60f);
    }

    public static void Trail(Vector3 pos, float size, Color c, float life = 1.2f)
        => Emit(pos, MX.RUnit() * 1.5f, life, size, size * 3f, c, new Color(c.R, c.G, c.B, (byte)0), false, 1f, -1f);

    public static void GlowPuff(Vector3 pos, Vector3 vel, float size, Color c, float life)
        => Emit(pos, vel, life, size, size * 0.3f, c, new Color(c.R, c.G, c.B, (byte)0), true, 1f);

    /// <summary>Glinting glass shards and window debris bursting out of a broken facade.</summary>
    public static void Glass(Vector3 p, Vector3 dir, float size)
    {
        for (int i = 0; i < N(7); i++)
            Emit(p + MX.RUnit() * size * 0.3f, dir * MX.R(8, 20) + MX.RUnit() * 8 + Vector3.UnitY * MX.R(0, 8), MX.R(1.2f, 2.4f),
                MX.R(0.5f, 1.1f), 0.3f, new Color(210, 235, 255, 255), new Color(120, 170, 255, 0), true, 0.2f, 30f, 3);
    }

    /// <summary>The billowing dust column and ground surge of a collapsing building.</summary>
    public static void CollapseCloud(Vector3 basePos, float width, float height)
    {
        float r = MathF.Max(width, 20);
        int n = N(Math.Clamp((int)(height / 9), 8, 26));
        for (int i = 0; i < n; i++)
        {
            var d = MX.RUnit(); d.Y = 0;
            if (d.LengthSquared() < 0.01f) d = Vector3.UnitX;
            d = Vector3.Normalize(d);
            // ground surge pushing outwards
            Emit(basePos + d * r * 0.4f + Vector3.UnitY * MX.R(2, 10), d * MX.R(20, 45) + Vector3.UnitY * MX.R(2, 6), MX.R(5, 9),
                r * 0.3f, r * MX.R(0.7f, 1.2f), new Color(150, 138, 125, 150), new Color(120, 112, 104, 0), false, 0.55f, -0.5f);
        }
        for (int i = 0; i < N(Math.Clamp((int)(height / 14), 4, 18)); i++)
            Emit(basePos + new Vector3(MX.R(-r, r) * 0.4f, MX.R(0, height * 0.7f), MX.R(-r, r) * 0.4f), MX.RUnit() * 6 + Vector3.UnitY * MX.R(4, 12), MX.R(6, 11),
                r * 0.35f, r * MX.R(0.8f, 1.3f), new Color(135, 125, 115, 140), new Color(110, 104, 98, 0), false, 0.25f, -0.8f);
    }

    /// <summary>A dark impact mark where something heavy lands.</summary>
    public static void GroundCrack(Vector3 p, float size) => World.AddScorch(p, size, 0.55f);

    /// <summary>A jagged electric arc between two points.</summary>
    public static void Arc(Vector3 a, Vector3 b, Vector3 col)
    {
        var prev = a;
        for (int i = 1; i <= 5; i++)
        {
            var p = Vector3.Lerp(a, b, i / 5f) + (i < 5 ? MX.RUnit() * Vector3.Distance(a, b) * 0.12f : Vector3.Zero);
            Renderer.GlowLimb(MeshKind.Cyl, prev, p, 0.35f, col, 2f);
            prev = p;
        }
    }

    public static void AddFire(Vector3 pos, float size, float life)
    {
        if (fires.Count > 60) fires.RemoveAt(0);
        fires.Add(new Fire { Pos = pos, Size = MathF.Min(size, 18), Life = life });
    }

    public static void AddRing(Vector3 pos, float maxR, float life, Vector3 col)
        => rings.Add(new Ring { Pos = pos, MaxR = maxR, Life = life, Max = life, Col = col });

    public static void AddFlash(Vector3 pos, float r, Vector3 col, float life)
        => flashes.Add(new FlashL { Pos = pos, R = r, Col = col, Life = life, Max = life });

    // ---------- simulation ----------
    public static void Update(float dt, Func<float, float, float> ground)
    {
        for (int i = 0; i < count; i++)
        {
            ref var p = ref ps[i];
            p.Life -= dt;
            if (p.Life <= 0) { ps[i] = ps[--count]; i--; continue; }
            p.Vel *= MathF.Max(0, 1 - p.Drag * dt);
            p.Vel.Y -= p.Grav * dt;
            p.Pos += p.Vel * dt;
            p.Rot += p.RotV * dt;
            if (p.Grav > 0)
            {
                float g = ground(p.Pos.X, p.Pos.Z);
                if (p.Pos.Y < g) { p.Pos.Y = g; p.Vel.Y = MathF.Abs(p.Vel.Y) * 0.3f; p.Vel.X *= 0.6f; p.Vel.Z *= 0.6f; }
            }
        }

        for (int i = fires.Count - 1; i >= 0; i--)
        {
            var f = fires[i];
            f.Life -= dt;
            if (f.Life <= 0) { fires.RemoveAt(i); continue; }
            float k = MX.Sat(f.Life / 4f);
            f.Acc += dt * (Quality == 0 ? 6 : 14) * k;
            while (f.Acc > 1)
            {
                f.Acc -= 1;
                var off = new Vector3(MX.R(-1, 1), 0, MX.R(-1, 1)) * f.Size * 0.5f;
                Emit(f.Pos + off, new Vector3(MX.R(-2, 2), MX.R(8, 16), MX.R(-2, 2)) * (0.4f + f.Size * 0.06f), MX.R(0.6f, 1.2f),
                    f.Size * 0.75f, f.Size * 0.2f, new Color(255, 185, 80, 235), new Color(220, 40, 10, 0), true, 0.8f, -f.Size * 0.6f, 1);
                if (MX.Chance(0.2f))
                    Emit(f.Pos + off + Vector3.UnitY * f.Size * 0.6f, new Vector3(MX.R(-4, 4), MX.R(10, 22), MX.R(-4, 4)), MX.R(1.2f, 2.5f),
                        0.5f, 0.2f, new Color(255, 190, 90, 255), new Color(255, 60, 0, 0), true, 0.4f, -2f, 2);
                if (MX.Chance(0.45f))
                    Emit(f.Pos + off + Vector3.UnitY * f.Size, new Vector3(MX.R(-2, 2) + 4, MX.R(7, 13), MX.R(-2, 2)), MX.R(4f, 8f),
                        f.Size * 0.7f, f.Size * 4f, new Color(34, 30, 30, 170), new Color(30, 30, 34, 0), false, 0.25f, -1.2f);
            }
        }

        for (int i = molten.Count - 1; i >= 0; i--)
        {
            var m = molten[i]; m.life -= dt; molten[i] = m;
            if (m.life <= 0) molten.RemoveAt(i);
        }
        for (int i = rings.Count - 1; i >= 0; i--)
        {
            var r = rings[i];
            r.Life -= dt;
            if (r.Life <= 0) { rings.RemoveAt(i); continue; }
            r.R = r.MaxR * MathF.Sqrt(1 - r.Life / r.Max);
        }
        for (int i = flashes.Count - 1; i >= 0; i--)
        {
            var f = flashes[i];
            f.Life -= dt;
            if (f.Life <= 0) { flashes.RemoveAt(i); continue; }
        }
    }

    /// <summary>Shockwave rings as glowing flat cylinders (submitted to the additive batch).</summary>
    public static void SubmitGeometry()
    {
        foreach (var f in fires)
        {
            float k = MX.Sat(f.Life / 4f);
            float flick = 0.75f + 0.25f * MathF.Sin(f.Life * 23f + f.Pos.X) * MathF.Sin(f.Life * 7f);
            Renderer.AddLight(f.Pos + Vector3.UnitY * f.Size, 40 + f.Size * 4, new Vector3(1.6f, 0.65f, 0.2f) * flick * k);
        }
        foreach (var f in flashes) Renderer.AddLight(f.Pos, f.R, f.Col * (f.Life / f.Max));
        foreach (var r in rings)
        {
            float a = r.Life / r.Max;
            Renderer.AddGlow(MeshKind.Tube, MX.Compose(r.Pos - Vector3.UnitY * 2, Quaternion.Identity, new Vector3(r.R * 2, 3f + 7f * a, r.R * 2)), r.Col * 0.32f * a * a, 1);
        }
    }

    public static void Draw(Camera3D cam)
    {
        camPos = cam.Position;
        litTint = Vector3.Clamp(Renderer.SunCol * 0.55f + Renderer.SkyAmb * 1.6f + new Vector3(0.12f), new Vector3(0.2f), new Vector3(1.4f));
        var fwd = Vector3.Normalize(cam.Target - cam.Position);
        var right = Vector3.Normalize(Vector3.Cross(fwd, Vector3.UnitY));
        var up = Vector3.Cross(right, fwd);

        // alpha particles, back to front
        int na = 0;
        for (int i = 0; i < count; i++)
            if (!ps[i].Add) { sortIdx[na] = i; sortKeys[na] = -Vector3.DistanceSquared(ps[i].Pos, cam.Position); na++; }
        Array.Sort(sortKeys, sortIdx, 0, na);
        Rlgl.DisableDepthMask();
        Rlgl.DisableBackfaceCulling();
        Raylib.BeginBlendMode(BlendMode.Alpha);
        Rlgl.SetTexture(Renderer.SmokeTex.Id);
        Rlgl.Begin(DrawMode.Quads);
        for (int j = 0; j < na; j++) Quad(ps[sortIdx[j]], right, up);
        Rlgl.End();
        Rlgl.SetTexture(0);
        Rlgl.DrawRenderBatchActive();
        Raylib.EndBlendMode();

        Raylib.BeginBlendMode(BlendMode.Additive);
        Rlgl.SetTexture(Renderer.GlowTex.Id);
        Rlgl.Begin(DrawMode.Quads);
        for (int i = 0; i < count; i++) if (ps[i].Add) Quad(ps[i], right, up);
        foreach (var f in flashes)
        {
            float a = f.Life / f.Max;
            var p = new P { Pos = f.Pos, Var = 3, S0 = MathF.Min(f.R * 0.3f, 36f) * a, S1 = MathF.Min(f.R * 0.3f, 36f) * a, Life = 1, Max = 1,
                C0 = new Color((byte)255, (byte)(200 * a), (byte)(120 * a), (byte)(255 * a)), C1 = default };
            Quad(p, right, up);
        }
        Rlgl.End();
        Rlgl.SetTexture(0);
        Rlgl.DrawRenderBatchActive();
        Raylib.EndBlendMode();
        Rlgl.EnableDepthMask();
        Rlgl.EnableBackfaceCulling();
    }

    static Vector3 camPos, litTint = Vector3.One;
    static void Quad(in P p, Vector3 right, Vector3 up)
    {
        float t = 1 - p.Life / p.Max;
        float s = MX.Lerp(p.S0, p.S1, t) * 0.5f;
        byte r = (byte)MX.Lerp(p.C0.R, p.C1.R, t), g = (byte)MX.Lerp(p.C0.G, p.C1.G, t), b = (byte)MX.Lerp(p.C0.B, p.C1.B, t), a = (byte)MX.Lerp(p.C0.A, p.C1.A, t);
        Vector3 rx, ry;
        float vl = p.Vel.Length();
        if (p.Var == 2 && vl > 1f)
        {
            // stretch along the direction of travel
            var vd = p.Vel / vl;
            var side = Vector3.Cross(vd, p.Pos - camPos);
            float sl = side.Length();
            side = sl > 1e-4f ? side / sl : right;
            rx = side * s;
            ry = vd * s * MathF.Min(8f, 1f + vl * 0.05f);
        }
        else
        {
            float c = MathF.Cos(p.Rot), sn = MathF.Sin(p.Rot);
            rx = (right * c + up * sn) * s;
            ry = (-right * sn + up * c) * s;
        }
        if (!p.Add)
        {
            // smoke and dust take the scene's light: warm sun from one side, cool sky ambient
            r = (byte)MathF.Min(255, r * litTint.X); g = (byte)MathF.Min(255, g * litTint.Y); b = (byte)MathF.Min(255, b * litTint.Z);
        }
        Rlgl.Color4ub(r, g, b, a);
        var v0 = p.Pos - rx - ry; var v1 = p.Pos + rx - ry; var v2 = p.Pos + rx + ry; var v3 = p.Pos - rx + ry;
        float u0 = (p.Var & 1) * 0.5f, t0 = (p.Var >> 1) * 0.5f;
        Rlgl.TexCoord2f(u0, t0 + 0.5f); Rlgl.Vertex3f(v0.X, v0.Y, v0.Z);
        Rlgl.TexCoord2f(u0 + 0.5f, t0 + 0.5f); Rlgl.Vertex3f(v1.X, v1.Y, v1.Z);
        Rlgl.TexCoord2f(u0 + 0.5f, t0); Rlgl.Vertex3f(v2.X, v2.Y, v2.Z);
        Rlgl.TexCoord2f(u0, t0); Rlgl.Vertex3f(v3.X, v3.Y, v3.Z);
    }
}
