"""Realistic people for Taksi Ustasi.

Sources (both CC0 1.0, by Quaternius):
  * Universal Base Characters  - continuous skinned male/female bodies with textured faces, eyes, brows, hair
  * Universal Animation Library - motion-captured style clips (idle, walk, jog, sit enter/idle/exit, driving ...)

The clips are retargeted from the UAL rig (Rigify DEF-* bones) onto the UBC rig (UE-style bones) by world-space
rotation deltas (both rigs rest in a T-pose facing +Z), then reduced to a 22-bone runtime skeleton.
Fingers are baked into a relaxed pose and merged into the hand bone; twist/leaf bones merge into their parents.

Clothes are part of the same skin: regions of the body (torso/arms, legs, feet) are re-coloured per person through a
colour slot and pushed out a little along the normal, so sleeves, trousers and shoes have real thickness and hems.

Output (Unity space, X mirrored):
  Resources/Taksi/humans.bytes     TKH1: skeleton, 4 body meshes, clips (30 fps, int16 quaternions)
  Resources/Taksi/Textures/people_atlas.png   1024x1024: skin/face detail, hair, eyes (stored at half intensity)
Vertex colour R = slot/255: 0 skin, 1 top, 2 bottom, 3 shoes, 4 hair+brows, 5 eyes, 6 fixed (white)
"""
import json, os, math, struct
import numpy as np
from PIL import Image
import cabin as CB

RT_BONES = ['pelvis', 'spine_01', 'spine_02', 'spine_03', 'neck_01', 'Head',
            'clavicle_l', 'upperarm_l', 'lowerarm_l', 'hand_l',
            'clavicle_r', 'upperarm_r', 'lowerarm_r', 'hand_r',
            'thigh_l', 'calf_l', 'foot_l', 'ball_l', 'thigh_r', 'calf_r', 'foot_r', 'ball_r']

FINGERS = ['index', 'middle', 'pinky', 'ring', 'thumb']


def ual_to_ubc_name(n):
    m = {'root': 'root', 'DEF-hips': 'pelvis', 'DEF-spine.001': 'spine_01', 'DEF-spine.002': 'spine_02',
         'DEF-spine.003': 'spine_03', 'DEF-neck': 'neck_01', 'DEF-head': 'Head'}
    if n in m:
        return m[n]
    if not n.startswith('DEF-'):
        return None
    base, _, side = n[4:].rpartition('.')
    s = side.lower()
    if s not in ('l', 'r'):
        return None
    parts = {'shoulder': 'clavicle', 'upper_arm': 'upperarm', 'forearm': 'lowerarm', 'hand': 'hand',
             'thigh': 'thigh', 'shin': 'calf', 'foot': 'foot', 'toe': 'ball'}
    if base in parts:
        return '%s_%s' % (parts[base], s)
    for f in FINGERS:   # f_index.01 / thumb.01
        b = base.replace('f_', '')
        if b.startswith(f + '.'):
            return '%s_%s_%s' % (f, b.split('.')[1], s)
    return None


CLIPS = ['Idle_Loop', 'Idle_Talking_Loop', 'Walk_Loop', 'Walk_Formal_Loop', 'Jog_Fwd_Loop', 'Sprint_Loop',
         'Sitting_Enter', 'Sitting_Idle_Loop', 'Sitting_Talking_Loop', 'Sitting_Exit', 'Driving_Loop',
         'Interact', 'Hit_Chest', 'Fixing_Kneeling', 'Dance_Loop', 'Push_Loop']
FPS = 30
# natural forward speed of the in-place locomotion clips (m/s), measured from the stance foot
SPEEDS = {'Walk_Loop': 1.07, 'Walk_Formal_Loop': 1.10, 'Jog_Fwd_Loop': 3.4, 'Sprint_Loop': 6.5, 'Push_Loop': 0.6}
HERE = os.path.dirname(os.path.abspath(__file__))
SRC_UBC = os.path.join(HERE, 'kaynak', 'quaternius', 'ubc')
SRC_UAL = os.path.join(HERE, 'kaynak', 'quaternius', 'ual', 'AnimationLibrary_Godot_Standard.gltf')

# ----------------------------------------------------------------------------------------------- glTF
COMP = {5120: np.int8, 5121: np.uint8, 5122: np.int16, 5123: np.uint16, 5125: np.uint32, 5126: np.float32}
NCOMP = {'SCALAR': 1, 'VEC2': 2, 'VEC3': 3, 'VEC4': 4, 'MAT4': 16}


class GL:
    def __init__(self, path):
        self.js = json.load(open(path))
        d = os.path.dirname(path)
        self.dir = d
        self.bufs = [open(os.path.join(d, b['uri']), 'rb').read() for b in self.js['buffers']]
        self.par = [-1] * len(self.js['nodes'])
        for i, n in enumerate(self.js['nodes']):
            for c in n.get('children', []):
                self.par[c] = i
        self.index = {n.get('name'): i for i, n in enumerate(self.js['nodes'])}

    def acc(self, i):
        a = self.js['accessors'][i]
        bv = self.js['bufferViews'][a['bufferView']]
        dt = COMP[a['componentType']]; n = NCOMP[a['type']]
        buf = self.bufs[bv.get('buffer', 0)]
        start = bv.get('byteOffset', 0) + a.get('byteOffset', 0)
        isz = np.dtype(dt).itemsize * n
        stride = bv.get('byteStride', 0) or isz
        cnt = a['count']
        raw = np.frombuffer(buf, np.uint8, count=stride * (cnt - 1) + isz, offset=start)
        if stride == isz:
            arr = raw.view(dt).reshape(cnt, n)
        else:
            arr = np.lib.stride_tricks.as_strided(raw, shape=(cnt, isz), strides=(stride, 1)).copy().view(dt).reshape(cnt, n)
        arr = np.array(arr)
        if a.get('normalized'):
            arr = arr.astype(np.float64) / np.iinfo(dt).max
        return arr

    def topo(self):
        order, seen = [], set()

        def visit(i):
            if i in seen:
                return
            if self.par[i] >= 0:
                visit(self.par[i])
            seen.add(i); order.append(i)
        for i in range(len(self.js['nodes'])):
            visit(i)
        return order


