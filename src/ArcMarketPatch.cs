using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;

namespace DeepSpaceArcade
{
    // ==================================================================== 窄织入工具箱
    /// <summary>
    /// 市场/报纸在宿主上的四条**真实调用点**，全部用「原位替换成同栈签名 static wrapper」的做法：
    ///
    ///   · <c>NewsUIManager.PopulateUI</c> 里那句 <c>GetActiveEvents()</c>（callvirt）
    ///     → <see cref="ArcMarket.PopulateSource"/>：调一次原生，再按稳定分区重排；
    ///   · <c>StoreEventManager.HandleNewEventNormale</c> 里那句 <c>PickRandomEventByType(NORMALE)</c>（call）
    ///     → <see cref="ArcMarket.DrawDailyNormal"/>：只给这一次候选加低迷蓝图，照原生抽；
    ///   · <c>StoreEventManager.HandleFuturEvent</c> 里那句 <c>ActivateEvent(ev,false,false)</c>（call）
    ///     → <see cref="ArcMarket.ActivateFromFutureQueue"/>：到期只加自己的判断；
    ///   · <c>StoreEventManager.HandleNewEventComestic</c> 里那句 <c>activeEvents.Count</c>（callvirt get_Count）
    ///     → <see cref="ArcMarket.CountOccupiedSlots"/>：从传来的列表现数。
    ///
    /// 铁律（每条缝都必须遵守，否则这条缝不织、并**清掉**它的成功状态 → 该功能整体保持原版）：
    ///   1. 精确 <see cref="MethodInfo"/> 匹配（声明类型 + 名字 + 返回类型 + 完整参数表），
    ///      只认操作数就是那个确切方法的那条指令；**不按名字模糊匹配**；
    ///      并且**只认这条缝在实装里的那一个操作码**（paper/cosmetic = <c>callvirt</c>，
    ///      draw/future = <c>call</c>）：同时接受 Call 与 Callvirt 等于放行「随便哪条同目标指令」，
    ///      错码的输入也会被织进来并把织入 bit 点亮；
    ///   2. 同栈签名：wrapper 是同参数表（实例调用的 <c>this</c> 作为第一个参数）的 static 方法；
    ///   3. 唯一命中：目标方法体里那句话必须正好 1 次，0 次或 2 次以上一律放弃；
    ///   4. 原位替换：栈签名不变，所以既不改实参加载顺序，也不动任何分支目标；
    ///      原指令的 labels / blocks 原样跟到替换后的指令上；
    ///   5. fail closed + 可撤销：任何一步不成立都清掉该缝的成功状态、原样返回原指令
    ///      （只报错、不抛异常、不拖垮 PatchAll）。没被证实的缝在日志里一律 off。
    ///
    /// 替换后的指令一律是 <c>OpCodes.Call</c>（目标是 static wrapper）；
    /// 装配时**认**的是宿主真实操作码（实例方法在 C# 里就是 <c>callvirt</c>），
    /// 但只认那一条确切指令——写成 <c>callvirt</c> 调 static wrapper 会当场炸栈。
    /// </summary>
    internal static class ArcMarketSeams
    {
        /// <summary>报纸版位（<c>NewsUIManager.PopulateUI</c> → <c>GetActiveEvents()</c>）。</summary>
        internal const string PaperPartition = "market>paper";

        /// <summary>每日普通抽取（<c>HandleNewEventNormale</c> → <c>PickRandomEventByType</c>）。</summary>
        internal const string DailyDraw = "market>draw";

        /// <summary>到期激活（<c>HandleFuturEvent</c> → <c>ActivateEvent</c>）。</summary>
        internal const string FutureQueue = "market>queue";

        /// <summary>美化事件容量（<c>HandleNewEventComestic</c> → <c>activeEvents.Count</c>）。</summary>
        internal const string CosmeticSlots = "market>cosmetic";

        /// <summary>
        /// 每日抽取的候选副本（<c>PickRandomEventByType</c> → <c>ldsfld normalEventBlueprints</c> 之后）。
        /// 与 <see cref="DailyDraw"/> 是两个不同的调用点：一个在调用方，一个在被调方内部。
        /// </summary>
        internal const string DailyCandidates = "market>drawcand";

        // 价格三条缝的 id 定义在 ArcMarketPrice（那三条缝的语义也全在那里）。

        /// <summary>报纸最多四格（宿主 layout4 的容量，超出部分宿主自己也只填 Min(count, elements)）。</summary>
        internal const int PaperSlots = 4;

        private static readonly Dictionary<string, bool> _woven = new Dictionary<string, bool>(StringComparer.Ordinal);

        internal static void Mark(string seam)
        {
            if (string.IsNullOrEmpty(seam)) return;
            _woven[seam] = true;
        }

        /// <summary>重建失败要清掉这条缝的成功状态（不是「保持原样」）。</summary>
        internal static void Invalidate(string seam, string reason)
        {
            if (string.IsNullOrEmpty(seam)) return;
            _woven[seam] = false;
            ArcLog.Error("market seam " + seam + " invalidated: " + reason + " (fail closed: stays vanilla)");
        }

        internal static bool IsWoven(string seam)
        {
            if (string.IsNullOrEmpty(seam)) return false;
            bool on;
            return _woven.TryGetValue(seam, out on) && on;
        }

