using Core.Data.Entities;
using Core.Statistics;
using WoWAHStats.Services;

namespace WoWAHStats.Components.Pages;

public enum DayGroup { All, Weekday, Weekend }
internal readonly record struct HourGroup(int Hour, DayGroup Days);
internal sealed record LocalSlot(DateOnly Date, HourGroup Group, UtcSlot Bounds, ItemTimeSlotStatCache? Summary = null);

internal readonly record struct LocalWindow(DateOnly First, DateOnly Last)
{
    public static LocalWindow Resolve(ScanHistory history, Lookback lookback, TimeZoneInfo zone) =>
        Resolve(history.LastEligibleUtc ?? history.LastUtc, lookback, zone);

    public static LocalWindow Resolve(DateTime anchorUtc, Lookback lookback, TimeZoneInfo zone)
    {
        var anchor = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(anchorUtc, zone));
        return new(anchor.AddDays(lookback == Lookback.SevenDays ? -6 : -29), anchor);
    }

    public static DayGroup[] DayGroups(DayMode mode) => mode switch
    {
        DayMode.Compare => [DayGroup.Weekday, DayGroup.Weekend],
        DayMode.Weekdays => [DayGroup.Weekday],
        DayMode.Weekends => [DayGroup.Weekend],
        _ => [DayGroup.All]
    };

    public async Task<ILookup<HourGroup, LocalSlot>> GetGroupsAsync(TimeZoneInfo zone, DayMode mode,
        IArbitrageAnalyticsService analytics, HouseOption house, int itemId, CancellationToken token)
    {
        var slots = Slots(zone, mode).ToArray();
        var summaries = await analytics.GetSlotsAsync(house.Region, house.HouseId, itemId,
            slots.Select(s => s.Bounds).ToArray(), token);
        token.ThrowIfCancellationRequested();
        return slots.ToLookup(s => s.Group, s => s with { Summary = summaries[s.Bounds] });
    }

    public IEnumerable<LocalSlot> Slots(TimeZoneInfo zone, DayMode mode)
    {
        // Walk constant-offset UTC segments. The 14-hour margin also covers skipped or repeated midnights.
        var cursor = First.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(-14);
        var limit = Last.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(14);
        while (cursor < limit)
        {
            var offset = zone.GetUtcOffset(cursor);
            var local = TimeZoneInfo.ConvertTimeFromUtc(cursor, zone);
            var date = DateOnly.FromDateTime(local);
            var next = cursor.AddTicks(TimeSpan.TicksPerHour - local.Ticks % TimeSpan.TicksPerHour);
            if (zone.GetUtcOffset(next) != offset)
                next = Transition(zone, cursor, next, offset);

            var weekend = date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            var include = mode switch
            {
                DayMode.Weekdays => !weekend,
                DayMode.Weekends => weekend,
                _ => true
            };
            if (date >= First && date <= Last && include)
            {
                var days = mode == DayMode.All ? DayGroup.All : weekend ? DayGroup.Weekend : DayGroup.Weekday;
                yield return new(date, new(local.Hour, days), new(cursor, next));
            }
            cursor = next;
        }
    }

    private static DateTime Transition(TimeZoneInfo zone, DateTime before, DateTime after, TimeSpan oldOffset)
    {
        // The transition can split a clock hour, e.g. a 30-minute change on Lord Howe Island.
        while (after.Ticks - before.Ticks > 1)
        {
            var mid = before.AddTicks((after.Ticks - before.Ticks) / 2);
            if (zone.GetUtcOffset(mid) == oldOffset)
                before = mid;
            else
                after = mid;
        }
        return after;
    }
}
