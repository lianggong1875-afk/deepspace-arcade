namespace DeepSpaceArcade
{
    /// <summary>
    /// 《深空电玩》第二批原创文案（发行／周行情／PGA／随机低迷／付费情报）。
    ///
    /// 说话的人是空间站里的生意人：只把已经发生或已经排定的事实说出来，
    /// 不报具体修正点数、不报版别、不在颁奖前说出获奖作品。报纸说事实，情报讲货线。
    /// 这些句子**不**替换银狼定稿的 49 句。
    /// </summary>
    internal static class ArcMarketTexts
    {
        // ================================================================ 报纸
        internal static string WeeklyNewsName(string title)
        {
            return "本周电玩行情：《" + (title ?? "未定") + "》成交活跃";
        }

        internal static string WeeklyNewsBody(string title)
        {
            return "几家铺面这周都在补《" + (title ?? "未定") + "》的货。台面上的盘走得快，收货价跟着抬了些。";
        }

        internal const string LeakNewsName = "《那个游戏 VI》完整镜像流出";
        internal const string LeakNewsBody =
            "一份能从头玩到尾的镜像已经在下层区传开。发行方说，授权柜台还没开售，原定发货安排不变。";

        internal const string ReleaseNewsName = "《那个游戏 VI》正式发售";
        internal const string ReleaseNewsBody =
            "几经延期，《那个游戏 VI》今天开始发售。首批盒装货已经送到授权柜台，发行方提醒买家保留收据。";

        internal static string PgaNewsName(string winner)
        {
            return "PGA 年度游戏：《" + (winner ?? "未定") + "》";
        }

        /// <summary>结果还没公布时用的安全通名 —— 不含获奖作品。</summary>
        internal const string PgaNewsNameSafe = "PGA 年度游戏评选";

        /// <summary>颁奖当天的正文（含获奖作品，只在这一刻之后才会用到）。</summary>
        internal static string PgaNewsBodyRevealed(string winner)
        {
            return "PGA 公布了今年的评选结果，《" + (winner ?? "未定") + "》获得年度游戏奖。"
                 + "结果刚出来，站内几家店就开始问经销商还有多少货。";
        }

        /// <summary>还没颁奖时的正文：不含获奖作品，可以安全地跟着未来队列进存档。</summary>
        internal const string PgaNewsBodySafe =
            "PGA 今天公布年度游戏评选结果。站内几家店已经在等名单。";

        internal const string GlutNewsName = "下层区盗版盘泛滥";
        internal const string GlutNewsBody =
            "过去几天，几条运输线的散货里都发现了大批仿印盘。下层区几家店放慢了收货，代理商让门店先消化手里的库存。";

        // ================================================================ 情报句
        internal static string IntelWeekly(string title, int day)
        {
            return "第 " + day + " 天起，那几家店会一起补《" + (title ?? "那款") + "》。你要是有现货，到时候再问价。";
        }

        internal static string IntelLeak(int day)
        {
            return "有人拿到整份镜像了。第 " + day + " 天会有人往下层区带货。那跟授权柜台卖的不是一路。";
        }

        internal static string IntelRelease(int day)
        {
            return "我看过发货单。第 " + day + " 天，授权柜台开始出盒装货。这批走正规的结算单。";
        }

        /// <summary>PGA 提前**只**给日期：名单出来之前不点名。</summary>
        internal static string IntelPga(int day)
        {
            return "PGA 第 " + day + " 天公布年度游戏。几家店已经把收货款备好了，只等名单出来。";
        }

        internal static string IntelGlut(int day)
        {
            return "有几箱仿印盘要走下层货梯，第 " + day + " 天到。那边收货的人已经打算先压一压价。";
        }

        // ================================================================ 情报成交话术
        /// <summary>报价开场：先说价钱，再讲货线。</summary>
        internal const string IntelIntro =
            "有条货线上的消息，你大概用得上。五十信用点，先付。";

        /// <summary>收尾：钱已经在对话框出来之前结清，这里只交代用途。</summary>
        internal const string IntelClosing =
            "就这样。日子记好，别到时候再问我第二遍。";

        // ================================================================ 报价失效 / 缺货
        /// <summary>报价已经作废（日程已到、已揭晓或换了世界）：不扣钱、不出卖。</summary>
        internal const string IntelOfferGone =
            "这条线索已经过期了。钱我不收，你也不用记着。";

        /// <summary>情报商没有可卖的东西时用的兜底话术（保持原版服务本身）。</summary>
        internal const string IntelNoneLeft =
            "这两天我手上没什么能卖给你的消息。过几天再来问。";

        // ================================================================ 订货缺货反馈
        /// <summary>
        /// 7699 订货时整包暂时凑不齐。**不**扣冷却、**不**挂待单、**不**排次日送货：
        /// 只把「没有资格／没有候选」这一件事说清楚。
        /// </summary>
        internal const string OrderNotAvailable =
            "这批货暂时凑不齐，过几天再问。";

        /// <summary>旧待单在交付时缺件：明确告知，不重排、不退款、不补造。</summary>
        internal const string DeliveryShort =
            "这单只到了一部分，剩下的库房还没配齐。缺的那几件我先记着。";
    }
}
