namespace Core.Statistics;

public readonly record struct ListedPrice(decimal Price, decimal Units)
{
    // The distribution must be ordered by ascending price.
    public static decimal Percentile(IReadOnlyList<ListedPrice> prices, decimal rank)
    {
        decimal cumulative = 0;
        foreach (var level in prices)
        {
            cumulative += level.Units;
            if (cumulative >= rank)
                return level.Price;
        }

        throw new InvalidOperationException($"Rank {rank} exceeds the distribution's {cumulative} listed units.");
    }
}

public readonly record struct PriceBrackets(decimal Lower, decimal Upper, int Count)
{
    public static (decimal Lower, decimal Upper) SelectBounds(IReadOnlyList<ListedPrice> prices, decimal total)
    {
        var p5 = ListedPrice.Percentile(prices, total * 0.05m);
        var p95 = ListedPrice.Percentile(prices, total * 0.95m);
        var lower = prices.FirstOrDefault(level => level.Price > p5);
        var upper = prices.LastOrDefault(level => level.Price < p95);
        return lower.Units > 0 && upper.Units > 0 && lower.Price < upper.Price
            ? (lower.Price, upper.Price)
            : (prices[0].Price, prices[^1].Price);
    }

    public int IndexOf(decimal price)
    {
        if (Count == 1 || price >= Upper)
            return Count - 1;

        // Scale before dividing so exact boundaries start the higher bracket.
        return (int)(Math.Max(price - Lower, 0) * Count / (Upper - Lower));
    }

    public decimal Boundary(int index) => Lower + (Upper - Lower) * index / Count;
}
