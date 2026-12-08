# 服务器 mod（ServerMods/）

服务器 mod 与客户端 Lua mod 是两套东西，目录也不同：

| | 目录 | 装到哪 | 内容 |
| --- | --- | --- | --- |
| 客户端 mod | `Mods/<id>/` | 启动器装进游戏客户端 | Lua 模块、`.diff`、替换表 |
| 服务器 mod | `ServerMods/<id>/` | 服务器读，不进客户端 | JSON 数据覆盖 + 服务器特性开关 |

目标是让服务器代码尽量保持上游原样：本地策略以 mod 的形式提供，关掉 mod 就回到上游行为。`ServerMods/` 不在 `Resources/` 下，所以启动器刷新资源时不会覆盖。

## 结构

```
ServerMods/<id>/
  mod.json       {"name": "...", "description": "...", "enabled": true, "features": ["..."]}
  tables.json    {"update": {...}, "append": {...}}
  configs.json   {"Configs/client_shops.json": {...}}
```

- `enabled` 缺省为 `true`。目录名（去掉前缀 `_` 的目录会被忽略）就是 mod id。
- `tables.json` 的键是 TSV 文件名去掉扩展名，例如 `DrawServerRule`、`DrawServerCatalog`。
  - `update`：按行键覆盖已有字段。
  - `append`：追加新行，必须给全 `Id` 等字段。
  - 行键默认是 `Id` 列；表没有 `Id` 时用第一个能唯一标识被寻址行的列（例如 `DrawServerRule.GroupId`）。
- `configs.json` 的键是传给 `JsonSnapshot` 的相对路径，例如 `Configs/client_shops.json`。对象递归合并，数组和标量整体替换。
- `features`：打开服务器里已有的代码路径（见下表）。代码本身在仓库里，mod 只负责开关。

## 特性开关

| 值 | 作用 | 关闭后 |
| --- | --- | --- |
| `draw.dynamic-catalog` | 用客户端抽卡表推导卡池目录（`Game/DynamicDrawCatalog.cs`） | 回到上游 `DrawManager.cs` 里手写的 725 条卡池 |
| `shop.coating-release` | 采购页涂装礼包按表版本自动生成 | 只用 `client_purchases.json` 里的静态条目 |

## 生效时机

- 数据覆盖：`/mod reload` 会清空表缓存，下一次读表即生效。
- 特性开关与启动期快照：`DrawManager` 的卡池目录、商店目录这类在类型初始化/`Lazy` 里只构建一次的模块，切换后需要重启服务器。
- 覆盖失败（表名不存在、列名不存在、类型不符、行键找不到）只会禁用该 mod 并记录原因，服务器继续运行。

## 命令

```
/mod                    列出所有 mod 及状态
/mod on <id>            打开（写回 mod.json 的 enabled）
/mod off <id>           关闭
/mod reload             重新读取全部 mod 并清空表缓存
```

## 现装 mod

| id | 内容 |
| --- | --- |
| `dynamic-draw-catalog` | 卡池不写死（特性 `draw.dynamic-catalog`） |
| `draw-catalog` | 10 个常驻武器/Cub 池（352/368/369/373/378/379、7064/7065/7049/7050） |
| `draw-pity` | 基础池保底 30/30/30 |
| `coating-shops` | 507/508/509 涂装店 + 采购页涂装礼包（特性 `shop.coating-release`） |
| `_template` | 复制用的空模板，加载器忽略 |

## 加一个 mod

1. 复制 `ServerMods/_template/`，重命名为想要的 id。
2. 改 `mod.json` 的 `name`/`description`，`enabled` 设为 `true`。
3. 只改数据就填 `tables.json` / `configs.json`；需要新机制时，在服务器加一处扩展点与特性名，再在这里声明。
4. `/mod reload` 或重启后确认 `/mod list` 里没有 `invalid`。

## 安卓服务器

`ServerMods/` 会和 `Resources/` 一起打进 APK：`Scripts/build-apk.ps1` 调 `AscNet.Android/pack-resources.ps1` 生成
`ascnet-servermods.zip`，`ServerHost.Prepare` 在版本变化时解包到 `<filesDir>/server/ServerMods`（与 `Resources` 同级，
也就是服务端的工作目录）。没有 `ServerMods/` 的构建不会带这个资源，设备上已有的 mod 也不会被删。

App 首页的 **服务器 Mod** 按钮打开弹框，逐项显示每个 mod 的开关；勾选直接改写该 mod 的 `mod.json`。升级 APK 时
先读旧的 `enabled` 再解包，所以设备上做的开关选择不会因为换包被重置。

生效方式与 PC 相同：纯数据重启服务端，或在游戏内 `/mod reload`；卡池与商店目录在服务端启动时构建，必须重启。
