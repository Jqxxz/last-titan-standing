using System.Numerics;

namespace LastTitan;

/// <summary>One sculpting primitive of a signed-distance model. Each primitive belongs to a bone and carries a colour.</summary>
public struct Prim
{
    public int Kind;          // 0 ellipsoid, 1 round cone, 2 rounded box, 3 blade (flattened round cone)
    public Vector3 A, B;      // centre / start, end
    public Vector3 R;         // ellipsoid radii, or (r1, r2, -) for cones, half size for boxes (+ rounding in R.Y for blades)
    public Quaternion Q;      // orientation for boxes and blades
    public float Blend;       // smooth-union radius with what came before
    public int Bone;
    public Vector3 Col;
    public bool Carve;        // subtractive
    public float Bump;        // scale-texture displacement amount
    public Vector3 BC;        // bounding sphere centre
    public float BR;          // bounding sphere radius
}

/// <summary>Builds smooth organic meshes from signed-distance primitives (smooth unions) with surface nets.</summary>
public static class MeshBaker
{
    // ---------------- distance functions ----------------
    public static float SdEllipsoid(Vector3 p, Vector3 r)
    {
        float k0 = (p / r).Length();
        float k1 = (p / (r * r)).Length();
        return k1 < 1e-6f ? -MathF.Min(r.X, MathF.Min(r.Y, r.Z)) : k0 * (k0 - 1f) / k1;
    }

    public static float SdRoundCone(Vector3 p, Vector3 a, Vector3 b, float r1, float r2)
    {
        var ba = b - a; float l2 = ba.LengthSquared();
        if (l2 < 1e-8f) return (p - a).Length() - r1;
        float rr = r1 - r2, a2 = l2 - rr * rr, il2 = 1f / l2;
        var pa = p - a;
        float y = Vector3.Dot(pa, ba), z = y - l2;
        var xv = pa * l2 - ba * y;
        float x2 = xv.LengthSquared(), y2 = y * y * l2, z2 = z * z * l2;
        float k = MathF.Sign(rr) * rr * rr * x2;
        if (MathF.Sign(z) * a2 * z2 > k) return MathF.Sqrt(x2 + z2) * il2 - r2;
        if (MathF.Sign(y) * a2 * y2 < k) return MathF.Sqrt(x2 + y2) * il2 - r1;
        return (MathF.Sqrt(x2 * a2 * il2) + y * rr) * il2 - r1;
    }

    public static float SdRoundBox(Vector3 p, Vector3 half, float round)
    {
        var q = Vector3.Abs(p) - half + new Vector3(round);
        return Vector3.Max(q, Vector3.Zero).Length() + MathF.Min(MathF.Max(q.X, MathF.Max(q.Y, q.Z)), 0) - round;
    }

    public static float SMin(float a, float b, float k)
    {
        if (k <= 0) return MathF.Min(a, b);
        float h = MathF.Max(k - MathF.Abs(a - b), 0) / k;
        return MathF.Min(a, b) - h * h * k * 0.25f;
    }

    public static float SMax(float a, float b, float k) => -SMin(-a, -b, k);

