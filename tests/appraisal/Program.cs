using System;
using System.Collections.Generic;
using System.Reflection;
using DeepSpaceArcade;
using UnityEngine;

/// <summary>
/// 鉴定浮窗与"识破假货"台词的离线回归。
///
/// 只测纯逻辑：ArcClientExpose.LineFor（哪两句话、什么时候给）与
/// ArcAppraisalReadout.SnapshotText / PlanLines（窗口正文的每一行）。
/// 这两块都是玩家直接看见的字，之前出过「物品：？」这种事故，必须有用例守着。
///
/// 不测的部分：TryDescribe 需要真实的 GameItem（宿主 abstract 类），
/// 那部分目前只有真机证据（见 PROGRESS.md 的 lead-pane-023/024）。
/// </summary>
internal static class Entry
{
    private static int checks;
    private static int failures;

    public static int Main(string[] args)
    {
        // 脱机跑：UnityEngine.Color 这类宿主类型在游戏的 Managed 目录里，按需从那里捞。
        // 参数虽然只有一个，但所有断言都在托管侧，不碰任何 Unity native。
        if (args != null && args.Length > 0 && System.IO.Directory.Exists(args[0]))
        {
            string managedDir = args[0];
            AppDomain.CurrentDomain.AssemblyResolve += (sender, e) =>
            {
                try
                {
                    string simple = new AssemblyName(e.Name).Name + ".dll";
                    string path = System.IO.Path.Combine(managedDir, simple);
                    return System.IO.File.Exists(path) ? Assembly.LoadFrom(path) : null;
                }
                catch { return null; }
            };
        }
        Console.WriteLine("=== appraisal regression ===");
        ClientExposeLines();
        NpcTraits();
        DiscLines();
        HardwareLines();
        LocaleLines();
        SnapshotLines();
        SpriteCells();
        DescribeGuards();
        RefurbishGuards();
        ConfrontVerdict();
        Console.WriteLine();
        Console.WriteLine("Appraisal: " + checks + " assertions, " + failures + " failed.");
        return failures != 0 ? 1 : 0;
    }

    // ------------------------------------------------------------------ harness
    private static void Check(bool ok, string name, string detail)
    {
        checks++;
        if (ok) { Console.WriteLine("PASS " + name); return; }
        failures++;
        Console.WriteLine("FAIL " + name + (detail == null ? "" : "  [" + detail + "]"));
    }

    private static void Check(bool ok, string name) { Check(ok, name, null); }

    private static void Has(List<string> lines, string needle, string name)
    {
        string all = lines == null ? "" : string.Join(" | ", lines.ToArray());
        Check(all.IndexOf(needle, StringComparison.Ordinal) >= 0, name, all);
    }

    private static void HasNot(List<string> lines, string needle, string name)
    {
        string all = lines == null ? "" : string.Join(" | ", lines.ToArray());
        Check(all.IndexOf(needle, StringComparison.Ordinal) < 0, name, all);
    }

    private static AppraisalReport Disc(bool genuine, string wearZh = null, string wearEn = null,
                                        bool issuesKnown = false, string[] issues = null,
                                        string printedZh = null, string printedEn = null)
    {
        AppraisalReport r = new AppraisalReport();
        r.Kind = AppraisalReport.KindDisc;
        r.Genuine = genuine;
        r.Source = genuine ? "gd_g_thatgame" : "gd_p_thatgame";
        r.WearZh = wearZh;
        r.WearEn = wearEn;
        r.IssuesKnown = issuesKnown;
        if (issues != null) { for (int i = 0; i < issues.Length; i++) r.Issues.Add(issues[i]); }
        r.PrintedZh = printedZh;
        r.PrintedEn = printedEn;
        r.PrintedDiffers = printedZh != null;
        return r;
    }

    private static AppraisalReport Hardware(bool brandNew, string[] issues = null, string printedZh = null, string printedEn = null)
    {
        AppraisalReport r = new AppraisalReport();
        r.Kind = AppraisalReport.KindHardware;
        r.BrandNew = brandNew;
        r.Source = brandNew ? "hw_gpu_mk2" : "hw_gpu_mk2_refurb";
        r.IssuesKnown = true;                       // 硬件一律带疑点行
        if (issues != null) { for (int i = 0; i < issues.Length; i++) r.Issues.Add(issues[i]); }
        r.PrintedZh = printedZh;
        r.PrintedEn = printedEn;
        r.PrintedDiffers = printedZh != null;
        return r;
    }

