using System.Numerics;
using Raylib_cs;

namespace LastTitan;

public enum ProjKind { Shell, Missile, Bomb, Magma }

public class Projectile
{
    public Vector3 Pos, Vel, Col = new(1, 0.8f, 0.4f);
    public ProjKind Kind;
    public float Damage, Radius = 8, Gravity, Life = 7;
    public bool FromEnemy, Homing, Dead;
    float trailAcc;

    public void Update(float dt, GameSession g)
    {
        Life -= dt;
        var p = g.Player;
        if (Homing && Life > 4)
        {
            var want = Vector3.Normalize(p.Center - Pos) * Vel.Length();
            Vel = MX.Damp(Vel, want, 1.2f, dt);
        }
        Vel.Y -= Gravity * dt;
        var prev = Pos;
        Pos += Vel * dt;
        trailAcc += dt;
        if (trailAcc > (Kind == ProjKind.Magma ? 0.02f : 0.03f))
        {
            trailAcc = 0;
            switch (Kind)
            {
                case ProjKind.Missile: Effects.Trail(Pos, 2.5f, new Color(200, 200, 200, 150), 1.6f); Effects.GlowPuff(Pos, Vector3.Zero, 3, new Color(255, 170, 60, 255), 0.15f); break;
                case ProjKind.Magma: Effects.GlowPuff(Pos, MX.RUnit() * 4, 9, ToC(Col), 0.4f); Effects.Trail(Pos, 5, new Color(50, 40, 40, 140), 1.5f); break;
                case ProjKind.Shell: Effects.GlowPuff(Pos, Vector3.Zero, 1.6f, new Color(255, 230, 150, 255), 0.1f); break;
                case ProjKind.Bomb: Effects.Trail(Pos, 1.5f, new Color(120, 120, 120, 100), 0.8f); break;
            }
        }
        // hit player (capsule)
        if (!p.Dead)
        {
            float d = MX.SegDist(p.Pos + Vector3.UnitY * 6, p.Pos + Vector3.UnitY * p.Height * 0.85f, Pos, out _);
            if (d < p.Radius * 0.85f) { Explode(g, true); return; }
        }
        float gnd = World.Height(Pos.X, Pos.Z);
        if (Pos.Y < MathF.Max(gnd, World.WaterLevel) || Life <= 0) { Explode(g, false); return; }
        // hit buildings
        var dir = Pos - prev; float len = dir.Length();
        if (len > 0.01f && Kind != ProjKind.Shell)
        {
            float t = World.Raycast(prev, dir / len, len, out bool hit);
            if (hit) { Pos = prev + dir / len * t; Explode(g, false); }
        }
        else if (len > 0.01f)
        {
            World.Raycast(prev, dir / len, len, out bool hit);
            if (hit) Explode(g, false);
        }
    }

    static Color ToC(Vector3 c) => new((byte)(MX.Sat(c.X) * 255), (byte)(MX.Sat(c.Y) * 255), (byte)(MX.Sat(c.Z) * 255), (byte)255);

    void Explode(GameSession g, bool direct)
    {
        Dead = true;
        float size = Kind switch { ProjKind.Magma => 14, ProjKind.Bomb => 10, ProjKind.Missile => 6, _ => 4 };
        Effects.Explosion(Pos, size, Kind != ProjKind.Shell);
        Sfx.Play(Snd.Explosion, Kind == ProjKind.Shell ? 0.35f : 0.7f, MX.R(0.9f, 1.4f), Pos, 0.05f);
        World.ScoreToPlayer = false;
        World.Damage(Pos, Radius * 0.6f, Kind == ProjKind.Magma ? 120 : 40, DmgSrc.Military);
        World.ScoreToPlayer = true;
        if (Kind is ProjKind.Magma or ProjKind.Bomb) World.AddScorch(Pos, size * 2.5f);
        var p = g.Player;
        float dist = MX.SegDist(p.Pos, p.Pos + Vector3.UnitY * p.Height, Pos, out _);
        if (direct || dist < Radius + p.Radius * 0.5f)
        {
            float k = direct ? 1 : 0.5f;
            p.TakeDamage(Damage * k, p.Pos - Pos, Kind == ProjKind.Magma ? 12 : 0, g);
        }
        CameraRig.ShakeAt(Pos, Kind == ProjKind.Magma ? 0.5f : 0.2f);
    }

