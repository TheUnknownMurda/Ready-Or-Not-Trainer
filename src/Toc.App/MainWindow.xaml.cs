using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shapes;
using Toc.App.Pages;
using Toc.Core.Game;
using Toc.Core.Tools;

namespace Toc.App;

/// <summary>Fenêtre principale : menu, recherche, état de la connexion et journal.</summary>
public partial class MainWindow : Window
{
    static readonly (string Key, string Icon, string Label, Section? Section)[] Entries =
    [
        ("map", "map", "Carte", null),
        ("missions", "mission", "Missions", Section.Mission),
        ("operator", "operator", "Opérateur", Section.Operator),
        ("arsenal", "arsenal", "Arsenal", Section.Arsenal),
        ("people", "people", "Suspects et civils", Section.People),
        ("squad", "squad", "Escouade", Section.Squad),
        ("doors", "doors", "Portes et pièges", Section.Doors),
        ("vision", "vision", "Vision", Section.Vision),
        ("world", "world", "Monde et image", Section.World),
        ("difficulty", "difficulty", "Difficulté", Section.Difficulty),
        ("paks", "paks", "Mods du jeu", null),
        ("saves", "saves", "Sauvegardes", null),
        ("settings", "settings", "Réglages", null),
    ];

    readonly GameSession _session;
    readonly ToolSettings _settings;
    readonly SaveBackups _backups;
    readonly Action _settingsChanged;
    readonly Dictionary<string, UIElement> _pages = [];
    readonly Dictionary<string, (RadioButton Button, TextBlock Badge)> _nav = [];
    readonly ObservableCollection<string> _journal = [];
    string _current = "map";
    bool _badgesDue;

    public MainWindow(GameSession session, ToolSettings settings, SaveBackups backups, Action settingsChanged)
    {
        InitializeComponent();
        (_session, _settings, _backups, _settingsChanged) = (session, settings, backups, settingsChanged);
        (Width, Height) = (Math.Max(settings.WindowWidth, MinWidth), Math.Max(settings.WindowHeight, MinHeight));
        Journal.ItemsSource = _journal;
        BuildMenu();
        Open("map");

        foreach (var m in session.Mods.All) m.PropertyChanged += OnMod;
        session.Said += text => Dispatcher.BeginInvoke(() => Write(text));
        session.LinkChanged += () => Dispatcher.BeginInvoke(OnLink);
        session.SnapshotReady += _ => Dispatcher.BeginInvoke(OnSnapshot, System.Windows.Threading.DispatcherPriority.Background);
        session.OptionsChanged += () => Dispatcher.BeginInvoke(() => { foreach (var p in _pages.Values.OfType<ModsPage>()) p.FillOptions(); });
        session.MissionsRead += list => Dispatcher.BeginInvoke(() =>
        {
            settings.Missions = list;
            settings.Save();
            if (_pages.GetValueOrDefault("missions") is MissionsPage p) { p.Fill(); p.Refresh(); }
        });
        StateChanged += (_, _) => Shell.Margin = WindowState == WindowState.Maximized ? new(7) : new(0);
        PreviewKeyDown += OnKey;
        OnLink();
        Badges();
    }

    // ---- menu -----------------------------------------------------------------------

    void BuildMenu()
    {
        foreach (var (key, icon, label, _) in Entries)
        {
            if (key is "missions" or "operator" or "paks") Menu.Children.Add(new Border { Height = 1, Background = Ui.Line, Margin = new(18, 7, 18, 7) });
            var badge = new TextBlock { FontFamily = Ui.Head, FontSize = 13, Foreground = Ui.Accent, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(badge, Dock.Right);
            var shape = new Path { Data = Ui.Icons[icon], StrokeThickness = 1.5, Width = 20, Height = 20, VerticalAlignment = VerticalAlignment.Center, StrokeLineJoin = System.Windows.Media.PenLineJoin.Round, StrokeStartLineCap = System.Windows.Media.PenLineCap.Round, StrokeEndLineCap = System.Windows.Media.PenLineCap.Round };
            var text = new TextBlock { Text = label, Margin = new(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var b = new RadioButton { Style = (Style)FindResource("Nav"), Content = new DockPanel { Children = { badge, new StackPanel { Orientation = Orientation.Horizontal, Children = { shape, text } } } } };
            shape.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding(nameof(Foreground)) { Source = b });
            text.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding(nameof(Foreground)) { Source = b });
            System.Windows.Automation.AutomationProperties.SetName(b, label);
            b.Checked += (_, _) => Open(key);
            _nav[key] = (b, badge);
            Menu.Children.Add(b);
        }
    }

    public void Open(string key)
    {
        _current = key;
        if (SearchBox.Text.Length > 0) SearchBox.Text = "";
        _nav[key].Button.IsChecked = true;
        if (!_pages.TryGetValue(key, out var page)) _pages[key] = page = Create(key);
        Host.Content = page;
        RefreshPage();
    }

    UIElement Create(string key) => key switch
    {
        "map" => new MapPage(_session),
        "missions" => new MissionsPage(_session, _settings),
        "paks" => new PaksPage(_session, _settings),
        "saves" => new SavesPage(_session, _backups),
        "settings" => new SettingsPage(_session, _settings, _settingsChanged),
        _ => SectionPage(Entries.First(e => e.Key == key).Section!.Value),
    };

    ModsPage SectionPage(Section s) => new(_session, ModsPage.SectionName(s), ModsPage.SectionIntro(s), _session.Mods.All.Where(m => m.Section == s));

    /// <summary>Nombre de mods actifs à côté de chaque section du menu.</summary>
    void Badges()
    {
        _badgesDue = false;
        int total = 0;
        foreach (var (key, _, _, section) in Entries)
        {
            if (section is null) continue;
            int n = _session.Mods.All.Count(m => m.Section == section && m.IsActive);
            total += n;
            _nav[key].Badge.Text = n > 0 ? $"{n}" : "";
        }
        Panic.IsEnabled = total > 0;
        Panic.Content = total > 0 ? $"Tout couper ({total})" : "Tout couper";
    }

    void OnMod(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not Mod mod) return;
        if (e.PropertyName == nameof(Mod.IsActive) && !_badgesDue)
        {
            _badgesDue = true;
            Dispatcher.BeginInvoke(Badges);
        }
        if (e.PropertyName == nameof(Mod.Hotkey) && mod.Hotkey.Length > 0)
            Dispatcher.BeginInvoke(() => FreeHotkey(mod));
        if (e.PropertyName is nameof(Mod.Hotkey) or nameof(Mod.Favorite)) Dispatcher.BeginInvoke(_settingsChanged);
    }

