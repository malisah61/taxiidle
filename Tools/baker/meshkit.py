"""Ağ (mesh) kurma kiti: Unity uzayı (sol el: x sağ/doğu, y yukarı, z ileri/kuzey), saat yönü ön yüz.

Köşe kanalları (şehir shader'ı TaxiEmpire/City ile aynı):
  P (x,y,z), N, C (r,g,b,a  0..1 sRGB; a = gece kendinden ışık), UV0 (karo içi tekrar), UV1 (hücre x, hücre y, ilçe, parlaklık)
Araç ve insan ağları da aynı sınıfla kurulur (UV1 kullanılmaz).
"""
import math
import numpy as np


def v3(x, y, z):
    return np.array([x, y, z], dtype=np.float64)


def norm(v):
    n = np.linalg.norm(v)
    return v / n if n > 1e-12 else v


def rgb(hexstr, a=0.0):
    h = hexstr.lstrip('#')
    return (int(h[0:2], 16) / 255.0, int(h[2:4], 16) / 255.0, int(h[4:6], 16) / 255.0, a)


def shade(c, k):
    return (min(1, c[0] * k), min(1, c[1] * k), min(1, c[2] * k), c[3])


def mix(a, b, t):
    return tuple(a[i] + (b[i] - a[i]) * t for i in range(4))


