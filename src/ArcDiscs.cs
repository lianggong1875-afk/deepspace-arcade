using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 游戏光盘扩展 —— 物品与真伪鉴定。
    ///
    /// 名录：以现实主流作品为参考起的梗名（不直接套用原名），每款一张独立盘面。
    ///
    /// 真伪设计（关键）：
    ///   · 复用原版 ItemCondition 体系，category = CATEGORY_GAME_LICENSE，正版/盗版互斥。
    ///   · 条件分「显示」与「真相」两层：fakeCondition 给玩家看，realCondition 是实际判据。
    ///   · **盗版把 fakeCondition 伪装成正版**，所以不鉴定看不出来 —— 这正好对应"纸套翻印以假乱真"。
    ///     玩家用放大镜/鉴定师验过之后（DiscoverFeature），realCondition 才暴露为仿冒。
    ///   · 价值差异走 ItemCondition.modValueDisplay，正版不动价、盗版按缺陷往下压。
    ///   · 盗版额外挂一条"缺陷"条件（偏色 / 印刷歪斜 / 无防伪），对应三张贴图之一。
    ///
    /// 鉴定助手兼容：它读的正是 realCondition.identifier，且只认 genuineStamp / counterfeitStamp
    /// 这两个原版标识 —— 所以这里**故意复用原版 identifier**，而不是自造词。
    /// </summary>
    internal static class ArcDiscs
    {
        // ================================================================ id 与常量
        internal const string IdBlank = "gd_blank";
        internal const string PrefixGenuine = "gd_g_";
        internal const string PrefixPirate = "gd_p_";
        internal const string TagDisc = "GAME_DISC_TAG";
        /// <summary>盗版碟当作低级违禁品登记，让原版安检系统自己认出来。</summary>
        internal const string ContrabandItemTag = "CONTRABAND_ITEM_TAG";
        internal const string ContrabandLevelTag = "CONTRABAND_LEVEL";
        internal const string ContrabandLevelLow = "CONTRABAND_LEVEL_LOW";
        /// <summary>真伪条件分类（同一分类内条件互斥）。</summary>
        internal const string CategoryLicense = "CATEGORY_GAME_LICENSE";
        internal const string FeatureLicense = "GAME_LICENSE_TAG";

        /// <summary>缺陷条件分类。</summary>
        internal const string CategoryDefect = "CATEGORY_GAME_DEFECT";
        internal const string FeatureDefect = "GAME_DEFECT_TAG";

        /// <summary>成色条件分类：一手 / 二手 / 损坏。正盗版都可能二手，所以这一层不能暴露真伪。</summary>
        internal const string CategoryWear = "CATEGORY_DISC_WEAR";
        internal const string FeatureWear = "DISC_WEAR_TAG";
        internal const string CondFirsthand = "discFirsthand";
        internal const string CondSecondhand = "discSecondhand";
        internal const string CondDamaged = "discDamaged";
        /// <summary>抛光修复后的盘面（只由「光盘修复膏」产生，正盗版属性一概不动）。</summary>
        internal const string CondMint = "discMint";
        /// <summary>二手的要折价，损坏的几乎不值钱。</summary>
        internal const int WearSecondhandMod = -30;
        internal const int WearDamagedMod = -78;

        /// <summary>
        /// 成品盘名字里那段固定后缀。盗版盘的名字与正版**逐字一致**（伪装的一部分），
        /// 所以这里是唯一定义处：创建时拼名字用它，标签打印机那条显示路径
        /// （ArcLabeler.DisplayName）也认它来替换后缀 —— 只换显示，绝不改 item.name。
        /// </summary>
        internal const string GenuineNameSuffix = "（盒装正版）";

        /// <summary>复用原版真伪标识，鉴定助手/原版放大镜都认得。</summary>
        internal const string CondGenuine = "genuineStamp";
        internal const string CondCounterfeit = "counterfeitStamp";

        // ================================================================ 游戏名录
        internal sealed class Title
        {
            internal string Key;            // 物品 id 后缀
            internal string Name;           // 显示名
            internal string Reference;      // 参考原型（仅注释/文档用）
            internal long GenuineValue;     // 正版基础价
            internal long PirateValue;      // 盗版基础价
            internal int Heat;              // 热度 1~5：影响发售溢价幅度

            internal Title(string key, string name, string reference, long genuine, long pirate, int heat)
            {
                Key = key; Name = name; Reference = reference;
                GenuineValue = genuine; PirateValue = pirate; Heat = heat;
            }

            internal string GenuineId { get { return PrefixGenuine + Key; } }
            internal string PirateId { get { return PrefixPirate + Key; } }
            /// <summary>柜台上显示的是**盒装**，不是散盘 —— 盒子里透明窗露出盘面。</summary>
            internal string GenuineSprite { get { return "gd_box_" + Key; } }
            /// <summary>盗版在柜台上与正版共用同一张图 —— 一眼能看出来就不叫"盗版"。</summary>
            internal string PirateSprite { get { return GenuineSprite; } }
            /// <summary>盒装竖放（脊背朝外）：这一层是玩家真正能分辨款式的地方。</summary>
            internal string BoxUprightSprite { get { return "gd_box_up_" + Key; } }
        }

        internal static readonly Title[] Titles =
        {
            new Title("thatgame",  "那个游戏 VI",   "GTA6",          260, 35, 5),
            new Title("brokenring","碎环",          "艾尔登法环",     220, 30, 4),
            new Title("blackape",  "黑猿：斗战",    "黑神话·悟空",    190, 28, 4),
            new Title("biohazard", "活体危机：安魂","生化危机",       170, 25, 3),
            new Title("wasteland", "荒野之地 4",    "无主之地 4",     180, 26, 3),
            new Title("blockcraft","方块工坊",      "Minecraft",      120, 18, 2),
            new Title("neon2077",  "霓虹 2077",     "赛博朋克 2077",  160, 24, 3),
            new Title("starfield", "深空：星野",    "星空 Starfield", 240, 32, 4),
        };

        /// <summary>三种盗版缺陷（对应三张贴图）。</summary>
        internal static readonly string[] DefectNames = { "印刷偏色", "图案歪斜", "无防伪标" };
        internal static readonly int[] DefectPenalty = { -60, -55, -65 };

        internal static Title Find(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            for (int i = 0; i < Titles.Length; i++)
                if (Titles[i].Key == key) return Titles[i];
            for (int i = 0; i < _extraTitles.Count; i++)
                if (_extraTitles[i].Key == key) return _extraTitles[i];
            return null;
        }

        // ================================================================ 注册与扩展作品表
        private static readonly List<Title> _extraTitles = new List<Title>();

        /// <summary>动态追加自定义盒装游戏作品（供未来内容包 / 跨模组 API 零侵入扩展）。</summary>
        internal static bool RegisterExtraTitle(Title title)
        {
            if (title == null || string.IsNullOrEmpty(title.Key) || string.IsNullOrEmpty(title.Name)) return false;
            if (Find(title.Key) != null) return false;
            _extraTitles.Add(title);
            Title captured = title;
            ArcRegistry.Add(null, captured.GenuineId, () => CreateDisc(captured, true));
            ArcRegistry.Add(null, captured.PirateId, () => CreateDisc(captured, false));
            ArcRegistry.SyncLiveDirectory();
            ArcShowcase.InvalidateIndex();
            ArcLog.Info("ArcDiscs: extra title registered -> " + title.Key + " (" + title.Name + ")");
            return true;
        }

        /// <summary>返回内置 8 款 + 动态扩展的全部游戏作品。</summary>
        internal static List<Title> AllTitles()
        {
            List<Title> all = new List<Title>(Titles.Length + _extraTitles.Count);
            all.AddRange(Titles);
            all.AddRange(_extraTitles);
            return all;
        }

        internal static void Register()
        {
            try
            {
                ArcRegistry.RegisterModule(RegisterEntries);
                ArcLog.Info("game discs registered: " + (Titles.Length + _extraTitles.Count) + " titles (genuine + pirate) + blank");
            }
            catch (Exception e) { ArcLog.Error("GameDiscs.Register failed", e); }
        }

        internal static void Unregister() { }

        internal static void RegisterIntoLive() => ArcRegistry.SyncLiveDirectory();

        internal static void RegisterEntries(ItemDirectory dir)
        {
            ArcRegistry.Add(dir, IdBlank, CreateBlank);

            List<Title> all = AllTitles();
            for (int i = 0; i < all.Count; i++)
            {
                Title captured = all[i];
                ArcRegistry.Add(dir, captured.GenuineId, () => CreateDisc(captured, true));
                ArcRegistry.Add(dir, captured.PirateId, () => CreateDisc(captured, false));
            }
        }


                // gemini 写的光盘描述（正盗版共用，逐字一致）
        internal static readonly Dictionary<string, string> Descs =
            new Dictionary<string, string>
        {
            { "thatgame", "盒装游戏光盘。发行计划改过多次，盘盒上仍印着最早公布的封面。" },
            { "brokenring", "一款以高难度著称的动作游戏光盘，盒内附带一份简易操作说明。" },
            { "blackape", "跨星区发行的大型动作游戏，对终端显卡的性能要求很高。" },
            { "biohazard", "盒装恐怖游戏光盘，封面上印有分级警告。" },
            { "wasteland", "多人合作射击游戏光盘，支持本地联机，在矿工和工人之间卖得很好。" },
            { "blockcraft", "自由建造类沙盒游戏，配置要求极低，老旧终端也能流畅运行。" },
            { "neon2077", "亮黄色封面的角色扮演游戏光盘，讲述旧时代赛博都市的故事。" },
            { "starfield", "太空探索题材的游戏光盘，容量很大，盒背印着一长串配置要求。" },
        };

                // gemini 写的光盘风味文本（正盗版共用）
        internal static readonly Dictionary<string, string> Flavors =
            new Dictionary<string, string>
        {
            { "thatgame", "开发周期比我租下这间店铺的时间还要长。" },
            { "brokenring", "退货率最高的盘，通常连带着摔坏的手柄。" },
            { "blackape", "不少人买回去才发现，自己的机器连开场画面都带不动。" },
            { "biohazard", "夜班保安的常购清单里，这张盘排在咖啡因药片后面。" },
            { "wasteland", "下班后打上两局，才算真正结束这一天。" },
            { "blockcraft", "空间站维修队的人下班了还在里面砌墙。" },
            { "neon2077", "花信用点买一张盘，只为了在屏幕里看看太阳。" },
            { "starfield", "住在这个铁罐头里还不够，回家还要接着开飞船。" },
        };
        // ================================================================ 物品构造
        private static GameItem CreateBlank()
        {
            GameItem item = ArcAssets.NewItem("gd_blank");
            // 占格兜底（第二重保险）：裸盘 32×32 一律显式 2×2 横放，
            // 与 ArcDiscOrientation 切回横放时的 2×2 完全一致（竖放才切 1×2）。
            ArcAssets.SetRectShape(item, 2, 2);
            item.name = ArcTexts.N("gd_blank") ?? "空白光盘";
            item.shortDescription = ArcTexts.D("gd_blank");
            item.flavorText = ArcTexts.F("gd_blank");
            item.unitValue = 12L;
            item.EnableTag(TagDisc);
            // 「材料」= 原版 MaterialDirectory 对 common_electronic / printer_plastic 的归类。
            // 空白盘就是一片待写入的塑料基板，归材料最贴切，且不触发任何机械统计。
            ArcTypes.Set(item, ArcTypes.Material);
            InspectableHelper.InitInspectableItem(item);
            // 右键「切换」：横放 2x2 ↔ 竖放 1x2
            ArcDiscOrientation.Attach(item);
            return item;
        }

        private static GameItem CreateDisc(Title t, bool genuine)
        {
            GameItem item = ArcAssets.NewItem(genuine ? t.GenuineSprite : t.PirateSprite);
            // 占格兜底（第二重保险）：盒装光盘 32×32 一律显式 2×2 横放。
            // 贴图中央的盘盒圆孔/装饰镂空不能影响到碰撞框 —— 差评 Bug 就是这里只剩了 1×1。
            ArcAssets.SetRectShape(item, 2, 2);

            item.EnableTag(TagDisc);
            // 展柜「游戏」专类的物品侧标识：只打**私有标签**，绝不 SetGameItemType ——
            // 物品类型仍是原版 LUXURY_ITEM，所以 tooltip 不会去查 type_arc_game_goods 而刷蓝字。
            // 玩家可见的「[游戏]」由 ArcShowcase 挂在 CommonTooltipHelper.CreateItemTypeTooltip 上的窄补丁追加。
            item.EnableTag(ArcShowcase.TagGameGoods);
            // 市场行情选择器真 Tag：让原版 IsTag 原生命中，彻底告别 GameItem.IsTag 红线补丁
            item.EnableTag(ArcMarket.SelectorAll);
            item.EnableTag(ArcMarket.SelectorFor(t.Key));
            ArcTypes.Set(item, ArcTypes.LuxuryItem);
            InspectableHelper.InitInspectableItem(item);
            int quality = genuine ? 5 : RollPirateQuality();
            item.ModifyTag("ARC_DISC_QUALITY", (TagState qs) => qs.Enable().SetInt(quality));
            // 放大镜检视用的随机检查点：正版全干净，盗版按质量决定缺陷数
            ArcInspect.AssignChecks(item, genuine, quality);
            // 右键「切换」：横放 2x2 ↔ 竖放 1x2
            ArcDiscOrientation.Attach(item);

            if (genuine)
            {
                item.name = t.Name + GenuineNameSuffix;
                item.shortDescription = Descs.ContainsKey(t.Key) ? Descs[t.Key] : "";
                item.flavorText = Flavors.ContainsKey(t.Key) ? Flavors[t.Key] : "";
                item.unitValue = t.GenuineValue;
                item.AddItemFeature(LicenseFeature(true, 0));
                AddWear(item);
                // 行情不再挂在物品上：现价／刷新价由进行中事件的 negociationDatas 按 IsTag 计入，
                // 议价成交价由进入客户区时挂的 Market 事件特征计入（见 ArcMarket）。
            }
            else
            {
                // 盗版：**名称、描述、风味、贴图全部与正版逐字一致**。
                // 玩家在柜台上唯一能看出问题的途径，是拿放大镜去看印刷细节。
                int defect = UnityEngine.Random.Range(0, DefectNames.Length);
                item.name = t.Name + GenuineNameSuffix;
                item.shortDescription = Descs.ContainsKey(t.Key) ? Descs[t.Key] : "";
                item.flavorText = Flavors.ContainsKey(t.Key) ? Flavors[t.Key] : "";
                item.unitValue = t.GenuineValue;          // 先按正版价，由条件往下扣
                item.AddItemFeature(LicenseFeature(false, DefectPenalty[defect]));
                item.AddItemFeature(DefectFeature(defect));
                AddWear(item);

                // 盗版碟按低级违禁品登记，交给原版检查系统自己认出来。
                // 这么挂之后，安检时会走原版的低危分支（当场点出来、不没收、不加声望），
                // 玩家在柜台就被提醒，不再是「先说你通过、回头再扣钱」。
                item.EnableTag(ContrabandItemTag);
                item.ModifyTag(ContrabandLevelTag, (TagState ts) => ts.Enable().SetString(ContrabandLevelLow));
            }

            return item;
        }

        // ================================================================ 条件
        /// <summary>正版/盗版条件。盗版的 fakeCondition 伪装成正版。</summary>
        /// <summary>
        /// 成色条件 —— 一手 / 二手 / 损坏。**正版和盗版都可能二手**，
        /// 所以这一层必须如实显示，不能拿来当伪装（否则玩家能靠成色反推真伪）。
        /// 原版没有磨损的正版盘也就只是"一手"而已。
        /// </summary>
        /// <summary>随机成色：正版也会磨损，盗版也可能被人当新的买到手。与真伪完全独立。</summary>
        /// <summary>盗版像真度分布：越像正版的越少见，但每一张都留得住一处破绽。</summary>
        private static int RollPirateQuality()
        {
            int roll = UnityEngine.Random.Range(0, 100);
            if (roll < 8) return 5;      // 几乎乱真（少见）
            if (roll < 22) return 4;     // 偶发一处
            if (roll < 52) return 3;     // 常见
            if (roll < 80) return 2;     // 粗糙
            return 1;                    // 烂货
        }

        private static void AddWear(GameItem item)
        {
            int roll = UnityEngine.Random.Range(0, 100);
            int wear = roll < 45 ? 0 : (roll < 85 ? 1 : 2);   // 45% 一手 / 40% 二手 / 15% 损坏
            try { item.AddItemFeature(WearFeature(wear)); }
            catch (Exception e) { ArcLog.Warn("AddWear failed: " + e.Message); }
        }

        private static ItemFeature WearFeature(int wear)
        {
            ItemCondition fresh = new ItemCondition
            {
                category = CategoryWear,
                identifier = CondFirsthand,
                display = "成色：一手",
                modValue = 0,
                modValueDisplay = 0,
                isTransformative = true,
                compareValue = 0,
            };
            ItemCondition used = new ItemCondition
            {
                category = CategoryWear,
                identifier = CondSecondhand,
                display = "成色：二手",
                modValue = WearSecondhandMod,
                modValueDisplay = WearSecondhandMod,
                isTransformative = true,
                compareValue = 0,
            };
            ItemCondition broken = new ItemCondition
            {
                category = CategoryWear,
                identifier = CondDamaged,
                display = "成色：损坏",
                modValue = WearDamagedMod,
                modValueDisplay = WearDamagedMod,
                isTransformative = true,
                compareValue = 0,
            };

            ItemFeature f = new ItemFeature(FeatureWear);
            f.identifier = FeatureWear;
            f.category = CategoryWear;
            f.useCondition = true;
            f.isFeatureMatch = true;
            switch (wear)
            {
                case 1: f.fakeCondition = used; f.realCondition = used; break;
                case 2: f.fakeCondition = broken; f.realCondition = broken; break;
                default: f.fakeCondition = fresh; f.realCondition = fresh; break;
            }
            return f;
        }

        private static ItemFeature LicenseFeature(bool genuine, int valueMod)
        {
            ItemFeature f = new ItemFeature(FeatureLicense);
            f.identifier = FeatureLicense;
            f.category = CategoryLicense;
            f.useCondition = true;
            f.isFeatureMatch = true;
            f.SetPreExposedValueMod(0);

            ItemCondition genuineCond = new ItemCondition
            {
                category = CategoryLicense,
                identifier = CondGenuine,
                display = "版权标识：正品",
                modValue = 0,
                modValueDisplay = 0,
                isTransformative = true,
                compareValue = 0,
            };

            ItemCondition pirateCond = null;
            if (!genuine)
            {
                pirateCond = new ItemCondition
                {
                    category = CategoryLicense,
                    identifier = CondCounterfeit,
                    display = "版权标识：仿冒",
                    // 扣价走 modValue（单位是百分数：1 + modValue/100），
                    // 未鉴定时用 fakeCondition（正版条件，modValue=0）所以显示全价，
                    // 鉴定暴露后切 realCondition 才掉到盗版价。
                    modValue = valueMod,
                    modValueDisplay = valueMod,
                    isTransformative = true,
                    compareValue = -90,
                };
            }

            // 显示层：盗版也显示"正品"（未鉴定前看不出）
            f.fakeCondition = genuineCond;
            // 真相层：盗版是真·仿冒，鉴定后暴露
            f.realCondition = genuine ? genuineCond : pirateCond;

            try
            {
                f.SetPublicDisplay("版权标识：正品");
                f.SetActualDisplay("版权标识：" + (genuine ? "正品" : "仿冒"));
            }
            catch (Exception e) { ArcLog.Warn("LicenseFeature display failed: " + e.Message); }

            return f;
        }

        /// <summary>
        /// 盗版缺陷条件（不参与价值，只作鉴定线索）。
        ///
        /// 关键：显示层与真相层必须是**两条不同的条件**。
        /// 原版 useCondition=true 时读的是 condition.display（不是 SetPublicDisplay 那段字），
        /// 以前把 fakeCondition 也指到同一条缺陷条件上，等于未鉴定时议价界面就直说
        /// 「印刷偏色 / 图案歪斜 / 无防伪标」，伪装当场作废；而且
        /// ItemFeature.IsFeatureMatch() 按两个 condition.identifier 是否相同来判，
        /// 同一对象会一直算「一致」，鉴定后也会显示成"没问题"。
        /// </summary>
        private static ItemFeature DefectFeature(int defect)
        {
            ItemFeature f = new ItemFeature(FeatureDefect);
            f.identifier = FeatureDefect + "_" + defect;
            f.category = CategoryDefect;
            f.useCondition = true;

            ItemCondition clean = new ItemCondition
            {
                category = CategoryDefect,
                identifier = "gd_defect_none",
                display = "外观：完好",
                modValue = 0,
                modValueDisplay = 0,
                isTransformative = false,
                compareValue = 0,
            };
            ItemCondition bad = new ItemCondition
            {
                category = CategoryDefect,
                identifier = "gd_defect_" + defect,
                display = "外观：" + DefectNames[defect],
                modValue = 0,
                modValueDisplay = 0,
                isTransformative = false,
                compareValue = 0,
            };

            f.fakeCondition = clean;    // 未鉴定：只说"外观完好"
            f.realCondition = bad;      // 真相：说出具体破绽
            f.SetPublicDisplay("外观：完好");
            f.SetActualDisplay("外观：" + DefectNames[defect]);
            return f;
        }

        // ================================================================ 对外查询
        internal static bool IsDisc(GameItem item)
        {
            return item != null && item.IsTag(TagDisc);
        }

        /// <summary>
        /// 只按 id 查名录（**整键**：前缀后面必须是 Titles 里真实存在的那一款）。
        /// 空白盘 gd_blank、刻录芯片 gd_chip_*、别的模组碰巧叫 gd_g_xxx 的物品都返回 null。
        /// </summary>
        internal static Title TitleOfId(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (id.StartsWith(PrefixGenuine, StringComparison.Ordinal))
                return Find(id.Substring(PrefixGenuine.Length));
            if (id.StartsWith(PrefixPirate, StringComparison.Ordinal))
                return Find(id.Substring(PrefixPirate.Length));
            return null;
        }

        /// <summary>取这条物品对应的游戏（正版或盗版 id 都能识别）。</summary>
        internal static Title TitleOf(GameItem item)
        {
            return item == null ? null : TitleOfId(item.identifier);
        }

        /// <summary>
        /// 是不是**已知作品的盒装成品盘**（正版盗版都算）。
        /// 空白盘 gd_blank、刻录芯片、镜像都不算 —— 它们不是这次展柜的「游戏」品类。
        /// 判据只有标签 + 已发布 id，绝不看显示名（盗版的名称与正版逐字一致）。
        /// </summary>
        internal static bool IsKnownTitleDisc(GameItem item)
        {
            return item != null && item.IsTag(TagDisc) && TitleOf(item) != null;
        }

        /// <summary>
        /// **真实**真伪判定：只看 ItemCondition 的 realCondition，不读 display / 公开伪装层。
        /// 未鉴定或条件缺失一律按「不是正版」处理（保守方向：不会把可疑货派给只收正版的上层买家）。
        /// </summary>
        internal static bool IsRealGenuine(GameItem item)
        {
            if (item == null) return false;
            ItemFeature f = item.FindItemFeatureByCategory(CategoryLicense);
            return f != null && f.realCondition != null && f.realCondition.identifier == CondGenuine;
        }

        // ================================================================ 磨损与抛光
        /// <summary>
        /// 磨损档位：0 = 一手/完好，1 = 二手细痕，2 = 明显磨损。
        /// 看的是**恢复后的真实条件**，不看公开文字 —— 抛光的判据不能被伪装层骗过去。
        /// </summary>
        internal static int WearLevelOf(GameItem item)
        {
            if (item == null) return 0;
            ItemFeature f = item.FindItemFeatureByCategory(CategoryWear);
            if (f == null || f.realCondition == null) return 0;
            string id = f.realCondition.identifier;
            if (id == CondDamaged) return 2;
            if (id == CondSecondhand) return 1;
            return 0;
        }

        /// <summary>
        /// 抛光：把磨损条件改成「盘面：完好如新」（真实值与公开值一起改，掉价归零）。
        ///
        /// 铁律：**绝不碰正盗版属性**。修复膏只能抚平读取面的细痕，
        /// 仿冒盘抛得再亮也变不出防伪码 —— 那是另一条独立条件的真相。
        /// 放大镜上的磨损划痕图层是按这条条件的 identifier 现算的（见 ArcInspect），
        /// 所以这里改完，镜下那层划痕会同步消失。
        /// </summary>
        internal static bool RepairWearToMint(GameItem item)
        {
            try
            {
                if (item == null) return false;
                ItemFeature f = item.FindItemFeatureByCategory(CategoryWear);
                if (f == null) return false;

                ItemCondition mint = new ItemCondition
                {
                    category = CategoryWear,
                    identifier = CondMint,
                    display = "盘面：完好如新",
                    modValue = 0,
                    modValueDisplay = 0,
                    isTransformative = true,
                    compareValue = 0,
                };
                f.fakeCondition = mint;
                f.realCondition = mint;
                f.SetPublicDisplay("盘面：完好如新");
                f.SetActualDisplay("盘面：完好如新");
                ArcLog.Info("disc polished -> mint (" + (item.identifier ?? "?") + ")");
                return true;
            }
            catch (Exception e) { ArcLog.Error("RepairWearToMint failed", e); return false; }
        }
    }
}
