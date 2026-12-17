using System.Numerics;
using Raylib_cs;

namespace LastTitan;

/// <summary>Bone layout of the quadruped rival titans (facing +Z, feet at y = 0).</summary>
public static class QB
{
    public const int Pelvis = 0, Torso = 1, Chest = 2, Neck = 3, Head = 4, Jaw = 5;
    public const int FLUp = 6, FRUp = 9, HLUp = 12, HRUp = 15;   // each leg: up, low, foot
    public const int Tail0 = 18, TailN = 6, Count = 24;
    public static readonly int[] LegUp = { FLUp, FRUp, HLUp, HRUp };
}

public class QuadSpec
{
    public Vector3[] Heads = new Vector3[QB.Count];
    public Vector3 TailTip;
    public float[] UpLen = new float[4], LowLen = new float[4];
    public readonly List<(int bone, Vector3 pos, Vector3 dir, float size)> Crystals = new();
    public Vector3[] Eyes = new Vector3[2];
    public Vector3 Mouth;
    public SkinnedModel Model;

    static readonly Dictionary<string, QuadSpec> cache = new();

    public static QuadSpec Get(EnemyDef d)
    {
        string key = d.Name;
        if (cache.TryGetValue(key, out var s)) return s;
        s = Build(d);
        cache[key] = s;
        return s;
    }

    /// <summary>CPU-only prebake (worker thread).</summary>
    public static void Prebake(EnemyDef d) => Build(d, false);

    static QuadSpec Build(EnemyDef d, bool gpu = true)
    {
        var q = new QuadSpec();
        var H = q.Heads;
        H[QB.Pelvis] = new(0, 22, -14); H[QB.Torso] = new(0, 23, 0); H[QB.Chest] = new(0, 25, 14);
        H[QB.Neck] = new(0, 25, 23); H[QB.Head] = new(0, 23, 32); H[QB.Jaw] = new(0, 20.5f, 33);
        void Leg(int up, float x, float z, bool front)
        {
            H[up] = new(x, front ? 21 : 21, z);
            H[up + 1] = new(x * 1.3f, 11, z + (front ? -3 : 4));
            H[up + 2] = new(x * 1.3f, 3.2f, z + (front ? 1 : -2));
        }
        Leg(QB.FLUp, 11, 16, true); Leg(QB.FRUp, -11, 16, true); Leg(QB.HLUp, 11, -14, false); Leg(QB.HRUp, -11, -14, false);
        if (d.Style == 2) { H[QB.Neck] = new(0, 26, 25); H[QB.Head] = new(0, 25, 36); H[QB.Jaw] = new(0, 22.5f, 37); }
        if (d.Style == 3)
        {
            // primal ape: upright knuckle-walker with huge arms
            H[QB.Pelvis] = new(0, 24, -10); H[QB.Torso] = new(0, 32, -2); H[QB.Chest] = new(0, 40, 6);
            H[QB.Neck] = new(0, 45, 10); H[QB.Head] = new(0, 48, 15); H[QB.Jaw] = new(0, 45, 17);
            foreach (var (up, sx) in new[] { (QB.FLUp, 1f), (QB.FRUp, -1f) })
            { H[up] = new(sx * 14, 42, 7); H[up + 1] = new(sx * 19, 26, 10); H[up + 2] = new(sx * 18, 4, 13); }
            foreach (var (up, sx) in new[] { (QB.HLUp, 1f), (QB.HRUp, -1f) })
            { H[up] = new(sx * 9, 22, -10); H[up + 1] = new(sx * 11, 12, -4); H[up + 2] = new(sx * 11, 3.2f, -9); }
        }
        for (int i = 0; i < 4; i++)
        {
            int up = QB.LegUp[i];
            q.UpLen[i] = (H[up + 1] - H[up]).Length();
            q.LowLen[i] = (H[up + 2] - H[up + 1]).Length();
        }
        float tl = d.Style == 2 ? 1.25f : 1f;
        for (int i = 0; i < QB.TailN; i++) H[QB.Tail0 + i] = d.Style == 3 ? new Vector3(0, 22, -14 - i * 0.6f) : TailJoint(i) * new Vector3(1, 1, tl);
        q.TailTip = d.Style == 3 ? new Vector3(0, 22, -18) : TailJoint(QB.TailN) * new Vector3(1, 1, tl);
        q.Eyes[0] = H[QB.Head] + (d.Style == 3 ? new Vector3(2.4f, 1.4f, 5.2f) : new Vector3(3.5f, 1.4f, 5.4f));
        q.Eyes[1] = H[QB.Head] + (d.Style == 3 ? new Vector3(-2.4f, 1.4f, 5.2f) : new Vector3(-3.5f, 1.4f, 5.4f));
        q.Mouth = H[QB.Head] + (d.Style == 3 ? new Vector3(0, -3, 8) : new Vector3(0, -2.5f, 14));

        // crystal growths along the back and tail (seeded per titan)
        var r = new Random(d.Name.GetHashCode());
        float R() => (float)r.NextDouble();
        int crystals = d.Style switch { 1 => 30, 2 => 16, 3 => 0, _ => 22 };
        for (int i = 0; i < crystals; i++)
        {
            float z = -22 + R() * 42, x = (R() * 2 - 1) * 9;
            int bone = z > 8 ? QB.Chest : z > -6 ? QB.Torso : QB.Pelvis;
            float y = 33 - MathF.Abs(x) * 0.45f - MathF.Abs(z - 4) * 0.12f;
            var dir = Vector3.Normalize(new Vector3(x * 0.06f, 1, (R() - 0.6f) * 0.6f));
            q.Crystals.Add((bone, new Vector3(x, y, z), dir, 0.8f + R() * 1.1f));
        }
        for (int i = 0; i < (d.Style == 3 ? 0 : 5); i++)
        {
            var tj = Vector3.Lerp(TailJoint(i), TailJoint(i + 1), 0.5f);
            q.Crystals.Add((QB.Tail0 + i, tj + new Vector3(0, TailR(i) * 0.85f, 0), Vector3.Normalize(new Vector3(0, 1, -0.4f)), 0.9f - i * 0.12f));
        }
        var club = q.TailTip;
        for (int i = 0; i < (d.Style == 3 ? 0 : 5); i++)
        {
            float a = i * 1.256f;
            q.Crystals.Add((QB.Tail0 + QB.TailN - 1, club + new Vector3(MathF.Cos(a) * 4, 3 + MathF.Sin(a) * 2, 0), Vector3.Normalize(new Vector3(MathF.Cos(a), 0.6f + MathF.Sin(a) * 0.4f, -0.3f)), 0.7f));
        }

        var data = TitanShapes.LoadOrBakeData("enemy_" + d.Name.ToLowerInvariant() + TitanShapes.Lod, () => MeshBaker.Bake(Sculpt(d, q), 0.42f * TitanShapes.CellMul, 1.8f));
        if (gpu) q.Model = new SkinnedModel(data, H);
        return q;
    }

