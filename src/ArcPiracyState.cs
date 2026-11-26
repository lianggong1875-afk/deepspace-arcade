using System;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 盗版罚没台账的落盘位置（012 不变：仍然只用本模组自己的私有键）。
    ///
    /// 和银狼线的 ArcState 一样，账直接放在宿主持久化的
    /// <c>PlayerStore.itemDisplayNameCache</c>（原版 public Dictionary&lt;string,string&gt;，
    /// 跟着存档一起被 ES3 写出/读回）里，但**用自己的独立私有键**
    /// <see cref="ArcPiracyTexts.LedgerKeyTag"/>：
    ///   · 不新增存档字段、不改存档结构、不另造副档、不强制写盘；
    ///   · 不碰银狼的 <c>__arcade_sw__</c>、也不碰行情的 <c>__arcade_state__</c> / <c>__arcade_market__</c>；
    ///   · 这个键不是任何物品 id，所以 GeneralHelper.GetDisplayNameFromID 永远查不到它；
    ///   · 卸载模组后残留的只是一条用不到的键，老存档第一次进店时自愈成空台账。
    ///
    /// 012 新增：台账头里带一个**世界令牌**（宿主的 <c>PlayerStore.runID</c>）。
    /// 存档 A 的账落到存档 B 的字典里（读坏、迁移、别人的档）时整本作废，
    /// 绝不把上一档的累计、案款和"保释已用"带进新世界。
    ///
    /// 不做进程内缓存：每次都从宿主字典现读现解。缓存只省一次字典查找，
    /// 代价却是"我明明记了账它却按旧值走"那一整类时序 bug（和 ArcState 的取舍一致）。
    ///
    /// 注意：宿主 SaveGame 在槽位文件被占用时会**整轮跳过写盘**，
    /// 所以"记了账"只代表内存里的 PlayerStore 变了，不代表已经落盘 —— 这一点写进回执。
    /// </summary>
    internal static class ArcPiracyState
    {
        private static bool _warnedNotReady;

        internal static string Key { get { return ArcPiracyTexts.LedgerKeyTag; } }

        /// <summary>当前世界的稳定令牌（宿主 runID，每份存档一个新 GUID）。取不到就给空串，按"还认不出"处理。</summary>
        internal static string CurrentWorld()
        {
            try
            {
                PlayerStore store = PlayerStore.Instance;
                if (store == null) return "";
                return store.runID ?? "";
            }
            catch { return ""; }
        }

        /// <summary>现读现解；任何异常都退化成空台账，绝不让罚没把别的流程拖垮。</summary>
        internal static PiracyLedger Load()
        {
            try
            {
                PlayerStore store = PlayerStore.Instance;
                if (store == null || store.itemDisplayNameCache == null)
                {
                    WarnNotReady("read");
                    return NewLedger();
                }
                string raw;
                if (!store.itemDisplayNameCache.TryGetValue(Key, out raw) || string.IsNullOrEmpty(raw))
                    return NewLedger();

                PiracyLedger ledger = ArcPiracyPolicy.Decode(raw);
                if (ledger == null) return NewLedger();

                // 世界令牌对不上：这本账不属于当前存档 → 当空账（下次写入时换成当前世界）
                string world = CurrentWorld();
                if (!ArcPiracyPolicy.WorldMatches(ledger.World, world))
                {
                    ArcLog.Warn("piracy ledger belongs to another world (" + ledger.World
                                + " != " + world + ") -> treated as empty for this save");
                    return NewLedger();
                }
                return ledger;
            }
            catch (Exception e)
            {
                ArcLog.Error("piracy ledger read failed", e);
                return NewLedger();
            }
        }

        /// <summary>整本写回。返回是否真的写进了宿主字典（不是"已落盘"）。</summary>
        internal static bool Save(PiracyLedger ledger)
        {
            if (ledger == null) return false;
            try
            {
                PlayerStore store = PlayerStore.Instance;
                if (store == null || store.itemDisplayNameCache == null)
                {
                    WarnNotReady("write");
                    return false;
                }
                ledger.World = CurrentWorld();          // 写回的那一刻钉住当前世界
                string encoded = ArcPiracyPolicy.Encode(ledger);
                store.itemDisplayNameCache[Key] = encoded;
                _warnedNotReady = false;
                return true;
            }
            catch (Exception e)
            {
                ArcLog.Error("piracy ledger write failed", e);
                return false;
            }
        }

        private static PiracyLedger NewLedger()
        {
            return new PiracyLedger();
        }

        private static void WarnNotReady(string phase)
        {
            if (_warnedNotReady) return;
            _warnedNotReady = true;
            ArcLog.Warn("piracy ledger " + phase + " skipped: PlayerStore not ready");
        }
    }
}
