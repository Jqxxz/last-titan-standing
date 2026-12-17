using System.Numerics;
using Raylib_cs;

namespace LastTitan;

public enum BreathState { Ready, Charging, Firing, Cooldown }
public enum Move { None, Claw1, Claw2, Smash, Tail, Stomp, Roar, Special, Jump }

/// <summary>The player's titan: movement, abilities, resources and a fully procedural animated rig.</summary>
public partial class PlayerTitan
{
    public TitanStats St;
    public Vector3 Pos;
    public float Yaw;
    public Vector3 Vel;
    public float VelY;
    public bool Grounded = true;
    public float Hp, Stamina, Energy;
    public bool Dead;
    public float DeathT;

    // abilities
    public BreathState Breath = BreathState.Ready;
    public float BreathT, BreathCd;
    public const float ChargeTime = 1.1f;
    public Vector3 AimPoint;
    public Vector3 BeamStart, BeamEnd;
    public float BeamLen;
    public Move Cur = Move.None;
    public float MoveT, MoveDur;
    bool moveHit, queuedClaw;
    int combo;
    public float TailCd, StompCd, SpecialCd, RoarCd, JumpCd;
    public int SpecialIndex;
    public float RageT;
    public float HurtFlash, LastHurt = 99f, Stagger;
    public int ContactCount;
    float sprintHeld;
    public bool Sprinting;
    float hitStop;
    // dash / dodge
    public float DashT, DashCd, Invuln;
    public const float DashCooldown = 1.1f;
    Vector3 dashDir, moveDir;
    bool dodgeRewarded;
    public int PerfectDodges;
    // ground pound
    public bool Pounding;
    float landSquash;


    public float S => St.Scale;
    public float Radius => 11f * S * St.Def.Bulk;
    public float Height => 58f * S;
    public bool Raging => RageT > 0;
    public float DmgMul => Raging ? 1.5f : 1f;
    public SpecialDef CurrentSpecial => St.Specials[Math.Clamp(SpecialIndex, 0, St.Specials.Count - 1)];
    public Vector3 Fwd => MX.Fwd(Yaw);
    public Vector3 Center => Pos + Vector3.UnitY * Height * 0.5f;
    public Vector3 HeadPos { get; private set; }
    public Vector3 HeadFwd { get; private set; } = Vector3.UnitZ;
    public Vector3 MouthPos { get; private set; }

    public PlayerTitan(TitanStats st, Vector3 pos)
    {
        St = st; Pos = pos; Hp = st.MaxHp; Stamina = st.MaxStamina; Energy = st.MaxEnergy * 0.6f;
        Pos.Y = World.Height(pos.X, pos.Z);
    }

