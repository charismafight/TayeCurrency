# Taye CI/CD 与生产发布手册

默认分支启用后，推送会先跑 CI，再部署相对生产已成功 SHA **实际有改动**的 Web 和/或 API。普通 PR 只跑检查。Android 包更新和数据库迁移仍是两条独立人工流程。仓库内实现不代表生产主机、秘钥或 GitHub 环境已经配置。

## 生产边界

- 公网入口 https://taye.kind-knowledge.top:40443/ 由现有 Caddy 提供 HTTPS。`taye-secure.service` 在 `/var/www/taye-secure-r1` 运行，只监听 `127.0.0.1:40000`；旧公网 40000 应保持不可达。
- 不部署到退役的 `taye.service` 或旧 `/var/www/taye/`；旧目录的 `wwwroot/star-images` 是生产照片绑定源，必须保留。受保护的 `/api` 和 `/star-images/` 与公开 APK 更新目录隔离。
- 不调整 Caddy、DNS、代理、数据库地址、家庭登录、设备会话、生产配置或照片。不要复用旧 Actions 的部署账号/凭据。DB 主机为既有容器 PostgreSQL；管理员备份使用匹配工具走容器内 Unix socket。

## 1. 激活自动部署：一次性、须经批准

以下是**主机管理员在可信终端一次性实施**的合同，而非本仓库自动执行的安装器。上线前先验证主机存量配置、应用回环、现有挂载和真实回退流程。

1. 只在经信任 SSH（`StrictHostKeyChecking=yes`）的现代应用主机设置非 root 专用账户（下文示例 `taye-deploy`）。OpenSSH 执行强制命令需要有效登录 shell（如 `/bin/sh`），不是 `nologin`；通过 root 管理的公钥和 sshd 生效配置禁止交互/任意命令。禁止加入 sudo 组、密码、TTY、SFTP/任意 SSH 命令、端口转发或 agent 转发。专用公钥使用 `restrict,command="/usr/local/libexec/taye-deploy-entry" ssh-ed25519 <公钥>`，该账号的 authorized_keys 由 root 管理，不允许该账号自行换 key。仅接受此次新建专用密钥；该工位应验证真实主机键，不能在 runner 用 `ssh-keyscan` 自行信任返回值。
2. 从审核过的仓库提交安装 `scripts/promotion/taye_deploy_entry.py` 和 `taye_promote.py` 为固定的 `/usr/local/libexec/taye-deploy-entry` 与 `/usr/local/libexec/taye-promote`，将同目录 `package_candidate.py` 作为二者的 root 管理依赖。文件和父目录 root 所有，不允许发布账号写；两个入口使用系统 Python 3，755；模块 644。不接收从 CI 上传的发布脚本，也不用 shell 解释 SSH 原始命令。
3. 用 `visudo` 只授予 `taye-deploy ALL=(root) NOPASSWD: /usr/local/libexec/taye-promote ""`，尾部空参数约束禁止额外参数。不要允许发布账号调用任意 shell 或通用 `sudo`。强制入口只支持 `status`，或全部元数据严格匹配 `promote <web|api> <commitSHA> <zipSHA256> <runNumber>`（ZIP 走 stdin，根接收器再次验证）。
4. 用 root 创建 0700 的 `/var/lib/taye-promotion` 和 `/etc/taye-promotion`，状态/API 审批文件均为 root 0600。仅在首次设置且未已有状态时创建以下两个文件，不得覆盖真实指针：`/var/lib/taye-promotion/web.json` 与 `api.json`，内容均为 `{"run":0,"commit":null}`。`status` 返回 `web=absent`、`api=absent`，各行可单独更新。首次通过工作流手动选择 `full` 引导，不要在缺少基线时把普通 push 当成发布。主机 `pending.json` 表示可能存在未彻底恢复/落盘的切换；此时先核对主机实际状态、保留快照，**不要直接删除标记**或继续放行。
5. API 启用先用隔离 DB 和实际生产历史核对须批准的结构。`/etc/taye-promotion/approved-api.json` 由 root 从审核候选 `taye-release.json` 取 `schemaFingerprint` 与 `migrationIds`；人工确认这套 schema 已真正应用、且当前 API 快照同 schema 可回退后，把同一个指纹填入 `rollbackCompatibleSchemaFingerprint`。该基线不是在线数据库查询的替代；**任何生产 schema 变更或手工修补只在维护窗口做，必须与自动发布互斥**。在变更前停用自动发布并拿住同一个主机 `promotion.lock`，核对真实 `__EFMigrationsHistory` 与物理索引/列，迁移和回退演练完成才重新批准、解锁。
6. GitHub 配置受保护的 `production` 环境，仅放行项目可信的默认分支；保护 Workflow、发布代码及 main。环境 variables：`TAYE_DEPLOY_HOST`、`TAYE_DEPLOY_PORT`、`TAYE_DEPLOY_USER`。环境 secrets：`TAYE_DEPLOY_PRIVATE_KEY`（专用密钥）、`TAYE_DEPLOY_KNOWN_HOSTS`（预先经可信渠道核对的主机键）。保护规则/审批按实际团队权限设置；每次审批会等待人工，若需全自动只能在认可可信分支与责任边界后启用。专用接收器能部署当前以 root 运行的 API，因此受信 main 和 CI 的可信程度必须按生产代码执行权限保护。全部验证完成才把仓库变量 `TAYE_AUTO_DEPLOY_ENABLED` 设为 `true`，运行默认分支一次 `release=full` 初始化。不要用临时管理员密钥试跑。
7. GitHub Runner 必须能通过受限网络到达已验证 SSH 入口；本机内网 SSH 可用不代表 GitHub 能访问。若企业安全要求禁止公开 SSH，应单独批准使用已经受信并能连通的专用部署 runner/受控中转；不要广泛开放 22、临时绕过主机键、复用旧密钥或给现有 Codex 开工作任务。本改动没有提供、创建或配置 runner。

