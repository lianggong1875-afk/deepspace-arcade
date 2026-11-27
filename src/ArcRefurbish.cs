using System;
using UnityEngine;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 两件整备耗材 —— 「电子整备套件」与「光盘修复膏」。
    ///
    /// 都是**拖拽到目标上使用**的消耗品，走原版 MaterialDirectory 那套目标交互委托：
    ///   mayThisTargetItemFunc  决定拖过去时显不显示可用
    ///   canThisTargetItemFunc  决定这一下能不能真的用
    ///   onThisTargetItemFunc   用了之后做什么
    /// （跟"废金属修反应堆"是同一套机制，所以玩家的操作习惯不用重新学。）
    ///
    /// 用掉一件的写法照抄原版 RepairWithScrap：`source.Destroy()`。
    /// 这里多一层：叠放数量大于 1 时先减数量，避免一叠套件被整摞吞掉。
    ///
    /// 铁律：修复膏**只修磨损，不改正盗版**；
    ///       整备套件**只修翻新件**，全新件和已经整备过的箱体不会被白白吃掉一件耗材。
    /// </summary>
    internal static class ArcRefurbish
    {
        internal const string IdRefurbKit = "arc_refurb_kit";
        internal const string IdDiscPolish = "arc_disc_polish";

        internal const long RefurbKitValue = 95L;
        internal const long DiscPolishValue = 35L;

        /// <summary>整备用的音效（原版改装配件也是这一对）。</summary>
        private const string SoundRefurbish = "modding1";
        /// <summary>研磨抛光用的音效。</summary>
        private const string SoundPolish = "modding2";

        // ================================================================ 注册
        private static bool _hooked;
        private static ModItemDirectory _liveDir;

        internal static void Register()
        {
            try
            {
                if (!_hooked)
                {
                    ModHook.OnModItemDirectoryInit += OnDirectoryInit;
                    _hooked = true;
                }
                RegisterIntoLive();
            }
            catch (Exception e) { ArcLog.Error("ArcRefurbish.Register failed", e); }
        }

        private static void OnDirectoryInit(ModItemDirectory dir)
        {
            _liveDir = dir;
            try { RegisterEntries(dir); }
            catch (Exception e) { ArcLog.Error("ArcRefurbish.OnDirectoryInit failed", e); }
        }

        internal static void Unregister()
        {
            if (_hooked)
            {
                ModHook.OnModItemDirectoryInit -= OnDirectoryInit;
                _hooked = false;
            }
            _liveDir = null;
        }

        internal static void RegisterIntoLive()
        {
            ModItemDirectory dir = _liveDir != null ? _liveDir : UnityEngine.Object.FindObjectOfType<ModItemDirectory>();
            if (dir == null) { ArcLog.Info("ArcRefurbish: ModItemDirectory 尚未就绪"); return; }
            _liveDir = dir;
            RegisterEntries(dir);
            ArcLog.Info("refurbish items registered: " + IdRefurbKit + ", " + IdDiscPolish);
        }

        internal static void RegisterEntries(ItemDirectory dir)
        {
            // dir 允许为 null：工厂本身会记在 ArcRegistry 里，
            // 这样即使引擎目录表坏了，物品也能照常造出来（见 ArcItemFactoryPatch）。
            ArcRegistry.Add(dir, IdRefurbKit, CreateRefurbKit);
            ArcRegistry.Add(dir, IdDiscPolish, CreateDiscPolish);
        }

        // ================================================================ 电子整备套件
        private static GameItem CreateRefurbKit()
        {
            // 图标兜底：热重载后 mod.Sprites 里若还没有这张图，先按原版规则从
            // Textures/Items/arc_refurb_kit.png 现读一次，避免物品变成没有图标的空格子。
            ArcAssets.EnsureItemSprite(IdRefurbKit);

            GameItem item = ArcAssets.NewItem(IdRefurbKit);

            item.name = ArcTexts.N(IdRefurbKit) ?? "电子整备套件";
            item.shortDescription = ArcTexts.D(IdRefurbKit);
            item.flavorText = ArcTexts.F(IdRefurbKit);
            item.unitValue = RefurbKitValue;
            // 「工具」= 原版螺丝刀 / 焊枪 / 剪线钳的归类；套件本身就是一盒工具。
            ArcTypes.Set(item, ArcTypes.Tool);
            // 显式声明占格：贴图是 32x32（16px 网格 = 2x2），
            // 万一以后重画图标把边缘画空了，也不至于变成"没有格子"的物品。
            item.SetShape(new GridShapeBuilder().SetDataFill(2, 2, 1));

            item.mayThisTargetItemFunc = (GameItem s, GameItem t) => CanHoverRefurbishTarget(t);
            item.canThisTargetItemFunc = (GameItem s, GameItem t) => CanHoverRefurbishTarget(t);
            item.onThisTargetItemFunc = (GameItem s, GameItem t) =>
            {
                try
                {
                    if (!CanHoverRefurbishTarget(t)) return;
                    // 防剧透：悬停阶段不靠 realCondition 暴露真假，真正松手执行时才检查真实成色。
                    // 若实际已是全新/整备良品则不消耗套件，避免白白浪费耗材。
                    if (!ArcHardware.IsRefurbished(t))
                    {
                        ArcLog.Info("refurb kit skipped: target is already mint/new " + (t.identifier ?? "?"));
                        return;
                    }
                    if (!ArcHardware.RepairToGood(t))
                    {
                        ArcLog.Warn("refurb kit: RepairToGood returned false");
                        return;
                    }
                    PlaySound(SoundRefurbish);
                    ConsumeOne(s);
                    ArcLog.Info("refurb kit used on " + (t.identifier ?? "?"));
                }
                catch (Exception e) { ArcLog.Error("refurb kit use failed", e); }
            };

            return item;
        }

        /// <summary>悬停可用判定：只看“玩家拥有的硬件”且未处于已揭露非翻新态，绝不提前读取 realCondition 防剧透。</summary>
        internal static bool CanHoverRefurbishTarget(GameItem target)
        {
            if (target == null) return false;
            if (!ArcHardware.IsHardware(target)) return false;
            if (!GeneralHelper.IsItemOwned(target)) return false;
            ItemFeature cond = target.FindItemFeatureByCategory(ArcHardware.CategoryCondition);
            if (cond != null && cond.IsExposed() && cond.realCondition != null
                && cond.realCondition.identifier != ArcHardware.CondRefurb)
                return false;
            return true;
        }

        /// <summary>实际整备资格（纯真相判定，供业务与测试使用）。</summary>
        internal static bool CanRefurbishTarget(GameItem target)
        {
            if (target == null) return false;
            if (!ArcHardware.IsHardware(target)) return false;
            if (!ArcHardware.IsRefurbished(target)) return false;
            return GeneralHelper.IsItemOwned(target);
        }

        // ================================================================ 光盘修复膏
        private static GameItem CreateDiscPolish()
        {
            ArcAssets.EnsureItemSprite(IdDiscPolish);

            GameItem item = ArcAssets.NewItem(IdDiscPolish);

            item.name = ArcTexts.N(IdDiscPolish) ?? "光盘修复膏";
            item.shortDescription = ArcTexts.D(IdDiscPolish);
            item.flavorText = ArcTexts.F(IdDiscPolish);
            item.unitValue = DiscPolishValue;
            ArcTypes.Set(item, ArcTypes.Tool);
            item.SetShape(new GridShapeBuilder().SetDataFill(2, 2, 1));

            item.mayThisTargetItemFunc = (GameItem s, GameItem t) => CanPolishTarget(t);
            item.canThisTargetItemFunc = (GameItem s, GameItem t) => CanPolishTarget(t);
            item.onThisTargetItemFunc = (GameItem s, GameItem t) =>
            {
                try
                {
                    if (!CanPolishTarget(t)) return;
                    if (!ArcDiscs.RepairWearToMint(t))
                    {
                        ArcLog.Warn("disc polish: RepairWearToMint returned false");
                        return;
                    }
                    PlaySound(SoundPolish);
                    ConsumeOne(s);
                    ArcLog.Info("disc polish used on " + (t.identifier ?? "?"));
                }
                catch (Exception e) { ArcLog.Error("disc polish use failed", e); }
            };

            return item;
        }

        /// <summary>只对"玩家拥有的、有磨损的游戏光盘"生效（一手盘、空白盘都不吃耗材）。</summary>
        internal static bool CanPolishTarget(GameItem target)
        {
            if (target == null) return false;
            if (!ArcDiscs.IsDisc(target)) return false;
            if (target.identifier == ArcDiscs.IdBlank) return false;
            if (ArcDiscs.WearLevelOf(target) <= 0) return false;
            return GeneralHelper.IsItemOwned(target);
        }

        // ================================================================ 共用
        private static void PlaySound(string id)
        {
            if (AudioManager.Instance != null && !string.IsNullOrEmpty(id))
                AudioManager.Instance.Play3(id);
        }

        /// <summary>消耗一件：叠放数量大于 1 时先减数量，否则整件销毁（原版消耗品同款做法）。</summary>
        private static void ConsumeOne(GameItem item)
        {
            if (item == null) return;
            try
            {
                if (item.unitCount > 1) item.SetUnitCount(item.unitCount - 1);
                else item.Destroy();
            }
            catch (Exception e) { ArcLog.Error("consume consumable failed", e); }
        }
    }
}
