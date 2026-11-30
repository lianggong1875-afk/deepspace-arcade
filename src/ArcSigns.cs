using System;
using System.Collections.Generic;
using HarmonyLib;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 电玩与硬件霓虹灯牌（100% 对齐原版 ToolDirectory sign_* + ShowcaseHelper 展示柜吸引卖家机制）：
    ///   · arc_sign_game     — 电玩霓虹灯牌（150₵）：摆进展示柜以 75% 概率吸引电玩卖家（二手盘商/区域代理/黑市盘贩）上门卖货；
    ///   · arc_sign_hardware — 硬件霓虹灯牌（180₵）：摆进展示柜以 75% 概率吸引硬件卖家（拆机硬件卖家）上门卖货；
    ///   · 双售卖渠道：
    ///     1. 订阅原版 ModHook.OnPlaceInventorInventoryItemLate（杰克逊博士摆完原版霓虹灯牌后自动补卖未拥有的两块）；
    ///     2. 银狼定期供货同步顺带未拥有的灯牌上柜台出售。
    ///   · 挂 IMPORTANT_TAG + ShowcaseHelper.InitShowcaseSpecialItem，绝不被误算作展柜普通商品估值。
    /// </summary>
    internal static class ArcSigns
    {
        internal const string IdSignGame = "arc_sign_game";
        internal const string IdSignHardware = "arc_sign_hardware";
        internal const int SignAttractChance = 75;

        private static bool _inventorHooked;

        internal static void Register()
        {
            try
            {
                ArcRegistry.RegisterModule(RegisterEntries);
                if (!_inventorHooked)
                {
                    ModHook.OnPlaceInventorInventoryItemLate += OnPlaceInventorItems;
                    _inventorHooked = true;
                }
                ArcLog.Info("neon signs registered: " + IdSignGame + ", " + IdSignHardware);
            }
            catch (Exception e) { ArcLog.Error("ArcSigns.Register failed", e); }
        }

        internal static void Unregister()
        {
            if (_inventorHooked)
            {
                ModHook.OnPlaceInventorInventoryItemLate -= OnPlaceInventorItems;
                _inventorHooked = false;
            }
        }

        internal static void RegisterEntries(ItemDirectory dir)
        {
            ArcRegistry.Add(dir, IdSignGame, CreateGameSign);
            ArcRegistry.Add(dir, IdSignHardware, CreateHardwareSign);
        }

        private static GameItem CreateGameSign()
        {
            GameItem item = ArcAssets.NewItem(IdSignGame);
            ArcAssets.SetRectShape(item, 2, 2);
            item.name = "电玩霓虹灯牌";
            item.shortDescription = "摆进展示柜可吸引带着二手游戏光盘与代理尾货的卖家上门。";
            item.flavorText = "复古青红双色霓虹管焊在暗色钢架上，通电后半条街都能认出这里收游戏盘。";
            item.unitValue = 150L;
            item.EnableTag("IMPORTANT_TAG");
            ShowcaseHelper.InitShowcaseSpecialItem(item, ArcShowcase.TypeGame);
            return item;
        }

        private static GameItem CreateHardwareSign()
        {
            GameItem item = ArcAssets.NewItem(IdSignHardware);
            ArcAssets.SetRectShape(item, 2, 2);
            item.name = "硬件霓虹灯牌";
            item.shortDescription = "摆进展示柜可吸引带着拆机显卡、内存条与终端硬件的卖家上门。";
            item.flavorText = "琥珀橙与电光青勾勒出双风扇显卡轮廓，下层区的装机贩子老远就会拐进店来。";
            item.unitValue = 180L;
            item.EnableTag("IMPORTANT_TAG");
            ShowcaseHelper.InitShowcaseSpecialItem(item, ArcShowcase.TypeHardware);
            return item;
        }

        /// <summary>
        /// 原版杰克逊博士/发明家摆货钩子（StoreClientList.cs:1128）：
        /// 紧跟原版 sign_water / sign_food / sign_material 之后，把玩家尚未拥有的电玩/硬件霓虹灯牌摆上台出售。
        /// </summary>
        private static void OnPlaceInventorItems(List<GameItem> allOwnedItems)
        {
            try
            {
                PlayerStore store = ArcHost.Store;
                if (store == null) return;

                bool ownsGameSign = false;
                bool ownsHwSign = false;
                if (allOwnedItems != null)
                {
                    for (int i = 0; i < allOwnedItems.Count; i++)
                    {
                        GameItem it = allOwnedItems[i];
                        if (it == null) continue;
                        if (it.identifier == IdSignGame) ownsGameSign = true;
                        else if (it.identifier == IdSignHardware) ownsHwSign = true;
                    }
                }

                // 严格走原版 DirectoryMaster.Item(id, false)：自动补齐 identifier / identifierName / uniqueId / isOwned=false / PermitHelper。
                // 绝不直接裸调工厂（ArcRegistry.Build），否则 identifier 为 null，挂到 Proper Signboards 后回档必报「缺少来源模组」。
                if (!ownsGameSign && DirectoryMaster.Has<GameItem>(IdSignGame))
                {
                    GameItem g = DirectoryMaster.Item(IdSignGame, false);
                    if (g != null) store.TryAddDirectSellingItemToTable(g, false);
                }
                if (!ownsHwSign && DirectoryMaster.Has<GameItem>(IdSignHardware))
                {
                    GameItem h = DirectoryMaster.Item(IdSignHardware, false);
                    if (h != null) store.TryAddDirectSellingItemToTable(h, false);
                }
            }
            catch (Exception e) { ArcLog.Error("ArcSigns.OnPlaceInventorItems failed", e); }
        }

        /// <summary>根据当天日期与黑市/上层声望，稳定挑出电玩霓虹灯牌吸引的卖家。</summary>
        internal static string PickGameSellerForToday()
        {
            int day = ArcHost.Day(1);
            switch (day % 5)
            {
                case 0: return ArcClients.IdDistributor;    // 区域正版代理
                case 2: return ArcClients.IdBlackmarket;    // 黑市盘贩
                default: return ArcClients.IdDiscSeller;    // 二手拾荒盘商（最常见）
            }
        }
    }

    /// <summary>
    /// 展示柜霓虹灯牌预测与派客接缝（对齐原版 ShowcaseHelper.GetDisplayCasePrediction）：
    /// 与《深空当铺：可能是群友》显式定序（Priority.High + HarmonyBefore("mod.freya_cornell")）。
    /// </summary>
    [HarmonyPriority(Priority.High)]
    [HarmonyBefore("mod.freya_cornell")]
    [HarmonyPatch(typeof(ShowcaseHelper), "GetDisplayCasePrediction", new Type[0])]
    internal static class ArcSignShowcasePredictionPatch
    {
        private static void Postfix(ref List<(string, int, string)> __result)
        {
            try
            {
                if (__result == null) __result = new List<(string, int, string)>();

                // 使用原版 GetShowCaseContainItemCount（而非 IsShowcaseContainItemById）：
                // Proper Signboards 通过 Prefix 接管 GetShowCaseContainItemCount 将展示柜与挂顶灯牌合并统计，
                // 这样灯牌挂到顶上后仍能正常触发 75% 吸引电玩/硬件卖家，且未装该模组时与原版完全等价。
                if (ShowcaseHelper.GetShowCaseContainItemCount(ArcSigns.IdSignGame) > 0)
                {
                    string sellerId = ArcSigns.PickGameSellerForToday();
                    if (!__result.Exists(x => x.Item3 == ArcSigns.IdSignGame))
                        __result.Add((sellerId, ArcSigns.SignAttractChance, ArcSigns.IdSignGame));
                }

                if (ShowcaseHelper.GetShowCaseContainItemCount(ArcSigns.IdSignHardware) > 0)
                {
                    if (!__result.Exists(x => x.Item3 == ArcSigns.IdSignHardware))
                        __result.Add((ArcClients.IdHwSeller, ArcSigns.SignAttractChance, ArcSigns.IdSignHardware));
                }
            }
            catch (Exception e) { ArcLog.Error("ArcSignShowcasePredictionPatch failed", e); }
        }
    }
}
