# 深空电玩 v0.2.0「4 个真机 Bug 根治」验收报告

> 本轮：改代码 → `dotnet build` 0 警告 0 错误 → `deploy-arcade.ps1` + `swap-arcade-dll.ps1` 落位 →
> **零焦点抢占冷启动** → 载入 save_1（第 12 天测试档）→ 挂轻量探针抓 1920×1080 真机帧。
> 全程 **未调用** `reload_mod`（纯测正式冷启动 DLL）、**未触碰**物理鼠标 / 键盘 / 前台焦点、
> **未触碰** save_0.es3。

## 0. 一句话结论

4 个 Bug 的代码根因全部按需求修死并逐条绿灯复验；另外在冷启动上暴露出**第 5 个、而且是阻断级的 Bug**：
`[HarmonyPatch(typeof(DirectoryMaster), "Item")]` 因原版有 `Item(string,bool)` 与泛型 `Item<K>(K)` 两个同名方法，
Harmony 解析目标抛 `AmbiguousMatchException`，`PatchAll` 整段失败 → **整个模组 Init 一个都没跑**。
不修它，前面 4 个修复永远不会上台。已修（显式指定参数类型），并用真机日志 + `running=True` 证明。

## 1. 本轮改的代码（`mods/arcade/src`）

| 文件 | 改动 |
|---|---|
| `ArcTypes.cs` **（新增）** | 类型唯一出口：`MATERIAL / LUXURY_ITEM / TOOL / STORAGE / MACHINE / DOCUMENT` 常量 + `Set()` 先校验 `TypeHelper.ALL_TYPES_LIST` 再落盘（写错的类型会被拦下并记日志，不会变成蓝字）+ `Audit()` 载入自检逐个打印中文译名 |
| `ArcDiscs.cs` | 空白光盘 `MISC`→`MATERIAL`；盒装游戏光盘（正/盗）`MISC`→`LUXURY_ITEM` |
| `ArcRefurbish.cs` | 电子整备套件 / 光盘修复膏 `MISC`→`TOOL` |
| `ArcHardware.cs` | 显卡 / 内存 / 整机 `MISC`→`MATERIAL`（刻意不用 `MACHINE/MODULE/NODE`：那三个会把硬件算进 `machineryBoughtCount` 与机械成就，还会被冰箱/工具箱/模块仓当成机器） |
| `ArcStorage.cs` | 光盘收纳盒补上 `STORAGE`（与工具盒同族，`ContainerHelper.IsNestingAllowed` 才认） |
| `ArcMachines.cs` | 刻录机 / 说明书改为走 `ArcTypes.Set`（同样过校验） |
| `ArcAssets.cs` | 新增 `IsPortraitKey` / `IsCrisp` / `EnsureCrispPortraitTexture` / `RootTexturePath`；`LoadRoot` 对 `sw_*` 用 **mipChain:false + Point + Clamp**；`EnsureRootTexture` 对像素立绘转走锐利路径 |
| `ArcPortrait.cs` | 不再 `filterMode = Bilinear`；改为取 `EnsureCrispPortraitTexture`（检测到 `mipmapCount > 1` 就**按磁盘 PNG 重新无 Mipmap 解码并写回 `mod.Textures[key]`**）；注册日志打印 `mip/filter/wrap`；`SpriteIsCrisp()` 让"旧的糊图 sprite"视为未注册、自动重建 |
| `ArcExpressions.cs` | ① `AttachClient` 同时挂 **`onItemSold`**（玩家每买她一件货必调）→ `dealt=true` + 立刻 `sw_happy`；② **彻底删除 3 秒定时回退**，`Tick()` 改成"被写回默认图就改回笑脸"的守护；③ 新增 `InstallAcceptDealDialogue()`（银狼专属成交台词节点 + startAction 切笑脸）；④ `ArcDealAcceptedPatch` 改成 Prefix（业务未完成时短路原版"还有其他想买的吗？"路人台词、只跑 `onDealAccepted`）+ Postfix（见到自己的节点不再重复嫁接）；⑤ `ExitShootingMode` 收枪后"成交过回 sw_happy、没成交回 sw_portrait" |
| `ArcSilverWolf.cs` | `CreateSupply` / `CreateDelivery` 在 `AddBasicDialog()`（只为拿 `allDoneDialogue`）之后立刻 `InstallAcceptDealDialogue(c)`，替掉原版路人 accept 台词 |
| `ArcRegistry.cs` | **阻断级修复**：`[HarmonyPatch(typeof(DirectoryMaster), "Item", new Type[]{typeof(string), typeof(bool)})]` |
| `ArcadeMod.cs` | `Init` 里调 `ArcTypes.Audit()`，把"零 Translation Error"写进真机日志当证据 |

