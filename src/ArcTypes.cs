using System;
using System.Collections.Generic;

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
            try
            {
                List<string> all = TypeHelper.ALL_TYPES_LIST;
                return all != null && all.Contains(typeConst);
            }
            catch { return false; }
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
    }
}
