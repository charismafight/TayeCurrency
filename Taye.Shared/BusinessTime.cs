using System;

namespace Taye.Shared;

/// <summary>
/// 统一业务时区（UTC+8）与 UTC 存储之间的日期边界转换。
/// 数据库中的 Date 字段始终存储 UTC，按“天/周/月”统计时先换算到业务时区。
/// </summary>
public static class BusinessTime
{
    public static readonly TimeSpan UtcOffset = TimeSpan.FromHours(8);

    public static DateTimeOffset ToLocal(DateTimeOffset value) => value.ToOffset(UtcOffset);

    public static DateOnly GetLocalDate(DateTimeOffset value)
        => DateOnly.FromDateTime(value.ToOffset(UtcOffset).DateTime);

    public static DateTimeOffset GetDayStartUtc(DateOnly localDate)
        => new DateTimeOffset(localDate.ToDateTime(TimeOnly.MinValue), UtcOffset).ToUniversalTime();

    public static (DateTimeOffset Start, DateTimeOffset End) GetDayRangeUtc(DateOnly localDate)
    {
        var start = GetDayStartUtc(localDate);
        return (start, start.AddDays(1));
    }

    public static (DateTimeOffset Start, DateTimeOffset End) GetDayRangeUtc(DateTime localDate)
        => GetDayRangeUtc(DateOnly.FromDateTime(localDate));

    public static DateOnly GetTodayLocal(DateTimeOffset utcNow)
        => GetLocalDate(utcNow);

    public static DateOnly GetWeekStartLocal(DateTimeOffset utcNow)
    {
        var today = GetLocalDate(utcNow);
        var offset = ((int)today.DayOfWeek + 6) % 7; // Monday = 0, Sunday = 6
        return today.AddDays(-offset);
    }

    public static DateOnly GetMonthStartLocal(DateTimeOffset utcNow)
    {
        var today = GetLocalDate(utcNow);
        return new DateOnly(today.Year, today.Month, 1);
    }

    public static DateTimeOffset GetWeekStartUtc(DateTimeOffset utcNow)
        => GetDayStartUtc(GetWeekStartLocal(utcNow));

    public static DateTimeOffset GetMonthStartUtc(DateTimeOffset utcNow)
        => GetDayStartUtc(GetMonthStartLocal(utcNow));

    public static string GetPeriodKey(DateOnly localDate)
        => localDate.ToString("yyyy-MM-dd");

    public static string GetPeriodKey(DateTimeOffset utcNow)
        => GetPeriodKey(GetLocalDate(utcNow));
}