    // ------------------------------------------------------------------ update
    public void Update(float dt, GameSession g, Vector3 camFwd, Vector3 camRight, bool inputEnabled)
    {
        time += dt;
        if (hitStop > 0) { hitStop -= dt; dt *= 0.15f; }
        HurtFlash = MathF.Max(0, HurtFlash - dt * 3);
        LastHurt += dt;
        TailCd -= dt; StompCd -= dt; SpecialCd -= dt; RoarCd -= dt; JumpCd -= dt; Stagger -= dt; DashCd -= dt; Invuln -= dt;
        landSquash = MathF.Max(0, landSquash - dt * 3);
        if (RageT > 0) RageT -= dt;

        if (Dead) { DeathT += dt; Animate(dt, 0, g); return; }

        // regen
        if (LastHurt > 5f) Hp = MathF.Min(St.MaxHp, Hp + (St.Regen + 2f) * dt);
        else Hp = MathF.Min(St.MaxHp, Hp + St.Regen * dt);
        if (Raging) Hp = MathF.Min(St.MaxHp, Hp + 12 * dt);
        if (Breath != BreathState.Firing && Breath != BreathState.Charging) Energy = MathF.Min(St.MaxEnergy, Energy + St.EnergyRegen * dt);

        // ---------------- movement ----------------
        var mv = inputEnabled ? GameInput.Move() : Vector2.Zero;
        var dir = MX.Flat(camRight) * mv.X + MX.Flat(camFwd) * mv.Y;
        if (dir.LengthSquared() > 1e-4f) dir = Vector3.Normalize(dir);
        moveDir = dir;
        bool wantSprint = inputEnabled && GameInput.Down(Act.Sprint) && mv.LengthSquared() > 0.1f;
        if (wantSprint && Stamina > 1f) { Sprinting = true; sprintHeld += dt; }
        else { Sprinting = false; sprintHeld = 0; }
        if (Sprinting) Stamina = MathF.Max(0, Stamina - 17f * dt);
        else Stamina = MathF.Min(St.MaxStamina, Stamina + St.StaminaRegen * dt * (Cur == Move.None ? 1f : 0.4f));

        float speed = St.Speed * (Sprinting ? 1.8f : 1f) * (Raging ? 1.25f : 1f);
        float depth = World.WaterLevel - World.Height(Pos.X, Pos.Z);
        if (depth > 0) speed *= MathF.Max(0.45f, 1 - depth / 40f);
        speed *= 1 - MathF.Min(ContactCount * 0.22f, 0.5f);
        if (Breath == BreathState.Charging || Breath == BreathState.Firing) speed *= 0.35f;
        if (Cur is Move.Stomp or Move.Roar or Move.Smash or Move.Special) speed *= 0.15f;
        if (Cur is Move.Claw1 or Move.Claw2) speed *= 0.55f;
        if (Stagger > 0) speed *= 0.2f;

        var targetVel = dir * speed;
        float accel = Grounded ? 3.2f : 0.8f;
        if (DashT > 0)
        {
            // dash: a burst of speed that shoulder-checks through anything in the way
            DashT -= dt;
            float k = MX.Sat(DashT / 0.38f);
            Vel = dashDir * St.Speed * (2.2f + 3.4f * k);
            if (MX.Chance(dt * 30)) Effects.Dust(Pos + MX.RUnit() * 8 * S, 12 * S, 1);
            if (MX.Chance(dt * 40)) Effects.GlowPuff(Center + MX.RUnit() * 10 * S, -dashDir * 30, 9 * S, ToColor(St.Glow * 0.7f), 0.35f);
            World.Damage(Pos + dashDir * Radius + Vector3.UnitY * 18 * S, 16 * S, 420 * St.MeleeDmg * DmgMul * dt * 6, DmgSrc.Melee);
        }
        else Vel = MX.Damp(Vel, targetVel, accel, dt);
        if (Stagger > 0) Vel = MX.Damp(Vel, Vector3.Zero, 1.5f, dt);

        // facing
        bool aiming = Breath == BreathState.Charging || Breath == BreathState.Firing;
        if (aiming)
        {
            var ad = MX.Flat(AimPoint - Pos);
            if (ad.LengthSquared() > 1) Yaw = MX.DampAngle(Yaw, MX.YawOf(ad), 6f, dt);
        }
        else if (Cur == Move.Tail) { }
        else if (Cur is Move.Claw1 or Move.Claw2 or Move.Smash)
        {
            var ad = MX.Flat(camFwd);
            Yaw = MX.DampAngle(Yaw, MX.YawOf(ad), 8f, dt);
        }
        else if (dir.LengthSquared() > 0.01f)
            Yaw = MX.DampAngle(Yaw, MX.YawOf(dir), Sprinting ? 2.6f : 3.6f, dt);

        Pos += Vel * dt;
        Pos.X = MX.Clamp(Pos.X, -World.PlayHalf, World.PlayHalf); Pos.Z = MX.Clamp(Pos.Z, -World.PlayHalf, World.PlayHalf);

        // vertical
        float ground = World.Height(Pos.X, Pos.Z);
        VelY -= 42f * dt;
        Pos.Y += VelY * dt;
        if (Pos.Y <= ground)
        {
            if (Pounding)
            {
                // ground pound: the whole titan hits the ground like a meteor
                Pounding = false; landSquash = 1f;
                float s = S;
                g.PlayerAttack(Pos + Vector3.UnitY * 6, 95 * s, 190 * St.MeleeDmg * DmgMul, DmgSrc.Stomp, Vector3.UnitY, 34, ring: true);
                Effects.Dust(Pos, 70 * s, 34);
                Effects.AddRing(Pos + Vector3.UnitY, 140 * s, 1.0f, new Vector3(1f, 0.78f, 0.5f));
                Effects.AddRing(Pos + Vector3.UnitY, 80 * s, 0.6f, St.Glow);
                Effects.AddFlash(Pos + Vector3.UnitY * 10, 120 * s, St.Glow * 2.5f, 0.35f);
                World.AddScorch(Pos, 70 * s);
                for (int i = 0; i < 14; i++)
                {
                    var dir2 = MX.Flat(MX.RUnit()); if (dir2.LengthSquared() < 0.01f) dir2 = Vector3.UnitX;
                    Debris.Spawn(Pos + Vector3.Normalize(dir2) * 30 * s + Vector3.UnitY * 3, Vector3.Normalize(dir2) * MX.R(20, 45) + Vector3.UnitY * MX.R(25, 55), new Vector3(MX.R(3, 7), MX.R(2, 5), MX.R(3, 7)) * MathF.Sqrt(s), new Vector3(0.42f, 0.38f, 0.34f), 0, 0);
                }
                hitStop = 0.16f; Renderer.Flash = 0.5f; CameraRig.Shake(1.5f); CameraRig.Aberration(0.7f);
                Sfx.Play(Snd.Stomp, 1f, 0.65f); Sfx.Play(Snd.BigExplosion, 0.7f, 0.7f);
                g.OnGroundPound();
            }
            else if (!Grounded && VelY < -18f)
            {
                landSquash = 0.6f;
                // heavy landing
                g.PlayerAttack(Pos + Vector3.UnitY * 4, 40 * S, 45 * St.MeleeDmg * DmgMul, DmgSrc.Stomp, Vector3.Zero, 0);
                Effects.Dust(Pos, 30 * S, 16);
                Effects.AddRing(Pos + Vector3.UnitY, 55 * S, 0.7f, new Vector3(0.9f, 0.7f, 0.5f));
                CameraRig.Shake(0.7f);
                Sfx.Play(Snd.Stomp, 1f, 0.9f);
            }
            Pos.Y = ground; VelY = 0; Grounded = true;
        }
        else if (Pos.Y > ground + 0.5f) Grounded = false;

        // pushing through buildings
        float spd = MX.Flat(Vel).Length();
        ContactCount = spd > 2f || Cur == Move.Tail ? World.BodyContact(Pos, Radius, Height * 0.75f, 300f * St.MeleeDmg * DmgMul * (Sprinting ? 1.6f : 1f), dt) : 0;
        if (ContactCount > 0 && Sprinting) CameraRig.Shake(0.08f);

        // ---------------- actions ----------------
        if (inputEnabled) HandleInput(g);
        UpdateMove(dt, g);
        UpdateBreath(dt, g, inputEnabled);

        // ---------------- animation ----------------
        Animate(dt, spd, g);
    }

