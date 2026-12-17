using System.Numerics;

namespace LastTitan;

/// <summary>Bone layout of the biped titans (left = +X, facing +Z, feet at y = 0, scale 1 is ~58 m tall).</summary>
public static class B
{
    public const int Hips = 0, Spine = 1, Chest = 2, Neck = 3, Head = 4, Jaw = 5;
    public const int LUp = 6, LFore = 7, LHand = 8, RUp = 9, RFore = 10, RHand = 11;
    public const int LThigh = 12, LShin = 13, LFoot = 14, RThigh = 15, RShin = 16, RFoot = 17;
    public const int Tail0 = 18, TailN = 12, Count = 30;
}

public class PlateSpot { public int Bone; public Vector3 Pos, Up, Dir; public float Size; public float Order; }

/// <summary>Rest skeleton plus attachment points for one titan design.</summary>
public class BipedSpec
{
    public Vector3[] Heads = new Vector3[B.Count];
    public Vector3 TailTip;
    public Vector3[] Eyes = new Vector3[2];
    public Vector3 Mouth;
    public readonly List<PlateSpot> Plates = new();
    public SkinnedModel Model;
    public float ThighLen, ShinLen, UpperArmLen, ForeArmLen;
    public Vector3 Bone(int b) => Heads[b];
}

public static class TitanShapes
{
    const int Version = 12;
    static readonly Dictionary<string, BipedSpec> cache = new();
    public static int PlateMesh = -1, PlateLo = -1, CrystalMesh = -1;
    public static int Plate => Renderer.LowQ && PlateLo >= 0 ? PlateLo : PlateMesh;
    /// <summary>Coarser titan meshes for the Potato preset and software rendering.</summary>
    public static bool LowDetail;
    public static string Lod => LowDetail ? "_lo" : "";
    public static float CellMul => LowDetail ? 1.8f : 1f;

    static readonly Vector3 Ivory = new(0.78f, 0.74f, 0.64f);
    static readonly Vector3 MouthDark = new(0.18f, 0.06f, 0.06f);

    public static BipedSpec Get(TitanDef d)
    {
        if (cache.TryGetValue(d.Id, out var s)) return s;
        s = Build(d);
        cache[d.Id] = s;
        return s;
    }

    /// <summary>CPU-only: computes and caches the baked mesh data without touching the GPU (safe on a worker thread).</summary>
    public static void Prebake(TitanDef d) => Build(d, false);

