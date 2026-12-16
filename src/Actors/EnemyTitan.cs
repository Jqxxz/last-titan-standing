using System.Numerics;
using Raylib_cs;

namespace LastTitan;

public class EnemyDef
{
    public string Name, Title;
    public float Hp, Scale, Speed, Damage;
    public Vector3 Skin, Crystal, Eye;
    public bool HasBeam;
    public int Points, Ep;
}

/// <summary>Quadruped crystal kaiju with a melee/charge/spit/slam/beam AI.</summary>
public class EnemyTitan
{
    public enum St { Emerge, Stalk, Windup, Attack, Recover, Stagger, Dead }
    public enum Atk { Swipe, Charge, Spit, Slam, Beam }

    public static readonly EnemyDef Skarrgoth = new()
    {
        Name = "SKARRGOTH", Title = "THE CRYSTAL DEVOURER", Hp = 4200, Scale = 1.3f, Speed = 24, Damage = 1,
        Skin = new(0.2f, 0.13f, 0.11f), Crystal = new(1f, 0.38f, 0.12f), Eye = new(1f, 0.85f, 0.2f), Points = 25000, Ep = 8
    };
    public static readonly EnemyDef Kronaxis = new()
    {
        Name = "KRONAXIS", Title = "THE VOID MONARCH", Hp = 7500, Scale = 1.65f, Speed = 26, Damage = 1.35f, HasBeam = true,
        Skin = new(0.12f, 0.1f, 0.17f), Crystal = new(0.85f, 0.25f, 1f), Eye = new(1f, 0.2f, 0.4f), Points = 60000, Ep = 15
    };

    public EnemyDef Def;
    public Vector3 Pos;
    public float Yaw;
    public float Hp;
    public St State = St.Emerge;
    public Atk Attack;
    public float T, StateDur;
    public float Poise;
    public float DeathT;
    public bool Removed;
    public bool Enraged => Hp < Def.Hp * 0.4f;
    float phase, walk, rear, time, chargeSpeed, hurtFlash;
    Vector3 chargeDir;
    float beamYaw0, beamYaw1;
    public Vector3 BeamA, BeamB;
    bool hitDone;
    int spitCount;
    float atkCooldown = 2.5f;
    readonly Vector3[] crystals;
    readonly Vector3[] tail = new Vector3[7];
    bool tailInit;
    readonly Dictionary<Atk, float> cds = new();

    public float S => Def.Scale;
    public float Radius => 22f * S;
    public Vector3 BodyCenter => Pos + Vector3.UnitY * 22f * S;
    public Vector3 HeadPos => Pos + MX.Fwd(Yaw) * 32 * S + Vector3.UnitY * (20 + rear * 14) * S;
    public bool Alive => State != St.Dead;
    public bool Targetable => State != St.Dead && State != St.Emerge;

    public EnemyTitan(EnemyDef def, Vector3 spawn, float yaw)
    {
        Def = def; Pos = spawn; Yaw = yaw; Hp = def.Hp;
        Pos.Y = World.Height(spawn.X, spawn.Z) - 45 * S;
        StateDur = 5f;
        var r = new Random(def.Name.GetHashCode());
        crystals = new Vector3[18];
        for (int i = 0; i < crystals.Length; i++)
            crystals[i] = new Vector3((float)(r.NextDouble() * 2 - 1) * 9f, 8 + (float)r.NextDouble() * 4, (float)(r.NextDouble() * 2 - 1) * 18f);
    }

    void Go(St s, float dur) { State = s; T = 0; StateDur = dur; hitDone = false; }

