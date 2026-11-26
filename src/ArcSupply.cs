using System;
using System.Collections.Generic;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 供货资格的活动侧薄封装：把「当前世界／游戏日」接上 <see cref="ArcSupplyPolicy"/>，
    /// 再提供各渠道真正用得着的候选裁剪。
    ///
    /// 铁律：这里**不**决定物品能不能注册、能不能持有、能不能交易、能不能鉴定。
    /// 那些路径一律按 <see cref="ArcSupplyChannel.LegacyExisting"/> 处理 —— 老档、旧货、
    /// 反序列化与普通交易都不该因为档期被挡。
    /// </summary>
    internal static class ArcSupply
    {
        /// <summary>当前存档／世界的游戏日。0 表示还没进入世界。</summary>
        internal static int Today()
        {
            try { return StoreStation.GetDayCounter(); }
            catch { return 0; }
        }

        internal static bool Available(string titleKey, ArcSupplyEdition edition, ArcSupplyChannel channel)
        {
            return ArcSupplyPolicy.IsAvailable(titleKey, edition, Today(), channel);
        }

        internal static bool Available(string titleKey, ArcSupplyEdition edition, ArcSupplyChannel channel, int day)
        {
            return ArcSupplyPolicy.IsAvailable(titleKey, edition, day, channel);
        }

        internal static string DenyReason(string titleKey, ArcSupplyEdition edition, ArcSupplyChannel channel)
        {
            return ArcSupplyPolicy.DenyReason(titleKey, edition, Today(), channel);
        }

        /// <summary>
        /// 名录里全部作品的键（顺序与 ArcDiscs.Titles 一致）。
        /// 名录是静态常量表，所以缓存一份 —— 这个数组在 IsTag 的价格热路径上会被反复用到。
        /// </summary>
        private static string[] _knownKeys;

        internal static string[] KnownKeys()
        {
            if (_knownKeys != null) return _knownKeys;
            try
            {
                ArcDiscs.Title[] titles = ArcDiscs.Titles;
                string[] keys = new string[titles.Length];
                for (int i = 0; i < titles.Length; i++) keys[i] = titles[i].Key;
                _knownKeys = keys;
                return keys;
            }
            catch { return new string[0]; }
        }

        /// <summary>这一天的正版合格掩码（与 KnownKeys 同序）。</summary>
        internal static bool[] GenuineAllowedMask(int day)
        {
            string[] keys = KnownKeys();
            bool[] mask = new bool[keys.Length];
            for (int i = 0; i < keys.Length; i++)
                mask[i] = ArcSupplyPolicy.IsAvailable(keys[i], ArcSupplyEdition.Genuine, day,
                                                      ArcSupplyChannel.WeeklyPick);
            return mask;
        }

        /// <summary>这一天的全部版别合格掩码（与 KnownKeys 同序）。</summary>
        internal static bool[] EditionAllowedMask(ArcSupplyEdition edition, ArcSupplyChannel channel, int day)
        {
            string[] keys = KnownKeys();
            bool[] mask = new bool[keys.Length];
            for (int i = 0; i < keys.Length; i++)
                mask[i] = ArcSupplyPolicy.IsAvailable(keys[i], edition, day, channel);
            return mask;
        }

        /// <summary>本模组注册过的精确盒装成品盘 id（正盗都算，空白盘与芯片不算）。</summary>
        internal static bool IsBoxedDiscId(string id)
        {
            return ArcDiscs.TitleOfId(id) != null;
        }

        /// <summary>这条物品的作品键（不是本模组盒装盘返回 null）。</summary>
        internal static string TitleKeyOf(GameItem item)
        {
            ArcDiscs.Title t = ArcDiscs.TitleOf(item);
            return t == null ? null : t.Key;
        }

        /// <summary>换档/热重载时丢掉名录缓存（正常情况下 OSR 之后静态字段会重建，这里是显式保险）。</summary>
        internal static void Invalidate()
        {
            _knownKeys = null;
        }

        // ---------------------------------------------------------------- 候选池
        /// <summary>合格的正版作品池（周行情选题、PGA 选题、上层买家提示都用这一份口径）。</summary>
        internal static List<ArcDiscs.Title> EligibleGenuineTitles(int day)
        {
            List<ArcDiscs.Title> list = new List<ArcDiscs.Title>();
            try
            {
                ArcDiscs.Title[] titles = ArcDiscs.Titles;
                for (int i = 0; i < titles.Length; i++)
                    if (ArcSupplyPolicy.IsAvailable(titles[i].Key, ArcSupplyEdition.Genuine, day,
                                                    ArcSupplyChannel.WeeklyPick))
                        list.Add(titles[i]);
            }
            catch (Exception e) { ArcLog.Warn("eligible genuine titles failed: " + e.Message); }
            return list;
        }

        /// <summary>
        /// 合格的刻录源芯片 id 池：镜像（刻录源）只对「盗版/镜像已开放」的作品有效。
        /// 空白盘打印芯片不在这条链上 —— 它印的是空白盘，不是镜像。
        /// </summary>
        internal static List<string> EligibleMirrorChipIds(int day)
        {
            List<string> list = new List<string>();
            try
            {
                ArcDiscs.Title[] titles = ArcDiscs.Titles;
                for (int i = 0; i < titles.Length; i++)
                    if (ArcSupplyPolicy.IsAvailable(titles[i].Key, ArcSupplyEdition.Pirate, day,
                                                    ArcSupplyChannel.BurnMirror))
                        list.Add(ArcMachines.PrefixBurnChip + titles[i].Key);
            }
            catch (Exception e) { ArcLog.Warn("eligible mirror chips failed: " + e.Message); }
            return list;
        }

        /// <summary>这枚芯片是不是「当前可发行的镜像」（别的模组物品、空白盘芯片一律 false）。</summary>
        internal static bool IsEligibleMirrorChip(string chipId, int day)
        {
            if (string.IsNullOrEmpty(chipId)) return false;
            if (!chipId.StartsWith(ArcMachines.PrefixBurnChip, StringComparison.Ordinal)) return false;
            string key = chipId.Substring(ArcMachines.PrefixBurnChip.Length);
            if (ArcDiscs.Find(key) == null) return false;
            return ArcSupplyPolicy.IsAvailable(key, ArcSupplyEdition.Pirate, day, ArcSupplyChannel.BurnMirror);
        }

        /// <summary>
        /// 这台机器上正在烧的那枚芯片能不能继续。返回 null = 合格；
        /// 否则是原因码，调用方据此**停耗、停推进、停产出**但不毁掉在制作业。
        /// </summary>
        internal static string BurnDenyReason(string chipId, int day)
        {
            if (string.IsNullOrEmpty(chipId)) return null;   // 没有芯片：交给原版状态机判断
            if (!chipId.StartsWith(ArcMachines.PrefixBurnChip, StringComparison.Ordinal))
                return null;      // 不是本模组的刻录源芯片：不归这里管，保持原样
            string key = chipId.Substring(ArcMachines.PrefixBurnChip.Length);
            if (ArcDiscs.Find(key) == null) return null;
            return ArcSupplyPolicy.DenyReason(key, ArcSupplyEdition.Pirate, day, ArcSupplyChannel.BurnMirror);
        }

        /// <summary>从合格镜像里随机取一枚；没有合格项返回 null（调用方区分「没有候选」与「生成失败」）。</summary>
        internal static string PickRandomMirrorChipId(int day)
        {
            List<string> pool = EligibleMirrorChipIds(day);
            if (pool.Count == 0) return null;
            int i = RNG.GetRandomInt(0, pool.Count - 1);
            if (i < 0) i = 0;
            if (i >= pool.Count) i = pool.Count - 1;
            return pool[i];
        }
    }
}
