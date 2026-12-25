using System.Collections.Concurrent;
using Toc.Core.Unreal;

namespace Toc.Core.Game;

/// <summary>Où en est le joueur.</summary>
public enum Scene { None, Loading, Menu, Station, Mission }

/// <summary>
/// Racines de la partie en cours (monde, joueur, manager…) et appels de fonctions du jeu.
/// Relu à chaque tour de boucle : rien n'est gardé d'un niveau à l'autre.
/// </summary>
public sealed class GameContext(UeRuntime ue, GameGate gate)
{
    readonly HashSet<string> _banned = [];
    readonly ConcurrentDictionary<string, (long At, nint Address)> _singles = new();
    readonly ConcurrentDictionary<string, (long At, List<nint> Found)> _scans = new();
    GameObject _engine;
    (nint World, int Index, int Name) _stamp;

    public UeRuntime Ue => ue;
    public GameGate Gate => gate;

    public GameObject Engine => _engine;
    public GameObject World { get; private set; }
    public GameObject State { get; private set; }
    /// <summary>Présent uniquement en solo ou chez l'hôte.</summary>
    public GameObject Mode { get; private set; }
    public GameObject LocalPlayer { get; private set; }
    public GameObject Controller { get; private set; }
    public GameObject Camera { get; private set; }
    public GameObject Me { get; private set; }
    public GameObject Movement { get; private set; }
    public GameObject Health { get; private set; }
    public GameObject Inventory { get; private set; }

    public Scene Scene { get; private set; }
    public string Map { get; private set; } = "";
    public bool IsHost => !Mode.IsNull;
    public bool HasPlayer => !Me.IsNull;
    /// <summary>La mission est lancée (après l'écran de préparation).</summary>
    public bool Playing { get; private set; }
    public bool Planning { get; private set; }
    /// <summary>Change à chaque nouveau niveau.</summary>
    public int Generation { get; private set; }

    /// <summary>Variables d'affichage modifiées : valeur d'origine et valeur imposée (gardées d'un niveau à l'autre).</summary>
    public Dictionary<string, (float Original, float Current)> Variables { get; } = [];

    /// <summary>Dernière fois que le jeu n'a pas répondu à temps (chargement, fenêtre bloquée).</summary>
    public long Late { get; private set; }

    public event Action<string>? Logged;
    public void Log(string text) => Logged?.Invoke(text);

    public GameObject O(nint address) => new(ue, address);
    public GameObject Default(string cls) => O(ue.DefaultObject(cls));

    /// <summary>Objet unique d'une classe (gestionnaire, sous-système), retrouvé une fois par niveau.</summary>
    public GameObject First(string cls)
    {
        long now = Environment.TickCount64;
        if (_singles.TryGetValue(cls, out var hit))
        {
            if (hit.Address != 0 && ue.IsLive(hit.Address)) return O(hit.Address);
            if (hit.Address == 0 && now - hit.At < 4000) return O(0); // parcourir tous les objets coûte cher
        }
        nint a = ue.FindObjects(cls).FirstOrDefault();
        _singles[cls] = (now, a);
        return O(a);
    }

    /// <summary>
    /// Tous les objets d'une classe. Le parcours complet est long (environ 100 ms) : sans <paramref name="fresh"/>,
    /// la dernière liste est rendue tout de suite et rafraîchie en arrière-plan.
    /// </summary>
    public List<GameObject> Scan(string cls, bool fresh = false, int maxAgeMs = 12000)
    {
        long now = Environment.TickCount64;
        bool known = _scans.TryGetValue(cls, out var s);
        if (fresh) _scans[cls] = s = (now, ue.FindObjects(cls));
        else if (!known || now - s.At > maxAgeMs)
        {
            _scans[cls] = (now, s.Found ?? []);
            int generation = Generation;
            Task.Run(() =>
            {
                try
                {
                    var found = ue.FindObjects(cls);
                    if (generation == Generation) _scans[cls] = (Environment.TickCount64, found);
                }
                catch { /* le jeu s'est fermé pendant la lecture */ }
            });
        }
        return s.Found is null ? [] : [.. s.Found.Where(ue.IsLive).Select(O)];
    }

    public nint ClassAddress(string name) => ue.FindClass(name)?.Address ?? 0;

