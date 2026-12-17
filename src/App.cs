using System.Numerics;
using Raylib_cs;

namespace LastTitan;

public enum Screen { Main, Select, Evolution, Settings, Controls, Playing, Paused, GameOver }

public static class App
{
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    static SaveData save;
    static Screen screen = Screen.Main, settingsBack = Screen.Main, controlsBack = Screen.Main;
    static GameSession menu, game;
    static string selTitan;
    static float t, screenT;
    static int lastEp;
    static bool quit;
    static AutoTest auto;

    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Length >= 3 && args[0] == "--probe") Environment.Exit(Platform.RunProbe(args[1], args[2]));
        try { Run(args); }
        catch (Exception e)
        {
            Log.Write("FATAL: " + e);
            try { if (Raylib.IsWindowReady()) Raylib.CloseWindow(); } catch { }
            if (auto == null) MessageBoxW(IntPtr.Zero, "Last Titan Standing ist auf einen Fehler gestoßen und muss beendet werden.\nBeim nächsten Start wird die Grafik automatisch neu geprüft.\n\n" + e.Message + "\n\nDetails: %LOCALAPPDATA%\\LastTitanStanding\\log.txt", "Last Titan Standing", 0x10);
            Environment.Exit(1);
        }
    }

    static void Run(string[] args)
    {
        bool autotest = args.Contains("--autotest");
        if (autotest)
        {
            int i = Array.IndexOf(args, "--autotest");
            string dir = i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[i + 1] : Path.Combine(AppContext.BaseDirectory, "autotest");
            auto = new AutoTest(dir, args.Contains("--bosses"), args.Contains("--preview"), args.Contains("--final"));
            Log.PathOverride = Path.Combine(dir, "log.txt");
        }
        save = SaveData.Load();
        if (auto != null)
        {
            save = new SaveData(); save.EvolutionPoints = 200;
            int ti = Array.IndexOf(args, "--titan"), fi = Array.IndexOf(args, "--form");
            if (ti >= 0 && ti + 1 < args.Length) { save.SelectedTitan = args[ti + 1]; save.TitansUnlocked.Add(args[ti + 1]); }
            if (fi >= 0 && fi + 1 < args.Length && int.TryParse(args[fi + 1], out int fv)) { save.FormUnlocked[save.SelectedTitan] = fv; save.SelectedForm[save.SelectedTitan] = fv; }
            if (args.Contains("--abilities")) { save.Upgrades["pulse"] = 1; save.Upgrades["rage"] = 1; }
            if (args.Contains("--noshadow")) save.Settings.Shadows = 0;
            if (args.Contains("--final")) { save.Upgrades["growth"] = 10; save.FormUnlocked["kaizer"] = 3; save.SelectedForm["kaizer"] = 3; }
            int pi = Array.IndexOf(args, "--preset");
            if (pi >= 0 && pi + 1 < args.Length && int.TryParse(args[pi + 1], out int pv)) save.Settings.ApplyPreset(pv);
        }
        Log.Write($"Start v{typeof(App).Assembly.GetName().Version} on {Environment.OSVersion}, {Environment.ProcessorCount} threads, {Environment.Is64BitOperatingSystem}");
        GfxMode mode = args.Contains("--software") ? GfxMode.Software : args.Contains("--safe") ? GfxMode.Safe : Platform.Decide(args.Contains("--reprobe"));
        Log.Write($"Graphics mode {mode}: {Platform.Renderer}");
        if (mode == GfxMode.None) { Platform.Message(Platform.NoGraphicsText); return; }
        if (mode == GfxMode.Software) Platform.EnableSoftwareGL();
        Raylib.SetTraceLogLevel(TraceLogLevel.Warning);
        Raylib.SetConfigFlags(Platform.Flags(mode));
        // keep the window inside the screen on small or scaled displays
        Raylib.InitWindow(1600, 900, "Last Titan Standing");
        if (!Raylib.IsWindowReady()) { Log.Write("InitWindow failed after a successful probe"); Platform.MarkCleanExit(); Platform.Message(Platform.NoGraphicsText); return; }
        int mon = Raylib.GetCurrentMonitor();
        int mw = Raylib.GetMonitorWidth(mon), mh = Raylib.GetMonitorHeight(mon);
        if (mw > 0 && mh > 0 && (mw < 1700 || mh < 1000))
        {
            int ww = Math.Max(960, (int)(mw * 0.85f)), wh = Math.Max(540, (int)(mh * 0.85f));
            Raylib.SetWindowSize(ww, wh);
            Raylib.SetWindowPosition((mw - ww) / 2, (mh - wh) / 2);
        }
        Raylib.SetWindowMinSize(960, 540);
        Platform.MarkRunning();
        string glInfo = $"{Platform.GlString(0x1F00)} | {Platform.GlString(0x1F01)} | {Platform.GlString(0x1F02)}";
        Log.Write("OpenGL: " + glInfo);
        // first start, new graphics mode, or a crash last time: pick settings that suit this PC
        if (auto == null && (!save.Settings.AutoConfigured || Platform.ModeChanged || Platform.PreviousRunCrashed))
        {
            int suggested = Platform.SuggestPreset(glInfo, mode);
            if (Platform.PreviousRunCrashed && save.Settings.AutoConfigured) suggested = Math.Min(suggested, Math.Max(0, save.Settings.Preset - 1));
            save.Settings.ApplyPreset(suggested);
            save.Settings.AutoConfigured = true;
            save.Save();
            Log.Write($"Auto graphics preset: {Settings.PresetNames[suggested]}");
        }
        Raylib.SetExitKey(KeyboardKey.Null);
        SetIcon();
        try { Raylib.InitAudioDevice(); } catch (Exception e) { Log.Write("Audio init failed: " + e.Message); }

        Ui.Init();
        DrawLoading("AWAKENING THE TITAN...");
        Renderer.Init();
        TitanShapes.LowDetail = save.Settings.Preset == 0 || mode == GfxMode.Software;
        var prebake = Task.Run(() =>
        {
            TitanShapes.BakeProps(false);
            Meshes.Prebake();
            foreach (var td in Progression.Titans) TitanShapes.Prebake(td);
            foreach (var ed in EnemyTitan.All) QuadSpec.Prebake(ed);
        });
        var loadClock = System.Diagnostics.Stopwatch.StartNew();
        while (!prebake.IsCompleted)
        {
            if (Raylib.WindowShouldClose()) { Platform.MarkCleanExit(); Environment.Exit(0); }
            int pct = Math.Min(99, TitanShapes.BakedCount * 100 / TitanShapes.TotalBakes);
            DrawLoading($"SCULPTING TITANS  {pct}%", loadClock.Elapsed.TotalSeconds > 4 ? "First start only - models are built once and then saved." : null, pct / 100f);
        }
        prebake.GetAwaiter().GetResult();
        DrawLoading("PREPARING...");
        TitanShapes.BakeProps();
        Meshes.Init();
        foreach (var td in Progression.Titans) TitanShapes.Get(td);
        foreach (var ed in EnemyTitan.All) QuadSpec.Get(ed);
        DrawLoading("GENERATING THE CITY...");
        Sfx.Init();
        ApplySettings();
        selTitan = save.TitansUnlocked.Contains(save.SelectedTitan) ? save.SelectedTitan : "kaizer";
        menu = new GameSession(save, selTitan, save.FormSel(selTitan), attract: true);
        Sfx.SetMusic(Sfx.Track.Menu);
        Log.Write("Started");

        while (!quit)
        {
            if (Raylib.WindowShouldClose()) { if (screen is Screen.Playing or Screen.Paused) game?.Bank(); break; }
            float dt = MathF.Min(Raylib.GetFrameTime(), 1f / 20f);
            Adaptive.Enabled = save.Settings.AdaptivePerformance || Platform.Mode == GfxMode.Software;
            Adaptive.Update(Raylib.GetFrameTime(), save.Settings.FpsCap > 0 ? save.Settings.FpsCap : Math.Clamp(Raylib.GetMonitorRefreshRate(Raylib.GetCurrentMonitor()), 60, 240));
            t += dt; screenT += dt;
            auto?.Tick(dt);
            if (Raylib.IsKeyPressed(KeyboardKey.F11)) { save.Settings.Fullscreen = !save.Settings.Fullscreen; Raylib.ToggleBorderlessWindowed(); save.Save(); }
            Sfx.Update(dt);
            Ui.BeginFrame();
            if (Raylib.IsKeyPressed(KeyboardKey.F12)) RequestShot(null);
            Frame(dt);
            Ui.EndFrame();
            GameInput.EndFrame();
        }
        save.Save();
        Platform.MarkCleanExit();
        if (Raylib.IsAudioDeviceReady()) Raylib.CloseAudioDevice();
        Raylib.CloseWindow();
    }

    static void SetIcon()
    {
        try
        {
            using var s = typeof(App).Assembly.GetManifestResourceStream("LastTitan.icon.png");
            if (s == null) return;
            using var ms = new MemoryStream(); s.CopyTo(ms);
            var img = Raylib.LoadImageFromMemory(".png", ms.ToArray());
            Raylib.SetWindowIcon(img);
            Raylib.UnloadImage(img);
        }
        catch (Exception e) { Log.Write("Icon: " + e.Message); }
    }

    static void DrawLoading(string msg, string sub = null, float progress = -1)
    {
        Raylib.BeginDrawing();
        Raylib.ClearBackground(Ui.Bg);
        float u = Ui.U;
        Ui.GlowTxt("LAST TITAN STANDING", Ui.W / 2f, Ui.H * 0.4f, 90 * u, Color.White, Ui.Accent, 1);
        Ui.Txt(msg, Ui.W / 2f, Ui.H * 0.4f + 110 * u, 24 * u, Ui.Dim, 1);
        if (progress >= 0)
        {
            float bw = 520 * u;
            Ui.Bar(Ui.W / 2f - bw / 2, Ui.H * 0.4f + 150 * u, bw, 8 * u, progress, Ui.Accent);
        }
        if (sub != null) Ui.Txt(sub, Ui.W / 2f, Ui.H * 0.4f + 175 * u, 18 * u, Ui.Dim, 1);
        if (Platform.Mode == GfxMode.Software) Ui.Txt("Software graphics mode (no compatible graphics driver found)", Ui.W / 2f, Ui.H - 40 * u, 18 * u, Ui.Gold, 1);
        Raylib.EndDrawing();
    }

    public static void ApplySettings()
    {
        var s = save.Settings;
        Raylib.SetMasterVolume(s.MasterVolume);
        Sfx.SfxVol = s.SfxVolume; Sfx.MusicVol = s.MusicVolume;
        Renderer.BloomOn = s.Bloom;
        Effects.Quality = s.Quality;
        Renderer.ShadowQuality = s.Shadows;
        Renderer.RenderScale = MX.Clamp(s.RenderScale, 0.4f, 1.5f);
        Renderer.SSAOOn = s.SSAO;
        Renderer.GodRaysOn = s.GodRays;
        Renderer.DrawDist = MX.Clamp(s.DrawDistance, 0.3f, 1.5f);
        bool ultra = s.Preset == 4 || s.RenderScale > 1.1f;
        Renderer.SSAOSamples = s.Quality == 2 ? (ultra ? 16 : 12) : 8;
        Renderer.ShadowTaps = s.Shadows switch { 1 => 4, 2 => 8, _ => ultra ? 16 : 12 };
        Renderer.LowQ = s.Preset == 0 || Platform.Mode == GfxMode.Software;
        if (Platform.Mode == GfxMode.Software)
        {
            // CPU-only rendering: keep the image small and the city close
            Renderer.RenderScale = MathF.Min(Renderer.RenderScale, 0.42f);
            Renderer.DrawDist = MathF.Min(Renderer.DrawDist, 0.32f);
            Renderer.ShadowQuality = 0; Renderer.SSAOOn = false; Renderer.GodRaysOn = false;
        }
        Renderer.MaxLights = Renderer.LowQ ? 4 : s.Quality switch { 0 => 8, 1 => 16, _ => 24 };
        Effects.MaxActive = Renderer.LowQ ? 1400 : 6000;
        Renderer.FogDen = Renderer.LowQ ? 0.0007f : 0.00042f;
        int refresh = Math.Clamp(Raylib.GetMonitorRefreshRate(Raylib.GetCurrentMonitor()), 60, 240);
        Raylib.SetTargetFPS(s.FpsCap > 0 ? s.FpsCap : refresh);
        bool isFs = Raylib.IsWindowState(ConfigFlags.BorderlessWindowMode);
        if (s.Fullscreen != isFs) Raylib.ToggleBorderlessWindowed();
    }

    static void Go(Screen s)
    {
        screen = s; screenT = 0;
        bool cursor = s != Screen.Playing;
        if (cursor) Raylib.EnableCursor(); else Raylib.DisableCursor();
    }

    static void StartGame() => StartGame(false);
    static bool lastFinal;

    static void StartGame(bool final)
    {
        DrawLoading("THE CITY SLEEPS...");
        save.SelectedTitan = selTitan; save.Save();
        lastFinal = final;
        game = new GameSession(save, selTitan, save.FormSel(selTitan), attract: false, final: final);
        Sfx.StopAll();
        Sfx.SetMusic(Sfx.Track.Battle);
        Sfx.Play(Snd.Roar, 1f, 1f);
        CameraRig.Shake(0.6f);
        Go(Screen.Playing);
        Log.Write($"Run started: {selTitan} form {save.FormSel(selTitan)}");
    }

    static void BackToMenu()
    {
        if (game != null) { lastEp = game.Bank(); }
        game = null;
        Sfx.StopAll();
        DrawLoading("RETURNING TO THE SHORE...");
        menu = new GameSession(save, selTitan, save.FormSel(selTitan), attract: true);
        Sfx.SetMusic(Sfx.Track.Menu);
        Go(Screen.Main);
    }

    static void RebuildMenuTitan()
    {
        var st = Progression.Compute(save, selTitan, save.FormSel(selTitan));
        var old = menu.Player;
        menu.Player = new PlayerTitan(st, old.Pos) { Yaw = old.Yaw };
        Renderer.VeinCol = st.Glow;
    }

    // ------------------------------------------------------------------ frame
    static void Frame(float dt)
    {
        switch (screen)
        {
            case Screen.Playing:
                if ((GameInput.Pressed(Act.Pause) || (!Raylib.IsWindowFocused() && !GameInput.Scripted)) && screenT > 0.1f) { Go(Screen.Paused); Sfx.Loop(Snd.BreathLoop, 0, false); Sfx.Loop(Snd.BreathLoop, 1, false); for (int i = 0; i < 4; i++) Sfx.Loop(Snd.Heli, i, false); break; }
                if (CameraRig.InCinematic && (Raylib.IsKeyPressed(KeyboardKey.Space) || Raylib.IsKeyPressed(KeyboardKey.Enter)) && game.Boss?.State != EnemyTitan.St.Emerge) CameraRig.EndCinematic();
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                game.Update(dt, save.Settings);
                long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
                RenderWorld(game);
                long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
                Raylib.BeginDrawing();
                Renderer.PostProcessToScreen(t);
                Hud.Draw(game, dt, save.Settings.ShowFps);
                long t3 = System.Diagnostics.Stopwatch.GetTimestamp();
                EndDraw();
                long t4 = System.Diagnostics.Stopwatch.GetTimestamp();
                Prof[0] += t1 - t0; Prof[1] += t2 - t1; Prof[2] += t3 - t2; Prof[3] += t4 - t3; ProfN++;
                if (game.Over) { lastEp = game.Bank(); Sfx.StopAll(); Go(Screen.GameOver); }
                break;

            case Screen.Paused:
                RenderWorld(game);
                Raylib.BeginDrawing();
                Renderer.PostProcessToScreen(t);
                Pause();
                EndDraw();
                break;

            case Screen.GameOver:
                game.Update(dt * 0.3f, save.Settings);
                RenderWorld(game);
                Raylib.BeginDrawing();
                Renderer.PostProcessToScreen(t);
                GameOver();
                EndDraw();
                break;

            default:
                MenuWorld(dt);
                Raylib.BeginDrawing();
                Renderer.PostProcessToScreen(t);
                switch (screen)
                {
                    case Screen.Main: MainMenu(); break;
                    case Screen.Select: Select(); break;
                    case Screen.Evolution: Evolution(); break;
                    case Screen.Settings: SettingsScreen(); break;
                    case Screen.Controls: Controls(); break;
                }
                EndDraw();
                break;
        }
    }

    public static readonly long[] Prof = new long[4];
    public static int ProfN;
    static void RenderWorld(GameSession g) => g.Render();

    static void MenuWorld(float dt)
    {
        menu.Update(dt, save.Settings);
        var p = menu.Player;
        float h = previewH > 0 ? previewH : p.Height;
        // frame the titan on the right side of the screen, slowly drifting
        float drift = previewCam ? 0 : MathF.Sin(t * 0.09f) * 0.35f;
        float baseYaw = previewCam ? -MathF.PI * 0.5f : p.Yaw;
        var f = MX.Fwd(baseYaw + drift);
        var r = MX.Right(baseYaw + drift);
        float dist = screen == Screen.Main ? 2.4f : 2.0f;
        var target = p.Pos + Vector3.UnitY * h * 0.55f + r * h * 0.62f;
        float side = previewCam ? 0.55f : 1.15f;
        CameraRig.SetStatic(p.Pos + f * h * dist - r * h * side + Vector3.UnitY * h * (0.42f + 0.05f * MathF.Sin(t * 0.13f)), target, 48);
        Renderer.Letterbox = 0; Renderer.Damage = 0; Renderer.Aberration = 0;
        menu.Render();
    }

    // ------------------------------------------------------------------ screens
    static void MainMenu()
    {
        float u = Ui.U;
        Ui.Vignette(1);
        float x = 110 * u, y = Ui.H * 0.18f;
        Ui.GlowTxt("LAST TITAN", x, y, 150 * u, Color.White, Ui.Accent);
        Ui.GlowTxt("STANDING", x + 6 * u, y + 140 * u, 92 * u, Ui.Cyan, Ui.Accent);
        Ui.Txt("A KAIJU DESTRUCTION GAME", x + 10 * u, y + 250 * u, 22 * u, Ui.Dim);
        float my = y + 310 * u, step = 66 * u, fs = 52 * u;
        if (Ui.MenuItem("play", x, my, "PLAY", fs)) { Go(Screen.Select); }
        bool finalOk = Progression.FinalUnlocked(save);
        if (Ui.MenuItem("final", x, my + step, "FINAL BATTLE", fs, finalOk)) StartGame(true);
        float fw = Ui.Measure("FINAL BATTLE", fs, true).X;
        Ui.Txt(finalOk ? (save.FinalBeaten ? "MAGORR DEFEATED - fight again" : "MAGORR AWAITS") : $"LOCKED - unlock everything ({Progression.UnlockProgress(save) * 100:0}%)",
            x + fw + 30 * u, my + step + fs * 0.32f, 20 * u, finalOk ? Ui.Gold : Ui.Dim);
        if (Ui.MenuItem("evo", x, my + step * 2, "EVOLUTION", fs)) Go(Screen.Evolution);
        if (Ui.MenuItem("set", x, my + step * 3, "SETTINGS", fs)) { settingsBack = Screen.Main; Go(Screen.Settings); }
        if (Ui.MenuItem("ctl", x, my + step * 4, "CONTROLS", fs)) { controlsBack = Screen.Main; Go(Screen.Controls); }
        if (Ui.MenuItem("quit", x, my + step * 5, "QUIT", fs)) quit = true;

        float by = Ui.H - 70 * u;
        Ui.Txt($"EVOLUTION POINTS  {save.EvolutionPoints}", x, by, 24 * u, Ui.Gold);
        Ui.Txt($"BEST  {save.BestScore:N0}     CAREER  {save.CareerScore:N0}     TITANS SLAIN  {save.TitansDefeated}", x, by + 32 * u, 20 * u, Ui.Dim);
        if (lastEp > 0 && screenT < 8) Ui.Txt($"+{lastEp} EP earned last run", x, by - 34 * u, 22 * u, Ui.A(Ui.Cyan, MX.Sat(8 - screenT)));
        Ui.Txt("v1.6.2", Ui.W - 20 * u, Ui.H - 34 * u, 18 * u, Ui.Dim, 2);
        string[] tips =
        {
            "TIP: Dash (CTRL) through an attack at the last moment for a PERFECT DODGE and a burst of slow motion.",
            "TIP: Press F while in the air to ground pound everything below you.",
            "TIP: Hit a titan while it winds up an attack to COUNTER and stagger it.",
            "TIP: Contracts pay bonus points and extra Evolution Points. Watch the top left.",
            "TIP: Fuel depots at the harbor explode in chain reactions.",
            "TIP: Toppled skyscrapers drop glowing orbs: blue for energy, green for health.",
            "TIP: Combos of 25, 50, 100 and more pay huge bonuses. Keep wrecking!",
        };
        string tip = tips[(int)(Raylib.GetTime() / 7) % tips.Length];
        float ta = MathF.Min(1, MathF.Min((float)(Raylib.GetTime() % 7), 7 - (float)(Raylib.GetTime() % 7)) * 2);
        Ui.Txt(tip, Ui.W / 2f, Ui.H - 40 * u, 19 * u, Ui.A(Ui.Text, ta * 0.85f), 1);
    }

    static void Header(string title, string sub)
    {
        float u = Ui.U;
        Raylib.DrawRectangleGradientV(0, 0, Ui.W, (int)(150 * u), new Color(0, 0, 0, 220), new Color(0, 0, 0, 0));
        Ui.GlowTxt(title, 80 * u, 40 * u, 64 * u, Color.White, Ui.Accent);
        Ui.Txt(sub, 84 * u, 110 * u, 22 * u, Ui.Dim);
        Ui.Txt($"EP  {save.EvolutionPoints}", Ui.W - 80 * u, 56 * u, 36 * u, Ui.Gold, 2, true);
    }

    static bool BackPressed() => Raylib.IsKeyPressed(KeyboardKey.Escape) || Raylib.IsMouseButtonPressed(MouseButton.Right);

    static void Select()
    {
        float u = Ui.U;
        Ui.Vignette(0.9f);
        Header("CHOOSE YOUR TITAN", "Select a titan and its evolution form, then begin the rampage.");
        float x = 80 * u, y = 190 * u, cw = 560 * u, ch = 130 * u;
        foreach (var d in Progression.Titans)
        {
            bool unlocked = save.TitansUnlocked.Contains(d.Id);
            bool sel = d.Id == selTitan;
            var r = new Rectangle(x, y, cw, ch);
            bool hov = Ui.Hover(r);
            Ui.PanelBox(r, sel ? Ui.PanelHi : hov ? new Color(18, 26, 40, 235) : Ui.Panel);
            if (sel) { Raylib.DrawRectangleLinesEx(r, 2, Ui.Accent); Raylib.DrawRectangleRec(new Rectangle(r.X, r.Y, 6 * u, r.Height), Hud.ToC(d.Glow)); }
            Raylib.DrawCircleV(new Vector2(x + 52 * u, y + ch / 2), 28 * u, unlocked ? Hud.ToC(d.Glow) : new Color(50, 50, 60, 255));
            Raylib.DrawCircleV(new Vector2(x + 52 * u, y + ch / 2), 18 * u, new Color(0, 0, 0, 200));
            Ui.Txt(d.Name, x + 100 * u, y + 16 * u, 40 * u, unlocked ? Color.White : Ui.Dim, 0, true);
            Ui.Txt(d.Title, x + 100 * u, y + 62 * u, 20 * u, unlocked ? Ui.Cyan : Ui.Dim);
            if (!unlocked)
            {
                bool can = Progression.CanUnlockTitan(save, d);
                Ui.Txt("LOCKED - " + d.UnlockText, x + 100 * u, y + 92 * u, 18 * u, can ? Ui.Gold : Ui.Danger);
                if (can && Ui.Button("unlock" + d.Id, new Rectangle(x + cw - 160 * u, y + ch - 52 * u, 140 * u, 40 * u), $"UNLOCK {d.UnlockCost}"))
                {
                    save.EvolutionPoints -= d.UnlockCost; save.TitansUnlocked.Add(d.Id); save.Save();
                    Sfx.Play(Snd.Evolve, 1f); selTitan = d.Id; RebuildMenuTitan();
                }
            }
            if (hov && Raylib.IsMouseButtonPressed(MouseButton.Left) && !Ui.MouseConsumed && unlocked && !sel)
            {
                Ui.MouseConsumed = true;
                selTitan = d.Id; Sfx.Play(Snd.UiClick, 0.7f); RebuildMenuTitan();
            }
            y += ch + 16 * u;
        }

        // stats panel
        var def = Progression.Titan(selTitan);
        int form = save.FormSel(selTitan), maxForm = save.FormMax(selTitan);
        var st = Progression.Compute(save, selTitan, form);
        float px = 80 * u, py = y + 10 * u, pw = cw;
        Ui.PanelBox(new Rectangle(px, py, pw, 330 * u));
        Ui.Txt(def.Description, px + 20 * u, py + 16 * u, 19 * u, Ui.Text);
        // form selector
        float fy = py + 64 * u;
        if (Ui.Button("fprev", new Rectangle(px + 20 * u, fy, 48 * u, 48 * u), "<", form > 0)) { save.SelectedForm[selTitan] = form - 1; save.Save(); RebuildMenuTitan(); }
        Ui.Txt(Progression.Forms[form].Name, px + pw / 2, fy + 4 * u, 38 * u, Hud.ToC(st.Glow), 1, true);
        if (Ui.Button("fnext", new Rectangle(px + pw - 68 * u, fy, 48 * u, 48 * u), ">", form < maxForm)) { save.SelectedForm[selTitan] = form + 1; save.Save(); RebuildMenuTitan(); }
        Ui.Txt($"FORM {form + 1} / 4   ({maxForm + 1} unlocked)", px + pw / 2, fy + 54 * u, 17 * u, Ui.Dim, 1);
        float sy = fy + 90 * u;
        void Stat(string n, float v, float max, string txt)
        {
            Ui.Txt(n, px + 20 * u, sy - 2 * u, 19 * u, Ui.Dim);
            Ui.Bar(px + 170 * u, sy, pw - 300 * u, 12 * u, v / max, Ui.Accent);
            Ui.Txt(txt, px + pw - 20 * u, sy - 3 * u, 19 * u, Color.White, 2);
            sy += 32 * u;
        }
        Stat("HEALTH", st.MaxHp, 3200, $"{st.MaxHp:0}");
        Stat("SPEED", st.Speed, 32, $"{st.Speed:0.0}");
        Stat("MELEE", st.MeleeDmg, 3.5f, $"x{st.MeleeDmg:0.00}");
        Stat("BREATH", st.BreathDmg, 3.5f, $"x{st.BreathDmg:0.00}");
        Stat("ENERGY", st.MaxEnergy, 320, $"{st.MaxEnergy:0}");

        bool ok = save.TitansUnlocked.Contains(selTitan);
        if (Ui.Button("start", new Rectangle(Ui.W - 480 * u, Ui.H - 140 * u, 400 * u, 80 * u), "BEGIN RAMPAGE", ok, true, 38 * u)) StartGame();
        if (Ui.Button("back", new Rectangle(Ui.W - 700 * u, Ui.H - 130 * u, 190 * u, 60 * u), "BACK") || BackPressed()) Go(Screen.Main);
        if (Ui.Button("toevo", new Rectangle(Ui.W - 700 * u, Ui.H - 210 * u, 190 * u, 60 * u), "EVOLVE")) Go(Screen.Evolution);
    }

    static void Evolution()
    {
        float u = Ui.U;
        Ui.Vignette(1);
        Header("EVOLUTION", "Spend Evolution Points earned from destruction. 1 EP per 2,500 points, +8 per titan slain.");
        // titan tabs
        float x = 80 * u, y = 170 * u;
        foreach (var d in Progression.Titans)
        {
            bool unlocked = save.TitansUnlocked.Contains(d.Id);
            if (Ui.Button("evt" + d.Id, new Rectangle(x, y, 200 * u, 50 * u), d.Name, unlocked, d.Id == selTitan)) { selTitan = d.Id; RebuildMenuTitan(); }
            x += 214 * u;
        }

        // form track
        y += 76 * u; x = 80 * u;
        Ui.Txt("EVOLUTION FORMS", x, y, 28 * u, Ui.Cyan, 0, true);
        y += 44 * u;
        int maxForm = save.FormMax(selTitan);
        for (int i = 0; i < Progression.Forms.Length; i++)
        {
            var f = Progression.Forms[i];
            var r = new Rectangle(x + i * 236 * u, y, 220 * u, 170 * u);
            bool have = i <= maxForm, next = i == maxForm + 1;
            Ui.PanelBox(r, have ? Ui.PanelHi : Ui.Panel);
            if (have) Raylib.DrawRectangleLinesEx(r, 2, Ui.Accent);
            Ui.Txt($"STAGE {i + 1}", r.X + 14 * u, r.Y + 10 * u, 16 * u, Ui.Dim);
            Ui.Txt(f.Name, r.X + 14 * u, r.Y + 30 * u, 28 * u, have ? Color.White : Ui.Dim, 0, true);
            DrawWrapped(f.Desc, r.X + 14 * u, r.Y + 68 * u, r.Width - 28 * u, 16 * u, Ui.Text);
            if (have) Ui.Txt("UNLOCKED", r.X + 14 * u, r.Y + r.Height - 32 * u, 18 * u, Ui.Accent);
            else if (next)
            {
                bool can = save.EvolutionPoints >= f.Cost && save.TitansUnlocked.Contains(selTitan);
                if (Ui.Button("form" + i, new Rectangle(r.X + 12 * u, r.Y + r.Height - 48 * u, r.Width - 24 * u, 38 * u), $"EVOLVE  {f.Cost} EP", can))
                {
                    save.EvolutionPoints -= f.Cost; save.FormUnlocked[selTitan] = i; save.SelectedForm[selTitan] = i; save.Save();
                    Sfx.Play(Snd.Evolve, 1f); Sfx.Play(Snd.Roar, 0.8f, 0.9f); RebuildMenuTitan();
                }
            }
            else Ui.Txt($"{f.Cost} EP", r.X + 14 * u, r.Y + r.Height - 32 * u, 18 * u, Ui.Dim);
            if (i < 3) Raylib.DrawLineEx(new Vector2(r.X + r.Width, r.Y + r.Height / 2), new Vector2(r.X + r.Width + 16 * u, r.Y + r.Height / 2), 3, have ? Ui.Accent : Ui.Line);
        }

        // upgrades (shared by all titans)
        y += 200 * u;
        Ui.Txt("MUTATIONS  (all titans)", x, y, 28 * u, Ui.Cyan, 0, true);
        y += 44 * u;
        float cw = 300 * u, ch = 112 * u;
        for (int i = 0; i < Progression.Upgrades.Length; i++)
        {
            var up = Progression.Upgrades[i];
            int col = i % 3, row = i / 3;
            var r = new Rectangle(x + col * (cw + 14 * u), y + row * (ch + 12 * u), cw, ch);
            int lvl = save.Up(up.Id);
            bool maxed = lvl >= up.MaxLevel;
            Ui.PanelBox(r);
            Ui.Txt(up.Name, r.X + 14 * u, r.Y + 10 * u, 22 * u, Color.White, 0, true);
            Ui.Txt(up.Desc, r.X + 14 * u, r.Y + 42 * u, 16 * u, Ui.Dim);
            for (int k = 0; k < up.MaxLevel; k++)
                Ui.Diamond(new Vector2(r.X + 22 * u + k * 22 * u, r.Y + ch - 26 * u), 7 * u, k < lvl ? Ui.Accent : Ui.Line, k < lvl);
            if (maxed) Ui.Txt("MAX", r.X + r.Width - 14 * u, r.Y + ch - 38 * u, 20 * u, Ui.Accent, 2);
            else
            {
                int cost = up.Cost(lvl);
                if (Ui.Button("up" + up.Id, new Rectangle(r.X + r.Width - 124 * u, r.Y + ch - 50 * u, 110 * u, 38 * u), $"{cost} EP", save.EvolutionPoints >= cost))
                {
                    save.EvolutionPoints -= cost; save.Upgrades[up.Id] = lvl + 1; save.Save();
                    Sfx.Play(Snd.Evolve, 0.8f, 1.2f); RebuildMenuTitan();
                }
            }
        }
        if (Ui.Button("eback", new Rectangle(Ui.W - 300 * u, Ui.H - 120 * u, 220 * u, 64 * u), "BACK") || BackPressed()) Go(Screen.Main);
        if (Ui.Button("eplay", new Rectangle(Ui.W - 300 * u, Ui.H - 200 * u, 220 * u, 64 * u), "PLAY", true, true)) Go(Screen.Select);
    }

    static void DrawWrapped(string s, float x, float y, float w, float size, Color c)
    {
        var words = s.Split(' ');
        string line = "";
        foreach (var wd in words)
        {
            var test = line.Length == 0 ? wd : line + " " + wd;
            if (Ui.Measure(test, size).X > w && line.Length > 0) { Ui.Txt(line, x, y, size, c); y += size * 1.25f; line = wd; }
            else line = test;
        }
        if (line.Length > 0) Ui.Txt(line, x, y, size, c);
    }

    static int settingsTab;
    public static void TestSettingsTab(int t) => settingsTab = t;

    static void SettingsScreen()
    {
        float u = Ui.U;
        if (settingsBack == Screen.Paused) Raylib.DrawRectangle(0, 0, Ui.W, Ui.H, new Color(0, 0, 0, 170));
        else Ui.Vignette(1);
        Header("SETTINGS", "Changes apply immediately and are saved.");
        var s = save.Settings;
        float x = 80 * u, y = 160 * u, w = 860 * u, h = 50 * u;
        if (Ui.Button("tab0", new Rectangle(x - 20 * u, y, 200 * u, 46 * u), "GENERAL", true, settingsTab == 0)) settingsTab = 0;
        if (Ui.Button("tab1", new Rectangle(x + 194 * u, y, 200 * u, 46 * u), "GRAPHICS", true, settingsTab == 1)) settingsTab = 1;
        y += 70 * u;
        float v; bool b;
        if (settingsTab == 0)
        {
            Ui.PanelBox(new Rectangle(x - 20 * u, y - 16 * u, w + 40 * u, h * 9 + 30 * u));
            v = s.MouseSensitivity; if (Ui.Slider("sens", new Rectangle(x, y, w, h), ref v, 0.2f, 3f, "Mouse sensitivity", "{0:0.00}")) s.MouseSensitivity = v; y += h;
            b = s.InvertY; if (Ui.Toggle("inv", new Rectangle(x, y, w, h), ref b, "Invert mouse Y")) s.InvertY = b; y += h;
            v = s.Fov; if (Ui.Slider("fov", new Rectangle(x, y, w, h), ref v, 50, 90, "Field of view", "{0:0}")) s.Fov = MathF.Round(v); y += h;
            v = s.CameraShake; if (Ui.Slider("shake", new Rectangle(x, y, w, h), ref v, 0, 1.5f, "Camera shake", "{0:0.00}")) s.CameraShake = v; y += h;
            v = s.MasterVolume; if (Ui.Slider("mvol", new Rectangle(x, y, w, h), ref v, 0, 1, "Master volume", "{0:P0}")) { s.MasterVolume = v; ApplySettings(); } y += h;
            v = s.MusicVolume; if (Ui.Slider("muvol", new Rectangle(x, y, w, h), ref v, 0, 1, "Music volume", "{0:P0}")) { s.MusicVolume = v; ApplySettings(); } y += h;
            v = s.SfxVolume; if (Ui.Slider("svol", new Rectangle(x, y, w, h), ref v, 0, 1, "Effects volume", "{0:P0}")) { s.SfxVolume = v; ApplySettings(); } y += h;
            b = s.Fullscreen; if (Ui.Toggle("fs", new Rectangle(x, y, w, h), ref b, "Fullscreen (F11)")) { s.Fullscreen = b; ApplySettings(); } y += h;
            b = s.ShowFps; if (Ui.Toggle("fps", new Rectangle(x, y, w, h), ref b, "Show FPS")) s.ShowFps = b; y += h;
        }
        else
        {
            Ui.PanelBox(new Rectangle(x - 20 * u, y - 16 * u, w + 40 * u, h * 12 + 50 * u));
            // presets
            Ui.Txt("Quality preset", x, y + h / 2 - 14 * u, 26 * u, Ui.Text);
            for (int i = 0; i < 5; i++)
                if (Ui.Button("pre" + i, new Rectangle(x + 230 * u + i * 128 * u, y + 5 * u, 122 * u, h - 10 * u), SaveData_PresetName(i), true, s.Preset == i, 19 * u))
                { s.ApplyPreset(i); ApplySettings(); }
            y += h;
            Ui.Txt(s.Preset < 0 ? "Custom settings" : s.Preset == 0 ? "For very old laptops and basic integrated graphics." : s.Preset == 1 ? "For older or low-power PCs." : s.Preset == 2 ? "Balanced for mid-range PCs." : s.Preset == 3 ? "Full detail for gaming PCs." : "Supersampled, maximum shadow and occlusion quality for high-end PCs.",
                x + 230 * u, y - 4 * u, 18 * u, Ui.Dim);
            y += 26 * u;
            void Custom() { s.Preset = -1; ApplySettings(); }
            v = s.RenderScale; if (Ui.Slider("rscale", new Rectangle(x, y, w, h), ref v, 0.5f, 1.5f, "Render resolution", "{0:P0}")) { s.RenderScale = MathF.Round(v * 20) / 20; Custom(); } y += h;
            Ui.Txt("Shadows", x, y + h / 2 - 14 * u, 26 * u, Ui.Text);
            string[] sq = { "OFF", "LOW", "MEDIUM", "HIGH" };
            for (int i = 0; i < 4; i++)
                if (Ui.Button("sh" + i, new Rectangle(x + w - (4 - i) * 128 * u, y + 5 * u, 122 * u, h - 10 * u), sq[i], true, s.Shadows == i, 19 * u)) { s.Shadows = i; Custom(); }
            y += h;
            b = s.AdaptivePerformance; if (Ui.Toggle("adapt", new Rectangle(x, y, w, h), ref b, "Adaptive performance (keeps FPS at your monitor rate)")) { s.AdaptivePerformance = b; } y += h;
            b = s.SSAO; if (Ui.Toggle("ssao", new Rectangle(x, y, w, h), ref b, "Ambient occlusion")) { s.SSAO = b; Custom(); } y += h;
            b = s.GodRays; if (Ui.Toggle("rays", new Rectangle(x, y, w, h), ref b, "Volumetric sun shafts")) { s.GodRays = b; Custom(); } y += h;
            b = s.Bloom; if (Ui.Toggle("bloom", new Rectangle(x, y, w, h), ref b, "Bloom glow")) { s.Bloom = b; Custom(); } y += h;
            Ui.Txt("Effects detail", x, y + h / 2 - 14 * u, 26 * u, Ui.Text);
            string[] q = { "LOW", "MEDIUM", "HIGH" };
            for (int i = 0; i < 3; i++)
                if (Ui.Button("q" + i, new Rectangle(x + w - (3 - i) * 128 * u, y + 5 * u, 122 * u, h - 10 * u), q[i], true, s.Quality == i, 19 * u)) { s.Quality = i; Custom(); }
            y += h;
            v = s.DrawDistance; if (Ui.Slider("dd", new Rectangle(x, y, w, h), ref v, 0.4f, 1.5f, "Draw distance", "{0:P0}")) { s.DrawDistance = MathF.Round(v * 20) / 20; Custom(); } y += h;
            Ui.Txt("Frame rate limit", x, y + h / 2 - 14 * u, 26 * u, Ui.Text);
            int[] caps = { 30, 60, 120, 0 };
            for (int i = 0; i < 4; i++)
                if (Ui.Button("cap" + i, new Rectangle(x + w - (4 - i) * 128 * u, y + 5 * u, 122 * u, h - 10 * u), caps[i] == 0 ? "MAX" : caps[i].ToString(), true, s.FpsCap == caps[i], 19 * u)) { s.FpsCap = caps[i]; ApplySettings(); }
            y += h;
            Ui.Txt($"Current: {Raylib.GetFPS()} FPS   resolution {Renderer.EffScale:P0}   distance {Renderer.EffDist:P0}", x, y + 6 * u, 20 * u, Ui.Cyan);
        }
        if (Ui.Button("reset", new Rectangle(Ui.W - 300 * u, Ui.H - 200 * u, 220 * u, 64 * u), "DEFAULTS")) { save.Settings = new Settings(); ApplySettings(); }
        if (Ui.Button("sback", new Rectangle(Ui.W - 300 * u, Ui.H - 120 * u, 220 * u, 64 * u), "BACK") || (BackPressed() && screenT > 0.1f))
        {
            save.Save();
            Go(settingsBack);
        }
    }

    static string SaveData_PresetName(int i) => Settings.PresetNames[i];

    static void Controls()
    {
        float u = Ui.U;
        if (controlsBack == Screen.Paused) Raylib.DrawRectangle(0, 0, Ui.W, Ui.H, new Color(0, 0, 0, 170));
        else Ui.Vignette(1);
        Header("CONTROLS", "Keyboard and mouse.");
        (string k, string a)[] rows =
        {
            ("W A S D", "Move"), ("MOUSE", "Camera"), ("SHIFT", "Sprint (uses stamina)"), ("SPACE", "Jump - heavy landing shockwave"),
            ("LEFT CLICK", "Claw combo: swipe, swipe, smash"), ("RIGHT CLICK (HOLD)", "Charge and fire atomic breath, aim with the camera"),
            ("Q", "Tail whip - hits everything around you"), ("F", "Ground stomp - shockwave (in the air: ground pound)"), ("CTRL / C / MOUSE 4", "Dash - dodge through attacks for a perfect dodge"), ("E", "Use special ability"),
            ("TAB / MOUSE WHEEL", "Switch special ability"), ("R", "Roar - restores energy, makes the military falter"),
            ("ESC / P", "Pause"), ("F11", "Toggle fullscreen"), ("F12", "Screenshot to Pictures"),
        };
        float x = 80 * u, y = 190 * u;
        Ui.PanelBox(new Rectangle(x - 20 * u, y - 16 * u, 980 * u, rows.Length * 46 * u + 30 * u));
        foreach (var (k, a) in rows)
        {
            Ui.Txt(k, x, y, 24 * u, Ui.Cyan, 0, true);
            Ui.Txt(a, x + 330 * u, y + 2 * u, 22 * u, Ui.Text);
            y += 46 * u;
        }
        Ui.Txt("Destroying things builds a combo. Keep wrecking within 4 seconds to raise the multiplier.", x, y + 20 * u, 20 * u, Ui.Dim);
        Ui.Txt("Bosses: hit them during a wind-up to counter. Red rings on the ground mark where they will land.", x, y + 48 * u, 20 * u, Ui.Dim);
        if (Ui.Button("cback", new Rectangle(Ui.W - 300 * u, Ui.H - 120 * u, 220 * u, 64 * u), "BACK") || (BackPressed() && screenT > 0.1f)) Go(controlsBack);
    }

    static void Pause()
    {
        float u = Ui.U;
        Raylib.DrawRectangle(0, 0, Ui.W, Ui.H, new Color(0, 0, 0, 160));
        Ui.GlowTxt("PAUSED", Ui.W / 2f, Ui.H * 0.2f, 100 * u, Color.White, Ui.Accent, 1);
        Ui.Txt($"SCORE {game.Score:N0}    -    EP IF YOU QUIT NOW: {game.EpNow}", Ui.W / 2f, Ui.H * 0.2f + 110 * u, 24 * u, Ui.Gold, 1);
        Ui.Txt($"TIME {TimeSpan.FromSeconds(game.Time):m\\:ss}    BEST COMBO {game.MaxCombo}    CONTRACTS {game.ContractsDone}    TITANS SLAIN {game.BossesKilled}", Ui.W / 2f, Ui.H * 0.2f + 146 * u, 20 * u, Ui.Text, 1);
        float bw = 420 * u, bh = 66 * u, x = Ui.W / 2f - bw / 2, y = Ui.H * 0.42f;
        if (Ui.Button("resume", new Rectangle(x, y, bw, bh), "RESUME") || (GameInput.Pressed(Act.Pause) && screenT > 0.1f)) { Go(Screen.Playing); return; }
        if (Ui.Button("psettings", new Rectangle(x, y + bh + 14 * u, bw, bh), "SETTINGS")) { settingsBack = Screen.Paused; screen = Screen.Settings; screenT = 0; }
        if (Ui.Button("pcontrols", new Rectangle(x, y + (bh + 14 * u) * 2, bw, bh), "CONTROLS")) { controlsBack = Screen.Paused; screen = Screen.Controls; screenT = 0; }
        if (Ui.Button("pquit", new Rectangle(x, y + (bh + 14 * u) * 3, bw, bh), "END RUN AND KEEP EP")) BackToMenu();
    }

    static void GameOver()
    {
        float u = Ui.U;
        Raylib.DrawRectangle(0, 0, Ui.W, Ui.H, new Color(0, 0, 0, (int)(170 * MX.Sat(screenT))));
        bool won = game.Victory;
        float pw = 760 * u;
        Ui.PanelBox(new Rectangle(Ui.W / 2f - pw / 2, Ui.H * 0.3f - 20 * u, pw, 500 * u), new Color(6, 9, 14, 225));
        if (game.NewBest) Ui.Txt("NEW PERSONAL BEST!", Ui.W / 2f, Ui.H * 0.3f - 60 * u, 30 * u, Ui.A(Ui.Gold, 0.6f + 0.4f * MathF.Sin(screenT * 6)), 1, true);
        Ui.GlowTxt(won ? "A LEGEND FALLS" : "YOUR REIGN HAS ENDED", Ui.W / 2f, Ui.H * 0.16f, 90 * u, Color.White, won ? Ui.Gold : Ui.Danger, 1);
        float y = Ui.H * 0.33f;
        (string, string)[] rows =
        {
            ("DESTRUCTION SCORE", game.Score.ToString("N0")), ("BUILDINGS DESTROYED", game.BuildingsDestroyed.ToString()),
            ("MILITARY DESTROYED", game.UnitsDestroyed.ToString()), ("TITANS SLAIN", game.BossesKilled.ToString()),
            ("BEST COMBO", game.MaxCombo.ToString()), ("CONTRACTS", game.ContractsDone.ToString()),
            ("PERFECT DODGES", game.Player.PerfectDodges.ToString()), ("TIME SURVIVED", TimeSpan.FromSeconds(game.Time).ToString(@"m\:ss")),
        };
        foreach (var (a, b) in rows)
        {
            Ui.Txt(a, Ui.W / 2f - 20 * u, y, 26 * u, Ui.Dim, 2);
            Ui.Txt(b, Ui.W / 2f + 20 * u, y - 4 * u, 32 * u, Color.White, 0, true);
            y += 46 * u;
        }
        Ui.GlowTxt($"+{lastEp} EVOLUTION POINTS", Ui.W / 2f, y + 20 * u, 48 * u, Ui.Gold, Ui.Gold, 1);
        float bw = 320 * u, bh = 64 * u;
        if (Ui.Button("retry", new Rectangle(Ui.W / 2f - bw - 10 * u, Ui.H - 160 * u, bw, bh), "RAMPAGE AGAIN", true, true)) { game = null; RebuildMenuTitan(); StartGame(lastFinal); return; }
        if (Ui.Button("gmenu", new Rectangle(Ui.W / 2f + 10 * u, Ui.H - 160 * u, bw, bh), "MAIN MENU")) BackToMenu();
    }

    // ------------------------------------------------------------------ screenshots
    static string pendingShot;
    static bool shotRequested;
    public static void RequestShot(string path) { pendingShot = path; shotRequested = true; }

    static void EndDraw()
    {
        if (shotRequested)
        {
            Rlgl.DrawRenderBatchActive();
            SaveShot(pendingShot);
            shotRequested = false; pendingShot = null;
        }
        Raylib.EndDrawing();
    }

    static void SaveShot(string path)
    {
        try
        {
            if (path == null)
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Last Titan Standing");
                Directory.CreateDirectory(dir);
                path = Path.Combine(dir, $"shot_{DateTime.Now:yyyyMMdd_HHmmss}.png");
            }
            var img = Raylib.LoadImageFromScreen();
            Raylib.ExportImage(img, path);
            Raylib.UnloadImage(img);
        }
        catch (Exception e) { Log.Write("Screenshot failed: " + e.Message); }
    }

    // hooks used by the autotest
    public static Screen CurrentScreen => screen;
    public static GameSession Game => game;
    public static void TestGo(Screen s) { if (s == Screen.Playing && game == null) StartGame(); else Go(s); }
    public static void TestQuit() => quit = true;
    public static void TestStartFinal() => StartGame(true);
    static bool previewCam;
    static float previewH;
    public static void TestPreviewEnemy(string name, float yaw)
    {
        previewCam = true;
        menu.Enemies.Clear();
        var def = EnemyTitan.All.First(e => e.Name == name);
        var p = menu.Player;
        var e = new EnemyTitan(def, p.Pos + new Vector3(0, 0, 0), yaw) { Puppet = true };
        e.Pos.Y = World.Height(e.Pos.X, e.Pos.Z);
        menu.Enemies.Add(e);
        menu.HidePlayer = true;
        previewH = 42f * def.Scale;
    }
    public static void TestPreview(string id, int form, float yaw)
    {
        previewCam = true;
        selTitan = id; if (!save.TitansUnlocked.Contains(id)) save.TitansUnlocked.Add(id);
        if (form >= 0) { save.FormUnlocked[id] = 3; save.SelectedForm[id] = form; }
        RebuildMenuTitan();
        menu.Player.Yaw = yaw;
    }
    public static void TestBackToMenu() => BackToMenu();
}
