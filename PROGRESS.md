# 《深空电玩》v0.2.0｜进度与交接

> 本页只保留**当前版本状态**、**未完成待办**与**最新实测证据**。
> 历史阶段记录已归档至 [HISTORY-074-081.md](archive/progress/HISTORY-074-081.md)、[HISTORY-031-074.md](archive/progress/HISTORY-031-074.md) 与 [PROGRESS-ARCHIVE.md](archive/progress/PROGRESS-ARCHIVE.md)；开发规范见 [AGENTS.md](../AGENTS.md) 与 [开发流程与编程规范](../共享开发/开发流程与经验.md)。

## 0. 版本快照

| | 版本 | DLL SHA-256 | 状态 |
| --- | --- | --- | --- |
| **最新开发版** | `build\latest`（49 源文件，0 Transpiler） | `CCF76DF2DEBEDEF1E355E5C81D92C9FFFB36E3AD925E29E851FE4066B18432A3` | 0 警告 0 错误；`appraisal`(172) + `texts`(33) 全绿；对游戏 1.0.1.5 编译通过 |
| **最新零能力公开版** | `build\public`（`-PublicRelease`，v0.2.15） | `6AABE064CEDFDD54118271309616FC2ACE0A31828BEB2BCD17B8D05A9D43AFA9` | 0 警告 0 错误；`ModScanner` `Refused: False` 空能力；conflict_scan ERROR=0；已装机，**未另进真机复测** |
| **最新已上线工坊包** | v0.2.15（r9，`3846263529`，2026-12-12） | `6AABE064CEDFDD54118271309616FC2ACE0A31828BEB2BCD17B8D05A9D43AFA9` | 零能力公开包（`fileSize=5953274`、`Public`、`banned=False`、`updated=2026-12-12 17:15`）已上传；双语言槽简介（1842 字/38 行）回读 `MATCH=True` |

宿主 `Assembly-CSharp.dll`：`7736DA3FF7D3278D7EEA21E7205D1B19FEF173643C4F86CAD034C829B9997D6D`（游戏 1.0.1.5，2026-12-11 22:24 更新；旧值 `725CB999…B1D05` 属 1.0 之前）

### 代码审查修复｜银狼存档队列（未发布）

- 存档前只临时移除银狼 7699 及其三种来访记录，结束时按原索引恢复号码、客人和剩余天数；不移除同名前缀的其他模组来客。恢复和行情回滚都限定在原 `PlayerStore` 的集合，不往新店铺写旧数据，也不覆盖存档期间已补回的号码。
- 离线：既有台词和资源检查 33/33；新增存档行为夹具 14/14，覆盖嵌套存档、异常回滚、队列顺序和店铺隔离。夹具可用 `python tests/save-queue/check.py` 运行（.NET 10）。本次未运行游戏程序集编译、真实 ModScanner 或真机存档；上述登记版本与 DLL 哈希不变。
- 待独立兼容性验证：自动撤掉外来 manifest 的整个 Harmony owner 可能连带卸掉该模组其他 DLL 的补丁。同一补丁方法可能又被正式实例共享，本次未改卸载策略。

### 本轮改动（2026-12-12，v0.2.15：补 7699 手拨自愈 + 修正盗版光盘安检弹窗与工坊简介不符）

- **补齐 7699 手拨入口自愈（`src/ArcSilverWolf.cs`）**：在 `PhoneBookUIManager.OpenUI` Prefix 外补 `PhoneUIManager.OpenUI` Prefix，不开电话簿直接手拨 `7699` 也能先补号。
- **盗版光盘安检提示与工坊简介对齐实机（`src/ArcPiracy.cs`、`docs/workshop-desc.txt`）**：原版 1.0.1.5 对低危违禁品（`CONTRABAND_LEVEL_LOW`）与 `ArcPiracy` 均已不没收光盘、只按三成罚款并保底留一成/50 现金，但旧提示词仍写「查扣的光盘已移交保管」、工坊简介也误写「会没收货物」，现全部改回准确口径。

### 上轮改动（2026-12-12，v0.2.14：工坊简介/清单去八股重写 + 银狼新手引导/卡单穿帮句润色）

