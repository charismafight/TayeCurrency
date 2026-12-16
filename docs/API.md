# API 参考（API）

本文档基于 `Taye.WebAPI/Controllers`、`Taye.Shared/DTOs` 与 `Services` 的当前实现整理。

## 1. 基本约定

- 本地 HTTP 地址：`http://localhost:5257`；HTTPS profile：`https://localhost:7180`（同时监听 HTTP 5257）。
- 路由前缀：全部为 `/api/...`。
- 响应信封：

```json
{
  "success": true,
  "message": "可选的提示信息",
  "data": { }
}
```

  对应 `Taye.Shared.DTOs.APIResponse<T>`（JSON 为 camelCase：`success`、`message`、`data`）。

- JSON 选项：camelCase、缩进输出（`WriteIndented = true`）、字典 key 保持 camelCase。
- 日期时间使用 `DateTimeOffset`，序列化为 ISO 8601。数据库存 UTC，统计、任务和成就的日、周、月边界由 `Taye.Shared/BusinessTime` 按 UTC+8 计算。客户端传入的 `X-Timezone` 不改变业务日。
- 文件与记录创建/更新使用 `multipart/form-data` 或 `application/x-www-form-urlencoded`（`[FromForm]`）。
- 鉴权：无。CORS：允许任意来源/头/方法。
- 错误：校验失败 400，资源不存在 404，异常 500，均为 `APIResponse<T>.Fail(message)` 形状（`success=false`）。
- OpenAPI（仅 Development）：`/openapi/v1.json`；Scalar UI：`/scalar/v1`。
- 分页封套 `PagedResult<T>`：`items`、`totalCount`、`page`、`pageSize`，计算属性 `totalPages`、`hasNextPage`、`hasPreviousPage`。
- `userId`：所有查询/写入均通过 `Constants.NormalizeUserId` 归一化，空白或省略等价于 `"Taye"`；无鉴权，`userId` 是调用方自报参数。

## 2. 星级记录 `/api/StarRecords`

### 2.1 接口列表

| 方法 | 路径 | 说明 |
| --- | --- | --- |
| GET | `/api/StarRecords` | 列表（已包含 `imagePath`/`imageFileName`）。查询参数：`startDate`（DateTime?）、`endDate`（DateTime?）、`type`、`userId`。`userId` 缺省按 `"Taye"` 过滤。 |
| GET | `/api/StarRecords/paged` | 分页列表（含图片字段）。查询参数：`startDate`/`endDate`（DateTimeOffset?）、`page`（默认 1）、`pageSize`（默认 20，上限 100）、`type`、`userId`。`userId` 缺省按 `"Taye"` 过滤。 |
| GET | `/api/StarRecords/{id}` | 按 ID 获取单条；不存在返回 404。 |
| POST | `/api/StarRecords` | 创建记录（表单）。成功 201 + 新记录 DTO。 |
| PUT | `/api/StarRecords/{id}` | 更新记录（表单，同创建 DTO）。不存在 404，成功 200 + 更新后 DTO。 |
| DELETE | `/api/StarRecords/{id}` | 软删除（`IsDeleted=true`，保留图片）。成功 200。 |
| DELETE | `/api/StarRecords/{id}/hard` | 硬删除并删除图片文件。成功 200。 |
| GET | `/api/StarRecords/statistics` | 统计。查询参数：`userId`（可选）。 |
| GET | `/api/StarRecords/templates` | 原因模板字典 `Dictionary<string,int>`。查询参数：`type` 可选；接受中文 `奖励`/`花费`/`惩罚` 或 `Reward`/`Spend`/`Punish`；不传时合并三类。 |
| GET | `/api/StarRecords/templates/reward` | Reward 模板字典。 |
| GET | `/api/StarRecords/templates/spend` | Spend 模板字典。 |
| GET | `/api/StarRecords/templates/punish` | Punish 模板字典。 |

### 2.2 创建/更新请求 `CreateUpdateStarRecordDto`（`[FromForm]`）

