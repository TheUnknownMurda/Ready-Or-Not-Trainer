namespace Toc.Core.Game;

/// <summary>Applique les mods actifs, remet les valeurs d'origine quand on les coupe.</summary>
public sealed class ModEngine
{
    public IReadOnlyList<Mod> All { get; }
    readonly Dictionary<string, Mod> _byId;
    readonly PatchBook _book = new();

    public ModEngine(IEnumerable<Mod> mods)
    {
        All = [.. mods];
        _byId = All.ToDictionary(m => m.Id);
        foreach (var m in All)
        {
            m.State.Patches = new PatchSet(_book);
            if (m.Group is not null) m.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Mod.IsActive) && m.IsActive) Alone(m); };
        }
    }

    void Alone(Mod mod)
    {
        foreach (var m in All)
            if (m != mod && m.Group == mod.Group) m.Reset();
    }

    public Mod? Find(string id) => _byId.GetValueOrDefault(id);

    public static bool Allowed(Mod m, GameContext g) => Blocker(m, g) is null;

    /// <summary>Pourquoi un mod ne peut pas agir maintenant (null s'il le peut), en français : Mod.Blocked le traduit.</summary>
    public static string? Blocker(Mod m, GameContext? g) => g is null ? Blocker(m, Scene.None, false, false) : Blocker(m, g.Scene, g.IsHost, g.HasPlayer);

    static string? Blocker(Mod m, Scene scene, bool host, bool player)
    {
        if (scene == Scene.None) return N("Le jeu n'est pas lancé.");
        if (scene == Scene.Loading) return N("Le jeu charge un niveau.");
        if (m.Needs.HasFlag(Needs.Mission) && scene != Scene.Mission) return N("Disponible en mission.");
        if (scene == Scene.Menu && (m.Needs & (Needs.Host | Needs.Player)) != 0) return N("Disponible en partie.");
        if (m.Needs.HasFlag(Needs.Host) && !host) return N("Réservé au solo ou à l'hôte de la partie.");
        if (m.Needs.HasFlag(Needs.Player) && !player) return N("Ton personnage n'est pas encore en jeu.");
        return null;
    }

    /// <summary>Met les mods dans l'état d'une partie inventée (aperçu de l'interface).</summary>
    internal void Simulate(WorldSnapshot s)
    {
        foreach (var m in All) m.Ready = (m.Blocked = Blocker(m, s.Scene, s.IsHost, s.Me is not null)) is null;
    }

    public void LevelChanged(GameContext g)
    {
        _book.Prune(g.Ue);
        foreach (var m in All)
        {
            m.State.Memo.Clear();
            m.NextTick = 0;
        }
    }

    /// <summary>Plus de jeu : rien à remettre en place.</summary>
    public void Disconnected()
    {
        foreach (var m in All)
        {
            m.Ready = false;
            m.Blocked = Blocker(m, null);
            m.State.Memo.Clear();
            m.NextTick = 0;
            m.WasActive = false;
        }
    }

    public void Tick(GameContext g, long nowMs)
    {
        // pendant un chargement, le jeu ne répond pas et les objets changent : on ne touche à rien
        if (g.Scene is Scene.None or Scene.Loading)
        {
            foreach (var m in All) (m.Ready, m.Blocked) = (false, Blocker(m, g));
            return;
        }
        foreach (var m in All)
        {
            m.Ready = Allowed(m, g);
            m.Blocked = m.Ready ? null : Blocker(m, g);
            m.State.Game = g;
            bool active = m.IsActive && m.Ready;
            if (!active)
            {
                if (m.WasActive) Stop(m, g);
                continue;
            }
            m.WasActive = true;
            if (m.Tick is null || nowMs < m.NextTick) continue;
            m.NextTick = nowMs + m.IntervalMs;
            try { m.Tick(m.State); }
            catch (Exception e) { g.Log(T($"{m.Name} : {e.Message}")); }
        }
    }

    static void Stop(Mod m, GameContext g)
    {
        m.WasActive = false;
        m.NextTick = 0;
        try
        {
            m.Off?.Invoke(m.State);
            m.State.Patches.Restore(g.Ue);
        }
        catch (Exception e) { g.Log(T($"{m.Name} : {e.Message}")); }
        m.State.Memo.Clear();
    }

    /// <summary>Remet tout le jeu dans son état d'origine (à la fermeture de l'outil).</summary>
    public void StopAll(GameContext g)
    {
        foreach (var m in All)
            if (m.WasActive) Stop(m, g);
    }

    /// <summary>Exécute une action et retourne le message à afficher.</summary>
    public string Run(Mod m, GameContext g)
    {
        if (Blocker(m, g) is { } why) return T(why);
        m.State.Game = g;
        try { return m.Run?.Invoke(m.State) ?? m.Name; }
        catch (Exception e)
        {
            g.Log(T($"{m.Name} : {e.Message}"));
            return T($"{m.Name} : échec");
        }
    }
}
