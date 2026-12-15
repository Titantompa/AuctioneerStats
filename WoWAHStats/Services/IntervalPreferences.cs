namespace WoWAHStats.Services;

public enum Lookback { ThirtyDays, SevenDays }
public enum DayMode { All, Compare, Weekdays, Weekends }
internal readonly record struct IntervalPreferences(Lookback Lookback, DayMode Mode);
internal enum PlotLayout { SideBySide, Stacked }
internal readonly record struct IntradayPreferences(PlotLayout Layout, bool ExplanationCollapsed);
