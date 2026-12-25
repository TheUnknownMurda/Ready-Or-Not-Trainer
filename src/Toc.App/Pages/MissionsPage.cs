using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Toc.App.Controls;
using Toc.Core.Game;
using Toc.Core.Tools;

namespace Toc.App.Pages;

/// <summary>Lancer n'importe quelle mission en solo, puis agir sur celle en cours.</summary>
public sealed class MissionsPage : ScrollViewer
{
    readonly GameSession _session;
    readonly ToolSettings _settings;
    readonly StackPanel _cards = new();
    readonly TextBlock _state;
    readonly List<Button> _buttons = [];

    public MissionsPage(GameSession session, ToolSettings settings)
    {
        (_session, _settings) = (session, settings);
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Focusable = false;
        var page = new StackPanel { Margin = new(34, 24, 34, 40) };
        Content = page;
        page.Children.Add(new TextBlock { Text = T("Missions"), Style = Find("PageTitle") });
        page.Children.Add(new TextBlock { Text = T("Lance une mission en solo depuis le menu, le poste de police ou une autre mission."), Style = Find("Note"), FontSize = 13.5, Margin = new(0, 4, 0, 14) });

        var skip = new ToggleButton { Style = Find("Switch"), IsChecked = settings.SkipPlanning, Tag = "Ready" };
        skip.Click += (_, _) => settings.SkipPlanning = skip.IsChecked == true;
        System.Windows.Automation.AutomationProperties.SetName(skip, T("Passer l'écran de préparation"));
        page.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { skip, new TextBlock { Text = T("Passer l'écran de préparation et démarrer tout de suite"), FontSize = 13.5, Margin = new(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center } },
        });
        _state = new TextBlock { Style = Find("Note"), FontSize = 13.5, Foreground = Ui.Accent, Margin = new(0, 12, 0, 0) };
        page.Children.Add(_state);
        page.Children.Add(_cards);

        page.Children.Add(new TextBlock { Text = T("Mission en cours"), Style = Find("PageTitle"), FontSize = 22, Margin = new(0, 40, 0, 0) });
        string part = "";
        var rows = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
        SizeChanged += (_, _) => rows.Width = Math.Max(420, Math.Min(960, ActualWidth - 80));
        foreach (var m in session.Mods.All.Where(m => m.Section == Section.Mission))
        {
            if (m.Part != part)
            {
                part = m.Part;
                rows.Children.Add(new TextBlock { Text = part, Style = Find("PartTitle"), Margin = new(0, 18, 0, 3) });
            }
            rows.Children.Add(new ModRow(m, session));
        }
        page.Children.Add(rows);
        Fill();
        Refresh();
    }

    static Style Find(string key) => (Style)Application.Current.FindResource(key);

    public void Fill()
    {
        _cards.Children.Clear();
        _buttons.Clear();
        var missions = _settings.Missions.Count > 0 ? _settings.Missions : MissionLauncher.Defaults;
        foreach (var group in missions.GroupBy(m => m.Campaign))
        {
            bool owned = group.All(m => m.Owned);
            _cards.Children.Add(new TextBlock { Text = (group.Key.Length > 0 ? group.Key : T("Autres missions")) + (owned ? "" : T(" (extension non possédée)")), Style = Find("PartTitle"), Margin = new(0, 24, 0, 9) });
            var wrap = new WrapPanel { Margin = new(0, 0, -8, 0) };
            foreach (var m in group) wrap.Children.Add(Card(m));
            _cards.Children.Add(wrap);
        }
    }

    Button Card(MissionInfo m)
    {
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = m.Name, FontFamily = Ui.Head, FontSize = 15.5, TextTrimming = TextTrimming.CharacterEllipsis });
        string sub = m.Nickname.Length > 0 && !m.Nickname.Equals(m.Name, StringComparison.OrdinalIgnoreCase) ? m.Nickname : T(m.Mode);
        if (m.Mode != "Suspects barricadés") sub = T(m.Mode);
        text.Children.Add(new TextBlock { Text = sub, Style = Find("Note"), TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, Margin = new(0, 2, 0, 0) });
        var b = new Button
        {
            Content = text, Width = 236, Margin = new(0, 0, 8, 8), Padding = new(14, 9, 14, 11), HorizontalContentAlignment = HorizontalAlignment.Left,
            Background = Ui.Panel, BorderBrush = Ui.Line, Tag = m,
            ToolTip = m.Owned ? $"{T($"Lancer {m.Name}")}\n{sub}" : T("Cette mission fait partie d'une extension que tu ne possèdes pas."),
        };
        b.Click += (_, _) =>
        {
            _session.Post(g =>
            {
                if (g is null) return;
                _session.Launcher.Start(m, _settings.SkipPlanning);
                _session.Say(T($"Lancement : {m.Name}"));
            });
        };
        _buttons.Add(b);
        return b;
    }

    public void Refresh()
    {
        bool connected = _session.Link == Link.Connected, guest = _session.Snapshot is { Scene: Scene.Mission or Scene.Station, IsHost: false };
        _state.Text = !connected ? T("Lance d'abord le jeu : les missions deviennent cliquables une fois au menu principal.")
            : guest ? T("Seul l'hôte de la partie peut lancer une mission.")
            : _session.Launcher.Status;
        _state.Visibility = _state.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var b in _buttons) b.IsEnabled = connected && !guest && !_session.Launcher.Busy && ((MissionInfo)b.Tag).Owned;
    }
}
