using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Taye.WebAPI.Migrations
{
    /// <inheritdoc />
    public partial class AddAchievementRewardGrants : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AchievementRewardGrants",
                columns: table => new
                {
                    UserId = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    AchievementId = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    MilestoneIndex = table.Column<int>(type: "integer", nullable: false),
                    IsVoided = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AchievementRewardGrants", x => new { x.UserId, x.AchievementId, x.MilestoneIndex });
                });

            // No existing star records are altered. A legacy award can survive without
            // a projection, so include exact generated award rows (even soft-deleted).
            migrationBuilder.Sql("""
                WITH slots AS (
                    SELECT d."AchievementId", d."Name", d."IsHidden",
                        m."Ordinal"::integer - 1 AS "MilestoneIndex",
                        COALESCE(m."Payload"->>'title', m."Payload"->>'Title') AS "Title"
                    FROM "AchievementDefinitions" d
                    CROSS JOIN LATERAL jsonb_array_elements(d."MilestonesJson"::jsonb)
                        WITH ORDINALITY AS m("Payload", "Ordinal")
                ), evidence AS (
                    SELECT COALESCE(NULLIF(btrim(p."UserId"), ''), 'Taye') AS "UserId",
                        p."AchievementId", p."LastMilestoneIndex" AS "MilestoneIndex"
                    FROM "PlayerAchievements" p
                    WHERE p."LastMilestoneIndex" >= 0
                    UNION ALL
                    SELECT COALESCE(NULLIF(btrim(r."UserId"), ''), 'Taye') AS "UserId",
                        s."AchievementId", s."MilestoneIndex"
                    FROM "StarRecords" r
                    JOIN slots s ON
                        (s."IsHidden" AND s."MilestoneIndex" = 0
                            AND r."Notes" = '隐藏成就奖励'
                            AND r."Reason" = '🎉 解锁隐藏成就: ' || s."Name")
                        OR (NOT s."IsHidden" AND r."Notes" = '成就奖励'
                            AND r."Reason" = '🎉 解锁成就: ' || s."Name" || ' - ' || s."Title")
                    WHERE r."Type" = 'Reward'
                ), highest AS (
                    SELECT "UserId", "AchievementId", MAX("MilestoneIndex") AS "MilestoneIndex"
                    FROM evidence
                    GROUP BY "UserId", "AchievementId"
                )
                INSERT INTO "AchievementRewardGrants" ("UserId", "AchievementId", "MilestoneIndex", "IsVoided")
                SELECT h."UserId", h."AchievementId", s."MilestoneIndex", FALSE
                FROM highest h
                JOIN slots s ON s."AchievementId" = h."AchievementId"
                    AND s."MilestoneIndex" <= h."MilestoneIndex"
                ON CONFLICT ("UserId", "AchievementId", "MilestoneIndex") DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AchievementRewardGrants");
        }
    }
}
