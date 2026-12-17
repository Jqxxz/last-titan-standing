using System.Numerics;
using Raylib_cs;

namespace LastTitan;

/// <summary>Skeletal animation and rendering for the player titan: planted feet with IK, weight shift,
/// layered upper-body poses, head aim, jointed jaw and a dragged tail.</summary>
public partial class PlayerTitan
{
    class Foot
    {
        public Vector3 Plant, From, Cur;
        public float PlantYaw, FromYaw, CurYaw, T, Dur, Pitch;
        public bool Swing;
    }

    BipedSpec spec;
    readonly BonePose[] pose = new BonePose[B.Count];
    readonly Vector3[] tail = new Vector3[B.TailN + 1];
    readonly Foot[] feet = { new Foot(), new Foot() };
    bool rigInit;
    int lastStepped = 1;
    float time;
    float walkBlend, lean, roll, sway, hipsDrop, breathe;
    float jawOpen, headPitch, headYawOff, chestTwist, chestPitch;
    float swingR, swingL, smash, stompLift, roarPose, chargePose, spinOffset, hurtJerk;
    Quaternion bodyQ = Quaternion.Identity;

    public Vector3 FootPos(int i) => feet[i].Cur;
    float H0(int b) => spec.Heads[b].Y;

    void InitRig()
    {
        spec = TitanShapes.Get(St.Def);
        float s = S;
        var qy = MX.YawQ(Yaw);
        for (int i = 0; i < 2; i++)
        {
            var f = feet[i];
            f.Plant = f.Cur = Ground(Pos + Vector3.Transform(new Vector3(spec.Heads[i == 0 ? B.LFoot : B.RFoot].X, 0, 1) * s, qy));
            f.PlantYaw = f.CurYaw = Yaw;
        }
        rigInit = true;
    }

    static Vector3 Ground(Vector3 p) => p with { Y = MathF.Max(World.Height(p.X, p.Z), World.Height(p.X, p.Z)) };

