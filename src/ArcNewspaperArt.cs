using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 报纸事件配图（对标 Better Newspapers 视觉风格与排版兼容）：
    ///   · 配图资产：512×512（128×128 像素网格，9 色复古泛黄油墨 + 2×2 半色调网点）+ 40×40 九宫格相框；
    ///   · 零外部依赖：完全只用 ModLoader 加载的 mod.Textures 与原版 NewsUIManager.allElements（零反射、零能力）；
    ///   · 双模式兼容：未装 Better Newspapers 时在原版报纸正文下居中贴图；已装 Better Newspapers 时
    ///     在 Priority=-1（其 AfterPopulate 之后）补图，自动避让同页其他栏目标题与页脚，不叠加不挡字。
    /// </summary>
    internal static class ArcNewspaperArt
    {
        private const string FrameKey = "arc_news_frame";
        private const int InsetPixels = 6;
        private const float MinPhotoSize = 60f;
        private const float MaxPhotoSize = 320f;

        private static Sprite _frameSprite;
        private static readonly Dictionary<NewsUIElement, PhotoSlot> Slots = new Dictionary<NewsUIElement, PhotoSlot>();
        private static readonly Dictionary<string, string> ArtByEvent = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { ArcMarket.IdWeekly, "arc_news_weekly" },
            { ArcMarket.IdPga, "arc_news_pga" },
            { ArcMarket.IdGlut, "arc_news_glut" },
            { ArcMarket.IdNewsLeak, "arc_news_leak" },
            { ArcMarket.IdNewsRelease, "arc_news_release" },
        };

        private sealed class PhotoSlot
        {
            internal RectTransform Frame;
            internal Image Border;
            internal RawImage Photo;
        }

        /// <summary>注册扩展事件的报纸复古插图（eventId → Textures/ 下的贴图名）。</summary>
        internal static void Register(string eventId, string textureKey)
        {
            if (string.IsNullOrEmpty(eventId) || string.IsNullOrEmpty(textureKey)) return;
            ArtByEvent[eventId] = textureKey;
        }

        internal static string TextureKeyFor(string eventId)
        {
            if (string.IsNullOrEmpty(eventId)) return null;
            string key;
            return ArtByEvent.TryGetValue(eventId, out key) ? key : null;
        }

        internal static void Clear()
        {
            foreach (KeyValuePair<NewsUIElement, PhotoSlot> kv in Slots)
            {
                if (kv.Value != null && kv.Value.Frame != null && !ArcHost.IsDestroyedUnity(kv.Value.Frame))
                    UnityEngine.Object.Destroy(kv.Value.Frame.gameObject);
            }
            Slots.Clear();
            if (_frameSprite != null && !ArcHost.IsDestroyedUnity(_frameSprite))
                UnityEngine.Object.Destroy(_frameSprite);
            _frameSprite = null;
        }

        internal static void HideAll()
        {
            foreach (KeyValuePair<NewsUIElement, PhotoSlot> kv in Slots)
            {
                if (kv.Value != null && kv.Value.Frame != null && !ArcHost.IsDestroyedUnity(kv.Value.Frame))
                    kv.Value.Frame.gameObject.SetActive(false);
            }
        }

        internal static void Apply(NewsUIManager mgr)
        {
            if (mgr == null) return;

            LoadedMod mod = ArcAssets.Own();
            if (mod == null || mod.Textures == null) return;

            List<NewsUIElement> active = CollectActiveElements(mgr);
            if (active.Count == 0) return;

            Canvas.ForceUpdateCanvases();
            RectTransform panel = mgr.layout1 != null ? mgr.layout1.transform.parent as RectTransform : null;

            for (int i = 0; i < active.Count; i++)
            {
                NewsUIElement el = active[i];
                string key = TextureKeyFor(el.savedStoreEvent.identifier);
                if (string.IsNullOrEmpty(key)) continue;

                Texture2D tex = GetNewsTexture(mod, key);
                if (tex == null) continue;

                RectTransform textRt = el.textContent.rectTransform;
                // 若已有其它模组放置激活状态的印刷图，不重复叠加
                Transform existing = textRt.Find("Printed photograph");
                if (existing != null && existing.gameObject.activeSelf) continue;

                Rect frameRect;
                if (!TryComputeFrameRect(el, panel, active, out frameRect)) continue;

                ShowPhoto(el, tex, frameRect);
            }
        }

        private static List<NewsUIElement> CollectActiveElements(NewsUIManager mgr)
        {
            List<NewsUIElement> active = new List<NewsUIElement>();
            HashSet<NewsUIElement> seen = new HashSet<NewsUIElement>();
            AddActiveFrom(mgr.layout1Elements, active, seen);
            AddActiveFrom(mgr.layout2Elements, active, seen);
            AddActiveFrom(mgr.layout3Elements, active, seen);
            AddActiveFrom(mgr.layout4Elements, active, seen);
            AddActiveFrom(mgr.allElements, active, seen);
            return active;
        }

        private static void AddActiveFrom(List<NewsUIElement> list, List<NewsUIElement> dst, HashSet<NewsUIElement> seen)
        {
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                NewsUIElement el = list[i];
                if (el != null && seen.Add(el) && el.gameObject.activeInHierarchy
                    && el.savedStoreEvent != null && el.textContent != null)
                    dst.Add(el);
            }
        }

        private static Texture2D GetNewsTexture(LoadedMod mod, string key)
        {
            Texture2D tex;
            if (!mod.Textures.TryGetValue(key, out tex) || tex == null) return null;
            if (tex.filterMode != FilterMode.Point) tex.filterMode = FilterMode.Point;
            if (tex.mipmapCount > 1 && tex.mipMapBias > -2.5f) tex.mipMapBias = -3f;
            return tex;
        }

        private static Sprite GetFrameSprite(LoadedMod mod)
        {
            if (_frameSprite != null && !ArcHost.IsDestroyedUnity(_frameSprite)) return _frameSprite;
            Texture2D frameTex;
            if (!mod.Textures.TryGetValue(FrameKey, out frameTex) || frameTex == null) return null;
            frameTex.filterMode = FilterMode.Point;
            _frameSprite = Sprite.Create(
                frameTex,
                new Rect(0f, 0f, frameTex.width, frameTex.height),
                new Vector2(0.5f, 0.5f),
                100f,
                0u,
                SpriteMeshType.FullRect,
                new Vector4(14f, 14f, 14f, 14f));
            return _frameSprite;
        }

        private static bool TryComputeFrameRect(NewsUIElement el, RectTransform panel, List<NewsUIElement> active, out Rect frameRect)
        {
            frameRect = default(Rect);
            TextMeshProUGUI tmp = el.textContent;
            tmp.ForceMeshUpdate(true, true);

            RectTransform rt = tmp.rectTransform;
            Rect rect = rt.rect;
            Vector4 margin = tmp.margin;

            float textBottom = rect.yMax - margin.y;
            TMP_TextInfo info = tmp.textInfo;
            for (int i = 0; i < info.lineCount; i++)
            {
                if (info.lineInfo[i].characterCount > 0)
                    textBottom = Mathf.Min(textBottom, info.lineInfo[i].descender);
            }

            float top = textBottom - 10f;
            float left = rect.xMin + margin.x + 3f;
            float right = rect.xMax - margin.z - 3f;

            // 判断是否处于 Better Newspapers 重排环境：它会把无图栏目的 textContent 高度紧缩到文字底部，
            // 此时实际可用底部是页面底界（避开页脚）和同栏下方标题/栏目块，而非 rect.yMin。
            bool hasReLayout = panel != null && (panel.Find("Newspaper footer") != null
                || panel.Find("Newspaper page navigation") != null
                || panel.Find("柜台笑谈") != null
                || panel.Find("街头剪贴") != null);

            float bottom = hasReLayout ? float.NegativeInfinity : (rect.yMin + margin.w + 4f);

            // 避让面板底部与翻页脚区
            if (panel != null)
            {
                Transform footer = panel.Find("Newspaper footer");
                Transform nav = panel.Find("Newspaper page navigation");
                bool hasFooter = (footer != null && footer.gameObject.activeSelf)
                    || (nav != null && nav.gameObject.activeSelf);
                float clearance = hasFooter ? 96f : 24f;
                float panelBottomLocal = rt.InverseTransformPoint(
                    panel.TransformPoint(new Vector3(0f, panel.rect.yMin + clearance, 0f))).y;
                bottom = Mathf.Max(bottom, panelBottomLocal);

                // 避让 Better Newspapers 的「柜台笑谈 / 街头剪贴 / Column rule」
                for (int c = 0; c < panel.childCount; c++)
                {
                    Transform ch = panel.GetChild(c);
                    if (ch == null || !ch.gameObject.activeSelf) continue;
                    string cname = ch.name;
                    if (cname != "柜台笑谈" && cname != "街头剪贴" && cname != "Column rule") continue;
                    RectTransform crt = ch as RectTransform;
                    if (crt == null) continue;
                    Rect cr = crt.rect;
                    Vector3 tl = rt.InverseTransformPoint(crt.TransformPoint(new Vector3(cr.xMin, cr.yMax, 0f)));
                    Vector3 tr = rt.InverseTransformPoint(crt.TransformPoint(new Vector3(cr.xMax, cr.yMax, 0f)));
                    if (tl.y < top && Mathf.Min(right, tr.x) - Mathf.Max(left, tl.x) > 15f)
                        bottom = Mathf.Max(bottom, tl.y + 8f);
                }
            }

            // 避让同页下方其它条目的标题
            for (int j = 0; j < active.Count; j++)
            {
                NewsUIElement other = active[j];
                if (other == el || other.title == null) continue;
                RectTransform ort = other.title.rectTransform;
                Rect or = ort.rect;
                Vector3 tl = rt.InverseTransformPoint(ort.TransformPoint(new Vector3(or.xMin, or.yMax, 0f)));
                Vector3 tr = rt.InverseTransformPoint(ort.TransformPoint(new Vector3(or.xMax, or.yMax, 0f)));
                if (tl.y < top && Mathf.Min(right, tr.x) - Mathf.Max(left, tl.x) > 15f)
                    bottom = Mathf.Max(bottom, tl.y + 8f);
            }

            float availW = right - left;
            float availH = top - bottom;
            if (availW < MinPhotoSize || availH < MinPhotoSize) return false;

            float height = Mathf.Floor(Mathf.Min(availH, MaxPhotoSize));
            float width = Mathf.Floor(Mathf.Min(availW, (height - InsetPixels * 2f) * 1.5f + InsetPixels * 2f, MaxPhotoSize * 1.5f));
            float cx = (left + right) * 0.5f;
            frameRect = Rect.MinMaxRect(cx - width * 0.5f, top - height, cx + width * 0.5f, top);
            return true;
        }

        private static void ShowPhoto(NewsUIElement el, Texture2D tex, Rect frameRect)
        {
            RectTransform parent = el.textContent.rectTransform;
            PhotoSlot slot;
            if (!Slots.TryGetValue(el, out slot) || slot == null || slot.Frame == null || ArcHost.IsDestroyedUnity(slot.Frame))
            {
                slot = CreateSlot(parent);
                Slots[el] = slot;
            }
            if (slot.Frame.parent != parent) slot.Frame.SetParent(parent, false);

            slot.Frame.anchorMin = slot.Frame.anchorMax = parent.pivot;
            slot.Frame.pivot = new Vector2(0.5f, 1f);
            slot.Frame.anchoredPosition = new Vector2(Mathf.Round(frameRect.center.x), Mathf.Floor(frameRect.yMax));
            slot.Frame.sizeDelta = new Vector2(Mathf.Floor(frameRect.width), Mathf.Floor(frameRect.height));

            LoadedMod mod = ArcAssets.Own();
            Sprite frameSprite = mod != null ? GetFrameSprite(mod) : null;
            if (frameSprite != null)
            {
                slot.Border.sprite = frameSprite;
                slot.Border.type = Image.Type.Sliced;
                slot.Border.color = Color.white;
            }
            else
            {
                slot.Border.sprite = null;
                slot.Border.color = new Color32(56, 54, 49, 255);
            }

            slot.Photo.texture = tex;
            // 刚改完 Frame.sizeDelta 时子物体 Photo 的 rect 尚未重算（首开为 0x0），直接用已知画框尺寸算比例防首帧拉伸
            float w = Mathf.Max(1f, Mathf.Floor(frameRect.width) - InsetPixels * 2f);
            float h = Mathf.Max(1f, Mathf.Floor(frameRect.height) - InsetPixels * 2f);
            slot.Photo.uvRect = CenterCrop(tex.width, tex.height, w / h);
            slot.Frame.gameObject.SetActive(true);
        }

        private static PhotoSlot CreateSlot(RectTransform parent)
        {
            GameObject frameGo = new GameObject("ArcNewsPhoto", typeof(RectTransform), typeof(Image));
            RectTransform frameRt = frameGo.GetComponent<RectTransform>();
            frameRt.SetParent(parent, false);

            Image border = frameGo.GetComponent<Image>();
            border.raycastTarget = false;

            GameObject imgGo = new GameObject("Photo", typeof(RectTransform), typeof(RawImage));
            RectTransform imgRt = imgGo.GetComponent<RectTransform>();
            imgRt.SetParent(frameRt, false);
            imgRt.anchorMin = Vector2.zero;
            imgRt.anchorMax = Vector2.one;
            imgRt.offsetMin = new Vector2(InsetPixels, InsetPixels);
            imgRt.offsetMax = new Vector2(-InsetPixels, -InsetPixels);

            RawImage photo = imgGo.GetComponent<RawImage>();
            photo.raycastTarget = false;

            return new PhotoSlot { Frame = frameRt, Border = border, Photo = photo };
        }

        private static Rect CenterCrop(int texW, int texH, float targetAspect)
        {
            if (texW <= 0 || texH <= 0 || targetAspect <= 0f) return new Rect(0f, 0f, 1f, 1f);
            float texAspect = (float)texW / texH;
            if (Mathf.Abs(texAspect - targetAspect) < 0.01f) return new Rect(0f, 0f, 1f, 1f);
            if (texAspect > targetAspect)
            {
                float uw = targetAspect / texAspect;
                return new Rect((1f - uw) * 0.5f, 0f, uw, 1f);
            }
            float vh = texAspect / targetAspect;
            return new Rect(0f, (1f - vh) * 0.5f, 1f, vh);
        }
    }

    [HarmonyPatch(typeof(NewsUIManager), "PopulateUI", new Type[0])]
    internal static class ArcNewspaperArtPopulatePatch
    {
        private static void Prefix()
        {
            try { ArcNewspaperArt.HideAll(); }
            catch (Exception e) { ArcLog.Error("newspaper art hide failed", e); }
        }

        // ModLoader 为模组分配的 Harmony ID 为 "mod." + manifest.ID，
        // 故必须写 "mod.local.newspaper.illustrations" 才能确保在 Better Newspapers 重排完成后执行。
        [HarmonyAfter("mod.local.newspaper.illustrations")]
        [HarmonyPriority(Priority.Last)]
        private static void Postfix(NewsUIManager __instance)
        {
            try { ArcNewspaperArt.Apply(__instance); }
            catch (Exception e) { ArcLog.Error("newspaper art apply failed", e); }
        }
    }
}
