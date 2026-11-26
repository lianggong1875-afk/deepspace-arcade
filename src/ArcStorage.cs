using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 光盘收纳盒 —— 大容量容器，专门装光盘。
    ///
    /// 用原版容器框架（DirectoryUtils.CreateInventoryWindow + ContainerHelper）：
    ///   · 6x6 格子，够放 9 张横放盘或 18 张竖放盘
    ///   · 只接受带光盘标签的物品，避免变成万能背包
    ///
    /// 附带一层"伪装"逻辑（伪装盒）：盒内的违禁品在安检时按概率被跳过，
    /// 概率由物品上的标记决定，见 ArcDisguise。
    /// </summary>
    internal static class ArcStorage
    {
        internal const string IdCase = "arc_disc_case";
        internal const string SpriteCase = "arc_disc_case";
        internal const string TagCase = "ARC_DISC_CASE_TAG";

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
                ArcLog.Info("storage registered: disc case");
            }
            catch (Exception e) { ArcLog.Error("ArcStorage.Register failed", e); }
        }

        private static void OnDirectoryInit(ModItemDirectory dir)
        {
            _liveDir = dir;
            try { RegisterEntries(dir); }
            catch (Exception e) { ArcLog.Error("ArcStorage.OnDirectoryInit failed", e); }
        }

        internal static void RegisterIntoLive()
        {
            ModItemDirectory dir = _liveDir;
            if (dir == null)
            {
                try { dir = UnityEngine.Object.FindObjectOfType<ModItemDirectory>(); }
                catch { }
            }
            if (dir == null) { ArcLog.Info("ArcStorage: ModItemDirectory 尚未就绪"); return; }
            _liveDir = dir;
            RegisterEntries(dir);
            ArcLog.Info("ArcStorage: entries registered into live directory");
        }

        internal static void RegisterEntries(ItemDirectory dir)
        {
            // dir 允许为 null：工厂本身会记在 ArcRegistry 里，
            // 这样即使引擎目录表坏了，物品也能照常造出来（见 ArcItemFactoryPatch）。
            ArcRegistry.Add(dir, IdCase, CreateCase);
        }

        // ================================================================ 收纳盒
        private static GameItem CreateCase()
        {
            // 6×6，不是 12×12：原版手提箱/工具箱那一族容器都是 CreateInventoryWindow(6, 6)，
            // 本文件顶部注释写的"够放 9 张横放盘或 18 张竖放盘"也是按 36 格算出来的；
            // 12×12 是 144 格（能放 36 张盘），与"装光盘的盒子"这个定位、
            // 以及只收 ≤4 格小件私货（ArcDisguise.MaxSmuggleArea）都接不上。
            var tuple = DirectoryUtils.CreateInventoryWindow(6, 6);
            PixelWindow window = tuple.Item1;
            GameInventory inv = tuple.Item2;

            GameItem item = ItemDirectory.CreateEmptyItem()
                .SetContentWindow(window);
            ArcAssets.SetSpriteShape(item, SpriteCase);

            item.name = ArcTexts.N("arc_disc_case") ?? "光盘收纳盒";
            item.shortDescription = ArcTexts.D("arc_disc_case");
            item.flavorText = ArcTexts.F("arc_disc_case");
            item.unitValue = 320L;
            item.EnableTag(TagCase);
            item.EnableTag(ArcDisguise.TagDisguiseBox);
            // 「储藏」= 原版工具箱（ToolboxHelper）的归类，收纳盒与它同族：
            // 挂上之后 ContainerHelper.IsNestingAllowed 才会允许把可收纳包裹塞进来。
            ArcTypes.Set(item, ArcTypes.Storage);

            try
            {
                // 只收「光盘」和「能塞进盒子里的小件私货」。
                // 这里刻意不用 ContainerHelper.AllowOnlyTaggedItemsOr：
                //   那个只会判标签，而"这枚违禁芯片算不算小件"要看真实占格与品类，
                //   而且玩家不该为了藏一件东西先去别的界面给它打标签。
                // 自定义判定的好处是**塞进去的那一刻自动识别**（见 ArcDisguise.CanSmuggle）。
                inv.mayInventoryAddItemFunc = (GameItem it, GameInventory _) =>
                {
                    try
                    {
                        if (it == null) return false;
                        if (!GeneralHelper.IsItemOwned(it)) return false;
                        if (ArcDiscs.IsDisc(it)) return true;
                        return ArcDisguise.CanSmuggle(it);
                    }
                    catch { return false; }
                };
            }
            catch (Exception e) { ArcLog.Error("case container filter failed", e); }

            try { ContainerHelper.InitContainerItemTagOnly(inv, item); }
            catch (Exception e) { ArcLog.Error("case container init failed", e); }

            try { ArcDisguise.AttachToBox(item); }
            catch (Exception e) { ArcLog.Error("disguise attach failed", e); }

            return item;
        }

        internal static bool IsCase(GameItem item)
        {
            try { return item != null && item.IsTag(TagCase); } catch { return false; }
        }
    }

    /// <summary>
    /// 伪装盒 —— 用小件违禁品躲安检。
    ///
    /// 原版本来就有"容器内物品在检查时被收进 concealed 列表"的机制
    /// （ContrabandHelper.CollectConcealed / IsConcealedFromInspection），
    /// 但那是必然隐藏（要求 LOCKED_TAG / 保险箱那一类容器）。这里做成**按概率**：
    ///   · 盒子上挂一个基础免检率（默认 55%）
    ///   · 检查发生时 patch ContrabandHelper.InspectItem，命中概率就把这件物品判为"没查出"
    ///   · 盒里同时压着 2 张以上**正常游戏光盘**时，伪装更像正经行李，免检率再往上加
    ///
    /// 什么才算"能藏的小件"（不靠手打标签，靠真实占格与品类判断）：
    ///   · 是违禁品（CONTRABAND_ITEM_TAG）
    ///   · 网格占格面积 ≤ 4（芯片、药剂、小件违禁电子物这一类）
    ///   · 不是容器 / 机器 / 武器（枪械一律算巨型，塞不进收纳盒）
    /// 判定通过时顺手把 TagSmuggleable 打上去，之后任何按标签走的路径（包括读档后）都认。
    /// </summary>
    internal static class ArcDisguise
    {
        internal const string TagDisguiseBox = "ARC_DISGUISE_BOX_TAG";
        internal const string TagSmuggleable = "ARC_SMUGGLEABLE_TAG";
        /// <summary>默认躲过安检的概率（百分比）。</summary>
        internal const int DefaultAvoidChance = 55;
        /// <summary>盒里至少压着这么多张正常光盘时的额外免检加成（百分比）。</summary>
        internal const int CoverDiscBonus = 18;
        internal const int CoverDiscBonusPartial = 8;
        internal const int CoverDiscCount = 2;
        /// <summary>能塞进收纳盒的最大占格面积。</summary>
        internal const int MaxSmuggleArea = 4;

        internal static void AttachToBox(GameItem box)
        {
            if (box == null) return;
            try { box.EnableTag(TagDisguiseBox); }
            catch (Exception e) { ArcLog.Warn("disguise tag failed: " + e.Message); }
        }

        /// <summary>这件物品的网格占格面积（按形状里真实填了几格算）。</summary>
        internal static int FootprintArea(GameItem item)
        {
            try
            {
                if (item == null) return 99;
                GridShape shape = item.shape;
                if (shape == null) shape = item.modifiedShape;
                if (shape == null) return 99;
                int area = 0;
                for (int y = 0; y < shape.height; y++)
                    for (int x = 0; x < shape.width; x++)
                        if (shape.GetLocal(x, y) > 0) area++;
                return area;
            }
            catch { return 99; }
        }

        /// <summary>
        /// 这件物品算不算"能藏进光盘收纳盒的小件私货"。
        /// 判定通过会顺手打上 TagSmuggleable（幂等），失败返回 false。
        /// </summary>
        internal static bool CanSmuggle(GameItem item)
        {
            try
            {
                if (item == null) return false;
                if (item.IsTag(TagSmuggleable)) return true;           // 已经认过
                if (!IsSmuggleableKind(item)) return false;
                item.EnableTag(TagSmuggleable);
                return true;
            }
            catch { return false; }
        }

        /// <summary>只判"够不够小、是不是那类东西"，不带副作用。</summary>
        internal static bool IsSmuggleableKind(GameItem item)
        {
            try
            {
                if (item == null) return false;
                if (!ContrabandHelper.IsContraband(item)) return false;
                if (item.IsTag("CONTAINER_TAG") || item.IsTag("BACKPACK_TAG")) return false;
                if (item.IsGameItemType("MACHINE")) return false;
                if (item.IsGameItemType("WEAPON")) return false;        // 枪械 / 近战 / 爆炸物一律算巨型
                return FootprintArea(item) <= MaxSmuggleArea;
            }
            catch { return false; }
        }

        /// <summary>这件物品是否正藏在一个伪装盒里。</summary>
        internal static bool IsHiddenInBox(GameItem item)
        {
            try
            {
                GameItem box = ContainingBox(item);
                return box != null;
            }
            catch { return false; }
        }

        /// <summary>取这件物品所在的那只伪装盒（不在盒里就返回 null）。</summary>
        internal static GameItem ContainingBox(GameItem item)
        {
            try
            {
                if (item == null) return null;
                GameInventory inv = item.parentInventory as GameInventory;
                if (inv == null) return null;
                GameItem owner = inv.GetParentItem();
                if (owner == null) return null;
                return owner.IsTag(TagDisguiseBox) ? owner : null;
            }
            catch { return null; }
        }

        /// <summary>盒里压着几张**正常游戏光盘**（正盗版都算正常光盘，只排除违禁品）。</summary>
        internal static int CoverDiscsIn(GameItem box)
        {
            try
            {
                if (box == null) return 0;
                int n = 0;
                List<GameItem> kids = GraphUtils.FindAllChildrenType<GameItem>(box);
                for (int i = 0; kids != null && i < kids.Count; i++)
                {
                    GameItem k = kids[i];
                    if (k == null) continue;
                    if (!ArcDiscs.IsDisc(k)) continue;
                    if (ContrabandHelper.IsContraband(k)) continue;
                    n++;
                }
                return n;
            }
            catch { return 0; }
        }

        /// <summary>当前这次检查的实际免检率（基础率 + 光盘掩护加成）。</summary>
        internal static int AvoidChanceOf(GameItem item)
        {
            try
            {
                GameItem box = ContainingBox(item);
                if (box == null) return 0;
                int chance = DefaultAvoidChance;
                int discs = CoverDiscsIn(box);
                if (discs >= CoverDiscCount) chance += CoverDiscBonus;
                else if (discs == 1) chance += CoverDiscBonusPartial;
                return chance;
            }
            catch { return 0; }
        }

        /// <summary>判定这次检查是否被躲过去。</summary>
        internal static bool AvoidsInspection(GameItem item)
        {
            try
            {
                if (!IsHiddenInBox(item)) return false;
                int chance = AvoidChanceOf(item);
                if (chance <= 0) return false;
                return RNG.Roll(chance);
            }
            catch { return false; }
        }
    }

    /// <summary>
    /// 新生成的违禁品自动识别"能不能藏"：
    /// 原版给物品挂 CONTRABAND_ITEM_TAG 的入口就是 InitContrabandItem（两个重载），
    /// 在这里补一次判定，玩家拿到手的那一刻标签就已经在了，不用等塞进盒子才现算。
    /// </summary>
    [HarmonyLib.HarmonyPatch(typeof(ContrabandHelper), "InitContrabandItem", new Type[] { typeof(GameItem) })]
    internal static class ArcSmuggleableTagPatch
    {
        private static void Postfix(GameItem item)
        {
            try { ArcDisguise.CanSmuggle(item); }
            catch (Exception e) { ArcLog.Error("smuggleable tag postfix failed", e); }
        }
    }

    [HarmonyLib.HarmonyPatch(typeof(ContrabandHelper), "InitContrabandItem", new Type[] { typeof(GameItem), typeof(int) })]
    internal static class ArcSmuggleableTagLevelPatch
    {
        private static void Postfix(GameItem item)
        {
            try { ArcDisguise.CanSmuggle(item); }
            catch (Exception e) { ArcLog.Error("smuggleable tag(level) postfix failed", e); }
        }
    }

    /// <summary>
    /// 检查环节的概率拦截。
    /// 原版 InspectItem 返回"是否查出问题"，我们在这里对藏在伪装盒里的物品做一次掷骰。
    ///
    /// 012：这里同时是盗版罚没那条线的**对象流入口** —— 原版 RecursiveInspect 每走到一个物件就会调
    /// 一次 <c>InspectItem</c>，所以"被走到"和"这一次伪装有没有放过它"在同一处就能一起拿到。
    /// 骰子还是只掷这一次：先算 <c>AvoidsInspection</c>，再把结果原样告诉窄证据桥，绝不重复掷。
    /// </summary>
    [HarmonyLib.HarmonyPatch(typeof(ContrabandHelper), "InspectItem")]
    internal static class ArcDisguiseInspectPatch
    {
        private static bool Prefix(GameItem gameItem)
        {
            try
            {
                if (gameItem == null) return true;
                bool avoided = ArcDisguise.AvoidsInspection(gameItem);
                try { ArcPiracyBridge.OnInspectItemVisited(gameItem, avoided); }
                catch (Exception e) { ArcLog.Error("piracy visit notify failed", e); }
                if (!avoided) return true;
                ArcLog.Info("disguise box hid an item from inspection");
                return false;   // 跳过原判定，视为没查出
            }
            catch (Exception e)
            {
                ArcLog.Error("disguise inspect prefix failed", e);
                return true;
            }
        }
    }
}
