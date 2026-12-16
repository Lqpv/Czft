"""Reader for the game's model resources (.zft fragments, .zdr drawables), decoded form.

A decoded resource is its virtual block followed by its physical block. A pointer is a
u64: 0x50000000 + offset into the virtual block, or 0x60000000 + offset into the physical one.
Layout notes: vicerpf docs/FORMAT.md "Models" (MIT, Ethan Aldrich), checked here on real files.
"""
import struct

VBASE = 0x50000000
PBASE = 0x60000000


class Res:
    def __init__(self, data, virt):
        self.d = data
        self.virt = virt
        self.phys = len(data) - virt

    def off(self, p):
        """File offset of pointer p, or None."""
        if VBASE <= p < VBASE + self.virt:
            return p - VBASE
        if PBASE <= p < PBASE + self.phys:
            return self.virt + (p - PBASE)
        return None

    def u8(self, o): return self.d[o]
    def u16(self, o): return struct.unpack_from('<H', self.d, o)[0]
    def i16(self, o): return struct.unpack_from('<h', self.d, o)[0]
    def u32(self, o): return struct.unpack_from('<I', self.d, o)[0]
    def u64(self, o): return struct.unpack_from('<Q', self.d, o)[0]
    def f32(self, o, n=1): return struct.unpack_from('<%df' % n, self.d, o)

    def ptr(self, o):
        return self.off(self.u64(o))

    def cstr(self, o):
        e = self.d.index(b'\0', o)
        return self.d[o:e].decode('latin1')


class Geometry:
    pass


def read_decl(r, o):
    """52 slots: u32 offsets at +0, u8 sizes at +0xD0, u8 formats at +0x104."""
    offs = struct.unpack_from('<52I', r.d, o)
    sizes = r.d[o + 0xD0:o + 0xD0 + 52]
    fmts = r.d[o + 0x104:o + 0x104 + 52]
    return [(s, offs[s], sizes[s], fmts[s]) for s in range(52) if fmts[s]]


def read_buffer(r, o):
    """Buffer object: +0x08 u32 length in units, +0x0C u16 (low 12 bits: bytes a unit), +0x18 data."""
    n = r.u32(o + 8)
    unit = r.u16(o + 0xC) & 0xFFF
    data = r.ptr(o + 0x18)
    return data, n * unit


def read_geometry(r, o):
    g = Geometry()
    g.at = o
    g.vb = r.ptr(o + 0x08)
    g.vdata, g.vlen = read_buffer(r, g.vb)
    g.decl_at = r.ptr(g.vb + 0x40)
    g.decl = read_decl(r, g.decl_at)
    g.ml = r.ptr(o + 0x40)
    g.ml_buf = r.ptr(g.ml)
    g.ml_count, g.ml_tris = r.u16(g.ml + 8), r.u16(g.ml + 10)
    g.mdata, g.mlen = read_buffer(r, g.ml_buf)
    return g