    public void Update(float dt, GameSession g)
    {
        time += dt; T += dt;
        hurtFlash = MathF.Max(0, hurtFlash - dt * 3);
        foreach (var k in cds.Keys.ToList()) cds[k] -= dt;
        atkCooldown -= dt;
        var p = g.Player;
        var toP = MX.Flat(p.Pos - Pos);
        float dist = toP.Length();
        var dirP = dist > 0.1f ? toP / dist : MX.Fwd(Yaw);
        float speedMul = Enraged ? 1.25f : 1f;
        float ground = World.Height(Pos.X, Pos.Z);
        float moveSpeed = 0;

        switch (State)
        {
            case St.Emerge:
                {
                    float k = MX.Smooth(0, StateDur, T);
                    Pos.Y = MX.Lerp(ground - 45 * S, ground, k);
                    Pos += MX.Fwd(Yaw) * 6 * dt;
                    bool wet = ground < World.WaterLevel;
                    if (!wet && MX.Chance(dt * 10)) { Effects.Dust((Pos + MX.RUnit() * 20 * S) with { Y = ground }, 18 * S, 2); if (MX.Chance(0.3f)) Effects.Sparks(Pos with { Y = ground + 2 }, 6, 30, new Color(255, 160, 80, 255)); }
                    if (wet && MX.Chance(dt * 25)) Effects.Emit((Pos + MX.RUnit() * 25 * S) with { Y = World.WaterLevel + 2 }, Vector3.UnitY * MX.R(15, 30) + MX.RUnit() * 6, 1.6f, 8, 20, new Color(210, 225, 235, 200), new Color(210, 225, 235, 0), false, 0.4f, 18f);
                    rear = MX.Damp(rear, T > StateDur * 0.6f ? 1 : 0.2f, 2, dt);
                    CameraRig.Shake(0.12f);
                    if (T >= StateDur) { Go(St.Stalk, 0); Sfx.Play(Snd.EnemyRoar, 1f, 1f / S); }
                }
                break;

            case St.Stalk:
                {
                    Yaw = MX.DampAngle(Yaw, MX.YawOf(toP), 2.2f * speedMul, dt);
                    float want = 38 * S + p.Radius;
                    if (dist > want) moveSpeed = Def.Speed * speedMul * (dist > 300 ? 1.6f : 1f);
                    else if (dist < want * 0.6f) moveSpeed = -Def.Speed * 0.4f;
                    if (atkCooldown <= 0 && !p.Dead) ChooseAttack(dist, g);
                }
                break;

            case St.Windup:
                {
                    if (Attack != Atk.Charge) Yaw = MX.DampAngle(Yaw, MX.YawOf(toP), 3f, dt);
                    else Yaw = MX.DampAngle(Yaw, MX.YawOf(toP), 1.5f, dt);
                    rear = MX.Damp(rear, Attack is Atk.Slam or Atk.Swipe ? 1f : Attack == Atk.Beam ? 0.6f : 0.15f, 5, dt);
                    if (Attack == Atk.Charge && MX.Chance(dt * 10)) Effects.Dust(Pos - MX.Fwd(Yaw) * 20 * S, 12 * S, 2);
                    if (T >= StateDur) BeginAttack(g, dirP);
                }
                break;

            case St.Attack:
                DoAttack(dt, g, dist, dirP, ref moveSpeed);
                break;

            case St.Recover:
                rear = MX.Damp(rear, 0, 4, dt);
                if (T >= StateDur) Go(St.Stalk, 0);
                break;

            case St.Stagger:
                rear = MX.Damp(rear, -0.3f, 4, dt);
                if (T >= StateDur) Go(St.Stalk, 0);
                break;

            case St.Dead:
                DeathT += dt;
                rear = MX.Damp(rear, -0.5f, 2, dt);
                if (DeathT < 2.5f && MX.Chance(dt * 6))
                {
                    var e = BodyCenter + MX.RUnit() * 20 * S;
                    Effects.Explosion(e, 10 * S); Sfx.Play(Snd.Explosion, 0.8f, MX.R(0.7f, 1f), e, 0.1f);
                }
                if (DeathT > 2.5f) Pos.Y -= dt * 4 * S;
                if (DeathT > 9f) Removed = true;
                break;
        }

        // locomotion
        if (State != St.Emerge && State != St.Dead)
        {
            if (State != St.Attack || Attack != Atk.Charge) Pos += MX.Fwd(Yaw) * moveSpeed * dt;
            Pos.X = MX.Clamp(Pos.X, -1900, 1900); Pos.Z = MX.Clamp(Pos.Z, -1900, 1900);
            Pos.Y = MX.Damp(Pos.Y, World.Height(Pos.X, Pos.Z), 10, dt);
            // separate from the player
            float minD = Radius + p.Radius * 0.9f;
            var d2 = MX.Flat(Pos - p.Pos); float dl = d2.Length();
            if (dl < minD && dl > 0.01f) { Pos += d2 / dl * (minD - dl) * 0.6f; p.Pos -= d2 / dl * (minD - dl) * 0.4f; }
            float spd = MathF.Abs(moveSpeed) + (State == St.Attack && Attack == Atk.Charge ? chargeSpeed : 0);
            walk = MX.Damp(walk, MX.Sat(spd / 15f), 5, dt);
            phase += spd / (14 * S) * MathF.PI * dt * 0.8f;
            if (spd > 3)
            {
                World.ScoreToPlayer = false;
                World.BodyContact(Pos, Radius * 0.9f, 35 * S, 250f, dt);
                World.ScoreToPlayer = true;
            }
            if (walk > 0.3f && MX.Chance(dt * 2.5f)) { Sfx.Play(Snd.Stomp, 0.35f, MX.R(1.0f, 1.2f), Pos, 0.2f); CameraRig.ShakeAt(Pos, 0.25f); }
        }
        UpdateTail(dt);
    }

