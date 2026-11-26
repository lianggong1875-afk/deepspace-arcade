using System;

namespace DeepSpaceArcade
{
    /// <summary>
    /// Portrait Studio 来源声明 —— **运行时不调用**，只为让它的 IL 扫描认领我们的立绘。
    ///
    /// ## 它怎么认来源
    /// 它用 Mono.Cecil 逐个读模组 DLL 的方法体，找「`stfld StoreClient::spriteName`」这条指令，
    /// 并要求**紧邻的前一条是 `ldstr`（字符串常量）**，然后把这个常量登记成该模组的 sprite key
    /// （`CharacterCatalog.AddMod(key, modId, …)`）。命中之后，Studio 的「人物来源」里才会出现
    /// 「深空电玩」，这些 key 也才会归到它名下；否则一律显示「来源未识别（可能未启用）」。
    ///
    /// ## 为什么我们需要这个文件
    /// 我们真正的赋值走的是方法调用：
    /// <code>
    /// c.spriteName = Face(face, true);   // IL: call  →  前一条不是 ldstr，扫不到
    /// </code>
    /// 所以 8 个 NPC + 银狼四态在 Studio 里全是「来源未识别」。key 本身是编译期常量
    /// （见 <see cref="ArcClients"/> 里的 Face 常量），只是赋值形态让它看不见。
    ///
    /// ## 这里为什么写成裸赋值
    /// 只为一件事：让每条赋值构成一个 `ldstr` + `stfld StoreClient::spriteName` 配对。
    /// 一旦改成 `client.spriteName = SomeMethod(...)`、数组取值或字符串拼接，扫描立刻失效。
    /// **不要"优化"成循环或查表** —— 那会让这一整块白写。
    ///
    /// ## 它对游戏行为零影响
    /// 没有任何调用点；不进 <see cref="ArcClients"/> 的建客流程；不改 spriteName 的实际取值
    /// （真正的取值仍由 <see cref="ArcClients"/> 的 Face() 按剧情决定）。删掉它游戏照跑，
    /// 只是 Studio 里又变回「来源未识别」。
    ///
    /// ## 静态差分
    /// 银狼四态本来就是四个独立 sprite key、由剧情切换，这里逐个列出即可，
    /// **不需要**接 portrait-studio-dynamic 那套接管接口（那套会让 Studio 取得写图权）。
    /// </summary>
    internal static class ArcPortraitDeclaration
    {
        /// <summary>
        /// 仅供 Portrait Studio 的 IL 扫描识别来源。**永远不要调用它。**
        /// 每个 key 都必须保持「一个字段赋值 + 一个字符串字面量」的形状。
        /// </summary>
        internal static void DeclareForStudio(StoreClient client)
        {
            // 散客买家（8 个 NPC 中的 4 个）
            client.spriteName = "dnpc_buyer_01";
            client.spriteName = "dnpc_buyer_02";
            client.spriteName = "dnpc_buyer_03";
            client.spriteName = "dnpc_buyer_04";

            // 散客卖家（8 个 NPC 中的另外 4 个）
            client.spriteName = "dnpc_seller_01";
            client.spriteName = "dnpc_seller_02";
            client.spriteName = "dnpc_seller_03";
            client.spriteName = "dnpc_seller_04";

            // 银狼四态：四个独立 sprite key，剧情驱动切换（静态差分，不接管）
            client.spriteName = "sw_portrait";
            client.spriteName = "sw_happy";
            client.spriteName = "sw_sad";
            client.spriteName = "sw_afraid";
        }
    }
}
