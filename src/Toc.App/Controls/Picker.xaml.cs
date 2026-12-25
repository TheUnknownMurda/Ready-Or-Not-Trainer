using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Toc.Core.Game;

namespace Toc.App.Controls;

/// <summary>Liste déroulante avec filtre, pour les longues listes d'armes et de personnages.</summary>
public partial class Picker : UserControl
{
    public static readonly DependencyProperty SelectedProperty = DependencyProperty.Register(nameof(Selected), typeof(string), typeof(Picker),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (o, _) => ((Picker)o).Show()));

    IReadOnlyList<Option> _all = [];
    /// <summary>Texte affiché quand la liste est vide.</summary>
    public string EmptyText { get; set; } = T("Liste disponible en mission");

    public string Selected { get => (string)GetValue(SelectedProperty); set => SetValue(SelectedProperty, value); }

    public Picker()
    {
        InitializeComponent();
        Show();
    }

    public void Fill(IReadOnlyList<Option> options)
    {
        _all = options;
        if (options.Count > 0 && options.All(o => o.Id != Selected)) SetCurrentValue(SelectedProperty, "");
        Show();
    }

    void Show()
    {
        var chosen = _all.FirstOrDefault(o => o.Id == Selected);
        Label.Text = chosen?.Label ?? (_all.Count == 0 ? EmptyText : T("Choisir…"));
        Label.Foreground = chosen is null ? Ui.Muted : Ui.Paper;
        Open.IsEnabled = _all.Count > 0;
    }

    void OnOpen(object sender, RoutedEventArgs e)
    {
        Filter.Text = "";
        Refresh();
        Pop.IsOpen = true;
        Filter.Dispatcher.BeginInvoke(() => Filter.Focus());
    }

    void OnFilter(object sender, TextChangedEventArgs e) => Refresh();

    void Refresh()
    {
        string f = Filter.Text.Trim();
        var compare = CultureInfo.CurrentCulture.CompareInfo;
        Items.ItemsSource = f.Length == 0 ? _all
            : _all.Where(o => compare.IndexOf(o.Label, f, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0).ToList();
        Items.SelectedItem = _all.FirstOrDefault(o => o.Id == Selected);
        if (Items.SelectedItem is not null) Items.ScrollIntoView(Items.SelectedItem);
    }

    void Take()
    {
        if (Items.SelectedItem is not Option o) return;
        SetCurrentValue(SelectedProperty, o.Id);
        Pop.IsOpen = false;
        Open.Focus();
    }

    void OnPick(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(Items, (DependencyObject)e.OriginalSource) is ListBoxItem) Take();
    }

    void OnFilterKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down && Items.Items.Count > 0)
        {
            Items.SelectedIndex = Math.Max(Items.SelectedIndex, 0);
            (Items.ItemContainerGenerator.ContainerFromIndex(Items.SelectedIndex) as ListBoxItem)?.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && Items.Items.Count > 0)
        {
            Items.SelectedIndex = Math.Max(Items.SelectedIndex, 0);
            Take();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape) { Pop.IsOpen = false; e.Handled = true; }
    }

    void OnListKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { Take(); e.Handled = true; }
        else if (e.Key == Key.Escape) { Pop.IsOpen = false; e.Handled = true; }
    }
}
