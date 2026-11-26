using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 放大镜检视 —— 结构完全照 Appraiser+ 的 InspectView：
    ///
    ///   small = 900x800 容器（挂 panel 下），里面按 sprite 实际尺寸摆盘面与缺陷层
    ///   large = 同样一个 900x800 容器，摆同样的内容
    ///   LensFollow 把 large 定位到「从镜片朝 small 方向延伸 zoom 倍」并按 zoom 放大
    ///   原版 magnifyingGlass 盖在 large 之上，于是镜片里就是盘面的放大特写
    ///
    /// 检视题面按物品走：
    ///   · 光盘 —— 五个固定判据（防伪环/微缩字/序列号/印刷色/中心孔），底层位序不变
    ///   · 硬件 —— 七个型号各自一张表（见 ArcHardware.Models），
    ///            五个存档位在这件硬件上映射到它自己真实存在的五个部位
    /// 存档与探针只认 ARC_CHK_SEAL/LETTER/SERIAL/COLOR/HUB 这五个位，位序从不改变。
    /// </summary>
    internal static class ArcInspect
    {
        internal const int CheckCount = 5;

        internal static readonly string[] CheckTags =
        {
            "ARC_CHK_SEAL", "ARC_CHK_LETTER", "ARC_CHK_SERIAL", "ARC_CHK_COLOR", "ARC_CHK_HUB"
        };

        internal static readonly string[] DiscChecks =
        {
            "全息防伪环",
            "边缘微缩字",
            "内圈序列号",
            "盘面印刷色",
            "中心孔倒角"
        };

        internal static readonly string[] DiscDefects =
        {
            "防伪环中间断了一截，明显是二次压印的。",
            "最外圈的微缩字模糊不清，批号还少了两个字符。",
            "内圈编码和上一批收进来的盘完全重复。",
            "印刷偏色，整张盘面发紫。",
            "中心孔边缘全是毛刺，做工粗糙。"
        };

        internal static readonly string[] DiscLayers =
        {
            "gd_def_seal", "gd_def_letter", "gd_def_serial", "gd_def_color", "gd_def_hub"
        };

        internal const int TagDefect = 1;

        /// <summary>「内圈序列号」在检查点里的下标 —— 做得最像的那批盗版盘，唯一露馅的地方。</summary>
        internal const int SerialCheckIndex = 2;

        // ================================================================ 题面查询
        internal static bool IsHardwareKind(GameItem item)
        {
            try { return ArcHardware.IsHardware(item); } catch { return false; }
        }

        /// <summary>
        /// 这件东西没有"什么是真的"可对质 —— 目前只有空白光盘。
        /// 它被标成可检视，走的是裸盘低分辨率后备图，没有真伪条件，
        /// 也就不该把成品盘那五项疑点摆出来让玩家去指。
        /// </summary>
        internal static bool IsEvidenceFree(GameItem item)
        {
            try
            {
                if (item == null) return false;
                if (!ArcDiscs.IsDisc(item)) return false;
                return ArcDiscs.TitleOf(item) == null;     // 空白盘：没有对应游戏，也没有真伪层
            }
            catch { return false; }
        }

        /// <summary>这件硬件有没有可用题面（资源齐全、型号认识）。</summary>
        internal static bool HasHardwareSheet(GameItem item)
        {
            try { return ArcHardware.ModelOf(item) != null; } catch { return false; }
        }

        /// <summary>有效检查格数：光盘恒 5；硬件按型号表；认不出的型号返回 0。</summary>
        internal static int SlotCountOf(GameItem item)
        {
            if (!IsHardwareKind(item)) return CheckCount;
            ArcHardware.HwModel m = ArcHardware.ModelOf(item);
            if (m == null || m.Slots == null) return 0;
            return Math.Min(m.Slots.Length, CheckCount);
        }

        /// <summary>疑点栏文案；认不出的硬件型号返回 null（该件暂不能对质）。</summary>
        internal static string[] NamesFor(GameItem item)
        {
            if (!IsHardwareKind(item)) return DiscChecks;
            ArcHardware.HwModel m = ArcHardware.ModelOf(item);
            if (m == null || m.Slots == null) return null;
            return NamesOf(m);
        }

        internal static string[] DefectsFor(GameItem item)
        {
            if (!IsHardwareKind(item)) return DiscDefects;
            ArcHardware.HwModel m = ArcHardware.ModelOf(item);
            if (m == null || m.Slots == null) return null;
            string[] outArr = new string[m.Slots.Length];
            for (int i = 0; i < m.Slots.Length; i++) outArr[i] = m.Slots[i].Defect;
            return outArr;
        }

        /// <summary>被拆穿时顾客承认的话（按位序）。</summary>
        internal static string[] AdmitsFor(GameItem item)
        {
            ArcHardware.HwModel m = ArcHardware.ModelOf(item);
            if (m == null || m.Slots == null) return null;
            string[] outArr = new string[m.Slots.Length];
            for (int i = 0; i < m.Slots.Length; i++) outArr[i] = m.Slots[i].Admit;
            return outArr;
        }

        private static string[] NamesOf(ArcHardware.HwModel m)
        {
            string[] names = new string[m.Slots.Length];
            for (int i = 0; i < m.Slots.Length; i++) names[i] = m.Slots[i].Name;
            return names;
        }

        internal static string[] LayersFor(GameItem item) { return IsHardwareKind(item) ? null : DiscLayers; }

        // ================================================================ 分配 / 迁移
        /// <summary>
        /// 分配检视检查点。
        ///
        /// 光盘：quality 越大压得越像真盘；制版铁律是**永远至少一处破绽**。
        /// 硬件：只在本型号自己的合法部位里抽，1~3 处互不相同；
        ///       全新件与整备良品一律 0 处。
        ///
        /// hwKey 必须由工厂直接传入（工厂执行期间 item.identifier 还是空串）。
        /// </summary>
        internal static void AssignChecks(GameItem item, bool genuine, int quality = 3)
        {
            AssignChecks(item, genuine, quality, null);
        }

        internal static void AssignChecks(GameItem item, bool genuine, int quality, string hwKey)
        {
            if (item == null) return;
            try
            {
                if (hwKey != null || IsHardwareKind(item))
                {
                    AssignHardwareChecks(item, genuine, hwKey);
                    return;
                }

                int[] marks = new int[CheckCount];
                if (!genuine)
                {
                    // 做得最像的那一档：盘面印刷、防伪环、微缩字、倒角全都能仿，
                    // 唯一仿不出来的是内圈那道**原厂压印序列号** —— 所以固定只缺这一项。
                    if (quality >= 5)
                    {
                        marks[SerialCheckIndex] = TagDefect;
                        WriteMarks(item, marks);
                        return;
                    }

                    // 其余各档的破绽数：最粗的一档三到四处，越像真盘越少，但至少留一处。
                    int count;
                    if (quality == 4) count = UnityEngine.Random.value < 0.5f ? 1 : 2;
                    else if (quality == 3) count = UnityEngine.Random.value < 0.7f ? 2 : 3;
                    else if (quality == 2) count = 3;
                    else count = UnityEngine.Random.value < 0.4f ? 4 : 3;

                    List<int> pool = new List<int>();
                    for (int i = 0; i < CheckCount; i++) pool.Add(i);
                    for (int k = 0; k < count && pool.Count > 0; k++)
                    {
                        int idx = UnityEngine.Random.Range(0, pool.Count);
                        marks[pool[idx]] = TagDefect;
                        pool.RemoveAt(idx);
                    }
                }
                WriteMarks(item, marks);
            }
            catch (Exception e) { ArcLog.Error("AssignChecks failed", e); }
        }

        private static void AssignHardwareChecks(GameItem item, bool genuine, string hwKey)
        {
            string key = hwKey;
            if (string.IsNullOrEmpty(key))
            {
                ArcHardware.HwModel probe = ArcHardware.ModelOf(item);
                key = probe == null ? null : probe.Key;
            }
            ArcHardware.HwModel model = ArcHardware.ModelFor(key);
            if (model == null || model.Slots == null || model.Slots.Length == 0)
            {
                // 认识的型号才能出题。未知型号宁可不写标记，也绝不把缺图项塞进必选答案。
                ArcLog.Warn("AssignChecks: 未知硬件型号 '" + key + "'，本件不分配检视题面");
                return;
            }

            int[] marks = new int[CheckCount];
            if (!genuine)
            {
                int n = Math.Min(model.Slots.Length, CheckCount);
                int count = UnityEngine.Random.Range(1, 4);      // 1~3 处
                if (count > n) count = n;
                List<int> pool = new List<int>();
                for (int i = 0; i < n; i++) pool.Add(i);
                for (int k = 0; k < count && pool.Count > 0; k++)
                {
                    int idx = UnityEngine.Random.Range(0, pool.Count);
                    marks[pool[idx]] = TagDefect;
                    pool.RemoveAt(idx);
                }
            }
            WriteMarks(item, marks);
        }

        /// <summary>把五处痕迹清零（整备良品 / 迁移用），并盖上题库版本号。</summary>
        internal static void ClearChecks(GameItem item)
        {
            if (item == null) return;
            try
            {
                WriteMarks(item, new int[CheckCount]);
            }
            catch (Exception e) { ArcLog.Error("ClearChecks failed", e); }
        }

        private static void WriteMarks(GameItem item, int[] marks)
        {
            for (int i = 0; i < CheckCount; i++)
            {
                int value = i < marks.Length ? marks[i] : 0;
                item.ModifyTag(CheckTags[i], (TagState s) => s.Enable().SetInt(value));
            }
            item.ModifyTag(ArcHardware.TagSchema,
                (TagState s) => s.Enable().SetInt(ArcHardware.CheckSchemaVersion));
        }

        private static int SchemaVersionOf(GameItem item)
        {
            try { return item.GetTagReadonly(ArcHardware.TagSchema).GetInt(); }
            catch { return 0; }
        }

        /// <summary>
        /// 旧档一次性显式迁移：只在题库版本不是当前版本时跑。
        /// 规则（按型号，绝不按位号改名蒙混）：
        ///   · 全新 / 整备良品 → 五项清零；
        ///   · 翻新件 → 只保留「旧位 == 新位 == 同一个真部件」的位（HwModel.LegacyKept），
        ///     裁到 3 项、补齐到至少 1 项；补齐用由物品身份推导的稳定顺序，
        ///     同一件货无论开几次镜片都补同样的项，且结果立刻写回 Tag。
        /// </summary>
        internal static bool EnsureSchema(GameItem item)
        {
            if (item == null) return false;
            if (!IsHardwareKind(item)) return false;
            if (SchemaVersionOf(item) == ArcHardware.CheckSchemaVersion) return false;
            return Migrate(item);
        }

        private static bool Migrate(GameItem item)
        {
            ArcHardware.HwModel m = ArcHardware.ModelOf(item);
            if (m == null || m.Slots == null || m.Slots.Length == 0)
            {
                ArcLog.Warn("hw migrate: 认不出的硬件型号，保留原数据（本件暂不能对质）: "
                            + SafeId(item));
                return false;
            }
            try
            {
                int[] old = new int[CheckCount];
                for (int i = 0; i < CheckCount; i++) old[i] = HasDefect(item, i) ? TagDefect : 0;

                int[] marks = new int[CheckCount];
                if (ArcHardware.IsRefurbished(item))
                {
                    List<int> kept = new List<int>();
                    int n = Math.Min(m.Slots.Length, CheckCount);
                    for (int i = 0; i < n; i++)
                    {
                        bool trusted = m.LegacyKept != null && i < m.LegacyKept.Length && m.LegacyKept[i];
                        if (trusted && old[i] == TagDefect) kept.Add(i);
                    }
                    if (kept.Count > 3) kept.RemoveRange(3, kept.Count - 3);   // 稳定顺序裁到 3
                    else if (kept.Count == 0)
                    {
                        // 旧位全是虚构部位（三根内存条就是这种情况）：按稳定顺序补齐 1~3 项
                        int seed = StableHash(SafeId(item));
                        int want = 1 + Math.Abs(seed) % 3;
                        if (want > n) want = n;
                        List<int> pool = new List<int>();
                        for (int i = 0; i < n; i++) pool.Add(i);
                        for (int k = 0; k < want && pool.Count > 0; k++)
                        {
                            int pick = Math.Abs(StableHash(SafeId(item) + "#" + k)) % pool.Count;
                            kept.Add(pool[pick]);
                            pool.RemoveAt(pick);
                        }
                    }
                    for (int i = 0; i < kept.Count; i++) marks[kept[i]] = TagDefect;
                }
                WriteMarks(item, marks);
                ArcLog.Info("hw migrate -> v" + ArcHardware.CheckSchemaVersion + " "
                            + SafeId(item) + " marks=" + marks[0] + marks[1] + marks[2] + marks[3] + marks[4]);
                return true;
            }
            catch (Exception e)
            {
                ArcLog.Error("hw migrate failed: " + SafeId(item), e);
                return false;
            }
        }

        private static string SafeId(GameItem item)
        {
            try { return item == null ? "null" : (item.identifier ?? ""); }
            catch { return "?"; }
        }

        /// <summary>FNV-1a —— 不能用 string.GetHashCode：它跨进程不稳定。</summary>
        private static int StableHash(string s)
        {
            unchecked
            {
                uint h = 2166136261u;
                if (!string.IsNullOrEmpty(s))
                {
                    for (int i = 0; i < s.Length; i++)
                    {
                        h ^= s[i];
                        h *= 16777619u;
                    }
                }
                return (int)(h & 0x7fffffff);
            }
        }

        /// <summary>读档后补一次迁移（宿主在这个点上已经把库存解码、并把 Feature 重新挂好）。</summary>
        internal static void MigrateLoadedInventory()
        {
            try
            {
                PlayerStore store = PlayerStore.Instance;
                if (store == null) return;
                List<GameItem> items = store.CheckInventoryWithTag(ArcHardware.TagHardware);
                if (items == null) return;
                int n = 0;
                for (int i = 0; i < items.Count; i++)
                {
                    GameItem it = items[i];
                    if (it == null) continue;
                    if (SchemaVersionOf(it) == ArcHardware.CheckSchemaVersion) continue;
                    if (EnsureSchema(it)) n++;
                }
                if (n > 0) ArcLog.Info("hw migrate: 读档后迁移 " + n + " 件硬件");
            }
            catch (Exception e) { ArcLog.Error("MigrateLoadedInventory failed", e); }
        }

        internal static bool HasDefect(GameItem item, int index)
        {
            try
            {
                if (item == null || index < 0 || index >= CheckCount) return false;
                return item.GetTagReadonly(CheckTags[index]).GetInt() == TagDefect;
            }
            catch { return false; }
        }

        internal static int DefectCount(GameItem item)
        {
            int n = 0;
            for (int i = 0; i < CheckCount; i++) if (HasDefect(item, i)) n++;
            return n;
        }

        // ================================================================ 视图
        private static GameObject _small;
        private static GameObject _large;
        private static Image[] _smallImgs;
        private static Image[] _largeImgs;
        private static GameItem _current;

        private const float RootW = 900f;
        private const float RootH = 800f;
        private const float ArtScale = 1.6f;   // 256 的盘面 -> 410，放在 900x800 根里

        internal static GameItem Current { get { return _current; } }

        internal static Sprite ModSprite(string key)
        {
            try
            {
                List<LoadedMod> mods = ModLoader.Mods;
                for (int i = 0; i < mods.Count; i++)
                {
                    if (mods[i] == null || mods[i].Manifest == null) continue;
                    if (!mods[i].Manifest.ID.Equals(ArcadeMod.ModId)) continue;
                    Sprite s;
                    if (mods[i].Sprites.TryGetValue(key, out s))
                    {
                        try
                        {
                            if (s != null && s.texture != null && s.texture.filterMode != FilterMode.Point)
                                s.texture.filterMode = FilterMode.Point;
                        }
                        catch { }
                        return s;
                    }
                }
            }
            catch (Exception e) { ArcLog.Warn("ModSprite failed: " + key + " " + e.Message); }
            return null;
        }

        /// <summary>硬件 id -> 检视高清图 key（柜台的 id 与高清图不是同名）。</summary>
        private static string HwHiSprite(string id)
        {
            switch (id)
            {
                case "hw_gpu_mk1": return "hw_hi_gpu1";
                case "hw_gpu_mk2": return "hw_hi_gpu";
                case "hw_gpu_mk3": return "hw_hi_gpu3";
                case "hw_ram_32x": return "hw_hi_ram_bare";
                case "hw_ram_64x": return "hw_hi_ram";
                case "hw_ram_128x": return "hw_hi_ram_dual";
                case "hw_console": return "hw_hi_console";
                default: return id;
            }
        }

        /// <summary>
        /// 型号专属缺陷层：hw_hi_&lt;型号&gt;_def_&lt;部位&gt;。
        /// 缺图就返回 null —— 绝不回退到"通用轴承/贴纸/供电"那张兜底图，
        /// 那会在内存条上画出根本不存在的东西。
        /// </summary>
        private static Sprite HwDefectSprite(GameItem item, int idx)
        {
            ArcHardware.HwModel m = ArcHardware.ModelOf(item);
            if (m == null || m.Slots == null || idx < 0 || idx >= m.Slots.Length) return null;
            string key = m.Hi + "_def_" + m.Slots[idx].Key;
            Sprite s = ModSprite(key);
            if (s == null) ArcLog.Warn("硬件缺陷层缺失，本格不画: " + key);
            return s;
        }

        private static Sprite DiscWearSprite(GameItem item)
        {
            try
            {
                ItemFeature f = item.FindItemFeatureByCategory(ArcDiscs.CategoryWear);
                if (f != null && f.realCondition != null)
                {
                    if (f.realCondition.identifier == ArcDiscs.CondSecondhand) return ModSprite("gd_wear_used");
                    if (f.realCondition.identifier == ArcDiscs.CondDamaged) return ModSprite("gd_wear_damaged");
                }
            }
            catch { }
            return null;
        }

        private static string TitleKey(GameItem item)
        {
            try
            {
                string id = item.identifier;
                if (string.IsNullOrEmpty(id)) return null;
                if (id.StartsWith(ArcDiscs.PrefixGenuine)) return id.Substring(ArcDiscs.PrefixGenuine.Length);
                if (id.StartsWith(ArcDiscs.PrefixPirate)) return id.Substring(ArcDiscs.PrefixPirate.Length);
                if (ArcHardware.IsHardware(item))
                {
                    string k = id.Substring(3);                 // 去掉 "hw_"
                    if (k.EndsWith("_refurb")) k = k.Substring(0, k.Length - 7);
                    return k;
                }
            }
            catch { }
            return null;
        }

        /// <summary>照 Appraiser+ 的 MakeRoot：900x800、居中、pivot 中心。</summary>
        private static GameObject MakeRoot(string name, Transform parent)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            RectTransform rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(RootW, RootH);
            rt.localScale = Vector3.one;
            go.SetActive(false);
            return go;
        }

        /// <summary>照 InspectCanvas.Img：按 sprite 原始尺寸 x scale 摆，位置相对容器中心。</summary>
        private static Image AddArt(GameObject root, string name, Sprite sprite, float scale)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.SetParent(root.transform, false);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            Image img = go.GetComponent<Image>();
            img.raycastTarget = false;
            img.sprite = sprite;
            if (sprite != null)
                rt.sizeDelta = new Vector2(sprite.rect.width * scale, sprite.rect.height * scale);
            go.SetActive(true);
            return img;
        }


        /// <summary>换图并重算尺寸（sprite 为 null 时 AddArt 会给出 0x0，必须在这里补算）。</summary>
        private static void SetArt(Image img, Sprite sprite)
        {
            if (img == null) return;
            img.sprite = sprite;
            img.enabled = sprite != null;
            if (sprite != null)
            {
                RectTransform rt = img.transform as RectTransform;
                if (rt != null)
                    rt.sizeDelta = new Vector2(sprite.rect.width * ArtScale, sprite.rect.height * ArtScale);
            }
        }

        private static void EnsureView()
        {
            InspectionUIManager ui = InspectionUIManager.Instance;
            if (ui == null || ui.panel == null) return;
            if (_small != null) return;

            // 完全照 AppraiserPlus.InspectView.Show：
            //   small 挂 _InspectionUI（面板），插到放大镜前一层；
            //   large 挂 ribwichUILarge.transform.parent —— 那儿是 MagnifiyingGlasse/Mask，
            //   带 Unity 圆形 Mask，天然把大图裁成镜片形状，不需要我自己做遮罩。
            Transform smallParent = ui.panel.transform;
            Transform largeParent = null;
            try
            {
                if (ui.ribwichUILarge != null) largeParent = ui.ribwichUILarge.transform.parent;
            }
            catch { }
            if (largeParent == null) largeParent = smallParent;

            _small = MakeRoot("_ArcDiscItem", smallParent);
            _large = MakeRoot("_ArcDiscItemZoom", largeParent);

            try
            {
                Transform lens = ui.magnifyingGlass == null ? null : ui.magnifyingGlass.transform;
                if (lens != null && lens.parent == smallParent)
                    _small.transform.SetSiblingIndex(lens.GetSiblingIndex());
            }
            catch { }

            _smallImgs = new Image[CheckCount + 2];
            _largeImgs = new Image[CheckCount + 2];
            for (int i = 0; i <= CheckCount + 1; i++)
            {
                _smallImgs[i] = AddArt(_small, "art" + i, null, ArtScale);
                _largeImgs[i] = AddArt(_large, "art" + i, null, ArtScale);
                _smallImgs[i].enabled = i == 0;
                _largeImgs[i].enabled = i == 0;
            }

            ArcLensFollow follow = _large.AddComponent<ArcLensFollow>();
            follow.target = (RectTransform)_small.transform;
            follow.lens = largeParent;
            follow.zoom = 2f;

            ArcLog.Info("inspect view built: small->" + smallParent.name + " large->" + largeParent.name);
        }

        internal static void Show(GameItem item)
        {
            try
            {
                if (item == null) return;
                bool isDisc = ArcDiscs.IsDisc(item);
                bool isHw = ArcHardware.IsHardware(item);
                if (!isDisc && !isHw) return;
                // 旧档先按型号迁移一次（新件不动），保证题面与标记同源
                if (isHw) EnsureSchema(item);
                EnsureView();
                if (_small == null) return;

                _current = item;
                _small.SetActive(true);
                _large.SetActive(true);

                ArcDiscs.Title t = ArcDiscs.TitleOf(item);
                string name = t != null ? t.Name : ((item.name == null || item.name.Length == 0) ? "物品" : item.name);
                string titleKey = TitleKey(item);
                ArcHardware.HwModel model = isHw ? ArcHardware.ModelOf(item) : null;

                Sprite face = null;
                if (isDisc)
                {
                    if (titleKey != null) face = ModSprite("gd_hi_" + titleKey);
                    if (face == null) face = ModSprite("gd_blank");
                }
                else
                {
                    if (titleKey != null) face = ModSprite(HwHiSprite(titleKey));
                    if (face == null && model != null) face = ModSprite(model.Hi);
                    if (face == null && titleKey != null) face = ModSprite(titleKey);
                }
                SetArt(_smallImgs[0], face);
                SetArt(_largeImgs[0], face);

                int slots = SlotCountOf(item);
                int defects = 0;
                for (int i = 0; i < CheckCount; i++)
                {
                    bool legal = i < slots;
                    bool bad = legal && HasDefect(item, i);
                    if (bad) defects++;
                    Sprite lyr = null;
                    if (bad)
                        lyr = isHw ? HwDefectSprite(item, i) : ModSprite(DiscLayers[i]);
                    SetArt(_smallImgs[i + 1], lyr);
                    SetArt(_largeImgs[i + 1], lyr);
                }

                // 磨损层（二手/损坏光盘的可见划痕与破损，独立于正盗版缺陷）
                Sprite wear = isDisc ? DiscWearSprite(item) : null;
                SetArt(_smallImgs[CheckCount + 1], wear);
                SetArt(_largeImgs[CheckCount + 1], wear);

                // 放大镜是可拖动的，每次打开都摆回面板中心，保证镜片一定罩住物品
                try
                {
                    InspectionUIManager uiG = InspectionUIManager.Instance;
                    if (uiG != null && uiG.magnifyingGlass != null)
                        uiG.magnifyingGlass.transform.localPosition = new Vector3(0f, 0f, 0f);
                }
                catch { }

                try
                {
                    InspectionUIManager uiT = InspectionUIManager.Instance;
                    if (uiT != null && uiT.confrontTitleTMP != null)
                    {
                        string kind = isHw
                            ? ArcTexts.HwKindTitle(model == null ? null : model.Kind)
                            : "光盘检视";
                        if (IsOwned(item))
                        {
                            // 自己店里的货：这一格不是"对质"，是自检。标题换成自检并带一句提示；
                            // 换货/关闭时 Hide() 会把原文本还回去。
                            if (_title0 == null) _title0 = uiT.confrontTitleTMP.text;
                            uiT.confrontTitleTMP.text = name + " · " + SelfCheckTitle + "\n" + SelfCheckHint;
                        }
                        else
                        {
                            _title0 = null;
                            uiT.confrontTitleTMP.text = name + " · " + kind;
                        }
                    }
                }
                catch { }

                FillToggles(item);
                ArcLog.Info("inspect: " + name + " defects=" + defects + "/" + slots);
            }
            catch (Exception e) { ArcLog.Error("ArcInspect.Show failed", e); }
        }

        internal static void Hide()
        {
            UnbindToggles();
            _current = null;
            RestoreTitle();
            try
            {
                if (_small != null) _small.SetActive(false);
                if (_large != null) _large.SetActive(false);
            }
            catch { }
        }

        // ================================================================ 自检文案与标题
        internal const string SelfCheckTitle = "自检";
        internal const string SelfCheckHint = "勾选发现的异常；未见异常可直接确认。";

        /// <summary>被我们改写过之前的原版标题（null = 本次不是自检面板）。</summary>
        private static string _title0;

        /// <summary>关闭/换货时把原版面板标题恢复成原文本。</summary>
        private static void RestoreTitle()
        {
            if (_title0 == null) return;
            string original = _title0;
            _title0 = null;
            try
            {
                InspectionUIManager ui = InspectionUIManager.Instance;
                if (ui != null && ui.confrontTitleTMP != null) ui.confrontTitleTMP.text = original;
            }
            catch { }
        }

        // ================================================================ 疑点栏（原版控件）
        /// <summary>
        /// 一次检视会话的绑定快照。只认"这一份 manager + 这一件实例 + 这一套格"，
        /// 换物品、关面板、重置或换 manager 一律解绑，且把被改过的原版控件还原。
        /// </summary>
        private sealed class Binding
        {
            internal InspectionUIManager Ui;
            internal GameItem Item;
            internal Toggle[] Toggles;          // 按原版 toggle1..toggle5 的视觉顺序
            internal int Count;                 // 本型号实际启用几格
            internal bool[] Active0;
            internal bool[] On0;
            internal bool[] Interact0;
            internal string[] Text0;
            internal Navigation[] Nav0;
            internal Vector2[] Pos0;
            internal bool Repositioned;
        }

        private static Binding _bind;

        /// <summary>取原版 toggle1..toggle5；若场景里 1 号在下、5 号在上则反转成自上而下。</summary>
        private static Toggle[] OrderedToggles(InspectionUIManager ui)
        {
            Toggle[] raw = new Toggle[CheckCount];
            try
            {
                raw[0] = ui.toggle1; raw[1] = ui.toggle2; raw[2] = ui.toggle3;
                raw[3] = ui.toggle4; raw[4] = ui.toggle5;
            }
            catch (Exception e) { ArcLog.Error("原版 toggle1..5 取不到", e); return null; }

            int have = 0;
            for (int i = 0; i < raw.Length; i++) if (raw[i] != null) have++;
            if (have < CheckCount)
            {
                ArcLog.Warn("原版疑点格不足 5 个（拿到 " + have + "）");
                return null;
            }

            float y1, y5;
            try
            {
                y1 = ((RectTransform)raw[0].transform).anchoredPosition.y;
                y5 = ((RectTransform)raw[4].transform).anchoredPosition.y;
            }
            catch { return raw; }
            if (y1 >= y5) return raw;

            Toggle[] rev = new Toggle[CheckCount];
            for (int i = 0; i < CheckCount; i++) rev[i] = raw[CheckCount - 1 - i];
            return rev;
        }

        private static TextMeshProUGUI LabelOf(Toggle t)
        {
            if (t == null) return null;
            try
            {
                // 原版 Start() 就是取 toggle.transform.GetChild(1)
                if (t.transform.childCount > 1)
                {
                    TextMeshProUGUI tmp = t.transform.GetChild(1).GetComponent<TextMeshProUGUI>();
                    if (tmp != null) return tmp;
                }
                TextMeshProUGUI[] all = t.GetComponentsInChildren<TextMeshProUGUI>(true);
                if (all != null && all.Length > 0) return all[all.Length - 1];
            }
            catch { }
            return null;
        }

        private static void UnbindToggles()
        {
            Binding b = _bind;
            if (b == null) return;
            _bind = null;
            try
            {
                for (int i = 0; i < CheckCount; i++)
                {
                    Toggle t = b.Toggles == null ? null : b.Toggles[i];
                    if (t == null) continue;
                    TextMeshProUGUI tmp = LabelOf(t);
                    if (tmp != null && b.Text0 != null) tmp.text = b.Text0[i] ?? "";
                    try { t.navigation = b.Nav0[i]; } catch { }
                    try { t.interactable = b.Interact0[i]; } catch { }
                    try { t.SetIsOnWithoutNotify(b.On0[i]); } catch { }
                    try
                    {
                        if (b.Repositioned && b.Pos0 != null && t.transform is RectTransform)
                            ((RectTransform)t.transform).anchoredPosition = b.Pos0[i];
                    }
                    catch { }
                    try { t.gameObject.SetActive(b.Active0[i]); } catch { }
                }
            }
            catch (Exception e) { ArcLog.Warn("UnbindToggles 恢复原版控件时出错: " + e.Message); }
        }

        internal static void FillToggles(GameItem item)
        {
            InspectionUIManager ui = InspectionUIManager.Instance;
            if (ui == null || ui.confrontPanel == null) return;

            // 每次绑定前先把上一次的还回去，避免把别人的排版/导航留在原版控件上
            UnbindToggles();

            // 空白盘没有真伪、也没有缺陷可指；认不出的硬件型号同样没有可指的项
            string[] names = item == null ? null : NamesFor(item);
            if (IsEvidenceFree(item) || names == null || names.Length == 0)
            {
                try { ui.confrontPanel.SetActive(false); } catch { }
                if (item != null && !IsEvidenceFree(item))
                    ArcLog.Warn("疑点栏未展开：这件硬件没有可用题面，暂不能对质 " + SafeId(item));
                return;
            }

            Toggle[] ordered = OrderedToggles(ui);
            if (ordered == null) return;

            Binding b = new Binding();
            b.Ui = ui; b.Item = item; b.Toggles = ordered;
            b.Count = Math.Min(names.Length, CheckCount);
            b.Active0 = new bool[CheckCount];
            b.On0 = new bool[CheckCount];
            b.Interact0 = new bool[CheckCount];
            b.Text0 = new string[CheckCount];
            b.Nav0 = new Navigation[CheckCount];
            b.Pos0 = new Vector2[CheckCount];
            b.Repositioned = false;

            for (int i = 0; i < CheckCount; i++)
            {
                Toggle t = ordered[i];
                b.Active0[i] = t.gameObject.activeSelf;
                b.On0[i] = t.isOn;
                b.Interact0[i] = t.interactable;
                b.Nav0[i] = t.navigation;
                TextMeshProUGUI tmp = LabelOf(t);
                b.Text0[i] = tmp == null ? null : tmp.text;
                try { b.Pos0[i] = ((RectTransform)t.transform).anchoredPosition; } catch { }
                // 先无回调清空（ResetAllConfrontToggle 会触发 onValueChanged，别用它）
                try { t.SetIsOnWithoutNotify(false); } catch { }
            }

            for (int i = 0; i < CheckCount; i++)
            {
                Toggle t = ordered[i];
                bool use = i < b.Count;
                try
                {
                    t.gameObject.SetActive(use);
                    t.interactable = use;
                    Navigation nav = t.navigation;
                    nav.mode = use ? Navigation.Mode.Automatic : Navigation.Mode.None;
                    t.navigation = nav;
                    if (use)
                    {
                        TextMeshProUGUI tmp = LabelOf(t);
                        if (tmp != null) tmp.text = names[i];
                    }
                }
                catch (Exception e) { ArcLog.Warn("疑点格绑定失败 i=" + i + " " + e.Message); }
            }

            // 只有真的少一格时才排版；原版面板有 LayoutGroup 时交给它自己收拢
            if (b.Count < CheckCount) b.Repositioned = ReflowIfNeeded(ordered, b.Count, b.Pos0);

            _bind = b;
            // 绑定结果落一条日志：探针/回归据此核对"这件硬件的疑点栏到底是哪五项"，
            // 不必依赖 UI 查询的可见性时序。
            ArcLog.Info("toggles " + SafeId(item) + " -> " + string.Join("|", names));
            try { ui.confrontPanel.SetActive(true); } catch { }
        }

        /// <summary>
        /// 四格模式不留空洞：先看父节点有没有 LayoutGroup（有就自动收拢，别插手），
        /// 没有就把启用的前 N 格按原五格的纵向跨度均匀摊开。
        /// </summary>
        private static bool ReflowIfNeeded(Toggle[] ordered, int count, Vector2[] pos0)
        {
            if (count <= 1 || count >= CheckCount) return false;
            try
            {
                Transform parent = ordered[0].transform.parent;
                if (parent != null)
                {
                    LayoutGroup lg = parent.GetComponent<LayoutGroup>();
                    if (lg != null) return false;
                    if (parent.GetComponent<VerticalLayoutGroup>() != null) return false;
                }
                float top = pos0[0].y;
                float bottom = pos0[CheckCount - 1].y;
                float step = (bottom - top) / (count - 1);
                for (int i = 0; i < count; i++)
                {
                    RectTransform rt = ordered[i].transform as RectTransform;
                    if (rt == null) continue;
                    Vector2 p = rt.anchoredPosition;
                    rt.anchoredPosition = new Vector2(p.x, top + step * i);
                }
                return true;
            }
            catch (Exception e)
            {
                ArcLog.Warn("疑点栏排版失败: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// 只读本次会话里**可见、可交互**的格。
        /// 同 ID 的另一件物品、被隐藏的第五格、旧 manager、已关闭的面板都不贡献选项。
        /// </summary>
        internal static bool[] PickedFromUI(InspectionUIManager ui)
        {
            bool[] picked = new bool[CheckCount];
            Binding b = _bind;
            if (b == null) return picked;
            if (ui == null || b.Ui != ui) return picked;                  // 换过 manager
            if (!IsPanelOpen(ui)) return picked;                          // 面板已关闭
            GameItem cur = null;
            try { cur = ui.currentInspectingItem; } catch { }
            if (cur == null || cur != b.Item) return picked;              // 面板上已经是别的实例
            for (int i = 0; i < CheckCount; i++)
            {
                if (i >= b.Count) continue;
                Toggle t = b.Toggles[i];
                if (t == null) continue;
                bool live = false;
                try { live = t.gameObject.activeInHierarchy && t.interactable; } catch { }
                picked[i] = live && t.isOn;
            }
            return picked;
        }

        internal static bool SessionBoundTo(InspectionUIManager ui, GameItem item)
        {
            Binding b = _bind;
            return b != null && b.Ui == ui && b.Item == item && IsPanelOpen(ui);
        }

        private static bool IsPanelOpen(InspectionUIManager ui)
        {
            try { return ui != null && ui.panel != null && ui.panel.activeInHierarchy; }
            catch { return false; }
        }

        /// <summary>
        /// 对峙对话 —— 闭环照原版 InsCigaretteHelper.CreateConfrontDialogue：
        /// 拆穿了顾客认怂并接受低价；冤枉了则扣阵营声望 + 播放失败音效。
        /// 注意：失败效果已经在 SubmitConfront 里当场结算，这里只负责对白，
        /// 不再挂 SetStartAction，避免对话被重复触发时二次扣声望。
        /// </summary>
        internal static Dialogue BuildConfrontDialogue(GameItem item, bool ok)
        {
            try
            {
                Dialogue d = new Dialogue();
                d.priority = 6;
                if (ok)
                {
                    d.SetText("CLIENT", "……好吧，被你看出来了。");
                    string[] admits = AdmitsFor(item);
                    int used = 0;
                    for (int i = 0; i < CheckCount && used < 2; i++)
                    {
                        if (!HasDefect(item, i)) continue;
                        string line = (admits != null && i < admits.Length) ? admits[i] : null;
                        if (string.IsNullOrEmpty(line)) continue;
                        d.NextDialogue().SetText("CLIENT", line);
                        used++;
                    }
                    d.NextDialogue().SetText("CLIENT", "按你说的价成交。以后有货我还会拿过来。");
                }
                else
                {
                    d.SetText("CLIENT", "你什么意思？这东西是我自己在空间站里买的，收据都还在。")
                        .NextDialogue()
                        .SetText("CLIENT", "……算了，不卖了。");
                }
                return d;
            }
            catch (Exception e) { ArcLog.Error("BuildConfrontDialogue failed", e); return null; }
        }

        // ================================================================ 对峙
        internal struct ConfrontResult
        {
            internal bool Match;        // 选择与真实缺陷完全一致（且至少一处）
            internal bool Committed;    // 揭露 + 原版 helper 都真的走完
        }

        /// <summary>
        /// **纯匹配**，零副作用：恰好选中全部真实缺陷才算对，多选少选都算错。
        /// 探针 arcconfront 反射调用的就是它，所以拿到的是"判定"，不是"已经提交过了"。
        /// </summary>
        internal static bool TryConfront(GameItem item, bool[] picked)
        {
            return MatchVerdict(item, picked);
        }

        internal static bool MatchVerdict(GameItem item, bool[] picked)
        {
            return VerdictOf(item, picked, true);
        }

        /// <summary>
        /// 自检判定：和卖家对质是**同一份**「真实缺陷 mask vs 勾选 mask」比较，只有一条不同 ——
        /// 自检不要求"至少指出一处"。真无缺陷的货，玩家可以明确提交"未勾选 = 未发现异常"，
        /// 这里绝不为了凑一次成功而假造缺陷。
        /// </summary>
        internal static bool SelfCheckVerdict(GameItem item, bool[] picked)
        {
            return VerdictOf(item, picked, false);
        }

        private static bool VerdictOf(GameItem item, bool[] picked, bool requireAnyDefect)
        {
            try
            {
                if (item == null || picked == null) return false;
                return VerdictMask(MarksOf(item), SlotCountOf(item), picked, requireAnyDefect);
            }
            catch (Exception e)
            {
                ArcLog.Error("VerdictOf failed", e);
                return false;
            }
        }

        /// <summary>本件真实的五处标记（纯数据，回归可以直接喂夹具）。</summary>
        internal static bool[] MarksOf(GameItem item)
        {
            bool[] marks = new bool[CheckCount];
            if (item == null) return marks;
            for (int i = 0; i < CheckCount; i++) marks[i] = HasDefect(item, i);
            return marks;
        }

        /// <summary>
        /// 统一判定（卖家对质与自检共用）：逐位比较真实缺陷 mask 与勾选 mask。
        /// 越界的格被勾 → 错；多选少选 → 错；requireAnyDefect 时一处都没勾也算错。
        /// </summary>
        internal static bool VerdictMask(bool[] truth, int slots, bool[] picked, bool requireAnyDefect)
        {
            if (truth == null || picked == null) return false;
            if (slots <= 0) return false;
            if (slots > truth.Length) slots = truth.Length;
            bool any = false;
            for (int i = 0; i < truth.Length; i++)
            {
                bool legal = i < slots;
                bool t = legal && truth[i];
                bool p = i < picked.Length && picked[i];
                if (!legal && p) return false;
                if (p != t) return false;
                if (t) any = true;
            }
            if (requireAnyDefect && !any) return false;
            return true;
        }

        /// <summary>
        /// 真实入口：只提交一次。错判当场走原版失败流程；判对才揭露并走原版 helper。
        /// 揭露或宿主回调抛异常时**不会**报"全成功"，只会记录降级。
        /// </summary>
        internal static ConfrontResult SubmitConfront(GameItem item, bool[] picked)
        {
            ConfrontResult r = new ConfrontResult();
            if (item == null || picked == null) return r;
            r.Match = MatchVerdict(item, picked);
            if (!r.Match)
            {
                try
                {
                    InspectionUIManager ui = InspectionUIManager.Instance;
                    if (ui != null) ui.OnConfrontFailed();
                }
                catch (Exception e) { ArcLog.Error("OnConfrontFailed 抛出异常", e); }
                ArcLog.Info("confront -> 失败（选择与实物不符） " + SafeId(item));
                return r;
            }

            bool exposed = Expose(item);
            bool host = false;
            try
            {
                InspectableHelper.OnConfrontSuccess(item);
                host = true;
            }
            catch (Exception e) { ArcLog.Error("InspectableHelper.OnConfrontSuccess 抛出异常", e); }

            r.Committed = exposed && host;
            if (r.Committed) ArcLog.Info("confront -> 成功并已结算 " + SafeId(item));
            else ArcLog.Error("confront 判定正确但结算降级（exposed=" + exposed
                              + ", hostCallback=" + host + "） " + SafeId(item));
            return r;
        }

        /// <summary>揭露目标：本件版权 + 已有真实缺陷（光盘）或物件成色（GPU/RAM）。</summary>
        internal static bool IsRevealTarget(ItemFeature f)
        {
            if (f == null || f.category == null) return false;
            return f.category.Equals(ArcDiscs.CategoryLicense)
                || f.category.Equals(ArcDiscs.CategoryDefect)
                || f.category.Equals(ArcHardware.CategoryCondition);
        }

        internal static List<ItemFeature> RevealTargets(List<ItemFeature> features)
        {
            List<ItemFeature> list = new List<ItemFeature>();
            if (features == null) return list;
            for (int i = 0; i < features.Count; i++)
            {
                if (IsRevealTarget(features[i])) list.Add(features[i]);
            }
            return list;
        }

        /// <summary>这件货有没有可揭露的真实条件（版权/缺陷/成色）；卖家对质这一侧的口径。</summary>
        internal static bool HasRevealTargets(GameItem item)
        {
            try { return RevealTargets(item == null ? null : item.itemFeatures).Count > 0; }
            catch { return false; }
        }

        /// <summary>
        /// **自检**的揭露目标（逐条形态）。自检是店主自己验自己的货，判据必须与标签打印机同一套：
        /// 只认本模组工厂**确切产出**的那几条 feature（category + identifier 双重精确命中），并要求
        /// Normale、`!isDisabled`、`useCondition`、**realCondition 可读**（自检只露真相，没有真相就没有可露的东西）：
        ///   · 版权 = CATEGORY_GAME_LICENSE + GAME_LICENSE_TAG
        ///   · 成色 = CATEGORY_HW_CONDITION + HW_CONDITION_TAG
        ///   · 缺陷 = CATEGORY_GAME_DEFECT + GAME_DEFECT_TAG_&lt;k&gt;（k 必须是本模组缺陷表里的下标），
        ///     且 realCondition 正好是这条缺陷的真相 gd_defect_k
        /// 逐条"形态对"不等于"整件可露"：唯一性 / 名录 / 私有 tag 由
        /// <see cref="SelfCheckRevealTargets(string, List{ItemFeature}, ArcLabeler.KindTags)"/> 按整件核。
        /// 卖家对质的 <see cref="IsRevealTarget"/> / <see cref="RevealTargets"/> / <see cref="Expose"/> 一个字不动。
        /// </summary>
        internal static bool IsSelfCheckRevealTarget(ItemFeature f)
        {
            if (f == null || f.category == null || string.IsNullOrEmpty(f.identifier)) return false;
            if (f.featureType != ItemFeature.FeatureType.Normale) return false;
            if (f.isDisabled) return false;
            if (!f.useCondition) return false;

            ItemCondition real = null;
            try { real = f.realCondition; } catch { return false; }
            if (real == null || string.IsNullOrEmpty(real.identifier)) return false;   // 真相缺失/异常：不写

            if (f.category.Equals(ArcDiscs.CategoryLicense))
                return string.Equals(f.identifier, ArcDiscs.FeatureLicense, StringComparison.Ordinal);
            if (f.category.Equals(ArcHardware.CategoryCondition))
                return string.Equals(f.identifier, ArcHardware.FeatureCondition, StringComparison.Ordinal);
            if (f.category.Equals(ArcDiscs.CategoryDefect))
            {
                int k;
                return TryDefectIndex(f.identifier, out k)
                    && string.Equals(real.identifier, DiscDefectConditionPrefix + k, StringComparison.Ordinal);
            }
            return false;
        }

        /// <summary>缺陷条件的公开标识前缀（与 ArcDiscs.DefectFeature 里 <c>"gd_defect_" + defect</c> 逐字一致）。</summary>
        private const string DiscDefectConditionPrefix = "gd_defect_";

        /// <summary>GAME_DEFECT_TAG_&lt;k&gt; → k；只认本模组缺陷表里的下标（0 .. DefectNames.Length-1）。</summary>
        private static bool TryDefectIndex(string identifier, out int index)
        {
            index = -1;
            if (string.IsNullOrEmpty(identifier)) return false;
            string prefix = ArcDiscs.FeatureDefect + "_";
            if (!identifier.StartsWith(prefix, StringComparison.Ordinal)) return false;
            string tail = identifier.Substring(prefix.Length);
            if (tail.Length == 0) return false;
            for (int i = 0; i < tail.Length; i++)
                if (tail[i] < '0' || tail[i] > '9') return false;
            int k;
            if (!int.TryParse(tail, out k)) return false;
            if (k < 0 || k >= ArcDiscs.DefectNames.Length) return false;
            index = k;
            return true;
        }

        /// <summary>
        /// 自检可揭露目标（纯核心，离线可逐组合断言）。
        ///
        /// **这件货**先过标签打印机那条精确门 <see cref="ArcLabeler.TargetOf(string, List{ItemFeature}, ArcLabeler.KindTags, out ItemFeature)"/>：
        /// 名录整键命中（成品盘 / GPU / RAM）+ 私有 tag 齐 + 条件 feature 唯一、启用、真相对应。
        /// 门不成立（空白盘 / 名录外 id / 缺私有 tag / 整机 / 条件重复 / 条件被禁用 / 真相缺失）→ **一条都不收**。
        /// 过了门才收：
        ///   · 那条确切的版权 / 成色 feature（就是门返回的那一个实例，`ReferenceEquals` 级精确）；
        ///   · 光盘再收本件确切工厂缺陷 feature：同 identifier 出现两次（说不清哪条是真的）就一条都不收。
        /// 换句话说：混类 feature（同 category 但 identifier 不是工厂那条）、重复 feature、别人的同型 feature
        /// 都不会被收进来。
        /// </summary>
        internal static List<ItemFeature> SelfCheckRevealTargets(string id, List<ItemFeature> features, ArcLabeler.KindTags tags)
        {
            List<ItemFeature> list = new List<ItemFeature>();
            if (features == null) return list;

            ItemFeature exact;
            ArcLabeler.LabelTarget target = ArcLabeler.TargetOf(id, features, tags, out exact);
            if (target == ArcLabeler.LabelTarget.None || exact == null) return list;
            if (!IsSelfCheckRevealTarget(exact)) return list;      // 逐条形态也必须是工厂那条
            list.Add(exact);

            if (target == ArcLabeler.LabelTarget.DiscLicense) CollectFactoryDefects(features, list);
            return list;
        }

        /// <summary>生产入口：这件真实 GameItem 自己过门（id / feature 列表 / 私有 tag 同源）。</summary>
        internal static List<ItemFeature> SelfCheckRevealTargets(GameItem item)
        {
            if (item == null) return new List<ItemFeature>();
            string id = ArcLabeler.SafeId(item);
            return SelfCheckRevealTargets(id, ArcLabeler.FeaturesOf(item), ArcLabeler.TagsOf(item, id));
        }

        /// <summary>只收确切工厂缺陷 feature；同 identifier 出现两次就不收那一条（唯一性）。</summary>
        private static void CollectFactoryDefects(List<ItemFeature> features, List<ItemFeature> into)
        {
            for (int i = 0; i < features.Count; i++)
            {
                ItemFeature f = features[i];
                if (f == null || f.category == null) continue;
                if (!f.category.Equals(ArcDiscs.CategoryDefect)) continue;
                if (!IsSelfCheckRevealTarget(f)) continue;
                if (CountSameIdentifier(features, f.category, f.identifier) != 1) continue;
                into.Add(f);
            }
        }

        private static int CountSameIdentifier(List<ItemFeature> features, string category, string identifier)
        {
            int n = 0;
            for (int i = 0; i < features.Count; i++)
            {
                ItemFeature f = features[i];
                if (f == null || f.category == null) continue;
                if (!f.category.Equals(category)) continue;
                if (!string.Equals(f.identifier, identifier, StringComparison.Ordinal)) continue;
                n++;
            }
            return n;
        }

        internal static bool HasSelfCheckRevealTargets(string id, List<ItemFeature> features, ArcLabeler.KindTags tags)
        {
            return SelfCheckRevealTargets(id, features, tags).Count > 0;
        }

        /// <summary>这件货有没有可揭露的真实条件（自检资格用；**不是** Category 命中就算）。</summary>
        internal static bool HasSelfCheckRevealTargets(GameItem item)
        {
            return SelfCheckRevealTargets(item).Count > 0;
        }

        /// <summary>
        /// 自检揭露：只把目标 feature 切到「已揭露」。
        /// 刻意**不**动 fakeCondition / realCondition 这两个对象（保留伪装对象与真相对象），
        /// 也不碰 modValue、物品 id、缺陷标记、磨损与整备状态。
        /// </summary>
        internal static int RevealSelfCheckFeatures(string id, List<ItemFeature> features, ArcLabeler.KindTags tags)
        {
            int n = 0;
            List<ItemFeature> targets = SelfCheckRevealTargets(id, features, tags);
            for (int i = 0; i < targets.Count; i++)
            {
                ItemFeature f = targets[i];
                try
                {
                    if (f.IsExposed()) continue;
                    f.SetExposed(true);
                    n++;
                }
                catch (Exception e) { ArcLog.Warn("selfcheck reveal failed: " + e.Message); }
            }
            return n;
        }

        internal static int RevealForSelfCheck(GameItem item)
        {
            if (item == null) return 0;
            try
            {
                string id = ArcLabeler.SafeId(item);
                return RevealSelfCheckFeatures(id, ArcLabeler.FeaturesOf(item), ArcLabeler.TagsOf(item, id));
            }
            catch (Exception e) { ArcLog.Error("RevealForSelfCheck failed", e); return 0; }
        }

        /// <summary>揭露成色/真伪类条件词条；有任何一条没揭开就返回 false。</summary>
        internal static bool Expose(GameItem item)
        {
            if (item == null) return false;
            bool all = true;
            try
            {
                List<ItemFeature> list = item.itemFeatures;
                if (list == null) return false;
                List<ItemFeature> targets = RevealTargets(list);
                for (int i = 0; i < targets.Count; i++)
                {
                    ItemFeature f = targets[i];
                    try
                    {
                        if (!f.IsExposed()) f.ExposeFeature(false, false);
                        if (!f.IsExposed()) all = false;
                    }
                    catch (Exception inner)
                    {
                        all = false;
                        ArcLog.Warn("ExposeFeature failed: " + inner.Message);
                    }
                }
            }
            catch (Exception e) { ArcLog.Error("Expose failed", e); return false; }
            return all;
        }

        // ================================================================ 自检（店主验自己的货）
        /// <summary>
        /// 所有权三态：true = 确属玩家；false = 确不属玩家；null = **读不到**。
        /// 自检这条路不把"读不到"当"拥有"（011 的 IsOwned 曾在异常时默认 true）。
        /// </summary>
        internal static bool? OwnershipOf(GameItem item)
        {
            if (item == null) return null;
            try { return GeneralHelper.IsItemOwned(item); } catch { return null; }
        }

        /// <summary>保守版：只有**读到且为真**才算自有；读失败 → 不拥有。用于卖家/自检分流与标题。</summary>
        internal static bool IsOwned(GameItem item)
        {
            bool? owned = OwnershipOf(item);
            return owned.HasValue && owned.Value;
        }

        /// <summary>物件锁（LOCKED_TAG）；读不到按"锁着"处理。</summary>
        internal static bool ItemLocked(GameItem item)
        {
            if (item == null) return true;
            try { return GeneralHelper.IsItemLocked(item); } catch { return true; }
        }

        /// <summary>原版交易锁（<c>InspectionUIManager.IsConfrontLocked</c> → NegociationUIManager.IsTradeLocked）；读不到按"锁着"处理。</summary>
        internal static bool TradeLocked()
        {
            try { return InspectionUIManager.IsConfrontLocked(); } catch { return true; }
        }

        /// <summary>
        /// 自检**写盘前**的纯判定（离线可逐组合断言）：同一个实例 + 会话绑在这件上 + 确属玩家 +
        /// 物件未锁 + 交易未锁。任何一项不成立都不写；"读不到"在调用方已折算成 false / true 传进来，
        /// 所以这里不需要再判"未知"。
        /// </summary>
        internal static bool SelfCheckAllowed(bool sameInstance, bool sessionBound, bool owned, bool itemLocked, bool tradeLocked)
        {
            if (!sameInstance) return false;     // 面板上已经不是这件实例（换货）
            if (!sessionBound) return false;     // 会话没绑在这件 / 面板已关 / 换过 manager
            if (!owned) return false;            // 不归玩家（含"所有权读不到"）
            if (itemLocked) return false;        // 物件锁
            if (tradeLocked) return false;       // 原版交易锁
            return true;
        }

        /// <summary>
        /// 这件货能不能自检：本件必须过标签打印机那条**精确门**（成品盘 / GPU / RAM：名录整键 +
        /// 私有 tag + 唯一启用且真相对应的条件），并且（硬件）有可用题面。空白盘、名录外 id、
        /// 认不出的型号、条件重复/被禁用的货一律不能自检。
        ///
        /// 注意口径变化：整机（console）在 011 之前靠"ArcHardware.IsHardware + 有 HW_CONDITION"就能进自检，
        /// 现在与标签打印机同一口径 —— 整机不进这个专类，因此**不给自检**（保守方向：宁可不露，不乱露）。
        /// </summary>
        internal static bool SelfCheckEligible(GameItem item)
        {
            if (item == null) return false;
            try
            {
                if (IsEvidenceFree(item)) return false;
                if (ArcHardware.IsHardware(item) && !HasHardwareSheet(item)) return false;
                return HasSelfCheckRevealTargets(item);     // 精确门在这里面
            }
            catch { return false; }
        }

        /// <summary>
        /// 自检提交：店主拿放大镜验自己店里的货，玩家显式按了确认才算一次提交。
        ///
        /// 判据与卖家对质**同一份实例、同一份 mask**，并且在**写盘前**重核宿主状态：
        ///   · 宿主现在正检查的实例（ui.currentInspectingItem，public 字段直接读）必须就是这一件；
        ///   · 会话必须已绑在这件实例上（同一台 UI + 面板开着 + 同一件）；
        ///   · 所有权：读到 true 才算（读不到 = 不拥有，不推定）；
        ///   · 物件锁（LOCKED_TAG）、原版交易锁（IsConfrontLocked）都必须为假；
        ///   · 判定仍按这件货自己的真实缺陷 mask（诊断日志会记下 picked / truth / slots）。
        /// 只有勾选与真实缺陷完全一致（真无缺陷则允许全不勾）才揭露；
        /// 揭露 = 只把本件版权/成色 + 已有确切工厂缺陷（光盘）切到"已揭露"，保留伪装对象，
        /// 不造假缺陷、不改真实条件、不覆写 fakeCondition / realCondition。
        /// 错勾 / 过期 / 换件 / 无权 / 已锁 / 交易锁 / 空白 / 外来 / 缺条件 / 不识别：一律不改数据，
        /// 也不扣卖家声誉、不给折扣（这条路径完全不碰原版卖家结算）。
        ///
        /// 返回 false 表示"这次点击已经由自检处理完"——调用方据此**不再**落回原版卖家分支。
        /// </summary>
        internal static bool SelfCheckFromUI(InspectionUIManager ui, GameItem item)
        {
            try
            {
                if (ui == null || item == null)
                {
                    CloseQuietly(ui);
                    return false;
                }

                // 1) 宿主**实际正在检查**的实例必须就是这一件（public 字段，直接读，不反射）
                GameItem inspecting = null;
                try { inspecting = ui.currentInspectingItem; } catch { }
                bool sameInstance = inspecting != null && ReferenceEquals(inspecting, item);

                // 2) 会话绑在这件实例上
                bool sessionBound = SessionBoundTo(ui, item);

                // 3) 所有权（读不到不推定拥有）/ 物件锁 / 原交易锁
                bool owned = IsOwned(item);
                bool itemLocked = ItemLocked(item);
                bool tradeLocked = TradeLocked();

                if (!SelfCheckAllowed(sameInstance, sessionBound, owned, itemLocked, tradeLocked))
                {
                    ArcLog.Info("selfcheck skipped: 实例/会话/所有权/物件锁/交易锁未通过（same=" + sameInstance
                                + " session=" + sessionBound + " owned=" + owned
                                + " itemLocked=" + itemLocked + " tradeLocked=" + tradeLocked + "） " + SafeId(item));
                    CloseQuietly(ui);
                    return false;
                }

                if (!SelfCheckEligible(item))
                {
                    ArcLog.Info("selfcheck skipped: 这件货没有可揭露的真实条件 / 没有可用题面 " + SafeId(item));
                    CloseQuietly(ui);
                    return false;
                }

                bool[] picked = PickedFromUI(ui);
                bool ok = SelfCheckVerdict(item, picked);
                // 诊断：把这件的勾选 / 真实 mask / 有效格数落一条日志，判定不符时也能复盘这到底是哪一件
                ArcLog.Info("selfcheck diag " + SafeId(item) + " picked=" + MaskString(picked)
                            + " truth=" + MaskString(MarksOf(item)) + " slots=" + SlotCountOf(item) + " ok=" + ok);
                if (!ok)
                {
                    ArcLog.Info("selfcheck -> 未通过（勾选与实物不符），未做任何改动 " + SafeId(item));
                    CloseQuietly(ui);
                    return false;
                }

                int revealed = RevealForSelfCheck(item);
                ArcLog.Info("selfcheck -> 已揭露 " + revealed + " 条真实条件 " + SafeId(item));

                // 界面/音效失败不阻断：真实条件在上面已经切完了。
                try { NegociationUIManager.Instance.RefreshUI(); }
                catch (Exception e) { ArcLog.Warn("selfcheck refresh failed: " + e.Message); }

                CloseQuietly(ui);
                return false;
            }
            catch (Exception e)
            {
                ArcLog.Error("selfcheck failed", e);
                CloseQuietly(ui);
                return false;
            }
        }

        /// <summary>mask → "10100"（诊断日志用，只读）。</summary>
        internal static string MaskString(bool[] mask)
        {
            if (mask == null) return "<null>";
            char[] buf = new char[mask.Length];
            for (int i = 0; i < mask.Length; i++) buf[i] = mask[i] ? '1' : '0';
            return new string(buf);
        }

        private static void CloseQuietly(InspectionUIManager ui)
        {
            try { if (ui != null) ui.CloseUI(); }
            catch (Exception e) { ArcLog.Warn("selfcheck CloseUI failed: " + e.Message); }
        }
    }

    // ==================================================================== patches
    [HarmonyPatch(typeof(InspectionUIManager), "OnInspectItem")]
    internal static class ArcInspectPatch_OnInspectItem
    {
        private static void Postfix(InspectionUIManager __instance, GameItem gameItem)
        {
            try { ArcAppraisalPane.Ensure(__instance); }
            catch (Exception e) { ArcLog.Warn("appraisal pane ensure failed: " + e.Message); }
            try { ArcInspect.Show(gameItem); }
            catch (Exception e) { ArcLog.Error("OnInspectItem postfix failed", e); }
        }
    }

    [HarmonyPatch(typeof(InspectionUIManager), "CloseUI")]
    internal static class ArcInspectPatch_CloseUI
    {
        private static void Postfix()
        {
            try { ArcInspect.Hide(); } catch (Exception e) { ArcLog.Error("CloseUI postfix failed", e); }
        }
    }

    [HarmonyPatch(typeof(InspectionUIManager), "ResetUI")]
    internal static class ArcInspectPatch_ResetUI
    {
        private static void Prefix()
        {
            try { ArcInspect.Hide(); } catch { }
        }
    }

    /// <summary>
    /// 对质按钮的入口。**只**在 Prefix 里分流，从不改原生交互本身。
    ///
    /// 原生 `InspectionUIManager.OnConfront`（共享 reference/Assembly-CSharp 第 323–328 行）在
    /// **方法体内**第一句就拒绝「一处都没勾」：
    ///   <c>if (IsConfrontLocked() || PlayerStore.Instance.currentClientInstance == null
    ///        || currentInspectingItem == null || !IsAtLeastOneIssueSelected()) return;</c>
    /// 但 Harmony 的 Prefix 在这句之前执行，所以零勾选时的点击（如果按钮本身可点）会先到我们这里。
    ///
    /// 由此推出两条边界，本批**刻意不改**原生交互：
    ///   1. 自检允许「一处都没勾」提交（真无缺陷时这是玩家的明确结论），前提是 Prefix 真的收到了这次点击；
    ///   2. 零勾选时确认按钮究竟可不可点，取决于实装 prefab 上 Button.interactable / Toggle 绑定，
    ///      **离线无法断言，仍须真机 Unity 确认**。这里不猜、不为了绕开它去改原版按钮或
    ///      IsAtLeastOneIssueSelected，也不拿一个等价的隐蔽调用替掉任何检测。
    /// </summary>
    [HarmonyPatch(typeof(InspectionUIManager), "OnConfront")]
    internal static class ArcInspectPatch_OnConfront
    {
        private static bool Prefix()
        {
            try
            {
                InspectionUIManager ui = InspectionUIManager.Instance;
                if (ui == null) return true;

                // 以宿主正在检视的实例为准，不再相信一个可能已经过期的静态 Current
                GameItem item = null;
                try { item = ui.currentInspectingItem; } catch { }
                if (item == null) item = ArcInspect.Current;
                if (item == null) return true;
                if (!ArcDiscs.IsDisc(item) && !ArcHardware.IsHardware(item)) return true;

                // 交易已经锁定时原版自己会直接 return，交给它最稳
                if (InspectionUIManager.IsConfrontLocked()) return true;

                // 自己店里的货：在卖家流程**之前**分流到自检，且永不回落到卖家分支。
                // （原版这里会直接把面板关掉，等于店主自己没法验自己的货。）
                // 所有权三态：读到 true → 自检；读到 false → 卖家分支（原版语义）；
                // **读不到 → 两条路都不进**（"未知"不是"可以写"，也不推定拥有）。
                bool? owned = ArcInspect.OwnershipOf(item);
                if (!owned.HasValue)
                {
                    ArcLog.Warn("confront skipped: 所有权读不到，既不进自检也不进卖家结算，不写任何东西 " + item.identifier);
                    ui.CloseUI();
                    return false;
                }
                if (owned.Value)
                {
                    return ArcInspect.SelfCheckFromUI(ui, item);
                }

                // 没有顾客在场就没有"对质"的对象。这一步必须在提交之前，
                // 否则玩家独自一人也能把物品永久标成"已揭穿"，等于免费鉴定。
                bool hasClient = false;
                try
                {
                    hasClient = PlayerStore.Instance != null
                             && PlayerStore.Instance.currentClientInstance != null;
                }
                catch { }
                if (!hasClient)
                {
                    ArcLog.Info("confront skipped: no client present");
                    ui.CloseUI();
                    return false;
                }

                // 空白盘没有真伪可言
                if (ArcInspect.IsEvidenceFree(item))
                {
                    ArcLog.Info("confront skipped: blank disc has no authenticity layer");
                    ui.CloseUI();
                    return false;
                }

                // 认不出的硬件型号（缺题面/缺资源）：保留原数据，明确不能对质
                if (ArcHardware.IsHardware(item) && !ArcInspect.HasHardwareSheet(item))
                {
                    ArcLog.Warn("confront skipped: 这件硬件没有可用题面 " + item.identifier);
                    ui.CloseUI();
                    return false;
                }

                // 走到这里的一定是「别人的货」：所有权在上面已经分流给自检，
                // 卖家对质这条原版路径保持原样（不在这里再判一次所有权）。
                // 已经揭穿过一次的，不再重进流程
                bool confronted = false;
                try { confronted = item.IsTag("ALREADY_CONFRONTED_TAG"); } catch { }
                if (confronted)
                {
                    ArcLog.Info("confront skipped: already confronted");
                    ui.CloseUI();
                    return false;
                }

                // 会话必须绑在这件实例上；万一没绑上，就按这件实例重铺一遍疑点栏
                if (!ArcInspect.SessionBoundTo(ui, item))
                {
                    ArcLog.Warn("confront: 会话与当前实例不一致，重新绑定 " + item.identifier);
                    ArcInspect.Show(item);
                }

                // 一处疑点都没勾 = 没有指控。原版这时也会直接 return；
                // 若不拦，就会被当成"冤枉好人"扣阵营声望，等于白白挨罚。
                bool[] picked = ArcInspect.PickedFromUI(ui);
                bool anyPicked = false;
                for (int i = 0; i < picked.Length; i++)
                    if (picked[i]) { anyPicked = true; break; }
                if (!anyPicked)
                {
                    ArcLog.Info("confront skipped: no issue selected");
                    ui.CloseUI();
                    return false;
                }

                ArcInspect.ConfrontResult r = ArcInspect.SubmitConfront(item, picked);

                Dialogue d = ArcInspect.BuildConfrontDialogue(item, r.Match);
                if (d != null)
                {
                    try { DialogUIManager.Instance.StartDialogue(d); }
                    catch (Exception de) { ArcLog.Warn("StartDialogue failed: " + de.Message); ui.CloseUI(); }
                }
                else ui.CloseUI();
                return false;
            }
            catch (Exception e)
            {
                ArcLog.Error("OnConfront prefix failed", e);
                return true;
            }
        }
    }
}
