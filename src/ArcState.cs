using System;
using System.Collections.Generic;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 银狼线的持久状态。
    ///
    /// 存储位置：PlayerStore.itemDisplayNameCache —— 原版 public Dictionary&lt;string,string&gt;，
    /// 会被 ES3 连同存档一起写出/读回。不新增存档字段，不碰存档结构；
    /// 卸载模组后残留的只是一条用不到的键，老存档第一次进店时会自愈成"未引导"。
    ///
    /// 与 ArcRelease 的 <c>__arcade_state__</c> 分开两个键，互不覆盖：
    ///   · 那个存的是"本周热销是哪款"（每周被整条重写）
    ///   · 这个存的是银狼的剧情与订单状态（增量追加）
    ///
    /// 格式：竖线分隔。
    ///   · 纯标记       sw_intro_done
    ///   · 带值条目     sw_supply_day=12   sw_pack=3
    /// Has() 只匹配纯标记，GetValue() 只读 k=v，互不干扰。
    ///
    /// **写回执必须可核实**（006）：本类以前所有 setter 都是 void，写失败只留一条日志，
    /// 调用方于是把「我调了 Set」当成「状态已经是新的」。现在每个写入口都返回 bool，
    /// 而且**写完立刻从 PlayerStore 的字典里读回来比对** —— 只有读回一致才算写成功。
    /// 交付回执（sw_pack_done / sw_pack_lock）正是靠这一点决定「能不能继续铸下一件」。
    /// </summary>
    internal static class ArcState
    {
        private const string Key = "__arcade_sw__";

        // ---------------------------------------------------------------- 标记
        /// <summary>首次引导剧情已经走完（同时代表名片号码已解锁）。</summary>
        internal const string FlagIntroDone = "sw_intro_done";
        /// <summary>电话下过单、货还没送到（挡住重复下单）。</summary>
        internal const string FlagPackPending = "sw_pack_pending";

        // ---------------------------------------------------------------- 带值条目
        /// <summary>上次定期供货发生在第几天。</summary>
        internal const string VarLastSupplyDay = "sw_supply_day";
        /// <summary>待送货上门的包裹类型（ArcSilverWolf.PackType 的整数值）。</summary>
        internal const string VarPendingPack = "sw_pack";
        /// <summary>这一单已经**实际落位并确认**的件数（逐件回执，重入/异常都不会重复发）。</summary>
        internal const string VarPendingPackDone = "sw_pack_done";
        /// <summary>这一单的货单快照（逗号分隔的物品 id）—— 下单时定下来，交付只补未交件。</summary>
        internal const string VarPendingPackItems = "sw_pack_items";
        /// <summary>这一单的稳定编号（下单时分配一次，之后不再变）。</summary>
        internal const string VarPendingPackOrder = "sw_pack_order";
        /// <summary>编号分配器：下一个可用的订单号（只增不减）。</summary>
        internal const string VarPendingPackSeq = "sw_pack_seq";
        /// <summary>
        /// 「已经落位、但回执还没写成功」的那一件：<c>订单号:件号:物品id</c>。
        /// 它只是**待补写**的补记账线索，绝不等于「这一件已经交过、可以少发一件货」以外的任何授权：
        /// 见到它时先补写 done，补写成功才继续；补写不成功就停手，绝不再铸一件。
        /// </summary>
        internal const string VarPendingPackLock = "sw_pack_lock";
        /// <summary>已经为哪一单补全过快照（旧档没有 manifest 时只允许补一次）。</summary>
        internal const string VarPendingPackHeal = "sw_pack_heal";
        /// <summary>这一单最早应送达的游戏天数（下单时记 today + 1；用于漏客/打烊后的次日优先补排）。</summary>
        internal const string VarPendingPackDueDay = "sw_pack_due";

        /// <summary>订单号起点：老存档没有 sw_pack_seq 时从这里开始发号。</summary>
        internal const int FirstPackOrderId = 1000;

        /// <summary>
        /// 每次都从 itemDisplayNameCache 现读，不做进程内缓存。
        /// 缓存只省一次字典查找，代价却是一整类"我明明改了状态它却按旧值走"的时序 bug。
        /// </summary>
        internal static string Read()
        {
            PlayerStore store = ArcHost.Store;
            if (store != null && store.itemDisplayNameCache != null)
            {
                string value;
                if (store.itemDisplayNameCache.TryGetValue(Key, out value)) return value ?? "";
            }
            return "";
        }

        internal static bool Has(string flag)
        {
            if (string.IsNullOrEmpty(flag)) return false;
            string s = Read();
            if (string.IsNullOrEmpty(s)) return false;
            string[] parts = s.Split('|');
            for (int i = 0; i < parts.Length; i++)
                if (parts[i] == flag) return true;
            return false;
        }

        /// <summary>置一个纯标记并**核实**：返回 true 只表示「读回来确实在里面」。</summary>
        internal static bool Set(string flag)
        {
            if (string.IsNullOrEmpty(flag)) return false;
            try
            {
                if (Has(flag)) return true;
                string s = Read();
                if (!Write(string.IsNullOrEmpty(s) ? flag : s + "|" + flag)) return false;
                return Has(flag);
            }
            catch (Exception e) { ArcLog.Error("arcade state set failed (" + flag + ")", e); return false; }
        }

        /// <summary>去掉一个纯标记并核实：返回 true 只表示「读回来确实已经不在了」。</summary>
        internal static bool Clear(string flag)
        {
            if (string.IsNullOrEmpty(flag)) return false;
            try
            {
                string s = Read();
                if (string.IsNullOrEmpty(s)) return true;
                bool had = false;
                List<string> keep = new List<string>();
                string[] parts = s.Split('|');
                for (int i = 0; i < parts.Length; i++)
                {
                    string part = parts[i];
                    if (string.IsNullOrEmpty(part)) continue;
                    if (part == flag) { had = true; continue; }
                    keep.Add(part);
                }
                if (!had) return true;
                if (!Write(string.Join("|", keep.ToArray()))) return false;
                return !Has(flag);
            }
            catch (Exception e) { ArcLog.Error("arcade state clear failed (" + flag + ")", e); return false; }
        }

        /// <summary>写一个 k=v 并核实：返回 true 只表示「读回来确实是这个值」。</summary>
        internal static bool SetValue(string key, int value)
        {
            if (string.IsNullOrEmpty(key)) return false;
            try
            {
                string s = Read();
                string prefix = key + "=";
                List<string> keep = new List<string>();
                string[] parts = s.Split('|');
                for (int i = 0; i < parts.Length; i++)
                {
                    string part = parts[i];
                    if (string.IsNullOrEmpty(part)) continue;
                    if (part.StartsWith(prefix, StringComparison.Ordinal)) continue;
                    keep.Add(part);
                }
                keep.Add(prefix + value);
                if (!Write(string.Join("|", keep.ToArray()))) return false;
                return GetValue(key, int.MinValue) == value;
            }
            catch (Exception e) { ArcLog.Error("arcade state SetValue failed (" + key + ")", e); return false; }
        }

        internal static int GetValue(string key, int fallback)
        {
            if (string.IsNullOrEmpty(key)) return fallback;
            string s = Read();
            if (string.IsNullOrEmpty(s)) return fallback;
            string[] parts = s.Split('|');
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                if (eq != key.Length) continue;
                if (string.CompareOrdinal(part, 0, key, 0, eq) != 0) continue;
                int v;
                if (int.TryParse(part.Substring(eq + 1), out v)) return v;
            }
            return fallback;
        }

        /// <summary>
        /// 存一段短文本（`|` 与 `=` 是格式分隔符，落盘前会被替换掉）。
        /// 只用于「这一单的货单」「这一单的补记账线索」这类必须跟存档一起走的小数据，不写文件。
        /// </summary>
        internal static bool SetText(string key, string value)
        {
            if (string.IsNullOrEmpty(key)) return false;
            try
            {
                string clean = value ?? "";
                clean = clean.Replace("|", "/").Replace("=", "-");
                string s = Read();
                string prefix = key + "=";
                List<string> keep = new List<string>();
                string[] parts = s.Split('|');
                for (int i = 0; i < parts.Length; i++)
                {
                    string part = parts[i];
                    if (string.IsNullOrEmpty(part)) continue;
                    if (part.StartsWith(prefix, StringComparison.Ordinal)) continue;
                    keep.Add(part);
                }
                if (clean.Length > 0) keep.Add(prefix + clean);
                if (!Write(string.Join("|", keep.ToArray()))) return false;
                // 空值等于「这一条不存在」：两种落盘形态都算核实通过。
                string readBack = GetText(key, null);
                if (clean.Length == 0) return string.IsNullOrEmpty(readBack);
                return string.Equals(readBack, clean, StringComparison.Ordinal);
            }
            catch (Exception e) { ArcLog.Error("arcade state SetText failed (" + key + ")", e); return false; }
        }

        internal static string GetText(string key, string fallback)
        {
            if (string.IsNullOrEmpty(key)) return fallback;
            string s = Read();
            if (string.IsNullOrEmpty(s)) return fallback;
            string[] parts = s.Split('|');
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                if (eq != key.Length) continue;
                if (string.CompareOrdinal(part, 0, key, 0, eq) != 0) continue;
                return part.Substring(eq + 1);
            }
            return fallback;
        }

        /// <summary>
        /// 给新订单取一个稳定编号并**立刻落盘核实**。
        /// 失败（PlayerStore 还没就绪 / 字典写不进去）时返回 false，调用方必须据此**拒绝接单** ——
        /// 没有编号的待单就是坏单，不能先挂上再补。
        /// </summary>
        internal static bool TryNextPackOrderId(out int orderId)
        {
            orderId = 0;
            try
            {
                int seq = GetValue(VarPendingPackSeq, FirstPackOrderId);
                if (seq < FirstPackOrderId) seq = FirstPackOrderId;
                int next = seq + 1;
                if (!SetValue(VarPendingPackSeq, next)) return false;
                if (GetValue(VarPendingPackSeq, int.MinValue) != next) return false;
                orderId = seq;
                return true;
            }
            catch (Exception e) { ArcLog.Error("arcade state next order id failed", e); return false; }
        }

        private static bool Write(string next)
        {
            return ArcSaveStore.WriteRaw(Key, next);
        }
    }

    /// <summary>
    /// 通用命名空间化私有键持久层（底层落盘于 PlayerStore.itemDisplayNameCache，写后回读核实）。
    /// 供未来新子系统零样板存取独立私有存档键，彻底避免重复手写拆串与空判逻辑。
    /// </summary>
    internal static class ArcSaveStore
    {
        internal static string ReadRaw(string stateKey)
        {
            if (string.IsNullOrEmpty(stateKey)) return "";
            PlayerStore store = ArcHost.Store;
            if (store == null || store.itemDisplayNameCache == null) return "";
            string val;
            return store.itemDisplayNameCache.TryGetValue(stateKey, out val) ? (val ?? "") : "";
        }

        internal static bool WriteRaw(string stateKey, string value)
        {
            if (string.IsNullOrEmpty(stateKey)) return false;
            PlayerStore store = ArcHost.Store;
            if (store == null || store.itemDisplayNameCache == null)
            {
                ArcLog.Warn("save store write skipped (" + stateKey + "): PlayerStore not ready");
                return false;
            }
            string v = value ?? "";
            store.itemDisplayNameCache[stateKey] = v;
            string readBack;
            if (!store.itemDisplayNameCache.TryGetValue(stateKey, out readBack)) return false;
            return string.Equals(readBack, v, StringComparison.Ordinal);
        }

        internal static Dictionary<string, string> ReadMap(string stateKey, char sep = ';')
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.Ordinal);
            string raw = ReadRaw(stateKey);
            if (string.IsNullOrEmpty(raw)) return map;
            string[] parts = raw.Split(sep);
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i];
                if (string.IsNullOrEmpty(p)) continue;
                int eq = p.IndexOf('=');
                if (eq <= 0) continue;
                map[p.Substring(0, eq)] = p.Substring(eq + 1);
            }
            return map;
        }

        internal static bool WriteMap(string stateKey, Dictionary<string, string> map, char sep = ';')
        {
            if (map == null || map.Count == 0) return WriteRaw(stateKey, "");
            List<string> pairs = new List<string>(map.Count);
            foreach (KeyValuePair<string, string> kv in map)
                if (!string.IsNullOrEmpty(kv.Key)) pairs.Add(kv.Key + "=" + (kv.Value ?? ""));
            return WriteRaw(stateKey, string.Join(sep.ToString(), pairs.ToArray()));
        }
    }
}
