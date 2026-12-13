"""import_obj.py <decoded .zft.bin> <its .json> <model.obj> <out .zft> [--keep-missing]

Puts the parts of a Wavefront OBJ into a car file. An OBJ object named m<model>_g<geometry>...
(as export_obj.py names them, Blender's .001 endings allowed) takes the place of that part.
Parts the OBJ does not name are emptied, unless --keep-missing keeps the stock ones.

What a new vertex gets: its position, normal and first texture coordinates from the OBJ; the rest
(bone, colours, other texture coordinates, tangent's sign, slot 33) from the nearest stock vertex of
the same part, so doors, bonnet and boot stay on their hinges when the new shape is near the old.
"""
import sys, os, json, struct, math, re
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import zft


def read_obj(path):
    objs = {}
    v, vt, vn = [], [], []
    cur = None
    group = ''
    for line in open(path, encoding='utf-8', errors='replace'):
        t = line.split()
        if not t:
            continue
        k = t[0]
        if k == 'v':
            v.append(tuple(float(x) for x in t[1:4]))
        elif k == 'vt':
            vt.append((float(t[1]), float(t[2]) if len(t) > 2 else 0.0))
        elif k == 'vn':
            vn.append(tuple(float(x) for x in t[1:4]))
        elif k in ('o', 'g'):
            name = ' '.join(t[1:])
            m = re.match(r'm(\d+)_g(\d+)', name)
            cur = objs.setdefault((int(m.group(1)), int(m.group(2))), []) if m else None
            group = name
            if not m:
                print('skipped object (no m<model>_g<geometry> name):', name)
        elif k == 'f' and cur is not None:
            corners = []
            for c in t[1:]:
                p = c.split('/')
                vi = int(p[0]); ti = int(p[1]) if len(p) > 1 and p[1] else 0; ni = int(p[2]) if len(p) > 2 and p[2] else 0
                corners.append((vi if vi > 0 else len(v) + vi + 1, ti if ti >= 0 else len(vt) + ti + 1, ni if ni >= 0 else len(vn) + ni + 1))
            for i in range(1, len(corners) - 1):
                cur.append((corners[0], corners[i], corners[i + 1], group))
    return objs, v, vt, vn


class Grid:
    def __init__(self, pts):
        self.pts = pts
        lo = [min(p[a] for p in pts) for a in range(3)]
        hi = [max(p[a] for p in pts) for a in range(3)]
        vol = max((hi[0] - lo[0]) * (hi[1] - lo[1]) * (hi[2] - lo[2]), 1e-9)
        self.c = max((vol / len(pts) * 4) ** (1 / 3), 1e-4)
        self.cells = {}
        for i, p in enumerate(pts):
            self.cells.setdefault(self.key(p), []).append(i)

    def key(self, p):
        return (int(math.floor(p[0] / self.c)), int(math.floor(p[1] / self.c)), int(math.floor(p[2] / self.c)))

    def ties(self, i, eps=1e-5):
        """Stock vertices at the place of vertex i (split vertices share one)."""
        q = self.pts[i]
        return [k for k in self.cells.get(self.key(q), ()) if abs(self.pts[k][0] - q[0]) < eps and abs(self.pts[k][1] - q[1]) < eps and abs(self.pts[k][2] - q[2]) < eps]

    def nearest(self, p):
        kx, ky, kz = self.key(p)
        best, bd = None, 1e30
        r = 0
        while True:
            for x in range(kx - r, kx + r + 1):
                for y in range(ky - r, ky + r + 1):
                    for z in range(kz - r, kz + r + 1):
                        if max(abs(x - kx), abs(y - ky), abs(z - kz)) != r:
                            continue
                        for i in self.cells.get((x, y, z), ()):
                            q = self.pts[i]
                            d = (q[0] - p[0]) ** 2 + (q[1] - p[1]) ** 2 + (q[2] - p[2]) ** 2
                            if d < bd:
                                best, bd = i, d
            if best is not None and math.sqrt(bd) <= r * self.c:
                return best
            r += 1
            if r > 4096:
                return best