# ----------------------------------------------------------------------------------------------- math
def q2m(q):
    q = np.asarray(q, float)
    x, y, z, w = q[..., 0], q[..., 1], q[..., 2], q[..., 3]
    m = np.empty(q.shape[:-1] + (3, 3))
    m[..., 0, 0] = 1 - 2 * (y * y + z * z); m[..., 0, 1] = 2 * (x * y - z * w); m[..., 0, 2] = 2 * (x * z + y * w)
    m[..., 1, 0] = 2 * (x * y + z * w); m[..., 1, 1] = 1 - 2 * (x * x + z * z); m[..., 1, 2] = 2 * (y * z - x * w)
    m[..., 2, 0] = 2 * (x * z - y * w); m[..., 2, 1] = 2 * (y * z + x * w); m[..., 2, 2] = 1 - 2 * (x * x + y * y)
    return m


def m2q(m):
    """Rotation matrices (...,3,3) -> quaternions (...,4) xyzw."""
    m = np.asarray(m, float)
    shp = m.shape[:-2]
    M = m.reshape(-1, 3, 3)
    out = np.empty((len(M), 4))
    for i, r in enumerate(M):
        t = r[0, 0] + r[1, 1] + r[2, 2]
        if t > 0:
            s = math.sqrt(t + 1.0) * 2
            out[i] = [(r[2, 1] - r[1, 2]) / s, (r[0, 2] - r[2, 0]) / s, (r[1, 0] - r[0, 1]) / s, 0.25 * s]
        elif r[0, 0] > r[1, 1] and r[0, 0] > r[2, 2]:
            s = math.sqrt(1.0 + r[0, 0] - r[1, 1] - r[2, 2]) * 2
            out[i] = [0.25 * s, (r[0, 1] + r[1, 0]) / s, (r[0, 2] + r[2, 0]) / s, (r[2, 1] - r[1, 2]) / s]
        elif r[1, 1] > r[2, 2]:
            s = math.sqrt(1.0 + r[1, 1] - r[0, 0] - r[2, 2]) * 2
            out[i] = [(r[0, 1] + r[1, 0]) / s, 0.25 * s, (r[1, 2] + r[2, 1]) / s, (r[0, 2] - r[2, 0]) / s]
        else:
            s = math.sqrt(1.0 + r[2, 2] - r[0, 0] - r[1, 1]) * 2
            out[i] = [(r[0, 2] + r[2, 0]) / s, (r[1, 2] + r[2, 1]) / s, 0.25 * s, (r[1, 0] - r[0, 1]) / s]
    out /= np.linalg.norm(out, axis=1, keepdims=True)
    return out.reshape(shp + (4,))


def slerp(q0, q1, t):
    q0 = np.asarray(q0, float); q1 = np.asarray(q1, float)
    d = np.sum(q0 * q1, -1, keepdims=True)
    q1 = np.where(d < 0, -q1, q1); d = np.abs(d)
    t = np.asarray(t, float)[..., None] if np.ndim(t) else t
    lin = d > 0.9995
    th = np.arccos(np.clip(d, -1, 1)); s = np.sin(th)
    s = np.where(s < 1e-9, 1, s)
    a = np.where(lin, 1 - t, np.sin((1 - t) * th) / s)
    b = np.where(lin, t, np.sin(t * th) / s)
    q = a * q0 + b * q1
    return q / np.linalg.norm(q, axis=-1, keepdims=True)


def rot_between(a, b):
    """Shortest-arc rotation matrix taking unit vector a to unit vector b."""
    a = a / np.linalg.norm(a); b = b / np.linalg.norm(b)
    v = np.cross(a, b); c = float(np.dot(a, b))
    if c < -0.9999:
        axis = np.cross(a, [1, 0, 0])
        if np.linalg.norm(axis) < 1e-6:
            axis = np.cross(a, [0, 1, 0])
        axis /= np.linalg.norm(axis)
        return 2 * np.outer(axis, axis) - np.eye(3)
    vx = np.array([[0, -v[2], v[1]], [v[2], 0, -v[0]], [-v[1], v[0], 0]])
    return np.eye(3) + vx + vx @ vx * (1 / (1 + c))


def axis_angle(axis, deg):
    axis = np.asarray(axis, float); axis = axis / np.linalg.norm(axis)
    a = math.radians(deg)
    K = np.array([[0, -axis[2], axis[1]], [axis[2], 0, -axis[0]], [-axis[1], axis[0], 0]])
    return np.eye(3) + math.sin(a) * K + (1 - math.cos(a)) * K @ K


def node_rest(js_node):
    t = np.array(js_node.get('translation', [0, 0, 0]), float)
    r = np.array(js_node.get('rotation', [0, 0, 0, 1]), float)
    s = np.array(js_node.get('scale', [1, 1, 1]), float)
    return t, r, s


