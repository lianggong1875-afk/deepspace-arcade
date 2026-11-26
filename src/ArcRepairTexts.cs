namespace DeepSpaceArcade
{
    /// <summary>
    /// 第三批「概率维修」的文案。
    ///
    /// 全部逐字取自台账（PROGRESS.md「第三批」里的四条原创草稿）与开发默认 ③ 的
    /// 专用耗材名，**不**另写、不改写、不替换银狼定稿的 49 句。
    ///
    /// 描述与风味没有台账定稿，这里留空 —— 物品名与两行成交/拒绝台词先按台账接入，
    /// 其余文案等主模型定稿后再补，执行侧不自己造词。
    /// </summary>
    internal static class ArcRepairTexts
    {
        /// <summary>专用维修耗材名（台账：专用「维修零件」，基价 25）。</summary>
        internal const string PartName = "维修零件";

        /// <summary>拖到目标上的提示（台账「拖用提示」）。</summary>
        internal const string DragHint = "松手尝试维修";

        /// <summary>目标上没有可用故障记录时：一律不扣料（台账「不可用」）。</summary>
        internal const string RefusedNoUsableFault = "没有可用的故障记录，未使用材料。";

        /// <summary>有效但没修好：故障还在，只有这一件的下一次机会变高（台账「有效失败」）。</summary>
        internal const string AttemptFailed = "故障还在。刚才的排查能帮上下次维修。";

        /// <summary>有效且修好：恢复故障前状态，清掉这一代的重试加成（台账「有效成功」）。</summary>
        internal const string AttemptSucceeded = "故障已排除，货品恢复到出故障前的状态。";
    }
}
