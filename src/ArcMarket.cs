using System;
using System.Collections.Generic;
using System.Reflection;
using ES3Types;
using HarmonyLib;

namespace DeepSpaceArcade
{
    internal enum ArcMarketKind { Pga = 0, NewsLeak = 1, NewsRelease = 2, Weekly = 3, Glut = 4 }

    /// <summary>
    /// 市场行情与报纸事件：
    ///   · 每周一款电玩行情（Heat ≤3:+30 / 4:+45 / 5:+60）；
    ///   · 《那个游戏 VI》第 9 天泄露新闻、第 14 天正式发售新闻（各持续 3 天）；
    ///   · 第 21..30 天内随机一天 PGA 年度游戏（+50，提前入未来队列但颁奖前不透露获奖作品）；
    ///   · 盗版盘泛滥低迷（全盒装盘 -20，3 天，延迟 2 天入未来队列，可被黑市消息贩子提前出售）；
    ///   · 日程状态保存在 PlayerStore.itemDisplayNameCache["__arcade_market__"]，不改原版存档结构。
    /// </summary>
    internal static class ArcMarket
    {
        internal const string StateKey = "__arcade_market__";
        internal const string IdWeekly = "arc_weekly_market";
        internal const string IdPga = "arc_pga_awards";
        internal const string IdGlut = "arc_disc_glut";
        internal const string IdNewsLeak = "arc_news_thatgame_leak";
        internal const string IdNewsRelease = "arc_news_thatgame_release";

        internal const string SelectorAll = "ARC_GAME_BOX";
        internal const string SelectorTitlePrefix = "ARC_GAME_BOX_";
        internal const string FeaturePrefix = "arc_market_";
        internal const string LegacyFeatureId = "ARC_RELEASE_TAG";
        internal const string FeatureCategory = "ARC_MARKET_FEATURE";

        internal const int PgaBonus = 50;
        internal const int GlutPenalty = -20;
        internal const int PgaDuration = 3;
        internal const int GlutDuration = 3;
        internal const int GlutCooldown = 3;
        internal const int GlutDelayDays = 2;
        internal const int NewsDuration = 3;
        internal const int PgaFirstDay = 21;
        internal const int PgaLastDay = 30;

        internal sealed class Schedule
        {
            internal int WeeklyWeek = -1;
            internal string WeeklyTitle = "";
            internal int WeeklyStartDay = -1;
            internal int PgaDay = -1;
            internal int PgaWinnerIndex = -1;
            internal bool PgaRolled;
            internal bool PgaKnown;
            internal int NewsLeakDay = -1;
            internal int NewsReleaseDay = -1;
            internal int GlutStartDay = -1;
            internal bool GlutKnown;
            internal int GlutCooldownUntil = -1;
        }

        private static bool _hooked;

        internal static void Register()
        {
            if (_hooked) return;
            ModHook.OnGameLoadedNormal += OnGameLoaded;
            _hooked = true;
        }

        internal static void Unregister()
        {
            if (_hooked)
            {
                ModHook.OnGameLoadedNormal -= OnGameLoaded;
                _hooked = false;
            }
        }

        private static void OnGameLoaded()
        {
            try
            {
                int day = Today();
                if (day >= 1) RunDay(day, "load");
                ResyncStock();
            }
            catch (Exception e) { ArcLog.Error("market OnGameLoaded failed", e); }
        }

        internal static StoreStation StationOrNull() => StoreStation.Instance;
        internal static PlayerStore StoreOrNull() => PlayerStore.HasInstance ? PlayerStore.Instance : null;
        internal static StoreEventManager Manager() => StoreStation.Instance?.storeEventManager;
        internal static int Today() => StoreStation.Instance == null ? 0 : StoreStation.GetDayCounter();

        internal sealed class EventMeta
        {
            internal string Id;
            internal bool IsFixedSchedule;
            internal Func<StoreEvent, string> PriceEffectProvider;
        }

        private static readonly Dictionary<string, EventMeta> _eventMetas =
            new Dictionary<string, EventMeta>(StringComparer.Ordinal)
        {
            { IdWeekly,      new EventMeta { Id = IdWeekly,      IsFixedSchedule = true  } },
            { IdPga,         new EventMeta { Id = IdPga,         IsFixedSchedule = true  } },
            { IdGlut,        new EventMeta { Id = IdGlut,        IsFixedSchedule = false } },
            { IdNewsLeak,    new EventMeta { Id = IdNewsLeak,    IsFixedSchedule = true  } },
            { IdNewsRelease, new EventMeta { Id = IdNewsRelease, IsFixedSchedule = true  } },
        };

