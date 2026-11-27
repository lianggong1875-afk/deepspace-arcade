using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 刻录机运行动画（对标 Vanilla Machine Animations 架构）：
    ///   · 美术资源：单张 8 列网格雪碧图 <c>Textures/Items/arc_burner_running__frames.png</c>（384×48，8 帧 48×48）；
    ///   · 追踪方式：Postfix 挂 <c>GameItemElement.ValidateSelectLocked</c>，只追踪真实渲染的刻录机元素，不扫全店；
    ///   · 零存档污染：仅操作实体/拖拽 <c>Image.sprite</c> 并暂存 <c>alphaHitTestMinimumThreshold</c>，绝不修改 <c>GameItem.spritePath</c>；
    ///   · 运行条件（150ms 节流 + 插拔槽位即时失效）：
    ///       1) 无坏机/故障标签（<c>BROKEN_MACHINE_TAG</c> / <c>ARC_BURN_FAULT</c>）；
    ///       2) 供电充足（<c>MachineHelper.CanPower</c>，电池存在且电量 ≥ 单晚功耗）—— 拿走电池立刻停，装回立刻恢复；
    ///       3) 正在过夜刻录（<c>STATE_WORKING</c>）或白天已配齐电池+芯片+空白盘准备刻录（<c>STATE_READY</c> 可开工）。
    /// </summary>
    internal static class ArcBurnerAnim
    {
        private const string SheetKey = "arc_burner_running__frames";
        private const int Columns = 8;
        private const int FrameWidth = 48;
        private const int FrameHeight = 48;
        private const int StateCheckIntervalMs = 150;

        private static readonly int[] FrameDelaysMs = { 120, 120, 120, 120, 120, 120, 120, 120 };
        private static readonly int[] FrameEnds;
        private static readonly int TotalDurationMs;

        static ArcBurnerAnim()
        {
            FrameEnds = new int[FrameDelaysMs.Length];
            int acc = 0;
            for (int i = 0; i < FrameDelaysMs.Length; i++)
            {
                acc += FrameDelaysMs[i];
                FrameEnds[i] = acc;
            }
            TotalDurationMs = acc;
        }

        private sealed class DisplaySlot
        {
            private Image _image;
            private Sprite _originalSprite;
            private Sprite _lastFrame;
            private float _originalHitThreshold;
            private bool _showing;

            internal void Show(Image target, Sprite frame)
            {
                if (target == null || frame == null) { Restore(null); return; }
                if (_image != target)
                {
                    Release();
                    _image = target;
                }
                if (!_showing || _image.sprite != _lastFrame)
                    _originalSprite = _image.sprite;
                if (!_showing)
                {
                    _originalHitThreshold = _image.alphaHitTestMinimumThreshold;
                    _showing = true;
                }
                _image.alphaHitTestMinimumThreshold = 0f;
                if (_image.sprite != frame) _image.sprite = frame;
                _lastFrame = frame;
            }

            internal void Restore(Sprite currentNative)
            {
                if (!_showing) return;
                if (_image != null)
                {
                    if (_image.sprite == _lastFrame)
                    {
                        Sprite back = currentNative != null ? currentNative : _originalSprite;
                        if (_image.sprite != back) _image.sprite = back;
                    }
                    if (_image.alphaHitTestMinimumThreshold == 0f)
                        _image.alphaHitTestMinimumThreshold = _originalHitThreshold;
                }
                _showing = false;
                _lastFrame = null;
            }

            internal void Release()
            {
                Restore(null);
                _image = null;
                _originalSprite = null;
                _lastFrame = null;
            }
        }

        private sealed class BurnerView
        {
            internal string SpriteName;
            internal Sprite Vanilla;
            internal Sprite PreviousVanilla;
            internal Sprite[] Frames;
            internal Vector2 Pivot;
            internal float PixelsPerUnit;
            internal readonly DisplaySlot RealDisplay = new DisplaySlot();
            internal readonly DisplaySlot DragDisplay = new DisplaySlot();
            internal long AnimationStartedMs = -1L;
            internal long NextStateCheckMs;
            internal bool Active;
        }

        private static readonly Dictionary<GameItemElement, BurnerView> Views = new Dictionary<GameItemElement, BurnerView>();
        private static readonly List<GameItemElement> RemovedViews = new List<GameItemElement>();
        private static readonly Dictionary<(Vector2 Pivot, float Ppu), Sprite[]> ClipCache = new Dictionary<(Vector2, float), Sprite[]>();
        private static readonly HashSet<Sprite> OwnedFrames = new HashSet<Sprite>();

        private static long NowMs => (long)(Time.unscaledTimeAsDouble * 1000.0);

        internal static void Clear()
        {
            foreach (KeyValuePair<GameItemElement, BurnerView> kv in Views)
            {
                kv.Value.RealDisplay.Release();
                kv.Value.DragDisplay.Release();
            }
            Views.Clear();
            RemovedViews.Clear();

            foreach (Sprite s in OwnedFrames)
            {
                if (s != null) UnityEngine.Object.Destroy(s);
            }
            OwnedFrames.Clear();
            ClipCache.Clear();
        }

        internal static void TrackExisting()
        {
            PlayerStore store = ArcHost.Store;
            List<GameItem> all = store == null ? null : store.FindAllItem();
            if (all == null) return;
            for (int i = 0; i < all.Count; i++)
            {
                GameItemElement elem = all[i] as GameItemElement;
                if (elem != null) Track(elem);
            }
        }

        internal static void Track(GameItemElement item)
        {
            if (item == null || item.state == null || item.IsDestroyed()) return;
            if (!ArcMachines.IsBurner(item) || GeneralHelper.IsDisplayOnly(item) || SpriteAnimationHelper.IsSpriteAnimated(item))
                return;

            // 兼容旧版存档：早期代码曾把 spritePath 改成 burner_run_*，这里一次性修复回静态底图
            if (item.spritePath != ArcMachines.SpriteBurner && item.spritePath != null
                && item.spritePath.StartsWith("burner_run_", StringComparison.Ordinal))
            {
                ArcAssets.SetSpriteShape(item, ArcMachines.SpriteBurner);
                item.SetSpriteQuick(ArcadeMod.ModId, ArcMachines.SpriteBurner);
            }

            if (!Views.ContainsKey(item))
                Views.Add(item, new BurnerView());
        }

        internal static void Invalidate(GameItem machine)
        {
            GameItemElement elem = machine as GameItemElement;
            if (elem == null) return;
            BurnerView view;
            if (Views.TryGetValue(elem, out view))
                view.NextStateCheckMs = 0L;
        }

        internal static void Tick()
        {
            if (Views.Count == 0) return;

            long now = NowMs;
            foreach (KeyValuePair<GameItemElement, BurnerView> kv in Views)
            {
                GameItemElement item = kv.Key;
                BurnerView view = kv.Value;
                if (item == null || item.IsDestroyed() || ArcHost.IsDestroyedUnity(item))
                {
                    view.RealDisplay.Release();
                    view.DragDisplay.Release();
                    RemovedViews.Add(item);
                    continue;
                }
                UpdateItem(item, view, now);
            }

            if (RemovedViews.Count > 0)
            {
                for (int i = 0; i < RemovedViews.Count; i++) Views.Remove(RemovedViews[i]);
                RemovedViews.Clear();
            }
        }

        private static void UpdateItem(GameItemElement item, BurnerView view, long now)
        {
            if (!ArcMachines.IsBurner(item) || item.state == null || GeneralHelper.IsDisplayOnly(item) || SpriteAnimationHelper.IsSpriteAnimated(item))
            {
                view.RealDisplay.Restore(view.Vanilla);
                view.DragDisplay.Restore(view.Vanilla);
                view.AnimationStartedMs = -1L;
                view.Active = false;
                return;
            }

            Image real = item.background != null ? item.background.image : null;
            Image drag = item.fakeBackground != null ? item.fakeBackground.image : null;

            if (view.SpriteName != item.spritePath || view.Vanilla == null)
            {
                view.PreviousVanilla = view.Vanilla;
                view.Vanilla = item.ResolveSpriteByName(item.spritePath);
                view.SpriteName = item.spritePath;
                view.Frames = GetOrCreateFrames(view.Vanilla, out view.Pivot, out view.PixelsPerUnit);
                view.NextStateCheckMs = 0L;
            }

            bool active = view.Frames != null && ReadActive(item, view, now);
            bool foreign = HasForeignSprite(real, view) || HasForeignSprite(drag, view);

            if (!active || foreign)
            {
                view.RealDisplay.Restore(view.Vanilla);
                view.DragDisplay.Restore(view.Vanilla);
                view.AnimationStartedMs = -1L;
                return;
            }

            if (view.AnimationStartedMs < 0L) view.AnimationStartedMs = now;
            Sprite frame = FrameAt(view.Frames, now - view.AnimationStartedMs);
            view.RealDisplay.Show(real, frame);
            view.DragDisplay.Show(drag, frame);
        }

        private static bool ReadActive(GameItemElement item, BurnerView view, long now)
        {
            if (now < view.NextStateCheckMs) return view.Active;
            view.NextStateCheckMs = now + StateCheckIntervalMs;
            view.Active = ShouldAnimate(item);
            return view.Active;
        }

        private static bool ShouldAnimate(GameItem machine)
        {
            if (machine == null || !ArcMachines.IsBurner(machine)) return false;
            if (machine.IsTag("BROKEN_MACHINE_TAG") || machine.IsTag(ArcRepair.TagFault)) return false;
            // 只要供电充足且无故障即播放运行动画：放入电池立即启动，拿走电池立即停止。
            return MachineHelper.CanPower(machine);
        }

        private static Sprite[] GetOrCreateFrames(Sprite vanilla, out Vector2 pivot, out float ppu)
        {
            pivot = new Vector2(0.5f, 0.5f);
            ppu = 100f;
            if (vanilla == null) return null;

            Rect vr = vanilla.rect;
            if ((int)vr.width != FrameWidth || (int)vr.height != FrameHeight) return null;

            pivot = new Vector2(vanilla.pivot.x / FrameWidth, vanilla.pivot.y / FrameHeight);
            ppu = vanilla.pixelsPerUnit;
            (Vector2, float) key = (pivot, ppu);
            Sprite[] cached;
            if (ClipCache.TryGetValue(key, out cached)) return cached;

            Texture2D sheet = GetSheetTexture();
            if (sheet == null) return null;

            int rows = (FrameDelaysMs.Length + Columns - 1) / Columns;
            if (sheet.width != FrameWidth * Columns || sheet.height < FrameHeight * rows) return null;

            Sprite[] frames = new Sprite[FrameDelaysMs.Length];
            for (int i = 0; i < FrameDelaysMs.Length; i++)
            {
                int col = i % Columns;
                int row = i / Columns;
                int x = col * FrameWidth;
                int y = sheet.height - (row + 1) * FrameHeight;
                Sprite s = Sprite.Create(sheet, new Rect(x, y, FrameWidth, FrameHeight), pivot, ppu, 0u, SpriteMeshType.FullRect);
                frames[i] = s;
                OwnedFrames.Add(s);
            }
            ClipCache[key] = frames;
            return frames;
        }

        private static Texture2D GetSheetTexture()
        {
            LoadedMod mod = ArcAssets.Own();
            Sprite sheetSprite;
            if (mod == null || mod.Sprites == null || !mod.Sprites.TryGetValue(SheetKey, out sheetSprite) || sheetSprite == null)
                return null;
            Texture2D tex = sheetSprite.texture;
            if (tex != null && tex.filterMode != FilterMode.Point) tex.filterMode = FilterMode.Point;
            return tex;
        }

        private static Sprite FrameAt(Sprite[] frames, long elapsedMs)
        {
            int t = (int)(Math.Max(0L, elapsedMs) % TotalDurationMs);
            int idx = Array.BinarySearch(FrameEnds, t + 1);
            if (idx < 0) idx = ~idx;
            if (idx >= frames.Length) idx = frames.Length - 1;
            return frames[idx];
        }

        private static bool HasForeignSprite(Image image, BurnerView view)
        {
            if (image == null || image.sprite == null) return false;
            if (image.sprite == view.Vanilla || image.sprite == view.PreviousVanilla) return false;
            return !OwnedFrames.Contains(image.sprite);
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(GameItemElement), "ValidateSelectLocked", new Type[] { typeof(bool) })]
    internal static class ArcBurnerTrackPatch
    {
        private static void Postfix(GameItemElement __instance)
        {
            try { ArcBurnerAnim.Track(__instance); }
            catch (Exception e) { ArcLog.Error("burner track patch failed", e); }
        }
    }

    [HarmonyPriority(Priority.High)]
    [HarmonyBefore("mod.freya_cornell")]
    [HarmonyPatch(typeof(StoreUIManager), "Update", new Type[0])]
    internal static class ArcTickPatch
    {
        private static void Postfix()
        {
            try { ArcBurnerAnim.Tick(); }
            catch (Exception e) { ArcLog.Error("arcade tick failed", e); }
            // 热重载后引擎可能重建物品目录，每 2 秒自查一次。
            try { ArcRegistry.KeepAlive(); }
            catch (Exception e) { ArcLog.Error("arcade registry tick failed", e); }
        }
    }
}
