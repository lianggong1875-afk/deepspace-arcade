# 深空电玩 v0.2.0 真机全链路验证报告（1920×1080 内存截图取证）

> 验证时间：本轮会话（游戏进程从 12:52 启动，全程未重启、未抢焦点、未碰物理鼠标键盘）
> 截图目录：`D:\0TavernWeave\probably-stolen\shots\arcade_v020\`
> 所有截图均为 **Unity 帧缓冲内存抓帧**（`ScreenCapture.CaptureScreenshotAsTexture()` in `WaitForEndOfFrame` → `EncodeToPNG` → `File.WriteAllBytes`），
> 分辨率实测 1920×1080，未使用任何桌面截屏 / 鼠标 / 键盘 API。

## 0. 一句话结论

六条场景的**功能断言全部通过（绿灯）**，但是过程中抓到 **3 个真机缺陷**，其中 2 个已修好源码（受"热重载无法再切换模组"限制，未能二次真机复验），1 个是桥接侧的热重载回归。

## 1. 热重载贴图补齐（本轮新增能力，已真机验证有效）

`ArcadeMod.HotReloadActivate()` → `ArcAssets.EnsureFromDisk("hot reload")`：
按 `ModLoader.LoadTextures` 的原版规则把磁盘上新增的 PNG 补读进 `LoadedMod.Textures / Sprites / PaperSprites`。

真机日志（`[Arcade]` 前缀，sequence 481-488）：

```
Init v0.2.0 (deepspace_arcade)
asset backfill texture: sw_afraid (761x1028)
asset backfill texture: sw_happy (761x1028)
asset backfill texture: sw_portrait (761x1028)
asset backfill texture: sw_sad (761x1028)
asset backfill item icon: arc_disc_polish (32x32)
asset backfill item icon: arc_refurb_kit (32x32)
asset backfill (init): portraits+4 itemIcons+2 paper+0
```

即：**热重载后 6 张新图 100% 补齐**，`sw_*` 四态立绘与两件整备耗材图标全部生效。

## 2. 逐项断言结果

| 场景 | 截图 | 结果 |
|---|---|---|
| 1 银狼首次登门 + 开荒礼包 | `01_sw_intro_counter.png` | ✅ 立绘 sw_portrait、headroom +0.5889、立绘 1.14×1.54 世界尺寸、`dismissable=false`、礼包 5 件全上桌且都有名字、`sw_intro_done=true`、电话簿 7699「银狼」 |
| 2 每周供货 + 热销情报 + 四态表情 | `02_*.png` / `02b` / `02c` / `02d` | ✅ 台面有刻录机/芯片/空白盘/整备耗材/硬件；对话点名《深空：星野》；拔枪 `sw_afraid`、成交 `sw_happy`（`dealt=true`、成交台词已 graft）、空手送客 `sw_sad` |
| 3 电话簿 7699 专线 | `03_sw_phone_7699.png` | ✅ 7699「银狼」`shownInBook=true`、4 类补给包选项、下单后 2 天冷却、次日队列新增 `arc_silverwolf_delivery`、`sw_pack_pending` 置位 |
| 4 终端三插槽组装 | `04_console_assembly.png` + `04b_console_condition.png` | ✅ 3 个插槽（显卡/内存 I/内存 II）全部可装；条件变「配置：满配整机（运行稳定）」且**无括号百分比**；估值 **2672 = 650×1.25 + 1860**（子件只算一次，无双重计价） |
| 5 整备套件 + 光盘修复膏 | `05_*.png` / `05b` / `05c` | ✅ 翻新显卡 → 「成色：整备良品」，5 个检视痕迹全部清零，套件用掉 1 份；磨损盘 → 「盘面：完好如新」，**盗版属性保留**，修复膏用掉 1 份 |
| 6 上门卖家 + 藏私货 + 换周行情 | `06_*.png` / `06b` / `06c` | ✅ 二手盘卖家/拆机硬件卖家均摆货；`sec_keycard`（违禁品）塞进收纳盒后自动带 `ARC_SMUGGLEABLE_TAG`、`hiddenInBox=true`、免检率 73%（55 基础 + 18 光盘掩护）、20 次掷骰 13 次躲过；换周后旧盘热销词条 3→0、新热销《活体危机：安魂》 |

游戏日志：**当前缓冲区 0 条 Error，0 条 `[Arcade]` Error**。

## 3. 抓到的真机缺陷

### 缺陷 A（已修源码，未二次复验）电话订货菜单第 4、5 行被背包窗口压住
`03_sw_phone_7699.png` 里只看得见 3 个选项，第 4 个（台式刻录设备包）和「先不订了，挂断」被下方背包窗口盖死，鼠标点不到。
电话界面的选项列表是往上排的，一屏只放得下 3 行。

修复（`ArcSilverWolf.cs` + `ArcSilverWolfLines.cs`）：4 个补给包改成**两级菜单**，每级最多 3 行——
一级「刻录耗材 / 硬件与整备 / 挂断」，二级各 2 个包 + 「回去重选」。已通过编译，未能真机复验（见缺陷 C）。

### 缺陷 B（已修源码，未二次复验）空手送客台词出现"双气泡重影"
`02d_sw_sad.png` 里同一句失落台词被两个 Dialogue 同时上屏（原版 `allDoneDialogue` 一个 + 模组 `BeginEmptyLeave` 新建一个），
表现为气泡里文字挤成一行、向两侧溢出。

修复（`ArcExpressions.cs`）：`BeginEmptyLeave()` 改为**复用客户的 `allDoneDialogue`**，并加"已经播着同一句就不再起一次"的判重（与 `BeginDealLeave` 同口径）。

### 缺陷 C（桥接侧，无法从模组侧修）reload_mod 在多次热重载后不再"完成"，且引擎物品目录表被打坏
现象链：
1. `reload_mod` 从第 9 次起返回 `completed:false`（`candidateAssemblyLoaded/candidateConstructed` 均为 true，说明卡在换装事务后段），
   于是**新程序集的 Harmony 补丁不会生效**，只有最早那批补丁还在跑。
2. 更严重的是：热重载后 `DirectoryMaster` 里登记的是**旧场景那批已销毁的目录组件**（`UnityEngine.Object == null`，但仍在册），
   而新注册的工厂落在"活着但没被收编"的 `ModItemDirectory` 上。
   于是 `DirectoryMaster.Item(id)` 查不到我们的 id → 返回**空白占位物品**（名字空、紫色问号贴图、价值 0）——
   真机上表现为"柜台上摆了一排紫色问号"。

模组侧已做的加固（`ArcRegistry.cs` 新增）：
- `Factories` 自有工厂表 + `ArcItemFactoryPatch`（`DirectoryMaster.Item` 后置兜底，本模组 id 一律用自家工厂造，不再依赖引擎目录表健康）；
- `ArcRegistry.KeepAlive()` 每 2 秒自查代表 id，缺失就补注册（场景里的实例 + `DirectoryMaster` 登记表里的实例都补）；
- `ArcAssets.NewItem/SetSpriteShape` 绕开引擎那条会 NRE 的 `SetSpriteAndShapeFromMod`；
- `ArcSpriteShapePatch` 的 null-safe Prefix 作为二次保险。

> 这些加固属于"额外的健壮性保障"，但从第 9 次热重载起无法在运行中的进程里生效（缺陷 C 的 1）。
> 本轮为把六条场景跑完，探针侧临时挂了一个 `DirectoryMaster.Item` 兜底补丁（`arcadeprobe.directoryfallback`），
> **只影响本次测试会话**，不进入模组出货逻辑。

## 4. 需要用户裁决的两件事

1. **缺陷 A 的菜单改动要不要照做**：如果保留 4 个包平铺，就必须接受"第 4 行点不到"；两级菜单是唯一不减少品类、又不改店主要玩法结构的解。
2. **重载环境要不要重启一次游戏**：重启后模组以 0.2.0 正式名加载，缺陷 C 的目录表问题会自然消失，缺陷 A/B 的修复也能真机复验。
   本次按铁律没有动游戏窗口/进程。
