using AuctioneerStats.Services;
using AuctioneerStats.Services.Models;

namespace AuctioneerStats.Components.Pages;

public enum HistoryLookback { SevenDays = 7, ThirtyDays = 30, All = 0 }

public enum HistoryDayMode { AllDays, Compare, Weekdays, Weekends }

public enum HistoryDayGroup { AllDays, Weekday, Weekend }

public sealed record DatedAuctionSlot(DateOnly LocalDate, UtcStatisticsSlot UtcBounds, AuctionSlotStatistics? Statistics);

public sealed record LocalAuctionHour(HistoryDayGroup DayGroup, int Hour, IReadOnlyList<DatedAuctionSlot> Slots);

public static class LocalAuctionHistory
{
    public static async Task<IReadOnlyList<LocalAuctionHour>> LoadAsync(IArbitrageAnalyticsService analytics,
        int factionId, int itemId, ItemSnapshotHistory history, TimeZoneInfo timeZone, HistoryLookback lookback,
        HistoryDayMode dayMode)
    {
        var dates = GetLocalDateRange(history, timeZone, lookback);
        var hours = GroupSlots(dates.Start, dates.End, timeZone, dayMode);
        var statistics = await analytics.GetSlotStatisticsAsync(factionId, itemId,
            hours.SelectMany(hour => hour.Slots).Select(slot => slot.UtcBounds).ToArray());
        return hours.Select(hour => hour with
        {
            Slots = hour.Slots.Select(slot => slot with { Statistics = statistics.GetValueOrDefault(slot.UtcBounds) })
                .ToArray()
        }).ToArray();
    }

    public static (DateOnly Start, DateOnly End) GetLocalDateRange(ItemSnapshotHistory history, TimeZoneInfo timeZone,
        HistoryLookback lookback)
    {
        var end = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(history.LatestUtc, timeZone));
        if (lookback == HistoryLookback.All)
        {
            return (DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(history.EarliestUtc, timeZone)), end);
        }

        return (DateOnly.FromDayNumber(Math.Max(0, end.DayNumber - (int)lookback + 1)), end);
    }

    public static IReadOnlyList<LocalAuctionHour> GroupSlots(DateOnly start, DateOnly end, TimeZoneInfo timeZone,
        HistoryDayMode dayMode)
    {
        HistoryDayGroup[] groups = dayMode switch
        {
            HistoryDayMode.Compare => [HistoryDayGroup.Weekday, HistoryDayGroup.Weekend],
            HistoryDayMode.Weekdays => [HistoryDayGroup.Weekday],
            HistoryDayMode.Weekends => [HistoryDayGroup.Weekend],
            _ => [HistoryDayGroup.AllDays]
        };
        var hours = groups.SelectMany(group => Enumerable.Range(0, 24)
            .Select(hour => (group, hour))).ToDictionary(key => key, _ => new List<DatedAuctionSlot>());
        var localStart = start.ToDateTime(TimeOnly.MinValue).Ticks;
        var localEnd = end.ToDateTime(TimeOnly.MinValue).Ticks + TimeSpan.TicksPerDay;

        // Cover all UTC instants that can map into the local date range, including around midnight transitions.
        var segmentStart = Math.Max(0, localStart - TimeSpan.TicksPerDay);
        var utcLimit = Math.Min(DateTime.MaxValue.Ticks, localEnd + TimeSpan.TicksPerDay);
        var offset = GetOffset(timeZone, segmentStart);
        for (var probe = segmentStart; probe < utcLimit;)
        {
            probe = Math.Min(utcLimit, probe + TimeSpan.TicksPerHour);
            var nextOffset = GetOffset(timeZone, probe);
            if (nextOffset == offset)
            {
                continue;
            }

            var transition = FindTransition(timeZone, Math.Max(segmentStart, probe - TimeSpan.TicksPerHour),
                probe, offset);
            AddSegment(segmentStart, transition, offset);
            segmentStart = transition;
            offset = nextOffset;
        }
        AddSegment(segmentStart, utcLimit, offset);

        return hours.Select(pair => new LocalAuctionHour(pair.Key.group, pair.Key.hour, pair.Value)).ToArray();

        void AddSegment(long utcStart, long utcEnd, long segmentOffset)
        {
            // Inside a constant-offset segment both local boundaries map uniquely. Clipping at the
            // transition preserves partial hours and separates the two occurrences of a repeated hour.
            var startTicks = Math.Max(localStart, utcStart + segmentOffset);
            var endTicks = Math.Min(localEnd, utcEnd + segmentOffset);
            while (startTicks < endTicks)
            {
                var local = new DateTime(startTicks);
                var date = DateOnly.FromDateTime(local);
                var endOfHour = startTicks - startTicks % TimeSpan.TicksPerHour + TimeSpan.TicksPerHour;
                var slotEnd = Math.Min(endOfHour, endTicks);
                var group = dayMode == HistoryDayMode.AllDays
                    ? HistoryDayGroup.AllDays
                    : date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday
                        ? HistoryDayGroup.Weekend
                        : HistoryDayGroup.Weekday;
                if (hours.TryGetValue((group, local.Hour), out var slots))
                {
                    slots.Add(new DatedAuctionSlot(date, new UtcStatisticsSlot(
                        new DateTime(startTicks - segmentOffset, DateTimeKind.Utc),
                        new DateTime(slotEnd - segmentOffset, DateTimeKind.Utc)), null));
                }
                startTicks = slotEnd;
            }
        }
    }

    private static long GetOffset(TimeZoneInfo timeZone, long utcTicks) =>
        timeZone.GetUtcOffset(new DateTime(utcTicks, DateTimeKind.Utc)).Ticks;

    private static long FindTransition(TimeZoneInfo timeZone, long before, long after, long previousOffset)
    {
        while (after - before > 1)
        {
            var middle = before + (after - before) / 2;
            if (GetOffset(timeZone, middle) == previousOffset)
            {
                before = middle;
            }
            else
            {
                after = middle;
            }
        }
        return after;
    }
}
