using System.Numerics;
using Raylib_cs;

namespace LastTitan;

public enum MeshKind { Cube, Sphere, Cyl, Cone, SphereHi, Tube, Terrain, Ocean, Count }

/// <summary>Instanced world renderer: registered meshes, skinned models, sun shadow map, dynamic point lights,
/// sky, ocean and a bloom/FXAA/tonemap post chain.</summary>
public static unsafe class Renderer
{
    class Batch { public Matrix4x4[] M = new Matrix4x4[256]; public int N; }

    static readonly List<Mesh> meshes = new();
    static readonly List<Batch> opaque = new();
    static readonly List<Batch> additive = new();
    static readonly List<(Mesh mesh, Matrix4x4 m)> skinned = new();
    static Material worldMat, shadowMat;
    static Shader world, shadowSh, bright, blur, composite;
    static RenderTexture2D sceneRT, bloomA, bloomB, shadowRT, aoA, aoB, raysRT;
    static int rtW, rtH, shadowSize, scrW, scrH;
    static bool hdr = true;
    static Shader ssaoSh, aoBlurSh, raysSh;
    static int uSsDepth, uSsProj, uSsNear, uSsFar, uSsTexel, uSsRadius, uSsSamples, uAbTexel, uAbDepth;
    static int uRyDepth, uRySun, uRyTint, uRyVis, uAoTex, uRaysTex, uRaysAmt, uAoAmt, uShadowTaps;
    static Camera3D lastCam;
    public static Texture2D GlowTex, SmokeTex, ShadowTex;

    static int uViewPos, uSunDir, uSunCol, uSkyAmb, uGroundAmb, uFogCol, uFogDen, uTime, uLPos, uLCol, uLCount, uVein, uFlash, uLightVP, uShadowOn, uShadowTexel;
    static int uThreshold, uDir, uBloomTex, uBloomAmt, uAberr, uVig, uDamage, uLetter, uCTime, uSat, uExpo, uTint, uTexel;

    struct Light { public Vector3 P; public float R; public Vector3 C; public float Score; }
    static readonly List<Light> lights = new();
    static readonly Vector4[] lPos = new Vector4[24], lCol = new Vector4[24];

    // frame parameters
    public static Vector3 SunDir = Vector3.Normalize(new Vector3(-0.86f, 0.26f, -0.42f));
    public static Vector3 SunCol = new Vector3(1.05f, 0.6f, 0.4f);
    public static Vector3 SkyAmb = new Vector3(0.14f, 0.18f, 0.32f);
    public static Vector3 GroundAmb = new Vector3(0.08f, 0.065f, 0.075f);
    public static Vector3 FogCol = new Vector3(0.36f, 0.38f, 0.55f);
    public static float FogDen = 0.00042f;
    public static Vector3 VeinCol = new Vector3(0.2f, 0.6f, 1f);
    public static float Flash;
    public static float Aberration, Damage, Letterbox, Saturation = 1.08f, Exposure = 1.0f;
    public static Vector3 Tint = Vector3.One;
    public static float BloomAmt = 0.85f;
    public static bool BloomOn = true;
    public static int ShadowQuality = 3;               // 0 off, 1 1024, 2 2048, 3 4096
    public static float RenderScale = 1f;
    public static bool SSAOOn = true, GodRaysOn = true;
    public static int SSAOSamples = 12, ShadowTaps = 12, MaxLights = 24;
    public static float DrawDist = 1f;
    public static float EffDist => DrawDist * Adaptive.Dist;
    public static float EffScale => MathF.Max(0.3f, MathF.Round(RenderScale * Adaptive.Scale * 20f) / 20f);
    static int shadowFrame;
    public static bool LowQ;
    static int uLowQ, uCLowQ;
    static bool targetsHdr;
    public static Vector3 ShadowFocus;
    public static float ShadowExtent = 1300f;
    public static int DrawCalls;
    public static long VertsLastFrame;
    public static bool DumpBreakdown;
    static long vertsAcc;
    public static int OceanLo = -1;

    public static int Register(Mesh m)
    {
        meshes.Add(m); opaque.Add(new Batch()); additive.Add(new Batch());
        return meshes.Count - 1;
    }

