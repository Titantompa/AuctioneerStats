using System.Net;
using System.Text.Json;
using System.Data.Common;
using AutoTest.Utils;
using Core.Data;
using Core.Data.Entities;
using Core.Statistics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WoWAHStats.Components.Pages;
using WoWAHStats.Services;
using static Core.Data.Entities.BattleNetRecipeItemKind;

namespace AutoTest;

public sealed partial class ImporterAuctionTests
{
    [Fact]
    public async Task RecipeDetailResolvesMarketsAndShowsVendorOnlyCatalog()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await SeedCraftingMarketAsync(db);
        AddVendorRecipe(db);
        await db.SaveChangesAsync();
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"),
            tokenStatus: HttpStatusCode.ServiceUnavailable);
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);
        using var client = app.CreateHttpsClient();
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/recipe/100")).StatusCode);
        await app.SeedSessionAsync(client);

        var page = await client.GetStringAsync("/recipe/100?region=EU");
        Assert.Contains("Potion", page);
        Assert.Contains("Crafts from current auction listings", page);
        Assert.Contains("/item/1?region=eu&amp;houseId=123", page);
        Assert.Contains("https://example.test/dust-eu.png", page);
        Assert.Contains("/recipe/100?region=us&amp;houseId=123", page);
        Assert.Contains("US Root", await client.GetStringAsync("/recipe/100?region=us&houseId=123"));
        var ambiguous = await client.GetStringAsync("/recipe/100?houseId=123");
        Assert.Contains("Choose a market", ambiguous);
        Assert.DoesNotContain("Ingredients and outputs", ambiguous);
        Assert.Contains("Unpriced", await client.GetStringAsync("/recipe/105?region=eu&houseId=123"));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/recipe/101?region=us")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/recipe/100?region=eu&houseId=888")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/recipe/999")).StatusCode);

        var regional = await client.GetStringAsync("/recipe/200?region=kr");
        Assert.Contains("Vendor price estimate", regional);
        Assert.Contains("Vendor sell-back estimate", regional);
        Assert.Contains("price and ROI chart", regional);
        Assert.Contains("data-series=\"Coarse Thread (vendor purchase)\"", regional);
        Assert.Contains("Vendor (", regional);
        Assert.DoesNotContain("data-series=\"Vendor\"", regional);
        Assert.Contains("300%", regional);
        Assert.DoesNotContain("class=\"supply-cell\"", regional);
        Assert.DoesNotContain("Smoothed P50", regional);
        Assert.Contains("Hourly auction statistics and scan capacity are unavailable", regional);
        Assert.DoesNotContain("href=\"/item/", regional);
        Assert.Empty(await db.RecipeProfitCache.ToListAsync());
        Assert.Contains("Vendor Alchemy", await client.GetStringAsync("/crafting?region=kr"));
        await using var scope = app.Services.CreateAsyncScope();
        var explorer = scope.ServiceProvider.GetRequiredService<CraftingExplorer>();
        var market = new RecipeMarket("kr", null);
        var profession = Assert.Single((await explorer.GetMarketAsync(market, default)).Professions);
        var estimates = await explorer.GetEstimatesAsync(market, profession, default);
        var estimate = Assert.Single(estimates[200]);
        Assert.Equal(new CraftingAmounts(5m, 20m), estimate.Amounts);
        Assert.Null(estimate.AverageAvailableVolume);
        var recipe = Assert.Single(profession.Recipes);
        var details = await explorer.GetDetailsAsync(market, recipe, default);
        Assert.Empty(details.ItemStats);
    }

    [Fact]
    public async Task HourlyRecipePricesPoolSupplyAndUseIndependentBuyHoursAndSharedSellHours()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        var tradeGood = CatalogItem(1, "Market input", 7, 9);
        tradeGood.PurchasePriceCopper = 5;
        tradeGood.PurchaseQuantity = 1;
        var pack = CatalogItem(3, "Vendor pack", 7, 9);
        pack.PurchasePriceCopper = 11;
        pack.PurchaseQuantity = 5;
        var output = CatalogItem(4, "Mixed output", 7, 9);
        output.SellPriceCopper = 20;
        db.BattleNetItems.AddRange(tradeGood, CatalogItem(2, "Second input", 7, 9), pack,
            output, CatalogItem(5, "Second output", 7, 9), CatalogItem(6, "Unpriced faction output", 7, 9));
        AddRecipe(db, "eu", 100, "Mixed recipe", CraftItem(1, Ingredient, null, 1, 2), CraftItem(1, Ingredient, .5m),
            CraftItem(2, Ingredient, 1), CraftItem(3, Ingredient, 1.5m),
            CraftItem(4, AllianceOutput, 1), CraftItem(5, AllianceOutput, 1), CraftItem(6, HordeOutput, 1));
        db.AuctionHouses.Add(new AuctionHouse { Region = "eu", HouseId = 123 });
        AddScreenerSnapshot(db, 1, May(7, 1), [Listing(1, 10, 1), Listing(4, 102, 9), Listing(5, 50, 9)]);
        AddScreenerSnapshot(db, 2, May(8, 1), [Listing(1, 30, 99)]);
        AddScreenerSnapshot(db, 3, May(8, 2), [Listing(2, 20, 1), Listing(4, 20, 9), Listing(5, 100, 9)]);
        AddScreenerSnapshot(db, 4, May(8, 3), [Listing(1, 40, 4), Listing(2, 25, 1), Listing(4, 100, 9), Listing(5, 20, 9)]);
        AddScreenerSnapshot(db, 5, May(8, 3), [Listing(1, 40, 13), Listing(2, 25, 7), Listing(3, 5, 9)]);
        AddScreenerSnapshot(db, 6, May(9, 1), [Listing(2, 20, 2)]);
        AddScreenerSnapshot(db, 7, May(7, 4), [Listing(1, 40, 4), Listing(2, 20, 1), Listing(3, 10, 5), Listing(5, 100, 9)]);
        AddScreenerSnapshot(db, 8, May(7, 5), [Listing(1, 40, 4), Listing(2, 20, 1), Listing(3, 10, 5), Listing(5, 20, 9)]);
        await db.SaveChangesAsync();
        var contexts = new FixedRecipeContexts(database);
        using var chartData = new IntradayChartData(contexts, Options.Create(new IntradayChartOptions()));
        var service = new RecipeProfit(contexts, new ImportClock(), chartData);
        var house = new HouseOption("eu", 123, "Alliance");
        var window = LocalWindow.Resolve(May(9, 1), Lookback.SevenDays, TimeZoneInfo.Utc);
        Assert.Equal(new DateOnly(2026, 5, 3), window.First);
        var weekdaySlots = Bucketize(window, TimeZoneInfo.Utc, DayMode.Compare, DayGroup.Weekday);
        var weekendSlots = Bucketize(window, TimeZoneInfo.Utc, DayMode.Compare, DayGroup.Weekend);
        var groups = (await service.GetAsync(house, 100, [weekdaySlots, weekendSlots], default))!;
        var weekday = groups[0];
        Assert.Equal(new RecipeBuy(1, 1, 30, 5), weekday.Buys[0]);
        Assert.Equal(new RecipeBuy(2, 2, 20, null), weekday.Buys[1]);
        // The vendor pack has an auction price on weekdays, so the other weekday hours retain gaps.
        Assert.Equal(new RecipeBuy(3, 3, 5, 3), weekday.Buys[2]);
        var alliance = weekday.Alternatives[0];
        Assert.Equal((1, 145L, 57L), (alliance.Hour, alliance.Revenue, alliance.CrossHourProfit));
        Assert.Equal(new RecipeHour(null, 145, null), alliance.Hours[1]);
        Assert.Equal(new RecipeHour(null, 115, null), alliance.Hours[2]);
        Assert.Equal(new RecipeHour(113, 114, 2), alliance.Hours[3]);
        Assert.Null(alliance.Roi[1]);
        Assert.Equal(1.5m / 112.5m * 100, alliance.Roi[3]);
        Assert.Equal(0m, alliance.Roi[4]);
        Assert.Equal(-76m / 115m * 100, alliance.Roi[5]);
        Assert.Equal(20m, alliance.VendorSales[4]);
        Assert.Null(weekday.Alternatives[1].Revenue);
        Assert.Null(weekday.Alternatives[1].BestSameHour);
        Assert.Equal(new RecipeBuy(1, null, 5, 5), groups[1].Buys[0]);
        Assert.Equal(new RecipeBuy(3, null, 3, 3), groups[1].Buys[2]);
        Assert.Equal(new RecipeHour(34, null, null), groups[1].Alternatives[0].Hours[1]);
        Assert.Equal(2.2m, groups[1].VendorPurchases[3]);
        Assert.Empty(weekday.VendorPurchases);

        var itemChart = await chartData.LoadAsync(house, 4, window, TimeZoneInfo.Utc, DayMode.Compare, default);
        var recipeView = (await service.GetViewAsync(house, 100, window, TimeZoneInfo.Utc, DayMode.Compare, default))!;
        Assert.Equal(itemChart.Bands, recipeView.Auction[4].Bands);
        Assert.Equal(itemChart.MaximumAverage, recipeView.Auction[4].MaximumAverage);
        Assert.Equal(itemChart.Plots[0].Hours[3].P5, recipeView.Auction[4].Plots[0].Hours[3].P5);
        Assert.Equal(itemChart.Plots[0].Hours[3].BandAverages, recipeView.Auction[4].Plots[0].Hours[3].BandAverages);
        Assert.NotEqual(recipeView.Auction[4].Bands, recipeView.Auction[5].Bands);
        Assert.Equal(alliance.Roi, recipeView.Groups[0].Alternatives[0].Roi);
        var recipe = await db.BattleNetRecipes.Include(row => row.Items).SingleAsync();
        var market = new RecipeMarket("eu", house);
        var items = await RecipeCatalog.ReadItemsAsync(db, market, db.BattleNetItems, default);
        var page = new RecipePageData([market], market, recipe, items);
        var charts = RecipeChart.Create(page, recipeView);
        Assert.Equal(["Mixed output", "Second output", "Unpriced faction output"], charts.Select(chart => chart.OutputName));
        Assert.Equal(3, charts.Select(chart => chart.OutputColor).Distinct().Count());
        Assert.Equal(20m, charts[0].Groups[0].VendorSellPrice);

        // A newly saved scan without recipe listings changes the supply denominator on a recipe cache hit.
        AddScreenerSnapshot(db, 9, May(7, 3), []);
        await db.SaveChangesAsync();
        var diluted = (await service.GetViewAsync(house, 100, window, TimeZoneInfo.Utc, DayMode.Compare, default))!;
        Assert.Equal(3m, diluted.Auction[4].Plots[0].Hours[3].TotalAverage);
        Assert.Equal(alliance.Roi, diluted.Groups[0].Alternatives[0].Roi);

        await db.BattleNetItems.Where(item => item.ItemId == 4)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.SellPriceCopper, 1000L));
        var revised = (await service.GetViewAsync(house, 100, window, TimeZoneInfo.Utc, DayMode.Compare, default))!;
        var revisedChart = RecipeChart.Create(page, revised)[0];
        Assert.Equal(1000m, revisedChart.Groups[0].VendorSellPrice);
        Assert.Equal(charts[0].PriceAxis, revisedChart.PriceAxis);

        Assert.Equal(new RecipeScanCapacity(May(9, 1), 0), await service.GetCapacityAsync(house, recipe, default));
        await db.CommoditySnapshots.Where(scan => scan.Id == 6).ExecuteDeleteAsync();
        Assert.Equal(new RecipeScanCapacity(May(8, 3), 6), await service.GetCapacityAsync(house, recipe, default));
    }

    [Fact]
    public async Task RecipeHourlyPricesMatchItemChartAtLocalClockTransitions()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await SeedCraftingMarketAsync(db);
        var contexts = new FixedRecipeContexts(database);
        var service = new RecipeProfit(contexts, new ImportClock());
        var chartData = new IntradayChartData(contexts, Options.Create(new IntradayChartOptions()));
        var house = new HouseOption("eu", 123, "Alliance");
        var stockholm = TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");
        var kathmandu = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kathmandu");
        var spring = new DateOnly(2026, 3, 29);
        var fall = new DateOnly(2026, 10, 25);
        var nepal = new DateOnly(2026, 10, 26);
        await Compare(spring, stockholm, 3, 101);
        await Compare(fall, stockholm, 2, 201);
        await Compare(nepal, kathmandu, 8, 301);

        async Task Compare(DateOnly date, TimeZoneInfo zone, int hour, int scanId)
        {
            var window = new LocalWindow(date, date);
            var slots = window.Slots(zone, DayMode.All).ToArray();
            var samples = slots.Where(slot => slot.Group.Hour == hour || slot.Group.Hour == hour + 1).ToArray();
            foreach (var (slot, index) in samples.Select((slot, index) => (slot, index)))
                AddScreenerSnapshot(db, scanId + index, slot.Bounds.StartUtc,
                    [Listing(1, index == 0 ? 10 : 50, index == 0 ? 1 : 100), Listing(2, 100, 2)]);
            await db.SaveChangesAsync();
            var chart = await chartData.LoadAsync(house, 1, window, zone, DayMode.All, default);
            var prices = (await service.GetAsync(house, 100, [Bucketize(window, zone, DayMode.All, DayGroup.All)], default))!;
            var estimate = Assert.Single(Assert.Single(prices).Alternatives);
            Assert.Equal(Assert.Single(chart.Plots).Hours.Select(value => (long?)(value.P5 * 2)),
                estimate.Hours.Select(value => value.Cost));
            if (date == fall)
                Assert.Equal(100L, estimate.Hours[2].Cost);
            if (date == spring)
                Assert.Equal(new RecipeHour(null, null, null), estimate.Hours[2]);
            if (date == nepal)
                Assert.Equal(15, samples[0].Bounds.StartUtc.Minute);
        }
    }

    [Fact]
    public async Task RecipeCacheAndVendorDataExpireAtTheirOwnCutoffs()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await SeedCraftingMarketAsync(db);
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"),
            tokenStatus: HttpStatusCode.ServiceUnavailable);
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider, runCleanup: true);
        app.Clock.SetUtcNow(new DateTimeOffset(May(9)));
        var cutoff = May(9, 1).AddDays(-30);
        var house = new HouseOption("eu", 123, "Alliance");
        var service = new RecipeProfit(new FixedRecipeContexts(database), app.Clock);
        await service.GetAsync(house, 100, [Bucket(0, new UtcSlot(May(8), May(8, 1)))], default);
        await service.GetAsync(house, 100, [Bucket(1, new UtcSlot(May(8, 1), May(8, 2)))], default);
        var ids = await db.RecipeProfitCache.OrderBy(row => row.Id).Select(row => row.Id).ToArrayAsync();
        await db.RecipeProfitCache.Where(row => row.Id == ids[0])
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.CalculatedUtc, cutoff));
        await db.RecipeProfitCache.Where(row => row.Id == ids[1])
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.CalculatedUtc, cutoff.AddTicks(1)));
        await db.BattleNetItems.Where(row => row.Namespace == "static-forever-eu" && row.ItemId == 1)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.PricingCheckedUtc, cutoff)
                .SetProperty(row => row.PurchasePriceCopper, 10L).SetProperty(row => row.PurchaseQuantity, 1L));
        _ = app.Services;
        Assert.Equal(ids[1], (await db.RecipeProfitCache.SingleAsync()).Id);
        var retained = await db.BattleNetItems.SingleAsync(row => row.Namespace == "static-forever-eu" && row.ItemId == 1);
        Assert.Null(retained.PricingCheckedUtc);
        Assert.Null(retained.PurchasePriceCopper);
        Assert.True(await db.BattleNetRecipes.AnyAsync(row => row.RecipeId == 100));
    }

    [Fact]
    public async Task RecipeCacheTracksUtcPartitionsListingChangesAndVendorPrices()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        await SeedCraftingMarketAsync(db);
        var clock = new ImportClock();
        var service = new RecipeProfit(new FixedRecipeContexts(database), clock);
        var house = new HouseOption("eu", 123, "Alliance");
        var first = new UtcSlot(May(8), May(8, 1));
        var second = new UtcSlot(May(8, 1), May(8, 2));
        var joined = Bucket(0, first, second);
        var split = Bucket(0, first);
        split[1] = [second];
        var omittedHour = Bucket(23, new UtcSlot(May(8, 23), May(9)));
        var initial = await service.GetAsync(house, 100, [joined, omittedHour], default);
        var entry = await db.RecipeProfitCache.AsNoTracking().SingleAsync();
        clock.Advance(TimeSpan.FromHours(1));
        var reordered = await service.GetAsync(house, 100, [omittedHour, Bucket(0, second, first)], default);
        Assert.Equal(JsonSerializer.Serialize(initial!.Reverse()), JsonSerializer.Serialize(reordered));
        Assert.Equal(entry.CalculatedUtc, (await db.RecipeProfitCache.AsNoTracking().SingleAsync()).CalculatedUtc);

        await service.GetAsync(house, 100, [split, omittedHour], default);
        await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Task.Run(() =>
            new RecipeProfit(new FixedRecipeContexts(database), clock).GetAsync(house, 100, [split, omittedHour], default))));
        Assert.Equal(2, await db.RecipeProfitCache.CountAsync());

        await ChangeSnapshot(10, May(8, 2), 1, 123, rollback: false);
        await ChangeSnapshot(11, May(8, 1), 7, 123, rollback: false);
        await ChangeSnapshot(12, May(8, 1), 1, 113, rollback: false);
        await ChangeSnapshot(13, May(8, 1), 2, 123, rollback: true);
        Assert.Equal(2, await db.RecipeProfitCache.CountAsync());
        await ChangeSnapshot(14, May(8, 1), 2, 123, rollback: false);
        Assert.Empty(await db.RecipeProfitCache.ToListAsync());
        var priced = (await service.GetAsync(house, 100, [split], default))![0];
        Assert.Equal(1, priced.Alternatives[0].Hour);
        await AuctionStatisticsInvalidation.ForExpiryAsync(db, db.CommoditySnapshots.Where(row => row.Id == 14), default);
        await db.CommoditySnapshots.Where(row => row.Id == 14).ExecuteDeleteAsync();
        Assert.Empty(await db.RecipeProfitCache.ToListAsync());

        await service.GetAsync(house, 100, [split], default);
        await db.BattleNetItems.Where(row => row.ItemId == 2 && row.Namespace == "static-forever-eu")
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.SellPriceCopper, 1000L));
        var vendor = (await service.GetAsync(house, 100, [split], default))![0].Alternatives[0];
        Assert.Equal(1000L, vendor.Revenue);
        Assert.Null(vendor.Hour);
        Assert.Equal(2, await db.RecipeProfitCache.CountAsync());

        var gate = new RecipeCacheWriteGate();
        var overlapping = new RecipeProfit(new FixedRecipeContexts(database, db.Database.GetConnectionString(), gate), clock);
        var calculating = Task.Run(() => overlapping.GetAsync(house, 100, [joined], default));
        Task? importing = null;
        try
        {
            await gate.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var attempted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            importing = Task.Run(() => ChangeSnapshot(15, May(8, 1), 2, 123, rollback: false, attempted));
            await attempted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(importing.IsCompleted);
        }
        finally
        {
            gate.Release.TrySetResult();
        }
        await calculating;
        await importing!;
        Assert.Empty(await db.RecipeProfitCache.ToListAsync());
        await service.GetAsync(house, 100, [split], default);
        await db.BattleNetRecipes.Where(row => row.RecipeId == 100 && row.Namespace == "static-forever-eu").ExecuteDeleteAsync();
        Assert.Empty(await db.RecipeProfitCache.ToListAsync());

        async Task ChangeSnapshot(long id, DateTime scanUtc, int item, int market, bool rollback,
            TaskCompletionSource? attempted = null)
        {
            await using var import = database.CreateDbContext();
            attempted?.TrySetResult();
            await using var transaction = await import.Database.BeginTransactionAsync();
            AddScreenerSnapshot(import, id, scanUtc, [Listing(item, 600, 4)], houseId: market);
            await import.SaveChangesAsync();
            await AuctionStatisticsInvalidation.ForImportAsync(import, await import.CommoditySnapshots.FindAsync(id)
                ?? throw new InvalidOperationException("Missing test snapshot"), default);
            if (!rollback)
                await transaction.CommitAsync();
        }
    }

    private static UtcSlot[][] Bucket(int hour, params UtcSlot[] slots)
    {
        var hours = Enumerable.Range(0, 24).Select(_ => Array.Empty<UtcSlot>()).ToArray();
        hours[hour] = slots;
        return hours;
    }

    private static UtcSlot[][] Bucketize(LocalWindow window, TimeZoneInfo zone, DayMode mode, DayGroup day)
    {
        var slots = window.Slots(zone, mode).ToLookup(slot => slot.Group, slot => slot.Bounds);
        return Enumerable.Range(0, 24).Select(hour => slots[new HourGroup(hour, day)].ToArray()).ToArray();
    }

    private static void AddVendorRecipe(AppDbContext db)
    {
        var input = CatalogItem(50, "Coarse Thread", 7, 9, "kr");
        input.PurchasePriceCopper = 25;
        input.PurchaseQuantity = 5;
        var output = CatalogItem(51, "Linen Shirt", 7, 9, "kr");
        output.SellPriceCopper = 20;
        db.BattleNetItems.AddRange(input, output);
        AddCraftingBranches(db, "kr", "Vendor Alchemy", (11, "Basics", [200]));
        AddRecipe(db, "kr", 200, "Linen tailoring", CraftItem(50, Ingredient, 1), CraftItem(51, Output, 1));
    }

    private sealed class FixedRecipeContexts(TestDbContextFactory.TestDatabase database, string? connection = null,
        DbCommandInterceptor? interceptor = null) : IDbContextFactory<AppDbContext>
    {
        public AppDbContext CreateDbContext() => interceptor is null ? database.CreateDbContext() :
            new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).AddInterceptors(interceptor).Options);
    }

    private sealed class RecipeCacheWriteGate : DbCommandInterceptor
    {
        public TaskCompletionSource Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.StartsWith("INSERT INTO \"RecipeProfitCache\"", StringComparison.Ordinal))
            {
                Waiting.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }
            return result;
        }
    }
}
