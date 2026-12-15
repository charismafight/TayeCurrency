using Taye.Shared.DTOs;

namespace Taye.WebAPI.Services;

public interface IAchievementService
{
    Task<List<AchievementDto>> GetPlayerAchievementsAsync(string? userId = null);

    /// <summary>
    /// 从当前有效记录重新计算全部成就进度并补发里程碑奖励。
    /// </summary>
    Task RecalculateAchievementsAsync(string? userId = null);

    Task CheckAndUnlockAchievementsAsync(string reason, string? userId = null);
    Task CheckHiddenAchievementsAsync(string? userId = null);
}
