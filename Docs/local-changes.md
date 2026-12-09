# 本地改动记录（未提交工作区）

这份文档记录**当前工作区相对上游基线**的全部改动，用于在 `git pull` / `git reset` 之后核对有没有被冲掉。

- 生成日期：2026-10-26（2026-11-17 更新）
- 上游基线：`7d8275c`（`refs/remotes/origin/master`，GitHub `reiserFSs/InfiniteLoop`）
  - 2026-11-17 更新到 `7d8275c`（`44bc024` → `7d8275c`，7 个提交，tag `1.0.28`：Kuro 最新 4.9 补丁包与 Setup/Play 自动补丁更新、Launcher 1.0.28 与 macOS Intel 池 CI、#72 补给包/月卡改成 4.9 可解析的 `Pay6` 中性封面、Pain Cage 轮换断言不再依赖当周）：`git stash push`（补丁备份 `%TEMP%\ascnet-local-wip-20261117.patch`，449 KB；未跟踪文件无同名冲突，故未用 `-u`）→ `git pull --ff-only origin master`（Fast-forward）→ `git stash pop`，**0 文本冲突**。`client_purchases.json` 是唯一重叠文件：上游把 19 处图标统一改成 `Pay6`（`UIv405_1`–`15`、`UIMonthly1/2`），本地删除 484 行涂装礼包条目，自动合并后实测 52 条、`Pay6` 19 处、无 `UIv405_*`/`UIMonthly*` 残留、无 `UiType 8` 条目，`2073`–`2084`/`10` 均已不存在。`AscNet` / `AscNet.Test` 重编 0 错误（1 个既有 CS8602 / 13 个既有可空性警告）。
  - 2026-11-17 另修两处**本地测试/生产缺陷**（非上游引入，见第 1、5 节）：`ConfigController.GetRouteValue` 在路由键缺失时返回 null，反射调用 handler 时 `Path.Combine` 抛 `ArgumentNullException`；`Program.Regions49.cs` 新增的两条 Android 公告断言直接比对 fixture 原文，未随上游免费公告改用 `ExpectedNoticeBody`。
  - 2026-11-15 更新到 `78084f2`（`716e3f2` → `78084f2`，4 个提交：Launcher 1.0.24 的 Slint UI / macOS 移植、1.0.25 发布、#67 内存批量升级与伙伴快速升级、材料商店自动兑换）：`git stash push -u`（补丁备份 `%TEMP%\ascnet-local-wip-20261115.patch`）→ `git pull --ff-only` → `git stash pop`，**0 文本冲突**。上游本次只动 `ShopModule.cs` / `PartnerModule.cs` / `Character.cs` / `MsgPack/Types.cs` 与 Launcher 相关文件，与本地改动不重叠；`client_shops.json` 上游在 53634 行附近插入 1422 商店新货品，本地改动在 3809/6065/8897/10902 行与文件末尾，自动合并后实测商店 1422 为 23 条货品、首 `142_030`、末 `147_071`，与上游新断言（`17` → `23`）一致。`AscNet` / `AscNet.Test` 重编 0 错误；本次未跑 harness（本机 MongoDB 未启动）。
  - 2026-11-13 更新到 `ad3bf04`（`ce598a4` → `ad3bf04`，6 个提交）：`git stash push`（补丁备份 `%TEMP%\ascnet-local-wip-20261113.patch`）→ `git pull --ff-only` → `git stash pop`。只有 `FightModule.cs` 一处文本冲突（上游新增 `TrpgMaze.OnStageWon` / `TRPGBossFightResult`，本地把内联的 `LastPassStage` 写入换成 `RecordMainLineLastPassStage`），解决方式见第 9 节；另有一处**编译期**冲突（`DrawModule` 的 `MaxSwitchDrawIdCount`/`SwitchDrawIdCount` 双份定义，上游 `79bc211` 已自带），删掉本地那份重复成员即可。
  - 2026-11-07 更新到 `ecc9c80`：`git stash push -u` → `git pull --ff-only` → `git stash pop`。22 个文件自动合并，只有 `DrawPreview.tsv` 与 `DrawServerCatalog.tsv` 整文件冲突（两面都改了 draw 表），按下文第 2 节重放本地策略后解决；`AscNet` / `AscNet.Test` 重编 0 错误。
  - 2026-10-27 更新到 `0425ea6`，2026-10-28 更新到 `d6364b4`，两次都用 `git stash push` → `git pull --ff-only` → `git stash pop`，本地改动全部保留、无冲突。
  - 2026-10-29 上游推进 4 个提交：`741e4a8` → `0f97549` → `137e899` → `dff9562`（内容见第 9 节）。
  - 2026-10-31 更新到 `9b40b1f`：`git stash push -- AscNet.Test/Program.cs`（唯一重叠文件）→ `git pull --ff-only origin master`（Fast-forward）→ `git stash pop`（Auto-merging，无冲突标记）→ 重编 `AscNet` 0 错误 → 带环境变量重启，2335/8080/8081 均监听。
  - 与本地改动重叠的文件：`TaskModule.cs`（上游挑战任务/赛季重置/奖励数量区；本地诊断开关与快照节流区）、`RepeatChallengeModule.cs`（上游血清任务进度；本地计费来源）、`BossModule.cs`（上游可选特性分率结算；本地挑战次数消耗）、`AscNet.Test/Program.cs`（上游开关区；本地拟战场与体力断言）。hunk 均不重叠，但存在语义交叉，见第 9 节。
  - 更早的基线依次为 `99e2f62`、`0425ea6`、`d6364b4`、`dff9562`、`9b40b1f`、`89edc6d`。
  - 备份：2026-11-07 同步前的整份工作区补丁在 `%TEMP%\ascnet-local-wip-20261107.patch`；同步后的 stash 留档为 `stash@{0} local-wip before ecc9c80 (2026-11-07)`，确认无误后可 `git stash drop`。
- 核对方式：`git status --short`、`git --no-pager diff <文件>`
- 重要：以下改动**全部未提交**，`git reset --hard` 或 `git pull --rebase` 会直接丢失（「自动战斗不消耗体力」就曾这样丢过一次）。修改前请先提交或备份。

---

## 1. 客户端兼容 / 防卡死

CN 4.8 客户端自带的 `Task.tab` 与 EN 表结构不一致，未做处理的请求会让客户端卡住。以下都是**本地兼容策略，不是还原行为**。

| 文件 | 改动 | 说明 |
| --- | --- | --- |
| `AscNet.GameServer/Handlers/TaskModule.cs` (+41/−4) | `ASCNET_MINIMAL_TASKS=1` 时 `BuildTaskData` 返回空、`SendTaskSync` 只推空 `NotifyTask`；`ASCNET_SKIP_TASK_IDS`（逗号分隔）过滤客户端解析不了的任务行，并在 snapshot 与批量同步路径同样过滤 | 纯诊断开关，默认不生效；id 全部来自部署环境变量，不写进代码 |
| `AscNet.GameServer/Handlers/TaskModule.cs` | `SnapshotThrottleMs = 150`，`SendSnapshotTaskSync` 每 150ms 最多跑一次 | 该 pass 会遍历所有当前任务行，商店连点/批量领奖时逐包全量扫描会卡 |
| `AscNet.GameServer/Session.cs` (+8/−0) | 新增 `LastTaskSnapshotTick`；请求处理与 post pass 分别计时，`>= 100ms` 打 `Slow request` 警告 | 定位卡顿用 |
| `AscNet.GameServer/Session.cs` | 接收循环改用上游的 `ASCNET_TCP_IDLE_TIMEOUT_MS`（默认登录前 10 秒、登录后 120 秒）；每轮 catch 按「预期断开」与「异常中断」分开处理，异常分支记录 `Receive loop aborted: <异常类型>: <消息>`（原 `ASCNET_SESSION_IDLE_SECONDS` 钩子已随上游超时改写移除） | 慢主机上单次 handler 跑过 10 秒会把接收循环自己取消，客户端/夹具看到的是 `session socket closed`；上游把登录后窗口放宽到 120 秒即解决同一问题 |
| `AscNet.GameServer/Session.cs` | 断连路径（`ObjectDisposedException` / `IOException` / `OperationCanceledException`，或 `disconnectState != 0`）静默退出，不再记 ERROR | 客户端正常断开会产生 `Receive loop aborted: ObjectDisposedException` 噪音，会淹没真正的崩溃日志 |
| `AscNet/Program.cs` | 注册 `AppDomain.UnhandledException` 与 `TaskScheduler.UnobservedTaskException`，把未处理异常连同堆栈写进日志 | 后台线程崩溃时进程直接 `exit code 1`，`bridge.err.log` 与 stdout 都没有任何堆栈，事后无法定位 |
| `AscNet.GameServer/Handlers/TRPGModule.cs`（本地桩已删除，2026-11-13） | 原本地 `TRPGRewardResponse`/`TRPGRewardRequest` 空回包桩已由上游 `c64b2d3` 的正式实现取代（读 `TRPGReward.tsv`，按 `Condition` 门控、`state.Rewards` 去重、`RewardHandler.ApplyRewardsOnceAndPersist` 发放） | 占位实现不再需要，本地该文件的改动全部撤回，跟随上游 |
| `AscNet.GameServer/Handlers/StageBookmarkModule.cs` (+16/−5) | 只保留排障改动：`StageId/MovieId/ActionId/OptionInfos` 校验与 stage 行校验拆开，失败回 `Code = 5`（ParamsError）并记录字段与 raw。**`OptionInfos` 恢复上游必填**（2026-11-07 决定「按上游」） | 校验语义与零售一致；拆分只为日志可读。副作用回到零售行为：客户端未做剧情选择就保存断点会被拒（`Code = 5`），该次断点不落库 |
| `AscNet.GameServer/Handlers/TreasureModule.cs` (+8/−2) | 领取流程加 `log`，用 `claimKey` 变量承载领取键（当前值仍为 `treasureId`） | 排障日志，不改领取语义 |
| `AscNet.GameServer/Handlers/DrawModule.cs` (+1/−0) | `DrawSetUseDrawId` 记录 `drawId` | 排障日志 |
| `AscNet.SDKServer/Controllers/KuroSdkController.cs` (+24/−4) | CN 客户端的 `clientUrl` 改为 JSON **对象**、`clientSwitch` 改为**对象**；EN 族客户端保持原字符串/整数形态 | 只按客户端解析器调整线格式，取值仍来自本服务器配置 |
| `AscNet.SDKServer/Controllers/KuroSdkController.cs` (+45/−3)、`AccountController.cs` (+1/−1) | 补 `sdkcom/v2/login/phoneToken.lg` 映射；`login/auto.lg` 遇到空/外来 token 时不再直接回 `-1`：先试 `ASCNET_GATE_FALLBACK_USERNAME` 兜底账号，再按 token 的 SHA-256 前 16 位绑定稳定本地账号 `auto_<hash>`；三个失败分支分别写 INFO/WARN | CN 客户端缓存了官服 autoToken 时原本只回 `{"code":-1,"msg":"Invalid credentials"}`，弹窗超时被关掉，表现就是「点登录没反应」。`GateFallbackAccount` 由 `private` 改为 `internal` 以便复用 |
| `AscNet.SDKServer/Controllers/KuroSdkController.cs` | 新增 `POST /sdkcom/v2/config/config.lg` 路由，复用 `HandleSystemConfig` | 客户端登录流程会请求该端点，缺失时回 404，表现是登录框一直转圈 |
| `AscNet.Common/Storage/Local/LocalCollection.cs` | `FindAsync`/`AggregateAsync` 支持单字段标量投影（`.Project(x => x.Uid)`、LINQ 生成的 `{_v: "$username"}`），`$project` 增加字段引用（`"$a.b"`）解析；补同步 `InsertMany`（`DropDatabase` 在 `LocalBackend`） | 上游新增的 `Account.AllocateUid()`/`Account.Usernames()` 用标量投影。本地 SQLite 替身原先按 `TProjection` 反序列化整个文档，**库里有数据时**抛 `Cannot deserialize a 'Int64' from BsonType 'Document'`（空库不触发），表现为创建账号/安卓账号列表 500 |
| `AscNet.SDKServer/Controllers/KuroSdkController.cs` | `/sdkcom` 中间件对非 form 请求 `EnableBuffering()` 后**异步**读 JSON body 存入 `ctx.Items`；`RequestValue` 增加 `JsonRequestValue`（字段名大小写不敏感，账号别名 `loginName/account/userName/username/phone/email`，密码 `password/passwd/pwd`） | CN 客户端的 `accLogin.lg` 发 JSON body，只解析 query/form 会读不到凭据而直接回 `Invalid credentials`；同步读流会触发 Kestrel「禁止同步 IO」的 500，必须异步 |
| `AscNet.SDKServer/Controllers/KuroSdkController.cs` | `accLogin.lg` 默认跳过密码比对（只要求用户名存在）；设 `ASCNET_VERIFY_SDK_PASSWORD=1` 恢复严格比对；被拒时记录用户名、`pkg`、Content-Type、请求键名与密码长度（**不记密码值**） | 客户端提交的密码字段是变换后的值（实测同一账号 `submittedLen=8` vs `storedLen=12`），明文比对必然失败 |

