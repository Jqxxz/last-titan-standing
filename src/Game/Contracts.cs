using System.Numerics;
using Raylib_cs;

namespace LastTitan;

/// <summary>Timed side objectives that pay bonus points, energy and EP.</summary>
public class Contract
{
    public enum K { Towers, Military, Combo, Helis, Buildings }
    public K Kind;
    public string Name;
    public int Target, Progress;
    public float Time, TimeMax;
    public int Reward;
    public bool Done, Failed;
    public float EndT;   // display time after finishing

    public static Contract Make(int heat, int index)
    {
        var kinds = new List<K> { K.Towers, K.Military, K.Combo, K.Buildings };
        if (heat >= 2) kinds.Add(K.Helis);
        var k = kinds[MX.RI(0, kinds.Count)];
        float h = 1 + (heat - 1) * 0.25f + index * 0.05f;
        var c = new Contract { Kind = k };
        switch (k)
        {
            case K.Towers: c.Target = (int)(3 * h); c.TimeMax = 50; c.Name = $"TOPPLE {c.Target} SKYSCRAPERS"; break;
            case K.Military: c.Target = (int)(6 * h); c.TimeMax = 45; c.Name = $"DESTROY {c.Target} MILITARY UNITS"; break;
            case K.Combo: c.Target = (int)(30 * h) / 5 * 5; c.TimeMax = 40; c.Name = $"REACH A {c.Target} COMBO"; break;
            case K.Helis: c.Target = Math.Max(2, (int)(2 * h)); c.TimeMax = 60; c.Name = $"SWAT {c.Target} HELICOPTERS"; break;
            default: c.Target = (int)(12 * h); c.TimeMax = 45; c.Name = $"LEVEL {c.Target} BUILDINGS"; break;
        }
        c.Time = c.TimeMax;
        c.Reward = 4000 + (int)(3000 * h);
        return c;
    }
}

/// <summary>Glowing pick-ups that spill out of big destruction and fly to the player.</summary>
public class Orb
{
    public Vector3 Pos, Vel;
    public float T;
    public bool Health, Dead;
}
