using System;
using System.Collections.Generic;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 第四批总调度（012 修订）：查获 → 累计 → 立案 → 律师函 → 裁决 → **每存档一次**的保释／原版逮捕。
    ///
    /// 分工：
    ///   · <see cref="ArcPiracyBridge"/> 只负责"这一次真实检查到底实扣了哪些盘"（窄证据桥，只读宿主）；
    ///   · <see cref="ArcPiracyState"/> 只负责台账落在宿主持久化的私有键里；
    ///   · <see cref="ArcPiracyPolicy"/> 是纯数值/纯日程/纯闸门/纯状态机（离线可跑）；
    ///   · 这个文件负责把它们串起来，并对宿主做**唯一**几次有副作用的事：AddClient、PayMoney、
    ///     ExecuteGameOver、StoreUIManager.Notify —— 每一次都带实际回执校验。
    ///
    /// 012 的三条关键改动：
    ///   1. **附加罚款的受理点搬到真实处置边界**：真正非终局检查处置完就整笔收，不必等到 40 张、
    ///      也不必等裁决到场。混合 HIGH 必须等原版 <c>SecurityDialogInspectionFine(int)</c> 那笔
    ///      被确认实扣（同世界/同店/同来客实例）；重罪待决、未缴、已终局一律不扣。
    ///   2. **保释每存档一次**：机会记在台账头部，压缩与读档都不刷新；绑定世界、案号与这次裁决的来客实例，
    ///      提交有重入锁，已实际付款不因读回/UI 异常再次扣款。
    ///   3. **拒付只认有效实际选择**：只有这一次裁决真的摆到玩家面前且是同一个来客实例，才走一次
    ///      原版 <c>ExecuteGameOver("arrest")</c>；加载、旧按钮、中断都不执行。
    ///
    /// 刻意不做的事：
    ///   · 不写 <c>secData</c>、不动 <c>SEC_GRACE</c>、不碰原版通缉链与声望/统计；
    ///   · 不重扫库存补名单、不另掷幸运、不把 LOW 提级、不改 IsTag / GetGameItemType / tooltip / 报价；
    ///   · 不另造副档、不强制写盘：账跟原生存档走（宿主跳过写盘时只记"内存已变、未落盘"）。
    /// </summary>
    internal static class ArcPiracy
    {
        /// <summary>这次裁决摆到玩家面前的会话：绑世界、案号与**实际来客实例**，加载后立即作废。</summary>
        private sealed class VerdictSession
        {
            internal int ProcId;
            internal StoreClientInstance Client;
            internal string World;
            internal bool OptionsShown;
        }

        /// <summary>等原版 HIGH 罚款真的扣到的那笔期待（同世界/同店/同来客实例/同金额）。</summary>
        private sealed class PendingVanillaFine
        {
            internal string World;
            internal PlayerStore Store;
            internal StoreClientInstance Client;
            internal int Amount;
            internal int Seq;
            internal int Day;
        }

        private static bool _hooked;

        /// <summary>原版已经进了终局（逮捕等）。原版重罪终局优先，此后的电玩结算一律让路。</summary>
        private static bool _vanillaTerminal;
        /// <summary>本进程内我们已经执行过一次裁决终局（至多一次）。</summary>
        private static bool _arrestExecuted;
        /// <summary>保释提交的再入锁：同一笔提交重入不补扣。</summary>
        private static bool _bailSubmitting;
        /// <summary>附加罚款结算的再入锁（我们自己的 PayMoney 会再次进宿主）。</summary>
        private static bool _settling;
        /// <summary>标记"这次 PayMoney 是本模组自己发的"，避免把自己的付款误认成原版 HIGH 的实付。</summary>
        private static bool _selfPay;
        /// <summary>我们自己调 ExecuteGameOver 时置位，用来把自己那次和原版终局区分开。</summary>
        private static bool _selfTerminal;

        private static VerdictSession _verdict;
        private static PendingVanillaFine _pendingVanilla;

        internal static bool VanillaTerminal { get { return _vanillaTerminal; } }
        internal static bool SelfPaying { get { return _selfPay; } }
        /// <summary>现在有没有"等原版 HIGH 实付"的期待（没有就完全不必参与 PayMoney 的核账）。</summary>
        internal static bool AwaitingVanillaFine { get { return _pendingVanilla != null; } }

        // ================================================================ 注册 / 复位
        internal static void Register()
        {
            if (_hooked) return;
            try
            {
                ArcPiracyClients.Register();
                // 换档/读档：只复位进程内这些一次性开关，台账本身跟着存档走（不在这里清）
                ModHook.OnGameLoadedNormal += OnGameLoaded;
                // 每天生成来客的时机：排律师函/裁决（只是排队，不算送达）
                ModHook.OnGenerateCustomerLate += OnDailyTick;
                _hooked = true;
                ArcLog.Info("piracy registered: threshold=" + ArcPiracyPolicy.CaseThresholdDiscs
                            + " discs, bail=" + ArcPiracyPolicy.BailCost + " (once per save)"
                            + ", letter+" + ArcPiracyPolicy.LetterDelayDays + "d, verdict+"
                            + ArcPiracyPolicy.VerdictDelayDays + "d");
            }
            catch (Exception e) { ArcLog.Error("piracy register failed", e); }
        }

        private static void OnGameLoaded()
        {
            try
            {
                ResetRuntime();
                ArcLog.Info("piracy runtime reset (game loaded)");
            }
            catch (Exception e) { ArcLog.Warn("piracy reset failed: " + e.Message); }
        }

        /// <summary>换档 / 读档 / 热重载后的进程内复位。台账不在这里清（它在存档里）。</summary>
        internal static void ResetRuntime()
        {
            _vanillaTerminal = false;
            _arrestExecuted = false;
            _bailSubmitting = false;
            _settling = false;
            _selfPay = false;
            _selfTerminal = false;
            _verdict = null;                 // 旧按钮/旧裁决会话在加载后一律不算数
            _pendingVanilla = null;
        }

        internal static int Today()
        {
            try
            {
                if (StoreStation.Instance == null) return -1;
                return StoreStation.Instance.dayCounter;
            }
            catch { return -1; }
        }

        // ================================================================ 一、实扣入账（由窄证据桥调用）
        /// <summary>
        /// 桥已经核实过"真的从容器里移除了这么多份"，这里只治账：
        /// 记累计、记这一批的附加罚款与闸门、必要时越线立案，然后给一条**只在实际查获时**出现的提示。
        /// 扣钱不在这里：由处置边界按闸门决定（见 <see cref="TrySettleCollectableFines"/>）。
        /// </summary>
        internal static int RecordSeizure(int day, int discs, int fineDue, PiracyFineGate gate, int vanillaFine)
        {
            if (discs <= 0) return 0;
            try
            {
                PiracyLedger ledger = ArcPiracyState.Load();
                PiracySeizureRecord rec = ledger.RecordSeizure(day, discs, fineDue, gate, vanillaFine);
                if (rec == null) return 0;

                bool opened = false;
                if (ArcPiracyPolicy.ShouldOpenCase(ledger.TotalSeized, ledger.Watermark, ledger.Active != null))
                {
                    PiracyProcedureRecord p = ledger.OpenProcedure(day);
                    opened = true;
                    ArcLog.Info("piracy case opened: " + p.ProgramId + " at day " + day
                                + " (total=" + ledger.TotalSeized + ", watermark=" + ledger.Watermark
                                + ", letter earliest day " + p.LetterDueDay + ")");
                }

                bool saved = ArcPiracyState.Save(ledger);
                ArcLog.Info("piracy seizure recorded: day=" + day + " discs=" + discs + " fine=" + fineDue
                            + " gate=" + gate + " seq=" + rec.Seq
                            + " total=" + ledger.TotalSeized + " outstanding=" + ledger.OutstandingFine
                            + " collectable=" + ledger.CollectableFine + " saved=" + saved);

                // 只有实际查获才有这条追加提示；立案那一刻连同凭单正文一起说清楚"钱到没到"
                Notify(opened
                    ? ArcPiracyTexts.SeizureNotice + " " + ArcPiracyTexts.ReceiptBody
                    : ArcPiracyTexts.SeizureNotice);
                return rec.Seq;
            }
            catch (Exception e)
            {
                ArcLog.Error("piracy record seizure failed", e);
                return 0;
            }
        }

        // ================================================================ 二、混合 HIGH：等原版实付
        /// <summary>
        /// 登记"原版那一笔 HIGH 罚款还没扣"的期待。只有同世界、同店、同一个检查来客实例、
        /// 同金额、同一天、而且现金**真的少了这么多**，才认它扣到了（见 <see cref="OnPaymentObserved"/>）。
        /// 绝不拿"次日/换客户/已经排了那句对白"去猜缴。
        /// </summary>
        internal static void ArmVanillaFineExpectation(
            string world, PlayerStore store, StoreClientInstance client, int amount, int seq)
        {
            try
            {
                if (seq <= 0 || amount <= 0) return;
                if (store == null || client == null) return;
                _pendingVanilla = new PendingVanillaFine
                {
                    World = world ?? "",
                    Store = store,
                    Client = client,
                    Amount = amount,
                    Seq = seq,
                    Day = Today(),
                };
                ArcLog.Info("piracy: waiting for the vanilla HIGH fine to be actually paid (amount="
                            + amount + ", seq=" + seq + ")");
            }
            catch (Exception e) { ArcLog.Warn("piracy arm vanilla fine failed: " + e.Message); }
        }

        /// <summary>
        /// 由 <c>PlayerStore.PayMoney(int, bool)</c> 的接缝回报一次真实扣款：
        /// <paramref name="delta"/> 是这次调用前后现金的实际差值（先扣后抛错也能算出来）。
        /// 只有对上期待里的那一笔才放行我们的附加罚款。
        /// </summary>
        internal static void OnPaymentObserved(PlayerStore store, int amount, int delta)
        {
            PendingVanillaFine pending = _pendingVanilla;
            if (pending == null) return;
            try
            {
                if (amount <= 0 || amount != pending.Amount) return;
                if (delta != amount) return;                        // 没真扣到，不算
                if (!ReferenceEquals(store, pending.Store)) return;
                PlayerStore now = PlayerStore.Instance;
                if (now == null || !ReferenceEquals(now, pending.Store)) return;
                if (!ReferenceEquals(now.currentClientInstance, pending.Client)) return;   // 换客户/换世界都不算
                if (!ArcPiracyPolicy.WorldMatches(pending.World, ArcPiracyState.CurrentWorld())) return;
                if (Today() != pending.Day) return;

                _pendingVanilla = null;
                PiracyLedger ledger = ArcPiracyState.Load();
                PiracySeizureRecord rec = ledger.FindSeizure(pending.Seq);
                if (rec == null)
                {
                    ArcLog.Warn("piracy: vanilla fine paid but the seizure record is gone (seq=" + pending.Seq + ")");
                    return;
                }
                if (rec.Gate != PiracyFineGate.VanillaFinePending)
                {
                    ArcLog.Info("piracy: vanilla fine paid, gate already " + rec.Gate + " for seq=" + rec.Seq);
                    return;
                }
                rec.Gate = PiracyFineGate.Collectable;
                bool saved = ArcPiracyState.Save(ledger);
                ArcLog.Info("piracy: vanilla HIGH fine confirmed paid (amount=" + amount
                            + ", seq=" + rec.Seq + ") -> arcade fine released, saved=" + saved);
                TrySettleCollectableFines();
            }
            catch (Exception e) { ArcLog.Error("piracy payment observation failed", e); }
        }

        // ================================================================ 三、附加罚款的实际收取
        /// <summary>
        /// 整笔收还放行的附加罚款（按案卷从旧到新，一条一条整笔扣，绝不拆零、绝不扣成负数）。
        /// 受理点只有两个：真实处置边界（非终局那一路）与原版 HIGH 罚款被确认实付的那一刻；
        /// 另外在裁决到柜时复核一次——那只是补收"当时钱不够"的条目，不猜任何原版缴费。
        /// </summary>
        internal static void TrySettleCollectableFines()
        {
            if (_settling) return;
            if (_vanillaTerminal) return;
            PlayerStore store = PlayerStore.Instance;
            if (store == null) return;

            _settling = true;
            try
            {
                PiracyLedger ledger = ArcPiracyState.Load();
                if (ledger.CollectableFine <= 0) return;

                int settled = 0, paidNow = 0;
                for (int i = 0; i < ledger.Seizures.Count; i++)
                {
                    PiracySeizureRecord s = ledger.Seizures[i];
                    if (!ArcPiracyPolicy.FineCollectable(s)) continue;
                    int due = s.Outstanding;
                    if (due <= 0) continue;
                    if (store.playerCash < due)
                    {
                        ArcLog.Info("piracy fine pending: due=" + due + " cash=" + store.playerCash);
                        break;
                    }

                    int before = store.playerCash;
                    _selfPay = true;
                    try { store.PayMoney(due, true); }
                    catch (Exception e)
                    {
                        // PayMoney 先扣钱、再放音效：音效那一句抛错时钱其实已经扣了。
                        // 所以这里不重试，只按**真实差值**结算。
                        ArcLog.Warn("piracy fine PayMoney threw (checking cash delta): " + e.Message);
                    }
                    finally { _selfPay = false; }

                    int after = store.playerCash;
                    int delta = before - after;
                    if (delta <= 0)
                    {
                        ArcLog.Error("piracy fine deduction not confirmed (due=" + due
                                     + " before=" + before + " after=" + after + ") -> stop, nothing recorded");
                        break;
                    }
                    if (delta >= due)
                    {
                        s.FinePaid = s.FineDue;                   // 到账固定结算：不重扣
                        settled++;
                        paidNow += due;
                        continue;
                    }
                    // 少见的"扣了但不足一笔"：按实扣记，余款留在待结算，下次复核
                    s.FinePaid = s.FinePaid + delta;
                    ArcLog.Warn("piracy fine partially deducted: due=" + due + " paid=" + delta
                                + " seq=" + s.Seq);
                    settled++;
                    paidNow += delta;
                    break;
                }

                if (settled > 0)
                {
                    bool saved = ArcPiracyState.Save(ledger);
                    ArcLog.Info("piracy fine settled: records=" + settled + " amount=" + paidNow
                                + " outstanding=" + ledger.OutstandingFine
                                + " collectable=" + ledger.CollectableFine + " saved=" + saved);
                }
            }
            catch (Exception e) { ArcLog.Error("piracy fine settle failed", e); }
            finally { _settling = false; }
        }

        // ================================================================ 四、每天排律师函 / 裁决
        private static void OnDailyTick(StoreClientManager manager)
        {
            try
            {
                if (manager == null) return;
                if (ArcPiracyBridge.HasOpenScope) return;          // 检查中间不排客
                if (PlayerStore.Instance == null) return;

                int today = Today();
                if (today < 1) return;

                PiracyLedger ledger = ArcPiracyState.Load();
                PiracyProcedureRecord p = ledger.Active;
                if (p == null) return;

                if (ArcPiracyPolicy.LetterDueOn(today, p))
                {
                    EnsureQueued(manager, ArcPiracyClients.IdLetterCourier);
                    return;
                }
                if (ArcPiracyPolicy.VerdictDueOn(today, p))
                {
                    EnsureQueued(manager, ArcPiracyClients.IdJudge);
                    return;
                }
                if (ArcPiracyPolicy.DecisionStillOpen(p))
                {
                    // 上次没做完决定（被打断/没轮到他）：来日重试**同一阶段**，不重排已完成的阶段
                    EnsureQueued(manager, ArcPiracyClients.IdJudge);
                }
            }
            catch (Exception e) { ArcLog.Error("piracy daily tick failed", e); }
        }

        /// <summary>
        /// 只把来客排进队列。AddClient 没有入队回执，所以这里**只**在确实看到他在栈里/柜台上
        /// 才算"排上了"；排队本身永远不算送达。
        /// </summary>
        private static bool EnsureQueued(StoreClientManager manager, string identifier)
        {
            try
            {
                if (IsAtCounter(identifier)) return false;
                if (IsInStack(manager, identifier)) return false;

                StoreClient client = string.Equals(identifier, ArcPiracyClients.IdLetterCourier, StringComparison.Ordinal)
                    ? ArcPiracyClients.CreateLetterCourier()
                    : ArcPiracyClients.CreateJudge();
                if (client == null) return false;

                manager.AddClient(client);
                bool queued = IsInStack(manager, identifier);
                ArcLog.Info("piracy " + identifier + " queued=" + queued + " (day " + Today() + ")");
                return queued;
            }
            catch (Exception e)
            {
                ArcLog.Error("piracy queue " + identifier + " failed", e);
                return false;
            }
        }

        private static bool IsInStack(StoreClientManager manager, string identifier)
        {
            try
            {
                if (manager == null || manager.clientStack == null) return false;
                for (int i = 0; i < manager.clientStack.Count; i++)
                {
                    StoreClient c = manager.clientStack[i];
                    if (c != null && string.Equals(c.identifier, identifier, StringComparison.Ordinal)) return true;
                }
            }
            catch { }
            return false;
        }

        internal static bool IsAtCounter(string identifier)
        {
            try
            {
                PlayerStore ps = PlayerStore.Instance;
                if (ps == null || ps.currentClientInstance == null) return false;
                StoreClient bp = ps.currentClientInstance.GetClientBlueprint();
                return bp != null && string.Equals(bp.identifier, identifier, StringComparison.Ordinal);
            }
            catch { return false; }
        }

        // ================================================================ 五、实际送达（到柜那一刻才算）
        /// <summary>
        /// 从 <c>PlayerStore.GetNextClient</c> 的后置调用：原版刚把队首那位放上柜台、写进
        /// <c>currentClientInstance</c>。**只有这一刻**才算"实际送达"——
        /// 排队、来客工厂构造、读档恢复都不算。
        /// </summary>
        internal static void OnClientArrived(StoreClient client)
        {
            try
            {
                if (client == null) return;
                string id = client.identifier;

                // 换了客户：绑在旧来客实例上的"等原版实付"作废（绝不跨客户猜缴）
                DropStalePendingVanilla();

                if (!ArcPiracyClients.IsOurs(id)) return;

                int today = Today();
                PiracyLedger ledger = ArcPiracyState.Load();
                PiracyProcedureRecord p = ledger.Active;
                if (p == null)
                {
                    ArcLog.Warn("piracy " + id + " arrived without an open procedure (ignored)");
                    return;
                }

                if (string.Equals(id, ArcPiracyClients.IdLetterCourier, StringComparison.Ordinal))
                {
                    if (ArcPiracyPolicy.CanMarkLetterDelivered(today, p, true))
                    {
                        p.LetterDeliveredDay = today;
                        p.VerdictDueDay = ArcPiracyPolicy.VerdictEarliestDay(today);
                        p.Stage = PiracyStage.VerdictPending;
                        ArcPiracyState.Save(ledger);
                        ArcLog.Info("piracy letter delivered: " + p.ProgramId + " day " + today
                                    + " (verdict earliest day " + p.VerdictDueDay + ")");
                    }
                    return;
                }

                if (ArcPiracyPolicy.CanMarkVerdictDelivered(today, p, true))
                {
                    p.VerdictDeliveredDay = today;
                    p.Stage = PiracyStage.DecisionPending;
                    ArcPiracyState.Save(ledger);
                    ArcLog.Info("piracy verdict delivered: " + p.ProgramId + " day " + today);
                }
                else if (p.Stage != PiracyStage.DecisionPending)
                {
                    // 日程没到／案已终结：不在这位身上做任何事（也不重排已完成阶段）
                    return;
                }

                // 绑定这次裁决会话：世界 + 案号 + **实际到柜的这个来客实例**
                PlayerStore store = PlayerStore.Instance;
                _verdict = new VerdictSession
                {
                    ProcId = p.Id,
                    Client = store == null ? null : store.currentClientInstance,
                    World = ArcPiracyState.CurrentWorld(),
                    OptionsShown = false,
                };

                // 到柜这一刻按**当前真实状态**重建一遍裁决对话：
                // 排队时构造的那份可能是在钱够/不够的另一天做的，不能拿旧结论当现在的承诺。
                RebuildJudgeDialogue(client);

                // 补收"当时钱不够"的放行条目（不猜任何原版缴费）。
                TrySettleCollectableFines();
            }
            catch (Exception e) { ArcLog.Error("piracy arrival handling failed", e); }
        }

        private static void DropStalePendingVanilla()
        {
            if (_pendingVanilla == null) return;
            try
            {
                PlayerStore store = PlayerStore.Instance;
                if (store == null) { _pendingVanilla = null; return; }
                if (!ReferenceEquals(store, _pendingVanilla.Store)
                    || !ReferenceEquals(store.currentClientInstance, _pendingVanilla.Client)
                    || Today() != _pendingVanilla.Day)
                {
                    ArcLog.Info("piracy: stale vanilla-fine expectation dropped");
                    _pendingVanilla = null;
                }
            }
            catch { _pendingVanilla = null; }
        }

        private static void RebuildJudgeDialogue(StoreClient client)
        {
            try
            {
                if (client == null) return;
                StoreClient fresh = ArcPiracyClients.CreateJudge();
                if (fresh == null || fresh.mainDialogue == null) return;
                client.mainDialogue = fresh.mainDialogue;
                ArcLog.Info("piracy judge dialogue rebuilt at arrival");
            }
            catch (Exception e) { ArcLog.Warn("piracy judge dialogue rebuild failed: " + e.Message); }
        }

        /// <summary>律师函对白真正显示出来时的二次确认（首次标记在到柜那一刻，幂等）。</summary>
        internal static void OnCourierDialogueShown(string identifier)
        {
            try
            {
                if (!string.Equals(identifier, ArcPiracyClients.IdLetterCourier, StringComparison.Ordinal)) return;
                int today = Today();
                PiracyLedger ledger = ArcPiracyState.Load();
                PiracyProcedureRecord p = ledger.Active;
                if (p == null) return;
                if (!ArcPiracyPolicy.CanMarkLetterDelivered(today, p, true)) return;
                p.LetterDeliveredDay = today;
                p.VerdictDueDay = ArcPiracyPolicy.VerdictEarliestDay(today);
                p.Stage = PiracyStage.VerdictPending;
                ArcPiracyState.Save(ledger);
                ArcLog.Info("piracy letter delivered (dialogue shown): " + p.ProgramId + " day " + today);
            }
            catch (Exception e) { ArcLog.Error("piracy courier dialogue mark failed", e); }
        }

        /// <summary>
        /// 裁决选项节点真正显示出来的那一刻：只有这之后，"拒付"才算数。
        /// 同时把"这次裁决摆到玩家面前"钉在**当前这个来客实例**上。
        /// </summary>
        internal static void OnVerdictOptionsShown(int procedureId)
        {
            try
            {
                PlayerStore store = PlayerStore.Instance;
                PiracyLedger ledger = ArcPiracyState.Load();
                PiracyProcedureRecord p = ledger.Active;

                if (_verdict == null || _verdict.ProcId != procedureId)
                {
                    // 兜底：到柜那一次没被记上时，按当前实例补一个会话（不猜任何缴费）
                    ArcLog.Warn("piracy verdict options shown for proc=" + procedureId
                                + " without a bound session; binding the current instance");
                    _verdict = new VerdictSession
                    {
                        ProcId = procedureId,
                        Client = store == null ? null : store.currentClientInstance,
                        World = ArcPiracyState.CurrentWorld(),
                        OptionsShown = false,
                    };
                }
                else if (store != null && !ReferenceEquals(store.currentClientInstance, _verdict.Client))
                {
                    ArcLog.Warn("piracy verdict options shown on a different client instance; ignoring");
                    return;
                }

                if (p == null || p.Id != procedureId)
                {
                    if (_verdict != null && _verdict.ProcId == procedureId) _verdict.OptionsShown = false;
                    return;
                }

                int today = Today();
                if (ArcPiracyPolicy.CanMarkVerdictDelivered(today, p, true))
                {
                    p.VerdictDeliveredDay = today;
                    p.Stage = PiracyStage.DecisionPending;
                    ArcPiracyState.Save(ledger);
                    ArcLog.Info("piracy verdict delivered (dialogue shown): " + p.ProgramId + " day " + today);
                    TrySettleCollectableFines();
                }

                if (p.Stage != PiracyStage.DecisionPending) return;
                _verdict.OptionsShown = true;
                ArcLog.Info("piracy verdict options shown: " + p.ProgramId
                            + " (client=" + (_verdict.Client == null ? "?" : "bound") + ")");
            }
            catch (Exception e) { ArcLog.Error("piracy verdict shown mark failed", e); }
        }

        // ================================================================ 六、保释（每存档一次）
        /// <summary>建裁决对话时问一次：现在画得出可付款的保释选项吗（画不出来就不承诺可办）。</summary>
        internal static bool BailOfferableNow(out int procedureId)
        {
            procedureId = 0;
            try
            {
                PiracyLedger ledger = ArcPiracyState.Load();
                PiracyProcedureRecord p = ledger.Active;
                if (p == null) return false;
                procedureId = p.Id;
                int cash = 0;
                PlayerStore ps = PlayerStore.Instance;
                if (ps != null) cash = ps.playerCash;
                return ArcPiracyPolicy.BailOfferable(
                    p, cash, ArcPiracyPolicy.BailCost, ledger.BailUsedEver,
                    ArcPiracyPolicy.WorldMatches(ledger.World, ArcPiracyState.CurrentWorld()));
            }
            catch (Exception e)
            {
                ArcLog.Error("piracy bail offer check failed", e);
                return false;
            }
        }

        /// <summary>
        /// 点击「缴纳保释金」：先重核（世界/店/这次裁决的来客实例/阶段/终局/机会/现金），
        /// 再锁提交、实扣、核现金变化，同一笔结算里写"这个存档的保释已用 + 本案已保释 + 结案"，
        /// 最后才轮到对白。重入不补扣；已经实付过的不会因为读回/UI 异常再扣一次。
        /// </summary>
        internal static PiracyBailClick TryCommitBail(int procedureId)
        {
            if (_bailSubmitting)
            {
                ArcLog.Warn("piracy bail submit re-entry ignored");
                return PiracyBailClick.Stale;
            }
            try
            {
                PlayerStore store = PlayerStore.Instance;
                if (store == null) return PiracyBailClick.Stale;

                PiracyLedger ledger = ArcPiracyState.Load();
                PiracyProcedureRecord p = ledger.Active;
                string world = ArcPiracyState.CurrentWorld();
                bool worldMatches = p != null && p.Id == procedureId
                                    && ArcPiracyPolicy.WorldMatches(ledger.World, world);
                bool clientMatches = _verdict != null && _verdict.ProcId == procedureId
                                     && ReferenceEquals(_verdict.Client, store.currentClientInstance)
                                     && ArcPiracyPolicy.WorldMatches(_verdict.World, world);

                PiracyBailClick result = ArcPiracyPolicy.DecideBailClick(
                    p, store.playerCash, ArcPiracyPolicy.BailCost,
                    worldMatches, clientMatches, _vanillaTerminal, ledger.BailUsedEver);

                if (result != PiracyBailClick.Committed)
                {
                    ArcLog.Info("piracy bail not committed: " + result
                                + " (proc=" + procedureId + " cash=" + store.playerCash
                                + " usedEver=" + ledger.BailUsedEver + ")");
                    return result;
                }

                _bailSubmitting = true;
                try
                {
                    int before = store.playerCash;
                    _selfPay = true;
                    try { store.PayMoney(ArcPiracyPolicy.BailCost, true); }
                    catch (Exception e)
                    {
                        // 先扣后抛错：钱可能已经扣了，所以不重试，改看真实差值。
                        ArcLog.Warn("piracy bail PayMoney threw (checking cash delta): " + e.Message);
                    }
                    finally { _selfPay = false; }

                    int after = store.playerCash;
                    if (before - after != ArcPiracyPolicy.BailCost)
                    {
                        // 没有真扣下去就不提交：绝不把"喊了流程"当成"钱到账"
                        ArcLog.Error("piracy bail deduction not confirmed (before=" + before + " after=" + after + ")");
                        return PiracyBailClick.Stale;
                    }

                    p.BailUsed = true;
                    p.BailPaid = p.BailPaid + ArcPiracyPolicy.BailCost;
                    p.Resolution = PiracyResolution.BailPaid;
                    p.Stage = PiracyStage.Closed;
                    ledger.ActiveId = 0;
                    // 每存档一次：机会在同一个结算里钉死，压缩与读档都刷新不了它
                    ledger.BailUsedEver = true;
                    ledger.BailPaidTotal = ledger.BailPaidTotal + ArcPiracyPolicy.BailCost;
                    ledger.BailProcedureId = p.Id;
                    ArcPiracyState.Save(ledger);
                    _verdict = null;

                    ArcLog.Info("piracy bail paid (once per save): " + p.ProgramId
                                + " amount=" + ArcPiracyPolicy.BailCost
                                + " cash=" + after + " outstandingFine=" + ledger.OutstandingFine);
                    return PiracyBailClick.Committed;
                }
                finally { _bailSubmitting = false; }
            }
            catch (Exception e)
            {
                _bailSubmitting = false;
                ArcLog.Error("piracy bail commit failed", e);
                return PiracyBailClick.Stale;
            }
        }

        // ================================================================ 七、拒付 → 一次原版逮捕
        /// <summary>
        /// 玩家明确选了「不缴纳」（或保释当场办不成）。原版重罪终局优先；同一案、同一进程内至多一次。
        /// 只有这一次裁决真的摆到玩家面前、而且还是在同一个来客实例上，才执行；加载、旧按钮和中断都不执行。
        /// </summary>
        internal static void ResolveRefusal(int procedureId)
        {
            try
            {
                PlayerStore store = PlayerStore.Instance;
                PiracyLedger ledger = ArcPiracyState.Load();
                PiracyProcedureRecord p = ledger.Active;
                string world = ArcPiracyState.CurrentWorld();
                bool validVerdict = p != null && p.Id == procedureId
                                    && ArcPiracyPolicy.WorldMatches(ledger.World, world);
                bool clientMatches = _verdict != null && _verdict.ProcId == procedureId
                                     && store != null
                                     && ReferenceEquals(_verdict.Client, store.currentClientInstance);
                bool optionsShown = validVerdict && clientMatches && _verdict.OptionsShown;

                if (!ArcPiracyPolicy.RefusalArrests(p, optionsShown, clientMatches, _vanillaTerminal, _arrestExecuted))
                {
                    ArcLog.Info("piracy refusal ignored (proc=" + procedureId + " shown=" + optionsShown
                                + " client=" + clientMatches
                                + " terminal=" + _vanillaTerminal + " arrested=" + _arrestExecuted + ")");
                    return;
                }

                _arrestExecuted = true;
                p.Resolution = PiracyResolution.Refused;
                p.Stage = PiracyStage.Closed;
                ledger.ActiveId = 0;
                ArcPiracyState.Save(ledger);
                _verdict = null;
                ArcLog.Info("piracy verdict executed: " + p.ProgramId);

                ExecuteArrestOnce();
                DismissCurrentClientSafely();
            }
            catch (Exception e) { ArcLog.Error("piracy refusal failed", e); }
        }

        private static void ExecuteArrestOnce()
        {
            try
            {
                PlayerStore store = PlayerStore.Instance;
                if (store == null) return;
                _selfTerminal = true;
                try { store.ExecuteGameOver("arrest"); }
                finally { _selfTerminal = false; }
            }
            catch (Exception e) { ArcLog.Error("piracy arrest ending failed", e); }
        }

        // ================================================================ 八、工具
        /// <summary>原版自己进了终局（例如重罪逮捕）：此后电玩的一切结算让路。</summary>
        internal static void NoteVanillaGameOver()
        {
            try
            {
                if (_selfTerminal) return;     // 我们自己打的那一次不算"原版终局"
                _vanillaTerminal = true;
                _pendingVanilla = null;
                ArcLog.Info("piracy: vanilla game over noted, arcade piracy settlement stands down");
            }
            catch { }
        }

        internal static void DismissCurrentClientSafely()
        {
            try
            {
                PlayerStore store = PlayerStore.Instance;
                if (store == null) return;
                store.DismissCurrentClient(false);
            }
            catch (Exception e) { ArcLog.Error("piracy dismiss failed", e); }
        }

        private static void Notify(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            try
            {
                if (StoreUIManager.Instance != null) StoreUIManager.Instance.Notify(message);
            }
            catch (Exception e) { ArcLog.Warn("piracy notify failed: " + e.Message); }
        }

        /// <summary>只给日志/回执用的台账摘要。</summary>
        internal static string Describe()
        {
            try
            {
                PiracyLedger ledger = ArcPiracyState.Load();
                PiracyProcedureRecord p = ledger.Active;
                return "world=" + (string.IsNullOrEmpty(ledger.World) ? "-" : ledger.World)
                       + " total=" + ledger.TotalSeized
                       + " watermark=" + ledger.Watermark
                       + " outstanding=" + ledger.OutstandingFine
                       + " collectable=" + ledger.CollectableFine
                       + " paid=" + ledger.PaidFine
                       + " cases=" + ledger.Procedures.Count
                       + " bailUsed=" + ledger.BailUsedEver
                       + " active=" + (p == null ? "-" : (p.ProgramId + "/" + p.Stage.ToString()));
            }
            catch (Exception e) { return "describe failed: " + e.Message; }
        }
    }
}
