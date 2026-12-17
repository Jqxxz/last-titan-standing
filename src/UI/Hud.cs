using System.Numerics;
using Raylib_cs;

namespace LastTitan;

/// <summary>In-game heads-up display.</summary>
public static class Hud
{
    static float hpGhost = 1, bossGhost = 1, scoreShown;
    static string lastBoss;

    public static void Draw(GameSession g, float dt, bool showFps)
    {
        float u = Ui.U; int W = Ui.W, H = Ui.H;
        var p = g.Player;
        if (CameraRig.Letterbox > 0.5f && !p.Dead)
        {
            if (g.Victory) DrawVictory(g, u, ToC(p.St.Glow));
            else DrawBossIntro(g);
            return;
        }

        // ---------- vitals (bottom left) ----------
        float x = 40 * u, y = H - 190 * u, bw = 430 * u;
        Raylib.DrawRectangleGradientH((int)(x - 40 * u), (int)(y - 20 * u), (int)(bw + 160 * u), (int)(210 * u), new Color(0, 0, 0, 170), new Color(0, 0, 0, 0));
        Ui.Txt(p.St.Def.Name, x, y - 8 * u, 40 * u, Color.White, 0, true);
        var nm = Ui.Measure(p.St.Def.Name, 40 * u, true);
        Ui.Txt(p.St.Form.Name + " FORM", x + nm.X + 14 * u, y + 6 * u, 22 * u, Ui.Cyan);
        if (p.Raging) Ui.Txt("RAGE " + p.RageT.ToString("0.0"), x + bw, y + 6 * u, 22 * u, Ui.Danger, 2);

        float hpF = p.Hp / p.St.MaxHp;
        hpGhost = hpGhost > hpF ? MX.Damp(hpGhost, hpF, 2.5f, dt) : hpF;
        y += 40 * u;
        var hpCol = hpF > 0.5f ? new Color(80, 220, 120, 255) : hpF > 0.25f ? new Color(240, 190, 60, 255) : Ui.Danger;
        Ui.Bar(x, y, bw, 20 * u, hpF, hpCol, null, hpGhost);
        Ui.Txt($"HEALTH  {p.Hp:0} / {p.St.MaxHp:0}", x + 6 * u, y + 1 * u, 17 * u, Color.White);
        if (hpF < 0.25f && !p.Dead) Ui.Txt(hpF < 0.2f ? "LAST STAND - DAMAGE TAKEN -25%" : "CRITICAL - GRAB GREEN ORBS", x + bw + 12 * u, y + 1 * u, 17 * u, Ui.A(Ui.Danger, 0.55f + 0.45f * MathF.Sin(g.Time * 8)));
        y += 30 * u;
        Ui.Bar(x, y, bw * 0.82f, 10 * u, p.Stamina / p.St.MaxStamina, new Color(240, 200, 80, 255));
        Ui.Txt("STAMINA", x + bw * 0.82f + 10 * u, y - 5 * u, 17 * u, Ui.Dim);
        y += 20 * u;
        float enF = p.Energy / p.St.MaxEnergy;
        var gc = ToC(p.St.Glow);
        Ui.Bar(x, y, bw, 16 * u, enF, gc);
        if (enF > 0.99f) Raylib.DrawRectangleLinesEx(new Rectangle(x - 2, y - 2, bw + 4, 16 * u + 4), 2, Ui.A(gc, 0.5f + 0.5f * MathF.Sin(g.Time * 6)));
        Ui.Txt($"ATOMIC ENERGY  {p.Energy:0}", x + 6 * u, y - 1 * u, 16 * u, Color.White);

        // ---------- abilities (bottom centre) ----------
        float cx = W / 2f, cy = H - 80 * u, sp = 100 * u, r = 38 * u;
        var sp0 = p.CurrentSpecial;
        var abil = new (string key, string name, float ready, bool active, bool usable)[]
        {
            ("LMB", "CLAW", p.Cur is Move.Claw1 or Move.Claw2 or Move.Smash ? 1 - p.MoveT / p.MoveDur : 0, p.Cur is Move.Claw1 or Move.Claw2 or Move.Smash, p.Stamina >= 4),
            ("RMB", "BREATH", p.Breath == BreathState.Cooldown ? p.BreathCd / p.St.BreathCooldown : 0, p.Breath is BreathState.Charging or BreathState.Firing, p.Energy >= 15),
            ("Q", "TAIL", MathF.Max(0, p.TailCd) / 3.5f, p.Cur == Move.Tail, p.Stamina >= 15),
            ("F", "STOMP", MathF.Max(0, p.StompCd) / 5f, p.Cur == Move.Stomp, p.Stamina >= 22),
            ("E", sp0.Name.Split(' ')[^1], MathF.Max(0, p.SpecialCd) / sp0.Cooldown, p.Cur == Move.Special || (sp0.Id == "rage" && p.Raging), p.Energy >= sp0.Energy),
            ("R", "ROAR", MathF.Max(0, p.RoarCd) / 14f, p.Cur == Move.Roar, true),
            ("CTRL", "DASH", MathF.Max(0, p.DashCd) / PlayerTitan.DashCooldown, p.DashT > 0, p.Stamina >= 18),
        };
        float startX = cx - sp * (abil.Length - 1) / 2f;
        for (int i = 0; i < abil.Length; i++)
        {
            var a = abil[i];
            var c = new Vector2(startX + i * sp, cy);
            bool ready = a.ready <= 0.001f && a.usable;
            Raylib.DrawCircleV(c, r + 3 * u, new Color(0, 0, 0, 190));
            var ring = a.active ? gc : ready ? Ui.Accent : new Color(70, 80, 95, 255);
            Raylib.DrawRing(c, r - 3 * u, r, 0, 360, 48, ring);
            if (a.ready > 0) Raylib.DrawCircleSector(c, r - 3 * u, -90, -90 + 360 * MX.Sat(a.ready), 40, new Color(0, 0, 0, 160));
            if (a.active) Raylib.DrawCircleV(c, r - 4 * u, Ui.A(gc, 0.25f + 0.15f * MathF.Sin(g.Time * 12)));
            Ui.Txt(a.name, c.X, c.Y - 8 * u, 14 * u, ready || a.active ? Color.White : Ui.Dim, 1);
            Ui.Txt(a.key, c.X, c.Y + r + 6 * u, 17 * u, Ui.Cyan, 1);
            if (i == 1 && p.Breath == BreathState.Charging)
                Raylib.DrawRing(c, r + 4 * u, r + 9 * u, -90, -90 + 360 * MX.Sat(p.BreathT / PlayerTitan.ChargeTime), 48, gc);
        }
        if (p.St.Specials.Count > 1) Ui.Txt("TAB / WHEEL: switch special", startX + sp * 4, cy - r - 28 * u, 15 * u, Ui.Dim, 1);
        if (!p.Grounded && !p.Pounding && !p.Dead) Ui.Txt("F  GROUND POUND", cx, cy - r - 58 * u, 22 * u, Ui.A(Ui.Gold, 0.6f + 0.4f * MathF.Sin(g.Time * 12)), 1, true);

        // ---------- score (top right) ----------
        scoreShown = MX.Damp(scoreShown, g.Score, 8, dt);
        if (MathF.Abs(scoreShown - g.Score) < 1) scoreShown = g.Score;
        float rx = W - 40 * u;
        Raylib.DrawRectangleGradientH((int)(W - 520 * u), 0, (int)(520 * u), (int)(170 * u), new Color(0, 0, 0, 0), new Color(0, 0, 0, 170));
        Ui.Txt("DESTRUCTION", rx, 26 * u, 20 * u, Ui.Dim, 2);
        Ui.GlowTxt(((long)scoreShown).ToString("N0"), rx, 46 * u, 64 * u, Color.White, gc, 2);
        if (g.Combo > 1)
        {
            float pulse = 1 + 0.08f * MathF.Max(0, MathF.Sin(g.Time * 10));
            Ui.Txt($"x{g.Multiplier:0.0}", rx, 112 * u, 38 * u * pulse, Ui.Gold, 2, true);
            Ui.Txt($"{g.Combo} COMBO", rx - 110 * u, 122 * u, 22 * u, Color.White, 2);
            Ui.Bar(rx - 260 * u, 156 * u, 260 * u, 5 * u, g.ComboTimer / g.ComboWindowNow, Ui.Gold);
        }

        // ---------- objective & threat (top left) ----------
        Raylib.DrawRectangleGradientH(0, 0, (int)(700 * u), (int)(110 * u), new Color(0, 0, 0, 170), new Color(0, 0, 0, 0));
        Ui.Txt("THREAT", 40 * u, 26 * u, 20 * u, Ui.Dim);
        for (int i = 0; i < 5; i++)
            Ui.Diamond(new Vector2(130 * u + i * 26 * u, 37 * u), 9 * u, i < g.Heat ? Ui.Danger : new Color(80, 60, 60, 255), i < g.Heat);
        Ui.Txt(g.Objective, 40 * u, 58 * u, 21 * u, Ui.Text);

        // ---------- contract ----------
        float fy = 150 * u;
        var ct = g.Contract;
        if (ct != null)
        {
            float a = ct.Done || ct.Failed ? MX.Sat(ct.EndT) : 1;
            var cc0 = ct.Done ? Ui.Gold : ct.Failed ? Ui.Danger : Ui.Cyan;
            Raylib.DrawRectangleGradientH(0, (int)(96 * u), (int)(520 * u), (int)(86 * u), new Color(0, 0, 0, (int)(150 * a)), new Color(0, 0, 0, 0));
            Ui.Txt(ct.Done ? "CONTRACT COMPLETE" : ct.Failed ? "CONTRACT FAILED" : "CONTRACT", 40 * u, 104 * u, 16 * u, Ui.A(cc0, a));
            Ui.Txt(ct.Name, 40 * u, 124 * u, 22 * u, Ui.A(Color.White, a), 0, true);
            float cf0 = MX.Sat(ct.Progress / (float)ct.Target);
            Ui.Bar(40 * u, 154 * u, 300 * u, 8 * u, cf0, Ui.A(cc0, a));
            Ui.Txt($"{Math.Min(ct.Progress, ct.Target)} / {ct.Target}", 350 * u, 148 * u, 17 * u, Ui.A(Ui.Text, a));
            if (!ct.Done && !ct.Failed) Ui.Txt($"{MathF.Ceiling(ct.Time):0}s", 440 * u, 148 * u, 17 * u, ct.Time < 10 ? Ui.A(Ui.Danger, 0.6f + 0.4f * MathF.Sin(g.Time * 10)) : Ui.Text);
            fy = 196 * u;
        }

        // ---------- feed (left) ----------
        foreach (var f in g.Feed)
        {
            float a = MX.Sat(f.t);
            Ui.Txt(f.text, 40 * u, fy, (f.big ? 26 : 21) * u, Ui.A(f.big ? Ui.Gold : Ui.Text, a));
            fy += (f.big ? 34 : 28) * u;
        }

        // ---------- popups (world space) ----------
        var cam = CameraRig.Cam;
        var cf = Vector3.Normalize(cam.Target - cam.Position);
        foreach (var pp in g.Popups)
        {
            if (Vector3.Dot(pp.pos - cam.Position, cf) < 10) continue;
            var sp2 = Raylib.GetWorldToScreen(pp.pos, cam);
            float a = MX.Sat(pp.t * 2);
            Ui.Txt(pp.text, sp2.X, sp2.Y, (pp.big ? 34 : 20) * u, Ui.A(pp.big ? Ui.Gold : new Color(255, 235, 200, 255), a), 1, pp.big);
        }

        // ---------- boss bar (top centre) ----------
        var boss = g.Boss;
        if (boss != null && boss.State != EnemyTitan.St.Emerge)
        {
            if (lastBoss != boss.Def.Name) { bossGhost = 1; lastBoss = boss.Def.Name; }
            float bf = boss.Hp / boss.Def.Hp;
            bossGhost = bossGhost > bf ? MX.Damp(bossGhost, bf, 2f, dt) : bf;
            float bwid = 820 * u, bx = W / 2f - bwid / 2, by = 118 * u;
            var bc = ToC(boss.Def.Crystal);
            Raylib.DrawRectangleGradientH((int)(bx - 120 * u), (int)(by - 74 * u), (int)(bwid / 2 + 120 * u), (int)(118 * u), new Color(0, 0, 0, 0), new Color(0, 0, 0, 150));
            Raylib.DrawRectangleGradientH((int)(bx + bwid / 2), (int)(by - 74 * u), (int)(bwid / 2 + 120 * u), (int)(118 * u), new Color(0, 0, 0, 150), new Color(0, 0, 0, 0));
            Ui.GlowTxt(boss.Def.Name, W / 2f, by - 66 * u, 40 * u, Color.White, bc, 1);
            Ui.Txt(boss.Def.Title + (boss.Enraged ? "  -  ENRAGED" : ""), W / 2f, by - 26 * u, 18 * u, boss.Enraged ? Ui.Danger : Ui.Dim, 1);
            Ui.Bar(bx, by, bwid, 16 * u, bf, boss.Enraged ? Ui.Mix(Ui.Danger, bc, 0.5f + 0.5f * MathF.Sin(g.Time * 8)) : bc, null, bossGhost);
            for (int i = 1; i < 10; i++) Raylib.DrawLineEx(new Vector2(bx + bwid * i / 10f, by), new Vector2(bx + bwid * i / 10f, by + 16 * u), 1, new Color(0, 0, 0, 120));
            if (!boss.Enraged) { Raylib.DrawRectangleV(new Vector2(bx + bwid * 0.5f - 2 * u, by - 5 * u), new Vector2(4 * u, 26 * u), Ui.Danger); }
            Ui.Txt($"{boss.Hp:N0} / {boss.Def.Hp:N0}", bx + bwid, by + 20 * u, 16 * u, Ui.Text, 2);
            if (boss.State == EnemyTitan.St.Stagger) Ui.Txt("STAGGERED - PUNISH IT!", W / 2f, by + 22 * u, 20 * u, Ui.Gold, 1);
            else if (boss.State == EnemyTitan.St.Windup && boss.Attack != EnemyTitan.Atk.Roar) Ui.Txt("HIT IT NOW TO COUNTER", W / 2f, by + 22 * u, 18 * u, Ui.A(Ui.Cyan, 0.6f + 0.4f * MathF.Sin(g.Time * 14)), 1);
            // off-screen indicator
            var toB = boss.BodyCenter - cam.Position;
            if (Vector3.Dot(toB, cf) < 0 || !OnScreen(Raylib.GetWorldToScreen(boss.BodyCenter, cam)))
            {
                float ang = MathF.Atan2(Vector3.Dot(toB, CameraRig.Right) * -1, Vector3.Dot(toB, MX.Flat(cf)));
                var c = new Vector2(W / 2f + MathF.Sin(ang) * 300 * u, H / 2f - MathF.Cos(ang) * 300 * u);
                Ui.Diamond(c, 14 * u, bc, true);
                Ui.Txt(boss.Def.Name, c.X, c.Y + 18 * u, 16 * u, bc, 1);
            }
        }

        // ---------- crosshair ----------
        var cc = new Vector2(W / 2f, H / 2f);
        var chCol = p.Breath == BreathState.Ready && p.Energy >= 15 ? Ui.A(gc, 0.9f) : new Color(255, 255, 255, 120);
        Raylib.DrawRing(cc, 9 * u, 11 * u, 0, 360, 32, chCol);
        Raylib.DrawCircleV(cc, 2 * u, chCol);

        // ---------- toast ----------
        if (g.ToastT > 0 && g.Toast != null)
        {
            float a = MX.Sat(g.ToastT * 2);
            Ui.Txt(g.Toast, W / 2f, H * 0.22f, (g.ToastWarn ? 24 : 36) * u, Ui.A(g.ToastWarn ? new Color(255, 150, 120, 255) : Color.White, a), 1, !g.ToastWarn);
        }

        DrawRadar(g, u);

        // ---------- banner (milestones, contracts, phases) ----------
        if (g.BannerT > 0 && g.Banner != null)
        {
            float k = 2.6f - g.BannerT;
            float a = MX.Sat(g.BannerT * 1.8f) * MX.Sat(k * 6);
            float pop = 1 + 0.35f * MathF.Max(0, 1 - k * 5);
            float by2 = H * 0.33f;
            Raylib.DrawRectangleGradientH(0, (int)(by2 - 14 * u), W / 2, (int)(120 * u), new Color(0, 0, 0, 0), new Color(0, 0, 0, (int)(140 * a)));
            Raylib.DrawRectangleGradientH(W / 2, (int)(by2 - 14 * u), W / 2, (int)(120 * u), new Color(0, 0, 0, (int)(140 * a)), new Color(0, 0, 0, 0));
            Ui.GlowTxt(g.Banner, W / 2f, by2, 64 * u * pop, Ui.A(Color.White, a), Ui.A(g.BannerCol, a), 1);
            if (g.BannerSub != null) Ui.Txt(g.BannerSub, W / 2f, by2 + 72 * u, 24 * u, Ui.A(g.BannerCol, a), 1);
        }

        DrawVictory(g, u, gc);

        // opening controls hint
        if (g.Time < 14f)
        {
            float a = MX.Sat(g.Time - 0.5f) * MX.Sat((14f - g.Time) / 2f);
            string[] lines = { "WASD  move     MOUSE  look     SHIFT  sprint     SPACE  jump     CTRL  dash (dodge attacks!)",
                               "LMB  claw combo     HOLD RMB  atomic breath     Q  tail whip     F  stomp  (in the air: ground pound)",
                               "E  special ability     R  roar     ESC  pause     Grab glowing orbs for energy and health" };
            float hy = H * 0.17f;
            Raylib.DrawRectangle((int)(W / 2f - 620 * u), (int)(hy - 14 * u), (int)(1240 * u), (int)(118 * u), new Color(0, 0, 0, (int)(150 * a)));
            for (int i = 0; i < lines.Length; i++) Ui.Txt(lines[i], W / 2f, hy + i * 32 * u, 22 * u, Ui.A(i == 1 ? Ui.Cyan : Ui.Text, a), 1);
        }

        if (showFps) Ui.Txt($"{Raylib.GetFPS()} FPS  |  draws {Renderer.DrawCalls}  particles {Effects.Count}  debris {Debris.Count}", W / 2f, 6 * u, 16 * u, Ui.Dim, 1);
    }

