using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DeepSpaceArcade
{
    /// <summary>可以抛出的随机源（回归测试注入确定性序列，活动侧注入宿主 RNG）。</summary>
    internal interface IArcRandom
    {
        /// <summary>闭区间 [minInclusive, maxInclusive]。</summary>
        int Range(int minInclusive, int maxInclusive);
    }

    /// <summary>本模组自己排的市场条目种类。顺序即情报优先级（小者优先）。</summary>
    internal enum ArcMarketKind
    {
        Pga = 0,
        NewsLeak = 1,
        NewsRelease = 2,
        Weekly = 3,
        Glut = 4,
    }

    /// <summary>
    /// 一份日程是事实来源 —— 全部字段都随存档持久化，不做只按日的进程静态缓存。
    ///
    /// 换存档必须能区分：这里的每一项都存进 PlayerStore 自己的字典键里，
    /// 于是同一个进程里换一个档就该读到另一份，从来不用「今天是第几天」当世界身份。
    /// </summary>
    internal sealed class ArcMarketSchedule
    {
        /// <summary>已排过的周桶（day / 7）。-1 = 还没排过。</summary>
        internal int WeeklyWeek = -1;
        /// <summary>该周选中的标题键（空 = 该周没有合格候选，本周无行情）。</summary>
        internal string WeeklyTitle = "";
        /// <summary>该周行情事件的起始日（绝对日号）。</summary>
        internal int WeeklyStartDay = -1;

        /// <summary>PGA 颁奖日（绝对日号，21..30）。-1 = 未定或已判为不补播。</summary>
        internal int PgaDay = -1;
        /// <summary>获奖作品在名录里的下标。</summary>
        internal int PgaWinnerIndex = -1;
        /// <summary>本存档是否已经抽过 PGA（每档只抽一次）。</summary>
        internal bool PgaRolled;

        /// <summary>泄露新闻实际播出的日号；-1 = 未处理，-2 = 已错过不再补播。</summary>
        internal int NewsLeakDay = -1;
        /// <summary>正式发售新闻实际播出的日号；-1 = 未处理，-2 = 已错过不再补播。</summary>
        internal int NewsReleaseDay = -1;

        /// <summary>最近一次把低迷排进原版未来队列的绝对日号（用于同日去重）。</summary>
        internal int GlutScheduledDay = -1;
        /// <summary>低迷是否已经由原版普通抽取产生过一次（同档只排一次未揭晓项）。</summary>
        internal bool GlutScheduled;

        internal ArcMarketSchedule Clone()
        {
            return new ArcMarketSchedule
            {
                WeeklyWeek = WeeklyWeek,
                WeeklyTitle = WeeklyTitle ?? "",
                WeeklyStartDay = WeeklyStartDay,
                PgaDay = PgaDay,
                PgaWinnerIndex = PgaWinnerIndex,
                PgaRolled = PgaRolled,
                NewsLeakDay = NewsLeakDay,
                NewsReleaseDay = NewsReleaseDay,
                GlutScheduledDay = GlutScheduledDay,
                GlutScheduled = GlutScheduled,
            };
        }
    }

    /// <summary>一天要做的事。执行侧（ArcMarket）只照这张单子做，不自己再判断日期。</summary>
    internal sealed class ArcMarketDayPlan
    {
        /// <summary>今天要不要切换到新的周并定本周行情标题。</summary>
        internal bool WeeklySwitch;
        internal int WeeklyWeek;
        internal int WeeklyTitleIndex = -1;
        internal int WeeklyStartDay;
        internal int WeeklyDuration;

        /// <summary>今天要不要抽 PGA（每档一次）。</summary>
        internal bool PgaRoll;
        /// <summary>抽定后的颁奖日。</summary>
        internal int PgaDay = -1;
        internal int PgaWinnerIndex = -1;
        /// <summary>颁奖日就是今天：直接激活，不排未来队列。</summary>
        internal bool PgaPublishToday;
        /// <summary>&gt;0：把 PGA 排进原版未来队列，剩余这么多天。</summary>
        internal int PgaQueueDays;
        /// <summary>颁奖日已被越过（晚启用），不补播、不续期。</summary>
        internal bool PgaMissed;

        /// <summary>今天要播《那个游戏 VI》完整版本泄露新闻。</summary>
        internal bool PublishLeakNews;
        /// <summary>今天要播《那个游戏 VI》正式发售新闻。</summary>
        internal bool PublishReleaseNews;
        /// <summary>
        /// 今天播的泄露新闻还剩几天（按绝对窗口 9..11 的结束日算）。
        /// 中窗初启只给剩下的那几天，不按固定 3 天重开一整个窗口。
        /// </summary>
        internal int PublishLeakNewsDuration;
        /// <summary>今天播的发行新闻还剩几天（绝对窗口 14..16）。</summary>
        internal int PublishReleaseNewsDuration;
        /// <summary>泄露窗口已经错过：只记状态，不补播。</summary>
        internal bool MarkLeakMissed;
        /// <summary>发售窗口已经错过：只记状态，不补播。</summary>
        internal bool MarkReleaseMissed;
    }

    /// <summary>
    /// 市场与日程的全部纯逻辑：selector 语义、热度点数、周桶、PGA 抽签、新闻窗口、
    /// 日程状态编解码、情报候选排序。
    ///
    /// 不引用 UnityEngine / Assembly-CSharp —— 回归测试直接编译这一份真实源码。
    /// 所有随机都从 <see cref="IArcRandom"/> 进来，测试可以给确定性序列，同一输入必得同一结果。
    /// </summary>
    internal static class ArcMarketPolicy
    {
        // ---------------------------------------------------------------- 事件身份
        internal const string IdWeekly = "arc_weekly_market";
        internal const string IdPga = "arc_pga_awards";
        internal const string IdGlut = "arc_disc_glut";
        internal const string IdNewsLeak = "arc_news_thatgame_leak";
        internal const string IdNewsRelease = "arc_news_thatgame_release";

        /// <summary>
        /// 我方事件 ID 的**精确五项**。判断归属一律逐字相等，不用前缀——
        /// 前缀会把别的模组碰巧叫 <c>arc_xxx</c> 的事件也算成我们的，容量与报纸都会跟着错。
        /// </summary>
        internal static readonly string[] ArcEventIds = new string[]
        {
            IdPga, IdNewsLeak, IdNewsRelease, IdWeekly, IdGlut,
        };

        /// <summary>
        /// 固定日程（周行情 / PGA / 固定两新闻）**不占**原版普通事件的容量槽；
        /// 低迷不在其中：它走的就是原生普通事件容量。
        /// </summary>
        internal static readonly string[] FixedScheduleIds = new string[]
        {
            IdPga, IdNewsLeak, IdNewsRelease, IdWeekly,
        };

        // ---------------------------------------------------------------- 市场点数
        internal const int PgaBonus = 50;
        internal const int GlutPenalty = -20;
        internal const int PgaDuration = 3;
        internal const int GlutDuration = 3;
        internal const int GlutCooldown = 3;
        internal const int GlutWeight = 15;
        /// <summary>原版普通抽中低迷后延后排期的天数。</summary>
        internal const int GlutDelayDays = 2;
        internal const int NewsDuration = 3;

        // ---------------------------------------------------------------- PGA 窗口
        internal const int PgaFirstDay = 21;
        internal const int PgaLastDay = 30;

        // ---------------------------------------------------------------- 情报
        internal const int IntelCost = 50;

        /// <summary>通货 selector：匹配本模组注册的每一款盒装成品盘（正盗同口径）。</summary>
        internal const string SelectorAll = "ARC_GAME_BOX";

        /// <summary>单作 selector 前缀。</summary>
        internal const string SelectorTitlePrefix = "ARC_GAME_BOX_";

        /// <summary>盒装成品盘的 id 前缀（与 ArcDiscs.PrefixGenuine / PrefixPirate 逐字一致）。</summary>
        internal const string IdGenuinePrefix = "gd_g_";
        internal const string IdPiratePrefix = "gd_p_";

        /// <summary>是不是我方事件（逐字比对那五项，不用前缀）。</summary>
        internal static bool IsArcEventId(string eventId)
        {
            if (string.IsNullOrEmpty(eventId)) return false;
            for (int i = 0; i < ArcEventIds.Length; i++)
                if (string.Equals(eventId, ArcEventIds[i], StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>是不是不占原版容量的固定日程（周行情 / PGA / 固定两新闻）。低迷不算。</summary>
        internal static bool IsFixedScheduleId(string eventId)
        {
            if (string.IsNullOrEmpty(eventId)) return false;
            for (int i = 0; i < FixedScheduleIds.Length; i++)
                if (string.Equals(eventId, FixedScheduleIds[i], StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>某个作品对应的单作 selector（只由本模组生成，绝不写进物品类型）。</summary>
        internal static string SelectorFor(string titleKey)
        {
            if (string.IsNullOrEmpty(titleKey)) return SelectorAll;
            return SelectorTitlePrefix + titleKey;
        }

        /// <summary>这个字符串是不是本模组自己的 selector（而不是原版物品类型）。</summary>
        internal static bool IsArcSelector(string selector)
        {
            if (string.IsNullOrEmpty(selector)) return false;
            if (string.Equals(selector, SelectorAll, StringComparison.Ordinal)) return true;
            return selector.StartsWith(SelectorTitlePrefix, StringComparison.Ordinal);
        }

        /// <summary>盒装成品盘 id → 作品键（不是盒装盘返回 null）。</summary>
        internal static string TitleKeyOfItemId(string itemId)
        {
            if (string.IsNullOrEmpty(itemId)) return null;
            if (itemId.StartsWith(IdGenuinePrefix, StringComparison.Ordinal))
            {
                string k = itemId.Substring(IdGenuinePrefix.Length);
                return k.Length == 0 ? null : k;
            }
            if (itemId.StartsWith(IdPiratePrefix, StringComparison.Ordinal))
            {
                string k = itemId.Substring(IdPiratePrefix.Length);
                return k.Length == 0 ? null : k;
            }
            return null;
        }

        /// <summary>
        /// selector 匹配：宿主 <c>GameItem.IsTag</c> 与事件匹配两条路径共用这一份语义。
        ///
        /// knownKeys 里没有的作品一律不匹配 —— 于是同前缀的外来物品（别的模组碰巧叫 gd_g_x）
        /// 永远不会被市场修正沾上。
        /// </summary>
        internal static bool MatchSelector(string selector, string itemId, string[] knownKeys)
        {
            if (string.IsNullOrEmpty(selector)) return false;
            string key = TitleKeyOfItemId(itemId);
            if (key == null) return false;
            if (knownKeys != null && Array.IndexOf(knownKeys, key) < 0) return false;

            if (string.Equals(selector, SelectorAll, StringComparison.Ordinal)) return true;
            if (selector.StartsWith(SelectorTitlePrefix, StringComparison.Ordinal))
            {
                string target = selector.Substring(SelectorTitlePrefix.Length);
                return target.Length > 0 && string.Equals(target, key, StringComparison.Ordinal);
            }
            return false;
        }

        /// <summary>
        /// 热度 → 市场点数。真实八作只有三档：Heat ≤ 3 → 30、Heat 4 → 45、Heat 5 → 60。
        /// 之前按 1..5 线性给 30/45/60/75/90，档位比真实数据多两级，八作里有五个标题被高估。
        /// 越界值按夹取处理（≤3 视同 3、≥5 视同 5），表外热度不会放大成 75/90。
        /// </summary>
        internal static int HeatBonus(int heat)
        {
            if (heat <= 3) return 30;
            if (heat == 4) return 45;
            return 60;
        }

        /// <summary>
        /// 市场修正合成：三类价先各自成为加数，再交给宿主 <c>ComposeStagedValue</c> 相加后舍入。
        /// 这里只做加法，绝不替宿主预先乘出一个「最终成交价」。
        /// </summary>
        internal static int SumMarketMods(int[] mods)
        {
            if (mods == null) return 0;
            int sum = 0;
            for (int i = 0; i < mods.Length; i++) sum += mods[i];
            return sum;
        }

        // ---------------------------------------------------------------- 报纸版位
        /// <summary>
        /// 报纸版位的**稳定分区**：宿主原版的可见次序与前 <paramref name="slots"/> 个位置一字不动，
        /// 之后只用本模组自己的可见新闻把余位补满；隐藏项与落选的原版项按原次序殿后，
        /// 交给宿主自己做的那一次 <c>isHiddenFromNewsPaper</c> 过滤与 AllQuiet 兜底。
        ///
        /// 返回的是**下标排列**（同长度、含所有下标恰好一次），调用方照它重排即可。
        /// 纯函数：不读宿主、不改输入。
        /// </summary>
        internal static int[] PaperOrder(bool[] isArc, bool[] isHidden, int slots)
        {
            int n = isArc == null ? 0 : isArc.Length;
            int[] order = new int[n];
            if (n == 0) return order;
            if (slots < 0) slots = 0;

            bool[] used = new bool[n];
            int at = 0;

            // 1) 原版可见项：原次序、只取前 slots 个。
            for (int i = 0; i < n && at < slots; i++)
            {
                if (IsArcAt(isArc, i) || IsHiddenAt(isHidden, i)) continue;
                order[at++] = i;
                used[i] = true;
            }
            // 2) 我方可见新闻：原次序，补满余位。
            for (int i = 0; i < n && at < slots; i++)
            {
                if (!IsArcAt(isArc, i) || IsHiddenAt(isHidden, i)) continue;
                order[at++] = i;
                used[i] = true;
            }
            // 3) 其余（隐藏项 + 落选的原版项 + 超出的我方项）：原次序殿后。
            for (int i = 0; i < n; i++)
            {
                if (used[i]) continue;
                order[at++] = i;
            }
            return order;
        }

        private static bool IsArcAt(bool[] isArc, int i) { return i < isArc.Length && isArc[i]; }
        private static bool IsHiddenAt(bool[] isHidden, int i) { return i < isHidden.Length && isHidden[i]; }

        // ---------------------------------------------------------------- 周桶
        /// <summary>游戏日 → 周桶（day / 7：1..6 为首个可玩周，7..13、14..20 依次）。</summary>
        internal static int WeekOf(int day)
        {
            return day < 1 ? 0 : day / 7;
        }

        /// <summary>本周还剩几天（含今天），作为周行情事件的持续时长。</summary>
        internal static int WeekDuration(int day)
        {
            if (day < 1) return 1;
            int weekEnd = WeekOf(day) * 7 + 6;
            int d = weekEnd - day + 1;
            return d < 1 ? 1 : d;
        }

        // ---------------------------------------------------------------- 日程推进
        /// <summary>
        /// 算出第 day 天该做什么。**纯函数**：只读 schedule，不回写；
        /// 调用方执行完再 <see cref="ApplyPlan"/> 落状态，于是同日重入天然幂等。
        /// </summary>
        internal static ArcMarketDayPlan PlanDay(int day, ArcMarketSchedule schedule, string[] titleKeys,
                                                 bool[] genuineAllowed, IArcRandom rng)
        {
            ArcMarketDayPlan plan = new ArcMarketDayPlan();
            if (day < 1) return plan;
            if (schedule == null) schedule = new ArcMarketSchedule();

            int week = WeekOf(day);
            if (schedule.WeeklyWeek != week)
            {
                plan.WeeklySwitch = true;
                plan.WeeklyWeek = week;
                plan.WeeklyStartDay = day;
                plan.WeeklyDuration = WeekDuration(day);
                plan.WeeklyTitleIndex = PickWeeklyTitle(schedule, week, titleKeys, genuineAllowed, rng);
            }

            PlanPga(day, schedule, titleKeys, rng, plan);
            PlanNews(day, schedule, plan);
            return plan;
        }

        /// <summary>
        /// 周选：只从「正版可供货」的作品里挑；没有候选就本周空着。
        /// 已选定的周绝不因为周中解锁新作品而更换（WeeklyWeek 一旦等于本周就不再进入这里）。
        /// </summary>
        private static int PickWeeklyTitle(ArcMarketSchedule schedule, int week, string[] titleKeys,
                                           bool[] genuineAllowed, IArcRandom rng)
        {
            if (titleKeys == null || titleKeys.Length == 0) return -1;
            List<int> pool = new List<int>();
            for (int i = 0; i < titleKeys.Length; i++)
            {
                bool ok = genuineAllowed != null && i < genuineAllowed.Length
                    ? genuineAllowed[i]
                    : true;
                if (ok) pool.Add(i);
            }
            if (pool.Count == 0) return -1;
            if (rng == null) return pool[0];
            int pick = rng.Range(0, pool.Count - 1);
            if (pick < 0) pick = 0;
            if (pick >= pool.Count) pick = pool.Count - 1;
            return pool[pick];
        }

        private static void PlanPga(int day, ArcMarketSchedule schedule, string[] titles,
                                    IArcRandom rng, ArcMarketDayPlan plan)
        {
            if (!schedule.PgaRolled)
            {
                if (day < PgaFirstDay) return;
                if (day > PgaLastDay)
                {
                    // 晚启用且窗口已过：只记「不再抽」，不补播、不续期。
                    plan.PgaMissed = true;
                    plan.PgaRoll = true;
                    plan.PgaDay = -1;
                    plan.PgaWinnerIndex = -1;
                    return;
                }
                int d = rng == null ? PgaFirstDay : rng.Range(PgaFirstDay, PgaLastDay);
                if (d < PgaFirstDay) d = PgaFirstDay;
                if (d > PgaLastDay) d = PgaLastDay;
                int w = (titles == null || titles.Length == 0)
                    ? -1
                    : (rng == null ? 0 : rng.Range(0, titles.Length - 1));
                if (titles != null && titles.Length > 0)
                {
                    if (w < 0) w = 0;
                    if (w > titles.Length - 1) w = titles.Length - 1;
                }
                plan.PgaRoll = true;
                plan.PgaDay = d;
                plan.PgaWinnerIndex = w;
                FinishPgaPlan(day, plan);
                return;
            }

            // 已经抽过了：照抽定的日子推进，不重抽。
            plan.PgaDay = schedule.PgaDay;
            plan.PgaWinnerIndex = schedule.PgaWinnerIndex;
            if (schedule.PgaDay < 1) return;
            FinishPgaPlan(day, plan);
        }

        private static void FinishPgaPlan(int day, ArcMarketDayPlan plan)
        {
            if (plan.PgaDay < 1) return;
            if (plan.PgaDay == day) plan.PgaPublishToday = true;
            else if (plan.PgaDay > day) plan.PgaQueueDays = plan.PgaDay - day;
            else plan.PgaMissed = true;     // 已越过：不补播、不续期
        }

        private static void PlanNews(int day, ArcMarketSchedule schedule, ArcMarketDayPlan plan)
        {
            // 两个固定新闻都走**绝对日历窗口**（9..11 / 14..16）。晚启用或跨日重入时
            // 只恢复当前有效区间里剩下的那几天；窗口已经过去就只记「错过」，不补播、不重开。
            if (schedule.NewsLeakDay == -1)
            {
                int end = LeakWindowEnd;
                if (day > end)
                {
                    plan.MarkLeakMissed = true;
                }
                else if (day >= ArcSupplyPolicy.ThatGameLeakDay)
                {
                    plan.PublishLeakNews = true;
                    plan.PublishLeakNewsDuration = RemainingDays(day, end);
                }
            }
            if (schedule.NewsReleaseDay == -1)
            {
                int end = ReleaseWindowEnd;
                if (day > end)
                {
                    plan.MarkReleaseMissed = true;
                }
                else if (day >= ArcSupplyPolicy.ThatGameReleaseDay)
                {
                    plan.PublishReleaseNews = true;
                    plan.PublishReleaseNewsDuration = RemainingDays(day, end);
                }
            }
        }

        /// <summary>泄露新闻窗口的最后一天（含）。</summary>
        internal static int LeakWindowEnd
        {
            get { return ArcSupplyPolicy.ThatGameLeakDay + NewsDuration - 1; }
        }

        /// <summary>正式发行新闻窗口的最后一天（含）。</summary>
        internal static int ReleaseWindowEnd
        {
            get { return ArcSupplyPolicy.ThatGameReleaseDay + NewsDuration - 1; }
        }

        /// <summary>从 day 到窗口结束日还剩几天（含今天，至少 1）。</summary>
        internal static int RemainingDays(int day, int windowEnd)
        {
            int d = windowEnd - day + 1;
            return d < 1 ? 1 : d;
        }

        /// <summary>
        /// PGA 的**绝对**窗口最后一天（含）：S..S+2。纯函数，测试与日推进共用这一份，
        /// 免得执行侧与断言各算一次、把 S+3 算成「还剩一天」。
        /// </summary>
        internal static int PgaWindowEnd(int pgaDay)
        {
            return pgaDay < 1 ? -1 : pgaDay + PgaDuration - 1;
        }

        /// <summary>
        /// 低迷排进原版未来队列时的到期绝对日（排期日 + 2）。没排过（&lt; 1）返回 -1，
        /// 于是执行侧只能拿它跟队列条目自己的 startDay 对账，绝不顺延。
        /// </summary>
        internal static int GlutDueDay(int scheduledDay)
        {
            return scheduledDay < 1 ? -1 : scheduledDay + GlutDelayDays;
        }

        /// <summary>执行完计划后把状态落回去。多次调用同一份计划结果相同（幂等）。</summary>
        internal static void ApplyPlan(ArcMarketSchedule schedule, ArcMarketDayPlan plan, int day,
                                       string[] titleKeys, bool[] genuineAllowed)
        {
            if (schedule == null || plan == null) return;

            if (plan.WeeklySwitch)
            {
                schedule.WeeklyWeek = plan.WeeklyWeek;
                schedule.WeeklyStartDay = plan.WeeklyStartDay;
                schedule.WeeklyTitle = (plan.WeeklyTitleIndex >= 0 && titleKeys != null
                                        && plan.WeeklyTitleIndex < titleKeys.Length)
                    ? titleKeys[plan.WeeklyTitleIndex]
                    : "";
            }
            if (plan.PgaRoll)
            {
                schedule.PgaRolled = true;
                schedule.PgaDay = plan.PgaDay;
                schedule.PgaWinnerIndex = plan.PgaWinnerIndex;
            }
            if (plan.PublishLeakNews) schedule.NewsLeakDay = day;
            else if (plan.MarkLeakMissed) schedule.NewsLeakDay = -2;

            if (plan.PublishReleaseNews) schedule.NewsReleaseDay = day;
            else if (plan.MarkReleaseMissed) schedule.NewsReleaseDay = -2;
        }

        /// <summary>低迷排进原版未来队列的那一刻记账（同日去重用）。</summary>
        internal static void NoteGlutScheduled(ArcMarketSchedule schedule, int day)
        {
            if (schedule == null) return;
            schedule.GlutScheduled = true;
            schedule.GlutScheduledDay = day;
        }

        // ---------------------------------------------------------------- 存档编解码
        internal const string StateFieldSeparator = ";";
        internal const string StateKeySeparator = "=";

        /// <summary>
        /// 序列化。字段名稳定、顺序固定，便于人工核对存档。
        /// </summary>
        internal static string Encode(ArcMarketSchedule s)
        {
            if (s == null) return "";
            StringBuilder b = new StringBuilder();
            Append(b, "v", 1);
            Append(b, "wk", s.WeeklyWeek);
            AppendStr(b, "wt", s.WeeklyTitle);
            Append(b, "ws", s.WeeklyStartDay);
            Append(b, "pd", s.PgaDay);
            Append(b, "pi", s.PgaWinnerIndex);
            Append(b, "pr", s.PgaRolled ? 1 : 0);
            Append(b, "nl", s.NewsLeakDay);
            Append(b, "nr", s.NewsReleaseDay);
            Append(b, "gd", s.GlutScheduledDay);
            Append(b, "gs", s.GlutScheduled ? 1 : 0);
            return b.ToString();
        }

        /// <summary>
        /// 反序列化。旧档缺字段、值坏掉、字符串被截断都只当作默认值，
        /// 绝不因为解析失败就把整份日程重置成「已抽过」。
        /// </summary>
        internal static ArcMarketSchedule Decode(string raw)
        {
            ArcMarketSchedule s = new ArcMarketSchedule();
            if (string.IsNullOrEmpty(raw)) return s;
            string[] parts = raw.Split(new[] { StateFieldSeparator }, StringSplitOptions.None);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                if (string.IsNullOrEmpty(part)) continue;
                int eq = part.IndexOf(StateKeySeparator, StringComparison.Ordinal);
                if (eq <= 0) continue;
                string k = part.Substring(0, eq);
                string v = part.Substring(eq + StateKeySeparator.Length);
                switch (k)
                {
                    case "wk": s.WeeklyWeek = ParseInt(v, -1); break;
                    case "wt": s.WeeklyTitle = v ?? ""; break;
                    case "ws": s.WeeklyStartDay = ParseInt(v, -1); break;
                    case "pd": s.PgaDay = ParseInt(v, -1); break;
                    case "pi": s.PgaWinnerIndex = ParseInt(v, -1); break;
                    case "pr": s.PgaRolled = ParseInt(v, 0) != 0; break;
                    case "nl": s.NewsLeakDay = ParseInt(v, -1); break;
                    case "nr": s.NewsReleaseDay = ParseInt(v, -1); break;
                    case "gd": s.GlutScheduledDay = ParseInt(v, -1); break;
                    case "gs": s.GlutScheduled = ParseInt(v, 0) != 0; break;
                }
            }
            return s;
        }

        private static void Append(StringBuilder b, string key, int value)
        {
            if (b.Length > 0) b.Append(StateFieldSeparator);
            b.Append(key).Append(StateKeySeparator)
             .Append(value.ToString(CultureInfo.InvariantCulture));
        }

        private static void AppendStr(StringBuilder b, string key, string value)
        {
            if (b.Length > 0) b.Append(StateFieldSeparator);
            b.Append(key).Append(StateKeySeparator).Append(value ?? "");
        }

        private static int ParseInt(string s, int fallback)
        {
            if (string.IsNullOrEmpty(s)) return fallback;
            int v;
            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) ? v : fallback;
        }

        // ---------------------------------------------------------------- 情报候选
        /// <summary>
        /// 一条可售的情报：只描述「哪个已排事件、还剩几天、公开叫什么」。
        /// 报价本身不带 schedule / cooldown / RNG / 保留费，也不写任何公开状态。
        /// </summary>
        internal sealed class ArcIntelCandidate
        {
            internal string EventId;
            internal ArcMarketKind Kind;
            internal int DaysUntil;
            internal int PublishDay;
            /// <summary>公开通名（不含版别、不含真伪、不含尚未公布的获奖作）。</summary>
            internal string PublicTitle;

            internal ArcIntelCandidate(string eventId, ArcMarketKind kind, int daysUntil, int publishDay, string publicTitle)
            {
                EventId = eventId;
                Kind = kind;
                DaysUntil = daysUntil;
                PublishDay = publishDay;
                PublicTitle = publicTitle ?? "";
            }
        }

        /// <summary>事件的优先级（小者优先）：PGA 日期最贵，其次是两个发行里程碑，再次周行情，最后低迷。</summary>
        internal static int PriorityOf(ArcMarketKind kind)
        {
            switch (kind)
            {
                case ArcMarketKind.Pga: return 0;
                case ArcMarketKind.NewsLeak: return 1;
                case ArcMarketKind.NewsRelease: return 2;
                case ArcMarketKind.Weekly: return 3;
                default: return 4;
            }
        }

        /// <summary>
        /// 挑选要卖的那一条：只认「已排期、今天还没到、仍未揭晓」的候选；
        /// 同优先级取最近的一条；一条都没有就返回 null（调用方保留原版池）。
        /// </summary>
        internal static ArcIntelCandidate PickIntel(List<ArcIntelCandidate> candidates)
        {
            if (candidates == null) return null;
            ArcIntelCandidate best = null;
            for (int i = 0; i < candidates.Count; i++)
            {
                ArcIntelCandidate c = candidates[i];
                if (c == null || string.IsNullOrEmpty(c.EventId)) continue;
                if (c.DaysUntil <= 0) continue;
                if (best == null) { best = c; continue; }
                int ca = PriorityOf(c.Kind), ba = PriorityOf(best.Kind);
                if (ca < ba) { best = c; continue; }
                if (ca == ba && c.DaysUntil < best.DaysUntil) best = c;
            }
            return best;
        }

        /// <summary>
        /// 情报是否仍然可卖：目标事件仍在未来队列、还没揭晓、且今天确实还没到。
        /// 「已排」「已到」「已揭晓」是三件不同的事，这里只回答第一件与第三件。
        /// </summary>
        internal static bool IsStillSellable(bool stillQueued, bool known, int daysUntil)
        {
            return stillQueued && !known && daysUntil > 0;
        }

        /// <summary>
        /// 揭晓 = 让目标事件变成「已知」。这是唯一会改变公开可见性的动作；
        /// 它不排期、不续期、不加减冷却、不抽奖，也不写报纸。
        /// </summary>
        internal static bool CanReveal(string eventId, int offerDay, int today)
        {
            if (!IsArcEventId(eventId)) return false;
            return offerDay == today;
        }
    }
}
