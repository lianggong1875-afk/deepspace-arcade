using System;
using System.Collections.Generic;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 第四批（012 修订）：盗版查获 → 累计罚没 → 律师函 → 治安裁决 → **每存档一次**保释。
    ///
    /// 这个文件**刻意不引用任何宿主类型**（没有 UnityEngine / Assembly-CSharp）：
    /// 纯数值、纯日程、纯状态机，离线夹具可以直接把它编进测试程序集跑行为断言，
    /// 不需要 Unity、不需要真机。所有"要不要"的判断都在这里，运行期只负责取值和提交。
    ///
    /// 012 相对 009 的口径变化都收在这一层：
    ///   · 附加罚款不再等"裁决到场"才收 —— 真正非终局检查处置后即可整笔收，
    ///     但混合 HIGH 必须等到原版 <c>SecurityDialogInspectionFine(int)</c> 那笔实付被确认；
    ///     重罪待决／未缴／已终局一律不扣（<see cref="PiracyFineGate"/>）。
    ///   · 保释改成**每个存档一次** 1500：机会记在台账头部，压缩与读档都不会刷新它，
    ///     后续案没有保释承诺（<see cref="BailOfferable"/> / <see cref="DecideBailClick"/>）。
    ///   · 台账升到 ARCP2：多一个世界令牌、每个案卷条目一个稳定序号与罚没闸门。
    /// </summary>
    internal enum PiracyStage
    {
        /// <summary>立案了，律师函还没实际送达。</summary>
        LetterPending = 0,
        /// <summary>律师函已实际送达，裁决还没实际送达。</summary>
        VerdictPending = 1,
        /// <summary>裁决已送达，等玩家在柜台前做决定。</summary>
        DecisionPending = 2,
        /// <summary>本案已终结（保释或裁决执行）。</summary>
        Closed = 3,
    }

    internal enum PiracyResolution
    {
        None = 0,
        BailPaid = 1,
        Refused = 2,
    }

    /// <summary>玩家在裁决对话框里点「缴纳保释金」之后的实际结果。</summary>
    internal enum PiracyBailClick
    {
        /// <summary>款项已实际到账，本次保释已用并提交。</summary>
        Committed = 0,
        /// <summary>当场现金不足。</summary>
        InsufficientCash = 1,
        /// <summary>这个存档的保释机会已经用掉了（不因新案／读档刷新）。</summary>
        AlreadyUsed = 2,
        /// <summary>按钮已经过期：不是有效裁决、换了世界／店／客户实例、案已终结或原版已进终局。不扣钱也不执行裁决。</summary>
        Stale = 3,
    }

    /// <summary>
    /// 一条案卷条目的附加罚款现在能不能收。
    /// 这个闸门是 012 的核心：**收钱必须有一个真实到账的回执**，不能靠"过了几天/换了客户"去猜。
    /// </summary>
    internal enum PiracyFineGate
    {
        /// <summary>原版这一次非终局处置已经完成、也没有原版罚款在等 → 现在就可以整笔收。</summary>
        Collectable = 0,
        /// <summary>混合 HIGH：等原版 <c>SecurityDialogInspectionFine(int)</c> 那笔真的扣到，才放行。</summary>
        VanillaFinePending = 1,
        /// <summary>重罪／逮捕／赦免／原版钱不够：这笔附加罚款永远不自动收（案款原样保留）。</summary>
        Blocked = 2,
    }

    /// <summary>一次真实检查里**实际**没收到的份数记录（一次处置一个条目，同日两次检查也分开记）。</summary>
    internal sealed class PiracySeizureRecord
    {
        /// <summary>稳定序号（台账内唯一，用于把「等原版实付」的期待绑回这一条）。</summary>
        internal int Seq;
        internal int Day;
        internal int Discs;
        internal int FineDue;
        internal int FinePaid;
        internal PiracyFineGate Gate = PiracyFineGate.Collectable;
        /// <summary>混合 HIGH 时原版那一笔罚款额（只用于核对，不进任何宿主字段）。</summary>
        internal int VanillaFine;

        internal int Outstanding
        {
            get
            {
                int left = FineDue - FinePaid;
                return left > 0 ? left : 0;
            }
        }
    }

    /// <summary>一次越线生成的程序（律师函 → 裁决 → 保释/终局）。</summary>
    internal sealed class PiracyProcedureRecord
    {
        internal int Id;
        internal int OpenedDay;
        /// <summary>立案时已经记录过的累计实扣份数（这就是"真正用过的立案水位"）。</summary>
        internal int DiscsAtOpen;
        internal int LetterDueDay = -1;
        internal int LetterDeliveredDay = -1;
        internal int VerdictDueDay = -1;
        internal int VerdictDeliveredDay = -1;
        /// <summary>本案是否用掉了保释（每存档只有一次，真正记账的是台账头部）。</summary>
        internal bool BailUsed;
        internal int BailPaid;
        internal PiracyStage Stage = PiracyStage.LetterPending;
        internal PiracyResolution Resolution = PiracyResolution.None;

        /// <summary>稳定的程序编号（只用于日志、去重与回执，不写进任何宿主字段）。</summary>
        internal string ProgramId { get { return ArcPiracyPolicy.ProgramIdOf(Id); } }

        internal bool IsClosed { get { return Stage == PiracyStage.Closed; } }
    }

    internal sealed class ArcPiracyPolicy
    {
        // ================================================================ 数值（开发版暂定值）
        /// <summary>第一次立案需要的累计实扣份数。</summary>
        internal const int CaseThresholdDiscs = 40;
        /// <summary>此后每再增加多少份可再立一档。</summary>
        internal const int CaseStepDiscs = 40;
        /// <summary>每张盘的附加罚款倍数（1× (int)unitValue）。</summary>
        internal const int FinePerDiscFactor = 1;
        /// <summary>**每个存档**一次的保释金。</summary>
        internal const int BailCost = 1500;
        /// <summary>律师函不得早于立案次日。</summary>
        internal const int LetterDelayDays = 1;
        /// <summary>裁决不得早于实际送达翌日。</summary>
        internal const int VerdictDelayDays = 1;

        // 台账容量（只压历史，不动累计数、未缴案款与保释机会）
        internal const int MaxTrackedSeizures = 20;
        internal const int MaxTrackedProcedures = 12;

        internal const string ProgramIdPrefix = "ARCP-";

        internal static string ProgramIdOf(int id)
        {
            return ProgramIdPrefix + id.ToString();
        }

        // ================================================================ 世界令牌
        /// <summary>
        /// 台账里的世界令牌（存档的 <c>PlayerStore.runID</c>）和当前世界对不对得上。
        /// 任何一边是空的都算"还认不出"（老档首次进店自愈），不当成换了世界。
        /// </summary>
        internal static bool WorldMatches(string ledgerWorld, string currentWorld)
        {
            if (string.IsNullOrEmpty(ledgerWorld) || string.IsNullOrEmpty(currentWorld)) return true;
            return string.Equals(ledgerWorld, currentWorld, StringComparison.Ordinal);
        }

        // ================================================================ 累计与立案
        internal static int NextThreshold(int watermark)
        {
            if (watermark < 0) watermark = 0;
            return watermark + CaseStepDiscs;
        }

        /// <summary>
        /// 现在该不该为这批累计新立一档。
        /// 进行中的档没终结时一律不派重复案（越线的超额保留在累计数里，不会凭空丢盘）。
        /// </summary>
        internal static bool ShouldOpenCase(int totalDiscs, int watermark, bool hasActiveProcedure)
        {
            if (hasActiveProcedure) return false;
            if (watermark < 0) watermark = 0;
            if (totalDiscs <= watermark) return false;
            return (totalDiscs - watermark) >= CaseThresholdDiscs;
        }

        // ================================================================ 罚款
        /// <summary>一批实扣盘的附加罚款：每张 1× (int)unitValue。</summary>
        internal static int FineForDiscs(int units, int unitValue)
        {
            if (units <= 0 || unitValue <= 0) return 0;
            long fine = (long)units * (long)unitValue * FinePerDiscFactor;
            if (fine > int.MaxValue) return int.MaxValue;
            return (int)fine;
        }

        /// <summary>
        /// 这一次检查的处置结果给我们这批附加罚款定什么闸门。
        ///   · 原版走了逮捕／赦免那一支（重罪）→ <see cref="PiracyFineGate.Blocked"/>，永不自动收；
        ///   · 原版走的是 HIGH 罚款对白 → 只有当场钱够、并且那笔真的扣到，才放行；
        ///   · 其余（LOW 警告／MID 与失窃没收／空名单放行）→ 当场就能整笔收。
        /// 注意这里**不掷骰、不改台词**：判据全部来自原版自己的分支回调。
        /// </summary>
        internal static PiracyFineGate GateForScope(bool vanillaArrestPath, bool vanillaHighFineSeen, bool vanillaHighFineCashEnough)
        {
            if (vanillaArrestPath) return PiracyFineGate.Blocked;
            if (vanillaHighFineSeen) return vanillaHighFineCashEnough
                ? PiracyFineGate.VanillaFinePending
                : PiracyFineGate.Blocked;
            return PiracyFineGate.Collectable;
        }

        /// <summary>这一条现在能不能尝试整笔收（只认闸门，不看现金）。</summary>
        internal static bool FineCollectable(PiracySeizureRecord s)
        {
            return s != null && s.Gate == PiracyFineGate.Collectable && s.Outstanding > 0;
        }

        // ================================================================ 日程（绝对日号）
        internal static int AddDays(int day, int days)
        {
            long v = (long)day + days;
            if (v > int.MaxValue) return int.MaxValue;
            if (v < int.MinValue) return int.MinValue;
            return (int)v;
        }

        internal static int LetterEarliestDay(int openedDay)
        {
            return AddDays(openedDay, LetterDelayDays);
        }

        /// <summary>裁决最早日；律师函还没实际送达时返回 -1（不是"明天"，是"还不知道"）。</summary>
        internal static int VerdictEarliestDay(int letterDeliveredDay)
        {
            if (letterDeliveredDay < 0) return -1;
            return AddDays(letterDeliveredDay, VerdictDelayDays);
        }

        /// <summary>今天该不该送律师函：立案了、还没送达、且不早于立案次日。</summary>
        internal static bool LetterDueOn(int today, PiracyProcedureRecord p)
        {
            if (p == null) return false;
            if (p.IsClosed) return false;
            if (p.LetterDeliveredDay >= 0) return false;
            int earliest = p.LetterDueDay >= 0 ? p.LetterDueDay : LetterEarliestDay(p.OpenedDay);
            return today >= earliest;
        }

        /// <summary>今天该不该送裁决：律师函已**实际**送达，且不早于送达翌日。</summary>
        internal static bool VerdictDueOn(int today, PiracyProcedureRecord p)
        {
            if (p == null) return false;
            if (p.IsClosed) return false;
            if (p.LetterDeliveredDay < 0) return false;
            if (p.VerdictDeliveredDay >= 0) return false;
            int earliest = p.VerdictDueDay >= 0 ? p.VerdictDueDay : VerdictEarliestDay(p.LetterDeliveredDay);
            if (earliest < 0) return false;
            return today >= earliest;
        }

        /// <summary>裁决已送达但玩家还没做决定：来日重试同阶段（不重排已完成的阶段）。</summary>
        internal static bool DecisionStillOpen(PiracyProcedureRecord p)
        {
            return p != null && !p.IsClosed && p.Stage == PiracyStage.DecisionPending;
        }

        // ================================================================ 送达标记
        /// <summary>
        /// 律师函的实际送达能不能记上。
        /// 队列、来客工厂、读档都不算；只有"确实到了柜台且不早于立案次日"才算。
        /// </summary>
        internal static bool CanMarkLetterDelivered(int today, PiracyProcedureRecord p, bool arrivedAtCounter)
        {
            if (!arrivedAtCounter) return false;
            if (p == null || p.IsClosed) return false;
            if (p.LetterDeliveredDay >= 0) return false;
            int earliest = p.LetterDueDay >= 0 ? p.LetterDueDay : LetterEarliestDay(p.OpenedDay);
            return today >= earliest;
        }

        /// <summary>裁决的实际送达能不能记上（同上，且必须晚于律师函实际送达）。</summary>
        internal static bool CanMarkVerdictDelivered(int today, PiracyProcedureRecord p, bool arrivedAtCounter)
        {
            if (!arrivedAtCounter) return false;
            if (p == null || p.IsClosed) return false;
            if (p.LetterDeliveredDay < 0) return false;
            if (p.VerdictDeliveredDay >= 0) return false;
            int earliest = p.VerdictDueDay >= 0 ? p.VerdictDueDay : VerdictEarliestDay(p.LetterDeliveredDay);
            if (earliest < 0) return false;
            return today >= earliest;
        }

        // ================================================================ 保释（每存档一次）
        /// <summary>
        /// 裁决到场时要不要**画**可付款的保释选项。
        /// 不画就不承诺"能办"；画了也不代表点击时一定收得下（点击另有一次完整重核）。
        /// 这个存档已经用过一次保释 → 后续案一律不画（"后续案无保释承诺"）。
        /// </summary>
        internal static bool BailOfferable(PiracyProcedureRecord p, int cash, int bailCost, bool bailUsedEver, bool worldMatches)
        {
            if (!worldMatches) return false;
            if (bailUsedEver) return false;
            if (p == null || p.IsClosed) return false;
            if (p.Stage != PiracyStage.DecisionPending) return false;
            if (p.BailUsed) return false;
            if (bailCost <= 0) return false;
            return cash >= bailCost;
        }

        /// <summary>
        /// 点击「缴纳保释金」这一刻的判定。调用方必须已经确认世界／店／这次裁决的来客实例都还是同一个。
        /// </summary>
        internal static PiracyBailClick DecideBailClick(
            PiracyProcedureRecord p, int cash, int bailCost,
            bool worldMatches, bool clientMatches, bool vanillaTerminal, bool bailUsedEver)
        {
            if (!worldMatches) return PiracyBailClick.Stale;
            if (!clientMatches) return PiracyBailClick.Stale;
            if (vanillaTerminal) return PiracyBailClick.Stale;
            if (p == null || p.IsClosed) return PiracyBailClick.Stale;
            if (p.Stage != PiracyStage.DecisionPending) return PiracyBailClick.Stale;
            if (p.BailUsed || bailUsedEver) return PiracyBailClick.AlreadyUsed;
            if (bailCost <= 0) return PiracyBailClick.Stale;
            if (cash < bailCost) return PiracyBailClick.InsufficientCash;
            return PiracyBailClick.Committed;
        }

        /// <summary>
        /// 保释没办成时，是否进入原版逮捕结局。
        /// 只有"当场确实不足"和"机会已用"算拒付；过期按钮（换档/换世界/原版终局/案已终结）不作拒付。
        /// </summary>
        internal static bool BailFailureArrests(PiracyBailClick result)
        {
            return result == PiracyBailClick.InsufficientCash || result == PiracyBailClick.AlreadyUsed;
        }

        /// <summary>
        /// 点「不缴纳」时能不能执行一次原版逮捕。
        /// 必须真的把这一次裁决摆到过玩家面前（同一来客实例、同一案），读档／旧按钮／中断都不算。
        /// </summary>
        internal static bool RefusalArrests(
            PiracyProcedureRecord p, bool optionsShown, bool clientMatches,
            bool vanillaTerminal, bool alreadyArrested)
        {
            if (alreadyArrested) return false;
            if (vanillaTerminal) return false;
            if (!optionsShown) return false;
            if (!clientMatches) return false;
            if (p == null || p.IsClosed) return false;
            if (p.Stage != PiracyStage.DecisionPending) return false;
            if (p.Resolution == PiracyResolution.BailPaid) return false;
            return true;
        }

        // ================================================================ 台账容量
        /// <summary>
        /// 压历史：先丢**已结清**的最旧条目；还不够就把最旧的两条并成一条（due/paid/份数取和，日号取早的）。
        /// 未缴案款一条都不丢；闸门取更严的那一个（Blocked &gt; Pending &gt; Collectable）。
        /// 台账头部的累计数与"保释已用"不在这个列表里，压缩动不了它们。
        /// </summary>
        internal static void CompactSeizures(List<PiracySeizureRecord> list, int max)
        {
            if (list == null || max <= 0) return;
            while (list.Count > max)
            {
                int drop = -1;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] != null && list[i].FineDue <= list[i].FinePaid) { drop = i; break; }
                }
                if (drop >= 0) { list.RemoveAt(drop); continue; }

                // 还有未缴案款：把最旧的两条并成一条，due/paid 取和
                PiracySeizureRecord a = list[0];
                PiracySeizureRecord b = list[1];
                if (a == null) { list.RemoveAt(0); continue; }
                if (b == null) { list.RemoveAt(1); continue; }
                PiracySeizureRecord merged = new PiracySeizureRecord
                {
                    Seq = Math.Min(a.Seq, b.Seq),
                    Day = Math.Min(a.Day, b.Day),
                    Discs = a.Discs + b.Discs,
                    FineDue = a.FineDue + b.FineDue,
                    FinePaid = a.FinePaid + b.FinePaid,
                    Gate = Strictest(a.Gate, b.Gate),
                    VanillaFine = Math.Max(a.VanillaFine, b.VanillaFine),
                };
                list.RemoveRange(0, 2);
                list.Insert(0, merged);
            }
        }

        internal static PiracyFineGate Strictest(PiracyFineGate a, PiracyFineGate b)
        {
            return (PiracyFineGate)Math.Max((int)a, (int)b);
        }

        /// <summary>压程序历史：只丢已终结的最旧条目，进行中的一档不丢。</summary>
        internal static void CompactProcedures(List<PiracyProcedureRecord> list, int max, int activeId)
        {
            if (list == null || max <= 0) return;
            while (list.Count > max)
            {
                int drop = -1;
                for (int i = 0; i < list.Count; i++)
                {
                    PiracyProcedureRecord p = list[i];
                    if (p == null) { drop = i; break; }
                    if (p.IsClosed && p.Id != activeId) { drop = i; break; }
                }
                if (drop < 0) return;      // 全在进行中：宁可不压，也不丢活档
                list.RemoveAt(drop);
            }
        }

        // ================================================================ 台账序列化（纯文本，无外部依赖）
        /// <summary>
        /// 台账格式 ARCP2（全部是数字与一个世界令牌，天然不含分隔符冲突）：
        ///   ARCP2|R=世界令牌|T=累计实扣|W=已用立案水位|N=下一个程序号|X=下一个条目序号|A=进行中的程序号(0=没有)
        ///        |B=保释已用,保释已付,保释所属程序号        ← 每存档一次，压缩与读档都不刷新
        ///        |S=序号,日号,份数,应缴,已缴,闸门,原版罚款额   ← 每条一次真实检查的实际没收
        ///        |C=号,立案日,立案时份数,函最早,函送达,裁决最早,裁决送达,保释已用,保释已付,阶段,结论
        /// 认不出来的整条跳过；头都认不出来就当成空台账（老档第一次进店自愈）。
        /// </summary>
        internal const string FormatTag = "ARCP2";

        internal static string Encode(PiracyLedger ledger)
        {
            if (ledger == null) return "";
            List<string> parts = new List<string>();
            parts.Add(FormatTag);
            parts.Add("R=" + Clean(ledger.World));
            parts.Add("T=" + ledger.TotalSeized.ToString());
            parts.Add("W=" + ledger.Watermark.ToString());
            parts.Add("N=" + ledger.NextProcedureId.ToString());
            parts.Add("X=" + ledger.NextSeq.ToString());
            parts.Add("A=" + ledger.ActiveId.ToString());
            parts.Add("B=" + (ledger.BailUsedEver ? 1 : 0)
                      + "," + ledger.BailPaidTotal
                      + "," + ledger.BailProcedureId);

            for (int i = 0; i < ledger.Seizures.Count; i++)
            {
                PiracySeizureRecord s = ledger.Seizures[i];
                if (s == null) continue;
                parts.Add("S=" + s.Seq + "," + s.Day + "," + s.Discs + "," + s.FineDue + ","
                          + s.FinePaid + "," + (int)s.Gate + "," + s.VanillaFine);
            }
            for (int i = 0; i < ledger.Procedures.Count; i++)
            {
                PiracyProcedureRecord p = ledger.Procedures[i];
                if (p == null) continue;
                parts.Add("C=" + p.Id
                          + "," + p.OpenedDay
                          + "," + p.DiscsAtOpen
                          + "," + p.LetterDueDay
                          + "," + p.LetterDeliveredDay
                          + "," + p.VerdictDueDay
                          + "," + p.VerdictDeliveredDay
                          + "," + (p.BailUsed ? 1 : 0)
                          + "," + p.BailPaid
                          + "," + (int)p.Stage
                          + "," + (int)p.Resolution);
            }
            return string.Join("|", parts.ToArray());
        }

        /// <summary>世界令牌只留安全字符（它是宿主 runID，正常是 GUID 文本）。</summary>
        private static string Clean(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            char[] buf = new char[raw.Length];
            int n = 0;
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (c == '|' || c == ',' || c == '=' || c == '\r' || c == '\n') continue;
                buf[n++] = c;
            }
            return new string(buf, 0, n);
        }

        internal static PiracyLedger Decode(string raw)
        {
            PiracyLedger ledger = new PiracyLedger();
            if (string.IsNullOrEmpty(raw)) return ledger;
            string[] parts = raw.Split('|');
            if (parts.Length == 0) return ledger;
            if (!string.Equals(parts[0], FormatTag, StringComparison.Ordinal)) return ledger;   // 版本不符：当空台账

            for (int i = 1; i < parts.Length; i++)
            {
                string part = parts[i];
                if (string.IsNullOrEmpty(part)) continue;
                try
                {
                    if (part.StartsWith("R=", StringComparison.Ordinal))
                    {
                        ledger.World = part.Substring(2);
                    }
                    else if (part.StartsWith("T=", StringComparison.Ordinal))
                    {
                        ledger.TotalSeized = ParseInt(part.Substring(2), 0);
                    }
                    else if (part.StartsWith("W=", StringComparison.Ordinal))
                    {
                        ledger.Watermark = ParseInt(part.Substring(2), 0);
                    }
                    else if (part.StartsWith("N=", StringComparison.Ordinal))
                    {
                        ledger.NextProcedureId = ParseInt(part.Substring(2), 1);
                    }
                    else if (part.StartsWith("X=", StringComparison.Ordinal))
                    {
                        ledger.NextSeq = ParseInt(part.Substring(2), 1);
                    }
                    else if (part.StartsWith("A=", StringComparison.Ordinal))
                    {
                        ledger.ActiveId = ParseInt(part.Substring(2), 0);
                    }
                    else if (part.StartsWith("B=", StringComparison.Ordinal))
                    {
                        string[] f = part.Substring(2).Split(',');
                        if (f.Length < 3) continue;
                        ledger.BailUsedEver = ParseInt(f[0], 0) != 0;
                        ledger.BailPaidTotal = ParseInt(f[1], 0);
                        ledger.BailProcedureId = ParseInt(f[2], 0);
                    }
                    else if (part.StartsWith("S=", StringComparison.Ordinal))
                    {
                        string[] f = part.Substring(2).Split(',');
                        if (f.Length < 7) continue;
                        int gate = ParseInt(f[5], 0);
                        PiracySeizureRecord rec = new PiracySeizureRecord
                        {
                            Seq = ParseInt(f[0], 0),
                            Day = ParseInt(f[1], 0),
                            Discs = ParseInt(f[2], 0),
                            FineDue = ParseInt(f[3], 0),
                            FinePaid = ParseInt(f[4], 0),
                            Gate = (gate >= 0 && gate <= (int)PiracyFineGate.Blocked) ? (PiracyFineGate)gate : PiracyFineGate.Blocked,
                            VanillaFine = ParseInt(f[6], 0),
                        };
                        ledger.Seizures.Add(rec);
                    }
                    else if (part.StartsWith("C=", StringComparison.Ordinal))
                    {
                        string[] f = part.Substring(2).Split(',');
                        if (f.Length < 11) continue;
                        PiracyProcedureRecord p = new PiracyProcedureRecord
                        {
                            Id = ParseInt(f[0], 0),
                            OpenedDay = ParseInt(f[1], 0),
                            DiscsAtOpen = ParseInt(f[2], 0),
                            LetterDueDay = ParseInt(f[3], -1),
                            LetterDeliveredDay = ParseInt(f[4], -1),
                            VerdictDueDay = ParseInt(f[5], -1),
                            VerdictDeliveredDay = ParseInt(f[6], -1),
                            BailUsed = ParseInt(f[7], 0) != 0,
                            BailPaid = ParseInt(f[8], 0),
                        };
                        int stage = ParseInt(f[9], 0);
                        int resolution = ParseInt(f[10], 0);
                        p.Stage = (stage >= 0 && stage <= (int)PiracyStage.Closed) ? (PiracyStage)stage : PiracyStage.LetterPending;
                        p.Resolution = (resolution >= 0 && resolution <= (int)PiracyResolution.Refused)
                            ? (PiracyResolution)resolution : PiracyResolution.None;
                        ledger.Procedures.Add(p);
                    }
                }
                catch { /* 单条坏掉不拖垮整本台账 */ }
            }

            // ---- 读坏修正：只往"不丢钱、不刷新机会"的方向修
            if (ledger.ActiveId != 0)
            {
                PiracyProcedureRecord active = ledger.FindProcedure(ledger.ActiveId);
                if (active == null || active.IsClosed) ledger.ActiveId = 0;
            }
            if (ledger.NextProcedureId < 1) ledger.NextProcedureId = 1;
            if (ledger.Watermark < 0) ledger.Watermark = 0;
            if (ledger.TotalSeized < 0) ledger.TotalSeized = 0;
            if (ledger.BailPaidTotal < 0) ledger.BailPaidTotal = 0;
            // 序号不能撞车：最大的那个 +1 至少
            int maxSeq = 0;
            for (int i = 0; i < ledger.Seizures.Count; i++)
            {
                PiracySeizureRecord s = ledger.Seizures[i];
                if (s == null) continue;
                if (s.Seq > maxSeq) maxSeq = s.Seq;
                if (s.FineDue < 0) s.FineDue = 0;
                if (s.FinePaid < 0) s.FinePaid = 0;
                if (s.FinePaid > s.FineDue) s.FinePaid = s.FineDue;    // 已缴不得超过应缴（到账固定结算，不重扣）
                if (s.Discs < 0) s.Discs = 0;
                if (s.VanillaFine < 0) s.VanillaFine = 0;
            }
            if (ledger.NextSeq <= maxSeq) ledger.NextSeq = maxSeq + 1;
            // 累计实扣不得小于台账里各批份数之和（读坏/半写时取较大值，宁多不少）
            int sum = 0;
            for (int i = 0; i < ledger.Seizures.Count; i++)
                if (ledger.Seizures[i] != null) sum += ledger.Seizures[i].Discs;
            if (sum > ledger.TotalSeized) ledger.TotalSeized = sum;
            // 有案子被标成用掉过保释 → 头部机会也必须是用掉的（读坏时不刷新机会）
            for (int i = 0; i < ledger.Procedures.Count; i++)
            {
                PiracyProcedureRecord p = ledger.Procedures[i];
                if (p != null && (p.BailUsed || p.BailPaid > 0))
                {
                    ledger.BailUsedEver = true;
                    if (ledger.BailProcedureId == 0) ledger.BailProcedureId = p.Id;
                }
            }
            return ledger;
        }

        internal static int ParseInt(string s, int fallback)
        {
            int v;
            if (int.TryParse(s, out v)) return v;
            return fallback;
        }
    }

    /// <summary>本档独立的盗版罚没台账（值对象；只有 ArcPiracyState 负责读写宿主字典）。</summary>
    internal sealed class PiracyLedger
    {
        /// <summary>世界令牌（存档 runID）。换存档时整本台账作废，不会把上一档的账带过来。</summary>
        internal string World = "";
        internal int TotalSeized;
        internal int Watermark;
        internal int NextProcedureId = 1;
        internal int NextSeq = 1;
        internal int ActiveId;
        /// <summary>这个存档是不是已经用掉过那一次保释（压缩、读档、新案都不刷新）。</summary>
        internal bool BailUsedEver;
        internal int BailPaidTotal;
        internal int BailProcedureId;
        internal List<PiracySeizureRecord> Seizures = new List<PiracySeizureRecord>();
        internal List<PiracyProcedureRecord> Procedures = new List<PiracyProcedureRecord>();

        internal PiracyProcedureRecord FindProcedure(int id)
        {
            for (int i = 0; i < Procedures.Count; i++)
            {
                PiracyProcedureRecord p = Procedures[i];
                if (p != null && p.Id == id) return p;
            }
            return null;
        }

        internal PiracySeizureRecord FindSeizure(int seq)
        {
            for (int i = 0; i < Seizures.Count; i++)
            {
                PiracySeizureRecord s = Seizures[i];
                if (s != null && s.Seq == seq) return s;
            }
            return null;
        }

        internal PiracyProcedureRecord Active
        {
            get
            {
                if (ActiveId == 0) return null;
                PiracyProcedureRecord p = FindProcedure(ActiveId);
                return (p != null && !p.IsClosed) ? p : null;
            }
        }

        /// <summary>所有还没缴清的附加罚款合计（实欠，不管闸门）。</summary>
        internal int OutstandingFine
        {
            get
            {
                int sum = 0;
                for (int i = 0; i < Seizures.Count; i++)
                    if (Seizures[i] != null) sum += Seizures[i].Outstanding;
                return sum;
            }
        }

        /// <summary>现在就能收的那部分（闸门放行）。</summary>
        internal int CollectableFine
        {
            get
            {
                int sum = 0;
                for (int i = 0; i < Seizures.Count; i++)
                {
                    PiracySeizureRecord s = Seizures[i];
                    if (ArcPiracyPolicy.FineCollectable(s)) sum += s.Outstanding;
                }
                return sum;
            }
        }

        internal int PaidFine
        {
            get
            {
                int sum = 0;
                for (int i = 0; i < Seizures.Count; i++)
                    if (Seizures[i] != null) sum += Seizures[i].FinePaid;
                return sum;
            }
        }

        /// <summary>记一批实扣：累计 + 一条带罚款与闸门的案卷条目。返回新条目。</summary>
        internal PiracySeizureRecord RecordSeizure(
            int day, int discs, int fineDue, PiracyFineGate gate, int vanillaFine)
        {
            if (discs <= 0) return null;
            if (fineDue < 0) fineDue = 0;
            if (vanillaFine < 0) vanillaFine = 0;
            PiracySeizureRecord rec = new PiracySeizureRecord
            {
                Seq = NextSeq++,
                Day = day,
                Discs = discs,
                FineDue = fineDue,
                FinePaid = 0,
                Gate = gate,
                VanillaFine = vanillaFine,
            };
            Seizures.Add(rec);
            TotalSeized += discs;
            ArcPiracyPolicy.CompactSeizures(Seizures, ArcPiracyPolicy.MaxTrackedSeizures);
            return rec;
        }

        /// <summary>越线立案：把**当前实际累计**记成已用水位，生成稳定程序号。</summary>
        internal PiracyProcedureRecord OpenProcedure(int day)
        {
            PiracyProcedureRecord p = new PiracyProcedureRecord
            {
                Id = NextProcedureId++,
                OpenedDay = day,
                DiscsAtOpen = TotalSeized,
                LetterDueDay = ArcPiracyPolicy.LetterEarliestDay(day),
                Stage = PiracyStage.LetterPending,
                Resolution = PiracyResolution.None,
            };
            Procedures.Add(p);
            ActiveId = p.Id;
            Watermark = TotalSeized;
            ArcPiracyPolicy.CompactProcedures(Procedures, ArcPiracyPolicy.MaxTrackedProcedures, ActiveId);
            return p;
        }
    }
}
