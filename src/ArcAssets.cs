using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 磁盘贴图自愈：把「模组目录里现在有的 PNG」补读进 <see cref="LoadedMod"/>。
    ///
    /// 为什么需要它：
    ///   ModLoader.LoadTextures 只在**模组被加载的那一刻**扫一次
    ///   <c>Textures/*.png</c>、<c>Textures/Items/*.png</c>、<c>Textures/Paper/*.png</c>，
    ///   之后整局游戏都不会再读盘。开发期不断往目录里补新图（新立绘、新图标），
    ///   热重载换的是程序集，**不会**让引擎重新扫一遍贴图 ——
    ///   结果就是代码是新的、图还是旧的，银狼顶着一张路人脸。
    ///
    /// 这里按原版 LoadTextures 的规则逐条复刻（键名 / 键前缀 / 过滤模式 / Sprite 参数全部一致），
    /// 只补**字典里确实缺的**键：
    ///   Textures/&lt;name&gt;.png        → mod.Textures[name]            （Bilinear，立绘等高清图）
    ///   Textures/Items/&lt;name&gt;.png  → mod.Sprites[name]            （Point + Clamp，物品图标）
    ///   Textures/Paper/&lt;name&gt;.png  → mod.PaperSprites[name] + mod.Textures["Paper/" + name]
    ///
    /// 幂等、可反复调用；不会覆盖内存里已有的贴图（玩家正在用的引用不会被换掉）。
    /// 物品图标加载时**保持可读**：GameItem.SetSpriteAndShapeFromMod 要 GetPixel 判格子。
    /// </summary>
    internal static class ArcAssets
    {
        private const string TextureFolder = "Textures";
        private const string ItemFolder = "Items";
        private const string PaperFolder = "Paper";

        /// <summary>上一次补读的结果摘要，供探针/日志查询（避免每次重扫）。</summary>
        internal struct Result
        {
            internal int RootLoaded;
            internal int ItemLoaded;
            internal int PaperLoaded;
            internal string Error;

            internal bool Changed { get { return RootLoaded + ItemLoaded + PaperLoaded > 0; } }
        }

        /// <summary>本模组自己的 LoadedMod（拿不到就返回 null）。</summary>
        internal static LoadedMod Own()
        {
            try
            {
                List<LoadedMod> mods = ModLoader.Mods;
                if (mods == null) return null;
                for (int i = 0; i < mods.Count; i++)
                {
                    LoadedMod m = mods[i];
                    if (m == null || m.Manifest == null) continue;
                    if (m.Manifest.ID == ArcCore.ModId) return m;
                }
                // 要不到就**只报一次**现场：ModLoader 的 mod 列表在 Init 阶段可能还没填好，
                // 进档（OnGameLoaded）后会再问一次；两次都失败才是真的找不到。
                if (!_ownMissingDumped)
                {
                    _ownMissingDumped = true;
                    string ids = "";
                    for (int i = 0; i < mods.Count; i++)
                    {
                        LoadedMod m2 = mods[i];
                        string id = m2 == null ? "<null mod>" : (m2.Manifest == null ? "<null manifest>" : m2.Manifest.ID);
                        ids += (i > 0 ? ", " : "") + id;
                    }
                    ArcLog.Warn("own: '" + ArcCore.ModId + "' not in ModLoader.Mods (count=" + mods.Count + "); ids=[" + ids + "]");
                }
            }
            catch (Exception e) { ArcLog.Warn("asset own lookup failed: " + e.Message); }
            return null;
        }

        /// <summary>「找不到自己的 LoadedMod」这事只详细报一次，避免每次注册都刷屏。</summary>
        private static bool _ownMissingDumped;

        /// <summary>模组目录（LoadedMod.FolderPath）。</summary>
        internal static string FolderOf(LoadedMod mod)
        {
            if (mod == null) return null;
            return string.IsNullOrEmpty(mod.FolderPath) ? null : mod.FolderPath;
        }

        /// <summary>
        /// 把磁盘上所有还没进字典的贴图补读进来。reason 只用于日志。
        /// </summary>
#if !ARCADE_PUBLIC
        internal static Result EnsureFromDisk(string reason)
        {
            Result r = new Result();
            LoadedMod mod = Own();
            if (mod == null)
            {
                r.Error = "own LoadedMod not found";
                ArcLog.Warn("asset backfill skipped (own LoadedMod not found)");
                return r;
            }
            string folder = FolderOf(mod);
            if (string.IsNullOrEmpty(folder))
            {
                r.Error = "FolderPath empty";
                ArcLog.Warn("asset backfill skipped (FolderPath empty)");
                return r;
            }
            string textures = Combine(folder, TextureFolder);

            r.RootLoaded = LoadRoot(mod, textures);
            r.ItemLoaded = LoadItems(mod, Combine(textures, ItemFolder));
            r.PaperLoaded = LoadPaper(mod, Combine(textures, PaperFolder));

            if (r.Changed)
                ArcLog.Info("asset backfill (" + reason + "): portraits+" + r.RootLoaded
                            + " itemIcons+" + r.ItemLoaded + " paper+" + r.PaperLoaded);
            else
                ArcLog.Info("asset backfill (" + reason + "): everything already loaded");
            return r;
        }
#else
        /// <summary>公开版：贴图在冷启动时已由 ModLoader 装好，运行期不再扫盘补图。</summary>
        internal static Result EnsureFromDisk(string reason)
        {
            // 显式写全四个字段：公开版里 Result 没有别的赋值点，不写会吃 CS0649。
            Result r = new Result();
            r.RootLoaded = 0;
            r.ItemLoaded = 0;
            r.PaperLoaded = 0;
            r.Error = null;
            return r;
        }
#endif

        // ================================================================ 三个目录

#if !ARCADE_PUBLIC
        private static int LoadRoot(LoadedMod mod, string dir)
        {
            int n = 0;
            try
            {
                if (mod.Textures == null) mod.Textures = new Dictionary<string, Texture2D>();
                foreach (string path in PngFiles(dir))
                {
                    string key = KeyOf(path);
                    if (string.IsNullOrEmpty(key)) continue;
                    if (mod.Textures.ContainsKey(key)) continue;
                    // 像素立绘（sw_*）必须 **无 Mipmap + Point + Clamp**：
                    // 否则缩放到柜台尺寸时 GPU 会采样低级 mipmap，锐利像素画被滤成毛玻璃。
                    bool crisp = IsPortraitKey(key);
                    Texture2D tex = Decode(path, crisp);
                    if (tex == null) continue;
                    if (!crisp)
                    {
                        // 其它 Textures 根目录的图沿用原版规则（Bilinear 高清图）
                        tex.filterMode = FilterMode.Bilinear;
                        tex.wrapMode = TextureWrapMode.Clamp;
                        tex.Apply(false, false);
                    }
                    mod.Textures[key] = tex;
                    n++;
                    ArcLog.Info("asset backfill texture: " + key + " (" + tex.width + "x" + tex.height
                                + ", mip=" + tex.mipmapCount + ", filter=" + tex.filterMode + ")");
                }
            }
            catch (Exception e) { ArcLog.Warn("asset backfill root failed: " + e.Message); }
            return n;
        }
#endif

#if !ARCADE_PUBLIC
        private static int LoadItems(LoadedMod mod, string dir)
        {
            int n = 0;
            try
            {
                if (mod.Sprites == null) mod.Sprites = new Dictionary<string, Sprite>();
                foreach (string path in PngFiles(dir))
                {
                    string key = KeyOf(path);
                    if (string.IsNullOrEmpty(key)) continue;
                    Sprite has;
                    if (mod.Sprites.TryGetValue(key, out has) && has != null) continue;
                    Texture2D tex = Decode(path, true);
                    if (tex == null) continue;
                    // 物品图标必须可读：SetSpriteAndShapeFromMod 用 GetPixel 判占格
                    Sprite sp = Sprite.Create(tex,
                        new Rect(0f, 0f, tex.width, tex.height),
                        new Vector2(0.5f, 0.5f), 100f);
                    if (sp == null) continue;
                    sp.name = key;
                    mod.Sprites[key] = sp;
                    n++;
                    ArcLog.Info("asset backfill item icon: " + key + " (" + tex.width + "x" + tex.height + ")");
                }
            }
            catch (Exception e) { ArcLog.Warn("asset backfill items failed: " + e.Message); }
            return n;
        }
#endif

#if !ARCADE_PUBLIC
        private static int LoadPaper(LoadedMod mod, string dir)
        {
            int n = 0;
            try
            {
                if (mod.PaperSprites == null) mod.PaperSprites = new Dictionary<string, Sprite>();
                if (mod.Textures == null) mod.Textures = new Dictionary<string, Texture2D>();
                foreach (string path in PngFiles(dir))
                {
                    string key = KeyOf(path);
                    if (string.IsNullOrEmpty(key)) continue;
                    Sprite has;
                    if (mod.PaperSprites.TryGetValue(key, out has) && has != null) continue;
                    Texture2D tex = Decode(path, false);
                    if (tex == null) continue;
                    tex.filterMode = FilterMode.Bilinear;
                    tex.wrapMode = TextureWrapMode.Clamp;
                    tex.Apply(false, false);
                    Sprite sp = Sprite.Create(tex,
                        new Rect(0f, 0f, tex.width, tex.height),
                        new Vector2(0.5f, 0.5f), 100f, 0u, SpriteMeshType.FullRect);
                    if (sp == null) continue;
                    sp.name = key;
                    mod.PaperSprites[key] = sp;
                    mod.Textures[PaperFolder + "/" + key] = tex;
                    n++;
                }
            }
            catch (Exception e) { ArcLog.Warn("asset backfill paper failed: " + e.Message); }
            return n;
        }
#endif

        // ================================================================ 单个键兜底

        /// <summary>
        /// 立绘兜底：mod.Textures 里没有这个 key 就现读 <c>Textures/&lt;key&gt;.png</c>。
        /// ArcPortrait 在取不到贴图时调它 —— 这样"热重载后立绘还是路人脸"彻底消失。
        /// </summary>
        internal static Texture2D EnsureRootTexture(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
#if ARCADE_PUBLIC
            // 公开版：图在冷启动时已由 ModLoader 装进 mod.Textures，这里只查内存，不碰磁盘。
            if (IsPortraitKey(key)) return EnsureCrispPortraitTexture(key);
            LoadedMod publicOwn = Own();
            Texture2D publicTex;
            if (publicOwn != null && publicOwn.Textures != null
                && publicOwn.Textures.TryGetValue(key, out publicTex) && publicTex != null) return publicTex;
            return null;
#else
            try
            {
                LoadedMod mod = Own();
                if (mod == null) return null;
                // 像素立绘走"无 Mipmap + Point"的专用路径，绝不把冷启动那张 mipmap 图当成品
                if (IsPortraitKey(key)) return EnsureCrispPortraitTexture(key);
                if (mod.Textures == null) mod.Textures = new Dictionary<string, Texture2D>();

                Texture2D tex;
                if (mod.Textures.TryGetValue(key, out tex) && tex != null) return tex;

                string path = RootTexturePath(mod, key);
                if (!FileExists(path)) return null;

                tex = Decode(path, false);
                if (tex == null) return null;
                tex.filterMode = FilterMode.Bilinear;
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.Apply(false, false);
                mod.Textures[key] = tex;
                ArcLog.Info("asset on-demand texture: " + key + " (" + tex.width + "x" + tex.height + ")");
                return tex;
            }
            catch (Exception e)
            {
                ArcLog.Warn("asset on-demand texture failed (" + key + "): " + e.Message);
                return null;
            }
#endif
        }

        // ================================================================ 像素立绘（sw_*）专用

        /// <summary>是不是像素立绘的贴图 key（Textures 根目录的 sw_*.png 与 dnpc_*.png）。</summary>
        internal static bool IsPortraitKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            return key.StartsWith("sw_", StringComparison.Ordinal)
                || key.StartsWith("dnpc_", StringComparison.Ordinal);
        }

        /// <summary>
        /// 这张贴图是不是"锐利像素画"（无 Mipmap + Point + Clamp）。
        /// 三个条件缺一不可：只要还有 mipmap，GPU 就会在缩放时采样低级 mipmap → 糊。
        /// </summary>
        internal static bool IsCrisp(Texture2D tex)
        {
            if (tex == null) return false;
            return tex.mipmapCount <= 1
                && tex.filterMode == FilterMode.Point
                && tex.wrapMode == TextureWrapMode.Clamp;
        }

        /// <summary>
        /// 拿一张**保证锐利**的立绘贴图。
        ///
        /// 为什么不能只改 filterMode：
        ///   冷启动时 <c>ModLoader.LoadTexturesFromFolder</c> 用的是
        ///   <c>new Texture2D(2, 2, RGBA32, mipChain: true)</c>（见原版 ModLoader.cs），
        ///   贴图里已经烤进了 761x1028 → 380x514 → … 一整套 Mipmap。
        ///   filterMode 只管"同一级内部怎么插值"，管不到"用哪一级"——
        ///   GPU 在柜台尺寸下照样会选低级 mipmap，于是像素画糊成毛玻璃。
        ///   所以这里检测到 mipmapCount &gt; 1 就**按原版文件名重新无 Mipmap 解码**一次，
        ///   并把结果写回 mod.Textures[key]，让之后的 Sprite.Create 拿到的是干净贴图。
        /// </summary>
        internal static Texture2D EnsureCrispPortraitTexture(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            try
            {
                LoadedMod mod = Own();
                Texture2D existing = null;
                if (mod != null && mod.Textures != null) mod.Textures.TryGetValue(key, out existing);

                // 已经是"无 Mipmap + Point + Clamp"就直接用
                if (IsCrisp(existing)) return existing;

#if !ARCADE_PUBLIC
                // 开发期：磁盘是最权威的像素源，先重新解码一次（无 Mipmap）
                string path = mod == null ? null : RootTexturePath(mod, key);
                if (FileExists(path))
                {
                    Texture2D crisp = Decode(path, true);      // pixelArt=true → mipChain:false + Point + Clamp
                    if (crisp != null)
                    {
                        if (mod.Textures == null) mod.Textures = new Dictionary<string, Texture2D>();
                        mod.Textures[key] = crisp;
                        int oldMip = existing == null ? -1 : existing.mipmapCount;
                        if (existing != null && !ReferenceEquals(existing, crisp))
                            UnityEngine.Object.Destroy(existing);
                        ArcLog.Info("portrait re-decoded crisp: " + key + " (" + crisp.width + "x" + crisp.height
                                    + ", old mip=" + oldMip + ")");
                        return crisp;
                    }
                }
#endif

                // 读不到盘（或公开版压根不读盘）：从内存里那张的 mip 0 重建。
                // 这一步不需要任何磁盘访问，公开版就靠它拿到锐利的像素立绘。
                Texture2D rebuilt = RebuildFromMip0(existing);
                if (rebuilt != null)
                {
                    if (mod != null)
                    {
                        if (mod.Textures == null) mod.Textures = new Dictionary<string, Texture2D>();
                        mod.Textures[key] = rebuilt;
                    }
                    int oldMip = existing == null ? -1 : existing.mipmapCount;
                    if (existing != null && !ReferenceEquals(existing, rebuilt))
                        UnityEngine.Object.Destroy(existing);
                    ArcLog.Info("portrait rebuilt from mip0: " + key + " (" + rebuilt.width + "x" + rebuilt.height
                                + ", old mip=" + oldMip + ")");
                    return rebuilt;
                }

                // 最后的补救：至少换成 Point，能救多少算多少
                if (existing != null)
                {
                    existing.filterMode = FilterMode.Point;
                    existing.wrapMode = TextureWrapMode.Clamp;
                    existing.Apply(false, false);
                    ArcLog.Warn("portrait '" + key + "' cannot be rebuilt; keeps mip="
                                + existing.mipmapCount + " (will look soft)");
                }
                return existing;
            }
            catch (Exception e)
            {
                ArcLog.Warn("portrait crisp decode failed (" + key + "): " + e.Message);
                return null;
            }
        }

        /// <summary>
        /// 不读盘，直接从内存里那张贴图的 mip 0 重建一张「无 Mipmap + Point + Clamp」的。
        ///
        /// 公开版走这条路：发布包不申请 `files` 能力，绝不扫目录、不读文件。
        /// 冷启动时 `ModLoader.LoadTexturesFromFolder` 已经把 PNG 解成 Texture2D 放进
        /// `mod.Textures`（只是烤了 mipmap），mip 0 就是原始像素 —— 重建出来和重新解码等价。
        /// </summary>
        internal static Texture2D RebuildFromMip0(Texture2D source)
        {
            if (source == null) return null;
            try
            {
                int w = source.width, h = source.height;
                if (w <= 0 || h <= 0) return null;
                Color32[] pixels = source.GetPixels32(0);          // 只取 mip 0
                if (pixels == null || pixels.Length != w * h) return null;
                Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                tex.SetPixels32(pixels);
                tex.filterMode = FilterMode.Point;
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.Apply(false, false);
                return tex;
            }
            catch (Exception e)
            {
                ArcLog.Warn("portrait rebuild from mip0 failed: " + e.Message);
                return null;
            }
        }
        /// <summary>Textures/&lt;key&gt;.png 的绝对路径（相对模组目录）。</summary>
