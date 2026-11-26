using System;
using HarmonyLib;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 006 · 落位探针的 Harmony 接线（本批允许新增的两个文件之二）。
    ///
    /// 只挂一个方法：<c>SlotMarker.TryAcceptOnce(int)</c> —— 原版**真正把物品放进格子**的那一步
    /// （直接落位走 `inventory.UncheckedAccept(item)`，叠堆走 `StackItemUnchecked(item, targetItem, amount)`）。
    ///
    /// 三件事：
    ///   ① Prefix 在 armed 时才拍照（来源对象 / 叠堆目标 / 目标容器 / 双方份数），否则立刻返回 null；
    ///   ② Postfix 记正常返回码并采集 after 快照；
    ///   ③ Finalizer 在**抛出**时也采集 after 快照，然后把异常原样抛回去 ——
    ///      于是 `Validate` / 后续回调 / UI 抛异常之后，只要东西真的进了容器，回执仍然认得出来。
    ///
    /// 这一层**不改变**原版任何行为：不改路由、不改返回值、不改参数、吞不动异常。
    /// 它只读自己这一帧的对象引用，因此"全店同 ID 净增长"这类无关增量永远不会被当成本次落位。
    /// </summary>
    [HarmonyPatch(typeof(SlotMarker), "TryAcceptOnce", new Type[] { typeof(int) })]
    internal static class ArcDeliverySlotProbePatch
    {
        /// <summary>
        /// 只注入 <c>ref SlotObservation __state</c> 的 void Prefix：
        /// 0Harmony 的 `AffectsOriginal` 对"只注入 State"的 prefix 返回 false，
        /// 所以它不会包住原方法，别的补丁跳过原方法时这里照跑（我们要的就是"每次进来都拍照"）。
        /// </summary>
        private static void Prefix(SlotMarker __instance, ref SlotObservation __state)
        {
            __state = null;
            try { __state = ArcDeliveryProbe.ObserveBefore(__instance); }
            catch (Exception e) { ArcLog.Warn("delivery probe prefix failed: " + e.Message); }
        }

        private static void Postfix(SlotMarker __instance, int __result, SlotObservation __state)
        {
            if (__state == null) return;      // 未武装 / 不是我们那件：零工作
            try { ArcDeliveryProbe.ObserveAfter(__state, __instance, __result, null); }
            catch (Exception e) { ArcLog.Warn("delivery probe postfix failed: " + e.Message); }
        }

        /// <summary>
        /// 异常路径也要取证（`UncheckedAccept` 已经 `items.Add` + `AddParent` 之后，
        /// 后面的 UI 回调照样可能抛）。**必须 `return __exception`**：
        /// Finalizer 返回 null 等于把异常吞掉，那会掩盖原版/别的模组的真实错误。
        /// </summary>
        private static Exception Finalizer(SlotMarker __instance, SlotObservation __state, Exception __exception)
        {
            if (__state != null && __exception != null)
            {
                try { ArcDeliveryProbe.ObserveAfter(__state, __instance, 0, __exception); }
                catch (Exception e) { ArcLog.Warn("delivery probe finalizer failed: " + e.Message); }
            }
            return __exception;
        }
    }

    /// <summary>
    /// 探针安装自检：只读地核对补丁确实挂在那个唯一重载上。
    /// 由 <see cref="ArcDelivery"/> 在第一次交付时调用一次（失败只记日志，不影响交付）。
    /// </summary>
    internal static class ArcDeliveryProbeAudit
    {
        private static bool _done;

        internal static void Once()
        {
            if (_done) return;
            _done = true;
            try
            {
                System.Reflection.MethodInfo target = AccessTools.Method(
                    typeof(SlotMarker), "TryAcceptOnce", new Type[] { typeof(int) });
                bool ok = target != null && target.ReturnType == typeof(int)
                          && target.GetParameters().Length == 1
                          && target.GetParameters()[0].ParameterType == typeof(int);
                if (ok) ArcLog.Info("delivery probe armed: SlotMarker.TryAcceptOnce(int) -> int");
                else ArcLog.Error("delivery probe target missing: SlotMarker.TryAcceptOnce(int) not found");
            }
            catch (Exception e) { ArcLog.Warn("delivery probe audit failed: " + e.Message); }
        }
    }
}
