using System.Numerics;
using Raylib_cs;

namespace LastTitan;

/// <summary>A posed bone: where its rest-pose head joint is now, and how it is rotated relative to rest.</summary>
public struct BonePose
{
    public Vector3 Pos;
    public Quaternion Rot;
    public BonePose(Vector3 p, Quaternion r) { Pos = p; Rot = r; }
}

/// <summary>A sculpted model with per-vertex bone weights, skinned on the CPU each frame into a dynamic GPU mesh.</summary>
public class SkinnedModel
{
    public readonly Vector3[] RestHeads;   // rest-pose joint position of each bone (model space, scale 1)
    readonly Vector3[] restPos, restNrm;
    readonly byte[] ids;
    readonly float[] wts;
    readonly float[] outPos, outNrm;
    readonly Matrix4x4[] skin;
    public Mesh Mesh;
    public int VertexCount => restPos.Length;

    public SkinnedModel(MeshBaker.Baked b, Vector3[] restHeads)
    {
        RestHeads = restHeads;
        restPos = b.Pos; restNrm = b.Nrm; ids = b.BoneIds; wts = b.Weights;
        outPos = new float[restPos.Length * 3];
        outNrm = new float[restPos.Length * 3];
        skin = new Matrix4x4[restHeads.Length];
        Mesh = MeshBaker.ToMesh(b, dynamic: true);
    }

    /// <summary>Deforms the mesh to the given pose (positions in world space) at the given scale.</summary>
    public void Skin(BonePose[] pose, float scale)
    {
        for (int i = 0; i < skin.Length; i++)
        {
            var p = pose[i];
            skin[i] = Matrix4x4.CreateTranslation(-RestHeads[i]) * Matrix4x4.CreateScale(scale)
                    * Matrix4x4.CreateFromQuaternion(p.Rot) * Matrix4x4.CreateTranslation(p.Pos);
        }
        int n = restPos.Length;
        const int chunk = 4096;
        Parallel.For(0, (n + chunk - 1) / chunk, c =>
        {
            int end = Math.Min(n, (c + 1) * chunk);
            for (int v = c * chunk; v < end; v++)
            {
                var rp = restPos[v]; var rn = restNrm[v];
                Vector3 P = Vector3.Zero, N = Vector3.Zero;
                int o = v * 4;
                for (int k = 0; k < 4; k++)
                {
                    float w = wts[o + k];
                    if (w <= 0) continue;
                    ref var m = ref skin[ids[o + k]];
                    P += Vector3.Transform(rp, m) * w;
                    N += Vector3.TransformNormal(rn, m) * w;
                }
                float nl = N.Length();
                if (nl > 1e-6f) N /= nl;
                outPos[v * 3] = P.X; outPos[v * 3 + 1] = P.Y; outPos[v * 3 + 2] = P.Z;
                outNrm[v * 3] = N.X; outNrm[v * 3 + 1] = N.Y; outNrm[v * 3 + 2] = N.Z;
            }
        });
        Renderer.UpdateVertices(Mesh, outPos, outNrm);
    }

    /// <summary>Transforms a rest-space point attached to a bone into the current pose.</summary>
    public static Vector3 Attach(in BonePose bp, Vector3 restHead, Vector3 restPoint, float scale)
        => bp.Pos + Vector3.Transform((restPoint - restHead) * scale, bp.Rot);
}