    static BipedSpec Build(TitanDef d, bool gpu = true)
    {
        var sp = new BipedSpec();
        float bulk = d.Bulk, tl = d.TailLen;
        bool volt = d.Id == "voltrex", thorn = d.Id == "thornback";
        float neckX = volt ? 2.5f : 0;
        var H = sp.Heads;
        H[B.Hips] = new(0, 24, 0);
        H[B.Spine] = new(0, 30, 1.6f);
        H[B.Chest] = new(0, 37, 3.6f);
        H[B.Neck] = new(0, 42.5f, 5.6f);
        H[B.Head] = new(0, 51.5f + neckX, 11.5f + neckX * 0.8f);
        H[B.Jaw] = new(0, 50.2f + neckX, 13.2f + neckX * 0.8f);
        H[B.LUp] = new(8.4f * bulk, 39.0f, 5.4f); H[B.LFore] = new(11.6f * bulk, 31.5f, 9.0f); H[B.LHand] = new(12.0f * bulk, 30.0f, 16.5f);
        H[B.RUp] = new(-8.4f * bulk, 39.0f, 5.4f); H[B.RFore] = new(-11.6f * bulk, 31.5f, 9.0f); H[B.RHand] = new(-12.0f * bulk, 30.0f, 16.5f);
        H[B.LThigh] = new(8.2f * bulk, 22.5f, 0); H[B.LShin] = new(9.2f * bulk, 12.8f, 4.8f); H[B.LFoot] = new(9.2f * bulk, 3.4f, -0.6f);
        H[B.RThigh] = new(-8.2f * bulk, 22.5f, 0); H[B.RShin] = new(-9.2f * bulk, 12.8f, 4.8f); H[B.RFoot] = new(-9.2f * bulk, 3.4f, -0.6f);
        for (int i = 0; i < B.TailN; i++) H[B.Tail0 + i] = TailJoint(i, tl);
        sp.TailTip = TailJoint(B.TailN, tl);
        sp.ThighLen = (H[B.LShin] - H[B.LThigh]).Length();
        sp.ShinLen = (H[B.LFoot] - H[B.LShin]).Length();
        sp.UpperArmLen = (H[B.LFore] - H[B.LUp]).Length();
        sp.ForeArmLen = (H[B.LHand] - H[B.LFore]).Length();

        var head = H[B.Head];
        sp.Eyes[0] = head + new Vector3(2.75f, 1.0f, 4.1f);
        sp.Eyes[1] = head + new Vector3(-2.75f, 1.0f, 4.1f);
        sp.Mouth = head + new Vector3(0, -1.5f, 11f);

        // dorsal plates: neck -> back -> tail, three rows
        void Plate(int bone, Vector3 p, Vector3 up, Vector3 dir, float size, float order)
            => sp.Plates.Add(new PlateSpot { Bone = bone, Pos = p, Up = Vector3.Normalize(up), Dir = Vector3.Normalize(dir), Size = size * d.PlateSize, Order = order });
        var spine = new (int bone, Vector3 p, float size)[]
        {
            (B.Neck, new(0, 47.8f + neckX * 0.5f, 2.9f), 0.8f), (B.Neck, new(0, 44.8f, 0.6f), 1.0f), (B.Chest, new(0, 41.2f, -1.6f), 1.2f),
            (B.Chest, new(0, 37.4f, -3.4f), 1.35f), (B.Spine, new(0, 33.4f, -5.2f), 1.4f), (B.Spine, new(0, 29.6f, -6.6f), 1.3f),
            (B.Hips, new(0, 26.5f, -7.0f), 1.15f),
        };
        for (int i = 0; i < spine.Length; i++)
        {
            var (bone, p, size) = spine[i];
            float order = 1 - i / (float)(spine.Length + B.TailN);
            Plate(bone, p, new Vector3(0, 1, -0.45f), new Vector3(0, -0.25f, -1), size, order);
            if (size > 0.7f)
            {
                Plate(bone, p + new Vector3(2.2f, -1.1f, 0.3f), new Vector3(0.45f, 1, -0.4f), new Vector3(0, -0.2f, -1), size * 0.72f, order);
                Plate(bone, p + new Vector3(-2.2f, -1.1f, 0.3f), new Vector3(-0.45f, 1, -0.4f), new Vector3(0, -0.2f, -1), size * 0.72f, order);
            }
            if (size > 1.1f)
            {
                // outer rows of smaller jagged plates
                Plate(bone, p + new Vector3(4.2f, -2.6f, 1.2f), new Vector3(0.8f, 1, -0.3f), new Vector3(0, -0.2f, -1), size * 0.45f, order);
                Plate(bone, p + new Vector3(-4.2f, -2.6f, 1.2f), new Vector3(-0.8f, 1, -0.3f), new Vector3(0, -0.2f, -1), size * 0.45f, order);
                Plate(bone, p + new Vector3(0, -0.4f, 2.4f), new Vector3(0, 1, -0.6f), new Vector3(0, -0.3f, -1), size * 0.55f, order);
            }
        }
        for (int i = 0; i < 11; i++)
        {
            var a = TailJoint(i, tl); var b2 = TailJoint(i + 1, tl);
            var mid = Vector3.Lerp(a, b2, 0.5f);
            float r = TailRadius(i + 0.5f);
            var dir = Vector3.Normalize(b2 - a);
            var up = Vector3.Normalize(Vector3.Cross(Vector3.Cross(dir, Vector3.UnitY), dir) * -1);
            float order = 1 - (spine.Length + i) / (float)(spine.Length + B.TailN);
            Plate(B.Tail0 + i, mid + up * r * 0.75f, up - dir * 0.3f, dir, MX.Lerp(1.1f, 0.3f, i / 10f), order);
            if (i < 9)
            {
                Plate(B.Tail0 + i, mid + up * r * 0.5f + new Vector3(r * 0.45f, 0, 0), up + new Vector3(0.5f, 0, 0) - dir * 0.3f, dir, MX.Lerp(0.75f, 0.25f, i / 9f), order);
                Plate(B.Tail0 + i, mid + up * r * 0.5f - new Vector3(r * 0.45f, 0, 0), up - new Vector3(0.5f, 0, 0) - dir * 0.3f, dir, MX.Lerp(0.75f, 0.25f, i / 9f), order);
            }
        }

        if (gpu) sp.Model = LoadOrBake(d, sp, () => Sculpt(d, sp));
        else LoadOrBakeData($"titan_{d.Id}{Lod}", () => MeshBaker.Bake(Sculpt(d, sp), 0.36f * CellMul, 1.6f));
        return sp;
    }