    // ------------------------------------------------------------------ 台词
    // ------------------------------------------------------------------ 来客看货档位（真行为，不是源码文本）
    /// <summary>
    /// ArcNpcTraits 的四档能力表。档位表是纯字符串判定，脱机直接打，不造宿主 ItemFeature。
    /// 之前这块只有 showcase 的静态文本断言（H50~H58），这里补真正跑一遍的断言。
    /// </summary>
    private static void NpcTraits()
    {
        string defect = ArcDiscs.CategoryDefect;
        string wear = ArcDiscs.CategoryWear;
        string license = ArcDiscs.CategoryLicense;
        string hw = ArcHardware.CategoryCondition;
        string console = ArcConsole.CategoryConsoleBuild;
        string release = ArcRelease.CategoryRelease;

        Check(!ArcNpcTraits.CanSeeCategory(ArcNpcTraits.Eye.Blunt, defect), "blunt cannot see disc defect");
        Check(!ArcNpcTraits.CanSeeCategory(ArcNpcTraits.Eye.Blunt, wear), "blunt cannot see disc wear");
        Check(!ArcNpcTraits.CanSeeCategory(ArcNpcTraits.Eye.Blunt, license), "blunt cannot see the counterfeit licence");
        Check(!ArcNpcTraits.CanSeeCategory(ArcNpcTraits.Eye.Blunt, hw), "blunt cannot see refurbished hardware");

        Check(ArcNpcTraits.CanSeeCategory(ArcNpcTraits.Eye.Basic, defect), "basic sees the disc defect");
        Check(!ArcNpcTraits.CanSeeCategory(ArcNpcTraits.Eye.Basic, wear), "basic cannot see disc wear");
        Check(!ArcNpcTraits.CanSeeCategory(ArcNpcTraits.Eye.Basic, license), "basic cannot see the counterfeit licence");
        Check(!ArcNpcTraits.CanSeeCategory(ArcNpcTraits.Eye.Basic, hw), "basic cannot see refurbished hardware");

        Check(ArcNpcTraits.CanSeeCategory(ArcNpcTraits.Eye.Sharp, defect), "sharp sees the disc defect");
        Check(ArcNpcTraits.CanSeeCategory(ArcNpcTraits.Eye.Sharp, wear), "sharp sees disc wear");
        Check(ArcNpcTraits.CanSeeCategory(ArcNpcTraits.Eye.Sharp, hw), "sharp sees refurbished hardware");
        Check(ArcNpcTraits.CanSeeCategory(ArcNpcTraits.Eye.Sharp, console), "sharp sees the console build");
        Check(!ArcNpcTraits.CanSeeCategory(ArcNpcTraits.Eye.Sharp, license), "sharp STILL cannot see the counterfeit licence");
        Check(!ArcNpcTraits.CanSeeCategory(ArcNpcTraits.Eye.Sharp, release), "sharp does not track the weekly release");

        Check(ArcNpcTraits.CanSeeCategory(ArcNpcTraits.Eye.Trained, defect), "trained sees the disc defect");
        Check(ArcNpcTraits.CanSeeCategory(ArcNpcTraits.Eye.Trained, wear), "trained sees disc wear");
        Check(ArcNpcTraits.CanSeeCategory(ArcNpcTraits.Eye.Trained, license), "trained sees the counterfeit licence");
        Check(ArcNpcTraits.CanSeeCategory(ArcNpcTraits.Eye.Trained, hw), "trained sees refurbished hardware");
        Check(ArcNpcTraits.CanSeeCategory(ArcNpcTraits.Eye.Trained, console), "trained sees the console build");
        Check(ArcNpcTraits.CanSeeCategory(ArcNpcTraits.Eye.Trained, release), "trained sees the weekly release");

        Check(!ArcNpcTraits.CanSeeCategory(ArcNpcTraits.Eye.Trained, "CATEGORY_WATER_PURITY"), "vanilla water purity is not ours");
        Check(!ArcNpcTraits.CanSeeCategory(ArcNpcTraits.Eye.Trained, "CATEGORY_GENUINE_CIGARETTE"), "vanilla cigarette is not ours");
        Check(!ArcNpcTraits.CanSeeCategory(ArcNpcTraits.Eye.Trained, null), "null category is not ours");
        Check(!ArcNpcTraits.CanSeeCategory(ArcNpcTraits.Eye.Trained, ""), "empty category is not ours");

        Check(ArcNpcTraits.Wrap(null, ArcNpcTraits.Eye.Blunt) != null, "wrap tolerates a missing vanilla tier");
        Check(ArcNpcTraits.Wrap(null, ArcNpcTraits.Eye.Trained) != null, "wrap tolerates a missing vanilla tier (trained)");
        // 禁收名单：正版 / 全新件绝不许混进来（误伤正版是这类黑名单最要命的错法）
        string[] pirates = ArcNpcTraits.PirateIds();
        string[] refurbs = ArcNpcTraits.RefurbIds();
        Check(pirates.Length == ArcDiscs.Titles.Length, "pirate blacklist covers every title", "got " + pirates.Length);
        Check(pirates.Length > 0, "pirate blacklist is not empty");
        Check(refurbs.Length == ArcHardware.Parts.Length, "refurb blacklist covers every part", "got " + refurbs.Length);
        int badPirateId = 0;
        for (int i = 0; i < pirates.Length; i++)
        {
            if (!pirates[i].StartsWith(ArcDiscs.PrefixPirate, StringComparison.Ordinal)) badPirateId++;
        }
        Check(badPirateId == 0, "every blacklisted disc id carries the pirate prefix", "bad " + badPirateId);
        int badRefurbId = 0;
        for (int i = 0; i < refurbs.Length; i++)
        {
            if (!refurbs[i].EndsWith(ArcHardware.RefurbSuffix, StringComparison.Ordinal)) badRefurbId++;
        }
        Check(badRefurbId == 0, "every blacklisted hardware id ends with the refurb suffix", "bad " + badRefurbId);
        System.Collections.Generic.HashSet<string> aHash = new System.Collections.Generic.HashSet<string>(pirates, StringComparer.Ordinal);
        int genuineLeak = 0;
        for (int i = 0; i < ArcDiscs.Titles.Length; i++)
        {
            if (aHash.Contains(ArcDiscs.PrefixGenuine + ArcDiscs.Titles[i].Key)) genuineLeak++;
        }
        Check(genuineLeak == 0, "NO genuine disc id leaks into the blacklist", "leak " + genuineLeak);
        System.Collections.Generic.HashSet<string> bHash = new System.Collections.Generic.HashSet<string>(refurbs, StringComparer.Ordinal);
        int newPartLeak = 0;
        for (int i = 0; i < ArcHardware.Parts.Length; i++)
        {
            if (bHash.Contains(ArcHardware.Parts[i].Id)) newPartLeak++;
        }
        Check(newPartLeak == 0, "NO brand-new part id leaks into the refurb blacklist", "leak " + newPartLeak);
    }