        internal static string DescribeState()
        {
            return PaperPartition + ":" + OnOff(IsWoven(PaperPartition))
                 + "," + DailyDraw + ":" + OnOff(IsWoven(DailyDraw))
                 + "," + DailyCandidates + ":" + OnOff(IsWoven(DailyCandidates))
                 + "," + FutureQueue + ":" + OnOff(IsWoven(FutureQueue))
                 + "," + CosmeticSlots + ":" + OnOff(IsWoven(CosmeticSlots))
                 + "," + ArcMarketPrice.SeamCurrent + ":" + OnOff(IsWoven(ArcMarketPrice.SeamCurrent))
                 + "," + ArcMarketPrice.SeamRefreshed + ":" + OnOff(IsWoven(ArcMarketPrice.SeamRefreshed))
                 + "," + ArcMarketPrice.SeamNegociated + ":" + OnOff(IsWoven(ArcMarketPrice.SeamNegociated));
        }

        private static string OnOff(bool on) { return on ? "on" : "off"; }

        /// <summary>
        /// 把 <paramref name="native"/> 的那**唯一一处**调用原位换成 <paramref name="wrapper"/>。
        ///
        /// <paramref name="expected"/> 是这条缝在**实装里真实的操作码**，一个字都不许放宽：
        /// 实例方法在 C# 里编成 <c>callvirt</c>、静态方法编成 <c>call</c>，两者都接受就等于
        /// 「随便哪条同目标的指令都算命中」—— 于是错码的输入也会被织进来、还会把「这条缝已经织上」
        /// 的 bit 点亮。所以每条缝只认自己那一个码（paper/cosmetic = callvirt，draw/future = call）；
        /// 码不对就是没命中，等价于 fail closed。
        ///
        /// <paramref name="receiverField"/> 非空时再加一条同栈前提：这条指令的接收者必须是
        /// 「<c>ldarg.0</c> + <c>ldfld 那个字段</c>」。容量那条缝就靠它认死
        /// <c>this.activeEvents</c> —— 同形状的 <c>this.futurEvents.Count</c> 不算命中。
        /// </summary>
        internal static IEnumerable<CodeInstruction> Weave(
            IEnumerable<CodeInstruction> instructions, string seam, OpCode expected,
            MethodInfo native, MethodInfo wrapper, FieldInfo receiverField = null)
        {
            List<CodeInstruction> original = new List<CodeInstruction>(instructions);
            try
            {
                if (native == null || wrapper == null)
                {
                    Invalidate(seam, "method not found");
                    return original;
                }
                if (!SameStackShape(native, wrapper))
                {
                    Invalidate(seam, "wrapper stack shape differs from " + Describe(native)
                                     + " -> " + Describe(wrapper));
                    return original;
                }
                List<CodeInstruction> code = new List<CodeInstruction>(original);
                int hits = 0;
                int at = -1;
                for (int i = 0; i < code.Count; i++)
                {
                    CodeInstruction ins = code[i];
                    if (ins == null) continue;
                    if (ins.opcode != expected) continue;                  // 只认这条缝实装的那一个操作码
                    MethodInfo target = ins.operand as MethodInfo;
                    if (target == null || target.IsGenericMethod) continue;
                    if (!SameMethod(target, native)) continue;
                    if (receiverField != null && !SameReceiver(code, i, receiverField)) continue;
                    hits++;
                    at = i;
                }
                if (hits != 1)
                {
                    Invalidate(seam, "expected exactly 1 " + expected.Name + " to " + Describe(native)
                                     + (receiverField == null ? "" : " on this." + receiverField.Name)
                                     + ", found " + hits);
                    return original;
                }

                CodeInstruction call = code[at];
                // 原位替换：同栈签名 ⇒ 不搬实参加载、不动分支目标。
                // wrapper 是 static，所以这里必须是 Call（用 Callvirt 会当场炸栈）。
                CodeInstruction woven = new CodeInstruction(OpCodes.Call, wrapper);
                // 原指令的标签与异常块必须原样跟过来（跳到这条指令的分支、包住它的 try 区域都在这里）。
                woven.labels.AddRange(call.labels);
                woven.blocks.AddRange(call.blocks);
                code[at] = woven;

                Mark(seam);
                ArcLog.Info("market seam woven: " + seam + " " + expected.Name + " " + Describe(native) + " -> " + wrapper.Name);
                return code;
            }
            catch (Exception e)
            {
                Invalidate(seam, "transpiler threw " + e.GetType().Name);
                return original;
            }
        }

        /// <summary>
        /// 在 <paramref name="native"/> 那条**字段读取**之后插入一条同栈 helper：
        /// <c>ldsfld F</c> 压下 <c>F</c> 的值，helper 消费它再压回同类型的一个值 —— 净栈效果不变。
        ///
        /// 与 <see cref="Weave"/> 同一套铁律：只认实装的那个操作码（这里是 <c>ldsfld</c>）、
        /// 只认操作数就是那个确切字段的那一条、命中必须正好 1 次、任何一步不成立就清掉织入 bit
        /// 并原样返回（插进去的指令也绝不留下）。
        /// 后续指令的 labels / blocks 一律不动：helper 是**插在**两者之间，不是替换。
        /// </summary>
        internal static IEnumerable<CodeInstruction> WeaveAfter(
            IEnumerable<CodeInstruction> instructions, string seam, OpCode expected,
            FieldInfo native, MethodInfo helper)
        {
            List<CodeInstruction> original = new List<CodeInstruction>(instructions);
            try
            {
                if (native == null || helper == null)
                {
                    Invalidate(seam, "field or helper not found");
                    return original;
                }
                if (!SameLoadShape(native, helper))
                {
                    Invalidate(seam, "helper stack shape differs from " + native.Name
                                     + " -> " + Describe(helper));
                    return original;
                }
                List<CodeInstruction> code = new List<CodeInstruction>(original);
                int hits = 0;
                int at = -1;
                for (int i = 0; i < code.Count; i++)
                {
                    CodeInstruction ins = code[i];
                    if (ins == null) continue;
                    if (ins.opcode != expected) continue;
                    FieldInfo target = ins.operand as FieldInfo;
                    if (target == null || !SameField(target, native)) continue;
                    hits++;
                    at = i;
                }
                if (hits != 1)
                {
                    Invalidate(seam, "expected exactly 1 " + expected.Name + " of field " + native.Name
                                     + ", found " + hits);
                    return original;
                }
                code.Insert(at + 1, new CodeInstruction(OpCodes.Call, helper));
                Mark(seam);
                ArcLog.Info("market seam woven: " + seam + " " + expected.Name + " " + native.Name + " -> " + helper.Name);
                return code;
            }
            catch (Exception e)
            {
                Invalidate(seam, "transpiler threw " + e.GetType().Name);
                return original;
            }
        }

