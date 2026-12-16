using System.Numerics;
using Raylib_cs;

namespace LastTitan;

/// <summary>Third-person orbit camera with trauma shake, FOV kicks and scripted cinematic shots.</summary>
public static class CameraRig
{
    public static float Yaw, Pitch = 0.18f;
    public static float Trauma;
    public static float AberrationAmt;
    public static float ShakeMul = 1f;
    public static float BaseFov = 62f;
    public static Camera3D Cam = new() { Up = Vector3.UnitY, FovY = 62, Projection = CameraProjection.Perspective };
    public static Vector3 Forward = Vector3.UnitZ, Right = Vector3.UnitX;
    static Vector3 smTarget, smPos;
    static float fov = 62, distK = 1, t, letter, collDist = -1;
    static bool init;

    // cinematic
    static Vector3 cineFocus, cineFrom;
    static float cineT, cineDur;
    public static bool InCinematic => cineT > 0;
    public static float Letterbox => letter;

    public static void Shake(float a) => Trauma = MathF.Min(1.4f, Trauma + a * 0.45f);
    public static void ShakeAt(Vector3 p, float a)
    {
        float d = Vector3.Distance(p, smTarget);
        Shake(a * MX.Sat(1.2f - d / 600f));
    }
    public static void Aberration(float a) => AberrationAmt = MathF.Max(AberrationAmt, a);

    public static void Cinematic(Vector3 focus, Vector3 from, float dur) { cineFocus = focus; cineFrom = from; cineT = dur; cineDur = dur; }
    public static void EndCinematic() => cineT = 0;
    public static void Reset() { init = false; cineT = 0; Trauma = 0; AberrationAmt = 0; collDist = -1; }

    public static void Update(float dt, PlayerTitan p, bool input, Settings s, Vector3? lookFocus = null)
    {
        t += dt;
        ShakeMul = s.CameraShake;
        BaseFov = s.Fov;
        if (input && !InCinematic)
        {
            var md = GameInput.Look();
            Yaw -= md.X * 0.0026f * s.MouseSensitivity;
            Pitch += md.Y * 0.0022f * s.MouseSensitivity * (s.InvertY ? -1 : 1);
            Pitch = MX.Clamp(Pitch, -0.3f, 1.15f);
        }

        float h = p.Height;
        bool breath = p.Breath is BreathState.Charging or BreathState.Firing;
        distK = MX.Damp(distK, (p.Sprinting ? 1.12f : 1f) * (breath ? 0.88f : 1f), 3, dt);
        float dist = h * 1.85f * distK;
        var fwd = MX.Fwd(Yaw);
        var right = MX.Right(Yaw);
        var target = p.Pos + Vector3.UnitY * h * 0.8f + right * h * (breath ? 0.22f : 0.12f);
        if (p.Dead) target = p.Pos + Vector3.UnitY * h * 0.3f;
        var offset = new Vector3(-MathF.Sin(Yaw) * MathF.Cos(Pitch), MathF.Sin(Pitch), -MathF.Cos(Yaw) * MathF.Cos(Pitch)) * dist;
        // pull the camera in front of buildings that block the view
        {
            float full = offset.Length();
            var dirC = offset / full;
            float skip = p.Radius * 1.4f;
            float allowed = full;
            float hitT = World.Raycast(target + dirC * skip, dirC, full - skip, out bool hit);
            if (hit) allowed = MathF.Max(skip + hitT - 6f, h * 0.55f);
            if (collDist < 0) collDist = allowed;
            collDist = allowed < collDist ? MX.Damp(collDist, allowed, 18, dt) : MX.Damp(collDist, allowed, 2.5f, dt);
            offset = dirC * collDist;
        }
        var pos = target + offset;
        float gy = World.Height(pos.X, pos.Z) + 6;
        if (pos.Y < gy) pos.Y = gy;
        if (pos.Y < World.WaterLevel + 4) pos.Y = World.WaterLevel + 4;
        if (lookFocus.HasValue) target = Vector3.Lerp(target, lookFocus.Value, 0.0f);

        if (!init) { smTarget = target; smPos = pos; init = true; }
        smTarget = MX.Damp(smTarget, target, 9, dt);
        smPos = MX.Damp(smPos, pos, 12, dt);

        var camPos = smPos; var camTarget = smTarget;

        // cinematic shot
        if (cineT > 0)
        {
            cineT -= dt;
            float k = cineT / cineDur;
            float blend = MX.Smooth(0, 0.15f, k) * MX.Smooth(1, 0.9f, k);
            var orbit = cineFrom + new Vector3(MathF.Sin(t * 0.15f), 0, MathF.Cos(t * 0.15f)) * 10;
            camPos = Vector3.Lerp(camPos, orbit, blend);
            camTarget = Vector3.Lerp(camTarget, cineFocus, blend);
            letter = MX.Damp(letter, 1, 4, dt);
        }
        else letter = MX.Damp(letter, p.Dead ? 1 : 0, 3, dt);

        // shake
        Trauma = MathF.Max(0, Trauma - dt * 1.1f);
        float sh = Trauma * Trauma * ShakeMul;
        var shake = new Vector3(MX.Noise(t * 22, 1) - 0.5f, MX.Noise(t * 22, 9) - 0.5f, MX.Noise(t * 22, 17) - 0.5f) * sh * 7f;
        float roll = (MX.Noise(t * 15, 33) - 0.5f) * sh * 0.08f;
        camPos += shake; camTarget += shake * 0.6f;

        var f = Vector3.Normalize(camTarget - camPos);
        var r = Vector3.Normalize(Vector3.Cross(f, Vector3.UnitY));
        var up = Vector3.Normalize(Vector3.Cross(r, f));
        up = Vector3.Normalize(up + r * roll);

        float firing = p.Breath == BreathState.Firing ? 1 : 0;
        float targetFov = BaseFov + (p.Sprinting ? 7 : 0) + firing * 6 + AberrationAmt * 4;
        fov = MX.Damp(fov, targetFov, 4, dt);
        AberrationAmt = MathF.Max(0, AberrationAmt - dt * 1.2f);

        Cam.Position = camPos; Cam.Target = camTarget; Cam.Up = up; Cam.FovY = fov;
        Forward = f; Right = MX.Right(Yaw);
        Sfx.Listener = camPos; Sfx.ListenerRight = -r;
    }

    /// <summary>Simple slow orbit for menus.</summary>
    public static void Orbit(float dt, Vector3 center, float radius, float height, float speed)
    {
        t += dt;
        float a = t * speed;
        Cam.Position = center + new Vector3(MathF.Sin(a) * radius, height, MathF.Cos(a) * radius);
        Cam.Target = center;
        Cam.Up = Vector3.UnitY;
        Cam.FovY = 50;
        letter = 0;
        Forward = Vector3.Normalize(Cam.Target - Cam.Position);
        Sfx.Listener = Cam.Position;
        init = false;
    }

    public static void SetStatic(Vector3 pos, Vector3 target, float fovy)
    {
        Cam.Position = pos; Cam.Target = target; Cam.Up = Vector3.UnitY; Cam.FovY = fovy; letter = 0;
        Forward = Vector3.Normalize(target - pos);
        Sfx.Listener = pos;
        init = false;
    }
}
