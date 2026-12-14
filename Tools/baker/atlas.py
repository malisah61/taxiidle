"""Şehir doku atlası (1024x1024, 8x8 hücre, hücre 128 px, her hücre kendi içinde tekrar eder).

Alfa kanalı: 1 = normal yüzey, 0 = pencere camı (gece yanar, gündüz parlar). Renkler büyük ölçüde açık tonda tutulur;
asıl renk köşe rengiyle (tint) verilir. Hücre koordinatı (cx, cy): UV'de cy alttan sayılır.
"""
import math
import numpy as np
from PIL import Image

N = 8
CS = 128
SIZE = N * CS

CELLS = {
    'white': (0, 0), 'asphalt': (1, 0), 'pavers': (2, 0), 'cobble': (3, 0), 'grass': (4, 0), 'roof_tile': (5, 0), 'roof_flat': (6, 0), 'quay': (7, 0),
    'apt_a': (0, 1), 'apt_b': (1, 1), 'apt_balcony': (2, 1), 'wood': (3, 1), 'glass': (4, 1), 'office': (5, 1), 'shop': (6, 1), 'stone': (7, 1),
    'stone_arch': (0, 2), 'brick': (1, 2), 'garage_door': (2, 2), 'sand': (3, 2), 'leaves': (4, 2), 'roof_lead': (5, 2), 'shop_b': (6, 2), 'tower_glass': (7, 2),
}

_rng = np.random.default_rng(1234)


def noise(h, w, scale, octaves=3, seed=0):
    """Tekrar eden (döşenebilir) değer gürültüsü."""
    r = np.random.default_rng(seed)
    out = np.zeros((h, w))
    amp, tot = 1.0, 0.0
    for o in range(octaves):
        n = max(2, int(scale * (2 ** o)))
        g = r.random((n, n))
        ys = np.arange(h) * n / h
        xs = np.arange(w) * n / w
        y0 = np.floor(ys).astype(int); x0 = np.floor(xs).astype(int)
        ty = (ys - y0)[:, None]; tx = (xs - x0)[None, :]
        ty = ty * ty * (3 - 2 * ty); tx = tx * tx * (3 - 2 * tx)
        y1 = (y0 + 1) % n; x1 = (x0 + 1) % n
        a = g[y0][:, x0]; b = g[y0][:, x1]; c = g[y1][:, x0]; d = g[y1][:, x1]
        out += amp * (a * (1 - tx) * (1 - ty) + b * tx * (1 - ty) + c * (1 - tx) * ty + d * tx * ty)
        tot += amp
        amp *= 0.5
    return out / tot


def cell_img(rgb, a=1.0):
    img = np.zeros((CS, CS, 4))
    img[..., :3] = rgb
    img[..., 3] = a
    return img


def rect(img, x0, y0, x1, y1, rgb=None, a=None):
    """y yukarıdan aşağı (görüntü koordinatı); kesirli değerler hücre oranı (0..1)."""
    X0, Y0, X1, Y1 = int(round(x0 * CS)), int(round(y0 * CS)), int(round(x1 * CS)), int(round(y1 * CS))
    if rgb is not None:
        img[Y0:Y1, X0:X1, :3] = rgb
    if a is not None:
        img[Y0:Y1, X0:X1, 3] = a


def plaster(base=0.93, seed=0):
    n = noise(CS, CS, 6, 3, seed)
    v = base + (n - 0.5) * 0.06
    return np.stack([v, v * 0.995, v * 0.985], -1)


