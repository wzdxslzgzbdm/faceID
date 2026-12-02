"""验证毛玻璃背景：用局部对比度判断细节是否真的被糊掉。

之前用「黑白像素占比」做判据是错的——暗化蒙层会把整体压暗，
导致像素大量落进"黑"区间，但这不代表细节还在。

正确判据是相邻像素的梯度：模糊会把锐利边缘摊平，梯度显著下降。
"""
import os
import sys

from PIL import Image

SHOTS = sys.argv[1] if len(sys.argv) > 1 else r"D:\DSHwork\LockFace\_uitest\shots"


def gradient_energy(path, box_ratio=0.05):
    """计算中间区域的横向梯度均值，用来衡量画面有多少锐利细节。"""
    im = Image.open(path).convert("L")
    w, h = im.size
    box = (int(w * box_ratio), int(h * box_ratio),
           int(w * (1 - box_ratio)), int(h * (1 - box_ratio)))
    crop = im.crop(box).resize((400, 300))
    px = crop.load()
    cw, ch = crop.size

    total = 0
    count = 0
    for y in range(ch):
        for x in range(cw - 1):
            total += abs(px[x, y] - px[x + 1, y])
            count += 1
    return total / count if count else 0


def overall(im_path):
    im = Image.open(im_path).convert("L")
    px = list(im.getdata())
    mean = sum(px) / len(px)
    std = (sum((v - mean) ** 2 for v in px) / len(px)) ** 0.5
    return mean, std


def main():
    pattern = os.path.join(SHOTS, "00-screen-pattern.png")
    frosted = os.path.join(SHOTS, "12-overlay-frosted.png")
    plain = os.path.join(SHOTS, "10-overlay-solid.png")

    if not os.path.exists(pattern) or not os.path.exists(frosted):
        print("缺少测试图，跳过")
        return 0

    g_pat = gradient_energy(pattern)
    g_frost = gradient_energy(frosted)
    g_plain = gradient_energy(plain) if os.path.exists(plain) else 0

    print(f"原图棋盘格      横向梯度均值 = {g_pat:7.2f}")
    print(f"毛玻璃遮罩      横向梯度均值 = {g_frost:7.2f}")
    print(f"纯色遮罩(对照)  横向梯度均值 = {g_plain:7.2f}")

    fails = 0

    if g_pat < 20:
        print("  [WARN] 原图梯度偏低，截图可能没抓到棋盘格")
    else:
        print(f"  [OK] 原图确实有大量锐利细节（梯度 {g_pat:.1f}）")

    # 核心判据：模糊后梯度必须大幅下降
    ratio = g_frost / g_pat if g_pat else 0
    if ratio > 0.35:
        print(f"  [FAIL] 模糊不足：梯度只降到原来的 {ratio*100:.0f}%")
        fails += 1
    else:
        print(f"  [OK] 锐利细节被抹平：梯度降到原来的 {ratio*100:.0f}%")

    # 同时不该变成完全均匀（要能透出轮廓）
    if g_frost < 0.05:
        print("  [FAIL] 结果过于均匀，说明截图没抓到内容")
        fails += 1
    else:
        print(f"  [OK] 仍保留柔和轮廓（梯度 {g_frost:.2f} > 0）")

    # 毛玻璃应该比纯色背景更有层次
    if g_plain and g_frost <= g_plain * 1.2:
        print("  [WARN] 毛玻璃与纯色背景层次接近，可能没透出桌面")
    elif g_plain:
        print(f"  [OK] 比纯色背景更有层次（{g_frost:.2f} vs {g_plain:.2f}）")

    print()
    print("结果：" + ("毛玻璃生效" if fails == 0 else f"{fails} 项失败"))
    return 0 if fails == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