    static Vector3 TailJoint(int i) => new(0, 20 - i * 2.0f, -26 - i * 7.2f);
    static float TailR(float i) => MX.Lerp(8.5f, 3.2f, i / QB.TailN);

    static MeshBaker.Model SculptApe(EnemyDef d, QuadSpec q)
    {
        var m = new MeshBaker.Model { BumpScale = 2.6f };
        var H = q.Heads;
        var F = d.Skin;                                  // fur
        var Sk = new Vector3(0.32f, 0.25f, 0.21f);       // face, chest and hands
        var hd = H[QB.Head];
        // torso: huge chest and shoulders, narrow hips
        m.Ellipsoid(QB.Pelvis, H[QB.Pelvis], new(10, 9, 9), F, 3f, null, 1.5f);
        m.Ellipsoid(QB.Torso, H[QB.Torso] + new Vector3(0, 0, 1), new(12, 11, 10), F, 4f, null, 1.5f);
        m.Ellipsoid(QB.Chest, H[QB.Chest], new(17, 12, 11), F, 4f, null, 1.5f);
        m.Ellipsoid(QB.Chest, H[QB.Chest] + new Vector3(0, 6, -4), new(14, 7, 9), F, 3f, null, 1.5f);      // trapezius hump
        foreach (float sx in new[] { -1f, 1f })
            m.Ellipsoid(QB.Chest, H[QB.Chest] + new Vector3(sx * 6, -1, 6), new(6.5f, 6.5f, 4), Sk, 2f, null, 0.4f);  // pecs
        m.Ellipsoid(QB.Torso, H[QB.Torso] + new Vector3(0, -1, 7), new(8, 9, 4), Sk * 0.9f, 2.5f, null, 0.4f);     // belly skin
        // head: crest, brow ridge, muzzle, jaw, ears
        m.Cone(QB.Neck, H[QB.Neck] + new Vector3(0, -2, -2), hd + new Vector3(0, -1, -1), 8.5f, 6.8f, F, 3f, 1.5f);
        m.Ellipsoid(QB.Head, hd + new Vector3(0, 1, 0), new(6.5f, 6.8f, 6.5f), F, 2f, null, 1.5f);
        m.Ellipsoid(QB.Head, hd + new Vector3(0, 6, -1.5f), new(1.6f, 3.2f, 5.5f), F, 1.6f, null, 1.5f);           // sagittal crest
        m.Ellipsoid(QB.Head, hd + new Vector3(0, 2.4f, 4.8f), new(6.6f, 1.6f, 2.4f), Sk * 0.8f, 1.2f, null, 0.3f); // brow ridge
        m.Ellipsoid(QB.Head, hd + new Vector3(0, -1.2f, 5.6f), new(5.0f, 3.8f, 4.4f), Sk, 1.6f, null, 0.3f);       // muzzle
        m.Ellipsoid(QB.Jaw, H[QB.Jaw] + new Vector3(0, -1, 3.2f), new(4.6f, 2.4f, 4.2f), Sk * 0.9f, 1.4f, null, 0.3f);
        m.Carve(QB.Head, hd + new Vector3(0, -2.6f, 7.2f), new(3.8f, 0.45f, 3.5f), 0.35f);
        m.Carve(QB.Head, q.Eyes[0], new(1.0f, 0.75f, 0.9f), 0.35f);
        m.Carve(QB.Head, q.Eyes[1], new(1.0f, 0.75f, 0.9f), 0.35f);
        m.Carve(QB.Head, hd + new Vector3(1.1f, 0.4f, 9.6f), new(0.7f, 0.6f, 0.6f), 0.3f);
        m.Carve(QB.Head, hd + new Vector3(-1.1f, 0.4f, 9.6f), new(0.7f, 0.6f, 0.6f), 0.3f);
        foreach (float sx in new[] { -1f, 1f })
        {
            m.Ellipsoid(QB.Head, hd + new Vector3(sx * 6.4f, 1.6f, 0), new(1.1f, 1.8f, 1.0f), Sk, 0.8f, null, 0.2f);  // ears
            for (int i = 0; i < 2; i++)                                                                                // fangs
                m.Cone(QB.Head, hd + new Vector3(sx * (2.4f - i), -2.4f, 7 + i), hd + new Vector3(sx * (2.4f - i), -4.4f, 7.2f + i), 0.55f, 0.06f, new Vector3(0.8f, 0.75f, 0.65f), 0.2f, 0);
        }
        // arms: massive shoulders and forearms, knuckles
        foreach (var (up, sx) in new[] { (QB.FLUp, 1f), (QB.FRUp, -1f) })
        {
            m.Ellipsoid(up, H[up], new(8.5f, 8.5f, 8.5f), F, 3.5f, null, 1.5f);
            m.Cone(up, H[up], H[up + 1], 6.8f, 5.2f, F, 2.5f, 1.5f);
            m.Ellipsoid(up, Vector3.Lerp(H[up], H[up + 1], 0.45f), new(6.6f, 7.5f, 6.6f), F, 2.5f, null, 1.5f);
            m.Cone(up + 1, H[up + 1], H[up + 2], 5.6f, 4.4f, F, 2f, 1.5f);
            m.Ellipsoid(up + 1, Vector3.Lerp(H[up + 1], H[up + 2], 0.3f), new(5.6f, 6.5f, 5.8f), F, 2f, null, 1.5f);
            var hand = H[up + 2];
            m.Ellipsoid(up + 2, hand + new Vector3(0, -0.6f, 1.2f), new(4.8f, 3.2f, 5.0f), Sk * 0.7f, 1.4f, null, 0.3f);
            for (int k = 0; k < 4; k++)
                m.Ellipsoid(up + 2, hand + new Vector3((k - 1.5f) * 2.2f, -2.4f, 4.4f), new(1.3f, 1.2f, 1.5f), Sk * 0.65f, 0.6f, null, 0.2f);
        }
        foreach (var (up, sx) in new[] { (QB.HLUp, 1f), (QB.HRUp, -1f) })
        {
            m.Cone(up, H[up], H[up + 1], 6.6f, 5.0f, F, 3f, 1.5f);
            m.Cone(up + 1, H[up + 1], H[up + 2], 4.8f, 3.8f, F, 2f, 1.5f);
            m.Ellipsoid(up + 2, H[up + 2] + new Vector3(0, -1.5f, 2.5f), new(4.6f, 2.4f, 7), Sk * 0.7f, 1.6f, null, 0.3f);
        }
        m.Prepare();
        return m;
    }