    void HandleInput(GameSession g)
    {
        bool busyBreath = Breath == BreathState.Charging || Breath == BreathState.Firing;
        if (GameInput.Pressed(Act.CycleAbility) && St.Specials.Count > 1)
        {
            SpecialIndex = (SpecialIndex + 1) % St.Specials.Count;
            Sfx.Play(Snd.UiClick, 0.6f);
            g.Notify($"SPECIAL: {CurrentSpecial.Name}");
        }
        if (busyBreath || Stagger > 0) return;

        if (GameInput.Pressed(Act.Dash) && !Pounding)
        {
            if (DashCd > 0) { }
            else if (Stamina < 18) g.Notify("NOT ENOUGH STAMINA", true);
            else
            {
                dashDir = moveDir.LengthSquared() > 0.01f ? moveDir : Fwd;
                DashT = 0.38f; Invuln = 0.5f; DashCd = DashCooldown; dodgeRewarded = false;
                Stamina -= 18; Cur = Move.None; combo = 0;
                Yaw = MX.YawOf(dashDir);
                Sfx.Play(Snd.Whoosh, 1f, 0.55f); Effects.Dust(Pos, 26 * S, 10);
                CameraRig.Aberration(0.35f);
                return;
            }
        }
        // F in the air: ground pound
        if (GameInput.Pressed(Act.Stomp) && !Grounded && !Pounding && Pos.Y > World.Height(Pos.X, Pos.Z) + 6)
        {
            Pounding = true; VelY = -95f; Vel *= 0.3f; Cur = Move.None;
            Sfx.Play(Snd.Whoosh, 1f, 0.4f);
            return;
        }

        if (GameInput.Pressed(Act.Attack))
        {
            if (Cur is Move.Claw1 or Move.Claw2 && MoveT > MoveDur * 0.45f) queuedClaw = true;
            else if (Cur == Move.None && Stamina >= 4) StartClaw();
        }
        if (Cur != Move.None) return;

        if (GameInput.Pressed(Act.Tail))
        {
            if (TailCd > 0) g.Notify("TAIL WHIP RECHARGING", true);
            else if (Stamina < 15) g.Notify("NOT ENOUGH STAMINA", true);
            else { Begin(Move.Tail, 0.85f); TailCd = 3.5f; Stamina -= 15; Sfx.Play(Snd.Whoosh, 1f, 0.7f); }
        }
        else if (GameInput.Pressed(Act.Stomp))
        {
            if (StompCd > 0) g.Notify("GROUND STOMP RECHARGING", true);
            else if (Stamina < 22) g.Notify("NOT ENOUGH STAMINA", true);
            else { Begin(Move.Stomp, 1.0f); StompCd = 5f; Stamina -= 22; }
        }
        else if (GameInput.Pressed(Act.Jump) && Grounded && JumpCd <= 0)
        {
            if (Stamina < 18) g.Notify("NOT ENOUGH STAMINA", true);
            else { VelY = 36f; Grounded = false; Stamina -= 18; JumpCd = 1.0f; Sfx.Play(Snd.Whoosh, 0.6f, 0.5f); Effects.Dust(Pos, 20 * S, 8); }
        }
        else if (GameInput.Pressed(Act.Roar))
        {
            if (RoarCd > 0) g.Notify("ROAR RECHARGING", true);
            else { Begin(Move.Roar, 2.4f); RoarCd = 14f; Sfx.Play(Snd.Roar, 1f, 1f / MathF.Sqrt(S)); }
        }
        else if (GameInput.Pressed(Act.Special))
        {
            var sp = CurrentSpecial;
            if (SpecialCd > 0) g.Notify($"{sp.Name} RECHARGING", true);
            else if (Energy < sp.Energy) g.Notify($"NEED {sp.Energy:0} ENERGY", true);
            else
            {
                Energy -= sp.Energy; SpecialCd = sp.Cooldown;
                Begin(Move.Special, sp.Id == "pulse" ? 1.6f : sp.Id == "rage" ? 1.4f : 0.8f);
                if (sp.Id == "rage") { Sfx.Play(Snd.Roar, 1f, 0.85f); }
                else Sfx.Play(Snd.BreathCharge, 0.8f, sp.Id == "pulse" ? 0.8f : 1.4f);
            }
        }
    }