    /// <summary>Relit les racines. Retourne vrai si le niveau a changé.</summary>
    public bool Refresh()
    {
        if (_engine.IsNull) _engine = First("GameEngine");
        if (_engine.IsNull) return false;
        World = _engine.Ref("GameViewport").Ref("World");
        State = World.Ref("GameState");
        Mode = World.Ref("AuthorityGameMode");
        var instance = _engine.Ref("GameInstance");
        LocalPlayer = instance.List("LocalPlayers").FirstOrDefault();
        if (LocalPlayer.Ue is null) LocalPlayer = O(0);
        Controller = LocalPlayer.Ref("PlayerController");
        Camera = Controller.Ref("PlayerCameraManager");
        var pawn = Controller.Ref("Pawn");
        Me = pawn.IsA("PlayerCharacter") ? pawn : O(0);
        Movement = Me.Ref("CharacterMovement");
        Health = Me.Ref("CharacterHealth");
        Inventory = Me.Ref("InventoryComp");

        var h = World.IsNull ? default : ue.Header(World.Address);
        var stamp = (World.Address, h.Index, h.NameIndex);
        bool changed = stamp != _stamp;
        if (changed)
        {
            _stamp = stamp;
            Generation++;
            Map = World.IsNull ? "" : World.Name;
            _singles.Clear();
            _scans.Clear();
            _texts.Clear();
        }

        Scene = FindScene();
        Planning = Scene == Scene.Mission && State.GetBool("bInPlanningMenu");
        Playing = Scene == Scene.Mission && State.Get<byte>("MatchState") == 2;
        return changed;
    }

    Scene FindScene()
    {
        if (World.IsNull || State.IsNull || Map == "TransitionMap") return Scene.Loading;
        string s = State.ClassName;
        if (Map.Contains("Menu", StringComparison.OrdinalIgnoreCase) || !State.IsA("ReadyOrNotGameState")) return Scene.Menu;
        if (s.Contains("Lobby", StringComparison.Ordinal)) return Scene.Station;
        return Scene.Mission;
    }

    // ---- personnages ------------------------------------------------------

    public static CharacterKind KindOf(GameObject c)
    {
        var k = c.Class;
        if (k is null) return CharacterKind.Other;
        if (k.IsA("PlayerCharacter")) return CharacterKind.Player;
        if (k.IsA("TrailerSWATCharacter")) return CharacterKind.Other;
        if (k.IsA("SWATCharacter")) return CharacterKind.Squad;
        return c.Get<byte>("DefaultTeam") switch
        {
            3 => CharacterKind.Suspect,
            4 => CharacterKind.Civilian,
            _ when k.IsA("SuspectCharacter") || k.Name.Contains("Suspect") => CharacterKind.Suspect,
            _ when k.IsA("CivilianCharacter") || k.Name.Contains("Civilian") => CharacterKind.Civilian,
            _ => CharacterKind.Other,
        };
    }

    public List<GameObject> Characters(CharacterKind kind) =>
        [.. State.List("AllReadyOrNotCharacters").Where(c => c.IsLive && KindOf(c) == kind)];

    HashSet<nint> _passages = [];
    (int Generation, int Count, bool Playing) _doorsRead;

    /// <summary>Portes qui ont un battant : le jeu range aussi les simples passages dans la même liste.</summary>
    public List<GameObject> Doors()
    {
        var all = State.List("AllDoors").Where(d => d.IsLive).ToList();
        var now = (Generation, all.Count, Playing);
        if (now != _doorsRead)
        {
            var calls = all.Select(d => Make(d, "IsDoorwayOnly")).OfType<GameCall>().ToList();
            Execute(calls);
            _passages = [.. calls.Where(c => c.Ok && c.ResultBool()).Select(c => c.Object)];
            if (calls.All(c => c.Ok)) _doorsRead = now;
        }
        return [.. all.Where(d => !_passages.Contains(d.Address))];
    }

    public List<GameObject> Suspects() => Characters(CharacterKind.Suspect);
    public List<GameObject> Civilians() => Characters(CharacterKind.Civilian);
    public List<GameObject> Squad() => Characters(CharacterKind.Squad);

    /// <summary>Mort, même quand le jeu a vidé la santé sans changer l'état.</summary>
    public static bool IsDead(GameObject c)
    {
        var health = c.Ref("CharacterHealth");
        byte status = health.Get<byte>("HealthStatus");
        return status == 4 || status < 2 && !health.IsNull && health.Get<float>("Resource") <= 0;
    }
    /// <summary>À terre, inconscient ou mort.</summary>
    public static bool IsDown(GameObject c) => c.Ref("CharacterHealth").Get<byte>("HealthStatus") is 2 or 3 || IsDead(c);
    public static bool IsArrested(GameObject c) => c.GetBool("bArrestComplete");
    /// <summary>Au sol pour un moment : il se relèvera s'il n'est pas menotté.</summary>
    public static bool IsKnockedOut(GameObject c) => c.GetBool("bIsKnockedOut");
    /// <summary>Libre et vivant, même assommé : encore à traiter.</summary>
    public static bool IsActive(GameObject c) => !IsDown(c) && !IsArrested(c);

