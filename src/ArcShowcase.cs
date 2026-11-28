using System;
using System.Collections.Generic;
using HarmonyLib;

namespace DeepSpaceArcade
{
    internal enum ArcadeKind { None = 0, Game = 1, Hardware = 2 }

    /// <summary>
    /// 展柜专类与客流接入：
    ///   · 盒装游戏成品（ARC_GAME_GOODS → 「游戏」）：下层玩家买家；展柜有真实正版时 25% 派上层游戏收藏者；
    ///   · 显卡/内存（ARC_HARDWARE_GOODS → 「硬件」）：装配技师买家；
    ///   · 空白盘、芯片、耗材、整机终端均留在原版类型；
    ///   · 只在展柜存在目标货时接管分组与估值剔除，不改 TypeHelper 全局表，不碰普通散客池。
    /// </summary>
    internal static class ArcShowcase
    {
        internal const string TypeGame = "ARC_GAME_GOODS";
        internal const string TypeHardware = "ARC_HARDWARE_GOODS";
        internal const string TagGameGoods = TypeGame;
        internal const string TagHardwareGoods = TypeHardware;
        internal const string DisplayGame = "游戏";
        internal const string DisplayHardware = "硬件";
        internal const int UpperGameCollectorChance = 25;

        private static bool _hooked;
        private static Dictionary<string, ArcadeKind> _published;
        private static int _augDepth;

        // 当日展柜同签名派单记忆（不落盘，换档即清）
        private static string _lastRouteKey;
        private static bool _lastRouteUpper;

        internal static void Register()
        {
            if (_hooked) return;
            ModHook.OnGameLoadedNormal += ResetRouteMemory;
            ModHook.OnNewGameStarted += OnNewGameStarted;
            _hooked = true;
        }

        internal static void Unregister()
        {
            if (_hooked)
            {
                ModHook.OnGameLoadedNormal -= ResetRouteMemory;
                ModHook.OnNewGameStarted -= OnNewGameStarted;
                _hooked = false;
            }
            ResetRouteMemory();
        }

        private static void OnNewGameStarted(string _) => ResetRouteMemory();

        private static void ResetRouteMemory()
        {
            _lastRouteKey = null;
            _lastRouteUpper = false;
            _augDepth = 0;
        }

        internal static void EnterAug() => _augDepth++;
        internal static void ExitAug() { if (_augDepth > 0) _augDepth--; }
        internal static bool InAug => _augDepth > 0;

        internal static List<GameItem> ShowcaseItems()
        {
            EmporiumEntry entry = EmporiumEntry.Instance;
            return entry == null || entry.showcaseElement == null ? null : entry.showcaseElement.childItems;
        }

        internal static Dictionary<string, ArcadeKind> PublishedIndex()
        {
            if (_published != null) return _published;
            Dictionary<string, ArcadeKind> index = new Dictionary<string, ArcadeKind>(StringComparer.Ordinal);
            foreach (ArcDiscs.Title t in ArcDiscs.Titles)
            {
                index[t.GenuineId] = ArcadeKind.Game;
                index[t.PirateId] = ArcadeKind.Game;
            }
            foreach (ArcHardware.Part p in ArcHardware.Parts)
            {
                if (p.Kind != "gpu" && p.Kind != "ram") continue;
                index[p.Id] = ArcadeKind.Hardware;
                index[p.Id + ArcHardware.RefurbSuffix] = ArcadeKind.Hardware;
            }
            _published = index;
            return index;
        }

        internal static ArcadeKind KindOf(GameItem item)
        {
            if (item == null || string.IsNullOrEmpty(item.identifier)) return ArcadeKind.None;
            ArcadeKind kind;
            return PublishedIndex().TryGetValue(item.identifier, out kind) ? kind : ArcadeKind.None;
        }

        internal static string DisplayNameOf(string typeConst)
        {
            if (typeConst == TypeGame) return DisplayGame;
            if (typeConst == TypeHardware) return DisplayHardware;
            return null;
        }

