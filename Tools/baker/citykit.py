"""İstanbul şehir kiti: bina, anıt ve sokak eşyası üreticileri (meshkit.Mesh'e ekler).

Ölçüler metre; yerel koordinatta bina ön yüzü -z yönüne (sokağa) bakar, sonra döndürülüp yerleştirilir.
Kat yüksekliği 3 m, zemin kat 4 m. Renk paleti İstanbul'un pastel cepheleri ve kiremit çatıları.
"""
import math
import random

import numpy as np

from meshkit import Mesh, rgb, shade, v3, mix
from atlas import CELLS

FLOOR = 3.0
GROUND = 4.0

PASTEL = ['F2E6C9', 'E9CD95', 'F0C4A2', 'EBC5C1', 'C2D6E6', 'CDE3CB', 'DCDCD6', 'F5F3EC', 'DFA488', 'F2E2A8', 'E6D2B5', 'D7C6E0']
WOOD = ['C9604E', 'D99A45', '8DA4B8', '8FB08A', 'B57F5C', 'E4C59A', '9C6B4E']
SHOP_SIGNS = ['C62828', '1565C0', '2E7D32', 'F9A825', '6A1B9A', 'EF6C00', '00838F', 'AD1457']
ROOF_TILE = rgb('C8664A')
ROOF_FLAT = rgb('9A9690')
LEAD = rgb('7F93A6')
STONE = rgb('E7DDC8')
GOLD = rgb('E3B54A', 0.25)


def C(name):
    return CELLS[name]


def _hip_roof(m, w, d, y, h, color, overhang=0.35):
    """Kırma çatı (4 eğimli yüz) — yerel merkez (0,0)."""
    hw, hd = w / 2 + overhang, d / 2 + overhang
    ridge = max(0.0, (w - d) / 2) if w > d else 0.0
    ridge_z = max(0.0, (d - w) / 2) if d > w else 0.0
    top = y + h
    a = (-hw, -hd); b = (-hw, hd); c = (hw, hd); e = (hw, -hd)
    r1 = (-ridge, -ridge_z); r2 = (ridge, ridge_z) if w >= d else (ridge, ridge_z)
    if w >= d:
        r1, r2 = (-ridge, 0.0), (ridge, 0.0)
    else:
        r1, r2 = (0.0, -ridge_z), (0.0, ridge_z)
    P = lambda p, yy: v3(p[0], yy, p[1])
    cell = C('roof_tile')
    tile = 2.0
    # ön (-z) yüz
    if w >= d:
        m.quad(P(a, y), P(r1, top), P(r2, top), P(e, y), color, ((a[0] / tile, 0), (r1[0] / tile, hd / tile), (r2[0] / tile, hd / tile), (e[0] / tile, 0)), cell)
        m.quad(P(c, y), P(r2, top), P(r1, top), P(b, y), color, ((c[0] / tile, 0), (r2[0] / tile, hd / tile), (r1[0] / tile, hd / tile), (b[0] / tile, 0)), cell)
        # yan üçgenler
        n = (v3(-1, 1, 0)); n = n / np.linalg.norm(n)
        i0 = m.vert(P(b, y), n, color, (hd / tile, 0), cell); i1 = m.vert(P(r1, top), n, color, (0, hw / tile), cell); i2 = m.vert(P(a, y), n, color, (-hd / tile, 0), cell)
        m.tri(i0, i1, i2)
        n = v3(1, 1, 0) / math.sqrt(2)
        i0 = m.vert(P(e, y), n, color, (-hd / tile, 0), cell); i1 = m.vert(P(r2, top), n, color, (0, hw / tile), cell); i2 = m.vert(P(c, y), n, color, (hd / tile, 0), cell)
        m.tri(i0, i1, i2)
    else:
        m.quad(P(b, y), P(r2, top), P(r1, top), P(a, y), color, ((b[1] / tile, 0), (r2[1] / tile, hw / tile), (r1[1] / tile, hw / tile), (a[1] / tile, 0)), cell)
        m.quad(P(e, y), P(r1, top), P(r2, top), P(c, y), color, ((e[1] / tile, 0), (r1[1] / tile, hw / tile), (r2[1] / tile, hw / tile), (c[1] / tile, 0)), cell)
        n = v3(0, 1, -1) / math.sqrt(2)
        i0 = m.vert(P(a, y), n, color, (-hw / tile, 0), cell); i1 = m.vert(P(r1, top), n, color, (0, hd / tile), cell); i2 = m.vert(P(e, y), n, color, (hw / tile, 0), cell)
        m.tri(i0, i1, i2)
        n = v3(0, 1, 1) / math.sqrt(2)
        i0 = m.vert(P(c, y), n, color, (hw / tile, 0), cell); i1 = m.vert(P(r2, top), n, color, (0, hd / tile), cell); i2 = m.vert(P(b, y), n, color, (-hw / tile, 0), cell)
        m.tri(i0, i1, i2)