# ----------------------------------------------------------------------------------------------- skeleton poses
class Skel:
    """A glTF node hierarchy with batched (frames) forward kinematics."""

    def __init__(self, g):
        self.g = g
        self.n = len(g.js['nodes'])
        self.rest_t, self.rest_r, self.rest_s = [], [], []
        for nd in g.js['nodes']:
            t, r, s = node_rest(nd)
            self.rest_t.append(t); self.rest_r.append(r); self.rest_s.append(s)
        self.rest_t = np.array(self.rest_t); self.rest_r = np.array(self.rest_r); self.rest_s = np.array(self.rest_s)
        self.order = g.topo()

    def fk(self, T, R, S=None):
        """T (F,n,3), R (F,n,4), S (F,n,3) local -> world rotation (F,n,3,3) incl. scale, world pos (F,n,3)."""
        F = T.shape[0]
        if S is None:
            S = np.broadcast_to(self.rest_s, (F, self.n, 3))
        L = q2m(R) * S[:, :, None, :]
        WM = np.zeros((F, self.n, 3, 3)); WP = np.zeros((F, self.n, 3))
        for i in self.order:
            p = self.g.par[i]
            if p < 0:
                WM[:, i] = L[:, i]; WP[:, i] = T[:, i]
            else:
                WM[:, i] = WM[:, p] @ L[:, i]
                WP[:, i] = WP[:, p] + np.einsum('fij,fj->fi', WM[:, p], T[:, i])
        return WM, WP

    def rest_world(self):
        WM, WP = self.fk(self.rest_t[None], self.rest_r[None])
        return WM[0], WP[0]


def sample_clip(g, anim, times):
    """Local TRS of every node at the given times (rest where not animated)."""
    sk = Skel(g)
    F = len(times)
    T = np.repeat(sk.rest_t[None], F, 0); R = np.repeat(sk.rest_r[None], F, 0); S = np.repeat(sk.rest_s[None], F, 0)
    for ch in anim['channels']:
        node = ch['target']['node']; path = ch['target']['path']
        smp = anim['samplers'][ch['sampler']]
        ti = g.acc(smp['input']).reshape(-1); vo = g.acc(smp['output'])
        interp = smp.get('interpolation', 'LINEAR')
        k = np.clip(np.searchsorted(ti, times, side='right') - 1, 0, len(ti) - 1)
        k1 = np.minimum(k + 1, len(ti) - 1)
        span = np.maximum(ti[k1] - ti[k], 1e-9)
        u = np.clip((times - ti[k]) / span, 0, 1)
        if interp == 'STEP' or len(ti) == 1:
            u = np.zeros_like(u)
        if path == 'rotation':
            R[:, node] = slerp(vo[k], vo[k1], u)
        elif path == 'translation':
            T[:, node] = vo[k] * (1 - u)[:, None] + vo[k1] * u[:, None]
        elif path == 'scale':
            S[:, node] = vo[k] * (1 - u)[:, None] + vo[k1] * u[:, None]
    return T, R, S


# ----------------------------------------------------------------------------------------------- retarget
def retarget(src_g, tgt_g, anim, fps=FPS):
    src = Skel(src_g); tgt = Skel(tgt_g)
    dur = 0.0
    for smp in anim['samplers']:
        dur = max(dur, float(src_g.acc(smp['input']).max()))
    nfr = max(2, int(round(dur * fps)) + 1)
    times = np.linspace(0, dur, nfr)
    T, R, S = sample_clip(src_g, anim, times)
    sWM, sWP = src.fk(T, R, S)
    sRestM, sRestP = src.rest_world()
    tRestM, tRestP = tgt.rest_world()

    def unscale(M):
        return M / np.linalg.norm(M, axis=-2, keepdims=True)

    sWR = unscale(sWM); sRestR = unscale(sRestM); tRestR = unscale(tRestM)
    # map: target node -> source node
    m = {}
    for i, nd in enumerate(src_g.js['nodes']):
        tn = ual_to_ubc_name(nd.get('name', ''))
        if tn and tn in tgt_g.index:
            m[tgt_g.index[tn]] = i
    F = nfr
    tWR = np.repeat(tRestR[None], F, 0)
    # world rotations for mapped bones; unmapped keep their rest local relation (handled by FK below)
    tgt_local_R = np.repeat(tgt.rest_r[None], F, 0)
    tgt_local_T = np.repeat(tgt.rest_t[None], F, 0)
    hip_src = src_g.index['DEF-hips']; hip_tgt = tgt_g.index['pelvis']
    scale = tRestP[hip_tgt][1] / sRestP[hip_src][1]
    for i in tgt.order:
        p = tgt_g.par[i]
        if i in m:
            s = m[i]
            D = sWR[:, s] @ sRestR[s].T            # world delta of the source bone
            tWR[:, i] = D @ tRestR[i]
        else:
            tWR[:, i] = (tWR[:, p] if p >= 0 else np.eye(3)) @ unscale(q2m(tgt.rest_r[i]))[None]
        if p >= 0:
            Lr = np.transpose(tWR[:, p], (0, 2, 1)) @ tWR[:, i]
        else:
            Lr = tWR[:, i]
        tgt_local_R[:, i] = m2q(Lr)
    # pelvis world position: rest + scaled source hip displacement
    hip_world = tRestP[hip_tgt][None] + (sWP[:, hip_src] - sRestP[hip_src][None]) * scale
    return times, tgt_local_R, tgt_local_T, hip_world, tWR


