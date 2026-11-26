using System.Collections.Generic;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 杂项与刻录源芯片的文案（按用户定稿的「深空当铺风格重写版」）。
    /// 铁律：同一件货的正版与盗版、全新与翻新，名称/描述/风味必须逐字一致。
    /// </summary>
    internal static class ArcTexts
    {
        /// <summary>两本鉴定手册的物品 id（由 Books/*.json 的 item 段注册，这里只是避免各文件各写一遍字面量）。</summary>
        internal const string IdManualDisc = "arc_manual";
        internal const string IdManualHardware = "arc_hw_manual";

        internal static readonly Dictionary<string, string> Names =
            new Dictionary<string, string>
        {
            { "gd_blank", "空白光盘" },
            { "arc_disc_case", "光盘收纳盒" },
            { "arc_burner", "光盘刻录机" },
            { "arc_chip_blank", "空白盘打印芯片" },
            { "arc_manual", "鉴别手册" },
            { "arc_refurb_kit", "电子整备套件" },
            { "arc_disc_polish", "光盘修复膏" },
            { "arc_chip_thatgame", "刻录源芯片（那个游戏 VI）" },
            { "arc_chip_brokenring", "刻录源芯片（碎环）" },
            { "arc_chip_blackape", "刻录源芯片（黑猿：斗战）" },
            { "arc_chip_biohazard", "刻录源芯片（活体危机：安魂）" },
            { "arc_chip_wasteland", "刻录源芯片（荒野之地 4）" },
            { "arc_chip_blockcraft", "刻录源芯片（方块工坊）" },
            { "arc_chip_neon2077", "刻录源芯片（霓虹 2077）" },
            { "arc_chip_starfield", "刻录源芯片（深空：星野）" },
        };

        internal static readonly Dictionary<string, string> Desc =
            new Dictionary<string, string>
        {
            { "gd_blank", "尚未写入数据的空白光盘，可直接放进刻录机使用。" },
            { "arc_disc_case", "硬质塑料收纳盒，内衬可以横放盒装盘，也能竖排收纳。夹层放得下小件私货：与几张正常光盘混在一起时，安检翻查的概率会低很多。" },
            { "arc_burner", "旧式台式刻录设备。插入刻录源芯片后，可将游戏数据写入空白光盘。" },
            { "arc_chip_blank", "3D 打印机的模板芯片。配两个塑料就能压出一张空白光盘，芯片本身不消耗。" },
            { "arc_manual", "帮助识别假冒游戏光盘与翻新硬件的实用手册。" },
            { "arc_refurb_kit", "内含导热垫片、触点复活剂与精密螺丝批，可将翻新硬件整备为良品。" },
            { "arc_disc_polish", "微米级光学树脂研磨膏，可抚平游戏光盘读取面的细痕与划伤。" },
            { "arc_chip_thatgame", "存有《那个游戏 VI》完整镜像的芯片，插入刻录机即可刻录光盘。" },
            { "arc_chip_brokenring", "存有《碎环》游戏镜像的芯片，数据校验已经修正。" },
            { "arc_chip_blackape", "存有《黑猿：斗战》完整镜像的大容量芯片。" },
            { "arc_chip_biohazard", "存有《活体危机：安魂》刻录源的旧芯片，直接从正版光盘提取。" },
            { "arc_chip_wasteland", "存有《荒野之地 4》完整镜像与武器扩展包的芯片。" },
            { "arc_chip_blockcraft", "存有《方块工坊》镜像的小容量芯片，数据小得离谱。" },
            { "arc_chip_neon2077", "存有《霓虹 2077》镜像的芯片，附带玩家自制的修复补丁。" },
            { "arc_chip_starfield", "金属外壳的高速存储芯片，存有《深空：星野》完整镜像。" },
        };

        internal static readonly Dictionary<string, string> Flavor =
            new Dictionary<string, string>
        {
            { "gd_blank", "外环工厂成批流出的廉价光盘，刻上热门游戏就能卖出高价。" },
            { "arc_disc_case", "光盘一多，没有它根本找不到想要的那一张。盒里夹层塞得下小件私货，混几张正常光盘进去更像正经行李。" },
            { "arc_burner", "运行时噪音很大，晚上使用最好关紧门窗。" },
            { "arc_chip_blank", "别弄丢，这东西外环常年缺货。" },
            { "arc_manual", "前任店主留下的，页边已经翻卷了。" },
            { "arc_refurb_kit", "把渗油硅脂和氧化焊点清理干净，老矿卡也能再战三年。" },
            { "arc_disc_polish", "对付二手盘读不出档的老毛病最管用，但变不出正版防伪码。" },
            { "arc_chip_thatgame", "正版渠道管得太严，这枚芯片比原盘更难买到。" },
            { "arc_chip_brokenring", "可以正常存档，只是加载画面偶尔会慢几秒。" },
            { "arc_chip_blackape", "数据装得很满，刻录的时候别碰机器。" },
            { "arc_chip_biohazard", "原盘的主人早就离开空间站了。" },
            { "arc_chip_wasteland", "连联机补丁也一并打包好了。" },
            { "arc_chip_blockcraft", "最便宜的一款，宿舍里几乎人手一张。" },
            { "arc_chip_neon2077", "据说比官方首发版本还要稳定。" },
            { "arc_chip_starfield", "最好别打听它是从哪家公司的主机里拆出来的。" },
        };

        /// <summary>
        /// 检视面板标题里那半句"这是哪一类硬件"。
        /// 硬盘/内存/整机各有各的部位，标题也跟着分开，玩家一眼知道自己在看什么。
        /// </summary>
        internal static readonly Dictionary<string, string> HwKindTitles =
            new Dictionary<string, string>
        {
            { "gpu", "显卡检视" },
            { "ram", "内存条检视" },
            { "console", "整机检视" },
        };

        internal static string HwKindTitle(string kind)
        {
            string v;
            return (kind != null && HwKindTitles.TryGetValue(kind, out v)) ? v : "硬件检视";
        }

        internal static string N(string id)
        {
            string v;
            return (id != null && Names.TryGetValue(id, out v)) ? v : null;
        }

        internal static string D(string id)
        {
            string v;
            return (id != null && Desc.TryGetValue(id, out v)) ? v : "";
        }

        internal static string F(string id)
        {
            string v;
            return (id != null && Flavor.TryGetValue(id, out v)) ? v : "";
        }
    }
}
