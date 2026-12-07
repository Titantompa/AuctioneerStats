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
    public async Task FiltersCatalogItemsByLiteralNameAndCategoryBeforeAnyScans()
    {
        await using var app = new InMemoryAuctionApp();
        await using var scope = app.Services.CreateAsyncScope();
        var lookup = scope.ServiceProvider.GetRequiredService<IItemLookupService>();
        var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var db = await factory.CreateDbContextAsync();

        var thread = new ItemLookupMatch(100, "Dyed Wool Thread", "Trade Goods", "Other");
        var potion = new ItemLookupMatch(101, "Wool Dye Potion", "Consumable", "Other");
        var cloth = new ItemLookupMatch(102, "Wool_Cloth", "Trade Goods", "Cloth");
        var ore = new ItemLookupMatch(103, "Étain 50%", "Trade Goods", "Other");
        db.ItemData.AddRange(new[] { thread, potion, cloth, ore }.Select(item => new ItemData
        {
            ItemId = item.ItemId, Name = item.ItemName, Class = item.Class, SubClass = item.SubClass
        }));
        await db.SaveChangesAsync();

        Assert.False(await db.AuctionEntries.AnyAsync());
        Assert.Equal(new[] { thread, potion, cloth, ore }, await lookup.FindItemsAsync());
        Assert.Equal(new[] { thread, potion, cloth }, await lookup.FindItemsAsync("wOoL"));
        Assert.Equal(new[] { thread, cloth, ore }, await lookup.FindItemsAsync(itemClass: "Trade Goods"));
        Assert.Equal(new[] { thread, ore }, await lookup.FindItemsAsync(itemClass: "Trade Goods", subClass: "Other"));
        var match = Assert.Single(await lookup.FindItemsAsync("wOOl", "Trade Goods", "Other"));
        Assert.Equal(thread, match);
        Assert.Equal("https://www.wowhead.com/forever/item=100", match.WowheadUrl);
        Assert.Equal(potion, Assert.Single(await lookup.FindItemsAsync(itemClass: "Consumable", subClass: "Other")));
        Assert.Equal(ore, Assert.Single(await lookup.FindItemsAsync("étain 50%")));
        Assert.Equal(ore, Assert.Single(await lookup.FindItemsAsync("%")));
        Assert.Equal(cloth, Assert.Single(await lookup.FindItemsAsync("_")));
        Assert.Empty(await lookup.FindItemsAsync(itemClass: "Trade Goods", subClass: "Plate"));
        await Assert.ThrowsAsync<ArgumentException>("subClass", () => lookup.FindItemsAsync(subClass: "Other"));
    }
}