        /// <summary>注册自定义电玩事件元数据（自动纳入报纸排序、ES3 写盘剥离与容量计数策略）。</summary>
        internal static void RegisterEventMeta(string eventId, bool isFixedSchedule, Func<StoreEvent, string> priceEffectProvider = null)
        {
            if (string.IsNullOrEmpty(eventId)) return;
            _eventMetas[eventId] = new EventMeta
            {
                Id = eventId,
                IsFixedSchedule = isFixedSchedule,
                PriceEffectProvider = priceEffectProvider,
            };
        }

        internal static bool IsArcEventId(string id) =>
            !string.IsNullOrEmpty(id) && _eventMetas.ContainsKey(id);

        internal static bool IsFixedScheduleId(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            EventMeta m;
            return _eventMetas.TryGetValue(id, out m) && m.IsFixedSchedule;
        }

        internal static bool IsArcSelector(string selector) =>
            !string.IsNullOrEmpty(selector)
            && (selector == SelectorAll || selector.StartsWith(SelectorTitlePrefix, StringComparison.Ordinal));

        internal static string SelectorFor(string titleKey) =>
            string.IsNullOrEmpty(titleKey) ? SelectorAll : SelectorTitlePrefix + titleKey;

        internal static int PriorityOf(ArcMarketKind kind) => (int)kind;
        internal static int HeatBonus(int heat) => heat <= 3 ? 30 : (heat == 4 ? 45 : 60);
        internal static int WeekOf(int day) => day < 1 ? 0 : day / 7;
        internal static int WeekDuration(int day) => Math.Max(1, WeekOf(day) * 7 + 6 - day + 1);

        // ================================================================ 持久化（私有键）
        internal static Schedule Load()
        {
            Schedule s = new Schedule();
            PlayerStore store = StoreOrNull();
            if (store == null || store.itemDisplayNameCache == null) return s;
            string raw;
            if (!store.itemDisplayNameCache.TryGetValue(StateKey, out raw) || string.IsNullOrEmpty(raw))
                return s;

            foreach (string part in raw.Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                string k = part.Substring(0, eq);
                string v = part.Substring(eq + 1);
                int n;
                if (k == "ww" && int.TryParse(v, out n)) s.WeeklyWeek = n;
                else if (k == "wt") s.WeeklyTitle = v;
                else if (k == "ws" && int.TryParse(v, out n)) s.WeeklyStartDay = n;
                else if (k == "pd" && int.TryParse(v, out n)) s.PgaDay = n;
                else if (k == "pw" && int.TryParse(v, out n)) s.PgaWinnerIndex = n;
                else if (k == "pr") s.PgaRolled = v == "1";
                else if (k == "pk") s.PgaKnown = v == "1";
                else if (k == "nl" && int.TryParse(v, out n)) s.NewsLeakDay = n;
                else if (k == "nr" && int.TryParse(v, out n)) s.NewsReleaseDay = n;
                else if (k == "gs" && int.TryParse(v, out n)) s.GlutStartDay = n;
                else if (k == "gk") s.GlutKnown = v == "1";
                else if (k == "gc" && int.TryParse(v, out n)) s.GlutCooldownUntil = n;
            }
            return s;
        }

        private static void Save(Schedule s)
        {
            PlayerStore store = StoreOrNull();
            if (store == null || store.itemDisplayNameCache == null || s == null) return;
            store.itemDisplayNameCache[StateKey] = "v=3"
                + ";ww=" + s.WeeklyWeek
                + ";wt=" + (s.WeeklyTitle ?? "")
                + ";ws=" + s.WeeklyStartDay
                + ";pd=" + s.PgaDay
                + ";pw=" + s.PgaWinnerIndex
                + ";pr=" + (s.PgaRolled ? "1" : "0")
                + ";pk=" + (s.PgaKnown ? "1" : "0")
                + ";nl=" + s.NewsLeakDay
                + ";nr=" + s.NewsReleaseDay
                + ";gs=" + s.GlutStartDay
                + ";gk=" + (s.GlutKnown ? "1" : "0")
                + ";gc=" + s.GlutCooldownUntil;
        }

        internal static void NoteEventKnown(string eventId)
        {
            if (eventId != IdPga && eventId != IdGlut) return;
            Schedule s = Load();
            if (eventId == IdPga) s.PgaKnown = true;
            else if (eventId == IdGlut) s.GlutKnown = true;
            Save(s);
        }

        // ================================================================ 日程推进
        internal static void RunDay(int day, string reason)
        {
            StoreEventManager mgr = Manager();
            if (day < 1 || mgr == null) return;
            AdvanceSchedule(day, mgr, queuePga: true);
        }

        internal static void RunDayBeforeCountdown(int day, StoreEventManager mgr)
        {
            if (day < 1 || mgr == null) return;
            AdvanceSchedule(day, mgr, queuePga: false);
        }

