"""用像素统计验证渲染结果，替代人工看图。

检查点：
  1. 图片不是纯色/空白（确实渲染出了内容）
  2. 强调色 #38BDF8 在遮罩图里出现（配置生效）
  3. 浅色背景遮罩里出现深色文字（自动反色生效）
  4. 每张图的颜色种类足够多（说明有渐变、文字、控件）
"""
import os
import sys
from collections import Counter

from PIL import Image

SHOTS = sys.argv[1] if len(sys.argv) > 1 else r"D:\DSHwork\LockFace\_uitest\shots"
ACCENT = (0x38, 0xBD, 0xF8)


def analyze(path):
    im = Image.open(path).convert("RGB")
    w, h = im.size
    small = im.resize((w // 4 or 1, h // 4 or 1))
    px = list(small.getdata())
    counter = Counter(px)
    total = len(px)
    unique = len(counter)
    dominant, dom_count = counter.most_common(1)[0]
    return {
        "size": (w, h),
        "unique": unique,
        "dominant": dominant,
        "dominant_pct": dom_count / total * 100,
        "px": px,
    }


def has_color_near(px, target, tol=26):
    tr, tg, tb = target
    for r, g, b in px:
        if abs(r - tr) <= tol and abs(g - tg) <= tol and abs(b - tb) <= tol:
            return True
    return False


def main():
    files = sorted(f for f in os.listdir(SHOTS) if f.endswith(".png"))
    if not files:
        print("没有找到 PNG")
        return 1

    fails = 0
    print(f"检查 {len(files)} 张渲染结果\n")

    for name in files:
        info = analyze(os.path.join(SHOTS, name))
        px = info["px"]
        notes = []

        # 00-screen-pattern 是我们自己摆的纯黑白棋盘格，
        # 本来就该只有极少的颜色，跳过通用判据。
        if name.startswith("00-"):
            print(f"  [SKIP] {name:34s} {info['size'][0]}x{info['size'][1]} "
                  f"（测试图案，不适用通用判据）")
            continue

        # 1. 不能是纯色
        ok_content = info["unique"] > 20 and info["dominant_pct"] < 97
        if not ok_content:
            notes.append(f"颜色种类过少({info['unique']}) 或主色占比过高({info['dominant_pct']:.0f}%)")

        # 2. 遮罩图应出现强调色
        if name.startswith("09-overlay"):
            if has_color_near(px, ACCENT):
                notes.append("强调色已生效")
            else:
                notes.append("未检测到强调色")
                fails += 1

        # 3. 浅色背景遮罩：应该出现深色文字像素
        if name == "11-overlay-solid-light.png":
            dark = sum(1 for r, g, b in px if r < 80 and g < 80 and b < 80)
            ratio = dark / len(px) * 100
            if ratio > 0.01:
                notes.append(f"深色文字已出现({ratio:.2f}%)")
            else:
                notes.append("浅色底上没找到深色文字")
                fails += 1

        # 4. 深色遮罩主色应偏暗
        if name in ("09-overlay-gradient.png", "10-overlay-solid.png"):
            r, g, b = info["dominant"]
            if (r + g + b) / 3 > 120:
                notes.append(f"深色背景偏亮({info['dominant']})")
                fails += 1

        status = "OK  " if ok_content else "FAIL"
        if not ok_content:
            fails += 1
        print(f"  [{status}] {name:34s} {info['size'][0]}x{info['size'][1]} "
              f"色数={info['unique']:4d} 主色={info['dominant']} {info['dominant_pct']:.0f}%  "
              f"{' | '.join(notes)}")

    print()
    print("结果：" + ("全部通过" if fails == 0 else f"{fails} 项失败"))
    return 0 if fails == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