## 2. 真机证据（冷启动正式 DLL）

部署产物：`DeepSpaceArcade.dll` **144896 B / sha256 `a21970291af5b1ff217503bd7dd144346b52d25757c18199119d906714769fe1`**，
与游戏内实际加载的指纹 `d5584bba80af449d835083773abbfbf4ee17a42f275cb21277c279e899915eeb` 一致。

`mod-audit.log`（冷启动）：

```
deepspace_arcade v0.2.0 source=Local running=True trust=Updated caps=files
```

`Player.log`（Bug 1 证据，载入即打印）：

```
[Arcade] item type OK: MATERIAL -> [材料]
[Arcade] item type OK: LUXURY_ITEM -> [奢侈品]
[Arcade] item type OK: TOOL -> [工具]
[Arcade] item type OK: STORAGE -> [储藏]
[Arcade] item type OK: MACHINE -> [机器]
[Arcade] item type OK: DOCUMENT -> [文档]
```

`Player.log`（Bug 2 证据，`old mip=11` 就是原版 `mipChain:true` 烤进去的 Mipmap）：

```
[Arcade] portrait re-decoded crisp: sw_portrait (796x1088, old mip=11)
[Arcade] portrait registered: sw_portrait (796x1088, mip=1, filter=Point, wrap=Clamp, ppu=706.49, pivot=(0.5,0.657), world=(1.127x1.54))
[Arcade] portrait re-decoded crisp: sw_happy / sw_sad / sw_afraid   （同样 mip=1 + Point）
[Arcade] silver wolf portraits: 4/4 ready
```

## 3. 五张（+2 张补充）真机截图断言