    public void Submit()
    {
        switch (Kind)
        {
            case ProjKind.Magma:
                Renderer.Add(MeshKind.Sphere, MX.Box(Pos, new Vector3(6)), Col, Shaders.Emissive, 2f);
                Renderer.AddGlow(MeshKind.Sphere, MX.Box(Pos, new Vector3(14)), Col, 0.6f);
                Renderer.AddLight(Pos, 60, Col * 1.8f);
                break;
            case ProjKind.Missile:
                Renderer.Limb(MeshKind.Cyl, Pos - Vector3.Normalize(Vel) * 3, Pos, 0.4f, new Vector3(0.8f), Shaders.Metal);
                Renderer.AddGlow(MeshKind.Sphere, MX.Box(Pos - Vector3.Normalize(Vel) * 3.5f, new Vector3(2.2f)), new Vector3(1f, 0.6f, 0.2f), 1.5f);
                break;
            case ProjKind.Shell:
                Renderer.GlowLimb(MeshKind.Cyl, Pos - Vector3.Normalize(Vel) * 8, Pos, 0.35f, new Vector3(1f, 0.85f, 0.5f), 1.6f);
                break;
            case ProjKind.Bomb:
                Renderer.Part(MeshKind.Sphere, Pos, MX.FromToY(Vel), new Vector3(1, 3, 1), new Vector3(0.25f), Shaders.Metal);
                break;
        }
    }
}

public abstract class Unit
{
    public Vector3 Pos;
    public float Yaw, Hp = 1;
    public bool Dead, Removed;
    public float Suppressed;
    public abstract float HitRadius { get; }
    public abstract int Points { get; }
    public abstract string Label { get; }
    public abstract void Update(float dt, GameSession g);
    public abstract void Submit(float time);
    public virtual void Kill(GameSession g)
    {
        if (Dead) return;
        Dead = true;
        Effects.Explosion(Pos + Vector3.UnitY * 2, 7);
        Sfx.Play(Snd.Explosion, 0.8f, MX.R(1f, 1.3f), Pos, 0.05f);
    }
}

public class Tank : Unit
{
    public override float HitRadius => 6;
    public override int Points => 150;
    public override string Label => "TANK DESTROYED";
    float turretYaw, fireCd = MX.R(2, 4);
    Vector3 target;
    bool moving;
    static readonly Vector3 TankCol = new(0.26f, 0.3f, 0.18f);

    public Tank(Vector3 p) { Pos = p; target = p; Yaw = MX.R(0, 6.28f); turretYaw = Yaw; }

    static float Snap(float v) => MX.Clamp(MathF.Round((v + 700) / 140f) * 140f - 700, -700, 700);

    public override void Update(float dt, GameSession g)
    {
        if (Dead) { Removed = true; return; }
        var p = g.Player;
        Suppressed -= dt;
        float dist = MX.FlatDist(p.Pos, Pos);
        // drive between street intersections, closing to a standoff range
        if (!moving)
        {
            if (dist > 280 || dist < 110)
            {
                var opts = new[] { new Vector3(140, 0, 0), new Vector3(-140, 0, 0), new Vector3(0, 0, 140), new Vector3(0, 0, -140) };
                Vector3 best = Pos; float bestScore = float.MaxValue;
                foreach (var o in opts)
                {
                    var c = new Vector3(Snap(Pos.X + o.X), 0, Snap(Pos.Z + o.Z));
                    if (MX.FlatDist(c, Pos) < 10) continue;
                    float dd = MX.FlatDist(c, p.Pos);
                    float score = MathF.Abs(dd - 200) + MX.R(0, 40);
                    if (score < bestScore) { bestScore = score; best = c; }
                }
                target = best; moving = MX.FlatDist(target, Pos) > 1;
            }
        }
        else
        {
            var d = MX.Flat(target - Pos); float l = d.Length();
            if (l < 1) { moving = false; }
            else
            {
                Yaw = MX.DampAngle(Yaw, MX.YawOf(d), 4, dt);
                Pos += d / l * MathF.Min(l, 12 * dt);
                if (MX.Chance(dt * 3)) Effects.Dust(Pos, 3, 1);
            }
        }
        Pos.Y = World.Height(Pos.X, Pos.Z);
        var aim = p.Center - (Pos + Vector3.UnitY * 3);
        turretYaw = MX.DampAngle(turretYaw, MX.YawOf(aim), 2.5f, dt);
        fireCd -= dt;
        if (fireCd <= 0 && dist < 420 && Suppressed <= 0 && !p.Dead)
        {
            fireCd = MX.R(3f, 5f) / (0.7f + g.Heat * 0.15f);
            var muzzle = Pos + Vector3.UnitY * 3.2f + MX.Fwd(turretYaw) * 6;
            var tgt = p.Pos + Vector3.UnitY * MX.R(15, 45) * p.S + MX.RUnit() * 6;
            var v = Vector3.Normalize(tgt - muzzle) * 280;
            g.SpawnProjectile(new Projectile { Pos = muzzle, Vel = v, Kind = ProjKind.Shell, Damage = 5 + g.Heat, Radius = 6, Gravity = 2 });
            Effects.GlowPuff(muzzle, Vector3.Zero, 5, new Color(255, 200, 100, 255), 0.12f);
            Effects.Trail(muzzle, 3, new Color(150, 150, 150, 160), 1);
            Renderer.AddLight(muzzle, 25, new Vector3(2f, 1.3f, 0.5f));
            Sfx.Play(Snd.TankFire, 0.6f, MX.R(0.9f, 1.15f), muzzle, 0.06f);
        }
    }

