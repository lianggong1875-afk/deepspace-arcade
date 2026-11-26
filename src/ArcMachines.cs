using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 刻录机 + 各类芯片（空白盘打印芯片、8 款游戏的刻录源芯片）。
    ///
    /// 全部走原版机器框架（MachineProgressHelper），和 3D 打印机同一套：
    ///   机器侧  InitProgressTypeMachine / StartProgressTypeMachine / ...
    ///   源物品侧 InitProgressSourceItem(source, amount, targetItemID, ...)
    ///   附加材料 SetAdditionalRequiredItems(source, [(itemId, count)])
    ///
    /// 所以玩家的体验和原版机器完全一致：
    ///   往刻录机里放「刻录源芯片 + 1 张空白盘」→ 等进度 → 得到该游戏的盗版盘。
    ///   往 3D 打印机里放「空白盘打印芯片 + 2 个塑料」→ 得到空白盘。
    ///
    /// 自带动画：烧录期间按 8 帧循环切贴图（burner_run_0..7），烧完回静态图。
    /// 不依赖「原版机器运行动画」那个模组。
    /// </summary>
    internal static class ArcMachines
    {
        internal const string IdBurner = "arc_burner";
        internal const string IdBlankChip = "arc_chip_blank";
        internal const string PrefixBurnChip = "arc_chip_";

        internal const string SpriteBurner = "arc_burner";
        internal const string SpriteBlankChip = "gd_chip_blank";

        /// <summary>刻录一张盗版盘需要的空白盘数量。</summary>
        internal const int BlankPerBurn = 1;
        /// <summary>刻录进度需求。</summary>
        internal const int BurnAmount = 40;
        /// <summary>打印一张空白盘需要的塑料。</summary>
        internal const int PlasticPerBlank = 2;
        /// <summary>打印空白盘的进度需求。</summary>
        internal const int BlankAmount = 25;

        internal const string TagBurner = "ARC_BURNER_TAG";
        internal const string TagBurnChip = "ARC_BURN_CHIP_TAG";

        // ================================================================ 注册
        private static bool _hooked;
        private static ModItemDirectory _liveDir;

        internal static void Register()
        {
            try
            {
                if (!_hooked)
                {
                    ModHook.OnModItemDirectoryInit += OnDirectoryInit;
                    _hooked = true;
                }
                RegisterIntoLive();
                // 源芯片的 tooltip 会写"需要：<机器名>"，没登记就会显示成裸标签名
                try { MachineProgressHelper.SetMachineTagDisplayName(TagBurner, () => "光盘刻录机"); }
                catch { }
                ArcLog.Info("machines registered: burner + " + ArcDiscs.Titles.Length + " burn chips + blank chip");
            }
            catch (Exception e) { ArcLog.Error("ArcMachines.Register failed", e); }
        }

        private static void OnDirectoryInit(ModItemDirectory dir)
        {
            _liveDir = dir;
            try { RegisterEntries(dir); }
            catch (Exception e) { ArcLog.Error("ArcMachines.OnDirectoryInit failed", e); }
        }

        internal static void RegisterIntoLive()
        {
            ModItemDirectory dir = _liveDir;
            if (dir == null)
            {
                try { dir = UnityEngine.Object.FindObjectOfType<ModItemDirectory>(); }
                catch { }
            }
            if (dir == null) { ArcLog.Info("ArcMachines: ModItemDirectory 尚未就绪"); return; }
            _liveDir = dir;
            RegisterEntries(dir);
            ArcLog.Info("ArcMachines: entries registered into live directory");
        }

        internal static void RegisterEntries(ItemDirectory dir)
        {
            // dir 允许为 null：工厂本身会记在 ArcRegistry 里，
            // 这样即使引擎目录表坏了，物品也能照常造出来（见 ArcItemFactoryPatch）。

            ArcRegistry.Add(dir, IdBurner, CreateBurner);

            ArcRegistry.Add(dir, IdBlankChip, CreateBlankChip);

            for (int i = 0; i < ArcDiscs.Titles.Length; i++)
            {
                ArcDiscs.Title t = ArcDiscs.Titles[i];
                ArcDiscs.Title captured = t;
                string id = PrefixBurnChip + captured.Key;
                ArcRegistry.Add(dir, id, () => CreateBurnChip(captured));
            }
        }

        // ================================================================ 刻录机
        /// <summary>
        /// 照原版 MachinePrinter / MachineBlender 的做法：
        ///   用 MachineHelper.CreateMachineryWindow 拼出「电池 + 芯片 + 输入 + 输出 + 便签」的机器面板，
        ///   而不是 DirectoryUtils.CreateInventoryWindow 那种普通箱子。
        /// 机器面板自带进度条与开关，玩家一眼就知道这是台机器，不是收纳盒。
        /// </summary>
        private static GameItem CreateBurner()
        {
            GameSlotInventory powerSlot = new GameSlotInventory();
            GameSlotInventory chipSlot = new GameSlotInventory();
            GameGridInventory inputGrid = new GameGridInventory(9, 6);
            GameGridInventory outputGrid = new GameGridInventory(9, 5);
            GameSlotInventory noteSlot = new GameSlotInventory();
            GameGridInventory moduleGrid = new GameGridInventory("10000010001000001110000010001000001", 7);

            powerSlot.slotPriorityFunc = (GameItem _, GameInventory _, SlotMarker _) => 3;
            chipSlot.slotPriorityFunc = (GameItem _, GameInventory _, SlotMarker _) => 3;
            moduleGrid.slotPriorityFunc = (GameItem _, GameInventory _, SlotMarker _) => 3;
            inputGrid.slotPriorityFunc = (GameItem _, GameInventory _, SlotMarker _) => 2;
            noteSlot.slotPriorityFunc = (GameItem _, GameInventory _, SlotMarker _) => 3;

            // 便签槽：原版机器最右边那张"使用说明纸条"，只收 postit
            noteSlot.mayInventoryAddItemFunc = (GameItem gi, GameInventory _) => gi.identifier.Equals("postit");
            noteSlot.SetBackgroundFadeSprite("Items/items_tool", "postit");

            PixelWindow window = MachineHelper.CreateMachineryWindow(
                true,
                MachineHelper.PowerPanel(powerSlot),
                MachineHelper.Panel("扩展槽", moduleGrid, "module"),
                MachineHelper.Panel("待刻盘", inputGrid, "input"),
                MachineHelper.Panel("芯片", chipSlot, "chip"),
                MachineHelper.Panel("成品", outputGrid, "output"),
                MachineHelper.NotePanel(noteSlot));

            GameItem item = ArcAssets.NewItem(SpriteBurner);
            item.SetContentWindow(window);

            item.name = ArcTexts.N("arc_burner") ?? "光盘刻录机";
            item.shortDescription = ArcTexts.D("arc_burner");
            item.flavorText = ArcTexts.F("arc_burner");
            item.unitValue = 780L;
            item.EnableTag(TagBurner);
            item.EnableTag("CONTAINER_TAG");
            item.EnableTag("STANDARD_MACHINE_TAG");
            ArcTypes.Set(item, ArcTypes.Machine);

            // 只接受刻录源芯片与空白盘
            try { ContainerHelper.AllowOnlyTaggedItem(chipSlot, TagBurnChip, true); }
            catch (Exception e) { ArcLog.Warn("burner chip slot filter: " + e.Message); }
            // 「待刻盘」格必须按 **物品 ID** 过滤。
            // 原版 ContainerHelper.AllowOnlyTaggedItem 查的是标签，而空白盘工厂只挂了
            // GAME_DISC_TAG（原版目录也只赋 identifier、不会自动补同名标签），
            // 之前那版写成 AllowOnlyTaggedItem(inputGrid, "gd_blank", true) 的结果就是
            // 玩家自己的空白盘全被挡在门外，跨窗也拖不进去。
            try
            {
                inputGrid.mayInventoryAddItemFunc = (GameItem it, GameInventory _) =>
                {
                    try
                    {
                        if (it == null) return false;
                        if (!GeneralHelper.IsItemOwned(it)) return false;
                        if (it.IsTag("CONTAINER_TAG")) return false;
                        return it.identifier == ArcDiscs.IdBlank;
                    }
                    catch { return false; }
                };
            }
            catch (Exception e) { ArcLog.Warn("burner input filter: " + e.Message); }
            try { ContainerHelper.AllowOnlyTaggedItemsOr(outputGrid, new[] { ArcDiscs.TagDisc }, false); }
            catch { }
            // 模组槽：沿用原版「通用模组 + 打印机模组」
            try
            {
                ContainerHelper.AllowOnlyTaggedItemsOr(moduleGrid,
                    new[] { "MODULE_TYPE_UNIVERSAL", "MODULE_TYPE_PRINTER" }, true);
            }
            catch (Exception e) { ArcLog.Warn("burner module filter: " + e.Message); }

            // 电池槽 + 芯片底图
            try { MachineHelper.SetupBatterySlot(powerSlot, item); }
            catch (Exception e) { ArcLog.Warn("SetupBatterySlot: " + e.Message); }
            try { chipSlot.SetBackgroundFadeSprite("Items/items_tool", "printer_chip_pistol"); }
            catch (Exception e) { ArcLog.Warn("chip fade sprite: " + e.Message); }

            // 模组槽联动：装卸模组实时重算速度、耗电与成盘水准
            moduleGrid.onSlotAddItemEndFunc = (GameItem addedItem, GameInventory parentInventory, SlotMarker slot) =>
            {
                try
                {
                    ModuleEffectHelper.OnAddedModuleToGrid(addedItem, item, moduleGrid.childItems);
                    if (addedItem != null && addedItem.IsTag("MODULE_TAG"))
                    {
                        ModuleHelper.ComputeModuleEffect(moduleGrid, addedItem, item);
                        ModuleHelper.ApplyBasicModuleEffect(moduleGrid, addedItem, item);
                    }
                    MachineryHelper.UpdatePowerUsageProcessTypeMachine(item);
                }
                catch (Exception e) { ArcLog.Warn("burner module add: " + e.Message); }
            };
            moduleGrid.onSlotRemoveItemEndFunc = (GameItem removedItem, GameInventory parentInventory, SlotMarker slot) =>
            {
                try
                {
                    ModuleEffectHelper.OnRemovedModuleFromGrid(removedItem, item, moduleGrid.childItems);
                    if (removedItem != null && removedItem.IsTag("MODULE_TAG"))
                    {
                        ModuleHelper.ComputeModuleEffect(moduleGrid, removedItem, item);
                        ModuleHelper.ApplyBasicModuleEffect(moduleGrid, removedItem, item);
                    }
                    MachineryHelper.UpdatePowerUsageProcessTypeMachine(item);
                }
                catch (Exception e) { ArcLog.Warn("burner module remove: " + e.Message); }
            };

            // 芯片插拔音效
            chipSlot.onSlotAddItemFunc = (Action<GameItem, GameInventory, SlotMarker>)Delegate.Combine(
                chipSlot.onSlotAddItemFunc,
                (Action<GameItem, GameInventory, SlotMarker>)((GameItem a, GameInventory p, SlotMarker s) =>
                {
                    try { AudioManager.Instance.Play3("module_insert"); } catch { }
                }));
            chipSlot.onSlotRemoveItemFunc = (Action<GameItem, GameInventory, SlotMarker>)Delegate.Combine(
                chipSlot.onSlotRemoveItemFunc,
                (Action<GameItem, GameInventory, SlotMarker>)((GameItem r, GameInventory p, SlotMarker s) =>
                {
                    try { AudioManager.Instance.Play3("module_remove"); } catch { }
                }));

            // 机器本体：耗电 + 进度型加工 + 质量倍率（三属性：质量/性能/效率由模组决定）
            try { MachineryHelper.InitMachinery(item, 8); }
            catch (Exception e) { ArcLog.Warn("InitMachinery: " + e.Message); }
            try { MachineProgressHelper.InitProgressTypeMachine(item, 24); }
            catch (Exception e)
            {
                ArcLog.Warn("InitProgressTypeMachine(24) failed, fallback to 1: " + e.Message);
                try { MachineProgressHelper.InitProgressTypeMachine(item, 1, true); } catch { }
            }
            try
            {
                item.ModifyTag("MACHINE_QUALITY_RATIO_INT", (TagState s) => s.Enable().SetInt(4));
            }
            catch (Exception e) { ArcLog.Warn("quality ratio tag: " + e.Message); }

            // 核心周期回调：耗电、消耗空白盘、推进进度、产出压得多像的盗版盘
            item.onCycleEndSlotItemFunc = (GameItem machineItem, GameInventory parentInventory, SlotMarker slot) =>
            {
                try
                {
                    machineItem.ModifyTag("MACHINE_QUALITY_RATIO_INT", (TagState s) => s.Enable().SetInt(4));
                    int powerUsage = MachineryHelper.GetMachinePowerUsage(machineItem);
                    if (!MachineHelper.CanPower(machineItem, powerSlot))
                    {
                        // 缺电：不是有效开工，不判启动故障，也不占用这一代启动。
                        ArcRepair.LeaveReadyWindow(machineItem);
                        return;
                    }

                    string state = MachineProgressHelper.GetMachineState(machineItem);
                    if (state == "STATE_READY")
                    {
                        if (chipSlot.childItem != null
                            && MachineProgressHelper.HasRequiredAdditionalItems(chipSlot.childItem, inputGrid.childItems)
                            && MachineProgressHelper.CanStart(chipSlot.childItem, machineItem))
                        {
                            // 开工前核**完整配方**：装得进不代表能刻。
                            // 空 / 外来 / 被篡改一律停 —— 不耗空白盘、不锁芯片、不扣电、不开机、不推进。
                            string deny = ArcBurnRecipe.GateReady(machineItem, chipSlot.childItem, ArcSupply.Today());
                            if (deny != null)
                            {
                                NoteBurnBlocked(machineItem, SafeChipId(chipSlot.childItem), deny);
                                ArcRepair.LeaveReadyWindow(machineItem);
                                return;
                            }
                            ClearBurnBlocked(machineItem);

                            // 概率维修：真实有效开工的那一点上判一次启动故障。
                            // 位置很要紧 —— 必须在**第一个**耗料 / 锁件 / 扣电 / 推进 / 作业字段副作用之前。
                            // 判到故障就返回：这一 tick 什么都不消耗，机器留在 READY，芯片与用料原样。
                            string repairDeny = ArcRepair.StartGate(machineItem, chipSlot.childItem, inputGrid.childItems);
                            if (repairDeny != null)
                            {
                                NoteBurnBlocked(machineItem, SafeChipId(chipSlot.childItem), repairDeny);
                                return;
                            }

                            // 空白盘不再当场吃掉：锁在格子里，进度写进它的描述，
                            // 完成时（FinishBurning）才销毁出盘 —— 照密码解序器的交互。
                            GameItem blankInUse = FindBlankToUse(inputGrid);
                            if (blankInUse != null)
                            {
                                GeneralHelper.LockItem(blankInUse);
                                _lockedBlank[machineItem] = blankInUse;
                            }
                            else
                            {
                                // 理论上走不到（HasRequiredAdditionalItems 已过），留旧路径兜底。
                                MachineProgressHelper.ConsumeRequiredAdditionalItems(chipSlot.childItem, inputGrid.childItems);
                            }
                            GeneralHelper.LockItem(chipSlot.childItem);
                            PowerHelper.DrawPowerSource(powerSlot.childItem, powerUsage);
                            MachineProgressHelper.StartProgressTypeMachine(machineItem, chipSlot.childItem);
                            MachineHelper.LockModuleInv(machineItem);
                            MachineProgressHelper.ContinueProgressTypeMachine(machineItem);
                            ShowBlankProgress(machineItem);
                            if (MachineProgressHelper.IsProgressTypeMachineFinished(machineItem))
                                FinishBurning(machineItem, chipSlot, outputGrid);
                            MachineHelper.OnMachineActioned(machineItem, moduleGrid);
                        }
                        else
                        {
                            // 没有芯片 / 缺料 / 机器对不上：不是有效开工。
                            // 这一代启动作废（不判启动故障），下次配齐了重新算一代。
                            ArcRepair.LeaveReadyWindow(machineItem);
                        }
                    }
                    else if (state == "STATE_WORKING")
                    {
                        // 在制作业不是「有效开工」：不判启动故障。
                        ArcRepair.LeaveReadyWindow(machineItem);
                        // 读档后 _lockedBlank 是空的（内存态），但格子里的盘仍是锁定状态，
                        // 把它找回来，否则这次作业全程都读不到进度。
                        if (!_lockedBlank.ContainsKey(machineItem))
                        {
                            GameItem recovering = FindBlankToUse(inputGrid);
                            if (recovering != null) _lockedBlank[machineItem] = recovering;
                        }
                        // 旧在制作业：每 tick 在扣电/推进/产出之前先核「同作业 + 真插槽 + 完整配方」。
                        // 缺芯片 / 被暂锁 / 配方被改 / 资格未开放 → 停耗电、停推进、停产出，
                        // 但**不**销毁芯片、不退款、不重启、不空产出结束：进度、已投入材料、锁定状态原样保留。
                        string workingDeny = ArcBurnRecipe.GateWorking(machineItem, chipSlot.childItem, ArcSupply.Today());
                        if (workingDeny != null)
                        {
                            NoteBurnBlocked(machineItem, SafeChipId(chipSlot.childItem), workingDeny);
                            return;
                        }
                        ClearBurnBlocked(machineItem);

                        PowerHelper.DrawPowerSource(powerSlot.childItem, powerUsage);
                        MachineProgressHelper.ContinueProgressTypeMachine(machineItem);
                        ShowBlankProgress(machineItem);
                        if (MachineProgressHelper.IsProgressTypeMachineFinished(machineItem))
                            FinishBurning(machineItem, chipSlot, outputGrid);
                        MachineHelper.OnMachineActioned(machineItem, moduleGrid);
                    }
                    else
                    {
                        // 既不是 READY 也不是 WORKING（坏机 / 未知状态）：同样不算有效开工。
                        // 把锁着的空白盘解回来，别让它在格子里永远动不了。
                        ReleaseBlank(machineItem, false);
                        ArcRepair.LeaveReadyWindow(machineItem);
                    }
                }
                catch (Exception e) { ArcLog.Error("burner onCycleEnd failed", e); }
            };

            return item;
        }

        // ============================================================ 输入盘锁定
        /// <summary>
        /// 本次作业锁定的空白盘（机器 → 那张盘）。
        ///
        /// 照原版密码解序器（MachineDesequencer.cs:117-119）的做法：开工时把输入物
        /// <c>GeneralHelper.LockItem</c> 锁住，并把进度写进它的 <c>shortDescription</c>，
        /// 玩家鼠标一放上去就看得见烧到哪；完成时才 Destroy。
        ///
        /// 早期这里走的是 <c>ConsumeRequiredAdditionalItems</c>，空白盘在开工那一刻就被吃掉，
        /// 机器里于是空着、鼠标没有东西可悬停 —— 玩家完全看不出进度走到哪里，
        /// 只看到一台"在动"的机器，过两晚才突然冒出成品。
        /// </summary>
        private static readonly Dictionary<GameItem, GameItem> _lockedBlank = new Dictionary<GameItem, GameItem>();

        private static GameItem FindBlankToUse(GameGridInventory inputGrid)
        {
            try
            {
                if (inputGrid == null || inputGrid.childItems == null) return null;
                for (int i = 0; i < inputGrid.childItems.Count; i++)
                {
                    GameItem it = inputGrid.childItems[i];
                    if (it != null && it.identifier == ArcDiscs.IdBlank) return it;
                }
            }
            catch { }
            return null;
        }

        /// <summary>把进度写进被锁的那张空白盘，鼠标悬停即可读出。</summary>
        private static void ShowBlankProgress(GameItem machine)
        {
            GameItem blank;
            if (machine == null || !_lockedBlank.TryGetValue(machine, out blank) || blank == null) return;
            try
            {
                int cur = machine.GetTagReadonly("MACHINE_PROGRESS_CURRENT_TAG").GetInt();
                int total = machine.GetTagReadonly("MACHINE_PROGRESS_TARGET_TAG").GetInt();
                blank.shortDescription = "正在写入游戏数据 · " + cur + "/" + total;
            }
            catch { }
        }

        /// <summary>解锁并交还被锁的空白盘。destroy=true 用于正常出盘，false 用于作业中止保留盘。</summary>
        private static void ReleaseBlank(GameItem machine, bool destroy)
        {
            if (machine == null) return;
            GameItem blank;
            if (!_lockedBlank.TryGetValue(machine, out blank)) return;
            _lockedBlank.Remove(machine);
            if (blank == null) return;
            try { GeneralHelper.UnlockItem(blank); } catch { }
            if (!destroy) return;
            try { blank.mayInventoryRemoveItemFunc = (GameItem _, GameInventory __) => true; } catch { }
            try { blank.Destroy(); } catch { }
        }

        private static string SafeChipId(GameItem chip)
        {
            try { return chip == null ? null : chip.identifier; } catch { return null; }
        }

        /// <summary>
        /// 资格/配方不足的刻录机只记一次日志（tick 每秒都跑，刷屏没有意义），
        /// 并且不改变机器上的任何东西：进度、已投入材料、锁定状态、芯片都留在原位。
        /// </summary>
        private static readonly HashSet<GameItem> _blockedBurners = new HashSet<GameItem>();

        private static void NoteBurnBlocked(GameItem machine, string chipId, string reason)
        {
            if (machine == null) return;
            if (!_blockedBurners.Add(machine)) return;
            ArcLog.Info("burn blocked: chip=" + (chipId ?? "<none>") + " reason=" + reason
                        + " (no material / power / progress / output; work kept as-is)");
        }

        private static void ClearBurnBlocked(GameItem machine)
        {
            if (machine == null) return;
            if (_blockedBurners.Remove(machine))
                ArcLog.Info("burn unblocked: eligibility restored, the same work order continues");
        }

        private static void FinishBurning(GameItem machine, GameSlotInventory chipSlot, GameGridInventory outputGrid)
        {
            GameItem chip = chipSlot.childItem;
            // 最终出货**再**确认一次配方：WORKING 期间芯片被换、标签被改、机器被换，都不产出。
            // 不合格时什么也不做 —— 不产出、不改机器状态、不解锁芯片/模组槽，作业与已投入材料原样留着。
            string deny = ArcBurnRecipe.GateOutput(machine, chip, ArcSupply.Today());
            if (deny != null)
            {
                NoteBurnBlocked(machine, SafeChipId(chip), "output:" + deny);
                return;
            }
            ClearBurnBlocked(machine);

            List<GameItem> finished = MachineProgressHelper.GetFinishedItem(chip);
            int adjQ = 0;
            try { adjQ = ModuleHelper.GetAjustedQuality(machine); } catch { }
            // 模组加成换算成这张盘压得多像（没装模组时中等偏下；模组拉满能压到最像的那一档）
            int burnQuality = Mathf.Clamp(2 + adjQ / 12, 1, 5);
            foreach (GameItem outDisc in finished)
            {
                if (outDisc == null) continue;
                try
                {
                    outDisc.ModifyTag("ARC_DISC_QUALITY", (TagState qs) => qs.Enable().SetInt(burnQuality));
                    ArcInspect.AssignChecks(outDisc, false, burnQuality);
                }
                catch { }
                GraphUtils.EmporiumTryAdd(outputGrid, outDisc);
            }
            MachineProgressHelper.FinishProgressTypeMachine(machine);
            GeneralHelper.UnlockItem(chip);
            MachineHelper.UnlockModuleInv(machine);
            // 盘在格子里锁了整段作业，此刻才真正消耗掉并交还空间。
            ReleaseBlank(machine, true);
        }

        // ================================================================ 空白盘打印芯片
        private static GameItem CreateBlankChip()
        {
            GameItem chip = ArcAssets.NewItem(SpriteBlankChip);
            try { chip.SetShape(new GridShapeBuilder().SetDataFill(1, 1, 1)); } catch { }

            chip.name = ArcTexts.N("arc_chip_blank") ?? "空白刻录芯片";
            chip.shortDescription = ArcTexts.D("arc_chip_blank");
            chip.flavorText = ArcTexts.F("arc_chip_blank");
            chip.unitValue = 160L;
            chip.EnableTag("PRINTER_CHIP_TAG");

            var reqs = new List<(string itemID, int count)> { ("printer_plastic", PlasticPerBlank) };
            try
            {
                MachineProgressHelper.SetAdditionalRequiredItems(chip, reqs);
                MachineProgressHelper.InitProgressSourceItem(chip, BlankAmount, ArcDiscs.IdBlank, true, 1);
            }
            catch (Exception e) { ArcLog.Error("blank chip setup failed", e); }

            return chip;
        }

        // ================================================================ 刻录源芯片
        private static GameItem CreateBurnChip(ArcDiscs.Title t)
        {
            GameItem chip = ArcAssets.NewItem("gd_chip_" + t.Key);
            try { chip.SetShape(new GridShapeBuilder().SetDataFill(1, 1, 1)); } catch { }

            chip.name = "刻录源芯片（" + t.Name + "）";
            string chipId = "arc_chip_" + t.Key;
            chip.shortDescription = ArcTexts.D(chipId);
            chip.flavorText = ArcTexts.F(chipId);
            chip.unitValue = 220L;
            // 只挂本模组自己的刻录标签。
            // 之前这里还多挂了一条原版 PRINTER_CHIP_TAG，结果原版 3D 打印机的芯片槽
            // 也会接收这八枚芯片，材料齐备就能绕开刻录机的成盘质量覆盖，直接印出盗版盘。
            chip.EnableTag(TagBurnChip);

            var reqs = new List<(string itemID, int count)> { (ArcDiscs.IdBlank, BlankPerBurn) };
            try
            {
                MachineProgressHelper.SetAdditionalRequiredItems(chip, reqs);
                // requiredMachineTag：把配方和设备绑死，只有刻录机（ARC_BURNER_TAG）能开工
                MachineProgressHelper.InitProgressSourceItem(chip, BurnAmount, t.PirateId, true, 1, TagBurner);
            }
            catch (Exception e) { ArcLog.Error("burn chip setup failed for " + t.Key, e); }

            return chip;
        }

        // ================================================================ 判定
        /// <summary>
        /// 刻录机说明便签 —— 原版每台机器都有一张，照 MachinePrinter.CreateNote 写。
        ///
        /// 为什么放在这里而不是物品工厂里：原版 DirectoryMaster.Item 会把工厂预装的子物品
        /// 全部剥掉（怕破坏存读档拓扑），所以便签只能在**真正发放机器的那一刻**塞进去。
        /// 目前唯一的发放点是开局特长，调用方见 ArcPerks。
        /// </summary>
        internal static GameItem CreateInstructionNote()
        {
            GameItem note = null;
            try { note = DirectoryMaster.Item("postit"); }
            catch (Exception e) { ArcLog.Warn("burner note create failed: " + e.Message); }
            if (note == null) return null;
            try
            {
                note.name = "刻录机使用说明";
                note.shortDescription = "先插刻录源芯片，再把空白光盘放进待刻盘格，装好电池过夜就行。";
                note.flavorText = "前任店主手写的，纸角已经发脆。";
                ArcTypes.Set(note, ArcTypes.Document);
                note.EnableTag("IMPORTANT_TAG");
                note.unitValue = 0L;
            }
            catch (Exception e) { ArcLog.Warn("burner note text failed: " + e.Message); }
            return note;
        }

        /// <summary>把说明便签塞进机器（放不进就算了，不能因此报错）。</summary>
        internal static void AttachInstructionNote(GameItem machine)
        {
            if (machine == null) return;
            try
            {
                if (!IsBurner(machine)) return;
                List<GameItem> kids = GraphUtils.FindAllChildrenType<GameItem>(machine);
                for (int i = 0; kids != null && i < kids.Count; i++)
                    if (kids[i] != null && kids[i].identifier == "postit") return;   // 已经有一张了
                GameItem note = CreateInstructionNote();
                if (note == null) return;
                int left = GraphUtils.TryAcceptAll(machine, note);
                if (left > 0 || note.parentInventory == null)
                {
                    ArcLog.Warn("burner note not placed, keeping it in the store");
                    GraphUtils.EmporiumTryAdd(note);
                }
            }
            catch (Exception e) { ArcLog.Warn("burner note attach failed: " + e.Message); }
        }

        internal static bool IsBurner(GameItem item)
        {
            try { return item != null && item.IsTag(TagBurner); } catch { return false; }
        }

        internal static bool IsBlankDisc(GameItem item)
        {
            try { return item != null && item.identifier == ArcDiscs.IdBlank; } catch { return false; }
        }
    }

    /// <summary>
    /// 刻录机自带动画：烧录期间 8 帧循环，烧完回静态图。
    ///
    /// 思路：不去轮询全场景的机器（开销大且不可靠），而是
    ///   · patch StartProgressTypeMachine  把开机的刻录机记下来
    ///   · patch FinishProgressTypeMachine 移出并复位贴图
    ///   · patch StoreUIManager.Update     按 0.12s 一帧推进
    /// 每次只处理"正在烧的那几台"，代价可以忽略。
    ///
    /// 换帧必须走 GameItem.SetSpriteQuick（原版黑灯/电流转换器也是这么写的）：
    /// 它内部会调 ValidatePartialSprite 立刻改 Image.sprite。
    /// 之前用的 SetSprite 只改 spritePath + 置 spriteChanged，真正的换图要等
    /// 另一路 Validate —— 那个 Tick 不调它，结果就是八帧永远停在某一帧上。
    /// </summary>
    internal static class ArcBurnerAnim
    {
        internal const int FrameCount = 8;
        internal const float FrameSeconds = 0.12f;

        private static readonly List<GameItem> _running = new List<GameItem>();
        private static readonly Dictionary<GameItem, int> _frameOf = new Dictionary<GameItem, int>();
        private static float _nextTick;
        private static float _nextScan;
        /// <summary>状态轮询间隔。参考 Vanilla Machine Animations 的 StateCheckIntervalMs（它用 150ms）。</summary>
        private const float ScanSeconds = 0.5f;

        /// <summary>
        /// 按 <c>MACHINE_STATE_TAG</c> 轮询，补齐"事件没来"的情形。
        ///
        /// 为什么必须有这一层：<c>_running</c> 只在 <c>StartProgressTypeMachine</c> 的后置里登记，
        /// 而那是**开机那一次**的事件。读档后机器已经在 <c>STATE_WORKING</c>（跨夜慢慢烧），
        /// 事件早已发生过，于是它永远进不了 <c>_running</c>，八帧一动不动 ——
        /// 这正是玩家看到的"放进料以后动画失效"。Vanilla Machine Animations 也是靠
        /// <c>GetMachineState(item) == "STATE_WORKING"</c> 轮询而不是事件来判定的。
        /// 反过来也补：登记过但状态已经离开 WORKING 的，出列并复位成静态外观。
        /// </summary>
        private static void ScanWorking()
        {
            if (Time.time < _nextScan) return;
            _nextScan = Time.time + ScanSeconds;

            List<GameItem> all = null;
            try { all = PlayerStore.Instance.FindAllItem(); } catch { }
            if (all != null)
            {
                for (int i = 0; i < all.Count; i++)
                {
                    GameItem m = all[i];
                    if (m == null || !ArcMachines.IsBurner(m)) continue;
                    if (_running.Contains(m)) continue;
                    string st = null;
                    try { st = MachineProgressHelper.GetMachineState(m); } catch { }
                    if (st == "STATE_WORKING") NoteStarted(m);
                }
            }

            for (int i = _running.Count - 1; i >= 0; i--)
            {
                GameItem m = _running[i];
                if (m == null) { _running.RemoveAt(i); continue; }
                string st = null;
                try { st = MachineProgressHelper.GetMachineState(m); } catch { }
                if (st != "STATE_WORKING") NoteFinished(m);
            }
        }

        internal static void NoteStarted(GameItem machine)
        {
            if (!ArcMachines.IsBurner(machine)) return;
            if (_running.Contains(machine)) return;
            _running.Add(machine);
            _frameOf[machine] = 0;
            // 第一帧用 SetSpriteAndShapeFromMod：它同时把 useSpriteFromMod 置真并按帧尺寸重建形状，
            // 读档后继续烧的机器也能在这一步把状态补齐（八帧尺寸一致，后续只换图即可）。
            // 紧接着一次 SetSpriteQuick 把 Image 立刻刷过去 —— SetSpriteAndShapeFromMod
            // 只置 spriteChanged，真正换图要等另一路 Validate。
            try
            {
                ArcAssets.SetSpriteShape(machine, "burner_run_0");
                machine.SetSpriteQuick(ArcadeMod.ModId, "burner_run_0");
            }
            catch (Exception e) { ArcLog.Warn("burner first frame failed: " + e.Message); }
            ArcLog.Info("burner animation started");
        }

        internal static void NoteFinished(GameItem machine)
        {
            if (machine == null) return;
            if (_running.Remove(machine)) ArcLog.Info("burner animation finished");
            _frameOf.Remove(machine);
            try
            {
                // 烧完回到静态外观。顺带把 spritePath 从 burner_run_* 改回来，
                // 免得存档里记下的是一张工作帧、读档后却没人继续播。
                if (ArcMachines.IsBurner(machine))
                {
                    ArcAssets.SetSpriteShape(machine, ArcMachines.SpriteBurner);
                    machine.SetSpriteQuick(ArcadeMod.ModId, ArcMachines.SpriteBurner);
                }
            }
            catch (Exception e) { ArcLog.Error("burner reset sprite failed", e); }
        }

        private static void ShowFrame(GameItem machine, int frame)
        {
            try { machine.SetSpriteQuick(ArcadeMod.ModId, "burner_run_" + frame); }
            catch (Exception e) { ArcLog.Error("burner frame swap failed", e); }
        }

        internal static void Tick()
        {
            // 先轮询状态（自带节流），把读档后已在 WORKING 的机器补进来，
            // 再把已经离开 WORKING 的踢出去。这一步不能因为 _running 为空就跳过。
            try { ScanWorking(); }
            catch (Exception e) { ArcLog.Error("burner scan failed", e); }

            if (_running.Count == 0) return;
            if (Time.time < _nextTick) return;
            _nextTick = Time.time + FrameSeconds;

            for (int i = _running.Count - 1; i >= 0; i--)
            {
                GameItem machine = _running[i];
                if (machine == null) { _running.RemoveAt(i); continue; }

                int frame;
                _frameOf.TryGetValue(machine, out frame);
                frame = (frame + 1) % FrameCount;
                _frameOf[machine] = frame;
                ShowFrame(machine, frame);
            }
        }
    }

    // 注意：StartProgressTypeMachine 有两个重载（带 sourceItem / 带 targetAmount），
    // 不显式指定参数类型会抛 AmbiguousMatchException，整个模组 Init 都会失败。
    [HarmonyPatch(typeof(MachineProgressHelper), "StartProgressTypeMachine",
        new Type[] { typeof(GameItem), typeof(GameItem) })]
    internal static class ArcBurnerStartPatch
    {
        private static void Postfix(GameItem machine)
        {
            try { ArcBurnerAnim.NoteStarted(machine); }
            catch (Exception e) { ArcLog.Error("burner start patch failed", e); }
        }
    }

    [HarmonyPatch(typeof(MachineProgressHelper), "StartProgressTypeMachine",
        new Type[] { typeof(GameItem), typeof(int) })]
    internal static class ArcBurnerStartAmountPatch
    {
        private static void Postfix(GameItem machine)
        {
            try { ArcBurnerAnim.NoteStarted(machine); }
            catch (Exception e) { ArcLog.Error("burner start(amount) patch failed", e); }
        }
    }

    [HarmonyPatch(typeof(MachineProgressHelper), "FinishProgressTypeMachine")]
    internal static class ArcBurnerFinishPatch
    {
        private static void Postfix(GameItem machine)
        {
            try { ArcBurnerAnim.NoteFinished(machine); }
            catch (Exception e) { ArcLog.Error("burner finish patch failed", e); }
        }
    }

    [HarmonyPatch(typeof(StoreUIManager), "Update")]
    internal static class ArcTickPatch
    {
        private static void Postfix()
        {
            try { ArcBurnerAnim.Tick(); }
            catch (Exception e) { ArcLog.Error("arcade tick failed", e); }
            // 日程不在这里推：它只由真实存档读入与宿主 StoreEventManager.OnDayStart 触发，
            // 没有每帧/每秒轮询兜底（那会把读档顺序与真实日推进混成一个）。
            // 热重载后引擎可能重建物品目录，导致我们的工厂静默消失（柜台上一排问号）。
            // 这里每 2 秒自查一次，缺了就补注册。
            try { ArcRegistry.KeepAlive(); }
            catch (Exception e) { ArcLog.Error("arcade registry tick failed", e); }
        }
    }
}
