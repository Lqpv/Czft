"""export_obj.py <decoded .zft.bin> <its .json> <out.obj>: a car file's parts as a Wavefront OBJ
(one object a part, named m<model>_g<geometry>_sh<shader>), to open in Blender as a reference."""
import sys, os, json, struct
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import zft


def uvs(p, s=28):
    if s not in p.slot:
        return None
    size, fmt = p.slot[s][1], p.slot[s][2]
    if size == 4:
        w = struct.unpack('<%dh' % (p.count * 2), p.raw[s])
        return [(w[i] / 8192.0, 1.0 - w[i + 1] / 8192.0) for i in range(0, len(w), 2)]
    if size == 8:
        w = struct.unpack('<%df' % (p.count * 2), p.raw[s])
        return [(w[i], 1.0 - w[i + 1]) for i in range(0, len(w), 2)]
    return None


def normals(p):
    """Slot 4 of format 0x29 (octahedral map), else None."""
    if 4 not in p.slot or p.slot[4][1] != 4 or p.slot[4][2] != 0x29:
        return None
    out = []
    for w in struct.unpack('<%dI' % p.count, p.raw[4]):
        if w >> 31:
            x, y = (w & 1023) / 1023 * 2 - 1, ((w >> 10) & 1023) / 1023 * 2 - 1
        else:
            x, y = (w & 255) / 255 * 2 - 1, ((w >> 8) & 255) / 255 * 2 - 1
        z = 1 - abs(x) - abs(y)
        if z < 0:
            x, y = x - (1 if x >= 0 else -1) * -z, y - (1 if y >= 0 else -1) * -z
        l = (x * x + y * y + z * z) ** 0.5 or 1
        out.append((x / l, y / l, z / l))
    return out


def main(src, meta, out):
    d = open(src, 'rb').read()
    j = json.load(open(meta))
    r = zft.Res(d, j['virt'])
    base, tbase, nbase = 1, 1, 1
    with open(out, 'w') as f:
        for g in zft.geometries(r, zft.drawables(r)[0]):
            p = zft.Part.read(r, g)
            f.write('o m%d_g%d_sh%d\n' % (g.model, g.index, g.shader))
            for x, y, z in p.points:
                f.write('v %.6f %.6f %.6f\n' % (x, y, z))
            t = uvs(p)
            if t:
                for u, v in t:
                    f.write('vt %.7f %.7f\n' % (u, v))
            n = normals(p)
            if n:
                for x, y, z in n:
                    f.write('vn %.4f %.4f %.4f\n' % (x, y, z))
            f.write('usemtl sh%d\n' % g.shader)
            for a, b, c in p.tris:
                f.write('f ' + ' '.join('%d/%s/%s' % (i + base, i + tbase if t else '', i + nbase if n else '') for i in (a, b, c)) + '\n')
            base += p.count
            if t:
                tbase += p.count
            if n:
                nbase += p.count


if __name__ == '__main__':
    main(*sys.argv[1:4])
