"""Stilize İstanbul haritası üretici → Resources/TaxiEmpire/Meshes/city_istanbul.bytes (TXC1) + Textures/city_atlas.png

Harita kurgusaldır ve stilizedir (gerçek coğrafyayı birebir yansıtmaz). Izgara blok aralığı 48 m; yollar blok
kenarlarında, iki şeritli (sağdan trafik). İlçe sırası cities.json ile aynı olmalı (C# tarafı denetler).

Ölçü sabitleri C# CityMap ile aynı:
  LANE_OFFSET 1.75, ROAD_HALF 3.6, PED_OFFSET 5.1, SIDEWALK_OUTER 6.6, JUNCTION_TRIM 7.5, CROSSWALK_DIST 5.4

Çalıştırma:  python3 -I Tools/baker/city.py            (çıktılar Resources altına yazılır)
             python3 -I Tools/baker/city.py --preview  (Tools/baker/out/city_*.png önizlemeleri)
"""
import math
import os
import random
import struct
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from meshkit import Mesh, rgb, shade, v3, mix   # noqa: E402
import citykit as K   # noqa: E402
import atlas as AT   # noqa: E402

ROOT = os.path.abspath(os.path.join(HERE, '..', '..'))
RES = os.path.join(ROOT, 'Assets', '_Project', 'Resources', 'TaxiEmpire')

B = 48.0
ROAD_HALF = 3.6
SIDEWALK_OUTER = 6.6
PED_OFFSET = 5.1
LANE_OFFSET = 1.75
JUNCTION_TRIM = 7.5
CROSSWALK_DIST = 5.4
CURB_H = 0.15
WATER_Y = -0.9
BRIDGE_HW = 5.2
TILE = 4          # ağ parçası = 4x4 hücre (192 m) → görüş alanı dışı parçalar çizilmez
RING = 2          # harita dışında sokaklı/binalı halka (hücre)
FAR = 8           # harita dışında zemin/deniz halkası (hücre)

DISTRICTS = ['kadikoy', 'uskudar', 'besiktas', 'sisli', 'fatih']
DCHAR = {'K': 0, 'U': 1, 'B': 2, 'S': 3, 'F': 4}

# satırlar kuzeyden güneye (j = 12 .. 0), sütunlar batıdan doğuya (i = 0 .. 15)
LAYOUT = [
    "SSSSSS~~~UUUUUUU",
    "SSSSSS~~~UUUUUUU",
    "SSSSSS~~~UUUUUUU",
    "SSSSBB~~~UUUUUUU",
    "SSBBBB~~~UUUUUUU",
    "BBBBBB~~~UUUUUUU",
    "BBBBBB~~~KKUUUUU",
    "BBBBB~~~~KKKKKKK",
    "~~~~~~~~~KKKKKKK",
    "FFFFF~~~~KKKKKKK",
    "FFFFFF~~~KKKKKKK",
    "FFFFF~~~~KKKKKKK",
    "~~~~~~~~~~KKKKK~",
]
NJ = len(LAYOUT)
NI = len(LAYOUT[0])

# Özel bloklar (iç yolları kaldırılır): (i0, j0, i1, j1, tür)
SUPER = [
    (13, 0, 14, 0, 'moda_park'),
    (9, 5, 9, 5, 'kadikoy_pier'),
    (12, 3, 12, 3, 'kadikoy_square'),
    (10, 2, 11, 2, 'kadikoy_market'),
    (13, 4, 13, 4, 'church'),
    (11, 4, 11, 4, 'mosque_kadikoy'),
    (14, 2, 15, 3, 'hospital'),
    (9, 11, 9, 11, 'uskudar_pier'),
    (9, 9, 9, 10, 'mosque_uskudar_shore'),
    (12, 10, 13, 11, 'mosque_camlica'),
    (10, 7, 11, 7, 'uskudar_park'),
    (5, 6, 5, 6, 'pier_besiktas'),
    (5, 7, 5, 8, 'palace'),
    (1, 6, 2, 7, 'stadium'),
    (3, 5, 3, 5, 'galata_tower'),
    (0, 9, 1, 10, 'sisli_park'),
    (3, 10, 4, 11, 'mall'),
    (1, 1, 2, 2, 'blue_mosque'),
    (3, 1, 3, 2, 'hagia'),
    (0, 3, 1, 3, 'bazaar'),
    (4, 3, 4, 3, 'fatih_pier'),
]
TOWER_BLOCKS = {(1, 11), (2, 12), (4, 12), (0, 12), (2, 9), (5, 11), (5, 10)}   # Şişli gökdelenleri
AVENUE_X = {3, 12}
AVENUE_Z = {3, 7, 11}
BRIDGES = [((6, 9), (9, 9), 2, 'bosphorus_bridge'), ((2, 4), (2, 5), 4, 'galata_bridge'), ((4, 4), (4, 5), 4, 'golden_horn_bridge')]
KIZ_KULESI = (8.3 * B, 7.55 * B)
FERRIES = [('kadikoy_pier', 'pier_besiktas'), ('kadikoy_pier', 'fatih_pier'), ('uskudar_pier', 'pier_besiktas'), ('uskudar_pier', 'fatih_pier')]


def cell(i, j):
    if i < 0 or j < 0 or i >= NI or j >= NJ:
        return None
    return LAYOUT[NJ - 1 - j][i]


def inmap(i, j):
    return 0 <= i < NI and 0 <= j < NJ


def land(i, j):
    """Harita içi kara hücresi."""
    c = cell(i, j)
    return c is not None and c != '~'


def landx(i, j):
    """Harita dışı hücreler en yakın harita hücresinin devamıdır (şehir/deniz sınırda kesilmez)."""
    return land(min(max(i, 0), NI - 1), min(max(j, 0), NJ - 1))


def district_of(i, j):
    c = cell(min(max(i, 0), NI - 1), min(max(j, 0), NJ - 1))
    return DCHAR.get(c, 0)


def super_of(i, j):
    for s in SUPER:
        if s[0] <= i <= s[2] and s[1] <= j <= s[3]:
            return s
    return None


def tile_key(x, z):
    return (int(math.floor(x / (TILE * B))), int(math.floor(z / (TILE * B))))


# ------------------------------------------------------------------ yol ağı
F_BRIDGE, F_SHORE, F_AVENUE, F_NOPED, F_ONEWAY = 1, 2, 4, 8, 16
N_SIGNAL, N_AIRPORT, N_EDGE = 1, 2, 4


class Net:
    def __init__(self):
        self.nodes = {}
        self.pos = []
        self.ndist = []
        self.nflags = []
        self.roads = []

    def node(self, key, p, district):
        if key not in self.nodes:
            self.nodes[key] = len(self.pos)
            self.pos.append((float(p[0]), float(p[1])))
            self.ndist.append(max(0, district))
            self.nflags.append(0)
        return self.nodes[key]

    def road(self, a, b, district, flags, speed, key=None):
        self.roads.append(dict(a=a, b=b, pts=[self.pos[a], self.pos[b]], district=max(0, district), flags=flags, speed=speed, key=key))
        return len(self.roads) - 1


def node_district(gi, gj):
    for (ci, cj) in ((gi, gj), (gi - 1, gj), (gi, gj - 1), (gi - 1, gj - 1)):
        if land(ci, cj):
            return district_of(ci, cj)
    return 0


def build_network():
    net = Net()
    edges = []
    # yatay kenarlar: z = gj*B, x ∈ [gi*B, (gi+1)*B], güneyde (gi, gj-1), kuzeyde (gi, gj)
    for gj in range(NJ + 1):
        for gi in range(NI):
            s_in, n_in = land(gi, gj - 1), land(gi, gj)
            if not (s_in or n_in):
                continue
            s_l, n_l = landx(gi, gj - 1), landx(gi, gj)
            if s_l and n_l:
                ss, sn = super_of(gi, gj - 1), super_of(gi, gj)
                if ss is not None and ss is sn:
                    continue
            d = district_of(gi, gj) if n_in else district_of(gi, gj - 1)
            flags = 0
            if s_l != n_l:
                flags |= F_SHORE | F_AVENUE
            if gj in AVENUE_Z:
                flags |= F_AVENUE
            edges.append(((gi, gj), (gi + 1, gj), d, flags))
    # dikey kenarlar: x = gi*B, z ∈ [gj*B, (gj+1)*B], batıda (gi-1, gj), doğuda (gi, gj)
    for gi in range(NI + 1):
        for gj in range(NJ):
            w_in, e_in = land(gi - 1, gj), land(gi, gj)
            if not (w_in or e_in):
                continue
            w_l, e_l = landx(gi - 1, gj), landx(gi, gj)
            if w_l and e_l:
                sw, se = super_of(gi - 1, gj), super_of(gi, gj)
                if sw is not None and sw is se:
                    continue
            d = district_of(gi, gj) if e_in else district_of(gi - 1, gj)
            flags = 0
            if w_l != e_l:
                flags |= F_SHORE | F_AVENUE
            if gi in AVENUE_X:
                flags |= F_AVENUE
            edges.append(((gi, gj), (gi, gj + 1), d, flags))
    for a, b, d, key in BRIDGES:
        edges.append((a, b, d, F_BRIDGE | F_AVENUE | F_NOPED, key))
    for e in edges:
        for g in (e[0], e[1]):
            if g not in net.nodes:
                net.node(g, (g[0] * B, g[1] * B), node_district(*g))
    for e in edges:
        a, b, d, flags = e[0], e[1], e[2], e[3]
        speed = 12.5 if flags & F_AVENUE else 10.0
        if flags & F_BRIDGE:
            speed = 14.0
        net.road(net.nodes[a], net.nodes[b], d, flags, speed, e[4] if len(e) > 4 else None)
    # harita kenarı çıkışları (şehir dışı trafik + havalimanları)
    exits = [((0, 12), (-90.0, 12 * B), 3, 'IST'), ((16, 3), (16 * B + 90.0, 3 * B), 0, 'SAW'),
             ((0, 8), (-90.0, 8 * B), 2, None), ((5, 13), (5 * B, 13 * B + 90.0), 3, None), ((13, 13), (13 * B, 13 * B + 90.0), 1, None),
             ((16, 9), (16 * B + 90.0, 9 * B), 1, None), ((0, 2), (-90.0, 2 * B), 4, None), ((16, 6), (16 * B + 90.0, 6 * B), 0, None)]
    airport_exits = []
    for g, p, d, key in exits:
        if g not in net.nodes:
            continue
        ia = net.nodes[g]
        ib = net.node(('exit', g), p, d)
        net.nflags[ib] |= N_EDGE
        if key:
            net.nflags[ib] |= N_AIRPORT
            airport_exits.append((ib, key))
        net.road(ia, ib, d, F_AVENUE | F_NOPED, 13.0)
    deg = [0] * len(net.pos)
    av_h = [0] * len(net.pos)
    av_v = [0] * len(net.pos)
    for r in net.roads:
        horiz = abs(net.pos[r['a']][1] - net.pos[r['b']][1]) < 1e-3
        for n in (r['a'], r['b']):
            deg[n] += 1
            if r['flags'] & F_AVENUE:
                if horiz:
                    av_h[n] += 1
                else:
                    av_v[n] += 1
    for n in range(len(net.pos)):
        if deg[n] >= 3 and av_h[n] > 0 and av_v[n] > 0 and not net.nflags[n] & N_EDGE:
            net.nflags[n] |= N_SIGNAL
    return net, airport_exits, deg


