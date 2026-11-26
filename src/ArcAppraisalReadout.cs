using System;
using System.Collections.Generic;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 一份只读读数：这件货到底是什么。
    ///
    /// 判据只有一条：**ItemCondition 的 realCondition.identifier**。
    /// 公开层（fakeCondition / display / 名字后缀 / 贴纸文字）一概不参与判定 ——
    /// 盗版盘的显示条件本来就伪装成正版，标签打印机还能再重打一遍公开层，
    /// 真相只存在 realCondition 里。
    /// </summary>
    internal sealed class AppraisalReport
    {
        internal const int KindDisc = 1;
        internal const int KindHardware = 2;

        internal int Kind;
        /// <summary>光盘：realCondition = genuineStamp。</summary>
        internal bool Genuine;
        /// <summary>硬件：realCondition = hwBrandNew。</summary>
        internal bool BrandNew;
        /// <summary>盘面成色（一手 / 二手 / 损坏 / 完好如新）；读不到就为 null。</summary>
        internal string WearZh;
        internal string WearEn;
        /// <summary>放大镜里确有的疑点检查项名（只列真实命中的，不编造）。</summary>
        internal readonly List<string> Issues = new List<string>();
        /// <summary>疑点读数是否可用（没有可靠数据时不显示这一行）。</summary>
        internal bool IssuesKnown;
        /// <summary>标签（印刷层）上写的档位，与真实档位不一致时才有值。</summary>
        internal string PrintedZh;
        internal string PrintedEn;
        /// <summary>印刷层 != 真实层：货上的标签/名字在骗人。</summary>
        internal bool PrintedDiffers;
        /// <summary>证据 id，仅用于日志与离线回归断言。</summary>
        internal string Source;
    }

    /// <summary>
    /// 判定与文案。整段不写任何物品属性、不发事件、不碰存档 —— 纯读。
    /// </summary>
    internal static class ArcAppraisalReadout
    {
        /// <summary>
        /// 是不是这个兼容层敢说话的物品。空白盘、仿 tag 的外模组货、
        /// 缺条件 / 条件被禁 / category 不对 / 条件标识不认识，一律返回 false（宁可不显示，也不误报）。
        /// </summary>
        internal static bool TryDescribe(GameItem item, out AppraisalReport report)
        {
            report = null;
            if (item == null) return false;
            try
            {
                string id = null;
                try { id = item.identifier; } catch { }
                if (string.IsNullOrEmpty(id)) return false;
                if (TryDescribeDisc(item, id, out report)) return true;
                if (TryDescribeHardware(item, id, out report)) return true;
                return false;
            }
            catch (Exception e)
            {
                ArcAppraisalLog.Once("describe:" + e.GetType().Name, "appraisal readout skipped: " + e.Message, false);
                report = null;
                return false;
            }
        }

        /// <summary>光盘：已注册盒装 id（各 title 的 GenuineId / PirateId 整键）+ TagDisc + license 条件。</summary>
        private static bool TryDescribeDisc(GameItem item, string id, out AppraisalReport report)
        {
            report = null;
            ArcDiscs.Title title = ArcDiscs.TitleOfId(id);
            if (title == null) return false;               // 空白盘 / 刻录芯片 / 别的模组碰巧同前缀
            if (!ItemHasTag(item, ArcDiscs.TagDisc)) return false;

            ItemFeature feature = FindFeature(item, ArcDiscs.CategoryLicense);
            if (!Usable(feature)) return false;
            string condition = feature.realCondition.identifier;
            bool genuine;
            if (string.Equals(condition, ArcDiscs.CondGenuine, StringComparison.Ordinal)) genuine = true;
            else if (string.Equals(condition, ArcDiscs.CondCounterfeit, StringComparison.Ordinal)) genuine = false;
            else return false;                              // 条件标识不认识：不猜

            AppraisalReport r = new AppraisalReport();
            r.Kind = AppraisalReport.KindDisc;
            r.Genuine = genuine;
            r.Source = id;
            DescribeLabel(feature, condition, r);
            DescribeWear(item, r);
            CollectIssues(item, r);
            report = r;
            return true;
        }

        /// <summary>硬件：PartOfId 整键（hw_&lt;part&gt; 与 hw_&lt;part&gt;_refurb）+ 总 tag + 该型号分种 tag + 成色条件。</summary>
        private static bool TryDescribeHardware(GameItem item, string id, out AppraisalReport report)
        {
            report = null;
            ArcHardware.Part part = ArcHardware.PartOfId(id);
            if (part == null) return false;                 // 没注册过的 hw_* 一律不算
            if (!ItemHasTag(item, ArcHardware.TagHardware)) return false;
            if (!ItemHasTag(item, part.Tag)) return false;  // 显卡 / 内存 / 整机各自的品类 tag

            ItemFeature feature = FindFeature(item, ArcHardware.CategoryCondition);
            if (!Usable(feature)) return false;
            string condition = feature.realCondition.identifier;
            bool brandNew;
            if (string.Equals(condition, ArcHardware.CondNew, StringComparison.Ordinal)) brandNew = true;
            else if (string.Equals(condition, ArcHardware.CondRefurb, StringComparison.Ordinal)) brandNew = false;
            else return false;

            AppraisalReport r = new AppraisalReport();
            r.Kind = AppraisalReport.KindHardware;
            r.BrandNew = brandNew;
            r.Source = id;
            DescribeLabel(feature, condition, r);
            CollectIssues(item, r);
            report = r;
            return true;
        }

        /// <summary>
        /// 标签在骗人没有：印刷层（fakeCondition）与真实层（realCondition）不是同一档时记下来。
        /// 这正是原版玩法里"名字/标签写着正版，其实是假的"那件事 ——
        /// 我们只把两边都读出来摆在一起，不替玩家下结论之外的任何改动（不碰 fakeCondition）。
        /// </summary>
        private static void DescribeLabel(ItemFeature feature, string realId, AppraisalReport r)
        {
            try
            {
                if (feature == null || feature.fakeCondition == null) return;
                string fakeId = feature.fakeCondition.identifier;
                if (string.IsNullOrEmpty(fakeId)) return;
                if (string.Equals(fakeId, realId, StringComparison.Ordinal)) return;
                r.PrintedZh = ConditionWord(fakeId, true);
                r.PrintedEn = ConditionWord(fakeId, false);
                r.PrintedDiffers = r.PrintedZh != null;
            }
            catch { }
        }

        /// <summary>条件标识 → 人话（不认识就返回 null，不硬翻）。</summary>
        private static string ConditionWord(string id, bool zh)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (string.Equals(id, ArcDiscs.CondGenuine, StringComparison.Ordinal)) return zh ? "正版" : "genuine";
            if (string.Equals(id, ArcDiscs.CondCounterfeit, StringComparison.Ordinal)) return zh ? "仿冒" : "counterfeit";
            if (string.Equals(id, ArcHardware.CondNew, StringComparison.Ordinal)) return zh ? "全新" : "brand new";
            if (string.Equals(id, ArcHardware.CondRefurb, StringComparison.Ordinal)) return zh ? "翻新" : "refurbished";
            return null;
        }

        /// <summary>盘面成色（同样只读 realCondition；不认识就不显示）。</summary>
        private static void DescribeWear(GameItem item, AppraisalReport r)
        {
            try
            {
                ItemFeature feature = FindFeature(item, ArcDiscs.CategoryWear);
                if (!Usable(feature)) return;
                string id = feature.realCondition.identifier;
                if (string.Equals(id, ArcDiscs.CondFirsthand, StringComparison.Ordinal)) { r.WearZh = "一手"; r.WearEn = "First-hand"; }
                else if (string.Equals(id, ArcDiscs.CondSecondhand, StringComparison.Ordinal)) { r.WearZh = "二手"; r.WearEn = "Second-hand"; }
                else if (string.Equals(id, ArcDiscs.CondDamaged, StringComparison.Ordinal)) { r.WearZh = "损坏"; r.WearEn = "Damaged"; }
                else if (string.Equals(id, ArcDiscs.CondMint, StringComparison.Ordinal)) { r.WearZh = "完好如新"; r.WearEn = "Polished"; }
            }
            catch { }
        }

        /// <summary>
        /// 疑点检查项：读 ArcInspect 自己的五个存档位（NamesFor / SlotCountOf / HasDefect）。
        /// 只把**确实命中缺陷**的项列出来；读不到就不给这一行。
        /// </summary>
        private static void CollectIssues(GameItem item, AppraisalReport r)
        {
            try
            {
                int slots = ArcInspect.SlotCountOf(item);
                string[] names = ArcInspect.NamesFor(item);
                if (names == null || slots <= 0) return;
                int count = Math.Min(slots, names.Length);
                for (int i = 0; i < count; i++)
                {
                    if (ArcInspect.HasDefect(item, i) && !string.IsNullOrEmpty(names[i])) r.Issues.Add(names[i]);
                }
                r.IssuesKnown = true;
            }
            catch { }
        }

        // ================================================================ 文案
        /// <summary>快照里那一行文字（中文「真伪：正版」/ 英文「Authenticity: Genuine」）。</summary>
        internal static string SnapshotText(AppraisalReport r, string locale)
        {
            if (r == null) return null;
            bool zh = IsChinese(locale);
            if (r.Kind == AppraisalReport.KindDisc)
            {
                return (zh ? "真伪：" : "Authenticity: ")
                       + (r.Genuine ? (zh ? "正版" : "Genuine") : (zh ? "盗版" : "Counterfeit"));
            }
            return (zh ? "成色：" : "Condition: ")
                   + (r.BrandNew ? (zh ? "全新件" : "Brand new") : (zh ? "翻新件" : "Refurbished"));
        }

        /// <summary>
        /// 窗口正文的文本行。第一行物品、第二行真相、然后是可选的成色与疑点、最后一行只读来源说明。
        /// （不出现那三类原版货的五项占位。）
        /// </summary>
        internal static List<string> PlanLines(AppraisalReport r, string itemName, string locale)
        {
            List<string> lines = new List<string>();
            if (r == null) return lines;
            bool zh = IsChinese(locale);

            // 物品名只照抄"货上写的名字"——它可能是被标签机改过的假名，
            // 所以真伪**绝不从名字里推**，单独一行给我们的判定（来自 realCondition）。
            lines.Add((zh ? "物品：" : "Item: ") + SafeName(itemName));
            lines.Add("<b>" + (zh ? "检测：" : "Result: ") + "</b>" + VerdictText(r, zh));

            // 标签/名字在骗人时单独指出来（货上写的 ≠ 实物）。
            if (r.PrintedDiffers)
            {
                string printed = zh ? r.PrintedZh : r.PrintedEn;
                lines.Add("<color=#BE514C>"
                          + (zh ? "标签：印着「" + printed + "」，与实物不符"
                                : "Label: printed as \"" + printed + "\", but the item is not")
                          + "</color>");
            }

            if (r.Kind == AppraisalReport.KindDisc)
            {
                if (!string.IsNullOrEmpty(zh ? r.WearZh : r.WearEn))
                {
                    string wear = zh ? r.WearZh : r.WearEn;
                    bool bad = string.Equals(wear, "损坏", StringComparison.Ordinal) || string.Equals(wear, "Damaged", StringComparison.Ordinal);
                    lines.Add((zh ? "成色：" : "Condition: ") + (bad ? "<color=#BE514C>" + wear + "</color>" : wear));
                }
            }

            if (r.IssuesKnown)
            {
                if (r.Issues.Count == 0)
                {
                    lines.Add((zh ? "疑点：" : "Issues: ") + "<color=#00B500>" + (zh ? "未见异常" : "none found") + "</color>");
                }
                else if (zh)
                {
                    lines.Add("疑点：<color=#E4A7A0>" + Join(r.Issues, "、") + "</color>");
                }
                else
                {
                    // 检查项名只有中文业务名，英文界面不硬译，只报数量
                    lines.Add("Issues: <color=#E4A7A0>" + r.Issues.Count
                              + (r.Issues.Count == 1 ? " flagged check" : " flagged checks") + "</color>");
                }
            }

            lines.Add("<color=#BDB6B0>" + (zh ? "只读 · 深空电玩" : "Read-only · Deep Space Arcade") + "</color>");
            return lines;
        }

        /// <summary>真伪那一个词（带颜色）。只由 realCondition 决定，从不看物品名。</summary>
        private static string VerdictText(AppraisalReport r, bool zh)
        {
            if (r == null) return "";
            if (r.Kind == AppraisalReport.KindDisc)
                return Color(r.Genuine, r.Genuine ? (zh ? "正版" : "Genuine") : (zh ? "盗版" : "Counterfeit"));
            return Color(r.BrandNew, r.BrandNew ? (zh ? "全新件" : "Brand new") : (zh ? "翻新件" : "Refurbished"));
        }

        private static string Color(bool good, string text)
        {
            return "<color=" + (good ? "#00B500" : "#BE514C") + ">" + text + "</color>";
        }

        private static string SafeName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "?";
            return name.Replace("<", "＜").Replace(">", "＞");
        }

        private static string Join(List<string> items, string separator)
        {
            string text = "";
            for (int i = 0; i < items.Count; i++)
            {
                if (i > 0) text += separator;
                text += items[i];
            }
            return text;
        }

        /// <summary>与助手同一套口径：zh / zh-CN / zh-Hans… 都算中文，其它按英文。</summary>
        internal static bool IsChinese(string locale)
        {
            if (string.IsNullOrEmpty(locale)) return false;
            string code = locale.Trim().Replace('_', '-').ToLowerInvariant();
            return code == "zh" || code.StartsWith("zh-", StringComparison.Ordinal);
        }

        // ================================================================ 条件读取
        private static ItemFeature FindFeature(GameItem item, string category)
        {
            try { return item.FindItemFeatureByCategory(category); }
            catch { return null; }
        }

        /// <summary>条件必须真能用：存在、没被禁用、走条件、真相层有标识。</summary>
        private static bool Usable(ItemFeature feature)
        {
            return feature != null
                   && !feature.isDisabled
                   && feature.useCondition
                   && feature.realCondition != null
                   && !string.IsNullOrEmpty(feature.realCondition.identifier);
        }

        private static bool ItemHasTag(GameItem item, string tag)
        {
            try { return !string.IsNullOrEmpty(tag) && item.IsTag(tag); }
            catch { return false; }
        }
    }
}
