namespace WoWAHStats.Services;

internal enum Lookback { ThirtyDays, SevenDays }
internal enum DayMode { All, Compare, Weekdays, Weekends }
internal readonly record struct IntervalPreferences(Lookback Lookback, DayMode Mode);
internal enum PlotLayout { SideBySide, Stacked }
internal readonly record struct IntradayPreferences(PlotLayout Layout, bool ExplanationCollapsed);
