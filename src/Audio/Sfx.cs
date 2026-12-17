using System.Numerics;
using Raylib_cs;

namespace LastTitan;

public enum Snd { Roar, EnemyRoar, Explosion, BigExplosion, BreathCharge, BreathLoop, Stomp, Punch, Crumble, TankFire, Missile, Heli, Jet, Whoosh, Hurt, UiClick, UiHover, Evolve, Pulse, Count }

/// <summary>Procedurally synthesised sound effects and music, with simple distance attenuation and panning.</summary>
public static class Sfx
{
    const int SR = 44100;
    static readonly Sound[][] pool = new Sound[(int)Snd.Count][];
    static readonly int[] next = new int[(int)Snd.Count];
    static Music menuMusic, battleMusic, bossMusic;
    static Music? current;
    static float musicFade = 1;
    public static float SfxVol = 0.9f, MusicVol = 0.55f;
    public static Vector3 Listener;
    public static Vector3 ListenerRight = Vector3.UnitX;
    static readonly Dictionary<Snd, float> lastPlay = new();
    static bool ready;

    static readonly Random rnd = new Random(1234);
    static float Nz() => (float)rnd.NextDouble() * 2 - 1;

    public static void Init()
    {
        if (!Raylib.IsAudioDeviceReady()) { Log.Write("No audio device - running without sound"); return; }
        try
        {
            Make(Snd.Roar, Roar(3.4f, 1f, false), 3);
            Make(Snd.EnemyRoar, Roar(3.0f, 1.55f, true), 2);
            Make(Snd.Explosion, Explosion(1.6f, 1f), 8);
            Make(Snd.BigExplosion, Explosion(3.5f, 0.55f), 3);
            Make(Snd.BreathCharge, BreathCharge(), 2);
            Make(Snd.BreathLoop, BreathLoop(), 3);
            Make(Snd.Stomp, Stomp(), 3);
            Make(Snd.Punch, Punch(), 6);
            Make(Snd.Crumble, Crumble(), 5);
            Make(Snd.TankFire, TankFire(), 6);
            Make(Snd.Missile, Missile(), 6);
            Make(Snd.Heli, Heli(), 4);
            Make(Snd.Jet, Jet(), 3);
            Make(Snd.Whoosh, Whoosh(), 3);
            Make(Snd.Hurt, Roar(0.9f, 1.3f, false), 3);
            Make(Snd.UiClick, Blip(1100, 0.06f, 0.5f), 3);
            Make(Snd.UiHover, Blip(700, 0.035f, 0.25f), 3);
            Make(Snd.Evolve, Evolve(), 2);
            Make(Snd.Pulse, Pulse(), 2);
            menuMusic = MakeMusic(Music(26f, 64, false));
            battleMusic = MakeMusic(Music(24f, 104, false));
            bossMusic = MakeMusic(Music(24f, 140, true));
            ready = true;
        }
        catch (Exception e) { Log.Write("Audio init failed: " + e); }
    }

    // ---------- playback ----------
    public static void Play(Snd s, float vol = 1, float pitch = 1, Vector3? at = null, float minGap = 0.03f)
    {
        if (!ready) return;
        float now = (float)Raylib.GetTime();
        if (lastPlay.TryGetValue(s, out var lp) && now - lp < minGap) return;
        lastPlay[s] = now;
        float pan = 0.5f;
        if (at.HasValue)
        {
            var d = at.Value - Listener; float dist = d.Length();
            vol *= MathF.Min(1f, 260f / (dist + 60f));
            if (vol < 0.02f) return;
            if (dist > 1) pan = 0.5f - Vector3.Dot(d / dist, ListenerRight) * 0.35f;
        }
        var arr = pool[(int)s];
        var snd = arr[next[(int)s]++ % arr.Length];
        Raylib.SetSoundVolume(snd, MX.Sat(vol * SfxVol));
        Raylib.SetSoundPitch(snd, pitch);
        Raylib.SetSoundPan(snd, pan);
        Raylib.PlaySound(snd);
    }

    /// <summary>Plays a looping sound slot: keeps it running while called every frame.</summary>
    public static void Loop(Snd s, int slot, bool on, float vol = 1, float pitch = 1)
    {
        if (!ready) return;
        var snd = pool[(int)s][slot % pool[(int)s].Length];
        if (!on) { if (Raylib.IsSoundPlaying(snd)) Raylib.StopSound(snd); return; }
        Raylib.SetSoundVolume(snd, MX.Sat(vol * SfxVol));
        Raylib.SetSoundPitch(snd, pitch);
        if (!Raylib.IsSoundPlaying(snd)) Raylib.PlaySound(snd);
    }

