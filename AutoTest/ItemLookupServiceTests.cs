using AuctioneerStats.Data;
using AuctioneerStats.Data.Entities;
using AuctioneerStats.Services;
using AuctioneerStats.Services.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using InMemoryAuctionApp = AutoTest.AuctionPageHttpTests.InMemoryAuctionApp;

namespace AutoTest;

public sealed class ItemLookupServiceTests
{
    [Fact]
    public async Task FiltersWithinFactionAndReturnsDistinctMatchingItems()
    {
        await using var app = new InMemoryAuctionApp();
        await using var scope = app.Services.CreateAsyncScope();
        var lookup = scope.ServiceProvider.GetRequiredService<IItemLookupService>();
        var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var db = await factory.CreateDbContextAsync();

        var alliance = new Faction { Name = "_Alliance" };
        var horde = new Faction { Name = "_Horde" };
        var older = Scan(new DateTime(2026, 5, 7, 12, 0, 0, DateTimeKind.Utc), 'A');
        var newer = Scan(older.LatestScannedAt!.Value.AddDays(1), 'B');
        var thread = new ItemLookupMatch(100, "Dyed Wool Thread", 7, 1);
        var potion = new ItemLookupMatch(101, "Wool Dye Potion", 0, 1);
        var cloth = new ItemLookupMatch(102, "Wool_Cloth", 7, 2);
        var ore = new ItemLookupMatch(103, "Étain 50%", 7, 1);
        var hordeOnly = new ItemLookupMatch(104, "Wool Bandage", 7, 1);
        db.AuctionEntries.AddRange(
            Listing(older, alliance, thread with { ItemName = "Wool Thread" }),
            Listing(newer, alliance, thread), Listing(newer, alliance, thread),
            Listing(newer, alliance, potion), Listing(newer, alliance, cloth), Listing(newer, alliance, ore),
            Listing(newer, horde, hordeOnly), Listing(newer, horde, potion));
        await db.SaveChangesAsync();

        Assert.Equal(new[] { thread, potion, cloth, ore }, await lookup.FindItemsAsync(alliance.Id));
        Assert.Equal(new[] { thread, potion, cloth }, await lookup.FindItemsAsync(alliance.Id, "wOoL"));
        Assert.Equal(new[] { thread, cloth, ore }, await lookup.FindItemsAsync(alliance.Id, itemType: 7));
        Assert.Equal(new[] { thread, ore }, await lookup.FindItemsAsync(alliance.Id, itemType: 7, itemSubType: 1));
        Assert.Equal(thread, Assert.Single(await lookup.FindItemsAsync(alliance.Id, "wOOl", 7, 1)));
        Assert.Equal(potion, Assert.Single(await lookup.FindItemsAsync(alliance.Id, itemType: 0, itemSubType: 1)));
        Assert.Equal(ore, Assert.Single(await lookup.FindItemsAsync(alliance.Id, "étain 50%")));
        Assert.Equal(ore, Assert.Single(await lookup.FindItemsAsync(alliance.Id, "%")));
        Assert.Equal(cloth, Assert.Single(await lookup.FindItemsAsync(alliance.Id, "_")));
        Assert.Equal(new[] { hordeOnly, potion }, await lookup.FindItemsAsync(horde.Id, "wool"));
        Assert.Empty(await lookup.FindItemsAsync(alliance.Id, "Bandage"));
        Assert.Empty(await lookup.FindItemsAsync(alliance.Id, itemType: 7, itemSubType: 99));
        await Assert.ThrowsAsync<ArgumentException>("itemSubType", () => lookup.FindItemsAsync(alliance.Id, itemSubType: 1));
    }

    private static ImportedFile Scan(DateTime timestamp, char hashDigit) => new()
    {
        FileHash = new string(hashDigit, 64),
        OriginalFileName = "scan.lua",
        ImportedAt = timestamp,
        LatestScannedAt = timestamp,
        Succeeded = true
    };

    private static AuctionEntry Listing(ImportedFile file, Faction faction, ItemLookupMatch item) => new()
    {
        ImportedFile = file,
        Faction = faction,
        ItemId = item.ItemId,
        ItemName = item.ItemName,
        ItemType = item.ItemType,
        ItemSubType = item.ItemSubType,
        BuyoutPrice = 100,
        Quantity = 1,
        ScannedTimestamp = file.LatestScannedAt!.Value,
        LastScannedTimestamp = file.LatestScannedAt.Value
    };
}
