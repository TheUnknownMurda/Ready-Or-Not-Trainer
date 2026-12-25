namespace Toc.Core.Game;

/// <summary>Un étage du plan : hauteur du sol et contours fermés, en cases.</summary>
public sealed record PlanFloor(double Z, int Cells, IReadOnlyList<IReadOnlyList<(double X, double Y)>> Loops);

/// <summary>Transforme les cases relevées en étages et en contours nets, prêts à dessiner.</summary>
public static class PlanShape
{
    /// <summary>Hauteur minimale entre deux étages, en centimètres.</summary>
    const double Storey = 220;

    /// <summary>Repère les étages : paliers où se concentrent les cases.</summary>
    public static List<double> Levels(IReadOnlyCollection<FloorCell> cells)
    {
        if (cells.Count == 0) return [];
        const double bin = 20;
        var histogram = cells.GroupBy(c => (int)Math.Floor(c.Z / bin)).ToDictionary(g => g.Key, g => g.Count());
        var peaks = new List<(double Z, int Weight)>();
        // le palier le plus fourni d'abord, puis les suivants s'ils sont assez éloignés
        foreach (int b in histogram.Keys.OrderByDescending(b => Around(b)))
        {
            int weight = Around(b);
            if (weight < Math.Max(12, cells.Count * 0.02)) break;
            double z = (b + 0.5) * bin;
            if (peaks.All(p => Math.Abs(p.Z - z) >= Storey)) peaks.Add((z, weight));
        }
        if (peaks.Count == 0) peaks.Add((cells.Average(c => c.Z), cells.Count));
        return [.. peaks.Select(p => p.Z).Order()];

        int Around(int b) => histogram.GetValueOrDefault(b - 1) + histogram.GetValueOrDefault(b) * 2 + histogram.GetValueOrDefault(b + 1);
    }

    public static int Nearest(IReadOnlyList<double> levels, double z)
    {
        int best = 0;
        for (int i = 1; i < levels.Count; i++)
            if (Math.Abs(levels[i] - z) < Math.Abs(levels[best] - z)) best = i;
        return best;
    }

    public static List<PlanFloor> Build(IReadOnlyCollection<FloorCell> cells)
    {
        var levels = Levels(cells);
        var sets = levels.Select(_ => new HashSet<(int X, int Y)>()).ToList();
        foreach (var c in cells) sets[Nearest(levels, c.Z)].Add((c.X, c.Y));
        return [.. levels.Select((z, i) => new PlanFloor(z, sets[i].Count, Contours(sets[i])))];
    }

    /// <summary>Contours fermés d'un ensemble de cases, escaliers de pixels redressés.</summary>
    public static List<IReadOnlyList<(double X, double Y)>> Contours(HashSet<(int X, int Y)> cells)
    {
        // arêtes orientées : la case pleine reste toujours du même côté
        var next = new Dictionary<(int X, int Y), List<(int X, int Y)>>();
        void Edge(int x1, int y1, int x2, int y2)
        {
            if (!next.TryGetValue((x1, y1), out var l)) next[(x1, y1)] = l = new(2);
            l.Add((x2, y2));
        }
        foreach (var (x, y) in cells)
        {
            if (!cells.Contains((x, y - 1))) Edge(x, y, x + 1, y);
            if (!cells.Contains((x + 1, y))) Edge(x + 1, y, x + 1, y + 1);
            if (!cells.Contains((x, y + 1))) Edge(x + 1, y + 1, x, y + 1);
            if (!cells.Contains((x - 1, y))) Edge(x, y + 1, x, y);
        }

        var loops = new List<IReadOnlyList<(double, double)>>();
        while (next.Count > 0)
        {
            var start = next.First().Key;
            var loop = new List<(int X, int Y)> { start };
            var (at, dir) = (start, (0, 0));
            do
            {
                var ways = next[at];
                // à un croisement en diagonale, on tourne vers la case pleine pour garder les contours séparés
                int pick = 0;
                if (ways.Count > 1)
                    for (int i = 0; i < ways.Count; i++)
                    {
                        var d = (ways[i].X - at.X, ways[i].Y - at.Y);
                        if (dir.Item1 * d.Item2 - dir.Item2 * d.Item1 > 0) pick = i;
                    }
                var to = ways[pick];
                ways.RemoveAt(pick);
                if (ways.Count == 0) next.Remove(at);
                dir = (to.X - at.X, to.Y - at.Y);
                at = to;
                loop.Add(at);
            }
            while (at != start);
            loops.Add(Simplify(loop));
        }
        return loops;
    }

    static List<(double X, double Y)> Simplify(List<(int X, int Y)> loop)
    {
        const double tolerance = 0.78; // en cases : efface les marches d'une diagonale, garde les vrais angles
        int n = loop.Count - 1, far = 0;
        double best = -1;
        for (int i = 0; i < n; i++)
        {
            double d = Math.Pow(loop[i].X - loop[0].X, 2) + Math.Pow(loop[i].Y - loop[0].Y, 2);
            if (d > best) (best, far) = (d, i);
        }
        var keep = new bool[n + 1];
        keep[0] = keep[far] = keep[n] = true;
        Reduce(0, far);
        Reduce(far, n);
        var res = new List<(double, double)>();
        for (int i = 0; i < n; i++)
            if (keep[i]) res.Add((loop[i].X, loop[i].Y));
        return res.Count >= 3 ? res : [.. loop.Take(n).Select(p => ((double)p.X, (double)p.Y))];

        void Reduce(int a, int b)
        {
            var todo = new Stack<(int, int)>();
            todo.Push((a, b));
            while (todo.TryPop(out var s))
            {
                (int i, int j) = s;
                if (j - i < 2) continue;
                double dx = loop[j].X - loop[i].X, dy = loop[j].Y - loop[i].Y, len = Math.Sqrt(dx * dx + dy * dy), max = 0;
                int at = i;
                for (int k = i + 1; k < j; k++)
                {
                    double px = loop[k].X - loop[i].X, py = loop[k].Y - loop[i].Y;
                    double d = len < 1e-9 ? Math.Sqrt(px * px + py * py) : Math.Abs(px * dy - py * dx) / len;
                    if (d > max) (max, at) = (d, k);
                }
                if (max <= tolerance) continue;
                keep[at] = true;
                todo.Push((i, at));
                todo.Push((at, j));
            }
        }
    }
}
