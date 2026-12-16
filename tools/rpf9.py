"""Reader for the game's RPF9 archives (Xbox Series 1.0.2.1).

Keys and cipher tables are read from the user's own game executable at run time; nothing
of the game is stored here. Format notes: vicerpf docs/FORMAT.md (MIT, Ethan Aldrich).
"""
import json
import mmap
import os
import struct
import zlib

MAGIC_DEC = 0x4E3B9B8E
MAGIC_ENC = 0x2718CE5D
BLOB_LEN = 4340

COL_CIPHER = 0x286030A358A789FB
COL_LOC = 0x33F70DFAF2C50989
COL_LOC_RSC = 0xBA180AFB232D1B4B
COL_LOC_ALT = 0x4EAA16DD829995BC
COL_NAME = 0x73BCB72DCE74F11F
COL_HASH32 = 0xB7076B6245D35FB5
COL_CHUNKS = 0xE0C12D7A5D4884C5

M64 = (1 << 64) - 1


def joaat(s):
    h = 0
    for c in s.lower().encode():
        h = (h + c) & 0xFFFFFFFF
        h = (h + (h << 10)) & 0xFFFFFFFF
        h ^= h >> 6
    h = (h + (h << 3)) & 0xFFFFFFFF
    h ^= h >> 11
    return (h + (h << 15)) & 0xFFFFFFFF


def _rotl(x, r):
    return ((x << r) | (x >> (64 - r))) & M64


def _fmix(k):
    k ^= k >> 33
    k = (k * 0xff51afd7ed558ccd) & M64
    k ^= k >> 33
    k = (k * 0xc4ceb9fe1a85ec53) & M64
    return k ^ (k >> 33)


def name64(s):
    data = s.lower().encode()
    c1, c2 = 0x87c37b91114253d5, 0x4cf5ad432745937f
    h1 = h2 = 0
    blocks = len(data) // 16
    for i in range(blocks):
        k1, k2 = struct.unpack_from('<QQ', data, i * 16)
        h1 ^= (_rotl((k1 * c1) & M64, 31) * c2) & M64
        h1 = ((_rotl(h1, 27) + h2) * 5 + 0x52dce729) & M64
        h2 ^= (_rotl((k2 * c2) & M64, 33) * c1) & M64
        h2 = ((_rotl(h2, 31) + h1) * 5 + 0x38495ab5) & M64
    tail = data[blocks * 16:]
    k1 = int.from_bytes(tail[:8], 'little')
    k2 = int.from_bytes(tail[8:], 'little')
    if len(tail) > 8:
        h2 ^= (_rotl((k2 * c2) & M64, 33) * c1) & M64
    if tail:
        h1 ^= (_rotl((k1 * c1) & M64, 31) * c2) & M64
    h1 ^= len(data)
    h2 ^= len(data)
    h1 = (h1 + h2) & M64
    h2 = (h2 + h1) & M64
    h1, h2 = _fmix(h1), _fmix(h2)
    return (h1 + h2) & M64


class Key:
    def __init__(self, blob):
        self.magic = struct.unpack_from('<I', blob, 0)[0]
        self.rk = struct.unpack_from('<60I', blob, 4)
        self.fin = [blob[244 + t * 256:244 + (t + 1) * 256] for t in range(16)]


class Tables:
    def __init__(self, rd, o):
        self.inb = [rd[o + i * 256:o + (i + 1) * 256] for i in range(16)]
        self.t = [struct.unpack_from('<256I', rd, o + 0x1000 + i * 1024) for i in range(16)]


def rounds(block, key, ts, dec):
    inb, t, rk = ts.inb, ts.t, key.rk
    s = [(inb[4 * w][block[4 * w]] << 24 | inb[4 * w + 1][block[4 * w + 1]] << 16
          | inb[4 * w + 2][block[4 * w + 2]] << 8 | inb[4 * w + 3][block[4 * w + 3]]) ^ rk[w] for w in range(4)]
    mul, sign = (13, 3) if dec else (5, 1)
    k = 4
    for _ in range(13):
        n = []
        for c in range(4):
            acc = rk[k + c]
            for r in range(4):
                acc ^= t[(4 * c + mul * r) % 16][(s[(c + sign * r) % 4] >> (24 - 8 * r)) & 0xFF]
            n.append(acc)
        s = n
        k += 4
    out = bytearray(16)
    for i in range(16):
        c, r = i // 4, i % 4
        out[i] = key.fin[i][(s[(c + sign * r) % 4] >> (24 - 8 * r)) & 0xFF]
    return bytes(out)


