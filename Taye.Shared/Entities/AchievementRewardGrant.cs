using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Taye.Shared.Entities;

/// <summary>
/// Permanent award identity, independent of the editable activity and progress rows.
/// Milestone indexes are append-only slots of an achievement definition, not titles.
/// </summary>
[Table("AchievementRewardGrants")]
public class AchievementRewardGrant
{
    [MaxLength(50)]
    public string UserId { get; set; } = string.Empty;

    [MaxLength(50)]
    public string AchievementId { get; set; } = string.Empty;

    public int MilestoneIndex { get; set; }

    // A deliberately withdrawn grant stays as a replay guard but is not an unlock.
    public bool IsVoided { get; set; }
}
