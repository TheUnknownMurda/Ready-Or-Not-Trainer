using Toc.Core.Unreal;

namespace Toc.Core.Game;

public enum CharacterKind { Player, Suspect, Civilian, Squad, Other }
public enum PersonState { Free, Surrendered, KnockedOut, Arrested, Down, Dead }

/// <summary>Une personne du niveau, à un instant donné.</summary>
public sealed record Person(
    nint Address, CharacterKind Kind, string Label, string Weapon,
    FVector Position, double Yaw, double HalfHeight, double Radius,
    double Health, PersonState State, bool Alert, bool Reported)
{
    /// <summary>Adresse mémoire de la position, pour la relire à chaque image.</summary>
    public nint PositionAt { get; init; }
    /// <summary>Encore à traiter : ni menottée ni hors de combat.</summary>
    public bool Active => State is PersonState.Free or PersonState.Surrendered or PersonState.KnockedOut;
}

public sealed record DoorInfo(nint Address, FVector Position, double Yaw, double OpenAngle, bool Locked, bool Broken, bool Trapped);
public sealed record TrapInfo(nint Address, FVector Position, string Label, bool Live);
public sealed record EvidenceInfo(nint Address, FVector Position, string Label, bool Weapon);
public sealed record ObjectiveInfo(string Label, int Status);

/// <summary>Caméra du joueur, avec ce qu'il faut pour placer un point du monde à l'écran.</summary>
public readonly record struct CameraView(FVector Position, FRotator Rotation, double Fov, double Aspect, bool KeepVertical)
{
    /// <summary>
    /// Position à l'écran, de 0 à 1 dans chaque sens. Faux si le point est derrière la caméra.
    /// Reprend le calcul du moteur, y compris sur un écran ultra-large.
    /// </summary>
    public bool Project(FVector world, double viewAspect, out double x, out double y, out double depth)
    {
        double p = Rotation.Pitch * Math.PI / 180, w = Rotation.Yaw * Math.PI / 180, r = Rotation.Roll * Math.PI / 180;
        double cp = Math.Cos(p), sp = Math.Sin(p), cy = Math.Cos(w), sy = Math.Sin(w), cr = Math.Cos(r), sr = Math.Sin(r);
        var fwd = new FVector(cp * cy, cp * sy, sp);
        var right = new FVector(sr * sp * cy - cr * sy, sr * sp * sy + cr * cy, -sr * cp);
        var up = new FVector(-(cr * sp * cy + sr * sy), cy * sr - cr * sp * sy, cr * cp);
        var v = world - Position;
        depth = v.Dot(fwd);
        double tanX = Math.Tan(Math.Clamp(Fov, 1, 175) * Math.PI / 360);
        if (KeepVertical && Aspect > 0.1) tanX = tanX / Aspect * viewAspect;
        double d = Math.Max(depth, 1);
        x = 0.5 + v.Dot(right) / (d * tanX) / 2;
        y = 0.5 - v.Dot(up) / (d * tanX / viewAspect) / 2;
        return depth > 1;
    }
}

/// <summary>Photo de la partie, publiée dix fois par seconde pour la carte et les repères à l'écran.</summary>
public sealed record WorldSnapshot
{
    public static readonly WorldSnapshot Empty = new();

    public Scene Scene { get; init; }
    public string Map { get; init; } = "";
    public string Title { get; init; } = "";
    public int Generation { get; init; }
    public bool IsHost { get; init; }
    public bool Playing { get; init; }
    public bool Planning { get; init; }
    public double Elapsed { get; init; }

    public Person? Me { get; init; }
    public CameraView Camera { get; init; }
    public IReadOnlyList<Person> People { get; init; } = [];
    public IReadOnlyList<DoorInfo> Doors { get; init; } = [];
    public IReadOnlyList<TrapInfo> Traps { get; init; } = [];
    public IReadOnlyList<EvidenceInfo> Evidence { get; init; } = [];
    public IReadOnlyList<ObjectiveInfo> Objectives { get; init; } = [];

    public int Left(CharacterKind kind) => People.Count(p => p.Kind == kind && p.Active);
    public int Total(CharacterKind kind) => People.Count(p => p.Kind == kind);
    public int LiveTraps => Traps.Count(t => t.Live);
}

