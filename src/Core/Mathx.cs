using System.Numerics;

namespace LastTitan;

/// <summary>Small math helpers. Matrices follow raylib's layout: M_rc is row r, column c with column vectors.</summary>
public static class MX
{
    public static readonly Random Rng = new Random();
    public const float PI = MathF.PI;

    public static float R(float a, float b) => a + (float)Rng.NextDouble() * (b - a);
    public static int RI(int a, int bExclusive) => Rng.Next(a, bExclusive);
    public static bool Chance(float p) => Rng.NextDouble() < p;
    public static Vector3 RUnit()
    {
        var v = new Vector3(R(-1, 1), R(-1, 1), R(-1, 1));
        return v.LengthSquared() < 1e-4f ? Vector3.UnitY : Vector3.Normalize(v);
    }
    public static float Clamp(float v, float a, float b) => v < a ? a : (v > b ? b : v);
    public static float Sat(float v) => Clamp(v, 0, 1);
    public static float Lerp(float a, float b, float t) => a + (b - a) * t;
    public static Vector3 Lerp(Vector3 a, Vector3 b, float t) => a + (b - a) * t;
    public static float Damp(float a, float b, float rate, float dt) => Lerp(a, b, 1 - MathF.Exp(-rate * dt));
    public static Vector3 Damp(Vector3 a, Vector3 b, float rate, float dt) => Lerp(a, b, 1 - MathF.Exp(-rate * dt));
    public static float Smooth(float e0, float e1, float x) { float t = Sat((x - e0) / (e1 - e0)); return t * t * (3 - 2 * t); }
    public static float WrapAngle(float a) { while (a > PI) a -= 2 * PI; while (a < -PI) a += 2 * PI; return a; }
    public static float DampAngle(float a, float b, float rate, float dt) => a + WrapAngle(b - a) * (1 - MathF.Exp(-rate * dt));
    public static Vector3 Fwd(float yaw) => new Vector3(MathF.Sin(yaw), 0, MathF.Cos(yaw));
    public static Vector3 Right(float yaw) => new Vector3(-MathF.Cos(yaw), 0, MathF.Sin(yaw));
    public static float YawOf(Vector3 d) => MathF.Atan2(d.X, d.Z);
    public static Vector3 Flat(Vector3 v) => new Vector3(v.X, 0, v.Z);
    public static float FlatDist(Vector3 a, Vector3 b) { float dx = a.X - b.X, dz = a.Z - b.Z; return MathF.Sqrt(dx * dx + dz * dz); }
    public static Quaternion YawQ(float yaw) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
    public static Quaternion Euler(float yaw, float pitch, float roll) => Quaternion.CreateFromYawPitchRoll(yaw, pitch, roll);

