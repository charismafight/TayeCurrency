using Microsoft.EntityFrameworkCore;
using Taye.Shared.Entities;
using Taye.Shared.DTOs;
using Taye.WebAPI.Data;
using Taye.WebAPI.Services;
using System.Text.Json;

namespace Taye.WebAPI.Services;

public class TaskService : ITaskService
{
    private readonly AppDbContext _context;
    private readonly ILogger<TaskService> _logger;
    private readonly ITimeZoneService _timeZoneService;

    private readonly List<TaskDefinition> _taskDefinitions = new()
    {
        new TaskDefinition
        {
            Id = "bedtime",
            Name = "按时上床睡觉",
            Icon = "🌙",
            Target = 1,
            DefaultCount = 0,
            ReasonMatches = new[] { "晚上21:30前" },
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
            DefaultCount = 2,
            ReasonMatches = Array.Empty<string>(),
            PunishMatches = new[] { "忘记洗脸", "洗澡时忘记洗脸" }
        },
    };

    public TaskService(AppDbContext context, ILogger<TaskService> logger, ITimeZoneService timeZoneService)
    {
        _context = context;
        _logger = logger;
        _timeZoneService = timeZoneService;
    }

    public async Task<TasksResponseDto> GetTodayTasksAsync(string? userId = null)
    {
        var todayUtcStart = _timeZoneService.GetTodayUtcStart();
        return await GetTasksByDateInternalAsync(todayUtcStart, userId);
    }

    public async Task<TasksResponseDto> GetTasksByDateAsync(DateTime date, string? userId = null)
    {
        var dateUtcStart = date.ToUniversalTime().Date;
        return await GetTasksByDateInternalAsync(dateUtcStart, userId);
    }

    private async Task<TasksResponseDto> GetTasksByDateInternalAsync(DateTime dateUtcStart, string? userId = null)
    {
        var periodKey = dateUtcStart.ToString("yyyy-MM-dd");
        var tasks = new List<TaskDto>();
        var allCompleted = true;

        foreach (var def in _taskDefinitions)
        {
            int completedCount = def.DefaultCount;

            if (def.ReasonMatches.Any())
            {
                var positiveCount = await _context.StarRecords
                    .Where(r => !r.IsDeleted
                        && r.Date.UtcDateTime >= dateUtcStart
                        && r.Date.UtcDateTime < dateUtcStart.AddDays(1)
                        && r.StarCount > 0
                        && def.ReasonMatches.Any(m => r.Reason.Contains(m)))
                    .CountAsync();
                completedCount += positiveCount;
            }

            if (def.PunishMatches.Any())
            {
                var punishCount = await _context.StarRecords
                    .Where(r => !r.IsDeleted
                        && r.Date.UtcDateTime >= dateUtcStart
                        && r.Date.UtcDateTime < dateUtcStart.AddDays(1)
                        && r.StarCount < 0
                        && def.PunishMatches.Any(m => r.Reason.Contains(m)))
                    .CountAsync();
                completedCount = Math.Max(0, completedCount - punishCount);
            }

            var isCompleted = completedCount >= def.Target;
            if (!isCompleted) allCompleted = false;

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
            .FirstOrDefaultAsync(t => t.PeriodKey == periodKey && t.TaskId == "daily_all" && t.UserId == userId);

        var bonusEarned = completion?.BonusEarned ?? false;

        if (allCompleted && !bonusEarned)
        {
            var bonusRecord = new StarRecord
            {
                Date = DateTimeOffset.UtcNow,
                StarCount = 1,
                Reason = "🎉 完成全部每日任务",
                Type = "Reward",
                Notes = "每日任务奖励",
                UserId = userId ?? "Taye",
                CreatedAt = DateTimeOffset.UtcNow
            };
            _context.StarRecords.Add(bonusRecord);
            await _context.SaveChangesAsync();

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
                    UserId = userId,
                    CreatedAt = DateTimeOffset.UtcNow
                };
                _context.TaskCompletions.Add(completion);
            }
            else
            {
                completion.BonusEarned = true;
                completion.UpdatedAt = DateTimeOffset.UtcNow;
            }
            await _context.SaveChangesAsync();
            bonusEarned = true;
        }

        if (allCompleted && completion == null)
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
                UserId = userId,
                CreatedAt = DateTimeOffset.UtcNow
            };
            _context.TaskCompletions.Add(completion);
            await _context.SaveChangesAsync();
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
        var todayUtcStart = _timeZoneService.GetTodayUtcStart();
        var periodKey = todayUtcStart.ToString("yyyy-MM-dd");

        var existing = await _context.TaskCompletions
            .Where(t => t.PeriodKey == periodKey && t.UserId == userId)
            .ToListAsync();

        if (existing.Any())
        {
            _context.TaskCompletions.RemoveRange(existing);
            await _context.SaveChangesAsync();
        }

        await GetTasksByDateInternalAsync(todayUtcStart, userId);
    }

    private class TaskDefinition
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Icon { get; set; } = string.Empty;
        public int Target { get; set; }
        public int DefaultCount { get; set; } = 0;
        public string[] ReasonMatches { get; set; } = Array.Empty<string>();
        public string[] PunishMatches { get; set; } = Array.Empty<string>();
    }
}