    private static void ClientExposeLines()
    {
        // 常量本身：台词要认的那两个 category / condition 就是生产代码用的那两个（不是抄字符串）
        Check(ArcDiscs.CategoryLicense == "CATEGORY_GAME_LICENSE", "disc license category id unchanged");
        Check(ArcDiscs.CondCounterfeit == "counterfeitStamp", "counterfeit condition id unchanged");
        Check(ArcHardware.CategoryCondition == "CATEGORY_HW_CONDITION", "hardware condition category id unchanged");
        Check(ArcHardware.CondRefurb == "hwRefurbished", "refurbished condition id unchanged");

        Check(ArcClientExpose.LineFor(ArcDiscs.CategoryLicense, ArcDiscs.CondCounterfeit) == ArcClientExpose.DiscCaught,
              "a pirate disc gets the disc line");
        Check(ArcClientExpose.LineFor(ArcHardware.CategoryCondition, ArcHardware.CondRefurb) == ArcClientExpose.HardwareCaught,
              "a refurbished part gets the hardware line");

        // 原版那句「这些是假烟！」改两个字的产物，不许自由发挥
        Check(ArcClientExpose.DiscCaught == "这盘是假货！", "disc line is the edited vanilla wording");
        Check(ArcClientExpose.HardwareCaught == "这是翻新件！", "hardware line is the edited vanilla wording");

        // 交叉组合、正版、其它品类：一律交回原版（返回 null，走它的兜底句）
        Check(ArcClientExpose.LineFor(ArcDiscs.CategoryLicense, ArcHardware.CondRefurb) == null,
              "a refurbished condition under the disc category is not ours");
        Check(ArcClientExpose.LineFor(ArcHardware.CategoryCondition, ArcDiscs.CondCounterfeit) == null,
              "a counterfeit stamp under the hardware category is not ours");
        Check(ArcClientExpose.LineFor(ArcDiscs.CategoryLicense, ArcDiscs.CondGenuine) == null,
              "a genuine disc keeps the vanilla fallback line");
        Check(ArcClientExpose.LineFor(ArcHardware.CategoryCondition, ArcHardware.CondNew) == null,
              "a brand new part keeps the vanilla fallback line");
        Check(ArcClientExpose.LineFor("CATEGORY_CIGARETTE", "counterfeitStamp") == null,
              "another category is never taken over");
        Check(ArcClientExpose.LineFor(null, ArcDiscs.CondCounterfeit) == null, "null category is not ours");
        Check(ArcClientExpose.LineFor(ArcDiscs.CategoryLicense, null) == null, "null condition is not ours");
        Check(ArcClientExpose.LineFor("", "") == null, "empty strings are not ours");
    }

    // ------------------------------------------------------------------ 光盘窗口
    private static void DiscLines()
    {
        AppraisalReport genuine = Disc(true, "全新", "Pristine", true, new string[0]);
        List<string> ok = ArcAppraisalReadout.PlanLines(genuine, "那个游戏 VI（盒装正版）", "zh-CN");
        Check(ok.Count == 5, "genuine disc with wear prints item / result / wear / issues / footer", "lines=" + ok.Count);
        Has(ok, "物品：那个游戏 VI（盒装正版）", "genuine disc copies the name written on the goods");
        Has(ok, "检测：</b><color=#00B500>正版</color>", "genuine disc verdict is green 正版");
        Has(ok, "疑点：<color=#00B500>未见异常", "no issue prints 未见异常 in green");
        Has(ok, "只读 · 深空电玩", "footer is the read-only source line");
        HasNot(ok, "标签：", "a honest label prints no label warning");

        // 盗版：名字本身可能就被标签机改成了正版名，判定必须只认 realCondition
        AppraisalReport pirate = Disc(false, "一手", "Second hand", true,
                                      new[] { "全息防伪环", "盘面印刷色", "中心孔倒角" },
                                      "正版", "Genuine");
        List<string> bad = ArcAppraisalReadout.PlanLines(pirate, "那个游戏 VI（盒装正版）", "zh-CN");
        Has(bad, "物品：那个游戏 VI（盒装正版）", "a forged name is still copied verbatim");
        Has(bad, "检测：</b><color=#BE514C>盗版</color>", "counterfeit verdict is red 盗版 even when the name says genuine");
        Has(bad, "标签：印着「正版」，与实物不符", "the lying label is called out");
        Has(bad, "成色：一手", "wear is printed for a disc");
        Has(bad, "疑点：<color=#E4A7A0>全息防伪环、盘面印刷色、中心孔倒角", "every flagged check is listed");
        Check(bad.Count == 6, "pirate disc with a lying label prints 6 lines", "lines=" + bad.Count);

        // 成色「损坏」要标红
        AppraisalReport damaged = Disc(true, "损坏", "Damaged", false);
        List<string> wear = ArcAppraisalReadout.PlanLines(damaged, "碟", "zh");
        Has(wear, "成色：<color=#BE514C>损坏", "damaged wear is wrapped in a colour tag");
        HasNot(wear, "疑点：", "issuesKnown=false prints no issue line");

        // 名字里的尖括号会被当成富文本，必须转义
        List<string> escaped = ArcAppraisalReadout.PlanLines(genuine, "<b>假名字</b>", "zh");
        Has(escaped, "物品：＜b＞假名字＜/b＞", "angle brackets in the item name are escaped");
        HasNot(escaped, "物品：<b>", "raw markup never reaches the item line");
        List<string> unnamed = ArcAppraisalReadout.PlanLines(genuine, null, "zh");
        Has(unnamed, "物品：?", "an empty name falls back to a question mark");
    }

