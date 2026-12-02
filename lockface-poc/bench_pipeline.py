"""Benchmark: YuNet detection + SFace embedding on this machine's CPU.

This is the two-model local pipeline that a real product would use
(detect -> align -> 128-d embedding -> cosine similarity vs enrolled template).
"""
import os, time, glob
import cv2
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
YUNET = os.path.join(HERE, "models", "yunet.onnx")
SFACE = os.path.join(HERE, "models", "sface.onnx")
IMG = os.path.join(HERE, "frames", "sample_DSHOW.jpg")

print("cv2:", cv2.__version__, "| threads:", cv2.getNumThreads(), "| cpus:", os.cpu_count())

detector = cv2.FaceDetectorYN_create(YUNET, "", (320, 320), 0.7, 0.3, 5000)
recognizer = cv2.FaceRecognizerSF_create(SFACE, "")

img = cv2.imread(IMG)
if img is None:
    raise SystemExit("no sample frame")
h, w = img.shape[:2]
detector.setInputSize((w, h))

# --- detection latency, 30 iterations ---
boxes = None
for _ in range(3):
    _, boxes = detector.detect(img)
times = []
for _ in range(30):
    t = time.perf_counter()
    n, boxes = detector.detect(img)
    times.append((time.perf_counter() - t) * 1000)
t = np.array(times)
print(f"YuNet detect  {w}x{h}: mean {t.mean():.2f} ms  p50 {np.percentile(t,50):.2f}  p95 {np.percentile(t,95):.2f}  faces={0 if boxes is None else len(boxes)}")

# --- same at a 320x240 downscale (typical always-on detector input) ---
small = cv2.resize(img, (320, 240))
detector.setInputSize((320, 240))
for _ in range(3):
    detector.detect(small)
times = []
for _ in range(30):
    t = time.perf_counter()
    n, _ = detector.detect(small)
    times.append((time.perf_counter() - t) * 1000)
t = np.array(times)
print(f"YuNet detect  320x240 : mean {t.mean():.2f} ms  p95 {np.percentile(t,95):.2f}")
detector.setInputSize((w, h))
_, boxes = detector.detect(img)

# --- embedding latency ---
if boxes is not None and len(boxes) > 0:
    face = boxes[0]
    aligned = recognizer.alignCrop(img, face)
    t = time.perf_counter()
    for _ in range(30):
        feat = recognizer.feature(aligned)
    ms = (time.perf_counter() - t) / 30 * 1000
    print(f"SFace embed           : {ms:.2f} ms/face  feature shape={feat.shape}")
    # self-similarity sanity for the threshold discussion
    f = feat.copy()
    print(f"cosine(me, me)        : {recognizer.match(f, feat, cv2.FaceRecognizerSF_FR_COSINE):.4f}")
    print(f"L2norm of feature     : {np.linalg.norm(feat):.3f}")

    # end-to-end cold path: decode a JPEG frame + detect + embed
    jpg = cv2.imencode(".jpg", img)[1]
    t = time.perf_counter()
    for _ in range(10):
        frame = cv2.imdecode(jpg, cv2.IMREAD_COLOR)
        _, bb = detector.detect(frame)
        if bb is not None and len(bb):
            recognizer.feature(recognizer.alignCrop(frame, bb[0]))
    print(f"decode+detect+embed   : {(time.perf_counter()-t)/10*1000:.1f} ms/frame (1 face)")

    # --- anti-spoof motivation probe: blur / screen-photo robustness ---
    print("\n-- similarity under degradation (1.0 = identical) --")
    base = recognizer.feature(aligned)
    variants = {
        "jpeg q60": None, "gauss blur": cv2.GaussianBlur(aligned, (9, 9), 3),
        "downscale 1/4": cv2.resize(cv2.resize(aligned, None, fx=.25, fy=.25, interpolation=cv2.INTER_AREA), (aligned.shape[1], aligned.shape[0])),
        "brightness x0.5": np.clip(aligned * 0.5, 0, 255).astype(np.uint8),
    }
    buf = cv2.imencode(".jpg", aligned, [cv2.IMWRITE_JPEG_QUALITY, 60])[1]
    variants["jpeg q60"] = cv2.imdecode(buf, cv2.IMREAD_COLOR)
    for name, v in variants.items():
        s = recognizer.match(recognizer.feature(v), base, cv2.FaceRecognizerSF_FR_COSINE)
        print(f"  {name:16s}: {s:.4f}")
else:
    print("no face in sample frame -> cannot benchmark recognition (pose/lighting)")
