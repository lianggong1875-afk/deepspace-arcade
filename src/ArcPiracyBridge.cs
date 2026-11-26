using System;
using System.Collections.Generic;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 第四批（012 修订）· 窄证据桥：只把「原版这一次真实检查、同一处置边界上确认实扣的电玩盗版盘」交给账簿。
    ///
    /// 012 把 009 的**独立库存预扫**整段删掉了。现在只在原版自己的对象流上收证：
    ///
    ///   真实 <c>ContrabandHelper.StartInspection(int, bool)</c>（开一张进入票据）
    ///     → 原版 <c>RecursiveInspect</c> 逐个走到物件，**同一次** <c>InspectItem</c>（伪装盒判定也在这一次）
    ///     → 原版 <c>DisposeContraband(list)</c> 边界（处置前后各一次，只读那份最终名单）
    ///
    /// 这个类**只读**宿主状态，绝不改原版判定：
    ///   · 不给盘挂 CONTRABAND_ITEM_TAG，不调 InitContrabandItem（那会改类型、写全局可读标签）；
    ///   · 不动 IsTag / GetGameItemType / tooltip / 报价 / 展柜分组；
    ///   · 不重扫库存补名单、不另掷一次幸运、不把所有 LOW 提级；
    ///   · 不往原版最终名单里加/删任何一项（连 LOW 项也原样留着）。
    ///
    /// `fromShowcase` 只是一个记录字段，**不用来判定"算不算检查"**：判定一律看"这张票据有没有在原版
    /// 真正的店铺处置边界上闭合成一次 <c>DisposeContraband(list)</c>"。货舱（ShipManager）也调用
    /// 同一个处置函数，但那时没有本模组的票据，所以一件都不算；假督察 wanted9 有自己的原版流程，
    /// 开票据时就整次排除；纯展示线索（只是提示、没进处置）根本走不到处置边界。
    /// </summary>
    internal static class ArcPiracyBridge
    {
        /// <summary>原版假督察（wanted9）会走自己的流程甚至呼叫原版处置 —— 本模组对他一分钱都不收、一件都不计。</summary>
        internal const string FakeInspectorId = "wanted9";

        /// <summary>原版对象流这一次真正走到、并且当场没有被伪装盒放过的一件候选。</summary>
        internal sealed class Visit
        {
            internal GameItem Item;
            /// <summary>同一次 <c>InspectItem</c> 里伪装盒把它放过了（原版就此"没查出"）。</summary>
            internal bool DisguiseSaved;
            /// <summary>原版 <c>InspectItem</c> 自己会因为锁/暗格标签跳过它。</summary>
            internal bool LockedOrHidden;
            /// <summary>带失窃标记：归原版失窃线，本模组不重复计。</summary>
            internal bool Stolen;
            internal string Where;
        }

        /// <summary>一次 <c>StartInspection</c> 调用的进入票据。</summary>
        internal sealed class Scope
        {
            internal int Ticket;
            internal int Depth;
            internal int Day;
            internal int Personality;
            internal bool FromShowcase;
            internal bool Valid;
            internal string InvalidReason;
            internal PlayerStore Store;
            internal StoreClientInstance Client;
            internal StoreClient Blueprint;
            internal string World;

            internal bool LuckRolled;
            internal bool LuckSaved;

            /// <summary>原版这一次走了逮捕／赦免那一支（重罪），电玩附加罚款永不自动收。</summary>
            internal bool VanillaArrestPath;
            /// <summary>原版这一次走了 HIGH 罚款对白，记下它要收多少。</summary>
            internal bool VanillaHighFineSeen;
            internal int VanillaHighFine;
            /// <summary>原版建那份对白时玩家现金够不够（不够就是赦免或逮捕那一支）。</summary>
            internal bool VanillaHighFineCashEnough;

            /// <summary>这一次处置已经结算过（幂等：同一次检查只记一次）。</summary>
            internal bool Disposed;
            internal List<Visit> Visits = new List<Visit>();
            /// <summary>处置前从原版最终名单里读到的"原版自己要销毁的引用"（非 LOW / 失窃）。</summary>
            internal List<GameItem> VanillaDestroyed = new List<GameItem>();
        }

        private static readonly List<Scope> Stack = new List<Scope>();
        private static int _serial;

        /// <summary>最近一次票据的结论，只给日志和回执用。</summary>
        internal static string LastScopeSummary = "";

        internal static bool HasOpenScope
        {
            get
            {
                for (int i = 0; i < Stack.Count; i++) if (Stack[i].Valid) return true;
                return false;
            }
        }

        // ================================================================ 进入票据
        /// <summary>开一张进入票据。返回票据号（Postfix / Finalizer 按它闭合，嵌套也一一对上）。</summary>
        internal static int BeginInspection(int personality, bool fromShowcase)
        {
            Scope scope = null;
            try
            {
                Scope parent = Stack.Count > 0 ? Stack[Stack.Count - 1] : null;
                scope = new Scope
                {
                    Ticket = ++_serial,
                    Depth = parent == null ? 0 : parent.Depth + 1,
                    Day = ArcPiracy.Today(),
                    Personality = personality,
                    FromShowcase = fromShowcase,
                    Store = PlayerStore.Instance,
                    World = ArcPiracyState.CurrentWorld(),
                };
                Stack.Add(scope);

                if (Stack.Count > 8)
                {
                    // 票据堆异常膨胀：只可能是宿主里有人丢了后置，清到只剩本次这张
                    ArcLog.Warn("piracy bridge: ticket stack too deep (" + Stack.Count + "), resetting");
                    Stack.RemoveRange(0, Stack.Count - 1);
                }

                string why = ValidateScope(scope);
                if (why != null)
                {
                    scope.Valid = false;
                    scope.InvalidReason = why;
                    LastScopeSummary = "#" + scope.Ticket + " skipped: " + why;
                    ArcLog.Info("piracy bridge: " + LastScopeSummary);
                    return scope.Ticket;
                }

                // 懒督察（isLazyInspector）会把 personality 强行改成 2，原版就是这么写死垃圾箱那一段的。
                StoreClient bp = scope.Blueprint;
                if (bp != null && bp.isLazyInspector) scope.Personality = 2;

                scope.Client = scope.Store != null ? scope.Store.currentClientInstance : null;
                scope.Valid = true;
                LastScopeSummary = "#" + scope.Ticket + " open depth=" + scope.Depth
                                   + " day=" + scope.Day
                                   + " personality=" + scope.Personality
                                   + " showcase=" + scope.FromShowcase;
                return scope.Ticket;
            }
            catch (Exception e)
            {
                ArcLog.Error("piracy bridge begin failed", e);
                if (scope != null) { try { Stack.Remove(scope); } catch { } }   // 不留下没人关的票据
                LastScopeSummary = "begin failed: " + e.GetType().Name;
                return 0;
            }
        }

        /// <summary>
        /// 这次 <c>StartInspection</c> 到底算不算"店铺里的一次真实检查"。
        /// 缺一项就不参与计数（缺／混合／未知一律不当假）。
        /// </summary>
        private static string ValidateScope(Scope scope)
        {
            if (scope.Store == null) return "no-store";
            if (EmporiumEntry.Instance == null) return "no-emporium";
            if (scope.Store.currentClientInstance == null) return "no-client";
            StoreClient bp;
            try { bp = scope.Store.currentClientInstance.GetClientBlueprint(); }
            catch { bp = null; }
            if (bp == null) return "no-blueprint";
            scope.Blueprint = bp;
            if (string.Equals(bp.identifier, FakeInspectorId, StringComparison.Ordinal)) return "fake-inspector";
            // 只有"真的来做检查"的来客：检查官（INSPECTION 意图）或柜台前当场发现异常的安全官（isSecurity）
            if (!bp.isSecurity && bp.clientIntent != StoreClient.ClientIntent.INSPECTION) return "not-security";
            return null;
        }

        /// <summary>按票据闭合：只关这一张，绝不误弹别人的帧（嵌套/异常都按票据配）。</summary>
        internal static void EndInspection(int ticket)
        {
            Scope scope = Close(ticket, "closed", null);
            if (scope == null) return;
        }

        /// <summary>异常路径：只关票据、不结算（异常的那一次检查什么都不记）。</summary>
        internal static void AbortInspection(int ticket, Exception exception)
        {
            Scope scope = Close(ticket, "aborted", exception);
            if (scope == null) return;
            ArcLog.Warn("piracy bridge: " + LastScopeSummary + " -> ticket closed, nothing recorded");
        }

        private static Scope Close(int ticket, string phase, Exception exception)
        {
            try
            {
                if (Stack.Count == 0) return null;
                int idx = -1;
                if (ticket > 0)
                {
                    for (int i = Stack.Count - 1; i >= 0; i--)
                        if (Stack[i].Ticket == ticket) { idx = i; break; }
                    if (idx < 0) return null;           // 这张票据已经关过了（后置与终结器都会调一次）
                }
                else idx = Stack.Count - 1;             // 票据号丢了：按后进先出收（不会误弹别的帧）

                Scope scope = Stack[idx];
                if (idx < Stack.Count - 1)
                {
                    ArcLog.Warn("piracy bridge: closing ticket #" + scope.Ticket
                                + " while " + (Stack.Count - 1 - idx) + " newer ticket(s) are open");
                    Stack.RemoveRange(idx, Stack.Count - idx);
                }
                else Stack.RemoveAt(idx);

                if (!scope.Disposed)
                {
                    LastScopeSummary = "#" + scope.Ticket + " " + phase
                                       + (exception == null ? "" : " (" + exception.GetType().Name + ")")
                                       + " visits=" + scope.Visits.Count
                                       + " disposed=false";
                }
                else
                {
                    LastScopeSummary = "#" + scope.Ticket + " " + phase
                                       + (exception == null ? "" : " (" + exception.GetType().Name + ")")
                                       + " visits=" + scope.Visits.Count
                                       + " disposed=true";
                }
                return scope;
            }
            catch (Exception e)
            {
                ArcLog.Error("piracy bridge close failed", e);
                return null;
            }
        }

        /// <summary>当前这次检查的票据（最内层仍然有效的那一张）。</summary>
        private static Scope InnermostValid()
        {
            for (int i = Stack.Count - 1; i >= 0; i--)
                if (Stack[i].Valid && !Stack[i].Disposed) return Stack[i];
            return null;
        }

        // ================================================================ 对象流：原版这一次真正走到的物件
        /// <summary>
        /// 由既有的 <c>InspectItem</c> 伪装接缝（ArcStorage）在**同一次调用**里回报：
        /// 原版对象流走到这件东西了，以及这一次伪装盒有没有把它放过。
        /// 这里只做记录，不掷骰（骰子已经由伪装接缝自己掷过，绝不重复掷）。
        /// </summary>
        internal static void OnInspectItemVisited(GameItem item, bool disguiseSaved)
        {
            try
            {
                if (item == null) return;
                Scope scope = InnermostValid();
                if (scope == null) return;                       // 不是原版检查的对象流：一律不算
                if (!IsPirateDisc(item)) return;                 // 便宜的先挡掉，绝大多数物件走这一行

                for (int i = 0; i < scope.Visits.Count; i++)
                    if (ReferenceEquals(scope.Visits[i].Item, item)) return;   // 同一次检查里同一引用只算一次

                Visit v = new Visit
                {
                    Item = item,
                    DisguiseSaved = disguiseSaved,
                    LockedOrHidden = IsLockedOrHidden(item),
                    Stolen = IsStolen(item),
                    Where = WhereOf(item),
                };
                scope.Visits.Add(v);
            }
            catch (Exception e) { ArcLog.Warn("piracy bridge visit record failed: " + e.Message); }
        }

        /// <summary>旁听：原版这一次检查走了逮捕那一支（重罪）。</summary>
        internal static void OnVanillaArrestPath()
        {
            try
            {
                Scope scope = InnermostValid();
                if (scope == null) return;
                scope.VanillaArrestPath = true;
            }
            catch { }
        }

        /// <summary>旁听：原版这一次检查走了 HIGH 罚款对白，它要收多少、当场够不够。</summary>
        internal static void OnVanillaFineDialog(int fine)
        {
            try
            {
                Scope scope = InnermostValid();
                if (scope == null) return;
                scope.VanillaHighFineSeen = true;
                scope.VanillaHighFine = fine < 0 ? 0 : fine;
                int cash = 0;
                try { if (scope.Store != null) cash = scope.Store.playerCash; } catch { cash = 0; }
                scope.VanillaHighFineCashEnough = cash >= scope.VanillaHighFine;
                ArcLog.Info("piracy bridge: vanilla HIGH fine dialog seen, amount=" + scope.VanillaHighFine
                            + " cashEnough=" + scope.VanillaHighFineCashEnough);
            }
            catch { }
        }

        /// <summary>
        /// 旁听：原版在"查到了东西"之后掷的那一次运气。
        /// 只记录**这一次检查**的结果，绝不自己补掷；原版名单为空时它根本不掷，这里也不会被调用。
        /// </summary>
        internal static void ObserveLuckRoll(bool saved)
        {
            try
            {
                Scope scope = InnermostValid();
                if (scope == null) return;
                scope.LuckRolled = true;
                if (saved) scope.LuckSaved = true;
            }
            catch { }
        }

        // ================================================================ 处置边界：原版最终名单
        /// <summary>
        /// <c>DisposeContraband(list)</c> 之前：只读那份最终名单，记下"原版自己要销毁的引用"
        /// （<c>GetSeizedItems</c> 就是原版自己的口径：级别不是 LOW 的那些）。
        /// 名单一个字都不改 —— 已有原版 LOW 的精确盘仍然留在里面。
        /// </summary>
        internal static void OnDisposePrefix(List<GameItem> allItems)
        {
            try
            {
                Scope scope = InnermostValid();
                if (scope == null) return;
                if (scope.VanillaDestroyed.Count > 0) return;
                if (allItems == null) return;
                List<GameItem> seized;
                try { seized = ContrabandHelper.GetSeizedItems(allItems); }
                catch (Exception e) { ArcLog.Warn("piracy bridge: vanilla seized list unreadable: " + e.Message); return; }
                if (seized == null) return;
                for (int i = 0; i < seized.Count; i++)
                    if (seized[i] != null) scope.VanillaDestroyed.Add(seized[i]);
            }
            catch (Exception e) { ArcLog.Warn("piracy bridge dispose prefix failed: " + e.Message); }
        }

        /// <summary>
        /// <c>DisposeContraband(list)</c> 之后：这一次检查的**唯一**结算点。
        /// 原版自己该销毁的已经销毁、该留的仍然留着；这里只处理确认属于本模组的那几件。
        /// </summary>
        internal static void OnDisposePostfix(List<GameItem> allItems)
        {
            Scope scope = InnermostValid();
            if (scope == null) return;
            if (scope.Disposed) return;
            scope.Disposed = true;

            try
            {
                if (scope.LuckSaved)
                {
                    LastScopeSummary = "#" + scope.Ticket + " luck saved the whole inspection -> no seizure";
                    ArcLog.Info("piracy bridge: " + LastScopeSummary);
                    return;
                }

                int discs = 0, fine = 0, confirmed = 0, failed = 0;
                for (int i = 0; i < scope.Visits.Count; i++)
                {
                    int units = TakeOne(scope, scope.Visits[i], ref failed);
                    if (units <= 0) continue;
                    confirmed++;
                    discs += units;
                    fine += ArcPiracyPolicy.FineForDiscs(units, UnitValueOf(scope.Visits[i].Item));
                }

                PiracyFineGate gate = ArcPiracyPolicy.GateForScope(
                    scope.VanillaArrestPath, scope.VanillaHighFineSeen, scope.VanillaHighFineCashEnough);

                LastScopeSummary = "#" + scope.Ticket + " seized=" + discs + "pcs fine=" + fine
                                   + " refs=" + confirmed + "/" + scope.Visits.Count
                                   + " luck=" + (scope.LuckRolled ? (scope.LuckSaved ? "saved" : "rolled") : "none")
                                   + " vanillaList=" + scope.VanillaDestroyed.Count
                                   + " gate=" + gate
                                   + (failed > 0 ? (" unconfirmed=" + failed) : "");
                ArcLog.Info("piracy bridge: " + LastScopeSummary);

                if (discs > 0)
                {
                    int seq = ArcPiracy.RecordSeizure(
                        scope.Day, discs, fine, gate,
                        scope.VanillaHighFineSeen ? scope.VanillaHighFine : 0);

                    if (gate == PiracyFineGate.VanillaFinePending)
                    {
                        // 混合 HIGH：只有原版那一笔真的扣到，才轮到我们的附加罚款。
                        // 这一轮也**不**补收以前的条目：原版还要从同一笔现金里扣它那笔罚款。
                        ArcPiracy.ArmVanillaFineExpectation(
                            scope.World, scope.Store, scope.Client, scope.VanillaHighFine, seq);
                    }
                }

                if (gate == PiracyFineGate.Collectable)
                {
                    // 真正非终局处置：当场就可以整笔收（不必等 40 张、也不必等裁决），
                    // 同时也复核以前"钱不够"留下的放行条目。
                    ArcPiracy.TrySettleCollectableFines();
                }
            }
            catch (Exception e) { ArcLog.Error("piracy bridge dispose postfix failed", e); }
        }

        /// <summary>
        /// 对**一个引用**实扣一次，返回真正移除的份数（0 = 没扣成）。
        /// 判据顺序就是实施单的顺序：去重 → 玩家持有 → 锁/隐藏/免检 → 混案交原版 → 正实数 → 容器 → 无连带货
        /// → 销毁 → 核实失拓扑（含 commit-then-throw）→ 不盲重试。
        /// </summary>
        private static int TakeOne(Scope scope, Visit v, ref int failed)
        {
            GameItem item = v == null ? null : v.Item;
            if (item == null) return 0;
            string id = "?";
            try
            {
                if (v.DisguiseSaved) return 0;                    // 同一次 InspectItem 的伪装判定已经放过
                if (v.LockedOrHidden) return 0;                   // 原版 InspectItem 的锁/暗格
                if (v.Stolen) return 0;                           // 失窃归原版
                id = SafeId(item);
                if (!IsPirateDisc(item)) return 0;                // 期间被鉴定/整备改了真实层：不当假
                if (IsInVanillaDestroyed(scope, item)) return 0;  // 混入原版非 LOW：整件交原版
                if (IsGone(item)) return 0;                       // 原版已经移走/销毁：不二次销毁、不重复计
                if (!IsOwnedByPlayer(item)) return 0;             // 核玩家持有
                if (!IsInsideStore(item)) return 0;               // 必须仍是有效店内对象

                GameInventory container = item.parentInventory;
                if (container == null) return 0;                  // 核容器
                int units = item.unitCount;
                if (units <= 0) return 0;                         // 核正实数

                // 无连带货：这一件自己还套着别的物件就不动它（销毁会把它们一起带走）
                List<GameItem> nested = null;
                try { nested = GraphUtils.FindChildrenType<GameItem>(item); } catch { nested = null; }
                if (nested != null && nested.Count > 0)
                {
                    ArcLog.Warn("piracy bridge: skip " + id + " (still holds " + nested.Count + " nested item(s))");
                    return 0;
                }

                bool destroyed = false;
                try { item.Destroy(); destroyed = true; }
                catch (Exception e)
                {
                    // commit-then-throw：宿主可能已经把物件摘下去了。**不重试**，改看真实拓扑。
                    ArcLog.Warn("piracy bridge: Destroy threw for " + id + " :: " + e.Message);
                }

                if (!TopologyLost(item, container))
                {
                    failed++;
                    ArcLog.Warn("piracy bridge: seizure not confirmed for " + id
                                + " (destroyCall=" + (destroyed ? "ok" : "threw")
                                + ", parentInventory=" + (item.parentInventory == null ? "null" : "kept")
                                + ", stillInStore=" + IsInsideStore(item) + ")");
                    return 0;
                }

                ArcLog.Info("piracy bridge: seized " + id + " x" + units + " from " + v.Where
                            + (destroyed ? "" : " (commit-then-throw, topology verified)"));
                return units;
            }
            catch (Exception e)
            {
                failed++;
                ArcLog.Error("piracy bridge: seizure failed for one reference", e);
                return 0;
            }
        }

        /// <summary>
        /// 真正的"实失"判据：容器关系断了、原容器里没有它、也已经不在店里的任何容器下。
        /// 只看 <c>destroyed</c> 标记或方法返回是不够的（Unity 销毁会延后）。
        /// </summary>
        private static bool TopologyLost(GameItem item, GameInventory container)
        {
            try
            {
                if (item == null) return true;
                if (item.parentInventory != null) return false;
                if (container != null && container.childItems != null)
                {
                    List<GameItem> left = container.childItems;
                    for (int i = 0; i < left.Count; i++)
                        if (ReferenceEquals(left[i], item)) return false;
                }
                return !IsInsideStore(item);
            }
            catch { return false; }
        }

        private static bool IsInVanillaDestroyed(Scope scope, GameItem item)
        {
            if (scope == null || item == null) return false;
            List<GameItem> list = scope.VanillaDestroyed;
            for (int i = 0; i < list.Count; i++)
                if (ReferenceEquals(list[i], item)) return true;
            return false;
        }

        // ================================================================ 候选口径
        /// <summary>
        /// 三项同时成立才算本模组的盗版成品盘：
        ///   ① 完整已注册的 PirateId（前缀 + 名录整键，绝不按前缀认货）；
        ///   ② 私有成品盘标签（工厂标记，不是公开真伪）；
        ///   ③ CategoryLicense 的 **realCondition** 明确且唯一地等于 counterfeitStamp。
        /// 缺一项、条件互相矛盾（realCondition 是正品或缺字段）一律不当假；两版公开状态一个字都不写。
        /// </summary>
        internal static bool IsPirateDisc(GameItem item)
        {
            if (item == null) return false;
            try
            {
                string id = item.identifier;
                if (string.IsNullOrEmpty(id)) return false;
                if (!id.StartsWith(ArcDiscs.PrefixPirate, StringComparison.Ordinal)) return false;
                if (ArcDiscs.TitleOfId(id) == null) return false;
                if (!item.IsTag(ArcDiscs.TagDisc)) return false;
                if (!item.IsTag(ArcShowcasePolicy.TagGameGoods)) return false;

                ItemFeature f = item.FindItemFeatureByCategory(ArcDiscs.CategoryLicense);
                if (f == null || f.realCondition == null) return false;
                if (!string.Equals(f.realCondition.identifier, ArcDiscs.CondCounterfeit, StringComparison.Ordinal)) return false;
                // "唯一"：同一个品类里不允许出现第二个互相矛盾的许可条件
                List<ItemFeature> all;
                try { all = item.itemFeatures; } catch { all = null; }
                if (all != null)
                {
                    int license = 0;
                    for (int i = 0; i < all.Count; i++)
                    {
                        ItemFeature other = all[i];
                        if (other == null) continue;
                        if (!string.Equals(other.category, ArcDiscs.CategoryLicense, StringComparison.Ordinal)) continue;
                        license++;
                        if (other.realCondition == null) return false;
                        if (!string.Equals(other.realCondition.identifier, ArcDiscs.CondCounterfeit, StringComparison.Ordinal)) return false;
                    }
                    if (license != 1) return false;
                }
                return true;
            }
            catch { return false; }
        }

        private static bool IsLockedOrHidden(GameItem item)
        {
            try
            {
                if (item.IsTag("ITEM_BEHIND_LOCK_TAG")) return true;
                if (item.IsTag("ITEM_HIDDEN_TAG")) return true;
                return item.IsTag("LOCKED_TAG");
            }
            catch { return true; }      // 判不出来就当它被锁着：宁可不收
        }

        private static bool IsStolen(GameItem item)
        {
            try { return item.IsTag("STOLEN_TAG"); } catch { return true; }
        }

        private static bool IsOwnedByPlayer(GameItem item)
        {
            try { return GeneralHelper.IsItemOwned(item); } catch { return false; }
        }

        private static int UnitValueOf(GameItem item)
        {
            try { return item == null ? 0 : (int)item.unitValue; } catch { return 0; }
        }

        private static string SafeId(GameItem item)
        {
            try { return item == null ? "?" : (item.identifier ?? "?"); } catch { return "?"; }
        }

        private static bool IsGone(GameItem item)
        {
            try
            {
                GameItemElement element = item as GameItemElement;
                if (element != null && element.IsDestroyed()) return true;
                return item.parentInventory == null && !IsInsideStore(item);
            }
            catch { return false; }
        }

        /// <summary>这件东西当前是否仍挂在店铺的某个容器（或容器里的容器）下。</summary>
        internal static bool IsInsideStore(GameItem item)
        {
            if (item == null) return false;
            try
            {
                GraphNodeStorage node = item;
                for (int guard = 0; guard < 128; guard++)
                {
                    if (node == null) return false;
                    List<GraphNodeStorage> parents = node.parents;
                    GraphNodeStorage next = null;
                    if (parents != null)
                    {
                        for (int i = 0; i < parents.Count; i++)
                        {
                            if (parents[i] == null) continue;
                            if (parents[i] is GameInventory) { next = parents[i]; break; }
                            if (next == null) next = parents[i];
                        }
                    }
                    if (next == null) return false;
                    if (IsStoreContainer(next)) return true;
                    node = next;
                }
            }
            catch { }
            return false;
        }

        private static bool IsStoreContainer(GraphNodeStorage node)
        {
            EmporiumEntry e = EmporiumEntry.Instance;
            if (e == null || node == null) return false;
            if (ReferenceEquals(node, e.invElement)) return true;
            if (ReferenceEquals(node, e.frontInvinvElement)) return true;
            if (ReferenceEquals(node, e.backInvinvElement)) return true;
            if (ReferenceEquals(node, e.showcaseElement)) return true;
            if (ReferenceEquals(node, e.hiddenElement)) return true;
            if (ReferenceEquals(node, e.trashInvElement)) return true;
            return false;
        }

        private static string WhereOf(GameItem item)
        {
            try
            {
                EmporiumEntry e = EmporiumEntry.Instance;
                if (e == null || item == null) return "?";
                GameInventory inv = item.parentInventory;
                if (inv == null) return "?";
                if (ReferenceEquals(inv, e.invElement)) return "main";
                if (ReferenceEquals(inv, e.frontInvinvElement)) return "counter";
                if (ReferenceEquals(inv, e.backInvinvElement)) return "back";
                if (ReferenceEquals(inv, e.showcaseElement)) return "showcase";
                if (ReferenceEquals(inv, e.hiddenElement)) return "hidden";
                if (ReferenceEquals(inv, e.trashInvElement)) return "trash";
                return "nested";
            }
            catch { return "?"; }
        }
    }
}
