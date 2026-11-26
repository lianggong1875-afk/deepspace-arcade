using System;
using System.Collections.Generic;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 周行情的**对外门面**（保留旧类名，调用方不用改）。
    ///
    /// 这一版把行情从「物品工厂那一刻挂一条私有特征」改成「真的原版 StoreEvent」：
    ///   · 现价／刷新价走 <c>negociationDatas</c> + <c>IsTag</c>；
    ///   · 议价成交价走 <c>ItemFeature.ValueStage.Market</c> 的事件特征；
    ///   · 日程、抽签、到期与冷却全部落存档，由 <see cref="ArcMarket"/> 统一推进。
    ///
    /// 旧版挂在物品上的 <c>ARC_RELEASE_TAG</c> 不再新增，历史残留由 <see cref="ResyncStock"/> 清掉。
    /// </summary>
    internal static class ArcRelease
    {
        /// <summary>旧版周行情特征的分类名：只用于识别并清理历史残留，不再写入。</summary>
        internal const string CategoryRelease = "CATEGORY_ARC_RELEASE";

        /// <summary>挂载（幂等）。</summary>
        internal static void Hook()
        {
            ArcMarket.Register();
        }

        /// <summary>
        /// 读档补齐：**只**在真实存档读入时调一次，按已保存的日程把仍在窗口内的条目补齐。
        /// 不重抽、不重排、不重播过期项（见 <see cref="ArcMarket.RunDay"/>）。
        /// </summary>
        internal static void Refresh(int day)
        {
            ArcMarket.RunDay(day, "load");
        }

        /// <summary>
        /// 兼容旧签名。行情现在由真实事件驱动，物品工厂不再往货上挂长期特征，
        /// 所以这里刻意是空操作 —— 留着只是为了让老的调用点不必改动。
        /// </summary>
        internal static void ApplyBonus(GameItem item, ArcDiscs.Title t, bool genuine)
        {
        }

        /// <summary>清理旧版残留的周行情特征（候选为空也照清）。</summary>
        internal static void ResyncStock()
        {
            ArcMarket.ResyncStock();
        }

        // ---------------------------------------------------------------- 对外查询
        internal static string CurrentReleaseName()
        {
            return ArcMarket.CurrentReleaseName();
        }

        internal static ArcDiscs.Title CurrentTitle()
        {
            return ArcMarket.CurrentTitle();
        }

        internal static string CurrentTitleName()
        {
            return ArcMarket.CurrentTitleName();
        }

        /// <summary>本模组事件 ID（供其他文件判断归属，不必各自写字符串）。</summary>
        internal static bool IsArcadeMarketEvent(string eventId)
        {
            return ArcMarketPolicy.IsArcEventId(eventId);
        }
    }
}
