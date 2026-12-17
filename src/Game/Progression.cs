using System.Numerics;

namespace LastTitan;

public class TitanDef
{
    public string Id, Name, Title, Description;
    public float Hp = 1000, Stamina = 100, Energy = 100, Speed = 22, Melee = 1, Breath = 1, Scale = 1;
    public float TailLen = 1, Bulk = 1, PlateSize = 1;
    public Vector3 Skin, Belly, Plate, Glow, Eye;
    public int UnlockCost;
    public int RequiresBosses;
    public string UnlockText;
}

public class FormDef
{
    public string Name, Desc;
    public float Scale, Hp, Dmg, Energy, Vein;
    public int Cost;
    public Vector3 GlowShift;   // blended into the titan's glow colour
    public float GlowMix;
}

public class UpgradeDef
{
    public string Id, Name, Desc;
    public int MaxLevel, BaseCost;
    public int Cost(int level) => BaseCost * (level + 1);
}

public class SpecialDef
{
    public string Id, Name, Desc;
    public float Energy, Cooldown;
    public string RequiresUpgrade; // null = always available
}

/// <summary>Effective stats for the titan in play, computed from its definition, form and upgrades.</summary>
public class TitanStats
{
    public TitanDef Def;
    public FormDef Form;
    public int FormIndex;
    public float MaxHp, MaxStamina, MaxEnergy, Speed, MeleeDmg, BreathDmg, Scale, BreathCooldown, EnergyDrain, Regen, StaminaRegen, EnergyRegen, Vein;
    public Vector3 Glow;
    public List<SpecialDef> Specials = new();
}

public static class Progression
{
    public static readonly TitanDef[] Titans =
    {
        new TitanDef {
            Id = "kaizer", Name = "KAIZER", Title = "THE ATOMIC KING",
            Description = "Balanced apex predator. Brutal claws, a heavy tail and a devastating blue atomic breath.",
            Hp = 1000, Stamina = 100, Energy = 100, Speed = 25, Melee = 1, Breath = 1, Scale = 1.2f,
            Skin = new(0.25f, 0.27f, 0.27f), Belly = new(0.4f, 0.38f, 0.34f), Plate = new(0.46f, 0.49f, 0.54f),
            Glow = new(0.3f, 0.68f, 1f), Eye = new(1f, 0.7f, 0.25f), UnlockText = "Available"
        },
        new TitanDef {
            Id = "thornback", Name = "THORNBACK", Title = "THE LIVING FORTRESS",
            Description = "A slow armoured colossus. Massive health and crushing melee, with a toxic green breath.",
            Hp = 1450, Stamina = 90, Energy = 90, Speed = 21.5f, Melee = 1.35f, Breath = 0.9f, Bulk = 1.22f, Scale = 1.25f, PlateSize = 1.35f, TailLen = 0.85f,
            Skin = new(0.25f, 0.29f, 0.2f), Belly = new(0.42f, 0.4f, 0.3f), Plate = new(0.36f, 0.4f, 0.3f),
            Glow = new(0.45f, 1f, 0.45f), Eye = new(1f, 0.25f, 0.15f), UnlockCost = 20, UnlockText = "20 EP"
        },
        new TitanDef {
            Id = "voltrex", Name = "VOLTREX", Title = "THE STORM SERPENT",
            Description = "Lean and fast with a long whipping tail. Huge stamina and a searing violet breath.",
            Hp = 820, Stamina = 140, Energy = 120, Speed = 31f, Melee = 0.9f, Breath = 1.25f, Bulk = 0.85f, Scale = 1.15f, PlateSize = 0.9f, TailLen = 1.35f,
            Skin = new(0.22f, 0.22f, 0.32f), Belly = new(0.38f, 0.34f, 0.44f), Plate = new(0.4f, 0.36f, 0.52f),
            Glow = new(0.85f, 0.4f, 1f), Eye = new(0.4f, 1f, 1f), UnlockCost = 35, RequiresBosses = 1, UnlockText = "Defeat a titan + 35 EP"
        },
    };

    public static readonly FormDef[] Forms =
    {
        new FormDef { Name = "JUVENILE", Desc = "Young and agile. Smaller, weaker, still dangerous.", Scale = 0.85f, Hp = 0.85f, Dmg = 0.85f, Energy = 0.9f, Vein = 0, Cost = 0 },
        new FormDef { Name = "APEX", Desc = "Fully grown. The true king of the city.", Scale = 1f, Hp = 1f, Dmg = 1f, Energy = 1f, Vein = 0, Cost = 12 },
        new FormDef { Name = "BURNING", Desc = "Overloaded reactor. Molten veins, huge breath damage.", Scale = 1.12f, Hp = 1.2f, Dmg = 1.3f, Energy = 1.2f, Vein = 0.9f, Cost = 30, GlowShift = new(1f, 0.45f, 0.15f), GlowMix = 0.55f },
        new FormDef { Name = "THERMONUCLEAR", Desc = "The final evolution. Ascended beyond all titans.", Scale = 1.25f, Hp = 1.45f, Dmg = 1.6f, Energy = 1.4f, Vein = 1.6f, Cost = 60, GlowShift = new(1f, 0.25f, 0.2f), GlowMix = 0.7f },
    };