        // ============================================================ 价格：标签比较（原位换比较器）
        /// <summary>
        /// 把 <c>GetCurrentValue</c> / <c>GetRefreshedValue</c> 里那句
        /// <c>IsTag(data.itemType)</c> 原位换成同栈签名的三参比较器
        /// <c>(item, data, event) → bool</c>（<see cref="ArcMarketPrice.IsTagForEvent"/>）。
        ///
        /// 只动两条指令、净栈不变：
        ///   · <c>ldfld NegociationData::itemType</c> → **同一个事件局部**的 <c>ldloc</c>（复制原指令，
        ///     于是短/长形式与局部槽位一字不差）；
        ///   · <c>call[virt] GameItem::IsTag(string)</c> → <c>call</c> 那个 static 比较器。
        /// 价公式、<c>Math.Round</c>、<c>includeEvents</c> 分支、原生调用次数全都不动。
        ///
        /// 装配铁律（任何一条不成立就整条缝 off、原 IL 原样返回）：
        ///   · 目标 <c>IsTag(string)</c> 只认 <paramref name="expected"/> 那一个操作码（现价 <c>call</c>、
        ///     刷新价 <c>callvirt</c>，实装如此），命中必须**正好 1 次**；
        ///   · 目标前面必须是一整段取参模式：<c>ldloc 事件; ldfld negociationDatas; ldloc i;
        ///     callvirt List&lt;NegociationData&gt;::get_Item(int); ldfld itemType</c> —— 于是
        ///     「被索引的那个对象」按 IL 类型正确性必然是 StoreEvent，复制它的 <c>ldloc</c> 就是把
        ///     这条数据所属的事件压上栈；
        ///   · 被替换掉的 <c>ldfld</c> 上不许挂标签/异常块（否则等于拆掉一个分支落点）；
        ///   · 取参窗口里不许有任何 store（局部在读数之后没被改写）。
        /// </summary>
        internal static IEnumerable<CodeInstruction> WeaveEventTag(
            IEnumerable<CodeInstruction> instructions, string seam, OpCode expected,
            MethodInfo isTag, MethodInfo wrapper)
        {
            List<CodeInstruction> original = new List<CodeInstruction>(instructions);
            try
            {
                if (isTag == null || wrapper == null)
                {
                    Invalidate(seam, "method not found");
                    return original;
                }
                if (!wrapper.IsStatic || wrapper.ReturnType != isTag.ReturnType)
                {
                    Invalidate(seam, "comparator must be a static " + isTag.ReturnType.Name);
                    return original;
                }
                ParameterInfo[] wp = wrapper.GetParameters();
                if (wp.Length != 3 || wp[0].ParameterType != isTag.DeclaringType
                    || wp[1].ParameterType != typeof(NegociationData) || wp[2].ParameterType != typeof(StoreEvent))
                {
                    Invalidate(seam, "comparator signature is not (" + isTag.DeclaringType.Name
                                     + ", NegociationData, StoreEvent) -> " + isTag.ReturnType.Name);
                    return original;
                }

                List<CodeInstruction> code = new List<CodeInstruction>(original);
                int hits = 0;
                int at = -1;
                for (int i = 0; i < code.Count; i++)
                {
                    CodeInstruction ins = code[i];
                    if (ins == null || ins.opcode != expected) continue;
                    MethodInfo target = ins.operand as MethodInfo;
                    if (target == null || target.IsGenericMethod || !SameMethod(target, isTag)) continue;
                    hits++;
                    at = i;
                }
                if (hits != 1)
                {
                    Invalidate(seam, "expected exactly 1 " + expected.Name + " to " + Describe(isTag) + ", found " + hits);
                    return original;
                }

                const int pattern = 6;                          // ldloc ev .. ldfld itemType
                int start = at - (pattern - 1);
                if (start < 0)
                {
                    Invalidate(seam, "comparison site is too close to the method head");
                    return original;
                }
                CodeInstruction loadEvent = code[start];
                CodeInstruction loadEventList = code[start + 1];
                CodeInstruction loadIndex = code[start + 2];
                CodeInstruction getItem = code[start + 3];
                CodeInstruction field = code[start + 4];
                CodeInstruction call = code[at];

                MethodInfo listGetItem = typeof(List<NegociationData>).GetProperty("Item").GetGetMethod();
                if (!IsLocalLoad(loadEvent))
                {
                    Invalidate(seam, "argument pattern: expected ldloc of the event local, found " + OpName(loadEvent));
                    return original;
                }
                if (!IsFieldLoad(loadEventList, typeof(StoreEvent), "negociationDatas"))
                {
                    Invalidate(seam, "argument pattern: expected ldfld StoreEvent::negociationDatas, found " + OpName(loadEventList));
                    return original;
                }
                if (!IsLocalLoad(loadIndex))
                {
                    Invalidate(seam, "argument pattern: expected ldloc of the loop index, found " + OpName(loadIndex));
                    return original;
                }
                if (!SameMethod(getItem.operand as MethodInfo, listGetItem))
                {
                    Invalidate(seam, "argument pattern: expected callvirt List<NegociationData>::get_Item(int)");
                    return original;
                }
                if (!IsFieldLoad(field, typeof(NegociationData), "itemType"))
                {
                    Invalidate(seam, "argument pattern: expected ldfld NegociationData::itemType, found " + OpName(field));
                    return original;
                }
                if (field.labels.Count > 0 || field.blocks.Count > 0)
                {
                    Invalidate(seam, "the replaced ldfld carries a branch target or exception block");
                    return original;
                }
                for (int i = start + 1; i < at; i++)
                {
                    if (!IsStore(code[i].opcode)) continue;
                    Invalidate(seam, "the argument window writes state before the comparison (" + OpName(code[i]) + ")");
                    return original;
                }

                // 原位两条替换，净栈不变：原来 [item, data] → IsTag 消费 2 压 1，
                // 现在 [item, data] + ldloc(ev) → 比较器消费 3 压 1。
                code[start + 4] = new CodeInstruction(loadEvent.opcode, loadEvent.operand);
                code[start + 4].labels.AddRange(field.labels);
                code[start + 4].blocks.AddRange(field.blocks);
                CodeInstruction woven = new CodeInstruction(OpCodes.Call, wrapper);
                woven.labels.AddRange(call.labels);
                woven.blocks.AddRange(call.blocks);
                code[at] = woven;

                Mark(seam);
                ArcLog.Info("price seam woven: " + seam + " " + expected.Name + " " + Describe(isTag)
                            + " -> " + wrapper.Name + " (+event local)");
                return code;
            }
            catch (Exception e)
            {
                Invalidate(seam, "transpiler threw " + e.GetType().Name);
                return original;
            }
        }

