using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using DeepSpaceArcade;

/// <summary>
/// 银狼台词与素材守卫。
///
/// 这块以前一条离线测试都没有，全靠真机看一眼。台词是用户逐字定稿的，
/// 最怕的是「改代码时顺手动了一个字」和「加了个占位符但 Format 没跟着传参」——
/// 这两种都不会编译报错，只会在游戏里显示成 `{1}` 或者变成另一种语气。
///
/// 这个套件只编 ArcSilverWolfLines.cs 一个源文件，不引用宿主、不需要 Unity，
/// 跑一次不到一秒。
/// </summary>
internal static class Entry
{
    private static int checks;
    private static int failures;

    // 用户定稿过的四张立绘，字节级金标准（换图必须显式改这里，不能悄悄换）
    private static readonly Dictionary<string, string> PortraitSha = new Dictionary<string, string>
    {
        { "sw_portrait.png", "721117afb85d727297a7c3f5d21672c18b40bce82c53b31c88683c43578e8a89" },
        { "sw_happy.png",    "cdc91900f1958fdebbafa27622248326acc0600c005a86f6492771101668610d" },
        { "sw_sad.png",      "6a3eb0b237f53a4ff18c33161d722fffa9f58bf78accba86cdbea5ab255ba690" },
        { "sw_afraid.png",   "23203c53530f839b3e4338ce5e469e5d858a0aab17788232cf4ba3a0c393213b" }
    };

    // 文案铁律：中式古风当铺词 + 游戏面板数值词，一个都不许出现
    private static readonly string[] ForbiddenWords =
    {
        "上秤", "压柜", "押趟远门", "顺脚瞧瞧", "风头", "收执", "掌眼", "告辞", "收摊",
        "稀有度", "品质模组", "品质", "强度", "Buff", "buff", "LV", "Lv"
    };

    private static readonly Regex PercentBonus = new Regex(@"\+\s*\d+\s*%", RegexOptions.Compiled);
    private static readonly Regex ExtraPlaceholder = new Regex(@"\{[1-9]\d*\}", RegexOptions.Compiled);
    private static readonly Regex AnyBrace = new Regex(@"\{[^}]*\}", RegexOptions.Compiled);

    public static int Main(string[] args)
    {
        string projectRoot = args != null && args.Length > 0 ? args[0] : null;

        CheckIdentity();
        Dictionary<string, string> scalars = CollectLines();
        Dictionary<string, string> arrays = CollectArrays();
        Dictionary<string, string> all = Merge(scalars, arrays);
        CheckCount(scalars);
        CheckLines(all);
        CheckPlaceholders(all);
        CheckForbiddenWords(all);
        CheckPortraits(projectRoot);
        CheckPickLine();
        CheckClientLines(projectRoot);
        CheckArcTexts(projectRoot);
        CheckPortraitDeclaration(projectRoot);

        Console.WriteLine();
        Console.WriteLine("Texts: " + checks + " assertions, " + failures + " failed.");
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

    private static Dictionary<string, string> CollectLines()
    {
        Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.Ordinal);
        FieldInfo[] fields = typeof(ArcSilverWolfLines).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        foreach (FieldInfo f in fields)
        {
            if (!f.IsLiteral || f.FieldType != typeof(string)) continue;
            map[f.Name] = (string)f.GetRawConstantValue();
        }
        return map;
    }

    private static Dictionary<string, string> Merge(Dictionary<string, string> a, Dictionary<string, string> b)
    {
        Dictionary<string, string> map = new Dictionary<string, string>(a, StringComparer.Ordinal);
        foreach (KeyValuePair<string, string> kv in b) map[kv.Key] = kv.Value;
        return map;
    }