        internal static void QueuePgaAfterCountdown(int day, StoreEventManager mgr)
        {
            if (day < 1 || mgr == null) return;
            Schedule s = Load();
            if (!s.PgaRolled || s.PgaDay <= day) return;
            if (HasFuture(mgr, IdPga) || mgr.IsEventActive(IdPga)) return;

            StoreEvent ev = NewBaseEvent(IdPga, ArcMarketTexts.PgaNewsNameSafe, ArcMarketTexts.PgaNewsBodySafe);
            ev.duration = PgaDuration;
            ev.startDay = s.PgaDay;
            ev.IsKnown = s.PgaKnown;
            mgr.QueueFuturEvent(ev, s.PgaDay - day, false);
        }

        private static void AdvanceSchedule(int day, StoreEventManager mgr, bool queuePga)
        {
            Schedule s = Load();
            bool dirty = false;

            // 1. 每周行情
            int week = WeekOf(day);
            if (s.WeeklyWeek != week)
            {
                s.WeeklyWeek = week;
                s.WeeklyStartDay = day;
                List<ArcDiscs.Title> pool = ArcSupply.EligibleGenuineTitles(day);
                s.WeeklyTitle = pool.Count > 0 ? pool[RNG.GetRandomInt(0, pool.Count - 1)].Key : "";
                dirty = true;
            }
            EnsureWeeklyEvent(mgr, s, day);

            // 2. PGA（每档抽一次）
            if (!s.PgaRolled)
            {
                s.PgaRolled = true;
                if (day <= PgaLastDay)
                {
                    int minDay = Math.Max(PgaFirstDay, day);
                    s.PgaDay = RNG.GetRandomInt(minDay, PgaLastDay);
                    s.PgaWinnerIndex = PickPgaWinnerIndex(s.PgaDay);
                }
                else
                {
                    s.PgaDay = -1;
                    s.PgaWinnerIndex = -1;
                }
                dirty = true;
            }
            if (s.PgaDay > 0)
            {
                int pgaEnd = s.PgaDay + PgaDuration - 1;
                // 若当日 PGA 已在未来队列中，交给原版 HandleFuturEvent 常规激活（避免 OnDayStart 双激活）
                if (day >= s.PgaDay && day <= pgaEnd && !mgr.IsEventActive(IdPga) && !HasFuture(mgr, IdPga))
                {
                    StoreEvent ev = NewBaseEvent(IdPga, ArcMarketTexts.PgaNewsNameSafe, ArcMarketTexts.PgaNewsBodySafe);
                    ev.duration = pgaEnd - day + 1;
                    RevealPgaContent(ev, s);
                    mgr.ActivateEvent(ev, false, true);
                }
                else if (queuePga && day < s.PgaDay && !HasFuture(mgr, IdPga) && !mgr.IsEventActive(IdPga))
                {
                    StoreEvent ev = NewBaseEvent(IdPga, ArcMarketTexts.PgaNewsNameSafe, ArcMarketTexts.PgaNewsBodySafe);
                    ev.duration = PgaDuration;
                    ev.startDay = s.PgaDay;
                    ev.IsKnown = s.PgaKnown;
                    mgr.QueueFuturEvent(ev, s.PgaDay - day, false);
                }
            }

            // 3. 固定档期新闻（第 9 天泄露 / 第 14 天正式发售；兼容 ES3 写盘剥离后的读档回放）
            if (TryTriggerNews(mgr, IdNewsLeak, ArcSupply.ThatGameLeakDay, ref s.NewsLeakDay, day)) dirty = true;
            if (TryTriggerNews(mgr, IdNewsRelease, ArcSupply.ThatGameReleaseDay, ref s.NewsReleaseDay, day)) dirty = true;

            // 4. 盗版盘泛滥低迷（读档回放，配合 ES3 写盘剥离保证卸载零残留）
            if (RestoreGlutFromSchedule(mgr, s, day, queuePga)) dirty = true;

            if (dirty) Save(s);
        }

