# 《深空电玩》v0.2.0｜进度与交接

> 本页只保留**当前版本状态**、**未完成待办**与**最新实测证据**。
> 历史阶段记录已归档至 [HISTORY-031-074.md](archive/progress/HISTORY-031-074.md) 与 [PROGRESS-ARCHIVE.md](archive/progress/PROGRESS-ARCHIVE.md)；开发规范见 [AGENTS.md](../AGENTS.md) 与 [开发流程与编程规范](../共享开发/开发流程与经验.md)。

## 0. 版本快照

| | 版本 | DLL SHA-256 | 状态 |
| --- | --- | --- | --- |
| **最新开发版** | `build\latest`（45 源文件，0 Transpiler） | `081B7069042E68B48BCFE058549C788E26C034BCA4EDD9F847C35982D7782736` | 0 警告 0 错误；`appraisal`(142) + `texts`(28) 全绿 |
| **最新零能力发布包** | `build\release-pkg\DeepSpaceArcade`（172 文件，含 `preview.png`） | `80207C47C4DD4604B541AEDB1094357C7A15DE600202EBA80D4BCBC704335521` | `New-ReleasePackage.ps1 -Mod Arcade` 校验 `Refused: False`、`<Capabilities />`、封面 `1280×720`（747.9 KB） |
| **最新零能力公开版（已装机）** | `build\public`（`-PublicRelease`，已同步至游戏目录） | `80207C47C4DD4604B541AEDB1094357C7A15DE600202EBA80D4BCBC704335521` | 0 警告 0 错误；`ModScanner` 校验 `Refused: False`、空能力；Slot 1 双模组共存实测通过 |

宿主 `Assembly-CSharp.dll`：`725CB999D019DFF1FF31BED353C7F9BB8D81A7605A15DE1F80F5A3A6CF7B1D05`

### 本轮改动（2026-11-27，跨模组兼容加固，尚未真机复验）

工坊蒸馏（55 个模组）后按证据做的两处改动，**只影响补丁顺序与立绘兜底，不改任何玩法逻辑**：

| 项 | 改动 | 新 SHA-256 |
| --- | --- | --- |
| 开发版 `build\latest` | 6 个 Patch 类加 `[HarmonyPriority(Priority.High)]` + `[HarmonyBefore("mod.freya_cornell")]`；`SprightDict.GetSprite` 增加 `HarmonyAfter("Lune.ProbablyExtendFramework")` 与一个 `Priority.Low` 的兜底 Postfix；`GameItem.GetDisplayName` 加 `Priority.Low` | `F1B65AB3245D63749365D301104170C77001DD852FDAB1AFD56DC5D673BFA09A` |
| 零能力公开版 `build\public` | 同上（`ModScanner` 复核 `Refused: False`、空能力） | `EE99CD98351C600AE48DE7AB3FF869349937BA5087EAACCE8D1A172488988BEB` |

改动依据与踩坑见 `共享开发\模组制作经验库\07-踩坑台账.md`；立绘规格与三级形态见 `08-立绘接入与PortraitStudio.md` §7。
**未做真机复验**（本轮只跑了编译 + 零能力扫描 + `appraisal` 142 / `texts` 28 离线测试全绿）。

## 1. 功能状态总表

图例：✅ 完成 ｜ 🔶 部分真机 / 留人验 ｜ ⬜ 没做 ｜ — 不适用

