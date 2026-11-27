using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 顾客立绘：把模组自带的八张半身像注册进游戏的 <see cref="SpriteDict"/>，供散客/买家使用。
    ///
    /// 规格**完全照「深空当铺：可能是群友」的 DspPortrait**（`FreyaPortrait.cs`），那份又是照
    /// HD 美化包 `cute_portraits_hd`（208 张）实测出来的：
    ///   · 图 1470×1070
    ///   · ppu = 图片高度 / 1.54   ← 按整图高度算，所以世界高度恒等于 1.54
    ///   · pivot = (0.5, 0.657)    ← 锚点在图片高度 65.7% 处（美化包均值）
    ///   · 世界尺寸 ≈ 2.11 × 1.54
    /// 这套对齐规范是所有角色共享的：跟着它走，我们的顾客才会和原版 / 美化包的 NPC 一样高、站同一条线。
    ///
    /// **复用规则**（与原版一致）：一个立绘可以被多个不同顾客使用，不要求一一对应。
    ///
    /// 幂等必须以 `SpriteDict` 里**实际有没有**为准，不能只看自己的集合 ——
    /// 游戏在「结束一天 / 载入存档」时会重建 SpriteDict，我们塞进去的 key 会消失；
    /// 只信自己的集合就会认为"已注册"，从此不再补，表现就是立绘突然变回原版路人。
    /// </summary>
    internal static class ArcNpcPortraits
    {
        /// <summary>世界高度 —— 与美化包 / 群友模组的 1.54 一致。</summary>
        internal const float TargetCharacterHeight = 1.54f;

        /// <summary>锚点落在图片高度的 65.7% 处。</summary>
        private const float PivotHeightRatio = 0.657f;

        /// <summary>锚点水平位置 —— 美化包均值 0.498，取 0.5。</summary>
        private const float PivotWidthRatio = 0.5f;

        /// <summary>买家用的四张（下层区游戏宅青年 / 游客科幻 Cosplay 少女 / 上层区怀旧光盘收藏家 / 下层区地下电竞少年）。</summary>
        internal static readonly string[] BuyerKeys =
        {
            "dnpc_buyer_01", "dnpc_buyer_02", "dnpc_buyer_03", "dnpc_buyer_04"
        };

        /// <summary>卖家用的四张（上层区区域正版代理 / 黑市地下盗版盘贩子 / 下层区二手拾荒盘商 / 星际客跨区水货代购）。</summary>
        internal static readonly string[] SellerKeys =
        {
            "dnpc_seller_01", "dnpc_seller_02", "dnpc_seller_03", "dnpc_seller_04"
        };

        /// <summary>把八张全注册一遍（幂等；SpriteDict 重建后再调一次即可）。</summary>
        internal static void Register()
        {
            int ok = 0;
            for (int i = 0; i < BuyerKeys.Length; i++) if (RegisterSprite(BuyerKeys[i])) ok++;
            for (int i = 0; i < SellerKeys.Length; i++) if (RegisterSprite(SellerKeys[i])) ok++;
            if (ok > 0) ArcLog.Info("npc portraits registered: " + ok + "/" + (BuyerKeys.Length + SellerKeys.Length));
        }

        /// <summary>把 Textures/&lt;key&gt;.png 变成 SpriteDict[&lt;key&gt;]。返回是否可用。</summary>
        internal static bool RegisterSprite(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            if (Has(key)) return true;
            try
            {
                LoadedMod mod = ArcAssets.Own();
                if (mod == null)
                {
                    ArcLog.Warn("npc portrait: own LoadedMod not found, skip " + key);
                    return false;
                }
                // 8 张散客立绘本身是硬边像素画：冷启动 ModLoader 读 Textures/*.png 会烤进 10~11 级 Mipmap，
                // 再配 Bilinear 缩放到柜台尺寸时会被 GPU 采样低级 mip 糊成毛玻璃。
                // 统一走银狼同款的「无 Mipmap + Point + Clamp」重建（公开版纯内存取 mip 0，零权限）。
                Texture2D tex = ArcAssets.EnsureCrispPortraitTexture(key);
                if (tex == null)
                {
                    ArcLog.Warn("npc portrait: texture '" + key + "' not loaded (expect Textures/" + key + ".png)");
                    return false;
                }

                if (tex.filterMode != FilterMode.Point || tex.wrapMode != TextureWrapMode.Clamp)
                {
                    tex.filterMode = FilterMode.Point;
                    tex.wrapMode = TextureWrapMode.Clamp;
                    tex.Apply(false, false);
                }

                float ppu = tex.height / TargetCharacterHeight;
                Vector2 pivot = new Vector2(PivotWidthRatio, PivotHeightRatio);

                Sprite sprite = Sprite.Create(
                    tex,
                    new Rect(0f, 0f, tex.width, tex.height),
                    pivot,
                    ppu);

                if (sprite == null)
                {
                    ArcLog.Warn("npc portrait: Sprite.Create returned null for " + key);
                    return false;
                }
                sprite.name = key;

                if (SpriteDict.Instance == null || SpriteDict.Instance.spriteDictionary == null)
                {
                    ArcLog.Warn("npc portrait: SpriteDict not ready, skip " + key);
                    return false;
                }
                SpriteDict.Instance.spriteDictionary[key] = sprite;

                ArcLog.Info("npc portrait registered: " + key + " (" + tex.width + "x" + tex.height
                            + ", mip=" + tex.mipmapCount + ", filter=" + tex.filterMode
                            + ", ppu=" + ppu.ToString("0.#") + ", pivot=(" + pivot.x.ToString("0.###") + ","
                            + pivot.y.ToString("0.###") + "), world=(" + sprite.bounds.size.x.ToString("0.###")
                            + "x" + sprite.bounds.size.y.ToString("0.###") + "))");
                return true;
            }
            catch (Exception e)
            {
                ArcLog.Warn("npc portrait registration failed (" + key + "): " + e.Message);
                return false;
            }
        }

        /// <summary>某个 key 是否已经在 SpriteDict 里可用。</summary>
        internal static bool Has(string key)
        {
            return !string.IsNullOrEmpty(key)
                && SpriteDict.Instance != null
                && SpriteDict.Instance.spriteDictionary != null
                && SpriteDict.Instance.spriteDictionary.TryGetValue(key, out Sprite sp)
                && sp != null;
        }

        /// <summary>从一组 key 里随机挑一张**确实可用**的；一张都没有返回 null（调用方回退原版）。</summary>
        internal static string PickAny(string[] keys)
        {
            if (keys == null || keys.Length == 0) return null;
            List<string> usable = null;
            for (int i = 0; i < keys.Length; i++)
            {
                if (!Has(keys[i])) continue;
                if (usable == null) usable = new List<string>(keys.Length);
                usable.Add(keys[i]);
            }
            if (usable == null || usable.Count == 0) return null;
            int idx = UnityEngine.Random.Range(0, usable.Count);
            if (idx < 0 || idx >= usable.Count) idx = 0;
            return usable[idx];
        }

        /// <summary>给"来买东西的顾客"挑一张；没有可用的返回 null。</summary>
        internal static string PickClient() { return PickAny(BuyerKeys); }

        /// <summary>给"来卖东西的顾客"挑一张；没有可用的返回 null。</summary>
        internal static string PickSeller() { return PickAny(SellerKeys); }
    }
}
