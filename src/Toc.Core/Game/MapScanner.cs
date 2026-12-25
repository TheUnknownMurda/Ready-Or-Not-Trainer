using System.IO.Compression;
using Toc.Core.Unreal;

namespace Toc.Core.Game;

/// <summary>Case praticable du niveau : coordonnées en cases et hauteur du sol en centimètres.</summary>
public readonly record struct FloorCell(short X, short Y, short Z);

/// <summary>Plan d'un niveau, relevé case par case dans le maillage de navigation du jeu.</summary>
public sealed class MapPlan(string map)
{
    /// <summary>Côté d'une case en centimètres.</summary>
    public const double Cell = 40;

    readonly Lock _lock = new();
    readonly List<FloorCell> _cells = [];

    public string Map => map;
    public bool Complete { get; set; }
    public int Count { get { lock (_lock) return _cells.Count; } }

    public void Add(List<FloorCell> cells) { lock (_lock) _cells.AddRange(cells); }

    /// <summary>Cases ajoutées depuis la position <paramref name="from"/>.</summary>
    public FloorCell[] Since(int from) { lock (_lock) return from >= _cells.Count ? [] : [.. _cells.Skip(from)]; }

    public static MapPlan? Load(string file, string map)
    {
        try
        {
            if (!File.Exists(file)) return null;
            using var z = new BrotliStream(File.OpenRead(file), CompressionMode.Decompress);
            using var r = new BinaryReader(z);
            if (r.ReadInt32() != Magic) return null;
            int n = r.ReadInt32();
            if (n is <= 0 or > MapScanner.MaxCells) return null;
            var cells = new List<FloorCell>(n);
            for (int i = 0; i < n; i++) cells.Add(new(r.ReadInt16(), r.ReadInt16(), r.ReadInt16()));
            var plan = new MapPlan(map) { Complete = true };
            plan.Add(cells);
            return plan;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException) { return null; } // fichier abîmé : on relèvera le plan
    }

    public void Save(string file)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using var z = new BrotliStream(File.Create(file), CompressionLevel.Optimal);
            using var w = new BinaryWriter(z);
            var all = Since(0);
            w.Write(Magic);
            w.Write(all.Length);
            foreach (var c in all) { w.Write(c.X); w.Write(c.Y); w.Write(c.Z); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* le plan sera relevé de nouveau */ }
    }

    const int Magic = 0x31434F54; // « TOC1 »
}

/// <summary>
/// Relève le plan du niveau de proche en proche : part des portes et des personnages, puis demande au jeu
/// si chaque case voisine est praticable. Travaille par petits lots pour ne pas ralentir la partie.
/// </summary>
public sealed class MapScanner(string folder)
{
    public const int MaxCells = 500_000;
    const int Batch = 192;
    const double Climb = 55; // différence de hauteur acceptée entre deux cases

    readonly Queue<(int X, int Y, double Z)> _todo = new();
    readonly HashSet<(int X, int Y, int Z)> _seen = [];
    int _generation = -1;
    long _notBefore;
    bool _seeded;

    public MapPlan? Plan { get; internal set; }
    /// <summary>Le plan est en train d'être relevé.</summary>
    public bool Scanning => Plan is { Complete: false };

    string FileOf(string map) => Path.Combine(folder, map.ToLowerInvariant() + ".plan");

    public void Reset()
    {
        Plan = null;
        _todo.Clear();
        _seen.Clear();
        _seeded = false;
        _generation = -1;
    }

    /// <summary>Relève le plan de nouveau, sans tenir compte de la copie enregistrée.</summary>
    public void Redo(GameContext g)
    {
        Reset();
        _generation = g.Generation;
        Plan = new MapPlan(g.Map);
        try { File.Delete(FileOf(g.Map)); } catch (IOException) { }
    }

    public void Tick(GameContext g, long now)
    {
        if (g.Scene is not (Scene.Mission or Scene.Station) || !g.IsHost) return;
        if (_generation != g.Generation)
        {
            Reset();
            _generation = g.Generation;
            Plan = MapPlan.Load(FileOf(g.Map), g.Map) ?? new MapPlan(g.Map);
            _notBefore = now + 1500; // laisse le niveau finir de s'installer
        }
        if (Plan is null || Plan.Complete || now < _notBefore || !Settled(g)) return;
        if (!_seeded)
        {
            Seed(g);
            if (_todo.Count == 0) { _notBefore = now + 1500; return; }
            _seeded = true;
        }
        Step(g);
    }

