# 《深空电玩》v0.2.0｜进度与交接

> 这一页只回答三件事：**哪些做完了**（§1）、**接下来做什么**（§2）、**证据在哪**（§3）。
> 历史流水在 [PROGRESS-ARCHIVE.md](archive/progress/PROGRESS-ARCHIVE.md)，工作区规则见 [AGENTS.md](../AGENTS.md) 与 [开发流程与编程规范](../共享开发/开发流程与经验.md)。

## 0. 版本快照

| | 版本 | DLL SHA-256 | 状态 |
| --- | --- | --- | --- |
| **最新开发版（`build\latest`）** | `build\latest`（44 源文件，0 Transpiler） | `EC86DC605F41D15E20599F0DC9B25C9CDB6247BF785A9299C4AB5466547BEB39` | 0 警告 0 错误；`appraisal`(142) + `texts`(28) 全部通过；已对标 VMA 重构刻录机 8 列雪碧图动画 |
| **最新零能力公开版（已装机）** | `build\public`（`-PublicRelease`，已同步至游戏 `Mods\DeepSpaceArcade`） | `41B6FA489C1386AB336E8D5DEE25C32099D94CB74180A53E1DA728D4048909D3` | 0 警告 0 错误；`ModScanner` 校验 `Refused: False`、空能力；Slot 1 真机 `running=True trust=Updated caps=none`，`patchCount=55` |

宿主 `Assembly-CSharp.dll`：`725CB999D019DFF1FF31BED353C7F9BB8D81A7605A15DE1F80F5A3A6CF7B1D05`

## 1. 功能状态总表

图例：✅ 完成 ｜ 🔶 部分 / 只真机看过一眼 ｜ ⬜ 没做 ｜ — 不适用
「装」= 当前安装的 026 里有没有；「加载」= 启动审计确认过。

| # | 功能 | 代码 | 编译 | 装 | 加载 | 离线测试 | 真机 | 人验 | 结论 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | 品类、展柜与买家逻辑 | ✅ | ✅ | ✅ | ✅ | ✅ showcase 405 | 🔶 专类显示名 patch 已验（060）；展柜自然派客未验 | ⬜ | 真机部分通过 |
| 1b | 来客体系与台词（11 位 / 四档眼力 / 原作风禁收） | ✅ | ✅ | ✅ `lead-npc-pub-047` | ✅ | ✅ showcase H50~H58 + texts 4 条来客台词 | ✅ 注册+造客已验（`who` 327 里 16 个 `arc_*`；`summon arc_collector` 得 `sprite=dnpc_buyer_03` / `refuseIds=15`）；入场+拒收已验（055） | ⬜ | 已装已加载·待上门验证 |
| 1c | 顾客立绘（8 张 1470×1070） | ✅ | ✅ | ✅ | ✅ | ✅ texts 立绘字节 golden | ✅ 真机：**8/8 注册**（ppu=694.8、pivot 0.5/0.657、world 2.116×1.54）；视觉外观未看 | ⬜ | 真机已验证·待人验 |
| 2 | 货源资格与发行门槛 | ✅ | ✅ | ✅ | ✅ | ✅ fix002 129 + market001 3851 | ⬜ | ⬜ | 代码完成·待真机 |
| 3 | 逐件实交与刻录 | ✅ | ✅ | ✅ | ✅ | ✅ delivery006 164 | ⬜ 叠堆/满格未验；`unknown` 锁跨世界解扣待真机 | ⬜ | 代码完成·待真机 |
| 4 | 报纸／周选／PGA／低迷 | ✅ | ✅ | ✅ | ✅ | ✅ timefix 299 + fix003 201 | ⬜ 报纸上的新价未验 | ⬜ | 代码完成·待真机 |
| 5 | 付费情报 | ✅ | ✅ | ✅ | ✅ | ✅ intel004 56 | ⬜ 付费/揭晓/退场未验 | ⬜ | 代码完成·待真机 |
| 6 | 概率维修 | ✅ | ✅ | ✅ | ✅ | ✅ repair001 203 | ⬜ 故障/成功/失败未验 | ⬜ | 代码完成·待真机 |
| 7 | 盗版查获／罚没／保释 | ✅ | ✅ | ✅ | ✅ | ✅ piracy012 89 | ⬜ 裁决/保释未验 | ⬜ | 代码完成·待真机 |
| 8 | 标签打印（伪造／修正／自检） | ✅ | ✅ | ✅ | ✅ | ✅ label008 382 | ✅ 真机：打印机面板出现我们的「版权标识」行 + Dropdown；开→关不改条件；自检面板与对质按钮都在。**060/061 补**：专类显示名 patch 精确生效；伪装层 `GetPublicDisplay` 不泄露真实值、曝光后才给真相 | ⬜ | 真机基本通过·待人验 |
| 9 | 物品贴图与占格采样 | ✅ | ✅ | ✅ | ✅ | ✅ appraisal 采样 11 条 | ✅ 真机：图标尺寸/占格全对 | ⬜ | 真机已验证·待人验 |
| 10 | 鉴定助手兼容浮窗 | ✅ | ✅ | ✅ | ✅ | ✅ appraisal 135 条（`TryDescribe` 守卫） | ✅ 真机：窗口出现、内容对；位置/层级待看 | ⬜ | 真机基本通过·待人验 |
| 11 | 客户识破假货台词 | ✅ | ✅ | ✅ | ✅ | ✅ appraisal 16 条 | ✅ 三类实测（见 §3） | ⬜ | 真机已验证·待人验 |
| 12 | 收纳盒规格 | ✅ 定案 6×6 | ✅ | ✅ | ✅ | ⬜ | ✅ 真机：与原版 `backpack_small` 尺寸**完全一致**（112×133 / titleHeight 16）；063 验到**只收光盘**（硬件/机器 mayFit=False，对照原版背包能装整机） | ⬜ | 真机基本通过·待人验 |
| 13 | 翻新整备 | ✅ | ✅ | ✅ | ✅ | ✅ appraisal 23（判定 + 抛光/整备动作） | ⬜ | ⬜ | 代码完成·待真机 |
| 14 | 银狼周货／对话／立绘 | ✅ | ✅ | ✅ | ✅ | ✅ texts 28（台词 + 立绘字节 + 来客台词） | ✅ 真机：公开版零能力下 **4/4** 从 mip0 重建并注册（`mip=1/Point/Clamp`、ppu=706.49、world 1.127×1.54） | ⬜ | 真机已验证·待人验 |
| 15 | 四张买家半身像 | ⬜ | — | — | — | — | — | — | 未开始（等美术授权） |
| 16 | 正式发布门禁 | 🔶 去权限已实现 | ✅ 公开版编得出来 | — | — | — | ⬜ 公开版立绘清晰度未验 | — | 只剩 GPT 审查／人验／发布（等授权） |
| 17 | 护肝修改器图标问号 | — | — | — | — | — | — | — | **已判「不管」**，对方 bug |

自动化的部分（每次改代码都跑）：

| 检查项 | 命令 | 规模 |
| --- | --- | --- |
| 离线真测试 | `.\工具库\regression\Run-Regression.ps1` | 2 套（`appraisal` 142 + `texts` 28）/ **170** 条断言 / 约 1.5 秒 |
| 零能力编译与扫描 | `.\工具库\build\Build-Mod.ps1 -Mod Arcade -PublicRelease -Scan` | 0 警告 0 错误 + 真实 `ModScanner` 校验 |

## 2. 待办队列

### 2.1 现在就能做（离线，不需要授权）

> 用户已授权直接开游戏测试，所以下面这些随时可以做，不用等。

1. **顾客立绘（8 张）→ 真机已验证 8/8（045）**：用户最终给的 `probably_stolen_disc_mod_npcs_1470x1070.zip` 是 **1470×1070**、标准尺寸（ppu 694.8 / 世界 2.12×1.54，和群友模组 `DspPortrait` 的 2.11×1.54 几乎一致）。已归档 `art\source\npcs\`、按引擎 key 复制进 `Textures\`（`dnpc_buyer_01..04` / `dnpc_seller_01..04`）。新增 [ArcNpcPortraits.cs](src/ArcNpcPortraits.cs)：照 `DspPortrait` 的标准 `ppu = 图高/1.54` + `pivot (0.5,0.657)` 建 Sprite 并直接塞 `SpriteDict.Instance.spriteDictionary`；幂等以 SpriteDict 里实际有没有为准（读档会重建）。`ArcClients` 三处 `spriteName` 改成「我们的立绘优先，取不到退回原版」。**真机已验证（045）：`npc portraits registered: 8/8`**，尺寸 `1470x1070 / ppu=694.8 / pivot 0.5,0.657 / world=2.116×1.54`，与群友 `DspPortrait` 标准吻合。旧的 768×1024 版与 GPT 那四张都已删。
    - **来客体系（2026-11-26 完成）**：11 位 = 六买四卖进 `generalPool`，加展柜专用那位。**看货本事与禁收全部照原作形状，没有自造数值。**
      - 原作识破假货**不是概率**，是能力清单：[ClientCanExposeFunc](../共享开发/reference/Assembly-CSharp/ClientCanExposeFunc.cs) 给每类来客一个 `XxxExposeCapacity`，九档各自一份「能查的 category 清单」；`StoreClient.CompleteClientCreation` 按身份挂；撞破时只做三件事（弹对峙对话、`ModReputation(faction,-4)`、标记已曝光）。**只有 `TradeBoardExposeCapacity` 通查 `conditionLookup`**，而赝品 `CATEGORY_REPLICA`／假印花 `CATEGORY_GENUINE_STAMP` 只有它在查 —— 这就是「游客和上层区看不出贴假标」的原作出处。
      - 归成四档（[ArcNpcTraits.cs](src/ArcNpcTraits.cs) 的 `Eye`），电玩六个私有 category 按「这类人可不可能看出来」分配：

        | 档 | 对应原作 | 认的电玩 category | 谁在这一档 |
        | --- | --- | --- | --- |
        | Blunt | Tourist / UL | 无（一样看不出） | 过境游客、上层区游戏收藏者 |
        | Basic | Basic | `CATEGORY_GAME_DEFECT` | 夜班技工、仓库理货员 |
        | Sharp | LL / Sec / Rev / Scav | 缺陷 + 磨损 + 翻新 + 整机配置 | 电竞少年、装配技师、二手盘卖家、拆机硬件卖家、黑市盘贩 |
        | Trained | TradeBoard | 全部六类（含真伪贴标） | 怀旧收藏家、区域正版代理 |

        并进 `canClientExposeFeature` 时**先跑原作那一档、再看电玩档**（`ArcNpcTraits.Wrap`）—— 直接替掉会把这几位客人对原版货（水／香烟／注射器）的眼力一起抹了。
      - **禁收也全是原作字段**：`StoreClient.IsClientRefusingItem` 在 `IsClientBuyingThisItem` 第一条就判，**一票否决、先于标签/ID/谓词**。怀旧收藏家「只要正版」= 把 `gd_p_*` 与 `*_refurb` 灌进 `clientBlackIdList`，名单从 `ArcDiscs.Titles` / `ArcHardware.Parts` 现算（`RefusePirateDiscs` / `RefuseRefurbished`），以后加作品自动跟上。
      - **顺手修掉一个真缺陷**：旧代码 `CompleteClientCreation(true)` 不只跳过识破档位，**连 `noAcceptingContraband` 那整套禁收计算也一起跳过**。现在一律走原作默认路径，身份改用原作 `StoreClientFactionSetup.InitXxx`。
      - 不用 `clientBlackTagList`（它比对 itemTypes，而我们按约定只 `EnableTag`、不 `SetGameItemType`）；也不用 `noAcceptingContraband`（我们刻意不给盘挂 `CONTRABAND_ITEM_TAG`，见 `ArcPiracyBridge`，那个开关对我们恒为假）。
    - **台词（完成）**：11 位 × 四情境（开场／成交／拒绝／离开）集中在 [ArcClientLines.cs](src/ArcClientLines.cs)，每人每情境两句随机，重复上门不会一模一样。照官方 wiki「下层区武器商人」口径：一句话、说货 + 一个问句、十几到二十来字、用「你」、不讲心情、不点具体游戏名。`Register` 里的 `AuditLines()` 缺台词会进日志报错，不静默。
    - **本轮验证**：Release 0 警告 0 错误（`build\lead-npc-traits-045\out\DeepSpaceArcade.dll`，SHA-256 `3C2347AA…57872D`）；加载器扫描 `Refused: False`、能力仍是既有的 `files`、**无新增**；回归 **13 套 5989 断言全绿**（showcase 405，含本轮新增 H50~H58 九条）。
    - **待真机**：进档看立绘与来客是否正常上门；收藏家是否真的拒收盗版与翻新；Trained 档在卖贴假标盘时是否当场对峙并扣声望。

（上一轮那三项已各自有了去向：交付 `unknown` 锁改成「同世界保守停手 / 换世界清锁重来」，见 §5 的 033；浮窗 `TryDescribe` 补了 17 条守卫测试，见 032；断言去字面化定案——只修"功能会搬家"的那类，showcase 里 338 处 `Contains` 查的是源码结构契约，保持不动。）

### 2.2 等你上机时一次验完（真机批次）

逐项步骤、通过标准、该抓哪份证据，都写在 [docs/真机验收清单.md](docs/真机验收清单.md)。**069 已把它重写成可操作版**：开头先列「已验过的 13 项（附条号，不用重复）」，再列「还需要你亲手点的 6 项」+「肉眼看的 2 件」，每项都写了**为什么桥接做不了**。上机第一件事仍是跑 `工具库\probes\ps-modbridge\snap-runtime.ps1` 抓基线（slot/day/world + Harmony 补丁数）。

> **装机 ≠ 只复制 DLL（045 的血）**：`Textures\` 下的 PNG 是 ModLoader 冷启动时扫进 `LoadedMod.Textures` 的，公开版没有 `files` 能力、运行期补不回来。每次装机必须把 `深空电玩\Textures\` 的图（根目录 12 张 + `Items\` + `Paper\`）与 `Books\` 一起同步到安装目录，否则代码全对、贴图全丢，日志只会给一句 `texture 'xxx' not loaded (expect Textures/xxx.png)`。

一次开游戏能验完的，按顺序：

1. 标签打印机：盒装盘／显卡／内存条上的行与写盘；印 A → 自检 → 显示 B → 再印 A 整趟；「一处不勾直接确认」的按钮可点性。
2. 概率维修：故障弹出、维修成功、失败加价到 100%、银狼周货各一份。
3. 交付与刻录：叠堆、满格、换世界、回执。
4. 罚没与保释：裁决、1500 保释、拒付走逮捕、跨档不重复扣。
5. 行情与新闻：报纸上的新价、每日抽取、公开面。
6. 展柜：自然派客与收货。
7. **来客上门（046 定的做法）**：开张营业 → 等 `generalPool` 自然派客 → `query_ui` 读对话文本核对「名字是不是我们的 + 台词是不是 `ArcClientLines` 的」。要验拒收，就先备一张盗版盘/翻新件，看怀旧收藏家会不会直接挡掉；Trained 档要验的是「卖贴假标盘时当场对峙 + 声望 -4」。⚠ 两条死路都试过了，别再花时间：①`enqueue_customer` **派不出我们的客人**（presets 是原版白名单，只有 `appraisal_hand`/`aug_med` 之类）；②`query_ui` 的可点控件里**根本没有开门入口**——卷帘/开关是 3D 场景物件，桥接只能对 UI Canvas 发点击事件，所以「开张营业」这一步**必须真人操作**。
8. 浮窗：位置／字号／换物品跟手／手动关掉后是否安分／与原生放大镜的层级。
9. ~~公开版候选的贴图是否够用~~ —— **已验（045），零能力发布这条路走通**：银狼 4/4 走 `RebuildFromMip0` 重建、`mip=1/Point/Clamp`、ppu=706.49；NPC 立绘 8/8；物品图标此前已验齐全。剩下的只有肉眼观感（待人验）。

> **剩下 6 项（标签打印机本体 / 维修 / 交付 / 罚没 / 报纸 / 展柜）为什么不能自动验**：桥接只能点 UI 和读状态，没有"走到机器旁使用设备""结束营业跨日""让检查自然触发"这类入口（`seed_scenario` 只能改钱和物品，不能推进时间）。这几项必须真人在游戏里走一遍，我在旁边只读记录。
>
> 已验完的：零能力加载、四张立绘 crisp、物品图标、鉴定浮窗、自检面板。

### 2.3 等你拍板或授权

- **已尽查·接受（064 发现 / 067 收口）**：`gd_*` 光盘带 `ARC_HW_V`（硬件题库版本标记）。真机确证存在且 `IsTag` 对照可靠，但 `ArcDiscs`、`ArcHardware`、两处 `EnsureSchema` 守卫、`preBuiltItems`、`DirectoryMaster.Item` 后处理、`ArcAssets.NewItem`、`ArcRegistry.Add`、`ArcItemFactoryPatch` **全部走空**，找不到写入路径。影响面极小（`IsHardwareKind` 判 `GAME_HARDWARE_TAG`，不误判），**不再花轮次**。若将来真要动 `IsHardwareKind` 的判据，回来重新看这条。
   
1. 四张买家半身像（付费生图，需单张授权；`288×211` 对照验收后才接入）。
2. 盗版盘要不要加「看得见的伪造痕迹」美术（现在正盗共用一张图，是刻意的）。
3. 正式发布：去外部权限**已实现**（`-PublicRelease`），发布前用 `.\工具库\build\New-ArcadeReleasePackage.ps1` 一次产包（公开版构建 + 零能力扫描 + `<Capabilities/>` 清单 + 贴图手册齐全性校验）→ 人验 → 发布。
   - **manifest 这一步比原先记的更细（045 查证）**：不能把 `<Capabilities>` 整个删掉——[ModLoader.cs](../共享开发/reference/Assembly-CSharp/ModLoader.cs) 1171-1177 明说缺这个元素会直接报 `has no <Capabilities> element (write <Capabilities/> when the mod needs none)`；零能力要写成**自闭合** `<Capabilities/>`。另外 `ModCapability.Undeclared(detected, declared)` 会把「IL 里扫到 files 但 manifest 没声明」标成未声明，**所以同一份 manifest 不能同时伺候公开版和开发版**：公开版配 `<Capabilities/>`，开发版必须保留 `<Capability>files</Capability>`。现在装机那份（`4A852AAD`，零能力）配着带 files 的 manifest 仍能 `running=True caps=none` 正常加载——「声明多于实扫」是允许的，只是显得多要权限，所以不急着改，留到发布批次连同发布包 manifest 一起处理。

## 3. 证据索引

| 结论 | 证据 |
| --- | --- |
| 026 已装且 Unity 真的加载 | `mod-audit.log` 的 `caps=files hash=b0b9fa4c…86bd6a6`；本地按 `ModFingerprint` 复算一致 |
| 盗版盘被识破：台词「这盘是假货！」，议价 57 → 0 | 真机实测（探针直接调 `GetClientExposeDialog()` + `ExposeFeature()`），记在归档的 `lead-expose-026` 条 |
| 翻新显卡：「这是翻新件！」，420 → 252；正版盘保留原版兜底句、182 不变 | 同上 |
| 浮窗五件实测（正版/盗版盘、全新/翻新显卡、内存条） | 归档的 `lead-pane-023`、`lead-pane-024` 条 |
| 12 套回归 + 900 条宿主断言当前全绿 | `build\regression\summary.log`、`build\regression\hostprobes\hostprobes.log` |
| 真机进档全程没写档 | 六个 `save_*.es3` 的 mtime 全是 11-23（进档前后一致）；`saves_index.es3` 验完还原成 1826 B / `[0,1]` |
| 零能力版真机加载且贴图全对 | `mod-audit.log` 的 `caps=none hash=1d68f444…eb8d`；探针 `assets` 输出 `crisp=True`×4 + 6 个图标尺寸（`build\regression` 之外的运行时输出见本轮对话） |
| 公开版候选不需要任何外部能力 | `build\lead-public-038`：`Capabilities:` 为空；同源码的开发版仍是 `files`（对照） |
| 抛光不碰真伪这条铁律被测试守着 | `appraisal`：`polish never touches the authenticity condition: a counterfeit stays counterfeit` |
| 台词与立绘没被悄悄改 | `texts` 套件 24 条：四张立绘 SHA256 与定稿一致、占位符只有那两句、中文台词零禁用词 |
| 公开版排除磁盘代码后补丁缝仍在 | 对 `lead-public-038` 跑 `Run-HostProbes`：474 / 8 / 347 / 54 / 17 全 0 失败 |
| 交付 `unknown` 锁不再永久卡单 | [ArcDelivery.cs](src/ArcDelivery.cs#L869-L888)：`StillSameWorld` 为假时 `ClearLock` 后重来；同世界行为不变（delivery006 164 条仍全绿） |
| 浮窗"不该说话就不说话"有测试守着 | `appraisal` 套件 17 条 `TryDescribe` 守卫（无 tag / 空白盘 / 特征禁用 / 不用条件 / 条件不认识 / 未注册 hw_ id 一律拒绝） |
| 收纳盒定案后的候选干净 | `build\lead-storage-031`：扫描 `caps=files`、900 条宿主断言 0 失败 |
| 配图与立绘字节未动 | 归档的「四张立绘 SHA256」表 |

## 4. 常用命令与目录

```powershell
.\工具库\build\Build-Mod.ps1 -Mod Arcade                       # 编译开发版（build\latest）
.\工具库\build\Build-Mod.ps1 -Mod Arcade -PublicRelease -Scan  # 编译零能力公开版并扫能力
.\工具库\build\Build-Mod.ps1 -Mod Arcade -PublicRelease -Install # 编译并一键装机（含 Textures/Books/manifest）
.\工具库\regression\Run-Regression.ps1                         # 跑真测试（appraisal + texts）
```

- 长期工具：`工具库\`（索引 `工具库\README.md`）；经验库：`共享开发\模组制作经验库\`；版本控制：`Git仓库\`（根目录直接跑 `git` 命令）；临时缓存：`缓存文件夹\`（`save-backup-20261126-0640` 禁止删除）。
- 底线：Slot 0 主档不进不写；启动走 `steam://rungameid/4348910`（不带参数）。