    public static FVector PositionOf(GameObject actor) => actor.Ref("RootComponent").Get<FVector>("RelativeLocation");
    public static double YawOf(GameObject actor) => actor.Ref("RootComponent").Get<FRotator>("RelativeRotation").Yaw;

    public FVector CameraPosition => Camera.Get<FVector>("CameraCachePrivate.POV.Location");
    public FRotator CameraRotation => Camera.Get<FRotator>("CameraCachePrivate.POV.Rotation");

    readonly ConcurrentDictionary<nint, string> _texts = new();

    /// <summary>
    /// Texte affiché d'une FText. On le demande au jeu : sa forme en mémoire dépend de la façon dont il a été construit.
    /// </summary>
    public string Text(byte[]? text)
    {
        nint data = text is { Length: >= 8 } ? BitConverter.ToInt64(text) is var d ? (nint)d : 0 : 0;
        if (data == 0) return "";
        if (_texts.TryGetValue(data, out var known)) return known;
        if (Do(Default("KismetTextLibrary"), "Conv_TextToString", k => k.SetRaw("InText", text)) is not { Ok: true } c) return "";
        var s = c.Result<TArrayHeader>();
        return _texts[data] = ue.Mem.ReadChars(s.Data, s.Num, 4096);
    }

    public string Text(GameObject o, string path) =>
        o.AddressOf(path, out var p) is var at && at != 0 && p!.Type == "TextProperty" ? Text(ue.Mem.ReadBytes(at, p.TotalSize)) : "";

    // ---- appels -----------------------------------------------------------

    /// <summary>
    /// Prépare un appel. Retourne null si la fonction n'existe pas dans cette version du jeu
    /// ou si elle a déjà provoqué une erreur interne.
    /// </summary>
    public GameCall? Make(GameObject target, string function, Action<GameCall>? args = null)
    {
        var c = target.Call(function);
        if (c is null || _banned.Contains(c.Function.Name)) return null;
        try { args?.Invoke(c); }
        catch (ArgumentException e)
        {
            Log(T($"{function} : {e.Message}"));
            return null;
        }
        return c;
    }

    public GameCall? Do(GameObject target, string function, Action<GameCall>? args = null)
    {
        var c = Make(target, function, args);
        if (c is null) return null;
        Execute([c]);
        return c;
    }

    /// <summary>Exécute plusieurs appels d'un coup et retourne le nombre de réussites.</summary>
    public int Execute(IReadOnlyList<GameCall> calls)
    {
        if (calls.Count == 0) return 0;
        gate.Execute(calls, 1500);
        int ok = 0;
        foreach (var c in calls)
        {
            if (c.Ok) ok++;
            else if (c.Status == CallStatus.Timeout) Late = Environment.TickCount64;
            else if (c.Status == CallStatus.Faulted && _banned.Add(c.Function.Name))
                Log(T($"{c.Function.Name} a échoué dans le jeu : fonction bloquée jusqu'au prochain démarrage."));
        }
        return ok;
    }

    /// <summary>Même fonction sur plusieurs objets.</summary>
    public int DoAll(IEnumerable<GameObject> targets, string function, Action<GameCall, GameObject>? args = null)
    {
        var calls = new List<GameCall>();
        foreach (var t in targets)
            if (Make(t, function, args is null ? null : k => args(k, t)) is { } c) calls.Add(c);
        return Execute(calls);
    }

    public void Console(string command) =>
        Do(Default("KismetSystemLibrary"), "ExecuteConsoleCommand", k => k
            .Set("WorldContextObject", World.Address).Set("Command", command).Set("SpecificPlayer", Controller.Address));

    public float ConsoleVariable(string name) =>
        Do(Default("KismetSystemLibrary"), "GetConsoleVariableFloatValue", k => k.Set("VariableName", name))?.Result<float>() ?? 0;

    public bool Teleport(GameObject actor, FVector position, double? yaw = null) =>
        Do(actor, "K2_TeleportTo", k => k.Set("DestLocation", position)
            .Set("DestRotation", new FRotator(0, yaw ?? YawOf(actor), 0)))?.ResultBool() ?? false;
}
