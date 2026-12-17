using System.Numerics;
using Raylib_cs;

namespace LastTitan;

public enum Act { Forward, Back, Left, Right, Jump, Sprint, Attack, Breath, Tail, Stomp, Special, Roar, Pause, CycleAbility, Dash }

/// <summary>Gameplay input. Reads keyboard and mouse, or a scripted override when the autotest drives the game.</summary>
public static class GameInput
{
    static readonly HashSet<Act> scriptDown = new();
    static readonly HashSet<Act> scriptPrev = new();
    public static bool Scripted;
    public static Vector2 ScriptLook;

    static bool RealDown(Act a) => a switch
    {
        Act.Forward => Raylib.IsKeyDown(KeyboardKey.W) || Raylib.IsKeyDown(KeyboardKey.Up),
        Act.Back => Raylib.IsKeyDown(KeyboardKey.S) || Raylib.IsKeyDown(KeyboardKey.Down),
        Act.Left => Raylib.IsKeyDown(KeyboardKey.A) || Raylib.IsKeyDown(KeyboardKey.Left),
        Act.Right => Raylib.IsKeyDown(KeyboardKey.D) || Raylib.IsKeyDown(KeyboardKey.Right),
        Act.Jump => Raylib.IsKeyDown(KeyboardKey.Space),
        Act.Sprint => Raylib.IsKeyDown(KeyboardKey.LeftShift) || Raylib.IsKeyDown(KeyboardKey.RightShift),
        Act.Attack => Raylib.IsMouseButtonDown(MouseButton.Left),
        Act.Breath => Raylib.IsMouseButtonDown(MouseButton.Right),
        Act.Tail => Raylib.IsKeyDown(KeyboardKey.Q),
        Act.Stomp => Raylib.IsKeyDown(KeyboardKey.F),
        Act.Special => Raylib.IsKeyDown(KeyboardKey.E),
        Act.Roar => Raylib.IsKeyDown(KeyboardKey.R),
        Act.Pause => Raylib.IsKeyDown(KeyboardKey.Escape) || Raylib.IsKeyDown(KeyboardKey.P),
        Act.CycleAbility => Raylib.IsKeyDown(KeyboardKey.Tab),
        Act.Dash => Raylib.IsKeyDown(KeyboardKey.LeftControl) || Raylib.IsKeyDown(KeyboardKey.C) || Raylib.IsMouseButtonDown(MouseButton.Side),
        _ => false
    };

    static bool RealPressed(Act a) => a switch
    {
        Act.Jump => Raylib.IsKeyPressed(KeyboardKey.Space),
        Act.Attack => Raylib.IsMouseButtonPressed(MouseButton.Left),
        Act.Breath => Raylib.IsMouseButtonPressed(MouseButton.Right),
        Act.Tail => Raylib.IsKeyPressed(KeyboardKey.Q),
        Act.Stomp => Raylib.IsKeyPressed(KeyboardKey.F),
        Act.Special => Raylib.IsKeyPressed(KeyboardKey.E),
        Act.Roar => Raylib.IsKeyPressed(KeyboardKey.R),
        Act.Pause => Raylib.IsKeyPressed(KeyboardKey.Escape) || Raylib.IsKeyPressed(KeyboardKey.P),
        Act.CycleAbility => Raylib.IsKeyPressed(KeyboardKey.Tab) || Raylib.GetMouseWheelMove() != 0,
        Act.Dash => Raylib.IsKeyPressed(KeyboardKey.LeftControl) || Raylib.IsKeyPressed(KeyboardKey.C) || Raylib.IsMouseButtonPressed(MouseButton.Side),
        _ => false
    };

    public static bool Down(Act a) => Scripted ? scriptDown.Contains(a) : RealDown(a);
    public static bool Pressed(Act a) => Scripted ? scriptDown.Contains(a) && !scriptPrev.Contains(a) : RealPressed(a);

    public static Vector2 Move()
    {
        var v = Vector2.Zero;
        if (Down(Act.Forward)) v.Y += 1;
        if (Down(Act.Back)) v.Y -= 1;
        if (Down(Act.Right)) v.X += 1;
        if (Down(Act.Left)) v.X -= 1;
        return v.LengthSquared() > 1 ? Vector2.Normalize(v) : v;
    }

    public static Vector2 Look() => Scripted ? ScriptLook : Raylib.GetMouseDelta();

    // --- scripted control (autotest) ---
    public static void ScriptSet(Act a, bool down) { if (down) scriptDown.Add(a); else scriptDown.Remove(a); }
    public static void ScriptClear() { scriptDown.Clear(); ScriptLook = Vector2.Zero; }
    public static void EndFrame() { scriptPrev.Clear(); foreach (var a in scriptDown) scriptPrev.Add(a); }
}