| # | 功能 | 代码 | 编译 | 装机 | 离线测试 | 真机验证 | 结论 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | 品类、展柜与买家逻辑 | ✅ | ✅ | ✅ | ✅ | ✅ 专类显示名`[游戏]`/`[硬件]`、展柜摆货识别 `ARC_GAME_GOODS`(220)/`ARC_HARDWARE_GOODS`(420) 与派客(`arc_gamer`/`arc_ul_game_collector`/`arc_hardware_nerd`)已验 | 已通过 |
| 1b | 来客体系与台词（11 位 / 四档眼力 / 禁收） | ✅ | ✅ | ✅ | ✅ texts | ✅ 注册 16 个 `arc_*`、造客、入场摇铃、禁收（收藏家拒盗版/翻新、游客照收）、四档眼力、当场对峙（曝光翻转+声望-4+台词）与气泡截图已看 | 已通过 |
| 1c | 顾客立绘（8 张 `1470×1070`） | ✅ | ✅ | ✅ | ✅ texts | ✅ 8/8 注册（ppu=694.8, world=2.116×1.54），无绿边、真机截图居中贴合台面无遮挡 | 已通过 |
| 2 | 货源资格与发行门槛 | ✅ | ✅ | ✅ | ✅ | ✅ 第 13 天 `thatgame` 未提前解锁，第 14 天准时触发 `arc_news_thatgame_release` | 已通过 |
| 3 | 逐件实交与刻录（含动画） | ✅ | ✅ | ✅ | ✅ | ✅ 刻录机 8 列雪碧图（`384×48`）装电池即播、拔电池即停、不污染 `spritePath`；跨夜第 13→14 天出盘 `gd_p_brokenring`，新开机器进 `STATE_WORKING` 24/40 锁盘（🔶 7699 电话点选待人走一遍） | 基本通过 |
| 4 | 报纸／周选／PGA／低迷（含配图） | ✅ | ✅ | ✅ | ✅ | ✅ 5 张事件复古版画配图 + 九宫格相框，与 Better Newspapers 共存排版不遮挡实机截图通过；第 13→14 天新闻/换周（`+30%`→`+45%`）已验 | 已通过 |
| 5 | 付费情报 | ✅ | ✅ | ✅ | ✅ | 🔶 `HasAvailableInformation=True` + `CreateShadyCustomer` 挂接 `arc_pga_awards` day=28 已验；完整付钱揭晓对话待点 | 真机部分通过 |
| 6 | 概率维修 | ✅ | ✅ | ✅ | ✅ | ✅ 拿错件被拒、无故障不扣材料（25→25）、故障失败扣 1 件加试次（+5%）、100% 清除 `ARC_BURN_FAULT` 已验 | 已通过 |
| 7 | 盗版查获／罚没／保释 | ✅ | ✅ | ✅ | ✅ | 🔶 `cartelSec` 在场触发 `StartInspection`：两张盗版盘真被没收销毁、台账 `total=2 fine=460` 已验；裁决/1500 保释弹窗分支待人点 | 真机部分通过 |
| 8 | 标签打印（伪造／修正／自检） | ✅ | ✅ | ✅ | ✅ | ✅ 打印机面板截图确认「版权标识」行与下拉框对齐、自检面板 5 项复选与对质按钮正常、`GetPublicDisplay` 不泄密 | 已通过 |
| 9 | 物品贴图与占格采样 | ✅ | ✅ | ✅ | ✅ | ✅ 图标尺寸/占格全对 | 已通过 |
| 10 | 鉴定助手兼容浮窗 | ✅ | ✅ | ✅ | ✅ | ✅ 放大镜截图确认浮窗位置/字号/层级清晰，与原生放大镜、自检面板无遮挡 | 已通过 |
| 11 | 客户识破假货台词 | ✅ | ✅ | ✅ | ✅ appraisal | ✅ 「这盘是假货！」/「这是翻新件！」实测 | 已通过 |
| 12 | 收纳盒规格（6×6） | ✅ | ✅ | ✅ | — | ✅ 像素尺寸与原版 `backpack_small` 一致（112×133），只收光盘拒收硬件 | 已通过 |
| 13 | 翻新整备 | ✅ | ✅ | ✅ | ✅ appraisal | ✅ `arc_refurb_kit` 将翻新显卡转为全新；`arc_disc_polish` 抛光盗版盘后仍保持 `counterfeitStamp`；拒绝全新硬件与空白盘 | 已通过 |
| 14 | 银狼周货／对话／立绘 | ✅ | ✅ | ✅ | ✅ texts | ✅ 公开版零能力下 4/4 重建注册（ppu=706.49）、进档自动挂接表情差分 `arc_silverwolf_intro` | 已通过 |
| 15 | 正式发布门禁 | 🔶 | ✅ | — | — | ✅ 零能力编译与 `ModScanner` 全通过；工坊物品 `3846263529` 已公开上线 | 已发布 |
| 16 | 护肝修改器图标问号 | — | — | — | — | — | **已判「不管」**，对方只查 `Resources` |

