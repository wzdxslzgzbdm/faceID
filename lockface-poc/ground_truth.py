"""Ground truth: compare OpenCV's official FaceRecognizerSF with the C# manual Dnn path.

If the official implementation also gives ~0.99 for a heavily blurred face, the
0.998 in the self-test is a property of SFace, not a bug in the C# port.
"""
import cv2, numpy as np, os, glob, sys

HERE = os.path.dirname(os.path.abspath(__file__))
YUNET = os.path.join(HERE, "models", "yunet.onnx")
SFACE = os.path.join(HERE, "models", "sface.onnx")
FRAMES = os.path.join(HERE, "frames")

REF = np.array([
    [38.2946, 51.6963], [73.5318, 51.5014], [56.0252, 71.7366],
    [41.5493, 92.3655], [70.7299, 92.2041]], dtype=np.float32)

det = cv2.FaceDetectorYN_create(YUNET, "", (640, 480), 0.6, 0.3, 5000)
rec = cv2.FaceRecognizerSF_create(SFACE, "")


def detect(img):
    h, w = img.shape[:2]
    small = cv2.resize(img, (640, 480), interpolation=cv2.INTER_LINEAR) if (w, h) != (640, 480) else img
    _, faces = det.detect(small)
    if faces is None or len(faces) == 0:
        return None
    f = max(faces, key=lambda r: r[2] * r[3])
    sx, sy = w / 640.0, h / 480.0
    out = f.copy()
    out[0:4:2] *= sx   # x, w
    out[1:4:2] *= sy   # y, h
    out[4:14:2] *= sx  # landmark x
    out[5:14:2] *= sy  # landmark y
    return out


def align_official(img, face_row):
    return rec.alignCrop(img, face_row)


def align_manual(img, face_row):
    """Mirror of the C# AlignCrop: EstimateAffinePartial2D(LMEDS) + WarpAffine."""
    src = np.array([[face_row[4 + 2 * i], face_row[5 + 2 * i]] for i in range(5)], dtype=np.float32)
    m, _ = cv2.estimateAffinePartial2D(src, REF, method=cv2.LMEDS)
    if m is None:
        return None
    return cv2.warpAffine(img, m, (112, 112), flags=cv2.INTER_LINEAR, borderValue=(0, 0, 0))


def feat_official(aligned):
    return rec.feature(aligned).flatten()


def feat_manual(aligned):
    blob = cv2.dnn.blobFromImage(aligned, 1.0 / 255, (112, 112), (0, 0, 0), swapRB=True, crop=False)
    net = cv2.dnn.readNetFromONNX(SFACE)
    net.setInput(blob)
    out = net.forward().flatten()
    return out / (np.linalg.norm(out) + 1e-9)


def cos(a, b):
    return float(np.dot(a, b) / (np.linalg.norm(a) * np.linalg.norm(b) + 1e-9))


cap = cv2.VideoCapture(0, cv2.CAP_DSHOW)
frames = []
for _ in range(8):
    ok, fr = cap.read()
    if ok:
        frames.append(fr)
cap.release()
print(f"captured {len(frames)} frames")

if not frames:
    sys.exit("no frames")

img = frames[0]
row = detect(img)
if row is None:
    sys.exit("no face detected")

ao = align_official(img, row)
am = align_manual(img, row)

# how different are the two alignment outputs?
print(f"official vs manual aligned: mean abs diff = {np.mean(np.abs(ao.astype(np.int16) - am.astype(np.int16))):.2f}")

fo = feat_official(ao)
fm = feat_manual(am)
print(f"official vs manual feature cosine = {cos(fo, fm):.4f}   (dim {fo.shape} / {fm.shape})")

print("\n-- official recognizer, degradations of the aligned face --")
variants = {
    "identity": ao,
    "mirror": cv2.flip(ao, 1),
    "gauss blur sigma8 k21": cv2.GaussianBlur(ao, (21, 21), 8),
    "gauss blur sigma3 k9": cv2.GaussianBlur(ao, (9, 9), 3),
    "solid gray": np.full_like(ao, 128),
    "random noise": np.random.randint(0, 256, ao.shape, dtype=np.uint8),
}
for name, v in variants.items():
    fv = feat_official(v)
    print(f"  {name:24s}: cos={cos(fo, fv):.4f}")

print("\n-- official recognizer, different frames of the same person --")
if len(frames) >= 3:
    base = None
    sims = []
    for fr in frames[:5]:
        r = detect(fr)
        if r is None:
            continue
        a = align_official(fr, r)
        x = feat_official(a)
        if base is None:
            base = x
        else:
            sims.append(cos(base, x))
    if sims:
        print(f"  frame-to-frame: mean={np.mean(sims):.4f} min={np.min(sims):.4f} max={np.max(sims):.4f}")
