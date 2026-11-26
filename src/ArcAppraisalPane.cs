using System;
using System.Collections.Generic;
using HarmonyLib;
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
        private float _nextAssistantCheck;

        private GameItem _inspected;
        private CustomUIWindow _window;
        private int _stamp;
        private bool _dismissed;
        private float _nextPoll;
        private Vector2 _position = new Vector2(-18f, -330f);
        private bool _placed;

        /// <summary>
        /// 在放大镜 UI 上挂一次。重复调用没有副作用；挂不上就什么都不做（宁可不显示）。
        /// </summary>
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

        /// <summary>
        /// 装上鉴定助手没：只看已加载程序集的**简名**，不碰它的类型、不做任何成员访问。
        /// 没装就整块不显示 —— 这扇窗是给助手做的兼容读数，不是独立功能。
        /// </summary>
        private void DetectAssistant()
        {
            try
            {
                System.Reflection.Assembly[] all = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < all.Length; i++)
                {
                    System.Reflection.Assembly a = all[i];
                    if (a == null) continue;
                    string name = null;
                    try { name = a.GetName().Name; } catch { continue; }
                    if (name != null && name.StartsWith(AssistantAssemblyName, StringComparison.OrdinalIgnoreCase))
                    {
                        _assistantSeen = true;
                        ArcLog.Info("appraisal readout on: Appraisal Assistant is loaded (" + name + ")");
                        return;
                    }
                }
            }
            catch { }
        }

        private void LateUpdate()
        {
            if (Time.unscaledTime < _nextPoll) return;
            try
            {
                // 这只是「鉴定助手」的兼容读数：没装助手就一点都不显示。
                // 助手可能在我们之后才被加载，所以没见过时每隔几秒再看一眼（见过就永久记住）。
                if (!_assistantSeen && Time.unscaledTime >= _nextAssistantCheck)
                {
                    _nextAssistantCheck = Time.unscaledTime + AssistantPollInterval;
                    DetectAssistant();
                }
                if (!_assistantSeen)
                {
                    Close();
                    _inspected = null;
                    return;
                }

                InspectionUIManager ui = null;
                try { ui = InspectionUIManager.Instance; } catch { }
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
            try
            {
                ItemFeature f = null;
                try { f = item.FindItemFeatureByCategory(ArcDiscs.CategoryLicense); } catch { }
                if (f == null)
                {
                    try { f = item.FindItemFeatureByCategory(ArcHardware.CategoryCondition); } catch { }
                }
                if (f != null)
                {
                    string real = f.realCondition == null ? null : f.realCondition.identifier;
                    string fake = f.fakeCondition == null ? null : f.fakeCondition.identifier;
                    hash = hash * 31 + (real == null ? 0 : real.GetHashCode());
                    hash = hash * 31 + (fake == null ? 0 : fake.GetHashCode());
                    hash = hash * 31 + (f.IsExposed() ? 1 : 0);
                }
            }
            catch { }
            return hash;
        }

        private void Show(AppraisalReport report, GameItem item)
        {
            CustomUIManager manager = null;
            try { manager = CustomUIManager.Instance; } catch { }
            if (manager == null) { Close(); return; }

            // 物品名要真的给出来（之前传 null，界面上就成了「物品：?」）。
            string name = null;
            try { name = item == null ? null : item.name; } catch { }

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
        /// 摆位：第一次固定在左上角，避开原生检视面板和左下角那行价值提示；
        /// 之后用玩家自己拖到的位置（anchoredPosition 相对同一个角，所以记得住）。
        /// </summary>
        private void PlaceWindow(CustomUIWindow win)
        {
            try
            {
                if (win == null) return;
                RectTransform rect = win.Rect;
                if (rect == null) return;
                if (!_placed)
                {
                    // 右上角：原生检视面板在右下、信用点贴纸在左上、价值提示在左下，
                    // 这块基本是空的，窗口放这儿不盖任何原生控件。
                    rect.anchorMin = new Vector2(1f, 1f);
                    rect.anchorMax = new Vector2(1f, 1f);
                    rect.pivot = new Vector2(1f, 1f);
                    _placed = true;
                }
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
            try
            {
                if (win == null || win.Rect == null) return;
                _position = win.Rect.anchoredPosition;
            }
            catch { }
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
            try
            {
                if (key != null)
                {
                    if (Keys.Contains(key)) return;
                    Keys.Add(key);
                }
                if (warn) ArcLog.Warn(message); else ArcLog.Info(message);
            }
            catch { }
        }
    }
}
