using System.Numerics;
using Raylib_cs;

namespace LastTitan;

/// <summary>One run: the player, enemies, military, scoring, combos, waves and win/lose.</summary>
public class GameSession
{
    public PlayerTitan Player;
    public readonly List<EnemyTitan> Enemies = new();
    public readonly List<Unit> Units = new();
    public readonly List<Projectile> Projectiles = new();
    readonly List<Projectile> pending = new();
    public float Time;
    public bool Attract;            // menu background mode
    public bool HidePlayer;

    // scoring
    public long Score;
    public int Combo, MaxCombo;
    public float ComboTimer;
    public const float ComboWindow = 4f;
    public float Multiplier => 1 + MathF.Min(Combo / 12, 14) * 0.5f;
    public int BuildingsDestroyed, UnitsDestroyed, BossesKilled;
    public int Heat => 1 + (Score >= 8000 ? 1 : 0) + (Score >= 30000 ? 1 : 0) + (Score >= 70000 ? 1 : 0) + (Score >= 130000 ? 1 : 0);

    // flow
    public int Phase;               // 0 rampage, odd = campaign boss fight, even = interlude, 99 victory/endless
    public bool Final;              // the final battle against MAGORR
    public bool FinalWon;
    int stage;                      // campaign bosses defeated
    static readonly (EnemyDef def, bool ocean)[] Campaign = { (EnemyTitan.Skarrgoth, true), (EnemyTitan.Zharak, false), (EnemyTitan.Kronaxis, false) };
    float phaseTimer, nextBossScore = 20000, endlessTimer;
    bool finalSpawned;
    public bool Victory, VictoryShown, Over, Banked;
    public float VictoryT;
    public string Objective = "";
    public EnemyTitan Boss => Enemies.FirstOrDefault(e => e.Alive);

    // feedback
    public readonly List<(string text, float t, bool big)> Feed = new();
    public string Toast; public float ToastT; public bool ToastWarn;
    public readonly List<(Vector3 pos, string text, float t, bool big)> Popups = new();

    float tankTimer = 4, heliTimer = 25, jetTimer = 60, attractRoar = 6;
    readonly SaveData save;

    public GameSession(SaveData save, string titanId, int form, bool attract, bool final = false)
    {
        this.save = save;
        Attract = attract;
        Final = final;
        World.Generate(attract ? 7 : Environment.TickCount);
        Effects.Clear(); Debris.Clear();
        var st = Progression.Compute(save, titanId, form);
        Player = new PlayerTitan(st, new Vector3(World.LineX(1), 0, World.LineX(10))) { Yaw = MathF.PI * 0.5f };
        if (attract)
        {
            Player.Pos = new Vector3(-1548, 0, -640);
            Player.Pos.Y = World.Height(Player.Pos.X, Player.Pos.Z);
            Player.Yaw = -MathF.PI * 0.5f;
            World.ClearAround(Player.Pos, 140);
        }
        CameraRig.Reset();
        CameraRig.Yaw = Player.Yaw; CameraRig.Pitch = 0.16f;
        World.OnScore = OnScore;
        World.ScoreToPlayer = true;
        Debris.OnBigImpact = (p, s) =>
        {
            Effects.Dust(p, s * 0.8f, 6);
            Sfx.Play(Snd.Crumble, 0.6f, MX.R(0.7f, 1f), p, 0.1f);
            CameraRig.ShakeAt(p, 0.25f);
            World.ScoreToPlayer = false; World.Damage(p, s * 0.5f, 60, DmgSrc.Explosion); World.ScoreToPlayer = true;
        };
        Objective = final ? "FINAL BATTLE: the Primal Colossus is coming. Defeat MAGORR." : "RAMPAGE: wreck the city. 20,000 points will draw out a rival titan.";
        Renderer.VeinCol = st.Glow;
    }

    // ------------------------------------------------------------------ combat API
    static float BuildingMul(DmgSrc s) => s switch { DmgSrc.Melee => 1.5f, DmgSrc.Stomp => 1.3f, DmgSrc.Pulse => 1.4f, _ => 1f };
    static float EnemyMul(DmgSrc s) => s switch { DmgSrc.Melee => 1.7f, DmgSrc.Breath => 0.62f, DmgSrc.Stomp => 0.9f, DmgSrc.Pulse => 1.1f, _ => 1f };