    // ------------------------------------------------------------------ animation
    void Animate(float dt, float spd, GameSession g)
    {
        if (!rigInit) InitRig();
        float s = S;
        float run = MX.Sat(spd / (St.Speed * 1.8f));
        walkBlend = MX.Damp(walkBlend, Grounded ? MX.Sat(spd / (St.Speed * 0.5f)) : 0, 6f, dt);
        breathe += dt * (1.1f + run * 2f);

        // ---- pose layers ----
        float u = Cur != Move.None ? MoveT / MoveDur : 0;
        float bell(float a, float b) => MX.Sat(MathF.Sin(MX.Sat((u - a) / (b - a)) * MathF.PI));
        float clawTarget(Move m) => Cur != m ? 0 : u < 0.35f ? -MX.Smooth(0, 0.35f, u) : 1 - MX.Smooth(0.75f, 1f, u) * 0.6f;
        swingR = MX.Damp(swingR, clawTarget(Move.Claw1), u < 0.35f ? 10 : 22, dt);
        swingL = MX.Damp(swingL, clawTarget(Move.Claw2), u < 0.35f ? 10 : 22, dt);
        smash = MX.Damp(smash, Cur == Move.Smash ? (u < 0.5f ? u / 0.5f : 1 + MX.Smooth(0.5f, 0.62f, u)) : Pounding ? 0.9f : landSquash > 0.9f ? 1.6f : 0, u < 0.5f ? 9 : 25, dt);
        stompLift = MX.Damp(stompLift, Cur == Move.Stomp ? (u < 0.45f ? MX.Smooth(0, 0.45f, u) : MathF.Max(0, 1 - (u - 0.45f) * 14)) : 0, 18, dt);
        roarPose = MX.Damp(roarPose, Cur == Move.Roar ? bell(0.04f, 0.96f) : (Cur == Move.Special && CurrentSpecial.Id == "rage" ? bell(0, 1) : 0), 5, dt);
        bool charging = Breath is BreathState.Charging or BreathState.Firing || (Cur == Move.Special && CurrentSpecial.Id != "rage");
        chargePose = MX.Damp(chargePose, charging ? 1 : 0, 4, dt);
        spinOffset = Cur == Move.Tail ? MX.Smooth(0.08f, 0.85f, u) * MathF.PI * 2 : 0;
        hurtJerk = MX.Damp(hurtJerk, HurtFlash > 0.7f ? 1 : 0, 12, dt);
        jawOpen = MX.Damp(jawOpen, Breath == BreathState.Firing ? 1f : roarPose > 0.2f ? roarPose * (0.85f + 0.15f * MathF.Sin(time * 30)) :
            chargePose * 0.3f + (Cur is Move.Claw1 or Move.Claw2 or Move.Smash ? 0.35f : 0) + hurtJerk * 0.4f, 12, dt);
        float twistTarget = swingR * 0.42f - swingL * 0.42f + (Cur == Move.Smash ? 0 : 0);
        chestTwist = MX.Damp(chestTwist, twistTarget, 14, dt);
        chestPitch = MX.Damp(chestPitch, smash > 1 ? 0.42f : smash * -0.18f + chargePose * 0.12f - roarPose * 0.32f + hurtJerk * -0.15f, 9, dt);

        // head aim
        float targetPitch = 0, targetYawOff = MathF.Sin(time * 0.37f) * 0.12f * (1 - walkBlend);
        if (Breath is BreathState.Charging or BreathState.Firing)
        {
            var ad = AimPoint - (Pos + Vector3.UnitY * 50 * s);
            float flat = MathF.Sqrt(ad.X * ad.X + ad.Z * ad.Z);
            targetPitch = MX.Clamp(MathF.Atan2(ad.Y, flat), -0.75f, 0.6f);
            targetYawOff = MX.Clamp(MX.WrapAngle(MX.YawOf(ad) - Yaw), -0.6f, 0.6f);
        }
        targetPitch += roarPose * 0.85f + hurtJerk * 0.25f;
        targetYawOff += chestTwist * 0.6f;
        headPitch = MX.Damp(headPitch, targetPitch, 7, dt);
        headYawOff = MX.Damp(headYawOff, targetYawOff, 7, dt);

        // ---- feet ----
        var qy = MX.YawQ(Yaw + spinOffset);
        UpdateFeet(dt, spd, run, qy, g);

        // ---- hips and body ----
        float hipH = H0(B.Hips) * s;
        float groundY = (feet[0].Plant.Y + feet[1].Plant.Y) * 0.5f;
        float baseY = Grounded ? MathF.Max(Pos.Y, groundY) : Pos.Y;
        float swingT = feet[0].Swing ? feet[0].T : feet[1].Swing ? feet[1].T : 0;
        float bob = (MathF.Sin(swingT * MathF.PI) * 0.9f - 0.9f) * s * walkBlend - run * 1.6f * s;
        int stance = feet[0].Swing ? 1 : feet[1].Swing ? 0 : -1;
        float swayT = stance == 0 ? 1 : stance == 1 ? -1 : 0;
        sway = MX.Damp(sway, swayT * walkBlend, 5, dt);
        hipsDrop = MX.Damp(hipsDrop, (smash > 1 ? 3.5f : 0) + stompLift * 1.2f + chargePose * 1.6f + roarPose * -0.8f + landSquash * 4.5f + (DashT > 0 ? 2f : 0), landSquash > 0.5f ? 20 : 8, dt);
        float leanT = 0.2f + run * 0.2f + chargePose * 0.08f - roarPose * 0.15f + (smash > 1 ? 0.15f : 0) + (DashT > 0 ? 0.35f : 0) + (Pounding ? -0.1f : 0);
        lean = MX.Damp(lean, leanT, DashT > 0 ? 10 : 4, dt);
        roll = MX.Damp(roll, -sway * 0.045f + stompLift * 0.1f, 6, dt);
        var hipsPos = new Vector3(Pos.X, baseY + hipH + bob - hipsDrop * s + MathF.Sin(breathe) * 0.25f * s, Pos.Z)
                    + Vector3.Transform(new Vector3(sway * 1.3f * s, 0, 0), qy);
        if (Dead)
        {
            float k = MX.Smooth(0, 2.4f, DeathT);
            hipsPos.Y = MX.Lerp(hipsPos.Y, groundY + 9 * s, k);
            bodyQ = qy * MX.RotZ(k * 1.4f) * MX.RotX(k * 0.2f);
        }
        else bodyQ = qy * MX.RotX(lean) * MX.RotZ(roll);

        BuildPose(hipsPos, qy, s);
        UpdateTail(dt, qy, s);
        for (int i = 0; i < B.TailN; i++)
        {
            int b = B.Tail0 + i;
            var restDir = spec.Heads[i + 1 < B.TailN ? b + 1 : b] - spec.Heads[b];
            if (i + 1 >= B.TailN) restDir = spec.TailTip - spec.Heads[b];
            pose[b] = new BonePose(tail[i], MX.FromTo(Vector3.Transform(restDir, qy), tail[i + 1] - tail[i]) * qy);
        }

        var head = pose[B.Head];
        HeadPos = SkinnedModel.Attach(head, spec.Heads[B.Head], spec.Heads[B.Head] + new Vector3(0, 0, 3), s);
        HeadFwd = Vector3.Transform(Vector3.UnitZ, head.Rot);
        MouthPos = SkinnedModel.Attach(head, spec.Heads[B.Head], spec.Mouth, s);
    }