    // ------------------------------------------------------------------ 硬件窗口
    private static void HardwareLines()
    {
        List<string> fresh = ArcAppraisalReadout.PlanLines(Hardware(true, new string[0]), "「棱镜」MK-II 光栅协处理器", "zh-CN");
        Has(fresh, "检测：</b><color=#00B500>全新件</color>", "brand new part verdict is green 全新件");
        Has(fresh, "疑点：<color=#00B500>未见异常", "brand new part prints no issue");
        HasNot(fresh, "成色：", "hardware prints no wear line");

        List<string> refurb = ArcAppraisalReadout.PlanLines(
            Hardware(false, new[] { "金手指", "挡板固定脚" }, "全新", "Brand new"), "「棱镜」MK-II 光栅协处理器", "zh-CN");
        Has(refurb, "检测：</b><color=#BE514C>翻新件</color>", "refurbished part verdict is red 翻新件");
        Has(refurb, "标签：印着「全新」，与实物不符", "a fresh-looking label on a refurbished part is called out");
        Has(refurb, "疑点：<color=#E4A7A0>金手指、挡板固定脚", "both flagged checks are listed");
    }

    // ------------------------------------------------------------------ 语言
    private static void LocaleLines()
    {
        Check(ArcAppraisalReadout.IsChinese("zh"), "zh is chinese");
        Check(ArcAppraisalReadout.IsChinese("zh-CN"), "zh-CN is chinese");
        Check(ArcAppraisalReadout.IsChinese("zh_Hans"), "zh_Hans is chinese");
        Check(!ArcAppraisalReadout.IsChinese("en"), "en is not chinese");
        Check(!ArcAppraisalReadout.IsChinese(null), "null locale is not chinese");

        List<string> en = ArcAppraisalReadout.PlanLines(Disc(false, "Second hand", "Second hand", true,
                                                            new[] { "holo ring", "print tone" }, "Genuine", "Genuine"),
                                                        "That Game VI", "en-US");
        Has(en, "Item: That Game VI", "english item line");
        Has(en, "Result: </b><color=#BE514C>Counterfeit</color>", "english verdict");
        Has(en, "Label: printed as \"Genuine\", but the item is not", "english label warning");
        Has(en, "Issues: <color=#E4A7A0>2 flagged checks", "english issues line reports a count, never a translated check name");
        HasNot(en, "全息", "english output never leaks a chinese check name");
        Has(en, "Read-only · Deep Space Arcade", "english footer");
    }

