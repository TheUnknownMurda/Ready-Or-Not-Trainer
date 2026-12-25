using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Toc.Core.Memory;
using Toc.Core.Native;
using Toc.Core.Unreal;

namespace Toc.Core.Game;

public enum Link { NoGame, Starting, Connected, Denied }

/// <summary>
/// Vie de la connexion au jeu : attend qu'il se lance, s'y attache, applique les mods soixante fois par seconde,
/// publie l'état de la mission, puis remet tout en place à la fermeture.
/// </summary>
public sealed partial class GameSession : IDisposable
{
    readonly Thread _thread;
    readonly AutoResetEvent _wake = new(false);
    readonly ConcurrentQueue<Action<GameContext?>> _jobs = new();
    readonly SnapshotReader _reader = new();
    volatile bool _quit;
    volatile WorldSnapshot _snapshot = WorldSnapshot.Empty;
    volatile GameContext? _game;
    GameProcess? _mem;
    long _nextSnapshot, _nextGuard, _indexAt;
    bool _wasPlaying, _missionsRead;

    public ModEngine Mods { get; } = new(ModCatalog.Build());
    public MissionLauncher Launcher { get; } = new();
    public MapScanner Scanner { get; }
    readonly AchievementGuard _achievements = new();

    /// <summary>Empêche le jeu de débloquer des succès Steam tant que l'outil est connecté.</summary>
    public bool ProtectAchievements { get => _protect; set => _protect = value; }
    volatile bool _protect = true;
    /// <summary>Faux si cette version du jeu ne permet pas cette protection. Connu une fois le jeu connecté.</summary>
    public bool CanProtectAchievements => _game is null || _achievements.Works;

    public Link Link { get; private set; } = Link.NoGame;
    public WorldSnapshot Snapshot => _snapshot;
    public GameContext? Game => _game;
    public nint GameWindow => _game?.Gate.Window ?? _stage;
    public bool GameInFront => _stage != 0 || GameWindow != 0 && Win32.GetForegroundWindow() == GameWindow;
    nint _stage;

    // Ces évènements partent du thread de la session.
    public event Action? LinkChanged;
    public event Action<WorldSnapshot>? SnapshotReady;
    /// <summary>Message destiné au joueur : résultat d'une action, erreur, changement d'état.</summary>
    public event Action<string>? Said;
    /// <summary>De nouvelles classes sont chargées : les listes d'objets et de personnages ont changé.</summary>
    public event Action? OptionsChanged;
    public event Action<List<MissionInfo>>? MissionsRead;
    /// <summary>Appelé à chaque tour quand le jeu est connecté (raccourcis clavier).</summary>
    public event Action? Polled;

    public GameSession(string dataFolder)
    {
        Scanner = new MapScanner(Path.Combine(dataFolder, "cartes"));
        _thread = new Thread(Loop) { IsBackground = true, Name = "TOC session", Priority = ThreadPriority.AboveNormal };
    }

    public void Start() => _thread.Start();

    // ---- demandes de l'interface --------------------------------------------

    /// <summary>Exécute une action du catalogue et rend le message à afficher.</summary>
    public Task<string> Run(Mod mod)
    {
        var done = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(g =>
        {
            string text = g is null ? T("Le jeu n'est pas lancé.") : Mods.Run(mod, g);
            Said?.Invoke(text);
            done.SetResult(text);
        });
        return done.Task;
    }

    /// <summary>Exécute du code sur le thread de la session ; reçoit null si le jeu n'est pas connecté.</summary>
    public void Post(Action<GameContext?> job)
    {
        _jobs.Enqueue(job);
        _wake.Set();
    }

    public void Say(string text) => Said?.Invoke(text);

    /// <summary>Caméra et positions relues à l'instant, pour des repères à l'écran sans retard.</summary>
    public CameraView ReadLive(WorldSnapshot s, FVector[] positions)
    {
        var g = _game;
        for (int i = 0; i < s.People.Count && i < positions.Length; i++)
        {
            var p = s.People[i];
            positions[i] = g is not null && p.PositionAt != 0 && g.Ue.Mem.TryRead<FVector>(p.PositionAt, out var now) && now.IsFinite && (now - p.Position).Length < 3000
                ? now : p.Position;
        }
        if (g is null) return s.Camera;
        var cam = SnapshotReader.Camera(g);
        return cam.Position.IsFinite && !cam.Position.IsZero ? cam : s.Camera;
    }

    /// <summary>Présente une partie inventée à l'interface, sans jeu ni thread : sert à contrôler les écrans.</summary>
    /// <param name="window">Fenêtre qui tient le rôle du jeu, pour la surcouche.</param>
    public void Simulate(Link link, WorldSnapshot snapshot, MapPlan? plan, nint window = 0)
    {
        (_snapshot, Scanner.Plan, _stage) = (snapshot, plan, window);
        Mods.Simulate(snapshot);
        SetLink(link);
        SnapshotReady?.Invoke(snapshot);
    }

    // ---- boucle ---------------------------------------------------------------

