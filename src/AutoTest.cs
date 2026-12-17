using System.Numerics;
using Raylib_cs;

namespace LastTitan;

/// <summary>Scripted play-through used to verify the build: drives menus and gameplay, captures screenshots and logs performance.</summary>
public class AutoTest
{
    readonly string dir;
    float t;
    int idx;
    readonly List<(float at, string name, Action act)> steps = new();
    readonly List<float> frameTimes = new();
    long scoreAtBoss;
    long vertSum; int vertN;

    public AutoTest(string dir, bool bosses = false, bool preview = false, bool final = false)
    {
        this.dir = dir;
        if (bosses) { BossScript(); return; }
        if (preview) { PreviewScript(); return; }
        if (final) { FinalScript(); return; }
        Directory.CreateDirectory(dir);
        foreach (var f in Directory.GetFiles(dir, "*.png")) File.Delete(f);
        if (File.Exists(Path.Combine(dir, "log.txt"))) File.Delete(Path.Combine(dir, "log.txt"));

        Shot(2.5f, "01_main_menu");
        At(3f, "select", () => App.TestGo(Screen.Select));
        Shot(4f, "02_select");
        At(5f, "evolution", () => App.TestGo(Screen.Evolution));
        Shot(6f, "03_evolution");
        At(7f, "settings", () => { App.TestGo(Screen.Settings); App.TestSettingsTab(1); });
        Shot(8f, "04_settings");
        At(9f, "play", () => { App.TestGo(Screen.Main); App.TestGo(Screen.Playing); GameInput.Scripted = true; });
        Shot(11f, "05_game_start");
        At(11.2f, "walk", () => { GameInput.ScriptSet(Act.Forward, true); GameInput.ScriptLook = new Vector2(3, 0); });
        Shot(14f, "06_walking");
        At(14.1f, "breakdown", () => Renderer.DumpBreakdown = true);
        At(15f, "stopwalk", () => { GameInput.ScriptSet(Act.Forward, false); GameInput.ScriptLook = Vector2.Zero; });
        for (int i = 0; i < 3; i++)
        {
            float at = 15.1f + i * 0.5f;
            At(at, "claw", () => GameInput.ScriptSet(Act.Attack, true));
            At(at + 0.1f, "claw-up", () => GameInput.ScriptSet(Act.Attack, false));
        }
        Shot(16.4f, "07_claw");
        Tap(17.5f, Act.Tail);
        Shot(17.9f, "08_tail");
        Tap(19.5f, Act.Stomp);
        Shot(20.05f, "09_stomp");
        At(21f, "breath", () => GameInput.ScriptSet(Act.Breath, true));
        Shot(22.8f, "10_breath");
        Shot(25f, "11_breath_sweep");
        At(23f, "sweep", () => GameInput.ScriptLook = new Vector2(-6, 0));
        At(26f, "breath-off", () => { GameInput.ScriptSet(Act.Breath, false); GameInput.ScriptLook = Vector2.Zero; });
        Tap(27f, Act.Jump);
        Shot(27.4f, "12_jump");
        Tap(27.5f, Act.Stomp);
        Shot(27.85f, "12b_pound");
        Tap(28.4f, Act.Dash);
        Shot(28.6f, "12c_dash");
        At(28.9f, "orbs", () => { var g = App.Game; g.SpawnOrbs(g.Player.Center + g.Player.Fwd * 120, 6, false); g.ShowBanner("RAMPAGE!", "25 COMBO   +3,000", Ui.Gold); g.Contract = Contract.Make(2, 0); });
        Shot(29.2f, "12d_banner");
        Tap(29f, Act.Special);
        Shot(29.45f, "13_special");
        At(31f, "summon", () => { var g = App.Game; scoreAtBoss = g.Score; g.Score += 20000; Log.Write($"Score before boss {scoreAtBoss}"); });
        Shot(33.5f, "14_boss_intro");
        At(38.5f, "face boss", () => FaceBoss());
        Shot(39f, "15_boss_arrives");
        At(39.1f, "approach", () => { GameInput.ScriptSet(Act.Forward, true); GameInput.ScriptSet(Act.Sprint, true); });
        At(40f, "face", () => FaceBoss());
        At(41f, "face", () => FaceBoss());
        At(42f, "face", () => FaceBoss());
        Shot(42.5f, "16_sprint");
        At(43f, "stop", () => { GameInput.ScriptSet(Act.Forward, false); GameInput.ScriptSet(Act.Sprint, false); FaceBoss(); });
        At(43.5f, "breath boss", () => { FaceBoss(); App.Game.Player.Energy = App.Game.Player.St.MaxEnergy; GameInput.ScriptSet(Act.Breath, true); });
        At(45f, "face", () => FaceBoss());
        Shot(46f, "17_breath_boss");
        At(47.5f, "breath-off", () => GameInput.ScriptSet(Act.Breath, false));
        for (int i = 0; i < 4; i++)
        {
            float at = 48f + i * 0.6f;
            At(at, "claw", () => { FaceBoss(); GameInput.ScriptSet(Act.Attack, true); });
            At(at + 0.1f, "claw-up", () => GameInput.ScriptSet(Act.Attack, false));
        }
        Shot(50.5f, "18_combat_hud");
        At(51f, "pause", () => { GameInput.ScriptSet(Act.Pause, true); });
        At(51.1f, "pause-up", () => GameInput.ScriptSet(Act.Pause, false));
        Shot(51.8f, "19_pause");
        At(52.5f, "resume", () => App.TestGo(Screen.Playing));
        At(53f, "die", () => { var p = App.Game.Player; p.TakeDamage(p.Hp + 10, Vector3.UnitX, 0, App.Game); });
        Shot(55f, "20_dying");
        Shot(58.8f, "21_game_over");
        At(60f, "menu", () => { GameInput.Scripted = false; App.TestBackToMenu(); });
        Shot(61.5f, "22_menu_after");
        At(62f, "quit", () => { Report(); App.TestQuit(); });
    }