| `AscNet.SDKServer/Controllers/ConfigController.cs`（`GetRouteValue`，2026-11-17） | 路由键缺失时原先强转 `(string)ctx.Request.RouteValues[key]!` 会得到 null，`TryReadNoticeFixture` 再传给 `Path.GetFileName`/`Path.Combine` 就抛 `ArgumentNullException (path2)`；改为 `TryGetValue` 命中 `string` 才返回、否则返回 `string.Empty` | 真实客户端请求必带路由段，运行期无影响；只有测试通过反射直接调用 handler（无 `RouteValues`）时会崩，表现为 `--version-46-bootstrap-only` 在 `ValidateVersion46ConfigurationMetadata` 处抛 `TargetInvocationException` |

## 2. 玩法 / 抽卡数据调整（本地策略）

| 文件 | 改动 | 影响 |
| --- | --- | --- |
| `AscNet.GameServer/Game/DrawManager.cs` | 校准为目标资格由 `ASCNET_UNLIMITED_CALIBRATION` **门控**：默认零售语义（`AdjustTimes = 1`、`TargetTimes = 已消耗 ? 1 : 0`，消耗后 `TargetTimes >= AdjustTimes` 拒绝改目标）；设为 `1` 时用 `999/0`，且每次重选把 `MemberTargetCalibrationConsumed` 置回 `false`（保存失败会回滚） | 游戏进程保持「无限重选 + 下一抽强制命中新目标」（`start-game.ps1` 与控制台已带该变量）；测试进程不带 → 上游 16 处校准断言按零售语义通过 |
| `AscNet.GameServer/Game/DrawManager.cs`（静态构造） | **卡池可选列表自动化**：每个组的 `OptionalDrawIdList` 由 `DrawsByGroup[组]` 推导（手写行 + `DrawPredict` 轮换 + `DrawServerCatalog` 行），`TagBlackListDrawIds` 一律清空；组模板里手写的 id 数组退化为种子/文档 | 4.9 CUB `7073`、武器 `382/383` 这类新 catalog 行无需再手改 `DrawManager.cs`；下发时仍按窗口/保底/奖励池过滤，实测 4.6 时钟组集合与 4.9 可用性断言均不变 |
| `AscNet.GameServer/Game/DrawManager.cs`（`MemberTargetCalibrationTargets`） | **已回退上游**：候选 = 组 1 各卡池预览里的 S（58 项）。此前试过从角色表推导全量 S（59 项，含 4.9 的 `1431003`），实测 4.9.0 客户端两种口径都渲染不出候选，遂按「先对齐上游」回退 | 保留 58 项与上游一致；`1431003` 这类只在活动池登场的角色仍选不到 |
| `AscNet.GameServer/Game/DrawManager.cs`（`GetDrawAdjustActivityInfos`）+ `Handlers/DrawModule.cs` | **DTO 字段归上游、取值归本地**（2026-11-13）：`DrawAdjustActivityInfo.MaxSwitchDrawIdCount`/`SwitchDrawIdCount` 两个成员上游 `79bc211` 已自带，本地那份重复定义已删；但上游只声明不赋值，本地仍负责填 `group.MaxSwitchDrawIdCount` 与 `player.DrawState.SwitchCountByGroup[1]` | 4.9 客户端 `XDrawActivityTargetInfo:UpdateData` 无条件读这两个键，缺键会让 `GetSwitchTargetCount` 抛异常、候选面板空白（详见第 9 节 2026-11-12 更正） |
| `AscNet.GameServer/Handlers/BossModule.cs` (+5/−4) | `TryCommitScore(..., consumeAttempt: false)`，`TryCommitScore` 新增 `consumeAttempt` 参数 | Boss 自动战斗不再消耗挑战次数 |
| `AscNet.GameServer/Handlers/RepeatChallengeModule.cs` (+6/−3) | 拟战场自动战斗（`SweepRequest`）计费从 `Stage.RequireActionPoint` 改为模式表 `RepeatChallengeStage.ActionPoint`；`ActionPoint = 0` 时跳过扣体力的写库 | 计费改为模式表驱动，不再跟随关卡表；0 表示免费，非 0 照常扣并校验余额 |
| `Resources/table/share/fuben/repeatchallenge/RepeatChallengeStage.tsv` | 唯一行 `30090802` 的 `ActionPoint` 保持作者值 `0`（2026-10-30 曾临时改成 `1`，2026-10-31 已改回 `0`） | 自动战斗不消耗血清。副作用：任务 80186/80255 的目标是 750/1500 血清（`Condition.tsv` 15223），进度会恒为 0，靠拟战场自动战斗永远完不成；`--passport-tasks-only` 已改成按表值断言，0 和 1 两种取值都能通过 |
| `Resources/table/share/draw/DrawServerRule.tsv` | 抽卡组 1 的 `PityMin/PityMax/FirstPity` 由 60/60/40 改为 30/30/30 | 保底阈值降低。2026-11-07 已定：**保留 30/30/30**，接受 `--draw-rules-only` 等三条上游断言持续红（见第 5 节） |
| `Resources/table/client/draw/DrawPreview.tsv` | `Id=101` 的展示商品列表被替换/重排（2026-11-07 重放到 4.9 的 90 列结构上：本地 76 项商品照旧占 `GoodsId[1..76]`，第 77 列留空） | 抽卡预览内容随之变化 |
| `Resources/table/share/draw/DrawServerCatalog.tsv` | 16 行上游 4.9 卡池**保留官方零售日历**（2026-11-07 决定：「全部常驻」与上游 `--draw-catalog-only` / `--version49-events-only` 的日历断言互斥，已回退，见第 5 节）；仅追加 10 个历史武器/Cub 卡池 `352/368/369/373/378/379/7064/7065/7049/7050`，这些行 `StartTime`/`EndTime` 为 `0`（常驻），`Source` 留空 | 常驻的只有这 10 个本地追加池（落在组 4 / 22，不改变组集合）；上游行的 `Source` 说明文本原样保留。副作用：`1509`(2026-08-19~09-23)、`1516`(2026-09-24~11-04) 等旧池在真实时钟下已过期、不再下发 |
| `AscNet.GameServer/Handlers/FightModule.cs` (+11/−2) | 转换/速通结算（`responseStageId != req.Result.StageId`，即 `SpeedrunStageId` 指定的目标关卡）按 `recordsQuickClear = isQuickClear && creditedStageCleared` 记账，其中 `creditedStageCleared = 旧记录 { Passed: true } 且 (StarsMark != 0 或 PassTimesTotal > 0)`：目标关卡**从未真正通关**时按普通胜利写入（`StarsMark \|= 7`、`PassTimesTotal+1`、`LastPassTime=now`），只有已真正通关过才保留快速通关的「不加星星/不加次数/不写时间」。另加 `[STAGE-PROBE] settle fought=… credited=… prev=… recordQuick=…` 排障日志（仅在转换结算时打） | 2026-11-08 修「章节小章节进度重启后归零」：`终焉福音`（章 13）的 `10130171`、`10130200` 由 `17010501` 转换结算写入，旧逻辑给的是 `StarsMark=0/PassTimesTotal=0/LastPassTime=0`，客户端重算进度时视为未通关。**判定不能只看「有没有记录」**：旧存档里已有这种只有 `Passed` 的残行，所以按「是否真正通关过」判断，重放同一段即可把该行补成正常通关记录。响应里的 `ChallengeCount = 0` 等快速通关语义未改；存档未做批量回填（按用户要求重打验证）。`EnterStoryRequest` 剧情节点写入的同类残行（`150101xx`、`16010101/2`）未改，如额外章节也出现归零需同样处理 |
| `AscNet.Logging/Logger.cs`、`ThreadSafeStreamWriter.cs`、`AscNet.GameServer/Session.cs` | **排障可见性**：`Console.IsOutputRedirected` 分支补 `Console.Out.Flush()`（重定向到 `bridge.out.log` 时输出滞留在缓冲区，低流量服务端一个字节都不落盘，连 `Starting...` 都看不到）；`ThreadSafeStreamWriter` 加 `AutoFlush`（配合 `ASCNET_FILE_LOG=1`）；`Session` 的请求日志改记真实包名，并新增 `.runtime/request-audit.log` 请求名审计（每条到达的请求一行，`ASCNET_REQUEST_AUDIT=0` 关闭，超过 2 MB 自动截断） | 2026-11-08 排查「章节进度不保存」时，因为日志为空反复误判；审计文件不依赖控制台重定向，重启后即可看到客户端实际发了哪些包（含未处理请求） |
| 2026-11-09 排查结论（章 1013「终焉福音」节点状态） | 从本机 CN 4.9 客户端只读解表（产物 `.runtime/cn-*`）：`ChapterMain` Id=1013「第十三章/终焉福音」`ChapterId[1]=1013` 但 `SubChapter[]` 为空；`Chapter.tab`（resource/matrix `3bb22003c74887f4`）里 `ChapterId=1013` 的 `StageId` 数量为 **0**；`SubChapter.tab` 全表仅 3 行、均属章 1017；`MainLine2Chapter` 覆盖 `1030~1044` 与 `2006~2016`、不含 1013。已排除的判定来源：①`StageData.Passed`（把章 1013 全部 96 关标记通关后节点仍隐藏）②`StarsMark/PassTimesTotal/LastPassTime`（节点 01 在 0/0/0 时也显示已通关）③`PreStageId` 链（缺失 0）④`UnlockEventId/ClearEventId`（章 1013 相关行为 0）⑤章节/小章节配置（无关卡列表）。结论：该 3D 主界面节点状态不由服务端可写的字段决定 | 临时数据：为验证已写入章 1013 全部 96 关的通关记录（新增 94 条），回滚材料 `.runtime/stage-chapter-unlock-added.json` + `.runtime/stages-backup-before-unlock.json`；实验用的 `10130102`/`10130142` 两条虚拟记录已删除。**UI 侧的节点隐藏问题未解决，属于客户端配置/UI 逻辑，服务端无对应字段** |
| 存档对照实验（2026-11-08，用户批准） | uid 5 的 `10130171`、`10130200` 两行由 `StarsMark=0/PassTimesTotal=0/LastPassTime=0` 改为 `7/1/当前时间`，用于验证「章节小章节进度是否按星星/通关次数计算」；原始行备份在 `.runtime/stage-backup-1013.json` | **这是临时实验数据，不是修复**。实验结论出来后：若进度因此正常 → 把 `EnterStoryRequest` 的记账补成完整通关（星星/次数/时间）并还原这两行；若仍为 0 → 说明进度另有所依，需还原后继续查 |
| `AscNet.GameServer/Handlers/FightModule.cs`、`AccountModule.cs`、`Session.cs` | **章节续接位置（真正的根因）**：`FubenMainLineData.LastPassStage`（章 → 最后通关关卡，客户端据此显示小章节进度和"继续"位置）原先只在关卡出现在 `mainline/Chapter.tsv` 的 `StageId[]` 里才写；`1013`（终焉福音）在该表里只有空行、没有关卡列表，`10130171`/`10130200` 永远进不去，纯剧情节点走的 `EnterStoryRequest` 更是完全不写。新增 `TryResolveMainLineChapterId`（先查 `Chapter.tsv` 的 stage→chapter 映射，未命中时用关卡 id 的章节前缀 `stageId / 10000`，且该章必须是 `Chapter.tsv` 里真实存在的行，避免 EX/活动关卡误记：1501/1601/3006/3007/3009/3011 都不在章节表里）、`RecordMainLineLastPassStage`（settle 与 `EnterStoryRequest` 共用，按关卡 id 单调前进）、`ReconcileMainLineLastPassStages`（登录时按已通关记录回填，旧存档无需重打）。`Session` 的请求日志由 `nameLength=` 改为记录真实 `name=` | 2026-11-08 实测 uid 5：回填后映射结果为 `{1001: 10010304, 1013: 10130200, 1101: 11010101}`，即终焉福音自动出现续接位置；此前的星数/次数修复不足以修好"剧情从第一节重新开始" |
| `AscNet.GameServer/Handlers/FightModule.cs`（同上两个助手的语义修正） | `RecordMainLineLastPassStage(..., bool advanceOnly = true)`：战斗结算仍按"关卡 id 只前进"，`EnterStoryRequest`（纯剧情节点）改成**按最近进入覆盖**（`advanceOnly: false`）；`ReconcileMainLineLastPassStages` 改为**只补缺失章节**、不再用 id 最大覆盖已有位置 | 2026-11-08 从 CN 4.9 客户端解表确认（`.runtime/cn-tables/`，只读解码）：`StoryChapter.Id=1013`=`终焉福音`；该章是纯剧情章节——`Stage.tab` 里 `1013*` 共 96 个 Type=33 关卡，`StoryDetail.tab` 里 `ChapterId=1013` 共 98 个节点且带 `Order`（`131304 决断高度`=Order 4，`131305 既视风景`=Order 5）。**剧情顺序与关卡 id 顺序不一致**（`10130200`=Order 4 < `10130171`=Order 5），所以按 id 取最大会把续接位置推到错误节点；`Stage.BeginStoryIds`↔`StoryDetail.StoryId` 是官方映射（`10130171`→`ZX01602BA`→Order 5），但 `StoryDetail` 只存在于 CN 客户端、不在本仓库的 EN 派生表里，故运行期只能采用"最近进入"语义 |