    void UpdateFeet(float dt, float spd, float run, Quaternion qy, GameSession g)
    {
        float s = S;
        float dur = MX.Lerp(0.62f, 0.3f, run) * MathF.Sqrt(s);
        var lead = MX.Flat(Vel) * (dur * 0.55f + 0.12f);
        for (int i = 0; i < 2; i++)
        {
            var f = feet[i];
            int fb = i == 0 ? B.LFoot : B.RFoot;
            var neutral = Pos + Vector3.Transform(new Vector3(spec.Heads[fb].X * 0.95f, 0, 1.2f) * s, qy);
            if (!Grounded && !Dead)
            {
                var tuck = neutral + Vector3.UnitY * (6 * s);
                f.Cur = MX.Damp(f.Cur, tuck with { Y = Pos.Y + 5 * s }, 10, dt);
                f.Plant = Ground(f.Cur); f.PlantYaw = f.CurYaw = Yaw; f.Swing = false; f.Pitch = 0.3f;
                continue;
            }
            if (f.Swing)
            {
                f.T += dt / f.Dur;
                var to = Ground(neutral + lead);
                float e = MX.Smooth(0, 1, MathF.Min(f.T, 1));
                float lift = (2.5f + 5f * run) * s + (i == 1 ? stompLift * 0 : 0);
                f.Cur = Vector3.Lerp(f.From, to, e) + Vector3.UnitY * MathF.Sin(MathF.Min(f.T, 1) * MathF.PI) * lift;
                f.CurYaw = MX.Lerp(f.FromYaw, f.FromYaw + MX.WrapAngle(Yaw - f.FromYaw), e);
                f.Pitch = MathF.Sin(MathF.Min(f.T, 1) * MathF.PI * 2) * -0.35f;
                if (f.T >= 1)
                {
                    f.Swing = false; f.Plant = to; f.PlantYaw = Yaw; f.Cur = to; f.Pitch = 0;
                    Footstep(to, run, g);
                }
            }
            else
            {
                f.Cur = f.Plant; f.CurYaw = f.PlantYaw;
                f.Pitch = MX.Damp(f.Pitch, 0, 10, dt);
            }
        }
        // stomp: lift the right foot high, slam it down ahead
        if (Cur == Move.Stomp && !Dead)
        {
            var f = feet[1];
            var ahead = Ground(Pos + Vector3.Transform(new Vector3(spec.Heads[B.RFoot].X, 0, 6) * s, qy));
            f.Swing = false;
            f.Cur = Vector3.Lerp(f.Plant, ahead, MX.Sat(stompLift * 2)) + Vector3.UnitY * stompLift * 16 * s;
            if (MoveT / MoveDur > 0.5f) f.Plant = ahead;
            f.Pitch = -stompLift * 0.4f;
        }
        if (Dead || Cur == Move.Stomp) return;

        // decide whether a foot needs to step
        bool any = feet[0].Swing || feet[1].Swing;
        bool overlapOk = run > 0.6f && (feet[0].Swing ? feet[0].T > 0.75f : feet[1].Swing ? feet[1].T > 0.75f : true);
        if (any && !overlapOk) return;
        int best = -1; float bestErr = 0;
        for (int i = 0; i < 2; i++)
        {
            var f = feet[i];
            if (f.Swing) continue;
            int fb = i == 0 ? B.LFoot : B.RFoot;
            var neutral = Pos + Vector3.Transform(new Vector3(spec.Heads[fb].X * 0.95f, 0, 1.2f) * s, qy) + lead;
            float err = MX.FlatDist(f.Plant, neutral) / s + MathF.Abs(MX.WrapAngle(f.PlantYaw - Yaw)) * 8f;
            if (i == lastStepped) err *= 0.7f;
            if (err > bestErr) { bestErr = err; best = i; }
        }
        float threshold = spd > 1 ? 3.2f : 5.5f;
        if (best >= 0 && bestErr > threshold)
        {
            var f = feet[best];
            f.Swing = true; f.T = 0; f.Dur = dur; f.From = f.Plant; f.FromYaw = f.PlantYaw;
            lastStepped = best;
        }
    }