    void FinalScript()
    {
        Directory.CreateDirectory(dir);
        foreach (var f in Directory.GetFiles(dir, "*.png")) File.Delete(f);
        At(1f, "final", () => { App.TestStartFinal(); GameInput.Scripted = true; });
        Shot(6f, "f01_magorr_intro");
        At(11f, "face", () => FaceBoss());
        Shot(12f, "f02_magorr");
        At(12.5f, "breath", () => { FaceBoss(); App.Game.Player.Energy = 999; GameInput.ScriptSet(Act.Breath, true); });
        Shot(15f, "f03_breath_magorr");
        At(16f, "breath off", () => GameInput.ScriptSet(Act.Breath, false));
        At(17f, "log", () => LogState("final fight"));
        Shot(22f, "f04_magorr_attack");
        At(23f, "phase2", () => { var b = App.Game.Boss; b?.TakeDamage(b.Def.Hp * 0.55f, Vector3.Zero, App.Game); });
        Shot(23.6f, "f04b_phase2_roar");
        At(25f, "log", () => LogState("phase2"));
        At(25.2f, "dash", () => { GameInput.ScriptSet(Act.Back, true); GameInput.ScriptSet(Act.Dash, true); });
        At(25.4f, "dash-up", () => { GameInput.ScriptSet(Act.Back, false); GameInput.ScriptSet(Act.Dash, false); });
        Shot(28f, "f04c_enraged");
        Shot(31f, "f04d_enraged2");
        At(34f, "log", () => LogState("enraged fight"));
        At(34.5f, "kill", () => HitBoss(1.2f));
        Shot(41f, "f05_final_victory");
        At(42f, "log", () => LogState("final won"));
        At(43f, "quit", () => { GameInput.Scripted = false; App.TestBackToMenu(); Report(); App.TestQuit(); });
    }