def apartment(rng, w, d, floors, shop=True, style=None, color=None, roof=None):
    """Sokağa bakan apartman: zemin kat dükkân, üst katlar pencere/balkon, kırma ya da düz çatı."""
    m = Mesh()
    col = rgb(color or rng.choice(PASTEL))
    style = style or rng.choice(['apt_a', 'apt_b', 'apt_balcony', 'apt_a'])
    gh = GROUND if shop else FLOOR
    if shop:
        sign = rgb(rng.choice(SHOP_SIGNS))
        cell = C('shop' if rng.random() < 0.6 else 'shop_b')
        # ön yüz dükkân, yanlar düz sıva
        m.box(0, gh / 2, 0, w, gh, d, shade(col, 0.95), C('apt_a'), tile=(3.0, gh), top=ROOF_FLAT)
        # vitrin yüzü (ön, -z), hafif öne
        hw = w / 2
        m.wall((hw, -d / 2 - 0.02), (-hw, -d / 2 - 0.02), 0.0, gh, mix(sign, (1, 1, 1, 0), 0.0), cell, tile=(min(4.0, w / max(1, round(w / 4))), gh), u0=0.0, v0=0.0)
        # tente
        aw = rgb(rng.choice(SHOP_SIGNS))
        m.quad(v3(-hw + 0.3, gh - 0.4, -d / 2 - 1.3), v3(-hw + 0.3, gh - 0.05, -d / 2), v3(hw - 0.3, gh - 0.05, -d / 2), v3(hw - 0.3, gh - 0.4, -d / 2 - 1.3), aw, double=True)
    else:
        m.box(0, gh / 2, 0, w, gh, d, col, C(style), tile=(3.0, FLOOR), top=ROOF_FLAT)
    up = floors - 1 if shop else floors - 1
    if up > 0:
        h = up * FLOOR
        m.box(0, gh + h / 2, 0, w, h, d, col, C(style), tile=(3.0, FLOOR), top=ROOF_FLAT, top_cell=C('roof_flat'))
        # balkon çıkmaları (ön yüzde bazı katlarda)
        if style != 'apt_balcony' and rng.random() < 0.55 and w >= 6:
            for f in range(up):
                if rng.random() < 0.6:
                    y = gh + f * FLOOR + 0.05
                    m.box(0, y + 0.08, -d / 2 - 0.55, w * 0.7, 0.16, 1.1, shade(col, 0.9), top=shade(col, 0.95))
                    m.box(0, y + 0.6, -d / 2 - 1.08, w * 0.7, 1.0, 0.06, rgb('3A3A3C'))
    top_y = gh + max(0, up) * FLOOR
    roof = roof or ('tile' if rng.random() < 0.55 else 'flat')
    if roof == 'tile':
        _hip_roof(m, w, d, top_y, min(3.2, 0.32 * min(w, d) + 0.8), ROOF_TILE)
    else:
        # parapet + çatı üstü su deposu / anten
        m.box(0, top_y + 0.35, 0, w, 0.7, d, shade(col, 0.92), top=ROOF_FLAT, top_cell=C('roof_flat'))
        if rng.random() < 0.5:
            m.cylinder(rng.uniform(-w / 4, w / 4), top_y + 0.7, rng.uniform(-d / 4, d / 4), 0.6, 1.2, 8, rgb('B8BCC0'))
        if rng.random() < 0.4:
            m.box(rng.uniform(-w / 3, w / 3), top_y + 1.4, rng.uniform(-d / 4, d / 4), 0.08, 1.6, 0.08, rgb('555555'))
    return m, top_y