#if !ARCADE_PUBLIC
        private static string RootTexturePath(LoadedMod mod, string key)
        {
            string folder = FolderOf(mod);
            if (string.IsNullOrEmpty(folder) || string.IsNullOrEmpty(key)) return null;
            return Combine(Combine(folder, TextureFolder), key + ".png");
        }
#endif

        /// <summary>物品图标兜底：mod.Sprites 里没有就现读 <c>Textures/Items/&lt;key&gt;.png</c>。</summary>
        internal static Sprite EnsureItemSprite(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            try
            {
                LoadedMod mod = Own();
                if (mod == null || mod.Sprites == null) return null;
                Sprite sp;
                if (mod.Sprites.TryGetValue(key, out sp) && sp != null) return sp;
#if !ARCADE_PUBLIC

                string folder = FolderOf(mod);
                if (string.IsNullOrEmpty(folder)) return null;
                string path = Combine(Combine(Combine(folder, TextureFolder), ItemFolder), key + ".png");
                if (!FileExists(path)) return null;

                Texture2D tex = Decode(path, true);
                if (tex == null) return null;
                sp = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height),
                                   new Vector2(0.5f, 0.5f), 100f);
                if (sp == null) return null;
                sp.name = key;
                mod.Sprites[key] = sp;
                ArcLog.Info("asset on-demand item icon: " + key + " (" + tex.width + "x" + tex.height + ")");
                return sp;