    // ------------------------------------------------------------------ 占格采样（ArcSpriteFix）
    /// <summary>
    /// 采样算法本身出过事故：原版按每格正中心 1 像素判实心，盘盒中心孔正好落在中心点上，
    /// 2×2 的盒装盘被算成只有左上角一格实心 → 柜台悬空穿模。现在改成区域采样，
    /// 这里用假贴图把「坐标换算 / 阈值 / 镂空 / 读不出来」四种情况钉住。
    /// </summary>
    private static void SpriteCells()
    {
        // 假贴图 32×32 = 2×2 格，每格 16px；inset 2px，所以每格实际采 12×12。
        Func<int, int, string> cellOf = (bx, by) =>
        {
            int col = (bx - 2) / 16;
            int rowFromTop = 1 - ((by - 2) / 16);          // 贴图 y 轴向上，row 0 是顶行
            return col + "," + rowFromTop;
        };
        Func<Func<int, int, bool>, Func<int, int, int, Color[]>> reader = solidOf => (bx, by, span) =>
        {
            Color[] block = new Color[span * span];
            bool solid = solidOf(bx, by);
            for (int i = 0; i < block.Length; i++) block[i] = new Color(1f, 1f, 1f, solid ? 1f : 0f);
            return block;
        };

        byte[] all = new byte[4];
        ArcSpriteShapePatch.SampleCells(0, 0, 16, 2, 2, all, reader((bx, by) => true));
        Check(all[0] == 1 && all[1] == 1 && all[2] == 1 && all[3] == 1, "a fully solid sprite fills every grid cell");

        byte[] topLeft = new byte[4];
        ArcSpriteShapePatch.SampleCells(0, 0, 16, 2, 2, topLeft, reader((bx, by) => cellOf(bx, by) == "0,0"));
        Check(topLeft[0] == 1 && topLeft[1] == 0 && topLeft[2] == 0 && topLeft[3] == 0,
              "row 0 is the TOP row of the image (y axis points up), not the bottom");

        byte[] bottomRight = new byte[4];
        ArcSpriteShapePatch.SampleCells(0, 0, 16, 2, 2, bottomRight, reader((bx, by) => cellOf(bx, by) == "1,1"));
        Check(bottomRight[0] == 0 && bottomRight[3] == 1, "the bottom-right cell lands on the last index");

        // 盒装光盘那种中间镂空的图案：区域采样必须仍然判实心
        byte[] ring = new byte[4];
        ArcSpriteShapePatch.SampleCells(0, 0, 16, 2, 2, ring, (bx, by, span) =>
        {
            Color[] block = new Color[span * span];
            int half = span / 2;
            for (int i = 0; i < span; i++)
                for (int j = 0; j < span; j++)
                {
                    bool hole = i >= half - 2 && i < half + 2 && j >= half - 2 && j < half + 2;
                    block[j * span + i] = new Color(1f, 1f, 1f, hole ? 0f : 1f);
                }
            return block;
        });
        Check(ring[0] == 1 && ring[1] == 1 && ring[2] == 1 && ring[3] == 1,
              "a hollow centre (the disc box hole) still counts as a solid cell");

        // 阈值边界：SampleMinPixels = 8（生产代码里的常量，改了这里会红，提醒同步）
        Color[] seven = new Color[144];
        for (int i = 0; i < seven.Length; i++) seven[i] = new Color(1f, 1f, 1f, i < 7 ? 1f : 0f);
        Check(ArcSpriteShapePatch.CountHits((bx, by, span) => seven, 0, 0, 12) == 7, "seven solid pixels is below the threshold");
        Color[] eight = new Color[144];
        for (int i = 0; i < eight.Length; i++) eight[i] = new Color(1f, 1f, 1f, i < 8 ? 1f : 0f);
        Check(ArcSpriteShapePatch.CountHits((bx, by, span) => eight, 0, 0, 12) == 8, "eight solid pixels reaches the threshold");
        Check(ArcSpriteShapePatch.CountHits(null, 0, 0, 12) >= 8, "no reader at all is treated as solid");
        Check(ArcSpriteShapePatch.CountHits((bx, by, span) => null, 0, 0, 12) >= 8, "an unreadable (null) block is treated as solid");
        Check(ArcSpriteShapePatch.CountHits((bx, by, span) => { throw new InvalidOperationException("unreadable"); }, 0, 0, 12) >= 8,
              "a throwing GetPixels is treated as solid, never as a hole");

        // inset 2px 与「row 0 是最上面那一带」的坐标换算
        int firstBx = -1, firstBy = -1;
        ArcSpriteShapePatch.SampleCells(0, 0, 16, 2, 2, new byte[4], (bx, by, span) =>
        {
            if (firstBx < 0) { firstBx = bx; firstBy = by; }
            return null;
        });
        Check(firstBx == 2 && firstBy == 18,
              "sampling starts 2px inside the cell, first band is the top one (bx=2, by=(h-1)*grid+inset=18)",
              "bx=" + firstBx + " by=" + firstBy);

        // 贴图偏移（rect 不在原点）也要跟着走
        int offsetBx = -1;
        ArcSpriteShapePatch.SampleCells(48, 32, 16, 1, 1, new byte[1], (bx, by, span) => { offsetBx = bx; return null; });
        Check(offsetBx == 50, "the sprite rect offset is honoured (xMin + col*grid + inset)", "bx=" + offsetBx);
    }
    // ------------------------------------------------------------------ TryDescribe 守卫（什么货该说话）
    /// <summary>宿主 GameItem 是 abstract，只有 Destroy/Validate 两个抽象成员，构造也全是托管赋值，
    /// 所以能在脱机进程里造一个最小实例，把"该说话 / 不该说话"钉死。</summary>
    private sealed class ProbeItem : GameItem
    {
        public ProbeItem(string id) : base(id) { }
        public override void Destroy() { }
        public override void Validate() { }
    }

    private static void AddFeature(ProbeItem item, string category, string realId, string fakeId,
                                   bool disabled, bool useCondition)
    {
        if (category == null) return;
        ItemFeature f = new ItemFeature();
        f.category = category;
        f.useCondition = useCondition;
        f.isDisabled = disabled;
        f.realCondition = new ItemCondition { identifier = realId };
        if (fakeId != null) f.fakeCondition = new ItemCondition { identifier = fakeId };
        item.itemFeatures.Add(f);
    }

    private static ProbeItem Disc(string id, string realId, string fakeId = null,
                                  bool withTag = true, bool disabled = false, bool useCondition = true)
    {
        ProbeItem item = new ProbeItem(id);
        if (withTag) item.EnableTag(ArcDiscs.TagDisc);
        AddFeature(item, ArcDiscs.CategoryLicense, realId, fakeId, disabled, useCondition);
        return item;
    }

    private static ProbeItem Hw(string id, string realId, string fakeId = null,
                                bool withPartTag = true, bool withFamilyTag = true,
                                bool disabled = false, bool useCondition = true)
    {
        ProbeItem item = new ProbeItem(id);
        if (withFamilyTag) item.EnableTag(ArcHardware.TagHardware);
        if (withPartTag)
        {
            ArcHardware.Part part = ArcHardware.PartOfId(id);
            if (part != null) item.EnableTag(part.Tag);
        }
        AddFeature(item, ArcHardware.CategoryCondition, realId, fakeId, disabled, useCondition);
        return item;
    }

