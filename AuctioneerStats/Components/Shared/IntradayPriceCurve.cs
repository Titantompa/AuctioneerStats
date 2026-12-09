namespace AuctioneerStats.Components.Shared;

internal readonly record struct CurvePoint(decimal Hour, decimal Price);

internal readonly record struct CurveSegment(CurvePoint Start, CurvePoint Control1, CurvePoint Control2, CurvePoint End,
    bool IsStraight = false);

internal sealed record IntradayPriceCurve(CurvePoint[] Dots, CurveSegment[] Segments)
{
    // Each shape-preserving segment stays within its endpoint prices.
    public IEnumerable<decimal> PlottedPrices =>
        Dots.Select(dot => dot.Price).Concat(Segments.SelectMany(segment => new[] { segment.Start.Price, segment.End.Price }));

    public static IntradayPriceCurve Create(IReadOnlyList<decimal?> prices)
    {
        var runs = new List<List<CurvePoint>>();
        List<CurvePoint>? run = null;
        var gap = Enumerable.Range(0, 24).FirstOrDefault(hour => prices[hour] is null, -1);
        for (var index = 1; index <= 24; index++)
        {
            var hour = (gap + index) % 24;
            if (prices[hour] is not { } price)
            {
                run = null;
                continue;
            }
            if (run is null)
            {
                run = [];
                runs.Add(run);
            }
            run.Add(new CurvePoint(hour + 0.5m, price));
        }

        var dots = new List<CurvePoint>();
        var segments = new List<CurveSegment>();
        foreach (var points in runs)
        {
            if (points.Count == 1)
            {
                dots.Add(points[0]);
                continue;
            }

            var cyclic = points.Count == 24;
            var smoothed = Smooth(points, cyclic);
            var slopes = Slopes(smoothed, cyclic);
            var count = cyclic ? points.Count : points.Count - 1;
            for (var index = 0; index < count; index++)
            {
                var next = (index + 1) % points.Count;
                var start = smoothed[index];
                var end = smoothed[next] with { Hour = start.Hour + 1 };
                var segment = new CurveSegment(start,
                    new CurvePoint(start.Hour + 1m / 3, start.Price + slopes[index] / 3),
                    new CurvePoint(end.Hour - 1m / 3, end.Price - slopes[next] / 3), end, points.Count == 2);
                AddSegment(segments, segment);
            }
        }
        return new IntradayPriceCurve(dots.ToArray(), segments.ToArray());
    }

    private static CurvePoint[] Smooth(IReadOnlyList<CurvePoint> run, bool cyclic)
    {
        if (run.Count < 3)
        {
            return run.ToArray();
        }

        return run.Select((point, index) =>
        {
            var prev = index > 0 || cyclic ? run[(index + run.Count - 1) % run.Count].Price : (decimal?)null;
            var next = index + 1 < run.Count || cyclic ? run[(index + 1) % run.Count].Price : (decimal?)null;
            var weights = 2 + (prev.HasValue ? 1 : 0) + (next.HasValue ? 1 : 0);
            return point with { Price = (2 * point.Price + (prev ?? 0) + (next ?? 0)) / weights };
        }).ToArray();
    }

    private static decimal[] Slopes(IReadOnlyList<CurvePoint> run, bool cyclic)
    {
        var steps = Enumerable.Range(0, cyclic ? run.Count : run.Count - 1)
            .Select(index => run[(index + 1) % run.Count].Price - run[index].Price).ToArray();
        if (run.Count == 2)
        {
            return [steps[0], steps[0]];
        }

        var slopes = new decimal[run.Count];
        for (var index = 0; index < slopes.Length; index++)
        {
            if (!cyclic && index == 0)
            {
                slopes[index] = EndSlope(steps[0], steps[1]);
            }
            else if (!cyclic && index == slopes.Length - 1)
            {
                slopes[index] = EndSlope(steps[^1], steps[^2]);
            }
            else
            {
                var prev = steps[(index + steps.Length - 1) % steps.Length];
                var next = steps[index];
                slopes[index] = Math.Sign(prev) == Math.Sign(next) && prev != 0
                    ? 2 / (1 / prev + 1 / next)
                    : 0;
            }
        }
        return slopes;
    }

    private static decimal EndSlope(decimal edge, decimal next)
    {
        var slope = (3 * edge - next) / 2;
        if (Math.Sign(slope) != Math.Sign(edge))
        {
            return 0;
        }
        return Math.Sign(edge) != Math.Sign(next) && Math.Abs(slope) > 3 * Math.Abs(edge) ? 3 * edge : slope;
    }

    private static void AddSegment(List<CurveSegment> segments, CurveSegment segment)
    {
        if (segment.End.Hour <= 24)
        {
            segments.Add(segment);
            return;
        }

        // De Casteljau subdivision at midnight preserves the price and tangent on both edges.
        var a = Midpoint(segment.Start, segment.Control1);
        var b = Midpoint(segment.Control1, segment.Control2);
        var c = Midpoint(segment.Control2, segment.End);
        var d = Midpoint(a, b);
        var e = Midpoint(b, c);
        var edge = Midpoint(d, e) with { Hour = 24 };
        segments.Add(new CurveSegment(segment.Start, a, d, edge, segment.IsStraight));
        segments.Add(new CurveSegment(edge with { Hour = 0 }, Wrap(e), Wrap(c), Wrap(segment.End), segment.IsStraight));
    }

    private static CurvePoint Midpoint(CurvePoint a, CurvePoint b) =>
        new((a.Hour + b.Hour) / 2, (a.Price + b.Price) / 2);

    private static CurvePoint Wrap(CurvePoint point) => point with { Hour = point.Hour - 24 };
}