#else
                return null;      // 公开版：不读盘，字典里没有就是没有
#endif
            }
            catch (Exception e)
            {
                ArcLog.Warn("asset on-demand item icon failed (" + key + "): " + e.Message);
                return null;
            }
        }

        // ================================================================ 安全的物品贴图装配

        /// <summary>
        /// 造一件本模组的物品并按贴图尺寸生成占格形状 —— **不经过引擎那条会炸的路径**。
        ///
        /// 引擎的 <c>GameItem.SetSpriteAndShapeFromMod</c> 内部有一句
        /// <c>ModLoader.Mods.Find(m =&gt; m.Manifest.ID.Equals(modId))</c>，不判空；
        /// 热重载之后 ModLoader.Mods 里会留下 Manifest 为 null 的登记项，这一句直接 NRE，
        /// 于是整个物品工厂从第一行就抛异常，宿主返回一个**空白占位物品**
        /// （名字空、紫色问号贴图、价格 0）—— 柜台上一排问号就是这么来的。
        ///
        /// 这里自己做同样的事：查 Sprites 字典（缺就按原版规则从磁盘补读）、
        /// 按 16px 网格采样 alpha 生成形状。全程不依赖 ModLoader.Mods 的 Manifest。
        /// </summary>
        internal static GameItem NewItem(string spriteKey)
        {
            GameItem item = ItemDirectory.CreateEmptyItem();
            SetSpriteShape(item, spriteKey);
            return item;
        }

        /// <summary>
        /// 显式声明一件物品的标准矩形占格（全部格子实心）。
        ///
        /// 这是"贴图采样算占格"之外的**第二重保险**：采样算法即使因为贴图中央镂空、
        /// 抗锯齿脏边、贴图不可读等原因漏判了格子，这里也会按物品的规格把占格钉死成
        /// 完整矩形 —— 柜台与背包里的碰撞框永远和图标尺寸严丝合缝，不会出现
        /// 「2×2 的盒装光盘只有左上角 1×1 有碰撞」这种悬空穿模。
        ///
        /// 规格（1 格 = 16px）：空白盘/盒装光盘/套件/手册/主机 32×32 → 2×2，
        /// 显卡 48×32 → 3×2，内存 48×16 → 3×1，大机器/收纳盒 48×48 → 3×3，
        /// 芯片 16×16 → 1×1，竖放光盘 16×32 → 1×2。
        /// </summary>
        internal static GameItem SetRectShape(GameItem item, int w, int h)
        {
            if (item == null || w <= 0 || h <= 0) return item;
            try { item.SetShape(new GridShapeBuilder().SetDataFill(w, h, 1)); }
            catch (Exception e) { ArcLog.Error("SetRectShape failed (" + w + "x" + h + ")", e); }
            return item;
        }

        /// <summary>给**已有**物品换成本模组的贴图（并同步占格形状）。失败只记日志，不抛。</summary>
        internal static GameItem SetSpriteShape(GameItem item, string spriteKey)
        {
            if (item == null || string.IsNullOrEmpty(spriteKey)) return item;
            try
            {
                Sprite sp = null;
                LoadedMod mine = Own();
                if (mine != null && mine.Sprites != null) mine.Sprites.TryGetValue(spriteKey, out sp);
                if (sp == null) sp = EnsureItemSprite(spriteKey);
                if (sp == null)
                {
                    ArcLog.Warn("SetSpriteShape: no sprite '" + spriteKey + "' (item keeps its old look)");
                    return item;
                }
                ArcSpriteShapePatch.Apply(item, ArcCore.ModId, spriteKey, sp);
            }
            catch (Exception e) { ArcLog.Error("SetSpriteShape failed: " + spriteKey, e); }
            return item;
        }

        /// <summary>诊断用：这个键现在在哪个字典里（贴图 / 物品图标 / Paper），找不到返回 null。</summary>
        internal static string Where(string key)
        {
            LoadedMod mod = Own();
            if (mod == null || string.IsNullOrEmpty(key)) return null;
            Texture2D tex;
            if (mod.Textures != null && mod.Textures.TryGetValue(key, out tex) && tex != null) return "textures";
            Sprite sp;
            if (mod.Sprites != null && mod.Sprites.TryGetValue(key, out sp) && sp != null) return "itemSprites";
            if (mod.PaperSprites != null && mod.PaperSprites.TryGetValue(key, out sp) && sp != null) return "paperSprites";
            return null;
        }

        // ================================================================ 底层

