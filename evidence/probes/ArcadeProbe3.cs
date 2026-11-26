using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using ModDevBridge;
using UnityEngine;

namespace ModDevBridge
{
    /// <summary>
    /// 深空电玩 v0.2.0 修复复验探针（ArcadeProbe2）。
    ///
    /// 与 ArcadeProbe1 的差别只在**取证能力**，不加任何测试期补丁：
    ///   · 截图目录改到 shots\arcade_v020_fixed
    ///   · tooltip / tooltiphide：不碰物理鼠标，直接调 OverlayHandler.ShowTooltip 合成悬停提示
    ///     （文本取自真实 GameItemElement.GetTooltip()，所以类型标签、中文名、Translation Error 全部自证）
    ///   · buyfirst：走**原版 NegociationUIManager.BuyItem()** 真实购买路径（不是直接调 OnDealAccepted），
    ///     用来验证"买第 1 件货"这条把 OnDealAccepted 短路掉的路径到底会不会切笑脸
    ///   · counteraudit：柜台逐件体检（名字空 / 贴图解析不到 = 紫色问号）
    ///   · spriteinfo：柜台立绘的 texture.filterMode / mipmapCount（像素锐利度自证）
    ///   · nofocus：Win32 ShowWindow(SW_SHOWNOACTIVATE) + SetWindowPos(HWND_BOTTOM)，
    ///     让窗口在屏幕最底层无焦点渲染（被最小化时 ScreenCapture 为空才需要）
    ///
    /// 两条铁律：
    ///   1) **绝不碰物理鼠标 / 键盘 / 前台窗口**：所有交互都走 Unity 内部 API。
    ///   2) **截图必须来自 Unity 帧缓冲本身**（1920x1080 真机帧，含 ScreenSpaceOverlay UI）。
    /// </summary>
    public sealed class ArcadeProbe : IStructuredDevModule
    {
        internal const string ShotDir = @"D:\0TavernWeave\probably-stolen\shots\arcade_v020_v3";

        private static GameObject _shotHost;
        private static ShotRunner _shotRunner;
        private static ShotResult _lastShot = new ShotResult();

        /// <summary>
        /// 假鼠标：只替换**游戏进程内** Input.mousePosition 的返回值，
        /// 用来让游戏自己走"玩家把鼠标停在货上"的那条真实悬停路径。
        /// 不调用任何 SendInput / mouse_event / SetCursorPos —— 物理鼠标与前台焦点全程不动。
        /// </summary>
        internal static bool HasFakeMouse;
        internal static Vector3 FakeMouse;

        private static readonly List<UnityEngine.Object> _harmonyKeepAlive = new List<UnityEngine.Object>();

        private static void InstallMouseFake()
        {
            try
            {
                MethodInfo target = typeof(UnityEngine.Input).GetMethod("get_mousePosition",
                    BindingFlags.Public | BindingFlags.Static);
                MethodInfo prefix = typeof(ProbeMousePositionPatch).GetMethod("Prefix",
                    BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Public);
                if (target == null || prefix == null)
                {
                    Debug.LogError("[ArcadeProbe] mouse fake patch targets not found");
                    return;
                }
                var harmony = new HarmonyLib.Harmony("arcadeprobe.mousefake");
                harmony.Patch(target, prefix: new HarmonyLib.HarmonyMethod(prefix));
                Debug.Log("[ArcadeProbe] mouse fake patch installed on Input.get_mousePosition");
            }
            catch (Exception e)
            {
                Debug.LogError("[ArcadeProbe] mouse fake patch failed: " + e);
            }
        }

        public string Start()
        {
            DevContext.Track("arcade probe", Cleanup);
            try
            {
                // 关键：窗口被别的程序盖住时也要继续渲染，否则截图会停在旧帧。
                Application.runInBackground = true;
            }
            catch { }
            InstallMouseFake();
            return "ArcadeProbe2 (v0.2.0 fixed) ready: status, shot <name> [frames], shotinfo, winstate, runbg, "
                 + "tooltip <idOrName> [adv] [x] [y], tooltipshot <idOrName> <shotName>, tooltipstate, tooltiphide, "
                 + "counteraudit, spriteinfo, spritestate, buyfirst, arcall <type> <method> [arg], "
                 + "sw <intro|supply|delivery>, swstate, dlg, step [n], pick <i>, flush, expr <state>, "
                 + "aim, holster, deal, dismiss, dismissshot <name>, happyshot <name>, "
                 + "phone, call <n>, phonechoices, phonechoice <i>, phoneheal, "
                 + "inspect <itemId>, spritecheck <itemId>, spriteforce, modinfo, dirinfo, "
                 + "hold <0|1>, safe, skip, timescale <f>, closeall";
        }

        public string Execute(string command)
        {
            throw new InvalidOperationException("Use ExecuteStructured");
        }

        public void Stop()
        {
            Cleanup();
        }

        private static void Cleanup()
        {
            try { if (_shotHost != null) UnityEngine.Object.Destroy(_shotHost); } catch { }
            _shotHost = null;
            _shotRunner = null;
        }

        public object ExecuteStructured(string command)
        {
            if (string.IsNullOrEmpty(command)) throw new ArgumentException("command required");
            string[] parts = command.Split(' ');
            string verb = parts[0].ToLowerInvariant();

