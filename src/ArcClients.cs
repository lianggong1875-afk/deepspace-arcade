using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 电玩店的日常散客 —— 六位买家、四位卖家，加一位展柜专用买家。
    ///
    /// ## 身份全部走原作
    ///
    /// 每位来客都用 <see cref="StoreClientFactionSetup"/> 的 `InitXxx` 建身份（原作自己的写法），
    /// 而不是手写 `clientFaction` 字符串。好处是原作 `CompleteClientCreation` 会按身份
    /// 把该挂的识破档位、该算的禁收规矩都算好，我们不去替它决定。
    ///
    /// 之后再叠一层 <see cref="ArcNpcTraits.Wrap"/>：保留原作对本店原版货（水/香烟/注射器等）
    /// 的眼力，另外补上电玩这六个私有 category 的判定。**替掉**会把这几位客人对原版货的眼力抹了。
    ///
    /// ⚠ 旧版这里写的是 `CompleteClientCreation(true)`（`IgnoreExposeFunc: true`）。
    /// 那不只是跳过识破档位，**连 `noAcceptingContraband` 那整套禁收计算也一起跳过了**。
    /// 现在改回原作的默认路径，禁收规矩才真正生效。
    ///
    /// ## 谁看得出什么（照原作强弱，见 <see cref="ArcNpcTraits.Eye"/>）
    ///
    ///   Blunt   过境游客、上层区收藏者 —— 货色好坏都看不出，只能靠事前规矩筛
    ///   Basic   夜班技工、仓库理货员 —— 只认盘面明显缺陷
    ///   Sharp   电竞少年、装配技师、二手盘卖家、拆机硬件卖家、黑市盘贩 —— 磨损、翻新、装机都瞒不住
    ///   Trained 怀旧收藏家、区域正版代理 —— 连真伪贴标都核（原作里只有通查那一档会看赝品和假印花）
    ///
    /// ## 谁不收什么（全部是原作字段）
    ///
    ///   怀旧收藏家只收正版：`clientBlackIdList` 灌满 `gd_p_*` 与 `*_refurb`，
    ///   原作 `IsClientBuyingThisItem` 第一条就否决，绕不过去（见 <see cref="ArcNpcTraits.RefusePirateDiscs"/>）。
    ///   上层区收藏者沿用展柜谓词 <see cref="ArcShowcase.AcceptUpperGoods"/>（只认真正版）。
    /// </summary>
    internal static class ArcClients
    {
        // ================================================================ 来客 id
        // 前五个是既有已装验证过的 id，保留不改（避免存档里已有客记录对不上）。
        internal const string IdGamer = "arc_gamer";
        internal const string IdHardwareNerd = "arc_hardware_nerd";
        internal const string IdDiscSeller = "arc_disc_seller";
        internal const string IdHwSeller = "arc_hw_seller";
        /// <summary>上层区游戏收藏者 —— **只**由展柜「游戏」专类派出，不进普通池。</summary>
        internal const string IdUpperGameCollector = "arc_ul_game_collector";

        // 本轮新增
        internal const string IdStocker = "arc_stocker";
        internal const string IdTourist = "arc_tourist";
        internal const string IdCollector = "arc_collector";
        internal const string IdEsportsKid = "arc_esports_kid";
        internal const string IdDistributor = "arc_distributor";
        internal const string IdBlackmarket = "arc_blackmarket";

        private static bool _pooled;
        private static readonly HashSet<string> _registeredClientIds = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>规范扩展入口：注册单个来客蓝图（并可选加入普通随机池）。</summary>
        internal static void RegisterClient(string id, Func<StoreClient> factory, int wNormal = 0, int wMid = 0, int wHigh = 0)
        {
            if (string.IsNullOrEmpty(id) || factory == null) return;
            StoreClientListDict.storeClientDict[id] = factory;
            bool isNew = _registeredClientIds.Add(id);
            if (isNew && (wNormal > 0 || wMid > 0 || wHigh > 0))
                StoreClientList.generalPool.Add(factory, wNormal, wMid, wHigh);
        }

        internal static void Unregister()
        {
            _pooled = false;
            try
            {
                if (StoreClientListDict.storeClientDict != null)
                {
                    foreach (string id in _registeredClientIds)
                        StoreClientListDict.storeClientDict.Remove(id);
                }
            }
            catch (Exception e) { ArcLog.Error("ArcClients.Unregister failed", e); }
            _registeredClientIds.Clear();
        }

        // 立绘：一个立绘对多位来客（用户要求），同一立绘下靠台词和脾气区分。
        // 指定的那个没注册成功就退回随机，再不行退回原版散客立绘。
        private const string FaceBuyer1 = "dnpc_buyer_01";
        private const string FaceBuyer2 = "dnpc_buyer_02";
        private const string FaceBuyer3 = "dnpc_buyer_03";
        private const string FaceBuyer4 = "dnpc_buyer_04";
        private const string FaceSeller1 = "dnpc_seller_01";
        private const string FaceSeller2 = "dnpc_seller_02";
        private const string FaceSeller3 = "dnpc_seller_03";
        private const string FaceSeller4 = "dnpc_seller_04";

        internal static void Register()
        {
            if (_pooled) return;
            try
            {
                RegisterClient(IdGamer, CreateGamer, 90, 110, 130);
                RegisterClient(IdHardwareNerd, CreateHardwareNerd, 60, 85, 110);
                RegisterClient(IdDiscSeller, CreateDiscSeller, 75, 95, 115);
                RegisterClient(IdHwSeller, CreateHwSeller, 55, 75, 95);
                RegisterClient(IdUpperGameCollector, CreateUpperGameCollector);
                RegisterClient(IdStocker, CreateStocker, 80, 95, 110);
                RegisterClient(IdTourist, CreateTourist, 70, 100, 130);
                RegisterClient(IdCollector, CreateCollector, 30, 55, 80);
                RegisterClient(IdEsportsKid, CreateEsportsKid, 65, 80, 95);
                RegisterClient(IdDistributor, CreateDistributor, 25, 40, 60);
                RegisterClient(IdBlackmarket, CreateBlackmarket, 45, 60, 75);

                _pooled = true;
                ArcLog.Info("clients registered: 10 in pool + 1 showcase-only (" + IdUpperGameCollector + ")");
                AuditLines();
            }
            catch (Exception e) { ArcLog.Error("ArcClients.Register failed", e); }
        }

        /// <summary>自检：池子里的每一位都得配齐台词，缺了就报出来（不静默）。</summary>
        private static void AuditLines()
        {
            string[] ids =
            {
                IdGamer, IdHardwareNerd, IdDiscSeller, IdHwSeller,
                IdStocker, IdTourist, IdCollector, IdEsportsKid,
                IdDistributor, IdBlackmarket, IdUpperGameCollector
            };
            for (int i = 0; i < ids.Length; i++)
            {
                if (!ArcClientLines.Has(ids[i]))
                    ArcLog.Error("client lines missing for " + ids[i], null);
            }
        }

        /// <summary>这个来客 id 是否已经登记进宿主来客表（没登记就别往原版入口返回它）。</summary>
        internal static bool IsRegistered(string identifier)
        {
            return !string.IsNullOrEmpty(identifier)
                && StoreClientListDict.storeClientDict != null
                && StoreClientListDict.storeClientDict.ContainsKey(identifier);
        }

        // ================================================================ 底盘

        /// <summary>
        /// 买家底盘：身份、立绘、预算、意图、识破档位。
        /// `init` 是原作的 `StoreClientFactionSetup.InitXxx`（身份），`eye` 是电玩这边补的眼力。
        /// </summary>
        private static void CommonBuyer(StoreClient c, string id, string name, string face,
                                        Action<StoreClient> init, ArcNpcTraits.Eye eye, int budget)
        {
            c.identifier = id;
            c.displayName = name;
            c.spriteName = Face(face, true);
            UseIdentity(c, init);
            c.useClientBudget = true;
            c.SetBudget(budget);
            c.clientIntent = StoreClient.ClientIntent.BUY;
            // 不在此处提前 Seal：各具体工厂配完标签/黑名单/对话后在末尾统一调用一次 Seal(c, eye)
        }

        /// <summary>卖家底盘：上门卖东西，只卖不买，整单按批发价谈。</summary>
        private static void CommonSeller(StoreClient c, string id, string name, string face,
                                         Action<StoreClient> init, ArcNpcTraits.Eye eye,
                                         int wholesaleDiscount)
        {
            c.identifier = id;
            c.displayName = name;
            c.spriteName = Face(face, false);
            UseIdentity(c, init);
            c.useClientBudget = false;
            c.clientIntent = StoreClient.ClientIntent.SELL;
            // 上门典当的散客自己也知道急出手要折价
            c.SetWholesale(wholesaleDiscount);
            // 不在此处提前 Seal：各具体工厂配完对话与上货动作后在末尾统一调用一次 Seal(c, eye)
        }

        /// <summary>挂原作身份；万一本机宿主缺这个入口，退回同名阵营字符串，不让整位来客建不出来。</summary>
        private static void UseIdentity(StoreClient c, Action<StoreClient> init)
        {
            try
            {
                if (init != null) init(c);
            }
            catch (Exception e) { ArcLog.Error("client identity setup failed, falling back to faction string", e); }
            if (string.IsNullOrEmpty(c.clientFaction)) c.clientFaction = "FACTION_LOWER_LEVEL";
        }

        /// <summary>
        /// 收尾：先让原作按身份把该挂的挂好，再把电玩这一档**并**进识破判定，最后换掉路人口吻的台词。
        ///
        /// 必须先 `CompleteClientCreation()`（默认 `IgnoreExposeFunc: false`）：
        /// 它负责 `noAcceptingContraband` 那套禁收计算，跳过它禁收就是空的。
        /// </summary>
        private static void Seal(StoreClient c, ArcNpcTraits.Eye eye)
        {
            Func<ItemFeature, StoreClient, bool> vanilla = null;
            try
            {
                c.AddBasicDialog();
                InstallDealLine(c);        // 必须在 CompleteClientCreation 之前
                c.CompleteClientCreation();
                InstallLeaveLine(c);       // 收场语随后覆盖，不参与 startAction 组合
                vanilla = c.canClientExposeFeature;
            }
            catch (Exception e) { ArcLog.Error("CompleteClientCreation failed for " + c.identifier, e); }
            // 保留原作那一档（原版货的眼力），叠加电玩这一档
            c.canClientExposeFeature = ArcNpcTraits.Wrap(vanilla, eye);
        }

        /// <summary>
        /// 成交那句换成本店口吻。
        ///
        /// 必须在 `CompleteClientCreation` **之前**装：原版会把
        /// `() =&gt; OnDealAccepted(acceptDealDialogue)` 组合到 `acceptDealDialogue.startAction` 上，
        /// 晚装这段组合就不会发生，成交后的收尾（业务做完补播 allDoneDialogue）整个断掉。
        /// 不装则玩家成交时冒出来的是原版路人那套通用台词。
        /// </summary>
        private static void InstallDealLine(StoreClient c)
        {
            string deal = ArcClientLines.Deal(c.identifier);
            if (string.IsNullOrEmpty(deal)) return;
            c.acceptDealDialogue = new Dialogue().SetText(c.displayName, deal);
            c.acceptDealDialoguePlayed = false;
        }

        /// <summary>
        /// 收场那句只在"业务全做完"时才该说 —— 原版正是这时才播 `allDoneDialogue`
        /// （`OnDealAccepted` 判断 `IsClientBusinessDone`）。默认那句是原版路人通用台词，
        /// 这里换成这位来客自己的收场语，并补上"说完就走"的 EndAction 和 2.4 秒留白。
        /// </summary>
        private static void InstallLeaveLine(StoreClient c)
        {
            string leave = ArcClientLines.Leave(c.identifier);
            Dialogue done = new Dialogue();
            if (!string.IsNullOrEmpty(leave)) done.SetText(c.displayName, leave);
            done.SetEndAction(() => ArcHost.DismissCurrentClient(false));
            done.endActionDelay = ArcHost.LingerSeconds;
            c.allDoneDialogue = done;
        }

        /// <summary>指定立绘；没注册成功就随机，再不行退回原版散客。</summary>
        private static string Face(string prefer, bool buyer)
        {
            if (!string.IsNullOrEmpty(prefer) && ArcNpcPortraits.Has(prefer)) return prefer;
            string any = buyer ? ArcNpcPortraits.PickClient() : ArcNpcPortraits.PickSeller();
            if (!string.IsNullOrEmpty(any)) return any;
            return SpriteDict.Instance != null ? SpriteDict.GetRandomScavSpriteName() : null;
        }

        /// <summary>开场白 + 收场动作。四情境台词见 <see cref="ArcClientLines"/>。</summary>
        private static Dialogue Say(StoreClient c)
        {
            string open = ArcClientLines.Open(c.identifier);
            if (string.IsNullOrEmpty(open)) open = "有货吗？我看看。";
            return c.mainDialogue.SetText(c.displayName, open);
        }

        /// <summary>开局天赋「下层区旧货鉴定人」是否生效 —— 生效时卖家带来的货成色更好。</summary>
        private static bool AppraiserPerkActive()
        {
            return StartingPerk.IsPerkActive(ArcPerks.IdAppraiser);
        }

        // ================================================================ 买家

        /// <summary>夜班技工：下班消遣，买盘为主，也看看整机。眼力一般。</summary>
        internal static StoreClient CreateGamer()
        {
            StoreClient c = new StoreClient();
            CommonBuyer(c, IdGamer, "夜班技工", FaceBuyer1,
                        StoreClientFactionSetup.InitLowerLevelCitizen,
                        ArcNpcTraits.Eye.Basic,
                        180 + RNG.GetRandomInt(0, 120) + StoreStation.GetDayCounter() * 3);

            Dialogue d = Say(c);
            // 本周有热销新作：追加一句点名求购，并且这周他愿意多掏一点
            string hot = ArcRelease.CurrentTitleName();
            if (!string.IsNullOrEmpty(hot))
            {
                string raw = ArcSilverWolfLines.PickLine(ArcSilverWolfLines.BuyerHotTitleHints);
                string hint = !string.IsNullOrEmpty(raw) ? string.Format(raw, hot) : null;
                if (!string.IsNullOrEmpty(hint)) d = d.NextDialogue().SetText(c.displayName, hint);
                // premiumBuy 是原版"买家溢价收购"标记
                c.clientItemFeatureBuying.Add("premiumBuy");
            }
            // 收场语不挂在这里：AddBasicDialog 的 allDoneDialogue 已经换成他自己的那句，
            // 只会在"业务全做完"时才播（Seal → InstallLeaveLine）。

            c.clientBuyingTagList.Add(ArcDiscs.TagDisc);
            c.clientBuyingTagList.Add(ArcHardware.TagConsole);
            Seal(c, ArcNpcTraits.Eye.Basic);
            return c;
        }

        /// <summary>仓库理货员：清仓货的常客，只图便宜，盘面划花了也不计较。</summary>
        internal static StoreClient CreateStocker()
        {
            StoreClient c = new StoreClient();
            CommonBuyer(c, IdStocker, "仓库理货员", FaceBuyer1,
                        StoreClientFactionSetup.InitWorker,
                        ArcNpcTraits.Eye.Basic,
                        120 + RNG.GetRandomInt(0, 80) + StoreStation.GetDayCounter() * 2);

            Say(c);

            c.clientBuyingTagList.Add(ArcDiscs.TagDisc);
            Seal(c, ArcNpcTraits.Eye.Basic);
            return c;
        }

        /// <summary>
        /// 过境游客：什么新拿什么，货色好坏分不出 —— 原作 Tourist 那一档对电玩品类一条都不查。
        /// 想脱手可疑货，这类客人是最好说话的。
        /// </summary>
        internal static StoreClient CreateTourist()
        {
            StoreClient c = new StoreClient();
            CommonBuyer(c, IdTourist, "过境游客", FaceBuyer2,
                        StoreClientFactionSetup.InitTourist,
                        ArcNpcTraits.Eye.Blunt,
                        260 + RNG.GetRandomInt(0, 180) + StoreStation.GetDayCounter() * 2);

            Say(c);

            c.clientBuyingTagList.Add(ArcDiscs.TagDisc);
            c.clientBuyingTagList.Add(ArcHardware.TagConsole);
            Seal(c, ArcNpcTraits.Eye.Blunt);
            return c;
        }

        /// <summary>
        /// 怀旧收藏家：只收盒装初版正版 —— 靠**事前**黑名单拦住盗版和翻新件，
        /// 同时他本人是唯一会核对真伪贴标的散客（Trained 档，照原作通查那一档）。
        /// </summary>
        internal static StoreClient CreateCollector()
        {
            StoreClient c = new StoreClient();
            CommonBuyer(c, IdCollector, "怀旧收藏家", FaceBuyer3,
                        StoreClientFactionSetup.InitUpperLevelCitizen,
                        ArcNpcTraits.Eye.Trained,
                        620 + RNG.GetRandomInt(0, 300) + StoreStation.GetDayCounter() * 2);

            Say(c);

            c.clientBuyingTagList.Add(ArcDiscs.TagDisc);
            // 只收正版：原作 IsClientRefusingItem 的第一道逐件否决
            ArcNpcTraits.RefusePirateDiscs(c);
            ArcNpcTraits.RefuseRefurbished(c);
            Seal(c, ArcNpcTraits.Eye.Trained);
            return c;
        }

        /// <summary>电竞少年：硬件为主，装机门道熟，修过的卡一眼看穿。</summary>
        internal static StoreClient CreateEsportsKid()
        {
            StoreClient c = new StoreClient();
            CommonBuyer(c, IdEsportsKid, "电竞少年", FaceBuyer4,
                        StoreClientFactionSetup.InitLowerLevelCitizen,
                        ArcNpcTraits.Eye.Sharp,
                        300 + RNG.GetRandomInt(0, 160) + StoreStation.GetDayCounter() * 3);

            Say(c);

            c.clientBuyingTagList.Add(ArcHardware.TagGpu);
            c.clientBuyingTagList.Add(ArcHardware.TagRam);
            c.clientBuyingTagList.Add(ArcHardware.TagConsole);
            Seal(c, ArcNpcTraits.Eye.Sharp);
            return c;
        }

        /// <summary>终端装配技师：帮人装机，看焊盘和螺丝口，翻新件按旧货价算。</summary>
        internal static StoreClient CreateHardwareNerd()
        {
            StoreClient c = new StoreClient();
            CommonBuyer(c, IdHardwareNerd, "终端装配技师", FaceBuyer4,
                        StoreClientFactionSetup.InitLowerLevelCitizen,
                        ArcNpcTraits.Eye.Sharp,
                        320 + RNG.GetRandomInt(0, 200) + StoreStation.GetDayCounter() * 4);

            Say(c);

            c.clientBuyingTagList.Add(ArcHardware.TagGpu);
            c.clientBuyingTagList.Add(ArcHardware.TagRam);
            // 组装好的整机他也收（插满显卡内存的终端比散件更值钱，见 ArcConsole 的集装溢价）
            c.clientBuyingTagList.Add(ArcHardware.TagConsole);
            Seal(c, ArcNpcTraits.Eye.Sharp);
            return c;
        }

        /// <summary>
        /// 上层区游戏收藏者（展柜专用）—— 只在展柜里存在**合格正版成品**时才可能被派出。
        ///
        /// 收货判定的硬要求：不能留任何宽泛购货标签/ID。
        /// `IsClientBuyingThisItem` 的判定顺序是「否决 → 标签 → ID → 谓词」，标签/ID 之间是 OR ——
        /// 只要留一条 GAME_DISC_TAG，盗版盘就能绕开正版要求被收走。
        /// 所以两个列表清空，只挂一条真实谓词（读 realCondition）。
        ///
        /// 眼力按用户口径设为 Blunt：这位客人**看不出**货色猫腻，他能只收正版
        /// 靠的是上面那条事前谓词，不是靠当场识破。
        /// </summary>
        internal static StoreClient CreateUpperGameCollector()
        {
            StoreClient c = new StoreClient();
            CommonBuyer(c, IdUpperGameCollector, "上层区游戏收藏者", FaceBuyer3,
                        StoreClientFactionSetup.InitUpperLevelCitizen,
                        ArcNpcTraits.Eye.Blunt,
                        750 + RNG.GetRandomInt(0, 250) + StoreStation.GetDayCounter());

            Say(c);

            // 刻意留空：任何一条宽泛标签都会整体绕开下面的正版谓词
            c.clientBuyingTagList.Clear();
            c.clientBuyingIdList.Clear();
            c.willAcceptItem = ArcShowcase.AcceptUpperGoods;

            Seal(c, ArcNpcTraits.Eye.Blunt);
            // Seal 里 CompleteClientCreation 可能会补东西，谓词在这里再钉一次
            c.willAcceptItem = ArcShowcase.AcceptUpperGoods;
            return c;
        }

        // ================================================================ 卖家

        /// <summary>
        /// 二手盘卖家：抱着几盒旧盘上门变现。
        /// 交给玩家的是**未鉴定**的货：盗版盘在鉴定前按正版价摆着，
        /// 磨损盘则如实标着成色，压价收进来再抛光转卖就是这门生意。
        /// </summary>
        internal static StoreClient CreateDiscSeller()
        {
            StoreClient c = new StoreClient();
            CommonSeller(c, IdDiscSeller, "二手盘卖家", FaceSeller1,
                         StoreClientFactionSetup.InitLowerLevelCitizen,
                         ArcNpcTraits.Eye.Sharp, -12);

            // 开场白说完就把货摆上柜台（收场语交给 allDoneDialogue，只在业务做完时说）
            Say(c).SetEndAction(() => StockDiscs(45, 2, 3));

            Seal(c, ArcNpcTraits.Eye.Sharp);
            return c;
        }

        /// <summary>区域正版代理：正规渠道带发行标，货色最干净，也最会看货。</summary>
        internal static StoreClient CreateDistributor()
        {
            StoreClient c = new StoreClient();
            CommonSeller(c, IdDistributor, "区域正版代理", FaceSeller3,
                         StoreClientFactionSetup.InitUpperLevelCitizen,
                         ArcNpcTraits.Eye.Trained, -8);

            Say(c).SetEndAction(() => StockDiscs(100, 2, 2));

            Seal(c, ArcNpcTraits.Eye.Trained);
            return c;
        }

        /// <summary>黑市盘贩：整箱杂盘，盗版居多，不挑不问，也不解释货源。</summary>
        internal static StoreClient CreateBlackmarket()
        {
            StoreClient c = new StoreClient();
            CommonSeller(c, IdBlackmarket, "黑市盘贩", FaceSeller4,
                         StoreClientFactionSetup.InitBlackMarket,
                         ArcNpcTraits.Eye.Sharp, -18);

            Say(c).SetEndAction(() => StockDiscs(22, 3, 4));

            Seal(c, ArcNpcTraits.Eye.Sharp);
            return c;
        }

        /// <summary>拆机硬件卖家：机房和导航终端上拆下来的配件，全新与翻新混着来。</summary>
        internal static StoreClient CreateHwSeller()
        {
            StoreClient c = new StoreClient();
            CommonSeller(c, IdHwSeller, "拆机硬件卖家", FaceSeller2,
                         StoreClientFactionSetup.InitWorker,
                         ArcNpcTraits.Eye.Sharp, -15);

            Say(c).SetEndAction(() => StockHardware());

            Seal(c, ArcNpcTraits.Eye.Sharp);
            return c;
        }

        // ================================================================ 上货

        /// <summary>卖家带几张盘：`genuineChance` 是正版比例，`extra` 是随机加量。</summary>
        private static void StockDiscs(int genuineChance, int baseCount, int extra)
        {
            bool sharpEye = AppraiserPerkActive();
            int planned = baseCount + RNG.GetRandomInt(0, extra);
            if (sharpEye && RNG.Roll(30)) planned++;
            // 眼力好的店主，卖家也更愿意拿真货来换钱
            int chance = sharpEye ? Math.Min(100, genuineChance + 15) : genuineChance;

            int day = ArcSupply.Today();
            int placed = 0, blocked = 0;
            for (int i = 0; i < planned; i++)
            {
                // 版别与作品各抽一次：抽到什么就是什么，不因为没有候选就改投另一版别
                bool genuine = RNG.Roll(chance);
                string key = RandomTitleKey();
                ArcSupplyEdition edition = genuine ? ArcSupplyEdition.Genuine : ArcSupplyEdition.Pirate;

                string deny = ArcSupply.DenyReason(key, edition, day, ArcSupplyChannel.VendorSale);
                if (deny != null) { blocked++; continue; }   // 这一件不发；计划数与实际投放数分开记

                Place((genuine ? ArcDiscs.PrefixGenuine : ArcDiscs.PrefixPirate) + key);
                placed++;
            }
            ArcLog.Info("disc seller planned=" + planned + " placed=" + placed + " blocked=" + blocked
                        + " (genuineChance=" + chance + ", sharpEye=" + sharpEye + ", day=" + day + ")");
        }

        private static string RandomTitleKey()
        {
            if (ArcDiscs.Titles.Length == 0) return "brokenring";
            return ArcDiscs.Titles[RNG.GetRandomInt(0, ArcDiscs.Titles.Length - 1)].Key;
        }

        private static void StockHardware()
        {
            bool sharpEye = AppraiserPerkActive();
            int count = 2 + RNG.GetRandomInt(0, 1);          // 2~3 件
            int refurbChance = sharpEye ? 30 : 45;

            string[] pool =
            {
                "hw_gpu_mk1", "hw_gpu_mk2", "hw_gpu_mk3",
                "hw_ram_32x", "hw_ram_64x", "hw_ram_128x",
                "hw_console",
            };

            for (int i = 0; i < count; i++)
            {
                string id = pool[RNG.GetRandomInt(0, pool.Length - 1)];
                if (RNG.Roll(refurbChance)) id += ArcHardware.RefurbSuffix;
                Place(id);
            }
            ArcLog.Info("hardware seller brought " + count + " parts (sharpEye=" + sharpEye + ")");
        }

        /// <summary>把上门卖家带来的货摆到柜台上（owned = false：玩家得付钱收进来）。</summary>
        private static void Place(string identifier)
        {
            if (string.IsNullOrEmpty(identifier)) return;
            PlayerStore store = ArcHost.Store;
            if (store == null) return;
            try { store.AddDirectSellingItemToTable(identifier, isOwend: false); }
            catch (Exception e) { ArcLog.Error("seller place failed: " + identifier, e); }
        }
    }

    /// <summary>
    /// 本模组买家的「兴趣」行补齐（**纯显示层**，判定数据一个字都不动）。
    ///
    /// 背景：原版 <c>NegociationUIManager.BuildInfoBlock</c> 的「兴趣」行只从
    /// <c>clientBuyingTagList</c> 里筛 <c>TypeHelper.ALL_TYPES_LIST</c> 的**品类名**来渲染。
    /// 而本模组的买家用的全是自己的私有标签（<c>GAME_DISC_TAG</c> / <c>GAME_GPU_TAG</c> /
    /// <c>GAME_RAM_TAG</c> / <c>GAME_CONSOLE_TAG</c>），一个都不在那个白名单里；
    /// 上层区游戏收藏者更是刻意清空了标签表（只靠正版谓词把关）。
    /// 结果就是：交易面板上一行"兴趣"都没有，玩家看不出这位客人到底想买什么。
    ///
    /// 这里只在原版算完高度之后补一行标签，不碰任何判定。
    /// 银狼那三位（SELL 模式、标签表为空）会自然返回，不会多画。
    /// </summary>
    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(NegociationUIManager), "BuildInfoBlock", new Type[] { typeof(StoreClient) })]
    internal static class ArcBuyerInterestRowPatch
    {
        private static void Postfix(StoreClient storeClient, ref float __result, NegotiationTabletFrame ___frame)
        {
            try
            {
                if (storeClient == null || ___frame == null || ___frame.infoHost == null) return;
                if (!IsOneOfOurs(storeClient)) return;

                List<string> labels = LabelsFor(storeClient);
                if (labels.Count == 0) return;

                List<TabletUI.TagSpec> tags = new List<TabletUI.TagSpec>(labels.Count);
                for (int i = 0; i < labels.Count; i++)
                    tags.Add(new TabletUI.TagSpec(labels[i],
                                                  TabletStyle.TAG_INTEREST_BG,
                                                  TabletStyle.TAG_INTEREST_TEXT));

                __result += TabletUI.InfoRow(___frame, ___frame.infoHost, __result, "兴趣", tags) + 8f;
            }
            catch (Exception e) { ArcLog.Error("buyer interest row failed", e); }
        }

        /// <summary>只认本模组命名空间（arc_*）；原版来客一律不碰。</summary>
        private static bool IsOneOfOurs(StoreClient c)
        {
            string id = c.identifier;
            return !string.IsNullOrEmpty(id) && id.StartsWith("arc_", StringComparison.Ordinal);
        }

        private static List<string> LabelsFor(StoreClient c)
        {
            List<string> labels = new List<string>();

            // 上层区游戏收藏者刻意清空了标签表（只认"正版"谓词），按身份补固定文案
            if (c.identifier == ArcClients.IdUpperGameCollector)
            {
                labels.Add("正版游戏盘");
                return labels;
            }

            List<string> raw = c.clientBuyingTagList;
            if (raw == null) return labels;
            for (int i = 0; i < raw.Count; i++)
            {
                string zh = LabelOfTag(raw[i]);
                if (zh != null && !labels.Contains(zh)) labels.Add(zh);
            }
            return labels;
        }

        /// <summary>私有标签 → 玩家能读懂的品类词；不认识的一律返回 null（原版自己会画）。</summary>
        private static string LabelOfTag(string tag)
        {
            if (tag == ArcDiscs.TagDisc) return "游戏盘";
            if (tag == ArcHardware.TagGpu) return "显卡";
            if (tag == ArcHardware.TagRam) return "内存";
            if (tag == ArcHardware.TagConsole) return "整机";
            if (tag == ArcHardware.TagHardware) return "硬件";
            return null;
        }
    }
}