    void ChooseAttack(float dist, GameSession g)
    {
        var opts = new List<(Atk a, float w)>();
        bool ready(Atk a) => !cds.TryGetValue(a, out var c) || c <= 0;
        if (dist < 70 * S && ready(Atk.Swipe)) opts.Add((Atk.Swipe, 3));
        if (dist < 85 * S && ready(Atk.Slam)) opts.Add((Atk.Slam, 1.5f));
        if (dist > 90 && dist < 420 && ready(Atk.Charge)) opts.Add((Atk.Charge, 2));
        if (dist > 110 && dist < 650 && ready(Atk.Spit)) opts.Add((Atk.Spit, 2));
        if (Def.HasBeam && dist > 60 && dist < 600 && ready(Atk.Beam)) opts.Add((Atk.Beam, 2.2f));
        if (opts.Count == 0) return;
        float tot = opts.Sum(o => o.w), r = MX.R(0, tot);
        foreach (var o in opts) { r -= o.w; if (r <= 0) { Attack = o.a; break; } }
        float windup = Attack switch { Atk.Swipe => 0.75f, Atk.Slam => 1.1f, Atk.Charge => 1.1f, Atk.Spit => 0.9f, _ => 1.5f };
        if (Enraged) windup *= 0.75f;
        Go(St.Windup, windup);
        if (Attack is Atk.Charge or Atk.Beam or Atk.Slam) Sfx.Play(Snd.EnemyRoar, 0.8f, MX.R(0.95f, 1.15f) / S, Pos);
        if (Attack == Atk.Beam) Sfx.Play(Snd.BreathCharge, 0.9f, 0.7f, Pos);
    }

    void BeginAttack(GameSession g, Vector3 dirP)
    {
        switch (Attack)
        {
            case Atk.Swipe: Go(St.Attack, 0.45f); break;
            case Atk.Slam: Go(St.Attack, 0.4f); break;
            case Atk.Charge: Go(St.Attack, 2.4f); chargeDir = MX.Fwd(Yaw); chargeSpeed = 0; break;
            case Atk.Spit: Go(St.Attack, 1.2f); spitCount = 0; break;
            case Atk.Beam:
                Go(St.Attack, 2.8f);
                float c = MX.YawOf(dirP);
                float side = MX.Chance(0.5f) ? 1 : -1;
                beamYaw0 = c - 0.55f * side; beamYaw1 = c + 0.55f * side;
                break;
        }
    }

