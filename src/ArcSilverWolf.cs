using System;
using System.Collections.Generic;
using HarmonyLib;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 银狼（Silver Wolf）—— 引导剧情、每周上门供货、7699 加密订货专线、次日送货。
    ///
    /// 三条客户线：
    ///   arc_silverwolf_intro     首次登门，不可轰走，讲完把开荒礼包放桌上并留下号码
    ///   arc_silverwolf_supply    每周定期上门（固定 %7==2，错开退休枪匠的 %7==4）
    ///   arc_silverwolf_delivery  电话下单后次日送货上门，按包裹类型摆货结账
    ///
    /// 排队方式全部走原版通道：
    ///   · 首次登门  PlayerStore.QueueFuturClient(id, 0) —— 闸门打开时 HandleFutureClientQueue 会把它变成今天的下一位
    ///   · 每周供货  StoreClientManager.AddClient（在 OnGenerateCustomerLate 里，和退休枪匠同一层时机）
    ///   · 电话送货  QueueFuturClient(id, 1)
    /// 前提是三个 id 都注册进 StoreClientListDict.storeClientDict，否则 CreateStoreClient 拿不到工厂。
    ///
    /// 状态一律进 ArcState（PlayerStore.itemDisplayNameCache 的一条键），随存档走；
    /// 老存档第一次进店时自动按"还没引导"处理，引导完号码自动补注册 —— 不需要玩家重开档。
    /// </summary>
    internal static class ArcSilverWolf
    {
        /// <summary>电话里可选的四类包裹。</summary>
        internal enum PackType
        {
            None = 0,
            BurnPack = 1,       // 刻录补给包
            HardwarePack = 2,   // 装机硬件包
            RefurbPack = 3,     // 整备工具包
            MachinePack = 4,    // 台式刻录设备包
        }

        /// <summary>每周定期供货的日子（与退休枪匠的 4、农民的 5、水商的 3 全部错开）。</summary>
        internal const int SupplyWeekday = 2;

        private const string VarIntroQueuedDay = "sw_intro_day";

        private static bool _hooked;

        // ================================================================ 注册
        internal static void Register()
        {
            RegisterFactories();
            Hook();
            ArcLog.Info("silver wolf registered: intro / supply / delivery + phone " + ArcSilverWolfLines.PhoneNumber);
        }

        private static void RegisterFactories()
        {
            try
            {
                StoreClientListDict.storeClientDict[ArcSilverWolfLines.ClientIdIntro] = CreateIntro;
                StoreClientListDict.storeClientDict[ArcSilverWolfLines.ClientIdSupply] = CreateSupply;
                StoreClientListDict.storeClientDict[ArcSilverWolfLines.ClientIdDelivery] = CreateDelivery;
            }
            catch (Exception e) { ArcLog.Error("silver wolf client factories failed", e); }

            try
            {
                // 电话号码的对话函数：GetCallDialog 按 dialogFuncId 到 DialogFuncs 里取
                PhoneClientList.DialogFuncs[ArcSilverWolfLines.PhoneDialogFuncId] = CreatePhoneDialog;
            }
            catch (Exception e) { ArcLog.Error("silver wolf phone dialog func failed", e); }
        }

        private static void Hook()
        {
            if (_hooked) return;
            try
            {
                ModHook.OnGameLoadedNormal += OnGameLoaded;
                ModHook.OnGenerateCustomerLate += OnGenerateCustomerLate;
                _hooked = true;
            }
            catch (Exception e) { ArcLog.Error("silver wolf hook failed", e); }
        }

        internal static void Unregister()
        {
            if (_hooked)
            {
                ModHook.OnGameLoadedNormal -= OnGameLoaded;
                ModHook.OnGenerateCustomerLate -= OnGenerateCustomerLate;
                _hooked = false;
            }
            try
            {
                if (StoreClientListDict.storeClientDict != null)
                {
                    StoreClientListDict.storeClientDict.Remove(ArcSilverWolfLines.ClientIdIntro);
                    StoreClientListDict.storeClientDict.Remove(ArcSilverWolfLines.ClientIdSupply);
                    StoreClientListDict.storeClientDict.Remove(ArcSilverWolfLines.ClientIdDelivery);
                }
                if (PhoneClientList.DialogFuncs != null)
                {
                    PhoneClientList.DialogFuncs.Remove(ArcSilverWolfLines.PhoneDialogFuncId);
                }
            }
            catch (Exception e) { ArcLog.Error("silver wolf unregister failed", e); }
        }

        // ---- ES3 写盘剥离（卸载零蓝字：摘除 PhoneClientDict[7699] 与 futurStoreClientIdQueue/DayQueue 中的 arc_* 成对项） ----
        private static StorePhoneClient _detachedPhone;
        private static int _restoreFailures;
        private static readonly List<KeyValuePair<string, int>> _detachedFutureQueue = new List<KeyValuePair<string, int>>();

        internal static void DetachForSave()
        {
            // 上一次没写回去的暂存不能在这里抹掉：清空只在 RestoreAfterSave 真写回之后发生。
            // 这里一清，字典里又没有 7699，下一次 Restore 就无从补起 —— 一次失败等于永久丢号。
            _detachedFutureQueue.Clear();
            PlayerStore store = ArcHost.Store;
            if (store == null) return;

            if (store.PhoneClientDict != null && store.PhoneClientDict.TryGetValue(ArcSilverWolfLines.PhoneNumber, out StorePhoneClient phone))
            {
                _detachedPhone = phone;
                store.PhoneClientDict.Remove(ArcSilverWolfLines.PhoneNumber);
            }

            if (store.futurStoreClientIdQueue != null && store.futurStoreClientDayQueue != null)
            {
                List<string> ids = store.futurStoreClientIdQueue;
                List<int> days = store.futurStoreClientDayQueue;
                for (int i = ids.Count - 1; i >= 0; i--)
                {
                    string id = ids[i];
                    if (id != null && id.StartsWith("arc_", StringComparison.Ordinal))
                    {
                        int dayVal = i < days.Count ? days[i] : 0;
                        _detachedFutureQueue.Add(new KeyValuePair<string, int>(id, dayVal));
                        ids.RemoveAt(i);
                        if (i < days.Count) days.RemoveAt(i);
                    }
                }
            }
        }

        internal static void RestoreAfterSave()
        {
            PlayerStore store = ArcHost.Store;
            if (store != null)
            {
                if (_detachedPhone != null && store.PhoneClientDict != null)
                {
                    store.PhoneClientDict[ArcSilverWolfLines.PhoneNumber] = _detachedPhone;
                }
                if (_detachedFutureQueue.Count > 0 && store.futurStoreClientIdQueue != null && store.futurStoreClientDayQueue != null)
                {
                    List<string> ids = store.futurStoreClientIdQueue;
                    List<int> days = store.futurStoreClientDayQueue;
                    for (int i = _detachedFutureQueue.Count - 1; i >= 0; i--)
                    {
                        KeyValuePair<string, int> kv = _detachedFutureQueue[i];
                        ids.Add(kv.Key);
                        days.Add(kv.Value);
                    }
                }
            }
            _detachedFutureQueue.Clear();

            // 电话那格只有真写回字典之后才丢暂存。store 没了、字典没了、写入没落地，都算没写回：
            // 暂存留着，下一次 DetachForSave 不再抹它，下一次 RestoreAfterSave 接着试。
            if (_detachedPhone == null) return;

            bool restored = store != null
                            && store.PhoneClientDict != null
                            && store.PhoneClientDict.ContainsKey(ArcSilverWolfLines.PhoneNumber);
            if (restored)
            {
                _detachedPhone = null;
                _restoreFailures = 0;
                return;
            }

            _restoreFailures++;
            if (_restoreFailures == 2)
                ArcLog.Warn("silver wolf phone restore failed twice in a row, kept in memory for the next save");
        }

        /// <summary>读档后：名片自愈 + 待配送订单救活 + 老存档补排首次登门。</summary>
        private static void OnGameLoaded()
        {
            try
            {
                ArcPortrait.Register();
                ArcDelivery.OnWorldLoaded();
                ArcRepair.OnWorldLoaded();
                if (ArcState.Has(ArcState.FlagIntroDone))
                {
                    EnsurePhoneRegistered();
                    HealStuckPendingDeliveryOnLoad();
                    return;
                }
                QueueIntroIfNeeded(true);
            }
            catch (Exception e) { ArcLog.Error("silver wolf OnGameLoaded failed", e); }
        }

        /// <summary>
        /// 每天生成客人的时机（和退休枪匠同一层）。
        /// 这里负责：首次登门补排 + 电话待配送订单优先插队/丢失自愈 + 每周定期供货。
        /// </summary>
        private static void OnGenerateCustomerLate(StoreClientManager manager)
        {
            try
            {
                // 开店时补一次 7699：存盘剥离窗口或恢复失败留下的空档，当天开店就补回来。
                EnsurePhoneRegistered();

                int day = StoreStation.GetDayCounter();
                if (day < 1) return;

                if (!ArcState.Has(ArcState.FlagIntroDone))
                {
                    QueueIntroIfNeeded(false);
                    return;
                }

                // 优先保障：电话订货的待配送订单绝不压在普通客队尾，也绝不因提前打烊丢失而永久卡在「配送中」
                if (EnsurePendingDeliveryScheduled(manager, day))
                {
                    // 当天已经安排银狼上门交货时，同日不再叠每周定期供货，免得同一天出现两次银狼
                    return;
                }

                // 每周固定供货：day % 7 == 2（day 2/9/16…）
                if (day >= 3 && day % 7 == SupplyWeekday)
                {
                    int last = ArcState.GetValue(ArcState.VarLastSupplyDay, -1);
                    if (last == day) return;                       // 今天已经来过
                    if (IsAtCounter(ArcSilverWolfLines.ClientIdSupply)) return;
                    if (IsInStack(manager, ArcSilverWolfLines.ClientIdSupply)) return;

                    manager.AddClient(CreateSupply());
                    ArcLog.Info("silver wolf weekly supply queued (day " + day + ")");
                }
            }
            catch (Exception e) { ArcLog.Error("silver wolf schedule failed", e); }
        }

        /// <summary>
        /// 待配送订单优先调度与丢失自愈：
        ///   · 原版 HandleFutureClientQueue 走 AddClient 会把送货员压在队尾，玩家提前打烊或客流截断就会直接被清掉，
        ///     导致 FlagPackPending 永久为 true、电话簿永远停在「配送中」。
        ///   · 只要到了约定送达日（day >= dueDay，旧档缺 dueDay 默认 0 立即触发），立刻清掉 futureQueue 残留并用
        ///     AddNextClient 提到队列最前，保证开店第一时间送达。
        /// </summary>
        private static bool EnsurePendingDeliveryScheduled(StoreClientManager manager, int day)
        {
            if (manager == null || !ArcState.Has(ArcState.FlagPackPending)) return false;

            int dueDay = ArcState.GetValue(ArcState.VarPendingPackDueDay, 0);
            if (dueDay > 0 && day < dueDay) return false;

            PlayerStore ps = ArcHost.Store;
            if (ps != null) RemoveFromFutureQueue(ps, ArcSilverWolfLines.ClientIdDelivery);

            if (IsAtCounter(ArcSilverWolfLines.ClientIdDelivery)
                || IsInStack(manager, ArcSilverWolfLines.ClientIdDelivery))
            {
                return true;
            }

            manager.AddNextClient(CreateDelivery());
            ArcLog.Info("silver wolf pending delivery scheduled at front (day=" + day + ", due=" + dueDay + ")");
            return true;
        }

        /// <summary>
        /// 读档救活：若玩家在开店中读入一个已卡在「配送中」多天的存档，当场插到下一位上门交货。
        /// 尚未开店（MORNING/CLOSED）时由开店的 OnGenerateCustomerLate 接管，无需提前插栈。
        /// </summary>
        private static void HealStuckPendingDeliveryOnLoad()
        {
            if (!ArcState.Has(ArcState.FlagPackPending)) return;
            PlayerStore ps = ArcHost.Store;
            if (ps == null || ps.storeClientManager == null) return;

            int day = ArcHost.Day(0);
            if (day < 1) return;
            int dueDay = ArcState.GetValue(ArcState.VarPendingPackDueDay, 0);
            if (dueDay > 0 && day < dueDay) return;

            if (ps.storeState == PlayerStore.StoreState.OPEN)
            {
                EnsurePendingDeliveryScheduled(ps.storeClientManager, day);
            }
        }

        private static void RemoveFromFutureQueue(PlayerStore ps, string id)
        {
            if (ps == null || ps.futurStoreClientIdQueue == null || ps.futurStoreClientDayQueue == null) return;
            for (int i = ps.futurStoreClientIdQueue.Count - 1; i >= 0; i--)
            {
                if (ps.futurStoreClientIdQueue[i] == id)
                {
                    ps.futurStoreClientIdQueue.RemoveAt(i);
                    if (i < ps.futurStoreClientDayQueue.Count) ps.futurStoreClientDayQueue.RemoveAt(i);
                }
            }
        }

        /// <summary>
        /// 排入首次登门。
        ///
        /// day 传 0：闸门打开时 HandleFutureClientQueue 会先把它减 1 再判断 &lt;=0，
        /// 所以这一位就是今天的下一位客人（读档当天就能见到她）。
        /// 用"排队时的天数"记状态而不是布尔：万一那一次被别的流程顶掉，
        /// 隔两天会自动重排一次，不会永远卡在"排过但没来"。
        /// </summary>
        private static void QueueIntroIfNeeded(bool allowRequeue)
        {
            try
            {
                PlayerStore ps = ArcHost.Store;
                if (ps == null) return;
                int day = ArcHost.Day(0);
                if (day < 1) return;
                if (IsAtCounter(ArcSilverWolfLines.ClientIdIntro)) return;
                if (QueueContains(ArcSilverWolfLines.ClientIdIntro)) return;

                int queuedDay = ArcState.GetValue(VarIntroQueuedDay, -1);
                if (queuedDay >= 0 && !allowRequeue && day - queuedDay < 2) return;

                ps.QueueFuturClient(ArcSilverWolfLines.ClientIdIntro, 0);
                ArcState.SetValue(VarIntroQueuedDay, day);
                ArcLog.Info("silver wolf intro queued (day " + day + ", previous=" + queuedDay + ")");
            }
            catch (Exception e) { ArcLog.Error("silver wolf queue intro failed", e); }
        }

        private static bool QueueContains(string id)
        {
            PlayerStore ps = ArcHost.Store;
            return ps != null && ps.futurStoreClientIdQueue != null && ps.futurStoreClientIdQueue.Contains(id);
        }

        private static bool IsInStack(StoreClientManager manager, string id)
        {
            if (manager == null || manager.clientStack == null) return false;
            for (int i = 0; i < manager.clientStack.Count; i++)
            {
                StoreClient c = manager.clientStack[i];
                if (c != null && c.identifier == id) return true;
            }
            return false;
        }

        private static bool IsAtCounter(string id)
        {
            PlayerStore ps = ArcHost.Store;
            if (ps == null || ps.currentClientInstance == null) return false;
            StoreClient bp = ps.currentClientInstance.GetClientBlueprint();
            return bp != null && bp.identifier == id;
        }

        // ================================================================ 公共建号
        private static StoreClient NewClient(string id)
        {
            StoreClient c = new StoreClient();
            c.identifier = id;
            c.displayName = ArcSilverWolfLines.DisplayName;
            // 四张立绘必须在 SpriteDict 里，否则原版会回退成随机拾荒者
            ArcPortrait.Register();
            c.spriteName = ArcSilverWolfLines.SpriteNeutral;
            c.clientFaction = StoreClient.FACTION_LOWER;
            // 和老退休枪匠一样：她不是可以开枪的目标
            c.nonShootable = true;
            return c;
        }

        private static void FinishCreation(StoreClient c)
        {
            // 先让原作按阵营把识破档位和禁收规矩算好（默认路径，不再传 IgnoreExposeFunc: true，
            // 那会连带跳过 noAcceptingContraband 整套计算），再把电玩这一档并进去。
            Func<ItemFeature, StoreClient, bool> vanilla = null;
            try
            {
                c.CompleteClientCreation();
                vanilla = c.canClientExposeFeature;
            }
            catch (Exception e) { ArcLog.Error("silver wolf CompleteClientCreation failed", e); }
            // 她比普通路人识货：仿冒盘、翻新件、磨损盘一眼看穿
            c.canClientExposeFeature = ArcNpcTraits.Wrap(vanilla, ArcNpcTraits.Eye.Trained);
            ArcExpressions.AttachClient(c);
        }

        // ================================================================ 一、首次引导
        internal static StoreClient CreateIntro()
        {
            StoreClient c = NewClient(ArcSilverWolfLines.ClientIdIntro);
            c.dismissable = false;      // 讲完才走
            string name = ArcSilverWolfLines.DisplayName;

            Dialogue n2 = new Dialogue().SetText(name, ArcSilverWolfLines.IntroLine2);
            Dialogue n4 = new Dialogue().SetText(name, ArcSilverWolfLines.IntroLine4);
            Dialogue n5 = new Dialogue().SetText(name, ArcSilverWolfLines.IntroLine5);
            Dialogue n6 = new Dialogue().SetText(name, ArcSilverWolfLines.IntroLine6);
            Dialogue n7 = new Dialogue().SetText(name, ArcSilverWolfLines.IntroLine7);
            Dialogue n8 = new Dialogue().SetText(name, ArcSilverWolfLines.IntroLine8);
            Dialogue n3 = new Dialogue().SetText(name, ArcSilverWolfLines.IntroLine3);
            // 玩家最后那句"记下了，合作愉快"作为独立节点接在她的话后面：
            // 不要把它做成最后一个选项 —— 选项会让 endAction 与"结束对话"的时机打架。
            Dialogue n9 = new Dialogue().SetText("PLAYER", ArcSilverWolfLines.IntroReplyEnd);

            n4.SetNextDialogue(n5);
            n5.SetNextDialogue(n6);
            n6.SetNextDialogue(n7);
            n7.SetNextDialogue(n8);
            n8.SetNextDialogue(n9);

            // 第 7 句落地的同一刻把开荒礼包放到柜台上（免费赠送，属于玩家）
            n7.SetEndAction((Action)(() =>
            {
                try { GiveOpeningKit(); }
                catch (Exception e) { ArcLog.Error("silver wolf opening kit failed", e); }
            }));

            // 玩家应完那句就收尾：记下引导完成 + 立刻开通 7699 + 让她自己离开柜台
            n9.SetEndAction((Action)(() =>
            {
                try
                {
                    ArcState.Set(ArcState.FlagIntroDone);
                    ArcState.SetValue(VarIntroQueuedDay, -1);
                    EnsurePhoneRegistered();
                    ArcLog.Info("silver wolf intro done -> phone " + ArcSilverWolfLines.PhoneNumber + " activated");
                }
                catch (Exception e) { ArcLog.Error("silver wolf intro finish failed", e); }
                try { DialogUIManager.Instance.CurrentClientLeave(); }
                catch (Exception e) { ArcLog.Error("silver wolf intro leave failed", e); }
            }));

            // 两个分叉：各自回到主线的下一句
            Dialogue root = c.mainDialogue.SetText(name, ArcSilverWolfLines.IntroLine1);
            AddReply(root, ArcSilverWolfLines.IntroReply1A, n2);
            AddReply(root, ArcSilverWolfLines.IntroReply1B, n2);

            n2.SetNextDialogue(n3);
            AddReply(n3, ArcSilverWolfLines.IntroReply3A, n4);
            AddReply(n3, ArcSilverWolfLines.IntroReply3B, n4);

            c.AddBasicDialog();
            FinishCreation(c);
            return c;
        }

        /// <summary>
        /// 在 node 上挂一个玩家选项：按钮文字就是 reply 那一句；
        /// 选完由原版把 currentDialog 换成 reply，再顺着 reply.nextDialogue 回到主线。
        /// next 传 null 表示"这句话就是最后一句"。
        /// </summary>
        private static void AddReply(Dialogue node, string label, Dialogue next)
        {
            if (node == null || string.IsNullOrEmpty(label)) return;
            Dialogue pick = new Dialogue().SetText("PLAYER", label);
            if (next != null) pick.SetNextDialogue(next);
            node.AddChoice(DirectoryMaster.Item("$"), "no choice", "", pick, (Action)null);
        }

        /// <summary>
        /// 开荒礼包：两本手册 + 一张正版盘 + 同一款的盗版盘（当场就能拿放大镜对照）+ 一份整备套件。
        /// 全部免费（isOwend = true），落在柜台；柜台满了会顺着店的其它库存格找地方，不会凭空消失。
        /// </summary>
        private static void GiveOpeningKit()
        {
            Give(ArcTexts.IdManualDisc, true);
            Give(ArcTexts.IdManualHardware, true);

            // 那一对盘必须是**同一标题的两版都具备发放资格**：
            // 本周行情标题优先（它本身就从合格池里选出来），否则在同资格池里顺次找一款。
            // 没有候选就**不**发盘 —— 绝不回退到 Titles[0] 那种可能还被锁着的标题。
            int day = ArcSupply.Today();
            ArcDiscs.Title pair = FindOpeningKitPair(day);
            if (pair == null)
            {
                ArcLog.Warn("silver wolf opening kit: no eligible title pair on day " + day + ", discs skipped");
            }
            else
            {
                Give(ArcDiscs.PrefixGenuine + pair.Key, true);   // 正版
                Give(ArcDiscs.PrefixPirate + pair.Key, true);    // 同款盗版
            }

            Give(ArcRefurbish.IdRefurbKit, true);
            ArcLog.Info("silver wolf opening kit delivered (pair=" + (pair == null ? "<none>" : pair.Key) + ")");
        }

        /// <summary>礼包里那一对盘用哪一款：两版都得合格，否则返回 null。</summary>
        private static ArcDiscs.Title FindOpeningKitPair(int day)
        {
            ArcDiscs.Title hot = ArcRelease.CurrentTitle();
            if (hot != null && ArcSupply.BothEditionsAvailable(hot.Key, day, ArcSupplyChannel.OpeningKit))
                return hot;

            List<ArcDiscs.Title> pool = ArcSupply.EligibleGenuineTitles(day);
            for (int i = 0; i < pool.Count; i++)
                if (ArcSupply.BothEditionsAvailable(pool[i].Key, day, ArcSupplyChannel.OpeningKit))
                    return pool[i];
            return null;
        }

        // ================================================================ 二、每周供货
        internal static StoreClient CreateSupply()
        {
            StoreClient c = NewClient(ArcSilverWolfLines.ClientIdSupply);
            c.clientIntent = StoreClient.ClientIntent.SELL;
            c.dismissable = true;
            string name = ArcSilverWolfLines.DisplayName;

            string hello = ArcSilverWolfLines.PickLine(ArcSilverWolfLines.SupplyGreetings);
            if (string.IsNullOrEmpty(hello)) hello = ArcSilverWolfLines.IntroLine2;

            // 开场白之后紧跟一句"本周热销大作情报"——把空间站这周抢什么亲口告诉她
            string tip = ArcSilverWolfLines.BuildHotReleaseTip(ArcRelease.CurrentTitleName());

            Dialogue first = c.mainDialogue.SetText(name, hello);
            Dialogue second = first.NextDialogue().SetText(name, tip);

            // 上货挂在两处，用 OnceGate 保证只上一次：
            //   OnArrival    她走到柜台的那一刻（货先落地，玩家一开口就能看到台面）
            //   endAction    对话被快进 / 重入时的兜底
            OnceGate gate = new OnceGate();
            Action stock = (Action)(() =>
            {
                if (!gate.TryEnter()) return;
                try { StockSupply(); }
                catch (Exception e) { ArcLog.Error("silver wolf supply stock failed", e); }
            });
            c.OnArrival = (Action)Delegate.Combine(c.OnArrival, stock);
            second.SetEndAction(stock);

            // AddBasicDialog 只为拿到 allDoneDialogue（业务全做完的收尾，带遣散动作）。
            // 它塞进来的 acceptDealDialogue 是原版路人通用台词 —— 玩家买第 1 件货时
            // PlayAcceptDealDialogueOnce() 会**优先播它并且跳掉 OnDealAccepted**，
            // 真机表现就是"第一笔成交先说一句路人的话，再冒银狼的台词"。
            // 所以紧接着换成银狼自己的成交台词节点（见 InstallAcceptDealDialogue）。
            c.AddBasicDialog();
            ArcExpressions.InstallAcceptDealDialogue(c);
            FinishCreation(c);
            return c;
        }

        /// <summary>
        /// 每周供货的货单，数量按原版「退休」系列卖家（retired_gunsmith / retired_rancher /
        /// retired_junker 一次摆 8~16 件）的档位来 —— 她是一周只来一次的渠道商，不是随手
        /// 塞两件就走的散客。
        ///
        /// 品种上也补齐了玩家实测缺的那块：以前刻录机和空白盘芯片是**二选一**，
        /// 结果是「给了机器却没有能刻的芯片」，这一趟等于白跑。现在机器照补、芯片每次必带。
        /// </summary>
        private static void StockSupply()
        {
            // 她的"本周来过了"记在真正到店的那一刻，而不是排队的时刻：
            // 排队了却因为打烊没送到时，下周还该照常来。
            ArcState.SetValue(ArcState.VarLastSupplyDay, ArcHost.Day(0));

            bool hasBurner = ArcScan.Count(delegate (GameItem it)
            {
                return it != null && (ArcMachines.IsBurner(it) || it.identifier == ArcMachines.IdBurner);
            }) > 0;

            // 1) 主机 + 刻录源芯片：机器没有就先补一台；空白盘芯片每次必带（机器和芯片缺一不可）。
            if (!hasBurner) Give(ArcMachines.IdBurner, false);
            Give(ArcMachines.IdBlankChip, false);
            if (RNG.Roll(40)) Give(ArcMachines.IdBlankChip, false);

            // 2) 空白盘 3~4 张：刻录是这门生意的日常消耗，两张不够试错。
            int blanks = 3 + RNG.GetRandomInt(0, 1);
            for (int i = 0; i < blanks; i++) Give(ArcDiscs.IdBlank, false);

            // 3) 镜像芯片 2~3 个（刻录源）：只从「当前可发行」的作品里挑。
            //    空白盘打印芯片不算镜像 —— 它印的是空白盘，不能拿来假装供货里有货。
            //    一个都挑不出来时补一张空白盘芯片兜底，别让玩家买到一台没东西可刻的机器。
            int chips = 2 + RNG.GetRandomInt(0, 1);
            int day = ArcSupply.Today();
            int chipsPlaced = 0;
            for (int i = 0; i < chips; i++)
            {
                string chipId = ArcSupply.PickRandomMirrorChipId(day);
                if (chipId == null) break;
                if (Give(chipId, false)) chipsPlaced++;
            }
            if (chipsPlaced == 0)
            {
                Give(ArcMachines.IdBlankChip, false);
                ArcLog.Info("silver wolf supply: no eligible disc image on day " + day + " (blanks only)");
            }

            // 4) 整备耗材：翻新、抛光、维修三件套 + 常有光盘盒。
            Give(ArcRefurbish.IdRefurbKit, false);
            Give(ArcRefurbish.IdDiscPolish, false);
            Give(ArcRepair.IdPart, false);
            if (RNG.Roll(60)) Give(ArcStorage.IdCase, false);

            // 5) 硬件 2~3 件。
            int hw = 2 + RNG.GetRandomInt(0, 1);
            for (int i = 0; i < hw; i++) Give(RandomHardwareId(), false);

            // 6) 霓虹灯牌：玩家店里还没有就顺带摆出来卖，让电玩/硬件卖家稳定上门。
            bool hasGameSign = ArcScan.Count(it => it != null && it.identifier == ArcSigns.IdSignGame) > 0;
            bool hasHwSign = ArcScan.Count(it => it != null && it.identifier == ArcSigns.IdSignHardware) > 0;
            if (!hasGameSign) Give(ArcSigns.IdSignGame, false);
            if (!hasHwSign) Give(ArcSigns.IdSignHardware, false);

            ArcLog.Info("silver wolf supply stocked (hadBurner=" + hasBurner + ", blanks=" + blanks
                        + ", mirrors=" + chipsPlaced + ", hw=" + hw + ")");
        }

        private static readonly string[] HardwarePool =
        {
            "hw_gpu_mk1", "hw_gpu_mk2", "hw_gpu_mk3",
            "hw_ram_32x", "hw_ram_64x", "hw_ram_128x",
            "hw_console",
        };

        internal static string RandomHardwareId()
        {
            string id = HardwarePool[RNG.GetRandomInt(0, HardwarePool.Length - 1)];
            // 四成是拆机翻新件：成色真相藏在真实条件里，放大镜才看得出来
            if (RNG.Roll(40)) id += "_refurb";
            return id;
        }

        internal static string RandomGpuId()
        {
            string[] pool = { "hw_gpu_mk1", "hw_gpu_mk2", "hw_gpu_mk3" };
            return pool[RNG.GetRandomInt(0, pool.Length - 1)];
        }

        internal static string RandomRamId()
        {
            string[] pool = { "hw_ram_32x", "hw_ram_64x", "hw_ram_128x" };
            return pool[RNG.GetRandomInt(0, pool.Length - 1)];
        }

        // ================================================================ 三、次日送货
        internal static StoreClient CreateDelivery()
        {
            StoreClient c = NewClient(ArcSilverWolfLines.ClientIdDelivery);
            c.clientIntent = StoreClient.ClientIntent.SELL;
            c.dismissable = true;
            string name = ArcSilverWolfLines.DisplayName;

            string hello = ArcSilverWolfLines.PickLine(ArcSilverWolfLines.DeliveryGreetings);
            if (string.IsNullOrEmpty(hello)) hello = ArcSilverWolfLines.IntroLine2;

            Dialogue first = c.mainDialogue.SetText(name, hello);

            OnceGate gate = new OnceGate();
            Action deliver = (Action)(() =>
            {
                if (!gate.TryEnter()) return;
                try { DeliverPendingPack(); }
                catch (Exception e) { ArcLog.Error("silver wolf delivery failed", e); }
            });
            c.OnArrival = (Action)Delegate.Combine(c.OnArrival, deliver);
            first.startAction = (Action)Delegate.Combine(first.startAction, deliver);
            first.SetEndAction(deliver);

            // 同 CreateSupply：只为 allDoneDialogue 才调 AddBasicDialog，
            // 紧接着把 acceptDealDialogue 换成银狼专属成交台词。
            c.AddBasicDialog();
            ArcExpressions.InstallAcceptDealDialogue(c);
            FinishCreation(c);
            return c;
        }

        /// <summary>
        /// 把电话里定的那包东西摆上柜台。
        ///
        /// 真正的实交逻辑在 <see cref="ArcDelivery"/>：这里只保留"到货了"这个入口。
        /// 那边做的是**第三次**校验（下单预览 → 下单承诺 → 实际交付），并且：
        ///   · 货单快照在下单那一刻就定下来并写进存档，交付时只补**未交件**；
        ///   · 每放成一件、并且**确认它真的进了店里**，才把已交件数落盘；
        ///   · 落位已成而回执写不下去时锁住那一件，以后补写，绝不再铸第二份；
        ///   · 缺件时保留待单、不扣新冷却、不重排、不退款、不造补偿；
        ///   · 「没有候选」「快照坏了」「无法落位」「全满销毁」在日志里分别写。
        /// </summary>
        private static void DeliverPendingPack()
        {
            ArcDelivery.DeliverPendingPack();
        }

        // ================================================================ 四、7699 加密专线
        /// <summary>
        /// 把 7699 注册进电话簿。三个必须处理的点（照同族模组的坑）：
        ///   1. StorePhoneClient 构造时 phoneState = NotResponding，而 ShownInPhoneBook()
        ///      只认 Cooldown/Regular **且 dialedBefore == true**，所以要显式改这两项；
        ///   2. 老存档里的条目可能缺字段，逐项自愈；
        ///   3. 名字走 LocHelper 补丁（见 ArcClientNamePatch），这里只填 locID。
        /// </summary>
        internal static void EnsurePhoneRegistered()
        {
            try
            {
                PlayerStore store = ArcHost.Store;
                if (store == null || store.PhoneClientDict == null) return;
                if (!ArcState.Has(ArcState.FlagIntroDone)) return;      // 还没见面，不该在地电话簿里

                // 热重载 / 读档后 DialogFuncs 可能已重建，这里补一次
                RegisterPhoneFuncIfNeeded();

                long number = ArcSilverWolfLines.PhoneNumber;
                StorePhoneClient client;
                if (!store.PhoneClientDict.TryGetValue(number, out client) || client == null)
                {
                    client = new StorePhoneClient
                    {
                        displayName = ArcSilverWolfLines.DisplayName,
                        locID = ArcSilverWolfLines.PhoneLocId,
                        dialogFuncId = ArcSilverWolfLines.PhoneDialogFuncId,
                        // 原版 PhoneUIManager 对 Supplier 在声望 LLAVOIDED(-80) 以下直接走忙音、不给提示，
                        // 银狼不是原版供应商体系里的人，标 None 免得被那条规矩连坐。
                        phoneClientType = StorePhoneClient.PhoneClientType.None,
                        cooldownDuration = ArcSilverWolfLines.PhoneCooldownDays,
                        currentCooldown = 0,
                        phoneState = StorePhoneClient.PhoneState.Regular,
                        dialedBefore = true,
                    };
                    store.PhoneClientDict[number] = client;
                    ArcLog.Info("silver wolf phone registered: " + number);
                    return;
                }

                bool healed = false;
                // 老档里已经建好的条目还标着 Supplier —— 只改新建分支不够，声望一跌破 -80 它照样被拦成忙音。
                if (client.phoneClientType == StorePhoneClient.PhoneClientType.Supplier)
                { client.phoneClientType = StorePhoneClient.PhoneClientType.None; healed = true; }
                if (client.dialogFuncId != ArcSilverWolfLines.PhoneDialogFuncId)
                { client.dialogFuncId = ArcSilverWolfLines.PhoneDialogFuncId; healed = true; }
                if (client.locID != ArcSilverWolfLines.PhoneLocId)
                { client.locID = ArcSilverWolfLines.PhoneLocId; healed = true; }
                if (!client.dialedBefore) { client.dialedBefore = true; healed = true; }
                if (client.cooldownDuration != ArcSilverWolfLines.PhoneCooldownDays)
                { client.cooldownDuration = ArcSilverWolfLines.PhoneCooldownDays; healed = true; }
                if (client.phoneState == StorePhoneClient.PhoneState.NotResponding ||
                    client.phoneState == StorePhoneClient.PhoneState.None)
                {
                    client.phoneState = StorePhoneClient.PhoneState.Regular;
                    healed = true;
                }
                if (healed) ArcLog.Info("silver wolf phone fields healed (" + number + ")");
            }
            catch (Exception e) { ArcLog.Error("silver wolf phone register failed", e); }
        }

        private static void RegisterPhoneFuncIfNeeded()
        {
            try
            {
                Func<StorePhoneClient, Dialogue> existing;
                if (PhoneClientList.DialogFuncs.TryGetValue(ArcSilverWolfLines.PhoneDialogFuncId, out existing) && existing != null)
                    return;
                PhoneClientList.DialogFuncs[ArcSilverWolfLines.PhoneDialogFuncId] = CreatePhoneDialog;
            }
            catch (Exception e) { ArcLog.Warn("silver wolf phone func refresh failed: " + e.Message); }
        }

        private static Dialogue CreatePhoneDialog(StorePhoneClient client)
        {
            try
            {
                string name = ArcSilverWolfLines.DisplayName;

                // 分支一：还没见过面（正常不会走到，防旧档串线）
                if (!ArcState.Has(ArcState.FlagIntroDone))
                    return SingleLine(name, ArcSilverWolfLines.PhoneNotReady);

                // 分支二：有待配送订单（sw_pack_pending）——绝不把玩家锁死在一句单行拒绝里：
                //   · 尚未到送达日：说明明天开店第一位送达，同时允许取消重下；
                //   · 已到或超过送达日且营业中未排在队列：当场立刻插到下一位，按铃就能收货；
                //   · 任何状态均提供「取消这单并重置配送状态」出口，彻底根治老档或异常卡单。
                if (ArcState.Has(ArcState.FlagPackPending))
                    return BuildPendingOrderDialog(client);

                if (client != null &&
                    (client.phoneState == StorePhoneClient.PhoneState.Cooldown || client.currentCooldown > 0))
                    return SingleLine(name, ArcSilverWolfLines.PhoneCooldown);

                // 分支三：正常订货
                //
                // 布局约束（真机截图量出来的）：电话界面的选项列表从下往上排，
                // 一屏只放得下 3 行 —— 第 4 行开始会被下方的背包窗口盖住，玩家点不到。
                // 所以 4 个补给包做成两级菜单：一级最多 3 行，二级最多 3 行。
                Dialogue hub = new Dialogue().SetText(name, ArcSilverWolfLines.PhoneHubPrompt);

                Dialogue burnPage = new Dialogue().SetText(name, ArcSilverWolfLines.PhoneGroupBurnPrompt);
                AddOrderOption(burnPage, client, ArcSilverWolfLines.PhoneOptBurnPack, PackType.BurnPack);
                AddOrderOption(burnPage, client, ArcSilverWolfLines.PhoneOptMachinePack, PackType.MachinePack);
                AddBackOption(burnPage, hub, ArcSilverWolfLines.PhoneOptBack);

                Dialogue hwPage = new Dialogue().SetText(name, ArcSilverWolfLines.PhoneGroupHardwarePrompt);
                AddOrderOption(hwPage, client, ArcSilverWolfLines.PhoneOptHardwarePack, PackType.HardwarePack);
                AddOrderOption(hwPage, client, ArcSilverWolfLines.PhoneOptRefurbPack, PackType.RefurbPack);
                AddBackOption(hwPage, hub, ArcSilverWolfLines.PhoneOptBack);

                AddNavigationOption(hub, ArcSilverWolfLines.PhoneOptBurnGroup, burnPage);
                AddNavigationOption(hub, ArcSilverWolfLines.PhoneOptHardwareGroup, hwPage);
                AddOrderOption(hub, client, ArcSilverWolfLines.PhoneOptHangup, PackType.None);

                if (PhoneUIManager.Instance != null && PhoneUIManager.Instance.isQuickDialCall)
                    return hub;   // 电话簿直接点人，跳过开场白

                Dialogue greeting = new Dialogue().SetText(name, ArcSilverWolfLines.PhoneGreeting);
                greeting.SetNextDialogue(hub);
                return greeting;
            }
            catch (Exception e)
            {
                ArcLog.Error("silver wolf phone dialog failed", e);
                return PhoneDialogList.BugDialog();
            }
        }

        private static void AddOrderOption(Dialogue hub, StorePhoneClient client, string label, PackType pack)
        {
            if (hub == null || string.IsNullOrEmpty(label)) return;

            // 当天配不齐的包裹直接把选项置灰，并在标签上写明缺货 ——
            // 之前是照常给一个可点的选项，玩家点下去才吃一句"这批货暂时凑不齐"，
            // 除了扫兴没有别的作用。挂断项（PackType.None）永远可用。
            string reason;
            bool available = pack == PackType.None
                             || ArcDelivery.PackAvailable(pack, ArcSupply.Today(), out reason);
            string shown = available ? label : label + ArcSilverWolfLines.PhoneOptOutOfStock;

            Dialogue pick = new Dialogue().SetText("PLAYER", shown);
            hub.AddChoice(DirectoryMaster.Item("$"), "no choice", "", pick, (Action)(() =>
            {
                try { PlaceOrder(client, pack, pick); }
                catch (Exception e) { ArcLog.Error("silver wolf phone order failed", e); }
            }), () => available);
        }

        /// <summary>纯跳转选项（一级菜单 → 二级菜单），不产生订单。</summary>
        private static void AddNavigationOption(Dialogue from, string label, Dialogue target)
        {
            if (from == null || target == null || string.IsNullOrEmpty(label)) return;
            Dialogue pick = new Dialogue().SetText("PLAYER", label);
            pick.SetNextDialogue(target);
            from.AddChoice(DirectoryMaster.Item("$"), "no choice", "", pick, (Action)null);
        }

        /// <summary>「回去重选」：回到带完整选项的一级订货中枢。</summary>
        private static void AddBackOption(Dialogue from, Dialogue hub, string label)
        {
            if (from == null || hub == null || string.IsNullOrEmpty(label)) return;
            Dialogue pick = new Dialogue().SetText("PLAYER", label);
            pick.SetNextDialogue(hub);
            from.AddChoice(DirectoryMaster.Item("$"), "no choice", "", pick, (Action)null);
        }

        /// <summary>
        /// 下单：分配稳定订单号 → 记下包裹类型与货单快照 → UseService() 进冷却 → 次日由银狼送货上门结账。
        /// 已经有一单在路上时挡住，避免同一天排出好几个送货员。
        ///
        /// 写盘顺序（006）：**先写编号、包裹、快照、回执计数，最后才竖 `sw_pack_pending` 这个总开关**。
        /// 任何一步写不进去（ArcState 现在每个写入口都会读回核实）就整单作废：
        /// 不清冷却、不排次日客、不挂待单 —— 绝不留下"有单但没有货单/编号"的坏单。
        /// </summary>
        private static void PlaceOrder(StorePhoneClient client, PackType pack, Dialogue host)
        {
            string name = ArcSilverWolfLines.DisplayName;

            if (pack == PackType.None)
            {
                host.NextDialogue().SetText(name, ArcSilverWolfLines.PhoneHangupReply).SetEndAction(HangUp);
                return;
            }

            if (ArcState.Has(ArcState.FlagPackPending))
            {
                host.NextDialogue()
                    .SetText(name, "上一单还没送到呢，等收完货再订新的吧。")
                    .SetEndAction(HangUp);
                ArcLog.Info("silver wolf phone order skipped: a pack is already pending");
                return;
            }

            // 承诺之前先核一次：整包今天配不配得齐。配不齐就**什么也不动** ——
            // 不扣冷却、不挂待单、不排次日客，也不假装已经接单。
            int day = ArcSupply.Today();
            string deny;
            if (!ArcDelivery.PackAvailable(pack, day, out deny))
            {
                host.NextDialogue().SetText(name, ArcMarketTexts.OrderNotAvailable).SetEndAction(HangUp);
                ArcLog.Info("silver wolf phone order refused: pack=" + pack + " reason=" + deny);
                return;
            }

            // 货单快照当场定下来并落盘：交付只会照着它补未交件，不会中途换货。
            string buildReason;
            List<string> manifest = ArcDelivery.BuildPackManifest(pack, day, out buildReason);
            if (manifest == null || manifest.Count == 0)
            {
                host.NextDialogue().SetText(name, ArcMarketTexts.OrderNotAvailable).SetEndAction(HangUp);
                ArcLog.Info("silver wolf phone order refused at manifest: pack=" + pack
                            + " reason=" + (buildReason ?? "empty"));
                return;
            }

            // 稳定编号：同一单之后一直用它来核对"落位 / 回执 / 锁"是不是同一笔。
            int orderId;
            if (!ArcState.TryNextPackOrderId(out orderId))
            {
                host.NextDialogue().SetText(name, ArcMarketTexts.OrderNotAvailable).SetEndAction(HangUp);
                ArcLog.Warn("silver wolf phone order refused: could not allocate a stable order id");
                return;
            }

            bool committed = ArcState.SetValue(ArcState.VarPendingPackOrder, orderId)
                          && ArcState.SetValue(ArcState.VarPendingPack, (int)pack)
                          && ArcState.SetValue(ArcState.VarPendingPackDueDay, day + 1)
                          && ArcDelivery.WriteManifest(manifest)
                          && ArcState.SetText(ArcState.VarPendingPackLock, "")
                          && ArcState.SetText(ArcState.VarPendingPackHeal, "");
            if (!committed)
            {
                // 写不进去就什么都不留：不竖待单、不扣冷却、不排次日客。
                ArcDelivery.ClearPendingPackState();
                host.NextDialogue().SetText(name, ArcMarketTexts.OrderNotAvailable).SetEndAction(HangUp);
                ArcLog.Warn("silver wolf phone order refused: pack state could not be written and verified");
                return;
            }

            // 总开关最后竖：它一旦为真，交付路径就会按上面这份编号+快照补货。
            if (!ArcState.Set(ArcState.FlagPackPending))
            {
                ArcDelivery.ClearPendingPackState();
                host.NextDialogue().SetText(name, ArcMarketTexts.OrderNotAvailable).SetEndAction(HangUp);
                ArcLog.Warn("silver wolf phone order refused: the pending flag could not be written");
                return;
            }

            if (client != null)
            {
                try { client.UseService(); }
                catch (Exception e) { ArcLog.Warn("silver wolf phone cooldown failed: " + e.Message); }
            }
            try
            {
                PlayerStore store = ArcHost.Store;
                if (store != null)
                {
                    // 单一事实源调度：不再往原版 futurStoreClientIdQueue 塞队尾客（原版在 MORNING 还会自动 +1，
                    // 双轨并行容易错日或压队尾被早打烊清掉），统一由 OnGenerateCustomerLate 的
                    // EnsurePendingDeliveryScheduled 按 VarPendingPackDueDay (day + 1) 直接排在开店第一位。
                    RemoveFromFutureQueue(store, ArcSilverWolfLines.ClientIdDelivery);
                }
            }
            catch (Exception e) { ArcLog.Error("silver wolf delivery queue cleanup failed", e); }

            host.NextDialogue().SetText(name, ArcSilverWolfLines.PhoneConfirmOrder).SetEndAction(HangUp);
            ArcLog.Info("silver wolf phone order placed: #" + orderId + " " + pack
                        + " (" + manifest.Count + " item(s), dueDay=" + (day + 1) + ")");
        }

        private static Dialogue BuildPendingOrderDialog(StorePhoneClient client)
        {
            string name = ArcSilverWolfLines.DisplayName;
            int today = ArcHost.Day(0);
            int dueDay = ArcState.GetValue(ArcState.VarPendingPackDueDay, 0);
            PlayerStore store = ArcHost.Store;

            string prompt;
            if (dueDay > 0 && today > 0 && today < dueDay)
            {
                prompt = ArcSilverWolfLines.PhonePendingTomorrow;
            }
            else if (store != null && store.storeState == PlayerStore.StoreState.OPEN && store.storeClientManager != null)
            {
                bool queued = IsAtCounter(ArcSilverWolfLines.ClientIdDelivery)
                           || IsInStack(store.storeClientManager, ArcSilverWolfLines.ClientIdDelivery);
                if (!queued)
                {
                    EnsurePendingDeliveryScheduled(store.storeClientManager, today);
                    prompt = ArcSilverWolfLines.PhonePendingDispatchedNow;
                }
                else
                {
                    prompt = ArcSilverWolfLines.PhonePendingAtDoor;
                }
            }
            else
            {
                prompt = ArcSilverWolfLines.PhonePendingNextOpen;
            }

            Dialogue hub = new Dialogue().SetText(name, prompt);

            Dialogue keep = new Dialogue().SetText("PLAYER", ArcSilverWolfLines.PhoneOptPendingKeep);
            keep.NextDialogue().SetText(name, ArcSilverWolfLines.PhonePendingKeepReply).SetEndAction(HangUp);
            hub.AddChoice(DirectoryMaster.Item("$"), "no choice", "", keep, (Action)null);

            Dialogue cancel = new Dialogue().SetText("PLAYER", ArcSilverWolfLines.PhoneOptPendingCancel);
            cancel.NextDialogue().SetText(name, ArcSilverWolfLines.PhonePendingCancelReply).SetEndAction(HangUp);
            hub.AddChoice(DirectoryMaster.Item("$"), "no choice", "", cancel, (Action)(() =>
            {
                try { CancelPendingOrder(client); }
                catch (Exception e) { ArcLog.Error("silver wolf cancel pending order failed", e); }
            }));

            return hub;
        }

        private static void CancelPendingOrder(StorePhoneClient client)
        {
            ArcDelivery.ClearPendingPackState();
            PlayerStore store = ArcHost.Store;
            if (store != null)
            {
                RemoveFromFutureQueue(store, ArcSilverWolfLines.ClientIdDelivery);
                if (store.storeClientManager != null && store.storeClientManager.clientStack != null)
                {
                    store.storeClientManager.clientStack.RemoveAll(
                        c => c != null && c.identifier == ArcSilverWolfLines.ClientIdDelivery);
                }
            }
            if (client != null)
            {
                client.currentCooldown = 0;
                client.phoneState = StorePhoneClient.PhoneState.Regular;
            }
            ArcLog.Info("silver wolf pending order cancelled & reset via 7699");
        }

        private static Dialogue SingleLine(string name, string line)
        {
            return new Dialogue().SetText(name, line).SetEndAction(HangUp);
        }

        private static void HangUp()
        {
            try
            {
                if (PhoneUIManager.Instance != null) PhoneUIManager.Instance.OnPhoneDialogEnd();
            }
            catch (Exception e) { ArcLog.Error("silver wolf hang up failed", e); }
        }

        // ================================================================ 发货小工具
        /// <summary>
        /// "只做一次"的闸门：同一个动作同时挂在 OnArrival 与对话动作上时，
        /// 用它拦住第二次 —— 上货 / 送货绝不能翻倍。
        /// </summary>
        private sealed class OnceGate
        {
            private bool _used;
            internal bool TryEnter()
            {
                if (_used) return false;
                _used = true;
                return true;
            }
        }

        /// <summary>
        /// 给她要处理的一件物品安排落点。两条路必须分开走：
        ///
        ///   · owned = false（**摆出来卖的货**）：走原版 `TryAddDirectSellingItemToTable`。
        ///     那是专门的上柜台入口，会把货当成"待售"摆到柜台上给玩家谈判。
        ///     之前这里一律用 `GraphUtils.EmporiumTryAdd(frontInvinvElement, item)`，那是"塞进店里"的
        ///     通用溢流链：柜台一放满就顺次退到后仓 / 背包 / 展示柜，玩家在柜台上根本看不到那件货，
        ///     也没法通过谈判把它买下来。真机表现就是「只看到一台刻录机，其余全进了背包」。
        ///
        ///   · owned = true（**白送**：新手礼包、整备套件这类）：继续走 `EmporiumTryAdd`。
        ///     赠送的货本来就该直接进玩家的背包/仓库，而且 `AddDirectSellingItemToTable` 内部会把
        ///     owned 强制改回 false，用它送东西等于把礼物变成"要付钱"。
        ///
        /// 返回 true = 有**可证**的落位（用 item.parentInventory 作回执）。
        /// </summary>
        private static bool Give(string identifier, bool owned)
        {
            if (string.IsNullOrEmpty(identifier)) return false;
            PlayerStore store = ArcHost.Store;
            if (store == null) return false;
            try
            {
                GameItem item = DirectoryMaster.Item(identifier);
                if (item == null)
                {
                    ArcLog.Warn("silver wolf item missing: " + identifier);
                    return false;
                }
                GeneralHelper.SetItemOwned(item, owned);

                bool placed;
                if (owned)
                {
                    if (EmporiumEntry.Instance == null || EmporiumEntry.Instance.frontInvinvElement == null)
                    {
                        ArcLog.Warn("silver wolf gift skipped (EmporiumEntry not ready): " + identifier);
                        item.Destroy();
                        return false;
                    }
                    GraphUtils.EmporiumTryAdd(EmporiumEntry.Instance.frontInvinvElement, item);
                    placed = item.parentInventory != null;
                }
                else
                {
                    placed = store.TryAddDirectSellingItemToTable(item);
                }

                if (!placed)
                {
                    ArcLog.Warn("silver wolf supply dropped (counter full): " + identifier);
                }
                return placed;
            }
            catch (Exception e)
            {
                ArcLog.Error("silver wolf give failed: " + identifier, e);
                return false;
            }
        }
    }

    /// <summary>
    /// 电话簿联系人状态：把「上一单还在路上」这件事显示出来。
    ///
    /// 原版 `ContactElement.OnInit` 只看 `phoneState`：Regular → 「就绪」，Cooldown → 倒计时。
    /// 但 `UseService()` 的冷却和 `sw_pack_pending`（待单）是两套独立状态 —— 冷却走完、
    /// 货还没交到玩家手上时，电话簿显示「就绪」，玩家拨进去看到完整订货菜单，
    /// 点了某一包才被「上一单还没送到呢」打回来（玩家实测就是这么撞上的）。
    /// 这里在 OnInit 之后覆写一次状态文字，让电话簿和实际能不能订货对得上。
    /// </summary>
    [HarmonyPatch(typeof(ContactElement), "OnInit", new Type[] { typeof(long) })]
    internal static class ArcPhoneContactStatusPatch
    {
        private static void Postfix(ContactElement __instance, long targetNumber)
        {
            try
            {
                if (__instance == null || __instance.statusTMP == null) return;
                if (targetNumber != ArcSilverWolfLines.PhoneNumber) return;
                if (!ArcState.Has(ArcState.FlagPackPending)) return;
                __instance.statusTMP.text = ArcSilverWolfLines.PhoneStatusDelivering;
            }
            catch (Exception e) { ArcLog.Error("phone contact status patch failed", e); }
        }
    }

    /// <summary>
    /// 打开电话簿前补一次 7699：存盘剥离窗口或恢复失败留下的空档，玩家一开电话簿就补回来。
    /// 必须放 Prefix —— 原版 `PhoneBookUIManager.OpenUI` 会先按字典重建列表，
    /// Postfix 补进去的那一格要等下次打开才看得见。
    /// </summary>
    [HarmonyPatch(typeof(PhoneBookUIManager), "OpenUI", new Type[0])]
    internal static class ArcSilverWolfPhoneBookPatch
    {
        private static void Prefix()
        {
            try { ArcSilverWolf.EnsurePhoneRegistered(); }
            catch (Exception e) { ArcLog.Error("silver wolf phonebook ensure failed", e); }
        }
    }

    /// <summary>
    /// 拿起电话前也补一次 7699，覆盖不开电话簿直接手拨数字的场景。
    /// </summary>
    [HarmonyPatch(typeof(PhoneUIManager), "OpenUI", new Type[0])]
    internal static class ArcSilverWolfPhoneOpenPatch
    {
        private static void Prefix()
        {
            try { ArcSilverWolf.EnsurePhoneRegistered(); }
            catch (Exception e) { ArcLog.Error("silver wolf phone open ensure failed", e); }
        }
    }

}