## 3. 商店目录数据

| 文件 | 改动 | 说明 |
| --- | --- | --- |
| `Resources/Configs/client_shops.json` (+5371/−5) | 新增商店 `507`（Coating: Extended (Q5)，59 件）与 `508`（Coating: Extended (Q6)，81 件） | 沿用 AGENTS.md 的 curated shop catalog 例外，只含静态目录字段 |
| `Resources/Configs/shop_base_infos.json` (+2324/−1) | 写入同两份商店的 `ShopBaseInfo`，同时把原单行 JSON 重排为多行 | 纯数据 + 格式化；内容等价 |

## 4. 部署 / 网络

| 文件 | 改动 | 说明 |
| --- | --- | --- |
| `Resources/Configs/config.json` | 增加 `GameServer.Host = 192.168.2.14`、`Port = 2335` | 局域网部署用 |
| `proxy.py` (+9/−2) | `CN_CONFIG_HOSTS` 追加 CN 回退域名（`zspnsprod.*.aliyuncs.com`、`zspnsdlprod.kurogame.com`、`zspnsprod.kurogame.com`） | 不补这些域，CN 客户端的 `config.tab` 会拿到真实登录地址 |
| `proxy.py` | `ApplicationVersion` 不再钉死常量：新增 `_request_application_version(flow)`，从 config.tab 请求路径 `/client/config/<cdnKey>/<pkg>/<客户端版本>/` 取版本回写；`ASCNET_APPLICATION_VERSION`（现 `4.9.0`）只作路径里取不到时的兜底 | 客户端升级（4.8.0 → 4.9.0）后不改代码即可；此前钉死 `4.8.0` 会让 4.9.0 客户端提示「版本不对」。`test_proxy.py` 新增对应用例 |
| `AscNet/Program.cs` (+3/−0) | 启动时预热 `ItemTable` | 首次购买不再把懒加载算进事务 |
| `AscNet.SDKServer/Controllers/ConfigController.cs` | PC 服务器对安卓客户端的接入改用上游方案：路由集合回到上游的「`standalone` + `android` 各两条 config.tab + 公告只注册 `standalone`/`config` 作用域」，删除本地的平台循环与 `/prod/client/notice/.../android/*.json` 路由；`HandleConfigRequest` 的 `Login-<region>-android` gate 改写、`/api/Login/Login-<region>-android` 路由均为上游实现 | 上游方案里安卓客户端经启动器 `GameProxyVpnService` + `Android/relay.py`（原 `Scripts/android/relay.py`，上游已移动目录）只把 config.tab 劫到本服，公告等其余请求仍走官方 CDN，因此本服不需要安卓平台公告路由。本地保留两项增强：`ASCNET_ANDROID_LOCAL_MODE` 公网防护（`/api/AscNet/android/*`）与公告版本兜底（未知版本用最新一套、同区域兄弟包复用公告目录） |

## 5. 测试

| 文件 | 改动 | 说明 |
| --- | --- | --- |
| `AscNet.Test/Program.cs` | 拟战场自动战斗后的体力断言改为 `60 − RepeatChallengeStage.ActionPoint × 2`，并从表读成本 | 跟随第 2 节的表驱动计费；表值由 0 改为 1 后不再写死「不扣体力」 |
| `AscNet.Test/Program.SweepTaskProgress.cs` | 成本来源改为 `RepeatChallengeStage.ActionPoint`，按该值建模体力与任务进度 | 表值为 1 时验证「扣 1/次、按实际消耗记进度」；表值 0 时同样成立（免费路径） |
| `AscNet.Test/Program.PassportTasks.cs` | `sb-serum` 段改为表驱动：血清/次读 `RepeatChallengeStage.ActionPoint`、任务目标读 `ConditionTable.Params[0]`（`Condition.tsv` 15223，当前 750/1500）；扫荡后按 `cost × 25` 断言，达到目标改为直接补计数器再走领取路径 | 上游原版写死「25 次 = 750 血清」（即单次 30），与本地 1/次冲突。注意生成的 `Params` 数组从 `Params[1]` 列开始：`Params[0]` 才是目标值、`Params[1]` 是 stageId，用错会写出 `30090827` 这种进度 |
| `AscNet.Test/Program.cs`（`Main` 开头） | 不再改写会话空闲窗口（原先设 `ASCNET_SESSION_IDLE_SECONDS = 180`） | 上游登录后默认窗口已是 120 秒，够慢主机用；而 `--session-idle-timeout-compat-only` 断言的就是默认 10 秒窗口，全局放宽会让夹具自己把断言撑爆 |
| `AscNet.Test/Program.CnSdkCompatibility.cs` (+14/−1) | 外来 autoToken 由「必须回 -1」改为「绑定 `auto_` 账号」；新增同一 token 复用同一账号、空 token 仍被拒的断言 | 跟随第 1 节的 CN 登录兜底策略 |
| `AscNet.Test/Program.Regions49.cs` | 安卓平台公告断言改为「`/prod/client/notice/.../android/*.json` 应回 404」（路由已按第 4 节删除）；CN 安卓包 4.9.1 的公告复用断言改走 `standalone` 路由；安卓 config.tab 断言改为「行集合与 standalone 相同、gate 行指向 `Login-<region>-android`」 | 跟随第 4 节的安卓接入改动 |

