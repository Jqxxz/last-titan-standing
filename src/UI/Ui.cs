using System.Numerics;
using Raylib_cs;

namespace LastTitan;

/// <summary>Immediate-mode UI kit in a dark atomic theme.</summary>
public static class Ui
{
    public static Font Title, Body;
    static bool titleLoaded, bodyLoaded;
    public static float U => Raylib.GetScreenHeight() / 1080f;
    public static int W => Raylib.GetScreenWidth();
    public static int H => Raylib.GetScreenHeight();

    public static readonly Color Bg = new(6, 8, 12, 255);
    public static readonly Color Panel = new(12, 16, 24, 225);
    public static readonly Color PanelHi = new(20, 30, 46, 240);
    public static readonly Color Accent = new(64, 172, 255, 255);
    public static readonly Color AccentSoft = new(64, 172, 255, 90);
    public static readonly Color Cyan = new(130, 225, 255, 255);
    public static readonly Color Danger = new(235, 55, 45, 255);
    public static readonly Color Gold = new(255, 196, 70, 255);
    public static readonly Color Text = new(222, 230, 238, 255);
    public static readonly Color Dim = new(128, 140, 158, 255);
    public static readonly Color Line = new(60, 80, 110, 160);

    static string hoverId, lastHover;
    public static bool MouseConsumed;

    public static void Init()
    {
        Title = TryFont(new[] { @"C:\Windows\Fonts\impact.ttf", @"C:\Windows\Fonts\bahnschrift.ttf", @"C:\Windows\Fonts\arialbd.ttf" }, 128, out titleLoaded);
        Body = TryFont(new[] { @"C:\Windows\Fonts\bahnschrift.ttf", @"C:\Windows\Fonts\segoeui.ttf", @"C:\Windows\Fonts\arial.ttf" }, 72, out bodyLoaded);
    }

    static Font TryFont(string[] paths, int size, out bool ok)
    {
        foreach (var p in paths)
        {
            if (!File.Exists(p)) continue;
            var f = Raylib.LoadFontEx(p, size, null, 0);
            if (f.Texture.Id != 0)
            {
                Raylib.GenTextureMipmaps(ref f.Texture);
                Raylib.SetTextureFilter(f.Texture, TextureFilter.Trilinear);
                ok = true; return f;
            }
        }
        ok = false;
        return Raylib.GetFontDefault();
    }

    public static void BeginFrame() { lastHover = hoverId; hoverId = null; MouseConsumed = false; }
    public static void EndFrame()
    {
        if (hoverId != null && hoverId != lastHover) Sfx.Play(Snd.UiHover, 0.35f);
    }

    public static Vector2 Measure(string s, float size, bool title = false)
        => Raylib.MeasureTextEx(title ? Title : Body, s, size, size * (title ? 0.02f : 0.04f));

    /// <summary>align: 0 left, 1 centre, 2 right</summary>
    public static void Txt(string s, float x, float y, float size, Color c, int align = 0, bool title = false)
    {
        var f = title ? Title : Body;
        float spacing = size * (title ? 0.02f : 0.04f);
        var m = Raylib.MeasureTextEx(f, s, size, spacing);
        if (align == 1) x -= m.X / 2; else if (align == 2) x -= m.X;
        Raylib.DrawTextEx(f, s, new Vector2(MathF.Round(x), MathF.Round(y)), size, spacing, c);
    }

    public static void GlowTxt(string s, float x, float y, float size, Color c, Color glow, int align = 0)
    {
        for (int i = 0; i < 8; i++)
        {
            float a = i * MathF.PI / 4;
            var g = glow; g.A = (byte)(glow.A / 6);
            Txt(s, x + MathF.Cos(a) * size * 0.04f, y + MathF.Sin(a) * size * 0.04f, size, g, align, true);
        }
        Txt(s, x, y, size, c, align, true);
    }