# ----------------------------------------------------------------------------------------------- character mesh
def load_character(path, hair_path):
    g = GL(path)
    js = g.js
    skin = js['skins'][0]
    joints = skin['joints']
    ibm = g.acc(skin['inverseBindMatrices']).reshape(-1, 4, 4).transpose(0, 2, 1)
    sk = Skel(g)
    WM, WP = sk.rest_world()
    Wfull = np.zeros((len(joints), 4, 4))
    for k, j in enumerate(joints):
        Wfull[k, :3, :3] = WM[j]; Wfull[k, :3, 3] = WP[j]; Wfull[k, 3, 3] = 1
    skinmats = Wfull @ ibm
    parts = []
    mats = js['materials']
    for nd in js['nodes']:
        if 'mesh' not in nd:
            continue
        mesh = js['meshes'][nd['mesh']]
        for pr in mesh['primitives']:
            a = pr['attributes']
            P = g.acc(a['POSITION']).astype(float); N = g.acc(a['NORMAL']).astype(float)
            UV = g.acc(a['TEXCOORD_0']).astype(float)
            J = g.acc(a['JOINTS_0']).astype(int); Wt = g.acc(a['WEIGHTS_0']).astype(float)
            Wt /= np.maximum(Wt.sum(1, keepdims=True), 1e-9)
            I = g.acc(pr['indices']).reshape(-1, 3).astype(int)
            # bind -> rest world
            M = np.einsum('vk,vkij->vij', Wt, skinmats[J])
            Pw = np.einsum('vij,vj->vi', M[:, :3, :3], P) + M[:, :3, 3]
            Nw = np.einsum('vij,vj->vi', M[:, :3, :3], N)
            Nw /= np.maximum(np.linalg.norm(Nw, axis=1, keepdims=True), 1e-9)
            mname = mats[pr['material']]['name'] if 'material' in pr else ''
            parts.append(dict(name=nd['name'], mat=mname, P=Pw, N=Nw, UV=UV, J=np.array(joints)[J], W=Wt, I=I))
    # hair: static mesh, rigid to the head
    hg = GL(hair_path)
    head = g.index['Head']
    for nd in hg.js['nodes']:
        if 'mesh' not in nd:
            continue
        for pr in hg.js['meshes'][nd['mesh']]['primitives']:
            a = pr['attributes']
            P = hg.acc(a['POSITION']).astype(float); N = hg.acc(a['NORMAL']).astype(float)
            UV = hg.acc(a['TEXCOORD_0']).astype(float)
            I = hg.acc(pr['indices']).reshape(-1, 3).astype(int)
            n = len(P)
            J = np.zeros((n, 4), int); J[:, 0] = head
            W = np.zeros((n, 4)); W[:, 0] = 1
            parts.append(dict(name='hair', mat='hair', P=P, N=N, UV=UV, J=J, W=W, I=I))
    return g, parts


def relax_fingers(g, parts, pose_local_R):
    """Re-pose finger vertices with the given local rotations (one frame) so hands look natural, all else at rest."""
    sk = Skel(g)
    WM0, WP0 = sk.rest_world()
    R = sk.rest_r.copy()
    for i, nd in enumerate(g.js['nodes']):
        nm = nd.get('name', '')
        if any(nm.startswith(f + '_') for f in FINGERS):
            R[i] = slerp(sk.rest_r[i], pose_local_R[i], 0.6)
    WM1, WP1 = sk.fk(sk.rest_t[None], R[None])
    WM1 = WM1[0]; WP1 = WP1[0]
    for pt in parts:
        J, W = pt['J'], pt['W']
        A = np.einsum('vkij,vkjl->vkil', WM1[J], np.linalg.inv(WM0[J]))
        off = WP1[J] - np.einsum('vkij,vkj->vki', A, WP0[J])
        P2 = np.einsum('vk,vki->vi', W, np.einsum('vkij,vj->vki', A, pt['P']) + off)
        N2 = np.einsum('vk,vki->vi', W, np.einsum('vkij,vj->vki', A, pt['N']))
        pt['P'] = P2
        pt['N'] = N2 / np.maximum(np.linalg.norm(N2, axis=1, keepdims=True), 1e-9)


def runtime_parent_map(g):
    """runtime bone index for every node (nearest runtime ancestor-or-self)."""
    idx = {n: k for k, n in enumerate(RT_BONES)}
    out = {}
    for i, nd in enumerate(g.js['nodes']):
        j = i
        while j >= 0 and g.js['nodes'][j].get('name') not in idx:
            j = g.par[j]
        out[i] = idx[g.js['nodes'][j]['name']] if j >= 0 else 0
    # nodes above pelvis (root/Armature) -> pelvis
    return out


def _seg_proj(p, a, b):
    ab = b - a
    t = np.clip(((p - a) @ ab) / max(float(ab @ ab), 1e-9), 0, 1)
    return a + t[:, None] * ab[None]


def slim(g, parts, female):
    """The source bodies are athletic; civilians get thinner arms, neck, shoulders and legs."""
    sk = Skel(g)
    _, WP = sk.rest_world()
    J = lambda n: WP[g.index[n]]
    arm_f, torso_fx, torso_fz, neck_f, leg_f = (0.90, 0.95, 0.96, 0.92, 0.97) if female else (0.80, 0.90, 0.93, 0.86, 0.93)
    segs = {}
    for s in ('l', 'r'):
        segs['upperarm_' + s] = (J('upperarm_' + s), J('lowerarm_' + s), arm_f)
        segs['lowerarm_' + s] = (J('lowerarm_' + s), J('hand_' + s), arm_f * 1.04)
        segs['thigh_' + s] = (J('thigh_' + s), J('calf_' + s), leg_f)
        segs['calf_' + s] = (J('calf_' + s), J('foot_' + s), min(1.0, leg_f * 1.03))
    segs['neck_01'] = (J('neck_01'), J('Head'), neck_f)
    names = [nd.get('name', '') for nd in g.js['nodes']]
    for pt in parts:
        if pt['name'] == 'hair' or pt['mat'] in ('MI_Eyes',) or pt['mat'].startswith('MI_Hair'):
            continue
        P = pt['P'].copy()
        dom = pt['J'][np.arange(len(P)), np.argmax(pt['W'], 1)]
        dn = np.array([names[d] for d in dom])
        for bn, (a, b, f) in segs.items():
            k = dn == bn
            if not k.any():
                continue
            pr = _seg_proj(P[k], a, b)
            P[k] = pr + (P[k] - pr) * f
        # twist / finger bones keep their parents' scaling via dominant joints above; torso
        k = np.isin(dn, ['spine_02', 'spine_03', 'clavicle_l', 'clavicle_r'])
        zc = J('spine_03')[2]
        P[k, 0] *= torso_fx
        P[k, 2] = zc + (P[k, 2] - zc) * torso_fz
        # blend at the shoulders: vertices of the upper arm near the torso follow the torso width
        pt['P'] = P