        private static bool RestoreGlutFromSchedule(StoreEventManager mgr, Schedule s, int day, bool queueFuture)
        {
            if (s.GlutStartDay <= 0) return false;
            int glutEnd = s.GlutStartDay + GlutDuration - 1;
            if (day > glutEnd)
            {
                if (day > s.GlutCooldownUntil)
                {
                    s.GlutStartDay = -1;
                    s.GlutKnown = false;
                    s.GlutCooldownUntil = -1;
                    return true;
                }
                return false;
            }
            if (day >= s.GlutStartDay)
            {
                if (!mgr.IsEventActive(IdGlut) && !HasFuture(mgr, IdGlut))
                {
                    StoreEvent ev = NewBaseEvent(IdGlut, ArcMarketTexts.GlutNewsName, ArcMarketTexts.GlutNewsBody);
                    ev.duration = glutEnd - day + 1;
                    ev.cooldown = GlutCooldown;
                    ev.negociationDatas.Add(new NegociationData(SelectorAll, GlutPenalty, ev.newsName, ev.newsName));
                    mgr.ActivateEvent(ev, false, true);
                }
            }
            else if (queueFuture && !HasFuture(mgr, IdGlut) && !mgr.IsEventActive(IdGlut))
            {
                StoreEvent ev = NewBaseEvent(IdGlut, ArcMarketTexts.GlutNewsName, ArcMarketTexts.GlutNewsBody);
                ev.duration = GlutDuration;
                ev.cooldown = GlutCooldown;
                ev.negociationDatas.Add(new NegociationData(SelectorAll, GlutPenalty, ev.newsName, ev.newsName));
                ev.startDay = s.GlutStartDay;
                ev.IsKnown = s.GlutKnown;
                mgr.QueueFuturEvent(ev, s.GlutStartDay - day, false);
            }
            return false;
        }

        private static void EnsureWeeklyEvent(StoreEventManager mgr, Schedule s, int day)
        {
            ArcDiscs.Title title = string.IsNullOrEmpty(s.WeeklyTitle) ? null : ArcDiscs.Find(s.WeeklyTitle);
            StoreEvent active = mgr.GetActiveEvent(IdWeekly);
            if (title == null)
            {
                if (active != null) mgr.DeactivateEvent(active);
                return;
            }
            if (active != null && active.newsName == ArcMarketTexts.WeeklyNewsName(title.Name)) return;
            if (active != null) mgr.DeactivateEvent(active);

            StoreEvent ev = NewBaseEvent(IdWeekly, ArcMarketTexts.WeeklyNewsName(title.Name), ArcMarketTexts.WeeklyNewsBody(title.Name));
            ev.duration = WeekDuration(day);
            ev.negociationDatas.Add(new NegociationData(SelectorFor(title.Key), HeatBonus(title.Heat), ev.newsName, ev.newsName));
            mgr.ActivateEvent(ev, false, true);
        }

        private static bool TryTriggerNews(StoreEventManager mgr, string id, int startDay, ref int stateDay, int today)
        {
            int endDay = startDay + NewsDuration - 1;
            if (today > endDay)
            {
                if (stateDay == -1) { stateDay = -2; return true; }
                return false;
            }
            if (today < startDay) return false;

            bool changed = false;
            if (stateDay == -1) { stateDay = today; changed = true; }
            if (!mgr.IsEventActive(id))
            {
                string name = id == IdNewsLeak ? ArcMarketTexts.LeakNewsName : ArcMarketTexts.ReleaseNewsName;
                string body = id == IdNewsLeak ? ArcMarketTexts.LeakNewsBody : ArcMarketTexts.ReleaseNewsBody;
                StoreEvent ev = NewBaseEvent(id, name, body);
                ev.duration = endDay - today + 1;
                mgr.ActivateEvent(ev, false, true);
            }
            return changed;
        }

        private static int PickPgaWinnerIndex(int pgaDay)
        {
            ArcDiscs.Title[] titles = ArcDiscs.Titles;
            List<int> pool = new List<int>();
            for (int i = 0; i < titles.Length; i++)
                if (ArcSupply.Available(titles[i].Key, ArcSupplyEdition.Genuine, ArcSupplyChannel.WeeklyPick, pgaDay))
                    pool.Add(i);
            return pool.Count > 0 ? pool[RNG.GetRandomInt(0, pool.Count - 1)] : -1;
        }

        /// <summary>PGA 激活瞬间填入获奖作品与 +50 加成。</summary>
        internal static void RevealPgaIfNeeded(StoreEvent ev)
        {
            if (ev == null || ev.identifier != IdPga) return;
            RevealPgaContent(ev, Load());
        }

        private static void RevealPgaContent(StoreEvent ev, Schedule s)
        {
            ArcDiscs.Title[] titles = ArcDiscs.Titles;
            ArcDiscs.Title winner = (s.PgaWinnerIndex >= 0 && s.PgaWinnerIndex < titles.Length)
                ? titles[s.PgaWinnerIndex] : null;
            if (winner == null)
            {
                List<ArcDiscs.Title> pool = ArcSupply.EligibleGenuineTitles(Math.Max(1, Today()));
                if (pool.Count > 0) winner = pool[0];
            }
            if (winner == null) return;

            ev.newsName = ArcMarketTexts.PgaNewsName(winner.Name);
            ev.newsDescription = ArcMarketTexts.PgaNewsBodyRevealed(winner.Name);
            ev.negociationDatas.Clear();
            ev.negociationDatas.Add(new NegociationData(SelectorFor(winner.Key), PgaBonus, ev.newsName, ev.newsName));
        }

