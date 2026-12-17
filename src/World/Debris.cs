using System.Numerics;

namespace LastTitan;

/// <summary>Tumbling physical debris. Large pieces (falling building chunks) shatter on impact.</summary>
public static class Debris
{
    struct D
    {
        public Vector3 Pos, Vel, AngVel, Size, Col;
        public Quaternion Rot;
        public float Life, Extra;
        public int Type;
        public bool Big, Settled;
    }

    const int Max = 900;
    static readonly D[] ds = new D[Max];
    static int count;
    public static int Count => count;
    public static float Gravity = 24f;
    public static Action<Vector3, float> OnBigImpact;

    public static void Clear() => count = 0;

    public static void Spawn(Vector3 pos, Vector3 vel, Vector3 size, Vector3 col, int type, float extra, bool big = false, float life = 0)
    {
        int i;
        if (count < Max) i = count++;
        else i = MX.RI(0, Max); // overwrite a random old piece
        ds[i] = new D
        {
            Pos = pos, Vel = vel, Size = size, Col = col, Type = type, Extra = extra, Big = big,
            Rot = Quaternion.CreateFromYawPitchRoll(MX.R(0, 6), MX.R(0, 6), MX.R(0, 6)),
            AngVel = MX.RUnit() * MX.R(0.5f, big ? 1.2f : 5f),
            Life = life > 0 ? life : MX.R(9f, 14f)
        };
    }

    public static void Update(float dt)
    {
        for (int i = 0; i < count; i++)
        {
            ref var d = ref ds[i];
            d.Life -= dt;
            if (d.Life <= 0) { ds[i] = ds[--count]; i--; continue; }
            if (!d.Settled)
            {
                d.Vel.Y -= Gravity * dt;
                d.Pos += d.Vel * dt;
                float w = d.AngVel.Length();
                if (w > 1e-4f) d.Rot = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(d.AngVel / w, w * dt) * d.Rot);
                float g = World.Height(d.Pos.X, d.Pos.Z);
                float half = MathF.Min(d.Size.Y, MathF.Min(d.Size.X, d.Size.Z)) * 0.45f;
                if (d.Pos.Y - half < g)
                {
                    if (g < World.WaterLevel && d.Vel.Y < -6f && d.Size.X > 3) Effects.Splash(d.Pos, d.Size.X * 0.8f);
                    if (d.Big && d.Vel.Y < -8f)
                    {
                        OnBigImpact?.Invoke(d.Pos, d.Size.Length());
                        // shatter into smaller rubble
                        for (int k = 0; k < 4; k++)
                            Spawn(d.Pos + MX.RUnit() * d.Size.X * 0.3f, MX.RUnit() * 10 + Vector3.UnitY * 12, d.Size * MX.R(0.25f, 0.4f), d.Col, d.Type, d.Extra);
                        ds[i] = ds[--count]; i--; continue;
                    }
                    d.Pos.Y = g + half;
                    if (MathF.Abs(d.Vel.Y) < 3f && d.Vel.LengthSquared() < 9f) { d.Settled = true; d.Vel = Vector3.Zero; }
                    else { d.Vel.Y = MathF.Abs(d.Vel.Y) * 0.25f; d.Vel.X *= 0.55f; d.Vel.Z *= 0.55f; d.AngVel *= 0.6f; }
                }
            }
            else if (d.Life < 2f)
            {
                d.Pos.Y -= dt * d.Size.Y * 0.5f; // sink away
            }
        }
    }

    public static void Submit(Vector3 cam, Vector3 camFwd)
    {
        for (int i = 0; i < count; i++)
        {
            ref var d = ref ds[i];
            var to = d.Pos - cam;
            float dist2 = to.LengthSquared();
            if (dist2 > 1800f * 1800f * Renderer.DrawDist * Renderer.DrawDist) continue;
            if (dist2 > 900 && Vector3.Dot(to, camFwd) < -40) continue;
            Renderer.Add(d.Big || Renderer.LowQ || d.Type == Shaders.Building && dist2 > 300 * 300 ? (int)MeshKind.Cube : Meshes.Debris, MX.Compose(d.Pos, d.Rot, d.Size), d.Col, d.Type, 0, d.Extra);
        }
    }
}
