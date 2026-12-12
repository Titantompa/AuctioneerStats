namespace WoWAHStats.Services;

internal enum Lookback { ThirtyDays, SevenDays }
internal enum DayMode { All, Compare, Weekdays, Weekends }
internal readonly record struct IntervalPreferences(Lookback Lookback, DayMode Mode);