    public override void Submit(float time)
    {
        var q = MX.YawQ(Yaw);
        Renderer.Part(MeshKind.Cube, Pos + Vector3.UnitY * 1.4f, q, new Vector3(4.2f, 1.6f, 7.5f), TankCol, Shaders.Metal);
        Renderer.Part(MeshKind.Cube, Pos + Vector3.UnitY * 0.8f + MX.Right(Yaw) * 2.2f, q, new Vector3(1.2f, 1.6f, 8f), new Vector3(0.1f), Shaders.Metal);
        Renderer.Part(MeshKind.Cube, Pos + Vector3.UnitY * 0.8f - MX.Right(Yaw) * 2.2f, q, new Vector3(1.2f, 1.6f, 8f), new Vector3(0.1f), Shaders.Metal);
        var tq = MX.YawQ(turretYaw);
        var tp = Pos + Vector3.UnitY * 2.9f;
        Renderer.Part(MeshKind.Cube, tp, tq, new Vector3(3f, 1.3f, 3.6f), TankCol * 0.9f, Shaders.Metal);
        Renderer.Limb(MeshKind.Cyl, tp + MX.Fwd(turretYaw) * 1.5f, tp + MX.Fwd(turretYaw) * 7f + Vector3.UnitY * 0.6f, 0.3f, new Vector3(0.15f), Shaders.Metal);
    }

    public override void Kill(GameSession g)
    {
        base.Kill(g);
        Debris.Spawn(Pos + Vector3.UnitY * 3, Vector3.UnitY * 25 + MX.RUnit() * 8, new Vector3(3, 1.3f, 3.6f), TankCol, Shaders.Metal, 0);
        Effects.AddFire(Pos, 4, 12);
    }
}

public class Heli : Unit
{
    public override float HitRadius => 9;
    public override int Points => 250;
    public override string Label => "HELICOPTER DOWN";
    float orbitA, orbitR, alt, fireCd = MX.R(3, 5), rotor, fall, spin;
    Vector3 vel;
    static readonly Vector3 Col = new(0.22f, 0.25f, 0.2f);

    public Heli(Vector3 p) { Pos = p; orbitA = MX.R(0, 6.28f); orbitR = MX.R(160, 240); alt = MX.R(55, 95); }