    void DoAttack(float dt, GameSession g, float dist, Vector3 dirP, ref float moveSpeed)
    {
        var p = g.Player;
        float dmg = Def.Damage * (Enraged ? 1.2f : 1f);
        switch (Attack)
        {
            case Atk.Swipe:
                rear = MX.Damp(rear, 0, 10, dt);
                if (!hitDone && T > 0.15f)
                {
                    hitDone = true;
                    var c = Pos + MX.Fwd(Yaw) * 40 * S + Vector3.UnitY * 18 * S;
                    World.ScoreToPlayer = false; World.Damage(c, 26 * S, 160, DmgSrc.Enemy); World.ScoreToPlayer = true;
                    if (Vector3.Distance(c, p.Center) < 30 * S + p.Radius) { p.TakeDamage(75 * dmg, dirP, 28, g); Sfx.Play(Snd.Punch, 1f, 0.7f); CameraRig.Shake(0.6f); }
                    Sfx.Play(Snd.Whoosh, 0.9f, 0.6f, Pos);
                }
                if (T >= StateDur) { cds[Atk.Swipe] = 2.5f; EndAttack(1.0f); }
                break;

            case Atk.Slam:
                rear = MX.Damp(rear, -0.2f, 14, dt);
                if (!hitDone && T > 0.12f)
                {
                    hitDone = true;
                    var c = Pos + MX.Fwd(Yaw) * 26 * S;
                    World.ScoreToPlayer = false; World.Damage(c + Vector3.UnitY * 5, 60 * S, 140, DmgSrc.Enemy); World.ScoreToPlayer = true;
                    Effects.Dust(c, 45 * S, 22);
                    Effects.AddRing(c + Vector3.UnitY, 90 * S, 0.8f, Def.Crystal);
                    CameraRig.ShakeAt(c, 1.0f);
                    Sfx.Play(Snd.Stomp, 1f, 0.7f, c);
                    if (MX.FlatDist(c, p.Pos) < 75 * S && p.Grounded) p.TakeDamage(55 * dmg, p.Pos - c, 30, g);
                }
                if (T >= StateDur) { cds[Atk.Slam] = 6f; EndAttack(1.3f); }
                break;

            case Atk.Charge:
                {
                    chargeSpeed = MathF.Min(chargeSpeed + dt * 120, 80 * (Enraged ? 1.15f : 1f));
                    // light homing
                    var want = MX.YawOf(dirP);
                    Yaw = MX.DampAngle(Yaw, want, 0.8f, dt);
                    chargeDir = MX.Fwd(Yaw);
                    Pos += chargeDir * chargeSpeed * dt;
                    World.ScoreToPlayer = false; World.BodyContact(Pos, Radius * 1.1f, 40 * S, 900f, dt); World.ScoreToPlayer = true;
                    if (MX.Chance(dt * 12)) Effects.Dust(Pos, 15 * S, 2);
                    CameraRig.ShakeAt(Pos, 0.2f);
                    if (!hitDone && dist < Radius + p.Radius + 6)
                    {
                        hitDone = true;
                        p.TakeDamage(110 * dmg, chargeDir, 55, g);
                        Sfx.Play(Snd.Punch, 1f, 0.6f); Sfx.Play(Snd.Stomp, 1f, 0.8f);
                        CameraRig.Shake(1.2f);
                        T = StateDur; // stop
                    }
                    if (T >= StateDur) { cds[Atk.Charge] = 9f; chargeSpeed = 0; EndAttack(hitDone ? 1.2f : 1.8f); }
                }
                break;

            case Atk.Spit:
                rear = MX.Damp(rear, 0.4f, 6, dt);
                Yaw = MX.DampAngle(Yaw, MX.YawOf(dirP), 3f, dt);
                int want2 = Enraged ? 5 : 3;
                if (spitCount < want2 && T > spitCount * 0.3f)
                {
                    spitCount++;
                    var from = HeadPos + MX.Fwd(Yaw) * 8 * S;
                    var target = p.Pos + p.Vel * 1.0f + new Vector3(MX.R(-18, 18), 10, MX.R(-18, 18));
                    float flight = MX.Clamp(Vector3.Distance(from, target) / 150f, 0.8f, 3.2f);
                    var v = (target - from) / flight; v.Y += 0.5f * 30f * flight;
                    g.SpawnProjectile(new Projectile { Pos = from, Vel = v, Kind = ProjKind.Magma, Damage = 45 * dmg, Radius = 24, Gravity = 30, FromEnemy = true, Col = Def.Crystal });
                    Sfx.Play(Snd.TankFire, 0.9f, 0.5f, from);
                }
                if (T >= StateDur) { cds[Atk.Spit] = 7f; EndAttack(1.0f); }
                break;

            case Atk.Beam:
                {
                    float k = MX.Smooth(0, StateDur, T);
                    float yaw = MX.Lerp(beamYaw0, beamYaw1, k);
                    Yaw = MX.DampAngle(Yaw, yaw, 6, dt);
                    var o = HeadPos + MX.Fwd(Yaw) * 12 * S;
                    var target = p.Pos + Vector3.UnitY * 20;
                    float pitch = MathF.Atan2(target.Y - o.Y, MathF.Max(30, MX.FlatDist(target, o)));
                    var d = Vector3.Normalize(MX.Fwd(yaw) * MathF.Cos(pitch) + Vector3.UnitY * MathF.Sin(pitch));
                    World.ScoreToPlayer = false;
                    float len = World.Raycast(o, d, 700, out _);
                    BeamA = o; BeamB = o + d * len;
                    World.Damage(BeamB, 12 * S, 600 * dt, DmgSrc.Enemy);
                    World.ScoreToPlayer = true;
                    float pd = MX.SegDist(BeamA, BeamB, p.Center, out _);
                    if (pd < p.Radius + 8) { p.TakeDamage(70 * dmg * dt, d, 0, g); CameraRig.Shake(0.15f); }
                    Effects.AtomicImpact(BeamB, Def.Crystal, 8 * S);
                    Renderer.AddLight(BeamB, 110, Def.Crystal * 3f);
                    Renderer.AddLight(o, 70, Def.Crystal * 2f);
                    if (MX.Chance(dt * 8)) World.AddScorch(BeamB, 20);
                    Sfx.Loop(Snd.BreathLoop, 1, true, 0.7f, 0.65f);
                    if (T >= StateDur) { Sfx.Loop(Snd.BreathLoop, 1, false); cds[Atk.Beam] = 12f; EndAttack(1.5f); }
                }
                break;
        }
    }

