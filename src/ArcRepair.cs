using System;
using System.Collections.Generic;
using HarmonyLib;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 刻录机启动故障与概率维修：
    ///   · 玩家持有的刻录机在 READY 开工前有 5% 概率触发可逆故障（同一 READY 窗口只判一次）；
    ///   · 维修零件（arc_repair_part，基价 25）拖到故障刻录机上维修：首试 5%，每次失败 +5%，封顶 100%；
    ///   · 故障记录与失败次数保存在机器自身 GameItem.state tag 中，天然随存档持久化。
    /// </summary>
    internal static class ArcRepair
    {
        internal const string IdPart = "arc_repair_part";
        internal const string TagModItem = "ARC_MOD_ITEM_TAG";

        internal const string TagFault = "ARC_BURN_FAULT";
        internal const string TagFaultTry = "ARC_BURN_FAULT_TRY";

        internal const string PartName = "维修零件";
        internal const string DragHint = "松手尝试维修";
        internal const string RefusedNoUsableFault = "没有可用的故障记录，未使用材料。";
        internal const string AttemptFailed = "故障还在。刚才的排查能帮上下次维修。";
        internal const string AttemptSucceeded = "故障已排除，货品恢复到出故障前的状态。";

        private const long PartValue = 25L;
        private const int FaultChance = 5;
        private const int BaseRepairChance = 5;
        private const int RepairChanceStep = 5;
        private const string SpriteAtlas = "Items/items_material";
        private const string SpriteName = "gun_part";
        private const string SoundAttempt = "modding1";

        private static bool _hooked;
        private static ModItemDirectory _liveDir;
        private static readonly HashSet<GameItem> _checkedInWindow = new HashSet<GameItem>();

        internal static void Register()
        {
            if (!_hooked)
            {
                ModHook.OnModItemDirectoryInit += OnDirectoryInit;
                _hooked = true;
            }
            RegisterIntoLive();
        }

        private static void OnDirectoryInit(ModItemDirectory dir)
        {
            _liveDir = dir;
            RegisterEntries(dir);
        }

        internal static void Unregister()
        {
            if (_hooked)
            {
                ModHook.OnModItemDirectoryInit -= OnDirectoryInit;
                _hooked = false;
            }
            _liveDir = null;
            _checkedInWindow.Clear();
        }

        internal static void RegisterIntoLive()
        {
            ModItemDirectory dir = _liveDir != null ? _liveDir : UnityEngine.Object.FindObjectOfType<ModItemDirectory>();
            if (dir == null) return;
            _liveDir = dir;
            RegisterEntries(dir);
        }

        internal static void RegisterEntries(ItemDirectory dir)
        {
            ArcRegistry.Add(dir, IdPart, CreateRepairPart);
        }

        internal static void OnWorldLoaded()
        {
            _checkedInWindow.Clear();
        }

        private static GameItem CreateRepairPart()
        {
            GameItem item = ItemDirectory.CreateEmptyItem(IdPart);
            item.SetSpriteAndShape(SpriteAtlas, SpriteName);
            item.name = PartName;
            item.shortDescription = "";
            item.flavorText = "";
            item.unitValue = PartValue;
            ArcTypes.Set(item, ArcTypes.Material);
            item.EnableTag(TagModItem);

            item.mayStackItemFunc = (self, other) => self != null && other != null && other.identifier == IdPart;
            item.mayThisTargetItemFunc = MayRepairTarget;
            item.canThisTargetItemFunc = MayRepairTarget;
            item.onThisTargetItemFunc = OnRepairTarget;
            return item;
        }

        // ================================================================ 开工故障判定
        internal static string StartGate(GameItem machine, GameItem chip, List<GameItem> provided)
        {
            if (!IsBurner(machine)) return null;
            if (!GeneralHelper.IsItemEffectivelyOwned(machine) || TagEnabled(machine, "BROKEN_MACHINE_TAG"))
            {
                _checkedInWindow.Remove(machine);
                return null;
            }

            if (TagEnabled(machine, TagFault))
            {
                _checkedInWindow.Remove(machine);
                return "fault-active";
            }

            if (!_checkedInWindow.Add(machine)) return null;

            if (RNG.GetRandomInt(0, 99) >= FaultChance) return null;

            machine.ModifyTag(TagFaultTry, s => s.Enable().SetInt(0));
            machine.ModifyTag(TagFault, s => s.Enable().SetInt(1));
            ArcLog.Info("burner startup fault raised");
            return "fault-raised";
        }

        internal static void LeaveReadyWindow(GameItem machine)
        {
            if (machine != null) _checkedInWindow.Remove(machine);
        }

        // ================================================================ 拖拽判定与维修结算
        internal static bool IsRepairPart(GameItem item) => item != null && item.identifier == IdPart;

        internal static bool IsBurner(GameItem item) =>
            item != null && (item.identifier == ArcMachines.IdBurner || item.IsTag(ArcMachines.TagBurner));

        internal static bool IsRepairPair(GameItem part, GameItem machine) =>
            IsRepairPart(part) && IsBurner(machine) && IsAlive(part) && IsAlive(machine);

        internal static bool MayRepairTarget(GameItem part, GameItem machine)
        {
            if (!IsRepairPair(part, machine)) return false;
            return GeneralHelper.IsItemOwned(part) && GeneralHelper.IsItemEffectivelyOwned(machine);
        }

        internal static void OnRepairTarget(GameItem part, GameItem machine)
        {
            try { ExecuteRepair(part, machine); }
            catch (Exception e) { ArcLog.Error("repair failed", e); }
        }

        private static void ExecuteRepair(GameItem part, GameItem machine)
        {
            if (!MayRepairTarget(part, machine) || part.unitCount < 1) return;

            bool blocked = !TagEnabled(machine, TagFault)
                || TagEnabled(machine, "BROKEN_MACHINE_TAG")
                || TagEnabled(machine, "LOCKED_WORKING_TAG")
                || TagString(machine, "MACHINE_STATE_TAG") != "STATE_READY";

            if (blocked)
            {
                Notify(RefusedNoUsableFault);
                return;
            }

            // 消耗 1 份维修零件
            if (part.unitCount > 1) part.SetUnitCount(part.unitCount - 1);
            else part.Destroy();

            int failures = Math.Max(0, TagInt(machine, TagFaultTry));
            int chance = Math.Min(100, BaseRepairChance + failures * RepairChanceStep);
            bool ok = RNG.GetRandomInt(0, 99) < chance;

            if (AudioManager.Exists) AudioManager.Instance.Play3(SoundAttempt);

            if (ok)
            {
                machine.ModifyTag(TagFault, s => s.Disable().Reset());
                machine.ModifyTag(TagFaultTry, s => s.Disable().Reset());
                machine.ModifyTag("ARC_BURN_FAULT_SNAP", s => s.Disable().Reset());
                _checkedInWindow.Remove(machine);
                Notify(AttemptSucceeded);
                ArcLog.Info("repair succeeded (chance=" + chance + "%)");
            }
            else
            {
                int nextFailures = Math.Min(100, failures + 1);
                machine.ModifyTag(TagFaultTry, s => s.Enable().SetInt(nextFailures));
                Notify(AttemptFailed);
                ArcLog.Info("repair failed (chance=" + chance + "% -> next "
                            + Math.Min(100, BaseRepairChance + nextFailures * RepairChanceStep) + "%)");
            }
        }

        // ================================================================ 辅助读写
        private static bool IsAlive(GameItem item)
        {
            GameItemElement el = item as GameItemElement;
            return el == null || !el.IsDestroyed();
        }

        private static void Notify(string message)
        {
            if (!string.IsNullOrEmpty(message) && StoreUIManager.Instance != null)
                StoreUIManager.Instance.Notify(message);
        }

        private static TagState RawTag(GameItem item, string tag)
        {
            if (item == null || item.state == null || item.state.dict == null) return null;
            TagState v;
            return item.state.dict.TryGetValue(tag, out v) ? v : null;
        }

        private static bool TagEnabled(GameItem item, string tag)
        {
            TagState raw = RawTag(item, tag);
            return raw != null && raw.IsEnabled();
        }

        private static int TagInt(GameItem item, string tag)
        {
            TagState raw = RawTag(item, tag);
            return raw == null ? 0 : raw.GetInt();
        }

        private static string TagString(GameItem item, string tag)
        {
            TagState raw = RawTag(item, tag);
            return raw == null ? null : raw.GetString();
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(TooltipUseHelper), "HasUseTooltip",
        new Type[] { typeof(GameItem), typeof(GameItem) })]
    internal static class ArcRepairUseTooltipMayPatch
    {
        private static bool Prefix(GameItem sourceItem, GameItem targetItem, ref bool __result)
        {
            try
            {
                if (!ArcRepair.IsRepairPair(sourceItem, targetItem)) return true;
                __result = true;
                return false;
            }
            catch (Exception e) { ArcLog.Error("repair use-tooltip may patch failed", e); return true; }
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(TooltipUseHelper), "HandleUseTooltip",
        new Type[] { typeof(GameItem), typeof(GameItem), typeof(RichTextBuilder) })]
    internal static class ArcRepairUseTooltipLinePatch
    {
        private static bool Prefix(GameItem sourceItem, GameItem targetItem, RichTextBuilder customBuilder)
        {
            try
            {
                if (!ArcRepair.IsRepairPair(sourceItem, targetItem)) return true;
                if (customBuilder != null)
                    customBuilder.Add(ArcRepair.DragHint, RenderHandler.ColorPalette.LightOrange);
                return false;
            }
            catch (Exception e) { ArcLog.Error("repair use-tooltip line patch failed", e); return true; }
        }
    }
}