- **工坊简介与 `manifest.xml` 重写（`docs/workshop-desc.txt`、`manifest.xml`）**：对齐 1.0.1.5 适配与 v0.2.14 现状；开篇用银狼上门立画面，去掉客服结语和开发黑话；更新日志改为玩家可读人话；精炼 `manifest.xml` `<Description>`。
- **银狼台词微调（`src/ArcSilverWolfLines.cs`）**：去掉新手教程 L53/L56 的「第一……第二……」说明书编号腔，以及电话卡单兜底里「刚才那单漏排了」「老档卡住了」「重置配送状态」等出戏的开发词；散客、行情、盗版查扣等原本写得克制的台词一字未动。
- **验证**：开发版 `6F4F3CE1…14BABFDE`、公开版零能力 `29CEC439…51DF351` 均为 0 警告 0 错误，`appraisal`(172) + `texts`(33) 全绿，`conflict_scan` ERROR=0。

### 上轮改动（2026-12-12，v0.2.12–0.2.13：适配游戏本体 1.0.1.5）

- **本体更新到 1.0.1.5（2026-12-11 22:24，`VERSION 101-Rev5`）**：`Assembly-CSharp.dll` SHA-256 `725CB999…B1D05` → `7736DA3F…97D6D`，类型数 948 → 993。与电玩相关的增量：`NegociationUIManager.OnOfferAcceptClick` 多出 `gunOrderData.isItemReward` 的「奖励挑枪」分支、`GunOrderItemReward`；`StoreEventManager.ActivateEvent` 加 `activeEventsVersion++`；`ShowcaseHelper.GetDisplayCasePrediction` 里废墟机器灯牌的条目 `machine_scrapper` → `rm_scav`；`TooltipUseHelper` 加废墟机器拆解提示；`PlayerStore.SaveGame` 加 `HiddenStashHelper.ParkForSave()` 与 `dumpingGroundStashInvJSON`；`TypeHelper` 新增 `SECURITY_SUPPLY` 类型。
- **结论：1.0.1.5 本身不需要电玩改任何一行。** 对 1.0.1.5 的 `Managed` 编译 0 警告 0 错误；92 处 Harmony 补丁目标逐条比对反编译产物，类型/方法/签名零缺失；上面那些改动过的原版方法逐个读过新旧实现——本模组对应补丁是「只认自己那单才接管」的 Prefix（`ArcIntel.TakeOver` 有 `Offers` 表挡着、`ArcRepair.IsRepairPair` 挡着）或追加型 Postfix，原版加分支不会踩到我们，我们也不会吞掉原版新分支。本轮唯一的源码改动是下面那条重复 Harmony 实例加固。
- **清单**：`<ModVersion>` 0.2.11 → 0.2.12；`<GameVersions>` 由 `0.46D` 改为 `1.0.1.*`——`0.46D` 是 1.0 之前的编号，原版 `ModGameVersion.Check` 会把它判成 `Legacy` 直接忽略，等于没有版本门；`1.0.1.*` 走前缀匹配，1.0.1.x 系列不再挂黄标。
- **改走官方接口：终局判定不再打 `PlayerStore.ExecuteGameOver` 的 Prefix（`src/ArcPiracy.cs`）**。1.0.1.5 的原版在 `ExecuteGameOver` 里自己发 `ModHook.FireOnGameOver`，于是改成 `Register()` 里订阅 `ModHook.OnGameOver`、`Unregister()` 里退订，删掉 `ArcPiracyGameOverPatch`。Harmony 挂载数 62 → 61。
- **加固：第三方模组夹带我们的 DLL 时把重复 Harmony 实例拆掉（`src/ArcadeMod.cs`）**。原版 `ModLoader` 按 manifest.ID 建 Harmony 实例再 `PatchAll(assembly)`，一旦有人的文件夹里塞了我们的 `DeepSpaceArcade.dll` 却用自己的 ID，同一批 62 个补丁会被挂两遍（估价扣减、加价这类数值翻倍）。`Init` 里认到 `manifest.ID != ModId` 就 `UnpatchAll("mod." + 外来ID)` 并退出。本机 82 个工坊条目里暂未发现夹带电玩 DLL 的，这一条是按角色模组那边踩到的同一个坑对称补上的。
- **复查加固（2026-12-12 下午，未发版）**：`Init` 里「外来 manifest」那条岔路原来挡在 `EnsureRegistered()` 前面 —— 万一某个第三方模组的文件夹排在 `Mods` 前面被先加载，本模组的注册会被整个跳过；现在先注册完再拆外来 Harmony 实例。
- **验了什么**：五道门禁全 PASS（开发版 `56206F5D…BF821E2`、公开版零能力 `Refused: False` `FDAEED06…AC98EC5A`、`appraisal` 172 + `texts` 33 全绿、conflict_scan ERROR=0 WARN=15 INFO=5、工作区洁净），装机 SHA-256 与 `build\public` 一致。**真机进 Slot 1（day 13，82 个工坊条目同装）**：`Harmony: 61 method(s) patched` → `Initialized: 深空电玩 v0.2.12`，本模组零 ERROR。**未实测**：终局事件（`ModHook.OnGameOver` 订阅是否真的接上，要等一次 game over 才知道）。

