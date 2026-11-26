# -*- coding: utf-8 -*-
"""v3 复验：全量物品占格审计 + 光盘 2x2 碰撞取证 + 银狼四态立绘真机抓拍。

用法：
    python v3_verify.py shapes
    python v3_verify.py disc
    python v3_verify.py sw
    python v3_verify.py states

铁律：
  · 全程零物理鼠标 / 零键盘 / 零窗口焦点抢占（所有交互走 Unity 内部 API）。
  · 截图只来自 ScreenCapture.CaptureScreenshotAsTexture()。
  · 只碰 slot 1 测试档，测完回主菜单，不写存档。
"""
import json
import os
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import live_v3 as L                              # noqa: E402
from live_v3 import probe, shot, collect, step, wait, RESULTS   # noqa: E402

DISC_A = "gd_g_neon2077"
DISC_B = "gd_g_thatgame"


def clear_counter():
    probe("closeall")
    if (probe("status") or {}).get("current"):
        probe("dismiss")
        wait(2.8)
    probe("closeall")
    wait(0.3)


# ==================================================================== 阶段 1：全量占格审计
def phase_shapes():
    print("[1] 全量物品占格审计（Shape Audit）")
    st = probe("status") or {}
    step("在测试档 slot 1", st.get("saveSlot") == 1, st.get("saveSlot"))

    audit = probe("shapes")
    p = os.path.join(HERE, "result_shapes_v3.json")
    with open(p, "w", encoding="utf-8") as f:
        json.dump(audit, f, ensure_ascii=False, indent=1)
    print("    audit -> %s" % p)
    RESULTS["shapes"] = {k: audit.get(k) for k in
                         ("ok", "gridSize", "itemCount", "pass", "fail", "totalHoles",
                          "noExpectation", "oldAlgorithmBrokenItems", "oldAlgorithmHoles")}

    step("gridSize == 16", audit.get("gridSize") == 16, audit.get("gridSize"))
    step("物品总数 46（含两本原版手册）", audit.get("itemCount") == 46, audit.get("itemCount"))
    step("全部物品 shape 尺寸符合规格", audit.get("fail") == 0, {"fail": audit.get("fail")})
    step("全部物品格子 100% 实心（0 hole）", audit.get("totalHoles") == 0, audit.get("totalHoles"))
    step("每个 id 都有预设期望", audit.get("noExpectation") == 0, audit.get("noExpectation"))
    step("旧算法确实会在 16 件盒装光盘上算出缺格（回归对照）",
         audit.get("oldAlgorithmBrokenItems") == 16 and audit.get("oldAlgorithmHoles") == 48,
         {"items": audit.get("oldAlgorithmBrokenItems"), "holes": audit.get("oldAlgorithmHoles")})

    print("\n    %-24s %-8s %-8s %-12s %-7s %-14s %s" %
          ("id", "actual", "expect", "cells", "holes", "oldAlgoCells", "oldHoles"))
    for it in audit.get("items") or []:
        print("    %-24s %-8s %-8s %-12s %-7s %-14s %s" %
              (it.get("id"), it.get("actual"), it.get("expected"), it.get("cells"),
               it.get("holes"), it.get("oldAlgoCells"), it.get("oldAlgoHoles")))
    return audit