def streams(r, g):
    """The vertex data's streams: {slot: (offset, size, format)}, the vertex count, and the header
    entries (index, code) by slot. A stream runs to the next one; each is padded to 4 bytes."""
    slot = {s: (off, size, fmt) for s, off, size, fmt in g.decl}
    order = sorted(slot, key=lambda s: slot[s][0])
    off, size, _ = slot[0]
    nxt = slot[order[1]][0] if len(order) > 1 else g.vlen
    count = (nxt - off) // size
    for s in order:                       # the padding hides up to 3 bytes: take the largest count that fits all
        o, sz, _ = slot[s]
        i = order.index(s)
        end = slot[order[i + 1]][0] if i + 1 < len(order) else g.vlen
        count = min(count, (end - o) // sz)
    head = {}
    for i in range(23):
        v = r.u32(g.vdata + i * 4)
        if v:
            o = (v >> 8) * 2
            for s in slot:
                if slot[s][0] == o:
                    head[s] = (i, v & 0xFF)
    return slot, count, head


def raw_stream(r, g, slot, count, s):
    off, size, _ = slot[s]
    return r.d[g.vdata + off:g.vdata + off + count * size]


AXES = {0: (2, 1, 0), 1: (2, 0, 1), 2: (0, 1, 2)}


def positions(r, g, slot=None, count=None):
    """Vertex positions of a geometry as a list of (x, y, z)."""
    d = r.d
    if slot is None:
        slot, count, _ = streams(r, g)
    off, size, fmt = slot[0]
    base = g.vdata
    out = []
    if size == 8 and fmt == 0x10:
        o3 = struct.unpack_from('<3f', d, base + 0x60)      # offsets and scales go by field, not by axis
        mode = struct.unpack_from('<I', d, base + 0x6C)[0]
        s3 = struct.unpack_from('<3f', d, base + 0x70)
        ax, bx, cx = AXES[mode]
        for w in struct.unpack_from('<%dQ' % count, d, base + off):
            v = [0.0, 0.0, 0.0]
            v[ax] = ((w >> 8) & 0xFFFFFF) * s3[0] + o3[0]
            v[bx] = (((w >> 32) & 0xFFFF) << 8 | (w & 0xFF)) * s3[1] + o3[1]
            v[cx] = (w >> 48) * s3[2] + o3[2]
            out.append(tuple(v))
    elif size == 12 and fmt == 6:
        fl = struct.unpack_from('<%df' % (count * 3), d, base + off)
        out = [fl[i:i + 3] for i in range(0, count * 3, 3)]
    else:
        raise ValueError('position size %d format %#x' % (size, fmt))
    return out


class Meshlets:
    pass


def meshlets(r, g):
    """The meshlet data of a geometry: header, 16-byte records, triangles (vertex number triples),
    and the u16 a meshlet that follows the references when the header's bit 0x4000 is set."""
    d = r.d
    b = g.mdata
    m = Meshlets()
    m.count, m.flags, ntri, nref = struct.unpack_from('<HHII', d, b)
    m.recs = [d[b + 12 + i * 16:b + 28 + i * 16] for i in range(m.count)]
    tri_at = b + 12 + m.count * 16
    ref_at = tri_at + ntri * 4
    words = struct.unpack_from('<%dI' % ntri, d, tri_at)
    m.refs = struct.unpack_from('<%dH' % nref, d, ref_at)
    m.tail = struct.unpack_from('<%dH' % m.count, d, ref_at + nref * 2) if m.flags & 0x4000 else None
    first = [struct.unpack_from('<HH', rec, 4) for rec in m.recs]
    m.groups = [[] for _ in range(m.count)]         # triangles of each meshlet, as vertex numbers
    for w in words:
        k = w >> 21
        base = first[k][0]
        m.groups[k].append((m.refs[base + (w & 0x7F)], m.refs[base + ((w >> 7) & 0x7F)], m.refs[base + ((w >> 14) & 0x7F)]))
    m.tris = [t for grp in m.groups for t in grp]
    return m


def loose_header(rsc):
    """The 16-byte header of a loose resource file (the game's own builder 0x1428CED60):
    'RSC8', (phys & 0xF) + 0x1F00 + (virt & 0xF) * 16, then the two size words of the location."""
    u0, u1 = struct.unpack_from('<II', rsc, 0)
    return struct.pack('<4sIII', b'RSC8', (u1 & 0xF) + 0x1F00 + (u0 & 0xF) * 0x10, u0, u1)


def write_loose(path, data, rsc):
    """A loose resource file: the header, then the virtual and physical blocks as they are in
    memory (the game's raw streamer reads each memory block straight from the file)."""
    with open(path, 'wb') as f:
        f.write(loose_header(rsc))
        f.write(data)


def drawables(r):
    """Offsets of a fragment's drawable (root +0x18)."""
    return [r.ptr(0x18)]


def geometries(r, dr, lod=0):
    """(model number, geometry number, shader index, Geometry) of a drawable's model list."""
    lp = r.ptr(dr + 0x50 + lod * 8)
    if lp is None:
        return []
    mp, n = r.ptr(lp), r.u16(lp + 8)
    out = []
    for i in range(n):
        m = r.ptr(mp + i * 8)
        gp, gn, sh = r.ptr(m + 8), r.u16(m + 0x10), r.ptr(m + 0x20)
        for k in range(gn):
            g = read_geometry(r, r.ptr(gp + k * 8))
            g.model, g.index, g.shader, g.model_at = i, k, r.u16(sh + k * 2), m
            out.append(g)
    return out


# ---------------------------------------------------------------- writing

def pack_positions(points):
    """Packed positions (size 8, format 0x10) of points: the stream, and the 0x20 bytes that go at
    +0x60 of the vertex data (three offsets, the axis word, three scales, 4.0). The thinnest axis
    takes the 16-bit field."""
    lo = [min(p[a] for p in points) for a in range(3)]
    hi = [max(p[a] for p in points) for a in range(3)]
    ext = [hi[a] - lo[a] for a in range(3)]
    thin = min(range(3), key=lambda a: ext[a])
    mode = {0: 0, 1: 1, 2: 2}[thin]                 # the axis of field C
    ax, bx, cx = AXES[mode]
    bits = (0xFFFFFF, 0xFFFFFF, 0xFFFF)
    axes = (ax, bx, cx)
    sc = [struct.unpack('<f', struct.pack('<f', max(ext[axes[i]], 1e-6) / bits[i]))[0] for i in range(3)]
    of = [struct.unpack('<f', struct.pack('<f', lo[axes[i]]))[0] for i in range(3)]
    out = bytearray()
    for p in points:
        f = [min(bits[i], max(0, int(round((p[axes[i]] - of[i]) / sc[i])))) for i in range(3)]
        out += struct.pack('<Q', (f[0] << 8) | (f[1] & 0xFF) | ((f[1] >> 8) << 32) | (f[2] << 48))
    return bytes(out), struct.pack('<3fI3ff', of[0], of[1], of[2], mode, sc[0], sc[1], sc[2], 4.0)


def half_up(x):
    """The smallest half float not below x, as its 16 bits."""
    h = struct.unpack('<H', struct.pack('<e', x))[0]
    while struct.unpack('<e', struct.pack('<H', h))[0] < x:
        h += 1
    return h


class Part:
    """A geometry in a form that can be changed and written back: its streams as bytes (one per
    slot, `count` vertices each), its triangles as vertex number triples, and its positions."""

    @classmethod
    def read(cls, r, g):
        p = cls()
        p.slot, p.count, p.head = streams(r, g)
        p.raw = {s: raw_stream(r, g, p.slot, p.count, s) for s in p.slot}
        p.first = p.slot[0][0]                                   # 0x80 packed, 0x60 floats
        p.header = bytes(r.d[g.vdata:g.vdata + p.first])
        p.points = positions(r, g, p.slot, p.count)
        m = meshlets(r, g)
        p.tris = m.tris
        p.ml_flags = m.flags
        p.changed = False
        return p

    def bones(self):
        """The one bone number of each vertex, or None when vertices are not bound to one bone."""
        if 20 not in self.slot or self.slot[20][1] not in (1, 2):
            return None
        raw = self.raw[20]
        return list(raw) if self.slot[20][1] == 1 else list(struct.unpack('<%dH' % self.count, raw))

    def bones_any(self):
        """The first bone number of each vertex, whatever the form, or None without bones."""
        if 20 not in self.slot:
            return None
        size, raw = self.slot[20][1], self.raw[20]
        if size == 1:
            return list(raw)
        if size == 2:
            return list(struct.unpack('<%dH' % self.count, raw))
        if size == 4:
            return list(raw[0::4])
        if size == 8:
            return list(struct.unpack('<%dH' % (self.count * 4), raw)[0::4])
        if size == 16:
            return [w & 0xFFF for w in struct.unpack('<%dI' % (self.count * 4), raw)[0::4]]
        return None

    def keep(self, want):
        """Keeps the triangles for which want(a, b, c points) holds, and drops unused vertices."""
        tris = [t for t in self.tris if want(*(self.points[v] for v in t))]
        used = sorted(set(v for t in tris for v in t))
        new = {v: i for i, v in enumerate(used)}
        self.raw = {s: b''.join(self.raw[s][v * self.slot[s][1]:(v + 1) * self.slot[s][1]] for v in used) for s in self.slot}
        self.points = [self.points[v] for v in used]
        self.tris = [(new[a], new[b], new[c]) for a, b, c in tris]
        self.count = len(used)
        self.changed = True

    def blob(self):
        """The vertex data, and each slot's offset in it."""
        order = sorted(self.slot, key=lambda s: self.slot[s][0])
        out = bytearray(self.header)
        offs = {}
        for s in order:
            offs[s] = len(out)
            out += self.raw[s]
            out += b'\0' * (-len(out) % 4)
        for s, (i, code) in self.head.items():
            struct.pack_into('<I', out, i * 4, (offs[s] // 2) << 8 | code)
        return bytes(out), offs

    def meshlet_data(self):
        """The meshlet data: groups of up to 128 triangles on up to 128 vertices, in the triangles'
        order. Returns the bytes, the meshlet count, the triangle count and the reference count."""
        if self.count > 0x10000:
            raise ValueError('a part holds at most 65,536 vertices; this one has %d' % self.count)
        groups = []
        cur, local = [], {}
        for t in self.tris:
            new = [v for v in dict.fromkeys(t) if v not in local]
            if len(cur) == 128 or len(local) + len(new) > 128:
                groups.append((cur, local))
                cur, local = [], {}
                new = list(dict.fromkeys(t))
            for v in new:
                local[v] = len(local)
            cur.append(t)
        if cur:
            groups.append((cur, local))
        if len(groups) > 2047:
            raise ValueError('a part holds at most 2,047 meshlets; this one needs %d' % len(groups))
        bones = self.bones()
        recs, words, refs, tail = bytearray(), [], [], []
        for k, (tris, local) in enumerate(groups):
            vs = list(local)
            pts = [self.points[v] for v in vs]
            lo = [min(p[a] for p in pts) for a in range(3)]
            hi = [max(p[a] for p in pts) for a in range(3)]
            q = [min(4095, max(0, int(round((lo[a] + hi[a]) / 2 * 16)) + 2048)) for a in range(3)]
            c = [(q[a] - 2048) / 16 for a in range(3)]
            rad = max(((p[0] - c[0]) ** 2 + (p[1] - c[1]) ** 2 + (p[2] - c[2]) ** 2) ** 0.5 for p in pts)
            recs += struct.pack('<HHHHII', (len(vs) - 1) | (len(tris) - 1) << 7, half_up(rad * 1.001 + 1e-4),
                                len(refs) & 0xFFFF, len(words) & 0xFFFF, q[0] | q[1] << 12, q[2])
            for a, b, c2 in tris:
                words.append(local[a] | local[b] << 7 | local[c2] << 14 | k << 21)
            refs += vs
            if bones is not None:
                bs = set(bones[v] for v in vs)
                tail.append(next(iter(bs)) if len(bs) == 1 else 0xFFFF)
            else:
                tail.append(0xFFFF)
        out = bytearray(struct.pack('<HHII', len(groups), self.ml_flags, len(words), len(refs)))
        out += recs
        out += struct.pack('<%dI' % len(words), *words)
        out += struct.pack('<%dH' % len(refs), *refs)
        if self.ml_flags & 0x4000:
            out += struct.pack('<%dH' % len(tail), *tail)
        out += b'\0' * (-len(out) % 16)
        return bytes(out), len(groups), len(words), len(refs)

    def box(self):
        return ([min(p[a] for p in self.points) for a in range(3)], [max(p[a] for p in self.points) for a in range(3)])


def rebuild(data, virt, rsc, parts):
    """A new resource from an old one and its geometries' parts ({geometry offset: (Geometry, Part)},
    every geometry of the file): the virtual block patched, the physical block laid out again.
    Returns the decoded bytes and the 20-byte location record with the new sizes."""
    v = bytearray(data[:virt])
    r = Res(data, virt)
    items = []                                      # (bytes, pointer field offset, length field offset)
    for at, (g, p) in parts.items():
        blob, offs = p.blob()
        md, nm, nt, nr = p.meshlet_data()
        items.append((blob, g.vb + 0x18, g.vb + 0x08))
        items.append((md, g.ml_buf + 0x18, g.ml_buf + 0x08))
        for s, o in offs.items():
            struct.pack_into('<I', v, g.decl_at + s * 4, o)
        old = struct.unpack_from('<HHBHB', v, g.ml + 8)           # count, triangles, flag, references, flag
        if nt > 0xFFFF or nr > 0xFFFF:
            raise ValueError('a part holds at most 65,535 triangles and references (%d, %d)' % (nt, nr))
        struct.pack_into('<HHBHB', v, g.ml + 8, nm, nt, old[2], nr, old[4])
    items.sort(key=lambda it: -len(it[0]))
    # Pages: the size's whole 64 KiB, then the rest. Nothing may cross that line, so the small
    # things that fit in under 64 KiB go last, after padding.
    tail, tail_len = [], 0
    while items and tail_len + len(items[-1][0]) + 16 < 0xF000:
        it = items.pop()
        tail.insert(0, it)
        tail_len += len(it[0]) + (-len(it[0]) % 16)
    phys = bytearray()
    def put(group):
        for b, pf, lf in group:
            phys.extend(b'\0' * (-len(phys) % 16))
            struct.pack_into('<Q', v, pf, PBASE + len(phys))
            unit = struct.unpack_from('<H', v, lf + 4)[0] & 0xFFF
            assert len(b) % unit == 0
            struct.pack_into('<I', v, lf, len(b) // unit)
            phys.extend(b)
    put(items)
    phys.extend(b'\0' * (-len(phys) % 0x10000))
    put(tail)
    phys.extend(b'\0' * (-len(phys) % 16))
    if len(phys) % 0x10000 == 0:
        phys.extend(b'\0' * 16)
    # bounds: each model's boxes (the whole, then one a geometry), then the drawable's
    models = {}
    for at, (g, p) in parts.items():
        models.setdefault(g.model_at, []).append((g, p))
    lo_all, hi_all = [1e30] * 3, [-1e30] * 3
    for m, gps in models.items():
        b = r.ptr(m + 0x18)
        n = r.u16(m + 0x10)
        boxes = {g.index: p.box() for g, p in gps}
        lo = [min(bx[0][a] for bx in boxes.values()) for a in range(3)]
        hi = [max(bx[1][a] for bx in boxes.values()) for a in range(3)]
        lo_all = [min(lo_all[a], lo[a]) for a in range(3)]
        hi_all = [max(hi_all[a], hi[a]) for a in range(3)]
        if any(p.changed for g, p in gps) and b is not None:
            rows = [(lo, hi)] + [boxes[i] for i in range(n)] if n > 1 else [(lo, hi)]
            for i, (l, h) in enumerate(rows):
                struct.pack_into('<4f4f', v, b + i * 32, l[0], l[1], l[2], l[0], h[0], h[1], h[2], h[0])
    out = bytes(v) + bytes(phys)
    u0, u1 = struct.unpack_from('<II', rsc, 0)
    new_rsc = struct.pack('<II', u0, len(phys) | (u1 & 0xF)) + rsc[8:]
    pm = r.ptr(8)
    pages = (1 if len(phys) & 0xFFFF == 0 or len(phys) < 0x10000 else 2)
    out = out[:pm + 9] + bytes([pages]) + out[pm + 10:]
    return out, new_rsc, (lo_all, hi_all)


# ---------------------------------------------------------------- skeleton

def qmul_vec(q, v):
    x, y, z, w = q
    tx = 2 * (y * v[2] - z * v[1]); ty = 2 * (z * v[0] - x * v[2]); tz = 2 * (x * v[1] - y * v[0])
    return (v[0] + w * tx + (y * tz - z * ty), v[1] + w * ty + (z * tx - x * tz), v[2] + w * tz + (x * ty - y * tx))


def qmul(a, b):
    ax, ay, az, aw = a; bx, by, bz, bw = b
    return (aw * bx + ax * bw + ay * bz - az * by, aw * by - ax * bz + ay * bw + az * bx,
            aw * bz + ax * by - ay * bx + az * bw, aw * bw - ax * bx - ay * by - az * bz)


def bones(r, dr):
    """The drawable's bones: list of (name, parent, model-space position, model-space rotation)."""
    sk = r.ptr(dr + 0x18)
    if sk is None:
        return []
    n = r.u16(sk + 0x6C)
    bp = r.ptr(sk + 0x28)
    out = []
    for i in range(n):
        b = bp + i * 0x50
        q = r.f32(b, 4); t = r.f32(b + 0x10, 3)
        parent = struct.unpack_from('<h', r.d, b + 0x46)[0]
        np_ = r.ptr(b + 0x30)
        name = r.cstr(np_) if np_ is not None else ''
        if parent >= 0:
            pn, pp, pt, pq = out[parent]
            rt = qmul_vec(pq, t)
            pos = (pt[0] + rt[0], pt[1] + rt[1], pt[2] + rt[2]); rot = qmul(pq, q)
        else:
            pos, rot = t, q
        out.append((name, parent, pos, rot))
    return out
