using System;
using System.Collections.Generic;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 开局天赋 —— 「二手游戏商」这一行的出身。
    ///
    /// 原版给了模组入口：StartingPerkList.RegisterModPerk(StartingPerk)。
    /// 注册后它会进 modPerks，并在 InitStartingPerk() 里被 AddRange 进总表，
    /// 所以只要在模组 Init 阶段注册就能出现在新游戏的天赋选择里。
    ///
    /// 选中之后的具体效果走我们自己的 ModHook.OnNewGameStarted ——
    /// 原版 HandleNewGamePerk 是一串硬编码的 if (StartingPerk.IsXxx())，加不进新分支。
    /// </summary>
    internal static class ArcPerks
    {
        internal const string IdPawnshop = "arc_pawnshop";
        internal const string IdAppraiser = "arc_appraiser";

        private static bool _registered;
        private static bool _hooked;

        internal static void Register()
        {
            if (!_registered)
            {
                try
                {
                    StartingPerkList.RegisterModPerk(new StartingPerk
                    {
                        id = IdPawnshop,
                        cost = 3,
                        type = StartingPerk.StartingPerkType.POSITIVE,
                        source = ArcadeMod.ModId,
                        iconKey = IconKey("arc_burner"),
                        rawName = "下层区二手游戏商",
                        rawDescription = "前任店主留下的家当：一台光盘刻录机、五张空白盘，"
                                       + "外加三枚来路不明的刻录源芯片。",
                    });
                    StartingPerkList.RegisterModPerk(new StartingPerk
                    {
                        id = IdAppraiser,
                        cost = 1,
                        type = StartingPerk.StartingPerkType.NEUTRAL,
                        source = ArcadeMod.ModId,
                        iconKey = IconKey("arc_manual"),
                        rawName = "下层区旧货鉴定人",
                        rawDescription = "一本《下层区游戏盘鉴别手册》，还有一张前任店主收来的"
                                       + "盒装盘 —— 真假你自己看。",
                    });
                    _registered = true;
                    ArcLog.Info("perks registered: " + IdPawnshop + ", " + IdAppraiser);
                }
                catch (Exception e) { ArcLog.Error("perk register failed", e); }
            }

            if (!_hooked)
            {
                try
                {
                    ModHook.OnNewGameStarted += OnNewGameStarted;
                    _hooked = true;
                }
                catch (Exception e) { ArcLog.Error("hook OnNewGameStarted failed", e); }
            }
        }

        internal static void Unregister()
        {
            if (_hooked)
            {
                ModHook.OnNewGameStarted -= OnNewGameStarted;
                _hooked = false;
            }
            if (_registered)
            {
                try { StartingPerkList.RemoveModPerks(ArcadeMod.ModId); }
                catch (Exception e) { ArcLog.Error("perk unregister failed", e); }
                _registered = false;
            }
        }

        private static void OnNewGameStarted(string saveId)
        {
            try
            {
                bool pawn = SafeActive(IdPawnshop);
                bool appr = SafeActive(IdAppraiser);
                if (!pawn && !appr) return;

                if (pawn)
                {
                    GameItem burner = Give(ArcMachines.IdBurner, 1);
                    // 原版每台机器里都塞着一张使用说明，我们照做 ——
                    // 但只能在"发放机器"这一步塞（物品工厂里塞会被 DirectoryMaster 剥掉）。
                    try { ArcMachines.AttachInstructionNote(burner); }
                    catch (Exception ne) { ArcLog.Warn("burner note: " + ne.Message); }
                    Give(ArcDiscs.IdBlank, 5);
                    // 镜像（刻录源芯片）按当时的发行资格给：三款气质不同的作品，
                    // 七款在任何一天都合格，所以这里实际不会空 —— 但代码上不许绕过判定。
                    GiveMirror("brokenring");
                    GiveMirror("starfield");
                    GiveMirror("neon2077");
                    // 空白盘打印芯片 + 收纳盒：这两件原先在源码里注册了却没有任何取得入口，
                    // 玩家五张空白盘用完就再也刻不了盘。这里补上唯一的正常来源。
                    Give(ArcMachines.IdBlankChip, 1);
                    Give(ArcStorage.IdCase, 1);
                    ArcLog.Info("perk applied: 下层区二手游戏商");
                }
                if (appr)
                {
                    Give("arc_manual", 1);
                    Give("arc_hw_manual", 1);                  // 第二册硬件手册原先同样没有入口
                    // 前任店主收来的那张（盗版《黑猿：斗战》）：老档既有货，但新游戏这一件
                    // 同样是「投放」，所以也按当天资格判一次；七款在首日就合格。
                    GiveDisc("blackape", false, ArcSupplyChannel.OpeningKit);
                    Give("hw_ram_32x_refurb", 1);              // 一件翻新样品，手册里的判据才有东西可对
                    ArcLog.Info("perk applied: 下层区旧货鉴定人");
                }
            }
            catch (Exception e) { ArcLog.Error("apply perks failed", e); }
        }

        private static bool SafeActive(string id)
        {
            return !string.IsNullOrEmpty(id) && StartingPerk.IsPerkActive(id);
        }

        /// <summary>
        /// 天赋图标的 sprite key 必须写成「模组id:键名」。
        ///
        /// StartingPerkIconLoader.GetIcon 走的是 CustomUIManager.GetSprite(iconKey)：
        /// 裸键名只查全局 spriteDict / SpriteDict / meta_、icons_ 前缀 / 纸张目录，
        /// **不查任何模组的私有贴图表**。只写 "arc_burner" 必然返回 null，
        /// 于是 GetIcon 退回 perkIcons["default"] —— 那是新游戏界面的兜底人群剪影，
        /// 原始像素尺寸远大于 64×64 的槽位，而 NewGameUIElements.FitPixelArt 的
        /// 整数倍缩放只有下限 Max(1, …) 没有上限，结果就是一张巨大剪影盖住半个天赋格。
        ///
        /// GetSprite 里 "modid:spriteKey" 的冒号分支才会转到 GetModSprite 查模组贴图。
        /// </summary>
        private static string IconKey(string spriteKey)
        {
            return ArcadeMod.ModId + ":" + spriteKey;
        }

        /// <summary>开局那一刻的「当前日」：新游戏还没跑过 StartDay 时按第 1 天算。</summary>
        private static int PerkDay()
        {
            int d = ArcSupply.Today();
            return d < 1 ? 1 : d;
        }

        /// <summary>按当天的镜像资格发一枚刻录源芯片（不合格就跳过并记日志）。</summary>
        private static void GiveMirror(string titleKey)
        {
            int day = PerkDay();
            string deny = ArcSupply.DenyReason(titleKey, ArcSupplyEdition.Pirate, day, ArcSupplyChannel.OpeningKit);
            if (deny != null)
            {
                ArcLog.Info("perk mirror skipped: " + titleKey + " (" + deny + ")");
                return;
            }
            Give(ArcMachines.PrefixBurnChip + titleKey, 1);
        }

        /// <summary>按当天资格发一张盒装盘（不合格就跳过并记日志）。</summary>
        private static void GiveDisc(string titleKey, bool genuine, ArcSupplyChannel channel)
        {
            int day = PerkDay();
            ArcSupplyEdition edition = genuine ? ArcSupplyEdition.Genuine : ArcSupplyEdition.Pirate;
            string deny = ArcSupply.DenyReason(titleKey, edition, day, channel);
            if (deny != null)
            {
                ArcLog.Info("perk disc skipped: " + titleKey + " (" + deny + ")");
                return;
            }
            Give((genuine ? ArcDiscs.PrefixGenuine : ArcDiscs.PrefixPirate) + titleKey, 1);
        }

        private static GameItem Give(string id, int count)
        {
            GameItem last = null;
            if (count <= 0) return null;
            for (int i = 0; i < count; i++)
            {
                try
                {
                    GameItem item = DirectoryMaster.Item(id);
                    if (item == null) { ArcLog.Warn("perk item missing: " + id); continue; }
                    if (EmporiumEntry.Instance != null && EmporiumEntry.Instance.invElement != null)
                        GraphUtils.EmporiumTryAdd(EmporiumEntry.Instance.invElement, item);
                    else
                        GraphUtils.EmporiumTryAdd(item);
                    last = item;
                }
                catch (Exception e) { ArcLog.Error("perk give failed: " + id, e); }
            }
            return last;
        }
    }
}