### 本轮改动（2026-12-07，未发版：7699 银狼电话偶发丢号根治 · 工坊留言反馈）

- **病根两处（`src/ArcSilverWolf.cs`）**：
  - **存盘剥离窗口不认账**：`SaveGame` Prefix 把 `PhoneClientDict[7699]` 真摘掉交给 ES3，`RestoreAfterSave` 尾巴却无条件 `_detachedPhone = null`。任一次写回没落地（存档中途、`PlayerStore` 换场景重建），游戏内就永久缺这一格，要等下次进档才补。这套机制是 v0.2.10 才加的，与工坊留言「有时会出现银狼电话消失」时间线吻合。
  - **老档被原版声望规矩连坐**：新建条目原写 `PhoneClientType.Supplier`，原版 `PhoneUIManager.cs:176/:342` 对「`Supplier` + 声望解锁 `LLAVOIDED`（`FACTION_LOWER_LEVEL` ≤ -80）」直接走「无人接听」，不给提示、不打日志。
- **修法**：
  - 暂存只在真写回字典（`store != null && PhoneClientDict.ContainsKey(7699)`）之后才清；写不回去就留着等下一次，连续第 2 次失败打 `ArcLog.Warn`，不每次刷。
  - 补号三道口子：读档（原有）、`OnGameLoaded` + 开店 `OnGenerateCustomerLate` 首行、新增 `ArcSilverWolfPhoneBookPatch` 打在 `PhoneBookUIManager.OpenUI` 的 **Prefix**（原版先按字典重建列表，Postfix 补的格子要等下次打开才看得见）。
  - 7699 改 `PhoneClientType.None`，老档残留的 `Supplier` 在自愈分支掰回 `None`；原版判定式是二值比较，`None` 天然短接。不改原版阈值、不 patch `PhoneUIManager` 判定点，冲突面保持 0。
- **取证**：`evidence/工坊反馈-20261204-银狼电话消失.md`（三种可观测形态 + H1~H4 假设）、`evidence/银狼电话-取证-跨模组.md`（`LLAVOIDED` 全库 4 处判定点、原版读 `phoneClientType` 仅 2 行、四目录跨模组复核、存档实证）、`evidence/银狼电话修复方案.md`（含实施记录）。
- **验了什么**：五道门禁全 PASS —— 开发版编译 SHA `8FD87ECD…81680738`、公开版零能力 `Refused: False` SHA `1D3355B6…D534CBE0`、`appraisal` 172 + `texts` 33 全绿、conflict_scan ERROR=0（13 条 WARN 全是既有热点，新增的 `PhoneBookUIManager.OpenUI` 补丁无重叠）、工作区洁净。产物级核验：DLL 里查得到 `ArcSilverWolfPhoneBookPatch` 与两串新日志。
- **未真机复验（三项，脚本替不了）**：① 停留电话簿页触发 F5 存盘后，看 7699 那一格是否还在（反复几次）；② 声望压到 -85，拨 7699 应能通、拨别的供应商仍忙音；③ 拿条目仍标 `Supplier` 的旧档进游戏，看 `silver wolf phone fields healed` 那行日志。

### 本轮改动（2026-11-30，v0.2.10：Proper Signboards × F5/F7 回档灯牌兼容性根治 + 49 文件全面审查加固，已发工坊 r9）

