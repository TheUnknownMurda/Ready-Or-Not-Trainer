using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Toc.Core.Game;
using Toc.Core.Unreal;

namespace Toc.App.Controls;

/// <summary>
/// Carte tactique en direct : le plan relevé dans le jeu, puis les personnes, portes, pièges et preuves.
/// Molette pour zoomer, glisser pour se déplacer, clic pour choisir un élément ou un endroit.
/// </summary>
public sealed class TacticalMap : FrameworkElement
{
    const double Cell = MapPlan.Cell;
    const double Hit = 15;

    readonly DrawingVisual _planLayer = new(), _liveLayer = new();
    readonly VisualCollection _layers;
    readonly Dictionary<nint, (CharacterKind Kind, Queue<Point> Points)> _trails = [];
    WorldSnapshot _snap = WorldSnapshot.Empty;

    // plan
    PlanDrawing? _plan;
    int _version, _floor;
    long _nextTrail;
    (Matrix, int, int, Size) _drawn;

    // vue : centre en cases, échelle en pixels par case, rotation en degrés
    Point _center;
    double _scale = 8, _angle;
    bool _userMoved;
    Point _grab;
    bool _pressed, _dragging;
    MapTarget? _hover;

    public TacticalMap()
    {
        _layers = new(this) { _planLayer, _liveLayer };
        ClipToBounds = true;
        Focusable = true;
        FocusVisualStyle = null;
        SizeChanged += (_, _) => { if (!_userMoved) Fit(); Redraw(); };
    }

    protected override int VisualChildrenCount => _layers.Count;
    protected override Visual GetVisualChild(int index) => _layers[index];

    public MapTarget? Selected { get; private set; }
    public event Action<MapTarget?>? Picked;
    /// <summary>La liste des étages ou l'étage affiché a changé.</summary>
    public event Action? FloorsChanged;

    public int FloorCount => _plan?.Floors.Count ?? 0;
    public int Floor => _floor;
    /// <summary>Étage imposé par le joueur, ou null pour suivre le sien.</summary>
    public int? PinnedFloor { get; private set; }
    public bool Follow { get; private set; }
    public bool Turning { get; private set; }
    public bool ShowNames { get; set; } = true;

    // ---- commandes de vue -----------------------------------------------------

    public void PinFloor(int? floor)
    {
        PinnedFloor = floor;
        ChooseFloor();
        Redraw();
        FloorsChanged?.Invoke();
    }

    public void SetFollow(bool on)
    {
        Follow = on;
        if (on && _scale < 10) _scale = 14;
        Redraw();
    }

    public void SetTurning(bool on)
    {
        Turning = on;
        if (!on) _angle = 0;
        Redraw();
    }

    /// <summary>Cadre tout l'étage affiché.</summary>
    public void ShowAll()
    {
        _userMoved = false;
        Follow = false;
        Fit();
        Redraw();
    }

    public void Zoom(double factor) => ZoomAt(factor, new(ActualWidth / 2, ActualHeight / 2));

    public void Select(MapTarget? target)
    {
        Selected = target;
        if (target is not null && !Inside(target.Position))
        {
            _center = Map(target.Position);
            _userMoved = true;
            if (Turning || Follow) (Follow, Turning, _angle) = (false, false, 0);
        }
        if (target is not null && FloorCount > 1 && target.Kind != TargetKind.Ground && FloorOf(target.Position.Z) is var f && f != _floor) PinFloor(f);
        Redraw();
        Picked?.Invoke(target);
    }

    // ---- données ----------------------------------------------------------------

    public void Update(WorldSnapshot snap, MapPlan? plan)
    {
        if (snap.Generation != _snap.Generation)
        {
            _trails.Clear();
            Selected = null;
            Picked?.Invoke(null);
        }
        _snap = snap;
        var drawing = PlanDrawing.Of(plan);
        if (drawing != _plan)
        {
            (_plan, _version) = (drawing, 0);
            PinnedFloor = null;
            _userMoved = false;
            FloorsChanged?.Invoke();
        }
        _ = _plan?.Refresh();
        Trail();
        if (Selected is { Kind: not TargetKind.Ground } s) Selected = Locate(s);
        bool grown = _plan is not null && _plan.Version != _version;
        if (grown) _version = _plan!.Version;
        ChooseFloor();
        if (Follow && snap.Me is { } me) _center = Map(me.Position);
        if (Turning && snap.Me is { } m) _angle = -m.Yaw;
        if (!_userMoved && !Follow && (grown || FloorCount == 0)) Fit();
        Redraw();
        if (grown) FloorsChanged?.Invoke();
    }