        /// <summary>每日普通事件抽取后，按小概率把盗版盘低迷排进 2 天后的未来队列。</summary>
        internal static void MaybeQueueGlut(StoreEventManager mgr)
        {
            if (mgr == null || mgr.GetEventCounter() >= 3) return;
            if (mgr.IsEventActive(IdGlut) || HasFuture(mgr, IdGlut) || mgr.IsEventOnCooldown(IdGlut)) return;
            int today = Today();
            Schedule s = Load();
            if (s.GlutCooldownUntil >= today) return;
            if (!RNG.Roll(10)) return;

            StoreEvent ev = NewBaseEvent(IdGlut, ArcMarketTexts.GlutNewsName, ArcMarketTexts.GlutNewsBody);
            ev.duration = GlutDuration;
            ev.cooldown = GlutCooldown;
            ev.negociationDatas.Add(new NegociationData(SelectorAll, GlutPenalty, ev.newsName, ev.newsName));
            ev.startDay = today + GlutDelayDays;
            mgr.QueueFuturEvent(ev, GlutDelayDays, false);
            s.GlutStartDay = ev.startDay;
            s.GlutKnown = false;
            s.GlutCooldownUntil = ev.startDay + GlutDuration - 1 + GlutCooldown;
            Save(s);
            ArcLog.Info("disc glut queued for day " + ev.startDay);
        }

        private static StoreEvent NewBaseEvent(string id, string title, string body)
        {
            StoreEvent ev = new StoreEvent
            {
                identifier = id,
                eventType = StoreEvent.EventType.NORMALE,
                newsName = title,
                newsDescription = body,
                importance = 0,
                duration = 3,
                cooldown = 0,
                isHiddenFromNewsPaper = false,
                negociationDatas = new List<NegociationData>(),
            };
            return ev;
        }

        private static bool HasFuture(StoreEventManager mgr, string id)
        {
            if (mgr?.futurEvents == null) return false;
            for (int i = 0; i < mgr.futurEvents.Count; i++)
                if (mgr.futurEvents[i]?.identifier == id) return true;
            return false;
        }

        // ================================================================ 报纸排序 / 容量 / 计价匹配
        internal static List<StoreEvent> OrderActiveForPaper(List<StoreEvent> active)
        {
            if (active == null || active.Count <= 1) return active;
            // 零分配早退：高频率估值调用 GetActiveEvents() 时，若本来就已按 vanilla(0)→ours(1)→hidden(2) 排好，直接返回原引用
            int maxBucket = 0;
            bool needSort = false;
            for (int i = 0; i < active.Count; i++)
            {
                StoreEvent e = active[i];
                if (e == null) continue;
                int b = e.isHiddenFromNewsPaper ? 2 : (IsArcEventId(e.identifier) ? 1 : 0);
                if (b < maxBucket) { needSort = true; break; }
                maxBucket = b;
            }
            if (!needSort) return active;

            List<StoreEvent> ordered = new List<StoreEvent>(active.Count);
            for (int bucket = 0; bucket <= 2; bucket++)
            {
                for (int i = 0; i < active.Count; i++)
                {
                    StoreEvent e = active[i];
                    if (e == null) continue;
                    int b = e.isHiddenFromNewsPaper ? 2 : (IsArcEventId(e.identifier) ? 1 : 0);
                    if (b == bucket) ordered.Add(e);
                }
            }
            return ordered;
        }

        internal static int AdjustEventCounter(StoreEventManager mgr, int vanillaCount)
        {
            List<StoreEvent> active = mgr?.GetActiveEvents();
            if (active == null) return vanillaCount;
            int count = vanillaCount;
            for (int i = 0; i < active.Count; i++)
                if (active[i] != null && IsFixedScheduleId(active[i].identifier))
                    count--;
            return count < 0 ? 0 : count;
        }

        internal static bool MatchSelector(string selector, GameItem item)
        {
            if (item == null || string.IsNullOrEmpty(selector)) return false;
            ArcDiscs.Title t = ArcDiscs.TitleOf(item);
            if (t == null) return false;
            if (selector == SelectorAll) return true;
            if (selector.StartsWith(SelectorTitlePrefix, StringComparison.Ordinal))
                return selector.Substring(SelectorTitlePrefix.Length) == t.Key;
            return false;
        }