## 2. 当前待办

1. **交互流程人工过一遍**（非代码缺口，走完即可收口发布，详见 [docs/真机验收清单.md](docs/真机验收清单.md)）：
   - 7699 加密电话订货 → 次日交货（叠堆/满格手感）；
   - 暗市情报贩子付 50 信用点对话；
   - 盗版累计 40 张后的律师函与裁决保释（1500 保释 vs 拒付逮捕）交互选项。
2. **正式出货发布**：
   - 已通过 `.\工具库\build\New-ReleasePackage.ps1 -Mod Arcade` 生成零能力工坊上传目录 `build\release-pkg\DeepSpaceArcade`（含自闭合 `<Capabilities />`、`preview.png`、DLL、`Textures\`、`Books\`）及 [工坊介绍](docs/workshop-desc.txt) / [更新说明](docs/workshop-note.txt)。
   - **已发布到 Steam 创意工坊**（见 §5 发布记录）；后续更新走 `.\工具库\build\Publish-Workshop.ps1 -Mod Arcade -Id 3846263529 -Note "..."`。

## 3. 常用命令与工具位置

```powershell
.\工具库\regression\Run-Regression.ps1                         # 离线真测试（appraisal 142 + texts 28 = 170 断言）
.\工具库\build\Build-Mod.ps1 -Mod Arcade                       # 编译开发版（build\latest）
.\工具库\build\Build-Mod.ps1 -Mod Arcade -PublicRelease -Scan  # 编译零能力公开版并跑 ModScanner 校验
.\工具库\build\Build-Mod.ps1 -Mod Arcade -PublicRelease -Install # 编译并同步安装（DLL/Textures/Books/manifest）
.\工具库\build\New-ReleasePackage.ps1 -Mod All                 # 一键组装双模组零能力工坊发布包
.\工具库\build\Publish-Workshop.ps1 -Mod Arcade                # 重新打包并创建新工坊物品
.\工具库\build\Publish-Workshop.ps1 -Mod Arcade -Id 3846263529 -Note "v0.2.1 ..."  # 更新已发布物品
.\工具库\build\Publish-Workshop.ps1 -Mod Arcade -VerifyOnly -Id 3846263529         # 查服务端详情
```

- 长期工具：[工具库\README.md](../工具库/README.md) ｜ 经验库：[共享开发\模组制作经验库\README.md](../共享开发/模组制作经验库/README.md) ｜ 临时缓存：`缓存文件夹\`（`save-backup-20261126-0640` 禁止删除）。
- 唯一存档底线：绝不进入或写入 **Slot 0** 主档；真机测试仅在 **Slot 1** 进行，完事恢复 `slot_index.py restore`。

## 4. 近期里程碑

| 阶段 | 摘要 |
| --- | --- |
| 081 | **修开局特性图标爆炸 / 银狼 7699 免费刷货 / 8 张散客立绘模糊（v0.2.2，已真机验证并发布工坊）**：①`ArcPerks.cs` 原先裸写 `iconKey = "arc_burner"` / `"arc_manual"`，`CustomUIManager.GetSprite` 不查模组私有贴图表，落空后退回大尺寸 `perkIcons["default"]` 被 `FitPixelArt` 撑爆覆盖半个特性格；改写为 `deepspace_arcade:arc_burner` / `deepspace_arcade:arc_manual` 并补齐 `source`，新游戏特性界面真机截图确认 36 格全部正常。②`ArcDelivery.DeliverPendingPack()` 原本按 `owned=true` + `EmporiumTryAdd` 直接白塞进玩家背包（下单也未扣钱），改为 `owned=false` + `TryAddDirectSellingItemToTable(item, false)` 摆上柜台货到付款，并清掉待单避免柜台杂物卡死 7699。③`ArcNpcPortraits.cs` 8 张散客立绘原先直接用冷启动带 11 级 mipmap 的 `mod.Textures` + `Bilinear` 导致发糊，改为复用 `ArcAssets.EnsureCrispPortraitTexture`（零能力纯内存 `mip 0` 重建 + `Point`），Slot 1 真机召唤 `arc_gamer` 截图确认锐利清晰。④针对玩家反馈的「Ctrl+左键拿取银狼物品消失」，在 Slot 1 真机召唤 `arc_silverwolf_intro` 并逐件真实 `Ctrl+左键` 拿取全部 5 件开荒礼包（两本手册、正版盘、盗版盘、整备套件），5/5 完整落进大背包未复现；源码全量核查 56 个补丁无任何干预快速转移的逻辑。回归 170/170 全绿，`New-ReleasePackage.ps1 -Mod Arcade` v0.2.2（172 文件，零能力 `Refused: False`）已公开上线工坊 `3846263529`。 |
| 080 | **修来客台词时序 / 银狼供货落点 / 电话订货状态（v0.2.1）**：①`ArcClients` 里 11 位散客全都把 `ArcClientLines.Leave()`（收场语）挂在 `mainDialogue` 链末，客户一开口就把"开场白 + 那我下次再来"连着说完，卖家更是在 `Leave` 节点的 `endAction` 里才摆货；同时 `AddBasicDialog()` 塞进来的原版路人 `acceptDealDialogue`/`allDoneDialogue` 一直没换，成交时冒原版通用台词。现在收场语挪到 `allDoneDialogue`、成交语换成 `ArcClientLines.Deal()`（必须在 `CompleteClientCreation()` 之前装）、卖家上货挪到开场白 `endAction`，并新增 `ArcHost.LingerSeconds = 2.4f` 拉长收场留白，银狼同步套用。②银狼供货的 `Give()` 原来走 `GraphUtils.EmporiumTryAdd`（通用溢流链，柜台满就退到背包），玩家在柜台上只看到一台刻录机、其余全进背包且没法谈判购买；改为 `TryAddDirectSellingItemToTable` 上柜台待售，`owned=true` 的赠送仍走原路。品种上刻录机与空白盘芯片不再二选一，镜像芯片一个都挑不出来时用空白芯片兜底，件数按原版退休系列卖家（`retired_gunsmith`/`retired_rancher`/`retired_junker` 一次摆 8~16 件）的档位补到 11~16 件。③电话：`sw_pack_pending`（待单）是独立于 `UseService()` 冷却的第二套状态，冷却走完但货没到手时电话簿显示「就绪」、点订购才被拒；现在 `CreatePhoneDialog` 把待单纳入冷却分支、当天配不齐的包裹选项置灰并标「（今日缺货）」、`ContactElement.OnInit` 的 Postfix 把该号码状态覆写成「配送中」。回归 `appraisal` 142/142 + `texts` 28/28（台词锚点按新增两条状态文案 40→42）全绿，公开版零能力。 |
| 079 | **正式发布到 Steam 创意工坊**：去掉两张封面上的卖点胶囊条（改用邻接铆钉板/墙面纹理修补，残留高饱和像素扫描归零）后重新打包；新增 `工具库\build\WorkshopUploader`（Steamworks.NET 驱动 `SteamUGC` 的 CreateItem / StartItemUpdate / SubmitItemUpdate，支持 `--dry-run` / `--verify`）与 `Publish-Workshop.ps1` 一键发布脚本；《深空电玩》发布为工坊物品 `3846263529`（公开，v0.2.0，`fileSize=5911154` 与本地包一致、`banned=False`、封面与 633 字描述已上传）。 |
| 078 | **工坊封面制作与双模组零能力封装验收**：制作《深空电玩》1280×720（747.9 KB）赛博像素工作台 + 银狼 + 11 件核心道具封面 `preview.png`，撰写 UTF-8 无 BOM 工坊简介 [workshop-desc.txt](docs/workshop-desc.txt) 与更新说明 [workshop-note.txt](docs/workshop-note.txt)；升级统一封装脚本 `New-ReleasePackage.ps1`（与 `Test-ArcadeLoaderScan.ps1` / `ArcadeLoaderScanProbe.cs`），打包出 `build\release-pkg\DeepSpaceArcade`（172 文件，`<Capabilities />`）并通过 `ModScanner` 零能力扫描、扩展名白名单与 `Run-Regression.ps1` 全绿校验。 |
| 077 | **蒸馏 Better Newspapers 并实装 5 张《深空电玩》报纸事件配图**：反编译 `NewspaperIllustrations.dll`（工坊 `3839534065`）提炼其 9 色泛黄油墨色板（`#383631`~`#F6F2CF`）+ 2×2 拜耳半色调网点 + 40×40 九宫格磨损相框；生成并转换 5 张 512×512 配图（`arc_news_weekly` / `arc_news_pga` / `arc_news_glut` / `arc_news_leak` / `arc_news_release`）及 `arc_news_frame.png`；新增零能力 `ArcNewspaperArt.cs`（`[HarmonyAfter("mod.local.newspaper.illustrations")]` + `layout1..4Elements` 遍历 + 避让页脚与「柜台笑谈」等栏目），Slot 1 真机开启 Better Newspapers 实测截图零遮挡通过；沉淀 `newsprint-tone.py`、`gen_fz_art.py`、`NewspaperArtHelper.cs`、经验库 16 号及 `probably-stolen-moddev` 技能。 |
| 076 | **清理历史归档并完成 Slot 1 全链路真机实测与截图核验**：将 §6–§17 及 `031–073` 历史流水归档至 [HISTORY-031-074.md](archive/progress/HISTORY-031-074.md)，删除已作废的买家半身像/盗版痕迹两项过期代办；修复真机发现的 `ArcShowcase.TryTrimTypeTotalValue` 专类计价归零缺陷（`gameVal=220`/`hwVal=420` 恢复正常）；Slot 1 真机逐项实测并截图验收通过：放大镜兼容浮窗与自检面板、标签打印机行名与下拉框、NPC 立绘（`dnpc_buyer_03`）与对峙弹窗、翻新整备、概率维修、展柜派客、盗版查扣台账、`cartelSec` 没收、第 13→14 天跨夜刻录出盘与正式发售新闻。 |
| 075 | **对齐 Vanilla Machine Animations 重构刻录机动画与修复市场补丁**：反编译蒸馏 `Vanilla Machine Animations`（`3839773708`），将散图合并为 8 列雪碧图 `arc_burner_running__frames.png`（384×48），重构 `ArcBurnerAnim` 走 `ValidateSelectLocked` + 零存档污染 `Image.sprite` 替换 + `MachineHelper.CanPower` 实时供电判定（彻底修好放电池不生效/拔电池不停）；查证同款机器估价差异源自原版子物品价值累加（780 基础 + 电池/芯片/盘）；修复 `ArcMarketEventFeaturePatch` 目标方法错误；沉淀 `pack-spritesheet.py`、`SpriteSheetMachineAnim.cs`、经验库 15 号及 `probably-stolen-moddev` 技能。 |
| 074 | **建立本地 Git 仓库与规范重构瘦身**：清理 80+ 历史临时构建/冗余拆分与假断言；重写 `AGENTS.md` 与编程规范；8 大模块去重瘦身、手写 IL Transpiler 53→0。 |