    private static void DescribeGuards()
    {
        AppraisalReport r;

        Check(ArcAppraisalReadout.TryDescribe(Disc("gd_p_thatgame", ArcDiscs.CondCounterfeit), out r)
              && r.Kind == AppraisalReport.KindDisc && !r.Genuine,
              "a pirate disc is described and the verdict comes from realCondition");
        Check(ArcAppraisalReadout.TryDescribe(Disc("gd_g_thatgame", ArcDiscs.CondGenuine), out r) && r.Genuine,
              "a genuine disc is described as genuine");
        Check(ArcAppraisalReadout.TryDescribe(Disc("gd_p_thatgame", ArcDiscs.CondCounterfeit, ArcDiscs.CondGenuine), out r)
              && r.PrintedDiffers && !r.Genuine,
              "a forged label is recorded next to the real verdict");

        Check(!ArcAppraisalReadout.TryDescribe(Disc("gd_p_thatgame", ArcDiscs.CondCounterfeit, null, false), out r),
              "no disc tag means the readout says nothing");
        Check(!ArcAppraisalReadout.TryDescribe(Disc("gd_blank", ArcDiscs.CondCounterfeit), out r),
              "a blank disc id is not one of our titles");
        Check(!ArcAppraisalReadout.TryDescribe(Disc("gd_p_thatgame", null), out r),
              "a licence feature without a condition id is not trusted");
        Check(!ArcAppraisalReadout.TryDescribe(Disc("gd_p_thatgame", ArcDiscs.CondCounterfeit, null, true, true), out r),
              "a disabled feature is not trusted");
        Check(!ArcAppraisalReadout.TryDescribe(Disc("gd_p_thatgame", ArcDiscs.CondCounterfeit, null, true, false, false), out r),
              "a feature that does not use conditions is not trusted");
        Check(!ArcAppraisalReadout.TryDescribe(Disc("gd_p_thatgame", "someOtherStamp"), out r),
              "an unknown condition id is never guessed");
        Check(!ArcAppraisalReadout.TryDescribe(null, out r), "a null item is not described");

        Check(ArcAppraisalReadout.TryDescribe(Hw("hw_gpu_mk2", ArcHardware.CondNew), out r)
              && r.Kind == AppraisalReport.KindHardware && r.BrandNew,
              "a brand new part is described as brand new");
        Check(ArcAppraisalReadout.TryDescribe(Hw("hw_gpu_mk2_refurb", ArcHardware.CondRefurb), out r) && !r.BrandNew,
              "a refurbished part is described as refurbished");
        Check(ArcAppraisalReadout.TryDescribe(Hw("hw_gpu_mk2_refurb", ArcHardware.CondRefurb, ArcHardware.CondNew), out r)
              && r.PrintedDiffers && !r.BrandNew,
              "a fresh-looking label on a refurbished part is recorded");
        Check(!ArcAppraisalReadout.TryDescribe(Hw("hw_gpu_mk2", ArcHardware.CondNew, null, false), out r),
              "a part without its own category tag is not described");
        Check(!ArcAppraisalReadout.TryDescribe(Hw("hw_gpu_mk2", ArcHardware.CondNew, null, true, false), out r),
              "a part without the hardware family tag is not described");
        Check(!ArcAppraisalReadout.TryDescribe(Hw("hw_unknown_thing", ArcHardware.CondNew), out r),
              "an unregistered hw_ id is not ours");
        Check(!ArcAppraisalReadout.TryDescribe(Hw("hw_gpu_mk2", ArcDiscs.CondCounterfeit), out r),
              "a disc condition id under the hardware category is never guessed");
    }
    // ------------------------------------------------------------------ 整备与抛光（翻新整备）
    private static ProbeItem Raw(string id, params string[] tags)
    {
        ProbeItem item = new ProbeItem(id);
        if (tags != null) { for (int i = 0; i < tags.Length; i++) if (tags[i] != null) item.EnableTag(tags[i]); }
        return item;
    }

    private static ProbeItem DiscWear(string id, string wearCond)
    {
        ProbeItem item = new ProbeItem(id);
        item.EnableTag(ArcDiscs.TagDisc);
        AddFeature(item, ArcDiscs.CategoryWear, wearCond, null, false, true);
        return item;
    }