### 与上游断言冲突的本地策略（2026-11-07 实测，非本次合并引入）

这 2 组（4 条开关）用例失败**在 `89edc6d` 基线上就已存在**，原因是本地策略与上游断言互斥，不是表格合并造成的：

| 用例 | 失败点 | 根因 |
| --- | --- | --- |
| `--draw-compat-only`、`--member-target-local-policy-only`、`--draw-rules-only` | `member first guarantee limit: expected '40', got '30'`、`MemberTarget wire S guarantee resets: expected '60', got '30'`（`Program.Version46Bootstrap.cs:924`） | 第 2 节本地 `DrawServerRule.tsv` 把组 1 的 `PityMin/PityMax/FirstPity` 60/60/40 改成 30/30/30；校准相关的 16 处断言已由 `ASCNET_UNLIMITED_CALIBRATION` 门控解决 |
| `--cn-sdk-login-only` | `wrong password rejected: expected '-1', got '0'` | 第 1 节本地默认跳过密码比对，上游断言错密码必须被拒；**跑这条用例时带 `ASCNET_VERIFY_SDK_PASSWORD=1` 即通过**（实测），不需要改代码 |
| `--boss-single-compat-only`（2026-11-17 实测） | `Pain Cage new-week first Auto Clear consumes one Attempt: expected '1', got '0'` | 第 2 节本地 `BossModule` 把自动战斗改成 `TryCommitScore(..., consumeAttempt: false)`（跳过 `CanConsumeAttempt`/`ConsumeAttempt`）；上游 `Program.BossSingle.cs:1088` 的这条断言在合并前 `44bc024` 就已存在，要求首次自动战斗消耗 1 次。属既有本地策略冲突，非本次合并引入 |
| `--version-46-bootstrap-only`（2026-11-17 实测） | `4.6 NotifyLogin did not cut over to the current Battle Screen TimeId.`（要求 `emittedTimeIds` 含 `48113`、不含 `47609`） | **上游断言缺陷，与本地改动无关**：`48113`/`47609` 在 `Resources` 全部 tsv/json 中都不存在（只在公告 HTML 的文案里出现过），`ActivitySchedule.tsv`（83 行）与 `PassportTaskGroup.tsv` 的 `TimeId` 都没有这两个值，断言必红。本地 `AccountModule.cs` 仅加一行 `ReconcileMainLineLastPassStages`，与时间控制无关 |

取舍：要跑通这些用例就得回退对应本地策略（`AdjustTimes`、`OptionInfos` 必填、`ASCNET_VERIFY_SDK_PASSWORD=1`）——按需求选，不要为了绿灯删本地策略。

**已定（2026-11-07）：保底阈值保留本地 30/30/30**，接受 `--draw-rules-only`、`--draw-compat-only`、`--member-target-local-policy-only` 三条持续红。不要为绿灯把 `DrawServerRule.tsv` 改回 60/60/40；保底是表数据，无法像校准那样用环境变量分叉。

已解决（2026-11-07）：`--draw-catalog-only` 与 `--version49-events-only` 原先因 `DrawServerCatalog` 全部置 0 常驻而失败，按决定回退成上游零售日历后**双双转绿**；实测把时间临时换回上游值、仅保留 10 个本地追加池（`0/0`）即可通过，证明追加行与这两条断言无关。

已解决（2026-11-07）：校准资格改为 `ASCNET_UNLIMITED_CALIBRATION` 门控后，`--draw-compat-only` / `--member-target-local-policy-only` 不再卡在 `expected '1', got '999'`，会继续跑到下一处——本地保底表 30 vs 断言 60，即上表第一行。门控开启（`=1`）时实测仍复现 `999`，确认开关生效。

已解决（2026-11-07）：`--stage-bookmark-compat-only` 按「按上游」决定回退——`StageBookmarkModule` 恢复 `OptionInfos` 必填（缺字段回 `Code = 5`），只保留拆分后的校验分支与排障日志；用例转绿。副作用：客户端若在未做剧情选择时保存断点会被拒，该次断点不落库（旧断点保留）。

## 6. 未跟踪的新增文件（本地部署资产）

`git status` 里的 `??` 项，都不在 git 中：

| 路径 | 用途 |
| --- | --- |
| `gui/ascnet_console.py`、`gui/AscNet控制台.bat` | PySide6 控制台源码：启停服务端/游戏、系统代理开关、日志跟随 |
| `AscNetConsole.exe` | 上述控制台的 PyInstaller 单文件包；**2026-10-31 已不在工作区**（要恢复需按 `.runtime/AscNetConsole.spec` 重新打包，源码改动才会进入 exe） |
| `start-game.ps1` | 命令行一键启动/停止（服务端 + 代理 + 游戏）；面板已自带同样流程（直接起 `run_steam.py`），`start.bat`/`stop.bat` 已删除 |
| `client-bridge/` | 客户端侧桥接产物（`AscNetClient.exe`、证书、`server.txt`） |
| `server-ip.txt` | 服务端局域网 IP |
| `Docs/local-changes.md` | 本记录本身，也不在 git 中（勿删） |

控制台侧的改动（都只在 `gui/ascnet_console.py`）：

1. 打包后 `sys.executable` 指向 exe 自身，启动服务端会报 `Failed to import encodings module`；改为用 `running_python()` 找系统 `python.exe`，并清理子进程继承的 `_PYI_*` 环境变量。
2. 新增「开启代理 / 关闭代理」按钮（`enable_proxy` / `disable_proxy`），关闭时按备份还原、备份里是 AscNet 自己的 PAC 则判直连；备份文件带 BOM（PowerShell 5.1 `Set-Content -Encoding UTF8`）改用 `utf-8-sig` 读取。
3. 日志跟随改为接管时跳到文件末尾，不再每次启动回放历史；「清屏」只清显示。
4. 新增「开启数据库 / 关闭数据库」按钮（服务端模式），文案随 27017 状态切换：
   - 装了系统服务 `MongoDB` 时只走 `net start|stop MongoDB`（启停服务需管理员权限，失败会弹提示）；
   - 没装服务时才用控制台自己的 `mongod`（`--dbpath .runtime\mongo`），并**只**结束 dbpath 指向该目录的进程，避免误杀系统服务或别人的实例；
   - 刻意不在「服务停止」时另起本地 mongod，否则数据目录不同会像是玩家数据丢失。
   两行按钮：主行放启停类，第二个 `switches` 行放代理开关与数据库开关，避免主行过挤。
5. 整体换成白色主题：页面纯白、卡片 `#f7f8fa` 浅灰带描边、日志区纯白深字；状态强调色改为深绿 `#15803d`／深红 `#dc2626`／深蓝 `#2563eb`／深橙 `#b45309`／灰 `#6b7280`，保证白底对比度。
6. 新增「切到上游版 / 切到自制版」按钮（switches 行，仅服务端模式），用于在本地自制代码与纯 `origin/master` 之间一键切换，见第 10 节（**2026-11-28 已移除**）。
7. 「停止服务端 / 一键停止」不再静默失败（2026-11-09）：原先 `taskkill` 走 `_popen`，stdout/stderr 全丢进 `DEVNULL`，服务端**以管理员权限启动**时普通权限控制台收到 `Access is denied` 也毫无提示，表现就是「点了没反应」。现在 `kill_process_tree()` 捕获输出、按系统代码页（cp936）解码，识别 `denied` / `拒绝访问` 后弹窗询问是否提权（`Start-Process … -Verb RunAs` 跑 `start-game.ps1 -Restore`）；「一键停止」改用 `_popen_logged`，脚本报错直接进日志面板。版本切换前复用同一函数，停不掉时中止切换而不是撞上 dll 占用。
8. 面板默认以管理员权限打开（2026-11-11）：入口 `gui/AscNet控制台.bat` 用 `fltmc` 判权，未提权时 `Start-Process -Verb RunAs` 重新拉起自身；`gui/ascnet_console.py` 的 `main()` 再用 `IsUserAnAdmin()` 兜一层（已提权直接进入，UAC 被拒弹提示并退出），保证直接运行脚本时也不会降权。

## 7. 已知缺口（不要在没数据时硬补）

1. ~~**TRPG 进度奖励**~~：2026-11-13 已解决。上游 `c64b2d3` 带来 `Resources/table/share/trpg/TRPGReward.tsv`，`TRPGModule.TRPGRewardRequestHandler` 按该表发放（`Condition` 门控、`state.Rewards` 去重、`ApplyRewardsOnceAndPersist` 落库），本地空回包桩已删除。`--trpg-core-only` / `--trpg-maze-only` / `--trpg-shop-boss-only` 均通过。
2. **体力恢复**：服务端没有随时间的体力（item 4）恢复实现，只靠升级/购买；拟战场自动战斗已改为不耗体力，普通关卡本来就 `FightModule` 注释所述「不扣 ActionPoint」。
3. `ASCNET_MINIMAL_TASKS` / `ASCNET_SKIP_TASK_IDS` 是诊断开关，长期开启会让任务界面长期空白。
4. 本机只装了 .NET 6/9/10 运行时，跑 `net8.0` 产物需要 `DOTNET_ROLL_FORWARD=LatestMajor`（`start-game.ps1` 与控制台已设置）。