    static float Hash(int x, int y, int z)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + z * 2147483647);
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xFFFFFF) / (float)0xFFFFFF;
        }
    }

    /// <summary>Cellular "scales" pattern: 0 at cell centres, ~1 at cell borders.</summary>
    public static float Scales(Vector3 p)
    {
        int ix = (int)MathF.Floor(p.X), iy = (int)MathF.Floor(p.Y), iz = (int)MathF.Floor(p.Z);
        float d1 = 9, d2 = 9;
        for (int x = -1; x <= 1; x++)
            for (int y = -1; y <= 1; y++)
                for (int z = -1; z <= 1; z++)
                {
                    int cx = ix + x, cy = iy + y, cz = iz + z;
                    var c = new Vector3(cx + Hash(cx, cy, cz), cy + Hash(cy, cz, cx), cz + Hash(cz, cx, cy));
                    float d = (c - p).LengthSquared();
                    if (d < d1) { d2 = d1; d1 = d; } else if (d < d2) d2 = d;
                }
        return MathF.Sqrt(d1) / (MathF.Sqrt(d2) + 1e-4f);
    }

    public static float PrimDist(in Prim pr, Vector3 p)
    {
        switch (pr.Kind)
        {
            case 0:
                {
                    var lp = Vector3.Transform(p - pr.A, Quaternion.Conjugate(pr.Q));
                    return SdEllipsoid(lp, pr.R);
                }
            case 1: return SdRoundCone(p, pr.A, pr.B, pr.R.X, pr.R.Y);
            case 2:
                {
                    var lp = Vector3.Transform(p - pr.A, Quaternion.Conjugate(pr.Q));
                    return SdRoundBox(lp, pr.R, MathF.Min(pr.R.X, MathF.Min(pr.R.Y, pr.R.Z)) * 0.45f);
                }
            default:
                {
                    // blade: round cone squashed along the local X axis of Q
                    var lp = Vector3.Transform(p - pr.A, Quaternion.Conjugate(pr.Q));
                    lp.X *= pr.R.Z;
                    var lb = Vector3.Transform(pr.B - pr.A, Quaternion.Conjugate(pr.Q));
                    return SdRoundCone(lp, Vector3.Zero, lb, pr.R.X, pr.R.Y) / MathF.Max(1, pr.R.Z * 0.6f);
                }
        }
    }

    /// <summary>A whole model: smooth union of all primitives in order.</summary>
    public class Model
    {
        public readonly List<Prim> Prims = new();
        public float BumpScale = 0.9f;
        public float Rugged;          // coarse armour-plate layer on top of the fine scales
        public Vector3 BoundsMin, BoundsMax;

        public void Ellipsoid(int bone, Vector3 c, Vector3 r, Vector3 col, float blend = 1.5f, Quaternion? q = null, float bump = 1f)
            => Prims.Add(new Prim { Kind = 0, A = c, R = r, Q = q ?? Quaternion.Identity, Blend = blend, Bone = bone, Col = col, Bump = bump });
        public void Cone(int bone, Vector3 a, Vector3 b, float r1, float r2, Vector3 col, float blend = 1.5f, float bump = 1f)
            => Prims.Add(new Prim { Kind = 1, A = a, B = b, R = new Vector3(r1, r2, 0), Blend = blend, Bone = bone, Col = col, Q = Quaternion.Identity, Bump = bump });
        public void Box(int bone, Vector3 c, Vector3 half, Quaternion q, Vector3 col, float blend = 0.5f, float bump = 0f)
            => Prims.Add(new Prim { Kind = 2, A = c, R = half, Q = q, Blend = blend, Bone = bone, Col = col, Bump = bump });
        public void Blade(int bone, Vector3 a, Vector3 b, float r1, float r2, float flatten, Quaternion q, Vector3 col, float blend = 0.3f)
            => Prims.Add(new Prim { Kind = 3, A = a, B = b, R = new Vector3(r1, r2, flatten), Q = q, Blend = blend, Bone = bone, Col = col });
        public void Carve(int bone, Vector3 c, Vector3 r, float blend, Quaternion? q = null)
            => Prims.Add(new Prim { Kind = 0, A = c, R = r, Q = q ?? Quaternion.Identity, Blend = blend, Bone = bone, Carve = true, Col = Vector3.One });

        Prim[] arr = Array.Empty<Prim>();

        /// <summary>Computes bounding spheres and the model bounds. Call after adding primitives.</summary>
        public void Prepare()
        {
            arr = Prims.ToArray();
            var mn = new Vector3(1e9f); var mx = new Vector3(-1e9f);
            for (int i = 0; i < arr.Length; i++)
            {
                ref var pr = ref arr[i];
                switch (pr.Kind)
                {
                    case 0: pr.BC = pr.A; pr.BR = MathF.Max(pr.R.X, MathF.Max(pr.R.Y, pr.R.Z)); break;
                    case 2: pr.BC = pr.A; pr.BR = pr.R.Length(); break;
                    default: pr.BC = (pr.A + pr.B) * 0.5f; pr.BR = (pr.B - pr.A).Length() * 0.5f + MathF.Max(pr.R.X, pr.R.Y); break;
                }
                if (!pr.Carve) { mn = Vector3.Min(mn, pr.BC - new Vector3(pr.BR)); mx = Vector3.Max(mx, pr.BC + new Vector3(pr.BR)); }
            }
            BoundsMin = mn; BoundsMax = mx;
            Prims.Clear(); Prims.AddRange(arr);
        }

        public float Eval(Vector3 p)
        {
            float d = 1e9f;
            float bump = 0;
            for (int i = 0; i < arr.Length; i++)
            {
                ref readonly var pr = ref arr[i];
                float lb = (p - pr.BC).Length() - pr.BR;
                if (pr.Carve) { if (lb > pr.Blend) continue; }
                else if (lb > d + pr.Blend + 2.5f) continue;
                float di = PrimDist(pr, p);
                if (pr.Carve) d = SMax(d, -di, pr.Blend);
                else
                {
                    if (di < d + pr.Blend) bump = MathF.Max(bump, pr.Bump * MX.Sat(1 - MathF.Max(0, di) / 2f));
                    d = SMin(d, di, pr.Blend);
                }
            }
            if (bump > 0 && BumpScale > 0 && d < 1.5f)
            {
                float s = Scales(p * BumpScale);
                d += (s - 0.55f) * 0.11f * bump / BumpScale;
                if (Rugged > 0) d += (Scales(p * 0.42f) - 0.55f) * Rugged * bump;
            }
            return d;
        }
    }

    public class Baked
    {
        public Vector3[] Pos, Nrm;
        public Vector3[] Col;
        public int[] Idx;
        public byte[] BoneIds;     // 4 per vertex
        public float[] Weights;    // 4 per vertex
    }

    /// <summary>Meshes the model with surface nets at the given cell size, then computes normals, colours and bone weights.</summary>
    public static Baked Bake(Model m, float cell, float weightBlend = 1.5f, int maxVerts = 62000)
    {
        for (int attempt = 0; attempt < 6; attempt++)
        {
            var b = BakeOnce(m, cell, weightBlend);
            if (b.Pos.Length <= maxVerts) return b;
            cell *= 1.12f;
        }
        return BakeOnce(m, cell, weightBlend);
    }

    static Baked BakeOnce(Model m, float cell, float weightBlend)
    {
        var mn = m.BoundsMin - new Vector3(cell * 2);
        var mx = m.BoundsMax + new Vector3(cell * 2);
        int nx = (int)MathF.Ceiling((mx.X - mn.X) / cell) + 1;
        int ny = (int)MathF.Ceiling((mx.Y - mn.Y) / cell) + 1;
        int nz = (int)MathF.Ceiling((mx.Z - mn.Z) / cell) + 1;
        var f = new float[nx * ny * nz];
        int I(int x, int y, int z) => (z * ny + y) * nx + x;
        Parallel.For(0, nz, z =>
        {
            for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                    f[I(x, y, z)] = m.Eval(mn + new Vector3(x, y, z) * cell);
        });

        // one vertex per cell that straddles the surface
        int cx = nx - 1, cy = ny - 1, cz = nz - 1;
        var cellVert = new int[cx * cy * cz];
        Array.Fill(cellVert, -1);
        var pos = new List<Vector3>();
        int[,] edges = { { 0, 1 }, { 2, 3 }, { 4, 5 }, { 6, 7 }, { 0, 2 }, { 1, 3 }, { 4, 6 }, { 5, 7 }, { 0, 4 }, { 1, 5 }, { 2, 6 }, { 3, 7 } };
        var corner = new float[8];
        for (int z = 0; z < cz; z++)
            for (int y = 0; y < cy; y++)
                for (int x = 0; x < cx; x++)
                {
                    int inside = 0;
                    for (int c = 0; c < 8; c++)
                    {
                        corner[c] = f[I(x + (c & 1), y + ((c >> 1) & 1), z + ((c >> 2) & 1))];
                        if (corner[c] < 0) inside++;
                    }
                    if (inside == 0 || inside == 8) continue;
                    var acc = Vector3.Zero; int n = 0;
                    for (int e = 0; e < 12; e++)
                    {
                        int a = edges[e, 0], bb = edges[e, 1];
                        float fa = corner[a], fb = corner[bb];
                        if ((fa < 0) == (fb < 0)) continue;
                        float t = fa / (fa - fb);
                        var pa = new Vector3(a & 1, (a >> 1) & 1, (a >> 2) & 1);
                        var pb = new Vector3(bb & 1, (bb >> 1) & 1, (bb >> 2) & 1);
                        acc += Vector3.Lerp(pa, pb, t); n++;
                    }
                    cellVert[(z * cy + y) * cx + x] = pos.Count;
                    pos.Add(mn + (new Vector3(x, y, z) + acc / n) * cell);
                }

        var idx = new List<int>();
        int CV(int x, int y, int z) => (x < 0 || y < 0 || z < 0 || x >= cx || y >= cy || z >= cz) ? -1 : cellVert[(z * cy + y) * cx + x];
        void Quad(int a, int b, int c, int d, bool flip)
        {
            if (a < 0 || b < 0 || c < 0 || d < 0) return;
            if (flip) { idx.Add(a); idx.Add(c); idx.Add(b); idx.Add(a); idx.Add(d); idx.Add(c); }
            else { idx.Add(a); idx.Add(b); idx.Add(c); idx.Add(a); idx.Add(c); idx.Add(d); }
        }
        for (int z = 0; z < nz; z++)
            for (int y = 0; y < ny; y++)
                for (int x = 0; x < nx; x++)
                {
                    float v0 = f[I(x, y, z)];
                    if (x + 1 < nx && y > 0 && z > 0)
                    {
                        float v1 = f[I(x + 1, y, z)];
                        if ((v0 < 0) != (v1 < 0))
                            Quad(CV(x, y - 1, z - 1), CV(x, y, z - 1), CV(x, y, z), CV(x, y - 1, z), v0 < 0);
                    }
                    if (y + 1 < ny && x > 0 && z > 0)
                    {
                        float v1 = f[I(x, y + 1, z)];
                        if ((v0 < 0) != (v1 < 0))
                            Quad(CV(x - 1, y, z - 1), CV(x - 1, y, z), CV(x, y, z), CV(x, y, z - 1), v0 < 0);
                    }
                    if (z + 1 < nz && x > 0 && y > 0)
                    {
                        float v1 = f[I(x, y, z + 1)];
                        if ((v0 < 0) != (v1 < 0))
                            Quad(CV(x - 1, y - 1, z), CV(x, y - 1, z), CV(x, y, z), CV(x - 1, y, z), v0 < 0);
                    }
                }

        var P = pos.ToArray();
        var N = new Vector3[P.Length];
        float h = cell * 0.35f;
        // project onto the surface and take the gradient as the normal
        Parallel.For(0, P.Length, i =>
        {
            var p = P[i];
            for (int it = 0; it < 2; it++)
            {
                var g = Grad(m, p, h);
                float d = m.Eval(p);
                float gl = g.LengthSquared();
                if (gl > 1e-8f) p -= g * (d / gl) * 0.8f;
            }
            P[i] = p;
            var gn = Grad(m, p, h);
            N[i] = gn.LengthSquared() > 1e-10f ? Vector3.Normalize(gn) : Vector3.UnitY;
        });

        // fix winding so every triangle faces along its normals
        var ix = idx.ToArray();
        for (int t = 0; t < ix.Length; t += 3)
        {
            var a = P[ix[t]]; var b2 = P[ix[t + 1]]; var c2 = P[ix[t + 2]];
            var fn = Vector3.Cross(b2 - a, c2 - a);
            if (Vector3.Dot(fn, N[ix[t]] + N[ix[t + 1]] + N[ix[t + 2]]) < 0) (ix[t + 1], ix[t + 2]) = (ix[t + 2], ix[t + 1]);
        }

        // colour and skin weights from the nearest primitives
        var col = new Vector3[P.Length];
        var bones = new byte[P.Length * 4];
        var wts = new float[P.Length * 4];
        Parallel.For(0, P.Length, i =>
        {
            Span<float> best = stackalloc float[64];
            for (int k = 0; k < 64; k++) best[k] = 1e9f;
            float cw = 0; var cs = Vector3.Zero; float dmin = 1e9f;
            foreach (var pr in m.Prims) if (!pr.Carve) dmin = MathF.Min(dmin, PrimDist(pr, P[i]));
            foreach (var pr in m.Prims)
            {
                if (pr.Carve) continue;
                float d = PrimDist(pr, P[i]);
                if (pr.Bone < 64) best[pr.Bone] = MathF.Min(best[pr.Bone], d);
                float w = MathF.Exp(-MathF.Max(0, d - dmin) / 0.35f);
                cs += pr.Col * w; cw += w;
            }
            col[i] = cw > 0 ? cs / cw : Vector3.One;
            // top 4 bones
            Span<int> ids = stackalloc int[4]; Span<float> ws = stackalloc float[4];
            for (int k = 0; k < 4; k++) { ids[k] = 0; ws[k] = 0; }
            for (int bIdx = 0; bIdx < 64; bIdx++)
            {
                if (best[bIdx] > 1e8f) continue;
                float w = MathF.Exp(-MathF.Max(0, best[bIdx] - dmin) / weightBlend);
                if (w < 0.01f) continue;
                int slot = -1; float lo = 1e9f;
                for (int k = 0; k < 4; k++) if (ws[k] < lo) { lo = ws[k]; slot = k; }
                if (w > lo) { ws[slot] = w; ids[slot] = bIdx; }
            }
            float sum = ws[0] + ws[1] + ws[2] + ws[3];
            if (sum <= 0) { ws[0] = 1; sum = 1; }
            for (int k = 0; k < 4; k++) { bones[i * 4 + k] = (byte)ids[k]; wts[i * 4 + k] = ws[k] / sum; }
        });

        return new Baked { Pos = P, Nrm = N, Col = col, Idx = ix, BoneIds = bones, Weights = wts };
    }

    static Vector3 Grad(Model m, Vector3 p, float h)
        => new Vector3(m.Eval(p + new Vector3(h, 0, 0)) - m.Eval(p - new Vector3(h, 0, 0)),
                       m.Eval(p + new Vector3(0, h, 0)) - m.Eval(p - new Vector3(0, h, 0)),
                       m.Eval(p + new Vector3(0, 0, h)) - m.Eval(p - new Vector3(0, 0, h))) / (2 * h);

    /// <summary>Uploads a baked model as a static GPU mesh (colours in the vertex colour channel).</summary>
    public static Raylib_cs.Mesh ToMesh(Baked b, bool dynamic = false)
    {
        var v = new float[b.Pos.Length * 3]; var n = new float[b.Pos.Length * 3]; var c = new byte[b.Pos.Length * 4];
        for (int i = 0; i < b.Pos.Length; i++)
        {
            v[i * 3] = b.Pos[i].X; v[i * 3 + 1] = b.Pos[i].Y; v[i * 3 + 2] = b.Pos[i].Z;
            n[i * 3] = b.Nrm[i].X; n[i * 3 + 1] = b.Nrm[i].Y; n[i * 3 + 2] = b.Nrm[i].Z;
            c[i * 4] = (byte)(MX.Sat(b.Col[i].X) * 255); c[i * 4 + 1] = (byte)(MX.Sat(b.Col[i].Y) * 255); c[i * 4 + 2] = (byte)(MX.Sat(b.Col[i].Z) * 255); c[i * 4 + 3] = 255;
        }
        var ix = new ushort[b.Idx.Length];
        for (int i = 0; i < ix.Length; i++) ix[i] = (ushort)b.Idx[i];
        return Renderer.BuildMesh(v, n, new float[b.Pos.Length * 2], ix, c, dynamic);
    }
}