| 字段 | 类型 | 约束 | 说明 |
| --- | --- | --- | --- |
| `Date` | DateTimeOffset | Required | POST/PUT 均保存该值并归一化为 UTC；POST 缺省时用 `UtcNow`，PUT 缺省时保留原值。 |
| `StarCount` | int | Required，`-9999..9999` | 正数获得，负数消费/惩罚。 |
| `Reason` | string | Required，≤100 | 原因。 |
| `Type` | string | Required，正则 `^(Gain|Spend|Punish)$` | 记录类型。 |
| `Notes` | string? | ≤500 | 备注。 |
| `ImageFile` | IFormFile? | 可选，≤5MB，扩展名 `.jpg/.jpeg/.png/.gif/.bmp`，且文件头签名必须匹配图片格式 | PUT 先保存新图，数据库成功后再删除旧图。 |
| `UserId` | string? | ≤50 | 空白/缺省归一化为 `"Taye"`；PUT 缺省沿用原记录用户。 |

### 2.3 记录 DTO `StarRecordDto`

字段：`id`、`date`、`starCount`、`reason`、`type`、`notes`、`imagePath`、`imageFileName`；计算属性：`localDate`（UTC+8）、`displayDate`（`yyyy-MM-dd HH:mm:ss`，UTC+8）、`displayStar`（仅 `Gain` 加 `+`）、`displayType`（`Gain` → `获得`，其他 → `消费`）、`imageUrl`（`/{imagePath}`，直接对应 `UseStaticFiles()` 的静态文件路径，例如 `/star-images/xxx.jpg`）。

### 2.4 统计 DTO `StarStatisticsDto`

字段：`totalGain`、`totalSpend`、`currentBalance`（= totalGain - totalSpend）、`gameMinutes`（= balance × 5）、`todayGain`、`todaySpend`、`weekGain`、`weekSpend`、`monthGain`、`monthSpend`、`recentDays`（`List<DailyStarDto>`，每项 `date`、`gain`、`spend`、`net`）。按 UTC+8 业务日边界计算（周一起始），`recentDays` 为最近 7 个业务日；统计按归一化 `userId` 过滤（缺省 `Taye`）。

### 2.5 创建/更新/删除的副作用与注意点

- POST：
  1. 若带 `ImageFile`，校验扩展名/大小/文件头签名和路径后保存到 `wwwroot/star-images/`；文件名时间戳+GUID。
  2. 保存归一化 `UserId`（缺省 `Taye`）、归一化为 UTC 的 `Date`（缺省 `UtcNow`）、`CreatedAt = UtcNow`。
  3. 调用 `TaskService.RefreshTodayTasksAsync(effectiveUserId)`：可能幂等补发今日全勤 `+1` 奖励。
  4. 调用 `AchievementService.RecalculateAchievementsAsync(effectiveUserId)`：全量重算可见成就、补发新里程碑奖励，并评估隐藏成就（可能插入奖励流水）。
- PUT：更新请求 `Date`（归一化 UTC）、`UserId`（缺省沿用原记录）等字段；可选替换图片（先存新图，数据库成功后再删旧图）；保存后同样刷新今日任务并全量重算成就。
- DELETE 软删：`IsDeleted=true`、`UpdatedAt=UtcNow`，保留图片；查询因全局过滤器看不到该记录；随后刷新今日任务并全量重算成就。
- DELETE hard：删除数据库行、删除 wwwroot 内的图片文件；随后刷新今日任务并全量重算成就。
- 成就奖励不会在后续修改/删除时被回收；但 `CurrentCount` 与后续里程碑进度会按当前有效记录回退/重算。
- 模板接口不受 `userId` 影响。

## 3. Dashboard `/api/Dashboard`

所有成功响应均为 `APIResponse<T>`。