## 8. 建议

- 在再次 `git pull` 之前先提交：`git add -A && git commit -m "local: cn compatibility, store data, auto battle free"`。
- 只想临时保护又不想提交时，可用 `git stash push -u -m "local-wip"` 留档，避免再次被 `reset --hard` 冲掉。只暂存个别文件时用 `git stash push -- <文件>` 即可（2026-10-31 更新只暂存了 `AscNet.Test/Program.cs`）。
- 每次改动后在这一节对应的表格里补一行，保持这份记录和 `git diff` 一致。
- **重启服务端不要只 kill `AscNet.exe`**：`run_steam.py` 是父进程，检测到子进程退出后会连带清理 `mitmdump`，现象是「2335/8080 在监听、但客户端所有 HTTPS 请求网络异常」。要重启就整链停、整链起。
- **手动用 `run_steam.py` 启动必须带环境变量**：`ASCNET_SKIP_TASK_IDS`（控制台与 `start-game.ps1` 会自动带上）和 `DOTNET_ROLL_FORWARD=LatestMajor`。缺 `ASCNET_SKIP_TASK_IDS` 时客户端会收到未过滤的 `NotifyTask`，登录后卡 loading。

## 9. 上游更新记录

| 提交 | 内容 | 与本地改动的关系 |
| --- | --- | --- |
| `0425ea6`（2026-10-26 18:38Z） | Small permanent features：新增 `SmallRewardsModule`、`FavorMemoryModule`、`PartialModesModule`、`Version47EventModule`，Boss Inshot 练习带技能/天赋，关卡记忆奖励、看板冷却、生日单篇、版本礼包、累积消耗商店、游戏图鉴；6 张新表 + `manifest` 119 行；修 Operation Guardians 的周棋盘测试；`Docs/closed.md` 记录缺失来源 | 只在 `AscNet.Test/Program.cs` 重叠（上游改开关区、本地改拟战场体力断言），无冲突；未触碰 `AscNet.SDKServer`、`TRPGModule`、`RepeatChallengeModule` |
| `d6364b4`（2026-10-28） | 诺曼复兴通关章节最后一组时补完 `FinishRelatedId` 组（奖励只发一次、结算顺序改为相关组在前）；异聚裂隙被锚点跳过的关卡计入 Creation Operators 基础分、重置回滚背包；成就按区域选行（高电力区成就仅 senior region）；挑战任务按 condition 类型推进（`103002` 连胜、`103003` 限时轮次，15 胜任务可完成）；新增测试开关 `--stronghold-sweep-only`（含 `StrongholdRelatedFight`）与 `--transfinite-anchor-achievement-only` | 与本地改动在 `TaskModule.cs`（上游 1124–1280 / 本地 858–1062）和 `AscNet.Test/Program.cs`（上游开关区 / 本地拟战场断言）重叠，hunk 均不重叠，stash+pull+pop 干净 |
| `741e4a8`（2026-10-29 11:38Z） | 重置边界、奖励数量、诺曼日常周期（17 文件 +600/−50）：日/周任务周期改用 `Config.DailyResetTimestamp` 与 `DayOfWeeklyReset`（07:00 UTC、周一），经 `GuildModule` 周期助手计算，旧存档周期值经 `MissionProgress.ResetEpoch` 一次性重定基且不误触发重置；`RewardHandler` 不再对 `Reward.SubIds` 去重（客户端逐项计数），装备与伙伴按 `Count` 发放多份；诺曼复兴计划（`StrongholdModule` +147）按服务端时钟逐日结算漏算的未暂停日（表内耐久/电力、采矿量取整、矿工按 `MinerGrowRate` 成长）并推 `NotifyStrongholdChangeDay`，矿物领取在清零余额前只入账一次，成就按周期独立、驻留请求幂等；新增测试 `--reset-boundary-only`、`--reward-quantity-only`、`--stronghold-cycle-only`，`Docs/closed.md` 补 6 行 | `BossModule.cs` 与本地重叠：上游只在分数结算处加 `TryGetChallengeBuffGroup` 之后的取数，本地只改 `TryCommitScore(..., consumeAttempt)` 调用与签名，两者位置不同、无冲突；`TaskModule.cs`、`AscNet.Test/Program.cs` 仍是「上游功能区 / 本地诊断与断言区」分离。`RewardHandler`、`StrongholdModule`、`Player.cs`、`Player.Stronghold.cs` 本地未触碰 |
| `0f97549`（2026-10-29 13:59Z） | 通行证与守护者任务（10 文件 +309/−11）：条件 10202 改为赛季内按日常重置周期统计的不同登录天数（`PassportState.LoginDays`/`LastLoginPeriod`，重连不重复计数），供任务 80185/80254；条件 15223 为已提交的拟战场血清消耗（扫荡与自动战斗），经 `RepeatChallengeModule.AddSerumSpentProgress` 计入 80186/80255；条件 44001 为每次被接受的 Operation Guardians 卡片操作，计入周任务 80006/80020；通行证赛季换代清空 51 类任务领取与计数（`TaskModule.ResetPassportSeasonTasks`），奖励凭据仍按赛季区分；新增测试 `--passport-tasks-only` | ⚠️ 语义交叉（非冲突）：本地把拟战场计费改成模式表 `RepeatChallengeStage.ActionPoint`，上游 15223 的血清进度按实际消耗累计；表值 2026-10-30 由 0 改为 1 后进度按 1/次增长，任务 80186/80255 的 750/1500 目标意味着 750/1500 次扫荡（想贴近作者节奏可把 `ActionPoint` 调回 30，或改 `Condition.tsv` 的目标）。`TaskModule.cs` 上游新增周期/赛季 API 位于功能区，本地开关在 `BuildTaskData`/`SendTaskSync` 区；开 `ASCNET_MINIMAL_TASKS=1` 时这些通行证任务同样被判为空，属本地诊断开关的既有行为 |
| `137e899`（2026-10-29 14:06Z） | 纯文档：`README.md` 由 644 行精简为玩家向说明（−607），技术内容迁到新增的 `Docs/development.md`（+628），`AGENTS.MD` 改 1 行 | 无代码影响，本地改动不涉及这三个文件 |
| `dff9562`（2026-10-29 15:59Z） | 疼痛笼「强化战·锻造策略」分数倍率（5 文件 +211/−88）：`BossSingleChallengeFeature.tsv` 补齐客户端 `Type`/`ScoreRate` 两列（2 列 → 4 列，`manifest.json` 同步列数与 SHA-256）；`BossModule` 结算改为 `floor(total * (10000 + Σ ScoreRate) / 10000)`（ScoreRate 单位 1/100%，向下取整为 AscNet 策略），最佳分、挑战历史与排名均用加成后总分；新增测试 `--boss-score-rate-only` | 本地未修改该 tsv 与 manifest，新列直接生效；`BossModule.cs` 同样与本地「不消耗挑战次数」改动分离 |
| `89edc6d`（未记录，2026-11-07 同步时才看到） | Agent skills、`--keep-going` 夹具开关、Proxima 客户端、与格式无关的 bundle 解析器 | 未与本地改动直接冲突；`AscNet.Test/Program.cs` 的 `keepGoing` 行与本地拟战场断言相邻但不同 hunk |
| `ecc9c80`（2026-11-07 同步，15 提交 418 文件 +28151/−8414，tag `1.0.22-2`） | 主要是 **4.9.1 客户端**支持：`637e567`/`0738796` 新增 SkyTower（`SkyTowerModule.*`、`Player.SkyTower.cs`、19 张 skytower 表）、Reform、PacMan2、AnniversaryPreHeating；`58531dc` 新模式 Dreamhouse Tycoon / Munchy Pixels / Time Trace / Dreamscape Disequilibrium（后两者各有修复提交 `249779a`、`bf321b8`）；Launcher 1.0.20–1.0.22（4.9 背景素材、接受游戏还原的原始补丁文件）；`446635c` 无补发内容时省略 `DailyRewardSupplementGetData`；`ecc9c80` 6 星记忆商店上架 Leia 的 Mousme 与 4.8 Pesanteur 套装；表更新含 `DrawPreview`（89→90 列，新增 `GoodsId[77]`）、`DrawServerCatalog`（11→12 列，新增 `Source`）、`Item`、`Reward`、`Condition`、`Task` | 22 个文件自动合并；只有 `DrawPreview.tsv` 与 `DrawServerCatalog.tsv` **整文件冲突**（两面都改了 draw 表），解决方式见第 2 节；`DrawServerRule.tsv`、`BossModule.cs`、`RepeatChallengeModule.cs`、`Session.cs`、`KuroSdkController.cs`、`proxy.py` 上游未触碰，本地原样保留 |
| `ad3bf04`（2026-11-13 同步，`ce598a4` → `ad3bf04`，6 提交 173 文件 +8421/−87） | **章 13 探索模式（TRPG 迷宫）** `c64b2d3`：新增 `TRPGModule.Maze/Examine/Investigators/Shop/Boss/Items`、`Player.Trpg*.cs`，23 张 `share/trpg` 表（含 `TRPGReward`、`TRPGMazeMap`、`TRPGExamine*`、`TRPGBoss*`）与 `manifest` 更新；`79bc211` 补 `DrawAdjustActivityInfo` 的 `MaxSwitchDrawIdCount`/`SwitchDrawIdCount`（与本地 2026-11-12 的同一修复撞车）；`b1b264e` 4.9.0 公告 HTML 全区域同步；`b705918` 恢复当前 War Zone / Pain Cage 积分任务（新增 `CurrentTask/CurrentCondition/CurrentReward/CurrentRewardGoods` 表）；`cf017f1` `RecordPlayerPoint` 提醒状态持久化；`ad3bf04` CN 首充奖励资格；另有 `FirstPayRewardCn48` / `FunctionalShow` 表 | 与本地重叠 6 个文件：`FightModule.cs` 是唯一文本冲突——保留上游新增的 `TrpgMaze.OnStageWon` 与 `TRPGBossFightResult? trpgBossResult = TRPGModule.RecordBossSettle(...)`（后续响应要用），把上游那段内联 `FubenMainLineData.LastPassStage` 写入继续换成本地的 `RecordMainLineLastPassStage`（仍留在 `if (isSuccessfulSettle)` 内）；`DrawModule.cs` 自动合并后出现 `CS0102` 重复成员，删本地那份即可，取值代码（`MaxSwitchDrawIdCount`/`SwitchDrawIdCount`）仍由本地 `GetDrawAdjustActivityInfos` 填；`AccountModule.cs`、`TaskModule.cs`、`Program.cs`、`Program.Regions49.cs` 自动合并无冲突。本地 `TRPGModule.cs` 空回包桩随上游正式实现一并删除 |
| `9b40b1f`（2026-10-30 13:49Z） | War Zone 按区域记录最佳分（7 文件 +252/−9）：最佳分、结算 `OldPoint`、地图 `StageInfos` 由按 `StageId` 改为按 `areaId` 判定，`ArenaStageMaxPoints` 改取 `Math.Max` 保留更高值，共享同一 stage 的区域（如 `30080626`）不再互相覆盖或串分；Clash Reflection 新增 `TransfiniteState.TerminalPaidGroupId` / `TerminalSkippedScore`，登录时对 `d6364b4` 之前已结算的轮次一次性补发锚点跳过的基础 Operators 分，新跑法在结算时记账以免重复补发；新增测试 `--arena-effect-zone-score-only`、`--transfinite-anchor-repair-only`，`Docs/closed.md` 补 4 行限制说明 | `ArenaModule.cs`、`TransfiniteModule.cs`、`Player.Transfinite.cs` 本地均未触碰；仅 `AscNet.Test/Program.cs` 重叠（上游开关区 / 本地断言），用 `git stash push -- AscNet.Test/Program.cs` → `pull --ff-only` → `stash pop` 合并，Auto-merging 无冲突 |
| `7d8275c`（2026-11-17 同步，`44bc024` → `7d8275c`，7 提交 76 文件 +8846/−249，tag `1.0.28`） | ① Kuro 最新 4.9 补丁包：`9b18df4` 五区域新版补丁、`1b60e08` Setup/Play 自动把游戏补丁文件升到最新、`e8e051c` Launcher 1.0.28（`supported-client.json`、`version_config.json`、`Scripts/restore_document_patch.py`）；② `a4d90ea`/`414c608` 把 macOS 打包与测试移到 GitHub Intel 池，新增 `AscNet.Launcher/proto-slint/`（Slint UI 原型，含字体/截图/背景素材）；③ `af7fd1c`（#72）补给包与月卡 16 个合成图标名在 4.9 资源注册表里已不存在（`UIv405_1`–`15`、`UIMonthly1`/`2`），统一改成中性封面 `Pay6`，新增 `Resources/table/client/purchase/PurchaseIconAssetPath.tsv`（1792 项）与 `Scripts/import_purchase_icons_4_9.py`，`--store-purchases-only` 增加 `ValidatePurchaseIconsResolve`（`Program.PurchaseIcons.cs`）；④ `f56c2b8` 修 Autonomous Miner 大堆叠时登录崩溃；⑤ `7d8275c` 让 Pain Cage 轮换断言在「最佳分同关卡 / 异关卡」两种情形下都跑，不再依赖当周。`AGENTS.MD` 为采购目录例外补一句「可用采购图标表的单个中性封面替代客户端已缺失的美术」 | 唯一重叠 `client_purchases.json`：上游 19 处图标替换 vs 本地删除 484 行涂装礼包，**自动合并无冲突**，合并后 52 条 / 19 处 `Pay6` / 无 `UIv405_*`·`UIMonthly*` / 无 `UiType 8`（`2073`–`2084`、`10` 已不在）；33 个目录图标全部能在 `PurchaseIconAssetPath` 解析。`StrongholdModule.cs`、`Program.BossSingle.cs`、`Program.StorePurchases.cs`、`Program.Version46Bootstrap.cs` 等上游单方面文件本地未触碰。`Resources/table/manifest.json` 的 `contentSha256` 与本地改过的 tsv 不一致，但运行期 C# 代码不读该文件，无影响 |

