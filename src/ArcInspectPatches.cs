using System;
using HarmonyLib;

namespace DeepSpaceArcade
{
    // ==================================================================== patches
    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(InspectionUIManager), "OnInspectItem", new Type[] { typeof(GameItem) })]
    internal static class ArcInspectPatch_OnInspectItem
    {
        private static void Postfix(InspectionUIManager __instance, GameItem gameItem)
        {
            try { ArcLabeler.SyncDisplayName(gameItem); }
            catch (Exception e) { ArcLog.Warn("labeler sync name failed: " + e.Message); }
            try { ArcAppraisalPane.Ensure(__instance); }
            catch (Exception e) { ArcLog.Warn("appraisal pane ensure failed: " + e.Message); }
            try { ArcInspect.Show(gameItem); }
            catch (Exception e) { ArcLog.Error("OnInspectItem postfix failed", e); }
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(InspectionUIManager), "CloseUI", new Type[0])]
    internal static class ArcInspectPatch_CloseUI
    {
        private static void Postfix()
        {
            try { ArcInspect.Hide(); } catch (Exception e) { ArcLog.Error("CloseUI postfix failed", e); }
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(InspectionUIManager), "ResetUI", new Type[0])]
    internal static class ArcInspectPatch_ResetUI
    {
        private static void Prefix()
        {
            try { ArcInspect.Hide(); }
            catch (Exception e) { ArcLog.Error("ResetUI prefix failed", e); }
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(InspectionUIManager), "OnConfront", new Type[0])]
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
                try
                {
                    if (d != null && DialogUIManager.Instance != null)
                        DialogUIManager.Instance.StartDialogue(d);
                }
                catch (Exception de) { ArcLog.Warn("StartDialogue failed: " + de.Message); }
                finally
                {
                    // 对齐原版 InspectionUIManager.OnConfront：提交对质后必须立即关闭检视窗，
                    // 防止界面遮挡及失败分支下连点反复扣声望。
                    ui.CloseUI();
                }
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
