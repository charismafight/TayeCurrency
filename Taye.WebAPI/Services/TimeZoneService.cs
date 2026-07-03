using System;
using Microsoft.AspNetCore.Http;

namespace Taye.WebAPI.Services;

public class TimeZoneService : ITimeZoneService
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly TimeZoneInfo _timeZone;

    public TimeZoneService(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
        var timezone = _httpContextAccessor.HttpContext?.Request.Headers["X-Timezone"].FirstOrDefault() ?? "Asia/Shanghai";
        _timeZone = TimeZoneInfo.FindSystemTimeZoneById(timezone);
    }

    public TimeZoneInfo GetTimeZone() => _timeZone;

    public DateTime GetTodayUtcStart()
    {
        var todayLocal = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, _timeZone).Date;
        return todayLocal.ToUniversalTime();
    }

    public DateTime GetTodayUtcEnd()
    {
        return GetTodayUtcStart().AddDays(1);
    }

    public DateTime GetWeekStartUtc()
    {
        var todayLocal = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, _timeZone).Date;
        var startOfWeek = todayLocal.AddDays(-(int)todayLocal.DayOfWeek + 1);
        return startOfWeek.ToUniversalTime();
    }
}