# ==================================================================== 阶段 2：光盘 2x2 碰撞
def phase_disc():
    print("[2] 盒装光盘 2x2 占格 / 碰撞 / 竖放 1x2 往返")
    probe("closeall")
    wait(0.3)

    owned = {x.get("id") for x in ((probe("owned") or {}).get("result") or [])}
    for iid in (DISC_A, DISC_B):
        if iid not in owned:
            r = probe("giveinv %s 1" % iid)
            step("柜台上补一张 %s" % iid, bool(r.get("ok")), r.get("count"))
    wait(0.4)

    # 两张盘都切回横放 2x2（背包智能整理模组可能把它们自动转成竖放）
    for iid in (DISC_A, DISC_B):
        info = probe("iteminfo %s" % iid) or {}
        sprite = ((info.get("item") or {}).get("item") or {}).get("sprite") or ""
        if sprite.startswith("gd_box_up_"):
            print("    %s 当前是竖放，先切回横放" % iid)
            probe("toggle %s" % iid)
            wait(0.3)

    for iid in (DISC_A, DISC_B):
        occ = probe("occ %s" % iid)
        step("%s：形状占了 %s 格，且每一格都被引擎判定为已挡住"
             % (iid, occ.get("cellsOfShape")), bool(occ.get("allClaimedBlocked")), occ.get("cells"))
        step("%s：旁边空格放得下 1x1 探针（控制组）" % iid, (occ.get("controlFree") or 0) > 0,
             occ.get("controls"))
        RESULTS.setdefault("occ", {})[iid] = occ

    probe("gridhide")
    painted = []
    for iid in (DISC_A, DISC_B):
        r = probe("gridshow %s smooth" % iid)
        painted.append(r.get("painted"))
        step("%s：绿色占格高亮铺满 4 格" % iid, r.get("painted") == 4, r.get("paintedCells"))
    wait(0.4)
    RESULTS["shot_v3_01"] = shot("v3_01_disc_2x2_grid_fixed", frames=8)

    # 竖放 1x2
    print("    切换其中一张为竖放 1x2")
    t = probe("toggle %s" % DISC_A)
    step("切到竖放后形状 = 1x2 且两格全实心", t.get("shapeW") == 1 and t.get("shapeH") == 2
         and t.get("cells") == "1/1", {"w": t.get("shapeW"), "h": t.get("shapeH"), "cells": t.get("cells")})
    step("竖放后物品仍留在背包里（没被挤掉）", t.get("inInventory") is True, t.get("inInventory"))
    occ2 = probe("occ %s" % DISC_A)
    step("竖放 1x2：两格都被挡住", occ2.get("blockedCells") == 2 and occ2.get("claimedCells") == 2, occ2.get("cells"))
    probe("gridhide")
    r = probe("gridshow %s smooth" % DISC_A)
    step("竖放高亮 = 2 格", r.get("painted") == 2, r.get("paintedCells"))
    wait(0.4)
    RESULTS["shot_v3_01b"] = shot("v3_01b_disc_upright_1x2_grid", frames=8)

    # 切回横放
    print("    切回横放 2x2")
    t2 = probe("toggle %s" % DISC_A)
    step("切回横放后形状 = 2x2 且四格全实心", t2.get("shapeW") == 2 and t2.get("shapeH") == 2
         and t2.get("cells") == "11/11", {"w": t2.get("shapeW"), "h": t2.get("shapeH"), "cells": t2.get("cells")})
    occ3 = probe("occ %s" % DISC_A)
    step("切回横放后四格重新全部被挡住", occ3.get("blockedCells") == 4, occ3.get("cells"))
    probe("gridhide")
    for iid in (DISC_A, DISC_B):
        probe("gridshow %s smooth" % iid)
    wait(0.4)
    RESULTS["shot_v3_01c"] = shot("v3_01c_disc_flat_roundtrip_2x2", frames=8)
    probe("gridhide")

    # 清掉这两张测试盘（拿出背包后销毁，别让它们留在内存状态里）
    for iid in (DISC_A, DISC_B):
        try:
            it = probe("hasitem %s" % iid)
            RESULTS.setdefault("cleanup", {})[iid] = it.get("stillOwned")
        except Exception:
            pass
    print("    测试盘仍在背包里（回主菜单不存档即丢弃，不会污染 save_1）")


# ==================================================================== 阶段 3：银狼成交笑脸
def sw_arrive():
    probe("hold 1")
    clear_counter()
    r = probe("sw supply")
    if not r.get("ok"):
        sys.exit("银狼供货上门失败: " + json.dumps(r, ensure_ascii=False)[:300])
    wait(1.0)
    probe("flush")
    return r


def phase_sw():
    print("[3] 向银狼买一件货 -> sw_happy 自信浅笑")
    r = sw_arrive()
    print("    到场:", json.dumps({k: r.get(k) for k in ("current", "sprite", "dismissable")}, ensure_ascii=False))
    step("银狼到场时是 neutral 立绘 sw_portrait", r.get("sprite") == "sw_portrait", r.get("sprite"))
    RESULTS["sw_arrive"] = {k: r.get(k) for k in ("current", "sprite", "dismissable", "framing")}

    # 走完供货对话，让议价界面可用
    for _ in range(8):
        d = probe("dlg")
        if not d.get("active"):
            break
        if d.get("isChoice"):
            probe("pick 0")
            wait(0.3)
            continue
        probe("step 1")
        wait(0.35)
    probe("flush")
    wait(0.5)

    # 真买：挑台面上一件**便宜**的货（优先空白盘 12 信用点），
    # 走 PlayerStore.BuyItem（真扣钱、真进货），别把测试档现金打成负数。
    front = (probe("front") or {}).get("items") or []
    unowned_ids = [x.get("id") for x in front if not x.get("owned")]
    pick = None
    for preferred in ("gd_blank", "arc_chip_", "arc_disc_polish"):
        hit = next((i for i in unowned_ids if i and (i == preferred or i.startswith(preferred))), None)
        if hit:
            pick = hit
            break
    if pick is None:
        pick = unowned_ids[0] if unowned_ids else None
    print("    台面待买清单:", json.dumps(unowned_ids, ensure_ascii=False))
    step("台面上有可买的货", pick is not None, pick)

    bf = probe("buy %s" % pick) if pick else {"ok": False}
    print("    购买:", json.dumps({k: bf.get(k) for k in
                                    ("ok", "picked", "cost", "cashBefore", "cashAfter", "ownedNow",
                                     "spriteBefore", "spriteAfter", "dealt", "line", "started")},
                                   ensure_ascii=False)[:600])
    RESULTS["buy"] = {k: bf.get(k) for k in
                      ("ok", "picked", "cost", "cashBefore", "cashAfter", "ownedNow",
                       "spriteBefore", "spriteAfter", "dealt", "line", "started")}
    step("真的买下一件货（现金减少）", (bf.get("cashAfter") or 0) < (bf.get("cashBefore") or 0),
         {"before": bf.get("cashBefore"), "after": bf.get("cashAfter"), "cost": bf.get("cost")})
    step("货真的进了玩家名下（owned=true）", bf.get("ownedNow") is True, bf.get("ownedNow"))
    step("成交后立绘切到 sw_happy", bf.get("spriteAfter") == "sw_happy", bf.get("spriteAfter"))
    step("成交标记 dealt 成立", str(bf.get("dealt")).lower() == "true", bf.get("dealt"))
    step("银狼的成交台词已播出", bool(bf.get("line")), bf.get("line"))

    wait(0.8)
    es = probe("exprshot happy v3_02_sw_happy_in_character 3")
    rec = collect("v3_02_sw_happy_in_character")
    RESULTS["shot_v3_02"] = rec
    RESULTS["express_happy"] = es.get("express")
    step("v3_02 截图那一帧立绘就是 sw_happy", rec.get("sprite") == "sw_happy", rec.get("sprite"))

    si = probe("spriteinfo")
    RESULTS["spriteinfo"] = si
    print("    spriteinfo:", json.dumps(si, ensure_ascii=False)[:600])
    return rec


