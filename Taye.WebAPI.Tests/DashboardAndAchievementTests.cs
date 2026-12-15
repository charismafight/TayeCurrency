using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Taye.Shared;
using Taye.Shared.Entities;
using Taye.WebAPI.Controllers;
using Taye.WebAPI.Services;
using Xunit;

namespace Taye.WebAPI.Tests;

public class DashboardAndAchievementTests
{
    [Fact]
    public async Task DashboardActivities_PunishFilterReturnsOnlyPunishRecords()
    {
        using var db = new TestDb();
        db.Context.StarRecords.AddRange(
            new StarRecord { Date = DateTimeOffset.UtcNow, StarCount = 2, Reason = "奖励", Type = "Gain", UserId = "Taye" },
            new StarRecord { Date = DateTimeOffset.UtcNow, StarCount = -1, Reason = "消费", Type = "Spend", UserId = "Taye" },
            new StarRecord { Date = DateTimeOffset.UtcNow, StarCount = -1, Reason = "惩罚", Type = "Punish", UserId = "Taye" });
        await db.Context.SaveChangesAsync();

        var controller = new DashboardController(
            db.Context,
            NullLogger<DashboardController>.Instance,
            new ReasonTemplateService(db.Context, NullLogger<ReasonTemplateService>.Instance),
            new LevelConfigService(db.Context),
            new TaskService(db.Context, NullLogger<TaskService>.Instance));

        var result = await controller.GetActivities("punish");

        var ok = Assert.IsType<OkObjectResult>(result.Result);
        var response = Assert.IsType<Taye.Shared.DTOs.APIResponse<Taye.Shared.DTOs.PagedResult<Taye.Shared.DTOs.DashboardActivityDto>>>(ok.Value);
        Assert.Single(response.Data!.Items);
        Assert.Equal("Punish", response.Data.Items[0].Type);
    }

    [Fact]
    public async Task AchievementService_HiddenSelfDisciplineDoesNotCountFutureCompletions()
    {
        using var db = new TestDb();
        var today = DateTimeOffset.UtcNow.UtcDateTime.Date;
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        for (var i = 0; i < 5; i++)
        {
            db.Context.TaskCompletions.Add(new TaskCompletion
            {
                TaskId = "daily_all",
                TaskName = "全部每日任务",
                PeriodType = "Daily",
                PeriodKey = monday.AddDays(7 + i).ToString("yyyy-MM-dd"),
                TargetCount = 5,
                CompletedCount = 5,
                IsCompleted = true,
                BonusEarned = true,
                UserId = Constants.DefaultUserName,
                CreatedAt = DateTimeOffset.UtcNow
            });
        }
        await db.Context.SaveChangesAsync();

        var service = new AchievementService(db.Context, NullLogger<AchievementService>.Instance);
        await service.CheckHiddenAchievementsAsync(Constants.DefaultUserName);

        Assert.False(await db.Context.PlayerAchievements
            .AnyAsync(p => p.AchievementId == "self_discipline" && p.UserId == Constants.DefaultUserName));
    }
}
