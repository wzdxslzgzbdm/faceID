import cv2, time, sys, os
p = r"C:\Users\Administrator\Documents\deepseek-harness\default-workspace\lockface-poc\frames\sample_DSHOW.jpg"
img = cv2.imread(p)
print("image", img.shape)
cas = cv2.CascadeClassifier(cv2.data.haarcascades + "haarcascade_frontalface_default.xml")
empty = cas.empty()
print("cascade loaded:", not empty)
if not empty:
    g = cv2.cvtColor(img, cv2.COLOR_BGR2GRAY)
    # warm
    cas.detectMultiScale(g, 1.1, 5)
    t=time.perf_counter(); 
    for _ in range(20): faces = cas.detectMultiScale(g, 1.1, 5)
    print(f"haar detect (640x480, 20 iters): {(time.perf_counter()-t)/20*1000:.2f} ms/iter, faces={len(faces)}")
    print("face boxes:", [tuple(int(v) for v in f) for f in faces])
# downscale test
small = cv2.resize(img,(320,240))
g2 = cv2.cvtColor(small, cv2.COLOR_BGR2GRAY)
t=time.perf_counter()
for _ in range(20): f2 = cas.detectMultiScale(g2,1.1,5)
print(f"haar detect @320x240: {(time.perf_counter()-t)/20*1000:.2f} ms/iter faces={len(f2)}")
print("threads:", cv2.getNumThreads(), "cpus:", os.cpu_count())
