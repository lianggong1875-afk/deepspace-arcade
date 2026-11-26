using System;
using System.Collections.Generic;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 005 · 原生计价桥（现价 / 刷新价 / 议价价）。
    ///
    /// 003 的价格桥是**全局**后置补丁：一句 <c>GameItem.IsTag(string)</c> 的后置就让 selector
    /// 被任意原版或外部 <c>NegociationData</c> 借用。这里改成三处**只认真实调用点**的窄接缝：
    ///
    ///   · <c>GameItem.GetCurrentValue</c> 里那句 <c>IsTag(data.itemType)</c>（实装操作码是 <c>call</c>）；
    ///   · <c>GameItem.GetRefreshedValue</c> 里的同一句（实装操作码是 <c>callvirt</c>）；
    ///     ——两处都是「原位换成同栈签名的 static 比较器」：
    ///       原签名 <c>(item, selector:string) → bool</c> 换成 <c>(item, data, event) → bool</c>。
    ///       取参指令只动一条：把 <c>ldfld NegociationData::itemType</c> 换成**同一个事件局部**的
    ///       <c>ldloc</c>；价公式、<c>Math.Round</c>、原生调用次数一行不动。
    ///   · <c>GameItem.GetNegociatedValue</c> 开头插入 <c>ldarg.0 / call</c>：在原生把
    ///       Market/Innate/Final 三段合成之前，把本模组**自己挂的** Market 特征与当前活数据对账。
    ///
    /// 比较器只接管「肯定归属」的那一条数据：事件 ID 逐字属于五项白名单、事件**对象本身**就在
    /// 当前世界活动表里、还在自己的 active window 内、且 data 就是这个事件
    /// <c>negociationDatas</c> 里的那个实例。其它一切（原版事件、别家数据、同 selector 的外国
    /// 事件、别的世界留下来的对象、空池）都原样走**一次**原生 <c>IsTag</c>。
    /// </summary>
    internal static class ArcMarketPrice
    {
        // ================================================================ 接缝身份
        /// <summary>现价（<c>GetCurrentValue</c> 里那次标签比较）。</summary>
        internal const string SeamCurrent = "price>current";

        /// <summary>刷新价（<c>GetRefreshedValue</c> 里那次标签比较）。</summary>
        internal const string SeamRefreshed = "price>refreshed";

        /// <summary>议价价（<c>GetNegociatedValue</c> 入口的对账）。</summary>
        internal const string SeamNegociated = "price>nego";

        // ================================================================ 特征命名空间
        /// <summary>本模组挂上去的 Market 事件特征的**精确** id 前缀（见 <see cref="StableFeatureId"/>）。</summary>
        internal const string FeaturePrefix = "arc_market_";

        /// <summary>旧版周行情留在货上的私有特征：只做迁移清理，绝不再新增。</summary>
        internal const string LegacyFeatureId = "ARC_RELEASE_TAG";

        /// <summary>本模组 Market 特征的类别标记（便于排查，不参与判定）。</summary>
        internal const string FeatureCategory = "ARC_MARKET_FEATURE";

        // ================================================================ 一、标签比较接缝
        /// <summary>
        /// <c>GetCurrentValue</c> / <c>GetRefreshedValue</c> 那一次标签比较的替身。
        /// 栈签名与原函数完全一致：消费 <c>(item, data)</c>、再后面是我们自己压上去的事件局部，
        /// 合成 <c>(item, data, event)</c> 三参调用，返回同一个 bool。
        ///
        /// 只有「事件逐字是我们那五项 + 事件就在本世界活动表里 + 窗口内 + data 确实是它的那一条」时
        /// 才用我方语义比较精确盒装 ID；其余**一次**原生 <c>IsTag</c>，调用次数与原版相同。
        /// </summary>
        internal static bool IsTagForEvent(GameItem item, NegociationData data, StoreEvent ev)
        {
            if (item == null || data == null) return false;
            if (data.itemType != null && ArcMarketPolicy.IsArcSelector(data.itemType)
                && IsOwnLiveEvent(ev) && OwnsData(ev, data))
            {
                // 原版物品类型字符串在上面那两个前缀比较里就被挡掉了，热路径几乎没有额外开销。
                return MatchOwnItem(data.itemType, item);
            }
            // 原版 / 别家事件：沿用**一次**原生 IsTag（绝不缓存、绝不写成物品标签）
            return item.IsTag(data.itemType);
        }

        /// <summary>
        /// 事件是不是「我们自己那五项之一、并且此刻就活在本世界活动表里」。
        /// 认对象身份而不是只认 ID：换档 / 换世界后留在别处的那一份不会被当成当前世界的事件。
        /// </summary>
        internal static bool IsOwnLiveEvent(StoreEvent ev)
        {
            if (ev == null) return false;
            if (!ArcMarketPolicy.IsArcEventId(ev.identifier)) return false;
            StoreEventManager mgr = ArcMarket.Manager();
            if (mgr == null) return false;
            List<StoreEvent> active = ArcMarket.ActiveOf(mgr);
            if (active == null) return false;
            for (int i = 0; i < active.Count; i++)
                if (ReferenceEquals(active[i], ev)) return InActiveWindow(ev);
            return false;
        }

        /// <summary>
        /// active window：与 003 同一份日号口径 —— 宿主在激活那一刻写下 <c>startDay</c>、
        /// 又把 <c>duration</c> 抄进 <c>totalDuration</c>，所以窗口是
        /// <c>[startDay, startDay + totalDuration)</c>；没有开始日或时长的（还没被宿主激活过、
        /// 或来自别的世界）一律不认。
        /// </summary>
        internal static bool InActiveWindow(StoreEvent ev)
        {
            if (ev == null) return false;
            if (ev.isPermanent) return true;
            int day = ArcMarket.Today();
            if (day < 1) return false;
            if (ev.startDay < 1 || ev.totalDuration < 1) return false;
            if (day < ev.startDay) return false;
            return day < ev.startDay + ev.totalDuration;
        }

        /// <summary>这条 data 是不是该事件 <c>negociationDatas</c> 里的那个**实例**（不是同名同值的另一个）。</summary>
        internal static bool OwnsData(StoreEvent ev, NegociationData data)
        {
            if (ev == null || data == null) return false;
            List<NegociationData> datas = ev.negociationDatas;
            if (datas == null) return false;
            for (int i = 0; i < datas.Count; i++)
                if (ReferenceEquals(datas[i], data)) return true;
            return false;
        }

        /// <summary>selector 与**精确盒装成品盘**（正盗同口径、不看真伪/新旧）的匹配。</summary>
        internal static bool MatchOwnItem(string selector, GameItem item)
        {
            return ArcMarket.MatchMarketSelector(selector, item);
        }

        // ================================================================ 二、议价数据归属
        /// <summary>
        /// <c>NegociationData.IsNegociationDataAffectItem(GameItem)</c> 的归属判定。
        ///
        /// 这个方法**只看得到 data 自己**，看不到它属于哪条事件；所以归属靠当前世界的自家事件
        /// 现查：活动表里（价格真正生效的那一份）或未来队列里（原版排期问询也会走到）确实存在
        /// 一个五项白名单事件，它的 <c>negociationDatas</c> 里正好有这个实例。
        /// 查不到 = 不是我们的 → 交回原版方法。
        /// </summary>
        internal static bool AffectsItem(NegociationData data, GameItem item)
        {
            if (data == null || item == null) return false;
            if (!ArcMarketPolicy.IsArcSelector(data.itemType)) return false;
            if (OwningLiveEvent(data) == null) return false;
            return MatchOwnItem(data.itemType, item);
        }

        /// <summary>这条 data 当前属于哪个自家事件（活动优先，其次未来队列）；没有返回 null。</summary>
        internal static StoreEvent OwningLiveEvent(NegociationData data)
        {
            if (data == null) return null;
            StoreEventManager mgr = ArcMarket.Manager();
            if (mgr == null) return null;
            List<StoreEvent> active = ArcMarket.ActiveOf(mgr);
            if (active != null)
            {
                for (int i = 0; i < active.Count; i++)
                {
                    StoreEvent ev = active[i];
                    if (ev == null || !OwnsData(ev, data)) continue;
                    if (IsOwnLiveEvent(ev)) return ev;
                }
            }
            // 原版 IsItemAffectedByThisEvent 也会被排期中（未激活）的事件问到：那时只认身份，不认窗口。
            List<StoreEvent> future = null;
            try { future = mgr.futurEvents; } catch { }
            if (future != null)
            {
                for (int i = 0; i < future.Count; i++)
                {
                    StoreEvent ev = future[i];
                    if (ev == null) continue;
                    if (!ArcMarketPolicy.IsArcEventId(ev.identifier)) continue;
                    if (OwnsData(ev, data)) return ev;
                }
            }
            return null;
        }

        // ================================================================ 三、议价特征对账
        /// <summary>
        /// <c>GetNegociatedValue</c> 入口的对账：在原生合成 Market/Innate/Final **之前**，
        /// 把本模组自己挂的 Market 特征与当前活数据对齐。
        ///
        /// 清 / 校正的六类：空池（事件还在但数据没了）、负分残留（低迷过期）、重复（同一 id 两条）、
        /// 过期（事件不在活动表或窗口已过）、调换世界（事件对象不在本世界活动表）、非盒装被附脏数据。
        /// **只碰**自己的命名空间：<see cref="LegacyFeatureId"/> 与 <see cref="FeaturePrefix"/>；
        /// 别家同结构特征、原版另加数一行不动。
        /// </summary>
        internal static void ReconcileNegociated(GameItem item)
        {
            if (item == null) return;
            try { ReconcileItem(item); }
            catch (Exception e) { ArcLog.Warn("market price reconcile failed: " + e.Message); }
        }

        /// <summary>读档后的一次性清点（见 ArcMarket.ResyncStock）。逐件对账，幂等。</summary>
        internal static void ReconcileStock()
        {
            try
            {
                ArcScan.Each(delegate (GameItem it)
                {
                    try { ReconcileItem(it); }
                    catch (Exception e) { ArcLog.Warn("market price stock item failed: " + e.Message); }
                });
            }
            catch (Exception e) { ArcLog.Error("market price stock sweep failed", e); }
        }

        private static void ReconcileItem(GameItem item)
        {
            List<ItemFeature> list = item == null ? null : item.itemFeatures;
            if (list == null || list.Count == 0) return;
            if (!HasOwnFeature(list)) return;                 // 绝大多数物品在这里一次扫描就退出

            bool boxedKnown = false;
            bool boxed = false;
            bool allowed = FeaturesAllowed();
            int removed = 0;
            int corrected = 0;
            HashSet<string> kept = new HashSet<string>(StringComparer.Ordinal);

            // 倒序：一边判定一边删，不动别的元素；重复里保留最后一条（= 最近一次议价挂上的那条）。
            for (int i = list.Count - 1; i >= 0; i--)
            {
                ItemFeature f = list[i];
                if (f == null) continue;
                string id = f.identifier;
                if (!IsOwnFeatureId(id)) continue;            // 别家的：一概不碰
                if (string.Equals(id, LegacyFeatureId, StringComparison.Ordinal))
                {
                    // 旧版周行情的私有特征：迁移清理，绝不继续生效。
                    list.RemoveAt(i);
                    removed++;
                    continue;
                }
                if (!allowed)
                {
                    // 议价入口的对账缝没织上：宁可不打折，也绝不留下会改价的特征。
                    list.RemoveAt(i);
                    removed++;
                    continue;
                }
                string eventId, selector;
                if (!TrySplitFeatureId(id, out eventId, out selector))
                {
                    list.RemoveAt(i);
                    removed++;
                    continue;
                }
                if (!kept.Add(id))
                {
                    list.RemoveAt(i);                          // 重复：同一 id 只留一条
                    removed++;
                    continue;
                }
                if (!boxedKnown)
                {
                    boxedKnown = true;
                    boxed = ArcMarket.MatchMarketSelector(ArcMarketPolicy.SelectorAll, item);
                }
                if (!boxed)
                {
                    list.RemoveAt(i);                          // 非盒装（空盘、外来同前缀货）被附了脏数据
                    removed++;
                    continue;
                }
                NegociationData live = LiveData(eventId, selector);
                if (live == null)
                {
                    list.RemoveAt(i);                          // 空池 / 已过期 / 换了世界
                    removed++;
                    continue;
                }
                if (f.GetCurrentValueMod() != live.value)
                {
                    f.SetValueModifier(live.value);
                    f.SetPreExposedValueMod(live.value, true);
                    corrected++;
                }
            }
            if (removed > 0 || corrected > 0)
                ArcLog.Info("market price reconcile: -" + removed + " cleared, " + corrected + " corrected");
        }

        private static bool HasOwnFeature(List<ItemFeature> list)
        {
            for (int i = 0; i < list.Count; i++)
            {
                ItemFeature f = list[i];
                if (f != null && IsOwnFeatureId(f.identifier)) return true;
            }
            return false;
        }

        /// <summary>id 是否落在本模组的确切命名空间里（<c>arc_market_*</c> 与旧 tag，逐字）。</summary>
        internal static bool IsOwnFeatureId(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            if (string.Equals(id, LegacyFeatureId, StringComparison.Ordinal)) return true;
            return id.StartsWith(FeaturePrefix, StringComparison.Ordinal);
        }

        /// <summary>
        /// <c>arc_market_&lt;五项事件 id 之一&gt;_&lt;selector&gt;</c> 的**有限白名单**拆解。
        /// 事件 id 必须逐字命中 003 那五项；拆不出来就不是我们的（清掉，不猜）。
        /// </summary>
        internal static bool TrySplitFeatureId(string id, out string eventId, out string selector)
        {
            eventId = null;
            selector = null;
            if (string.IsNullOrEmpty(id)) return false;
            if (!id.StartsWith(FeaturePrefix, StringComparison.Ordinal)) return false;
            string[] ids = ArcMarketPolicy.ArcEventIds;
            for (int i = 0; i < ids.Length; i++)
            {
                string head = FeaturePrefix + ids[i] + "_";
                if (id.Length <= head.Length) continue;
                if (!id.StartsWith(head, StringComparison.Ordinal)) continue;
                eventId = ids[i];
                selector = id.Substring(head.Length);
                return true;
            }
            return false;
        }

        /// <summary>当前世界里那条**活着**的事件里、与我们 selector 逐字相同的那一条数据。</summary>
        internal static NegociationData LiveData(string eventId, string selector)
        {
            StoreEvent ev = LiveEventById(eventId);
            if (ev == null) return null;
            List<NegociationData> datas = ev.negociationDatas;
            if (datas == null) return null;
            for (int i = 0; i < datas.Count; i++)
            {
                NegociationData d = datas[i];
                if (d == null || d.itemType == null) continue;
                if (!string.Equals(d.itemType, selector, StringComparison.Ordinal)) continue;
                return d;
            }
            return null;
        }

        /// <summary>活动表里 id 逐字相等、且还在 active window 内的那个事件对象。</summary>
        internal static StoreEvent LiveEventById(string eventId)
        {
            if (string.IsNullOrEmpty(eventId)) return null;
            StoreEventManager mgr = ArcMarket.Manager();
            if (mgr == null) return null;
            List<StoreEvent> active = ArcMarket.ActiveOf(mgr);
            if (active == null) return null;
            for (int i = 0; i < active.Count; i++)
            {
                StoreEvent ev = active[i];
                if (ev == null || ev.identifier == null) continue;
                if (!string.Equals(ev.identifier, eventId, StringComparison.Ordinal)) continue;
                if (!InActiveWindow(ev)) continue;
                return ev;
            }
            return null;
        }

        /// <summary>
        /// 议价入口那条对账缝是否真的织上了。没织上就整批不挂特征 —— fail closed：
        /// 价格退回纯原生（宁可不打折，也不给一张错的成交价）。
        /// </summary>
        internal static bool FeaturesAllowed()
        {
            return ArcMarketSeams.IsWoven(SeamNegociated);
        }

        /// <summary>
        /// 稳定特征 id：同一事件 + 同一 selector 永远同一个 id（重复进入议价区不叠两层）。
        /// 命名空间与 <see cref="TrySplitFeatureId"/> 严格配对。
        /// </summary>
        internal static string StableFeatureId(StoreEvent ev, NegociationData data)
        {
            string a = ev == null ? "?" : (ev.identifier ?? "?");
            string b = data == null ? "?" : (data.itemType ?? "?");
            return FeaturePrefix + a + "_" + b;
        }
    }
}
