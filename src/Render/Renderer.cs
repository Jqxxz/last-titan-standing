using System.Numerics;
using Raylib_cs;

namespace LastTitan;

public enum MeshKind { Cube, Sphere, Cyl, Cone, SphereHi, Tube, Terrain, Ocean, Count }

/// <summary>Instanced world renderer with dynamic point lights, sky, ocean and a bloom/FXAA post chain.</summary>
public static unsafe class Renderer
{
    class Batch { public Matrix4x4[] M = new Matrix4x4[256]; public int N; }

    static readonly Mesh[] meshes = new Mesh[(int)MeshKind.Count];
    static readonly Batch[] opaque = new Batch[(int)MeshKind.Count];
    static readonly Batch[] additive = new Batch[(int)MeshKind.Count];
    static Material worldMat;
    static Shader world, bright, blur, composite;
    static RenderTexture2D sceneRT, bloomA, bloomB;
    static int rtW, rtH;
    public static Texture2D GlowTex, SmokeTex, ShadowTex;

    // uniform locations
    static int uViewPos, uSunDir, uSunCol, uSkyAmb, uGroundAmb, uFogCol, uFogDen, uTime, uLPos, uLCol, uLCount, uVein, uFlash;
    static int uThreshold, uDir, uBloomTex, uBloomAmt, uAberr, uVig, uDamage, uLetter, uCTime, uSat, uExpo, uTint, uTexel;

    // lights
    struct Light { public Vector3 P; public float R; public Vector3 C; public float Score; }
    static readonly List<Light> lights = new();
    static readonly Vector4[] lPos = new Vector4[24], lCol = new Vector4[24];

    // frame parameters (set by the game)
    public static Vector3 SunDir = Vector3.Normalize(new Vector3(-0.82f, 0.2f, 0.32f));
    public static Vector3 SunCol = new Vector3(1.25f, 0.72f, 0.45f);
    public static Vector3 SkyAmb = new Vector3(0.24f, 0.25f, 0.4f);
    public static Vector3 GroundAmb = new Vector3(0.13f, 0.09f, 0.08f);
    public static Vector3 FogCol = new Vector3(0.36f, 0.22f, 0.22f);
    public static float FogDen = 0.00085f;
    public static Vector3 VeinCol = new Vector3(0.2f, 0.6f, 1f);
    public static float Flash;
    public static float Aberration, Damage, Letterbox, Saturation = 1.05f, Exposure = 1.0f;
    public static Vector3 Tint = Vector3.One;
    public static float BloomAmt = 0.9f;
    public static bool BloomOn = true;
    public static int DrawCalls;