    void EndAttack(float recover)
    {
        atkCooldown = MX.R(0.8f, 2.0f) * (Enraged ? 0.6f : 1f);
        Go(St.Recover, recover);
    }

    /// <summary>Returns true if this hit killed it.</summary>
    public bool TakeDamage(float dmg, Vector3 knock, GameSession g)
    {
        if (!Targetable) return false;
        Hp -= dmg;
        hurtFlash = 1;
        Poise += dmg;
        if (Hp <= 0)
        {
            Hp = 0; Go(St.Dead, 0); DeathT = 0;
            Sfx.Loop(Snd.BreathLoop, 1, false);
            Sfx.Play(Snd.EnemyRoar, 1f, 0.6f / S);
            return true;
        }
        float poiseMax = 520 * S;
        if (Poise > poiseMax && State != St.Stagger)
        {
            Poise = 0;
            if (State == St.Attack && Attack == Atk.Beam) Sfx.Loop(Snd.BreathLoop, 1, false);
            Go(St.Stagger, 1.6f);
            Sfx.Play(Snd.EnemyRoar, 0.7f, 1.3f / S, Pos);
            g.Notify($"{Def.Name} STAGGERED!");
        }
        if (knock.LengthSquared() > 0.01f) Pos += MX.Flat(knock) * 0.15f;
        return false;
    }

    void UpdateTail(float dt)
    {
        var back = -MX.Fwd(Yaw);
        var root = Pos + back * 26 * S + Vector3.UnitY * 18 * S;
        if (!tailInit) { for (int i = 0; i < tail.Length; i++) tail[i] = root + back * i * 6 * S; tailInit = true; }
        tail[0] = root;
        for (int i = 1; i < tail.Length; i++)
        {
            var sway = MX.Right(Yaw) * MathF.Sin(time * 2f - i * 0.5f) * 0.3f;
            var want = tail[i - 1] + Vector3.Normalize(back + sway - Vector3.UnitY * 0.25f) * 6.5f * S;
            tail[i] = MX.Damp(tail[i], want, 6, dt);
            var d = tail[i] - tail[i - 1]; float l = d.Length();
            if (l > 0.01f) tail[i] = tail[i - 1] + d / l * 6.5f * S;
            float gy = World.Height(tail[i].X, tail[i].Z) + 2 * S;
            if (tail[i].Y < gy) tail[i].Y = gy;
        }
    }

