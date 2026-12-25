using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;
using Toc.Core.Game;
using Toc.Core.Memory;
using Toc.Core.Tools;

namespace Toc.App.Pages;

/// <summary>Base des pages de fichiers : titre, texte, puis une liste de lignes.</summary>
public abstract class FilesPage : ScrollViewer
{
    protected readonly StackPanel Body = new() { Margin = new(34, 24, 34, 40), HorizontalAlignment = HorizontalAlignment.Left };
    protected readonly StackPanel Rows = new() { Margin = new(0, 16, 0, 0) };

    protected FilesPage(string title, string intro)
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Focusable = false;
        Background = System.Windows.Media.Brushes.Transparent;
        Content = Body;
        SizeChanged += (_, _) => Body.Width = Math.Max(420, Math.Min(960, ActualWidth - 80));
        Body.Children.Add(new TextBlock { Text = title, Style = Find("PageTitle") });
        Body.Children.Add(new TextBlock { Text = intro, Style = Find("Note"), FontSize = 13.5, Margin = new(0, 4, 0, 16) });
    }

    protected static Style Find(string key) => (Style)Application.Current.FindResource(key);

    protected static Button Command(string text, Action act, bool main = false)
    {
        var b = new Button { Content = text, Margin = new(0, 0, 8, 0) };
        if (main) b.Style = Find("Primary");
        b.Click += (_, _) => act();
        return b;
    }

    protected static Border Row(string title, object detail, params UIElement[] controls)
    {
        var side = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var c in controls) side.Children.Add(c);
        DockPanel.SetDock(side, Dock.Right);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 16, 0) };
        text.Children.Add(new TextBlock { Text = title, FontSize = 14.5, TextTrimming = TextTrimming.CharacterEllipsis });
        var note = detail as TextBlock ?? new TextBlock { Text = $"{detail}", Style = Find("Note") };
        note.Margin = new(0, 2, 0, 0);
        text.Children.Add(note);
        return new Border { Child = new DockPanel { Children = { side, text } }, BorderBrush = Ui.Line, BorderThickness = new(0, 0, 0, 1), Padding = new(0, 10, 4, 11) };
    }

    protected static string Size(long bytes) => bytes >= 1 << 30 ? T($"{bytes / (double)(1 << 30):0.0} Go") : bytes >= 1 << 20 ? T($"{bytes / (double)(1 << 20):0.#} Mo") : T($"{Math.Max(1, bytes >> 10)} Ko");

    protected static void Explore(string folder)
    {
        if (Directory.Exists(folder)) Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
    }

    public abstract void Refresh();
}

/// <summary>Mods .pak de la communauté : installer, activer, désactiver, retirer.</summary>
public sealed class PaksPage : FilesPage
{
    readonly GameSession _session;
    readonly ToolSettings _settings;
    readonly TextBlock _state;

