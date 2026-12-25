using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Toc.App.Controls;
using Toc.Core.Game;
using Toc.Core.Tools;

namespace Toc.App.Pages;

/// <summary>Accueil : la carte en direct, ce qu'il reste à faire, l'élément choisi et les favoris.</summary>
public partial class MapPage : UserControl
{
    readonly GameSession _session;
    readonly List<(Button Button, TextBlock Number, TextBlock Text, Func<WorldSnapshot, (string, string)> Read)> _counts = [];
    readonly Dictionary<TargetKind, int> _turn = [];
    WorldSnapshot _snap = WorldSnapshot.Empty;
    string _cardKey = "", _goalsKey = "";

    public MapPage(GameSession session)
    {
        InitializeComponent();
        _session = session;
        AddCount(TargetKind.Suspect, "M9,0.5 L17.5,9 L9,17.5 L0.5,9 Z", Ui.Suspect, s => (Of(s, CharacterKind.Suspect), T("suspects à traiter")));
        AddCount(TargetKind.Civilian, "M9,1 A8,8 0 1 0 9,17 A8,8 0 1 0 9,1", Ui.Civilian, s => (Of(s, CharacterKind.Civilian), T("civils à sécuriser")));
        AddCount(TargetKind.Trap, "M9,1 L17.5,16 H0.5 Z", Ui.Trap, s => ($"{s.LiveTraps}", T(s.LiveTraps == 1 ? "piège actif" : "pièges actifs")));
        AddCount(TargetKind.Evidence, "M2,2 H16 V16 H2 Z", null, s => ($"{s.Evidence.Count}", T(s.Evidence.Count == 1 ? "preuve à ramasser" : "preuves à ramasser")));

        Map.Picked += _ => ShowCard();
        Map.FloorsChanged += ShowFloors;
        Loaded += (_, _) => { foreach (var m in session.Mods.All) m.PropertyChanged += OnMod; ShowFavorites(); };
        Unloaded += (_, _) => { foreach (var m in session.Mods.All) m.PropertyChanged -= OnMod; };
        Update(session.Snapshot);
    }

    static string Of(WorldSnapshot s, CharacterKind k) => $"{s.Left(k)}/{s.Total(k)}";

    // ---- reste à faire ------------------------------------------------------------