def road_dir(net, r):
    pa, pb = r['pts'][0], r['pts'][-1]
    dx, dz = pb[0] - pa[0], pb[1] - pa[1]
    L = math.hypot(dx, dz)
    return dx / L, dz / L, L


def rot_for(dx, dz):
    """Yerel +x eksenini (dx, dz) yönüne çeviren Mesh.append rot_y açısı (derece)."""
    return math.degrees(math.atan2(-dz, dx))


# ------------------------------------------------------------------ parça yöneticisi
class Chunks:
    """Mekânsal parçalar: (katman, karo) başına ağ; 56k köşede bölünür."""

    def __init__(self):
        self.parts = {}

    def get(self, layer, x, z, district):
        key = (layer, tile_key(x, z))
        lst = self.parts.setdefault(key, [Mesh()])
        m = lst[-1]
        if m.n > 56000:
            m = Mesh()
            lst.append(m)
        m.district = float(max(0, district))
        return m

    def put(self, layer, x, z, district, mesh, rot=0.0, y=0.0):
        self.get(layer, x, z, district).append(mesh, offset=(x, y, z), rot_y=rot)


# ------------------------------------------------------------------ zemin (sıkıştırılmış ızgara)
C_WATER, C_ASPHALT, C_WALK, C_BLOCK, C_GARDEN, C_OUTER, C_NONE = 0, 1, 2, 3, 4, 5, 6
HEIGHT = {C_WATER: WATER_Y - 0.45, C_ASPHALT: 0.0, C_WALK: CURB_H, C_BLOCK: CURB_H, C_GARDEN: CURB_H, C_OUTER: CURB_H, C_NONE: WATER_Y - 0.45}


def road_segments(net, bridges):
    segs = []
    for r in net.roads:
        if bool(r['flags'] & F_BRIDGE) != bridges:
            continue
        (x0, z0), (x1, z1) = r['pts'][0], r['pts'][-1]
        segs.append((min(x0, x1), min(z0, z1), max(x0, x1), max(z0, z1)))
    return np.array(segs, np.float64).reshape(-1, 4)


def cheb_dist(px, pz, segs):
    """Eksen hizalı doğru parçalarına Chebyshev uzaklığı (köşeler kare kalır)."""
    out = np.full(px.shape, 1e9)
    for k in range(0, len(segs), 64):
        s = segs[k:k + 64]
        dx = np.maximum(np.maximum(s[None, :, 0] - px[:, None], px[:, None] - s[None, :, 2]), 0.0)
        dz = np.maximum(np.maximum(s[None, :, 1] - pz[:, None], pz[:, None] - s[None, :, 3]), 0.0)
        out = np.minimum(out, np.maximum(dx, dz).min(axis=1))
    return out


def classify_points(net, px, pz):
    segs = road_segments(net, False)
    bsegs = road_segments(net, True)
    d = cheb_dist(px, pz, segs)
    db = cheb_dist(px, pz, bsegs)
    ci = np.floor(px / B).astype(int)
    cj = np.floor(pz / B).astype(int)
    cls = np.full(px.shape, C_NONE, np.int8)
    for k in range(len(px)):
        i, j = ci[k], cj[k]
        ring = max(-i, i - NI + 1, -j, j - NJ + 1, 0)
        if ring > FAR:
            continue
        if landx(i, j):
            dk = d[k]
            if not inmap(i, j) and ring <= RING:
                # harita dışı süs sokakları: komşusu da kara olan hücre kenarları (trafik yok, şehir devam ediyor görünsün)
                x, z = px[k], pz[k]
                if landx(i - 1, j):
                    dk = min(dk, x - i * B)
                if landx(i + 1, j):
                    dk = min(dk, (i + 1) * B - x)
                if landx(i, j - 1):
                    dk = min(dk, z - j * B)
                if landx(i, j + 1):
                    dk = min(dk, (j + 1) * B - z)
            if dk <= ROAD_HALF:
                cls[k] = C_ASPHALT
            elif inmap(i, j):
                cls[k] = C_GARDEN if dk > 18.5 and not super_of(i, j) and (i, j) not in TOWER_BLOCKS else C_BLOCK
            elif ring <= RING:
                cls[k] = C_WALK if dk <= SIDEWALK_OUTER else (C_GARDEN if dk > 18.5 else C_BLOCK)
            else:
                cls[k] = C_OUTER
        else:
            if db[k] <= BRIDGE_HW and d[k] <= SIDEWALK_OUTER:
                cls[k] = C_ASPHALT
            elif d[k] <= ROAD_HALF:
                cls[k] = C_ASPHALT
            elif d[k] <= SIDEWALK_OUTER:
                cls[k] = C_WALK
            else:
                cls[k] = C_WATER
    return cls


def build_ground(net, chunks):
    xs, zs = set(), set()
    for k in range(-FAR, NI + FAR + 1):
        xs.add(k * B)
    for k in range(-FAR, NJ + FAR + 1):
        zs.add(k * B)
    for k in range(-RING, NI + RING):
        xs.update((k * B + 18.5, (k + 1) * B - 18.5, k * B + ROAD_HALF, k * B - ROAD_HALF, k * B + SIDEWALK_OUTER, k * B - SIDEWALK_OUTER))
    for k in range(-RING, NJ + RING):
        zs.update((k * B + 18.5, (k + 1) * B - 18.5, k * B + ROAD_HALF, k * B - ROAD_HALF, k * B + SIDEWALK_OUTER, k * B - SIDEWALK_OUTER))
    for r in net.roads:
        (x0, z0), (x1, z1) = r['pts'][0], r['pts'][-1]
        offs = (ROAD_HALF, SIDEWALK_OUTER, BRIDGE_HW) if r['flags'] & F_BRIDGE else (ROAD_HALF, SIDEWALK_OUTER)
        for o in offs:
            if abs(z0 - z1) < 1e-6:
                zs.update((z0 - o, z0 + o))
                xs.update((min(x0, x1) - o, max(x0, x1) + o))
            else:
                xs.update((x0 - o, x0 + o))
                zs.update((min(z0, z1) - o, max(z0, z1) + o))
    lo_x, hi_x = -FAR * B, (NI + FAR) * B
    lo_z, hi_z = -FAR * B, (NJ + FAR) * B
    xs = np.array(sorted(x for x in xs if lo_x <= x <= hi_x))
    zs = np.array(sorted(z for z in zs if lo_z <= z <= hi_z))
    cx = (xs[:-1] + xs[1:]) / 2
    cz = (zs[:-1] + zs[1:]) / 2
    PX, PZ = np.meshgrid(cx, cz)
    cls = classify_points(net, PX.ravel(), PZ.ravel()).reshape(PX.shape)   # [z, x]
    nz, nx = cls.shape
    tile_x = np.floor(cx / (TILE * B)).astype(int)
    tile_z = np.floor(cz / (TILE * B)).astype(int)
    looks = {
        C_ASPHALT: (rgb('B0B0AC'), 'asphalt', (5.0, 5.0)),
        C_WALK: (rgb('DAD4C8'), 'pavers', (3.0, 3.0)),
        C_BLOCK: (rgb('D0CABD'), 'pavers', (3.0, 3.0)),
        C_GARDEN: (rgb('86B061'), 'grass', (6.0, 6.0)),
        C_OUTER: (rgb('7FA060'), 'leaves', (9.0, 9.0)),
    }
    used = np.zeros_like(cls, bool)
    for zi in range(nz):
        for xi in range(nx):
            c = cls[zi, xi]
            if used[zi, xi] or c in (C_WATER, C_NONE):
                continue
            x2 = xi
            while x2 + 1 < nx and not used[zi, x2 + 1] and cls[zi, x2 + 1] == c and tile_x[x2 + 1] == tile_x[xi]:
                x2 += 1
            z2 = zi
            while z2 + 1 < nz and tile_z[z2 + 1] == tile_z[zi] and np.all(cls[z2 + 1, xi:x2 + 1] == c) and not used[z2 + 1, xi:x2 + 1].any():
                z2 += 1
            used[zi:z2 + 1, xi:x2 + 1] = True
            x0, x1, z0, z1 = xs[xi], xs[x2 + 1], zs[zi], zs[z2 + 1]
            mx, mz = (x0 + x1) / 2, (z0 + z1) / 2
            d = district_of(int(math.floor(mx / B)), int(math.floor(mz / B)))
            col, cellname, tile = looks[c]
            m = chunks.get('city', mx, mz, d)
            m.rect_xz(x0, z0, x1, z1, HEIGHT[c], col, K.C(cellname), tile=tile,
                      uv_origin=(math.floor(x0 / tile[0]) * tile[0], math.floor(z0 / tile[1]) * tile[1]))

    def wall_run(fixed, a0, a1, horiz, lower, upper, face_neg):
        y0, y1 = HEIGHT[lower], HEIGHT[upper]
        if lower in (C_WATER, C_NONE):
            col, cellname, tile = rgb('B3AA99'), 'quay', (4.0, 2.0)
        else:
            col, cellname, tile = rgb('BDB8AE'), 'pavers', (1.0, 1.0)
        if horiz:   # z = fixed boyunca, dış yüz -z (face_neg) ya da +z
            a, b = ((a0, fixed), (a1, fixed)) if face_neg else ((a1, fixed), (a0, fixed))
            mx, mz = (a0 + a1) / 2, fixed
        else:       # x = fixed boyunca, dış yüz -x (face_neg) ya da +x
            a, b = ((fixed, a1), (fixed, a0)) if face_neg else ((fixed, a0), (fixed, a1))
            mx, mz = fixed, (a0 + a1) / 2
        d = district_of(int(math.floor(mx / B)), int(math.floor(mz / B)))
        m = chunks.get('city', mx, mz, d)
        m.wall(a, b, y0, y1, col, K.C(cellname), tile=tile)
        if lower in (C_WATER, C_NONE) and upper == C_WALK and abs(a1 - a0) > 0.5:
            # kordon korkuluğu: duvarın 0.18 m içinde
            inward = -0.18 if not face_neg else 0.18
            railc = rgb('E8E6E1')
            length = abs(a1 - a0)
            if horiz:
                zf = fixed + inward
                m.box((a0 + a1) / 2, y1 + 1.0, zf, length, 0.07, 0.07, railc)
                m.box((a0 + a1) / 2, y1 + 0.55, zf, length, 0.05, 0.05, railc)
            else:
                xf = fixed + inward
                m.box(xf, y1 + 1.0, (a0 + a1) / 2, 0.07, 0.07, length, railc)
                m.box(xf, y1 + 0.55, (a0 + a1) / 2, 0.05, 0.05, length, railc)
            n = max(1, int(length / 2.4))
            for k in range(n + 1):
                t = a0 + (a1 - a0) * k / n
                if horiz:
                    m.box(t, y1 + 0.5, fixed + inward, 0.07, 1.0, 0.07, railc)
                else:
                    m.box(fixed + inward, y1 + 0.5, t, 0.07, 1.0, 0.07, railc)

    def pair_key(c_low_side, c_high_side, neg_is_first):
        h1, h2 = HEIGHT[c_low_side], HEIGHT[c_high_side]
        if abs(h1 - h2) < 1e-4:
            return None
        if {c_low_side, c_high_side} <= {C_WATER, C_NONE}:
            return None
        # ilk hücre negatif tarafta (batı/güney); alçak olan taraf duvarın dış yüzü
        if h1 < h2:
            return (c_low_side, c_high_side, True) if neg_is_first else (c_low_side, c_high_side, False)
        return (c_high_side, c_low_side, False) if neg_is_first else (c_high_side, c_low_side, True)

    for xi in range(nx - 1):     # dikey sınırlar x = xs[xi+1]
        run = None
        for zi in range(nz + 1):
            key = pair_key(cls[zi, xi], cls[zi, xi + 1], True) if zi < nz else None
            tz = tile_z[zi] if zi < nz else None
            if run is not None and (key != run[0] or tz != run[2]):
                lower, upper, face_neg = run[0]
                wall_run(xs[xi + 1], zs[run[1]], zs[zi], False, lower, upper, face_neg)
                run = None
            if key is not None and run is None:
                run = (key, zi, tz)
    for zi in range(nz - 1):     # yatay sınırlar z = zs[zi+1]
        run = None
        for xi in range(nx + 1):
            key = pair_key(cls[zi, xi], cls[zi + 1, xi], True) if xi < nx else None
            tx = tile_x[xi] if xi < nx else None
            if run is not None and (key != run[0] or tx != run[2]):
                lower, upper, face_neg = run[0]
                wall_run(zs[zi + 1], xs[run[1]], xs[xi], True, lower, upper, face_neg)
                run = None
            if key is not None and run is None:
                run = (key, xi, tx)
    return xs, zs, cls