- **根治挂顶灯牌在 F5 存档 → 外出 → F7 回档后掉落报「缺少来源模组」（`src/ArcRegistry.cs`、`src/ArcSigns.cs`）**：
  - **灯牌走回原版正门**：`ArcSigns.OnPlaceInventorItems` 由裸调工厂 `ArcRegistry.Build(...)`（跳过 `Directory.Create`，导致博士卖出的灯牌 `identifier == null` / `uniqueId == 0`）改为原版 `DirectoryMaster.Item(id, false)`；去除冗余二次 `SetSpriteAndShapeFromMod`，显式 2×2 占格。
  - **旧档坏灯牌无损自愈**：`ArcDecodeNodesMigrationPatch` 在 `SaveManager.DecodeNodes` Prefix 中自动识别 `identifier` 为空且贴图归属本模组 `arc_sign_game` / `arc_sign_hardware` 的历史灯牌并补回真实 ID。
  - **修复 `ArcRegistry` 重进场景自毁与假空跳表**：`ResolveRegisteredModDirectory()` / `Add()` / `ReRegister()` 全程改用 `ReferenceEquals` 防 Unity fake-null（修复第 113/214 行漏判导致跳过已销毁 `dir1`、以及向黑洞 `dir2` 调 `Add()` 触发 `DirectoryMaster.Remove` 自删真目录的问题）；`ProbeIds` 与 `AddTo` 兜底列表补全 `ArcSigns`。
  - **Proper Signboards 挂顶吸客兼容**：`ArcSignShowcasePredictionPatch` 改用原版 `ShowcaseHelper.GetShowCaseContainItemCount(...) > 0`，灯牌挂顶后仍正常吸引电玩/硬件卖家。
- **全面审查修复 4 处 P0 + 6 处 P1 + P2 规范加固**：
  - **展柜估值兼容（`src/ArcShowcase.cs`）**：`ArcShowcaseTotalValuePatch` 从 `Prefix return false` 降级为 **Postfix** 净值扣减，不再截胡 Proper Signboards Transpiler；`NarrowShowcaseClients` 不再清空 `clientBuyingTagList` 也不再覆写上层收藏者 `willAcceptItem`，恢复交易面板「兴趣」行与盗版当场拆穿链；`PublishedIndex` 改读 `AllTitles()` 并在 `RegisterExtraTitle` 失效缓存。
  - **卸载零蓝字与生命周期闭环（`src/ArcSilverWolf.cs`、`src/ArcMarket.cs`、`src/ArcadeMod.cs`、`src/ArcClients.cs`）**：补齐 `ArcSilverWolf.Unregister()` 并接入 `ShutdownAll`；`SaveGame` 事务补重入深度计数 `_depth` 并增加 `PhoneClientDict[7699]` 与 `futurStoreClientIdQueue`/`DayQueue`（`arc_*` 成对项）ES3 写盘剥离；`OnGameLoaded` 清理 `ArcNewspaperArt.Clear()`；`ArcClients.Unregister` 同步从 `StoreClientList.generalPool.entries` 摘除条目防权重翻倍。
  - **功能与边界修复**：`ArcLabeler.Apply` 补 `!f.IsExposed()` 修复已曝光件无法重贴回正品；`ArcMachines` 刻录机读档后恢复只认已锁空白盘（`onlyLocked: true`）且坏机兜底扫输入格解锁防永锁；`ArcPerks.Give` / `ArcSilverWolf.Give` 修复 `EmporiumEntry.Instance == null` 空引用；合并 `TypeHelper.GetTypeDisplayName` 双补丁至 `ArcTypes` 单一 Postfix；补齐 6 处显式 `new Type[0]` 与全部补丁边界 `try/catch`；`ArcPiracy`「不缴纳」图标改 `"no"`；`ArcPortrait` 改用 `ArcAssets.Own()`。
- **真机已验（Slot 1 day 13）**：首次进档 → 退回主菜单卸载场景 → 二次重进 Slot 1，两块灯牌工厂均在册、现场生成零警告、`Player.log` 零 ERROR/WARN。（注：本机未装第三方工坊版 Proper Signboards / F5ForceSave，已通过原版换场景重进档完整验证同源链路。）

### 历史改动（2026-11-28，v0.2.9：口型节奏 / 情报贩子收尾 / 买家兴趣行 / 收藏者识破）

- **口型节奏降到人的说话频率（`src/ArcPortraitAnim.cs`）**：步进由 `0.085~0.115s`（9~12 Hz，真机表现为抽搐/连珠炮）改为 `0.16~0.24s`（4~6 Hz）；帧序列由 `1,2,3,2,1,0,2,3,1,2` 改为 `1,0,2,0,3,0,1,2,0,0`，其中一半是闭口，形成「说几个字—停一下」的自然停顿。
- **修复情报贩子说完情报卡在柜台不离开（`src/ArcIntel.cs`）**：
  - 根因：`StoreClient.CompleteClientCreation()` 在客户创建时就已把 `() => OnDealAccepted(对话对象)` 挂到**当时的** `acceptDealDialogueLastLine` 上；`ArcIntel` 是运行时才替换成自己的情报对话，那两条委托仍挂在旧对象上 → `OnDealAccepted` 永不触发 → `allDoneDialogue`（内含 `CurrentClientLeave()`）接不上 → 人永久卡在柜台。
  - 修复：在设置 `acceptDealDialogueLastLine` 之后显式补挂同一条收尾链路；同时修掉已结算单重复点交易按钮时不刷新界面导致按钮卡在「可购买」的问题。