    /// <summary>Rotation that maps +Y onto dir.</summary>
    public static Quaternion FromToY(Vector3 dir)
    {
        dir = Vector3.Normalize(dir);
        float d = Vector3.Dot(Vector3.UnitY, dir);
        if (d > 0.9999f) return Quaternion.Identity;
        if (d < -0.9999f) return Quaternion.CreateFromAxisAngle(Vector3.UnitX, PI);
        var axis = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, dir));
        return Quaternion.CreateFromAxisAngle(axis, MathF.Acos(d));
    }

    /// <summary>Shortest rotation taking direction a to direction b.</summary>
    public static Quaternion FromTo(Vector3 a, Vector3 b)
    {
        a = Vector3.Normalize(a); b = Vector3.Normalize(b);
        float d = Vector3.Dot(a, b);
        if (d > 0.99999f) return Quaternion.Identity;
        if (d < -0.99999f)
        {
            var ax = Vector3.Cross(Vector3.UnitX, a);
            if (ax.LengthSquared() < 1e-6f) ax = Vector3.Cross(Vector3.UnitY, a);
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(ax), PI);
        }
        var c = Vector3.Cross(a, b);
        return Quaternion.Normalize(new Quaternion(c, 1 + d));
    }

    /// <summary>Orientation whose +Y is 'up' and +Z lies along 'dir'.</summary>
    public static Quaternion Basis(Vector3 up, Vector3 dir)
    {
        var y = Vector3.Normalize(up);
        var z = dir - y * Vector3.Dot(dir, y);
        z = z.LengthSquared() < 1e-6f ? Vector3.Normalize(Vector3.Cross(y, Vector3.UnitX)) : Vector3.Normalize(z);
        var x = Vector3.Cross(y, z);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1)));
    }

    public static Quaternion RotX(float a) => Quaternion.CreateFromAxisAngle(Vector3.UnitX, a);
    public static Quaternion RotZ(float a) => Quaternion.CreateFromAxisAngle(Vector3.UnitZ, a);
    public static Quaternion RotY(float a) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, a);

    public static Matrix4x4 Compose(Vector3 pos, Quaternion q, Vector3 s)
    {
        var x = Vector3.Transform(Vector3.UnitX, q) * s.X;
        var y = Vector3.Transform(Vector3.UnitY, q) * s.Y;
        var z = Vector3.Transform(Vector3.UnitZ, q) * s.Z;
        Matrix4x4 m = default;
        m.M11 = x.X; m.M21 = x.Y; m.M31 = x.Z;
        m.M12 = y.X; m.M22 = y.Y; m.M32 = y.Z;
        m.M13 = z.X; m.M23 = z.Y; m.M33 = z.Z;
        m.M14 = pos.X; m.M24 = pos.Y; m.M34 = pos.Z;
        m.M44 = 1;
        return m;
    }

    public static Matrix4x4 Box(Vector3 pos, Vector3 s)
    {
        Matrix4x4 m = default;
        m.M11 = s.X; m.M22 = s.Y; m.M33 = s.Z;
        m.M14 = pos.X; m.M24 = pos.Y; m.M34 = pos.Z; m.M44 = 1;
        return m;
    }

    public static Matrix4x4 BoxYaw(Vector3 pos, float yaw, Vector3 s)
    {
        float c = MathF.Cos(yaw), sn = MathF.Sin(yaw);
        Matrix4x4 m = default;
        m.M11 = c * s.X; m.M31 = -sn * s.X;
        m.M22 = s.Y;
        m.M13 = sn * s.Z; m.M33 = c * s.Z;
        m.M14 = pos.X; m.M24 = pos.Y; m.M34 = pos.Z; m.M44 = 1;
        return m;
    }

    public static float Hash(float x, float y)
    {
        float h = MathF.Sin(x * 127.1f + y * 311.7f) * 43758.5453f;
        return h - MathF.Floor(h);
    }

    public static float Noise(float x, float y)
    {
        float ix = MathF.Floor(x), iy = MathF.Floor(y);
        float fx = x - ix, fy = y - iy;
        float a = Hash(ix, iy), b = Hash(ix + 1, iy), c = Hash(ix, iy + 1), d = Hash(ix + 1, iy + 1);
        float ux = fx * fx * (3 - 2 * fx), uy = fy * fy * (3 - 2 * fy);
        return Lerp(Lerp(a, b, ux), Lerp(c, d, ux), uy);
    }

    public static float Fbm(float x, float y)
    {
        float v = 0, a = 0.5f;
        for (int i = 0; i < 4; i++) { v += a * Noise(x, y); x *= 2.03f; y *= 2.03f; a *= 0.5f; }
        return v;
    }

    /// <summary>Closest distance from point p to segment ab; t returns param.</summary>
    public static float SegDist(Vector3 a, Vector3 b, Vector3 p, out float t)
    {
        var ab = b - a; float l2 = ab.LengthSquared();
        t = l2 < 1e-6f ? 0 : Sat(Vector3.Dot(p - a, ab) / l2);
        return Vector3.Distance(a + ab * t, p);
    }

    /// <summary>Ray vs axis-aligned box; returns entry distance or -1.</summary>
    public static float RayBox(Vector3 o, Vector3 d, Vector3 min, Vector3 max)
    {
        float tmin = 0, tmax = 1e9f;
        for (int i = 0; i < 3; i++)
        {
            float oi = i == 0 ? o.X : i == 1 ? o.Y : o.Z;
            float di = i == 0 ? d.X : i == 1 ? d.Y : d.Z;
            float mn = i == 0 ? min.X : i == 1 ? min.Y : min.Z;
            float mxv = i == 0 ? max.X : i == 1 ? max.Y : max.Z;
            if (MathF.Abs(di) < 1e-6f) { if (oi < mn || oi > mxv) return -1; continue; }
            float t1 = (mn - oi) / di, t2 = (mxv - oi) / di;
            if (t1 > t2) (t1, t2) = (t2, t1);
            tmin = MathF.Max(tmin, t1); tmax = MathF.Min(tmax, t2);
            if (tmin > tmax) return -1;
        }
        return tmin;
    }

    public static float RaySphere(Vector3 o, Vector3 d, Vector3 c, float r)
    {
        var oc = o - c; float b = Vector3.Dot(oc, d); float cc = oc.LengthSquared() - r * r;
        float h = b * b - cc; if (h < 0) return -1;
        h = MathF.Sqrt(h); float t = -b - h; if (t < 0) t = -b + h; return t < 0 ? -1 : t;
    }

    public static int PackRGB(float r, float g, float b)
        => ((int)(Sat(r) * 255) << 16) | ((int)(Sat(g) * 255) << 8) | (int)(Sat(b) * 255);
    public static int PackRGB(Vector3 c) => PackRGB(c.X, c.Y, c.Z);
    public static Vector3 Hex(int hex) => new Vector3(((hex >> 16) & 255) / 255f, ((hex >> 8) & 255) / 255f, (hex & 255) / 255f);
}