    public static Color A(Color c, float a) => new(c.R, c.G, c.B, (byte)(c.A * MX.Sat(a)));
    public static Color Mix(Color a, Color b, float t) => new((byte)MX.Lerp(a.R, b.R, t), (byte)MX.Lerp(a.G, b.G, t), (byte)MX.Lerp(a.B, b.B, t), (byte)MX.Lerp(a.A, b.A, t));

    public static void PanelBox(Rectangle r, Color? fill = null, bool border = true)
    {
        Raylib.DrawRectangleRec(r, fill ?? Panel);
        if (border) Raylib.DrawRectangleLinesEx(r, MathF.Max(1, U), Line);
    }

    public static bool Hover(Rectangle r) => Raylib.CheckCollisionPointRec(Raylib.GetMousePosition(), r);

    public static bool Button(string id, Rectangle r, string label, bool enabled = true, bool selected = false, float size = 0)
    {
        float u = U;
        bool hov = enabled && Hover(r);
        if (hov) hoverId = id;
        var fill = selected ? PanelHi : hov ? new Color(22, 36, 56, 240) : Panel;
        if (!enabled) fill = new Color(12, 14, 18, 200);
        Raylib.DrawRectangleRec(r, fill);
        Raylib.DrawRectangleLinesEx(r, MathF.Max(1, u), hov || selected ? Accent : Line);
        if (hov || selected) Raylib.DrawRectangleRec(new Rectangle(r.X, r.Y, 5 * u, r.Height), Accent);
        if (hov) Raylib.DrawRectangleRec(new Rectangle(r.X, r.Y, r.Width, r.Height), new Color(64, 172, 255, 18));
        float fs = size > 0 ? size : MathF.Min(r.Height * 0.48f, 34 * u);
        Txt(label, r.X + r.Width / 2, r.Y + r.Height / 2 - fs * 0.55f, fs, enabled ? (hov ? Color.White : Text) : Dim, 1);
        bool clicked = hov && Raylib.IsMouseButtonPressed(MouseButton.Left) && !MouseConsumed;
        if (clicked) { MouseConsumed = true; Sfx.Play(Snd.UiClick, 0.7f); }
        return clicked;
    }

    /// <summary>Large menu entry used on the main menu.</summary>
    public static bool MenuItem(string id, float x, float y, string label, float size, bool enabled = true)
    {
        var m = Measure(label, size, true);
        var r = new Rectangle(x - 10 * U, y, m.X + 60 * U, size * 1.05f);
        bool hov = enabled && Hover(r);
        if (hov) hoverId = id;
        if (hov)
        {
            Raylib.DrawRectangleGradientH((int)r.X, (int)r.Y, (int)(r.Width + 200 * U), (int)r.Height, new Color(64, 172, 255, 70), new Color(64, 172, 255, 0));
            Raylib.DrawRectangleRec(new Rectangle(r.X, r.Y, 5 * U, r.Height), Accent);
        }
        Txt(label, x + (hov ? 14 * U : 0), y, size, enabled ? (hov ? Color.White : Text) : Dim, 0, true);
        bool clicked = hov && Raylib.IsMouseButtonPressed(MouseButton.Left) && !MouseConsumed;
        if (clicked) { MouseConsumed = true; Sfx.Play(Snd.UiClick, 0.8f); }
        return clicked;
    }

    public static void Bar(float x, float y, float w, float h, float frac, Color c, Color? bg = null, float ghost = -1)
    {
        frac = MX.Sat(frac);
        Raylib.DrawRectangleRec(new Rectangle(x, y, w, h), bg ?? new Color(0, 0, 0, 170));
        if (ghost > frac) Raylib.DrawRectangleRec(new Rectangle(x, y, w * MX.Sat(ghost), h), new Color(255, 255, 255, 90));
        Raylib.DrawRectangleGradientV((int)x, (int)y, (int)(w * frac), (int)h, Mix(c, Color.White, 0.25f), c);
        Raylib.DrawRectangleLinesEx(new Rectangle(x, y, w, h), 1, new Color(255, 255, 255, 40));
    }