    MapTarget? Locate(MapTarget t)
    {
        FVector? at = t.Kind switch
        {
            TargetKind.Door => _snap.Doors.FirstOrDefault(d => d.Address == t.Address)?.Position,
            TargetKind.Trap => _snap.Traps.FirstOrDefault(d => d.Address == t.Address)?.Position,
            TargetKind.Evidence => _snap.Evidence.FirstOrDefault(d => d.Address == t.Address)?.Position,
            _ => _snap.People.FirstOrDefault(p => p.Address == t.Address)?.Position,
        };
        if (at is { } p) return t with { Position = p };
        Picked?.Invoke(null); // ramassée, désamorcée ou disparue
        return null;
    }

    void Trail()
    {
        long now = Environment.TickCount64;
        if (now < _nextTrail || !_snap.Playing) return;
        _nextTrail = now + 400;
        foreach (var p in _snap.Me is null ? _snap.People : [.. _snap.People, _snap.Me])
        {
            if (!_trails.TryGetValue(p.Address, out var t)) _trails[p.Address] = t = (p.Kind, new());
            var at = Map(p.Position);
            if (t.Points.Count > 0 && (t.Points.Last() - at).Length > 12) t.Points.Clear(); // téléporté
            t.Points.Enqueue(at);
            while (t.Points.Count > 34) t.Points.Dequeue();
        }
    }

    int FloorOf(double z) => _plan?.FloorOf(z) ?? 0;

    void ChooseFloor()
    {
        if (FloorCount == 0) { _floor = 0; return; }
        int f = PinnedFloor is { } p && p < FloorCount ? p : _snap.Me is { } me ? FloorOf(me.Position.Z - me.HalfHeight) : _floor;
        f = Math.Clamp(f, 0, FloorCount - 1);
        if (f == _floor) return;
        _floor = f;
        FloorsChanged?.Invoke();
    }

    // ---- géométrie ----------------------------------------------------------------

    /// <summary>Monde (centimètres) vers carte (cases) : le nord du jeu est en haut.</summary>
    public static Point Map(FVector p) => new(p.Y / Cell, -p.X / Cell);

    Matrix View()
    {
        var m = Matrix.Identity;
        m.Translate(-_center.X, -_center.Y);
        m.Rotate(_angle);
        m.Scale(_scale, _scale);
        m.Translate(ActualWidth / 2, ActualHeight / 2);
        return m;
    }

    bool Inside(FVector p)
    {
        var s = View().Transform(Map(p));
        return s.X > 30 && s.Y > 30 && s.X < ActualWidth - 30 && s.Y < ActualHeight - 30;
    }

    void Fit()
    {
        if (ActualWidth < 50) return;
        var box = Rect.Empty;
        if (_plan is { Shapes.Count: > 0 } plan) box = plan.Shapes[Math.Min(_floor, plan.Shapes.Count - 1)].Bounds;
        if (box.IsEmpty)
        {
            foreach (var p in _snap.People) box.Union(Map(p.Position));
            foreach (var p in _snap.Doors) box.Union(Map(p.Position));
            if (_snap.Me is { } me) box.Union(Map(me.Position));
        }
        if (box.IsEmpty) return;
        box.Inflate(4, 4);
        _center = new(box.X + box.Width / 2, box.Y + box.Height / 2);
        _scale = Math.Clamp(Math.Min(ActualWidth / box.Width, ActualHeight / box.Height), 1.2, 26);
    }

    void ZoomAt(double factor, Point at)
    {
        double to = Math.Clamp(_scale * factor, 1, 70);
        var inverse = View();
        inverse.Invert();
        var world = inverse.Transform(at);
        _scale = to;
        inverse = View();
        inverse.Invert();
        _center += world - inverse.Transform(at);
        _userMoved = true;
        Redraw();
    }