    void StartClaw()
    {
        var m = combo switch { 0 => Move.Claw1, 1 => Move.Claw2, _ => Move.Smash };
        Begin(m, m == Move.Smash ? 0.85f : 0.55f);
        Stamina -= m == Move.Smash ? 8 : 4;
        combo = (combo + 1) % 3;
        Sfx.Play(Snd.Whoosh, 0.7f, m == Move.Smash ? 0.6f : MX.R(0.9f, 1.2f));
    }

    public void AttractRoar() { if (Cur == Move.None) { Begin(Move.Roar, 2.4f); Sfx.Play(Snd.Roar, 0.55f, 1f / MathF.Sqrt(S)); } }

    void Begin(Move m, float dur) { Cur = m; MoveT = 0; MoveDur = dur; moveHit = false; queuedClaw = false; }

    void UpdateMove(float dt, GameSession g)
    {
        if (Cur == Move.None) return;
        MoveT += dt;
        float u = MoveT / MoveDur;
        var f = Fwd; var r = MX.Right(Yaw);
        float s = S;
        switch (Cur)
        {
            case Move.Claw1:
            case Move.Claw2:
                if (!moveHit && u > 0.42f)
                {
                    moveHit = true;
                    var side = Cur == Move.Claw1 ? r : -r;
                    var c = Pos + f * 17 * s + side * 3 * s + Vector3.UnitY * 30 * s;
                    int n = g.PlayerAttack(c, 17 * s, 70 * St.MeleeDmg * DmgMul, DmgSrc.Melee, f + side * 0.6f, 18);
                    if (n > 0) { hitStop = 0.06f; CameraRig.Shake(0.25f); Sfx.Play(Snd.Punch, 1f, MX.R(0.8f, 1.1f)); }
                    // slash arc
                    for (int i = 0; i < 7; i++)
                    {
                        float a = (i / 6f - 0.5f) * 1.6f * (Cur == Move.Claw1 ? 1 : -1);
                        var ap = Pos + (f * MathF.Cos(a) + r * MathF.Sin(a)) * 19 * s + Vector3.UnitY * (26 + i * 1.2f) * s;
                        Effects.GlowPuff(ap, (r * MathF.Cos(a) - f * MathF.Sin(a)) * 25 * (Cur == Move.Claw1 ? -1 : 1), 3.2f * s, ToColor(St.Glow * 0.5f + new Vector3(0.5f)), 0.16f + i * 0.012f);
                    }
                    // a lower swipe too so small buildings are not missed
                    g.PlayerAttack(Pos + f * 18 * s + Vector3.UnitY * 14 * s, 13 * s, 50 * St.MeleeDmg * DmgMul, DmgSrc.Melee, f, 8);
                }
                break;
            case Move.Smash:
                if (!moveHit && u > 0.55f)
                {
                    moveHit = true;
                    var c = Pos + f * 20 * s + Vector3.UnitY * 8 * s;
                    g.PlayerAttack(c, 24 * s, 130 * St.MeleeDmg * DmgMul, DmgSrc.Melee, f + Vector3.UnitY * 0.3f, 30);
                    g.PlayerAttack(c + Vector3.UnitY * 18 * s, 18 * s, 90 * St.MeleeDmg * DmgMul, DmgSrc.Melee, f, 10);
                    Effects.Dust(c with { Y = Pos.Y }, 22 * s, 14);
                    Effects.AddRing(c with { Y = Pos.Y + 1 }, 40 * s, 0.6f, new Vector3(0.8f, 0.6f, 0.4f));
                    hitStop = 0.08f; CameraRig.Shake(0.6f); Sfx.Play(Snd.Stomp, 1f, 1.1f); Sfx.Play(Snd.Punch, 1f, 0.7f);
                }
                break;
            case Move.Tail:
                {
                    float active = MX.Sat((u - 0.15f) / 0.6f);
                    if (active > 0 && active < 1)
                    {
                        for (int i = 6; i < tail.Length; i += 2)
                            World.Damage(tail[i], 8f * s, 280f * St.MeleeDmg * DmgMul * dt * 6, DmgSrc.Melee);
                    }
                    if (!moveHit && u > 0.45f)
                    {
                        moveHit = true;
                        int n = g.PlayerAttack(Pos + Vector3.UnitY * 12 * s, 52 * s, 95 * St.MeleeDmg * DmgMul, DmgSrc.Melee, Vector3.Zero, 26, ring: true);
                        if (n > 0) { CameraRig.Shake(0.4f); Sfx.Play(Snd.Punch, 1f, 0.75f); }
                    }
                }
                break;
            case Move.Stomp:
                if (!moveHit && u > 0.5f)
                {
                    moveHit = true;
                    var foot = Pos + r * 7 * s + f * 4 * s;
                    g.PlayerAttack(foot + Vector3.UnitY * 6, 70 * s, 120 * St.MeleeDmg * DmgMul, DmgSrc.Stomp, Vector3.UnitY, 22, ring: true);
                    Effects.Dust(foot, 45 * s, 26);
                    Effects.AddRing(foot + Vector3.UnitY, 95 * s, 0.9f, new Vector3(1f, 0.75f, 0.5f));
                    Effects.AddRing(foot + Vector3.UnitY, 60 * s, 0.6f, new Vector3(0.6f, 0.5f, 0.4f));
                    World.AddScorch(foot, 40 * s);
                    CameraRig.Shake(1.1f); hitStop = 0.1f;
                    Sfx.Play(Snd.Stomp, 1f, 0.8f); Sfx.Play(Snd.Explosion, 0.5f, 0.6f);
                }
                break;
            case Move.Roar:
                if (!moveHit && u > 0.25f)
                {
                    moveHit = true;
                    Energy = MathF.Min(St.MaxEnergy, Energy + 20);
                    Hp = MathF.Min(St.MaxHp, Hp + St.MaxHp * 0.05f);
                    g.OnPlayerRoar();
                    CameraRig.Shake(0.5f);
                }
                if (u > 0.25f && u < 0.85f) CameraRig.Shake(0.05f);
                break;
            case Move.Special:
                UpdateSpecial(u, g);
                break;
        }
        if (MoveT >= MoveDur)
        {
            var was = Cur;
            Cur = Move.None;
            if (queuedClaw && was is Move.Claw1 or Move.Claw2) StartClaw();
            else if (was is Move.Claw1 or Move.Claw2 && !queuedClaw) combo = 0;
            if (was == Move.Smash) combo = 0;
        }
    }

