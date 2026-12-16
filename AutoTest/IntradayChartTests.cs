using AutoTest.Utils;
using Core.Data.Entities;
using Core.Statistics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WoWAHStats.Components.Pages;
using WoWAHStats.Services;

namespace AutoTest;

public sealed partial class ImporterAuctionTests
{
    [Fact]
    public async Task IntradayPoolsLocalHoursAndCountsEmptyScansFromTheSelectedMarket()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"));
        var counter = new CommandCounter();
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider)
        {
            DbInterceptors = [counter]
        };
        using var scope = app.Services.CreateScope();
        var data = scope.ServiceProvider.GetRequiredService<IntradayChartData>();
        db.AuctionHouses.AddRange(new AuctionHouse { Region = "eu", HouseId = 123 },
            new AuctionHouse { Region = "eu", HouseId = 124 }, new AuctionHouse { Region = "us", HouseId = 123 });
        AddScreenerSnapshot(db, 1, May(4, 10), [Listing(1, 100, 10), Listing(1, 200, 30)], upstreamUtc: May(4, 6));
        AddScreenerSnapshot(db, 2, May(5, 6), [Listing(1, 200, 40)]);
        AddScreenerSnapshot(db, 3, May(2, 6), [Listing(1, 200, 35)]);
        AddScreenerSnapshot(db, 4, May(5, 7), [Listing(1, 100, 35)]);
        await db.SaveChangesAsync();

        var window = new LocalWindow(new(2026, 5, 2), new(2026, 5, 8));
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");
        var house = new HouseOption("eu", 123, "House");
        counter.Commands = 0;
        var initial = await data.LoadAsync(house, 1, window, zone, DayMode.Compare, default);
        Assert.Equal(2, counter.Commands);
        counter.Commands = 0;
        await data.LoadAsync(house, 1, window, zone, DayMode.Compare, default);
        Assert.Equal(1, counter.Commands);
        Assert.Equal(25, initial.Bands!.Brackets.Count);
        var weekday = initial.Plots[0].Hours[8];
        Assert.Equal((100m, 200m, 5m, 35m), (weekday.P5, weekday.Median, weekday.BandAverages[0], weekday.BandAverages[^1]));
        var weekend = initial.Plots[1].Hours[8];
        Assert.Equal((200m, 200m, 35m), (weekend.P5, weekend.Median, weekend.BandAverages[^1]));
        Assert.Equal(1d, initial.Intensity(weekday.BandAverages[^1]));
        Assert.Equal(initial.Intensity(weekday.BandAverages[^1]), initial.Intensity(weekend.BandAverages[^1]));
        Assert.Equal((100m, 35m), (initial.Plots[0].Hours[9].P5, initial.Plots[0].Hours[9].TotalAverage));

        AddScreenerSnapshot(db, 5, May(6, 6), [Listing(1, 0, 100), Listing(1, 110, 0), Listing(2, 100, 100)]);
        AddScreenerSnapshot(db, 6, May(7, 6), [Listing(1, 300, 100)], region: "us");
        AddScreenerSnapshot(db, 7, May(8, 6), [Listing(1, 300, 100)], houseId: 124);
        AddScreenerSnapshot(db, 8, May(6, 8), []);
        var cycle = new AuctionImportCycle { StartedUtc = May(7, 6) };
        db.AuctionImportCycles.Add(cycle);
        await db.SaveChangesAsync();
        db.AuctionHouseImports.AddRange(
            Attempt(AuctionHouseImportStatus.Failed), Attempt(AuctionHouseImportStatus.Unchanged));
        await db.SaveChangesAsync();

        var view = await data.LoadAsync(house, 1, window, zone, DayMode.Weekdays, default);
        var plot = Assert.Single(view.Plots);
        var diluted = plot.Hours[8];
        Assert.Equal((100m, 200m, 10m / 3, 70m / 3, 80m / 3),
            (diluted.P5, diluted.Median, diluted.BandAverages[0], diluted.BandAverages[^1], diluted.TotalAverage));
        Assert.Null(plot.Hours[10].P5);
        Assert.Null(plot.Hours[11].P5);
        Assert.Equal(plot.Hours[10].BandAverages, plot.Hours[11].BandAverages);
        Assert.Equal(0, view.Intensity(0));

        AuctionHouseImport Attempt(AuctionHouseImportStatus status) => new()
        {
            CycleId = cycle.Id, Region = "eu", HouseId = 123, Ruleset = 15, HouseName = "House", Status = status
        };
    }

    [Fact]
    public async Task IntradayCalculatesPercentilesBeforeBinningAndTracksFoldedSupply()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"));
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider) { MaxPriceBands = 2 };
        using var scope = app.Services.CreateScope();
        var data = scope.ServiceProvider.GetRequiredService<IntradayChartData>();
        db.AuctionHouses.Add(new AuctionHouse { Region = "eu", HouseId = 123 });
        AddScreenerSnapshot(db, 1, May(8, 9), [Listing(1, 100, 4), Listing(1, 101, 1), Listing(1, 200, 95)]);
        AddScreenerSnapshot(db, 2, May(8, 10), [Listing(2, 10, 4), Listing(2, 20, 1), Listing(2, 30, 30),
            Listing(2, 40, 20), Listing(2, 50, 30), Listing(2, 60, 9), Listing(2, 70, 2), Listing(2, 80, 4)]);
        AddScreenerSnapshot(db, 3, May(8, 12), [Listing(3, 10, 1), Listing(3, 20, 98), Listing(3, 30, 1)]);
        await db.SaveChangesAsync();

        var window = new LocalWindow(new(2026, 5, 8), new(2026, 5, 8));
        var house = new HouseOption("eu", 123, "House");
        var originalPrices = await data.LoadAsync(house, 1, window, TimeZoneInfo.Utc, DayMode.All, default);
        Assert.Equal(new PriceBrackets(101, 200, 2), originalPrices.Bands!.Brackets);
        var hour = Assert.Single(originalPrices.Plots).Hours[9];
        Assert.Equal((101m, 200m), (hour.P5, hour.Median));
        Assert.Equal([5m, 95m], hour.BandAverages);

        var view = await data.LoadAsync(house, 2, window, TimeZoneInfo.Utc, DayMode.All, default);
        var bands = view.Bands!;
        Assert.Equal(new PriceBrackets(20, 70, 2), bands.Brackets);
        Assert.Equal((20m, 70m), (bands.AxisLower, bands.AxisUpper));
        hour = Assert.Single(view.Plots).Hours[10];
        Assert.Equal((20m, 40m), (hour.P5, hour.Median));
        Assert.InRange(bands.Y(hour.P5!.Value), 0, 100);
        Assert.Equal([55m, 45m], hour.BandAverages);
        Assert.Equal((4m, 4m, 100m), (hour.BelowAverage, hour.AboveAverage, hour.TotalAverage));
        Assert.Equal(hour.TotalAverage, hour.BandAverages.Sum());
        var equalPercentiles = await data.LoadAsync(house, 3, window, TimeZoneInfo.Utc, DayMode.All, default);
        Assert.Equal(new PriceBrackets(10, 30, 2), equalPercentiles.Bands!.Brackets);
    }

    [Fact]
    public async Task IntradayBandBoundsIncludeSparseHourlyExtremaAcrossBothDayGroups()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"));
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider);
        using var scope = app.Services.CreateScope();
        var data = scope.ServiceProvider.GetRequiredService<IntradayChartData>();
        db.AuctionHouses.Add(new AuctionHouse { Region = "eu", HouseId = 123 });
        AddScreenerSnapshot(db, 1, May(8, 8), [Listing(1, 20, 1)]);
        AddScreenerSnapshot(db, 2, May(8, 9), [Listing(1, 100, 1_000)]);
        AddScreenerSnapshot(db, 3, May(9, 8), [Listing(1, 230, 1), Listing(1, 250, 1)]);
        await db.SaveChangesAsync();

        var window = new LocalWindow(new(2026, 5, 8), new(2026, 5, 9));
        var house = new HouseOption("eu", 123, "House");
        var comparison = await data.LoadAsync(house, 1, window, TimeZoneInfo.Utc, DayMode.Compare, default);
        var bands = comparison.Bands!;
        Assert.Equal(new PriceBrackets(20, 250, 25), bands.Brackets);
        Assert.Equal((20m, 250m), (bands.AxisLower, bands.AxisUpper));
        var weekday = comparison.Plots.Single(plot => plot.Days == DayGroup.Weekday);
        var weekend = comparison.Plots.Single(plot => plot.Days == DayGroup.Weekend);
        Assert.Equal(1m, weekday.Hours[8].BandAverages[0]);
        Assert.Equal(1m, weekend.Hours[8].BandAverages[^1]);
        Assert.InRange(bands.Y(weekday.P5.Smoothed[8]!.Value), 0, 100);

        var weekdays = await data.LoadAsync(house, 1, window, TimeZoneInfo.Utc, DayMode.Weekdays, default);
        Assert.Equal(new PriceBrackets(20, 100, 25), weekdays.Bands!.Brackets);
        var weekends = await data.LoadAsync(house, 1, window, TimeZoneInfo.Utc, DayMode.Weekends, default);
        Assert.Equal(new PriceBrackets(230, 250, 20), weekends.Bands!.Brackets);
    }

    [Fact]
    public void IntradayPriceAxisDoesNotDependOnBandCount()
    {
        var coarse = IntradayBands.Create(20, 70, 2);
        var fine = IntradayBands.Create(20, 70, 25);
        Assert.Equal(new PriceBrackets(20, 70, 2), coarse.Brackets);
        Assert.Equal(new PriceBrackets(20, 70, 25), fine.Brackets);
        Assert.Equal((coarse.AxisLower, coarse.AxisUpper), (fine.AxisLower, fine.AxisUpper));
        Assert.Equal(100m, fine.BandY(0));
        Assert.Equal(0m, fine.BandY(fine.Brackets.Count));
    }

    [Fact]
    public void IntradayBandsKeepMinimumWidthAndCenterASinglePrice()
    {
        var narrow = IntradayBands.Create(100, 102, 25);
        Assert.Equal(new PriceBrackets(100, 102, 2), narrow.Brackets);
        Assert.Equal(0, narrow.Brackets.IndexOf(100.99m));
        Assert.Equal(1, narrow.Brackets.IndexOf(101));
        Assert.Equal(1, narrow.Brackets.IndexOf(102));
        var single = IntradayBands.Create(100, 100, 25);
        Assert.Equal((99m, 101m, 1), (single.AxisLower, single.AxisUpper, single.Brackets.Count));
        Assert.Equal(200m / 3, single.BandY(0));
        Assert.Equal(100m / 3, single.BandY(1));
        Assert.Equal(50m, single.Y(100));
        var minimumPrice = IntradayBands.Create(1, 1, 25);
        Assert.Equal((0m, 2m), (minimumPrice.AxisLower, minimumPrice.AxisUpper));
    }

    [Fact]
    public void IntradayCurveSmoothsRunsAndPreservesGaps()
    {
        var prices = new decimal?[24];
        (prices[1], prices[2], prices[3]) = (100, 120, 100);
        (prices[6], prices[7], prices[10]) = (100, 120, 140);
        var curve = IntradayCurve.Create(prices);
        Assert.Equal(110, curve.Smoothed[2]);
        Assert.Equal(120, prices[2]);
        Assert.Null(curve.Smoothed[4]);
        Assert.Equal([10], curve.Dots);
        Assert.Collection(curve.Segments,
            segment => Assert.Equal((1.5m, 2.5m, false), (segment.Start, segment.End, segment.IsLine)),
            segment => Assert.Equal((2.5m, 3.5m, false), (segment.Start, segment.End, segment.IsLine)),
            segment => Assert.Equal((6.5m, 7.5m, true, 100m, 120m),
                (segment.Start, segment.End, segment.IsLine, segment.From, segment.To)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IntradayCurveMatchesValueAndSlopeAtBothMidnightEdges(bool complete)
    {
        var prices = complete ? Enumerable.Repeat<decimal?>(100, 24).ToArray() : new decimal?[24];
        (prices[22], prices[23], prices[0], prices[1]) = (100, 120, 100, 100);
        var curve = IntradayCurve.Create(prices);
        Assert.Equal(110, curve.Smoothed[23]);
        Assert.Equal(105, curve.Smoothed[0]);
        var before = Assert.Single(curve.Segments, segment => segment.End == 24);
        var after = Assert.Single(curve.Segments, segment => segment.Start == 0);
        Assert.Equal(before.To, after.From);
        Assert.InRange(Math.Abs((before.To - before.SecondControl) - (after.FirstControl - after.From)), 0, 0.00000001m);
        prices[0] = null;
        Assert.DoesNotContain(IntradayCurve.Create(prices).Segments, segment => segment.Start == 0 || segment.End == 24);
    }

    [Fact]
    public async Task IntradayBandLimitMustBePositive()
    {
        await using var database = await new TestDbContextFactory().CreateDatabaseAsync();
        await using var db = database.CreateDbContext();
        using var provider = new SimulatedBattleNet(_ => throw new InvalidOperationException("Unexpected API request"));
        await using var app = new ImportTestApp(_storage.FullName, db.Database.GetConnectionString()!, provider) { MaxPriceBands = 0 };
        Assert.Contains("IntradayChart:MaxPriceBands",
            Assert.Throws<OptionsValidationException>(() => app.CreateHttpsClient()).Message);
    }
}