    public static bool Slider(string id, Rectangle r, ref float v, float min, float max, string label, string fmt)
    {
        float u = U;
        Txt(label, r.X, r.Y + r.Height / 2 - 14 * u, 26 * u, Text);
        var track = new Rectangle(r.X + r.Width * 0.45f, r.Y + r.Height / 2 - 4 * u, r.Width * 0.42f, 8 * u);
        var hit = new Rectangle(track.X - 10 * u, r.Y, track.Width + 20 * u, r.Height);
        bool hov = Hover(hit);
        if (hov) hoverId = id;
        bool changed = false;
        if (hov && Raylib.IsMouseButtonDown(MouseButton.Left))
        {
            float k = MX.Sat((Raylib.GetMousePosition().X - track.X) / track.Width);
            float nv = min + (max - min) * k;
            if (MathF.Abs(nv - v) > 1e-4f) { v = nv; changed = true; }
        }
        float f = (v - min) / (max - min);
        Raylib.DrawRectangleRec(track, new Color(30, 40, 55, 255));
        Raylib.DrawRectangleRec(new Rectangle(track.X, track.Y, track.Width * f, track.Height), Accent);
        Raylib.DrawCircleV(new Vector2(track.X + track.Width * f, track.Y + track.Height / 2), 11 * u, hov ? Color.White : Cyan);
        Txt(string.Format(fmt, v), r.X + r.Width, r.Y + r.Height / 2 - 14 * u, 26 * u, Cyan, 2);
        return changed;
    }

    public static bool Toggle(string id, Rectangle r, ref bool v, string label)
    {
        float u = U;
        Txt(label, r.X, r.Y + r.Height / 2 - 14 * u, 26 * u, Text);
        var box = new Rectangle(r.X + r.Width - 90 * u, r.Y + r.Height / 2 - 16 * u, 90 * u, 32 * u);
        bool hov = Hover(box);
        if (hov) hoverId = id;
        Raylib.DrawRectangleRec(box, v ? new Color(30, 90, 140, 255) : new Color(30, 34, 42, 255));
        Raylib.DrawRectangleLinesEx(box, 1, hov ? Accent : Line);
        Txt(v ? "ON" : "OFF", box.X + box.Width / 2, box.Y + 3 * u, 26 * u, v ? Color.White : Dim, 1);
        if (hov && Raylib.IsMouseButtonPressed(MouseButton.Left) && !MouseConsumed) { MouseConsumed = true; v = !v; Sfx.Play(Snd.UiClick, 0.7f); return true; }
        return false;
    }

    public static void Diamond(Vector2 c, float r, Color col, bool filled)
    {
        var a = new Vector2(c.X, c.Y - r); var b = new Vector2(c.X + r, c.Y); var d = new Vector2(c.X, c.Y + r); var e = new Vector2(c.X - r, c.Y);
        if (filled) { Raylib.DrawTriangle(a, e, b, col); Raylib.DrawTriangle(b, e, d, col); }
        else { Raylib.DrawLineEx(a, b, 2, col); Raylib.DrawLineEx(b, d, 2, col); Raylib.DrawLineEx(d, e, 2, col); Raylib.DrawLineEx(e, a, 2, col); }
    }

    public static void Vignette(float strength)
    {
        int w = W, h = H;
        Raylib.DrawRectangleGradientH(0, 0, (int)(w * 0.55f), h, new Color(0, 0, 0, (int)(235 * strength)), new Color(0, 0, 0, 0));
        Raylib.DrawRectangleGradientV(0, (int)(h * 0.7f), w, (int)(h * 0.3f) + 1, new Color(0, 0, 0, 0), new Color(0, 0, 0, (int)(200 * strength)));
    }
}
