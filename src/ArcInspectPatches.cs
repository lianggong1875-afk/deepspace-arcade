using System;
using HarmonyLib;

namespace DeepSpaceArcade
{
    // ==================================================================== patches
    [HarmonyPatch(typeof(InspectionUIManager), "OnInspectItem")]
    internal static class ArcInspectPatch_OnInspectItem
    {
        private static void Postfix(InspectionUIManager __instance, GameItem gameItem)
        {
            try { ArcAppraisalPane.Ensure(__instance); }
            catch (Exception e) { ArcLog.Warn("appraisal pane ensure failed: " + e.Message); }
            try { ArcInspect.Show(gameItem); }
            catch (Exception e) { ArcLog.Error("OnInspectItem postfix failed", e); }
        }
    }

    [HarmonyPatch(typeof(InspectionUIManager), "CloseUI")]
    internal static class ArcInspectPatch_CloseUI
    {
        private static void Postfix()
        {
            try { ArcInspect.Hide(); } catch (Exception e) { ArcLog.Error("CloseUI postfix failed", e); }
        }
    }

    [HarmonyPatch(typeof(InspectionUIManager), "ResetUI")]
    internal static class ArcInspectPatch_ResetUI
    {
        private static void Prefix()
        {
            try { ArcInspect.Hide(); }
            catch (Exception e) { ArcLog.Error("ResetUI prefix failed", e); }
        }
    }

    /// <summary>
    /// 对质按钮的入口。**只**在 Prefix 里分流，从不改原生交互本身。
    ///
    /// 原生 `InspectionUIManager.OnConfront`（共享 reference/Assembly-CSharp 第 323–328 行）在
    /// **方法体内**第一句就拒绝「一处都没勾」：
    ///   <c>if (IsConfrontLocked() || PlayerStore.Instance.currentClientInstance == null
    ///        || currentInspectingItem == null || !IsAtLeastOneIssueSelected()) return;</c>
    /// 但 Harmony 的 Prefix 在这句之前执行，所以零勾选时的点击（如果按钮本身可点）会先到我们这里。
    ///
    /// 由此推出两条边界，本批**刻意不改**原生交互：
    ///   1. 自检允许「一处都没勾」提交（真无缺陷时这是玩家的明确结论），前提是 Prefix 真的收到了这次点击；
    ///   2. 零勾选时确认按钮究竟可不可点，取决于实装 prefab 上 Button.interactable / Toggle 绑定，
    ///      **离线无法断言，仍须真机 Unity 确认**。这里不猜、不为了绕开它去改原版按钮或
    ///      IsAtLeastOneIssueSelected，也不拿一个等价的隐蔽调用替掉任何检测。
    /// </summary>
    [HarmonyPatch(typeof(InspectionUIManager), "OnConfront")]
    internal static class ArcInspectPatch_OnConfront
    {
        private static bool Prefix()
        {
            try
            {
                InspectionUIManager ui = InspectionUIManager.Instance;
                if (ui == null) return true;

                // 以宿主正在检视的实例为准，不再相信一个可能已经过期的静态 Current
                GameItem item = ui.currentInspectingItem ?? ArcInspect.Current;
                if (item == null) return true;
                if (!ArcDiscs.IsDisc(item) && !ArcHardware.IsHardware(item)) return true;

                // 交易已经锁定时原版自己会直接 return，交给它最稳
                if (InspectionUIManager.IsConfrontLocked()) return true;

                // 自己店里的货：在卖家流程**之前**分流到自检，且永不回落到卖家分支。
                // （原版这里会直接把面板关掉，等于店主自己没法验自己的货。）
                // 所有权三态：读到 true → 自检；读到 false → 卖家分支（原版语义）；
                // **读不到 → 两条路都不进**（"未知"不是"可以写"，也不推定拥有）。
                bool? owned = ArcInspect.OwnershipOf(item);
                if (!owned.HasValue)
                {
                    ArcLog.Warn("confront skipped: 所有权读不到，既不进自检也不进卖家结算，不写任何东西 " + item.identifier);
                    ui.CloseUI();
                    return false;
                }
                if (owned.Value)
                {
                    return ArcInspect.SelfCheckFromUI(ui, item);
                }

                // 没有顾客在场就没有"对质"的对象。这一步必须在提交之前，
                // 否则玩家独自一人也能把物品永久标成"已揭穿"，等于免费鉴定。
                PlayerStore store = ArcHost.Store;
                bool hasClient = store != null && store.currentClientInstance != null;
                if (!hasClient)
                {
                    ArcLog.Info("confront skipped: no client present");
                    ui.CloseUI();
                    return false;
                }

                // 空白盘没有真伪可言
                if (ArcInspect.IsEvidenceFree(item))
                {
                    ArcLog.Info("confront skipped: blank disc has no authenticity layer");
                    ui.CloseUI();
                    return false;
                }

                // 认不出的硬件型号（缺题面/缺资源）：保留原数据，明确不能对质
                if (ArcHardware.IsHardware(item) && !ArcInspect.HasHardwareSheet(item))
                {
                    ArcLog.Warn("confront skipped: 这件硬件没有可用题面 " + item.identifier);
                    ui.CloseUI();
                    return false;
                }

                // 走到这里的一定是「别人的货」：所有权在上面已经分流给自检，
                // 卖家对质这条原版路径保持原样（不在这里再判一次所有权）。
                // 已经揭穿过一次的，不再重进流程
                if (item.IsTag("ALREADY_CONFRONTED_TAG"))
                {
                    ArcLog.Info("confront skipped: already confronted");
                    ui.CloseUI();
                    return false;
                }

                // 会话必须绑在这件实例上；万一没绑上，就按这件实例重铺一遍疑点栏
                if (!ArcInspect.SessionBoundTo(ui, item))
                {
                    ArcLog.Warn("confront: 会话与当前实例不一致，重新绑定 " + item.identifier);
                    ArcInspect.Show(item);
                }

                // 一处疑点都没勾 = 没有指控。原版这时也会直接 return；
                // 若不拦，就会被当成"冤枉好人"扣阵营声望，等于白白挨罚。
                bool[] picked = ArcInspect.PickedFromUI(ui);
                bool anyPicked = false;
                for (int i = 0; i < picked.Length; i++)
                    if (picked[i]) { anyPicked = true; break; }
                if (!anyPicked)
                {
                    ArcLog.Info("confront skipped: no issue selected");
                    ui.CloseUI();
                    return false;
                }

                ArcInspect.ConfrontResult r = ArcInspect.SubmitConfront(item, picked);

                Dialogue d = ArcInspect.BuildConfrontDialogue(item, r.Match);
                if (d != null)
                {
                    try { DialogUIManager.Instance.StartDialogue(d); }
                    catch (Exception de) { ArcLog.Warn("StartDialogue failed: " + de.Message); ui.CloseUI(); }
                }
                else ui.CloseUI();
                return false;
            }
            catch (Exception e)
            {
                ArcLog.Error("OnConfront prefix failed", e);
                return true;
            }
        }
    }
}