## 5. 工坊发布记录

| 序号 | 日期 | 版本 | 物品 ID | 可见性 | 服务端校验 |
| --- | --- | --- | --- | --- | --- |
| r1 | 2026-11-26 | 0.2.0 | [`3846263529`](https://steamcommunity.com/sharedfiles/filedetails/?id=3846263529) | 公开 | `fileSize=5911154`（与本地包 5.6 MB 一致）、`banned=False`、封面已上传、描述 633 字 |
| r2 | 2026-11-27 | 0.2.1 | [`3846263529`](https://steamcommunity.com/sharedfiles/filedetails/?id=3846263529) | 公开 | `fileSize=5911666`、`banned=False`；更新说明改成公告口吻后单独重传过一次 note（不动内容与描述） |
| r3 | 2026-11-27 | 0.2.2 | [`3846263529`](https://steamcommunity.com/sharedfiles/filedetails/?id=3846263529) | 公开 | `fileSize=5912178`、`desc length=318`、`banned=False`；修开局特性图标、7699 订货改货到付款、8 张散客立绘清 Mipmap 锐利化（跳过简介改写） |

- 上传账号：凉宫千夏（`76561198227891812`），经本机已登录 Steam 会话调用 `SteamUGC`，未使用任何密码或 API key。
- 未完成的服务端下载比对：`DownloadItem` 会改写玩家订阅状态，需单独授权，故未执行；目前以 `fileSize` + 本地 `package-sha256.txt` 为准。
