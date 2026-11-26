using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DeepSpaceArcade
{
    /// <summary>
    /// 放大镜跟随器 —— 照着 Appraiser+ 的 LensFollow 写的。
    ///
    /// 原版检视界面其实是两层：
    ///   · 小图（桌上的物品本体，例如 ribwichUISmall）—— 正常大小，摆着；
    ///   · 大图（ribwichUILarge）—— 同一件物品，靠 LensFollow 定位到
    ///     「从镜片位置朝小图方向延伸 zoom 倍」的地方，并按 zoom 放大。
    /// 放大镜（magnifyingGlass）盖在大图上面，所以镜片里看到的正是小图的放大特写。
    ///
    /// 这就是为什么"把整张盘塞进镜片"是错的：镜片里该出现的是放大的局部，
    /// 而整张盘要正常摆在面板上。
    /// </summary>
    internal sealed class ArcLensFollow : MonoBehaviour
    {
        internal RectTransform target;   // 小图
        internal Transform lens;         // 镜片（放大镜所在的父节点）
        internal float zoom = 2f;

        private void LateUpdate()
        {
            try
            {
                if (target == null || lens == null) return;
                Vector3 lensPos = lens.position;
                Vector3 want = lensPos + zoom * (target.position - lensPos);
                want.z = target.position.z;
                transform.position = want;

                float parentScale = transform.parent == null ? 1f : transform.parent.lossyScale.x;
                float k = parentScale == 0f ? zoom : zoom * target.lossyScale.x / parentScale;
                transform.localScale = new Vector3(k, k, 1f);
            }
            catch { }
        }
    }
}
