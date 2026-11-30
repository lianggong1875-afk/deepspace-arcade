using System;
using System.Text;
using HarmonyLib;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 电玩条件在议价界面只写"人话"，不写数值。
    ///
    /// 原版 ItemFeature.GetPublicDisplay / GetExposedString 一定会把
    /// modValue 拼成 " (+30%)" / " (-60%)" 挂在特征后面 —— 那是给原版配方体系看的。
    /// 电玩这一摊的文案基调是"店主的经验"，露出百分比会立刻变成数值面板，
    /// 而且未鉴定时还会显示 "(0%)" 这种毫无意义的字。
    ///
    /// 所以这里只对**本模组自己的条件分类**做后置裁剪：把末尾（或句中）的
    /// "(+30%)" / "(-60%)" / "(0%)" 整段删掉。定价完全不动 —— 后台照样按
    /// ItemCondition.modValue 算钱，玩家只是看不到那个数字。
    /// </summary>
    internal static class ArcFeatureDisplay
    {
        internal static bool IsArcadeCategory(string category)
        {
            if (string.IsNullOrEmpty(category)) return false;
            return category == ArcDiscs.CategoryLicense
                || category == ArcDiscs.CategoryDefect
                || category == ArcDiscs.CategoryWear
                || category == ArcHardware.CategoryCondition
                || category == ArcConsole.CategoryConsoleBuild
                || category == ArcRelease.CategoryRelease;
        }

        /// <summary>把 "… ( +12% )" 这类纯数值括号整段去掉（只认纯数字括号，别乱删正文）。</summary>
        internal static string StripPercent(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            if (s.IndexOf('(') < 0) return s;
            StringBuilder sb = new StringBuilder(s.Length);
            int i = 0;
            while (i < s.Length)
            {
                char ch = s[i];
                if (ch == '(')
                {
                    int close = s.IndexOf("%)", i + 1, StringComparison.Ordinal);
                    if (close > i)
                    {
                        bool numeric = true;
                        for (int k = i + 1; k < close; k++)
                        {
                            char c = s[k];
                            if (c == '+' || c == '-' || c == ' ') continue;
                            if (char.IsDigit(c)) continue;
                            numeric = false;
                            break;
                        }
                        if (numeric)
                        {
                            while (sb.Length > 0 && sb[sb.Length - 1] == ' ') sb.Length--;
                            i = close + 2;
                            continue;
                        }
                    }
                }
                sb.Append(ch);
                i++;
            }
            return sb.ToString();
        }

        internal static string Strip(ItemFeature f, string text)
        {
            if (f == null || string.IsNullOrEmpty(text)) return text;
            if (!IsArcadeCategory(f.category)) return text;
            return StripPercent(text);
        }
    }

    [HarmonyPatch(typeof(ItemFeature), "GetPublicDisplay", new Type[0])]
    internal static class ArcFeatureDisplayPublicPatch
    {
        private static void Postfix(ItemFeature __instance, ref string __result)
        {
            try { __result = ArcFeatureDisplay.Strip(__instance, __result); }
            catch (Exception e) { ArcLog.Error("GetPublicDisplay postfix failed", e); }
        }
    }

    [HarmonyPatch(typeof(ItemFeature), "GetExposedString", new Type[0])]
    internal static class ArcFeatureDisplayExposedPatch
    {
        private static void Postfix(ItemFeature __instance, ref string __result)
        {
            try { __result = ArcFeatureDisplay.Strip(__instance, __result); }
            catch (Exception e) { ArcLog.Error("GetExposedString postfix failed", e); }
        }
    }
}