    public static void Init()
    {
        for (int i = 0; i < (int)MeshKind.Count; i++) Register(default);
        meshes[(int)MeshKind.Cube] = Raylib.GenMeshCube(1, 1, 1);
        // lean primitives (raylib's generators produce ~900 vertices per cylinder)
        meshes[(int)MeshKind.Sphere] = GenSphere(8, 12);
        meshes[(int)MeshKind.SphereHi] = GenSphere(16, 24);
        meshes[(int)MeshKind.Cyl] = GenCylinder(12);
        meshes[(int)MeshKind.Cone] = GenCone(12);
        meshes[(int)MeshKind.Ocean] = Raylib.GenMeshPlane(1, 1, 240, 240);
        meshes[(int)MeshKind.Tube] = GenTube(48);
        OceanLo = Register(Raylib.GenMeshPlane(1, 1, 60, 60));

        world = Raylib.LoadShaderFromMemory(Shaders.WorldVS, Shaders.WorldFS);
        world.Locs[(int)ShaderLocationIndex.VertexInstanceTransform] = Raylib.GetShaderLocationAttrib(world, "instanceTransform");
        world.Locs[(int)ShaderLocationIndex.MatrixMvp] = Raylib.GetShaderLocation(world, "mvp");
        world.Locs[(int)ShaderLocationIndex.VertexColor] = Raylib.GetShaderLocationAttrib(world, "vertexColor");
        world.Locs[(int)ShaderLocationIndex.MapOcclusion] = Raylib.GetShaderLocation(world, "shadowMap");
        uViewPos = Loc("viewPos"); uSunDir = Loc("sunDir"); uSunCol = Loc("sunCol"); uSkyAmb = Loc("skyAmb");
        uGroundAmb = Loc("groundAmb"); uFogCol = Loc("fogCol"); uFogDen = Loc("fogDen"); uTime = Loc("time");
        uLPos = Loc("lPos"); uLCol = Loc("lCol"); uLCount = Loc("lCount"); uVein = Loc("veinCol"); uFlash = Loc("flash");
        uLightVP = Loc("lightVP"); uShadowOn = Loc("shadowOn"); uShadowTexel = Loc("shadowTexel");
        worldMat = Raylib.LoadMaterialDefault();
        worldMat.Shader = world;

        shadowSh = Raylib.LoadShaderFromMemory(Shaders.ShadowVS, Shaders.ShadowFS);
        shadowSh.Locs[(int)ShaderLocationIndex.VertexInstanceTransform] = Raylib.GetShaderLocationAttrib(shadowSh, "instanceTransform");
        shadowSh.Locs[(int)ShaderLocationIndex.MatrixMvp] = Raylib.GetShaderLocation(shadowSh, "mvp");
        shadowMat = Raylib.LoadMaterialDefault();
        shadowMat.Shader = shadowSh;
        Log.Write($"World shader id={world.Id} shadow id={shadowSh.Id} inst={world.Locs[(int)ShaderLocationIndex.VertexInstanceTransform]} col={world.Locs[(int)ShaderLocationIndex.VertexColor]} smap={world.Locs[(int)ShaderLocationIndex.MapOcclusion]}");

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
        uAoTex = Raylib.GetShaderLocation(composite, "aoTex");
        uRaysTex = Raylib.GetShaderLocation(composite, "raysTex");
        uRaysAmt = Raylib.GetShaderLocation(composite, "raysAmt");
        uAoAmt = Raylib.GetShaderLocation(composite, "aoAmt");
        uShadowTaps = Loc("shadowTaps");
        uLowQ = Loc("lowQ");
        uCLowQ = Raylib.GetShaderLocation(composite, "lowQ");

        ssaoSh = Raylib.LoadShaderFromMemory(Shaders.PostVS, Shaders.SsaoFS);
        uSsDepth = Raylib.GetShaderLocation(ssaoSh, "depthTex"); uSsProj = Raylib.GetShaderLocation(ssaoSh, "proj");
        uSsNear = Raylib.GetShaderLocation(ssaoSh, "nearP"); uSsFar = Raylib.GetShaderLocation(ssaoSh, "farP");
        uSsTexel = Raylib.GetShaderLocation(ssaoSh, "texel"); uSsRadius = Raylib.GetShaderLocation(ssaoSh, "radius");
        uSsSamples = Raylib.GetShaderLocation(ssaoSh, "samples");
        aoBlurSh = Raylib.LoadShaderFromMemory(Shaders.PostVS, Shaders.AoBlurFS);
        uAbTexel = Raylib.GetShaderLocation(aoBlurSh, "texel");
        raysSh = Raylib.LoadShaderFromMemory(Shaders.PostVS, Shaders.RaysFS);
        uRyDepth = Raylib.GetShaderLocation(raysSh, "depthTex"); uRySun = Raylib.GetShaderLocation(raysSh, "sunUV");
        uRyTint = Raylib.GetShaderLocation(raysSh, "tint"); uRyVis = Raylib.GetShaderLocation(raysSh, "vis");

        BuildParticleAtlases();
        var sh = Raylib.GenImageGradientRadial(64, 64, 0.2f, new Color(0, 0, 0, 170), new Color(0, 0, 0, 0));
        ShadowTex = Raylib.LoadTextureFromImage(sh); Raylib.UnloadImage(sh);
        Raylib.SetTextureFilter(ShadowTex, TextureFilter.Bilinear);
    }