        internal static void AddMarketFeature(GameItem item, StoreEvent ev)
        {
            if (item == null || ev?.negociationDatas == null) return;
            string typeName = TypeHelper.GetTypeDisplayName(ArcTypes.LuxuryItem);
            if (string.IsNullOrEmpty(typeName)) typeName = "盒装游戏";

            for (int i = 0; i < ev.negociationDatas.Count; i++)
            {
                NegociationData d = ev.negociationDatas[i];
                if (d == null || !IsArcSelector(d.itemType) || !MatchSelector(d.itemType, item)) continue;

                string fid = FeaturePrefix + ev.identifier + "_" + d.itemType;
                if (item.IsAlreadyContainFeatureWithId(fid)) continue;

                string disp = LocHelper.GetLocalizedMechanic("mech_market_price_change", typeName, d.reason);
                if (string.IsNullOrEmpty(disp)) disp = typeName + " (" + d.reason + ")";

                ItemFeature f = new ItemFeature(ItemFeature.FeatureType.Event);
                f.SetPreExposedValueMod(d.value, true);
                f.SetValueModifier(d.value);
                f.SetPublicDisplay(disp);
                f.SetActualDisplay(disp);
                f.identifier = fid;
                f.category = FeatureCategory;
                f.valueStage = ItemFeature.ValueStage.Market;
                f.isExposable = false;
                f.isDisabled = false;
                item.AddItemFeature(f);
            }
        }

        internal static string PriceEffectText(StoreEvent ev)
        {
            if (ev?.negociationDatas == null) return "";
            string typeName = TypeHelper.GetTypeDisplayName(ArcTypes.LuxuryItem);
            if (string.IsNullOrEmpty(typeName)) typeName = "盒装游戏";

            string text = "";
            for (int i = 0; i < ev.negociationDatas.Count; i++)
            {
                NegociationData d = ev.negociationDatas[i];
                if (d == null || d.value == 0) continue;
                string label = IsArcSelector(d.itemType) ? typeName : TypeHelper.GetTypeDisplayName(d.itemType);
                text += (d.value > 0 ? "+" : "") + d.value + "% " + label + "\n";
            }
            return text;
        }

        internal static void ResyncStock()
        {
            List<StoreEvent> active = Manager()?.GetActiveEvents();
            ArcScan.Each(item =>
            {
                if (item == null) return;
                // 为老存档盒装光盘补打真实行情选择器标签，无需再 Patch GameItem.IsTag 红线
                ArcDiscs.Title discTitle = ArcDiscs.TitleOf(item);
                if (discTitle != null)
                {
                    if (!item.IsTag(SelectorAll)) item.EnableTag(SelectorAll);
                    string titleSel = SelectorFor(discTitle.Key);
                    if (!item.IsTag(titleSel)) item.EnableTag(titleSel);
                }
                if (item.IsAlreadyContainFeatureWithId(LegacyFeatureId))
                    item.RemoveItemFeatureByID(LegacyFeatureId);
                if (item.itemFeatures == null) return;

                for (int i = item.itemFeatures.Count - 1; i >= 0; i--)
                {
                    ItemFeature f = item.itemFeatures[i];
                    if (f == null || f.identifier == null || !f.identifier.StartsWith(FeaturePrefix, StringComparison.Ordinal))
                        continue;
                    bool stillActive = false;
                    if (active != null)
                    {
                        for (int j = 0; j < active.Count; j++)
                        {
                            StoreEvent ev = active[j];
                            if (ev != null && f.identifier.StartsWith(FeaturePrefix + ev.identifier + "_", StringComparison.Ordinal))
                            {
                                stillActive = true;
                                break;
                            }
                        }
                    }
                    if (!stillActive) item.itemFeatures.RemoveAt(i);
                }
            });
        }

        // ================================================================ 对外查询（供 ArcRelease / 银狼使用）
        internal static ArcDiscs.Title CurrentTitle()
        {
            int day = Today();
            Schedule s = Load();
            if (day < 1 || s.WeeklyWeek != WeekOf(day) || string.IsNullOrEmpty(s.WeeklyTitle)) return null;
            return ArcDiscs.Find(s.WeeklyTitle);
        }

        internal static string CurrentTitleName() => CurrentTitle()?.Name ?? "";

        internal static string CurrentReleaseName()
        {
            ArcDiscs.Title t = CurrentTitle();
            return t == null ? "" : ArcMarketTexts.WeeklyNewsName(t.Name);
        }
        // ================================================================ ES3 无污染写盘剥离（卸载零蓝字）
        private static readonly FieldInfo EventMgrActiveField =
            typeof(StoreEventManager).GetField("activeEvents", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly MethodInfo ObjectMemberwiseClone =
            typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);

        internal static object FilterStoreEventManagerForEs3(object obj)
        {
            StoreEventManager mgr = obj as StoreEventManager;
            if (mgr == null || EventMgrActiveField == null || ObjectMemberwiseClone == null) return obj;

            StoreEventManager clean = (StoreEventManager)ObjectMemberwiseClone.Invoke(mgr, null);

