using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 原版标签打印机扩展：
    ///   · 为本模组盒装游戏盘（版权标识）和显卡/内存条（成色）在标签机面板追加下拉行；
    ///   · 剥离克隆行上的原版 LabelerElement（防止它调 WaterFeatureHelper.OnWaterLabelUpdated）；
    ///   · 印刷层（fakeCondition）与可见真相（GetCurrentItemCondition）分开：只有真正改印才写 fakeCondition 并清曝光；
    ///   · 当盘面当前可见条件为仿冒时，在 GetDisplayName 里把「（盒装正版）」显示为「（仿冒）」。
    /// </summary>
    internal static class ArcLabeler
    {
        internal const string CategoryLabelLicense = "版权标识";
        internal const string CategoryLabelCondition = "成色";
        internal const string DiscGenuineDisplay = "版权标识：正品";
        internal const string DiscCounterfeitDisplay = "版权标识：仿冒";
        internal const string HwNewDisplay = "成色：全新件";
        internal const string HwRefurbDisplay = "成色：翻新件";
        internal const string CounterfeitNameSuffix = "（仿冒）";

        internal enum LabelTarget { None = 0, DiscLicense = 1, HardwareCondition = 2 }

        internal sealed class LabelOption
        {
            internal string Identifier;
            internal ItemCondition Condition;
        }

        internal struct KindTags
        {
            internal bool Disc;
            internal bool Hardware;
            internal bool Part;
        }

        private static readonly Dictionary<string, string> Stored = new Dictionary<string, string>();
        private static GameItem _openItem;
        private static LabelerUIManager _openUi;

        internal static void ResetSessionState()
        {
            Stored.Clear();
            _openItem = null;
            _openUi = null;
        }

        internal static string SafeId(GameItem item) => item == null ? null : item.identifier;
        internal static List<ItemFeature> FeaturesOf(GameItem item) => item == null ? null : item.itemFeatures;

        internal static LabelTarget KindOfId(string id)
        {
            if (string.IsNullOrEmpty(id)) return LabelTarget.None;
            if (ArcDiscs.TitleOfId(id) != null) return LabelTarget.DiscLicense;
            ArcHardware.Part p = ArcHardware.PartOfId(id);
            if (p != null && (p.Kind == "gpu" || p.Kind == "ram")) return LabelTarget.HardwareCondition;
            return LabelTarget.None;
        }

        internal static KindTags TagsOf(GameItem item, string id)
        {
            KindTags tags = new KindTags();
            if (item == null || string.IsNullOrEmpty(id)) return tags;
            tags.Disc = item.IsTag(ArcDiscs.TagDisc);
            ArcHardware.Part p = ArcHardware.PartOfId(id);
            if (p != null)
            {
                tags.Hardware = item.IsTag(ArcHardware.TagHardware);
                tags.Part = !string.IsNullOrEmpty(p.Tag) && item.IsTag(p.Tag);
            }
            return tags;
        }

        internal static ItemFeature FeatureFor(LabelTarget target, List<ItemFeature> features)
        {
            if (features == null) return null;
            string cat, id;
            if (target == LabelTarget.DiscLicense) { cat = ArcDiscs.CategoryLicense; id = ArcDiscs.FeatureLicense; }
            else if (target == LabelTarget.HardwareCondition) { cat = ArcHardware.CategoryCondition; id = ArcHardware.FeatureCondition; }
            else return null;

            ItemFeature found = null;
            for (int i = 0; i < features.Count; i++)
            {
                ItemFeature f = features[i];
                if (f == null || f.featureType != ItemFeature.FeatureType.Normale || f.isDisabled || !f.useCondition) continue;
                if (f.category != cat || f.identifier != id) continue;
                if (found != null) return null;
                found = f;
            }
            return found;
        }

        internal static int TruthIndex(LabelTarget target, ItemFeature f)
        {
            string rid = f?.realCondition?.identifier;
            if (string.IsNullOrEmpty(rid)) return -1;
            if (target == LabelTarget.DiscLicense)
                return rid == ArcDiscs.CondGenuine ? 0 : (rid == ArcDiscs.CondCounterfeit ? 1 : -1);
            if (target == LabelTarget.HardwareCondition)
                return rid == ArcHardware.CondNew ? 0 : (rid == ArcHardware.CondRefurb ? 1 : -1);
            return -1;
        }

        internal static LabelTarget TargetOf(GameItem item, out ItemFeature feature)
        {
            feature = null;
            if (item == null) return LabelTarget.None;
            string id = item.identifier;
            return TargetOf(id, item.itemFeatures, TagsOf(item, id), out feature);
        }

        internal static LabelTarget TargetOf(string id, List<ItemFeature> features, KindTags tags, out ItemFeature feature)
        {
            feature = null;
            LabelTarget target = KindOfId(id);
            if (target == LabelTarget.None) return LabelTarget.None;
            if (target == LabelTarget.DiscLicense && !tags.Disc) return LabelTarget.None;
            if (target == LabelTarget.HardwareCondition && !(tags.Hardware && tags.Part)) return LabelTarget.None;

            ItemFeature f = FeatureFor(target, features);
            if (f == null || TruthIndex(target, f) < 0) return LabelTarget.None;
            feature = f;
            return target;
        }

        internal static int ExtraCount(GameItem item)
        {
            ItemFeature f;
            return TargetOf(item, out f) == LabelTarget.None ? 0 : 1;
        }

        internal static List<LabelOption> OptionsOf(LabelTarget target, ItemFeature f)
        {
            List<LabelOption> opts = new List<LabelOption>(2);
            int truth = TruthIndex(target, f);
            if (truth < 0) return opts;

            if (target == LabelTarget.DiscLicense)
            {
                opts.Add(new LabelOption { Identifier = ArcDiscs.CondGenuine, Condition = truth == 0 ? f.realCondition : DefaultCond(ArcDiscs.CategoryLicense, ArcDiscs.CondGenuine, DiscGenuineDisplay, 0, 0) });
                opts.Add(new LabelOption { Identifier = ArcDiscs.CondCounterfeit, Condition = truth == 1 ? f.realCondition : DefaultCond(ArcDiscs.CategoryLicense, ArcDiscs.CondCounterfeit, DiscCounterfeitDisplay, 0, -90) });
            }
            else if (target == LabelTarget.HardwareCondition)
            {
                opts.Add(new LabelOption { Identifier = ArcHardware.CondNew, Condition = truth == 0 ? f.realCondition : DefaultCond(ArcHardware.CategoryCondition, ArcHardware.CondNew, HwNewDisplay, 0, 0) });
                opts.Add(new LabelOption { Identifier = ArcHardware.CondRefurb, Condition = truth == 1 ? f.realCondition : DefaultCond(ArcHardware.CategoryCondition, ArcHardware.CondRefurb, HwRefurbDisplay, ArcHardware.RefurbPenalty, -50) });
            }
            return opts;
        }

        private static ItemCondition DefaultCond(string cat, string id, string display, int modVal, int compareVal)
        {
            return new ItemCondition
            {
                category = cat,
                identifier = id,
                display = display,
                modValue = modVal,
                modValueDisplay = modVal,
                isTransformative = true,
                compareValue = compareVal,
            };
        }

        private static ItemCondition Resolve(LabelTarget target, ItemFeature f, string identifier)
        {
            if (string.IsNullOrEmpty(identifier)) return null;
            foreach (LabelOption opt in OptionsOf(target, f))
                if (opt.Identifier == identifier) return opt.Condition;
            return null;
        }

        internal static bool Writable(GameItem item) =>
            item != null && GeneralHelper.IsItemOwned(item) && !GeneralHelper.IsItemLocked(item);

        internal static bool Apply(GameItem item, string identifier)
        {
            ItemFeature f;
            LabelTarget target = TargetOf(item, out f);
            if (target == LabelTarget.None || f == null || !Writable(item)) return false;

            ItemCondition next = Resolve(target, f, identifier);
            if (next == null) return false;
            // 未曝光时仅当印刷层已是目标值才跳过；已曝光件必须允许重贴回同款印刷层并清掉曝光态
            if (!f.IsExposed() && f.fakeCondition != null && f.fakeCondition.identifier == next.identifier) return false;

            f.fakeCondition = next;
            f.SetExposed(false);
            SyncDisplayName(item);
            return true;
        }

        // ================================================================ 面板会话与重复
        internal static void NoteOpenItem(LabelerUIManager ui, GameItem item) { _openUi = ui; _openItem = item; }
        internal static void ClearOpenItem() { _openUi = null; _openItem = null; }

        internal static bool SessionAlive(LabelerUIManager ui, GameItem currentItem)
        {
            return ui != null && currentItem != null
                && ReferenceEquals(_openUi, ui)
                && ReferenceEquals(_openItem, currentItem)
                && ui.panel != null && ui.panel.activeInHierarchy
                && Writable(currentItem);
        }

        internal static void StoreFromRows(LabelerUIManager ui, GameItem currentItem)
        {
            if (!SessionAlive(ui, currentItem) || ui.verticalLayoutGroup == null) return;
            Stored.Clear();
            Transform root = ui.verticalLayoutGroup.transform;
            for (int i = 0; i < root.childCount; i++)
            {
                ArcLabelerRow row = root.GetChild(i).GetComponent<ArcLabelerRow>();
                if (row == null || row.Feature == null || row.Dropdown == null) continue;
                int idx = row.Dropdown.value;
                if (idx >= 0 && idx < row.Identifiers.Count)
                    Stored[row.Feature.category] = row.Identifiers[idx];
            }
        }

        internal static bool HasRepeatable(GameItem item)
        {
            ItemFeature f;
            LabelTarget target = TargetOf(item, out f);
            string want;
            return target != LabelTarget.None && f != null
                && Stored.TryGetValue(f.category, out want)
                && Resolve(target, f, want) != null;
        }

        internal static bool ApplyStored(GameItem item)
        {
            ItemFeature f;
            LabelTarget target = TargetOf(item, out f);
            string want;
            if (target == LabelTarget.None || f == null || !Stored.TryGetValue(f.category, out want)) return false;
            return Apply(item, want);
        }

        internal static void AddRows(LabelerUIManager ui, GameItem item)
        {
            if (ui == null || item == null || ui.verticalLayoutGroup == null || ui.elementPrefab == null) return;
            if (!Writable(item)) return;

            ItemFeature f;
            LabelTarget target = TargetOf(item, out f);
            if (target == LabelTarget.None || f == null) return;
            List<LabelOption> opts = OptionsOf(target, f);
            if (opts.Count == 0) return;

            GameObject go = UnityEngine.Object.Instantiate(ui.elementPrefab);
            LabelerElement native = go.GetComponent<LabelerElement>();
            if (native == null || native.dropdown == null)
            {
                UnityEngine.Object.DestroyImmediate(go);
                return;
            }

            TextMeshProUGUI nameTmp = native.featureName;
            TextMeshProUGUI curTmp = native.currentFeatureDisplay;
            TMP_Dropdown dropdown = native.dropdown;
            UnityEngine.Object.DestroyImmediate(native);

            ArcLabelerRow row = go.AddComponent<ArcLabelerRow>();
            row.Ui = ui;
            row.Item = item;
            row.Feature = f;
            row.Dropdown = dropdown;
            row.CurrentText = curTmp;

            List<TMP_Dropdown.OptionData> data = new List<TMP_Dropdown.OptionData>(opts.Count);
            int curIdx = 0;
            string printedId = f.fakeCondition?.identifier;
            for (int i = 0; i < opts.Count; i++)
            {
                row.Identifiers.Add(opts[i].Identifier);
                string disp = opts[i].Condition?.display ?? "";
                data.Add(new TMP_Dropdown.OptionData(disp));
                if (printedId != null && opts[i].Identifier == printedId) curIdx = i;
            }

            if (nameTmp != null)
                nameTmp.text = target == LabelTarget.DiscLicense ? CategoryLabelLicense : CategoryLabelCondition;

            dropdown.ClearOptions();
            dropdown.AddOptions(data);
            dropdown.onValueChanged = new TMP_Dropdown.DropdownEvent();
            dropdown.SetValueWithoutNotify(curIdx);
            row.RefreshCurrent();
            dropdown.onValueChanged.AddListener(row.OnValueChanged);

            go.transform.SetParent(ui.verticalLayoutGroup.transform, false);
            if (ui.repeatButton != null) ui.repeatButton.SetActive(ui.CanRepeat());
        }

        internal static string DisplayName(GameItem item, string name)
        {
            if (item == null || string.IsNullOrEmpty(name)) return name;
            ItemFeature f;
            if (TargetOf(item, out f) != LabelTarget.DiscLicense) return name;
            bool isCounterfeitShown = f.GetCurrentItemCondition()?.identifier == ArcDiscs.CondCounterfeit;
            if (isCounterfeitShown)
            {
                if (!name.EndsWith(ArcDiscs.GenuineNameSuffix, StringComparison.Ordinal)) return name;
                string baseName = name.Substring(0, name.Length - ArcDiscs.GenuineNameSuffix.Length);
                return baseName.Length == 0 ? name : baseName + CounterfeitNameSuffix;
            }
            if (name.EndsWith(CounterfeitNameSuffix, StringComparison.Ordinal))
            {
                string baseName = name.Substring(0, name.Length - CounterfeitNameSuffix.Length);
                return baseName.Length == 0 ? name : baseName + ArcDiscs.GenuineNameSuffix;
            }
            return name;
        }

        /// <summary>
        /// 直接同步盒装光盘的 item.name，避免挂接全局高频热点 GameItem.GetDisplayName。
        /// 在贴标签、自检/对质曝光、检视打开与读档后调用，双向幂等同步「盒装正版」↔「（仿冒）」。
        /// </summary>
        internal static void SyncDisplayName(GameItem item)
        {
            if (item == null || string.IsNullOrEmpty(item.name)) return;
            string next = DisplayName(item, item.name);
            if (!string.Equals(next, item.name, StringComparison.Ordinal))
                item.name = next;
        }

        internal static void SyncAllLoadedNames()
        {
            ArcScan.Count(it =>
            {
                SyncDisplayName(it);
                return false;
            });
        }
    }

    internal sealed class ArcLabelerRow : MonoBehaviour
    {
        internal LabelerUIManager Ui;
        internal GameItem Item;
        internal ItemFeature Feature;
        internal List<string> Identifiers = new List<string>();
        internal TMP_Dropdown Dropdown;
        internal TextMeshProUGUI CurrentText;

        internal void RefreshCurrent()
        {
            if (CurrentText != null && Feature != null)
                CurrentText.text = Feature.GetCurrentItemCondition()?.display ?? "";
        }

        internal void OnValueChanged(int index)
        {
            try
            {
                if (!ArcLabeler.SessionAlive(Ui, Item)) return;
                if (index < 0 || index >= Identifiers.Count) return;
                bool changed = ArcLabeler.Apply(Item, Identifiers[index]);
                RefreshCurrent();
                if (!changed) return;
                if (EmporiumAudioPlayer.Instance != null) EmporiumAudioPlayer.Instance.audioLabeler.Play();
                if (AchievementTracker.Instance != null) AchievementTracker.Instance.CheckLowerLevelsSpecial();
            }
            catch (Exception e) { ArcLog.Error("labeler row callback failed", e); }
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(LabelerHelper), "GetEditableLabelCount", new Type[] { typeof(GameItem) })]
    internal static class ArcLabelerCountPatch
    {
        private static void Postfix(GameItem item, ref int __result)
        {
            try { __result += ArcLabeler.ExtraCount(item); }
            catch (Exception e) { ArcLog.Error("labeler count patch failed", e); }
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(LabelerUIManager), "OpenUI", new Type[] { typeof(GameItem) })]
    internal static class ArcLabelerOpenPatch
    {
        private static void Prefix(LabelerUIManager __instance, GameItem gameItem)
        {
            try { ArcLabeler.NoteOpenItem(__instance, gameItem); }
            catch (Exception e) { ArcLog.Error("labeler OpenUI prefix failed", e); }
        }

        private static void Postfix(LabelerUIManager __instance, GameItem gameItem)
        {
            try { ArcLabeler.AddRows(__instance, gameItem); }
            catch (Exception e) { ArcLog.Error("labeler OpenUI postfix failed", e); }
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(LabelerUIManager), "CloseUI", new Type[0])]
    internal static class ArcLabelerClosePatch
    {
        private static void Prefix(LabelerUIManager __instance, GameItem ___curItem)
        {
            try { ArcLabeler.StoreFromRows(__instance, ___curItem); }
            catch (Exception e) { ArcLog.Error("labeler CloseUI prefix failed", e); }
        }

        private static void Postfix() { ArcLabeler.ClearOpenItem(); }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(LabelerUIManager), "CanRepeat", new Type[0])]
    internal static class ArcLabelerCanRepeatPatch
    {
        private static void Postfix(LabelerUIManager __instance, GameItem ___curItem, ref bool __result)
        {
            if (__result) return;
            try
            {
                if (ArcLabeler.SessionAlive(__instance, ___curItem))
                    __result = ArcLabeler.HasRepeatable(___curItem);
            }
            catch (Exception e) { ArcLog.Error("labeler CanRepeat patch failed", e); }
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(LabelerUIManager), "Repeat", new Type[0])]
    internal static class ArcLabelerRepeatPatch
    {
        private static void Prefix(LabelerUIManager __instance, GameItem ___curItem)
        {
            try
            {
                if (ArcLabeler.SessionAlive(__instance, ___curItem))
                    ArcLabeler.ApplyStored(___curItem);
            }
            catch (Exception e) { ArcLog.Error("labeler Repeat patch failed", e); }
        }
    }
}