    static Vector3 TailJoint(int i, float tl) => new(0, 22.5f - 1.35f * i - 0.035f * i * i, -8f - 5.3f * i * tl);
    static float TailRadius(float i) => MX.Lerp(7.4f, 0.6f, MathF.Pow(MX.Sat(i / B.TailN), 0.85f));

    static MeshBaker.Model Sculpt(TitanDef d, BipedSpec sp)
    {
        var m = new MeshBaker.Model { BumpScale = 2.3f, Rugged = 0.3f };
        var H = sp.Heads;
        float bk = d.Bulk;
        var S = d.Skin; var Bl = d.Belly;
        bool volt = d.Id == "voltrex", thorn = d.Id == "thornback";
        var Q0 = Quaternion.Identity;

        // ---- torso ----
        m.Ellipsoid(B.Hips, new(0, 23.5f, -1.6f), new(7.4f * bk, 8.2f, 9.0f), S, 2f);
        m.Ellipsoid(B.Spine, new(0, 30.2f, 1.8f), new(7.2f * bk, 10.4f, 7.4f), S, 3f);
        m.Ellipsoid(B.Chest, new(0, 37.4f, 3.8f), new(8.6f * bk, 8.6f, 6.8f), S, 3f);
        m.Ellipsoid(B.Chest, new(3.6f * bk, 36.0f, 8.0f), new(3.9f, 4.4f, 2.6f), S, 2.5f);
        m.Ellipsoid(B.Chest, new(-3.6f * bk, 36.0f, 8.0f), new(3.9f, 4.4f, 2.6f), S, 2.5f);
        m.Ellipsoid(B.Spine, new(0, 29.6f, 8.4f), new(5.2f * bk, 10.4f, 2.2f), Bl, 1.6f, null, 0.4f);   // belly plates
        m.Ellipsoid(B.Hips, new(0, 22.0f, 7.0f), new(5.6f * bk, 4.2f, 2.6f), Bl, 1.8f, null, 0.4f);
        for (int i = 0; i < 6; i++) // belly segment ridges
            m.Ellipsoid(B.Spine, new(0, 22.0f + i * 3.3f, 8.9f + MathF.Sin(i * 0.5f) * 0.6f), new(4.2f * bk, 0.4f, 0.6f), Bl * 0.92f, 0.9f, null, 0.2f);
        // back musculature and spine knobs
        m.Ellipsoid(B.Chest, new(4.6f * bk, 39.2f, 1.2f), new(5.0f, 5.6f, 4.6f), S, 2.5f);
        m.Ellipsoid(B.Chest, new(-4.6f * bk, 39.2f, 1.2f), new(5.0f, 5.6f, 4.6f), S, 2.5f);
        for (int i = 0; i < 7; i++)
            m.Ellipsoid(i < 3 ? B.Chest : i < 5 ? B.Spine : B.Hips, new(0, 43.5f - i * 3.0f, 1.6f - i * 1.4f), new(1.4f, 1.2f, 1.6f), S * 0.85f, 1.0f);

        // ---- neck & head ----
        var head = H[B.Head];
        m.Cone(B.Neck, H[B.Neck] + new Vector3(0, -3, -0.8f), head + new Vector3(0, -1.0f, -2.2f), 7.0f * bk, 4.9f, S, 3.2f);
        m.Ellipsoid(B.Neck, H[B.Neck] + new Vector3(0, 2.0f, 3.4f), new(4.0f * bk, 5.2f, 2.6f), Bl, 2f, null, 0.3f); // throat
        m.Ellipsoid(B.Head, head + new Vector3(0, 0.6f, 0.8f), new(4.4f, 3.4f, 5.4f), S, 1.5f);
        m.Ellipsoid(B.Head, head + new Vector3(0, 2.0f, 0.4f), new(2.0f, 0.8f, 4.4f), S, 1.0f);                   // cranial crest
        m.Ellipsoid(B.Head, head + new Vector3(0, 0.1f, 6.0f), new(3.2f, 2.2f, 5.4f), S, 1.4f);                  // snout
        m.Cone(B.Head, head + new Vector3(0, 0.4f, 6f), head + new Vector3(0, -0.2f, 11.0f), 2.2f, 1.45f, S, 1.0f);
        m.Ellipsoid(B.Head, head + new Vector3(0, 1.3f, 9.6f), new(1.6f, 0.7f, 2.2f), S * 0.9f, 0.8f);                // nasal ridge
        m.Ellipsoid(B.Head, head + new Vector3(2.5f, 1.75f, 4.4f), new(1.5f, 0.8f, 2.6f), S * 0.75f, 0.5f, Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.2f));   // heavy brows
        m.Ellipsoid(B.Head, head + new Vector3(-2.5f, 1.75f, 4.4f), new(1.5f, 0.8f, 2.6f), S * 0.75f, 0.5f, Quaternion.CreateFromAxisAngle(Vector3.UnitY, -0.2f));
        m.Ellipsoid(B.Head, head + new Vector3(3.5f, -1.0f, 1.0f), new(2.0f, 2.6f, 3.6f), S, 1.2f);              // cheeks / jaw muscles
        m.Ellipsoid(B.Head, head + new Vector3(-3.5f, -1.0f, 1.0f), new(2.0f, 2.6f, 3.6f), S, 1.2f);
        // jaw
        var jaw = H[B.Jaw];
        m.Ellipsoid(B.Jaw, jaw + new Vector3(0, -1.2f, 3.6f), new(3.0f, 1.5f, 5.8f), Bl * 0.9f, 1.0f, null, 0.4f);
        m.Cone(B.Jaw, jaw + new Vector3(0, -0.8f, -0.8f), jaw + new Vector3(0, -1.2f, 8.8f), 2.7f, 1.5f, S, 1.0f);
        m.Ellipsoid(B.Jaw, jaw + new Vector3(0, -2.0f, 7.4f), new(1.6f, 0.9f, 1.4f), S, 0.8f);   // chin
        // mouth line and interior
        m.Carve(B.Head, head + new Vector3(0, -1.3f, 6.6f), new(2.7f, 0.3f, 5.8f), 0.3f);
        m.Ellipsoid(B.Head, head + new Vector3(0, -1.35f, 5.4f), new(2.1f, 0.3f, 4.6f), MouthDark, 0.2f, null, 0);
        // teeth
        for (int i = 0; i < 6; i++)
            foreach (float sx in new[] { -1f, 1f })
            {
                float z = 3.0f + i * 1.2f, x = sx * (2.25f - i * 0.16f);
                m.Cone(B.Head, head + new Vector3(x, -0.85f, z), head + new Vector3(x, -1.8f, z + 0.15f), 0.32f, 0.06f, Ivory, 0.12f, 0);
                m.Cone(B.Jaw, head + new Vector3(x * 0.95f, -1.55f, z + 0.5f), head + new Vector3(x * 0.95f, -0.75f, z + 0.6f), 0.28f, 0.05f, Ivory, 0.12f, 0);
            }
        // eye sockets and nostrils
        m.Carve(B.Head, sp.Eyes[0], new(0.85f, 0.6f, 0.95f), 0.35f);
        m.Carve(B.Head, sp.Eyes[1], new(0.85f, 0.6f, 0.95f), 0.35f);
        m.Carve(B.Head, head + new Vector3(0.75f, 0.9f, 10.9f), new(0.35f, 0.3f, 0.5f), 0.25f);
        m.Carve(B.Head, head + new Vector3(-0.75f, 0.9f, 10.9f), new(0.35f, 0.3f, 0.5f), 0.25f);
        if (volt)
            for (int i = 0; i < 4; i++)
                foreach (float sx in new[] { -1f, 1f })
                {
                    var hb = head + new Vector3(sx * (1.8f + i * 0.4f), 2.4f - i * 0.2f, 1.6f - i * 1.6f);
                    m.Cone(B.Head, hb, hb + new Vector3(sx * (0.8f + i * 0.3f), 1.8f - i * 0.2f, -5.5f + i * 0.4f), 0.75f - i * 0.08f, 0.1f, Ivory * 0.8f, 0.5f, 0);
                }