    void UpdateSpecial(float u, GameSession g)
    {
        var sp = CurrentSpecial;
        float s = S;
        if (sp.Id == "flare" && !moveHit && u > 0.4f)
        {
            moveHit = true;
            g.PlayerAttack(Center, 60 * s, 110 * St.MeleeDmg * DmgMul, DmgSrc.Pulse, Vector3.Zero, 30, ring: true);
            Effects.AddRing(Pos + Vector3.UnitY * 3, 80 * s, 0.7f, St.Glow);
            Effects.AddFlash(Center, 160, St.Glow * 3, 0.5f);
            for (int i = 0; i < 30; i++) Effects.GlowPuff(Center, MX.RUnit() * 60, 8 * s, ToColor(St.Glow), 0.6f);
            CameraRig.Shake(0.6f); Sfx.Play(Snd.Pulse, 0.7f, 1.4f);
        }
        else if (sp.Id == "pulse" && !moveHit && u > 0.6f)
        {
            moveHit = true;
            g.PlayerAttack(Center, 170 * s, 320 * St.BreathDmg * DmgMul, DmgSrc.Pulse, Vector3.Zero, 45, ring: true);
            g.PlayerAttack(Pos + Vector3.UnitY * 60, 120 * s, 300, DmgSrc.Pulse, Vector3.Zero, 0);
            Effects.AddRing(Pos + Vector3.UnitY * 3, 230 * s, 1.3f, St.Glow);
            Effects.AddRing(Pos + Vector3.UnitY * 3, 150 * s, 0.9f, new Vector3(1f, 1f, 1f));
            Effects.AddFlash(Center, 500, St.Glow * 5, 1.0f);
            for (int i = 0; i < 80; i++) Effects.GlowPuff(Center, MX.RUnit() * 160, 14 * s, ToColor(St.Glow), 1.0f);
            Effects.Dust(Pos, 120 * s, 30);
            Renderer.Flash = 1f;
            CameraRig.Shake(1.6f); CameraRig.Aberration(1.5f);
            Sfx.Play(Snd.Pulse, 1f, 0.9f); Sfx.Play(Snd.BigExplosion, 0.8f, 0.8f);
        }
        else if (sp.Id == "rage" && !moveHit && u > 0.3f)
        {
            moveHit = true;
            RageT = 10f;
            CameraRig.Shake(0.7f); CameraRig.Aberration(0.8f);
            g.Notify("TITAN RAGE!");
        }
    }

