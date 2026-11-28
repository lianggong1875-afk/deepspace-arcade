using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 银狼立绘本地口型与眨眼驱动引擎（零文件权限、零新增 Harmony 补丁、零逐帧分配）。
    ///
    /// 原理：
    ///   · 所有眼/嘴小矩形补丁打包在 Textures/anim_sw.png（4.9 KB），由 ModLoader 自动加载至 mod.Textures["anim_sw"]。
    ///   · 仅当柜台当前客户为银狼且立绘未被外部换图时，在显存中维护一张与原立绘同尺寸同锚点的动态显示纹理，
    ///     使用 Graphics.CopyTexture（显卡不支持时自动降级 CPU GetPixels/SetPixels）仅刷新发生变化的眼/嘴小矩形。
    ///   · 说话判定同时兼容打字机特效（clientBubble.typewriter.isShowingText）与瞬间显示模式
    ///     （检测到新台词文本时自动启动平滑兜底说话计时器，气泡关闭或玩家跳过立刻闭口）。
    /// </summary>
    internal static class ArcPortraitAnim
    {
        /// <summary>
        /// 口型帧序列：刻意留大量 0（闭口），让嘴部呈现「说几个字—停一下」的自然节奏，
        /// 而不是一路开合到底的连珠炮。配合下方 0.16~0.24 秒的步进，约 4~6 Hz。
        /// </summary>
        private static readonly int[] MouthSequence = { 1, 0, 2, 0, 3, 0, 1, 2, 0, 0 };

        private static Dictionary<string, PortraitAnimSpec> _specs;
        private static readonly Dictionary<string, Texture2D> _atlasCache = new Dictionary<string, Texture2D>(StringComparer.Ordinal);
        private static readonly HashSet<string> _missingAtlases = new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<string> _loggedBounds = new HashSet<string>(StringComparer.Ordinal);

        private static PortraitAnimSpec _activeSpec;
        private static Sprite _baseSprite;
        private static Texture2D _baseTex;
        private static Texture2D _displayTex;
        private static Sprite _displaySprite;
        private static SpriteRenderer _boundRenderer;

        private static bool _hasRenderedFrame;
        private static bool _lastBlink;
        private static int _lastMouth = -99;

        // 独立眨眼时钟
        private static float _blinkCountdown = 2.6f;
        private static float _blinkRemaining;
        private static bool _doubleBlinkPending;

        // 独立口型时钟与双路说话检测
        private static float _mouthStepTimer;
        private static int _mouthSeqIndex;
        private static Dialogue _observedDialog;
        private static string _observedText;
        private static bool _sawTypewriterForLine;
        private static float _fallbackSpeakUntil;

        private static void EnsureSpecs()
        {
            if (_specs != null) return;
            _specs = new Dictionary<string, PortraitAnimSpec>(StringComparer.Ordinal);
            PortraitAnimSpec[] all = ArcPortraitAnimAtlas.Specs;
            for (int i = 0; i < all.Length; i++)
                _specs[all[i].SpriteKey] = all[i];
        }

        /// <summary>供 ArcExpressions.Tick() 识别当前渲染器上挂的是不是某张表情的动画代理。</summary>
        internal static bool IsDisplaySpriteFor(Sprite current, string expectedSpriteKey)
        {
            return current != null
                && ReferenceEquals(current, _displaySprite)
                && _activeSpec != null
                && _activeSpec.SpriteKey == expectedSpriteKey;
        }

        /// <summary>读档 / 停用 / 热重载时还原静态立绘并销毁动态纹理与缓存图集。</summary>
        internal static void ResetSessionState()
        {
            ReleaseDisplay(restoreRenderer: true);
            foreach (KeyValuePair<string, Texture2D> kv in _atlasCache)
            {
                if (kv.Value != null) UnityEngine.Object.Destroy(kv.Value);
            }
            _atlasCache.Clear();
            _missingAtlases.Clear();
            _loggedBounds.Clear();
            ResetSpeechTracker();
        }

        /// <summary>由 ArcExpressionTickPatch 每帧驱动（在 ArcExpressions.Tick() 之后执行）。</summary>
        internal static void Tick()
        {
            EnsureSpecs();

            StoreClient bp = ArcExpressions.CurrentBlueprint();
            StoreClientMono mono = StoreClientMono.Instance;
            if (bp == null || !ArcExpressions.IsOurs(bp.identifier)
                || mono == null || !mono.gameObject.activeInHierarchy
                || mono.image == null || mono.image.sprite == null
                || ArcExpressions.IsClientShotDead())
            {
                if (_displaySprite != null || _activeSpec != null)
                {
                    ReleaseDisplay(restoreRenderer: true);
                    ResetSpeechTracker();
                }
                return;
            }

            Sprite currentSprite = mono.image.sprite;
            PortraitAnimSpec targetSpec = ResolveTargetSpec(currentSprite);
            if (targetSpec == null)
            {
                // 外部换图或其他非目标立绘：若此前绑定过则温和退出，不抢写外部立绘
                if (_activeSpec != null)
                {
                    ReleaseDisplay(restoreRenderer: false);
                    ResetSpeechTracker();
                }
                return;
            }

            // 切表情或首次进入时，绑定新基准立绘并刷新整个显示缓冲
            if (_activeSpec != targetSpec || !ReferenceEquals(_boundRenderer, mono.image)
                || _displaySprite == null || _displayTex == null
                || (!ReferenceEquals(currentSprite, _displaySprite) && !ReferenceEquals(currentSprite, _baseSprite)))
            {
                if (!BindSpec(mono.image, currentSprite, targetSpec))
                    return;
            }

            // 只要当前仍然持有我们的代理，推进时钟并按需局部刷图
            if (!ReferenceEquals(mono.image.sprite, _displaySprite))
                mono.image.sprite = _displaySprite;

            float dt = Time.deltaTime;
            if (dt < 0f || dt > 0.25f) dt = 0.016f;

            bool blinking = AdvanceBlink(dt, targetSpec.Blink.Valid);
            bool speaking = DetectSpeaking();
            int mouthState = AdvanceMouth(dt, speaking, targetSpec.BaseMouthOpen);

            if (!_hasRenderedFrame || blinking != _lastBlink || mouthState != _lastMouth)
            {
                RenderFrame(targetSpec, blinking, mouthState);
                _hasRenderedFrame = true;
                _lastBlink = blinking;
                _lastMouth = mouthState;
            }
        }

        private static PortraitAnimSpec ResolveTargetSpec(Sprite current)
        {
            if (current == null) return null;
            if (ReferenceEquals(current, _displaySprite) && _activeSpec != null)
                return _activeSpec;

            string key = current.name;
            if (string.IsNullOrEmpty(key)) return null;
            PortraitAnimSpec spec;
            if (!_specs.TryGetValue(key, out spec)) return null;

            // 校验贴图尺寸与原生立绘完全匹配（若被第三方换了其他分辨率图则主动让出）
            Texture2D tex = current.texture;
            if (tex == null || tex.width != spec.BaseW || tex.height != spec.BaseH)
                return null;
            return spec;
        }

        private static bool BindSpec(SpriteRenderer renderer, Sprite currentSprite, PortraitAnimSpec spec)
        {
            Texture2D atlas = GetCrispAtlas(spec.AtlasKey);
            if (atlas == null) return false;

            Sprite sourceSprite = ReferenceEquals(currentSprite, _displaySprite) ? _baseSprite : currentSprite;
            if (sourceSprite == null || sourceSprite.texture == null) return false;

            Texture2D baseTex = sourceSprite.texture;
            if (baseTex.width != spec.BaseW || baseTex.height != spec.BaseH) return false;

            bool needRecreate = _displayTex == null
                || _displayTex.width != spec.BaseW
                || _displayTex.height != spec.BaseH
                || _displaySprite == null;

            if (needRecreate)
            {
                if (_displaySprite != null) UnityEngine.Object.Destroy(_displaySprite);
                if (_displayTex != null) UnityEngine.Object.Destroy(_displayTex);

                _displayTex = new Texture2D(spec.BaseW, spec.BaseH, TextureFormat.RGBA32, false);
                _displayTex.name = spec.SpriteKey + "_anim_tex";
                _displayTex.filterMode = FilterMode.Point;
                _displayTex.wrapMode = TextureWrapMode.Clamp;

                Vector2 normPivot = new Vector2(
                    sourceSprite.pivot.x / Mathf.Max(1f, sourceSprite.rect.width),
                    sourceSprite.pivot.y / Mathf.Max(1f, sourceSprite.rect.height));
                _displaySprite = Sprite.Create(
                    _displayTex,
                    new Rect(0f, 0f, spec.BaseW, spec.BaseH),
                    normPivot,
                    sourceSprite.pixelsPerUnit);
            }

            _displaySprite.name = spec.SpriteKey;
            _activeSpec = spec;
            _baseSprite = sourceSprite;
            _baseTex = baseTex;
            _boundRenderer = renderer;

            // 先用基准立绘像素完整上传一次（确保新建 Texture2D 在 D3D11 已有 GPU 纹理后，后续 Graphics.CopyTexture 局部刷新稳定生效）
            Color32[] basePixels = baseTex.GetPixels32(0);
            if (basePixels == null || basePixels.Length != spec.BaseW * spec.BaseH)
                return false;
            _displayTex.SetPixels32(basePixels);
            _displayTex.Apply(false, false);

            _hasRenderedFrame = false;
            _lastBlink = false;
            _lastMouth = -99;
            renderer.sprite = _displaySprite;
            if (_loggedBounds.Add(spec.SpriteKey))
                ArcLog.Info("portrait anim bound: " + spec.SpriteKey
                            + " (gpu=" + CanUseGpuCopy(baseTex, atlas, _displayTex)
                            + ", blink=" + spec.Blink.Valid + ")");
            return true;
        }

        private static void RenderFrame(PortraitAnimSpec spec, bool blinking, int mouthState)
        {
            Texture2D atlas = GetCrispAtlas(spec.AtlasKey);
            if (atlas == null || _baseTex == null || _displayTex == null) return;

            bool cpuDirty = false;
            bool useGpu = CanUseGpuCopy(_baseTex, atlas, _displayTex);

            // 1) 眼部区域：仅当首次或眨眼状态变化时刷新
            if (spec.Blink.Valid && (!_hasRenderedFrame || blinking != _lastBlink))
            {
                PatchRect r = spec.Blink;
                if (blinking)
                    cpuDirty |= BlitPatch(atlas, r.X, r.Y, r.W, r.H, _displayTex, spec.EyeDstX, spec.EyeDstY, useGpu);
                else
                    cpuDirty |= BlitPatch(_baseTex, spec.EyeDstX, spec.EyeDstY, r.W, r.H, _displayTex, spec.EyeDstX, spec.EyeDstY, useGpu);
            }

            // 2) 嘴部区域：仅当首次或口型档位变化时刷新
            if (!_hasRenderedFrame || mouthState != _lastMouth)
            {
                PatchRect patch = SelectMouthPatch(spec, mouthState);
                PatchRect refRect = FirstValidMouthRect(spec);
                if (patch.Valid)
                {
                    cpuDirty |= BlitPatch(atlas, patch.X, patch.Y, patch.W, patch.H, _displayTex, spec.MouthDstX, spec.MouthDstY, useGpu);
                }
                else if (refRect.Valid)
                {
                    // 还原原画自带嘴部（闭口表情的 m0，或张口表情的静默/原图档位）
                    cpuDirty |= BlitPatch(_baseTex, spec.MouthDstX, spec.MouthDstY, refRect.W, refRect.H, _displayTex, spec.MouthDstX, spec.MouthDstY, useGpu);
                }
            }

            if (cpuDirty)
                _displayTex.Apply(false, false);
        }

        private static PatchRect SelectMouthPatch(PortraitAnimSpec spec, int mouthState)
        {
            switch (mouthState)
            {
                case 0: return spec.M0;
                case 1: return spec.M1;
                case 2: return spec.M2;
                case 3: return spec.M3;
                default: return default(PatchRect); // -1 = 原画基准嘴
            }
        }

        private static PatchRect FirstValidMouthRect(PortraitAnimSpec spec)
        {
            if (spec.M1.Valid) return spec.M1;
            if (spec.M2.Valid) return spec.M2;
            if (spec.M3.Valid) return spec.M3;
            return spec.M0;
        }

        private static bool AdvanceBlink(float dt, bool canBlink)
        {
            if (!canBlink)
            {
                _blinkRemaining = 0f;
                return false;
            }
            if (_blinkRemaining > 0f)
            {
                _blinkRemaining -= dt;
                if (_blinkRemaining <= 0f)
                {
                    _blinkRemaining = 0f;
                    if (_doubleBlinkPending)
                    {
                        _doubleBlinkPending = false;
                        _blinkCountdown = 0.12f;
                    }
                    else
                    {
                        _blinkCountdown = UnityEngine.Random.Range(2.8f, 5.6f);
                    }
                }
                return _blinkRemaining > 0f;
            }

            _blinkCountdown -= dt;
            if (_blinkCountdown <= 0f)
            {
                _blinkRemaining = 0.14f;
                _doubleBlinkPending = UnityEngine.Random.value < 0.15f;
                return true;
            }
            return false;
        }

        private static bool DetectSpeaking()
        {
            DialogUIManager dlg = DialogUIManager.Instance;
            if (dlg == null || dlg.clientBubble == null || !dlg.clientBubble.gameObject.activeInHierarchy)
            {
                ResetSpeechTracker();
                return false;
            }

            var tw = dlg.clientBubble.typewriter;
            Dialogue curDlg = dlg.currentDialog;
            string curText = curDlg != null ? curDlg.plainText : null;
            if (string.IsNullOrEmpty(curText) && dlg.clientBubble.textfield != null)
                curText = dlg.clientBubble.textfield.text;

            bool lineChanged = !ReferenceEquals(curDlg, _observedDialog)
                || !string.Equals(curText, _observedText, StringComparison.Ordinal);

            if (lineChanged)
            {
                _observedDialog = curDlg;
                _observedText = curText;
                _sawTypewriterForLine = false;
                _fallbackSpeakUntil = 0f;

                // 始终为新台词预置兜底说话计时器；若打字机真的在逐字输出则立刻由 typewriter 接管并随打字结束闭口，
                // 兼容玩家关闭打字机特效或使用第三方对话加速/瞬显模组。
                if (!string.IsNullOrEmpty(curText))
                {
                    int len = curText.Trim().Length;
                    if (len > 0)
                        _fallbackSpeakUntil = Time.time + Mathf.Clamp(len * 0.065f, 0.75f, 2.5f);
                }
            }

            if (tw != null && tw.isShowingText)
            {
                _sawTypewriterForLine = true;
                return true;
            }

            if (!_sawTypewriterForLine && _fallbackSpeakUntil > Time.time)
                return true;

            return false;
        }

        private static int AdvanceMouth(float dt, bool speaking, bool baseMouthOpen)
        {
            if (!speaking)
            {
                _mouthStepTimer = 0f;
                return baseMouthOpen ? -1 : 0;
            }

            _mouthStepTimer -= dt;
            if (_mouthStepTimer <= 0f)
            {
                _mouthSeqIndex = (_mouthSeqIndex + 1) % MouthSequence.Length;
                // 0.085~0.115 秒（约 9~12 Hz）在真机上像抽搐/连珠炮；降到 0.16~0.24 秒（约 4~6 Hz）
                // 才是人说话时口型变化的节奏。
                _mouthStepTimer = UnityEngine.Random.Range(0.16f, 0.24f);
            }
            return MouthSequence[_mouthSeqIndex];
        }

        private static void ResetSpeechTracker()
        {
            _observedDialog = null;
            _observedText = null;
            _sawTypewriterForLine = false;
            _fallbackSpeakUntil = 0f;
            _mouthStepTimer = 0f;
        }

        private static void ReleaseDisplay(bool restoreRenderer)
        {
            if (restoreRenderer && _boundRenderer != null && _baseSprite != null
                && ReferenceEquals(_boundRenderer.sprite, _displaySprite))
            {
                _boundRenderer.sprite = _baseSprite;
            }

            if (_displaySprite != null)
            {
                UnityEngine.Object.Destroy(_displaySprite);
                _displaySprite = null;
            }
            if (_displayTex != null)
            {
                UnityEngine.Object.Destroy(_displayTex);
                _displayTex = null;
            }

            _activeSpec = null;
            _baseSprite = null;
            _baseTex = null;
            _boundRenderer = null;
            _hasRenderedFrame = false;
            _lastBlink = false;
            _lastMouth = -99;
        }

        private static Texture2D GetCrispAtlas(string atlasKey)
        {
            if (string.IsNullOrEmpty(atlasKey)) return null;
            Texture2D cached;
            if (_atlasCache.TryGetValue(atlasKey, out cached) && cached != null)
                return cached;

            LoadedMod mod = ArcAssets.Own();
            if (mod == null || mod.Textures == null) return null;
            Texture2D raw;
            if (!mod.Textures.TryGetValue(atlasKey, out raw) || raw == null)
            {
                if (_missingAtlases.Add(atlasKey))
                    ArcLog.Warn("portrait anim atlas missing: Textures/" + atlasKey + ".png");
                return null;
            }

            // 始终创建独立无 Mipmap RGBA32 副本进 _atlasCache，ResetSessionState 销毁缓存时绝不误伤 mod.Textures 原图
            Color32[] pixels = raw.GetPixels32(0);
            if (pixels == null || pixels.Length != raw.width * raw.height)
                return null;

            Texture2D crisp = new Texture2D(raw.width, raw.height, TextureFormat.RGBA32, false);
            crisp.name = atlasKey + "_crisp";
            crisp.SetPixels32(pixels);
            crisp.filterMode = FilterMode.Point;
            crisp.wrapMode = TextureWrapMode.Clamp;
            crisp.Apply(false, false);
            _atlasCache[atlasKey] = crisp;
            return crisp;
        }

        private static bool CanUseGpuCopy(Texture2D baseTex, Texture2D atlas, Texture2D displayTex)
        {
            if ((SystemInfo.copyTextureSupport & CopyTextureSupport.Basic) == 0)
                return false;
            return baseTex.format == TextureFormat.RGBA32
                && atlas.format == TextureFormat.RGBA32
                && displayTex.format == TextureFormat.RGBA32;
        }

        private static bool BlitRect(Texture2D src, int sx, int sy, int w, int h, Texture2D dst, int dx, int dy, bool applyIfCpu)
        {
            if (src == null || dst == null || w <= 0 || h <= 0) return false;
            if (sx < 0 || sy < 0 || sx + w > src.width || sy + h > src.height) return false;
            if (dx < 0 || dy < 0 || dx + w > dst.width || dy + h > dst.height) return false;

            if ((SystemInfo.copyTextureSupport & CopyTextureSupport.Basic) != 0
                && src.format == dst.format)
            {
                Graphics.CopyTexture(src, 0, 0, sx, sy, w, h, dst, 0, 0, dx, dy);
                return true;
            }

            Color[] block = src.GetPixels(sx, sy, w, h);
            dst.SetPixels(dx, dy, w, h, block);
            if (applyIfCpu) dst.Apply(false, false);
            return true;
        }

        private static bool BlitPatch(Texture2D src, int sx, int sy, int w, int h, Texture2D dst, int dx, int dy, bool useGpu)
        {
            if (src == null || dst == null || w <= 0 || h <= 0) return false;
            if (sx < 0 || sy < 0 || sx + w > src.width || sy + h > src.height) return false;
            if (dx < 0 || dy < 0 || dx + w > dst.width || dy + h > dst.height) return false;

            if (useGpu)
            {
                Graphics.CopyTexture(src, 0, 0, sx, sy, w, h, dst, 0, 0, dx, dy);
                return false;
            }

            Color[] block = src.GetPixels(sx, sy, w, h);
            dst.SetPixels(dx, dy, w, h, block);
            return true;
        }
    }
}
