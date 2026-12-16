namespace WoWAHStats.Components.Pages;

internal sealed record IntradayCurve(decimal?[] Smoothed, IReadOnlyList<CurveSegment> Segments,
    IReadOnlyList<int> Dots)
{
    public static IntradayCurve Create(decimal?[] prices, bool smooth = true)
    {
        var smoothed = new decimal?[24];
        var segments = new List<CurveSegment>();
        var dots = new List<int>();
        var gap = Array.IndexOf(prices, null);
        var run = new List<int>();
        for (var offset = 1; offset <= 24; offset++)
        {
            var hour = (gap + offset) % 24;
            if (prices[hour].HasValue)
                run.Add(hour);
            else if (run.Count > 0)
            {
                AddRun(run, cyclic: false);
                run.Clear();
            }
        }
        if (gap < 0)
            AddRun(run, cyclic: true);

        return new(smoothed, segments, dots);

        void AddRun(List<int> hours, bool cyclic)
        {
            var values = hours.Select(hour => prices[hour]!.Value).ToArray();
            var count = values.Length;
            for (var i = 0; i < count; i++)
            {
                if (!smooth || count < 3)
                    smoothed[hours[i]] = values[i];
                else if (cyclic || (i > 0 && i < count - 1))
                    smoothed[hours[i]] = (values[(i + count - 1) % count] + 2 * values[i] + values[(i + 1) % count]) / 4;
                else
                    smoothed[hours[i]] = (2 * values[i] + values[i == 0 ? 1 : i - 1]) / 3;
            }

            if (count == 1)
            {
                dots.Add(hours[0]);
                return;
            }

            var y = hours.Select(hour => smoothed[hour]!.Value).ToArray();
            var deltas = Enumerable.Range(0, cyclic ? count : count - 1)
                .Select(i => y[(i + 1) % count] - y[i]).ToArray();
            var slopes = new decimal[count];
            for (var i = 0; i < count; i++)
            {
                slopes[i] = count == 2 ? deltas[0] : i switch
                {
                    0 when !cyclic => EndSlope(deltas[0], deltas[1]),
                    _ when !cyclic && i == count - 1 => EndSlope(deltas[^1], deltas[^2]),
                    _ => MiddleSlope(deltas[(i + count - 1) % count], deltas[i])
                };
            }

            for (var i = 0; i < deltas.Length; i++)
            {
                var next = (i + 1) % count;
                var x = hours[i] + 0.5m;
                var segment = new CurveSegment(x, x + 1, y[i], y[i] + slopes[i] / 3, y[next] - slopes[next] / 3,
                    y[next], count == 2);
                if (hours[i] == 23)
                {
                    var (left, right) = segment.SplitAtMidpoint();
                    segments.Add(left);
                    segments.Add(right with { Start = 0, End = 0.5m });
                }
                else
                    segments.Add(segment);
            }
        }
    }

    // PCHIP on one-hour intervals. Matching-sign secants use their harmonic mean.
    private static decimal MiddleSlope(decimal a, decimal b) =>
        a == 0 || Math.Sign(a) != Math.Sign(b) ? 0 : 2 / (1 / a + 1 / b);

    private static decimal EndSlope(decimal first, decimal second)
    {
        var slope = (3 * first - second) / 2;
        if (Math.Sign(slope) != Math.Sign(first))
            return 0;
        return Math.Sign(first) != Math.Sign(second) && Math.Abs(slope) > 3 * Math.Abs(first) ? 3 * first : slope;
    }
}

internal readonly record struct CurveSegment(decimal Start, decimal End, decimal From, decimal FirstControl,
    decimal SecondControl, decimal To, bool IsLine)
{
    public (CurveSegment Left, CurveSegment Right) SplitAtMidpoint()
    {
        var middle = (Start + End) / 2;
        if (IsLine)
        {
            var price = (From + To) / 2;
            return (this with { End = middle, To = price }, this with { Start = middle, From = price });
        }

        var a = (From + FirstControl) / 2;
        var b = (FirstControl + SecondControl) / 2;
        var c = (SecondControl + To) / 2;
        var d = (a + b) / 2;
        var e = (b + c) / 2;
        var split = (d + e) / 2;
        return (new(Start, middle, From, a, d, split, false), new(middle, End, split, e, c, To, false));
    }
}
