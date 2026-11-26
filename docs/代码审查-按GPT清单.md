# 代码审查（按上游 GPT 留下的清单）

清单来源：`共享开发\upstream\modding-knowledge-v1.5.0\docs\09-给AI的协作方法.md` 第 5 节「代码审查清单（提交前自己过一遍）」。

用户没有 GPT 额度了，这一轮由我自己按这份清单逐条核。核的是 `深空电玩\src\*.cs`（51 个源文件）与安装目录。

| # | 清单项 | 结论 | 依据 |
| --- | --- | --- | --- |
| 1 | 没有给重载方法打补丁 | ✅ | 25 个不带签名表的 `[HarmonyPatch]`，逐个到 `reference\Assembly-CSharp\<类型>.cs` 里数同名方法，**宿主里都只有 1 个**，不存在重载歧义 |
| 2 | 每个每帧/每次点击的补丁入口都有 try/catch | ✅ | 所有 `Prefix` / `Postfix` / `Finalizer` 都包了 try；`Transpiler` 不包是对的——它在补丁装配时跑一次，抛异常只会让那条缝失效，不会伤到游戏循环 |
| 3 | 静态 UI 引用在载入时重置 | ✅ | `ArcPortrait.Invalidate()` / `ArcSupply.Invalidate()` 在热重载前跑；5 个模块（`ArcadeMod` / `ArcMarket` / `ArcPiracy` / `ArcShowcase` / `ArcSilverWolf`）都挂 `ModHook.OnGameLoadedNormal` |
| 4 | 没有 `(object)node != null` 这种判空 | ✅ | 全库 0 处 |
| 5 | 没有在 `Init` 里访问 `PlayerStore.Instance` | ✅ | 8 处 `PlayerStore.Instance` 全在运行期回调或查询方法里，且都判了 null（例：`ArcExpressions.CurrentBlueprint()`） |
| 6 | 没有在 `IsDecoding` 期间创建/移动物品 | ✅ | 全库 0 处引用 `IsDecoding`，我们不在解码期动物品 |
| 7 | 没有改面板顺序 / 存档结构 | ✅ | 不改原版面板的兄弟顺序；持久化只用自己的键（`__arcade_market__` / `__arcade_sw__` / `__arcade_piracy__`），不往原版存档结构里塞字段 |
| 8 | 补回物品带 `IS_OWNED_TAG`，期望/实际口径一致 | ✅ | 判定统一走宿主 `GeneralHelper.IsItemOwned`；`ArcInspect` 的三态（真/假/读不到）在异常时**不**默认「拥有」（011 曾经默认 true，已修） |
| 9 | 没有 `Process` / `Steamworks` / 网络 / 文件读写 | ✅ 开发版 / ⬜ 正式版 | 无 Process、无 Steamworks、无网络；文件读写只在 `ArcAssets` 的开发期贴图自愈里，`-PublicRelease` 编译后完全消失（见 §0 的零能力候选） |
| 10 | 模组目录里没有临时文件 | ✅ | 安装目录 165 个文件，只有 `Books\*_manual.json`（内容数据），无 `.tmp/.log/.bak` |
| 11 | `manifest` 版本号已 bump，`<Capabilities>` 存在 | ⚠️ 待发布时处理 | 版本 `0.2.0`、`<Capabilities>` 存在但写着 `<Capability>files</Capability>`。**公开版 DLL 实际不需要它**，正式发布候选必须把这一行删掉，否则玩家还是要授权 |
| 12 | 日志前缀统一，高频路径不打日志 | ✅ | 前缀统一 `[Arcade]`；`ArcLog.Info` 只出现在事件回调（卖货 / 成交 / 装配 / 日程推进），没有每帧刷屏的 |

## 顺手查出来的三件事（跟审查无关，但都是「资产做了没用上」）

| 资产 | 状态 | 说明 |
| --- | --- | --- |
| `Textures\arc_buyer_*.png`（4 张，**160×160**） | **代码零引用** | 四张买家半身像已经做出来了，但没接进任何地方。尺寸是 160×160，不是台账里写的 `288×211` 对照规格 |
| `Textures\Items\arc_fig_*.png`（15 张，**692×340**） | ✅ **手册在用** | 是鉴定手册里的图文示意图，由 `Books\disc_manual.json`（12 处）和 `Books\hw_manual.json`（16 处）引用；代码里当然零引用——手册是数据驱动的。（初次审查时误判成闲置，用户指出后已更正） |
| `Textures\Items\arc_man_defects.png`（250 KB） | 已归档 | 核过两本手册都只引用 `arc_man_page`，这张没人用；已移到 `art\history\unused\` |
| `gd_def_*`（5 张）/ `gd_wear_*`（2 张）/ `hw_hi_*_def_*`（24 张） | ✅ **已在用** | 走过去的是放大镜：`ArcInspect.DiscWearSprite` / `HwDefectSprite`，缺陷层按真实条件现算。柜台上的物品图标仍然正盗共用一张（`PirateSprite => GenuineSprite`），所以"柜台看不出破绽、只有镜下能看出"是刻意设计 |

## 结论

清单 12 条：**11 条通过，1 条待发布时处理**（manifest 里的 `files`）。没有发现必须改代码的缺陷。
