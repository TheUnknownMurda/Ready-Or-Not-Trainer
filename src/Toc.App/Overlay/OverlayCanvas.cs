using System.Windows;
using System.Windows.Media;
using Toc.App.Controls;
using Toc.Core.Game;
using Toc.Core.Unreal;

namespace Toc.App.Overlay;

/// <summary>
/// Tout ce qui se dessine par-dessus le jeu : cadres, lignes, alertes, radar, messages et menu rapide.
/// Les mesures sont celles d'un écran de 1080 lignes, agrandies à la taille réelle.
/// </summary>
public sealed class OverlayCanvas : FrameworkElement
{
    const int ToastMs = 3800;

    readonly GameSession _session;
    readonly QuickMenu _menu;
    readonly DrawingVisual _visual = new();
    readonly List<(string Text, long At)> _toasts = [];
    readonly Mod[] _sights;
    readonly Mod _suspects, _civilians, _squad, _traps, _evidence, _doors, _done, _details, _lines, _alert, _radar, _crosshair, _range;
    FVector[] _at = new FVector[64];
    double _w, _h, _scale = 1;
    bool _blank = true;

    public OverlayCanvas(GameSession session, QuickMenu menu)
    {
        (_session, _menu) = (session, menu);
        Mod M(string id) => session.Mods.Find("esp_" + id)!;
        (_suspects, _civilians, _squad, _traps, _evidence, _doors) = (M("suspects"), M("civilians"), M("squad"), M("traps"), M("evidence"), M("doors"));
        (_done, _details, _lines, _alert, _radar, _crosshair, _range) = (M("done"), M("details"), M("lines"), M("alert"), M("radar"), M("crosshair"), M("range"));
        _sights = [_suspects, _civilians, _squad, _traps, _evidence, _doors, _lines, _alert, _radar, _crosshair];
        IsHitTestVisible = false;
        AddVisualChild(_visual);
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _visual;

    public void Toast(string text)
    {
        _toasts.RemoveAll(t => t.Text == text);
        _toasts.Add((text, Environment.TickCount64));
        if (_toasts.Count > 4) _toasts.RemoveAt(0);
    }

    /// <summary>Redessine une image. Ne coûte rien quand il n'y a rien à montrer.</summary>
    public void Frame()
    {
        if (ActualWidth < 100 || ActualHeight < 100) return;
        long now = Environment.TickCount64;
        _toasts.RemoveAll(t => now - t.At > ToastMs);
        var s = _session.Snapshot;
        bool sights = s.Me is not null && s.Scene is Scene.Mission or Scene.Station && _sights.Any(m => m.Enabled);
        if (!sights && _toasts.Count == 0 && !_menu.IsOpen)
        {
            if (!_blank) _visual.RenderOpen().Close();
            _blank = true;
            return;
        }
        _blank = false;

        double k = Math.Clamp(ActualHeight / 1080, 0.7, 3);
        _scale = Math.Round(k * VisualTreeHelper.GetDpi(this).PixelsPerDip, 3);
        (_w, _h) = (ActualWidth / k, ActualHeight / k);

        using var d = _visual.RenderOpen();
        d.PushTransform(new ScaleTransform(k, k));
        if (sights) DrawSights(d, s);
        if (_menu.IsOpen) DrawMenu(d);
        DrawToasts(d, now);
        d.Pop();
    }

    // ---- repères ---------------------------------------------------------------------------

    void DrawSights(DrawingContext d, WorldSnapshot s)
    {
        if (_at.Length < s.People.Count) _at = new FVector[s.People.Count * 2];
        var cam = _session.ReadLive(s, _at);
        double range = _range.Value * 100;

        if (_doors.Enabled)
            foreach (var x in s.Doors)
                if (On(cam, x.Position + new FVector(0, 0, 105), Math.Min(range, 3000), out var p, out double far))
                {
                    bool open = x.Broken || Math.Abs(x.OpenAngle) > 5;
                    var color = x.Trapped ? Ui.Trap : x.Locked && !open ? Ui.Accent : Ui.Paper;
                    d.DrawRoundedRectangle(Ui.Fade(Ui.Ink, 0.55), Ui.Pen(Ui.Fade(color, open ? 0.45 : 0.9), 1.6), new Rect(p.X - 5, p.Y - 8, 10, 16), 1, 1);
                    if (x.Locked && !open) Marks.Draw(d, Marks.Bar, null, Ui.Pen(color, 2), p, 0, 0.7);
                    if (far < 1200) Say(d, T(x.Trapped ? "piégée" : x.Locked && !open ? "verrouillée" : ""), new(p.X, p.Y + 11), color, 11);
                }
        if (_evidence.Enabled)
            foreach (var x in s.Evidence)
                if (On(cam, x.Position, range, out var p, out double far))
                {
                    Marks.Draw(d, Marks.Square, Ui.Fade(Ui.Ink, 0.7), Ui.Pen(Ui.Paper, 1.8, false), p);
                    if (_details.Enabled || far < 1500) Say(d, $"{x.Label}  {far / 100:0} m", new(p.X, p.Y + 8), Ui.Paper, 11.5);
                }
        if (_traps.Enabled)
            foreach (var x in s.Traps)
                if (x.Live && On(cam, x.Position, range, out var p, out double far))
                {
                    Marks.Draw(d, Marks.Triangle, Ui.Trap, Ui.Pen(Ui.Ink, 2), p, 0, 1.15);
                    Say(d, $"{x.Label}  {far / 100:0} m", new(p.X, p.Y + 10), Ui.Trap, 12.5);
                }

        for (int i = 0; i < s.People.Count; i++) DrawPerson(d, s.People[i], _at[i], cam, range);
        if (_radar.Enabled) DrawRadar(d, s, cam);
        if (_crosshair.Enabled) d.DrawEllipse(Ui.Paper, Ui.Pen(Ui.Ink, 1.2), new(_w / 2, _h / 2), 2.4, 2.4);
    }

    /// <summary>Vrai si le point est à portée et dans l'image ; donne sa place à l'écran et sa distance.</summary>
    bool On(CameraView cam, FVector at, double range, out Point p, out double far)
    {
        far = (at - cam.Position).Length;
        p = default;
        if (far > range || !cam.Project(at, _w / _h, out double x, out double y, out _)) return false;
        p = new(x * _w, y * _h);
        return x is > -0.02 and < 1.02 && y is > -0.02 and < 1.02;
    }

    void DrawPerson(DrawingContext d, Person p, FVector at, CameraView cam, double range)
    {
        double far = (at - cam.Position).Length;
        if (far > range) return;
        var color = Marks.Color(p.Kind);
        bool suspect = p.Kind == CharacterKind.Suspect;
        if (suspect && p.Active && _alert.Enabled && p.Alert) DrawAlert(d, at, cam, far);
        if (suspect && p.Active && _lines.Enabled) DrawLine(d, at - new FVector(0, 0, p.HalfHeight), cam, color);

        bool wanted = p.Kind switch { CharacterKind.Suspect => _suspects.Enabled, CharacterKind.Civilian => _civilians.Enabled, CharacterKind.Squad => _squad.Enabled, _ => false };
        bool lying = p.State == PersonState.KnockedOut, standing = p.Active && !lying;
        if (!wanted || !p.Active && !_done.Enabled) return;

        var up = new FVector(0, 0, p.HalfHeight);
        if (!cam.Project(at + up, _w / _h, out double tx, out double ty, out _) | !cam.Project(at - up, _w / _h, out double bx, out double by, out _)) return;
        double top = Math.Min(ty, by) * _h, h = Math.Max(Math.Abs(by - ty) * _h, 7), x = (tx + bx) / 2 * _w, w = Math.Max(h * p.Radius / p.HalfHeight * 1.2, 5);
        if (x + w < 0 || x - w > _w || top + h < 0 || top > _h) return;

        if (!standing)
        {
            Marks.Person(d, p, new(x, top + h * 0.7), 0, 0.75);
            if (_details.Enabled) Say(d, $"{p.Label}  {T(lying ? "assommé" : p.Reported ? "signalé" : "à signaler")}", new(x, top + h * 0.7 + 9), color, 11);
            return;
        }
        var box = new Rect(x - w / 2, top, w, h);
        Brackets(d, box, Ui.Pen(Ui.Fade(Ui.Deep, 0.6), 4.4));
        Brackets(d, box, Ui.Pen(color, 2));
        if (!_details.Enabled) return;
        double foot = box.Bottom + 5;
        string state = p.State == PersonState.Surrendered ? "  " + T("se rend") : "";
        Say(d, p.Label + state, new(x, foot), color, 13);
        Say(d, p.Weapon.Length > 0 ? $"{p.Weapon}  {far / 100:0} m" : $"{far / 100:0} m", new(x, foot + 16), Ui.Paper, 11.5);
        // santé : barre à gauche du cadre
        var bar = new Rect(box.X - 8, box.Y, 3.4, box.Height);
        d.DrawRectangle(Ui.Fade(Ui.Deep, 0.75), null, new Rect(bar.X - 1, bar.Y - 1, bar.Width + 2, bar.Height + 2));
        d.DrawRectangle(p.Health < 0.35 ? Ui.Accent : color, null, new Rect(bar.X, bar.Y + bar.Height * (1 - p.Health), bar.Width, bar.Height * p.Health));
    }

    static void Brackets(DrawingContext d, Rect r, Pen pen)
    {
        double c = Math.Clamp(Math.Min(r.Width, r.Height) * 0.32, 3, 26);
        foreach (var (x, y, sx, sy) in new[] { (r.Left, r.Top, 1, 1), (r.Right, r.Top, -1, 1), (r.Right, r.Bottom, -1, -1), (r.Left, r.Bottom, 1, -1) })
        {
            d.DrawLine(pen, new(x, y), new(x + sx * c, y));
            d.DrawLine(pen, new(x, y), new(x, y + sy * c));
        }
    }

    /// <summary>Angle à l'horizontale entre le regard et un point : 0 devant, 90 à droite.</summary>
    static double Bearing(FVector at, CameraView cam)
    {
        double a = Math.Atan2(at.Y - cam.Position.Y, at.X - cam.Position.X) * 180 / Math.PI - cam.Rotation.Yaw;
        return a - 360 * Math.Floor((a + 180) / 360);
    }

    void DrawLine(DrawingContext d, FVector foot, CameraView cam, Brush color)
    {
        var from = new Point(_w / 2, _h - 2);
        bool seen = cam.Project(foot, _w / _h, out double x, out double y, out _);
        if (seen && x is > 0 and < 1 && y is > 0 and < 1)
        {
            d.DrawLine(Ui.Pen(Ui.Fade(color, 0.6), 1.5), from, new(x * _w, y * _h));
            return;
        }
        // hors de l'image : une flèche au bord indique le côté
        double a = Bearing(foot, cam);
        var way = Marks.Dir(a);
        var edge = new Point(_w / 2 + way.X * _w * 0.46, _h / 2 + way.Y * _h * 0.43);
        Marks.Draw(d, Marks.Arrow, color, Ui.Pen(Ui.Ink, 2), edge, a, 1.2);
    }

    void DrawAlert(DrawingContext d, FVector at, CameraView cam, double far)
    {
        double a = Bearing(at, cam);
        var way = Marks.Dir(a);
        var c = new Point(_w / 2, _h / 2);
        var arc = new StreamGeometry();
        using (var g = arc.Open())
        {
            g.BeginFigure(c + Marks.Dir(a - 13) * 150, false, false);
            g.ArcTo(c + Marks.Dir(a + 13) * 150, new(150, 150), 0, false, SweepDirection.Clockwise, true, false);
        }
        d.DrawGeometry(null, Ui.Pen(Ui.Fade(Ui.Deep, 0.6), 9), arc);
        d.DrawGeometry(null, Ui.Pen(Ui.Suspect, 5), arc);
        var t = c + way * 174;
        Say(d, $"{far / 100:0} m", new(t.X, t.Y - 8), Ui.Suspect, 13);
    }

    void DrawRadar(DrawingContext d, WorldSnapshot s, CameraView cam)
    {
        const double r = 112, reach = 2000;
        var c = new Point(_w - r - 34, r + 34);
        double scale = r / reach * MapPlan.Cell;
        var plan = PlanDrawing.Of(_session.Scanner.Plan);
        _ = plan?.Refresh();
        var me = s.Me!;
        var view = Matrix.Identity;
        var here = TacticalMap.Map(cam.Position);
        view.Translate(-here.X, -here.Y);
        view.Rotate(-cam.Rotation.Yaw);
        view.Scale(scale, scale);
        view.Translate(c.X, c.Y);

        d.PushClip(new EllipseGeometry(c, r, r));
        d.DrawEllipse(Ui.Fade(Ui.Deep, 0.8), null, c, r, r);
        int floor = plan?.FloorOf(me.Position.Z - me.HalfHeight) ?? 0;
        if (plan is { Shapes.Count: > 0 })
        {
            d.PushTransform(new MatrixTransform(view));
            d.DrawGeometry(Ui.FloorFill, Ui.Pen(Ui.WallLine, 1.3 / scale), plan.Shapes[floor]);
            d.Pop();
        }
        foreach (var t in s.Traps)
            if (t.Live) Marks.Draw(d, Marks.Triangle, Ui.Trap, Ui.Pen(Ui.Ink, 2), view.Transform(TacticalMap.Map(t.Position)), 0, 0.7);
        for (int i = 0; i < s.People.Count; i++)
        {
            var p = s.People[i];
            if (!p.Active && !_done.Enabled) continue;
            bool same = plan is null || plan.FloorOf(_at[i].Z - p.HalfHeight) == floor;
            Marks.Person(d, p, view.Transform(TacticalMap.Map(_at[i])), p.Yaw - cam.Rotation.Yaw, same ? 1 : 0.4, 0.72);
        }
        d.Pop();
        d.DrawEllipse(null, Ui.Pen(Ui.LineStrong, 1.6), c, r, r);
        Marks.Draw(d, Marks.Arrow, Ui.Accent, Ui.Pen(Ui.Ink, 2), c, 0, 0.95);
    }

    // ---- texte -------------------------------------------------------------------------------

    Label Text(string text, double size, Brush color, bool bold = false, double wrap = 0, int lines = 2) => Ui.Text(text, size, color, _scale, bold, false, wrap, lines);

    /// <summary>Texte centré sous un point, avec une ombre pour rester lisible sur une image claire.</summary>
    void Say(DrawingContext d, string text, Point top, Brush color, double size)
    {
        if (text.Length == 0) return;
        var t = Ui.Text(text, size, color, _scale, shadow: true);
        d.Put(t, top.X - t.Width / 2, top.Y);
    }

    void DrawToasts(DrawingContext d, long now)
    {
        double y = 64;
        foreach (var (text, at) in _toasts)
        {
            long age = now - at;
            d.PushOpacity(Math.Clamp(Math.Min(age / 120.0, (ToastMs - age) / 350.0), 0, 1));
            var t = Text(text, 15, Ui.Paper, wrap: 620);
            double w = t.Width + 40, h = t.Height + 17;
            var r = new Rect(_w / 2 - w / 2, y, w, h);
            d.DrawRoundedRectangle(Ui.Fade(Ui.Deep, 0.9), Ui.Pen(Ui.LineStrong, 1), r, 3, 3);
            d.DrawRectangle(Ui.Accent, null, new Rect(r.X, r.Y + 7, 3, r.Height - 14));
            d.Put(t, r.X + 20, r.Y + 8);
            d.Pop();
            y += h + 7;
        }
    }

    // ---- menu rapide -----------------------------------------------------------------------------

    /// <summary>Largeur du menu rapide et lignes réservées à l'aide du mod choisi.</summary>
    public const double MenuWidth = 400;
    public const int HelpLines = 3;

    void DrawMenu(DrawingContext d)
    {
        const double x = 60, w = MenuWidth, row = 32, head = 58, foot = 54 + 17 * HelpLines;
        var lines = _menu.Lines();
        int show = Math.Min(lines.Count, 14), first = Math.Clamp(_menu.Index - show / 2, 0, lines.Count - show);
        double h = head + show * row + foot, y = (_h - h) / 2;
        d.DrawRoundedRectangle(Ui.Fade(Ui.Ink, 0.95), Ui.Pen(Ui.LineStrong, 1), new Rect(x, y, w, h), 4, 4);
        d.DrawRectangle(Ui.Accent, null, new Rect(x + 1, y, w - 2, 3));
        d.Put(Text(_menu.Title, 21, Ui.Paper, true), x + 20, y + 17);
        if (lines.Count > show)
        {
            var n = Text($"{_menu.Index + 1} / {lines.Count}", 12.5, Ui.Muted);
            d.Put(n, x + w - 20 - n.Width, y + 25);
        }
        for (int i = 0; i < show; i++)
        {
            var line = lines[first + i];
            bool here = first + i == _menu.Index;
            double ly = y + head + i * row;
            if (here)
            {
                d.DrawRectangle(Ui.Raised, null, new Rect(x + 1, ly, w - 2, row));
                d.DrawRectangle(Ui.Accent, null, new Rect(x + 1, ly, 3, row));
            }
            d.PushOpacity(line.Enabled ? 1 : 0.45);
            var value = Text(line.Value, 13, line.On ? Ui.Accent : Ui.Muted);
            var name = Text(line.Text, 14.5, line.On ? Ui.Accent : here ? Ui.Paper : Ui.Muted, wrap: w - 60 - value.Width, lines: 1);
            d.Put(name, x + 20, ly + (row - name.Height) / 2);
            d.Put(value, x + w - 20 - value.Width, ly + (row - value.Height) / 2);
            d.Pop();
        }
        double fy = y + h - foot;
        d.DrawLine(Ui.Pen(Ui.Line, 1), new(x + 20, fy + 8), new(x + w - 20, fy + 8));
        d.Put(Text(_menu.Help, 12.5, Ui.Paper, wrap: w - 40, lines: HelpLines), x + 20, fy + 17);
        d.Put(Text(_menu.Hint, 11.5, Ui.Muted), x + 20, y + h - 25);
    }
}