    static MeshBaker.Model Sculpt(EnemyDef d, QuadSpec q)
    {
        if (d.Style == 3) return SculptApe(d, q);
        var m = new MeshBaker.Model { BumpScale = 1.6f };
        var H = q.Heads;
        var S = d.Skin; var Bl = d.Skin * 1.6f; var Arm = d.Skin * 0.75f; var Iv = new Vector3(0.75f, 0.7f, 0.6f);
        float wf = d.Style == 1 ? 1.18f : d.Style == 2 ? 0.82f : 1f;   // body width
        float hornK = d.Style == 1 ? 1.6f : d.Style == 2 ? 0.7f : 1f;
        // body
        m.Ellipsoid(QB.Pelvis, new(0, 21, -13), new(11, 10, 13), S, 3f);
        m.Ellipsoid(QB.Torso, new(0, 22.5f, 0), new(13 * wf, 12, 15), S, 4f);
        m.Ellipsoid(QB.Chest, new(0, 25, 13), new(14, 13.5f, 12), S, 4f);
        m.Ellipsoid(QB.Torso, new(0, 15, 2), new(10, 6, 20), Bl, 3f, null, 0.4f);
        // armour osteoderms along the back
        for (int i = 0; i < 9; i++)
        {
            float z = -22 + i * 5.5f;
            int bone = z > 8 ? QB.Chest : z > -6 ? QB.Torso : QB.Pelvis;
            float y = 31.5f - MathF.Abs(z - 4) * 0.12f;
            m.Ellipsoid(bone, new(0, y, z), new(6.5f, 1.6f, 3.0f), Arm, 0.9f, null, 0.2f);
            m.Ellipsoid(bone, new(7.5f, y - 3.2f, z + 0.8f), new(4.0f, 1.4f, 2.6f), Arm, 0.9f, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -0.5f), 0.2f);
            m.Ellipsoid(bone, new(-7.5f, y - 3.2f, z + 0.8f), new(4.0f, 1.4f, 2.6f), Arm, 0.9f, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.5f), 0.2f);
        }
        // neck & head
        m.Cone(QB.Neck, new(0, 26, 19), H[QB.Head] + new Vector3(0, 1, -3), 8.5f * wf, 6.5f, S, 3f);
        var hd = H[QB.Head];
        m.Ellipsoid(QB.Head, hd + new Vector3(0, 0.5f, 1), new(5.8f, 4.6f, 7.2f), S, 2f);
        m.Cone(QB.Head, hd + new Vector3(0, -0.4f, 4), hd + new Vector3(0, -1.8f, 14.5f), 4.3f, 2.4f, S, 1.4f);
        m.Ellipsoid(QB.Head, hd + new Vector3(0, 3.4f, 2), new(4.5f, 1.6f, 6), Arm, 1.2f, null, 0.2f);
        m.Ellipsoid(QB.Jaw, H[QB.Jaw] + new Vector3(0, -1.2f, 5.5f), new(4.6f, 1.9f, 8.0f), Bl, 1.3f, null, 0.4f);
        m.Carve(QB.Head, hd + new Vector3(0, -2.6f, 8.5f), new(4.2f, 0.5f, 7.5f), 0.4f);
        m.Carve(QB.Head, q.Eyes[0], new(1.1f, 0.8f, 1.2f), 0.4f);
        m.Carve(QB.Head, q.Eyes[1], new(1.1f, 0.8f, 1.2f), 0.4f);
        foreach (float sx in new[] { -1f, 1f })
        {
            // swept-back horns
            var hb = hd + new Vector3(sx * 4.6f, 3.2f, 0);
            m.Cone(QB.Head, hb, hb + new Vector3(sx * 3.2f, 4.5f, -5.5f) * hornK, 1.9f * MathF.Sqrt(hornK), 1.1f, Iv, 0.6f, 0);
            m.Cone(QB.Head, hb + new Vector3(sx * 3.2f, 4.5f, -5.5f), hb + new Vector3(sx * 4.2f, 9f, -12f), 1.1f, 0.1f, Iv, 0.3f, 0);
            // tusks
            var tb = H[QB.Jaw] + new Vector3(sx * 3.6f, -0.5f, 7.5f);
            m.Cone(QB.Jaw, tb, tb + new Vector3(sx * 1.8f, 4.5f, 4.0f), 1.1f, 0.08f, Iv, 0.4f, 0);
            // teeth
            for (int i = 0; i < 4; i++)
                m.Cone(QB.Head, hd + new Vector3(sx * (2.8f - i * 0.4f), -2.2f, 6 + i * 1.6f), hd + new Vector3(sx * (2.8f - i * 0.4f), -3.6f, 6.3f + i * 1.6f), 0.5f, 0.06f, Iv, 0.2f, 0);
        }
        // legs
        for (int l = 0; l < 4; l++)
        {
            int up = QB.LegUp[l];
            bool front = l < 2;
            float sx = l % 2 == 0 ? 1 : -1;
            m.Ellipsoid(up, H[up] + new Vector3(sx * 1, 0, 0), new(7, 8, 8), S, 3f);
            m.Cone(up, H[up], H[up + 1], 6.2f, 4.6f, S, 2.4f);
            m.Cone(up + 1, H[up + 1], H[up + 2], 4.6f, 3.6f, S, 1.8f);
            m.Ellipsoid(up + 2, H[up + 2] + new Vector3(0, -1.6f, 1.5f), new(5.2f, 2.4f, 6), S, 1.6f);
            for (int c = -1; c <= 1; c++)
            {
                var cb = H[up + 2] + new Vector3(c * 2.6f, -2.6f, 6.2f);
                m.Cone(up + 2, cb, cb + new Vector3(c * 0.6f, -0.6f, 3.2f), 1.1f, 0.08f, Iv, 0.3f, 0);
            }
            if (front) m.Ellipsoid(up, H[up] + new Vector3(sx * 3, 4, 2), new(5, 2, 5), Arm, 1f, null, 0.2f);
        }
        // tail and club
        for (int i = 0; i < QB.TailN; i++)
            m.Cone(QB.Tail0 + i, TailJoint(i), TailJoint(i + 1), TailR(i), TailR(i + 1), S, 2.5f);
        m.Ellipsoid(QB.Tail0 + QB.TailN - 1, q.TailTip, new(7.5f, 6, 8), Arm, 2f, null, 0.3f);
        m.Prepare();
        return m;
    }
}