    void AddCount(TargetKind kind, string shape, Brush? fill, Func<WorldSnapshot, (string, string)> read)
    {
        var mark = new Path { Data = Geometry.Parse(shape), Fill = fill, Stroke = fill ?? Ui.Paper, StrokeThickness = 1.6, Width = 18, Height = 18, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center };
        var number = new TextBlock { FontFamily = Ui.Head, FontSize = 25, Foreground = Ui.Paper, Width = 66, Margin = new(13, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var text = new TextBlock { Style = (Style)FindResource("Note"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { mark, number, text } };
        var button = new Button
        {
            Content = row, Style = (Style)FindResource("Quiet"), HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new(8, 3, 8, 4), Margin = new(-8, 0, 0, 0), ToolTip = T("Montrer le suivant sur la carte"),
        };
        button.Click += (_, _) => Next(kind);
        _counts.Add((button, number, text, read));
        Counts.Children.Add(button);
    }

    /// <summary>Chaque clic passe à l'élément suivant encore à traiter.</summary>
    void Next(TargetKind kind)
    {
        var list = kind switch
        {
            TargetKind.Suspect or TargetKind.Civilian => _snap.People
                .Where(p => p.Active && p.Kind == (kind == TargetKind.Suspect ? CharacterKind.Suspect : CharacterKind.Civilian))
                .Select(p => new MapTarget(kind, p.Address, p.Position)).ToList(),
            TargetKind.Trap => [.. _snap.Traps.Where(t => t.Live).Select(t => new MapTarget(kind, t.Address, t.Position))],
            _ => [.. _snap.Evidence.Select(e => new MapTarget(kind, e.Address, e.Position))],
        };
        if (list.Count == 0) return;
        int i = _turn[kind] = (_turn.GetValueOrDefault(kind, -1) + 1) % list.Count;
        Map.Select(list[i]);
    }

    // ---- mise à jour ----------------------------------------------------------------

    public void Update(WorldSnapshot s)
    {
        _snap = s;
        Map.Update(s, _session.Scanner.Plan);
        bool live = s.Scene is Scene.Mission or Scene.Station;
        Map.Visibility = live ? Visibility.Visible : Visibility.Hidden;
        FollowButton.Visibility = TurnButton.Visibility = live ? Visibility.Visible : Visibility.Collapsed;
        ((UIElement)FollowButton.Parent).Visibility = live ? Visibility.Visible : Visibility.Collapsed;
        ShowIdle(live);

        bool mission = s.Scene == Scene.Mission;
        foreach (var (button, number, text, read) in _counts)
        {
            (string n, string t) = mission ? read(s) : ("–", read(s).Item2);
            (number.Text, text.Text, button.IsEnabled) = (n, t, mission);
        }
        Scan.Text = !live ? "" : !s.IsHost ? T("Plan des murs disponible en solo ou chez l'hôte") : _session.Scanner.Scanning ? T("Relevé du plan en cours…") : "";
        FollowButton.BorderBrush = Map.Follow ? Ui.Accent : Ui.LineStrong;
        TurnButton.BorderBrush = Map.Turning ? Ui.Accent : Ui.LineStrong;
        ShowGoals(s);
        ShowCard();
    }

    void ShowIdle(bool live)
    {
        Idle.Visibility = live ? Visibility.Collapsed : Visibility.Visible;
        if (live) return;
        (IdleTitle.Text, IdleText.Text, string? button) = _session.Link switch
        {
            Link.NoGame => (T("Le jeu n'est pas lancé"), T("Choisis déjà tes mods : ils s'activeront tout seuls dès que la partie commence."), T("Lancer Ready or Not")),
            Link.Starting => (T("Ready or Not démarre"), T("La connexion se fait toute seule dans un instant."), null),
            Link.Denied => (T("Windows bloque l'accès au jeu"), T("Le jeu tourne en administrateur. TOC doit l'être aussi pour s'y connecter."), T("Relancer TOC en administrateur")),
            _ when _session.Launcher.Busy => (_session.Launcher.Status, "", null),
            _ when _snap.Scene == Scene.Menu => (T("Connecté au menu principal"), T("Lance une mission d'ici, sans passer par le poste de police."), T("Choisir une mission")),
            _ => (T("Chargement du niveau"), T("La carte s'affiche dès que tu es en place."), null),
        };
        IdleText.Visibility = IdleText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        IdleButton.Visibility = button is null ? Visibility.Collapsed : Visibility.Visible;
        IdleButton.Content = button;
    }

    void OnIdle(object sender, RoutedEventArgs e)
    {
        if (_session.Link == Link.Denied) App.RestartAsAdmin();
        else if (_session.Link == Link.NoGame) GameInstall.Launch();
        else ((MainWindow)Window.GetWindow(this)!).Open("missions");
    }

    void ShowGoals(WorldSnapshot s)
    {
        string key = string.Join("|", s.Objectives.Select(o => $"{o.Label}{o.Status}"));
        if (key == _goalsKey) return;
        _goalsKey = key;
        Goals.Children.Clear();
        if (s.Objectives.Count == 0) return;
        Goals.Children.Add(new TextBlock { Text = T("Objectifs"), Style = (Style)FindResource("PartTitle"), Margin = new(0, 0, 0, 5) });
        foreach (var o in s.Objectives)
        {
            var (mark, brush) = o.Status switch
            {
                1 => ("M1,6 L5,10 L12,1.5", Ui.Squad),
                2 => ("M2,2 L11,11 M11,2 L2,11", Ui.Suspect),
                _ => ("M6.5,1 A5.5,5.5 0 1 0 6.5,12 A5.5,5.5 0 1 0 6.5,1", Ui.LineStrong),
            };
            var row = new DockPanel { Margin = new(0, 4, 0, 4) };
            row.Children.Add(new Path { Data = Geometry.Parse(mark), Stroke = brush, StrokeThickness = 2, Width = 14, Height = 14, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Top, Margin = new(1, 2, 11, 0) });
            row.Children.Add(new TextBlock { Text = o.Label, TextWrapping = TextWrapping.Wrap, FontSize = 13, Foreground = o.Status == 1 ? Ui.Muted : Ui.Paper });
            Goals.Children.Add(row);
        }
    }

    // ---- élément choisi ---------------------------------------------------------------

    void ShowCard()
    {
        if (Map.Selected is not { } t)
        {
            Card.Visibility = Visibility.Collapsed;
            _cardKey = "";
            return;
        }
        var (title, text, brush) = Describe(t);
        Card.Visibility = Visibility.Visible;
        (CardTitle.Text, CardText.Text, CardTitle.Foreground) = (title, text, brush);
        var actions = MapActions.For(t, _snap);
        string key = $"{t.Address}|{string.Join("|", actions.Select(a => a.Label))}|{_snap.IsHost}";
        if (key == _cardKey) return;
        _cardKey = key;
        CardActions.Children.Clear();
        foreach (var a in actions)
        {
            var b = new Button { Content = a.Label, Margin = new(0, 0, 6, 6), Padding = new(12, 5, 12, 6), IsEnabled = _snap.IsHost };
            if (a.Main) b.Style = (Style)FindResource("Primary");
            b.Click += (_, _) =>
            {
                if (Map.Selected is not { } now) return;
                _session.Post(g => { if (g is { HasPlayer: true, IsHost: true }) _session.Say(a.Do(g, now)); });
                if (now.Kind == TargetKind.Ground) Map.Select(null);
            };
            CardActions.Children.Add(b);
        }
    }

    (string, string, Brush) Describe(MapTarget t)
    {
        double meters = _snap.Me is { } me ? (t.Position - me.Position).Length / 100 : 0;
        string far = T($"à {meters:0} m");
        switch (t.Kind)
        {
            case TargetKind.Door when _snap.Doors.FirstOrDefault(d => d.Address == t.Address) is { } d:
                string state = T(d.Broken ? "Défoncée" : Math.Abs(d.OpenAngle) > 5 ? "Ouverte" : d.Locked ? "Verrouillée" : "Fermée");
                return (T("Porte"), string.Join(", ", d.Trapped ? [state, T("piégée"), far] : [state, far]), d.Trapped ? Ui.Trap : Ui.Paper);
            case TargetKind.Trap when _snap.Traps.FirstOrDefault(x => x.Address == t.Address) is { } trap:
                return (trap.Label, T($"Piège actif, {far}"), Ui.Trap);
            case TargetKind.Evidence when _snap.Evidence.FirstOrDefault(x => x.Address == t.Address) is { } e:
                return (e.Label, $"{T(e.Weapon ? "Arme à sécuriser" : "Indice à ramasser")}, {far}", Ui.Paper);
            case TargetKind.Ground:
                return (T("Endroit choisi"), char.ToUpper(far[0]) + far[1..], Ui.Paper);
        }
        if (_snap.People.FirstOrDefault(p => p.Address == t.Address) is not { } who) return ("", "", Ui.Paper);
        string status = T(who.State switch
        {
            PersonState.Dead => "Mort",
            PersonState.Down => "Hors de combat",
            PersonState.Arrested => "Menotté",
            PersonState.Surrendered => "Se rend",
            PersonState.KnockedOut => "Assommé",
            _ => who.Alert ? "T'a repéré" : who.Kind == CharacterKind.Squad ? "En service" : "Libre",
        });
        var parts = new List<string> { status };
        if (who.Weapon.Length > 0 && who.State is PersonState.Free) parts.Add(who.Weapon);
        if (who.State is not PersonState.Dead) parts.Add(T($"santé {who.Health * 100:0} %"));
        if (!who.Active && who.Kind != CharacterKind.Squad) parts.Add(T(who.Reported ? "signalé" : "pas encore signalé"));
        parts.Add(far);
        return (who.Label, string.Join(", ", parts), who.Kind switch { CharacterKind.Suspect => Ui.Suspect, CharacterKind.Civilian => Ui.Civilian, _ => Ui.Squad });
    }

    void OnCloseCard(object sender, RoutedEventArgs e) => Map.Select(null);

    // ---- vue -------------------------------------------------------------------------

    void ShowFloors()
    {
        Floors.Children.Clear();
        if (Map.FloorCount < 2) return;
        Floors.Children.Add(Tab(T("Mon étage"), Map.PinnedFloor is null, () => Map.PinFloor(null)));
        for (int i = 0; i < Map.FloorCount; i++)
        {
            int f = i;
            Floors.Children.Add(Tab(T($"Niveau {i + 1}"), Map.PinnedFloor == i, () => Map.PinFloor(f), Map.PinnedFloor is null && Map.Floor == i));
        }

        Button Tab(string text, bool on, Action act, bool current = false)
        {
            var b = new Button { Content = text, Margin = new(0, 0, 4, 0), Padding = new(11, 4, 11, 5), Background = Ui.Panel, BorderBrush = on ? Ui.Accent : Ui.Line, Foreground = on || current ? Ui.Paper : Ui.Muted };
            b.Click += (_, _) => act();
            return b;
        }
    }

    void OnFollow(object sender, RoutedEventArgs e) { Map.SetFollow(!Map.Follow); Update(_snap); }
    void OnTurn(object sender, RoutedEventArgs e) { Map.SetTurning(!Map.Turning); Update(_snap); }
    void OnAll(object sender, RoutedEventArgs e) => Map.ShowAll();
    void OnRedo(object sender, RoutedEventArgs e) => _session.Post(g => { if (g is not null) _session.Scanner.Redo(g); });

    // ---- favoris ------------------------------------------------------------------------

    void OnMod(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Mod.Favorite)) Dispatcher.BeginInvoke(ShowFavorites);
    }

    void ShowFavorites()
    {
        Favorites.Children.Clear();
        foreach (var m in _session.Mods.All.Where(m => m.Favorite)) Favorites.Children.Add(new ModRow(m, _session, compact: true));
        NoFavorites.Visibility = Favorites.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