    /// <summary>Une touche ne sert qu'à un mod : le dernier choisi la garde.</summary>
    void FreeHotkey(Mod keep)
    {
        foreach (var m in _session.Mods.All)
        {
            if (m == keep || m.Hotkey != keep.Hotkey) continue;
            m.Hotkey = "";
            Write($"{keep.Hotkey} ne lance plus « {m.Name} »");
        }
        if (keep.Hotkey == _settings.MenuKey || keep.Hotkey == _settings.PanicKey) Write($"{keep.Hotkey} sert déjà au menu rapide ou à « Tout couper » (voir Réglages)");
    }

    // ---- état -----------------------------------------------------------------------

    void OnLink()
    {
        Dot.Fill = _session.Link switch { Link.Connected => Ui.Squad, Link.Starting => Ui.Accent, Link.Denied => Ui.Suspect, _ => Ui.LineStrong };
        OnSnapshot();
        foreach (var p in _pages.Values.OfType<ModsPage>()) p.Refresh();
        if (_session.Link == Link.Connected) Write("Connecté au jeu");
    }

    void OnSnapshot()
    {
        var s = _session.Snapshot;
        Status.Text = _session.Link switch
        {
            Link.NoGame => "Jeu fermé",
            Link.Starting => "Le jeu démarre…",
            Link.Denied => "Accès au jeu refusé par Windows",
            _ => s.Scene switch
            {
                Scene.Menu => _session.Launcher.Busy ? _session.Launcher.Status : "Menu principal",
                Scene.Station => _session.Launcher.Busy ? _session.Launcher.Status : "Poste de police",
                Scene.Mission => s.Title + (s.Playing ? $"   {TimeSpan.FromSeconds(Math.Max(0, s.Elapsed)):mm\\:ss}" : s.Planning ? "   préparation" : "") + (s.IsHost ? "" : "   invité"),
                _ => "Chargement…",
            },
        };
        RefreshPage();
    }

    void RefreshPage()
    {
        switch (Host.Content)
        {
            case MapPage m: m.Update(_session.Snapshot); break;
            case MissionsPage m: m.Refresh(); break;
            case ModsPage m: m.Refresh(); break;
        }
    }

    void Write(string text)
    {
        string line = $"{DateTime.Now:HH:mm:ss}   {text}";
        Last.Text = line;
        _journal.Insert(0, line);
        while (_journal.Count > 200) _journal.RemoveAt(_journal.Count - 1);
    }

    // ---- recherche ---------------------------------------------------------------------

    void OnSearch(object sender, TextChangedEventArgs e)
    {
        string q = SearchBox.Text.Trim();
        if (q.Length == 0) { if (_nav[_current].Button.IsChecked != true) Open(_current); return; }
        _nav[_current].Button.IsChecked = false;
        var found = ModsPage.Search(_session.Mods.All, q);
        Host.Content = new ModsPage(_session, "Recherche", found.Count switch { 0 => $"Rien pour « {q} »", 1 => $"1 mod pour « {q} »", _ => $"{found.Count} mods pour « {q} »" }, found, showSections: true);
    }

    void OnSearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        SearchBox.Text = "";
        Open(_current);
        e.Handled = true;
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.F || Keyboard.Modifiers != ModifierKeys.Control) return;
        SearchBox.Focus();
        SearchBox.SelectAll();
        e.Handled = true;
    }

    // ---- fenêtre -------------------------------------------------------------------------

    void OnPanic(object sender, RoutedEventArgs e) => App.StopEverything(_session);
    void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void OnMaximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void OnClose(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        if (WindowState == WindowState.Normal) (_settings.WindowWidth, _settings.WindowHeight) = (ActualWidth, ActualHeight);
        base.OnClosing(e);
    }
}