    void PreviewScript()
    {
        Directory.CreateDirectory(dir);
        foreach (var f in Directory.GetFiles(dir, "*.png")) File.Delete(f);
        At(0.5f, "select", () => App.TestGo(Screen.Select));
        float t0 = 1.5f;
        foreach (var id in new[] { "kaizer", "thornback", "voltrex" })
        {
            string tid = id;
            At(t0, "pick " + tid, () => App.TestPreview(tid, 0, -MathF.PI * 0.5f));
            Shot(t0 + 1.2f, $"p_{tid}_front");
            At(t0 + 1.4f, "side", () => App.TestPreview(tid, -1, -MathF.PI * 0.5f + 1.3f));
            Shot(t0 + 2.4f, $"p_{tid}_side");
            At(t0 + 2.6f, "back", () => App.TestPreview(tid, -1, MathF.PI * 0.5f - 0.5f));
            Shot(t0 + 3.6f, $"p_{tid}_back");
            t0 += 4f;
        }
        foreach (var en in new[] { "SKARRGOTH", "ZHARAK", "SERRAKH", "KRONAXIS", "MAGORR" })
        {
            string n = en;
            At(t0, "enemy " + n, () => App.TestPreviewEnemy(n, -MathF.PI * 0.5f));
            Shot(t0 + 1.5f, $"e_{n}_front");
            At(t0 + 1.7f, "side", () => App.TestPreviewEnemy(n, -MathF.PI * 0.5f + 1.4f));
            Shot(t0 + 2.9f, $"e_{n}_side");
            t0 += 3.2f;
        }
        At(t0, "quit", () => App.TestQuit());
    }

    void BossScript()
    {
        Directory.CreateDirectory(dir);
        foreach (var f in Directory.GetFiles(dir, "*.png")) File.Delete(f);
        At(1f, "play", () => { App.TestGo(Screen.Playing); GameInput.Scripted = true; });
        At(2f, "heat", () => { App.Game.Score = 140000; App.Game.Player.Hp = 1e6f; });
        // let the military escalate (heat 5), then fight it
        At(12f, "face units", () => FaceUnit());
        At(13f, "face units", () => FaceUnit());
        At(13.8f, "face units", () => FaceUnit());
        Shot(14f, "b01_military");
        At(14.5f, "breath", () => { FaceUnit(); GameInput.ScriptSet(Act.Breath, true); App.Game.Player.Energy = 999; });
        At(15.5f, "track", () => FaceUnit());
        At(16.5f, "track", () => FaceUnit());
        Shot(17f, "b02_breath_military");
        At(19f, "breath off", () => GameInput.ScriptSet(Act.Breath, false));
        At(20f, "log", () => LogState("after military"));
        // boss 1 should have spawned from the score
        At(21f, "face", () => FaceBoss());
        Shot(22f, "b03_boss1");
        At(24f, "hit boss1", () => HitBoss(1.2f));
        Shot(24.6f, "b04_boss1_death");
        At(29f, "log", () => LogState("after boss1"));
        At(30f, "summon2", () => { App.Game.Score += 60000; });
        Shot(35.5f, "b05b_zharak");
        At(36f, "kill zharak", () => HitBoss(1.2f));
        At(41.5f, "summon3", () => { App.Game.Score += 60000; });
        Shot(45.0f, "b05_boss2_intro");
        At(49.5f, "face", () => FaceBoss());
        At(50.0f, "breath", () => { FaceBoss(); App.Game.Player.Energy = 999; GameInput.ScriptSet(Act.Breath, true); });
        Shot(52.0f, "b06_boss2_fight");
        At(53.0f, "breath off", () => GameInput.ScriptSet(Act.Breath, false));
        At(53.5f, "log", () => LogState("boss2 after breath"));
        Shot(57.0f, "b07_boss2_attack");
        At(58.0f, "kill2", () => HitBoss(1.5f));
        Shot(62.5f, "b08_victory");
        At(65.0f, "log", () => LogState("victory"));
        At(66.0f, "menu", () => { GameInput.Scripted = false; App.TestBackToMenu(); });
        At(67.0f, "quit", () => { Report(); App.TestQuit(); });
    }

    static void FaceUnit()
    {
        var g = App.Game; if (g == null) return;
        var u = g.Units.Where(x => !x.Dead && x is not Tank).OrderBy(x => Vector3.Distance(x.Pos, g.Player.Pos)).FirstOrDefault()
             ?? g.Units.FirstOrDefault(x => !x.Dead);
        if (u == null) return;
        var d = u.Pos - (g.Player.Pos + Vector3.UnitY * g.Player.Height * 0.8f);
        CameraRig.Yaw = MX.YawOf(MX.Flat(d));
        CameraRig.Pitch = MX.Clamp(-MathF.Atan2(d.Y, MX.Flat(d).Length()) + 0.1f, -0.3f, 0.6f);
        Log.Write($"AUTOTEST facing {u.GetType().Name} at {Vector3.Distance(u.Pos, g.Player.Pos):0} m");
    }