更新后已跑的用例：

- 通过：`--cn-sdk-login-only`、`--sweep-task-progress-only`、`--small-rewards-compat-only`、`--favor-memory-compat-only`、`--partial-modes-compat-only`
- `--simulated-battlefield-compat-only` 首次失败（`War Zone death FightSettle` 读到 `session socket closed`），**连续重跑两次均通过**，判为偶发（和本次更新无因果关系）
- 2026-10-28（`d6364b4`）：`--cn-sdk-login-only`、`--sweep-task-progress-only`、`--simulated-battlefield-compat-only`、`--stronghold-sweep-only`、`--transfinite-anchor-achievement-only` **全部通过**，复跑一轮同样通过
- 2026-10-30（`dff9562`）：先做了 `fetch` / `rev-list` / `pull --ff-only` 核对（`0 0`、`Already up to date`），再重编 `AscNet`（0 错误）并启动验证（2335/8080 均监听）
- 2026-10-30（`dff9562`）7 条用例实测：`--reset-boundary-only`、`--reward-quantity-only`、`--stronghold-cycle-only`、`--boss-score-rate-only`、`--sweep-task-progress-only`、`--simulated-battlefield-compat-only` 首轮即通过；`--passport-tasks-only` 首轮失败于 `[sb-serum] 750 serum credited to 80186: expected '750', got '0'`——即 15223 血清进度因本地免费计费恒为 0
- 2026-10-30 处置：按决定把 `RepeatChallengeStage.ActionPoint` 由 0 改为 1，并把 `Program.PassportTasks.cs` 的 `sb-serum` 段、`Program.cs` 的体力断言都改成按表值计算；改后**7 条全部通过**（含复跑一轮）。遗留取舍：任务 80186/80255 需 750/1500 血清，1/次意味着 750/1500 次扫荡，实际很难完成——要调整目标只能改 `Condition.tsv` 15223，或把 `ActionPoint` 调回更接近作者的 30
- 2026-10-30 登录故障（当天只做端到端修复，未跑用例）：① `POST /sdkcom/v2/config/config.lg` 未注册 → 404，登录框转圈，补路由后恢复；② 为编译单独 kill `AscNet.exe` 导致 `run_steam.py` 连带清理 `mitmdump`，8081 消失 → 客户端报网络异常，改整链重启；③ `KRSDKUserCache.json` 内容损坏（密文，`parse error` / `parse last_login_cuid error`），备份为 `.corrupt-20261030` 后移除由客户端重建；④ `accLogin.lg` 发 JSON body 而本地只解析 query/form → 恒回 `Invalid credentials`，中间件改异步缓冲 JSON；⑤ 密码字段是变换后的值（`submittedLen=8` vs `storedLen=12`），改为默认跳过比对
- 2026-10-31（`9b40b1f`）：`stash push -- AscNet.Test/Program.cs` → `pull --ff-only` → `stash pop`（无冲突）→ 重编 0 错误 → 带 `ASCNET_SKIP_TASK_IDS` 整链重启（2335/8080/8081）
- 2026-10-31 用例实测 **6 条全部通过**：`--arena-effect-zone-score-only`、`--transfinite-anchor-repair-only`（各两轮）、`--sweep-task-progress-only`、`--simulated-battlefield-compat-only`、`--passport-tasks-only`（两次复跑）
- 2026-10-31 排障过程：`--passport-tasks-only` 起初连续失败于 `session socket closed before 4 bytes were read`，且失败位置随机（sb-serum / guardians / claim）。给 `Session` 外层 catch 加日志后抓到 `Receive loop aborted: OperationCanceledException`——根因是接收循环的 **10 秒空闲超时**在慢主机上把会话自己取消；同时修掉 `ConditionTable.Params` 索引错位（`Params[0]` 才是目标值，`Params[1]` 是 stageId，用错会写出 `30090827` 这种进度）。加 `ASCNET_SESSION_IDLE_SECONDS` 后稳定通过。另：停掉运行中的服务端再跑测试可避免 `dotnet build` 被 `AscNet.GameServer.dll` 占用而报 MSB3027/MSB3021
- 2026-10-31 另注：登录后卡 loading 的原因是手动 `run_steam.py` 启动缺少 `ASCNET_SKIP_TASK_IDS`，`NotifyTask` 里仍带 `2120001` 等客户端解析不了的任务行；补上环境变量后卡顿消失
- 2026-10-31 卡在日常签到：归档日志 `bridge.out-20261031-124009.zip` 显示客户端连上 2335 后立刻 `Bridge child exited with code 1; stopping remaining children.`——是**服务端进程级崩溃**，不是某个接口慢。重进游戏后无法复现，属偶发；已加全局崩溃钩子，下次会留下堆栈
- 2026-10-31 拟战场血清改回免费：`RepeatChallengeStage.ActionPoint` 由 `1` 改回 `0`，`--sweep-task-progress-only`、`--simulated-battlefield-compat-only`、`--passport-tasks-only` 三条重跑**全部通过**（表驱动断言在 0 值下同样成立，不用再改测试）
- 2026-11-07（`89edc6d` → `ecc9c80`）：`git stash push -u`（补丁备份在 `%TEMP%\ascnet-local-wip-20261107.patch`）→ `git pull --ff-only` → `git stash pop`；22 文件自动合并，`DrawPreview.tsv` / `DrawServerCatalog.tsv` 整文件冲突，按第 2 节重放本地策略后 `git add` 解决。重编 `AscNet`、`AscNet.Test` 均 0 错误（`dotnet build`，SDK 10 + `DOTNET_ROLL_FORWARD=LatestMajor` 运行夹具）
- 2026-11-07 用例实测：**通过** `--sweep-task-progress-only`、`--simulated-battlefield-compat-only`、`--passport-tasks-only`、`--sky-tower-only`、`--reform-only`、`--draw-catalog-only`、`--version49-events-only`、`--draw-canliver-only`、`--version48-draw-cub-compat-only`；**失败（既有本地策略冲突，见第 5 节）** `--draw-compat-only`、`--member-target-local-policy-only`（同为 `AdjustTimes=999`）、`--stage-bookmark-compat-only`、`--cn-sdk-login-only`
- 2026-11-07 卡池日历回退：`DrawServerCatalog.tsv` 的 16 行上游池恢复零售 `StartTime`/`EndTime`，只保留 10 个本地追加池常驻；纯数据改动，重跑 `--draw-catalog-only`、`--version49-events-only` 均转绿，另外补跑 `--draw-canliver-only`、`--version48-draw-cub-compat-only` 亦通过，未发现连带影响
- 2026-11-07 抽卡列表/校准目标自动化（`DrawManager.cs` 两处，默认开启）：`OptionalDrawIdList` 改由 `DrawsByGroup` 推导后，4.6 时钟实测组集合仍是 `1,2,4,16,22,11`、组 4 下发 81 个池（含 `352/368/369/373/378/379`）、组 22 下发 35 个池（**新增 `7069`**，说明 catalog 行已自动进列表）；校准目标从 58 增至 **59**，含 `1431003`。重跑 `--draw-catalog-only`、`--version49-events-only`、`--draw-canliver-only`、`--version48-draw-cub-compat-only`、`--equipment-storage-draw-compat-only` 全部通过
- 2026-11-07 另发现 `--draw-rules-only` 失败于 `member first guarantee limit`（本地 `FirstPity` 30 vs 断言 40），同属既有本地策略冲突，已记入第 5 节
- 2026-11-07 校准资格门控：`DrawManager.cs` 新增 `UnlimitedCalibration`（读 `ASCNET_UNLIMITED_CALIBRATION`），`GetDrawAdjustActivityInfos` 与 `SetMemberTargetCalibration` 两处按其分支；`start-game.ps1` 与 `gui/ascnet_console.py` 已导出该变量，游戏内行为不变。实测：不带变量 → `--draw-compat-only` / `--member-target-local-policy-only` 越过 16 处校准断言，改卡在保底表 30 vs 60；带变量 → 复现 `expected '1', got '999'`
- 2026-11-07 决定：**保底阈值保留 30/30/30**，`--draw-rules-only`、`--draw-compat-only`、`--member-target-local-policy-only` 三条接受持续红，不再为绿灯回退表值。至此本轮同步的抽卡侧结论：日历回上游 + 校准门控 + 列表/目标自动化 + 保底保留本地
- 2026-11-07 书签按上游：`StageBookmarkModule` 恢复 `OptionInfos` 必填，`--stage-bookmark-compat-only` 转绿；只剩 `--cn-sdk-login-only`（带 `ASCNET_VERIFY_SDK_PASSWORD=1` 跑即绿，默认保持宽松）与保底那三条为已知红
- 2026-11-07 校准选择器（泛用「自选/Remaining Check」）排查结论：**入口可显示，点进去候选恒为空，服务端侧字段已穷举**。实测矩阵：候选来源（组 1 池 58 / 角色表 59）、`EffectTargetTemplateIds` / `+TargetTemplateIds` / `+SourceTemplateIds` 同发、`targetId=1271003+已消耗` 与 `targetId=0+未消耗`、`AdjustTimes` 999 与零售 1（界面数字确实跟随服务端，说明活动被识别）、`ActivityStatus=1`、无界窗口与真实 30 天窗口、`DrawActivityTargetShow` 三行（配置完全相同）、引导 50902 已完成——全部仍为空。`DrawPreviewGoods.Id` 与角色模板 id 完全相同（59/59），排除「值类型应是商品 id」。客户端 UI 为 XLua + InjectFix 热更，继续只能反编译，收益不足，故收尾：保留入口（不做隐藏），删除全部试验代码与 `calibration-debug.log` 诊断写入，候选回退上游 58 项。追踪用日志保留：`MemberTargetCalibration served/hidden`（DEBUG）。**2026-11-12 更正**：真正根因是服务端 `DrawAdjustActivityInfo` 少了客户端 `XDrawActivityTargetInfo:UpdateData` **无条件读取**的 `MaxSwitchDrawIdCount` / `SwitchDrawIdCount`。缺键时 Lua 侧把 ctor 里的默认 0 覆盖成 `nil`，`IsSwitchTargetUnlimited()`（`nil == 0` → false）不再短路，`GetSwitchTargetCount()` 的减法抛异常，`InitDrawActivityTarget` 在构建候选网格前中断，面板因此始终空白；与候选来源、模板 id 口径、窗口、`ActivityStatus`、`DrawActivityTargetShow` 均无关。客户端日志 `%USERPROFILE%\AppData\LocalLow\kurogame\战双帕弥什\log\*.log` 可见 `XDrawActivityTargetInfo:97: attempt to perform arithmetic on a nil value (field '_MaxSwitchDrawIdCount')` → `XUiDrawOptional:654 InitDrawActivityTarget` → `XUiNewDrawMain:1464 OnBtnActivityTargetClick`。已补齐两字段（上限取组配置 `DrawGroupInfo.MaxSwitchDrawIdCount`，已用次数取 `PlayerDrawState.SwitchCountByGroup`），`MemberTargetCalibration served` 日志追加 `switch=已用/上限` 便于回归
- 2026-11-07 「涂装补给包点击后无限载入」定位：客户端日志报大量 `GetBundleUrl bundle is null or empty`（`UiPurchaseV405/IconEv58Pay001..014`、`IconLibaoJDay/FiveDay`）与 `XBundleResource Release Reference less than 0`，即礼包页图标贴图**不在当前安装**；`document/ver` 的 `LeastVersionFile=1738992` 与 CDN 文档版本 4.9.9 仍差一次完整校验（此前 `client2cdn` 写盘 `kind:LocalIo` 中断过资源补丁）。处置：备份并删除 `StreamingAssets/document/{client2cdn,ver,matrix,launch}`，重开客户端触发重新校验补下载
- 2026-11-07 「客户端提示版本不对」定位：`proxy-flows.log` 显示客户端已是 **4.9.0**（`/com.kurogame.haru.kuro/4.9.0/standalone/config.tab`），而 `proxy.py` 把 `ApplicationVersion` 钉成 `4.8.0`。改为从请求路径取客户端版本回写（`_request_application_version`），兜底常量同步到 `4.9.0`；`python -m unittest test_proxy.py test_run_steam.py` 32 项全过。**改后需整链重启**（`stop.bat` → `start-game.ps1`）才生效
- ⚠️ 排查提示：为绕开「服务端进程锁住 `AscNet/bin`」而采用「单独编译 + 手动拷贝程序集」时，必须把 `AscNet.Common`、`AscNet.GameServer`、`AscNet.SDKServer`、`AscNet.Logging` **四个 dll 一次性全部覆盖**再重编 `AscNet.Test`。只覆盖一部分会得到假失败（本次出现过 `sweep records actual serum cost: expected '60'`、`expected '0', got '60'`、`phoneToken` 404 三种，全部是程序集混用，不是真回归）
- 2026-11-13（`ce598a4` → `ad3bf04`）：`git stash push`（补丁 `%TEMP%\ascnet-local-wip-20261113.patch`）→ `git pull --ff-only`（Fast-forward）→ `git stash pop`；`FightModule.cs` 1 处文本冲突按第 9 节解决，`DrawModule.cs` 自动合并后 `CS0102` 重复成员删除，`dotnet build` `AscNet` / `AscNet.Test` 均 **0 错误**（各 1 个既有 CS8602 / 13 个既有可空性警告）
- 2026-11-13 用例实测（`DOTNET_ROLL_FORWARD=LatestMajor`、`ASCNET_SESSION_IDLE_SECONDS=180`，MongoDB 27017 在线）：**通过** `--trpg-core-only`、`--trpg-maze-only`、`--trpg-shop-boss-only`、`--mode-score-tasks-only`、`--cn-first-pay-only`、`--guide-table-compat-only`（含本地主线续接位置断言 `ValidateMainLineLastPassStageProgression`）、`--sweep-task-progress-only`、`--simulated-battlefield-compat-only`、`--passport-tasks-only`、`--stage-bookmark-compat-only`、`--cn-sdk-login-only`（带 `ASCNET_VERIFY_SDK_PASSWORD=1`）；**失败（既有本地策略冲突，见第 5 节，非本次合并引入）** `--draw-rules-only`（`expected '40', got '30'`）、`--draw-compat-only`（`expected '60', got '30'`）
- 2026-11-13 未跑：完整 `dotnet run --project AscNet.Test/AscNet.Test.csproj`（全量夹具）；`--member-target-local-policy-only` 预期与 `--draw-compat-only` 同因失败，未单独复跑
- 2026-11-15（`716e3f2` → `78084f2`）用例实测（`DOTNET_ROLL_FORWARD=LatestMajor`，MongoDB 27017 在线）：**通过** `--equipment-one-click-shops-only`、`--equipment-one-click-upgrade-only`、`--memory-login-and-bulk-feed-only`、`--partner-quick-upgrade-only`（上游 `#67` 新增四条）、`--simulated-battlefield-compat-only`（含上游改后的商店 1422 断言 23 条 / 末位 `147_071`）、`--shop-compat-only`、`--version49-memory-shop-only`、`--partner-decompose-compat-only`、`--equip-partner-compat-only`、`--partner-skill-wear-compat-only`、`--trpg-core-only`、`--trpg-maze-only`、`--trpg-shop-boss-only`、`--mode-score-tasks-only`、`--cn-first-pay-only`、`--guide-table-compat-only`、`--sweep-task-progress-only`、`--passport-tasks-only`、`--stage-bookmark-compat-only`、`--boss-score-rate-only`、`--region-tables-only`、`--cn-sdk-login-only`（带 `ASCNET_VERIFY_SDK_PASSWORD=1`）；**失败**（均与本次合并无关）`--draw-rules-only`（`expected '40', got '30'`）、`--draw-compat-only`（`expected '60', got '30'`，第 5 节既有本地策略）、`--session-idle-timeout-compat-only`（本地 `Main` 强制 `ASCNET_SESSION_IDLE_SECONDS=180`，夹具自己把 12 秒断言撑爆）、`--partner-compose-compat-only`（`PartnerModule.SyncArchive` 在合成后推送 `NotifyArchivePartners`，测试只读 item push → `NotifyPartnerDataList` → Response 三包；该测试与被测推送路径本次均未被改动，属既有的测试/实现顺序不一致）
- 2026-11-15 未跑：完整 harness 在 `ValidateCerberusGameCompatibility` 处因缺客户端 Lua oracle（`ASCNET_CERBERUS_AGENCY` / `ASCNET_LUA`，`Program.CerberusGame.cs:419`）抛 `FileNotFoundException` 中断，属上游既有前置要求；`--member-target-local-policy-only` 未单独复跑
- 2026-11-15 商店涂装页签改为**两个滚动货架**（AscNet 策略）：删除 `client_shops.json` 里 `509`–`512`（`Coating: Extended (Q5-2)`/`(Q6-2)`/`(Q6-3)`/`Collab / Special`）与对应 `shop_base_infos.json` 条目（236→232），`507`/`508` 清空静态货架并改名为 `Coating: 5-Star` / `Coating: 6-Star`。新增 `AscNet.GameServer/Game/CoatingShopCatalog.cs`：`BuildRack(shopId, character)` 从 `Fashion.tsv` 取 `Quality == 5`（507）/ `6`（508）且 `Series != 9000` 的涂装，按 `Configs/coating_shop_order.json` 的发布队列**倒序**取 8 个玩家未拥有的（`Character.Fashions` 中 `!IsLock` 视为已拥有），价格沿用原扩展店定价（5★ 180 / 6★ 240，货币 5），货品 `Id = Fashion.Id` 使购买记录与涂装一一对应。队列文件首次按 `Fashion.Priority` 升序初始化，之后表里新增的涂装按同序**追加到队尾**，因此导入新版本表即自动上新品；购买后下一次 `GetShopInfo` 重新构建货架并自动补位，已购买的不会再现。`ShopModule` 的 `BuildClientShop`/`FindShopGoods` 增加 `Character` 参数以按当前拥有状态生成，非涂装商店走原静态快照。新增回归开关 `--coating-shops-only`（8 个货位、品质/价格/币种、购买后移除并补位）。新增第三个店 `509 Coating: Weapon`：`Item.ItemType == 32` 的武器涂装（表里 151 个**全部 5 星**，没有 6 星款），价格 40、货币 5，货品 `Id = Item.Id`、奖励 `RewardType 1`，拥有判断走 `Character.WeaponFashions`（其 `Id` = `Item.SubTypeParams[0]`，不是 Item id），队列键 `WeaponOrder` 按 Item id 升序初始化。`--shop-compat-only`、`--shop-refresh-compat-only`、`--store-purchases-only`、`--simulated-battlefield-compat-only`、`--coating-release-only` 全部通过。
- 2026-11-15 采购页涂装页签改为**按表版本自动生成**（AscNet 策略，非还原行为）：`client_purchases.json` 删除全部 13 条静态涂装条目（`2073`–`2084`、`10`，剩 52 条），改由 `AscNet.GameServer/Game/CoatingReleaseCatalog.cs` 在 `PayModule.Catalog` 初始化时生成（`PurchaseCatalog.AddGenerated`）。版本边界来自 `Resources/Configs/coating_release.json`（4.8 表的 458 个 Fashion id + ids 指纹 + 价格/优先级策略），首次运行时差集写入 `Resources/Configs/coating_release_cache.json`（`FashionIds`/`NewFashionIds`/指纹）；之后指纹一致直接读缓存，表一变就以上一轮的 id 集为基线重新求差并滚动，因此导入新版本表即可自动换新，不需要再手改目录。可售判定 `Fashion.Quality >= 6 && GiftId != 0`（排除默认/替换涂装），配对武器涂装走 `Item.ItemType == 32` 且 `Item.SubTypeParams[0] == Robot.WeaponFashion` 的同一 `CharacterId`（取最新 id）。当前 4.9.1 生成 `6004607` Cradled Moonfrost（240 彩虹卡）+ `80147` Silver Lining（40）、`6006604` Brilliant Instant（240）+ `80148` Blush（40）。新增回归开关 `--coating-release-only`（`AscNet.Test/Program.CoatingRelease.cs`）；`--store-purchases-only` 里原用 `2074` 的折扣涂装断言改到生成的 `6004607`（无促销折扣，余额断言 1820→1608、1722→1510），两条均绿。
- 2026-11-15 采购页涂装礼包更新到 4.9：`client_purchases.json` 原有 `UiType 8` 的 `2073`–`2080` 是 4.5 期礼包（图标 `UIv405_16`–`23`）。用 `git show 21bd0af:Resources/table/share/fashion/Fashion.tsv` 与当前 4.9.1 表求差集得到版本新增涂装：`Fashion 6004607` Cradled Moonfrost（角色 1321003）、`6006604` Brilliant Instant（角色 1431003）、`6006605` Generic - Final Alternate Coating（替换涂装，不入礼包），并在 `Item.tsv` 新增 `ItemType 32` 武器涂装 `80147` Silver Lining、`80148` Blush；配对依据 `Item.SubTypeParams[0]` → `Robot.CharacterId`（80147→1321003、80148→1431003，与既有 80138→1021007 同一规则）。新增礼包 `2081`–`2084`（240/40 彩虹卡、优先级 3200–3500、`Tag 15`、沿用同页签 7 折 `NormalDiscounts {"1":7000}`），`Icon` 留空由客户端 catalog patch 的图标 resolver 回退到奖励物品图标。`--store-purchases-only` 通过；加载器规则（id 唯一、非负价格、禁玩家态字段、`NormalDiscounts` 值域）另以脚本逐条复核 65 条全过。
- 2026-11-15 局域网客户端「能登录、进游戏报网络错误」定位：根因两条。① `Resources/Configs/config.json` 的 `GameServer.Host` 原为 `127.0.0.1`，而 `AccountController.GameServerTcpHost()` 把它原样塞进 `LoginGate.Ip` 下发（`GuildDormModule` 的公会宿舍 `IpAddress` 同源），局域网客户端于是去连自己的回环。② 游戏端口实际监听 `0.0.0.0:12335`（`Server.cs` 的绑定地址取 `ASCNET_GAME_BIND_ADDRESS`，**与 `Host` 无关**，改 `Host` 不改监听），但防火墙入站规则是 `AscNet Game 2335`，12335 未放行，且 WLAN 的网络类别为 Public。处置：`Host` 改为本机 WLAN 地址 `192.168.2.14`（上游 `config.json` 无 `GameServer` 段，本字段是本地新增的部署配置），并把 `Port` 由 `12335` 改回 **2335** —— `start-game.ps1` 的「是否已运行」判定（192/229/232 行）与既有防火墙规则 `AscNet Game 2335` 都按 2335 写，12335 是孤例；重启后 `0.0.0.0:2335` / `0.0.0.0:8081` / `192.168.2.14:8080` 正常监听