    /// <summary>
    /// 整备套件 / 修复膏的判定口径。铁律有两条，都靠这里守着：
    /// ① 分类只看恢复后的真实条件，不看 id 后缀、也不看公开文字；
    /// ② 抛光只修磨损层，绝不碰正盗版（仿冒盘抛得再亮也是仿冒）。
    /// </summary>
    private static void RefurbishGuards()
    {
        // A. 是不是硬件：只认 tag
        Check(ArcHardware.IsHardware(Hw("hw_gpu_mk2", ArcHardware.CondNew)), "a tagged part counts as hardware");
        Check(!ArcHardware.IsHardware(Raw("hw_gpu_mk2")), "an untagged item is not hardware");
        Check(!ArcHardware.IsHardware(null), "null is not hardware");

        // B. 是不是翻新件：只认真实条件，id 后缀不算数
        Check(ArcHardware.IsRefurbished(Hw("hw_gpu_mk2_refurb", ArcHardware.CondRefurb)),
              "a refurbished part is recognised by its real condition");
        Check(!ArcHardware.IsRefurbished(Hw("hw_gpu_mk2", ArcHardware.CondNew)),
              "a brand new part is not refurbished");
        Check(!ArcHardware.IsRefurbished(Hw("hw_gpu_mk2_refurb", ArcHardware.CondNew)),
              "the _refurb id suffix alone never makes a part refurbished");
        Check(!ArcHardware.IsRefurbished(Raw("hw_gpu_mk2", ArcHardware.TagHardware)),
              "a part with no condition feature is not refurbished");

        // C. 是不是光盘
        Check(ArcDiscs.IsDisc(Disc("gd_g_thatgame", ArcDiscs.CondGenuine)), "a tagged disc counts as a disc");
        Check(!ArcDiscs.IsDisc(Raw("gd_g_thatgame")), "an untagged disc id is not a disc");

        // D. 磨损档位：0 一手/完好，1 二手，2 损坏
        Check(ArcDiscs.WearLevelOf(DiscWear("gd_g_thatgame", ArcDiscs.CondSecondhand)) == 1, "second-hand reads as wear level 1");
        Check(ArcDiscs.WearLevelOf(DiscWear("gd_g_thatgame", ArcDiscs.CondDamaged)) == 2, "damaged reads as wear level 2");
        Check(ArcDiscs.WearLevelOf(DiscWear("gd_g_thatgame", ArcDiscs.CondMint)) == 0, "mint reads as wear level 0");
        Check(ArcDiscs.WearLevelOf(DiscWear("gd_g_thatgame", ArcDiscs.CondFirsthand)) == 0, "first-hand reads as wear level 0");
        Check(ArcDiscs.WearLevelOf(Disc("gd_g_thatgame", ArcDiscs.CondGenuine)) == 0, "a disc with no wear feature reads as wear level 0");

        // E. 修复膏的适用面：空白盘、没磨损、不拥有的都不吃耗材
        Check(!ArcRefurbish.CanPolishTarget(null), "polish never targets nothing");
        Check(!ArcRefurbish.CanPolishTarget(DiscWear(ArcDiscs.IdBlank, ArcDiscs.CondSecondhand)),
              "a blank disc is never polished");
        Check(!ArcRefurbish.CanPolishTarget(DiscWear("gd_g_thatgame", ArcDiscs.CondSecondhand)),
              "a worn disc outside the player's hands is not polished");

        // F. 整备套件的适用面
        Check(!ArcRefurbish.CanRefurbishTarget(null), "the refurb kit never targets nothing");
        Check(!ArcRefurbish.CanRefurbishTarget(Hw("hw_gpu_mk2_refurb", ArcHardware.CondRefurb)),
              "a refurbished part outside the player's hands is not refurbished by the kit");

        // G. 两个修复动作的真实效果
        ProbeItem worn = new ProbeItem("gd_p_thatgame");
        worn.EnableTag(ArcDiscs.TagDisc);
        AddFeature(worn, ArcDiscs.CategoryLicense, ArcDiscs.CondCounterfeit, ArcDiscs.CondGenuine, false, true);
        AddFeature(worn, ArcDiscs.CategoryWear, ArcDiscs.CondSecondhand, null, false, true);
        Check(ArcDiscs.RepairWearToMint(worn) && ArcDiscs.WearLevelOf(worn) == 0,
              "polish turns a worn disc into a mint one");
        ItemFeature licence = worn.FindItemFeatureByCategory(ArcDiscs.CategoryLicense);
        Check(licence != null && licence.realCondition != null
              && licence.realCondition.identifier == ArcDiscs.CondCounterfeit,
              "polish never touches the authenticity condition: a counterfeit stays counterfeit");

        ProbeItem part = Hw("hw_gpu_mk2_refurb", ArcHardware.CondRefurb);
        Check(ArcHardware.IsRefurbished(part), "the part starts out refurbished");
        ArcHardware.RepairToGood(part);
        Check(!ArcHardware.IsRefurbished(part), "the refurb kit flips the real condition to brand new");
    }
    // ------------------------------------------------------------------ 快照那一眼
    private static void SnapshotLines()
    {
        Check(ArcAppraisalReadout.SnapshotText(Disc(true), "zh-CN") == "真伪：正版", "snapshot text: genuine disc (zh)");
        Check(ArcAppraisalReadout.SnapshotText(Disc(false), "zh-CN") == "真伪：盗版", "snapshot text: pirate disc (zh)");
        Check(ArcAppraisalReadout.SnapshotText(Hardware(true), "zh-CN") == "成色：全新件", "snapshot text: brand new part (zh)");
        Check(ArcAppraisalReadout.SnapshotText(Hardware(false), "zh-CN") == "成色：翻新件", "snapshot text: refurbished part (zh)");
        Check(ArcAppraisalReadout.SnapshotText(Disc(true), "en") == "Authenticity: Genuine", "snapshot text: genuine disc (en)");
        Check(ArcAppraisalReadout.SnapshotText(Hardware(false), "en") == "Condition: Refurbished", "snapshot text: refurbished part (en)");
        Check(ArcAppraisalReadout.SnapshotText(null, "zh") == null, "snapshot text of nothing is null");
        List<string> none = ArcAppraisalReadout.PlanLines(null, "x", "zh");
        Check(none.Count == 0, "plan lines of nothing is empty", "lines=" + none.Count);
    }

    // ------------------------------------------------------------------ 放大镜质疑与自检判定（对齐原版单选 ToggleGroup）
    private static bool[] Mask(params bool[] bits) { return bits; }