def hair_extras(parts, female):
    """Double-sided hair cards and a hair-coloured scalp so no skin shows through the gaps."""
    for pt in parts:
        if pt['name'] == 'hair' and len(pt['P']) < 1500:
            n = len(pt['P'])
            for k in ('P', 'UV', 'J', 'W'):
                pt[k] = np.concatenate([pt[k], pt[k]])
            pt['N'] = np.concatenate([pt['N'], -pt['N']])
            pt['I'] = np.concatenate([pt['I'], pt['I'][:, ::-1] + n])
            pt['P'][n:] -= pt['N'][:n] * 0.002
    return parts


def remap_weights(g, parts):
    rmap = runtime_parent_map(g)
    for pt in parts:
        n = len(pt['P'])
        acc = np.zeros((n, len(RT_BONES)))
        for k in range(4):
            rb = np.array([rmap[j] for j in pt['J'][:, k]])
            np.add.at(acc, (np.arange(n), rb), pt['W'][:, k])
        top = np.argsort(-acc, axis=1)[:, :4]
        w = np.take_along_axis(acc, top, 1)
        w[w < 0.02] = 0
        w /= np.maximum(w.sum(1, keepdims=True), 1e-9)
        pt['RJ'] = top; pt['RW'] = w


# ----------------------------------------------------------------------------------------------- clothes
def dress(parts, female, long_sleeves):
    """Assign colour slots and push clothing out along the normal. Positions are glTF rest (T-pose, +Z forward)."""
    for pt in parts:
        n = len(pt['P'])
        slot = np.zeros(n, int)
        if pt['name'] == 'hair' or 'Eyebrows' in pt['name'] or pt['mat'].startswith('MI_Hair'):
            slot[:] = 4
        elif pt['mat'] == 'MI_Eyes':
            slot[:] = 5
        else:
            P = pt['P']; x, y, z = P[:, 0], P[:, 1], P[:, 2]
            ax = np.abs(x)
            waist = 0.98 if female else 1.0
            neck_front = 1.43 if female else 1.45
            neck_back = 1.50 if female else 1.52
            neck = np.where(z > 0, neck_front, neck_back)
            sleeve = (0.66 if female else 0.68) if long_sleeves else (0.33 if female else 0.35)
            shoes = y < (0.11 if female else 0.115)
            torso = (y >= waist - 0.02) & (y < neck) & (ax < 0.24)
            arms = (ax >= 0.17) & (ax < sleeve) & (y > 1.30)
            top = torso | arms
            bottom = (y >= 0.10) & (y < waist) & (ax < 0.26) & ~shoes
            slot[shoes] = 3
            slot[bottom] = 2
            slot[top & ~shoes] = 1
            # scalp: skin that lies right under the hair mesh (no bald patches between the hair cards)
            hair = [q for q in parts if q['name'] == 'hair']
            if hair:
                H = hair[0]['P']
                cand = np.where((y > 1.45) & (ax < 0.14))[0]
                if len(cand):
                    d = np.full(len(cand), 9.0)
                    for c0 in range(0, len(H), 512):
                        hh = H[c0:c0 + 512]
                        d = np.minimum(d, np.sqrt(((P[cand, None, :] - hh[None]) ** 2).sum(-1)).min(1))
                    face = pt['N'][cand, 2] > 0.55
                    scalp = cand[(d < 0.022) & ~face]
                    slot[scalp] = 4
            push = np.where(slot == 1, 0.009, np.where(slot == 2, 0.010, np.where(slot == 3, 0.012, 0.0)))
            pt['P'] = P + pt['N'] * push[:, None]
        pt['slot'] = slot


# ----------------------------------------------------------------------------------------------- atlas
ATLAS = 1024
# regions in pixel space (x0, y0, w, h), glTF UV convention (v down)
REG_BODY = (0, 0, 768, 768)
REG_HAIR = (768, 0, 256, 256)
REG_EYE = (768, 256, 256, 128)      # eye texture twice side by side (UVs run 0.1 .. 1.25)
REG_FLAT = (768, 448, 64, 64)       # mid grey (clothes)


def detail(img, size):
    a = np.asarray(img.resize(size, Image.LANCZOS), float) / 255.0
    lum = a.mean(-1)
    ref = np.median(a[lum > 0.08], axis=0)                     # typical colour of the map
    d = np.clip(a / np.maximum(ref, 1e-3) * 0.5, 0, 1)
    return d, ref


def uv_to_atlas(uv, reg, tile_u=1.0):
    x0, y0, w, h = reg
    u = uv[:, 0] / tile_u; v = uv[:, 1]
    px = x0 + np.clip(u, 0, 1) * w
    py = y0 + np.clip(v, 0, 1) * h
    return np.stack([px / ATLAS, 1.0 - py / ATLAS], 1)      # Unity UV (v up)


