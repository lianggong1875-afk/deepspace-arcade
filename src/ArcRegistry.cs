using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 物品注册表自愈。
    ///
    /// 为什么必须有它（真机踩出来的、代价最大的一条）：
    ///   `ModItemDirectory`（= <c>DirectoryMaster</c> 里那个 ItemDirectory）是**引擎侧对象**，
    ///   它的字典只在 `InitDirectory()` 里发一次 `ModHook.OnModItemDirectoryInit`。
    ///   热重载换掉程序集之后，只要引擎那边把目录重建/重扫一次，
    ///   我们先前 Add 进去的工厂就**不在了** —— 于是：
    ///     · `DirectoryMaster.Item("gd_blank")` 不再走我们的工厂，返回一个**空白占位物品**
    ///       （name 为空、贴图是 "Items/itematlas:unknown" 的紫色问号、价格为 0）；
    ///     · 银狼供货照旧"上货成功"，柜台上却是一排问号；
    ///     · 这不是贴图缺失，是**目录注册丢了**，只看贴图字典会一路查到死。
    ///
    /// 所以这里做一件很便宜的事：每 2 秒看一眼自己的代表 id 还在不在，
    /// 不在就把全部条目重新注册一遍。开销是一次字典查找，收益是"热重载后永远自愈"。
    /// </summary>
    internal static class ArcRegistry
    {
        /// <summary>代表 id：覆盖光盘 / 耗材 / 硬件 / 机器 / 维修零件 / 霓虹灯牌六类，任一丢失即判定目录失效。</summary>
        private static readonly string[] ProbeIds =
        {
            ArcDiscs.IdBlank,
            ArcRefurbish.IdRefurbKit,
            "hw_console",
            ArcMachines.IdBurner,
            ArcRepair.IdPart,
            ArcSigns.IdSignGame,
            ArcSigns.IdSignHardware,
        };

        private const float CheckIntervalSeconds = 2f;

        private static float _nextCheck;
        private static int _healCount;
        private static bool _dirHooked;
        private static ModItemDirectory _liveDir;
        private static readonly List<Action<ItemDirectory>> _registrars = new List<Action<ItemDirectory>>();

        /// <summary>
        /// 统一登记一个物品模块的目录注册器（收拢原先分散在 6 个文件里的 OnModItemDirectoryInit / _liveDir 样板）。
        /// </summary>
        internal static void RegisterModule(Action<ItemDirectory> registrar)
        {
            if (registrar == null) return;
            if (!_registrars.Contains(registrar)) _registrars.Add(registrar);
            InstallHooks();
            ModItemDirectory dir = ResolveRegisteredModDirectory();
            if (!ReferenceEquals(dir, null)) registrar(dir);
            else registrar(null);   // 即使引擎目录未就绪，也先把工厂录进 Factories 权威表
        }

        internal static void InstallHooks()
        {
            if (_dirHooked) return;
            ModHook.OnModItemDirectoryInit += OnDirectoryInit;
            _dirHooked = true;
        }

        internal static void UninstallHooks()
        {
            if (_dirHooked)
            {
                ModHook.OnModItemDirectoryInit -= OnDirectoryInit;
                _dirHooked = false;
            }
            _liveDir = null;
            _registrars.Clear();
        }

        private static void OnDirectoryInit(ModItemDirectory dir)
        {
            if (ReferenceEquals(dir, null)) return;
            _liveDir = dir;
            AddTo(dir);
        }

        /// <summary>
        /// 返回真正登记在 DirectoryMaster 中的 ModItemDirectory。
        /// 严禁把未入册的场景黑洞目录（AddDirectory 拒收的重复实例）当成目标去调 Add()，
        /// 否则原版 Directory.Add 会先调 DirectoryMaster.Remove 清空真正在册目录里的工厂！
        /// </summary>
        private static ModItemDirectory ResolveRegisteredModDirectory()
        {
            System.Collections.Generic.List<ItemDirectory> registered = RegisteredItemDirectories();
            for (int i = 0; i < registered.Count; i++)
            {
                ModItemDirectory modDir = registered[i] as ModItemDirectory;
                if (!ReferenceEquals(modDir, null))
                {
                    _liveDir = modDir;
                    return modDir;
                }
            }

            // 仅当 DirectoryMaster 尚未登记任何 ModItemDirectory 时，才尝试收编当前场景中的实例。
            ModItemDirectory sceneDir = UnityEngine.Object.FindObjectOfType<ModItemDirectory>();
            if (!ReferenceEquals(sceneDir, null) && DirectoryMaster.AddDirectory<GameItem>(sceneDir))
            {
                _liveDir = sceneDir;
                return sceneDir;
            }
            return null;
        }

        /// <summary>将全部已登记模块一次性同步进 DirectoryMaster 真正在册的 ModItemDirectory（读档/热重载调用）。</summary>
        internal static void SyncLiveDirectory()
        {
            ModItemDirectory dir = ResolveRegisteredModDirectory();
            if (ReferenceEquals(dir, null)) return;
            AddTo(dir);
        }

        /// <summary>
        /// 本模组自己的物品工厂表（id → 工厂）。
        ///
        /// 这是整个模组**最权威**的一份注册：不管引擎的目录表被重建、被清空、被拒收，
        /// 只要这份表还在，物品就一定造得出来（见 <see cref="ArcItemFactoryPatch"/>）。
        /// 引擎那次写入同样必须稳定有效，供第三方模组（如 Proper Signboards）查 DirectoryMaster.Has。
        /// </summary>
        internal static readonly Dictionary<string, Func<GameItem>> Factories =
            new Dictionary<string, Func<GameItem>>();

        /// <summary>登记一个物品工厂：既记进自己的表，也安全写入真正在册的引擎目录字典。</summary>
        internal static void Add(ItemDirectory dir, string id, Func<GameItem> factory)
        {
            if (string.IsNullOrEmpty(id) || factory == null) return;
            Factories[id] = factory;
            try
            {
                // 必须用 ReferenceEquals：换场景/F7 回档后在册目录已被 Unity Destroy，Unity == null 会误判为 null。
                if (ReferenceEquals(dir, null) || dir.factoryDictionary == null) return;
                // 直接原子覆写 factoryDictionary：不经过 Directory.Add 内部的 DirectoryMaster.Remove，
                // 彻底避免误删其他在册目录或出现短暂空窗期。
                dir.factoryDictionary[id] = factory;
            }
            catch (Exception e)
            {
                ArcLog.Warn("registry add to engine directory failed (" + id + "): " + e.Message);
            }
        }

        /// <summary>本模组是否拥有这个 id。</summary>
        internal static bool IsOurs(string id)
        {
            return !string.IsNullOrEmpty(id) && Factories.ContainsKey(id);
        }

        /// <summary>用我们自己的工厂造一件（取不到返回 null）。</summary>
        internal static GameItem Build(string id)
        {
            Func<GameItem> f;
            if (string.IsNullOrEmpty(id) || !Factories.TryGetValue(id, out f) || f == null) return null;
            try { return f(); }
            catch (Exception e)
            {
                ArcLog.Error("registry build failed: " + id, e);
                return null;
            }
        }

        /// <summary>目录里是否已经缺少我们的条目。</summary>
        internal static bool Missing()        {
            try
            {
                for (int i = 0; i < ProbeIds.Length; i++)
                {
                    string id = ProbeIds[i];
                    if (string.IsNullOrEmpty(id)) continue;
                    if (!DirectoryMaster.Has<GameItem>(id)) return true;
                }
            }
            catch (Exception e)
            {
                ArcWarnOnce("registry probe failed: " + e.Message);
                return false;
            }
            return false;
        }

        /// <summary>每帧心跳（由 ArcTickPatch 代跑，内部自己限频到 2 秒一次）。</summary>
        internal static void KeepAlive()
        {
            if (Time.time < _nextCheck) return;
            _nextCheck = Time.time + CheckIntervalSeconds;
            if (!Missing()) return;
            ReRegister("heartbeat");
        }

        /// <summary>立刻补一次（热重载激活 / 读档后调用，不等心跳）。</summary>
        internal static void ForceNow(string reason)
        {
            _nextCheck = Time.time + CheckIntervalSeconds;
            if (!Missing()) return;
            ReRegister(reason);
        }

        /// <summary>
        /// 把各模块的物品条目重新塞进**当前场景里所有** <see cref="ModItemDirectory"/> 实例，
        /// 以及 <see cref="DirectoryMaster"/> 真正登记过的那几个目录实例。
        ///
        /// 为什么两个来源都要写：
        ///   `DirectoryMaster.AddDirectory` 对**同一类型**只收第一个 —— 换场景/热重载后
        ///   新出现的 ModItemDirectory 会被拒绝登记（连 InitDirectory 都不会跑），
        ///   于是"往场景里找到的那个目录加条目"等于写进黑洞；
        ///   而 `DirectoryMaster.Create` 遍历的恰恰是**登记列表里那些**（哪怕宿主对象已销毁，
        ///   C# 侧对象仍在、加进去照样生效）。
        /// 两个来源都补一遍，"目录到底是谁"这个问题就再也咬不到我们。
        /// </summary>
        internal static void ReRegister(string reason)
        {
            int sceneDirs = 0, regDirs = 0;
            bool spawned = false;
            try
            {
                // 优先写入 DirectoryMaster 里真正在册的 ModItemDirectory（必须用 ReferenceEquals 防 Unity fake-null）。
                System.Collections.Generic.List<ItemDirectory> registered = RegisteredItemDirectories();
                for (int i = 0; i < registered.Count; i++)
                {
                    ModItemDirectory modDir = registered[i] as ModItemDirectory;
                    if (ReferenceEquals(modDir, null)) continue;
                    if (AddTo(modDir))
                    {
                        _liveDir = modDir;
                        regDirs++;
                    }
                }

                // 仅当在册列表里还没有 ModItemDirectory 时，才尝试收编当前场景中的实例（严禁写入被拒收的黑洞目录）。
                if (regDirs == 0)
                {
                    ModItemDirectory[] found = UnityEngine.Object.FindObjectsOfType<ModItemDirectory>(true);
                    if (found != null)
                    {
                        for (int i = 0; i < found.Length; i++)
                        {
                            if (ReferenceEquals(found[i], null)) continue;
                            if (DirectoryMaster.AddDirectory<GameItem>(found[i]))
                            {
                                if (AddTo(found[i]))
                                {
                                    _liveDir = found[i];
                                    sceneDirs++;
                                }
                                ArcLog.Info("registry: registered a live ModItemDirectory into DirectoryMaster");
                                break;
                            }
                        }
                    }
                }

                // 兜底：既没有在册目录也没有可收编的场景目录时，才自己造一个（绝不重复造）
                if (regDirs == 0 && sceneDirs == 0 && Missing())
                {
                    ModItemDirectory fresh = SpawnDirectory();
                    if (!ReferenceEquals(fresh, null))
                    {
                        DirectoryMaster.AddDirectory<GameItem>(fresh);
                        if (AddTo(fresh)) _liveDir = fresh;
                        spawned = true;
                    }
                }
                else
                {
                    CleanupSpawned();
                }

                ArcPortrait.Register();
                _healCount++;
                ArcLog.Info("registry self-heal #" + _healCount + " (" + reason
                            + ", sceneDirs=" + sceneDirs + ", registeredDirs=" + regDirs
                            + ", spawned=" + spawned + ", hasItemNow=" + HasProbeItem() + ")");
            }
            catch (Exception e)
            {
                ArcLog.Error("registry re-register failed", e);
            }
        }

        private static bool HasProbeItem()
        {
            return !Missing();
        }

        /// <summary>造一个干净的物品目录宿主，让引擎把它收编进 DirectoryMaster。</summary>
        private static ModItemDirectory _spawned;

        private static ModItemDirectory SpawnDirectory()
        {
            try
            {
                if (_spawned != null) return _spawned;
                GameObject go = new GameObject("ArcadeRegistryDirectory");
                UnityEngine.Object.DontDestroyOnLoad(go);
                _spawned = go.AddComponent<ModItemDirectory>();
                if (_spawned == null)
                {
                    UnityEngine.Object.Destroy(go);
                    return null;
                }
                return _spawned;
            }
            catch (Exception e)
            {
                ArcLog.Warn("registry: spawn directory failed: " + e.Message);
                return null;
            }
        }

        /// <summary>把之前调试期多造出来的目录宿主收掉（只留自己记着的那一个）。</summary>
        private static void CleanupSpawned()
        {
            ModItemDirectory[] all = UnityEngine.Object.FindObjectsOfType<ModItemDirectory>(true);
            if (all == null || all.Length == 0) return;
            int kept = 0;
            for (int i = 0; i < all.Length; i++)
            {
                ModItemDirectory d = all[i];
                if (d == null || d.gameObject.name != "ArcadeRegistryDirectory") continue;
                if (ReferenceEquals(d, _spawned) && kept == 0) { kept = 1; continue; }
                UnityEngine.Object.Destroy(d.gameObject);
            }
        }

        internal static void Shutdown()
        {
            UninstallHooks();
            if (_spawned != null)
            {
                try { UnityEngine.Object.Destroy(_spawned.gameObject); }
                catch (Exception e) { ArcLog.Error("registry: destroy spawned dir failed", e); }
                _spawned = null;
            }
        }

        private static bool AddTo(ItemDirectory dir)
        {
            // 注意：这里**不能用 dir == null**！
            // DirectoryMaster 里登记的那些目录组件在换场景 / 热重载后大多是"已销毁但还在册"的实例，
            // UnityEngine.Object 的 == 重载会把它们判成 null，于是正好跳过最该补的那一个。
            if (ReferenceEquals(dir, null)) return false;
            try
            {
                if (_registrars.Count > 0)
                {
                    for (int i = 0; i < _registrars.Count; i++)
                        _registrars[i](dir);
                }
                else
                {
                    ArcDiscs.RegisterEntries(dir);
                    ArcHardware.RegisterEntries(dir);
                    ArcMachines.RegisterEntries(dir);
                    ArcStorage.RegisterEntries(dir);
                    ArcSigns.RegisterEntries(dir);
                    ArcRefurbish.RegisterEntries(dir);
                    ArcRepair.RegisterEntries(dir);
                }
                return true;
            }
            catch (Exception e)
            {
                ArcLog.Warn("registry add to dir failed: " + e.Message);
                return false;
            }
        }

        /// <summary>
        /// 读 `DirectoryMaster.singletonInstance`（private static Dictionary&lt;Type, List&lt;object&gt;&gt;），
        /// 取出真正登记在册的 GameItem 目录实例。
        /// </summary>
        internal static System.Collections.Generic.List<ItemDirectory> RegisteredItemDirectories()
        {
            var result = new System.Collections.Generic.List<ItemDirectory>();
            try
            {
                object dictObj = ModReflect.GetStatic<object>(typeof(DirectoryMaster), "singletonInstance");
                if (dictObj == null) return result;

                System.Collections.IDictionary dict = dictObj as System.Collections.IDictionary;
                if (dict == null) return result;

                foreach (System.Collections.DictionaryEntry entry in dict)
                {
                    Type key = entry.Key as Type;
                    if (key == null || key != typeof(GameItem)) continue;
                    System.Collections.IEnumerable inner = entry.Value as System.Collections.IEnumerable;
                    if (inner == null) continue;
                    foreach (object o in inner)
                    {
                        ItemDirectory d = o as ItemDirectory;
                        // 同理：已销毁的目录组件才是 DirectoryMaster 真正还会遍历的那些，必须收下
                        if (!ReferenceEquals(d, null)) result.Add(d);
                    }
                }
            }
            catch (Exception e)
            {
                ArcLog.Warn("registry: read DirectoryMaster failed: " + e.Message);
            }
            return result;
        }

        /// <summary>已经自愈过几次（探针可读）。</summary>
        internal static int HealCount { get { return _healCount; } }

        private static string _lastWarn;
        private static void ArcWarnOnce(string msg)
        {
            if (msg == _lastWarn) return;
            _lastWarn = msg;
            ArcLog.Warn(msg);
        }
    }

    /// <summary>
    /// 物品生成本身的兜底接管。
    ///
    /// `DirectoryMaster.Item(id)` 的流程是：查目录表 → 查到就跑工厂 → 查不到就**打一条警告
    /// 并返回一个空白占位物品**（名字空、紫色问号贴图、价格 0）。
    /// 热重载之后目录表并不总是还能找到我们（引擎那边是"按类型只收第一个 + InitDirectory 只发一次"，
    /// 换实例/换场景时非常容易掉），于是柜台上就出现一排问号，功能看着像坏了但其实物品根本没被造出来。
    ///
    /// 所以这里给 `DirectoryMaster.Item` 加后置：只要 id 是本模组的，而引擎给出的结果
    /// 不是我们的东西（空白占位 / 别的来源），就**用我们自己的工厂造一件**顶上，
    /// 并把引擎原本会做的收尾（归属、唯一 id、许可证回调）照做一遍。
    /// 这样"能不能造出电玩物品"就不再依赖引擎目录表的健康状态。
    /// </summary>
    // ★ 必须显式指定参数类型：DirectoryMaster.Item **有两个同名方法**
    //     public static GameItem Item(string identifier, bool isOwned = true)
    //     public static GameItem Item<K>(K identifier) where K : Enum      ← 泛型重载
    //   只写 [HarmonyPatch(typeof(DirectoryMaster), "Item")] 会让 Harmony 解析目标时抛
    //   HarmonyException: Ambiguous match ... AmbiguousMatchException，
    //   整个 Harmony.PatchAll 失败 → 模组 Init 一个都不会跑 → 游戏里"模组没加载"。
    //   （真机 Player.log 实证：Error: AmbiguousMatchException (Harmony patching or Init)）
    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(DirectoryMaster), "Item", new Type[] { typeof(string), typeof(bool) })]
    internal static class ArcItemFactoryPatch
    {
        private static void Postfix(string identifier, bool isOwned, ref GameItem __result)
        {
            try
            {
                if (string.IsNullOrEmpty(identifier)) return;
                if (!ArcRegistry.IsOurs(identifier)) return;

                // 引擎已经造对了（正常路径）就不插手
                if (__result != null && __result.useSpriteFromMod
                    && __result.spriteAtlasPath == ArcCore.ModId) return;

                // 用**宿主原有材料图**做开发占位的物品（维修零件就是这一类）不是 mod 贴图，
                // 单看 atlas 会把它误判成"引擎返回的空白占位"。私有标记才是权威：
                // 有它就说明这件确实是我们的工厂造出来的，不再重造第二件。
                if (__result != null && __result.IsTag(ArcRepair.TagModItem)) return;

                GameItem mine = ArcRegistry.Build(identifier);
                if (mine == null) return;

                mine.identifier = identifier;
                mine.identifierName = TagSystem.StringToDisplayString(identifier);
                GeneralHelper.SetItemOwned(mine, isOwned);
                if (mine.uniqueId == 0 && PlayerStore.HasInstance)
                    mine.uniqueId = PlayerStore.Instance.GetUniqueID();
                PermitHelper.OnNewItemCreated(mine);

                if (__result != null && !ReferenceEquals(__result, mine))
                    __result.Destroy();
                __result = mine;
            }
            catch (Exception e)
            {
                ArcLog.Error("arcade item factory fallback failed: " + identifier, e);
            }
        }
    }

    /// <summary>
    /// P1-3 / P2-2：读档旧档节点清理与迁移（SaveManager.DecodeNodes Prefix）。
    /// 仅对显式确认已下线的 RetiredItemIds 做级联节点摘除（同步清理父节点 childItems / childItemInventoryNode
    /// 平行列表防 KeyNotFoundException），并支持旧 ID 重命名映射，绝不误伤原版或其他模组物品。
    /// </summary>
    [HarmonyPriority(Priority.High)]
    [HarmonyPatch(typeof(SaveManager), "DecodeNodes", new Type[] { typeof(List<SaveItemNode>) })]
    internal static class ArcDecodeNodesMigrationPatch
    {
        // 显式确认已下线的历史物品 ID（追加后自动在读档前无损清理）
        private static readonly HashSet<string> RetiredItemIds = new HashSet<string>(StringComparer.Ordinal);

        // 旧物品 ID → 新物品 ID 无损改名表（按需登记）
        private static readonly Dictionary<string, string> RenamedItemIds = new Dictionary<string, string>(StringComparer.Ordinal);

        private static void Prefix(List<SaveItemNode> savedItems)
        {
            if (savedItems == null || savedItems.Count == 0) return;
            try
            {
                // 旧档坏灯牌无损自愈：早期版本博士摆卖灯牌曾绕过 DirectoryMaster.Item 导致 identifier 为空，
                // 读档前按贴图归属还原真实 ID，使 Proper Signboards 与展示柜均恢复正常识别。
                for (int i = 0; i < savedItems.Count; i++)
                {
                    SaveItemNode node = savedItems[i];
                    if (node == null || !string.IsNullOrEmpty(node.identifier)) continue;
                    if (node.spriteAtlasPath == ArcCore.ModId
                        && (node.spritePath == ArcSigns.IdSignGame || node.spritePath == ArcSigns.IdSignHardware))
                    {
                        node.identifier = node.spritePath;
                        ArcLog.Info("save migration repaired null-id sign: " + node.identifier);
                    }
                }

                if (RenamedItemIds.Count > 0)
                {
                    for (int i = 0; i < savedItems.Count; i++)
                    {
                        SaveItemNode node = savedItems[i];
                        string nextId;
                        if (node != null && !string.IsNullOrEmpty(node.identifier)
                            && RenamedItemIds.TryGetValue(node.identifier, out nextId))
                        {
                            ArcLog.Info("save migration rename: " + node.identifier + " -> " + nextId);
                            node.identifier = nextId;
                        }
                    }
                }

                if (RetiredItemIds.Count == 0) return;
                DropRetiredCascade(savedItems, RetiredItemIds);
            }
            catch (Exception e) { ArcLog.Error("DecodeNodes migration prefix failed", e); }
        }

        internal static int DropRetiredCascade(List<SaveItemNode> nodes, HashSet<string> retiredIds)
        {
            if (nodes == null || nodes.Count == 0 || retiredIds == null || retiredIds.Count == 0) return 0;

            HashSet<long> dropUuids = new HashSet<long>();
            Dictionary<long, SaveItemNode> byUuid = new Dictionary<long, SaveItemNode>(nodes.Count);
            for (int i = 0; i < nodes.Count; i++)
            {
                SaveItemNode n = nodes[i];
                if (n == null) continue;
                byUuid[n.uuid] = n;
                if (!string.IsNullOrEmpty(n.identifier) && retiredIds.Contains(n.identifier))
                    dropUuids.Add(n.uuid);
            }
            if (dropUuids.Count == 0) return 0;

            // 级联收集被摘除容器节点的所有后代 uuid，避免留下悬空子树
            List<long> queue = new List<long>(dropUuids);
            for (int qi = 0; qi < queue.Count; qi++)
            {
                SaveItemNode cur;
                if (!byUuid.TryGetValue(queue[qi], out cur) || cur.childItems == null) continue;
                for (int i = 0; i < cur.childItems.Count; i++)
                {
                    long cid = cur.childItems[i];
                    if (dropUuids.Add(cid)) queue.Add(cid);
                }
            }

            // 同步裁剪所有保留父节点的 childItems 与 childItemInventoryNode 平行列表
            for (int i = 0; i < nodes.Count; i++)
            {
                SaveItemNode n = nodes[i];
                if (n == null || dropUuids.Contains(n.uuid) || n.childItems == null || n.childItems.Count == 0) continue;
                for (int j = n.childItems.Count - 1; j >= 0; j--)
                {
                    if (!dropUuids.Contains(n.childItems[j])) continue;
                    n.childItems.RemoveAt(j);
                    if (n.childItemInventoryNode != null && j < n.childItemInventoryNode.Count)
                        n.childItemInventoryNode.RemoveAt(j);
                }
            }

            int removed = 0;
            for (int i = nodes.Count - 1; i >= 0; i--)
            {
                SaveItemNode n = nodes[i];
                if (n != null && dropUuids.Contains(n.uuid))
                {
                    nodes.RemoveAt(i);
                    removed++;
                }
            }
            if (removed > 0) ArcLog.Info("save migration dropped retired nodes: " + removed);
            return removed;
        }
    }
}
