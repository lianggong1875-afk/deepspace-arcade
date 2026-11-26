using System;
using System.Collections.Generic;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 库存扫描小工具 —— 把"店里现在有哪些东西"统一成一个入口。
    ///
    /// 为什么不用 PlayerStore.CheckInventoryWithTag：
    ///   那个只看玩家网格背包的**第一层**，柜台（front / back）、展示柜、隐藏格、
    ///   以及收纳盒里的东西全都不在其中。而热销词条同步、整机配置刷新、银狼补货判断
    ///   都需要"整个店的现存物品"。所以这里从几个已知根节点出发做图遍历
    ///   （GraphUtils.FindAllChildrenType 会连容器里的子物品一起走到底）。
    ///
    /// 去重很重要：同一个 GameItem 可能从多个根路径被走到（例如柜台上的收纳盒里的盘
    /// 同时属于 back 与 counter），重复处理会让热销词条被挂两遍。
    /// </summary>
    internal static class ArcScan
    {
        internal delegate bool Filter(GameItem item);

        /// <summary>遍历店里现存的每一件物品（含容器内部），自动去重。</summary>
        internal static void Each(Action<GameItem> visit)
        {
            if (visit == null) return;
            HashSet<GameItem> seen = new HashSet<GameItem>();
            List<GraphNodeStorage> roots = Roots();
            for (int i = 0; i < roots.Count; i++)
            {
                GraphNodeStorage root = roots[i];
                if (root == null) continue;
                List<GameItem> items = null;
                try { items = GraphUtils.FindAllChildrenType<GameItem>(root); }
                catch (Exception e) { ArcLog.Warn("arcade scan root failed: " + e.Message); }
                if (items == null) continue;
                for (int k = 0; k < items.Count; k++)
                {
                    GameItem it = items[k];
                    if (it == null || !seen.Add(it)) continue;
                    try { visit(it); }
                    catch (Exception e) { ArcLog.Error("arcade scan visit failed", e); }
                }
            }
        }

        /// <summary>按条件收集（同一件物品只会出现一次）。</summary>
        internal static List<GameItem> Collect(Filter filter)
        {
            List<GameItem> found = new List<GameItem>();
            Each(delegate (GameItem it)
            {
                if (filter != null && !filter(it)) return;
                found.Add(it);
            });
            return found;
        }

        /// <summary>满足条件的物品数量。</summary>
        internal static int Count(Filter filter)
        {
            int n = 0;
            Each(delegate (GameItem it)
            {
                if (filter != null && !filter(it)) return;
                n++;
            });
            return n;
        }

        private static List<GraphNodeStorage> Roots()
        {
            List<GraphNodeStorage> roots = new List<GraphNodeStorage>();
            try
            {
                PlayerStore ps = PlayerStore.Instance;
                // gridInv 是 private，公开入口是 GetStoreInventory()
                if (ps != null) Add(roots, ps.GetStoreInventory());
            }
            catch { }
            try
            {
                EmporiumEntry e = EmporiumEntry.Instance;
                if (e != null)
                {
                    Add(roots, e.frontInvinvElement);
                    Add(roots, e.backInvinvElement);
                    Add(roots, e.backInvinvElementCounter);
                    Add(roots, e.invElement);
                    Add(roots, e.showcaseElement);
                    Add(roots, e.hiddenElement);
                    Add(roots, e.hirelingInv);
                }
            }
            catch { }
            return roots;
        }

        private static void Add(List<GraphNodeStorage> roots, GraphNodeStorage node)
        {
            if (node != null && !roots.Contains(node)) roots.Add(node);
        }
    }
}