# ------------------------------------------------------------------ yol çizgileri
def build_markings(net, chunks, deg):
    white = rgb('F2F2EC')
    yellow = rgb('F2C94C')
    y = 0.02
    for r in net.roads:
        if r['flags'] & F_BRIDGE:
            continue
        ux, uz, L = road_dir(net, r)
        pa = r['pts'][0]
        rx, rz = uz, -ux
        ta = JUNCTION_TRIM if deg[r['a']] >= 3 else 1.0
        tb = JUNCTION_TRIM if deg[r['b']] >= 3 else 1.0
        m = chunks.get('city', pa[0] + ux * L / 2, pa[1] + uz * L / 2, r['district'])

        def strip(s0, s1, o0, o1, col):
            p = lambda s, o: v3(pa[0] + ux * s + rx * o, y, pa[1] + uz * s + rz * o)
            m.quad(p(s0, o0), p(s1, o0), p(s1, o1), p(s0, o1), col, cell=K.C('white'))

        col = yellow if r['flags'] & F_AVENUE else white
        s = ta + 1.2
        while s + 2.4 < L - tb - 0.8:
            strip(s, s + 2.4, -0.08, 0.08, col)
            s += 5.0
        for end, node in ((0, r['a']), (1, r['b'])):
            if deg[node] < 3:
                continue
            sc = CROSSWALK_DIST if end == 0 else L - CROSSWALK_DIST
            if not r['flags'] & F_NOPED:
                for k in range(7):
                    off = -ROAD_HALF + 0.45 + k * (2 * ROAD_HALF - 0.9) / 6
                    strip(sc - 1.2, sc + 1.2, off - 0.26, off + 0.26, white)
            # dur çizgisi gelen şeritte: A ucunda B→A (sol taraf), B ucunda A→B (sağ taraf)
            if end == 0:
                ss = JUNCTION_TRIM - 0.35
                strip(ss - 0.2, ss + 0.2, -ROAD_HALF + 0.2, -0.1, white)
            else:
                ss = L - JUNCTION_TRIM + 0.35
                strip(ss - 0.2, ss + 0.2, 0.1, ROAD_HALF - 0.2, white)


# ------------------------------------------------------------------ köprüler
def bridge_profile(L):
    """Köprü tabliyesi yüksekliği y(s): uçlarda 0, ortada kemer (Boğaz köprüsü altından vapur geçer)."""
    s0, s1 = ROAD_HALF, L - ROAD_HALF
    peak = 14.0 if L > 100 else 1.6

    def f(s):
        if s <= s0 or s >= s1:
            return 0.0
        t = (s - s0) / (s1 - s0)
        return peak * math.sin(math.pi * t) ** (0.8 if L > 100 else 1.0)
    return f, s0, s1, peak


def build_bridges(net, chunks, lamps, bridges_out):
    deck = rgb('B0B0AC')
    side = rgb('A7A9AB')
    rail = rgb('D2D4D6')
    steel = rgb('C3C8CD')
    for ri, r in enumerate(net.roads):
        if not r['flags'] & F_BRIDGE:
            continue
        ux, uz, L = road_dir(net, r)
        pa = r['pts'][0]
        rx, rz = uz, -ux
        m = chunks.get('city', pa[0] + ux * L / 2, pa[1] + uz * L / 2, r['district'])
        yb, s0, s1, peak = bridge_profile(L)
        bridges_out.append((ri, s0, s1, peak))
        c = lambda s, o: (pa[0] + ux * s + rx * o, pa[1] + uz * s + rz * o)
        P = lambda s, o, dy: v3(c(s, o)[0], yb(s) + dy, c(s, o)[1])
        hw = BRIDGE_HW
        n = 28 if L > 100 else 8
        ss = [s0 + (s1 - s0) * k / n for k in range(n + 1)]
        for k in range(n):
            a, b = ss[k], ss[k + 1]
            m.quad(P(a, -ROAD_HALF, 0.03), P(b, -ROAD_HALF, 0.03), P(b, ROAD_HALF, 0.03), P(a, ROAD_HALF, 0.03), deck, cell=K.C('asphalt'),
                   uvs=((a / 5, 0), (b / 5, 0), (b / 5, 2 * ROAD_HALF / 5), (a / 5, 2 * ROAD_HALF / 5)))
            for sg in (-1, 1):
                lo, hi = sorted((sg * ROAD_HALF, sg * hw))
                m.quad(P(a, lo, 0.18), P(b, lo, 0.18), P(b, hi, 0.18), P(a, hi, 0.18), rgb('C9C3B8'), cell=K.C('pavers'),
                       uvs=((a / 3, 0), (b / 3, 0), (b / 3, 0.5), (a / 3, 0.5)))
                # bordür yüzü (asfalttan yürüme şeridine)
                o = sg * ROAD_HALF
                if sg > 0:
                    m.quad(P(b, o, 0.03), P(b, o, 0.18), P(a, o, 0.18), P(a, o, 0.03), rgb('BDB8AE'))
                else:
                    m.quad(P(a, o, 0.03), P(a, o, 0.18), P(b, o, 0.18), P(b, o, 0.03), rgb('BDB8AE'))
                # yan kiriş: dış yüz dışarı
                o = sg * hw
                if sg > 0:
                    m.quad(P(a, o, -1.6), P(a, o, 0.18), P(b, o, 0.18), P(b, o, -1.6), side, cell=K.C('stone'),
                           uvs=((a / 4, 0), (a / 4, 0.95), (b / 4, 0.95), (b / 4, 0)))
                else:
                    m.quad(P(b, o, -1.6), P(b, o, 0.18), P(a, o, 0.18), P(a, o, -1.6), side, cell=K.C('stone'),
                           uvs=((b / 4, 0), (b / 4, 0.95), (a / 4, 0.95), (a / 4, 0)))
                # korkuluk bantları (iki yüzlü ince şerit)
                for dy in (0.8, 1.2):
                    ro = sg * (hw - 0.1)
                    m.quad(P(a, ro, dy - 0.05), P(a, ro, dy + 0.05), P(b, ro, dy + 0.05), P(b, ro, dy - 0.05), rail, double=True)
            # alt yüz (tabliye altı)
            m.quad(P(a, hw, -1.6), P(b, hw, -1.6), P(b, -hw, -1.6), P(a, -hw, -1.6), shade(side, 0.7))
        # dikmeler ve lambalar
        k = s0
        while k <= s1:
            for sg in (-1, 1):
                p = c(k, sg * (hw - 0.1))
                m.box(p[0], yb(k) + 0.7, p[1], 0.1, 1.0, 0.1, rail)
            k += 3.0
        k = s0 + 8
        while k < s1 - 4:
            for sg in (-1, 1):
                p = c(k, sg * (hw - 0.1))
                m.cylinder(p[0], yb(k) + 0.18, p[1], 0.07, 4.6, 5, rgb('3E4246'), cap=False)
                hd = c(k, sg * (hw - 0.6))
                m.box(hd[0], yb(k) + 4.75, hd[1], 0.45, 0.16, 0.45, rgb('FFE9B0', 1.0))
                lamps.append((hd[0], yb(k) + 4.7, hd[1], r['district'], 2))
            k += 20
        if L > 100:
            # asma köprü kuleleri ve ana kablolar
            t0, t1 = L * 0.2, L * 0.8
            top = yb(t0) + 30.0
            for s_t in (t0, t1):
                for sg in (-1, 1):
                    p = c(s_t, sg * (hw + 0.8))
                    m.box(p[0], (top + WATER_Y) / 2, p[1], 1.8, top - WATER_Y, 1.8, steel)
                    lamps.append((p[0], top + 0.4, p[1], r['district'], 3))
                p1t, p2t = c(s_t, -(hw + 0.8)), c(s_t, hw + 0.8)
                mx, mz = (p1t[0] + p2t[0]) / 2, (p1t[1] + p2t[1]) / 2
                for yb2 in (yb(s_t) + 9.0, top - 2.0):
                    m.box(mx, yb2, mz, abs(p2t[0] - p1t[0]) + 1.8 if abs(rx) > 0.5 else 1.4, 1.4,
                          abs(p2t[1] - p1t[1]) + 1.8 if abs(rz) > 0.5 else 1.4, steel)
            for sg in (-1, 1):
                o = sg * (hw + 0.8)
                pts = []
                for k in range(41):
                    s = -14 + (L + 28) * k / 40
                    if s < t0:
                        yv = top - 1.0 - (t0 - s) / (t0 + 14) * (top - 2.0)
                    elif s > t1:
                        yv = top - 1.0 - (s - t1) / (L + 14 - t1) * (top - 2.0)
                    else:
                        u = (s - t0) / (t1 - t0)
                        yv = yb(s) + 2.6 + (top - 1.0 - yb(s) - 2.6) * (2 * u - 1) ** 2
                    pts.append((s, yv))
                for k in range(len(pts) - 1):
                    (sa, ya), (sb_, yb_) = pts[k], pts[k + 1]
                    a, b = c(sa, o), c(sb_, o)
                    w = 0.22
                    m.quad(v3(a[0], ya - w, a[1]), v3(a[0], ya + w, a[1]), v3(b[0], yb_ + w, b[1]), v3(b[0], yb_ - w, b[1]), rgb('E5E5DF'), double=True)
                    if k % 2 == 1 and s0 + 2 < sa < s1 - 2 and t0 + 2 < sa < t1 - 2 or (k % 2 == 1 and s0 + 2 < sa < s1 - 2 and (sa < t0 - 2 or sa > t1 + 2)):
                        yd = yb(sa) + 0.2
                        if ya - yd > 1.0:
                            m.box(a[0], (ya + yd) / 2, a[1], 0.05, ya - yd, 0.05, rgb('D8D8D2'))
                    if k % 4 == 0 and 0 < sa < L:
                        lamps.append((a[0], ya + 0.3, a[1], r['district'], 3))
        else:
            # Haliç köprüleri: alçak, kemer ayaklı
            for frac in (0.33, 0.67):
                s_p = s0 + (s1 - s0) * frac
                p = c(s_p, 0)
                m.box(p[0], (WATER_Y - 0.6 + yb(s_p) - 1.6) / 2, p[1], 2.6 if abs(ux) > 0.5 else 2 * hw, (yb(s_p) - 1.6) - (WATER_Y - 0.6), 2 * hw if abs(ux) > 0.5 else 2.6, side, K.C('stone'), tile=(2, 2))


