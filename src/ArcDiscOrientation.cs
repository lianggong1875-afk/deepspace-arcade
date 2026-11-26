using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 光盘竖放切换 —— 借用原版右键菜单自带的「切换」按钮。
    ///
    /// 原版菜单里已经有一个 Toggle 项，由三个委托控制：
    ///   mayToggleSlotItemFunc  决定显不显示
    ///   canToggleSlotItemFunc  决定能不能点
    ///   onToggleSlotItemFunc   点了做什么
    /// （食堂、电流转换器、装备都在用同一套，所以我们不需要碰任何 UI 代码。）
    ///
    /// 我们的用法：横放 2x2（盘面朝上）↔ 竖放 1x2（立起来像碟盒）。
    /// 换形状必须先把物品从背包取出来，否则新形状会和占位冲突。
    /// </summary>
    internal static class ArcDiscOrientation
    {
        private const string TagUpright = "ARC_DISC_UPRIGHT";

        /// <summary>给一件光盘挂上切换能力。</summary>
        internal static void Attach(GameItem item)
        {
            if (item == null) return;
            try
            {
                item.mayToggleSlotItemFunc = (GameItem s, GameInventory inv, SlotMarker slot) => true;
                item.canToggleSlotItemFunc = (GameItem s, GameInventory inv, SlotMarker slot) => s != null;
                item.onToggleSlotItemFunc = (GameItem s, GameInventory inv, SlotMarker slot) => SafeToggle(s, inv);
            }
            catch (Exception e) { ArcLog.Error("Attach orientation toggle failed", e); }
        }

        internal static bool IsUpright(GameItem item)
        {
            try { return item != null && item.IsTag(TagUpright); } catch { return false; }
        }

        private static void SafeToggle(GameItem item, GameInventory inv)
        {
            try { Toggle(item, inv); }
            catch (Exception e) { ArcLog.Error("Toggle orientation failed", e); }
        }

        /// <summary>
        /// 切换朝向。取出 → 换图换形状 → 放回；放不回就整体回滚。
        ///
        /// 关键：原版 GameInventory.TryAcceptAll(item) **永远返回 this**（它把
        /// GraphUtils.TryAcceptAll 的"没放进去的数量"直接丢掉了），所以拿它判成功
        /// 等于永远判成功 —— 竖放 1x2 换 2x2 时盒里没空位，盘已经被 Expel 出来、
        /// 新形状又放不下，代码却以为放回去了：这张盘就脱离了库存图，之后按正常
        /// 库存存档时不会被当作子物品写入。
        ///
        /// 这里改成直接调 GraphUtils.TryAcceptAll 拿"未放入数量"，并在回滚失败时
        /// 兜底把物品塞回店里任何一格，绝不允许它 parentInventory 为空地漂着。
        /// </summary>
        internal static bool Toggle(GameItem item, GameInventory inv)
        {
            if (item == null || inv == null) return false;
            if (SpriteFor(item, false) == null) return false;

            bool wantUpright = !IsUpright(item);

            // 1) 先取出来（新形状可能放不进原来的位置）
            bool expelled = false;
            try { expelled = inv.Expel(item); }
            catch (Exception e) { ArcLog.Error("Expel before toggle failed", e); }
            if (!expelled)
            {
                ArcLog.Warn("toggle aborted: inventory refused to release the item");
                return false;
            }

            // 2) 换贴图与形状
            Apply(item, wantUpright);

            // 3) 试着放回去 —— 必须看真正的"未放入数量"
            int left = -1;
            try { left = GraphUtils.TryAcceptAll(inv, item); }
            catch (Exception e) { ArcLog.Error("TryAcceptAll after toggle failed", e); }

            if (left != 0 || item.parentInventory == null)
            {
                // 4) 放不回：还原朝向再放一次，保证物品不会凭空消失
                ArcLog.Warn("toggle reverted: no room for the other orientation (left=" + left + ")");
                Apply(item, !wantUpright);
                try
                {
                    int back = GraphUtils.TryAcceptAll(inv, item);
                    if (back != 0 || item.parentInventory == null)
                    {
                        // 原来的位置也被别的东西占了：先放进店里任意一格，
                        // 绝不能留下一个脱离库存图的孤儿物品
                        ArcLog.Warn("toggle rollback could not restore the original slot, routing to the store");
                        GraphUtils.EmporiumTryAdd(item);
                    }
                }
                catch (Exception e) { ArcLog.Error("rollback accept failed", e); }
                return false;
            }

            ArcLog.Info("disc orientation -> " + (wantUpright ? "upright 1x2" : "flat 2x2")
                        + " (" + item.identifier + ")");
            return true;
        }

        /// <summary>
        /// 按朝向与物品 id 选贴图。
        ///   游戏盘：平放看盘面（gd_face_*），竖放看盒脊（gd_box_up_*）—— 盒脊才分得出是哪款。
        ///   空白盘：没有盒，竖放就沿用裸盘样式（gd_up_blank）。
        /// </summary>
        private static string SpriteFor(GameItem item, bool upright)
        {
            string id = null;
            try { id = item.identifier; } catch { }
            if (string.IsNullOrEmpty(id)) return null;
            if (id == ArcDiscs.IdBlank)
                return upright ? "gd_up_blank" : "gd_blank";
            string key = TitleKeyOf(item);
            if (string.IsNullOrEmpty(key)) return null;
            return upright ? "gd_box_up_" + key : "gd_box_" + key;
        }

        /// <summary>按朝向套用贴图 + 形状 + 标签。</summary>
        private static void Apply(GameItem item, bool upright)
        {
            string sprite = SpriteFor(item, upright);
            if (string.IsNullOrEmpty(sprite)) return;
            try { ArcAssets.SetSpriteShape(item, sprite); }
            catch (Exception e) { ArcLog.Error("SetSpriteShape failed: " + sprite, e); }

            try
            {
                if (upright)
                {
                    item.EnableTag(TagUpright);
                    // 竖放 1x2：显式声明占格，避免贴图未命中时形状非法
                    item.SetShape(new GridShapeBuilder().SetDataFill(1, 2, 1));
                }
                else
                {
                    item.DisableTag(TagUpright);
                    item.SetShape(new GridShapeBuilder().SetDataFill(2, 2, 1));
                }
            }
            catch (Exception e) { ArcLog.Error("SetShape for orientation failed", e); }
        }

        /// <summary>从物品 id 反推游戏 key（正版/盗版都能识别）。</summary>
        internal static string TitleKeyOf(GameItem item)
        {
            try
            {
                string id = item.identifier;
                if (string.IsNullOrEmpty(id)) return null;
                if (id.StartsWith(ArcDiscs.PrefixGenuine)) return id.Substring(ArcDiscs.PrefixGenuine.Length);
                if (id.StartsWith(ArcDiscs.PrefixPirate)) return id.Substring(ArcDiscs.PrefixPirate.Length);
            }
            catch { }
            return null;
        }
    }
}
