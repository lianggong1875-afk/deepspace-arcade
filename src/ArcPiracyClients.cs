using System;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 第四批（012 修订）的两位独立来客：送律师函的代理律师、送达裁决的治安裁决官。
    ///
    /// 为什么是"独立角色 + 稳定程序 ID"：
    ///   · 只登记进 <c>StoreClientListDict.storeClientDict</c>（工厂表），**不进** generalPool 权重表，
    ///     所以永远不会被原版随机散客抽到 —— 只有本模组自己的日程会把他们排进来；
    ///   · identifier 是稳定的私有关键字，重复客由原版 <c>RemoveDuplicateClientsByIdentifier</c>
    ///     那一类语义（同名只留一位）自行去重，本模组不另造队列；
    ///   · 不调用 <c>CompleteSecClient()</c>：那会把"柜台上放上违禁品就开查"的原版钩子挂到我们的人身上，
    ///     等于给原版检查悄悄开第二条入口。这里只做"出示文书/送达裁决"这一件事。
    ///
    /// 关键取舍：裁决对话里的可付款选项**只有当场画得出来才画**（不画就不承诺可办），
    /// 而点击那一刻还有一次完整重核（见 ArcPiracy.TryCommitBail）。
    /// 012：保释是**每个存档一次**，用掉之后后续案不再画选项，也不再念那句"你可以在这里办保释"。
    /// </summary>
    internal static class ArcPiracyClients
    {
        internal const string IdLetterCourier = "arc_piracy_courier";
        internal const string IdJudge = "arc_piracy_judge";

        private static bool _registered;

        internal static void Register()
        {
            if (_registered) return;
            try
            {
                StoreClientListDict.storeClientDict[IdLetterCourier] = CreateLetterCourier;
                StoreClientListDict.storeClientDict[IdJudge] = CreateJudge;
                _registered = true;
                ArcLog.Info("piracy clients registered: " + IdLetterCourier + ", " + IdJudge
                            + " (factory table only, not in generalPool)");
            }
            catch (Exception e) { ArcLog.Error("piracy client factories failed", e); }
        }

        internal static bool IsOurs(string identifier)
        {
            return string.Equals(identifier, IdLetterCourier, StringComparison.Ordinal)
                   || string.Equals(identifier, IdJudge, StringComparison.Ordinal);
        }

        private static StoreClient Common(string id, string name, bool security, bool dismissable)
        {
            StoreClient c = new StoreClient();
            c.identifier = id;
            c.displayName = name;
            c.clientFaction = security ? StoreClient.FACTION_SECURITY : StoreClient.FACTION_LOWER;
            c.clientIntent = StoreClient.ClientIntent.DIALOGUE;
            c.dismissable = dismissable;
            // 他们不是可以开枪的目标，也不会被"打发"逻辑当成普通散客
            c.nonShootable = true;
            c.arrestable = false;
            if (security) c.bubbleColor = "sec";
            return c;
        }

        // ================================================================ 一、送律师函
        internal static StoreClient CreateLetterCourier()
        {
            StoreClient c = Common(IdLetterCourier, ArcPiracyTexts.LetterCourierName, false, true);
            try { c.spriteName = SpriteDict.GetRandomScavSpriteName(); }
            catch { c.spriteName = "scav1"; }

            string n = ArcPiracyTexts.LetterCourierName;
            Dialogue root = c.mainDialogue.SetText(n, ArcPiracyTexts.LetterTitle);
            root.SetStartAction((Action)(() =>
            {
                // 二次确认：文书确实递到了柜台上（首次标记在来客到柜那一刻，见 PlayerStore.GetNextClient 后置）
                try { ArcPiracy.OnCourierDialogueShown(c.identifier); }
                catch (Exception e) { ArcLog.Error("piracy courier dialogue hook failed", e); }
            }));

            Dialogue body = new Dialogue().SetText(n, ArcPiracyTexts.LetterBody);
            body.SetEndAction((Action)(() =>
            {
                try { ArcPiracy.DismissCurrentClientSafely(); }
                catch (Exception e) { ArcLog.Error("piracy courier leave failed", e); }
            }));
            root.SetNextDialogue(body);

            c.CompleteClientCreation(true);
            return c;
        }

        // ================================================================ 二、送达裁决
        internal static StoreClient CreateJudge()
        {
            StoreClient c = Common(IdJudge, ArcPiracyTexts.JudgeName, true, false);
            try { c.spriteName = SpriteDict.GetRandomSecSpriteName(); }
            catch { c.spriteName = "sec1"; }

            string n = ArcPiracyTexts.JudgeName;
            int procedureId;
            bool offerBail = ArcPiracy.BailOfferableNow(out procedureId);

            // 「缴纳保释金」之后的节点：正文由点击结果决定（成功 / 拒付 / 过期）
            Dialogue bailNode = new Dialogue().SetText(n, ArcPiracyTexts.BailPaidLine);
            bailNode.SetEndAction((Action)(() =>
            {
                try { ArcPiracy.DismissCurrentClientSafely(); }
                catch (Exception e) { ArcLog.Error("piracy judge leave failed", e); }
            }));

            // 「不缴纳」之后的节点：原版逮捕结局（和原版 SecurityDialogInspectionArrest 同形）
            Dialogue refuseNode = new Dialogue().SetText(n, ArcPiracyTexts.RefusalLine);
            refuseNode.SetEndAction((Action)(() =>
            {
                try { ArcPiracy.ResolveRefusal(procedureId); }
                catch (Exception e) { ArcLog.Error("piracy refusal failed", e); }
            }));

            // 只有当场画得出可付款选项，才把"你可以在这里办保释"那句说出来
            string opening = offerBail
                ? ArcPiracyTexts.VerdictOpen + " " + ArcPiracyTexts.VerdictBailNote
                : ArcPiracyTexts.VerdictOpen;
            Dialogue root = c.mainDialogue.SetText(n, opening);
            root.SetStartAction((Action)(() =>
            {
                // 只有真正把裁决摆到玩家面前，才允许后面的"拒付"生效
                try { ArcPiracy.OnVerdictOptionsShown(procedureId); }
                catch (Exception e) { ArcLog.Error("piracy verdict shown hook failed", e); }
            }));

            if (offerBail)
            {
                root.AddChoice(DirectoryMaster.Item("yes"), ArcPiracyTexts.OptionPayBail, "", bailNode, (Action)(() =>
                {
                    try
                    {
                        PiracyBailClick result = ArcPiracy.TryCommitBail(procedureId);
                        if (result == PiracyBailClick.Committed)
                        {
                            bailNode.SetText(n, ArcPiracyTexts.BailPaidLine);
                        }
                        else if (ArcPiracyPolicy.BailFailureArrests(result))
                        {
                            // 当场确实不足 / 这个存档的机会已经用掉：这一档就是执行裁决，至多一次
                            bailNode.SetText(n, ArcPiracyTexts.RefusalLine);
                            bailNode.endAction = (Action)(() =>
                            {
                                try { ArcPiracy.ResolveRefusal(procedureId); }
                                catch (Exception e) { ArcLog.Error("piracy refusal after bail failure failed", e); }
                            });
                        }
                        else
                        {
                            // 过期按钮：一分钱不扣、也不执行裁决。只说这次裁决本身，
                            // 绝不重复承诺已经不可能办的保释。
                            bailNode.SetText(n, ArcPiracyTexts.VerdictOpen);
                        }
                    }
                    catch (Exception e) { ArcLog.Error("piracy bail click failed", e); }
                }));
            }

            root.AddChoice(DirectoryMaster.Item("yes"), ArcPiracyTexts.OptionRefuse, "", refuseNode, (Action)null);

            c.CompleteClientCreation(true);
            return c;
        }
    }
}