    /// <summary>台词池（static readonly string[]）也要一起查，占位符和铁律都在这类数组里。</summary>
    private static Dictionary<string, string> CollectArrays()
    {
        Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.Ordinal);
        FieldInfo[] fields = typeof(ArcSilverWolfLines).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
        foreach (FieldInfo f in fields)
        {
            if (f.FieldType != typeof(string[])) continue;
            string[] arr = f.GetValue(null) as string[];
            if (arr == null) continue;
            for (int i = 0; i < arr.Length; i++) map[f.Name + "[" + i + "]"] = arr[i];
        }
        return map;
    }

    /// <summary>
    /// 十一位来客的四情境台词。正文在运行时字典里（不是 const），而且拉着一整串依赖，
    /// 没法像银狼那样直接编进来反射取值 —— 所以这里读源码文本，抓字符串字面量按同一套铁律查。
    /// </summary>
    private static void CheckClientLines(string projectRoot)
    {
        if (string.IsNullOrEmpty(projectRoot)) return;
        string path = Path.Combine(Path.Combine(projectRoot, "src"), "ArcClientLines.cs");
        if (!File.Exists(path)) { Check(false, "ArcClientLines.cs is present", path); return; }
        string src = File.ReadAllText(path);

        List<string> sentences = new List<string>();
        foreach (Match m in Regex.Matches(src, "\"([^\"\\\\]|\\\\.)*\""))
        {
            string s = m.Value.Substring(1, m.Value.Length - 2);
            if (ContainsChinese(s)) sentences.Add(s);
        }
        Check(sentences.Count >= 44, "client lines hold at least 44 Chinese sentences (11 clients x 4 situations)", "got " + sentences.Count);

        int bad = 0, tooLong = 0;
        for (int i = 0; i < sentences.Count; i++)
        {
            string s = sentences[i];
            for (int w = 0; w < ForbiddenWords.Length; w++)
            {
                if (s.Contains(ForbiddenWords[w])) { bad++; Console.WriteLine("  client bad word: " + ForbiddenWords[w] + " in " + s); break; }
            }
            if (s.Length > 60) tooLong++;
        }
        Check(bad == 0, "no client sentence uses a forbidden word", "bad " + bad);
        Check(tooLong == 0, "no client sentence runs past 60 chars (official one-liner register)", "long " + tooLong);
    }

    private static void CheckArcTexts(string projectRoot)
    {
        if (string.IsNullOrEmpty(projectRoot)) return;
        string path = Path.Combine(Path.Combine(projectRoot, "src"), "ArcTexts.cs");
        if (!File.Exists(path)) { Check(false, "ArcTexts.cs is present", path); return; }
        string src = File.ReadAllText(path);
        int bad = 0;
        foreach (Match m in Regex.Matches(src, "\"([^\"\\\\]|\\\\.)*\""))
        {
            string s = m.Value.Substring(1, m.Value.Length - 2);
            if (!ContainsChinese(s)) continue;
            for (int w = 0; w < ForbiddenWords.Length; w++)
            {
                if (s.Contains(ForbiddenWords[w])) { bad++; Console.WriteLine("  ArcTexts bad word: " + ForbiddenWords[w] + " in " + s); break; }
            }
        }
        Check(bad == 0, "ArcTexts.cs contains no forbidden words", "bad " + bad);
    }

    private static void CheckPortraitDeclaration(string projectRoot)
    {
        if (string.IsNullOrEmpty(projectRoot)) return;
        string declPath = Path.Combine(Path.Combine(projectRoot, "src"), "ArcPortraitDeclaration.cs");
        if (!File.Exists(declPath)) { Check(false, "ArcPortraitDeclaration.cs is present"); return; }
        string decl = File.ReadAllText(declPath);
        string[] allKeys =
        {
            ArcSilverWolfLines.SpriteNeutral, ArcSilverWolfLines.SpriteHappy,
            ArcSilverWolfLines.SpriteSad, ArcSilverWolfLines.SpriteAfraid,
            "dnpc_buyer_01", "dnpc_buyer_02", "dnpc_buyer_03", "dnpc_buyer_04",
            "dnpc_seller_01", "dnpc_seller_02", "dnpc_seller_03", "dnpc_seller_04",
        };
        int missingDecl = 0;
        for (int i = 0; i < allKeys.Length; i++)
            if (!decl.Contains("spriteName = \"" + allKeys[i] + "\"")) missingDecl++;
        Check(missingDecl == 0, "all 12 portraits are literally declared in ArcPortraitDeclaration.cs", "missing " + missingDecl);
    }

    private static bool ContainsChinese(string s)    {
        if (string.IsNullOrEmpty(s)) return false;
        for (int i = 0; i < s.Length; i++) if (s[i] >= 0x4E00 && s[i] <= 0x9FFF) return true;
        return false;
    }
    // ------------------------------------------------------------------ 台词本体
    private static void CheckCount(Dictionary<string, string> lines)
    {
        Check(lines.Count >= 40, "the dialogue table holds at least 40 string constants", "got " + lines.Count);
    }

    private static void CheckLines(Dictionary<string, string> lines)
    {
        int blank = 0, replacement = 0, multiline = 0, padded = 0;
        foreach (KeyValuePair<string, string> kv in lines)
        {
            string v = kv.Value;
            if (v == null || v.Trim().Length == 0) { blank++; Console.WriteLine("  blank: " + kv.Key); }
            else
            {
                if (v.IndexOf('\uFFFD') >= 0) { replacement++; Console.WriteLine("  bad char: " + kv.Key); }
                if (v.IndexOf('\n') >= 0 || v.IndexOf('\r') >= 0) { multiline++; Console.WriteLine("  multiline: " + kv.Key); }
                if (!v.Equals(v.Trim(), StringComparison.Ordinal)) { padded++; Console.WriteLine("  padded: " + kv.Key); }
            }
        }
        Check(blank == 0, "no dialogue line is blank");
        Check(replacement == 0, "no dialogue line contains a replacement character (encoding damage)");
        Check(multiline == 0, "no dialogue line contains a raw newline");
        Check(padded == 0, "no dialogue line carries leading/trailing spaces");
    }

    // ------------------------------------------------------------------ 占位符
    private static void CheckPlaceholders(Dictionary<string, string> lines)
    {
        List<string> withPlaceholder = new List<string>();
        int extra = 0, stray = 0;
        foreach (KeyValuePair<string, string> kv in lines)
        {
            string v = kv.Value ?? "";
            if (!ContainsChinese(v)) continue;       // 只查台词；id / localization key 不算
            if (v.IndexOf("{0}", StringComparison.Ordinal) >= 0) withPlaceholder.Add(kv.Key);
            if (ExtraPlaceholder.IsMatch(v)) { extra++; Console.WriteLine("  extra placeholder: " + kv.Key); }
            // 除了 {0}，任何花括号都必须在 Format 里有对应的参数，否则游戏里会原样显示或抛异常
            foreach (Match m in AnyBrace.Matches(v))
            {
                if (m.Value != "{0}") { stray++; Console.WriteLine("  stray brace: " + kv.Key + " -> " + m.Value); }
            }
        }
        // 定稿时只有两句带 {0}（本周新作那两句）
        Check(withPlaceholder.Count == 2, "exactly two lines carry the {0} title placeholder", string.Join(",", withPlaceholder.ToArray()));
        Check(extra == 0, "no line uses a higher-index placeholder ({1} and up)");
        Check(stray == 0, "nothing but {0} survives as a literal brace");
    }

    // ------------------------------------------------------------------ 文案铁律
    private static void CheckForbiddenWords(Dictionary<string, string> lines)
    {
        List<string> hits = new List<string>();
        foreach (KeyValuePair<string, string> kv in lines)
        {
            string v = kv.Value ?? "";
            if (!ContainsChinese(v)) continue;       // 只查台词；id / localization key 不算
            foreach (string w in ForbiddenWords)
                if (v.IndexOf(w, StringComparison.Ordinal) >= 0) hits.Add(kv.Key + ":" + w);
            if (PercentBonus.IsMatch(v)) hits.Add(kv.Key + ":+N%");
        }
        Check(hits.Count == 0, "no old-pawnshop slang and no game-panel numbers in any line", string.Join(" ", hits.ToArray()));
    }

    // ------------------------------------------------------------------ 身份与接线
    private static void CheckIdentity()
    {
        Check(ArcSilverWolfLines.PhoneNumber == 7699L, "phone number is still 7699");
        Check(ArcSilverWolfLines.DisplayName == "银狼", "display name is 银狼");
        Check(ArcSilverWolfLines.SpeakerName == ArcSilverWolfLines.DisplayName, "speaker name matches the display name");
        Check(ArcSilverWolfLines.ClientIdIntro.StartsWith("arc_silverwolf_", StringComparison.Ordinal)
              && ArcSilverWolfLines.ClientIdSupply.StartsWith("arc_silverwolf_", StringComparison.Ordinal)
              && ArcSilverWolfLines.ClientIdDelivery.StartsWith("arc_silverwolf_", StringComparison.Ordinal),
              "all three client ids stay under the arc_silverwolf_ prefix");
        Check(ArcSilverWolfLines.ClientIdIntro != ArcSilverWolfLines.ClientIdSupply
              && ArcSilverWolfLines.ClientIdSupply != ArcSilverWolfLines.ClientIdDelivery,
              "the three client ids are distinct");
        Check(ArcSilverWolfLines.PhoneCooldownDays == 2, "phone cooldown is still 2 days");

        string[] sprites = { ArcSilverWolfLines.SpriteNeutral, ArcSilverWolfLines.SpriteHappy,
                             ArcSilverWolfLines.SpriteSad, ArcSilverWolfLines.SpriteAfraid };
        HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
        int dup = 0, notSw = 0;
        foreach (string s in sprites)
        {
            if (!seen.Add(s)) dup++;
            if (s == null || !s.StartsWith("sw_", StringComparison.Ordinal)) notSw++;
        }
        Check(dup == 0, "the four expression sprites use four distinct keys");
        Check(notSw == 0, "every expression sprite key starts with sw_");
    }

    // ------------------------------------------------------------------ 抽签辅助
    private static void CheckPickLine()
    {
        Check(ArcSilverWolfLines.PickLine(null) == null, "PickLine(null) says nothing");
        Check(ArcSilverWolfLines.PickLine(new string[0]) == null, "PickLine on an empty array says nothing");
        string[] one = { "就只有这一句。" };
        Check(ArcSilverWolfLines.PickLine(one) == one[0], "PickLine on one line returns that line");
        string[] withBlank = { "" };
        Check(ArcSilverWolfLines.PickLine(withBlank) == null, "PickLine never returns a blank line");
        string[] many = { "甲", "乙", "丙", "丁" };
        int hit = 0;
        for (int i = 0; i < 40; i++) { if (Array.IndexOf(many, ArcSilverWolfLines.PickLine(many)) >= 0) hit++; }
        Check(hit == 40, "PickLine always returns one of the given lines", "hits=" + hit);
    }
    // ------------------------------------------------------------------ 立绘字节
    private static void CheckPortraits(string projectRoot)
    {
        if (string.IsNullOrEmpty(projectRoot))
        {
            Console.WriteLine("SKIP portrait bytes (no project root given)");
            return;
        }
        string textures = Path.Combine(projectRoot, "Textures");
        int missing = 0, mismatch = 0;
        foreach (KeyValuePair<string, string> kv in PortraitSha)
        {
            string path = Path.Combine(textures, kv.Key);
            if (!File.Exists(path)) { missing++; Console.WriteLine("  missing: " + kv.Key); continue; }
            string sha = Sha256(path);
            if (!string.Equals(sha, kv.Value, StringComparison.OrdinalIgnoreCase))
            {
                mismatch++;
                Console.WriteLine("  changed: " + kv.Key + " -> " + sha);
            }
        }
        Check(missing == 0, "all four approved portraits are present in Textures");
        Check(mismatch == 0, "all four portraits are byte-identical to the approved versions");

        string[] extraTextures =
        {
            "dnpc_buyer_01.png", "dnpc_buyer_02.png", "dnpc_buyer_03.png", "dnpc_buyer_04.png",
            "dnpc_seller_01.png", "dnpc_seller_02.png", "dnpc_seller_03.png", "dnpc_seller_04.png",
            "arc_news_weekly.png", "arc_news_pga.png", "arc_news_glut.png", "arc_news_leak.png", "arc_news_release.png",
            "Items/arc_sign_game.png", "Items/arc_sign_hardware.png",
        };
        int extraMissing = 0;
        for (int i = 0; i < extraTextures.Length; i++)
        {
            string p = Path.Combine(textures, extraTextures[i]);
            if (!File.Exists(p) || new FileInfo(p).Length < 200) { extraMissing++; Console.WriteLine("  missing extra tex: " + extraTextures[i]); }
        }
        Check(extraMissing == 0, "all 8 npc portraits, 5 newspaper illustrations, and 2 neon signs exist in Textures", "missing " + extraMissing);

        // 银狼口型/眨眼动画图集与坐标不变量校验
        string animPng = Path.Combine(textures, "anim_sw.png");
        int aw, ah;
        bool animOk = TryReadPngSize(animPng, out aw, out ah);
        Check(animOk, "anim_sw.png exists and is a valid PNG");
        var animSpecs = ArcPortraitAnimAtlas.Specs;
        Check(animSpecs.Length == 4, "all four Silver Wolf expressions have portrait anim specs", "count=" + animSpecs.Length);
        if (animOk)
        {
            int badRect = 0;
            for (int i = 0; i < animSpecs.Length; i++)
            {
                var spec = animSpecs[i];
                int bw, bh;
                if (!TryReadPngSize(Path.Combine(textures, spec.SpriteKey + ".png"), out bw, out bh) || bw != spec.BaseW || bh != spec.BaseH)
                {
                    badRect++;
                    continue;
                }
                if (spec.Blink.Valid)
                {
                    var r = spec.Blink;
                    if (r.X < 0 || r.Y < 0 || r.X + r.W > aw || r.Y + r.H > ah
                        || spec.EyeDstX < 0 || spec.EyeDstY < 0 || spec.EyeDstX + r.W > bw || spec.EyeDstY + r.H > bh)
                        badRect++;
                }
                PatchRect[] mouths = { spec.M0, spec.M1, spec.M2, spec.M3 };
                int validMouths = 0;
                for (int m = 0; m < mouths.Length; m++)
                {
                    var mr = mouths[m];
                    if (!mr.Valid) continue;
                    validMouths++;
                    if (mr.X < 0 || mr.Y < 0 || mr.X + mr.W > aw || mr.Y + mr.H > ah
                        || spec.MouthDstX < 0 || spec.MouthDstY < 0 || spec.MouthDstX + mr.W > bw || spec.MouthDstY + mr.H > bh)
                        badRect++;
                }
                if (validMouths < 3) badRect++;
            }
            Check(badRect == 0, "all Silver Wolf anim PatchRects fit inside anim_sw.png and base portraits", "bad=" + badRect);
        }
    }

    private static bool TryReadPngSize(string path, out int w, out int h)
    {
        w = 0; h = 0;
        if (!File.Exists(path)) return false;
        byte[] head = new byte[24];
        using (FileStream fs = File.OpenRead(path))
        {
            if (fs.Read(head, 0, 24) < 24) return false;
        }
        if (head[0] != 0x89 || head[1] != 0x50 || head[2] != 0x4E || head[3] != 0x47) return false;
        w = (head[16] << 24) | (head[17] << 16) | (head[18] << 8) | head[19];
        h = (head[20] << 24) | (head[21] << 16) | (head[22] << 8) | head[23];
        return w > 0 && h > 0;
    }

    private static string Sha256(string path)
    {
        using (SHA256 sha = SHA256.Create())
        using (FileStream fs = File.OpenRead(path))
        {
            byte[] hash = sha.ComputeHash(fs);
            StringBuilder sb = new StringBuilder(hash.Length * 2);
            for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2"));
            return sb.ToString();
        }
    }
}
namespace DeepSpaceArcade
{
    /// <summary>
    /// 宿主 RNG 的最小替身：只为把 ArcSilverWolfLines.cs 单独编起来。
    /// 固定种子 → 抽签结果稳定，测试不会因为随机而红。
    /// </summary>
    internal static class RNG
    {
        private static readonly Random rnd = new Random(20261126);

        internal static int GetRandomInt(int minInclusive, int maxInclusive)
        {
            if (maxInclusive < minInclusive) return minInclusive;
            return rnd.Next(minInclusive, maxInclusive + 1);
        }
    }
}