    public static void Init()
    {
        meshes[(int)MeshKind.Cube] = Raylib.GenMeshCube(1, 1, 1);
        meshes[(int)MeshKind.Sphere] = Raylib.GenMeshSphere(0.5f, 10, 12);
        meshes[(int)MeshKind.SphereHi] = Raylib.GenMeshSphere(0.5f, 18, 22);
        meshes[(int)MeshKind.Cyl] = Raylib.GenMeshCylinder(0.5f, 1f, 14);
        meshes[(int)MeshKind.Cone] = Raylib.GenMeshCone(0.5f, 1f, 10);
        meshes[(int)MeshKind.Ocean] = Raylib.GenMeshPlane(1, 1, 220, 220);
        meshes[(int)MeshKind.Tube] = GenTube(32);
        for (int i = 0; i < opaque.Length; i++) { opaque[i] = new Batch(); additive[i] = new Batch(); }

        world = Raylib.LoadShaderFromMemory(Shaders.WorldVS, Shaders.WorldFS);
        world.Locs[(int)ShaderLocationIndex.VertexInstanceTransform] = Raylib.GetShaderLocationAttrib(world, "instanceTransform");
        world.Locs[(int)ShaderLocationIndex.MatrixMvp] = Raylib.GetShaderLocation(world, "mvp");
        uViewPos = Raylib.GetShaderLocation(world, "viewPos");
        uSunDir = Raylib.GetShaderLocation(world, "sunDir");
        uSunCol = Raylib.GetShaderLocation(world, "sunCol");
        uSkyAmb = Raylib.GetShaderLocation(world, "skyAmb");
        uGroundAmb = Raylib.GetShaderLocation(world, "groundAmb");
        uFogCol = Raylib.GetShaderLocation(world, "fogCol");
        uFogDen = Raylib.GetShaderLocation(world, "fogDen");
        uTime = Raylib.GetShaderLocation(world, "time");
        uLPos = Raylib.GetShaderLocation(world, "lPos");
        uLCol = Raylib.GetShaderLocation(world, "lCol");
        uLCount = Raylib.GetShaderLocation(world, "lCount");
        uVein = Raylib.GetShaderLocation(world, "veinCol");
        uFlash = Raylib.GetShaderLocation(world, "flash");
        worldMat = Raylib.LoadMaterialDefault();
        worldMat.Shader = world;
        Log.Write($"World shader id={world.Id} instLoc={world.Locs[(int)ShaderLocationIndex.VertexInstanceTransform]} mvp={world.Locs[(int)ShaderLocationIndex.MatrixMvp]}");

        bright = Raylib.LoadShaderFromMemory(Shaders.PostVS, Shaders.BrightFS);
        blur = Raylib.LoadShaderFromMemory(Shaders.PostVS, Shaders.BlurFS);
        composite = Raylib.LoadShaderFromMemory(Shaders.PostVS, Shaders.CompositeFS);
        uThreshold = Raylib.GetShaderLocation(bright, "threshold");
        uDir = Raylib.GetShaderLocation(blur, "dir");
        uBloomTex = Raylib.GetShaderLocation(composite, "bloomTex");
        uBloomAmt = Raylib.GetShaderLocation(composite, "bloomAmt");
        uAberr = Raylib.GetShaderLocation(composite, "aberration");
        uVig = Raylib.GetShaderLocation(composite, "vignette");
        uDamage = Raylib.GetShaderLocation(composite, "damage");
        uLetter = Raylib.GetShaderLocation(composite, "letterbox");
        uCTime = Raylib.GetShaderLocation(composite, "time");
        uSat = Raylib.GetShaderLocation(composite, "saturation");
        uExpo = Raylib.GetShaderLocation(composite, "exposure");
        uTint = Raylib.GetShaderLocation(composite, "tint");
        uTexel = Raylib.GetShaderLocation(composite, "texel");

        // particle textures
        var g = Raylib.GenImageGradientRadial(64, 64, 0f, new Color(255, 255, 255, 255), new Color(255, 255, 255, 0));
        GlowTex = Raylib.LoadTextureFromImage(g); Raylib.UnloadImage(g);
        var sm = Raylib.GenImageColor(64, 64, new Color(0, 0, 0, 0));
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
            {
                float dx = (x - 31.5f) / 31.5f, dy = (y - 31.5f) / 31.5f;
                float r = MathF.Sqrt(dx * dx + dy * dy);
                float n = MX.Fbm(x * 0.09f, y * 0.09f);
                float a = MX.Sat((1 - r) * 1.6f) * MX.Sat(0.35f + n * 1.1f);
                byte v = (byte)(200 + 55 * n);
                Raylib.ImageDrawPixel(ref sm, x, y, new Color(v, v, v, (byte)(a * 255)));
            }
        SmokeTex = Raylib.LoadTextureFromImage(sm); Raylib.UnloadImage(sm);
        var sh = Raylib.GenImageGradientRadial(64, 64, 0.2f, new Color(0, 0, 0, 170), new Color(0, 0, 0, 0));
        ShadowTex = Raylib.LoadTextureFromImage(sh); Raylib.UnloadImage(sh);
        Raylib.SetTextureFilter(GlowTex, TextureFilter.Bilinear);
        Raylib.SetTextureFilter(SmokeTex, TextureFilter.Bilinear);
        Raylib.SetTextureFilter(ShadowTex, TextureFilter.Bilinear);
    }

    public static bool TerrainMissing => meshes[(int)MeshKind.Terrain].VertexCount == 0;
    public static void SetTerrain(Mesh m) => meshes[(int)MeshKind.Terrain] = m;

    static void EnsureTargets()
    {
        int w = Raylib.GetScreenWidth(), h = Raylib.GetScreenHeight();
        if (w == rtW && h == rtH && sceneRT.Id != 0) return;
        if (sceneRT.Id != 0) { Raylib.UnloadRenderTexture(sceneRT); Raylib.UnloadRenderTexture(bloomA); Raylib.UnloadRenderTexture(bloomB); }
        rtW = Math.Max(w, 64); rtH = Math.Max(h, 64);
        sceneRT = Raylib.LoadRenderTexture(rtW, rtH);
        bloomA = Raylib.LoadRenderTexture(rtW / 4, rtH / 4);
        bloomB = Raylib.LoadRenderTexture(rtW / 4, rtH / 4);
        Raylib.SetTextureFilter(sceneRT.Texture, TextureFilter.Bilinear);
        Raylib.SetTextureFilter(bloomA.Texture, TextureFilter.Bilinear);
        Raylib.SetTextureFilter(bloomB.Texture, TextureFilter.Bilinear);
    }

