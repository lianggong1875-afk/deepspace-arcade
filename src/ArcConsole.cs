using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 组装式游戏终端（hw_console / hw_console_refurb）的**真实插槽组装系统**。
    ///
    /// 窗口怎么挂：
    ///   和刻录机、枪械改装同一个框架 —— MachineHelper.CreateMachineryWindow + MachineHelper.Panel，
    ///   每个面板里塞一个 GameSlotInventory。原版枪械改装窗（GunModHelper.CreateGunModWindow）
    ///   就是这么给一把枪挂 8 个配件的，所以插槽的拖拽、右键、tooltip、读档全部现成可用，
    ///   不需要自己写任何 UI 代码。
    ///
    /// 为什么插槽状态不存引用：
    ///   GameSlotInventory 是工厂里临时 new 出来的对象，读档时整个物品树会被重建。
    ///   所以**配置永远从"物品树里现在挂着什么"现算**（FindAllChildrenType 扫子物品），
    ///   而不是记着哪根 slot 变量 —— 这样存档 / 读档后配置状态 100% 恢复。
    ///
    /// 计价（按反编译源码核实过，见 GameItem.GetNegociatedValue）：
    ///   GetNegociatedValue = (unitValue + 电源价值) × (1 + innate%) + 子物品价值合计 + 杂项
    ///   —— 也就是说**子物品（显卡 / 内存）的价值原版已经自动算进去了**
    ///   （GetItemMiscValue → GetCurrentChildValue 会遍历所有子物品累加）。
    ///   所以这里绝对不能再把子物品原价加进 unitValue，那会双倍计价。
    ///   本模组只额外提供一条"整机组装溢价"条件：装齐 1 显卡 + 2 内存时给基础价 +25% 的集装溢价
    ///   （混着未整备的翻新件时降为 +5%），空载/半成品为 0。
    ///   这条条件对买卖双方都是**公开且真实**的，所以 fakeCondition 与 realCondition 同源，
    ///   买家也不会"揭穿"一个对自己有利的说明（isExposable = false）。
    /// </summary>
    internal static class ArcConsole
    {
        /// <summary>整机配置条件分类（必须登记进 ArcFeatureDisplay.IsArcadeCategory，否则会漏出括号百分数）。</summary>
        internal const string CategoryConsoleBuild = "ARC_CONSOLE_BUILD";
        internal const string FeatureBuild = "ARC_CONSOLE_BUILD_TAG";

        /// <summary>装齐 1 显卡 + 2 内存（全部良品）的集装溢价。</summary>
        internal const int PremiumFull = 25;
        /// <summary>装齐但混有未整备翻新件的溢价。</summary>
        internal const int PremiumMixed = 5;

        internal const string TextEmpty = "配置：空载机箱（待装显卡与内存）";
        internal const string TextPartial = "配置：半成品（差显卡或内存）";
        internal const string TextFull = "配置：满配整机（运行稳定）";
        internal const string TextMixed = "配置：拼装整机（含翻新拆机件）";

        // ================================================================ 挂载
        /// <summary>给一台终端挂上主板扩展仓窗口。由 ArcHardware 的物品工厂在创建 console 时调用。</summary>
        internal static void Attach(GameItem console)
        {
            if (console == null) return;
            try
            {
                GameSlotInventory gpuSlot = NewSlot();
                GameSlotInventory ramSlotA = NewSlot();
                GameSlotInventory ramSlotB = NewSlot();

                BindSlot(gpuSlot, ArcHardware.TagGpu);
                BindSlot(ramSlotA, ArcHardware.TagRam);
                BindSlot(ramSlotB, ArcHardware.TagRam);

                PixelWindow window = MachineHelper.CreateMachineryWindow(
                    true,
                    MachineHelper.Panel("显卡插槽", gpuSlot, "arc_console_gpu"),
                    MachineHelper.Panel("内存插槽 I", ramSlotA, "arc_console_ram1"),
                    MachineHelper.Panel("内存插槽 II", ramSlotB, "arc_console_ram2"));

                // Panel 里面已经把插槽包进 MachineryIntake，这里只需要把窗口挂到物品上
                console.SetContentWindow(window);

                EnsureFeature(console);
                UpdateStatus(console);
                ArcLog.Info("console slot bay attached: " + (console.identifier ?? "?"));
            }
            catch (Exception e) { ArcLog.Error("ArcConsole.Attach failed", e); }
        }

        private static GameSlotInventory NewSlot()
        {
            GameSlotInventory slot = new GameSlotInventory();
            slot.slotPriorityFunc = (GameItem _, GameInventory _, SlotMarker _) => 3;
            // 一个插槽只装一件：装第二块显卡不是"组装"，是分叉
            slot.maxSlotAddItemFunc = (GameItem _, GameInventory _, SlotMarker _) => 1;
            slot.maxSlotRemoveItemFunc = (GameItem _, GameInventory _, SlotMarker _) => 1;
            return slot;
        }

        /// <summary>
        /// 绑定某个插槽只接受某一类硬件。
        /// 三道门槛：① 标签对得上 ② 是玩家自己的东西 ③ 归属一致（GeneralHelper.CanAddItemToInv）。
        /// 第三条很关键：它挡住"把柜台上的非自有显卡塞进自己的整机"这种跨归属搬运。
        /// </summary>
        private static void BindSlot(GameSlotInventory slot, string tag)
        {
            if (slot == null) return;
            slot.mayInventoryAddItemFunc = (GameItem item, GameInventory inv) => CanInsert(item, inv, tag);
            slot.onSlotAddItemEndFunc = (GameItem item, GameInventory inv, SlotMarker _) => RefreshFrom(inv);
            slot.onSlotRemoveItemEndFunc = (GameItem item, GameInventory inv, SlotMarker _) => RefreshFrom(inv);
            slot.onSlotAddItemLateFunc = (GameItem item, GameInventory inv, SlotMarker _) => RefreshFrom(inv);
            slot.onSlotRemoveItemLateFunc = (GameItem item, GameInventory inv, SlotMarker _) => RefreshFrom(inv);
        }

        private static bool CanInsert(GameItem item, GameInventory inv, string tag)
        {
            try
            {
                if (item == null || string.IsNullOrEmpty(tag)) return false;
                if (!item.IsTag(tag)) return false;
                if (item.IsTag("CONTAINER_TAG")) return false;
                if (!GeneralHelper.IsItemOwned(item)) return false;

                GameItem parent = inv == null ? null : inv.GetParentItem();
                if (parent != null && !GeneralHelper.CanAddItemToInv(item, parent)) return false;
                return true;
            }
            catch { return false; }
        }

        private static void RefreshFrom(GameInventory slotInv)
        {
            try
            {
                if (slotInv == null) return;
                GameItem parent = slotInv.GetParentItem();
                if (parent != null) UpdateStatus(parent);
            }
            catch (Exception e) { ArcLog.Warn("console refresh failed: " + e.Message); }
        }

        // ================================================================ 配置条件
        /// <summary>确保这台终端挂着"整机配置"条件（老存档第一次读到时补一条）。</summary>
        internal static void EnsureFeature(GameItem console)
        {
            if (console == null) return;
            try
            {
                if (console.FindItemFeatureByID(FeatureBuild) != null) return;

                ItemCondition cond = NewCondition(TextEmpty, 0);

                ItemFeature f = new ItemFeature(FeatureBuild);
                f.identifier = FeatureBuild;
                f.category = CategoryConsoleBuild;
                f.useCondition = true;
                f.isFeatureMatch = true;     // 公开值 == 真实值：这条说明不骗人
                f.isExposable = false;       // 买家不会"揭穿"它
                f.fakeCondition = cond;
                f.realCondition = cond;      // 同一个对象，改一处即两边同步
                try
                {
                    f.SetPublicDisplay(TextEmpty);
                    f.SetActualDisplay(TextEmpty);
                }
                catch { }
                console.AddItemFeature(f);
            }
            catch (Exception e) { ArcLog.Error("console EnsureFeature failed", e); }
        }

        private static ItemCondition NewCondition(string display, int modValue)
        {
            return new ItemCondition
            {
                category = CategoryConsoleBuild,
                identifier = FeatureBuild,
                display = display,
                modValue = modValue,
                modValueDisplay = modValue,
                isTransformative = true,
                compareValue = 0,
            };
        }

        /// <summary>
        /// 按"物品树里现在挂着什么"重算配置文案与溢价。
        ///
        /// 1 显卡 + 2 内存齐了才算整机；混着翻新件时如实降级为"拼装整机"。
        /// 文案里不出现任何百分数（溢价由 ArcFeatureDisplay 统一裁掉括号数字）。
        /// </summary>
        internal static void UpdateStatus(GameItem console)
        {
            if (console == null) return;
            try
            {
                int gpu = 0, ram = 0;
                bool anyRefurb = false;

                List<GameItem> kids = GraphUtils.FindAllChildrenType<GameItem>(console);
                for (int i = 0; kids != null && i < kids.Count; i++)
                {
                    GameItem k = kids[i];
                    if (k == null) continue;
                    if (k.IsTag(ArcHardware.TagGpu)) gpu++;
                    else if (k.IsTag(ArcHardware.TagRam)) ram++;
                    if (ArcHardware.IsRefurbished(k)) anyRefurb = true;
                }

                string text;
                int mod;
                if (gpu <= 0 && ram <= 0)
                {
                    text = TextEmpty;
                    mod = 0;
                }
                else if (gpu < 1 || ram < 2)
                {
                    text = TextPartial;
                    mod = 0;
                }
                else if (anyRefurb)
                {
                    text = TextMixed;
                    mod = PremiumMixed;
                }
                else
                {
                    text = TextFull;
                    mod = PremiumFull;
                }

                Apply(console, text, mod);
                ArcLog.Info("console build: gpu=" + gpu + " ram=" + ram + " refurb=" + anyRefurb
                            + " -> " + text);
            }
            catch (Exception e) { ArcLog.Error("console UpdateStatus failed", e); }
        }

        private static void Apply(GameItem console, string text, int modValue)
        {
            ItemFeature f = console.FindItemFeatureByID(FeatureBuild);
            if (f == null) return;
            try
            {
                ItemCondition cond = f.realCondition;
                if (cond == null)
                {
                    cond = NewCondition(text, modValue);
                    f.fakeCondition = cond;
                    f.realCondition = cond;
                }
                cond.display = text;
                cond.modValue = modValue;
                cond.modValueDisplay = modValue;
                // 公开层也一起改（useCondition=false 的历史数据兜底）
                if (f.fakeCondition == null) f.fakeCondition = cond;
                if (f.fakeCondition != cond)
                {
                    f.fakeCondition.display = text;
                    f.fakeCondition.modValue = modValue;
                    f.fakeCondition.modValueDisplay = modValue;
                }
                try
                {
                    f.SetPublicDisplay(text);
                    f.SetActualDisplay(text);
                }
                catch { }
            }
            catch (Exception e) { ArcLog.Error("console Apply failed", e); }
        }

        // ================================================================ 读档自愈
        /// <summary>
        /// 读档后把店里每台终端的配置重算一遍。
        /// 宿主读档会先移除工厂临时 Feature、再按 uniqueId 重新挂存档 Feature，
        /// 所以老存档里的终端可能没有这条条件，或者文案停在保存那天 —— 这里统一补齐。
        /// </summary>
        internal static void RefreshLoadedConsoles()
        {
            int n = 0;
            try
            {
                ArcScan.Each(delegate (GameItem it)
                {
                    if (it == null || !it.IsTag(ArcHardware.TagConsole)) return;
                    EnsureFeature(it);
                    UpdateStatus(it);
                    n++;
                });
                if (n > 0) ArcLog.Info("console windows restored: " + n);
            }
            catch (Exception e) { ArcLog.Error("console RefreshLoadedConsoles failed", e); }
        }
    }
}