def wooden_house(rng, w, d, floors):
    """Osmanlı ahşap evi: renkli tahta cephe, cumba (çıkma), kiremit çatı."""
    m = Mesh()
    col = rgb(rng.choice(WOOD))
    h = floors * FLOOR
    m.box(0, 0.4, 0, w, 0.8, d, rgb('BDB5A6'), C('stone'), tile=(2.0, 0.8), top=rgb('BDB5A6'))
    m.box(0, 0.8 + h / 2, 0, w, h, d, col, C('wood'), tile=(2.6, FLOOR), top=ROOF_FLAT)
    if floors >= 2:
        # cumba: üst katlarda öne çıkma
        cw = w * 0.55
        ch = (floors - 1) * FLOOR - 0.3
        m.box(0, 0.8 + FLOOR + ch / 2, -d / 2 - 0.6, cw, ch, 1.2, shade(col, 1.05), C('wood'), tile=(2.6, FLOOR), top=ROOF_TILE)
    _hip_roof(m, w, d, 0.8 + h, min(2.8, 0.35 * min(w, d) + 0.6), ROOF_TILE, overhang=0.6)
    return m, 0.8 + h


def tower(rng, w, d, floors, glass='tower_glass'):
    """Gökdelen: cam cephe, üstte kademeli taç ve anten."""
    m = Mesh()
    h = floors * FLOOR * 1.15
    tint = rgb(rng.choice(['DDEBF2', 'D8E8E0', 'E8E4DC', 'CFE0EE']))
    m.box(0, 3, 0, w + 1.0, 6, d + 1.0, rgb('C8CCD0'), C('office'), tile=(4.0, 6.0), top=ROOF_FLAT)
    m.box(0, 6 + h / 2, 0, w, h, d, tint, C(glass), tile=(4.0, 4.0), top=ROOF_FLAT, gloss=0.85)
    top = 6 + h
    if rng.random() < 0.6:
        m.box(0, top + 2.5, 0, w * 0.7, 5, d * 0.7, tint, C(glass), tile=(4.0, 4.0), top=ROOF_FLAT, gloss=0.85)
        top += 5
    m.box(0, top + 4, 0, 0.3, 8, 0.3, rgb('D0D0D0', 0.0))
    m.box(0, top + 8.2, 0, 0.6, 0.6, 0.6, rgb('FF3030', 1.0))     # uçak ikaz lambası
    return m, top


def office(rng, w, d, floors):
    m = Mesh()
    col = rgb(rng.choice(['E8E6E1', 'D9D4CA', 'C9D3DC', 'EDE7DA']))
    h = floors * FLOOR
    m.box(0, GROUND / 2, 0, w, GROUND, d, shade(col, 0.9), C('shop_b'), tile=(4.0, GROUND), top=ROOF_FLAT)
    m.box(0, GROUND + h / 2, 0, w, h, d, col, C('office'), tile=(4.0, FLOOR), top=ROOF_FLAT, top_cell=C('roof_flat'), gloss=0.4)
    m.box(0, GROUND + h + 1.2, 0, w * 0.4, 2.4, d * 0.4, shade(col, 0.85), top=ROOF_FLAT)
    return m, GROUND + h


# ------------------------------------------------------------------ anıtlar
def minaret(m, x, z, base_y, height, r=0.9, balconies=2, color=None):
    col = color or STONE
    m.box(x, base_y + 2, z, r * 2.6, 4, r * 2.6, col, C('stone'), tile=(2.0, 2.0))
    m.lathe(x, base_y + 4, z, [(r * 1.05, 0), (r, height * 0.15), (r * 0.92, height)], 12, col, C('stone'), cap_top=False)
    for b in range(balconies):
        y = base_y + 4 + height * (0.55 + 0.2 * b)
        m.lathe(x, y, z, [(r * 0.95, 0), (r * 1.7, 0.35), (r * 1.7, 0.9), (r * 0.9, 1.0)], 12, shade(col, 0.95), cap_top=False)
    top = base_y + 4 + height
    m.lathe(x, top, z, [(r * 1.0, 0), (r * 0.85, 0.6), (r * 0.02, r * 4.0)], 12, LEAD, C('roof_lead'), cap_top=False)
    m.cylinder(x, top + r * 4.0, z, 0.08, 1.2, 4, GOLD)