# ------------------------------------------------------------------ deniz
def build_water(chunks, xs, zs, cls):
    """İnce (6 m) ızgara harita çevresinde, kaba (24 m) ızgara dışarıda. Köşe rengi: r = derinlik, a = kıyı köpüğü."""
    from scipy import ndimage
    res = 3.0
    gx = np.arange(-FAR * B, (NI + FAR) * B + 0.1, res)
    gz = np.arange(-FAR * B, (NJ + FAR) * B + 0.1, res)
    ix = np.clip(np.searchsorted(xs, gx, side='right') - 1, 0, len(xs) - 2)
    iz = np.clip(np.searchsorted(zs, gz, side='right') - 1, 0, len(zs) - 2)
    G = cls[np.ix_(iz, ix)]
    water = (G == C_WATER) | (G == C_NONE)
    # Kız Kulesi adası
    X, Z = np.meshgrid(gx, gz)
    water &= (X - KIZ_KULESI[0]) ** 2 + (Z - KIZ_KULESI[1]) ** 2 > 9.0 ** 2
    dist = ndimage.distance_transform_edt(water) * res

    def sample(x, z):
        a = min(max(int(round((x - gx[0]) / res)), 0), len(gx) - 1)
        b = min(max(int(round((z - gz[0]) / res)), 0), len(gz) - 1)
        return dist[b, a]

    def emit(x0, z0, x1, z1, step):
        nx_, nz_ = int(round((x1 - x0) / step)), int(round((z1 - z0) / step))
        dd = np.zeros((nz_ + 1, nx_ + 1))
        for b in range(nz_ + 1):
            for a in range(nx_ + 1):
                dd[b, a] = sample(x0 + a * step, z0 + b * step)
        blk = 16
        for tz0 in range(0, nz_, blk):
            for tx0 in range(0, nx_, blk):
                tx1, tz1 = min(nx_, tx0 + blk), min(nz_, tz0 + blk)
                m = chunks.get('water', x0 + (tx0 + tx1) / 2 * step, z0 + (tz0 + tz1) / 2 * step, 0)
                idx = {}

                def vid(a, b):
                    key = (a, b)
                    if key not in idx:
                        dv = dd[b, a]
                        depth = min(1.0, max(0.0, (dv - 2.0) / 55.0))
                        foam = max(0.0, 1.0 - max(0.0, dv - 0.5) / 7.0)
                        idx[key] = m.vert(v3(x0 + a * step, WATER_Y, z0 + b * step), v3(0, 1, 0), (depth, 0.0, 0.0, foam))
                    return idx[key]
                for b in range(tz0, tz1):
                    for a in range(tx0, tx1):
                        if max(dd[b, a], dd[b + 1, a], dd[b, a + 1], dd[b + 1, a + 1]) <= 0.01:
                            continue
                        i00, i10, i01, i11 = vid(a, b), vid(a + 1, b), vid(a, b + 1), vid(a + 1, b + 1)
                        m.tri(i00, i01, i11)
                        m.tri(i00, i11, i10)

    emit(-B, -B, (NI + 1) * B, (NJ + 1) * B, 6.0)
    lo_x, hi_x, lo_z, hi_z = -FAR * B, (NI + FAR) * B, -FAR * B, (NJ + FAR) * B
    emit(lo_x, lo_z, hi_x, -B, 24.0)
    emit(lo_x, (NJ + 1) * B, hi_x, hi_z, 24.0)
    emit(lo_x, -B, -B, (NJ + 1) * B, 24.0)
    emit((NI + 1) * B, -B, hi_x, (NJ + 1) * B, 24.0)
    return dist, gx, gz


# ------------------------------------------------------------------ yerleştirici: noktalar, tesisler, anıtlar
SPOT_KIND = {'res': 0, 'bus': 1, 'tour': 2, 'hotel': 3, 'shop': 4, 'transit': 5, 'night': 6, 'hospital': 7}
FAC_KIND = {'garage': 0, 'fuel': 1, 'charger': 2, 'stand': 3, 'busstop': 4}
LM_KIND = {'mosque': 0, 'church': 1, 'pier': 2, 'tower': 3, 'park': 4, 'stadium': 5, 'palace': 6, 'bazaar': 7, 'bridge': 8, 'market': 9, 'skyscraper': 10}


def rot_front(dx, dz):
    """Yerel -z (bina ön yüzü) (dx, dz) yönüne baksın diye Mesh.append rot_y (derece)."""
    return math.degrees(math.atan2(-dx, -dz))


class Placer:
    def __init__(self, net, chunks, rng, cls_at):
        self.net, self.chunks, self.rng, self.cls_at = net, chunks, rng, cls_at
        self.spots, self.facilities, self.landmarks = [], [], []
        self.lamps, self.signals, self.piers = [], [], {}
        self.busy = []    # (x, z, r) sokak eşyası çakışma kontrolü

    def put(self, mesh, x, z, d, rot=0.0, y=0.0):
        self.chunks.put('city', x, z, d, mesh, rot, y)

    def nearest_road(self, x, z, max_d=12.0):
        best, bd = None, max_d
        for ri, r in enumerate(self.net.roads):
            if r['flags'] & F_NOPED:
                continue
            ux, uz, L = road_dir(self.net, r)
            pa = r['pts'][0]
            t = (x - pa[0]) * ux + (z - pa[1]) * uz
            if t < 0 or t > L:
                continue
            px, pz = pa[0] + ux * t, pa[1] + uz * t
            dd = math.hypot(x - px, z - pz)
            if dd < bd:
                rx, rz = uz, -ux
                side = 0 if (x - px) * rx + (z - pz) * rz > 0 else 1
                best, bd = (ri, side, t, L), dd
        return best

    def spot(self, kind, district, x, z, weight=1.0):
        nr = self.nearest_road(x, z)
        if nr is None:
            return
        ri, side, s, L = nr
        lo, hi = JUNCTION_TRIM + 3.0, L - JUNCTION_TRIM - 3.0
        if hi <= lo:
            return
        s = min(max(s, lo), hi)
        self.spots.append((SPOT_KIND[kind], district, ri, side, s, x, z, weight))

    def facility(self, kind, district, x, z, heading=0.0, max_d=16.0):
        nr = self.nearest_road(x, z, max_d)
        if nr is None:
            return False
        ri, side, s, L = nr
        lo, hi = JUNCTION_TRIM + 5.0, L - JUNCTION_TRIM - 5.0
        if hi <= lo:
            return False
        s = min(max(s, lo), hi)
        self.facilities.append((FAC_KIND[kind], district, ri, side, s, x, z, heading))
        return True

    def landmark(self, kind, district, x, z, radius, key):
        self.landmarks.append((LM_KIND[kind], district, x, z, radius, key))

    def free(self, x, z, r):
        for (bx, bz, br) in self.busy:
            if (bx - x) ** 2 + (bz - z) ** 2 < (br + r) ** 2:
                return False
        return True

    def reserve(self, x, z, r):
        self.busy.append((x, z, r))


# ------------------------------------------------------------------ bloklar
def block_plot(blk):
    i0, j0, i1, j1 = blk[:4]
    return (i0 * B + SIDEWALK_OUTER, j0 * B + SIDEWALK_OUTER, (i1 + 1) * B - SIDEWALK_OUTER, (j1 + 1) * B - SIDEWALK_OUTER)


def building_for(char, rng, w, depth, i, j):
    """İlçe karakterine göre bina; (kapı türü, ağırlık, ağ)."""
    r = rng.random()
    if char == 'K':
        if j <= 1 and r < 0.45:
            return 'res', 1.0, K.wooden_house(rng, w, depth, rng.randint(2, 3))[0]
        shop = r < 0.75
        m = K.apartment(rng, w, depth, rng.randint(4, 7), shop=shop)[0]
        if shop and rng.random() < 0.22:
            return 'night', 1.2, m
        return ('shop' if shop and rng.random() < 0.4 else 'res'), 1.0, m
    if char == 'U':
        if r < 0.4:
            return 'res', 1.0, K.wooden_house(rng, w, depth, rng.randint(2, 3))[0]
        m = K.apartment(rng, w, depth, rng.randint(3, 6), shop=r < 0.65, roof='tile' if rng.random() < 0.75 else 'flat')[0]
        return 'res', 1.0, m
    if char == 'B':
        if r < 0.18:
            return 'bus', 1.5, K.office(rng, w, depth, rng.randint(5, 8))[0]
        shop = r < 0.7
        m = K.apartment(rng, w, depth, rng.randint(5, 8), shop=shop)[0]
        if shop and rng.random() < 0.15:
            return 'night', 1.1, m
        if rng.random() < 0.08:
            return 'hotel', 1.5, m
        return ('shop' if shop and rng.random() < 0.3 else 'res'), 1.0, m
    if char == 'S':
        if r < 0.3:
            return 'bus', 2.0, K.office(rng, w, depth, rng.randint(8, 14))[0]
        m = K.apartment(rng, w, depth, rng.randint(6, 9), shop=r < 0.7, roof='flat')[0]
        if rng.random() < 0.1:
            return 'hotel', 1.6, m
        return 'res', 1.0, m
    if r < 0.35:
        return 'res', 1.0, K.wooden_house(rng, w, depth, rng.randint(2, 3))[0]
    m = K.apartment(rng, w, depth, rng.randint(3, 5), shop=r < 0.8, roof='tile')[0]
    if rng.random() < 0.2:
        return 'hotel', 1.6, m
    return ('shop' if rng.random() < 0.4 else 'res'), 1.0, m