def oct_word(n, old):
    """A unit normal as format 0x29 (10-bit octahedral map, bit 31 set); bits 20 to 30 from old."""
    x, y, z = n
    s = abs(x) + abs(y) + abs(z) or 1.0
    x, y, z = x / s, y / s, z / s
    if z < 0:
        x, y = (1 - abs(y)) * (1 if x >= 0 else -1), (1 - abs(x)) * (1 if y >= 0 else -1)
    fx = min(1023, max(0, int(round((x + 1) / 2 * 1023))))
    fy = min(1023, max(0, int(round((y + 1) / 2 * 1023))))
    return (old & 0x7FF00000) | 0x80000000 | fx | fy << 10


def face_normal(a, b, c):
    u = (b[0] - a[0], b[1] - a[1], b[2] - a[2]); w = (c[0] - a[0], c[1] - a[1], c[2] - a[2])
    return (u[1] * w[2] - u[2] * w[1], u[2] * w[0] - u[0] * w[2], u[0] * w[1] - u[1] * w[0])


def unit(n):
    l = math.sqrt(n[0] ** 2 + n[1] ** 2 + n[2] ** 2)
    return (n[0] / l, n[1] / l, n[2] / l) if l > 1e-20 else (0.0, 0.0, 1.0)


def set_bone(p, raw, i, bone):
    """Binds vertex i to one bone alone, in whatever form the part keeps its bones."""
    size, fmt = p.slot[20][1], p.slot[20][2]
    if size == 1:
        if bone > 255:
            return
        raw[20][i] = bone
    elif size == 2:
        struct.pack_into('<H', raw[20], i * 2, bone)
    elif size == 4:
        if bone > 255:
            return
        raw[20][i * 4:i * 4 + 4] = bytes((bone, 0, 0, 0))
    elif size == 8:
        struct.pack_into('<4H', raw[20], i * 8, bone, 0, 0, 0)
    elif size == 16:
        old = struct.unpack_from('<I', raw[20], i * 16)[0]
        struct.pack_into('<4I', raw[20], i * 16, (old & ~0xFFF) | bone, 0, 0, 0)
    if 16 in p.slot and p.slot[16][1] == 4:
        raw[16][i * 4:i * 4 + 4] = bytes((255, 0, 0, 0))
    for s in (17, 21):
        if s in p.slot:
            raw[s][i * p.slot[s][1]:(i + 1) * p.slot[s][1]] = bytes(p.slot[s][1])


def stock_normals(p):
    import export_obj
    return export_obj.normals(p)


def stock_uvs(p):
    import export_obj
    return export_obj.uvs(p)


