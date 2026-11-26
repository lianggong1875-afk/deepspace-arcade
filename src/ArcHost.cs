using UnityEngine;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 宿主访问统一守卫：安全读取 PlayerStore / 天数 / 店内就绪态 / Unity 假 null 检测，
    /// 彻底避免在未进档或主菜单阶段裸读 PlayerStore.Instance 触发半初始化实例化。
    /// </summary>
    internal static class ArcHost
    {
        /// <summary>仅当 PlayerStore 已真实初始化时返回实例，否则返回 null。</summary>
        internal static PlayerStore Store => PlayerStore.HasInstance ? PlayerStore.Instance : null;

        /// <summary>当前是否处于可交互的店内存档内（标准五层就绪链）。</summary>
        internal static bool IsStoreReady =>
            PlayerStore.HasInstance
            && EmporiumEntry.Instance != null
            && EmporiumEntry.Instance.invElement != null
            && StoreUIManager.Instance != null
            && PlayerStore.Instance.playerLocation == 0
            && (MapUIManager.Instance == null || !MapUIManager.Instance.IsOutside);

        /// <summary>安全读取当前天数（未就绪时返回 fallback）。</summary>
        internal static int Day(int fallback = 0)
        {
            return StoreStation.Instance != null ? StoreStation.Instance.dayCounter : fallback;
        }

        /// <summary>
        /// 来客说完最后一句到真正离场的留白。
        /// 原版 Dialogue.endActionDelay 默认 1.1 秒 —— 玩家刚读完"那我下次再来"人就没了，
        /// 收场语跟没说过一样。这里拉到 2.4 秒，够看清也够读完。
        /// </summary>
        internal const float LingerSeconds = 2.4f;

        /// <summary>安全遣散当前柜台来客。</summary>
        internal static void DismissCurrentClient(bool callNextWhenPossible = false)
        {
            PlayerStore store = Store;
            if (store == null) return;
            store.DismissCurrentClient(callNextWhenPossible: callNextWhenPossible);
        }

        /// <summary>检测 Unity 假 null（C# 引用仍在但原生对象已 Destroy）。</summary>
        internal static bool IsDestroyedUnity(object obj)
        {
            return obj is UnityEngine.Object u && !object.ReferenceEquals(u, null) && u == null;
        }
    }
}
