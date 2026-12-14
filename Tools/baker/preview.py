"""Önizleme: raster.c ile ağları (ve doku atlasını) çizip PNG yazar. Unity olmadan görsel kontrol için."""
import ctypes
import math
import os
import subprocess

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
_SO = os.path.join(HERE, 'out', 'raster.so')
_lib = None


def lib():
    global _lib
    if _lib is None:
        os.makedirs(os.path.dirname(_SO), exist_ok=True)
        src = os.path.join(HERE, 'raster.c')
        if not os.path.exists(_SO) or os.path.getmtime(_SO) < os.path.getmtime(src):
            subprocess.check_call(['gcc', '-O3', '-march=native', '-ffast-math', '-shared', '-fPIC', src, '-o', _SO])
        _lib = ctypes.CDLL(_SO)
        f = ctypes.POINTER(ctypes.c_float)
        _lib.render.argtypes = [ctypes.c_int, ctypes.c_int, f, f, ctypes.c_int, f, f, f, f, f, ctypes.c_int,
                                ctypes.POINTER(ctypes.c_int), ctypes.POINTER(ctypes.c_ubyte), ctypes.c_int, ctypes.c_int, ctypes.c_int,
                                f, f, f, f, ctypes.c_float, f, f]
    return _lib


def look_at_proj(eye, target, fov_deg, aspect, near=0.3, far=4000.0):
    eye = np.asarray(eye, float); target = np.asarray(target, float)
    fwd = target - eye; fwd /= np.linalg.norm(fwd)
    up = np.array([0, 1, 0.0])
    right = np.cross(up, fwd); right /= np.linalg.norm(right)
    up2 = np.cross(fwd, right)
    V = np.eye(4)
    V[0, :3] = right; V[1, :3] = up2; V[2, :3] = fwd
    V[:3, 3] = -V[:3, :3] @ eye
    f = 1.0 / math.tan(math.radians(fov_deg) / 2)
    P = np.zeros((4, 4))
    P[0, 0] = f / aspect; P[1, 1] = f
    P[2, 2] = (far + near) / (far - near); P[2, 3] = -2 * far * near / (far - near)
    P[3, 2] = 1.0
    return (P @ V).astype(np.float32)


def fp(a):
    return a.ctypes.data_as(ctypes.POINTER(ctypes.c_float))


def render(parts, eye, target, out_png, W=1280, H=720, fov=30.0, atlas=None, cells=8, light=(0.45, 0.75, -0.35),
           sun=(1.25, 1.18, 1.05), sky=(0.42, 0.52, 0.66), ground=(0.24, 0.21, 0.19), night=0.0, bg=(0.62, 0.74, 0.86), ss=2):
    """parts: [(P, N, C, U0, U1, I), ...] numpy dizileri. Çıktı sRGB PNG (ss kat süper örnekleme)."""
    L = lib()
    w, h = W * ss, H * ss
    mvp = np.ascontiguousarray(look_at_proj(eye, target, fov, w / h))
    out = np.zeros((h, w, 3), np.float32)
    out[:] = np.array(bg, np.float32) ** 2.2
    z = np.full((h, w), 1e9, np.float32)
    li = np.array(light, np.float32); li /= np.linalg.norm(li)
    if atlas is not None:
        at = np.ascontiguousarray(atlas.astype(np.uint8))
        ap = at.ctypes.data_as(ctypes.POINTER(ctypes.c_ubyte))
        ah, aw = at.shape[:2]
    else:
        ap, aw, ah = None, 0, 0
    cam = np.array(eye, np.float32)
    s3 = lambda v: np.array(v, np.float32)
    for (P, N, C, U0, U1, I) in parts:
        P = np.ascontiguousarray(P, np.float32); N = np.ascontiguousarray(N, np.float32)
        C = np.ascontiguousarray(C, np.float32)
        U0 = np.ascontiguousarray(U0 if U0 is not None else np.zeros((len(P), 2)), np.float32)
        U1 = np.ascontiguousarray(U1 if U1 is not None else np.full((len(P), 4), -1), np.float32)
        I = np.ascontiguousarray(I, np.int32)
        L.render(w, h, fp(mvp.reshape(-1)), fp(cam), len(P), fp(P), fp(N), fp(C), fp(U0), fp(U1), len(I),
                 I.ctypes.data_as(ctypes.POINTER(ctypes.c_int)), ap, aw, ah, cells,
                 fp(li), fp(s3(sun)), fp(s3(sky)), fp(s3(ground)), ctypes.c_float(night), fp(out), fp(z))
    # ton eşleme + sRGB
    img = out / (1.0 + out * 0.12)
    img = np.clip(img, 0, 1) ** (1 / 2.2)
    img = (img * 255 + 0.5).astype(np.uint8)
    im = Image.fromarray(img).resize((W, H), Image.LANCZOS)
    os.makedirs(os.path.dirname(os.path.abspath(out_png)), exist_ok=True)
    im.save(out_png)
    return out_png