def place_block_buildings(pl, blk, specials=()):
    """Normal blok: dört kenarda sokağa bakan bina sıraları, ortada avlu ağaçları. specials: tesis yuvaları."""
    i0, j0, i1, j1, kind, d = blk
    rng = pl.rng
    bx0, bz0, bx1, bz1 = block_plot(blk)
    depth = rng.uniform(10.5, 12.5)
    rows = [('S', bx0, bx1, bz0), ('N', bx0, bx1, bz1), ('W', bz0 + depth, bz1 - depth, bx0), ('E', bz0 + depth, bz1 - depth, bx1)]
    rng.shuffle(rows)
    char = cell(i0, j0)
    pending = list(specials)
    for side, a0, a1, edge in rows:
        pos = a0
        while pos < a1 - 4.5:
            sp = None
            if pending and side in ('S', 'N') and a1 - pos >= pending[0]['width']:
                sp = pending.pop(0)
                w = sp['width']
            else:
                w = min(rng.uniform(7.0, 12.5), a1 - pos)
                if a1 - (pos + w) < 5.0:
                    w = a1 - pos
            center = pos + w / 2
            dep = sp['depth'] if sp else depth
            if side in ('S', 'N'):
                cx, cz = center, edge + (dep / 2 if side == 'S' else -dep / 2)
                door = (center, edge - 0.3 if side == 'S' else edge + 0.3)
            else:
                cz, cx = center, edge + (dep / 2 if side == 'W' else -dep / 2)
                door = (edge - 0.3 if side == 'W' else edge + 0.3, center)
            dirs = {'S': (0, -1), 'N': (0, 1), 'W': (-1, 0), 'E': (1, 0)}[side]
            rot = rot_front(*dirs)
            if sp:
                sp['make'](pl, d, cx, cz, rot, door, dirs)
            else:
                spot_kind, weight, bm = building_for(char, rng, w, depth, i0, j0)
                pl.put(bm, cx, cz, d, rot, CURB_H)
                pl.spot(spot_kind, d, door[0], door[1], weight)
            pos += w
    # avlu ağaçları
    inner_x, inner_z = (bx1 - bx0) - 2 * depth, (bz1 - bz0) - 2 * depth
    if inner_x > 5 and inner_z > 5:
        for k in range(rng.randint(1, 3)):
            pl.put(K.tree(rng, h=rng.uniform(5, 7.5)), rng.uniform(bx0 + depth + 2, bx1 - depth - 2), rng.uniform(bz0 + depth + 2, bz1 - depth - 2), d, 0, CURB_H)


def make_garage(pl, d, cx, cz, rot, door, dirs):
    pl.put(K.garage_building(pl.rng, 20.0, 14.0), cx, cz, d, rot, CURB_H)
    pl.facility('garage', d, door[0], door[1], math.degrees(math.atan2(dirs[1], dirs[0])))
    pl.landmark('market', d, cx, cz, 10, 'garage_' + DISTRICTS[d])


def make_fuel(electric):
    def mk(pl, d, cx, cz, rot, door, dirs):
        # istasyon gövdesi yerelde x ∈ [-7, 12]; ortala
        a = math.radians(rot)
        ox, oz = -2.5 * math.cos(a), 2.5 * math.sin(a)
        pl.put(K.fuel_station(pl.rng, electric), cx + ox, cz + oz, d, rot, CURB_H)
        pl.facility('charger' if electric else 'fuel', d, door[0], door[1], math.degrees(math.atan2(dirs[1], dirs[0])))
    return mk


def tower_block(pl, blk):
    i0, j0, i1, j1, kind, d = blk
    rng = pl.rng
    bx0, bz0, bx1, bz1 = block_plot(blk)
    cx, cz = (bx0 + bx1) / 2, (bz0 + bz1) / 2
    n = 2 if rng.random() < 0.45 else 1
    for k in range(n):
        ox = (k - (n - 1) / 2) * 17
        t = K.tower(rng, 13 if n == 2 else 16, 13 if n == 2 else 16, rng.randint(14, 30))[0]
        pl.put(t, cx + ox, cz, d, 0, CURB_H)
        pl.landmark('skyscraper', d, cx + ox, cz, 10, 'tower_%d_%d' % (i0, j0))
    for door in ((cx, bz0 - 0.3), (cx, bz1 + 0.3), (bx0 - 0.3, cz), (bx1 + 0.3, cz)):
        pl.spot('bus', d, door[0], door[1], 3.0)
    for (tx, tz) in ((bx0 + 3, bz0 + 3), (bx1 - 3, bz1 - 3), (bx0 + 3, bz1 - 3), (bx1 - 3, bz0 + 3)):
        pl.put(K.tree(rng), tx, tz, d, 0, CURB_H)


def park(pl, blk, key):
    i0, j0, i1, j1, kind, d = blk
    rng = pl.rng
    x0, z0, x1, z1 = block_plot(blk)
    m = pl.chunks.get('city', (x0 + x1) / 2, (z0 + z1) / 2, d)
    m.rect_xz(x0, z0, x1, z1, CURB_H + 0.02, rgb('8FB86A'), K.C('grass'), tile=(6, 6), uv_origin=(x0, z0))
    cx, cz = (x0 + x1) / 2, (z0 + z1) / 2
    m.rect_xz(cx - 1.4, z0, cx + 1.4, z1, CURB_H + 0.04, rgb('D8CFBF'), K.C('sand'), tile=(3, 3), uv_origin=(x0, z0))
    m.rect_xz(x0, cz - 1.4, x1, cz + 1.4, CURB_H + 0.04, rgb('D8CFBF'), K.C('sand'), tile=(3, 3), uv_origin=(x0, z0))
    m.cylinder(cx, CURB_H, cz, 3.2, 0.5, 14, rgb('BDB5A6'), K.C('stone'))
    m.cylinder(cx, CURB_H + 0.5, cz, 2.6, 0.02, 14, rgb('5FA7C9', 0.0), gloss=0.9)
    area = (x1 - x0) * (z1 - z0)
    for k in range(int(area / 110)):
        x, z = rng.uniform(x0 + 2, x1 - 2), rng.uniform(z0 + 2, z1 - 2)
        if abs(x - cx) < 3.5 or abs(z - cz) < 3.5:
            continue
        pl.put(K.tree(rng, h=rng.uniform(6, 10)) if rng.random() < 0.85 else K.cypress(rng), x, z, d, 0, CURB_H)
    for k in range(4):
        pl.put(K.bench(), cx + 2.6, z0 + 6 + k * (z1 - z0 - 12) / 3, d, rot_front(1, 0), CURB_H)
        pl.put(K.bench(), cx - 2.6, z0 + 6 + k * (z1 - z0 - 12) / 3, d, rot_front(-1, 0), CURB_H)
    pl.landmark('park', d, cx, cz, max(x1 - x0, z1 - z0) / 2, key)
    for door in ((cx, z0 - 0.3), (cx, z1 + 0.3), (x0 - 0.3, cz), (x1 + 0.3, cz)):
        pl.spot('tour', d, door[0], door[1], 0.8)


def water_dir(i0, j0, i1, j1):
    """Bloğun su tarafı (birim yön) — yoksa None."""
    for (dx, dz, test) in ((1, 0, lambda: all(not landx(i1 + 1, j) for j in range(j0, j1 + 1))),
                           (-1, 0, lambda: all(not landx(i0 - 1, j) for j in range(j0, j1 + 1))),
                           (0, 1, lambda: all(not landx(i, j1 + 1) for i in range(i0, i1 + 1))),
                           (0, -1, lambda: all(not landx(i, j0 - 1) for i in range(i0, i1 + 1)))):
        if test():
            return dx, dz
    return None