    void Footstep(Vector3 p, float run, GameSession g)
    {
        float s = S;
        Effects.Dust(p, 10 * s, 4 + (int)(run * 4));
        Effects.GroundCrack(p, 9 * s);
        World.Damage(p + Vector3.UnitY * 2, 8 * s, 220, DmgSrc.Body);
        CameraRig.Shake(0.14f + run * 0.16f);
        Sfx.Play(Snd.Stomp, 0.3f + run * 0.15f, MX.R(1.15f, 1.4f), p, 0.12f);
        if (World.Height(p.X, p.Z) < World.WaterLevel)
            for (int i = 0; i < 10; i++)
                Effects.Emit(p with { Y = World.WaterLevel + 1 } + MX.RUnit() * 4 * s, MX.RUnit() * 10 + Vector3.UnitY * MX.R(14, 26), 1.5f, 5 * s, 12 * s,
                    new Color(210, 225, 235, 210), new Color(210, 225, 235, 0), false, 0.6f, 25f);
    }

    void BuildPose(Vector3 hipsPos, Quaternion qy, float s)
    {
        var R = spec.Heads;
        BonePose P(int parent, int bone, Quaternion rot) => new(pose[parent].Pos + Vector3.Transform((R[bone] - R[parent]) * s, pose[parent].Rot), rot);
        float br = MathF.Sin(breathe) * 0.025f;

        pose[B.Hips] = new BonePose(hipsPos, bodyQ);
        pose[B.Spine] = P(B.Hips, B.Spine, bodyQ * Quaternion.CreateFromYawPitchRoll(chestTwist * 0.4f, chestPitch * 0.4f, 0));
        pose[B.Chest] = P(B.Spine, B.Chest, pose[B.Spine].Rot * Quaternion.CreateFromYawPitchRoll(chestTwist * 0.6f, chestPitch * 0.6f - br, 0));
        var headQ = Dead ? bodyQ : MX.YawQ(Yaw + spinOffset + headYawOff) * MX.RotX(-headPitch + 0.06f + MathF.Sin(breathe * 0.5f) * 0.02f);
        pose[B.Neck] = P(B.Chest, B.Neck, Quaternion.Slerp(pose[B.Chest].Rot, headQ, 0.5f));
        pose[B.Head] = P(B.Neck, B.Head, headQ);
        pose[B.Jaw] = P(B.Head, B.Jaw, headQ * MX.RotX(jawOpen * 0.6f));

        // arms: desired directions in chest space (+X = the titan's left)
        var chest = pose[B.Chest];
        for (int side = 0; side < 2; side++)
        {
            float sx = side == 0 ? 1 : -1;
            int up = side == 0 ? B.LUp : B.RUp, fore = up + 1, hand = up + 2;
            float sw = side == 0 ? swingL : swingR;
            var uD = new Vector3(sx * 0.42f, -0.6f, 0.68f);
            var fD = new Vector3(sx * 0.12f, 0.12f, 1f);
            float armSwing = MathF.Sin(breathe * 0.5f + side * MathF.PI) * 0.0f;
            if (walkBlend > 0.05f)
            {
                float ph = (feet[side].Swing ? feet[side].T : 0) - (feet[1 - side].Swing ? feet[1 - side].T : 0);
                uD.Z += ph * 0.35f * walkBlend; fD.Y += MathF.Abs(ph) * 0.2f;
            }
            if (sw < 0) { float k = -sw; uD = Vector3.Lerp(uD, new(sx * 1f, 0.55f, -0.25f), k); fD = Vector3.Lerp(fD, new(sx * 0.45f, 0.9f, 0.1f), k); }
            else if (sw > 0) { uD = Vector3.Lerp(uD, new(-sx * 0.55f, -0.12f, 0.95f), sw); fD = Vector3.Lerp(fD, new(-sx * 0.95f, -0.3f, 0.4f), sw); }
            if (smash > 0)
            {
                bool down = smash > 1;
                float k = MathF.Min(smash, 1);
                uD = Vector3.Lerp(uD, down ? new(sx * 0.15f, -0.5f, 1f) : new(sx * 0.35f, 1f, 0.15f), k);
                fD = Vector3.Lerp(fD, down ? new(0, -0.95f, 0.35f) : new(-sx * 0.1f, 0.75f, 0.5f), k);
            }
            if (roarPose > 0) { uD = Vector3.Lerp(uD, new(sx * 1f, 0.2f, 0.35f), roarPose); fD = Vector3.Lerp(fD, new(sx * 0.55f, 0.55f, 0.6f), roarPose); }
            if (chargePose > 0 && sw == 0 && smash == 0) { uD = Vector3.Lerp(uD, new(sx * 0.55f, -0.6f, -0.15f), chargePose * 0.7f); fD = Vector3.Lerp(fD, new(sx * 0.3f, -0.35f, 0.85f), chargePose * 0.7f); }
            uD.Y += br * 2;

            var shoulder = P(B.Chest, up, chest.Rot);
            var uW = Vector3.Normalize(Vector3.Transform(Vector3.Normalize(uD), chest.Rot));
            var fW = Vector3.Normalize(Vector3.Transform(Vector3.Normalize(fD), chest.Rot));
            var restU = R[fore] - R[up]; var restF = R[hand] - R[fore];
            var uRot = MX.FromTo(Vector3.Transform(restU, chest.Rot), uW) * chest.Rot;
            pose[up] = new BonePose(shoulder.Pos, uRot);
            var elbow = shoulder.Pos + uW * spec.UpperArmLen * s;
            var fRot = MX.FromTo(Vector3.Transform(restF, uRot), fW) * uRot;
            pose[fore] = new BonePose(elbow, fRot);
            var wrist = elbow + fW * spec.ForeArmLen * s;
            pose[hand] = new BonePose(wrist, fRot * MX.RotX(0.25f + MathF.Abs(sw) * 0.3f));
        }

        // legs: two-bone IK to the planted feet, knees forward
        var fwd = Vector3.Transform(Vector3.UnitZ, qy);
        for (int side = 0; side < 2; side++)
        {
            int th = side == 0 ? B.LThigh : B.RThigh, sh = th + 1, ft = th + 2;
            var hip = P(B.Hips, th, bodyQ).Pos;
            var f = feet[side];
            var ankle = f.Cur + Vector3.UnitY * R[ft].Y * s;
            float L1 = spec.ThighLen * s, L2 = spec.ShinLen * s;
            var dv = ankle - hip; float d = dv.Length();
            var x = d > 1e-4f ? dv / d : -Vector3.UnitY;
            d = MX.Clamp(d, MathF.Abs(L1 - L2) + 0.01f, L1 + L2 - 0.01f);
            var pole = fwd - x * Vector3.Dot(fwd, x);
            pole = pole.LengthSquared() < 1e-6f ? fwd : Vector3.Normalize(pole);
            float a = (L1 * L1 - L2 * L2 + d * d) / (2 * d);
            float hgt = MathF.Sqrt(MathF.Max(L1 * L1 - a * a, 0));
            var knee = hip + x * a + pole * hgt;
            var ankleR = hip + x * d;
            var tRot = MX.FromTo(Vector3.Transform(R[sh] - R[th], qy), knee - hip) * qy;
            pose[th] = new BonePose(hip, tRot);
            var sRot = MX.FromTo(Vector3.Transform(R[ft] - R[sh], tRot), ankleR - knee) * tRot;
            pose[sh] = new BonePose(knee, sRot);
            pose[ft] = new BonePose(ankleR, MX.YawQ(f.CurYaw + spinOffset * (f.Swing ? 1 : 0)) * MX.RotX(f.Pitch));
        }
    }