    public void Submit()
    {
        float s = S;
        float bodyPitch = -rear * 0.35f + (State == St.Dead ? 0 : 0);
        float roll = State == St.Dead ? MX.Smooth(0, 2f, DeathT) * 1.2f : MathF.Sin(phase) * 0.04f * walk;
        var q = MX.YawQ(Yaw) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, bodyPitch) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, roll);
        var body = Pos + Vector3.UnitY * (22 + rear * 6 - MathF.Abs(MathF.Sin(phase)) * 1.2f * walk) * s;
        Vector3 L(float x, float y, float z) => body + Vector3.Transform(new Vector3(x, y, z) * s, q);
        var skin = Vector3.Lerp(Def.Skin, new Vector3(0.8f, 0.2f, 0.1f), hurtFlash * 0.5f);
        float glowK = (Enraged ? 1.6f : 1f) * (State == St.Windup ? 1.5f + MathF.Sin(time * 25) * 0.5f : 1f) * (State == St.Dead ? MathF.Max(0, 1 - DeathT / 3) : 1);
        int SK = Shaders.Skin;
        float vein = Enraged ? 0.6f : 0.15f;
        Renderer.Add(MeshKind.SphereHi, MX.Compose(body, q, new Vector3(30, 22, 48) * s), skin, SK, 0, vein);
        Renderer.Add(MeshKind.SphereHi, MX.Compose(L(0, 5, 15), q, new Vector3(28, 26, 24) * s), skin, SK, 0, vein);
        Renderer.Add(MeshKind.Sphere, MX.Compose(L(0, -6, 4), q, new Vector3(22, 12, 36) * s), skin * 1.4f, SK, 0, 0);

        // head
        var headQ = q * Quaternion.CreateFromAxisAngle(Vector3.UnitX, rear * 0.2f);
        var head = L(0, 4 + rear * 4, 31);
        var hf = Vector3.Transform(Vector3.UnitZ, headQ);
        var hu = Vector3.Transform(Vector3.UnitY, headQ);
        var hr = Vector3.Transform(-Vector3.UnitX, headQ);
        Renderer.Add(MeshKind.SphereHi, MX.Compose(head, headQ, new Vector3(16, 12, 18) * s), skin, SK, 0, vein);
        foreach (float sd in new[] { -1f, 1f })
        {
            var hb = head + hr * sd * 6 * s + hu * 4 * s;
            Renderer.Limb(MeshKind.Cone, hb, hb + (hf * 10 + hu * 6 + hr * sd * 4) * s, 2.0f * s, new Vector3(0.75f, 0.7f, 0.6f));
            var mb = head + hf * 7 * s - hu * 3 * s + hr * sd * 4 * s;
            float open = State == St.Windup || (State == St.Attack && Attack is Atk.Spit or Atk.Beam) ? 0.6f : 0.1f;
            Renderer.Limb(MeshKind.Cone, mb, mb + (hf * 9 - hr * sd * (3 - open * 4) - hu * 1.5f) * s, 1.6f * s, new Vector3(0.6f, 0.55f, 0.48f));
            var eye = head + hf * 7.5f * s + hu * 2.5f * s + hr * sd * 4.2f * s;
            Renderer.Add(MeshKind.Sphere, MX.Compose(eye, headQ, new Vector3(1.8f) * s), Def.Eye, Shaders.Emissive, 2.5f * glowK);
        }

        // legs (diagonal gait)
        for (int i = 0; i < 4; i++)
        {
            float sd = i % 2 == 0 ? -1 : 1;
            bool front = i < 2;
            float ph = phase + (i == 0 || i == 3 ? 0 : MathF.PI);
            float swing = MathF.Sin(ph) * 0.45f * walk;
            float lift = MathF.Max(0, MathF.Cos(ph)) * walk;
            var hip = L(sd * 13, -2, front ? 16 : -16);
            var outward = Vector3.Transform(new Vector3(sd, 0, 0), MX.YawQ(Yaw));
            var fwdv = MX.Fwd(Yaw);
            var knee = hip + (outward * 9 + Vector3.UnitY * 2 + fwdv * swing * 10) * s;
            var foot = new Vector3(knee.X, 0, knee.Z) + outward * 2 * s + fwdv * swing * 6 * s;
            foot.Y = World.Height(foot.X, foot.Z) + lift * 6 * s + 1.5f * s;
            if (front && rear > 0.3f) { foot = knee + (fwdv * 8 + Vector3.UnitY * (rear * 6 - 10)) * s; }
            Elong(hip, knee, 7f * s, skin, SK, 1.3f);
            Elong(knee, foot, 5f * s, skin, SK, 1.25f);
            Renderer.Add(MeshKind.Sphere, MX.Compose(foot, MX.YawQ(Yaw), new Vector3(9, 4, 11) * s), skin * 0.8f, SK, 0, 0);
            for (int c = -1; c <= 1; c++)
            {
                var cb = foot + fwdv * 4.5f * s + Vector3.Transform(new Vector3(c * 2.5f, 0, 0), MX.YawQ(Yaw)) * s;
                Renderer.Limb(MeshKind.Cone, cb, cb + (fwdv * 3.5f - Vector3.UnitY * 1.2f) * s, 0.9f * s, new Vector3(0.7f, 0.65f, 0.55f));
            }
        }

        // tail with club
        for (int i = 1; i < tail.Length; i++)
            Elong(tail[i - 1], tail[i], MX.Lerp(8f, 3f, i / (float)tail.Length) * s, skin, SK, 1.4f);
        Renderer.Add(MeshKind.SphereHi, MX.Compose(tail[^1], Quaternion.Identity, new Vector3(11) * s), skin * 0.9f, SK, 0, vein);
        for (int i = 0; i < 5; i++)
        {
            var dirc = Vector3.Normalize(new Vector3(MathF.Cos(i * 1.256f), 0.5f, MathF.Sin(i * 1.256f)));
            Renderer.Limb(MeshKind.Cone, tail[^1], tail[^1] + dirc * 10 * s, 1.8f * s, Def.Crystal * 0.7f, Shaders.Plain, 0.8f * glowK);
        }

        // crystals on the back
        for (int i = 0; i < crystals.Length; i++)
        {
            var c = crystals[i];
            var basep = L(c.X, c.Y, c.Z);
            var dirc = Vector3.Normalize(Vector3.Transform(new Vector3(c.X * 0.08f, 1, c.Z * 0.02f), q));
            float h = (8 + (i % 4) * 3) * s;
            float pulse = 0.8f + 0.3f * MathF.Sin(time * 3 + i);
            Renderer.Limb(MeshKind.Cone, basep, basep + dirc * h, 2.6f * s, Def.Crystal, Shaders.Plain, 1.6f * glowK * pulse);
            if (i % 3 == 0) Renderer.GlowLimb(MeshKind.Cone, basep, basep + dirc * h * 1.2f, 4f * s, Def.Crystal, 0.35f * glowK);
        }
        if (glowK > 0.2f) Renderer.AddLight(L(0, 14, 0), 90 * s, Def.Crystal * 1.2f * glowK);

        // enemy beam
        if (State == St.Attack && Attack == Atk.Beam)
        {
            Renderer.GlowLimb(MeshKind.Cyl, BeamA, BeamB, 1.6f * s, new Vector3(1f, 0.9f, 1f), 1.5f);
            Renderer.GlowLimb(MeshKind.Cyl, BeamA, BeamB, 4.2f * s, Def.Crystal, 1.0f);
            Renderer.AddGlow(MeshKind.Sphere, MX.Box(BeamB, new Vector3(18 * s)), Def.Crystal, 1.3f);
        }
        else if (State == St.Windup && Attack == Atk.Beam)
        {
            var mouth = head + hf * 10 * s;
            Renderer.AddGlow(MeshKind.Sphere, MX.Box(mouth, new Vector3(6 * s * MX.Sat(T / StateDur))), Def.Crystal, 1.5f);
        }
        else if (State == St.Windup && Attack == Atk.Charge)
        {
            Renderer.AddGlow(MeshKind.Sphere, MX.Box(head, new Vector3(22 * s)), Def.Crystal, 0.15f + 0.1f * MathF.Sin(time * 30));
        }
    }

    static void Elong(Vector3 a, Vector3 b, float r, Vector3 col, int type, float overlap)
    {
        var d = b - a; float len = d.Length();
        if (len < 0.01f) return;
        Renderer.Add(MeshKind.Sphere, MX.Compose((a + b) * 0.5f, MX.FromToY(d / len), new Vector3(r * 2, len * overlap + r * 0.5f, r * 2)), col, type, 0, 0);
    }
}
