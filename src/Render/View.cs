using System.Numerics;
using Raylib_cs;

namespace LastTitan;

/// <summary>Camera frustum test used to skip everything outside the view (with a margin so nearby shadow casters stay).</summary>
public static class View
{
    static Vector3 pos, f, r, u;
    static float tanH, tanW, secH, secW;

    public static void Set(Camera3D cam, float aspect)
    {
        pos = cam.Position;
        f = Vector3.Normalize(cam.Target - cam.Position);
        r = Vector3.Normalize(Vector3.Cross(f, cam.Up));
        u = Vector3.Cross(r, f);
        tanH = MathF.Tan(cam.FovY * 0.5f * MathF.PI / 180f) * 1.22f;
        tanW = tanH * aspect;
        secH = MathF.Sqrt(1 + tanH * tanH);
        secW = MathF.Sqrt(1 + tanW * tanW);
    }

    public static bool Visible(Vector3 c, float radius)
    {
        var v = c - pos;
        float z = Vector3.Dot(v, f);
        radius += 30f;
        if (z < -radius) return false;
        float x = MathF.Abs(Vector3.Dot(v, r)), y = MathF.Abs(Vector3.Dot(v, u));
        if (x - radius * secW > z * tanW) return false;
        if (y - radius * secH > z * tanH) return false;
        return true;
    }
}

/// <summary>Keeps the frame rate at the target by scaling render resolution and draw distance on the fly.</summary>
public static class Adaptive
{
    public static bool Enabled = true;
    public static float Scale = 1f;      // multiplies the preset render scale
    public static float Dist = 1f;       // multiplies the preset draw distance
    static float ema = 1f / 60f, timer;

    public static void Update(float rawDt, int targetFps)
    {
        if (!Enabled) { Scale = 1; Dist = 1; return; }
        rawDt = MathF.Min(rawDt, 0.25f);
        ema += (rawDt - ema) * 0.08f;
        timer += rawDt;
        if (timer < 0.35f) return;
        timer = 0;
        float target = 1f / Math.Max(30, targetFps);
        if (ema > target * 1.12f)
        {
            // too slow: first lower the resolution, then the draw distance
            if (Scale > 0.5f) Scale = MathF.Max(0.5f, Scale - 0.07f);
            else Dist = MathF.Max(0.45f, Dist - 0.08f);
        }
        else if (ema < target * 0.82f)
        {
            if (Dist < 1f) Dist = MathF.Min(1f, Dist + 0.05f);
            else Scale = MathF.Min(1f, Scale + 0.04f);
        }
    }
}