            List<StoreEvent> active = EventMgrActiveField.GetValue(mgr) as List<StoreEvent>;
            List<StoreEvent> cleanActive = new List<StoreEvent>();
            if (active != null)
            {
                for (int i = 0; i < active.Count; i++)
                    if (active[i] == null || !IsArcEventId(active[i].identifier)) cleanActive.Add(active[i]);
            }
            EventMgrActiveField.SetValue(clean, cleanActive);

            List<StoreEvent> cleanFuture = new List<StoreEvent>();
            List<int> cleanDays = new List<int>();
            if (mgr.futurEvents != null && mgr.futurEventsDay != null)
            {
                int n = Math.Min(mgr.futurEvents.Count, mgr.futurEventsDay.Count);
                for (int i = 0; i < n; i++)
                {
                    StoreEvent ev = mgr.futurEvents[i];
                    if (ev == null || !IsArcEventId(ev.identifier))
                    {
                        cleanFuture.Add(ev);
                        cleanDays.Add(mgr.futurEventsDay[i]);
                    }
                }
            }
            clean.futurEvents = cleanFuture;
            clean.futurEventsDay = cleanDays;

            Dictionary<string, int> cleanCooldowns = new Dictionary<string, int>(StringComparer.Ordinal);
            if (mgr.eventTracker != null)
            {
                foreach (KeyValuePair<string, int> kv in mgr.eventTracker)
                    if (!IsArcEventId(kv.Key)) cleanCooldowns[kv.Key] = kv.Value;
            }
            clean.eventTracker = cleanCooldowns;
            return clean;
        }
    }

