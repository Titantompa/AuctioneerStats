namespace AuctioneerStats.Services.Models;

public sealed class IntradayHourDistribution
{
    private readonly SortedDictionary<decimal, long> unitsByPrice = [];

    public int SnapshotCount { get; private set; }
    public IReadOnlyDictionary<decimal, long> UnitsByPrice => unitsByPrice;

    internal void AddSnapshot() => SnapshotCount++;

    internal void AddListing(long buyout, int quantity)
    {
        var price = (decimal)buyout / quantity;
        unitsByPrice[price] = unitsByPrice.GetValueOrDefault(price) + quantity;
    }
}
