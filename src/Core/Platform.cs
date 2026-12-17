using System.Diagnostics;
using System.Runtime.InteropServices;
using Raylib_cs;

namespace LastTitan;

public enum GfxMode { Full, Safe, Software, None }

/// <summary>Makes start-up work on any Windows PC: probes the graphics driver in a throw-away child process
/// (so a driver crash cannot take the game down), falls back to safer window settings and then to the bundled
/// Mesa software renderer, and picks a sensible quality preset for the detected GPU.</summary>
public static class Platform
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool SetDllDirectoryW(string path);
    [DllImport("opengl32.dll")]
    static extern IntPtr glGetString(uint name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    public static string ExeDir => AppContext.BaseDirectory;
    public static string SoftwareDir => Path.Combine(ExeDir, "software");
    public static bool SoftwareAvailable => File.Exists(Path.Combine(SoftwareDir, "opengl32.dll")) && File.Exists(Path.Combine(SoftwareDir, "libgallium_wgl.dll"));
    static string DataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LastTitanStanding");
    static string DecisionFile => Path.Combine(DataDir, "graphics.txt");
    static string RunningFlag => Path.Combine(DataDir, "running.flag");
    static string Version => typeof(Platform).Assembly.GetName().Version?.ToString() ?? "0";

    public static GfxMode Mode { get; private set; } = GfxMode.Full;
    public static string Renderer { get; private set; } = "";
    public static bool PreviousRunCrashed { get; private set; }
    public static bool ModeChanged { get; private set; }

    public static void Message(string text, bool error = true) => MessageBoxW(IntPtr.Zero, text, "Last Titan Standing", error ? 0x10u : 0x40u);

    public static ConfigFlags Flags(GfxMode m) => m switch
    {
        GfxMode.Full => ConfigFlags.ResizableWindow | ConfigFlags.VSyncHint | ConfigFlags.Msaa4xHint | ConfigFlags.HighDpiWindow,
        _ => ConfigFlags.ResizableWindow | ConfigFlags.VSyncHint,
    };

    /// <summary>Routes OpenGL to the bundled Mesa llvmpipe renderer. Must run before the first raylib call.</summary>
    public static void EnableSoftwareGL()
    {
        Environment.SetEnvironmentVariable("GALLIUM_DRIVER", "llvmpipe");
        Environment.SetEnvironmentVariable("LP_NUM_THREADS", Math.Clamp(Environment.ProcessorCount, 1, 16).ToString());
        SetDllDirectoryW(SoftwareDir);
    }

    public static string GlString(uint name)
    {
        try { var p = glGetString(name); return p == IntPtr.Zero ? "" : Marshal.PtrToStringAnsi(p) ?? ""; }
        catch { return ""; }
    }

    // ------------------------------------------------------------------ probe (child process)
    /// <summary>Runs inside the child process: opens a hidden window and checks everything the game needs.</summary>
    public static int RunProbe(string mode, string resultFile)
    {
        try
        {
            var m = Enum.Parse<GfxMode>(mode, true);
            if (m == GfxMode.Software) EnableSoftwareGL();
            // test hook: pretend the PC has no usable graphics driver
            else if (Environment.GetEnvironmentVariable("LTS_FAKE_NO_GPU") == "1") { Write(resultFile, "nowindow (simulated)"); return 2; }
            Raylib.SetTraceLogLevel(TraceLogLevel.None);
            Raylib.SetConfigFlags(Flags(m) | ConfigFlags.HiddenWindow);
            Raylib.InitWindow(320, 240, "probe");
            if (!Raylib.IsWindowReady()) { Write(resultFile, "nowindow"); return 2; }
            string renderer = $"{GlString(0x1F00)} | {GlString(0x1F01)} | {GlString(0x1F02)}";
            var ver = Rlgl.GetVersion();
            if (ver == GlVersion.OpenGl11 || ver == GlVersion.OpenGl21) { Write(resultFile, "oldgl|" + renderer); return 3; }
            var sh = Raylib.LoadShaderFromMemory(Shaders.WorldVS, Shaders.WorldFS);
            bool shaderOk = sh.Id != 0 && sh.Id != Rlgl.GetShaderIdDefault();
            if (!shaderOk) { Write(resultFile, "shader|" + renderer); return 4; }
            // draw a few frames so a driver that crashes on first use fails here, not in the game
            var rt = Raylib.LoadRenderTexture(64, 64);
            for (int i = 0; i < 3; i++)
            {
                Raylib.BeginTextureMode(rt); Raylib.ClearBackground(Color.Black);
                Raylib.BeginShaderMode(sh); Raylib.DrawRectangle(0, 0, 32, 32, Color.White); Raylib.EndShaderMode();
                Raylib.EndTextureMode();
                Raylib.BeginDrawing(); Raylib.ClearBackground(Color.Black); Raylib.EndDrawing();
            }
            Write(resultFile, "ok|" + renderer);
            Raylib.CloseWindow();
            return 0;
        }
        catch (Exception e) { Write(resultFile, "exception|" + e.Message); return 5; }
    }

    static void Write(string f, string s) { try { File.WriteAllText(f, s); } catch { } }

    static (bool ok, string info) Probe(GfxMode m)
    {
        string result = Path.Combine(Path.GetTempPath(), $"ltsprobe_{Environment.ProcessId}_{m}.txt");
        try
        {
            File.Delete(result);
            var psi = new ProcessStartInfo(Environment.ProcessPath!, $"--probe {m} \"{result}\"") { UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(psi);
            if (p == null) return (false, "could not start probe");
            if (!p.WaitForExit(m == GfxMode.Software ? 60000 : 25000)) { try { p.Kill(); } catch { } return (false, "probe timed out"); }
            string info = File.Exists(result) ? File.ReadAllText(result) : $"probe crashed (exit {p.ExitCode})";
            return (p.ExitCode == 0 && info.StartsWith("ok"), info);
        }
        catch (Exception e) { return (false, "probe error: " + e.Message); }
        finally { try { File.Delete(result); } catch { } }
    }

    // ------------------------------------------------------------------ decision (main process)
    /// <summary>Chooses how to open the window. Uses the cached result unless the game version changed,
    /// the last run crashed, or --reprobe was given.</summary>
    public static GfxMode Decide(bool forceReprobe)
    {
        Directory.CreateDirectory(DataDir);
        PreviousRunCrashed = File.Exists(RunningFlag);
        if (PreviousRunCrashed) Log.Write("Previous run did not exit cleanly; re-checking graphics");
        string previous = "";
        try { if (File.Exists(DecisionFile)) previous = File.ReadAllText(DecisionFile); } catch { }
        var parts = previous.Split('\n');
        if (!forceReprobe && !PreviousRunCrashed && parts.Length >= 3 && parts[0] == Version && Enum.TryParse<GfxMode>(parts[1], out var cached) && cached != GfxMode.None)
        {
            Mode = cached; Renderer = parts[2];
            if (Mode == GfxMode.Software && !SoftwareAvailable) Mode = GfxMode.Safe;
            return Mode;
        }

        var order = new List<GfxMode> { GfxMode.Full, GfxMode.Safe };
        // after a crash in full mode, start with the safer settings
        if (PreviousRunCrashed && parts.Length >= 2 && parts[1] == "Full") order.Reverse();
        if (SoftwareAvailable) order.Add(GfxMode.Software);
        Mode = GfxMode.None;
        foreach (var m in order)
        {
            var sw = Stopwatch.StartNew();
            var (ok, info) = Probe(m);
            Log.Write($"Graphics probe {m}: {(ok ? "OK" : "FAILED")} in {sw.ElapsedMilliseconds} ms -> {info}");
            if (ok) { Mode = m; Renderer = info.Length > 3 ? info[3..] : ""; break; }
        }
        string oldMode = parts.Length >= 2 ? parts[1] : "";
        ModeChanged = oldMode != Mode.ToString();
        try { File.WriteAllText(DecisionFile, $"{Version}\n{Mode}\n{Renderer}"); } catch { }
        return Mode;
    }

    public static void MarkRunning() { try { File.WriteAllText(RunningFlag, DateTime.Now.ToString("o")); } catch { } }
    public static void MarkCleanExit() { try { File.Delete(RunningFlag); } catch { } }

    /// <summary>Quality preset that suits the detected GPU (0 potato .. 4 ultra).</summary>
    public static int SuggestPreset(string renderer, GfxMode mode)
    {
        if (mode == GfxMode.Software) return 0;
        string r = renderer.ToLowerInvariant();
        if (r.Contains("llvmpipe") || r.Contains("softpipe") || r.Contains("gdi generic") || r.Contains("basic render") || r.Contains("microsoft")) return 0;
        if (r.Contains("intel"))
        {
            if (r.Contains("arc")) return 3;
            if (r.Contains("iris")) return 2;
            return 1;                                        // HD / UHD graphics
        }
        if (r.Contains("amd") || r.Contains("ati") || r.Contains("radeon"))
        {
            if (r.Contains("rx ") || r.Contains("rx7") || r.Contains("rx6") || r.Contains("rx5") || r.Contains("pro w")) return 3;
            if (r.Contains("vega") || r.Contains("radeon(tm) graphics") || r.Contains("radeon graphics") || r.Contains("r5") || r.Contains("r7")) return 1;
            return 2;
        }
        if (r.Contains("nvidia") || r.Contains("geforce") || r.Contains("quadro"))
        {
            if (r.Contains("mx") || r.Contains(" gt ") || r.Contains("gt 7") || r.Contains("gt 10") || r.Contains("gtx 6") || r.Contains("gtx 7") || r.Contains("gtx 9")) return 2;
            return 3;
        }
        return 2;
    }

    public static string NoGraphicsText =>
        "Last Titan Standing konnte keine Grafik starten.\n\n" +
        "• Bitte den Grafikkartentreiber aktualisieren (NVIDIA, AMD oder Intel, nicht nur über Windows Update).\n" +
        (SoftwareAvailable ? "" : "• Der Ordner \"software\" fehlt neben der .exe. Bitte das ganze ZIP entpacken, nicht nur die .exe kopieren.\n") +
        "• Läuft der PC in einer virtuellen Maschine oder über Remotedesktop, bitte direkt am PC starten.\n\n" +
        "The game could not start its graphics. Please update your graphics driver and extract the whole ZIP.\n\n" +
        $"Details: {Path.Combine(DataDir, "log.txt")}";
}