## 2. Web / API 分别晋级和回退

- 仅从同一次通过 CI 的提交打候选包。ZIP 有确切提交、组件和每文件 SHA；接收时核对整个 ZIP 的 SHA 与内容白名单，不包括真实 appsettings、数据、照片或签名密钥。服务器只接受单组件包。同步后记录 Web/API 各自成功 SHA；上次一半失败或相同 SHA 重试均按主机真实状态判断，不按上一次 push 猜测。
- Web 只写 `wwwroot/_taye_release/<commitSHA>/` 的不可变版本资源，完成核验后原子替换 `wwwroot/index.html`。旧资源暂保留给已打开的页面。无需重启 API，更不会移动整个 wwwroot 或照片挂载。首页/鉴权校验不通过则恢复原入口；内容冲突拒绝覆盖版本目录。
- API 的迁移指纹及已批准可回退基线一致，才保存要替换的现有二进制，暂停并替换**仅 API 运行文件**，随后启动 `taye-secure.service`；不对其他服务或 Web 资源操作。检查失败时先停止新程序，确认 schema 基线未变且快照与 schema 兼容，再恢复旧 API；无法安全恢复则保留私有现场并停止后续发布，不能强行启动旧写入程序。
- 接收器通过回环解析到真实证书的同一 HTTPS 域名验证首页摘要、匿名 API 和合成图片均 401。它不写生产测试记录。首发另需验证外网直连 HTTPS、旧公网 40000 不通、实际安装包更新、一个已授权的正常业务路径。保持证书校验，不以关闭家庭登录排障。
- 数据库迁移不会自动执行。单独批准后冻结写入，配对备份 PostgreSQL 与照片，数据库用匹配容器工具生成 custom-format 备份并验证摘要、清单、全量解码、隔离恢复。受影响行准备前镜像。核对 EF history、真实表结构、SQL 锁超时和定向回退。发现之后正常写入需停下来评估，绝不能整库覆盖或盲套早期 EF 迁移。执行后校验新旧 API 兼容，不能证明兼容时不要标记为可自动回退。
- 如果同一次同时需要 API 和 Web，先保证新 API 对仍在用的旧 Web/Android 向后兼容，再按 API 后 Web 的顺序晋级；不兼容的变更单独做联动维护发布。

## 3. Android：离线候选，单独人工晋级

线上包 ID 为 `fun.taye.web`，与已装版本保持兼容签名，密钥仅受控工作站可读。正式包使用 `https://taye.kind-knowledge.top:40443/api`，不是 CI 的测试地址。使用非调试发行构建；要换正式密钥另做迁移，不直接换签名。自动 CD 不签名也不发布 APK。

1. 下载当前正式清单到本地，不绕过 TLS、不跟随跳转：

   ```powershell
   curl.exe --fail --silent --show-error --max-time 15 --proto '=https' 'https://taye.kind-knowledge.top:40443/updates/latest.json' -o .\current-latest.json
   if ($LASTEXITCODE) { throw '正式更新清单未取到' }
   ```

2. 选获准的正式构建 SHA（不能给待发布的未知 APK 临时现算后填入），用 Android SDK build-tools 离线校验：

   ```powershell
   python -B scripts/promotion/prepare_apk.py --apk <已签名APK> --current .\current-latest.json --apksigner <SDK-build-tools-apksigner.bat> --aapt <SDK-build-tools-aapt.exe> --output <新的本地候选目录> --expected-sha256 <获准的正式构建SHA> --notes '本次更新说明'
   ```

   验证包名、签名、已批准 SHA、大小和版本码递增，生成 `taye-<版本码>.apk` 与 `latest.json`。需要真机主流程验收；正式晋级前再核对最新公网清单并串行发布。
3. 批准后上传 root 私有暂存。公开更新目录 `/var/lib/taye-apk/updates`，先无覆盖放编号 APK；若编号已存在就停下。从公网完整下载核对 SHA/长度及 HTTPS。确认后在同一文件系统原子换 `latest.json`，公开验证清单不缓存、APK SHA 与既有登录保护；无需重启服务。
4. 有问题先撤下问题清单，已安装的用户必须发布更高版本码的修复包，不能覆盖降级。保留上一清单和已获准版本的证据。

客户端更新机制。


- 服务端安全模式要求通过私有配置提供 FamilyAuth__Username、密码哈希和数据库连接；不要把账号或凭据写入源码、候选包或 GitHub 发布日志。