    public int PlayerAttack(Vector3 c, float r, float dmg, DmgSrc src, Vector3 knockDir, float knock, bool ring = false)
    {
        int n = World.Damage(c, r, dmg * BuildingMul(src), src);
        foreach (var e in Enemies)
        {
            if (!e.Targetable) continue;
            float d = Vector3.Distance(c, e.BodyCenter) - e.Radius;
            float dh = Vector3.Distance(c, e.HeadPos) - 9 * e.S;
            if (MathF.Min(d, dh) > r) continue;
            n++;
            bool crit = dh < r && src == DmgSrc.Melee;
            float amount = dmg * EnemyMul(src) * (crit ? 1.3f : 1f);
            if (src != DmgSrc.Breath)
            {
                var hp = Vector3.Lerp(c, e.BodyCenter, 0.5f);
                Effects.Sparks(hp, 14, 40, new Color(255, 200, 120, 255));
                Effects.GlowPuff(hp, Vector3.Zero, 30, new Color(255, 180, 100, 255), 0.2f);
                Sfx.Play(Snd.Punch, 1f, MX.R(0.6f, 0.8f), hp, 0.05f);
            }
            if (e.TakeDamage(amount, knockDir * knock, this)) EnemyKilled(e);
        }
        foreach (var u in Units)
        {
            if (u.Dead) continue;
            if (Vector3.Distance(c, u.Pos) < r + u.HitRadius) KillUnit(u);
        }
        foreach (var p in Projectiles)
            if (p.FromEnemy == false && !p.Dead && src is DmgSrc.Pulse && Vector3.Distance(c, p.Pos) < r) p.Dead = true;
        return n;
    }

    public float BeamTrace(Vector3 o, Vector3 d, float max, out Vector3 hit)
    {
        float t = World.Raycast(o, d, max, out _);
        foreach (var e in Enemies)
        {
            if (!e.Targetable) continue;
            float ts = MX.RaySphere(o, d, e.BodyCenter, e.Radius);
            if (ts > 0 && ts < t) t = ts;
            float th = MX.RaySphere(o, d, e.HeadPos, 10 * e.S);
            if (th > 0 && th < t) t = th;
        }
        foreach (var u in Units)
        {
            if (u.Dead || u is Tank) continue;
            float ts = MX.RaySphere(o, d, u.Pos, u.HitRadius * 1.6f);
            if (ts > 0 && ts < t) { KillUnit(u); }
        }
        hit = o + d * t;
        return t;
    }

    public void BeamSweep(Vector3 a, Vector3 b, float radius, float dmg)
    {
        foreach (var u in Units)
        {
            if (u.Dead) continue;
            if (MX.SegDist(a, b, u.Pos, out _) < radius + u.HitRadius) KillUnit(u);
        }
        foreach (var p in Projectiles)
            if (!p.Dead && MX.SegDist(a, b, p.Pos, out _) < radius + 4) { p.Dead = true; Effects.Explosion(p.Pos, 5, false); }
    }

    void KillUnit(Unit u)
    {
        if (u.Dead) return;
        u.Kill(this);
        UnitsDestroyed++;
        OnScore(u.Pos, u.Points, u.Label, false);
        Player.Energy = MathF.Min(Player.St.MaxEnergy, Player.Energy + 4);
    }

    void EnemyKilled(EnemyTitan e)
    {
        BossesKilled++;
        OnScore(e.BodyCenter, e.Def.Points, $"{e.Def.Name} DEFEATED", true);
        for (int i = 0; i < 4; i++) Effects.Explosion(e.BodyCenter + MX.RUnit() * 15 * e.S + Vector3.UnitY * 10 * e.S, 12 * e.S);
        Effects.AddRing(e.Pos + Vector3.UnitY * 2, 200, 1.4f, e.Def.Crystal);
        Sfx.Play(Snd.BigExplosion, 1f, 0.8f);
        CameraRig.Shake(1.4f);
        CameraRig.Cinematic(e.BodyCenter, e.Pos + MX.Fwd(e.Yaw + 2.2f) * 160 + Vector3.UnitY * 70, 4f);
        if (!Player.Dead)
        {
            Player.Hp = MathF.Min(Player.St.MaxHp, Player.Hp + Player.St.MaxHp * 0.35f);
            Player.Energy = Player.St.MaxEnergy;
        }
        Notify($"{e.Def.Name} HAS FALLEN");
        if (Final)
        {
            if (e.Def.Style == 3) { FinalWon = true; Victory = true; VictoryT = 0; Phase = 99; Objective = "MAGORR HAS FALLEN. YOU ARE THE LAST TITAN STANDING."; Sfx.SetMusic(Sfx.Track.Battle); }
        }
        else if (Phase != 99)
        {
            stage++;
            if (stage >= Campaign.Length)
            {
                Phase = 99; Victory = true; VictoryT = 0;
                Objective = "VICTORY. Endless rampage: rival titans keep coming.";
                endlessTimer = 0;
            }
            else
            {
                Phase = stage * 2; phaseTimer = 0; nextBossScore = Score + 40000;
                Objective = $"{stage} of {Campaign.Length} rivals defeated. Keep destroying to provoke the next titan.";
            }
            Sfx.SetMusic(Sfx.Track.Battle);
        }
        else { Sfx.SetMusic(Sfx.Track.Battle); endlessTimer = 0; }
    }