    void UpdateBreath(float dt, GameSession g, bool input)
    {
        bool held = input && GameInput.Down(Act.Breath);
        switch (Breath)
        {
            case BreathState.Ready:
                if (input && GameInput.Pressed(Act.Breath) && Cur == Move.None && Stagger <= 0)
                {
                    if (Energy < 15) g.Notify("NOT ENOUGH ENERGY", true);
                    else { Breath = BreathState.Charging; BreathT = 0; Sfx.Play(Snd.BreathCharge, 1f, 1f); }
                }
                break;
            case BreathState.Charging:
                BreathT += dt;
                if (!held) { Breath = BreathState.Ready; break; }
                if (BreathT >= ChargeTime)
                {
                    Breath = BreathState.Firing; BreathT = 0;
                    Sfx.Play(Snd.Roar, 0.8f, 1.15f / MathF.Sqrt(S));
                    CameraRig.Aberration(0.6f);
                }
                break;
            case BreathState.Firing:
                BreathT += dt;
                Energy -= St.EnergyDrain * dt;
                if (!held || Energy <= 0 || Stagger > 0)
                {
                    Energy = MathF.Max(0, Energy);
                    Breath = BreathState.Cooldown; BreathCd = St.BreathCooldown;
                    Sfx.Loop(Snd.BreathLoop, 0, false);
                    break;
                }
                FireBeam(dt, g);
                Sfx.Loop(Snd.BreathLoop, 0, true, 0.9f, 0.9f + 0.1f * MathF.Sin(time * 7));
                break;
            case BreathState.Cooldown:
                BreathCd -= dt;
                if (BreathCd <= 0) Breath = BreathState.Ready;
                break;
        }
    }

