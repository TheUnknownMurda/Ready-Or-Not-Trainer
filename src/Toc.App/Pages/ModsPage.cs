using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Toc.App.Controls;
using Toc.Core.Game;
using Toc.Core.Tools;

namespace Toc.App.Pages;

/// <summary>Une page de mods : une section du menu, ou les résultats d'une recherche.</summary>
public sealed class ModsPage : ScrollViewer
{
    readonly GameSession _session;
    readonly StackPanel _list = new() { MaxWidth = 960, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(34, 24, 34, 40) };
    readonly List<ModRow> _rows = [];
    readonly Border _banner;
    readonly TextBlock _bannerText;
    readonly Button _bannerButton;

    public ModsPage(GameSession session, string title, string intro, IEnumerable<Mod> mods, bool showSections = false)
    {
        _session = session;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Focusable = false;
        Content = _list;
        // colonne à largeur fixe tant que la fenêtre le permet, sans dépasser sur une petite fenêtre
        SizeChanged += (_, _) => _list.Width = Math.Max(420, Math.Min(960, ActualWidth - 80));

        _list.Children.Add(new TextBlock { Text = title, Style = (Style)Application.Current.FindResource("PageTitle") });
        _list.Children.Add(new TextBlock { Text = intro, Style = Note, FontSize = 13.5, Margin = new(0, 4, 0, 0) });

        _bannerText = new TextBlock { FontSize = 13.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        _bannerButton = new Button { Content = T("Lancer Ready or Not"), Margin = new(16, 0, 0, 0) };
        _bannerButton.Click += (_, _) => GameInstall.Launch();
        DockPanel.SetDock(_bannerButton, Dock.Right);
        _banner = new Border
        {
            Background = Ui.Raised, BorderBrush = Ui.Accent, BorderThickness = new(3, 0, 0, 0), Padding = new(16, 11, 12, 11), Margin = new(0, 18, 0, 0),
            Child = new DockPanel { Children = { _bannerButton, _bannerText } },
        };
        _list.Children.Add(_banner);

        string part = "";
        foreach (var m in mods)
        {
            string head = showSections ? SectionName(m.Section) : m.Part;
            if (head != part)
            {
                part = head;
                _list.Children.Add(new TextBlock { Text = head, Style = (Style)Application.Current.FindResource("PartTitle"), Margin = new(0, 26, 0, 3) });
            }
            var row = new ModRow(m, session);
            _rows.Add(row);
            _list.Children.Add(row);
        }
        if (_rows.Count == 0)
            _list.Children.Add(new TextBlock { Text = T("Aucun mod ne correspond. Essaie un mot plus court, par exemple « balles », « porte » ou « temps »."), Style = Note, FontSize = 13.5, Margin = new(0, 26, 0, 0) });
        Refresh();
    }

    static Style Note => (Style)Application.Current.FindResource("Note");

    public void Add(UIElement element) => _list.Children.Add(element);
    public void Insert(UIElement element) => _list.Children.Insert(3, element);

    /// <summary>Relit l'état de la connexion pour le bandeau.</summary>
    public void Refresh()
    {
        (string? text, bool launch) = _session.Link switch
        {
            Link.NoGame => (T("Le jeu n'est pas lancé. Prépare tes mods : ils s'activeront dès que la partie commence."), true),
            Link.Starting => (T("Ready or Not démarre, connexion dans un instant."), false),
            Link.Denied => (T("Windows bloque l'accès au jeu. Relance TOC en administrateur depuis la carte."), false),
            _ when _session.Snapshot is { Scene: Scene.Mission or Scene.Station, IsHost: false } => (T("Tu es invité dans la partie d'un autre joueur : seuls l'image et les repères à l'écran sont disponibles."), false),
            _ => (null, false),
        };
        _banner.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        _bannerText.Text = text ?? "";
        _bannerButton.Visibility = launch ? Visibility.Visible : Visibility.Collapsed;
    }

    public void FillOptions() { foreach (var r in _rows) r.FillOptions(); }

    public static string SectionName(Section s) => T(s switch
    {
        Section.Operator => "Opérateur",
        Section.Arsenal => "Arsenal",
        Section.People => "Suspects et civils",
        Section.Squad => "Escouade",
        Section.Doors => "Portes et pièges",
        Section.Mission => "Mission",
        Section.Vision => "Vision",
        Section.World => "Monde et image",
        _ => "Difficulté",
    });

    public static string SectionIntro(Section s) => T(s switch
    {
        Section.Operator => "Tout ce qui touche à ton personnage.",
        Section.Arsenal => "Tes armes, tes munitions et ton équipement.",
        Section.People => "Agis sur tout le monde d'un coup. Pour une seule personne, clique dessus sur la carte.",
        Section.Squad => "Protège tes officiers et donne-leur des ordres de n'importe où.",
        Section.Doors => "Tout le bâtiment d'un coup. Pour une seule porte, clique dessus sur la carte.",
        Section.Mission => "La mission en cours.",
        Section.Vision => "Des repères dessinés par-dessus le jeu. Ils demandent un affichage en plein écran fenêtré.",
        Section.World => "Le temps qui passe, l'image et le confort.",
        _ => "Règle les suspects comme tu veux, sans toucher à la difficulté du jeu.",
    });

    /// <summary>Recherche par débuts de mots, sans tenir compte des accents ; à défaut, n'importe où dans le texte.</summary>
    public static List<Mod> Search(IEnumerable<Mod> mods, string text)
    {
        var words = Plain(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var all = mods.Select(m => (Mod: m, Name: Plain(m.Name), More: Plain($"{m.Keywords} {m.Help} {m.Part} {SectionName(m.Section)}"))).ToList();
        var found = all.Where(m => words.All(w => m.Name.Contains(" " + w) || m.More.Contains(" " + w))).ToList();
        if (found.Count == 0) found = all.Where(m => words.All(w => m.Name.Contains(w) || m.More.Contains(w))).ToList();
        // les sections où le nom correspond passent en premier
        return [.. found.Select(m => (m.Mod, Rank: words.All(w => m.Name.Contains(w)) ? 0 : 1)).GroupBy(m => m.Mod.Section)
            .OrderBy(g => g.Min(m => m.Rank)).ThenBy(g => g.Key).SelectMany(g => g.OrderBy(m => m.Rank).Select(m => m.Mod))];
    }

    static string Plain(string s)
    {
        var res = new System.Text.StringBuilder(" ");
        foreach (char c in s.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD))
            if (char.IsLetterOrDigit(c)) res.Append(c);
            else if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) res.Append(' ');
        return res.ToString();
    }
}