| 方法 | 路径 | 查询参数 | 返回 `data` |
| --- | --- | --- | --- |
| GET | `/api/Dashboard/profile` | `userId?` | `DashboardProfileDto` |
| GET | `/api/Dashboard/crafting` | `userId?` | `List<DashboardCraftingDto>` |
| GET | `/api/Dashboard/activities` | `type?`、`userId?`（归一化，缺省 `"Taye"`）、`page?`（默认 1）、`pageSize?`（默认 20，上限 50） | `PagedResult<DashboardActivityDto>` |
| GET | `/api/Dashboard/tasks` | `userId?` | `TasksResponseDto`（只读，不发放奖励） |

### 3.1 `DashboardProfileDto`

`playerName`（归一化用户，缺省 `Taye`）、`starBalance`、`yesterdayBalance`、`weeklyEarned`、`weeklySpent`、`weeklyPunished`、`rank`、`nextRank`、`expPercent`、`levelNumber`、`totalStars`。

- 余额为该用户全部未删除记录汇总；`yesterdayBalance` 为今日 UTC+8 00:00 前记录汇总；周统计为周一（UTC+8）00:00 至下周一 00:00。
- `weeklySpent` 仅统计 `Type="Spend"` 的绝对值，`weeklyPunished` 仅统计 `Type="Punish"` 的绝对值，二者不重复计算。
- `rank`/`nextRank`/`expPercent`/`levelNumber` 由 `LevelConfigService` 按累计正数星星计算。

### 3.2 `DashboardCraftingDto`

`id`、`name`、`icon`、`cost`（= |Spend 模板 StarCount|）、`available`（余额是否足够）、`status`（`craftable` | `insufficient`）。来源于 Spend 原因模板，只读，不产生任何兑换记录。

### 3.3 `DashboardActivityDto` 与活动筛选

字段：`id`、`date`、`starCount`、`reason`、`type`、`imagePath`、`imageFileName`。

- `type=reward`：`StarCount > 0` 的记录。
- `type=spend`：`Type == "Spend"` 的记录。
- `type=punish`：`Type == "Punish"` 的记录。
- 其他未知值或不传：不过滤（返回该用户全部活动）。

### 3.4 `TasksResponseDto` / `TaskDto`

`TasksResponseDto`：`date`（字符串）、`tasks`（`List<TaskDto>`）、`allCompleted`、`bonusStars`（默认 1）、`bonusEarned`。

`TaskDto`：`id`、`name`、`icon`、`target`、`current`、`isCompleted`。

- 任务定义硬编码在 `TaskService`（`bedtime`、`clean_plate`、`homework`、`tidy_table`、`brush_teeth`）。
- 按当前归一化 `userId` 当天（UTC+8 业务日）记录统计；`brush_teeth` 基础完成 2 次，命中惩罚关键词（`忘记洗脸`、`忘记刷牙`）时扣减，低于 2 则未完成。
- `GET /api/Dashboard/tasks` 只读，只返回任务状态与 `bonusEarned`，不会写入奖励。
- 奖励由写记录后的 `RefreshTodayTasksAsync` 发放：若全部完成且当天该用户尚未领奖，插入一条 `+1` 星星记录（`Type="Reward"`、原因 `🎉 完成全部每日任务`）及/更新 `TaskCompletion(TaskId="daily_all", BonusEarned=true)`；重复调用幂等。

> 另注：`DashboardTaskDto` 定义于 `Taye.Shared/DTOs/DashboardTaskDto.cs`，但当前 `Dashboard/tasks` 返回的是 `TasksResponseDto`/`TaskDto`。

## 4. 成就 `/api/Achievement`

| 方法 | 路径 | 查询参数 | 返回 `data` |
| --- | --- | --- | --- |
| GET | `/api/Achievement` | `userId?`（默认 `Taye`） | `List<AchievementDto>` |

`AchievementDto`：`id`、`name`、`icon`、`category`、`currentCount`、`milestones`（`List<MilestoneDto>`）、`unlockedMilestoneIndex`（-1 表示未解锁任何里程碑）、`isUnlocked`、`isHidden`、`nextMilestoneTitle`、`nextMilestoneCount`。