def landmark_block(pl, blk):
    i0, j0, i1, j1, kind, d = blk
    rng = pl.rng
    x0, z0, x1, z1 = block_plot(blk)
    cx, cz = (x0 + x1) / 2, (z0 + z1) / 2
    y = CURB_H

    def doors(kind_, weight, n=4):
        pts = [(cx, z0 - 0.3), (cx, z1 + 0.3), (x0 - 0.3, cz), (x1 + 0.3, cz)]
        for p in pts[:n]:
            pl.spot(kind_, d, p[0], p[1], weight)

    def plaza(col='D6CCBA', cellname='cobble'):
        pl.chunks.get('city', cx, cz, d).rect_xz(x0, z0, x1, z1, CURB_H + 0.015, rgb(col), K.C(cellname), tile=(3, 3), uv_origin=(x0, z0))

    if kind in ('moda_park', 'uskudar_park', 'sisli_park'):
        park(pl, blk, kind)
        if kind == 'moda_park':
            pl.put(K.taxi_stand(), x1 - 3, z1 - 2, d, rot_front(0, 1), y)
            pl.facility('stand', d, x1 - 3, z1 + 0.3)
        return
    if kind in ('mosque_kadikoy', 'mosque_uskudar_shore', 'mosque_camlica', 'blue_mosque'):
        big = kind in ('mosque_camlica', 'blue_mosque')
        plaza('DED6C6', 'pavers')
        size = min(x1 - x0, z1 - z0) * (0.5 if big else 0.62)
        mins = 6 if kind == 'blue_mosque' else (4 if big else 2)
        col = 'DCE2E8' if kind == 'blue_mosque' else None
        pl.put(K.mosque(rng, size, mins, big=big, color=col), cx, cz, d, 0, y)
        for k in range(6):
            pl.put(K.cypress(rng), x0 + 2.0, z0 + 3 + k * (z1 - z0 - 6) / 5, d, 0, y)
            pl.put(K.cypress(rng), x1 - 2.0, z0 + 3 + k * (z1 - z0 - 6) / 5, d, 0, y)
        pl.landmark('mosque', d, cx, cz, size, kind)
        doors('tour', 2.5 if big else 1.5)
        return
    if kind == 'hagia':
        plaza('DED6C6', 'pavers')
        pl.put(K.mosque(rng, min(x1 - x0, z1 - z0) * 0.62, 4, big=False, color='E6B9A0'), cx, cz, d, 0, y)
        pl.landmark('mosque', d, cx, cz, 25, 'hagia')
        doors('tour', 3.0)
        return
    if kind == 'church':
        plaza('DED6C6', 'pavers')
        pl.put(K.church(rng, 16), cx, cz, d, 0, y)
        pl.landmark('church', d, cx, cz, 18, 'church_kadikoy')
        for (tx, tz) in ((x0 + 3, z0 + 3), (x1 - 3, z0 + 3), (x0 + 3, z1 - 3), (x1 - 3, z1 - 3)):
            pl.put(K.cypress(rng), tx, tz, d, 0, y)
        doors('tour', 1.5, 2)
        return
    if kind in ('kadikoy_pier', 'pier_besiktas', 'fatih_pier', 'uskudar_pier'):
        wd = water_dir(i0, j0, i1, j1) or (1, 0)
        plaza('D9CFBD', 'cobble')
        # iskele binası suyun üstünde, kordonun hemen ötesinde; iskele platformu denize uzanır
        pw, pdp = 24.0, 11.0
        edge = (cx + wd[0] * (B / 2), cz + wd[1] * (B / 2))
        bx_, bz_ = edge[0] + wd[0] * (SIDEWALK_OUTER + pdp / 2 + 0.6), edge[1] + wd[1] * (SIDEWALK_OUTER + pdp / 2 + 0.6)
        rot = math.degrees(math.atan2(wd[0], wd[1]))   # yerel +z denize
        base = Mesh()
        base.box(0, (WATER_Y - 0.6 + CURB_H) / 2, 0, pw + 1.0, CURB_H - (WATER_Y - 0.6), pdp + 1.0, rgb('A89F8E'), K.C('quay'), tile=(4, 2), top=rgb('B7AE9E'))
        base.box(0, (WATER_Y - 0.6 + CURB_H) / 2, -(pdp / 2 + 0.3), 4.0, CURB_H - (WATER_Y - 0.6), 1.6, rgb('A89F8E'), K.C('quay'), tile=(4, 2), top=rgb('C9C3B8'))
        pl.put(base, bx_, bz_, d, rot, 0.0)
        pl.put(K.pier(rng, pw, pdp), bx_, bz_, d, rot, CURB_H)
        dock = (bx_ + wd[0] * (pdp / 2 + 14), bz_ + wd[1] * (pdp / 2 + 14))
        pl.piers[kind] = (dock, wd)
        pl.landmark('pier', d, bx_, bz_, 16, kind)
        st = (cx - wd[0] * 8 + wd[1] * 12, cz - wd[1] * 8 - wd[0] * 12)
        pl.put(K.taxi_stand(), st[0], st[1], d, rot_front(-wd[0], -wd[1]), y)
        for k in range(5):
            pl.put(K.tree(rng, 6.5), cx - wd[1] * (k - 2) * 7 - wd[0] * 14, cz + wd[0] * (k - 2) * 7 - wd[1] * 14, d, 0, y)
        doors('transit', 2.5)
        nr = pl.nearest_road(st[0], st[1], 30.0)
        if nr:
            pl.facility('stand', d, st[0], st[1], 0.0, 30.0)
        return
    if kind == 'kadikoy_square':
        plaza('D9CFBD', 'cobble')
        pl.put(K.bull_statue(), cx, cz, d, 0, y)
        for k in range(10):
            a = 2 * math.pi * k / 10
            pl.put(K.tree(rng, 7), cx + math.cos(a) * 13, cz + math.sin(a) * 13, d, 0, y)
        pl.landmark('market', d, cx, cz, 18, 'boga')
        doors('night', 1.6)
        pl.put(K.taxi_stand(), x0 + 3, cz, d, rot_front(-1, 0), y)
        pl.facility('stand', d, x0 - 0.3, cz)
        return
    if kind == 'kadikoy_market':
        plaza('C8BBA6', 'cobble')
        n = int((x1 - x0) / 9)
        for zz, side in ((z0 + 6, (0, -1)), (z1 - 6, (0, 1))):
            for k in range(n):
                bm = K.apartment(rng, 8.6, 11, 2, shop=True, roof='tile')[0]
                pl.put(bm, x0 + 4.5 + k * (x1 - x0 - 9) / max(1, n - 1), zz, d, rot_front(*side), y)
        pl.landmark('market', d, cx, cz, 30, 'carsi')
        doors('shop', 2.5)
        return
    if kind == 'hospital':
        bm = K.office(rng, (x1 - x0) * 0.7, (z1 - z0) * 0.45, 6)[0]
        pl.put(bm, cx, cz, d, 0, y)
        sign = Mesh()
        sign.box(0, 0, 0, 6, 6, 0.4, rgb('FFFFFF', 0.5))
        sign.box(0, 0, -0.25, 4.6, 1.3, 0.1, rgb('E53935', 0.9))
        sign.box(0, 0, -0.25, 1.3, 4.6, 0.1, rgb('E53935', 0.9))
        pl.put(sign, cx, cz - (z1 - z0) * 0.225 - 0.2, d, 0, 4 + 5 * 3 + 3.5)
        doors('hospital', 3.0)
        pl.landmark('market', d, cx, cz, 20, 'hastane')
        return
    if kind == 'palace':
        wd = water_dir(i0, j0, i1, j1) or (1, 0)
        L = (z1 - z0) - 4 if wd[0] != 0 else (x1 - x0) - 4
        rot = rot_front(-wd[0], -wd[1]) + 180.0   # ön yüz denize
        pl.put(K.palace(rng, length=L, depth=min(18.0, (x1 - x0) * 0.45)), cx + wd[0] * 6, cz + wd[1] * 6, d, rot, y)
        pl.landmark('palace', d, cx, cz, 40, 'palace')
        for k in range(5):
            pl.put(K.tree(rng), cx - wd[0] * 16 + wd[1] * (k - 2) * 12, cz - wd[1] * 16 + wd[0] * (k - 2) * 12, d, 0, y)
        doors('tour', 3.0)
        return
    if kind == 'stadium':
        pl.put(K.stadium(min(x1 - x0, z1 - z0) * 0.95), cx, cz, d, 0, y)
        pl.landmark('stadium', d, cx, cz, 45, 'stadium')
        doors('tour', 2.0)
        pl.facility('stand', d, cx, z0 - 0.3)
        return
    if kind == 'galata_tower':
        plaza('D9CFBD', 'cobble')
        pl.put(K.galata_tower(), cx, cz, d, 0, y)
        pl.landmark('tower', d, cx, cz, 12, 'galata')
        for (ox, oz, sd) in ((-12.5, -12.5, (0, -1)), (12.5, -12.5, (0, -1)), (-12.5, 12.5, (0, 1)), (12.5, 12.5, (0, 1))):
            pl.put(K.apartment(rng, 9, 9, rng.randint(3, 4), shop=True, roof='tile')[0], cx + ox, cz + oz, d, rot_front(*sd), y)
        doors('tour', 2.5)
        return
    if kind == 'mall':
        w, dd = (x1 - x0) * 0.86, (z1 - z0) * 0.7
        m = Mesh()
        m.box(0, 7, 0, w, 14, dd, rgb('E9E7E2'), K.C('glass'), tile=(5, 5), top=K.ROOF_FLAT, top_cell=K.C('roof_flat'), gloss=0.6)
        m.box(0, 15, -dd / 2 - 0.3, w * 0.4, 2.4, 0.4, rgb('FF6F00', 0.9))
        pl.put(m, cx, cz, d, 0, y)
        pl.landmark('market', d, cx, cz, 30, 'avm')
        doors('shop', 3.0)
        pl.facility('stand', d, cx, z0 - 0.3)
        return
    if kind == 'bazaar':
        pl.put(K.bazaar(rng, (x1 - x0) * 0.9, (z1 - z0) * 0.8), cx, cz, d, 0, y)
        pl.landmark('bazaar', d, cx, cz, 30, 'kapalicarsi')
        doors('tour', 3.0)
        return
    place_block_buildings(pl, blk)


def collect_blocks():
    done, blocks = set(), []
    for j in range(NJ):
        for i in range(NI):
            if not land(i, j) or (i, j) in done:
                continue
            s = super_of(i, j)
            if s:
                i0, j0, i1, j1, kind = s
            else:
                i0, j0, i1, j1, kind = i, j, i, j, ('tower' if (i, j) in TOWER_BLOCKS else None)
            for a in range(i0, i1 + 1):
                for b in range(j0, j1 + 1):
                    done.add((a, b))
            blocks.append((i0, j0, i1, j1, kind, district_of(i0, j0)))
    return blocks


