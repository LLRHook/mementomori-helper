# Changelog

All notable changes to this project are documented here.

## [Unreleased]

### 中文

- 魔女邀请函从服务器读取可选角色，并按游戏客户端的请求格式领取，无法确认有效角色时跳过。优先选择能补齐 SSR 升阶素材的角色，光暗角色只使用同名素材。尚不能升至 SSR 时，优先于素材选择未拥有的 A 级及以上角色。每个任务最多尝试开启一次，重新登录重试时沿用同一额度。

- 自动开启有角色奖励的宝箱（包括魔女心片和魔女之信）时，根据奖励类型计算角色数量，并为祈愿预留 10 个角色栏位。

- 等级链接 120：仅在启用素材升阶时按需求保留同属性 SR+ 素材，并按属性记录库存与需求。自动升阶可完成合规的 R+ → SR → SR+ 合成链，基准队伍优先保留更容易继续升阶的角色。重置等级前会重新确认阵容与基准队伍，每个任务最多重置 5 次，每个服务器日（04:00 起）最多尝试 20 次，重启后仍计数，并保留至少 3,000 免费钻石。仅在跳过原因发生变化时记录。未评级的原生 SR 角色不会作为异名素材。

- 任务奖励处理会完成首次访问拼图图鉴任务，并领取服务器标记为可领取的钻石。

- 免费武具祈愿遵守主线解锁条件，只使用零成本按钮，且每个服务器日最多记录一次未解锁提示。

- 装备熔炼日志显示实际获得的碎片（13:2）。

- 自动抽卡根据服务器轮换跳过未开放的属性祈愿。服务器时区未知时暂停属性祈愿，并在任务日志记录服务器拒绝的抽卡。同时开放时，灵魂祈愿券优先用于 SR+ 素材缺口最大的属性。

- 每日装备熔炼默认只预览。开启后仅处理通过上阵装备比较和各部位职业库存保留规则的闲置普通装备。
- 自动镶嵌会优先用符文券和金币购买主力队职业主属性符文，以更高等级的符文替换较弱的符文。
- 每日首领战和无穷之塔重打可用挑战券购买额外次数，购券请求只使用对应挑战券，并在服务器 04:00 重置后优先使用免费次数。
- 已结束的任务组仍可领取状态为待领取的普通任务奖励和活跃度奖励。
- 基础魔女称号的评级回退仅适用于光冥属性。

### English

- Witch’s Invitation loads its choices from the game server and uses the client’s character-selection request. It skips the opening when the pool has no eligible character. An eligible pair that completes a protected target’s SSR materials comes first, with same-name fodder for Light and Dark. An unowned A-tier or higher character takes precedence over a pair that leaves the target short. A job can attempt one Invitation, including across a session retry.

- Auto-use reserves 10 character-box slots for summons when opening chests with character rewards, including Witch’s Shards and Letters.

- At the Level Link 120 wall, autopilot reserves only the eligible SR+ copies needed by team and base candidates when fodder rank-up is enabled, protects every saved deck, finishes eligible fodder chains when possible, and logs stock and demand by element. Base promotion favors characters with a path past 120 and checks the current base and saved decks before resetting levels. Unranked base-SR characters are ineligible as cross-character fodder. Level reset attempts are capped at five per job and 20 per server day (starting at 04:00), persist across helper restarts, and keep at least 3,000 free diamonds. Skipped resets are logged when the reason changes.

- Mission rewards visit the Panel Index once when its first-visit mission is pending and claim the diamonds when the server marks them ready.

- Free equipment summons honor the master-table quest unlock, use only zero-cost buttons, and log the lock once per server day.

- Smelting logs the Fragments (13:2) actually received.

- Autopilot skips closed elemental prayers using the server rotation and pauses them when the server clock is unavailable. When several are open, Tickets of Souls go first to the element with the largest SR+ fodder shortfall. Rejected draws appear in the job log.

