# DeepSpaceArcade v0.2.0 · 光盘盒占格 Bug 修复 + 全物品占格审计 + 真机复验（v3 轮）

- 日期：2026-11-25
- 执行：deepseek-v4.1-flash（上一棒 gpt-6.2-sol 已修好 `sw_*.png` 立绘并同步到游戏目录）
- 结论：**Bug 已复现、已定位、已修复、已在真机全量验证通过**；测试结束后已 `close_test_session` 并退回主菜单，`save_0.es3` SHA256 未变。

---

## 1. 根因（真机复现，不是推测）

`GameItem.SetSpriteAndShapeFromMod`（以及我们原来的 `ArcSpriteShapePatch.Apply`）判断一个 `grid×grid`
格子是否实心时，**只取该格正中心那 1 个像素**：

```csharp
int x = (int)rect.xMin + col * grid + grid / 2;
int y = (int)rect.yMin + (h - 1 - row) * grid + grid / 2;
if (tex.GetPixel(x, y).a > 0f) cells[row * w + col] = 1;
```

Unity 贴图的 y 轴向上（`GetPixel` 的 y=0 是最下面一行），而贴图高度是偶数（32），
于是这个"中心"换算回 PNG 自上而下的坐标是 `top + grid - 1 - grid/2` = `top + 7`，
**不是直觉上的 `top + 8`**。`gd_box_*.png` 的封面上恰好有几条 1px 的装饰缝线正好压在
那一行上（第 7 行 / 第 23 行的 `(24,7)`、`(8,23)`、`(24,23)` 等位置 alpha==0），
四个象限中心里有三个落在透明像素上 → `cells` 变成 `[1,0,0,0]`：

```
旧算法实测（真机探针就地重算，商品图同源）：
  gd_g_* / gd_p_*（8 款 × 正版/盗版 = 16 件盒装光盘）  oldAlgoCells = "10/00"  → 3 个 hole
修复后：
  同样 16 件                                          cells       = "11/11"  → 0 个 hole
```

这就是用户截图里「32×32 的盒装光盘只有左上角 1×1 有绿色碰撞框、其余三格悬空穿模」的全部原因。

## 2. 双保险修复

### 第一重：通用采样算法改成区域采样（`src/ArcSpriteFix.cs`）

不再只看 1 个像素，而是统计该格内部（去掉最外圈 2px 留白边距，避开相邻格的抗锯齿脏边）
`alpha > 0.1f` 的像素数，达到 8 个就判定实心：

```csharp
private const int   SampleInset     = 2;      // 16×16 格子里取局部 [2..13]
private const int   SampleMinPixels = 8;      // 12×12 = 144 个像素里 >= 8 个实质图标像素
private const float SampleAlpha     = 0.1f;
// tex.GetPixels(bx, by, span, span) 一次取一整块，逐像素数 alpha
```

配套两条兜底：贴图不可读 / 采样抛异常 → 该格按实心处理；整张贴图一个实心格都没采出来
→ 整块按实心补齐。宁可多占，绝不出现悬空缺格。

### 第二重：物品构造处显式声明标准矩形占格

- `ArcAssets.SetRectShape(item, w, h)`（新增，`src/ArcAssets.cs`）：`GridShapeBuilder().SetDataFill(w, h, 1)`
- `ArcDiscs.CreateBlank()` / `CreateDisc()` 在 `NewItem()` 之后**显式** `SetRectShape(item, 2, 2)`，
  与 `ArcDiscOrientation` 切回横放时的 `2×2` 完全一致（竖放仍由 `Toggle` 设 `1×2`）
- 两本手册 `arc_manual` / `arc_hw_manual` 由原版 `PaperBookRegistry` 调
  `item.SetSpriteAndShapeFromMod(...)` 创建，会自动走升级后的 `ArcSpriteShapePatch`，无需改动

### 编译 / 部署

```
dotnet build -c Release   →  0 个警告  0 个错误
bin\DeepSpaceArcade.dll  145920 bytes  sha256 1359620C18061B811634440C52F29ECA141786742B935C98755C6661323C00D4
→ swap-arcade-dll.ps1 部署到 Mods\DeepSpaceArcade\DeepSpaceArcade.dll（两侧 hash 一致）
```

