using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 付费情报 —— 沿用原版「黑市消息贩子」
    /// （<c>shadyCustomerInformation</c> / <c>INFORMATION_DEALER</c> / <c>serviceCost == 50</c>），
    /// 不新造来客、不改原版独立加权池与冷却、不碰乞丐。
    ///
    /// 铁律：
    ///   1. **只**给原版 <c>CreateShadyCustomer</c> 真正返回的那位来客报价，并且按**来客实例**挂票
    ///      （<see cref="ConditionalWeakTable{TKey,TValue}"/> 弱键）。不用单条全局报价：
    ///      并列来客各持各的票，新造的来客不会重置旧来客；不同 identifier 的来客一律不报价。
    ///   2. 票直接指向**当前世界未来队列里确切的那一个** <c>StoreEvent</c> 对象（<c>ReferenceEquals</c>）
    ///      和它的 <c>startDay</c> 绝对日；每次判定都重核双列表完整同步、同对象唯一、确切允许的 ID、
    ///      <c>startDay &gt; today</c> 且 <c>wait == startDay - today</c>。
    ///      同 ID 同日期但**换了对象**的一律不认，绝不按 ID 反查、绝不改别的客户。
    ///   3. 报价是**只读**的：不新增安排、不抽样、不读 RNG、不揭晓、不改冷却、不造未来条、不创建世界。
    ///      目前只有 PGA / 低迷会真实入队，所以候选只有这两类；周行情与两则新闻在源上直接激活，不进队列。
    ///   4. 没有可售项就**一个字都不动** —— 原版 weighted selection、空池回退与乞丐保持原样。
    ///   5. 成交完全由 <c>OnOfferAcceptClick</c> 的前缀当场结算：
    ///      锁票 → 最后核世界/来客/对象/日期/价/现金 → 实扣 50 一次 → <c>CompleteBusiness()</c> 一次
    ///      → 只把**那一个对象**设成已知 → 收银声 → 播对话。有票就绝不落回原版另一种付费。
    /// </summary>
    internal static class ArcIntel
    {
        /// <summary>原版消息贩子的精确 id（逐字比对）。</summary>
        internal const string ShadyIdentifier = "shadyCustomerInformation";

        /// <summary>原版消息贩子的服务费（逐字比对，别的一律不认）。</summary>
        internal const int ShadyServiceCost = 50;

        /// <summary>
        /// 世界代际：换档 / 读档时 +1。旧票因此一律 stale，但**继续持有**旧来客的键 ——
        /// 于是那张旧报价再被点击时仍然是「我方已处理过的东西」，不会变回原版可支付按钮。
        /// </summary>
        private static int _worldGen;

        /// <summary>票按来客实例挂（弱键：来客被回收，票跟着消失）。</summary>
        private static readonly ConditionalWeakTable<StoreClient, Ticket> Tickets =
            new ConditionalWeakTable<StoreClient, Ticket>();

        private enum TicketState
        {
            /// <summary>已报价，等这次现场点击。</summary>
            Armed,
            /// <summary>本次点击正在结算（重入直接被拦住，不会走第二条付费路径）。</summary>
            Submitting,
            /// <summary>已扣款并完成：再点只静默吞掉，绝不重复扣。</summary>
            Settled,
            /// <summary>报价已不可售（到期 / 已揭晓 / 换档 / 换世界 / 队列里的对象被换掉）。</summary>
            Stale,
        }

        /// <summary>拒绝原因：区分「报价失效」（判死 + 台账过期话术）与「这次不能成交」（只返回）。</summary>
        private enum Reason
        {
            Ok,
            // —— 报价已经不能卖（判死，说一句过期话术，不免费给日期 / 获奖者）
            WorldChanged,
            QueueGone,
            QueueReplaced,
            QueueMisaligned,
            AlreadyKnown,
            AlreadyDue,
            WaitMismatch,
            ContentChanged,
            AlreadyActive,
            // —— 报价仍然可卖，只是这次不能成交（只返回：不改对话、不扣钱、不说话术）
            NotIntroduced,
            TradeLocked,
            NotEnoughCash,
            AlreadyComplete,
            PriceChanged,
        }

        /// <summary>一条已报价出去的情报：只活在活动进程里，不进存档。</summary>
        private sealed class Ticket
        {
            internal StoreClient Client;
            /// <summary>未来队列里确切的那一个对象（不是按 ID 找回来的）。</summary>
            internal StoreEvent Target;
            internal ArcMarketKind Kind;
            internal string EventId;
            /// <summary>绝对日（= 报价时的 <c>startDay</c>）。</summary>
            internal int StartDay;
            /// <summary>队列里的相对天数（= 报价时 <c>startDay - today</c>）。</summary>
            internal int Wait;
            internal string Sentence;
            /// <summary>预先构建好的非敏感开场 + 成交链（成交后才写进来客）。</summary>
            internal Dialogue Intro;
            /// <summary>无 end action 的尾节点：替掉原版那条带排期动作的尾句。</summary>
            internal Dialogue LastLine;
            /// <summary>报价时的世界（换实例即换世界）。</summary>
            internal PlayerStore Store;
            internal StoreStation Station;
            internal int WorldGen;
            internal TicketState State;

            // —— 结算台账：只用来保证「不重试、不落回原版、不提前露出」
            internal int Attempts;
            internal bool Charged;
            internal bool Completed;
            internal bool Revealed;
            internal bool Submitted;
        }

        /// <summary>一次只读扫描选出来的候选：带确切对象，不做二次查找。</summary>
        private sealed class Pick
        {
            internal StoreEvent Event;
            internal ArcMarketKind Kind;
            internal string EventId;
            internal int Wait;
            internal int StartDay;
            internal int Priority;
        }

        // ================================================================ 候选（只读）
        /// <summary>
        /// 扫一遍当前世界的未来队列，按台账既有优先级稳定选出**唯一**一条可售项。
        /// 纯只读：不抽样、不读 RNG、不排期、不揭晓、不创建世界。
        /// </summary>
        private static Pick Scan(StoreEventManager mgr, ArcMarketSchedule schedule, int today, out string why)
        {
            why = null;
            if (mgr == null) { why = "no manager"; return null; }
            if (mgr.futurEvents == null || mgr.futurEventsDay == null) { why = "no future queue"; return null; }

            int n = mgr.futurEvents.Count;
            if (n <= 0) { why = "queue empty"; return null; }
            // 双列表必须**完整同步**：任何错位都不认，绝不按其中一列猜。
            if (n != mgr.futurEventsDay.Count) { why = "queue lists are misaligned"; return null; }

            Pick best = null;
            for (int i = 0; i < n; i++)
            {
                StoreEvent ev = mgr.futurEvents[i];
                if (ev == null) continue;
                int wait = mgr.futurEventsDay[i];

                ArcMarketKind kind;
                string deny;
                if (!Qualify(mgr, schedule, ev, wait, today, out kind, out deny)) continue;
                // 同一个对象在队列里必须只出现一次：出现了两次就不认（那是队列坏了，不是报价）。
                if (CountSameObject(mgr, ev) != 1) continue;

                int priority = ArcMarketPolicy.PriorityOf(kind);
                if (best == null
                    || priority < best.Priority
                    || (priority == best.Priority && wait < best.Wait))
                {
                    Pick p = new Pick();
                    p.Event = ev;
                    p.Kind = kind;
                    p.EventId = ev.identifier;
                    p.Wait = wait;
                    p.StartDay = ev.startDay;
                    p.Priority = priority;
                    best = p;
                }
            }
            if (best == null) why = "no sellable arc schedule";
            return best;
        }

        /// <summary>
        /// 这条队列项能不能卖。只认**本模组真排进原版未来队列**的那两类，
        /// 并用源上的安全正文 / 空价格 / 私有 selector 与方向 / 已持久化的日程交叉核对，
        /// 于是外来同 ID 的东西不会被当成自己的候选。
        /// </summary>
        private static bool Qualify(StoreEventManager mgr, ArcMarketSchedule schedule, StoreEvent ev,
                                    int wait, int today, out ArcMarketKind kind, out string why)
        {
            kind = ArcMarketKind.Glut;
            why = null;

            string id = ev.identifier;
            if (string.IsNullOrEmpty(id)) { why = "no id"; return false; }
            if (!ArcMarketPolicy.IsArcEventId(id)) { why = "not our id"; return false; }
            if (ev.IsKnown) { why = "already known"; return false; }
            if (today < 1) { why = "world not loaded"; return false; }
            // 绝对日：必须还没到，且队列里的相对天数与「绝对日 - 今天」逐日对上。
            if (ev.startDay <= today) { why = "already due"; return false; }
            if (wait != ev.startDay - today) { why = "relative wait mismatch"; return false; }

            if (string.Equals(id, ArcMarketPolicy.IdPga, StringComparison.Ordinal))
            {
                // 安全正文 + 空价格 = 还没揭晓的自家 PGA；外来同 ID 不会同时满足这两条。
                if (!string.Equals(ev.newsName, ArcMarketTexts.PgaNewsNameSafe, StringComparison.Ordinal))
                { why = "pga content is not the safe body"; return false; }
                if (ev.negociationDatas != null && ev.negociationDatas.Count != 0)
                { why = "pga already carries a price"; return false; }
                if (!schedule.PgaRolled || schedule.PgaDay < 1) { why = "no persisted pga lottery"; return false; }
                if (ev.startDay != schedule.PgaDay) { why = "pga day is not the persisted one"; return false; }
                if (mgr.IsEventActive(ArcMarketPolicy.IdPga)) { why = "pga already active"; return false; }
                kind = ArcMarketKind.Pga;
                return true;
            }

            if (string.Equals(id, ArcMarketPolicy.IdGlut, StringComparison.Ordinal))
            {
                if (!schedule.GlutScheduled || schedule.GlutScheduledDay < 1) { why = "no persisted glut"; return false; }
                int due = ArcMarketPolicy.GlutDueDay(schedule.GlutScheduledDay);
                if (due < 1 || ev.startDay != due) { why = "glut day is not the persisted one"; return false; }
                if (!HasOwnGlutPrice(ev)) { why = "glut price/selector is not ours"; return false; }
                if (mgr.IsEventActive(ArcMarketPolicy.IdGlut)) { why = "glut already active"; return false; }
                kind = ArcMarketKind.Glut;
                return true;
            }

            // 周行情 / 两则固定新闻在源上是直接激活的，本来就不进未来队列：不做候选。
            why = "kind is not queueable";
            return false;
        }

        /// <summary>低迷的私有 selector 与负向点数必须都是我们自己的那一条。</summary>
        private static bool HasOwnGlutPrice(StoreEvent ev)
        {
            List<NegociationData> list = ev.negociationDatas;
            if (list == null || list.Count != 1) return false;
            NegociationData data = list[0];
            if (data == null) return false;
            if (!string.Equals(data.itemType, ArcMarketPolicy.SelectorAll, StringComparison.Ordinal)) return false;
            return data.value == ArcMarketPolicy.GlutPenalty;
        }

        private static int CountSameObject(StoreEventManager mgr, StoreEvent ev)
        {
            int count = 0;
            List<StoreEvent> list = mgr.futurEvents;
            if (list == null) return 0;
            for (int i = 0; i < list.Count; i++)
                if (ReferenceEquals(list[i], ev)) count++;
            return count;
        }

        /// <summary>台账既有优先级下的公开情报句：PGA 只给日期，低迷用台账原句。</summary>
        private static string SentenceOf(ArcMarketKind kind, int publishDay)
        {
            switch (kind)
            {
                case ArcMarketKind.Pga: return ArcMarketTexts.IntelPga(publishDay);
                case ArcMarketKind.Glut: return ArcMarketTexts.IntelGlut(publishDay);
                default: return "";
            }
        }

        /// <summary>原版情报来客的显示名（不改原名）。</summary>
        private static string Speaker(StoreClient client)
        {
            try
            {
                if (client != null && !string.IsNullOrEmpty(client.displayName)) return client.displayName;
            }
            catch { }
            return "消息贩子";
        }

        /// <summary>
        /// 一个**没有任何 end action** 的对话节点。构造它不依赖渲染上下文，所以任何环境下都拿得到；
        /// 它唯一的用途是替掉原版那条带排期动作的尾节点，让 OnDismiss 的那次
        /// <c>ExecuteEndAction()</c> 变成纯粹的 no-op（而且 <c>ExecuteEndAction</c> 自己也是一次性的）。
        /// </summary>
        private static Dialogue BlankDialogue()
        {
            try { return new Dialogue(); }
            catch (Exception e) { ArcLog.Error("intel blank dialogue failed", e); return null; }
        }

        /// <summary>原版情报来客每天都要问「有没有可卖的信息」—— 这里把我们的日程也接上去。</summary>
        internal static bool HasSellableOffer()
        {
            try
            {
                StoreStation station = ArcMarket.StationOrNull();
                PlayerStore store = ArcMarket.StoreOrNull();
                if (station == null || store == null) return false;
                int today = ArcMarket.Today();
                if (today < 1) return false;
                string why;
                return Scan(station.storeEventManager, ArcMarket.Load(), today, out why) != null;
            }
            catch (Exception e)
            {
                ArcLog.Warn("intel availability failed: " + e.Message);
                return false;
            }
        }

        // ================================================================ 报价（工厂后置）
        /// <summary>
        /// 原版 <c>CreateShadyCustomer</c> 刚真正返回这位来客：只挂票，**不动**它的
        /// <c>acceptDealDialogue</c> / <c>acceptDealDialogueLastLine</c>（原版 fallback 保持原节点，
        /// 尾句排期动作也还在原位，直到真正成交那一刻才换）。没有可售项就一个字都不动。
        /// </summary>
        internal static void DressUp(StoreClient client)
        {
            try
            {
                if (client == null) return;
                // 只认原版精确这三项同时成立的来客；乞丐、别的来客一律不报价。
                if (!string.Equals(client.identifier, ShadyIdentifier, StringComparison.Ordinal)) return;
                if (client.clientIntent != StoreClient.ClientIntent.INFORMATION_DEALER) return;
                if (client.serviceCost != ShadyServiceCost) return;

                Ticket old;
                if (Tickets.TryGetValue(client, out old) && old != null)
                {
                    // 同一个对象已经报过价：不换票、不换句（未结案的票必须保持原样）。
                    if (old.State == TicketState.Armed || old.State == TicketState.Submitting) return;
                    Tickets.Remove(client);
                }

                StoreStation station = ArcMarket.StationOrNull();
                PlayerStore store = ArcMarket.StoreOrNull();
                if (station == null || store == null) return;
                int today = ArcMarket.Today();
                if (today < 1) return;

                string why;
                Pick pick = Scan(station.storeEventManager, ArcMarket.Load(), today, out why);
                if (pick == null || string.IsNullOrEmpty(pick.EventId)) return;

                string name = Speaker(client);
                string sentence = SentenceOf(pick.Kind, pick.StartDay);
                if (string.IsNullOrEmpty(sentence)) return;

                // 预先构建整条成交链（开场 → 情报句 → 收尾），此刻还没有被写进来客，
                // 所以对没付款的人完全不可见。
                //
                // 文本构建走宿主 RichTextBuilder，它要读 RenderHandler.current.windowUICanvas；
                // 真实游戏里这个上下文一定在（原版工厂自己也在同一个位置构建文本）。
                // 万一拿不到（例如离线夹具里没有渲染上下文），也绝不为这个原因就不给票：
                // 退化成「无文本、但同样没有 end action」的节点 —— 结算顺序与"不排第二个事件"都不变。
                Dialogue intro = null;
                Dialogue last = null;
                try
                {
                    intro = new Dialogue().SetText(name, ArcMarketTexts.IntelIntro);
                    last = intro.NextDialogue().SetText(name, sentence)
                                .NextDialogue().SetText(name, ArcMarketTexts.IntelClosing);
                }
                catch (Exception e)
                {
                    ArcLog.Warn("intel dialogue prebuild unavailable: " + e.Message);
                    intro = null;
                    last = null;
                }
                if (intro == null || last == null)
                {
                    intro = BlankDialogue();
                    last = BlankDialogue();
                }

                Ticket ticket = new Ticket();
                ticket.Client = client;
                ticket.Target = pick.Event;
                ticket.Kind = pick.Kind;
                ticket.EventId = pick.EventId;
                ticket.StartDay = pick.StartDay;
                ticket.Wait = pick.Wait;
                ticket.Sentence = sentence;
                ticket.Intro = intro;
                ticket.LastLine = last;
                ticket.Store = store;
                ticket.Station = station;
                ticket.WorldGen = _worldGen;
                ticket.State = TicketState.Armed;

                Tickets.Remove(client);
                Tickets.Add(client, ticket);
                ArcLog.Info("intel offer armed: " + pick.EventId + " on day " + pick.StartDay
                            + " (wait " + pick.Wait + ", gen " + _worldGen + ")");
            }
            catch (Exception e) { ArcLog.Error("intel quote failed", e); }
        }

        // ================================================================ 成交（原生入口前缀）
        /// <summary>
        /// <c>NegociationUIManager.OnOfferAcceptClick</c> 的前缀入口。
        /// 返回 true = 这次点击已经完全由我们处理，调用方不要再跑原版；
        /// 返回 false = 交回原版 —— **只**在「这位来客手里没有我方的票」时发生。
        /// </summary>
        internal static bool TakeOver(NegociationUIManager ui)
        {
            StoreClient client = null;
            Ticket ticket = null;
            try
            {
                client = CurrentClient();
                if (client == null) return false;
                if (!Tickets.TryGetValue(client, out ticket) || ticket == null) return false;
                // 双保险：票只属于它自己的那个来客实例（同 identifier 的另一个人不算）。
                if (!ReferenceEquals(ticket.Client, client)) return false;
            }
            catch (Exception e)
            {
                // 查找阶段出错：我们没有证据说这位来客持票，按「无票」交回原版的实际语义处理。
                ArcLog.Error("intel ticket lookup failed", e);
                return false;
            }

            // 到这一行：这位来客确实持有我方报价 —— 从此**绝不**落回原版另一种付费。
            try
            {
                ticket.Attempts++;
                Settle(client, ticket);
                return true;
            }
            catch (Exception e)
            {
                // 结算已经锁票/可能已经扣款：吞掉异常，返回 true，不重试、不落回原版。
                ArcLog.Error("intel settle failed: " + ticket.EventId, e);
                return true;
            }
        }

        private static StoreClient CurrentClient()
        {
            PlayerStore store = ArcMarket.StoreOrNull();
            if (store == null || store.currentClientInstance == null) return null;
            return store.currentClientInstance.GetClientBlueprint();
        }

        /// <summary>
        /// 结算。顺序是铁律：
        /// 判死/门槛 → 锁票 → 最后一次核世界/来客/对象/日期/价/现金 → 实扣一次 →
        /// <c>CompleteBusiness()</c> 一次并确认 → 只把确切对象设已知 → 收银声 → 播对话。
        /// </summary>
        private static void Settle(StoreClient client, Ticket ticket)
        {
            switch (ticket.State)
            {
                case TicketState.Settled:
                    // 已经扣过、揭晓过：静默吞掉，绝不重扣。
                    ArcLog.Info("intel already settled: " + ticket.EventId);
                    return;
                case TicketState.Submitting:
                    // 重入（原生教程钩子 / 双击 / 尾句动作）：直接拦住，绝不走第二条付费路径。
                    ArcLog.Warn("intel settlement re-entered: " + ticket.EventId);
                    return;
                case TicketState.Stale:
                    ShowGoneLine(client);
                    return;
            }

            // 1) 报价还立不立得住 + 这位来客这次能不能成交（只读，不写任何状态）。
            Reason reason = Recheck(ticket);
            if (reason != Reason.Ok)
            {
                Fail(client, ticket, reason);
                return;
            }

            PlayerStore store = ticket.Store;
            reason = Gate(client, store);
            if (reason != Reason.Ok)
            {
                // 未引入 / 交易被锁 / 钱不够 / 已完成 / 价格变了：只返回。
                // 不改对话、不扣钱、不说话术 —— 原版 fallback 与尾句动作都还在原位。
                ArcLog.Info("intel sale declined (" + reason + "): " + ticket.EventId);
                return;
            }

            // 2) 锁票：先把本交易设成 in-flight，之后的一切重入都只能看到 Submitting。
            ticket.State = TicketState.Submitting;

            // 3) 最后一次核对：世界、来客、对象、日期、价、现金（锁票之后、扣钱之前）。
            reason = Recheck(ticket);
            if (reason != Reason.Ok) { Fail(client, ticket, reason); return; }
            // 来客本身：这一下结算必须还是报价时那位，且仍站在柜台前。
            if (!ReferenceEquals(CurrentClient(), client)) { Fail(client, ticket, Reason.WorldChanged); return; }
            reason = Gate(client, store);
            if (reason != Reason.Ok) { Fail(client, ticket, reason); return; }
            if (!ReferenceEquals(store, ArcMarket.StoreOrNull())) { Fail(client, ticket, Reason.WorldChanged); return; }

            // 4) 提交。先把原版尾节点换成「无该动作」的节点 —— 原生 OnDismiss 里那句
            //    acceptDealDialogueLastLine.ExecuteEndAction() 于是什么都不做，
            //    既不会替我们排另一个事件，也不可能被重复执行（ExecuteEndAction 自带一次性）。
            //
            //    只有这一次 Arc 成交会改这位来客自己的这两条 dialogue；原版 fallback 的两个节点
            //    仍然原封不动地留在原对象上（不销毁、不改写），只是不再被这一次成交使用。
            Dialogue intro = ticket.Intro != null ? ticket.Intro : BlankDialogue();
            Dialogue last = ticket.LastLine != null ? ticket.LastLine : BlankDialogue();
            if (last != null)
            {
                try { client.acceptDealDialogueLastLine = last; }
                catch (Exception e) { ArcLog.Error("intel last-line swap failed", e); }
            }
            if (intro != null)
            {
                try { client.acceptDealDialogue = intro; }
                catch (Exception e) { ArcLog.Error("intel dialogue swap failed", e); }
            }

            // 5) 实扣一次（不走会附音效的 PayMoney：音效必须排在揭晓之后）。
            try
            {
                store.playerCash -= ShadyServiceCost;
                ticket.Charged = true;
            }
            catch (Exception e) { ArcLog.Error("intel charge failed", e); }

            if (ticket.Charged)
            {
                // 6) 一次 CompleteBusiness，并当场确认它真的完成了。
                try
                {
                    client.CompleteBusiness();
                    ticket.Completed = client.isBusinessComplete;
                }
                catch (Exception e) { ArcLog.Error("intel complete failed", e); }

                // 7) 只把**队列里确切那一个对象**设成已知；标题与价格一个字都不碰。
                if (ticket.Completed)
                {
                    try
                    {
                        ticket.Target.IsKnown = true;
                        ticket.Revealed = true;
                    }
                    catch (Exception e) { ArcLog.Error("intel reveal failed", e); }
                }
            }

            // 8) 钱已经结清、信息已经给出，才轮到声音和对话（都不参与「是否已计账」的判断）。
            if (ticket.Charged && ticket.Completed && ticket.Revealed)
            {
                try
                {
                    if (EmporiumAudioPlayer.Instance != null) EmporiumAudioPlayer.Instance.PlayRegister();
                }
                catch (Exception e) { ArcLog.Warn("intel register sound failed: " + e.Message); }

                try
                {
                    DialogUIManager.Instance.InterruptDialog();
                    if (intro != null) DialogUIManager.Instance.StartDialogue(intro);
                    ticket.Submitted = true;
                }
                catch (Exception e) { ArcLog.Warn("intel dialogue failed: " + e.Message); }
            }

            ticket.State = TicketState.Settled;
            ArcLog.Info("intel settled: " + ticket.EventId + " on day " + ticket.StartDay
                        + " (charged=" + ticket.Charged + ", completed=" + ticket.Completed
                        + ", revealed=" + ticket.Revealed + ", ui=" + ticket.Submitted + ")");
        }

        /// <summary>失败分支的分流：报价失效就判死并说一句过期话术；否则只回到 Armed，说话术也不说。</summary>
        private static void Fail(StoreClient client, Ticket ticket, Reason reason)
        {
            if (IsStaleReason(reason))
            {
                ticket.State = TicketState.Stale;
                ArcLog.Info("intel offer stale (" + reason + "): " + ticket.EventId);
                ShowGoneLine(client);
                return;
            }
            ticket.State = TicketState.Armed;
            ArcLog.Info("intel sale blocked (" + reason + "): " + ticket.EventId);
        }

        private static bool IsStaleReason(Reason reason)
        {
            switch (reason)
            {
                case Reason.WorldChanged:
                case Reason.QueueGone:
                case Reason.QueueReplaced:
                case Reason.QueueMisaligned:
                case Reason.AlreadyKnown:
                case Reason.AlreadyDue:
                case Reason.WaitMismatch:
                case Reason.ContentChanged:
                case Reason.AlreadyActive:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 报价是否仍然指向「这个世界、这个 manager 的未来队列里、同一个对象、同一个绝对日」的
        /// 那一条未揭晓日程。**只读**：不改队列、不揭晓、不排期、不重抽。
        /// </summary>
        private static Reason Recheck(Ticket ticket)
        {
            if (ticket == null || ticket.Target == null) return Reason.QueueGone;

            PlayerStore store = ArcMarket.StoreOrNull();
            StoreStation station = ArcMarket.StationOrNull();
            if (store == null || station == null) return Reason.WorldChanged;
            if (ticket.WorldGen != _worldGen) return Reason.WorldChanged;
            if (!ReferenceEquals(store, ticket.Store) || !ReferenceEquals(station, ticket.Station))
                return Reason.WorldChanged;

            StoreEventManager mgr = station.storeEventManager;
            if (mgr == null || mgr.futurEvents == null || mgr.futurEventsDay == null) return Reason.QueueGone;

            int n = mgr.futurEvents.Count;
            if (n != mgr.futurEventsDay.Count) return Reason.QueueMisaligned;

            int today = station.dayCounter;
            if (today < 1) return Reason.WorldChanged;

            // 只认那一个对象本身：同 ID 同日期但换了实例的队列项一律不是我们卖出去的那条。
            int at = -1;
            int hits = 0;
            for (int i = 0; i < n; i++)
            {
                if (!ReferenceEquals(mgr.futurEvents[i], ticket.Target)) continue;
                at = i;
                hits++;
            }
            if (hits != 1) return Reason.QueueReplaced;

            StoreEvent ev = ticket.Target;
            int wait = mgr.futurEventsDay[at];

            if (ev.IsKnown) return Reason.AlreadyKnown;
            if (ev.startDay != ticket.StartDay) return Reason.QueueReplaced;
            if (ev.startDay <= today) return Reason.AlreadyDue;
            if (wait != ticket.Wait) return Reason.WaitMismatch;
            if (wait != ev.startDay - today) return Reason.WaitMismatch;

            if (ticket.Kind == ArcMarketKind.Pga)
            {
                if (!string.Equals(ev.newsName, ArcMarketTexts.PgaNewsNameSafe, StringComparison.Ordinal))
                    return Reason.ContentChanged;
                if (ev.negociationDatas != null && ev.negociationDatas.Count != 0)
                    return Reason.ContentChanged;
                ArcMarketSchedule schedule = ArcMarket.Load();
                if (!schedule.PgaRolled || schedule.PgaDay < 1) return Reason.ContentChanged;
                if (ev.startDay != schedule.PgaDay) return Reason.ContentChanged;
                if (mgr.IsEventActive(ArcMarketPolicy.IdPga)) return Reason.AlreadyActive;
                return Reason.Ok;
            }

            if (ticket.Kind == ArcMarketKind.Glut)
            {
                ArcMarketSchedule schedule = ArcMarket.Load();
                if (!schedule.GlutScheduled || schedule.GlutScheduledDay < 1) return Reason.ContentChanged;
                int due = ArcMarketPolicy.GlutDueDay(schedule.GlutScheduledDay);
                if (due < 1 || ev.startDay != due) return Reason.ContentChanged;
                if (!HasOwnGlutPrice(ev)) return Reason.ContentChanged;
                if (mgr.IsEventActive(ArcMarketPolicy.IdGlut)) return Reason.AlreadyActive;
                return Reason.Ok;
            }

            return Reason.ContentChanged;
        }

        /// <summary>
        /// 这位来客与这次点击本身的条款（对齐宿主 <c>NegociationUIManager.cs:1327-1382</c> 的原生顺序：
        /// 交易锁 → 意图/已完成 → 未引入 → <c>CanPay(serviceCost)</c>）。
        /// 我们的价固定 50，所以服务费变了就绝不按原版金额扣。
        /// </summary>
        private static Reason Gate(StoreClient client, PlayerStore store)
        {
            if (client == null) return Reason.AlreadyComplete;
            if (client.clientIntent != StoreClient.ClientIntent.INFORMATION_DEALER) return Reason.ContentChanged;
            if (!string.Equals(client.identifier, ShadyIdentifier, StringComparison.Ordinal)) return Reason.ContentChanged;
            if (client.serviceCost != ShadyServiceCost) return Reason.PriceChanged;
            if (client.isBusinessComplete) return Reason.AlreadyComplete;
            if (NegociationUIManager.IsTradeLocked()) return Reason.TradeLocked;
            if (!client.isIntroduced) return Reason.NotIntroduced;
            if (store == null || !store.CanPay(ShadyServiceCost)) return Reason.NotEnoughCash;
            return Reason.Ok;
        }

        /// <summary>已经不能卖的时候只说一句台账过期话术：不报日期、不报获奖作品。</summary>
        private static void ShowGoneLine(StoreClient client)
        {
            try
            {
                Dialogue dialogue = new Dialogue().SetText(Speaker(client), ArcMarketTexts.IntelOfferGone);
                DialogUIManager.Instance.InterruptDialog();
                DialogUIManager.Instance.StartDialogue(dialogue);
            }
            catch (Exception e) { ArcLog.Warn("intel gone line failed: " + e.Message); }
        }

        // ================================================================ 换档
        /// <summary>
        /// 换世界 / 读档：把代际推一格，进程内的旧票全部作废。
        ///
        /// 刻意**不**把票从 <see cref="Tickets"/> 里删掉：旧来客万一还在，再点那一下必须继续被认成
        /// 「我方报价、但已过期」，而不是重新变回原版那个可以扣 50 的按钮。
        /// </summary>
        internal static void Reset()
        {
            try
            {
                _worldGen++;
                ArcLog.Info("intel reset: generation " + _worldGen);
            }
            catch (Exception e) { ArcLog.Error("intel reset failed", e); }
        }
    }
}