    /// <summary>Avant la fin du chargement, il manque des portes et des morceaux du maillage.</summary>
    static bool Settled(GameContext g) =>
        g.HasPlayer && (g.Scene == Scene.Station || g.Playing || g.Planning && g.State.GetBool("bHasHostFinishedLoading"));

    /// <summary>Part des portes du niveau que le plan a rejointes.</summary>
    static double Reached(GameContext g, MapPlan plan)
    {
        var doors = g.State.List("AllDoors");
        if (doors.Count == 0) return 1;
        var cells = plan.Since(0).Select(c => (c.X, c.Y)).ToHashSet();
        return doors.Count(d =>
        {
            var p = GameContext.PositionOf(d);
            int x = (int)Math.Floor(p.X / MapPlan.Cell), y = (int)Math.Floor(p.Y / MapPlan.Cell);
            for (int dx = -3; dx <= 3; dx++)
                for (int dy = -3; dy <= 3; dy++)
                    if (cells.Contains(((short)(x + dx), (short)(y + dy)))) return true;
            return false;
        }) / (double)doors.Count;
    }

    void Seed(GameContext g)
    {
        void From(FVector p, double down)
        {
            for (int dx = -2; dx <= 2; dx++)
                for (int dy = -2; dy <= 2; dy++)
                    Push((int)Math.Floor(p.X / MapPlan.Cell) + dx, (int)Math.Floor(p.Y / MapPlan.Cell) + dy, p.Z - down);
        }
        foreach (var d in g.State.List("AllDoors")) From(GameContext.PositionOf(d), 0);
        foreach (var c in g.State.List("AllReadyOrNotCharacters")) From(GameContext.PositionOf(c), 90);
        if (g.HasPlayer) From(GameContext.PositionOf(g.Me), 90);
    }

    void Push(int x, int y, double z)
    {
        // deux étages au-dessus de la même case restent distincts ; tranche de 1,20 m avec recouvrement
        int layer = (int)Math.Floor(z / 120);
        if (Math.Abs(x) > short.MaxValue || Math.Abs(y) > short.MaxValue) return;
        if (_seen.Contains((x, y, layer)) || !_seen.Add((x, y, layer))) return;
        _todo.Enqueue((x, y, z));
    }

    void Step(GameContext g)
    {
        var nav = g.Default("NavigationSystemV1");
        var calls = new List<GameCall>(Batch);
        var asked = new List<(int X, int Y, double Z)>(Batch);
        var reach = new FVector(MapPlan.Cell * 0.5, MapPlan.Cell * 0.5, Climb);
        while (calls.Count < Batch && _todo.TryDequeue(out var c))
        {
            var at = new FVector((c.X + 0.5) * MapPlan.Cell, (c.Y + 0.5) * MapPlan.Cell, c.Z);
            var call = g.Make(nav, "K2_ProjectPointToNavigation", k => k.Set("WorldContextObject", g.World.Address).Set("Point", at).Set("QueryExtent", reach));
            if (call is null) return;
            calls.Add(call);
            asked.Add(c);
        }
        if (calls.Count > 0)
        {
            g.Execute(calls);
            var found = new List<FloorCell>(calls.Count);
            for (int i = 0; i < calls.Count; i++)
            {
                var c = asked[i];
                if (calls[i].Status is CallStatus.Timeout or CallStatus.Unavailable)
                {
                    _todo.Enqueue(c); // le jeu était occupé : on redemandera
                    continue;
                }
                if (!calls[i].Ok || !calls[i].ResultBool()) continue;
                double z = calls[i].Get<FVector>("ProjectedLocation").Z;
                if (!double.IsFinite(z) || Math.Abs(z) > short.MaxValue) continue;
                found.Add(new((short)c.X, (short)c.Y, (short)z));
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                        if (dx != 0 || dy != 0) Push(c.X + dx, c.Y + dy, z);
            }
            Plan!.Add(found);
        }
        if (_todo.Count > 0 && Plan!.Count < MaxCells) return;
        Plan!.Complete = true;
        // un relevé trop incomplet sert pour cette partie, mais on recommencera la prochaine fois
        if (Plan.Count > 200 && Reached(g, Plan) > 0.6) Plan.Save(FileOf(Plan.Map));
    }
}