def window(img, x0, y0, x1, y1, frame=(0.95, 0.95, 0.93), glass=(0.25, 0.32, 0.38), sill=True, shutters=None, arch=False):
    rect(img, x0 - 0.03, y0 - 0.03, x1 + 0.03, y1 + 0.03, frame)
    gx0, gy0, gx1, gy1 = x0 + 0.02, y0 + 0.02, x1 - 0.02, y1 - 0.02
    yy, xx = np.mgrid[0:CS, 0:CS] / CS
    m = (xx >= gx0) & (xx < gx1) & (yy >= gy0) & (yy < gy1)
    if arch:
        cx, r = (gx0 + gx1) / 2, (gx1 - gx0) / 2
        m &= ~((yy < gy0 + r) & (((xx - cx) ** 2 + (yy - gy0 - r) ** 2) > r * r))
    # cam: üstte gökyüzü yansıması gradyanı
    t = np.clip((yy - gy0) / max(1e-3, gy1 - gy0), 0, 1)
    gc = np.stack([glass[0] + (1 - t) * 0.25, glass[1] + (1 - t) * 0.27, glass[2] + (1 - t) * 0.3], -1)
    img[m, :3] = gc[m]
    img[m, 3] = 0.0
    # kayıt (orta dikme)
    mid = (gx0 + gx1) / 2
    rect(img, mid - 0.008, gy0, mid + 0.008, gy1, frame, 1.0)
    if sill:
        rect(img, x0 - 0.05, y1 + 0.02, x1 + 0.05, y1 + 0.05, (0.82, 0.8, 0.76), 1.0)
    if shutters is not None:
        w = (x1 - x0) * 0.32
        rect(img, x0 - 0.03 - w, y0 - 0.02, x0 - 0.03, y1 + 0.02, shutters, 1.0)
        rect(img, x1 + 0.03, y0 - 0.02, x1 + 0.03 + w, y1 + 0.02, shutters, 1.0)
        for k in range(6):
            yy0 = y0 + (y1 - y0) * k / 6
            rect(img, x0 - 0.03 - w, yy0, x0 - 0.03, yy0 + 0.006, tuple(c * 0.8 for c in shutters), 1.0)
            rect(img, x1 + 0.03, yy0, x1 + 0.03 + w, yy0 + 0.006, tuple(c * 0.8 for c in shutters), 1.0)


