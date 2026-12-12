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
        private bool _typesAudited;

        public void Init(ModManifest manifest)
        {
            try
            {
                ArcCore.SetVersion(manifest);
                ArcLog.Init(manifest);
                ArcLog.Info("Init v" + ArcCore.Version + " (" + ModId + ")");

                // 先补磁盘贴图：ModLoader 只在加载那一刻扫一次 Textures，
                // 之后补进目录的新图（新立绘 / 新图标）必须由我们自己补读。
                ArcAssets.EnsureFromDisk("init");
                // 物品类型本地化自检推迟至 OnGameLoaded 首次执行，避免 Init 阶段本地化表未就绪误报。
                EnsureRegistered();

                // 已注册的对外内容先做完，再处理「外来 manifest」这条岔路 ——
                // 万一某个第三方模组的文件夹排在 Mods 前面被先加载，也不能让它把本模组的注册整个跳过去。
                // （第三方模组把我们的 DLL 一起打包进自己文件夹时，原版 ModLoader 会按它自己的 manifest.ID
                // 另建一个 Harmony 实例、把同一批补丁再打一遍 —— Postfix 跑两次，展柜估价这类数值会翻倍。）
                if (manifest != null && !string.IsNullOrEmpty(manifest.ID) && manifest.ID != ModId)
                {
                    ArcLog.Warn("foreign manifest '" + manifest.ID + "' loaded this assembly; dropped Harmony instance mod." + manifest.ID);
                    try { new HarmonyLib.Harmony("mod." + manifest.ID).UnpatchAll("mod." + manifest.ID); }
                    catch (Exception e) { ArcLog.Error("unpatch foreign harmony instance failed", e); }
                }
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
            ShutdownAll(destroyViews: true);
            ArcLog.Info("OnDisable");
        }

        public void HotReloadPrepare()
        {
            ShutdownAll(destroyViews: true);
            ArcPortrait.Invalidate();
            ArcLog.Info("HotReloadPrepare");
        }

        private void ShutdownAll(bool destroyViews)
        {
            // P2-5：具名反注册账本 —— 单步隔离捕获并带名称打日志，杜绝前一步抛错拖垮后续退订
            Release("ModHook.OnGameLoadedNormal", () =>
            {
                if (_hookedLoaded)
                {
                    ModHook.OnGameLoadedNormal -= OnGameLoaded;
                    _hookedLoaded = false;
                }
            });
            _registered = false;
            Release("ArcTypes.InterestTypes", ArcTypes.UnregisterInterestTypes);
            Release("ArcDiscs", ArcDiscs.Unregister);
            Release("ArcHardware", ArcHardware.Unregister);
            Release("ArcShowcase", ArcShowcase.Unregister);
            Release("ArcMachines", ArcMachines.Unregister);
            Release("ArcStorage", ArcStorage.Unregister);
            Release("ArcSigns", ArcSigns.Unregister);
            Release("ArcRefurbish", ArcRefurbish.Unregister);
            Release("ArcRepair", ArcRepair.Unregister);
            Release("ArcMarket", ArcMarket.Unregister);
            Release("ArcPerks", ArcPerks.Unregister);
            Release("ArcClients", ArcClients.Unregister);
            Release("ArcSilverWolf", ArcSilverWolf.Unregister);
            Release("ArcPiracy", ArcPiracy.Unregister);
            Release("ArcInterop", ArcInterop.Unregister);
            Release("ArcRegistry", ArcRegistry.Shutdown);
            Release("ArcPortraitAnim", ArcPortraitAnim.ResetSessionState);
            Release("ArcExpressions", ArcExpressions.ResetSessionState);
            Release("ArcLabeler", ArcLabeler.ResetSessionState);
            Release(destroyViews ? "ArcInspect.DisposeView" : "ArcInspect.Hide", () =>
            {
                if (destroyViews) ArcInspect.DisposeView();
                else ArcInspect.Hide();
            });
            Release("ArcBurnerAnim", ArcBurnerAnim.Clear);
            Release("ArcNewspaperArt", ArcNewspaperArt.Clear);
        }

        private static void Release(string name, Action action)
        {
            if (action == null) return;
            try { action(); }
            catch (Exception e) { ArcLog.Error("shutdown release failed [" + name + "]", e); }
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
            // 私有兴趣标签先登记进原版 UI 白名单（TypeHelper.ALL_TYPES_LIST 只做渲染过滤、不参与判定），
            // 否则交易面板的「兴趣」行画不出来；配对的显示名/配色由 ArcTypeDisplayNamePatch 接管。
            ArcTypes.RegisterInterestTypes();
            ArcDiscs.Register();
            ArcHardware.Register();
            // 展柜派单记忆必须按「玩家世界」隔离：挂上载入 / 新游戏 hook 重置，
            // 否则两个存档同一天的抽签结论会互相串（见 ArcShowcase.Register）。
            ArcShowcase.Register();
            ArcMachines.Register();
            ArcStorage.Register();
            ArcSigns.Register();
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
            ArcInterop.Register();
            _registered = true;
        }

        private void OnGameLoaded()
        {
            try
            {
                ArcLog.Info("OnGameLoadedNormal -> re-register items");
                if (!_typesAudited)
                {
                    _typesAudited = true;
                    ArcTypes.Audit();
                }
                // 换档/读档统一重置进程内瞬态，防止跨档污染（ArcPiracy.ResetRuntime 与 ArcMarket.RunDay 已由各自 OnGameLoadedNormal 订阅执行，此处不双跑）
                ArcIntel.Reset();
                ArcMachines.ResetSessionState();
                ArcRepair.OnWorldLoaded();
                ArcPortraitAnim.ResetSessionState();
                ArcExpressions.ResetSessionState();
                ArcLabeler.ResetSessionState();
                ArcNewspaperArt.Clear();
                ArcInspect.Hide();

                // 统一由 ArcRegistry 一次性同步全部已登记模块到活体目录（消除 6 处重复样板）
                ArcRegistry.SyncLiveDirectory();
                // 立绘会被游戏重建的 SpriteDict 丢掉，读档后补注册一次（含银狼 4 张 + 散客 8 张）
                ArcPortrait.Register();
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
        private static string _version = "0.2.2";
        internal static string Version { get { return _version; } }
        internal static string ModId { get { return ArcadeMod.ModId; } }

        internal static void SetVersion(ModManifest manifest)
        {
            if (manifest != null && !string.IsNullOrEmpty(manifest.ModVersion))
                _version = manifest.ModVersion;
        }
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
