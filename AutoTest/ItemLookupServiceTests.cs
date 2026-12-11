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
    public async Task FiltersLinkedItemsByFactionLiteralNameAndCategory()
    {
        await using var app = new InMemoryAuctionApp();
        await using var scope = app.Services.CreateAsyncScope();
        var lookup = scope.ServiceProvider.GetRequiredService<IItemLookupService>();
        var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var db = await factory.CreateDbContextAsync();

        var thread = new ItemLookupMatch(100, "Dyed Wool Thread", "Trade Goods", "Other", 2);
        var potion = new ItemLookupMatch(101, "Wool Dye Potion", "Consumable", "Other", null);
        var cloth = new ItemLookupMatch(102, "Wool_Cloth", "Trade Goods", "Cloth", null);
        var ore = new ItemLookupMatch(103, "Étain 50%", "Trade Goods", "Other", null);
        db.ItemData.AddRange(new[] { thread, potion, cloth, ore }.Select(item => new ItemData
        {
            ItemId = item.ItemId, Name = item.ItemName, Class = item.Class, SubClass = item.SubClass, Quality = item.Quality
        }));
        await db.SaveChangesAsync();

        var importer = scope.ServiceProvider.GetRequiredService<IScanImportService>();
        var scanTime = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        await ArbitrageAnalyticsServiceTests.ImportListingsAsync(importer, scanTime, "_Alliance",
            [(100, 10, 1), (100, 20, 1), (101, 10, 1), (102, 10, 1), (103, 10, 1)]);
        await ArbitrageAnalyticsServiceTests.ImportListingsAsync(importer, scanTime.AddDays(1), "_Alliance", [(200, 1, 1)]);
        await ArbitrageAnalyticsServiceTests.ImportListingsAsync(importer, scanTime, "_Horde", [(101, 10, 1)]);
        var alliance = await db.Factions.Where(faction => faction.Name == "_Alliance").Select(faction => faction.Id).SingleAsync();
        var horde = await db.Factions.Where(faction => faction.Name == "_Horde").Select(faction => faction.Id).SingleAsync();

        Assert.Equal(new[] { thread, potion, cloth, ore }, await lookup.FindItemsAsync(alliance));
        Assert.Equal(potion, Assert.Single(await lookup.FindItemsAsync(horde, "wOoL")));
        Assert.Equal(new[] { thread, potion, cloth }, await lookup.FindItemsAsync(alliance, "wOoL"));
        Assert.Equal(new[] { thread, cloth, ore }, await lookup.FindItemsAsync(alliance, itemClass: "Trade Goods"));
        Assert.Equal(new[] { thread, ore }, await lookup.FindItemsAsync(alliance, itemClass: "Trade Goods", subClass: "Other"));
        var match = Assert.Single(await lookup.FindItemsAsync(alliance, "wOOl", "Trade Goods", "Other"));
        Assert.Equal(thread, match);
        Assert.Equal("https://www.wowhead.com/forever/item=100", match.WowheadUrl);
        Assert.Equal(potion, Assert.Single(await lookup.FindItemsAsync(alliance, itemClass: "Consumable", subClass: "Other")));
        Assert.Equal(ore, Assert.Single(await lookup.FindItemsAsync(alliance, "étain 50%")));
        Assert.Equal(ore, Assert.Single(await lookup.FindItemsAsync(alliance, "%")));
        Assert.Equal(cloth, Assert.Single(await lookup.FindItemsAsync(alliance, "_")));
        Assert.Empty(await lookup.FindItemsAsync(alliance, itemClass: "Trade Goods", subClass: "Plate"));
        await Assert.ThrowsAsync<ArgumentException>("subClass", () => lookup.FindItemsAsync(alliance, subClass: "Other"));
    }
}
