"""Find the preprocessing that makes manual cv2.dnn match OpenCV's FaceRecognizerSF.feature()."""
import cv2, numpy as np, os, itertools

HERE = os.path.dirname(os.path.abspath(__file__))
YUNET = os.path.join(HERE, "models", "yunet.onnx")
SFACE = os.path.join(HERE, "models", "sface.onnx")

REF = np.array([
    [38.2946, 51.6963], [73.5318, 51.5014], [56.0252, 71.7366],
    [41.5493, 92.3655], [70.7299, 92.2041]], dtype=np.float32)

det = cv2.FaceDetectorYN_create(YUNET, "", (640, 480), 0.6, 0.3, 5000)
rec = cv2.FaceRecognizerSF_create(SFACE, "")
net = cv2.dnn.readNetFromONNX(SFACE)

cap = cv2.VideoCapture(0, cv2.CAP_DSHOW)
ok, img = cap.read()
cap.release()
assert ok

h, w = img.shape[:2]
small = cv2.resize(img, (640, 480))
_, faces = det.detect(small)
assert faces is not None and len(faces)
f = max(faces, key=lambda r: r[2] * r[3]).copy()
sx, sy = w / 640.0, h / 480.0
f[0:4:2] *= sx
f[1:4:2] *= sy
f[4:14:2] *= sx
f[5:14:2] *= sy

aligned = rec.alignCrop(img, f)
official = rec.feature(aligned).flatten()
official_n = official / (np.linalg.norm(official) + 1e-9)
print(f"aligned {aligned.shape} {aligned.dtype}; official feature norm={np.linalg.norm(official):.4f} dim={official.shape}")


def cos(a, b):
    a = a / (np.linalg.norm(a) + 1e-9)
    b = b / (np.linalg.norm(b) + 1e-9)
    return float(np.dot(a, b))


def manual(img_in, scale, swaprb, mean, size=(112, 112)):
    blob = cv2.dnn.blobFromImage(img_in, scale, size, mean, swapRB=swaprb, crop=False)
    net.setInput(blob)
    return net.forward().flatten()


print("\n-- variants vs official --")
results = []
for scale in (1.0 / 255, 1.0 / 127.5, 1.0):
    for swaprb in (True, False):
        for mean in ((0, 0, 0), (127.5, 127.5, 127.5)):
            try:
                feat = manual(aligned, scale, swaprb, mean)
                c = cos(official_n, feat)
                results.append((abs(c), c, scale, swaprb, mean, np.linalg.norm(feat)))
                print(f"  scale={scale:<8.5f} swapRB={str(swaprb):<5} mean={mean} -> cos={c:+.4f} norm={np.linalg.norm(feat):.4f}")
            except Exception as e:
                print(f"  scale={scale} swapRB={swaprb} mean={mean} -> ERR {e}")

results.sort(reverse=True)
print(f"\nbest: cos={results[0][1]:+.4f} (scale={results[0][2]}, swapRB={results[0][3]}, mean={results[0][4]})")

# Also check: does official output need normalization? compare raw dot products
best = results[0]
print(f"\nofficial raw dot with best manual = {float(np.dot(official_n, manual(aligned, best[2], best[3], best[4]) / np.linalg.norm(manual(aligned, best[2], best[3], best[4])))):.4f}")

# does the official output already L2-normalized?
print(f"official L2 norm = {np.linalg.norm(official):.4f}")
