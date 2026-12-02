"""Minimal webcam probe: open latency, warm-up dark frames, frame rate, sample grab."""
import sys, time, os
import cv2
import numpy as np

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "frames")
os.makedirs(OUT, exist_ok=True)


def probe(backend_name, backend):
    t0 = time.perf_counter()
    cap = cv2.VideoCapture(0, backend)
    open_ms = (time.perf_counter() - t0) * 1000
    if not cap.isOpened():
        print(f"[{backend_name}] FAILED to open (open took {open_ms:.0f} ms)")
        return None
    w = int(cap.get(cv2.CAP_PROP_FRAME_WIDTH))
    h = int(cap.get(cv2.CAP_PROP_FRAME_HEIGHT))
    fps = cap.get(cv2.CAP_PROP_FPS)
    print(f"[{backend_name}] opened in {open_ms:.0f} ms, reported {w}x{h} @ {fps:.0f} fps")

    means, first_ok = [], None
    t_first = None
    for i in range(20):
        ok, frame = cap.read()
        ts = (time.perf_counter() - t0) * 1000
        if ok and frame is not None:
            m = float(np.mean(cv2.cvtColor(frame, cv2.COLOR_BGR2GRAY)))
            means.append((i, round(m, 1), round(ts)))
            if m > 20 and first_ok is None:
                first_ok, t_first = i, ts
    print(f"[{backend_name}] per-frame mean-brightness (idx, mean, ms): {means}")
    print(f"[{backend_name}] first usable (mean>20) at frame {first_ok} (~{t_first:.0f} ms after open)")

    # frame-rate sample over 30 reads
    t1 = time.perf_counter()
    n = 0
    while time.perf_counter() - t1 < 2.0:
        ok, frame = cap.read()
        if ok:
            n += 1
    el = time.perf_counter() - t1
    print(f"[{backend_name}] sustained read rate: {n / el:.1f} fps")

    if ok and frame is not None:
        path = os.path.join(OUT, f"sample_{backend_name}.jpg")
        cv2.imwrite(path, frame)
        print(f"[{backend_name}] saved {path} shape={frame.shape}")

    cap.release()
    time.sleep(0.3)
    return first_ok, t_first


for name, backend in (("DSHOW", cv2.CAP_DSHOW), ("MSMF", cv2.CAP_MSMF)):
    try:
        probe(name, backend)
    except Exception as e:  # noqa: BLE001
        print(f"[{name}] exception: {e!r}")
    print("-" * 60)
