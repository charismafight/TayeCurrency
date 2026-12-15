using Microsoft.EntityFrameworkCore;
using Taye.Shared;
using Taye.Shared.DTOs;
using Taye.Shared.Entities;
using Taye.WebAPI.Data;

namespace Taye.WebAPI.Services;

public class TaskService : ITaskService
{
    private readonly AppDbContext _context;
    private readonly ILogger<TaskService> _logger;

    private readonly List<TaskDefinition> _taskDefinitions = new()
    {
        new TaskDefinition
        {
            Id = "bedtime",
            Name = "按时上床睡觉",
            Icon = "🌙",
            Target = 1,
            DefaultCount = 0,
            ReasonMatches = new[] { "晚上21:30前收好书包，洗漱完毕，换好睡衣，上自己的床" },
            PunishMatches = Array.Empty<string>()
        },
        new TaskDefinition
        {
            Id = "clean_plate",
            Name = "光盘行动",
            Icon = "🍽️",
            Target = 2,
            DefaultCount = 0,
            ReasonMatches = new[] { "吃饭光盘" },
            PunishMatches = Array.Empty<string>()
        },
        new TaskDefinition
        {
            Id = "homework",
            Name = "主动完成作业",
            Icon = "📋",
            Target = 1,
            DefaultCount = 0,
            ReasonMatches = new[] { "主动完成常规作业" },
            PunishMatches = Array.Empty<string>()
        },
        new TaskDefinition
        {
            Id = "tidy_table",
            Name = "整理餐桌",
            Icon = "🧹",
            Target = 1,
            DefaultCount = 0,
            ReasonMatches = new[] { "吃完饭清理桌面并收碗" },
            PunishMatches = Array.Empty<string>()
        },
        new TaskDefinition
        {
            Id = "brush_teeth",
            Name = "洗脸刷牙",
            Icon = "🪥",
            Target = 2,
            DefaultCount = 2,  // 无正向奖励模板，默认按完成 2 次计算
            ReasonMatches = Array.Empty<string>(),
            PunishMatches = new[] { "忘记洗脸", "忘记刷牙" }
        },
    };

    public TaskService(AppDbContext context, ILogger<TaskService> logger)
    {
        _context = context;
        _logger = logger;
    }

    public Task<TasksResponseDto> GetTodayTasksAsync(string? userId = null)
    {
        var today = BusinessTime.GetTodayLocal(DateTimeOffset.UtcNow);
        return GetTasksByDateInternalAsync(today, userId, awardBonus: false);
    }

    public Task<TasksResponseDto> GetTasksByDateAsync(DateTime date, string? userId = null)
    {
        var localDate = DateOnly.FromDateTime(date);
        return GetTasksByDateInternalAsync(localDate, userId, awardBonus: false);
    }

    private async Task<TasksResponseDto> GetTasksByDateInternalAsync(DateOnly localDate, string? userId, bool awardBonus)
    {
        var effectiveUserId = Constants.NormalizeUserId(userId);
        var periodKey = BusinessTime.GetPeriodKey(localDate);
        var (dayStart, dayEnd) = BusinessTime.GetDayRangeUtc(localDate);

        var records = await _context.StarRecords
            .Where(r => !r.IsDeleted
                && r.UserId == effectiveUserId
                && r.Date >= dayStart
                && r.Date < dayEnd)
            .Select(r => new { r.Reason, r.StarCount })
            .ToListAsync();

        var tasks = new List<TaskDto>();
        var allCompleted = true;

        foreach (var def in _taskDefinitions)
        {
            var positiveCount = records.Count(r =>
                r.StarCount > 0
                && def.ReasonMatches.Any(m => r.Reason.Contains(m)));

            var punishCount = records.Count(r =>
                r.StarCount < 0
                && def.PunishMatches.Any(m => r.Reason.Contains(m)));

            var completedCount = Math.Max(0, def.DefaultCount + positiveCount - punishCount);
            var isCompleted = completedCount >= def.Target;
            if (!isCompleted)
            {
                allCompleted = false;
            }

            tasks.Add(new TaskDto
            {
                Id = def.Id,
                Name = def.Name,
                Icon = def.Icon,
                Target = def.Target,
                Current = Math.Min(completedCount, def.Target),
                IsCompleted = isCompleted
            });
        }

        var completion = await _context.TaskCompletions
            .FirstOrDefaultAsync(t => t.TaskId == "daily_all"
                && t.PeriodKey == periodKey
                && t.UserId == effectiveUserId);

        var bonusEarned = completion?.BonusEarned ?? false;

        if (awardBonus && allCompleted && !bonusEarned)
        {
            var bonusRecord = new StarRecord
            {
                Date = DateTimeOffset.UtcNow,
                StarCount = 1,
                Reason = "🎉 完成全部每日任务",
                Type = "Reward",
                Notes = "每日任务奖励",
                UserId = effectiveUserId,
                CreatedAt = DateTimeOffset.UtcNow
            };
            _context.StarRecords.Add(bonusRecord);

            if (completion == null)
            {
                completion = new TaskCompletion
                {
                    TaskId = "daily_all",
                    TaskName = "全部每日任务",
                    PeriodType = "Daily",
                    PeriodKey = periodKey,
                    TargetCount = _taskDefinitions.Count,
                    CompletedCount = _taskDefinitions.Count,
                    IsCompleted = true,
                    BonusEarned = true,
                    UserId = effectiveUserId,
                    CreatedAt = DateTimeOffset.UtcNow
                };
                _context.TaskCompletions.Add(completion);
            }
            else
            {
                completion.CompletedCount = _taskDefinitions.Count;
                completion.IsCompleted = true;
                completion.BonusEarned = true;
                completion.UpdatedAt = DateTimeOffset.UtcNow;
            }

            await _context.SaveChangesAsync();
            bonusEarned = true;
        }

        return new TasksResponseDto
        {
            Date = periodKey,
            Tasks = tasks,
            AllCompleted = allCompleted,
            BonusStars = 1,
            BonusEarned = bonusEarned
        };
    }

    public async Task RefreshTodayTasksAsync(string? userId = null)
    {
        var today = BusinessTime.GetTodayLocal(DateTimeOffset.UtcNow);
        await GetTasksByDateInternalAsync(today, userId, awardBonus: true);
    }

    private class TaskDefinition
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Icon { get; set; } = string.Empty;
        public int Target { get; set; }

        // 默认完成次数（例如无正向奖励模板的习惯任务）
        public int DefaultCount { get; set; } = 0;

        // 正向匹配关键词（奖励记录）
        public string[] ReasonMatches { get; set; } = Array.Empty<string>();

        // 惩罚匹配关键词（惩罚记录）
        public string[] PunishMatches { get; set; } = Array.Empty<string>();
    }
}
