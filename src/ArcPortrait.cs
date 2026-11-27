using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 把「银狼」的四张高清立绘注册进游戏的 SpriteDict，供 StoreClient 使用。
    ///
    /// 为什么不能像道具那样直接 SetSpriteAndShapeFromMod：
    ///   ModLoader 只把 <c>Textures/Items/*.png</c> 强制成 Point 过滤（像素硬边），
    ///   还会把 <c>Textures/</c> 根目录的图解成 <b>mipChain: true</b>（带 Mipmap）并按默认 Bilinear 采样
    ///   —— 那正是"银狼立绘糊成毛玻璃"的真机根因。
    ///   所以四张 sw_*.png 放在 Textures 根目录，这里自己从磁盘**无 Mipmap** 重新解码、
    ///   设 Point + Clamp，再 Sprite.Create 并控制 PPU 与锚点。
    ///
    /// 对齐规范沿用同族美化包（少女当铺高清立绘）的实测均值，**不要按角色改**：
    ///   图高映射到世界高度 1.54，锚点落在图高的 65.7%，水平 0.5。
    ///   这样银狼和别的 NPC 一样大、一样高、站同一条柜台线；
    ///   头顶的护目镜/蝴蝶结不会顶出窗口，腰部正好对齐柜台下沿。
    ///
    /// 四张图各自按「自己的高度」算 PPU，所以差分图之间的世界尺寸一致，
    /// 切表情时人物不会突然跳高或缩水。
    /// </summary>
    internal static class ArcPortrait
    {
        /// <summary>世界身高（与美化包 2.11 x 1.54 一致）。</summary>
        internal const float TargetCharacterHeight = 1.54f;

        /// <summary>锚点落在图高的 65.7% 处（美化包 208 张的 pivotY 均值）。</summary>
        private const float PivotHeightRatio = 0.657f;

        /// <summary>锚点水平 0.5（美化包 pivotX 均值 0.498）。</summary>
        private const float PivotWidthRatio = 0.5f;

        /// <summary>四态立绘：贴图文件名 == sprite key。</summary>
        internal static readonly string[] Keys =
        {
            ArcSilverWolfLines.SpriteNeutral,
            ArcSilverWolfLines.SpriteHappy,
            ArcSilverWolfLines.SpriteSad,
            ArcSilverWolfLines.SpriteAfraid,
        };

        private static readonly HashSet<string> _registered = new HashSet<string>();
        private static readonly Dictionary<string, Sprite> _spriteCache = new Dictionary<string, Sprite>(StringComparer.Ordinal);

        /// <summary>热重载准备阶段：清标记并销毁缓存 Sprite，便于按最新贴图重建。</summary>
        internal static void Invalidate()
        {
            _registered.Clear();
            foreach (KeyValuePair<string, Sprite> kv in _spriteCache)
            {
                if (kv.Value != null) UnityEngine.Object.Destroy(kv.Value);
            }
            _spriteCache.Clear();
        }

        /// <summary>注册银狼 4 张 + 散客 8 张全部立绘（幂等，O(1) 缓存自愈）。</summary>
        internal static void Register()
        {
            int swOk = 0;
            for (int i = 0; i < Keys.Length; i++)
                if (RegisterSprite(Keys[i], Keys[i])) swOk++;
            ArcLog.Info("silver wolf portraits: " + swOk + "/" + Keys.Length + " ready");
            ArcNpcPortraits.Register();
        }

        /// <summary>
        /// 把 Textures/&lt;textureKey&gt;.png 变成 SpriteDict[&lt;spriteKey&gt;]。
        ///
        /// 幂等判断以 **SpriteDict 里实际有没有** 为准，不看自己的集合：
        /// 游戏在「结束一天 / 载入存档」时会重建 SpriteDict，运行时塞进去的 key 会消失；
        /// 只信自己的集合就会以为"已注册"，从此不再补 —— 表现就是立绘变回路人脸。
        /// </summary>
        internal static bool RegisterSprite(string textureKey, string spriteKey)
        {
            if (string.IsNullOrEmpty(textureKey) || string.IsNullOrEmpty(spriteKey)) return false;
            if (Has(spriteKey) && SpriteIsCrisp(spriteKey))
            {
                _registered.Add(spriteKey);
                return true;
            }
            try
            {
                SpriteDict dict = SpriteDict.Instance;
                if (dict == null || dict.spriteDictionary == null)
                {
                    ArcLog.Warn("portrait: SpriteDict not ready, skip " + spriteKey);
                    return false;
                }

                // O(1) 零分配自愈：SpriteDict 跨天/读档重建时直接复用已创建的锐利 Sprite
                Sprite cached;
                if (_spriteCache.TryGetValue(spriteKey, out cached) && cached != null && ArcAssets.IsCrisp(cached.texture))
                {
                    dict.spriteDictionary[spriteKey] = cached;
                    _registered.Add(spriteKey);
                    return true;
                }

                LoadedMod mod = ModLoader.Mods.Find(
                    m => m.Manifest != null && m.Manifest.ID == ArcCore.ModId);
                if (mod == null)
                {
                    ArcLog.Warn("portrait: own LoadedMod not found, skip " + spriteKey);
                    return false;
                }

                Texture2D tex = ArcAssets.EnsureCrispPortraitTexture(textureKey);
                if (tex == null)
                {
                    ArcLog.Warn("portrait: texture '" + textureKey + "' not loaded (expect Textures/" + textureKey + ".png)");
                    return false;
                }

                try
                {
                    tex.filterMode = FilterMode.Point;
                    tex.wrapMode = TextureWrapMode.Clamp;
                    tex.Apply(false, false);
                }
                catch (Exception e) { ArcLog.Warn("portrait tex settings failed: " + e.Message); }

                if (tex.mipmapCount > 1)
                    ArcLog.Error("portrait " + spriteKey + " still has " + tex.mipmapCount
                                 + " mip levels — it WILL look blurry");

                float ppu = tex.height / TargetCharacterHeight;
                Vector2 pivot = new Vector2(PivotWidthRatio, PivotHeightRatio);

                Sprite sprite = Sprite.Create(
                    tex,
                    new Rect(0f, 0f, tex.width, tex.height),
                    pivot,
                    ppu);
                if (sprite == null)
                {
                    ArcLog.Warn("portrait: Sprite.Create returned null for " + spriteKey);
                    return false;
                }
                sprite.name = spriteKey;

                Sprite oldCached;
                if (_spriteCache.TryGetValue(spriteKey, out oldCached) && oldCached != null && !ReferenceEquals(oldCached, sprite))
                    UnityEngine.Object.Destroy(oldCached);
                _spriteCache[spriteKey] = sprite;

                dict.spriteDictionary[spriteKey] = sprite;
                _registered.Add(spriteKey);

                ArcLog.Info(string.Format(
                    "portrait registered: {0} ({1}x{2}, mip={3}, filter={4}, wrap={5}, ppu={6:0.##}, pivot=({7:0.###},{8:0.###}), world=({9:0.###}x{10:0.###}))",
                    spriteKey, tex.width, tex.height, tex.mipmapCount, tex.filterMode, tex.wrapMode,
                    ppu, pivot.x, pivot.y,
                    sprite.bounds.size.x, sprite.bounds.size.y));
                return true;
            }
            catch (Exception e)
            {
                ArcLog.Error("portrait registration failed: " + spriteKey, e);
                return false;
            }
        }

        /// <summary>
        /// SpriteDict 里那张立绘是不是"锐利像素画"。
        /// 旧版本（或冷启动前）注册进去的可能还挂在 mipmap 贴图上，
        /// 检测到就当作"没注册"，让 RegisterSprite 重新用干净贴图建一次 Sprite。
        /// </summary>
        internal static bool SpriteIsCrisp(string spriteKey)
        {
            SpriteDict dict = SpriteDict.Instance;
            if (dict == null || dict.spriteDictionary == null || string.IsNullOrEmpty(spriteKey)) return false;
            Sprite s;
            if (!dict.spriteDictionary.TryGetValue(spriteKey, out s) || s == null) return false;
            return ArcAssets.IsCrisp(s.texture);
        }

        /// <summary>某个 sprite key 是否已经在 SpriteDict 里。</summary>
        internal static bool Has(string spriteKey)
        {
            SpriteDict dict = SpriteDict.Instance;
            if (dict == null || dict.spriteDictionary == null || string.IsNullOrEmpty(spriteKey)) return false;
            Sprite s;
            return dict.spriteDictionary.TryGetValue(spriteKey, out s) && s != null;
        }

        /// <summary>取图；不在就现场补注册一次再取（SpriteDict 被重建后的自愈路径）。</summary>
        internal static Sprite Get(string spriteKey)
        {
            try
            {
                SpriteDict dict = SpriteDict.Instance;
                if (dict == null || dict.spriteDictionary == null) return null;
                Sprite s;
                if (dict.spriteDictionary.TryGetValue(spriteKey, out s) && s != null) return s;
                RegisterSprite(spriteKey, spriteKey);
                if (dict.spriteDictionary.TryGetValue(spriteKey, out s)) return s;
            }
            catch (Exception e) { ArcLog.Warn("portrait get failed: " + e.Message); }
            return null;
        }

        /// <summary>是不是本模组的立绘 key（覆盖银狼 4 张 sw_* 与散客 8 张 dnpc_*）。</summary>
        internal static bool IsOurKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            if (key.StartsWith("sw_", StringComparison.Ordinal))
            {
                for (int i = 0; i < Keys.Length; i++)
                    if (Keys[i] == key) return true;
                return false;
            }
            if (key.StartsWith("dnpc_", StringComparison.Ordinal))
                return ArcNpcPortraits.IsNpcKey(key);
            return false;
        }
    }

    [HarmonyPriority(Priority.High)]
    [HarmonyBefore("mod.freya_cornell")]
    [HarmonyAfter("Lune.ProbablyExtendFramework")]
    [HarmonyPatch(typeof(SpriteDict), "GetSprite", new Type[] { typeof(string) })]
    internal static class ArcSpriteDictGetSpritePatch
    {
        private static bool Prefix(string key, ref Sprite __result)
        {
            try
            {
                if (!ArcPortrait.IsOurKey(key)) return true;

                SpriteDict dict = SpriteDict.Instance;
                if (dict == null || dict.spriteDictionary == null) return true;

                Sprite s;
                if (dict.spriteDictionary.TryGetValue(key, out s) && s != null) return true;   // 正常路径

                ArcPortrait.RegisterSprite(key, key);
                if (dict.spriteDictionary.TryGetValue(key, out s) && s != null)
                {
                    __result = s;
                    ArcLog.Info("portrait self-heal on GetSprite: " + key);
                    return false;
                }
                return true;
            }
            catch (Exception e)
            {
                ArcLog.Error("SpriteDict.GetSprite prefix failed", e);
                return true;
            }
        }

        /// <summary>
        /// 兜底：Harmony 里 `Prefix return false` 只跳过原版方法体，**Postfix 照样执行**。
        /// 工坊的 Probably Extend Framework（`Lune.ProbablyExtendFramework`，裸 id）在同一个方法上
        /// 有 Postfix，来源仲裁为 Original 时会把 `__result` 覆写成原版图，抹掉我们自愈的立绘。
        /// 这里用 Priority.Low 的 Postfix 做最终确认：key 是我们的，就一定要返回我们那张图。
        /// </summary>
        [HarmonyPriority(Priority.Low)]
        private static void Postfix(string key, ref Sprite __result)
        {
            try
            {
                if (!ArcPortrait.IsOurKey(key)) return;
                SpriteDict dict = SpriteDict.Instance;
                if (dict == null || dict.spriteDictionary == null) return;

                Sprite ours;
                if (!dict.spriteDictionary.TryGetValue(key, out ours) || ours == null)
                {
                    ArcPortrait.RegisterSprite(key, key);
                    if (!dict.spriteDictionary.TryGetValue(key, out ours) || ours == null) return;
                }
                if (!ReferenceEquals(__result, ours))
                {
                    __result = ours;
                    ArcLog.Info("portrait re-asserted after external override: " + key);
                }
            }
            catch (Exception e) { ArcLog.Error("SpriteDict.GetSprite postfix failed", e); }
        }
    }
}
