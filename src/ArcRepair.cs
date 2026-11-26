#if !ARCADE_PURE_POLICY
using System;
using System.Collections.Generic;
using HarmonyLib;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 第三批「概率维修」的**宿主层**：专用维修零件、机器上的故障记录读写、
    /// 有效开工的那一次判故障、以及拖到目标上的提交与结算。
    ///
    /// 三条铁律（全部来自本批交接与开发默认 ③）：
    ///
    ///  1. **故障要有来处。** 只在「玩家正当持有的 <c>arc_burner</c> + 合格芯片 + 指定用料 +
    ///     供电 + 真实 READY，且所有闸门都过了、马上就要进第一个耗料/锁件/扣电/推进副作用」
    ///     的那一点上判一次 <c>0..4 / 100</c>。查询、缺料、缺电、受限、WORKING、坏机、
    ///     重复回调一律不抽。判到故障就**什么都不做**：不耗料、不锁件、不扣电、不推进、
    ///     不写作业字段，只写一份私有的、版本化的、affirmative 的故障记录。
    ///
    ///  2. **记录跟着物件走。** 故障标记 / 代次 / 这一代失败次数 / 故障前快照全部挂在
    ///     机器物件自身的 <c>state</c> 上 —— 那正是宿主存读档真正序列化的那一层
    ///     （<c>SaveManager.EncodeNode</c> 写 <c>GameItem.state</c>，读档时整份写回），
    ///     所以不需要外部状态文件，也不会串档；旧档没有这条记录就是「没故障」，照常开工。
    ///
    ///  3. **结算只认实扣。** 一次有效动作只扣一份，扣完核数量/拓扑；扣成功之后才**只抽一次**
    ///     <c>0..99</c>。失败保留故障、只把这一代的下一次机会抬高；成功清掉这一代记录。
    ///     异常与重入都有明确落点，不补扣、不重掷、不返还未核实的耗材。
    ///
    /// 悬停（`MayTarget` / `CanTarget` / 拖用提示）只做只读判断：不分配 id、不写档、不读随机。
    /// </summary>
    internal static class ArcRepair
    {
        internal const string IdPart = ArcRepairPolicy.IdPart;

        /// <summary>开发期占位图标：直接借游戏现有的材料图（原版枪械零件），不改原图/旧图字节。</summary>
        internal const string SpriteAtlas = "Items/items_material";
        internal const string SpriteName = "gun_part";

        private const string SoundAttempt = "modding1";

        // ================================================================ 注册
        private static bool _hooked;
        private static ModItemDirectory _liveDir;

        internal static void Register()
        {
            try
            {
                if (!_hooked)
                {
                    ModHook.OnModItemDirectoryInit += OnDirectoryInit;
                    _hooked = true;
                }
                RegisterIntoLive();
            }
            catch (Exception e) { ArcLog.Error("ArcRepair.Register failed", e); }
        }

        private static void OnDirectoryInit(ModItemDirectory dir)
        {
            _liveDir = dir;
            try { RegisterEntries(dir); }
            catch (Exception e) { ArcLog.Error("ArcRepair.OnDirectoryInit failed", e); }
        }

        internal static void RegisterIntoLive()
        {
            ModItemDirectory dir = _liveDir;
            if (dir == null)
            {
                try { dir = UnityEngine.Object.FindObjectOfType<ModItemDirectory>(); }
                catch { }
            }
            if (dir == null) { ArcLog.Info("ArcRepair: ModItemDirectory 尚未就绪"); return; }
            _liveDir = dir;
            RegisterEntries(dir);
            ArcLog.Info("repair part registered: " + IdPart);
        }

        internal static void RegisterEntries(ItemDirectory dir)
        {
            // dir 允许为 null：工厂本身记在 ArcRegistry 里，引擎目录表坏了也能造出来。
            ArcRegistry.Add(dir, IdPart, CreateRepairPart);
        }

        // ================================================================ 专用维修零件
        /// <summary>
        /// 注册「维修零件」：原版 <c>gun_part</c> 的同款形态 —— MATERIAL 类型、
        /// <c>Items/items_material</c> 图集里的现成材料图标、基价 25，
        /// 用原版那套 <c>mayThisTargetItemFunc / canThisTargetItemFunc / onThisTargetItemFunc</c>
        /// 挂到目标交互上（和"废金属修反应堆"、"枪械零件修枪"是同一条机制）。
        /// </summary>
        private static GameItem CreateRepairPart()
        {
            GameItem item = ItemDirectory.CreateEmptyItem(IdPart);
            try { item.SetSpriteAndShape(SpriteAtlas, SpriteName); }
            catch (Exception e) { ArcLog.Warn("repair part placeholder sprite failed: " + e.Message); }

            item.name = ArcRepairTexts.PartName;
            item.shortDescription = "";
            item.flavorText = "";
            item.unitValue = ArcRepairPolicy.PartValue;
            ArcTypes.Set(item, ArcTypes.Material);

            // 私有标记：宿主贴图（不是本模组贴图）的产物也要能被 ArcItemFactoryPatch 认回自己，
            // 否则每次 DirectoryMaster.Item 都会把它当"引擎给的空白占位"再重造一件。
            try { item.EnableTag(ArcRepairPolicy.TagModItem); } catch { }

            // 同 id 才能叠放：叠放的那条路径（减一 / 最后一份销毁）必须在代码里成立，
            // 万一宿主某个容器允许堆叠，也不会把整摞一次吞掉。
            item.mayStackItemFunc = (GameItem self, GameItem other) =>
            {
                try { return self != null && other != null && other.identifier == IdPart; }
                catch { return false; }
            };

            item.mayThisTargetItemFunc = (GameItem s, GameItem t) => MayRepairTarget(s, t);
            item.canThisTargetItemFunc = (GameItem s, GameItem t) => MayRepairTarget(s, t);
            item.onThisTargetItemFunc = (GameItem s, GameItem t) => OnRepairTarget(s, t);
            return item;
        }

        // ================================================================ 进程内状态
        /// <summary>换档/读档世代：跨档的动作票作废。</summary>
        private static int _worldGen;
        /// <summary>每台机器的有效启动世代（只活在本进程，不进存档）。</summary>
        private static readonly Dictionary<GameItem, ArcRepairPolicy.StartWindow> _windows =
            new Dictionary<GameItem, ArcRepairPolicy.StartWindow>();
        /// <summary>正在结算的动作（同一动作重入不重复）。</summary>
        private static readonly List<ActionTicket> _inFlight = new List<ActionTicket>();

        private sealed class ActionTicket
        {
            internal GameItem Part;
            internal GameItem Machine;
            internal int WorldGen;
            internal int FaultGeneration;
        }

        internal static void OnWorldLoaded()
        {
            _worldGen++;
            _windows.Clear();
            _inFlight.Clear();
        }

        /// <summary>
        /// 随机入口。生产路径就是 <c>RNG.GetRandomInt(0, 99)</c> —— 和原版同一个随机源、同一次抽取。
        /// 单独抽成字段只是为了让**脱离 Unity 的桥接回归**能在不触发 <c>UnityEngine.Random</c>
        /// 原生调用的前提下，把扣料 / 判定 / 写回 / 提示这条真实路径整条跑一遍
        /// （交付 006 的落位探针也是同一种做法）。生产代码从不改写它。
        /// </summary>
        internal static Func<int, int, int> RollSource = (minInclusive, maxInclusive) => RNG.GetRandomInt(minInclusive, maxInclusive);

        private static int RollOnce()
        {
            Func<int, int, int> roll = RollSource;
            int value = roll == null ? ArcRepairPolicy.RollMax : roll(ArcRepairPolicy.RollMin, ArcRepairPolicy.RollMax);
            if (value < ArcRepairPolicy.RollMin) value = ArcRepairPolicy.RollMin;
            if (value > ArcRepairPolicy.RollMax) value = ArcRepairPolicy.RollMax;
            return value;
        }

        // ================================================================ 故障记录（机器物件自身 state）
        internal struct MachineFault
        {
            internal bool Marker;
            internal int Version;
            internal int Generation;
            internal int Failures;
            internal bool HasSnapshot;
            internal bool SnapshotValid;
            internal ArcRepairPolicy.RepairSnapshot Snapshot;
            internal string Reason;
        }

        internal static MachineFault ReadFault(GameItem machine)
        {
            MachineFault f = new MachineFault();
            f.Marker = TagEnabled(machine, ArcRepairPolicy.TagFault);
            f.Version = TagInt(machine, ArcRepairPolicy.TagFault);
            f.Generation = TagInt(machine, ArcRepairPolicy.TagFaultGen);
            f.Failures = TagInt(machine, ArcRepairPolicy.TagFaultTry);
            if (f.Failures < 0) f.Failures = 0;

            string raw = TagString(machine, ArcRepairPolicy.TagFaultSnap);
            f.HasSnapshot = !string.IsNullOrEmpty(raw);
            if (!f.HasSnapshot) { f.Reason = "missing-snapshot"; return f; }

            ArcRepairPolicy.RepairSnapshot snap;
            string reason;
            f.SnapshotValid = ArcRepairPolicy.TryDecodeSnapshot(raw, out snap, out reason);
            f.Snapshot = snap;
            f.Reason = reason;
            return f;
        }

        /// <summary>
        /// 记一份故障：先写数据、读回核实，**最后**才竖 affirmative 的阻挡标记。
        ///
        /// 任何一步写不进去就整份撤回（什么都不留）并返回 false —— 调用方据此照常开工。
        /// 这是刻意的降级方向：宁可这一次没有故障，也绝不留下一个"永远修不好"的机器。
        /// </summary>
        internal static bool TryRaiseStartFault(GameItem machine, GameItem chip, List<GameItem> provided)
        {
            if (machine == null) return false;

            ArcRepairPolicy.RepairSnapshot snap = BuildSnapshot(machine, chip, provided);
            string encoded = ArcRepairPolicy.EncodeSnapshot(snap);
            int generation = TagInt(machine, ArcRepairPolicy.TagFaultGen) + 1;

            // 第一步：先写数据（快照 / 代次 / 本代计数），写完读回核实。
            WriteTag(machine, ArcRepairPolicy.TagFaultSnap, s => s.Enable().SetString(encoded));
            WriteTag(machine, ArcRepairPolicy.TagFaultGen, s => s.Enable().SetInt(generation));
            WriteTag(machine, ArcRepairPolicy.TagFaultTry, s => s.Enable().SetInt(0));

            if (TagString(machine, ArcRepairPolicy.TagFaultSnap) != encoded
                || TagInt(machine, ArcRepairPolicy.TagFaultGen) != generation
                || TagInt(machine, ArcRepairPolicy.TagFaultTry) != 0)
            {
                ArcLog.Warn("repair fault record did not read back; rolled back instead of leaving half a record");
                ClearFault(machine);
                return false;
            }

            // 第二步：先把 affirmative 的阻挡标记竖起来（数据已经写实、读回核实过了）。
            WriteTag(machine, ArcRepairPolicy.TagFault,
                     s => s.Enable().SetInt(ArcRepairPolicy.SnapshotVersion));

            if (!TagEnabled(machine, ArcRepairPolicy.TagFault)
                || TagInt(machine, ArcRepairPolicy.TagFault) != ArcRepairPolicy.SnapshotVersion)
            {
                ArcLog.Warn("repair fault marker did not read back; rolled back");
                ClearFault(machine);
                return false;
            }

            ArcLog.Info("repair fault recorded: gen=" + generation + " snapshot=" + encoded);
            return true;
        }

        /// <summary>
        /// 清掉故障记录（复原）。只清本模组自己写的那三条：
        /// 标记、这一代计数、快照；代次 tag 只增不还原（还原它会让旧动作命中新故障）。
        /// 清完读回核实。
        /// </summary>
        internal static bool ClearFault(GameItem machine)
        {
            if (machine == null) return false;
            // 三条都尝试清（写失败只记日志），最后统一读回核实。
            WriteTag(machine, ArcRepairPolicy.TagFault, s => s.Disable().Reset());
            WriteTag(machine, ArcRepairPolicy.TagFaultTry, s => s.Disable().Reset());
            WriteTag(machine, ArcRepairPolicy.TagFaultSnap, s => s.Disable().Reset());

            bool markerGone = !TagEnabled(machine, ArcRepairPolicy.TagFault);
            bool tryGone = !TagEnabled(machine, ArcRepairPolicy.TagFaultTry) && TagInt(machine, ArcRepairPolicy.TagFaultTry) == 0;
            bool snapGone = !TagEnabled(machine, ArcRepairPolicy.TagFaultSnap) && string.IsNullOrEmpty(TagString(machine, ArcRepairPolicy.TagFaultSnap));
            if (markerGone && tryGone && snapGone) return true;

            ArcLog.Warn("repair fault clear did not verify: marker=" + markerGone + " try=" + tryGone + " snap=" + snapGone);
            return false;
        }

        /// <summary>这一代失败次数写回（只加不减），读回核实。</summary>
        private static bool BumpFailures(GameItem machine, int failures)
        {
            WriteTag(machine, ArcRepairPolicy.TagFaultTry, s => s.Enable().SetInt(failures));
            int back = TagInt(machine, ArcRepairPolicy.TagFaultTry);
            if (back == failures) return true;
            ArcLog.Warn("repair failure counter did not read back (" + back + " != " + failures + ")");
            return false;
        }

        private static ArcRepairPolicy.RepairSnapshot BuildSnapshot(GameItem machine, GameItem chip, List<GameItem> provided)
        {
            int progressCurrent = TagInt(machine, ArcRepairPolicy.TagProgressCurrent);
            bool hasTarget = TagEnabled(machine, ArcRepairPolicy.TagProgressTarget);
            int progressTarget = hasTarget ? TagInt(machine, ArcRepairPolicy.TagProgressTarget) : 0;
            return ArcRepairPolicy.NewSnapshot(
                SafeId(machine),
                TagString(machine, ArcRepairPolicy.TagMachineState),
                progressCurrent,
                hasTarget,
                progressTarget,
                SafeId(chip),
                CountOf(provided, ArcDiscs.IdBlank),
                TagEnabled(chip, ArcRepairPolicy.TagChipLocked),
                TagEnabled(machine, ArcRepairPolicy.TagLockedWorking));
        }

        // ================================================================ 有效开工的那一次判故障
        /// <summary>
        /// 开工闸门。<see cref="ArcMachines"/> 的 READY 分支在**所有**副作用之前调用它。
        ///
        /// 返回 null = 可以开工（没有故障 / 本代已经判过 / 记录写不进去降级放行）；
        /// 返回原因码 = 这一次不能开工（已有故障，或刚刚判到一次新故障）。
        /// </summary>
        internal static string StartGate(GameItem machine, GameItem chip, List<GameItem> provided)
        {
            if (!IsBurner(machine)) return null;

            // 只认玩家**正经持有**的刻录机：寄售 / 未结账 / 套在别人货里的机器不判故障
            // （读不到也按"不持有"处理 —— 宁可这一次没有故障，也不给不归自己的货写记录）。
            if (!GeneralHelper.IsItemEffectivelyOwned(machine))
            {
                LeaveReadyWindow(machine);
                return null;
            }

            // 原版坏机：它自己就停在原地，这里既不抽也不拦。
            if (TagEnabled(machine, ArcRepairPolicy.TagBrokenMachine))
            {
                LeaveReadyWindow(machine);
                return null;
            }

            MachineFault fault = ReadFault(machine);
            if (fault.Marker)
            {
                // 已有故障：一个有效启动世代里不会再抽。版本/记录坏了同样挡住开工，
                // 但维修那边会按「记录不可用」拒绝结算 —— 不猜、不造、不放行。
                LeaveReadyWindow(machine);
                return fault.Version == ArcRepairPolicy.SnapshotVersion
                    ? "fault-active"
                    : "fault-version-" + fault.Version + (fault.SnapshotValid ? "" : ":" + (fault.Reason ?? "bad"));
            }

            ArcRepairPolicy.StartWindow window = WindowOf(machine);
            if (window == null) return null;
            if (!window.EnterReady()) return null;      // 同一有效启动世代：不重复抽

            int roll = RollOnce();
            if (!ArcRepairPolicy.FaultRollHits(roll)) return null;

            if (TryRaiseStartFault(machine, chip, provided))
            {
                // 该次不耗料 / 不锁件 / 不扣电 / 不推进：调用方看到非 null 直接返回。
                return "fault-raised";
            }
            ArcLog.Warn("burner startup fault not recorded (roll=" + roll + "); the start proceeds without a fault");
            return null;
        }

        /// <summary>离开 READY 窗口：下一次 READY 才算新的一代（缺料/缺电/受限/WORKING/已故障/已修复都走这里）。</summary>
        internal static void LeaveReadyWindow(GameItem machine)
        {
            ArcRepairPolicy.StartWindow window = WindowOf(machine);
            if (window == null) return;
            window.Leave();
        }

        private static ArcRepairPolicy.StartWindow WindowOf(GameItem machine)
        {
            if (machine == null) return null;
            TrimWindows();
            ArcRepairPolicy.StartWindow window;
            if (_windows.TryGetValue(machine, out window) && window != null) return window;
            window = new ArcRepairPolicy.StartWindow();
            _windows[machine] = window;
            return window;
        }

        /// <summary>
        /// 收掉已经不在世界里的机器条目（换档时整份清空，见 <see cref="OnWorldLoaded"/>；
        /// 这里只处理"机器被拆/被销毁但对象还在进程里"的残留）。
        /// </summary>
        private static void TrimWindows()
        {
            if (_windows.Count < 8) return;
            List<GameItem> dead = null;
            foreach (KeyValuePair<GameItem, ArcRepairPolicy.StartWindow> pair in _windows)
            {
                if (!IsStale(pair.Key))
                    continue;
                if (dead == null) dead = new List<GameItem>();
                dead.Add(pair.Key);
            }
            if (dead == null) return;
            for (int i = 0; i < dead.Count; i++) _windows.Remove(dead[i]);
        }

        private static bool IsStale(GameItem machine)
        {
            if (machine == null) return true;
            GameItemElement element = machine as GameItemElement;
            if (element == null) return false;
            try { return element.IsDestroyed(); } catch { return true; }
        }

        // ================================================================ 只读判定（悬停 / 目标回调）
        internal static bool IsRepairPart(GameItem item)
        {
            try { return item != null && item.identifier == IdPart; } catch { return false; }
        }

        internal static bool IsBurner(GameItem item)
        {
            try { return item != null && (item.identifier == ArcMachines.IdBurner || item.IsTag(ArcMachines.TagBurner)); }
            catch { return false; }
        }

        /// <summary>结构上就是「我们的零件 → 我们的刻录机」这一对（拖用提示用；不碰所有权与状态）。</summary>
        internal static bool IsRepairPair(GameItem part, GameItem machine)
        {
            return IsRepairPart(part) && IsBurner(machine) && Alive(part) && Alive(machine);
        }

        /// <summary>
        /// 拖到目标上时宿主反复问的 may / can。**只读**：不分配 id、不写档、不读随机。
        /// 判据只到「精确 id + 双方都是玩家正当持有 + 都还活着」；
        /// 有没有故障、机器忙不忙放到提交时判，这样没故障时也能给出「未使用材料」的明确提示。
        /// </summary>
        internal static bool MayRepairTarget(GameItem part, GameItem machine)
        {
            try
            {
                if (!IsRepairPair(part, machine)) return false;
                if (!GeneralHelper.IsItemOwned(part)) return false;
                return GeneralHelper.IsItemEffectivelyOwned(machine);
            }
            catch { return false; }
        }

        // ================================================================ 提交与结算
        /// <summary>目标回调（拖拽 / 点选 / 多选三条入口最终都到这里）。</summary>
        internal static void OnRepairTarget(GameItem part, GameItem machine)
        {
            string outcome;
            try { outcome = TryRepair(part, machine); }
            catch (Exception e)
            {
                ArcLog.Error("repair settlement threw (no refund, no re-roll)", e);
                outcome = "threw";
            }
            ArcLog.Info("repair action: " + outcome
                        + " part=" + (SafeId(part) ?? "?") + " target=" + (SafeId(machine) ?? "?"));
        }

        /// <summary>
        /// 一次动作的完整结算：准入 → 锁动作 → 扣一份（核回执）→ 只抽一次 → 写回 → 提示。
        ///
        /// 每一步的落点都是明确的：
        ///   · 准入不过：不扣、不抽、不加重试（只提示）；
        ///   · 扣不动/扣了核不实：**不再抽、不写回、不退款**（耗材算玩家已付，绝不二次扣）；
        ///   · 抽完之后代次变了 / 目标状态变了：不补扣、不重掷，照样把结论写在那次已扣的那一代上；
        ///   · 写回失败：故障记录原地保留，只写日志（下次合法动作再正常结算，不会叠扣）。
        /// </summary>
        internal static string TryRepair(GameItem part, GameItem machine)
        {
            if (!IsRepairPair(part, machine)) return "refused:not-a-pair";
            if (InFlight(part, machine)) return "refused:already-in-flight";

            int expectedGeneration = TagInt(machine, ArcRepairPolicy.TagFaultGen);
            ActionTicket ticket = EnterFlight(part, machine, expectedGeneration);
            try
            {
                ArcRepairPolicy.RepairFacts facts = ReadFacts(part, machine, expectedGeneration, false);
                ArcRepairPolicy.RepairRefusal refusal = ArcRepairPolicy.Judge(facts);
                if (refusal != ArcRepairPolicy.RepairRefusal.None)
                {
                    if (ArcRepairPolicy.ShouldTellPlayer(refusal))
                        Notify(ArcRepairTexts.RefusedNoUsableFault);
                    return "refused:" + ArcRepairPolicy.Describe(refusal);
                }

                int before = UnitCount(part);
                ArcRepairPolicy.ConsumePlan plan = ArcRepairPolicy.PlanConsume(before);
                if (plan == ArcRepairPolicy.ConsumePlan.None) return "refused:" + ArcRepairPolicy.Describe(ArcRepairPolicy.RepairRefusal.PartEmpty);

                GameInventory container = ParentOf(part);
                string detail;
                if (!ConsumeOnePart(part, before, plan, container, out detail))
                {
                    // 扣了但核不实（或者根本没扣）：不抽、不写回、不退款。
                    ArcLog.Error("repair part consumption not verified (" + detail + "); no roll, no write-back, no refund");
                    return "consume-unverified:" + detail;
                }

                // 到这里才允许抽，而且只抽这一次。
                int roll = RollOnce();
                bool restored = ArcRepairPolicy.RepairRollSucceeds(roll, facts.FaultFailures);
                int chance = ArcRepairPolicy.RepairChancePer100(facts.FaultFailures);

                // 写回前再核：还是同一笔故障吗？世界换了吗？
                int nowGeneration = TagInt(machine, ArcRepairPolicy.TagFaultGen);
                if (ticket.WorldGen != _worldGen
                    || !ArcRepairPolicy.GenerationStillSame(expectedGeneration, nowGeneration))
                {
                    ArcLog.Warn("repair settled on a stale ticket (world/gen changed) — no extra consumption, no re-roll");
                    return "stale:" + nowGeneration + "/" + expectedGeneration;
                }

                if (restored)
                {
                    bool cleared = ClearFault(machine);
                    if (!cleared)
                    {
                        // 写回没核实：**绝不**告诉玩家"故障已排除"。记录原地留着，下次合法动作再正常结算。
                        ArcLog.Error("repair roll succeeded but the fault record did not clear; "
                                     + "no success message, no sound (the record is left exactly as it is)");
                        return "restored-but-record-kept";
                    }
                    LeaveReadyWindow(machine);
                    PlaySound();
                    Notify(ArcRepairTexts.AttemptSucceeded);
                    ArcLog.Info("repair success: gen=" + expectedGeneration + " roll=" + roll
                                + " chance=" + chance + "% (fault record cleared, pre-fault state restored)");
                    return "restored";
                }

                int nextFailures = ArcRepairPolicy.FailuresAfterFailure(facts.FaultFailures);
                bool bumped = BumpFailures(machine, nextFailures);
                PlaySound();
                Notify(ArcRepairTexts.AttemptFailed);
                ArcLog.Info("repair failed: gen=" + expectedGeneration + " roll=" + roll
                            + " chance=" + chance + "% -> next chance "
                            + ArcRepairPolicy.RepairChancePer100(nextFailures) + "%"
                            + (bumped ? "" : " (counter write did not verify)"));
                return bumped ? "failed" : "failed-counter-unverified";
            }
            finally
            {
                ExitFlight(ticket);
            }
        }

        private static ArcRepairPolicy.RepairFacts ReadFacts(GameItem part, GameItem machine, int expectedGeneration, bool inFlight)
        {
            MachineFault fault = ReadFault(machine);
            ArcRepairPolicy.RepairFacts f = new ArcRepairPolicy.RepairFacts();
            f.InFlight = inFlight;
            f.PartId = SafeId(part);
            f.PartAlive = Alive(part);
            f.PartOwned = TagEnabled(part, ArcRepairPolicy.TagOwned);
            f.PartUnits = UnitCount(part);
            f.MachineId = SafeId(machine);
            f.MachineIsBurner = IsBurner(machine);
            f.MachineAlive = Alive(machine);
            f.MachineOwned = TagEnabled(machine, ArcRepairPolicy.TagOwned);
            f.SameWorld = StoreIsLive();
            f.FaultMarker = fault.Marker;
            f.FaultVersion = fault.Version;
            f.FaultGeneration = fault.Generation;
            f.ExpectedGeneration = expectedGeneration;
            f.FaultFailures = fault.Failures;
            f.HasSnapshot = fault.HasSnapshot;
            f.SnapshotValid = fault.SnapshotValid;
            f.Snapshot = fault.Snapshot;
            f.MachineBroken = TagEnabled(machine, ArcRepairPolicy.TagBrokenMachine);
            f.MachineLocked = TagEnabled(machine, ArcRepairPolicy.TagLockedWorking);
            f.MachineState = TagString(machine, ArcRepairPolicy.TagMachineState);
            f.ProgressCurrent = TagInt(machine, ArcRepairPolicy.TagProgressCurrent);
            return f;
        }

        /// <summary>扣一份：叠放减一 / 最后一份销毁。返回 true 才算**核实的实扣**。</summary>
        private static bool ConsumeOnePart(GameItem part, int before, ArcRepairPolicy.ConsumePlan plan,
                                           GameInventory container, out string detail)
        {
            detail = null;
            if (part == null) { detail = "no-part"; return false; }

            if (plan == ArcRepairPolicy.ConsumePlan.Decrement)
            {
                try { part.SetUnitCount(before - 1); }
                catch (Exception e) { ArcLog.Warn("repair part SetUnitCount threw: " + e.Message); }
                int after = UnitCount(part);
                if (ArcRepairPolicy.DecrementVerified(before, after)) return true;
                detail = "decrement " + before + "->" + after;
                return false;
            }

            if (plan == ArcRepairPolicy.ConsumePlan.DestroyLast)
            {
                try { part.Destroy(); }
                catch (Exception e) { ArcLog.Warn("repair part Destroy threw: " + e.Message); }
                bool flag = DestroyedFlag(part);
                bool detached = ParentOf(part) == null;
                bool listed = ContainerLists(container, part);
                // 只有**拓扑真的变了**才算实扣：原生 Destroy 会先立 destroyed 标记、再 Expel，
                // 中间抛错就会留下"标记为真但还挂在容器里"的东西 —— 那种情况货其实还在，
                // 不能算扣掉（否则等于白送一份）。所以标记只进日志，判据看拓扑。
                if (detached && !listed) return true;
                detail = "destroy flag=" + flag + " parent=" + (!detached) + " stillListed=" + listed;
                return false;
            }

            detail = "no-units";
            return false;
        }

        // ---------------------------------------------------------------- 动作票
        private static bool InFlight(GameItem part, GameItem machine)
        {
            // 同一次动作的重入可能同时复用同一份零件（宿主 SetUnitCount / Destroy 的回调会重进 Target）
            // 或同一台机器：零件或目标**任一相同**就按同一个动作拒掉。
            // 玩家真正的新动作一定发生在上一次 finally 退出之后，所以不会被误吃。
            for (int i = 0; i < _inFlight.Count; i++)
            {
                ActionTicket t = _inFlight[i];
                if (t == null) continue;
                if (ReferenceEquals(t.Part, part) || ReferenceEquals(t.Machine, machine)) return true;
            }
            return false;
        }

        private static ActionTicket EnterFlight(GameItem part, GameItem machine, int generation)
        {
            ActionTicket t = new ActionTicket();
            t.Part = part;
            t.Machine = machine;
            t.WorldGen = _worldGen;
            t.FaultGeneration = generation;
            _inFlight.Add(t);
            return t;
        }

        private static void ExitFlight(ActionTicket ticket)
        {
            if (ticket == null) return;
            _inFlight.Remove(ticket);
        }

        // ---------------------------------------------------------------- 反馈（一律在结算之后）
        private static void Notify(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            try
            {
                if (StoreUIManager.Instance != null) StoreUIManager.Instance.Notify(message);
            }
            catch (Exception e) { ArcLog.Warn("repair notify failed: " + e.Message); }
        }

        private static void PlaySound()
        {
            // Exists 是纯字段判断；Instance 在没人建过时会自己去 new 一个 GameObject。
            try
            {
                if (AudioManager.Exists) AudioManager.Instance.Play3(SoundAttempt);
            }
            catch { }
        }

        // ================================================================ 安全读取
        private static string SafeId(GameItem item)
        {
            try { return item == null ? null : item.identifier; } catch { return null; }
        }

        private static bool Alive(GameItem item)
        {
            if (item == null) return false;
            GameItemElement element = item as GameItemElement;
            if (element == null) return true;
            try { return !element.IsDestroyed(); } catch { return false; }
        }

        private static bool DestroyedFlag(GameItem item)
        {
            GameItemElement element = item as GameItemElement;
            if (element == null) return false;
            try { return element.IsDestroyed(); } catch { return false; }
        }

        private static int UnitCount(GameItem item)
        {
            try { return item == null ? 0 : item.unitCount; } catch { return 0; }
        }

        private static GameInventory ParentOf(GameItem item)
        {
            try { return item == null ? null : item.parentInventory; } catch { return null; }
        }

        private static bool ContainerLists(GameInventory container, GameItem item)
        {
            if (container == null || item == null) return false;
            try
            {
                List<GameItem> children = container.childItems;
                if (children == null) return false;
                for (int i = 0; i < children.Count; i++)
                    if (ReferenceEquals(children[i], item)) return true;
                return false;
            }
            catch { return false; }
        }

        private static bool StoreIsLive()
        {
            // 只看托管状态：HasInstance / 单例字段都是纯字段，不会像 Instance 那样惰性 new 出
            // 一个连着原生层的对象（PlayerStore.Instance 为空时会直接 new，AudioManager 更是会建 GameObject）。
            try { return PlayerStore.HasInstance && EmporiumEntry.Instance != null; }
            catch { return false; }
        }

        // 读一侧刻意走**原始 state 层**（item.state），不走 GetTagReadonly（modifiedState）：
        //   · 宿主存读档序列化的正是 GameItem.state（SaveManager.EncodeNode），
        //     所以"存档里真正会留下来的那份记录"就是这一层；
        //   · modifiedState 是宿主按父物件状态修饰算出来的缓存，只有 ValidateShapeState 之后才同步，
        //     用它读私有记录会在两次校验之间读到旧值。
        // 写一侧仍然走 ModifyTag / DisableTag（和宿主自己写 tag 的路径一致，会触发一次重新校验）。
        private static TagState RawTag(GameItem item, string tag)
        {
            if (item == null || string.IsNullOrEmpty(tag)) return null;
            try
            {
                TagSystem state = item.state;
                if (state == null || state.dict == null) return null;
                TagState value;
                return state.dict.TryGetValue(tag, out value) ? value : null;
            }
            catch { return null; }
        }

        private static bool TagEnabled(GameItem item, string tag)
        {
            TagState raw = RawTag(item, tag);
            return raw != null && raw.IsEnabled();
        }

        private static int TagInt(GameItem item, string tag)
        {
            TagState raw = RawTag(item, tag);
            return raw == null ? 0 : raw.GetInt();
        }

        private static string TagString(GameItem item, string tag)
        {
            TagState raw = RawTag(item, tag);
            return raw == null ? null : raw.GetString();
        }

        /// <summary>
        /// 写一条 tag。**回执以读回为准，不以"调用没抛"为准。**
        ///
        /// 宿主 <c>ModifyTag</c> 写完会顺手跑一次 <c>ValidateShapeState</c>（重算形状/刷新 UI），
        /// 那一步抛异常并不代表值没写进去 —— 所以这里把异常只记日志、不当失败，
        /// 由调用方读回核实。反过来说，读回不对就一定当失败。
        /// </summary>
        private static void WriteTag(GameItem item, string tag, Action<TagState> action)
        {
            if (item == null || string.IsNullOrEmpty(tag) || action == null) return;
            try { item.ModifyTag(tag, action); }
            catch (Exception e) { ArcLog.Warn("repair tag write '" + tag + "' revalidated with an error: " + e.Message); }
        }

        private static int CountOf(List<GameItem> items, string identifier)
        {
            if (items == null || string.IsNullOrEmpty(identifier)) return 0;
            int n = 0;
            for (int i = 0; i < items.Count; i++)
            {
                GameItem it = items[i];
                if (it == null) continue;
                string id;
                try { id = it.identifier; } catch { continue; }
                if (id == identifier) n++;
            }
            return n;
        }
    }

    // ====================================================================================================
    // 拖用提示：只在「我们的零件 → 我们的刻录机」这一对上替换原版那一行，其余一切照旧走原方法。
    // 悬停路径只做只读判定：不分配 id、不写档、不读随机。
    // ====================================================================================================

    [HarmonyPatch(typeof(TooltipUseHelper), "HasUseTooltip",
        new Type[] { typeof(GameItem), typeof(GameItem) })]
    internal static class ArcRepairUseTooltipMayPatch
    {
        private static bool Prefix(GameItem sourceItem, GameItem targetItem, ref bool __result)
        {
            try
            {
                if (!ArcRepair.IsRepairPair(sourceItem, targetItem)) return true;
                __result = true;
                return false;
            }
            catch (Exception e)
            {
                ArcLog.Error("repair use-tooltip may patch failed", e);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(TooltipUseHelper), "HandleUseTooltip",
        new Type[] { typeof(GameItem), typeof(GameItem), typeof(RichTextBuilder) })]
    internal static class ArcRepairUseTooltipLinePatch
    {
        private static bool Prefix(GameItem sourceItem, GameItem targetItem, RichTextBuilder customBuilder)
        {
            try
            {
                if (!ArcRepair.IsRepairPair(sourceItem, targetItem)) return true;
                if (customBuilder != null)
                    customBuilder.Add(ArcRepairTexts.DragHint, RenderHandler.ColorPalette.LightOrange);
                return false;
            }
            catch (Exception e)
            {
                ArcLog.Error("repair use-tooltip line patch failed", e);
                return true;
            }
        }
    }
}
#endif
