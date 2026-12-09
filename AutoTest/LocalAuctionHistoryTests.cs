using AuctioneerStats.Components.Pages;
using AuctioneerStats.Services.Models;

namespace AutoTest;

public sealed class LocalAuctionHistoryTests
{
    [Theory]
    [InlineData("Europe/Stockholm", 11, 0, 10, 23, 0)]
    [InlineData("America/New_York", 11, 23, 12, 4, 0)]
    [InlineData("Asia/Kolkata", 11, 0, 10, 18, 30)]
    public void ClassifiesByLocalDateAndPreservesOffsetMinutes(string zoneId, int localDay, int localHour,
        int utcDay, int utcHour, int utcMinute)
    {
        var date = new DateOnly(2025, 1, localDay);
        var hours = LocalAuctionHistory.GroupSlots(date, date, TimeZoneInfo.FindSystemTimeZoneById(zoneId),
            HistoryDayMode.Compare);
        var hour = hours.Single(group => group.Hour == localHour && group.DayGroup == HistoryDayGroup.Weekend);

        var slot = Assert.Single(hour.Slots);
        var startUtc = new DateTime(2025, 1, utcDay, utcHour, utcMinute, 0, DateTimeKind.Utc);
        Assert.Equal(date, slot.LocalDate);
        Assert.Equal(new UtcStatisticsSlot(startUtc, startUtc.AddHours(1)), slot.UtcBounds);
        Assert.Equal(DateTimeKind.Utc, slot.UtcBounds.StartUtc.Kind);
        Assert.Null(slot.Statistics);
    }

    [Theory]
    [InlineData(3, 30, 23, 0)]
    [InlineData(10, 26, 25, 2)]
    public void StockholmTransitionDayHasContinuousUtcCoverageAndKeepsBothRepeatedHours(int month, int day,
        int utcHours, int twoOClockSlots)
    {
        var date = new DateOnly(2025, month, day);
        var hours = LocalAuctionHistory.GroupSlots(date, date, TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm"),
            HistoryDayMode.AllDays);
        var slots = hours.SelectMany(hour => hour.Slots).Select(slot => slot.UtcBounds).ToArray();

        Assert.Equal(24, hours.Count);
        Assert.Equal(twoOClockSlots, hours.Single(hour => hour.Hour == 2).Slots.Count);
        Assert.Equal(utcHours, slots.Length);
        Assert.Equal(TimeSpan.FromHours(utcHours), slots[^1].EndUtc - slots[0].StartUtc);
        Assert.All(slots.Zip(slots.Skip(1)), pair => Assert.Equal(pair.First.EndUtc, pair.Second.StartUtc));
    }

    [Theory]
    [InlineData(4, 6, 1, 2, 24.5)]
    [InlineData(10, 5, 2, 1, 23.5)]
    public void LordHoweTransitionSplitsPartialHours(int month, int day, int localHour, int count, double utcHours)
    {
        var date = new DateOnly(2025, month, day);
        var hours = LocalAuctionHistory.GroupSlots(date, date,
            TimeZoneInfo.FindSystemTimeZoneById("Australia/Lord_Howe"), HistoryDayMode.AllDays);
        var slots = hours.Single(hour => hour.Hour == localHour).Slots;
        Assert.Equal(count, slots.Count);
        Assert.Contains(slots, slot => slot.UtcBounds.EndUtc - slot.UtcBounds.StartUtc == TimeSpan.FromMinutes(30));
        Assert.Equal(utcHours, hours.SelectMany(hour => hour.Slots)
            .Sum(slot => (slot.UtcBounds.EndUtc - slot.UtcBounds.StartUtc).TotalHours));
    }

    [Theory]
    [InlineData(HistoryDayMode.AllDays, 24, 4, 0, 0)]
    [InlineData(HistoryDayMode.Compare, 48, 0, 2, 2)]
    [InlineData(HistoryDayMode.Weekdays, 24, 0, 2, 0)]
    [InlineData(HistoryDayMode.Weekends, 24, 0, 0, 2)]
    public void DayModesKeepDatedSlotsWithinTheirHourAndDayGroup(HistoryDayMode mode, int columns, int allDays,
        int weekdays, int weekends)
    {
        var start = new DateOnly(2025, 1, 10);
        var end = start.AddDays(3);
        var hours = LocalAuctionHistory.GroupSlots(start, end, TimeZoneInfo.Utc, mode);
        var eight = hours.Where(hour => hour.Hour == 8).ToDictionary(hour => hour.DayGroup, hour => hour.Slots);

        Assert.Equal(columns, hours.Count);
        Assert.Equal(allDays, eight.GetValueOrDefault(HistoryDayGroup.AllDays)?.Count ?? 0);
        Assert.Equal(weekdays, eight.GetValueOrDefault(HistoryDayGroup.Weekday)?.Count ?? 0);
        Assert.Equal(weekends, eight.GetValueOrDefault(HistoryDayGroup.Weekend)?.Count ?? 0);
        Assert.All(eight.Values.SelectMany(slots => slots), slot =>
        {
            Assert.Equal(slot.LocalDate.ToDateTime(new TimeOnly(8, 0), DateTimeKind.Utc), slot.UtcBounds.StartUtc);
            Assert.Null(slot.Statistics);
        });
    }

    [Theory]
    [InlineData(HistoryLookback.SevenDays, 2025, 1, 5)]
    [InlineData(HistoryLookback.ThirtyDays, 2024, 12, 13)]
    [InlineData(HistoryLookback.All, 2024, 11, 1)]
    public void LookbackIncludesTheAnchorsLocalDate(HistoryLookback lookback, int year, int month, int day)
    {
        var history = new ItemSnapshotHistory(new DateTime(2024, 10, 31, 23, 30, 0, DateTimeKind.Utc),
            new DateTime(2025, 1, 10, 23, 30, 0, DateTimeKind.Utc), false);
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");
        var dates = LocalAuctionHistory.GetLocalDateRange(history, zone, lookback);

        Assert.Equal((new DateOnly(year, month, day), new DateOnly(2025, 1, 11)), dates);
    }
}