    // ---- souris -------------------------------------------------------------------

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        ZoomAt(Math.Pow(1.0016, e.Delta), e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        (_grab, _pressed, _dragging) = (e.GetPosition(this), true, false);
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var at = e.GetPosition(this);
        if (_pressed)
        {
            var move = at - _grab;
            if (!_dragging && move.Length < 4) return;
            _dragging = true;
            Cursor = Cursors.SizeAll;
            var m = Matrix.Identity;
            m.Rotate(-_angle);
            _center -= m.Transform(move) / _scale;
            _grab = at;
            (_userMoved, Follow) = (true, false);
            Redraw();
            return;
        }
        var over = Under(at);
        if (over == _hover) return;
        _hover = over;
        Cursor = over is null ? Cursors.Cross : Cursors.Hand;
        DrawLive();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!_pressed) return;
        _pressed = false;
        ReleaseMouseCapture();
        Cursor = Cursors.Cross;
        if (_dragging || _snap.Scene is not (Scene.Mission or Scene.Station)) return;
        var at = e.GetPosition(this);
        if (Under(at) is { } t) { Select(t == Selected ? null : t); return; }
        if (Selected is not null) { Select(null); return; }
        var inverse = View();
        inverse.Invert();
        var p = inverse.Transform(at);
        double z = _plan is { Floors.Count: > 0 } plan ? plan.Floors[_floor].Z : _snap.Me is { } me ? me.Position.Z - me.HalfHeight : 0;
        Select(new(TargetKind.Ground, 0, new(-p.Y * Cell, p.X * Cell, z)));
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        if (_hover is null) return;
        _hover = null;
        DrawLive();
    }

    IEnumerable<MapTarget> Targets()
    {
        // les personnes d'abord : ce sont elles qu'on vise le plus souvent
        foreach (var p in _snap.People)
            yield return new(p.Kind switch { CharacterKind.Suspect => TargetKind.Suspect, CharacterKind.Civilian => TargetKind.Civilian, _ => TargetKind.Squad }, p.Address, p.Position);
        foreach (var t in _snap.Traps) if (t.Live) yield return new(TargetKind.Trap, t.Address, t.Position);
        foreach (var x in _snap.Evidence) yield return new(TargetKind.Evidence, x.Address, x.Position);
        foreach (var d in _snap.Doors) yield return new(TargetKind.Door, d.Address, d.Position);
    }

    MapTarget? Under(Point at)
    {
        var view = View();
        MapTarget? best = null;
        double near = double.MaxValue;
        foreach (var t in Targets())
        {
            if (t.Kind is TargetKind.Door or TargetKind.Evidence or TargetKind.Trap && FloorOf(t.Position.Z) != _floor) continue;
            double d = (view.Transform(Map(t.Position)) - at).Length;
            bool small = t.Kind is TargetKind.Door or TargetKind.Evidence;
            if (small) d *= 1.6;
            if (d < Hit && d < near) (best, near) = (t, d);
        }
        return best;
    }

    // ---- dessin ---------------------------------------------------------------------

    protected override void OnRender(DrawingContext d) => d.DrawRectangle(Ui.Ink, null, new Rect(RenderSize));

    void Redraw()
    {
        DrawPlan();
        DrawLive();
    }

    void DrawPlan()
    {
        if (ActualWidth < 1) return;
        var view = View();
        if (_drawn == (view, _floor, _version, RenderSize)) return;
        _drawn = (view, _floor, _version, RenderSize);
        using var d = _planLayer.RenderOpen();
        Graticule(d);
        if (_plan is not { Shapes.Count: > 0 } plan) return;
        d.PushTransform(new MatrixTransform(view));
        for (int i = 0; i < plan.Shapes.Count; i++)
            if (i != _floor) d.DrawGeometry(null, Ui.Pen(Ui.Line, 1 / _scale), plan.Shapes[i]);
        d.DrawGeometry(Ui.FloorFill, Ui.Pen(Ui.WallLine, 1.6 / _scale), plan.Shapes[Math.Min(_floor, plan.Shapes.Count - 1)]);
        d.Pop();
    }

    /// <summary>Quadrillage de carte marine tous les 5 ou 20 mètres.</summary>
    void Graticule(DrawingContext d)
    {
        if (Turning) return;
        double step = 500 / Cell * (_scale < 4 ? 4 : 1) * _scale;
        var pen = Ui.Pen(Ui.Grid, 1);
        double x0 = ((ActualWidth / 2 - _center.X * _scale) % step + step) % step, y0 = ((ActualHeight / 2 - _center.Y * _scale) % step + step) % step;
        for (double x = x0; x < ActualWidth; x += step) d.DrawLine(pen, new(Math.Round(x) + 0.5, 0), new(Math.Round(x) + 0.5, ActualHeight));
        for (double y = y0; y < ActualHeight; y += step) d.DrawLine(pen, new(0, Math.Round(y) + 0.5), new(ActualWidth, Math.Round(y) + 0.5));
    }

    void DrawLive()
    {
        using var d = _liveLayer.RenderOpen();
        if (ActualWidth < 1 || _snap.Scene is not (Scene.Mission or Scene.Station)) return;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var view = View();
        _labels.Clear();
        Point At(FVector p) => view.Transform(Map(p));
        bool Here(double z) => FloorOf(z) == _floor;

        foreach (var (kind, points) in _trails.Values)
        {
            if (points.Count < 2) continue;
            var color = Marks.Color(kind);
            var list = points.Select(view.Transform).ToList();
            for (int i = 1; i < list.Count; i++)
                d.DrawLine(Ui.Pen(Ui.Fade(color, 0.34 * i / list.Count), 1.6), list[i - 1], list[i]);
        }

        foreach (var door in _snap.Doors)
            if (Here(door.Position.Z)) DrawDoor(d, door, At(door.Position));
        foreach (var e in _snap.Evidence)
            if (Here(e.Position.Z)) Marks.Draw(d, Marks.Square, Ui.Ink, Ui.Pen(Ui.Paper, 1.5, false), At(e.Position));
        foreach (var t in _snap.Traps)
            if (t.Live && Here(t.Position.Z)) Marks.Draw(d, Marks.Triangle, Ui.Trap, Ui.Pen(Ui.Ink, 2), At(t.Position));

        if (_snap.Me is { } me) DrawMe(d, me, At(me.Position));
        foreach (var p in _snap.People.OrderBy(p => p.Active).ThenBy(p => p.Kind == CharacterKind.Suspect).ThenBy(p => p.Address == Selected?.Address || p.Address == _hover?.Address))
            DrawPerson(d, p, At(p.Position), dpi);

        if (Selected is { } s) DrawSelection(d, s, At(s.Position));
        if (_hover is { } h && h.Kind is not (TargetKind.Suspect or TargetKind.Civilian or TargetKind.Squad)) Label(d, Caption(h), At(h.Position), Ui.Paper, dpi, 12, true);
        ScaleBar(d, dpi);
    }

    string Caption(MapTarget t) => t.Kind switch
    {
        TargetKind.Door => _snap.Doors.FirstOrDefault(d => d.Address == t.Address) is { } d
            ? T(d.Trapped ? "Porte piégée" : d.Broken ? "Porte défoncée" : d.Locked ? "Porte verrouillée" : Math.Abs(d.OpenAngle) > 5 ? "Porte ouverte" : "Porte") : "",
        TargetKind.Trap => _snap.Traps.FirstOrDefault(x => x.Address == t.Address)?.Label ?? "",
        TargetKind.Evidence => _snap.Evidence.FirstOrDefault(x => x.Address == t.Address)?.Label ?? "",
        _ => "",
    };

    void DrawDoor(DrawingContext d, DoorInfo door, Point p)
    {
        double half = Math.Max(55 / Cell * _scale, 4), a = (door.Yaw + _angle) * Math.PI / 180;
        // la porte s'étend de part et d'autre, perpendiculairement au passage
        var along = new Vector(Math.Cos(a), Math.Sin(a)) * half;
        bool open = Math.Abs(door.OpenAngle) > 5 || door.Broken;
        var brush = door.Trapped ? Ui.Trap : door.Locked && !open ? Ui.Accent : Ui.Paper;
        if (open)
        {
            var pen = Ui.Pen(Ui.Fade(brush, 0.6), 2);
            d.DrawLine(pen, p - along, p - along * 0.6);
            d.DrawLine(pen, p + along * 0.6, p + along);
        }
        else d.DrawLine(Ui.Pen(brush, door.Locked || door.Trapped ? 3.4 : 2.4), p - along, p + along);
    }

    void DrawMe(DrawingContext d, Person me, Point p)
    {
        int floor = FloorOf(me.Position.Z - me.HalfHeight);
        if (floor != _floor) // je suis à un autre étage que celui affiché
        {
            Marks.Draw(d, Marks.Arrow, Ui.Fade(Ui.Accent, 0.45), Ui.Pen(Ui.Ink, 2), p, _snap.Camera.Rotation.Yaw + _angle, 1.2);
            Marks.Draw(d, floor > _floor ? Marks.Up : Marks.Down, null, Ui.Pen(Ui.Fade(Ui.Accent, 0.6), 1.8), p + new Vector(14, 0));
            return;
        }
        double yaw = _snap.Camera.Rotation.Yaw + _angle, reach = Math.Min(1400 / Cell * _scale, 240), fov = 38;
        var cone = new StreamGeometry();
        using (var c = cone.Open())
        {
            c.BeginFigure(p, true, true);
            c.LineTo(p + Marks.Dir(yaw - fov) * reach, false, false);
            c.ArcTo(p + Marks.Dir(yaw + fov) * reach, new(reach, reach), 0, false, SweepDirection.Clockwise, false, false);
        }
        d.DrawGeometry(new RadialGradientBrush(System.Windows.Media.Color.FromArgb(70, 242, 193, 78), System.Windows.Media.Color.FromArgb(0, 242, 193, 78))
        { MappingMode = BrushMappingMode.Absolute, Center = p, GradientOrigin = p, RadiusX = reach, RadiusY = reach }, null, cone);
        Marks.Draw(d, Marks.Arrow, Ui.Accent, Ui.Pen(Ui.Ink, 2), p, yaw, 1.2);
    }

    void DrawPerson(DrawingContext d, Person p, Point at, double dpi)
    {
        int floor = FloorOf(p.Position.Z - p.HalfHeight);
        bool same = floor == _floor, hovered = _hover?.Address == p.Address || Selected?.Address == p.Address;
        double opacity = hovered ? 1 : (same ? 1 : 0.42) * (p.State switch { PersonState.Dead or PersonState.Down => 0.55, PersonState.Arrested => 0.75, _ => 1 });
        Marks.Person(d, p, at, p.Yaw + _angle, opacity);
        if (!same) Marks.Draw(d, floor > _floor ? Marks.Up : Marks.Down, null, Ui.Pen(Ui.Fade(Marks.Color(p.Kind), opacity), 1.8), at + new Vector(13, 0));
        if (hovered || (ShowNames && same && p.Active && _scale > 6))
        {
            string text = p.Label + (p.Weapon.Length > 0 && (hovered || _scale > 16) ? $" · {p.Weapon}" : "");
            Label(d, text, at, hovered ? Ui.Paper : Marks.Color(p.Kind), dpi, hovered ? 12.5 : 11, hovered);
        }
    }

    readonly List<Rect> _labels = [];

    /// <summary>Étiquette sous le symbole, ou à côté si la place est prise. Sans place, elle n'est pas affichée.</summary>
    void Label(DrawingContext d, string text, Point at, Brush color, double dpi, double size, bool plate)
    {
        if (text.Length == 0) return;
        var t = Ui.Text(text, size, color, dpi);
        var spots = new Point[] { new(at.X - t.Width / 2, at.Y + 12), new(at.X - t.Width / 2, at.Y - 13 - t.Height), new(at.X + 15, at.Y - t.Height / 2), new(at.X - 15 - t.Width, at.Y - t.Height / 2) };
        foreach (var p in spots.Take(plate ? 1 : 4))
        {
            var r = new Rect(p.X, p.Y, t.Width, t.Height);
            if (!plate && _labels.Any(l => l.IntersectsWith(r))) continue;
            _labels.Add(r);
            if (plate) d.DrawRoundedRectangle(Ui.Fade(Ui.Deep, 0.92), Ui.Pen(Ui.LineStrong, 1), new Rect(p.X - 7, p.Y - 2, t.Width + 14, t.Height + 5), 3, 3);
            d.Put(t, Math.Round(p.X), Math.Round(p.Y));
            return;
        }
    }

    static void DrawSelection(DrawingContext d, MapTarget t, Point p)
    {
        // quatre coins au crayon gras
        var pen = Ui.Pen(Ui.Accent, 2.6);
        double r = t.Kind == TargetKind.Ground ? 10 : 17, k = r * 0.45;
        foreach (var (sx, sy) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) })
        {
            var corner = p + new Vector(sx * r, sy * r);
            d.DrawLine(pen, corner, corner + new Vector(-sx * k, 0));
            d.DrawLine(pen, corner, corner + new Vector(0, -sy * k));
        }
        if (t.Kind != TargetKind.Ground) return;
        d.DrawLine(pen, p + new Vector(-3, 0), p + new Vector(3, 0));
        d.DrawLine(pen, p + new Vector(0, -3), p + new Vector(0, 3));
    }

    void ScaleBar(DrawingContext d, double dpi)
    {
        double meters = 1;
        foreach (double m in new[] { 1.0, 2, 5, 10, 20, 50, 100 })
        {
            meters = m;
            if (m * 100 / Cell * _scale >= 60) break;
        }
        double w = meters * 100 / Cell * _scale, x = ActualWidth - 18 - w, y = 40;
        var pen = Ui.Pen(Ui.Muted, 1.5);
        d.DrawLine(pen, new(x, y), new(x + w, y));
        d.DrawLine(pen, new(x, y - 4), new(x, y));
        d.DrawLine(pen, new(x + w, y - 4), new(x + w, y));
        var t = Ui.Text($"{meters:0} m", 11.5, Ui.Muted, dpi);
        d.Put(t, x + w / 2 - t.Width / 2, y - 6 - t.Height);
    }
}
