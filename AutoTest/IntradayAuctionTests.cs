using AuctioneerStats.Components.Pages;
using AuctioneerStats.Components.Shared;
using AuctioneerStats.Data;
using AuctioneerStats.Data.Entities;
using AuctioneerStats.Services;
using AuctioneerStats.Services.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AutoTest;

public sealed class IntradayAuctionTests
{
    [Fact]
    public async Task ChartPoolsExactPricesAndUsesAllSuccessfulCoveredSnapshotsAsTheDenominator()
    {
        await using var app = new AuctionPageHttpTests.InMemoryAuctionApp();
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var import = services.GetRequiredService<IScanImportService>();
        var monday = new DateTime(2025, 1, 13, 8, 0, 0, DateTimeKind.Utc);
        await ArbitrageAnalyticsServiceTests.ImportListingsAsync(import, monday, "_Alliance",
            [(100, 1_000, 10), (100, 6_000, 30)]);
        await ArbitrageAnalyticsServiceTests.ImportListingsAsync(import, monday.AddDays(1), "_Alliance",
            [(100, 8_000, 40)]);
        await using var db = await services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        var faction = await db.Factions.SingleAsync();
        var analytics = services.GetRequiredService<IntradayAuctionService>();
        var slots = LocalAuctionHistory.GroupSlots(DateOnly.FromDateTime(monday), DateOnly.FromDateTime(monday.AddDays(6)),
            TimeZoneInfo.Utc, HistoryDayMode.Compare);

        async Task<IntradayChartData> LoadAsync() => IntradayChartData.Create(slots,
            await analytics.GetDistributionsAsync(faction.Id, 100,
                slots.Select(hour => hour.Slots.Select(slot => slot.UtcBounds).ToArray()).ToArray()));

        var chart = await LoadAsync();
        var pooled = chart.Groups[0].Hours[8];
        Assert.Equal(100, pooled.P5);
        Assert.Equal(200, pooled.P50);
        Assert.Equal(5, pooled.AverageUnits[0]);
        Assert.Equal(35, pooled.AverageUnits[^1]);
        Assert.All(chart.Groups[1].Hours, hour => Assert.False(hour.Observed));

        await ArbitrageAnalyticsServiceTests.ImportListingsAsync(import, monday.AddDays(2), "_Alliance",
            [(100, 0, 20)]);
        await ArbitrageAnalyticsServiceTests.ImportListingsAsync(import, monday.AddDays(3), "_Horde",
            [(100, 400, 40)]);
        db.FactionScanCoverages.Add(new FactionScanCoverage
        {
            Faction = faction, ImportedFile = new ImportedFile
            {
                OriginalFileName = "failed.lua", LatestScannedAt = monday.AddDays(4)
            }
        });
        await db.SaveChangesAsync();
        await ArbitrageAnalyticsServiceTests.ImportListingsAsync(import, monday.AddHours(1), "_Alliance",
            [(100, 400, 4), (100, 101, 1), (100, 19_000, 95)]);
        await ArbitrageAnalyticsServiceTests.ImportListingsAsync(import, monday.AddHours(2), "_Alliance",
            [(100, 1040, 10)]);
        await ArbitrageAnalyticsServiceTests.ImportListingsAsync(import, monday.AddHours(3), "_Alliance",
            [(101, 800, 1)]);
        await ArbitrageAnalyticsServiceTests.ImportListingsAsync(import, monday.AddHours(4), "_Alliance",
            [(100, 1_000, 10)]);
        await ArbitrageAnalyticsServiceTests.ImportListingsAsync(import, monday.AddHours(4).AddMinutes(5), "_Alliance",
            [(100, 1_000, 10)]);
        await ArbitrageAnalyticsServiceTests.ImportListingsAsync(import, monday.AddDays(5), "_Alliance",
            [(100, 1_000, 10)]);

        chart = await LoadAsync();
        var weekday = chart.Groups[0].Hours;
        Assert.Equal(pooled.P5, weekday[8].P5);
        Assert.Equal(pooled.P50, weekday[8].P50);
        Assert.Equal(10m / 3, weekday[8].AverageUnits[0]);
        Assert.Equal(70m / 3, weekday[8].AverageUnits[^1]);
        Assert.Equal(40m, pooled.AverageTotalUnits);
        Assert.Equal(101, weekday[9].P5);
        Assert.Equal(200, weekday[9].P50);
        Assert.Equal(5, weekday[9].AverageUnits[0]);
        Assert.Equal(100, weekday[9].AverageTotalUnits);
        Assert.Equal(104, chart.BandEdges[1]);
        Assert.Equal(0, weekday[10].AverageUnits[0]);
        Assert.Equal(10, weekday[10].AverageUnits[1]);
        Assert.True(weekday[11].Observed);
        Assert.Null(weekday[11].P5);
        Assert.Equal(0, weekday[11].AverageTotalUnits);
        Assert.Equal(chart.Groups[1].Hours[8].AverageUnits[0], weekday[12].AverageUnits[0]);
        Assert.Equal(95, chart.MaxAverageUnits);
        Assert.False(weekday[13].Observed);

        var singlePriceSlots = LocalAuctionHistory.GroupSlots(DateOnly.FromDateTime(monday.AddDays(5)),
            DateOnly.FromDateTime(monday.AddDays(5)), TimeZoneInfo.Utc, HistoryDayMode.Weekends);
        var singlePrice = IntradayChartData.Create(singlePriceSlots,
            await analytics.GetDistributionsAsync(faction.Id, 100,
                singlePriceSlots.Select(hour => hour.Slots.Select(slot => slot.UtcBounds).ToArray()).ToArray()));
        Assert.Equal(new decimal[] { 100, 100 }, singlePrice.BandEdges);
        Assert.Equal(95m, singlePrice.MinPrice);
        Assert.Equal(105m, singlePrice.MaxPrice);
        Assert.Equal(10, Assert.Single(singlePrice.Groups[0].Hours[8].AverageUnits));
    }

