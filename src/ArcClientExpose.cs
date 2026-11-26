using System;
using HarmonyLib;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 客户当场识破假货时的那句话。
    ///
    /// 原版这条路是通的：<see cref="StoreClient.ClientExposeFeature"/> 遍历物品特征，命中后
    /// `StartDialogue(feature.GetClientExposeDialog())` → 掉声誉 -4 → `ExposeFeature()` 翻真相
    /// （价格随之从"正版全价"掉到仿冒/翻新价）。判据是
    /// `ItemFeature.WillClientExposeFeature()`：`realCondition.modValue &lt; fakeCondition.modValue`，
    /// 我们的盗版盘（真实 -60 / 伪装 0）和翻新硬件天然满足。
    ///
    /// 台词走的是 `ItemFeature.CreateCustomerConfrontDialog()` 里按 category 分的那些分支；
    /// 未识别的 category 原版会落到兜底句 `dialog_expose_label_generic`（「这标签是骗人的。我按实际的算。」）。
    /// 我们没有另造一套，只是在**同一处分支表**里给自家两类各补一条，
    /// 句子照原版 `ins_cig_not_genuine`（「这些是假烟！」）改字，不自由发挥。
    ///
    /// 判据、暴露、声誉、价格一律不动，还是原版那套。
    /// </summary>
    internal static class ArcClientExpose
    {
        /// <summary>盗版盘被当场识破（照「这些是假烟！」改）。</summary>
        internal const string DiscCaught = "这盘是假货！";

        /// <summary>翻新件被当场识破（照「这些是假烟！」改）。</summary>
        internal const string HardwareCaught = "这是翻新件！";

        /// <summary>按 category + 真实条件挑一句；不是我们的两类就返回 null（交回原版兜底）。</summary>
        internal static string LineFor(string category, string realIdentifier)
        {
            if (string.IsNullOrEmpty(category) || string.IsNullOrEmpty(realIdentifier)) return null;
            if (string.Equals(category, ArcDiscs.CategoryLicense, StringComparison.Ordinal)
                && string.Equals(realIdentifier, ArcDiscs.CondCounterfeit, StringComparison.Ordinal))
                return DiscCaught;
            if (string.Equals(category, ArcHardware.CategoryCondition, StringComparison.Ordinal)
                && string.Equals(realIdentifier, ArcHardware.CondRefurb, StringComparison.Ordinal))
                return HardwareCaught;
            return null;
        }
    }

    /// <summary>
    /// 在 `ItemFeature.CreateCustomerConfrontDialog()` 的返回处补两条分支。
    /// 原版永远返回非 null（有兜底），所以这里只替换“我们的两类”，别的一个字不改。
    /// </summary>
    [HarmonyPatch(typeof(ItemFeature), "CreateCustomerConfrontDialog")]
    internal static class ArcClientExposeDialogPatch
    {
        private static void Postfix(ItemFeature __instance, ref Dialogue __result)
        {
            try
            {
                if (__instance == null) return;
                string category = null;
                string real = null;
                try { category = __instance.category; } catch { }
                try { real = __instance.realCondition == null ? null : __instance.realCondition.identifier; } catch { }

                string line = ArcClientExpose.LineFor(category, real);
                if (line == null) return;                 // 不是我们的两类：原版怎么给就怎么给

                Dialogue dialogue = new Dialogue();
                dialogue.SetText("CLIENT", line);
                __result = dialogue;
                ArcLog.Info("client exposed a fake: " + category + "/" + real);
            }
            catch (Exception e)
            {
                ArcLog.Error("client expose dialog patch failed", e);
            }
        }
    }
}