- Daily gear smelting previews surplus gear by default. Opting in smelts individual plain pieces only after checking decked gear and keeping a reserve per slot and class.
- Socket runes uses Rune Tickets and gold on class main-stat runes for the main team and replaces weaker runes with stronger ones.
- Daily Boss and Tower of Infinity replays use their corresponding tickets for extra attempts after available attempts are used. The 04:00 server reset restores the free attempts before any ticket purchase.
- The base-tier fallback for standard witch titles is limited to Light and Dark elements.
- Claim ordinary mission and activity rewards marked available after their mission group ends.

## [2.2.3-fork.10] - 2026-12-12

### 中文

- 排名达成奖励支持空的已领取记录。单项领取失败后继续处理其他奖励，遇到可能导致会话失效的错误时停止。
- 按任务组查找活跃度奖励。初心者和限时任务使用完成次数，其余有奖组使用活跃度；跳过已过期的任务组。
- 角色评级同时核对属性和正式全名，或按完整词匹配角色名和称号。只有无称号角色与标准魔女可以使用基础评级。
- 自动抽卡支持可选 UP 卡池：按评级预选角色，确认保留钻石后设置并复核角色，再抽卡。保留已选角色和普通愿望清单。同一选择类型有多个卡池同时开放时，跳过自动设置。

### English

- Ranking-arrival rewards treat a missing claim history as empty. Individual claim errors leave the remaining rewards eligible, and errors that can drop the session stop the claim loop.
- Mission activity claims use completion counts for Beginner and Limited missions and use medal counts from the matching mission group for other activity rewards. Expired groups are skipped.
- Built-in tiers require the same element. Titled variants match by official full name or whole-word title qualifiers. Only untitled characters and standard witches can use a base entry.
- Autopilot previews the highest-tier character on selectable pickup banners, then sets and confirms the pickup only when the draw meets the tier and reserve rules. Existing selections and the standard Wish List are preserved. Automatic selection is skipped when cases of the same type overlap.

## [2.2.3-fork.9] - 2026-12-11

### 中文

- 操作执行中会话丢失（CommonNoSession）时，重新登录并重跑该操作一次；之前单操作任务（如传奇联赛）当天什么都不做（#8）。
- 传奇联赛：尚未获得资格时（服务器不提供对手）记录“尚未获得资格”，不再报空引用错误（#8）。

### English

