using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Taye.Shared;
using Taye.Shared.DTOs;
using Taye.WebAPI.Controllers;
using Taye.WebAPI.Services;
using Xunit;

namespace Taye.WebAPI.Tests;

public class StarRecordsControllerTests
{
    private sealed class StubFileUploadService : IFileUploadService
    {
        public Task<string?> SaveImageAsync(IFormFile file, string subFolder = "images")
            => Task.FromResult<string?>("star-images/stub.jpg");

        public void DeleteImage(string imagePath)
        {
        }
    }

    private static StarRecordsController CreateController(TestDb db)
    {
        return new StarRecordsController(
            db.Context,
            NullLogger<StarRecordsController>.Instance,
            new StubFileUploadService(),
            new ReasonTemplateService(db.Context, NullLogger<ReasonTemplateService>.Instance),
            new TaskService(db.Context, NullLogger<TaskService>.Instance),
            new AchievementService(db.Context, NullLogger<AchievementService>.Instance));
    }

    [Fact]
    public async Task CreateRecord_PersistsProvidedDateAndUserId()
    {
        using var db = new TestDb();
        var controller = CreateController(db);
        var date = new DateTimeOffset(2026, 7, 1, 8, 30, 0, TimeSpan.FromHours(8));

        var result = await controller.CreateRecord(new CreateUpdateStarRecordDto
        {
            Date = date,
            StarCount = 1,
            Reason = "普通记录",
            Type = "Gain",
            UserId = "Taye"
        });

        Assert.IsType<CreatedAtActionResult>(result.Result);
        var stored = await db.Context.StarRecords.SingleAsync();
        Assert.Equal(date.ToUniversalTime(), stored.Date);
        Assert.Equal("Taye", stored.UserId);
        Assert.Equal(TimeSpan.Zero, stored.Date.Offset);
    }

    [Fact]
    public async Task UpdateRecord_RecalculatesAchievements()
    {
        using var db = new TestDb();
        var controller = CreateController(db);
        var createResult = await controller.CreateRecord(new CreateUpdateStarRecordDto
        {
            Date = DateTimeOffset.UtcNow,
            StarCount = 12,
            Reason = "考试获得100分（满分100）",
            Type = "Gain",
            UserId = Constants.DefaultUserName
        });
        Assert.IsType<CreatedAtActionResult>(createResult.Result);

        var record = await db.Context.StarRecords.SingleAsync(r => r.Reason.StartsWith("考试获得100分"));
        await controller.UpdateRecord(record.Id, new CreateUpdateStarRecordDto
        {
            Date = record.Date,
            StarCount = 12,
            Reason = "已改为普通记录",
            Type = "Gain",
            UserId = Constants.DefaultUserName
        });

        var player = await db.Context.PlayerAchievements
            .SingleAsync(p => p.AchievementId == "perfect_score" && p.UserId == Constants.DefaultUserName);
        Assert.Equal(0, player.CurrentCount);
    }

    [Fact]
    public async Task DeleteRecord_RecalculatesAchievements()
    {
        using var db = new TestDb();
        var controller = CreateController(db);
        var createResult = await controller.CreateRecord(new CreateUpdateStarRecordDto
        {
            Date = DateTimeOffset.UtcNow,
            StarCount = 12,
            Reason = "考试获得100分（满分100）",
            Type = "Gain",
            UserId = Constants.DefaultUserName
        });
        Assert.IsType<CreatedAtActionResult>(createResult.Result);
        var record = await db.Context.StarRecords.SingleAsync(r => r.Reason.StartsWith("考试获得100分"));

        await controller.DeleteRecord(record.Id);

        var player = await db.Context.PlayerAchievements
            .SingleAsync(p => p.AchievementId == "perfect_score" && p.UserId == Constants.DefaultUserName);
        Assert.Equal(0, player.CurrentCount);
    }

    [Fact]
    public void StarRecordDto_ImageUrlPointsToStaticFilePath()
    {
        var dto = new StarRecordDto { ImagePath = "star-images/example.jpg" };

        Assert.Equal("/star-images/example.jpg", dto.ImageUrl);
    }
}
