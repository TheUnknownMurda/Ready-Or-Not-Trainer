using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace Toc.Core;

/// <summary>
/// Langue de l'interface. Les textes sont écrits en français dans le code, et Langues/en.json donne leur traduction.
/// T("Fermer") rend le texte dans la langue choisie, T($"Niveau {n}") aussi.
/// </summary>
public static class Lang
{
    static readonly CultureInfo Windows = CultureInfo.CurrentCulture;
    static readonly Lazy<Dictionary<string, string>> Table = new(() =>
    {
        using var file = typeof(Lang).Assembly.GetManifestResourceStream("en.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(file)!;
    });

    public static bool English { get; private set; }
    /// <summary>Celle de Windows si elle convient, sinon une langue proche : sert aux dates et aux nombres.</summary>
    public static CultureInfo Culture { get; private set; } = Fitting("fr");
    /// <summary>La langue vient de changer.</summary>
    public static event Action? Changed;
    /// <summary>Reçoit chaque texte demandé en anglais, pour repérer ceux qui n'ont pas de traduction.</summary>
    public static Action<string>? Asked { get; set; }

    public static IReadOnlyDictionary<string, string> Translations => Table.Value;

    /// <param name="choice">« fr » ou « en » ; autre chose pour suivre Windows : français s'il l'est, anglais sinon.</param>
    public static void Use(string? choice)
    {
        bool en = choice is "fr" or "en" ? choice == "en" : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "fr";
        Culture = Fitting(en ? "en" : "fr");
        if (en == English) return;
        English = en;
        Changed?.Invoke();
    }

    static CultureInfo Fitting(string language) =>
        Windows.TwoLetterISOLanguageName == language ? Windows : CultureInfo.GetCultureInfo(language == "en" ? "en-US" : "fr-FR");

    public static string T(string text)
    {
        if (!English || text.Length == 0) return text;
        Asked?.Invoke(text);
        return Table.Value.GetValueOrDefault(text, text);
    }

    public static string T(Phrase phrase) => phrase.ToString();

    /// <summary>Laisse le texte en français : il sera traduit au moment de l'afficher.</summary>
    public static string N(string text) => text;

    /// <summary>Pour placer un texte au milieu d'une phrase.</summary>
    public static string Inside(string text) => text.Length == 0 ? text : char.ToLower(text[0], Culture) + text[1..].TrimEnd('.');

    /// <summary>Phrase avec des valeurs : $"Niveau {n}" est traduit d'après « Niveau {0} ».</summary>
    [InterpolatedStringHandler]
    public readonly struct Phrase(int length, int count)
    {
        readonly StringBuilder _text = new(length + count * 4);
        readonly List<object?> _values = new(count);

        public void AppendLiteral(string s) => _text.Append(s.Replace("{", "{{").Replace("}", "}}"));

        public void AppendFormatted(object? value, string? format = null)
        {
            _text.Append('{').Append(_values.Count);
            if (format is not null) _text.Append(':').Append(format);
            _text.Append('}');
            _values.Add(value);
        }

        public override string ToString() => string.Format(Culture, T(_text.ToString()), [.. _values]);
    }
}
