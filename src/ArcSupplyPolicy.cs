using System;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 供货渠道。**只**用来区分「新增投放」与「既有货品流转」，
    /// 不参与物品注册、不参与持有/交易/鉴定，也不参与反序列化。
    /// </summary>
    internal enum ArcSupplyChannel
    {
        /// <summary>散客上门售盘（店主收货来源）。</summary>
        VendorSale = 0,
        /// <summary>开局天赋礼包。</summary>
        OpeningKit = 1,
        /// <summary>银狼每周上门供货。</summary>
        SupplyStock = 2,
        /// <summary>7699 电话订货的次日送货。</summary>
        PhoneOrder = 3,
        /// <summary>刻录源（镜像）/刻录产出。</summary>
        BurnMirror = 4,
        /// <summary>每周行情选题。</summary>
        WeeklyPick = 5,
        /// <summary>既有库存、旧存档、交易与鉴定。永不参与供货资格。</summary>
        LegacyExisting = 6,
    }

    /// <summary>盒装盘的版别。与 ArcDiscs 的 gd_g_ / gd_p_ 一一对应，但不引用 UnityEngine。</summary>
    internal enum ArcSupplyEdition
    {
        Pirate = 0,
        Genuine = 1,
    }

    /// <summary>
    /// 供货资格 —— 唯一判定入口。
    ///
    /// 设计约束（见 PROGRESS.md「第二批 A」）：
    ///   · 目录不锁，渠道才锁：同一份判定参数是「当前存档／游戏日 × 作品 × 版别 × 渠道」。
    ///   · 注册 ID（含存量）全开：注册、反序列化、持有、交易、鉴定都不看这里。
    ///   · 七款照旧；只有《那个游戏 VI》按里程碑分档开放。
    ///   · 无候选时不回退锁定标题 —— 判定本身只回答「能/不能」，候选裁剪由调用方各自做。
    ///
    /// 这个文件**不引用** UnityEngine / Assembly-CSharp，所以能被回归测试直接编译执行。
    /// </summary>
    internal static class ArcSupplyPolicy
    {
        /// <summary>《那个游戏 VI》的作品键（与 ArcDiscs.Titles 里的 Key 逐字一致）。</summary>
        internal const string ThatGameKey = "thatgame";

        /// <summary>泄露日：流出版、镜像与刻录从此开放。</summary>
        internal const int ThatGameLeakDay = 9;

        /// <summary>正式发售日：正版盒装盘从此开放。</summary>
        internal const int ThatGameReleaseDay = 14;

        /// <summary>拒付原因码（日志与测试都用它区分「没资格」和「生成/落位失败」）。</summary>
        internal const string ReasonNoTitle = "no-title";
        internal const string ReasonNoWorld = "no-world";
        internal const string ReasonLeakNotYet = "leak-not-yet";
        internal const string ReasonReleaseNotYet = "release-not-yet";

        /// <summary>该作品在这一天能不能经这个渠道新增这一版别。</summary>
        internal static bool IsAvailable(string titleKey, ArcSupplyEdition edition, int day, ArcSupplyChannel channel)
        {
            return DenyReason(titleKey, edition, day, channel) == null;
        }

        /// <summary>
        /// 不合格时返回原因码，合格时返回 null。
        /// 调用方据此把「没有资格」与「生成失败」「无法落位」分开报告。
        /// </summary>
        internal static string DenyReason(string titleKey, ArcSupplyEdition edition, int day, ArcSupplyChannel channel)
        {
            if (string.IsNullOrEmpty(titleKey)) return ReasonNoTitle;
            // 既有货品（库存、旧档、交易、鉴定）不受供货资格限制 —— 这条比「有没有世界」更根本，
            // 因为它描述的是已经存在的物件，而不是一次新的投放。
            if (channel == ArcSupplyChannel.LegacyExisting) return null;
            // 还没进入一个真实世界（dayCounter 为 0）时什么都不投，避免在载入中途造货。
            if (day < 1) return ReasonNoWorld;
            // 七款照旧：与里程碑无关的作品任何一天都按原样可投。
            if (!string.Equals(titleKey, ThatGameKey, StringComparison.Ordinal)) return null;

            if (edition == ArcSupplyEdition.Pirate)
                return day >= ThatGameLeakDay ? null : ReasonLeakNotYet;

            return day >= ThatGameReleaseDay ? null : ReasonReleaseNotYet;
        }

        /// <summary>该作品的**任一**版别此刻能不能投（用于「同作两版都具备资格」的礼包判定）。</summary>
        internal static bool AnyEditionAvailable(string titleKey, int day, ArcSupplyChannel channel)
        {
            return IsAvailable(titleKey, ArcSupplyEdition.Genuine, day, channel)
                || IsAvailable(titleKey, ArcSupplyEdition.Pirate, day, channel);
        }

        /// <summary>该作品的两版**都**具备投放资格（银狼开荒礼包要求同一标题的正盗版成对）。</summary>
        internal static bool BothEditionsAvailable(string titleKey, int day, ArcSupplyChannel channel)
        {
            return IsAvailable(titleKey, ArcSupplyEdition.Genuine, day, channel)
                && IsAvailable(titleKey, ArcSupplyEdition.Pirate, day, channel);
        }

        /// <summary>正版此刻可新增投放（周行情选题、PGA 选题都用这一口径）。</summary>
        internal static bool GenuineAvailable(string titleKey, int day)
        {
            return IsAvailable(titleKey, ArcSupplyEdition.Genuine, day, ArcSupplyChannel.WeeklyPick);
        }

        /// <summary>
        /// 从候选里裁出合格项（保序、不去重、不扩池）。
        /// 返回的数量是**计划**数量减去被资格挡下的数量；调用方必须自己区分配置数量与实际投放数量。
        /// </summary>
        internal static int FilterAvailable(string[] titleKeys, ArcSupplyEdition edition, int day,
                                           ArcSupplyChannel channel, bool[] allowedOut)
        {
            if (allowedOut == null) return 0;
            int n = 0;
            int count = titleKeys == null ? 0 : titleKeys.Length;
            if (allowedOut.Length < count)
                throw new ArgumentException("allowedOut is too short", "allowedOut");
            for (int i = 0; i < count; i++)
            {
                bool ok = IsAvailable(titleKeys[i], edition, day, channel);
                allowedOut[i] = ok;
                if (ok) n++;
            }
            return n;
        }
    }
}