    public PaksPage(GameSession session, ToolSettings settings) : base(T("Mods du jeu (.pak)"),
        T("Les mods de la communauté qui ajoutent armes, tenues, sons ou cartes. Glisse un .pak, un .zip, un .7z ou un .rar sur cette page pour l'installer. Le jeu doit être fermé."))
    {
        (_session, _settings) = (session, settings);
        Body.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { Command(T("Installer un mod…"), Browse, true), Command(T("Ouvrir le dossier des mods"), () => { if (Manager is { } m) Explore(Directory.Exists(m.ModsFolder) ? m.ModsFolder : m.PaksFolder); }) },
        });
        _state = new TextBlock { Style = Find("Note"), FontSize = 13.5, Foreground = Ui.Accent, Margin = new(0, 14, 0, 0) };
        Body.Children.Add(_state);
        Body.Children.Add(Rows);
        AllowDrop = true;
        DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        Drop += (_, e) => { if (e.Data.GetData(DataFormats.FileDrop) is string[] files) Install(files); };
        IsVisibleChanged += (_, _) => { if (IsVisible) Refresh(); };
    }

    PakManager? Manager => GameInstall.IsGame(_settings.GameFolder) ? new(_settings.GameFolder) : null;

    void Browse()
    {
        var d = new OpenFileDialog { Title = T("Choisir des mods"), Filter = "Mods (.pak, .zip, .7z, .rar)|*.pak;*.zip;*.7z;*.rar", Multiselect = true };
        if (d.ShowDialog() == true) Install(d.FileNames);
    }

    async void Install(string[] files)
    {
        if (Manager is not { } m || Busy()) return;
        _state.Text = T("Installation…");
        var (count, problems) = await Task.Run(() => m.Install(files));
        Refresh();
        _state.Text = string.Join("\n", problems.Prepend(count switch { 0 => "", 1 => T("Mod installé."), _ => T($"{count} mods installés.") }).Where(s => s.Length > 0));
        if (count > 0) _session.Say(count == 1 ? T("Mod installé") : T($"{count} mods installés"));
    }

    bool Busy()
    {
        if (GameProcess.FindProcess() is null) return false;
        _state.Text = T("Ferme d'abord le jeu : il utilise ces fichiers.");
        return true;
    }

    public override void Refresh()
    {
        Rows.Children.Clear();
        _state.Text = "";
        if (Manager is not { } m)
        {
            _state.Text = T("Dossier du jeu introuvable. Indique-le dans les réglages.");
            return;
        }
        var list = m.List();
        if (list.Count == 0)
        {
            Rows.Children.Add(new TextBlock { Text = T("Aucun mod installé pour l'instant."), Style = Find("Note"), FontSize = 13.5 });
            return;
        }
        foreach (var mod in list)
        {
            var on = new ToggleButton { Style = Find("Switch"), IsChecked = mod.Enabled, Tag = "Ready", Margin = new(0, 0, 6, 0) };
            on.Click += (_, _) => Try(() => m.SetEnabled(mod, on.IsChecked == true));
            var remove = Command(T("Retirer"), () =>
            {
                if (MessageBox.Show(Window.GetWindow(this)!, T($"Envoyer « {mod.Name} » à la corbeille ?"), T("Retirer un mod"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                    Try(() => PakManager.Remove(mod));
            });
            Rows.Children.Add(Row(mod.Name, T($"{Size(mod.Size)}, ajouté le {mod.Added:d MMMM yyyy}") + (mod.Enabled ? "" : T(", désactivé")), remove, on));
        }
    }

    void Try(Action act)
    {
        string error = "";
        if (!Busy())
            try { act(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException) { error = e.Message; }
        else error = _state.Text;
        Refresh();
        _state.Text = error;
    }
}

/// <summary>Copies de sécurité de la campagne et de la progression.</summary>
public sealed class SavesPage : FilesPage
{
    readonly SaveBackups _backups;
    readonly GameSession _session;
    readonly TextBlock _state;

    public SavesPage(GameSession session, SaveBackups backups) : base(T("Sauvegardes"),
        T("Copie ta campagne Commandant, ta progression et tes équipements avant d'essayer un mod qui les modifie. Tu peux y revenir à tout moment, jeu fermé."))
    {
        (_session, _backups) = (session, backups);
        Body.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { Command(T("Faire une copie maintenant"), () => Try(() => { _backups.Create(); return T("Copie enregistrée"); }), true), Command(T("Ouvrir le dossier"), () => { Directory.CreateDirectory(_backups.Folder); Explore(_backups.Folder); }) },
        });
        _state = new TextBlock { Style = Find("Note"), FontSize = 13.5, Foreground = Ui.Accent, Margin = new(0, 14, 0, 0) };
        Body.Children.Add(_state);
        Body.Children.Add(Rows);
        IsVisibleChanged += (_, _) => { if (IsVisible) Refresh(); };
    }

    void Try(Func<string> act)
    {
        string text;
        try { text = act(); _session.Say(text); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException) { text = e.Message; }
        Refresh();
        _state.Text = text;
    }

    public override void Refresh()
    {
        _state.Text = "";
        Rows.Children.Clear();
        var list = _backups.List();
        if (list.Count == 0) Rows.Children.Add(new TextBlock { Text = T("Aucune copie pour l'instant."), Style = Find("Note"), FontSize = 13.5 });
        foreach (var b in list)
            Rows.Children.Add(Row(T($"{b.When:dddd d MMMM yyyy, HH:mm}"), T($"{T(b.Label)}, {b.Files} fichiers, {Size(b.Size)}"),
                Command(T("Restaurer"), () =>
                {
                    if (MessageBox.Show(Window.GetWindow(this)!, T($"Remplacer tes sauvegardes actuelles par celles du {b.When:d MMMM à HH:mm} ?\n\nTes sauvegardes actuelles seront d'abord copiées ici."), T("Restaurer"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                        Try(() => { _backups.Restore(b); return T("Sauvegardes restaurées"); });
                }),
                Command(T("Supprimer"), () =>
                {
                    if (MessageBox.Show(Window.GetWindow(this)!, T("Envoyer cette copie à la corbeille ?"), T("Supprimer une copie"), MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                        Try(() => { SaveBackups.Remove(b); return T("Copie supprimée"); });
                })));
    }
}

/// <summary>Raccourcis généraux, surcouche en jeu, dossier du jeu.</summary>
public sealed class SettingsPage : FilesPage
{
    readonly ToolSettings _settings;
    readonly GameSession _session;
    readonly TextBlock _folder = new() { Style = Find("Note"), TextWrapping = TextWrapping.Wrap };
    readonly TextBlock _protection = new() { Style = Find("Note"), TextWrapping = TextWrapping.Wrap };

    public SettingsPage(GameSession session, ToolSettings settings, Action changed) : base(T("Réglages"), T("Enregistrés dans un fichier à côté de l'outil."))
    {
        (_session, _settings) = (session, settings);
        Body.Children.Add(Rows);
        Rows.Children.Add(Row(T("Langue"), T("Celle de Windows, sauf si tu en choisis une autre."), Languages()));
        Part(T("En jeu"));
        Rows.Children.Add(Row(T("Menu rapide par-dessus le jeu"), T("Ouvre tes favoris et toutes les sections sans quitter la partie. Flèches pour naviguer, Entrée pour activer."),
            Key(settings.MenuKey, v => settings.MenuKey = v)));
        Rows.Children.Add(Row(T("Tout couper d'un coup"), T("Éteint tous les mods et remet les valeurs du jeu."), Key(settings.PanicKey, v => settings.PanicKey = v)));
        Rows.Children.Add(Row(T("Surcouche en jeu"), T("Repères, radar, menu rapide et messages. Fonctionne en plein écran fenêtré ou en fenêtre."),
            Toggle(settings.OverlayEnabled, v => settings.OverlayEnabled = v)));
        Rows.Children.Add(Row(T("Messages en jeu"), T("Affiche un court message quand un raccourci agit."), Toggle(settings.OverlayToasts, v => settings.OverlayToasts = v)));
        Part(T("Outil"));
        Rows.Children.Add(Row(T("Retrouver mes mods au démarrage"), T("Rallume les mods laissés actifs la dernière fois."), Toggle(settings.RestoreMods, v => settings.RestoreMods = v)));
        Rows.Children.Add(Row(T("Protéger mes succès Steam"), _protection, Toggle(settings.ProtectAchievements, v => settings.ProtectAchievements = v)));
        Rows.Children.Add(Row(T("Copier mes sauvegardes"), T("Une copie est faite quand l'outil trouve le jeu, si tu as joué depuis la dernière. Les dix plus récentes sont gardées."),
            Toggle(settings.AutoBackup, v => settings.AutoBackup = v)));
        Rows.Children.Add(Row(T("Dossier du jeu"), _folder, Command(T("Changer…"), Browse)));
        Part(T("À savoir"));
        Rows.Children.Add(new TextBlock
        {
            Style = Find("Note"), FontSize = 13.5, Margin = new(0, 6, 0, 0), LineHeight = 21,
            Text = T("TOC agit dans la mémoire du jeu, sans modifier ses fichiers. Tout redevient normal quand tu coupes un mod, fermes l'outil ou relances le jeu.") + "\n\n" +
                   T("Les mods de jeu marchent en solo et quand tu es l'hôte. En coopération, préviens les autres joueurs avant d'en activer.") + "\n\n" +
                   T("Les actions qui touchent ta progression ou ta campagne Commandant portent un avertissement en jaune. Une mission terminée avec des mods compte comme les autres : la page Sauvegardes permet de revenir en arrière."),
        });
        Refresh();

        void Part(string text) => Rows.Children.Add(new TextBlock { Text = text, Style = Find("PartTitle"), Margin = new(0, Rows.Children.Count == 0 ? 0 : 26, 0, 3) });

        Controls.HotkeyBox Key(string value, Action<string> set)
        {
            var box = new Controls.HotkeyBox { Chord = value };
            System.ComponentModel.DependencyPropertyDescriptor.FromProperty(Controls.HotkeyBox.ChordProperty, typeof(Controls.HotkeyBox))
                .AddValueChanged(box, (_, _) => { set(box.Chord); changed(); });
            return box;
        }

        // un bouton par langue ; celle choisie est entourée
        UIElement[] Languages()
        {
            List<Button> buttons = [];
            foreach (var (code, name) in new[] { ("", T("Automatique")), ("fr", "Français"), ("en", "English") })
            {
                var b = Command(name, () => { settings.Language = code; Mark(); changed(); Lang.Use(code); });
                b.Tag = code;
                buttons.Add(b);
            }
            Mark();
            return [.. buttons];

            void Mark() { foreach (var b in buttons) b.BorderBrush = (string)b.Tag == settings.Language ? Ui.Accent : Ui.LineStrong; }
        }

        ToggleButton Toggle(bool value, Action<bool> set)
        {
            var t = new ToggleButton { Style = Find("Switch"), IsChecked = value, Tag = "Ready" };
            t.Click += (_, _) => { set(t.IsChecked == true); changed(); };
            return t;
        }

        void Browse()
        {
            var d = new OpenFolderDialog { Title = T("Dossier « Ready Or Not » de Steam") };
            if (d.ShowDialog() != true) return;
            if (GameInstall.IsGame(d.FolderName)) { settings.GameFolder = d.FolderName; changed(); }
            else MessageBox.Show(Window.GetWindow(this)!, T("Ce dossier ne contient pas Ready or Not."), T("Dossier du jeu"), MessageBoxButton.OK, MessageBoxImage.Information);
            Refresh();
        }
    }

    public override void Refresh()
    {
        _folder.Text = GameInstall.IsGame(_settings.GameFolder) ? _settings.GameFolder : T("Introuvable automatiquement. Choisis le dossier où Steam a installé le jeu.");
        _protection.Text = _session.CanProtectAchievements
            ? T("Le jeu n'en débloque aucun tant que l'outil est ouvert : un succès gagné avec un mod ne se retire plus. Garde l'outil ouvert jusqu'à la fin de la mission.")
            : T("Indisponible avec cette version du jeu : tes succès peuvent se débloquer même avec des mods.");
    }
}