class Mesh:
    def __init__(self):
        self.P, self.N, self.C, self.U0, self.U1, self.I = [], [], [], [], [], []
        self.n = 0
        # varsayılan malzeme durumu
        self.cell = (-1.0, -1.0)
        self.district = 0.0
        self.gloss = 0.0

    # ------------------------------------------------------------- temel
    def vert(self, p, n, c, uv=(0.0, 0.0), cell=None, gloss=None):
        cl = self.cell if cell is None else cell
        self.P.append((float(p[0]), float(p[1]), float(p[2])))
        self.N.append((float(n[0]), float(n[1]), float(n[2])))
        self.C.append((float(c[0]), float(c[1]), float(c[2]), float(c[3]) if len(c) > 3 else 0.0))
        self.U0.append((float(uv[0]), float(uv[1])))
        self.U1.append((float(cl[0]), float(cl[1]), float(self.district), float(self.gloss if gloss is None else gloss)))
        self.n += 1
        return self.n - 1

    def tri(self, a, b, c):
        self.I.append((a, b, c))

    def quad(self, p0, p1, p2, p3, c, uvs=None, cell=None, n=None, gloss=None, double=False):
        """p0..p3 saat yönünde (önden bakınca): sol-alt, sol-üst, sağ-üst, sağ-alt."""
        p0, p1, p2, p3 = (np.asarray(p, float) for p in (p0, p1, p2, p3))
        if n is None:
            n = norm(np.cross(p1 - p0, p3 - p0))
        if uvs is None:
            uvs = ((0, 0), (0, 1), (1, 1), (1, 0))
        i0 = self.vert(p0, n, c, uvs[0], cell, gloss)
        i1 = self.vert(p1, n, c, uvs[1], cell, gloss)
        i2 = self.vert(p2, n, c, uvs[2], cell, gloss)
        i3 = self.vert(p3, n, c, uvs[3], cell, gloss)
        self.tri(i0, i1, i2)
        self.tri(i0, i2, i3)
        if double:
            self.quad(p3, p2, p1, p0, c, (uvs[3], uvs[2], uvs[1], uvs[0]), cell, -n, gloss)

    def wall(self, a, b, y0, y1, c, cell=None, tile=(3.0, 3.0), u0=0.0, v0=None, gloss=None):
        """Zemin çizgisi a→b üzerinde dikey duvar; dış yüz a→b yönünün SAĞINA bakar (sol el, saat yönü)."""
        a = np.asarray(a, float); b = np.asarray(b, float)
        length = math.hypot(b[0] - a[0], b[1] - a[1])
        vv0 = y0 / tile[1] if v0 is None else v0
        vv1 = vv0 + (y1 - y0) / tile[1]
        uu1 = u0 + length / tile[0]
        p0 = v3(a[0], y0, a[1]); p1 = v3(a[0], y1, a[1]); p2 = v3(b[0], y1, b[1]); p3 = v3(b[0], y0, b[1])
        d = norm(v3(b[0] - a[0], 0, b[1] - a[1]))
        n = v3(d[2], 0, -d[0])   # sağ dik (x,z)->(z,-x)
        self.quad(p0, p1, p2, p3, c, ((u0, vv0), (u0, vv1), (uu1, vv1), (uu1, vv0)), cell, n, gloss)

    def floor_poly(self, pts, y, c, cell=None, tile=(4.0, 4.0), up=True, gloss=None):
        """Dışbükey çokgen (x,z listesi, saat yönünün tersi yukarıdan bakınca) yatay yüzey."""
        n = v3(0, 1 if up else -1, 0)
        idx = [self.vert(v3(p[0], y, p[1]), n, c, (p[0] / tile[0], p[1] / tile[1]), cell, gloss) for p in pts]
        for i in range(1, len(idx) - 1):
            if up:
                self.tri(idx[0], idx[i + 1], idx[i])
            else:
                self.tri(idx[0], idx[i], idx[i + 1])

    def rect_xz(self, x0, z0, x1, z1, y, c, cell=None, tile=(4.0, 4.0), gloss=None, uv_origin=None):
        ox, oz = uv_origin if uv_origin else (0.0, 0.0)
        n = v3(0, 1, 0)
        pts = [(x0, z0), (x0, z1), (x1, z1), (x1, z0)]
        idx = [self.vert(v3(p[0], y, p[1]), n, c, ((p[0] - ox) / tile[0], (p[1] - oz) / tile[1]), cell, gloss) for p in pts]
        self.tri(idx[0], idx[1], idx[2])
        self.tri(idx[0], idx[2], idx[3])

    def box(self, cx, cy, cz, sx, sy, sz, c, cell=None, tile=(3.0, 3.0), top=None, top_cell=None, bottom=False, gloss=None, rot=0.0):
        """Eksen hizalı kutu (rot: y ekseninde derece). Yan yüzler karo dokulu."""
        hx, hz = sx / 2.0, sz / 2.0
        corners = [(-hx, -hz), (-hx, hz), (hx, hz), (hx, -hz)]
        cr, sr = math.cos(math.radians(rot)), math.sin(math.radians(rot))
        pts = [(cx + x * cr + z * sr, cz - x * sr + z * cr) for x, z in corners]
        y0, y1 = cy - sy / 2.0, cy + sy / 2.0
        # duvarlar: dış yüz sağda kalsın diye yukarıdan bakınca saat yönünün TERSİNE dolaş (-x+z → -x-z → +x-z → +x+z)
        order = [1, 0, 3, 2, 1]
        u = 0.0
        for i in range(4):
            a, b = pts[order[i]], pts[order[i + 1]]
            self.wall(a, b, y0, y1, c, cell, tile, u0=u, gloss=gloss)
            u += math.hypot(b[0] - a[0], b[1] - a[1]) / tile[0]
        tc = top if top is not None else c
        ccw = [pts[3], pts[2], pts[1], pts[0]]
        self.floor_poly(ccw, y1, tc, top_cell if top_cell is not None else cell, gloss=gloss)
        if bottom:
            self.floor_poly(ccw, y0, tc, top_cell if top_cell is not None else cell, up=False)

    def prism(self, pts, y0, y1, c, cell=None, tile=(3.0, 3.0), top=None, top_cell=None, gloss=None):
        """Dışbükey çokgen tabanlı prizma; pts yukarıdan bakınca saat yönünün tersi."""
        n = len(pts)
        u = 0.0
        for i in range(n):
            a, b = pts[i], pts[(i + 1) % n]
            self.wall(a, b, y0, y1, c, cell, tile, u0=u, gloss=gloss)
            u += math.hypot(b[0] - a[0], b[1] - a[1]) / tile[0]
        self.floor_poly(pts, y1, top if top is not None else c, top_cell if top_cell is not None else cell, gloss=gloss)

    def lathe(self, cx, cy, cz, profile, seg, c, cell=None, smooth=True, cap_top=True, colors=None, gloss=None):
        """Dönel yüzey: profile = [(yarıçap, yükseklik), ...] aşağıdan yukarı. Dış yüzler dışarı bakar."""
        rings = []
        for k, (r, h) in enumerate(profile):
            ring = []
            ck = colors[k] if colors is not None else c
            # normal: profil eğiminden
            if k == 0:
                dr, dh = profile[1][0] - r, profile[1][1] - h
            elif k == len(profile) - 1:
                dr, dh = r - profile[k - 1][0], h - profile[k - 1][1]
            else:
                dr, dh = profile[k + 1][0] - profile[k - 1][0], profile[k + 1][1] - profile[k - 1][1]
            ln = math.hypot(dr, dh) or 1.0
            nr, ny = dh / ln, -dr / ln
            for s in range(seg + 1):
                a = 2 * math.pi * s / seg
                ca, sa = math.cos(a), math.sin(a)
                p = v3(cx + r * ca, cy + h, cz + r * sa)
                nn = norm(v3(nr * ca, ny, nr * sa)) if smooth else v3(ca, 0, sa)
                ring.append(self.vert(p, nn, ck, (s / seg * 4.0, h / 3.0), cell, gloss))
            rings.append(ring)
        for k in range(len(rings) - 1):
            r0, r1 = rings[k], rings[k + 1]
            for s in range(seg):
                # dışarıdan bakınca saat yönü: alt-sol, üst-sol, üst-sağ, alt-sağ (açı artışı yukarıdan saat yönünün tersi)
                self.tri(r0[s], r1[s], r1[s + 1])
                self.tri(r0[s], r1[s + 1], r0[s + 1])
        if cap_top and profile[-1][0] > 1e-4:
            r, h = profile[-1]
            ck = colors[-1] if colors is not None else c
            center = self.vert(v3(cx, cy + h, cz), v3(0, 1, 0), ck, (0, 0), cell, gloss)
            ring = [self.vert(v3(cx + r * math.cos(2 * math.pi * s / seg), cy + h, cz + r * math.sin(2 * math.pi * s / seg)), v3(0, 1, 0), ck, (0, 0), cell, gloss) for s in range(seg + 1)]
            for s in range(seg):
                self.tri(center, ring[s + 1], ring[s])

    def dome(self, cx, cy, cz, r, seg, c, rings=6, height=None, cell=None, gloss=None):
        h = r if height is None else height
        prof = [(r * math.cos(math.pi / 2 * k / rings), h * math.sin(math.pi / 2 * k / rings)) for k in range(rings + 1)]
        prof[-1] = (0.0, h)
        self.lathe(cx, cy, cz, prof, seg, c, cell, cap_top=False, gloss=gloss)

    def cylinder(self, cx, cy, cz, r, h, seg, c, cell=None, gloss=None, cap=True):
        self.lathe(cx, cy, cz, [(r, 0), (r, h)], seg, c, cell, smooth=True, cap_top=cap, gloss=gloss)

    def cone(self, cx, cy, cz, r, h, seg, c, cell=None, gloss=None):
        self.lathe(cx, cy, cz, [(r, 0), (r * 0.02, h)], seg, c, cell, cap_top=False, gloss=gloss)

    # ------------------------------------------------------------- birleştirme / dönüşüm
    def append(self, other, offset=None, rot_y=0.0, scale=1.0):
        P = np.asarray(other.P, float).reshape(-1, 3) * scale
        N = np.asarray(other.N, float).reshape(-1, 3)
        if rot_y:
            a = math.radians(rot_y)
            ca, sa = math.cos(a), math.sin(a)
            R = np.array([[ca, 0, sa], [0, 1, 0], [-sa, 0, ca]])
            P = P @ R.T
            N = N @ R.T
        if offset is not None:
            P = P + np.asarray(offset, float)
        base = self.n
        self.P.extend(map(tuple, P))
        self.N.extend(map(tuple, N))
        self.C.extend(other.C)
        self.U0.extend(other.U0)
        if other.n and self.district != other.district:
            self.U1.extend((u[0], u[1], float(self.district), u[3]) for u in other.U1)
        else:
            self.U1.extend(other.U1)
        self.I.extend((a + base, b + base, c + base) for a, b, c in other.I)
        self.n += other.n

    def arrays(self):
        P = np.asarray(self.P, np.float32).reshape(-1, 3)
        N = np.asarray(self.N, np.float32).reshape(-1, 3)
        C = np.asarray(self.C, np.float32).reshape(-1, 4)
        U0 = np.asarray(self.U0, np.float32).reshape(-1, 2)
        U1 = np.asarray(self.U1, np.float32).reshape(-1, 4)
        I = np.asarray(self.I, np.int32).reshape(-1, 3)
        return P, N, C, U0, U1, I

    @property
    def tris(self):
        return len(self.I)
