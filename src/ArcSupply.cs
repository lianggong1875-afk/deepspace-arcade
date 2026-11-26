using System;
using System.Collections.Generic;

namespace DeepSpaceArcade
{
    internal enum ArcSupplyChannel
    {
        VendorSale = 0,
        OpeningKit = 1,
        SupplyStock = 2,
        PhoneOrder = 3,
        BurnMirror = 4,
        WeeklyPick = 5,
        LegacyExisting = 6,
    }

    internal enum ArcSupplyEdition
    {
        Pirate = 0,
        Genuine = 1,
    }

    /// <summary>
    /// 供货与发行档期资格：《那个游戏 VI》第 9 天开放盗版/镜像，第 14 天开放正版；其余 7 款全天开放。
    /// 既有库存与老档（LegacyExisting）不受档期限制。
    /// </summary>
    internal static class ArcSupply
    {
        internal const string ThatGameKey = "thatgame";
        internal const int ThatGameLeakDay = 9;
        internal const int ThatGameReleaseDay = 14;

        private static string[] _knownKeys;

        internal static int Today()
        {
            return StoreStation.Instance == null ? 0 : StoreStation.GetDayCounter();
        }

        internal static string DenyReason(string titleKey, ArcSupplyEdition edition, int day, ArcSupplyChannel channel)
        {
            if (string.IsNullOrEmpty(titleKey)) return "no-title";
            if (channel == ArcSupplyChannel.LegacyExisting) return null;
            if (day < 1) return "no-world";
            if (!string.Equals(titleKey, ThatGameKey, StringComparison.Ordinal)) return null;

            if (edition == ArcSupplyEdition.Pirate)
                return day >= ThatGameLeakDay ? null : "leak-not-yet";
            return day >= ThatGameReleaseDay ? null : "release-not-yet";
        }

        internal static bool Available(string titleKey, ArcSupplyEdition edition, ArcSupplyChannel channel) =>
            DenyReason(titleKey, edition, Today(), channel) == null;

        internal static bool Available(string titleKey, ArcSupplyEdition edition, ArcSupplyChannel channel, int day) =>
            DenyReason(titleKey, edition, day, channel) == null;

        internal static string DenyReason(string titleKey, ArcSupplyEdition edition, ArcSupplyChannel channel) =>
            DenyReason(titleKey, edition, Today(), channel);

        internal static bool BothEditionsAvailable(string titleKey, int day, ArcSupplyChannel channel) =>
            Available(titleKey, ArcSupplyEdition.Genuine, channel, day)
            && Available(titleKey, ArcSupplyEdition.Pirate, channel, day);

        internal static string[] KnownKeys()
        {
            if (_knownKeys != null) return _knownKeys;
            ArcDiscs.Title[] titles = ArcDiscs.Titles;
            string[] keys = new string[titles.Length];
            for (int i = 0; i < titles.Length; i++) keys[i] = titles[i].Key;
            _knownKeys = keys;
            return keys;
        }

        internal static bool[] GenuineAllowedMask(int day)
        {
            string[] keys = KnownKeys();
            bool[] mask = new bool[keys.Length];
            for (int i = 0; i < keys.Length; i++)
                mask[i] = Available(keys[i], ArcSupplyEdition.Genuine, ArcSupplyChannel.WeeklyPick, day);
            return mask;
        }

        internal static void Invalidate() => _knownKeys = null;

        internal static List<ArcDiscs.Title> EligibleGenuineTitles(int day)
        {
            List<ArcDiscs.Title> list = new List<ArcDiscs.Title>();
            foreach (ArcDiscs.Title t in ArcDiscs.Titles)
                if (Available(t.Key, ArcSupplyEdition.Genuine, ArcSupplyChannel.WeeklyPick, day))
                    list.Add(t);
            return list;
        }

        internal static List<string> EligibleMirrorChipIds(int day)
        {
            List<string> list = new List<string>();
            foreach (ArcDiscs.Title t in ArcDiscs.Titles)
                if (Available(t.Key, ArcSupplyEdition.Pirate, ArcSupplyChannel.BurnMirror, day))
                    list.Add(ArcMachines.PrefixBurnChip + t.Key);
            return list;
        }

        internal static bool IsEligibleMirrorChip(string chipId, int day)
        {
            if (string.IsNullOrEmpty(chipId) || !chipId.StartsWith(ArcMachines.PrefixBurnChip, StringComparison.Ordinal))
                return false;
            string key = chipId.Substring(ArcMachines.PrefixBurnChip.Length);
            return ArcDiscs.Find(key) != null && Available(key, ArcSupplyEdition.Pirate, ArcSupplyChannel.BurnMirror, day);
        }

        internal static string BurnDenyReason(string chipId, int day)
        {
            if (string.IsNullOrEmpty(chipId) || !chipId.StartsWith(ArcMachines.PrefixBurnChip, StringComparison.Ordinal))
                return null;
            string key = chipId.Substring(ArcMachines.PrefixBurnChip.Length);
            if (ArcDiscs.Find(key) == null) return null;
            return DenyReason(key, ArcSupplyEdition.Pirate, day, ArcSupplyChannel.BurnMirror);
        }

        internal static string PickRandomMirrorChipId(int day)
        {
            List<string> pool = EligibleMirrorChipIds(day);
            if (pool.Count == 0) return null;
            return pool[RNG.GetRandomInt(0, pool.Count - 1)];
        }
    }
}
