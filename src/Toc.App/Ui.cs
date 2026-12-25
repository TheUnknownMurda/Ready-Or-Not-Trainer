using System.Windows;
using System.Windows.Media;

namespace Toc.App;

/// <summary>Texte mis en forme, avec ses dimensions.</summary>
public sealed record Label(Drawing Drawing, double Width, double Height);

/// <summary>Couleurs et polices du thème, pour ce qui est dessiné en code (carte, surcouche, curseurs).</summary>
public static class Ui
{
    static SolidColorBrush B(string hex, double opacity = 1)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)) { Opacity = opacity };
        b.Freeze();
        return b;
    }

    public static readonly SolidColorBrush Ink = B("#101A24"), Deep = B("#0B131B"), Panel = B("#172430"), Raised = B("#1F303E"),
        Line = B("#2A3B4A"), LineStrong = B("#3D5366"), Paper = B("#E8E3D6"), Muted = B("#94A5B2"), Accent = B("#F2C14E"),
        Suspect = B("#FF6B57"), Civilian = B("#63C7E6"), Squad = B("#7FD48A"), Trap = B("#D58CFF"), Dark = B("#14202B"),
        FloorFill = B("#1D2F3E"), WallLine = B("#7893A8"), Grid = B("#15222E");

    public static readonly FontFamily Head = new("Bahnschrift, Segoe UI");
    static readonly Typeface HeadFace = new(Head, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    static readonly Typeface HeadBold = new(Head, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    // Le dessin en direct redemande sans cesse les mêmes pinceaux et stylos : on les garde.
    static readonly Dictionary<(Brush, int), Brush> Faded = [];
    static readonly Dictionary<(Brush, double, bool), Pen> Pens = [];

    public static Brush Fade(Brush b, double opacity)
    {
        int step = (int)Math.Round(Math.Clamp(opacity, 0, 1) * 50);
        if (step == 50) return b;
        if (Faded.TryGetValue((b, step), out var c)) return c;
        if (Faded.Count > 800) Faded.Clear();
        c = b.Clone();
        c.Opacity *= step / 50.0;
        c.Freeze();
        return Faded[(b, step)] = c;
    }

    public static Pen Pen(Brush b, double width, bool round = true)
    {
        width = Math.Round(width, 4);
        if (Pens.TryGetValue((b, width, round), out var p)) return p;
        if (Pens.Count > 800) Pens.Clear();
        p = new Pen(b, width);
        if (round) (p.StartLineCap, p.EndLineCap, p.LineJoin) = (PenLineCap.Round, PenLineCap.Round, PenLineJoin.Round);
        p.Freeze();
        return Pens[(b, width, round)] = p;
    }

    static readonly Dictionary<(string, double, Brush, double, bool, bool, double, int), Label> Labels = [];

    /// <summary>
    /// Texte prêt à dessiner, mis en forme une seule fois : redessiner un FormattedText à chaque image coûte cher.
    /// </summary>
    /// <param name="wrap">Largeur maximale, ou 0 pour une seule ligne sans limite.</param>
    /// <param name="shadow">Ombre portée, pour rester lisible sur l'image du jeu.</param>
    public static Label Text(string text, double size, Brush color, double dpi, bool bold = false, bool shadow = false, double wrap = 0, int lines = 2)
    {
        var key = (text, size, color, dpi, bold, shadow, wrap, lines);
        if (Labels.TryGetValue(key, out var label)) return label;
        if (Labels.Count > 1500) Labels.Clear();
        FormattedText Format(Brush b)
        {
            var f = new FormattedText(text, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, bold ? HeadBold : HeadFace, size, b, dpi);
            if (wrap > 0) (f.MaxTextWidth, f.MaxLineCount, f.Trimming) = (wrap, lines, TextTrimming.CharacterEllipsis);
            return f;
        }
        var t = Format(color);
        var g = new DrawingGroup();
        using (var d = g.Open())
        {
            if (shadow)
            {
                var dark = Format(Deep);
                d.DrawText(dark, new(1, 1));
                d.DrawText(dark, new(-0.6, 0.6));
            }
            d.DrawText(t, new(0, 0));
        }
        g.Freeze();
        return Labels[key] = new(g, t.WidthIncludingTrailingWhitespace, t.Height);
    }

    public static void Put(this DrawingContext d, Label label, double x, double y)
    {
        d.PushTransform(new TranslateTransform(x, y));
        d.DrawDrawing(label.Drawing);
        d.Pop();
    }

    /// <summary>Icônes au trait du menu, sur une grille de 20.</summary>
    public static readonly Dictionary<string, Geometry> Icons = new Dictionary<string, string>
    {
        ["map"] = "M2.5,5 L7.5,3 L12.5,5 L17.5,3 V15 L12.5,17 L7.5,15 L2.5,17 Z M7.5,3 V15 M12.5,5 V17",
        ["mission"] = "M5,18 V2.5 M5,3.5 H15.5 L12.8,7.2 L15.5,11 H5",
        ["operator"] = "M10,9.2 A3.3,3.3 0 1 0 10,2.6 A3.3,3.3 0 1 0 10,9.2 M3.4,17.4 C3.4,13.6 6.2,11.8 10,11.8 C13.8,11.8 16.6,13.6 16.6,17.4",
        ["arsenal"] = "M6.8,17.5 H13.2 V9.2 C13.2,6.2 11.6,3.8 10,2.4 C8.4,3.8 6.8,6.2 6.8,9.2 Z M6.8,9.4 H13.2 M6.8,14.6 H13.2",
        ["people"] = "M10,2.4 L17.6,10 L10,17.6 L2.4,10 Z M10,6.6 V10.8 M10,13.3 V13.4",
        ["squad"] = "M4,9 L10,4 L16,9 M4,13 L10,8 L16,13 M4,17 L10,12 L16,17",
        ["doors"] = "M5.2,17.5 V2.5 H14.8 V17.5 M2.8,17.5 H17.2 M11.8,10 V10.6",
        ["vision"] = "M1.8,10 C4.2,5.8 6.9,4.1 10,4.1 C13.1,4.1 15.8,5.8 18.2,10 C15.8,14.2 13.1,15.9 10,15.9 C6.9,15.9 4.2,14.2 1.8,10 Z M10,12.6 A2.6,2.6 0 1 0 10,7.4 A2.6,2.6 0 1 0 10,12.6",
        ["world"] = "M10,17.6 A7.6,7.6 0 1 0 10,2.4 A7.6,7.6 0 1 0 10,17.6 M10,5.6 V10 L13,12",
        ["difficulty"] = "M2.8,6 H17.2 M2.8,14 H17.2 M7,3.4 V8.6 M13,11.4 V16.6",
        ["paks"] = "M3,6.4 L10,2.8 L17,6.4 V13.6 L10,17.2 L3,13.6 Z M3,6.4 L10,10 L17,6.4 M10,10 V17.2",
        ["saves"] = "M3.2,3.2 H14 L16.8,6 V16.8 H3.2 Z M6.5,3.2 V7.8 H12.6 V3.2 M6.4,16.8 V11.4 H13.6 V16.8",
        ["settings"] = "M10,2.2 L16.7,6.1 V13.9 L10,17.8 L3.3,13.9 V6.1 Z M10,12.8 A2.8,2.8 0 1 0 10,7.2 A2.8,2.8 0 1 0 10,12.8",
    }.ToDictionary(p => p.Key, p => { var g = Geometry.Parse(p.Value); g.Freeze(); return g; });
}