    // ================================================================ Harmony 补丁（0 Transpiler，已撤离 GameItem.IsTag 红线）
    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(ES3Type), "WriteProperties", new Type[] { typeof(object), typeof(ES3Writer) })]
    internal static class ArcMarketEs3ProjectionPatch
    {
        private static void Prefix(ref object __0)
        {
            if (!(__0 is StoreEventManager)) return;
            try { __0 = ArcMarket.FilterStoreEventManagerForEs3(__0); }
            catch (Exception e) { ArcLog.Error("market ES3 projection failed", e); }
        }
    }

    /// <summary>
    /// P2-3：ArcMarket 存档事务守卫 —— SaveGame 前备份 __arcade_market__ 快照，
    /// 原版 SaveGame 未运行或抛异常时恢复内存中的行情键；不等同于校验磁盘写入。
    /// </summary>
    [HarmonyPriority(Priority.Normal)]
    [HarmonyBefore("mod.freya_cornell")]
    [HarmonyPatch(typeof(PlayerStore), "SaveGame", new Type[0])]
    internal static class ArcMarketSaveTxPatch
    {
        internal sealed class MarketTx
        {
            internal bool HadKey;
            internal string OldValue;
            internal bool Committed;
            internal Dictionary<string, string> Names;
            internal ArcSilverWolf.SaveEntries Wolf;
        }

        // 重入深度计数：InitialSave() 内部调用 SaveGame()，防止内层 Prefix 覆写外层已摘除的电话/队列备份
        private static int _depth;

        private static void Prefix(PlayerStore __instance, out MarketTx __state)
        {
            _depth++;
            if (_depth > 1)
            {
                __state = null;
                return;
            }
            __state = new MarketTx
            {
                Names = __instance.itemDisplayNameCache,
                Wolf = new ArcSilverWolf.SaveEntries(__instance)
            };
            try
            {
                if (__state.Names != null)
                    __state.HadKey = __state.Names.TryGetValue(ArcMarket.StateKey, out __state.OldValue);
            }
            catch (Exception e) { ArcLog.Error("market SaveGame tx backup failed", e); }

            try { __state.Wolf.Detach(); }
            catch (Exception e) { ArcLog.Error("silver wolf SaveGame detach failed", e); }
        }

        private static void Postfix(bool __runOriginal, MarketTx __state)
        {
            if (__state != null && __runOriginal) __state.Committed = true;
        }

        private static Exception Finalizer(Exception __exception, MarketTx __state)
        {
            if (_depth > 0) _depth--;
            if (_depth > 0 || __state == null) return __exception;

            if (!__state.Committed || __exception != null)
            {
                try
                {
                    if (__state.Names != null)
                    {
                        if (__state.HadKey) __state.Names[ArcMarket.StateKey] = __state.OldValue;
                        else __state.Names.Remove(ArcMarket.StateKey);
                        ArcLog.Warn("market SaveGame aborted -> rolled back state snapshot");
                    }
                }
                catch (Exception e) { ArcLog.Error("market SaveGame tx rollback failed", e); }
            }

            try { __state.Wolf.Restore(); }
            catch (Exception e) { ArcLog.Error("silver wolf SaveGame restore failed", e); }

            return __exception;
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(StoreEventManager), "OnDayStart", new Type[0])]
    internal static class ArcMarketDayStartPatch
    {
        private static void Prefix(StoreEventManager __instance)
        {
            try { ArcMarket.RunDayBeforeCountdown(ArcMarket.Today(), __instance); }
            catch (Exception e) { ArcLog.Error("market OnDayStart prefix failed", e); }
        }

        private static void Postfix(StoreEventManager __instance)
        {
            try { ArcMarket.QueuePgaAfterCountdown(ArcMarket.Today(), __instance); }
            catch (Exception e) { ArcLog.Error("market OnDayStart postfix failed", e); }
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(StoreEventManager), "ActivateEvent", new Type[] { typeof(StoreEvent), typeof(bool), typeof(bool) })]
    internal static class ArcMarketActivatePatch
    {
        private static void Prefix(StoreEvent storeEvent)
        {
            try { ArcMarket.RevealPgaIfNeeded(storeEvent); }
            catch (Exception e) { ArcLog.Error("market ActivateEvent prefix failed", e); }
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(StoreEventManager), "HandleNewEventNormale", new Type[0])]
    internal static class ArcMarketNormalDrawPatch
    {
        private static void Postfix(StoreEventManager __instance)
        {
            try { ArcMarket.MaybeQueueGlut(__instance); }
            catch (Exception e) { ArcLog.Error("market HandleNewEventNormale postfix failed", e); }
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(StoreEventManager), "GetActiveEvents", new Type[0])]
    internal static class ArcMarketPaperOrderPatch
    {
        private static void Postfix(ref List<StoreEvent> __result)
        {
            try { __result = ArcMarket.OrderActiveForPaper(__result); }
            catch (Exception e) { ArcLog.Error("market GetActiveEvents postfix failed", e); }
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(StoreEventManager), "GetEventCounter", new Type[0])]
    internal static class ArcMarketEventCounterPatch
    {
        private static void Postfix(StoreEventManager __instance, ref int __result)
        {
            try { __result = ArcMarket.AdjustEventCounter(__instance, __result); }
            catch (Exception e) { ArcLog.Error("market GetEventCounter postfix failed", e); }
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(NegociationData), "IsNegociationDataAffectItem", new Type[] { typeof(GameItem) })]
    internal static class ArcMarketNegociationMatchPatch
    {
        private static void Postfix(NegociationData __instance, GameItem gameItem, ref bool __result)
        {
            if (__result || __instance == null || gameItem == null) return;
            if (!ArcMarket.IsArcSelector(__instance.itemType)) return;
            __result = ArcMarket.MatchSelector(__instance.itemType, gameItem);
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(ItemFeature), "CreateAndAddFeatureFromEvent", new Type[] { typeof(GameItem), typeof(StoreEvent) })]
    internal static class ArcMarketEventFeaturePatch
    {
        private static void Postfix(GameItem gameItem, StoreEvent storeEvent)
        {
            if (gameItem == null || storeEvent == null || !ArcMarket.IsArcEventId(storeEvent.identifier)) return;
            try { ArcMarket.AddMarketFeature(gameItem, storeEvent); }
            catch (Exception e) { ArcLog.Error("market event feature failed", e); }
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(StoreEvent), "GetEventPriceEffect", new Type[0])]
    internal static class ArcMarketPriceEffectPatch
    {
        private static bool Prefix(StoreEvent __instance, ref string __result)
        {
            if (__instance == null || !ArcMarket.IsArcEventId(__instance.identifier)) return true;
            try { __result = ArcMarket.PriceEffectText(__instance); return false; }
            catch (Exception e) { ArcLog.Error("market price effect failed", e); return true; }
        }
    }

    // ---- 黑市付费情报接线
    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(StoreClientListInformation), "HasAvailableInformation", new Type[0])]
    internal static class ArcIntelAvailablePatch
    {
        private static void Postfix(ref bool __result)
        {
            if (__result) return;
            try { __result = ArcIntel.HasSellableOffer(); }
            catch (Exception e) { ArcLog.Error("intel availability failed", e); }
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(StoreClientListInformation), "CreateShadyCustomer", new Type[0])]
    internal static class ArcIntelDressPatch
    {
        private static void Postfix(StoreClient __result)
        {
            try { ArcIntel.DressUp(__result); }
            catch (Exception e) { ArcLog.Error("intel dress up failed", e); }
        }
    }

    [HarmonyPriority(Priority.Normal)]
    [HarmonyPatch(typeof(NegociationUIManager), "OnOfferAcceptClick", new Type[0])]
    internal static class ArcIntelAcceptPatch
    {
        private static bool Prefix(NegociationUIManager __instance)
        {
            try { return !ArcIntel.TakeOver(__instance); }
            catch (Exception e) { ArcLog.Error("intel takeover failed", e); return true; }
        }
    }
}