    public void SpawnProjectile(Projectile p) => pending.Add(p);

    public int HeliSlot(Heli h) => Math.Max(0, Units.OfType<Heli>().ToList().IndexOf(h)) % 4;

    public void OnPlayerRoar()
    {
        foreach (var u in Units) u.Suppressed = 4.5f;
        Notify("THE MILITARY FALTERS");
        Effects.AddRing(Player.Pos + Vector3.UnitY * 3, 160 * Player.S, 1.2f, new Vector3(0.6f, 0.6f, 0.7f));
    }

    public void Notify(string msg, bool warn = false)
    {
        if (Attract) return;
        if (warn && Toast == msg && ToastT > 0.6f) return;
        Toast = msg; ToastT = warn ? 1.2f : 2.2f; ToastWarn = warn;
        if (warn) Sfx.Play(Snd.UiHover, 0.5f, 0.6f, null, 0.3f);
    }

    void OnScore(Vector3 pos, int pts, string label, bool big)
    {
        if (Attract) return;
        Combo++;
        MaxCombo = Math.Max(MaxCombo, Combo);
        ComboTimer = ComboWindow;
        long add = (long)(pts * Multiplier);
        Score += add;
        Player.Energy = MathF.Min(Player.St.MaxEnergy, Player.Energy + (big ? 6f : 0.35f));
        if (label != null)
        {
            if (label.Contains("BUILDING") || label.Contains("SKYSCRAPER") || label.Contains("LANDMARK") || label.Contains("SHIP")) BuildingsDestroyed++;
            Feed.Insert(0, ($"+{add:N0}  {label}", 3.5f, big));
            if (Feed.Count > 6) Feed.RemoveAt(Feed.Count - 1);
            Popups.Add((pos, $"+{add:N0}", 1.6f, big));
        }
        else if (pts >= 50 && MX.Chance(0.6f)) Popups.Add((pos, $"+{add:N0}", 0.9f, false));
        if (Popups.Count > 40) Popups.RemoveAt(0);
    }

    // ------------------------------------------------------------------ update
    public void Update(float dt, Settings settings)
    {
        Time += dt;
        bool input = !Attract && !CameraRig.InCinematic && !Player.Dead;

        // aim from the camera centre
        if (!Attract)
        {
            var co = CameraRig.Cam.Position; var cd = Vector3.Normalize(CameraRig.Cam.Target - co);
            float start = Vector3.Distance(co, Player.Center) * 0.6f;
            float t = BeamTraceNoKill(co + cd * start, cd, 1100f);
            Player.AimPoint = co + cd * (start + t);
        }

        Player.Update(dt, this, CameraRig.Forward, CameraRig.Right, input);
        if (Attract) AttractAI(dt);

        foreach (var e in Enemies) e.Update(dt, this);
        Enemies.RemoveAll(e => e.Removed);
        foreach (var u in Units) u.Update(dt, this);
        Units.RemoveAll(u => u.Removed);
        foreach (var p in Projectiles) if (!p.Dead) p.Update(dt, this);
        Projectiles.RemoveAll(p => p.Dead);
        Projectiles.AddRange(pending); pending.Clear();

        World.Update(dt, Time);
        Debris.Update(dt);
        Effects.Update(dt, World.Height);

        // combo
        if (ComboTimer > 0) { ComboTimer -= dt; if (ComboTimer <= 0) Combo = 0; }
        for (int i = Feed.Count - 1; i >= 0; i--) { var f = Feed[i]; f.t -= dt; Feed[i] = f; if (f.t <= 0) Feed.RemoveAt(i); }
        for (int i = Popups.Count - 1; i >= 0; i--) { var f = Popups[i]; f.t -= dt; f.pos.Y += dt * 12; Popups[i] = f; if (f.t <= 0) Popups.RemoveAt(i); }
        ToastT -= dt;

        if (!Attract)
        {
            Waves(dt);
            if (!Final) Military(dt);
            if (Victory) VictoryT += dt;
            if (Player.Dead && Player.DeathT > 3.5f) Over = true;
        }

        CameraRig.Update(dt, Player, input, settings);
        var bossFx = Boss;
        Renderer.Damage = MX.Damp(Renderer.Damage, Player.HurtFlash * 0.5f + (Player.Hp < Player.St.MaxHp * 0.25f ? 0.25f + 0.1f * MathF.Sin(Time * 5) : 0), 8, dt);
        Renderer.Aberration = CameraRig.AberrationAmt + (Player.Raging ? 0.4f : 0);
        Renderer.Letterbox = CameraRig.Letterbox;
        Renderer.Flash = MathF.Max(0, Renderer.Flash - dt * 2);
    }

