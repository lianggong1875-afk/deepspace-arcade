using System;
using System.Collections.Generic;
using HarmonyLib;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 盗版查获、累计罚没、律师函与治安裁决（含每存档一次 1500 信用点保释）。
    ///
    /// 规则：
    ///   · 旁听原版 ContrabandHelper.StartInspection / DisposeContraband（排除假督察 wanted9、伪装盒放过、失窃件与锁定件）；
    ///   · 查获盗版盘时当场没收并计附加罚款（1× unitValue），非逮捕/幸运放过路径下结算罚款；
    ///   · 累计查获达到 watermark + 40 份时立案：次日派发行商代理律师送函，送达次日派治安裁决官送达裁决；
    ///   · 每个存档仅有 1 次保释机会（1500 信用点）；拒付或机会已用尽则走原版逮捕结局；
    ///   · 台账以简单键值对存在 PlayerStore.itemDisplayNameCache["__arcade_piracy__"]，不改原版存档结构。
    /// </summary>
    internal static class ArcPiracy
    {
        internal const string LedgerKey = "__arcade_piracy__";
        internal const string IdLetterCourier = "arc_piracy_courier";
        internal const string IdJudge = "arc_piracy_judge";
        private const string FakeInspectorId = "wanted9";

        internal const int CaseThresholdDiscs = 40;
        internal const int BailCost = 1500;

        // 罚则：按货值三成，扣完至少给玩家留一成现金（且不低于 50），不再一次清零。
        internal const float FineRatio = 0.3f;
        internal const float CashKeepRatio = 0.1f;
        internal const int CashKeepFloor = 50;

        // 文案定稿
        internal const string SeizureNotice = "这些盘不在发行登记里。查扣的货和应缴款都在单子上。";
        internal const string ReceiptBody = "本次查扣的光盘已移交保管。缴款状态以本单登记为准。";
        internal const string LetterTitle = "关于未获授权发行的正式通知";
        internal const string LetterBody =
            "本所代表相关发行商发函。治安部门已移交该店的多次查扣记录。本所已要求将相关记录一并提交裁决。"
            + "请保留各次查扣凭单；本函不受理缴款。";
        internal const string LetterCourierName = "发行商代理律师";
        internal const string VerdictOpen = "发行商的材料和你店里的查扣记录都在案。我来送达裁决。";
        internal const string VerdictBailNote = "你可以在这里办保释。款项到账，我才能放你回店。";
        internal const string OptionPayBail = "缴纳保释金";
        internal const string OptionRefuse = "不缴纳";
        internal const string JudgeName = "治安裁决官";
        internal const string BailPaidLine = "款项已入账。你可以回店，查扣记录仍然保留。";
        internal const string RefusalLine = "这次不能办理保释。我现在执行裁决。";

        private enum Stage { None = 0, LetterPending = 1, VerdictPending = 2, DecisionPending = 3 }

        private sealed class Ledger
        {
            internal string World = "";
            internal int TotalSeized;
            internal int Watermark;
            internal int OutstandingFine;
            internal bool BailUsed;
            internal Stage CaseStage = Stage.None;
            internal int LetterDueDay = -1;
            internal int VerdictDueDay = -1;
        }

        private static bool _hooked;
        private static bool _vanillaTerminal;
        private static bool _arrestExecuted;

        private static bool _inInspection;
        private static bool _luckSaved;
        private static bool _vanillaArrestPath;
        private static readonly List<GameItem> _visitedPirateDiscs = new List<GameItem>();

        internal static void Register()
        {
            if (_hooked) return;
            StoreClientListDict.storeClientDict[IdLetterCourier] = CreateLetterCourier;
            StoreClientListDict.storeClientDict[IdJudge] = CreateJudge;
            ModHook.OnGameLoadedNormal += ResetRuntime;
            ModHook.OnGenerateCustomerLate += OnDailyTick;
            _hooked = true;
        }

        internal static void ResetRuntime()
        {
            _vanillaTerminal = false;
            _arrestExecuted = false;
            _inInspection = false;
            _luckSaved = false;
            _vanillaArrestPath = false;
            _visitedPirateDiscs.Clear();
        }

        private static int Today() => StoreStation.Instance == null ? -1 : StoreStation.Instance.dayCounter;

        // ================================================================ 持久化（私有键）
        private static Ledger LoadLedger()
        {
            Ledger l = new Ledger();
            if (!PlayerStore.HasInstance || PlayerStore.Instance.itemDisplayNameCache == null) return l;
            string raw;
            if (!PlayerStore.Instance.itemDisplayNameCache.TryGetValue(LedgerKey, out raw) || string.IsNullOrEmpty(raw))
                return l;

            string curWorld = PlayerStore.Instance.runID ?? "";
            foreach (string part in raw.Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                string k = part.Substring(0, eq);
                string v = part.Substring(eq + 1);
                int n;
                if (k == "w") l.World = v;
                else if (k == "total" && int.TryParse(v, out n)) l.TotalSeized = n;
                else if (k == "wm" && int.TryParse(v, out n)) l.Watermark = n;
                else if (k == "fine" && int.TryParse(v, out n)) l.OutstandingFine = n;
                else if (k == "bail") l.BailUsed = v == "1";
                else if (k == "stage" && int.TryParse(v, out n)) l.CaseStage = (Stage)n;
                else if (k == "lday" && int.TryParse(v, out n)) l.LetterDueDay = n;
                else if (k == "vday" && int.TryParse(v, out n)) l.VerdictDueDay = n;
            }
            if (!string.IsNullOrEmpty(l.World) && !string.IsNullOrEmpty(curWorld) && l.World != curWorld)
                return new Ledger();
            return l;
        }

        private static void SaveLedger(Ledger l)
        {
            if (l == null || !PlayerStore.HasInstance || PlayerStore.Instance.itemDisplayNameCache == null) return;
            l.World = PlayerStore.Instance.runID ?? "";
            string encoded = "v=3;w=" + l.World
                + ";total=" + l.TotalSeized
                + ";wm=" + l.Watermark
                + ";fine=" + l.OutstandingFine
                + ";bail=" + (l.BailUsed ? "1" : "0")
                + ";stage=" + (int)l.CaseStage
                + ";lday=" + l.LetterDueDay
                + ";vday=" + l.VerdictDueDay;
            PlayerStore.Instance.itemDisplayNameCache[LedgerKey] = encoded;
        }

        // ================================================================ 检查旁听
        internal static void BeginInspection()
        {
            _inInspection = false;
            _luckSaved = false;
            _vanillaArrestPath = false;
            _visitedPirateDiscs.Clear();

            if (!PlayerStore.HasInstance) return;
            StoreClient bp = PlayerStore.Instance.currentClientInstance?.GetClientBlueprint();
            if (bp != null && bp.identifier == FakeInspectorId) return;
            _inInspection = true;
        }

        internal static void EndInspection()
        {
            _inInspection = false;
            _visitedPirateDiscs.Clear();
        }

        internal static void OnInspectItemVisited(GameItem item, bool avoidedByDisguise)
        {
            if (!_inInspection || avoidedByDisguise || item == null) return;
            if (!IsSeizablePirateDisc(item)) return;
            if (!_visitedPirateDiscs.Contains(item)) _visitedPirateDiscs.Add(item);
        }

        internal static void ObserveLuckRoll(bool saved) { if (_inInspection && saved) _luckSaved = true; }
        internal static void ObserveVanillaArrest() { if (_inInspection) _vanillaArrestPath = true; }
        internal static void NoteVanillaGameOver() { _vanillaTerminal = true; }

        private static bool IsSeizablePirateDisc(GameItem item)
        {
            if (!item.IsTag(ArcShowcase.TagGameGoods)) return false;
            if (ArcDiscs.TitleOf(item) == null || ArcDiscs.IsRealGenuine(item)) return false;
            if (GeneralHelper.IsItemLocked(item)
                || item.IsTag("ITEM_HIDDEN_TAG")
                || item.IsTag("ITEM_BEHIND_LOCK_TAG")
                || item.IsTag("LOCKED_TAG")
                || item.IsTag("STOLEN_TAG"))
                return false;
            return true;
        }

        internal static void OnDisposePostfix()
        {
            if (!_inInspection || _luckSaved || _visitedPirateDiscs.Count == 0) return;

            int discs = 0;
            int fullValue = 0;
            for (int i = 0; i < _visitedPirateDiscs.Count; i++)
            {
                GameItem item = _visitedPirateDiscs[i];
                if (item == null) continue;
                GameItemElement el = item as GameItemElement;
                if (el != null && el.IsDestroyed()) continue;

                int units = Math.Max(1, item.unitCount);
                discs += units;
                fullValue += units * Math.Max(0, (int)item.unitValue);
                // 不再当场销毁：盗版碟已按低级违禁品登记，原版安检对低危只点破、不没收。
            }
            _visitedPirateDiscs.Clear();
            if (discs <= 0) return;

            // 罚款按货值三成，并保证扣完至少剩一成现金（且不少于 50），不再一次清零。
            int fine = Math.Max(0, (int)(fullValue * FineRatio));
            if (fine > 0 && PlayerStore.HasInstance)
            {
                int cash = Math.Max(0, PlayerStore.Instance.playerCash);
                int keep = (int)(cash * CashKeepRatio);
                if (keep < CashKeepFloor) keep = CashKeepFloor;
                fine = Math.Min(fine, Math.Max(0, cash - keep));
            }

            int today = Today();
            Ledger ledger = LoadLedger();
            ledger.TotalSeized += discs;

            if (!_vanillaArrestPath && !_vanillaTerminal && fine > 0 && PlayerStore.HasInstance)
            {
                PlayerStore store = PlayerStore.Instance;
                if (store.CanPay(fine)) store.PayMoney(fine, true);
                else ledger.OutstandingFine += fine;
            }
            else if (fine > 0)
            {
                ledger.OutstandingFine += fine;
            }

            bool opened = false;
            if (ledger.CaseStage == Stage.None && ledger.TotalSeized >= ledger.Watermark + CaseThresholdDiscs)
            {
                ledger.Watermark = ledger.TotalSeized;
                ledger.CaseStage = Stage.LetterPending;
                ledger.LetterDueDay = today + 1;
                ledger.VerdictDueDay = -1;
                opened = true;
            }
            SaveLedger(ledger);

            if (StoreUIManager.Instance != null)
                StoreUIManager.Instance.Notify(opened ? SeizureNotice + " " + ReceiptBody : SeizureNotice);

            ArcLog.Info("piracy seized: discs=" + discs + " fine=" + fine + " total=" + ledger.TotalSeized
                        + " opened=" + opened);
        }

        // ================================================================ 日程排客与送达
        private static void OnDailyTick(StoreClientManager manager)
        {
            try
            {
                if (manager == null || _inInspection || _vanillaTerminal) return;
                int today = Today();
                if (today < 1) return;

                Ledger ledger = LoadLedger();
                if (ledger.CaseStage == Stage.LetterPending && today >= ledger.LetterDueDay)
                    QueueOnce(manager, IdLetterCourier, CreateLetterCourier);
                else if ((ledger.CaseStage == Stage.VerdictPending && today >= ledger.VerdictDueDay)
                         || ledger.CaseStage == Stage.DecisionPending)
                    QueueOnce(manager, IdJudge, CreateJudge);
            }
            catch (Exception e) { ArcLog.Error("piracy daily tick failed", e); }
        }

        private static void QueueOnce(StoreClientManager manager, string id, Func<StoreClient> factory)
        {
            if (manager.clientStack != null)
            {
                for (int i = 0; i < manager.clientStack.Count; i++)
                    if (manager.clientStack[i]?.identifier == id) return;
            }
            StoreClient c = factory();
            if (c != null) manager.AddNextClient(c);
        }

        internal static void OnClientArrived(StoreClient bp)
        {
            if (bp == null) return;
            if (bp.identifier == IdLetterCourier) MarkLetterDelivered();
            else if (bp.identifier == IdJudge) MarkVerdictDelivered();
        }

        private static void MarkLetterDelivered()
        {
            Ledger ledger = LoadLedger();
            if (ledger.CaseStage != Stage.LetterPending) return;
            ledger.CaseStage = Stage.VerdictPending;
            ledger.VerdictDueDay = Today() + 1;
            SaveLedger(ledger);
        }

        private static void MarkVerdictDelivered()
        {
            Ledger ledger = LoadLedger();
            if (ledger.CaseStage != Stage.VerdictPending) return;
            ledger.CaseStage = Stage.DecisionPending;
            SaveLedger(ledger);
        }

        private static bool CanOfferBail()
        {
            if (_vanillaTerminal || !PlayerStore.HasInstance) return false;
            Ledger ledger = LoadLedger();
            return !ledger.BailUsed && PlayerStore.Instance.CanPay(BailCost);
        }

        private static bool TryPayBail()
        {
            if (_vanillaTerminal || !PlayerStore.HasInstance) return false;
            Ledger ledger = LoadLedger();
            if (ledger.BailUsed || !PlayerStore.Instance.CanPay(BailCost)) return false;

            PlayerStore.Instance.PayMoney(BailCost, true);
            ledger.BailUsed = true;
            ledger.CaseStage = Stage.None;
            ledger.LetterDueDay = -1;
            ledger.VerdictDueDay = -1;
            SaveLedger(ledger);
            ArcLog.Info("piracy bail paid: " + BailCost);
            return true;
        }

        private static void ExecuteArrest()
        {
            if (_vanillaTerminal || _arrestExecuted || !PlayerStore.HasInstance) return;
            _arrestExecuted = true;
            Ledger ledger = LoadLedger();
            ledger.CaseStage = Stage.None;
            SaveLedger(ledger);
            PlayerStore.Instance.ExecuteGameOver("arrest");
        }

        private static void DismissClient()
        {
            if (PlayerStore.HasInstance) PlayerStore.Instance.DismissCurrentClient();
        }

        // ================================================================ 来客工厂
        private static StoreClient CreateBaseClient(string id, string name, bool security, bool dismissable)
        {
            StoreClient c = new StoreClient
            {
                identifier = id,
                displayName = name,
                clientFaction = security ? StoreClient.FACTION_SECURITY : StoreClient.FACTION_LOWER,
                clientIntent = StoreClient.ClientIntent.DIALOGUE,
                dismissable = dismissable,
                nonShootable = true,
                arrestable = false,
            };
            if (security) c.bubbleColor = "sec";
            return c;
        }

        internal static StoreClient CreateLetterCourier()
        {
            StoreClient c = CreateBaseClient(IdLetterCourier, LetterCourierName, false, true);
            c.spriteName = SpriteDict.GetRandomScavSpriteName();

            Dialogue root = c.mainDialogue.SetText(LetterCourierName, LetterTitle);
            root.SetStartAction(MarkLetterDelivered);
            Dialogue body = new Dialogue().SetText(LetterCourierName, LetterBody);
            body.SetEndAction(DismissClient);
            root.SetNextDialogue(body);

            c.CompleteClientCreation(true);
            return c;
        }

        internal static StoreClient CreateJudge()
        {
            StoreClient c = CreateBaseClient(IdJudge, JudgeName, true, false);
            c.spriteName = SpriteDict.GetRandomSecSpriteName();

            bool offerBail = CanOfferBail();
            Dialogue bailNode = new Dialogue().SetText(JudgeName, BailPaidLine);
            bailNode.SetEndAction(DismissClient);

            Dialogue refuseNode = new Dialogue().SetText(JudgeName, RefusalLine);
            refuseNode.SetEndAction(ExecuteArrest);

            string opening = offerBail ? VerdictOpen + " " + VerdictBailNote : VerdictOpen;
            Dialogue root = c.mainDialogue.SetText(JudgeName, opening);
            root.SetStartAction(MarkVerdictDelivered);

            if (offerBail)
            {
                root.AddChoice(DirectoryMaster.Item("yes"), OptionPayBail, "", bailNode, () =>
                {
                    if (TryPayBail())
                    {
                        bailNode.SetText(JudgeName, BailPaidLine);
                    }
                    else
                    {
                        bailNode.SetText(JudgeName, RefusalLine);
                        bailNode.endAction = ExecuteArrest;
                    }
                });
            }
            root.AddChoice(DirectoryMaster.Item("no"), OptionRefuse, "", refuseNode, null);

            c.CompleteClientCreation(true);
            return c;
        }
        internal static void Unregister()
        {
            if (_hooked)
            {
                ModHook.OnGameLoadedNormal -= ResetRuntime;
                ModHook.OnGenerateCustomerLate -= OnDailyTick;
                _hooked = false;
            }
            ResetRuntime();
            try
            {
                if (StoreClientListDict.storeClientDict != null)
                {
                    StoreClientListDict.storeClientDict.Remove(IdLetterCourier);
                    StoreClientListDict.storeClientDict.Remove(IdJudge);
                }
            }
            catch (Exception e) { ArcLog.Error("piracy unregister clients failed", e); }
        }

        // ================================================================ Harmony 补丁
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(ContrabandHelper), "StartInspection", new Type[] { typeof(int), typeof(bool) })]
    internal static class ArcPiracyInspectionPatch
    {
        private static void Prefix()
        {
            try { ArcPiracy.BeginInspection(); }
            catch (Exception e) { ArcLog.Error("piracy inspection prefix failed", e); }
        }

        private static void Finalizer()
        {
            try { ArcPiracy.EndInspection(); }
            catch (Exception e) { ArcLog.Error("piracy inspection finalizer failed", e); }
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(ContrabandHelper), "DisposeContraband", new Type[] { typeof(List<GameItem>) })]
    internal static class ArcPiracyDisposePatch
    {
        private static void Postfix()
        {
            try { ArcPiracy.OnDisposePostfix(); }
            catch (Exception e) { ArcLog.Error("piracy dispose postfix failed", e); }
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(HealthData), "RollLuck", new Type[0])]
    internal static class ArcPiracyLuckPatch
    {
        private static void Postfix(bool __result)
        {
            try { ArcPiracy.ObserveLuckRoll(__result); }
            catch (Exception e) { ArcLog.Error("piracy luck observe failed", e); }
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(PlayerStore), "GetNextClient", new Type[0])]
    internal static class ArcPiracyArrivalPatch
    {
        private static void Postfix(PlayerStore __instance)
        {
            try
            {
                StoreClient bp = __instance?.currentClientInstance?.GetClientBlueprint();
                if (bp != null) ArcPiracy.OnClientArrived(bp);
            }
            catch (Exception e) { ArcLog.Error("piracy arrival postfix failed", e); }
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(PlayerStore), "ExecuteGameOver", new Type[] { typeof(string) })]
    internal static class ArcPiracyGameOverPatch
    {
        private static void Prefix()
        {
            try { ArcPiracy.NoteVanillaGameOver(); }
            catch (Exception e) { ArcLog.Error("piracy ExecuteGameOver prefix failed", e); }
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(StoreClientDialogList), "SecurityDialogInspectionArrest", new Type[0])]
    internal static class ArcPiracyArrestPatch
    {
        private static void Prefix()
        {
            try { ArcPiracy.ObserveVanillaArrest(); }
            catch (Exception e) { ArcLog.Error("piracy SecurityDialogInspectionArrest prefix failed", e); }
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(StoreClientDialogList), "SecurityDialogInspectionGrace", new Type[0])]
    internal static class ArcPiracyGracePatch
    {
        private static void Prefix()
        {
            try { ArcPiracy.ObserveVanillaArrest(); }
            catch (Exception e) { ArcLog.Error("piracy SecurityDialogInspectionGrace prefix failed", e); }
        }
    }
}
