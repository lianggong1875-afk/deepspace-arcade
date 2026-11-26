using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 刻录机自带动画：烧录期间 8 帧循环，烧完回静态图。
    ///
    /// 思路：不去轮询全场景的机器（开销大且不可靠），而是
    ///   · patch StartProgressTypeMachine  把开机的刻录机记下来
    ///   · patch FinishProgressTypeMachine 移出并复位贴图
    ///   · patch StoreUIManager.Update     按 0.12s 一帧推进
    /// 每次只处理"正在烧的那几台"，代价可以忽略。
    ///
    /// 换帧必须走 GameItem.SetSpriteQuick（原版黑灯/电流转换器也是这么写的）：
    /// 它内部会调 ValidatePartialSprite 立刻改 Image.sprite。
    /// 之前用的 SetSprite 只改 spritePath + 置 spriteChanged，真正的换图要等
    /// 另一路 Validate —— 那个 Tick 不调它，结果就是八帧永远停在某一帧上。
    /// </summary>
    internal static class ArcBurnerAnim
    {
        internal const int FrameCount = 8;
        internal const float FrameSeconds = 0.12f;

        private static readonly List<GameItem> _running = new List<GameItem>();
        private static readonly Dictionary<GameItem, int> _frameOf = new Dictionary<GameItem, int>();
        private static float _nextTick;
        private static float _nextScan;
        /// <summary>状态轮询间隔。参考 Vanilla Machine Animations 的 StateCheckIntervalMs（它用 150ms）。</summary>
        private const float ScanSeconds = 0.5f;

        /// <summary>
        /// 按 <c>MACHINE_STATE_TAG</c> 轮询，补齐"事件没来"的情形。
        ///
        /// 为什么必须有这一层：<c>_running</c> 只在 <c>StartProgressTypeMachine</c> 的后置里登记，
        /// 而那是**开机那一次**的事件。读档后机器已经在 <c>STATE_WORKING</c>（跨夜慢慢烧），
        /// 事件早已发生过，于是它永远进不了 <c>_running</c>，八帧一动不动 ——
        /// 这正是玩家看到的"放进料以后动画失效"。Vanilla Machine Animations 也是靠
        /// <c>GetMachineState(item) == "STATE_WORKING"</c> 轮询而不是事件来判定的。
        /// 反过来也补：登记过但状态已经离开 WORKING 的，出列并复位成静态外观。
        /// </summary>
        internal static void Clear()
        {
            _running.Clear();
            _frameOf.Clear();
            _nextTick = 0f;
            _nextScan = 0f;
        }

        private static void ScanWorking()
        {
            if (Time.time < _nextScan) return;
            _nextScan = Time.time + ScanSeconds;

            PlayerStore store = ArcHost.Store;
            List<GameItem> all = store == null ? null : store.FindAllItem();
            if (all != null)
            {
                for (int i = 0; i < all.Count; i++)
                {
                    GameItem m = all[i];
                    if (m == null || !ArcMachines.IsBurner(m)) continue;
                    if (_running.Contains(m)) continue;
                    string st = MachineProgressHelper.GetMachineState(m);
                    if (st == "STATE_WORKING") NoteStarted(m);
                }
            }

            for (int i = _running.Count - 1; i >= 0; i--)
            {
                GameItem m = _running[i];
                if (m == null || ArcHost.IsDestroyedUnity(m)) { _running.RemoveAt(i); continue; }
                string st = MachineProgressHelper.GetMachineState(m);
                if (st != "STATE_WORKING") NoteFinished(m);
            }
        }

        internal static void NoteStarted(GameItem machine)
        {
            if (!ArcMachines.IsBurner(machine)) return;
            if (_running.Contains(machine)) return;
            _running.Add(machine);
            _frameOf[machine] = 0;
            // 第一帧用 SetSpriteAndShapeFromMod：它同时把 useSpriteFromMod 置真并按帧尺寸重建形状，
            // 读档后继续烧的机器也能在这一步把状态补齐（八帧尺寸一致，后续只换图即可）。
            // 紧接着一次 SetSpriteQuick 把 Image 立刻刷过去 —— SetSpriteAndShapeFromMod
            // 只置 spriteChanged，真正换图要等另一路 Validate。
            try
            {
                ArcAssets.SetSpriteShape(machine, "burner_run_0");
                machine.SetSpriteQuick(ArcadeMod.ModId, "burner_run_0");
            }
            catch (Exception e) { ArcLog.Warn("burner first frame failed: " + e.Message); }
            ArcLog.Info("burner animation started");
        }

        internal static void NoteFinished(GameItem machine)
        {
            if (machine == null) return;
            if (_running.Remove(machine)) ArcLog.Info("burner animation finished");
            _frameOf.Remove(machine);
            try
            {
                // 烧完回到静态外观。顺带把 spritePath 从 burner_run_* 改回来，
                // 免得存档里记下的是一张工作帧、读档后却没人继续播。
                if (ArcMachines.IsBurner(machine))
                {
                    ArcAssets.SetSpriteShape(machine, ArcMachines.SpriteBurner);
                    machine.SetSpriteQuick(ArcadeMod.ModId, ArcMachines.SpriteBurner);
                }
            }
            catch (Exception e) { ArcLog.Error("burner reset sprite failed", e); }
        }

        private static void ShowFrame(GameItem machine, int frame)
        {
            try { machine.SetSpriteQuick(ArcadeMod.ModId, "burner_run_" + frame); }
            catch (Exception e) { ArcLog.Error("burner frame swap failed", e); }
        }

        internal static void Tick()
        {
            // 先轮询状态（自带节流），把读档后已在 WORKING 的机器补进来，
            // 再把已经离开 WORKING 的踢出去。这一步不能因为 _running 为空就跳过。
            try { ScanWorking(); }
            catch (Exception e) { ArcLog.Error("burner scan failed", e); }

            if (_running.Count == 0) return;
            if (Time.time < _nextTick) return;
            _nextTick = Time.time + FrameSeconds;

            for (int i = _running.Count - 1; i >= 0; i--)
            {
                GameItem machine = _running[i];
                if (machine == null) { _running.RemoveAt(i); continue; }

                int frame;
                _frameOf.TryGetValue(machine, out frame);
                frame = (frame + 1) % FrameCount;
                _frameOf[machine] = frame;
                ShowFrame(machine, frame);
            }
        }
    }

    // 注意：StartProgressTypeMachine 有两个重载（带 sourceItem / 带 targetAmount），
    // 不显式指定参数类型会抛 AmbiguousMatchException，整个模组 Init 都会失败。
    [HarmonyPatch(typeof(MachineProgressHelper), "StartProgressTypeMachine",
        new Type[] { typeof(GameItem), typeof(GameItem) })]
    internal static class ArcBurnerStartPatch
    {
        private static void Postfix(GameItem machine)
        {
            try { ArcBurnerAnim.NoteStarted(machine); }
            catch (Exception e) { ArcLog.Error("burner start patch failed", e); }
        }
    }

    [HarmonyPatch(typeof(MachineProgressHelper), "StartProgressTypeMachine",
        new Type[] { typeof(GameItem), typeof(int) })]
    internal static class ArcBurnerStartAmountPatch
    {
        private static void Postfix(GameItem machine)
        {
            try { ArcBurnerAnim.NoteStarted(machine); }
            catch (Exception e) { ArcLog.Error("burner start(amount) patch failed", e); }
        }
    }

    [HarmonyPatch(typeof(MachineProgressHelper), "FinishProgressTypeMachine")]
    internal static class ArcBurnerFinishPatch
    {
        private static void Postfix(GameItem machine)
        {
            try { ArcBurnerAnim.NoteFinished(machine); }
            catch (Exception e) { ArcLog.Error("burner finish patch failed", e); }
        }
    }

    [HarmonyPatch(typeof(StoreUIManager), "Update")]
    internal static class ArcTickPatch
    {
        private static void Postfix()
        {
            try { ArcBurnerAnim.Tick(); }
            catch (Exception e) { ArcLog.Error("arcade tick failed", e); }
            // 日程不在这里推：它只由真实存档读入与宿主 StoreEventManager.OnDayStart 触发，
            // 没有每帧/每秒轮询兜底（那会把读档顺序与真实日推进混成一个）。
            // 热重载后引擎可能重建物品目录，导致我们的工厂静默消失（柜台上一排问号）。
            // 这里每 2 秒自查一次，缺了就补注册。
            try { ArcRegistry.KeepAlive(); }
            catch (Exception e) { ArcLog.Error("arcade registry tick failed", e); }
        }
    }
}