        // ---- arms ----
        foreach (var (up, fore, hand, sx) in new[] { (B.LUp, B.LFore, B.LHand, 1f), (B.RUp, B.RFore, B.RHand, -1f) })
        {
            m.Ellipsoid(up, H[up] + new Vector3(-sx * 0.2f, 0.4f, 0.2f), new(4.6f * bk, 4.6f, 4.6f), S, 2.2f);
            m.Cone(up, H[up], H[fore], 3.3f * bk, 2.5f * bk, S, 1.6f);
            m.Ellipsoid(up, Vector3.Lerp(H[up], H[fore], 0.4f), new(3.4f * bk, 3.6f, 3.4f), S, 1.6f);   // biceps
            m.Ellipsoid(fore, Vector3.Lerp(H[fore], H[hand], 0.3f), new(2.7f * bk, 2.6f, 3.0f), S, 1.2f);  // forearm
            m.Cone(fore, H[fore], H[hand], 2.4f * bk, 1.9f * bk, S, 1.2f);
            m.Ellipsoid(hand, H[hand] + new Vector3(0, -0.3f, 1.6f), new(2.0f, 1.3f, 2.2f), S, 1.0f);
            for (int f = 0; f < 4; f++)
            {
                float a = (f - 1.5f) * 0.28f;
                var fb = H[hand] + new Vector3(sx * 0.4f + MathF.Sin(a) * 1.6f, -0.6f, 2.6f);
                var ft = fb + new Vector3(MathF.Sin(a) * 1.2f, -1.6f, 2.0f);
                m.Cone(hand, fb, ft, 0.65f, 0.45f, S, 0.4f);
                m.Cone(hand, ft, ft + new Vector3(MathF.Sin(a) * 0.4f, -1.5f, 0.6f), 0.45f, 0.05f, Ivory, 0.15f, 0);
            }
            if (thorn)
                for (int k = 0; k < 3; k++)
                {
                    var sb = Vector3.Lerp(H[fore], H[hand], 0.15f + k * 0.28f) + new Vector3(sx * 1.6f, 1.6f, 0);
                    m.Cone(fore, sb, sb + new Vector3(sx * 2.4f, 2.0f, -1.4f), 0.8f, 0.05f, d.Plate, 0.4f, 0);
                }
        }
        if (thorn)
            foreach (float sx in new[] { -1f, 1f })
                for (int k = 0; k < 3; k++)
                {
                    var sb = new Vector3(sx * (9.5f + k * 0.8f) * bk, 39.5f - k * 2.4f, 4.5f - k * 2.4f);
                    m.Cone(B.Chest, sb, sb + new Vector3(sx * 3.2f, 4.2f, -2.2f), 1.4f, 0.08f, d.Plate, 0.6f, 0);
                }

