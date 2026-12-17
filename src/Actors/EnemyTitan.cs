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
    public int Style;              // 0 crystal beast, 1 magma behemoth, 2 storm stalker, 3 primal ape
    public bool CanSpit = true;
    public EnemyDef Clone(float hpMul) => new()
    {
        Name = Name, Title = Title, Hp = Hp * hpMul, Scale = Scale, Speed = Speed, Damage = Damage * MathF.Sqrt(hpMul),
        Skin = Skin, Crystal = Crystal, Eye = Eye, HasBeam = HasBeam, Points = (int)(Points * hpMul), Ep = Ep, Style = Style, CanSpit = CanSpit
    };
}

/// <summary>Quadruped crystal kaiju with a melee/charge/spit/slam/beam AI.</summary>
public partial class EnemyTitan
{
    public enum St { Emerge, Stalk, Windup, Attack, Recover, Stagger, Dead }
    public enum Atk { Swipe, Charge, Spit, Slam, Beam, Leap, Flurry, Roar }

    public static readonly EnemyDef Skarrgoth = new()
    {
        Name = "SKARRGOTH", Title = "THE CRYSTAL DEVOURER", Hp = 4200, Scale = 1.3f, Speed = 24, Damage = 1,
        Skin = new(0.3f, 0.2f, 0.16f), Crystal = new(1f, 0.38f, 0.12f), Eye = new(1f, 0.85f, 0.2f), Points = 25000, Ep = 8
    };
    public static readonly EnemyDef Kronaxis = new()
    {
        Name = "KRONAXIS", Title = "THE VOID MONARCH", Hp = 7500, Scale = 1.65f, Speed = 26, Damage = 1.35f, HasBeam = true,
        Skin = new(0.21f, 0.17f, 0.27f), Crystal = new(0.85f, 0.25f, 1f), Eye = new(1f, 0.2f, 0.4f), Points = 60000, Ep = 15
    };
    public static readonly EnemyDef Zharak = new()
    {
        Name = "ZHARAK", Title = "THE MAGMA BEHEMOTH", Hp = 5600, Scale = 1.5f, Speed = 20, Damage = 1.2f, Style = 1,
        Skin = new(0.16f, 0.13f, 0.12f), Crystal = new(1f, 0.32f, 0.06f), Eye = new(1f, 0.6f, 0.1f), Points = 40000, Ep = 10
    };
    public static readonly EnemyDef Serrakh = new()
    {
        Name = "SERRAKH", Title = "THE STORM STALKER", Hp = 6200, Scale = 1.25f, Speed = 34, Damage = 1.25f, Style = 2, HasBeam = true,
        Skin = new(0.15f, 0.19f, 0.24f), Crystal = new(0.35f, 0.75f, 1f), Eye = new(0.7f, 0.95f, 1f), Points = 50000, Ep = 12
    };
    public static readonly EnemyDef Magorr = new()
    {
        Name = "MAGORR", Title = "THE PRIMAL COLOSSUS", Hp = 26000, Scale = 5.6f, Speed = 55, Damage = 1.7f, Style = 3, CanSpit = false,
        Skin = new(0.2f, 0.15f, 0.12f), Crystal = new(0.45f, 0.38f, 0.32f), Eye = new(0.55f, 0.4f, 0.18f), Points = 250000, Ep = 60
    };
    public static readonly EnemyDef[] All = { Skarrgoth, Zharak, Serrakh, Kronaxis, Magorr };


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
    public bool Enraged => phase2;
    bool phase2, pendingRoar;
    Vector3 leapFrom, leapTo;
    float phase, walk, rear, time, chargeSpeed, hurtFlash;
    Vector3 chargeDir;
    float beamYaw0, beamYaw1;
    public Vector3 BeamA, BeamB;
    bool hitDone;
    int spitCount;
    float atkCooldown = 2.5f;
    float curSpd;
    public bool Puppet;   // preview: animate only
    readonly Dictionary<Atk, float> cds = new();

    public float S => Def.Scale;
    public float Radius => 22f * S;
    public Vector3 BodyCenter => Pos + Vector3.UnitY * 22f * S;
    public bool Alive => State != St.Dead;
    public bool Targetable => State != St.Dead && State != St.Emerge;