# ==================================================================== 阶段 4：四态立绘
def phase_states():
    print("[4] 银狼四态立绘真机实拍")

    # 关键：模组在「成交标记 dealt」成立期间会一直保持 sw_happy，
    # 所以在同一个已成交客户身上套 neutral / sad 都会被拉回笑脸。
    # 只能按原版真实玩家的走法，每种状态各用一位新客：
    #   ① 新客到场（未成交）        → neutral
    #   ② 拔枪瞄准（StoreUIManager.EnterShootingMode）→ afraid
    #   ③ 新客 + 成交               → happy
    #   ④ 新客 + 空手送客           → sad
    recs = {}

    # ---- ① neutral ----
    sw_arrive()
    wait(0.8)
    probe("flush")
    probe("exprshot neutral v3_03a_sw_neutral 3")
    rec = collect("v3_03a_sw_neutral")
    step("neutral 态 = sw_portrait", rec.get("sprite") == "sw_portrait", rec.get("sprite"))
    recs["neutral"] = rec
    RESULTS.setdefault("states", {})["neutral"] = rec
    wait(0.3)

    # ---- ② afraid（拔枪近景，镜头推近，立绘细节更清楚）----
    a = probe("aim")
    print("    aim ->", json.dumps({k: a.get(k) for k in ("ok", "shootingMode", "sprite")}, ensure_ascii=False))
    wait(0.6)
    rec = shot("v3_03d_sw_afraid", frames=12)
    step("afraid 态 = sw_afraid", rec.get("sprite") == "sw_afraid", rec.get("sprite"))
    recs["afraid"] = rec
    RESULTS.setdefault("states", {})["afraid"] = rec
    probe("holster")
    wait(0.3)

    # ---- ③ happy（新客 + 成交）----
    sw_arrive()
    wait(0.9)
    probe("deal")
    wait(0.3)
    probe("shownext")
    wait(1.0)
    probe("exprshot happy v3_03b_sw_happy 3")
    rec = collect("v3_03b_sw_happy")
    step("happy 态 = sw_happy", rec.get("sprite") == "sw_happy", rec.get("sprite"))
    recs["happy"] = rec
    RESULTS.setdefault("states", {})["happy"] = rec

    # ---- ④ sad（新客；台词先整句显示完再套表情，避免 dismissshot 那个
    #         "打字机 + 跳字同帧"导致的重影字）----
    sw_arrive()
    wait(0.9)
    probe("flush")
    wait(0.6)
    probe("exprshot sad v3_03c_sw_sad 3")
    rec = collect("v3_03c_sw_sad")
    step("sad 态 = sw_sad", rec.get("sprite") == "sw_sad", rec.get("sprite"))
    recs["sad"] = rec
    RESULTS.setdefault("states", {})["sad"] = rec

    si = probe("spriteinfo")
    RESULTS["spriteinfo_states"] = si
    print("    spriteinfo:", json.dumps(si, ensure_ascii=False)[:800])
    if isinstance(si, dict):
        step("立绘 FilterMode == Point", str(si.get("filterMode")).lower() == "point", si.get("filterMode"))
        step("立绘 mipmapCount == 1", si.get("mipmapCount") == 1, si.get("mipmapCount"))
        step("立绘 crisp == true", si.get("crisp") is True, si.get("crisp"))
    return recs


if __name__ == "__main__":
    what = sys.argv[1] if len(sys.argv) > 1 else "shapes"
    try:
        if what == "shapes":
            phase_shapes()
        elif what == "disc":
            phase_disc()
        elif what == "sw":
            phase_sw()
        elif what == "states":
            phase_states()
        else:
            sys.exit("unknown phase: " + what)
    finally:
        L.save("result_v3_%s.json" % what)
        probe("safe")
