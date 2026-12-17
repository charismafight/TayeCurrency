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

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public AchievementService(AppDbContext context, ILogger<AchievementService> logger)
    {
        _context = context;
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
    /// Recalculate progress independently from the permanent reward ledger.
    /// Check visible and hidden milestones and award new grants in one transaction.
    /// </summary>
    public async Task RecalculateAchievementsAsync(string? userId = null)
    {
        var effectiveUserId = Constants.NormalizeUserId(userId);
        await using var transaction = await _context.Database.BeginTransactionAsync();

        // PostgreSQL serializes recalculations across application instances for this
        // player. SQLite's test transaction already takes a database write lock.
        if (_context.Database.IsNpgsql())
        {
            await _context.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(1413568837, hashtext({effectiveUserId}))");
        }

        var rewardReasons = await _context.StarRecords
            .Where(r => r.UserId == effectiveUserId && r.StarCount > 0
                && (r.Notes == null || (r.Notes != "成就奖励" && r.Notes != "隐藏成就奖励")))
            .Select(r => r.Reason)
            .ToListAsync();

        var definitions = await _context.AchievementDefinitions
            .Where(a => a.IsActive)
            .OrderBy(a => a.SortOrder)
            .ToListAsync();

        var players = await _context.PlayerAchievements
            .Where(p => p.UserId == effectiveUserId)
            .ToDictionaryAsync(p => p.AchievementId);

        var historicalGrants = await _context.AchievementRewardGrants
            .Where(g => g.UserId == effectiveUserId)
            .Select(g => new { g.AchievementId, g.MilestoneIndex, g.IsVoided })
            .ToListAsync();
        var grants = historicalGrants.Select(g => (g.AchievementId, g.MilestoneIndex)).ToHashSet();
        var voided = historicalGrants.Where(g => g.IsVoided)
            .Select(g => (g.AchievementId, g.MilestoneIndex)).ToHashSet();

        // Preserve known unlocks even when coming from a legacy writer after rollback.
        foreach (var player in players.Values)
        {
            var def = definitions.FirstOrDefault(d => d.AchievementId == player.AchievementId);
            if (def is null || player.LastMilestoneIndex < 0)
                continue;
            var milestones = ReadMilestones(def);
            for (var index = 0; index <= player.LastMilestoneIndex && index < milestones.Count; index++)
                RegisterGrant(def.AchievementId, index);
        }

        foreach (var def in definitions.Where(d => !d.IsHidden))
        {
            var count = rewardReasons.Count(reason =>
                !string.IsNullOrEmpty(def.MatchReason)
                && reason.Contains(def.MatchReason, StringComparison.Ordinal));
            var milestones = ReadMilestones(def);
            var highestGranted = HighestGrant(def.AchievementId, milestones.Count);

            if (!players.ContainsKey(def.AchievementId) && count == 0 && highestGranted < 0)
                continue;

            var player = GetOrCreatePlayer(def);
            player.CurrentCount = count;
            player.UpdatedAt = DateTimeOffset.UtcNow;
            player.LastMilestoneIndex = Math.Max(player.LastMilestoneIndex, highestGranted);

            for (var index = 0; index < milestones.Count && count >= milestones[index].Count; index++)
            {
                if (voided.Contains((def.AchievementId, index)))
                    continue;
                player.LastMilestoneIndex = Math.Max(player.LastMilestoneIndex, index);
                if (RegisterGrant(def.AchievementId, index))
                    AddReward(def, milestones[index], isHidden: false);
            }
        }

        await _context.SaveChangesAsync();

        foreach (var def in definitions.Where(d => d.IsHidden))
        {
            var milestones = ReadMilestones(def);
            if (milestones.Count == 0 || voided.Contains((def.AchievementId, 0)))
                continue;

            if (!grants.Contains((def.AchievementId, 0)) &&
                !await EvaluateHiddenTriggerAsync(def.AchievementId, effectiveUserId))
                continue;

            var player = GetOrCreatePlayer(def);
            player.CurrentCount = Math.Max(1, player.CurrentCount);
            player.LastMilestoneIndex = Math.Max(0, player.LastMilestoneIndex);
            player.UpdatedAt = DateTimeOffset.UtcNow;

            if (RegisterGrant(def.AchievementId, 0))
                AddReward(def, milestones[0], isHidden: true);

            // The all-around trigger can see hidden achievements unlocked earlier in this pass.
            await _context.SaveChangesAsync();
        }

        await transaction.CommitAsync();

        int HighestGrant(string achievementId, int count) => grants
            .Where(g => g.AchievementId == achievementId && g.MilestoneIndex < count && !voided.Contains(g))
            .Select(g => g.MilestoneIndex)
            .DefaultIfEmpty(-1)
            .Max();

        bool RegisterGrant(string achievementId, int milestoneIndex)
        {
            if (!grants.Add((achievementId, milestoneIndex)))
                return false;
            _context.AchievementRewardGrants.Add(new AchievementRewardGrant
            {
                UserId = effectiveUserId,
                AchievementId = achievementId,
                MilestoneIndex = milestoneIndex
            });
            return true;
        }

        PlayerAchievement GetOrCreatePlayer(AchievementDefinition def)
        {
            if (players.TryGetValue(def.AchievementId, out var player))
                return player;
            player = new PlayerAchievement
            {
                AchievementId = def.AchievementId,
                Name = def.Name,
                UserId = effectiveUserId,
                CreatedAt = DateTimeOffset.UtcNow
            };
            _context.PlayerAchievements.Add(player);
            players.Add(def.AchievementId, player);
            return player;
        }

        void AddReward(AchievementDefinition def, MilestoneDto milestone, bool isHidden)
        {
            _context.StarRecords.Add(new StarRecord
            {
                Date = DateTimeOffset.UtcNow,
                StarCount = milestone.Bonus,
                Reason = isHidden
                    ? $"🎉 解锁隐藏成就: {def.Name}"
                    : $"🎉 解锁成就: {def.Name} - {milestone.Title}",
                Type = "Reward",
                Notes = isHidden ? "隐藏成就奖励" : "成就奖励",
                UserId = effectiveUserId,
                CreatedAt = DateTimeOffset.UtcNow
            });
        }
    }

    private static List<MilestoneDto> ReadMilestones(AchievementDefinition def)
        => JsonSerializer.Deserialize<List<MilestoneDto>>(def.MilestonesJson, _jsonOptions) ?? new();

    // Compatibility entry points share the same transactional recalculation.
    public Task CheckAndUnlockAchievementsAsync(string reason, string? userId = null)
        => RecalculateAchievementsAsync(userId);

    public Task CheckHiddenAchievementsAsync(string? userId = null)
        => RecalculateAchievementsAsync(userId);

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