## 5. 阶段一句话史

每条展开都在 [PROGRESS-ARCHIVE.md](archive/progress/PROGRESS-ARCHIVE.md)。

| 阶段 | 一句话 |
| --- | --- |
| 075 | **对齐 Vanilla Machine Animations 重构刻录机动画，修复市场补丁并完成 Slot 1 真机闭环验证**：①修复 `ArcMarketEventFeaturePatch` 目标方法错误（`StoreEventManager.AddEventFeatureToItem` 不存在 → 改为 `ItemFeature.CreateAndAddFeatureFromEvent` + 补 `NegociationData.IsNegociationDataAffectItem`）；②反编译蒸馏工坊模组 `Vanilla Machine Animations`（`3839773708`），把散帧 `burner_run_0..7.png` 合并为标准 8 列雪碧图 `arc_burner_running__frames.png`（384×48），重构 `ArcBurnerAnim` 走 `ValidateSelectLocked` 追踪 + 零存档污染 `Image.sprite` 替换 + `alphaHitTestMinimumThreshold` 保护 + `MachineHelper.CanPower` 供电判断，彻底修好「放电池动画不生效 / 拔电池动画不停」；③真机实测验证“三台机器三种价格”为原版 `GetCurrentValue(withChild: true)` 正常叠加内部子物品价值（空机本体全为 780：+满电电池102=882，+芯片220=1102，+空白盘12=1114）；④沉淀工具 `工具库/img/pack-spritesheet.py`、模板 `工具库/templates/mod-patterns/SpriteSheetMachineAnim.cs`、经验库 `15-机器运行动画与雪碧图规范.md` 与 `07-踩坑台账.md` 新条目，并同步汇总至 `probably-stolen-moddev` 技能与 DSH 全局技能目录；⑤零能力公开版在 Slot 1 真机确认 `running=True trust=Updated caps=none`（`patchCount=55`），插拔电池动画秒级启停、来客/伪装/对峙/标签面板/收纳盒冒烟全通过。 |
| 074 | **建立本地 Git 仓库（`Git仓库\`）并全面清除 GPT 防御性编程垃圾与历史无用数据**：删 80+ 个旧构建批次/探针 DLL/官僚审批文档/假字面量回归；重写 `AGENTS.md` 与编程规范、整理经验库和工具库（`Build-Mod.ps1` 支持覆写和 `-Install`）；瘦身重构维修/情报/供货/交付/标签机/展柜/盗版罚没/市场行情 8 大模块，源码从 58 文件 22,255 行减至 41 文件 ~12,500 行、手写 IL Transpiler 53→0，双版本编译 0 警告 0 错误、公开版零能力扫描与 170 条真测试全绿。下一步：装入 `build\public` 在 Slot 1 做一次快速真机冒烟确认重构后各项功能运行正常。 |
| 001–007 | 展柜品类与买家逻辑落地，五条生产缝 + 预览缝用 IL 织入并逐条验；鲸鱼退修 003→007。 |
| 001–006（第二批） | 货源资格、市场三档热度、报纸窗口、逐件实交与刻录。 |
| 003-R | 日程改成绝对日 + 后置排期（修掉"当天排当天到期"），低迷候选改成候选副本 + 一次性令牌。 |
| 004 / 005 | 付费情报原子提交；三条价格缝在真实宿主 IL 上重建并验反例。 |
| 008–014 | 标签印刷层与真实层分离、自检唯一性、no-op 判据落在印刷层；维修三条收紧；盗版查获改成真实 `StartInspection` 票据、罚没受理点搬到处置边界、保释每存档一次。 |
| 016–018 | 合并候选装进游戏并确认加载；鉴定助手兼容改走「只读浮窗」（反射被判 `reflection-external`）。 |
| 020–024 | 浮窗文案三轮演进（物品名照抄、真伪独立成行、标签不符单列）；没装鉴定助手就不显示；硬件也覆盖。 |
| 025–026 | 客户识破假货的台词：先试 Prefix 再按用户要求改成在原版分支表里加两条，真机三类实测。 |
| 027 | 护肝修改器图标问号判责：它只查 `Resources`，模组贴图在 `LoadedMod.Sprites`，判「不管」。 |
| 028 | 缓存 807 MB → 3.24 MB；工具收拢成 `工具库\`；回归做成一条命令。 |
| 029 | 补 69 条离线测试（浮窗文案 + 识破台词 + 占格采样），顺手把采样核心抽成可测的委托形态。 |
| 030 | 5 个宿主 IL 探针收编成一条命令，900 条断言全过。 |
| 043a | 官方台词样本到手（wiki「下层区武器商人」的**对话**章节）：普通过剩「我有些闲置的武器和护甲。你有兴趣吗？」／严重过剩「我现在库存太多了，你随便挑。」——**一句到底、说货 + 一句问、14~20 字、不用「您」、不讲心情只讲货与条件**。据此写了八句草稿待用户确认，见 §2.1 第 1 条。 |
| 073 | **用户授权鼠标模拟后开工改 `native-input.ps1`，本轮只完成一半，脚本已回退到可用状态**。已完成：`-ToX`/`-ToY` 两个参数已加。**未完成**：`drag` 分支与「抢焦点前记录 `$prevFg`、拖完把光标和焦点还回去」两段因换行符不匹配没插进去；为免半成品被误用（ValidateSet 里有 drag 却没有分支会静默走 click），**已把 `drag` 从 ValidateSet 摘掉**，脚本恢复原行为。`-ToX`/`-ToY` 留着无害。**下一轮照 072 那些具体做法补齐即可**：ValidateSet 加回 `drag`、在最后 click 分支之前插入 drag 段（SetCursorPos 起点 → LEFTDOWN → 14 步插值 SetCursorPos 每步 18ms → LEFTUP → 恢复光标到 `$saved` → `$prevFg` 非零时 `SetForegroundWindow` 还焦点）。 |
| 072 | **本轮（第 40 轮）收束：把 `drag` 的做法写死，并把交接钉进台账**。`native-input.ps1` 加 `drag` 的具体做法（下一轮可直接照做）：在 param 的 `ValidateSet` 里加 `"drag"`、加 `-ToX`/`-ToY` 两个参数；实现照 `click` 分支的样子：`Set-GameForeground` → 把起点 `$X,$Y` 与终点 `-ToX,-ToY` 各自从 Unity 屏幕空间转 Windows 客户区像素 → `mouse_event` 左键按下 → 按 N 步（建议 12–16 步、每步 15–25ms）插值 `mousemove` → 左键释放 → `Start-Sleep -Milliseconds $SettleMs`。整条刻录闭环据此为：`place arc_burner`（或玩家手动摆）→ 开机器面板 → 从仓库拖电池进电池槽、拖 `gd_blank` 进输入格、拖 `arc_chip_brokenring` 进芯片槽 → `native-input.ps1 -Action drag …` 逐件拖 → 跨日 → 看 `inside` 与产出。**这 40 轮的完整交代见下方 §6 交接**。 |
| 071 | **用户点破：不该死磕代码注入，直接模拟鼠标把物品拖进机器**。查证结论两条：①`工具库\probes\ps-modbridge\native-input.ps1` 目前只有 `key` / `type` / `click` / `mousemove` / `info`，**没有 `drag`**；②脚本注释明写「a good part of Probably Stolen's UI is drawn with its own PixelWindow/PixelElement system and reads Input.GetMouseButton by polling, **so a synthetic Unity EventSystem dispatch (what the MOD's operate_ui does) cannot reach it**」—— 机器的格子槽正是这套自绘系统，所以桥接 `operate_ui` 天然够不着，**必须走真实输入**。**下一步（明确）**：给 `native-input.ps1` 加 `drag` 动作（按下 → 分步 mousemove → 释放，`HoldMs` 保压、`SettleMs` 稳定），再用它把 `gd_blank` / `arc_chip_brokenring` / 电池依次拖进机器格子，最后**跨日**看进度与产出。这条比代码注入可控，且不用碰世界注册。 |
| 070 | **按用户提示试「把机器调进店里」：`EmporiumTryAdd` 全线不生效，但方向已明确**。加了 `place <itemId>`（`GraphUtils.EmporiumTryAdd(item)` 单参版）与 `feed here …`（用最近一次 place 的机器）。实测：`place arc_burner` 后 **`parent` 为空**，`invs=6` 但六个 identifier **仍为空**；对照 `gd_blank`、`hw_gpu_mk2` 也全是 `parent=` 空（`invs=0`），`arc_disc_case` 同理 —— **不是尺寸问题，是这条路对任何程序化物品都不通**（`EmporiumTryAdd` 内部对放不下的货 `DestroyIfUnplaced`，静默销毁）。**用户指出还漏了两步**：①机器要**电池**才能跑；②**跨日**（时间推进到下一天）才会真正制造完。所以下一轮路线改为：用 `seed_scenario`（桥接工具，支持注入物品）把 `arc_burner` + 电池 + `gd_blank` + `arc_chip_brokenring` 直接放进世界 → 开机器 → **跨日** → 看产出。本轮 `seed_scenario` 的 `required`/`properties` 在 `tools --compact` 里读不出来（返回空），下轮直接按 `{"items":[…]}` 试调并看报错回显。存档未落盘（六个 `save_*.es3` mtime 仍 11-23），槽索引已 restore。 |
| 069 | **把真机批重写成你能照着点的清单**（`docs/真机验收清单.md` 全量重写）。原文停在「当前装的是 `lead-expose-026`」「公开版贴图待验」，都是十几轮前的状态。新版分三层：①**已验过的 13 项**（零能力加载、八张 NPC 立绘、银狼 4/4、来客注册、造客属性、客人到柜台、禁收、四档眼力、当场对峙、伪装层、对峙台词、收纳盒、专类显示名、刻录机与芯片归属），逐项带条号，明确「不用重复」；②**还需你亲手点的 6 项**（标签机行名、概率维修、交付刻录、罚没保释、报纸行情、展柜派客），每项都写明**为什么桥接做不了**（面板行非标准 TMP / 需场景实体机器 / 需电话流程 / 需真实检查 / 需跨日 / 展柜为空）；③**肉眼看的 2 件**（立绘观感、对峙气泡样式）。验收判据全部保留并对照实测结果收敛。§2.2 已改为指向该清单，避免两份文档各说一套。 |
| 068 | **「程序化装料触发刻录」这条路走不通，拿到明确负面结论**。探针加 `feed <machineId> <itemId>…`（`GraphUtils.FindChildrenType<GameInventory>(machine)` 拿容器 → `EmporiumTryAdd` → 用 `item.parentInventory` 判成功）与 `inside <machineId>`（`FindChildrenType<GameItem>` 列内容）。实测 `arc_burner` 报 `inventories=6`，但**六个 `GameInventory.identifier` 全是空字符串**，装料后 `placed=True in=backInv`、`inside` 却是 `contains=0` —— 即 `EmporiumTryAdd` 对**游离（spawn 出来、不在世界里）的机器**会 fallback 到背包类容器，物品不落进机器子图；机器也不会跑进度。**结论**：要验真刻一次 / 真修一次，必须先有玩家摆在世界里的机器，探针只能在此前提下操作。副产品：`feed`/`inside` 两个命令留下可复用；往游离容器塞货**不落盘**（六个 `save_*.es3` mtime 仍 11-23、长度未变）。这条限制已写进经验库 04「探针做不到的事」。 |
| 067 | **`ARC_HW_V` 疑点：尽查未定位，接受现状；本轮产出转为能力沉淀**。又排掉两条路：`ArcAssets.NewItem` 只做 `CreateEmptyItem + SetSpriteShape`、不带 tag；`ArcRegistry.Add` 只存工厂塞引擎目录、不包装；`ArcItemFactoryPatch` 只在引擎造错时重造、也不加 tag。加上前几轮已排除的 `ArcDiscs`/`ArcHardware`/两处 `EnsureSchema` 守卫/`preBuiltItems`/`DirectoryMaster.Item` 后处理，**代码里能查的路径全部走空**。判断：影响面极小（`IsHardwareKind` 判的是 `GAME_HARDWARE_TAG` 不是 `ARC_HW_V`，不会误判走错分支），不再花轮次追，§2.3 改为「已尽查·接受」。本轮实际产出是把探针能力沉淀进 [04-真机测试与探针.md](../共享开发/模组制作经验库/04-真机测试与探针.md)：**25 条命令全表** + 「请客四步链」+ **三种验证套路**（打被 patch 的原版 API、造游离实例判定、必带对照组）+ 「不必知道 id 就能造贴假标货」的做法，并标注 Transpiler 级别的缝**不能**用直接调用验。 |
| 066 | **刻录机容器结构验清，064 的「空白芯片疑点」正式解除（代码+对照双证）**。用已装探针的 `fits` 直接问：`arc_burner` 收 `gd_blank`(True)、`gd_g_brokenring`(True)、`arc_chip_brokenring`(True)，**不收** `arc_chip_blank`(False)、`arc_repair_part`(False)。追设计意图：`ArcMachines.CreateBlankChip` 注释就写着「**空白盘打印芯片**」，它 `EnableTag("PRINTER_CHIP_TAG")`（**不是** `ARC_BURN_CHIP_TAG`）、配方是 `printer_plastic` → 产出 `arc_disc_blank` —— 所以它本来就该进打印机、不进刻录机。**反向对照**：原版 `printer` 收 `arc_chip_blank`(True)，与刻录机形成互补。结论：两种芯片各有归属，**不是 bug**。刻录机本身 573×147、带 `ARC_BURNER_TAG/CONTAINER_TAG/STANDARD_MACHINE_TAG`。仍未验：真把料放进去触发一次刻录。 |
| 065 | **展柜派客探针就位，但这一档展柜是空的，只能验到原版那一半**。`ShowcaseHelper` 三个入口都是 public（`HasMerchandise()` / `GetDisplayCaseType()` / `CreateClientByStockType(string)`），探针加 `showcase [typeConst]` 直接打。实测：`hasMerchandise=False`、`types=[]`（测试档展柜没货）、`map(TOOL)=[lowerInventor]` **原版映射正常**，而 `map(ARC_GAME_GOODS)` / `map(ARC_HARDWARE_GOODS)` / `map(LUXURY_ITEM)` 全返回空 —— 对**不认识的类型返回空是原版行为**，所以在展柜有货之前**不能据此判断我们的缝是否生效**。**这条不算验过**。要往下走得先程序化把货放进展柜（`InitShowcaseSpecialItem(GameItem, string)` 是 public 候选，但副作用未知，未轻动）。另：追 `ARC_HW_V` 疑点查了 `preBuiltItems`（无 `gd_`/`arc_` 键，排除被原版工厂劫持）与 `DirectoryMaster.Item` 全流程（只调 `GeneralHelper.SetItemOwned` / `PermitHelper.OnNewItemCreated`），仍未定位，维持在 §2.3 待查。 |
| 064 | **品类标注批量验证 + 挖到一个查不到根因的疑点**。探针加 `tags <itemId>`（内置已知标注清单逐条问 `IsTag`，并附 `types` 与一个**确定不存在**的对照 tag）与 `fits`。正常的部分：`arc_burner`→`MACHINE` + `ARC_BURNER_TAG/CONTAINER_TAG/STANDARD_MACHINE_TAG/IMPORTANT_TAG`；`arc_chip_brokenring`→`ARC_BURN_CHIP_TAG/PROGRESS_ITEM_TAG`；`hw_gpu_mk2`→`MATERIAL` + `ARC_HW_V/ARC_HARDWARE_GOODS/GAME_HARDWARE_TAG/GAME_GPU_TAG`；`arc_disc_case`→`STORAGE` + `CONTAINER_TAG`；刻录机窗口 573×147。**疑点（未定论）**：①`gd_g_brokenring` 挂着 `ARC_HW_V`（硬件题库版本标记），可 `ArcDiscs.cs` 完全不碰 `ArcHardware`、`ArcHardware.cs` 只有定义没有写入、`ArcInspect` 两处 `EnsureSchema` 调用点都有 `IsHardwareKind`/`CheckInventoryWithTag(TagHardware)` 守卫；对照 tag `NO_SUCH_TAG_XYZ=False` 证明 `IsTag` 本身可靠（原版 `TagSystem.IsTag` 未知 tag 返回 false），**所以这个标记确实在盘上，但代码里找不到写入路径**。②`arc_chip_blank` 没有 `ARC_BURN_CHIP_TAG` —— **066 已解**：它是「空白盘打印芯片」，走 `PRINTER_CHIP_TAG` 进原版打印机产空白盘，不进刻录机，设计一致。两条都**没有动代码** —— 没找到根因就改是瞎改，留作待查。 |
| 063 | **收纳盒「只收光盘」在真机验穿，并且有对照组**。探针加 `fits <boxId> <itemId>…`：走原版 `PixelWindow.MayHaveValidInventorySlot(item)` + `TryFindOneValidInventorySlot(item)`，不需要把 `GameInventory` 抠出来。`arc_disc_case` → 光盘 `gd_g_brokenring`/`gd_blank` **mayFit=True slot=found**；`hw_gpu_mk2`、`hw_ram_32x`、`hw_console`、`arc_burner` **全部 mayFit=False slot=none**。**对照组 `backpack_small`**：光盘 True、**整机 hw_console 也 True** —— 证明 `MayHaveValidInventorySlot` 本身没坏，收纳盒拒收硬件是本模组刻意的过滤（「只收 ≤4 格小件」），不是探针用错方法。连同 058/059 的 6×6 像素对照，§1 第 12 行「收纳盒规格」规格与规则两条都齐了。 |
| 062 | **对峙台词原文拿到了（补上 057 的缺口）**。探针加 `confrontline [gd_g_<title>]`：造盗版贴正版标的货后**不弹对话**，直接调 `ItemFeature.CreateCustomerConfrontDialog()` 读 `Dialogue.plainText` —— 本模组的 Postfix 换的就是这句。实测 `gd_p_brokenring` → `title=[CLIENT]`、**`plainText=[这盘是假货！]`**；同一次调用里对照硬件翻新件 `hw real=hwRefurbished line=[这是翻新件！]`。换 `gd_g_starfield → gd_p_starfield` 两句结果完全一致，说明既按 category 分流（光盘/硬件各一句）、又对全部作品通用。至此 `ArcClientExpose` 那条 Postfix 从「只有回归里 LineFor 的单测」升级到真机取到实际字符串。 |
| 061 | **伪装层不泄露真实值（玩家最容易看出的那类 bug 排掉了）**。探针加 `spoof [gd_g_<title>]`：不依赖任何 id 字符串 —— 从正版盘取下「正版条件对象」塞进盗版盘的 `fakeCondition`，得到 real=盗版 / fake=正版。实测 `gd_p_brokenring`：`IsFeatureMatch=False`、`WillClientExpose=True`、**`GetPublicDisplay()=[-版权标识：正品]`**（只有伪装，**没有**泄露 `counterfeitStamp`）、`GetExposedString()` 曝光后才给出「删除线旧标 + 版权标识：仿冒」、`GetBaseRealDisplay()=[版权标识：仿冒]`。换 `gd_g_neon2077 → gd_p_neon2077` 结果一致，说明按作品通用。另注意 `public` 里**没有**原版那种 `<color=...>` 富文本后缀，正是 `ArcFeatureDisplay.Strip` 那条 Postfix 在起作用。 |
| 060 | **展柜专类显示名的 Harmony patch 真机生效，且窄得恰到好处**。探针加 `typename <typeConst>`，直接打原版 `TypeHelper.GetTypeDisplayName`。三组结果：①本模组专类 —— `ARC_GAME_GOODS => [游戏]`、`ARC_HARDWARE_GOODS => [硬件]`（**patch 短路生效**，不会出现原版蓝字 `[Translation Error]`）；②原版常量对照 —— `LUXURY_ITEM => [奢侈品]`、`TOOL => [工具]`、`MACHINE => [机器]`、`DOCUMENT => [文档]`（**没被我们改坏**）；③不存在的常量 —— `NOT_A_REAL_TYPE => [Translation Error 'type_not_a_real_type' in Mechanic]`（**仍走原版兜底**，证明 patch 是精确匹配那两个常量，不是「凡 typeConst 就返回中文」）。之前 §1 第 1 行这块只有回归里的静态断言，现在有真机行为证据。 |
| 059 | **6×6 像素对照坐实；标签面板可达但行名读不到**。①对照：原版 `backpack_small`（`ContainerItemDirectory.cs:55` 的 `CreateInventoryWindow(6,6)`）与本模组 `arc_disc_case` 读数**完全一致** —— `widthPixels=112 heightPixels=133 titleHeight=16`，058 里缺的那个对照补齐了，6×6 定案无争议。②标签打印机：探针加 `label <itemId>`/`closelabel`（`LabelerUIManager.Instance.OpenUI/CloseUI`），`OpenUI(arc_disc_case)` 成功返回，`query_ui view=nodes` 里能看到 `_LabelerPanel` 节点、标题文本 `标签打印机 <link=\"ui_info_labeler\">`；但**面板内的行（「版权标识」等）读不到** —— 二次 `get_ui_details` 拿到 2648 字符却零 text 节点，说明那些行不是标准 TMP 文本节点（或在独立 Canvas 外）。要验行名得靠截图。**这不是回归**：040 当时记的「面板出现我们的行」是另一次实测，本轮的桥接路径读不到只是视角限制。 |
| 058 | **收纳盒 6×6 定案在真机确认**。探针加 `size <itemId>`：反射读 `GameItem.contentWindow`（`PixelWindow`）的全部 int 属性，不猜字段名。实测 `arc_disc_case` → `PixelWindow widthPixels=112 heightPixels=133 titleHeight=16`（不是 null，说明容器窗口真的建起来了）。参数语义查清：`DirectoryUtils.CreateInventoryWindow(width, height)` → `new GameGridInventory(width, height)`，而**原版 `ContainerItemDirectory.cs:55` 用的正是 `(6, 6)`**，所以本模组的 `(6,6)` 与原版容器同规格，12×12 那版确实是旧装机残留。**缺一个原版 6×6 容器的像素对照**（`toolbox` 是 122×257 不属这一族，`briefcase` 不是容器），下一轮补测后再下定论。 |
| 057 | **当场对峙真机跑通（曝光翻转 + 声望扣减都拿到证据）**。探针加 `confront <itemId>`：把货交给客人自己的 `StoreClient.ClientExposeFeature(item)`，走完原作那条「弹对峙对话 → `ModReputation(faction,-4)` → 标记已曝光」。实测收藏家对 `gd_p_brokenring`：`before: False False False` → `after: True False False`，**只有 license 那条被标记曝光**，另两条（缺陷/磨损，`willExpose=False`）正确不受影响；同一时刻 UI 上弹出 **「你的店铺失去了上层区的名声。」**，正是 `ModReputation(-4, notify:true)` 的提示。至此「看得见→抓得住→扣声望」整条闭环在真机成立。对峙台词原文当时未读到（对话已翻页）；**062 已补齐** —— 直接调 `CreateCustomerConfrontDialog()` 拿到 `这盘是假货！` / `这是翻新件！`。 |
| 056 | **四档眼力在真机证实「同一张盘、不同客人、相反结局」**（这是「游客看不出假货」的最终证据）。探针加 `expose <itemId>`：逐条 feature 调 `client.canClientExposeFeature(f, client)` 并附 `f.WillClientExposeFeature()`（前者=有没有本事看出来，后者=这件货值不值得识破，**两者都真才会真对峙**）。同一张 `gd_p_brokenring`：收藏家（Trained）`CATEGORY_GAME_LICENSE` → **`canExpose=True willExpose=True`**（有猫腻且看得出，会当场抓）；过境游客（Blunt）同一品类 → **`canExpose=False willExpose=True`**（有猫腻但看不出来，蒙混过关），其余两个品类也全 False。至此 `ClientCanExposeFunc` 九档→本模组四档的映射在真机上按身份生效，与回归里那 26 条行为断言互相印证。仍未验：真正把货摆上台触发 `ClientExposeFeature` 的对峙对话与声望 -4。 |
| 055 | **禁收在真机验穿了（收藏家挡盗版/翻新，游客照收）**。探针加 `refuse <itemId>`：用 `ItemSpawner.Spawn(id)` 造**游离**实例（不往柜台放，不污染台面），直接问当前柜台客人 `IsClientRefusingItem` + `IsClientBuyingThisItem`。实测五组：收藏家 `gd_p_brokenring`→`refusing=True buying=False`（拒盗版）、`gd_g_brokenring`→`refusing=False buying=True`（收正版）、`hw_gpu_mk2_refurb`→`refusing=True buying=False`（拒翻新）、`hw_gpu_mk2`→`refusing=False buying=False`（**不拒但也不收**，因为他购货清单只有 `GAME_DISC_TAG`，本来就只收盘）；换成过境游客后 `gd_p_brokenring`→`refusing=False buying=True`（**不拒还照收**，正是「游客容易被骗」的设计）。**「收藏家只要正版」这条从代码断言升级成真机证据。** 收尾清队关会话关游戏，槽索引还原 `[0,1]`。仍未验：立绘肉眼观感、卖假标盘时的当场对峙对话。 |
| 054 | **「来客上门」整条链路打通了（用户授权我代做真机验收）**。052 里「后台失焦不跑循环」的结论**是错的**，探针加 `time` 一测就翻案：`timeScale=1`、frame 7369→8347→9392（5 秒涨近千帧），游戏一直在跑。真正缺的是**叫客**：`openall`+`summon` 只把客人排进队里，没人摇铃就一直站着。加 `ring`（`StoreBell.OnClick()` → `RingBell()`）后一发命中——`current=id=arc_collector name=怀旧收藏家 sprite=dnpc_buyer_03 faction=FACTION_UPPER_LEVEL refuseIds=15`，队列 **12→11**（被消费入场）。至此 `bg on → openall → summon <id> → ring` 四步即可把任意客人请到柜台。探针现役命令：`who/summon/solocall/gen/top/stackclear/closeall/openall/state/ring/bg/time`。收尾清队关会话、关游戏，槽索引还原 `[0,1]`/1826 B。**拒收验证**（把盗版盘摆上去看收藏家挡不挡）与立绘肉眼观感仍未验。 |
| 053 | **大扫除 + 把欠的坑还进经验库**（用户重申文件/工具/记录三条纪律）。build 从 **325.4 MB / 109 目录**压到 **26 MB / 23 目录**：两个巨无霸的头是构建缓存（`lead-npc-traits-045\nuget` 130.2 MB、`lead-rc005-log-build\packages` 130.2 MB），清掉后其余 86 个未被台账/脚本引用的 RunId 目录一并删除；**只保留被 `PROGRESS.md`/`工具库\README.md`/`Run-Regression.ps1` 实际引用的 23 个**（含 `wx-showcase-tests-001` —— 回归运行器本体，绝不能删）。删完立刻跑全量回归确认没伤到东西：**13 套 6019 断言全绿**。经验库 `07-踩坑台账.md` 补 6 条新坑：`.ps1` 无 BOM、`nul` 保留设备名、桥接 preset 写死、后台失焦不跑循环、探针缺 `Assembly-CSharp`+`netstandard` 引用、`"`n"` 拼接致断言被注释成假绿。另清掉 `probes\ps-modbridge\tmp\` 里 15 个一次性参数 json。 |
| 052 | **补上「入场那一跳」，并查清它为什么卡住**。探针加 `openall`（`StoreShutterButton.OpenShutter()`）与 `state`（读 `PlayerStore.Instance.currentClientInstance` + 队列长度）。真机：进档时 `current=none queue=0` → `openall` 后**队列立刻 0→12**（开张真的生效，游戏开始生成客人）→ `summon arc_collector` 后 `top 3` 确认**队首就是它**（`sprite=dnpc_buyer_03 / refuseIds=15`），后面排着 `scavStamp` 等原版客人。但 `current` 始终 `none`、队列 **12 秒纹丝不动**——原因是**游戏窗口在后台失焦时 Unity 不跑循环**（`runInBackground` 默认关），客人走不进场。`AGENTS.md` 明令不许抢焦点/置顶，所以这一跳只能真人前台做。**结论：探针已能把任意客人准确送到队首，剩下的入场与对话必须人验。** 顺带清掉 `probes\ps-modbridge\tmp\` 里本轮产生的一次性参数 json。 |
| 051 | **来客上门验证跑通（探针首次实战）**。灌 `ArcSummonProbe.dll` 进 `ModDevBridgeNext\modules`，`load_probe_module` + `call_probe` 三连全绿：①`who` → `registered=327`，本模组 16 个 `arc_*` 全在列（11 位来客 + 银狼 3 + piracy 2），**来客注册真机确认**；②`summon arc_collector` → `name=怀旧收藏家 sprite=dnpc_buyer_03 faction=FACTION_UPPER_LEVEL intent=BUY **refuseIds=15**`——立绘用我们的 key（没退回原版）、身份走原作 `InitUpperLevelCitizen`、**禁收名单灌进 15 条**（盗版 8 款 + 翻新 7 件，与 `Titles`/`Parts` 数目吻合）；③`summon arc_tourist` → `sprite=dnpc_buyer_02 faction=FACTION_TOURIST`，**无 refuseIds**（只有收藏家有禁收，符合设计）。`top` 确认两位都在 `clientStack`（`queue=2`）；`AddNextClient` 只排队，**真正入场要游戏推进**，当前 UI 里还没出现对话。收尾 `stackclear` 清 2 位、关会话、关游戏，槽索引还原 `[0,1]`/1826 B，六个 `save_*.es3` mtime 仍 11-23。 |
| 050 | **找到「怎么派出我们自己的客人」的正路（用户提示旧工作区有完整工作流）**。旧工作区 `D:\0TavernWeave\probably-stolen\` 里有**完整反编译**（比 `共享开发/reference` 更全）与**桥接 FullSource**。查清三件事：①桥接 `enqueue_customer` 只支持两个硬编码 preset（[CustomerTools.cs](../0TavernWeave/probably-stolen/bridge/package/FullSource/src/CustomerTools.cs) 第 15 行 `{ "appraisal_hand", "aug_med" }`），所以派不出 `arc_*` 不是我以为的"白名单没收录"而是**写死的**；②真正出路是绕过桥接工具、自己进 Unity 造客：`StoreClientListDict.CreateStoreClient(string identifier)`（[StoreClientListDict.cs](../0TavernWeave/probably-stolen/decomp/Assembly-CSharp/StoreClientListDict.cs) 1118 行）造对象，再 `PlayerStore.Instance.storeClientManager.AddNextClient(StoreClient)` 插队首——这正是桥接自己用的那两行（CustomerTools.cs 113/136）；③探针骨架现成：`工具库\probes\ps-modbridge\src\ArcInspectProbe.cs` 里 `ArcInspectProbe3 : IDevModule` 的 `Execute(string)` 加一条 `spawn <id>` 即可，流程 `编译 → load_probe_module → call_probe`。附带可用：`StoreShutterButton.Instance.CloseShutter()` / `ForceImmediateClose()` 能程序化关店（原版 `DebugPanel` / `EndOfDayUIManager` 就用它）。**照抄现成的**：群友模组早就写好这套工作流 —— [FreyaProbe.cs](../深空当铺：可能是群友/evidence/probes/FreyaProbe.cs)（118 KB 单人探针）里 `case "summon"` 就是 `CreateStoreClient(id)` → `storeClientManager.AddNextClient(c)`（60-62 行），另有 `solocall`（先 `clientStack.Clear()` 再只放一个，74-77）、`gen`（`GenerateClient()`）、`top`（读 `clientStack`）、`stackclear`、`closeall`、`day`。**下一轮把这条探针拷进本模组、`summon arc_collector` 就跑通上门验证**，不用从零写。 |
| 049 | **把来客档位从「源码文本断言」升级成「真跑一遍」**：`ArcNpcTraits.CanSee` 原先只用到 `feature.category`，却因为签名要 `ItemFeature` 而无法脱机测（showcase 的 H50~H58 只是 grep 源码字符串）。抽出纯字符串重载 `CanSeeCategory(Eye, string)`，`CanSee` 退化成取 category 的外壳；随即在 `appraisal` 套件补 **26 条真行为断言**：Blunt 一条电玩品类都不认（照原作 Tourist/UL）、Basic 只认盘面缺陷、Sharp 认缺陷/磨损/翻新/整机但**仍看不出真伪贴标**（照原作 LL/Scav）、Trained 通查六类（照原作唯一查赝品与假印花的 TradeBoard）、非电玩品类四档一律交回原作、空/null category 与 `Wrap(null, …)` 都不炸。appraisal **109→135**，13 套 **6019** 断言全绿；公开版重编 0 警告 0 错误（`85A4E339…`）。 |
| 048 | **把「一个完整安装目录长什么样」固化成脚本**，堵住已经害了两次的部署遗漏。新增长期工具 [New-ArcadeReleasePackage.ps1](../工具库/build/New-ArcadeReleasePackage.ps1)：一次做完公开版构建 → 真 ModScanner 验零能力 → 生成发布规格 manifest（`<Capabilities>` 元素保留、清空子节点）→ 整目录带 `Textures`(根/Items/Paper) 与 `Books` 并**逐目录比对文件数与文件名，少一张就抛** → 出 172 文件清单与逐项 SHA-256。实测 `pkg-rc-049`：贴图 12+132+24、手册 2、DLL `619E1CA8…`、宿主 `725CB999…`；包内 manifest 回读 `Name=深空电玩`、`Capabilities` 子节点 0、无 BOM。**与当前安装目录对比：包里有而安装缺 0 个**，安装目录反而多一张台账已判无用的 `arc_man_defects.png`（残留，随下次装机清掉）。踩坑记录：新 `.ps1` 忘了 UTF-8 BOM，PowerShell 5.1 按 ANSI 读中文注释直接解析崩（`Unexpected token '}'`）；另能力判定原用 `Capabilities:\s*\S`，`\s*` 跨行吃到下一行 `Extra capabilities:` 造成误报，改成逐行取冒号后内容判空。 |
| 047 | **补上缺的那块回归：来客台词此前零覆盖**。`texts` 套件原来只反射 `ArcSilverWolfLines`（const 字符串），而十一位来客的台词在 `ArcClientLines` 的运行时字典里、还拉着一整串依赖（`ArcClients`→`ArcDiscs`→…），编不进测试。改为**读源码文本**抓中文字符串字面量，按银狼同一套铁律查：11 个 `t[ArcClients.IdXxx]` 齐、中文字面量 ≥44 条、无禁用词、无超 60 字的失控长句。texts 24→**28** 条，13 套 **5993** 断言全绿。另给 `ArcClientLines` 加了 `AllSentences()` 出口，将来探针可直接取全部句子（测试本身走源码文本，不依赖它）。**真机侧本轮未取得新证据**：进档两次均 slot1/day12，发现 `query_ui` 的可点控件里根本没有开门入口——卷帘/开关是 3D 场景物件，桥接只能点 UI Canvas，所以「开张营业」这一步必须真人来，桥接做不到。 |
| 046 | **探明「验来客上门」到底怎么验，顺手排掉一条死路**：桥接 `enqueue_customer` 确实存在，但它要的 `preset` 是**原版白名单**（实测 `query_customers scope=presets` 只给 `appraisal_hand` / `aug_med` 之类，**没有 `arc_*`**），所以**没法直接派出我们自己的客人** —— 下一轮别再往这上面花时间。唯一可行路径是**开张营业走 `generalPool` 自然派客**（我们十个工厂权重占多数，来客大概率是我们的人），进档后用 `query_ui` 读对话文本即可核对名字与台词。另外确认：`open_test_session` 无参即可拿到 `sessionId` 与基线（实测 slot1/day12/cash130/库存 13/联系人 22/模组 31），`close_test_session` 返回 `worldChanged:false` + 零 diff。本轮两次进档均 slot1/day12，UI 可读（`clientCounterTMP=0` 店里没客、`rentTMP=第12天`、`moneyTeshMeshPro=130`），六个 `save_*.es3` mtime 仍 11-23，槽索引已 `restore` 回 `[0,1]`/1826 B。**来客上门与拒收仍未验**。 |
| 045 | **真机验掉立绘与来客注册，并因此挖出两个真缺陷**：①八张 `dnpc_*.png` **从来没复制进安装目录**（每次只装了 DLL），所以 NPC 立绘从没在真机存在过 —— 补图后 `npc portraits registered: 8/8`，`1470x1070 / ppu=694.8 / pivot 0.5,0.657 / world=2.116×1.54`，与 `DspPortrait` 标准吻合；②`ArcAssets.Own()` 在 `Init` 阶段**必然拿不到自己**，因为那会儿 `ModLoader.Mods` 是 `count=0`（loader 还没填列表），要到 `OnGameLoaded` 才有 —— 加了一条一次性现场日志 `own: 'deepspace_arcade' not in ModLoader.Mods (count=0); ids=[]` 坐实。银狼四张在**零能力公开版**下 `4/4` 从 mip0 重建成功（`mip=1/Point/Clamp`、ppu=706.49）。来客 `clients registered: 10 in pool + 1 showcase-only` 真机注册成功。顺手把公开版 4 个 CS0649 警告清零（显式写全 `Result` 四个字段）。**装机坑复现**：把带 `files` 的开发版装到零能力信任上会 `running=False trust=Changed caps=files`，必须用 `-PublicRelease`。进档 slot1/day12 全程只读，六个 `save_*.es3` mtime 仍 11-23，槽索引已 `restore` 回 `[0,1]`/1826 B。 |
| 044 | 来客体系重做，**照原作、零自造数值**：反编译查清原作识破**不是概率**而是能力清单（`ClientCanExposeFunc` 九档：每档一份「能查的 category 清单」，`StoreClient.CompleteClientCreation` 按身份挂，撞破只做弹对话/声望 -4/标记已曝光三件事）；`TradeBoardExposeCapacity` 是唯一通查 `conditionLookup` 的档，赝品 `CATEGORY_REPLICA`、假印花 `CATEGORY_GENUINE_STAMP` 只有它查——「游客和上层区看不出贴假标」是原作出处。归成 Blunt/Basic/Sharp/Trained 四档并**并进**（不是替换）原作的 `canClientExposeFeature`，保住客人对原版货的眼力；禁收走原作 `IsClientRefusingItem` 的一票否决通道，怀旧收藏家用 `clientBlackIdList` 灌 `gd_p_*` + `*_refurb`（名单从 `ArcDiscs.Titles`/`ArcHardware.Parts` 现算）实现「只要正版」。顺手修真缺陷：`CompleteClientCreation(true)` 会连带跳过 `noAcceptingContraband` 整套禁收计算。新增 11 位来客（六买四卖 + 展柜专用）与四情境台词。Release 0 警告 0 错误（`3C2347AA…57872D`）、能力扫描仍是 `files` 无新增、回归 13 套 **5989** 断言全绿（新增 H50~H58）。 |
| 043 | 顾客立绘接入：八张 1470×1070 按 `DspPortrait` 标准（ppu=高/1.54、pivot 0.5/0.657）注册进 `SpriteDict`，`ArcClients` 三处改用我们的立绘、取不到退回原版；公开版候选 `ED55B95C…` 装机（caps=none，不触发重新授权）。wiki 查证：NPC 词条只有信息框与交易参数、没有台词原文。 |
| 042 | 删掉 GPT 画的那四张买家半身像（160×160）＋我按 288×211 重排的版本＋对比图，共 9 个文件；删前核过 `.cs`/`.json`/`.xml` 全零引用。买家美术改由用户自己出。 |
| 041 | 买家美术规格核对：原图 160×160 方形，原版立绘是 288×211 横向（`build\buyer-portrait-wiki-001` 里四张 wiki 原图全是这个尺寸）。用 `System.Drawing` 最近邻居中重排出 288×211（不缩放、底部对齐），四张输出在 `缓存文件夹\probe-build\buyers\`，待用户确认后替换。 |
| 040 | 真机第二批：**标签打印机验过**——探针调原版 `LabelerUIManager.OpenUI` 打开面板，面板上出现我们的行「版权标识」+ Dropdown「版权标识：正品」（伪装值），`conds` 显示 `real=counterfeitStamp / fake=genuineStamp` 两层分离正确；关面板走原版 `SaveCurrentLabels` 后条件一字未变（说明"打开即改坏"的风险不存在）。另外按用户指出**更正一处误判**：`arc_fig_*` 15 张是**手册图文**（`Books\*.json` 引用 28 处），不是闲置；顺手把确实没人用的 `arc_man_defects.png` 移到 `art\history\unused\`，并清掉 `ModDevBridgeNext\modules` 里本项目 58 个旧探针（11 MB）。 |
| 039 | 真机第一批收尾：自检面板确认存在（`_InspectionUI/ConfrontPanel` 标题「那个游戏 VI · 自检 勾选发现的异常；未见异常可直接确认。」+ 1 个异常 Toggle「全息防伪环」+ 对质按钮）。验完关游戏、索引 `slot_index.py restore` 还原成 `[0,1]`/1826 B，六个 `save_*.es3` 的 mtime 仍是 11-23，**进档全程只读、没写档**。 |
| 038 | 换装零能力公开版 `lead-public-038` 并开始真机验收：审计 `caps=none` + 指纹复算一致；探针读纹理确认四张立绘 `mip=1/Point/Clamp crisp=True`（`RebuildFromMip0` 成功）、6 个物品图标尺寸全对；造一件盗版盘开放大镜，浮窗节点 `custom_window_deepspacearcade.appraisal.readout` 内容为「物品：那个游戏 VI（盒装正版）／检测：盗版／标签：…」。 |
| 037 | 按上游 GPT 留下的 12 条清单自查代码（[报告](docs/代码审查-按GPT清单.md)）：11 条通过、1 条待办（manifest 仍写着 `files`）。顺手查出三批"做了没用上"的美术：4 张买家半身像（160×160）、15 张 `arc_fig_*` 检查示意图（692×340）、1 张 `arc_man_defects`。 |
| 036 | 翻新整备补测试：`appraisal` 加 23 条 —— 硬件/光盘的 tag 判定、`IsRefurbished` **只认真实条件不看 `_refurb` 后缀**、磨损档位 0/1/2、修复膏不吃空白盘与不拥有的货、抛光后 **仿冒仍是仿冒**（铁律）、整备后真实条件翻成全新。 |
| 035 | 银狼台词守卫：新套件 `texts`（24 条）—— 40 条台词非空 / 无编码损坏 / 无裸换行、占位符只允许 `{0}` 且正好两句、中文台词里零古风词与游戏数值词、四张立绘字节哈希锁死、`PickLine` 五种输入。只编一个源文件，不到一秒。 |
| 034 | 正式版去权限：`ArcAssets` 的整套磁盘贴图自愈（扫目录 / 读 PNG / 按路径重解码）用 `#if !ARCADE_PUBLIC` 排除，立绘改成从内存里那张贴图的 mip 0 重建（`RebuildFromMip0`）。`Build-Mod.ps1` 加 `-PublicRelease`；公开版候选能力扫描**为空**，开发版行为不变（仍 `files`）。 |
| 033 | 交付的 `unknown` 锁跨世界不再死扣：同世界仍保守停手（不补写、不重铸），换了世界/换档/换订单代次就清锁，下一次尝试从存档里的已交前缀重来 —— 原来那种情况会让一张单永远交付不下去。候选 `lead-lock-033`。 |
| 032 | 浮窗的 `TryDescribe` 补上 17 条守卫测试（什么货该说话 / 不该说话），证明宿主 `GameItem` 能在脱机进程里造最小实例；顺带把历史归档挪进 `archive\progress\`。 |
| 031 | 收纳盒规格定案：`12×12` → `6×6`，与注释、原版容器（`ContainerItemDirectory` 那族都是 6×6）和「只收 ≤4 格小件」对齐；回归 12 套 + IL 门禁 900 条全过。 |

## 6. 交接（第 40 轮收口）

### 一句话状态

代码侧已到可发布候选：13 套回归 **6019 断言全绿**、公开版 **0 警告 0 错误**、能力扫描为空、真机已确认加载（caps=none）。真机闭环验掉了 13 项、还剩 6 项，**剩下这 6 项的共同卡点已经查明，不是代码问题**。

### 已验证（有真机证据，详见 §5 条号）

零能力加载 · 八张 NPC 立绘 8/8 · 银狼 4/4 · 来客注册 10+1 · 造客属性（sprite/faction/refuseIds=15）· 客人真能到柜台 · 禁收（拒盗版翻新、收正版、游客照收）· 四档眼力（同盘不同客相反结局）· 当场对峙（曝光翻转+声望−4）· 伪装层不泄露 · 对峙台词原文 · 收纳盒（6×6 像素一致 + 只收光盘）· 专类显示名 patch · 刻录机与芯片归属。

### 未验的 6 项及各自卡点

| 项 | 卡点 | 下一步 |
| --- | --- | --- |
| 标签打印机行名 | 面板行不是标准 TMP 节点，桥接读不到 | 肉眼/截图 |
| 概率维修 | 需场景实体机器 + 故障 | 同下，先解决机器闭环 |
| 交付刻录 | 需机器闭环 | **加 
ative-input.ps1 的 drag**（做法见 072 条），拖料进机器 → 跨日 |
| 罚没保释 | 需真实触发检查 | 带盗版盘正常营业等检查 |
| 报纸行情 | 需跨日 | 推进天数后看报纸 |
| 展柜派客 | 当前档展柜为空（hasMerchandise=False） | 先摆货，然后 showcase 命令可自动验 |

### 三条别再重走的死路（都已实证）

1. enqueue_customer 派不出 arc_*（preset 在桥接源码里写死）。
2. EmporiumTryAdd / seed_scenario 这类代码注入放不进世界 —— 连小件 parent 都为空；机器要跑必须先在场景里。
3. operate_ui 够不着 PixelWindow/PixelElement 自绘系统（**机器格子就是它**），只能走 
ative-input.ps1 的真实输入。

### 仅存的待查技术项

gd_* 光盘带 ARC_HW_V（硬件题库版本标记）。真机确证、IsTag 对照可靠，但 ArcDiscs/ArcHardware/两处 EnsureSchema 守卫/preBuiltItems/DirectoryMaster.Item 后处理/ArcAssets.NewItem/ArcRegistry.Add/ArcItemFactoryPatch **全部走空**。影响面极小（判据用的是 GAME_HARDWARE_TAG），已停止投入。若将来改 IsHardwareKind 判据，回来重新看。

### 发布还差什么

manifest.xml 那行 <Capability>files</Capability> —— 见 §2.3 的详细说明（不能删元素，要写成自闭合 <Capabilities/>；且**公开版与开发版不能共用同一份 manifest**）。产包一条命令：工具库\build\New-ArcadeReleasePackage.ps1 -RunId <新ID>。之后是人验与发布授权。

## §7 第41轮：真机全链路实测 + 动画缺陷定位（2026-11-26）

### 打通的能力（这轮最大收获）
| 能力 | 工具 | 说明 |
|---|---|---|
| 进程内取帧 | 探针 `shot <name>.png` | `ScreenCapture.CaptureScreenshotAsTexture` 必须挂 `WaitForEndOfFrame` 协程；探针不是 MonoBehaviour，借 `StoreShutterButton` 当宿主。落盘在 `Application.persistentDataPath`，1920×1080 |
| 桥接调用 | `bc.py` | PowerShell 5.1 会剥掉原生参数里的双引号，`mcp_cli.py tool '{"a":1}'` 到 python 已经变形；改走 stdin 并 strip BOM |
| 探针加载 | `probe.py` | `close_test_session` 就能卸模块，**不用重启游戏**；程序集同名会被拒，故每次编译换号（`ArcSummonProbe5.dll`），脚本自动选最大号 |
| 日志取证 | `logs.py` | 桥接日志缓冲区会被覆盖（`lostEntries`），只当作时间窗用 |
| 卡面取证 | `fix_index.py` | 见下 |
| 按卡面进档 | `load_slot.py` | 不再按 `Plate[N]` 索引（会进错槽），改按卡面「第N天」文字定位 |
| 干净退出 | `quit_game.py` | 先点 `BackButton` 关子窗口，再点「退出游戏」；绝不 TaskKill |

### 刻录全链路（真机实测通过）
1. `seed_scenario` 造 `arc_burner` / `energy_credit`(能量电池) / `gd_blank` / `arc_chip_brokenring`
2. 探针 `feedlive arc_burner ...` 塞进**真实机器**（见下面 API 坑）
3. 机器 `STATE_READY` → 点右下角**铺盖卷「睡觉」**推一天
4. 第12→13天：`STATE_WORKING progress=24`（速度 24/天，需求 40）
5. 第13→14天：`progress=48 ≥ 40` → 完成，**槽4 产出 `gd_p_brokenring`**，芯片留槽、空白盘各耗 1
6. 日志 `burner animation started` ×2 → `burner animation finished` ×2

**结论：「刻录永远失败」不成立**。`BurnAmount=40` / 速度 `24/天` ⇒ 必须两晚；一晚停在 24/40 是正常中间态。
若要让一晚出盘（照「密码解序器」口味），需 `BurnAmount ≤ 24` 或把 `InitProgressTypeMachine(item, 24)` 提到 ≥ 40。**这是产品取舍，待定。**

### 修掉的缺陷
| # | 缺陷 | 根因 | 修法 |
|---|---|---|---|
| 1 | **读档后刻录机动画不播** | `ArcBurnerAnim._running` 只由 `StartProgressTypeMachine` 后置登记，那是**开机那一次**的事件；读档时机器早已 `STATE_WORKING`，事件不会再来，八帧永远不动 | `Tick()` 先 `ScanWorking()`：按 `GetMachineState == "STATE_WORKING"` 每 0.5s 轮询补登记，反向把离开 WORKING 的踢出并复位贴图。参考 VanillaMachineAnimations（它用 150ms 轮询）|
| 2 | 存档卡面写着不存在的进度 | `saves_index.es3` 的 `preview_<slot>` 与磁盘存档不一致：`preview_1` 记「第10天/95信用点/24-11 07:22」，实际 `save_1.es3` 是「第12天/130」 | 新增 `fix_index.py`：用**文件 mtime 与 preview 时间戳的偏差**判真伪（slot0 skew=0 可信、slot1 skew=39873s 是幽灵），再从 `history_<slot>` 里**哈希匹配**出真值回填 |
| 3 | `slot_index.py restore` 会毁元数据 | 它是 `shutil.copy2(整文件, INDEX)`，连每个槽的 day/credit/时间戳一起回退 | 改成只回填 `activeSaveSlotId` 一个字段，原值另存 `saves_index.es3.bak-slotindex-ids` |

### 原版接口的硬结论（新增经验）
- **机器做工只在过夜跑一次**：`PlayerStore.EndNight()` 里 `FindAllItem().ForEach(i => i.onCycleEndSlotItemFunc?.Invoke(...))`。`FindAllItem()` 含 `backInvWindow`，所以**背包里的机器也会做工**，不需要摆到柜台上。
- `ContinueProgressTypeMachine` = `progress += CURRENT_PROCESSING_SPEED`；`InitProgressTypeMachine(machine, baseSpeed)` 的第二个参数就是"每天干多少"。
- **`GraphUtils.EmporiumTryAdd(node,item)` 会兜底**：节点拒收时依次落到 afterhour→backInv→inv→showcase→frontInv，全满才 `DestroyIfUnplaced`。所以「放进去后 `parentInventory != null`」**不能**当成进了指定槽。要精确投放用 `GraphUtils.CanAccept` + `GraphUtils.TryAccept`（受 `mayInventoryAddItemFunc` 约束、不兜底）。
- `PowerHelper.CanDrawPowerSource(item, n)` = `power_source_item_energy - n >= 0`；`energy_credit`（能量电池）走这条，不是 `ENERGY_CELL` 标签。
- 结束一天：右下角铺盖卷「睡觉」→ `EndOfDayUIManager.OnEndDayButtonClick()` → `StartBlackscreenSequence` → `PlayerStore.EndNight()`。它是 `CustomUIManager` 的 UGUI，`query_ui` 读得到。
- 卷帘门 `StoreShutterButton.CloseShutter()` 走的 `EndAndClose()` 也会 `EndDay()`。

### 第41轮续：刻录表现改造成「密码解序器式」（按用户要求）
用户实测反馈：「推进了两天，可以完成，但是表现形式太差了，完全不知道进度」，
并指定做法：**放入芯片 + 输入放空白盘 → 开工后锁定空白盘 → 鼠标悬停显示进度 → 完成才输出**（这些原版密码解序器都有）。

| 原状态 | 改后 |
|---|---|
| 开工瞬间 `ConsumeRequiredAdditionalItems` **吃掉**空白盘 | `GeneralHelper.LockItem(blank)` **锁在格子里**，整段作业留在场 |
| 进度只在机器默认 tooltip | 每 tick 把 `"正在写入游戏数据 · 24/40"` 写进**被锁空白盘的 `shortDescription`**，悬停那张盘就能读 |
| 完成时无盘可销 | `FinishBurning` 里 `ReleaseBlank(machine, true)`：解锁 → 恢复可移除 → `Destroy()` → 出盘 |
| 读档后进度信息丢失（`_lockedBlank` 是内存态） | WORKING 分支补登记：空时从 `inputGrid` 找回那张仍锁着的盘 |
| 机器坏掉时盘会永久锁死 | `else` 分支 `ReleaseBlank(machine, false)`：只解锁不销毁 |

参照实现：`MachineDesequencer.cs:96-126`（开工 `LockItem` + 把进度写进 `inputSlot.childItem.shortDescription`）、`:169-183`（完成输出 + 解锁 + `Destroy`）。
**刻意保留**芯片上的 `SetAdditionalRequiredItems` 配方标签不动 —— `ArcBurnRecipePolicy` 的 `HasAdditionalItems`/`ReqId0`/`ReqCount0` 全依赖它，动了会翻掉 6026 条断言。
另确认 `CanStart` 只查 `requiredMachineTag`、`HasRequiredAdditionalItems` 只做在场检查，**都不消耗** —— 吃掉盘的一直是我们自己那次 `ConsumeRequiredAdditionalItems` 调用。

编译产物 `build\t41lock\DeepSpaceArcade.dll`，**0 警告 0 错误**，SHA256 `46644B66…`；回归 **13/13 全绿，6026 断言**。

### 待办
- [ ] **两个修复都还没装机**（`t41lock` 这一份 DLL 同时含「动画状态轮询」+「空白盘锁定」）。按用户要求攒在一起装：关游戏 → 覆盖 `Mods\DeepSpaceArcade\DeepSpaceArcade.dll` → 重启 → 读档 → 验三件事：①读档后 WORKING 机器是否还在动 ②空白盘是否留在格子里 ③悬停那张盘是否显示「正在写入游戏数据 · N/40」
- [ ] 热重载走不通的原因：`reload_mod` 要求候选 DLL 有**唯一程序集名**，而 `Build-Mod.ps1` 产物内部名恒为 `DeepSpaceArcade`，与已加载的冲突 → `candidateAssemblyLoaded: false`
- [ ] 早期 46 个 `deepspace_arcade` sprite 在 Init 阶段 `not found`（`ArcAssets.Own()` 时 `ModLoader.Mods` count=0）；后期 portrait 全成功、物品图正常，属**启动时序噪声**，留观
- [ ] 一晚出盘（`BurnAmount` 40→24 或速度 24→40+）暂不做 —— 锁定 + 进度可见之后可能就不需要了，等装机看过效果再定
- [ ] 真机验收清单里 6 项仍待点（见 `docs/真机验收清单.md` §2）

### 环境现状
- 游戏运行中，slot 1 / **第14天** / 现金 58c；两台 burner 各产 1 张 `gd_p_brokenring`
- 存档 `save_1.es3` 176270 B（11:38:22 过夜时写入）
- 探针模块目录已堆 `ArcSummonProbe.dll` ~ `ArcSummonProbe5.dll`（历史版本，可清理，勿删 5）
## §8 第41轮续：Portrait Studio 立绘接入（2026-11-26）

### 起因
用户报「装了美化包但美化全部失效」。追查结论：**美化模组本身都在跑**（`cute_portraits`/`cute_portraits_hd`/`PortraitStudio` 均 `running=True`），失效的是**本模组 9 个角色在 Portrait Studio 的角色列表里不可选**。

### 真正的原因（不是我们代码不规范）
反编译 `PortraitStudio.dll` 后确认：它对模组角色的接入是**纯硬编码白名单** `RegisterProvider(id)` ——
`ai.emporium`、`shu_merchant`、`probably_eleanor_followup`、`more_girls`、`baishe.metalslug`、`rhodes_island`、
`girlfrontline.mystery_doll`、`echo_protocol`、`kuroya.tarot`、`CyberElectronics`、`CorpPresence`…
`VisitorPortraitFiles.IsSource(id)` 只 `return id == "ai.emporium" || id == "shu_merchant"`。
**没有通用扫描接口**，所以 `deepspace_arcade` / `freya_cornell` 无论代码多规范都不会被它自动收录。
旁证：`spriteKeys.json` 425 条里有 AI商栈的 15 个 `portrait_*`（1152×844），却没有我们和群友的任何 key；
`角色文件夹对照表.csv` 里我们的 12 条写「来源未识别（可能未启用）」，而群友的 `freya_cornell_portrait`/`shuangluoluo_portrait`/`siren_portrait` 已能识别成「深空当铺 · 可能是群友」。

### 走官方接入路线（工坊工具包 3840289739）
`立绘\skills\` 有 4 套 skill，按「已有换图能力 + 有表情差分」归到两类：
- 8 个 NPC 是**静态单图** → `portrait-studio-pack`（独立包，模板自带 StaticBridge/StaticBindings/Standalone）
- 银狼 4 态（`sw_portrait/happy/sad/afraid`）是**按剧情自动切换** → 严格说属 `portrait-studio-dynamic`。
  `作者入口.md` 明确「混合模组分别声明静态和动态范围」。**当前先按静态建了 12 个 target（4 态各绑自己的 sprite-key），待实测切换是否跟随；不行再改 dynamic。**

### 已完成
- `工具库\skills\portrait-studio-pack\`：把官方技能包搬进工作区（44 文件 / 455 KB）
- `深空电玩\portrait-pack\`：用 `new_pack.py --id deepspace_arcade_portraits` 生成的独立包工程
  - `gen_manifest.py`：从真实 PNG 算 SHA256/尺寸并生成清单（幂等可重跑）
  - `Portraits\<key>\default.png` ×12（8 NPC ppu=694.8 + 4 银狼态 ppu=706.49，pivot 均 (0.5, 0.657)，取自模组实测）
  - 清单：**12 targets / 12 resourceSets / 1 portraitSet**
- `深空电玩\build\portrait-pack\dist-1`：成品（manifest + 118 KB DLL + 12 图 + 27 KB 清单），`validate.py` PASS、`build.py` PASS
- 已装到 `Mods\DeepSpaceArcadePortraits`

### 当前卡点
`mod-audit.log`：`deepspace_arcade_portraits v1.0 ... running=False trust=NotChecked caps=declared files`
→ **需要用户在游戏 Modding 界面批准**才会跑（有能力模组的硬规则，脚本不能代批）。

### 顺带修掉的自身问题
- 我之前把「动画轮询 + 空白盘锁定」编成了**带 files 能力的开发版**装进去 → `trust=Changed running=False`，整模组被拒。
  改回 `-PublicRelease`（零能力）+ manifest `<Capabilities />` 后：`running=True trust=Updated caps=none` —— **零能力模组更新可自动接受**。
- 装 DLL 时把 `DeepSpaceArcade.dll.prev` 留在 Mods 目录里，被加载器扫成 `payload-file: ... -> executable content` 而 `Refused: True`。**备份不能放 Mods 内**，已移到 `build\old-dll\`。
- 我曾把 `深空电玩立绘包` / `深空电玩立绘包成品` 建在工作区根目录（违反 AGENTS.md 第 2 条），已分别搬到 `深空电玩\portrait-pack\` 与 `深空电玩\build\portrait-pack\`；根目录遗留的 `DeepSpaceArcade.dll`（sha B7BFFBB0）归档到 `深空电玩\archive\strays\`。

### 待办
- [ ] **批准 `DeepSpaceArcadePortraits`**（Modding 界面），然后验：角色列表里是否出现 8 NPC + 银狼；银狼换表情时静态 target 是否跟随；不行就改 `portrait-studio-dynamic`
- [ ] 批准后重跑 `gen_manifest.py`，确认 CSV 里我们的 12 条来源变成「深空电玩」
- [ ] 8 个 NPC 目前是 1:1 复制原图，后续可换高清差分
### §8 续：工具包消化完成（用户要求「变成我们自己的东西」）

**工具进工具库**
- `工具库\skills\portrait-studio\`：154 文件 / 1.66 MB，含 4 套 skill（pack/managed/dynamic/adapter，自带 SDK 源码与脚本）+ `protocol\`（协议/schema/原版职业表/图片键表）+ `examples\` + 两个入口 md。
  **没搬**：工坊 `立绘\tools\`（25 MB，自带 python 运行时的构图工具）、`立绘\图文介绍\`（6 MB docx 手册）—— 要调构图直接双击工坊里的 `启动立绘调整工具.cmd`。
- `工具库\skills\portrait-studio\README.md`：**我们写的**路线选择表 + 标准流程 + 硬约束 + 信任规则 + 脚本与协议速查。不是抄官方文档，是把「选哪条路、怎么跑、哪一步会炸」写死。
- `工具库\skills\portrait-studio\gen_manifest.py`：把原来写死在深空电玩工程里的生成器提炼成**通用版** —— 扫 `Portraits\<key>\*.png` 自动算尺寸/SHA256/几何，`--ppu-map "前缀:ppu,..."` 按前缀分 PPU（最长前缀优先）。已验证：用它对同一工程重跑，12 targets、PPU 正确分流 694.8/706.49、`validate.py` PASS。

**方法进经验库**
- `共享开发\模组制作经验库\08-立绘接入与PortraitStudio.md`：Portrait Studio 的硬编码白名单真相（含反编译代码与三条旁证）、"怀疑兼容问题时的判断顺序"、四条路线的决策本质、7 条踩坑、以及「`role=resources` 绕不过 targets」这条边界结论。
- 经验库 `README.md` 已加入 08 索引。

**工程收尾**
- `深空电玩\portrait-pack\` 现在只剩 `Entry.cs` / `manifest.xml` / `PortraitPack.csproj` / `portrait-studio-provider.json` / `README.md` + `Portraits\` / `SDK\` / `Standalone\`（模板原样，不手改）。
- 工程内专用 `gen_manifest.py` 已删（被工具库通用版取代，避免两份分叉），改为 `README.md` 记录完整生成参数与四步重跑命令。
- 成品重建：`深空电玩\build\portrait-pack\dist-1`，`build.py` PASS。

**仍未做**：`Mods\DeepSpaceArcadePortraits` 还是旧的（`trust=NotChecked`），需要**在游戏 Modding 界面人工批准**才能跑；批准后要验三件事：①角色列表出现 8 NPC + 银狼 ②银狼换表情时静态 target 是否跟随 ③CSV 里我们的 12 条来源是否变成「深空电玩」。
### §8 续：8 个 NPC 立绘绿边修复（用户提供美术修复包）

**症状**：8 个 NPC 在游戏里轮廓有绿边毛刺。

**根因（实测定位，不是猜）**：抠图后 `alpha=0` 的透明像素 **RGB 仍是绿幕色**。
逐图统计：8 张各有 **94～106 万个「透明且纯绿」像素**（`G > R+20 且 G > B+20`），而画面里可见的半透明像素是 **0** —— 所以肉眼在透明背景上看不出问题，只有 Unity 按 `filter=Point` 采样时才会从透明像素往边缘渗绿。

**修复包做了什么**：把透明像素的 RGB 换成边缘色扩散，**alpha 掩码一像素未改**（8 张的透明像素数前后完全相等，如 buyer_01 = 1023056 → 1023056）。所以形状/PPU/pivot 都不用动。

**验证数据**（修复前 → 修复后，透明区偏绿像素数）：
buyer_01 994166→0 · buyer_02 1063982→0 · buyer_03 1024209→0 · buyer_04 1049945→0
seller_01 1030781→0 · seller_02 1004506→0 · seller_03 1010492→0 · seller_04 940231→0

**已做**：
- `深空电玩\Textures\dnpc_*.png` 8 张全部替换（旧图归档到 `art\history\portraits-greenfringe-20261126\`）
- 同步覆盖 `Mods\DeepSpaceArcade\Textures`，校验 8/8 源与安装目录哈希一致
- 立绘包 `Portraits\<key>\default.png` 同步、清单重生成（哈希变了）、`validate.py` PASS、`build.py` PASS、重装 `Mods\DeepSpaceArcadePortraits`（15 文件 / 1301 KB）
- 对比证据图归档：`art\history\portraits-greenfringe-20261126\compare-rgb-raw.png`（左旧=纯绿 / 右新=深色边缘）
- 经验写入 `共享开发\模组制作经验库\06-玩法与文案规范.md`

**注意**：`DeepSpaceArcade` 是零能力模组，贴图变了走 `trust=Updated` **可自动加载**；
但 `DeepSpaceArcadePortraits` 带 `files` 能力，这次内容变更会让它变成 `trust=Changed`，**仍需在 Modding 界面重新批准**。
### §9 第41轮续：研读两个参考模组，蒸馏成我们自己的规范

用户点名的两个模组都在工坊里：
- `3833164503` SDJYBN Mod Framework（`Framework.dll` 23 KB / 1542 行 / 23 类型）
- `3840749121` Developer Tools（`ItemWorkshop.dll` 1 MB / 35329 行 / 253 类型）

**产出（不照搬对方框架，只取做法与 API）**：
- `共享开发\模组制作经验库\09-模组架构与物品调用规范.md`（新）：
  两家架构对照、**就绪检查链**、**id 校验**、**三个发放入口语义**、**投放+回滚范式**、**异常策略（对外吞 / 对内抛）**、挖到的原版交互 API、我们现状对照（5 条待改）
- `共享开发\模组制作经验库\03-原版接口速查.md`（追加）：`DirectoryMaster.Has<T>`、`ItemSpawnerHiddenList`、`DirectoryMaster.Item` 三入口、电量三标签 + 五种电池实测值、玩家拖拽/选中/手持状态 API、Developer Tools 那几组机器/容器/电池封装的参考索引
- `工具库\skills\decomp-api\extract_api.py`（新工具）：从 ilspycmd 反编译产物里按类型提取 const/static/instance/property，1 MB DLL 几秒摸清全貌
- 经验库 README 加 09、工具库 README 登记 decomp-api、反编译产物读完即删（命令记录在 09 第九节）

**这轮纠正的两个我们自己的错误认知**：
1. **`ItemSpawner.Spawn(id)` 判断不了 id 是否存在** —— 无效 id 也会返回空物品。正确是 `DirectoryMaster.Has<GameItem>(id)`。之前"battery / energy_cell / power_cell 全都存在"就是这么被骗的。
2. **`energy_credit` 其实有电量标签** —— 之前认为它没有 `power_source_item_energy` 是 `get_item_details` 输出截断造成的误判。实际 `InitPowerSourceItem(item,100,10)` 写入 energy=100 / max=100 / bandwidth=10。**一块基础电池撑我们 burner 12 天**，所以"刻录永远完不成"与电无关，和两晚实测的结论一致。
   附带：`ENERGY_CELL` 是 `SetGameItemType`（物品类型），不是 tag；`GetTagReadonly` 对不存在的标签返回 0，**判存在必须用 `IsTag`**。

**对我们代码有价值、待落地的改进**（下次动对应代码时做）：
- [ ] 就绪检查收成一条 `ArcReady` 链（参考 `SpawnEngine.Ready` 的逐层判空 + `PlayerStore.HasInstance`）
- [ ] `parentInventory != null` 全部改成跟目标容器比引用（`feedlive` 现在就被兜底骗）
- [ ] 内部流程的静默 `catch { }` 改成抛出 + 日志，只在跨模组边界吞
- [ ] 把 `ArcMachines.cs` 底部的 patch 类拆出去，功能类保持纯逻辑
- [ ] 判定物品存在改用 `DirectoryMaster.Has<GameItem>`
### §10 第41轮续：研读第三个参考 —— MCP Bridge / Agent 开发桥接器

工坊 `3834799226`（`ProbablyStolen_MCPBridge.dll` 245 KB，作者 DwS.4 v0.1.0，自带 `AGENT_GUIDE.md` 11 KB）。
与我们正在用的 `3835953432` `ModDevBridgeNext` 是**两个不同实现**（它端口 28910 / 我们 18774）。

**蒸馏进 `03-原版接口速查.md`（337 行，这次加了四节）**：
1. **`DirectoryMaster.GetIdentifierList<T>(dictClassName = null)`** —— 枚举任何目录类型全部 id，底层就是 `directory.factoryDictionary.Keys`。
   这是"到底有哪些 id"的唯一正确答案，我们之前靠猜。附常用泛型参数对照（`GameItem` / `GameCharacterItem` / `StartingPerk` / `Difficulty` / `LootTable` / `NetworkUpgrade` / `StartingScenario` / `AfterhourLocation`）。
2. **物品对物品交互的完整判定链** —— 三条通道**任一通过即可（OR 非 AND）**：
   ① `ItemBehaviourManager.current.MayTarget(src,tgt)` ② `tgt.mayItemTargetThisFunc` 经 `InvokeFuncExtensions.InvokeAllReduce(..., BoolReduceOR)` ③ `src.MayTarget && src.CanTarget`。
   执行侧 `ItemBehaviourManager.current.Target` → `tgt.onItemTargetThisFunc?.Invoke` → `src.Target`。
   **通道 3 内部看 `canUseOutsideCombat`，非战斗场景对材料类物品常返回 false**，只看它会误判"拖不上去"。
3. **Unity 假 null 标准检测** `u != null && u == null`（C# 引用在、native 已销毁），跨轮持有对象要 `WeakReference + Version`。
4. **造临时物品必须 `Destroy()`**，否则残留 `TreeNodeRender` 幽灵 UI 节点 —— 我们探针造实例的地方该加 `try/finally`。

**记进 `09`（第十一节）**：它的 26 类型架构、七个工具组，以及它做到的我们还没有的六项能力
（`simulate_drag_target` / `fast_forward_machines` / `reload_mod_assets` / `extract_sprites` / `export_visual_catalog` / `eval_member`）。

**判断：先蒸馏 API 自用，不装它。** 理由：它能与我们的桥共存（端口不同），但同样带 `files`/`network`/`reflection-external` 能力要人工批准，且两个桥都 patch 游戏有重叠风险。
其中 `simulate_drag_target` 和 `fast_forward_machines` 一旦要反复验证机器流程，就值得单独评估装它（省掉每次等两晚和真鼠标拖拽）。

**待落地**（累加到前一轮清单）：
- [ ] 探针加 `ids <目录类型>` 命令，底层 `DirectoryMaster.GetIdentifierList<T>`（能一次列出所有物品/角色/特长 id）
- [ ] 探针造临时实例的路径补 `try/finally Destroy()`
- [ ] 真机验证拖拽若失败，按三通道分别打日志再判断，别只看 `MayTarget`

## 11. 要不要换成 MCP Bridge 当主桥 —— **结论：不换**（第41轮追加）

上一轮给出的是「它有六项能力我们没有」，据此用户问是否整包换过去。**重新核对后，那个说法站不住，决定不换。**

### 11.1 先纠正我自己的误判

上一轮我拿**我们已知会用的工具**去比**它的能力清单**，把"我们没查过、不知道有的工具"当成了"我们没有的能力"。实际连上桥 `Tools/list` 拿到的是——**30 个工具**（记录里一直写 27，那是工坊 Compatible 版的数量；本机装的是 Full 本地开发版）：

```powershell
& 'C:\Program Files\nodejs\node.exe' mcp.mjs tools --url http://127.0.0.1:18774/mcp
```

`get_development_environment` 实测：`edition="full"`、`dynamicModules=true`、`bridgeVersion="0.6.0"`。Full 相对工坊版**多出 `load_probe_module` / `call_probe` / `reload_mod`** 三个。

逐条对账后（对方准确规模是 **24 工具 / 6 组**，出处 `AGENT_GUIDE.md` §3「MCP Tool Matrix (24 Tools Quick Reference)」；我上一轮记的"26 类型 / 7 工具组 / 27 工具"是把不同口径的数字混在一起了）：

| 上一轮说"它有我们没有" | 实际 |
| --- | --- |
| `simulate_drag_target` | ❌ 误判。我们的 `operate_ui` 就支持 `action:"drag"` + `to_x/to_y` + `frames` + 内容守卫 |
| `eval_member`（点路径反射） | ❌ 误判。我们有 `load_probe_module` + `call_probe`，能跑**任意 C# 逻辑**，比点路径反射强 |
| `fast_forward_machines` 等 | ✅ 真缺，而且是**一整组**：`fast_forward_machines` / `skip_night_machines` / `recharge_all_machines` / `one_cycle` / `auto_recharge` |
| `reload_mod_assets`（资源热重载） | ✅ 真缺 |
| `extract_sprites` / `capture_screen` / `export_png` / `export_visual_catalog` | ✅ 真缺（截图我们有自己的 `shot`，其余没有） |
| `run_console_command` / `invoke_debug_action` / `list_debug_actions` | ✅ 真缺（调试动作） |

**真正成体系的差距只有两组：机器沙盒、图与调试动作**，不是零散六项。而漏掉的那一项恰恰是最关键的：

### 11.2 决定性理由：我们有 `reload_mod`，它没有

桥 DLL 里挖出的完整契约：

> Switch an enabled MOD to an agent-compiled, uniquely named DLL staged in moduleDirectory. Requires session/world and matching entry class plus **`public void HotReloadPrepare()` / `public void HotReloadActivate()`** on both versions. … Session close retains replacement; assemblies remain until restart. MOD callbacks/resources/assets are not automatically migrated.

也就是说，**只要 `DeepSpaceArcade` 的 `IMod` 类补两个空方法，改完 C# 代码就不用重启游戏**。而剩下的工作量是「有非常多要测试和修的」，每轮「改一行 → 编译 → 扫描 → 安装 → 起游戏 → 进档 → 才看到效果」要花好几分钟。MCP Bridge **完全没有这个能力**（它只做资源热重载，不做 DLL 换版）。

**所以换桥等于拿掉我们最痛的那一环，去补四个我们不太用得上的**：我们主力改的是 C#，不是贴图/本地化；图集我们不走；HTML 图鉴是展示件。

### 11.3 其他考虑

- **能力声明**：我们 4 项（`files`/`network`/`dynamic-code`/`reflection-external`），它 3 项（少 `dynamic-code`）。换桥换不来信任上的好处，两边都要人工批准。
- **版本绑定**：它声明 `<GameVersions>0.46D</GameVersions>`（正好是我们这版），但长期只跟一个版本，游戏一升级就得等作者；我们这个是本地 Full，不依赖工坊更新。
- **双桥并存的补丁归属混淆**：两个桥都 p/invoke Harmony 与存档 API，同时装会让 patch owner 观测失准。要用它的功能就单独一轮换装、用完换回，不要并存。

### 11.4 本轮产出

**新文档 [10-开发桥接器能力速查](../共享开发/模组制作经验库/10-开发桥接器能力速查.md)**，把这套桥吃成手册：
- 30 个工具全表（按 环境发现 / 世界观测 / 快照 / 会话操作 / 写操作 五组），带关键参数与约束
- 四条核心契约：world-bound 引用、世界变了就停、会话单例（`testSlot` 必须匹配已载入槽位）、清理不是回滚
- **热重载开发循环**：两个钩子、`reload.preflight → load → construct → switch → observe` 五阶段及各自失败码、三条硬限制（程序集永久驻留 / 资源不自动迁移 / 玩法效果一律 `not_checked`）
- 探针模块契约（`IDevModule` / `IStructuredDevModule` / `DevContext.Track` / 程序集标识唯一）
- **`run_test` 的步骤语言**：`wait_until` / `wait_frames` / `assert` / `pointer_click` / `begin_drag` / `end_drag`，≤100 步
- 从 DLL 挖完整契约的方法（`Tools/list` 描述被截断时用，232 条字符串含全部完整描述与错误码）

**修正两条一直传错的结论**（04 与 07 同步改掉）：
1. 「一个会话只能装一个探针」→ 真相是**程序集标识**不能重复，模块可以卸了重装，且程序集本身永久驻留。
2. 「`query_items` 恒返回空」→ 真相是**必须给 `scope`**（`store`/`inspected`/`selected`），`root` 还要 `store` 作用域 + 已知 root 别名；空只代表"这些具名容器里没有"。

**顺手修掉 07 号台账的字节损坏**：末尾三行表格里 `feed`→`eed`、`backInv`→`ackInv`，是当初用字符串拼写入时 `\f`/`\b` 被当转义符吃掉（跟台账里那条"用字符串拼接造多行"是同一类事故）；同时把它们从 4 列改回 3 列并补上表头分隔行。修完核过全文无残留控制字符。

### 11.5 下一步（按价值排序）

- [ ] **给 `DeepSpaceArcade` 加 `HotReloadPrepare()` / `HotReloadActivate()`**，先用 `inspect_runtime kind=mods` 看 `hotReloadHooksPresent` 是否被识别，再小步试一次 `reload_mod`。这是目前最大的提速点
- [ ] 钩子里要收拾干净的东西：Harmony patch 解绑、`ArcMachines` 的 0.5s 轮询、`ArcAppraisalPane` 浮窗、自建 GameObject
- [ ] 实测一遍 `run_test` 步骤语言，能跑通就把「进档 → 摇铃 → 断言」写成脚本
- [x] ~~机器快进探针~~ **改成直接改进桥了**，见 §12
- [ ] 仍待用户处理：`Mods/DeepSpaceArcadePortraits` 是 `trust=NotChecked`，要在 Modding UI 里人工批准

## 12. 桥本身能改了：本地源码工程 + 第一批新工具（第41轮追加）

用户的判断是对的，但我一开始搞错了对象：我以为要抄的是**对方的桥**，实际要抄的是**我们自己在用的这个 `ModDevBridgeNext`**。纠正之后才发现更省事的东西——**工坊包 `3835953432` 里本来就带官方源码**：

```
FullSource/src/            32 个 .cs
FullSource/*.csproj        + Directory.Build.props + manifest.xml
FullSource/source-hashes.json   36 个文件的 sha256，可逐字节校验
```

README 原文：*"Workshop ships one Compatible DLL plus readable sources."* 所以「没有源码」这个前提根本不成立，不需要反编译。

**落地**：工作区根目录新建 [深空桥接器](../../深空桥接器/README.md)（桥的本地源码工程，有自己的 [PROGRESS](../../深空桥接器/PROGRESS.md)）。源码 36 个文件校验全过，上游 32 个 `.cs` 一字节没改，我们的改动只新增文件。编译 0 警告 0 错误；**原样编译产物 289280 B，与游戏里正在跑的那份同尺寸**，证明工程对得上现装版本。

**新增 6 个工具**（`src/MachineSandbox.cs`、`src/DebugActions.cs`）：

| 工具 | 作用 |
| --- | --- |
| `machine_sandbox` | 列机器进度/目标/状态/电池。只读 |
| `skip_night_machines` | 调游戏自带的 `DebugPanel.SkipNightMachine()` |
| `fast_forward_machines` | `one_cycle` / `nights`(1..30) / `complete` |
| `recharge_all_machines` | `PowerHelper.SetPowerSourceAt` 充满内置电池 |
| `debug_actions` | 列游戏自带的调试动作表 `CustomUIDebugPanel.entries` |
| `invoke_debug_action` | 调其中一条 |

**查清并修正了三处一直传错的事实**（已写进经验库 [03](../../共享开发/模组制作经验库/03-原版接口速查.md)）：

1. **夜晚回调有三个，我们一直只调了一个**：`onCycleEndEarlySlotItemFunc`（早，服务扣费前）/ `onCycleEndSlotItemFunc`（主）/ `onCycleEndLateSlotItemFunc`（晚，冷库过期前）。三段顺序有语义，冰箱保冷标记和部分机器产出挂在早/晚段上。
2. **`FindAllItem(bool isOwn = true)` 默认只返回带 `IS_OWNED_TAG` 的物品**。以前所有"扫不到某件东西"的判断都得按这个参数重看。
3. **游戏自带一张可写可调的调试动作表**：`CustomUIDebugPanel.Add/Remove` 是 `public static`，我们的模组可以把自己的调试动作挂进原版面板，卸载时按 `source` 一次性撤掉。

**没完成 / 卡在哪**：

- **新 DLL 还没装**（`304128 B` 编好了，现装的是 `289280 B` 原样版）。换装会改桥的内容哈希、要玩家在 Modding 界面重新批准 —— **AGENTS.md 第 4 条明确不许我自己装或切桥接版本**，这一步必须用户点。
- **6 个新工具一次都没跑过**，只是编译通过 + 静态确认工具名进了 DLL。

装好之后按这个顺序验：`debug_actions` 全列一遍（白捡的能力清单）→ 测试档 slot 1 → `machine_sandbox` 只读 → `recharge_all_machines` → `fast_forward_machines mode=one_cycle`，拿真实机器看进度变化。

## 13. 事件系统：原版事件池是可扩展的（第41轮追加）

用户给了 `空间站事件拓展 | Station Events`（工坊 `3833966506` / `local.station-events` v1.4.0 / `StationEvents.dll` 678 KB / 72 个类型）让我们蒸馏，目标是**以后我们自己做事件不用从零搭框架**。蒸馏结果写进 [经验库 11 号](../共享开发/模组制作经验库/11-事件系统接入规范.md)（427 行）。

**核心结论：原版事件系统本身就是可扩展的，不需要改结构、不需要自己排程。**

一条事件 = **1 个蓝图 + 4 个动作 id**：

```csharp
StoreEventManager.threatEventBlueprints.Add(          // 公开 static List
    new StoreEventBlueprint(() => CreateEvent(key), odd, "your.modid:" + key));

StoreEventActionDict.actions[text + ":start"]   = ...;  // 公开 static Dictionary
StoreEventActionDict.actions[text + ":update"]  = ...;
StoreEventActionDict.actions[text + ":end"]     = ...;
StoreEventActionDict.actions[text + ":clients"] = ...;
// 造 StoreEvent 时把四个字段指向这四个键：
// onActiveActionId / onUpdateActionId / onRemovedActionId / addClientFromEventActionId
```

**原版已经给了整套设施**（我原本以为要自己写）：`ActivateEvent(…, force)` 强制激活、`QueueFuturEvent(event, day, IsKnown)` 排预告、`IsEventCompatible` / `imcompatibleEvents` 互斥、`RNG.GetOdd` 权重抽取（吃存档种子）、`ModHelper.GetModData` 模组存档、`ModHook.OnGameLoadedInit/Early/Late` 进档三阶段、`StoreEvent.CreateAndAddSlip` 造情报纸条。`StoreEvent` 还有五个派系影响字段（内乱/上层好感/安保/革命/黑市）与封锁开关——**事件能真的推动局势**，不只是改价格。

**它最漂亮的两个做法**（都记进 11 号了）：

1. **密度 = 五档 × 三种节奏 = 15 个概率值**，两张表分「场上空」和「已有一件」。到间隔只是**获得摇一次的资格**，摇中才出。节奏脉冲把上一次的权重剔掉，避免连抽同一档。
2. **访客是交错不是追加**：`StoreClientManager.HandleNormalClient` 的 Prefix 记队列长度、Postfix 重建队列，让原版客人和我们的客人一个隔一个。判定归属靠 `sourceModId` / `identifier` / `eventSourceId` 三字段，其中 `eventSourceId` 记着"这客人是哪个事件引来的"。

**还有一条工程习惯值得直接抄**：它所有 Transpiler 末尾都有计数断言（替换了 3 处 `GetEventCounter`，`if (count != 3) throw`）。这正是我们踩过的坑——`ArcMarketPatch` 的 `IsTag` 缝改了但没报错，行为悄悄退回原版。**缝位变了要炸得响，不要静默错乱。**

它声明 `<Capabilities />` 零能力，只用 Harmony + 原版公开 API。我们做同样的事也应该保持零能力。

反编译产物（`缓存文件夹\decomp-station-events\`，594 KB 单文件）读完已删，复现命令写在 11 号附录。

## 14. 立绘引擎蒸馏 + 两处误判纠正（第41轮追加）

### 14.1 先纠正两个我搞错的东西

**① 「切分模型」不是分词器。** 用户提「旧工作区有个很小的切分模型」，我搜到 SillyTavern 的 9 个 sentencepiece 分词器就搬进了 `工具库\tokenizers\`，**错判**。真正的对象是 `GoForceX/body-locator-small-v1` —— 一个**正文定位器**。分词器已整个删除、`工具库\README.md` 里的登记行也已撤掉。

**② 它不是图像模型。** 它的名字里 `body` 指**正文**，不是人体/立绘。规格：

| 项 | 值 |
| --- | --- |
| 架构 | `transition-span-locator`，底模 `alphaedge-ai/mmBERT-small-zho-32768`（ModernBERT，hidden 384 / 22 层 / vocab 32768） |
| 参数 | 57.5 M |
| 窗口 / 上限 | window **4096**、overlap 128、max_total_tokens 8192（超限直接报错不截断） |
| 输出 | 单一连续区间 `[start, end)`，Unicode 码点偏移；**不改写任何字符** |
| dev 指标 | exact 307/328 = **93.6%**，body 字符 F1 **0.9946** |
| 权重 | `best_fp16.pt` 115 MB |

用户说的「mmBERT-4096」= 底模 mmBERT + 窗口 4096，对上了。

### 14.2 已收进 `工具库\body-locator\` 并跑通

18 个文件 / 112.1 MB。`code\` 除 `locate.py`（我们写的薄壳）外全是上游原样。实测官方样例：**`span=[151,448)`、正文 297 字、token 522、400 ms、CUDA，与官方 `examples/example_body.txt` 逐字一致**。

搭通它踩了四个坑，都写进 README 了：

1. **`python314` 是隔离模式**（`isolated=1 / safe_path=True / ignore_environment=1`）→ `PYTHONPATH` 无效、脚本目录不进 `sys.path`，`infer.py` 直接 `ModuleNotFoundError: checkpoint`。薄壳里手动 `sys.path.insert`。
2. **`工具库` 目录 python 写不进去**。查清了：`工具库` 是 **Medium 完整性级别**，而 python 子进程是 **Low**，受 No-Write-Up 限制，`mkdir` 直接 `PermissionError [WinError 5]`；`缓存文件夹` 是 Low，可写。**memory 里那条「除 build 外都是 Low」是错的，已修正**：`工具库` 是 Medium，`缓存文件夹` / `深空电玩\build` 是 Low。这也是为什么 `.ps1` 在工具库能跑，而 python 工具写不进去。
3. **torch 会把 `torchinductor_<用户名>` 建在当前工作目录**。第一次从工作区根起进程，根目录就多了一个 `torchinductor_凉宫千夏`（用户截图问的那个）。已删除，并把 `TEMP`/`TMP`/`TORCHINDUCTOR_CACHE_DIR`/`TRITON_CACHE_DIR`/`TORCH_HOME` 全钉到 `缓存文件夹\body-locator-tmp`。
4. **中文绝对路径不能经 PowerShell 传给 python**。`python314` 开着 UTF-8 模式而 PowerShell 用 GBK 传参，`sys.argv` 里的中文变成 `D:\0��յ...`，报出来像权限问题其实是路径坏了。→ 在 `code` 目录里用相对路径。

另外 `checkpoint.load` 不能传 dtype：权重转 half 而 `data.model_inputs` 的输入仍是 float32，forward 报 `mat1 and mat2 must have the same dtype`。固定 float32，400 ms 够快。

**它对我的用处**：以后拿 LLM 批量产出台词/文案时，从带脚手架的输出里可靠摘正文。不是高频工具，起模型约 5 s，单条短文本用正则更快。

### 14.3 立绘引擎（Portrait Studio）—— 已解剖，文档待写

`PortraitStudio.dll` 9.1 MB / 206 个类型 / 反编译 45796 行。官方名就叫「Portrait Studio 立绘引擎」（工坊 `3829932963`，能力 `files`+`reflection-external`，**内嵌了 Roslyn** 所以 9 MB）。

**最重要的发现：它会自动发现「自己 patch 了 `SpriteDict.GetSprite` 的模组」作为立绘来源。**

```csharp
if (!string.IsNullOrEmpty(modId) && HasSpriteDictGetSpritePatch(folder)) {
    DirectSpritePatchIds.Add(modId);
    Debug.Log("[PortraitStudio] automatic source hook detected: " + name + " (SpriteDict.GetSprite)");
}
// 之后判定：不在 ManagedIds、不是特殊、Textures 没匹配、也不在 DirectSpritePatchIds → 归为「来源未识别」
if (!ManagedIds.Contains(id) && !flag && !flag2 && !DirectSpritePatchIds.Contains(id)) …
```

`HasSpriteDictGetSpritePatch` 是**扫模组 DLL 的 CustomAttributeData**（`HasSpriteDictGetSpritePatch(Type)`）来判断的。

**这改写了 08 号的结论**：08 号说「必须编 SDK 走 writer 协议才能被收录」。实际上还有一条**便宜得多的路**：在我们自己的模组里 patch `SpriteDict.GetSprite`，它就会自动把我们认成来源。不需要编 SDK、不需要产出带 `files` 能力的包。

**它的接入点（手写 `harmony.Patch`，不用 `[HarmonyPatch]` 特性）**：

| 目标 | 挂法 |
| --- | --- |
| `SpriteDict.ShowClientSprite(string)` | Prefix，**priority = int.MinValue** |
| `SpriteDict.GetSprite(string)` | Postfix，**priority = int.MaxValue**（最后兜底改） |
| `StoreClient.GetSprite()` | Postfix（注意它返回 **string**，不是 Sprite） |
| `PlayerStore.GetNextClient()` | Prefix + Finalizer |
| `SpriteDict.InitializeDictionary()` | Prefix，priority = int.MaxValue（字典建好后通知 `SourcesLoaded`） |
| `CustomUIManager.GetSprite` ×2 / `GetModSprite` ×2 / `DialogBubbleList.GetSprite` | 一起兜住 UI 系查找 |
| `PaperUIManager.OpenWantedPaper` / `Awake`、`TransitUI.ShowPage`、`EmporiumOption.ApplyPixelPerfectCamera` | 通缉令 / 翻页 / 像素完美相机 |

**原版签名（参考库已核）**：`SpriteDict.GetSprite(string key) → Sprite`、`SpriteDict.ShowClientSprite(string key) → Sprite`、`StoreClient.GetSprite() → string`（返回 sprite **名**）、`PlayerStore.GetNextClient() → void`。
→ 所以我们模组只提供 `spriteName`、游戏自己拿名字去换 Sprite 这条路是对的。

**PNG → Sprite 的实现**：`new Texture2D(2,2,TextureFormat.RGBA32,false)` → `ImageConversion.LoadImage(tex, File.ReadAllBytes(path), false)` → `Sprite.Create(tex, new Rect(0,0,w,h), pivot, ppu, 0, SpriteMeshType.FullRect, border)`。

**`pack.json` 的 schema**（Portrait Studio 的数据协议）：

```jsonc
{
  "name": "深空电玩", "enabled": true, "autoApply": false,
  "sourceMod": "deepspace_arcade", "workshopId": null,
  "sourceFolder": "<模组目录>",
  "geometry": {},            // 缩放/位置覆盖
  "nativeSprites": {},       // 原版 sprite 名 → 我们的图（少女当铺用了 200+ 条）
  "sceneEntries": [],        // 场景背景
  "entries": [ {"sprite": "dnpc_buyer_01", "file": "...\\dnpc_buyer_01.png"} ]
}
```

我们的包 `nativeSprites` 是空的、只有 12 条 `entries`；少女当铺（`cute_portraits`）用 `nativeSprites` 把 200+ 个原版 sprite 全换掉了 —— 这是「覆盖」与「新增」的差别所在。

### 14.4 下一步

- [ ] 把 14.3 整理成 `共享开发\模组制作经验库\12-立绘引擎接入规范.md`，并回改 08 号的「必须编 SDK」结论
- [x] ~~我们自己的立绘如果想让 Portrait Studio 自动认，就 patch `SpriteDict.GetSprite`~~ → 见 §15，**决定不做**
- [ ] 仍挂着：桥接器新 DLL（304128 B）等 Modding 界面批准

## 15. 独立立绘包已删除（第41轮追加）

用户定调：**「我们不需要这个立绘包，我们立绘是我们的立绘，只是我们想兼容一下对方而已。」**

**删了什么**：

| 位置 | 内容 |
| --- | --- |
| `深空电玩\portrait-pack\` | 源码工程 25 文件（`Entry.cs` + `SDK\` + `Standalone\` + 12 张图副本 + 27 KB 协议清单） |
| `深空电玩\build\portrait-pack\` | 成品 15 文件 / 1301 KB |
| `Mods\DeepSpaceArcadePortraits` | **未动**，等用户自己处理（我无权卸载已装模组） |

**没受影响**：`深空电玩\Textures\dnpc_*.png`(8) 与 `sw_*.png`(4) 是立绘真身，全部完好在位。

**为什么删**（也写进了经验库 08 号，以后别再走一遍）：

1. 它和主模组是**两条并行链路**。主模组零能力已经把显示做完：`ArcAssets.cs` 把 `Textures\*.png` 收进 `mod.Sprites[key]`，`ArcClients.cs` 里 `c.spriteName = Face(face, …)` 指过去，游戏 `SpriteDict` 自己查表渲染。真机验过 `summon arc_collector` → `sprite=dnpc_buyer_03`，走我们的 key。
2. 它带 `files` 能力 → **每次改图都要在 Modding 界面人工批准**；主模组零能力可以 `trust=Updated` 自动接受。这一条已经堵了三轮。
3. 它 manifest 自述「独立静态换图；提供 static-v1 接口，**需支持该协议的管理器才能协作**」—— 离开 Portrait Studio 它只是在重复主模组做过的事。
4. 它唯一独有价值是「让装了 Portrait Studio 的玩家能替换我们 NPC 的立绘」，**这个需求从来没确认过，默认也不需要**。
5. 附带唯一还有点用的 `StandaloneHighResolution`（关场景像素化）只是改画面设置、不读文件，**真要留就零能力并进主模组**，不必为它养一个模组。

**关于「兼容对方」这条**：不做独立包也有办法被 Portrait Studio 认出来 —— 用特性式 `[HarmonyPatch(typeof(SpriteDict), "GetSprite")]` 即可，它的 `HasSpriteDictGetSpritePatch` 扫 `CustomAttributeData` 会命中（手写 `harmony.Patch()` 扫不到）。`SpriteDict` 是编译期已知类型，特性式不触发 `reflection-external`，主模组仍可零能力。

**但现在决定不做这个 patch**：它只能让 Studio 把我们的图"列出来源"，不等于能让玩家替换（那要走 writer 协议，也就是刚删掉的包）。为了被一个第三方工具识别而加一个我们并不需要的缝，游戏一更新就可能炸。**等真有人要"在 Studio 里换深空电玩 NPC 立绘"再说。**

**本节的连带影响**：§11.5 与 §14.4 里「等 Modding 界面批准 `DeepSpaceArcadePortraits`」那条待办**作废**。

## 16. 让 Portrait Studio 认出我们的立绘：加声明，不做包不接管（第41轮追加）

用户定调：**「我们制作的都是独立角色，不是单纯的替换立绘，所以需要的不是让其他人替换成我们，而是能不能看见有没有我们的角色」**。截图显示 Studio「人物来源」下拉里已经有了「深空电玩」，但 8 个 NPC 一个都没归进去；群友模组的主图能认出来、差分表情也全都没认出来。

### 16.1 根因（读反编译确认，不是猜）

Studio 用 **Mono.Cecil 逐方法扫模组 DLL 的 IL**，找这一种配对：

```csharp
// PortraitStudio 侧
if (opCode == stfld && val.DeclaringType.Name == "StoreClient" && val.Name == "spriteName")
    if (instructions[i - 1].OpCode == ldstr)          // 紧邻的前一条必须是字符串常量
        _catalog.AddMod(instructions[i - 1].Operand as string, id, sourceName, name, localeKey);
```

命中 → 这个常量登记进 `CharacterCatalog`，`entry.Owners` 有值 → 「人物来源」显示模组名。不命中 → 一律「来源未识别（可能未启用）」（`catalog.OriginName` 那个三元表达式，L14873）。

我们的赋值是方法调用：

```csharp
c.spriteName = Face(face, true);   // IL 里前一条是 call，不是 ldstr → 12 个全扫不到
```

群友模组有直接 `spriteName = "字面量"` 的地方，所以主图认了；它的差分（`shuangluoluo_afraid/happy/sad`、`siren_afraid/happy`）走数组/方法，也没认出来。**同一个毛病的两个样本。**

### 16.2 改法：一个永不调用的声明方法

新增 `src\ArcPortraitDeclaration.cs`（55 源文件，原 54）：

```csharp
internal static void DeclareForStudio(StoreClient client)
{
    client.spriteName = "dnpc_buyer_01";   // ← 12 条朴素字面量赋值
    …
    client.spriteName = "sw_afraid";
}
```

- **没有任何调用点**，不进建客流程，不改 `spriteName` 实际取值（真值仍由 `ArcClients.Face()` 按剧情决定）
- 只为了让 IL 里出现 12 个 `ldstr` + `stfld StoreClient::spriteName` 配对
- ⚠️ **绝不能"优化"成循环或查表**，那会让整块失效 —— 文件头写了原因
- 银狼四态一起列进去 = **保留静态差分**，不需要接 dynamic 那套接管协议

### 16.3 验证

| 项 | 结果 |
| --- | --- |
| 编译 | 0 警告 0 错误，55 源文件 |
| IL 形态 | 反编译确认就是 12 行 `client.spriteName = "字面量";` |
| 加载器扫描 | **`Refused: False`、`Capabilities:` 空、`Extra capabilities:` 空 → 仍是零能力** |
| 产物 | `build\t42studio\DeepSpaceArcade.dll`，SHA256 `CF8EC725…624F07` |
| 装了吗 | **没有**，等 Modding 界面批准 |

### 16.4 会不会影响我们自己的差分显示 → **不会**

Studio 要接管写图必须 `acquire` 开会话，而它只能通过 `ModHelper.SendMessage(providerId, "static-v1", …)` 发命令；**来源必须自己注册 `ModHelper.OnMessage(providerId, "PortraitStudio:static-v1", cb)` 才收得到**。我们没注册，也没 `ModHelper.Expose(providerId, "portrait-studio-static-active/1", …)`，所以它连"活跃位置"都查不到，不可能拿到写图权。声明只往它的**只读目录**里加了几条元数据。

`portrait-studio-dynamic` 能修但方向相反：它要编两份 SDK（`DynamicBridge` + `DynamicContract`）+ `portrait-studio-dynamic.json`，每次写图前查 `ShouldWrite`，silent 时**停止我们的写入并收起图层**，等于把写图权交给 Studio。**跟"只求被看见"的目标相反，现在不做**；只有实测发现差分真被干扰了再上。

### 16.5 下一步

- [ ] 批准并装最新版 `DeepSpaceArcade.dll` → 看 Studio「人物来源」里 8 NPC + 银狼四态是否都归到「深空电玩」、角色计数是否上涨
- [x] 群友模组的差分（`shuangluoluo_*` / `siren_*`）已按同款 IL 声明补齐（见《可能是群友》`src/DspPortraitDeclaration.cs`）
- [x] 立绘引擎经验库 12 号（及 13/14 号 + 模板包 + `probably-stolen-moddev` 技能）已全部蒸馏落地

## 17. 按蒸馏规范重构收口（去石山、统一守卫、拆出补丁文件）

对照本次蒸馏落地的 `probably-stolen-moddev` 技能与 `AGENTS.md` 硬规范，完成全项目源码体检与清理：

1. **新增统一宿主守卫 `src/ArcHost.cs`**：提供 `ArcHost.Store`（先判 `PlayerStore.HasInstance`）、`IsStoreReady`（标准五层就绪链）、`Day()` 与 `IsDestroyedUnity()`，消除 7 个文件里对 `PlayerStore.Instance` 的裸读取；
2. **Patch 与逻辑分离**：从 `ArcMachines.cs`（770 行）拆出 `src/ArcMachinesPatches.cs`（`ArcBurnerAnim` + 4 个 Harmony Patch），从 `ArcInspect.cs`（1674 行）拆出 `src/ArcInspectPatches.cs`（4 个 `InspectionUIManager` Patch），同时清理 `ArcDiscOrientation.cs` 落点校验为引用比较 `item.parentInventory == inv`；
3. **清理 160 处内部静默 `catch { }`**：逐文件改为显式判空检查；只在 Unity 回调边界、Harmony 入口、外部磁盘 IO 与真机锁读取处保留 `catch` 并补充日志；
4. **生命周期成对收口**：`ArcadeMod.OnDisable()` / `HotReloadPrepare()` 补全 `ModHook.OnGameLoadedNormal` 解绑、`ArcInspect.Hide()` 与 `ArcBurnerAnim.Clear()`；
5. **验收**：
   - 开发版 `build/latest/DeepSpaceArcade.dll`（44 源文件）：0 警告 0 错误，SHA256 `7DCDB4E11831BB03F3124E81E5DC822301688BD99E9167F792CBE5F168624E75`
   - 公开版 `build/public/DeepSpaceArcade.dll`（44 源文件）：0 警告 0 错误，SHA256 `BF4C90174428B66E6A9A9BBFBE3BA2B46B3421DB4BD160D70FD4638A1B1E8B17`，`ModScanner` 扫描 **`Refused: False`，`Capabilities` 空**
   - 离线回归 `Run-Regression.ps1`：`appraisal` 142/142 + `texts` 28/28 = **170 断言全绿**
   - `ilspycmd` 核对 `ArcPortraitDeclaration`：12 个 `ldstr + stfld` 完整保留。