    public override void Update(float dt, GameSession g)
    {
        rotor += dt * 40;
        if (Dead)
        {
            fall += dt; spin += dt * 6;
            vel.Y -= 25 * dt;
            Pos += vel * dt;
            Yaw += spin * dt;
            if (MX.Chance(dt * 30)) Effects.Trail(Pos, 4, new Color(40, 35, 35, 200), 2.5f);
            if (MX.Chance(dt * 20)) Effects.GlowPuff(Pos, Vector3.Zero, 5, new Color(255, 140, 40, 255), 0.3f);
            if (Pos.Y < World.Height(Pos.X, Pos.Z) + 2 || fall > 6)
            {
                Effects.Explosion(Pos, 9); World.AddScorch(Pos, 20);
                Sfx.Play(Snd.Explosion, 0.9f, 0.9f, Pos);
                World.ScoreToPlayer = false; World.Damage(Pos, 12, 80, DmgSrc.Military); World.ScoreToPlayer = true;
                Removed = true;
            }
            return;
        }
        var p = g.Player;
        Suppressed -= dt;
        orbitA += dt * (Suppressed > 0 ? 0.05f : 0.12f);
        var want = p.Pos + new Vector3(MathF.Cos(orbitA), 0, MathF.Sin(orbitA)) * (Suppressed > 0 ? orbitR * 1.8f : orbitR);
        want.Y = MathF.Max(World.Height(want.X, want.Z), 0) + alt + p.Height * 0.6f;
        vel = MX.Damp(vel, (want - Pos) * 0.5f, 1.5f, dt);
        if (vel.Length() > 45) vel = Vector3.Normalize(vel) * 45;
        Pos += vel * dt;
        Yaw = MX.DampAngle(Yaw, MX.YawOf(MX.Flat(p.Pos - Pos)), 2, dt);
        Sfx.Loop(Snd.Heli, g.HeliSlot(this), MX.FlatDist(Pos, Sfx.Listener) < 500, MathF.Min(0.5f, 120f / (MX.FlatDist(Pos, Sfx.Listener) + 60)), 1f);
        fireCd -= dt;
        if (fireCd <= 0 && Suppressed <= 0 && !p.Dead && MX.FlatDist(p.Pos, Pos) < 450)
        {
            fireCd = MX.R(3.5f, 5.5f) / (0.7f + g.Heat * 0.12f);
            var from = Pos + MX.Fwd(Yaw) * 4 - Vector3.UnitY * 1.5f;
            var v = Vector3.Normalize(p.Center + MX.RUnit() * 8 - from) * 120;
            g.SpawnProjectile(new Projectile { Pos = from, Vel = v, Kind = ProjKind.Missile, Damage = 8 + g.Heat, Radius = 10, Homing = true });
            Sfx.Play(Snd.Missile, 0.7f, MX.R(0.9f, 1.2f), from, 0.05f);
        }
    }

    public override void Kill(GameSession g)
    {
        if (Dead) return;
        Dead = true;
        Effects.Explosion(Pos, 6, false);
        Sfx.Play(Snd.Explosion, 0.7f, 1.3f, Pos);
        Sfx.Loop(Snd.Heli, g.HeliSlot(this), false);
        vel += MX.RUnit() * 10;
    }

    public override void Submit(float time)
    {
        var q = MX.YawQ(Yaw) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.12f);
        Renderer.Part(MeshKind.Sphere, Pos, q, new Vector3(3.6f, 3.4f, 8.5f), Col, Shaders.Metal);
        var back = -MX.Fwd(Yaw);
        Renderer.Limb(MeshKind.Cyl, Pos + back * 2, Pos + back * 11 + Vector3.UnitY * 1.2f, 0.6f, Col, Shaders.Metal);
        Renderer.Part(MeshKind.Cube, Pos + back * 11 + Vector3.UnitY * 2, MX.YawQ(Yaw), new Vector3(0.3f, 3f, 1.6f), Col, Shaders.Metal);
        Renderer.Part(MeshKind.Cube, Pos + Vector3.UnitY * 2.4f, MX.YawQ(rotor), new Vector3(0.6f, 0.15f, 18f), new Vector3(0.1f));
        Renderer.Part(MeshKind.Cube, Pos + Vector3.UnitY * 2.4f, MX.YawQ(rotor + MathF.PI / 2), new Vector3(0.6f, 0.15f, 18f), new Vector3(0.1f));
        Renderer.Part(MeshKind.Sphere, Pos + MX.Fwd(Yaw) * 3 + Vector3.UnitY * 0.6f, q, new Vector3(2.6f, 1.6f, 2.6f), new Vector3(0.1f, 0.15f, 0.2f), Shaders.Metal);
        if (MathF.Sin(time * 8) > 0.6f) Renderer.Part(MeshKind.Sphere, Pos - Vector3.UnitY * 1.8f, Quaternion.Identity, new Vector3(0.8f), new Vector3(1, 0.1f, 0.1f), Shaders.Emissive, 3);
        Renderer.Part(MeshKind.Sphere, Pos + MX.Fwd(Yaw) * 4.2f - Vector3.UnitY * 1.2f, Quaternion.Identity, new Vector3(0.9f), new Vector3(1, 1, 0.9f), Shaders.Emissive, 2.5f);
        if (!Dead) Renderer.AddLight(Pos + MX.Fwd(Yaw) * 30 - Vector3.UnitY * 30, 70, new Vector3(0.9f, 0.9f, 0.8f) * 1.2f);
    }
}