        /// <summary>
        /// Postfix 合并专类：保留原版（含 Proper Signboards 等 Transpiler 改写）算出的结果，
        /// 仅在展柜存在本模组商品时，将原版候选（剔除已归专类的本模组货值）与本模组专类合并按价值降序去重截断。
        /// </summary>
        internal static void MergeTypesPostfix(ref List<string> result)
        {
            if (!PlayerStore.HasInstance) return;
            List<GameItem> items = ShowcaseItems();
            if (items == null || items.Count == 0) return;

            int gameVal = 0, hwVal = 0;
            bool hasGame = false, hasHw = false;
            for (int i = 0; i < items.Count; i++)
            {
                GameItem item = items[i];
                if (item == null) continue;
                ArcadeKind kind = KindOf(item);
                if (kind == ArcadeKind.None) continue;
                int v = (int)item.GetNegociatedValue();
                if (kind == ArcadeKind.Game) { hasGame = true; gameVal += v; }
                else { hasHw = true; hwVal += v; }
            }
            if (!hasGame && !hasHw) return;

            PlayerStore store = ArcHost.Store;
            if (store == null) return;

            // 基于原版/他模组 Postfix 前的候选列表计算剔除本模组专类后的净货值，保留他模组（如 Proper Signboards）扩展出的类型
            List<KeyValuePair<string, int>> merged = new List<KeyValuePair<string, int>>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            if (result != null)
            {
                for (int i = 0; i < result.Count; i++)
                {
                    string t = result[i];
                    if (string.IsNullOrEmpty(t) || t == TypeGame || t == TypeHardware || !seen.Add(t)) continue;
                    int val;
                    if (!TryTrimTypeTotalValue(t, out val))
                    {
                        // 未被本模组占用的类型（含他模组招牌引入的类型），用原版 GetTypeTotalValue 取值保底
                        val = ShowcaseHelper.GetTypeTotalValue(t);
                        if (val <= 0) val = 1;
                    }
                    if (val > 0) merged.Add(new KeyValuePair<string, int>(t, val));
                }
            }

            if (hasGame && gameVal > 0 && seen.Add(TypeGame))
                merged.Add(new KeyValuePair<string, int>(TypeGame, gameVal));
            if (hasHw && hwVal > 0 && seen.Add(TypeHardware))
                merged.Add(new KeyValuePair<string, int>(TypeHardware, hwVal));

            merged.Sort((a, b) => b.Value.CompareTo(a.Value));
            int slots = store.GetShowcaseTypeVisitorCount();
            List<string> next = new List<string>(Math.Min(slots, merged.Count));
            for (int i = 0; i < merged.Count && next.Count < slots; i++)
                next.Add(merged[i].Key);
            result = next;
        }

        /// <summary>纯计算入口（供离线单测/诊断调用）：有本模组展柜货时合并原版与专类按价值降序取前 N 个；否则返回 null。</summary>
        internal static List<string> ComposeTypes(List<GameItem> items)
        {
            if (items == null || items.Count == 0 || !PlayerStore.HasInstance) return null;

            int gameVal = 0, hwVal = 0;
            bool hasGame = false, hasHw = false;
            List<GameItem> others = new List<GameItem>();

            for (int i = 0; i < items.Count; i++)
            {
                GameItem item = items[i];
                if (item == null) continue;
                ArcadeKind kind = KindOf(item);
                if (kind == ArcadeKind.None) { others.Add(item); continue; }

                int v = (int)item.GetNegociatedValue();
                if (kind == ArcadeKind.Game) { hasGame = true; gameVal += v; }
                else { hasHw = true; hwVal += v; }
            }
            if (!hasGame && !hasHw) return null;

            PlayerStore store = ArcHost.Store;
            if (store == null) return null;
            List<KeyValuePair<string, int>> merged = new List<KeyValuePair<string, int>>();
            List<KeyValuePair<string, int>> vanilla = store.GetTypesByValue(others, TypeHelper.MAJOR_TYPES_LIST);
            if (vanilla != null) merged.AddRange(vanilla);
            if (hasGame && gameVal > 0) merged.Add(new KeyValuePair<string, int>(TypeGame, gameVal));
            if (hasHw && hwVal > 0) merged.Add(new KeyValuePair<string, int>(TypeHardware, hwVal));

            merged.Sort((a, b) => b.Value.CompareTo(a.Value));
            int slots = store.GetShowcaseTypeVisitorCount();
            List<string> result = new List<string>();
            for (int i = 0; i < merged.Count && result.Count < slots; i++)
            {
                if (merged[i].Value <= 0) continue;
                result.Add(merged[i].Key);
            }
            return result;
        }

