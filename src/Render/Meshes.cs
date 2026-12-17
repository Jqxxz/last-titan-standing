using System.Numerics;

namespace LastTitan;

/// <summary>Sculpted prop and vehicle meshes, baked once (cached on disk) and drawn instanced.
/// Vertex colours are multipliers on the instance colour (1 = instance colour, dark = tyres/glass).</summary>
public static class Meshes
{
    public static int Car, CarLo, Tree, TreeLo, TreeVLo, Pine, PineLo, TankHull, TankTurret, Heli, Jet, Debris;

    static readonly Vector3 W = Vector3.One, Dark = new(0.12f), Glass = new(0.22f, 0.26f, 0.32f), Trunk = new(0.3f, 0.2f, 0.13f), Leaf = new(0.15f, 0.27f, 0.11f), Needle = new(0.1f, 0.19f, 0.09f);

    static bool upload = true;

    static int Bake(string name, float cell, Action<MeshBaker.Model> sculpt)
    {
        var data = TitanShapes.LoadOrBakeData(name, () =>
        {
            var m = new MeshBaker.Model { BumpScale = 0 };
            sculpt(m);
            m.Prepare();
            return MeshBaker.Bake(m, cell, 1f);
        });
        return upload ? Renderer.Register(MeshBaker.ToMesh(data)) : -1;
    }

    /// <summary>CPU-only prebake of all prop meshes (worker thread).</summary>
    public static void Prebake() { upload = false; try { Init(); } finally { upload = true; } }

