using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 游戏硬件 —— 显卡、内存、主机，以及"二手翻新当全新卖"。
    ///
    /// 设定：参考现实品类，但按深空科幻放大一个量级（代数更高、容量更大）。
    ///   显卡：「棱镜」系列光栅协处理器 MK-I/II/III
    ///   内存：光栈内存条 32X / 64X / 128X
    ///   主机：组装式游戏终端（可用电子零件自行组装）
    ///
    /// 翻新伪装（复用 GameDiscs 那套两层条件）：
    ///   · fakeCondition = 全新件（modValue 0）→ 未鉴定时按全新价
    ///   · realCondition = 翻新件（modValue -40）→ 鉴定暴露后掉价
    ///   两者共用一个 category，保证同一件物品只会是其中一种状态。
    ///
    /// 二手维修：翻新件可被"修好"——维修成功时把条件切回全新（真实值也变），
    /// 也就是玩家真能把它修成良品，而不是只能靠行骗。
    ///
    /// 检视（放大镜）出题：**每个型号一张固定表**，见下方 Models。
    ///   五个检查位（对应五个 ARC_CHK_* 存档位）在每张表里都指向这件硬件
    ///   自己**真实存在**的物理部位与专属缺陷层，绝不跨型号套用：
    ///     内存条不会有风扇轴承、供电口、保修贴纸；
    ///     短板 MK-I 没有外接供电口，第五位给它自己的板载元件。
    ///   这样底层五个 Tag 名（ARC_CHK_SEAL/LETTER/SERIAL/COLOR/HUB）可以原样不动，
    ///   存档与探针 arcinspect / arcconfront 完全兼容，只是含义按型号走。
    /// </summary>
    internal static class ArcHardware
    {
        // ================================================================ 常量
        internal const string CategoryCondition = "CATEGORY_HW_CONDITION";
        internal const string FeatureCondition = "HW_CONDITION_TAG";
        internal const string CondNew = "hwBrandNew";
        internal const string CondRefurb = "hwRefurbished";

        internal const string TagGpu = "GAME_GPU_TAG";
        internal const string TagRam = "GAME_RAM_TAG";
        internal const string TagConsole = "GAME_CONSOLE_TAG";
        internal const string TagHardware = "GAME_HARDWARE_TAG";

        /// <summary>翻新件在未暴露时按全新价，暴露后掉这么多（百分数）。</summary>
        internal const int RefurbPenalty = -40;

        /// <summary>检视题库版本 —— 写进每件硬件的 ARC_HW_V 标记，旧档据此做一次迁移。</summary>
        internal const int CheckSchemaVersion = 2;

        internal const string TagSchema = "ARC_HW_V";

        /// <summary>
        /// 翻新版本的柜台 id 后缀 —— 只此一份：注册、查型号、展柜归类都读它，
        /// 绝不各自拼字面量，也绝不反过来假设别的命名(如 _used/_old)存在。
        /// </summary>
        internal const string RefurbSuffix = "_refurb";

        // ================================================================ 品类
        internal sealed class Part
        {
            internal string Key;
            internal string Name;
            internal string Desc;
            internal string Flavor;
            internal long Value;
            internal string Tag;
            internal string Kind;       // gpu / ram / console

            internal Part(string key, string name, string desc, string flavor,
                          long value, string tag, string kind)
            {
                Key = key; Name = name; Desc = desc; Flavor = flavor;
                Value = value; Tag = tag; Kind = kind;
            }

            internal string Id { get { return "hw_" + Key; } }
            internal string Sprite { get { return "hw_" + Key; } }
        }

        // ================================================================ 检视题库
        /// <summary>
        /// 一个检查位：物理部位名 + 判据 + 专属缺陷层后缀。
        /// 层文件名固定为 <c>hw_hi_&lt;型号&gt;_def_&lt;Key&gt;</c>，与底图 1:1 叠加。
        /// </summary>
        internal sealed class HwSlot
        {
            internal string Key;        // 缺陷层后缀：hw_hi_xxx_def_<Key>
            internal string Name;       // 疑点栏显示名（≤5 字，宽度对齐原版）
            internal string Defect;     // 镜下真能看到这处痕迹时的判据
            internal string Admit;      // 被拆穿时顾客承认的那一句

            internal HwSlot(string key, string name, string defect, string admit)
            {
                Key = key; Name = name; Defect = defect; Admit = admit;
            }
        }

        /// <summary>
        /// 一个型号的检视题面。Slots 顺序 == ARC_CHK_* 五个存档位的顺序，
        /// 所以"位号"本身永远稳定，换的只是这个位在这件硬件上叫什么、画什么。
        /// </summary>
        internal sealed class HwModel
        {
            internal string Key;        // 柜台物品 id 去掉 hw_ 前缀：ram_128x
            internal string Hi;         // 检视高清底图 sprite key
            internal string Kind;       // gpu / ram / console
            internal HwSlot[] Slots;    // 固定 5 个
            /// <summary>
            /// 旧版（通用五项）题面里，哪些位是**真部件**、且新表里仍然是同一个部位。
            /// 只有这些位允许在旧档迁移时按位号保留；其余位一律重来。
            /// </summary>
            internal bool[] LegacyKept;

            internal HwModel(string key, string hi, string kind, bool[] legacyKept, HwSlot[] slots)
            {
                Key = key; Hi = hi; Kind = kind; LegacyKept = legacyKept; Slots = slots;
            }
        }

        private static bool[] Keep(params int[] idx)
        {
            bool[] mask = new bool[5];
            for (int i = 0; i < idx.Length; i++)
                if (idx[i] >= 0 && idx[i] < 5) mask[idx[i]] = true;
            return mask;
        }

        /// <summary>
        /// 七个型号的固定题面。
        ///
        /// 旧版是七个型号共用"螺丝/焊盘/轴承/贴纸/供电"五项，其中
        /// 三根内存条身上根本没有风扇、外接供电与保修贴纸，MK-I 也没有供电口 ——
        /// 玩家会被要求去指一处画在底图上并不存在的东西。这里一个型号一份表。
        ///
        /// LegacyKept 是给旧档迁移用的：只有"旧位号 == 新位号 == 同一个真部件"
        /// 的位才允许保留，否则旧标记会被清掉重新出题（绝不允许按编号改名蒙混）。
        /// </summary>
        internal static readonly HwModel[] Models =
        {
            // ---- 显卡 MK-I：单风扇短板，无外接供电 ----
            new HwModel("gpu_mk1", "hw_hi_gpu1", "gpu", Keep(0, 1, 2), new[]
            {
                new HwSlot("screw", "散热器螺丝",
                    "四颗散热螺丝的十字口都被拧花过，螺丝边上一圈漆掉了。",
                    "那几颗螺丝我拆开清过灰，没拧回原样。"),
                new HwSlot("pad", "金手指",
                    "金手指中间有一道横向磨痕，镀层已经被擦掉一层。",
                    "金手指我用布蹭过，蹭不掉就那样了。"),
                new HwSlot("hub", "风扇轮毂",
                    "轮毂外圈有一圈发黑的油印，扇叶根部还压着旧灰。",
                    "风扇是我从旧卡上拆下来装回去的。"),
                new HwSlot("bracket", "挡板固定脚",
                    "挡板折角被压弯过，喷漆在弯的地方剥了一块。",
                    "挡板装回去的时候让我压弯了一下。"),
                new HwSlot("smd", "板上元件",
                    "板右侧那颗立式元件根部发黑，旁边的焊点泛着黄。",
                    "那块板补焊过，烙铁温度没控住。")
            }),

            // ---- 显卡 MK-II：双风扇，有 8pin 外接供电 ----
            new HwModel("gpu_mk2", "hw_hi_gpu", "gpu", Keep(0, 1, 2), new[]
            {
                new HwSlot("screw", "散热器螺丝",
                    "四颗散热螺丝的十字口都被拧花过，螺丝边上一圈漆掉了。",
                    "那几颗螺丝我拆开清过灰，没拧回原样。"),
                new HwSlot("pad", "金手指",
                    "金手指上有一道反复插拔磨出来的暗带，镀层发乌。",
                    "这卡在别人的机器上插了很久，磨是必然的。"),
                new HwSlot("hub", "风扇轮毂",
                    "轮毂外圈的油印没洗干净，扇叶根部还留着旧灰。",
                    "风扇我上过油，擦不干净就算了。"),
                new HwSlot("power", "外接供电",
                    "外接供电口的塑料被烤得发黄，针脚内侧有黑印。",
                    "这卡以前是矿机上的，供电口烤黄了。"),
                new HwSlot("bracket", "挡板固定脚",
                    "挡板折角被压弯过，喷漆在弯的地方剥了一块。",
                    "挡板装回去的时候让我压弯了一下。")
            }),

            // ---- 显卡 MK-III：三风扇旗舰，有供电口和顶部灯条 ----
            new HwModel("gpu_mk3", "hw_hi_gpu3", "gpu", Keep(0, 1, 2), new[]
            {
                new HwSlot("screw", "散热器螺丝",
                    "四颗散热螺丝的十字口都被拧花过，螺丝边上一圈漆掉了。",
                    "那几颗螺丝我拆开清过灰，没拧回原样。"),
                new HwSlot("pad", "金手指",
                    "金手指边角发亮，镀层被磨薄了一层。",
                    "这卡在演示机上插过很多次。"),
                new HwSlot("hub", "风扇轮毂",
                    "中间那颗风扇的轮毂外圈发黑，扇叶根部有旧灰。",
                    "中间那颗扇子是最先坏的，我换了新的叶片。"),
                new HwSlot("power", "外接供电",
                    "外接供电口的塑料发黄，针脚内侧有黑印。",
                    "供电口是用过的，插头发热是常事。"),
                new HwSlot("light", "顶部灯条",
                    "顶部灯条有一截发暗，亮度跟旁边不齐。",
                    "灯条坏了一小段，我拿笔涂过。")
            }),

            // ---- 内存 32X：裸板，没有散热片也没有风扇 ----
            new HwModel("ram_32x", "hw_hi_ram_bare", "ram", Keep(), new[]
            {
                new HwSlot("pad", "金手指",
                    "金手指边角被反复插拔磨出一道亮痕，镀层发暗。",
                    "这内存是从办公机上抽下来的，插拔过很多回。"),
                new HwSlot("chip", "颗粒封装",
                    "两颗颗粒表面有打磨过的雾面，印字是后补上去的。",
                    "颗粒我重印过字，原厂标记早磨掉了。"),
                new HwSlot("smd", "板上贴片",
                    "板上有三处贴片元件发黑，其中一处只剩空焊盘。",
                    "掉了一颗电容，我没补，反正也能点亮。"),
                new HwSlot("edge", "防呆缺口",
                    "防呆缺口边缘崩了一角，板边还有细裂纹。",
                    "插错槽撬过一下，崩了一点。"),
                new HwSlot("flux", "焊点助焊剂",
                    "颗粒底部的焊点泛着一圈助焊剂留下的黄印。",
                    "颗粒是重焊过的，助焊剂没洗干净。")
            }),

            // ---- 内存 64X：单导光条 + 金属马甲 ----
            new HwModel("ram_64x", "hw_hi_ram", "ram", Keep(), new[]
            {
                new HwSlot("screw", "固定螺丝",
                    "两颗固定螺丝的十字口都花了，螺帽边缘掉漆。",
                    "马甲我拆过，螺丝拧花了两颗。"),
                new HwSlot("fin", "散热鳍片",
                    "散热鳍片的齿尖被压弯了三片，齿缝里都是灰。",
                    "鳍片压弯了，我掰过没掰直。"),
                new HwSlot("bar", "导光条",
                    "导光条中间有一块发暗的斑，右端还偏了色。",
                    "灯条有一块不亮了，就这么放着。"),
                new HwSlot("pad", "金手指",
                    "金手指表面有一层被蹭过的雾，镀层发暗。",
                    "金手指我擦过，越擦越花。"),
                new HwSlot("seam", "壳体接缝",
                    "壳体接缝处有一道撬痕，漆沿着缝崩了一圈。",
                    "马甲我是撬开的，缝那儿崩了漆。")
            }),

            // ---- 内存 128X：双导光条 + 顶部缺口 ----
            new HwModel("ram_128x", "hw_hi_ram_dual", "ram", Keep(), new[]
            {
                new HwSlot("screw", "固定螺丝",
                    "两颗固定螺丝的十字口都花了，螺帽边缘掉漆。",
                    "马甲我拆过，螺丝拧花了两颗。"),
                new HwSlot("fin", "散热鳍片",
                    "散热鳍片齿尖被压弯过，齿缝里积着一层灰。",
                    "鳍片压弯了，我掰过没掰直。"),
                new HwSlot("bar", "导光条",
                    "两条导光条里有一条亮度不匀，中段整段发暗。",
                    "那条灯带中间烧过一次，还能亮就不管了。"),
                new HwSlot("pad", "金手指",
                    "金手指边角发亮，镀层被磨薄了一层。",
                    "这条内存插拔过很多回，磨是有的。"),
                new HwSlot("notch", "顶部缺口",
                    "顶部缺口边缘崩了一块，塑料上留着毛刺。",
                    "装马甲的时候磕掉了一块，不影响用。")
            }),

            // ---- 组装式游戏终端 ----
            new HwModel("console", "hw_hi_console", "console", Keep(0, 1, 2, 3, 4), new[]
            {
                new HwSlot("screw", "框架螺丝",
                    "框架螺丝的十字口拧花了，螺帽边上留下一圈掉漆。",
                    "机箱我拆开清过灰，螺丝拧花了两颗。"),
                new HwSlot("pin", "底部触点",
                    "底部触点有几格发黑，边缘泛着点蚀的绿斑。",
                    "触点氧化了，我拿砂纸蹭过，没蹭干净。"),
                new HwSlot("hub", "风扇轮毂",
                    "风扇轮毂外圈发黑，扇叶根部糊着一层旧灰。",
                    "这台机器的风扇用了两年，一直没换。"),
                new HwSlot("plate", "机身铭牌",
                    "铭牌边角翘起，表面被划花过，型号那一行也淡了。",
                    "铭牌被我刮过一次，型号看不清了。"),
                new HwSlot("conn", "双排连接器",
                    "双排连接器有几根针歪了，塑料口也发黄。",
                    "插排线的时候掰歪了几根针。")
            }),
        };

        // ================================================================ 题库查询
        internal static HwModel ModelFor(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            for (int i = 0; i < Models.Length; i++)
                if (Models[i].Key == key) return Models[i];
            return null;
        }

        /// <summary>柜台 id（hw_ram_128x / hw_ram_128x_refurb）→ 型号表。</summary>
        internal static HwModel ModelOfId(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (id.StartsWith("hw_", StringComparison.Ordinal)) id = id.Substring(3);
            if (id.EndsWith(RefurbSuffix, StringComparison.Ordinal))
                id = id.Substring(0, id.Length - RefurbSuffix.Length);
            return ModelFor(id);
        }

        /// <summary>
        /// 已发布的柜台 id → Part。**整键**匹配：只有 <c>Part.Id</c> 与
        /// <c>Part.Id + RefurbSuffix</c>（= <see cref="RegisterEntries"/> 真正注册的那两批）算命中，
        /// 别的模组叫 hw_gpu_* 的物品一律返回 null，绝不按前缀猜型号。
        /// </summary>
        internal static Part PartOfId(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            for (int i = 0; i < Parts.Length; i++)
            {
                Part p = Parts[i];
                if (p == null) continue;
                if (string.Equals(id, p.Id, StringComparison.Ordinal)) return p;
                if (string.Equals(id, p.Id + RefurbSuffix, StringComparison.Ordinal)) return p;
            }
            return null;
        }

        internal static HwModel ModelOf(GameItem item)
        {
            try
            {
                if (item == null) return null;
                return ModelOfId(item.identifier);
            }
            catch { return null; }
        }

        internal static string HwKind(GameItem item)
        {
            HwModel m = ModelOf(item);
            return m == null ? null : m.Kind;
        }

        // gemini 写的硬件描述（全新/翻新共用）
        internal static readonly Dictionary<string, string> Descs =
            new Dictionary<string, string>
        {
            { "gpu_mk1", "不需外接供电的短板显卡，插上就能用。" },
            { "gpu_mk2", "中端双风扇显卡，下层区公共终端室和私人终端最常用的型号。" },
            { "gpu_mk3", "三风扇旗舰显卡，体积大、功耗高，普通小机箱装不下。" },
            { "ram_32x", "基础款内存条，没有散热片，办公终端的常见配置。" },
            { "ram_64x", "带金属散热片的中端内存条，组装游戏终端的常见配置。" },
            { "ram_128x", "大容量高频内存条，带双导光条的高马甲。" },
            { "console", "已预装主板和电源的空机箱，显卡和内存的槽位都还空着。" },
        };

        // gemini 写的硬件风味文本（全新/翻新共用）
        internal static readonly Dictionary<string, string> Flavors =
            new Dictionary<string, string>
        {
            { "gpu_mk1", "运行方块工坊勉强够用，别指望更多了。" },
            { "gpu_mk2", "市面上流通量最大，也是最容易买到翻新货的型号。" },
            { "gpu_mk3", "真正的全新件一般只出现在上层区的采购单上。" },
            { "ram_32x", "开着游戏就别同时运行别的程序了。" },
            { "ram_64x", "插满两条，市面上大多数游戏都能流畅运行。" },
            { "ram_128x", "买这东西的人，多半不只是为了玩游戏。" },
            { "console", "外观不算好看，但散热设计还算可靠。" },
        };

        internal static readonly Part[] Parts =
        {
            // ---- 显卡：三代，代数越高容量/带宽越大 ----
            new Part("gpu_mk1", "「棱镜」MK-I 光栅协处理器",
                "不需外接供电的短板显卡，插上就能用。",
                "“运行方块工坊勉强够用，别指望更多了。”",
                180L, TagGpu, "gpu"),
            new Part("gpu_mk2", "「棱镜」MK-II 光栅协处理器",
                "中端双风扇显卡，下层区公共终端室和私人终端最常用的型号。",
                "“市面上流通量最大，也是最容易买到翻新货的型号。”",
                420L, TagGpu, "gpu"),
            new Part("gpu_mk3", "「棱镜」MK-III 光栅协处理器",
                "三风扇旗舰显卡，体积大、功耗高，普通小机箱装不下。",
                "“真正的全新件一般只出现在上层区的采购单上。”",
                900L, TagGpu, "gpu"),

            // ---- 内存：容量按 X 计 ----
            new Part("ram_32x", "光栈内存条 32X",
                "基础款内存条，没有散热片，办公终端的常见配置。",
                "“开着游戏就别同时运行别的程序了。”",
                90L, TagRam, "ram"),
            new Part("ram_64x", "光栈内存条 64X",
                "带金属散热片的中端内存条，组装游戏终端的常见配置。",
                "“插满两条，市面上大多数游戏都能流畅运行。”",
                220L, TagRam, "ram"),
            new Part("ram_128x", "光栈内存条 128X",
                "大容量高频内存条，带双导光条的高马甲。",
                "“买这东西的人，多半不只是为了玩游戏。”",
                480L, TagRam, "ram"),

            // ---- 主机 ----
            new Part("console", "组装式游戏终端",
                "已预装主板和电源的空机箱，显卡和内存的槽位都还空着。",
                "“外观不算好看，但散热设计还算可靠。”",
                650L, TagConsole, "console"),
        };

        internal static Part Find(string key)
        {
            for (int i = 0; i < Parts.Length; i++)
                if (Parts[i].Key == key) return Parts[i];
            return null;
        }

        // ================================================================ 注册
        private static bool _hooked;
        private static bool _lateHooked;
        private static ModItemDirectory _liveDir;

        internal static void Register()
        {
            try
            {
                if (!_hooked)
                {
                    ModHook.OnModItemDirectoryInit += OnDirectoryInit;
                    _hooked = true;
                }
                if (!_lateHooked)
                {
                    // 宿主读档顺序：先 Normal（解码库存 / 移除工厂临时 Feature），
                    // 再按 uniqueId 重新挂存档 Feature，最后才发 Late。
                    // 旧档的检视证据迁移只能挂在这个点上，工厂和 Normal 都太早。
                    ModHook.OnGameLoadedLate += OnGameLoadedLate;
                    _lateHooked = true;
                }
                RegisterIntoLive();
                ArcLog.Info("game hardware registered: " + Parts.Length + " parts (gpu/ram/console)");
            }
            catch (Exception e) { ArcLog.Error("GameHardware.Register failed", e); }
        }

        private static void OnGameLoadedLate()
        {
            try { ArcInspect.MigrateLoadedInventory(); }
            catch (Exception e) { ArcLog.Error("ArcHardware.OnGameLoadedLate failed", e); }
            // 终端的插槽内容由宿主读档恢复；配置文案与集装溢价必须按"恢复后的实际装着什么"重算
            try { ArcConsole.RefreshLoadedConsoles(); }
            catch (Exception e) { ArcLog.Error("ArcHardware console refresh failed", e); }
        }

        private static void OnDirectoryInit(ModItemDirectory dir)
        {
            _liveDir = dir;
            try { RegisterEntries(dir); }
            catch (Exception e) { ArcLog.Error("GameHardware.OnDirectoryInit failed", e); }
        }

        internal static void RegisterIntoLive()
        {
            ModItemDirectory dir = _liveDir;
            if (dir == null)
            {
                try { dir = UnityEngine.Object.FindObjectOfType<ModItemDirectory>(); }
                catch { }
            }
            if (dir == null)
            {
                ArcLog.Info("ArcHardware: ModItemDirectory 尚未就绪，等游戏载入后再注册");
                return;
            }
            _liveDir = dir;
            RegisterEntries(dir);
            ArcLog.Info("ArcHardware: entries registered into live directory");
        }

        internal static void RegisterEntries(ItemDirectory dir)
        {
            // dir 允许为 null：工厂本身会记在 ArcRegistry 里，
            // 这样即使引擎目录表坏了，物品也能照常造出来（见 ArcItemFactoryPatch）。
            for (int i = 0; i < Parts.Length; i++)
            {
                Part p = Parts[i];
                Part captured = p;
                // 全新件
                ArcRegistry.Add(dir, captured.Id, () => Create(captured, false));
                // 翻新件（外观同价，真相是翻新）
                ArcRegistry.Add(dir, captured.Id + RefurbSuffix, () => Create(captured, true));
            }
        }

        // ================================================================ 物品构造
        private static GameItem Create(Part p, bool refurbished)
        {
            GameItem item = ArcAssets.NewItem(p.Sprite);
            item.name = p.Name;
            item.shortDescription = Descs.ContainsKey(p.Key) ? Descs[p.Key] : p.Desc;
            item.flavorText = Flavors.ContainsKey(p.Key) ? Flavors[p.Key] : p.Flavor;
            item.unitValue = p.Value;

            item.EnableTag(TagHardware);
            item.EnableTag(p.Tag);
            // 展柜「硬件」专类的物品侧标识：只对显卡与内存打（整机终端不进本批专类，
            // 仍按原版 MATERIAL 处理），且只 EnableTag、绝不 SetGameItemType ——
            // 物品类型保持不变，player 可见的「[硬件]」由 ArcShowcase 的 tooltip 窄补丁追加。
            if (p.Kind == "gpu" || p.Kind == "ram")
            {
                item.EnableTag(ArcShowcasePolicy.TagHardwareGoods);
            }
            // 「材料」= 原版对电子元件的归类（common_electronic / rare_electronic /
            // hypertech_electronic 全在 MaterialDirectory 里挂 MATERIAL）。
            // 刻意**不用** MACHINE / MODULE / NODE：那三个会让 PlayerStore.OnItemBought
            // 把显卡内存算进 machineryBoughtCount 与机械成就，还会被冰箱/工具箱/模块仓
            // 当成机器处理 —— 都会污染原版统计与容器逻辑。
            ArcTypes.Set(item, ArcTypes.Material);
            try { InspectableHelper.InitInspectableItem(item); } catch { }

            item.AddItemFeature(ConditionFeature(refurbished));
            // 放大镜检视：全新件五项全干净；翻新件只在本型号的合法部位里抽 1~3 处。
            // 必须直接传 Part.Key —— 工厂执行期间 item.identifier 还是空字符串。
            ArcInspect.AssignChecks(item, !refurbished, 3, p.Key);

            if (refurbished)
            {
                // 翻新件的名字、描述、风味必须与全新件**逐字一致**，
                // 任何一点差别都会让玩家在物品栏里直接看穿。
                item.shortDescription = Descs.ContainsKey(p.Key) ? Descs[p.Key] : p.Desc;
                item.flavorText = Flavors.ContainsKey(p.Key) ? Flavors[p.Key] : p.Flavor;
            }

            // 整机（含翻新整机）挂上真实的主板扩展仓插槽窗口：
            //   1 个显卡插槽 + 2 个内存插槽，插满给集装溢价，空载/半成品如实显示。
            // 其它型号（显卡、内存）不需要窗口。
            if (p.Kind == "console")
            {
                try { ArcConsole.Attach(item); }
                catch (Exception e) { ArcLog.Error("console attach failed", e); }
            }

            return item;
        }

        /// <summary>全新 / 翻新 两层条件。</summary>
        private static ItemFeature ConditionFeature(bool refurbished)
        {
            ItemFeature f = new ItemFeature(FeatureCondition);
            f.identifier = FeatureCondition;
            f.category = CategoryCondition;
            f.useCondition = true;
            f.isFeatureMatch = true;

            ItemCondition fresh = new ItemCondition
            {
                category = CategoryCondition,
                identifier = CondNew,
                display = "成色：全新件",
                modValue = 0,
                modValueDisplay = 0,
                isTransformative = true,
                compareValue = 0,
            };

            ItemCondition worn = null;
            if (refurbished)
            {
                worn = new ItemCondition
                {
                    category = CategoryCondition,
                    identifier = CondRefurb,
                    display = "成色：翻新件",
                    // modValue 才是真实扣价口径（1 + modValue/100）
                    modValue = RefurbPenalty,
                    modValueDisplay = RefurbPenalty,
                    isTransformative = true,
                    compareValue = -50,
                };
            }

            f.fakeCondition = fresh;                       // 未鉴定：看着是全新
            f.realCondition = refurbished ? worn : fresh;  // 真相
            try
            {
                f.SetPublicDisplay("成色：全新件");
                f.SetActualDisplay("成色：" + (refurbished ? "翻新件" : "全新件"));
            }
            catch { }
            return f;
        }

        // ================================================================ 对外
        internal static bool IsHardware(GameItem item)
        {
            try { return item != null && item.IsTag(TagHardware); } catch { return false; }
        }

        /// <summary>分类看**恢复后的真实条件**，不看 _refurb 后缀，也不看公开文字。</summary>
        internal static bool IsRefurbished(GameItem item)
        {
            try
            {
                if (item == null) return false;
                ItemFeature f = item.FindItemFeatureByCategory(CategoryCondition);
                return f != null && f.realCondition != null && f.realCondition.identifier == CondRefurb;
            }
            catch { return false; }
        }

        /// <summary>
        /// 维修成功：把翻新件真正修成良品（真实条件也切回全新），
        /// 这样"修好再卖"是正当生意，而不是只能靠伪装。
        ///
        /// 成色与检视证据必须在同一次操作里一起更新 —— 以前这里只换了成色，
        /// 结果会出现"估价按全新、镜下还留着翻新痕迹"的货。
        /// </summary>
        internal static bool RepairToGood(GameItem item)
        {
            try
            {
                if (item == null) return false;
                ItemFeature f = item.FindItemFeatureByCategory(CategoryCondition);
                if (f == null) return false;
                ItemCondition fresh = new ItemCondition
                {
                    category = CategoryCondition,
                    identifier = CondNew,
                    display = "成色：整备良品",
                    modValue = 0,
                    modValueDisplay = 0,
                    isTransformative = true,
                    compareValue = 0,
                };
                f.fakeCondition = fresh;
                f.realCondition = fresh;
                try { f.SetActualDisplay("成色：整备良品"); } catch { }
                // 同一操作里把检视痕迹一并抹掉（整备良品 = 没有可指的破绽）
                ArcInspect.ClearChecks(item);
                ArcLog.Info("RepairToGood: 成色与检视证据已同步清空 " + item.identifier);
                return true;
            }
            catch (Exception e) { ArcLog.Error("RepairToGood failed", e); return false; }
        }
    }
}