    void FireBeam(float dt, GameSession g)
    {
        var o = MouthPos;
        var d = AimPoint - o;
        if (d.LengthSquared() < 1) d = HeadFwd;
        d = Vector3.Normalize(d);
        // keep the beam within a cone in front of the head
        var hf = Fwd;
        if (Vector3.Dot(MX.Flat(d), hf) < 0.3f) d = Vector3.Normalize(Vector3.Lerp(d, hf, 0.6f));
        float len = g.BeamTrace(o, d, 900f, out var hitPoint);
        BeamStart = o; BeamEnd = o + d * len; BeamLen = len;
        float dps = 520f * St.BreathDmg * DmgMul * (1 + MathF.Min(BreathT, 3f) / 6f);   // overcharge: up to +50% after 3 s
        g.PlayerAttack(BeamEnd, 13f * S, dps * dt, DmgSrc.Breath, d, 0);
        g.BeamSweep(o, BeamEnd, 6f * S, dps * dt);
        if (MX.Chance(dt * 9)) World.AddScorch(BeamEnd, MX.R(16, 26) * S);
        if (MX.Chance(dt * 14)) Effects.Molten(BeamEnd, MX.R(14, 24) * S, St.Glow * 0.6f + new Vector3(0.5f, 0.25f, 0.05f));
        if (MX.Chance(dt * 4)) Effects.AddFire(BeamEnd, MX.R(5, 10), MX.R(8, 18));
        Effects.AtomicImpact(BeamEnd, St.Glow, 8 * S);
        CameraRig.Shake(0.07f);
        Renderer.AddLight(BeamEnd + Vector3.UnitY * 6, 120 * S, St.Glow * 3.2f);
        Renderer.AddLight(o + d * MathF.Min(len, 80) * 0.5f, 90 * S, St.Glow * 2.2f);
        Renderer.AddLight(o, 60 * S, St.Glow * 2f);
        if (MX.Chance(dt * 6)) Sfx.Play(Snd.Explosion, 0.5f, MX.R(0.9f, 1.3f), BeamEnd, 0.15f);
    }

    public void TakeDamage(float amount, Vector3 knockDir, float knock, GameSession g)
    {
        if (Dead) return;
        if (Invuln > 0)
        {
            // dodged: a hit during the dash is a perfect dodge
            if (!dodgeRewarded && amount > 5) { dodgeRewarded = true; PerfectDodges++; DashCd = 0; g.PerfectDodge(); }
            return;
        }
        if (Raging) amount *= 0.7f;
        if (Hp < St.MaxHp * 0.2f) amount *= 0.75f;   // last stand
        Hp -= amount;
        HurtFlash = 1f; LastHurt = 0;
        if (knock > 0)
        {
            knockDir.Y = 0;
            if (knockDir.LengthSquared() > 0.001f) Vel += Vector3.Normalize(knockDir) * knock;
            if (knock > 25) { Stagger = 0.6f; Cur = Move.None; if (Breath is BreathState.Charging or BreathState.Firing) { Breath = BreathState.Cooldown; BreathCd = St.BreathCooldown; Sfx.Loop(Snd.BreathLoop, 0, false); } }
        }
        if (amount > 30) { CameraRig.Shake(MathF.Min(1f, amount / 80f)); Sfx.Play(Snd.Hurt, 0.6f, MX.R(0.9f, 1.1f), null, 0.4f); }
        if (Hp <= 0)
        {
            Hp = 0; Dead = true; DeathT = 0; Cur = Move.None;
            if (Breath == BreathState.Firing) Sfx.Loop(Snd.BreathLoop, 0, false);
            Breath = BreathState.Cooldown;
            Sfx.Play(Snd.Roar, 1f, 0.7f);
        }
    }
}
