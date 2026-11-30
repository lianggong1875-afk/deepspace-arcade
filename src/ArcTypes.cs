using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 物品类型（TypeHelper.TYPE_TAG）的唯一出口。
    ///
    /// 为什么必须有这一层（真机蓝字 bug 的根因）：
    ///   `GameItem.SetGameItemType(str)` 只是 `EnableTag(str)` + 往 itemTypes 里塞一个字符串，
    ///   它**完全不校验**这个字符串是不是原版类型。而物品 Tooltip 走的是
    ///   `CommonTooltipHelper.CreateItemTypeTooltip` →
    ///   `TypeHelper.GetTypeDisplayName(type)` → `LocHelper.GetLocalizedMechanic("type_" + lower)`；
    ///   而 `TypeHelper.ALL_TYPES_LIST` 里**根本没有 "MISC"**，
    ///   于是 `type_misc` 在 Mechanic 表里查不到 → 悬停立刻爆一行蓝字
    ///   `[Translation Error 'type_misc' in Mechanic]`。
    ///
    /// 所以本模组从此不再手写类型字面量：
    ///   1. 只用下面这几个常量（全部取自原版 ALL_TYPES_LIST，中文译名已用 query_localization 实测）；
    ///   2. 一律经 <see cref="Set"/> 落盘，写错的类型会被**拦下来并记日志**，而不是变成蓝字；
    ///   3. <see cref="Audit"/> 在载入时逐个打印中文译名，日志本身就是"零 Translation Error"的证据。
    ///
    /// 类型选择（按原版自己的用法对齐，不是拍脑袋）：
    ///   MATERIAL     «材料»   —— 原版 MaterialDirectory 的 common_electronic / rare_electronic /
    ///                            hypertech_electronic 全是 MATERIAL：原版就把"电子元件"算材料。
    ///                            空白光盘、显卡、内存条、整机都走这一类：
    ///                            零机械统计副作用（machineryBoughtCount 只认 MACHINE/MODULE/NODE），
    ///                            也不会被全息投影机、冰箱、工具箱误当成机器。
    ///   LUXURY_ITEM  «奢侈品» —— 盒装娱乐商品。StoreClient.IsRefusingLuxuryItem 只在
    ///                            clientBuyingTagList 含 "WATER" 的买水客户身上触发，
    ///                            电玩买家/银狼都不买水 → 完全不受影响（已逐行核对）。
    ///   TOOL         «工具»   —— 原版螺丝刀/焊枪/剪线钳全是 TOOL；整备套件、修复膏同类。
    ///   STORAGE      «储藏»   —— 原版工具箱 = STORAGE + CONTAINER_TAG，光盘收纳盒照抄。
    ///   MACHINE      «机器»   —— 刻录机（原版同族机器都挂这个）。
    ///   DOCUMENT     «文档»   —— 手册类纸件。
    /// </summary>
    internal static class ArcTypes
    {
        internal const string Material = "MATERIAL";
        internal const string LuxuryItem = "LUXURY_ITEM";
        internal const string Tool = "TOOL";
        internal const string Storage = "STORAGE";
        internal const string Machine = "MACHINE";
        internal const string Document = "DOCUMENT";

        /// <summary>本模组实际用到的全部类型（Audit 就查这一份）。</summary>
        private static readonly string[] Used =
        {
            Material, LuxuryItem, Tool, Storage, Machine, Document,
        };

        /// <summary>
        /// 设类型。非原版类型一律拒绝并记日志 —— 宁可不显示类型行，也绝不让它变成蓝字。
        /// </summary>
        internal static void Set(GameItem item, string typeConst)
        {
            if (item == null || string.IsNullOrEmpty(typeConst)) return;
            if (!IsVanillaType(typeConst))
            {
                ArcLog.Error("item type '" + typeConst + "' is NOT in TypeHelper.ALL_TYPES_LIST "
                             + "(would render as [Translation Error]); refused");
                return;
            }
            try { item.SetGameItemType(typeConst); }
            catch (Exception e) { ArcLog.Error("SetGameItemType failed (" + typeConst + ")", e); }
        }

        /// <summary>这个字符串是不是原版承认的类型常量。</summary>
        internal static bool IsVanillaType(string typeConst)
        {
            if (string.IsNullOrEmpty(typeConst)) return false;
            List<string> all = TypeHelper.ALL_TYPES_LIST;
            return all != null && all.Contains(typeConst);
        }

        /// <summary>
        /// 载入自检：逐个打印「类型常量 = 中文译名」。
        /// 只要这条日志里没有 Translation Error，物品 Tooltip 就绝不可能出现蓝字。
        /// </summary>
        internal static void Audit()
        {
            for (int i = 0; i < Used.Length; i++)
            {
                string t = Used[i];
                string label;
                bool ok = true;
                try
                {
                    label = TypeHelper.GetTypeDisplayName(t);
                    string table, key;
                    if (LocHelper.TryParseMissingTranslation(label, out table, out key)) ok = false;
                    if (string.IsNullOrEmpty(label)) ok = false;
                }
                catch (Exception e)
                {
                    label = "<" + e.GetType().Name + ">";
                    ok = false;
                }

                if (ok) ArcLog.Info("item type OK: " + t + " -> [" + label + "]");
                else ArcLog.Error("item type BROKEN: " + t + " -> '" + label + "' (must not be used)");
            }
        }

        // ================================================================ 兴趣标签（买家面板用）
        /// <summary>
        /// 本模组买家的「兴趣标签」→ 中文品类名。
        ///
        /// 这些是物品上的私有 tag（不是 GameItemType），原版 `TypeHelper.ALL_TYPES_LIST`
        /// 不认识它们，所以 `NegociationUIManager.BuildInfoBlock` 的「兴趣」行原本一行都画不出来。
        ///
        /// 做法照抄工坊实证模组 `3829298269 DeepSpaceIceCity`（见经验库 03-原版接口速查.md:1059）：
        ///   1. 把私有标签登记进 `ALL_TYPES_LIST`（它只有 2 个使用点、都在 BuildInfoBlock 做渲染白名单，**不参与任何判定**）；
        ///   2. 同时接管 `TypeHelper.GetTypeDisplayName` / `GetTypeColor` 补上名字与配色，
        ///      否则渲染时会去查 `type_game_disc_tag` 词条 → 查不到就爆蓝字 `[Translation Error]`。
        /// 两个 Postfix 都先比长度再比前缀，非本模组标签**零分配**直接放行。
        /// </summary>
        private static readonly Dictionary<string, string> InterestLabels =
            new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "GAME_DISC_TAG", "游戏光盘" },
            { "GAME_HARDWARE_TAG", "游戏硬件" },
            { "GAME_GPU_TAG", "显卡" },
            { "GAME_RAM_TAG", "光栈内存" },
            { "GAME_CONSOLE_TAG", "游戏终端" },
        };

        /// <summary>兴趣标签的统一配色（与原版 TAG_INTEREST_TEXT 同色系）。</summary>
        internal static readonly Color InterestColor = new Color(0.612f, 0.859f, 0.451f);

        internal static bool TryInterestLabel(string typeConst, out string label)
        {
            if (string.IsNullOrEmpty(typeConst)) { label = null; return false; }
            return InterestLabels.TryGetValue(typeConst, out label);
        }

        /// <summary>登记进原版 UI 白名单并核实（幂等）。</summary>
        internal static void RegisterInterestTypes()
        {
            try
            {
                int added = 0;
                foreach (KeyValuePair<string, string> kv in InterestLabels)
                {
                    if (TypeHelper.ALL_TYPES_LIST.Contains(kv.Key)) continue;
                    TypeHelper.ALL_TYPES_LIST.Add(kv.Key);
                    added++;
                }
                ArcLog.Info("interest types registered: " + InterestLabels.Count + " (" + added + " newly added)");
            }
            catch (Exception e) { ArcLog.Error("register interest types failed", e); }
        }

        /// <summary>从原版 UI 白名单撤回，热重载/停用后不留残余。</summary>
        internal static void UnregisterInterestTypes()
        {
            try
            {
                foreach (KeyValuePair<string, string> kv in InterestLabels)
                    TypeHelper.ALL_TYPES_LIST.Remove(kv.Key);
            }
            catch (Exception e) { ArcLog.Error("unregister interest types failed", e); }
        }
    }

    /// <summary>
    /// 本模组私有兴趣标签的显示名。只认 `GAME_` 前缀且必须命中白名单字典；
    /// 长度先比、再比前缀，原版类型走的是纯零分配早退路径（每个物品类型显示都会过这里）。
    /// </summary>
    [HarmonyPriority(Priority.Low)]
    [HarmonyAfter("Lune.ProbablyExtendFramework")]
    [HarmonyPatch(typeof(TypeHelper), "GetTypeDisplayName", new Type[] { typeof(string) })]
    internal static class ArcTypeDisplayNamePatch
    {
        private static void Postfix(string typeConst, ref string __result)
        {
            try
            {
                if (string.IsNullOrEmpty(typeConst)) return;
                string showcaseLabel = ArcShowcase.DisplayNameOf(typeConst);
                if (showcaseLabel != null)
                {
                    __result = showcaseLabel;
                    return;
                }
                if (typeConst.Length < 5 || !typeConst.StartsWith("GAME_", StringComparison.Ordinal)) return;
                string zh;
                if (ArcTypes.TryInterestLabel(typeConst, out zh) && !string.IsNullOrEmpty(zh)) __result = zh;
            }
            catch (Exception e) { ArcLog.Error("ArcTypeDisplayNamePatch failed", e); }
        }
    }

    /// <summary>同上，给兴趣标签配色（经验库实测：只挂显示名不挂颜色会有一半渲染路径仍是默认色）。</summary>
    [HarmonyPriority(Priority.Low)]
    [HarmonyAfter("Lune.ProbablyExtendFramework")]
    [HarmonyPatch(typeof(TypeHelper), "GetTypeColor", new Type[] { typeof(string) })]
    internal static class ArcTypeColorPatch
    {
        private static void Postfix(string typeConst, ref Color __result)
        {
            try
            {
                if (typeConst == null || typeConst.Length < 5) return;
                if (!typeConst.StartsWith("GAME_", StringComparison.Ordinal)) return;
                string zh;
                if (ArcTypes.TryInterestLabel(typeConst, out zh)) __result = ArcTypes.InterestColor;
            }
            catch (Exception e) { ArcLog.Error("ArcTypeColorPatch failed", e); }
        }
    }
}