def fill(p, faces, V, VT, VN, ctx=None):
    """Replaces a Part's vertices and triangles with an OBJ object's."""
    stock = p.points
    grid = Grid(stock) if stock else None
    index, corners = {}, []
    tris = []
    corner_group = []
    for f in faces:
        t = []
        for c in f[:3]:
            if c not in index:
                index[c] = len(corners)
                corners.append(c)
                corner_group.append(f[3])
            t.append(index[c])
        tris.append(tuple(t))
    pts = [V[c[0] - 1] for c in corners]
    # normals: the OBJ's, else the faces' sum
    if all(c[2] for c in corners):
        nrm = [unit(VN[c[2] - 1]) for c in corners]
    else:
        acc = [[0.0, 0.0, 0.0] for _ in corners]
        for a, b, c in tris:
            n = face_normal(pts[a], pts[b], pts[c])
            for i in (a, b, c):
                acc[i][0] += n[0]; acc[i][1] += n[1]; acc[i][2] += n[2]
        nrm = [unit(n) for n in acc]
    near = [grid.nearest(q) for q in pts] if grid else [0] * len(pts)
    near_skin = {}
    # among stock vertices at one place, the one whose normal and texture place are nearest
    sn = stock_normals(p)
    su = stock_uvs(p)
    for i, k in enumerate(near):
        if grid is None:
            break
        tie = grid.ties(k)
        if len(tie) < 2:
            continue
        uv = VT[corners[i][1] - 1] if corners[i][1] and su else None
        def score(t):
            sc = 0.0
            if sn:
                sc -= sum(a * b for a, b in zip(sn[t], nrm[i]))
            if uv:
                sc += abs(su[t][0] - uv[0]) + abs(su[t][1] - uv[1])
            return sc
        near[i] = min(tie, key=score)
    # bones. A group named ...__rigid_<kind> moves as one piece on the bone of that kind (door, boot,
    # bonnet) nearest to most of its points; other vertices may not take a moving part's bone.
    skin = [s for s in (16, 17, 20, 21) if s in p.slot]
    forced = {}                                  # vertex -> bone number
    if ctx and skin:
        groups = {}
        for i, gname in enumerate(corner_group):
            m = re.search(r'__rigid_([a-z]+)', gname)
            if m:
                groups.setdefault((gname, m.group(1)), []).append(i)
        for (gname, kind), members in groups.items():
            g = ctx['kinds'].get(kind)
            if not g:
                continue
            votes = {}
            for i in members[::max(1, len(members) // 300)]:
                b_ = g['bone'][g['grid'].nearest(pts[i])]
                votes[b_] = votes.get(b_, 0) + 1
            bone = max(votes, key=votes.get)
            print('   %s -> %s' % (gname.split('__')[1], ctx['names'][bone]))
            for i in members:
                forced[i] = bone
        bones_now = p.bones_any()
        if bones_now is not None:
            allowed = [k for k in range(p.count) if not ctx['moving'](bones_now[k])]
            agrid = Grid([stock[k] for k in allowed]) if allowed else None
            for i in range(len(pts)):
                if i in forced:
                    continue
                if ctx['moving'](bones_now[near[i]]):
                    if agrid:
                        near_skin[i] = allowed[agrid.nearest(pts[i])]
                    else:
                        forced[i] = ctx['still']
    raw = {}
    for s, (off, size, fmt) in p.slot.items():
        old = p.raw[s]
        src = [near_skin.get(i, near[i]) if s in skin else near[i] for i in range(len(near))] if grid else near
        raw[s] = bytearray(b''.join(old[i * size:(i + 1) * size] for i in src))
    for i, bone in forced.items():
        set_bone(p, raw, i, bone)
    # position
    off, size, fmt = p.slot[0]
    if size == 8 and fmt == 0x10:
        stream, head = zft.pack_positions(pts)
        raw[0] = bytearray(stream)
        h = bytearray(p.header)
        h[0x60:0x80] = head
        p.header = bytes(h)
    elif size == 12 and fmt == 6:
        raw[0] = bytearray(struct.pack('<%df' % (len(pts) * 3), *[x for q in pts for x in q]))
    # normal
    if 4 in p.slot and p.slot[4][1] == 4 and p.slot[4][2] == 0x29:
        for i, n in enumerate(nrm):
            struct.pack_into('<I', raw[4], i * 4, oct_word(n, struct.unpack_from('<I', raw[4], i * 4)[0]))
    # first texture coordinates
    if 28 in p.slot and all(c[1] for c in corners):
        size = p.slot[28][1]
        for i, c in enumerate(corners):
            u, v = VT[c[1] - 1]
            if size == 4:
                struct.pack_into('<hh', raw[28], i * 4, max(-32768, min(32767, int(round(u * 8192)))), max(-32768, min(32767, int(round((1 - v) * 8192)))))
            elif size == 8:
                struct.pack_into('<ff', raw[28], i * 8, u, 1 - v)
    p.raw = {s: bytes(b) for s, b in raw.items()}
    p.points = pts
    p.tris = tris
    p.count = len(pts)
    p.changed = True


def main(src, meta, obj, out, keep_missing=False, keep=(), flat=()):
    d = open(src, 'rb').read()
    j = json.load(open(meta))
    rsc = bytes.fromhex(j['rsc'])
    r = zft.Res(d, j['virt'])
    objs, V, VT, VN = read_obj(obj)
    dr = zft.drawables(r)[0]
    names = [b[0] for b in zft.bones(r, dr)]
    KINDS = {'door': r'^door_[dp]side_[fr]$', 'boot': r'^boot(_?mesh)?$', 'bonnet': r'^bonnet(_?mesh)?$'}
    MOVING = r'^(door_[dp]side_[fr]|doorcard_.*|boot(_?mesh)?|window_[lr][fr])$'
    geoms = zft.geometries(r, dr)
    stock = [(g, zft.Part.read(r, g)) for g in geoms]
    kinds = {}
    for kind, rx in KINDS.items():
        pts_, bone_ = [], []
        for g, q in stock:
            bb = q.bones_any()
            if bb is None:
                continue
            for k in range(q.count):
                if re.match(rx, names[bb[k]] if bb[k] < len(names) else ''):
                    pts_.append(q.points[k]); bone_.append(bb[k])
        if pts_:
            kinds[kind] = {'grid': Grid(pts_), 'bone': bone_}
    moving = [bool(re.match(MOVING, n)) for n in names]
    still = names.index('bodyshell') if 'bodyshell' in names else 0
    ctx = {'names': names, 'kinds': kinds, 'moving': lambda b: b < len(moving) and moving[b], 'still': still}
    # flat texture places: every vertex of those parts takes the texture coordinates of one stock
    # vertex (the one of part <from> nearest a point): one plain spot of the texture
    flat_uv = {}
    for spec in flat:
        targets, src_part, at = spec.split('@')
        sp = next(q for g, q in stock if '%d.%d' % (g.model, g.index) == src_part)
        at = tuple(float(x) for x in at.split(','))
        k = min(range(sp.count), key=lambda i: sum((sp.points[i][a] - at[a]) ** 2 for a in range(3)))
        for t in targets.split(','):
            flat_uv[t] = {s_: sp.raw[s_][k * sp.slot[s_][1]:(k + 1) * sp.slot[s_][1]] for s_ in (24, 25, 28, 29, 30, 31) if s_ in sp.slot}
        print(' flat texture place from part %s at %s' % (src_part, [round(x, 2) for x in sp.points[k]]))
    parts = {}
    for g, p in stock:
        key = (g.model, g.index)
        if key in objs and objs[key]:
            print(' part %d.%d' % key)
            fill(p, objs[key], V, VT, VN, ctx)
            fl = flat_uv.get('%d.%d' % key)
            if fl:
                for s_, b in fl.items():
                    if s_ in p.slot and p.slot[s_][1] == len(b):
                        p.raw[s_] = b * p.count
        elif not keep_missing and '%d.%d' % key not in keep:
            p.keep(lambda a, b, c: False)
        parts[g.at] = (g, p)
    empty = [k for k, (g, p) in parts.items() if p.count == 0]
    for k in empty:                      # an empty part keeps one hidden triangle: the game's lists stay whole
        g, p = parts[k]
        p.points = [(0.0, 0.0, 0.0)] * 3
        p.raw = {s: b'\0' * (sz * 3) for s, (o, sz, f) in p.slot.items()}
        if p.slot[0][1] == 8:
            stream, head = zft.pack_positions(p.points)
            p.raw[0] = stream
            h = bytearray(p.header); h[0x60:0x80] = head; p.header = bytes(h)
        p.tris = [(0, 1, 2)]
        p.count = 3
    data, new_rsc, box = zft.rebuild(d, j['virt'], rsc, parts)
    zft.write_loose(out, data, new_rsc)
    used = sum(1 for k in objs if objs[k])
    print('parts from the OBJ: %d, size %.1f MB, box %s' % (used, os.path.getsize(out) / 1e6, [[round(x, 3) for x in b] for b in box]))


if __name__ == '__main__':
    a = [x for x in sys.argv[1:] if not x.startswith('--')]
    keep = next((x.split('=', 1)[1].split(',') for x in sys.argv if x.startswith('--keep=')), ())
    flat = [x.split('=', 1)[1] for x in sys.argv if x.startswith('--flat-uv=')]
    main(*a[:4], keep_missing='--keep-missing' in sys.argv, keep=set(keep), flat=flat)
