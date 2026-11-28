using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 只读鉴定浮窗。
    ///
    /// 做法照工坊那个「鉴定助手 · 模组兼容补丁」（totrymod 的 0.1.0）：
    /// 它其实**不碰鉴定助手**——不解引用、不反射、不 patch 助手；只是每 0.25 秒看一眼
    /// 原版 <c>InspectionUIManager</c> 有没有正在检视的物品，然后用自己的数据 + 原版
    /// <c>CustomUIManager.CreateWindow</c> 在旁边挂一扇可拖动的只读小窗。
    ///
    /// 我们照这个思路做，好处很直接：
    ///   · 整个 DLL 里没有任何"在运行时算出来的类型上取成员"的调用，
    ///     所以加载器不会判出 <c>reflection-external</c>（那是整份模组进不去的硬门）；
    ///   · 装没装鉴定助手都能用，也不跟助手抢同一个窗口；
    ///   · 写盘、改物品、发事件一个都没有，纯读。
    ///
    /// 判定与文案在 <see cref="ArcAppraisalReadout"/>：只认 <c>realCondition.identifier</c>。
    /// </summary>
    internal sealed class ArcAppraisalPane : MonoBehaviour
    {
        private const string WindowId = "deepspacearcade.appraisal.readout";
        private const float PollInterval = 0.5f;
        /// <summary>放大镜没开时的轮询间隔：只为了发现"面板又开了"，慢一点完全够。</summary>
        private const float IdlePollInterval = 1.5f;
        /// <summary>还没见到鉴定助手时，隔多久再看一眼已加载程序集。</summary>
        private const float AssistantPollInterval = 3f;
        /// <summary>鉴定助手的程序集简名（只比名字，不碰它的任何类型）。</summary>
        private const string AssistantAssemblyName = "AppraisalAssistant";

        private bool _assistantSeen;
        private bool _assistantChecked;

        private GameItem _inspected;
        private CustomUIWindow _window;
        private int _stamp;
        private bool _dismissed;
        private float _nextPoll;
        private Vector2 _position = new Vector2(-18f, -330f);

        internal static void Ensure(InspectionUIManager ui)
        {
            try
            {
                if (ui == null) return;
                GameObject host = ui.gameObject;
                if (host == null) return;
                if (host.GetComponent<ArcAppraisalPane>() != null) return;
                host.AddComponent<ArcAppraisalPane>();
                ArcLog.Info("appraisal pane attached");
            }
            catch (Exception e)
            {
                ArcLog.Warn("appraisal pane attach failed: " + e.Message);
            }
        }

        internal static void DisposeExisting()
        {
            InspectionUIManager ui = InspectionUIManager.Instance;
            if (ui == null || ui.gameObject == null) return;
            ArcAppraisalPane pane = ui.gameObject.GetComponent<ArcAppraisalPane>();
            if (pane != null)
            {
                pane.Close();
                UnityEngine.Object.Destroy(pane);
            }
        }

        /// <summary>
        /// 检测是否已加载 Appraisal Assistant：优先查 ModLoader.Mods（零 GC），兜底扫一次程序集。
        /// 游戏进店后模组列表已定型，未装时直接禁用自身避免每帧空转。
        /// </summary>
        private void DetectAssistant()
        {
            _assistantChecked = true;
            if (ModLoader.Mods != null)
            {
                for (int i = 0; i < ModLoader.Mods.Count; i++)
                {
                    LoadedMod m = ModLoader.Mods[i];
                    // P2-7：过滤 LoadError 非空的失败加载模组，避免启用依赖面板触发空引用
                    if (m == null || !m.IsEnabled || !string.IsNullOrEmpty(m.LoadError)) continue;
                    string id = m.Manifest == null ? null : m.Manifest.ID;
                    string title = m.Manifest == null ? null : m.Manifest.Name;
                    if ((!string.IsNullOrEmpty(id) && id.IndexOf("appraisal", StringComparison.OrdinalIgnoreCase) >= 0)
                        || (!string.IsNullOrEmpty(title) && title.IndexOf("Appraisal", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        _assistantSeen = true;
                        ArcLog.Info("appraisal readout on: Appraisal Assistant detected (" + (id ?? title) + ")");
                        return;
                    }
                    if (m.Assembly != null)
                    {
                        string fn = m.Assembly.FullName;
                        if (fn != null && fn.StartsWith(AssistantAssemblyName, StringComparison.OrdinalIgnoreCase))
                        {
                            _assistantSeen = true;
                            ArcLog.Info("appraisal readout on: Appraisal Assistant loaded (" + fn + ")");
                            return;
                        }
                    }
                }
            }
        }

        private void LateUpdate()
        {
            if (Time.unscaledTime < _nextPoll) return;
            try
            {
                if (!_assistantChecked) DetectAssistant();
                if (!_assistantSeen)
                {
                    Close();
                    _inspected = null;
                    enabled = false;   // 未装鉴定助手：停止后续每帧轮询
                    return;
                }

                InspectionUIManager ui = InspectionUIManager.Instance;
                bool open = ui != null && ui.panel != null && ui.panel.activeInHierarchy;
                GameItem current = open ? ui.currentInspectingItem : null;

                // 放大镜没开的时候把节奏放慢：没人看的时候不占帧。
                _nextPoll = Time.unscaledTime + (open ? PollInterval : IdlePollInterval);

                if (!ReferenceEquals(current, _inspected))
                {
                    Close();
                    _inspected = current;
                    _dismissed = false;          // 换了一件货：上一次的手动关闭不算数
                    _stamp = 0;
                }
                if (current == null || _dismissed) return;

                // 便宜的先判：只有"这件货的读数可能变了"才重算文案、重建窗口。
                // 这样在没有变化的绝大多数帧里，一个字符串都不分配（原来的写法每 0.25 秒
                // 都要拼一遍正文再比较，白白制造垃圾）。
                int stamp = StampOf(current);
                if (stamp == _stamp && _window != null && _window.IsAlive) return;

                AppraisalReport report;
                if (!ArcAppraisalReadout.TryDescribe(current, out report))
                {
                    Close();                     // 不是我们的货（空白盘 / 别人的货 / 条件不认识）
                    _stamp = stamp;              // 记下来，别每半秒重试一次
                    return;
                }
                Show(report, current);
                _stamp = stamp;
            }
            catch (Exception e)
            {
                Close();
                _nextPoll = Time.unscaledTime + 3f;      // 出过错就先安静一会儿，别每帧刷日志
                ArcLog.Warn("appraisal pane poll failed: " + e.Message);
            }
        }

        /// <summary>
        /// 轻量指纹：这件货的"读数可能变了没有"。只读几个字段、不拼字符串、不分配。
        /// 覆盖真实条件、印刷条件（贴标签会改它）与曝光位（自检会改它）——
        /// 这三样变了就要重算；其它（缺陷位、成色）在换物品时自然重算。
        /// </summary>
        private static int StampOf(GameItem item)
        {
            int hash = 17;
            if (item == null) return hash;
            ItemFeature f = item.FindItemFeatureByCategory(ArcDiscs.CategoryLicense)
                         ?? item.FindItemFeatureByCategory(ArcHardware.CategoryCondition);
            if (f != null)
            {
                string real = f.realCondition == null ? null : f.realCondition.identifier;
                string fake = f.fakeCondition == null ? null : f.fakeCondition.identifier;
                hash = hash * 31 + (real == null ? 0 : real.GetHashCode());
                hash = hash * 31 + (fake == null ? 0 : fake.GetHashCode());
                hash = hash * 31 + (f.IsExposed() ? 1 : 0);
            }
            return hash;
        }

        private void Show(AppraisalReport report, GameItem item)
        {
            CustomUIManager manager = CustomUIManager.Instance;
            if (manager == null) { Close(); return; }

            // 使用 GetDisplayName()，让标签机改写后的「（仿冒）」等显示名在浮窗同步反映
            string name = item == null ? null : item.GetDisplayName();

            // 文案统一走模组自己的口径（中文），和模组其它界面一致。
            List<string> lines = ArcAppraisalReadout.PlanLines(report, name, "zh");
            if (lines.Count == 0) { Close(); return; }
            string body = string.Join("\n", lines.ToArray());
            string title = "兼容鉴定";

            Close();
            CustomUIBuilder builder = manager
                .CreateWindow(WindowId, title, "overlay", null, CustomUIManager.Style.Auto)
                .SetDraggable(true)
                .SetSize(360f, 84f + 26f * lines.Count);
            if (builder == null) return;
            _window = builder.Handle;
            builder.AddLabel(body, null);
            builder.OnClose(delegate
            {
                // 玩家自己关掉的：记住位置，并且在换物品之前不再弹回来。
                RememberPosition();
                _window = null;
                _dismissed = true;
            });
            builder.Show();
            PlaceWindow(_window);
        }

        /// <summary>
        /// 摆位：统一固定以右上角为锚点（避开右下原版检视、左上信用点贴纸、左下价值提示）；
        /// 每次 CreateWindow 都是新实例，必须无条件重置 anchor/pivot 再赋玩家拖动的 _position。
        /// </summary>
        private void PlaceWindow(CustomUIWindow win)
        {
            try
            {
                if (win == null) return;
                RectTransform rect = win.Rect;
                if (rect == null) return;
                rect.anchorMin = new Vector2(1f, 1f);
                rect.anchorMax = new Vector2(1f, 1f);
                rect.pivot = new Vector2(1f, 1f);
                rect.anchoredPosition = _position;
            }
            catch (Exception e)
            {
                ArcLog.Warn("appraisal pane placement failed: " + e.Message);
            }
        }

        /// <summary>我们自己关窗：先把 onClose 摘掉，别把"程序关窗"记成"玩家关窗"。</summary>
        private void Close()
        {
            CustomUIWindow win = _window;
            _window = null;
            _stamp = 0;
            if (win == null) return;
            try
            {
                RememberPosition(win);
                win.onClose = null;
                if (win.IsAlive) win.Close();
            }
            catch (Exception e)
            {
                ArcLog.Warn("appraisal pane close failed: " + e.Message);
            }
        }

        private void RememberPosition()
        {
            RememberPosition(_window);
        }

        private void RememberPosition(CustomUIWindow win)
        {
            if (win == null || win.Rect == null) return;
            _position = win.Rect.anchoredPosition;
        }

        private void OnDestroy()
        {
            Close();
            _inspected = null;
        }
    }

    /// <summary>每类失败只记一条日志，不刷屏（读数路径会被每秒调好几次）。</summary>
    internal static class ArcAppraisalLog
    {
        private static readonly HashSet<string> Keys = new HashSet<string>(StringComparer.Ordinal);

        internal static void Once(string key, string message, bool warn)
        {
            if (key != null)
            {
                if (Keys.Contains(key)) return;
                Keys.Add(key);
            }
            if (warn) ArcLog.Warn(message); else ArcLog.Info(message);
        }
    }
}