def choose_facility_blocks(blocks):
    """İlçe başına garaj (merkeze yakın), benzin ve şarj istasyonu (farklı bloklarda)."""
    out = {}
    for d in range(len(DISTRICTS)):
        cand = [b for b in blocks if b[5] == d and b[4] is None]
        if not cand:
            continue
        ccx = sum((b[0] + 0.5) for b in cand) / len(cand)
        ccz = sum((b[1] + 0.5) for b in cand) / len(cand)
        cand.sort(key=lambda b: (b[0] + 0.5 - ccx) ** 2 + (b[1] + 0.5 - ccz) ** 2)
        g = cand[0]
        out.setdefault(g[:4], []).append({'kind': 'garage', 'width': 20.0, 'depth': 14.0, 'make': make_garage})
        far = [b for b in cand[1:] if abs(b[0] - g[0]) + abs(b[1] - g[1]) >= 2]
        if far:
            f = far[len(far) // 3]
            out.setdefault(f[:4], []).append({'kind': 'fuel', 'width': 21.0, 'depth': 12.0, 'make': make_fuel(False)})
            far2 = [b for b in far if abs(b[0] - f[0]) + abs(b[1] - f[1]) >= 2]
            if far2:
                c = far2[(2 * len(far2)) // 3]
                out.setdefault(c[:4], []).append({'kind': 'charger', 'width': 21.0, 'depth': 12.0, 'make': make_fuel(True)})
    return out


# ------------------------------------------------------------------ sokak eşyası
def build_street_props(pl, deg):
    net, rng = pl.net, pl.rng
    lamp = K.street_lamp()
    for ri, r in enumerate(net.roads):
        if r['flags'] & (F_BRIDGE | F_NOPED):
            continue
        ux, uz, L = road_dir(net, r)
        pa = r['pts'][0]
        rx, rz = uz, -ux
        ta = JUNCTION_TRIM + 2.5 if deg[r['a']] >= 3 else 2.0
        tb = JUNCTION_TRIM + 2.5 if deg[r['b']] >= 3 else 2.0
        avenue = bool(r['flags'] & F_AVENUE)
        for side in (0, 1):
            sg = 1 if side == 0 else -1
            probe = (pa[0] + ux * L / 2 + rx * sg * 5.0, pa[1] + uz * L / 2 + rz * sg * 5.0)
            water_side = pl.cls_at(probe[0] + rx * sg * 4.0, probe[1] + rz * sg * 4.0) in (C_WATER, C_NONE)
            P = lambda s, o: (pa[0] + ux * s + rx * sg * o, pa[1] + uz * s + rz * sg * o)
            d = r['district']
            # otobüs durağı (caddelerde, kara tarafında)
            bus_s = None
            if avenue and not water_side and L > 40 and (ri + side) % 2 == 0:
                bus_s = L / 2
                p = P(bus_s, 5.45)
                pl.put(K.bus_stop(), p[0], p[1], d, rot_front(-rx * sg, -rz * sg), CURB_H)
                pl.reserve(p[0], p[1], 3.0)
                pl.facility('busstop', d, *P(bus_s, 5.0), max_d=8.0)
            if water_side:
                # kordon: lamba + bank, denize bakar
                s = ta + 2
                k = 0
                while s < L - tb - 2:
                    p = P(s, 5.95)
                    if pl.cls_at(*p) == C_WALK and pl.free(p[0], p[1], 1.0):
                        if k % 2 == 0:
                            pl.put(lamp, p[0], p[1], d, rot_for(-rx * sg, -rz * sg), CURB_H)
                            hd = P(s, 5.95 - 1.05)
                            pl.lamps.append((hd[0], CURB_H + 6.0, hd[1], d, 1))
                        else:
                            pb = P(s, 5.45)
                            pl.put(K.bench(), pb[0], pb[1], d, rot_front(rx * sg, rz * sg), CURB_H)
                    s += 11.0
                    k += 1
                continue
            s = ta + 1.0
            k = 0
            while s < L - tb:
                if bus_s is not None and abs(s - bus_s) < 5.0:
                    s += 4.0
                    continue
                if k % 2 == 0:
                    p = P(s, 3.95)
                    if pl.free(p[0], p[1], 0.8):
                        pl.put(lamp, p[0], p[1], d, rot_for(-rx * sg, -rz * sg), CURB_H)
                        hd = P(s, 3.95 - 1.05)
                        pl.lamps.append((hd[0], CURB_H + 6.0, hd[1], d, 0))
                elif avenue or rng.random() < 0.35:
                    p = P(s, 4.4)
                    if pl.free(p[0], p[1], 0.8):
                        pl.put(K.tree(rng, h=rng.uniform(5.5, 7.5)), p[0], p[1], d, rng.uniform(0, 360), CURB_H)
                s += 12.5 if avenue else 14.0
                k += 1


def build_signals(pl, deg):
    net = pl.net
    pole = K.signal_pole(3.0)
    for n in range(len(net.pos)):
        if not net.nflags[n] & N_SIGNAL:
            continue
        for ri, r in enumerate(net.roads):
            if r['a'] != n and r['b'] != n:
                continue
            if r['flags'] & F_BRIDGE:
                continue
            ux, uz, L = road_dir(net, r)
            pa = r['pts'][0]
            rx, rz = uz, -ux
            if r['a'] == n:
                s, sg, face = JUNCTION_TRIM + 0.6, -1, (ux, uz)      # gelen trafik B→A, sağı = A→B'nin solu
            else:
                s, sg, face = L - JUNCTION_TRIM - 0.6, 1, (-ux, -uz)
            px, pz = pa[0] + ux * s + rx * sg * (ROAD_HALF + 0.55), pa[1] + uz * s + rz * sg * (ROAD_HALF + 0.55)
            arm = (-rx * sg, -rz * sg)
            pl.put(pole, px, pz, r['district'], rot_for(*arm), CURB_H)
            pl.reserve(px, pz, 1.2)
            hx, hz = px + arm[0] * 2.8, pz + arm[1] * 2.8
            pl.signals.append((n, ri, hx, CURB_H + 4.7, hz, face[0], face[1]))


def build_kiz_kulesi(pl):
    x, z = KIZ_KULESI
    pl.put(K.kiz_kulesi(), x, z, 1, 0, WATER_Y + 0.2)
    pl.landmark('tower', 1, x, z, 12, 'kiz_kulesi')
    pl.lamps.append((x, 14.0, z, 1, 3))


def build_outskirts(pl):
    """Harita dışındaki halkalarda süs sokakları boyunca bina sıraları (yolcu noktası yok; sis içinde kaybolur)."""
    rng = pl.rng
    for j in range(-RING, NJ + RING):
        for i in range(-RING, NI + RING):
            if inmap(i, j) or not landx(i, j):
                continue
            ring = max(-i, i - NI + 1, -j, j - NJ + 1)
            d = district_of(i, j)
            char = cell(min(max(i, 0), NI - 1), min(max(j, 0), NJ - 1))
            x0, z0, x1, z1 = i * B, j * B, (i + 1) * B, (j + 1) * B
            # yol olan kenarlarda kaldırım payı, kıyıda bina suya yaslanır
            bx0 = x0 + (SIDEWALK_OUTER if landx(i - 1, j) else 1.0)
            bx1 = x1 - (SIDEWALK_OUTER if landx(i + 1, j) else 1.0)
            bz0 = z0 + (SIDEWALK_OUTER if landx(i, j - 1) else 1.0)
            bz1 = z1 - (SIDEWALK_OUTER if landx(i, j + 1) else 1.0)
            depth = rng.uniform(10.0, 12.0)
            rows = [('S', bx0, bx1, bz0), ('N', bx0, bx1, bz1), ('W', bz0 + depth, bz1 - depth, bx0), ('E', bz0 + depth, bz1 - depth, bx1)]
            keep = 1.0 if ring == 1 else 0.7
            for side, a0, a1, edge in rows:
                pos = a0
                while pos < a1 - 4.5:
                    w = min(rng.uniform(8.0, 13.0), a1 - pos)
                    if a1 - (pos + w) < 5.0:
                        w = a1 - pos
                    if rng.random() < keep:
                        center = pos + w / 2
                        if side in ('S', 'N'):
                            cx, cz = center, edge + (depth / 2 if side == 'S' else -depth / 2)
                        else:
                            cz, cx = center, edge + (depth / 2 if side == 'W' else -depth / 2)
                        dirs = {'S': (0, -1), 'N': (0, 1), 'W': (-1, 0), 'E': (1, 0)}[side]
                        if char in ('K', 'U', 'F') and rng.random() < 0.3:
                            m = K.wooden_house(rng, w, depth, rng.randint(2, 3))[0]
                        else:
                            floors = max(2, rng.randint(3, 7) - (ring - 1))
                            if char == 'S':
                                floors += 2
                            m = K.apartment(rng, w, depth, floors, shop=rng.random() < 0.3, roof='tile' if rng.random() < 0.6 else 'flat')[0]
                        pl.put(m, cx, cz, d, rot_front(*dirs), CURB_H)
                    pos += w
            if rng.random() < 0.6:
                pl.put(K.tree(rng), (bx0 + bx1) / 2 + rng.uniform(-4, 4), (bz0 + bz1) / 2 + rng.uniform(-4, 4), d, 0, CURB_H)


# ------------------------------------------------------------------ vapur rotaları
def ferry_routes(pl, dist, gx, gz):
    import heapq
    step = 8.0
    xs_ = np.arange(-2 * B, (NI + 2) * B, step)
    zs_ = np.arange(-2 * B, (NJ + 2) * B, step)

    def dsample(x, z):
        a = min(max(int(round((x - gx[0]) / (gx[1] - gx[0]))), 0), len(gx) - 1)
        b = min(max(int(round((z - gz[0]) / (gz[1] - gz[0]))), 0), len(gz) - 1)
        return dist[b, a]
    ok = np.zeros((len(zs_), len(xs_)), bool)
    for b, z in enumerate(zs_):
        for a, x in enumerate(xs_):
            ok[b, a] = dsample(x, z) > 11.0

    def nearest_ok(p):
        a = int(round((p[0] - xs_[0]) / step)); b = int(round((p[1] - zs_[0]) / step))
        best, bd = None, 1e9
        for db in range(-4, 5):
            for da in range(-4, 5):
                aa, bb = a + da, b + db
                if 0 <= aa < len(xs_) and 0 <= bb < len(zs_) and ok[bb, aa]:
                    dd = da * da + db * db
                    if dd < bd:
                        best, bd = (aa, bb), dd
        return best

    def los(p, q):
        n = int(math.hypot(q[0] - p[0], q[1] - p[1]) / 3) + 1
        for k in range(n + 1):
            t = k / n
            if dsample(p[0] + (q[0] - p[0]) * t, p[1] + (q[1] - p[1]) * t) <= 9.0:
                return False
        return True

    routes = []
    for ka, kb in FERRIES:
        if ka not in pl.piers or kb not in pl.piers:
            continue
        (pa, wa), (pb, wb) = pl.piers[ka], pl.piers[kb]
        s, g = nearest_ok(pa), nearest_ok(pb)
        if s is None or g is None:
            print('vapur: iskele suya erişemiyor', ka, kb)
            continue
        openq = [(0.0, s)]
        came = {s: None}
        cost = {s: 0.0}
        while openq:
            _, cur = heapq.heappop(openq)
            if cur == g:
                break
            for da, db in ((1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1)):
                nb = (cur[0] + da, cur[1] + db)
                if not (0 <= nb[0] < len(xs_) and 0 <= nb[1] < len(zs_)) or not ok[nb[1], nb[0]]:
                    continue
                nc = cost[cur] + math.hypot(da, db)
                if nc < cost.get(nb, 1e18):
                    cost[nb] = nc
                    came[nb] = cur
                    heapq.heappush(openq, (nc + math.hypot(g[0] - nb[0], g[1] - nb[1]), nb))
        if g not in came:
            print('vapur: yol bulunamadı', ka, kb)
            continue
        path, cur = [], g
        while cur is not None:
            path.append((float(xs_[cur[0]]), float(zs_[cur[1]])))
            cur = came[cur]
        path.reverse()
        pts = [tuple(pa)] + path + [tuple(pb)]
        # görüş hattıyla sadeleştir
        simp = [pts[0]]
        k = 0
        while k < len(pts) - 1:
            j = len(pts) - 1
            while j > k + 1 and not los(pts[k], pts[j]):
                j -= 1
            simp.append(pts[j])
            k = j
        routes.append(simp)
    return routes


# ------------------------------------------------------------------ dışa aktarma (TXC1)
def wstr(s):
    b = s.encode('utf-8')
    return struct.pack('<H', len(b)) + b


def district_rects():
    out = []
    for d in range(len(DISTRICTS)):
        rects, cells_ = [], []
        for j in range(NJ):
            i = 0
            while i < NI:
                if land(i, j) and district_of(i, j) == d:
                    i2 = i
                    while i2 + 1 < NI and land(i2 + 1, j) and district_of(i2 + 1, j) == d:
                        i2 += 1
                    rects.append((i * B, j * B, (i2 + 1) * B, (j + 1) * B))
                    for k in range(i, i2 + 1):
                        cells_.append(((k + 0.5) * B, (j + 0.5) * B))
                    i = i2 + 1
                else:
                    i += 1
        c = np.mean(np.array(cells_), axis=0) if cells_ else (0.0, 0.0)
        out.append((DISTRICTS[d], (float(c[0]), float(c[1])), rects))
    return out


def pack_map(net, airport_exits, pl, ferries):
    out = bytearray()
    out += wstr('istanbul')
    out += struct.pack('<4f', -0.5 * B, -0.5 * B, (NI + 0.5) * B, (NJ + 0.5) * B)
    drs = district_rects()
    out += struct.pack('<B', len(drs))
    for key, c, rects in drs:
        out += wstr(key) + struct.pack('<2f', *c) + struct.pack('<H', len(rects))
        for r in rects:
            out += struct.pack('<4f', *r)
    out += struct.pack('<i', len(net.pos))
    for k, p in enumerate(net.pos):
        out += struct.pack('<2fBB', p[0], p[1], net.ndist[k], net.nflags[k])
    out += struct.pack('<i', len(net.roads))
    for r in net.roads:
        out += struct.pack('<iiBBf', r['a'], r['b'], r['district'], r['flags'], r['speed'])
        out += struct.pack('<H', len(r['pts']))
        for p in r['pts']:
            out += struct.pack('<2f', *p)
    out += struct.pack('<i', len(pl.spots))
    for (k, d, ri, side, s, x, z, w) in pl.spots:
        out += struct.pack('<BBiBf2ff', k, d, ri, side, s, x, z, w)
    out += struct.pack('<i', len(pl.facilities))
    for (k, d, ri, side, s, x, z, h) in pl.facilities:
        out += struct.pack('<BBiBf2ff', k, d, ri, side, s, x, z, h)
    out += struct.pack('<i', len(pl.landmarks))
    for (k, d, x, z, rad, key) in pl.landmarks:
        out += struct.pack('<BB2ff', k, d, x, z, rad) + wstr(key)
    out += struct.pack('<i', len(ferries))
    for pts in ferries:
        out += struct.pack('<H', len(pts))
        for p in pts:
            out += struct.pack('<2f', *p)
    out += struct.pack('<i', len(airport_exits))
    for node, key in airport_exits:
        out += struct.pack('<i', node) + wstr(key)
    return bytes(out)


def wrap_uv(U0, I, n):
    """Doku tekrar ettiği için her bağlı parçanın UV0'ını tam sayı kadar kaydır → float16 hassasiyeti yeter."""
    from scipy.sparse import coo_matrix
    from scipy.sparse.csgraph import connected_components
    if len(I) == 0:
        return U0
    rows = np.concatenate([I[:, 0], I[:, 1]])
    cols = np.concatenate([I[:, 1], I[:, 2]])
    g = coo_matrix((np.ones(len(rows), np.int8), (rows, cols)), shape=(n, n))
    nc, lab = connected_components(g, directed=False)
    mins = np.full((nc, 2), np.inf)
    np.minimum.at(mins, lab, U0)
    off = np.floor(mins)
    off[~np.isfinite(off)] = 0
    return U0 - off[lab]


def pack_meshes(chunks):
    white = AT.CELLS['white']
    entries = []
    for (layer, tk), lst in sorted(chunks.parts.items(), key=lambda kv: (kv[0][0], kv[0][1])):
        for k, m in enumerate(lst):
            if m.n == 0 or not m.I:
                continue
            P, N, C, U0, U1, I = m.arrays()
            U0 = U0.astype(np.float64)
            U1 = U1.copy()
            notex = U1[:, 0] < 0
            U1[notex, 0], U1[notex, 1] = white[0], white[1]
            U0[notex] = 0.5
            U0 = wrap_uv(U0, I, len(P))
            if np.abs(U0).max() > 2000:
                print('UYARI: büyük uv', layer, tk, np.abs(U0).max())
            bmin = P.min(axis=0) - 0.01
            bmax = P.max(axis=0) + 0.01
            q = np.round((P - bmin) / (bmax - bmin) * 65535).astype(np.uint16)
            nn = np.clip(np.round(N * 127), -127, 127).astype(np.int8)
            nn = np.concatenate([nn, np.zeros((len(nn), 1), np.int8)], 1)
            cc = np.clip(np.round(C * 255), 0, 255).astype(np.uint8)
            uv0 = U0.astype(np.float16)
            uv1 = np.stack([U1[:, 0], U1[:, 1], U1[:, 2], np.clip(U1[:, 3] * 255, 0, 255)], 1).round().astype(np.uint8)
            name = '%s_%d_%d_%d' % (layer, tk[0], tk[1], k)
            b = bytearray()
            b += wstr(name) + struct.pack('<B', 0 if layer == 'city' else 1)
            b += struct.pack('<3f3f', *bmin, *bmax)
            b += struct.pack('<ii', len(P), len(I))
            b += q.tobytes() + nn.tobytes() + cc.tobytes() + uv0.tobytes() + uv1.tobytes()
            b += I.astype(np.uint16).tobytes()
            entries.append((bytes(b), len(I)))
    out = bytearray(struct.pack('<i', len(entries)))
    for b, _ in entries:
        out += b
    return bytes(out), sum(t for _, t in entries), len(entries)


def pack_lamps(lamps):
    out = bytearray(struct.pack('<i', len(lamps)))
    for (x, y, z, d, kind) in lamps:
        out += struct.pack('<3fBB', x, y, z, d, kind)
    return bytes(out)


def pack_signals(sig):
    out = bytearray(struct.pack('<i', len(sig)))
    for (n, ri, x, y, z, fx, fz) in sig:
        out += struct.pack('<ii3f2f', n, ri, x, y, z, fx, fz)
    return bytes(out)


def pack_bridges(br):
    out = bytearray(struct.pack('<i', len(br)))
    for (ri, s0, s1, peak) in br:
        out += struct.pack('<i4f', ri, s0, s1, peak, 0.8 if peak > 5 else 1.0)
    return bytes(out)


def write_txc1(path, sections):
    head = bytearray(b'TXC1' + struct.pack('<ii', 1, len(sections)))
    table_size = len(sections) * 12
    off = len(head) + table_size
    table, body = bytearray(), bytearray()
    for tag, data in sections:
        table += tag.encode('ascii') + struct.pack('<ii', off + len(body), len(data))
        body += data
    with open(path, 'wb') as f:
        f.write(bytes(head) + bytes(table) + bytes(body))


# ------------------------------------------------------------------ ana akış
def build(seed=7):
    rng = random.Random(seed)
    net, airport_exits, deg = build_network()
    # köprü uçlarındaki kavşaklar ışıksız (direk köprüye düşmesin)
    for r in net.roads:
        if r['flags'] & F_BRIDGE:
            for n in (r['a'], r['b']):
                net.nflags[n] &= ~N_SIGNAL
    chunks = Chunks()
    xs, zs, cls = build_ground(net, chunks)

    def cls_at(x, z):
        a = int(np.clip(np.searchsorted(xs, x, side='right') - 1, 0, len(xs) - 2))
        b = int(np.clip(np.searchsorted(zs, z, side='right') - 1, 0, len(zs) - 2))
        return cls[b, a]

    pl = Placer(net, chunks, rng, cls_at)
    build_markings(net, chunks, deg)
    bridges = []
    build_bridges(net, chunks, pl.lamps, bridges)
    for r in net.roads:
        if r['flags'] & F_BRIDGE:
            ux, uz, L = road_dir(net, r)
            pl.landmark('bridge', r['district'], r['pts'][0][0] + ux * L / 2, r['pts'][0][1] + uz * L / 2, L / 2, r['key'] or 'bridge')
    build_signals(pl, deg)
    blocks = collect_blocks()
    specials = choose_facility_blocks(blocks)
    for blk in blocks:
        if blk[4] == 'tower':
            tower_block(pl, blk)
        elif blk[4] is not None:
            landmark_block(pl, blk)
        else:
            place_block_buildings(pl, blk, specials.get(blk[:4], ()))
    build_street_props(pl, deg)
    build_kiz_kulesi(pl)
    build_outskirts(pl)
    dist, gx, gz = build_water(chunks, xs, zs, cls)
    ferries = ferry_routes(pl, dist, gx, gz)
    return net, airport_exits, deg, chunks, pl, ferries, bridges


def main():
    preview_only = '--preview' in sys.argv
    net, airport_exits, deg, chunks, pl, ferries, bridges = build()
    kinds = {}
    for f in pl.facilities:
        kinds[f[0]] = kinds.get(f[0], 0) + 1
    print('düğüm %d, yol %d, nokta %d, tesis %s, anıt %d, lamba %d, ışık %d, vapur hattı %d' % (
        len(net.pos), len(net.roads), len(pl.spots), kinds, len(pl.landmarks), len(pl.lamps), len(pl.signals), len(ferries)))
    for d in range(len(DISTRICTS)):
        need = [FAC_KIND['garage']]
        have = [f[0] for f in pl.facilities if f[1] == d]
        for k in need:
            if k not in have:
                raise SystemExit('İlçe %s için garaj yok' % DISTRICTS[d])
    msh, tris, nmesh = pack_meshes(chunks)
    print('ağ parçası %d, üçgen %d' % (nmesh, tris))
    if not preview_only:
        os.makedirs(os.path.join(RES, 'Meshes'), exist_ok=True)
        os.makedirs(os.path.join(RES, 'Textures'), exist_ok=True)
        path = os.path.join(RES, 'Meshes', 'city_istanbul.bytes')
        write_txc1(path, [('MAP0', pack_map(net, airport_exits, pl, ferries)), ('MSH0', msh), ('LMP0', pack_lamps(pl.lamps)),
                          ('SIG0', pack_signals(pl.signals)), ('BRG0', pack_bridges(bridges))])
        print('yazıldı', path, os.path.getsize(path) // 1024, 'KB')
        AT.save(os.path.join(RES, 'Textures', 'city_atlas.png'))
    if preview_only or '--png' in sys.argv:
        render_previews(chunks, ferries)


def render_previews(chunks, ferries):
    import preview
    A = AT.build()
    parts = []
    for (layer, tk), lst in chunks.parts.items():
        for m in lst:
            if m.n == 0:
                continue
            P, N, C, U0, U1, I = m.arrays()
            if layer == 'water':
                depth = C[:, 0:1]
                C = np.concatenate([0.30 - depth * 0.18, 0.55 - depth * 0.25, 0.68 - depth * 0.2, np.zeros((len(C), 1))], 1).astype(np.float32)
                C[:, :3] = np.clip(C[:, :3], 0, 1) ** 0.6
                U1 = np.full((len(P), 4), -1, np.float32)
            parts.append((P, N, C, U0, U1, I))
    out = os.path.join(HERE, 'out')
    cx, cz = NI * B / 2, NJ * B / 2
    preview.render(parts, (cx - 60, 900, cz - 520), (cx, 0, cz + 40), os.path.join(out, 'city_overview.png'), 1280, 1100, fov=40, atlas=A, ss=1)
    preview.render(parts, (12.5 * B - 120, 95, 2.2 * B - 140), (12.5 * B, 0, 3.2 * B), os.path.join(out, 'city_kadikoy.png'), 1280, 720, fov=40, atlas=A)
    preview.render(parts, (7.5 * B - 170, 120, 8.2 * B - 160), (7.5 * B, 6, 9 * B), os.path.join(out, 'city_bridge.png'), 1280, 720, fov=40, atlas=A)
    preview.render(parts, (2.5 * B - 120, 110, 1.2 * B - 150), (2.2 * B, 5, 2.2 * B), os.path.join(out, 'city_fatih.png'), 1280, 720, fov=40, atlas=A)
    print('önizlemeler:', out)


if __name__ == '__main__':
    main()
