using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 发行里程碑、周行情、PGA 与随机低迷 —— 全部走原版 <see cref="StoreEvent"/> 通道。
    ///
    /// 为什么不用自己的静态字段存行情（旧实现的做法）：
    ///   · 旧版把「本周热销」放在进程静态字段里，只在物品工厂那一刻挂一条私有特征；
    ///     换档、读档、周中解锁都会读到别的世界的结论。
    ///   · 原版的价格已经有两套成熟通道：进行中事件的 <c>negociationDatas</c>（现价／刷新价按
    ///     <c>IsTag</c> 匹配）与 <c>ItemFeature.ValueStage.Market</c>（议价价按事件特征）。
    ///     所以这一版把所有市场修正都做成**真的原版事件**，日程状态全部落存档。
    ///
    /// 四件事分开记账，绝不互相冒充：
    ///   排程（futurEvents 里的一条）／激活（activeEvents 里的一条）／
    ///   已公开（StoreEvent.IsKnown）／价格（激活事件上的 negociationDatas）。
    ///
    /// 触发面只有两处：真实存档读入（Load）与宿主真实的 <c>StoreEventManager.OnDayStart</c>。
    /// 没有每帧轮询、没有懒构造的 Singleton 兜底：<c>StoreStation</c> / <c>PlayerStore</c>
    /// 的 getter 都会在实例为空时 <c>new</c> 一个空世界，所以这里只读它们的私有静态实例字段。
    /// </summary>
    internal static class ArcMarket
    {
        /// <summary>装日程的存档键。与银狼的 <c>__arcade_sw__</c> 分开，互不覆盖。</summary>
        private const string StateKey = "__arcade_market__";

        /// <summary>原版普通事件容量上限（<c>HandleNewEventNormale</c> 里的那个 3）。</summary>
        private const int NormalCapacity = 3;

        private static bool _hooked;
        private static readonly HostRandom _rng = new HostRandom();

        private sealed class HostRandom : IArcRandom
        {
            public int Range(int minInclusive, int maxInclusive)
            {
                try { return RNG.GetRandomInt(minInclusive, maxInclusive); }
                catch { return minInclusive; }
            }
        }

        // ================================================================ 注册
        internal static void Register()
        {
            if (_hooked) return;
            try
            {
                ModHook.OnGameLoadedNormal += OnGameLoaded;
                _hooked = true;
                ArcLog.Info("market hooked (weekly / pga / news / glut) seams=" + ArcMarketSeams.DescribeState());
            }
            catch (Exception e) { ArcLog.Error("ArcMarket.Register failed", e); }
        }

        private static void OnGameLoaded()
        {
            try
            {
                // 读档不是新的一天：日程补齐由 ArcRelease.Refresh(day, "load") 走一次 RunDay。
                // 这里只清理旧版挂在货上的私有特征。
                ResyncStock();
            }
            catch (Exception e) { ArcLog.Error("market restore on load failed", e); }
        }

        // ================================================================ 存档状态
        internal static ArcMarketSchedule Load()
        {
            try
            {
                PlayerStore store = StoreOrNull();
                if (store != null && store.itemDisplayNameCache != null)
                {
                    string raw;
                    if (store.itemDisplayNameCache.TryGetValue(StateKey, out raw))
                        return ArcMarketPolicy.Decode(raw);
                }
            }
            catch (Exception e) { ArcLog.Error("market state read failed", e); }
            return new ArcMarketSchedule();
        }

        /// <summary>
        /// 落盘并**读回核对**：写进去的那串必须原样读得回来。
        /// 日程是唯一事实来源，所以「写没写进去」不能靠假设 —— 抽签结果如果没真的落到存档里，
        /// 调用方必须立刻停手（不排队、不激活），而不是事后按一份读不到的日程继续做。
        /// </summary>
        private static bool Save(ArcMarketSchedule s)
        {
            string encoded = ArcMarketPolicy.Encode(s);
            try
            {
                PlayerStore store = StoreOrNull();
                if (store == null || store.itemDisplayNameCache == null)
                {
                    ArcLog.Warn("market state write skipped: store not loaded");
                    return false;
                }
                store.itemDisplayNameCache[StateKey] = encoded;
                string back;
                if (!store.itemDisplayNameCache.TryGetValue(StateKey, out back)
                    || !string.Equals(back, encoded, StringComparison.Ordinal))
                {
                    ArcLog.Error("market state write not verified: the store did not keep what was written");
                    return false;
                }
                return true;
            }
            catch (Exception e) { ArcLog.Error("market state write failed", e); return false; }
        }

        // ================================================================ 日程推进
        /// <summary>
        /// 执行第 day 天的计划。**幂等**：日程状态决定要不要做事，重复调用不会双排、双激活。
        /// 只有两个调用方：真实存档读入（source = "load"）与宿主真实的
        /// <c>StoreEventManager.OnDayStart</c> 前缀（source = "daystart"）。
        ///
        /// 次序是硬的：**先**把抽样结果落存档，**再**按已保存的状态补齐激活。
        /// 于是「抽样之后、激活之前」抛错、或同一天被重入，都不会重抽一次、也不会双排一条。
        /// </summary>
        internal static void RunDay(int day, string source)
        {
            // 唯一的外部调用方是读档（ArcRelease.Refresh -> "load"）。这里仍按 source 推导两件时序事实，
            // 免得哪天有人拿 "daystart" 从外面调进来，就在原生 countdown 之前排了队。
            bool fromDayStart = string.Equals(source, "daystart", StringComparison.Ordinal);
            RunDayCore(day, source, fromDayStart, !fromDayStart, null);
        }

        /// <summary>
        /// 宿主 <c>StoreEventManager.OnDayStart</c> 的**前缀**（带 Harmony 的 <c>__instance</c>）。
        ///
        /// 这个方法体里的第一句就是 <c>HandleFuturEvent()</c>，而它做的第一件事是把未来队列里
        /// **每一条**的 wait 减一；减到 0 就当场 <c>ActivateEvent</c>（那一句第一件事是
        /// <c>IsKnown = true</c>，对未揭晓的 PGA 就是提前公开 + 没有 +50 的错价）。
        /// 所以：这个时刻**绝不新排**未来队列 —— 今天排的 wait=1 会被今天这一轮立刻吃掉。
        /// 新条目一律留到 <see cref="QueuePgaAfterCountdown"/>（同一方法的后置）再排。
        ///
        /// <paramref name="mgr"/> 是这一次 <c>OnDayStart</c> 的真正接收者：它不是当前世界装载的那个
        /// manager 时一律什么都不做（绝不把日程写进别的档）。
        /// </summary>
        internal static void RunDayBeforeCountdown(int day, StoreEventManager mgr)
        {
            RunDayCore(day, "daystart", true, false, mgr);
        }

        /// <summary>
        /// 宿主 <c>OnDayStart</c> 的后置：这一轮的原生 countdown 已经跑完（本轮的 wait 都减过一次，
        /// 该到期的也都到期了）。此刻才把新的 PGA 排进去，于是它的 wait 活到**下一个**日推进。
        /// 仍然在 <c>StoreStation.StartDay</c> 后续那几句（帮派 / 订单 / 玩家请求）之前。
        /// </summary>
        internal static void QueuePgaAfterCountdown(int day, StoreEventManager mgr)
        {
            if (day < 1) return;
            try
            {
                StoreStation station = StationOrNull();
                if (station == null) return;
                if (mgr == null || !ReferenceEquals(station.storeEventManager, mgr)) return;
                if (!StoreReady()) return;
                QueuePgaIfAhead(mgr, Load(), day);
            }
            catch (Exception e) { ArcLog.Error("market pga queue failed (day " + day + ")", e); }
        }

        private static void RunDayCore(int day, string source, bool fromDayStart, bool allowQueue, StoreEventManager mgr)
        {
            if (day < 1) return;
            try
            {
                StoreStation station = StationOrNull();
                if (station == null) return;                      // 世界还没建：不懒造，直接不动
                StoreEventManager live = station.storeEventManager;
                if (live == null) return;
                // 不带 manager 的调用（读档）用世界的；带了的必须就是世界的那个，否则一律不动。
                if (mgr == null) mgr = live;
                else if (!ReferenceEquals(live, mgr)) return;
                if (!StoreReady()) return;                        // 存档还没装载：状态写不进去，不能动

                string[] keys = ArcSupply.KnownKeys();
                bool[] genuine = ArcSupply.GenuineAllowedMask(day);
                if (keys == null || genuine == null || genuine.Length != keys.Length)
                {
                    // 配套数组对不上就停止：绝不把「缺资格 mask」当成全部允许。
                    ArcLog.Error("market day skipped: eligibility mask does not match the title table ("
                                 + (genuine == null ? -1 : genuine.Length) + " vs " + (keys == null ? -1 : keys.Length) + ")");
                    return;
                }

                ArcMarketSchedule before = Load();
                ArcMarketDayPlan plan = ArcMarketPolicy.PlanDay(day, before, keys, genuine, _rng);

                ArcMarketSchedule after = before.Clone();
                ArcMarketPolicy.ApplyPlan(after, plan, day, keys, genuine);
                if (!Save(after))
                {
                    // 抽签结果没真的落进存档：这一轮什么都不生成。
                    // 否则下一次进到同一天会按「没抽过」重抽一遍，抽出来的日子与队列就再也对不上。
                    ArcLog.Error("market day " + day + " (" + source + "): schedule not persisted, nothing queued or activated");
                    return;
                }

                int activated = 0;
                activated += ReconcileWeekly(mgr, after, day);
                activated += ReconcilePga(mgr, after, day, fromDayStart, allowQueue);
                activated += ReconcileNews(mgr, after, day);

                if (plan.WeeklySwitch || plan.PgaRoll || plan.PublishLeakNews || plan.PublishReleaseNews
                    || plan.MarkLeakMissed || plan.MarkReleaseMissed || activated > 0)
                {
                    ArcLog.Info("market day " + day + " (" + source + "): weekly=" + after.WeeklyTitle
                        + "/w" + after.WeeklyWeek
                        + ", pga=" + after.PgaDay + (after.PgaRolled ? "" : "?")
                        + ", leak=" + after.NewsLeakDay + ", release=" + after.NewsReleaseDay
                        + ", activated=" + activated
                        + (plan.PgaQueueDays > 0 ? ", pga queued in " + plan.PgaQueueDays : ""));
                }
            }
            catch (Exception e) { ArcLog.Error("market RunDay failed (day " + day + ")", e); }
        }

        /// <summary>本周行情：已保存的标题是唯一依据；事件不在就补一条，时长只给本周剩下的天数。</summary>
        private static int ReconcileWeekly(StoreEventManager mgr, ArcMarketSchedule s, int day)
        {
            if (s.WeeklyWeek != ArcMarketPolicy.WeekOf(day)) return 0;

            ArcDiscs.Title title = ArcDiscs.Find(s.WeeklyTitle);
            if (title == null)
            {
                // 本周没有合格候选：旧事件不许留下来顶位。
                DeactivateOur(mgr, ArcMarketPolicy.IdWeekly);
                return 0;
            }

            int bonus = ArcMarketPolicy.HeatBonus(title.Heat);
            int duration = ArcMarketPolicy.WeekDuration(day);
            StoreEvent ev = FindActive(mgr, ArcMarketPolicy.IdWeekly);
            if (ev == null)
            {
                mgr.ActivateEvent(NewWeekly(title, bonus, day, duration));
                return 1;
            }
            // 已在：就地改写内容，绝不重新 ActivateEvent（那会扩期、也会重写 startDay）。
            RefreshWeeklyContent(ev, title, bonus);
            if (ev.duration <= 0 && !ev.isPermanent) ev.duration = duration < 1 ? 1 : duration;
            return 0;
        }

        /// <summary>
        /// PGA：绝对颁奖日 S 随存档走。未来队列里只放一条、绝对日必须是 S；
        /// 到点由宿主 <c>HandleFuturEvent</c> 执行那条（见 <see cref="ActivateFromFutureQueue"/>）。
        ///
        /// 三种入口分开处理，绝不互相冒充：
        ///   · <c>allowQueue=false</c>（<c>OnDayStart</c> 前缀）：**不排**任何新条目 —— 这一轮原生
        ///     countdown 马上就会把 wait 减一，今天排的 wait=1 今天就会到期（提前公开 + 错价）；
        ///   · <c>fromDayStart=true</c> 且正好 S：队列里那条不在这里激活，交给同一轮宿主去执行；
        ///   · <c>fromDayStart=false</c>（读档）且正好 S：读档**不**跑原生那套日推进，所以这里必须
        ///     自己把队列里那条**只消费一次**（激活 + 带 +50，两表配对移除，别人的条目一条不动）。
        /// 晚进 S+1/S+2 只补剩余天数，越过 S+2 一条都不激活。
        /// </summary>
        private static int ReconcilePga(StoreEventManager mgr, ArcMarketSchedule s, int day,
                                        bool fromDayStart, bool allowQueue)
        {
            if (!ArcMarketSeams.IsWoven(ArcMarketSeams.FutureQueue))
            {
                // 到期缝没织上：未被拦下的原版会在排期当天就把 wait 吃掉并立刻 ActivateEvent。
                // 所以这里既不排新条目，也把自己早先排过的条目收回来（只动 own PGA，别人的不动）。
                PurgeOwnPgaQueue(mgr);
            }

            if (!s.PgaRolled || s.PgaDay < 1) return 0;
            int publishDay = s.PgaDay;
            int windowEnd = ArcMarketPolicy.PgaWindowEnd(publishDay);

            if (day < publishDay)
            {
                if (!allowQueue) return 0;                      // 前缀阶段：绝不排新条目
                return QueuePgaIfAhead(mgr, s, day);
            }
            if (day > windowEnd) return 0;                       // 窗口过了：不重播、不重排

            ArcDiscs.Title winner = TitleAt(s.PgaWinnerIndex);
            StoreEvent active = FindActive(mgr, ArcMarketPolicy.IdPga);
            if (active != null)
            {
                // 已在：不续期、不重激活；只把「已激活但还没揭晓」的那条补揭晓一次。
                if (winner != null && !active.IsKnown) RevealPga(active, winner);
                return 0;
            }

            if (HasFuturePgaAt(mgr, publishDay))
            {
                if (fromDayStart) return 0;                      // 交给宿主这一轮的 HandleFuturEvent
                if (day == publishDay && ConsumeQueuedPga(mgr, s, publishDay)) return 1;
                // 晚进（S+1/S+2）或那条已经不该被消费：先把它收回来（只动 own PGA、两表配对），
                // 再按绝对窗口剩下的天数补一次，绝不顺延、绝不双激活。
                RemoveQueuedPgaAt(mgr, publishDay);
                // 收不回来（两表已经错位 / 对象对不上）就整段停手：宁可不出现，也绝不揭晓或激活半条。
                if (HasFuturePgaAt(mgr, publishDay)) return 0;
            }

            if (winner == null) return 0;                        // 没有有效标题：绝不生成半条 PGA
            int duration = ArcMarketPolicy.RemainingDays(day, windowEnd);
            mgr.ActivateEvent(NewPga(winner, day, true, duration));
            return 1;
        }

        /// <summary>
        /// 把 PGA 排进未来队列（只在原生 countdown 之后、或读档补齐时调用）。
        /// 排完当场核对宿主按自己的 <c>dayCounter</c> 写下的 <c>startDay</c>：对不上就摘掉，
        /// 绝不留下一条会走错日子的条目。
        /// </summary>
        private static int QueuePgaIfAhead(StoreEventManager mgr, ArcMarketSchedule s, int day)
        {
            if (mgr == null || s == null) return 0;
            if (!ArcMarketSeams.IsWoven(ArcMarketSeams.FutureQueue)) return 0;
            if (!s.PgaRolled || s.PgaDay < 1) return 0;
            int publishDay = s.PgaDay;
            if (publishDay <= day) return 0;
            if (TitleAt(s.PgaWinnerIndex) == null) return 0;      // 没有有效标题：不排
            if (HasFuturePgaAt(mgr, publishDay)) return 0;        // 已有一条：不重排、不续期
            if (FindActive(mgr, ArcMarketPolicy.IdPga) != null) return 0;

            StoreEvent queued = NewPga(null, day, false, ArcMarketPolicy.PgaDuration);
            mgr.QueueFuturEvent(queued, publishDay - day, false);
            if (queued.startDay != publishDay || queued.IsKnown)
            {
                RemoveQueued(mgr, queued);
                ArcLog.Error("pga queue rejected: host wrote startDay " + queued.startDay
                             + " for the persisted day " + publishDay);
                return 0;
            }
            ArcLog.Info("pga queued: day " + publishDay + " (in " + (publishDay - day) + " day(s))");
            return 1;
        }

        /// <summary>
        /// 读档正好落在 S、未来队列里还躺着那条：只消费这一条。
        /// 判定与到期缝共用 <see cref="PgaQueueVerdict"/>，失败就不激活、只把这条收回来。
        /// </summary>
        private static bool ConsumeQueuedPga(StoreEventManager mgr, ArcMarketSchedule s, int publishDay)
        {
            StoreEvent queued = FindQueuedPga(mgr, publishDay);
            if (queued == null) return false;
            ArcDiscs.Title winner;
            string deny = PgaQueueVerdict(mgr, queued, out winner);
            if (deny != null)
            {
                ArcLog.Info("queued pga not consumed on load: " + deny);
                RemoveQueued(mgr, queued);
                return false;
            }
            RevealPga(queued, winner);
            mgr.ActivateEvent(queued, false, false);
            RemoveQueued(mgr, queued);                            // 宿主这次没跑日推进，两表由我们配对收回
            ArcLog.Info("queued pga consumed on load at day " + publishDay + " (+" + ArcMarketPolicy.PgaBonus + ")");
            return true;
        }

        /// <summary>两个固定新闻：只在「实际播出的那一天」按绝对窗口的剩余天补齐，过期不重播。</summary>
        private static int ReconcileNews(StoreEventManager mgr, ArcMarketSchedule s, int day)
        {
            int n = 0;
            n += ReconcileOneNews(mgr, ArcMarketPolicy.IdNewsLeak, s.NewsLeakDay, ArcMarketPolicy.LeakWindowEnd, day);
            n += ReconcileOneNews(mgr, ArcMarketPolicy.IdNewsRelease, s.NewsReleaseDay, ArcMarketPolicy.ReleaseWindowEnd, day);
            return n;
        }

        private static int ReconcileOneNews(StoreEventManager mgr, string id, int publishedDay, int windowEnd, int day)
        {
            if (publishedDay < 1) return 0;                  // -1 未处理 / -2 已错过：都不补播
            if (day < publishedDay) return 0;                // 还没到那天
            if (day > windowEnd) return 0;                   // 窗口过了：不重播
            if (FindActive(mgr, id) != null) return 0;       // 已在：不扩期、不双激活
            int duration = ArcMarketPolicy.RemainingDays(day, windowEnd);
            mgr.ActivateEvent(NewFixedNews(id, duration));
            return 1;
        }

        // ================================================================ 报纸
        /// <summary>
        /// <c>NewsUIManager.PopulateUI</c> 里那句 <c>GetActiveEvents()</c> 的窄 wrapper：
        /// **调一次**宿主原生方法（排序与副本都是它自己的），只把结果按稳定分区重排。
        ///
        /// 原版可见项与原版次序前四不动，之后只用自己的可见新闻补余位；
        /// 隐藏项与落选的原版项殿后，于是宿主自己那句 <c>RemoveAll(isHiddenFromNewsPaper)</c>
        /// 与「全空就加 AllQuiet」照旧生效。
        /// </summary>
        internal static List<StoreEvent> PopulateSource(StoreEventManager mgr)
        {
            if (mgr == null) return new List<StoreEvent>();
            List<StoreEvent> nativeCopy = mgr.GetActiveEvents();
            if (!ArcMarketSeams.IsWoven(ArcMarketSeams.PaperPartition)) return nativeCopy;
            return PartitionPaper(nativeCopy, ArcMarketSeams.PaperSlots);
        }

        /// <summary>稳定分区（纯重排，不增不删；空项被丢掉）。</summary>
        internal static List<StoreEvent> PartitionPaper(List<StoreEvent> nativeCopy, int slots)
        {
            if (nativeCopy == null) return new List<StoreEvent>();
            int n = nativeCopy.Count;
            bool[] isArc = new bool[n];
            bool[] isHidden = new bool[n];
            for (int i = 0; i < n; i++)
            {
                StoreEvent e = nativeCopy[i];
                if (e == null) { isHidden[i] = true; continue; }
                isArc[i] = ArcMarketPolicy.IsArcEventId(e.identifier);
                isHidden[i] = e.isHiddenFromNewsPaper;
            }
            int[] order = ArcMarketPolicy.PaperOrder(isArc, isHidden, slots);
            List<StoreEvent> result = new List<StoreEvent>(n);
            for (int i = 0; i < order.Length; i++)
            {
                StoreEvent e = nativeCopy[order[i]];
                if (e != null) result.Add(e);
            }
            return result;
        }

        // ================================================================ 原版容量
        /// <summary>
        /// <c>HandleNewEventComestic</c> 里那句 <c>activeEvents.Count</c> 的窄 wrapper：
        /// 从**传进来的那个列表**现数，不写死数字。固定日程（周／PGA／两新闻）不占这条容量，
        /// 低迷照原版计。
        /// </summary>
        internal static int CountOccupiedSlots(List<StoreEvent> activeEvents)
        {
            if (activeEvents == null) return 0;
            int count = activeEvents.Count;
            for (int i = 0; i < activeEvents.Count; i++)
            {
                StoreEvent e = activeEvents[i];
                if (e == null) { count--; continue; }
                if (ArcMarketPolicy.IsFixedScheduleId(e.identifier)) count--;
            }
            return count < 0 ? 0 : count;
        }

        /// <summary>
        /// <c>GetEventCounter()</c> 的修正：只把**固定日程**排除在容量统计之外。
        /// 用真实的 <paramref name="mgr"/>（宿主 <c>this</c>），不是从别处再猜一个实例出来。
        /// </summary>
        internal static int AdjustEventCounter(StoreEventManager mgr, int original)
        {
            try
            {
                if (mgr == null) return original;
                List<StoreEvent> active = ActiveOf(mgr);
                if (active == null) return original;
                int ours = 0;
                for (int i = 0; i < active.Count; i++)
                {
                    StoreEvent ev = active[i];
                    if (ev == null) continue;
                    if (ev.eventType == StoreEvent.EventType.COSMETIC) continue;
                    if (!ArcMarketPolicy.IsFixedScheduleId(ev.identifier)) continue;   // 低迷不在其中
                    ours++;
                }
                int v = original - ours;
                return v < 0 ? 0 : v;
            }
            catch { return original; }
        }

        // ================================================================ 随机低迷（抽取）
        /// <summary>
        /// <c>HandleNewEventNormale</c> 里那句 <c>PickRandomEventByType(NORMALE)</c> 的窄 wrapper。
        ///
        /// 候选增强**不写宿主那张静态蓝图表**：那条 <c>ldsfld normalEventBlueprints</c> 之后织了一条
        /// 同栈 helper（<see cref="CandidateList"/>），它只在**这一次**调用里交回一份「原版 + 低迷」的副本。
        /// 于是宿主自己的 tracker／<c>IsEventRetired</c>／加权抽取 <c>RNG.GetOdd</c> 一行不改，
        /// 而传闻入口、别的 manager、嵌套调用看到的永远是那张没被动过的原版表。
        ///
        /// 抽中的若是自己的低迷：用**这次真实返回的那个对象**排一条 +2 天未揭晓的未来事件并返回 null，
        /// 宿主那句 <c>if (storeEvent != null ...)</c> 于是跳过当日激活。
        ///
        /// 失败一律 fail closed：缺任何一条缝就走原样抽取，最坏结果是今天没有低迷，
        /// 绝不会让低迷当日出现、也绝不会留下一条能被未拦原版提前激活的条目。
        /// </summary>
        internal static StoreEvent DrawDailyNormal(StoreEventManager mgr, StoreEvent.EventType eventType)
        {
            if (mgr == null) return null;
            if (eventType != StoreEvent.EventType.NORMALE
                || !ArcMarketSeams.IsWoven(ArcMarketSeams.DailyDraw)
                || !ArcMarketSeams.IsWoven(ArcMarketSeams.DailyCandidates)
                || !ArcMarketSeams.IsWoven(ArcMarketSeams.FutureQueue))
            {
                return mgr.PickRandomEventByType(eventType);       // 原样：候选与抽取序列跟没这项时完全一样
            }

            StoreEvent drawn;
            bool armed = ArmCandidateToken(mgr);
            try { drawn = mgr.PickRandomEventByType(eventType); }
            finally { if (armed) DisarmCandidateToken(); }         // 状态只有令牌，一次调用后一定复原

            if (drawn == null) return null;
            if (!IsGlut(drawn.identifier)) return drawn;
            DeferGlut(mgr, drawn);
            return null;
        }

        /// <summary>
        /// 抽中的低迷不当日激活：用**这次真实返回的那个对象**、**这次真实传进来的那个 manager**
        /// 排一条 +2 天的未揭晓事件（绝不再从别处猜一个 manager，那会把条目丢给另一个档）。
        /// 同日重入不二次排队；队列里已有一条未揭晓的也不双排；写不进存档就把刚排的收回。
        /// </summary>
        private static void DeferGlut(StoreEventManager mgr, StoreEvent drawn)
        {
            try
            {
                if (mgr == null || drawn == null) return;
                StoreEventManager live = Manager();
                if (live == null || !ReferenceEquals(live, mgr))
                {
                    ArcLog.Warn("disc glut not queued: the manager it was drawn from is not the live one");
                    return;
                }
                int day = Today();
                if (day < 1) return;

                ArcMarketSchedule s = Load();
                if (s.GlutScheduledDay == day)
                {
                    ArcLog.Info("disc glut already scheduled today (day " + day + "): not queued twice");
                    return;
                }
                if (HasFuture(mgr, ArcMarketPolicy.IdGlut))
                {
                    ArcMarketPolicy.NoteGlutScheduled(s, day);
                    Save(s);
                    ArcLog.Info("disc glut already in the future queue: not queued twice");
                    return;
                }

                mgr.QueueFuturEvent(drawn, ArcMarketPolicy.GlutDelayDays, false);
                if (drawn.IsKnown || drawn.startDay != day + ArcMarketPolicy.GlutDelayDays)
                {
                    // 宿主按它自己的 dayCounter 写 startDay：核不上就摘掉，绝不留错日子的一条。
                    RemoveQueued(mgr, drawn);
                    ArcLog.Error("disc glut queue rejected: startDay " + drawn.startDay
                                 + " / IsKnown " + drawn.IsKnown + " for day " + day);
                    return;
                }
                ArcMarketPolicy.NoteGlutScheduled(s, day);
                if (!Save(s))
                {
                    RemoveQueued(mgr, drawn);
                    ArcLog.Error("disc glut queue withdrawn: the scheduling state did not persist");
                    return;
                }
                ArcLog.Info("disc glut queued unknown: day " + (day + ArcMarketPolicy.GlutDelayDays)
                            + " (-" + Math.Abs(ArcMarketPolicy.GlutPenalty) + " on every boxed disc)");
            }
            catch (Exception e) { ArcLog.Error("glut defer failed", e); }
        }

        // ================================================================ 随机低迷（到期）
        /// <summary>
        /// <c>HandleFuturEvent</c> 里那句 <c>ActivateEvent(ev, false, false)</c> 的窄 wrapper。
        ///
        /// 其他事件原样交给宿主；只有自己的两条（低迷到期 / PGA 到颁奖日）在这里加判断：
        ///   · PGA：只有绝对日就是存档里那个 S 的那条才揭晓获奖作，然后照原版激活；
        ///   · 低迷：容量 / 兼容 / 锁城 / 外部冲突四项全部通过才激活。
        /// 都没通过就**什么都不做**——宿主随后照样把两个列表里的这条同步移除，
        /// 于是「不覆盖、不重抽、不顺延」，也不会出现半激活的中间态。
        /// </summary>
        internal static void ActivateFromFutureQueue(StoreEventManager mgr, StoreEvent ev, bool debugLog, bool force)
        {
            if (mgr == null || ev == null)
            {
                if (mgr != null) mgr.ActivateEvent(ev, debugLog, force);   // 原样：让宿主自己报它那句 null 错
                return;
            }
            string id = ev.identifier;
            if (IsGlut(id))
            {
                TryActivateGlutAtExpiry(mgr, ev, debugLog, force);
                return;
            }
            if (string.Equals(id, ArcMarketPolicy.IdPga, StringComparison.Ordinal))
            {
                ActivateQueuedPga(mgr, ev, debugLog, force);
                return;                     // 无论放行与否都**不**走下面那句原样激活
            }
            mgr.ActivateEvent(ev, debugLog, force);
        }

        /// <summary>
        /// 未来队列里那条 PGA 到点时的**唯一**出口。
        ///
        /// 绝不能「先揭晓、揭晓失败也照着激活」：宿主 <c>ActivateEvent</c> 的第一件事就是
        /// <c>IsKnown = true</c>，所以任何一次 fell through 都会把未揭晓的颁奖提前公开、
        /// 并且只拿到一条没有 +50 的错价（还会顺手占掉 activeEvents 的位）。
        /// 因此这里先过 <see cref="PgaQueueVerdict"/> 的全部门槛，通过才揭晓并交给宿主。
        /// 被拒就什么都不做 —— 宿主 <c>HandleFuturEvent</c> 随后照旧把两列同步移除，
        /// 于是「不 requeue、不顺延、不留半条」。
        /// </summary>
        private static void ActivateQueuedPga(StoreEventManager mgr, StoreEvent ev, bool debugLog, bool force)
        {
            ArcDiscs.Title winner;
            string deny = PgaQueueVerdict(mgr, ev, out winner);
            if (deny != null)
            {
                ArcLog.Info("queued pga not activated: " + deny);
                return;
            }
            RevealPga(ev, winner);
            mgr.ActivateEvent(ev, debugLog, force);
        }

        /// <summary>
        /// 队列里这条 PGA 今天能不能被激活（**只读**：不揭晓、不激活、不改队列）。
        /// 返回 null = 放行；否则是拒绝原因码。
        ///
        /// 门槛全部是「外部可核对的事实」，一条都不靠推理：
        ///   真实装载的 manager 就是传进来这个实例 / 它确实是当前未来队列里的**那个对象** /
        ///   存档里真的有那次抽签 / <c>startDay</c> 就是存档里的绝对 S / 今天正好是 S /
        ///   抽定的标题仍然有效 / 还没有一条同 ID 的在生效。
        /// </summary>
        internal static string PgaQueueVerdict(StoreEventManager mgr, StoreEvent ev, out ArcDiscs.Title winner)
        {
            winner = null;
            if (mgr == null || ev == null) return "no manager or event";
            if (!ArcMarketSeams.IsWoven(ArcMarketSeams.FutureQueue)) return "future-queue seam is off";
            StoreStation station = StationOrNull();
            if (station == null) return "world not loaded";
            if (!ReferenceEquals(station.storeEventManager, mgr)) return "not the live event manager";
            if (!StoreReady()) return "save not loaded";
            if (!string.Equals(ev.identifier, ArcMarketPolicy.IdPga, StringComparison.Ordinal)) return "not our pga";
            if (mgr.futurEvents == null || mgr.futurEventsDay == null) return "no future queue";
            if (mgr.futurEvents.Count != mgr.futurEventsDay.Count) return "queue lists are misaligned";
            if (!IsQueuedIn(mgr, ev)) return "not the queued object";
            if (mgr.IsEventActive(ArcMarketPolicy.IdPga)) return "already active";
            ArcMarketSchedule s = Load();
            if (!s.PgaRolled || s.PgaDay < 1) return "no persisted pga lottery";
            if (ev.startDay != s.PgaDay) return "queued for day " + ev.startDay + " but the persisted day is " + s.PgaDay;
            int day = Today();
            if (day != s.PgaDay) return "queued for day " + s.PgaDay + " but today is " + day;
            winner = TitleAt(s.PgaWinnerIndex);
            if (winner == null) return "no valid winner title";
            return null;
        }

        private static void TryActivateGlutAtExpiry(StoreEventManager mgr, StoreEvent ev, bool debugLog, bool force)
        {
            if (force) { mgr.ActivateEvent(ev, debugLog, true); return; }     // 显式强制：照原版
            string deny = GlutDenyReason(mgr, ev);
            if (deny != null)
            {
                ArcLog.Info("glut not activated: " + deny);
                return;                                                       // 宿主随后照样同步移除两列
            }
            mgr.ActivateEvent(ev, debugLog, force);
            ArcLog.Info("disc glut activated on schedule: -" + Math.Abs(ArcMarketPolicy.GlutPenalty)
                        + " on every boxed disc for " + ArcMarketPolicy.GlutDuration + " day(s)");
        }

        /// <summary>
        /// 低迷到期的准入判定（**只读**：不激活、不改队列、不重抽）。
        /// 返回 null = 放行；否则是拒绝原因码，调用方据此放弃这一次。
        ///
        /// 四项都来自宿主自己的判断，不复制任何业务：
        ///   容量（真实的 <c>GetEventCounter()</c> 要小于 3）、<c>IsEventCompatible</c>、
        ///   锁城 + <c>isBlockByLockDown</c>，以及宿主那条恒真 precheck 之后的**外部价格冲突**。
        /// </summary>
        internal static string GlutDenyReason(StoreEventManager mgr, StoreEvent ev)
        {
            if (mgr == null || ev == null) return "no manager or event";
            if (!ArcMarketSeams.IsWoven(ArcMarketSeams.FutureQueue)) return "future-queue seam is off";
            if (mgr.IsEventActive(ev.identifier)) return "already active";
            // 绝对日期：到期日必须是「排期那天 + 2」，而且今天正好是那一天。
            // 错日子的一条（旧 build、被改过的队列、读档错位）一律不激活，也绝不顺延。
            int day = Today();
            if (day < 1) return "world not loaded";
            int dueDay = ArcMarketPolicy.GlutDueDay(Load().GlutScheduledDay);
            if (dueDay >= 1 && ev.startDay != dueDay)
                return "queued for day " + ev.startDay + " but it was scheduled for " + dueDay;
            if (ev.startDay != day)
                return "queued for day " + ev.startDay + " but today is " + day;
            int counter = mgr.GetEventCounter();
            if (counter >= NormalCapacity) return "normal capacity full (" + counter + "/" + NormalCapacity + ")";
            if (!mgr.IsEventCompatible(ev)) return "incompatible with an active event";
            StoreStation station = StationOrNull();
            if (station != null && station.IsStationOnLockdown() && ev.isBlockByLockDown) return "station lockdown";
            // 宿主 IsEventCompatiblePreCheck() 恒为 true ⇒ 它自己那条「同 selector 反向价冲突」分支永远不跑。
            List<StoreEvent> conflicts = mgr.GetImcompatibleEventPreCheck(ev);
            if (conflicts != null && conflicts.Count > 0)
                return "external price conflict x" + conflicts.Count;
            return null;
        }

        /// <summary>
        /// 队列里的 PGA 到点：只有「就在当前世界未来队列里的那个对象 + 绝对日就是存档里的 S +
        /// 今天正好是 S + 抽定的标题仍然有效」才揭晓。用的判定与到期激活是同一份。
        /// </summary>
        internal static void RevealQueuedPga(StoreEvent ev)
        {
            try
            {
                ArcDiscs.Title winner;
                string deny = PgaQueueVerdict(Manager(), ev, out winner);
                if (deny != null)
                {
                    ArcLog.Warn("pga reveal skipped: " + deny);
                    return;
                }
                RevealPga(ev, winner);
            }
            catch (Exception e) { ArcLog.Warn("pga reveal failed: " + e.Message); }
        }

        // ================================================================ 事件构造
        private static StoreEvent NewWeekly(ArcDiscs.Title title, int bonus, int day, int duration)
        {
            StoreEvent ev = NewBaseEvent(ArcMarketPolicy.IdWeekly,
                ArcMarketTexts.WeeklyNewsName(title.Name),
                ArcMarketTexts.WeeklyNewsBody(title.Name));
            ev.duration = duration < 1 ? 1 : duration;
            ev.startDay = day;
            ev.totalDuration = ev.duration;
            ev.currentDay = 0;
            ev.IsKnown = true;
            ev.isHiddenFromNewsPaper = false;
            RefreshWeeklyContent(ev, title, bonus);
            return ev;
        }

        /// <summary>只改内容（名字 / 正文 / 价格项），不动时长与起始日。</summary>
        private static void RefreshWeeklyContent(StoreEvent ev, ArcDiscs.Title title, int bonus)
        {
            if (ev == null || title == null) return;
            string name = ArcMarketTexts.WeeklyNewsName(title.Name);
            ev.newsName = name;
            ev.displayName = name;
            ev.newsDescription = ArcMarketTexts.WeeklyNewsBody(title.Name);
            ev.IsKnown = true;
            ev.isHiddenFromNewsPaper = false;
            string selector = ArcMarketPolicy.SelectorFor(title.Key);
            if (ev.negociationDatas != null && ev.negociationDatas.Count == 1
                && string.Equals(ev.negociationDatas[0].itemType, selector, StringComparison.Ordinal)
                && ev.negociationDatas[0].value == bonus)
                return;
            ev.negociationDatas = new List<NegociationData>
            {
                new NegociationData(selector, bonus, ev.newsName, ev.displayName),
            };
        }

        private static StoreEvent NewPga(ArcDiscs.Title winner, int day, bool revealed, int duration)
        {
            // 未揭晓时连正文都用安全版本：这个事件对象会跟着未来队列一起进存档，
            // 所以它身上不能带任何「获奖是谁」的痕迹。
            StoreEvent ev = NewBaseEvent(ArcMarketPolicy.IdPga,
                revealed && winner != null ? ArcMarketTexts.PgaNewsName(winner.Name) : ArcMarketTexts.PgaNewsNameSafe,
                ArcMarketTexts.PgaNewsBodySafe);
            ev.duration = duration < 1 ? 1 : duration;
            ev.startDay = day;
            ev.totalDuration = ev.duration;
            ev.IsKnown = revealed;
            ev.negociationDatas = new List<NegociationData>();
            if (revealed && winner != null) RevealPga(ev, winner);
            return ev;
        }

        private static void RevealPga(StoreEvent ev, ArcDiscs.Title winner)
        {
            if (ev == null || winner == null) return;
            ev.newsName = ArcMarketTexts.PgaNewsName(winner.Name);
            ev.displayName = ev.newsName;
            ev.newsDescription = ArcMarketTexts.PgaNewsBodyRevealed(winner.Name);
            ev.negociationDatas = new List<NegociationData>
            {
                new NegociationData(ArcMarketPolicy.SelectorFor(winner.Key), ArcMarketPolicy.PgaBonus,
                                    ev.newsName, ev.displayName),
            };
        }

        private static StoreEvent NewGlutEvent()
        {
            StoreEvent ev = NewBaseEvent(ArcMarketPolicy.IdGlut, ArcMarketTexts.GlutNewsName, ArcMarketTexts.GlutNewsBody);
            ev.duration = ArcMarketPolicy.GlutDuration;
            ev.cooldown = ArcMarketPolicy.GlutCooldown;
            ev.negociationDatas = new List<NegociationData>
            {
                new NegociationData(ArcMarketPolicy.SelectorAll, ArcMarketPolicy.GlutPenalty,
                                    ev.newsName, ev.displayName),
            };
            return ev;
        }

        private static StoreEvent NewFixedNews(string id, int duration)
        {
            string name = id == ArcMarketPolicy.IdNewsLeak ? ArcMarketTexts.LeakNewsName : ArcMarketTexts.ReleaseNewsName;
            string body = id == ArcMarketPolicy.IdNewsLeak ? ArcMarketTexts.LeakNewsBody : ArcMarketTexts.ReleaseNewsBody;
            StoreEvent ev = NewBaseEvent(id, name, body);
            ev.duration = duration < 1 ? 1 : duration;
            ev.negociationDatas = new List<NegociationData>();      // 固定新闻无价
            return ev;
        }

        private static StoreEvent NewBaseEvent(string id, string newsName, string newsBody)
        {
            StoreEvent ev = new StoreEvent();
            ev.identifier = id;
            ev.newsName = newsName;
            ev.displayName = newsName;
            ev.newsDescription = newsBody;
            ev.eventType = StoreEvent.EventType.NORMALE;
            ev.eventArea = StoreEvent.EventArea.ALL;
            ev.cooldown = 0;
            ev.importance = 0;          // 报纸只补余位、日历不改原版相对次序
            ev.IsPriority = false;
            ev.isHidden = false;
            ev.isHiddenFromNewsPaper = false;
            ev.isDurationVisible = false;
            return ev;
        }

        // ================================================================ 候选副本（一次性令牌）
        /// <summary>原版普通事件蓝图形态的一条「下层区盗版盘泛滥」。</summary>
        internal static StoreEventBlueprint GlutBlueprint()
        {
            return new StoreEventBlueprint(NewGlutEvent, ArcMarketPolicy.GlutWeight, ArcMarketPolicy.IdGlut);
        }

        /// <summary>
        /// 一次性调用令牌：0 = 没有人在抽，1 = 刚好有一次抽取等着看候选副本。
        /// 令牌**绑在**设置它的那个 manager 上，用掉即清零 —— 于是嵌套调用（同一方法里接着抽的
        /// 传闻 <c>PickRumorEvent</c>）、别的 manager、以及重入都看不到这条低迷。
        /// </summary>
        private static int _candidateToken;

        /// <summary>设置令牌的那个 manager（只认当前世界真实装载的那一个）。</summary>
        private static StoreEventManager _candidateMgr;

        private static bool ArmCandidateToken(StoreEventManager mgr)
        {
            if (_candidateToken != 0) return false;                 // 已经有一次抽取在用：这次不加
            StoreEventManager live = Manager();
            if (live == null || !ReferenceEquals(live, mgr)) return false;
            _candidateMgr = mgr;
            _candidateToken = 1;
            return true;
        }

        private static void DisarmCandidateToken()
        {
            _candidateToken = 0;
            _candidateMgr = null;
        }

        /// <summary>
        /// 织在 <c>PickRandomEventByType</c> 里唯一那句 <c>ldsfld normalEventBlueprints</c> **之后**的同栈 helper。
        ///
        /// 有令牌：交回一份「宿主原版候选 + 一条低迷」的**新列表**，宿主下一句
        /// <c>Where(...).ToList()</c> 就照这份副本过滤与加权抽取；
        /// 没令牌：原样交回宿主那张表本身。
        ///
        /// 宿主那张静态 <c>normalEventBlueprints</c> 从头到尾一个字都不改：不插入、不删除，
        /// 所以别人（传闻入口、别的 manager、另一个模组）手里看见的永远是原版候选，
        /// 也不会因为「按 identifier 摘自己那条」误删同名的别家蓝图。
        /// </summary>
        internal static List<StoreEventBlueprint> CandidateList(List<StoreEventBlueprint> native)
        {
            if (native == null) return null;
            if (_candidateToken != 1) return native;                 // 不是这一次抽取：原样
            _candidateToken = 0;                                     // 一次性：用掉即失效
            StoreEventManager mgr = _candidateMgr;
            _candidateMgr = null;
            try
            {
                StoreEventManager live = Manager();
                if (mgr == null || live == null || !ReferenceEquals(live, mgr)) return native;
                List<StoreEventBlueprint> copy = new List<StoreEventBlueprint>(native.Count + 1);
                for (int i = 0; i < native.Count; i++) copy.Add(native[i]);
                copy.Add(GlutBlueprint());
                return copy;
            }
            catch (Exception e)
            {
                ArcLog.Warn("glut candidate copy failed: " + e.Message);
                return native;                                       // fail closed：只原版
            }
        }

        /// <summary>这条事件是不是「我们的低迷」（只认 ID）。</summary>
        internal static bool IsGlut(string id)
        {
            return string.Equals(id, ArcMarketPolicy.IdGlut, StringComparison.Ordinal);
        }

        // ================================================================ 价格桥接
        /// <summary>
        /// selector ↔ **精确盒装成品盘** 的唯一匹配口径（现价 / 刷新价 / 议价 / 特征对账共用）。
        ///
        /// 只看物品自己的 <c>identifier</c> 与名录里的作品键，正盗同口径、不看真伪也不看新旧；
        /// <c>MatchSelector</c> 内部已经要求「作品键在名录里」，所以同前缀的外来物品
        /// （别的模组碰巧也叫 gd_g_xxx）不会命中。
        /// 绝不把 selector 写成物品类型或标签（那会污染 tooltip 与存档 itemTypes）。
        /// </summary>
        internal static bool MatchMarketSelector(string selector, GameItem item)
        {
            if (item == null || string.IsNullOrEmpty(selector)) return false;
            try
            {
                string id = item.identifier;
                if (string.IsNullOrEmpty(id)) return false;
                return ArcMarketPolicy.MatchSelector(selector, id, ArcSupply.KnownKeys());
            }
            catch { return false; }
        }

        /// <summary>
        /// 给物品挂一条 Market 通道的事件特征（原版 <c>CreateAndAddFeatureFromEvent</c> 的等价物）。
        ///
        /// 为什么不直接复用原版：它会用 <c>TypeHelper.GetTypeDisplayName(itemType)</c> 拼公开文案，
        /// 而我们的 selector 不是原版类型，那会直接刷成一行 Translation Error。
        /// 这里改用同材质的「奢侈品」通称 —— 同作正盗一字不差，也不含半条版别线索。
        ///
        /// 只认「这条事件就是自家五项之一 + data 就在它的列表里 + 精确盒装成品盘」，
        /// 同一事件同一 selector 只挂一条；空池、重复、别家数据一条都不挂。
        /// </summary>
        internal static void AddMarketFeature(GameItem item, StoreEvent ev)
        {
            if (item == null || ev == null || ev.negociationDatas == null) return;
            try
            {
                string typeName = null;
                for (int i = 0; i < ev.negociationDatas.Count; i++)
                {
                    NegociationData data = ev.negociationDatas[i];
                    if (data == null || data.itemType == null) continue;
                    if (!ArcMarketPolicy.IsArcSelector(data.itemType)) continue;
                    if (!ArcMarketPrice.OwnsData(ev, data)) continue;
                    if (!ArcMarketPrice.MatchOwnItem(data.itemType, item)) continue;
                    // 同一个事件里同一 selector 只挂一次。
                    if (item.IsAlreadyContainFeatureWithId(ArcMarketPrice.StableFeatureId(ev, data))) continue;

                    if (typeName == null)
                    {
                        try { typeName = TypeHelper.GetTypeDisplayName(ArcTypes.LuxuryItem); } catch { }
                        if (string.IsNullOrEmpty(typeName)) typeName = ArcTypes.LuxuryItem;
                    }
                    ItemFeature f = new ItemFeature(ItemFeature.FeatureType.Event);
                    f.SetPreExposedValueMod(data.value, true);
                    f.SetValueModifier(data.value);
                    f.SetPublicDisplay(SafeMarketDisplay(typeName, data.reason));
                    f.SetActualDisplay(SafeMarketDisplay(typeName, data.reason));
                    f.identifier = ArcMarketPrice.StableFeatureId(ev, data);
                    f.category = ArcMarketPrice.FeatureCategory;
                    f.featureType = ItemFeature.FeatureType.Event;
                    f.valueStage = ItemFeature.ValueStage.Market;
                    f.isExposable = false;
                    f.isDisabled = false;
                    item.AddItemFeature(f);
                }
            }
            catch (Exception e) { ArcLog.Warn("market feature add failed: " + e.Message); }
        }

        private static string SafeMarketDisplay(string typeName, string reason)
        {
            try
            {
                string s = LocHelper.GetLocalizedMechanic("mech_market_price_change", typeName, reason);
                if (!string.IsNullOrEmpty(s)) return s;
            }
            catch { }
            return typeName + " (" + reason + ")";
        }

        /// <summary>
        /// <c>StoreEvent.GetEventPriceEffect()</c> 的窄桥接：日历/详情里那一行价格明细。
        /// 我方事件用「奢侈品」通称重排一次，避免 selector 名进 UI。
        /// </summary>
        internal static string PriceEffectText(StoreEvent ev)
        {
            if (ev == null) return "";
            string text = "";
            string typeName = null;
            try
            {
                for (int i = 0; i < ev.negociationDatas.Count; i++)
                {
                    NegociationData d = ev.negociationDatas[i];
                    if (d.value == 0) continue;
                    if (ArcMarketPolicy.IsArcSelector(d.itemType))
                    {
                        if (typeName == null)
                        {
                            try { typeName = TypeHelper.GetTypeDisplayName(ArcTypes.LuxuryItem); } catch { }
                            if (string.IsNullOrEmpty(typeName)) typeName = "盒装游戏";
                        }
                        if (d.value > 0) text += "+";
                        text = text + d.value + "% " + typeName + "\n";
                    }
                    else
                    {
                        if (d.value > 0) text += "+";
                        text = text + d.value + "% " + TypeHelper.GetTypeDisplayName(d.itemType) + "\n";
                    }
                }
            }
            catch (Exception e) { ArcLog.Warn("market price effect text failed: " + e.Message); }
            return text;
        }

        // ================================================================ 特征清理
        /// <summary>
        /// 读档后把货上的**本模组**市场特征与当前世界对齐：
        ///   · 旧版周行情那条私有特征（<see cref="ArcMarketPrice.LegacyFeatureId"/>）按确切 id 迁移清掉，
        ///     绝不再让它生效；
        ///   · 议价通道挂上去的 <c>arc_market_*</c> 逐件对账（空池 / 过期 / 换世界 / 非盒装 / 重复
        ///     都清或校正，活数据每件只算一次），语义全在 <see cref="ArcMarketPrice.ReconcileNegociated"/>。
        /// 候选为空也照清 —— 过期条不能靠「这周没人」留下来；别家的同结构特征一条不碰。
        /// </summary>
        internal static void ResyncStock()
        {
            int removed = 0;
            try
            {
                ArcScan.Each(delegate (GameItem it)
                {
                    try
                    {
                        if (it == null) return;
                        if (!it.IsAlreadyContainFeatureWithId(ArcMarketPrice.LegacyFeatureId)) return;
                        it.RemoveItemFeatureByID(ArcMarketPrice.LegacyFeatureId);
                        removed++;
                    }
                    catch (Exception e) { ArcLog.Warn("market resync item failed: " + e.Message); }
                });
            }
            catch (Exception e) { ArcLog.Error("market ResyncStock failed", e); }
            if (removed > 0) ArcLog.Info("legacy weekly market feature removed: -" + removed);
            // 议价通道的对账：活数据变更 / 换档 / 过期都在这里收一次，幂等。
            ArcMarketPrice.ReconcileStock();
        }

        // ================================================================ 对外查询
        /// <summary>本周行情标题（旧版 ArcRelease.CurrentTitle 的语义）。</summary>
        internal static ArcDiscs.Title CurrentTitle()
        {
            try
            {
                ArcMarketSchedule s = Load();
                int day = Today();
                if (day < 1 || s.WeeklyWeek != ArcMarketPolicy.WeekOf(day)) return null;
                return ArcDiscs.Find(s.WeeklyTitle);
            }
            catch { return null; }
        }

        internal static string CurrentTitleName()
        {
            ArcDiscs.Title t = CurrentTitle();
            return t == null ? null : t.Name;
        }

        internal static string CurrentReleaseName()
        {
            return CurrentTitleName();
        }

        /// <summary>PGA 抽定的颁奖日（未抽返回 -1）。情报句与测试都用它。</summary>
        internal static int PgaDay()
        {
            ArcMarketSchedule s = Load();
            return s.PgaDay;
        }

        /// <summary>PGA 的获奖作品（颁奖日之前不许拿它做任何公开文案）。</summary>
        internal static ArcDiscs.Title PgaWinner()
        {
            return TitleAt(Load().PgaWinnerIndex);
        }

        private static ArcDiscs.Title TitleAt(int index)
        {
            ArcDiscs.Title[] titles = ArcDiscs.Titles;
            if (titles == null || index < 0 || index >= titles.Length) return null;
            return titles[index];
        }

        // ================================================================ 小工具
        private static readonly FieldInfo StationInstanceField = AccessTools.Field(typeof(StoreStation), "instance");
        private static readonly FieldInfo StoreInstanceField = AccessTools.Field(typeof(PlayerStore), "instance");
        private static readonly FieldInfo ActiveEventsField = AccessTools.Field(typeof(StoreEventManager), "activeEvents");

        /// <summary>
        /// 真实的 <c>StoreStation</c> 实例；**不**走那个会 <c>new</c> 一个空世界的 getter。
        /// 空值即「世界还没建」。
        /// </summary>
        internal static StoreStation StationOrNull()
        {
            try { return StationInstanceField == null ? null : StationInstanceField.GetValue(null) as StoreStation; }
            catch { return null; }
        }

        /// <summary>真实装载的存档；同样不走会新建空档的 getter。</summary>
        internal static PlayerStore StoreOrNull()
        {
            try { return StoreInstanceField == null ? null : StoreInstanceField.GetValue(null) as PlayerStore; }
            catch { return null; }
        }

        private static bool StoreReady()
        {
            PlayerStore store = StoreOrNull();
            return store != null && store.itemDisplayNameCache != null;
        }

        /// <summary>当前游戏日；世界没建返回 0（不懒造实例）。</summary>
        internal static int Today()
        {
            StoreStation station = StationOrNull();
            return station == null ? 0 : station.dayCounter;
        }

        /// <summary>当前世界真实装载的事件管理器（世界没建返回 null，不懒造实例）。</summary>
        internal static StoreEventManager Manager()
        {
            StoreStation station = StationOrNull();
            return station == null ? null : station.storeEventManager;
        }

        /// <summary>活动的原始列表（不触发宿主的排序副作用）。</summary>
        internal static List<StoreEvent> ActiveOf(StoreEventManager mgr)
        {
            try { return ActiveEventsField == null || mgr == null ? null : ActiveEventsField.GetValue(mgr) as List<StoreEvent>; }
            catch { return null; }
        }

        private static StoreEvent FindActive(StoreEventManager mgr, string id)
        {
            try
            {
                if (mgr == null) return null;
                List<StoreEvent> active = mgr.GetActiveEvents();
                for (int i = 0; i < active.Count; i++)
                    if (active[i] != null && string.Equals(active[i].identifier, id, StringComparison.Ordinal)) return active[i];
            }
            catch { }
            return null;
        }

        private static bool HasFuture(StoreEventManager mgr, string id)
        {
            try
            {
                if (mgr == null || mgr.futurEvents == null) return false;
                for (int i = 0; i < mgr.futurEvents.Count; i++)
                    if (mgr.futurEvents[i] != null && string.Equals(mgr.futurEvents[i].identifier, id, StringComparison.Ordinal)) return true;
            }
            catch { }
            return false;
        }

        /// <summary>未来队列里是否已有那条**绝对日就是 <paramref name="publishDay"/>** 的 PGA。</summary>
        private static bool HasFuturePgaAt(StoreEventManager mgr, int publishDay)
        {
            try
            {
                if (mgr == null || mgr.futurEvents == null) return false;
                for (int i = 0; i < mgr.futurEvents.Count; i++)
                {
                    StoreEvent ev = mgr.futurEvents[i];
                    if (ev == null) continue;
                    if (!string.Equals(ev.identifier, ArcMarketPolicy.IdPga, StringComparison.Ordinal)) continue;
                    if (ev.startDay == publishDay) return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>队列里那条**绝对日就是 <paramref name="publishDay"/>** 的 PGA（没有返回 null）。</summary>
        private static StoreEvent FindQueuedPga(StoreEventManager mgr, int publishDay)
        {
            try
            {
                if (mgr == null || mgr.futurEvents == null) return null;
                for (int i = 0; i < mgr.futurEvents.Count; i++)
                {
                    StoreEvent ev = mgr.futurEvents[i];
                    if (ev == null) continue;
                    if (!string.Equals(ev.identifier, ArcMarketPolicy.IdPga, StringComparison.Ordinal)) continue;
                    if (ev.startDay == publishDay) return ev;
                }
            }
            catch { }
            return null;
        }

        /// <summary>
        /// 把队列里 own PGA 中 <c>startDay == publishDay</c> 的那几条全部收回来
        /// （重复条目 / 旧 build 留下的错配，一次收干净；别家的条目一条不动）。
        /// </summary>
        private static int RemoveQueuedPgaAt(StoreEventManager mgr, int publishDay)
        {
            int removed = 0;
            for (int guard = 0; guard < 8; guard++)
            {
                StoreEvent ev = FindQueuedPga(mgr, publishDay);
                if (ev == null) break;
                if (!RemoveQueued(mgr, ev)) break;
                removed++;
            }
            if (removed > 1) ArcLog.Info("duplicate pga queue entries removed: " + (removed - 1));
            return removed;
        }

        /// <summary>这条事件**这个对象**是不是真的在当前未来队列里（按引用，不按 ID 猜）。</summary>
        private static bool IsQueuedIn(StoreEventManager mgr, StoreEvent ev)
        {
            try
            {
                if (mgr == null || ev == null || mgr.futurEvents == null) return false;
                for (int i = 0; i < mgr.futurEvents.Count; i++)
                    if (ReferenceEquals(mgr.futurEvents[i], ev)) return true;
            }
            catch { }
            return false;
        }

        /// <summary>
        /// 只摘自己这一条：两张平行表按**同一个下标**删，保证配对。
        /// 两表长度已经不一致（旧 build / 被改过的存档）时整段不动 —— 绝不猜着删。
        /// </summary>
        private static bool RemoveQueued(StoreEventManager mgr, StoreEvent ev)
        {
            try
            {
                if (mgr == null || ev == null || mgr.futurEvents == null || mgr.futurEventsDay == null) return false;
                if (mgr.futurEvents.Count != mgr.futurEventsDay.Count) return false;
                for (int i = mgr.futurEvents.Count - 1; i >= 0; i--)
                {
                    if (!ReferenceEquals(mgr.futurEvents[i], ev)) continue;
                    mgr.futurEvents.RemoveAt(i);
                    mgr.futurEventsDay.RemoveAt(i);
                    return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>把队列里**所有** own PGA 条目收回来（只认精确 ID，别人的一条不动）。</summary>
        private static int PurgeOwnPgaQueue(StoreEventManager mgr)
        {
            int removed = 0;
            try
            {
                if (mgr == null || mgr.futurEvents == null || mgr.futurEventsDay == null) return 0;
                if (mgr.futurEvents.Count != mgr.futurEventsDay.Count) return 0;   // 表已错位：不猜
                for (int i = mgr.futurEvents.Count - 1; i >= 0; i--)
                {
                    StoreEvent ev = mgr.futurEvents[i];
                    if (ev == null) continue;
                    if (!string.Equals(ev.identifier, ArcMarketPolicy.IdPga, StringComparison.Ordinal)) continue;
                    mgr.futurEvents.RemoveAt(i);
                    mgr.futurEventsDay.RemoveAt(i);
                    removed++;
                }
            }
            catch { return removed; }
            if (removed > 0) ArcLog.Info("pga queue purged (no expiry seam): " + removed);
            return removed;
        }

        private static void DeactivateOur(StoreEventManager mgr, string id)
        {
            if (mgr == null) return;
            StoreEvent ev = FindActive(mgr, id);
            if (ev != null) mgr.DeactivateEvent(ev);
        }
    }
}
