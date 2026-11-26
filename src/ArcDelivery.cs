using System;
using System.Collections.Generic;
using System.Text;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 006 · 银狼实交回执 + 刻录实际配方（本批允许新增的两个文件之一）。
    ///
    /// 这个文件装两块东西，因为本批只放行两个新文件：
    ///
    ///   ① **交付回执**：7699 订货的「逐件确认落位 → 落回执 → 才继续下一件」状态机，
    ///      以及支撑它的窄作用域落位探针（<see cref="ArcDeliveryProbe"/>，
    ///      真正的 Harmony 接线在 ArcDeliveryPatch.cs）。
    ///   ② **刻录配方校验**：把「装得进」和「真能按本模组注册的配方刻」分开，
    ///      核插槽里的确是八枚精确芯片之一、标签/工作量/成品 ID/份数/唯一附料/机器要求
    ///      逐项与注册值一致 —— 空、外来、被篡改一律停，而不是只看 `CanStart` 或芯片 ID。
    ///
    /// 文件内部分成"纯策略区"与"宿主适配区"：
    ///   · 纯策略区只依赖 BCL（string / int / List），回归夹具用
    ///     `csc -define:ARCADE_PURE_POLICY` 编同一个文件就能离线把状态机与配方判定跑满；
    ///   · 宿主适配区（`#if !ARCADE_PURE_POLICY`）读真实 GameItem 标签、调原版落位路径、
    ///     用真实宿主 IL/量探针取证。
    ///
    /// 铁律：本文件**不**改原版落位路由，也**不**改原版产出工厂 —— 它只观察、只记账、只设闸门。
    /// </summary>
    internal static class ArcDeliveryText
    {
        /// <summary>
        /// 缺件时只写日志（从 OnArrival / endAction 里插话会把开场白顶掉）。
        /// 沿用 002 已写的同一句，不另造一套文案。
        /// </summary>
        internal const string ShortDelivery = ArcMarketTexts.DeliveryShort;
    }

    // ====================================================================================================
    // 一、纯策略：交付记账状态机
    // ====================================================================================================

    /// <summary>一次交付尝试在状态机里的落点。</summary>
    internal enum PackStep
    {
        /// <summary>没有待单（正常路径：不该出现"到货但没有单"）。</summary>
        NoOrder = 0,
        /// <summary>待单本身是坏的（没有包裹类型 / 没有稳定编号）：什么都不铸，保留原样。</summary>
        StopBadOrder = 1,
        /// <summary>今天这一整包配不齐（缺镜像 / 缺件 / 资格被挡）：保留待单，不铸。</summary>
        StopUnavailable = 2,
        /// <summary>旧单没有快照，而且已经补过一次仍缺：当坏单处理，不假作新单。</summary>
        StopManifestMissing = 3,
        /// <summary>旧单没有快照，允许**补一次**（补的过程要确认写入）。</summary>
        HealManifest = 4,
        /// <summary>有「已落位、回执没写成功」的那一件：先补写回执，再继续。</summary>
        ReconcileLock = 5,
        /// <summary>从 done 开始继续铸下一件。</summary>
        NextUnit = 6,
        /// <summary>全部件都已确认落位：结算清单。</summary>
        Complete = 7,
    }

    /// <summary>一次 `EmporiumTryAdd` 之后的落位判定。</summary>
    internal enum DeliveryVerdict
    {
        /// <summary>可证：我们这件新铸的货进了可归属的店内容器（直接落位或叠到既有堆上）。</summary>
        Placed = 0,
        /// <summary>货确实进了某个容器，但那个容器不归我们认识的店面容器树 —— 不当作已确认。</summary>
        PlacedUnknownDestination = 1,
        /// <summary>没落位（槽位不存在 / 全部尝试都返回 0）：货还在手上，可以下次再试。</summary>
        NotPlaced = 2,
        /// <summary>原版"整间店都满了"的路径把它销毁了。</summary>
        Destroyed = 3,
        /// <summary>调用抛了异常，而探针没拿到任何可证落位的证据（异常 ≠ 没落位，所以保守锁住）。</summary>
        ThrewWithoutEvidence = 4,
    }

    /// <summary>
    /// 待单在存档里的样子（纯数据）。宿主侧负责从 <see cref="ArcState"/> 填它。
    /// </summary>
    internal sealed class PackOrderSnapshot
    {
        internal bool HasPendingFlag;
        internal int PackValue;                 // 0 = None / 未知
        internal int OrderId;                   // 0 = 没有稳定编号（坏单）
        internal List<string> Manifest;
        internal bool ManifestPresent;
        internal int ManifestCount;
        internal int Done;
        internal bool LockPresent;
        internal int LockOrderId;
        internal int LockIndex;
        internal string LockItemId;
        /// <summary>锁的证据等级（<c>placed</c> / <c>unknown</c>）；旧锁读出即 unknown。</summary>
        internal string LockEvidence;
        internal bool HealAttempted;            // 这一单已经补过快照
        internal bool ManifestValid;            // 每一件今天还成立
        internal bool CandidatesAvailable;      // 今天整包还能配齐
        internal string CandidateReason;
    }

    /// <summary>
    /// 交付记账的**纯**判定：不碰宿主，只回答"这一步该做什么"。
    /// 每次进入交付都会先问它一次，避免把"补写回执 / 继续铸件 / 结算清单"混成一团。
    /// </summary>
    internal static class ArcDeliveryLedger
    {
        internal const char LockSeparator = ':';

        /// <summary>把 done 夹进 [0, count]：回执只会落在货单范围里。</summary>
        internal static int ClampDone(int done, int count)
        {
            if (count < 0) count = 0;
            if (done < 0) return 0;
            if (done > count) return count;
            return done;
        }

        /// <summary>
        /// 回执只增不减：**确证已交的前缀绝不重发**。
        /// 任何一次"把 done 写小"的企图都会被这里抬回当前值。
        /// </summary>
        internal static int PrefixAdvance(int done, int index)
        {
            int next = index + 1;
            if (next < done) return done;
            return next;
        }

        /// <summary>下一个该铸的件号（它就是当前已确认前缀的长度）。</summary>
        internal static int NextUnitIndex(int done, int count)
        {
            return ClampDone(done, count);
        }

        internal static string FormatLock(int orderId, int index, string itemId, string evidence)
        {
            return orderId.ToString() + LockSeparator + index.ToString() + LockSeparator
                 + (itemId ?? "") + LockSeparator + NormalizeEvidence(evidence);
        }

        /// <summary>锁上记的**证据等级**：只有 <see cref="LockEvidencePlaced"/> 才允许补写回执。</summary>
        internal const string LockEvidencePlaced = "placed";
        /// <summary>"说不清落没落"（可疑容器 / 回调异常 / 旧三字段锁）：只锁不记账。</summary>
        internal const string LockEvidenceUnknown = "unknown";

        internal static string NormalizeEvidence(string evidence)
        {
            return string.Equals(evidence, LockEvidencePlaced, StringComparison.Ordinal)
                ? LockEvidencePlaced : LockEvidenceUnknown;
        }

        /// <summary>
        /// 解析锁。旧的三字段锁（没有证据位）一律当 <see cref="LockEvidenceUnknown"/>：
        /// 那些锁是 009/006 时期"说不清"留下的，不能因为格式老就当成"已确认已交"去补记。
        /// </summary>
        internal static bool TryParseLock(string raw, out int orderId, out int index, out string itemId, out string evidence)
        {
            orderId = 0; index = 0; itemId = null; evidence = LockEvidenceUnknown;
            if (string.IsNullOrEmpty(raw)) return false;
            string[] parts = raw.Split(LockSeparator);
            if (parts.Length < 3) return false;
            if (!int.TryParse(parts[0], out orderId)) return false;
            if (!int.TryParse(parts[1], out index)) return false;
            if (orderId <= 0 || index < 0) return false;
            int last = parts.Length - 1;
            int itemEnd = last;
            if (last >= 3
                && (string.Equals(parts[last], LockEvidencePlaced, StringComparison.Ordinal)
                    || string.Equals(parts[last], LockEvidenceUnknown, StringComparison.Ordinal)))
            {
                evidence = NormalizeEvidence(parts[last]);
                itemEnd = last - 1;
            }
            StringBuilder sb = new StringBuilder();
            for (int i = 2; i <= itemEnd; i++)
            {
                if (i > 2) sb.Append(LockSeparator);
                sb.Append(parts[i]);
            }
            itemId = sb.ToString();
            return true;
        }

        /// <summary>
        /// 这一步该做什么。规则顺序就是"先证伪、再前进"：
        /// 坏单停 → 缺货停 → 补快照（只一次）→ 补回执 → 继续铸 → 结算。
        /// </summary>
        internal static PackStep Decide(PackOrderSnapshot s)
        {
            if (s == null || !s.HasPendingFlag) return PackStep.NoOrder;
            if (s.PackValue <= 0) return PackStep.StopBadOrder;       // 有单却说不出是什么包：坏单
            if (s.OrderId <= 0) return PackStep.StopBadOrder;         // 没有稳定编号：坏单，不假作新单
            if (!s.ManifestPresent)
            {
                if (s.HealAttempted) return PackStep.StopManifestMissing;  // 补过一次仍缺：坏单
                if (!s.CandidatesAvailable) return PackStep.StopUnavailable;
                return PackStep.HealManifest;
            }
            if (!s.ManifestValid) return PackStep.StopUnavailable;
            int done = ClampDone(s.Done, s.ManifestCount);
            if (s.LockPresent && s.LockOrderId == s.OrderId
                && s.LockIndex >= done && s.LockIndex < s.ManifestCount)
                return PackStep.ReconcileLock;
            if (done >= s.ManifestCount) return PackStep.Complete;
            return PackStep.NextUnit;
        }

        /// <summary>这一件的结果是否允许写 done 回执（只有"可证落位"才写）。</summary>
        internal static bool ShouldRecordReceipt(DeliveryVerdict verdict)
        {
            return verdict == DeliveryVerdict.Placed;
        }

        /// <summary>
        /// 这一件要不要锁住（= 以后**不再**为它铸第二件）。
        /// 「落位可疑」和「抛异常但没有证据」都锁：
        /// 回调异常不等于没落位，宁可少发一件，也不能让同一单位出两份货。
        /// </summary>
        internal static bool ShouldLockUnit(DeliveryVerdict verdict)
        {
            return verdict == DeliveryVerdict.PlacedUnknownDestination
                || verdict == DeliveryVerdict.ThrewWithoutEvidence;
        }

        /// <summary>这一件是否算"确实没进店"（可以下次重试，且不需要锁）。</summary>
        internal static bool IsCleanMiss(DeliveryVerdict verdict)
        {
            return verdict == DeliveryVerdict.NotPlaced || verdict == DeliveryVerdict.Destroyed;
        }
    }

    // ====================================================================================================
    // 二、纯策略：刻录配方校验
    // ====================================================================================================

    /// <summary>
    /// 宿主从**真实 GameItem 标签**读出来的一份配方事实（纯数据）。
    /// 所有 `Has*` 表示"这个标签真的存在"，值单独放 —— 因为原版
    /// `GetTagReadonly(...).GetInt()` 在标签缺失时读到的是默认 0，
    /// 只看数值会把「标签被删掉」误判成「值恰好是 0」。
    /// </summary>
    internal sealed class BurnRecipeFacts
    {
        internal bool ChipSlotEmpty;
        internal string ChipId;
        internal bool IsOurChipId;
        internal string ExpectedPirateId;       // 由芯片 id 反推的同作盗版成品 id

        internal bool HasTagBurnChip;
        internal bool HasProgressItemTag;

        internal bool HasTargetAmount;          // PROGRESS_ITEM_TARGET_TAG
        internal int TargetAmount;
        internal bool HasTargetItemId;          // PROGRESS_ITEM_TARGET_ITEM_ID_TAG
        internal string TargetItemId;
        internal bool HasTargetItemCount;       // PROGRESS_ITEM_TARGET_ITEM_COUNT_TAG
        internal int TargetItemCount;

        internal bool HasAdditionalItems;       // PROGRESS_ITEM_USE_ADDITIONAL_ITEMS
        internal bool HasRequiredTypeCount;     // REQUIRED_ITEM_TYPE_COUNT_TAG
        internal int RequiredTypeCount;
        internal bool HasReqId0;
        internal string ReqId0;
        internal bool HasReqCount0;
        internal int ReqCount0;
        internal bool HasReqId1;                // 第二条附料 = 多出来的配方
        internal bool HasReqCount1;

        internal bool HasRequiredMachineTag;    // PROGRESS_ITEM_REQUIRED_MACHINE_TAG
        internal string RequiredMachineTag;
        internal bool HasRequiredMachineTagCount;   // PROGRESS_ITEM_REQUIRED_MACHINE_TAG_COUNT
        internal int RequiredMachineTagCount;

        internal bool MachineIsBurner;
        internal string MachineId;
        internal bool HasProgressTarget;        // MACHINE_PROGRESS_TARGET_TAG（在制作业的目标）
        internal int ProgressTarget;

        // 注册值（由宿主填真实常量，避免纯策略里再抄一份字面量）
        internal int ExpectedWork;
        internal string ExpectedBlankId;
        internal int ExpectedBlankCount;
        internal string ExpectedMachineTag;
        internal string ExpectedBurnerId;

        internal string SupplyDeny;             // 供货资格原因码（宿主的 ArcSupply 给出）
    }

    /// <summary>
    /// 刻录配方的纯判定。返回 null = 合格；否则是原因码（日志与测试都用它区分停手原因）。
    ///
    /// 为什么要逐项核：原版 `MachineProgressHelper.GetFinishedItem` 只读
    /// `PROGRESS_ITEM_TARGET_ITEM_ID_TAG` / `PROGRESS_ITEM_TARGET_ITEM_COUNT_TAG` 就造物，
    /// **不检查档期、不检查是不是本模组的作品**；`CanStart` 只核对机器标签；
    /// `HasRequiredAdditionalItems` 只核对附料够不够。任意一项被改，都能让这台机器
    /// "看着在刻录，实际在印别的东西"。
    /// </summary>
    internal static class ArcBurnRecipePolicy
    {
        internal const string ReasonEmptySlot = "chip-slot-empty";
        internal const string ReasonForeignChip = "foreign-chip";
        internal const string ReasonTampered = "tampered-recipe";
        internal const string ReasonMachineTag = "machine-tag-mismatch";
        internal const string ReasonNotBurner = "not-arc-burner";
        internal const string ReasonNotSameJob = "different-work-order";

        /// <summary>开工前的完整闸门（READY → WORKING 之前调用）。</summary>
        internal static string VerifyReady(BurnRecipeFacts f)
        {
            string core = VerifyCore(f);
            if (core != null) return core;
            // 开工时机器必须还在 READY（由调用方保证状态分支）；这里只核"作业目标"是不是本模组注册值。
            return null;
        }

        /// <summary>
        /// 旧 WORKING 作业的闸门：配方必须仍是注册配方，而且**目标工作量还是同一个作业**。
        /// 不合格时只停耗电/推进/产出 —— 芯片、锁、进度、已投入材料一概不动。
        /// </summary>
        internal static string VerifyWorking(BurnRecipeFacts f)
        {
            string core = VerifyCore(f);
            if (core != null) return core;
            if (!f.HasProgressTarget) return ReasonNotSameJob;
            if (f.ProgressTarget != f.ExpectedWork) return ReasonNotSameJob;
            return null;
        }

        /// <summary>最终出货前再核一次（防止 WORKING 期间被改配方）。</summary>
        internal static string VerifyOutput(BurnRecipeFacts f)
        {
            return VerifyWorking(f);
        }

        private static string VerifyCore(BurnRecipeFacts f)
        {
            if (f == null) return ReasonTampered;
            if (f.ChipSlotEmpty) return ReasonEmptySlot;
            if (string.IsNullOrEmpty(f.ChipId)) return ReasonEmptySlot;
            if (!f.IsOurChipId) return ReasonForeignChip;             // 外来芯片一律停
            if (string.IsNullOrEmpty(f.ExpectedPirateId)) return ReasonForeignChip;

            // 本模组刻录芯片的私有标签
            if (!f.HasTagBurnChip) return ReasonTampered;

            // 源物品标签 + 工作量
            if (!f.HasProgressItemTag) return ReasonTampered;
            if (!f.HasTargetAmount || f.TargetAmount != f.ExpectedWork) return ReasonTampered;

            // 成品 ID 必须**恰好**是同作的盗版盘
            if (!f.HasTargetItemId || f.TargetItemId != f.ExpectedPirateId) return ReasonTampered;
            if (!f.HasTargetItemCount || f.TargetItemCount != 1) return ReasonTampered;

            // 唯一附料：真正的 IdBlank × BlankPerBurn，别的都不算
            if (!f.HasAdditionalItems) return ReasonTampered;
            if (!f.HasRequiredTypeCount || f.RequiredTypeCount != 1) return ReasonTampered;
            if (!f.HasReqId0 || f.ReqId0 != f.ExpectedBlankId) return ReasonTampered;
            if (!f.HasReqCount0 || f.ReqCount0 != f.ExpectedBlankCount) return ReasonTampered;
            if (f.HasReqId1 || f.HasReqCount1) return ReasonTampered;  // 多挂了一条附料

            // 机器要求：恰好只有刻录机标签，且不额外追加
            if (!f.HasRequiredMachineTag || f.RequiredMachineTag != f.ExpectedMachineTag) return ReasonMachineTag;
            if (f.HasRequiredMachineTagCount && f.RequiredMachineTagCount != 0) return ReasonMachineTag;

            // 实际机器：必须挂着刻录机标签；若它自己报了 id 就必须是那台机器
            if (!f.MachineIsBurner) return ReasonNotBurner;
            if (!string.IsNullOrEmpty(f.MachineId)
                && !string.Equals(f.MachineId, f.ExpectedBurnerId, StringComparison.Ordinal))
                return ReasonNotBurner;

            // 供货资格（《那个游戏 VI》：day 9 才开泄露版；正版永不参与刻录）
            if (f.SupplyDeny != null) return f.SupplyDeny;

            return null;
        }
    }

