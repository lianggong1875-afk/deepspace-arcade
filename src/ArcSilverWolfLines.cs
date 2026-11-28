using System.Collections.Generic;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 「银狼」（Silver Wolf）全套角色设定、引导剧情、上门供货、加密专线与四态表情台词。
    /// 由主模型亲自以《崩坏：星穹铁道》银狼角色扮演代入法撰写：
    /// 慵懒、毒舌、把空间站黑市贸易当成沙盒经营关卡来通关的天才骇客与资深复古游戏玩家；
    /// 严守西方深空科幻当铺语感，零游戏面板数值词（如 +30%、LV、Buff），零中式古风当铺黑话。
    /// </summary>
    internal static class ArcSilverWolfLines
    {
        internal const string ClientIdIntro = "arc_silverwolf_intro";
        internal const string ClientIdSupply = "arc_silverwolf_supply";
        internal const string ClientIdDelivery = "arc_silverwolf_delivery";

        internal const string DisplayName = "银狼";
        internal const string SpeakerName = "银狼";

        internal const long PhoneNumber = 7699L;
        internal const string PhoneDialogFuncId = "ARC_SILVERWOLF_PHONE";
        internal const string PhoneLocId = "arc_silverwolf_phone";
        internal const int PhoneCooldownDays = 2;

        internal const string SpriteNeutral = "sw_portrait";
        internal const string SpriteHappy = "sw_happy";
        internal const string SpriteSad = "sw_sad";
        internal const string SpriteAfraid = "sw_afraid";

        // ================================================================
        // 一、首次登门引导剧情（arc_silverwolf_intro，不可轰走，赠送新手礼包与名片号码）
        // ================================================================

        internal const string IntroLine1 =
            "哟，六号环这家店换新老板了？屏蔽做得还行，连巡逻队的扫描都绕着走。";

        internal const string IntroReply1A = "你是谁？买东西还是卖东西？";
        internal const string IntroReply1B = "只要付得起信用点，什么客人都接待。";

        internal const string IntroLine2 =
            "银狼。别紧张，我不是治安部的，也没兴趣碰你那台收银机——里面那点余额，连两罐汽水都买不起。";

        internal const string IntroLine3 =
            "我顺着外环的货单找到这儿的。这片区域的游戏盘和主机配件缺货很久了，你这柜台却空荡荡的……有点浪费这么好的位置啊。";

        internal const string IntroReply3A = "外环也能搞到游戏盘和显卡？";
        internal const string IntroReply3B = "听起来你手里有稳定的货源？";

        internal const string IntroLine4 =
            "外环什么都不缺，前提是你分得清真假。听好了，新手教程我只讲一遍——跳过的话，亏了可没法读档重来。";

        internal const string IntroLine5 =
            "第一，这儿流通的游戏盘多半是盗版。颜色不对、封条动过、内圈没防伪码，拿放大镜看一眼就知道。至于你要不要自己弄台刻录机……随你便咯。";

        internal const string IntroLine6 =
            "第二，空间站里翻新的显卡和内存到处都是，有磨损痕迹的根本卖不上价。不过用整备套件处理干净，照样能卖出好价钱。要是凑齐空机箱、显卡和两条内存，直接装成整机卖会划算得多。";

        internal const string IntroLine7 =
            "两本鉴别手册和几张试手的光盘放柜台上了，算送你的新手礼包。顺便记一下这个号码——7699，缺刻录机、镜像芯片或者整备工具的话，直接打给我。";

        internal const string IntroReplyEnd = "记下了，合作愉快。";

        internal const string IntroLine8 =
            "好了，该交代的都说完了。我每周会抽空来一趟，清点多出来的货——别开局没几天就关门了，那样多没意思。拜拜。";

        // ================================================================
        // 二、每周定期上门供货（arc_silverwolf_supply，类似退休枪匠，带本周新作情报）
        // ================================================================

        internal static readonly string[] SupplyGreetings = new string[]
        {
            "来清一下库存。刚从外环顺出来一批货，芯片、耗材和硬件都在这儿，挑用得上的吧。",
            "今天也正常营业啦？看来还没倒闭嘛。这批货刚弄到手，快点挑吧。",
            "打完一局出来透透气，顺便给你送点货。都是挑过的好东西，报价可别太小气。",
            "外环那边有几个机房在清备件，我顺手挑了些状态不错的带过来，看看要哪些。",
            "货都在台面上了，快点挑完吧。…忘了还有副本要刷，得赶紧回去。"
        };

        /// <summary>当银狼上门时，顺口透露本周空间站最抢手的热门大作。</summary>
        internal static string BuildHotReleaseTip(string hotTitleName)
        {
            if (string.IsNullOrEmpty(hotTitleName))
            {
                return "对了，这周没什么特别火的新游戏，按平时的卖就行。";
            }
            return "顺便告诉你个消息，这周大家都在找《" + hotTitleName + "》，正版盘摆上去应该很好卖。至于要不要趁现在多刻几张……看你自己怎么玩咯。";
        }

        // ================================================================
        // 三、四态表情联动反馈台词（高兴 / 失落 / 惊恐）
        // ================================================================

        internal static readonly string[] DealHappyLines = new string[]
        {
            "这才像样，跟你交易省事多了。",
            "嗯，手速还行。下次有稀罕镜像再给你留着。",
            "眼光不错，挑走的都是抢手货。"
        };

        internal static readonly string[] LeaveEmptySadLines = new string[]
        {
            "一件都不要？早知道就不跑这一趟了。",
            "小气，也不多买点。攒够信用点再打给我吧。",
            "看半天结果什么都不买……真无聊，走了。"
        };

        internal static readonly string[] ShotgunAfraidLines = new string[]
        {
            "喂，认真的？有话好好说，拿枪指着我可不算什么好玩的游戏。",
            "等一下，把枪口挪开！我只是来送货的，没必要动真格吧？",
            "冷静点，你要是真开了枪，以后谁还给你供镜像芯片？"
        };

        // ================================================================
        // 四、电话加密专线（7699）对白与次日送货上门对白
        // ================================================================

        internal const string PhoneNotReady =
            "（忙音……线路尚未接通。）";

        internal const string PhoneCooldown =
            "线路刚跑过一趟，先歇两天吧，别一直按重播键啊。";

        internal const string PhonePendingTomorrow =
            "上一单已经排上了，明天开店第一位给你送过去，别急着催。";

        internal const string PhonePendingAtDoor =
            "人已经在你店门口排着队了，按铃叫下一位就能收货。要是真卡单了也可以先取消重下。";

        internal const string PhonePendingDispatchedNow =
            "刚才那单漏排了，我已经把送货排到你店门口下一位了，挂完按铃就能收货；要重选也能直接取消。";

        internal const string PhonePendingNextOpen =
            "这单已经排在下次开店第一位了，拉闸营业就能收货；要是老档卡住了也可以直接取消重下。";

        internal const string PhoneOptPendingKeep = "[行，按原单收货]";
        internal const string PhoneOptPendingCancel = "[取消这单，重置配送状态]";

        internal const string PhonePendingKeepReply =
            "行，留意门口吧，货到柜台直接结账。挂了。";

        internal const string PhonePendingCancelReply =
            "好了，旧单已经给你撤掉了，线路也清干净了。需要什么直接重拨 7699 就行。";

        internal const string PhoneGreeting =
            "银狼。线路加密过了，治安部听不见，缺什么直接说。";

        internal const string PhoneHubPrompt =
            "今天想补哪一类货？选好了我明天给你送过去。";

        // 二级页：电话界面的选项列表是往上长的，一屏只放得下 3 行
        // （第 4 行会被下方背包窗口压住、点不到），所以 4 个补给包拆成两级：
        //   一级：刻录耗材类 / 硬件整备类 / 挂断
        //   二级：各自的两三种包
        internal const string PhoneGroupBurnPrompt =
            "刻录这边要哪样？空白盘和镜像芯片，还是连刻录机一起要？";
        internal const string PhoneGroupHardwarePrompt =
            "硬件这边有两种：带显卡和内存的空机箱，或者一套整备工具和收纳盒。要哪个？";

        internal const string PhoneOptBurnGroup = "[刻录耗材：空白盘与镜像芯片]";
        internal const string PhoneOptHardwareGroup = "[硬件与整备：装机 / 整备工具]";

        /// <summary>当天配不齐的包裹，选项标签后面拼这个后缀（配合选项置灰）。</summary>
        internal const string PhoneOptOutOfStock = "（今日缺货）";

        /// <summary>电话簿联系人状态：这一单还在路上（原版这里只会显示「就绪」）。</summary>
        internal const string PhoneStatusDelivering = "配送中";

        internal const string PhoneOptBurnPack = "[刻录补给包：空白盘 + 镜像芯片]";
        internal const string PhoneOptMachinePack = "[台式刻录机 + 打印芯片]";
        internal const string PhoneOptHardwarePack = "[装机硬件包：机箱 / 显卡 / 内存]";
        internal const string PhoneOptRefurbPack = "[整备工具包：套件 / 修复膏 / 收纳盒]";
        internal const string PhoneOptHangup = "[先不订了，挂断]";
        internal const string PhoneOptBack = "[回去重选]";

        internal const string PhoneConfirmOrder =
            "行，记下来了。明天留意柜台，货到了记得付钱。挂了。";

        internal const string PhoneHangupReply =
            "没事就别乱打这个号，我这边游戏还没打完呢。拜拜。";

        internal static readonly string[] DeliveryGreetings = new string[]
        {
            "昨天订的货我顺路带过来了。全在柜台上，点完直接结账吧。",
            "你要的货到了。我都检查过了，没问题，直接收货吧。"
        };

        // ================================================================
        // 五、热销情报文案
        // ================================================================

        internal static readonly string[] BuyerHotTitleHints = new string[]
        {
            "对了，你有《{0}》吗？这周整个居住环都在联机玩这个，有现货的话我出高价收！",
            "先问一嘴，店里进到《{0}》没？最近这游戏火得离谱，找了好几家都断货。"
        };

        // ================================================================
        // 六、取词辅助（四态表情 / 随机问候都用同一套抽签规则，避免各处各写一遍）
        // ================================================================

        /// <summary>从一组台词里随机抽一句；空数组或空串返回 null（调用方据此决定要不要开口）。</summary>
        internal static string PickLine(string[] lines)
        {
            if (lines == null || lines.Length == 0) return null;
            int i = RNG.GetRandomInt(0, lines.Length - 1);
            if (i < 0 || i >= lines.Length) i = 0;
            string s = lines[i];
            return string.IsNullOrEmpty(s) ? null : s;
        }
    }
}