    public static readonly UpgradeDef[] Upgrades =
    {
        new UpgradeDef { Id = "hide", Name = "ARMORED HIDE", Desc = "+12% max health per level", MaxLevel = 5, BaseCost = 3 },
        new UpgradeDef { Id = "endurance", Name = "ENDURANCE", Desc = "+12% stamina and stamina regen", MaxLevel = 5, BaseCost = 2 },
        new UpgradeDef { Id = "reactor", Name = "NUCLEAR REACTOR", Desc = "+12% energy and energy regen", MaxLevel = 5, BaseCost = 3 },
        new UpgradeDef { Id = "breath", Name = "BREATH POWER", Desc = "+15% atomic breath damage", MaxLevel = 5, BaseCost = 3 },
        new UpgradeDef { Id = "cooling", Name = "DORSAL COOLING", Desc = "-10% breath cooldown, -8% energy drain", MaxLevel = 4, BaseCost = 3 },
        new UpgradeDef { Id = "claws", Name = "TITAN CLAWS", Desc = "+15% claw, tail and stomp damage", MaxLevel = 5, BaseCost = 3 },
        new UpgradeDef { Id = "regen", Name = "REGENERATION", Desc = "+0.8 health per second per level", MaxLevel = 3, BaseCost = 4 },
        new UpgradeDef { Id = "pulse", Name = "NUCLEAR PULSE", Desc = "Unlocks a massive radial blast (E)", MaxLevel = 1, BaseCost = 8 },
        new UpgradeDef { Id = "rage", Name = "TITAN RAGE", Desc = "Unlocks a 10 s berserk state (E)", MaxLevel = 1, BaseCost = 6 },
        new UpgradeDef { Id = "growth", Name = "GIGANTISM", Desc = "+12% size (stacks), +7% health and damage", MaxLevel = 10, BaseCost = 3 },
    };

    public static readonly SpecialDef[] Specials =
    {
        new SpecialDef { Id = "flare", Name = "DORSAL FLARE", Desc = "Short-range energy burst", Energy = 30, Cooldown = 8 },
        new SpecialDef { Id = "pulse", Name = "NUCLEAR PULSE", Desc = "Huge radial blast", Energy = 70, Cooldown = 22, RequiresUpgrade = "pulse" },
        new SpecialDef { Id = "rage", Name = "TITAN RAGE", Desc = "Damage, speed and regen boost", Energy = 45, Cooldown = 30, RequiresUpgrade = "rage" },
    };

    public static TitanDef Titan(string id) => Titans.FirstOrDefault(t => t.Id == id) ?? Titans[0];

    public static bool CanUnlockTitan(SaveData s, TitanDef t)
        => !s.TitansUnlocked.Contains(t.Id) && s.EvolutionPoints >= t.UnlockCost && s.TitansDefeated >= t.RequiresBosses;

    public static TitanStats Compute(SaveData s, string titanId, int formIndex)
    {
        var d = Titan(titanId);
        var f = Forms[Math.Clamp(formIndex, 0, Forms.Length - 1)];
        float up(string id, float per) => 1 + s.Up(id) * per;
        var st = new TitanStats
        {
            Def = d, Form = f, FormIndex = formIndex,
            MaxHp = d.Hp * f.Hp * up("hide", 0.12f) * up("growth", 0.07f),
            MaxStamina = d.Stamina * up("endurance", 0.12f),
            StaminaRegen = 16 * up("endurance", 0.12f),
            MaxEnergy = d.Energy * f.Energy * up("reactor", 0.12f),
            EnergyRegen = 2.2f * up("reactor", 0.12f),
            Speed = d.Speed * (0.92f + f.Scale * 0.08f) * up("growth", 0.05f),
            MeleeDmg = d.Melee * f.Dmg * up("claws", 0.15f) * up("growth", 0.07f),
            BreathDmg = d.Breath * f.Dmg * up("breath", 0.15f) * up("growth", 0.07f),
            BreathCooldown = 2.6f * (1 - 0.1f * s.Up("cooling")),
            EnergyDrain = 20f * (1 - 0.08f * s.Up("cooling")),
            Regen = 0.8f * s.Up("regen"),
            Scale = d.Scale * f.Scale * MathF.Pow(1.12f, s.Up("growth")),
            Vein = f.Vein,
            Glow = Vector3.Lerp(d.Glow, f.GlowShift, f.GlowMix),
        };
        foreach (var sp in Specials)
            if (sp.RequiresUpgrade == null || s.Up(sp.RequiresUpgrade) > 0) st.Specials.Add(sp);
        return st;
    }

    public static int EpForRun(long score, int bosses) => (int)(score / 2500) + bosses * 8;

    /// <summary>How much of the game is unlocked (titans, every form of every titan, every mutation at max), 0..1.</summary>
    public static float UnlockProgress(SaveData s)
    {
        int have = 0, total = 0;
        foreach (var t in Titans)
        {
            total += 1 + (Forms.Length - 1);
            if (s.TitansUnlocked.Contains(t.Id)) have++;
            have += Math.Min(s.FormMax(t.Id), Forms.Length - 1);
        }
        foreach (var u in Upgrades) { total += u.MaxLevel; have += Math.Min(s.Up(u.Id), u.MaxLevel); }
        return total == 0 ? 1 : have / (float)total;
    }

    public static bool FinalUnlocked(SaveData s) => UnlockProgress(s) >= 0.999f;
}
