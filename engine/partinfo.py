"""partinfo.py <name>: one line per part of out/<name>.zft.bin: model.geom, shader hash, vertices, triangles, box, main bones."""
import sys, os, json, collections
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import zft


def parts(name, here=None):
    here = here or os.path.dirname(os.path.abspath(__file__))
    d = open(os.path.join(here, 'out', name + '.zft.bin'), 'rb').read()
    j = json.load(open(os.path.join(here, 'out', name + '.json')))
    r = zft.Res(d, j['virt']); dr = zft.drawables(r)[0]
    bn = [b[0] for b in zft.bones(r, dr)]
    sg = r.ptr(dr + 0x10); sp = r.ptr(sg + 0x10)
    out = []
    for g in zft.geometries(r, dr):
        p = zft.Part.read(r, g)
        h = r.u32(r.ptr(sp + g.shader * 8))
        b = p.bones_any()
        used = collections.Counter(b).most_common(8) if b else []
        lo, hi = p.box()
        out.append(dict(part='%d.%d' % (g.model, g.index), hash='%08x' % h, shader=g.shader, verts=p.count, tris=len(p.tris),
                        bonecount=[(bn[k] if k < len(bn) else str(k), c) for k, c in collections.Counter(b).most_common(40)] if b else [],
                        bones=[bn[k] if k < len(bn) else str(k) for k, c in used], skinned=b is not None,
                        lo=[round(x, 2) for x in lo], hi=[round(x, 2) for x in hi]))
    return out


if __name__ == '__main__':
    for q in parts(sys.argv[1]):
        print('%-5s %s v%6d t%6d %s' % (q['part'], q['hash'], q['verts'], q['tris'], ','.join(q['bones'][:5])))
