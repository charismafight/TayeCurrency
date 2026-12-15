using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Taye.Shared;
using Taye.Shared.Entities;
using Taye.WebAPI.Services;
using Xunit;

namespace Taye.WebAPI.Tests;

public class TaskServiceTests
{
    private static async Task AddTodayRecord(TestDb db, string reason, string type = "Gain", int starCount = 1, string? userId = null)
    {
        db.Context.StarRecords.Add(new StarRecord
        {
            Date = DateTimeOffset.UtcNow,
            StarCount = starCount,
            Reason = reason,
            Type = type,
            UserId = userId ?? Constants.DefaultUserName,
            CreatedAt = DateTimeOffset.UtcNow
        });
        await db.Context.SaveChangesAsync();
    }

    private static async Task AddAllDailyTasks(TestDb db, string? userId = null)
    {
        await AddTodayRecord(db, "晚上21:30前收好书包，洗漱完毕，换好睡衣，上自己的床", userId: userId);
        await AddTodayRecord(db, "吃饭光盘", userId: userId);
        await AddTodayRecord(db, "吃饭光盘", userId: userId);
        await AddTodayRecord(db, "主动完成常规作业", userId: userId);
        await AddTodayRecord(db, "吃完饭清理桌面并收碗", userId: userId);
    }

    [Fact]
    public async Task GetTodayTasks_IsReadOnly_AndRefreshAwardsBonusExactlyOnce()
    {
        using var db = new TestDb();
        await AddAllDailyTasks(db);
        var service = new TaskService(db.Context, NullLogger<TaskService>.Instance);

        var result = await service.GetTodayTasksAsync(Constants.DefaultUserName);

        Assert.True(result.AllCompleted);
        Assert.False(result.BonusEarned);
        Assert.Equal(0, await db.Context.TaskCompletions.CountAsync());
        Assert.Equal(5, await db.Context.StarRecords.CountAsync());

        await service.RefreshTodayTasksAsync(Constants.DefaultUserName);
        await service.RefreshTodayTasksAsync(Constants.DefaultUserName);
        var after = await service.GetTodayTasksAsync(Constants.DefaultUserName);

        Assert.True(after.BonusEarned);
        Assert.Equal(1, await db.Context.TaskCompletions.CountAsync(t => t.TaskId == "daily_all"));
        Assert.Equal(1, await db.Context.StarRecords.CountAsync(r => r.Reason == "🎉 完成全部每日任务"));
        var bonus = await db.Context.StarRecords.SingleAsync(r => r.Reason == "🎉 完成全部每日任务");
        Assert.Equal(Constants.DefaultUserName, bonus.UserId);
    }

    [Fact]
    public async Task GetTodayTasks_CountsOnlyCurrentUserRecords()
    {
        using var db = new TestDb();
        await AddAllDailyTasks(db);
        var service = new TaskService(db.Context, NullLogger<TaskService>.Instance);

        var tayeTasks = await service.GetTodayTasksAsync(Constants.DefaultUserName);
        var otherTasks = await service.GetTodayTasksAsync("Other");

        Assert.True(tayeTasks.AllCompleted);
        Assert.Equal(0, otherTasks.Tasks.Single(t => t.Id == "bedtime").Current);
        Assert.Equal(0, otherTasks.Tasks.Single(t => t.Id == "clean_plate").Current);
        Assert.False(otherTasks.AllCompleted);
    }

    [Fact]
    public async Task BrushTeeth_UsesDefaultCountAndPunishMatches()
    {
        using var db = new TestDb();
        var service = new TaskService(db.Context, NullLogger<TaskService>.Instance);

        var baseline = await service.GetTodayTasksAsync(Constants.DefaultUserName);
        var brushBaseline = baseline.Tasks.Single(t => t.Id == "brush_teeth");
        Assert.Equal(2, brushBaseline.Current);
        Assert.True(brushBaseline.IsCompleted);

        await AddTodayRecord(db, "晚上睡觉前忘记洗脸（或洗澡时忘记洗脸）", "Punish", -1);

        var afterPunish = await service.GetTodayTasksAsync(Constants.DefaultUserName);
        var brushAfter = afterPunish.Tasks.Single(t => t.Id == "brush_teeth");
        Assert.Equal(1, brushAfter.Current);
        Assert.False(brushAfter.IsCompleted);
    }
}
