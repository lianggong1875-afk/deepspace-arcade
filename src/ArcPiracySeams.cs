using System;
using System.Collections.Generic;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 第四批（012 修订）的全部 Harmony 接缝。每一处都是**旁听**或**只在本模组自己的对象上动手**：
    ///
    /// | # | 接缝 | 做什么 | 不改什么 |
    /// | --- | --- | --- | --- |
    /// | 1 | <c>ContrabandHelper.StartInspection(int, bool)</c> 前缀/后置/终结器 | 按**进入票据**开/关这一次真实检查（嵌套与异常都按票据配对） | 不改名单、等级、对话、罚款、统计、声望、清单，不拦原版任何一步 |
    /// | 2 | <c>ContrabandHelper.DisposeContraband(List&lt;GameItem&gt;)</c> 前缀/后置 | 只在票据有效时读那份**原版最终名单**；后置才是本模组唯一的实扣与记账边界 | 不往名单里加/删/排序任何一项（连原版 LOW 项也原样留着）、不调它、不代替原版处置 |
    /// | 3 | <c>HealthData.RollLuck()</c> 后置 | 只旁听这一次检查的幸运放过 | 不掷骰、不改结果、不改那句原生提示 |
    /// | 4 | <c>PlayerStore.GetNextClient()</c> 后置 | 律师函/裁决真的到了柜台才记"实际送达"，并把这次裁决会话绑在**当前来客实例**上 | 不动原版客户栈与对话 |
    /// | 5 | <c>PlayerStore.ExecuteGameOver(string)</c> 前缀 | 记下"原版已经进终局"，此后电玩结算让路 | 不拦、不改参数、不提前/延后 |
    /// | 6 | <c>StoreClientDialogList.SecurityDialogInspectionFine(int)</c> 前缀 | 旁听原版这一次 HIGH 罚款**要收多少、当时钱够不够** | 不动对白、不代付、不改金额 |
    /// | 7 | <c>StoreClientDialogList.SecurityDialogInspectionArrest()</c> 前缀 | 旁听原版走了逮捕那一支（重罪），电玩附加罚款永不自动收 | 不动逮捕结局 |
    /// | 8 | <c>StoreClientDialogList.SecurityDialogInspectionGrace()</c> 前缀 | 旁听原版走了赦免那一支（重罪），同上 | 不动 SEC_GRACE、不消耗、不代付 |
    /// | 9 | <c>PlayerStore.PayMoney(int, bool)</c> 前缀/终结器 | 只在"等原版 HIGH 实付"时核**真实现金差值**（先扣后抛错也算得到） | 不改金额、不拦、不补扣、不碰音效 |
    ///
    /// 刻意**没有**碰的入口：<c>PlayerStore.StartInspection()</c>（旧店铺接口）、
    /// <c>SecData</c> 与 <c>SEC_GRACE</c>、通缉链、以及 <c>IsTag</c>/<c>GetGameItemType</c> 这类全局可读判定。
    /// 伪装盒的那次掷骰仍在既有的 <c>InspectItem</c> 接缝（ArcStorage）里，本文件只在那里旁听结果。
    /// 每个补丁体都自吞异常：一处接缝出错不会把宿主的 <c>PatchAll</c> 或整局拖垮。
    /// </summary>
    internal static class ArcPiracySeams
    {
        // ================================================================ 接缝 1：这一次真实检查（进入票据）
        [HarmonyLib.HarmonyPatch(typeof(ContrabandHelper), "StartInspection", new Type[] { typeof(int), typeof(bool) })]
        internal static class ArcPiracyInspectionPatch
        {
            /// <summary>开票据，并把票据号交给后置/终结器（同一个补丁类，Harmony 的 __state 键一致）。</summary>
            private static void Prefix(int personality, bool fromShowcase, out int __state)
            {
                __state = 0;
                try { __state = ArcPiracyBridge.BeginInspection(personality, fromShowcase); }
                catch (Exception e) { ArcLog.Error("piracy inspection prefix failed", e); }
            }

            private static void Postfix(int __state)
            {
                try { ArcPiracyBridge.EndInspection(__state); }
                catch (Exception e) { ArcLog.Error("piracy inspection postfix failed", e); }
            }

            /// <summary>
            /// 原版抛异常时 Postfix 不会执行 —— 这个 Finalizer 保证票据一定被关掉
            /// （异常路径只关票据、不结算）。异常本身照原样抛回去，不吞、不改。
            /// </summary>
            private static void Finalizer(Exception __exception, int __state)
            {
                try
                {
                    if (__exception == null) ArcPiracyBridge.EndInspection(__state);
                    else ArcPiracyBridge.AbortInspection(__state, __exception);
                }
                catch (Exception e) { ArcLog.Error("piracy inspection finalizer failed", e); }
            }
        }

        // ================================================================ 接缝 2：原版最终处置名单（唯一收证边界）
        [HarmonyLib.HarmonyPatch(typeof(ContrabandHelper), "DisposeContraband",
            new Type[] { typeof(List<GameItem>) })]
        internal static class ArcPiracyDisposePatch
        {
            /// <summary>
            /// 处置前：只读那份名单，记下原版自己要销毁的那些引用（它自己的 <c>GetSeizedItems</c> 口径）。
            /// 名单一个字都不动。货舱（ShipManager）也走这个函数，但那时没有票据 → 一件都不算。
            /// </summary>
            private static void Prefix(List<GameItem> allItems)
            {
                try { ArcPiracyBridge.OnDisposePrefix(allItems); }
                catch (Exception e) { ArcLog.Error("piracy dispose prefix failed", e); }
            }

            /// <summary>处置后：本模组唯一的实扣 + 记账 + 附加罚款受理点。</summary>
            private static void Postfix(List<GameItem> allItems)
            {
                try { ArcPiracyBridge.OnDisposePostfix(allItems); }
                catch (Exception e) { ArcLog.Error("piracy dispose postfix failed", e); }
            }
        }

        // ================================================================ 接缝 3：幸运放过（只旁听）
        [HarmonyLib.HarmonyPatch(typeof(HealthData), "RollLuck", new Type[0])]
        internal static class ArcPiracyLuckPatch
        {
            private static void Postfix(bool __result)
            {
                try { ArcPiracyBridge.ObserveLuckRoll(__result); }
                catch (Exception e) { ArcLog.Error("piracy luck observe failed", e); }
            }
        }

        // ================================================================ 接缝 4：真的到了柜台
        [HarmonyLib.HarmonyPatch(typeof(PlayerStore), "GetNextClient", new Type[0])]
        internal static class ArcPiracyArrivalPatch
        {
            private static void Postfix(PlayerStore __instance)
            {
                try
                {
                    if (__instance == null || __instance.currentClientInstance == null) return;
                    StoreClient bp = __instance.currentClientInstance.GetClientBlueprint();
                    if (bp == null) return;
                    ArcPiracy.OnClientArrived(bp);
                }
                catch (Exception e) { ArcLog.Error("piracy arrival postfix failed", e); }
            }
        }

        // ================================================================ 接缝 5：原版终局优先
        [HarmonyLib.HarmonyPatch(typeof(PlayerStore), "ExecuteGameOver", new Type[] { typeof(string) })]
        internal static class ArcPiracyGameOverPatch
        {
            private static void Prefix()
            {
                try { ArcPiracy.NoteVanillaGameOver(); }
                catch (Exception e) { ArcLog.Error("piracy game over note failed", e); }
            }
        }

        // ================================================================ 接缝 6：原版 HIGH 罚款对白（旁听金额与够不够）
        [HarmonyLib.HarmonyPatch(typeof(StoreClientDialogList), "SecurityDialogInspectionFine",
            new Type[] { typeof(int) })]
        internal static class ArcPiracyInspectionFinePatch
        {
            private static void Prefix(int fine)
            {
                try { ArcPiracyBridge.OnVanillaFineDialog(fine); }
                catch (Exception e) { ArcLog.Error("piracy fine dialog observe failed", e); }
            }
        }

        // ================================================================ 接缝 7：原版逮捕那一支（旁听）
        [HarmonyLib.HarmonyPatch(typeof(StoreClientDialogList), "SecurityDialogInspectionArrest", new Type[0])]
        internal static class ArcPiracyInspectionArrestPatch
        {
            private static void Prefix()
            {
                try { ArcPiracyBridge.OnVanillaArrestPath(); }
                catch (Exception e) { ArcLog.Error("piracy arrest path observe failed", e); }
            }
        }

        // ================================================================ 接缝 8：原版赦免那一支（旁听）
        [HarmonyLib.HarmonyPatch(typeof(StoreClientDialogList), "SecurityDialogInspectionGrace", new Type[0])]
        internal static class ArcPiracyInspectionGracePatch
        {
            private static void Prefix()
            {
                try { ArcPiracyBridge.OnVanillaArrestPath(); }
                catch (Exception e) { ArcLog.Error("piracy grace path observe failed", e); }
            }
        }

        // ================================================================ 接缝 9：原版付款回调的**真实**核账
        [HarmonyLib.HarmonyPatch(typeof(PlayerStore), "PayMoney", new Type[] { typeof(int), typeof(bool) })]
        internal static class ArcPiracyPaymentPatch
        {
            private static int _before;
            private static bool _armed;

            /// <summary>只在"等原版 HIGH 实付"时才记一次扣款前现金，别的时候一点都不参与。</summary>
            private static void Prefix(PlayerStore __instance, int amount)
            {
                _armed = false;
                try
                {
                    if (__instance == null) return;
                    if (ArcPiracy.SelfPaying) return;                 // 本模组自己发的款，不算原版实付
                    if (!ArcPiracy.AwaitingVanillaFine) return;
                    _before = __instance.playerCash;
                    _armed = true;
                }
                catch { _armed = false; }
            }

            /// <summary>
            /// <c>PayMoney</c> 先把钱扣掉、再放音效（音效那句可能抛错），所以这里用**终结器**读真实差值：
            /// 正常返回、抛错、甚至别的补丁提前退出都能算到。金额/参数一个字都不改。
            /// </summary>
            private static void Finalizer(PlayerStore __instance, int amount, Exception __exception)
            {
                if (!_armed) return;
                _armed = false;
                int before = _before;
                _before = 0;
                try
                {
                    if (__instance == null) return;
                    int after = __instance.playerCash;
                    ArcPiracy.OnPaymentObserved(__instance, amount, before - after);
                }
                catch (Exception e) { ArcLog.Error("piracy payment finalizer failed", e); }
            }
        }
    }
}
