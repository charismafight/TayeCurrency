using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Taye.Shared.Entities;
using Taye.WebAPI.Data;
using Taye.WebAPI.Services;
using Xunit;

namespace Taye.WebAPI.Tests;

public class AchievementRewardGrantTests
{
    private const string User = "SyntheticAchievementTest";
    private static AchievementService Service(AppDbContext db) => new(db, NullLogger<AchievementService>.Instance);

    private static StarRecord Score(string user = User) => new()
    {
        UserId = user, StarCount = 12, Type = "Reward",
        Reason = "考试获得100分 fixture", Date = DateTimeOffset.UtcNow
    };

    [Fact]
    public async Task Recalculate_VoidedVisibleAndHiddenGrantsStayVoided_WhileGenuineTierAdvances()
    {
        using var db = new TestDb();
        db.Context.AchievementRewardGrants.AddRange(
            new AchievementRewardGrant { UserId = User, AchievementId = "perfect_score", MilestoneIndex = 0 },
            new AchievementRewardGrant { UserId = User, AchievementId = "perfect_score", MilestoneIndex = 1, IsVoided = true },
            new AchievementRewardGrant { UserId = User, AchievementId = "bookworm", MilestoneIndex = 0, IsVoided = true });
        db.Context.StarRecords.Add(new StarRecord
        {
            UserId = User, StarCount = 1, Reason = "fixture historical tier 0",
            Notes = "成就奖励", Type = "Reward", Date = DateTimeOffset.UtcNow
        });
        db.Context.StarRecords.AddRange(Enumerable.Range(0, 5).Select(_ => Score()));
        db.Context.StarRecords.AddRange(Enumerable.Range(0, 5).Select(_ => new StarRecord
        {
            UserId = User, StarCount = -1, Type = "Spend",
            Reason = "雇佣爸爸读书 fixture", Date = DateTimeOffset.UtcNow
        }));
        await db.Context.SaveChangesAsync();

        await Service(db.Context).RecalculateAchievementsAsync(User);
        var visible = await db.Context.PlayerAchievements.SingleAsync();
        Assert.Equal(("perfect_score", 0), (visible.AchievementId, visible.LastMilestoneIndex));
        Assert.Equal(1, await db.Context.StarRecords.Where(r => r.Notes == "成就奖励").SumAsync(r => r.StarCount));

        db.Context.StarRecords.AddRange(Enumerable.Range(0, 5).Select(_ => Score()));
        await db.Context.SaveChangesAsync();
        await Service(db.Context).RecalculateAchievementsAsync(User);
        await Service(db.Context).RecalculateAchievementsAsync(User);
        Assert.Equal(2, (await db.Context.PlayerAchievements.SingleAsync()).LastMilestoneIndex);
        Assert.Equal(6, await db.Context.StarRecords.Where(r => r.Notes == "成就奖励").SumAsync(r => r.StarCount));
        Assert.False(await db.Context.StarRecords.AnyAsync(r => r.Notes == "隐藏成就奖励"));
        Assert.Equal(2, await db.Context.AchievementRewardGrants.CountAsync(g => g.IsVoided));
    }

    [Fact]
    public async Task Recalculate_AwardsEachSlotOnce_WithoutUndoingPreviousUnlocks()
    {
        using var db = new TestDb();
        var service = Service(db.Context);
        var first = Score();
        db.Context.StarRecords.Add(first);
        await db.Context.SaveChangesAsync();

        await service.RecalculateAchievementsAsync(User);
        await service.RecalculateAchievementsAsync(User);
        Assert.Equal(1, await db.Context.StarRecords.Where(r => r.Notes == "成就奖励").SumAsync(r => r.StarCount));

        first.IsDeleted = true;
        await db.Context.SaveChangesAsync();
        await service.RecalculateAchievementsAsync(User);
        var projection = await db.Context.PlayerAchievements.SingleAsync();
        Assert.Equal((0, 0), (projection.CurrentCount, projection.LastMilestoneIndex));

        db.Context.StarRecords.AddRange(Enumerable.Range(0, 5).Select(_ => Score()));
        await db.Context.SaveChangesAsync();
        await service.RecalculateAchievementsAsync(User);
        await service.RecalculateAchievementsAsync(User);
        Assert.Equal(4, await db.Context.StarRecords.Where(r => r.Notes == "成就奖励").SumAsync(r => r.StarCount));
        Assert.Equal(new[] { 0, 1 }, await db.Context.AchievementRewardGrants.OrderBy(g => g.MilestoneIndex)
            .Select(g => g.MilestoneIndex).ToArrayAsync());
    }