- **买家面板补齐「兴趣」行（`src/ArcTypes.cs`、`src/ArcadeMod.cs`）**：
  - 照工坊实证模组 `3829298269 DeepSpaceIceCity` 的范式：把 5 个私有兴趣标签（`GAME_DISC_TAG` / `GAME_HARDWARE_TAG` / `GAME_GPU_TAG` / `GAME_RAM_TAG` / `GAME_CONSOLE_TAG`）登记进 `TypeHelper.ALL_TYPES_LIST`（该表全原版仅 2 个使用点、都在 `BuildInfoBlock` 做渲染白名单，不参与任何判定），并成对接管 `TypeHelper.GetTypeDisplayName` / `GetTypeColor` 提供显示名与配色，避免 `[Translation Error]`；两个 Postfix 均先比长度再比前缀，原版类型零分配放行。
- **上层区游戏收藏者改为照原版识破链路把关（`src/ArcClients.cs`、`src/ArcNpcTraits.cs`）**：
  - 不再用 `willAcceptItem` 谓词硬拦，改为兴趣=游戏光盘 + 新增 `Eye.LicenseCheck` 眼力档（只核 `CATEGORY_GAME_LICENSE` 版权真伪，不碰磨损/翻新/缺陷）；盗版盘一放上柜台即由原版 `OnItemPlaced → ClientExposeFeature` 当场拆穿并扣声望，且 `PlayerStore.CanSellThisItem` 见到 `CanClientExposeAnyFeatureDeep` 为真直接拒卖。

### 历史改动（2026-11-28，v0.2.8 合并发布：多疑点质疑修复 + 银狼 7699 卡配送根治 + 银狼立绘口型与眨眼，尚未真机复验）

- **彻底根治银狼 7699 专线卡「配送中」（`src/ArcSilverWolf.cs`、`src/ArcDelivery.cs`、`src/ArcSilverWolfLines.cs`）**：
  - 去除 `QueueFuturClient`（原版 `MORNING` 自动 `+1` 与双轨队列打架导致错日/压队尾）改为 `FlagPackPending + VarPendingPackDueDay` 单一事实源调度，次日开店 `OnGenerateCustomerLate` 优先 `AddNextClient` 排第一位；
  - `ArcDelivery.DeliverPendingPack` 改为 `try / finally` 必释待单锁，单件异常/满柜绝不锁死 7699；
  - 7699 待单通话改为分态交互：未到日明确提示明日第一位送达；已到/逾期且营业中未在队列时当场自动插队重派至下一位；所有待单态均提供「取消这单并重置配送状态」一键自救出口。
- **修复多疑点翻新件 / 盗版光盘无法成功质疑与自检（`src/ArcInspect.cs`、`tests/appraisal/Program.cs`）**：
  - 根因：原版 `InspectionUIManager` 的 `toggle1..toggle5` 挂在同一 `ToggleGroup`（互斥单选，界面最多勾选 1 项），而 `ArcInspect.VerdictMask` 此前要求勾选与真实缺陷逐位全集相等（`p == t`），导致 2~4 处破绽的翻新硬件/盗版盘在单选模式下无论点中哪处真破绽均 100% 判错并扣声望（自检同样失败）；
  - 修复（方案 A，对齐原版 `InspectableHelper.IsConfrontCorrect`）：将 `VerdictMask` 改为子集真判——有破绽物品勾选非空且所选每一项均为合法真实破绽即通过（混选无破绽部位、越界或全不勾仍判错）；无破绽物品卖家对质恒失败、自检仅全不勾时通过；同时在 `SubmitConfront` 失败日志补打 `picked/truth/slots` 诊断字段，在 `tests/appraisal/Program.cs` 补齐 30 条单/多疑点、自检与 `ProbeItem` 回归断言（`appraisal` 142 → 172 全绿）。