    public static void Init()
    {
        var q = Quaternion.Identity;
        void CarShape(MeshBaker.Model m)
        {
            m.Box(0, new(0, 0.66f, 0), new(0.95f, 0.36f, 2.3f), q, W, 0.1f);
            m.Box(0, new(0, 1.18f, -0.25f), new(0.84f, 0.34f, 1.2f), q, Glass, 0.35f);
            m.Box(0, new(0, 1.5f, -0.25f), new(0.8f, 0.06f, 1.05f), q, W, 0.12f);
            foreach (float x in new[] { -0.86f, 0.86f })
                foreach (float z in new[] { -1.45f, 1.45f })
                    m.Cone(0, new(x - 0.12f * MathF.Sign(x), 0.38f, z), new(x + 0.1f * MathF.Sign(x), 0.38f, z), 0.38f, 0.38f, Dark, 0.05f, 0);
        }
        Car = Bake("car", 0.14f, CarShape);
        CarLo = Bake("car_lo", 0.32f, CarShape);

        void TreeShape(MeshBaker.Model m)
        {
            m.Cone(0, new(0, -0.5f, 0), new(0, 6.2f, 0), 0.5f, 0.3f, Trunk, 0.2f, 0);
            m.Cone(0, new(0, 4.2f, 0), new(1.6f, 6.4f, 0.4f), 0.25f, 0.15f, Trunk, 0.3f, 0);
            m.Ellipsoid(0, new(0, 7.6f, 0), new(3.1f, 2.7f, 3.1f), Leaf, 1.2f);
            m.Ellipsoid(0, new(1.9f, 6.6f, 0.6f), new(2.2f, 2.0f, 2.2f), Leaf * 0.9f, 1.2f);
            m.Ellipsoid(0, new(-1.6f, 6.9f, -0.9f), new(2.3f, 2.1f, 2.2f), Leaf * 0.95f, 1.2f);
            m.Ellipsoid(0, new(0.4f, 9.4f, -0.4f), new(2.0f, 1.7f, 2.0f), Leaf * 1.1f, 1.2f);
            m.Ellipsoid(0, new(-0.6f, 6.4f, 1.9f), new(1.9f, 1.7f, 1.9f), Leaf * 0.85f, 1.2f);
        }
        Tree = Bake("tree", 0.28f, TreeShape);
        TreeLo = Bake("tree_lo", 0.7f, TreeShape);
        TreeVLo = Bake("tree_vlo", 1.4f, TreeShape);

        void PineShape(MeshBaker.Model m)
        {
            m.Cone(0, new(0, -1, 0), new(0, 5, 0), 0.7f, 0.5f, Trunk, 0.2f, 0);
            m.Cone(0, new(0, 3, 0), new(0, 9.5f, 0), 4.2f, 1.4f, Needle, 0.4f, 0);
            m.Cone(0, new(0, 8, 0), new(0, 13.5f, 0), 3.2f, 0.9f, Needle * 1.05f, 0.4f, 0);
            m.Cone(0, new(0, 12, 0), new(0, 18f, 0), 2.1f, 0.1f, Needle * 1.1f, 0.4f, 0);
        }
        Pine = Bake("pine", 0.45f, PineShape);
        PineLo = Bake("pine_lo", 1.1f, PineShape);

        TankHull = Bake("tank_hull", 0.16f, m =>
        {
            m.Box(0, new(0, 1.35f, 0.2f), new(1.75f, 0.55f, 3.3f), q, W, 0.25f);
            m.Box(0, new(0, 1.2f, 3.2f), new(1.6f, 0.35f, 0.8f), Quaternion.CreateFromAxisAngle(Vector3.UnitX, -0.45f), W, 0.4f);
            foreach (float x in new[] { -1.85f, 1.85f })
            {
                m.Box(0, new(x, 0.75f, 0.1f), new(0.55f, 0.62f, 3.6f), q, Dark * 2.5f, 0.1f);
                for (int i = 0; i < 6; i++) m.Cone(0, new(x - 0.6f, 0.62f, -2.9f + i * 1.16f), new(x + 0.6f, 0.62f, -2.9f + i * 1.16f), 0.5f, 0.5f, Dark, 0.05f, 0);
            }
        });
        TankTurret = Bake("tank_turret", 0.14f, m =>
        {
            m.Ellipsoid(0, new(0, 0.45f, -0.2f), new(1.4f, 0.55f, 1.9f), W * 0.95f, 0.3f);
            m.Box(0, new(0, 0.45f, -1.6f), new(1.1f, 0.42f, 0.8f), q, W * 0.9f, 0.3f);
            m.Cone(0, new(0, 0.5f, 1.2f), new(0, 0.62f, 6.2f), 0.26f, 0.2f, W * 0.8f, 0.2f, 0);
            m.Cone(0, new(0, 0.62f, 5.6f), new(0, 0.62f, 6.4f), 0.3f, 0.3f, Dark * 3, 0.1f, 0);
            m.Cone(0, new(0.6f, 1.0f, -0.4f), new(0.6f, 1.3f, -0.4f), 0.35f, 0.3f, W * 0.8f, 0.2f, 0);
        });
        Heli = Bake("heli", 0.16f, m =>
        {
            m.Ellipsoid(0, new(0, 0, 0.6f), new(1.55f, 1.6f, 3.6f), W, 0.6f);
            m.Ellipsoid(0, new(0, 0.3f, 3.0f), new(1.15f, 1.05f, 1.5f), Glass, 0.5f);
            m.Cone(0, new(0, 0.5f, -2.2f), new(0, 0.95f, -10.5f), 0.75f, 0.32f, W, 0.6f, 0);
            m.Box(0, new(0, 1.9f, -10.4f), new(0.12f, 1.5f, 0.75f), Quaternion.CreateFromAxisAngle(Vector3.UnitX, -0.3f), W, 0.2f);
            m.Box(0, new(0, 0.9f, -9.2f), new(1.6f, 0.08f, 0.45f), q, W, 0.2f);
            m.Box(0, new(0, 1.75f, 0.3f), new(0.7f, 0.4f, 1.4f), q, W * 0.85f, 0.4f);
            m.Cone(0, new(0, 1.9f, 0.3f), new(0, 2.6f, 0.3f), 0.2f, 0.2f, Dark, 0.1f, 0);
            foreach (float x in new[] { -1.4f, 1.4f })
            {
                m.Cone(0, new(x, -2.1f, -1.6f), new(x, -2.1f, 2.6f), 0.12f, 0.12f, Dark * 2, 0.05f, 0);
                m.Cone(0, new(x * 0.7f, -1.2f, -0.6f), new(x, -2.1f, -0.6f), 0.08f, 0.08f, Dark * 2, 0.05f, 0);
                m.Cone(0, new(x * 0.7f, -1.2f, 1.6f), new(x, -2.1f, 1.6f), 0.08f, 0.08f, Dark * 2, 0.05f, 0);
                m.Cone(0, new(x * 1.1f, -0.4f, 0.4f), new(x * 1.9f, -0.6f, 0.4f), 0.35f, 0.25f, W, 0.2f, 0);
            }
        });
        Jet = Bake("jet", 0.2f, m =>
        {
            m.Cone(0, new(0, 0, -7.5f), new(0, 0, 6.5f), 1.15f, 0.9f, W, 0.4f, 0);
            m.Cone(0, new(0, 0, 6.5f), new(0, -0.1f, 9.5f), 0.9f, 0.08f, W, 0.4f, 0);
            m.Ellipsoid(0, new(0, 0.85f, 4.2f), new(0.6f, 0.55f, 1.9f), Glass, 0.3f);
            m.Blade(0, new(0, -0.1f, 1.5f), new(7.2f, -0.2f, -2.4f), 1.6f, 0.4f, 6f, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2), W, 0.4f);
            m.Blade(0, new(0, -0.1f, 1.5f), new(-7.2f, -0.2f, -2.4f), 1.6f, 0.4f, 6f, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2), W, 0.4f);
            m.Blade(0, new(0, 0.3f, -5.5f), new(2.9f, 0.2f, -7.6f), 0.9f, 0.3f, 6f, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2), W, 0.3f);
            m.Blade(0, new(0, 0.3f, -5.5f), new(-2.9f, 0.2f, -7.6f), 0.9f, 0.3f, 6f, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2), W, 0.3f);
            m.Blade(0, new(0.7f, 0.6f, -5.2f), new(1.4f, 3.6f, -7.8f), 0.8f, 0.25f, 6f, Quaternion.Identity, W, 0.3f);
            m.Blade(0, new(-0.7f, 0.6f, -5.2f), new(-1.4f, 3.6f, -7.8f), 0.8f, 0.25f, 6f, Quaternion.Identity, W, 0.3f);
            m.Cone(0, new(0.6f, 0, -7.4f), new(0.6f, 0, -8.2f), 0.55f, 0.6f, Dark * 2, 0.1f, 0);
            m.Cone(0, new(-0.6f, 0, -7.4f), new(-0.6f, 0, -8.2f), 0.55f, 0.6f, Dark * 2, 0.1f, 0);
        });
        Debris = Bake("debris", 0.08f, m =>
        {
            // a broken slab: irregular chunk roughly filling a unit cube
            m.Box(0, new(0, 0, 0), new(0.42f, 0.4f, 0.44f), Quaternion.CreateFromYawPitchRoll(0.2f, 0.1f, 0.05f), W, 0.05f);
            m.Carve(0, new(0.45f, 0.35f, 0.3f), new(0.3f, 0.25f, 0.35f), 0.05f);
            m.Carve(0, new(-0.4f, -0.3f, -0.42f), new(0.3f, 0.3f, 0.2f), 0.05f);
            m.Carve(0, new(0.1f, 0.48f, -0.4f), new(0.35f, 0.15f, 0.25f), 0.05f);
        });
    }
}
