"""Measure the real cold-start unlock budget and the camera's usable resolutions.

Flow simulated: user presses a key on the lock overlay -> open camera -> grab N frames
-> detect -> embed -> cosine vs stored template -> decision.
"""
import os, time
import cv2
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
YUNET = os.path.join(HERE, "models", "yunet.onnx")
SFACE = os.path.join(HERE, "models", "sface.onnx")

detector = cv2.FaceDetectorYN_create(YUNET, "", (640, 480), 0.7, 0.3, 5000)
recognizer = cv2.FaceRecognizerSF_create(SFACE, "")

WARMUP = 5       # frames to discard (auto-exposure)
SAMPLE = 5       # frames actually used for the decision


def one_unlock_cycle(tag):
    t0 = time.perf_counter()
    cap = cv2.VideoCapture(0, cv2.CAP_DSHOW)
    t_open = time.perf_counter()
    if not cap.isOpened():
        print(f"[{tag}] camera open FAILED after {(t_open-t0)*1000:.0f} ms")
        return
    w = int(cap.get(cv2.CAP_PROP_FRAME_WIDTH)); h = int(cap.get(cv2.CAP_PROP_FRAME_HEIGHT))
    feats, boxes = [], 0
    for i in range(WARMUP + SAMPLE):
        ok, frame = cap.read()
        if not ok:
            continue
        if i < WARMUP:
            continue
        gh, gw = frame.shape[:2]
        detector.setInputSize((gw, gh))
        n, b = detector.detect(frame)
        if b is not None and len(b):
            boxes += 1
            feats.append(recognizer.feature(recognizer.alignCrop(frame, b[0])))
    t_done = time.perf_counter()
    cap.release()
    score = "n/a"
    if len(feats) >= 2:
        sims = [float(recognizer.match(feats[i], feats[j], cv2.FaceRecognizerSF_FR_COSINE))
                for i in range(len(feats)) for j in range(i + 1, len(feats))]
        score = f"mean intra-frame sim {np.mean(sims):.3f} (min {min(sims):.3f})"
    print(f"[{tag}] {w}x{h} | open {(t_open-t0)*1000:.0f} ms | "
          f"trigger->decision {(t_done-t0)*1000:.0f} ms | frames with face {boxes}/{SAMPLE} | {score}")


def try_resolution(w, h):
    cap = cv2.VideoCapture(0, cv2.CAP_DSHOW)
    cap.set(cv2.CAP_PROP_FRAME_WIDTH, w)
    cap.set(cv2.CAP_PROP_FRAME_HEIGHT, h)
    ok, f = cap.read()
    got = f.shape[:2] if ok and f is not None else None
    cap.release()
    print(f"  requested {w}x{h} -> got {got}")


print("-- supported resolution probe --")
for w, h in ((640, 480), (1280, 720), (1920, 1080)):
    try:
        try_resolution(w, h)
    except Exception as e:  # noqa: BLE001
        print(f"  {w}x{h} -> error {e!r}")

print("\n-- cold-start unlock budget (2 runs) --")
for i in range(2):
    one_unlock_cycle(f"run{i+1}")
    time.sleep(0.5)
