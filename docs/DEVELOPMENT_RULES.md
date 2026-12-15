# 本地开发规则（DEVELOPMENT RULES）

本文件是仓库内的开发约定，适用于人类开发者和自动化 Agent。开始修改前先读 `AGENTS.md`；命令默认在仓库根目录执行。

## 1. 修改前

- 先确认当前分支和工作区状态：`git status --short`、`git branch --show-current`。
- 跑一次基线测试，确认失败是本次改动引入的：
  `dotnet test Taye.WebAPI.Tests/Taye.WebAPI.Tests.csproj`
- 只改任务相关文件；不要顺手重命名、格式化或重构无关代码。
- 涉及数据模型、API 契约、业务规则或部署方式时，同步更新 `AGENTS.md` 和 `docs/` 下对应文档。

## 2. 代码与数据约定

- 界面、注释、种子数据和提交说明以中文为主，保持现有风格。
- 时间：数据库统一存 UTC `DateTimeOffset`；业务日/周/月边界统一用 `Taye.Shared/BusinessTime`（UTC+8，周一为一周起点），不要在控制器里另写日期边界。
- 用户：统一使用 `Constants.NormalizeUserId`（空白/缺省 → `Taye`）；所有记录、任务、成就、统计查询必须按归一化 `UserId` 过滤。
- 删除：默认软删除（`IsDeleted` + 全局查询过滤器）；只有明确需要清理磁盘文件时才硬删除。
- 图片：上传必须校验扩展名、大小、文件头签名和路径范围；替换图片先保存新文件，数据库成功后再删旧文件。
- 数据模型：只通过 EF Core 迁移演进；不要恢复 `EnsureCreated()`。迁移前备份，生产迁移需人工执行。
- API：继续使用 `APIResponse<T>` 与 camelCase JSON；DTO 变更要同步检查 `taye-web/src/types/dashboard.ts`、MAUI 的 Refit/DTO 和 `docs/API.md`。
- 不提交连接串、密钥、`bin/`、`obj/`、`node_modules/` 或本地上传图片。

## 3. 测试规则

- 业务逻辑或 bugfix 先写/补回归测试；至少验证一次“修复前失败、修复后通过”。
- 后端测试使用 `Taye.WebAPI.Tests` 的 SQLite in-memory `TestDb`，不要为了通过测试削弱断言或跳过测试。
- 提交前必须执行：
  - `dotnet build Taye.WebAPI/Taye.WebAPI.csproj`
  - `dotnet test Taye.WebAPI.Tests/Taye.WebAPI.Tests.csproj`
  - 改动前端时：`cd taye-web; npm run type-check; npm run build`
  - 改动 MAUI 时：构建对应目标框架（本机无 Android SDK 时记录为环境限制，不要声称已验证）。
- 测试或构建失败时先修复，不带着失败提交。

## 4. 提交粒度与信息

- 一个提交只表达一个完整意图：生产修复与其回归测试尽量放在同一提交；纯文档、迁移、依赖升级可单独提交。
- 不要把无关改动混进同一个提交；也不要为了“粒度”把一次修复拆成无法独立理解的碎片。
- 推荐提交前缀：`feat:`、`fix:`、`test:`、`docs:`、`chore:`、`refactor:`。
- 标题用祈使句、简洁描述结果（建议 ≤ 72 字符）；正文说明“为什么/影响范围/验证方式”。
- 提交前用 `git diff --check` 检查空白错误，并确认 `git status --short` 中没有误入文件。
- 不在共享分支上强制推送；不提交未完成的半成品，除非明确标注 WIP 且使用独立分支。

## 5. 提交前检查清单

1. 变更范围与任务一致，没有无关格式化/重构。
2. 新增/修改行为有对应测试，测试全部通过。
3. `dotnet build`、`dotnet test` 通过；前端/MAUI 改动已完成对应验证。
4. 数据模型变更包含迁移；迁移脚本已审核，生产注意事项已写入文档。
5. API/DTO 变更已同步前端、MAUI 和文档。
6. `git diff --check` 通过，暂存内容只包含本次提交相关文件。
7. 提交信息符合上述前缀与粒度约定。