    public static void StopAll()
    {
        if (!ready) return;
        foreach (var arr in pool) foreach (var s in arr) Raylib.StopSound(s);
    }

    public enum Track { None, Menu, Battle, Boss }
    static Track curTrack = Track.None;
    public static void SetMusic(Track t)
    {
        if (!ready || t == curTrack) return;
        if (current.HasValue) Raylib.StopMusicStream(current.Value);
        curTrack = t;
        current = t switch { Track.Menu => menuMusic, Track.Battle => battleMusic, Track.Boss => bossMusic, _ => null };
        if (current.HasValue) { Raylib.PlayMusicStream(current.Value); musicFade = 0; }
    }

    public static void Update(float dt)
    {
        if (!ready || !current.HasValue) return;
        musicFade = MathF.Min(1, musicFade + dt * 0.5f);
        Raylib.SetMusicVolume(current.Value, MusicVol * musicFade);
        Raylib.UpdateMusicStream(current.Value);
    }

    // ---------- building ----------
    static void Make(Snd s, float[] data, int voices)
    {
        var w = Raylib.LoadWaveFromMemory(".wav", ToWav(data));
        var baseSnd = Raylib.LoadSoundFromWave(w);
        Raylib.UnloadWave(w);
        pool[(int)s] = new Sound[voices];
        pool[(int)s][0] = baseSnd;
        for (int i = 1; i < voices; i++) pool[(int)s][i] = Raylib.LoadSoundAlias(baseSnd);
    }

    // raylib streams music straight out of this buffer for as long as it plays, so it must be
    // unmanaged memory that never moves or gets freed (a managed byte[] can be relocated by the GC).
    static readonly List<IntPtr> musicBuffers = new();

    static unsafe Music MakeMusic(float[] data)
    {
        var wav = ToWav(data);
        var buf = (byte*)System.Runtime.InteropServices.NativeMemory.Alloc((nuint)wav.Length);
        fixed (byte* src = wav) Buffer.MemoryCopy(src, buf, wav.Length, wav.Length);
        musicBuffers.Add((IntPtr)buf);
        var ext = new byte[] { (byte)'.', (byte)'w', (byte)'a', (byte)'v', 0 };
        Music m;
        fixed (byte* e = ext) m = Raylib.LoadMusicStreamFromMemory((sbyte*)e, buf, wav.Length);
        m.Looping = true;
        return m;
    }

