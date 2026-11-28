using System;
using System.Collections.Generic;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 来客的「看货本事」与「禁收规矩」—— **全部照抄原作形状，没有一个自造数值**。
    ///
    /// ## 原作是怎么弄的（reference/Assembly-CSharp）
    ///
    /// 原作识破假货靠的**不是概率**，是一张「能力清单」：
    ///   · `ClientCanExposeFunc` 里每个来客类型一个 `XxxExposeCapacity(ItemFeature, StoreClient)`，
    ///     返回「这位客人有没有本事看出这件货的猫腻」。九档：ALL / Odin / TradeBoard / Scav /
    ///     LL / Sec / Rev / Tourist / UL / Basic。
    ///   · 每一档就是一份**能查的 category 清单**，函数里逐条 `if (category == ...) return ...`。
    ///     例如 `BasicClientExposeCapacity` 只查水质手电 + 香烟；`LLClientExposeCapacity` 查
    ///     水质试纸 + 香烟 + 注射器 + 化学品纯度。
    ///   · **只有 `TradeBoardExposeCapacity` 是通查**：它拿 `ItemConditionList.conditionLookup`
    ///     当总表，任何在表里的 category 只要 `!IsFeatureMatch()` 就算识破 —— 而赝品
    ///     （`CATEGORY_REPLICA`）和假印花（`CATEGORY_GENUINE_STAMP`）只有它在查。
    ///     这就是「游客和上层区客人看不出贴假标」在原作里的真实出处，不是我们编的。
    ///   · 谁来识破由 `StoreClient.CompleteClientCreation` 按身份挂：SCAV → Scav，下层区/黑市 → LL，
    ///     游客 → Tourist，保安 → Sec，上层区 → UL，其余 → Basic。
    ///   · 真正撞破时 `StoreClient.ClientExposeFeature` 只做三件事：弹对峙对话、
    ///     `StoreReputation.ModReputation(faction, -4)`、把 feature 标记已曝光。一击定性，没有 roll。
    ///
    /// 所以本文件照搬的就是这个结构：**四档能力清单**（对应原作由弱到强的四类），
    /// 电玩的六个私有 category 按「这类人有没有可能看出来」分配到各档里。
    ///
    /// ## 禁收也是原作字段
    ///
    /// `StoreClient.IsClientRefusingItem` 是**一票否决**，且 `IsClientBuyingThisItem` 第一条就调它，
    /// 先于标签/ID/谓词所有正面条件。它认这些字段：`clientBlackIdList`（按 identifier）、
    /// `clientBlackTagList`（按 itemType）、`noAcceptingContraband`、`isRequireVariety`、
    /// 化学品等级、危废、奢侈品。
    ///
    /// 我们要的「只收正版」就落在 `clientBlackIdList` 上：把 `gd_p_*`（盗版）和 `*_refurb`
    /// （翻新件）灌进去，数据从 `ArcDiscs.Titles` / `ArcHardware.Parts` 现算，不写死名单。
    ///
    /// 不用 `clientBlackTagList`：我们按既有约定只 `EnableTag`、绝不 `SetGameItemType`
    /// （见 ArcHardware 的说明），而这个字段比对的是 itemTypes，挂上去不会命中。
    ///
    /// 也不用 `noAcceptingContraband`：我们刻意不给盘挂 `CONTRABAND_ITEM_TAG`
    /// （见 ArcPiracyBridge），所以 `ContrabandHelper.IsContraband` 恒为假，那个开关对我们无效。
    /// 它仍由原作 `CompleteClientCreation` 按身份自动算好，我们不碰。
    /// </summary>
    internal static class ArcNpcTraits
    {
        /// <summary>
        /// 看货本事的四档 —— 名字和强弱次序照原作那九档归并，不新增概念。
        /// </summary>
        internal enum Eye
        {
            /// <summary>看不出货本身的门道（对应原作 Tourist / UL 两档）。</summary>
            Blunt = 0,
            /// <summary>只看得见最表面的毛病（对应原作 Basic）。</summary>
            Basic = 1,
            /// <summary>行家眼：磨损、翻新、装机这类手艺痕迹躲不过（对应原作 LL / Sec / Rev / Scav）。</summary>
            Sharp = 2,
            /// <summary>通查：连真伪贴标都核（对应原作 TradeBoard，唯一会查赝品与假印花的档）。</summary>
            Trained = 3,
            /// <summary>
            /// **只核版权真伪**，不碰磨损/翻新/缺陷/装机/行情。
            /// 专供"只要正版、但别的一概不管"的买家（上层区游戏收藏者）：
            /// 放开这一档后，盗版盘放上柜台就会被原版 `OnItemPlaced → ClientExposeFeature` 当场拆穿，
            /// 并且 `PlayerStore.CanSellThisItem` 见到 `CanClientExposeAnyFeatureDeep` 为真会直接拒卖 ——
            /// 等于用原版识破链路实现"只收正版"，不需要任何硬编码黑名单或谓词拦截。
            /// </summary>
            LicenseCheck = 4
        }

        /// <summary>
        /// 这一档认不认这个电玩 category。
        ///
        /// 表怎么来的：
        ///   · `CATEGORY_GAME_DEFECT`（盘面缺陷）—— 最表面的毛病，Basic 起就看得见。
        ///   · `CATEGORY_DISC_WEAR`（成色磨损）—— 要上手摸过才分得出二手细痕和明显磨损，Sharp 起。
        ///   · `CATEGORY_HW_CONDITION`（翻新件）—— 原台词就是「螺丝口和焊盘我都要看一眼」，Sharp 起。
        ///   · `ARC_CONSOLE_BUILD`（整机配置）—— 装机的人掰着指头数得清，Sharp 起。
        ///   · `CATEGORY_GAME_LICENSE`（正版/盗版）—— 贴假标要对着发行标和盘序核，
        ///     原作里只有通查那一档会做，所以只有 Trained。
        ///   · `CATEGORY_ARC_RELEASE`（本周发行/行情）—— 要盯着渠道消息，Trained。
        ///
        /// 非电玩 category 一律返回 false，交回原作那一档去判（见 Wrap）。
        /// </summary>
        internal static bool CanSee(Eye eye, ItemFeature feature)
        {
            if (feature == null) return false;
            return CanSeeCategory(eye, feature.category);
        }

        /// <summary>
        /// 只看 category 的版本。档位表本身就是纯字符串判定，把它单独暴露出来
        /// 是为了让回归测试能脱机直打这张表，不必造宿主 <see cref="ItemFeature"/>。
        /// <see cref="CanSee"/> 只是它的取 category 外壳。
        /// </summary>
        internal static bool CanSeeCategory(Eye eye, string category)
        {
            if (string.IsNullOrEmpty(category)) return false;
            if (!ArcFeatureDisplay.IsArcadeCategory(category)) return false;

            switch (eye)
            {
                case Eye.Blunt:
                    // 一样看不出 —— 和原作 Tourist/UL 那两档对电玩品类完全不查是一致的
                    return false;

                case Eye.Basic:
                    return string.Equals(category, ArcDiscs.CategoryDefect, StringComparison.Ordinal);

                case Eye.Sharp:
                    return string.Equals(category, ArcDiscs.CategoryDefect, StringComparison.Ordinal)
                        || string.Equals(category, ArcDiscs.CategoryWear, StringComparison.Ordinal)
                        || string.Equals(category, ArcHardware.CategoryCondition, StringComparison.Ordinal)
                        || string.Equals(category, ArcConsole.CategoryConsoleBuild, StringComparison.Ordinal);

                case Eye.Trained:
                    // 通查：电玩这六类全在能力清单里
                    return true;

                case Eye.LicenseCheck:
                    // 只认版权真伪这一项：能拆穿盗版，但看不出磨损/翻新/缺陷
                    return string.Equals(category, ArcDiscs.CategoryLicense, StringComparison.Ordinal);
            }
            return false;
        }

        /// <summary>
        /// 把「原作的识破能力」和「电玩这一档」并成一条，挂回 `canClientExposeFeature`。
        ///
        /// 为什么并而不是替：原作那一档管的是水/香烟/注射器/化学品这些**原版货**，
        /// 我们替掉就等于把这几位客人对原版货的眼力抹了。并起来两边都留。
        ///
        /// 顺序也和原作一致 —— 先问原版那一档，再看电玩这一档；
        /// 真正「值不值得识破」（真假一致、真实不比标称差、已经曝光过）仍由
        /// `StoreClient.CanClientExposeThisFeature` 在外面判，这里只回答「有没有这个本事」。
        /// </summary>
        internal static Func<ItemFeature, StoreClient, bool> Wrap(Func<ItemFeature, StoreClient, bool> vanilla, Eye eye)
        {
            return delegate (ItemFeature feature, StoreClient client)
            {
                try
                {
                    if (vanilla != null && vanilla(feature, client)) return true;
                    return CanSee(eye, feature);
                }
                catch (Exception e)
                {
                    ArcLog.Error("ArcNpcTraits.Wrap failed", e);
                    return false;
                }
            };
        }

        // ================================================================ 禁收：原作 clientBlackIdList

        /// <summary>
        /// 盗版盘 id 全表（`gd_p_` + 每款 key）。禁收用它，测试也用它核对
        /// **名单里一个正版 id 都不许有** —— 误伤正版是这类黑名单最要命的错法。
        /// </summary>
        internal static string[] PirateIds()
        {
            ArcDiscs.Title[] titles = ArcDiscs.Titles;
            if (titles == null || titles.Length == 0) return new string[0];
            string[] ids = new string[titles.Length];
            for (int i = 0; i < titles.Length; i++) ids[i] = ArcDiscs.PrefixPirate + titles[i].Key;
            return ids;
        }

        /// <summary>
        /// 翻新件 id 全表（`Id + _refurb`）。同样给禁收与测试共用，
        /// 测试要确认**全新件的 id 没被混进来**。
        /// </summary>
        internal static string[] RefurbIds()
        {
            ArcHardware.Part[] parts = ArcHardware.Parts;
            if (parts == null || parts.Length == 0) return new string[0];
            string[] ids = new string[parts.Length];
            for (int i = 0; i < parts.Length; i++) ids[i] = parts[i].Id + ArcHardware.RefurbSuffix;
            return ids;
        }


        /// <summary>
        /// 拒收盗版盘。灌进 `clientBlackIdList`——原作 `IsClientRefusingItem` 的第一道逐件否决，
        /// 在 `IsClientBuyingThisItem` 里先于标签/谓词执行，绕不过去。
        ///
        /// 名单从 `ArcDiscs.Titles` 现算（`gd_p_` + 每款 key），不写死：以后加作品自动跟上。
        /// </summary>
        internal static void RefusePirateDiscs(StoreClient client)
        {
            if (client == null) return;
            try
            {
                if (client.clientBlackIdList == null) return;
                string[] ids = PirateIds();
                for (int i = 0; i < ids.Length; i++)
                {
                    if (!client.clientBlackIdList.Contains(ids[i])) client.clientBlackIdList.Add(ids[i]);
                }
                ArcLog.Info("client " + client.identifier + " refuses pirate discs (" + ids.Length + ")");
            }
            catch (Exception e) { ArcLog.Error("RefusePirateDiscs failed", e); }
        }

        /// <summary>
        /// 拒收翻新件。同样走 `clientBlackIdList`，名单从 `ArcHardware.Parts` 现算（`Id + _refurb`）。
        /// </summary>
        internal static void RefuseRefurbished(StoreClient client)
        {
            if (client == null) return;
            try
            {
                if (client.clientBlackIdList == null) return;
                string[] ids = RefurbIds();
                for (int i = 0; i < ids.Length; i++)
                {
                    if (!client.clientBlackIdList.Contains(ids[i])) client.clientBlackIdList.Add(ids[i]);
                }
                ArcLog.Info("client " + client.identifier + " refuses refurbished parts (" + ids.Length + ")");
            }
            catch (Exception e) { ArcLog.Error("RefuseRefurbished failed", e); }
        }
    }
}