def mosque(rng, size=26.0, minarets=2, big=False, color=None):
    """Klasik Osmanlı camisi: kare gövde, kasnak üstünde ana kubbe, yarım kubbeler, köşe kubbeleri, minareler."""
    m = Mesh()
    col = rgb(color) if color else STONE
    s = size
    wall_h = s * 0.42
    m.box(0, wall_h / 2, 0, s, wall_h, s, col, C('stone_arch'), tile=(3.4, 4.0), top=shade(col, 0.95))
    R = s * 0.36
    drum_h = R * 0.35
    m.lathe(0, wall_h, 0, [(R * 1.02, 0), (R, drum_h)], 24, shade(col, 0.97), C('stone_arch'), cap_top=False)
    m.dome(0, wall_h + drum_h, 0, R, 24, LEAD, rings=7, height=R * 0.92, cell=C('roof_lead'))
    m.cylinder(0, wall_h + drum_h + R * 0.92, 0, 0.12, 2.2, 4, GOLD)
    # yarım kubbeler (dört yönde) ve köşe küçük kubbeleri
    for ang in (0, 90, 180, 270):
        a = math.radians(ang)
        cx, cz = math.cos(a) * s * 0.36, math.sin(a) * s * 0.36
        m.dome(cx, wall_h, cz, R * 0.55, 16, LEAD, rings=5, height=R * 0.42, cell=C('roof_lead'))
    for sx in (-1, 1):
        for sz in (-1, 1):
            cx, cz = sx * s * 0.38, sz * s * 0.38
            m.lathe(cx, wall_h, cz, [(R * 0.28, 0), (R * 0.26, 1.2)], 10, col, cap_top=False)
            m.dome(cx, wall_h + 1.2, cz, R * 0.26, 10, LEAD, rings=4, cell=C('roof_lead'))
    # avlu (önde, -z): revak kubbeleri
    if big:
        cz0 = -s * 0.95
        m.box(0, 1.6, cz0, s, 3.2, s * 0.8, col, C('stone_arch'), tile=(3.0, 3.2), top=shade(col, 0.93))
        for i in range(5):
            for side in (-1, 1):
                m.dome(side * s * 0.42, 3.2, cz0 - s * 0.32 + i * s * 0.16, 1.7, 8, LEAD, rings=3, cell=C('roof_lead'))
        m.dome(0, 3.2, cz0, 3.0, 12, LEAD, rings=4, cell=C('roof_lead'))
    # minareler
    mh = s * (1.45 if big else 1.25)
    if minarets == 1:
        pos = [(s * 0.55, -s * 0.5)]
    elif minarets == 2:
        pos = [(-s * 0.55, -s * 0.5), (s * 0.55, -s * 0.5)]
    elif minarets == 4:
        pos = [(sx * s * 0.58, sz * s * 0.58) for sx in (-1, 1) for sz in (-1, 1)]
    else:
        pos = [(sx * s * 0.58, sz * s * 0.58) for sx in (-1, 1) for sz in (-1, 1)] + [(-s * 0.58, -s * 1.38), (s * 0.58, -s * 1.38)]
    for (x, z) in pos:
        minaret(m, x, z, 0, mh, r=0.85 if not big else 1.0, balconies=3 if big else 2, color=col)
    return m


def church(rng, size=18.0):
    """Rum Ortodoks kilisesi: bazilika gövde, kasnaklı kubbe, iki çan kulesi, haçlar."""
    m = Mesh()
    col = rgb('EDE3D0')
    L, W, H = size * 1.5, size, size * 0.55
    m.box(0, H / 2, 0, W, H, L, col, C('stone_arch'), tile=(3.2, 4.2), top=ROOF_FLAT)
    _hip_roof(m, W, L, H, 3.2, rgb('9A6B5A'))
    R = W * 0.28
    m.lathe(0, H + 1.5, 0, [(R, 0), (R, 3.2)], 20, shade(col, 0.97), C('stone_arch'), cap_top=False)
    m.dome(0, H + 4.7, 0, R, 20, rgb('5E8A9A'), rings=6, cell=C('roof_lead'))
    m.box(0, H + 4.7 + R + 1.2, 0, 0.25, 2.4, 0.25, GOLD)
    m.box(0, H + 4.7 + R + 1.7, 0, 1.2, 0.22, 0.22, GOLD)
    for side in (-1, 1):
        x = side * W * 0.38
        z = -L / 2 + 2.5
        th = H + 9
        m.box(x, th / 2, z, 4.4, th, 4.4, col, C('stone_arch'), tile=(2.2, 3.0), top=shade(col, 0.9))
        m.dome(x, th, z, 2.0, 12, rgb('5E8A9A'), rings=4, cell=C('roof_lead'))
        m.box(x, th + 2.6, z, 0.18, 1.6, 0.18, GOLD)
        m.box(x, th + 2.9, z, 0.9, 0.16, 0.16, GOLD)
    return m


