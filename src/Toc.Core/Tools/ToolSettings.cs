using System.Text.Json;
using System.Text.Json.Serialization;
using Toc.Core.Game;

namespace Toc.Core.Tools;

/// <summary>Réglages de l'outil, gardés dans un fichier à côté de l'exe.</summary>
public sealed class ToolSettings
{
    /// <summary>« fr », « en », ou rien pour suivre Windows.</summary>
    public string Language { get; set; } = "";
    public List<string> Favorites { get; set; } = ["god", "ammo", "nostun", "heal", "refill", "tp_aim", "arrest_suspects", "esp_suspects"];
    public Dictionary<string, string> Hotkeys { get; set; } = [];
    /// <summary>Interrupteurs allumés et valeurs des curseurs à la dernière fermeture.</summary>
    public List<string> Enabled { get; set; } = [];
    public Dictionary<string, double> Values { get; set; } = [];
    /// <summary>Rallumer au démarrage les mods laissés actifs.</summary>
    public bool RestoreMods { get; set; } = true;
    /// <summary>Aucun succès Steam ne se débloque tant que l'outil est ouvert.</summary>
    public bool ProtectAchievements { get; set; } = true;
    /// <summary>Copier les sauvegardes du jeu à chaque connexion.</summary>
    public bool AutoBackup { get; set; } = true;

    public bool OverlayEnabled { get; set; } = true;
    public bool OverlayToasts { get; set; } = true;
    public string MenuKey { get; set; } = "Inser";
    public string PanicKey { get; set; } = "Fin";

    public bool SkipPlanning { get; set; }
    public string GameFolder { get; set; } = "";
    public List<MissionInfo> Missions { get; set; } = [];

    public double WindowWidth { get; set; } = 1240;
    public double WindowHeight { get; set; } = 800;

    [JsonIgnore] public string File { get; private set; } = "";
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static ToolSettings Load(string file)
    {
        ToolSettings? s = null;
        try { if (System.IO.File.Exists(file)) s = JsonSerializer.Deserialize<ToolSettings>(System.IO.File.ReadAllText(file)); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            try { System.IO.File.Copy(file, file + ".illisible", true); } catch (IOException) { }
        }
        s ??= new();
        s.File = file;
        return s;
    }

    public void Save()
    {
        try
        {
            string temp = File + ".tmp";
            System.IO.File.WriteAllText(temp, JsonSerializer.Serialize(this, Json));
            System.IO.File.Move(temp, File, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* dossier protégé : les réglages ne sont pas gardés */ }
    }

    public void Apply(ModEngine mods)
    {
        foreach (var m in mods.All)
        {
            m.Favorite = Favorites.Contains(m.Id);
            m.Hotkey = Hotkeys.GetValueOrDefault(m.Id, "");
            if (!RestoreMods) continue;
            if (m.Kind == ModKind.Slider && Values.TryGetValue(m.Id, out double v)) m.Value = v;
            if (m.Kind == ModKind.Toggle && Enabled.Contains(m.Id)) m.Enabled = true;
        }
    }

    public void Capture(ModEngine mods)
    {
        Favorites = [.. Favorites.Where(id => mods.Find(id)?.Favorite == true).Union(mods.All.Where(m => m.Favorite).Select(m => m.Id))];
        Hotkeys = mods.All.Where(m => m.Hotkey.Length > 0).ToDictionary(m => m.Id, m => m.Hotkey);
        Enabled = [.. mods.All.Where(m => m.Kind == ModKind.Toggle && m.Enabled).Select(m => m.Id)];
        Values = mods.All.Where(m => m.Kind == ModKind.Slider && m.IsActive).ToDictionary(m => m.Id, m => m.Value);
    }
}
