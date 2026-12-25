using Toc.Core.Native;

namespace Toc.Core.Tools;

/// <summary>Une touche, avec Ctrl, Alt ou Maj.</summary>
public readonly record struct KeyChord(int Key, bool Ctrl, bool Alt, bool Shift)
{
    static readonly Dictionary<int, string> Names = BuildNames();
    static readonly Dictionary<string, int> Codes = Names.ToDictionary(p => p.Value, p => p.Key, StringComparer.OrdinalIgnoreCase);

    static Dictionary<int, string> BuildNames()
    {
        var d = new Dictionary<int, string>
        {
            [0x04] = "Clic molette", [0x05] = "Souris 4", [0x06] = "Souris 5",
            [0x08] = "Retour", [0x09] = "Tab", [0x0D] = "Entrée", [0x13] = "Pause", [0x14] = "Verr. maj", [0x1B] = "Échap", [0x20] = "Espace",
            [0x21] = "Page haut", [0x22] = "Page bas", [0x23] = "Fin", [0x24] = "Origine",
            [0x25] = "Gauche", [0x26] = "Haut", [0x27] = "Droite", [0x28] = "Bas", [0x2D] = "Inser", [0x2E] = "Suppr",
            [0x6A] = "Pavé *", [0x6B] = "Pavé +", [0x6D] = "Pavé -", [0x6E] = "Pavé .", [0x6F] = "Pavé /",
        };
        for (int i = 0; i < 24; i++) d[0x70 + i] = $"F{i + 1}";
        for (int i = 0; i < 10; i++) { d[0x30 + i] = $"{i}"; d[0x60 + i] = $"Pavé {i}"; }
        for (char c = 'A'; c <= 'Z'; c++) d[c] = $"{c}";
        // touches dont le caractère dépend du clavier
        foreach (int vk in new[] { 0xBA, 0xBB, 0xBC, 0xBD, 0xBE, 0xBF, 0xC0, 0xDB, 0xDC, 0xDD, 0xDE, 0xDF, 0xE2 })
        {
            char c = (char)(Win32.MapVirtualKeyExW((uint)vk, 2, Win32.GetKeyboardLayout(0)) & 0x7FFF);
            string name = c > ' ' ? $"{char.ToUpperInvariant(c)}" : $"Touche {vk:X2}";
            d[vk] = d.ContainsValue(name) ? $"Touche {vk:X2}" : name;
        }
        return d;
    }

    public static bool Supported(int vk) => Names.ContainsKey(vk);

    /// <summary>La touche dans la langue choisie, à afficher.</summary>
    public string Label
    {
        get
        {
            if (!Names.TryGetValue(Key, out string? n)) return "";
            int word = n.StartsWith("Pavé ", StringComparison.Ordinal) || n.StartsWith("Touche ", StringComparison.Ordinal) ? n.IndexOf(' ') : n.Length;
            return $"{(Ctrl ? "Ctrl+" : "")}{(Alt ? "Alt+" : "")}{(Shift ? T("Maj") + "+" : "")}{T(n[..word])}{n[word..]}";
        }
    }

    public static string Show(string text) => Parse(text)?.Label ?? text;

    /// <summary>La touche telle que les réglages la gardent, toujours en français.</summary>
    public override string ToString() =>
        !Names.TryGetValue(Key, out string? n) ? "" : $"{(Ctrl ? "Ctrl+" : "")}{(Alt ? "Alt+" : "")}{(Shift ? "Maj+" : "")}{n}";

    public static KeyChord? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string s = text;
        bool Take(string prefix)
        {
            if (!s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || s.Length == prefix.Length) return false;
            s = s[prefix.Length..];
            return true;
        }
        bool ctrl = Take("Ctrl+"), alt = Take("Alt+"), shift = Take("Maj+");
        return Codes.TryGetValue(s, out int vk) ? new KeyChord(vk, ctrl, alt, shift) : null;
    }
}

/// <summary>
/// Surveille uniquement les touches attribuées à un mod, et seulement quand le jeu est au premier plan.
/// Aucun crochet clavier n'est installé.
/// </summary>
/// <param name="down">État d'une touche ; celui du clavier si rien n'est donné.</param>
public sealed class HotkeyWatcher(Func<int, bool>? down = null)
{
    volatile (KeyChord Chord, Action Act)[] _bound = [];
    readonly HashSet<int> _down = [];

    public void Bind(IEnumerable<(string Text, Action Act)> keys) =>
        _bound = [.. keys.Select(k => (KeyChord.Parse(k.Text), k.Act)).Where(k => k.Item1 is not null).Select(k => (k.Item1!.Value, k.Act))];

    bool Down(int vk) => down?.Invoke(vk) ?? (Win32.GetAsyncKeyState(vk) & 0x8000) != 0;

    public void Poll(bool active)
    {
        if (!active) { _down.Clear(); return; }
        bool ctrl = Down(0x11), alt = Down(0x12), shift = Down(0x10);
        foreach (int vk in _bound.Select(b => b.Chord.Key).Distinct())
        {
            if (!Down(vk)) { _down.Remove(vk); continue; }
            if (!_down.Add(vk)) continue; // déjà enfoncée
            // la combinaison la plus précise l'emporte ; sans combinaison exacte, la touche seule marche
            // même avec Maj ou Ctrl enfoncé (courir ou s'accroupir en jouant)
            var exact = _bound.Where(b => b.Chord == new KeyChord(vk, ctrl, alt, shift)).ToList();
            var fire = exact.Count > 0 ? exact : [.. _bound.Where(b => b.Chord == new KeyChord(vk, false, false, false))];
            foreach (var (_, act) in fire) act();
        }
    }
}