def kiz_kulesi():
    m = Mesh()
    rock = rgb('8E8A84')
    m.lathe(0, -1.5, 0, [(16, 0), (14.5, 1.6), (12, 2.2)], 18, rock, C('cobble'))
    m.box(-2, 2.2 + 2.2, 2, 14, 4.4, 10, rgb('EEE8DC'), C('stone_arch'), tile=(3.0, 4.4), top=ROOF_FLAT)
    _hip_roof(m, 14, 10, 6.6, 1.8, rgb('9A6B5A'))
    m.lathe(3, 2.2, -3, [(3.6, 0), (3.4, 14), (3.9, 14.4), (3.9, 15.4), (3.2, 15.6)], 16, rgb('F2EEE6'), C('stone_arch'), cap_top=False)
    m.lathe(3, 17.8, -3, [(3.3, 0), (2.4, 2.5), (0.05, 6.5)], 16, LEAD, C('roof_lead'), cap_top=False)
    m.cylinder(3, 24.3, -3, 0.12, 1.6, 4, GOLD)
    m.box(3, 18.6, -3, 0.2, 0.2, 0.2, rgb('FFD080', 1.0))
    return m


def galata_tower():
    m = Mesh()
    col = rgb('D9CDB4')
    m.lathe(0, 0, 0, [(7.5, 0), (7.0, 32), (8.0, 32.6), (8.0, 35.5), (7.2, 36)], 20, col, C('stone_arch'), cap_top=False)
    m.lathe(0, 36, 0, [(7.3, 0), (4.5, 5), (0.05, 14)], 20, LEAD, C('roof_lead'), cap_top=False)
    m.cylinder(0, 50, 0, 0.15, 2.0, 4, GOLD)
    return m


def palace(rng, length=80.0, depth=18.0):
    """Dolmabahçe esintili saray: uzun beyaz cephe, sütun dizisi, orta yüksek kütle."""
    m = Mesh()
    col = rgb('F4F0E6')
    m.box(0, 5, 0, length, 10, depth, col, C('stone_arch'), tile=(3.0, 5.0), top=rgb('B8B4AA'))
    m.box(0, 7.5, 0, length * 0.25, 15, depth * 1.1, col, C('stone_arch'), tile=(3.0, 5.0), top=rgb('B8B4AA'))
    m.dome(0, 15, 0, depth * 0.35, 16, LEAD, rings=5, cell=C('roof_lead'))
    for i in range(int(length / 4)):
        x = -length / 2 + 2 + i * 4
        m.cylinder(x, 0, -depth / 2 - 0.9, 0.45, 9.0, 8, rgb('FFFFFF'))
    m.box(0, 10.4, -depth / 2 - 0.9, length, 0.8, 2.0, col)
    # saat kulesi
    m.box(length * 0.62, 9, 0, 4, 18, 4, col, C('stone_arch'), tile=(2.0, 3.0), top=col)
    m.dome(length * 0.62, 18, 0, 2.2, 10, LEAD, rings=4, cell=C('roof_lead'))
    return m


def stadium(size=70.0):
    m = Mesh()
    a, b = size * 0.62, size * 0.45
    seg = 28
    stand_col = rgb('E8E8E8')
    seats = rgb('2B2B2E')
    # tribün: eliptik halkada eğimli yüzler
    def ring(scale, y):
        return [(math.cos(2 * math.pi * i / seg) * a * scale, y, math.sin(2 * math.pi * i / seg) * b * scale) for i in range(seg + 1)]
    inner, outer = ring(0.78, 1.0), ring(1.0, 12.0)
    for i in range(seg):
        p0, p1, p2, p3 = inner[i], outer[i], outer[i + 1], inner[i + 1]
        m.quad(v3(*p0), v3(*p1), v3(*p2), v3(*p3), seats)
        q0 = v3(outer[i][0], 0, outer[i][2]); q1 = v3(*outer[i]); q2 = v3(*outer[i + 1]); q3 = v3(outer[i + 1][0], 0, outer[i + 1][2])
        m.quad(q3, q2, q1, q0, stand_col, cell=C('office'), uvs=((0, 0), (0, 3), (1, 3), (1, 0)))
    # saha
    m.rect_xz(-a * 0.66, -b * 0.6, a * 0.66, b * 0.6, 0.2, rgb('4F9A45'), C('grass'), tile=(8, 8))
    for sx in (-1, 1):
        for sz in (-1, 1):
            x, z = sx * a * 0.95, sz * b * 0.95
            m.box(x, 14, z, 0.5, 28, 0.5, rgb('9A9A9A'))
            m.box(x, 28.5, z, 4, 1.6, 0.6, rgb('FFF6D0', 1.0))
    return m