    void Loop()
    {
        while (!_quit)
        {
            int wait = 15;
            try
            {
                if (_game is null) wait = Connect() ? 0 : _heavy ? 3000 : 1000;
                else if (_mem is not { IsAlive: true })
                {
                    Disconnect(Link.NoGame);
                    Say(T("Le jeu s'est fermé."));
                }
                else Step(_game);
            }
            catch (Exception e)
            {
                Say(T($"Connexion interrompue : {e.Message}"));
                Disconnect(Link.Starting);
                wait = 1500;
            }
            if (_game is null)
                while (_jobs.TryDequeue(out var job)) job(null);
            if (wait > 0) _wake.WaitOne(wait);
        }
        if (_game is { } g && _mem is { IsAlive: true })
        {
            try
            {
                _achievements.Apply(g, false);
                if (g.Gate.Responsive(500)) Mods.StopAll(g);
            }
            catch { /* le jeu se ferme en même temps que l'outil */ }
        }
        _mem?.Dispose();
    }

    /// <summary>Le dernier essai de connexion a parcouru toute la mémoire du jeu : on laisse le jeu démarrer avant de recommencer.</summary>
    bool _heavy;

    bool Connect()
    {
        _heavy = false;
        GameProcess? mem;
        bool running;
        try { mem = GameProcess.TryAttach(out running); }
        catch (UnauthorizedAccessException)
        {
            SetLink(Link.Denied);
            return false;
        }
        if (mem is null)
        {
            SetLink(running ? Link.Starting : Link.NoGame);
            return false;
        }
        if (Win32.FindUnrealWindow(mem.Pid) == 0)
        {
            mem.Dispose(); // pas encore de fenêtre : inutile de chercher plus loin
            SetLink(Link.Starting);
            return false;
        }
        try
        {
            _heavy = true;
            var ue = new UeRuntime(mem);
            ue.Initialize();
            var gate = new GameGate(ue);
            if (!gate.Install()) throw new InvalidOperationException(gate.LastError);
            var g = new GameContext(ue, gate);
            g.Refresh();
            if (g.World.IsNull) throw new InvalidOperationException(T("Le jeu démarre."));
            g.Logged += Say;
            _mem = mem;
            _reader.Reset();
            Scanner.Reset();
            _achievements.Forget();
            _achievements.Apply(g, _protect);
            _missionsRead = false;
            _indexAt = Environment.TickCount64 + 1500;
            _game = g;
            TimeBeginPeriod(1);
            SetLink(Link.Connected);
            return true;
        }
        catch (InvalidOperationException)
        {
            mem.Dispose(); // le jeu est encore en train de démarrer
            SetLink(Link.Starting);
            return false;
        }
    }

    void Disconnect(Link link)
    {
        if (_game is not null) TimeEndPeriod(1);
        _game = null;
        _mem?.Dispose();
        _mem = null;
        Mods.Disconnected();
        Launcher.Cancel();
        Scanner.Reset();
        _reader.Reset();
        _snapshot = WorldSnapshot.Empty;
        SnapshotReady?.Invoke(_snapshot);
        SetLink(link);
    }

    void SetLink(Link link)
    {
        if (Link == link) return;
        Link = link;
        LinkChanged?.Invoke();
    }

    void Step(GameContext g)
    {
        long now = Environment.TickCount64;
        if (now >= _nextGuard)
        {
            _nextGuard = now + 200;
            _achievements.Apply(g, _protect);
        }
        // après un appel resté sans réponse, on attend que le jeu traite de nouveau ses messages
        if (now - g.Late < 4000 && !g.Gate.Responsive()) return;

        if (g.Refresh())
        {
            Mods.LevelChanged(g);
            _reader.Reset();
            _wasPlaying = false;
            _indexAt = now + 700;
        }
        if (g.Playing && !_wasPlaying)
        {
            _wasPlaying = true;
            _indexAt = now + 300; // les personnages et leurs armes viennent d'être créés
        }
        if (_indexAt != 0 && now >= _indexAt && g.Scene != Scene.Loading)
        {
            _indexAt = 0;
            g.Ue.ReindexTypes();
            OptionsChanged?.Invoke();
        }

        while (_jobs.TryDequeue(out var job)) job(g);
        Polled?.Invoke();
        Mods.Tick(g, now);
        Launcher.Tick(g);
        Scanner.Tick(g, now);

        if (!_missionsRead && _indexAt == 0 && g.Scene is Scene.Menu or Scene.Station && !Launcher.Busy)
        {
            _missionsRead = true;
            var list = MissionLauncher.Read(g);
            if (list.Count > 0) MissionsRead?.Invoke(list);
        }
        if (now >= _nextSnapshot)
        {
            _nextSnapshot = now + 100;
            _snapshot = _reader.Read(g, now);
            SnapshotReady?.Invoke(_snapshot);
        }
    }

    [LibraryImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    private static partial uint TimeBeginPeriod(uint ms);
    [LibraryImport("winmm.dll", EntryPoint = "timeEndPeriod")]
    private static partial uint TimeEndPeriod(uint ms);

    public void Dispose()
    {
        _quit = true;
        _wake.Set();
        if (_thread.IsAlive) _thread.Join(4000);
    }
}