`Textures\`（163 个文件，含上一棒更新的 `sw_*.png`）与 `Books\`、`manifest.xml` 逐文件 SHA256
比对**全部一致**，无需重新同步。

## 3. 真机全量占格审计（Shape Audit）

零焦点后台拉起游戏 → 载入 **slot 1（第 12 天，`save_1.es3`）** → 开测试会话 → 挂载探针，
遍历本模组注册的**每一个物品 id** 逐一实例化（两本手册额外补入），断言 `shape.width × shape.height`
符合规格且**全部格子 100% 实心**。

```
gridSize = 16     物品总数 = 46      PASS = 46      FAIL = 0      总 hole = 0
旧算法回归对照：16 件盒装光盘 → 48 个 hole（每件 3 个）
```

| 物品 | 期望 | 实测 cells | hole |
|---|---|---|---|
| `arc_burner`（刻录机 48×48） | 3×3 | `111/111/111` | 0 |
| `arc_disc_case`（收纳盒 48×48） | 3×3 | `111/111/111` | 0 |
| `gd_blank`（裸盘 32×32） | 2×2 | `11/11` | 0 |
| `gd_g_*` / `gd_p_*`（盒装光盘 32×32 ×16） | 2×2 | `11/11` | 0（旧算法 `10/00`） |
| `arc_disc_polish` / `arc_refurb_kit`（32×32） | 2×2 | `11/11` | 0 |
| `arc_manual` / `arc_hw_manual`（32×32，原版创建） | 2×2 | `11/11` | 0 |
| `hw_console` / `hw_console_refurb`（32×32） | 2×2 | `11/11` | 0 |
| `hw_gpu_mk1/2/3` + `_refurb`（48×32） | 3×2 | `111/111` | 0 |
| `hw_ram_32x/64x/128x` + `_refurb`（48×16） | 3×1 | `111` | 0 |
| `arc_chip_*`（16×16 ×9） | 1×1 | `1` | 0 |

完整逐条结果：`mods/arcade/_test/result_shapes_v3.json`

### 引擎级碰撞取证（不看截图，直接问引擎）

新增探针命令 `occ <itemId>`：拿引擎自己的 `GameGridInventory.CheckShapePlacement()` 去试 ——
在物品形状声称占的**每一格**各放一个 1×1 空芯片，看是否被挡住；再在旁边的空格做控制组。

```
gd_g_neon2077  2×2  cells=(9,1)(10,1)(9,2)(10,2)   4/4 全部 blocked   控制组 (9,3)(12,3) free
gd_g_thatgame  2×2  cells=(11,1)(12,1)(11,2)(12,2) 4/4 全部 blocked   控制组 (13,1)(11,3)(14,3) free
```

即：2×2 四格都是实打实的碰撞区，别的物品一格也塞不进去；旁边空格放得下（排除假阳性）。

竖放/横放往返：`toggle` → `1×2 / "1/1"` 两格全实心、物品没被挤掉 → 再 `toggle` 回 `2×2 / "11/11"`，
四格重新全部 blocked。

## 4. 真机截图（1920×1080，全部来自 `ScreenCapture.CaptureScreenshotAsTexture()`）

目录：`D:\0TavernWeave\probably-stolen\shots\arcade_v020_v3\`

| 文件 | 内容 |
|---|---|
| `v3_01_disc_2x2_grid_fixed.png` | 背包里两张盒装光盘，各自被引擎的占格底框完整罩住 2×2 四格（绿色），两张紧挨排列 |
| `v3_01_disc_2x2_grid_fixed_zoom.png` | 上图的 4× 放大 + 单元格坐标标注 |
| `v3_01b_disc_upright_1x2_grid.png` / `..._zoom.png` | 右键切竖放：`1×2` 两格全实心 |
| `v3_01c_disc_flat_roundtrip_2x2.png` | 再切回横放，仍是 `2×2` 四格 |
| `v3_02_sw_happy_in_character.png` | 向银狼买下一张空白盘（现金 240 → 228，`owned=true`）后，银狼切到新版**不 OOC 的自信浅笑** `sw_happy`，气泡台词「成交。信用点到账速度还行，下次有稀有镜像再给你留着。」 |
| `v3_03a_sw_neutral.png` / `v3_03b_sw_happy.png` / `v3_03c_sw_sad.png` / `v3_03d_sw_afraid.png` | 四态立绘真机实拍（neutral / happy / sad / afraid，afraid 为拔枪近景） |
| `v3_03_sw_four_states_check.png` | 四态拼版对照 |

立绘锐利度（`spriteinfo` 真机读数）：`filterMode = Point`、`mipmapCount = 1`、
`wrapMode = Clamp`、`796×1088`、`crisp = true`、`4/4 portraits ready`。

## 5. 安全收尾

- 上一棒残留会话 `4f373f2693714700a8d400b7ef6ccf20`（`ArcadeProbe40.dll`）**先清理干净**再动手：
  `cleanupStatus=completed`、`sessionReleased=true`、两个资源均 `cleaned=true`
- 本轮结束：`close_test_session` → `sessionReleased=true`、`module cleaned=true`，
  `get_game_status` 复读：`sessionId=null`、`module=null`、`saveSlot=null`、
  `loadedDevelopmentAssemblies=0`、`resources=null`；场景已退回 `EmporiumMenu` 主菜单
- **`save_0.es3` SHA256 = `87DF36A4AFF162023A98C317E38165584D843648D7336DE80198AF2C0C91BE9D`（MATCH）**，
  修改时间仍是 2026/11/23 5:47:02；`save_1.es3` 修改时间仍是 2026/11/23 20:17:49（本轮未写盘）；
  `saves_index.es3` 未变
- 模组信任：`[ModLoader] audit: deepspace_arcade v0.2.0 source=Local running=True trust=Updated caps=files`
  —— 能力集没变（仍是 `files`），游戏直接放行运行，**不需要玩家再手点一次同意**
- 全程**零物理鼠标 / 零键盘 / 零前台抢占**：没调用过 `SetCursorPos` / `mouse_event` / `SendInput` /
  `SetForegroundWindow` / `BringWindowToTop` / `screenshot.ps1`；所有交互都是桥接的 Unity 进程内事件，
  截图只走 `ScreenCapture.CaptureScreenshotAsTexture()`。唯一一次窗口操作是
  `ShowWindow(SW_SHOWNOACTIVATE) + SetWindowPos(HWND_BOTTOM)`（不激活、只压到 z 序最底），
  脚本自检 `foreground before == after` 通过

## 6. 复现脚本

```
mods\arcade\_test\build_probe.ps1 -Ver 47 -Source probes\src\ArcadeProbe3.cs
mods\arcade\_test\swap_probe.py ArcadeProbe47.dll

python v3_verify.py shapes     # 全量占格审计
python v3_verify.py disc       # 光盘 2×2 / 碰撞 / 竖放往返 + 3 张截图
python v3_verify.py sw         # 向银狼买货 → sw_happy + v3_02 截图
python v3_verify.py states     # 四态立绘 4 张截图
```

结果文件：`result_shapes_v3.json`、`result_v3_shapes.json`、`result_v3_disc.json`、
`result_v3_sw.json`、`result_v3_states.json`

## 7. 未覆盖 / 注意事项

- 背包里那几张测试用的光盘、买下的空白盘只存在于**内存状态**，回主菜单未存档即丢弃，
  没有写进 `save_1.es3`（文件未变已核实）
- 测试期间 `seed_scenario` 把测试档现金临时设成 240（原本 130）—— 同上，未落盘
- 探针程序集一旦加载无法卸载，`ArcadeProbe41..47.dll` 会留在
  `C:\Users\qianxia1\AppData\Local\ModDevBridgeNext\modules\`（交接惯例，不影响正式模组）
- `smart_inventory_arrange`（创意工坊 mod）会在我往背包塞光盘后把它自动转成竖放，
  这是外部 mod 的整理行为，不是我们的 bug；`v3_01` 截图前已切回横放并复验
