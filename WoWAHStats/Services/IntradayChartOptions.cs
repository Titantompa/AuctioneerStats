namespace WoWAHStats.Services;

public sealed class IntradayChartOptions
{
    internal const int DefaultMaxPriceBands = 25;
    public int MaxPriceBands { get; set; } = DefaultMaxPriceBands;
}
