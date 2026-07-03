using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Taye.Shared.Entities;
using Taye.Shared.DTOs;
using Taye.WebAPI.Data;
using Taye.WebAPI.Services;
using System.Threading.Tasks;
using Taye.Shared;

namespace Taye.WebAPI.Controllers;

[ApiController]
[Route("api/[controller]")]
[Produces("application/json")]
public class StarRecordsController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly ILogger<StarRecordsController> _logger;
    private readonly IFileUploadService _fileUploadService;
    private readonly IReasonTemplateService _reasonTemplateService;
    private readonly ITaskService _taskService;
    private readonly IAchievementService _achievementService;
    private readonly ITimeZoneService _timeZoneService;

    public StarRecordsController(
        AppDbContext context,
        ILogger<StarRecordsController> logger,
        IFileUploadService fileUploadService,
        IReasonTemplateService reasonTemplateService,
        ITaskService taskService,
        IAchievementService achievementService,
        ITimeZoneService timeZoneService)
    {
        _context = context;
        _logger = logger;
        _fileUploadService = fileUploadService;
        _reasonTemplateService = reasonTemplateService;
        _taskService = taskService;
        _achievementService = achievementService;
        _timeZoneService = timeZoneService;
    }

    /// <summary>
    /// 获取所有星星记录
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(APIResponse<List<StarRecordDto>>), StatusCodes.Status200OK)]
    public async Task<ActionResult<APIResponse<List<StarRecordDto>>>> GetRecords(
        [FromQuery] DateTime? startDate,
        [FromQuery] DateTime? endDate,
        [FromQuery] string? type,
        [FromQuery] string? userId = null)
    {
        try
        {
            var query = _context.StarRecords.AsQueryable();

            if (startDate.HasValue)
                query = query.Where(r => r.Date.UtcDateTime >= startDate.Value.ToUniversalTime());
            if (endDate.HasValue)
                query = query.Where(r => r.Date.UtcDateTime <= endDate.Value.ToUniversalTime());

            if (!string.IsNullOrEmpty(type))
                query = query.Where(r => r.Type == type);

            if (!string.IsNullOrEmpty(userId))
                query = query.Where(r => r.UserId == userId);

            var records = await query
                .OrderByDescending(r => r.Date)
                .ThenByDescending(r => r.CreatedAt)
                .Select(r => new StarRecordDto
                {
                    Id = r.Id,
                    Date = r.Date,
                    StarCount = r.StarCount,
                    Reason = r.Reason,
                    Type = r.Type,
                    Notes = r.Notes
                })
                .ToListAsync();

            return Ok(APIResponse<List<StarRecordDto>>.Ok(records));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "获取星星记录失败");
            return StatusCode(500, APIResponse<List<StarRecordDto>>.Fail("获取记录失败：" + ex.Message));
        }
    }

    /// <summary>
    /// 分页获取星星记录（支持分页）
    /// </summary>
    [HttpGet("paged")]
    [ProducesResponseType(typeof(APIResponse<PagedResult<StarRecordDto>>), StatusCodes.Status200OK)]
    public async Task<ActionResult<APIResponse<PagedResult<StarRecordDto>>>> GetRecordsPaged(
        [FromQuery] DateTime? startDate,
        [FromQuery] DateTime? endDate,
        [FromQuery] string? type,
        [FromQuery] string? userId = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        try
        {
            pageSize = Math.Min(pageSize, 100);
            page = Math.Max(page, 1);

            var query = _context.StarRecords.AsQueryable();

            if (startDate.HasValue)
                query = query.Where(r => r.Date.UtcDateTime >= startDate.Value.ToUniversalTime());
            if (endDate.HasValue)
                query = query.Where(r => r.Date.UtcDateTime <= endDate.Value.ToUniversalTime());

            if (!string.IsNullOrEmpty(type))
                query = query.Where(r => r.Type == type);

            if (!string.IsNullOrEmpty(userId))
                query = query.Where(r => r.UserId == userId);

            var totalCount = await query.CountAsync();

            var records = await query
                .OrderByDescending(r => r.Date)
                .ThenByDescending(r => r.CreatedAt)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(r => new StarRecordDto
                {
                    Id = r.Id,
                    Date = r.Date,
                    StarCount = r.StarCount,
                    Reason = r.Reason,
                    Type = r.Type,
                    Notes = r.Notes,
                    ImagePath = r.ImagePath,
                    ImageFileName = r.ImageFileName,
                })
                .ToListAsync();

            var result = new PagedResult<StarRecordDto>
            {
                Items = records,
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize
            };

            return Ok(APIResponse<PagedResult<StarRecordDto>>.Ok(result));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "分页获取星星记录失败");
            return StatusCode(500, APIResponse<PagedResult<StarRecordDto>>.Fail("获取记录失败：" + ex.Message));
        }
    }

    /// <summary>
    /// 根据ID获取单条记录
    /// </summary>
    [HttpGet("{id}")]
    [ProducesResponseType(typeof(APIResponse<StarRecordDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<APIResponse<StarRecordDto>>> GetRecord(int id)
    {
        try
        {
            var record = await _context.StarRecords.FindAsync(id);
            if (record == null)
            {
                return NotFound(APIResponse<StarRecordDto>.Fail("记录不存在"));
            }

            var dto = new StarRecordDto
            {
                Id = record.Id,
                Date = record.Date,
                StarCount = record.StarCount,
                Reason = record.Reason,
                Type = record.Type,
                Notes = record.Notes
            };

            return Ok(APIResponse<StarRecordDto>.Ok(dto));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "获取单条记录失败，ID: {Id}", id);
            return StatusCode(500, APIResponse<StarRecordDto>.Fail("获取记录失败：" + ex.Message));
        }
    }

    /// <summary>
    /// 创建新的星星记录（支持图片上传）
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(APIResponse<StarRecordDto>), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<APIResponse<StarRecordDto>>> CreateRecord(
        [FromForm] CreateUpdateStarRecordDto createDto)
    {
        try
        {
            if (!ModelState.IsValid)
            {
                var errors = string.Join("; ", ModelState.Values
                    .SelectMany(v => v.Errors)
                    .Select(e => e.ErrorMessage));
                return BadRequest(APIResponse<StarRecordDto>.Fail(errors));
            }

            string? imagePath = null;
            string? imageFileName = null;

            if (createDto.ImageFile != null)
            {
                try
                {
                    imagePath = await _fileUploadService.SaveImageAsync(createDto.ImageFile, "star-images");
                    imageFileName = createDto.ImageFile.FileName;
                }
                catch (InvalidOperationException ex)
                {
                    return BadRequest(APIResponse<StarRecordDto>.Fail(ex.Message));
                }
            }

            var record = new StarRecord
            {
                Date = DateTimeOffset.UtcNow,
                StarCount = createDto.StarCount,
                Reason = createDto.Reason,
                Type = createDto.Type,
                Notes = createDto.Notes,
                ImagePath = imagePath,
                ImageFileName = imageFileName,
                UserId = Constants.DefaultUserName,
                CreatedAt = DateTimeOffset.UtcNow,
            };

            _context.StarRecords.Add(record);
            await _context.SaveChangesAsync();

            await _taskService.RefreshTodayTasksAsync(Constants.DefaultUserName);
            await _achievementService.CheckAndUnlockAchievementsAsync(createDto.Reason, createDto.UserId);
            await _achievementService.CheckHiddenAchievementsAsync(createDto.UserId);

            var dto = new StarRecordDto
            {
                Id = record.Id,
                Date = record.Date,
                StarCount = record.StarCount,
                Reason = record.Reason,
                Type = record.Type,
                Notes = record.Notes,
                ImagePath = record.ImagePath,
                ImageFileName = record.ImageFileName
            };

            return CreatedAtAction(nameof(GetRecord), new { id = record.Id },
                APIResponse<StarRecordDto>.Ok(dto, "创建成功"));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "创建记录失败");
            return StatusCode(500, APIResponse<StarRecordDto>.Fail("创建失败：" + ex.Message));
        }
    }

    /// <summary>
    /// 更新星星记录（支持图片上传）
    /// </summary>
    [HttpPut("{id}")]
    [ProducesResponseType(typeof(APIResponse<StarRecordDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<APIResponse<StarRecordDto>>> UpdateRecord(
        int id,
        [FromForm] CreateUpdateStarRecordDto updateDto)
    {
        try
        {
            var record = await _context.StarRecords.FindAsync(id);
            if (record == null)
            {
                return NotFound(APIResponse<StarRecordDto>.Fail("记录不存在"));
            }

            if (!ModelState.IsValid)
            {
                var errors = string.Join("; ", ModelState.Values
                    .SelectMany(v => v.Errors)
                    .Select(e => e.ErrorMessage));
                return BadRequest(APIResponse<StarRecordDto>.Fail(errors));
            }

            if (updateDto.ImageFile != null)
            {
                if (!string.IsNullOrEmpty(record.ImagePath))
                {
                    _fileUploadService.DeleteImage(record.ImagePath);
                }

                try
                {
                    record.ImagePath = await _fileUploadService.SaveImageAsync(updateDto.ImageFile, "star-images");
                    record.ImageFileName = updateDto.ImageFile.FileName;
                }
                catch (InvalidOperationException ex)
                {
                    return BadRequest(APIResponse<StarRecordDto>.Fail(ex.Message));
                }
            }

            record.Date = updateDto.Date.ToUniversalTime();
            record.StarCount = updateDto.StarCount;
            record.Reason = updateDto.Reason;
            record.Type = updateDto.Type;
            record.Notes = updateDto.Notes;
            record.UpdatedAt = DateTimeOffset.UtcNow;

            await _context.SaveChangesAsync();

            var dto = new StarRecordDto
            {
                Id = record.Id,
                Date = record.Date,
                StarCount = record.StarCount,
                Reason = record.Reason,
                Type = record.Type,
                Notes = record.Notes,
                ImagePath = record.ImagePath,
                ImageFileName = record.ImageFileName
            };

            return Ok(APIResponse<StarRecordDto>.Ok(dto, "更新成功"));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "更新记录失败，ID: {Id}", id);
            return StatusCode(500, APIResponse<StarRecordDto>.Fail("更新失败：" + ex.Message));
        }
    }

    /// <summary>
    /// 删除星星记录（软删除，同时删除图片）
    /// </summary>
    [HttpDelete("{id}")]
    [ProducesResponseType(typeof(APIResponse<bool>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<APIResponse<bool>>> DeleteRecord(int id)
    {
        try
        {
            var record = await _context.StarRecords.FindAsync(id);
            if (record == null)
            {
                return NotFound(APIResponse<bool>.Fail("记录不存在"));
            }

            record.IsDeleted = true;
            record.UpdatedAt = DateTimeOffset.UtcNow;

            await _context.SaveChangesAsync();

            return Ok(APIResponse<bool>.Ok(true, "删除成功"));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "删除记录失败，ID: {Id}", id);
            return StatusCode(500, APIResponse<bool>.Fail("删除失败：" + ex.Message));
        }
    }

    /// <summary>
    /// 物理删除（永久删除，同时删除图片文件）
    /// </summary>
    [HttpDelete("{id}/hard")]
    [ProducesResponseType(typeof(APIResponse<bool>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<APIResponse<bool>>> HardDeleteRecord(int id)
    {
        try
        {
            var record = await _context.StarRecords.FindAsync(id);
            if (record == null)
            {
                return NotFound(APIResponse<bool>.Fail("记录不存在"));
            }

            if (!string.IsNullOrEmpty(record.ImagePath))
            {
                _fileUploadService.DeleteImage(record.ImagePath);
            }

            _context.StarRecords.Remove(record);
            await _context.SaveChangesAsync();

            return Ok(APIResponse<bool>.Ok(true, "永久删除成功"));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "物理删除失败，ID: {Id}", id);
            return StatusCode(500, APIResponse<bool>.Fail("删除失败：" + ex.Message));
        }
    }

    /// <summary>
    /// 获取统计数据
    /// </summary>
    [HttpGet("statistics")]
    [ProducesResponseType(typeof(APIResponse<StarStatisticsDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<APIResponse<StarStatisticsDto>>> GetStatistics(
        [FromQuery] string? userId = null)
    {
        try
        {
            var query = _context.StarRecords.AsQueryable();
            if (!string.IsNullOrEmpty(userId))
                query = query.Where(r => r.UserId == userId);

            var todayUtcStart = _timeZoneService.GetTodayUtcStart();
            var startOfWeekUtc = _timeZoneService.GetWeekStartUtc();
            var startOfMonthUtc = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);

            var stats = await query
                .GroupBy(r => 1)
                .Select(g => new
                {
                    TotalGain = g.Sum(r => r.StarCount > 0 ? r.StarCount : 0),
                    TotalSpend = g.Sum(r => r.StarCount < 0 ? -r.StarCount : 0),
                    TodayGain = g.Sum(r => r.Date.UtcDateTime >= todayUtcStart && r.Date.UtcDateTime < todayUtcStart.AddDays(1) && r.StarCount > 0 ? r.StarCount : 0),
                    TodaySpend = g.Sum(r => r.Date.UtcDateTime >= todayUtcStart && r.Date.UtcDateTime < todayUtcStart.AddDays(1) && r.StarCount < 0 ? -r.StarCount : 0),
                    WeekGain = g.Sum(r => r.Date.UtcDateTime >= startOfWeekUtc && r.StarCount > 0 ? r.StarCount : 0),
                    WeekSpend = g.Sum(r => r.Date.UtcDateTime >= startOfWeekUtc && r.StarCount < 0 ? -r.StarCount : 0),
                    MonthGain = g.Sum(r => r.Date.UtcDateTime >= startOfMonthUtc && r.StarCount > 0 ? r.StarCount : 0),
                    MonthSpend = g.Sum(r => r.Date.UtcDateTime >= startOfMonthUtc && r.StarCount < 0 ? -r.StarCount : 0)
                })
                .FirstOrDefaultAsync();

            var last7Days = await query
                .Where(r => r.Date.UtcDateTime >= todayUtcStart.AddDays(-6))
                .GroupBy(r => r.Date.UtcDateTime.Date)
                .Select(g => new DailyStarDto
                {
                    Date = g.Key,
                    Gain = g.Sum(r => r.StarCount > 0 ? r.StarCount : 0),
                    Spend = g.Sum(r => r.StarCount < 0 ? -r.StarCount : 0)
                })
                .ToListAsync();

            var recentDays = new List<DailyStarDto>();
            for (int i = 6; i >= 0; i--)
            {
                var day = todayUtcStart.AddDays(i);
                var existing = last7Days.FirstOrDefault(d => d.Date == day);
                recentDays.Add(new DailyStarDto
                {
                    Date = day,
                    Gain = existing?.Gain ?? 0,
                    Spend = existing?.Spend ?? 0
                });
            }

            return Ok(APIResponse<StarStatisticsDto>.Ok(new StarStatisticsDto
            {
                TotalGain = stats?.TotalGain ?? 0,
                TotalSpend = stats?.TotalSpend ?? 0,
                TodayGain = stats?.TodayGain ?? 0,
                TodaySpend = stats?.TodaySpend ?? 0,
                WeekGain = stats?.WeekGain ?? 0,
                WeekSpend = stats?.WeekSpend ?? 0,
                MonthGain = stats?.MonthGain ?? 0,
                MonthSpend = stats?.MonthSpend ?? 0,
                RecentDays = recentDays
            }));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "获取统计数据失败");
            return StatusCode(500, APIResponse<StarStatisticsDto>.Fail("获取统计失败：" + ex.Message));
        }
    }

    /// <summary>
    /// 获取原因模板
    /// </summary>
    [HttpGet("templates")]
    [ProducesResponseType(typeof(APIResponse<Dictionary<string, int>>), StatusCodes.Status200OK)]
    public async Task<ActionResult<APIResponse<Dictionary<string, int>>>> GetTemplates([FromQuery] string? type = null)
    {
        try
        {
            Dictionary<string, int> templates;

            if (string.IsNullOrEmpty(type))
            {
                templates = new Dictionary<string, int>();
                foreach (var item in await _reasonTemplateService.GetRewardTemplatesAsync())
                    templates.Add(item.Key, item.Value);
                foreach (var item in await _reasonTemplateService.GetSpendTemplatesAsync())
                    templates.Add(item.Key, item.Value);
                foreach (var item in await _reasonTemplateService.GetPunishTemplatesAsync())
                    templates.Add(item.Key, item.Value);
            }
            else
            {
                templates = await _reasonTemplateService.GetTemplatesByTypeAsync(type);
            }

            return Ok(APIResponse<Dictionary<string, int>>.Ok(templates));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "获取原因模板失败");
            return StatusCode(500, APIResponse<Dictionary<string, int>>.Fail("获取模板失败：" + ex.Message));
        }
    }

    /// <summary>
    /// 获取奖励模板
    /// </summary>
    [HttpGet("templates/reward")]
    [ProducesResponseType(typeof(APIResponse<Dictionary<string, int>>), StatusCodes.Status200OK)]
    public async Task<ActionResult<APIResponse<Dictionary<string, int>>>> GetRewardTemplates()
    {
        try
        {
            var templates = await _reasonTemplateService.GetRewardTemplatesAsync();
            return Ok(APIResponse<Dictionary<string, int>>.Ok(templates));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "获取奖励模板失败");
            return StatusCode(500, APIResponse<Dictionary<string, int>>.Fail("获取模板失败：" + ex.Message));
        }
    }

    /// <summary>
    /// 获取花费模板
    /// </summary>
    [HttpGet("templates/spend")]
    [ProducesResponseType(typeof(APIResponse<Dictionary<string, int>>), StatusCodes.Status200OK)]
    public async Task<ActionResult<APIResponse<Dictionary<string, int>>>> GetSpendTemplates()
    {
        try
        {
            var templates = await _reasonTemplateService.GetSpendTemplatesAsync();
            return Ok(APIResponse<Dictionary<string, int>>.Ok(templates));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "获取花费模板失败");
            return StatusCode(500, APIResponse<Dictionary<string, int>>.Fail("获取模板失败：" + ex.Message));
        }
    }

    /// <summary>
    /// 获取惩罚模板
    /// </summary>
    [HttpGet("templates/punish")]
    [ProducesResponseType(typeof(APIResponse<Dictionary<string, int>>), StatusCodes.Status200OK)]
    public async Task<ActionResult<APIResponse<Dictionary<string, int>>>> GetPunishTemplates()
    {
        try
        {
            var templates = await _reasonTemplateService.GetPunishTemplatesAsync();
            return Ok(APIResponse<Dictionary<string, int>>.Ok(templates));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "获取惩罚模板失败");
            return StatusCode(500, APIResponse<Dictionary<string, int>>.Fail("获取模板失败：" + ex.Message));
        }
    }
}
