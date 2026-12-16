using System.Numerics;
using Raylib_cs;

namespace LastTitan;

public enum BreathState { Ready, Charging, Firing, Cooldown }
public enum Move { None, Claw1, Claw2, Smash, Tail, Stomp, Roar, Special, Jump }

/// <summary>The player's titan: movement, abilities, resources and a fully procedural animated rig.</summary>
public class PlayerTitan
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

    // animation
    float phase, walkBlend, lean, bob;
    float prevStepSin;
    float jawOpen, headPitch, headYawOff;
    float swingR, swingL, smash, stompLift, roarPose, chargePose, spinOffset;
    readonly Vector3[] tail = new Vector3[16];
    bool tailInit;
    float time;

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
        TailCd -= dt; StompCd -= dt; SpecialCd -= dt; RoarCd -= dt; JumpCd -= dt; Stagger -= dt;
        if (RageT > 0) RageT -= dt;

        if (Dead) { DeathT += dt; UpdateTail(dt); return; }

        // regen
        if (LastHurt > 5f) Hp = MathF.Min(St.MaxHp, Hp + (St.Regen + 2f) * dt);
        else Hp = MathF.Min(St.MaxHp, Hp + St.Regen * dt);
        if (Raging) Hp = MathF.Min(St.MaxHp, Hp + 12 * dt);
        if (Breath != BreathState.Firing && Breath != BreathState.Charging) Energy = MathF.Min(St.MaxEnergy, Energy + St.EnergyRegen * dt);

        // ---------------- movement ----------------
        var mv = inputEnabled ? GameInput.Move() : Vector2.Zero;
        var dir = MX.Flat(camRight) * mv.X + MX.Flat(camFwd) * mv.Y;
        if (dir.LengthSquared() > 1e-4f) dir = Vector3.Normalize(dir);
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
        Vel = MX.Damp(Vel, targetVel, accel, dt) ;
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
        Pos.X = MX.Clamp(Pos.X, -1950, 1950); Pos.Z = MX.Clamp(Pos.Z, -1950, 1950);

        // vertical
        float ground = World.Height(Pos.X, Pos.Z);
        VelY -= 42f * dt;
        Pos.Y += VelY * dt;
        if (Pos.Y <= ground)
        {
            if (!Grounded && VelY < -18f)
            {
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
            else { Begin(Move.Tail, 0.85f); TailCd = 4f; Stamina -= 15; Sfx.Play(Snd.Whoosh, 1f, 0.7f); }
        }
        else if (GameInput.Pressed(Act.Stomp))
        {
            if (StompCd > 0) g.Notify("GROUND STOMP RECHARGING", true);
            else if (Stamina < 22) g.Notify("NOT ENOUGH STAMINA", true);
            else { Begin(Move.Stomp, 1.0f); StompCd = 6f; Stamina -= 22; }
        }
        else if (GameInput.Pressed(Act.Jump) && Grounded && JumpCd <= 0)
        {
            if (Stamina < 18) g.Notify("NOT ENOUGH STAMINA", true);
            else { VelY = 30f; Grounded = false; Stamina -= 18; JumpCd = 1.2f; Sfx.Play(Snd.Whoosh, 0.6f, 0.5f); Effects.Dust(Pos, 20 * S, 8); }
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
                    if (n > 0) { hitStop = 0.05f; CameraRig.Shake(0.25f); Sfx.Play(Snd.Punch, 1f, MX.R(0.8f, 1.1f)); }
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
                        for (int i = 8; i < tail.Length; i += 2)
                            World.Damage(tail[i], 7f * s, 280f * St.MeleeDmg * DmgMul * dt * 6, DmgSrc.Melee);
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
        float dps = 520f * St.BreathDmg * DmgMul;
        g.PlayerAttack(BeamEnd, 13f * S, dps * dt, DmgSrc.Breath, d, 0);
        g.BeamSweep(o, BeamEnd, 6f * S, dps * dt);
        if (MX.Chance(dt * 9)) World.AddScorch(BeamEnd, MX.R(16, 26) * S);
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
        if (Raging) amount *= 0.7f;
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

    // ------------------------------------------------------------------ animation
    void Animate(float dt, float spd, GameSession g)
    {
        float stride = 16f * S;
        float targetWalk = MX.Sat(spd / (St.Speed * 0.6f));
        walkBlend = MX.Damp(walkBlend, Grounded ? targetWalk : 0.2f, 6f, dt);
        phase += spd / stride * MathF.PI * dt * 0.85f + dt * 0.3f * (1 - walkBlend);
        lean = MX.Damp(lean, Sprinting ? 0.32f : 0.08f + walkBlend * 0.1f, 3f, dt);

        // footsteps
        float st = MathF.Sin(phase);
        if (walkBlend > 0.3f && Grounded && MathF.Sign(st) != MathF.Sign(prevStepSin))
        {
            var foot = Pos + MX.Right(Yaw) * (st > 0 ? 7 : -7) * S + Fwd * 6 * S;
            Effects.Dust(foot, 9 * S, 3);
            World.Damage(foot + Vector3.UnitY * 2, 8 * S, 200, DmgSrc.Body);
            CameraRig.Shake(0.12f + (Sprinting ? 0.12f : 0));
            Sfx.Play(Snd.Stomp, 0.32f, MX.R(1.2f, 1.45f), foot, 0.15f);
            if (World.Height(foot.X, foot.Z) < World.WaterLevel)
                for (int i = 0; i < 6; i++) Effects.Emit(foot + Vector3.UnitY * 4 + MX.RUnit() * 3, MX.RUnit() * 8 + Vector3.UnitY * 18, 1.2f, 4, 9, new Color(200, 220, 230, 200), new Color(200, 220, 230, 0), false, 0.5f, 25f);
        }
        prevStepSin = st;

        float u = Cur != Move.None ? MoveT / MoveDur : 0;
        float bell(float a, float b) => MX.Sat(MathF.Sin(MX.Sat((u - a) / (b - a)) * MathF.PI));
        swingR = MX.Damp(swingR, Cur == Move.Claw1 ? (u < 0.35f ? -u / 0.35f : 1) : 0, 16, dt);
        swingL = MX.Damp(swingL, Cur == Move.Claw2 ? (u < 0.35f ? -u / 0.35f : 1) : 0, 16, dt);
        smash = MX.Damp(smash, Cur == Move.Smash ? (u < 0.5f ? u / 0.5f : 1 + (u - 0.5f) * 0.2f) : 0, 12, dt);
        stompLift = MX.Damp(stompLift, Cur == Move.Stomp ? (u < 0.45f ? u / 0.45f : MathF.Max(0, 1 - (u - 0.45f) * 12)) : 0, 16, dt);
        roarPose = MX.Damp(roarPose, Cur == Move.Roar ? bell(0.05f, 0.95f) : (Cur == Move.Special && CurrentSpecial.Id == "rage" ? bell(0, 1) : 0), 6, dt);
        bool charging = Breath == BreathState.Charging || Breath == BreathState.Firing || (Cur == Move.Special && CurrentSpecial.Id != "rage");
        chargePose = MX.Damp(chargePose, charging ? 1 : 0, 5, dt);
        if (Cur == Move.Tail)
        {
            float e = MX.Smooth(0.1f, 0.85f, u);
            spinOffset = e * MathF.PI * 2;
        }
        else spinOffset = 0;
        jawOpen = MX.Damp(jawOpen, Breath == BreathState.Firing ? 1f : roarPose > 0.2f ? roarPose : chargePose * 0.25f + (Cur is Move.Claw1 or Move.Claw2 ? 0.3f : 0), 10, dt);

        // head aim
        float targetPitch = 0, targetYawOff = 0;
        if (Breath is BreathState.Charging or BreathState.Firing)
        {
            var ad = AimPoint - (Pos + Vector3.UnitY * 50 * S);
            float flat = MathF.Sqrt(ad.X * ad.X + ad.Z * ad.Z);
            targetPitch = MX.Clamp(MathF.Atan2(ad.Y, flat), -0.7f, 0.6f);
            targetYawOff = MX.Clamp(MX.WrapAngle(MX.YawOf(ad) - Yaw), -0.6f, 0.6f);
        }
        targetPitch += roarPose * 0.75f;
        headPitch = MX.Damp(headPitch, targetPitch, 8, dt);
        headYawOff = MX.Damp(headYawOff, targetYawOff, 8, dt);
        UpdateTail(dt);
    }

    Quaternion BodyQ(out Vector3 hips)
    {
        float s = S;
        float bobY = -MathF.Abs(MathF.Sin(phase)) * 1.4f * s * walkBlend - stompLift * 1.5f * s + MathF.Sin(time * 1.6f) * 0.4f * s;
        hips = Pos + Vector3.UnitY * (24f * s + bobY);
        if (Dead)
        {
            float k = MX.Smooth(0, 2.2f, DeathT);
            hips = Pos + Vector3.UnitY * MX.Lerp(24f * s, 9f * s, k);
            return MX.YawQ(Yaw) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, k * 1.35f);
        }
        float roll = MathF.Sin(phase) * 0.05f * walkBlend + stompLift * 0.12f;
        float pitch = lean - roarPose * 0.25f + smash * 0.25f - chargePose * 0.08f;
        return MX.YawQ(Yaw + spinOffset) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, roll);
    }

    void UpdateTail(float dt)
    {
        var q = BodyQ(out var hips);
        float s = S, segLen = 4.6f * s * St.Def.TailLen;
        var root = hips + Vector3.Transform(new Vector3(0, -1.5f, -9f) * s, q);
        if (!tailInit)
        {
            for (int i = 0; i < tail.Length; i++) tail[i] = root + Vector3.Transform(new Vector3(0, -0.2f, -1), q) * segLen * i;
            tailInit = true;
        }
        tail[0] = root;
        var yq = MX.YawQ(Yaw + spinOffset);
        for (int i = 1; i < tail.Length; i++)
        {
            float k = i / (float)tail.Length;
            var local = new Vector3(MathF.Sin(time * 1.7f - i * 0.38f) * (0.12f + k * 0.35f) * (1 - walkBlend * 0.4f), -0.16f + k * 0.08f, -1f);
            var want = tail[i - 1] + Vector3.Transform(Vector3.Normalize(local), yq) * segLen;
            tail[i] = MX.Damp(tail[i], want, MathF.Max(2.5f, 10f - i * 0.45f), dt);
            var dd = tail[i] - tail[i - 1];
            float l = dd.Length();
            if (l > 0.001f) tail[i] = tail[i - 1] + dd / l * segLen;
            float gy = World.Height(tail[i].X, tail[i].Z) + (6.5f - i * 0.38f) * s * 0.35f;
            if (tail[i].Y < gy) tail[i].Y = gy;
        }
    }

    // ------------------------------------------------------------------ rendering
    static Color ToColor(Vector3 c) => new((byte)(MX.Sat(c.X) * 255), (byte)(MX.Sat(c.Y) * 255), (byte)(MX.Sat(c.Z) * 255), (byte)255);

    public void Submit()
    {
        var d = St.Def;
        float s = S, bulk = d.Bulk;
        var q = BodyQ(out var hips);
        Vector3 L(float x, float y, float z) => hips + Vector3.Transform(new Vector3(x, y, z) * s, q);
        var up = Vector3.Transform(Vector3.UnitY, q);
        var fwd = Vector3.Transform(Vector3.UnitZ, q);
        var right = Vector3.Transform(-Vector3.UnitX, q);

        float flash = HurtFlash * 0.6f;
        var skin = Vector3.Lerp(d.Skin, new Vector3(0.6f, 0.1f, 0.08f), flash);
        var belly = Vector3.Lerp(d.Belly, new Vector3(0.6f, 0.1f, 0.08f), flash);
        float vein = St.Vein + (Raging ? 1.2f : 0) + chargePose * 0.3f;
        Renderer.VeinCol = Raging ? new Vector3(1f, 0.2f, 0.1f) : St.Glow;
        int SK = Shaders.Skin;

        // torso
        var chest = L(0, 14, 5);
        var neckBase = L(0, 19, 7);
        Part(MeshKind.SphereHi, hips, q, new Vector3(15, 14, 17) * s * new Vector3(bulk, 1, bulk), skin, SK, vein);
        Elong(hips + up * 1 * s, chest, 8.6f * s * bulk, skin, SK, vein, 1.25f);
        Part(MeshKind.SphereHi, chest, q, new Vector3(17.5f * bulk, 13, 13) * s, skin, SK, vein);
        Elong(L(0, -2, 6.5f), L(0, 15, 9.5f), 5.5f * s * bulk, belly, SK, 0, 1.15f);

        // neck & head
        float hp = headPitch, hy = headYawOff;
        var headQ = MX.YawQ(Yaw + spinOffset + hy) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, -hp + lean * 0.5f);
        if (Dead) headQ = q;
        var headUp = Vector3.Transform(Vector3.UnitY, headQ);
        var headFwd = Vector3.Transform(Vector3.UnitZ, headQ);
        var headRight = Vector3.Transform(-Vector3.UnitX, headQ);
        var head = neckBase + up * 8.5f * s + fwd * 5.5f * s + headFwd * 4.5f * s;
        HeadPos = head; HeadFwd = headFwd;
        Elong(neckBase - up * 2 * s, head - headFwd * 3 * s - headUp * 1.5f * s, 5.8f * s, skin, SK, vein, 1.2f);
        Part(MeshKind.Sphere, head - headFwd * 1.5f * s - headUp * 1.8f * s, headQ, new Vector3(8.2f, 6.5f, 7.5f) * s, skin, SK, 0);
        Part(MeshKind.SphereHi, head, headQ, new Vector3(7.2f, 6f, 9.5f) * s, skin, SK, vein * 0.5f);
        var snout = head + headFwd * 6.5f * s - headUp * 0.9f * s;
        Part(MeshKind.Sphere, snout, headQ, new Vector3(5.2f, 3.8f, 10.5f) * s, skin, SK, 0);
        Part(MeshKind.Sphere, snout + headFwd * 4.4f * s + headUp * 0.4f * s, headQ, new Vector3(3.6f, 2.6f, 3f) * s, skin * 0.85f, SK, 0);
        var jawQ = headQ * Quaternion.CreateFromAxisAngle(Vector3.UnitX, jawOpen * 0.55f);
        var jawUp = Vector3.Transform(Vector3.UnitY, jawQ);
        var jawFwd = Vector3.Transform(Vector3.UnitZ, jawQ);
        var jaw = head + headFwd * 1.0f * s - headUp * 2.9f * s + jawFwd * 5 * s;
        Part(MeshKind.Sphere, jaw, jawQ, new Vector3(4.8f, 2.3f, 11f) * s, belly, SK, 0);
        // brow ridges and eyes
        foreach (float sd in new[] { -1f, 1f })
        {
            var eye = head + headFwd * 4.0f * s + headUp * 1.2f * s + headRight * sd * 2.7f * s;
            Part(MeshKind.Sphere, eye, headQ, new Vector3(1.1f, 0.75f, 1.2f) * s, Raging ? new Vector3(1, 0.2f, 0.1f) : d.Eye, Shaders.Emissive, 2.4f);
            var browQ = headQ * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, sd * 0.35f);
            Part(MeshKind.Sphere, eye + headUp * 0.9f * s - headFwd * 0.6f * s + headRight * sd * 0.2f * s, browQ, new Vector3(2.6f, 1.1f, 5f) * s, skin * 0.75f, SK, 0);
        }
        if (jawOpen > 0.15f)
        {
            for (int i = 0; i < 4; i++)
                foreach (float sd in new[] { -1f, 1f })
                {
                    var tb = snout + headFwd * (2.5f - i * 1.8f) * s + headRight * sd * 2.3f * s - headUp * 2.0f * s;
                    Renderer.Limb(MeshKind.Cone, tb, tb - headUp * 1.6f * s, 0.45f * s, new Vector3(0.85f, 0.82f, 0.7f));
                }
            if (Breath != BreathState.Ready || chargePose > 0.3f)
                Renderer.AddGlow(MeshKind.Sphere, MX.Compose(head + headFwd * 4 * s - headUp * 1.5f * s, headQ, new Vector3(5, 3, 9) * s), St.Glow, 1.2f * (chargePose + 0.2f));
        }
        MouthPos = head + headFwd * 12 * s - headUp * 1.8f * s;

        // arms
        for (int side = 0; side < 2; side++)
        {
            float sd = side == 0 ? -1 : 1; // -1 left, +1 right (right = -X local)
            var shoulder = L(-sd * 10.5f * bulk, 13, 8);
            float sw = side == 1 ? swingR : swingL;
            // rest pose
            var upDir = new Vector3(-sd * 0.35f, -0.75f, 0.55f);
            var foreDir = new Vector3(-sd * 0.05f, 0.05f, 1f);
            // swipe: wind up (sw<0) out to side, strike (sw>0) across
            if (sw < 0) { upDir = Vector3.Lerp(upDir, new Vector3(-sd * 1f, 0.5f, -0.1f), -sw); foreDir = Vector3.Lerp(foreDir, new Vector3(-sd * 0.4f, 0.8f, 0.2f), -sw); }
            else if (sw > 0) { upDir = Vector3.Lerp(upDir, new Vector3(sd * 0.6f, -0.2f, 0.9f), sw); foreDir = Vector3.Lerp(foreDir, new Vector3(sd * 0.9f, -0.3f, 0.5f), sw); }
            if (smash > 0)
            {
                float k = MathF.Min(smash, 1);
                var raised = (new Vector3(-sd * 0.3f, 1f, 0.3f), new Vector3(0, 0.6f, 0.6f));
                var down = (new Vector3(-sd * 0.15f, -0.5f, 1f), new Vector3(0, -0.9f, 0.4f));
                float t2 = smash < 1 ? 0 : 1;
                upDir = Vector3.Lerp(upDir, t2 < 1 ? raised.Item1 : down.Item1, k);
                foreDir = Vector3.Lerp(foreDir, t2 < 1 ? raised.Item2 : down.Item2, k);
            }
            if (roarPose > 0) { upDir = Vector3.Lerp(upDir, new Vector3(-sd * 1f, 0.1f, 0.45f), roarPose); foreDir = Vector3.Lerp(foreDir, new Vector3(-sd * 0.5f, 0.6f, 0.6f), roarPose); }
            if (walkBlend > 0) { float a = MathF.Sin(phase + side * MathF.PI) * 0.2f * walkBlend; upDir += new Vector3(0, 0, a); }
            var elbow = shoulder + Vector3.Transform(Vector3.Normalize(upDir), q) * 9f * s;
            var hand = elbow + Vector3.Transform(Vector3.Normalize(foreDir), q) * 8f * s;
            Part(MeshKind.Sphere, shoulder, q, new Vector3(7.5f, 7.5f, 7.5f) * s * bulk, skin, SK, vein * 0.5f);
            Elong(shoulder, elbow, 3.4f * s * bulk, skin, SK, vein * 0.5f, 1.25f);
            Elong(elbow, hand, 2.8f * s * bulk, skin, SK, 0, 1.25f);
            Part(MeshKind.Sphere, hand, q, new Vector3(4.2f, 3.4f, 4.5f) * s, skin, SK, 0);
            var hd = Vector3.Normalize(hand - elbow);
            for (int c = -1; c <= 1; c++)
            {
                var cb = hand + hd * 1.6f * s + right * c * 1.3f * s;
                Renderer.Limb(MeshKind.Cone, cb, cb + (hd * 3.2f - up * 0.8f) * s, 0.55f * s, new Vector3(0.75f, 0.72f, 0.62f));
            }
        }

        // legs
        for (int side = 0; side < 2; side++)
        {
            float sd = side == 0 ? -1 : 1;
            float p = phase + side * MathF.PI;
            float swing = MathF.Sin(p) * 0.5f * walkBlend;
            float lift = MathF.Max(0, MathF.Cos(p)) * walkBlend;
            if (side == 1) lift = MathF.Max(lift, stompLift * 1.6f);
            if (!Grounded) lift = 0.6f;
            var hip = L(-sd * 8.5f * bulk, -1, 0);
            float a1 = 0.35f + swing + lift * 0.3f + (side == 1 ? stompLift * 0.5f : 0);
            float a2 = a1 - 0.95f - lift * 0.4f;
            Vector3 dirA(float a) => Vector3.Normalize(Vector3.Transform(new Vector3(0, -MathF.Cos(a), MathF.Sin(a)), MX.YawQ(Yaw + spinOffset)));
            var knee = hip + dirA(a1) * 12f * s;
            var ankle = knee + dirA(a2) * 12.5f * s;
            float gy = World.Height(ankle.X, ankle.Z) + 2.2f * s;
            if (Grounded && !Dead && ankle.Y < gy + lift * 4 * s) ankle.Y = MathF.Max(ankle.Y, gy);
            if (Dead) ankle.Y = MathF.Max(ankle.Y, gy);
            Elong(hip, knee, 7.0f * s * bulk, skin, SK, vein * 0.4f, 1.2f);
            Elong(knee, ankle, 4.6f * s * bulk, skin, SK, 0, 1.2f);
            var ff = MX.Fwd(Yaw + spinOffset);
            var foot = ankle + ff * 3 * s - Vector3.UnitY * 1.2f * s;
            Part(MeshKind.Sphere, foot, MX.YawQ(Yaw + spinOffset), new Vector3(7.5f, 3.6f, 11f) * s * new Vector3(bulk, 1, 1), skin, SK, 0);
            var fr = MX.Right(Yaw + spinOffset);
            for (int c = -1; c <= 1; c++)
            {
                var tb = foot + ff * 4.5f * s + fr * c * 2.3f * s;
                Renderer.Limb(MeshKind.Cone, tb, tb + ff * 2.4f * s - Vector3.UnitY * 0.6f * s, 0.7f * s, new Vector3(0.7f, 0.66f, 0.58f));
            }
        }

        // tail
        for (int i = 1; i < tail.Length; i++)
        {
            float k = i / (float)tail.Length;
            float r = MX.Lerp(7f, 1.1f, MathF.Pow(k, 0.85f)) * s * (0.8f + bulk * 0.2f);
            Elong(tail[i - 1], tail[i], r, skin, SK, vein * (1 - k), 1.45f);
        }

        // signature features
        if (d.Id == "thornback")
        {
            // armour spikes on shoulders, forearms and along the tail sides
            foreach (float sd in new[] { -1f, 1f })
            {
                for (int i = 0; i < 3; i++)
                {
                    var sb = L(-sd * (11 + i * 1.5f) * bulk, 15 - i * 2.5f, 6 - i * 3);
                    var sdir = Vector3.Normalize(Vector3.Transform(new Vector3(-sd * 0.8f, 0.7f, -0.3f), q));
                    Renderer.Limb(MeshKind.Cone, sb, sb + sdir * (6 - i) * s, 1.4f * s, d.Plate * 0.9f);
                }
            }
            for (int i = 3; i < tail.Length - 1; i += 2)
            {
                var dd = Vector3.Normalize(tail[i + 1] - tail[i]);
                var sideV = Vector3.Normalize(Vector3.Cross(dd, Vector3.UnitY));
                foreach (float sd in new[] { -1f, 1f })
                    Renderer.Limb(MeshKind.Cone, tail[i], tail[i] + (sideV * sd + Vector3.UnitY * 0.3f) * 6 * s * (1 - i / 18f), 1.1f * s, d.Plate * 0.8f);
            }
            var club = tail[^1];
            Renderer.Add(MeshKind.SphereHi, MX.Compose(club, Quaternion.Identity, new Vector3(6.5f) * s), skin, SK, 0, vein);
            for (int i = 0; i < 6; i++)
            {
                var cd = Vector3.Normalize(new Vector3(MathF.Cos(i * 1.047f), 0.4f, MathF.Sin(i * 1.047f)));
                Renderer.Limb(MeshKind.Cone, club, club + cd * 6.5f * s, 1.3f * s, d.Plate);
            }
        }
        else if (d.Id == "voltrex")
        {
            // swept-back horn crest and crackling arcs
            for (int i = 0; i < 4; i++)
                foreach (float sd in new[] { -1f, 1f })
                {
                    var hb = head - headFwd * (1.5f + i * 1.6f) * s + headUp * (2.5f - i * 0.4f) * s + headRight * sd * (2.2f + i * 0.5f) * s;
                    Renderer.Limb(MeshKind.Cone, hb, hb + (-headFwd * 1f + headUp * 0.45f + headRight * sd * 0.25f) * (7 - i) * s, 0.8f * s, d.Plate);
                }
            if (MX.Chance(0.25f + (Breath == BreathState.Firing ? 0.6f : 0)))
            {
                int a = MX.RI(0, tail.Length - 2);
                var pa = tail[a] + MX.RUnit() * 4 * s;
                Renderer.GlowLimb(MeshKind.Cyl, pa, pa + MX.RUnit() * 9 * s, 0.35f * s, new Vector3(0.9f, 0.7f, 1f), 1.8f);
            }
        }
        if (St.FormIndex >= 3 && MX.Chance(0.5f))
            Effects.GlowPuff(hips + MX.RUnit() * 18 * s + up * 10 * s, Vector3.UnitY * 10, 2.5f * s, ToColor(St.Glow), 0.8f);

        // dorsal plates: spine then tail. Glow travels tail -> head while charging.
        var spine = new List<(Vector3 p, Vector3 up, Vector3 dir, float size)>();
        for (int i = 0; i < 6; i++)
        {
            float k = i / 5f;
            var p = Vector3.Lerp(neckBase + up * 2 * s, hips + up * 6 * s - fwd * 4 * s, k) - fwd * 3 * s;
            spine.Add((p, Vector3.Normalize(up - fwd * 0.3f), -fwd, MX.Lerp(1.0f, 1.25f, MathF.Sin(k * MathF.PI))));
        }
        for (int i = 1; i < 11; i++)
        {
            var dd = Vector3.Normalize(tail[i] - tail[i - 1]);
            var side = Vector3.Normalize(Vector3.Cross(dd, Vector3.UnitY));
            var tup = Vector3.Normalize(Vector3.Cross(side, dd));
            float r = MX.Lerp(7f, 1.1f, MathF.Pow(i / 16f, 0.85f)) * s;
            spine.Add((tail[i] + tup * r * 0.6f, tup, dd, MX.Lerp(1.1f, 0.35f, i / 10f)));
        }
        float glowBase = 0;
        if (Breath == BreathState.Charging) glowBase = BreathT / ChargeTime;
        else if (Breath == BreathState.Firing) glowBase = 1;
        else if (Cur == Move.Special) glowBase = MX.Sat(MoveT / (MoveDur * 0.6f));
        int np = spine.Count;
        for (int i = 0; i < np; i++)
        {
            var (p, pu, pd, size) = spine[i];
            float order = (np - 1 - i) / (float)(np - 1);            // 0 at tail tip, 1 at neck
            float gk = MX.Sat(glowBase * 1.6f - (1 - order) * 0.6f);
            gk = MathF.Max(gk, Breath == BreathState.Firing ? 0.8f + 0.2f * MathF.Sin(time * 30 + i) : 0);
            gk = MathF.Max(gk, Raging ? 0.55f + 0.2f * MathF.Sin(time * 8 + i) : 0);
            gk = MathF.Max(gk, St.Vein * 0.25f);
            var glow = Raging ? new Vector3(1f, 0.25f, 0.1f) : St.Glow;
            var col = Vector3.Lerp(d.Plate, glow, gk);
            float sz = size * d.PlateSize * s;
            var pq = PlateQ(pu, pd);
            Renderer.Add(MeshKind.Cone, MX.Compose(p, pq, new Vector3(1.4f, 9f, 6.5f) * sz), col, Shaders.Plain, gk * 2.2f);
            foreach (float sd in new[] { -1f, 1f })
            {
                var sideV = Vector3.Normalize(Vector3.Cross(pd, pu)) * sd;
                var pq2 = PlateQ(Vector3.Normalize(pu + sideV * 0.35f), pd);
                Renderer.Add(MeshKind.Cone, MX.Compose(p + sideV * 2.4f * sz - pu * 1.2f * sz, pq2, new Vector3(1.1f, 6.5f, 4.6f) * sz), col, Shaders.Plain, gk * 2.2f);
            }
            if (gk > 0.05f)
                Renderer.AddGlow(MeshKind.Cone, MX.Compose(p - pu * 0.5f * sz, pq, new Vector3(2.6f, 11f, 8.5f) * sz), glow, gk * 0.5f);
        }
        if (glowBase > 0.1f || Raging) Renderer.AddLight(hips + up * 20 * s, 70 * s, (Raging ? new Vector3(1, 0.25f, 0.1f) : St.Glow) * (Raging ? 1.2f : glowBase * 2f));

        // atomic breath beam
        if (Breath == BreathState.Firing)
        {
            float flick = 0.85f + 0.15f * MathF.Sin(time * 50);
            Renderer.GlowLimb(MeshKind.Cyl, BeamStart, BeamEnd, 1.5f * s * flick, new Vector3(0.9f, 0.97f, 1f), 1.6f);
            Renderer.GlowLimb(MeshKind.Cyl, BeamStart, BeamEnd, 3.4f * s * flick, St.Glow, 1.0f);
            Renderer.GlowLimb(MeshKind.Cyl, BeamStart, BeamEnd, 6.5f * s, St.Glow, 0.35f);
            // spiral sparks along the beam
            var bd = BeamEnd - BeamStart; float bl = bd.Length();
            if (bl > 1)
            {
                bd /= bl;
                var bs = Vector3.Normalize(Vector3.Cross(bd, Vector3.UnitY));
                var bu = Vector3.Cross(bs, bd);
                for (int i = 0; i < 6; i++)
                {
                    float t = MX.R(0, bl);
                    float a = time * 25 + t * 0.15f;
                    var pp = BeamStart + bd * t + (bs * MathF.Cos(a) + bu * MathF.Sin(a)) * 5 * s;
                    Effects.GlowPuff(pp, bd * 30, 4 * s, ToColor(St.Glow), 0.25f);
                }
            }
            Renderer.AddGlow(MeshKind.Sphere, MX.Box(BeamEnd, new Vector3(20 * s)), St.Glow, 1.4f * flick);
            Renderer.AddGlow(MeshKind.Sphere, MX.Box(BeamStart, new Vector3(9 * s)), new Vector3(0.9f, 0.95f, 1f), 1.2f);
        }
        else if (Breath == BreathState.Charging)
        {
            float k = BreathT / ChargeTime;
            Renderer.AddGlow(MeshKind.Sphere, MX.Box(MouthPos, new Vector3(4 * s * k)), St.Glow, 1.5f * k);
            if (MX.Chance(0.6f)) Effects.GlowPuff(MouthPos + MX.RUnit() * 10 * s, -MX.RUnit() * 10, 2.5f * s, ToColor(St.Glow), 0.3f);
        }
        if (Raging && MX.Chance(0.4f)) Effects.GlowPuff(hips + MX.RUnit() * 15 * s, Vector3.UnitY * 12, 3 * s, new Color(255, 80, 30, 255), 0.6f);
    }

    static Quaternion PlateQ(Vector3 up, Vector3 dir)
    {
        // plate: mesh +Y points along 'up', mesh +Z along 'dir' (flat blade)
        var y = Vector3.Normalize(up);
        var z = Vector3.Normalize(dir - y * Vector3.Dot(dir, y));
        var x = Vector3.Cross(y, z);
        var m = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
        return Quaternion.CreateFromRotationMatrix(m);
    }

    static void Part(MeshKind k, Vector3 p, Quaternion q, Vector3 scale, Vector3 col, int type, float extra)
        => Renderer.Add(k, MX.Compose(p, q, scale), col, type, 0, extra);

    /// <summary>An elongated sphere spanning a to b.</summary>
    static void Elong(Vector3 a, Vector3 b, float r, Vector3 col, int type, float extra, float overlap)
    {
        var d = b - a; float len = d.Length();
        if (len < 0.01f) return;
        Renderer.Add(MeshKind.Sphere, MX.Compose((a + b) * 0.5f, MX.FromToY(d / len), new Vector3(r * 2, len * overlap + r * 0.5f, r * 2)), col, type, 0, extra);
    }
}