    // ---------- submission ----------
    static Matrix4x4 Pack(Matrix4x4 m, Vector3 col, int type, float emi, float extra)
    {
        m.M41 = MX.PackRGB(col); m.M42 = type; m.M43 = emi; m.M44 = extra;
        return m;
    }

    static void Push(Batch b, in Matrix4x4 m)
    {
        if (b.N == b.M.Length) Array.Resize(ref b.M, b.M.Length * 2);
        b.M[b.N++] = m;
    }

    public static void Add(MeshKind k, Matrix4x4 m, Vector3 col, int type = 0, float emi = 0, float extra = 0)
        => Push(opaque[(int)k], Pack(m, col, type, emi, extra));

    public static void AddGlow(MeshKind k, Matrix4x4 m, Vector3 col, float emi = 1)
        => Push(additive[(int)k], Pack(m, col, Shaders.Emissive, emi, 0));

    public static void Box(Vector3 center, Vector3 size, Vector3 col, int type = 0, float emi = 0, float extra = 0)
        => Add(MeshKind.Cube, MX.Box(center, size), col, type, emi, extra);

    public static void BoxYaw(Vector3 center, float yaw, Vector3 size, Vector3 col, int type = 0, float emi = 0, float extra = 0)
        => Add(MeshKind.Cube, MX.BoxYaw(center, yaw, size), col, type, emi, extra);

    public static void Part(MeshKind k, Vector3 pos, Quaternion q, Vector3 scale, Vector3 col, int type = 0, float emi = 0, float extra = 0)
        => Add(k, MX.Compose(pos, q, scale), col, type, emi, extra);

    /// <summary>Cylinder or cone between two points (mesh base at a, tip/top at b).</summary>
    public static void Limb(MeshKind k, Vector3 a, Vector3 b, float radiusA, Vector3 col, int type = 0, float emi = 0, float extra = 0)
    {
        var d = b - a; float len = d.Length(); if (len < 0.001f) return;
        Add(k, MX.Compose(a, MX.FromToY(d / len), new Vector3(radiusA * 2, len, radiusA * 2)), col, type, emi, extra);
    }

    public static void GlowLimb(MeshKind k, Vector3 a, Vector3 b, float radius, Vector3 col, float emi = 1)
    {
        var d = b - a; float len = d.Length(); if (len < 0.001f) return;
        AddGlow(k, MX.Compose(a, MX.FromToY(d / len), new Vector3(radius * 2, len, radius * 2)), col, emi);
    }

    public static void AddLight(Vector3 p, float radius, Vector3 col)
    {
        lights.Add(new Light { P = p, R = radius, C = col });
    }