    static int Loc(string n) => Raylib.GetShaderLocation(world, n);

    /// <summary>Particle atlases (2x2). Smoke: four billowy puffs. Glow: soft glow, flame, spark streak, hot core.</summary>
    static void BuildParticleAtlases()
    {
        const int S = 128;
        var smoke = Raylib.GenImageColor(S * 2, S * 2, new Color(0, 0, 0, 0));
        var glow = Raylib.GenImageColor(S * 2, S * 2, new Color(0, 0, 0, 0));
        for (int v = 0; v < 4; v++)
        {
            int ox = (v & 1) * S, oy = (v >> 1) * S;
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float dx = (x - S / 2 + 0.5f) / (S / 2f), dy = (y - S / 2 + 0.5f) / (S / 2f);
                    float r = MathF.Sqrt(dx * dx + dy * dy);
                    // smoke: lumpy billows, lit from above
                    float n = MX.Fbm(x * 0.045f + v * 17.3f, y * 0.045f + v * 5.1f);
                    float n2 = MX.Fbm(x * 0.11f + v * 3.7f, y * 0.11f + 9);
                    float edge = r + (n - 0.5f) * 0.55f;
                    float a = MX.Sat((1 - edge) * 2.2f) * MX.Sat(0.45f + n2 * 0.9f);
                    float light = MX.Sat(0.62f - dy * 0.35f + (n2 - 0.5f) * 0.6f);
                    byte lv = (byte)(150 + 105 * light);
                    Raylib.ImageDrawPixel(ref smoke, ox + x, oy + y, new Color(lv, lv, lv, (byte)(a * 255)));
                    // glow variants
                    float g;
                    switch (v)
                    {
                        case 0: g = MathF.Pow(MX.Sat(1 - r), 2.2f); break;
                        case 1:
                            {
                                float fx = dx * (1.3f + dy * 0.5f), fy = dy;
                                float fr = MathF.Sqrt(fx * fx + fy * fy * 0.55f);
                                g = MathF.Pow(MX.Sat(1 - fr - (n - 0.5f) * 0.8f), 1.6f) * MX.Sat(1 - r * 0.9f);
                                break;
                            }
                        case 2: g = MathF.Pow(MX.Sat(1 - MathF.Abs(dx) * 6f), 2) * MathF.Pow(MX.Sat(1 - MathF.Abs(dy)), 1.5f); break;
                        default: g = MathF.Pow(MX.Sat(1 - r), 5f) + MathF.Pow(MX.Sat(1 - r), 1.5f) * 0.3f; break;
                    }
                    byte gv = (byte)(MX.Sat(g) * 255);
                    Raylib.ImageDrawPixel(ref glow, ox + x, oy + y, new Color((byte)255, (byte)255, (byte)255, gv));
                }
        }
        SmokeTex = Raylib.LoadTextureFromImage(smoke); Raylib.UnloadImage(smoke);
        GlowTex = Raylib.LoadTextureFromImage(glow); Raylib.UnloadImage(glow);
        Raylib.SetTextureFilter(SmokeTex, TextureFilter.Bilinear);
        Raylib.SetTextureFilter(GlowTex, TextureFilter.Bilinear);
    }

    public static bool TerrainMissing => meshes[(int)MeshKind.Terrain].VertexCount == 0;
    public static void SetTerrain(Mesh m) => meshes[(int)MeshKind.Terrain] = m;

    /// <summary>Render target with a colour texture (half-float when HDR is available) and a sampleable depth texture.</summary>
    static RenderTexture2D LoadTarget(int w, int h, bool withDepth, bool floatColor)
    {
        var rt = new RenderTexture2D { Id = Rlgl.LoadFramebuffer() };
        Rlgl.EnableFramebuffer(rt.Id);
        var fmt = floatColor ? PixelFormat.UncompressedR16G16B16A16 : PixelFormat.UncompressedR8G8B8A8;
        rt.Texture = new Texture2D { Id = Rlgl.LoadTexture(null, w, h, fmt, 1), Width = w, Height = h, Format = fmt, Mipmaps = 1 };
        Rlgl.FramebufferAttach(rt.Id, rt.Texture.Id, FramebufferAttachType.ColorChannel0, FramebufferAttachTextureType.Texture2D, 0);
        if (withDepth)
        {
            rt.Depth = new Texture2D { Id = Rlgl.LoadTextureDepth(w, h, false), Width = w, Height = h, Format = (PixelFormat)19, Mipmaps = 1 };
            Rlgl.FramebufferAttach(rt.Id, rt.Depth.Id, FramebufferAttachType.Depth, FramebufferAttachTextureType.Texture2D, 0);
        }
        bool ok = Rlgl.FramebufferComplete(rt.Id);
        Rlgl.DisableFramebuffer();
        if (!ok)
        {
            UnloadTarget(rt);
            if (floatColor) { Log.Write("HDR target unsupported, falling back to 8-bit"); hdr = false; return LoadTarget(w, h, withDepth, false); }
            Log.Write("Render target creation failed");
            return Raylib.LoadRenderTexture(w, h);
        }
        Raylib.SetTextureFilter(rt.Texture, TextureFilter.Bilinear);
        return rt;
    }

    static void UnloadTarget(RenderTexture2D rt)
    {
        if (rt.Id == 0) return;
        if (rt.Texture.Id != 0) Rlgl.UnloadTexture(rt.Texture.Id);
        if (rt.Depth.Id != 0) Rlgl.UnloadTexture(rt.Depth.Id);
        Rlgl.UnloadFramebuffer(rt.Id);
    }

    static void EnsureTargets()
    {
        int sw = Math.Max(Raylib.GetScreenWidth(), 64), sh = Math.Max(Raylib.GetScreenHeight(), 64);
        int w = Math.Max(64, (int)(sw * EffScale)), h = Math.Max(64, (int)(sh * EffScale));
        bool wantHdr = !LowQ;
        if (w != rtW || h != rtH || sceneRT.Id == 0 || wantHdr != targetsHdr)
        {
            hdr = wantHdr; targetsHdr = wantHdr;
            foreach (var t in new[] { sceneRT, bloomA, bloomB, aoA, aoB, raysRT }) UnloadTarget(t);
            rtW = w; rtH = h; scrW = sw; scrH = sh;
            sceneRT = LoadTarget(rtW, rtH, true, hdr);
            bloomA = LoadTarget(rtW / 4, rtH / 4, false, hdr);
            bloomB = LoadTarget(rtW / 4, rtH / 4, false, hdr);
            aoA = LoadTarget(rtW / 2, rtH / 2, false, false);
            aoB = LoadTarget(rtW / 2, rtH / 2, false, false);
            raysRT = LoadTarget(rtW / 2, rtH / 2, false, hdr);
            Log.Write($"Render targets {rtW}x{rtH} (scale {RenderScale:0.00}, hdr {hdr})");
        }
        int want = ShadowQuality switch { 0 => 0, 1 => 1024, 2 => 2048, _ => 4096 };
        if (want != shadowSize)
        {
            if (shadowRT.Id != 0) { Rlgl.UnloadTexture(shadowRT.Depth.Id); Rlgl.UnloadFramebuffer(shadowRT.Id); shadowRT = default; }
            shadowSize = want;
            if (want > 0)
            {
                var rt = new RenderTexture2D();
                rt.Id = Rlgl.LoadFramebuffer();
                rt.Texture.Width = want; rt.Texture.Height = want;
                Rlgl.EnableFramebuffer(rt.Id);
                rt.Depth.Id = Rlgl.LoadTextureDepth(want, want, false);
                rt.Depth.Width = want; rt.Depth.Height = want; rt.Depth.Format = (PixelFormat)19; rt.Depth.Mipmaps = 1;
                Rlgl.FramebufferAttach(rt.Id, rt.Depth.Id, FramebufferAttachType.Depth, FramebufferAttachTextureType.Texture2D, 0);
                bool ok = Rlgl.FramebufferComplete(rt.Id);
                Rlgl.DisableFramebuffer();
                if (ok) { shadowRT = rt; worldMat.Maps[(int)MaterialMapIndex.Occlusion].Texture = rt.Depth; }
                else { Log.Write("Shadow framebuffer incomplete; shadows disabled"); shadowSize = 0; ShadowQuality = 0; }
            }
            else worldMat.Maps[(int)MaterialMapIndex.Occlusion].Texture = default;
        }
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

    public static void Add(int mesh, Matrix4x4 m, Vector3 col, int type = 0, float emi = 0, float extra = 0)
        => Push(opaque[mesh], Pack(m, col, type, emi, extra));
    public static void Add(MeshKind k, Matrix4x4 m, Vector3 col, int type = 0, float emi = 0, float extra = 0)
        => Push(opaque[(int)k], Pack(m, col, type, emi, extra));

    public static void AddGlow(int mesh, Matrix4x4 m, Vector3 col, float emi = 1)
        => Push(additive[mesh], Pack(m, col, Shaders.Emissive, emi, 1));
    public static void AddGlow(MeshKind k, Matrix4x4 m, Vector3 col, float emi = 1) => AddGlow((int)k, m, col, emi);

    public static void AddSkinned(Mesh mesh, Vector3 col, int type, float emi, float extra)
        => skinned.Add((mesh, Pack(Matrix4x4.Identity, col, type, emi, extra)));

    public static void Box(Vector3 center, Vector3 size, Vector3 col, int type = 0, float emi = 0, float extra = 0)
        => Add(MeshKind.Cube, MX.Box(center, size), col, type, emi, extra);

    public static void BoxYaw(Vector3 center, float yaw, Vector3 size, Vector3 col, int type = 0, float emi = 0, float extra = 0)
        => Add(MeshKind.Cube, MX.BoxYaw(center, yaw, size), col, type, emi, extra);

    public static void Part(MeshKind k, Vector3 pos, Quaternion q, Vector3 scale, Vector3 col, int type = 0, float emi = 0, float extra = 0)
        => Add(k, MX.Compose(pos, q, scale), col, type, emi, extra);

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

    public static void AddLight(Vector3 p, float radius, Vector3 col) => lights.Add(new Light { P = p, R = radius, C = col });

    // ---------- frame ----------
    static void RenderShadows()
    {
        if (shadowSize == 0) return;
        // lower shadow settings refresh the shadow map every other frame
        if (ShadowQuality < 3 && (shadowFrame++ & 1) == 1) return;
        var up = MathF.Abs(SunDir.Y) > 0.95f ? Vector3.UnitZ : Vector3.UnitY;
        var fwd = -SunDir;
        var right = Vector3.Normalize(Vector3.Cross(fwd, up));
        var upv = Vector3.Cross(right, fwd);
        float texel = ShadowExtent / shadowSize;
        Raylib.SetShaderValue(world, uShadowTaps, ShadowTaps, ShaderUniformDataType.Int);
        var f = ShadowFocus;
        float sr = Vector3.Dot(f, right), su = Vector3.Dot(f, upv);
        f += right * (MathF.Floor(sr / texel) * texel - sr) + upv * (MathF.Floor(su / texel) * texel - su);
        var lightCam = new Camera3D { Position = f + SunDir * 3500, Target = f, Up = upv, FovY = ShadowExtent, Projection = CameraProjection.Orthographic };

        Raylib.BeginTextureMode(shadowRT);
        Raylib.ClearBackground(Color.White);
        Rlgl.SetClipPlanes(50.0, 7500.0);
        Raylib.BeginMode3D(lightCam);
        var lightVP = Raymath.MatrixMultiply(Rlgl.GetMatrixModelview(), Rlgl.GetMatrixProjection());
        Rlgl.SetCullFace(0); // cull front faces: draw back faces into the map
        for (int k = 0; k < opaque.Count; k++)
        {
            if (k == (int)MeshKind.Terrain || k == (int)MeshKind.Ocean) continue;
            var b = opaque[k];
            if (b.N == 0) continue;
            Raylib.DrawMeshInstanced(meshes[k], shadowMat, b.M, b.N);
            DrawCalls++;
        }
        foreach (var s in skinned) Raylib.DrawMeshInstanced(s.mesh, shadowMat, new[] { s.m }, 1);
        Rlgl.SetCullFace(1);
        Raylib.EndMode3D();
        Raylib.EndTextureMode();
        Raylib.SetShaderValueMatrix(world, uLightVP, lightVP);
        Raylib.SetShaderValue(world, uShadowTexel, 1f / shadowSize, ShaderUniformDataType.Float);
    }

    public static void RenderScene(Camera3D cam, float time, Action drawTransparent)
    {
        EnsureTargets();
        DrawCalls = 0;
        VertsLastFrame = vertsAcc; vertsAcc = 0;
        RenderShadows();
        Raylib.SetShaderValue(world, uShadowOn, shadowSize > 0 ? 1f : 0f, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(world, uLowQ, LowQ ? 1f : 0f, ShaderUniformDataType.Float);

        lastCam = cam;
        Raylib.BeginTextureMode(sceneRT);
        Raylib.ClearBackground(new Color(20, 22, 34, 255));
        Rlgl.SetClipPlanes(1.5, 16000.0);
        Raylib.BeginMode3D(cam);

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

        for (int i = 0; i < lights.Count; i++)
        {
            var l = lights[i];
            float d = Vector3.Distance(l.P, vp);
            l.Score = d / (l.R + 1f) - l.C.Length() * 0.1f;
            lights[i] = l;
        }
        lights.Sort((a, b) => a.Score.CompareTo(b.Score));
        int lc = Math.Min(Math.Min(24, MaxLights), lights.Count);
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
        var sky = new Matrix4x4[] { Pack(MX.Box(vp, new Vector3(14000)), Vector3.One, Shaders.Sky, 0, 0) };
        Raylib.DrawMeshInstanced(meshes[(int)MeshKind.SphereHi], worldMat, sky, 1);
        Rlgl.EnableDepthMask();
        Rlgl.EnableBackfaceCulling();

        for (int k = 0; k < opaque.Count; k++)
        {
            var b = opaque[k];
            if (b.N == 0) continue;
            bool twoSided = k == (int)MeshKind.Ocean || k == (int)MeshKind.Terrain;
            if (twoSided) Rlgl.DisableBackfaceCulling();
            Raylib.DrawMeshInstanced(meshes[k], worldMat, b.M, b.N);
            vertsAcc += (long)meshes[k].VertexCount * b.N;
            if (DumpBreakdown) Log.Write($"  mesh {k}: {b.N} instances x {meshes[k].VertexCount} verts = {(long)meshes[k].VertexCount * b.N / 1000}k");
            if (twoSided) Rlgl.EnableBackfaceCulling();
            DrawCalls++;
            b.N = 0;
        }
        foreach (var s in skinned) { Raylib.DrawMeshInstanced(s.mesh, worldMat, new[] { s.m }, 1); DrawCalls++; vertsAcc += s.mesh.VertexCount; if (DumpBreakdown) Log.Write($"  skinned: {s.mesh.VertexCount} verts"); }
        DumpBreakdown = false;
        skinned.Clear();

        drawTransparent?.Invoke();

        Rlgl.DrawRenderBatchActive();
        Raylib.BeginBlendMode(BlendMode.Additive);
        Rlgl.DisableDepthMask();
        Rlgl.DisableBackfaceCulling();
        for (int k = 0; k < additive.Count; k++)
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

    public static void DiscardQueued()
    {
        foreach (var b in opaque) b.N = 0;
        foreach (var b in additive) b.N = 0;
        skinned.Clear();
        lights.Clear();
    }

    static void Blit(RenderTexture2D src, int sw, int sh, int dw, int dh)
        => Raylib.DrawTexturePro(src.Texture, new Rectangle(0, 0, sw, -sh), new Rectangle(0, 0, dw, dh), Vector2.Zero, 0, Color.White);

    public static void PostProcessToScreen(float time)
    {
        int qw = rtW / 4, qh = rtH / 4, hw = rtW / 2, hh = rtH / 2;
        // ---- bloom (HDR bright pass + separable blur) ----
        if (BloomOn)
        {
            Raylib.BeginTextureMode(bloomA);
            Raylib.ClearBackground(Color.Black);
            Raylib.BeginShaderMode(bright);
            Raylib.SetShaderValue(bright, uThreshold, hdr ? 0.95f : 0.6f, ShaderUniformDataType.Float);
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
        else { Raylib.BeginTextureMode(bloomA); Raylib.ClearBackground(Color.Black); Raylib.EndTextureMode(); }

        // ---- ambient occlusion (half resolution, depth based) ----
        bool ao = SSAOOn && sceneRT.Depth.Id != 0;
        if (ao)
        {
            float tanHalf = MathF.Tan(lastCam.FovY * MathF.PI / 360f);
            Raylib.BeginTextureMode(aoA);
            Raylib.BeginShaderMode(ssaoSh);
            Raylib.SetShaderValueTexture(ssaoSh, uSsDepth, sceneRT.Depth);
            Raylib.SetShaderValue(ssaoSh, uSsProj, new Vector2(tanHalf * rtW / rtH, tanHalf), ShaderUniformDataType.Vec2);
            Raylib.SetShaderValue(ssaoSh, uSsNear, 1.5f, ShaderUniformDataType.Float);
            Raylib.SetShaderValue(ssaoSh, uSsFar, 16000f, ShaderUniformDataType.Float);
            Raylib.SetShaderValue(ssaoSh, uSsTexel, new Vector2(1f / hw, 1f / hh), ShaderUniformDataType.Vec2);
            Raylib.SetShaderValue(ssaoSh, uSsRadius, 7f, ShaderUniformDataType.Float);
            Raylib.SetShaderValue(ssaoSh, uSsSamples, SSAOSamples, ShaderUniformDataType.Int);
            Blit(sceneRT, rtW, rtH, hw, hh);
            Raylib.EndShaderMode();
            Raylib.EndTextureMode();
            Raylib.BeginTextureMode(aoB);
            Raylib.BeginShaderMode(aoBlurSh);
            Raylib.SetShaderValue(aoBlurSh, uAbTexel, new Vector2(1f / hw, 1f / hh), ShaderUniformDataType.Vec2);
            Blit(aoA, hw, hh, hw, hh);
            Raylib.EndShaderMode();
            Raylib.EndTextureMode();
        }

        // ---- volumetric sun shafts ----
        float raysVis = 0;
        if (GodRaysOn && sceneRT.Depth.Id != 0)
        {
            var fwd = Vector3.Normalize(lastCam.Target - lastCam.Position);
            float facing = Vector3.Dot(fwd, SunDir);
            if (facing > 0.05f)
            {
                var sp = Raylib.GetWorldToScreenEx(lastCam.Position + SunDir * 8000f, lastCam, rtW, rtH);
                var uv = new Vector2(sp.X / rtW, 1f - sp.Y / rtH);
                float edge = MathF.Max(MathF.Abs(uv.X - 0.5f), MathF.Abs(uv.Y - 0.5f));
                raysVis = MX.Sat((facing - 0.05f) * 3f) * MX.Sat(1.6f - edge * 1.6f);
                if (raysVis > 0.01f)
                {
                    Raylib.BeginTextureMode(raysRT);
                    Raylib.ClearBackground(Color.Black);
                    Raylib.BeginShaderMode(raysSh);
                    Raylib.SetShaderValueTexture(raysSh, uRyDepth, sceneRT.Depth);
                    Raylib.SetShaderValue(raysSh, uRySun, uv, ShaderUniformDataType.Vec2);
                    Raylib.SetShaderValue(raysSh, uRyTint, SunCol, ShaderUniformDataType.Vec3);
                    Raylib.SetShaderValue(raysSh, uRyVis, raysVis, ShaderUniformDataType.Float);
                    Blit(sceneRT, rtW, rtH, hw, hh);
                    Raylib.EndShaderMode();
                    Raylib.EndTextureMode();
                }
            }
        }

        Raylib.BeginShaderMode(composite);
        Raylib.SetShaderValueTexture(composite, uBloomTex, bloomA.Texture);
        Raylib.SetShaderValueTexture(composite, uAoTex, aoB.Texture);
        Raylib.SetShaderValueTexture(composite, uRaysTex, raysRT.Texture);
        Raylib.SetShaderValue(composite, uAoAmt, ao ? 1f : 0f, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(composite, uRaysAmt, raysVis > 0.01f ? 1f : 0f, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(composite, uBloomAmt, BloomOn ? BloomAmt : 0f, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(composite, uAberr, Aberration, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(composite, uVig, 0.5f, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(composite, uDamage, Damage, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(composite, uLetter, Letterbox, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(composite, uCTime, time, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(composite, uSat, Saturation, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(composite, uExpo, Exposure, ShaderUniformDataType.Float);
        Raylib.SetShaderValue(composite, uTint, Tint, ShaderUniformDataType.Vec3);
        Raylib.SetShaderValue(composite, uTexel, new Vector2(1f / rtW, 1f / rtH), ShaderUniformDataType.Vec2);
        Raylib.SetShaderValue(composite, uCLowQ, LowQ ? 1f : 0f, ShaderUniformDataType.Float);
        Blit(sceneRT, rtW, rtH, Raylib.GetScreenWidth(), Raylib.GetScreenHeight());
        Raylib.EndShaderMode();
    }

    // ---------- immediate-mode helpers ----------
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

    static Mesh FromLists(List<Vector3> v, List<Vector3> n, List<int> idx)
    {
        // make every triangle face along its vertex normals
        for (int t = 0; t < idx.Count; t += 3)
        {
            var fn = Vector3.Cross(v[idx[t + 1]] - v[idx[t]], v[idx[t + 2]] - v[idx[t]]);
            if (Vector3.Dot(fn, n[idx[t]] + n[idx[t + 1]] + n[idx[t + 2]]) < 0) (idx[t + 1], idx[t + 2]) = (idx[t + 2], idx[t + 1]);
        }
        var fv = new float[v.Count * 3]; var fnn = new float[v.Count * 3];
        for (int i = 0; i < v.Count; i++) { fv[i * 3] = v[i].X; fv[i * 3 + 1] = v[i].Y; fv[i * 3 + 2] = v[i].Z; fnn[i * 3] = n[i].X; fnn[i * 3 + 1] = n[i].Y; fnn[i * 3 + 2] = n[i].Z; }
        return BuildMesh(fv, fnn, new float[v.Count * 2], idx.Select(i => (ushort)i).ToArray());
    }

    static Mesh GenSphere(int rings, int segs)
    {
        var v = new List<Vector3>(); var n = new List<Vector3>(); var idx = new List<int>();
        for (int r = 0; r <= rings; r++)
        {
            float phi = MathF.PI * r / rings;
            for (int s = 0; s <= segs; s++)
            {
                float th = MathF.PI * 2 * s / segs;
                var d = new Vector3(MathF.Sin(phi) * MathF.Cos(th), MathF.Cos(phi), MathF.Sin(phi) * MathF.Sin(th));
                v.Add(d * 0.5f); n.Add(d);
            }
        }
        for (int r = 0; r < rings; r++)
            for (int s = 0; s < segs; s++)
            {
                int a = r * (segs + 1) + s, b = a + segs + 1;
                idx.AddRange(new[] { a, b, a + 1, a + 1, b, b + 1 });
            }
        return FromLists(v, n, idx);
    }

    static Mesh GenCylinder(int seg)
    {
        var v = new List<Vector3>(); var n = new List<Vector3>(); var idx = new List<int>();
        for (int i = 0; i <= seg; i++)
        {
            float a = MathF.PI * 2 * i / seg; var d = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
            v.Add(d * 0.5f); n.Add(d); v.Add(d * 0.5f + Vector3.UnitY); n.Add(d);
        }
        for (int i = 0; i < seg; i++) { int a = i * 2; idx.AddRange(new[] { a, a + 1, a + 2, a + 1, a + 3, a + 2 }); }
        foreach (float y in new[] { 0f, 1f })
        {
            var nn = y > 0 ? Vector3.UnitY : -Vector3.UnitY;
            int c = v.Count; v.Add(new Vector3(0, y, 0)); n.Add(nn);
            for (int i = 0; i <= seg; i++) { float a = MathF.PI * 2 * i / seg; v.Add(new Vector3(MathF.Cos(a) * 0.5f, y, MathF.Sin(a) * 0.5f)); n.Add(nn); }
            for (int i = 0; i < seg; i++) idx.AddRange(new[] { c, c + 1 + i, c + 2 + i });
        }
        return FromLists(v, n, idx);
    }

    static Mesh GenCone(int seg)
    {
        var v = new List<Vector3>(); var n = new List<Vector3>(); var idx = new List<int>();
        for (int i = 0; i <= seg; i++)
        {
            float a = MathF.PI * 2 * i / seg, am = MathF.PI * 2 * (i + 0.5f) / seg;
            var d = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
            v.Add(d * 0.5f); n.Add(Vector3.Normalize(new Vector3(d.X, 0.5f, d.Z)));
            v.Add(Vector3.UnitY); n.Add(Vector3.Normalize(new Vector3(MathF.Cos(am), 0.5f, MathF.Sin(am))));
        }
        for (int i = 0; i < seg; i++) { int a = i * 2; idx.AddRange(new[] { a, a + 1, a + 2 }); }
        int c = v.Count; v.Add(Vector3.Zero); n.Add(-Vector3.UnitY);
        for (int i = 0; i <= seg; i++) { float a = MathF.PI * 2 * i / seg; v.Add(new Vector3(MathF.Cos(a) * 0.5f, 0, MathF.Sin(a) * 0.5f)); n.Add(-Vector3.UnitY); }
        for (int i = 0; i < seg; i++) idx.AddRange(new[] { c, c + 1 + i, c + 2 + i });
        return FromLists(v, n, idx);
    }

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

    public static Mesh BuildMesh(float[] verts, float[] normals, float[] uvs, ushort[] indices, byte[] colors = null, bool dynamic = false)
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
        if (colors != null)
        {
            m.Colors = (byte*)Raylib.MemAlloc((uint)colors.Length);
            for (int i = 0; i < colors.Length; i++) m.Colors[i] = colors[i];
        }
        Raylib.UploadMesh(ref m, dynamic);
        return m;
    }

    public static void UpdateVertices(Mesh m, float[] pos, float[] nrm)
    {
        fixed (float* p = pos) Raylib.UpdateMeshBuffer(m, Mesh.VboIdIndexVertices, p, pos.Length * 4, 0);
        fixed (float* n = nrm) Raylib.UpdateMeshBuffer(m, Mesh.VboIdIndexNormals, n, nrm.Length * 4, 0);
    }
}