    float BeamTraceNoKill(Vector3 o, Vector3 d, float max)
    {
        float t = World.Raycast(o, d, max, out _);
        foreach (var e in Enemies)
        {
            if (!e.Targetable) continue;
            float ts = MX.RaySphere(o, d, e.BodyCenter, e.Radius);
            if (ts > 0 && ts < t) t = ts;
        }
        return t;
    }

    void AttractAI(float dt)
    {
        // the menu titan idles and occasionally roars
        attractRoar -= dt;
        if (attractRoar <= 0) { attractRoar = MX.R(14, 22); Player.AttractRoar(); }
    }

    void Waves(float dt)
    {
        phaseTimer += dt;
        if (Final)
        {
            if (!finalSpawned && phaseTimer > 3f)
            {
                finalSpawned = true;
                // as tall as the skyscrapers, and a little taller than the fully grown player
                var mg = EnemyTitan.Magorr.Clone(1f);
                mg.Scale = MathF.Max(EnemyTitan.Magorr.Scale, Player.Height * 1.12f / 54f);
                mg.Speed = EnemyTitan.Magorr.Speed * MathF.Sqrt(mg.Scale / EnemyTitan.Magorr.Scale);
                SpawnBoss(mg, false, 1f);
            }
        }
        else if (Phase != 99 && Phase % 2 == 0 && Boss == null && (Score >= nextBossScore || phaseTimer > 220))
            SpawnBoss(Campaign[stage].def, Campaign[stage].ocean, 1f);
        else if (Phase == 99 && Boss == null)
        {
            endlessTimer += dt;
            if (endlessTimer > 110)
            {
                endlessTimer = 0;
                var pool = new[] { EnemyTitan.Skarrgoth, EnemyTitan.Zharak, EnemyTitan.Serrakh, EnemyTitan.Kronaxis };
                var basedef = pool[MX.RI(0, pool.Length)];
                SpawnBoss(basedef, MX.Chance(0.4f), 1f + Math.Max(0, BossesKilled - Campaign.Length) * 0.2f);
            }
        }
        if (Phase == 99 && !VictoryShown && VictoryT > 4.5f) VictoryShown = true;
    }

    void SpawnBoss(EnemyDef def, bool fromOcean, float hpMul)
    {
        Vector3 pos;
        if (fromOcean) pos = new Vector3(-1880, 0, MX.Clamp(Player.Pos.Z + MX.R(-250, 250), -1200, 1200));
        else
        {
            var away = MX.Flat(-Player.Pos); if (away.LengthSquared() < 1) away = Vector3.UnitX;
            away = Vector3.Normalize(away);
            pos = Player.Pos + away * (380 + 40 * def.Scale); pos.X = MX.Clamp(pos.X, -1350, 1350); pos.Z = MX.Clamp(pos.Z, -1350, 1350);
        }
        var d = def.Clone(hpMul);
        var yaw = MX.YawOf(MX.Flat(Player.Pos - pos));
        var e = new EnemyTitan(d, pos, yaw);
        Enemies.Add(e);
        if (!Final && Phase != 99 && Phase % 2 == 0) Phase++;
        Objective = $"DEFEAT {d.Name}, {d.Title}";
        Sfx.SetMusic(Sfx.Track.Boss);
        float ck = MathF.Max(1f, d.Scale / 1.5f);
        var camFrom = pos + (MX.Fwd(yaw) * 280 + Vector3.UnitY * 95 + MX.Right(yaw) * 110) * ck;
        CameraRig.Cinematic(pos + Vector3.UnitY * 30 * ck, camFrom, 5.5f);
        Sfx.Play(Snd.EnemyRoar, 1f, 0.9f / d.Scale);
        Notify($"WARNING: {d.Name} APPROACHES");
        foreach (var u in Units) u.Suppressed = 6;
    }

