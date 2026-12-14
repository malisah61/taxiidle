"""Stilize İstanbul haritası üretici → Resources/TaxiEmpire/Meshes/city_istanbul.bytes (TXC1) + city_atlas.png

Harita kurgusaldır ve stilizedir (gerçek coğrafyayı birebir yansıtmaz). Izgara blok aralığı 48 m; yollar blok
kenarlarında, iki şeritli (sağdan trafik). İlçe sırası cities.json ile aynı olmalı (C# tarafı denetler).

Ölçü sabitleri C# CityMap ile aynı:
  LANE_OFFSET 1.75, ROAD_HALF 3.6, PED_OFFSET 5.1, SIDEWALK_OUTER 6.6, JUNCTION_TRIM 7.5, CROSSWALK_DIST 5.4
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

B = 48.0
ROAD_HALF = 3.6
SIDEWALK_OUTER = 6.6
PED_OFFSET = 5.1
JUNCTION_TRIM = 7.5
CROSSWALK_DIST = 5.4
CURB_H = 0.15
WATER_Y = -0.9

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


def cell(i, j):
    if i < 0 or j < 0 or i >= NI or j >= NJ:
        return None
    return LAYOUT[NJ - 1 - j][i]


def land(i, j):
    c = cell(i, j)
    return c is not None and c != '~'


def district_of(i, j):
    c = cell(i, j)
    return DCHAR.get(c, -1)


# Birleşik bloklar (iç yolları kaldırılır): (i0, j0, i1, j1, tür)
SUPER = [
    (13, 0, 14, 0, 'moda_park'),
    (9, 5, 9, 5, 'kadikoy_pier'),
    (12, 3, 12, 3, 'kadikoy_square'),
    (10, 2, 11, 2, 'kadikoy_market'),
    (13, 4, 13, 4, 'church'),
    (11, 4, 11, 4, 'mosque_kadikoy'),
    (14, 2, 15, 3, 'hospital'),
    (9, 9, 9, 10, 'mosque_uskudar_shore'),
    (12, 10, 13, 11, 'mosque_camlica'),
    (10, 7, 11, 7, 'uskudar_park'),
    (4, 6, 4, 6, 'pier_besiktas'),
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

AVENUE_X = {12: True, 3: True}      # dikey cadde çizgileri (x = i*B)
AVENUE_Z = {3: True, 7: True, 11: True}


def super_of(i, j):
    for s in SUPER:
        if s[0] <= i <= s[2] and s[1] <= j <= s[3]:
            return s
    return None


# ------------------------------------------------------------------ yol ağı
class Net:
    def __init__(self):
        self.nodes = {}       # (gi, gj) veya ad → indeks
        self.pos = []
        self.ndist = []
        self.nflags = []
        self.roads = []       # dict(a, b, pts, district, flags, speed)

    def node(self, key, p, district):
        if key not in self.nodes:
            self.nodes[key] = len(self.pos)
            self.pos.append(p)
            self.ndist.append(district)
            self.nflags.append(0)
        return self.nodes[key]

    def road(self, a, b, district, flags, speed, pts=None):
        if pts is None:
            pts = [self.pos[a], self.pos[b]]
        self.roads.append(dict(a=a, b=b, pts=pts, district=district, flags=flags, speed=speed))
        return len(self.roads) - 1


F_BRIDGE, F_SHORE, F_AVENUE, F_NOPED, F_ONEWAY = 1, 2, 4, 8, 16
N_SIGNAL, N_AIRPORT, N_EDGE = 1, 2, 4


def gp(gi, gj):
    return (gi * B, gj * B)


def build_network():
    net = Net()
    edges = []
    # yatay kenarlar: z = gj*B, x ∈ [gi*B, (gi+1)*B], hücreler (gi, gj-1) ve (gi, gj)
    for gj in range(NJ + 1):
        for gi in range(NI):
            a_land, b_land = land(gi, gj - 1), land(gi, gj)
            if not (a_land or b_land):
                continue
            if a_land and b_land:
                sa, sb = super_of(gi, gj - 1), super_of(gi, gj)
                if sa is not None and sa is sb:
                    continue
            d = district_of(gi, gj) if b_land else district_of(gi, gj - 1)
            if a_land and b_land:
                d = min(district_of(gi, gj - 1), district_of(gi, gj), key=lambda x: x)
                d = district_of(gi, gj - 1)
            flags = 0
            if a_land != b_land:
                flags |= F_SHORE | F_AVENUE
            if gj in AVENUE_Z:
                flags |= F_AVENUE
            edges.append(((gi, gj), (gi + 1, gj), d, flags))
    # dikey kenarlar: x = gi*B, z ∈ [gj*B, (gj+1)*B], hücreler (gi-1, gj) ve (gi, gj)
    for gi in range(NI + 1):
        for gj in range(NJ):
            a_land, b_land = land(gi - 1, gj), land(gi, gj)
            if not (a_land or b_land):
                continue
            if a_land and b_land:
                sa, sb = super_of(gi - 1, gj), super_of(gi, gj)
                if sa is not None and sa is sb:
                    continue
            d = district_of(gi, gj) if b_land else district_of(gi - 1, gj)
            flags = 0
            if a_land != b_land:
                flags |= F_SHORE | F_AVENUE
            if gi in AVENUE_X:
                flags |= F_AVENUE
            edges.append(((gi, gj), (gi, gj + 1), d, flags))
    # köprüler: Boğaz (z=9B, x 6B→9B) ve Haliç (x=2B ve x=4B, z 4B→5B)
    bridges = [((6, 9), (9, 9), 2), ((2, 4), (2, 5), 4), ((4, 4), (4, 5), 4)]
    for a, b, d in bridges:
        edges.append((a, b, d, F_BRIDGE | F_AVENUE | F_NOPED))
    # düğüm ilçe: komşu kara hücrelerinden ilki
    for (a, b, d, flags) in edges:
        for g in (a, b):
            if g not in net.nodes:
                dd = -1
                for (ci, cj) in ((g[0], g[1]), (g[0] - 1, g[1]), (g[0], g[1] - 1), (g[0] - 1, g[1] - 1)):
                    if land(ci, cj):
                        dd = district_of(ci, cj)
                        break
                net.node(g, gp(*g), dd if dd >= 0 else d)
    for (a, b, d, flags) in edges:
        ia, ib = net.nodes[a], net.nodes[b]
        speed = 12.0 if flags & (F_AVENUE | F_SHORE) else 9.5
        if flags & F_BRIDGE:
            speed = 13.0
        # köprü: iki uç arası tek yol (Boğaz köprüsü 3 blok)
        net.road(ia, ib, d, flags, speed)
    # harita kenarı çıkışları (şehir dışı trafik + havalimanları)
    exits = [((0, 12), (-70.0, 12 * B), 3, 'airport_ist'), ((16, 3), (16 * B + 70.0, 3 * B), 0, 'airport_saw'),
             ((0, 8), (-70.0, 8 * B), 2, None), ((5, 13), (5 * B, 13 * B + 70.0), 3, None), ((13, 13), (13 * B, 13 * B + 70.0), 1, None),
             ((16, 9), (16 * B + 70.0, 9 * B), 1, None), ((0, 2), (-70.0, 2 * B), 4, None)]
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
    # ışıklı kavşaklar: cadde kesişimleri ve cadde-sahil (derece ≥ 3)
    deg = [0] * len(net.pos)
    avenue_deg = [0] * len(net.pos)
    for r in net.roads:
        for n in (r['a'], r['b']):
            deg[n] += 1
            if r['flags'] & F_AVENUE:
                avenue_deg[n] += 1
    for n in range(len(net.pos)):
        if deg[n] >= 4 and avenue_deg[n] >= 3:
            net.nflags[n] |= N_SIGNAL
        elif deg[n] == 3 and avenue_deg[n] >= 3 and (n * 7) % 3 == 0:
            net.nflags[n] |= N_SIGNAL
    return net, airport_exits, deg


# ------------------------------------------------------------------ yardımcılar
def road_dir(net, r):
    pa, pb = net.pos[r['a']], net.pos[r['b']]
    dx, dz = pb[0] - pa[0], pb[1] - pa[1]
    L = math.hypot(dx, dz)
    return dx / L, dz / L, L


def side_point(net, r, s, side, off):
    """Yol orta çizgisinde s mesafesi; side 0 = A→B yönünün sağı."""
    ux, uz, L = road_dir(net, r)
    pa = net.pos[r['a']]
    px, pz = pa[0] + ux * s, pa[1] + uz * s
    rx, rz = uz, -ux    # sağ dik
    sg = 1 if side == 0 else -1
    return (px + rx * off * sg, pz + rz * off * sg)


class Chunks:
    """İlçe başına statik ağ parçaları (65k köşe sınırıyla bölünür)."""

    def __init__(self):
        self.parts = {}

    def get(self, name, district):
        key = (name, district)
        lst = self.parts.setdefault(key, [Mesh()])
        m = lst[-1]
        if m.n > 52000:
            m = Mesh()
            lst.append(m)
        m.district = float(max(0, district))
        return m


# ------------------------------------------------------------------ zemin, yollar, kaldırımlar
def build_ground(net, chunks, rng):
    asphalt = rgb('8C8C88')
    side = rgb('D6D2C8')
    curb = rgb('B9B5AC')
    # kara hücreleri: asfalt zemin (tüm hücre) + yükseltilmiş blok platformu (kaldırım + bina alanı)
    for j in range(NJ):
        for i in range(NI):
            if not land(i, j):
                continue
            d = district_of(i, j)
            m = chunks.get('ground', d)
            x0, z0 = i * B, j * B
            m.rect_xz(x0, z0, x0 + B, z0 + B, 0.0, asphalt, K.C('asphalt'), tile=(5.0, 5.0))
    # bloklar (birleşik bloklar tek platform)
    done = set()
    blocks = []
    for j in range(NJ):
        for i in range(NI):
            if not land(i, j) or (i, j) in done:
                continue
            s = super_of(i, j)
            if s:
                i0, j0, i1, j1, kind = s
                for a in range(i0, i1 + 1):
                    for b in range(j0, j1 + 1):
                        done.add((a, b))
            else:
                i0, j0, i1, j1, kind = i, j, i, j, None
                done.add((i, j))
            d = district_of(i0, j0)
            x0, z0, x1, z1 = i0 * B + ROAD_HALF, j0 * B + ROAD_HALF, (i1 + 1) * B - ROAD_HALF, (j1 + 1) * B - ROAD_HALF
            m = chunks.get('ground', d)
            cellname = 'cobble' if kind in ('blue_mosque', 'hagia', 'kadikoy_square', 'bazaar') else 'pavers'
            m.rect_xz(x0, z0, x1, z1, CURB_H, side, K.C(cellname), tile=(3.0, 3.0))
            # bordür yüzleri
            for (a, b) in (((x0, z1), (x0, z0)), ((x0, z0), (x1, z0)), ((x1, z0), (x1, z1)), ((x1, z1), (x0, z1))):
                m.wall(a, b, 0.0, CURB_H, curb, K.C('pavers'), tile=(1.0, 1.0))
            blocks.append((i0, j0, i1, j1, kind, d))
    return blocks


def build_markings(net, chunks, deg):
    white = rgb('F2F2EC')
    yellow = rgb('F2C94C')
    for r in net.roads:
        ux, uz, L = road_dir(net, r)
        d = max(0, r['district'])
        m = chunks.get('ground', d)
        pa = net.pos[r['a']]
        rx, rz = uz, -ux
        ta = JUNCTION_TRIM if deg[r['a']] >= 3 else 1.0
        tb = JUNCTION_TRIM if deg[r['b']] >= 3 else 1.0
        y = 0.025
        if r['flags'] & F_BRIDGE:
            continue
        # orta şerit: kesik çizgi
        s = ta + 1.0
        col = yellow if r['flags'] & F_AVENUE else white
        while s + 2.2 < L - tb - 0.5:
            p0 = (pa[0] + ux * s, pa[1] + uz * s)
            p1 = (pa[0] + ux * (s + 2.2), pa[1] + uz * (s + 2.2))
            w = 0.09
            m.quad(v3(p0[0] - rx * w, y, p0[1] - rz * w), v3(p1[0] - rx * w, y, p1[1] - rz * w), v3(p1[0] + rx * w, y, p1[1] + rz * w), v3(p0[0] + rx * w, y, p0[1] + rz * w), col)
            s += 4.5
        # yaya geçitleri ve dur çizgileri (kavşak uçlarında)
        for end, node in ((0, r['a']), (1, r['b'])):
            if deg[node] < 3:
                continue
            sc = CROSSWALK_DIST if end == 0 else L - CROSSWALK_DIST
            n_str = 7
            for k in range(n_str):
                off = -ROAD_HALF + 0.35 + k * (2 * ROAD_HALF - 0.7) / (n_str - 1)
                c0 = (pa[0] + ux * (sc - 1.3) + rx * off, pa[1] + uz * (sc - 1.3) + rz * off)
                c1 = (pa[0] + ux * (sc + 1.3) + rx * off, pa[1] + uz * (sc + 1.3) + rz * off)
                w = 0.28
                m.quad(v3(c0[0] - rx * w, y, c0[1] - rz * w), v3(c1[0] - rx * w, y, c1[1] - rz * w), v3(c1[0] + rx * w, y, c1[1] + rz * w), v3(c0[0] + rx * w, y, c0[1] + rz * w), white)
            # dur çizgisi: gelen şerit tarafında
            ss = JUNCTION_TRIM - 0.3 if end == 0 else L - JUNCTION_TRIM + 0.3
            sgn = -1 if end == 0 else 1     # gelen şerit: A ucunda B→A (sol taraf), B ucunda A→B (sağ taraf)
            o0, o1 = (0.1 * sgn, ROAD_HALF * sgn)
            p0 = (pa[0] + ux * ss + rx * o0, pa[1] + uz * ss + rz * o0)
            p1 = (pa[0] + ux * ss + rx * o1, pa[1] + uz * ss + rz * o1)
            w = 0.2
            m.quad(v3(p0[0] - ux * w, y, p0[1] - uz * w), v3(p1[0] - ux * w, y, p1[1] - uz * w), v3(p1[0] + ux * w, y, p1[1] + uz * w), v3(p0[0] + ux * w, y, p0[1] + uz * w), white, double=True)


def build_bridges(net, chunks, rng):
    deck = rgb('9A9A96')
    rail = rgb('C9C9C4')
    for r in net.roads:
        if not r['flags'] & F_BRIDGE:
            continue
        ux, uz, L = road_dir(net, r)
        pa = net.pos[r['a']]
        rx, rz = uz, -ux
        m = chunks.get('landmark', r['district'])
        hw = ROAD_HALF + 1.6
        c = lambda s, o: (pa[0] + ux * s + rx * o, pa[1] + uz * s + rz * o)
        # tabliye (yol yüzeyi asfalt) ve yan yürüme yolları
        p0, p1, p2, p3 = c(-2, -hw), c(L + 2, -hw), c(L + 2, hw), c(-2, hw)
        m.quad(v3(p0[0], 0.0, p0[1]), v3(p1[0], 0.0, p1[1]), v3(p2[0], 0.0, p2[1]), v3(p3[0], 0.0, p3[1]), rgb('8C8C88'), cell=K.C('asphalt'),
               uvs=((0, 0), (L / 5, 0), (L / 5, 2 * hw / 5), (0, 2 * hw / 5)))
        # alt kiriş (su üstünde görünür kalınlık)
        for sgn in (-1, 1):
            q0, q1 = c(-2, sgn * hw), c(L + 2, sgn * hw)
            if sgn < 0:
                m.wall(q0, q1, -1.6, 0.0, deck, tile=(4, 1.6))
            else:
                m.wall(q1, q0, -1.6, 0.0, deck, tile=(4, 1.6))
            # korkuluk
            for k in range(int(L / 2.5) + 1):
                p = c(k * 2.5, sgn * (hw - 0.2))
                m.box(p[0], 0.55, p[1], 0.12, 1.1, 0.12, rail)
            a0, a1 = c(0, sgn * (hw - 0.2)), c(L, sgn * (hw - 0.2))
            m.box((a0[0] + a1[0]) / 2, 1.1, (a0[1] + a1[1]) / 2, abs(a1[0] - a0[0]) + 0.12 if abs(ux) > 0.5 else 0.12, 0.12, abs(a1[1] - a0[1]) + 0.12 if abs(uz) > 0.5 else 0.12, rail)
        if L > 100:
            # asma köprü kuleleri ve ana kablolar
            tower_h = 34.0
            for s_t in (L * 0.18, L * 0.82):
                for sgn in (-1, 1):
                    p = c(s_t, sgn * (hw + 0.6))
                    m.box(p[0], tower_h / 2 - 1.5, p[1], 1.6, tower_h + 3, 1.6, rgb('B8BCC0'))
                p1t, p2t = c(s_t, -(hw + 0.6)), c(s_t, hw + 0.6)
                for yb in (tower_h * 0.45, tower_h - 1.0):
                    m.box((p1t[0] + p2t[0]) / 2, yb, (p1t[1] + p2t[1]) / 2, abs(p2t[0] - p1t[0]) + 1.6 if abs(rx) > 0.5 else 1.4, 1.2, abs(p2t[1] - p1t[1]) + 1.6 if abs(rz) > 0.5 else 1.4, rgb('B8BCC0'))
            for sgn in (-1, 1):
                pts = []
                for k in range(25):
                    s = -10 + (L + 20) * k / 24
                    t0, t1 = L * 0.18, L * 0.82
                    if s < t0:
                        yv = tower_h - 1 - (t0 - s) / (t0 + 10) * (tower_h - 3)
                    elif s > t1:
                        yv = tower_h - 1 - (s - t1) / (L + 10 - t1) * (tower_h - 3)
                    else:
                        u = (s - t0) / (t1 - t0)
                        yv = 2.5 + (tower_h - 3.5) * (2 * u - 1) ** 2
                    pts.append((s, yv))
                for k in range(len(pts) - 1):
                    s0, y0 = pts[k]; s1, y1 = pts[k + 1]
                    a, b = c(s0, sgn * (hw + 0.6)), c(s1, sgn * (hw + 0.6))
                    w = 0.18
                    m.quad(v3(a[0], y0 - w, a[1]), v3(a[0], y0 + w, a[1]), v3(b[0], y1 + w, b[1]), v3(b[0], y1 - w, b[1]), rgb('D8D8D2'), double=True)
                    # askı halatları
                    if 0 < k < len(pts) - 1 and k % 2 == 0:
                        m.box(a[0], (y0 + 0.6) / 2, a[1], 0.06, max(0.2, y0 - 0.6), 0.06, rgb('D8D8D2'))


# ------------------------------------------------------------------ deniz
def build_water(chunks):
    """Bölünmüş su düzlemi: r = derinlik (kıyıdan uzaklık), a = kıyı köpüğü. Harita dışına uzanır (ufuk)."""
    m = chunks.get('water', 0)
    margin = 420.0
    x0, z0 = -margin, -margin
    x1, z1 = NI * B + margin, NJ * B + margin
    step = 12.0
    nx, nz = int((x1 - x0) / step), int((z1 - z0) / step)
    landmask = np.zeros((NJ, NI), bool)
    for j in range(NJ):
        for i in range(NI):
            landmask[j, i] = land(i, j)
    # kara hücrelerine uzaklık (hücre köşelerinden yaklaşık)
    lx = []
    for j in range(NJ):
        for i in range(NI):
            if landmask[j, i]:
                lx.append((i * B + B / 2, j * B + B / 2))
    lx = np.array(lx)

    def dist_to_land(x, z):
        dx = np.maximum(np.abs(lx[:, 0] - x) - B / 2, 0)
        dz = np.maximum(np.abs(lx[:, 1] - z) - B / 2, 0)
        return float(np.sqrt(dx * dx + dz * dz).min())

    idx = {}
    for a in range(nx + 1):
        for b in range(nz + 1):
            x, z = x0 + a * step, z0 + b * step
            dl = dist_to_land(x, z)
            depth = min(1.0, max(0.0, (dl - 6) / 60.0))
            foam = max(0.0, 1.0 - max(0.0, dl - 3.0) / 10.0)
            # harita dışı uzak kara (kenar şeritleri) yoksa yine deniz
            idx[(a, b)] = m.vert(v3(x, WATER_Y, z), v3(0, 1, 0), (depth, 0.0, 0.0, foam))
    for a in range(nx):
        for b in range(nz):
            i00, i10, i01, i11 = idx[(a, b)], idx[(a + 1, b)], idx[(a, b + 1)], idx[(a + 1, b + 1)]
            m.tri(i00, i01, i11)
            m.tri(i00, i11, i10)


def build_quays(chunks):
    """Kıyı rıhtımları: kara hücresi ile su hücresi arasındaki kenarda taş duvar (su seviyesine iner)."""
    stone = rgb('B7AE9E')
    for j in range(NJ):
        for i in range(NI):
            if not land(i, j):
                continue
            d = district_of(i, j)
            m = chunks.get('ground', d)
            x0, z0, x1, z1 = i * B, j * B, (i + 1) * B, (j + 1) * B
            # dış yüz su tarafına (wall: a→b yönünün sağı dışarı)
            if not land(i, j - 1):
                m.wall((x0, z0), (x1, z0), WATER_Y - 0.5, 0.0, stone, K.C('quay'), tile=(4.0, 2.0))
            if not land(i, j + 1):
                m.wall((x1, z1), (x0, z1), WATER_Y - 0.5, 0.0, stone, K.C('quay'), tile=(4.0, 2.0))
            if not land(i - 1, j):
                m.wall((x0, z1), (x0, z0), WATER_Y - 0.5, 0.0, stone, K.C('quay'), tile=(4.0, 2.0))
            if not land(i + 1, j):
                m.wall((x1, z0), (x1, z1), WATER_Y - 0.5, 0.0, stone, K.C('quay'), tile=(4.0, 2.0))


def build_outskirts(chunks, rng):
    """Harita kenarının ötesinde alçak çözünürlüklü şehir silueti ve tepeler (sis içinde kaybolur)."""
    m = chunks.get('outskirts', 0)
    hill = rgb('7E9A62')
    for j in range(-6, NJ + 6):
        for i in range(-6, NI + 6):
            inside = 0 <= i < NI and 0 <= j < NJ
            if inside:
                continue
            # kenara komşu ilk iki halkada, en yakın harita hücresi karaysa şehir devam etsin
            ci, cj = min(max(i, 0), NI - 1), min(max(j, 0), NJ - 1)
            if not land(ci, cj):
                continue
            ring = max(abs(i - ci), abs(j - cj))
            x0, z0 = i * B, j * B
            m.rect_xz(x0, z0, x0 + B, z0 + B, 0.0, shade(hill, 0.9 + 0.1 * rng.random()), K.C('grass'), tile=(8, 8))
            if ring <= 4:
                for k in range(rng.randint(2, 5)):
                    w, dd = rng.uniform(8, 16), rng.uniform(8, 16)
                    h = rng.uniform(6, 22) * (1.0 - ring * 0.15)
                    bx, bz = x0 + rng.uniform(8, B - 8), z0 + rng.uniform(8, B - 8)
                    m.box(bx, h / 2, bz, w, h, dd, rgb(rng.choice(K.PASTEL)), K.C('apt_a'), tile=(3.0, 3.0), top=K.ROOF_TILE if rng.random() < 0.5 else K.ROOF_FLAT)
            for k in range(rng.randint(1, 4)):
                t = K.tree(rng)
                m.append(t, offset=(x0 + rng.uniform(4, B - 4), 0, z0 + rng.uniform(4, B - 4)))


# ------------------------------------------------------------------ bloklar: binalar, anıtlar, parklar
SPOT_KIND = {'res': 0, 'bus': 1, 'tour': 2, 'hotel': 3, 'shop': 4, 'transit': 5, 'night': 6, 'hospital': 7}
FAC_KIND = {'garage': 0, 'fuel': 1, 'charger': 2, 'stand': 3, 'busstop': 4}
LM_KIND = {'mosque': 0, 'church': 1, 'pier': 2, 'tower': 3, 'park': 4, 'stadium': 5, 'palace': 6, 'bazaar': 7, 'bridge': 8, 'market': 9, 'skyscraper': 10}


class Placer:
    def __init__(self, net, chunks, rng):
        self.net, self.chunks, self.rng = net, chunks, rng
        self.spots, self.facilities, self.landmarks, self.glows = [], [], [], []
        self.road_index = {}
        for ri, r in enumerate(net.roads):
            self.road_index.setdefault((min(r['a'], r['b']), max(r['a'], r['b'])), ri)

    def nearest_road(self, x, z, max_d=12.0):
        """Kapı/tesis konumuna en yakın (yaya geçebilen) yol: (yol, taraf, s)."""
        best, bd = None, max_d
        for ri, r in enumerate(self.net.roads):
            if r['flags'] & F_NOPED:
                continue
            ux, uz, L = road_dir(self.net, r)
            pa = self.net.pos[r['a']]
            t = (x - pa[0]) * ux + (z - pa[1]) * uz
            if t < 0 or t > L:
                continue
            px, pz = pa[0] + ux * t, pa[1] + uz * t
            dd = math.hypot(x - px, z - pz)
            if dd < bd:
                rx, rz = uz, -ux
                side = 0 if (x - px) * rx + (z - pz) * rz > 0 else 1
                best, bd = (ri, side, t), dd
        return best

    def spot(self, kind, district, x, z, weight=1.0):
        nr = self.nearest_road(x, z)
        if nr is None:
            return
        ri, side, s = nr
        L = road_dir(self.net, self.net.roads[ri])[2]
        s = min(max(s, JUNCTION_TRIM + 4.0), L - JUNCTION_TRIM - 4.0)
        self.spots.append((SPOT_KIND[kind], district, ri, side, s, x, z, weight))

    def facility(self, kind, district, x, z, heading=0.0):
        nr = self.nearest_road(x, z, 16.0)
        if nr is None:
            return False
        ri, side, s = nr
        L = road_dir(self.net, self.net.roads[ri])[2]
        s = min(max(s, JUNCTION_TRIM + 5.0), L - JUNCTION_TRIM - 5.0)
        self.facilities.append((FAC_KIND[kind], district, ri, side, s, x, z, heading))
        return True

    def landmark(self, kind, district, x, z, radius, key):
        self.landmarks.append((LM_KIND[kind], district, x, z, radius, key))


def front_rot(side):
    """Bina ön yüzü sokağa: side = 'S','N','E','W' (sokağın yönü). Mesh.append rot_y derecesi."""
    return {'S': 0.0, 'N': 180.0, 'W': 90.0, 'E': -90.0}[side]


def place_block_buildings(pl, blk, special_slot=None):
    """Normal blok: dört kenarda sokağa bakan bina sıraları, ortada avlu ağaçları."""
    i0, j0, i1, j1, kind, d = blk
    rng = pl.rng
    m = pl.chunks.get('buildings', d)
    bx0, bz0 = i0 * B + SIDEWALK_OUTER, j0 * B + SIDEWALK_OUTER
    bx1, bz1 = (i1 + 1) * B - SIDEWALK_OUTER, (j1 + 1) * B - SIDEWALK_OUTER
    depth = rng.uniform(10.5, 13.0)
    rows = [('S', bx0, bx1, bz0), ('N', bx0, bx1, bz1), ('W', bz0 + depth, bz1 - depth, bx0), ('E', bz0 + depth, bz1 - depth, bx1)]
    char = cell(i0, j0)
    for side, a0, a1, edge in rows:
        L = a1 - a0
        if L < 6:
            continue
        pos = a0
        while pos < a1 - 4.5:
            w = min(rng.uniform(7.0, 12.5), a1 - pos)
            if a1 - (pos + w) < 5.0:
                w = a1 - pos
            center = pos + w / 2
            if side in ('S', 'N'):
                cx, cz = center, edge + (depth / 2 if side == 'S' else -depth / 2)
                door = (center, edge - 0.3 if side == 'S' else edge + 0.3)
            else:
                cz, cx = center, edge + (depth / 2 if side == 'W' else -depth / 2)
                door = (edge - 0.3 if side == 'W' else edge + 0.3, center)
            rot = front_rot(side)
            if special_slot is not None and special_slot['side'] == side and not special_slot.get('done') and w >= 9:
                special_slot['done'] = True
                special_slot['make'](pl, d, cx, cz, rot, door, w, depth)
                pos += w
                continue
            spot_kind, weight, bm = building_for(char, rng, w, depth, i0, j0)
            m.append(bm, offset=(cx, CURB_H, cz), rot_y=rot)
            pl.spot(spot_kind, d, door[0], door[1], weight)
            pos += w
    # avlu ağaçları
    inner = (bx1 - bx0) - 2 * depth
    if inner > 6:
        for k in range(rng.randint(1, 3)):
            t = K.tree(rng, h=rng.uniform(5, 7.5))
            pl.chunks.get('props', d).append(t, offset=(rng.uniform(bx0 + depth + 2, bx1 - depth - 2), CURB_H, rng.uniform(bz0 + depth + 2, bz1 - depth - 2)))


def building_for(char, rng, w, depth, i, j):
    """İlçeye göre bina tipi; (kapı türü, ağırlık, ağ)."""
    r = rng.random()
    if char == 'K':
        if j <= 1 and r < 0.45:
            m, _ = K.wooden_house(rng, w, depth, rng.randint(2, 3))
            return 'res', 1.0, m
        shop = r < 0.75
        m, _ = K.apartment(rng, w, depth, rng.randint(4, 7), shop=shop)
        if shop and rng.random() < 0.22:
            return 'night', 1.2, m
        return ('shop' if shop and rng.random() < 0.4 else 'res'), 1.0, m
    if char == 'U':
        if r < 0.4:
            m, _ = K.wooden_house(rng, w, depth, rng.randint(2, 3))
            return 'res', 1.0, m
        m, _ = K.apartment(rng, w, depth, rng.randint(3, 6), shop=r < 0.65, roof='tile' if rng.random() < 0.75 else 'flat')
        return 'res', 1.0, m
    if char == 'B':
        if r < 0.18:
            m, _ = K.office(rng, w, depth, rng.randint(5, 8))
            return 'bus', 1.5, m
        shop = r < 0.7
        m, _ = K.apartment(rng, w, depth, rng.randint(5, 8), shop=shop)
        if shop and rng.random() < 0.15:
            return 'night', 1.1, m
        if rng.random() < 0.08:
            return 'hotel', 1.5, m
        return ('shop' if shop and rng.random() < 0.3 else 'res'), 1.0, m
    if char == 'S':
        if r < 0.3:
            m, _ = K.office(rng, w, depth, rng.randint(8, 14))
            return 'bus', 2.0, m
        m, _ = K.apartment(rng, w, depth, rng.randint(6, 9), shop=r < 0.7, roof='flat')
        if rng.random() < 0.1:
            return 'hotel', 1.6, m
        return 'res', 1.0, m
    # Fatih
    if r < 0.35:
        m, _ = K.wooden_house(rng, w, depth, rng.randint(2, 3))
        return 'res', 1.0, m
    m, _ = K.apartment(rng, w, depth, rng.randint(3, 5), shop=r < 0.8, roof='tile')
    if rng.random() < 0.2:
        return 'hotel', 1.6, m
    return 'shop' if rng.random() < 0.4 else 'res', 1.0, m


def tower_block(pl, blk):
    """Şişli gökdelen bloğu: bir ya da iki kule + alçak podyum."""
    i0, j0, i1, j1, kind, d = blk
    rng = pl.rng
    m = pl.chunks.get('buildings', d)
    cx, cz = (i0 + i1 + 1) * B / 2, (j0 + j1 + 1) * B / 2
    n = 2 if rng.random() < 0.5 else 1
    for k in range(n):
        ox = (k - (n - 1) / 2) * 17
        t, h = K.tower(rng, 14, 14, rng.randint(14, 34))
        m.append(t, offset=(cx + ox, CURB_H, cz))
        pl.landmark('skyscraper', d, cx + ox, cz, 10, 'tower')
    for door in ((cx, j0 * B + SIDEWALK_OUTER - 0.3), (cx, (j1 + 1) * B - SIDEWALK_OUTER + 0.3), (i0 * B + SIDEWALK_OUTER - 0.3, cz)):
        pl.spot('bus', d, door[0], door[1], 3.0)
    pl.chunks.get('props', d).append(K.tree(rng), offset=(cx - 16, CURB_H, cz - 16))
    pl.chunks.get('props', d).append(K.tree(rng), offset=(cx + 16, CURB_H, cz + 16))


def park(pl, blk, name):
    i0, j0, i1, j1, kind, d = blk
    rng = pl.rng
    m = pl.chunks.get('ground', d)
    x0, z0 = i0 * B + SIDEWALK_OUTER - 1, j0 * B + SIDEWALK_OUTER - 1
    x1, z1 = (i1 + 1) * B - SIDEWALK_OUTER + 1, (j1 + 1) * B - SIDEWALK_OUTER + 1
    m.rect_xz(x0, z0, x1, z1, CURB_H + 0.02, rgb('8FB86A'), K.C('grass'), tile=(6, 6))
    # yürüyüş yolları
    cx, cz = (x0 + x1) / 2, (z0 + z1) / 2
    m.rect_xz(cx - 1.4, z0, cx + 1.4, z1, CURB_H + 0.04, rgb('D8CFBF'), K.C('sand'), tile=(3, 3))
    m.rect_xz(x0, cz - 1.4, x1, cz + 1.4, CURB_H + 0.04, rgb('D8CFBF'), K.C('sand'), tile=(3, 3))
    props = pl.chunks.get('props', d)
    area = (x1 - x0) * (z1 - z0)
    for k in range(int(area / 120)):
        x, z = rng.uniform(x0 + 2, x1 - 2), rng.uniform(z0 + 2, z1 - 2)
        if abs(x - cx) < 3 or abs(z - cz) < 3:
            continue
        props.append(K.tree(rng, h=rng.uniform(6, 10)) if rng.random() < 0.85 else K.cypress(rng), offset=(x, CURB_H, z))
    for k in range(4):
        props.append(K.bench(), offset=(cx + 3.0, CURB_H, z0 + 6 + k * (z1 - z0 - 12) / 3), rot_y=90)
    pl.landmark('park', d, cx, cz, max(x1 - x0, z1 - z0) / 2, name)
    for door in ((cx, z0), (cx, z1), (x0, cz), (x1, cz)):
        pl.spot('tour', d, door[0], door[1], 0.8)


def landmark_block(pl, blk):
    i0, j0, i1, j1, kind, d = blk
    rng = pl.rng
    lm = pl.chunks.get('landmark', d)
    props = pl.chunks.get('props', d)
    x0, z0 = i0 * B + SIDEWALK_OUTER, j0 * B + SIDEWALK_OUTER
    x1, z1 = (i1 + 1) * B - SIDEWALK_OUTER, (j1 + 1) * B - SIDEWALK_OUTER
    cx, cz = (x0 + x1) / 2, (z0 + z1) / 2
    y = CURB_H

    def doors(kind_, weight, n=4):
        pts = [(cx, z0 - 0.3), (cx, z1 + 0.3), (x0 - 0.3, cz), (x1 + 0.3, cz)]
        for p in pts[:n]:
            pl.spot(kind_, d, p[0], p[1], weight)

    if kind in ('moda_park', 'uskudar_park', 'sisli_park'):
        park(pl, blk, kind)
        if kind == 'moda_park':
            props.append(K.taxi_stand(), offset=(x1 - 4, y, z1 - 2))
        return
    if kind in ('mosque_kadikoy', 'mosque_uskudar_shore', 'mosque_camlica', 'blue_mosque'):
        big = kind in ('mosque_camlica', 'blue_mosque')
        size = min(x1 - x0, z1 - z0) * (0.42 if big else 0.62)
        mins = 6 if kind == 'blue_mosque' else (4 if big else 2)
        lm.append(K.mosque(rng, size, mins, big=big, color='DCE2E8' if kind == 'blue_mosque' else None), offset=(cx, y, cz + (size * 0.35 if big else 0)))
        for k in range(6):
            props.append(K.cypress(rng), offset=(x0 + 2 + rng.random() * 3, y, z0 + 3 + k * (z1 - z0 - 6) / 5))
        pl.landmark('mosque', d, cx, cz, size, kind)
        doors('tour', 2.5 if big else 1.5)
        return
    if kind == 'hagia':
        col = 'E6B9A0'
        m = K.mosque(rng, min(x1 - x0, z1 - z0) * 0.6, 4, big=False, color=col)
        lm.append(m, offset=(cx, y, cz))
        pl.landmark('mosque', d, cx, cz, 25, 'hagia')
        doors('tour', 3.0)
        return
    if kind == 'church':
        lm.append(K.church(rng, 15), offset=(cx, y, cz), rot_y=0)
        pl.landmark('church', d, cx, cz, 18, 'church_kadikoy')
        props.append(K.cypress(rng), offset=(x0 + 3, y, z0 + 3))
        props.append(K.cypress(rng), offset=(x1 - 3, y, z0 + 3))
        doors('tour', 1.5, 2)
        return
    if kind in ('kadikoy_pier', 'pier_besiktas', 'fatih_pier'):
        # iskele binası su tarafında (hangi kenar suya bakıyorsa)
        rot, ox, oz = 0.0, 0.0, 0.0
        if not land(i0 - 1, j0):
            rot, ox = -90.0 + 180.0, -8.0
        elif not land(i1 + 1, j0):
            rot, ox = -90.0, 8.0
        elif not land(i0, j1 + 1):
            rot, oz = 0.0, 8.0
        else:
            rot, oz = 180.0, -8.0
        lm.append(K.pier(rng), offset=(cx + ox, y, cz + oz), rot_y=rot)
        pl.landmark('pier', d, cx + ox, cz + oz, 16, kind)
        props.append(K.taxi_stand(), offset=(cx - ox * 0.5 + 6, y, cz - oz * 0.5 + 6))
        pl.facility('stand', d, cx - ox * 0.5 + 6, cz - oz * 0.5 + 6)
        doors('transit', 2.5)
        return
    if kind == 'kadikoy_square':
        props.append(K.bull_statue(), offset=(cx, y, cz))
        for k in range(8):
            a = 2 * math.pi * k / 8
            props.append(K.tree(rng, 7), offset=(cx + math.cos(a) * 12, y, cz + math.sin(a) * 12))
        pl.landmark('market', d, cx, cz, 18, 'boga')
        doors('night', 1.5)
        return
    if kind == 'kadikoy_market':
        m = pl.chunks.get('buildings', d)
        n = int((x1 - x0) / 9)
        for row, zz, rot in ((0, z0 + 6, 0.0), (1, z1 - 6, 180.0)):
            for k in range(n):
                bm, _ = K.apartment(rng, 8.6, 11, 2, shop=True, roof='tile')
                m.append(bm, offset=(x0 + 4.5 + k * (x1 - x0 - 9) / max(1, n - 1), y, zz), rot_y=rot)
        lm.rect_xz(x0 + 2, z0 + 13, x1 - 2, z1 - 13, y + 0.02, rgb('C8BBA6'), K.C('cobble'), tile=(3, 3))
        pl.landmark('market', d, cx, cz, 30, 'carsi')
        doors('shop', 2.5)
        return
    if kind == 'hospital':
        m = pl.chunks.get('buildings', d)
        bm, _ = K.office(rng, (x1 - x0) * 0.7, (z1 - z0) * 0.45, 6)
        m.append(bm, offset=(cx, y, cz))
        lm.box(cx, 24.5, cz - (z1 - z0) * 0.23, 6, 6, 0.4, rgb('FFFFFF', 0.4))
        lm.box(cx, 24.5, cz - (z1 - z0) * 0.23 - 0.25, 4.6, 1.3, 0.1, rgb('E53935', 0.8))
        lm.box(cx, 24.5, cz - (z1 - z0) * 0.23 - 0.25, 1.3, 4.6, 0.1, rgb('E53935', 0.8))
        doors('hospital', 3.0)
        pl.landmark('market', d, cx, cz, 20, 'hastane')
        return
    if kind == 'palace':
        L = (z1 - z0) - 4
        rot = -90.0 if not land(i1 + 1, j0) else 90.0
        lm.append(K.palace(rng, length=L, depth=min(18.0, (x1 - x0) * 0.5)), offset=(cx + (4 if rot < 0 else -4), y, cz), rot_y=rot)
        pl.landmark('palace', d, cx, cz, 40, 'palace')
        for k in range(5):
            props.append(K.tree(rng), offset=(x0 + 3, y, z0 + 5 + k * (z1 - z0 - 10) / 4))
        doors('tour', 3.0)
        return
    if kind == 'stadium':
        lm.append(K.stadium(min(x1 - x0, z1 - z0) * 0.95), offset=(cx, y, cz))
        pl.landmark('stadium', d, cx, cz, 45, 'stadium')
        doors('tour', 2.0)
        return
    if kind == 'galata_tower':
        lm.append(K.galata_tower(), offset=(cx, y, cz))
        pl.landmark('tower', d, cx, cz, 12, 'galata')
        m = pl.chunks.get('buildings', d)
        for k, (ox, oz, rot) in enumerate(((-12, -12, 0), (12, -12, 0), (-12, 12, 180), (12, 12, 180))):
            bm, _ = K.apartment(rng, 9, 9, rng.randint(3, 4), shop=True, roof='tile')
            m.append(bm, offset=(cx + ox, y, cz + oz), rot_y=rot)
        doors('tour', 2.5)
        return
    if kind == 'mall':
        m = pl.chunks.get('buildings', d)
        w, dd = (x1 - x0) * 0.85, (z1 - z0) * 0.7
        m.box(cx, y + 7, cz, w, 14, dd, rgb('E9E7E2'), K.C('glass'), tile=(5, 5), top=K.ROOF_FLAT, top_cell=K.C('roof_flat'), gloss=0.7)
        m.box(cx, y + 15, cz, w * 0.4, 2.4, 0.4, rgb('FF6F00', 0.9))
        pl.landmark('market', d, cx, cz, 30, 'avm')
        doors('shop', 3.0)
        return
    if kind == 'bazaar':
        lm.append(K.bazaar(rng, (x1 - x0) * 0.9, (z1 - z0) * 0.8), offset=(cx, y, cz))
        pl.landmark('bazaar', d, cx, cz, 30, 'kapalicarsi')
        doors('tour', 3.0)
        return
    # bilinmeyen: normal bina dizisi
    place_block_buildings(pl, blk)