/// <summary>Construit les photos. Garde d'une fois sur l'autre ce qui ne change pas (noms, armes).</summary>
public sealed class SnapshotReader
{
    readonly Dictionary<nint, string> _labels = [], _items = [];
    readonly int[] _counts = new int[8];
    IReadOnlyList<DoorInfo> _doors = [];
    IReadOnlyList<TrapInfo> _traps = [];
    IReadOnlyList<EvidenceInfo> _evidence = [];
    IReadOnlyList<ObjectiveInfo> _objectives = [];
    long _nextDoors, _nextRest;
    string _title = "";

    public void Reset()
    {
        _labels.Clear();
        _items.Clear();
        Array.Clear(_counts);
        (_doors, _traps, _evidence, _objectives) = ([], [], [], []);
        (_nextDoors, _nextRest) = (0, 0);
        _title = "";
    }

    public WorldSnapshot Read(GameContext g, long now)
    {
        if (g.Scene is Scene.None or Scene.Loading or Scene.Menu)
            return new() { Scene = g.Scene, Map = g.Map, Generation = g.Generation, IsHost = g.IsHost };

        if (now >= _nextDoors)
        {
            _nextDoors = now + 400;
            _doors = [.. g.Doors().Select(Door)];
        }
        if (now >= _nextRest)
        {
            _nextRest = now + 1000;
            if (_title.Length == 0) _title = Title(g);
            _traps = g.Scene == Scene.Mission ? [.. ModCatalog.Traps(g).Select(Trap)] : [];
            _evidence = g.Playing ? [.. ModCatalog.Evidence(g).Select(Proof)] : [];
            _objectives = [.. g.State.List("MissionObjectives").Where(o => !o.GetBool("bHiddenObjective") || o.Get<byte>("ObjectiveStatus") == 1)
                .Select(o => new ObjectiveInfo(g.Text(o, "ObjectiveName"), o.Get<byte>("ObjectiveStatus"))).Where(o => o.Label.Length > 0)];
        }

        var hunting = g.Me.List("AITrackingMe").Select(c => c.Address).ToHashSet();
        var people = new List<Person>();
        foreach (var c in g.State.List("AllReadyOrNotCharacters"))
        {
            if (!c.IsLive || c == g.Me) continue;
            var kind = GameContext.KindOf(c);
            if (kind != CharacterKind.Other) people.Add(Read(c, kind, hunting));
        }

        return new()
        {
            Scene = g.Scene, Map = g.Map, Title = _title, Generation = g.Generation, IsHost = g.IsHost,
            Playing = g.Playing, Planning = g.Planning, Elapsed = g.State.Get<float>("TimeSinceMatchStarted"),
            Me = g.HasPlayer ? Read(g.Me, CharacterKind.Player, hunting) : null,
            Camera = Camera(g), People = people, Doors = _doors, Traps = _traps, Evidence = _evidence, Objectives = _objectives,
        };
    }

    public static CameraView Camera(GameContext g) =>
        new(g.CameraPosition, g.CameraRotation, g.Camera.Get<float>("CameraCachePrivate.POV.FOV"),
            g.Camera.Get<float>("CameraCachePrivate.POV.AspectRatio"), g.LocalPlayer.Get<byte>("AspectRatioAxisConstraint") == 0);

    Person Read(GameObject c, CharacterKind kind, HashSet<nint> hunting)
    {
        var root = c.Ref("RootComponent");
        var health = c.Ref("CharacterHealth");
        float max = health.Get<float>("MaxResource");
        var state = GameContext.IsDead(c) ? PersonState.Dead
            : GameContext.IsDown(c) ? PersonState.Down
            : c.GetBool("bArrestComplete") ? PersonState.Arrested
            : GameContext.IsKnockedOut(c) ? PersonState.KnockedOut
            : c.GetBool("bSurrendered") ? PersonState.Surrendered
            : PersonState.Free;
        double half = root.Get<float>("CapsuleHalfHeight"), radius = root.Get<float>("CapsuleRadius");
        bool alert = kind == CharacterKind.Suspect && state == PersonState.Free && hunting.Contains(c.Address);
        return new(c.Address, kind, Label(c, kind), kind == CharacterKind.Civilian ? "" : Weapon(c),
            root.Get<FVector>("RelativeLocation"), root.Get<FRotator>("RelativeRotation").Yaw,
            half > 0 ? half : 90, radius > 0 ? radius : 35,
            max > 0 ? Math.Clamp(health.Get<float>("Resource") / max, 0, 1) : 0, state, alert, c.GetBool("bHasBeenReported"))
        {
            PositionAt = root.AddressOf("RelativeLocation", out _),
        };
    }

