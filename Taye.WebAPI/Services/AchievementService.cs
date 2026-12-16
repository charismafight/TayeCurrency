using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Taye.Shared;
using Taye.Shared.DTOs;
using Taye.Shared.Entities;
using Taye.WebAPI.Data;

namespace Taye.WebAPI.Services;

public class AchievementService : IAchievementService
{
    private readonly AppDbContext _context;
    private readonly ILogger<AchievementService> _logger;

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public AchievementService(AppDbContext context, ILogger<AchievementService> logger)
    {
        _context = context;
        _logger = logger;
    }

    public async Task<List<AchievementDto>> GetPlayerAchievementsAsync(string? userId = null)
    {
        var effectiveUserId = Constants.NormalizeUserId(userId);
        var definitions = await _context.AchievementDefinitions
            .Where(a => a.IsActive)
            .OrderBy(a => a.SortOrder)
            .ToListAsync();

        var playerAchievements = await _context.PlayerAchievements
            .Where(p => p.UserId == effectiveUserId)
            .ToDictionaryAsync(p => p.AchievementId, p => p);

        var result = new List<AchievementDto>();

        foreach (var def in definitions.Where(d => !d.IsHidden))
        {
            var milestones = JsonSerializer.Deserialize<List<MilestoneDto>>(def.MilestonesJson, _jsonOptions) ?? new();
            var player = playerAchievements.GetValueOrDefault(def.AchievementId);

            var currentCount = player?.CurrentCount ?? 0;
            var unlockedIndex = player?.LastMilestoneIndex ?? -1;

            var nextMilestone = unlockedIndex + 1 < milestones.Count
                ? milestones[unlockedIndex + 1]
                : null;

            result.Add(new AchievementDto
            {
                Id = def.AchievementId,
                Name = def.Name,
                Icon = def.Icon,
                Category = def.Category,
                CurrentCount = currentCount,
                Milestones = milestones,
                UnlockedMilestoneIndex = unlockedIndex,
                IsUnlocked = unlockedIndex >= 0,
                IsHidden = def.IsHidden,
                NextMilestoneTitle = nextMilestone?.Title,
                NextMilestoneCount = nextMilestone?.Count
            });
        }

        return result;
    }

    /// <summary>
    /// 从当前有效记录重新计算全部成就进度，并只补发尚未解锁的里程碑奖励。
    /// 已解锁里程碑不会回退或重复发奖；当前计数会随记录修改/删除同步下降。
    /// </summary>
    public async Task RecalculateAchievementsAsync(string? userId = null)
    {
        var effectiveUserId = Constants.NormalizeUserId(userId);

        var rewardReasons = await _context.StarRecords
            .Where(r => !r.IsDeleted && r.UserId == effectiveUserId && r.StarCount > 0)
            .Select(r => r.Reason)
            .ToListAsync();

        var definitions = await _context.AchievementDefinitions
            .Where(a => a.IsActive && !a.IsHidden)
            .OrderBy(a => a.SortOrder)
            .ToListAsync();

        var players = await _context.PlayerAchievements
            .Where(p => p.UserId == effectiveUserId)
            .ToListAsync();

        foreach (var def in definitions)
        {
            var count = rewardReasons.Count(reason =>
                !string.IsNullOrEmpty(def.MatchReason)
                && reason.Contains(def.MatchReason, StringComparison.Ordinal));

            var player = players.FirstOrDefault(p => p.AchievementId == def.AchievementId);
            if (player == null && count == 0)
            {
                continue;
            }

            if (player == null)
            {
                player = new PlayerAchievement
                {
                    AchievementId = def.AchievementId,
                    Name = def.Name,
                    CurrentCount = 0,
                    LastMilestoneIndex = -1,
                    UserId = effectiveUserId,
                    CreatedAt = DateTimeOffset.UtcNow
                };
                _context.PlayerAchievements.Add(player);
                players.Add(player);
            }

            player.CurrentCount = count;
            player.UpdatedAt = DateTimeOffset.UtcNow;

            var milestones = JsonSerializer.Deserialize<List<MilestoneDto>>(def.MilestonesJson, _jsonOptions) ?? new();
            var nextIndex = player.LastMilestoneIndex + 1;

            while (nextIndex < milestones.Count && count >= milestones[nextIndex].Count)
            {
                player.LastMilestoneIndex = nextIndex;
                var milestone = milestones[nextIndex];

                _context.StarRecords.Add(new StarRecord
                {
                    Date = DateTimeOffset.UtcNow,
                    StarCount = milestone.Bonus,
                    Reason = $"🎉 解锁成就: {def.Name} - {milestone.Title}",
                    Type = "Reward",
                    Notes = "成就奖励",
                    UserId = effectiveUserId,
                    CreatedAt = DateTimeOffset.UtcNow
                });

                _logger.LogInformation("解锁成就: {Name} - {Title}", def.Name, milestone.Title);
                nextIndex++;
            }
        }

        await _context.SaveChangesAsync();
        await RecalculateHiddenAchievementsAsync(effectiveUserId);
    }

