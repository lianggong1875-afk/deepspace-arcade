using System;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 第四批的原创文案 —— **只**取 PROGRESS「第四批：盗版查获、累计罚没与保释」里的原文，
    /// 一个字都不改，也不在这里新写台词。
    ///
    /// 三条文案纪律：
    ///   · 罚没通知只在**实际查获**之后出现，不替原版罚款/统计/声望报数；
    ///   · 律师函与裁决只揭露"查扣记录"这件事，不透露任何一件货的真伪判据，
    ///     也不声称未收到的钱已经到账（金额与是否到账由案卷和原生界面显示）；
    ///   · 不用"品质""等级""+XX%"这类游戏化写法，保持空间站二手生意的冷峻口吻。
    /// </summary>
    internal static class ArcPiracyTexts
    {
        // ---------------------------------------------------------------- 单据号（只用于日志与案卷）
        internal const string LedgerKeyTag = "__arcade_piracy__";

        // ---------------------------------------------------------------- 罚没通知／收据正文
        internal const string SeizureNotice = "这些盘不在发行登记里。查扣的货和应缴款都在单子上。";
        internal const string ReceiptBody = "本次查扣的光盘已移交保管。缴款状态以本单登记为准。";

        // ---------------------------------------------------------------- 律师函
        internal const string LetterTitle = "关于未获授权发行的正式通知";
        internal const string LetterBody =
            "本所代表相关发行商发函。治安部门已移交该店的多次查扣记录。本所已要求将相关记录一并提交裁决。"
            + "请保留各次查扣凭单；本函不受理缴款。";

        /// <summary>送函的独立来客称谓（PROGRESS 交给"律师函"这一档）。</summary>
        internal const string LetterCourierName = "发行商代理律师";

        // ---------------------------------------------------------------- 裁决
        internal const string VerdictOpen = "发行商的材料和你店里的查扣记录都在案。我来送达裁决。";
        /// <summary>只有确实画得出可付款选项时才说这一句（不画就不承诺可办）。</summary>
        internal const string VerdictBailNote = "你可以在这里办保释。款项到账，我才能放你回店。";
        internal const string OptionPayBail = "缴纳保释金";
        internal const string OptionRefuse = "不缴纳";

        /// <summary>裁决警员的独立称谓（PROGRESS 交给"裁决警员"这一档）。</summary>
        internal const string JudgeName = "治安裁决官";

        // ---------------------------------------------------------------- 结果
        internal const string BailPaidLine = "款项已入账。你可以回店，查扣记录仍然保留。";
        internal const string RefusalLine = "这次不能办理保释。我现在执行裁决。";
    }
}