- **银狼 4 张基准立绘本地口型开合 + 眨眼（`Textures/anim_sw.png`、`src/ArcPortraitAnim*.cs`、`art/gen_portrait_anim.py`）**：
  - 4×4 逻辑像素网格离线程序化合成，4 张原始基准立绘 PNG 零改动（`texts` SHA-256 黄金锁 33/33 全过）；零新增 Harmony Patch 目标；
  - 首帧通过 `SetPixels32 + Apply(false, false)` 确保新建动态纹理在 D3D11 上 GPU 就绪后再走局部刷新，并新增去重绑定日志与兼容第三方瞬显/加速对话模组的双路说话判定。

### 历史改动（2026-11-28，v0.2.5 修复银狼配送 4 天不到漏洞，尚未真机复验）

- **根治银狼 7699 电话订货永久卡死「配送中」漏洞（`src/ArcState.cs`、`src/ArcDelivery.cs`、`src/ArcSilverWolf.cs`）**：
  - 根因：下单后仅一次性 `QueueFuturClient(..., 1)`（且在 `StoreState.MORNING` 会被原版 `+1` 延至后天），次日 `HandleFutureClientQueue` 又以 `AddClient` 压入当天客流队尾；一旦提前打烊或客流截断，`DismissClientStack` 清空队尾导致银狼送货员永久丢失，而 `FlagPackPending` 保持 true 且无补排，7699 永久停在「配送中」；
  - 修复：新增 `VarPendingPackDueDay`（`sw_pack_due`）；下单按 `MORNING ? 0 : 1` 精准次日达；`OnGenerateCustomerLate` 每日开店优先检查 `FlagPackPending && day >= dueDay`，清除 `futurStoreClientIdQueue` 残留并以 `AddNextClient` 提到队首送达；`OnGameLoaded` 在营业中读档自动救活老存档卡死多天的待单；`ArcDelivery.DeliverPendingPack` 抽取 `ClearPendingPackState()` 确保异常不可恢复货单也释放待单锁。

### 本轮改动（2026-11-28，分支 `feat/freya-arcade-portrait-lipsync`，银狼立绘口型 + 眨眼，尚未真机复验）

给银狼 4 张基准立绘加本地口型开合与眨眼，全部离线程序化生成像素补丁。

- **美术**：`art/gen_portrait_anim.py` 在原画严格的 4×4 逻辑像素网格上逐格绘制；闭眼以原画师自己的 `sw_sad` 半闭眼为底并保留压眼刘海；`sw_afraid` 原本就是张嘴，因此反向生成 m0（抿嘴）/ m1 / m3，静默档回到原图；输出单张图集 `Textures/anim_sw.png`（4.9 KB）。
- **坐标**：脚本同时生成 `src/ArcPortraitAnimAtlas.cs`。
- **运行时**：`src/ArcPortraitAnim.cs` 复用 `StoreUIManager.Update` 的既有 Postfix 心跳，**不新增任何 Harmony Patch 目标**；`Graphics.CopyTexture` 局部刷新，静止帧零写入。`ArcExpressions.Tick()` 的"成交后表情守护"新增 `ArcPortraitAnim.IsDisplaySpriteFor(...)` 判断，避免把动画代理 sprite 误判成被写回默认图而反复重刷。
- **4 张基准立绘 PNG 一个字节都没动**（`tests/texts` 的 SHA-256 黄金锁全过）。

**验证**：`Run-Regression.ps1 -Mod All` 全过（appraisal 142 / texts 33）；`-PublicRelease -Scan` 能力面为空；`New-ReleasePackage.ps1` 两包零能力通过。**尚未真机验证**。

### 历史改动（2026-11-28，v0.2.4 蒸馏实证代码改进项清零，尚未真机复验）

落实 [待办-代码改进项.md](../共享开发/模组制作经验库/待办-代码改进项.md) 全部离线可落地项并发布工坊 v0.2.4：
- **P0-1 跨模组兼容**：`ArcShowcase.cs` `ArcShowcaseGetTypesPatch` 由 `Prefix return false` 降级为 **Postfix 追加**（`MergeTypesPostfix`），彻底兼容 Proper Signboards（21w 订阅）的 Transpiler 改写；
- **P1-1 / P1-2 开局天赋升级**：`ArcPerks.cs` 迁至 `ModHelper.AddStartingPerk` / `RemoveStartingPerks`（支持懒本地化），并补齐按读档/新档代次缓存的运行时问门 `IsPawnshopActive()` / `IsAppraiserActive()`；
- **P1-4 杜绝满柜吞货**：`ArcDelivery.cs` 银狼送货改走 identifier 重载 `store.TryAddDirectSellingItemToTable(id, isOwend: false)`，满柜前检不造物不销毁；
- **P2-1 / P1-3 / P2-2 / P2-3 / P2-5 / P2-7**：`ArcSpriteFix.cs` 新增 `GameItemElement.ResolveSpriteByName` Prefix 自愈（只认 `deepspace_arcade`，读档丢 `useSpriteFromMod` 自愈）；`ArcRegistry.cs` 新增 `SaveManager.DecodeNodes` Prefix 保守级联清理/改名迁移；`ArcMarket.cs` 新增 `SaveGame` 快照异常回滚事务守卫；`ArcadeMod.cs` 落地具名热重载反注册账本 `Release("模块名", Action)`；`ArcAppraisalPane.cs` 软依赖探测补齐 `LoadError` 过滤。

