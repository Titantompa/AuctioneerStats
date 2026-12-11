namespace AuctioneerStats.Services.Models;

public sealed record ItemLookupMatch(int ItemId, string ItemName, string Class, string SubClass, int? Quality)
{
    public string WowheadUrl => FormattableString.Invariant($"https://www.wowhead.com/forever/item={ItemId}");
}