def bazaar(rng, w, d):
    """Kapalıçarşı: alçak taş gövde üstünde sıra sıra küçük kubbeler."""
    m = Mesh()
    col = rgb('E2D3B5')
    m.box(0, 3.5, 0, w, 7, d, col, C('stone_arch'), tile=(3.0, 3.5), top=rgb('C9BDA4'))
    n = int(w / 6)
    k = int(d / 6)
    for i in range(n):
        for j in range(k):
            m.dome(-w / 2 + 3 + i * 6, 7, -d / 2 + 3 + j * 6, 2.3, 8, LEAD, rings=3, cell=C('roof_lead'))
    return m


def pier(rng, w=26.0, d=12.0, color='F0EAE0'):
    """Vapur iskelesi: tarihi bina + saat kulesi + iskele platformu."""
    m = Mesh()
    col = rgb(color)
    m.box(0, 4, 0, w, 8, d, col, C('stone_arch'), tile=(3.0, 4.0), top=rgb('B5ADA0'))
    _hip_roof(m, w, d, 8, 2.5, rgb('5E7E8E'))
    m.box(w * 0.32, 8, -d * 0.1, 3.4, 16, 3.4, col, C('stone_arch'), tile=(1.7, 2.0), top=col)
    m.lathe(w * 0.32, 16, -d * 0.1, [(2.3, 0), (1.6, 1.8), (0.05, 4.2)], 10, rgb('5E7E8E'), C('roof_lead'), cap_top=False)
    m.box(0, -0.3, d / 2 + 6, w * 0.8, 0.8, 12, rgb('8A7F70'), top=rgb('9C8F7C'))
    return m


def garage_building(rng, w=20.0, d=14.0, color='FFC400'):
    """Taksi şirketi garajı: sarı bantlı bina, büyük kapılar, çatıda TAKSİ tabelası."""
    m = Mesh()
    col = rgb('ECEAE4')
    m.box(0, 4, 0, w, 8, d, col, C('garage_door'), tile=(w / 3, 8.0), top=ROOF_FLAT, top_cell=C('roof_flat'))
    m.box(0, 7.4, -d / 2 - 0.05, w, 1.2, 0.1, rgb(color, 0.6))
    # çatı tabelası: sarı panel + damalı şerit (taksi işareti)
    m.box(0, 9.6, 0, w * 0.6, 2.4, 0.4, rgb(color, 0.8))
    for i in range(10):
        if i % 2 == 0:
            m.box(-w * 0.27 + i * w * 0.06, 8.65, -0.22, w * 0.06, 0.5, 0.05, rgb('111111'))
    return m


def fuel_station(rng, electric=False):
    m = Mesh()
    canopy = rgb('1E88E5' if electric else 'E53935', 0.3)
    m.box(0, 5.2, 0, 14, 0.8, 9, canopy, top=rgb('F2F2F2'))
    for x in (-4, 0, 4):
        m.box(x, 2.6, 0, 0.4, 5.2, 0.4, rgb('E0E0E0'))
        m.box(x, 0.9, 1.6, 0.8, 1.8, 0.6, rgb('2E7D32' if electric else 'F5F5F5', 0.2))
    m.box(9.5, 2, 1, 5, 4, 6, rgb('F5F5F5'), C('shop_b'), tile=(5, 4), top=ROOF_FLAT)
    m.box(-9, 4, -3, 0.5, 8, 0.5, rgb('9E9E9E'))
    m.box(-9, 8.6, -3, 2.4, 2.4, 0.4, canopy)
    return m


