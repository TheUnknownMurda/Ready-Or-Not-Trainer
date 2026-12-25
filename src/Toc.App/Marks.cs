using System.Windows;
using System.Windows.Media;
using Toc.Core.Game;

namespace Toc.App;

/// <summary>Symboles communs à la carte, au radar et aux repères en jeu. La forme les distingue autant que la couleur.</summary>
public static class Marks
{
    static Geometry G(string path) { var g = Geometry.Parse(path); g.Freeze(); return g; }

    public static readonly Geometry Diamond = G("M0,-8.5 L8.5,0 L0,8.5 L-8.5,0 Z"), Disc = G("M0,-6.8 A6.8,6.8 0 1 1 0,6.8 A6.8,6.8 0 1 1 0,-6.8 Z"),
        Arrow = G("M0,-10 L6,7 L0,3.4 L-6,7 Z"), Triangle = G("M0,-8 L8,6 L-8,6 Z"), Square = G("M-3.5,-3.5 H3.5 V3.5 H-3.5 Z"),
        Cross = G("M-5,-5 L5,5 M-5,5 L5,-5"), Bar = G("M-3.5,0 H3.5"), Up = G("M-3,2 L0,-2 L3,2"), Down = G("M-3,-2 L0,2 L3,-2");

    public static Brush Color(CharacterKind k) => k switch
    {
        CharacterKind.Suspect => Ui.Suspect,
        CharacterKind.Civilian => Ui.Civilian,
        CharacterKind.Squad => Ui.Squad,
        _ => Ui.Paper,
    };

    /// <summary>Direction du jeu (degrés) vers la carte : 0 regarde vers le haut.</summary>
    public static Vector Dir(double yaw) => new(Math.Sin(yaw * Math.PI / 180), -Math.Cos(yaw * Math.PI / 180));

    public static void Draw(DrawingContext d, Geometry shape, Brush? fill, Pen? pen, Point at, double angle = 0, double size = 1)
    {
        var m = Matrix.Identity;
        if (size != 1) m.Scale(size, size);
        if (angle != 0) m.Rotate(angle);
        m.Translate(at.X, at.Y);
        d.PushTransform(new MatrixTransform(m));
        d.DrawGeometry(fill, pen, shape);
        d.Pop();
    }

    /// <summary>Une personne : suspect en losange, civil en rond, officier en flèche ; barré s'il se rend ou est assommé, creux si menotté, croix si hors de combat.</summary>
    public static void Person(DrawingContext d, Person p, Point at, double yaw, double opacity = 1, double size = 1)
    {
        var color = Ui.Fade(Color(p.Kind), opacity);
        if (p.State is PersonState.Dead or PersonState.Down) Draw(d, Cross, null, Ui.Pen(color, 2.4), at, 0, size);
        else if (p.Kind == CharacterKind.Squad) Draw(d, Arrow, color, Ui.Pen(Ui.Ink, 2), at, yaw, size);
        else
        {
            var shape = p.Kind == CharacterKind.Suspect ? Diamond : Disc;
            if (p.Active && p.State != PersonState.KnockedOut) d.DrawLine(Ui.Pen(color, 2 * size), at, at + Dir(yaw) * 15 * size);
            if (p.State == PersonState.Arrested) Draw(d, shape, Ui.Ink, Ui.Pen(color, 2), at, 0, size * 0.88);
            else Draw(d, shape, color, Ui.Pen(Ui.Ink, 2), at, 0, size);
        }
        if (p.State is PersonState.Surrendered or PersonState.KnockedOut) Draw(d, Bar, null, Ui.Pen(Ui.Ink, 2), at, 0, size);
        if (p.Alert) d.DrawEllipse(null, Ui.Pen(Ui.Fade(Ui.Accent, opacity), 2.2 * size), at, 14 * size, 14 * size);
    }
}
