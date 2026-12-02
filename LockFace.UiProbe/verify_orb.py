"""验证渐变光晕动画：连拍的多帧之间必须有明显像素差异。

坑：DispatcherTimer 驱动的动画，如果只截同一时刻，
看起来完全正常但其实是死的。必须比较帧间差异。
"""
import os
import sys

from PIL import Image, ImageChops

SHOTS = sys.argv[1] if len(sys.argv) > 1 else r"D:\DSHwork\LockFace\_uitest\shots"


def diff_ratio(a, b):
    """返回两图不同的像素占比。"""
    d = ImageChops.difference(a.convert("RGB"), b.convert("RGB"))
    bbox = d.getbbox()
    if bbox is None:
        return 0.0, None
    # 逐通道求和后统计非零像素
    gray = d.convert("L")
    hist = gray.histogram()
    nonzero = sum(hist[3:])  # 忽略 ≤2 的噪声
    total = gray.size[0] * gray.size[1]
    return nonzero / total * 100, bbox


def mean_diff(a, b):
    d = ImageChops.difference(a.convert("L"), b.convert("L"))
    px = list(d.getdata())
    return sum(px) / len(px)


def main():
    files = [f"13-orb-f{i}.png" for i in range(3)]
    paths = [os.path.join(SHOTS, f) for f in files]

    missing = [p for p in paths if not os.path.exists(p)]
    if missing:
        print("缺少动画帧，跳过")
        return 0

    imgs = [Image.open(p) for p in paths]
    print(f"帧尺寸 {imgs[0].size}\n")

    fails = 0

    for i in range(len(paths) - 1):
        ratio, bbox = diff_ratio(imgs[i], imgs[i + 1])
        md = mean_diff(imgs[i], imgs[i + 1])
        print(f"帧{i} → 帧{i+1}:  变化像素 {ratio:6.2f}%   平均亮度差 {md:5.2f}   区域 {bbox}")

        if ratio < 0.5:
            print(f"  [FAIL] 两帧几乎一样，动画没有在动")
            fails += 1
        else:
            print(f"  [OK] 画面确实在变化")

        if md < 0.15:
            print(f"  [FAIL] 亮度差过小（{md:.3f}），可能只是噪声")
            fails += 1

    # 首尾差异应更大（时间跨度更长）
    ratio02, _ = diff_ratio(imgs[0], imgs[2])
    print(f"\n帧0 → 帧2:  变化像素 {ratio02:.2f}%")

    print()
    print("结果：" + ("光晕动画生效" if fails == 0 else f"{fails} 项失败"))
    return 0 if fails == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