    static byte[] ToWav(float[] d)
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        int bytes = d.Length * 2;
        bw.Write("RIFF"u8.ToArray()); bw.Write(36 + bytes); bw.Write("WAVE"u8.ToArray());
        bw.Write("fmt "u8.ToArray()); bw.Write(16); bw.Write((short)1); bw.Write((short)1); bw.Write(SR); bw.Write(SR * 2); bw.Write((short)2); bw.Write((short)16);
        bw.Write("data"u8.ToArray()); bw.Write(bytes);
        float peak = 0.001f; foreach (var v in d) peak = MathF.Max(peak, MathF.Abs(v));
        float g = 0.92f / peak;
        foreach (var v in d) bw.Write((short)(MX.Clamp(v * g, -1, 1) * 32767));
        return ms.ToArray();
    }

    // ---------- DSP helpers ----------
    class LP { float z; public float Do(float x, float cutoff) { float a = 1 - MathF.Exp(-2 * MathF.PI * cutoff / SR); z += a * (x - z); return z; } }
    class BP
    {
        float low, band;
        public float Do(float x, float f, float q)
        {
            float F = 2 * MathF.Sin(MathF.PI * MathF.Min(f, SR / 6f) / SR);
            low += F * band; float high = x - low - band / q; band += F * high; return band;
        }
    }

    static float[] Reverb(float[] x, float mix, float size = 1f)
    {
        int[] delays = { (int)(1557 * size), (int)(1617 * size), (int)(1491 * size), (int)(1422 * size), (int)(1277 * size), (int)(1356 * size) };
        var outp = new float[x.Length + (int)(SR * 1.2f * size)];
        var bufs = delays.Select(d => new float[d]).ToArray();
        var idx = new int[delays.Length];
        var lps = new float[delays.Length];
        for (int i = 0; i < outp.Length; i++)
        {
            float inp = i < x.Length ? x[i] : 0;
            float sum = 0;
            for (int c = 0; c < delays.Length; c++)
            {
                float y = bufs[c][idx[c]];
                lps[c] = lps[c] * 0.3f + y * 0.7f;
                bufs[c][idx[c]] = inp + lps[c] * 0.84f;
                idx[c] = (idx[c] + 1) % delays[c];
                sum += y;
            }
            outp[i] = inp * (1 - mix) + sum / delays.Length * mix * 2.2f;
        }
        return outp;
    }

    // ---------- instruments ----------
    static float[] Roar(float dur, float pitchMul, bool screech)
    {
        int n = (int)(dur * SR);
        var o = new float[n];
        var f1 = new BP(); var f2 = new BP(); var f3 = new BP(); var lp = new LP(); var nlp = new LP();
        double ph = 0, ph2 = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SR, u = t / dur;
            float contour = MathF.Pow(MathF.Sin(MathF.PI * MathF.Min(1, u * 1.15f)), 0.6f);
            float f0 = (62 + 95 * contour - 20 * u) * pitchMul * (1 + 0.035f * MathF.Sin(t * 6.3f * 6.28f) + 0.02f * Nz());
            ph += f0 / SR; ph2 += f0 * 1.497 / SR;
            float saw = (float)(ph % 1.0) * 2 - 1;
            float saw2 = (float)(ph2 % 1.0) * 2 - 1;
            float growl = 0.6f + 0.4f * MathF.Sin(t * 2 * MathF.PI * (28 + 12 * contour));
            float src = (saw * 0.7f + saw2 * 0.3f) * growl + nlp.Do(Nz(), 2500) * 0.9f;
            float form = f1.Do(src, (420 + 520 * contour) * (screech ? 1.6f : 1f), 4f) * 1.2f
                       + f2.Do(src, (1150 + 1100 * contour) * (screech ? 1.5f : 1f), 6f) * 0.8f
                       + f3.Do(src, 2600 * (screech ? 1.4f : 1f), 8f) * 0.3f;
            float body = lp.Do(src, 600) * 0.8f;
            float env = MX.Smooth(0, 0.22f, t) * (1 - MX.Smooth(dur - 1.1f, dur, t));
            o[i] = MathF.Tanh((form + body) * 2.6f) * env;
        }
        return Reverb(o, 0.38f, 1.4f);
    }

    static float[] Explosion(float dur, float bright)
    {
        int n = (int)(dur * SR); var o = new float[n]; var lp = new LP(); var lp2 = new LP();
        double ph = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SR;
            float env = MathF.Exp(-t * 3.2f / dur * 1.6f);
            float cutoff = 200 + 4200 * bright * MathF.Exp(-t * 5f);
            float nz = lp.Do(Nz(), cutoff);
            float rumble = lp2.Do(Nz(), 120) * 3f;
            ph += (55 - 25 * MX.Sat(t * 2)) / SR;
            float boom = MathF.Sin((float)(ph * 2 * Math.PI)) * MathF.Exp(-t * 4f) * 1.4f;
            float crackle = (rnd.NextDouble() < 0.0015 * MathF.Exp(-t * 2)) ? Nz() * 3 : 0;
            o[i] = MathF.Tanh((nz * 1.8f + rumble + boom + crackle) * env * 1.5f);
        }
        return Reverb(o, 0.3f, 1.2f);
    }

    static float[] BreathCharge()
    {
        float dur = 1.3f; int n = (int)(dur * SR); var o = new float[n]; var bp = new BP();
        double ph = 0, ph2 = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SR, u = t / dur;
            ph += (180 + 700 * u * u) / SR; ph2 += 55 / SR;
            float tone = MathF.Sin((float)(ph * 6.2832)) * 0.4f;
            float hum = ((float)(ph2 % 1) * 2 - 1) * 0.35f;
            float crackle = rnd.NextDouble() < 0.004 + u * 0.02 ? Nz() * 1.5f : 0;
            float nz = bp.Do(Nz(), 1500 + 3000 * u, 3) * 0.6f;
            o[i] = MathF.Tanh((tone + hum + crackle + nz) * (0.2f + u * 1.2f));
        }
        return o;
    }

    static float[] BreathLoop()
    {
        float dur = 1f; int n = SR; var o = new float[n]; var bp = new BP(); var lp = new LP();
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SR;
            float hum = (float)(((t * 110) % 1) * 2 - 1) * 0.45f + (float)(((t * 165) % 1) * 2 - 1) * 0.25f + MathF.Sin(t * 55 * 6.2832f) * 0.5f;
            float flutter = 0.7f + 0.3f * MathF.Sin(t * 6.2832f * 23);
            float hiss = bp.Do(Nz(), 2200, 2) * 0.8f + lp.Do(Nz(), 500) * 0.8f;
            o[i] = MathF.Tanh((hum * 0.8f + hiss) * flutter * 1.3f);
        }
        int xf = 2000;
        for (int i = 0; i < xf; i++) { float k = i / (float)xf; o[i] = o[i] * k + o[n - xf + i] * (1 - k); }
        Array.Resize(ref o, n - xf);
        return o;
    }

    static float[] Stomp()
    {
        float dur = 1.4f; int n = (int)(dur * SR); var o = new float[n]; var lp = new LP(); double ph = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SR;
            ph += (48 - 18 * MX.Sat(t * 3)) / SR;
            o[i] = MathF.Tanh((MathF.Sin((float)(ph * 6.2832)) * 1.6f + lp.Do(Nz(), 300 + 900 * MathF.Exp(-t * 20)) * 2f) * MathF.Exp(-t * 3.2f) * 1.6f);
        }
        return Reverb(o, 0.3f, 1.3f);
    }

    static float[] Punch()
    {
        float dur = 0.5f; int n = (int)(dur * SR); var o = new float[n]; var bp = new BP(); double ph = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SR; ph += (95 - 40 * t) / SR;
            o[i] = MathF.Tanh((MathF.Sin((float)(ph * 6.2832)) * MathF.Exp(-t * 10) * 1.5f + bp.Do(Nz(), 900, 1.5f) * MathF.Exp(-t * 14) * 2.5f) * 1.5f);
        }
        return Reverb(o, 0.2f, 0.8f);
    }

    static float[] Crumble()
    {
        float dur = 3.2f; int n = (int)(dur * SR); var o = new float[n]; var lp = new LP(); var lp2 = new LP();
        float burst = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SR;
            if (rnd.NextDouble() < 0.0009) burst = 1;
            burst *= 0.9995f;
            float env = MX.Smooth(0, 0.1f, t) * MathF.Exp(-t * 0.9f);
            o[i] = (lp.Do(Nz(), 280) * 2.2f + lp2.Do(Nz(), 1800) * burst * 0.9f) * env;
        }
        return Reverb(o, 0.3f, 1.2f);
    }

    static float[] TankFire()
    {
        float dur = 0.7f; int n = (int)(dur * SR); var o = new float[n]; var lp = new LP(); double ph = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SR; ph += 120 / (float)SR;
            o[i] = MathF.Tanh((lp.Do(Nz(), 3000 * MathF.Exp(-t * 15) + 200) * 3 + MathF.Sin((float)ph * 6.2832f) * 1.2f) * MathF.Exp(-t * 7));
        }
        return Reverb(o, 0.35f, 1f);
    }

    static float[] Missile()
    {
        float dur = 1.1f; int n = (int)(dur * SR); var o = new float[n]; var bp = new BP();
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SR, u = t / dur;
            o[i] = bp.Do(Nz(), 900 + 1600 * u, 1.5f) * MathF.Sin(MathF.PI * u) * 1.5f;
        }
        return o;
    }

    static float[] Heli()
    {
        int n = SR; var o = new float[n]; var lp = new LP();
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SR;
            float chop = MathF.Pow(0.5f + 0.5f * MathF.Cos(t * 6.2832f * 13), 6);
            o[i] = lp.Do(Nz(), 500) * (0.25f + chop * 1.6f) + MathF.Sin(t * 6.2832f * 900) * 0.04f;
        }
        return o;
    }

    static float[] Jet()
    {
        float dur = 3.4f; int n = (int)(dur * SR); var o = new float[n]; var lp = new LP(); var bp = new BP(); double ph = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SR, u = t / dur;
            float env = MathF.Exp(-MathF.Pow((u - 0.45f) * 3.2f, 2));
            ph += (1400 - 700 * MX.Smooth(0.3f, 0.6f, u)) / SR;
            o[i] = (lp.Do(Nz(), 900 + 2500 * env) * 2f + bp.Do(Nz(), 3000, 2) * 0.5f + MathF.Sin((float)ph * 6.2832f) * 0.15f) * env;
        }
        return o;
    }

    static float[] Whoosh()
    {
        float dur = 0.7f; int n = (int)(dur * SR); var o = new float[n]; var bp = new BP();
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SR, u = t / dur;
            float s = MathF.Sin(MathF.PI * u);
            o[i] = bp.Do(Nz(), 250 + 1400 * s, 1.2f) * s * s * 2;
        }
        return o;
    }

    static float[] Blip(float f, float dur, float vol)
    {
        int n = (int)(dur * SR); var o = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SR;
            o[i] = (MathF.Sin(t * f * 6.2832f) + 0.3f * MathF.Sin(t * f * 2 * 6.2832f)) * MathF.Exp(-t * 60) * vol;
        }
        return o;
    }

    static float[] Evolve()
    {
        float dur = 2.2f; int n = (int)(dur * SR); var o = new float[n];
        float[] notes = { 146.8f, 220f, 293.7f, 349.2f, 440f, 587.3f };
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SR, v = 0;
            for (int k = 0; k < notes.Length; k++)
            {
                float st = k * 0.12f; if (t < st) continue;
                float tt = t - st;
                v += MathF.Sin(tt * notes[k] * 6.2832f) * MathF.Exp(-tt * 1.6f) * 0.3f;
                v += MathF.Sin(tt * notes[k] * 2.003f * 6.2832f) * MathF.Exp(-tt * 2.5f) * 0.1f;
            }
            o[i] = v + Nz() * 0.03f * MathF.Exp(-t);
        }
        return Reverb(o, 0.45f, 1.5f);
    }

    static float[] Pulse()
    {
        float dur = 2.5f; int n = (int)(dur * SR); var o = new float[n]; var lp = new LP(); double ph = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SR;
            ph += (40 + 400 * MathF.Exp(-t * 6)) / SR;
            o[i] = MathF.Tanh((MathF.Sin((float)ph * 6.2832f) * 1.5f + lp.Do(Nz(), 2000 * MathF.Exp(-t * 2) + 100) * 2) * MathF.Exp(-t * 1.4f) * 1.4f);
        }
        return Reverb(o, 0.4f, 1.6f);
    }

    static float[] Music(float dur, float bpm, bool intense)
    {
        int n = (int)(dur * SR); var o = new float[n];
        var lpA = new LP(); var lpB = new LP(); var lpN = new LP();
        float beat = 60f / bpm;
        float[] roots = intense ? new[] { 73.42f, 69.3f, 65.41f, 69.3f } : new[] { 73.42f, 58.27f, 65.41f, 55f };
        double p1 = 0, p2 = 0, p3 = 0, p4 = 0;
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)SR;
            int bar = (int)(t / (beat * 8)) % roots.Length;
            float root = roots[bar];
            p1 += root / SR; p2 += root * 1.006 / SR; p3 += root * 1.5 / SR; p4 += root * 2.0 * 0.997 / SR;
            float saw = (float)(p1 % 1 * 2 - 1) + (float)(p2 % 1 * 2 - 1) + 0.6f * (float)(p3 % 1 * 2 - 1) + 0.4f * (float)(p4 % 1 * 2 - 1);
            float swell = 0.6f + 0.4f * MathF.Sin(t * 6.2832f / (beat * 16));
            float pad = lpA.Do(saw, 260 + 220 * swell) * 0.35f;

            // drums
            float bt = t % beat; int bi = (int)(t / beat);
            float drum = 0;
            bool hit = intense ? true : (bi % 2 == 0 || bi % 8 == 7);
            if (hit)
            {
                float acc = (bi % 4 == 0) ? 1.3f : 0.8f;
                float f = 70 - 30 * MX.Sat(bt * 6);
                drum += MathF.Sin(bt * f * 6.2832f) * MathF.Exp(-bt * 9) * acc * 1.4f;
                drum += lpN.Do(Nz(), 900) * MathF.Exp(-bt * 30) * acc;
            }
            if (intense)
            {
                float h = (t % (beat / 2));
                drum += Nz() * MathF.Exp(-h * 60) * 0.15f;
                float ost = (t % (beat / 2)) < beat * 0.3f ? 1 : 0;
                pad += lpB.Do((float)(p4 % 1 * 2 - 1), 700) * ost * 0.25f;
            }
            float horn = 0;
            float cyc = t % (beat * 16);
            if (cyc > beat * 12)
            {
                float k = MX.Smooth(beat * 12, beat * 14, cyc) * (1 - MX.Smooth(beat * 15, beat * 16, cyc));
                horn = MathF.Tanh(((float)(p3 % 1 * 2 - 1)) * 2) * k * 0.25f;
            }
            o[i] = MathF.Tanh((pad + drum * 0.7f + horn) * 1.2f) * 0.8f;
        }
        // loop crossfade
        int xf = SR / 2;
        for (int i = 0; i < xf; i++) { float k = i / (float)xf; o[i] = o[i] * k + o[n - xf + i] * (1 - k); }
        Array.Resize(ref o, n - xf);
        return o;
    }
}