    void UpdateTail(float dt, Quaternion qy, float s)
    {
        var R = spec.Heads;
        var root = pose[B.Hips].Pos + Vector3.Transform((R[B.Tail0] - R[B.Hips]) * s, bodyQ);
        if (!tailInit2)
        {
            for (int i = 0; i <= B.TailN; i++)
            {
                var rp = i < B.TailN ? R[B.Tail0 + i] : spec.TailTip;
                tail[i] = root + Vector3.Transform((rp - R[B.Tail0]) * s, qy);
            }
            tailInit2 = true;
        }
        tail[0] = root;
        for (int i = 1; i <= B.TailN; i++)
        {
            var a = i - 1 < B.TailN ? R[B.Tail0 + i - 1] : spec.TailTip;
            var b = i < B.TailN ? R[B.Tail0 + i] : spec.TailTip;
            float segLen = (b - a).Length() * s;
            float k = i / (float)B.TailN;
            var restDir = Vector3.Normalize(b - a);
            float swayAmt = (0.1f + k * 0.32f) * (1 - walkBlend * 0.35f) + walkBlend * 0.12f * k;
            var local = restDir + new Vector3(MathF.Sin(time * 1.6f - i * 0.42f + sway * 0.5f) * swayAmt, (roarPose * 0.25f - chargePose * 0.05f) * (1 - k), 0);
            var want = tail[i - 1] + Vector3.Normalize(Vector3.Transform(local, qy)) * segLen;
            tail[i] = MX.Damp(tail[i], want, MathF.Max(2.2f, 11f - i * 0.75f), dt);
            var dd = tail[i] - tail[i - 1]; float l = dd.Length();
            if (l > 0.001f) tail[i] = tail[i - 1] + dd / l * segLen;
            float gy = World.Height(tail[i].X, tail[i].Z) + MX.Lerp(7.4f, 0.6f, k) * s * 0.6f;
            if (tail[i].Y < gy) tail[i].Y = gy;
        }
    }
    bool tailInit2;

