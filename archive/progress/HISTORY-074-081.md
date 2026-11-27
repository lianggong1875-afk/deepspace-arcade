# 《深空电玩》历史里程碑归档（074–081）

> 本文件承接主进度文档 [PROGRESS.md](../../PROGRESS.md) 的历史流水，仅作追溯。

| 阶段 | 摘要 |
| --- | --- |
| 081 | **修开局特性图标爆炸 / 银狼 7699 免费刷货 / 8 张散客立绘模糊（v0.2.2，已真机验证并发布工坊）**：①`ArcPerks.cs` 补齐 `deepspace_arcade:` 前缀与 `source`，36 格特性界面正常；②`ArcDelivery.DeliverPendingPack()` 改为 `owned=false` + `TryAddDirectSellingItemToTable(item, false)` 货到付款；③`ArcNpcPortraits.cs` 8 张散客立绘改走 `EnsureCrispPortraitTexture` 零能力纯内存 `mip 0` 重建 + `Point`；④Slot 1 真机逐件 `Ctrl+左键` 拿取 5 件银狼开荒礼包全部落袋未复现丢物；工坊 `3846263529` 更新至 v0.2.2（172 文件，零能力）。 |
| 080 | **修来客台词时序 / 银狼供货落点 / 电话订货状态（v0.2.1）**：11 位散客收场语挪至 `allDoneDialogue`、成交语换成 `ArcClientLines.Deal()`、新增 `ArcHost.LingerSeconds = 2.4f`；银狼供货改 `TryAddDirectSellingItemToTable` 上柜台待售（11~16 件）；7699 电话待单纳入冷却与「配送中」状态、缺货置灰。 |
| 079 | **正式发布到 Steam 创意工坊**：去封面卖点胶囊条后新增 `WorkshopUploader` 与 `Publish-Workshop.ps1`；《深空电玩》发布为 `3846263529`（公开，v0.2.0）。 |
| 078 | **工坊封面制作与双模组零能力封装验收**：1280×720 封面 `preview.png`，升级 `New-ReleasePackage.ps1`，零能力封装通过。 |
| 077 | **蒸馏 Better Newspapers 并实装 5 张报纸事件配图**：9 色泛黄油墨色板 + 2×2 拜耳半色调 + 40×40 九宫格磨损相框；新增零能力 `ArcNewspaperArt.cs`，与 Better Newspapers 共存零遮挡。 |
| 076 | **清理历史归档并完成 Slot 1 全链路真机实测与截图核验**：归档 031–073；修 `ArcShowcase.TryTrimTypeTotalValue` 专类计价归零；Slot 1 实机验收放大镜、打印机、NPC 立绘、翻新、维修、展柜、盗版查扣、跨夜刻录与正式发售新闻。 |
| 075 | **对齐 Vanilla Machine Animations 重构刻录机动画与修复市场补丁**：8 列雪碧图 `384×48`，零存档污染 `Image.sprite` 替换 + `MachineHelper.CanPower` 实时供电判定。 |
| 074 | **建立本地 Git 仓库与规范重构瘦身**：清理 80+ 临时构建与假断言；8 大模块去重瘦身，手写 IL Transpiler 53→0。 |