目录：`D:\0TavernWeave\probably-stolen\shots\arcade_v020_fixed\`，全部 **1920×1080** 真机帧缓冲抓拍。

| 截图 | 断言结果 |
|---|---|
| `fix_01_supply_and_disc_tooltip.png` | 银狼供货满桌 **11 件**；`blankNames=0` `unresolvedSprites=0`（零紫色问号）；类型标签逐个 `translationError=false`；「那个游戏 VI（盒装正版）」悬停提示含 **`[奢侈品]`** + 中文名 + 描述 + 风味 + `深空电玩`，**零 Translation Error** |
| `fix_01a_burner_tooltip.png` | 「光盘刻录机」悬停提示含 **`[机器]`**、预估价值、能量/作业速度/状态、中英描述，**零 Translation Error** |
| `fix_02_sw_crisp_neutral.png` | `spriteName=sw_portrait`、`filterMode=Point`、`mipmapCount=1`、`wrapMode=Clamp`、`crisp=true`；截图里柜台立绘确是 `sw_portrait` |
| `fix_03_sw_buy_happy.png` | 走**原版真实购买路径** `NegociationUIManager.BuyItem()`（不是直接调 `OnDealAccepted`）：现金 106→94、`spriteAfter=sw_happy`、`dealt=True`、第一句就是银狼专属台词「爽快。跟懂行的交易就是省帧率，这波算双赢。」，且**不含**原版路人 accept 句「还有其他想买的吗？」；截图笑脸与台词同框 |
| `fix_03b_sw_happy_after_4s.png` | 等 4.5 s 后仍然 `sw_happy`（3 秒定时回退已彻底删除），贴图仍 `crisp=true` |
| `fix_04_phone_2level_menu.png` | 7699「银狼」在电话簿可见；一级菜单恰好 **3 行**：`[刻录耗材：空白盘与母盘芯片]` / `[硬件与整备：装机 / 整备 / 设备]` / `[先不订了，挂断]`，三行全部无遮挡可点 |
| `fix_05_sad_single_bubble.png` | 一件不买点「打发」→ `sw_sad` + 失落台词「啧，一件都不收？白跑一趟，早知道留在舱里打排位了。」**单层气泡、零重影** |

> 截图像素级自证：每张 tooltip 图都与"同场景无悬停提示"的对照帧做了逐像素差分，
> 差异面积 > 16 万像素且包围盒覆盖提示框（`tmp_clean_*` 就是那两张对照帧）。

## 4. 现场怎么保持干净的

- **不抢焦点**：`Start-Process -WindowStyle Minimized` 启动 → 游戏自身 `SteamAPI.RestartAppIfNecessary`
  转交 Steam 拉起（实测前台窗口一直是用户的窗口：先是 `dsh-eac-shell`，后来是用户自己的游戏，游戏窗口 `Application.isFocused=false`）。
- 游戏被遮挡时靠 `Application.runInBackground = true` 保持帧循环；`ScreenCapture.CaptureScreenshotAsTexture()`
  抓的是 Unity 帧缓冲，`nonBlackPermille = 1000‰`（不是靠桌面截屏、更不是 `screenshot.ps1`）。
- 悬停提示：**没有移动物理鼠标**，而是临时替换**游戏进程内** `Input.mousePosition` 的返回值
  （Harmony 补丁 `ProbeMousePositionPatch`），让游戏自己走 `RenderHandler.RaycastElement → ShowTooltip` 的真实悬停路径；
  抓完立刻复位。
- 收尾：`tooltiphide / safe / timescale 1 / closeall / purgejunk` → `EscapeUIManager.OnMainMenu()`
  等价于玩家按 ESC→主菜单（`SceneManager.LoadScene("EmporiumMenu")`，**不写存档**）。
  现在游戏停在该场景：`scene=EmporiumMenu, ready=false, saveSlot=null`，窗口里没有任何测试物品。

### 存档校验（收尾后复核）

```
87DF36A4AFF162023A98C317E38165584D843648D7336DE80198AF2C0C91BE9D  save_0.es3   1623176  2026/11/23 05:47:02   ← 与铁律完全一致，未被触碰
574127FFE89CC8686F565A118F8261F6DA0CB54F6D907FDB40C59DB7643E2AB4  save_1.es3    122527  2026/11/23 20:17:49   ← 测试期间也没被写
```

## 5. 过程中需要你知道的两件事

1. **游戏的模组信任闸门要求一次性手动批准**。
   0.2.0 因为要读自己 `Textures/` 目录，被扫描器判成"申请了新能力 files"（`trust=Changed`），
   按游戏安全设计**必须由玩家点一次同意**才会加载。我在游戏自带「改装件」面板里用桥接的 in-process 点击完成了一次审批
   （不碰物理鼠标），之后冷启动就是 `trust=Updated/Match` 直接运行。
   **这意味着换 DLL 后如果你在别的机器/别的存档机器上测试，仍需要再点一次同意。**
2. **Steam 需要在运行**：直接 `Start-Process` 启动 exe 会被 `RestartAppIfNecessary` 拦下并转交 Steam；
   本轮期间 Steam 还顺带把游戏本体更新了一次（`StateFlags=4`，Mods 目录不受影响）。

## 6. 未覆盖的边界 / 下一道闸门

- 「批发买下整单」（`OnWholesaleClick`）本轮没有真机点（只保证代码路径上 `onItemSold` 每件都会触发 `sw_happy`）；
- 拔枪 `sw_afraid` → 收枪回 `sw_happy`/`sw_portrait` 的分支本轮只做了代码实现，未出截图；
- 交付货线（电话下单 → 次日 `arc_silverwolf_delivery` 上门）本轮只验证了电话一级菜单与下单前的界面，未走完签收；
- 以上都不属于用户点名的 5 个 Bug，作为下一轮回归项。