    [Fact]
    public async Task Recalculate_RestoresProjectionAfterRemoval_WithoutPayingAgain()
    {
        using var db = new TestDb();
        db.Context.StarRecords.Add(Score());
        await db.Context.SaveChangesAsync();
        await Service(db.Context).RecalculateAchievementsAsync(User);

        db.Context.PlayerAchievements.Remove(await db.Context.PlayerAchievements.SingleAsync());
        var payout = await db.Context.StarRecords.SingleAsync(r => r.Notes == "成就奖励");
        payout.IsDeleted = true;
        await db.Context.SaveChangesAsync();
        db.Context.ChangeTracker.Clear();

        await Service(db.Context).RecalculateAchievementsAsync(User);
        Assert.Equal(0, (await db.Context.PlayerAchievements.SingleAsync()).LastMilestoneIndex);
        Assert.Single(await db.Context.StarRecords.IgnoreQueryFilters().Where(r => r.Notes == "成就奖励").ToListAsync());
        Assert.False(await db.Context.StarRecords.AnyAsync(r => r.Notes == "成就奖励"));
    }

    [Fact]
    public async Task Recalculate_ImportsLegacyProgressWithoutPaying_AndSeparatesUsers()
    {
        using var db = new TestDb();
        db.Context.PlayerAchievements.Add(new PlayerAchievement
        {
            UserId = User, AchievementId = "perfect_score", Name = "old display name",
            CurrentCount = 1, LastMilestoneIndex = 0
        });
        db.Context.StarRecords.AddRange(Score(), Score("OtherSyntheticPlayer"));
        await db.Context.SaveChangesAsync();

        await Service(db.Context).RecalculateAchievementsAsync(User);
        await Service(db.Context).RecalculateAchievementsAsync("OtherSyntheticPlayer");
        var payout = await db.Context.StarRecords.SingleAsync(r => r.Notes == "成就奖励");
        Assert.Equal("OtherSyntheticPlayer", payout.UserId);
        Assert.Equal(2, await db.Context.AchievementRewardGrants.CountAsync());
    }

    [Fact]
    public async Task Recalculate_HiddenAndVisibleRollBackTogether_OnFailedAward()
    {
        using var db = new TestDb();
        db.Context.StarRecords.Add(Score());
        db.Context.StarRecords.AddRange(Enumerable.Range(0, 5).Select(_ => new StarRecord
        {
            UserId = User, StarCount = -1, Type = "Spend",
            Reason = "雇佣爸爸读书 fixture", Date = DateTimeOffset.UtcNow
        }));
        await db.Context.SaveChangesAsync();

        await db.Context.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER fail_hidden_reward BEFORE INSERT ON "StarRecords"
            WHEN NEW."Notes" = '隐藏成就奖励'
            BEGIN SELECT RAISE(ABORT, 'synthetic fixture failure'); END;
            """);
        await Assert.ThrowsAsync<DbUpdateException>(() => Service(db.Context).RecalculateAchievementsAsync(User));
        db.Context.ChangeTracker.Clear();

        Assert.Empty(await db.Context.AchievementRewardGrants.ToListAsync());
        Assert.Empty(await db.Context.PlayerAchievements.ToListAsync());
        Assert.False(await db.Context.StarRecords.AnyAsync(r => r.Notes == "成就奖励" || r.Notes == "隐藏成就奖励"));

        await db.Context.Database.ExecuteSqlRawAsync("DROP TRIGGER fail_hidden_reward");
        await Service(db.Context).RecalculateAchievementsAsync(User);
        await Service(db.Context).RecalculateAchievementsAsync(User);
        Assert.Equal(2, await db.Context.AchievementRewardGrants.CountAsync());
        Assert.Equal(4, await db.Context.StarRecords
            .Where(r => r.Notes == "成就奖励" || r.Notes == "隐藏成就奖励").SumAsync(r => r.StarCount));
    }

    [Fact]
    public async Task Recalculate_IndependentContextsConvergeToOneAward()
    {
        var path = Path.Combine(Path.GetTempPath(), $"taye-achievements-fixture-{Guid.NewGuid():N}.sqlite");
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={path};Pooling=False").Options;

        try
        {
            await using (var seed = new AppDbContext(options))
            {
                await seed.Database.EnsureCreatedAsync();
                seed.StarRecords.Add(Score());
                await seed.SaveChangesAsync();
            }

            await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
            {
                await using var independent = new AppDbContext(options);
                await Service(independent).RecalculateAchievementsAsync(User);
            })));

            await using var check = new AppDbContext(options);
            Assert.Single(await check.AchievementRewardGrants.ToListAsync());
            Assert.Single(await check.PlayerAchievements.ToListAsync());
            Assert.Single(await check.StarRecords.Where(r => r.Notes == "成就奖励").ToListAsync());
        }
        finally
        {
            File.Delete(path);
        }
    }
}