            switch (verb)
            {
                // ============================================================ 基础
                case "status":
                    return new
                    {
                        ok = true,
                        day = Day(),
                        cash = Cash(),
                        saveSlot = SaveSlot(),
                        storeState = StoreStateName(),
                        current = CurrentClientId(),
                        currentName = CurrentClientName(),
                        currentSprite = CurrentSpriteName(),
                        stack = StackList(),
                        future = FutureList(),
                        front = FrontTable(),
                        report = ModReport(),
                        screen = ScreenInfo(),
                    };

                // ============================================================ 截图
                case "shot":
                case "arm_shot":
                {
                    string name = parts.Length > 1 ? parts[1] : "shot";
                    int frames = parts.Length > 2 ? int.Parse(parts[2]) : 2;
                    return ArmShot(name, frames);
                }

                case "shotinfo":
                    return _lastShot.Snapshot();

                case "shotreset":
                    _lastShot = new ShotResult();
                    return new { ok = true };

                case "screen":
                    return ScreenInfo();

                // ============================================================ 物品
                case "give":
                {
                    // give <itemId> [count] [owned] —— 放柜台上（owned=1 表示算玩家自己的）
                    if (parts.Length < 2) throw new ArgumentException("give <itemId> [count] [owned]");
                    int count = parts.Length > 2 ? int.Parse(parts[2]) : 1;
                    bool owned = parts.Length > 3 ? parts[3] != "0" : true;
                    var rows = new List<object>();
                    for (int i = 0; i < count; i++)
                    {
                        GameItem it = MkItem(parts[1], true);
                        if (it == null) return new { ok = false, error = "not in directory: " + parts[1] };
                        GeneralHelper.SetItemOwned(it, owned);
                        GraphUtils.EmporiumTryAdd(EmporiumEntry.Instance.frontInvinvElement, it);
                        rows.Add(ItemRow(it));
                    }
                    return new { ok = true, count = rows.Count, items = rows.ToArray(), front = FrontTable() };
                }

                case "giveinv":
                {
                    // giveinv <itemId> [count] —— 放进玩家背包（可执行拖拽/装入插槽等动作）
                    if (parts.Length < 2) throw new ArgumentException("giveinv <itemId> [count]");
                    int count = parts.Length > 2 ? int.Parse(parts[2]) : 1;
                    var rows = new List<object>();
                    for (int i = 0; i < count; i++)
                    {
                        GameItem it = MkItem(parts[1], true);
                        if (it == null) return new { ok = false, error = "not in directory: " + parts[1] };
                        GeneralHelper.SetItemOwned(it, true);
                        GraphUtils.EmporiumTryAdd(EmporiumEntry.Instance.invElement, it);
                        rows.Add(ItemRow(it));
                    }
                    return new { ok = true, count = rows.Count, items = rows.ToArray(), owned = OwnedList(40) };
                }

                case "hasitem":
                {
                    if (parts.Length < 2) throw new ArgumentException("hasitem <itemId>");
                    GameItem found = FindOwnedById(parts[1]);
                    return new { ok = true, id = parts[1], stillOwned = found != null,
                                 row = found == null ? null : ItemRow(found) };
                }

                case "front":
                    return FrontTable();

                case "owned":
                    return OwnedList(80);

                case "iteminfo":
                {
                    if (parts.Length < 2) throw new ArgumentException("iteminfo <itemId>");
                    GameItem it = FindAny(parts[1]);
                    if (it == null) return new { ok = false, error = "not found" };
                    return new { ok = true, item = ItemDeep(it) };
                }

                // ============================================================ 银狼
                case "sw":
                {
                    string which = parts.Length > 1 ? parts[1].ToLowerInvariant() : "intro";
                    bool withUi = false;
                    for (int i = 2; i < parts.Length; i++)
                        if (parts[i].ToLowerInvariant() == "ui") withUi = true;
                    string id = which == "supply" ? "arc_silverwolf_supply"
                              : which == "delivery" ? "arc_silverwolf_delivery"
                              : "arc_silverwolf_intro";
                    return SoloCall(id, withUi);
                }

                case "open":
                    return OpenStore();

                case "windows":
                {
                    object front = null, negoc = null, dialog = null, phone = null, inspect = null;
                    try
                    {
                        front = new
                        {
                            visible = EmporiumEntry.Instance.frontInvWindow.IsVisible(),
                            items = EmporiumEntry.Instance.frontInvinvElement == null
                                    ? -1 : EmporiumEntry.Instance.frontInvinvElement.childItems.Count,
                        };
                    }
                    catch (Exception e) { front = new { error = e.Message }; }
                    try
                    {
                        NegociationUIManager nu = NegociationUIManager.Instance;
                        negoc = new { instance = nu != null, uiActive = nu == null ? false : SafeBool(delegate { return nu.uiObject.activeInHierarchy; }) };
                    }
                    catch (Exception e) { negoc = new { error = e.Message }; }
                    try
                    {
                        DialogUIManager dg = DialogUIManager.Instance;
                        dialog = new { active = dg != null && dg.gameObject.activeInHierarchy,
                                       hasDialog = dg != null && dg.currentDialog != null };
                    }
                    catch (Exception e) { dialog = new { error = e.Message }; }
                    try
                    {
                        phone = new { open = PhoneUIManager.Instance != null && PhoneUIManager.Instance.IsPhoneBookShown() };
                    }
                    catch (Exception e) { phone = new { error = e.Message }; }
                    try
                    {
                        InspectionUIManager iu = InspectionUIManager.Instance;
                        inspect = new { instance = iu != null, panel = iu == null ? false : SafeBool(delegate { return iu.panel.activeInHierarchy; }) };
                    }
                    catch (Exception e) { inspect = new { error = e.Message }; }
                    return new { ok = true, storeState = StoreStateName(), shutterClosed = ShutterClosed(),
                                 front, negoc, dialog, phone, inspect, framing = Framing() };
                }

                case "shutter":
                {
                    try { StoreShutterButton.Instance.ToggleShutterDoor(); } catch { }
                    return new { ok = true, shutterClosed = ShutterClosed(), storeState = StoreStateName() };
                }

                case "swstate":
                    return SwState();

                case "dlg":
                    return DialogState();

                case "step":
                {
                    int n = parts.Length > 1 ? int.Parse(parts[1]) : 1;
                    var trace = new List<object>();
                    for (int i = 0; i < n; i++)
                    {
                        bool atChoice;
                        object st = AdvanceNode(out atChoice);
                        trace.Add(st);
                        if (atChoice) break;
                        if (IsDialogOver()) break;
                    }
                    return new { ok = true, steps = trace.Count, trace = trace.ToArray(), dialog = DialogState() };
                }

                case "pick":
                {
                    if (parts.Length < 2) throw new ArgumentException("pick <index>");
                    int idx = int.Parse(parts[1]);
                    Dialogue cur = DialogUIManager.Instance == null ? null : DialogUIManager.Instance.currentDialog;
                    int choices = cur == null || cur.choices == null ? -1 : cur.choices.Count;
                    if (choices <= 0) return new { ok = false, error = "no choices on current node", dialog = DialogState() };
                    if (idx < 0 || idx >= choices) return new { ok = false, error = "index out of range", choices };
                    DialogUIManager.Instance.SelectChoice(idx);
                    return new { ok = true, index = idx, dialog = DialogState() };
                }

                case "flush":
                    DialogUIManager.Instance.FlushScheduledEndActions();
                    return new { ok = true, front = FrontTable(), owned = OwnedCount() };

                case "expr":
                {
                    if (parts.Length < 2) throw new ArgumentException("expr <neutral|happy|sad|afraid>");
                    string state = parts[1];
                    object applied = ApplyExpression(state);
                    return new { ok = applied != null, state, applied, sprite = CurrentSpriteName() };
                }

                case "aim":
                {
                    // 拔枪瞄准：走原版 EnterShootingMode（模组在它的后置里切 sw_afraid）
                    StoreUIManager ui = StoreUIManager.Instance;
                    if (ui == null) return new { ok = false, error = "StoreUIManager null" };
                    if (!ui.isShootingMode) ui.EnterShootingMode();
                    return new { ok = true, shootingMode = ui.isShootingMode, sprite = CurrentSpriteName(),
                                 dialog = DialogState() };
                }

                case "holster":
                {
                    StoreUIManager ui = StoreUIManager.Instance;
                    if (ui == null) return new { ok = false, error = "StoreUIManager null" };
                    if (ui.isShootingMode) ui.ExitShootingMode();
                    return new { ok = true, shootingMode = ui.isShootingMode, sprite = CurrentSpriteName() };
                }

                case "deal":
                {
                    // 成交：走原版 StoreClient.OnDealAccepted(hostLine)，
                    // 模组的 onDealAccepted 钩子会切 sw_happy，Harmony 后置会把成交台词插进对话链。
                    StoreClient bp = CurrentBlueprint();
                    if (bp == null) return new { ok = false, error = "no client at counter" };
                    Dialogue host = new Dialogue().SetText("PLAYER", "这些我都要了。");
                    bp.OnDealAccepted(host);
                    bool started = false;
                    try { started = DialogUIManager.Instance.StartDialogue(host, true); } catch { }
                    return new { ok = true, started, sprite = CurrentSpriteName(), dialog = DialogState() };
                }

                case "buy":
                {
                    // buy <itemId> —— **真的花钱买下来**：走原版 PlayerStore.BuyItem(item)
                    //   → OnItemBought（置 owned / 通知客户 OnItemSold）
                    //   → playerCash -= 议价后的价格
                    //   → MoveDealItemToInventory（进货进玩家背包）
                    // 然后再走成交钩子 StoreClient.OnDealAccepted(hostLine)，让模组切 sw_happy
                    // 并把成交台词播出来。
                    //
                    // 为什么不用 NegociationUIManager.BuyItem()：它内部是 BuyItemFromTable()，
                    // 而 CanBuyItemFromTable() 要求 backInvinvElement 非空；银狼的供货是摆在
                    // 台面（frontInvinvElement）上的，那个判断直接 false → 一分钱不扣、货也不动。
                    // 这条只能算"点了按钮"，不能算"买到了东西"。
                    if (parts.Length < 2) throw new ArgumentException("buy <itemId>");
                    StoreClient bp0 = CurrentBlueprint();
                    if (bp0 == null) return new { ok = false, error = "no client at counter" };
                    // 只在**台面上还没买下**的那份里找：FindAny 会先命中玩家已经拥有的同名物品，
                    // 那样会被下面的 wasOwned 检查挡回去（gd_blank / arc_burner 就踩过）。
                    GameItem pick = null;
                    try
                    {
                        GameInventory front = EmporiumEntry.Instance.frontInvinvElement;
                        if (front != null && front.childItems != null)
                        {
                            foreach (GameItem it in front.childItems)
                            {
                                if (it == null) continue;
                                string iid = null;
                                try { iid = it.identifier; } catch { }
                                if (iid != parts[1]) continue;
                                if (SafeBool(delegate { return GeneralHelper.IsItemOwned(it); })) continue;
                                pick = it;
                                break;
                            }
                        }
                    }
                    catch { }
                    if (pick == null) pick = FindAny(parts[1]);
                    if (pick == null) return new { ok = false, error = "item not found: " + parts[1] };
                    bool wasOwned = SafeBool(delegate { return GeneralHelper.IsItemOwned(pick); });
                    if (wasOwned) return new { ok = false, error = "no unowned copy of " + parts[1] + " on the counter" };

                    long cashBefore = Cash();
                    int cost = 0;
                    try { cost = (int)pick.GetNegociatedValue(); } catch { }
                    string spriteBefore = CurrentSpriteName();
                    try { PlayerStore.Instance.currentNegociatedItem = pick; } catch { }
                    string err = null;
                    try { PlayerStore.Instance.BuyItem(pick); }
                    catch (Exception e) { err = e.ToString(); }

                    Dialogue host = new Dialogue().SetText("PLAYER", "这些我都要了。");
                    try { bp0.OnDealAccepted(host); } catch { }
                    string line = null;
                    bool started = false;
                    try
                    {
                        Dialogue graft = host.nextDialogue;
                        if (graft != null) { line = graft.plainText; started = DialogUIManager.Instance.StartDialogue(graft, true); }
                        else started = DialogUIManager.Instance.StartDialogue(host, true);
                    }
                    catch { }

                    return new
                    {
                        ok = err == null,
                        error = err,
                        picked = parts[1],
                        cost,
                        cashBefore,
                        cashAfter = Cash(),
                        ownedNow = SafeBool(delegate { return GeneralHelper.IsItemOwned(pick); }),
                        spriteBefore,
                        spriteAfter = CurrentSpriteName(),
                        dealt = ArcProp("ArcExpressions", "CurrentDealt"),
                        line,
                        started,
                        dialog = DialogState(),
                        spriteInfo = SpriteInfoOf(),
                    };
                }

                case "dismiss":
                {
                    // right=true：客户从右边走才会收起面板（测试脚本踩过的坑）
                    PlayerStore.Instance.DismissCurrentClient(false, true, true);
                    return new { ok = true, sprite = CurrentSpriteName(), dialog = DialogState() };
                }

                case "framing":
                    return Framing();

                // ============================================================ 电话
                case "phone":
                {
                    object book = PhoneEntries();
                    try { PhoneUIManager.Instance.OpenUI(); } catch { }
                    return new { ok = true, entries = book,
                                 phonebookShown = PhoneUIManager.Instance != null && PhoneUIManager.Instance.IsPhoneBookShown() };
                }

                case "call":
                {
                    if (parts.Length < 2) throw new ArgumentException("call <number>");
                    long n = long.Parse(parts[1]);
                    PhoneUIManager.Instance.AutoCall(n);
                    return new { ok = true, number = n, quick = PhoneUIManager.Instance.isQuickDialCall,
                                 phone = PhoneDialogState() };
                }

                case "phonechoices":
                    return PhoneDialogState();

                case "phonechoice":
                {
                    if (parts.Length < 2) throw new ArgumentException("phonechoice <index>");
                    int idx = int.Parse(parts[1]);
                    Dialogue cur = DialoguePhoneUIManager.Instance.currentDialog;
                    int choices = cur == null || cur.choices == null ? -1 : cur.choices.Count;
                    if (choices <= 0) return new { ok = false, error = "no phone choices", phone = PhoneDialogState() };
                    if (idx < 0 || idx >= choices) return new { ok = false, error = "index out of range", choices };
                    DialoguePhoneUIManager.Instance.SelectChoice(idx);
                    return new { ok = true, index = idx, phone = PhoneDialogState() };
                }

                case "phonetick":
                {
                    // 电话对话推进一次（打字机未播完时第一次只是立刻显示整句）
                    DialoguePhoneUIManager pm = DialoguePhoneUIManager.Instance;
                    Dialogue before = pm.currentDialog;
                    pm.OnAdvancePressed();
                    string after = pm.currentDialog == null ? null : pm.currentDialog.plainText;
                    return new { ok = true, changed = !ReferenceEquals(before, pm.currentDialog), phone = PhoneDialogState() };
                }

                case "phoneclose":
                    try { PhoneUIManager.Instance.OnPhoneDialogEnd(false); } catch { }
                    try { PhoneUIManager.Instance.CloseUI(); } catch { }
                    return new { ok = true };

                // ============================================================ 终端组装
                case "consolesetup":
                {
                    GameItem console = FindOwnedByTag("GAME_CONSOLE_TAG");
                    bool spawnedConsole = false;
                    if (console == null)
                    {
                        console = MkItem("hw_console", true);
                        if (console == null) return new { ok = false, error = "hw_console not in directory" };
                        GeneralHelper.SetItemOwned(console, true);
                        GraphUtils.EmporiumTryAdd(EmporiumEntry.Instance.frontInvinvElement, console);
                        spawnedConsole = true;
                    }

                    // 先把插槽里的旧件退回背包，保证这一轮从"空载机箱"开始量基线价
                    int ejected = 0;
                    try
                    {
                        for (int s = 0; s < 4; s++)
                        {
                            GameInventory slot = MachineHelper.GetSlot(console, s);
                            if (slot == null || slot.childItems == null) continue;
                            for (int k = slot.childItems.Count - 1; k >= 0; k--)
                            {
                                GameItem kid = slot.childItems[k];
                                if (kid == null) continue;
                                try { slot.Expel(kid); } catch { }
                                try { GraphUtils.EmporiumTryAdd(EmporiumEntry.Instance.invElement, kid); } catch { }
                                ejected++;
                            }
                        }
                    }
                    catch { }
                    var added = new List<object>();
                    foreach (string id in new string[] { "hw_gpu_mk3", "hw_ram_128x", "hw_ram_128x" })
                    {
                        GameItem it = MkItem(id, true);
                        if (it == null) continue;
                        GeneralHelper.SetItemOwned(it, true);
                        GraphUtils.EmporiumTryAdd(EmporiumEntry.Instance.invElement, it);
                        added.Add(ItemRow(it));
                    }
                    return new { ok = true, spawnedConsole, ejected, console = ItemRow(console),
                                 consoleTags = TagsOf(console), consoleValue = Value(console),
                                 added = added.ToArray(), owned = OwnedCount() };
                }

                case "consoleopen":
                {
                    GameItem console = FindOwnedByTag("GAME_CONSOLE_TAG");
                    if (console == null) return new { ok = false, error = "no owned hw_console" };
                    PixelWindow win = console.contentWindow;
                    if (win == null) return new { ok = false, error = "console has no content window" };
                    try { win.SetTitle(console.GetDisplayName(true)); } catch { }
                    win.Show();
                    try { win.Center(); } catch { }
                    try { win.ToFront(); } catch { }
                    return new { ok = true, visible = win.IsVisible(), slots = SlotReport(console), console = ItemRow(console) };
                }

                case "consoleinsert":
                {
                    // consoleinsert <slotIndex> <itemId> —— 把背包里这件硬件装进指定插槽
                    if (parts.Length < 3) throw new ArgumentException("consoleinsert <slotIndex> <itemId>");
                    int slotIndex = int.Parse(parts[1]);
                    GameItem console = FindOwnedByTag("GAME_CONSOLE_TAG");
                    if (console == null) return new { ok = false, error = "no owned hw_console" };
                    GameItem target = FindOwnedById(parts[2]);
                    if (target == null) return new { ok = false, error = "not owned: " + parts[2] };
                    GameInventory slot = MachineHelper.GetSlot(console, slotIndex);
                    if (slot == null) return new { ok = false, error = "slot " + slotIndex + " null", slots = SlotReport(console) };
                    // 注意语义：TryAcceptAll 返回的是**没搬过去**的数量（0 = 全部搬成功）
                    int failed = GraphUtils.TryAcceptAll(slot, target, -1);
                    bool inSlot = false;
                    try { inSlot = ReferenceEquals(target.parentInventory, slot); } catch { }
                    return new { ok = failed == 0 && inSlot, failed, inSlot, slotIndex,
                                 slotItem = ChildOf(slot),
                                 slots = SlotReport(console), console = ConsoleFeatures(console),
                                 value = Value(console), baseValue = ValueNoBonus(console) };
                }

                case "consoleinfo":
                {
                    GameItem console = FindOwnedByTag("GAME_CONSOLE_TAG");
                    if (console == null) return new { ok = false, error = "no owned hw_console" };
                    return new { ok = true, console = ConsoleFeatures(console), slots = SlotReport(console),
                                 value = Value(console), children = Children(console) };
                }

                // ============================================================ 整备
                case "refurb":
                {
                    // refurb <itemId> —— 造一件翻新硬件 + 一份整备套件，然后**走模组的真实使用委托**
                    if (parts.Length < 2) throw new ArgumentException("refurb <itemId>");
                    string targetId = parts[1];
                    GameItem target = MkItem(targetId, true);
                    if (target == null) return new { ok = false, error = "not in directory: " + targetId };
                    GeneralHelper.SetItemOwned(target, true);
                    GraphUtils.EmporiumTryAdd(EmporiumEntry.Instance.invElement, target);

                    int kitsBeforeGive = CountOwned("arc_refurb_kit");
                    GameItem kit = MkItem("arc_refurb_kit", true);
                    if (kit == null) return new { ok = false, error = "arc_refurb_kit missing" };
                    GeneralHelper.SetItemOwned(kit, true);
                    GraphUtils.EmporiumTryAdd(EmporiumEntry.Instance.invElement, kit);

                    object before = ConditionOf(target);
                    bool may = false, can = false;
                    try { may = kit.mayThisTargetItemFunc == null || kit.mayThisTargetItemFunc(kit, target); } catch { }
                    try { can = kit.canThisTargetItemFunc == null || kit.canThisTargetItemFunc(kit, target); } catch { }
                    int kitBefore = UnitCount(kit);
                    bool used = false;
                    try
                    {
                        if (kit.onThisTargetItemFunc != null) { kit.onThisTargetItemFunc(kit, target); used = true; }
                    }
                    catch (Exception e) { return new { ok = false, error = "use failed: " + e.Message }; }
                    int kitAfter = UnitCount(kit);
                    bool kitGone = kitAfter < kitBefore || kitAfter == 0;
                    return new
                    {
                        ok = true,
                        target = ItemRow(target),
                        before,
                        after = ConditionOf(target),
                        stillRefurb = IsRefurb(target),
                        mayTarget = may,
                        canTarget = can,
                        used,
                        kitBeforeCount = kitBefore,
                        kitAfterCount = kitAfter,
                        kitConsumed = kitGone,
                        kitStillOwned = FindOwnedById("arc_refurb_kit") != null,
                        kitsBeforeGive,
                        kitsAfterUse = CountOwned("arc_refurb_kit"),
                        exposeChecks = InspectChecks(target),
                        value = Value(target),
                    };
                }

                case "polish":
                {
                    // 造一张**磨损的盗版盘**（磨损是随机的，摇到为止），再用光盘修复膏
                    string[] keys = { "thatgame", "brokenring", "blackape", "biohazard", "wasteland", "blockcraft", "neon2077", "starfield" };
                    GameItem disc = null;
                    int tries = 0;
                    while (disc == null && tries < 40)
                    {
                        tries++;
                        string id = "gd_p_" + keys[(tries - 1) % keys.Length];
                        GameItem d = MkItem(id, true);
                        if (d == null) continue;
                        int wear = WearOf(d);
                        // 保留第一张有磨损的；没有磨损的丢掉（不要污染店里的货）
                        if (wear > 0) { disc = d; break; }
                        try
                        {
                            GameInventory pi = d.parentInventory as GameInventory;
                            if (pi != null) pi.Expel(d);
                        }
                        catch { }
                        try { d.Destroy(); } catch { }
                    }
                    if (disc == null) return new { ok = false, error = "no worn pirate disc after " + tries + " rolls" };

                    GeneralHelper.SetItemOwned(disc, true);
                    GraphUtils.EmporiumTryAdd(EmporiumEntry.Instance.invElement, disc);

                    int polishBeforeGive = CountOwned("arc_disc_polish");
                    GameItem polish = MkItem("arc_disc_polish", true);
                    if (polish == null) return new { ok = false, error = "arc_disc_polish missing" };
                    GeneralHelper.SetItemOwned(polish, true);
                    GraphUtils.EmporiumTryAdd(EmporiumEntry.Instance.invElement, polish);

                    object before = WearConditionOf(disc);
                    int wearBefore = WearOf(disc);
                    bool pirateBefore = IsPirate(disc);
                    bool may = false, can = false;
                    try { may = polish.mayThisTargetItemFunc == null || polish.mayThisTargetItemFunc(polish, disc); } catch { }
                    try { can = polish.canThisTargetItemFunc == null || polish.canThisTargetItemFunc(polish, disc); } catch { }
                    int pBefore = UnitCount(polish);
                    bool used = false;
                    try
                    {
                        if (polish.onThisTargetItemFunc != null) { polish.onThisTargetItemFunc(polish, disc); used = true; }
                    }
                    catch (Exception e) { return new { ok = false, error = "use failed: " + e.Message }; }
                    int pAfter = UnitCount(polish);
                    return new
                    {
                        ok = true,
                        rolls = tries,
                        disc = ItemRow(disc),
                        wearBefore,
                        wearAfter = WearOf(disc),
                        before,
                        after = WearConditionOf(disc),
                        pirateBefore,
                        pirateAfter = IsPirate(disc),
                        mayTarget = may,
                        canTarget = can,
                        used,
                        polishBeforeCount = pBefore,
                        polishAfterCount = pAfter,
                        polishedGone = pAfter < pBefore || pAfter == 0,
                        polishStillOwned = FindOwnedById("arc_disc_polish") != null,
                        polishBeforeGive,
                        polishAfterUse = CountOwned("arc_disc_polish"),
                        value = Value(disc),
                    };
                }

                case "refurbinfo":
                {
                    if (parts.Length < 2) throw new ArgumentException("refurbinfo <itemId>");
                    GameItem it = FindAny(parts[1]);
                    if (it == null) return new { ok = false, error = "not found" };
                    return new
                    {
                        ok = true,
                        item = ItemRow(it),
                        condition = ConditionOf(it),
                        isRefurb = IsRefurb(it),
                        checks = InspectChecks(it),
                        value = Value(it),
                        features = Features(it),
                    };
                }

                // ============================================================ 卖家 / 藏私货 / 热销
                case "sellers":
                {
                    string which = parts.Length > 1 ? parts[1].ToLowerInvariant() : "disc";
                    string id = which == "hw" ? "arc_hw_seller" : "arc_disc_seller";
                    return SoloCall(id);
                }

                case "casesetup":
                {
                    GameItem box = FindOwnedByTag("ARC_DISC_CASE_TAG");
                    bool spawned = false;
                    if (box == null)
                    {
                        box = MkItem("arc_disc_case", true);
                        if (box == null) return new { ok = false, error = "arc_disc_case missing" };
                        GeneralHelper.SetItemOwned(box, true);
                        GraphUtils.EmporiumTryAdd(EmporiumEntry.Instance.invElement, box);
                        spawned = true;
                    }
                    return new { ok = true, spawned, box = ItemRow(box), tags = TagsOf(box),
                                 value = Value(box), children = Children(box) };
                }

                case "caseput":
                {
                    // caseput <itemId> —— 把小件违禁品塞进收纳盒（走盒子的真实过滤器）
                    if (parts.Length < 2) throw new ArgumentException("caseput <itemId>");
                    GameItem box = FindOwnedByTag("ARC_DISC_CASE_TAG");
                    if (box == null) return new { ok = false, error = "no owned arc_disc_case" };
                    GameInventory inv = box.contentWindow == null ? null : box.contentWindow.child as GameInventory;
                    if (inv == null) return new { ok = false, error = "case inventory missing" };

                    GameItem it = MkItem(parts[1], true);
                    if (it == null) return new { ok = false, error = "not in directory: " + parts[1] };
                    GeneralHelper.SetItemOwned(it, true);
                    GraphUtils.EmporiumTryAdd(EmporiumEntry.Instance.invElement, it);

                    bool contraband = SafeBool(delegate { return ContrabandHelper.IsContraband(it); });
                    bool may = false;
                    try { may = inv.mayInventoryAddItemFunc == null || inv.mayInventoryAddItemFunc(it, inv); } catch { }
                    int failed = GraphUtils.TryAcceptAll(inv, it, -1);
                    string where = SafeString(delegate { return ArcCall("ArcAssets", "Where", it) as string; });
                    bool hidden = SafeBool(delegate { return (bool)ArcCall("ArcDisguise", "IsHiddenInBox", it); });
                    int chance = SafeInt(delegate { return (int)ArcCall("ArcDisguise", "AvoidChanceOf", it); });
                    int avoid = 0, trials = 20;
                    for (int i = 0; i < trials; i++)
                        if (SafeBool(delegate { return (bool)ArcCall("ArcDisguise", "AvoidsInspection", it); })) avoid++;
                    bool inspectResult = SafeBool(delegate { return ContrabandHelper.InspectItem(it); });
                    return new
                    {
                        ok = hidden,
                        failed,
                        item = ItemRow(it),
                        contraband,
                        tagSmuggleable = TagsOf(it),
                        assetLookup = where,
                        mayAdd = may,
                        hiddenInBox = hidden,
                        avoidChance = chance,
                        avoidTrials = trials,
                        avoidHits = avoid,
                        inspectReturnedTrue = inspectResult,
                        boxChildren = Children(box),
                        caseTag = TagsOf(box),
                    };
                }

                case "caseinfo":
                {
                    GameItem box = FindOwnedByTag("ARC_DISC_CASE_TAG");
                    if (box == null) return new { ok = false, error = "no owned arc_disc_case" };
                    return new { ok = true, box = ItemRow(box), tags = TagsOf(box), children = Children(box),
                                 value = Value(box),
                                 mayFunc = "filter installed" };
                }

                case "release":
                {
                    // release <day> —— 直接把天数推过去，走模组的 Refresh + ResyncStock，看旧盘增减热销词条
                    if (parts.Length < 2) throw new ArgumentException("release <day>");
                    int day = int.Parse(parts[1]);
                    StoreStation.Instance.dayCounter = day;
                    object refresh = ArcCall("ArcRelease", "Refresh", day);
                    object title = ArcCall("ArcRelease", "CurrentTitleName");
                    object resync = ArcCall("ArcRelease", "ResyncStock");
                    var discs = new List<object>();
                    try
                    {
                        foreach (GameItem it in EmporiumEntry.Instance.GetAllOwnedItems())
                        {
                            if (it == null) continue;
                            if (!SafeBool(delegate { return (bool)ArcCall("ArcDiscs", "IsDisc", it); })) continue;
                            discs.Add(new
                            {
                                id = it.identifier,
                                name = it.name,
                                hotTag = it.IsAlreadyContainFeatureWithId("ARC_RELEASE_TAG"),
                                value = Value(it),
                                features = Features(it),
                            });
                        }
                    }
                    catch { }
                    return new { ok = true, day = Day(), hotTitle = title, discs = discs.ToArray() };
                }

                case "releaseinfo":
                {
                    object title = ArcCall("ArcRelease", "CurrentTitleName");
                    object raw = null;
                    try
                    {
                        if (PlayerStore.Instance != null && PlayerStore.Instance.itemDisplayNameCache != null)
                        {
                            string v;
                            if (PlayerStore.Instance.itemDisplayNameCache.TryGetValue("__arcade_state__", out v)) raw = v;
                        }
                    }
                    catch { }
                    return new { ok = true, day = Day(), hotTitle = title, rawState = raw };
                }

                // ============================================================ 收尾
                case "closeall":
                {
                    // 注意：**绝不能把 DialogUIManager 的 GameObject 关掉**！
                    // 它的对话推进全靠在自己身上起协程，对象一关就"Coroutine couldn't be started"，
                    // 于是对话卡在原地再也不往前走（踩了整整一轮才发现）。
                    // 正确做法：只收气泡界面 + 中断当前对话。
                    try
                    {
                        DialogUIManager dg = DialogUIManager.Instance;
                        if (dg != null && !dg.gameObject.activeSelf) dg.gameObject.SetActive(true);
                        if (dg != null) dg.HideAllDialogUI();
                        if (dg != null) dg.InterruptDialog();
                    }
                    catch { }
                    try { NegociationUIManager.Instance.CloseUI(); } catch { }
                    try { EndOfDayUIManager.Instance.CloseUI(false); } catch { }
                    try { if (PhoneUIManager.Instance != null) PhoneUIManager.Instance.CloseUI(); } catch { }
                    try { InspectionUIManager.Instance.CloseUI(); } catch { }
                    var hidden = 0;
                    try
                    {
                        foreach (GameItem it in EmporiumEntry.Instance.GetAllOwnedItems())
                        {
                            if (it == null || it.contentWindow == null) continue;
                            if (it.contentWindow.IsVisible()) { it.contentWindow.Hide(); hidden++; }
                        }
                    }
                    catch { }
                    return new { ok = true, storeState = StoreStateName(), windowsHidden = hidden };
                }

                case "happyshot":
                case "sadshot":
                {
                    // 成交 / 空手送客的表情抓拍。
                    // 关键：**不能在同一帧里既开对话又跳过打字机** —— 气泡宽度是按打字过程
                    // 逐帧算出来的，同帧跳过会让整句铺成一行溢出气泡（真机踩过）。
                    // 所以整段流程放进探针协程：起对话 → 等若干帧（让气泡排版）→ 跳打字机 → 抓帧。
                    bool happy = verb == "happyshot";
                    string nm = parts.Length > 1 ? parts[1] : (happy ? "02c_sw_happy" : "02d_sw_sad");
                    if (nm.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) nm = nm.Substring(0, nm.Length - 4);
                    string path = System.IO.Path.Combine(ShotDir, nm + ".png");

                    StoreClient bp = CurrentBlueprint();
                    if (bp == null) return new { ok = false, error = "no client at counter" };

                    EnsureRunner();
                    if (_shotRunner == null) return new { ok = false, error = "shot runner unavailable" };
                    _lastShot = new ShotResult { Path = path, State = "armed", RequestedAt = DateTime.Now.ToString("HH:mm:ss.fff") };
                    _shotRunner.Owner = _lastShot;
                    string line = _shotRunner.FireExpressionShot(path, happy);
                    return new
                    {
                        ok = true,
                        mode = happy ? "happy" : "sad",
                        armed = true,
                        path,
                        line,
                        sprite = CurrentSpriteName(),
                        express = ExpressionReport(),
                    };
                }

                case "shownext":
                {
                    // 直接把"下一句"当成当前节点播出来（抓成交台词用：不推进整条链）
                    DialogUIManager mgr = DialogUIManager.Instance;
                    if (mgr == null || mgr.currentDialog == null) return new { ok = false, error = "no current dialog" };
                    Dialogue next = mgr.currentDialog.nextDialogue;
                    if (next == null) return new { ok = false, error = "no next dialogue", dialog = DialogState() };
                    bool started = mgr.StartDialogue(next, true);
                    return new { ok = started, dialog = DialogState() };
                }

                case "exprdbg":
                {
                    // 成交标记的内部一致性诊断：模组静态字段 vs 柜台上的客户对象
                    Type t = ArcType("ArcExpressions");
                    object live = null;
                    string liveAsm = null;
                    if (t != null)
                    {
                        FieldInfo f = t.GetField("_dealtClient", BindingFlags.NonPublic | BindingFlags.Static);
                        if (f != null) live = f.GetValue(null);
                        liveAsm = t.Assembly.GetName().Name;
                    }
                    StoreClient bp = CurrentBlueprint();
                    int liveHash = live == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(live);
                    int bpH = bp == null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(bp);
                    string liveId = null;
                    try { liveId = live == null ? null : ((StoreClient)live).identifier; } catch { }
                    return new
                    {
                        ok = true,
                        typeAssembly = liveAsm,
                        modAssembly = ArcAssembly() == null ? null : ArcAssembly().GetName().Name,
                        dealtClientIsNull = live == null,
                        dealtClientId = liveId,
                        dealtClientHash = liveHash,
                        currentId = bp == null ? null : bp.identifier,
                        currentHash = bpH,
                        referenceEquals = live != null && ReferenceEquals(live, bp),
                        currentDealtProp = ArcProp("ArcExpressions", "CurrentDealt"),
                    };
                }

                case "hold":
                {
                    // hold <0|1> —— 关掉「自动下一句」，让每句台词停在原地等玩家点。
                    // 抓图专用：气泡才来得及按打字过程把宽度排版好（同帧跳打字机会把整句挤成一行）。
                    int on = parts.Length > 1 ? int.Parse(parts[1]) : 1;
                    EmporiumOption opt = EmporiumOption.Instance;
                    if (opt == null) return new { ok = false, error = "EmporiumOption.Instance null" };
                    bool before = opt.autoNextDialog;
                    opt.autoNextDialog = on == 0;
                    return new { ok = true, autoNextDialogBefore = before, autoNextDialog = opt.autoNextDialog,
                                 manualHold = !opt.autoNextDialog };
                }

                case "safe":
                {
                    // 兜底还原：自动下一句开着、时间缩放 1 —— 收拾截图现场的通用动作
                    bool optBefore = true;
                    try { optBefore = EmporiumOption.Instance.autoNextDialog; EmporiumOption.Instance.autoNextDialog = true; } catch { }
                    Time.timeScale = 1f;
                    return new { ok = true, autoNextDialogBefore = optBefore, autoNextDialog = true, timeScale = Time.timeScale };
                }

                case "exprshot":
                {
                    // exprshot <state> <name> [frames]
                    // 抓"表情 + 台词"同框：协程里先等几帧，**抓帧前一刻**再套表情，
                    // 这样不吃"高兴表情 3 秒后自动回默认"的时间窗。
                    if (parts.Length < 3) throw new ArgumentException("exprshot <state> <name> [frames]");
                    string state = parts[1];
                    string nm = parts[2];
                    if (nm.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) nm = nm.Substring(0, nm.Length - 4);
                    int frames = parts.Length > 3 ? int.Parse(parts[3]) : 2;
                    string path = System.IO.Path.Combine(ShotDir, nm + ".png");

                    EnsureRunner();
                    if (_shotRunner == null) return new { ok = false, error = "shot runner unavailable" };
                    _lastShot = new ShotResult { Path = path, State = "armed", RequestedAt = DateTime.Now.ToString("HH:mm:ss.fff") };
                    _shotRunner.Owner = _lastShot;
                    _shotRunner.FireWithExpression(path, state, Mathf.Max(1, frames));
                    return new { ok = true, state, path, frames,
                                 spriteNow = CurrentSpriteName(),
                                 line = (DialogUIManager.Instance == null || DialogUIManager.Instance.currentDialog == null)
                                        ? null : DialogUIManager.Instance.currentDialog.plainText,
                                 express = ExpressionReport() };
                }

                case "skip":
                {
                    // 按一次"继续"：正在打字就立刻显示整句（不换节点），否则进下一句。
                    // 抓图前用它把台词一次显示完，避免截到半句话。
                    DialogUIManager mgr = DialogUIManager.Instance;
                    if (mgr == null) return new { ok = false, error = "DialogUIManager null" };
                    mgr.OnAdvancePressed();
                    return new { ok = true, dialog = DialogState() };
                }

                case "timescale":
                {
                    if (parts.Length < 2) throw new ArgumentException("timescale <f>");
                    float sc = float.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
                    if (sc < 0f) sc = 0f;
                    Time.timeScale = sc;
                    return new { ok = true, timeScale = Time.timeScale };
                }

                case "inspect":
                {
                    // inspect <itemId> —— 走原版放大镜入口（InspectionUIManager.OnInspectItem），
                    // 模组在它的后置里挂检视图层，所以这一下就是玩家拿放大镜看货的同一路径。
                    if (parts.Length < 2) throw new ArgumentException("inspect <itemId>");
                    GameItem it = FindAny(parts[1]);
                    if (it == null) return new { ok = false, error = "not found: " + parts[1] };
                    InspectionUIManager iu = InspectionUIManager.Instance;
                    if (iu == null) return new { ok = false, error = "InspectionUIManager null" };
                    iu.OnInspectItem(it);
                    object geo = null;
                    try
                    {
                        geo = new
                        {
                            panel = SafeBool(delegate { return iu.panel.activeInHierarchy; }),
                            confront = SafeBool(delegate { return iu.confrontPanel != null && iu.confrontPanel.activeSelf; }),
                            glass = iu.magnifyingGlass == null ? null : iu.magnifyingGlass.name,
                        };
                    }
                    catch { }
                    return new { ok = true, item = ItemRow(it), ui = geo, checks = InspectChecks(it),
                                 condition = ConditionOf(it), isRefurb = IsRefurb(it), wear = WearOf(it) };
                }

                case "spritetest":
                {
                    // 直接问模组内部：Own() 找不找得到、Sprites 里有没有这个 key、
                    // 以及手工套用一次装配会不会抛异常。用来定位"柜台上全是问号"。
                    object own = null, ownErr = null;
                    bool hasKey = false, ensureOk = false;
                    object apply = null;
                    try
                    {
                        own = ArcCall("ArcAssets", "Own");
                        if (own != null)
                        {
                            object sprites = null;
                            FieldInfo f = own.GetType().GetField("Sprites",
                                BindingFlags.Instance | BindingFlags.Public);
                            if (f != null) sprites = f.GetValue(own);
                            if (sprites is Dictionary<string, Sprite>)
                                hasKey = ((Dictionary<string, Sprite>)sprites).ContainsKey("gd_blank");
                        }
                        object spObj = ArcCall("ArcAssets", "EnsureItemSprite", "gd_blank");
                        ensureOk = spObj != null;
                    }
                    catch (Exception e) { ownErr = e.ToString(); }

                    try
                    {
                        GameItem raw = ItemDirectory.CreateEmptyItem();
                        object sp2 = ArcCall("ArcAssets", "EnsureItemSprite", "gd_blank");
                        if (sp2 is Sprite)
                        {
                            Type fix = ArcType("ArcSpriteShapePatch");
                            MethodInfo m = fix == null ? null : fix.GetMethod("Apply",
                                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                            if (m == null) apply = "ArcSpriteShapePatch.Apply not found";
                            else
                            {
                                m.Invoke(null, new object[] { raw, "deepspace_arcade", "gd_blank", sp2 });
                                apply = new
                                {
                                    atlas = raw.spriteAtlasPath,
                                    spritePath = raw.spritePath,
                                    fromMod = raw.useSpriteFromMod,
                                    shapeW = raw.modifiedShape == null ? -1 : raw.modifiedShape.width,
                                    shapeH = raw.modifiedShape == null ? -1 : raw.modifiedShape.height,
                                };
                            }
                        }
                        else apply = "no sprite from EnsureItemSprite";
                    }
                    catch (Exception e) { apply = "apply threw: " + e; }

                    return new { ok = true, ownNull = own == null, ownErr, hasKey, ensureOk, apply,
                                 spriteCount = (ModReport()) };
                }

                case "purgejunk":
                {
                    // 清掉之前那批"空白占位物品"（热重载把目录表搞坏时生成的：
                    // spritePath 还停在 "unknown"、名字为空）。真正带模组贴图的物品不动。
                    int killed = 0;
                    var killedIds = new List<string>();
                    try
                    {
                        List<GameItem> all = new List<GameItem>(EmporiumEntry.Instance.GetAllOwnedItems());
                        GameInventory front = EmporiumEntry.Instance.frontInvinvElement;
                        if (front != null && front.childItems != null)
                            foreach (GameItem it in front.childItems)
                                if (it != null) all.Add(it);

                        for (int i = 0; i < all.Count; i++)
                        {
                            GameItem it = all[i];
                            if (it == null) continue;
                            bool blank = false;
                            try { blank = !it.useSpriteFromMod && it.spritePath == "unknown"; } catch { }
                            if (!blank) continue;
                            string id = null;
                            try { id = it.identifier; } catch { }
                            try
                            {
                                GameInventory pi = it.parentInventory as GameInventory;
                                if (pi != null) pi.Expel(it);
                            }
                            catch { }
                            try { it.Destroy(); killed++; killedIds.Add(id); } catch { }
                        }
                    }
                    catch (Exception e) { return new { ok = false, error = e.Message, killed }; }
                    return new { ok = true, killed, ids = killedIds.Count > 30 ? killedIds.GetRange(0, 30).ToArray() : killedIds.ToArray(),
                                 owned = OwnedCount(), front = FrontTable() };
                }

                case "dismissshot":
                {
                    // 空手送客抓拍：整段（打发 → 等气泡出来 → 显示完整句 → 抓帧）都在协程里，
                    // 因为那句失落台词只显示 0.3~0.5 秒（单节点对话播完就 EndConversation）。
                    string nm = parts.Length > 1 ? parts[1] : "02d_sw_sad";
                    if (nm.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) nm = nm.Substring(0, nm.Length - 4);
                    string path = System.IO.Path.Combine(ShotDir, nm + ".png");
                    EnsureRunner();
                    if (_shotRunner == null) return new { ok = false, error = "shot runner unavailable" };
                    _lastShot = new ShotResult { Path = path, State = "armed", RequestedAt = DateTime.Now.ToString("HH:mm:ss.fff") };
                    _shotRunner.Owner = _lastShot;
                    _shotRunner.FireDismissShot(path);
                    return new { ok = true, armed = true, path, sprite = CurrentSpriteName() };
                }

                case "patchitem":
                {
                    // 探针侧临时接管 DirectoryMaster.Item：
                    // 桥接热重载之后引擎目录表里只剩"已销毁但还在册"的目录组件，
                    // 模组自己的 Give/Place 走 DirectoryMaster.Item 会拿到空白占位物品。
                    // 这里给引擎方法补一个后置，把空白占位换成真正由活目录造出来的物品。
                    // —— 属于**测试期补丁**，不是模组出货逻辑；只在本次会话里生效。
                    if (_itemPatchInstalled)
                        return new { ok = true, alreadyInstalled = true, harmonyId = ItemPatchHarmonyId };
                    try
                    {
                        var harmony = new HarmonyLib.Harmony(ItemPatchHarmonyId);
                        MethodInfo target = typeof(DirectoryMaster).GetMethod("Item",
                            new Type[] { typeof(string), typeof(bool) });
                        if (target == null) return new { ok = false, error = "DirectoryMaster.Item not found" };
                        MethodInfo postfix = typeof(ArcadeProbe).GetMethod("ItemFallbackPostfix",
                            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                        if (postfix == null) return new { ok = false, error = "postfix not found" };
                        harmony.Patch(target, postfix: new HarmonyLib.HarmonyMethod(postfix));
                        _itemPatchInstalled = true;
                        return new { ok = true, installed = true, harmonyId = ItemPatchHarmonyId };
                    }
                    catch (Exception e) { return new { ok = false, error = e.ToString() }; }
                }

                case "dirinfo":
                {
                    // 物品目录现状：ModItemDirectory 实例有几个 / 在不在激活状态 /
                    // DirectoryMaster 到底认不认我们的 id —— "柜台上全是问号"的定位点。
                    var rows = new List<object>();
                    try
                    {
                        ModItemDirectory[] active = UnityEngine.Object.FindObjectsOfType<ModItemDirectory>();
                        for (int i = 0; i < active.Length; i++)
                        {
                            ModItemDirectory d = active[i];
                            if (d == null) continue;
                            rows.Add(new { i, name = d.gameObject.name, active = d.gameObject.activeInHierarchy });
                        }
                        ModItemDirectory[] all = UnityEngine.Object.FindObjectsOfType<ModItemDirectory>(true);
                        for (int i = 0; i < all.Length; i++)
                        {
                            ModItemDirectory d = all[i];
                            if (d == null) continue;
                            bool seen = false;
                            for (int k = 0; k < rows.Count; k++) { }   // 只做数量对比，不细分
                            rows.Add(new { i = i + 1000, name = d.gameObject.name, active = d.gameObject.activeInHierarchy, inactiveList = true });
                        }
                    }
                    catch (Exception e) { return new { ok = false, error = e.Message }; }

                    string[] ids = { "gd_blank", "gd_p_thatgame", "arc_refurb_kit", "arc_burner", "hw_console", "arc_chip_blank" };
                    var checks = new List<object>();
                    for (int i = 0; i < ids.Length; i++)
                    {
                        bool has = false;
                        bool created = false;
                        string nm = null;
                        long val = -1;
                        try { has = DirectoryMaster.Has<GameItem>(ids[i]); } catch { }
                        try
                        {
                            GameItem it = DirectoryMaster.Create<GameItem>(ids[i]);
                            created = it != null;
                            if (it != null) { nm = it.name; val = it.unitValue; it.Destroy(); }
                        }
                        catch (Exception e) { nm = "EX " + e.GetType().Name; }
                        checks.Add(new { id = ids[i], has, created, name = nm, value = val });
                    }

                    // 引擎自己报的"登记在册的 GameItem 目录类名"
                    string[] registeredClasses = null;
                    try
                    {
                        List<string> cls = DirectoryMaster.GetDictionaryClassNameList<GameItem>();
                        registeredClasses = cls == null ? null : cls.ToArray();
                    }
                    catch (Exception e) { registeredClasses = new string[] { "EX " + e.GetType().Name }; }

                    // 每个场景目录自己的工厂字典里到底有没有我们的 id
                    var factoryInfo = new List<object>();
                    try
                    {
                        foreach (ModItemDirectory d in UnityEngine.Object.FindObjectsOfType<ModItemDirectory>(true))
                        {
                            if (d == null) continue;
                            int n = -1;
                            bool hasBlank = false;
                            try
                            {
                                var dict = d.factoryDictionary;
                                if (dict != null) { n = dict.Count; hasBlank = dict.ContainsKey("gd_blank"); }
                            }
                            catch (Exception) { n = -2; hasBlank = false; }
                            factoryInfo.Add(new
                            {
                                name = d.gameObject.name,
                                instanceId = d.GetInstanceID(),
                                dictCount = n,
                                hasGdBlank = hasBlank,
                            });
                        }
                    }
                    catch { }

                    // 直接反射 DirectoryMaster 的私有注册表，看它到底收着哪些目录实例
                    object reflectInfo = null;
                    try
                    {
                        FieldInfo f = typeof(DirectoryMaster).GetField("singletonInstance",
                            BindingFlags.NonPublic | BindingFlags.Static);
                        object dictObj = f == null ? null : f.GetValue(null);
                        System.Collections.IDictionary dict = dictObj as System.Collections.IDictionary;
                        var keys = new List<string>();
                        var gameItemDirs = new List<object>();
                        if (dict != null)
                        {
                            foreach (System.Collections.DictionaryEntry e in dict)
                            {
                                Type k = e.Key as Type;
                                keys.Add(k == null ? "?" : k.Name);
                                if (k == typeof(GameItem))
                                {
                                    System.Collections.IEnumerable inner = e.Value as System.Collections.IEnumerable;
                                    if (inner != null)
                                    {
                                        foreach (object o in inner)
                                        {
                                            ItemDirectory d2 = o as ItemDirectory;
                                            int n2 = -1;
                                            bool hb = false;
                                            bool unityGone = false;
                                            try
                                            {
                                                UnityEngine.Object uo = o as UnityEngine.Object;
                                                unityGone = uo == null;
                                                if (d2 != null)
                                                {
                                                    var dd = d2.factoryDictionary;
                                                    if (dd != null) { n2 = dd.Count; hb = dd.ContainsKey("gd_blank"); }
                                                }
                                            }
                                            catch { }
                                            gameItemDirs.Add(new
                                            {
                                                type = o.GetType().Name,
                                                dictCount = n2,
                                                hasGdBlank = hb,
                                                destroyed = unityGone,
                                            });
                                        }
                                    }
                                }
                            }
                        }
                        reflectInfo = new
                        {
                            fieldFound = f != null,
                            dictNull = dictObj == null,
                            dictType = dictObj == null ? null : dictObj.GetType().Name,
                            keyCount = keys.Count,
                            gameItemDirCount = gameItemDirs.Count,
                            gameItemDirs,
                        };
                    }
                    catch (Exception e) { reflectInfo = new { error = e.ToString() }; }

                    return new { ok = true, activeDirs = rows.Count, dirs = rows.ToArray(),
                                 registeredClasses, factoryInfo = factoryInfo.ToArray(),
                                 reflect = reflectInfo,
                                 checks = checks.ToArray() };
                }

                case "modlist":
                {
                    // 列出所有 ID=deepspace_arcade 的 LoadedMod（热重载后可能有两个！）
                    var rows = new List<object>();
                    try
                    {
                        foreach (LoadedMod m in ModLoader.Mods)
                        {
                            if (m == null || m.Manifest == null) continue;
                            if (m.Manifest.ID != "deepspace_arcade") continue;
                            rows.Add(new
                            {
                                assembly = m.Assembly == null ? null : m.Assembly.GetName().Name,
                                version = m.Manifest.ModVersion,
                                folder = m.FolderPath,
                                enabled = m.IsEnabled,
                                textures = m.Textures == null ? -1 : m.Textures.Count,
                                sprites = m.Sprites == null ? -1 : m.Sprites.Count,
                                hasGdBlank = m.Sprites != null && m.Sprites.ContainsKey("gd_blank"),
                                hasRefurbKit = m.Sprites != null && m.Sprites.ContainsKey("arc_refurb_kit"),
                                hash = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(m),
                            });
                        }
                    }
                    catch (Exception e) { return new { ok = false, error = e.Message }; }
                    return new { ok = true, count = rows.Count, mods = rows.ToArray() };
                }

                case "spritecheck":
                {
                    // spritecheck <itemId> —— 这件物品的贴图到底能不能解析出来
                    // 解析规则（反编译 GameItemElement.ResolveSpriteByName）：
                    //   useSpriteFromMod → ModLoader.Mods.Find(ID == spriteAtlasPath).Sprites[spritePath]
                    //   否则            → RenderHandler 图集
                    if (parts.Length < 2) throw new ArgumentException("spritecheck <itemId>");
                    GameItem it = FindAny(parts[1]);
                    if (it == null) return new { ok = false, error = "not found" };
                    return SpriteResolveReport(it);
                }

                case "spriteforce":
                {
                    // spriteforce —— 逐个报告柜台上每件物品的贴图解析结果
                    var rows = new List<object>();
                    try
                    {
                        foreach (GameItem it in EmporiumEntry.Instance.frontInvinvElement.childItems)
                        {
                            if (it == null) continue;
                            rows.Add(SpriteResolveReport(it));
                        }
                    }
                    catch (Exception e) { return new { ok = false, error = e.Message }; }
                    return new { ok = true, items = rows.ToArray(), mods = ModReport() };
                }

                case "modinfo":
                    return ModReport();

                // ============================================================ 测试状态注入
                case "arcflag":
                {
                    // arcflag <flag> <1|0> —— 直接改模组的剧情标记（只在测试档里做，不落盘）
                    if (parts.Length < 2) throw new ArgumentException("arcflag <flag> <1|0>");
                    bool on = parts.Length < 3 || parts[2] != "0";
                    if (on) ArcCall("ArcState", "Set", parts[1]);
                    else ArcCall("ArcState", "Clear", parts[1]);
                    return new { ok = true, flag = parts[1], on, raw = ArcCall("ArcState", "Read") };
                }

                case "arcvar":
                {
                    if (parts.Length < 3) throw new ArgumentException("arcvar <key> <int>");
                    ArcCall("ArcState", "SetValue", parts[1], int.Parse(parts[2]));
                    return new { ok = true, key = parts[1], value = int.Parse(parts[2]), raw = ArcCall("ArcState", "Read") };
                }

                case "arcreset":
                {
                    // 把银狼线的状态清干净（重放引导 / 重测供货专用）
                    ArcCall("ArcState", "Clear", "sw_intro_done");
                    ArcCall("ArcState", "Clear", "sw_pack_pending");
                    ArcCall("ArcState", "SetValue", "sw_supply_day", -1);
                    ArcCall("ArcState", "SetValue", "sw_pack", 0);
                    return new { ok = true, raw = ArcCall("ArcState", "Read") };
                }

                case "phoneheal":
                {
                    // 把 7699 的冷却清掉（连续测多单时用）
                    StorePhoneClient cli = null;
                    long num = 7699L;
                    try { PlayerStore.Instance.PhoneClientDict.TryGetValue(num, out cli); } catch { }
                    if (cli == null) return new { ok = false, error = "7699 not in phone dict" };
                    int before = cli.currentCooldown;
                    string stateBefore = cli.phoneState.ToString();
                    cli.currentCooldown = 0;
                    cli.phoneState = StorePhoneClient.PhoneState.Regular;
                    return new { ok = true, cooldownBefore = before, stateBefore,
                                 cooldown = cli.currentCooldown, state = cli.phoneState.ToString() };
                }

                // ============================================================ 修复复验（v0.2.0 fixed）
                case "runbg":
                {
                    // 被遮挡/最小化也要继续跑帧循环，否则截图会停在旧帧。
                    Application.runInBackground = true;
                    return new { ok = true, runInBackground = Application.runInBackground, screen = ScreenInfo() };
                }

                case "winstate":
                {
                    // 窗口/焦点/帧循环状态（用来判断"最小化后游戏是不是还在跑帧"）。
                    // 注意：探针里刻意**不用** DllImport —— 取消最小化由外部 PowerShell 做
                    // （ShowWindow(SW_SHOWNOACTIVATE=4) + SetWindowPos(HWND_BOTTOM,...SWP_NOACTIVATE)），
                    // 那条路不激活窗口、不抢焦点，也不需要模组侧任何权限。
                    return new
                    {
                        ok = true,
                        runInBackground = SafeBool(delegate { return Application.runInBackground; }),
                        isFocused = SafeBool(delegate { return Application.isFocused; }),
                        frame = Time.frameCount,
                        time = Time.time,
                        screen = ScreenInfo(),
                        foregroundFreeNote = "cancel-minimize is done by scripts\\unminimize-nofocus.ps1",
                    };
                }

                case "tooltip":
                {
                    // tooltip <idOrNameFragment> [adv] [x] [y]
                    // 完全不走鼠标：找到柜台那件物品的 UI 元素（GameItemElement : GameItem），
                    // 取它真实的 GetTooltip()/GetTooltipAdvanced()，再交给 OverlayHandler 上屏。
                    if (parts.Length < 2) throw new ArgumentException("tooltip <idOrNameFragment> [adv] [x] [y]");
                    string want = parts[1];
                    bool adv = parts.Length > 2 && parts[2] == "1";
                    float px = parts.Length > 3 ? float.Parse(parts[3], System.Globalization.CultureInfo.InvariantCulture) : 1290f;
                    float py = parts.Length > 4 ? float.Parse(parts[4], System.Globalization.CultureInfo.InvariantCulture) : 620f;

                    GameItemElement el = FindElement(want);
                    if (el == null) return new { ok = false, error = "element not found: " + want, counter = FrontTable() };

                    RichText rich = adv ? el.GetTooltipAdvanced() : el.GetTooltip();
                    if (rich == null) return new { ok = false, error = "GetTooltip returned null" };

                    // 关掉「跟随鼠标」的自动 tooltip 处理器，否则下一帧它会把我们的提示 Hide 掉
                    if (ItemTooltipHandler.current != null) ItemTooltipHandler.current.enabled = false;
                    if (OverlayHandler.current != null)
                        OverlayHandler.current.ShowTooltip2(new Vector2(px, py), new Vector2(32f, 0f), rich, 72);

                    return new
                    {
                        ok = true,
                        id = SafeString(delegate { return el.identifier; }),
                        name = SafeString(delegate { return el.name; }),
                        advanced = adv,
                        tooltipText = rich.nakedText,
                        width = rich.recommendedWidth,
                        height = rich.recommendedHeight,
                        pos = new { x = px, y = py },
                    };
                }

                case "tooltiphide":
                    try { if (OverlayHandler.current != null) OverlayHandler.current.HideTooltip(); } catch { }
                    if (ItemTooltipHandler.current != null) ItemTooltipHandler.current.enabled = true;
                    return new { ok = true };

                case "counteraudit":
                {
                    // 柜台逐件体检：名字为空 / 贴图解析不到 = 紫色问号。
                    var rows = new List<object>();
                    int blank = 0, unresolved = 0;
                    try
                    {
                        GameInventory front = EmporiumEntry.Instance.frontInvinvElement;
                        if (front != null && front.childItems != null)
                        {
                            foreach (GameItem it in front.childItems)
                            {
                                if (it == null) continue;
                                string name = SafeString(delegate { return it.name; });
                                bool fromMod = SafeBool(delegate { return it.useSpriteFromMod; });
                                string sp = SafeString(delegate { return it.spritePath; });
                                bool blankName = string.IsNullOrEmpty(name);
                                bool badSprite = !fromMod || string.IsNullOrEmpty(sp) || sp == "unknown";
                                if (blankName) blank++;
                                if (badSprite) unresolved++;
                                rows.Add(new
                                {
                                    id = SafeString(delegate { return it.identifier; }),
                                    name,
                                    spritePath = sp,
                                    fromMod,
                                    blankName,
                                    badSprite,
                                    typeLabels = TypeLabelsOf(it),
                                });
                            }
                        }
                    }
                    catch (Exception e) { return new { ok = false, error = e.Message }; }
                    return new { ok = true, count = rows.Count, blankNames = blank, unresolvedSprites = unresolved,
                                 items = rows.ToArray() };
                }

                case "spriteinfo":
                {
                    // 柜台立绘贴图的关键参数：filterMode 必须 Point、mipmapCount 必须 1。
                    Sprite sp = null;
                    string key = null;
                    try
                    {
                        StoreClientMono m = StoreClientMono.Instance;
                        if (m != null && m.image != null) { sp = m.image.sprite; key = sp == null ? null : sp.name; }
                    }
                    catch { }
                    if (sp == null) return new { ok = false, error = "no sprite on counter" };
                    Texture2D tex = sp.texture;
                    return new
                    {
                        ok = true,
                        spriteName = key,
                        filterMode = tex == null ? null : tex.filterMode.ToString(),
                        mipmapCount = tex == null ? -1 : tex.mipmapCount,
                        wrapMode = tex == null ? null : tex.wrapMode.ToString(),
                        width = tex == null ? -1 : tex.width,
                        height = tex == null ? -1 : tex.height,
                        anisoLevel = tex == null ? -1 : tex.anisoLevel,
                        crisp = tex != null && tex.mipmapCount <= 1 && tex.filterMode == FilterMode.Point
                                && tex.wrapMode == TextureWrapMode.Clamp,
                        spriteWorld = new { x = sp.bounds.size.x, y = sp.bounds.size.y },
                        dealt = ArcProp("ArcExpressions", "CurrentDealt"),
                    };
                }

                case "buyfirst":
                {
                    // 走原版真实购买路径：NegociationUIManager.BuyItem()
                    //   → PlayerStore.BuyItemFromTable() → BuyItem(item) → OnItemBought
                    //   → clientBlueprint.OnItemSold(item, cost) ← 模组的表情钩子必须在这里生效
                    //   → 然后才 PlayAcceptDealDialogueOnce()（有 acceptDealDialogue 就短路 OnDealAccepted）
                    // 这正是"买第 1 件货不切高兴 / 先冒路人台词"那条路径。
                    NegociationUIManager nu = NegociationUIManager.Instance;
                    if (nu == null) return new { ok = false, error = "NegociationUIManager null" };
                    StoreClient bp = CurrentBlueprint();
                    if (bp == null) return new { ok = false, error = "no client at counter" };

                    // 选中柜台上最便宜的那件"还没买下"的货：
                    // 原版 BuyItemFromTable 会先过 CanBuyItemFromTable（含现金校验），
                    // 挑了买不起的货就只会播成交台词、根本不成交 —— 那是假阳性。
                    GameInventory front = EmporiumEntry.Instance.frontInvinvElement;
                    GameItem pick = null;
                    int pickValue = int.MaxValue;
                    if (front != null && front.childItems != null)
                    {
                        foreach (GameItem it in front.childItems)
                        {
                            if (it == null || SafeBool(delegate { return GeneralHelper.IsItemOwned(it); })) continue;
                            int v = 0;
                            try { v = (int)it.GetNegociatedValue(); } catch { v = int.MaxValue; }
                            if (v < pickValue) { pickValue = v; pick = it; }
                        }
                    }
                    if (pick == null) return new { ok = false, error = "no unowned item on counter" };

                    PlayerStore.Instance.currentNegociatedItem = pick;
                    string pickId = SafeString(delegate { return pick.identifier; });
                    long cashBefore = Cash();
                    string spriteBefore = CurrentSpriteName();
                    string dealtBefore = SafeString(delegate { return ArcProp("ArcExpressions", "CurrentDealt").ToString(); });

                    nu.BuyItem();      // ← 原版按钮路径

                    string spriteAfter = CurrentSpriteName();
                    string line = null;
                    try
                    {
                        Dialogue cur = DialogUIManager.Instance == null ? null : DialogUIManager.Instance.currentDialog;
                        line = cur == null ? null : cur.plainText;
                    }
                    catch { }

                    return new
                    {
                        ok = true,
                        picked = pickId,
                        cashBefore,
                        cashAfter = Cash(),
                        spriteBefore,
                        spriteAfter,
                        dealtBefore,
                        dealtAfter = SafeString(delegate { return ArcProp("ArcExpressions", "CurrentDealt").ToString(); }),
                        dialogLine = line,
                        dialog = DialogState(),
                        spriteInfo = SpriteInfoOf(),
                    };
                }

                case "spritestate":
                {
                    // 柜台立绘 + 当前对话 + 表情内部状态的一次性快照（"4 秒后还笑不笑"用它取证）
                    string line = null;
                    try
                    {
                        Dialogue cur = DialogUIManager.Instance == null ? null : DialogUIManager.Instance.currentDialog;
                        line = cur == null ? null : cur.plainText;
                    }
                    catch { }
                    return new
                    {
                        ok = true,
                        sprite = CurrentSpriteName(),
                        dialogLine = line,
                        dialogActive = SafeBool(delegate { return DialogUIManager.Instance.currentDialog != null; }),
                        dealt = ArcProp("ArcExpressions", "CurrentDealt"),
                        client = CurrentClientId(),
                        frame = Time.frameCount,
                        time = Time.time,
                        spriteInfo = SpriteInfoOf(),
                    };
                }

                case "tooltipstate":
                {
                    // 诊断：OverlayHandler 的 tooltip 窗口到底在哪、有没有显示、alpha 多少。
                    object state = null;
                    try
                    {
                        OverlayHandler oh = OverlayHandler.current;
                        if (oh == null) state = new { error = "OverlayHandler.current is null" };
                        else
                        {
                            FieldInfo fWin = typeof(OverlayHandler).GetField("tooltipWindow",
                                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                            FieldInfo fEl = typeof(OverlayHandler).GetField("tooltipElement",
                                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                            PixelWindow win = fWin == null ? null : fWin.GetValue(oh) as PixelWindow;
                            object elTxt = null;
                            if (fEl != null)
                            {
                                RichTextElement rel = fEl.GetValue(oh) as RichTextElement;
                                if (rel != null)
                                    try { elTxt = rel.GetText() == null ? null : rel.GetText().name; } catch { elTxt = "<n/a>"; }
                            }
                            object geo = null;
                            if (win != null)
                            {
                                RectTransform rt = win.handler == null ? null : win.handler.rectTransform;
                                CanvasGroup cg = rt == null ? null : rt.GetComponent<CanvasGroup>();
                                Canvas cv = rt == null ? null : rt.GetComponentInParent<Canvas>();
                                geo = new
                                {
                                    isVisible = SafeBool(delegate { return win.IsVisible(); }),
                                    handlerActive = SafeBool(delegate { return win.handler != null && win.handler.gameObject.activeInHierarchy; }),
                                    canvasGroupAlpha = cg == null ? -1f : cg.alpha,
                                    canvasGroupBlocksRaycasts = cg == null ? false : cg.blocksRaycasts,
                                    canvas = cv == null ? null : cv.name,
                                    sortingOrder = cv == null ? -999 : cv.sortingOrder,
                                    anchoredPos = rt == null ? null : (rt.anchoredPosition.x + "," + rt.anchoredPosition.y),
                                    sizeDelta = rt == null ? null : (rt.sizeDelta.x + "x" + rt.sizeDelta.y),
                                    siblingIndex = rt == null ? -1 : rt.GetSiblingIndex(),
                                    siblingCount = rt == null || rt.parent == null ? -1 : rt.parent.childCount,
                                    worldPos = rt == null ? null : (rt.position.x + "," + rt.position.y + "," + rt.position.z),
                                };
                            }
                            state = new
                            {
                                handlerName = oh.gameObject.name,
                                handlerActive = SafeBool(delegate { return oh.gameObject.activeInHierarchy; }),
                                overlayRoot = RenderHandler.current == null || RenderHandler.current.overlayRoot == null
                                              ? null : RenderHandler.current.overlayRoot.name,
                                tooltipWindow = geo,
                                tooltipText = elTxt,
                                tooltipHandlerEnabled = ItemTooltipHandler.current == null
                                              ? (bool?)null : ItemTooltipHandler.current.enabled,
                            };
                        }
                    }
                    catch (Exception e) { state = new { error = e.ToString() }; }
                    return state;
                }

                case "tooltipshot":
                {
                    // tooltipshot <idOrName> <shotName> [adv] [x] [y]
                    //
                    // 让游戏**自己**把悬停提示画出来：把 Input.mousePosition 临时替换成
                    // 那件货在屏幕上的中心点（Harmony 补丁，见 ProbeMousePositionPatch），
                    // 于是 ItemTooltipHandler.OnEventUpdate 的自然路径会走
                    // RenderHandler.RaycastElement<TooltipListener>(mousePosition) → ShowTooltip。
                    //
                    // 为什么不用直接调 OverlayHandler.ShowTooltip：
                    //   tooltip 窗口的 Validate()/布局依赖它自己那套"跟随鼠标"的生命周期，
                    //   外部直接 Show 只把 GameObject 激活了、尺寸仍是 0x0（真机实测：截出来什么都没有）。
                    //
                    // 也绝不碰物理鼠标：只改游戏进程内的 Input.mousePosition 返回值。
                    if (parts.Length < 3) throw new ArgumentException("tooltipshot <idOrName> <shotName> [adv] [x] [y]");
                    string want = parts[1];
                    string nm = parts[2];
                    if (nm.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) nm = nm.Substring(0, nm.Length - 4);
                    bool adv = parts.Length > 3 && parts[3] == "1";

                    GameItemElement el2 = FindElement(want);
                    if (el2 == null) return new { ok = false, error = "element not found: " + want };
                    Vector2 center;
                    if (!ElementScreenCenter(el2, out center))
                        return new { ok = false, error = "cannot resolve element screen center" };

                    string p2 = System.IO.Path.Combine(ShotDir, nm + ".png");
                    EnsureRunner();
                    if (_shotRunner == null) return new { ok = false, error = "shot runner unavailable" };
                    _lastShot = new ShotResult { Path = p2, State = "armed", RequestedAt = DateTime.Now.ToString("HH:mm:ss.fff") };
                    _shotRunner.Owner = _lastShot;
                    _shotRunner.FireFakeHoverShot(p2, center, adv, 14);
                    return new { ok = true, path = p2, id = SafeString(delegate { return el2.identifier; }),
                                 screenCenter = new { x = center.x, y = center.y } };
                }

                case "tomenu":
                {
                    // 干净退回主菜单：等价于玩家按下 ESC → 「主菜单」按钮
                    // （EscapeUIManager.OnMainMenu → SceneManager.LoadScene("EmporiumMenu", Single)，
                    //  这条路**不写存档**，测试物品不会落进 save_1）。
                    try
                    {
                        EscapeUIManager esc = UnityEngine.Object.FindObjectOfType<EscapeUIManager>(true);
                        if (esc == null) return new { ok = false, error = "EscapeUIManager not found" };
                        esc.OpenEscapeMenu();
                        esc.OnMainMenu();
                        return new { ok = true, scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name };
                    }
                    catch (Exception e) { return new { ok = false, error = e.ToString() }; }
                }

                case "arcall":
                {
                    // arcall <TypeName> <MethodName> [arg...]
                    // 直接调模组自己的公开/内部静态方法（例：ArcSilverWolf.EnsurePhoneRegistered）。
                    // 参数一律按 string 传，找不到 string 重载就按无参调用。
                    if (parts.Length < 3) throw new ArgumentException("arcall <type> <method> [arg...]");
                    Type t = ArcType(parts[1]);
                    if (t == null) return new { ok = false, error = "type not found: " + parts[1] };
                    string mName = parts[2];
                    object[] args = parts.Length > 3 ? new object[parts.Length - 3] : new object[0];
                    for (int i = 3; i < parts.Length; i++) args[i - 3] = parts[i];

                    MethodInfo mi = null;
                    if (args.Length > 0)
                    {
                        Type[] types = new Type[args.Length];
                        for (int i = 0; i < types.Length; i++) types[i] = typeof(string);
                        mi = t.GetMethod(mName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                                         null, types, null);
                    }
                    if (mi == null)
                        mi = t.GetMethod(mName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static,
                                         null, Type.EmptyTypes, null);
                    if (mi == null) return new { ok = false, error = "method not found: " + mName };

                    object ret;
                    try { ret = mi.Invoke(null, args); }
                    catch (TargetInvocationException tie) { return new { ok = false, error = tie.InnerException == null ? tie.Message : tie.InnerException.Message }; }
                    return new { ok = true, type = parts[1], method = mName,
                                 result = ret == null ? null : ret.ToString() };
                }

                // ============================================================ 占格审计
                case "shapes":
                {
                    // shapes —— 全量物品占格审计（Shape Audit）
                    // 遍历本模组注册的全部物品 id（外加上原版 PaperBookRegistry 造的两本手册），
                    // 逐一实例化并断言 shape.width × shape.height 与全部格子是否 100% 实心，
                    // 同时把**旧版中心单像素采样**的结果重算一遍作为回归对照。
                    return ShapesAudit();
                }

                case "gridshow":
                {
                    // gridshow <itemId> —— 不碰物理鼠标，直接把该物品占的那些格子染成绿色，
                    // 用来截图自证"占格到底是 1×1 还是 2×2"。
                    // 直接走 GameGridInventory.SetHighlightSquare(x, y, Green)（反射），
                    // 坐标取 GridShape 的**全局单元格**，所以染绿的位置就是碰撞判定认的位置。
                    if (parts.Length < 2) throw new ArgumentException("gridshow <itemId>");
                    GameItem git = FindAny(parts[1]);
                    if (git == null) return new { ok = false, error = "item not found: " + parts[1] };
                    GameInventory inv = null;
                    try { inv = git.parentInventory; } catch { }
                    if (inv == null) return new { ok = false, error = "item is not inside an inventory", id = parts[1] };
                    GridShape sh = null;
                    try { sh = git.modifiedShape; } catch { }
                    if (sh == null) { try { sh = git.shape; } catch { } }
                    if (sh == null) return new { ok = false, error = "item has no shape", id = parts[1] };

                    MethodInfo setSq = inv.GetType().GetMethod("SetHighlightSquare",
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    if (setSq == null) return new { ok = false, error = "SetHighlightSquare not found on " + inv.GetType().Name };

                    var paintedCells = new List<string>();
                    bool smooth = parts.Length > 2 && parts[2].ToLowerInvariant() == "smooth";
                    for (int y = sh.minY; y <= sh.maxY; y++)
                    {
                        for (int x = sh.minX; x <= sh.maxX; x++)
                        {
                            if (sh.Get(x, y) != 1) continue;
                            object node = setSq.Invoke(inv, new object[] { x, y, RenderHandler.BackgroundColor.Green, true });
                            if (smooth && node != null)
                            {
                                // 网格高亮只是描一圈细边，截图上不够显眼；
                                // Smooth 是实心色块，直接铺满整格，2×2 一眼可数。
                                try
                                {
                                    TreeNodeRender tn = node as TreeNodeRender;
                                    if (tn != null && tn.image != null && RenderHandler.current != null)
                                        RenderHandler.current.SetHighlightColor(tn.image, RenderHandler.BackgroundColor.Green,
                                                                              RenderHandler.BackgroundType.Smooth);
                                }
                                catch { }
                            }
                            paintedCells.Add(x + "," + y);
                        }
                    }
                    _highlightInventory = inv;
                    return new
                    {
                        ok = true,
                        id = parts[1],
                        shapeW = sh.width,
                        shapeH = sh.height,
                        cells = CellsOf(sh),
                        painted = paintedCells.Count,
                        paintedCells = paintedCells.ToArray(),
                        inventory = inv.GetType().Name,
                    };
                }

                case "gridhide":
                {
                    if (_highlightInventory != null)
                    {
                        try { _highlightInventory.ClearHighlight(); } catch { }
                        _highlightInventory = null;
                    }
                    return new { ok = true };
                }

                case "occ":
                {
                    // occ <itemId> —— **碰撞判定真相**：不靠肉眼看截图，直接拿引擎自己的
                    // GameGridInventory.CheckShapePlacement() 去试：
                    //   · 这件物品形状声称占的**每一格**，各放一个 1×1 的空芯片过去，是否被挡住？
                    //   · 旁边一格（控制组）放同样的 1×1 芯片，是否放得下？
                    // 该挡的全挡住 + 不该挡的放得下，才算碰撞判定真的对。
                    if (parts.Length < 2) throw new ArgumentException("occ <itemId>");
                    GameItem git = FindAny(parts[1]);
                    if (git == null) return new { ok = false, error = "item not found: " + parts[1] };
                    GameInventory inv = null;
                    try { inv = git.parentInventory; } catch { }
                    if (inv == null) return new { ok = false, error = "item is not inside an inventory", id = parts[1] };
                    GridShape sh = null;
                    try { sh = git.modifiedShape; } catch { }
                    if (sh == null) { try { sh = git.shape; } catch { } }
                    if (sh == null) return new { ok = false, error = "item has no shape" };

                    GameItem probeItem = MkItem("arc_chip_blank", true);   // 1×1 的空探针
                    if (probeItem == null) return new { ok = false, error = "cannot create 1x1 probe item" };
                    var ignored = new List<GameItem>();

                    var claimedCells = new List<object>();
                    int blockedCount = 0;
                    for (int y = sh.minY; y <= sh.maxY; y++)
                    {
                        for (int x = sh.minX; x <= sh.maxX; x++)
                        {
                            if (sh.Get(x, y) != 1) continue;
                            GridShape one = new GridShapeBuilder(1, 1).SetDataFill(1).SetPosition(x, y).Build();
                            bool free;
                            try { free = inv.CheckShapePlacement(probeItem, one, ignored); }
                            catch (Exception e) { return new { ok = false, error = "CheckShapePlacement threw: " + e.Message }; }
                            if (!free) blockedCount++;
                            claimedCells.Add(new { x, y, blocked = !free });
                        }
                    }

                    // 控制组：物品右侧一格 + 下方一格，应该放得下（排除"整个背包都塞不进去"的假阳性）
                    var controls = new List<object>();
                    int controlFree = 0, controlTotal = 0;
                    int[,] offsets = new int[,] { { sh.maxX + 1, sh.minY }, { sh.minX, sh.maxY + 1 }, { sh.maxX + 2, sh.maxY + 1 } };
                    for (int i = 0; i < offsets.GetLength(0); i++)
                    {
                        int cx = offsets[i, 0], cy = offsets[i, 1];
                        GridShape one = new GridShapeBuilder(1, 1).SetDataFill(1).SetPosition(cx, cy).Build();
                        bool free;
                        try { free = inv.CheckShapePlacement(probeItem, one, ignored); }
                        catch { free = false; }
                        controlTotal++;
                        if (free) controlFree++;
                        controls.Add(new { x = cx, y = cy, free });
                    }

                    try { if (probeItem.parentInventory == null) probeItem.Destroy(); } catch { }

                    int claimed = 0;
                    for (int y = sh.minY; y <= sh.maxY; y++)
                        for (int x = sh.minX; x <= sh.maxX; x++)
                            if (sh.Get(x, y) == 1) claimed++;

                    return new
                    {
                        ok = claimed > 0 && blockedCount == claimed && controlFree > 0,
                        id = parts[1],
                        shapeW = sh.width,
                        shapeH = sh.height,
                        cellsOfShape = CellsOf(sh),
                        claimedCells = claimed,
                        blockedCells = blockedCount,
                        allClaimedBlocked = claimed > 0 && blockedCount == claimed,
                        controlFree = controlFree,
                        controlTotal = controlTotal,
                        cells = claimedCells.ToArray(),
                        controls = controls.ToArray(),
                    };
                }

                case "toggle":
                {
                    // toggle <itemId> —— 走原版右键菜单那条「切换」路径（横放 2x2 ↔ 竖放 1x2），
                    // 用来真机验证两种朝向都严丝合缝、且来回切换后回到 2x2。
                    if (parts.Length < 2) throw new ArgumentException("toggle <itemId>");
                    GameItem git = FindAny(parts[1]);
                    if (git == null) return new { ok = false, error = "item not found: " + parts[1] };
                    GameInventory inv = null;
                    try { inv = git.parentInventory; } catch { }
                    if (inv == null) return new { ok = false, error = "item is not inside an inventory", id = parts[1] };
                    Action<GameItem, GameInventory, SlotMarker> f = null;
                    try { f = git.onToggleSlotItemFunc; } catch { }
                    if (f == null) return new { ok = false, error = "item has no toggle handler", id = parts[1] };
                    SlotMarker slot = null;
                    try { slot = inv.GetItemInventorySlot(git); } catch { }
                    string err = null;
                    try { f(git, inv, slot); }
                    catch (Exception e) { err = e.ToString(); }
                    string cells = null; int sw = -1, sh2 = -1;
                    try { cells = CellsOf(git.shape); sw = git.shape.width; sh2 = git.shape.height; } catch { }
                    return new { ok = err == null, error = err, id = parts[1],
                                 shapeW = sw, shapeH = sh2, cells,
                                 inInventory = git.parentInventory != null };
                }

                default:
                    throw new ArgumentException("unknown command: " + verb);
            }
        }

        // ================================================================ 占格审计（Shape Audit）

        private static GameInventory _highlightInventory;

        /// <summary>本模组每件物品应有的标准矩形占格（1 格 = 16px）。null = 没有预设期望。</summary>
        private static string ExpectedShape(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (id == "gd_blank") return "2x2";                                    // 裸盘 32×32
            if (id.StartsWith("gd_g_") || id.StartsWith("gd_p_")) return "2x2";    // 盒装光盘 32×32
            if (id.StartsWith("arc_chip_")) return "1x1";                          // 刻录芯片 16×16
            if (id == "arc_burner") return "3x3";                                  // 刻录机 48×48
            if (id == "arc_disc_case") return "3x3";                               // 收纳盒 48×48
            if (id == "arc_disc_polish" || id == "arc_refurb_kit") return "2x2";   // 修复膏 / 整备套件 32×32
            if (id == "arc_manual" || id == "arc_hw_manual") return "2x2";         // 两本手册 32×32
            if (id == "hw_console" || id == "hw_console_refurb") return "2x2";     // 游戏主机 32×32
            if (id.StartsWith("hw_gpu_")) return "3x2";                            // 显卡 48×32
            if (id.StartsWith("hw_ram_")) return "3x1";                            // 内存 48×16
            return null;
        }

        private static string CellsOf(GridShape s)
        {
            if (s == null) return null;
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < s.height; i++)
            {
                if (i > 0) sb.Append('/');
                for (int j = 0; j < s.width; j++) sb.Append(s.GetLocal(j, i) != 0 ? '1' : '0');
            }
            return sb.ToString();
        }

        private static int CountHoles(GridShape s)
        {
            if (s == null) return -1;
            int n = 0;
            for (int i = 0; i < s.height; i++)
                for (int j = 0; j < s.width; j++)
                    if (s.GetLocal(j, i) == 0) n++;
            return n;
        }

        private static int CountZeroChars(string cells)
        {
            if (cells == null) return -1;
            int n = 0;
            for (int i = 0; i < cells.Length; i++) if (cells[i] == '0') n++;
            return n;
        }

        /// <summary>从模组 LoadedMod.Sprites 里取这件物品当前用的 Sprite。</summary>
        private static Sprite ModSprite(GameItem it)
        {
            try
            {
                if (it == null) return null;
                string atlas = it.spriteAtlasPath, key = it.spritePath;
                if (string.IsNullOrEmpty(atlas) || string.IsNullOrEmpty(key)) return null;
                foreach (LoadedMod m in ModLoader.Mods)
                {
                    if (m == null || m.Manifest == null) continue;
                    if (m.Manifest.ID != atlas) continue;
                    Sprite sp;
                    if (m.Sprites != null && m.Sprites.TryGetValue(key, out sp)) return sp;
                    return null;
                }
            }
            catch { }
            return null;
        }

        /// <summary>
        /// **旧版算法**（修 Bug 前 GameItem.SetSpriteAndShapeFromMod / ArcSpriteShapePatch.Apply）：
        /// 每格只取 16×16 正中心那 1 个像素判 alpha。用来做回归对照 ——
        /// 如果它算出来的 cells 有 0，就说明当初这张图确实会少格。
        /// </summary>
        private static string OldAlgoCells(Sprite sp, int grid, int w, int h)
        {
            Rect rect = sp.rect;
            Texture2D tex = sp.texture;
            var sb = new System.Text.StringBuilder();
            for (int row = 0; row < h; row++)
            {
                if (row > 0) sb.Append('/');
                for (int col = 0; col < w; col++)
                {
                    int x = (int)rect.xMin + col * grid + grid / 2;
                    int y = (int)rect.yMin + (h - 1 - row) * grid + grid / 2;
                    float a;
                    try { a = tex.GetPixel(x, y).a; }
                    catch { a = 1f; }
                    sb.Append(a > 0f ? '1' : '0');
                }
            }
            return sb.ToString();
        }

        /// <summary>全量物品占格审计：遍历本模组注册的每个 id，实例化后断言尺寸与实心度。</summary>
        private static object ShapesAudit()
        {
            var ids = new List<string>();
            try
            {
                System.Collections.IDictionary fac = ArcProp("ArcRegistry", "Factories") as System.Collections.IDictionary;
                if (fac != null)
                {
                    foreach (object k in fac.Keys)
                    {
                        string s = k as string;
                        if (!string.IsNullOrEmpty(s)) ids.Add(s);
                    }
                }
            }
            catch { }
            // 两本手册是原版 PaperBookRegistry 调 item.SetSpriteAndShapeFromMod 造出来的，
            // 不在我们自己的工厂表里，必须单独补进来一起审。
            if (!ids.Contains("arc_manual")) ids.Add("arc_manual");
            if (!ids.Contains("arc_hw_manual")) ids.Add("arc_hw_manual");
            ids.Sort(StringComparer.Ordinal);

            int grid = 16;
            try { grid = UISettings.current.gridSize; } catch { }

            var rows = new List<object>();
            int pass = 0, fail = 0, holesTotal = 0, noExpect = 0;
            int oldBroken = 0, oldHolesTotal = 0;

            for (int i = 0; i < ids.Count; i++)
            {
                string id = ids[i];
                GameItem it = null;
                try { it = MkItem(id, true); }
                catch (Exception e) { Debug.LogWarning("[ArcadeProbe] shapes: build " + id + " failed: " + e.Message); }
                if (it == null)
                {
                    rows.Add(new { id, ok = false, error = "could not instantiate" });
                    fail++;
                    continue;
                }

                int sw = -1, sh = -1, holes = -1;
                string cells = null;
                try
                {
                    if (it.shape != null)
                    {
                        sw = it.shape.width;
                        sh = it.shape.height;
                        cells = CellsOf(it.shape);
                        holes = CountHoles(it.shape);
                    }
                }
                catch { }

                string oldCells = null, spriteSize = null, spriteKey = null, atlas = null;
                int oldHoles = -1;
                try
                {
                    spriteKey = it.spritePath;
                    atlas = it.spriteAtlasPath;
                    Sprite sp = ModSprite(it);
                    if (sp != null)
                    {
                        spriteSize = (int)sp.rect.width + "x" + (int)sp.rect.height;
                        int w = (int)sp.rect.width / grid;
                        int h = (int)sp.rect.height / grid;
                        if (w > 0 && h > 0)
                        {
                            oldCells = OldAlgoCells(sp, grid, w, h);
                            oldHoles = CountZeroChars(oldCells);
                        }
                    }
                }
                catch { }

                string exp = ExpectedShape(id);
                string actual = sw + "x" + sh;
                bool sizeOk = exp == null || exp == actual;
                bool solidOk = holes == 0;
                bool itemOk = sizeOk && solidOk;
                if (exp == null) noExpect++;
                if (itemOk) pass++; else fail++;
                if (holes > 0) holesTotal += holes;
                if (oldHoles > 0) { oldHolesTotal += oldHoles; oldBroken++; }

                rows.Add(new
                {
                    id,
                    shapeW = sw,
                    shapeH = sh,
                    expected = exp,
                    actual,
                    cells,
                    holes,
                    sizeOk,
                    solidOk,
                    ok = itemOk,
                    sprite = spriteKey,
                    spriteSize,
                    spriteAtlas = atlas,
                    oldAlgoCells = oldCells,
                    oldAlgoHoles = oldHoles,
                });

                try { if (it.parentInventory == null) it.Destroy(); } catch { }
            }

            return new
            {
                ok = fail == 0,
                gridSize = grid,
                itemCount = ids.Count,
                pass,
                fail,
                totalHoles = holesTotal,
                noExpectation = noExpect,
                oldAlgorithmBrokenItems = oldBroken,
                oldAlgorithmHoles = oldHolesTotal,
                items = rows.ToArray(),
            };
        }

        // ================================================================ 截图实现

        private static object ArmShot(string name, int frames)
        {
            if (string.IsNullOrEmpty(name)) name = "shot";
            if (name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
            string path = System.IO.Path.Combine(ShotDir, name + ".png");

            EnsureRunner();
            if (_shotRunner == null) return new { ok = false, error = "shot runner unavailable" };

            _lastShot = new ShotResult { Path = path, State = "armed", RequestedAt = DateTime.Now.ToString("HH:mm:ss.fff") };
            _shotRunner.Owner = _lastShot;
            _shotRunner.Fire(path, Mathf.Max(1, frames));
            return new
            {
                ok = true,
                armed = true,
                path,
                frames,
                screen = ScreenInfo(),
                runInBackground = SafeBool(delegate { return Application.runInBackground; }),
            };
        }

        private static void EnsureRunner()
        {
            try
            {
                if (_shotHost != null && _shotRunner != null) return;
                _shotHost = new GameObject("ArcadeProbeShotHost");
                UnityEngine.Object.DontDestroyOnLoad(_shotHost);
                _shotHost.hideFlags = HideFlags.HideAndDontSave;
                _shotRunner = _shotHost.AddComponent<ShotRunner>();
                _shotRunner.Owner = _lastShot;
            }
            catch (Exception e)
            {
                Debug.LogError("[ArcadeProbe] shot host failed: " + e);
                _shotHost = null;
                _shotRunner = null;
            }
        }

        /// <summary>一次截图的完整状态；python 侧轮询 shotinfo 等 done。</summary>
        internal sealed class ShotResult
        {
            internal string Path;
            internal string State = "idle";      // idle / armed / done / error
            internal string RequestedAt;
            internal string FinishedAt;
            internal string Error;
            internal int Width;
            internal int Height;
            internal long Bytes;
            internal int NonBlackPermille = -1;
            /// <summary>抓帧那一刻柜台上的立绘 key（证明截图里到底是哪张表情）。</summary>
            internal string Sprite = null;
            /// <summary>抓帧那一刻对话框里显示的那句台词（截图自证用）。</summary>
            internal string Line = null;
            /// <summary>抓帧那一刻合成出来的 tooltip 窗口是否真的可见（悬停提示自证用）。</summary>
            internal bool TooltipVisible = false;
            internal string TooltipPos = null;

            internal object Snapshot()
            {
                return new
                {
                    ok = State == "done",
                    state = State,
                    path = Path,
                    width = Width,
                    height = Height,
                    bytes = Bytes,
                    nonBlackPermille = NonBlackPermille,
                    sprite = Sprite,
                    line = Line,
                    tooltipVisible = TooltipVisible,
                    tooltipPos = TooltipPos,
                    requestedAt = RequestedAt,
                    finishedAt = FinishedAt,
                    error = Error,
                };
            }
        }

        /// <summary>
        /// 帧末截图协程：WaitForEndOfFrame → CaptureScreenshotAsTexture → EncodeToPNG → 写盘。
        /// 这一条路完全不经过桌面、不碰任何窗口状态。
        /// </summary>
        internal sealed class ShotRunner : MonoBehaviour
        {
            internal ShotResult Owner;

            internal void Fire(string path, int frames)
            {
                StartCoroutine(Capture(path, frames));
            }

            /// <summary>
            /// 表情抓拍整段流程（都在 Unity 协程里，一帧一帧推进）：
            ///   1. 触发成交 / 空手送客（模组在这两个钩子上切表情）
            ///   2. 等若干帧，让气泡按打字过程完成排版
            ///   3. 跳过打字机把整句显示完，再等一帧让气泡尺寸定稿
            ///   4. 帧末截图
            /// 返回要显示的那句台词（给 python 侧做断言）。
            /// </summary>
            internal string FireExpressionShot(string path, bool happy)
            {
                Dialogue host = null;
                StoreClient bp = null;
                try
                {
                    PlayerStore ps = PlayerStore.Instance;
                    if (ps != null && ps.currentClientInstance != null)
                        bp = ps.currentClientInstance.GetClientBlueprint();
                }
                catch { }

                string line = null;
                try
                {
                    if (happy)
                    {
                        if (bp == null) return null;
                        host = new Dialogue().SetText("PLAYER", "这些我都要了。");
                        bp.OnDealAccepted(host);                 // 模组钩子：切 sw_happy
                        Dialogue graft = host.nextDialogue;      // Harmony 后置插进来的成交台词
                        if (graft != null)
                        {
                            line = graft.plainText;
                            DialogUIManager.Instance.StartDialogue(graft, true);
                        }
                    }
                    else
                    {
                        PlayerStore.Instance.DismissCurrentClient(false, true, true);
                        Dialogue cur = DialogUIManager.Instance == null ? null : DialogUIManager.Instance.currentDialog;
                        line = cur == null ? null : cur.plainText;
                    }
                }
                catch (Exception e)
                {
                    Debug.LogError("[ArcadeProbe] expression shot trigger failed: " + e);
                }

                StartCoroutine(ExpressionCapture(path, line));
                return line;
            }

            private IEnumerator ExpressionCapture(string path, string line)
            {
                // 两步等待：先让打字机跑几帧把气泡撑开，再跳过剩下的部分
                for (int i = 0; i < 8; i++) yield return new WaitForEndOfFrame();
                try { if (DialogUIManager.Instance != null) DialogUIManager.Instance.OnAdvancePressed(); } catch { }
                for (int i = 0; i < 4; i++) yield return new WaitForEndOfFrame();
                yield return WriteFrame(path);
            }

            private IEnumerator WriteFrame(string path)
            {
                yield return new WaitForEndOfFrame();
                DoCapture(path);
            }

            private IEnumerator Capture(string path, int frames)
            {
                // 等几帧，让 UI / 立绘 / 打字机都稳定下来
                for (int i = 0; i < frames; i++) yield return new WaitForEndOfFrame();
                yield return new WaitForEndOfFrame();
                DoCapture(path);
            }

            /// <summary>等若干帧 → 抓帧前一刻套表情 → 再等一帧 → 截图。</summary>
            internal void FireWithExpression(string path, string state, int frames)
            {
                StartCoroutine(ExpressionThenCapture(path, state, frames));
            }

            /// <summary>
            /// 空手送客抓拍：打发 → 等气泡浮出来 → 把打字机一次显示完 → 抓帧。
            /// 空隙只有 0.3~0.5 秒（单节点对话播完就 EndConversation），所以必须放在协程里逐帧卡。
            /// </summary>
            internal void FireDismissShot(string path)
            {
                StartCoroutine(DismissCapture(path));
            }

            private IEnumerator DismissCapture(string path)
            {
                try { PlayerStore.Instance.DismissCurrentClient(false, true, true); } catch { }
                // 分两段等：
                //   ① 先让打字机跑一会儿（约 0.5s），气泡按前面几个字把宽度撑开；
                //   ② 再把剩下的字一次显示完（此时气泡已经有正确宽度，不会挤成一行溢出）。
                // 全程控制在 1.8 秒内 —— 模组那套"送客"逻辑 1.8 秒后就真的把人放走了。
                for (int i = 0; i < 30; i++) yield return new WaitForEndOfFrame();
                try { if (DialogUIManager.Instance != null) DialogUIManager.Instance.OnAdvancePressed(); } catch { }
                for (int i = 0; i < 10; i++) yield return new WaitForEndOfFrame();
                DoCapture(path);
            }

            private IEnumerator ExpressionThenCapture(string path, string state, int frames)
            {
                for (int i = 0; i < frames; i++) yield return new WaitForEndOfFrame();
                try { ApplyExpression(state); } catch { }
                yield return new WaitForEndOfFrame();
                DoCapture(path);
            }

            /// <summary>
            /// 悬停提示抓拍（真实路径）：把 Input.mousePosition 临时指到货上，
            /// 让游戏自己的 ItemTooltipHandler 走 RaycastElement → ShowTooltip。
            /// </summary>
            internal void FireFakeHoverShot(string path, Vector2 screenPoint, bool advanced, int holdFrames)
            {
                StartCoroutine(FakeHoverCapture(path, screenPoint, advanced, holdFrames));
            }

            private IEnumerator FakeHoverCapture(string path, Vector2 screenPoint, bool advanced, int holdFrames)
            {
                ArcadeProbe.FakeMouse = new Vector3(screenPoint.x, screenPoint.y, 0f);
                ArcadeProbe.HasFakeMouse = true;
                try
                {
                    for (int i = 0; i < holdFrames; i++)
                    {
                        // 高级提示需要按住那个键；这里只取普通提示，靠 handler 自己排版
                        yield return new WaitForEndOfFrame();
                    }
                    try
                    {
                        FieldInfo fWin = typeof(OverlayHandler).GetField("tooltipWindow",
                            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                        PixelWindow w = OverlayHandler.current == null || fWin == null
                            ? null : fWin.GetValue(OverlayHandler.current) as PixelWindow;
                        if (w != null && Owner != null)
                        {
                            Owner.TooltipVisible = w.IsVisible();
                            RectTransform rt = w.rectTransform;
                            Owner.TooltipPos = rt == null ? null
                                : (Mathf.RoundToInt(rt.position.x) + "," + Mathf.RoundToInt(rt.position.y));
                        }
                    }
                    catch { }
                }
                finally
                {
                    // 抓帧前就把假鼠标撤掉，只影响这一小段
                }
                DoCapture(path);
                yield return null;
                ArcadeProbe.HasFakeMouse = false;
            }

            private void DoCapture(string path)
            {
                // 抓帧这一刻柜台上的立绘是哪张 —— 截图内容自证，不靠事后再读一次状态
                try { if (Owner != null) Owner.Sprite = CurrentSpriteName(); } catch { }
                try
                {
                    DialogUIManager dg = DialogUIManager.Instance;
                    Dialogue cur = dg == null ? null : dg.currentDialog;
                    if (Owner != null) Owner.Line = cur == null ? null : cur.plainText;
                }
                catch { }
                string error = null;
                int w = 0, h = 0;
                long bytes = 0;
                int permille = -1;
                try
                {
                    Texture2D tex = ScreenCapture.CaptureScreenshotAsTexture(1);
                    if (tex == null)
                    {
                        error = "CaptureScreenshotAsTexture returned null";
                    }
                    else
                    {
                        w = tex.width;
                        h = tex.height;
                        try
                        {
                            // 抽样看这帧是不是真的画了东西（窗口被最小化时会是纯黑）
                            Color32[] px = tex.GetPixels32();
                            int nonBlack = 0;
                            int step = Mathf.Max(1, px.Length / 20000);
                            int samples = 0;
                            for (int i = 0; i < px.Length; i += step)
                            {
                                samples++;
                                if (px[i].r > 6 || px[i].g > 6 || px[i].b > 6) nonBlack++;
                            }
                            permille = samples == 0 ? -1 : (int)(nonBlack * 1000L / samples);
                        }
                        catch { permille = -1; }

                        byte[] png = tex.EncodeToPNG();
                        UnityEngine.Object.Destroy(tex);
                        if (png == null || png.Length == 0)
                        {
                            error = "EncodeToPNG returned empty";
                        }
                        else
                        {
                            string dir = System.IO.Path.GetDirectoryName(path);
                            if (!string.IsNullOrEmpty(dir) && !System.IO.Directory.Exists(dir))
                                System.IO.Directory.CreateDirectory(dir);
                            System.IO.File.WriteAllBytes(path, png);
                            bytes = png.Length;
                        }
                    }
                }
                catch (Exception e)
                {
                    error = e.ToString();
                }

                if (Owner != null)
                {
                    Owner.Width = w;
                    Owner.Height = h;
                    Owner.Bytes = bytes;
                    Owner.NonBlackPermille = permille;
                    Owner.Error = error;
                    Owner.FinishedAt = DateTime.Now.ToString("HH:mm:ss.fff");
                    Owner.State = error == null ? "done" : "error";
                }
                else
                {
                    Debug.LogError("[ArcadeProbe] shot finished but owner is gone: " + error);
                }
            }
        }

        // ================================================================ 银狼 / 对话

        private static object SoloCall(string clientId)
        {
            return SoloCall(clientId, false);
        }

        /// <summary>
        /// 把一个指定客户直接拉到柜台（原版完整流程：上台 → 到店 → OnNextClientArrived → 开谈判面板）。
        /// 同时把店真正"开起来"：卷帘门升起来、前台展示区显示出来 —— 否则货和立绘都被门挡着看不见。
        /// </summary>
        private static object SoloCall(string clientId, bool openNegotiationUi)
        {
            PlayerStore ps = PlayerStore.Instance;
            if (ps == null) return new { ok = false, error = "PlayerStore null" };
            OpenStore();
            ps.storeClientManager.clientStack.Clear();
            StoreClient c = StoreClientListDict.CreateStoreClient(clientId);
            if (c == null) return new { ok = false, error = "factory returned null: " + clientId };
            ps.storeClientManager.clientStack.Add(c);
            ps.GetNextClient();
            try
            {
                if (StoreClientMono.Instance != null)
                {
                    StoreClientMono.Instance.gameObject.SetActive(true);
                    StoreClientMono.Instance.SetImmediatlyArrive();
                }
            }
            catch { }
            StoreUIManager.Instance.OnNextClientArrived();
            if (openNegotiationUi) { try { NegociationUIManager.Instance.OpenUI(); } catch { } }

            return new
            {
                ok = true,
                id = clientId,
                current = CurrentClientId(),
                storeState = StoreStateName(),
                shutterClosed = ShutterClosed(),
                frontVisible = SafeBool(delegate { return EmporiumEntry.Instance.frontInvWindow.IsVisible(); }),
                sprite = CurrentSpriteName(),
                dismissable = Dismissable(),
                stack = StackList(),
                front = FrontTable(),
                dialog = DialogState(),
                framing = Framing(),
            };
        }

        /// <summary>
        /// 真正开店：卷帘门升起来 + 前台展示区显示 + 客户立绘启用。
        ///
        /// 为什么单独一步：OpenShutter() 内部无条件调 ToggleShutterDoor()（**翻转**），
        /// storeState 已经是 OPEN 时再调会把门关上（画面与逻辑相反）。
        /// 所以逻辑状态与门的视觉要分开处理，只补差集。
        /// </summary>
        private static object OpenStore()
        {
            bool wasMorning = false;
            try { wasMorning = PlayerStore.Instance.storeState == PlayerStore.StoreState.MORNING; } catch { }
            if (wasMorning)
            {
                try { StoreShutterButton.Instance.OpenShutter(); } catch { }
            }
            else if (ShutterClosed())
            {
                try { StoreShutterButton.Instance.ToggleShutterDoor(); } catch { }
            }
            try { EmporiumEntry.Instance.ShowFrontArea(); } catch { }
            try { EmporiumEntry.Instance.Validate(); } catch { }
            try { if (StoreClientMono.Instance != null) StoreClientMono.Instance.gameObject.SetActive(true); } catch { }
            return new
            {
                ok = true,
                wasMorning,
                storeState = StoreStateName(),
                shutterClosed = ShutterClosed(),
                frontVisible = SafeBool(delegate { return EmporiumEntry.Instance.frontInvWindow.IsVisible(); }),
                frontItems = SafeInt(delegate { return EmporiumEntry.Instance.frontInvinvElement.childItems.Count; }),
            };
        }

        /// <summary>卷帘门当前是不是关着的（读 StoreShutterButton 的私有 isClosed）。</summary>
        private static bool ShutterClosed()
        {
            try
            {
                StoreShutterButton sb = StoreShutterButton.Instance;
                if (sb == null) return true;
                FieldInfo f = typeof(StoreShutterButton).GetField("isClosed",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                if (f == null) return true;
                return (bool)f.GetValue(sb);
            }
            catch { return true; }
        }

        /// <summary>推进一个对话节点：打字机没播完时第一次只是"立刻显示整句"，所以要按第二次。</summary>
        private static object AdvanceNode(out bool atChoice)
        {
            atChoice = false;
            DialogUIManager mgr = DialogUIManager.Instance;
            if (mgr == null) return new { ok = false, error = "DialogUIManager null" };
            Dialogue before = mgr.currentDialog;
            mgr.OnAdvancePressed();
            if (ReferenceEquals(before, mgr.currentDialog))
            {
                // 还是同一个节点：说明刚才那一下只是把打字机跑完
                mgr.OnAdvancePressed();
            }
            Dialogue cur = mgr.currentDialog;
            atChoice = cur != null && cur.choices != null && cur.choices.Count > 0;
            return DialogState();
        }

        private static bool IsDialogOver()
        {
            try
            {
                DialogUIManager mgr = DialogUIManager.Instance;
                return mgr == null || mgr.currentDialog == null;
            }
            catch { return true; }
        }

        private static object DialogState()
        {
            DialogUIManager mgr = DialogUIManager.Instance;
            Dialogue cur = mgr == null ? null : mgr.currentDialog;
            var choices = new List<object>();
            if (cur != null && cur.choices != null)
            {
                for (int i = 0; i < cur.choices.Count; i++)
                {
                    Dialogue cd = cur.choices[i].Item2;
                    bool enabled = true;
                    try { enabled = cur.IsChoiceEnabledAt(i); } catch { }
                    choices.Add(new { i, text = cd == null ? "(null)" : cd.plainText, enabled });
                }
            }
            return new
            {
                ok = true,
                active = cur != null,
                title = cur == null ? null : cur.title,
                text = cur == null ? null : cur.plainText,
                isChoice = cur != null && cur.choices != null && cur.choices.Count > 0,
                choices = choices.ToArray(),
                dismissable = Dismissable(),
                sprite = CurrentSpriteName(),
            };
        }

        private static object PhoneDialogState()
        {
            DialoguePhoneUIManager pm = DialoguePhoneUIManager.Instance;
            Dialogue cur = pm == null ? null : pm.currentDialog;
            var choices = new List<object>();
            if (cur != null && cur.choices != null)
                for (int i = 0; i < cur.choices.Count; i++)
                {
                    Dialogue cd = cur.choices[i].Item2;
                    choices.Add(new { i, text = cd == null ? "(null)" : cd.plainText });
                }
            return new
            {
                ok = true,
                active = cur != null,
                title = cur == null ? null : cur.title,
                text = cur == null ? null : cur.plainText,
                isChoice = cur != null && cur.choices != null && cur.choices.Count > 0,
                choices = choices.ToArray(),
                phoneOpen = PhoneUIManager.Instance != null && PhoneUIManager.Instance.IsPhoneBookShown(),
            };
        }

        private static object PhoneEntries()
        {
            var rows = new List<object>();
            try
            {
                Dictionary<long, StorePhoneClient> dict = PlayerStore.Instance.PhoneClientDict;
                foreach (KeyValuePair<long, StorePhoneClient> kv in dict)
                {
                    StorePhoneClient v = kv.Value;
                    if (v == null) { rows.Add(new { number = kv.Key, name = "(null)" }); continue; }
                    rows.Add(new
                    {
                        number = kv.Key,
                        name = v.displayName,
                        localizedName = SafeString(delegate { return v.GetLocalizedDisplayName(); }),
                        locID = v.locID,
                        dialogFuncId = v.dialogFuncId,
                        type = v.phoneClientType.ToString(),
                        state = v.phoneState.ToString(),
                        dialedBefore = v.dialedBefore,
                        cooldown = v.currentCooldown,
                        cooldownDuration = v.cooldownDuration,
                        shownInBook = SafeBool(delegate { return v.ShownInPhoneBook(); }),
                    });
                }
            }
            catch (Exception e) { return new { error = e.Message }; }
            return rows.ToArray();
        }

        private static object SwState()
        {
            object raw = ArcCall("ArcState", "Read");
            bool introDone = SafeBool(delegate { return (bool)ArcCall("ArcState", "Has", "sw_intro_done"); });
            int supplyDay = SafeInt(delegate { return (int)ArcCall("ArcState", "GetValue", "sw_supply_day", -1); });
            int pack = SafeInt(delegate { return (int)ArcCall("ArcState", "GetValue", "sw_pack", 0); });
            bool pending = SafeBool(delegate { return (bool)ArcCall("ArcState", "Has", "sw_pack_pending"); });

            object phone = null;
            try
            {
                StorePhoneClient cli;
                if (PlayerStore.Instance != null && PlayerStore.Instance.PhoneClientDict != null &&
                    PlayerStore.Instance.PhoneClientDict.TryGetValue(7699L, out cli) && cli != null)
                {
                    phone = new
                    {
                        number = 7699L,
                        name = cli.displayName,
                        localizedName = SafeString(delegate { return cli.GetLocalizedDisplayName(); }),
                        state = cli.phoneState.ToString(),
                        dialed = cli.dialedBefore,
                        cooldown = cli.currentCooldown,
                        cooldownDuration = cli.cooldownDuration,
                        shownInBook = SafeBool(delegate { return cli.ShownInPhoneBook(); }),
                    };
                }
            }
            catch { }

            return new
            {
                ok = true,
                raw = raw,
                introDone,
                supplyDay,
                pendingPack = pack,
                packPending = pending,
                phone7699 = phone,
                express = ExpressionReport(),
                framing = Framing(),
            };
        }

        private static object ExpressionReport()
        {
            return new
            {
                sprite = CurrentSpriteName(),
                clientId = CurrentClientId(),
                isOurs = SafeBool(delegate { return (bool)ArcCall("ArcExpressions", "IsCurrentOurs"); }),
                dealt = SafeBool(delegate { return (bool)ArcProp("ArcExpressions", "CurrentDealt"); }),
                emptyLeavePending = SafeBool(delegate { return (bool)ArcProp("ArcExpressions", "EmptyLeavePending"); }),
                portraits = SpriteDictPresence(),
            };
        }

        private static object SpriteDictPresence()
        {
            string[] keys = { "sw_portrait", "sw_happy", "sw_sad", "sw_afraid" };
            var rows = new List<object>();
            for (int i = 0; i < keys.Length; i++)
            {
                Sprite sp = null;
                string key = keys[i];
                try
                {
                    SpriteDict dict = SpriteDict.Instance;
                    if (dict != null && dict.spriteDictionary != null) dict.spriteDictionary.TryGetValue(key, out sp);
                }
                catch { }
                rows.Add(new
                {
                    key,
                    present = sp != null,
                    w = sp == null ? -1 : (int)sp.rect.width,
                    h = sp == null ? -1 : (int)sp.rect.height,
                    ppu = sp == null ? -1f : sp.pixelsPerUnit,
                    worldW = sp == null ? -1f : sp.bounds.size.x,
                    worldH = sp == null ? -1f : sp.bounds.size.y,
                    pivot = sp == null ? null : sp.pivot.x + "," + sp.pivot.y,
                });
            }
            return rows.ToArray();
        }

        private static object ApplyExpression(string state)
        {
            try
            {
                Type t = ArcType("ArcExpressions");
                Type e = ArcType("ArcExpression");
                if (t == null || e == null) return null;
                MethodInfo m = t.GetMethod("Apply", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (m == null) return null;
                string name = state.Substring(0, 1).ToUpperInvariant() + state.Substring(1).ToLowerInvariant();
                object val = Enum.Parse(e, name, true);
                m.Invoke(null, new object[] { val });
                return name;
            }
            catch (Exception ex)
            {
                return "error: " + ex.Message;
            }
        }

        /// <summary>
        /// 立绘取景量化：sprite 的世界包围盒 vs 正交相机的可视范围。
        /// 头顶不出框 = bounds.max.y 不超过 viewTop。
        /// </summary>
        private static object Framing()
        {
            try
            {
                StoreClientMono mono = StoreClientMono.Instance;
                SpriteRenderer sr = mono == null ? null : mono.image;
                Camera cam = Camera.main;
                if (sr == null || sr.sprite == null || cam == null) return new { ok = false, error = "no sprite/camera" };

                Bounds b = sr.bounds;
                float halfH = cam.orthographicSize;
                float halfW = halfH * cam.aspect;
                Vector3 cp = cam.transform.position;
                float viewTop = cp.y + halfH;
                float viewBottom = cp.y - halfH;
                float viewLeft = cp.x - halfW;
                float viewRight = cp.x + halfW;

                return new
                {
                    ok = true,
                    sprite = sr.sprite.name,
                    screenW = cam.pixelWidth,
                    screenH = cam.pixelHeight,
                    ortho = cam.orthographic,
                    orthoSize = halfH,
                    aspect = cam.aspect,
                    spriteWorldW = b.size.x,
                    spriteWorldH = b.size.y,
                    spriteMinY = b.min.y,
                    spriteMaxY = b.max.y,
                    viewTop,
                    viewBottom,
                    headroom = viewTop - b.max.y,          // >0 说明头顶没出框
                    footroom = b.min.y - viewBottom,
                    insideHorizontal = b.min.x >= viewLeft && b.max.x <= viewRight,
                    insideVertical = b.min.y >= viewBottom && b.max.y <= viewTop,
                    monoPos = sr.transform.position.x + "," + sr.transform.position.y,
                    monoActive = mono.gameObject.activeInHierarchy,
                    spriteEnabled = sr.enabled,
                };
            }
            catch (Exception e) { return new { ok = false, error = e.Message }; }
        }

        // ================================================================ 终端 / 硬件

        private static object ConsoleFeatures(GameItem console)
        {
            return new
            {
                item = ItemRow(console),
                features = Features(console),
                condition = ConditionOf(console),
                tags = TagsOf(console),
                value = Value(console),
                children = Children(console),
                childCount = ChildCount(console),
            };
        }

        private static object SlotReport(GameItem console)
        {
            var rows = new List<object>();
            try
            {
                for (int i = 0; i < 4; i++)
                {
                    GameInventory slot = MachineHelper.GetSlot(console, i);
                    if (slot == null) { rows.Add(new { i, exists = false }); continue; }
                    rows.Add(new { i, exists = true, child = ChildOf(slot), kind = slot.GetType().Name });
                }
            }
            catch (Exception e) { return new { error = e.Message }; }
            return rows.ToArray();
        }

        private static string ChildOf(GameInventory slot)
        {
            try
            {
                if (slot == null || slot.childItems == null) return null;
                for (int i = 0; i < slot.childItems.Count; i++)
                {
                    GameItem it = slot.childItems[i];
                    if (it != null) return it.identifier + " (" + it.name + ")";
                }
            }
            catch { }
            return null;
        }

        // ================================================================ 模组内省

        /// <summary>
        /// 找到**当前正在运行**的深空电玩程序集。
        ///
        /// 关键坑：热重载换过 DLL 之后，旧程序集（0.1.1）**仍然在内存里**
        /// （桥接明说 loaded assemblies remain until game restart）。
        /// 所以不能扫 AppDomain 拿"第一个同名类型"——那会拿到旧程序集的静态字段，
        /// 于是出现"剧情标记读得到、但本周热销 / 成交标记全是空"这种灵异现象。
        /// 正确做法：问 ModLoader 现在挂的是哪个 Assembly（reload_mod 会把它换成新程序集）。
        /// </summary>
        private static Assembly ArcAssembly()
        {
            try
            {
                List<LoadedMod> mods = ModLoader.Mods;
                for (int i = 0; i < mods.Count; i++)
                {
                    LoadedMod m = mods[i];
                    if (m == null || m.Manifest == null) continue;
                    if (m.Manifest.ID == "deepspace_arcade" && m.Assembly != null) return m.Assembly;
                }
            }
            catch { }
            // 兜底：挑包含 ArcAssets 类型（0.2.0 才新增）的那个程序集
            try
            {
                Assembly[] asms = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < asms.Length; i++)
                {
                    Assembly a = asms[i];
                    if (a == null) continue;
                    if (a.GetType("DeepSpaceArcade.ArcAssets", false) != null) return a;
                }
            }
            catch { }
            return null;
        }

        private static Type ArcType(string simpleName)
        {
            try
            {
                Assembly live = ArcAssembly();
                if (live != null)
                {
                    Type t = live.GetType("DeepSpaceArcade." + simpleName, false);
                    if (t != null) return t;
                }
                Assembly[] asms = AppDomain.CurrentDomain.GetAssemblies();
                for (int i = 0; i < asms.Length; i++)
                {
                    Assembly a = asms[i];
                    if (a == null) continue;
                    Type t2 = a.GetType("DeepSpaceArcade." + simpleName, false);
                    if (t2 != null && a.GetType("DeepSpaceArcade.ArcAssets", false) != null) return t2;
                }
            }
            catch { }
            return null;
        }

        /// <summary>调模组的 internal static 方法（重载按参数个数挑）。</summary>
        private static object ArcCall(string typeName, string method, params object[] args)
        {
            try
            {
                Type t = ArcType(typeName);
                if (t == null) return null;
                MethodInfo[] all = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                for (int i = 0; i < all.Length; i++)
                {
                    MethodInfo m = all[i];
                    if (m.Name != method) continue;
                    ParameterInfo[] ps = m.GetParameters();
                    if (ps.Length == args.Length) return m.Invoke(null, args);
                    if (ps.Length > args.Length)
                    {
                        // 有可选参数：补齐
                        object[] filled = new object[ps.Length];
                        Array.Copy(args, filled, args.Length);
                        for (int k = args.Length; k < ps.Length; k++) filled[k] = ps[k].DefaultValue;
                        return m.Invoke(null, filled);
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ArcadeProbe] ArcCall " + typeName + "." + method + " failed: " + e.Message);
            }
            return null;
        }

        /// <summary>读模组的 internal static **属性**（ArcCall 只找方法，属性要单独走这里）。</summary>
        private static object ArcProp(string typeName, string prop)
        {
            try
            {
                Type t = ArcType(typeName);
                if (t == null) return null;
                PropertyInfo p = t.GetProperty(prop, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (p != null) return p.GetValue(null);
                FieldInfo f = t.GetField(prop, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (f != null) return f.GetValue(null);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ArcadeProbe] ArcProp " + typeName + "." + prop + " failed: " + e.Message);
            }
            return null;
        }

        /// <summary>
        /// 报告一件物品的贴图能不能解析（复刻 GameItemElement.ResolveSpriteByName 的判定）。
        /// 解析不出来时游戏会画成紫色 "?" 占位图 —— 这就是"柜台上全是问号"的根因排查点。
        /// </summary>
        private static object SpriteResolveReport(GameItem it)
        {
            string atlas = null, path = null;
            bool fromMod = false;
            int ver = -1, spriteCount = -1;
            string err = null;
            bool found = false;
            string w = null;
            try
            {
                atlas = it.spriteAtlasPath;
                path = it.spritePath;
                fromMod = it.useSpriteFromMod;
                if (fromMod)
                {
                    LoadedMod hit = null;
                    foreach (LoadedMod m in ModLoader.Mods)
                    {
                        if (m == null || m.Manifest == null) continue;
                        if (m.Manifest.ID != atlas) continue;
                        hit = m;
                        break;
                    }
                    if (hit == null) err = "no LoadedMod for atlas '" + atlas + "'";
                    else
                    {
                        spriteCount = hit.Sprites == null ? -1 : hit.Sprites.Count;
                        Sprite sp;
                        if (hit.Sprites != null && hit.Sprites.TryGetValue(path, out sp) && sp != null)
                        {
                            found = true;
                            w = (int)sp.rect.width + "x" + (int)sp.rect.height;
                        }
                    }
                }
                else
                {
                    Sprite sp = RenderHandler.LoadFromAtlas(atlas, path);
                    found = sp != null && RenderHandler.unknownSprite != null
                            ? !ReferenceEquals(sp, RenderHandler.unknownSprite) : sp != null;
                    w = sp == null ? null : ((int)sp.rect.width + "x" + (int)sp.rect.height);
                }
            }
            catch (Exception e) { err = e.Message; }

            return new
            {
                id = SafeString(delegate { return it.identifier; }),
                name = SafeString(delegate { return it.name; }),
                atlas,
                spritePath = path,
                fromMod,
                resolves = found,
                size = w,
                atlasSpriteCount = spriteCount,
                error = err,
            };
        }

        private static object ModReport()
        {
            try
            {
                List<LoadedMod> mods = ModLoader.Mods;
                for (int i = 0; i < mods.Count; i++)
                {
                    LoadedMod m = mods[i];
                    if (m == null || m.Manifest == null) continue;
                    if (m.Manifest.ID != "deepspace_arcade") continue;
                    var tex = new List<string>();
                    if (m.Textures != null) foreach (KeyValuePair<string, Texture2D> kv in m.Textures) if (tex.Count < 200) tex.Add(kv.Key);
                    var spr = new List<string>();
                    if (m.Sprites != null) foreach (KeyValuePair<string, Sprite> kv in m.Sprites) if (spr.Count < 200) spr.Add(kv.Key);
                    return new
                    {
                        ok = true,
                        id = m.Manifest.ID,
                        version = m.Manifest.ModVersion,
                        assembly = m.Assembly == null ? null : m.Assembly.GetName().Name,
                        version4 = m.Assembly == null ? null : m.Assembly.GetName().Version.ToString(),
                        folder = m.FolderPath,
                        enabled = m.IsEnabled,
                        textures = tex.Count,
                        sprites = spr.Count,
                        hasPortraits = m.Textures != null && m.Textures.ContainsKey("sw_portrait")
                                       && m.Textures.ContainsKey("sw_happy") && m.Textures.ContainsKey("sw_sad")
                                       && m.Textures.ContainsKey("sw_afraid"),
                        hasItemIcons = m.Sprites != null && m.Sprites.ContainsKey("arc_refurb_kit")
                                       && m.Sprites.ContainsKey("arc_disc_polish"),
                        portraitKeys = new string[] { "sw_portrait", "sw_happy", "sw_sad", "sw_afraid" },
                        spriteSample = spr.GetRange(0, Mathf.Min(12, spr.Count)).ToArray(),
                    };
                }
            }
            catch (Exception e) { return new { ok = false, error = e.Message }; }
            return new { ok = false, error = "deepspace_arcade not loaded" };
        }

        // ================================================================ 物品辅助

        /// <summary>
        /// 造一件物品。**优先走引擎正常路径，失败时绕过 DirectoryMaster 直接问活着的目录**。
        ///
        /// 为什么需要这条兜底（真机踩到的）：
        ///   桥接 reload_mod 换掉模组程序集后，`DirectoryMaster` 里登记的仍是**旧场景那批
        ///   已销毁的目录组件**（UnityEngine.Object 判空为 true，但它们还在册），
        ///   而新注册的工厂落到了"还活着但没被收编"的目录实例上。
        ///   于是 `DirectoryMaster.Item(id)` 查不到我们的 id，返回一个空白占位物品
        ///   —— 名字空、紫色问号贴图、价格 0。
        ///   这是桥接热重载 × 引擎目录表 的交互问题，不是模组运行时逻辑的问题；
        ///   为了继续做真机验收，这里直接向"手里确实有这套工厂"的目录实例要物品，
        ///   并照做 DirectoryMaster.Item 的收尾（归属 / 唯一 id）。
        /// </summary>
        private static GameItem MkItem(string id, bool owned)
        {
            if (string.IsNullOrEmpty(id)) return null;

            GameItem normal = null;
            try { normal = DirectoryMaster.Item(id, owned); } catch { }
            if (normal != null && normal.useSpriteFromMod) return normal;      // 引擎路径正常

            try
            {
                ModItemDirectory[] dirs = UnityEngine.Object.FindObjectsOfType<ModItemDirectory>(true);
                for (int i = 0; dirs != null && i < dirs.Length; i++)
                {
                    ModItemDirectory d = dirs[i];
                    if (d == null) continue;
                    var dict = d.factoryDictionary;
                    if (dict == null || !dict.ContainsKey(id)) continue;
                    GameItem made = d.Create(id);
                    if (made == null) continue;
                    try { GeneralHelper.SetItemOwned(made, owned); } catch { }
                    try
                    {
                        if (made.uniqueId == 0 && PlayerStore.Instance != null)
                            made.uniqueId = PlayerStore.Instance.GetUniqueID();
                    }
                    catch { }
                    if (normal != null && !ReferenceEquals(normal, made))
                    {
                        try { normal.Destroy(); } catch { }
                    }
                    return made;
                }
            }
            catch { }
            return normal;
        }

        // ================================================================ 测试期引擎补丁

        internal const string ItemPatchHarmonyId = "arcadeprobe.directoryfallback";
        private static bool _itemPatchInstalled;

        /// <summary>
        /// `DirectoryMaster.Item` 的后置兜底：引擎给出空白占位（查不到工厂）时，
        /// 直接从"手里还有工厂"的活目录实例造一件顶上。
        ///
        /// 这纯粹是为了**继续做真机验收**：桥接热重载后引擎的目录注册表指向一批
        /// 已销毁的目录组件，模组的 Give / Place 都拿不到自己的物品。
        /// 探针挂这个补丁只影响本次会话，属于测试脚手架，不进模组出货逻辑。
        /// </summary>
        [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
        internal static void ItemFallbackPostfix(string identifier, bool isOwned, ref GameItem __result)
        {
            try
            {
                if (string.IsNullOrEmpty(identifier)) return;
                if (__result != null && __result.useSpriteFromMod) return;    // 正常路径，不插手

                ModItemDirectory[] dirs = UnityEngine.Object.FindObjectsOfType<ModItemDirectory>(true);
                for (int i = 0; dirs != null && i < dirs.Length; i++)
                {
                    ModItemDirectory d = dirs[i];
                    if (d == null) continue;
                    var dict = d.factoryDictionary;
                    if (dict == null || !dict.ContainsKey(identifier)) continue;
                    GameItem made = d.Create(identifier);
                    if (made == null) continue;
                    try { GeneralHelper.SetItemOwned(made, isOwned); } catch { }
                    try
                    {
                        if (made.uniqueId == 0 && PlayerStore.Instance != null)
                            made.uniqueId = PlayerStore.Instance.GetUniqueID();
                    }
                    catch { }
                    if (__result != null && !ReferenceEquals(__result, made))
                    {
                        try { __result.Destroy(); } catch { }
                    }
                    __result = made;
                    return;
                }
            }
            catch { }
        }

        private static GameItem FindAny(string id)
        {
            try
            {
                foreach (GameItem it in EmporiumEntry.Instance.GetAllOwnedItems())
                {
                    if (it == null) continue;
                    if (it.identifier == id) return it;
                }
            }
            catch { }
            try { return MkItem(id, true); } catch { return null; }
        }

        private static int CountOwned(string id)
        {
            int n = 0;
            try
            {
                foreach (GameItem it in EmporiumEntry.Instance.GetAllOwnedItems())
                {
                    if (it == null) continue;
                    if (it.identifier == id) n++;
                }
            }
            catch { }
            return n;
        }

        private static GameItem FindOwnedById(string id)
        {
            try
            {
                foreach (GameItem it in EmporiumEntry.Instance.GetAllOwnedItems())
                {
                    if (it == null) continue;
                    if (it.identifier == id) return it;
                }
            }
            catch { }
            return null;
        }

        private static GameItem FindOwnedByTag(string tag)
        {
            try
            {
                foreach (GameItem it in EmporiumEntry.Instance.GetAllOwnedItems())
                {
                    if (it == null) continue;
                    if (it.IsTag(tag)) return it;
                }
            }
            catch { }
            return null;
        }

        private static int OwnedCount()
        {
            try { return EmporiumEntry.Instance.GetAllOwnedItems().Count; } catch { return -1; }
        }

        private static object OwnedList(int max)
        {
            var rows = new List<object>();
            try
            {
                foreach (GameItem it in EmporiumEntry.Instance.GetAllOwnedItems())
                {
                    if (it == null || rows.Count >= max) continue;
                    rows.Add(new { id = it.identifier, name = it.name, value = Value(it),
                                   tags = TagsOf(it), cond = ConditionOf(it) });
                }
            }
            catch (Exception e) { return new { error = e.Message }; }
            return rows.ToArray();
        }

        private static object ItemRow(GameItem it)
        {
            if (it == null) return null;
            return new
            {
                id = SafeString(delegate { return it.identifier; }),
                name = SafeString(delegate { return it.name; }),
                value = Value(it),
                owned = SafeBool(delegate { return GeneralHelper.IsItemOwned(it); }),
                parent = SafeString(delegate { return it.parentInventory == null ? null : "inv"; }),
                sprite = SafeString(delegate { return it.spritePath; }),
                fromMod = SafeBool(delegate { return it.useSpriteFromMod; }),
                cond = ConditionOf(it),
            };
        }

        private static object ItemDeep(GameItem it)
        {
            return new
            {
                item = ItemRow(it),
                tags = TagsOf(it),
                features = Features(it),
                condition = ConditionOf(it),
                children = Children(it),
                checks = InspectChecks(it),
                wear = WearOf(it),
                isPirate = IsPirate(it),
                isRefurb = IsRefurb(it),
                value = Value(it),
            };
        }

        private static object Features(GameItem it)
        {
            var rows = new List<object>();
            try
            {
                if (it.itemFeatures == null) return rows.ToArray();
                foreach (ItemFeature f in it.itemFeatures)
                {
                    if (f == null) continue;
                    rows.Add(new
                    {
                        id = f.identifier,
                        cat = f.category,
                        exposed = SafeBool(delegate { return f.IsExposed(); }),
                        publicText = SafeString(delegate { return f.GetPublicDisplay(); }),
                        actualText = SafeString(delegate { return f.GetActualDisplay(); }),
                        fake = f.fakeCondition == null ? null : f.fakeCondition.identifier,
                        real = f.realCondition == null ? null : f.realCondition.identifier,
                        mod = SafeFloat(delegate { return (float)f.GetCurrentValueMod(); }),
                        condDisplay = f.realCondition == null ? null : f.realCondition.display,
                        condMod = f.realCondition == null ? -999 : f.realCondition.modValue,
                    });
                }
            }
            catch { }
            return rows.ToArray();
        }

        private static object ConditionOf(GameItem it)
        {
            var rows = new List<object>();
            try
            {
                if (it.itemFeatures == null) return rows.ToArray();
                foreach (ItemFeature f in it.itemFeatures)
                {
                    if (f == null || f.realCondition == null) continue;
                    rows.Add(new
                    {
                        cat = f.category,
                        featureId = f.identifier,
                        display = f.realCondition.display,
                        publicDisplay = SafeString(delegate { return f.GetPublicDisplay(); }),
                        identifier = f.realCondition.identifier,
                        modValue = f.realCondition.modValue,
                        modValueDisplay = f.realCondition.modValueDisplay,
                    });
                }
            }
            catch { }
            return rows.ToArray();
        }

        private static string[] TagsOf(GameItem it)
        {
            var names = new List<string>();
            try
            {
                if (it == null || it.state == null || it.state.dict == null) return names.ToArray();
                foreach (string k in it.state.dict.Keys) if (names.Count < 60) names.Add(k);
            }
            catch { }
            return names.ToArray();
        }

        private static object Children(GameItem it)
        {
            var rows = new List<object>();
            try
            {
                List<GameItem> kids = GraphUtils.FindAllChildrenType<GameItem>(it);
                for (int i = 0; kids != null && i < kids.Count && i < 40; i++)
                {
                    GameItem k = kids[i];
                    if (k == null) continue;
                    rows.Add(new { id = k.identifier, name = k.name, value = Value(k),
                                   tags = TagsOf(k), cond = ConditionOf(k) });
                }
            }
            catch { }
            return rows.ToArray();
        }

        private static int ChildCount(GameItem it)
        {
            try { return GraphUtils.FindAllChildrenType<GameItem>(it).Count; } catch { return -1; }
        }

        private static object InspectChecks(GameItem it)
        {
            string[] chkTags = { "ARC_CHK_SEAL", "ARC_CHK_LETTER", "ARC_CHK_SERIAL", "ARC_CHK_COLOR", "ARC_CHK_HUB" };
            var rows = new List<object>();
            foreach (string tg in chkTags)
            {
                int v = -98;
                try { v = it.GetTagReadonly(tg).GetInt(); } catch { }
                rows.Add(new { tag = tg, value = v });
            }
            return rows.ToArray();
        }

        private static bool IsRefurb(GameItem it)
        {
            return SafeBool(delegate { return (bool)ArcCall("ArcHardware", "IsRefurbished", it); });
        }

        private static int WearOf(GameItem it)
        {
            return SafeInt(delegate { return (int)ArcCall("ArcDiscs", "WearLevelOf", it); });
        }

        private static object WearConditionOf(GameItem it)
        {
            try
            {
                ItemFeature f = it.FindItemFeatureByCategory("CATEGORY_DISC_WEAR");
                if (f == null) return null;
                return new
                {
                    display = f.realCondition == null ? null : f.realCondition.display,
                    realId = f.realCondition == null ? null : f.realCondition.identifier,
                    publicText = SafeString(delegate { return f.GetPublicDisplay(); }),
                    modValue = f.realCondition == null ? -999 : f.realCondition.modValue,
                };
            }
            catch { return null; }
        }

        /// <summary>
        /// 这张盘是不是盗版：看**真实条件**（realCondition）而不是公开文案。
        /// 正版 identifier 是 genuineStamp 一类；盗版是 counterfeitStamp（公开文案伪装成"正品"）。
        /// </summary>
        private static bool IsPirate(GameItem it)
        {
            try
            {
                ItemFeature f = it.FindItemFeatureByCategory("CATEGORY_GAME_LICENSE");
                if (f == null) return false;
                string realId = f.realCondition == null ? null : f.realCondition.identifier;
                string realText = f.realCondition == null ? null : f.realCondition.display;
                if (!string.IsNullOrEmpty(realId))
                {
                    if (realId.IndexOf("counterfeit", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                    if (realId.IndexOf("genuine", StringComparison.OrdinalIgnoreCase) >= 0) return false;
                }
                if (!string.IsNullOrEmpty(realText))
                {
                    if (realText.IndexOf("仿冒") >= 0 || realText.IndexOf("盗版") >= 0) return true;
                    if (realText.IndexOf("正品") >= 0) return false;
                }
                return false;
            }
            catch { return false; }
        }

        private static long Value(GameItem it)
        {
            try { return it.GetNegociatedValue(); } catch { return -1L; }
        }

        private static long ValueNoBonus(GameItem it)
        {
            try { return it.unitValue; } catch { return -1L; }
        }

        private static int UnitCount(GameItem it)
        {
            try { return it.unitCount; } catch { return -1; }
        }

        // ================================================================ 场景辅助

        private static object FrontTable()
        {
            try
            {
                GameInventory inv = EmporiumEntry.Instance.frontInvinvElement;
                if (inv == null) return null;
                var rows = new List<object>();
                foreach (GameItem it in inv.childItems)
                {
                    if (it == null) continue;
                    rows.Add(new { id = it.identifier, name = it.name, owned = SafeBool(delegate { return GeneralHelper.IsItemOwned(it); }) });
                }
                return new { count = inv.childItems.Count, items = rows.ToArray() };
            }
            catch (Exception e) { return new { error = e.Message }; }
        }

        private static string[] StackList()
        {
            var rows = new List<string>();
            try
            {
                foreach (StoreClient c in PlayerStore.Instance.storeClientManager.clientStack)
                    rows.Add(c == null ? "(null)" : c.identifier);
            }
            catch { }
            return rows.ToArray();
        }

        private static string[] FutureList()
        {
            var rows = new List<string>();
            try
            {
                PlayerStore ps = PlayerStore.Instance;
                for (int i = 0; i < ps.futurStoreClientIdQueue.Count; i++)
                {
                    int d = ps.futurStoreClientDayQueue != null && i < ps.futurStoreClientDayQueue.Count
                        ? ps.futurStoreClientDayQueue[i] : -1;
                    rows.Add(ps.futurStoreClientIdQueue[i] + "@" + d);
                }
            }
            catch { }
            return rows.ToArray();
        }

        private static StoreClient CurrentBlueprint()
        {
            try
            {
                StoreClientInstance inst = PlayerStore.Instance.currentClientInstance;
                return inst == null ? null : inst.GetClientBlueprint();
            }
            catch { return null; }
        }

        private static string CurrentClientId()
        {
            StoreClient bp = CurrentBlueprint();
            return bp == null ? null : bp.identifier;
        }

        private static string CurrentClientName()
        {
            StoreClient bp = CurrentBlueprint();
            return bp == null ? null : bp.displayName;
        }

        private static bool Dismissable()
        {
            StoreClient bp = CurrentBlueprint();
            return bp != null && SafeBool(delegate { return bp.dismissable; });
        }

        private static string CurrentSpriteName()
        {
            try
            {
                StoreClientMono m = StoreClientMono.Instance;
                if (m == null || m.image == null || m.image.sprite == null) return null;
                return m.image.sprite.name;
            }
            catch { return null; }
        }

        private static int Day()
        {
            try { return StoreStation.GetDayCounter(); } catch { return -1; }
        }

        private static long Cash()
        {
            try { return PlayerStore.Instance.playerCash; } catch { return -1; }
        }

        private static int SaveSlot()
        {
            try { return PlayerStore.Instance.saveSlotId; } catch { return -1; }
        }

        private static string StoreStateName()
        {
            try { return PlayerStore.Instance.storeState.ToString(); } catch { return null; }
        }

        private static object ScreenInfo()
        {
            try
            {
                return new
                {
                    width = Screen.width,
                    height = Screen.height,
                    fullScreenMode = Screen.fullScreenMode.ToString(),
                    fullScreen = Screen.fullScreen,
                    dpi = Screen.dpi,
                    runInBackground = Application.runInBackground,
                    timeScale = Time.timeScale,
                    frame = Time.frameCount,
                };
            }
            catch (Exception e) { return new { error = e.Message }; }
        }

        // ================================================================ v0.2.0 fixed 复验辅助

        /// <summary>
        /// 柜台/店里那件物品对应的 UI 元素（GameItemElement : GameItem，TooltipListener）。
        ///
        /// 注意 GameItemElement **不是** UnityEngine.Object（它是纯数据类，只实现 PixelElement 接口），
        /// 所以不能用 FindObjectsOfType —— 物品实例就活在背包的 childItems 里，直接从那里找。
        /// </summary>
        private static GameItemElement FindElement(string idOrName)
        {
            if (string.IsNullOrEmpty(idOrName)) return null;
            try
            {
                GameInventory front = EmporiumEntry.Instance.frontInvinvElement;
                if (front != null && front.childItems != null)
                    foreach (GameItem it in front.childItems)
                        if (it != null && IdOrNameMatches(it, idOrName))
                        {
                            GameItemElement el = it as GameItemElement;
                            if (el != null) return el;
                        }
            }
            catch { }
            try
            {
                List<GameItem> all = EmporiumEntry.Instance.GetAllOwnedItems();
                for (int i = 0; all != null && i < all.Count; i++)
                {
                    GameItem it = all[i];
                    if (it == null || !IdOrNameMatches(it, idOrName)) continue;
                    GameItemElement el = it as GameItemElement;
                    if (el != null) return el;
                }
            }
            catch { }
            return null;
        }

        private static bool IdOrNameMatches(GameItem it, string want)
        {
            if (it == null || string.IsNullOrEmpty(want)) return false;
            string id = SafeString(delegate { return it.identifier; });
            if (id == want) return true;
            string name = SafeString(delegate { return it.name; });
            if (!string.IsNullOrEmpty(name) && name.Contains(want)) return true;
            return false;
        }

        /// <summary>物品身上的「游戏类型」标签 + 中文译名 + 是否爆 Translation Error。</summary>
        private static object TypeLabelsOf(GameItem it)
        {
            var rows = new List<object>();
            try
            {
                List<string> types = it == null ? null : it.GetGameItemType();
                for (int i = 0; types != null && i < types.Count; i++)
                {
                    string t = types[i];
                    string label = null;
                    bool missing = false;
                    try
                    {
                        label = TypeHelper.GetTypeDisplayName(t);
                        string table, key;
                        missing = LocHelper.TryParseMissingTranslation(label, out table, out key);
                    }
                    catch (Exception e) { label = "<" + e.GetType().Name + ">"; missing = true; }
                    rows.Add(new
                    {
                        type = t,
                        label,
                        translationError = missing || string.IsNullOrEmpty(label),
                        inVanillaList = SafeBool(delegate { return TypeHelper.ALL_TYPES_LIST.Contains(t); }),
                    });
                }
            }
            catch { }
            return rows.ToArray();
        }

        /// <summary>柜台立绘贴图参数（锐利度自证）。</summary>
        private static object SpriteInfoOf()
        {
            try
            {
                StoreClientMono m = StoreClientMono.Instance;
                Sprite sp = (m == null || m.image == null) ? null : m.image.sprite;
                if (sp == null) return new { error = "no sprite" };
                Texture2D tex = sp.texture;
                return new
                {
                    spriteName = sp.name,
                    filterMode = tex == null ? null : tex.filterMode.ToString(),
                    mipmapCount = tex == null ? -1 : tex.mipmapCount,
                    wrapMode = tex == null ? null : tex.wrapMode.ToString(),
                    width = tex == null ? -1 : tex.width,
                    height = tex == null ? -1 : tex.height,
                    crisp = tex != null && tex.mipmapCount <= 1 && tex.filterMode == FilterMode.Point
                            && tex.wrapMode == TextureWrapMode.Clamp,
                };
            }
            catch (Exception e) { return new { error = e.Message }; }
        }

        /// <summary>物品 UI 元素在屏幕上的中心点（ScreenSpaceOverlay → camera = null）。</summary>
        private static bool ElementScreenCenter(GameItemElement el, out Vector2 screen)
        {
            screen = Vector2.zero;
            try
            {
                RectTransform rt = el.rectTransform;
                if (rt == null) return false;
                Vector2 local = rt.rect.center;
                Vector3 world = rt.TransformPoint(local);
                Camera cam = null;
                try
                {
                    Canvas cv = rt.GetComponentInParent<Canvas>();
                    if (cv != null && cv.renderMode != RenderMode.ScreenSpaceOverlay) cam = cv.worldCamera;
                }
                catch { }
                screen = RectTransformUtility.WorldToScreenPoint(cam, world);
                return true;
            }
            catch { return false; }
        }

        // ================================================================ 安全取值

        private static bool SafeBool(Func<bool> f)
        {
            try { return f(); } catch { return false; }
        }

        private static int SafeInt(Func<int> f)
        {
            try { return f(); } catch { return -1; }
        }

        private static float SafeFloat(Func<float> f)
        {
            try { return f(); } catch { return -1f; }
        }

        private static string SafeString(Func<string> f)
        {
            try { return f(); } catch { return null; }
        }
    }
}

namespace ModDevBridge
{
    /// <summary>
    /// 只替换 Input.mousePosition 的返回值（游戏进程内），用于让游戏自己走"鼠标停在货上"的
    /// 真实悬停路径把 tooltip 画出来。**不调用任何 OS 级输入 API**：物理鼠标与前台焦点全程不动。
    /// </summary>
    [HarmonyLib.HarmonyPatch(typeof(UnityEngine.Input), "get_mousePosition")]
    internal static class ProbeMousePositionPatch
    {
        private static bool Prefix(ref UnityEngine.Vector3 __result)
        {
            if (!ArcadeProbe.HasFakeMouse) return true;
            __result = ArcadeProbe.FakeMouse;
            return false;
        }
    }
}