        /// <summary>决定游戏专类来客 id：存在真实正版盘时按 25% 派上层收藏者（同日同展柜签名只抽一次）。</summary>
        internal static string ResolveGameClientId()
        {
            List<GameItem> items = ShowcaseItems();
            bool hasGenuine = false;
            int count = 0;
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    if (KindOf(items[i]) != ArcadeKind.Game) continue;
                    count++;
                    if (ArcDiscs.IsRealGenuine(items[i])) hasGenuine = true;
                }
            }

            bool upper = false;
            if (hasGenuine)
            {
                int day = StoreStation.Instance == null ? 0 : StoreStation.GetDayCounter();
                string key = day + ":" + count + ":" + (hasGenuine ? 1 : 0);
                if (key == _lastRouteKey) upper = _lastRouteUpper;
                else
                {
                    upper = RNG.GetRandomIntExculsive(0, 100) < UpperGameCollectorChance;
                    _lastRouteKey = key;
                    _lastRouteUpper = upper;
                }
            }

            string id = upper ? ArcClients.IdUpperGameCollector : ArcClients.IdGamer;
            return ArcClients.IsRegistered(id) ? id : null;
        }

        /// <summary>计算专类展柜总货值，或普通类型估价时剔除已归专类的本模组商品，避免虚抬原版 MATERIAL/LUXURY 档位。</summary>
        internal static bool TryTrimTypeTotalValue(string type, out int total)
        {
            total = 0;
            List<GameItem> items = ShowcaseItems();
            if (items == null || items.Count == 0) return false;

            if (type == TypeGame || type == TypeHardware)
            {
                ArcadeKind targetKind = type == TypeGame ? ArcadeKind.Game : ArcadeKind.Hardware;
                int arcSum = 0;
                for (int i = 0; i < items.Count; i++)
                {
                    GameItem item = items[i];
                    if (item != null && KindOf(item) == targetKind)
                        arcSum += (int)item.GetCurrentValue(false, true, true, false, 0L);
                }
                total = arcSum;
                return true;
            }

            bool trimmed = false;
            int sum = 0;
            for (int i = 0; i < items.Count; i++)
            {
                GameItem item = items[i];
                if (item == null) continue;
                bool counts = item.GetGameItemType().Contains(type)
                    || (type == "MATERIAL" && item.IsGameItemType("ENERGY_CELL"));
                if (!counts) continue;

                if (KindOf(item) != ArcadeKind.None) { trimmed = true; continue; }
                sum += (int)item.GetCurrentValue(false, true, true, false, 0L);
            }
            if (!trimmed) return false;
            total = sum;
            return true;
        }

        /// <summary>收窄展柜派出的专类来客实例收货谓词（不污染普通散客池）。</summary>
        internal static void NarrowShowcaseClients(List<StoreClient> clients)
        {
            if (clients == null) return;
            for (int i = 0; i < clients.Count; i++)
            {
                StoreClient c = clients[i];
                if (c == null) continue;
                if (c.attractedType != TypeGame && c.attractedType != TypeHardware) continue;

                Func<GameItem, bool> pred = null;
                if (c.attractedType == TypeGame && c.identifier == ArcClients.IdUpperGameCollector) pred = AcceptUpperGoods;
                else if (c.attractedType == TypeGame && c.identifier == ArcClients.IdGamer) pred = AnyBoxedGameDisc;
                else if (c.attractedType == TypeHardware && c.identifier == ArcClients.IdHardwareNerd) pred = AnyHardwarePart;
                if (pred == null) continue;

                if (c.clientBuyingTagList == null) c.clientBuyingTagList = new List<string>();
                c.clientBuyingTagList.Clear();
                if (c.clientBuyingIdList == null) c.clientBuyingIdList = new List<string>();
                c.clientBuyingIdList.Clear();
                c.willAcceptItem = pred;
            }
        }

        internal static bool AnyBoxedGameDisc(GameItem item) => KindOf(item) == ArcadeKind.Game;
        internal static bool AnyHardwarePart(GameItem item) => KindOf(item) == ArcadeKind.Hardware;
        internal static bool AcceptUpperGoods(GameItem item) =>
            item != null && KindOf(item) == ArcadeKind.Game && ArcDiscs.IsRealGenuine(item);
    }

    // ================================================================ Harmony 补丁（纯 Prefix/Postfix）
    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(ShowcaseHelper), "CreateDisplayCaseAugBuyer", new Type[0])]
    internal static class ArcShowcaseAugScopePatch
    {
        private static void Prefix() => ArcShowcase.EnterAug();
        private static void Finalizer() => ArcShowcase.ExitAug();
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(ShowcaseHelper), "GetDisplayCaseType", new Type[0])]
    internal static class ArcShowcaseGetTypesPatch
    {
        // P0-1：降级为 Postfix 追加，不写 Prefix return false，确保 Proper Signboards 等 Transpiler 改写正常生效
        private static void Postfix(ref List<string> __result)
        {
            if (ArcShowcase.InAug) return;
            try
            {
                ArcShowcase.MergeTypesPostfix(ref __result);
            }
            catch (Exception e) { ArcLog.Error("showcase GetDisplayCaseType postfix failed", e); }
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(ShowcaseHelper), "CreateClientByStockType", new Type[] { typeof(string) })]
    internal static class ArcShowcaseCreateClientPatch
    {
        private static bool Prefix(string type, ref string __result)
        {
            if (ArcShowcase.InAug) return true;
            try
            {
                if (type == ArcShowcase.TypeHardware)
                {
                    if (!ArcClients.IsRegistered(ArcClients.IdHardwareNerd)) return true;
                    __result = ArcClients.IdHardwareNerd;
                    return false;
                }
                if (type == ArcShowcase.TypeGame)
                {
                    string id = ArcShowcase.ResolveGameClientId();
                    if (string.IsNullOrEmpty(id)) return true;
                    __result = id;
                    return false;
                }
                return true;
            }
            catch (Exception e) { ArcLog.Error("showcase CreateClientByStockType failed", e); return true; }
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(ShowcaseHelper), "GetTypeTotalValue", new Type[] { typeof(string) })]
    internal static class ArcShowcaseTotalValuePatch
    {
        private static bool Prefix(string type, ref int __result)
        {
            if (ArcShowcase.InAug) return true;
            try
            {
                int trimmed;
                if (!ArcShowcase.TryTrimTypeTotalValue(type, out trimmed)) return true;
                __result = trimmed;
                return false;
            }
            catch (Exception e) { ArcLog.Error("showcase GetTypeTotalValue failed", e); return true; }
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(ShowcaseHelper), "HandleDisplayCase", new Type[0])]
    internal static class ArcShowcaseHandlePatch
    {
        private static void Postfix(List<StoreClient> __result)
        {
            try { ArcShowcase.NarrowShowcaseClients(__result); }
            catch (Exception e) { ArcLog.Error("showcase HandleDisplayCase postfix failed", e); }
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(TypeHelper), "GetTypeDisplayName", new Type[] { typeof(string) })]
    internal static class ArcShowcaseTypeNamePatch
    {
        private static bool Prefix(string typeConst, ref string __result)
        {
            string label = ArcShowcase.DisplayNameOf(typeConst);
            if (label == null) return true;
            __result = label;
            return false;
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(CommonTooltipHelper), "CreateItemTypeTooltip",
        new Type[] { typeof(RichTextBuilder), typeof(GameItem) })]
    internal static class ArcShowcaseItemTooltipPatch
    {
        private static void Postfix(RichTextBuilder builder, GameItem item)
        {
            if (builder == null || item == null) return;
            try
            {
                ArcadeKind kind = ArcShowcase.KindOf(item);
                if (kind == ArcadeKind.Game) builder.Add("\n [" + ArcShowcase.DisplayGame + "]");
                else if (kind == ArcadeKind.Hardware) builder.Add("\n [" + ArcShowcase.DisplayHardware + "]");
            }
            catch (Exception e) { ArcLog.Error("showcase tooltip patch failed", e); }
        }
    }
}
