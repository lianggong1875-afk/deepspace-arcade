using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 原版标签打印机（普通机）在电玩这条线上的窄接线。
    ///
    /// 原版链路（共享 reference/Assembly-CSharp）：
    ///   ToolDirectory.CreateLabeler        —— 目标条件 = 自有 && LabelerHelper.GetEditableLabelCount>0
    ///   LabelerHelper.IsEditableLabelFeature —— 只认 category ∈ ItemConditionList.conditionLookup
    ///   LabelerUIManager.OpenUI            —— 为每个可编辑 feature 实例化 elementPrefab（LabelerElement）
    ///   LabelerElement.OnDropdownValueChanged —— 写 fakeCondition + SetExposed(false)，然后**无条件**调
    ///                                          WaterFeatureHelper.OnWaterLabelUpdated（它不看类型，必写 customIntValue1）
    ///   LabelerUIManager.Repeat / SaveCurrentLabels —— 按 category 记「上一次选择」
    ///
    /// 电玩的真伪/成色是**私有 category**（CATEGORY_GAME_LICENSE / CATEGORY_HW_CONDITION），
    /// 不在 conditionLookup 里。所以这里刻意**不**往那张全局表里加东西（那会让原版的
    /// 行构建、重复、按 category 找条件全部冒领外来同类 feature），而是：
    ///
    ///   1. 只对 <see cref="PostfixCount"/> 这一处做后置：把「本件有几个电玩可贴标签 feature」补进计数，
    ///      于是原版那两处目标条件（自有 + 计数>0）照旧生效，所有权与原版适用逻辑一个字没改；
    ///   2. 认件只有一个共同入口 <see cref="TargetOf(GameItem, out ItemFeature)"/>：它拿的是**同一件真实
    ///      GameItem**，不是「id + feature 列表」这种缺信息的替身。判据与鉴定兼容层同一口径：
    ///      · 光盘 = 名录整键命中的成品盘 id **且** 本件真带 GAME_DISC_TAG（空白盘只有 tag、id 不在名录）；
    ///      · 硬件 = ArcHardware.PartOfId 整键命中的 GPU/RAM（整机不算）**且** 本件真带 GAME_HARDWARE_TAG
    ///        **且** 带该型号自己那条 tag（GAME_GPU_TAG / GAME_RAM_TAG —— 工厂 Create 里两条都打）；
    ///      · 条件是**唯一、准确、启用**的那一条：category + identifier + Normale 三重命中，
    ///        且 !isDisabled、useCondition、realCondition 可读。重复的同款 feature（说不清哪条是真的）、
    ///        被禁用的、不走条件的、别的模组同 category 的，一律不认；
    ///   3. 行还是**原版的行**：克隆 elementPrefab 拿到同一个 TMP 名/当前值/下拉框，只把原版
    ///      LabelerElement 组件摘掉换成自己的 <see cref="ArcLabelerRow"/>。原版组件必须摘掉 ——
    ///      它的回调会去调 OnWaterLabelUpdated。克隆体在**完全核实剥离干净、控件可用、初始化成功之前
    ///      不挂到原生 layout**：原版 SaveCurrentLabels 是按 layout 子节点取 GetComponent&lt;LabelerElement&gt;()，
    ///      所以没挂上去的行原版根本看不见，绝不会去问一个没 InitElement 过的组件要 category；
    ///      中途任何异常都整行销毁（不走延时销毁），不继续。
    ///   4. 选择/重复都走 <see cref="Apply(GameItem, string)"/>：只有「印刷上的值真的换了一个」才写
    ///      fakeCondition + SetExposed(false)；原样选择、单纯开/关面板、原样重放都不写盘（不会隐式擦掉曝光）。
    ///      **判断"当前标签是什么"一律看印刷层 fakeCondition，不看 GetCurrentItemCondition()** ——
    ///      后者（宿主 ItemFeature.cs 371-378）在已曝光时返回 realCondition，也就是"玩家能看见的真相"，
    ///      不是"标签上印着什么"。混用会同时坏两个方向：真实 A / 印刷 B / 已曝光时，选 A（真改印）
    ///      被误判成无变更，选 B（标签本来就是 B）被误判成真变更并白擦掉已曝光的真相。
    ///      当前值文本与物品显示仍旧用可见真相（那才是"店里现在显示什么"）。
    ///   5. 写盘前**重核宿主状态**（见 <see cref="Apply(GameItem, string)"/> / <see cref="RowStillValid"/>）：
    ///      同一台 manager、面板真的开着、宿主当前项仍是这件实例、本件仍归玩家且没锁（
    ///      GeneralHelper.IsItemOwned && !IsItemLocked）、行里那条 feature 仍是这件货上的同一条。
    ///      无权 / 已锁 / 失效 / 未知一律不写。
    ///
    /// 扣价口径（关键）：标签与这件货自己的**真相**一致时，用这件货自己的条件对象
    /// （盗版单件实际扣价 -60/-55/-65、整备良品「成色：整备良品」文案都在那个对象里）；
    /// 不一致时才落到本模组的默认条件（正品 0 / 仿冒 0 / 全新件 0 / 翻新件 -40），
    /// 绝不把别件的单件扣价或整备状态通过重复带过来。
    /// </summary>
    internal static class ArcLabeler
    {
        // ================================================================ 词表（沿用本模组既有措辞）
        internal const string CategoryLabelLicense = "版权标识";
        internal const string CategoryLabelCondition = "成色";
        internal const string DiscGenuineDisplay = "版权标识：正品";
        internal const string DiscCounterfeitDisplay = "版权标识：仿冒";
        internal const string HwNewDisplay = "成色：全新件";
        internal const string HwRefurbDisplay = "成色：翻新件";

        /// <summary>光盘名后缀被替换成这个（只换显示，不改 item.name）。</summary>
        internal const string CounterfeitNameSuffix = "（仿冒）";

        // ================================================================ 门
        internal enum LabelTarget
        {
            None = 0,
            DiscLicense = 1,
            HardwareCondition = 2,
        }

        internal sealed class LabelOption
        {
            internal string Identifier;
            internal ItemCondition Condition;
        }

        /// <summary>
        /// 本件的**私有品类标记**读数（从真 GameItem 上取，纯值传递，离线可直接断言）。
        ///
        /// 工厂实际打的标记（ArcDiscs.CreateBlank/CreateDisc、ArcHardware.Create）：
        ///   · 成品盘：GAME_DISC_TAG（空白盘也有这条，所以 id 还必须整键命中名录）；
        ///   · 硬件：GAME_HARDWARE_TAG + 该型号自己那条 GAME_GPU_TAG / GAME_RAM_TAG / GAME_CONSOLE_TAG。
        /// 只有 id 而没有这些标记的货（别的模组碰巧同 id、被人为改过 tag 的）不认。
        /// </summary>
        internal struct KindTags
        {
            internal bool Disc;
            internal bool Hardware;
            internal bool Part;
        }

        internal static string SafeId(GameItem item)
        {
            try { return item == null ? null : item.identifier; } catch { return null; }
        }

        internal static List<ItemFeature> FeaturesOf(GameItem item)
        {
            try { return item == null ? null : item.itemFeatures; } catch { return null; }
        }

        /// <summary>只按 id 认品类（没有任何 Unity 依赖，回归可直接断言）。</summary>
        internal static LabelTarget KindOfId(string id)
        {
            if (string.IsNullOrEmpty(id)) return LabelTarget.None;
            try
            {
                if (ArcDiscs.TitleOfId(id) != null) return LabelTarget.DiscLicense;
            }
            catch { }
            try
            {
                ArcHardware.Part p = ArcHardware.PartOfId(id);
                // 整机（console）不进标签专类：只有显卡与内存条认成色标签。
                if (p != null && (p.Kind == "gpu" || p.Kind == "ram")) return LabelTarget.HardwareCondition;
            }
            catch { }
            return LabelTarget.None;
        }

        /// <summary>从真 GameItem 上读本件的私有品类标记（只读 tag，不写任何字段）。</summary>
        internal static KindTags TagsOf(GameItem item, string id)
        {
            KindTags tags = new KindTags();
            if (item == null || string.IsNullOrEmpty(id)) return tags;
            try { tags.Disc = item.IsTag(ArcDiscs.TagDisc); } catch { }
            try
            {
                ArcHardware.Part p = ArcHardware.PartOfId(id);
                if (p != null)
                {
                    tags.Hardware = item.IsTag(ArcHardware.TagHardware);
                    tags.Part = !string.IsNullOrEmpty(p.Tag) && item.IsTag(p.Tag);
                }
            }
            catch { }
            return tags;
        }

        /// <summary>私有标记是否与品类对得上（唯一判据见 <see cref="KindTags"/> 的说明）。</summary>
        internal static bool MarksMatch(LabelTarget target, KindTags tags)
        {
            if (target == LabelTarget.DiscLicense) return tags.Disc;
            if (target == LabelTarget.HardwareCondition) return tags.Hardware && tags.Part;
            return false;
        }

        /// <summary>
        /// 取本件那条**确切**的标签 feature：category + identifier + Normale 三重命中，
        /// 且必须是真的能用（!isDisabled、useCondition、realCondition 可读）并且**唯一**
        /// （同款 feature 出现两条就说不清哪条是真的，宁可不给标签）。
        /// </summary>
        internal static ItemFeature FeatureFor(LabelTarget target, List<ItemFeature> features)
        {
            if (features == null) return null;
            string cat, id;
            if (target == LabelTarget.DiscLicense)
            {
                cat = ArcDiscs.CategoryLicense; id = ArcDiscs.FeatureLicense;
            }
            else if (target == LabelTarget.HardwareCondition)
            {
                cat = ArcHardware.CategoryCondition; id = ArcHardware.FeatureCondition;
            }
            else return null;

            ItemFeature found = null;
            for (int i = 0; i < features.Count; i++)
            {
                ItemFeature f = features[i];
                if (f == null) continue;
                if (f.featureType != ItemFeature.FeatureType.Normale) continue;
                if (!string.Equals(f.category, cat, StringComparison.Ordinal)) continue;
                if (!string.Equals(f.identifier, id, StringComparison.Ordinal)) continue;
                if (f.isDisabled) continue;        // 被禁用的条件不是可贴项
                if (!f.useCondition) continue;     // 不走条件的 feature 读不出"当前值"
                if (found != null) return null;    // 重复的同款 feature：不认
                found = f;
            }
            return found;
        }

        /// <summary>0 = 真相是第一档（正品 / 全新），1 = 第二档（仿冒 / 翻新），-1 = 缺真相、不认。</summary>
        internal static int TruthIndex(LabelTarget target, ItemFeature f)
        {
            if (f == null || f.realCondition == null) return -1;
            string rid = f.realCondition.identifier;
            if (string.IsNullOrEmpty(rid)) return -1;
            if (target == LabelTarget.DiscLicense)
            {
                if (rid == ArcDiscs.CondGenuine) return 0;
                if (rid == ArcDiscs.CondCounterfeit) return 1;
                return -1;
            }
            if (target == LabelTarget.HardwareCondition)
            {
                if (rid == ArcHardware.CondNew) return 0;
                if (rid == ArcHardware.CondRefurb) return 1;
                return -1;
            }
            return -1;
        }

        // ================================================================ 印刷层（fakeCondition）读数
        /// <summary>
        /// 这件货**印刷上**的那条标签条件 —— 就是 fakeCondition 对象本身，与是否已曝光无关。
        /// 读不到（缺失/异常）返回 null。
        /// </summary>
        internal static ItemCondition PrintedCondition(ItemFeature f)
        {
            if (f == null) return null;
            try { return f.fakeCondition; } catch { return null; }
        }

        /// <summary>
        /// 印刷层上的 identifier（= 标签上印着什么）。**不是**"玩家现在看见什么"：
        /// 宿主 <c>ItemFeature.GetCurrentItemCondition()</c>（reference/Assembly-CSharp/ItemFeature.cs 371-378）
        /// 在已曝光时返回 realCondition，那是可见真相。
        /// 读不到印刷层 → null（不可能是"原样"，一次显式选择就是一次真改印）。
        /// </summary>
        internal static string PrintedIdentifier(ItemFeature f)
        {
            ItemCondition printed = PrintedCondition(f);
            if (printed == null) return null;
            try { return printed.identifier; } catch { return null; }
        }

        /// <summary>印刷层是不是已经就是这条（no-op 判定的唯一判据）。读不到印刷层 → 一律不算"一样"。</summary>
        internal static bool IsPrintedAs(ItemFeature f, string identifier)
        {
            if (string.IsNullOrEmpty(identifier)) return false;
            string printed = PrintedIdentifier(f);
            return printed != null && string.Equals(printed, identifier, StringComparison.Ordinal);
        }

        /// <summary>
        /// **生产共同入口**：计数、开面板、写盘、重复、名称后缀全部经过它，拿的是同一件真实 GameItem
        /// （id、feature 列表、私有 tag 都从这一件上取）。只给 id+features 的旧形态会丢掉
        /// 「成品盘 tag / GPU-RAM 类标」，那正是别的模组同 id 货能混进来的口子。
        /// </summary>
        internal static LabelTarget TargetOf(GameItem item, out ItemFeature feature)
        {
            feature = null;
            if (item == null) return LabelTarget.None;
            string id = SafeId(item);
            return TargetOf(id, FeaturesOf(item), TagsOf(item, id), out feature);
        }

        /// <summary>纯核心（离线可直接断言）：id 品类 + 私有标记 + 唯一准确启用的条件 feature。</summary>
        internal static LabelTarget TargetOf(string id, List<ItemFeature> features, KindTags tags, out ItemFeature feature)
        {
            feature = null;
            LabelTarget target = KindOfId(id);
            if (target == LabelTarget.None) return LabelTarget.None;
            if (!MarksMatch(target, tags)) return LabelTarget.None;
            ItemFeature f = FeatureFor(target, features);
            if (f == null) return LabelTarget.None;
            if (TruthIndex(target, f) < 0) return LabelTarget.None;
            feature = f;
            return target;
        }

        /// <summary>
        /// 本件额外贡献几个可贴标签项（0 或 1）。原版 IsEditableLabelFeature 一个都不改，
        /// 所以电玩的私有 category 永远进不了原版的行构建。
        /// </summary>
        internal static int ExtraCount(GameItem item)
        {
            ItemFeature f;
            return TargetOf(item, out f) == LabelTarget.None ? 0 : 1;
        }

        /// <summary>纯核心计数（回归直接断言用）。</summary>
        internal static int ExtraCount(string id, List<ItemFeature> features, KindTags tags)
        {
            ItemFeature f;
            return TargetOf(id, features, tags, out f) == LabelTarget.None ? 0 : 1;
        }

        // ================================================================ 选项与解析
        /// <summary>
        /// 本件的两个标签选项。与**本件真相**一致的那一档直接用 f.realCondition 这个对象
        /// （保留整备良品文案 / 盗版单件扣价），不一致的那一档用本模组默认条件。
        /// 每次调用新建默认条件实例，不维护任何可变的全局条件表。
        /// </summary>
        internal static List<LabelOption> OptionsOf(LabelTarget target, ItemFeature f)
        {
            List<LabelOption> opts = new List<LabelOption>(2);
            int truth = TruthIndex(target, f);
            if (truth < 0) return opts;

            if (target == LabelTarget.DiscLicense)
            {
                opts.Add(new LabelOption
                {
                    Identifier = ArcDiscs.CondGenuine,
                    Condition = truth == 0 ? f.realCondition : DefaultGenuine(),
                });
                opts.Add(new LabelOption
                {
                    Identifier = ArcDiscs.CondCounterfeit,
                    Condition = truth == 1 ? f.realCondition : DefaultCounterfeit(),
                });
            }
            else if (target == LabelTarget.HardwareCondition)
            {
                opts.Add(new LabelOption
                {
                    Identifier = ArcHardware.CondNew,
                    Condition = truth == 0 ? f.realCondition : DefaultNew(),
                });
                opts.Add(new LabelOption
                {
                    Identifier = ArcHardware.CondRefurb,
                    Condition = truth == 1 ? f.realCondition : DefaultRefurb(),
                });
            }
            return opts;
        }

        internal static ItemCondition Resolve(LabelTarget target, ItemFeature f, string identifier)
        {
            if (string.IsNullOrEmpty(identifier)) return null;
            List<LabelOption> opts = OptionsOf(target, f);
            for (int i = 0; i < opts.Count; i++)
            {
                if (string.Equals(opts[i].Identifier, identifier, StringComparison.Ordinal))
                    return opts[i].Condition;
            }
            return null;
        }

        // 默认条件（本模组口径，数值与原版一样的"两条互斥条件"结构）
        private static ItemCondition DefaultGenuine()
        {
            return new ItemCondition
            {
                category = ArcDiscs.CategoryLicense,
                identifier = ArcDiscs.CondGenuine,
                display = DiscGenuineDisplay,
                modValue = 0,
                modValueDisplay = 0,
                isTransformative = true,
                compareValue = 0,
            };
        }

        private static ItemCondition DefaultCounterfeit()
        {
            // 本件自己没有仿冒扣价（正版盘没有缺陷条件）：标签只改显示层，
            // 不把别张盗版盘的 -60/-55/-65 借过来，也不凭空造一个扣价。
            return new ItemCondition
            {
                category = ArcDiscs.CategoryLicense,
                identifier = ArcDiscs.CondCounterfeit,
                display = DiscCounterfeitDisplay,
                modValue = 0,
                modValueDisplay = 0,
                isTransformative = true,
                compareValue = -90,
            };
        }

        private static ItemCondition DefaultNew()
        {
            return new ItemCondition
            {
                category = ArcHardware.CategoryCondition,
                identifier = ArcHardware.CondNew,
                display = HwNewDisplay,
                modValue = 0,
                modValueDisplay = 0,
                isTransformative = true,
                compareValue = 0,
            };
        }

        private static ItemCondition DefaultRefurb()
        {
            // 翻新件的口径是本模组统一的 -40（ArcHardware.RefurbPenalty），不是某一件货的私有值。
            return new ItemCondition
            {
                category = ArcHardware.CategoryCondition,
                identifier = ArcHardware.CondRefurb,
                display = HwRefurbDisplay,
                modValue = ArcHardware.RefurbPenalty,
                modValueDisplay = ArcHardware.RefurbPenalty,
                isTransformative = true,
                compareValue = -50,
            };
        }

        // ================================================================ 写盘（唯一出口）
        /// <summary>
        /// 这件货现在还能不能由玩家贴标签：宿主的 <c>GeneralHelper.IsItemOwned</c> 为真、
        /// 且 <c>GeneralHelper.IsItemLocked</c>（LOCKED_TAG）为假。
        /// **任一项读不到都当不可写** —— "不知道"不是"可以写"，宁可不贴。
        /// </summary>
        internal static bool Writable(GameItem item)
        {
            if (item == null) return false;
            try
            {
                if (!GeneralHelper.IsItemOwned(item)) return false;
                if (GeneralHelper.IsItemLocked(item)) return false;
            }
            catch { return false; }
            return true;
        }

        /// <summary>行回调 / 重复真正写盘前的再核（纯判定，离线可断言）。见 <see cref="RowStillValid"/>。</summary>
        internal static bool StillLabelable(LabelTarget liveTarget, LabelTarget rowTarget,
                                           ItemFeature liveFeature, ItemFeature rowFeature)
        {
            if (liveTarget == LabelTarget.None || liveFeature == null) return false;
            if (liveTarget != rowTarget) return false;
            return ReferenceEquals(liveFeature, rowFeature);
        }

        /// <summary>
        /// 行回调写盘前的再核：重新过一遍门，要求「门现在给的还是行里记的那条 feature 实例」
        /// 并且「本件仍归玩家且没锁」。行的 feature 已经被换掉（换货 / 重载 / 条件被重建）时，
        /// 旧行不许把标签写到这件货的另一条 feature 上。
        /// </summary>
        internal static bool RowStillValid(GameItem item, ItemFeature rowFeature, LabelTarget rowTarget)
        {
            if (item == null || rowFeature == null) return false;
            ItemFeature live;
            LabelTarget liveTarget = TargetOf(item, out live);
            if (!StillLabelable(liveTarget, rowTarget, live, rowFeature)) return false;
            return Writable(item);
        }

        /// <summary>
        /// 贴标签（生产入口：同一件真实 GameItem 重新过一遍门）。
        /// 只有「印刷上的条件」与目标条件 identifier 不同才写盘：
        ///   · 原样选择 → 返回 false，一个字段都不动（不会擦掉曝光）；
        ///   · 真换了 → fakeCondition = 目标对象 + SetExposed(false)。
        /// 真实条件、物品 id、缺陷标记、磨损/整备状态、无关特征一概不碰。
        /// </summary>
        internal static bool Apply(GameItem item, string identifier)
        {
            ItemFeature f;
            LabelTarget target = TargetOf(item, out f);
            if (target == LabelTarget.None || f == null) return false;
            if (!Writable(item))
            {
                // 无权 / 已锁 / 状态读不到：一个字段都不写
                ArcLog.Warn("labeler: 这件货不归玩家 / 已锁 / 状态读不到，拒绝写标签 " + SafeId(item));
                return false;
            }
            return ApplyCore(target, f, identifier);
        }

        /// <summary>纯核心写盘（回归直接断言用）。</summary>
        internal static bool Apply(string id, List<ItemFeature> features, KindTags tags, string identifier)
        {
            ItemFeature f;
            LabelTarget target = TargetOf(id, features, tags, out f);
            return ApplyCore(target, f, identifier);
        }

        private static bool ApplyCore(LabelTarget target, ItemFeature f, string identifier)
        {
            if (target == LabelTarget.None || f == null) return false;

            ItemCondition next = Resolve(target, f, identifier);
            if (next == null) return false;

            // no-op 判据在**印刷层**：真实 A / 印刷 B / 已曝光时，选 B 是"标签本来就是 B"（不写、
            // 不擦曝光），选 A 才是真改印（一笔印对）。拿 GetCurrentItemCondition() 比会把两者都判反。
            if (IsPrintedAs(f, next.identifier)) return false;

            f.fakeCondition = next;
            f.SetExposed(false);
            return true;
        }

        // ================================================================ 重复上次选择
        /// <summary>
        /// 「上一次选择」只存 category → condition identifier 这种字符串（和原版 lastLabels 同构）。
        /// 真正的写盘一律回到 <see cref="Apply(GameItem, string)"/> 的精确门里重新解析，
        /// 所以重复**不可能**绕过门去写一个外来同 category 的 feature。
        /// </summary>
        private static readonly Dictionary<string, string> Stored = new Dictionary<string, string>();

        internal static void StoreFromRows(LabelerUIManager ui, GameItem currentItem)
        {
            if (ui == null || currentItem == null || ui.verticalLayoutGroup == null) return;
            // 不信静态镜像：CloseUI 的发起者必须就是记下的那台 manager，面板上还必须还是那件实例
            if (!ReferenceEquals(_openUi, ui)) return;
            if (!ReferenceEquals(_openItem, currentItem)) return;
            Transform root = ui.verticalLayoutGroup.transform;
            ClearStored();
            for (int i = 0; i < root.childCount; i++)
            {
                ArcLabelerRow row = null;
                try { row = root.GetChild(i).GetComponent<ArcLabelerRow>(); }
                catch { continue; }     // 原版用延时销毁清旧行，正在销毁的节点读到就跳过，不连累整张表
                if (row == null) continue;
                if (!row.StillOwned()) continue;   // 只记当前这次会话、同一件、且仍是我们自己的行
                ItemFeature f = row.Feature;
                if (f == null || string.IsNullOrEmpty(f.category)) continue;
                int idx = row.SelectedIndex();
                if (idx < 0 || idx >= row.Identifiers.Count) continue;
                Store(f.category, row.Identifiers[idx]);
            }
        }

        /// <summary>记一条「上次选择」（只存字符串；写盘永远回到精确门里重新解析）。</summary>
        internal static void Store(string category, string identifier)
        {
            if (string.IsNullOrEmpty(category) || string.IsNullOrEmpty(identifier)) return;
            Stored[category] = identifier;
        }

        internal static void ClearStored()
        {
            Stored.Clear();
        }

        internal static bool HasRepeatable(GameItem item)
        {
            ItemFeature f;
            LabelTarget target = TargetOf(item, out f);
            if (target == LabelTarget.None || f == null) return false;
            string want;
            if (!Stored.TryGetValue(f.category, out want)) return false;
            return Resolve(target, f, want) != null;
        }

        internal static bool HasRepeatable(string id, List<ItemFeature> features, KindTags tags)
        {
            ItemFeature f;
            LabelTarget target = TargetOf(id, features, tags, out f);
            if (target == LabelTarget.None || f == null) return false;
            string want;
            if (!Stored.TryGetValue(f.category, out want)) return false;
            return Resolve(target, f, want) != null;
        }

        internal static bool ApplyStored(GameItem item)
        {
            ItemFeature f;
            LabelTarget target = TargetOf(item, out f);
            if (target == LabelTarget.None || f == null) return false;
            string want;
            if (!Stored.TryGetValue(f.category, out want)) return false;
            return Apply(item, want);
        }

        internal static bool ApplyStored(string id, List<ItemFeature> features, KindTags tags)
        {
            ItemFeature f;
            LabelTarget target = TargetOf(id, features, tags, out f);
            if (target == LabelTarget.None || f == null) return false;
            string want;
            if (!Stored.TryGetValue(f.category, out want)) return false;
            return Apply(id, features, tags, want);
        }

        // ================================================================ 面板会话
        private static GameItem _openItem;
        private static LabelerUIManager _openUi;
        private static int _session;

        /// <summary>当前标签器面板上那件货（原版 curItem 的镜像，只给我们自己的重复/计数用）。</summary>
        internal static GameItem OpenItem
        {
            get { return _openItem; }
        }

        /// <summary>这次面板会话的序号：每次 OpenUI 递增，旧行靠它把自己认成过期行。</summary>
        internal static int Session
        {
            get { return _session; }
        }

        internal static void NoteOpenItem(LabelerUIManager ui, GameItem item)
        {
            _openUi = ui;
            _openItem = item;
            _session++;
        }

        internal static void ClearOpenItem()
        {
            _openItem = null;
            _openUi = null;
        }

        /// <summary>
        /// 这次面板会话还成立吗。**不信静态镜像**：调用方必须把它自己的 manager 实例
        /// （Repeat / CanRepeat / CloseUI 的 <c>__instance</c>）与宿主当前的项
        /// （<c>___curItem</c>：LabelerUIManager 的私有 curItem，Harmony 字段注入读取）一起传进来。
        /// 要求：manager 没被销毁、就是 Singleton.Instance、就是我们记下的那次打开、面板真的开着、
        /// 宿主当前项仍是这件实例、本件仍归玩家且没锁。
        /// </summary>
        internal static bool SessionAlive(LabelerUIManager ui, GameItem currentItem)
        {
            if (ui == null) return false;                // manager 已销毁（Unity 的 null 语义）
            if (currentItem == null) return false;       // 面板上没有当前项
            try
            {
                if (!ReferenceEquals(LabelerUIManager.Instance, ui)) return false;   // 不是当前这台
                if (!ReferenceEquals(_openUi, ui)) return false;                     // 不是我们记下的那次打开
                if (ui.panel == null || !ui.panel.activeInHierarchy) return false;   // 面板没开着
                if (!ReferenceEquals(_openItem, currentItem)) return false;          // 面板上已经换了另一件
            }
            catch { return false; }
            return Writable(currentItem);
        }

        // ================================================================ UI 接线
        /// <summary>
        /// 原版 OpenUI 之后补一行电玩自己的标签行（原生行一条不动）。
        /// 加行前先核两件事：发起的必须就是当前这台 manager，本件必须仍归玩家且没锁 ——
        /// 不成立就一行都不加（也就不会有任何写盘机会）。
        /// </summary>
        internal static void AddRows(LabelerUIManager ui, GameItem item)
        {
            if (ui == null || item == null) return;
            ItemFeature f;
            LabelTarget target = TargetOf(item, out f);
            if (target == LabelTarget.None || f == null) return;

            List<LabelOption> opts = OptionsOf(target, f);
            if (opts.Count == 0) return;

            LabelerUIManager live = null;
            try { live = LabelerUIManager.Instance; } catch { }
            if (live != null && !ReferenceEquals(live, ui))
            {
                ArcLog.Warn("labeler: 发起的不是当前这台 LabelerUIManager，本次不加标签行");
                return;
            }
            if (!Writable(item))
            {
                ArcLog.Warn("labeler: 这件货不归玩家 / 已锁 / 状态读不到，本次不加标签行 " + SafeId(item));
                return;
            }

            if (ui.verticalLayoutGroup == null || ui.elementPrefab == null)
            {
                ArcLog.Warn("labeler: 面板缺 verticalLayoutGroup/elementPrefab，本件不加标签行");
                return;
            }

            GameObject go = null;
            try { go = UnityEngine.Object.Instantiate(ui.elementPrefab); }   // 先**不挂**到原生 layout
            catch (Exception e) { ArcLog.Error("labeler: 克隆原生行失败", e); return; }
            if (go == null) return;

            // 1) 先取控件，再摘原生回调组件：原版 OnDropdownValueChanged 会无条件调
            //    WaterFeatureHelper.OnWaterLabelUpdated（必写 customIntValue1），电玩这条线不能留着它。
            LabelerElement native = go.GetComponent<LabelerElement>();
            if (native == null)
            {
                DiscardRow(go, "克隆行没有原生 LabelerElement，控件无从取用");
                return;
            }
            TextMeshProUGUI nameTmp = native.featureName;
            TextMeshProUGUI curTmp = native.currentFeatureDisplay;
            TMP_Dropdown dropdown = native.dropdown;
            if (dropdown == null)
            {
                DiscardRow(go, "原生行没有下拉框");
                return;
            }
            try { UnityEngine.Object.DestroyImmediate(native); }
            catch (Exception e)
            {
                DiscardRow(go, "原生 LabelerElement 剥离失败: " + e.Message);
                return;
            }
            // 2) 完全核实：克隆体（含子物体、含未激活）里不能再有任何原生回调组件
            LabelerElement[] leftovers = null;
            try { leftovers = go.GetComponentsInChildren<LabelerElement>(true); }
            catch (Exception e) { DiscardRow(go, "无法核实原生组件是否剥离: " + e.Message); return; }
            if (leftovers != null && leftovers.Length != 0)
            {
                DiscardRow(go, "克隆体里还留着 " + leftovers.Length + " 个原生 LabelerElement");
                return;
            }
            if (nameTmp == null || curTmp == null)
                ArcLog.Warn("labeler: 原生行缺名字/当前值文本，仅保留下拉框");

            // 3) 初始化；任何一步失败都整行销毁，绝不把一个半初始化的行挂进原生 layout
            ArcLabelerRow row = go.AddComponent<ArcLabelerRow>();
            row.Ui = ui;
            row.Session = _session;
            row.Item = item;
            row.Feature = f;
            row.TargetKind = target;
            row.Dropdown = dropdown;
            row.CurrentText = curTmp;
            for (int i = 0; i < opts.Count; i++)
            {
                row.Identifiers.Add(opts[i].Identifier);
                row.Displays.Add(opts[i].Condition == null ? "" : (opts[i].Condition.display ?? ""));
            }
            if (nameTmp != null)
                nameTmp.text = target == LabelTarget.DiscLicense ? CategoryLabelLicense : CategoryLabelCondition;

            try
            {
                dropdown.ClearOptions();
                List<TMP_Dropdown.OptionData> data = new List<TMP_Dropdown.OptionData>(row.Displays.Count);
                for (int i = 0; i < row.Displays.Count; i++) data.Add(new TMP_Dropdown.OptionData(row.Displays[i]));
                dropdown.AddOptions(data);
                // prefab 上那条持久监听指向刚被摘掉的原版组件，而且它是**序列化在 prefab 里**的：
                // RemoveAllListeners() 只清运行时表，不能宣称"prefab 的持久监听已经没了"。
                // 所以整条事件直接换成一个新的 DropdownEvent 实例（实装 TMP 的 onValueChanged 有公开
                // setter、DropdownEvent 有公开无参构造，专项回归里都断言了），再挂我们自己的回调。
                dropdown.onValueChanged = new TMP_Dropdown.DropdownEvent();

                // 下拉框初值取**印刷层**（fakeCondition）：它表示"标签上现在印着什么"，
                // 与选择时用的 no-op 判据同一口径。已曝光时它不等于可见真相，这正是我们要的。
                row.SetSilentValue(CurrentIndex(opts, PrintedCondition(f)));
                // 当前值文本仍旧走可见真相（GetCurrentItemCondition）：那是店里现在显示的东西。
                row.RefreshCurrent();
                dropdown.onValueChanged.AddListener(new UnityEngine.Events.UnityAction<int>(row.OnValueChanged));
            }
            catch (Exception e)
            {
                DiscardRow(go, "标签行初始化失败: " + e.Message);
                return;
            }

            // 4) 初始化成功之后才挂进原生 layout（在此之前原版 SaveCurrentLabels 看不到这一行）
            try { go.transform.SetParent(ui.verticalLayoutGroup.transform, false); }
            catch (Exception e)
            {
                DiscardRow(go, "挂进原生 layout 失败: " + e.Message);
                return;
            }

            try { if (ui.repeatButton != null) ui.repeatButton.SetActive(ui.CanRepeat()); } catch { }
        }

        /// <summary>
        /// 克隆行作废：**整行立即销毁**。刻意不用延时销毁 —— 延时销毁会让一个没 Init 过的
        /// 原生 LabelerElement 在本帧继续留在 layout 子节点里，原版 CloseUI→SaveCurrentLabels
        /// 就会读到它并空引用。销毁失败时停用并保持"未挂载"，同样不会出现在 layout 里。
        /// </summary>
        private static void DiscardRow(GameObject go, string reason)
        {
            if (go == null) return;
            ArcLog.Warn("labeler: " + reason + "，整行销毁（未挂到原生 layout）");
            try { UnityEngine.Object.DestroyImmediate(go); return; }
            catch (Exception e) { ArcLog.Error("labeler: 销毁克隆行失败，已停用且保持未挂载", e); }
            try { go.SetActive(false); } catch { }
        }

        internal static int CurrentIndex(List<LabelOption> opts, ItemCondition current)
        {
            if (opts == null || opts.Count == 0) return 0;
            if (current != null && !string.IsNullOrEmpty(current.identifier))
            {
                for (int i = 0; i < opts.Count; i++)
                {
                    if (string.Equals(opts[i].Identifier, current.identifier, StringComparison.Ordinal)) return i;
                }
            }
            return 0;
        }

        // ================================================================ 名称后缀（scoped 显示入口）
        /// <summary>
        /// 光盘名里硬编码的「（盒装正版）」在**当前版权条件已经是仿冒**时不能再继续冒称。
        ///
        /// 只走 <c>GameItem.GetDisplayName</c> 这一个显示入口，只认本模组已发布成品盘
        /// （同一件 GameItem 过 <see cref="TargetOf(GameItem, out ItemFeature)"/>：名录 id + GAME_DISC_TAG
        /// + 唯一启用的那条 license feature），只在当前可见条件（GetCurrentItemCondition，含已揭露的真条件）
        /// 是仿冒时替换既有后缀：
        ///   · 不改 item.name / 存档数据 / 原章 / 蓝色自定义名（自定义名是 tooltip 里另一段）；
        ///   · 未鉴定（fake 仍是正品）时一个字符都不动 —— 鉴别前不泄露；
        ///   · 同 category 的**另一条** feature 不参与（不给它冒领名字后缀的机会）。
        /// </summary>
        internal static string DisplayName(GameItem item, string name)
        {
            if (item == null) return name;
            bool knownTitle = false;
            string currentLicence = null;
            try
            {
                ItemFeature f;
                if (TargetOf(item, out f) == LabelTarget.DiscLicense)
                {
                    knownTitle = true;
                    ItemCondition cur = f.GetCurrentItemCondition();
                    currentLicence = cur == null ? null : cur.identifier;
                }
            }
            catch { return name; }
            return DisplayNameCore(name, knownTitle, currentLicence);
        }

        /// <summary>纯判定版（回归可直接断言）：只换「当前条件已经是仿冒」的那一段后缀。</summary>
        internal static string DisplayNameCore(string name, bool knownTitleDisc, string currentLicenceIdentifier)
        {
            if (string.IsNullOrEmpty(name)) return name;
            if (!name.EndsWith(ArcDiscs.GenuineNameSuffix, StringComparison.Ordinal)) return name;
            if (!knownTitleDisc) return name;
            if (!string.Equals(currentLicenceIdentifier, ArcDiscs.CondCounterfeit, StringComparison.Ordinal))
                return name;
            string baseName = name.Substring(0, name.Length - ArcDiscs.GenuineNameSuffix.Length);
            if (baseName.Length == 0) return name;
            return baseName + CounterfeitNameSuffix;
        }
    }

    /// <summary>
    /// 一行电玩标签：复用原生行的 TMP 文本与下拉框，回调归自己。
    /// 名字/当前值/下拉框都是原生 prefab 里的那几个控件，宿主声音与成就反馈照原版调。
    /// 回调与"上一次选择"都先核会话（<see cref="StillOwned"/>），过期行一个字段都不写。
    /// </summary>
    internal sealed class ArcLabelerRow : MonoBehaviour
    {
        internal LabelerUIManager Ui;
        internal int Session;
        internal GameItem Item;
        internal ItemFeature Feature;
        internal ArcLabeler.LabelTarget TargetKind;
        internal List<string> Identifiers = new List<string>();
        internal List<string> Displays = new List<string>();
        internal TMP_Dropdown Dropdown;
        internal TextMeshProUGUI CurrentText;

        internal int SelectedIndex()
        {
            try { return Dropdown == null ? -1 : Dropdown.value; } catch { return -1; }
        }

        /// <summary>
        /// 这一行现在还算不算"当前这次面板会话里、同一件货、仍是我们自己的"行。
        /// 四种过期情形都要挡住：换成别的 manager 实例、上一次开面板留下的旧行、
        /// 下拉框被挪走（不再是这一行的控件）、面板上已经换了另一件实例。
        /// </summary>
        internal bool StillOwned()
        {
            if (this == null) return false;
            try
            {
                LabelerUIManager ui = Ui;
                if (ui == null) return false;
                if (!ReferenceEquals(LabelerUIManager.Instance, ui)) return false;
                if (Session != ArcLabeler.Session) return false;
                if (ui.panel == null || !ui.panel.activeInHierarchy) return false;
                TMP_Dropdown dd = Dropdown;
                if (dd == null) return false;
                if (!dd.transform.IsChildOf(transform)) return false;
                GameItem item = Item;
                if (item == null) return false;
                return ReferenceEquals(ArcLabeler.OpenItem, item);
            }
            catch { return false; }
        }

        /// <summary>无通知初始化下拉框：实装 TMP 自带 SetValueWithoutNotify(int)，直接用，不做反射探测。</summary>
        internal void SetSilentValue(int index)
        {
            if (Dropdown == null) return;
            if (index < 0 || index >= Displays.Count) index = 0;
            Dropdown.SetValueWithoutNotify(index);
        }

        internal void RefreshCurrent()
        {
            if (CurrentText == null || Feature == null) return;
            try
            {
                ItemCondition cur = Feature.GetCurrentItemCondition();
                CurrentText.text = cur == null ? "" : (cur.display ?? "");
            }
            catch (Exception e) { ArcLog.Warn("labeler: 刷新当前值失败 " + e.Message); }
        }

        /// <summary>
        /// 玩家在下拉框里真的改了值。原样选择不写盘（判据是**印刷层**，见 ArcLabeler.IsPrintedAs），
        /// 真改了才走 fakeCondition + SetExposed(false)。
        /// 写盘前两道再核：这一行仍属于当前会话（<see cref="StillOwned"/>），
        /// 并且本件仍过门 / 行里那条 feature 仍是这件货上的同一条 / 本件仍归玩家且没锁（
        /// <see cref="ArcLabeler.RowStillValid"/>）。
        /// </summary>
        internal void OnValueChanged(int index)
        {
            try
            {
                if (!StillOwned()) return;                 // 过期行 / 换了货 / 面板已关：不写
                if (index < 0 || index >= Identifiers.Count) return;
                if (!ArcLabeler.RowStillValid(Item, Feature, TargetKind)) return;   // feature 被换掉 / 无权 / 已锁：不写
                bool changed = false;
                try { changed = ArcLabeler.Apply(Item, Identifiers[index]); }
                catch (Exception e) { ArcLog.Error("labeler: 贴标签失败", e); }
                RefreshCurrent();
                if (!changed) return;
                try { EmporiumAudioPlayer.Instance.audioLabeler.Play(); } catch { }
                try { AchievementTracker.Instance.CheckLowerLevelsSpecial(); } catch { }
            }
            catch (Exception e) { ArcLog.Warn("labeler: 下拉框回调异常 " + e.Message); }
        }
    }

    // ==================================================================== patches
    /// <summary>
    /// 原版那两处目标条件（ToolDirectory.CreateLabeler 的 may/can）读的就是这个计数。
    /// 只做加法，原版 feature 的判定（IsEditableLabelFeature）一个字没动。
    /// </summary>
    [HarmonyPatch(typeof(LabelerHelper), "GetEditableLabelCount")]
    internal static class ArcLabelerCountPatch
    {
        private static void Postfix(GameItem item, ref int __result)
        {
            try { __result += ArcLabeler.ExtraCount(item); }
            catch { }
        }
    }

    [HarmonyPatch(typeof(LabelerUIManager), "OpenUI")]
    internal static class ArcLabelerOpenPatch
    {
        /// <summary>
        /// 前置：先把「这次会话是同一 manager + 这件货」记下来。
        /// 必须早于方法体 —— 原版 OpenUI 方法体末尾自己会调一次 CanRepeat()，
        /// 那时若还挂着上一件的镜像，重复按钮就会被上一件的结果决定。
        /// </summary>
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

    /// <summary>
    /// 原版 CloseUI = SaveCurrentLabels()（清空 lastLabels 再按原生行重记）→ 音效 → 关面板 → curItem=null。
    /// 我们在它之前把「电玩自己的行」记到自己的表里（此时行还活着），原版的表一个字不脏。
    ///
    /// 读宿主当前项的办法：Harmony 的**字段注入** —— 参数名 <c>___curItem</c> 直接拿到
    /// LabelerUIManager 的私有字段 curItem（宿主 reference 第 14 行），不反射、不 Traverse、
    /// 也不猜"静态镜像就等于宿主当前项"。再配合 <c>__instance</c>：另一个 manager 实例调用
    /// CloseUI / Repeat / CanRepeat 时，我们从静态镜像里得到的东西一概不接受。
    /// </summary>
    [HarmonyPatch(typeof(LabelerUIManager), "CloseUI")]
    internal static class ArcLabelerClosePatch
    {
        private static void Prefix(LabelerUIManager __instance, GameItem ___curItem)
        {
            try { ArcLabeler.StoreFromRows(__instance, ___curItem); }
            catch (Exception e) { ArcLog.Error("labeler CloseUI prefix failed", e); }
        }

        private static void Postfix()
        {
            try { ArcLabeler.ClearOpenItem(); } catch { }
        }
    }

    [HarmonyPatch(typeof(LabelerUIManager), "CanRepeat")]
    internal static class ArcLabelerCanRepeatPatch
    {
        /// <summary>只有「同一台 manager + 面板开着 + 宿主当前项还是这件 + 本件可写」才给重复入口。</summary>
        private static void Postfix(LabelerUIManager __instance, GameItem ___curItem, ref bool __result)
        {
            if (__result) return;
            try
            {
                if (!ArcLabeler.SessionAlive(__instance, ___curItem)) return;
                __result = ArcLabeler.HasRepeatable(___curItem);
            }
            catch { }
        }
    }

    /// <summary>
    /// 重复上次选择：原版 Repeat 只处理它自己 lastLabels 里的原生 category（电玩的 category 永远不在里面），
    /// 所以在它前面把电玩那一条按精确门重放一次；之后原版自己会 OpenUI(curItem)，行会按新值重建。
    /// </summary>
    [HarmonyPatch(typeof(LabelerUIManager), "Repeat")]
    internal static class ArcLabelerRepeatPatch
    {
        private static void Prefix(LabelerUIManager __instance, GameItem ___curItem)
        {
            try
            {
                // 同一台 manager、面板开着、宿主当前项还是这件、本件仍归玩家且没锁 —— 否则一个字段都不写
                if (!ArcLabeler.SessionAlive(__instance, ___curItem)) return;
                ArcLabeler.ApplyStored(___curItem);
            }
            catch (Exception e) { ArcLog.Error("labeler Repeat prefix failed", e); }
        }
    }

    [HarmonyPatch(typeof(GameItem), "GetDisplayName")]
    internal static class ArcLabelerNamePatch
    {
        private static void Postfix(GameItem __instance, ref string __result)
        {
            try { __result = ArcLabeler.DisplayName(__instance, __result); } catch { }
        }
    }
}
