using System.Windows;
using System.Windows.Media;
using Toc.Core.Game;

namespace Toc.App;

/// <summary>Plan du niveau prêt à dessiner, partagé par la carte et le radar. Se complète pendant le relevé.</summary>
public sealed class PlanDrawing
{
    static PlanDrawing? _last;
    readonly MapPlan _plan;
    double[] _levels = [];
    int _built = -1;
    bool _busy;
    long _next;

    PlanDrawing(MapPlan plan) => _plan = plan;

    /// <summary>Dessin du plan donné : toujours le même tant que le plan ne change pas.</summary>
    public static PlanDrawing? Of(MapPlan? plan) => plan is null ? null : _last?._plan == plan ? _last : _last = new(plan);

    public IReadOnlyList<PlanFloor> Floors { get; private set; } = [];
    public IReadOnlyList<Geometry> Shapes { get; private set; } = [];
    /// <summary>Change à chaque mise à jour du dessin.</summary>
    public int Version { get; private set; }
    public bool Complete => _plan.Complete && _built == _plan.Count;

    public int FloorOf(double z) => _levels.Length < 2 ? 0 : PlanShape.Nearest(_levels, z);

    /// <summary>Recalcule les contours si de nouvelles cases sont arrivées. Travail fait hors de l'interface.</summary>
    public async Task Refresh()
    {
        int n = _plan.Count;
        if (_busy || n == _built || n == 0 || Environment.TickCount64 < _next) return;
        _busy = true;
        var (floors, shapes) = await Task.Run(() =>
        {
            var f = PlanShape.Build(_plan.Since(0));
            return (f, f.Select(Shape).ToList());
        });
        (Floors, Shapes, _levels, _built) = (floors, shapes, [.. floors.Select(f => f.Z)], n);
        Version++;
        _busy = false;
        _next = Environment.TickCount64 + (_plan.Complete ? 0 : 450);
    }

    static Geometry Shape(PlanFloor f)
    {
        var g = new StreamGeometry { FillRule = FillRule.EvenOdd };
        using (var c = g.Open())
            foreach (var loop in f.Loops)
            {
                c.BeginFigure(new(loop[0].Y, -loop[0].X), true, true);
                c.PolyLineTo([.. loop.Skip(1).Select(p => new Point(p.Y, -p.X))], true, true);
            }
        g.Freeze();
        return g;
    }
}