        /// <summary>
        /// 在方法体最前面插一条「同栈」调用：<c>ldarg.0</c> + <c>call helper(this)</c>，net 栈 0。
        /// 只允许插在 IL_0000 之前，而且**只有**当第一条指令既不是分支落点、也不是异常块边界时才插
        /// （否则等于让一部分控制流绕过它）。任何一条不成立就整条缝 off、原 IL 原样返回。
        /// </summary>
        internal static IEnumerable<CodeInstruction> WeaveHead(
            IEnumerable<CodeInstruction> instructions, string seam, MethodInfo native, MethodInfo helper)
        {
            List<CodeInstruction> original = new List<CodeInstruction>(instructions);
            try
            {
                if (native == null || helper == null)
                {
                    Invalidate(seam, "method not found");
                    return original;
                }
                if (native.IsStatic)
                {
                    Invalidate(seam, "head seam needs an instance method, " + Describe(native) + " is static");
                    return original;
                }
                if (!helper.IsStatic || helper.ReturnType != typeof(void))
                {
                    Invalidate(seam, "head helper must be a static void");
                    return original;
                }
                ParameterInfo[] hp = helper.GetParameters();
                if (hp.Length != 1 || hp[0].ParameterType != native.DeclaringType)
                {
                    Invalidate(seam, "head helper signature differs from " + Describe(native));
                    return original;
                }
                List<CodeInstruction> code = new List<CodeInstruction>(original);
                if (code.Count == 0)
                {
                    Invalidate(seam, "empty method body");
                    return original;
                }
                CodeInstruction first = code[0];
                if (first == null || first.labels.Count > 0 || first.blocks.Count > 0)
                {
                    Invalidate(seam, "the first instruction is a branch target or exception boundary");
                    return original;
                }
                code.InsertRange(0, new CodeInstruction[]
                {
                    new CodeInstruction(OpCodes.Ldarg_0),
                    new CodeInstruction(OpCodes.Call, helper),
                });
                Mark(seam);
                ArcLog.Info("price seam woven: " + seam + " head " + Describe(native) + " -> " + helper.Name);
                return code;
            }
            catch (Exception e)
            {
                Invalidate(seam, "transpiler threw " + e.GetType().Name);
                return original;
            }
        }

        /// <summary>局部的读取指令（三个短形式 + <c>ldloc.s</c> + <c>ldloc</c>）。</summary>
        internal static bool IsLocalLoad(CodeInstruction ins)
        {
            if (ins == null) return false;
            OpCode op = ins.opcode;
            return op == OpCodes.Ldloc_0 || op == OpCodes.Ldloc_1 || op == OpCodes.Ldloc_2
                || op == OpCodes.Ldloc_3 || op == OpCodes.Ldloc_S || op == OpCodes.Ldloc;
        }

        /// <summary>任何写状态的指令（取参窗口里出现它就意味着局部可能已经被改写）。</summary>
        internal static bool IsStore(OpCode op)
        {
            return op == OpCodes.Stloc_0 || op == OpCodes.Stloc_1 || op == OpCodes.Stloc_2
                || op == OpCodes.Stloc_3 || op == OpCodes.Stloc_S || op == OpCodes.Stloc
                || op == OpCodes.Starg_S || op == OpCodes.Starg
                || op == OpCodes.Stfld || op == OpCodes.Stsfld
                || op == OpCodes.Stobj || op == OpCodes.Stelem
                || op == OpCodes.Stelem_I || op == OpCodes.Stelem_I1 || op == OpCodes.Stelem_I2
                || op == OpCodes.Stelem_I4 || op == OpCodes.Stelem_I8 || op == OpCodes.Stelem_R4
                || op == OpCodes.Stelem_R8 || op == OpCodes.Stelem_Ref
                || op == OpCodes.Stind_I || op == OpCodes.Stind_I1 || op == OpCodes.Stind_I2
                || op == OpCodes.Stind_I4 || op == OpCodes.Stind_I8 || op == OpCodes.Stind_R4
                || op == OpCodes.Stind_R8 || op == OpCodes.Stind_Ref;
        }

