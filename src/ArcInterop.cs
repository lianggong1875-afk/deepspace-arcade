using System;
using System.Collections.Generic;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 跨模组零能力生态接口（基于原版 ModHelper.Expose / ModHelper.OnMessage）：
    /// 允许第三方扩展模组在不引用 DeepSpaceArcade.dll、不触发 reflection-external 的前提下：
    ///   · 查询当前已注册游戏作品与判定真伪/翻新状态；
    ///   · 动态注册新盒装游戏作品（register_title）与报纸复古插图（register_newspaper_art）。
    /// </summary>
    internal static class ArcInterop
    {
        internal const string ApiKey = "api.v1";
        internal const string ChannelRegisterTitle = "deepspace_arcade.register_title.v1";
        internal const string ChannelRegisterNewsArt = "deepspace_arcade.register_newspaper_art.v1";

        private static bool _registered;

        internal static void Register()
        {
            if (_registered) return;
            try
            {
                Dictionary<string, object> api = new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["version"] = ArcCore.Version,
                    ["get_titles"] = (Func<string[]>)(() =>
                    {
                        List<ArcDiscs.Title> all = ArcDiscs.AllTitles();
                        string[] keys = new string[all.Count];
                        for (int i = 0; i < all.Count; i++) keys[i] = all[i].Key;
                        return keys;
                    }),
                    ["is_pirate_disc"] = (Func<GameItem, bool>)(item =>
                        item != null && ArcDiscs.TitleOf(item) != null && !ArcDiscs.IsRealGenuine(item)),
                    ["is_refurbished_hardware"] = (Func<GameItem, bool>)(item =>
                        item != null && ArcHardware.IsHardware(item) && ArcHardware.IsRefurbished(item)),
                    ["register_newspaper_art"] = (Action<string, string>)ArcNewspaperArt.Register,
                    ["register_title"] = (Func<string, string, long, long, int, bool>)((key, name, genuineVal, pirateVal, heat) =>
                    {
                        if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(name)) return false;
                        int clampedHeat = Math.Max(1, Math.Min(5, heat));
                        return ArcDiscs.RegisterExtraTitle(new ArcDiscs.Title(
                            key, name, name, Math.Max(10L, genuineVal), Math.Max(5L, pirateVal), clampedHeat));
                    }),
                };

                ModHelper.Expose(ArcadeMod.ModId, ApiKey, api);
                ModHelper.OnMessage(ArcadeMod.ModId, ChannelRegisterTitle, OnRegisterTitleMessage);
                ModHelper.OnMessage(ArcadeMod.ModId, ChannelRegisterNewsArt, OnRegisterNewsArtMessage);
                _registered = true;
                ArcLog.Info("interop registered: " + ArcadeMod.ModId + "/" + ApiKey);
            }
            catch (Exception e) { ArcLog.Error("ArcInterop.Register failed", e); }
        }

        internal static void Unregister()
        {
            _registered = false;
        }

        private static void OnRegisterTitleMessage(string senderModId, object payload)
        {
            try
            {
                IDictionary<string, object> map = payload as IDictionary<string, object>;
                if (map == null) return;
                string key = ReadString(map, "key");
                string name = ReadString(map, "name");
                if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(name)) return;
                long gVal = ReadLong(map, "genuine_value", 160L);
                long pVal = ReadLong(map, "pirate_value", 25L);
                int heat = (int)ReadLong(map, "heat", 3L);
                bool ok = ArcDiscs.RegisterExtraTitle(new ArcDiscs.Title(
                    key, name, ReadString(map, "reference") ?? name, Math.Max(10L, gVal), Math.Max(5L, pVal), Math.Max(1, Math.Min(5, heat))));
                if (ok) ArcLog.Info("interop title added by " + (senderModId ?? "?") + ": " + key);
            }
            catch (Exception e) { ArcLog.Error("interop register_title failed", e); }
        }

        private static void OnRegisterNewsArtMessage(string senderModId, object payload)
        {
            try
            {
                IDictionary<string, object> map = payload as IDictionary<string, object>;
                if (map == null) return;
                string eventId = ReadString(map, "event_id");
                string texKey = ReadString(map, "texture_key");
                if (string.IsNullOrEmpty(eventId) || string.IsNullOrEmpty(texKey)) return;
                ArcNewspaperArt.Register(eventId, texKey);
                ArcLog.Info("interop news art added by " + (senderModId ?? "?") + ": " + eventId + " -> " + texKey);
            }
            catch (Exception e) { ArcLog.Error("interop register_newspaper_art failed", e); }
        }

        private static string ReadString(IDictionary<string, object> map, string key)
        {
            object v;
            return map.TryGetValue(key, out v) ? v as string : null;
        }

        private static long ReadLong(IDictionary<string, object> map, string key, long fallback)
        {
            object v;
            if (!map.TryGetValue(key, out v) || v == null) return fallback;
            if (v is int iv) return iv;
            if (v is long lv) return lv;
            long parsed;
            return long.TryParse(v.ToString(), out parsed) ? parsed : fallback;
        }
    }
}