    void Military(float dt)
    {
        int heat = Heat;
        int tanks = Units.Count(u => u is Tank), helis = Units.Count(u => u is Heli && !u.Dead);
        int maxTanks = 2 + heat * 2, maxHelis = heat >= 2 ? heat - 1 + (heat >= 4 ? 1 : 0) : 0;
        if (Boss != null) { maxTanks = Math.Max(1, maxTanks / 2); maxHelis = Math.Max(0, maxHelis - 1); }
        tankTimer -= dt; heliTimer -= dt; jetTimer -= dt;
        if (tankTimer <= 0 && tanks < maxTanks)
        {
            tankTimer = MX.R(4, 8) / heat;
            for (int tries = 0; tries < 8; tries++)
            {
                var p = new Vector3(World.LineX(MX.RI(0, World.Lines)), 0, World.LineX(MX.RI(0, World.Lines)));
                float d = MX.FlatDist(p, Player.Pos);
                if (d > 300 && d < 900) { Units.Add(new Tank(p)); break; }
            }
        }
        if (heliTimer <= 0 && helis < maxHelis)
        {
            heliTimer = MX.R(10, 18) / MathF.Sqrt(heat);
            float a = MX.R(0, 6.28f);
            Units.Add(new Heli(Player.Pos + new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * 750 + Vector3.UnitY * 130));
            if (helis == 0) Notify("HELICOPTERS INBOUND");
        }
        if (heat >= 3 && jetTimer <= 0)
        {
            jetTimer = MX.R(28, 40) - heat * 3;
            float a = MX.R(0, 6.28f);
            var from = Player.Pos + new Vector3(MathF.Cos(a), 0, MathF.Sin(a)) * 2600 + Vector3.UnitY * 220;
            Units.Add(new Jet(from, Player.Pos));
            Units.Add(new Jet(from + MX.Right(MX.YawOf(Player.Pos - from)) * 40, Player.Pos + MX.Right(MX.YawOf(Player.Pos - from)) * 40));
            Notify("AIRSTRIKE INCOMING");
        }
    }

    // ------------------------------------------------------------------ rendering
    public void Render()
    {
        var cam = CameraRig.Cam;
        View.Set(cam, Raylib.GetScreenWidth() / (float)Math.Max(1, Raylib.GetScreenHeight()));
        var fwd = Vector3.Normalize(cam.Target - cam.Position);
        World.Submit(cam.Position, fwd, Time);
        Debris.Submit(cam.Position, fwd);
        if (!HidePlayer) Player.Submit();
        foreach (var e in Enemies) e.Submit();
        foreach (var u in Units) u.Submit(Time);
        foreach (var p in Projectiles) p.Submit();
        Effects.SubmitGeometry();
        // city ambient glow lights near the camera
        Renderer.AddLight(Player.Pos + Vector3.UnitY * 120, 260, new Vector3(0.12f, 0.1f, 0.12f));
        Renderer.RenderScene(cam, Time, () =>
        {
            World.DrawDecals();
            Effects.DrawMolten();
            var pg = Player.Pos with { Y = World.Height(Player.Pos.X, Player.Pos.Z) + 0.5f };
            Renderer.GroundDecal(Renderer.ShadowTex, pg, 46 * Player.S, new Color(0, 0, 0, 140));
            foreach (var e in Enemies)
                Renderer.GroundDecal(Renderer.ShadowTex, e.Pos with { Y = World.Height(e.Pos.X, e.Pos.Z) + 0.5f }, 90 * e.S, new Color(0, 0, 0, 255));
            Effects.Draw(cam);
        });
    }

    /// <summary>Adds the run's rewards to the save once.</summary>
    public int Bank()
    {
        if (Banked || Attract) return 0;
        Banked = true;
        int ep = Progression.EpForRun(Score, BossesKilled);
        save.EvolutionPoints += ep;
        save.CareerScore += Score;
        save.BestScore = Math.Max(save.BestScore, Score);
        save.TitansDefeated += BossesKilled;
        save.Runs++;
        if (Victory) save.BeatGame = true;
        if (FinalWon) save.FinalBeaten = true;
        save.Save();
        return ep;
    }
}