        // ---- legs ----
        foreach (var (th, sh, ft, sx) in new[] { (B.LThigh, B.LShin, B.LFoot, 1f), (B.RThigh, B.RShin, B.RFoot, -1f) })
        {
            m.Cone(th, H[th], H[sh], 6.0f * bk, 4.2f * bk, S, 2.6f);
            m.Ellipsoid(th, Vector3.Lerp(H[th], H[sh], 0.38f) + new Vector3(sx * 0.4f, 0, 0.9f), new(5.7f * bk, 7.1f, 6.3f), S, 2.6f);
            m.Cone(sh, H[sh], H[ft], 4.8f * bk, 3.5f * bk, S, 2f);
            m.Ellipsoid(sh, Vector3.Lerp(H[sh], H[ft], 0.3f) + new Vector3(0, 0, -1.6f), new(3.6f * bk, 4.6f, 3.2f), S, 2f); // calf
            var foot = H[ft];
            m.Ellipsoid(ft, foot + new Vector3(0, -1.5f, 3.0f), new(3.6f * bk, 1.9f, 5.6f), S, 1.6f);
            m.Ellipsoid(ft, foot + new Vector3(0, -1.6f, -1.8f), new(2.6f, 1.6f, 2.4f), S, 1.4f);             // heel
            for (int t = 0; t < 3; t++)
            {
                float a = (t - 1) * 0.42f;
                var tb = foot + new Vector3(MathF.Sin(a) * 2.6f, -2.2f, 6.4f);
                var tt = tb + new Vector3(MathF.Sin(a) * 1.4f, -0.3f, 2.6f);
                m.Cone(ft, tb, tt, 1.2f, 0.85f, S, 0.6f);
                m.Cone(ft, tt, tt + new Vector3(MathF.Sin(a) * 0.4f, -0.9f, 1.4f), 0.75f, 0.06f, Ivory, 0.2f, 0);
            }
        }