#if !ARCADE_PURE_POLICY

    // ====================================================================================================
    // 三、宿主：窄作用域落位探针
    // ====================================================================================================

    /// <summary>一次 `SlotMarker.TryAcceptOnce` 的 before/after 快照（只读，不改原版行为）。</summary>
    internal sealed class SlotObservation
    {
        internal GameItem SlotItem;        // Prefix 时 slot.item（我们的铸件，或它被拆出来的一份）
        internal GameItem TargetItem;      // 叠堆目标（直接落位时为 null）
        internal GameInventory Inventory;  // slot.inventory
        internal int NumTransfer;
        internal int SourceBefore;
        internal int TargetBefore;
        internal int SourceAfter;
        internal int TargetAfter;
        internal int Result;
        internal bool Threw;
        internal string ExceptionText;
    }

    /// <summary>
    /// 落位探针：**只**在一次交付的窄作用域里生效，而且只认我们自己那件对象的引用。
    ///
    /// 为什么不能只信 `item.parentInventory != null`：
    ///   · 原版 `EmporiumTryAdd` 是 void，成功/失败/销毁都从同一个返回值里看不出来；
    ///   · 它先试前柜，再走漏斗溢出、后柜、背包、展柜、afterhour 窗口，每一步都可能放进去一部分；
    ///   · 全满时最后一步是 `DestroyIfUnplaced(item)` —— 物品会被销毁，但父容器仍然是 null；
    ///   · 物品还可以**叠**到柜台上已有的同款堆上（这时我们的对象份数归零、父容器仍是 null）。
    ///
    /// 所以这里在 `SlotMarker.TryAcceptOnce(int)` 上取 before/after：
    ///   ① 同一来源对象**新入**一个可查的目的地容器；或
    ///   ② 指定叠堆目标的增量，正好等于本来源减少的份数。
    /// 两条都不看"全店同 ID 净增长"，因此无关的同 ID 增减不会被误认成落位。
    /// </summary>
    internal static class ArcDeliveryProbe
    {
        private static readonly List<GameItem> _watch = new List<GameItem>();
        private static readonly List<int> _watchUnits = new List<int>();
        private static readonly List<List<SlotObservation>> _sinks = new List<List<SlotObservation>>();

        internal static bool Armed { get { return _watch.Count > 0; } }

        internal static GameItem Current
        {
            get { return _watch.Count == 0 ? null : _watch[_watch.Count - 1]; }
        }

        internal static void BeginScope(GameItem item, List<SlotObservation> sink)
        {
            _watch.Add(item);
            _watchUnits.Add(item == null ? 0 : item.unitCount);
            _sinks.Add(sink);
        }

        /// <summary>作用域必须成对关闭；调用方一律写在 finally 里。</summary>
        internal static void EndScope()
        {
            if (_watch.Count > 0) _watch.RemoveAt(_watch.Count - 1);
            if (_watchUnits.Count > 0) _watchUnits.RemoveAt(_watchUnits.Count - 1);
            if (_sinks.Count > 0) _sinks.RemoveAt(_sinks.Count - 1);
        }

        /// <summary>换档 / 热重载时清掉进程内残留（作用域本该已经关掉，这只是保险）。</summary>
        internal static void Reset()
        {
            _watch.Clear();
            _watchUnits.Clear();
            _sinks.Clear();
        }

        /// <summary>Harmony Prefix 调用；不处于作用域内时立刻返回 null（几乎零开销）。</summary>
        internal static SlotObservation ObserveBefore(SlotMarker slot)
        {
            if (_watch.Count == 0 || slot == null) return null;
            GameItem watch = Current;
            if (watch == null) return null;
            GameItem slotItem = slot.item;
            if (slotItem == null) return null;

            bool matched = ReferenceEquals(slotItem, watch);
            if (!matched)
            {
                // 拆分：原版会把来源拆出一小堆再放进目标格。要求同 id，且原对象的份数确实少了。
                string a = null, b = null;
                try { a = slotItem.identifier; b = watch.identifier; } catch { }
                int before = _watchUnits.Count == 0 ? 0 : _watchUnits[_watchUnits.Count - 1];
                if (a != null && a == b && watch.unitCount < before) matched = true;
            }
            if (!matched) return null;

            SlotObservation obs = new SlotObservation();
            obs.SlotItem = slotItem;
            obs.TargetItem = slot.targetItem;
            obs.Inventory = slot.inventory;
            obs.NumTransfer = slot.numTransfer;
            obs.SourceBefore = slotItem.unitCount;
            obs.TargetBefore = slot.targetItem == null ? 0 : slot.targetItem.unitCount;
            return obs;
        }

        /// <summary>
        /// Harmony Postfix / Finalizer 调用：记下返回码或异常，并采集 after 快照。
        /// **不改**任何原版状态；异常由调用方原样抛回去。
        /// </summary>
        internal static void ObserveAfter(SlotObservation obs, SlotMarker slot, int result, Exception ex)
        {
            if (obs == null) return;
            obs.Result = result;
            if (ex != null)
            {
                obs.Threw = true;
                try { obs.ExceptionText = ex.GetType().Name + ": " + ex.Message; } catch { }
            }
            try
            {
                GameItem afterItem = slot != null && slot.item != null ? slot.item : obs.SlotItem;
                if (afterItem != null) obs.SourceAfter = afterItem.unitCount;
                if (obs.TargetItem != null) obs.TargetAfter = obs.TargetItem.unitCount;
            }
            catch { }
            try
            {
                List<SlotObservation> sink = _sinks.Count == 0 ? null : _sinks[_sinks.Count - 1];
                if (sink != null) sink.Add(obs);
            }
            catch { }
        }
    }

    // ====================================================================================================
    // 四、宿主：交付主流程
    // ====================================================================================================

    /// <summary>
    /// 银狼 7699 订货的实交回执。
    ///
    /// 与旧实现的区别（旧实现直接把 `item.parentInventory != null` 当回执）：
    ///   · 每件都走一次窄作用域探针，落位判定见 <see cref="Evaluate"/>；
    ///   · **逐件确认**：这一件的回执写进存档并读回一致，才允许铸下一件；
    ///   · 落位已成而回执写不下去 → 锁住这一件（以后补写），绝不再铸第二份；
    ///   · 同世界/同店/同单的执行守卫在**第一次造货之前**建立，`finally` 一定清；
    ///     中途换档换单时，后续任何状态写入都直接放弃；
    ///   · 缺件 / 坏单 / 全满销毁分别处理，都不重排、不退款、不补偿、不每帧轮询。
    /// </summary>
    internal static class ArcDelivery
    {
        private static int _worldGen;
        private static DeliveryGuard _guard;
        /// <summary>本会话里已锁住、但锁没写进存档的单位（写失败兜底，避免同一会话再铸一次）。</summary>
        private static readonly HashSet<string> _sessionLocks = new HashSet<string>();

        private sealed class DeliveryGuard
        {
            internal int WorldGen;
            internal PlayerStore Store;
            internal StoreStation Station;
            internal int OrderId;
        }

        private sealed class PlaceResult
        {
            internal GameItem Item;
            internal bool Threw;
            internal string ThrewText;
            internal DeliveryVerdict Verdict;
            internal string Detail;
        }

        /// <summary>换档 / 新游戏：作废旧的执行守卫与探针残留。</summary>
        internal static void OnWorldLoaded()
        {
            _worldGen++;
            _guard = null;
            _sessionLocks.Clear();
            try { ArcDeliveryProbe.Reset(); } catch { }
        }

        // ---------------------------------------------------------------- 快照与候选
        private static List<string> ReadManifest()
        {
            try
            {
                string raw = ArcState.GetText(ArcState.VarPendingPackItems, "");
                if (string.IsNullOrEmpty(raw)) return null;
                string[] parts = raw.Split(',');
                List<string> list = new List<string>();
                for (int i = 0; i < parts.Length; i++)
                    if (!string.IsNullOrEmpty(parts[i])) list.Add(parts[i]);
                return list.Count == 0 ? null : list;
            }
            catch { return null; }
        }

        /// <summary>写货单快照 + 回执归零，并逐项读回核实（下单与"一次性补全"都走它）。</summary>
        internal static bool WriteManifest(List<string> manifest)
        {
            if (manifest == null || manifest.Count == 0) return false;
            string joined = string.Join(",", manifest.ToArray());
            if (!ArcState.SetText(ArcState.VarPendingPackItems, joined)) return false;
            if (!string.Equals(ArcState.GetText(ArcState.VarPendingPackItems, null), joined, StringComparison.Ordinal))
                return false;
            if (!ArcState.SetValue(ArcState.VarPendingPackDone, 0)) return false;
            return ArcState.GetValue(ArcState.VarPendingPackDone, -1) == 0;
        }

        /// <summary>交付时的第三次校验：货单里每一件今天还成不成立。</summary>
        internal static string ValidateManifest(List<string> manifest, int day)
        {
            if (manifest == null || manifest.Count == 0) return "empty-manifest";
            for (int i = 0; i < manifest.Count; i++)
            {
                string id = manifest[i];
                if (string.IsNullOrEmpty(id)) return "missing-item";
                if (id == ArcDiscs.IdBlank) continue;                       // 空白盘不看档期
                if (id.StartsWith(ArcMachines.PrefixBurnChip, StringComparison.Ordinal))
                {
                    if (!ArcSupply.IsEligibleMirrorChip(id, day)) return "mirror-not-available";
                }
            }
            return null;
        }

        /// <summary>下单承诺前的校验：整包今天到底配不配得齐。</summary>
        internal static bool PackAvailable(ArcSilverWolf.PackType pack, int day, out string reason)
        {
            reason = null;
            switch (pack)
            {
                case ArcSilverWolf.PackType.BurnPack:
                    if (ArcSupply.EligibleMirrorChipIds(day).Count > 0) return true;
                    reason = "no-eligible-mirror";
                    return false;
                case ArcSilverWolf.PackType.HardwarePack:
                case ArcSilverWolf.PackType.RefurbPack:
                case ArcSilverWolf.PackType.MachinePack:
                    return true;      // 设备与耗材不看作品档期
                default:
                    reason = "none";
                    return false;
            }
        }

        /// <summary>这一单的货单（下定时就确定；交付只照着它补未交件）。</summary>
        internal static List<string> BuildPackManifest(ArcSilverWolf.PackType pack, int day, out string reason)
        {
            reason = null;
            List<string> list = new List<string>();
            switch (pack)
            {
                case ArcSilverWolf.PackType.BurnPack:
                    // 4 张空白盘 + 2 枚合格镜像。没有可发行的镜像就整包不成单。
                    for (int i = 0; i < 2; i++)
                    {
                        string chip = ArcSupply.PickRandomMirrorChipId(day);
                        if (chip == null) { reason = "no-eligible-mirror"; return null; }
                        list.Add(chip);
                    }
                    for (int i = 0; i < 4; i++) list.Insert(0, ArcDiscs.IdBlank);
                    return list;

                case ArcSilverWolf.PackType.HardwarePack:
                    list.Add("hw_console");
                    list.Add(ArcSilverWolf.RandomGpuId());
                    list.Add(ArcSilverWolf.RandomRamId());
                    list.Add(ArcSilverWolf.RandomRamId());
                    return list;

                case ArcSilverWolf.PackType.RefurbPack:
                    list.Add(ArcRefurbish.IdRefurbKit);
                    list.Add(ArcRefurbish.IdRefurbKit);
                    list.Add(ArcRefurbish.IdDiscPolish);
                    list.Add(ArcRefurbish.IdDiscPolish);
                    list.Add(ArcStorage.IdCase);
                    return list;

                case ArcSilverWolf.PackType.MachinePack:
                    list.Add(ArcMachines.IdBurner);
                    list.Add(ArcMachines.IdBlankChip);
                    return list;

                default:
                    reason = "none";
                    return null;
            }
        }

        private static PackOrderSnapshot ReadSnapshot(int day)
        {
            PackOrderSnapshot s = new PackOrderSnapshot();
            s.HasPendingFlag = ArcState.Has(ArcState.FlagPackPending);
            s.PackValue = ArcState.GetValue(ArcState.VarPendingPack, 0);
            s.OrderId = ArcState.GetValue(ArcState.VarPendingPackOrder, 0);
            s.Done = ArcState.GetValue(ArcState.VarPendingPackDone, 0);

            List<string> manifest = ReadManifest();
            s.Manifest = manifest;
            s.ManifestPresent = manifest != null && manifest.Count > 0;
            s.ManifestCount = manifest == null ? 0 : manifest.Count;

            string lockRaw = ArcState.GetText(ArcState.VarPendingPackLock, "");
            int lOrder, lIndex; string lId, lEvidence;
            if (ArcDeliveryLedger.TryParseLock(lockRaw, out lOrder, out lIndex, out lId, out lEvidence))
            {
                s.LockPresent = true;
                s.LockOrderId = lOrder;
                s.LockIndex = lIndex;
                s.LockItemId = lId;
                s.LockEvidence = lEvidence;
            }

            string heal = ArcState.GetText(ArcState.VarPendingPackHeal, "");
            s.HealAttempted = !string.IsNullOrEmpty(heal) && heal == s.OrderId.ToString();

            if (s.ManifestPresent) s.ManifestValid = ValidateManifest(manifest, day) == null;
            if (s.PackValue > 0)
            {
                string reason;
                s.CandidatesAvailable = PackAvailable((ArcSilverWolf.PackType)s.PackValue, day, out reason);
                s.CandidateReason = reason;
            }
            return s;
        }

        // ---------------------------------------------------------------- 入口
        /// <summary>
        /// 银狼送货上门时把那一包摆上柜台。从 `StoreClient.OnArrival` / 开场对白的 end action
        /// 里进来（同一次到店由 ArcSilverWolf 的 OnceGate 保证只调一次）。
        /// </summary>
        internal static void DeliverPendingPack()
        {
            try
            {
                ArcDeliveryProbeAudit.Once();
                int day = ArcSupply.Today();
                PackOrderSnapshot snap = ReadSnapshot(day);
                PackStep step = ArcDeliveryLedger.Decide(snap);

                switch (step)
                {
                    case PackStep.NoOrder:
                        ArcLog.Warn("silver wolf delivery arrived with no pending pack");
                        return;
                    case PackStep.StopBadOrder:
                        ArcLog.Warn("silver wolf delivery: pending pack is unusable (pack=" + snap.PackValue
                                    + " order=" + snap.OrderId + "); kept as-is, nothing minted");
                        NotifyShortDelivery();
                        return;
                    case PackStep.StopManifestMissing:
                        ArcLog.Warn("silver wolf delivery: order " + snap.OrderId
                                    + " has no manifest and the one allowed rebuild already happened; kept as-is");
                        NotifyShortDelivery();
                        return;
                    case PackStep.StopUnavailable:
                        ArcLog.Warn("silver wolf delivery: blocked at handover (pack=" + snap.PackValue
                                    + " order=" + snap.OrderId + " reason="
                                    + (snap.CandidateReason ?? "manifest-not-valid") + "); kept, nothing minted");
                        NotifyShortDelivery();
                        return;
                    case PackStep.HealManifest:
                        if (!HealManifestOnce(snap, day)) { NotifyShortDelivery(); return; }
                        snap = ReadSnapshot(day);
                        if (IsBlockingStep(ArcDeliveryLedger.Decide(snap)))
                        {
                            NotifyShortDelivery();
                            return;
                        }
                        break;
                    case PackStep.ReconcileLock:
                    case PackStep.NextUnit:
                    case PackStep.Complete:
                        break;
                }

                ExecuteUnits(snap, day);
            }
            catch (Exception e) { ArcLog.Error("silver wolf delivery failed", e); }
        }

        private static bool IsBlockingStep(PackStep step)
        {
            return step != PackStep.NextUnit && step != PackStep.ReconcileLock && step != PackStep.Complete;
        }

        /// <summary>
        /// 旧档里的待单没有快照：允许**补一次**，而且这一次要确认写入。
        /// 先落「已补过」标记再写快照 —— 即使快照写不进去，下次也不会再补一份不一样的货单。
        /// </summary>
        private static bool HealManifestOnce(PackOrderSnapshot snap, int day)
        {
            if (!ArcState.SetText(ArcState.VarPendingPackHeal, snap.OrderId.ToString()))
            {
                ArcLog.Warn("silver wolf delivery: cannot record the one-shot manifest rebuild; nothing minted");
                return false;
            }
            string reason;
            List<string> manifest = BuildPackManifest((ArcSilverWolf.PackType)snap.PackValue, day, out reason);
            if (manifest == null || manifest.Count == 0)
            {
                ArcLog.Warn("silver wolf delivery has no candidate: pack=" + snap.PackValue
                            + " order=" + snap.OrderId + " reason=" + (reason ?? "empty"));
                return false;
            }
            if (!WriteManifest(manifest))
            {
                ArcLog.Warn("silver wolf delivery: manifest rebuild could not be written and verified; nothing minted");
                return false;
            }
            ArcLog.Info("silver wolf delivery: manifest snapshot rebuilt once for order " + snap.OrderId
                        + " (" + manifest.Count + " item(s))");
            return true;
        }

        // ---------------------------------------------------------------- 执行守卫
        private static PlayerStore StoreOrNull()
        {
            try { return ArcMarket.StoreOrNull(); } catch { return null; }
        }

        private static StoreStation StationOrNull()
        {
            try { return ArcMarket.StationOrNull(); } catch { return null; }
        }

        /// <summary>
        /// 在**第一次造货之前**建立守卫。同一世界/同一店/同一单已经在交付时返回 false（重入不双发）。
        /// </summary>
        private static bool EnterGuard(int orderId)
        {
            PlayerStore store = StoreOrNull();
            StoreStation station = StationOrNull();
            if (store == null || station == null) return false;
            DeliveryGuard g = _guard;
            if (g != null && g.WorldGen == _worldGen && g.OrderId == orderId
                && ReferenceEquals(g.Store, store) && ReferenceEquals(g.Station, station))
                return false;
            DeliveryGuard next = new DeliveryGuard();
            next.WorldGen = _worldGen;
            next.Store = store;
            next.Station = station;
            next.OrderId = orderId;
            _guard = next;
            return true;
        }

        /// <summary>守卫是否仍然描述"现在这一次交付"。中途换档 / 换店 / 换单都会返回 false。</summary>
        private static bool StillSameWorld(int orderId)
        {
            DeliveryGuard g = _guard;
            if (g == null || g.OrderId != orderId) return false;
            if (g.WorldGen != _worldGen) return false;
            return ReferenceEquals(g.Store, StoreOrNull()) && ReferenceEquals(g.Station, StationOrNull());
        }

        private static void ExitGuard() { _guard = null; }

        // ---------------------------------------------------------------- 逐件交付
        private static void ExecuteUnits(PackOrderSnapshot snap, int day)
        {
            int orderId = snap.OrderId;
            int count = snap.ManifestCount;
            List<string> manifest = snap.Manifest;
            if (manifest == null || manifest.Count == 0)
            {
                NotifyShortDelivery();
                return;
            }

            if (!EnterGuard(orderId))
            {
                if (StoreOrNull() == null || StationOrNull() == null)
                    ArcLog.Warn("silver wolf delivery: world/store is not ready; nothing minted, order kept");
                else
                    ArcLog.Warn("silver wolf delivery: the same order " + orderId
                                + " is already being delivered here; nothing minted twice");
                return;
            }

            int placed = 0;
            try
            {
                // ① 先把上次「已落位、回执没写成功」的那一件补写掉（补写失败就停手）。
                if (snap.LockPresent && snap.LockOrderId == orderId)
                {
                    int doneNow = ArcDeliveryLedger.ClampDone(ArcState.GetValue(
                        ArcState.VarPendingPackDone, snap.Done), count);
                    if (snap.LockIndex >= doneNow && snap.LockIndex < count)
                    {
                        // ① 证据等级：只有"确实落了位、只是回执没写成功"的锁才允许补记前缀。
                        //    旧三字段锁 / 可疑容器 / 回调异常留下的锁一律 unknown —— 那些既不证明已交、
                        //    也不证明没交，所以**只锁不记账**：不补写 done，也绝不再铸第二件。
                        if (!string.Equals(snap.LockEvidence, ArcDeliveryLedger.LockEvidencePlaced, StringComparison.Ordinal))
                        {
                            // 锁只对**当时那个世界**有意义：换世界 / 换档 / 换订单代次之后，这条 unknown 锁
                            // 既不能证明也不能否证那一件到底落没落位，留着只会让这张单永远交付不下去
                            // （玩家反复点都没反应，只能翻日志）。所以换世界时清掉，让它从存档里的
                            // 已交前缀重来一次；同世界仍然保持保守：不补写、也绝不重铸。
                            if (!StillSameWorld(orderId))
                            {
                                ClearLock(orderId);
                                ArcLog.Warn("silver wolf delivery: unit #" + snap.LockIndex
                                            + " (" + (snap.LockItemId ?? "?") + ") was locked without placement evidence ("
                                            + (snap.LockEvidence ?? "unknown") + ") in another world or order generation; "
                                            + "lock cleared, delivery will restart from the saved prefix on the next attempt");
                                return;
                            }
                            ArcLog.Warn("silver wolf delivery: unit #" + snap.LockIndex
                                        + " (" + (snap.LockItemId ?? "?") + ") is locked without placement evidence ("
                                        + (snap.LockEvidence ?? "unknown") + "); no receipt is written and nothing is minted again");
                            return;
                        }
                        // ② 锁必须正好压在当前已确认前缀上：不然补记会顺手把中间的件也算成已交。
                        if (snap.LockIndex != doneNow)
                        {
                            ArcLog.Warn("silver wolf delivery: locked unit #" + snap.LockIndex
                                        + " is not the next unconfirmed unit (#" + doneNow + "); "
                                        + "nothing is written (order kept)");
                            return;
                        }
                        if (!StillSameWorld(orderId))
                        {
                            ArcLog.Warn("silver wolf delivery: world/store changed before the locked unit could be written; stopped");
                            return;
                        }
                        int target = ArcDeliveryLedger.PrefixAdvance(doneNow, snap.LockIndex);
                        if (!WriteDone(orderId, target))
                        {
                            ArcLog.Warn("silver wolf delivery: locked unit #" + snap.LockIndex
                                        + " still cannot be written to the save; unit stays locked, no second copy");
                            return;
                        }
                        ClearLock(orderId);
                        ArcLog.Info("silver wolf delivery: locked unit #" + snap.LockIndex
                                    + " reconciled -> done=" + target);
                    }
                    else
                    {
                        ClearLock(orderId);   // 陈旧锁：回执已经盖过它
                    }
                }

                int done = ArcDeliveryLedger.ClampDone(
                    ArcState.GetValue(ArcState.VarPendingPackDone, snap.Done), count);

                for (int i = done; i < count; i++)
                {
                    if (!StillSameWorld(orderId))
                    {
                        ArcLog.Warn("silver wolf delivery: world/store/order changed mid-delivery; "
                                    + "no further state was written");
                        return;
                    }

                    string id = manifest[i];
                    if (_sessionLocks.Contains(SessionKey(orderId, i)))
                    {
                        ArcLog.Warn("silver wolf delivery: unit #" + i + " (" + id
                                    + ") is locked in this session; stopped without minting another copy");
                        NotifyShortDelivery();
                        return;
                    }

                    PlaceResult result = PlaceUnit(id, orderId, i);
                    if (result.Item == null)
                    {
                        ArcLog.Warn("silver wolf delivery: item #" + i + " (" + id
                                    + ") could not be created (" + result.Detail + "); "
                                    + (count - i) + " item(s) kept");
                        NotifyShortDelivery();
                        return;
                    }

                    if (ArcDeliveryLedger.ShouldRecordReceipt(result.Verdict))
                    {
                        if (!StillSameWorld(orderId))
                        {
                            ArcLog.Warn("silver wolf delivery: switched worlds after unit #" + i
                                        + " landed; receipt not written (stays unconfirmed)");
                            LockUnit(orderId, i, id, ArcDeliveryLedger.LockEvidencePlaced, "world-switched-after-placement");
                            return;
                        }
                        if (!WriteDone(orderId, i + 1))
                        {
                            LockUnit(orderId, i, id, ArcDeliveryLedger.LockEvidencePlaced, "receipt-write-failed");
                            ArcLog.Warn("silver wolf delivery: unit #" + i + " (" + id
                                        + ") landed but the receipt could not be written; "
                                        + "unit locked, no second copy will be minted");
                            return;
                        }
                        placed++;
                        continue;
                    }

                    if (ArcDeliveryLedger.ShouldLockUnit(result.Verdict))
                    {
                        LockUnit(orderId, i, id, ArcDeliveryLedger.LockEvidenceUnknown, result.Detail);
                        ArcLog.Warn("silver wolf delivery: unit #" + i + " (" + id + ") " + result.Detail
                                    + "; unit locked so it can never be minted twice");
                        return;
                    }

                    if (result.Verdict == DeliveryVerdict.Destroyed)
                    {
                        ArcLog.Warn("silver wolf delivery: every store inventory is full, item #" + i
                                    + " (" + id + ") was destroyed by the native path; order kept");
                        NotifyShortDelivery();
                        return;
                    }

                    ArcLog.Warn("silver wolf delivery: item #" + i + " (" + id
                                + ") could not be placed (" + result.Detail + "); "
                                + (count - i) + " item(s) kept");
                    NotifyShortDelivery();
                    return;
                }

                CompleteOrder(orderId, count, placed);
            }
            finally { ExitGuard(); }
        }

        private static string SessionKey(int orderId, int index)
        {
            return orderId.ToString() + ":" + index.ToString();
        }

        private static bool WriteDone(int orderId, int value)
        {
            if (!StillSameWorld(orderId)) return false;
            if (!ArcState.SetValue(ArcState.VarPendingPackDone, value)) return false;
            return ArcState.GetValue(ArcState.VarPendingPackDone, -1) == value;
        }

        private static void LockUnit(int orderId, int index, string itemId, string evidence, string why)
        {
            _sessionLocks.Add(SessionKey(orderId, index));
            string raw = ArcDeliveryLedger.FormatLock(orderId, index, itemId, evidence);
            if (!ArcState.SetText(ArcState.VarPendingPackLock, raw))
                ArcLog.Warn("silver wolf delivery: could not persist the unit lock (session-only); "
                            + "reason=" + why);
            else
                ArcLog.Info("silver wolf delivery: unit #" + index + " locked (order " + orderId + ", reason "
                            + why + ", evidence " + ArcDeliveryLedger.NormalizeEvidence(evidence)
                            + "); it will never be minted again");
        }

        private static void ClearLock(int orderId)
        {
            if (!StillSameWorld(orderId)) return;
            ArcState.SetText(ArcState.VarPendingPackLock, "");
        }

        /// <summary>全部件都已确认：逐项核实清掉待单。</summary>
        private static void CompleteOrder(int orderId, int count, int placed)
        {
            bool ok = true;
            ok &= WriteDone(orderId, count);
            ok &= ArcState.SetValue(ArcState.VarPendingPack, 0);
            ok &= ArcState.SetText(ArcState.VarPendingPackItems, "");
            ok &= ArcState.SetText(ArcState.VarPendingPackLock, "");
            ok &= ArcState.SetText(ArcState.VarPendingPackHeal, "");
            ok &= ArcState.SetValue(ArcState.VarPendingPackOrder, 0);
            ok &= ArcState.Clear(ArcState.FlagPackPending);

            if (!ok)
            {
                ArcLog.Warn("silver wolf delivery: order " + orderId
                            + " delivered but some state clears did not verify; "
                            + "the pending flag is kept so the next visit can finish the bookkeeping");
                return;
            }
            ArcLog.Info("silver wolf delivered pack #" + orderId + " (" + placed + " item(s) placed)");
        }

        private static void NotifyShortDelivery()
        {
            ArcLog.Warn("silver wolf delivery short: " + ArcDeliveryText.ShortDelivery);
        }

        // ---------------------------------------------------------------- 单件：铸 + 落 + 取证
        private static PlaceResult PlaceUnit(string identifier, int orderId, int index)
        {
            PlaceResult result = new PlaceResult();
            result.Verdict = DeliveryVerdict.NotPlaced;
            result.Detail = "not-attempted";
            if (string.IsNullOrEmpty(identifier))
            {
                result.Detail = "missing-item-id";
                return result;
            }

            GameItem item = null;
            try
            {
                // isOwned = false：这是要玩家结账的货，不是赠送 —— 每单位只铸这一份。
                item = DirectoryMaster.Item(identifier, false);
                result.Item = item;
                if (item == null)
                {
                    result.Detail = "factory-returned-null";
                    return result;
                }
                try { GeneralHelper.SetItemOwned(item, false); } catch { }

                EmporiumEntry entry = null;
                try { entry = EmporiumEntry.Instance; } catch { }
                if (entry == null || entry.frontInvinvElement == null)
                {
                    result.Detail = "emporium-not-ready";
                    result.Verdict = DeliveryVerdict.NotPlaced;
                    return result;
                }

                List<SlotObservation> observations = new List<SlotObservation>();
                bool threw = false;
                string threwText = null;

                // 窄作用域：只在这一次落位调用里观察，finally 一定关。
                ArcDeliveryProbe.BeginScope(item, observations);
                try
                {
                    // 原版真实路由：不改道、不拦回调、不看前柜以外的猜测。
                    GraphUtils.EmporiumTryAdd(entry.frontInvinvElement, item);
                }
                catch (Exception inner)
                {
                    threw = true;
                    threwText = inner.GetType().Name + ": " + inner.Message;
                    ArcLog.Warn("silver wolf delivery: native add threw for " + identifier + " :: " + threwText);
                }
                finally
                {
                    ArcDeliveryProbe.EndScope();
                }

                result.Threw = threw;
                result.ThrewText = threwText;
                string detail;
                result.Verdict = Evaluate(item, observations, threw, out detail);
                result.Detail = detail;
                if (threw) result.Detail = result.Detail + " (native call threw: " + threwText + ")";
                return result;
            }
            catch (Exception e)
            {
                ArcLog.Error("silver wolf delivery: placing " + identifier + " failed", e);
                result.Verdict = DeliveryVerdict.ThrewWithoutEvidence;
                result.Detail = "exception:" + e.GetType().Name;
                return result;
            }
        }

        // ---------------------------------------------------------------- 落位判定
        /// <summary>
        /// 把探针证据翻译成"可证落位 / 可疑 / 没落位 / 被销毁"。
        /// 判据只有两条（都不看全店同 ID 净增长）：
        ///   ① 我们这件对象**新入**一个可查的店面容器（含漏斗溢出、后柜、背包、展柜、afterhour）；
        ///   ② 指定叠堆目标的增量 == 本来源减少的份数，且目标在可查的店面容器里。
        /// 另外：原有 parent 不算（新铸件进来时一定没有 parent）。
        /// </summary>
        internal static DeliveryVerdict Evaluate(GameItem item, List<SlotObservation> observations,
                                                 bool threw, out string detail)
        {
            detail = "";
            if (item == null) { detail = "no-item"; return DeliveryVerdict.NotPlaced; }
            bool conflicted = false;

            bool destroyed = false;
            try
            {
                GameItemElement element = item as GameItemElement;
                if (element != null) destroyed = element.IsDestroyed();
            }
            catch { }

            // 叠堆**先判**：宿主真实路径（SlotMarker.StackItemUnchecked → GraphUtils.TryAddInto）会先把
            // 目标份数加上去、再把源扣掉，然后对"零份空壳"调用 DestroyIfUnplaced 把它销毁。
            // 那件空壳的 destroyed 标记为真，但货**确实已经进了柜台** —— 先看叠堆证据，
            // 就不会把"已交"误判成"整店全满被销毁"而在下次再铸一件（那正是重复发货）。
            if (observations != null)
            {
                for (int i = 0; i < observations.Count; i++)
                {
                    SlotObservation obs = observations[i];
                    if (obs == null || obs.TargetItem == null) continue;
                    int gain = obs.TargetAfter - obs.TargetBefore;
                    int loss = obs.SourceBefore - obs.SourceAfter;
                    if (gain <= 0) continue;
                    if (gain != loss) { conflicted = true; continue; }
                    GameInventory dest = null;
                    bool targetListed = false;
                    try
                    {
                        dest = obs.TargetItem.parentInventory;
                        targetListed = dest != null && ContainsRef(dest, obs.TargetItem);
                    }
                    catch { }
                    if (targetListed && IsKnownDestination(dest))
                    {
                        detail = "stacked@" + DescribeDestination(dest) + " (+" + gain + ")"
                                 + (destroyed ? " (native destroyed the emptied source shell)" : "");
                        return DeliveryVerdict.Placed;
                    }
                    if (targetListed)
                    {
                        detail = "stacked@unknown:" + DescribeDestination(dest);
                        return DeliveryVerdict.PlacedUnknownDestination;
                    }
                }
            }

            if (destroyed)
            {
                if (conflicted)
                {
                    // 目标份数涨了、源却对不上：说不清到底交了几份 → 锁住，绝不按"全满"重试。
                    detail = "destroyed-with-conflicting-stack-evidence";
                    return DeliveryVerdict.PlacedUnknownDestination;
                }
                detail = "destroyed-by-native-full-path";
                return DeliveryVerdict.Destroyed;
            }

            GameInventory parent = null;
            bool listed = false;
            try
            {
                parent = item.parentInventory;
                listed = parent != null && ContainsRef(parent, item);
            }
            catch { }

            if (listed)
            {
                if (IsKnownDestination(parent)) { detail = "placed@" + DescribeDestination(parent); return DeliveryVerdict.Placed; }
                detail = "placed@unknown:" + DescribeDestination(parent);
                return DeliveryVerdict.PlacedUnknownDestination;
            }
            if (parent != null)
            {
                // 父容器已设置却查不到这件：既不能算已落位，也不能再铸一件。
                detail = "parent-set-but-not-listed@" + DescribeDestination(parent);
                return DeliveryVerdict.PlacedUnknownDestination;
            }

            // 叠堆已在上面（销毁判定之前）统一判过：能证已落的当场返回 Placed / PlacedUnknownDestination，
            // 这里只剩"没有可用的叠堆证据"的情况。
            if (threw)
            {
                detail = "native-call-threw-without-placement-evidence";
                return DeliveryVerdict.ThrewWithoutEvidence;
            }

            detail = "no-valid-slot";
            return DeliveryVerdict.NotPlaced;
        }

        private static bool ContainsRef(GameInventory inventory, GameItem item)
        {
            try
            {
                List<GameItem> children = inventory.childItems;
                if (children == null) return false;
                for (int i = 0; i < children.Count; i++)
                    if (ReferenceEquals(children[i], item)) return true;
            }
            catch { }
            return false;
        }

        /// <summary>这个容器是不是店面自己的容器（含嵌套容器物品里的那一层）。</summary>
        internal static bool IsKnownDestination(GameInventory inventory)
        {
            if (inventory == null) return false;
            GameInventory cursor = inventory;
            for (int depth = 0; depth < 6 && cursor != null; depth++)
            {
                if (IsStoreContainer(cursor)) return true;
                GameItem owner = null;
                try { owner = cursor.GetParentItem(); } catch { }
                if (owner == null) return false;
                try { cursor = owner.parentInventory; } catch { return false; }
            }
            return false;
        }

        private static bool IsStoreContainer(GameInventory inventory)
        {
            if (inventory == null) return false;
            EmporiumEntry entry = null;
            try { entry = EmporiumEntry.Instance; } catch { }
            if (entry == null) return false;
            return ReferenceEquals(inventory, entry.frontInvinvElement)
                || ReferenceEquals(inventory, entry.invElement)
                || ReferenceEquals(inventory, entry.backInvinvElement)
                || ReferenceEquals(inventory, entry.backInvinvElementCounter)
                || ReferenceEquals(inventory, entry.showcaseElement)
                || ReferenceEquals(inventory, entry.afterhourInventory);
        }

        private static string DescribeDestination(GameInventory inventory)
        {
            if (inventory == null) return "<null>";
            EmporiumEntry entry = null;
            try { entry = EmporiumEntry.Instance; } catch { }
            if (entry != null)
            {
                if (ReferenceEquals(inventory, entry.frontInvinvElement)) return "front";
                if (ReferenceEquals(inventory, entry.invElement)) return "backpack";
                if (ReferenceEquals(inventory, entry.backInvinvElement)) return "back";
                if (ReferenceEquals(inventory, entry.backInvinvElementCounter)) return "back-counter";
                if (ReferenceEquals(inventory, entry.showcaseElement)) return "showcase";
                if (ReferenceEquals(inventory, entry.afterhourInventory)) return "afterhour";
            }
            return "nested:" + inventory.GetType().Name;
        }
    }

    // ====================================================================================================
    // 五、宿主：刻录配方闸门（读真实标签 → 交给纯策略判定）
    // ====================================================================================================

    /// <summary>
    /// 把真实 `GameItem` 标签读成 <see cref="BurnRecipeFacts"/>，再交给
    /// <see cref="ArcBurnRecipePolicy"/> 判定。三个闸门（READY / WORKING / 出货）共用同一份读取，
    /// 保证"装得进"和"真能刻"是同一套判据。
    /// </summary>
    internal static class ArcBurnRecipe
    {
        /// <summary>精确的八枚刻录源芯片 id 之一？外来物品一律 false。</summary>
        internal static bool IsExactBurnChipId(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            if (!id.StartsWith(ArcMachines.PrefixBurnChip, StringComparison.Ordinal)) return false;
            string key = id.Substring(ArcMachines.PrefixBurnChip.Length);
            return ArcDiscs.Find(key) != null;
        }

        /// <summary>这枚芯片对应的作品（外来 id 返回 null）。</summary>
        internal static ArcDiscs.Title TitleOf(GameItem chip)
        {
            if (chip == null) return null;
            string id = null;
            try { id = chip.identifier; } catch { }
            if (!IsExactBurnChipId(id)) return null;
            return ArcDiscs.Find(id.Substring(ArcMachines.PrefixBurnChip.Length));
        }

        internal static BurnRecipeFacts Read(GameItem machine, GameItem chip, int day)
        {
            BurnRecipeFacts f = new BurnRecipeFacts();
            f.ExpectedWork = ArcMachines.BurnAmount;
            f.ExpectedBlankId = ArcDiscs.IdBlank;
            f.ExpectedBlankCount = ArcMachines.BlankPerBurn;
            f.ExpectedMachineTag = ArcMachines.TagBurner;
            f.ExpectedBurnerId = ArcMachines.IdBurner;

            f.MachineId = SafeId(machine);
            f.MachineIsBurner = ArcMachines.IsBurner(machine);
            f.HasProgressTarget = SafeIsTag(machine, "MACHINE_PROGRESS_TARGET_TAG");
            if (f.HasProgressTarget) f.ProgressTarget = SafeInt(machine, "MACHINE_PROGRESS_TARGET_TAG");

            if (chip == null) { f.ChipSlotEmpty = true; return f; }

            f.ChipId = SafeId(chip);
            f.IsOurChipId = IsExactBurnChipId(f.ChipId);
            ArcDiscs.Title title = f.IsOurChipId
                ? ArcDiscs.Find(f.ChipId.Substring(ArcMachines.PrefixBurnChip.Length))
                : null;
            f.ExpectedPirateId = title == null ? null : title.PirateId;

            f.HasTagBurnChip = SafeIsTag(chip, ArcMachines.TagBurnChip);
            f.HasProgressItemTag = SafeIsTag(chip, "PROGRESS_ITEM_TAG");

            f.HasTargetAmount = SafeIsTag(chip, "PROGRESS_ITEM_TARGET_TAG");
            if (f.HasTargetAmount) f.TargetAmount = SafeInt(chip, "PROGRESS_ITEM_TARGET_TAG");

            f.HasTargetItemId = SafeIsTag(chip, "PROGRESS_ITEM_TARGET_ITEM_ID_TAG");
            if (f.HasTargetItemId) f.TargetItemId = SafeString(chip, "PROGRESS_ITEM_TARGET_ITEM_ID_TAG");

            f.HasTargetItemCount = SafeIsTag(chip, "PROGRESS_ITEM_TARGET_ITEM_COUNT_TAG");
            if (f.HasTargetItemCount) f.TargetItemCount = SafeInt(chip, "PROGRESS_ITEM_TARGET_ITEM_COUNT_TAG");

            f.HasAdditionalItems = SafeIsTag(chip, "PROGRESS_ITEM_USE_ADDITIONAL_ITEMS");
            f.HasRequiredTypeCount = SafeIsTag(chip, "REQUIRED_ITEM_TYPE_COUNT_TAG");
            if (f.HasRequiredTypeCount) f.RequiredTypeCount = SafeInt(chip, "REQUIRED_ITEM_TYPE_COUNT_TAG");

            f.HasReqId0 = SafeIsTag(chip, "REQUIRED_ITEM_ID_0");
            if (f.HasReqId0) f.ReqId0 = SafeString(chip, "REQUIRED_ITEM_ID_0");
            f.HasReqCount0 = SafeIsTag(chip, "REQUIRED_ITEM_COUNT_0");
            if (f.HasReqCount0) f.ReqCount0 = SafeInt(chip, "REQUIRED_ITEM_COUNT_0");

            f.HasReqId1 = SafeIsTag(chip, "REQUIRED_ITEM_ID_1");
            f.HasReqCount1 = SafeIsTag(chip, "REQUIRED_ITEM_COUNT_1");

            f.HasRequiredMachineTag = SafeIsTag(chip, "PROGRESS_ITEM_REQUIRED_MACHINE_TAG");
            if (f.HasRequiredMachineTag) f.RequiredMachineTag = SafeString(chip, "PROGRESS_ITEM_REQUIRED_MACHINE_TAG");

            f.HasRequiredMachineTagCount = SafeIsTag(chip, "PROGRESS_ITEM_REQUIRED_MACHINE_TAG_COUNT");
            if (f.HasRequiredMachineTagCount)
                f.RequiredMachineTagCount = SafeInt(chip, "PROGRESS_ITEM_REQUIRED_MACHINE_TAG_COUNT");

            // 供货资格：只对本模组精确芯片有意义（外来芯片在上面已经被判死）。
            if (f.IsOurChipId) f.SupplyDeny = ArcSupply.BurnDenyReason(f.ChipId, day);
            return f;
        }

        /// <summary>READY → 开工前的闸门。</summary>
        internal static string GateReady(GameItem machine, GameItem chip, int day)
        {
            return ArcBurnRecipePolicy.VerifyReady(Read(machine, chip, day));
        }

        /// <summary>旧 WORKING 作业继续前的闸门。</summary>
        internal static string GateWorking(GameItem machine, GameItem chip, int day)
        {
            return ArcBurnRecipePolicy.VerifyWorking(Read(machine, chip, day));
        }

        /// <summary>最终出货前的闸门。</summary>
        internal static string GateOutput(GameItem machine, GameItem chip, int day)
        {
            return ArcBurnRecipePolicy.VerifyOutput(Read(machine, chip, day));
        }

        private static string SafeId(GameItem item)
        {
            try { return item == null ? null : item.identifier; } catch { return null; }
        }

        private static bool SafeIsTag(GameItem item, string tag)
        {
            try { return item != null && item.IsTag(tag); } catch { return false; }
        }

        private static int SafeInt(GameItem item, string tag)
        {
            try { return item.GetTagReadonly(tag).GetInt(); } catch { return 0; }
        }

        private static string SafeString(GameItem item, string tag)
        {
            try { return item.GetTagReadonly(tag).GetString(); } catch { return null; }
        }
    }

#endif
}
