using System.Text.Json;

namespace LastTitan;

public class Settings
{
    public float MouseSensitivity { get; set; } = 1.0f;
    public bool InvertY { get; set; } = false;
    public float Fov { get; set; } = 62f;
    public float MasterVolume { get; set; } = 0.8f;
    public float MusicVolume { get; set; } = 0.55f;
    public float SfxVolume { get; set; } = 0.9f;
    public bool Fullscreen { get; set; } = false;
    public bool Bloom { get; set; } = true;
    public float CameraShake { get; set; } = 1.0f;
    public bool ShowFps { get; set; } = false;
    public int Quality { get; set; } = 2; // 0 low, 1 medium, 2 high
}

public class SaveData
{
    public int EvolutionPoints { get; set; } = 0;
    public long CareerScore { get; set; } = 0;
    public long BestScore { get; set; } = 0;
    public int TitansDefeated { get; set; } = 0;
    public int Runs { get; set; } = 0;
    public bool BeatGame { get; set; } = false;
    public string SelectedTitan { get; set; } = "kaizer";
    public Dictionary<string, int> SelectedForm { get; set; } = new();
    public Dictionary<string, int> FormUnlocked { get; set; } = new();   // titan id -> highest unlocked form index
    public Dictionary<string, int> Upgrades { get; set; } = new();       // upgrade id -> level
    public List<string> TitansUnlocked { get; set; } = new() { "kaizer" };
    public Settings Settings { get; set; } = new();

    public int Up(string id) => Upgrades.TryGetValue(id, out var l) ? l : 0;
    public int FormMax(string titan) => FormUnlocked.TryGetValue(titan, out var f) ? f : 0;
    public int FormSel(string titan) => SelectedForm.TryGetValue(titan, out var f) ? Math.Min(f, FormMax(titan)) : 0;

    static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LastTitanStanding");
    static string FilePath => Path.Combine(Dir, "save.json");
    static readonly JsonSerializerOptions Opts = new() { WriteIndented = true };

    public static SaveData Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<SaveData>(File.ReadAllText(FilePath), Opts);
                if (s != null) { s.Settings ??= new Settings(); if (!s.TitansUnlocked.Contains("kaizer")) s.TitansUnlocked.Add("kaizer"); return s; }
            }
        }
        catch (Exception e) { Log.Write("Save load failed: " + e.Message); }
        return new SaveData();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Opts));
            File.Move(tmp, FilePath, true);
        }
        catch (Exception e) { Log.Write("Save failed: " + e.Message); }
    }
}

public static class Log
{
    static readonly object L = new();
    public static string PathOverride;
    static string LogPath => PathOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LastTitanStanding", "log.txt");
    public static void Write(string msg)
    {
        try
        {
            lock (L)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath));
                File.AppendAllText(LogPath, $"[{DateTime.Now:HH:mm:ss}] {msg}\n");
            }
        }
        catch { }
    }
}