### 历史改动（2026-11-28，阶段 2 `fix/arcade-p0-audit-fixes`，尚未真机复验）

按全面代码审查清单一次性清零全部 9 项 P0 缺陷 + 撤离红线 + 核心 P1 优化：
- **撤离红线与卸载安全**：盒装光盘改为直接 `EnableTag(ARC_GAME_BOX / ARC_GAME_BOX_<key>)`（含读档 `ResyncStock` 补打），彻底删除 `ArcMarketItemTagPatch`（退出 Appraisal Assistant 五红线）；`ArcMarket` 接入 `ES3Type.WriteProperties` 浅克隆写盘剥离 + 完整日程/低迷/已知态回放，卸载零 `[Translation Error]`。
- **核心玩法/交互止血**：修 `ArcPiracy` 隐藏/失窃标签常量名（`ITEM_HIDDEN_TAG`/`STOLEN_TAG`）；修 `ArcClients` 11 位散客双重 `Seal()`；修 6 个物品目录模块对 `MonoBehaviour` 用 `??` 的 Unity 假 null 陷阱；修银狼 7699「回去重选」死胡同；`ArcExpressions` 废除 1.8s 遣散协程改 `Dialogue.endAction` 驱动并补零 GC 守护与 `StoreUIManager.Update` 顺序声明；修刻录机 `STATE_WORKING` 读档优先绑定锁定空白盘 + 复用 `MachineHelper.SetupManualSlot`/`SetupModuleBay` + `TURBO_BOOST_ELIGIBLE_TAG`；修对质未关放大镜、浮窗二次建窗跳锚点与未装助手每帧穿透、报纸配图首帧 `0×0` 拉伸、整备套件悬停防剧透、情报成交后刷新 UI。
- **立绘与生命周期**：8 张 `dnpc_*` 纳入 `ArcPortrait` 统一 `SpriteDict.GetSprite` 自愈 + PEF 兜底 + `_spriteCache` O(1) 缓存；替换纹理显式 `Destroy(existing)` 消除 ~100MB 原生显存泄漏；`OnDisable`/`HotReloadPrepare` 全量对称 `Unregister()`、`ArcTypes.Audit()` 推迟至首次读档、`ArcCore.Version` 改读 `manifest.ModVersion`；清除文案违禁词「告辞」「掌眼」「收摊」并升级离线 `texts` 测试。
- 踩坑沉淀见 [07-踩坑台账.md](../共享开发/模组制作经验库/07-踩坑台账.md)；**未做真机复验**（门禁 1–5 离线全绿）。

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

> 074–081 历史阶段已归档至 [HISTORY-074-081.md](archive/progress/HISTORY-074-081.md)。

