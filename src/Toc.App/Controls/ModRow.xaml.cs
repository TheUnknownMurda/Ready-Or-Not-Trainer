using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using Toc.Core.Game;

namespace Toc.App.Controls;

/// <summary>Une ligne de mod : favori, nom, aide, raccourci et commande (interrupteur, curseur ou bouton).</summary>
public partial class ModRow : UserControl
{
    readonly Mod _mod;
    readonly GameSession _session;
    readonly bool _compact;
    ToggleButton? _switch;
    Button? _button;
    Picker? _picker;

    /// <param name="compact">Version étroite, sans aide ni raccourci, pour la colonne à côté de la carte.</param>
    public ModRow(Mod mod, GameSession session, bool compact = false)
    {
        InitializeComponent();
        (_mod, _session, _compact) = (mod, session, compact);
        DataContext = mod;
        if (mod.Warning is not null && !compact) (Caution.Text, Caution.Visibility) = (mod.Warning, Visibility.Visible);
        if (compact)
        {
            Fav.Visibility = Help.Visibility = Keys.Visibility = Visibility.Collapsed;
            Frame.Padding = new(0, 6, 0, 7);
            Title.FontSize = 13;
            ToolTip = mod.Help;
        }
        Side.Children.Add(mod.Kind switch
        {
            ModKind.Toggle => BuildSwitch(),
            ModKind.Slider => BuildFader(),
            _ => BuildAction(),
        });
        Keys.Quiet = true;
        MouseEnter += (_, _) => Keys.Quiet = false;
        MouseLeave += (_, _) => Keys.Quiet = true;
        Loaded += (_, _) => { mod.PropertyChanged += OnChanged; Refresh(); };
        Unloaded += (_, _) => mod.PropertyChanged -= OnChanged;
    }

    UIElement BuildSwitch()
    {
        _switch = new ToggleButton { Style = (Style)FindResource("Switch"), HorizontalAlignment = HorizontalAlignment.Right };
        _switch.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(Mod.Enabled)));
        System.Windows.Automation.AutomationProperties.SetName(_switch, _mod.Name);
        return _switch;
    }

    UIElement BuildFader()
    {
        var fader = new Fader { Minimum = _mod.Min, Maximum = _mod.Max, Neutral = _mod.Neutral, Step = _mod.Step, Width = _compact ? 96 : 210 };
        fader.SetBinding(RangeBase.ValueProperty, new Binding(nameof(Mod.Value)) { Mode = BindingMode.TwoWay });
        fader.ToolTip = T("Double-clic pour revenir à la valeur du jeu");
        System.Windows.Automation.AutomationProperties.SetName(fader, _mod.Name);
        var value = new TextBlock { Width = _compact ? 48 : 62, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, FontFamily = Ui.Head, FontSize = _compact ? 13 : 15 };
        value.SetBinding(TextBlock.TextProperty, new Binding(nameof(Mod.ValueText)));
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { fader, value } };
    }

    UIElement BuildAction()
    {
        _button = new Button { Content = T("Lancer"), MinWidth = _compact ? 0 : 84, Padding = _compact ? new(10, 3, 10, 4) : new(14, 6, 14, 7) };
        System.Windows.Automation.AutomationProperties.SetName(_button, _mod.Name);
        _button.Click += async (_, _) =>
        {
            _button.IsEnabled = false;
            await _session.Run(_mod);
            Refresh();
        };
        if (_mod.Options is null || _compact) return _button;
        _picker = new Picker { Width = 230, Margin = new(0, 0, 10, 0) };
        _picker.SetBinding(Picker.SelectedProperty, new Binding(nameof(Mod.Choice)));
        FillOptions();
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { _picker, _button } };
    }

    /// <summary>Relit la liste de choix (nouvelles armes chargées avec le niveau).</summary>
    public async void FillOptions()
    {
        if (_picker is null || _mod.Options is null) return;
        var game = _session.Game;
        var options = game is null ? [] : await Task.Run(() =>
        {
            try { return _mod.Options(game); }
            catch { return []; } // le jeu s'est fermé pendant la lecture
        });
        _picker.Fill(options);
    }

    void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Mod.Ready) or nameof(Mod.Blocked) or nameof(Mod.IsActive)) Dispatcher.BeginInvoke(Refresh);
    }

    void Refresh()
    {
        bool waiting = !_mod.Ready;
        if (_switch is not null) _switch.Tag = _mod.Ready ? "Ready" : "Waiting";
        if (_button is not null) _button.IsEnabled = _mod.Ready;
        Title.Foreground = _mod.IsActive ? Ui.Accent : waiting && _mod.Kind == ModKind.Action ? Ui.Muted : Ui.Paper;
        string? why = _mod.Blocked;
        Frame.ToolTip = waiting && why is not null
            ? _mod.Kind == ModKind.Action ? why : _mod.IsActive ? T($"Armé. {why}") : T($"{why} Tu peux déjà l'allumer : il s'activera tout seul.")
            : _compact ? _mod.Help : null;
    }
}