    // ------------------------------------------------------------------ rendering
    static Color ToColor(Vector3 c) => new((byte)(MX.Sat(c.X) * 255), (byte)(MX.Sat(c.Y) * 255), (byte)(MX.Sat(c.Z) * 255), (byte)255);

    public void Submit()
    {
        if (!rigInit) { InitRig(); Animate(0.016f, 0, null); }
        float s = S;
        var d = St.Def;
        float flash = HurtFlash * 0.55f;
        var tint = Vector3.Lerp(Vector3.One, new Vector3(2.2f, 0.6f, 0.5f), flash);
        float vein = St.Vein + (Raging ? 1.2f : 0) + chargePose * 0.35f;
        Renderer.VeinCol = Raging ? new Vector3(1f, 0.2f, 0.1f) : St.Glow;

        spec.Model.Skin(pose, s);
        Renderer.AddSkinned(spec.Model.Mesh, tint, Shaders.Skin, 0, vein);

        // eyes
        var head = pose[B.Head];
        var eyeCol = Raging ? new Vector3(1, 0.2f, 0.1f) : d.Eye;
        foreach (var e in spec.Eyes)
        {
            var ep = SkinnedModel.Attach(head, spec.Heads[B.Head], e, s);
            Renderer.Part(MeshKind.Sphere, ep, head.Rot, new Vector3(1.3f, 0.8f, 1.2f) * s, eyeCol, Shaders.Emissive, 2.6f);
            Renderer.AddGlow(MeshKind.Sphere, MX.Box(ep, new Vector3(2.6f * s)), eyeCol, 0.35f);
        }

        // dorsal plates: glow travels tail -> head while charging
        float glowBase = Breath == BreathState.Charging ? BreathT / ChargeTime : Breath == BreathState.Firing ? 1 : Cur == Move.Special ? MX.Sat(MoveT / (MoveDur * 0.6f)) : 0;
        var glow = Raging ? new Vector3(1f, 0.25f, 0.1f) : St.Glow;
        foreach (var pl in spec.Plates)
        {
            var bp = pose[pl.Bone];
            var p = SkinnedModel.Attach(bp, spec.Heads[pl.Bone], pl.Pos, s);
            var up = Vector3.Transform(pl.Up, bp.Rot);
            var dir = Vector3.Transform(pl.Dir, bp.Rot);
            float gk = MX.Sat(glowBase * 1.7f - (1 - pl.Order) * 0.7f);
            if (Breath == BreathState.Firing) gk = MathF.Max(gk, 0.8f + 0.2f * MathF.Sin(time * 30 + pl.Order * 20));
            if (Raging) gk = MathF.Max(gk, 0.55f + 0.2f * MathF.Sin(time * 8 + pl.Order * 9));
            gk = MathF.Max(gk, St.Vein * 0.22f);
            var col = Vector3.Lerp(d.Plate, glow * 1.2f, gk);
            var q = MX.Basis(up, dir);
            float sc = pl.Size * s * 0.62f;
            Renderer.Add(TitanShapes.Plate, MX.Compose(p - up * 1.4f * sc, q, new Vector3(sc)), col, Shaders.Plain, gk * 2.4f);
            if (gk > 0.05f) Renderer.AddGlow(TitanShapes.Plate, MX.Compose(p - up * 1.8f * sc, q, new Vector3(sc * 1.3f)), glow, gk * 0.4f);
        }
        if (glowBase > 0.1f || Raging) Renderer.AddLight(pose[B.Chest].Pos + Vector3.UnitY * 8 * s, 90 * s, glow * (Raging ? 1.2f : glowBase * 2.4f));
        if (St.FormIndex >= 3 && MX.Chance(0.5f)) Effects.GlowPuff(pose[B.Spine].Pos + MX.RUnit() * 16 * s, Vector3.UnitY * 12, 2.5f * s, ToColor(St.Glow), 0.8f);
        if (d.Id == "voltrex" && MX.Chance(0.3f + (Breath == BreathState.Firing ? 0.6f : 0)))
        {
            var pa = tail[MX.RI(0, B.TailN)] + MX.RUnit() * 4 * s;
            Effects.Arc(pa, pa + MX.RUnit() * 10 * s, new Vector3(0.85f, 0.6f, 1f));
        }
        if (Raging && MX.Chance(0.4f)) Effects.GlowPuff(pose[B.Spine].Pos + MX.RUnit() * 15 * s, Vector3.UnitY * 12, 3 * s, new Color(255, 80, 30, 255), 0.6f);

        // mouth glow while charging
        if (chargePose > 0.2f)
            Renderer.AddGlow(MeshKind.Sphere, MX.Compose(SkinnedModel.Attach(head, spec.Heads[B.Head], spec.Heads[B.Head] + new Vector3(0, -1.2f, 6), s), head.Rot, new Vector3(3.5f, 2f, 8) * s), St.Glow, 1.1f * chargePose);

        DrawBreath(s);
    }