`MilestoneDto`：`count`、`title`、`bonus`。

- 仅返回 `IsActive && !IsHidden` 的成就；隐藏成就存在但不通过此接口暴露。
- 每次创建/更新/软删除/硬删除星星记录后，后端按当前有效记录全量重算该用户成就：`currentCount` 同步变化，已解锁里程碑不回退/不重复发奖，新达成的里程碑自动写入 `Type="Reward"` 奖励流水。
- 隐藏成就触发规则（硬编码）：`early_bird`（连续 3 个 UTC+8 业务日含 `21:30前` 正数记录）、`bookworm`（含 `雇佣爸爸读书` 记录 ≥ 5）、`self_discipline`（本 UTC+8 周 `daily_all` 完成 ≥ 5 天，未来周次不计）、`all_around`（其他已解锁成就 ≥ 3）；详见 `docs/ARCHITECTURE.md` §5.3。

## 5. 等级配置 `/api/LevelConfigs`

| 方法 | 路径 | 请求体 | 说明 |
| --- | --- | --- | --- |
| GET | `/api/LevelConfigs` | — | 所有等级（`APIResponse<List<LevelConfigDto>>`）。 |
| GET | `/api/LevelConfigs/{id}` | — | 单个等级；不存在 404。 |
| POST | `/api/LevelConfigs` | JSON `LevelConfigDto` | 创建，成功 201 + DTO；校验失败 400。 |
| PUT | `/api/LevelConfigs/{id}` | JSON `LevelConfigDto` | 更新；不存在 404。 |
| DELETE | `/api/LevelConfigs/{id}` | — | 软删除：`IsActive=false`；不存在 404；成功返回 `APIResponse<bool>`。 |

`LevelConfigDto`：`id`、`levelNumber`、`levelName`、`levelIcon`、`requiredStars`、`isActive`。

此控制器没有鉴权，生产环境需注意访问控制（当前整体无鉴权）。

## 6. 示例

`Taye.WebAPI/test/test.http` 提供可执行的 HTTP 样例：

```http
@host = http://localhost:5257

### 查询统计
GET {{host}}/api/StarRecords/statistics?userId=Taye

### 创建记录（表单）
POST {{host}}/api/StarRecords
Content-Type: application/x-www-form-urlencoded

Date=2026-07-01T00:00:00Z&StarCount=1&Reason=吃饭光盘&Type=Gain&UserId=Taye

### 查询 Dashboard 档案
GET {{host}}/api/Dashboard/profile
```

使用 curl 创建带图片记录：

```bash
curl -X POST "http://localhost:5257/api/StarRecords" \
  -F "Date=2026-07-01T00:00:00Z" \
  -F "StarCount=2" \
  -F "Reason=主动完成常规作业" \
  -F "Type=Gain" \
  -F "ImageFile=@./photo.jpg"
```

## 7. 接口相关注意事项（调用方必读）

1. `POST`/`PUT /api/StarRecords` 均保存传入的 `Date` 并归一化为 UTC；不传时 POST 用当前 UTC、PUT 保留原值。
2. 创建/更新/软删除/硬删除记录都会刷新今日任务并全量重算成就；已发放的成就奖励不会回收，但后续里程碑计数按当前记录回退。
3. 所有接口通过 `Constants.NormalizeUserId` 处理 `userId`（空白/省略 → `"Taye"`）；记录、任务完成、成就和查询均按此用户隔离；仍无鉴权，`userId` 可被调用方自报。
4. 软删除记录保留图片；图片 URL 请使用 `/{imagePath}`（`imageUrl` 已返回同一路径）。
5. `GET /api/Dashboard/tasks` 只读；奖励只在写记录后的任务刷新中发放，且同一用户同一天最多一次。
6. 无健康检查端点；可用 `GET /api/Dashboard/profile` 或 `GET /api/Achievement` 做存活/连通性冒烟测试。
7. `LevelConfigs` 的修改只影响之后的等级计算；历史 `PlayerAchievements`/记录不会回算。