    public EnemyTitan(EnemyDef def, Vector3 spawn, float yaw)
    {
        Def = def; Pos = spawn; Yaw = yaw; Hp = def.Hp;
        Pos.Y = World.Height(spawn.X, spawn.Z) - 45 * S;
        StateDur = 5f;
    }

    void Go(St s, float dur) { State = s; T = 0; StateDur = dur; hitDone = false; }

    public void Update(float dt, GameSession g)
    {
        if (Puppet) { time += dt; Pos.Y = World.Height(Pos.X, Pos.Z); State = St.Stalk; lookTargetYaw = Yaw; Animate(dt, 0); return; }
        time += dt; T += dt;
        if (pendingRoar && State is St.Stalk or St.Recover or St.Stagger) { pendingRoar = false; Attack = Atk.Roar; Go(St.Windup, 0.35f); }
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
                    if (!wet && MX.Chance(dt * 10)) { Effects.Dust((Pos + MX.RUnit() * 20 * S) with { Y = ground }, 18 * S, 2); if (Def.Style != 3 && MX.Chance(0.3f)) Effects.Sparks(Pos with { Y = ground + 2 }, 6, 30, new Color(255, 160, 80, 255)); }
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
            Pos.X = MX.Clamp(Pos.X, -World.PlayHalf, World.PlayHalf); Pos.Z = MX.Clamp(Pos.Z, -World.PlayHalf, World.PlayHalf);
            if (!(State == St.Attack && Attack == Atk.Leap)) Pos.Y = MX.Damp(Pos.Y, World.Height(Pos.X, Pos.Z), 10, dt);
            // separate from the player
            float minD = Radius + p.Radius * 0.9f;
            var d2 = MX.Flat(Pos - p.Pos); float dl = d2.Length();
            if (dl < minD && dl > 0.01f) { Pos += d2 / dl * (minD - dl) * 0.6f; p.Pos -= d2 / dl * (minD - dl) * 0.4f; }
            float spd = MathF.Abs(moveSpeed) + (State == St.Attack && Attack == Atk.Charge ? chargeSpeed : 0);
            walk = MX.Damp(walk, MX.Sat(spd / 15f), 5, dt);
            curSpd = spd;
            phase += spd / (14 * S) * MathF.PI * dt * 0.8f;
            if (spd > 3)
            {
                World.ScoreToPlayer = false;
                World.BodyContact(Pos, Radius * 0.9f, 35 * S, 250f, dt);
                World.ScoreToPlayer = true;
            }
        }
        lookTargetYaw = MX.YawOf(toP);
        // an enraged titan snorts hot breath
        if (Enraged && State != St.Dead && MX.Chance(dt * 2.5f))
            Effects.Emit(HeadPos + MX.Fwd(Yaw) * 9 * S, MX.Fwd(Yaw) * 14 * S + Vector3.UnitY * 4, 1.3f, 2.5f * S, 9 * S, new Color(220, 215, 210, 110), new Color(200, 200, 200, 0), false, 0.8f, 0f);
        Animate(dt, curSpd);
    }

    void ChooseAttack(float dist, GameSession g)
    {
        var opts = new List<(Atk a, float w)>();
        bool ready(Atk a) => !cds.TryGetValue(a, out var c) || c <= 0;
        if (dist < 70 * S && ready(Atk.Swipe)) opts.Add((Atk.Swipe, 3));
        if (dist < 85 * S && ready(Atk.Slam)) opts.Add((Atk.Slam, 1.5f));
        if (dist > 90 && dist < 420 && ready(Atk.Charge)) opts.Add((Atk.Charge, 2));
        if (Def.CanSpit && dist > 110 && dist < 650 && ready(Atk.Spit)) opts.Add((Atk.Spit, 2));
        if (Def.HasBeam && dist > 60 && dist < 600 && ready(Atk.Beam)) opts.Add((Atk.Beam, 2.2f));
        if ((Enraged || Def.Style == 3) && dist > 60 * MathF.Sqrt(S) && dist < 260 * MathF.Sqrt(S) + 120 && ready(Atk.Leap)) opts.Add((Atk.Leap, Def.Style == 3 ? 2.2f : 1.4f));
        if ((Def.Style == 3 || Enraged) && dist < 75 * S && ready(Atk.Flurry)) opts.Add((Atk.Flurry, Def.Style == 3 ? 3f : 1.5f));
        if (opts.Count == 0) return;
        float tot = opts.Sum(o => o.w), r = MX.R(0, tot);
        foreach (var o in opts) { r -= o.w; if (r <= 0) { Attack = o.a; break; } }
        float windup = Attack switch { Atk.Swipe => 0.75f, Atk.Slam => 1.1f, Atk.Charge => 1.1f, Atk.Spit => 0.9f, Atk.Leap => 0.9f, Atk.Flurry => 0.6f, _ => 1.5f };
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
            case Atk.Flurry: Go(St.Attack, 1.25f); spitCount = 0; break;
            case Atk.Roar: Go(St.Attack, 1.8f); break;
            case Atk.Leap:
                {
                    Go(St.Attack, 1.15f);
                    var p = g.Player;
                    leapFrom = Pos;
                    var tgt = p.Pos + MX.Flat(p.Vel) * 0.6f;
                    var back = MX.Flat(leapFrom - tgt); float bl = back.Length();
                    leapTo = bl > 1 ? tgt + back / bl * MathF.Min(bl, (Radius + p.Radius) * 0.55f) : tgt;
                    leapTo.Y = World.Height(leapTo.X, leapTo.Z);
                    Effects.AddRing(leapTo + Vector3.UnitY * 2, 80 * S, 1.15f, new Vector3(1f, 0.12f, 0.08f));
                    Effects.AddRing(leapTo + Vector3.UnitY * 2, 50 * S, 1.15f, new Vector3(1f, 0.3f, 0.1f));
                    Sfx.Play(Snd.Whoosh, 1f, 0.35f, Pos);
                    Effects.Dust(Pos, 30 * S, 12);
                }
                break;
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
                    if (Def.Style != 3) Effects.AddRing(c + Vector3.UnitY, 90 * S, 0.8f, Def.Crystal);
                    else Effects.Dust(c, 70 * S, 30);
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

            case Atk.Roar:
                rear = MX.Damp(rear, 1f, 6, dt);
                CameraRig.ShakeAt(Pos, 0.08f);
                if (!hitDone && T > 0.1f)
                {
                    hitDone = true; Poise = 0;
                    Sfx.Play(Snd.EnemyRoar, 1f, 0.75f / MathF.Sqrt(S));
                    if (Def.Style != 3) { Effects.AddRing(Pos + Vector3.UnitY * 3, 170 * S, 1.2f, Def.Crystal); Effects.AddFlash(BodyCenter, 200 * S, Def.Crystal * 3, 0.5f); }
                    Effects.AddRing(Pos + Vector3.UnitY * 3, 120 * S, 0.9f, new Vector3(0.7f, 0.65f, 0.6f));
                    Effects.Dust(Pos, 80 * S, 30);
                    CameraRig.Shake(1.1f); CameraRig.Aberration(0.8f);
                    if (dist < 150 * S) p.TakeDamage(25 * dmg, dirP, 48, g);
                    g.ShowBanner("PHASE 2", $"{Def.Name} IS ENRAGED", Ui.Danger);
                    foreach (var u in g.Units) u.Suppressed = 3;
                }
                if (T >= StateDur) { atkCooldown = 0.4f; Go(St.Recover, 0.3f); }
                break;

            case Atk.Leap:
                {
                    float k = MX.Sat(T / StateDur);
                    var flat = Vector3.Lerp(leapFrom, leapTo, MX.Smooth(0, 1, k));
                    float gy = World.Height(flat.X, flat.Z);
                    Pos = flat with { Y = gy + MathF.Sin(k * MathF.PI) * (45 + 28 * S) };
                    Yaw = MX.DampAngle(Yaw, MX.YawOf(MX.Flat(leapTo - leapFrom)), 6, dt);
                    rear = MX.Damp(rear, k < 0.65f ? 0.9f : -0.3f, 8, dt);
                    if (!hitDone && T >= StateDur)
                    {
                        hitDone = true;
                        Pos.Y = gy;
                        World.ScoreToPlayer = false; World.Damage(Pos + Vector3.UnitY * 6, 70 * S, 260, DmgSrc.Enemy); World.ScoreToPlayer = true;
                        Effects.Dust(Pos, 75 * S, 34);
                        Effects.AddRing(Pos + Vector3.UnitY, 120 * S, 0.9f, Def.Style == 3 ? new Vector3(0.75f, 0.65f, 0.55f) : Def.Crystal);
                        World.AddScorch(Pos, 55 * S, 0.55f);
                        CameraRig.ShakeAt(Pos, 1.5f);
                        Sfx.Play(Snd.Stomp, 1f, 0.5f, Pos); Sfx.Play(Snd.BigExplosion, 0.6f, 0.6f, Pos);
                        if (MX.FlatDist(Pos, p.Pos) < 80 * S && p.Pos.Y < Pos.Y + 25 * S) p.TakeDamage(85 * dmg, p.Pos - Pos, 45, g);
                    }
                    if (T >= StateDur) { cds[Atk.Leap] = Def.Style == 3 ? 8f : 11f; EndAttack(1.3f); }
                }
                break;

            case Atk.Flurry:
                {
                    rear = MX.Damp(rear, 0.75f, 8, dt);
                    Yaw = MX.DampAngle(Yaw, MX.YawOf(dirP), 4f, dt);
                    moveSpeed = Def.Speed * 0.5f;
                    if (spitCount < 3 && T > 0.15f + spitCount * 0.36f)
                    {
                        float side = spitCount % 2 == 0 ? 1 : -1;
                        spitCount++;
                        var c = Pos + MX.Fwd(Yaw) * 42 * S + MX.Right(Yaw) * 8 * S * side + Vector3.UnitY * 20 * S;
                        World.ScoreToPlayer = false; World.Damage(c, 24 * S, 200, DmgSrc.Enemy); World.ScoreToPlayer = true;
                        Effects.Dust(c, 20 * S, 5);
                        Sfx.Play(Snd.Whoosh, 0.9f, 0.5f, c);
                        if (Vector3.Distance(c, p.Center) < 30 * S + p.Radius)
                        {
                            bool last = spitCount == 3;
                            p.TakeDamage((last ? 55 : 35) * dmg, dirP, last ? 42 : 10, g);
                            Sfx.Play(Snd.Punch, 1f, last ? 0.55f : 0.75f); CameraRig.Shake(last ? 0.9f : 0.4f);
                        }
                    }
                    if (T >= StateDur) { cds[Atk.Flurry] = 5.5f; EndAttack(1.1f); }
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
        bool windup = State == St.Windup && Attack != Atk.Roar;
        Poise += dmg * (windup ? 2.5f : 1f);
        if (!phase2 && Hp < Def.Hp * 0.5f && Hp > 0) { phase2 = true; pendingRoar = true; Poise = -dmg; if (State == St.Attack && Attack == Atk.Beam) Sfx.Loop(Snd.BreathLoop, 1, false); if (State is St.Windup or St.Attack && Attack != Atk.Leap) Go(St.Recover, 0.05f); }
        if (Hp <= 0)
        {
            Hp = 0; Go(St.Dead, 0); DeathT = 0;
            Sfx.Loop(Snd.BreathLoop, 1, false);
            Sfx.Play(Snd.EnemyRoar, 1f, 0.6f / S);
            return true;
        }
        float poiseMax = 520 * S;
        if (Poise > poiseMax && State != St.Stagger && !(State == St.Attack && Attack is Atk.Leap or Atk.Roar))
        {
            if (windup) g.Bonus(BodyCenter, 3000, "COUNTER!");
            Poise = 0;
            if (State == St.Attack && Attack == Atk.Beam) Sfx.Loop(Snd.BreathLoop, 1, false);
            Go(St.Stagger, 1.6f);
            Sfx.Play(Snd.EnemyRoar, 0.7f, 1.3f / S, Pos);
            g.Notify($"{Def.Name} STAGGERED!");
        }
        if (knock.LengthSquared() > 0.01f) Pos += MX.Flat(knock) * 0.15f;
        return false;
    }
}