- When an action loses the session partway (CommonNoSession), the helper logs back in and runs that action once more. Before,
  a single-action job such as the Legend League one did nothing that day (#8).
- Legend League: when the account has not qualified yet (the server offers no rivals), log "not qualified yet" instead of a
  null-reference error (#8).

## [2.2.3-fork.8] - 2026-12-09

### 中文

- 新操作「出售 N 角色」：出售未锁定、未上阵、未在等级链接中、等级为 1 的 N 角色，为抽卡腾出角色栏（#7）。

### English

- New action **Sell N characters**: sells N characters that are unlocked, level 1, and not in a deck or the Level Link, to free roster
  space for pulls (#7).

## [2.2.3-fork.7] - 2026-12-09

### 中文

- 新的自动成长步骤「解锁角色」：用角色碎片兑换角色（60 个碎片兑换 1 个 SR），升阶步骤会合并重复角色（#6）。
- 升级材料不足时，用完 1/2 小时的挂机奖励道具后，也会使用 6/8/24 小时的道具（#6）。
- 等级链接日志：只有真的卡在上限时才显示“上限”，材料不足时显示材料不足（#6）。

### English

- New autopilot step **Unlock characters**: turns character fragments into copies (60 make an SR) for the rank-up step to merge (#6).
- Level-up tops up materials with the 6/8/24-hour idle-reward items once the 1/2-hour ones run out (#6).
- The level-up log says the Level Link is capped only when it is, and "not enough gold/potions" otherwise (#6).

## [2.2.3-fork.6] - 2026-12-09

### 中文

- 突破等级链接 100（#5）：角色等级上限取决于稀有度（N/R/R+/SR 为 100，SR+ 为 120，SSR 为 140），等级链接等级是链接外第 5 高的等级。
  - 新的自动成长步骤「提升基础角色」：把卡在上限的基础角色换成能继续升级的角色，先把新角色升到链接等级，再花 50 钻石重置旧角色的等级，取回材料用于下一次替换。
  - 升阶可以使用同属性的 R+ 角色作为素材，但只用于升到 SR+，并且保留每个角色升到 SR+ 自己需要的副本（SR+ 素材仍需开启 RankUpWithFodder）。
  - 升级使用真实的稀有度上限；能超过链接等级的角色不足 5 个时停止，不再每小时报错。
  - 新的自动成长步骤「领取秘宝」：角色达到所需稀有度后立即提升秘宝（Arcana）等级。

### English

- Grow past Level Link 100 (#5): characters stop at a level cap set by their rarity (N/R/R+/SR 100, SR+ 120, SSR 140), and the
  Level Link level is the 5th highest level outside the link.
  - New autopilot step **Promote base**: swaps capped base characters for ones that can go higher. It levels the newcomer to the link
    level, then level-resets the old one (50 diamonds) to get its materials back for the next swap.
  - Rank-ups may use same-element R+ characters as fodder, only toward SR+ and without eating the copies a character needs for its
    own SR+ (SR+ fodder still needs RankUpWithFodder).
  - Level-up uses the real rarity caps and stops when fewer than five characters can pass the link level, instead of failing hourly.
  - New autopilot step **Claim Arcana**: raises each Arcana as soon as its characters reach the required rarity.

## [2.2.3-fork.5] - 2026-12-07

### 中文

- 等级链接：按服务器时区判断空位冷却（UTC-7 服务器会提早 7 小时判定冷却结束，导致每小时报错一次）。

### English

- Level Link: reads a slot's cooldown in the server's time zone. On a UTC-7 server it thought the slot was free 7 hours
  early and logged an error every hour until it really was.

## [2.2.3-fork.4] - 2026-12-07

Fork changes since upstream v2.2.2 (LLRHook/mementomori-helper).

### 中文

- 默认英文：网页界面、API 游戏文本、代码注释和日志（#2）。
- 自动成长：有重复角色时上阵等级最高的那一个（#1）。
- 时空洞窟（#3）：
  - 避开含有强于前 5 名存活角色战力 1.3 倍的战斗的路线；每条路线都有时选最弱的那条。
  - 加入援军时发送援军编号（服务器拒绝角色编号）。
  - 只有持有恢复道具时才使用，全员倒下时干净停止，不再每小时报错。
  - 活动期间只在本期第一次进入前卸下装备，不再每小时卸装。
  - 本期结束时间按服务器时区换算（服务器的 "UTC" 时间戳其实是服务器本地时间，早 7 小时）。
  - 新增路线选择、恢复道具和援军顺序的单元测试。
- CI：每个 PR 自动构建并运行测试。
- 说明文件以英文为主（readme.md），中文移到 readme.zh.md。

### English

- English by default: web UI, API game text, code comments and log messages (#2).
- Autopilot fields each character's strongest copy when you own duplicates (#1).
- Cave of Space-Time (#3):
  - Avoids paths with a fight stronger than 1.3x the best 5 living characters; when every path has one, takes the weakest.
  - Joins guests by guest id (the server refuses the character id).
  - Uses a recovery item only when one is held, so an all-down roster stops cleanly instead of failing every hour.
  - During events, takes gear off only before the first entry of a term instead of on every hourly run.
  - Reads the term end in the server's time zone (its "UTC" timestamps are its wall clock, 7 hours early for UTC-7).
  - Unit tests for path choice, recovery items and guest order.
- CI: build and test on every pull request.
- English README is the main one (readme.md); Chinese moved to readme.zh.md.

## [2.2.2] - 2026-11-01

Compared with v2.2.1.

### 中文

#### 新功能

**幻影神殿（设置 → 社交）**

- 「找不到房间就自己开房单刷」改为开关，**默认关闭**：关闭时等不到房间就放弃（恢复 2.2 之前的行为，小号继续等主号的房间）；打开才会自己开房单刷。
- 「等待房间时间」改为可配置，默认 10 分钟。
- 「进房后多久没开战就退出换个房间」改为可配置，默认 3 分钟，账号不会再有卡在死房间里的情况。
- 「自己开房连输几次就停」改为可配置，默认 3 次，`0` = 不停。
- 「整个任务最长跑多久」可配置，默认 20 分钟，防止账号卡在任务里。
- 「等不到房间 / 连败太多时降低一级关卡继续」开关，以及「在同一关卡等多少分钟后降」时间，默认 3 分钟；降低时活动关和普通关都会考虑。
- 「关卡等级」可手动指定，默认 `0` = 按奖励自动选择；低等级小号可以固定打某个等级，该等级不存在时用最接近的低级。

**Tamamo**

- 支持 tamamo.dev 的账号专用 key（账号菜单 → Issue Dedicated Key → Issue / Reissue → Copy），随请求发送 `X-Api-Auth-Token`，和原有的 `ApiKey` / `X-Auth-Token` 并存。
- 队伍页的提示从「在 F12 里从 localStorage 复制 token」改为账号菜单的操作步骤，并配上三张示意图（key 已打码），五种语言均已翻译。
- 专用 key 只显示一次、不过期；重新发行会让旧的失效。

#### 改进

- **默认语言改为简体中文**：之前首次打开是英文，现在界面直接是简体中文；词条缺失时仍回退到英语。
- **多语言补全**：`jaJP` 591 条、`koKR` 591 条、`zhTW` 593 条此前缺失，只能显示英文；现在五种语言都是完整的 1323 条。
- 修掉 7 个在游戏文本里根本不存在的 key（`[Loading]`、`[NoData]`、`[GuildDetailDialogTitle]`、`[GuildFameLabel]`、`[GuildTowerMaxFloorLabel]`、`[GuildDescriptionLabel]`、`[CommonReloadButtonLabel]`），之前会把这些原始 key 直接显示在界面上。
- 语言菜单改为按支持列表生成，顺序为 简体中文 / 繁體中文 / English / 日本語 / 한국어。

#### 修复

- **切换语言后界面立即更新**，不再需要刷新页面：`t` 在语言或词典变化时换新引用，所有订阅它的组件和依赖 `t` 的 memo/effect 自动重算；同时修掉快速连续切换时，先发出的旧语言请求晚到后覆盖新语言的问题。
- **部分语言显示空白**：游戏文本里有些语言（`zhCN` 430 条、`zhTW` 674 条、`koKR` 696 条、`jaJP` 82 条，其余语言上千条）是空字符串，界面会出现空白；接口现在用英语补齐缺失或为空的条目，前端 `t()` 也不再命中空串。
- **本地化接口性能**：不再每次请求都重新读取并反序列化 3 万条文本；缓存以 Master 文件的修改时间为准，Master 数据更新后自动重读，不需要重启。

#### 其他

- 新增 `scripts/locale-tools.mjs`（`pnpm locale:check` / `pnpm locale:missing`）：检查各语言覆盖率、列出缺失 key、导入导出待翻译 JSON，并可与游戏 Master 数据交叉核对。

### English

#### New

**Temple of Illusions (Settings → Social)**

- "Host a room and run it solo when no room is found" is now a switch, **off by default**: alts keep waiting to join your main's room like before 2.2, and only host when you turn it on.
- "Keep looking for a room for (minutes)" is now configurable, default 10.
- "Leave a room that doesn't start after (minutes)" is now configurable, default 3, so an account no longer sits in a dead room.
- "Stop after this many losses in a row" is now configurable, default 3, `0` = never.
- "Stop the whole task after (minutes)" is configurable, default 20, so no account gets stuck.
- "Try a lower quest instead of stopping" switch, plus "minutes on one quest before trying a lower one" (default 3); both event and normal quests are considered when dropping.
- "Quest level" can be pinned, default `0` = pick automatically by rewards; useful for low-level alts. If that level does not exist, the closest lower one is used.

**Tamamo**

- Support the per-account dedicated key (account menu → Issue Dedicated Key → Issue / Reissue → Copy), sent as `X-Api-Auth-Token` alongside the existing `ApiKey` / `X-Auth-Token` headers.
- The team page no longer tells you to dig the token out of localStorage in F12; it now shows the account-menu steps with three screenshots (key blacked out), translated into all five languages.
- The dedicated key is shown only once and never expires; reissuing cancels the old one.

#### Improvements

- **Simplified Chinese is now the default**: the UI used to start in English; it now starts in Simplified Chinese, with English still used when an entry is missing.
- **Completed the translations**: 591 `jaJP`, 591 `koKR` and 593 `zhTW` strings were missing and fell back to English; all five languages now define the full 1323 keys.
- Fixed 7 keys that do not exist in the game data and were rendered as raw text (`[Loading]`, `[NoData]`, `[GuildDetailDialogTitle]`, `[GuildFameLabel]`, `[GuildTowerMaxFloorLabel]`, `[GuildDescriptionLabel]`, `[CommonReloadButtonLabel]`).
- The language menu is generated from the supported list: Simplified Chinese / Traditional Chinese / English / Japanese / Korean.

#### Fixes

- **Switching the language updates the UI immediately**, with no reload: `t` gets a new identity whenever the language or the dictionary changes, so subscribers and `t`-based memo/effect dependencies recompute. Also fixed a fast switch being overwritten by a late response for the previous language.
- **Blank labels in some languages**: a number of master entries are empty strings (`zhCN` 430, `zhTW` 674, `koKR` 696, `jaJP` 82, thousands in the other languages), which rendered as blank text. The API now fills missing or empty entries with English, and `t()` no longer returns an empty string.
- **Localization endpoint performance**: no longer re-reads and deserializes 30k rows on every request. The cache is keyed on the master file's timestamp, so updated master data is picked up without a restart.

#### Other

- Added `scripts/locale-tools.mjs` (`pnpm locale:check` / `pnpm locale:missing`): coverage report, missing-key listing, pending-translation import/export, and cross-checks against the game master data.


## [2.2.1] - 2026-10-31

### 中文

- Web: 支持动态反向代理前缀。前端使用 `<base href>` + `document.baseURI` 推导 base path，资源、路由、API、SignalR 都会跟随 nginx 的 `/数字/` 前缀，不再需要重新构建。
- API: 运行时加载 `appsettings.user.json`。优先级为 `appsettings.json` < `appsettings.user.json` < 环境变量 < 命令行，升级覆盖 `appsettings.json` 不会丢失用户启动配置。
- CI: GitHub Release 自动附带 `CHANGELOG.md` 中对应版本的更新日志。

### English

- Web: support dynamic reverse-proxy prefixes. The frontend derives its base path from `<base href>` and `document.baseURI`, so assets, routes, API calls, and SignalR follow nginx `/port/` prefixes without rebuilding.
- API: load `appsettings.user.json` at runtime. Precedence is `appsettings.json` < `appsettings.user.json` < environment variables < command line, so upgrading no longer loses user-managed startup settings.
- CI: GitHub Releases now include the matching changelog section from `CHANGELOG.md`.

## [2.2.0] - 2026-10-31

Compared with v1.14.2.

### 中文

#### 重要变更

- **架构重构**：从 Blazor Server 重构为「独立 ASP.NET Core API + React Web UI」；Android 客户端从旧 MAUI 版本迁移到新的 API + Web UI 架构。
- **旧配置一次性导入**：新版本不再在运行时读取旧 `appsettings.user.json` 里的账号和任务配置。首次启动且数据库没有账号时，会自动检测并导入旧配置；也可以手动执行 `--import-legacy`。
- **设置改为按账号存储**：旧的全局 `GameConfig` 会复制到每个账号，`PlayersOption` 会通过登录解析的 PlayerId 映射到账号。
- **部分旧字段不再支持**：`DungeonBattleRelicSort`、`RecordBattleLog` / `BattleLogDir`、`ServerUrl`、`ShopDiscountPercent`、`CharacterFilter.BattleParameterType`、`FilterStrategy.PropertyMoreThanSelf` 等；导入时会列在“未导入”清单里。
- **Android 客户端重构**：从旧 MAUI 版本迁移为直接内置 API + Web UI 的新 Android 版本；功能与网页版一致，保留前台服务保活和通知栏停止。发布沿用同一包名/签名，通常可直接覆盖安装旧版 APK。
- **默认端口变化**：`dotnet run` 使用 `http://localhost:5127`；发布包启动脚本使用 `http://localhost:5290`；Docker 容器内监听 8080，仓库自带的 compose 映射到宿主机 5290。旧 `appsettings.user.json` 里的 Kestrel 配置不再生效，改端口请使用 `ASPNETCORE_URLS` 或 `appsettings.json` 的 `Kestrel`。
- **AutoLogin 保留旧语义**：旧配置里 `AutoLogin=false` 的账号，导入后仍需手动登录一次。

#### 新功能

- **全新 Web UI**：账号、仪表盘、角色、装备、道具、商店、召唤、战斗、PVP、无穷之塔、任务、战斗记录、公会、好友、幻影神殿、时空洞窟、祈愿之泉、队伍强度、Autopilot、自动化设置。
- **多账号**：支持 ClientKey / 引继密码添加账号、切换世界、按账号独立配置和任务。
- **自动化任务**：每日/每小时任务、Cron 配置、按动作开关；竞技场/传奇竞技场目标策略；时空洞窟、本地团队战、悬赏、商店、抽卡、公会、好友等自动化。
- **Autopilot**：抽卡 → 升星 → 组队 → 等级链接 → 升级/装备/强化 → 推图/爬塔；带成长记录、进度曲线、Tamamo 队伍强度和卡池建议。
- **后端能力**：REST API、SignalR 任务日志/本地团队战 Hub、Swagger（开发环境）、Master 二进制数据同步、图片资源缓存、战斗日志入库、文件日志。
- **Web 体验**：简中/繁中/日/韩/英多语言，深色模式。

#### 改进与修复

以下为 v1.14.2 之后的变化：

- 悬赏任务：Claim All 未解锁时改为逐个领取；祈愿之泉列表未加载时重抽不再无效。
- 本地团队战：没有可加入的房间时自动开房；单刷连输 3 次后停止。
- 每日/每小时任务读取角色回忆。
- Master 表默认返回空集合而不是 null，减少 KeyNotFound。
- Web：等待后端自动登录完成后再渲染；移动端头部更紧凑。
- Android：内容避开系统栏，状态栏跟随页面主题。
- 设置：前后端配置 key 统一，修复未类型化设置被写成 `{"ValueKind":...}` 的问题；新增旧 key 只读回退。

#### 升级说明

1. 备份旧 `appsettings.user.json`。
2. 用新版本启动；如果数据库没有账号，会自动检测同目录或旁边 `MementoMori.WebUI` 下的旧配置并导入。
3. 自动导入没触发时，手动执行：

   ```bash
   MementoMori.Api --import-legacy <path-to-appsettings.user.json> --dry-run
   ```

   确认无误后去掉 `--dry-run` 再执行一次。

4. 导入不会修改旧 JSON，结果写入 `mementomori.db`；`AutoLogin=false` 的账号需要手动登录一次。
5. 旧 `BattleLogs/` 里的 JSON 不会导入；`Master/` 缓存可以继续复用。
6. 数据库已有账号时默认不会重复导入，需要覆盖请加 `--force`。
7. Docker 用户把旧配置放到 `/data/appsettings.user.json` 即可被自动检测。

#### 已知限制

- 一个账号有多个角色时，只导入其中一个角色的玩家配置，其余会列在 warning 里。
- `PlayersOption` 的 PlayerId 与账号 UserId 没有直接映射，需要联网解析；离线时只导入账号和全局配置。
- `AutoLogin` 目前只能通过导入值或数据库修改，前端还没有开关。
- 旧 `BattleLogs`、`DungeonBattleRelicSort`、`ServerUrl` 等不在本次导入范围内。

### English

#### Breaking Changes

- **Architecture rewrite**: rebuilt from Blazor Server into a standalone ASP.NET Core API + React web UI. The Android client is migrated from the legacy MAUI app to the new API + web UI architecture.
- **One-time legacy config import**: the new version no longer reads accounts and job settings from the old `appsettings.user.json` at runtime. On first start, when the database has no accounts, it auto-detects and imports the legacy config. You can also run `--import-legacy` manually.
- **Per-account settings**: the legacy global `GameConfig` is copied to every account, and `PlayersOption` entries are mapped to accounts via PlayerIds resolved at login.
- **Some legacy fields are no longer supported**: `DungeonBattleRelicSort`, `RecordBattleLog` / `BattleLogDir`, `ServerUrl`, `ShopDiscountPercent`, `CharacterFilter.BattleParameterType`, `FilterStrategy.PropertyMoreThanSelf`, etc. These are listed in the "not imported" report.
- **Android client rebuilt**: migrated from the legacy MAUI app to a new Android app that embeds the API + web UI. It keeps the on-device server, foreground service keep-alive, and notification stop action. The release uses the same package name and signing key, so it can usually be installed over the old APK.
- **Default port changes**: `dotnet run` uses `http://localhost:5127`; the published start scripts use `http://localhost:5290`; the Docker container listens on 8080 and the bundled compose file maps it to 5290 on the host. Kestrel settings in the old `appsettings.user.json` no longer apply; use `ASPNETCORE_URLS` or `Kestrel` in `appsettings.json` to change the port.
- **AutoLogin keeps its legacy per-account meaning**: accounts with `AutoLogin=false` still require a manual login after import.

#### New Features

- **New web UI**: Accounts, Dashboard, Characters, Equipment, Items, Shop, Gacha, Battle, PvP, Infinite Tower, Missions, Battle Logs, Guild, Friends, Phantom Temple, Time Space Cave, Wishing Fountain, Team Tiers, Autopilot, and Automation settings.
- **Multi-account**: add accounts by ClientKey or transfer password, switch worlds, and keep settings and jobs per account.
- **Automation**: daily/hourly jobs, cron configuration, per-action toggles; Arena/Legend League target strategies; automation for Time Space Cave, Local Raid, Bounty Quest, Shop, Gacha, Guild, Friends, and more.
- **Autopilot**: gacha → rank up → team build → level link → level up/equipment/reinforcement → quest/tower climbing; includes a growth feed, progress chart, Tamamo team tiers, and banner advice.
- **Backend capabilities**: REST API, SignalR hubs for job logs and Local Raid, Swagger (development), Master data binary sync, asset cache, battle logs stored in SQLite, and file logging.
- **Web experience**: five languages (Simplified Chinese, Traditional Chinese, Japanese, Korean, English) and dark mode.

#### Improvements and Fixes

Changes since v1.14.2:

- Bounty Quest: claim rewards one by one when Claim All is locked; reroll no longer does nothing before the Wishing Fountain list is loaded.
- Local Raid: host a room when no room is available; stop solo runs after 3 losses.
- Daily/hourly jobs read character memories.
- Master tables return empty collections instead of null, reducing KeyNotFound errors.
- Web: wait for backend auto-login to finish before rendering; more compact mobile header.
- Android: content clears the system bars; status bar follows the page theme.
- Settings: unified frontend/backend keys; fixed untyped settings being stored as `{"ValueKind":...}`; added read-only fallbacks for legacy keys.

#### Upgrade Notes

1. Back up the old `appsettings.user.json`.
2. Start the new version. If the database has no accounts, it auto-detects the legacy config in the working directory or a sibling `MementoMori.WebUI` folder and imports it.
3. If auto-import does not trigger, run:

   ```bash
   MementoMori.Api --import-legacy <path-to-appsettings.user.json> --dry-run
   ```

   Review the report, then run it again without `--dry-run`.

4. Import does not modify the old JSON. Data is written to `mementomori.db`. Accounts with `AutoLogin=false` still need a manual login.
5. Old JSON files in `BattleLogs/` are not imported. The `Master/` cache can be reused.
6. If the database already has accounts, import is skipped unless `--force` is used.
7. Docker users can place the old config at `/data/appsettings.user.json` for auto-detection.

#### Known Limitations

- If an account has multiple characters, only one character's player config is imported; the others are listed in warnings.
- `PlayersOption` PlayerIds have no direct mapping to account UserIds and require online resolution. Offline imports only accounts and global settings.
- `AutoLogin` can currently only be set by import or directly in the database; there is no UI toggle yet.
- Old `BattleLogs`, `DungeonBattleRelicSort`, `ServerUrl`, etc. are not imported.
