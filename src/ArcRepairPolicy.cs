using System;
using System.Collections.Generic;
using System.Text;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 第三批「概率维修」的**纯策略层**。
    ///
    /// 这个文件刻意不引用 UnityEngine / Assembly-CSharp：概率、故障快照的编解码、
    /// 有效启动世代、提交前的准入判定、单份扣料的计划与回执核对全部在这里，
    /// 所以能在脱离 Unity 的 .NET 宿主里用**同一份活动源码**做回归
    /// （见 <c>build/wx-arcade-repair-001/tests</c>，编译时定义 <c>ARCADE_PURE_POLICY</c>）。
    ///
    /// 真实对象（GameItem / 槽位 / 存档写入 / Harmony 接缝）全部在宿主层
    /// <see cref="ArcRepair"/>，本文件只吃事实、只吐判定。
    ///
    /// 台账取值（开发默认，见 PROGRESS.md「开发版暂定值」③）：
    ///   · 有效开工抽 **5%**（0..4 / 100）可逆启动故障；
    ///   · 专用「维修零件」基价 **25**；
    ///   · 首次 **5%**，每次实扣后失败 **+5 个百分点**，封顶 **100%**；
    ///   · 只认精确的 <c>arc_burner</c> 与 <c>arc_repair_part</c>。
    /// </summary>
    internal static class ArcRepairPolicy
    {
        // ================================================================ 精确身份
        /// <summary>专用维修零件的物品 id（本模组注册；别的东西一律不算）。</summary>
        internal const string IdPart = "arc_repair_part";
        /// <summary>唯一可维修目标：电玩刻录机（与 <c>ArcMachines.IdBurner</c> 同值）。</summary>
        internal const string IdBurner = "arc_burner";

        // ================================================================ tag 名
        // 私有故障记录全部挂在**机器物件自身的 state** 上：宿主 SaveManager 序列化的正是
        // GameItem.state（见 SaveManager.EncodeNode / DecodeNodesInternal），所以这一套
        // 记录天然跟着存档走，不需要另做外部状态文件，也不会串档。
        /// <summary>affirmative 阻挡标记：只有它是 enabled 且版本号认得出，机器才算「有故障」。</summary>
        internal const string TagFault = "ARC_BURN_FAULT";
        /// <summary>故障代次（只增不还原：还原它就等于允许旧动作命中新故障）。</summary>
        internal const string TagFaultGen = "ARC_BURN_FAULT_GEN";
        /// <summary>这一代已经实扣失败的次数（失败 +1，成功清零）。</summary>
        internal const string TagFaultTry = "ARC_BURN_FAULT_TRY";
        /// <summary>版本化的故障前快照。</summary>
        internal const string TagFaultSnap = "ARC_BURN_FAULT_SNAP";
        /// <summary>本模组工厂产物的私有标记（宿主贴图占位物品靠它被认回自己的工厂）。</summary>
        internal const string TagModItem = "ARC_MOD_ITEM_TAG";

        // 宿主既有 tag / 状态常量（只读；字面量与 Assembly-CSharp 完全一致）
        internal const string TagMachineState = "MACHINE_STATE_TAG";
        internal const string TagProgressCurrent = "MACHINE_PROGRESS_CURRENT_TAG";
        internal const string TagProgressTarget = "MACHINE_PROGRESS_TARGET_TAG";
        internal const string TagLockedWorking = "LOCKED_WORKING_TAG";
        internal const string TagChipLocked = "LOCKED_TAG";
        internal const string TagBrokenMachine = "BROKEN_MACHINE_TAG";
        internal const string TagOwned = "IS_OWNED_TAG";
        internal const string StateReady = "STATE_READY";
        internal const string StateWorking = "STATE_WORKING";

        // ================================================================ 数值
        /// <summary>维修零件基价（台账：25，沿原版枪械零件量级）。</summary>
        internal const long PartValue = 25L;

        /// <summary>故障快照格式版本。认不出的版本一律拒绝复原，绝不猜。</summary>
        internal const int SnapshotVersion = 1;

        /// <summary>随机区间：0..99（含两端）。</summary>
        internal const int RollMin = 0;
        internal const int RollMax = 99;

        /// <summary>有效开工的启动故障率：0..4 / 100。</summary>
        internal const int FaultChancePer100 = 5;
        /// <summary>首试成功率。</summary>
        internal const int BaseChancePer100 = 5;
        /// <summary>每次实扣失败后的加成（百分点）。</summary>
        internal const int ChanceStepPer100 = 5;
        /// <summary>封顶。</summary>
        internal const int ChanceCapPer100 = 100;

        // ================================================================ 概率
        /// <summary>这一抽（0..99）是否命中启动故障：0..4 命中，5 起不命中（界线 4/5）。</summary>
        internal static bool FaultRollHits(int roll0to99)
        {
            return roll0to99 >= RollMin && roll0to99 < FaultChancePer100;
        }

        /// <summary>本次维修成功率（百分点）= min(100, 5 + 5 × 这一代已失败次数)。</summary>
        internal static int RepairChancePer100(int failuresThisGeneration)
        {
            int f = failuresThisGeneration < 0 ? 0 : failuresThisGeneration;
            long chance = BaseChancePer100 + (long)ChanceStepPer100 * f;
            return chance > ChanceCapPer100 ? ChanceCapPer100 : (int)chance;
        }

        /// <summary>这一抽（0..99）是否修好：严格小于成功率。</summary>
        internal static bool RepairRollSucceeds(int roll0to99, int failuresThisGeneration)
        {
            if (roll0to99 < RollMin) return false;
            return roll0to99 < RepairChancePer100(failuresThisGeneration);
        }

        /// <summary>失败后的本代计数（只加不减；封顶后继续抽仍然是 100%）。</summary>
        internal static int FailuresAfterFailure(int failuresThisGeneration)
        {
            int f = failuresThisGeneration < 0 ? 0 : failuresThisGeneration;
            return f >= ChanceCapPer100 ? ChanceCapPer100 : f + 1;
        }

        // ================================================================ 单份扣料
        /// <summary>这一次该「减一」还是「销毁最后一份」。</summary>
        internal enum ConsumePlan
        {
            /// <summary>没有可扣的份数：不扣、不抽、不加重试。</summary>
            None = 0,
            /// <summary>叠放还有多份：SetUnitCount(n-1) 后核数量。</summary>
            Decrement = 1,
            /// <summary>最后一份：Destroy 后还要核拓扑（物件标记 / 容器列表 / 父容器）。</summary>
            DestroyLast = 2,
        }

        internal static ConsumePlan PlanConsume(int unitCount)
        {
            if (unitCount < 1) return ConsumePlan.None;
            return unitCount > 1 ? ConsumePlan.Decrement : ConsumePlan.DestroyLast;
        }

        /// <summary>SetUnitCount 之后的回执：数量确实少了一份。</summary>
        internal static bool DecrementVerified(int before, int after)
        {
            return before >= 2 && after == before - 1;
        }

        // ================================================================ 有效启动世代
        /// <summary>
        /// 一台机器的「本机有效启动世代」。
        ///
        /// 判故障靠的是**有效启动**，不是时间帧：同一代 READY 窗口里宿主把回调跑几次
        /// （同一 tick 的多路回调、异常后的重复进入）都只判一次；只有离开这个窗口
        /// （开工成功转 WORKING、缺料/缺电/受限、已故障、已修复）之后重新 READY，
        /// 才算新的一代，才允许再判一次。
        /// </summary>
        internal sealed class StartWindow
        {
            private bool _open;
            private int _generation;

            internal bool IsOpen { get { return _open; } }
            internal int Generation { get { return _generation; } }

            /// <summary>READY + 配方齐备 + 未故障。返回 true = 本代唯一一次判故障的机会。</summary>
            internal bool EnterReady()
            {
                if (_open) return false;
                _open = true;
                _generation++;
                return true;
            }

            /// <summary>离开 READY 窗口；下一次 READY 是新的一代。</summary>
            internal void Leave()
            {
                _open = false;
            }
        }

        // ================================================================ 故障快照
        /// <summary>
        /// 故障前快照：机器在**出故障那一刻**的可核对事实。
        ///
        /// v1 的启动故障只改本模组自己的私有记录（三个 tag：标记 / 计数 / 快照），
        /// 别的字段一位都没动 —— 所以「恢复」就是把这三个 tag 清回原先的「无」，
        /// 芯片、耗材、进度、锁、身份、公开与真实特征都不需要写回，也因此不可能被写坏。
        /// 快照里另外记下机器当时的 READY 事实，用来在复原前发现**状态迁移冲突**
        /// （例如机器已经被别的途径开成 WORKING），冲突就拒绝，不猜原值。
        /// </summary>
        internal struct RepairSnapshot
        {
            internal int Version;
            internal string MachineId;
            internal string MachineState;
            internal int ProgressCurrent;
            internal bool HasProgressTarget;
            internal int ProgressTarget;
            internal string ChipId;
            internal int BlankCount;
            internal bool ChipWasLocked;
            internal bool MachineWasLocked;
            internal string Touched;
            internal bool SawUnknownKey;
        }

        private const string SnapshotHeader = "arcR1";

        /// <summary>v1 故障实际改动过的字段与它们的旧值（off = 之前没有这条记录）。</summary>
        internal static string BuildTouchedFieldsV1()
        {
            return TagFault + "=off," + TagFaultTry + "=off," + TagFaultSnap + "=off";
        }

        /// <summary>这条「改动字段」记录必须是 v1 认得出来的那一份；认不出就不能安全复原。</summary>
        internal static bool TouchedFieldsAreRestorable(string touched, out string reason)
        {
            reason = null;
            if (string.IsNullOrEmpty(touched))
            {
                reason = "missing-touched";
                return false;
            }
            string[] pairs = touched.Split(',');
            if (pairs.Length != 3)
            {
                reason = "touched-count:" + pairs.Length;
                return false;
            }
            for (int i = 0; i < pairs.Length; i++)
            {
                string pair = pairs[i];
                int eq = pair.IndexOf('=');
                if (eq <= 0) { reason = "touched-token:" + pair; return false; }
                string name = pair.Substring(0, eq);
                string oldValue = pair.Substring(eq + 1);
                if (name != TagFault && name != TagFaultTry && name != TagFaultSnap)
                {
                    reason = "touched-field:" + name;
                    return false;
                }
                if (oldValue != "off")
                {
                    // 只认得「之前没有」这一种旧值。真出现了别的旧值，说明格式比本版本新 —— 不猜。
                    reason = "touched-old:" + name + "=" + oldValue;
                    return false;
                }
            }
            return true;
        }

        /// <summary>把一份快照编成一条可以塞进 tag 字符串的记录。</summary>
        internal static string EncodeSnapshot(RepairSnapshot s)
        {
            StringBuilder sb = new StringBuilder(160);
            sb.Append(SnapshotHeader);
            AppendField(sb, "v", (s.Version <= 0 ? SnapshotVersion : s.Version).ToString());
            AppendField(sb, "machine", s.MachineId);
            AppendField(sb, "mstate", s.MachineState);
            AppendField(sb, "pcur", s.ProgressCurrent.ToString());
            AppendField(sb, "ptarg", s.HasProgressTarget ? s.ProgressTarget.ToString() : "-");
            AppendField(sb, "chip", s.ChipId);
            AppendField(sb, "blanks", s.BlankCount.ToString());
            AppendField(sb, "clock", s.ChipWasLocked ? "1" : "0");
            AppendField(sb, "mlock", s.MachineWasLocked ? "1" : "0");
            AppendField(sb, "fields", s.Touched);
            return sb.ToString();
        }

        /// <summary>解码。任何一处说不清都返回 false（调用方据此拒绝复原，不猜原值）。</summary>
        internal static bool TryDecodeSnapshot(string raw, out RepairSnapshot snapshot, out string reason)
        {
            snapshot = new RepairSnapshot();
            reason = null;
            if (string.IsNullOrEmpty(raw)) { reason = "empty"; return false; }

            string[] parts = raw.Split('|');
            if (parts.Length < 2 || parts[0] != SnapshotHeader) { reason = "bad-header"; return false; }

            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 1; i < parts.Length; i++)
            {
                string token = parts[i];
                if (string.IsNullOrEmpty(token)) { reason = "empty-token"; return false; }
                int eq = token.IndexOf('=');
                if (eq <= 0) { reason = "bad-token:" + token; return false; }
                string key = token.Substring(0, eq);
                string value = Unescape(token.Substring(eq + 1));
                if (!map.ContainsKey(key)) map[key] = value;
            }

            string sVersion;
            if (!map.TryGetValue("v", out sVersion)) { reason = "missing:v"; return false; }
            int version;
            if (!int.TryParse(sVersion, out version)) { reason = "bad-int:v"; return false; }
            if (version != SnapshotVersion) { reason = "unsupported-version:" + version; return false; }

            string machine;
            if (!map.TryGetValue("machine", out machine)) { reason = "missing:machine"; return false; }
            string mstate;
            if (!map.TryGetValue("mstate", out mstate)) { reason = "missing:mstate"; return false; }
            string pcur;
            if (!map.TryGetValue("pcur", out pcur)) { reason = "missing:pcur"; return false; }
            string ptarg;
            if (!map.TryGetValue("ptarg", out ptarg)) { reason = "missing:ptarg"; return false; }
            string chip;
            if (!map.TryGetValue("chip", out chip)) { reason = "missing:chip"; return false; }
            string blanks;
            if (!map.TryGetValue("blanks", out blanks)) { reason = "missing:blanks"; return false; }
            string clock;
            if (!map.TryGetValue("clock", out clock)) { reason = "missing:clock"; return false; }
            string mlock;
            if (!map.TryGetValue("mlock", out mlock)) { reason = "missing:mlock"; return false; }
            string fields;
            if (!map.TryGetValue("fields", out fields)) { reason = "missing:fields"; return false; }

            int progressCurrent, progressTarget, blankCount;
            if (!int.TryParse(pcur, out progressCurrent)) { reason = "bad-int:pcur"; return false; }
            if (!int.TryParse(blanks, out blankCount)) { reason = "bad-int:blanks"; return false; }
            bool hasTarget = !(ptarg == "-");
            progressTarget = 0;
            if (hasTarget && !int.TryParse(ptarg, out progressTarget)) { reason = "bad-int:ptarg"; return false; }

            string fieldsReason;
            if (!TouchedFieldsAreRestorable(fields, out fieldsReason)) { reason = fieldsReason; return false; }

            snapshot.Version = version;
            snapshot.MachineId = machine;
            snapshot.MachineState = mstate;
            snapshot.ProgressCurrent = progressCurrent;
            snapshot.HasProgressTarget = hasTarget;
            snapshot.ProgressTarget = progressTarget;
            snapshot.ChipId = chip ?? "";
            snapshot.BlankCount = blankCount;
            snapshot.ChipWasLocked = clock == "1";
            snapshot.MachineWasLocked = mlock == "1";
            snapshot.Touched = fields;
            snapshot.SawUnknownKey = map.Count > 10;
            return true;
        }

        /// <summary>用真实事实拼一份 v1 快照（版本与「改动字段」由这里统一填）。</summary>
        internal static RepairSnapshot NewSnapshot(string machineId, string machineState, int progressCurrent,
                                                  bool hasProgressTarget, int progressTarget,
                                                  string chipId, int blankCount, bool chipLocked, bool machineLocked)
        {
            RepairSnapshot s = new RepairSnapshot();
            s.Version = SnapshotVersion;
            s.MachineId = machineId ?? "";
            s.MachineState = machineState ?? "";
            s.ProgressCurrent = progressCurrent;
            s.HasProgressTarget = hasProgressTarget;
            s.ProgressTarget = progressTarget;
            s.ChipId = chipId ?? "";
            s.BlankCount = blankCount;
            s.ChipWasLocked = chipLocked;
            s.MachineWasLocked = machineLocked;
            s.Touched = BuildTouchedFieldsV1();
            return s;
        }

        private static void AppendField(StringBuilder sb, string key, string value)
        {
            sb.Append('|').Append(key).Append('=').Append(Escape(value));
        }

        private static string Escape(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            StringBuilder sb = new StringBuilder(value.Length + 8);
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '%': sb.Append("%25"); break;
                    case '|': sb.Append("%7C"); break;
                    case '=': sb.Append("%3D"); break;
                    case ',': sb.Append("%2C"); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }

        private static string Unescape(string value)
        {
            if (string.IsNullOrEmpty(value) || value.IndexOf('%') < 0) return value ?? "";
            StringBuilder sb = new StringBuilder(value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (c == '%' && i + 2 < value.Length)
                {
                    string hex = value.Substring(i + 1, 2);
                    if (hex == "25") { sb.Append('%'); i += 2; continue; }
                    if (hex == "7C") { sb.Append('|'); i += 2; continue; }
                    if (hex == "3D") { sb.Append('='); i += 2; continue; }
                    if (hex == "2C") { sb.Append(','); i += 2; continue; }
                }
                sb.Append(c);
            }
            return sb.ToString();
        }

        // ================================================================ 提交准入
        /// <summary>拒绝原因（顺序即判定顺序，日志/测试都用这一份码）。</summary>
        internal enum RepairRefusal
        {
            None = 0,
            /// <summary>同一个动作正在结算（重入），不重复扣、不重复抽。</summary>
            AlreadyInFlight = 1,
            NotOurPart = 2,
            PartGone = 3,
            PartNotOwned = 4,
            PartEmpty = 5,
            NotOurMachine = 6,
            MachineGone = 7,
            MachineNotOwned = 8,
            WrongWorld = 9,
            NoFault = 10,
            FaultVersionUnsupported = 11,
            FaultRecordCorrupt = 12,
            MachineBroken = 13,
            MachineLocked = 14,
            MachineBusy = 15,
            MachineStateConflict = 16,
            FaultGenerationChanged = 17,
        }

        internal static string Describe(RepairRefusal refusal)
        {
            switch (refusal)
            {
                case RepairRefusal.None: return "ok";
                case RepairRefusal.AlreadyInFlight: return "already-in-flight";
                case RepairRefusal.NotOurPart: return "not-our-part";
                case RepairRefusal.PartGone: return "part-gone";
                case RepairRefusal.PartNotOwned: return "part-not-owned";
                case RepairRefusal.PartEmpty: return "part-empty";
                case RepairRefusal.NotOurMachine: return "not-our-machine";
                case RepairRefusal.MachineGone: return "machine-gone";
                case RepairRefusal.MachineNotOwned: return "machine-not-owned";
                case RepairRefusal.WrongWorld: return "wrong-world";
                case RepairRefusal.NoFault: return "no-fault";
                case RepairRefusal.FaultVersionUnsupported: return "fault-version-unsupported";
                case RepairRefusal.FaultRecordCorrupt: return "fault-record-corrupt";
                case RepairRefusal.MachineBroken: return "machine-broken";
                case RepairRefusal.MachineLocked: return "machine-locked";
                case RepairRefusal.MachineBusy: return "machine-busy";
                case RepairRefusal.MachineStateConflict: return "machine-state-conflict";
                case RepairRefusal.FaultGenerationChanged: return "fault-generation-changed";
                default: return "unknown";
            }
        }

        /// <summary>提交时看到的全部事实（宿主层读，策略层判）。</summary>
        internal struct RepairFacts
        {
            // 耗材
            internal bool InFlight;
            internal string PartId;
            internal bool PartAlive;
            internal bool PartOwned;
            internal int PartUnits;
            // 目标机器
            internal string MachineId;
            internal bool MachineIsBurner;
            internal bool MachineAlive;
            internal bool MachineOwned;
            // 世界与故障代次
            internal bool SameWorld;
            internal bool FaultMarker;
            internal int FaultVersion;
            internal int FaultGeneration;
            internal int ExpectedGeneration;
            internal int FaultFailures;
            // 故障快照
            internal bool HasSnapshot;
            internal bool SnapshotValid;
            internal RepairSnapshot Snapshot;
            // 机器当前状态
            internal bool MachineBroken;
            internal bool MachineLocked;
            internal string MachineState;
            internal int ProgressCurrent;
        }

        /// <summary>
        /// 一次有效动作的准入。返回 <see cref="RepairRefusal.None"/> 才允许扣料。
        ///
        /// 这里**不读随机、不写任何东西**：悬停只判断，提交前的那一次核对也走同一条路径。
        /// </summary>
        internal static RepairRefusal Judge(RepairFacts f)
        {
            if (f.InFlight) return RepairRefusal.AlreadyInFlight;

            if (!string.Equals(f.PartId, IdPart, StringComparison.Ordinal)) return RepairRefusal.NotOurPart;
            if (!f.PartAlive) return RepairRefusal.PartGone;
            if (!f.PartOwned) return RepairRefusal.PartNotOwned;
            if (f.PartUnits < 1) return RepairRefusal.PartEmpty;

            if (!string.Equals(f.MachineId, IdBurner, StringComparison.Ordinal) || !f.MachineIsBurner)
                return RepairRefusal.NotOurMachine;
            if (!f.MachineAlive) return RepairRefusal.MachineGone;
            if (!f.MachineOwned) return RepairRefusal.MachineNotOwned;

            if (!f.SameWorld) return RepairRefusal.WrongWorld;

            if (!f.FaultMarker) return RepairRefusal.NoFault;
            if (f.FaultGeneration != f.ExpectedGeneration) return RepairRefusal.FaultGenerationChanged;
            if (f.FaultVersion != SnapshotVersion) return RepairRefusal.FaultVersionUnsupported;
            if (!f.HasSnapshot || !f.SnapshotValid) return RepairRefusal.FaultRecordCorrupt;
            if (!string.Equals(f.Snapshot.MachineId, IdBurner, StringComparison.Ordinal))
                return RepairRefusal.FaultRecordCorrupt;
            if (!string.Equals(f.Snapshot.MachineState, StateReady, StringComparison.Ordinal))
                return RepairRefusal.FaultRecordCorrupt;

            string ignored;
            if (!TouchedFieldsAreRestorable(f.Snapshot.Touched, out ignored))
                return RepairRefusal.FaultRecordCorrupt;

            // 机器自身状态：坏机 / 锁模块 / 正在做别的作业 / 状态与快照对不上，一律先拒绝。
            if (f.MachineBroken) return RepairRefusal.MachineBroken;
            if (f.MachineLocked) return RepairRefusal.MachineLocked;
            if (string.Equals(f.MachineState, StateWorking, StringComparison.Ordinal))
                return RepairRefusal.MachineBusy;
            if (!string.Equals(f.MachineState, StateReady, StringComparison.Ordinal))
                return RepairRefusal.MachineStateConflict;
            if (f.ProgressCurrent != f.Snapshot.ProgressCurrent)
                return RepairRefusal.MachineStateConflict;

            return RepairRefusal.None;
        }

        /// <summary>写回之前再核一次：代次没变才算还是同一笔故障。</summary>
        internal static bool GenerationStillSame(int expected, int current)
        {
            return expected == current;
        }

        /// <summary>哪些拒绝要用「没有可用的故障记录」那一句提示（其余只写日志）。</summary>
        internal static bool ShouldTellPlayer(RepairRefusal refusal)
        {
            switch (refusal)
            {
                case RepairRefusal.NoFault:
                case RepairRefusal.FaultVersionUnsupported:
                case RepairRefusal.FaultRecordCorrupt:
                case RepairRefusal.MachineBroken:
                case RepairRefusal.MachineLocked:
                case RepairRefusal.MachineBusy:
                case RepairRefusal.MachineStateConflict:
                case RepairRefusal.FaultGenerationChanged:
                    return true;
                default:
                    return false;
            }
        }
    }
}