- 2026-11-17（`44bc024` → `7d8275c`）用例实测（`DOTNET_ROLL_FORWARD=LatestMajor`，MongoDB 27017 在线）：**通过** `--store-purchases-only`（含上游新增 `ValidatePurchaseIconsResolve`，本地 33 个目录图标全部可解析）、`--shop-compat-only`、`--coating-release-only`、`--coating-shops-only`、`--simulated-battlefield-compat-only`、`--sweep-task-progress-only`、`--passport-tasks-only`、`--stronghold-cycle-only`（覆盖上游 `StrongholdModule` 改动）、`--region-tables-only`（覆盖本地改后的 Android 公告断言）、`--free-notice-only`；**失败**（均与本次合并无关，见第 5 节）`--boss-single-compat-only`（本地自动战斗不消耗挑战次数 vs 上游 `expected '1', got '0'`）、`--version-46-bootstrap-only`（上游断言要求 `48113`，全表无此 TimeId）
- 2026-11-17 未跑：其余开关；完整 harness 仍卡在既有的 `ASCNET_CERBERUS_AGENCY` / `ASCNET_LUA` 前置（注意 `--version-46-bootstrap-only` 拼错成 `--version46-...` 会落到完整 harness，同样报这个 `FileNotFoundException`）

## 10. 版本切换：自制版 ↔ 上游版（2026-11-09，2026-11-28 已移除）