| 阶段 | 摘要 |
| --- | --- |
| 085 | **补齐电玩/硬件霓虹灯牌 + 彻底撤除 `GameItem.GetDisplayName` 高风险热点（`feat/arcade-neon-signs`，2026-11-28，未真机复验）**：新增 `ArcSigns.cs` 与两张 32×32 硬边像素灯牌贴图（`arc_sign_game` 电玩霓虹灯牌 150₵、`arc_sign_hardware` 硬件霓虹灯牌 180₵，挂 `IMPORTANT_TAG` + `ShowcaseHelper.InitShowcaseSpecialItem`），订阅原生 `ModHook.OnPlaceInventorInventoryItemLate`（杰克逊博士售卖）与银狼定期供货双渠道可购，并接入 `ShowcaseHelper.GetDisplayCasePrediction` 以 75% 概率定向吸引电玩/硬件卖家（与群友显式定序）；同时彻底删除 `ArcLabelerNamePatch`（`GameItem.GetDisplayName`），改为在贴标签/自检/对质曝光/检视/读档时直接双向同步 `item.name`，全局命名热点归零。 |
| 084 | **零能力跨模组生态接口上线（`feat/kb-shared-templates-and-interop`，2026-11-28，未真机复验）**：新增 `ArcInterop.cs`（`ModHelper.Expose("deepspace_arcade", "api.v1", ...)` + `OnMessage` 通道 `register_title.v1` / `register_newspaper_art.v1`），零引用零反射支持第三方扩展游戏与报纸插图；同步沉淀 3 份零能力黄金模板至 `工具库/templates/mod-patterns/`（16/16 模板编译与 `ModScanner` 零能力实测通过）。 |
| 083 | **深模块接缝与扩展口收口（`feat/arcade-deep-seams`，2026-11-28，未真机复验）**：`ArcRegistry` 统一托管 6 个物品目录模块（净删 ~180 行 `_liveDir`/`OnModItemDirectoryInit` 重复样板）；开放 `ArcDiscs.RegisterExtraTitle`、`ArcNewspaperArt.Register`、`ArcMarket.RegisterEventMeta`、`ArcClients.RegisterClient`/`Unregister` 与 `ArcSaveStore` 命名空间化私有键帮手。 |
| 082 | **全面代码审查 P0 止血与红线撤离（`fix/arcade-p0-audit-fixes`，2026-11-28，未真机复验）**：清零 9 项 P0（盗版标签名、双 Seal、6 处 Unity 假 null、7699 返回死胡同、遣散协程替换、刻录机锁盘恢复、对质关窗/浮窗锚点与轮询/报纸首帧拉伸、8 张散客立绘自愈与旧纹理销毁、ES3 写盘剥离与对称 `OnDisable`），撤离 `GameItem.IsTag` 红线，补齐 34 处 Patch 优先级/签名与整备防剧透，升级离线测试。 |
| 081 | **v0.2.2 已真机验证并发布工坊（`3846263529`）**：修开局特性图标爆炸、7699 货到付款、8 张散客立绘无 Mipmap 锐利化（详见归档）。 |

## 5. 工坊发布记录

| 序号 | 日期 | 版本 | 物品 ID | 可见性 | 服务端校验 |
| --- | --- | --- | --- | --- | --- |
| r1 | 2026-11-26 | 0.2.0 | [`3846263529`](https://steamcommunity.com/sharedfiles/filedetails/?id=3846263529) | 公开 | `fileSize=5911154`（与本地包 5.6 MB 一致）、`banned=False`、封面已上传、描述 633 字 |
| r2 | 2026-11-27 | 0.2.1 | [`3846263529`](https://steamcommunity.com/sharedfiles/filedetails/?id=3846263529) | 公开 | `fileSize=5911666`、`banned=False`；更新说明改成公告口吻后单独重传过一次 note（不动内容与描述） |
| r3 | 2026-11-27 | 0.2.2 | [`3846263529`](https://steamcommunity.com/sharedfiles/filedetails/?id=3846263529) | 公开 | `fileSize=5912178`、`desc length=318`、`banned=False`；修开局特性图标、7699 订货改货到付款、8 张散客立绘清 Mipmap 锐利化（跳过简介改写） |
| r4 | 2026-11-28 | 0.2.3 | [`3846263529`](https://steamcommunity.com/sharedfiles/filedetails/?id=3846263529) | 公开 | `fileSize=5924933`、`desc length=318`、`banned=False`；电玩/硬件霓虹招牌 + 撤除 `GameItem.GetDisplayName` 热点 + 全面 P0/存档/显存与生态接口升级（174 文件、零能力、未真机复验） |

| r5 | 2026-12-04 | 0.2.11 | [`3846263529`](https://steamcommunity.com/sharedfiles/filedetails/?id=3846263529) | 公开 | `fileSize=5952444`、`desc length=1867`、`banned=False`；盗版碟改挂原版低级违禁品标签、罚款改为按价值三成且保底不清零、台词「六号环」改回下层区；简介里补了违禁品说明（未真机复验） |

- 上传账号：凉宫千夏（`76561198227891812`），经本机已登录 Steam 会话调用 `SteamUGC`，未使用任何密码或 API key。
- 未完成的服务端下载比对：`DownloadItem` 会改写玩家订阅状态，需单独授权，故未执行；目前以 `fileSize` + 本地 `package-sha256.txt` 为准。