public class Jet : Unit
{
    public override float HitRadius => 10;
    public override int Points => 400;
    public override string Label => "JET SHOT DOWN";
    Vector3 vel;
    bool fired, soundPlayed;
    float life = 20;
    static readonly Vector3 Col = new(0.4f, 0.42f, 0.45f);

    public Jet(Vector3 p, Vector3 target)
    {
        Pos = p;
        var d = MX.Flat(target - p); d = Vector3.Normalize(d);
        vel = d * 210;
        Yaw = MX.YawOf(d);
    }

    public override void Update(float dt, GameSession g)
    {
        life -= dt;
        if (Dead)
        {
            vel.Y -= 30 * dt; Pos += vel * dt;
            if (MX.Chance(dt * 40)) Effects.Trail(Pos, 5, new Color(40, 35, 35, 200), 2.5f);
            if (Pos.Y < World.Height(Pos.X, Pos.Z) + 2 || life < 0) { Effects.Explosion(Pos, 12); Sfx.Play(Snd.Explosion, 1f, 0.8f, Pos); World.ScoreToPlayer = false; World.Damage(Pos, 18, 150, DmgSrc.Military); World.ScoreToPlayer = true; Removed = true; }
            return;
        }
        var p = g.Player;
        Pos += vel * dt;
        float want = MathF.Max(World.Height(Pos.X, Pos.Z), 0) + 150;
        Pos.Y = MX.Damp(Pos.Y, want, 1, dt);
        if (MX.Chance(dt * 40)) Effects.Trail(Pos - Vector3.Normalize(vel) * 8, 1.6f, new Color(220, 220, 230, 90), 2.5f);
        float dist = MX.FlatDist(p.Pos, Pos);
        if (!soundPlayed && dist < 900) { soundPlayed = true; Sfx.Play(Snd.Jet, 1f, MX.R(0.9f, 1.1f)); }
        var ahead = Vector3.Dot(MX.Flat(p.Pos - Pos), Vector3.Normalize(MX.Flat(vel)));
        if (!fired && ahead > 0 && ahead < 380 && Suppressed <= 0 && !p.Dead)
        {
            fired = true;
            for (int i = 0; i < 4; i++)
            {
                var from = Pos + MX.Right(Yaw) * (i - 1.5f) * 3;
                var v = Vector3.Normalize(p.Center + MX.RUnit() * 12 - from) * 170;
                g.SpawnProjectile(new Projectile { Pos = from, Vel = v, Kind = ProjKind.Missile, Damage = 9 + g.Heat, Radius = 12, Homing = true });
            }
            Sfx.Play(Snd.Missile, 1f, 0.8f, Pos);
        }
        if (life <= 0 || MathF.Abs(Pos.X) > 2600 || MathF.Abs(Pos.Z) > 2600) Removed = true;
    }

    public override void Kill(GameSession g)
    {
        if (Dead) return;
        Dead = true; life = 8;
        Effects.Explosion(Pos, 10, false);
        Sfx.Play(Snd.Explosion, 0.9f, 1.1f, Pos);
    }

    public override void Submit(float time)
    {
        var d = Vector3.Normalize(vel);
        var q = MX.FromToY(d);
        var yq = MX.YawQ(Yaw);
        Renderer.Add(MeshKind.Cyl, MX.Compose(Pos - d * 7, q, new Vector3(2.2f, 14, 2.2f)), Col, Shaders.Metal);
        Renderer.Add(MeshKind.Cone, MX.Compose(Pos + d * 7, q, new Vector3(2.2f, 4, 2.2f)), Col, Shaders.Metal);
        Renderer.Part(MeshKind.Cube, Pos - d * 1, yq, new Vector3(16, 0.4f, 5), Col * 0.9f, Shaders.Metal);
        Renderer.Part(MeshKind.Cube, Pos - d * 6 + Vector3.UnitY * 1.6f, yq, new Vector3(0.4f, 3.4f, 2.6f), Col * 0.9f, Shaders.Metal);
        Renderer.Part(MeshKind.Cube, Pos - d * 6.5f, yq, new Vector3(6, 0.3f, 2), Col * 0.9f, Shaders.Metal);
        if (!Dead) Renderer.AddGlow(MeshKind.Sphere, MX.Compose(Pos - d * 7.5f, q, new Vector3(1.8f, 5, 1.8f)), new Vector3(1f, 0.55f, 0.25f), 1.6f);
    }
}