        // ---- tail ----
        for (int i = 0; i < B.TailN; i++)
        {
            var a = TailJoint(i, d.TailLen); var b2 = TailJoint(i + 1, d.TailLen);
            m.Cone(B.Tail0 + i, a, b2, TailRadius(i), TailRadius(i + 1), S, 2.2f);
            // underside lighter
            if (i < 8) m.Ellipsoid(B.Tail0 + i, Vector3.Lerp(a, b2, 0.5f) - Vector3.UnitY * TailRadius(i + 0.5f) * 0.55f,
                new(TailRadius(i + 0.5f) * 0.7f, TailRadius(i + 0.5f) * 0.45f, 2.8f * d.TailLen), Bl * 0.9f, 1.4f, null, 0.3f);
        }
        if (thorn)
        {
            var tip = TailJoint(B.TailN, d.TailLen);
            m.Ellipsoid(B.Tail0 + B.TailN - 1, tip, new(3.2f, 3.0f, 4.2f), S, 1.4f);
            for (int k = 0; k < 6; k++)
            {
                float a = k * MathF.PI / 3;
                var dir = new Vector3(MathF.Cos(a), MathF.Sin(a) * 0.8f + 0.2f, -0.2f);
                m.Cone(B.Tail0 + B.TailN - 1, tip + dir * 2.6f, tip + dir * 6.2f, 1.0f, 0.06f, d.Plate, 0.4f, 0);
            }
        }
        m.Prepare();
        return m;
    }

    // ---------------- cache ----------------
    static string CacheDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LastTitanStanding", "cache");

    public static SkinnedModel LoadOrBake(TitanDef d, BipedSpec sp, Func<MeshBaker.Model> sculpt)
        => new SkinnedModel(LoadOrBakeData($"titan_{d.Id}{Lod}", () => MeshBaker.Bake(sculpt(), 0.36f * CellMul, 1.6f)), sp.Heads);

    public static MeshBaker.Baked LoadOrBakeData(string name, Func<MeshBaker.Baked> bake)
    {
        if (mem.TryGetValue(name, out var hit)) return hit;
        var result = LoadOrBakeFile(name, bake);
        mem[name] = result;
        Interlocked.Increment(ref BakedCount);
        return result;
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, MeshBaker.Baked> mem = new();
    public static int BakedCount;
    public const int TotalBakes = 24;

    static MeshBaker.Baked LoadOrBakeFile(string name, Func<MeshBaker.Baked> bake)
    {
        string file = Path.Combine(CacheDir, $"{name}_v{Version}.bin");
        try
        {
            if (File.Exists(file))
            {
                using var br = new BinaryReader(File.OpenRead(file));
                int n = br.ReadInt32(), ni = br.ReadInt32();
                var b = new MeshBaker.Baked { Pos = new Vector3[n], Nrm = new Vector3[n], Col = new Vector3[n], Idx = new int[ni], BoneIds = new byte[n * 4], Weights = new float[n * 4] };
                Vector3 V() => new(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                for (int i = 0; i < n; i++) { b.Pos[i] = V(); b.Nrm[i] = V(); b.Col[i] = V(); }
                for (int i = 0; i < ni; i++) b.Idx[i] = br.ReadInt32();
                br.Read(b.BoneIds, 0, n * 4);
                for (int i = 0; i < n * 4; i++) b.Weights[i] = br.ReadSingle();
                return b;
            }
        }
        catch (Exception e) { Log.Write($"Mesh cache read failed ({name}): {e.Message}"); }

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var baked = bake();
        Log.Write($"Baked {name}: {baked.Pos.Length} verts, {baked.Idx.Length / 3} tris in {sw.ElapsedMilliseconds} ms");
        try
        {
            Directory.CreateDirectory(CacheDir);
            using var bw = new BinaryWriter(File.Create(file + ".tmp"));
            bw.Write(baked.Pos.Length); bw.Write(baked.Idx.Length);
            void W(Vector3 v) { bw.Write(v.X); bw.Write(v.Y); bw.Write(v.Z); }
            for (int i = 0; i < baked.Pos.Length; i++) { W(baked.Pos[i]); W(baked.Nrm[i]); W(baked.Col[i]); }
            foreach (var i in baked.Idx) bw.Write(i);
            bw.Write(baked.BoneIds);
            foreach (var w in baked.Weights) bw.Write(w);
            bw.Close();
            File.Move(file + ".tmp", file, true);
        }
        catch (Exception e) { Log.Write($"Mesh cache write failed ({name}): {e.Message}"); }
        return baked;
    }

    /// <summary>Static props baked once at startup: dorsal plate and crystal.</summary>
    public static void BakeProps(bool gpu = true)
    {
        if (gpu && PlateMesh >= 0) return;
        // dorsal plate: a jagged, leaf-like blade standing on +Y, flat across X, pointing back along +Z
        var pm = new MeshBaker.Model { BumpScale = 0 };
        var flat = Quaternion.Identity;
        pm.Blade(0, new(0, 0, 0), new(0, 9.5f, 1.8f), 2.6f, 0.25f, 3.2f, flat, Vector3.One, 0.6f);
        pm.Blade(0, new(0, 1.5f, -1.6f), new(0, 6.4f, -3.6f), 1.6f, 0.2f, 3.2f, flat, Vector3.One, 0.8f);
        pm.Blade(0, new(0, 1.5f, 2.6f), new(0, 6.0f, 5.4f), 1.6f, 0.2f, 3.2f, flat, Vector3.One, 0.8f);
        pm.Blade(0, new(0, 4.5f, 1.0f), new(0, 8.0f, 4.0f), 1.0f, 0.15f, 3.2f, flat, Vector3.One, 0.6f);
        pm.Prepare();
        var pb = LoadOrBakeData("plate", () => MeshBaker.Bake(pm, 0.3f, 1f));
        if (gpu) PlateMesh = Renderer.Register(MeshBaker.ToMesh(pb));
        var plo = LoadOrBakeData("plate_lo", () => MeshBaker.Bake(pm, 0.75f, 1f));
        if (gpu) PlateLo = Renderer.Register(MeshBaker.ToMesh(plo));

        var cm = new MeshBaker.Model { BumpScale = 0 };
        cm.Cone(0, new(0, 0, 0), new(0, 10, 0), 1.6f, 0.15f, Vector3.One, 0.2f);
        cm.Cone(0, new(0, 0, 0), new(1.2f, 6.5f, 0.6f), 1.0f, 0.12f, Vector3.One, 0.3f);
        cm.Cone(0, new(0, 0, 0), new(-0.9f, 5.0f, -0.8f), 0.9f, 0.1f, Vector3.One, 0.3f);
        cm.Prepare();
        var cb = LoadOrBakeData("crystal", () => MeshBaker.Bake(cm, 0.2f, 1f));
        if (gpu) CrystalMesh = Renderer.Register(MeshBaker.ToMesh(cb));
    }
}
