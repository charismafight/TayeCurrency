namespace Taye.WebAPI.Services;

public interface ITimeZoneService
{
    TimeZoneInfo GetTimeZone();
    DateTime GetTodayUtcStart();
    DateTime GetTodayUtcEnd();
    DateTime GetWeekStartUtc();
}