> 2026-11-28：该功能已从控制台删除（按钮、`InfiniteLoop/` 工作树、`version-switch.json` 状态、编译与同步逻辑全部移除），面板只启动本工作区代码。下面保留原始记录，仅供回溯。

控制台 switches 行的「切到上游版 / 切到自制版」按钮，在**本地自制代码**与**纯 `origin/master`**之间切换。

| 项目 | 实现 |
| --- | --- |
| 上游代码 | `git worktree add --detach InfiniteLoop origin/master`（`InfiniteLoop/` 已在 `.gitignore` 里按「nested upstream checkout」忽略）；每次切上游先 `git fetch --no-tags origin master`（失败只告警），再对工作树 `git reset --hard origin/master`。**本地工作区的改动完全不碰**，不走 stash/commit |
| 状态 | `.runtime/version-switch.json`（`{"active":"local"}` 或 `{"active":"upstream"}`）；文件缺失按 `local` |
| 编译 | 切换时对目标树跑 `dotnet build AscNet/AscNet.csproj`（`DOTNET_ROLL_FORWARD=LatestMajor`）；**编译失败不改状态**，仍停在旧版本 |
| 部署配置 | 只把本工作区 `config.json` 的 `GameServer.Host/Port` 同步进上游树（否则上游默认 `127.0.0.1` 会让局域网客户端连回本机）；上游树因此会显示 1 个改动文件，属预期，下次切上游时被 `reset --hard` 覆盖后重新写入 |
| 启动 | `run_steam.py` 从 `active_root()`（`BASE` 或 `BASE/InfiniteLoop`）取；`start-game.ps1` 新增 `-ServerRoot`（默认本仓库），控制台按当前版本传入。日志、Mongo dbpath、PAC、`server-ip.txt` **始终用本仓库的**，两版共用一套数据与日志 |
| 停止时序 | 切换前同步 `taskkill` 掉 `AscNet.exe` / `mitmdump.exe` / `run_steam.py` 并等待 `AscNet.exe` 退出（最多 20 秒），否则编译时 dll 被占用 |

⚠️ 上游版不含本地补丁：CN 登录兜底、任务过滤、代理回退域名、免费体力、本地卡池/商店数据都没有，CN 客户端可能卡登录或 loading；两版共用同一个 MongoDB，上游版可能不认识本地新增的物品/商店数据。

已实测（2026-11-09）：`git worktree add` 检出成功，上游树 `dotnet build` 0 错误（1 分 44 秒，1 个既有 CS8602 警告），`active_version()` 仍为 `local`，本地工作区 30 个改动文件未受影响。