    // 兼容旧调用：现在统一执行幂等的全量重算
    public Task CheckAndUnlockAchievementsAsync(string reason, string? userId = null)
        => RecalculateAchievementsAsync(userId);

    public Task CheckHiddenAchievementsAsync(string? userId = null)
        => RecalculateAchievementsAsync(userId);

    private async Task RecalculateHiddenAchievementsAsync(string userId)
    {
        var hiddenDefs = await _context.AchievementDefinitions
            .Where(a => a.IsActive && a.IsHidden)
            .OrderBy(a => a.SortOrder)
            .ToListAsync();

        foreach (var def in hiddenDefs)
        {
            var alreadyUnlocked = await _context.PlayerAchievements
                .AnyAsync(p => p.AchievementId == def.AchievementId
                    && p.UserId == userId
                    && p.LastMilestoneIndex >= 0);

            if (alreadyUnlocked)
            {
                continue;
            }

            if (!await EvaluateHiddenTriggerAsync(def.AchievementId, userId))
            {
                continue;
            }

            var milestones = JsonSerializer.Deserialize<List<MilestoneDto>>(def.MilestonesJson, _jsonOptions) ?? new();
            if (milestones.Count == 0)
            {
                continue;
            }

            _context.PlayerAchievements.Add(new PlayerAchievement
            {
                AchievementId = def.AchievementId,
                Name = def.Name,
                CurrentCount = 1,
                LastMilestoneIndex = 0,
                UserId = userId,
                CreatedAt = DateTimeOffset.UtcNow
            });

            _context.StarRecords.Add(new StarRecord
            {
                Date = DateTimeOffset.UtcNow,
                StarCount = milestones[0].Bonus,
                Reason = $"🎉 解锁隐藏成就: {def.Name}",
                Type = "Reward",
                Notes = "隐藏成就奖励",
                UserId = userId,
                CreatedAt = DateTimeOffset.UtcNow
            });

            await _context.SaveChangesAsync();
            _logger.LogInformation("解锁隐藏成就: {Name}", def.Name);
        }
    }

    private async Task<bool> EvaluateHiddenTriggerAsync(string achievementId, string userId)
    {
        return achievementId switch
        {
            "early_bird" => await CheckEarlyBirdAsync(userId),
            "bookworm" => await CheckBookwormAsync(userId),
            "self_discipline" => await CheckSelfDisciplineAsync(userId),
            "all_around" => await CheckAllAroundAsync(userId),
            _ => false
        };
    }

    private async Task<bool> CheckEarlyBirdAsync(string userId)
    {
        // 连续 3 个业务日（UTC+8）都有 21:30 前上床记录
        var today = BusinessTime.GetTodayLocal(DateTimeOffset.UtcNow);
        var startLocal = today.AddDays(-2);
        var (startUtc, _) = BusinessTime.GetDayRangeUtc(startLocal);
        var (_, endUtc) = BusinessTime.GetDayRangeUtc(today);

        var recordDates = await _context.StarRecords
            .Where(r => r.UserId == userId
                && !r.IsDeleted
                && r.StarCount > 0
                && r.Date >= startUtc
                && r.Date < endUtc
                && r.Reason.Contains("21:30前"))
            .Select(r => r.Date)
            .ToListAsync();

        var localDates = recordDates.Select(BusinessTime.GetLocalDate).ToHashSet();
        return localDates.Contains(today)
            && localDates.Contains(today.AddDays(-1))
            && localDates.Contains(today.AddDays(-2));
    }

    private async Task<bool> CheckBookwormAsync(string userId)
    {
        var count = await _context.StarRecords
            .Where(r => r.UserId == userId
                && !r.IsDeleted
                && r.Reason.Contains("雇佣爸爸读书"))
            .CountAsync();
        return count >= 5;
    }

    private async Task<bool> CheckSelfDisciplineAsync(string userId)
    {
        // 本周（UTC+8，周一至周日）每日任务全部完成 ≥ 5 天
        var mondayLocal = BusinessTime.GetWeekStartLocal(DateTimeOffset.UtcNow);
        var sundayLocal = mondayLocal.AddDays(6);
        var mondayKey = BusinessTime.GetPeriodKey(mondayLocal);
        var sundayKey = BusinessTime.GetPeriodKey(sundayLocal);

        var completions = await _context.TaskCompletions
            .Where(t => t.UserId == userId
                && t.TaskId == "daily_all"
                && t.PeriodType == "Daily"
                && t.IsCompleted
                && t.PeriodKey.CompareTo(mondayKey) >= 0
                && t.PeriodKey.CompareTo(sundayKey) <= 0)
            .CountAsync();
        return completions >= 5;
    }

    private async Task<bool> CheckAllAroundAsync(string userId)
    {
        var count = await _context.PlayerAchievements
            .Where(p => p.UserId == userId
                && p.AchievementId != "all_around"
                && p.LastMilestoneIndex >= 0)
            .CountAsync();
        return count >= 3;
    }
}