        /// <summary><c>ldfld 声明类型::字段名</c> 的三重全等。</summary>
        internal static bool IsFieldLoad(CodeInstruction ins, Type owner, string name)
        {
            if (ins == null || ins.opcode != OpCodes.Ldfld) return false;
            FieldInfo f = ins.operand as FieldInfo;
            return f != null && f.DeclaringType == owner && string.Equals(f.Name, name, StringComparison.Ordinal);
        }

        internal static string OpName(CodeInstruction ins)
        {
            return ins == null ? "<null>" : ins.opcode.Name;
        }

        /// <summary>
        /// 这条指令的接收者是不是「<c>ldarg.0</c> 紧跟 <c>ldfld 那个字段</c>」。
        /// 容量缝只截 <c>this.activeEvents.Count</c>；同形状的 <c>this.futurEvents.Count</c> 不是它。
        /// </summary>
        internal static bool SameReceiver(List<CodeInstruction> code, int at, FieldInfo receiverField)
        {
            if (code == null || receiverField == null) return false;
            if (at < 2 || at >= code.Count) return false;
            if (code[at - 2] == null || code[at - 1] == null) return false;
            if (code[at - 2].opcode != OpCodes.Ldarg_0) return false;
            if (code[at - 1].opcode != OpCodes.Ldfld) return false;
            return SameField(code[at - 1].operand as FieldInfo, receiverField);
        }

        /// <summary>
        /// 字段读取 → helper 的栈形状：helper 必须是 static，正好一个字段类型参数，返回同类型。
        /// </summary>
        internal static bool SameLoadShape(FieldInfo native, MethodInfo helper)
        {
            if (native == null || helper == null) return false;
            if (!helper.IsStatic) return false;
            if (helper.ReturnType != native.FieldType) return false;
            ParameterInfo[] ps = helper.GetParameters();
            return ps.Length == 1 && ps[0].ParameterType == native.FieldType;
        }

        /// <summary>字段身份全等：声明类型 + 名字 + 字段类型。</summary>
        internal static bool SameField(FieldInfo a, FieldInfo b)
        {
            if (a == null || b == null) return false;
            return a.Name == b.Name && a.DeclaringType == b.DeclaringType && a.FieldType == b.FieldType;
        }

        /// <summary>
        /// 同栈签名：实例调用的 <c>this</c> 就是 static wrapper 的第一个参数。
        /// </summary>
        internal static bool SameStackShape(MethodInfo native, MethodInfo wrapper)
        {
            if (native == null || wrapper == null) return false;
            if (!wrapper.IsStatic) return false;
            if (native.ReturnType != wrapper.ReturnType) return false;
            ParameterInfo[] np = native.GetParameters();
            ParameterInfo[] wp = wrapper.GetParameters();
            int expect = native.IsStatic ? np.Length : np.Length + 1;
            if (wp.Length != expect) return false;
            int offset = 0;
            if (!native.IsStatic)
            {
                if (wp[0].ParameterType != native.DeclaringType) return false;
                offset = 1;
            }
            for (int i = 0; i < np.Length; i++)
                if (np[i].ParameterType != wp[i + offset].ParameterType) return false;
            return true;
        }

        /// <summary>方法身份全等：声明类型 + 名字 + 返回类型 + 完整参数类型表。</summary>
        internal static bool SameMethod(MethodInfo a, MethodInfo b)
        {
            if (a == null || b == null) return false;
            if (a.Name != b.Name) return false;
            if (a.DeclaringType != b.DeclaringType) return false;
            if (a.ReturnType != b.ReturnType) return false;
            ParameterInfo[] pa = a.GetParameters();
            ParameterInfo[] pb = b.GetParameters();
            if (pa.Length != pb.Length) return false;
            for (int i = 0; i < pa.Length; i++)
                if (pa[i].ParameterType != pb[i].ParameterType) return false;
            return true;
        }

        internal static string Describe(MethodInfo m)
        {
            if (m == null) return "<null>";
            StringBuilder sb = new StringBuilder();
            sb.Append(m.DeclaringType == null ? "?" : m.DeclaringType.Name).Append('.').Append(m.Name).Append('(');
            ParameterInfo[] ps = m.GetParameters();
            for (int i = 0; i < ps.Length; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(ps[i].ParameterType.Name);
            }
            sb.Append(')');
            return sb.ToString();
        }
    }

