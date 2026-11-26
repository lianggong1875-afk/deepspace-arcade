using System;
using System.Collections.Generic;
using System.Text;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 展柜专类归属。只有「盒装游戏成品」和「显卡/内存」两类被本模组接管，
    /// 空白盘、刻录芯片、镜像、维修耗材、整机终端都留在原版类型里（见 <see cref="ArcShowcasePolicy.KindOfId"/>）。
    /// </summary>
    internal enum ArcadeKind
    {
        None = 0,
        Game = 1,
        Hardware = 2,
    }

    /// <summary>
    /// 一件展柜货在策略层的全部输入。刻意与 Unity / Assembly-CSharp 完全解耦：
    /// 宿主侧（ArcShowcase）把 GameItem 读成这个结构，本文件只做纯决策，
    /// 因此本地回归脚本能直接编译并运行**同一份**策略代码，而不是复刻一份算法。
    /// </summary>
    internal struct ShowcaseItemInfo
    {
        internal string Id;         // 物品 identifier（旧档/工厂执行中可能为空）
        internal ArcadeKind Kind;   // 本模组专类归属
        internal int Value;         // 与 PlayerStore.GetTypesByValue 同口径：GetNegociatedValue()
        internal bool RealGenuine;  // **真实**版权条件（不是公开伪装层）：genuineStamp

        internal ShowcaseItemInfo(string id, ArcadeKind kind, int value, bool realGenuine)
        {
            Id = id == null ? "" : id;
            Kind = kind;
            Value = value;
            RealGenuine = realGenuine;
        }
    }

    /// <summary>
    /// 本次展柜派单实例应收哪种货 —— 由「exact buyer id + attractedType」双校验决定（见 <see cref="ArcShowcasePolicy.PredicateFor"/>）。
    /// 只是策略层的枚举，宿主侧再映射成真实的 <c>StoreClient.willAcceptItem</c> 谓词。
    /// </summary>
    internal enum AcceptPredicate
    {
        /// <summary>不是本次专类实例：不碰它的收货列表与谓词。</summary>
        None = 0,
        /// <summary>下层游戏买家：盒装游戏成品（正盗、新旧都收）。</summary>
        BoxedGame = 1,
        /// <summary>上层游戏收藏者：真实正版的盒装游戏成品（<c>realCondition == genuineStamp</c>）。</summary>
        RealGenuineBoxedGame = 2,
        /// <summary>硬件买家：显卡与内存（不含整机终端）。</summary>
        HardwarePart = 3,
    }

    /// <summary>
    /// 展柜品类与客流的纯策略层。
    ///
    /// 为什么要有它（而不是把逻辑全塞进 Harmony 补丁里）：
    ///   原版 ShowcaseHelper.GetDisplayCaseType 的选择逻辑是
    ///     「GetTypesByValue(展柜货, MAJOR_TYPES_LIST) → 按价值降序 → 取前 GetShowcaseTypeVisitorCount() 个 → 丢掉价值 ≤ 0 的」
    ///   我们要做的事只有一件：**把本模组的目标货从这套通用统计里挪到自己的专类**，
    ///   其余的排序、名额、价值口径、特殊类型（WATER_RATION→WATER、ENERGY_CELL→MATERIAL）一律照旧。
    ///   这段「合并 + 排序 + 名额」用纯函数写，既能被宿主直接调用，也能离线回归。
    ///
    /// 三条硬约束（写在这里，改代码前先看一遍）：
    ///   1. **不扩大 TypeHelper 全局类型集合**。两个专类名只出现在展柜类别列表里，
    ///      永远不会 SetGameItemType 到物品上，也永远不会进 MAJOR_TYPES_LIST / ALL_TYPES_LIST。
    ///      显示名走 ArcShowcase 里对 TypeHelper.GetTypeDisplayName 的**极窄** Prefix（只认这两个常量）。
    ///   2. **不重复计数**。目标货一旦归入专类，就不再进原版 GetTypesByValue 的输入列表
    ///      （见 <see cref="OthersIndexes"/>），所以同一件货不会既算 MATERIAL/奢侈品又算专类。
    ///   3. **真伪只看真实谓词**。RealGenuine 来自 ItemCondition 的 realCondition，
    ///      分类与上层派单都不读 display/名称 —— ArcDiscs 的真盗版共用同一个公开名与贴图。
    /// </summary>
    internal static class ArcShowcasePolicy
    {
        // ---------------------------------------------------------------- 专类名（项目私有，不是原版类型）
        /// <summary>盒装游戏专类。不会写进物品类型，也不会进 TypeHelper 的任何全局清单。</summary>
        internal const string TypeGame = "ARC_GAME_GOODS";
        /// <summary>显卡/内存专类。同上。</summary>
        internal const string TypeHardware = "ARC_HARDWARE_GOODS";

        /// <summary>
        /// 本模组物品工厂打在物品上的**私有标签** —— 与展柜专类同名。
        ///
        /// 同一个字符串落在两个互不相干的 ID 空间里：
        ///   · 物品标签（<c>GameItem.EnableTag</c> → <c>TagSystem.dict</c>）—— 工厂创建物品时打，用来认自家货；
        ///   · 展柜类别（<c>ShowcaseHelper.GetDisplayCaseType</c> 的返回值）—— 只在本模组的类别列表里出现。
        ///
        /// 铁律：**只用 EnableTag，绝不 SetGameItemType**。物品类型仍是原版 MATERIAL / LUXURY_ITEM，
        /// 所以 <c>GetGameItemType()</c> 里不会多出非原版类型，tooltip 也不会去查 type_arc_* 而刷蓝字。
        /// 可见的「[游戏] / [硬件]」由 <c>CommonTooltipHelper.CreateItemTypeTooltip</c> 上的窄补丁追加。
        /// </summary>
        internal const string TagGameGoods = TypeGame;
        internal const string TagHardwareGoods = TypeHardware;

        /// <summary>专类显示名 —— 走 ArcShowcase 里对 GetTypeDisplayName 的极窄短路，不写本地化表。</summary>
        internal const string DisplayGame = "游戏";
        internal const string DisplayHardware = "硬件";

        // ---------------------------------------------------------------- 设计暂定参数（本阶段不是最终平衡）
        /// <summary>
        /// 上层区游戏收藏者的出现概率（百分数）。
        /// 参照原版最接近的上层来客常量：ShowcaseHelper 里重武器灯牌 sign_firearm_heavy → ul_gun_seller 的 25%。
        /// 只有展柜里存在**合格正版成品**时才可能走到这里；集中在此处，便于主模型后续调平衡。
        /// </summary>
        internal const int UpperGameCollectorChance = 25;

        // ================================================================ 归类
        /// <summary>
        /// 按**已发布物品身份**判定专类。
        ///
        /// 目录（id → 专类）由宿主现场从真实定义生成，策略层不复制第三份清单：
        ///   · 游戏：ArcDiscs.Titles 的 8 款 × 正版/盗版；
        ///   · 硬件：ArcHardware.Parts 里 <c>Part.Kind</c> 为 gpu/ram 的型号，以及它们实际注册的
        ///     <c>_refurb</c> 翻新版本 id（整机 hw_console 不在本批专类里，故不在表中）。
        ///
        /// 判定只做**整键**（Ordinal 全等）匹配：绝不按前缀/包含关系吃别的 id。
        /// 于是空白盘 gd_blank、刻录芯片、刻录机、收纳盒、修复膏、整备套件、整机终端 hw_console、
        /// 别的模组碰巧叫 gd_g_* / hw_gpu_* 的物品、以及任何"看着像但其实不存在"的命名，
        /// 全部返回 None —— 它们继续走原版类型（MATERIAL / STORAGE / TOOL / MACHINE）。
        /// </summary>
        internal static ArcadeKind KindOfId(string id, IDictionary<string, ArcadeKind> publishedIds)
        {
            if (string.IsNullOrEmpty(id) || publishedIds == null) return ArcadeKind.None;
            ArcadeKind kind;
            if (publishedIds.TryGetValue(id, out kind)) return kind;
            return ArcadeKind.None;
        }

        /// <summary>专类名 → 展柜类别常量（None 返回 null）。</summary>
        internal static string GroupType(ArcadeKind kind)
        {
            if (kind == ArcadeKind.Game) return TypeGame;
            if (kind == ArcadeKind.Hardware) return TypeHardware;
            return null;
        }

        /// <summary>专类名 → 显示名（不认识就返回 null，让原版自己走本地化）。</summary>
        internal static string DisplayNameOf(string typeConst)
        {
            if (string.IsNullOrEmpty(typeConst)) return null;
            if (string.Equals(typeConst, TypeGame, StringComparison.Ordinal)) return DisplayGame;
            if (string.Equals(typeConst, TypeHardware, StringComparison.Ordinal)) return DisplayHardware;
            return null;
        }

        // ================================================================ 分区：先认货，后估价
        /// <summary>展柜里是否存在本模组要接管的目标货。没有就整段策略让位给原版。</summary>
        internal static bool HasTarget(List<ShowcaseItemInfo> items)
        {
            if (items == null) return false;
            for (int i = 0; i < items.Count; i++)
                if (items[i].Kind != ArcadeKind.None) return true;
            return false;
        }

        /// <summary>
        /// 阶段一：只看**身份扫描结果**（宿主侧由 identifier / 私有标签得到，不读任何价格）。
        /// 返回 false 时调用方必须**原样放行原版**，不要再对任何一件货调用 GetNegociatedValue ——
        /// 「空柜 / 纯原版货 / 纯空白盘耗材」这些常态开门的展柜不该被我们的策略摸一次价。
        /// </summary>
        internal static bool HasTargetKind(ArcadeKind[] kinds)
        {
            if (kinds == null) return false;
            for (int i = 0; i < kinds.Length; i++)
                if (kinds[i] != ArcadeKind.None) return true;
            return false;
        }

        /// <summary>身份扫描结果里目标货的件数（只给日志/回归看，不参与判定）。</summary>
        internal static int CountTargetKinds(ArcadeKind[] kinds)
        {
            int count = 0;
            if (kinds == null) return 0;
            for (int i = 0; i < kinds.Length; i++)
                if (kinds[i] != ArcadeKind.None) count++;
            return count;
        }

        /// <summary>
        /// 阶段二：**只有这些下标需要按议价口径估价**（<c>(int)GetNegociatedValue()</c>，每件一次）。
        /// 普通货一件都不在这里 —— 它们的价由宿主 GetTypesByValue / GetTypeTotalValue 自己算一次，
        /// 电玩不再插一次额外的估价调用（那会让同一件普通货在一次开门里被估两遍）。
        /// </summary>
        internal static List<int> ValueIndexes(ArcadeKind[] kinds)
        {
            List<int> result = new List<int>();
            if (kinds == null) return result;
            for (int i = 0; i < kinds.Length; i++)
                if (kinds[i] != ArcadeKind.None) result.Add(i);
            return result;
        }

        /// <summary>
        /// 留给原版 GetTypesByValue 的物品下标 —— 只有非目标货。
        /// 目标货在这里被排除，就是「挪出通用统计、不重复贡献」的全部实现。
        /// </summary>
        internal static List<int> OthersIndexes(List<ShowcaseItemInfo> items)
        {
            List<int> result = new List<int>();
            if (items == null) return result;
            for (int i = 0; i < items.Count; i++)
                if (items[i].Kind == ArcadeKind.None) result.Add(i);
            return result;
        }

        /// <summary>某一专类的价值合计（口径与 GetTypesByValue 相同：GetNegociatedValue 求和）。</summary>
        internal static int GroupValue(List<ShowcaseItemInfo> items, ArcadeKind kind)
        {
            int sum = 0;
            if (items == null) return 0;
            for (int i = 0; i < items.Count; i++)
                if (items[i].Kind == kind) sum += items[i].Value;
            return sum;
        }

        /// <summary>
        /// 专类分组（固定顺序：游戏在前、硬件在后），只返回展柜里实际存在的那几类。
        /// 顺序固定是为了等值时排序稳定可复现。
        /// </summary>
        internal static List<KeyValuePair<string, int>> ArcadeGroups(List<ShowcaseItemInfo> items)
        {
            List<KeyValuePair<string, int>> groups = new List<KeyValuePair<string, int>>();
            if (items == null) return groups;
            if (HasKind(items, ArcadeKind.Game))
                groups.Add(new KeyValuePair<string, int>(TypeGame, GroupValue(items, ArcadeKind.Game)));
            if (HasKind(items, ArcadeKind.Hardware))
                groups.Add(new KeyValuePair<string, int>(TypeHardware, GroupValue(items, ArcadeKind.Hardware)));
            return groups;
        }

        private static bool HasKind(List<ShowcaseItemInfo> items, ArcadeKind kind)
        {
            for (int i = 0; i < items.Count; i++)
                if (items[i].Kind == kind) return true;
            return false;
        }

        // ================================================================ 合并 / 排序 / 名额
        /// <summary>
        /// 复现原版 GetDisplayCaseType 的选择过程，只是把专类并进同一张候选表：
        ///   合并（原版分组 + 专类分组）→ 按价值降序（等值保持输入顺序，= 原版 OrderByDescending 的稳定性）
        ///   → 取前 visitorSlots 个 → 丢掉价值 ≤ 0 的。
        /// 名额、价值口径、丢弃规则都不新增；专类和原版分组在**同一张表里竞争**名额。
        /// </summary>
        internal static List<string> ComposeTypeList(
            List<KeyValuePair<string, int>> vanillaGroups,
            List<KeyValuePair<string, int>> arcadeGroups,
            int visitorSlots)
        {
            List<KeyValuePair<string, int>> merged = new List<KeyValuePair<string, int>>();
            if (vanillaGroups != null)
                for (int i = 0; i < vanillaGroups.Count; i++) merged.Add(vanillaGroups[i]);
            if (arcadeGroups != null)
                for (int i = 0; i < arcadeGroups.Count; i++) merged.Add(arcadeGroups[i]);

            StableSortByValueDesc(merged);

            int slots = visitorSlots < 0 ? 0 : visitorSlots;
            int take = Math.Min(slots, merged.Count);
            List<string> result = new List<string>();
            for (int i = 0; i < take; i++)
            {
                if (merged[i].Value > 0) result.Add(merged[i].Key);
            }
            return result;
        }

        /// <summary>插入式稳定排序：只在严格更小的时候后移，等值保持原顺序（与原版 OrderByDescending 一致）。</summary>
        private static void StableSortByValueDesc(List<KeyValuePair<string, int>> list)
        {
            if (list == null) return;
            for (int i = 1; i < list.Count; i++)
            {
                KeyValuePair<string, int> current = list[i];
                int j = i - 1;
                while (j >= 0 && list[j].Value < current.Value)
                {
                    list[j + 1] = list[j];
                    j--;
                }
                list[j + 1] = current;
            }
        }

        // ================================================================ 上层派单
        /// <summary>
        /// 一件货是否够格吸引上层游戏收藏者：必须是盒装游戏成品、且**真实**版权条件是正品。
        ///
        /// 刻意只看这两条：
        ///   · 不看名称、不看公开伪装层 —— 盗版盘的名字和贴图与正版逐字一致；
        ///   · 不看成色 —— 二手正版（含磨损件）同样算候选，收不收由原版自己的收货规则判断，
        ///     这里不额外加挡板（本批已撤销早前那条未经授权的「损坏即挡」）。
        /// </summary>
        internal static bool IsUpperQualified(ShowcaseItemInfo info)
        {
            if (info.Kind != ArcadeKind.Game) return false;
            if (!info.RealGenuine) return false;
            return true;
        }

        internal static bool HasUpperQualified(List<ShowcaseItemInfo> items)
        {
            if (items == null) return false;
            for (int i = 0; i < items.Count; i++)
                if (IsUpperQualified(items[i])) return true;
            return false;
        }

        /// <summary>
        /// 派单作用域（签名前缀）。**必须**由宿主带上世界标识：
        /// 不同存档的日号完全可能相同（第 12 天 / 第 12 天），只用日号会让上一档的抽签结论
        /// 在新档里被原样复用 —— 那正是「跨档复用抽签」。
        /// </summary>
        internal static string RouteScope(long worldToken, int day)
        {
            return worldToken.ToString() + ":" + day.ToString();
        }

        /// <summary>
        /// 展柜组合签名 —— 只包含影响派单判定的成分：
        /// 作用域（宿主传「世界标识 + 当日日号」）+ 每件目标货的 id / 专类 / 真实正版位，保持展柜顺序。
        /// 价值不进签名：价格波动不该让同一次开门的派单结论来回跳。
        /// </summary>
        internal static string Signature(string scope, List<ShowcaseItemInfo> items)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(scope == null ? "" : scope);
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    ShowcaseItemInfo info = items[i];
                    if (info.Kind == ArcadeKind.None) continue;
                    sb.Append('|').Append(info.Id)
                      .Append(':').Append((int)info.Kind)
                      .Append(info.RealGenuine ? 'G' : 'P');
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// 「同一天、同一次开门只抽一次」的记忆体。
        ///
        /// 为什么要它：展柜客流预览（ClienteleUIManager.RefreshUI）与真正派单
        /// （StoreClientManager.HandleShowcaseClient → ShowcaseHelper.HandleDisplayCase）走的是同一组入口，
        /// 只要玩家反复开预览、或同一天内被重复调用，都不能重新抽一次上层判定 ——
        /// 否则预览看到的概率与实际派出去的人对不上，还白白消耗随机数。
        ///
        /// 为什么是**一张按签名索引的表**，而不是「记住最后一次结论」：
        /// 同一天里玩家会换货。A → B → A 这种来回（把正版盘拿下来又放回去、或中间塞一件盗版盘再拿走）
        /// 必须各签名各自只抽一次；只记最后一条会把回到 A 的那次当成新签名重抽，
        /// 于是同一档同一天同一柜货，玩家进出两次就可能看到两个不同的上层判定。
        ///
        /// 作用域（当前世界 + 当日日号）一变就清空整张表 —— 跨日、载入、新档、PlayerStore 换实例
        /// 都不允许复用上一档/上一天的抽签结论。清空在 Resolve 入口做，因此作用域切换是幂等的。
        ///
        /// 这里只记忆**结论**，不记忆随机数流；签名变化（换货、改真伪状态）才重新抽。
        /// </summary>
        internal sealed class RouteMemory
        {
            private readonly Dictionary<string, bool> _decisions =
                new Dictionary<string, bool>(StringComparer.Ordinal);
            private string _scope;

            /// <summary>已经真正抽过几次（只给探针/回归看，不参与判定）。</summary>
            internal int RollCount { get; private set; }

            /// <summary>是否存在任何缓存的结论（含别的签名）。</summary>
            internal bool HasDecision { get { return _decisions.Count > 0; } }

            /// <summary>当前缓存条数（回归用：验证 A→B→A 真的留下两条，而不是覆盖成一条）。</summary>
            internal int CachedCount { get { return _decisions.Count; } }

            /// <summary>当前缓存所属作用域（回归用）。</summary>
            internal string Scope { get { return _scope; } }

            /// <summary>
            /// 解析本次派单走向。无合格正版成品时**不调用** roll、直接返回 false（下层）。
            /// scope 应当是「世界标识 + 当日日号」；rollPercent 期望返回 0..99 的整数，
            /// <see cref="UpperGameCollectorChance"/> 为阈值。
            /// </summary>
            internal bool Resolve(string scope, string signature, bool hasQualified, Func<int> rollPercent)
            {
                if (!hasQualified) return false;

                string currentScope = scope == null ? "" : scope;
                if (!string.Equals(_scope, currentScope, StringComparison.Ordinal))
                {
                    // 跨日 / 换档：旧日缓存一律作废（作用域就是那一层，不猜哪条属于哪天）
                    _decisions.Clear();
                    _scope = currentScope;
                }

                string sig = signature == null ? "" : signature;
                bool cached;
                if (_decisions.TryGetValue(sig, out cached)) return cached;

                int roll = 100;
                if (rollPercent != null)
                {
                    try { roll = rollPercent(); }
                    catch { roll = 100; }
                }
                RollCount++;
                bool upper = roll >= 0 && roll < UpperGameCollectorChance;
                _decisions[sig] = upper;
                return upper;
            }

            internal void Reset()
            {
                _decisions.Clear();
                _scope = null;
                RollCount = 0;
            }
        }

        // ================================================================ 派单作用域（owner 帧链）
        /// <summary>
        /// 「这次调用到底算不算原版普通展柜派单」的判定状态机（纯逻辑，宿主只负责在 Harmony 里进出）。
        ///
        /// 这一版相对上一版的两处实质修补（两个重入反例都已被主模型点名）：
        ///
        ///   A. **被共享的方法自己压 owner 帧，配对只来自「上一条精确 native call wrapper」的一次性令牌。**
        ///      HandleDisplayCase / GetDisplayCaseCustomer 各自在入口（Priority.First 的 Prefix）**无条件压一帧**，
        ///      只有入口那一刻消费到 wrapper 压下的短命令牌，这一帧才置 <see cref="PairFrame.Paired"/>。
        ///      于是：宿主 wrapper 进来的那次是 paired；别的 mod 从回调里**直接**调同名方法（没有令牌）
        ///      是 unpaired 帧 —— 它照样占住栈顶，内层真实的缝 2 / 缝 3-4 只看到它，**借不到外层 paired 父帧**。
        ///      真正的内层 host 派单（另一个模组又调了一次宿主入口）走的是缝 1 的 wrapper，有自己的令牌，
        ///      所以它仍然独立工作。
        ///
        ///   B. **归属检查只看正确栈顶 + 直接且 paired 的父链，绝不扫描「最近的一个正帧」。**
        ///        paired Customer 的直接父帧必须正好是 paired Handle；
        ///        paired Factory  的直接父帧必须正好是 paired Customer（再上一层是 paired Handle）；
        ///        类别表（缝 3）与认领（缝 4）只认栈顶 paired Customer；
        ///        一次价档许可（缝 5）只认栈顶 paired Factory；
        ///        Narrow 只读**本方法自己的 paired Handle 帧**的 ledger（父帧产出对永不被内层借用）。
        ///
        /// 令牌是短命的一次性物：wrapper 在调用原方法**之前**压，目标方法入口**消费**（无论配不配对都清空），
        /// wrapper 的 finally 再清一次；压令牌时记下当时的栈顶帧 id，进入时栈顶必须仍是同一帧。
        /// 因此 Update / Audit / 预览 / 任何别处调用既弄不脏它，也不会被它误配。
        ///
        /// 资格判据（缺一即原版，全部 fail closed）：
        ///   1. 认领只在栈顶正好是 paired Customer（父链 paired）时成立，且**只能**由被织入的那条真调用点
        ///      发起、只消费一次；
        ///   2. 认领的类型必须逐字在**本选客帧捕获到的真实类别表**里；没捕获到表就是不认
        ///      （绝不拿「上一次开门的表」或裸深度凑数）；
        ///   3. factory 方法**每次进入都压一帧**：未认领的进入是 unpaired 哨兵，
        ///      于是「被认领 factory 的回调再进同名 factory」「第三方直接调同名价档函数」
        ///      都只能看到哨兵 / 拿不到许可，借不到外层标记；
        ///   4. 「放行原版走真实阈值」（<see cref="PairFrame.NativePriced"/>）与
        ///      「本模组已回答 id」（<see cref="PairFrame.Answered"/>）是**两个独立标记**，互不代替：
        ///      普通类型 claimed 只走前者（一次价档许可），专类只走后者。
        ///
        /// 快照不是「深度」而是**父帧 id**：进出用「恢复到我进入时的父帧」，
        /// 所以重复清理幂等、异常也恢复父帧，且内层退出不会清掉父帧的类别表 / 产出对。
        /// Aug 仍然整段旁路，且优先级最高。
        ///
        /// C. **交给 Harmony 的 <c>__state</c> 用「0 = 本次未登记」编码**（<see cref="EncodeEntry"/>）。
        ///    真实 0Harmony 会给 <c>__state</c> 局部发一条默认值初始化（int 即 0），而「较早的 prefix
        ///    返回 false 会跳过后面返回 bool / 带 <c>ref __result</c> 的 prefix，但 postfix / finalizer
        ///    照常执行」——于是我们的 Prefix 没跑时，后置 / 终结读到的是默认 0。若把 0 当成父帧快照，
        ///    `PopTo(0)` 会把父链整个弹光；Aug 侧则把 0 当成「之前深度 0」，一层内层退出就清掉外层 Aug。
        ///    所以所有退出 / 记产出对 / Narrow 入口都先过登记值，0 一律不动任何状态。
        /// </summary>
        internal sealed class DispatchScope
        {
            internal enum PairFrameKind
            {
                None = 0,
                /// <summary>HandleDisplayCase 的 owner 帧（该方法入口 Prefix 压；Paired = 来自缝 1 的原生调用点）。</summary>
                Handle = 1,
                /// <summary>GetDisplayCaseCustomer 的 owner 帧（入口 Prefix 压；Paired = 来自缝 2 的原生调用点）。</summary>
                Customer = 2,
                /// <summary>CreateClientByStockType 的每次进入（未认领就是 unpaired 哨兵）。</summary>
                Factory = 3,
            }

            /// <summary>短命一次性令牌的种类（**只有**精确 native call wrapper 才会压）。</summary>
            internal enum EntryToken
            {
                None = 0,
                Handle = 1,
                Customer = 2,
            }

            internal sealed class PairFrame
            {
                internal PairFrameKind Kind;
                internal int Id;
                internal int ParentId;
                /// <summary>本帧是否由精确 native call wrapper 的一次性令牌建立（false = 直接 / 重入进入）。</summary>
                internal bool Paired;
                /// <summary>Customer：本选客帧里 <c>GetDisplayCaseType()</c> 的**真实返回值**（缝 3 wrapper 捕获）。</summary>
                internal List<string> SelectedTypes;
                /// <summary>Handle：本链真正派出的 (buyer id, attractedType) 对。</summary>
                internal List<KeyValuePair<string, string>> Produced;
                /// <summary>Factory：本次调用的类型实参（原样；null 归一成 ""）。</summary>
                internal string FactoryType;
                /// <summary>Factory：本模组接管回答了 id（专类专用标记，**不**代表「走了原版价档」）。</summary>
                internal bool Answered;
                /// <summary>Factory：被认领的**普通**类型放行原版，允许在它原生价档入口剔一次相交目标件。</summary>
                internal bool NativePriced;
                /// <summary>Factory：原生价档入口还剩几次许可（原版只在方法开头调一次，用完即收）。</summary>
                internal int NativeTotalPending;
            }

            private readonly List<PairFrame> _frames = new List<PairFrame>();
            private int _nextId;
            private int _augDepth;
            private EntryToken _armed;
            private int _armedFrameId;
            private PairFrame _claimFrame;
            private string _claimType;
            private int _handleEntries;
            private int _pairedHandleEntries;
            private int _customerEntries;
            private int _pairedCustomerEntries;

            // ------------------------------------------------------------ 属性
            /// <summary>Aug 作用域内：连原始全柜分组也交回原版（优先级最高）。</summary>
            internal bool VanillaOnly { get { return _augDepth > 0; } }

            /// <summary>
            /// 栈顶正好是「本方法自己的 paired Handle 帧」（且不在 Aug 里）。
            /// 注意：这只是**必要不充分**条件 —— 真正的派单资格见 <see cref="EnterFactory"/>。
            /// </summary>
            internal bool ShowcaseDispatch { get { return OwnedDispatch; } }

            /// <summary>栈顶正好是「本方法自己的 paired Handle 帧」—— Narrow / 审计只认这一帧。</summary>
            internal bool OwnedDispatch
            {
                get { return _augDepth == 0 && TopIsPairedHandle(); }
            }

            /// <summary>栈顶正好是「本方法自己的 paired Customer 帧」（缝 3 组装与写表的前提）。</summary>
            internal bool OwnsSelectedTypes
            {
                get { return _augDepth == 0 && TopIsPairedCustomer(); }
            }

            /// <summary>当前帧数（只给回归 / 诊断看，不参与任何判定）。</summary>
            internal int FrameCount { get { return _frames.Count; } }

            /// <summary>入口计数（只给回归 / 审计看：证明 entry 补丁真的跑过、配对了几次）。</summary>
            internal int HandleEntries { get { return _handleEntries; } }
            internal int PairedHandleEntries { get { return _pairedHandleEntries; } }
            internal int CustomerEntries { get { return _customerEntries; } }
            internal int PairedCustomerEntries { get { return _pairedCustomerEntries; } }

            // ------------------------------------------------------------ 一次性令牌（精确 native call wrapper 压）
            /// <summary>
            /// 缝 1 的 wrapper 在调用 <c>ShowcaseHelper.HandleDisplayCase()</c> **之前**压的令牌。
            /// 短命、一次性：只能被紧随其后的那次方法入口消费；wrapper 的 finally 还会再清一次。
            /// </summary>
            internal void ArmHandleEntry()
            {
                _armed = EntryToken.Handle;
                _armedFrameId = TopId();
            }

            /// <summary>缝 2 的 wrapper 压的令牌（选客帧）。</summary>
            internal void ArmCustomerEntry()
            {
                _armed = EntryToken.Customer;
                _armedFrameId = TopId();
            }

            /// <summary>
            /// 缝 2 的 wrapper 专用：只有栈顶正好是 paired Handle 帧（本方法自己的真派单）才压令牌。
            /// 返回 false 时 wrapper 直接调原方法 —— 内层选客帧就是 unpaired（借不到父帧）。
            /// </summary>
            internal bool ArmCustomerEntryFromOwnedDispatch()
            {
                if (!OwnedDispatch) return false;
                ArmCustomerEntry();
                return true;
            }

            /// <summary>清掉还没被消费的令牌（wrapper 的 finally 用；可重复调用）。</summary>
            internal void ClearArmedEntry()
            {
                _armed = EntryToken.None;
                _armedFrameId = 0;
            }

            /// <summary>消费令牌：种类必须对上，且压令牌之后栈顶没被别人动过（否则丢弃）。</summary>
            private bool TakeArmedEntry(EntryToken kind)
            {
                EntryToken armed = _armed;
                int at = _armedFrameId;
                _armed = EntryToken.None;
                _armedFrameId = 0;
                return armed == kind && at == TopId();
            }

            // ------------------------------------------------------------ 方法入口（owner 帧，每次进入都压）
            /// <summary>
            /// <c>HandleDisplayCase()</c> 的**每次进入**：无条件压一帧 Handle。
            /// <paramref name="paired"/> 只在「消费到缝 1 wrapper 的令牌」时为真；
            /// 直接 / 重入进入（没有令牌）是 unpaired 帧，它占住栈顶，内层接缝借不到外层。
            /// 返回父帧 id 快照：宿主必须先用 <see cref="EncodeEntry"/> 登记进 <c>__state</c>，
            /// Finalizer 只认**登记过**的值（<see cref="ExitHandleState"/>；0 = 本次未登记，不动栈）。
            /// </summary>
            internal int EnterHandle(out bool paired)
            {
                bool token = TakeArmedEntry(EntryToken.Handle);
                paired = token && _augDepth == 0;
                int snapshot = Push(PairFrameKind.Handle, null);
                PairFrame frame = Top;
                if (frame != null && frame.Kind == PairFrameKind.Handle) frame.Paired = paired;
                _handleEntries++;
                if (paired) _pairedHandleEntries++;
                return snapshot;
            }

            /// <summary>
            /// 退出 Handle 帧（快照 = 进入时的父帧 id；可重复调用、异常也恢复）。
            /// 这是**原生快照**形式，只由 <see cref="ExitHandleState"/> 与回归调用；宿主补丁一律走登记值形式。
            /// </summary>
            internal void ExitHandle(int snapshot)
            {
                PopTo(snapshot);
            }

            /// <summary>
            /// <c>GetDisplayCaseCustomer()</c> 的**每次进入**：无条件压一帧 Customer。
            /// paired 要求「消费到缝 2 wrapper 的令牌」**且**直接父帧正好是 paired Handle 帧。
            /// 返回父帧 id 快照，交给 <see cref="ExitCustomerState"/> 恢复（0 = 本次未登记，不动栈）。
            /// </summary>
            internal int EnterCustomer(out bool paired)
            {
                bool token = TakeArmedEntry(EntryToken.Customer);
                paired = token && OwnedDispatch;      // 判定在 Push 之前：看的就是进入时的栈顶
                int snapshot = Push(PairFrameKind.Customer, null);
                PairFrame frame = Top;
                if (frame != null && frame.Kind == PairFrameKind.Customer) frame.Paired = paired;
                _customerEntries++;
                if (paired) _pairedCustomerEntries++;
                return snapshot;
            }

            /// <summary>退出选客帧（原生快照形式，宿主走 <see cref="ExitCustomerState"/>）。</summary>
            internal void ExitCustomer(int snapshot)
            {
                PopTo(snapshot);
            }

            /// <summary>进入 Aug 作用域，返回进入前的深度快照。</summary>
            internal int EnterAug()
            {
                int snapshot = _augDepth;
                _augDepth = snapshot + 1;
                return snapshot;
            }

            /// <summary>恢复 Aug 深度（原生快照形式，宿主走 <see cref="ExitAugState"/>）。可重复调用（幂等）。</summary>
            internal void ExitAug(int snapshot)
            {
                _augDepth = snapshot < 0 ? 0 : snapshot;
            }

            // ------------------------------------------------------------ 栈与帧
            private PairFrame Top { get { return _frames.Count == 0 ? null : _frames[_frames.Count - 1]; } }

            private int TopId()
            {
                PairFrame top = Top;
                return top == null ? 0 : top.Id;
            }

            private int Push(PairFrameKind kind, string factoryType)
            {
                PairFrame parent = Top;
                PairFrame frame = new PairFrame();
                frame.Kind = kind;
                frame.Id = ++_nextId;
                frame.ParentId = parent == null ? 0 : parent.Id;
                frame.FactoryType = factoryType;
                if (kind == PairFrameKind.Handle)
                    frame.Produced = new List<KeyValuePair<string, string>>();
                _frames.Add(frame);
                DropClaim();     // 任何一次新进帧都作废没被消费的 claim：异常 / 重入都不残留
                return frame.ParentId;
            }

            private void PopTo(int parentId)
            {
                int target = parentId < 0 ? 0 : parentId;
                while (_frames.Count > 0 && _frames[_frames.Count - 1].Id != target)
                    _frames.RemoveAt(_frames.Count - 1);
                DropClaim();
            }

            private void DropClaim()
            {
                _claimFrame = null;
                _claimType = null;
            }

            private PairFrame FindById(int id)
            {
                for (int i = 0; i < _frames.Count; i++)
                    if (_frames[i].Id == id) return _frames[i];
                return null;
            }

            /// <summary>
            /// **诊断专用**（不参与任何判定）：栈上第 <paramref name="depth"/> 帧（0 = 栈顶）
            /// 如果是选客帧，返回它绑到的类别表条数；不是选客帧或还没绑表返回 -1。
            /// 回归用它验证「内层 / 重入的选客帧改不了父帧的表」。
            /// </summary>
            internal int CustomerTypeSlotsAt(int depth)
            {
                int i = _frames.Count - 1 - depth;
                if (i < 0 || i >= _frames.Count) return -1;
                PairFrame frame = _frames[i];
                if (frame.Kind != PairFrameKind.Customer) return -1;
                return frame.SelectedTypes == null ? -1 : frame.SelectedTypes.Count;
            }

            /// <summary>栈顶正好是 paired Handle 帧。</summary>
            private bool TopIsPairedHandle()
            {
                PairFrame top = Top;
                return top != null && top.Kind == PairFrameKind.Handle && top.Paired;
            }

            /// <summary>
            /// 栈顶正好是 paired Customer 帧，且它的**直接父帧**正好是 paired Handle 帧。
            /// 只走这一条直接父链 —— 不扫描更远的帧、也不接受「最近的一个正帧」。
            /// </summary>
            private bool TopIsPairedCustomer()
            {
                PairFrame top = Top;
                if (top == null || top.Kind != PairFrameKind.Customer || !top.Paired) return false;
                PairFrame parent = FindById(top.ParentId);
                return parent != null && parent.Kind == PairFrameKind.Handle && parent.Paired;
            }

            // ------------------------------------------------------------ 类别表（绑在选客帧上，来自真实返回值）
            /// <summary>
            /// 记下**本选客帧里 <c>GetDisplayCaseType()</c> 的真实返回值**（本模组的专类组装也走这里）。
            ///
            /// 只有栈顶正好是「本方法自己的 paired Customer 帧」时才记 —— paired 只可能来自缝 2 的一次性令牌，
            /// 所以：预览（ClienteleUIManager 直接调）记不进来；同链回调再调一次也记不进来；
            /// 直接 / 重入进入的 unpaired 选客帧同样记不进来（借不到父帧的表，也写不进父帧）。
            /// 一个选客帧**只绑一次**：先绑的真实返回值赢。
            /// </summary>
            internal void NoteCustomerTypes(List<string> types)
            {
                if (types == null) return;
                if (!OwnsSelectedTypes) return;
                PairFrame customer = Top;
                if (customer.SelectedTypes != null) return;
                customer.SelectedTypes = new List<string>(types);
            }

            /// <summary>
            /// 某一专类是否真的进了**本链**的真实类别表（决定普通组估值要不要剔那几件）。
            /// 链路只看「栈顶 paired Factory → 直接父 paired Customer → 直接父 paired Handle」，
            /// 不扫描、也不借父。
            /// </summary>
            internal bool KindTakesEffect(ArcadeKind kind)
            {
                string group = ArcShowcasePolicy.GroupType(kind);
                if (group == null) return false;
                PairFrame factory = OwnedFactory();
                if (factory == null) return false;
                PairFrame customer = FindById(factory.ParentId);
                if (customer == null || customer.SelectedTypes == null) return false;
                return Contains(customer.SelectedTypes, group);
            }

            // ------------------------------------------------------------ 选客调用点的精确认领
            /// <summary>
            /// 由**被织入的原版选客调用点**发起认领 —— <c>GetDisplayCaseCustomer</c> 里那句
            /// <c>call ShowcaseHelper.CreateClientByStockType(string)</c> 已被换成同签名 wrapper。
            /// 只认栈顶 paired Customer（直接父帧必须是 paired Handle）+ 类型必须逐字在
            /// **本选客帧的真实类别表**里；任何别处（第三方直接调用、普通 shopper、预览、Aug、
            /// 嵌套 / 重入的选客帧）都认领不了。
            /// </summary>
            internal void ClaimSelectedType(string type)
            {
                if (string.IsNullOrEmpty(type)) return;
                if (!OwnsSelectedTypes) return;
                PairFrame customer = Top;
                if (customer.SelectedTypes == null) return;             // 没捕获到本次真实类别表：不认
                if (!Contains(customer.SelectedTypes, type)) return;    // 不是本次选中的类型：不认
                _claimFrame = customer;
                _claimType = type;
            }

            /// <summary>丢弃尚未被消费的认领（wrapper 的 finally 用；可重复调用）。</summary>
            internal void AbandonClaim()
            {
                DropClaim();
            }

            /// <summary>
            /// **每次进入** <c>CreateClientByStockType</c> 都调用：无条件压一帧 factory。
            ///
            /// <paramref name="paired"/> 为 true 表示这次进入正好是被选客调用点认领到的那一次
            /// （栈顶 paired Customer + 真实类别表命中 + 认领逐字相等，且只消费一次）；false 表示这是一次
            /// **unpaired 哨兵** —— 它照样占住栈顶，于是它的回调再进同名 factory、
            /// 或者第三方在它里面直接调同名价档函数，都借不到外层被认领那一帧的标记。
            ///
            /// 返回值是父帧 id 快照，交给 <see cref="ExitFactoryState"/> 恢复（0 = 本次未登记，不动栈）。
            /// </summary>
            internal int EnterFactory(string type, out bool paired)
            {
                paired = false;
                string t = type == null ? "" : type;
                if (!string.IsNullOrEmpty(t) && OwnsSelectedTypes)
                {
                    PairFrame customer = Top;
                    if (_claimFrame != null && ReferenceEquals(_claimFrame, customer)
                        && _claimType != null && string.Equals(_claimType, t, StringComparison.Ordinal)
                        && customer.SelectedTypes != null && Contains(customer.SelectedTypes, t))
                    {
                        paired = true;
                    }
                }
                // Push 里 DropClaim：认领只消费一次（同链再想进第二次时栈顶也已不是选客帧）
                int snapshot = Push(PairFrameKind.Factory, t);
                PairFrame frame = Top;
                if (frame != null && frame.Kind == PairFrameKind.Factory) frame.Paired = paired;
                return snapshot;
            }

            /// <summary>退出 factory 帧（原生快照形式，宿主走 <see cref="ExitFactoryState"/>）。</summary>
            internal void ExitFactory(int snapshot)
            {
                PopTo(snapshot);
            }

            // ------------------------------------------------------------ Harmony __state 登记值（0 = 本次未登记）
            /// <summary>
            /// 把「进入时的父帧快照」编码成交给 Harmony <c>__state</c> 的登记值：**父快照 + 1**。
            ///
            /// 为什么必须错开 1：真实 0Harmony 的 <c>MethodCreator</c> 在**方法入口**就给 <c>__state</c>
            /// 局部变量发了一条默认值初始化（`config.AddCodes(GenerateVariableInit(local))`，int 即 0），
            /// 而 Prefix / Postfix / Finalizer 的生成是分开的：`AffectsOriginal` 为真的 prefix
            /// （返回 bool、或有 `ref __result` 这类注入）会被 `ldloc runOriginal; brfalse skip` 包住，
            /// **较早的 prefix 一旦返回 false，这些 prefix 整段跳过**；但 `AddPostfixes` / `AddFinalizers`
            /// 生成在 skip 标签之后，**照常执行**。
            /// 所以「我们的 Prefix 没跑」时，后置 / 终结拿到的就是默认 0 —— 若把 0 当成「父帧快照 0」
            /// 去恢复，就会 `PopTo(0)` 把父链整个弹光；Aug 侧则把 0 当成「之前深度 0」，一层内层退出
            /// 就清掉外层 Aug。`Priority.First` 只决定同一优先级内的相对顺序，**不保证我们的补丁最早**。
            ///
            /// 于是约定：**0 = 本次调用没有登记**（谁都不许动帧、动 Aug 深度、记产出对），
            /// n &gt; 0 = 进入时的父帧快照 + 1。所有 postfix / finalizer 一律先过这个编码。
            /// </summary>
            internal int EncodeEntry(int parentSnapshot)
            {
                return parentSnapshot + 1;
            }

            /// <summary>
            /// 登记值是否**正好指向栈顶这一帧**（本次调用自己压的那一帧）。
            /// 0 / 负数一律 false：没登记就不许碰任何帧（也就不可能读到父帧的类别表或 ledger）。
            /// </summary>
            private bool OwnsEntryState(int entryState, PairFrameKind kind)
            {
                if (entryState <= 0) return false;
                PairFrame top = Top;
                return top != null && top.Kind == kind && top.ParentId == entryState - 1;
            }

            /// <summary>
            /// Handle 的 Finalizer：只有本次调用**登记过**（entryState &gt; 0）才按父帧快照恢复。
            /// 返回 false = 本次没登记，帧栈一个字都没动。
            /// </summary>
            internal bool ExitHandleState(int entryState)
            {
                if (entryState <= 0) return false;
                ExitHandle(entryState - 1);
                return true;
            }

            /// <summary>选客的 Finalizer：同 <see cref="ExitHandleState"/>（未登记不动栈）。</summary>
            internal bool ExitCustomerState(int entryState)
            {
                if (entryState <= 0) return false;
                ExitCustomer(entryState - 1);
                return true;
            }

            /// <summary>factory 的 Finalizer：同 <see cref="ExitHandleState"/>（未登记不动栈）。</summary>
            internal bool ExitFactoryState(int entryState)
            {
                if (entryState <= 0) return false;
                ExitFactory(entryState - 1);
                return true;
            }

            /// <summary>
            /// Aug 的 Finalizer：只有本次调用登记过才恢复进入前的深度。
            /// 未登记（默认 0）时**不能**按「深度 0」恢复 —— 那会把外层 Aug 一起清掉。
            /// </summary>
            internal bool ExitAugState(int entryState)
            {
                if (entryState <= 0) return false;
                ExitAug(entryState - 1);
                return true;
            }

            /// <summary>
            /// factory 的 Postfix：只有登记值正好指向**本次调用自己压的 factory 帧**才记产出对。
            /// 本次没登记（默认 0）或栈顶已经不是这一帧时一律不记 —— 绝不拿外层链的帧凑数。
            /// </summary>
            internal bool RecordFactoryResultState(int entryState, string type, string clientId)
            {
                if (!OwnsEntryState(entryState, PairFrameKind.Factory)) return false;
                RecordFactoryResult(type, clientId);
                return true;
            }

            /// <summary>
            /// 宿主 Narrow 用：**只认本次调用自己那一帧**派出的对。
            /// entryState 是入口 Prefix 填进 Harmony <c>__state</c> 的登记值：
            /// 0 = 本次未登记 → 空表（不收窄，也读不到父帧 ledger）；
            /// 登记值还必须与栈顶帧的父 id 对得上，且栈顶必须是 paired Handle 帧（不在 Aug）。
            /// </summary>
            internal List<KeyValuePair<string, string>> ProducedPairsForEntry(int entryState)
            {
                if (!OwnsEntryState(entryState, PairFrameKind.Handle))
                    return new List<KeyValuePair<string, string>>();
                return ProducedPairsOwned();
            }

            /// <summary>
            /// 栈顶正好是「paired Factory + 直接且 paired 的 Customer 父帧 + 直接且 paired 的 Handle 父帧」
            /// 时返回该 factory 帧；任何别的情形返回 null（fail closed）。
            /// </summary>
            private PairFrame OwnedFactory()
            {
                if (_augDepth > 0) return null;
                PairFrame top = Top;
                if (top == null || top.Kind != PairFrameKind.Factory || !top.Paired) return null;
                PairFrame customer = FindById(top.ParentId);
                if (customer == null || customer.Kind != PairFrameKind.Customer || !customer.Paired) return null;
                PairFrame handle = FindById(customer.ParentId);
                if (handle == null || handle.Kind != PairFrameKind.Handle || !handle.Paired) return null;
                return top;
            }

            /// <summary>
            /// 本模组**接管回答了来客 id**（专类专用），宿主在设好 __result 之后调用。
            /// 这个标记与「放行原版走真实阈值」（<see cref="MarkNativePassthrough"/>）是两个独立标记。
            /// 只在栈顶是被认领的 factory 时记（unpaired 哨兵即使被误调也不记）。
            /// </summary>
            internal void MarkAnswered()
            {
                PairFrame factory = Top;
                if (factory != null && factory.Kind == PairFrameKind.Factory && factory.Paired) factory.Answered = true;
            }

            /// <summary>
            /// 被认领的**普通**类型放行原版：它要走真实原版阈值（145 / 350 / 吸引力 400 …），
            /// 宿主只允许在它**原生那次** <c>GetTypeTotalValue(type)</c> 上剔一次相交目标件。
            ///
            /// 允许条件很窄：当前 factory 帧必须是被认领的那一次，且类型实参**不是**本模组两个专类
            /// （专类由本模组直接回答、根本不进原版价档，也就不存在剔除）。
            /// 许可只发一次（<see cref="PairFrame.NativeTotalPending"/>），所以同一次 factory 里
            /// 第二次直接调同名价档函数拿不到许可，也不会误剔。
            /// </summary>
            internal void MarkNativePassthrough()
            {
                PairFrame frame = Top;
                if (frame == null || frame.Kind != PairFrameKind.Factory) return;
                if (!frame.Paired) return;
                if (IsArcadeGroupType(frame.FactoryType)) return;
                frame.NativePriced = true;
                frame.NativeTotalPending = 1;
            }

            /// <summary>
            /// 取一次「可剔除」许可：只有当栈顶正好是**被认领的普通 factory（父链 paired）**、类型逐字相等、
            /// 许可还没用完时才成立（成立即消费）。任何别的地方返回 false → 调用方必须原样走原版。
            /// </summary>
            internal bool TryTakeNativePricedTotal(string type)
            {
                if (string.IsNullOrEmpty(type)) return false;
                PairFrame frame = OwnedFactory();
                if (frame == null || !frame.NativePriced) return false;
                if (!string.Equals(frame.FactoryType, type, StringComparison.Ordinal)) return false;
                if (frame.NativeTotalPending <= 0) return false;
                frame.NativeTotalPending--;
                return true;
            }

            private static bool IsArcadeGroupType(string type)
            {
                if (string.IsNullOrEmpty(type)) return false;
                return string.Equals(type, ArcShowcasePolicy.TypeGame, StringComparison.Ordinal)
                    || string.Equals(type, ArcShowcasePolicy.TypeHardware, StringComparison.Ordinal);
            }

            /// <summary>
            /// 记下本链真正派出的 (buyer id, attractedType) 对 —— 只有「本模组接管回答」的那次才记。
            /// 记在哪一帧：栈顶 paired Factory → 直接父 paired Customer → 直接父 paired Handle 的 ledger。
            /// 收货谓词收窄只认这些对：别处返回的同名 id 一律不碰。
            /// </summary>
            internal void RecordFactoryResult(string type, string clientId)
            {
                if (string.IsNullOrEmpty(clientId)) return;
                PairFrame factory = OwnedFactory();
                if (factory == null || !factory.Answered) return;
                if (!string.Equals(factory.FactoryType, type, StringComparison.Ordinal)) return;
                PairFrame customer = FindById(factory.ParentId);
                PairFrame handle = customer == null ? null : FindById(customer.ParentId);
                if (handle == null || handle.Kind != PairFrameKind.Handle || !handle.Paired) return;
                if (handle.Produced == null) handle.Produced = new List<KeyValuePair<string, string>>();
                for (int i = 0; i < handle.Produced.Count; i++)
                {
                    if (string.Equals(handle.Produced[i].Key, clientId, StringComparison.Ordinal)
                        && string.Equals(handle.Produced[i].Value, type, StringComparison.Ordinal)) return;
                }
                handle.Produced.Add(new KeyValuePair<string, string>(clientId, type));
            }

            /// <summary>
            /// **本方法自己这一帧**（栈顶 paired Handle）派出的 (buyer id, attractedType) 对快照。
            /// 内部原语：宿主 Narrow 走 <see cref="ProducedPairsForEntry"/>（先验本次调用的登记值，
            /// 再落到这里），于是父帧的 ledger 永不被内层 / 被跳过的那次调用借用。
            /// </summary>
            internal List<KeyValuePair<string, string>> ProducedPairsOwned()
            {
                PairFrame top = Top;
                if (!OwnedDispatch || top == null || top.Produced == null)
                    return new List<KeyValuePair<string, string>>();
                return new List<KeyValuePair<string, string>>(top.Produced);
            }

            private static bool Contains(List<string> list, string value)
            {
                if (list == null) return false;
                for (int i = 0; i < list.Count; i++)
                    if (string.Equals(list[i], value, StringComparison.Ordinal)) return true;
                return false;
            }

            /// <summary>回到干净状态（载入 / 新档）。</summary>
            internal void Reset()
            {
                _frames.Clear();
                DropClaim();
                ClearArmedEntry();
                _nextId = 0;
                _augDepth = 0;
                _handleEntries = 0;
                _pairedHandleEntries = 0;
                _customerEntries = 0;
                _pairedCustomerEntries = 0;
            }
        }

        // ================================================================ 普通组派单估值修正
        /// <summary>
        /// 普通实际派单里，哪些下标必须从「当前普通类型」的总值里剔除。
        ///
        /// 判据是三条同时成立：
        ///   · <c>items[i].Kind != None</c> —— 这件货已经被我们的专类接走；
        ///   · 对应专类**本次确实生效**（<paramref name="gameTakesEffect"/> /
        ///     <paramref name="hardwareTakesEffect"/>：本次派单的类型表里真的有这个专类）。
        ///     专类被名额挤掉、或者因为价值非正被丢掉时，这些货仍然算在原版那一组里，
        ///     此时再剔除就会让「柜上的货谁都不算」→ 原版派单被我们虚降档；
        ///   · <c>countsAs[i]</c> —— 按原版 <c>ShowcaseHelper.CountsAsDisplayType</c> 的口径，
        ///     宿主本来会把它算进这个普通类型（直接类型命中，或 type == MATERIAL 时的 ENERGY_CELL）。
        ///
        /// 这里**不**按分组价扣减，也不碰 145 / 350 / 吸引力 400 任何档位 ——
        /// 只把电玩自己那几件的贡献从估值输入里拿掉，档位判断仍完全由原版代码做。
        /// countsAs 由宿主现场算（原版 CountsAsDisplayType 是 private），策略层不复制类型清单。
        /// </summary>
        internal static List<int> TrimmedIndexes(
            List<ShowcaseItemInfo> items, IList<bool> countsAs,
            bool gameTakesEffect, bool hardwareTakesEffect)
        {
            List<int> result = new List<int>();
            if (items == null || countsAs == null) return result;
            int n = Math.Min(items.Count, countsAs.Count);
            for (int i = 0; i < n; i++)
            {
                ArcadeKind kind = items[i].Kind;
                if (kind == ArcadeKind.None) continue;
                if (kind == ArcadeKind.Game && !gameTakesEffect) continue;
                if (kind == ArcadeKind.Hardware && !hardwareTakesEffect) continue;
                if (!countsAs[i]) continue;
                result.Add(i);
            }
            return result;
        }

        /// <summary>
        /// 修正后的普通类型总值：逐件按原版口径求和并**逐件转 int**
        /// （原版 <c>GetTypeTotalValue</c> 是 <c>num += (int)GetCurrentValue(...)</c>，
        /// 不是「先求和再截断」；这里必须保持同一顺序，否则 144/145、349/350 这类边界会差 1）。
        /// perItemValues 必须与 items 一一对应，且已按原版参数
        /// <c>(useRetailMarkup: false, withChild: true, includeEvents: true, forceMarkup: false, 0L)</c> 取值。
        /// </summary>
        internal static int TrimmedTotal(List<int> trimmedIndexes, int[] perItemValues, IList<bool> countsAs)
        {
            if (perItemValues == null) return 0;
            int total = 0;
            HashSet<int> skip = new HashSet<int>();
            if (trimmedIndexes != null)
                for (int i = 0; i < trimmedIndexes.Count; i++) skip.Add(trimmedIndexes[i]);

            for (int i = 0; i < perItemValues.Length; i++)
            {
                if (skip.Contains(i)) continue;
                if (countsAs != null && i < countsAs.Count && !countsAs[i]) continue;
                total += perItemValues[i];
            }
            return total;
        }

        // ================================================================ 本次实例的收货谓词
        /// <summary>
        /// 只对**这次派出来的那个实例**决定收货谓词 —— exact buyer id 与 attractedType 双校验，缺一不可。
        ///
        /// 为什么必须双校验：attractedType 只说明「按哪一组派出去」，而普通散客池里的同名工厂
        /// （arc_gamer / arc_hardware_nerd）本来也卖这两类货；只认 attractedType 会误改普通实例。
        /// buyer id 不匹配就一律 None，宿主据此**不碰**它的收货列表与谓词。
        ///
        /// 谓词内容（由宿主映射成真实委托）：
        ///   · 下层游戏 → 盒装游戏成品（正盗、新旧都收）；
        ///   · 上层游戏 → 真实正版盒装成品（读 realCondition，不看公开伪装层，不挡成色）；
        ///   · 硬件     → 显卡 / 内存（不含整机终端）。
        /// id 常量由宿主传入，策略层不引用 ArcClients，保证本文件能离线编译。
        /// </summary>
        internal static AcceptPredicate PredicateFor(
            string buyerId, string attractedType,
            string idGamer, string idUpperGameCollector, string idHardwareNerd)
        {
            if (string.IsNullOrEmpty(buyerId) || string.IsNullOrEmpty(attractedType)) return AcceptPredicate.None;

            if (string.Equals(attractedType, TypeGame, StringComparison.Ordinal))
            {
                if (!string.IsNullOrEmpty(idUpperGameCollector)
                    && string.Equals(buyerId, idUpperGameCollector, StringComparison.Ordinal))
                    return AcceptPredicate.RealGenuineBoxedGame;
                if (!string.IsNullOrEmpty(idGamer)
                    && string.Equals(buyerId, idGamer, StringComparison.Ordinal))
                    return AcceptPredicate.BoxedGame;
                return AcceptPredicate.None;
            }

            if (string.Equals(attractedType, TypeHardware, StringComparison.Ordinal))
            {
                if (!string.IsNullOrEmpty(idHardwareNerd)
                    && string.Equals(buyerId, idHardwareNerd, StringComparison.Ordinal))
                    return AcceptPredicate.HardwarePart;
                return AcceptPredicate.None;
            }

            return AcceptPredicate.None;
        }
    }
}