#if !ARCADE_PUBLIC
        private static Texture2D Decode(string path, bool pixelArt)
        {
            try
            {
                byte[] bytes = ReadAllBytes(path);
                if (bytes == null || bytes.Length == 0) return null;
                // pixelArt 不带 mipmap（与 ModLoader 一致）；立绘带 mipmap 也无妨，这里统一不带，
                // 避免高清原画在缩放时多一层采样差异。
                Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!tex.LoadImage(bytes))
                {
                    UnityEngine.Object.Destroy(tex);
                    ArcLog.Warn("asset decode failed: " + path);
                    return null;
                }
                if (pixelArt)
                {
                    tex.filterMode = FilterMode.Point;
                    tex.wrapMode = TextureWrapMode.Clamp;
                    tex.Apply(false, false);      // 保持可读
                }
                return tex;
            }
            catch (Exception e)
            {
                ArcLog.Warn("asset decode error (" + path + "): " + e.Message);
                return null;
            }
        }
#endif

#if !ARCADE_PUBLIC
        private static IEnumerable<string> PngFiles(string dir)
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !DirectoryExists(dir)) return new string[0];
                string[] png = System.IO.Directory.GetFiles(dir, "*.png");
                string[] jpg = System.IO.Directory.GetFiles(dir, "*.jpg");
                if (jpg == null || jpg.Length == 0) return png;
                string[] all = new string[png.Length + jpg.Length];
                Array.Copy(png, all, png.Length);
                Array.Copy(jpg, 0, all, png.Length, jpg.Length);
                return all;
            }
            catch (Exception e)
            {
                ArcLog.Warn("asset dir scan failed: " + e.Message);
                return new string[0];
            }
        }
#endif

#if !ARCADE_PUBLIC
        private static string KeyOf(string path)
        {
            return string.IsNullOrEmpty(path) ? null : System.IO.Path.GetFileNameWithoutExtension(path);
        }
#endif

#if !ARCADE_PUBLIC
        private static string Combine(string a, string b)
        {
            return string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b) ? null : System.IO.Path.Combine(a, b);
        }
#endif

#if !ARCADE_PUBLIC
        private static bool DirectoryExists(string p)
        {
            return !string.IsNullOrEmpty(p) && System.IO.Directory.Exists(p);
        }
#endif

#if !ARCADE_PUBLIC
        private static bool FileExists(string p)
        {
            return !string.IsNullOrEmpty(p) && System.IO.File.Exists(p);
        }
#endif

#if !ARCADE_PUBLIC
        private static byte[] ReadAllBytes(string p)
        {
            try { return System.IO.File.ReadAllBytes(p); }
            catch (Exception e) { ArcLog.Warn("asset read failed (" + p + "): " + e.Message); return null; }
        }
#endif
    }
}