def cbc_decrypt(ts, key, iv, data):
    out = bytearray(len(data))
    prev = int.from_bytes(iv, 'big')
    for o in range(0, len(data) - 15, 16):
        c = bytes(data[o:o + 16])
        p = int.from_bytes(rounds(c, key, ts, True), 'big') ^ prev
        out[o:o + 16] = p.to_bytes(16, 'big')
        prev = int.from_bytes(c, 'big')
    return out


def stripes(length, head, enc, skip, tail):
    head = min(head, length)
    end = max(length - tail, head) if length >= tail else head
    out = []
    if head:
        out.append((0, head))
    pos = head
    while enc > 0 and pos < end:
        out.append((pos, min(pos + enc, end)))
        pos += enc + skip
    if end < length:
        out.append((end, length))
    return out


def ctr_stripes(ts, key, iv, data, st):
    """data: bytearray, changed in place."""
    ivn = int.from_bytes(iv, 'big')
    for a, b in stripes(len(data), *st):
        pos = a
        while pos < b:
            ks = rounds(((ivn + pos // 16) & ((1 << 128) - 1)).to_bytes(16, 'big'), key, ts, False)
            end = min(b, (pos // 16 + 1) * 16)
            for p in range(pos, end):
                data[p] ^= ks[p % 16]
            pos = end


class Exe:
    def __init__(self, path, cache=None):
        self.path = path
        with open(path, 'rb') as f:
            head = f.read(0x1000)
            pe = struct.unpack_from('<I', head, 0x3C)[0]
            nsec = struct.unpack_from('<H', head, pe + 6)[0]
            opt = struct.unpack_from('<H', head, pe + 20)[0]
            base = struct.unpack_from('<Q', head, pe + 24 + 24)[0]
            for i in range(nsec):
                s = pe + 24 + opt + i * 40
                if head[s:s + 6] == b'.rdata':
                    vsize, va, rsize, raw = struct.unpack_from('<IIII', head, s + 8)
                    f.seek(raw)
                    self.rd = f.read(rsize)
                    self.va = base + va
                    break
            else:
                raise ValueError('no .rdata')
        rd = self.rd
        info = None
        if cache and os.path.exists(cache):
            info = json.load(open(cache))
            if info.get('size') != os.path.getsize(path):
                info = None
        if info is None:
            info = self._scan()
            info['size'] = os.path.getsize(path)
            if cache:
                json.dump(info, open(cache, 'w'))
        self.keys = {int(k): Key(rd[o:o + BLOB_LEN]) for k, o in info['keys'].items()}
        self.sets = info['sets']
        self.info = info
        self.cache = cache
        self._dec = Tables(rd, info['dec']) if 'dec' in info else None
        self._enc = Tables(rd, info['enc']) if 'enc' in info else None
        self.ivs = {int(k): bytes.fromhex(v) for k, v in info.get('ivs', {}).items()}

    def _save(self):
        if self.cache:
            json.dump(self.info, open(self.cache, 'w'))

    def _scan(self):
        rd, va = self.rd, self.va
        keys = {}
        for magic in (MAGIC_DEC, MAGIC_ENC):
            pat = struct.pack('<I', magic)
            o = rd.find(pat)
            while o >= 0:
                # a key record { tag, blob va, length } points here
                rec = struct.pack('<QQ', va + o, BLOB_LEN)
                r = rd.find(rec)
                while r >= 0:
                    if r >= 8 and r % 8 == 0:
                        tag = struct.unpack_from('<Q', rd, r - 8)[0]
                        if tag & 0xFFFFFF == 0 and (tag >> 24) & 0xFF == 2:
                            keys[tag >> 32] = o
                    r = rd.find(rec, r + 1)
                o = rd.find(pat, o + 1)
        if 0x10000001 not in keys:
            raise ValueError('no archive keys found')
        sets = []
        o = 0
        n = len(rd)
        while o + 0x1000 + 16 * 1024 <= n:
            if len(set(rd[o:o + 256])) == 256 and all(len(set(rd[o + r * 256:o + (r + 1) * 256])) == 256 for r in range(1, 16)):
                sets.append(o)
                o += 0x1000
            else:
                o += 16
        return {'keys': {str(k): v for k, v in keys.items()}, 'sets': sets}

    def key(self, kid, magic):
        k = self.keys[kid]
        if k.magic != magic:
            raise ValueError('key %08X of another kind' % kid)
        return k

    def toc_iv(self, ty, key, c0):
        if ty in self.ivs:
            return self.ivs[ty]
        rd = self.rd
        cands = [self.info['dec']] if 'dec' in self.info else self.sets
        for o in cands:
            ts = Tables(rd, o)
            d = bytes(cbc_decrypt(ts, key, bytes(16), c0))
            dn = int.from_bytes(d, 'little')
            for q in range(0, len(rd) - 16, 16):
                p = (dn ^ int.from_bytes(rd[q:q + 16], 'little')).to_bytes(16, 'little')
                if p[2:8] != b'\0' * 6 or p[10:12] != b'\0\0':
                    continue
                id0, id1 = p[0] | p[1] << 8, p[8] | p[9] << 8
                off1 = struct.unpack_from('<I', p, 12)[0]
                if 1 <= id0 <= 32 and 1 <= id1 <= 32 and 0 < off1 < 0x1000 and off1 % 8 == 0:
                    self.info['dec'] = o
                    self._dec = ts
                    self.ivs[ty] = rd[q:q + 16]
                    self.info.setdefault('ivs', {})[str(ty)] = rd[q:q + 16].hex()
                    self._save()
                    return self.ivs[ty]
        raise ValueError('no IV for TOC cipher type %d' % ty)

    def dec(self):
        return self._dec

    def enc(self, probe=None):
        if self._enc is None:
            for o in self.sets:
                ts = Tables(self.rd, o)
                if probe is None or probe(ts):
                    if probe is None:
                        continue
                    self._enc = ts
                    self.info['enc'] = o
                    self._save()
                    break
        return self._enc


def align(x, a):
    return (x + a - 1) // a * a


def chunk_desc(d, fmt):
    lo, hi, top = d & 0xFFFFFFFF, d >> 32, d >> 56
    if fmt == 2:
        pad, total = (hi >> 26) & 0xF, (d >> 28) & 0xFFFFFF0
        return (total - pad, pad, (lo & 0xFFFFFF) << 4, top >> 6)
    if fmt == 3:
        stored = 0x10000 - ((d >> 16) & 0xFFFF)
        return (stored, (d >> 16) & 0xF, 0x10000 - (lo & 0xFFFF), (top >> 4) & 3)
    if fmt == 4:
        pad, total = (hi >> 20) & 0xF, (d >> 24) & 0xFFFFFF0
        return (total - pad, pad, lo & 0xFFFFFFF, top & 3)
    raise ValueError('chunk table format %d' % fmt)


class Entry:
    __slots__ = ('name', 'hash32', 'ty', 'offset', 'stored', 'size', 'cipher', 'chunks', 'fmt', 'virt', 'rsc')

    def __repr__(self):
        return 'Entry(%016x ty=%s off=%x stored=%x size=%x virt=%x chunks=%d%s)' % (
            self.name, self.ty, self.offset, self.stored, self.size, self.virt, len(self.chunks), ' enc' if self.cipher else '')


class Archive:
    def __init__(self, exe, mm, base=0, length=None, label=''):
        self.exe, self.mm, self.base, self.label = exe, mm, base, label
        h = mm[base:base + 0x40]
        if h[:4] != b'9FPR':
            raise ValueError('%s is not an RPF9 archive' % label)
        self.h = h
        size = struct.unpack_from('<I', h, 4)[0]
        self.toc_end = struct.unpack_from('<I', h, 8)[0]
        self.ndir = struct.unpack_from('<H', h, 0x1A)[0]
        self.blen = struct.unpack_from('<I', h, 0x1C)[0]
        self.ncol, self.ntr = struct.unpack_from('<HH', h, 0x20)
        self.count = struct.unpack_from('<I', h, 0x24)[0]
        self.w = h[0x2C]
        self.crypt = h[0x2E]
        self.dlen = struct.unpack_from('<I', h, 0x30)[0]
        buf = bytearray(mm[base:base + size])
        self._decrypt(buf)
        self.toc = buf
        self._parse(buf)

    def _decrypt(self, buf):
        crypt = self.crypt
        if crypt == 0:
            return
        kid = {4: 0x10000001, 1: 1}[crypt >> 1]
        exe = self.exe
        k = exe.key(kid, MAGIC_DEC)
        iv = exe.toc_iv(crypt >> 1, k, bytes(buf[0x40:0x50]))
        a_end = 0x40 + align(self.ndir * 8, 16)
        ab_end = a_end + self.blen - self.dlen
        end = self.toc_end
        buf[0x40:ab_end] = cbc_decrypt(exe.dec(), k, iv, buf[0x40:ab_end])
        for i in range(self.ndir):
            if struct.unpack_from('<H', buf, 0x40 + i * 8)[0] == 1:
                at = a_end + struct.unpack_from('<I', buf, 0x40 + i * 8 + 4)[0]
                kid2 = struct.unpack_from('<I', buf, at)[0]
                iv2 = bytes(buf[at + 6:at + 22])
                k2 = exe.key(kid2, MAGIC_DEC)
                buf[ab_end:end] = cbc_decrypt(exe.dec(), k2, iv2, buf[ab_end:end])
                buf[end:] = cbc_decrypt(exe.dec(), k2, iv2, buf[end:])
                break

    def _parse(self, buf):
        ncol, ntr, count, w = self.ncol, self.ntr, self.count, self.w
        desc = align(0x40 + align(self.ndir * 8, 16) + self.blen, 16)
        idx = align(desc + ncol * 24, w)
        nmain = ncol - ntr
        data = align(idx + nmain * count * w, 8)
        tidx = align(self.toc_end, w)
        tdata = align(tidx + ntr * count * w, 8)
        cols = [struct.unpack_from('<QIIH', buf, desc + j * 24) for j in range(ncol)]
        self.cols = cols
        null = (1 << (8 * w)) - 1
        fmtw = {1: '<B', 2: '<H', 4: '<I'}[w]
        pos = {c[0]: j for j, c in enumerate(cols)}

        def value(e, j):
            if j is None:
                return None
            if j < nmain:
                o = idx + (e * nmain + j) * w
                vb = data
            else:
                o = tidx + (e * ntr + (j - nmain)) * w
                vb = tdata
            i = struct.unpack_from(fmtw, buf, o)[0]
            if i == null:
                return None
            return vb + cols[j][2] + i * cols[j][3]

        jn, jh, jc, jk = pos.get(COL_NAME), pos.get(COL_HASH32), pos.get(COL_CIPHER), pos.get(COL_CHUNKS)
        jl, jr, ja = pos.get(COL_LOC), pos.get(COL_LOC_RSC), pos.get(COL_LOC_ALT)
        ents = []
        for e in range(count):
            en = Entry()
            en.virt = 0
            en.rsc = None
            o = value(e, jr)
            if o is not None:
                u0, u1, u2, u3 = struct.unpack_from('<IIII', buf, o)
                en.virt = u0 & 0x7FFFFFF0
                en.offset, en.stored, en.size, ty = u3 << 4, u2 << 4, (u1 & 0xFFFFFFF0) + en.virt, buf[o + 0x10]
                en.rsc = bytes(buf[o:o + 20])
            else:
                o = value(e, jl)
                if o is not None:
                    q0, q1, q2 = struct.unpack_from('<QQQ', buf, o)
                    en.offset, en.stored, en.size, ty = (q0 & 0xFFFFFFFFFF) << 4, (q1 & 0xFFFFFFFFFF) << 4, q2 & 0xFFFFFFFFFFF, buf[o + 5]
                else:
                    o = value(e, ja)
                    u0, u1 = struct.unpack_from('<II', buf, o)
                    en.offset, en.stored, en.size, ty = u1 << 4, u0 << 4, struct.unpack_from('<Q', buf, o + 8)[0] & 0xFFFFFFFFFFFF, buf[o + 0xE]
            en.ty = None if ty == 0xFF else ty
            o = value(e, jn)
            en.name = struct.unpack_from('<Q', buf, o)[0] if o is not None else e
            o = value(e, jh)
            en.hash32 = struct.unpack_from('<I', buf, o)[0] if o is not None else None
            o = value(e, jc)
            en.cipher = None
            if o is not None:
                kid, alg = struct.unpack_from('<IH', buf, o)
                en.cipher = (kid, bytes(buf[o + 6:o + 22]), struct.unpack_from('<4Q', buf, o + 0x18))
            o = value(e, jk)
            en.chunks, en.fmt = [], 0
            if o is not None:
                rel, n = struct.unpack_from('<IH', buf, o)
                en.fmt = buf[o + 7]
                en.chunks = [chunk_desc(d, en.fmt) for d in struct.unpack_from('<%dQ' % n, buf, o + rel)]
            ents.append(en)
        self.entries = ents
        self.by_name = {e.name: e for e in ents}

    def find(self, name, ty=None):
        e = self.by_name.get(name64(name))
        return e

    def read_raw(self, e):
        return self.mm[self.base + e.offset:self.base + e.offset + e.stored]

    def read(self, e):
        data = bytearray(self.read_raw(e))
        chunked = sum(c[0] + c[1] for c in e.chunks)
        pos = len(data) - chunked if e.chunks else 0
        if e.cipher:
            kid, iv, st = e.cipher
            key = self.exe.key(kid, MAGIC_ENC)
            body = bytearray(data[pos:])

            def probe(ts):
                if not e.chunks or e.chunks[0][3] != 3:
                    return False
                d = bytearray(data[pos:pos + min(e.chunks[0][0], 0x400)])
                ctr_stripes(ts, key, iv, d, (len(d), 0, 0, 0))
                return d[:2] in (b'\x78\xda', b'\x78\x9c', b'\x78\x01', b'\x78\x5e')
            ts = self.exe.enc(probe)
            if ts is None:
                raise ValueError('encrypting tables not settled')
            ctr_stripes(ts, key, iv, body, st)
            data[pos:] = body
        if not e.chunks:
            if e.size > e.stored:
                return zlib.decompress(bytes(data), -15)
            return bytes(data[:e.size])
        out = bytearray()
        for stored, pad, size, codec in e.chunks:
            piece = bytes(data[pos:pos + stored])
            if codec == 0:
                out += piece[:size]
            elif codec == 3:
                d = zlib.decompress(piece)
                if len(d) != size:
                    raise ValueError('chunk inflated to another size')
                out += d
            else:
                raise ValueError('chunk codec %d' % codec)
            pos += stored + pad
        return bytes(out)

    def is_archive(self, e):
        return not e.cipher and not e.chunks and e.stored >= 0x40 and self.mm[self.base + e.offset:self.base + e.offset + 4] == b'9FPR'

    def nested(self, e, name=''):
        return Archive(self.exe, self.mm, self.base + e.offset, e.stored, self.label + '/' + name)


def open_file(path):
    f = open(path, 'rb')
    return mmap.mmap(f.fileno(), 0, access=mmap.ACCESS_READ)


def open_path(exe, game, path):
    """Opens 'levels.rpf/levels/americas/vehicles/vehicles_cars_pickup.rpf' and returns the archive."""
    parts = path.replace('\\', '/').split('/')
    mm = open_file(os.path.join(game, parts[0]))
    a = Archive(exe, mm, 0, None, parts[0])
    rest = parts[1:]
    while rest:
        # the longest prefix of the rest that names a nested archive
        for n in range(len(rest), 0, -1):
            nm = '/'.join(rest[:n])
            if nm.endswith('.rpf'):
                nm = nm[:-4]
            e = a.by_name.get(name64(nm))
            if e is not None and a.is_archive(e):
                a = a.nested(e, nm)
                rest = rest[n:]
                break
        else:
            raise KeyError('no archive %s in %s' % ('/'.join(rest), a.label))
    return a
