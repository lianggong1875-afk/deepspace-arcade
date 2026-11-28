using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 物品贴图装配的 null-safe 接管（只对我们自己的 modId 生效）。
    ///
    /// 引擎原版（GameItem.SetSpriteAndShapeFromMod）第一行是：
    ///     ModLoader.Mods.Find(m =&gt; m.Manifest.ID.Equals(modId));
    /// 这行**不判空**。热重载之后 `ModLoader.Mods` 里会留下一条 Manifest 为 null 的占位记录
    /// （桥接的候选程序集登记），于是这一句直接 NRE：
    ///   · 我们的工厂里第一句就是它 → 整个工厂抛异常 → 宿主返回一个**空白占位物品**；
    ///   · 表现：柜台上所有电玩物品变成紫色问号、名字为空、价格 0 —— 看起来像"贴图丢了"，
    ///     其实是**装配贴图这一步炸了**，后面的 name / unitValue / 条件全都没执行。
    ///
    /// 所以这里用 Prefix 把这一步换成我们自己的实现（同样查 Sprites 字典、同样按 16px 网格
    /// 采样生成占格形状），只在 modId 是我们的、且查得到 sprite 时短路原方法；
    /// 其他模组 / 查不到 sprite 的情况一律放行原逻辑，行为与原来一致。
    /// </summary>
    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(GameItem), "SetSpriteAndShapeFromMod", new Type[] { typeof(string), typeof(string) })]
    internal static class ArcSpriteShapePatch
    {
        private static PropertyInfo _spriteChanged;
        private static bool _loggedUnreadableTexture;

        private static bool Prefix(GameItem __instance, string modId, string spriteKey, ref GameItem __result)
        {
            try
            {
                if (__instance == null) return true;
                if (modId != ArcCore.ModId) return true;
                if (string.IsNullOrEmpty(spriteKey)) return true;

                LoadedMod mine = ArcAssets.Own();
                if (mine == null) return true;

                Sprite sp = null;
                if (mine.Sprites == null || !mine.Sprites.TryGetValue(spriteKey, out sp) || sp == null)
                    sp = ArcAssets.EnsureItemSprite(spriteKey);     // 磁盘兜底（热重载后新图）
                if (sp == null)
                {
                    // 不放行回原版（热重载后原版 m.Manifest.ID.Equals 可能 NRE），直接记录并保持安全返回
                    ArcLog.Warn("sprite-shape: missing sprite '" + spriteKey + "', skip vanilla fallback");
                    __result = __instance;
                    return false;
                }

                Apply(__instance, modId, spriteKey, sp);
                __result = __instance;
                return false;
            }
            catch (Exception e)
            {
                ArcLog.Error("sprite-shape prefix failed (" + spriteKey + ")", e);
                return true;
            }
        }

        // ------------------------------------------------------------------ 采样参数
        /// <summary>每个 16×16 格子里，避开最外圈的留白边距（局部 [inset .. grid-inset-1]）。</summary>
        private const int SampleInset = 2;
        /// <summary>格子内 alpha 达标的像素数达到这个值，就判定这一格是实心。</summary>
        private const int SampleMinPixels = 8;
        /// <summary>算作"实质图标像素"的 alpha 阈值。</summary>
        private const float SampleAlpha = 0.1f;

        /// <summary>
        /// 复刻引擎的装配逻辑：记下 atlas/key、标记走模组贴图、按 alpha 采样生成占格形状。
        ///
        /// **与引擎原版的唯一、也是关键的差别**：原版（以及本文件的第一版）判断一个
        /// grid×grid 格子是否实心时，只取**正中心那 1 个像素**：
        ///     x = rect.xMin + col*grid + grid/2
        ///     y = rect.yMin + (h-1-row)*grid + grid/2
        /// 只要这个像素 alpha == 0，整格就算空。
        ///
        /// 这对"中间镂空"的图案是致命的：盒装光盘（32×32，2×2）画的是盘盒轮廓 + 中心圆孔 +
        /// 四角装饰镂空，正中心那一个像素很容易正好落在透明孔洞里 —— 于是 2×2 的贴图算出来的
        /// cells 变成 [1,0,0,0]，柜台/背包里只有左上角 1×1 小格有碰撞框，其余三格悬空穿模。
        /// 风扇中心孔、机箱镂空散热格栅都会踩同一个坑。
        ///
        /// 现在改成**区域采样**：统计该格子里（去掉最外圈 SampleInset 像素的留白边距，
        /// 避开相邻格子的抗锯齿脏边）alpha > SampleAlpha 的像素数，只要有
        /// SampleMinPixels 个像素是实质图标像素，就判定这一格为 1。哪怕正中心是个圆孔，
        /// 只要格子内还有实心的环形/框体像素，整格依然稳稳判定为实心。
        ///
        /// 双保险的另外两重：
        ///   · 贴图不可读 / 采样抛异常 → 该格直接按实心处理（退化成完整矩形，绝不会少格）；
        ///   · 整张贴图一个实心格都没采出来 → 整块按实心补齐（宁可满格，不可悬空）。
        /// 物品构造处（如 ArcDiscs.CreateDisc）还会再显式声明一次标准矩形占格。
        /// </summary>
        internal static void Apply(GameItem item, string modId, string spriteKey, Sprite sp)
        {
            item.spriteAtlasPath = modId;
            item.spritePath = spriteKey;
            item.useSpriteFromMod = true;
            MarkSpriteChanged(item);

            Rect rect = sp.rect;
            int grid = UISettings.current != null && UISettings.current.gridSize > 0
                ? UISettings.current.gridSize
                : 16;

            int w = (int)rect.width / grid;
            int h = (int)rect.height / grid;
            if (w <= 0 || h <= 0)
            {
                ArcLog.Warn("sprite-shape: sprite smaller than one grid cell: " + spriteKey);
                return;
            }

            byte[] cells = new byte[w * h];
            bool sampled = false;
            try
            {
                Texture2D tex = sp.texture;
                SampleCells((int)rect.xMin, (int)rect.yMin, grid, w, h, cells,
                            (bx, by, span) => tex == null ? null : tex.GetPixels(bx, by, span, span));
                sampled = true;
            }
            catch (Exception e)
            {
                ArcLog.Warn("sprite-shape: region sampling failed for '" + spriteKey + "' (" + e.Message + ")");
            }

            if (!sampled || CountSolid(cells) == 0)
            {
                // 兜底：整块实心矩形占格（宁可多占一格，也绝不允许出现悬空/穿模的缺格）
                ArcLog.Warn("sprite-shape: '" + spriteKey + "' fell back to a solid " + w + "x" + h + " rectangle");
                FillAll(cells);
            }

            item.SetShape(new GridShapeBuilder().SetData(cells, w));
        }

        /// <summary>
        /// 逐格采样：<paramref name="readBlock"/>(x, y, span) 给出那一块的像素颜色，
        /// 返回 null 表示这块读不出来（按实心处理，绝不因为读不到就少格）。
        ///
        /// 抽成委托不是为了好看，是为了能**脱机测**：真机传 `Texture2D.GetPixels`，
        /// 测试传构造出来的假块，这样连坐标换算（row 0 必须是图像最上面一行）都能被断言守住。
        /// 采样算法本身出过一次事故（单点采样踩进盘盒中心孔，整排悬空穿模），必须有用例看着。
        /// </summary>
        internal static void SampleCells(int xMin, int yMin, int grid, int w, int h, byte[] cells,
                                         Func<int, int, int, Color[]> readBlock)
        {
            int inset = SampleInset;
            if (grid - inset * 2 < 1) inset = 0;          // 极小的 gridSize 也不至于采不到像素
            int span = grid - inset * 2;                   // 16 - 4 = 12
            if (span < 1) span = grid;

            for (int row = 0; row < h; row++)
            {
                for (int col = 0; col < w; col++)
                {
                    int bx = xMin + col * grid + inset;
                    int by = yMin + (h - 1 - row) * grid + inset;   // 贴图 y 轴向上，row 0 是顶行
                    if (CountHits(readBlock, bx, by, span) >= SampleMinPixels) cells[row * w + col] = 1;
                }
            }
        }

        /// <summary>一块里有多少像素算「实质图标像素」；读不出来就当满格（宁可实心，不可悬空）。</summary>
        internal static int CountHits(Func<int, int, int, Color[]> readBlock, int bx, int by, int span)
        {
            if (readBlock == null) return SampleMinPixels;
            Color[] block;
            try { block = readBlock(bx, by, span); }
            catch (Exception e)
            {
                if (!_loggedUnreadableTexture)
                {
                    _loggedUnreadableTexture = true;
                    ArcLog.Warn("sprite-shape: texture unreadable, fallback to solid cell (" + e.Message + ")");
                }
                return SampleMinPixels;
            }
            if (block == null) return SampleMinPixels;

            int hits = 0;
            for (int i = 0; i < block.Length; i++)
            {
                if (block[i].a > SampleAlpha)
                {
                    hits++;
                    if (hits >= SampleMinPixels) break;
                }
            }
            return hits;
        }

        private static int CountSolid(byte[] cells)
        {
            int n = 0;
            for (int i = 0; i < cells.Length; i++) if (cells[i] != 0) n++;
            return n;
        }

        private static void FillAll(byte[] cells)
        {
            for (int i = 0; i < cells.Length; i++) cells[i] = 1;
        }

        /// <summary>spriteChanged 是 protected 的脏标记，反射置一次，让已存在的 UI 元素也刷新。</summary>
        private static void MarkSpriteChanged(GameItem item)
        {
            if (item == null) return;
            try
            {
                if (_spriteChanged == null)
                {
                    _spriteChanged = typeof(GameItem).GetProperty("spriteChanged",
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                }
                if (_spriteChanged != null && _spriteChanged.CanWrite)
                    _spriteChanged.SetValue(item, true, null);
            }
            catch (Exception e) { ArcLog.Warn("MarkSpriteChanged failed: " + e.Message); }
        }
    }

    /// <summary>
    /// P2-1：物品图标自愈上移至 GameItemElement.ResolveSpriteByName Prefix（只认本模组 atlas，不进 SpriteDict 热点）。
    /// 解决两类问题：1) 读档丢 useSpriteFromMod 导致原版走 LoadFromAtlas 返回白底问号；
    /// 2) 热重载后 ModLoader.Mods 含 Manifest==null 占位条导致原版 Mods.Find NRE，或磁盘新图未进 Sprites 字典。
    /// </summary>
    [HarmonyPriority(Priority.High)]
    [HarmonyBefore("mod.freya_cornell")]
    [HarmonyPatch(typeof(GameItemElement), "ResolveSpriteByName", new Type[] { typeof(string) })]
    internal static class ArcResolveSpritePatch
    {
        private static bool Prefix(GameItemElement __instance, string name, ref Sprite __result)
        {
            try
            {
                if (__instance == null || string.IsNullOrEmpty(name)) return true;
                if (__instance.spriteAtlasPath != ArcCore.ModId) return true;

                // 读档丢失 useSpriteFromMod 标记时顺手自愈，防止原版走 RenderHandler.LoadFromAtlas
                if (!__instance.useSpriteFromMod)
                    __instance.useSpriteFromMod = true;

                LoadedMod mine = ArcAssets.Own();
                Sprite sp = null;
                if (mine != null && mine.Sprites != null)
                    mine.Sprites.TryGetValue(name, out sp);
                if (sp == null)
                    sp = ArcAssets.EnsureItemSprite(name);
                if (sp != null)
                {
                    __result = sp;
                    return false;
                }
                return true;
            }
            catch (Exception e)
            {
                ArcLog.Error("ResolveSpriteByName prefix failed (" + name + ")", e);
                return true;
            }
        }
    }
}