/// <summary>Skeletal animation and rendering of the rival titans.</summary>
public partial class EnemyTitan
{
    class QFoot { public Vector3 Plant, From, Cur; public float T; public bool Swing; }
    QuadSpec qs;
    readonly BonePose[] qpose = new BonePose[QB.Count];
    readonly QFoot[] qfeet = { new(), new(), new(), new() };
    readonly Vector3[] qtail = new Vector3[QB.TailN + 1];
    bool qinit, qtailInit;
    int lastPair;
    float rigSpeed;
    public Vector3 HeadPos { get; private set; }

    void InitRig()
    {
        qs = QuadSpec.Get(Def);
        var qy = MX.YawQ(Yaw);
        for (int i = 0; i < 4; i++)
        {
            var f = qfeet[i];
            int up = QB.LegUp[i];
            f.Plant = f.Cur = GroundAt(Pos + Vector3.Transform(new Vector3(qs.Heads[up + 2].X, 0, qs.Heads[up + 2].Z) * S, qy));
        }
        HeadPos = Pos + Vector3.UnitY * 23 * S + MX.Fwd(Yaw) * 34 * S;
        qinit = true;
    }

    static Vector3 GroundAt(Vector3 p) => p with { Y = World.Height(p.X, p.Z) };

    void Animate(float dt, float spd)
    {
        if (!qinit) InitRig();
        float s = S;
        rigSpeed = spd;
        var qy = MX.YawQ(Yaw);
        bool emerging = State == St.Emerge;

        // ---- feet: diagonal pairs (FL+HR, FR+HL) ----
        float run = MX.Sat(spd / 60f);
        float dur = MX.Lerp(0.75f, 0.35f, run) * MathF.Sqrt(s);
        var lead = MX.Flat(MX.Fwd(Yaw) * spd) * (dur * 0.5f);
        int[][] pairs = { new[] { 0, 3 }, new[] { 1, 2 } };
        for (int i = 0; i < 4; i++)
        {
            var f = qfeet[i];
            int up = QB.LegUp[i];
            var neutral = Pos + Vector3.Transform(new Vector3(qs.Heads[up + 2].X, 0, qs.Heads[up + 2].Z) * s, qy);
            if (emerging || State == St.Dead) { f.Plant = f.Cur = GroundAt(neutral) with { Y = MathF.Max(World.Height(neutral.X, neutral.Z), Pos.Y) }; f.Swing = false; continue; }
            if (f.Swing)
            {
                f.T += dt / dur;
                var to = GroundAt(neutral + lead);
                float e = MX.Smooth(0, 1, MathF.Min(f.T, 1));
                f.Cur = Vector3.Lerp(f.From, to, e) + Vector3.UnitY * MathF.Sin(MathF.Min(f.T, 1) * MathF.PI) * (3 + 4 * run) * s;
                if (f.T >= 1)
                {
                    f.Swing = false; f.Plant = f.Cur = to;
                    Effects.Dust(to, 9 * s, 3);
                    Effects.GroundCrack(to, 10 * s);
                    World.ScoreToPlayer = false; World.Damage(to + Vector3.UnitY * 2, 8 * s, 200, DmgSrc.Enemy); World.ScoreToPlayer = true;
                    if (i < 2) { Sfx.Play(Snd.Stomp, 0.3f, MX.R(0.9f, 1.1f), to, 0.15f); CameraRig.ShakeAt(to, 0.22f); }
                }
            }
            else f.Cur = f.Plant;
        }
        // front legs rear up for swipes and slams
        float rearUp = MX.Sat(rear);
        if (rearUp > 0.05f)
            for (int i = 0; i < 2; i++)
            {
                var f = qfeet[i];
                var raised = new Vector3(qs.Heads[QB.LegUp[i] + 2].X * 1.2f, 22 * rearUp, 26);
                if (Def.Style == 3)
                {
                    // the ape stands up; in the slam wind-up it pounds its chest
                    float beat = State == St.Windup && Attack == Atk.Slam ? MathF.Max(0, MathF.Sin(time * 16 + i * MathF.PI)) : 0;
                    float punch = State == St.Attack && Attack == Atk.Flurry ? MathF.Max(0, MathF.Sin(T * 8.7f + i * MathF.PI)) : 0;
                    raised = new Vector3((i == 0 ? 7 : -7) + beat * (i == 0 ? -2 : 2), 30 * rearUp - punch * 7, 20 - beat * 6 + punch * 18);
                    if (beat > 0.95f && MX.Chance(0.25f)) { Sfx.Play(Snd.Punch, 0.8f, 0.55f, Pos, 0.12f); CameraRig.ShakeAt(Pos, 0.25f); }
                }
                f.Cur = Vector3.Lerp(f.Plant, Pos + Vector3.Transform(raised * s, qy), rearUp);
            }
        if (!emerging && State != St.Dead && rearUp < 0.3f)
        {
            bool busy = qfeet.Any(f => f.Swing && f.T < 0.6f);
            if (!busy)
            {
                int best = -1; float bestErr = 0;
                for (int p = 0; p < 2; p++)
                {
                    float err = 0;
                    foreach (int i in pairs[p])
                    {
                        if (qfeet[i].Swing) { err = -1; break; }
                        int up = QB.LegUp[i];
                        var neutral = Pos + Vector3.Transform(new Vector3(qs.Heads[up + 2].X, 0, qs.Heads[up + 2].Z) * s, qy) + lead;
                        err += MX.FlatDist(qfeet[i].Plant, neutral) / s;
                    }
                    if (p == lastPair) err *= 0.75f;
                    if (err > bestErr) { bestErr = err; best = p; }
                }
                if (best >= 0 && bestErr > (spd > 1 ? 6f : 10f))
                {
                    foreach (int i in pairs[best]) { var f = qfeet[i]; f.Swing = true; f.T = 0; f.From = f.Plant; }
                    lastPair = best;
                }
            }
        }

        // ---- body ----
        float swingT = qfeet.Where(f => f.Swing).Select(f => f.T).DefaultIfEmpty(0).Max();
        float bob = (MathF.Sin(swingT * MathF.PI) * 1.2f - 0.8f) * s * MX.Sat(spd / 15f);
        float baseY = Pos.Y;
        if (!emerging && State != St.Dead) baseY = (qfeet[0].Plant.Y + qfeet[1].Plant.Y + qfeet[2].Plant.Y + qfeet[3].Plant.Y) * 0.25f;
        float roll = State == St.Dead ? MX.Smooth(0, 2f, DeathT) * 1.2f : MathF.Sin(time * 2.3f) * 0.02f;
        var bodyQ = qy * MX.RotX(-rear * 0.42f) * MX.RotZ(roll);
        var pelvis = new Vector3(Pos.X, baseY + qs.Heads[QB.Pelvis].Y * s + bob - (State == St.Dead ? MX.Smooth(0, 2.5f, DeathT) * 12 * s : 0), Pos.Z);
        var R = qs.Heads;
        BonePose P(int parent, int bone, Quaternion rot) => new(qpose[parent].Pos + Vector3.Transform((R[bone] - R[parent]) * s, qpose[parent].Rot), rot);
        qpose[QB.Pelvis] = new BonePose(pelvis, bodyQ);
        float breathe = MathF.Sin(time * 1.4f) * 0.03f;
        qpose[QB.Torso] = P(QB.Pelvis, QB.Torso, bodyQ * MX.RotX(breathe));
        qpose[QB.Chest] = P(QB.Torso, QB.Chest, qpose[QB.Torso].Rot * MX.RotX(-rear * 0.15f));
        // head looks at the player when close
        float lookYaw = MX.Clamp(MX.WrapAngle(lookTargetYaw - Yaw), -0.6f, 0.6f);
        float open = State == St.Windup || (State == St.Attack && Attack is Atk.Spit or Atk.Beam or Atk.Swipe or Atk.Flurry) ? 0.55f : State == St.Attack && Attack == Atk.Roar ? 0.9f : State == St.Emerge ? 0.4f : 0.06f + MathF.Max(0, MathF.Sin(time * 0.8f)) * 0.05f;
        jawOpenQ = MX.Damp(jawOpenQ, open, 8, dt);
        var headQ = qy * MX.RotY(lookYaw) * MX.RotX(-rear * 0.25f + MathF.Sin(time * 1.1f) * 0.04f + (State == St.Stagger ? 0.3f : 0));
        qpose[QB.Neck] = P(QB.Chest, QB.Neck, Quaternion.Slerp(qpose[QB.Chest].Rot, headQ, 0.5f));
        qpose[QB.Head] = P(QB.Neck, QB.Head, headQ);
        qpose[QB.Jaw] = P(QB.Head, QB.Jaw, headQ * MX.RotX(jawOpenQ));
        HeadPos = SkinnedModel.Attach(qpose[QB.Head], R[QB.Head], R[QB.Head] + new Vector3(0, 0, 6), s);

        // ---- legs: 2-bone IK ----
        var fwd = MX.Fwd(Yaw);
        for (int i = 0; i < 4; i++)
        {
            int up = QB.LegUp[i];
            int parent = i < 2 ? QB.Chest : QB.Pelvis;
            var hip = P(parent, up, qpose[parent].Rot).Pos;
            var ankle = qfeet[i].Cur + Vector3.UnitY * R[up + 2].Y * s;
            float L1 = qs.UpLen[i] * s, L2 = qs.LowLen[i] * s;
            var dv = ankle - hip; float d = dv.Length();
            var x = d > 1e-4f ? dv / d : -Vector3.UnitY;
            d = MX.Clamp(d, MathF.Abs(L1 - L2) + 0.01f, L1 + L2 - 0.01f);
            var poleDir = i < 2 ? -fwd : fwd;
            var pole = poleDir - x * Vector3.Dot(poleDir, x);
            pole = pole.LengthSquared() < 1e-6f ? poleDir : Vector3.Normalize(pole);
            float a = (L1 * L1 - L2 * L2 + d * d) / (2 * d);
            float h = MathF.Sqrt(MathF.Max(L1 * L1 - a * a, 0));
            var knee = hip + x * a + pole * h;
            var ank = hip + x * d;
            var r1 = MX.FromTo(Vector3.Transform(R[up + 1] - R[up], qy), knee - hip) * qy;
            qpose[up] = new BonePose(hip, r1);
            var r2 = MX.FromTo(Vector3.Transform(R[up + 2] - R[up + 1], r1), ank - knee) * r1;
            qpose[up + 1] = new BonePose(knee, r2);
            qpose[up + 2] = new BonePose(ank, qy * MX.RotX(qfeet[i].Swing ? -0.3f * MathF.Sin(qfeet[i].T * MathF.PI) : 0));
        }

        // ---- tail ----
        var root = qpose[QB.Pelvis].Pos + Vector3.Transform((R[QB.Tail0] - R[QB.Pelvis]) * s, bodyQ);
        if (!qtailInit) { for (int i = 0; i <= QB.TailN; i++) qtail[i] = root + Vector3.Transform(((i < QB.TailN ? R[QB.Tail0 + i] : qs.TailTip) - R[QB.Tail0]) * s, qy); qtailInit = true; }
        qtail[0] = root;
        for (int i = 1; i <= QB.TailN; i++)
        {
            var a = i - 1 < QB.TailN ? R[QB.Tail0 + i - 1] : qs.TailTip;
            var b = i < QB.TailN ? R[QB.Tail0 + i] : qs.TailTip;
            float segLen = (b - a).Length() * s;
            var restDir = Vector3.Normalize(b - a);
            var local = restDir + new Vector3(MathF.Sin(time * 1.9f - i * 0.5f) * 0.22f, 0, 0);
            var want = qtail[i - 1] + Vector3.Normalize(Vector3.Transform(local, qy)) * segLen;
            qtail[i] = MX.Damp(qtail[i], want, MathF.Max(3, 10 - i), dt);
            var dd = qtail[i] - qtail[i - 1]; float l = dd.Length();
            if (l > 0.001f) qtail[i] = qtail[i - 1] + dd / l * segLen;
            float gy = World.Height(qtail[i].X, qtail[i].Z) + 3 * s;
            if (qtail[i].Y < gy) qtail[i].Y = gy;
        }
        for (int i = 0; i < QB.TailN; i++)
        {
            int b = QB.Tail0 + i;
            var restDir = (i + 1 < QB.TailN ? R[b + 1] : qs.TailTip) - R[b];
            qpose[b] = new BonePose(qtail[i], MX.FromTo(Vector3.Transform(restDir, qy), qtail[i + 1] - qtail[i]) * qy);
        }
    }