    void DrawBreath(float s)
    {
        if (Breath == BreathState.Firing)
        {
            var bd = BeamEnd - BeamStart; float bl = bd.Length();
            if (bl < 1) return;
            bd /= bl;
            float flick = 0.85f + 0.15f * MathF.Sin(time * 50);
            // layered beam: white-hot core, coloured body, wide soft halo, twin spiralling filaments
            Renderer.GlowLimb(MeshKind.Cyl, BeamStart, BeamEnd, 1.3f * s * flick, new Vector3(1f, 1f, 1f), 1.8f);
            Renderer.GlowLimb(MeshKind.Cyl, BeamStart, BeamEnd, 3.0f * s * flick, St.Glow * 1.1f, 1.1f);
            Renderer.GlowLimb(MeshKind.Cyl, BeamStart, BeamEnd, 6.5f * s, St.Glow, 0.32f);
            Renderer.GlowLimb(MeshKind.Cyl, BeamStart, BeamEnd, 11f * s, St.Glow, 0.1f);
            var side = Vector3.Normalize(Vector3.Cross(bd, Vector3.UnitY));
            var upv = Vector3.Cross(side, bd);
            for (int h = 0; h < 2; h++)
            {
                Vector3 prev = BeamStart;
                int segs = Math.Clamp((int)(bl / 10), 6, 60);
                for (int i = 1; i <= segs; i++)
                {
                    float t = i / (float)segs * bl;
                    float a = time * 22 + t * 0.09f + h * MathF.PI;
                    float r = (3.2f + MathF.Sin(t * 0.05f + time * 9) * 0.8f) * s;
                    var p = BeamStart + bd * t + (side * MathF.Cos(a) + upv * MathF.Sin(a)) * r;
                    Renderer.GlowLimb(MeshKind.Cyl, prev, p, 0.45f * s, Vector3.Lerp(St.Glow, Vector3.One, 0.5f), 1.2f);
                    prev = p;
                }
            }
            for (int i = 0; i < 5; i++)
            {
                float t = MX.R(0, bl);
                Effects.GlowPuff(BeamStart + bd * t + MX.RUnit() * 3 * s, bd * 60 + MX.RUnit() * 10, 3.5f * s, ToColor(St.Glow), 0.25f);
            }
            float pulse = 1 + 0.15f * MathF.Sin(time * 40);
            Renderer.AddGlow(MeshKind.Sphere, MX.Box(BeamEnd, new Vector3(24 * s * pulse)), St.Glow, 1.2f * flick);
            Renderer.AddGlow(MeshKind.Sphere, MX.Box(BeamEnd, new Vector3(10 * s)), Vector3.One, 1.4f);
            Renderer.AddGlow(MeshKind.Sphere, MX.Box(BeamStart, new Vector3(9 * s)), Vector3.Lerp(St.Glow, Vector3.One, 0.6f), 1.3f);
        }
        else if (Breath == BreathState.Charging)
        {
            float k = BreathT / ChargeTime;
            Renderer.AddGlow(MeshKind.Sphere, MX.Box(MouthPos, new Vector3(5 * s * k)), St.Glow, 1.6f * k);
            for (int i = 0; i < 2; i++)
            {
                var from = MouthPos + MX.RUnit() * 14 * s;
                Effects.GlowPuff(from, (MouthPos - from) * 3.2f, 2.2f * s, ToColor(St.Glow), 0.3f);
            }
        }
    }
}