def tree(rng, h=None, color=None):
    m = Mesh()
    h = h or rng.uniform(5.5, 8.5)
    trunk = rgb('6B4F3A')
    m.cylinder(0, 0, 0, 0.18, h * 0.45, 5, trunk, cap=False)
    leaf = rgb(color or rng.choice(['5E9A4A', '4F8B42', '6AA852', '4A8A50', '7BAE5A']))
    r = h * rng.uniform(0.28, 0.36)
    cy = h * 0.6
    prof = [(r * 0.25, -r * 0.6), (r * 0.85, -r * 0.35), (r, 0.0), (r * 0.85, r * 0.45), (r * 0.45, r * 0.85), (0.02, r)]
    m.lathe(0, cy, 0, prof, 9, leaf, C('leaves'), cap_top=False)
    return m


def cypress(rng):
    m = Mesh()
    h = rng.uniform(8, 12)
    m.cylinder(0, 0, 0, 0.15, 1.0, 5, rgb('5D4433'), cap=False)
    m.lathe(0, 0.8, 0, [(0.4, 0), (1.1, h * 0.2), (0.95, h * 0.6), (0.02, h)], 8, rgb('2F5A3A'), C('leaves'), cap_top=False)
    return m


def street_lamp():
    m = Mesh()
    pole = rgb('3E4246')
    m.cylinder(0, 0, 0, 0.09, 6.2, 5, pole, cap=False)
    m.box(0.55, 6.15, 0, 1.1, 0.08, 0.08, pole)
    m.box(1.05, 6.0, 0, 0.5, 0.18, 0.28, rgb('FFE9B0', 1.0))
    return m


def signal_pole(arm=3.2):
    """Trafik ışığı direği (ışık başlıkları çalışma anında ayrıca çizilir)."""
    m = Mesh()
    c = rgb('2E3236')
    m.cylinder(0, 0, 0, 0.11, 5.4, 6, c, cap=False)
    m.box(arm / 2, 5.3, 0, arm, 0.14, 0.14, c)
    m.box(arm - 0.2, 4.7, 0, 0.42, 1.25, 0.35, rgb('1B1D20'))
    return m


def bus_stop():
    m = Mesh()
    m.box(0, 2.6, 0.6, 4.2, 0.12, 1.6, rgb('2F7BC4'))
    for x in (-2.0, 2.0):
        m.box(x, 1.3, 1.3, 0.08, 2.6, 0.08, rgb('9E9E9E'))
    m.box(0, 1.3, 1.35, 4.0, 2.4, 0.04, rgb('B3D4E8'), gloss=0.8)
    m.box(0, 0.5, 1.0, 3.0, 0.1, 0.5, rgb('6D6D6D'))
    m.box(2.4, 1.6, 0.2, 0.08, 3.2, 0.08, rgb('9E9E9E'))
    m.box(2.4, 3.0, 0.2, 0.7, 0.7, 0.08, rgb('2F7BC4', 0.4))
    return m


def taxi_stand():
    """Taksi durağı kulübesi (İstanbul klasiği)."""
    m = Mesh()
    m.box(0, 1.4, 0, 2.6, 2.8, 2.0, rgb('F5F2EA'), C('shop_b'), tile=(2.6, 2.8), top=rgb('F2C230'))
    m.box(0, 3.2, 0, 2.2, 0.7, 0.3, rgb('F6C21C', 0.8))
    return m


def bench():
    m = Mesh()
    m.box(0, 0.45, 0, 1.8, 0.08, 0.45, rgb('8D6E4F'))
    m.box(0, 0.75, 0.2, 1.8, 0.4, 0.06, rgb('8D6E4F'))
    for x in (-0.8, 0.8):
        m.box(x, 0.22, 0, 0.06, 0.45, 0.4, rgb('3A3A3A'))
    return m


def bull_statue():
    m = Mesh()
    m.box(0, 0.6, 0, 3.0, 1.2, 1.6, rgb('A9A39A'), C('stone'), tile=(1.5, 1.2))
    bronze = rgb('5D4A35')
    m.box(0, 2.0, 0, 2.2, 1.0, 0.8, bronze)
    m.box(1.25, 2.3, 0, 0.6, 0.6, 0.55, bronze)
    for x in (-0.8, 0.8):
        for z in (-0.25, 0.25):
            m.box(x, 1.35, z, 0.18, 0.7, 0.18, bronze)
    return m