    float jawOpenQ, lookTargetYaw;

    public void Submit()
    {
        if (!qinit) { InitRig(); Animate(0.016f, 0); }
        float s = S;
        float glowK = (Enraged ? 1.6f : 1f) * (State == St.Windup ? 1.5f + MathF.Sin(time * 25) * 0.5f : 1f) * (State == St.Dead ? MathF.Max(0, 1 - DeathT / 3) : 1);
        var tint = Vector3.Lerp(Vector3.One, new Vector3(2f, 0.7f, 0.5f), hurtFlash * 0.5f);
        qs.Model.Skin(qpose, s);
        Renderer.AddSkinned(qs.Model.Mesh, tint, Shaders.Skin, 0, 0);
        var head = qpose[QB.Head];
        foreach (var e in qs.Eyes)
        {
            var ep = SkinnedModel.Attach(head, qs.Heads[QB.Head], e, s);
            if (Def.Style == 3) { Renderer.Part(MeshKind.Sphere, ep, head.Rot, new Vector3(1.0f, 0.7f, 0.9f) * s, Def.Eye, Shaders.Plain, 0.15f); continue; }   // natural eyes, no glow
            Renderer.Part(MeshKind.Sphere, ep, head.Rot, new Vector3(1.2f, 0.8f, 1.1f) * s, Def.Eye, Shaders.Emissive, 2.8f * MathF.Max(glowK, 0.3f));
            Renderer.AddGlow(MeshKind.Sphere, MX.Box(ep, new Vector3(2.4f * s)), Def.Eye, 0.3f * glowK);
        }
        int ci = 0;
        foreach (var (bone, pos, dir, size) in qs.Crystals)
        {
            var bp = qpose[bone];
            var p = SkinnedModel.Attach(bp, qs.Heads[bone], pos, s);
            var d = Vector3.Transform(dir, bp.Rot);
            float pulse = 0.8f + 0.3f * MathF.Sin(time * 3 + ci);
            var q = MX.FromToY(d) * MX.RotY(ci * 1.7f);
            float sc = size * s * 0.85f;
            Renderer.Add(TitanShapes.CrystalMesh, MX.Compose(p - d * 2 * sc, q, new Vector3(sc)), Def.Crystal * 0.8f, Shaders.Plain, 0.95f * glowK * pulse);
            if (ci % 3 == 0) Renderer.AddGlow(TitanShapes.CrystalMesh, MX.Compose(p - d * 2.2f * sc, q, new Vector3(sc * 1.35f)), Def.Crystal, 0.3f * glowK);
            ci++;
        }
        if (glowK > 0.2f && Def.Style != 3) Renderer.AddLight(qpose[QB.Torso].Pos + Vector3.UnitY * 16 * s, 110 * s, Def.Crystal * 1.3f * glowK);

        var mouth = SkinnedModel.Attach(head, qs.Heads[QB.Head], qs.Mouth, s);
        if (State == St.Attack && Attack == Atk.Beam)
        {
            float flick = 0.85f + 0.15f * MathF.Sin(time * 47);
            Renderer.GlowLimb(MeshKind.Cyl, BeamA, BeamB, 1.4f * s * flick, new Vector3(1f, 0.92f, 1f), 1.6f);
            Renderer.GlowLimb(MeshKind.Cyl, BeamA, BeamB, 3.8f * s * flick, Def.Crystal, 1.0f);
            Renderer.GlowLimb(MeshKind.Cyl, BeamA, BeamB, 8f * s, Def.Crystal, 0.25f);
            Renderer.AddGlow(MeshKind.Sphere, MX.Box(BeamB, new Vector3(22 * s)), Def.Crystal, 1.2f);
            Renderer.AddGlow(MeshKind.Sphere, MX.Box(BeamA, new Vector3(9 * s)), Vector3.One, 1.2f);
        }
        else if (State == St.Windup && Attack == Atk.Beam)
            Renderer.AddGlow(MeshKind.Sphere, MX.Box(mouth, new Vector3(7 * s * MX.Sat(T / StateDur))), Def.Crystal, 1.6f);
        else if (State == St.Windup && Attack == Atk.Charge && Def.Style != 3)
            Renderer.AddGlow(MeshKind.Sphere, MX.Box(head.Pos, new Vector3(26 * s)), Def.Crystal, 0.12f + 0.08f * MathF.Sin(time * 30));
    }
}
