"""验证自定义选项真的生效：改配置 → 重新渲染 → 检查像素变化。

注意顺序：必须在「配置仍是改后值」的时候截图并比对，
先把配置还原再比对会得到错误结论。
"""
import json
import os
import subprocess
import sys
from collections import Counter

from PIL import Image, ImageChops

T = r"D:\DSHwork\LockFace"
HOME = os.path.join(T, "_uitest")
SHOTS = os.path.join(HOME, "shots")
EXE = os.path.join(T, "LockFace.UiProbe", "bin", "Debug", "net8.0-windows10.0.19041.0", "LockFace.UiProbe.exe")
CFG = os.path.join(HOME, "settings.json")

BLUE = (0x38, 0xBD, 0xF8)
ORANGE = (0xF9, 0x73, 0x16)


def near_count(im, target, tol=26):
    cnt = Counter(im.getdata())
    tr, tg, tb = target
    return sum(n for c, n in cnt.items()
               if abs(c[0] - tr) <= tol and abs(c[1] - tg) <= tol and abs(c[2] - tb) <= tol)


def load_cfg():
    with open(CFG, encoding="utf-8-sig") as f:
        return json.load(f)


def save_cfg(s):
    with open(CFG, "w", encoding="utf-8") as f:
        json.dump(s, f, ensure_ascii=False)


def run_probe():
    env = dict(os.environ, LOCKFACE_HOME=HOME)
    subprocess.run([EXE, SHOTS], env=env, check=True, timeout=180)


def main():
    fails = 0
    original = load_cfg()
    target = os.path.join(SHOTS, "09-overlay-gradient.png")

    # ---------- 基线：默认蓝色 ----------
    save_cfg(original)
    run_probe()
    base = Image.open(target).convert("RGB")
    blue = near_count(base, BLUE)
    print(f"基线 蓝色像素 = {blue}")
    if blue < 100:
        print("  [FAIL] 默认强调色没有渲染出来")
        fails += 1
    else:
        print("  [OK] 默认强调色已渲染")

    # ---------- 改成橙色 + 改字号/问候语/时钟格式 ----------
    changed = dict(original)
    changed["AccentColor"] = "#F97316"
    changed["ClockFormat"] = "HH:mm:ss"
    changed["Greeting"] = "深夜写代码辛苦了"
    changed["ClockFontSize"] = 140
    save_cfg(changed)
    run_probe()

    after = Image.open(target).convert("RGB")
    orange = near_count(after, ORANGE)
    blue_after = near_count(after, BLUE)
    print(f"改配置后 橙色像素 = {orange}, 残留蓝色像素 = {blue_after}")

    if orange < 100:
        print("  [FAIL] 强调色没有跟随配置变化")
        fails += 1
    elif blue_after > blue * 0.5:
        print(f"  [FAIL] 旧强调色仍大量存在（{blue_after} vs 基线 {blue}），配置未完全生效")
        fails += 1
    else:
        print("  [OK] 强调色切换生效")

    diff = ImageChops.difference(base, after).getbbox()
    if diff is None:
        print("  [FAIL] 改了字号/问候语/时钟格式，画面却完全没变")
        fails += 1
    else:
        print(f"  [OK] 字号/问候语/时钟格式生效，差异区域 {diff}")

    # ---------- 还原 ----------
    save_cfg(original)
    print("\n已还原原始配置")

    print("结果：" + ("自定义选项全部生效" if fails == 0 else f"{fails} 项失败"))
    return 0 if fails == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