def build():
    atlas = np.ones((SIZE, SIZE, 4))   # boş hücreler beyaz (mip taşmasında siyah görünmesin)
    cells = {}

    c = cell_img((1, 1, 1)); cells['white'] = c

    n = noise(CS, CS, 16, 4, 1)
    v = 0.50 + (n - 0.5) * 0.10 + (np.random.default_rng(2).random((CS, CS)) - 0.5) * 0.03
    cells['asphalt'] = np.dstack([v, v, v * 1.02, np.ones((CS, CS))])

    c = cell_img((0.78, 0.77, 0.74))
    yy, xx = np.mgrid[0:CS, 0:CS]
    tile = 32
    joints = ((xx % tile) < 2) | ((yy % tile) < 2)
    c[joints, :3] = (0.6, 0.6, 0.58)
    c[..., :3] *= (0.97 + noise(CS, CS, 4, 2, 3) * 0.06)[..., None]
    cells['pavers'] = c

    c = cell_img((0.62, 0.6, 0.57))
    r = np.random.default_rng(5)
    for k in range(70):
        cx, cy, rr = r.random() * CS, r.random() * CS, 6 + r.random() * 5
        shade_ = 0.5 + r.random() * 0.25
        for dx in (-CS, 0, CS):
            for dy in (-CS, 0, CS):
                m = (xx - cx - dx) ** 2 + (yy - cy - dy) ** 2 < rr * rr
                c[m, :3] = (shade_, shade_ * 0.97, shade_ * 0.93)
    cells['cobble'] = c

    n = noise(CS, CS, 10, 4, 7)
    cells['grass'] = np.dstack([0.33 + n * 0.12, 0.55 + n * 0.15, 0.25 + n * 0.08, np.ones((CS, CS))])

    # kiremit: sıra sıra yarım daire kiremitler (beyaz değil: tint ile kırmızıya çekilir)
    c = cell_img((0.9, 0.9, 0.9))
    rows = 8
    for k in range(rows):
        y0 = k * CS // rows
        shift = (k % 2) * 8
        band = ((yy - y0) % (CS // rows)) / (CS // rows)
        m = (yy >= y0) & (yy < y0 + CS // rows)
        wave = ((xx + shift) % 16) / 16.0
        light = 0.75 + 0.25 * np.sin(wave * math.pi) - band * 0.25
        c[m, 0] = light[m]; c[m, 1] = light[m]; c[m, 2] = light[m]
    cells['roof_tile'] = c

    n = noise(CS, CS, 8, 3, 9)
    v = 0.62 + (n - 0.5) * 0.12
    cells['roof_flat'] = np.dstack([v, v, v * 0.98, np.ones((CS, CS))])

    c = cell_img((0.72, 0.7, 0.66))
    for k in range(4):
        y0 = k * 32
        rect(c, 0, y0 / CS, 1, (y0 + 2) / CS, (0.55, 0.53, 0.5))
        off = (k % 2) * 32
        for j in range(4):
            x0 = (j * 32 + off) % CS
            rect(c, x0 / CS, y0 / CS, (x0 + 2) / CS, (y0 + 32) / CS, (0.55, 0.53, 0.5))
    cells['quay'] = c

    # apartman A: pencere + söve
    c = np.dstack([plaster(0.92, 11), np.ones((CS, CS))])
    window(c, 0.30, 0.22, 0.70, 0.72)
    rect(c, 0, 0.95, 1, 1.0, (0.8, 0.79, 0.76), 1.0)    # kat silmesi
    cells['apt_a'] = c

    # apartman B: panjurlu pencere
    c = np.dstack([plaster(0.93, 12), np.ones((CS, CS))])
    window(c, 0.36, 0.2, 0.64, 0.74, shutters=(0.45, 0.55, 0.45))
    rect(c, 0, 0.95, 1, 1.0, (0.8, 0.79, 0.76), 1.0)
    cells['apt_b'] = c

    # balkonlu: fransız pencere + korkuluk
    c = np.dstack([plaster(0.92, 13), np.ones((CS, CS))])
    window(c, 0.28, 0.12, 0.72, 0.9, sill=False)
    for k in range(9):
        x = 0.2 + k * 0.075
        rect(c, x, 0.62, x + 0.015, 0.9, (0.18, 0.18, 0.2), 1.0)
    rect(c, 0.18, 0.6, 0.82, 0.63, (0.18, 0.18, 0.2), 1.0)
    rect(c, 0.16, 0.9, 0.84, 0.95, (0.75, 0.74, 0.72), 1.0)
    cells['apt_balcony'] = c

    # ahşap ev: yatay tahta + pencere
    c = cell_img((0.85, 0.85, 0.85))
    for k in range(16):
        y0 = k * 8
        rect(c, 0, y0 / CS, 1, (y0 + 1) / CS, (0.62, 0.62, 0.62))
    c[..., :3] *= (0.95 + noise(CS, CS, 12, 2, 14) * 0.1)[..., None]
    window(c, 0.32, 0.18, 0.68, 0.7, frame=(0.97, 0.96, 0.92), glass=(0.2, 0.24, 0.28))
    cells['wood'] = c

    # cam giydirme cephe
    c = cell_img((0.35, 0.45, 0.55), 0.15)
    t = (yy / CS)
    c[..., 0] = 0.30 + (1 - t) * 0.25; c[..., 1] = 0.42 + (1 - t) * 0.25; c[..., 2] = 0.52 + (1 - t) * 0.22
    mull = ((xx % 64) < 3) | ((yy % 64) < 4)
    c[mull, :3] = (0.75, 0.78, 0.8)
    c[mull, 3] = 1.0
    cells['glass'] = c

    # ofis: yatay bant pencereler
    c = np.dstack([plaster(0.86, 15), np.ones((CS, CS))])
    rect(c, 0, 0.25, 1, 0.75, (0.25, 0.33, 0.4), 0.0)
    for k in range(4):
        rect(c, k * 0.25, 0.25, k * 0.25 + 0.015, 0.75, (0.7, 0.72, 0.74), 1.0)
    cells['office'] = c

    # dükkân: vitrin + kapı + tabela bandı
    c = np.dstack([plaster(0.88, 16), np.ones((CS, CS))])
    rect(c, 0.04, 0.0, 0.96, 0.18, (0.95, 0.95, 0.95), 1.0)      # tabela (tint ile renk)
    rect(c, 0.06, 0.28, 0.62, 0.92, (0.3, 0.35, 0.36), 0.0)
    rect(c, 0.68, 0.32, 0.92, 1.0, (0.22, 0.2, 0.18), 0.0)
    rect(c, 0.62, 0.28, 0.68, 1.0, (0.4, 0.4, 0.4), 1.0)
    cells['shop'] = c
    c = np.dstack([plaster(0.85, 17), np.ones((CS, CS))])
    rect(c, 0.0, 0.0, 1.0, 0.16, (0.92, 0.92, 0.92), 1.0)
    rect(c, 0.05, 0.25, 0.95, 0.9, (0.28, 0.3, 0.32), 0.0)
    rect(c, 0.48, 0.25, 0.52, 0.9, (0.5, 0.5, 0.5), 1.0)
    cells['shop_b'] = c

    # taş duvar (tarihi): sıra taş + küçük kemerli pencere
    c = cell_img((0.86, 0.83, 0.76))
    for k in range(8):
        y0 = k * 16
        rect(c, 0, y0 / CS, 1, (y0 + 1) / CS, (0.7, 0.67, 0.6))
        off = (k % 2) * 16
        for j in range(4):
            x0 = (j * 32 + off) % CS
            rect(c, x0 / CS, y0 / CS, (x0 + 1) / CS, (y0 + 16) / CS, (0.7, 0.67, 0.6))
    c[..., :3] *= (0.96 + noise(CS, CS, 8, 2, 18) * 0.08)[..., None]
    cells['stone'] = c.copy()
    window(c, 0.38, 0.3, 0.62, 0.78, frame=(0.8, 0.77, 0.7), glass=(0.15, 0.17, 0.2), sill=False, arch=True)
    cells['stone_arch'] = c

    c = cell_img((0.75, 0.42, 0.32))
    for k in range(16):
        y0 = k * 8
        rect(c, 0, y0 / CS, 1, (y0 + 1) / CS, (0.85, 0.82, 0.78))
        off = (k % 2) * 8
        for j in range(8):
            x0 = (j * 16 + off) % CS
            rect(c, x0 / CS, y0 / CS, (x0 + 1) / CS, (y0 + 8) / CS, (0.85, 0.82, 0.78))
    c[..., :3] *= (0.92 + noise(CS, CS, 16, 2, 19) * 0.16)[..., None]
    window(c, 0.33, 0.25, 0.67, 0.72, frame=(0.9, 0.88, 0.84))
    cells['brick'] = c

    c = np.dstack([plaster(0.9, 20), np.ones((CS, CS))])
    rect(c, 0.08, 0.18, 0.92, 1.0, (0.55, 0.56, 0.58), 1.0)
    for k in range(10):
        y0 = 0.18 + k * 0.082
        rect(c, 0.08, y0, 0.92, y0 + 0.012, (0.4, 0.41, 0.43), 1.0)
    cells['garage_door'] = c

    n = noise(CS, CS, 12, 3, 21)
    cells['sand'] = np.dstack([0.82 + n * 0.08, 0.74 + n * 0.08, 0.58 + n * 0.06, np.ones((CS, CS))])
    n = noise(CS, CS, 14, 4, 22)
    cells['leaves'] = np.dstack([0.75 + n * 0.25, 0.75 + n * 0.25, 0.75 + n * 0.25, np.ones((CS, CS))])
    n = noise(CS, CS, 6, 2, 23)
    cells['roof_lead'] = np.dstack([0.8 + n * 0.1, 0.82 + n * 0.1, 0.86 + n * 0.08, np.ones((CS, CS))])

    # gökdelen camı (daha sık kayıt, mavi-yeşil)
    c = cell_img((0.3, 0.45, 0.5), 0.1)
    c[..., 0] = 0.25 + (1 - yy / CS) * 0.2; c[..., 1] = 0.4 + (1 - yy / CS) * 0.22; c[..., 2] = 0.48 + (1 - yy / CS) * 0.2
    mull = ((xx % 32) < 2) | ((yy % 43) < 3)
    c[mull, :3] = (0.82, 0.85, 0.86)
    c[mull, 3] = 1.0
    cells['tower_glass'] = c

    for name, (cx, cy) in CELLS.items():
        img = cells[name]
        row = (N - 1 - cy) * CS
        atlas[row:row + CS, cx * CS:cx * CS + CS] = img
    out = np.clip(atlas, 0, 1)
    return (out * 255 + 0.5).astype(np.uint8)


def save(path):
    a = build()
    Image.fromarray(a, 'RGBA').save(path)
    return a


if __name__ == '__main__':
    import sys
    save(sys.argv[1] if len(sys.argv) > 1 else 'out/city_atlas.png')
