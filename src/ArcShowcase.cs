using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 展柜客流接入层 —— 把「电玩的盒装游戏 / 显卡内存」接进原版展柜计客，
    /// 其余一律让位给原版（ShowcaseHelper / StoreClientManager / PlayerStore）。
    ///
    /// 前两条边与「实际选中 → factory」「factory → 原生价档」都在**真实原版 call 指令**上窄织入
    /// （把那条 call 换成同签名 wrapper，见 <see cref="ArcShowcaseSeams"/>）。被共享的方法
    /// （HandleDisplayCase / GetDisplayCaseCustomer）**自己在入口压 owner 帧**，wrapper 只压一枚
    /// 短命一次性令牌，方法入口消费到它才置 paired —— 于是别的 mod 从回调里直接 / 重入调同名方法
    /// 只能拿到 unpaired 帧，借不到外层正链；真正的内层 host 派单有自己的令牌，仍然独立工作。
    ///
    /// 接入的原版入口（都只加**窄**补丁，不重写调用链）：
    ///   1. StoreClientManager.HandleShowcaseClient() ← **宿主调用点**：展柜真正开门派单的唯一入口
    ///                                                  （原版只有它调 ShowcaseHelper.HandleDisplayCase()）。
    ///                                                  缝 1 只替换那句 call，wrapper 压 Handle 入口令牌。
    ///   2. ShowcaseHelper.HandleDisplayCase()        ← 派单调用点：入口 Prefix（Priority.First）压 owner 帧；
    ///                                                  缝 2 只替换它那句 call GetDisplayCaseCustomer()（压选客入口令牌）；
    ///                                                  Postfix 只做**本帧**候选收窄。
    ///   3. ShowcaseHelper.GetDisplayCaseCustomer()   ← **选客调用点**：入口 Prefix 压 owner 帧；
    ///                                                  缝 3 替换它那句 GetDisplayCaseType()（拥有正链时组装专类并绑真实返回值），
    ///                                                  缝 4 替换它那句 CreateClientByStockType(type)（同签名 wrapper 里认领）。
    ///   4. ShowcaseHelper.GetDisplayCaseType()       ← 共享方法，**不再挂任何全局 Prefix**。
    ///                                                  类别组装只发生在缝 3 与 ClienteleUIManager.RefreshUI 的预览缝；
    ///                                                  Aug / 无目标货 / 第三方 / 未配对调用一律原版原值。
    ///   5. ShowcaseHelper.CreateClientByStockType() ← 「类型 → 来客 id」映射。每次进入都压一帧；
    ///                                                  只有被缝 4 认领的那一次才可能接管：
    ///                                                  两个专类常量直接回答 id，其余类型**原样跑原版阈值**。
    ///   6. ShowcaseHelper.GetTypeTotalValue()       ← 普通组派单档位（144/145、349/350 …）的估值输入。
    ///                                                  缝 5 只替换 CreateClientByStockType 里那句原生 call；
    ///                                                  只有「被认领的普通 factory」拿到一次性许可时才剔
    ///                                                  「已归专类、且宿主本来会计入该类型」的那几件，
    ///                                                  档位判断本身完全交回原版。
    ///   7. TypeHelper.GetTypeDisplayName()          ← 专类显示名的极窄短路（避免 type_xxx 蓝字）。
    ///   8. ShowcaseHelper.CreateDisplayCaseAugBuyer() ← Aug 伪装链，整段旁路（连原始全柜分组也交回原版）。
    ///   9. CommonTooltipHelper.CreateItemTypeTooltip(RichTextBuilder, GameItem)
    ///                                               ← 只给两个专类对象**追加**一行「 [游戏] / [硬件]」；
    ///                                                  原版类型行一条不动、不替换，也不透露真伪/成色。
    ///  10. ClienteleUIManager.RefreshUI()           ← 预览缝（只展示，不计入五条生产缝）：
    ///                                                  替换它第 71 行那句 GetDisplayCaseType()，
    ///                                                  仅让客流预览显示专类；不读真伪、不抽签、不认领、不绑帧。
    ///
    /// 物品侧的归属**只**看已发布物品身份（见 <see cref="KindOf"/>）：
    ///   · ArcDiscs.Titles / ArcHardware.Parts 的**整键**（旧档没有标签也认得出来）；
    ///   · 工厂打的私有标签 TagGameGoods / TagHardwareGoods 只是**工厂标记**，不参与识别 ——
    ///     否则未知 id / 别的模组 / 缺 id 的货只要带着同名标签就会变成专类，还会污染收货谓词与 tooltip。
    ///   绝不按前缀认货 —— 别的模组叫 gd_g_* / hw_gpu_* 的物品一律留在原版路径。
    ///
    /// 刻意**没有**做的事：
    ///   · 不新增第二套来客队列，不往 StoreClientList.generalPool 加权重（普通散客池一字不动）；
    ///   · 不改存档结构：派单记忆（ArcShowcasePolicy.RouteMemory）只在内存里，
    ///     换档靠「载入 / 新游戏 hook + PlayerStore 实例变化」重置，不靠共享日号跨档复用；
    ///   · 不预览一次开奖：预览路径不调用任何随机（只有真正派单才抽，且同一签名只抽一次）。
    /// </summary>
    internal static class ArcShowcase
    {
        private static readonly ArcShowcasePolicy.RouteMemory _route = new ArcShowcasePolicy.RouteMemory();
        /// <summary>
        /// 派单作用域状态机（Handle / Customer / factory 三种 **owner 帧** + Aug 旁路）。
        /// 两个被共享的方法在**自己的入口**压帧，缝 1 / 缝 2 的 wrapper 只压一枚短命一次性令牌：
        /// 只有「原生 call → wrapper → 方法入口消费令牌」这一条路才置 paired，其余（直接 / 重入）都是 unpaired。
        /// 选客帧的类别表由缝 3 绑真实返回值（组装也只在那一处），认领由缝 4 发起，
        /// factory 每次进入都压帧（缝 5 只在被认领的普通 factory 里生效）。
        /// 类别表与本次派出的 (buyer id, type) 对都挂在帧实例上，**没有全局 last list**；
        /// 归属检查只看栈顶与直接且 paired 的父链。
        /// </summary>
        internal static readonly ArcShowcasePolicy.DispatchScope Scope = new ArcShowcasePolicy.DispatchScope();
        private static bool _audited;
        private static bool _hooked;
        private static Dictionary<string, ArcadeKind> _published;

        // ---- 派单记忆的「世界」归属（不写档，只在内存里）
        private static PlayerStore _routeWorld;
        private static long _routeWorldToken;
        private static long _nextWorldToken = 1;

        /// <summary>
        /// 挂上「每次载入 / 新游戏」的重置点。
        ///
        /// 为什么必须在 hook 里重置：展柜派单结论是抽签出来的，同一档里反复预览/反复派单不能重抽；
        /// 但**跨档**绝不允许复用 —— 两个存档的第 12 天长得一模一样，只靠日号做作用域会直接串档。
        /// 所以换档有两道保险：载入/新游戏 hook 主动重置 + <see cref="WorldToken"/> 里按
        /// <c>PlayerStore.Instance</c> 实例变化再兜一次（宿主读档时 <c>PlayerStore.ResetData()</c> 置空并重建）。
        /// </summary>
        internal static void Register()
        {
            if (_hooked) return;
            try
            {
                ModHook.OnGameLoadedNormal += OnWorldChanged;
                ModHook.OnGameLoadedLate += OnWorldChanged;
                ModHook.OnNewGameStarted += OnNewGameStarted;
                _hooked = true;
            }
            catch (Exception e) { ArcLog.Error("ArcShowcase.Register hook failed", e); }
        }

        private static void OnWorldChanged()
        {
            try
            {
                _routeWorld = null;
                _routeWorldToken = 0;
                _route.Reset();
                Scope.Reset();
                ArcLog.Info("showcase route memory reset (game loaded)");
            }
            catch (Exception e) { ArcLog.Warn("showcase route reset failed: " + e.Message); }
        }

        private static void OnNewGameStarted(string scenarioId)
        {
            try
            {
                _routeWorld = null;
                _routeWorldToken = 0;
                _route.Reset();
                Scope.Reset();
                ArcLog.Info("showcase route memory reset (new game: " + scenarioId + ")");
            }
            catch (Exception e) { ArcLog.Warn("showcase route reset failed: " + e.Message); }
        }

        /// <summary>当前玩家世界的一次性标识；实例一变就重置派单记忆并换一个新标识。</summary>
        private static long WorldToken()
        {
            PlayerStore store = null;
            try { store = PlayerStore.Instance; } catch { }
            if (!ReferenceEquals(store, _routeWorld))
            {
                _routeWorld = store;
                _routeWorldToken = (store == null) ? 0 : _nextWorldToken++;
                _route.Reset();
                ArcLog.Info("showcase route world -> #" + _routeWorldToken);
            }
            return _routeWorldToken;
        }

        /// <summary>展柜当前摆着的货（拿不到返回 null）。</summary>
        internal static List<GameItem> ShowcaseItems()
        {
            try
            {
                EmporiumEntry entry = EmporiumEntry.Instance;
                if (entry == null || entry.showcaseElement == null) return null;
                return entry.showcaseElement.childItems;
            }
            catch (Exception e)
            {
                ArcLog.Warn("showcase items unavailable: " + e.Message);
                return null;
            }
        }

        // ================================================================ 已发布身份表
        /// <summary>
        /// 「已发布物品 id → 专类」的**整键**表，现场从两份真实定义生成，刻意不另抄一份清单：
        ///   · 游戏：ArcDiscs.Titles —— 8 款 × 正版（gd_g_&lt;key&gt;）/ 盗版（gd_p_&lt;key&gt;）；
        ///   · 硬件：ArcHardware.Parts 里 <c>Part.Kind</c> 为 gpu/ram 的型号 ——
        ///     <c>Part.Id</c> 与它实际注册的翻新版本 <c>Part.Id + "_refurb"</c>
        ///     （整机 hw_console 的 Kind 是 console，不进表 → 仍走原版 MATERIAL）。
        /// 表里没有的 id 一律 None（空白盘、芯片、耗材、机器、其他模组的同名前缀都不受影响）。
        /// </summary>
        internal static Dictionary<string, ArcadeKind> PublishedIndex()
        {
            Dictionary<string, ArcadeKind> index = _published;
            if (index != null) return index;

            index = new Dictionary<string, ArcadeKind>(StringComparer.Ordinal);
            try
            {
                ArcDiscs.Title[] titles = ArcDiscs.Titles;
                if (titles != null)
                {
                    for (int i = 0; i < titles.Length; i++)
                    {
                        ArcDiscs.Title t = titles[i];
                        if (t == null || string.IsNullOrEmpty(t.Key)) continue;
                        index[t.GenuineId] = ArcadeKind.Game;
                        index[t.PirateId] = ArcadeKind.Game;
                    }
                }
                ArcHardware.Part[] parts = ArcHardware.Parts;
                if (parts != null)
                {
                    for (int i = 0; i < parts.Length; i++)
                    {
                        ArcHardware.Part p = parts[i];
                        if (p == null || string.IsNullOrEmpty(p.Id)) continue;
                        if (p.Kind != "gpu" && p.Kind != "ram") continue;   // 整机等不在本批专类
                        index[p.Id] = ArcadeKind.Hardware;
                        index[p.Id + ArcHardware.RefurbSuffix] = ArcadeKind.Hardware;
                    }
                }
            }
            catch (Exception e) { ArcLog.Error("showcase published index build failed", e); }

            _published = index;
            return index;
        }

        // ================================================================ 归类（宿主侧读照片段）
        /// <summary>
        /// 判定一件展柜货属于哪个专类。判据**只有一条**：已发布物品身份的整键
        /// （<see cref="PublishedIndex"/> + <see cref="ArcShowcasePolicy.KindOfId"/>）。
        ///
        /// 刻意不再用工厂标签做兜底识别：标签是**工厂标记**（工厂创建物品时 EnableTag 留个记号），
        /// 不是身份。只要拿 IsTag 当识别条件，未知 id / 别的模组的货 / 缺 id 的物品
        /// 只要碰巧带着同名标签就会变成专类，进而污染 Accept*Goods 收货谓词与 tooltip。
        ///
        /// 旧档的真实整键即便没有标签照样认得出来（identity 一直跟着物品走），所以这里不会丢货。
        /// 绝不按前缀/包含关系认货 —— 别的模组叫 gd_g_* / hw_gpu_* 的物品必须留在原版路径。
        /// 也绝不按显示名判断 —— 盗版盒装盘的名称/描述/贴图与正版逐字一致。
        /// </summary>
        internal static ArcadeKind KindOf(GameItem item)
        {
            if (item == null) return ArcadeKind.None;
            string id = null;
            try { id = item.identifier; } catch { }
            return ArcShowcasePolicy.KindOfId(id, PublishedIndex());
        }

        /// <summary>
        /// 阶段一：**只读身份**的扫描。返回与 childItems 一一对应的专类数组（空槽是 None 占位）。
        ///
        /// 这里只碰 identifier 与私有标签，**不读价格** —— 空柜、纯原版货、纯空白盘/耗材的展柜
        /// 走到这里就结束了，策略不会再对任何一件货发起估价调用（
        /// <see cref="ArcShowcasePolicy.HasTargetKind"/> 为 false 时调用方必须原版直通）。
        /// 空槽必须占一位：下标要与 childItems 对齐，否则后面的 others/trim 会错位成别的货。
        /// </summary>
        internal static ArcadeKind[] ScanKinds(List<GameItem> items)
        {
            if (items == null) return new ArcadeKind[0];
            ArcadeKind[] kinds = new ArcadeKind[items.Count];
            for (int i = 0; i < items.Count; i++) kinds[i] = KindOf(items[i]);
            return kinds;
        }

        /// <summary>
        /// 阶段二之一：**只给分类用**的快照 —— 只有目标货带价值（各估一次），其余字段留空。
        /// 普通货的价由宿主 GetTypesByValue 自己算一次；这里再估一次就是「同一件普通货一次开门估两遍」。
        /// 本方法**不读真伪**：分类只需要 id / 专类 / 价值（真伪是派单阶段的事，见 SnapshotForRoute）。
        /// </summary>
        internal static List<ShowcaseItemInfo> SnapshotForTypes(List<GameItem> items, ArcadeKind[] kinds)
        {
            List<ShowcaseItemInfo> result = new List<ShowcaseItemInfo>();
            if (items == null) return result;
            List<int> valueIndexes = ArcShowcasePolicy.ValueIndexes(kinds);
            HashSet<int> needsValue = new HashSet<int>(valueIndexes);
            for (int i = 0; i < items.Count; i++)
            {
                GameItem item = items[i];
                ArcadeKind kind = (kinds != null && i < kinds.Length) ? kinds[i] : ArcadeKind.None;
                if (item == null || kind == ArcadeKind.None)
                {
                    result.Add(new ShowcaseItemInfo("", ArcadeKind.None, 0, false));
                    continue;
                }
                string id = null;
                int value = 0;
                try { id = item.identifier; } catch { }
                if (needsValue.Contains(i))
                {
                    // 目标货：按议价口径估这一次（与 PlayerStore.GetTypesByValue 同口径）
                    try { value = (int)item.GetNegociatedValue(); } catch { value = 0; }
                }
                result.Add(new ShowcaseItemInfo(id, kind, value, false));
            }
            return result;
        }

        /// <summary>
        /// 阶段二之二：**只给派单走向用**的快照 —— 只读目标货的 id / 专类 / 真实正版位，**不读价格**。
        ///
        /// 为什么分开：上层判定只看「有没有真正版盒装成品」，价值完全不参与（签名也不含价值）；
        /// 在这里读价就变成同一件目标货一次开门被估两遍。
        /// 真伪只在 **Kind == Game** 时才去读 <c>realCondition</c>（硬件不读版权条件），
        /// 读的是 affirmative 的 <c>genuineStamp</c>：缺失 / 异常一律按「不是正版」保守处理。
        /// </summary>
        internal static List<ShowcaseItemInfo> SnapshotForRoute(List<GameItem> items)
        {
            List<ShowcaseItemInfo> result = new List<ShowcaseItemInfo>();
            if (items == null) return result;
            for (int i = 0; i < items.Count; i++)
            {
                GameItem item = items[i];
                if (item == null)
                {
                    result.Add(new ShowcaseItemInfo("", ArcadeKind.None, 0, false));
                    continue;
                }
                ArcadeKind kind = KindOf(item);
                if (kind == ArcadeKind.None)
                {
                    result.Add(new ShowcaseItemInfo("", ArcadeKind.None, 0, false));
                    continue;
                }
                string id = null;
                bool genuine = false;
                try { id = item.identifier; } catch { }
                if (kind == ArcadeKind.Game)
                {
                    try { genuine = ArcDiscs.IsRealGenuine(item); } catch { genuine = false; }
                }
                result.Add(new ShowcaseItemInfo(id, kind, 0, genuine));
            }
            return result;
        }

        // ================================================================ 品类列表
        /// <summary>
        /// 计算本次展柜的类别列表（专类接管版）。没有目标货时返回 null，
        /// 调用方据此原样放行给 ShowcaseHelper.GetDisplayCaseType。
        ///
        /// 顺序是硬约定：**先认货，后估价**。
        ///   1. <see cref="ScanKinds"/> 只读身份：没有目标货就直接返回 null，一件货都不估价；
        ///   2. 有目标货才 <see cref="SnapshotForTypes"/> 给目标货各估一次（每件一次，不重复）；
        ///   3. 非目标货原样交给**原版** GetTypesByValue 算一次（WATER_RATION→WATER、
        ///      符合条件的 ENERGY_CELL→MATERIAL 这些特殊行为都还在它里面）。
        /// </summary>
        internal static List<string> ComposeTypes(List<GameItem> items)
        {
            ArcadeKind[] kinds = ScanKinds(items);
            if (!ArcShowcasePolicy.HasTargetKind(kinds)) return null;   // 原版直通：一次 GetNegociatedValue 都不调

            List<ShowcaseItemInfo> infos = SnapshotForTypes(items, kinds);

            List<GameItem> others = new List<GameItem>();
            List<int> othersIdx = ArcShowcasePolicy.OthersIndexes(infos);
            for (int i = 0; i < othersIdx.Count; i++)
            {
                GameItem item = items[othersIdx[i]];
                if (item != null) others.Add(item);
            }

            PlayerStore store = PlayerStore.Instance;
            if (store == null) return null;
            List<KeyValuePair<string, int>> vanilla =
                store.GetTypesByValue(others, TypeHelper.MAJOR_TYPES_LIST);
            List<KeyValuePair<string, int>> arcade = ArcShowcasePolicy.ArcadeGroups(infos);

            List<string> types = ArcShowcasePolicy.ComposeTypeList(vanilla, arcade, store.GetShowcaseTypeVisitorCount());
            // 这里**不再**把表记进任何全局 / 帧状态：类别表的唯一来源是缝 3 —— GetDisplayCaseCustomer 里
            // 那句 GetDisplayCaseType() 的**真实返回值**（见 DispatchScope.NoteCustomerTypes）。
            // 于是预览、共享 shopper、Aug 链、同链回调都改不了「本次选客真正拿到的表」。
            ArcLog.Info("showcase types: [" + Join(types) + "] (vanilla=" + vanilla.Count
                        + ", arcade=" + arcade.Count + ", slots=" + store.GetShowcaseTypeVisitorCount()
                        + ", targets=" + ArcShowcasePolicy.CountTargetKinds(kinds) + ")");
            return types;
        }

        private static string Join(List<string> list)
        {
            if (list == null) return "";
            string s = "";
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0) s += ",";
                s += list[i];
            }
            return s;
        }

        // ================================================================ 来客 id
        /// <summary>
        /// 专类 → 来客 id。硬件固定走已有的装机技师；游戏默认走下层玩家，
        /// 只有在展柜里存在**合格正版成品**时才按 <see cref="ArcShowcasePolicy.UpperGameCollectorChance"/> 派上层收藏者。
        /// 返回 null 表示本模组暂时没有可用的来客（调用方原样放行给原版，结果同样是无来客）。
        ///
        /// 只会在「游戏组已经被选中并派单」时被调到，所以这里的快照是对**选中游戏组**做的专用快照：
        /// 只读目标货的 id / 专类 / 真实正版位，不读价格（见 <see cref="SnapshotForRoute"/>）。
        /// 没有合格件时 <see cref="ArcShowcasePolicy.RouteMemory.Resolve"/> 直接返回 false，
        /// 一个随机数都不消耗（上层路线 RNG 只留给真的有候选的那些开门）。
        /// </summary>
        internal static string ResolveGameClientId()
        {
            List<GameItem> items = ShowcaseItems();
            List<ShowcaseItemInfo> infos = SnapshotForRoute(items);
            bool qualified = ArcShowcasePolicy.HasUpperQualified(infos);

            // 作用域 = 世界标识 + 当日日号：换档（PlayerStore 实例变化）一定换作用域，
            // 不靠「日号」这种跨档可能撞车的量做隔离。
            int day = 0;
            try { day = StoreStation.GetDayCounter(); } catch { day = 0; }
            string scope = ArcShowcasePolicy.RouteScope(WorldToken(), day);

            string signature = ArcShowcasePolicy.Signature(scope, infos);
            bool upper = _route.Resolve(scope, signature, qualified, RollUpperPercent);

            string id = upper ? ArcClients.IdUpperGameCollector : ArcClients.IdGamer;
            if (!ArcClients.IsRegistered(id)) return null;
            ArcLog.Info("showcase game buyer -> " + id + " (qualifiedGenuine=" + qualified
                        + ", upper=" + upper + ", rolled=" + _route.RollCount
                        + ", cached=" + _route.CachedCount + ", scope=" + scope + ")");
            return id;
        }

        /// <summary>0..99 的一次性抽签；只在「有合格正版成品且签名变化」时被 RouteMemory 调用。</summary>
        private static int RollUpperPercent()
        {
            try { return RNG.GetRandomIntExculsive(0, 100); }
            catch { return 100; }
        }

        // ================================================================ 普通组派单估值修正
        /// <summary>
        /// 档位判断（144/145、349/350、吸引力 400 …）用的是**原版** <c>GetTypeTotalValue(type)</c>，
        /// 它会把展柜里所有「算作该类型」的货都加进去 —— 于是我们归进专类的显卡/内存
        /// 也会为 MATERIAL 组的档位抬价，让原版派一个更高档的来客。
        ///
        /// 这里只做一件事：把「已归专类 **且** 按原版口径本来会计入该类型」的那几件的贡献剔除，
        /// 其余照旧逐件 <c>(int)GetCurrentValue(useRetailMarkup: false, withChild: true, includeEvents: true,
        /// forceMarkup: false, 0L)</c> 求和并逐件截断（与原版顺序一致，边界不差 1）。
        ///
        /// 返回 false = 本次没有相交的目标件 → 调用方必须**原样走原方法**（不重算、不改档）。
        /// 只有缝 5 的 wrapper 会调用它，而且是在「拿到一次许可」之后
        /// （<see cref="ArcShowcasePolicy.DispatchScope.TryTakeNativePricedTotal"/>：栈顶必须正好是
        /// **被认领的普通 factory**、类型逐字相等、许可还没用过）。
        /// Aug、共享 shopper、预览、第三方直接调用、同链回调都拿不到许可。
        /// </summary>
        internal static bool TryTrimTypeTotalValue(string type, List<GameItem> items, out int total)
        {
            total = 0;
            if (string.IsNullOrEmpty(type) || items == null || items.Count == 0) return false;

            int n = items.Count;
            List<ShowcaseItemInfo> infos = new List<ShowcaseItemInfo>(n);
            bool[] countsAs = new bool[n];
            bool anyTarget = false;
            for (int i = 0; i < n; i++)
            {
                GameItem item = items[i];
                if (item == null)
                {
                    infos.Add(new ShowcaseItemInfo("", ArcadeKind.None, 0, false));
                    continue;
                }
                ArcadeKind kind = KindOf(item);
                if (kind != ArcadeKind.None) anyTarget = true;
                infos.Add(new ShowcaseItemInfo("", kind, 0, false));
                countsAs[i] = CountsAsDisplayType(item, type);
            }
            if (!anyTarget) return false;                        // 柜里没有我们的货：原版原方法

            // 「仅在专类分组确实生效时修正」：专类被名额挤掉 / 价值非正被丢时，
            // 这些货仍然算在原版那一组里，剔除它们会让原版派单被我们虚降档。
            // 生效与否只看**本选客帧里 GetDisplayCaseType() 的真实返回值**（缝 3 绑上来的，不是全局 last list）。
            bool gameOn = Scope.KindTakesEffect(ArcadeKind.Game);
            bool hardwareOn = Scope.KindTakesEffect(ArcadeKind.Hardware);
            if (!gameOn && !hardwareOn) return false;

            List<int> trimmed = ArcShowcasePolicy.TrimmedIndexes(infos, countsAs, gameOn, hardwareOn);
            if (trimmed.Count == 0) return false;                // 有目标货但与当前类型不相交：原版原方法

            int[] perItem = new int[n];
            for (int i = 0; i < n; i++)
            {
                GameItem item = items[i];
                if (item == null || !countsAs[i]) continue;
                try
                {
                    perItem[i] = (int)item.GetCurrentValue(false, true, true, false, 0L);
                }
                catch { perItem[i] = 0; }
            }
            total = ArcShowcasePolicy.TrimmedTotal(trimmed, perItem, countsAs);
            ArcLog.Info("showcase type total trimmed: type=" + type + ", removed=" + trimmed.Count);
            return true;
        }

        /// <summary>
        /// 原版 <c>ShowcaseHelper.CountsAsDisplayType</c> 的口径（那边是 private，这里只复刻这三行）：
        /// 物品类型直接命中，或请求的是 MATERIAL 而物品本身是 ENERGY_CELL。
        /// 复刻而不是猜：WATER_RATION→WATER 是 GetTypesByValue 的事，与档位估值无关，不在这一层处理。
        /// </summary>
        private static bool CountsAsDisplayType(GameItem item, string type)
        {
            try
            {
                if (item.GetGameItemType().Contains(type)) return true;
                if (string.Equals(type, "MATERIAL", StringComparison.Ordinal)) return item.IsGameItemType("ENERGY_CELL");
                return false;
            }
            catch { return false; }
        }

        // ================================================================ 本次候选收窄
        /// <summary>
        /// 只对**本链真正派出的那几位**收窄可收品类，绝不动普通散客池里的同一家工厂，
        /// 也不碰别的来客：工厂每次调用都新建实例，这里改的只是这一位客人的副本。
        ///
        /// 白名单来自**本方法自己这一帧**（栈顶 paired Handle）的 ledger ——
        /// 只有「被认领的那次 factory 由本模组接管回答」才会记一对（见
        /// <see cref="ArcShowcasePolicy.DispatchScope.RecordFactoryResult"/>）。
        /// 归属**用本次调用的登记值证明**：<paramref name="entryState"/> 是 Handle 入口 Prefix 填进
        /// Harmony <c>__state</c> 的值（0 = 本次未登记），
        /// <see cref="ArcShowcasePolicy.DispatchScope.ProducedPairsForEntry"/> 只在这一帧确实属于本次调用时
        /// 才返回 pairs：父帧的产出对永不被内层 / 重入的 Handle 调用借用，被跳过的那次调用也读不到外帧
        /// （返回空 = 不收窄）。
        /// </summary>
        internal static void NarrowAll(List<StoreClient> clients, int entryState)
        {
            if (clients == null || clients.Count == 0) return;
            if (entryState <= 0) return;                  // 本次没登记：连帧都不读
            List<KeyValuePair<string, string>> pairs = Scope.ProducedPairsForEntry(entryState);
            if (pairs == null || pairs.Count == 0) return;
            for (int i = 0; i < clients.Count; i++)
            {
                StoreClient client = clients[i];
                if (client == null) continue;
                string buyerId = null;
                string attracted = null;
                try { buyerId = client.identifier; } catch { }
                try { attracted = client.attractedType; } catch { }
                if (!PairProduced(pairs, buyerId, attracted)) continue;
                Narrow(client);
            }
        }

        private static bool PairProduced(List<KeyValuePair<string, string>> pairs, string buyerId, string attracted)
        {
            if (pairs == null || string.IsNullOrEmpty(buyerId) || string.IsNullOrEmpty(attracted)) return false;
            for (int i = 0; i < pairs.Count; i++)
            {
                if (string.Equals(pairs[i].Key, buyerId, StringComparison.Ordinal)
                    && string.Equals(pairs[i].Value, attracted, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>
        /// 给「这一次派出来的实例」装收货谓词。三条硬约束：
        ///
        ///   1. **双校验**：exact buyer id 与 attractedType 都要对上（
        ///      <see cref="ArcShowcasePolicy.PredicateFor"/>）。只认 attractedType 会误改普通散客池里
        ///      同名工厂（arc_gamer / arc_hardware_nerd）造出来的普通实例。
        ///   2. **清两组正列表**：正向 ID 列表与标签列表都清空。原版
        ///      <c>StoreClient.IsClientBuyingThisItem</c> 的判定是「标签 / ID / 谓词」的 OR ——
        ///      留一条宽泛标签或 ID，盗版盘就能整体绕开下面的真伪要求。
        ///   3. **不读包装 getter**：<c>StoreClient.willAcceptItem</c> 的 getter 返回的是
        ///      「preference + 原版拒收判定」的**包装委托**，把 getter 的返回值再赋回属性会自递归。
        ///      所以这里既不读它做「工厂已有更严格谓词就跳过」的判断（那会让上层买家保留工厂谓词、
        ///      也拿不到本次专类谓词），也不回填 getter 的返回；只走 setter 覆盖底层 preference。
        ///      原版「先拒绝」与预算/议价都在包装层之前，行为不变。
        /// </summary>
        internal static void Narrow(StoreClient client)
        {
            if (client == null) return;
            try
            {
                string buyerId = null;
                string attracted = null;
                try { buyerId = client.identifier; } catch { }
                try { attracted = client.attractedType; } catch { }

                AcceptPredicate which = ArcShowcasePolicy.PredicateFor(
                    buyerId, attracted, ArcClients.IdGamer, ArcClients.IdUpperGameCollector, ArcClients.IdHardwareNerd);
                if (which == AcceptPredicate.None) return;

                if (client.clientBuyingTagList == null) client.clientBuyingTagList = new List<string>();
                client.clientBuyingTagList.Clear();
                if (client.clientBuyingIdList == null) client.clientBuyingIdList = new List<string>();
                client.clientBuyingIdList.Clear();

                if (which == AcceptPredicate.BoxedGame) client.willAcceptItem = AnyBoxedGameDisc;
                else if (which == AcceptPredicate.RealGenuineBoxedGame) client.willAcceptItem = AcceptUpperGoods;
                else client.willAcceptItem = AnyHardwarePart;

                ArcLog.Info("showcase candidate narrowed: " + buyerId + " <- " + attracted
                            + " (" + which.ToString() + ")");
            }
            catch (Exception e)
            {
                ArcLog.Warn("showcase narrow failed: " + e.Message);
            }
        }

        /// <summary>下层游戏买家：只收盒装游戏成品（不含空白盘/芯片/耗材）。正盗版、新旧都收。</summary>
        internal static bool AnyBoxedGameDisc(GameItem item)
        {
            return KindOf(item) == ArcadeKind.Game;
        }

        /// <summary>硬件买家：只收显卡与内存（不含整机终端，终端仍由原版 MATERIAL 组处理）。</summary>
        internal static bool AnyHardwarePart(GameItem item)
        {
            return KindOf(item) == ArcadeKind.Hardware;
        }

        /// <summary>
        /// 上层区游戏收藏者的收货判定：**真实**正版 + 盒装成品。
        ///
        /// 只看这两条，与 <see cref="ArcShowcasePolicy.IsUpperQualified"/> 是同一份判定：
        /// 二手正版（包含磨损件）同样收，不再挂「损坏即拒」的额外挡板 ——
        /// 一件货最终收不收，仍由原版自己的收货/议价规则判断，这里只负责「是不是本专类要的那类货」。
        ///
        /// 这条谓词通过 StoreClient.willAcceptItem 生效，收货标签列表刻意留空 ——
        /// IsClientBuyingThisItem 里标签/ID 是 OR，留一条宽泛标签就会整体绕开这条正版要求。
        /// </summary>
        internal static bool AcceptUpperGoods(GameItem item)
        {
            try
            {
                if (item == null) return false;
                if (KindOf(item) != ArcadeKind.Game) return false;
                return ArcDiscs.IsRealGenuine(item);
            }
            catch { return false; }
        }

        // ================================================================ 只读自检
        /// <summary>
        /// 载入后跑一次：把「已发布身份表」与真实物品定义对一遍。
        /// 任何一处漂移（少一款游戏、少一条翻新 id、把整机/空白盘误收进来）都说明认货判据
        /// 已经和实际注册的 identifier 不一致，那时宁可在日志里报错，也不要静默把货归错类。
        /// </summary>
        internal static void AuditOnce()
        {
            if (_audited) return;
            _audited = true;
            try
            {
                Dictionary<string, ArcadeKind> index = PublishedIndex();
                int games = 0, hardware = 0;
                foreach (KeyValuePair<string, ArcadeKind> kv in index)
                {
                    if (kv.Value == ArcadeKind.Game) games++;
                    else if (kv.Value == ArcadeKind.Hardware) hardware++;
                }

                // 期望值：8 款 × 正盗两版；显卡/内存型号 × (全新 + 翻新) 两版
                int titles = ArcDiscs.Titles == null ? 0 : ArcDiscs.Titles.Length;
                int expectedGames = titles * 2;
                int expectedHardware = 0;
                ArcHardware.Part[] parts = ArcHardware.Parts;
                if (parts != null)
                {
                    for (int i = 0; i < parts.Length; i++)
                    {
                        ArcHardware.Part p = parts[i];
                        if (p != null && (p.Kind == "gpu" || p.Kind == "ram")) expectedHardware += 2;
                    }
                }

                bool ok = expectedGames > 0 && games == expectedGames
                       && expectedHardware > 0 && hardware == expectedHardware
                       && ArcShowcasePolicy.KindOfId(ArcDiscs.IdBlank, index) == ArcadeKind.None
                       && ArcShowcasePolicy.KindOfId("hw_console", index) == ArcadeKind.None;

                if (ok)
                {
                    ArcLog.Info("showcase policy ready: [" + ArcShowcasePolicy.DisplayGame + "/"
                                + ArcShowcasePolicy.DisplayHardware + "] typeGame=" + ArcShowcasePolicy.TypeGame
                                + ", typeHw=" + ArcShowcasePolicy.TypeHardware
                                + ", publishedIds=" + index.Count + " (game=" + games + ", hw=" + hardware + ")"
                                + ", upperChance=" + ArcShowcasePolicy.UpperGameCollectorChance + "%"
                                + ", seams=" + ArcShowcaseSeams.DescribeState()
                                + ", hooks=StoreClientManager.HandleShowcaseClient()>ShowcaseHelper.HandleDisplayCase()"
                                + ">GetDisplayCaseCustomer()>CreateClientByStockType(string)"
                                + " [owner frames + one-shot entry tokens at real call sites]"
                                + ", previewSeam=ClienteleUIManager.RefreshUI>GetDisplayCaseType() [display only]"
                                + ", kindByIdOnly=true");
                }
                else
                {
                    ArcLog.Error("showcase published id drift: game=" + games + "/" + expectedGames
                                 + ", hw=" + hardware + "/" + expectedHardware
                                 + ", blankInIndex=" + (ArcShowcasePolicy.KindOfId(ArcDiscs.IdBlank, index) != ArcadeKind.None)
                                 + ", consoleInIndex=" + (ArcShowcasePolicy.KindOfId("hw_console", index) != ArcadeKind.None));
                }
            }
            catch (Exception e) { ArcLog.Warn("showcase audit failed: " + e.Message); }
        }
    }

    // ==================================================================== 窄织入：真实 call → 同签名 wrapper
    /// <summary>
    /// 五处**真实原版调用点**的窄织入工具箱（外加一处只展示的预览缝）。
    ///
    /// 帧不在这里压：被共享的方法自己在入口压 owner 帧（见
    /// <see cref="ArcShowcaseHandleEntryPatch"/> / <see cref="ArcShowcaseCustomerEntryPatch"/>），
    /// 这里的 wrapper 只压一枚**短命一次性令牌**，方法入口消费到它才置 paired。
    /// 之所以还要窄织入：令牌必须只由**那句真实 call** 产生，别的 mod 从回调里直接 / 重入调同名方法
    /// 没有令牌，于是只能拿到 unpaired owner 帧，借不到外层正链。
    ///
    /// 铁律（每条缝都必须遵守，否则这条缝不织、且**清掉**它的成功状态 → 整条实际派单保持原版）：
    ///   1. **精确 MethodInfo 匹配**：目标按「宿主类型 + 方法名 + 完整参数类型表」定位
    ///      （<c>AccessTools.Method(Type, string, Type[])</c>），只认 <c>OpCodes.Call</c>
    ///      且操作数就是那个确切 MethodInfo 的指令（**不认 callvirt**、不按名字模糊匹配）；
    ///   2. **同栈签名**：wrapper 与原生方法都是 static、返回类型与参数类型逐字相同；
    ///   3. **唯一命中**：方法体里那句调用必须正好 1 次，0 次或 2 次以上一律放弃（不猜）；
    ///   4. **原位替换**：只把那条 call 换成同签名 wrapper —— 栈签名不变，所以既不复制、也不重排
    ///      任何实参加载指令，也不动任何分支目标；并**克隆保留原 call 的 labels / blocks**；
    ///   5. **fail closed + 可撤销**：任何一步不成立都 <see cref="Invalidate"/> 清掉该缝的成功状态、
    ///      原样返回原指令（只报错、不抛异常、不拖垮 PatchAll）。没被证实的缝在日志里一律 off。
    ///
    /// 五条缝各自失败都只会让本模组「不认领 / 不改算 / 不改拒收」，也就是整条实际派单走原版 ——
    /// 不会出现「一半接管」的中间态：派单 wrapper 在压令牌之前就要求五条全部有安装期证据。
    /// </summary>
    internal static class ArcShowcaseSeams
    {
        internal const string HostToDispatch = "host>dispatch";
        internal const string DispatchToCustomer = "dispatch>customer";
        internal const string CustomerToTypes = "customer>types";
        internal const string CustomerToFactory = "customer>factory";
        internal const string FactoryToTotalValue = "factory>totalvalue";

        /// <summary>
        /// 预览缝（<c>ClienteleUIManager.RefreshUI</c> 里那句 <c>GetDisplayCaseType()</c>）：**只展示**。
        /// 它不计入五条生产缝，也永远不参与认领 / 估价 / 拒收。
        /// </summary>
        internal const string PreviewToTypes = "preview>types";

        /// <summary>五条生产缝（缺一条就整条实际派单原版，预览也不混入专类）。</summary>
        private static readonly string[] ProductionSeams = new string[]
        {
            HostToDispatch, DispatchToCustomer, CustomerToTypes, CustomerToFactory, FactoryToTotalValue,
        };

        private static readonly Dictionary<string, bool> _woven = new Dictionary<string, bool>(StringComparer.Ordinal);

        /// <summary>运行期证据（entry 补丁 / wrapper 真的跑过）：只用于审计日志，不代替安装期证据。</summary>
        private static readonly Dictionary<string, bool> _runtime = new Dictionary<string, bool>(StringComparer.Ordinal);

        internal static void Mark(string seam)
        {
            if (string.IsNullOrEmpty(seam)) return;
            _woven[seam] = true;
        }

        /// <summary>
        /// **重建失败要清掉这条缝的成功状态**（不是「保持原样」）。
        /// 陈旧的 true 会让上层误以为这条 edge 还装着，从而在缺缝时半接管 —— 那是必须避免的中间态。
        /// 同时清掉它依赖的入口补丁运行期证据（edge 不成立时那条 entry 也不能再算「已证实」）。
        /// </summary>
        internal static void Invalidate(string seam, string reason)
        {
            if (string.IsNullOrEmpty(seam)) return;
            _woven[seam] = false;
            _runtime.Remove(seam);
            string evidence = EntryEvidenceOf(seam);
            if (evidence != null) _runtime.Remove(evidence);
            ArcLog.Error("showcase seam " + seam + " invalidated: " + reason
                         + " (fail closed: this edge stays vanilla)");
        }

        /// <summary>edge → 它依赖的入口补丁运行期证据名（没有对应关系返回 null）。</summary>
        private static string EntryEvidenceOf(string seam)
        {
            if (string.Equals(seam, HostToDispatch, StringComparison.Ordinal)) return "entry>handle";
            if (string.Equals(seam, DispatchToCustomer, StringComparison.Ordinal)) return "entry>customer";
            return null;
        }

        internal static bool IsWoven(string seam)
        {
            if (string.IsNullOrEmpty(seam)) return false;
            bool on;
            return _woven.TryGetValue(seam, out on) && on;
        }

        /// <summary>
        /// 五条生产缝是否**全部**有安装期证据：transpiler 真的在目标方法上跑过、唯一命中、且 wrapper 同签名。
        /// 派单 wrapper 在压一次性令牌之前、预览 wrapper 在组装类别之前都要求它。
        /// 缺任何一条就整条原版：不认领、不改估值、不改拒收，也不往预览里混专类。
        /// </summary>
        internal static bool AllProductionWoven()
        {
            for (int i = 0; i < ProductionSeams.Length; i++)
                if (!IsWoven(ProductionSeams[i])) return false;
            return true;
        }

        internal static int WovenCount()
        {
            int n = 0;
            for (int i = 0; i < ProductionSeams.Length; i++)
                if (IsWoven(ProductionSeams[i])) n++;
            return n;
        }

        /// <summary>记下一条运行期证据（entry 补丁 / wrapper 被执行过）。</summary>
        internal static void MarkRuntime(string evidence)
        {
            if (string.IsNullOrEmpty(evidence)) return;
            _runtime[evidence] = true;
        }

        internal static bool HasRuntime(string evidence)
        {
            if (string.IsNullOrEmpty(evidence)) return false;
            bool on;
            return _runtime.TryGetValue(evidence, out on) && on;
        }

        private static string OnOff(bool on) { return on ? "on" : "off"; }

        /// <summary>
        /// 五处生产缝 + 预览缝 + entry 运行期证据的当前状态（审计日志用）。
        /// 没被证实的 seam 一律写 off —— 不宣称安装成功。
        /// </summary>
        internal static string DescribeState()
        {
            return HostToDispatch + ":" + OnOff(IsWoven(HostToDispatch)) + ","
                 + DispatchToCustomer + ":" + OnOff(IsWoven(DispatchToCustomer)) + ","
                 + CustomerToTypes + ":" + OnOff(IsWoven(CustomerToTypes)) + ","
                 + CustomerToFactory + ":" + OnOff(IsWoven(CustomerToFactory)) + ","
                 + FactoryToTotalValue + ":" + OnOff(IsWoven(FactoryToTotalValue))
                 + ",production=" + WovenCount() + "/5"
                 + "," + PreviewToTypes + ":" + OnOff(IsWoven(PreviewToTypes))
                 + ",entry(handle:" + OnOff(HasRuntime("entry>handle"))
                 + ",customer:" + OnOff(HasRuntime("entry>customer")) + ")";
        }

        /// <summary>
        /// 把 <paramref name="native"/> 的那**唯一一处** `call` 原位换成 <paramref name="wrapper"/>。
        ///
        /// 只认同一条确切指令的三件事（缺一即放弃，不猜）：
        ///   · <c>OpCodes.Call</c>（**不认 callvirt**：虚调用目标可能被运行时改写，证明不了就是那句话）；
        ///   · 操作数与 <paramref name="native"/> 全等（声明类型 + 名字 + 返回类型 + 参数类型表）；
        ///   · <paramref name="wrapper"/> 与 native **栈签名完全一致**（都 static、返回与参数类型逐字相同）。
        /// 任何一步不成立 → <see cref="Invalidate"/> 把这条缝的成功状态清掉并原样返回（fail closed）。
        /// </summary>
        internal static IEnumerable<CodeInstruction> Weave(
            IEnumerable<CodeInstruction> instructions, string seam, MethodInfo native, MethodInfo wrapper)
        {
            List<CodeInstruction> original = new List<CodeInstruction>(instructions);
            try
            {
                if (native == null || wrapper == null)
                {
                    Invalidate(seam, "method not found");
                    return original;
                }
                if (!SameSignature(native, wrapper))
                {
                    Invalidate(seam, "wrapper signature differs from " + Describe(native)
                                     + " -> " + Describe(wrapper));
                    return original;
                }
                List<CodeInstruction> code = new List<CodeInstruction>(original);
                int hits = 0;
                int at = -1;
                for (int i = 0; i < code.Count; i++)
                {
                    CodeInstruction ins = code[i];
                    if (ins == null) continue;
                    if (ins.opcode != OpCodes.Call) continue;
                    MethodInfo target = ins.operand as MethodInfo;
                    if (target == null || target.IsGenericMethod) continue;
                    if (!SameMethod(target, native)) continue;
                    hits++;
                    at = i;
                }

                if (hits != 1)
                {
                    Invalidate(seam, "expected exactly 1 call to " + Describe(native) + ", found " + hits);
                    return original;
                }

                CodeInstruction call = code[at];
                // 原位替换：同签名 wrapper ⇒ 栈签名不变，所以不搬实参加载、不动分支目标。
                CodeInstruction woven = new CodeInstruction(OpCodes.Call, wrapper);
                // 原 call 的标签与异常块必须原样跟过来（跳到这条 call 的分支、包住它的 try 区域都在这里）。
                woven.labels.AddRange(call.labels);
                woven.blocks.AddRange(call.blocks);
                code[at] = woven;

                Mark(seam);
                ArcLog.Info("showcase seam woven: " + seam + " " + Describe(native) + " -> " + wrapper.Name);
                return code;
            }
            catch (Exception e)
            {
                Invalidate(seam, "transpiler threw " + e.GetType().Name);
                return original;
            }
        }

        /// <summary>
        /// wrapper 与原生方法必须**同栈签名**（都 static、返回类型与参数类型逐字相同）。
        /// 这是「原位替换」能成立的前提 —— 栈签名不变才不会错位。
        /// </summary>
        internal static bool SameSignature(MethodInfo native, MethodInfo wrapper)
        {
            if (native == null || wrapper == null) return false;
            if (!native.IsStatic || !wrapper.IsStatic) return false;
            if (native.ReturnType != wrapper.ReturnType) return false;
            ParameterInfo[] pa = native.GetParameters();
            ParameterInfo[] pb = wrapper.GetParameters();
            if (pa.Length != pb.Length) return false;
            for (int i = 0; i < pa.Length; i++)
                if (pa[i].ParameterType != pb[i].ParameterType) return false;
            return true;
        }

        /// <summary>方法身份全等：声明类型 + 名字 + 返回类型 + 完整参数类型表（不是只看名字/字符串）。</summary>
        internal static bool SameMethod(MethodInfo a, MethodInfo b)
        {
            if (a == null || b == null) return false;
            if (a.Name != b.Name) return false;
            if (a.DeclaringType != b.DeclaringType) return false;
            if (a.ReturnType != b.ReturnType) return false;
            ParameterInfo[] pa = a.GetParameters();
            ParameterInfo[] pb = b.GetParameters();
            if (pa.Length != pb.Length) return false;
            for (int i = 0; i < pa.Length; i++)
                if (pa[i].ParameterType != pb[i].ParameterType) return false;
            return true;
        }

        internal static string Describe(MethodInfo m)
        {
            if (m == null) return "<null>";
            StringBuilder sb = new StringBuilder();
            sb.Append(m.DeclaringType == null ? "?" : m.DeclaringType.Name).Append('.').Append(m.Name).Append('(');
            ParameterInfo[] ps = m.GetParameters();
            for (int i = 0; i < ps.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(ps[i].ParameterType.Name);
            }
            sb.Append(')');
            return sb.ToString();
        }
    }

    /// <summary>
    /// **缝 1／宿主调用点 → 派单调用点**：<c>StoreClientManager.HandleShowcaseClient()</c> 里那句
    /// <c>call ShowcaseHelper.HandleDisplayCase()</c>（实际 IL：<c>IL_0029: call class List`1&lt;StoreClient&gt;
    /// ShowcaseHelper::HandleDisplayCase()</c>）换成同签名 wrapper
    /// <see cref="ArcShowcasePairing.HandleDisplayCaseFromHost"/>。
    ///
    /// 为什么要钉在这句 call 上：<c>HandleDisplayCase()</c> 是被三方共用的方法。
    /// wrapper **不压任何帧**，只压一枚短命的一次性令牌（"这次进入来自原生宿主调用点"），
    /// 由方法入口（<see cref="ArcShowcaseHandleEntryPatch"/>，Priority.First）消费。
    /// 于是别的 mod 从回调里直接 / 重入调同名方法时没有令牌 → unpaired owner 帧 → 借不到外层。
    /// </summary>
    [HarmonyPatch(typeof(StoreClientManager), "HandleShowcaseClient", new Type[] { })]
    internal static class ArcShowcaseHostSeamPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            return ArcShowcaseSeams.Weave(instructions, ArcShowcaseSeams.HostToDispatch,
                AccessTools.Method(typeof(ShowcaseHelper), "HandleDisplayCase", new Type[] { }),
                AccessTools.Method(typeof(ArcShowcasePairing), "HandleDisplayCaseFromHost", new Type[] { }));
        }
    }

    /// <summary>
    /// **HandleDisplayCase 的 owner 帧**：每次进入都压一帧（Prefix，<c>Priority.First</c>），
    /// 由 Finalizer 按进入时的父帧快照恢复（异常也恢复）。
    ///
    /// 这是"两组重入反例"的第一处修补：帧不再由缝 1 的 wrapper 直接压，而是由**方法入口**压，
    /// 只有消费到缝 1 的一次性令牌才置 paired。于是：
    ///   · 原生宿主调用点进来 → paired owner 帧（本链可认领）；
    ///   · 别的 mod 从回调里直接 / 重入调 HandleDisplayCase() → unpaired owner 帧，
    ///     内层真实的缝 2 仍然会执行，但它看到栈顶是 unpaired 帧 → 不压令牌 → 内层选客帧也 unpaired；
    ///   · 真正的内层 host 派单（又走一次宿主入口）有自己的令牌 → 独立 paired 帧。
    ///
    /// 审计（<see cref="ArcShowcase.AuditOnce"/>）在第一次进入这里时跑一次（无论配对与否）：
    /// 只读身份表 + 五条缝的安装状态，**不调用任何目标方法**，所以不会弄脏令牌、也不会连带预览 / Update 跑。
    /// 放在这里而不是「配对了才跑」：五条缝不齐时 wrapper 根本不压令牌，只有这样才能在日志里
    /// 看到 `seams=…production=0/5…` 这种真实状态（而不是一行日志都没有）。
    ///
    /// **`__state` 和它的消费者必须写在同一个声明类型里**：0Harmony 的 `MethodCreator.CreatePrologue`
    /// 是按补丁的 `fix.DeclaringType.AssemblyQualifiedName` 建立并初始化这个局部的
    /// （Lead dump 的 `native-harmony-MethodCreator-005.cs` L77–101）——
    /// 同一个方法上的补丁只要分属两个类，就是**两个各自初始化成默认 0 的局部**：
    /// 每个类唯一拥有自己那个，写在后一个类里的 Postfix 永远只读到那个类的默认 0（等于从不执行）。
    /// 所以入口 Prefix、候选收窄的 Postfix、Finalizer 全部在这一个类里成对出现；
    /// 不引入全局 state，也不做跨类桥。
    /// </summary>
    [HarmonyPatch(typeof(ShowcaseHelper), "HandleDisplayCase", new Type[] { })]
    internal static class ArcShowcaseHandleEntryPatch
    {
        /// <summary>
        /// **只注入 <c>ref int __state</c> 的 void Prefix**：0Harmony 的 <c>AffectsOriginal</c> 对
        /// 「只注入 State」的 prefix 返回 false，所以它不会被 `ldloc runOriginal; brfalse` 包住 ——
        /// 别的补丁先返回 false 也照样会跑（这是我们要的：入口必须登记）。
        /// 但**默认 0 仍然是 0**：只要它因为任何原因没跑，后置 / 终结拿到的就是 0，
        /// 所以登记值用 <c>父快照 + 1</c>，并且 <c>0 = 本次未登记</c>（见 <see cref="DispatchScope.EncodeEntry"/>）。
        /// </summary>
        [HarmonyPriority(Priority.First)]
        private static void Prefix(ref int __state)
        {
            __state = 0;                             // 0 = 本次没有登记：后置 / 终结一律不许动帧
            try
            {
                bool paired;
                int snapshot = ArcShowcase.Scope.EnterHandle(out paired);
                __state = ArcShowcase.Scope.EncodeEntry(snapshot);   // 父帧 id + 1：压过帧就必须按快照恢复
                ArcShowcaseSeams.MarkRuntime("entry>handle");
                ArcShowcase.AuditOnce();
            }
            catch (Exception e) { ArcLog.Error("showcase handle entry failed", e); }
        }

        /// <summary>
        /// 实际派单后的候选收窄。**必须和上面的 Prefix / 下面的 Finalizer 在同一个声明类型里**：
        /// `__state` 局部是按补丁的 `DeclaringType` 建的（见类注释），写在别的类里拿到的是那个类
        /// 独有的默认 0 —— 收窄永远不生效，且看起来「代码在」。本类里 Prefix 的登记值就是这里读到的值。
        ///
        /// 只读/改本次返回的 StoreClient 列表，而且只改「**本方法自己这一帧**记下的
        /// (buyer id, attractedType) 对」那几位（见 <see cref="ArcShowcase.NarrowAll"/> 与
        /// <see cref="ArcShowcasePolicy.DispatchScope.ProducedPairsForEntry"/>）：
        /// 别的路径造出来的同名实例一律不碰；不碰交易流程、不碰普通池。
        ///
        /// 归属**用本次调用的 <c>__state</c> 证明**：Postfix 也注入 <c>int __state</c>（按值读），
        /// 登记值 0 = 本次未登记（入口 Prefix 被跳过）→ 不收窄，**不会**读到外层 / 父帧的 ledger。
        /// 帧由本类 Prefix 在**方法入口**压，Postfix 运行时它仍在栈顶（Finalizer 还没跑），
        /// 所以这里读到的正好是本次调用真正派出的对。
        /// 本帧是 unpaired（直接 / 重入调用）时读到空表 → 不收窄。
        /// 未登记 / 未配对一律**保留原生 fallback**：原版返回的列表原样交出去，不收窄、不重排。
        /// 签名：ShowcaseHelper.HandleDisplayCase() —— 无参、返回 List&lt;StoreClient&gt;。
        /// </summary>
        private static void Postfix(List<StoreClient> __result, int __state)
        {
            try { ArcShowcase.NarrowAll(__result, __state); }
            catch (Exception e) { ArcLog.Error("ShowcaseHelper.HandleDisplayCase postfix failed", e); }
        }

        private static void Finalizer(int __state)
        {
            if (__state <= 0) return;                // 本次没登记（Prefix 被跳过 / 失败）：绝不按默认 0 弹父链
            try { ArcShowcase.Scope.ExitHandleState(__state); }
            catch (Exception e) { ArcLog.Error("showcase handle exit failed", e); }
        }
    }

    /// <summary>
    /// **缝 2／派单调用点 → 选客调用点**：<c>ShowcaseHelper.HandleDisplayCase()</c> 里那句
    /// <c>call ShowcaseHelper.GetDisplayCaseCustomer()</c>（实际 IL：<c>IL_0006: call class List`1&lt;ValueTuple`2&lt;string, string&gt;&gt;
    /// ShowcaseHelper::GetDisplayCaseCustomer()</c>）换成同签名 wrapper
    /// <see cref="ArcShowcasePairing.GetDisplayCaseCustomerFromDispatch"/>。
    ///
    /// wrapper 只压一枚一次性令牌，**而且只在栈顶正好是本链 paired Handle 帧时才压** ——
    /// 于是只有从这句原生调用进去的选客循环才在真链上；另一个 mod 从合法的 Handle 回调里
    /// 直接调 GetDisplayCaseCustomer()（外层是 unpaired 帧）拿不到令牌，内层选客帧就是 unpaired。
    /// </summary>
    [HarmonyPatch(typeof(ShowcaseHelper), "HandleDisplayCase", new Type[] { })]
    internal static class ArcShowcaseCustomerSeamPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            return ArcShowcaseSeams.Weave(instructions, ArcShowcaseSeams.DispatchToCustomer,
                AccessTools.Method(typeof(ShowcaseHelper), "GetDisplayCaseCustomer", new Type[] { }),
                AccessTools.Method(typeof(ArcShowcasePairing), "GetDisplayCaseCustomerFromDispatch", new Type[] { }));
        }
    }

    /// <summary>
    /// **GetDisplayCaseCustomer 的 owner 帧**：每次进入都压一帧（Prefix，<c>Priority.First</c>），
    /// Finalizer 按父帧快照恢复。paired 要求「消费到缝 2 的令牌」且直接父帧正好是 paired Handle 帧。
    ///
    /// 这是第二组重入反例的修补：外层选客帧的 callback 直接调同名方法时没有令牌，
    /// 于是内层是 unpaired owner 帧 —— 内层真实的缝 3/4 仍会执行，但它自己的类别表与认领都在
    /// unpaired 帧上，改不了外层列表，也不认领。
    /// </summary>
    [HarmonyPatch(typeof(ShowcaseHelper), "GetDisplayCaseCustomer", new Type[] { })]
    internal static class ArcShowcaseCustomerEntryPatch
    {
        /// <summary>同 Handle 入口：只注入 <c>ref int __state</c> 的 void Prefix，登记值 = 父快照 + 1，0 = 未登记。</summary>
        [HarmonyPriority(Priority.First)]
        private static void Prefix(ref int __state)
        {
            __state = 0;                             // 0 = 本次没有登记
            try
            {
                bool paired;
                int snapshot = ArcShowcase.Scope.EnterCustomer(out paired);
                __state = ArcShowcase.Scope.EncodeEntry(snapshot);
                ArcShowcaseSeams.MarkRuntime("entry>customer");
            }
            catch (Exception e) { ArcLog.Error("showcase customer entry failed", e); }
        }

        private static void Finalizer(int __state)
        {
            if (__state <= 0) return;                // 本次没登记：不动栈（默认 0 不是父帧快照）
            try { ArcShowcase.Scope.ExitCustomerState(__state); }
            catch (Exception e) { ArcLog.Error("showcase customer exit failed", e); }
        }
    }

    /// <summary>
    /// **缝 3／选客调用点 → 类别表（也是类别组装的唯一生产位置）**：<c>GetDisplayCaseCustomer()</c> 里那句
    /// <c>call ShowcaseHelper.GetDisplayCaseType()</c>（实际 IL：<c>IL_0006: call class List`1&lt;string&gt;
    /// ShowcaseHelper::GetDisplayCaseType()</c>）换成同签名 wrapper
    /// <see cref="ArcShowcasePairing.GetDisplayCaseTypeForCustomer"/>。
    ///
    /// wrapper 只在「栈顶正好是本方法自己的 paired 选客帧」时组装专类并把**真实返回值**绑到那一帧；
    /// 其他一切情形（未配对 / 缺缝 / Aug / 嵌套或重入的选客帧）都直接调原生 GetDisplayCaseType()、
    /// 一个字都不改。所以「认领的类型必须真的在这次选中的表里」这条判据的数据来源只有这一句话，
    /// 全局 Prefix 式接管（会波及第三方 / 直接调用 / 原版 fallback）已彻底删除。
    /// </summary>
    [HarmonyPatch(typeof(ShowcaseHelper), "GetDisplayCaseCustomer", new Type[] { })]
    internal static class ArcShowcaseTypesSeamPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            return ArcShowcaseSeams.Weave(instructions, ArcShowcaseSeams.CustomerToTypes,
                AccessTools.Method(typeof(ShowcaseHelper), "GetDisplayCaseType", new Type[] { }),
                AccessTools.Method(typeof(ArcShowcasePairing), "GetDisplayCaseTypeForCustomer", new Type[] { }));
        }
    }

    /// <summary>
    /// **缝 4／选客调用点 → 类型 factory**：<c>GetDisplayCaseCustomer()</c> 里那句
    /// <c>call ShowcaseHelper.CreateClientByStockType(string)</c>（实际 IL：<c>IL_001b: ldloc.2</c>
    /// 之后 <c>IL_001c: call string ShowcaseHelper::CreateClientByStockType(string)</c>）换成**同签名** wrapper
    /// <see cref="ArcShowcasePairing.CreateClientByStockTypeForCustomer"/>。
    ///
    /// 关键差别（相对上一版）：不再往 IL 里插一条「再装载一次实参」的指令 —— 那样等于复制未知的
    /// 实参加载序列，结构一变就会错位。这里只把 call 本身换成同签名 wrapper：栈上的实参原样就是它，
    /// 认领在 wrapper 里做，认领失败就什么都不发生（原版）。
    /// </summary>
    [HarmonyPatch(typeof(ShowcaseHelper), "GetDisplayCaseCustomer", new Type[] { })]
    internal static class ArcShowcaseFactorySeamPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            return ArcShowcaseSeams.Weave(instructions, ArcShowcaseSeams.CustomerToFactory,
                AccessTools.Method(typeof(ShowcaseHelper), "CreateClientByStockType", new Type[] { typeof(string) }),
                AccessTools.Method(typeof(ArcShowcasePairing), "CreateClientByStockTypeForCustomer", new Type[] { typeof(string) }));
        }
    }
    /// <summary>
    /// **预览缝（只展示；不计入五条生产缝）**：<c>ClienteleUIManager.RefreshUI()</c> 第 71 行那句
    /// <c>List&lt;string&gt; displayCaseType = ShowcaseHelper.GetDisplayCaseType();</c>
    /// （实际 IL：<c>call class [netstandard]List`1&lt;string&gt; ShowcaseHelper::GetDisplayCaseType()</c>）
    /// 换成同签名 wrapper <see cref="ArcShowcasePairing.GetDisplayCaseTypeForPreview"/>。
    ///
    /// 为什么需要它：类别组装原先挂在 <c>GetDisplayCaseType</c> 的**全局 Prefix** 上 —— 那会让任意共享调用
    /// （未配对 / 缺缝的真实派单、Aug、第三方、原版 fallback）都拿到专类，不是 fail closed。
    /// 现在组装只发生在**拥有正链的第 3 条原生调用点**（<see cref="ArcShowcaseTypesSeamPatch"/>）与本预览缝：
    ///   · 预览缝**只展示**：不读真伪、不抽签、不写派单记忆、不认领、不绑任何帧；
    ///   · 五条生产缝没全织上时不组装，直接原版 —— 漏缝也不往预览里混专类。
    /// </summary>
    [HarmonyPatch(typeof(ClienteleUIManager), "RefreshUI", new Type[] { })]
    internal static class ArcShowcasePreviewSeamPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            return ArcShowcaseSeams.Weave(instructions, ArcShowcaseSeams.PreviewToTypes,
                AccessTools.Method(typeof(ShowcaseHelper), "GetDisplayCaseType", new Type[] { }),
                AccessTools.Method(typeof(ArcShowcasePairing), "GetDisplayCaseTypeForPreview", new Type[] { }));
        }
    }

    /// <summary>
    /// 「类别 → 来客 id」映射（<c>ShowcaseHelper.CreateClientByStockType(string type)</c> —— 唯一一个同名方法）。
    ///
    /// 这个方法是**共享入口**：预览、<c>StoreClientManager.PickShopperClient</c>、Aug 伪装链
    /// 以及别的模组 / 别的 factory 回调的直接调用都会落到它。所以这里**不是**「只要外层有派单就接管」，
    /// 而是要求一次精确的认领（<see cref="ArcShowcasePolicy.DispatchScope.EnterFactory"/>）。
    ///
    /// **每次进入都压一帧**，两种结局：
    ///   · <c>paired = true</c>（真选客调用点认领到的那一次）
    ///       - 两个专类：本模组接管回答 id，记 <see cref="ArcShowcasePolicy.DispatchScope.MarkAnswered"/>；
    ///       - 其他（普通）类型：**原样跑原版**（真实 145 / 350 / 吸引力 400 档位），只额外发一次
    ///         「可剔除」许可（<see cref="ArcShowcasePolicy.DispatchScope.MarkNativePassthrough"/>），
    ///         让缝 5 在原版那次 <c>GetTypeTotalValue</c> 里剔相交目标件。
    ///         「走原版价档」与「已回答 id」是**两个独立标记**，不共用同一个。
    ///   · <c>paired = false</c>：unpaired 哨兵帧，原样跑原版；它的回调再进同名 factory 也只能看到哨兵，
    ///     借不到外层被认领那一帧的许可。
    ///
    /// 任何一条不成立都原样走原版 —— 即使外层真派单正在运行、即使第三方此刻直接调这个方法。
    /// </summary>
    [HarmonyPatch(typeof(ShowcaseHelper), "CreateClientByStockType", new Type[] { typeof(string) })]
    internal static class ArcShowcaseClientPatch
    {
        /// <summary>
        /// 这个 Prefix **返回 bool 并且带 <c>ref string __result</c>**，所以 0Harmony 会把它放在
        /// `ldloc runOriginal; brfalse` 的短路保护里：**排在我们前面的补丁一旦返回 false，
        /// 整个 Prefix 会被跳过**（连 <c>__state = 0</c> 那行都不执行，局部变量保持默认 0）。
        /// 而 Postfix / Finalizer 的 IL 生成在 skip 标签之后，照常执行 ——
        /// 所以后置 / 终结必须把 **0 当成「本次未登记」**：不记产出对（不读外帧）、不按 0 弹栈。
        /// 被自己跳过（返回 false 回答专类 id）时也是同一条路：方法体与原生价档都不执行，帧由本次登记值恢复。
        /// </summary>
        [HarmonyPriority(Priority.First)]
        private static bool Prefix(string type, ref string __result, ref int __state)
        {
            __state = 0;                             // 0 = 本次没有登记：后置 / 终结一律不动状态
            try
            {
                bool paired;
                int snapshot = ArcShowcase.Scope.EnterFactory(type, out paired);
                __state = ArcShowcase.Scope.EncodeEntry(snapshot);   // 父帧 id + 1
                if (!paired) return true;             // unpaired 哨兵：原版，且挡掉外层标记

                if (type == ArcShowcasePolicy.TypeHardware)
                {
                    if (!ArcClients.IsRegistered(ArcClients.IdHardwareNerd)) return true;
                    __result = ArcClients.IdHardwareNerd;
                    ArcShowcase.Scope.MarkAnswered();
                    return false;
                }
                if (type == ArcShowcasePolicy.TypeGame)
                {
                    string id = ArcShowcase.ResolveGameClientId();
                    if (id == null) return true;
                    __result = id;
                    ArcShowcase.Scope.MarkAnswered();
                    return false;
                }

                // 被认领的**普通** factory：走真实原版阈值，只在它原生价档入口剔一次相交目标件。
                ArcShowcase.Scope.MarkNativePassthrough();
                return true;
            }
            catch (Exception e)
            {
                ArcLog.Error("ShowcaseHelper.CreateClientByStockType prefix failed", e);
                return true;
            }
        }

        private static void Postfix(string type, string __result, int __state)
        {
            if (__state <= 0) return;                // 本次没登记：不读任何帧（尤其不把外层的链当自己）
            try { ArcShowcase.Scope.RecordFactoryResultState(__state, type, __result); }
            catch (Exception e) { ArcLog.Warn("showcase factory record failed: " + e.Message); }
        }

        private static void Finalizer(int __state)
        {
            if (__state <= 0) return;                // 本次没登记：绝不按默认 0 弹父链
            ArcShowcase.Scope.ExitFactoryState(__state);
        }
    }

    /// <summary>
    /// **缝 5／factory → 原生价档入口**：<c>CreateClientByStockType</c> 里那句
    /// <c>call ShowcaseHelper.GetTypeTotalValue(string)</c>（实际 IL：<c>IL_0017: call int32
    /// ShowcaseHelper::GetTypeTotalValue(string)</c>）换成同签名 wrapper
    /// <see cref="ArcShowcasePairing.GetTypeTotalValueForSelected"/>。
    ///
    /// 这是普通类型「原生估价生效」的那一处：
    ///   · 只有被认领的**普通** factory 才会拿到许可（<see cref="ArcShowcasePolicy.DispatchScope.TryTakeNativePricedTotal"/>）；
    ///   · 许可只发一次，同一次 factory 里第二次直接调同名价档函数拿不到（不会误剔）；
    ///   · 其他任何调用（Aug、共享 shopper、第三方直接调、原版别处）都走原生实现、值一个字都不改。
    ///
    /// 注意：**没有**再对 GetTypeTotalValue 挂 Prefix —— 那样「别处直接调同名价档函数」也能借到外层帧。
    /// </summary>
    [HarmonyPatch(typeof(ShowcaseHelper), "CreateClientByStockType", new Type[] { typeof(string) })]
    internal static class ArcShowcaseTotalValueSeamPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            return ArcShowcaseSeams.Weave(instructions, ArcShowcaseSeams.FactoryToTotalValue,
                AccessTools.Method(typeof(ShowcaseHelper), "GetTypeTotalValue", new Type[] { typeof(string) }),
                AccessTools.Method(typeof(ArcShowcasePairing), "GetTypeTotalValueForSelected", new Type[] { typeof(string) }));
        }
    }

    /// <summary>
    /// Aug 伪装链的作用域开关：作用域内 <c>GetDisplayCaseType</c> / <c>CreateClientByStockType</c> /
    /// <c>GetTypeTotalValue</c> 全部按原版跑（保留 MATERIAL / MEDICAL 筛选、伪装候选、价值与原始回退）。
    /// 它同时压住选客认领（<see cref="ArcShowcasePolicy.DispatchScope.ClaimSelectedType"/> 在 Aug 里一律不认），
    /// 所以 Aug 链即使和真派单叠在一起也不会被本模组接管。
    ///
    /// 入口是**只注入 <c>ref int __state</c> 的 void Prefix**：0Harmony 的 <c>AffectsOriginal</c> 对
    /// 「只注入 State」的 prefix 返回 false，所以它不会被 `ldloc runOriginal; brfalse` 包住 ——
    /// 别的补丁先返回 false 也不会把 Aug 隔离漏掉（上一版是 bool Prefix，会被短路跳过）。
    /// 登记值同样是 <c>进入前深度 + 1</c>，**0 = 未登记**：Finalizer 拿到默认 0 时绝不能按「深度 0」恢复，
    /// 否则一层内层调用就会把外层 Aug 整段清空。嵌套与异常都不泄漏。
    /// 签名：ShowcaseHelper.CreateDisplayCaseAugBuyer() —— 无参。
    /// </summary>
    [HarmonyPatch(typeof(ShowcaseHelper), "CreateDisplayCaseAugBuyer", new Type[] { })]
    internal static class ArcShowcaseAugScopePatch
    {
        [HarmonyPriority(Priority.First)]
        private static void Prefix(ref int __state)
        {
            __state = 0;                             // 0 = 本次没有登记
            try { __state = ArcShowcase.Scope.EncodeEntry(ArcShowcase.Scope.EnterAug()); }
            catch (Exception e) { ArcLog.Error("showcase aug entry failed", e); }   // 失败就保持 0：Finalizer 什么都不做
        }

        private static void Finalizer(int __state)
        {
            if (__state <= 0) return;                // 本次没登记：绝不清外层 Aug 的深度
            try { ArcShowcase.Scope.ExitAugState(__state); }
            catch (Exception e) { ArcLog.Error("showcase aug exit failed", e); }
        }
    }

    /// <summary>
    /// 专类显示名的极窄短路（无蓝字路径）。
    ///
    /// 专类常量不是原版类型，直接落到 TypeHelper.GetTypeDisplayName 会查
    /// LocHelper.GetLocalizedMechanic("type_arc_game_goods") 并当场刷一条
    /// [Translation Error ...] 蓝字 —— 和当年 "type_misc" 的坑一模一样。
    /// 所以：
    ///   · Prefix 只认这两个常量，直接给「游戏 / 硬件」并短路（连查询都不发起，因此没有蓝字）；
    ///   · Postfix 再兜一次（万一别的模组先接管了同一个方法）。
    /// 原版与其他模组的任何类型都不受影响（不写本地化表、不改 TypeHelper 的清单）。
    /// 签名：TypeHelper.GetTypeDisplayName(string typeConst)。
    /// </summary>
    [HarmonyPatch(typeof(TypeHelper), "GetTypeDisplayName", new Type[] { typeof(string) })]
    internal static class ArcShowcaseTypeNamePrefixPatch
    {
        private static bool Prefix(string typeConst, ref string __result)
        {
            try
            {
                string label = ArcShowcasePolicy.DisplayNameOf(typeConst);
                if (label == null) return true;
                __result = label;
                return false;
            }
            catch { return true; }
        }
    }

    [HarmonyPatch(typeof(TypeHelper), "GetTypeDisplayName", new Type[] { typeof(string) })]
    internal static class ArcShowcaseTypeNamePostfixPatch
    {
        private static void Postfix(string typeConst, ref string __result)
        {
            try
            {
                string label = ArcShowcasePolicy.DisplayNameOf(typeConst);
                if (label != null) __result = label;
            }
            catch { }
        }
    }

    /// <summary>
    /// 玩家可见的专类标签：「 [游戏] / [硬件]」。
    ///
    /// 挂在原版 <c>CommonTooltipHelper.CreateItemTypeTooltip(RichTextBuilder, GameItem)</c> 上，
    /// 只做**追加**：
    ///   · 原版那一行行的类型标签（MATERIAL / LUXURY_ITEM …）一条不改、不替换、不吞；
    ///   · 只对本模组两个专类的物品加，别的物品（含别的模组的专类货）原样；
    ///   · 正版与盗版盘**显示同一条「[游戏]」** —— 真伪是秘密，绝不在这里泄露；
    ///   · 颜色沿用原版普通类型标签的 LightCyan，字号/前缀格式与原版逐字同构（" [" + 名 + "]"）。
    ///
    /// 为什么不走 TypeHelper.GetTypeDisplayName：专类常量不是原版类型，走那条会去查
    /// Mechanic 表并刷 [Translation Error] 蓝字。这里直接用策略层的显示名常量，不发起任何本地化查询。
    /// 签名：CommonTooltipHelper.CreateItemTypeTooltip(RichTextBuilder builder, GameItem item)。
    /// </summary>
    [HarmonyPatch(typeof(CommonTooltipHelper), "CreateItemTypeTooltip", new Type[] { typeof(RichTextBuilder), typeof(GameItem) })]
    internal static class ArcShowcaseItemTagTooltipPatch
    {
        private static void Postfix(RichTextBuilder builder, GameItem item)
        {
            try
            {
                if (builder == null || item == null) return;
                ArcadeKind kind = ArcShowcase.KindOf(item);
                string label = (kind == ArcadeKind.Game) ? ArcShowcasePolicy.DisplayGame
                             : (kind == ArcadeKind.Hardware) ? ArcShowcasePolicy.DisplayHardware
                             : null;
                if (label == null) return;
                // 原版方法结尾会留一个待写的行尾（AddLine("")），这里先把它消费掉再补一个新行尾，
                // 于是排版与原版完全一致：类型行下面紧跟一行专类标签，不额外撑高也不粘到下一节。
                builder.AddLine(" [" + label + "]", true, RenderHandler.ColorPalette.LightCyan);
            }
            catch (Exception e) { ArcLog.Warn("item type tag tooltip failed: " + e.Message); }
        }
    }

    /// <summary>
    /// 五处**真实原版调用点**（+ 一处只展示的预览缝）的同签名 wrapper 桥 —— 只由
    /// <see cref="ArcShowcaseSeams"/> 织进原版 IL，每一处都替换原来的那条 <c>call</c>
    /// （栈签名完全一致），除此之外没有任何地方调用它们。
    ///
    /// 为什么必须是 <c>public</c>：这些调用指令的**调用方是 Assembly-CSharp**，
    /// 而我们自己的类型都是 internal；织进别人程序集的 IL 去调另一个程序集的 internal 成员
    /// 在某些运行时会被可见性检查挡掉（MethodAccessException）。所以这里开出 public 桥，
    /// 内部再转给 <see cref="ArcShowcase.Scope"/> / <see cref="ArcShowcase"/>
    /// （参数与返回值全部是公开类型，不泄露 internal 类型）。
    ///
    /// 结构（这一版）：**帧在目标方法入口压**（Prefix/Finalizer，<c>__state</c> 用「0 = 本次未登记」编码），
    /// wrapper 只负责压一枚**短命一次性令牌**（缝 3 是组装 + 绑表，缝 4 是认领，缝 5 是一次价档许可），
    /// 所以每个 wrapper 都是「五缝闸门 → 压令牌 / 认领 → 原方法 → finally 清」的小结构：
    ///   · 五条生产缝没全织上 → 连令牌都不压，直接原版（缺 seam 不半接管）；
    ///   · 抛异常时令牌 / 认领都由 finally 清掉，**不吞原始异常**；
    ///   · 原版 fallback 每个 wrapper 只有一处、且在 try 之外 —— 原版自己抛就原样上抛，不重试；
    ///   · 嵌套 / 重入各有各的 owner 帧，退出内层不会清掉父帧。
    /// </summary>
    public static class ArcShowcasePairing
    {
        /// <summary>
        /// 缝 1：<c>StoreClientManager.HandleShowcaseClient()</c> 里那句
        /// <c>call ShowcaseHelper.HandleDisplayCase()</c> 的替换。
        ///
        /// **不压帧**：只压一枚"这次进入来自原生宿主调用点"的一次性令牌，由 HandleDisplayCase
        /// 的方法入口（<see cref="ArcShowcaseHandleEntryPatch"/>）消费。于是从回调里直接 / 重入调同名方法
        /// 没有令牌 → unpaired owner 帧 → 内层接缝借不到外层。
        /// </summary>
        public static List<StoreClient> HandleDisplayCaseFromHost()
        {
            if (!ArcShowcaseSeams.AllProductionWoven()) return ShowcaseHelper.HandleDisplayCase();
            ArcShowcase.Scope.ArmHandleEntry();
            try
            {
                return ShowcaseHelper.HandleDisplayCase();
            }
            finally
            {
                // 令牌只活一次：正常已被入口消费，异常 / 补丁缺失路径也在这里清掉，绝不留给下一次调用。
                ArcShowcase.Scope.ClearArmedEntry();
            }
        }

        /// <summary>
        /// 缝 2：<c>HandleDisplayCase()</c> 里那句 <c>call ShowcaseHelper.GetDisplayCaseCustomer()</c> 的替换。
        ///
        /// 只有栈顶正好是本链 paired Handle 帧时才压令牌 —— 这就是"内层真实的缝 2 会执行，
        /// 但它借不到外层父帧"的那道关口：直接 / 重入进入的 Handle 是 unpaired，于是这里不压令牌，
        /// 内层选客帧也就是 unpaired。
        /// </summary>
        public static List<(string clientId, string type)> GetDisplayCaseCustomerFromDispatch()
        {
            if (!ArcShowcaseSeams.AllProductionWoven()) return ShowcaseHelper.GetDisplayCaseCustomer();
            if (!ArcShowcase.Scope.ArmCustomerEntryFromOwnedDispatch())
                return ShowcaseHelper.GetDisplayCaseCustomer();
            try
            {
                return ShowcaseHelper.GetDisplayCaseCustomer();
            }
            finally
            {
                ArcShowcase.Scope.ClearArmedEntry();
            }
        }

        /// <summary>
        /// 缝 3：<c>GetDisplayCaseCustomer()</c> 里那句 <c>call ShowcaseHelper.GetDisplayCaseType()</c> 的替换。
        ///
        /// **类别组装的唯一生产位置**：只有栈顶是本方法自己的 paired 选客帧、且五条生产缝都在，
        /// 才组装专类并把**真实返回值**绑到那一帧。其余一切情形（Aug / 直接 / 重入 / 缺缝 / 无目标货）
        /// 都直接调原生、一个字都不改 —— 不再有"共享全局 Prefix 给任意调用返回专类"那条路。
        ///
        /// **原版 fallback 只出现一次、而且在 try 之外**：上一版把「无目标货」那次原生调用写在 try 里，
        /// 原版自己抛异常时会被我们的 catch 抓走、然后再执行一遍原版 —— 那是原版行为被改成「跑两次」。
        /// 现在 try 里只有「自家组装 + 绑表」：失败就退化成「没有自家结果」，
        /// 由下面**唯一那一句**原版调用兜底；原版抛什么就原样往上抛，绝不重试。
        /// </summary>
        public static List<string> GetDisplayCaseTypeForCustomer()
        {
            if (!ArcShowcaseSeams.AllProductionWoven()) return ShowcaseHelper.GetDisplayCaseType();
            if (!ArcShowcase.Scope.OwnsSelectedTypes) return ShowcaseHelper.GetDisplayCaseType();

            List<string> types = null;
            try
            {
                // 只有自家组装与绑表进 try（原版 fallback 一次都不在这里面）
                types = ArcShowcase.ComposeTypes(ArcShowcase.ShowcaseItems());
                if (types != null) ArcShowcase.Scope.NoteCustomerTypes(types);
            }
            catch (Exception e)
            {
                // 我们自己这段算错了：退化成「没有自家结果」，交给下面唯一那次原版 fallback。
                ArcLog.Error("showcase types compose failed (fall back to vanilla once)", e);
                ArcShowcase.Scope.AbandonClaim();
                types = null;
            }

            // 无目标货 / 自家组装失败：**一次**原版 fallback（原版自己的异常原样上抛，不在这里重试第二遍）。
            if (types == null) return ShowcaseHelper.GetDisplayCaseType();
            return types;
        }

        /// <summary>
        /// 缝 4：<c>GetDisplayCaseCustomer()</c> 里那句
        /// <c>call ShowcaseHelper.CreateClientByStockType(string)</c> 的替换。
        /// 先认领「这次实际选中的类型」（只在栈顶 paired 选客帧 + 真实类别表命中时成立），再原样调用；
        /// 认领失败就什么都不发生（原版），unpaired / 别的路径拿不到认领。
        /// </summary>
        public static string CreateClientByStockTypeForCustomer(string type)
        {
            if (!ArcShowcaseSeams.AllProductionWoven()) return ShowcaseHelper.CreateClientByStockType(type);
            ArcShowcase.Scope.ClaimSelectedType(type);
            try
            {
                return ShowcaseHelper.CreateClientByStockType(type);
            }
            finally
            {
                // 认领只给紧接的这一次 factory；正常路径已被 factory 前缀消费，这里保证异常路径也不残留。
                ArcShowcase.Scope.AbandonClaim();
            }
        }

        /// <summary>
        /// 缝 5：<c>CreateClientByStockType(string)</c> 里那句
        /// <c>call ShowcaseHelper.GetTypeTotalValue(string)</c> 的替换。
        ///
        /// 只有「被认领的普通 factory + 类型逐字相等 + 许可还没用过」才剔相交目标件；
        /// 其余一切（Aug、共享 shopper、第三方直接调、别处同名调用）都原样走原生实现。
        ///
        /// 五条生产缝不齐时**先**原版返回：**一个许可都不消费**（缝被删 / 失效时不会把
        /// factory 帧上那一次「可剔除」许可悄悄吃掉）。原版 fallback 只有方法末尾那一句，且在 try 外，
        /// 原版异常原样上抛、不重试。
        /// </summary>
        public static int GetTypeTotalValueForSelected(string type)
        {
            if (!ArcShowcaseSeams.AllProductionWoven()) return ShowcaseHelper.GetTypeTotalValue(type);
            int trimmed;
            try
            {
                if (ArcShowcase.Scope.TryTakeNativePricedTotal(type)
                    && ArcShowcase.TryTrimTypeTotalValue(type, ArcShowcase.ShowcaseItems(), out trimmed))
                {
                    return trimmed;
                }
            }
            catch (Exception e)
            {
                // 我们自己这段算错了：退回原版实现（原版异常照原样往上抛，不被这里吞掉）。
                ArcLog.Error("showcase type total trim failed (fall back to vanilla)", e);
            }
            return ShowcaseHelper.GetTypeTotalValue(type);
        }

        /// <summary>
        /// **预览缝（只展示；不计入五条生产缝）**：<c>ClienteleUIManager.RefreshUI()</c> 第 71 行
        /// <c>List&lt;string&gt; displayCaseType = ShowcaseHelper.GetDisplayCaseType();</c> 的替换。
        ///
        /// 只为了让客流预览把专类也算进去（否则 UI 上永远看不到「游戏 / 硬件」这两组客人）。
        /// 硬约束：**不读真伪、不抽签、不写派单记忆、不认领、不绑任何帧**，也不触碰 Update / Audit 的令牌
        /// （它压根不调用任何目标方法，只做一次只读组装）。
        /// 五条生产缝没全织上时不组装，直接原版 —— 漏缝不往预览里混专类。
        /// </summary>
        public static List<string> GetDisplayCaseTypeForPreview()
        {
            if (!ArcShowcaseSeams.AllProductionWoven()) return ShowcaseHelper.GetDisplayCaseType();
            try
            {
                List<string> preview = ArcShowcase.ComposeTypes(ArcShowcase.ShowcaseItems());
                if (preview != null) return preview;
            }
            catch (Exception e) { ArcLog.Warn("showcase preview types failed (fall back to vanilla): " + e.Message); }
            return ShowcaseHelper.GetDisplayCaseType();
        }
    }
}
