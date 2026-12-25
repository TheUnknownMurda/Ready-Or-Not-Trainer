using System.Text;
using System.Text.RegularExpressions;
using Toc.Core;
using Toc.Core.Game;
using Toc.Core.Tools;

/// <summary>Un texte écrit dans le code. <paramref name="Shown"/> : passe par T(…) ou N(…), donc doit être traduit.</summary>
sealed record SourceText(string Key, string File, int Line, bool Shown);

/// <summary>Relit le code pour vérifier qu'aucun texte de l'interface n'a été oublié dans la traduction.</summary>
static partial class Texts
{
    /// <summary>Tous les textes qui doivent avoir une traduction : ceux du code et ceux des mods.</summary>
    public static List<string> Needed(IEnumerable<SourceText> code)
    {
        var asked = new List<string>();
        Lang.Use("en");
        Lang.Asked = asked.Add;
        foreach (var m in ModCatalog.Build()) _ = $"{m.Name}{m.Help}{m.Keywords}{m.Warning}{m.Rest}{m.Part}{m.ValueText}{m.Blocked}{Lang.T(m.Unit)}";
        Lang.T(SaveBackups.AutoLabel);
        for (int vk = 0; vk < 256; vk++) _ = new KeyChord(vk, true, true, true).Label;
        Lang.Asked = null;
        Lang.Use("fr");
        return [.. code.Where(t => t.Shown).Select(t => t.Key).Concat(asked).Where(t => (t.Any(char.IsLetter) || t.Contains(" :")) && !Key().IsMatch(t)).Distinct()];
    }

    /// <summary>Lettres et touches de fonction, identiques partout.</summary>
    [GeneratedRegex(@"^(\w|F\d+)$")]
    private static partial Regex Key();

    /// <summary>Accents, guillemets et petits mots qui trahissent un texte français.</summary>
    [GeneratedRegex(@"[àâçéèêëîïôùûü«»]|\b(le|la|les|des|du|une|est|pas|dans|sur|avec|pour|tes|ton|sans)\b", RegexOptions.IgnoreCase)]
    public static partial Regex French();

    /// <summary>Valeurs attendues dans une phrase, sans leur format : « {0} {1} ».</summary>
    public static string Values(string text) => string.Join(" ", Hole().Matches(text).Select(m => m.Groups[1].Value).Distinct().Order());

    [GeneratedRegex(@"\{(\d+)[^}]*\}")]
    private static partial Regex Hole();