    private static void ConfrontVerdict()
    {
        // 1) 单疑点物品：命中该疑点通过，空选/错选/混选均失败
        bool[] single = Mask(false, true, false, false, false);
        Check(ArcInspect.VerdictMask(single, 5, Mask(false, true, false, false, false), true),
              "single defect: confront succeeds when the defect is picked");
        Check(!ArcInspect.VerdictMask(single, 5, Mask(false, false, false, false, false), true),
              "single defect: confront fails when nothing is picked");
        Check(!ArcInspect.VerdictMask(single, 5, Mask(true, false, false, false, false), true),
              "single defect: confront fails when a clean slot is picked");
        Check(!ArcInspect.VerdictMask(single, 5, Mask(true, true, false, false, false), true),
              "single defect: confront fails when a clean slot is mixed with the defect");
        Check(ArcInspect.VerdictMask(single, 5, Mask(false, true, false, false, false), false),
              "single defect: self-check succeeds when the defect is picked");
        Check(!ArcInspect.VerdictMask(single, 5, Mask(false, false, false, false, false), false),
              "single defect: self-check fails when nothing is picked on a defective item");

        // 2) 多疑点物品（2~3 处）：原版 UI 单选任意一处真实破绽即可质疑/自检成功，但混选假疑点或全不选必败
        bool[] multi = Mask(true, false, true, true, false);
        Check(ArcInspect.VerdictMask(multi, 5, Mask(true, false, false, false, false), true),
              "multi defect: confront succeeds by picking 1st real defect (radio single-select)");
        Check(ArcInspect.VerdictMask(multi, 5, Mask(false, false, true, false, false), true),
              "multi defect: confront succeeds by picking 2nd real defect (radio single-select)");
        Check(ArcInspect.VerdictMask(multi, 5, Mask(false, false, false, true, false), true),
              "multi defect: confront succeeds by picking 3rd real defect (radio single-select)");
        Check(ArcInspect.VerdictMask(multi, 5, Mask(true, false, true, false, false), true),
              "multi defect: confront succeeds when a subset of real defects is picked");
        Check(ArcInspect.VerdictMask(multi, 5, Mask(true, false, true, true, false), true),
              "multi defect: confront succeeds when all real defects are picked");
        Check(!ArcInspect.VerdictMask(multi, 5, Mask(false, true, false, false, false), true),
              "multi defect: confront fails when a non-defect slot is picked");
        Check(!ArcInspect.VerdictMask(multi, 5, Mask(true, true, false, false, false), true),
              "multi defect: confront fails when a real defect and a clean slot are both picked");
        Check(!ArcInspect.VerdictMask(multi, 5, Mask(false, false, false, false, false), true),
              "multi defect: confront fails when nothing is picked");
        Check(ArcInspect.VerdictMask(multi, 5, Mask(false, false, true, false, false), false),
              "multi defect: self-check succeeds by picking any single real defect");
        Check(!ArcInspect.VerdictMask(multi, 5, Mask(false, false, false, false, false), false),
              "multi defect: self-check fails when nothing is picked");
        Check(!ArcInspect.VerdictMask(multi, 5, Mask(false, false, false, false, true), false),
              "multi defect: self-check fails when a clean slot is picked");

        // 3) 无疑点物品（全新件/正版盘）：卖家对质恒失败；自检仅全不选时通过
        bool[] clean = Mask(false, false, false, false, false);
        Check(!ArcInspect.VerdictMask(clean, 5, Mask(false, false, false, false, false), true),
              "clean item: confront fails when nothing is picked");
        Check(!ArcInspect.VerdictMask(clean, 5, Mask(true, false, false, false, false), true),
              "clean item: confront fails when any slot is picked");
        Check(ArcInspect.VerdictMask(clean, 5, Mask(false, false, false, false, false), false),
              "clean item: self-check succeeds when nothing is picked");
        Check(!ArcInspect.VerdictMask(clean, 5, Mask(true, false, false, false, false), false),
              "clean item: self-check fails when any slot is falsely picked");

        // 4) 越界与非法参数防守
        Check(!ArcInspect.VerdictMask(Mask(true, false, false, false, true), 4, Mask(false, false, false, false, true), true),
              "out-of-range slot: picking slot beyond valid count fails");
        Check(!ArcInspect.VerdictMask(single, 5, Mask(false, true, false, false, false, true), true),
              "oversized picked array: trailing true beyond truth length fails");
        Check(!ArcInspect.VerdictMask(single, 0, Mask(false, true, false, false, false), true),
              "zero slots always fails");
        Check(!ArcInspect.VerdictMask(null, 5, single, true) && !ArcInspect.VerdictMask(single, 5, null, true),
              "null truth or picked always fails");

        // 5) 真实 ProbeItem 夹具（翻新显卡带 2 处缺陷）：单选其中任意 1 处对质与自检均通过
        ProbeItem refurbGpu = Hw("hw_gpu_mk2_refurb", ArcHardware.CondRefurb, ArcHardware.CondNew);
        refurbGpu.ModifyTag(ArcInspect.CheckTags[0], (TagState s) => s.Enable().SetInt(ArcInspect.TagDefect));
        refurbGpu.ModifyTag(ArcInspect.CheckTags[3], (TagState s) => s.Enable().SetInt(ArcInspect.TagDefect));
        Check(ArcInspect.MatchVerdict(refurbGpu, Mask(true, false, false, false, false)),
              "probe refurbished gpu (2 defects): single-select 1st defect confronts successfully");
        Check(ArcInspect.MatchVerdict(refurbGpu, Mask(false, false, false, true, false)),
              "probe refurbished gpu (2 defects): single-select 2nd defect confronts successfully");
        Check(!ArcInspect.MatchVerdict(refurbGpu, Mask(false, true, false, false, false)),
              "probe refurbished gpu (2 defects): single-select clean slot fails confront");
        Check(ArcInspect.SelfCheckVerdict(refurbGpu, Mask(false, false, false, true, false)),
              "probe refurbished gpu (2 defects): single-select real defect passes self-check");
        Check(!ArcInspect.SelfCheckVerdict(refurbGpu, Mask(false, false, false, false, false)),
              "probe refurbished gpu (2 defects): empty pick fails self-check");
    }
}