    // ==================================================================== 报纸
    /// <summary>
    /// <c>NewsUIManager.PopulateUI</c> 里那句 <c>GetActiveEvents()</c>：
    /// 换成同栈签名的 <see cref="ArcMarket.PopulateSource"/>（原生只调一次，
    /// 结果按稳定分区重排：原版可见序与前四不动，之后只用我方可见新闻补余位）。
    /// 宿主的隐藏过滤与 AllQuiet 兜底一行不动。
    /// </summary>
    [HarmonyPatch(typeof(NewsUIManager), "PopulateUI", new Type[] { })]
    internal static class ArcMarketPaperPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            return ArcMarketSeams.Weave(instructions, ArcMarketSeams.PaperPartition, OpCodes.Callvirt,
                AccessTools.Method(typeof(StoreEventManager), "GetActiveEvents", new Type[] { }),
                AccessTools.Method(typeof(ArcMarket), "PopulateSource", new Type[] { typeof(StoreEventManager) }));
        }
    }

    // ==================================================================== 每日普通抽取
    /// <summary>
    /// <c>HandleNewEventNormale</c> 里那句 <c>PickRandomEventByType(NORMALE)</c>：
    /// 换成同栈签名的 <see cref="ArcMarket.DrawDailyNormal"/>。
    ///
    /// 低迷蓝图只在**这一次原生抽取调用**期间可见，抽完立刻摘掉：
    /// 别的普通调用方（尤其传闻 <c>PickRumorEvent</c>）看到的候选与随机序列跟没有这项时完全一样。
    /// </summary>
    [HarmonyPatch(typeof(StoreEventManager), "HandleNewEventNormale", new Type[] { })]
    internal static class ArcMarketNormalDrawPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            return ArcMarketSeams.Weave(instructions, ArcMarketSeams.DailyDraw, OpCodes.Call,
                AccessTools.Method(typeof(StoreEventManager), "PickRandomEventByType",
                    new Type[] { typeof(StoreEvent.EventType) }),
                AccessTools.Method(typeof(ArcMarket), "DrawDailyNormal",
                    new Type[] { typeof(StoreEventManager), typeof(StoreEvent.EventType) }));
        }
    }

    // ==================================================================== 每日抽取的候选副本
    /// <summary>
    /// <c>PickRandomEventByType</c> 里唯一那句 <c>ldsfld StoreEventManager.normalEventBlueprints</c>
    /// **之后**接一条同栈 helper（<see cref="ArcMarket.CandidateList"/>）。
    ///
    /// 宿主那张静态蓝图表从头到尾一个字都不改：没有「插进去再 finally 拔出来」，
    /// 所以传闻入口（<c>PickRumorEvent</c>）、别的 manager、嵌套调用看到的永远是原版候选，
    /// 也不会因为按 identifier 摘自己那条而误删同名的别家蓝图。
    /// 只有带一次性令牌的那一次抽取会拿到「原版 + 低迷」的副本。
    /// </summary>
    [HarmonyPatch(typeof(StoreEventManager), "PickRandomEventByType", new Type[] { typeof(StoreEvent.EventType) })]
    internal static class ArcMarketDrawCandidatesPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            return ArcMarketSeams.WeaveAfter(instructions, ArcMarketSeams.DailyCandidates, OpCodes.Ldsfld,
                AccessTools.Field(typeof(StoreEventManager), "normalEventBlueprints"),
                AccessTools.Method(typeof(ArcMarket), "CandidateList",
                    new Type[] { typeof(List<StoreEventBlueprint>) }));
        }
    }

    // ==================================================================== 到期激活
    /// <summary>
    /// <c>HandleFuturEvent</c> 里那句 <c>ActivateEvent(ev, false, false)</c>：
    /// 换成同栈签名的 <see cref="ArcMarket.ActivateFromFutureQueue"/>。
    ///
    /// 于是「低迷到期」与「PGA 到颁奖日」都只在**宿主真的执行队列里那一条**时才发生：
    /// 不靠 <c>relative &lt;= 1</c> 提前公开，也不会与日推进那边双激活。
    /// 宿主自己随后那句「两个列表同步移除」一行不动。
    /// </summary>
    [HarmonyPatch(typeof(StoreEventManager), "HandleFuturEvent", new Type[] { })]
    internal static class ArcMarketFutureActivatePatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            return ArcMarketSeams.Weave(instructions, ArcMarketSeams.FutureQueue, OpCodes.Call,
                AccessTools.Method(typeof(StoreEventManager), "ActivateEvent",
                    new Type[] { typeof(StoreEvent), typeof(bool), typeof(bool) }),
                AccessTools.Method(typeof(ArcMarket), "ActivateFromFutureQueue",
                    new Type[] { typeof(StoreEventManager), typeof(StoreEvent), typeof(bool), typeof(bool) }));
        }
    }

    // ==================================================================== 原版容量（美化事件）
    /// <summary>
    /// <c>HandleNewEventComestic</c> 里那句 <c>activeEvents.Count</c>：
    /// 换成同栈签名的 <see cref="ArcMarket.CountOccupiedSlots"/> —— 从传来的列表现数，
    /// 不写死数字；固定日程（周／PGA／两新闻）不占这条容量，低迷照原版计。
    /// </summary>
    [HarmonyPatch(typeof(StoreEventManager), "HandleNewEventComestic", new Type[] { })]
    internal static class ArcMarketCosmeticSlotsPatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            return ArcMarketSeams.Weave(instructions, ArcMarketSeams.CosmeticSlots, OpCodes.Callvirt,
                AccessTools.Method(typeof(List<StoreEvent>), "get_Count", new Type[] { }),
                AccessTools.Method(typeof(ArcMarket), "CountOccupiedSlots", new Type[] { typeof(List<StoreEvent>) }),
                AccessTools.Field(typeof(StoreEventManager), "activeEvents"));
        }
    }

    // ==================================================================== 原版容量（普通事件）
    /// <summary>
    /// 原版普通事件的「最多三条」容量统计里不包含本模组的固定日程，
    /// 于是周行情／PGA／固定新闻不会挤占原版普通事件槽，也不会把原版事件推后。
    /// 用宿主真实的 <c>__instance</c>；低迷本身仍然算在容量里（它走的就是原生容量路径）。
    /// </summary>
    [HarmonyPatch(typeof(StoreEventManager), "GetEventCounter", new Type[] { })]
    internal static class ArcMarketEventCounterPatch
    {
        private static void Postfix(StoreEventManager __instance, ref int __result)
        {
            try { __result = ArcMarket.AdjustEventCounter(__instance, __result); }
            catch (Exception e) { ArcLog.Warn("event counter adjust failed: " + e.Message); }
        }
    }

    // ==================================================================== 日程推进
    /// <summary>
    /// 每天的第一件事。
    ///
    /// 装在 <c>StoreEventManager.OnDayStart</c> 的前缀上 —— 那里 <c>StoreStation.StartDay()</c>
    /// 已经把 dayCounter 加过，而原版的未来队列推进、普通事件抽取、玩家请求与订单处理都还在后面。
    /// 于是「当天资格、当天到期、当天新闻」永远先于任何请求/订单/价格读取成立。
    /// 这是日程的**唯一**日推进入口（没有每帧轮询兜底）。
    ///
    /// 但**排期**不在这里：见 <see cref="Postfix"/>。
    /// </summary>
    [HarmonyPatch(typeof(StoreEventManager), "OnDayStart", new Type[] { })]
    internal static class ArcMarketDayStartPatch
    {
        private static void Prefix(StoreEventManager __instance)
        {
            try { ArcMarket.RunDayBeforeCountdown(ArcMarket.Today(), __instance); }
            catch (Exception e) { ArcLog.Error("market day start failed", e); }
        }

        /// <summary>
        /// 后置 = 这一轮 <c>HandleFuturEvent</c> 已经跑完。它做的第一件事是把未来队列里**每一条**的
        /// wait 减一、减到 0 就当场 <c>ActivateEvent</c>（那一句第一件事是 <c>IsKnown = true</c>）。
        /// 所以新条目只能在这里排：前缀里排的 wait=1 会被**同一天**这一轮吃掉，未揭晓的 PGA
        /// 就会在排期当天提前公开，还只是一条没有 +50 的错价。
        /// 这个位置仍在 <c>StartDay</c> 后续那几句之前。
        /// </summary>
        private static void Postfix(StoreEventManager __instance)
        {
            try { ArcMarket.QueuePgaAfterCountdown(ArcMarket.Today(), __instance); }
            catch (Exception e) { ArcLog.Error("market pga queue failed", e); }
        }
    }

    // ==================================================================== 价格匹配
    /// <summary>
    /// 现价（<c>GameItem.GetCurrentValue</c>）里那句 <c>IsTag(data.itemType)</c>：
    /// 原位换成三参比较器 <see cref="ArcMarketPrice.IsTagForEvent"/>。
    ///
    /// 实装操作码是 <c>call</c>（<c>this.IsTag(...)</c>，Roslyn 对 <c>this</c> 不做空检查）。
    /// 只认这一条指令、只认正好一次；<c>includeEvents=false</c> 时宿主根本不会走到这一段，行为不变。
    /// </summary>
    [HarmonyPatch(typeof(GameItem), "GetCurrentValue",
        new Type[] { typeof(bool), typeof(bool), typeof(bool), typeof(bool), typeof(long) })]
    internal static class ArcMarketCurrentPricePatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            return ArcMarketSeams.WeaveEventTag(instructions, ArcMarketPrice.SeamCurrent, OpCodes.Call,
                AccessTools.Method(typeof(GameItem), "IsTag", new Type[] { typeof(string) }),
                AccessTools.Method(typeof(ArcMarketPrice), "IsTagForEvent",
                    new Type[] { typeof(GameItem), typeof(NegociationData), typeof(StoreEvent) }));
        }
    }

    /// <summary>
    /// 刷新价（<c>GameItem.GetRefreshedValue</c>）里同一句比较：
    /// 实装操作码是 <c>callvirt</c>（<c>item.IsTag(...)</c>，对局部引用要空检查），所以这条缝单独认它。
    /// 外层 <c>FindAllChildItems()</c>、每件一次的 <c>lateUnitValue</c> 与原生舍入都不动。
    /// </summary>
    [HarmonyPatch(typeof(GameItem), "GetRefreshedValue", new Type[] { })]
    internal static class ArcMarketRefreshedPricePatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            return ArcMarketSeams.WeaveEventTag(instructions, ArcMarketPrice.SeamRefreshed, OpCodes.Callvirt,
                AccessTools.Method(typeof(GameItem), "IsTag", new Type[] { typeof(string) }),
                AccessTools.Method(typeof(ArcMarketPrice), "IsTagForEvent",
                    new Type[] { typeof(GameItem), typeof(NegociationData), typeof(StoreEvent) }));
        }
    }

    /// <summary>
    /// 议价价（<c>GameItem.GetNegociatedValue</c>）入口：在原生
    /// <c>AccumulateFeatureStages</c> 读取 Market/Innate/Final **之前**，把本模组自己挂的
    /// Market 特征与当前活数据对账（<see cref="ArcMarketPrice.ReconcileNegociated"/>）。
    ///
    /// 只是一个 <c>ldarg.0</c> + <c>call</c> 的前插，净栈 0；原生取值、合成与
    /// <c>Math.Round</c> 一行不动，原版/别家特征也一条不碰。
    /// </summary>
    [HarmonyPatch(typeof(GameItem), "GetNegociatedValue", new Type[] { })]
    internal static class ArcMarketNegociatedReconcilePatch
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            return ArcMarketSeams.WeaveHead(instructions, ArcMarketPrice.SeamNegociated,
                AccessTools.Method(typeof(GameItem), "GetNegociatedValue", new Type[] { }),
                AccessTools.Method(typeof(ArcMarketPrice), "ReconcileNegociated", new Type[] { typeof(GameItem) }));
        }
    }

    /// <summary>
    /// 事件匹配（<c>StoreEvent.IsItemAffectedByThisEvent</c> → 本方法 → <c>GetGameItemType()</c>）的窄桥接。
    ///
    /// 只接管**肯定属于自家事件**的那一条数据：data 实例必须真的出现在当前世界某个五项白名单事件的
    /// <c>negociationDatas</c> 里（活动表优先，其次未来队列）。只借 selector 的外国数据、
    /// 别的事件里的同名同值数据都不算；其它 NegociationData 原样走原方法。
    /// </summary>
    [HarmonyPatch(typeof(NegociationData), "IsNegociationDataAffectItem", new Type[] { typeof(GameItem) })]
    internal static class ArcMarketNegociationMatchPatch
    {
        private static void Postfix(NegociationData __instance, GameItem gameItem, ref bool __result)
        {
            if (__result) return;
            try
            {
                if (__instance == null) return;
                if (!ArcMarketPolicy.IsArcSelector(__instance.itemType)) return;
                __result = ArcMarketPrice.AffectsItem(__instance, gameItem);
            }
            catch { }
        }
    }

    /// <summary>
    /// 进入议价区时给物品挂 Market 通道的事件特征（议价成交价读的就是它）。
    ///
    /// 改成**后置**并且**不再吞掉**原版方法：原生逐条 <c>GetGameItemType()</c> 的构造、去重与
    /// 别家/原版数据的处理完整跑一遍，我们只在它之后按「事件 id 逐字是自家五项 + data 就在这条
    /// 事件的列表里 + 精确盒装成品盘」追加自己的 Market 特征（<c>FeatureType.Event</c> +
    /// <c>ValueStage.Market</c>，同一事件同一 selector 只一条）。
    /// </summary>
    [HarmonyPatch(typeof(ItemFeature), "CreateAndAddFeatureFromEvent",
        new Type[] { typeof(GameItem), typeof(StoreEvent) })]
    internal static class ArcMarketEventFeaturePatch
    {
        private static void Postfix(GameItem gameItem, StoreEvent storeEvent)
        {
            try
            {
                if (gameItem == null || storeEvent == null) return;
                if (!ArcMarketPolicy.IsArcEventId(storeEvent.identifier)) return;
                if (!ArcMarketPrice.FeaturesAllowed()) return;      // 对账缝没织上：一条也不挂（fail closed）
                ArcMarket.AddMarketFeature(gameItem, storeEvent);
            }
            catch (Exception e) { ArcLog.Error("market event feature failed", e); }
        }
    }

    /// <summary>
    /// 日历/详情里的价格明细行：我方事件用「奢侈品」通称重排，
    /// 私有 selector、版别与真伪判据都不进 UI。
    /// </summary>
    [HarmonyPatch(typeof(StoreEvent), "GetEventPriceEffect", new Type[] { })]
    internal static class ArcMarketPriceEffectPatch
    {
        private static bool Prefix(StoreEvent __instance, ref string __result)
        {
            try
            {
                if (__instance == null || !ArcMarketPolicy.IsArcEventId(__instance.identifier)) return true;
                __result = ArcMarket.PriceEffectText(__instance);
                return false;
            }
            catch (Exception e)
            {
                ArcLog.Error("market price effect failed", e);
                return true;
            }
        }
    }

    // ==================================================================== 付费情报
    /// <summary>
    /// 原版消息贩子每天问「还有没有可卖的信息」。把我们的日程接上去 ——
    /// 于是情报来客的上门机会仍是原版那套（冷却、天数、25% 概率都不变），
    /// 只是候选里多了一条真实可核对的日程。
    /// </summary>
    [HarmonyPatch(typeof(StoreClientListInformation), "HasAvailableInformation", new Type[] { })]
    internal static class ArcIntelAvailablePatch
    {
        private static void Postfix(ref bool __result)
        {
            if (__result) return;
            try { __result = ArcIntel.HasSellableOffer(); }
            catch (Exception e) { ArcLog.Warn("intel availability failed: " + e.Message); }
        }
    }

    /// <summary>
    /// 原版刚把消息贩子建好（对话、成交话术、尾句的排期动作都已设置完）：
    /// 如果我们有可售项，就按**这位来客的实例**挂一张报价票；
    /// 此刻**不动**它的 <c>acceptDealDialogue</c> / <c>acceptDealDialogueLastLine</c> ——
    /// 原版 fallback 与尾句排期动作保持原节点，直到真正成交那一刻才换。
    /// 没有可售项就一个字都不动。
    /// </summary>
    [HarmonyPatch(typeof(StoreClientListInformation), "CreateShadyCustomer", new Type[] { })]
    internal static class ArcIntelDressPatch
    {
        private static void Postfix(StoreClient __result)
        {
            try { ArcIntel.DressUp(__result); }
            catch (Exception e) { ArcLog.Error("intel dress up failed", e); }
        }
    }

    /// <summary>
    /// 真正扣款的入口（宿主 <c>NegociationUIManager.cs:1327-1382</c>）。原版的顺序是：
    /// 交易锁 → 意图/已完成 → 未引入 → <c>CanPay(serviceCost)</c> → 扣 serviceCost
    /// → <c>CompleteBusiness()</c> → 播对话 → 收银声。
    ///
    /// 我们**只接管确实持有我方报价的那个来客实例**：票命中的那一下整段由我们当场结算
    /// （锁票 → 最后核世界/来客/对象/日期/价/现金 → 实扣 50 一次 → CompleteBusiness 一次并确认
    /// → 只把队列里确切那一个对象设成已知 → 收银声 → 播对话），然后返回 false 跳过原版。
    /// 没有票（含乞丐、别的来客、以及一切非本模组的情报来客）原样交回原版。
    ///
    /// 刻意**不**加后置：结算全部发生在前缀里，原版方法体一次都不会跑，
    /// 于是不存在「前缀揭晓、后置再撤回」这种依赖原版后续行为的时序。
    /// </summary>
    [HarmonyPatch(typeof(NegociationUIManager), "OnOfferAcceptClick", new Type[] { })]
    internal static class ArcIntelAcceptPatch
    {
        private static bool Prefix(NegociationUIManager __instance)
        {
            // 有票 ⇒ 返回 false（原版不再执行）；无票 ⇒ 返回 true（原版照旧）。
            // TakeOver 内部已经把「查找阶段失败」与「持票但结算异常」分开，不存在宽 catch 放行原版。
            return !ArcIntel.TakeOver(__instance);
        }
    }
}
