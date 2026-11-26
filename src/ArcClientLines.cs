using System;
using System.Collections.Generic;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 电玩店来客的台词 —— 开场 / 成交 / 拒绝 / 离开 四情境。
    ///
    /// 写法照官方 NPC 页面的口径（参考 wiki「下层区武器商人」对话段）：
    ///   · 一句话，说清要什么货 + 一个问句，约 12 至 22 字；
    ///   · 用「你」，不用「您」；不带情绪描写，不解释自己为什么来；
    ///   · 买家只问「有没有」，卖家只问「收不收」，都**不点具体游戏名**；
    ///   · 不写古风腔、不写企业公文腔、不写「作为一个……」这类八股。
    ///
    /// 每位来客每情境给两句，按 <see cref="RNG"/> 挑一句，重复上门不会一模一样。
    /// 身份差异体现在**要什么货**和**怎么认货**上，不是靠说话长短。
    /// </summary>
    internal static class ArcClientLines
    {
        internal sealed class Lines
        {
            internal string[] Open;
            internal string[] Deal;
            internal string[] Refuse;
            internal string[] Leave;
        }

        private static readonly Dictionary<string, Lines> Table = Build();

        private static Lines L(string[] open, string[] deal, string[] refuse, string[] leave)
        {
            return new Lines { Open = open, Deal = deal, Refuse = refuse, Leave = leave };
        }

        private static Dictionary<string, Lines> Build()
        {
            Dictionary<string, Lines> t = new Dictionary<string, Lines>(StringComparer.Ordinal);

            // ---------------------------------------------------------- 买家
            // 夜班技工：下班消遣，只求能玩，眼力一般
            t[ArcClients.IdGamer] = L(
                new[]
                {
                    "有没有新的游戏光盘？二手的也行。",
                    "有能玩的盘吗？刚下夜班，随便挑一张。"
                },
                new[] { "行，就这张。", "这个价可以，我拿走。" },
                new[] { "这价太高了，我按二手价算。", "盘面都花了，不能这个价。" },
                new[] { "那我下次再来。", "算了，钱不够。" });

            // 仓库理货员：只图便宜，最好糊弄
            t[ArcClients.IdStocker] = L(
                new[]
                {
                    "有便宜的游戏光盘吗？贵的不看。",
                    "清仓的盘还剩吗？我就要便宜的。"
                },
                new[] { "便宜就行，这个我要了。", "行，就这么定。" },
                new[] { "太贵了，我等降价的。", "这价我宁可回去睡觉。" },
                new[] { "算了，不买了。", "那我再等等。" });

            // 过境游客：什么新拿什么，货色好坏分不出
            t[ArcClients.IdTourist] = L(
                new[]
                {
                    "有没有新的游戏光盘？我后天就走了。",
                    "给我拿一张最热的新盘，随便哪款。"
                },
                new[] { "就这个，包起来吧。", "行，看着挺新。" },
                new[] { "这个在别处好像更便宜。", "价有点高，我考虑一下。" },
                new[] { "那我上别家看看。", "算了，赶时间。" });

            // 怀旧收藏家：要盒装初版，认得出贴假标的货
            t[ArcClients.IdCollector] = L(
                new[]
                {
                    "有盒装初版的旧盘吗？封条我要看。",
                    "有原封没拆过的老盘吗？盘序得对得上。"
                },
                new[] { "封条和盘序都对，这张我收。", "品相完整，成交。" },
                new[] { "这张标对不上盒，我不收。", "封条是后贴的，你换一张。" },
                new[] { "没有我要的，我走了。", "这批不合我路子。" });

            // 电竞少年：要能跑的硬件，装机门道熟
            t[ArcClients.IdEsportsKid] = L(
                new[]
                {
                    "有能跑的显卡吗？内存也要一对。",
                    "有高频内存吗？我这台快撑不住了。"
                },
                new[] { "这个跑得动，成交。", "行，我拿它换掉旧的。" },
                new[] { "这卡修过吧？风扇都不对。", "金手指都磨平了，不值这个价。" },
                new[] { "算了，我攒攒再买。", "那我去别处收散件。" });

            // 终端装配技师：帮人装机，看焊盘螺丝口
            t[ArcClients.IdHardwareNerd] = L(
                new[]
                {
                    "有状态好一点的显卡和内存吗？",
                    "有没拆修过的配件吗？我在帮人装机。"
                },
                new[] { "焊点干净，这个我要。", "成色对得起价，成交。" },
                new[] { "螺丝口有花，是拆过的。", "这件的价得按翻新件算。" },
                new[] { "这些我都装不进去。", "那我再找找。" });

            // 上层区游戏收藏者（展柜专用）：只认能登记的正版盒装，开场白是已定稿的一句
            t[ArcClients.IdUpperGameCollector] = L(
                new[]
                {
                    "我在补一批可以正常登记的盒装游戏。先让我看看发行标和封装，盘序能核对得上，再谈报价。"
                },
                new[] { "标和封装都对得上，这批我全要。", "登记得进去，我按这个价收。" },
                new[] { "这份登记不上，我不能收。", "来源说不清，我这边过不了审。" },
                new[] { "那我另找渠道。", "没有合规矩的货，我先走了。" });

            // ---------------------------------------------------------- 卖家
            // 二手盘卖家：抱着旧盘变现，货色自己也不细看
            t[ArcClients.IdDiscSeller] = L(
                new[]
                {
                    "老板，收二手盘吗？都在台面上了。",
                    "这几张盘你们收吧？品相自己看。"
                },
                new[] { "行，这个价我卖。", "成交，钱给我就行。" },
                new[] { "这个价太低了，我另找一家。", "压得太狠了，我不卖。" },
                new[] { "那我收摊了。", "算了，留着吧。" });

            // 拆机硬件卖家：整箱拆机件，成色有好有坏
            t[ArcClients.IdHwSeller] = L(
                new[]
                {
                    "这几件拆机配件你们收吧？",
                    "有一批拆下来的零件，收不收？"
                },
                new[] { "行，一起算这个价。", "可以，都归你了。" },
                new[] { "这个价太便宜了，不卖。", "翻新的我也没瞒你，价得往上走。" },
                new[] { "那我拖回去。", "算了，下次再说。" });

            // 区域正版代理：带发行标的盒装，规矩最正
            t[ArcClients.IdDistributor] = L(
                new[]
                {
                    "这批带发行标的盒装盘，你收吗？",
                    "有一批正规渠道的盘，你要不要？"
                },
                new[] { "价格合适，这批都是你的。", "成交，发票我留着。" },
                new[] { "这个价我做不了，进价都不够。", "压到这份上，我不如退回仓里。" },
                new[] { "那我联系下一家。", "既然谈不拢，告辞。" });

            // 黑市盘贩：货杂量大，不挑不问
            t[ArcClients.IdBlackmarket] = L(
                new[]
                {
                    "盘我有的是，你出个价。",
                    "整箱一起走，你收多少？"
                },
                new[] { "爽快，成交。", "这个价能走，搬走。" },
                new[] { "你给的价太低，别处有人要。", "这价我不如拆了卖片。" },
                new[] { "不谈了，我还赶下一家。", "走了，货我带走。" });

            return t;
        }

        /// <summary>开场白（他为什么站在柜台前）。</summary>
        internal static string Open(string identifier) { return Pick(identifier, 0); }

        /// <summary>成交那句。</summary>
        internal static string Deal(string identifier) { return Pick(identifier, 1); }

        /// <summary>嫌价或者发现货不对。</summary>
        internal static string Refuse(string identifier) { return Pick(identifier, 2); }

        /// <summary>收场那句。</summary>
        internal static string Leave(string identifier) { return Pick(identifier, 3); }

        private static string Pick(string identifier, int slot)
        {
            if (string.IsNullOrEmpty(identifier)) return null;
            try
            {
                Lines lines;
                if (!Table.TryGetValue(identifier, out lines) || lines == null) return null;
                string[] pool = slot == 0 ? lines.Open
                               : slot == 1 ? lines.Deal
                               : slot == 2 ? lines.Refuse
                               : lines.Leave;
                if (pool == null || pool.Length == 0) return null;
                if (pool.Length == 1) return pool[0];
                return pool[RNG.GetRandomInt(0, pool.Length - 1)];
            }
            catch { return null; }
        }

        /// <summary>这个来客有没有配台词（`Register` 自检用，缺了宁可日志报出来）。</summary>
        internal static bool Has(string identifier)
        {
            return !string.IsNullOrEmpty(identifier)
                   && Table.ContainsKey(identifier);
        }

        /// <summary>已配台词的全部来客 id（自检用）。</summary>
        internal static IEnumerable<string> Ids()
        {
            return Table.Keys;
        }

        /// <summary>
        /// 全部台词句子（四情境都算）。<see cref="DeepSpaceArcade.ArcClientLines"/> 的正文在运行时字典里，
        /// 不是 const，所以回归测试拿不到反射常量 —— 由这里统一交出去，
        /// 让测试能像查银狼台词那样逐句查禁用词和空句。
        /// </summary>
        internal static IEnumerable<string> AllSentences()
        {
            List<string> all = new List<string>();
            foreach (KeyValuePair<string, Lines> kv in Table)
            {
                Lines lines = kv.Value;
                if (lines == null) continue;
                Collect(all, lines.Open);
                Collect(all, lines.Deal);
                Collect(all, lines.Refuse);
                Collect(all, lines.Leave);
            }
            return all;
        }

        private static void Collect(List<string> into, string[] pool)
        {
            if (pool == null) return;
            for (int i = 0; i < pool.Length; i++) if (!string.IsNullOrEmpty(pool[i])) into.Add(pool[i]);
        }
    }
}