    public static List<SourceText> Read(string root)
    {
        var res = new List<SourceText>();
        foreach (string dir in new[] { "Toc.Core", "Toc.App" })
            foreach (string f in Directory.EnumerateFiles(Path.Combine(root, "src", dir), "*.*", SearchOption.AllDirectories))
            {
                if (f.Contains(@"\obj\") || f.Contains(@"\bin\")) continue;
                string name = Path.GetRelativePath(root, f), s = Path.GetExtension(f) is ".cs" or ".xaml" ? File.ReadAllText(f) : "";
                void Add(int at, string key, bool shown) => res.Add(new(key, name, s.AsSpan(0, at).Count('\n') + 1, shown));
                if (f.EndsWith(".cs")) Code(s, 0, s.Length, false, Add);
                foreach (Match m in Xaml().Matches(f.EndsWith(".xaml") ? s : "")) Add(m.Index, m.Groups[1].Value.Replace(@"\'", "'"), true);
                foreach (Match m in Attribute().Matches(f.EndsWith(".xaml") ? s : "")) Add(m.Index, m.Groups[1].Value, false);
            }
        return res;
    }

    [GeneratedRegex(@"\{l:T '?((?:\\'|[^'}])*)'?\}")]
    private static partial Regex Xaml();
    [GeneratedRegex(@"=""([^""{][^""]*)""")]
    private static partial Regex Attribute();

    /// <summary>Parcourt du code C# ; <paramref name="shown"/> est vrai à l'intérieur de T(…).</summary>
    static void Code(string s, int i, int end, bool shown, Action<int, string, bool> add)
    {
        while (i < end)
        {
            char c = s[i];
            if (Skip(s, i) is var next && next > i) i = next;
            else if (Quote(s, i) is > 0 and var q)
            {
                int after = Literal(s, i, q, out string key, (from, to) => Code(s, from, to, false, add));
                add(i, key, shown);
                i = after;
            }
            else if (c == '(' && i > 0 && (char.IsLetterOrDigit(s[i - 1]) || s[i - 1] is '_' or '>'))
            {
                int close = Close(s, i), start = i;
                while (start > 0 && (char.IsLetterOrDigit(s[start - 1]) || s[start - 1] == '_')) start--;
                bool alone = start == 0 || s[start - 1] != '.' || s.AsSpan(0, start).EndsWith("Lang.");
                Code(s, i + 1, close, alone && s[start..i] is "T" or "N" or "Count", add);
                i = close + 1;
            }
            else i++;
        }
    }

    /// <summary>Longueur de ce qui ouvre un texte ($, @ et le guillemet), ou 0.</summary>
    static int Quote(string s, int i)
    {
        int j = i;
        while (s[j] is '$' or '@') j++;
        return s[j] == '"' ? j - i + 1 : 0;
    }

    /// <summary>Passe un commentaire ou un caractère entre apostrophes.</summary>
    static int Skip(string s, int i)
    {
        if (s[i] == '/' && s[i + 1] == '/') return s.IndexOf('\n', i) is > 0 and var end ? end : s.Length;
        if (s[i] == '/' && s[i + 1] == '*') return s.IndexOf("*/", i) + 2;
        if (s[i] != '\'') return i;
        for (i++; s[i] != '\''; i++) if (s[i] == '\\') i++;
        return i + 1;
    }

    static int Close(string s, int open)
    {
        int depth = 0;
        for (int i = open; ;)
        {
            if (Skip(s, i) is var next && next > i) { i = next; continue; }
            if (Quote(s, i) is > 0 and var q) { i = Literal(s, i, q, out _, (_, _) => { }); continue; }
            if (s[i] is '(' or '{' or '[') depth++;
            else if (s[i] is ')' or '}' or ']' && --depth == 0) return i;
            i++;
        }
    }

    /// <summary>Lit un texte ; les valeurs d'un $"…" deviennent {0}, {1}… Retourne la position qui suit.</summary>
    static int Literal(string s, int i, int quote, out string key, Action<int, int> hole)
    {
        string open = s[i..(i + quote)];
        bool holes = open.Contains('$'), verbatim = open.Contains('@');
        var text = new StringBuilder();
        int count = 0;
        for (i += quote; s[i] != '"' || verbatim && s[i + 1] == '"'; i++)
        {
            if (holes && s[i] == '{' && s[i + 1] != '{')
            {
                int close = Close(s, i), colon = -1, depth = 0;
                for (int j = i + 1; j < close; j++)
                {
                    if (Quote(s, j) is > 0 and var q) { j = Literal(s, j, q, out _, (_, _) => { }) - 1; continue; }
                    if (s[j] is '(' or '[' or '{') depth++;
                    else if (s[j] is ')' or ']' or '}') depth--;
                    else if (s[j] == ':' && depth == 0) { colon = j; break; }
                }
                hole(i + 1, colon < 0 ? close : colon);
                text.Append('{').Append(count++).Append(colon < 0 ? "" : s[colon..close]).Append('}');
                i = close;
            }
            else if (s[i] == '\\' && !verbatim) text.Append(s[++i] switch { 'n' => '\n', 't' => '\t', var c => c });
            else
            {
                if (s[i] == '"' || holes && s[i] is '{' or '}') i++; // doublé
                text.Append(s[i]);
            }
        }
        key = text.ToString();
        return i + 1;
    }
}