    static void HitBoss(float frac)
    {
        var g = App.Game; var b = g?.Boss; if (b == null) { Log.Write("AUTOTEST no boss to hit"); return; }
        g.PlayerAttack(b.BodyCenter, 10, b.Def.Hp * frac / 1.1f, DmgSrc.Pulse, Vector3.Zero, 0);
    }

    static void LogState(string tag)
    {
        var g = App.Game; if (g == null) return;
        var b = g.Boss;
        Log.Write($"STATE {tag}: score={g.Score} phase={g.Phase} heat={g.Heat} units={g.Units.Count} bossesKilled={g.BossesKilled} victory={g.Victory} boss={(b == null ? "none" : $"{b.Def.Name} hp={b.Hp:0}/{b.Def.Hp:0} state={b.State}")} playerHp={g.Player.Hp:0} contracts={g.ContractsDone} contract={(g.Contract == null ? "-" : $"{g.Contract.Name} {g.Contract.Progress}/{g.Contract.Target}")} orbs={g.Orbs.Count} dodges={g.Player.PerfectDodges} enraged={(b != null && b.Enraged)}");
    }

    static void FaceBoss()
    {
        var g = App.Game; if (g == null) return;
        var b = g.Boss; if (b == null) return;
        CameraRig.Yaw = MX.YawOf(MX.Flat(b.BodyCenter - g.Player.Pos));
        CameraRig.Pitch = 0.12f;
    }

    void At(float at, string name, Action a) => steps.Add((at, name, a));
    void Shot(float at, string name) => steps.Add((at, "shot " + name, () => App.RequestShot(Path.Combine(dir, name + ".png"))));
    void Tap(float at, Act a) { At(at, "tap " + a, () => GameInput.ScriptSet(a, true)); At(at + 0.1f, "untap " + a, () => GameInput.ScriptSet(a, false)); }

    float gcTimer;
    public void Tick(float dt)
    {
        t += dt;
        // stress: force full compacting collections so any native code still holding managed memory fails loudly
        gcTimer += dt;
        if (gcTimer > 1.5f)
        {
            gcTimer = 0;
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
        }
        if (App.CurrentScreen == Screen.Playing) { frameTimes.Add(Raylib.GetFrameTime()); vertSum += Renderer.VertsLastFrame; vertN++; }
        steps.Sort((a, b) => a.at.CompareTo(b.at));
        while (idx < steps.Count && steps[idx].at <= t)
        {
            var s = steps[idx++];
            try { s.act(); }
            catch (Exception e) { Log.Write($"AUTOTEST step '{s.name}' failed: {e}"); }
        }
        if (t > 90) { Log.Write("AUTOTEST timeout"); Report(); App.TestQuit(); }
    }

    void Report()
    {
        if (frameTimes.Count == 0) return;
        var ft = frameTimes.Skip(10).OrderBy(x => x).ToList();
        if (ft.Count == 0) return;
        float avg = ft.Average();
        float p95 = ft[(int)(ft.Count * 0.95f)];
        Log.Write($"PERF frames={ft.Count} avgFps={1 / avg:0.0} p95FrameMs={p95 * 1000:0.0} worstMs={ft[^1] * 1000:0.0}");
        if (vertN > 0) Log.Write($"GEOMETRY avg {vertSum / vertN / 1000}k vertices per frame");
        if (App.ProfN > 0) { double f = 1000.0 / System.Diagnostics.Stopwatch.Frequency / App.ProfN; Log.Write($"FRAME ms: update {App.Prof[0] * f:0.0}  scene {App.Prof[1] * f:0.0}  post+hud {App.Prof[2] * f:0.0}  present {App.Prof[3] * f:0.0}"); }
        Log.Write($"WORLD buildings={World.Buildings.Count} standing={World.BuildingsStanding} props={World.Props.Count}");
    }
}