    string Label(GameObject c, CharacterKind kind)
    {
        if (_labels.TryGetValue(c.Address, out string? s)) return s;
        if (kind == CharacterKind.Squad)
        {
            // Rouge et Bleu comme à la radio du jeu ; sinon simple numéro
            string team = c.Get<byte>("DefaultTeam") switch { 1 => "Rouge", 2 => "Bleu", _ => "Officier" };
            int n = _labels.Values.Count(l => l.StartsWith(team, StringComparison.Ordinal)) + 1;
            return _labels[c.Address] = $"{team} {n}";
        }
        int number = ++_counts[(int)kind];
        return _labels[c.Address] = kind switch
        {
            CharacterKind.Player => "Toi",
            CharacterKind.Suspect => $"Suspect {number}",
            CharacterKind.Civilian => $"Civil {number}",
            _ => $"Inconnu {number}",
        };
    }

    string Weapon(GameObject c)
    {
        var item = c.Ref("InventoryComp").Ref("LatestItemChangeRequest.ToItem");
        if (item.IsNull || !item.IsA("BaseWeapon")) return "";
        return ItemName(item);
    }

    string ItemName(GameObject item)
    {
        if (_items.TryGetValue(item.Address, out string? s)) return s;
        s = item.Str("ItemName");
        return _items[item.Address] = s.Length > 0 ? s : ModCatalog.Pretty(item.ClassName);
    }

    static DoorInfo Door(GameObject d)
    {
        var trap = d.Ref("AttachedTrap");
        return new(d.Address, GameContext.PositionOf(d), GameContext.YawOf(d), d.Get<float>("OpenCloseAmount"),
            d.GetBool("bLocked"), d.GetBool("bDoorBroken"), !trap.IsNull && trap.Get<byte>("TrapStatus") == 0);
    }

    static TrapInfo Trap(GameObject t)
    {
        string label = t.Get<byte>("TrapType") switch { 0 => "Alarme", 1 => "Flashbang", 2 => "Explosif", 3 => "Gaz toxique", _ => "Piège" };
        return new(t.Address, WorldPosition(t), label, t.Get<byte>("TrapStatus") == 0);
    }

    EvidenceInfo Proof(GameObject e)
    {
        bool weapon = e.IsA("BaseItem");
        string label = weapon ? ItemName(e) : e.Str("EvidenceName");
        return new(e.Address, WorldPosition(e), label.Length > 0 ? label : "Preuve", weapon);
    }

    /// <summary>Position dans le monde d'un objet éventuellement attaché à un autre (piège sur une porte).</summary>
    static FVector WorldPosition(GameObject actor)
    {
        var p = GameContext.PositionOf(actor);
        var c = actor.Ref("RootComponent");
        for (int i = 0; i < 6; i++)
        {
            c = c.Ref("AttachParent");
            if (c.IsNull) break;
            var r = c.Get<FRotator>("RelativeRotation");
            var s = c.Get<FVector>("RelativeScale3D");
            double yaw = r.Yaw * Math.PI / 180, x = p.X * s.X, y = p.Y * s.Y;
            p = c.Get<FVector>("RelativeLocation") + new FVector(x * Math.Cos(yaw) - y * Math.Sin(yaw), x * Math.Sin(yaw) + y * Math.Cos(yaw), p.Z * s.Z);
        }
        return p;
    }

    static string Title(GameContext g)
    {
        if (g.Scene == Scene.Station) return "Poste de police";
        string t = g.Text(g.World.Ref("PersistentLevel").Ref("LevelScriptActor"), "LevelData.FriendlyLevelName");
        return t.Length > 0 ? MissionLauncher.Readable(t) : MissionLauncher.Fallback(g.Map);
    }
}
