using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace DeepSpaceArcade
{
    /// <summary>银狼的四态表情。</summary>
    internal enum ArcExpression
    {
        Neutral,   // 平时（sw_portrait）
        Happy,     // 成交瞬间（sw_happy）
        Sad,       // 一件没买就走（sw_sad）
        Afraid,    // 被霰弹枪指着（sw_afraid）
    }

    /// <summary>
    /// 银狼的差分表情控制器。
    ///
    /// 挂钩点全部走原版流程，不去抢 DialogUIManager：
    ///   · 成交        → **StoreClient.onItemSold**（玩家每买她一件货必调的那条路）：
    ///                   立刻换 sw_happy。原版 NegociationUIManager.BuyItem() 买第 1 件货时
    ///                   会被 PlayAcceptDealDialogueOnce() 短路，压根不调 OnDealAccepted；
    ///                   批发 OnWholesaleClick 也不调 —— 所以 OnDealAccepted 只能当兜底。
    ///   · 成交后保持  → 没有定时器。本轮成交过就一直 sw_happy 陪玩家挑货，
    ///                   每帧 Tick() 只做"被写回默认图就改回来"的守护。
    ///   · 空手离开    → PlayerStore.DismissCurrentClient 的前置：换 sw_sad + 说一句失落台词，延时再放人。
    ///   · 拔霰弹枪    → StoreUIManager.EnterShootingMode 的后置只换表情；
    ///                   台词交给原版拔枪反应去播（客户工厂里挂 unholsterDialogue），
    ///                   否则两边同时 StartDialogue 会让立绘与对话框一起串位（同族模组真机踩过）。
    ///   · 收枪        → ExitShootingMode 的后置：成交过回 sw_happy，没成交回 sw_portrait。
    ///
    /// 成交与否记在**客户对象引用**上（_dealtClient），不落全局布尔：
    /// 打发会立刻生成下一位客户，全局布尔会被新客户重置，
    /// 于是"明明成交了"却被判成空手离开。
    ///
    /// 立绘换图走 StoreClientMono.image（SpriteRenderer），同时把 blueprint.spriteName 一起改掉，
    /// 避免下次刷新（重新进场 / 读档）又读回旧图。
    /// </summary>
    internal static class ArcExpressions
    {
        /// <summary>银狼的三个客户蓝图 id 共用同一套表情。</summary>
        internal static readonly string[] ClientIds =
        {
            ArcSilverWolfLines.ClientIdIntro,
            ArcSilverWolfLines.ClientIdSupply,
            ArcSilverWolfLines.ClientIdDelivery,
        };

        private static readonly List<string> _ids = new List<string>(ClientIds);

        // 成交状态只记"这一位"，不设任何定时回退。
        // 旧版本有个 3 秒定时器把 sw_happy 收回去 —— 玩家刚买到手就看见她一秒变回面瘫，
        // 真机截图里表现为"买完立刻冷脸"。现在改成：本轮成交过就一直笑着陪玩家挑货。
        private static StoreClient _dealtClient;

        /// <summary>本模组自己装的 acceptDealDialogue（用来阻止原版台词重复嫁接）。</summary>
        private static readonly List<Dialogue> _acceptHosts = new List<Dialogue>();

        /// <summary>刚被霰弹枪打死的那位（尸体不该再说话）。</summary>
        private static StoreClient _shotDeadClient;

        private static bool _emptyLeavePending;

        // ================================================================ 归属判定
        internal static bool IsOurs(string clientId)
        {
            if (string.IsNullOrEmpty(clientId)) return false;
            for (int i = 0; i < _ids.Count; i++)
                if (_ids[i] == clientId) return true;
            return false;
        }

        /// <summary>柜台上这位是不是银狼（三分支之一）。</summary>
        internal static StoreClient CurrentBlueprint()
        {
            PlayerStore ps = ArcHost.Store;
            if (ps == null || ps.currentClientInstance == null) return null;
            StoreClient bp = ps.currentClientInstance.GetClientBlueprint();
            return (bp != null && IsOurs(bp.identifier)) ? bp : null;
        }

        internal static bool IsCurrentOurs()
        {
            return CurrentBlueprint() != null;
        }

        // ================================================================ 挂接
        /// <summary>
        /// 给银狼的客户蓝图挂上：成交标记、离开前换脸换台词、被枪指着时的那句台词。
        /// 客户工厂在 return 之前调用一次。
        ///
        /// 首次引导那一位**不挂离开台词**：她讲完教程就自己走，
        /// 这时候来一句"一件都不收？白跑一趟"完全是打自己的脸。
        /// </summary>
        internal static void AttachClient(StoreClient c)
        {
            if (c == null || !IsOurs(c.identifier)) return;
            try
            {
                bool allowLeaveLines = c.identifier != ArcSilverWolfLines.ClientIdIntro;
                _emptyLeavePending = false;
                _shotDeadClient = null;      // 新客户上台，上一位的死讯翻篇

                // ★ 成交的**第一现场**是 onItemSold，不是 onDealAccepted。
                //
                //   原版 NegociationUIManager.BuyItem() 买第 1 件货时走 PlayAcceptDealDialogueOnce()：
                //   只要客户身上有 acceptDealDialogue，它就直接 StartDialogue 然后 **return true**，
                //   storeClient.OnDealAccepted() 根本不会被调用；整单批发 OnWholesaleClick 同样不调。
                //   而 PlayerStore.OnItemBought() → clientBlueprint.OnItemSold(item, cost) 是
                //   **玩家每买她一件货都必调**的，所以表情只能挂在这里才抓得住"买第 1 件"这一刻。
                c.onItemSold = (Action<GameItem, int>)Delegate.Combine(c.onItemSold,
                    (Action<GameItem, int>)((GameItem item, int cost) =>
                    {
                        try
                        {
                            _dealtClient = c;
                            Apply(ArcExpression.Happy);
                            ArcLog.Info("silver wolf: item sold -> happy ("
                                        + (item == null ? "?" : item.identifier) + ", " + cost + ")");
                        }
                        catch (Exception e) { ArcLog.Error("silver wolf onItemSold failed", e); }
                    }));

                if (allowLeaveLines)
                {
                    // 兜底：某条结账路径若没经过 OnItemSold（例如 CompleteBusiness 直接成交），
                    // OnDealAccepted 也会把状态置成成交并换脸。
                    c.onDealAccepted = (Action)Delegate.Combine(c.onDealAccepted, (Action)(() =>
                    {
                        try
                        {
                            _dealtClient = c;
                            Apply(ArcExpression.Happy);
                            ArcLog.Info("silver wolf: deal accepted -> happy");
                        }
                        catch (Exception e) { ArcLog.Error("silver wolf onDealAccepted failed", e); }
                    }));

                    // 玩家点「打发」离开：这一刻才决定说哪句、换哪张脸
                    if (c.allDoneDialogue == null) c.allDoneDialogue = new Dialogue();
                    // 原版 endActionDelay 默认 1.1 秒：玩家刚读完那句收场语人就消失了。
                    // 这里跟着电玩这一档统一留白（ArcHost.LingerSeconds）。
                    c.allDoneDialogue.endActionDelay = ArcHost.LingerSeconds;
                    c.allDoneDialogue.SetStartAction((Action)(() =>
                    {
                        try
                        {
                            bool ok = IsDealt(c);
                            Apply(ok ? ArcExpression.Happy : ArcExpression.Sad);
                            string line = ok
                                ? ArcSilverWolfLines.PickLine(ArcSilverWolfLines.DealHappyLines)
                                : ArcSilverWolfLines.PickLine(ArcSilverWolfLines.LeaveEmptySadLines);
                            if (!string.IsNullOrEmpty(line)) c.allDoneDialogue.SetText(c.displayName, line);
                        }
                        catch (Exception e) { ArcLog.Error("silver wolf allDone startAction failed", e); }
                    }));
                }

                // 被霰弹枪指着：台词交给原版的拔枪反应播（时机由游戏掌握，不会和别的事件抢对话框）
                c.unholsterDialogue = (Func<Dialogue>)(() =>
                {
                    string line = ArcSilverWolfLines.PickLine(ArcSilverWolfLines.ShotgunAfraidLines);
                    if (string.IsNullOrEmpty(line)) return null;
                    return new Dialogue().SetText(c.displayName, line);
                });

                ArcLog.Info("silver wolf expression attached: " + c.identifier);
            }
            catch (Exception e) { ArcLog.Error("silver wolf expression attach failed", e); }
        }

        /// <summary>
        /// 给银狼装一句**专属**的 acceptDealDialogue，替掉 AddBasicDialog() 塞进来的原版路人台词。
        ///
        /// 为什么必须在 FinishCreation（→CompleteClientCreation）**之前**装：
        ///   StoreClient.CompleteClientCreation 会把 ()=&gt;OnDealAccepted(acceptDealDialogue)
        ///   组合到 acceptDealDialogue.startAction 上。先装我们的节点，原版就会在
        ///   "我们切笑脸 + 说专属台词"之后继续走结账流程（业务全完成时补播 allDoneDialogue）；
        ///   晚装则这段组合不会发生，结账收尾就断了。
        ///
        /// 节点本身写进 _acceptHosts：ArcDealAcceptedPatch 见到它就不再嫁接第二句，
        /// 否则同一笔成交会让银狼说两遍（真机踩过：先专属后兜底，连着两句都在夸玩家）。
        /// </summary>
        internal static void InstallAcceptDealDialogue(StoreClient c)
        {
            if (c == null) return;
            try
            {
                Dialogue accept = new Dialogue();
                accept.SetText(c.displayName, ArcSilverWolfLines.PickLine(ArcSilverWolfLines.DealHappyLines)
                                             ?? ArcSilverWolfLines.IntroReplyEnd);
                accept.SetStartAction((Action)(() =>
                {
                    try
                    {
                        _dealtClient = c;
                        Apply(ArcExpression.Happy);
                        ArcLog.Info("silver wolf accept dialogue startAction -> happy");
                    }
                    catch (Exception e) { ArcLog.Error("silver wolf accept startAction failed", e); }
                }));

                c.acceptDealDialogue = accept;
                c.acceptDealDialoguePlayed = false;

                _acceptHosts.Add(accept);
                if (_acceptHosts.Count > 12) _acceptHosts.RemoveAt(0);

                ArcLog.Info("silver wolf accept dialogue installed: " + c.identifier);
            }
            catch (Exception e) { ArcLog.Error("silver wolf accept dialogue install failed", e); }
        }

        /// <summary>这个对话节点是不是我们自己装的 acceptDealDialogue（按引用比对）。</summary>
        internal static bool IsOurAcceptHost(Dialogue d)
        {
            if (d == null) return false;
            for (int i = 0; i < _acceptHosts.Count; i++)
                if (ReferenceEquals(_acceptHosts[i], d)) return true;
            return false;
        }

        // ================================================================ 换脸
        /// <summary>把某个表情应用到柜台上的银狼。</summary>
        internal static void Apply(ArcExpression state)
        {
            try
            {
                StoreClient bp = CurrentBlueprint();
                if (bp == null) return;   // 柜台上不是她：绝不乱换别人的脸

                string key;
                switch (state)
                {
                    case ArcExpression.Happy: key = ArcSilverWolfLines.SpriteHappy; break;
                    case ArcExpression.Sad: key = ArcSilverWolfLines.SpriteSad; break;
                    case ArcExpression.Afraid: key = ArcSilverWolfLines.SpriteAfraid; break;
                    default: key = ArcSilverWolfLines.SpriteNeutral; break;
                }
                Sprite sp = ArcPortrait.Get(key);
                if (sp == null)
                {
                    ArcLog.Warn("expression sprite missing: " + key);
                    return;
                }

                StoreClientMono mono = StoreClientMono.Instance;
                if (mono != null && mono.image != null) mono.image.sprite = sp;

                // 同步到蓝图，避免下次刷新又读回默认图
                bp.spriteName = key;
                ArcLog.Info("silver wolf expression -> " + state + " (" + key + ")");
            }
            catch (Exception e) { ArcLog.Error("silver wolf apply expression failed", e); }
        }

        // ================================================================ 成交状态 + 每帧表情守护
        /// <summary>这一位本轮是否已经从她手里买过东西（按对象引用比对，新客户不会误判）。</summary>
        internal static bool IsDealt(StoreClient c)
        {
            if (c == null) return false;
            return ReferenceEquals(_dealtClient, c);
        }

        /// <summary>
        /// 每帧心跳：**不再有任何"几秒后回面瘫"的定时器**，只做表情守护。
        ///
        /// 守护要解决的问题：成交后柜台立绘偶尔被别的刷新路径写回 sw_portrait
        /// （StoreClientMono 重新进场 / SpriteDict 重建 / 检视面板关闭后重绘）。
        /// 既然玩家已经成交，她这一刻就该是笑脸 —— 发现被写回默认图就立刻改回 sw_happy。
        /// 被枪指着（isShootingMode / isShot）与空手送客（未成交）时一律不插手。
        /// </summary>
        internal static void Tick()
        {
            try
            {
                StoreClient bp = CurrentBlueprint();
                if (bp == null || !IsDealt(bp)) return;

                StoreUIManager ui = StoreUIManager.Instance;
                if (ui != null && (ui.isShootingMode || ui.isShot)) return;

                StoreClientMono mono = StoreClientMono.Instance;
                if (mono == null || mono.image == null || mono.image.sprite == null) return;

                string cur = mono.image.sprite.name;
                if (cur == ArcSilverWolfLines.SpriteHappy || cur == ArcSilverWolfLines.SpriteAfraid) return;

                Apply(ArcExpression.Happy);
                ArcLog.Info("silver wolf expression guard -> happy (was " + cur + ")");
            }
            catch (Exception e) { ArcLog.Error("silver wolf expression tick failed", e); }
        }

        // ================================================================ 状态查询
        internal static bool CurrentDealt
        {
            get
            {
                StoreClient bp = CurrentBlueprint();
                return bp != null && ReferenceEquals(bp, _dealtClient);
            }
        }

        internal static bool EmptyLeavePending { get { return _emptyLeavePending; } }

        /// <summary>开枪当帧记下被打死的那位（尸体不该再开口）。</summary>
        internal static void NoteShotClient()
        {
            try
            {
                StoreUIManager ui = StoreUIManager.Instance;
                if (ui == null || !ui.isShot) return;      // 走"吓跑/存活"分支就不算打死
                _shotDeadClient = CurrentBlueprint();
                if (_shotDeadClient != null)
                    ArcLog.Info("silver wolf shot dead: " + _shotDeadClient.identifier);
            }
            catch (Exception e) { ArcLog.Error("silver wolf NoteShotClient failed", e); }
        }

        /// <summary>当前这位是不是刚被霰弹枪打死 / 正在被治安带走。</summary>
        internal static bool IsClientShotDead()
        {
            StoreUIManager ui = StoreUIManager.Instance;
            if (ui != null && ui.isShot) return true;
            PlayerStore ps = ArcHost.Store;
            if (ps != null && ps.isClientBeingArrested) return true;

            if (_shotDeadClient != null)
            {
                StoreClientInstance cur = ps == null ? null : ps.currentClientInstance;
                if (cur == null) return true;
                StoreClient bp = cur.GetClientBlueprint();
                if (bp == null || ReferenceEquals(bp, _shotDeadClient)) return true;
            }
            return false;
        }

        // ================================================================ 空手离开
        /// <summary>切失落表情 + 播一句失落台词。false 表示这次不该补（会放行原流程）。</summary>
        internal static bool BeginEmptyLeave()
        {
            if (IsClientShotDead()) return false;
            try
            {
                Apply(ArcExpression.Sad);
                _emptyLeavePending = true;
                string line = ArcSilverWolfLines.PickLine(ArcSilverWolfLines.LeaveEmptySadLines);
                if (string.IsNullOrEmpty(line)) return true;

                // 复用客户自己的 allDoneDialogue，而不是再造一个：
                // 原版（以及本模组挂在 allDoneDialogue.startAction 上的那段）
                // 也会播这一句，两个 Dialogue 同时上屏就会看到**两层气泡叠在一起**
                // —— 真机截图里表现为"同一句台词重影且挤在窄气泡里"。
                StoreClient bp = CurrentBlueprint();
                Dialogue d = (bp != null && bp.allDoneDialogue != null) ? bp.allDoneDialogue : new Dialogue();
                d.SetText(ArcSilverWolfLines.DisplayName, line);

                // 已经在屏幕上播着同一句就不要再起一次
                Dialogue cur = DialogUIManager.Instance == null ? null : DialogUIManager.Instance.currentDialog;
                if (cur != null && cur.plainText == line) return true;

                bool started = DialogUIManager.Instance.StartDialogue(d, forcedStart: true);
                ArcLog.Info("silver wolf empty-leave line started=" + started);
                return true;
            }
            catch (Exception e)
            {
                ArcLog.Error("silver wolf BeginEmptyLeave failed", e);
                return false;
            }
        }

        /// <summary>成交后离开：切高兴并确保成交台词一定被说出来。</summary>
        internal static bool BeginDealLeave()
        {
            if (IsClientShotDead()) return false;
            try
            {
                Apply(ArcExpression.Happy);
                // 先立"这次由我们接管"的标记再去说台词：
                // 离开动作最终会绕回来再调一次 DismissCurrentClient，
                // 那时如果标记还没立，就会把同一句台词再说一遍并再延时一次（死循环）。
                _emptyLeavePending = true;

                string line = ArcSilverWolfLines.PickLine(ArcSilverWolfLines.DealHappyLines);
                if (string.IsNullOrEmpty(line)) return true;

                // 原版 allDoneDialogue 播的可能就是这一句，已经说过就不再重复
                Dialogue cur = DialogUIManager.Instance == null ? null : DialogUIManager.Instance.currentDialog;
                if (cur != null && cur.plainText == line) return true;

                Dialogue d = new Dialogue().SetText(ArcSilverWolfLines.DisplayName, line);
                bool started = DialogUIManager.Instance.StartDialogue(d, forcedStart: true);
                ArcLog.Info("silver wolf deal-leave line started=" + started);
                return true;
            }
            catch (Exception e)
            {
                ArcLog.Error("silver wolf BeginDealLeave failed", e);
                return false;
            }
        }
    }

    /// <summary>
    /// 成交瞬间：换 sw_happy，并把一句 DealHappyLines 插进对话链。
    ///
    /// 原版收尾是 hostLine.SetNextDialogue(结账后那句)（见 StoreClient.OnDealAccepted），
    /// 所以这里在它之后把我们的台词插在中间：hostLine → 银狼的成交台词 → 原本的收尾。
    /// 不新开对话框，买卖流程自己会把这几句连着播完，绝不会和别的对话框抢屏。
    ///
    /// 两条真机踩出来的护栏：
    ///   1. 银狼现在已经装了自己的 acceptDealDialogue（那句话本身就是专属成交台词），
    ///      所以**见到自己的节点就不要再嫁接**，否则同一笔成交连说两遍。
    ///   2. 业务还没全完成时（玩家还在挑货），原版会补一句通用台词
    ///      「还有其他想买的吗？」—— 对银狼来说这就是"路人台词"窜戏。
    ///      银狼的三条线一律跳过这句：Prefix 自己调 onDealAccepted（记账 + 换笑脸）后短路，
    ///      业务真正做完时才放行原版，让 allDoneDialogue（已挂专属台词）收尾。
    /// </summary>
    [HarmonyPatch(typeof(StoreClient), "OnDealAccepted")]
    internal static class ArcDealAcceptedPatch
    {
        private static bool Prefix(StoreClient __instance)
        {
            try
            {
                if (__instance == null || !ArcExpressions.IsOurs(__instance.identifier)) return true;

                // 业务全部完成 → 交给原版播 allDoneDialogue（本模组已在它身上挂了表情与台词）
                PlayerStore ps = ArcHost.Store;
                if (ps != null && ps.currentClientInstance != null
                    && StoreClientInstance.IsClientBusinessDone(ps.currentClientInstance))
                    return true;

                // 普通成交：只切表情/记账，不插任何原版路人台词
                if (__instance.onDealAccepted != null) __instance.onDealAccepted();
                return false;
            }
            catch (Exception e)
            {
                ArcLog.Error("silver wolf deal accepted prefix failed", e);
                return true;
            }
        }

        private static void Postfix(StoreClient __instance, Dialogue hostLine)
        {
            try
            {
                if (__instance == null || !ArcExpressions.IsOurs(__instance.identifier)) return;

                // 自己的 acceptDealDialogue 已经说过一句专属成交台词了，不再嫁接
                if (ArcExpressions.IsOurAcceptHost(hostLine)) return;

                string line = ArcSilverWolfLines.PickLine(ArcSilverWolfLines.DealHappyLines);
                if (hostLine == null || string.IsNullOrEmpty(line)) return;

                Dialogue graft = new Dialogue().SetText(__instance.displayName, line);
                Dialogue tail = hostLine.nextDialogue;
                if (tail != null && tail.plainText == line) return;      // 已经插过
                graft.SetNextDialogue(tail);
                hostLine.SetNextDialogue(graft);
                ArcLog.Info("silver wolf deal line grafted");
            }
            catch (Exception e) { ArcLog.Error("silver wolf deal graft failed", e); }
        }
    }

    /// <summary>被枪指着 → 害怕（只换表情，台词交给原版拔枪反应）。</summary>
    [HarmonyPriority(Priority.High)]
    [HarmonyBefore("mod.freya_cornell")]
    [HarmonyPatch(typeof(StoreUIManager), "EnterShootingMode")]
    internal static class ArcEnterShootingPatch
    {
        private static void Postfix()
        {
            try { ArcExpressions.Apply(ArcExpression.Afraid); }
            catch (Exception e) { ArcLog.Error("silver wolf enter shooting failed", e); }
        }
    }

    /// <summary>
    /// 收枪：成交过就回 sw_happy（继续陪玩家挑货），没成交才回默认 sw_portrait。
    /// 旧版本一律回 Neutral —— 于是玩家刚买完东西、被枪指一下再收枪，笑脸就没了。
    /// </summary>
    [HarmonyPriority(Priority.High)]
    [HarmonyBefore("mod.freya_cornell")]
    [HarmonyPatch(typeof(StoreUIManager), "ExitShootingMode")]
    internal static class ArcExitShootingPatch
    {
        private static void Postfix()
        {
            try
            {
                ArcExpressions.Apply(ArcExpressions.CurrentDealt ? ArcExpression.Happy : ArcExpression.Neutral);
            }
            catch (Exception e) { ArcLog.Error("silver wolf exit shooting failed", e); }
        }
    }

    /// <summary>开枪当帧记下"被打死的那位"，防止尸体在 1 秒后的离开台词里开口。</summary>
    [HarmonyPriority(Priority.High)]
    [HarmonyBefore("mod.freya_cornell")]
    [HarmonyPatch(typeof(StoreUIManager), "Shoot")]
    internal static class ArcShootPatch
    {
        // __runOriginal：别的模组的 Prefix 拦下开枪时（例如群友模组"芙蕾雅在柜台就不让开枪"），
        // 原版方法体没跑，这一枪根本没发生 —— 此时绝不能记录"被打死的人"，否则会把活人写成尸体。
        // Harmony 2.4.2 起支持该参数，本机 0Harmony 正是 2.4.2。
        private static void Postfix(bool __runOriginal)
        {
            if (!__runOriginal) return;
            try { ArcExpressions.NoteShotClient(); }
            catch (Exception e) { ArcLog.Error("silver wolf shoot note failed", e); }
        }
    }

    /// <summary>
    /// 「打发」空手离开。
    ///
    /// 原版点「打发」直接调 DismissCurrentClient，**一句台词都不播**；
    /// allDoneDialogue 只在"成交后需求全满足"时才由 OnDealAccepted 播。
    /// 所以"什么都没买就把人赶走"原本是静默的 —— 这里补一句失落台词再放她走。
    /// </summary>
    [HarmonyPriority(Priority.High)]
    [HarmonyBefore("mod.freya_cornell")]
    [HarmonyPatch(typeof(PlayerStore), "DismissCurrentClient")]
    internal static class ArcDismissPatch
    {
        private static bool Prefix(bool callNextWhenPossible, bool right, bool interruptDialog)
        {
            try
            {
                if (!ArcExpressions.IsCurrentOurs()) return true;
                if (ArcExpressions.IsClientShotDead()) return true;
                if (ArcExpressions.EmptyLeavePending) return true;      // 我们自己发起的那次，放行
                PlayerStore ps = ArcHost.Store;
                if (ps == null || ps.storeState != PlayerStore.StoreState.OPEN) return true;

                // 首次引导那位没有"离开台词"（她讲完教程自己走），交给原版遣散即可
                StoreClient bpNow = ArcExpressions.CurrentBlueprint();
                if (bpNow != null && bpNow.identifier == ArcSilverWolfLines.ClientIdIntro) return true;

                bool dealt = ArcExpressions.CurrentDealt;
                if (dealt)
                {
                    if (!ArcExpressions.BeginDealLeave()) return true;
                }
                else
                {
                    if (!ArcExpressions.BeginEmptyLeave()) return true;
                }

                // 延时真正遣散：让玩家把那句话看完
                if (StoreUIManager.Instance != null)
                {
                    StoreUIManager.Instance.StartCoroutine(MetaHelper.WaitAndDo(1.8f, () =>
                    {
                        try
                        {
                            ArcHost.Store?.DismissCurrentClient(callNextWhenPossible, right, interruptDialog);
                        }
                        catch (Exception e) { ArcLog.Error("silver wolf delayed dismiss failed", e); }
                    }));
                }
                return false;
            }
            catch (Exception e)
            {
                ArcLog.Error("silver wolf dismiss prefix failed", e);
                return true;
            }
        }
    }

    /// <summary>每帧心跳：成交后把被写回默认图的立绘改回 sw_happy（不再有任何定时回退）。</summary>
    [HarmonyPatch(typeof(StoreUIManager), "Update")]
    internal static class ArcExpressionTickPatch
    {
        private static void Postfix()
        {
            try { ArcExpressions.Tick(); }
            catch (Exception e) { ArcLog.Error("silver wolf expression tick failed", e); }
        }
    }

    /// <summary>
    /// 名字本地化：电话簿 / 对话记录里必须显示「银狼」。
    ///
    /// StorePhoneClient.GetLocalizedDisplayName() 走 LocHelper.GetLocalizedClientName(locID)，
    /// 而 ClientName 表是游戏本体资源，模组写不进去；没命中时原版还会往日志里丢一条
    /// LOCALIZATION FORMAT FAILED。所以这里对**本模组自己的 key**：
    ///   Prefix 直接短路（既给对名字，也不刷错误日志），
    ///   Postfix 再兜一次（万一别的模组先接管了同一个方法）。
    /// 原版与其他模组的联系人完全不受影响。
    /// </summary>
    [HarmonyPriority(Priority.High)]
    [HarmonyBefore("mod.freya_cornell")]
    [HarmonyPatch(typeof(LocHelper), "GetLocalizedClientName")]
    internal static class ArcClientNamePatch
    {
        internal static bool IsOurNameKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            return key == ArcSilverWolfLines.PhoneLocId
                || key == ArcSilverWolfLines.ClientIdIntro
                || key == ArcSilverWolfLines.ClientIdSupply
                || key == ArcSilverWolfLines.ClientIdDelivery;
        }

        private static bool Prefix(string key, ref string __result)
        {
            try
            {
                if (!IsOurNameKey(key)) return true;
                __result = ArcSilverWolfLines.DisplayName;
                return false;
            }
            catch (Exception e)
            {
                ArcLog.Error("LocHelper.GetLocalizedClientName prefix failed", e);
                return true;
            }
        }

        private static void Postfix(string key, ref string __result)
        {
            try
            {
                if (!IsOurNameKey(key)) return;
                __result = ArcSilverWolfLines.DisplayName;
            }
            catch (Exception e)
            {
                ArcLog.Error("LocHelper.GetLocalizedClientName postfix failed", e);
            }
        }
    }
}