def atlas_for(src_dir, female):
    img = np.full((ATLAS, ATLAS, 3), 0.5)
    bimg = Image.open(os.path.join(src_dir, 'T_Superhero_Female_Dark_BaseColor.png' if female else 'T_Superhero_Male_Dark.png')).convert('RGB')
    himg = Image.open(os.path.join(src_dir, 'T_Hair_2_BaseColor.png' if female else 'T_Hair_1_BaseColor.png')).convert('RGB')
    eimg = Image.open(os.path.join(src_dir, 'T_Eye_Brown.png')).convert('RGB')
    x0, y0, w, h = REG_BODY
    d, skin_ref = detail(bimg, (w, h)); img[y0:y0 + h, x0:x0 + w] = d
    x0, y0, w, h = REG_HAIR
    d, hair_ref = detail(himg, (w, h)); img[y0:y0 + h, x0:x0 + w] = d
    x0, y0, w, h = REG_EYE
    e = np.asarray(eimg.resize((w // 2, h), Image.LANCZOS), float) / 255.0 * 0.5
    img[y0:y0 + h, x0:x0 + w // 2] = e; img[y0:y0 + h, x0 + w // 2:x0 + w] = e
    return img, skin_ref, hair_ref


def atlas_uvs(pt):
    if pt['slot'][0] == 5 and pt['mat'] == 'MI_Eyes':
        return uv_to_atlas(pt['UV'], REG_EYE, tile_u=2.0)
    if pt['mat'].startswith('MI_Hair') or pt['name'] == 'hair':
        return uv_to_atlas(pt['UV'], REG_HAIR)
    uv = uv_to_atlas(pt['UV'], REG_BODY)
    scalp = pt['slot'] == 4
    uv[scalp] = [(REG_HAIR[0] + REG_HAIR[2] * 0.5) / ATLAS, 1.0 - (REG_HAIR[1] + REG_HAIR[3] * 0.5) / ATLAS]
    cloth = (pt['slot'] != 0) & ~scalp
    x0, y0, w, h = REG_FLAT
    uv[cloth] = [(x0 + w / 2) / ATLAS, 1.0 - (y0 + h / 2) / ATLAS]
    return uv


# ----------------------------------------------------------------------------------------------- custom clips
def hail_clip(idle_R, g, idle_WR):
    """Idle with the right arm raised and the hand waving (taxi hail). Works on full-node local rotations."""
    F = idle_R.shape[0]
    R = idle_R.copy()
    sk = Skel(g)
    restWM, _ = sk.rest_world()
    ua, la, hd = g.index['upperarm_r'], g.index['lowerarm_r'], g.index['hand_r']
    cl = g.index['clavicle_r']
    WR = idle_WR.copy()
    for f in range(F):
        ph = 2 * math.pi * f / max(F - 1, 1) * 3       # three waves per loop
        # rest right arm points -X (glTF). Raise it up/forward/out.
        up = np.array([-0.30, 0.93, 0.20])
        D_ua = rot_between(np.array([-1.0, 0, 0]), up)
        WR[f, ua] = D_ua @ (restWM[ua] / np.linalg.norm(restWM[ua], axis=0, keepdims=True))
        fore = np.array([-0.05 - 0.25 * math.sin(ph), 0.97, 0.22])
        D_la = rot_between(np.array([-1.0, 0, 0]), fore)
        WR[f, la] = D_la @ (restWM[la] / np.linalg.norm(restWM[la], axis=0, keepdims=True))
        WR[f, hd] = D_la @ (restWM[hd] / np.linalg.norm(restWM[hd], axis=0, keepdims=True))
        for b in (ua, la, hd):
            p = g.par[b]
            R[f, b] = m2q(WR[f, p].T @ WR[f, b])
    return R


def car_lift(hip_world, hip_h, sc):
    """How far the feet must rise (model units) so a chair-sitting clip (feet on the ground) puts them on a car
    floor that is hip_h (world metres, scaled body) below the pelvis."""
    return float(np.mean(hip_world[:, 1])) - hip_h / sc


def leg_ik_clip(g, Tloc, Rloc, lift=0.16, forward=0.10, weight=None):
    """Raise/move the feet (two-bone IK on thigh+calf, knee plane kept) -> car seat pose (low seat, high floor).
    weight: per-frame blend 0..1 (None = 1)."""
    sk = Skel(g)
    WM, WP = sk.fk(Tloc, Rloc)
    WR = WM / np.linalg.norm(WM, axis=-2, keepdims=True)
    F = len(Rloc)
    R = Rloc.copy()
    for side in ('l', 'r'):
        th, ca, ft = g.index['thigh_' + side], g.index['calf_' + side], g.index['foot_' + side]
        for f in range(F):
            w = 1.0 if weight is None else float(weight[f])
            if w <= 1e-3:
                continue
            H, K, A = WP[f, th], WP[f, ca], WP[f, ft]
            a, b = np.linalg.norm(K - H), np.linalg.norm(A - K)
            At = A + np.array([0.0, lift, forward]) * w
            d = At - H
            dl = min(np.linalg.norm(d), (a + b) * 0.999)
            dn = d / max(np.linalg.norm(d), 1e-9)
            # knee plane: keep the old knee's side of the hip->ankle line
            pole = (K - H) - dn * np.dot(K - H, dn)
            if np.linalg.norm(pole) < 1e-6:
                pole = np.array([0.0, 0.0, 1.0]) - dn * dn[2]
            pole /= np.linalg.norm(pole)
            ca_ = np.clip((a * a + dl * dl - b * b) / (2 * a * dl), -1, 1)
            Kt = H + a * (ca_ * dn + math.sqrt(1 - ca_ * ca_) * pole)
            At = H + dn * dl
            D1 = rot_between(K - H, Kt - H)
            WR_th = D1 @ WR[f, th]
            WR_ca0 = D1 @ WR[f, ca]
            A1 = H + D1 @ (A - H)
            D2 = rot_between(A1 - Kt, At - Kt)
            WR_ca = D2 @ WR_ca0
            WR_ft = WR[f, ft]                               # foot keeps its world orientation (flat on the floor)
            pth = g.par[th]
            R[f, th] = m2q(WR[f, pth].T @ WR_th)
            R[f, ca] = m2q(WR_th.T @ WR_ca)
            R[f, ft] = m2q(WR_ca.T @ WR_ft)
    return R


# ----------------------------------------------------------------------------------------------- export
def to_unity_R(M):
    S = np.diag([-1.0, 1.0, 1.0])
    return S @ M @ S


def clip_speed(g, Rloc, T, hip_world):
    """Forward speed (m/s) implied by the feet of an in-place walk cycle (stance foot slides backwards)."""
    sk = Skel(g)
    F = Rloc.shape[0]
    T2 = T.copy()
    WM, WP = sk.fk(T2, Rloc)
    fl, fr = g.index['foot_l'], g.index['foot_r']
    zl, zr = WP[:, fl, 2], WP[:, fr, 2]
    yl, yr = WP[:, fl, 1], WP[:, fr, 1]
    stance = np.where(yl < yr, zl, zr)
    dz = np.diff(stance)
    v = -np.median(dz[dz < 0]) if np.any(dz < 0) else 0.0
    return float(v) * FPS


def position_map(pt, reg, size):
    """3D rest position for every texel of a UV region (rasterised from the mesh), NaN where empty."""
    x0, y0, w, h = reg
    pm = np.full((h, w, 3), np.nan)
    uv = pt['UV']
    px = uv[:, 0] * w; py = uv[:, 1] * h
    P = pt['P']
    for tri in pt['I']:
        a, b, c = tri
        if min(P[a, 1], P[b, 1], P[c, 1]) < 1.45:
            continue
        xs = (px[a], px[b], px[c]); ys = (py[a], py[b], py[c])
        xmin, xmax = int(max(math.floor(min(xs)), 0)), int(min(math.ceil(max(xs)), w - 1))
        ymin, ymax = int(max(math.floor(min(ys)), 0)), int(min(math.ceil(max(ys)), h - 1))
        if xmax < xmin or ymax < ymin:
            continue
        gx, gy = np.meshgrid(np.arange(xmin, xmax + 1) + 0.5, np.arange(ymin, ymax + 1) + 0.5)
        d = (ys[1] - ys[2]) * (xs[0] - xs[2]) + (xs[2] - xs[1]) * (ys[0] - ys[2])
        if abs(d) < 1e-12:
            continue
        l0 = ((ys[1] - ys[2]) * (gx - xs[2]) + (xs[2] - xs[1]) * (gy - ys[2])) / d
        l1 = ((ys[2] - ys[0]) * (gx - xs[2]) + (xs[0] - xs[2]) * (gy - ys[2])) / d
        l2 = 1 - l0 - l1
        inside = (l0 >= -0.01) & (l1 >= -0.01) & (l2 >= -0.01)
        if not inside.any():
            continue
        pos = l0[..., None] * P[a] + l1[..., None] * P[b] + l2[..., None] * P[c]
        yy, xx = np.where(inside)
        pm[yy + ymin, xx + xmin] = pos[yy, xx]
    return pm


def paint_brows(img, body_pt, eyes_pt, female):
    """Eyebrows painted into the face detail (the source brow cards need an alpha map we do not have)."""
    x0, y0, w, h = REG_BODY
    pm = position_map(body_pt, REG_BODY, w)
    E = eyes_pt['P']
    for sgn in (1, -1):
        e = E[E[:, 0] * sgn > 0]
        c = e.mean(0); top = e[:, 1].max()
        # arched brow from the nose side to the temple, a little above the eye
        ts = np.linspace(0, 1, 24)
        bx = c[0] + sgn * (-0.017 + 0.044 * ts)
        by = top + (0.010 if female else 0.008) + 0.007 * np.sin(np.pi * np.clip(ts * 1.15, 0, 1)) - 0.004 * ts
        bz = c[2] + 0.012 - 0.018 * ts ** 2
        curve = np.stack([bx, by, bz], 1)
        thick = (0.0042 if female else 0.0055) * (1.0 - 0.55 * ts ** 1.5)
        valid = ~np.isnan(pm[..., 0])
        Q = pm[valid]
        d = np.sqrt(((Q[:, None, :2] - curve[None, :, :2]) ** 2).sum(-1))       # x/y distance (face is ~planar)
        k = np.argmin(d, 1)
        near = (d[np.arange(len(Q)), k] < thick[k]) & (np.abs(Q[:, 2] - curve[k, 2]) < 0.03)
        yy, xx = np.where(valid)
        sel = near
        dark = 0.32 if female else 0.26
        img[y0 + yy[sel], x0 + xx[sel]] *= dark
    return img


def bake(out_bytes, out_png, ubc_dir=SRC_UBC, ual_path=SRC_UAL):
    import copy
    ual = GL(ual_path)
    anims = {a['name']: a for a in ual.js['animations']}
    out = bytearray(b'TKH1')

    def wstr(s_):
        b = s_.encode('utf8'); out.extend(struct.pack('<H', len(b))); out.extend(b)

    def pack_mesh(ps, sc):
        Pp, Nn, UVs, SL, BJ, BW, IDX = [], [], [], [], [], [], []
        base = 0
        for pt in ps:
            Pp.append(pt['P'] * np.array([-1, 1, 1]) * sc); Nn.append(pt['N'] * np.array([-1, 1, 1]))
            UVs.append(atlas_uvs(pt)); SL.append(pt['slot']); BJ.append(pt['RJ']); BW.append(pt['RW'])
            IDX.append(pt['I'][:, ::-1] + base); base += len(pt['P'])
        P = np.concatenate(Pp); N = np.concatenate(Nn); UV = np.concatenate(UVs); SLt = np.concatenate(SL)
        J = np.concatenate(BJ); W = np.concatenate(BW); I = np.concatenate(IDX).reshape(-1)
        out.extend(struct.pack('<i', len(P)))
        out.extend(P.astype('<f4').tobytes())
        out.extend(np.clip(np.round(N * 127), -127, 127).astype('<i1').tobytes())
        out.extend(UV.astype('<f4').tobytes())
        out.extend(SLt.astype('<u1').tobytes())
        out.extend(J.astype('<u1').tobytes())
        wq = np.round(W * 255).astype(int)
        wq[:, 0] += 255 - wq.sum(1)
        out.extend(np.clip(wq, 0, 255).astype('<u1').tobytes())
        out.extend(struct.pack('<i', len(I)))
        out.extend(I.astype('<u2').tobytes())
        return len(P), len(I) // 3

    # skeleton topology (shared)
    g_m = GL(os.path.join(ubc_dir, 'male.gltf'))
    rmap = runtime_parent_map(g_m)
    out.extend(struct.pack('<i', len(RT_BONES)))
    for b in RT_BONES:
        i = g_m.index[b]
        wstr(b); out.extend(struct.pack('<i', rmap[g_m.par[i]] if b != 'pelvis' else -1))
    report = {}
    bodies = []
    for female in (False, True):
        g, parts = load_character(os.path.join(ubc_dir, 'female.gltf' if female else 'male.gltf'),
                                  os.path.join(ubc_dir, 'hair_female.gltf' if female else 'hair_male.gltf'))
        parts = [p for p in parts if 'Eyebrows' not in p['name']]
        idle = retarget(ual, g, anims['Idle_Loop'])
        relax_fingers(g, parts, idle[1][0])
        body_rest = [p for p in parts if p['mat'].startswith('MI_Superhero')][0]
        eyes = [p for p in parts if p['mat'] == 'MI_Eyes'][0]
        img, _, _ = atlas_for(ubc_dir, female)
        img = paint_brows(img, copy.deepcopy(body_rest), eyes, female)
        lin = np.clip(img, 0, 1)                     # detail * 0.5, wanted *linear* in the shader
        srgb = np.where(lin <= 0.0031308, lin * 12.92, 1.055 * np.power(lin, 1 / 2.4) - 0.055)
        Image.fromarray(np.clip(srgb * 255 + 0.5, 0, 255).astype(np.uint8)).save(out_png.replace('.png', '_%s.png' % ('kadin' if female else 'erkek')))
        slim(g, parts, female)
        hair_extras(parts, female)
        remap_weights(g, parts)
        bodies.append((female, g, parts))
    out.extend(struct.pack('<i', len(bodies)))
    for female, g, parts in bodies:
        wstr('kadin' if female else 'erkek')
        sk = Skel(g)
        sc = CB.HUMAN_SCALE[female]                  # whole body scale (lengths, hips, speeds)
        WM, WP = sk.rest_world()
        for b in RT_BONES:
            i = g.index[b]
            Rw = WM[i] / np.linalg.norm(WM[i], axis=0, keepdims=True)
            q = m2q(to_unity_R(Rw)); p = WP[i] * np.array([-1, 1, 1]) * sc
            out.extend(struct.pack('<7f', *p, *q))
        # outfits: short and long sleeves
        out.extend(struct.pack('<i', 2))
        for long_sl in (False, True):
            ps = copy.deepcopy(parts)
            dress(ps, female, long_sl)
            wstr('uzun' if long_sl else 'kisa')
            report[('kadin' if female else 'erkek') + ('_uzun' if long_sl else '_kisa')] = pack_mesh(ps, sc)
        # clips for this body
        names = list(CLIPS) + ['Hail_Loop', 'CarSit_Idle_Loop', 'CarSit_Talking_Loop']
        derived = {'Hail_Loop': 'Idle_Loop', 'CarSit_Idle_Loop': 'Sitting_Idle_Loop', 'CarSit_Talking_Loop': 'Sitting_Talking_Loop'}
        out.extend(struct.pack('<i', len(names)))
        for nm in names:
            src = derived.get(nm, nm)
            times, Rloc, Tloc, hip_world, tWR = retarget(ual, g, anims[src])
            if nm == 'Hail_Loop':
                Rloc = hail_clip(Rloc, g, tWR)
            elif nm.startswith('CarSit'):
                # car seat: pelvis REAR_HIP_H above the floor, feet flat on it
                Rloc = leg_ik_clip(g, Tloc, Rloc, lift=car_lift(hip_world, CB.REAR_HIP_H, sc), forward=CB.REAR_FEET_FWD / sc)
            elif nm == 'Driving_Loop':
                Rloc = leg_ik_clip(g, Tloc, Rloc, lift=car_lift(hip_world, CB.DRIVER_HIP_H, sc), forward=CB.DRIVER_FEET_FWD / sc)
            F = len(times)
            loop = nm.endswith('_Loop')
            speed = SPEEDS.get(nm, 0.0) * sc
            wstr(nm)
            out.extend(struct.pack('<iBff', F, 1 if loop else 0, float(FPS), speed))
            out.extend((hip_world * np.array([-1, 1, 1]) * sc).astype('<f4').tobytes())
            WMf, WPf = sk.fk(Tloc, Rloc)
            WR = WMf / np.linalg.norm(WMf, axis=-2, keepdims=True)
            if nm in ('CarSit_Idle_Loop', 'Driving_Loop'):
                hd = (WPf[0, g.index['Head']] - WPf[0, g.index['pelvis']]) * sc
                report.setdefault('fit', {})[('kadin' if female else 'erkek', nm)] = (round(float(hd[1]), 3), round(float(hd[2]), 3))
            Q = np.zeros((F, len(RT_BONES), 4))
            for k, b in enumerate(RT_BONES):
                i = g.index[b]
                if b == 'pelvis':
                    L = WR[:, i]
                else:
                    pi = g.index[RT_BONES[rmap[g.par[i]]]]
                    L = np.transpose(WR[:, pi], (0, 2, 1)) @ WR[:, i]
                Q[:, k] = m2q(np.stack([to_unity_R(x) for x in L]))
            for f in range(1, F):
                flip = np.sum(Q[f] * Q[f - 1], -1) < 0
                Q[f, flip] *= -1
            out.extend(np.round(Q * 32767).astype('<i2').tobytes())
            report.setdefault('clips', {})[nm] = (F, round(speed, 2))
    with open(out_bytes, 'wb') as f:
        f.write(out)
    return report
