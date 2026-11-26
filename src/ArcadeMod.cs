using System;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 深空电玩 · 二手游戏店 —— 独立模组入口。
    ///
    /// 刻意与角色模组（深空当铺 · 可能是群友）**零耦合**：
    ///   · 自己的 ModId / 命名空间 / 日志前缀
    ///   · 不引用角色模组的任何类型，可单独启用、停用、订阅、卸装
    ///   · 共用约定只有"物品都从 Textures/Items 加载、走 ModItemDirectory 注册"这类引擎级规则
    /// </summary>
    public class ArcadeMod : IMod
    {
        /// <summary>物品贴图与 PaperUI 资源都以这个 id 为命名空间。</summary>
        internal const string ModId = "deepspace_arcade";

        private bool _registered;
        private bool _hookedLoaded;

        public void Init(ModManifest manifest)
        {
            try
            {
                ArcLog.Init(manifest);
                ArcLog.Info("Init v" + ArcCore.Version + " (" + ModId + ")");
                // 先补磁盘贴图：ModLoader 只在加载那一刻扫一次 Textures，
                // 之后补进目录的新图（新立绘 / 新图标）必须由我们自己补读。
                ArcAssets.EnsureFromDisk("init");
                // 物品类型自检：逐个打印「类型常量 = 中文译名」，
                // 任何一条不是原版合法类型都会当场报错（真机蓝字 [Translation Error] 的根因）。
                ArcTypes.Audit();
                EnsureRegistered();
            }
            catch (Exception e) { ArcLog.Error("Init failed", e); }
        }

        public void OnEnable()
        {
            try
            {
                EnsureRegistered();
                ArcLog.Info("OnEnable");
            }
            catch (Exception e) { ArcLog.Error("OnEnable failed", e); }
        }

        public void OnDisable()
        {
            if (_hookedLoaded)
            {
                ModHook.OnGameLoadedNormal -= OnGameLoaded;
                _hookedLoaded = false;
            }
            _registered = false;
            ArcInspect.Hide();
            ArcBurnerAnim.Clear();
            ArcNewspaperArt.Clear();
            ArcLog.Info("OnDisable");
        }

        public void HotReloadPrepare()
        {
            if (_hookedLoaded)
            {
                ModHook.OnGameLoadedNormal -= OnGameLoaded;
                _hookedLoaded = false;
            }
            _registered = false;
            ArcInspect.Hide();
            ArcBurnerAnim.Clear();
            ArcNewspaperArt.Clear();
            ArcPortrait.Invalidate();
            ArcLog.Info("HotReloadPrepare");
        }

        public void HotReloadActivate()
        {
            try
            {
                _registered = false;

                // 顺序要紧：热重载换的是程序集，**引擎不会重扫贴图目录**。
                // 所以先把 disk 上新增的 PNG 补进 mod.Textures / mod.Sprites，
                // 再走 EnsureRegistered —— 这样 ArcPortrait.Register() 与
                // 物品工厂的 SetSpriteAndShapeFromMod 都能立刻拿到图，
                // 不会出现"代码是 0.2.0、立绘还是路人脸"。
                ArcAssets.EnsureFromDisk("hot reload");
                ArcPortrait.Invalidate();

                EnsureRegistered();
                // 引擎侧的物品目录可能在我们注册之后又被重建过 —— 立刻自查一次。
                ArcRegistry.ForceNow("hot reload");
                ArcBurnerAnim.TrackExisting();
                ArcLog.Info("HotReloadActivate");
            }
            catch (Exception e) { ArcLog.Error("HotReloadActivate failed", e); }
        }

        private void EnsureRegistered()
        {
            if (!_hookedLoaded)
            {
                // 关键：模组 Init 时场景里还没有 ModItemDirectory，注册会静默失败。
                // 这里挂上游戏载入完成，等目录就绪后再补一次。
                try
                {
                    ModHook.OnGameLoadedNormal += OnGameLoaded;
                    _hookedLoaded = true;
                }
                catch (Exception e) { ArcLog.Error("hook OnGameLoadedNormal failed", e); }
            }

            if (_registered) return;
            ArcDiscs.Register();
            ArcHardware.Register();
            // 展柜派单记忆必须按「玩家世界」隔离：挂上载入 / 新游戏 hook 重置，
            // 否则两个存档同一天的抽签结论会互相串（见 ArcShowcase.Register）。
            ArcShowcase.Register();
            ArcMachines.Register();
            ArcStorage.Register();
            ArcRefurbish.Register();
            // 第三批「概率维修」：专用维修零件的工厂 + 目标交互。
            // 它不注册新来客、不碰既有整备/抛光，故障记录挂在机器物件自身的 state 上。
            ArcRepair.Register();
            ArcRelease.Hook();
            ArcMarket.Register();
            ArcPerks.Register();
            ArcClients.Register();
            ArcSilverWolf.Register();
            // 盗版罚没（第四批）：独立台账 + 两位独立来客 + 四处旁听接缝。
            // 它的账走 itemDisplayNameCache 里自己的私有键，和 silver wolf / 行情的键互不覆盖。
            ArcPiracy.Register();
            ArcPortrait.Register();
            // 顾客立绘：八张半身像塞进 SpriteDict（规格照群友模组的 DspPortrait，世界高 1.54）
            ArcNpcPortraits.Register();
            _registered = true;
        }

        private void OnGameLoaded()
        {
            try
            {
                ArcLog.Info("OnGameLoadedNormal -> re-register items");
                // 情报报价只属于某一个存档的某一天：换档/读档先把进程内那份丢掉。
                ArcIntel.Reset();
                // 罚没的一次性执行开关（原版终局优先、裁决至多一次、保释提交锁）不能跨档复活；
                // 台账本身跟着存档走，这里**不**清账。
                ArcPiracy.ResetRuntime();
                ArcDiscs.RegisterIntoLive();
                ArcHardware.RegisterIntoLive();
                ArcMachines.RegisterIntoLive();
                ArcStorage.RegisterIntoLive();
                ArcRefurbish.RegisterIntoLive();
                ArcRepair.RegisterIntoLive();
                ArcRelease.Refresh(ArcMarket.Today());
                // 立绘会被游戏重建的 SpriteDict 丢掉，读档后补注册一次
                ArcPortrait.Register();
                ArcNpcPortraits.Register();
                // 物品目录同理：读档会重建目录实例，工厂没补回去就会全变成空白占位物品
                ArcRegistry.ForceNow("game loaded");
                ArcBurnerAnim.Clear();
                ArcBurnerAnim.TrackExisting();
            }
            catch (Exception e) { ArcLog.Error("OnGameLoaded re-register failed", e); }
        }
    }

    internal static class ArcCore
    {
        // 与 manifest.xml 的版本号保持一致
        internal const string Version = "0.2.0";
        internal static string ModId { get { return ArcadeMod.ModId; } }
    }

    /// <summary>本模组独立日志（只用引擎日志，零外部依赖）。</summary>
    internal static class ArcLog
    {
        private const string Prefix = "[Arcade] ";

        internal static void Init(ModManifest manifest) { }

        internal static void Info(string msg)
        {
            try { UnityEngine.Debug.Log(Prefix + msg); } catch { }
        }

        internal static void Warn(string msg)
        {
            try { UnityEngine.Debug.LogWarning(Prefix + msg); } catch { }
        }

        internal static void Error(string msg, Exception e = null)
        {
            try { UnityEngine.Debug.LogError(Prefix + (e == null ? msg : msg + " :: " + e)); } catch { }
        }
    }
}