    static void DrawVictory(GameSession g, float u, Color gc)
    {
        if (!g.Victory || g.VictoryT > 9f) return;
        int W = Ui.W, H = Ui.H;
        float a = MX.Sat(g.VictoryT * 0.8f) * MX.Sat(9 - g.VictoryT);
        Raylib.DrawRectangle(0, (int)(H * 0.38f), W, (int)(H * 0.22f), new Color(0, 0, 0, (int)(170 * a)));
        Ui.GlowTxt("LAST TITAN STANDING", W / 2f, H * 0.4f, 110 * u, Ui.A(Color.White, a), Ui.A(gc, a), 1);
        Ui.Txt(g.FinalWon ? "THE PRIMAL COLOSSUS HAS FALLEN  -  YOU RULE THEM ALL" : "ALL RIVAL TITANS DEFEATED  -  THE CITY IS YOURS", W / 2f, H * 0.53f, 26 * u, Ui.A(Ui.Gold, a), 1);
    }

    static bool OnScreen(Vector2 v) => v.X > 0 && v.Y > 0 && v.X < Ui.W && v.Y < Ui.H;

    static void DrawRadar(GameSession g, float u)
    {
        float size = 220 * u, x0 = Ui.W - size - 40 * u, y0 = Ui.H - size - 40 * u;
        var c = new Vector2(x0 + size / 2, y0 + size / 2);
        float range = 900f, k = size / 2 / range;
        Raylib.DrawCircleV(c, size / 2 + 4 * u, new Color(0, 0, 0, 170));
        Raylib.DrawRing(c, size / 2, size / 2 + 2 * u, 0, 360, 64, Ui.Line);
        var p = g.Player;
        float cy = CameraRig.Yaw;
        Vector2 Map(Vector3 w)
        {
            var d = w - p.Pos;
            // rotate so the camera direction points up
            float fx = Vector3.Dot(d, MX.Right(cy)), fz = Vector3.Dot(d, MX.Fwd(cy));
            return new Vector2(c.X - fx * k, c.Y - fz * k);
        }
        bool In(Vector2 v) => Vector2.Distance(v, c) < size / 2 - 3 * u;
        // city bounds
        var corners = new[] { new Vector3(-714, 0, -714), new Vector3(714, 0, -714), new Vector3(714, 0, 714), new Vector3(-714, 0, 714) };
        for (int i = 0; i < 4; i++)
        {
            var a = Map(corners[i]); var b = Map(corners[(i + 1) % 4]);
            for (int s = 0; s < 20; s++)
            {
                var pa = Vector2.Lerp(a, b, s / 20f); var pb = Vector2.Lerp(a, b, (s + 1) / 20f);
                if (In(pa) && In(pb)) Raylib.DrawLineEx(pa, pb, 1.5f * u, new Color(64, 172, 255, 80));
            }
        }
        foreach (var b in World.Buildings)
        {
            if (b.Gone || b.Collapsing || b.H < 60) continue;
            var m = Map(b.Pos);
            if (In(m)) Raylib.DrawRectangleV(m - new Vector2(1.5f * u), new Vector2(3 * u), new Color(120, 140, 160, 120));
        }
        foreach (var un in g.Units)
        {
            if (un.Dead) continue;
            var m = Map(un.Pos);
            if (In(m)) Raylib.DrawCircleV(m, (un is Tank ? 2.5f : 3.5f) * u, un is Jet ? Ui.Gold : new Color(255, 150, 60, 255));
        }
        foreach (var e in g.Enemies)
        {
            if (!e.Alive) continue;
            var m = Map(e.Pos);
            if (!In(m)) m = c + Vector2.Normalize(m - c) * (size / 2 - 6 * u);
            Raylib.DrawCircleV(m, 7 * u, Ui.Danger);
            Raylib.DrawRing(m, 8 * u, 10 * u, 0, 360, 24, Ui.A(Ui.Danger, 0.5f + 0.5f * MathF.Sin(g.Time * 6)));
        }
        // player arrow (camera-relative)
        float rel = p.Yaw - cy;
        var fwd = new Vector2(-MathF.Sin(rel), -MathF.Cos(rel));
        var side = new Vector2(-fwd.Y, fwd.X);
        Raylib.DrawTriangle(c + fwd * 10 * u, c - fwd * 6 * u - side * 6 * u, c - fwd * 6 * u + side * 6 * u, Color.White);
        Raylib.DrawTriangle(c + fwd * 10 * u, c - fwd * 6 * u + side * 6 * u, c - fwd * 6 * u - side * 6 * u, Color.White);
    }

    static void DrawBossIntro(GameSession g)
    {
        float u = Ui.U;
        var b = g.Boss;
        if (b == null) return;
        var bc = ToC(b.Def.Crystal);
        float a = MX.Sat(b.T / 1.2f);
        Ui.Txt("WARNING", Ui.W / 2f, Ui.H * 0.16f, 30 * u, Ui.A(Ui.Danger, a * (0.6f + 0.4f * MathF.Sin(g.Time * 8))), 1, true);
        Ui.GlowTxt(b.Def.Name, Ui.W / 2f, Ui.H * 0.68f, 120 * u, Ui.A(Color.White, a), Ui.A(bc, a), 1);
        Ui.Txt(b.Def.Title, Ui.W / 2f, Ui.H * 0.68f + 128 * u, 30 * u, Ui.A(bc, a), 1);
        if (b.State != EnemyTitan.St.Emerge) Ui.Txt("SPACE  skip", Ui.W - 40 * u, Ui.H - 60 * u, 18 * u, Ui.A(Ui.Dim, a), 2);
    }

    public static Color ToC(Vector3 c) => new((byte)(MX.Sat(c.X) * 255), (byte)(MX.Sat(c.Y) * 255), (byte)(MX.Sat(c.Z) * 255), (byte)255);
}
