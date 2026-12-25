using System.ComponentModel;

namespace Toc.Core.Game;

public enum ModKind { Toggle, Slider, Action }

/// <summary>Ce qu'il faut pour qu'un mod puisse agir.</summary>
[Flags]
public enum Needs { Nothing = 0, Player = 1, Mission = 2, Host = 4 }

public enum Section { Operator, Arsenal, People, Squad, Doors, Mission, World, Vision, Difficulty }

public sealed record Option(string Id, string Label);

/// <summary>Ce qu'un mod reçoit quand il agit.</summary>
public sealed class ModRun(Mod mod)
{
    public GameContext Game { get; internal set; } = null!;
    public PatchSet Patches { get; internal set; } = null!;
    public double Value => mod.Value;
    public string Choice => mod.Choice;
    /// <summary>Mémoire de travail propre au mod, vidée à chaque niveau.</summary>
    public Dictionary<string, object> Memo { get; } = [];
}

/// <summary>
/// Un mod : interrupteur, curseur ou action. Le comportement est décrit dans ModCatalog,
/// l'exécution se fait dans ModEngine.
/// </summary>
public sealed class Mod : INotifyPropertyChanged
{
    public required string Id { get; init; }
    public required Section Section { get; init; }
    // les textes, écrits en français dans le catalogue, sont lus dans la langue choisie
    public required string Name { get => T(field); init; }
    public required string Help { get => T(field); init; }
    public ModKind Kind { get; init; } = ModKind.Toggle;
    public Needs Needs { get; init; } = Needs.Player | Needs.Host;
    /// <summary>Mots supplémentaires pour la recherche.</summary>
    public string Keywords { get => T(field); init; } = "";
    /// <summary>Avertissement affiché quand le mod a un effet durable (sauvegarde…).</summary>
    public string? Warning { get => field is null ? null : T(field); init; }

    public double Min { get; init; }
    public double Max { get; init; } = 1;
    public double Step { get; init; } = 1;
    /// <summary>Valeur neutre : le curseur n'agit pas tant qu'il y reste.</summary>
    public double Neutral { get; init; }
    public string Unit { get; init; } = "";
    /// <summary>Texte affiché à la position neutre quand elle signifie « ce que fait le jeu », et non une valeur.</summary>
    public string? Rest { get => field is null ? null : T(field); init; }
    /// <summary>Valeur posée par le raccourci clavier quand le curseur n'a encore jamais servi.</summary>
    public double Preset { get; init; } = double.NaN;
    /// <summary>Un seul mod actif à la fois par groupe.</summary>
    public string? Group { get; init; }

    /// <summary>Choix proposés avec une action (arme à recevoir, suspect à faire apparaître…).</summary>
    public Func<GameContext?, IReadOnlyList<Option>>? Options { get; init; }

    public int IntervalMs { get; init; } = 120;
    internal Action<ModRun>? Tick { get; init; }
    internal Action<ModRun>? Off { get; init; }
    internal Func<ModRun, string?>? Run { get; init; }

    internal ModRun State { get; }
    internal long NextTick;
    internal bool WasActive;

    public Mod() => State = new ModRun(this);

    public event PropertyChangedEventHandler? PropertyChanged;
    void Raise(string name) => PropertyChanged?.Invoke(this, new(name));

    bool _enabled;
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            Raise(nameof(Enabled));
            Raise(nameof(IsActive));
        }
    }

    double _value = double.NaN, _last = double.NaN;
    public double Value
    {
        get => double.IsNaN(_value) ? Neutral : _value;
        set
        {
            double v = Math.Clamp(Math.Round(value / Step) * Step, Min, Max);
            v = Math.Round(v, 4);
            if (v == Value) return;
            _value = v;
            if (v != Neutral) _last = v;
            Raise(nameof(Value));
            Raise(nameof(ValueText));
            Raise(nameof(IsActive));
        }
    }

    public string ValueText => Rest is not null && Value == Neutral ? Rest : Unit switch
    {
        "×" => string.Create(Lang.Culture, $"×{Value:0.##}"),
        "" => Value.ToString("0.##", Lang.Culture),
        _ => string.Create(Lang.Culture, $"{Value:0.##} {T(Unit)}"),
    };

    string _choice = "";
    public string Choice
    {
        get => _choice;
        set
        {
            if (_choice == value || value is null) return;
            _choice = value;
            Raise(nameof(Choice));
        }
    }

    string _hotkey = "";
    /// <summary>Raccourci sous forme de texte (« Ctrl+F1 »), vide si aucun.</summary>
    public string Hotkey
    {
        get => _hotkey;
        set
        {
            if (_hotkey == value) return;
            _hotkey = value;
            Raise(nameof(Hotkey));
        }
    }

    bool _favorite;
    public bool Favorite
    {
        get => _favorite;
        set
        {
            if (_favorite == value) return;
            _favorite = value;
            Raise(nameof(Favorite));
        }
    }

    bool _ready;
    /// <summary>Les conditions sont réunies : le mod peut agir maintenant.</summary>
    public bool Ready
    {
        get => _ready;
        internal set
        {
            if (_ready == value) return;
            _ready = value;
            Raise(nameof(Ready));
        }
    }

    string? _blocked = N("Le jeu n'est pas lancé.");
    /// <summary>Pourquoi le mod ne peut pas agir maintenant (null s'il le peut).</summary>
    public string? Blocked
    {
        get => _blocked is null ? null : T(_blocked);
        internal set
        {
            if (_blocked == value) return;
            _blocked = value;
            Raise(nameof(Blocked));
        }
    }

    /// <summary>Sous-titre qui regroupe les mods d'une même page.</summary>
    public string Part { get => T(field); internal set; } = "";

    /// <summary>Un interrupteur allumé, ou un curseur déplacé de sa position neutre.</summary>
    public bool IsActive => Kind switch
    {
        ModKind.Toggle => Enabled,
        ModKind.Slider => Value != Neutral,
        _ => false,
    };

    /// <summary>Bascule : allume ou éteint un interrupteur, pose ou retire la dernière valeur d'un curseur.</summary>
    public void Switch()
    {
        if (Kind == ModKind.Toggle) Enabled = !Enabled;
        else if (Kind == ModKind.Slider)
            Value = IsActive ? Neutral : !double.IsNaN(_last) ? _last : !double.IsNaN(Preset) ? Preset : (Neutral + Max) / 2;
    }

    /// <summary>Remet le mod dans son état neutre.</summary>
    public void Reset()
    {
        if (Kind == ModKind.Toggle) Enabled = false;
        else if (Kind == ModKind.Slider) Value = Neutral;
    }
}