    [Fact]
    public void PriceAxisFitsThePlottedCurvesAndCountsSupplyAboveTheAxis()
    {
        var date = new DateOnly(2025, 1, 13);
        var hours = LocalAuctionHistory.GroupSlots(date, date.AddDays(6), TimeZoneInfo.Utc, HistoryDayMode.Compare);
        var volumes = hours.Select(hour => new IntradayHourDistribution()).ToArray();
        volumes[8].AddSnapshot();
        volumes[8].AddListing(10_000, 100);
        volumes[8].AddListing(500_000, 1);
        volumes[9].AddSnapshot();
        volumes[9].AddListing(12_000, 100);
        volumes[10].AddSnapshot();
        volumes[10].AddListing(10_000, 100);

        var weekday = IntradayChartData.Create(hours, volumes);
        Assert.Equal(100m, weekday.MinPrice);
        Assert.Equal(110.5m, weekday.MaxPrice);
        Assert.Equal(weekday.MaxPrice, weekday.BandEdges[^1]);
        var displayed = weekday.Groups[0].Hours;
        Assert.Equal(120, displayed[9].P50);
        Assert.Equal(101m, displayed[8].AverageTotalUnits);
        Assert.Equal(100m, displayed[8].AverageUnits.Sum());
        Assert.Equal(1m, displayed[8].AverageUnitsAboveRange);
        Assert.Equal(100m, displayed[9].AverageUnitsAboveRange);
        Assert.Equal(100m, weekday.MaxAverageUnits);

        volumes[24 + 8].AddSnapshot();
        volumes[24 + 8].AddListing(115, 1);
        var comparison = IntradayChartData.Create(hours, volumes);
        Assert.Equal(115.75m, comparison.MaxPrice);
        Assert.Equal(1m, comparison.Groups[1].Hours[8].AverageUnits[^2]);
    }

    [Fact]
    public void CurvesSmoothOnlyRunsWithThreeOrMorePoints()
    {
        var curve = IntradayPriceCurve.Create(Prices((4, 100), (5, 120), (6, 100), (9, 87), (15, 110), (16, 95)));

        Assert.Equal(new CurvePoint(9.5m, 87), Assert.Single(curve.Dots));
        Assert.Equal(3, curve.Segments.Length);
        Assert.Equal(110, curve.Segments[0].End.Price);
        Assert.Equal(110, curve.Segments[1].Start.Price);
        Assert.False(curve.Segments[0].IsStraight);
        Assert.True(curve.Segments[2].IsStraight);
        Assert.Equal(110, curve.Segments[2].Start.Price);
        Assert.Equal(95, curve.Segments[2].End.Price);
    }

    [Fact]
    public void MidnightWrapMatchesPriceAndSlopeWithAndWithoutGaps()
    {
        var prices = Prices((22, 100), (23, 120), (0, 100), (1, 100));
        var curve = IntradayPriceCurve.Create(prices);
        Assert.Equal(110, Assert.Single(curve.Segments, segment => segment.Start.Hour == 23.5m).Start.Price);
        Assert.Equal(105, Assert.Single(curve.Segments, segment => segment.End.Hour == 0.5m).End.Price);
        AssertMidnightJoin(curve);
        AssertMidnightJoin(IntradayPriceCurve.Create(
            Enumerable.Range(0, 24).Select(hour => prices[hour] ?? 125m).Select(price => (decimal?)price).ToArray()));
        prices[0] = null;
        Assert.DoesNotContain(IntradayPriceCurve.Create(prices).Segments,
            segment => segment.Start.Hour == 0 || segment.End.Hour == 24);
    }

    private static decimal?[] Prices(params (int Hour, decimal Price)[] points)
    {
        var prices = new decimal?[24];
        foreach (var (hour, price) in points)
        {
            prices[hour] = price;
        }
        return prices;
    }

    private static void AssertMidnightJoin(IntradayPriceCurve curve)
    {
        var right = Assert.Single(curve.Segments, segment => segment.End.Hour == 24);
        var left = Assert.Single(curve.Segments, segment => segment.Start.Hour == 0);
        Assert.Equal(left.Start.Price, right.End.Price);
        Assert.Equal((left.Control1.Price - left.Start.Price) / (left.Control1.Hour - left.Start.Hour),
            (right.End.Price - right.Control2.Price) / (right.End.Hour - right.Control2.Hour), 10);
    }
}
