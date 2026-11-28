using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 付费情报：复用原版黑市消息贩子（shadyCustomerInformation，50 信用点），
    /// 出售当前世界未来队列中未揭晓的 PGA / 市场低迷情报。
    /// </summary>
    internal static class ArcIntel
    {
        internal const string ShadyIdentifier = "shadyCustomerInformation";
        internal const int ShadyServiceCost = 50;

        private sealed class Offer
        {
            internal StoreEvent Target;
            internal ArcMarketKind Kind;
            internal int StartDay;
            internal bool Settled;
        }

        private static readonly ConditionalWeakTable<StoreClient, Offer> Offers =
            new ConditionalWeakTable<StoreClient, Offer>();

        internal static void Reset()
        {
            // ConditionalWeakTable 随旧来客实例自然失效；读档后不会复用旧来客。
        }

        internal static bool HasSellableOffer()
        {
            StoreEvent ev;
            ArcMarketKind kind;
            return TryPickOffer(out ev, out kind);
        }

        /// <summary>原版消息贩子生成后挂接可售情报（没有可售项就不动原版）。</summary>
        internal static void DressUp(StoreClient client)
        {
            if (client == null) return;
            if (client.identifier != ShadyIdentifier
                || client.clientIntent != StoreClient.ClientIntent.INFORMATION_DEALER
                || client.serviceCost != ShadyServiceCost)
                return;

            StoreEvent ev;
            ArcMarketKind kind;
            if (!TryPickOffer(out ev, out kind)) return;

            Offers.Remove(client);
            Offers.Add(client, new Offer { Target = ev, Kind = kind, StartDay = ev.startDay });
            ArcLog.Info("intel offer armed: " + ev.identifier + " day=" + ev.startDay);
        }

        /// <summary>接管 NegociationUIManager.OnOfferAcceptClick：返回 true 表示已由本模组处理。</summary>
        internal static bool TakeOver(NegociationUIManager ui)
        {
            PlayerStore store = ArcMarket.StoreOrNull();
            if (store == null || store.currentClientInstance == null) return false;
            StoreClient client = store.currentClientInstance.GetClientBlueprint();
            if (client == null) return false;

            Offer offer;
            if (!Offers.TryGetValue(client, out offer) || offer == null) return false;

            // 已经结算过的这一单：不能再扣钱，但也必须刷新界面，
            // 否则原版最后那句 RefreshUI() 被我们拦掉后按钮状态会停在"可购买"上。
            if (offer.Settled)
            {
                if (ui != null) ui.RefreshUI();
                return true;
            }
            if (client.isBusinessComplete || NegociationUIManager.IsTradeLocked()
                || !client.isIntroduced || !store.CanPay(ShadyServiceCost))
                return true;

            if (!IsOfferStillValid(offer))
            {
                offer.Settled = true;
                ShowDialogue(new Dialogue().SetText(Speaker(client), ArcMarketTexts.IntelOfferGone));
                return true;
            }

            string name = Speaker(client);
            string sentence = offer.Kind == ArcMarketKind.Pga
                ? ArcMarketTexts.IntelPga(offer.StartDay)
                : ArcMarketTexts.IntelGlut(offer.StartDay);

            Dialogue intro = new Dialogue().SetText(name, ArcMarketTexts.IntelIntro);
            Dialogue last = intro.NextDialogue().SetText(name, sentence)
                                 .NextDialogue().SetText(name, ArcMarketTexts.IntelClosing);

            // 替换尾节点，避免原版 OnDismiss 再次排期原版事件
            client.acceptDealDialogue = intro;
            client.acceptDealDialogueLastLine = last;

            // ★ 关键：StoreClient.CompleteClientCreation() 是在客户**创建时**读取当时的
            //   acceptDealDialogue / acceptDealDialogueLastLine 并挂上
            //   `() => OnDealAccepted(那个对象)` 的。我们是在运行时才替换成新的对话对象，
            //   那两条委托早已挂在旧对象上 —— 不手动补挂，OnDealAccepted 永远不会被调用，
            //   allDoneDialogue（内含 CurrentClientLeave()）就接不上，真机表现就是
            //   「情报说完了，人卡在柜台不走，只能走过去遣散」。这里显式补回同一条链路。
            last.startAction = (Action)Delegate.Combine(last.startAction, (Action)(() =>
            {
                try { client.OnDealAccepted(last); }
                catch (Exception e) { ArcLog.Error("intel deal-accepted graft failed", e); }
            }));

            store.playerCash -= ShadyServiceCost;
            client.CompleteBusiness();
            offer.Target.IsKnown = true;
            ArcMarket.NoteEventKnown(offer.Target.identifier);
            offer.Settled = true;

            if (EmporiumAudioPlayer.Instance != null) EmporiumAudioPlayer.Instance.PlayRegister();
            if (ui != null) ui.RefreshUI();
            ShowDialogue(intro);
            ArcLog.Info("intel sold: " + offer.Target.identifier + " day=" + offer.StartDay);
            return true;
        }

        private static bool TryPickOffer(out StoreEvent bestEvent, out ArcMarketKind bestKind)
        {
            bestEvent = null;
            bestKind = ArcMarketKind.Glut;

            StoreStation station = ArcMarket.StationOrNull();
            if (station == null || station.storeEventManager == null) return false;
            int today = station.dayCounter;
            if (today < 1) return false;

            StoreEventManager mgr = station.storeEventManager;
            if (mgr.futurEvents == null || mgr.futurEventsDay == null
                || mgr.futurEvents.Count != mgr.futurEventsDay.Count)
                return false;

            int bestPriority = int.MaxValue;
            int bestWait = int.MaxValue;

            for (int i = 0; i < mgr.futurEvents.Count; i++)
            {
                StoreEvent ev = mgr.futurEvents[i];
                if (ev == null || ev.IsKnown || ev.startDay <= today) continue;

                ArcMarketKind kind;
                if (ev.identifier == ArcMarket.IdPga)
                {
                    if (mgr.IsEventActive(ArcMarket.IdPga)) continue;
                    kind = ArcMarketKind.Pga;
                }
                else if (ev.identifier == ArcMarket.IdGlut)
                {
                    if (mgr.IsEventActive(ArcMarket.IdGlut)) continue;
                    kind = ArcMarketKind.Glut;
                }
                else continue;

                int priority = ArcMarket.PriorityOf(kind);
                int wait = mgr.futurEventsDay[i];
                if (bestEvent == null || priority < bestPriority || (priority == bestPriority && wait < bestWait))
                {
                    bestEvent = ev;
                    bestKind = kind;
                    bestPriority = priority;
                    bestWait = wait;
                }
            }
            return bestEvent != null;
        }

        private static bool IsOfferStillValid(Offer offer)
        {
            StoreStation station = ArcMarket.StationOrNull();
            if (station == null || station.storeEventManager == null || offer.Target == null) return false;
            StoreEventManager mgr = station.storeEventManager;
            if (offer.Target.IsKnown || offer.Target.startDay <= station.dayCounter) return false;
            return mgr.futurEvents != null && mgr.futurEvents.Contains(offer.Target);
        }

        private static string Speaker(StoreClient client)
        {
            return client != null && !string.IsNullOrEmpty(client.displayName) ? client.displayName : "消息贩子";
        }

        private static void ShowDialogue(Dialogue dialogue)
        {
            if (DialogUIManager.Instance == null || dialogue == null) return;
            DialogUIManager.Instance.InterruptDialog();
            DialogUIManager.Instance.StartDialogue(dialogue);
        }
    }
}