    // ---------- frame ----------
    public static void RenderScene(Camera3D cam, float time, Action drawTransparent)
    {
        EnsureTargets();
        DrawCalls = 0;
        Raylib.BeginTextureMode(sceneRT);
        Raylib.ClearBackground(new Color(20, 12, 16, 255));
        Rlgl.SetClipPlanes(1.0, 9000.0);
        Raylib.BeginMode3D(cam);

        // uniforms
        var vp = cam.Position;
        Raylib.SetShaderValue(world, uViewPos, vp, ShaderUniformDataType.Vec3);
        Raylib.SetShaderValue(world, uSunDir, SunDir, ShaderUniformDataType.Vec3);
        Raylib.SetShaderValue(world, uSunCol, SunCol, ShaderUniformDataType.Vec3);
        Raylib.SetShaderValue(world, uSkyAmb, SkyAmb, ShaderUniformDataType.Vec3);
        Raylib.SetShaderValue(world, uGroundAmb, GroundAmb, ShaderUniformDataType.Vec3);
        Raylib.SetShaderValue(world, uFogCol, FogCol, ShaderUniformDataType.Vec3);
        Raylib.SetShaderValue(world, uFogDen, FogDen, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(world, uTime, time, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(world, uVein, VeinCol, ShaderUniformDataType.Vec3);
        Raylib.SetShaderValue(world, uFlash, Flash, ShaderUniformDataType.Float);

        // choose the most relevant lights
        for (int i = 0; i < lights.Count; i++)
        {
            var l = lights[i];
            float d = Vector3.Distance(l.P, vp);
            l.Score = d / (l.R + 1f) - l.C.Length() * 0.1f;
            lights[i] = l;
        }
        lights.Sort((a, b) => a.Score.CompareTo(b.Score));
        int lc = Math.Min(24, lights.Count);
        for (int i = 0; i < 24; i++)
        {
            if (i < lc) { lPos[i] = new Vector4(lights[i].P, lights[i].R); lCol[i] = new Vector4(lights[i].C, 1); }
            else { lPos[i] = Vector4.Zero; lCol[i] = Vector4.Zero; }
        }
        Raylib.SetShaderValueV(world, uLPos, lPos, ShaderUniformDataType.Vec4, 24);
        Raylib.SetShaderValueV(world, uLCol, lCol, ShaderUniformDataType.Vec4, 24);
        Raylib.SetShaderValue(world, uLCount, lc, ShaderUniformDataType.Int);
        lights.Clear();

        // sky dome around the camera
        Rlgl.DisableBackfaceCulling();
        Rlgl.DisableDepthMask();
        var sky = new Matrix4x4[] { Pack(MX.Box(vp, new Vector3(8000)), Vector3.One, Shaders.Sky, 0, 0) };
        Raylib.DrawMeshInstanced(meshes[(int)MeshKind.SphereHi], worldMat, sky, 1);
        Rlgl.EnableDepthMask();
        Rlgl.EnableBackfaceCulling();

        for (int k = 0; k < opaque.Length; k++)
        {
            var b = opaque[k];
            if (b.N == 0) continue;
            if (k == (int)MeshKind.Ocean || k == (int)MeshKind.Terrain) Rlgl.DisableBackfaceCulling();
            Raylib.DrawMeshInstanced(meshes[k], worldMat, b.M, b.N);
            if (k == (int)MeshKind.Ocean || k == (int)MeshKind.Terrain) Rlgl.EnableBackfaceCulling();
            DrawCalls++;
            b.N = 0;
        }

        drawTransparent?.Invoke();

        Rlgl.DrawRenderBatchActive();
        Raylib.BeginBlendMode(BlendMode.Additive);
        Rlgl.DisableDepthMask();
        Rlgl.DisableBackfaceCulling();
        for (int k = 0; k < additive.Length; k++)
        {
            var b = additive[k];
            if (b.N == 0) continue;
            Raylib.DrawMeshInstanced(meshes[k], worldMat, b.M, b.N);
            DrawCalls++;
            b.N = 0;
        }
        Rlgl.EnableBackfaceCulling();
        Rlgl.EnableDepthMask();
        Raylib.EndBlendMode();

        Raylib.EndMode3D();
        Raylib.EndTextureMode();
    }

    /// <summary>Discards queued geometry without drawing (used when the world is not shown).</summary>
    public static void DiscardQueued()
    {
        foreach (var b in opaque) b.N = 0;
        foreach (var b in additive) b.N = 0;
        lights.Clear();
    }

    static void Blit(RenderTexture2D src, int sw, int sh, int dw, int dh)
    {
        Raylib.DrawTexturePro(src.Texture, new Rectangle(0, 0, sw, -sh), new Rectangle(0, 0, dw, dh), Vector2.Zero, 0, Color.White);
    }

    public static void PostProcessToScreen(float time)
    {
        int qw = rtW / 4, qh = rtH / 4;
        if (BloomOn)
        {
            Raylib.BeginTextureMode(bloomA);
            Raylib.ClearBackground(Color.Black);
            Raylib.BeginShaderMode(bright);
            Raylib.SetShaderValue(bright, uThreshold, 0.62f, ShaderUniformDataType.Float);
            Blit(sceneRT, rtW, rtH, qw, qh);
            Raylib.EndShaderMode();
            Raylib.EndTextureMode();
            for (int pass = 0; pass < 3; pass++)
            {
                float s = 1f + pass;
                Raylib.BeginTextureMode(bloomB);
                Raylib.BeginShaderMode(blur);
                Raylib.SetShaderValue(blur, uDir, new Vector2(s / qw, 0), ShaderUniformDataType.Vec2);
                Blit(bloomA, qw, qh, qw, qh);
                Raylib.EndShaderMode();
                Raylib.EndTextureMode();
                Raylib.BeginTextureMode(bloomA);
                Raylib.BeginShaderMode(blur);
                Raylib.SetShaderValue(blur, uDir, new Vector2(0, s / qh), ShaderUniformDataType.Vec2);
                Blit(bloomB, qw, qh, qw, qh);
                Raylib.EndShaderMode();
                Raylib.EndTextureMode();
            }
        }
        else
        {
            Raylib.BeginTextureMode(bloomA); Raylib.ClearBackground(Color.Black); Raylib.EndTextureMode();
        }

        Raylib.BeginShaderMode(composite);
        Raylib.SetShaderValueTexture(composite, uBloomTex, bloomA.Texture);
        Raylib.SetShaderValue(composite, uBloomAmt, BloomOn ? BloomAmt : 0f, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(composite, uAberr, Aberration, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(composite, uVig, 0.55f, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(composite, uDamage, Damage, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(composite, uLetter, Letterbox, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(composite, uCTime, time, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(composite, uSat, Saturation, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(composite, uExpo, Exposure, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(composite, uTint, Tint, ShaderUniformDataType.Vec3);
        Raylib.SetShaderValue(composite, uTexel, new Vector2(1f / rtW, 1f / rtH), ShaderUniformDataType.Vec2);
        Blit(sceneRT, rtW, rtH, Raylib.GetScreenWidth(), Raylib.GetScreenHeight());
        Raylib.EndShaderMode();
    }

    // ---------- immediate-mode helpers for particles and decals ----------
    public static void GroundDecal(Texture2D tex, Vector3 c, float size, Color col)
    {
        Rlgl.SetTexture(tex.Id);
        Rlgl.Begin(DrawMode.Quads);
        Rlgl.Color4ub(col.R, col.G, col.B, col.A);
        float h = size * 0.5f, y = c.Y;
        Rlgl.TexCoord2f(0, 0); Rlgl.Vertex3f(c.X - h, y, c.Z - h);
        Rlgl.TexCoord2f(0, 1); Rlgl.Vertex3f(c.X - h, y, c.Z + h);
        Rlgl.TexCoord2f(1, 1); Rlgl.Vertex3f(c.X + h, y, c.Z + h);
        Rlgl.TexCoord2f(1, 0); Rlgl.Vertex3f(c.X + h, y, c.Z - h);
        Rlgl.End();
        Rlgl.SetTexture(0);
    }

    /// <summary>Open cylinder wall, radius 0.5, from y=0 to y=1 (used for shockwaves).</summary>
    static Mesh GenTube(int seg)
    {
        var v = new List<float>(); var n = new List<float>(); var uv = new List<float>(); var idx = new List<ushort>();
        for (int i = 0; i <= seg; i++)
        {
            float a = i * MathF.PI * 2 / seg, c = MathF.Cos(a), s = MathF.Sin(a);
            v.AddRange(new[] { c * 0.5f, 0f, s * 0.5f, c * 0.5f, 1f, s * 0.5f });
            n.AddRange(new[] { c, 0f, s, c, 0f, s });
            uv.AddRange(new[] { i / (float)seg, 0f, i / (float)seg, 1f });
        }
        for (int i = 0; i < seg; i++)
        {
            ushort a = (ushort)(i * 2), b = (ushort)(i * 2 + 1), c2 = (ushort)(i * 2 + 2), d = (ushort)(i * 2 + 3);
            idx.AddRange(new[] { a, b, c2, b, d, c2 });
        }
        return BuildMesh(v.ToArray(), n.ToArray(), uv.ToArray(), idx.ToArray());
    }

    public static unsafe Mesh BuildMesh(float[] verts, float[] normals, float[] uvs, ushort[] indices)
    {
        var m = new Mesh();
        m.VertexCount = verts.Length / 3;
        m.TriangleCount = indices.Length / 3;
        m.Vertices = (float*)Raylib.MemAlloc((uint)(verts.Length * sizeof(float)));
        m.Normals = (float*)Raylib.MemAlloc((uint)(normals.Length * sizeof(float)));
        m.TexCoords = (float*)Raylib.MemAlloc((uint)(uvs.Length * sizeof(float)));
        m.Indices = (ushort*)Raylib.MemAlloc((uint)(indices.Length * sizeof(ushort)));
        for (int i = 0; i < verts.Length; i++) m.Vertices[i] = verts[i];
        for (int i = 0; i < normals.Length; i++) m.Normals[i] = normals[i];
        for (int i = 0; i < uvs.Length; i++) m.TexCoords[i] = uvs[i];
        for (int i = 0; i < indices.Length; i++) m.Indices[i] = indices[i];
        Raylib.UploadMesh(ref m, false);
        return m;
    }
}
