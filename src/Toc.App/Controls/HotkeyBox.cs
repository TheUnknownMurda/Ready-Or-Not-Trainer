using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Toc.Core.Tools;

namespace Toc.App.Controls;

/// <summary>Pastille de raccourci : un clic, puis la touche voulue. Échap annule, Suppr efface.</summary>
public sealed class HotkeyBox : Button
{
    public static readonly DependencyProperty ChordProperty = DependencyProperty.Register(nameof(Chord), typeof(string), typeof(HotkeyBox),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (o, _) => ((HotkeyBox)o).Show()));

    public string Chord { get => (string)GetValue(ChordProperty); set => SetValue(ChordProperty, value); }

    bool _listening, _quiet;

    /// <summary>Estompe la pastille quand aucune touche n'est choisie.</summary>
    public bool Quiet { get => _quiet; set { _quiet = value; Show(); } }

    public HotkeyBox()
    {
        SetResourceReference(StyleProperty, typeof(Button));
        MinWidth = 46;
        Padding = new(8, 3, 8, 4);
        FontSize = 12;
        FontFamily = Ui.Head;
        VerticalAlignment = VerticalAlignment.Center;
        Click += (_, _) => Listen(true);
        LostKeyboardFocus += (_, _) => Listen(false);
        Show();
    }

    void Listen(bool on)
    {
        if (_listening == on) return;
        _listening = on;
        if (on) Focus();
        Show();
    }

    void Show()
    {
        bool set = Chord.Length > 0;
        Content = _listening ? T("Appuie sur une touche…") : set ? KeyChord.Show(Chord) : T("Raccourci");
        Foreground = _listening ? Ui.Accent : set ? Ui.Paper : Ui.Muted;
        BorderBrush = _listening ? Ui.Accent : set ? Ui.LineStrong : Brushes.Transparent;
        Background = set || _listening ? Ui.Raised : Brushes.Transparent;
        Opacity = set || _listening || !Quiet ? 1 : 0.5;
        ToolTip = T(_listening ? "Échap pour annuler, Suppr pour effacer" : set ? "Raccourci en jeu. Clique pour le changer." : "Choisir un raccourci utilisable en jeu");
    }

    void Take(int vk)
    {
        var m = Keyboard.Modifiers;
        var chord = new KeyChord(vk, m.HasFlag(ModifierKeys.Control), m.HasFlag(ModifierKeys.Alt), m.HasFlag(ModifierKeys.Shift));
        if (chord.ToString().Length > 0) SetCurrentValue(ChordProperty, chord.ToString());
        Listen(false);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (!_listening) { base.OnPreviewKeyDown(e); return; }
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
        if (key == Key.Escape) { Listen(false); return; }
        if (key is Key.Delete or Key.Back && Keyboard.Modifiers == ModifierKeys.None) { SetCurrentValue(ChordProperty, ""); Listen(false); return; }
        int vk = KeyInterop.VirtualKeyFromKey(key);
        if (KeyChord.Supported(vk)) Take(vk);
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        if (_listening && e.ChangedButton is MouseButton.Middle or MouseButton.XButton1 or MouseButton.XButton2)
        {
            e.Handled = true;
            Take(e.ChangedButton switch { MouseButton.Middle => 4, MouseButton.XButton1 => 5, _ => 6 });
            return;
        }
        base.OnPreviewMouseDown(e);
    }
}
