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


    public StarRecordsController(AppDbContext context, ILogger<StarRecordsController> logger, IFileUploadService fileUploadService, IReasonTemplateService reasonTemplateService, ITaskService taskService, IAchievementService achievementService)
    {
        _context = context;
        _logger = logger;
        _fileUploadService = fileUploadService;
        _reasonTemplateService = reasonTemplateService;
        _taskService = taskService;
        _achievementService = achievementService;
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
            var effectiveUserId = Constants.NormalizeUserId(userId);
            var query = _context.StarRecords.AsQueryable();

            // 日期范围过滤
            if (startDate.HasValue)
            {
                var startUtc = ToUtc(startDate.Value);
                query = query.Where(r => r.Date >= startUtc);
            }

            if (endDate.HasValue)
            {
                var endUtc = ToUtc(endDate.Value);
                query = query.Where(r => r.Date <= endUtc);
            }

            // 类型过滤
            if (!string.IsNullOrWhiteSpace(type))
                query = query.Where(r => r.Type == type);

            // 用户过滤（缺省统一为默认用户，避免跨用户汇总）
            query = query.Where(r => r.UserId == effectiveUserId);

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
                    Notes = r.Notes,
                    ImagePath = r.ImagePath,
                    ImageFileName = r.ImageFileName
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
        [FromQuery] DateTimeOffset? startDate,
        [FromQuery] DateTimeOffset? endDate,
        [FromQuery] string? type,
        [FromQuery] string? userId = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20)
    {
        try
        {
            // 限制最大每页数量
            pageSize = Math.Min(pageSize, 100);
            page = Math.Max(page, 1);

            var effectiveUserId = Constants.NormalizeUserId(userId);
            var query = _context.StarRecords.AsQueryable();

            // 日期范围过滤
            if (startDate.HasValue)
                query = query.Where(r => r.Date >= startDate.Value.ToUniversalTime());
            if (endDate.HasValue)
                query = query.Where(r => r.Date <= endDate.Value.ToUniversalTime());

            // 类型过滤
            if (!string.IsNullOrWhiteSpace(type))
                query = query.Where(r => r.Type == type);

            // 用户过滤（缺省统一为默认用户，避免跨用户汇总）
            query = query.Where(r => r.UserId == effectiveUserId);

            // 获取总记录数
            var totalCount = await query.CountAsync();

            // 分页查询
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
                Notes = record.Notes,
                ImagePath = record.ImagePath,
                ImageFileName = record.ImageFileName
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
            // 验证数据
            if (!ModelState.IsValid)
            {
                var errors = string.Join("; ", ModelState.Values
                    .SelectMany(v => v.Errors)
                    .Select(e => e.ErrorMessage));
                return BadRequest(APIResponse<StarRecordDto>.Fail(errors));
            }

            // 保存图片（如果有）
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

            // 创建实体（日期缺省时使用当前时间；显式传入时换算为 UTC 存储）
            var effectiveUserId = Constants.NormalizeUserId(createDto.UserId);
            var recordDate = createDto.Date == default
                ? DateTimeOffset.UtcNow
                : createDto.Date.ToUniversalTime();

            var record = new StarRecord
            {
                Date = recordDate,
                StarCount = createDto.StarCount,
                Reason = createDto.Reason,
                Type = createDto.Type,
                Notes = createDto.Notes,
                ImagePath = imagePath,
                ImageFileName = imageFileName,
                UserId = effectiveUserId,
                CreatedAt = DateTimeOffset.UtcNow,
            };

            _context.StarRecords.Add(record);
            await _context.SaveChangesAsync();

            await _taskService.RefreshTodayTasksAsync(effectiveUserId);
            // 保存后按当前记录全量重算成就（幂等，避免重复发奖）
            await _achievementService.RecalculateAchievementsAsync(effectiveUserId);

            // 返回 DTO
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
            // 查找记录
            var record = await _context.StarRecords.FindAsync(id);
            if (record == null)
            {
                return NotFound(APIResponse<StarRecordDto>.Fail("记录不存在"));
            }

            // 验证数据
            if (!ModelState.IsValid)
            {
                var errors = string.Join("; ", ModelState.Values
                    .SelectMany(v => v.Errors)
                    .Select(e => e.ErrorMessage));
                return BadRequest(APIResponse<StarRecordDto>.Fail(errors));
            }

            var previousImagePath = record.ImagePath;

            // 处理图片更新：先保存新图片，数据库成功后再删旧图片
            if (updateDto.ImageFile != null)
            {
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

            // 更新实体
            var effectiveUserId = Constants.NormalizeUserId(updateDto.UserId ?? record.UserId);
            record.Date = updateDto.Date == default
                ? record.Date
                : updateDto.Date.ToUniversalTime();
            record.StarCount = updateDto.StarCount;
            record.Reason = updateDto.Reason;
            record.Type = updateDto.Type;
            record.Notes = updateDto.Notes;
            record.UserId = effectiveUserId;
            record.UpdatedAt = DateTimeOffset.UtcNow;

            await _context.SaveChangesAsync();

            if (updateDto.ImageFile != null
                && !string.IsNullOrEmpty(previousImagePath)
                && !string.Equals(previousImagePath, record.ImagePath, StringComparison.Ordinal))
            {
                _fileUploadService.DeleteImage(previousImagePath);
            }

            await _taskService.RefreshTodayTasksAsync(effectiveUserId);
            await _achievementService.RecalculateAchievementsAsync(effectiveUserId);

            // 返回 DTO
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

            // 软删除
            record.IsDeleted = true;
            record.UpdatedAt = DateTimeOffset.UtcNow;

            // 注意：软删除时不删除图片，保留备份

            await _context.SaveChangesAsync();

            var effectiveUserId = Constants.NormalizeUserId(record.UserId);
            await _taskService.RefreshTodayTasksAsync(effectiveUserId);
            await _achievementService.RecalculateAchievementsAsync(effectiveUserId);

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

            var effectiveUserId = Constants.NormalizeUserId(record.UserId);

            // 删除关联的图片文件
            if (!string.IsNullOrEmpty(record.ImagePath))
            {
                _fileUploadService.DeleteImage(record.ImagePath);
            }

            _context.StarRecords.Remove(record);
            await _context.SaveChangesAsync();

            await _taskService.RefreshTodayTasksAsync(effectiveUserId);
            await _achievementService.RecalculateAchievementsAsync(effectiveUserId);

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
            var effectiveUserId = Constants.NormalizeUserId(userId);
            var now = DateTimeOffset.UtcNow;
            var todayLocal = BusinessTime.GetTodayLocal(now);
            var (todayStartUtc, todayEndUtc) = BusinessTime.GetDayRangeUtc(todayLocal);
            var weekStartUtc = BusinessTime.GetWeekStartUtc(now);
            var weekEndUtc = weekStartUtc.AddDays(7);
            var monthStartUtc = BusinessTime.GetMonthStartUtc(now);
            var monthEndUtc = monthStartUtc.AddMonths(1);

            var query = _context.StarRecords.Where(r => r.UserId == effectiveUserId);

            var totalGain = await query
                .Where(r => r.StarCount > 0)
                .SumAsync(r => r.StarCount);
            var totalSpend = await query
                .Where(r => r.StarCount < 0)
                .SumAsync(r => -r.StarCount);

            var todayGain = await query
                .Where(r => r.Date >= todayStartUtc && r.Date < todayEndUtc && r.StarCount > 0)
                .SumAsync(r => r.StarCount);
            var todaySpend = await query
                .Where(r => r.Date >= todayStartUtc && r.Date < todayEndUtc && r.StarCount < 0)
                .SumAsync(r => -r.StarCount);

            var weekGain = await query
                .Where(r => r.Date >= weekStartUtc && r.Date < weekEndUtc && r.StarCount > 0)
                .SumAsync(r => r.StarCount);
            var weekSpend = await query
                .Where(r => r.Date >= weekStartUtc && r.Date < weekEndUtc && r.StarCount < 0)
                .SumAsync(r => -r.StarCount);

            var monthGain = await query
                .Where(r => r.Date >= monthStartUtc && r.Date < monthEndUtc && r.StarCount > 0)
                .SumAsync(r => r.StarCount);
            var monthSpend = await query
                .Where(r => r.Date >= monthStartUtc && r.Date < monthEndUtc && r.StarCount < 0)
                .SumAsync(r => -r.StarCount);

            // 最近7个业务日：在内存中按 UTC+8 日期分组，避免数据库时区/日期函数差异
            var recentStartLocal = todayLocal.AddDays(-6);
            var recentStartUtc = BusinessTime.GetDayStartUtc(recentStartLocal);
            var recentRecords = await query
                .Where(r => r.Date >= recentStartUtc && r.Date < todayEndUtc)
                .Select(r => new { r.Date, r.StarCount })
                .ToListAsync();

            var byLocalDate = recentRecords
                .GroupBy(r => BusinessTime.GetLocalDate(r.Date))
                .ToDictionary(
                    g => g.Key,
                    g => new
                    {
                        Gain = g.Where(x => x.StarCount > 0).Sum(x => x.StarCount),
                        Spend = g.Where(x => x.StarCount < 0).Sum(x => -x.StarCount)
                    });

            var recentDays = new List<DailyStarDto>();
            for (var i = 6; i >= 0; i--)
            {
                var day = todayLocal.AddDays(-i);
                byLocalDate.TryGetValue(day, out var existing);
                recentDays.Add(new DailyStarDto
                {
                    Date = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), BusinessTime.UtcOffset),
                    Gain = existing?.Gain ?? 0,
                    Spend = existing?.Spend ?? 0
                });
            }

            return Ok(APIResponse<StarStatisticsDto>.Ok(new StarStatisticsDto
            {
                TotalGain = totalGain,
                TotalSpend = totalSpend,
                TodayGain = todayGain,
                TodaySpend = todaySpend,
                WeekGain = weekGain,
                WeekSpend = weekSpend,
                MonthGain = monthGain,
                MonthSpend = monthSpend,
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
                // 返回所有模板的合并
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

    private static DateTimeOffset ToUtc(DateTime value)
        => value.Kind switch
        {
            DateTimeKind.Utc => new DateTimeOffset(value),
            DateTimeKind.Local => new DateTimeOffset(value).ToUniversalTime(),
            _ => new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc))
        };
}
