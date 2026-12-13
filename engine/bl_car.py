"""Blender side of the car converter (run by carconv.py, not by hand).

  blender -b --factory-startup -P bl_car.py -- probe <model file> <work dir>
      imports the model (glb, gltf, fbx, obj, blend), one material per object, world space, the car's
      length along Y; finds the wheels; sorts every piece into a role; saves <work>/model.blend and
      <work>/probe.json.
  blender -b --factory-startup -P bl_car.py -- prep <work dir>
      opens <work>/model.blend, reads <work>/job.json (the game car's axles, role -> part, budgets,
      turn), leaves the wheels out, fits the car on the game car's axles, reduces each part to its budget,
      writes <work>/model.obj (objects m<model>_g<geometry>__..., doors __rigid_door) and two preview
      pictures over the game car.
Lines starting with @P (progress) and @E (error) are read by carconv.py.
"""
import bpy, sys, json, re, os, math
from mathutils import Vector, Matrix

argv = sys.argv[sys.argv.index('--') + 1:]
MODE = argv[0]


def say(pct, msg):
    print('@P %d %s' % (pct, msg), flush=True)


def fail(msg):
    print('@E ' + msg, flush=True)
    sys.exit(3)


def mat(o):
    return o.material_slots[0].material.name if o.material_slots and o.material_slots[0].material else ''


def sample(o, step):
    vs = o.data.vertices
    return [vs[i] for i in range(0, len(vs), step)]


def tris_of(o):
    return sum(len(p.vertices) - 2 for p in o.data.polygons)


def bounds(points):
    lo = Vector([min(v[i] for v in points) for i in range(3)])
    hi = Vector([max(v[i] for v in points) for i in range(3)])
    return lo, hi


# ---- Roles -------------------------------------------------------------------------------------------
# Every piece (object + its one material) gets a role by the words in its names.
def has(text, words):
    return re.search(words, text) is not None


SEP = r'(?:^|[^a-z])'
END = r'(?:[^a-z]|$)'
W_WHEEL = r'tire|tyre|reifen|pneu|wheel|' + SEP + r'rims?' + END + r'|caliper|rotor|brake_?disc|hubcap|lugnut|lug_nut'
W_INTERIOR = (SEP + r'(?:int|in|inner|inside|interior)' + END + r'|interior|dash|steer|pedal|floor|carpet|headlin|roofline|roof_lin|'
              r'console|gear|shifter|speaker|stitch|vent|cluster|gauge|seatbelt|sunvisor|visor|airbag|glovebox|' + SEP + r'mat' + END)
W_SEAT = r'seat'
W_GLASS = r'glass|window|windscreen|windshield|' + SEP + r'glas' + END
W_LIGHT = r'light|lamp|head_?l|tail_?l|indicator|blinker|signal|fog|lens|led' + END + r'|drl'
W_LENS = r'lens|frost|clear|cover'
W_GLOW = r'glow|emissive|emit|illum|neon'
W_PAINT = r'paint|body_?col|carp(?:aint)?_?0?$|exterior_?col|' + SEP + r'body' + END
W_PLATE = r'licen|' + SEP + r'plate' + END
W_SKIP_DOOR = r'moon|sun|roof|glove|fuel|gas_?cap|charge|port'


def role_of(obj_name, mat_name):
    o, m = obj_name.lower(), mat_name.lower()
    both = o + ' ' + m
    if has(both, W_WHEEL) and not has(both, r'steer'):
        return 'wheel'
    if has(both, W_PLATE):
        return 'drop'
    is_door = has(o, r'door') and not has(o, W_SKIP_DOOR)
    if has(m, W_GLASS) or (has(o, W_GLASS) and not has(m, W_PAINT)):
        return 'lens' if has(both, W_LIGHT) and not has(m, r'window|windscreen|windshield') else 'glass'
    if has(m, W_LIGHT) and has(m, W_LENS):
        return 'lens'
    if has(both, W_GLOW):
        return 'emissive'
    if has(m, W_SEAT) or (has(o, W_SEAT) and not has(m, W_PAINT)):
        return 'seats'
    if has(m, W_INTERIOR) or (has(o, W_INTERIOR) and not has(m, W_PAINT)):
        return 'doorinner' if is_door else 'interior'
    if has(m, W_PAINT):
        return 'paintdoor' if is_door or rigid_of(obj_name) else 'paint'
    if has(o, W_LIGHT) or has(m, r'reflector|chrome_?light'):
        return 'lightinner'
    return 'trim'


def rigid_of(obj_name):
    o = obj_name.lower()
    if has(o, r'boot|trunk|tailgate|hatch'):
        return 'boot'
    if has(o, r'hood|bonnet'):
        return 'bonnet'
    if has(o, r'door') and not has(o, W_SKIP_DOOR):
        return 'door'
    return None


# ---- probe -------------------------------------------------------------------------------------------
def import_model(path):
    ext = os.path.splitext(path)[1].lower()
    if ext == '.blend':
        bpy.ops.wm.open_mainfile(filepath=path)
    else:
        bpy.ops.wm.read_factory_settings(use_empty=True)
        if ext in ('.glb', '.gltf'):
            bpy.ops.import_scene.gltf(filepath=path)
        elif ext == '.fbx':
            bpy.ops.import_scene.fbx(filepath=path)
        elif ext == '.obj':
            bpy.ops.wm.obj_import(filepath=path)
        else:
            fail('نوع الملف ما ينقرى: ' + ext)
    sc = bpy.context.scene
    meshes = [o for o in sc.objects if o.type == 'MESH']
    if not meshes:
        fail('ما في الملف أي مجسم')
    # world space, no parents, single users
    for o in sc.objects:
        o.hide_set(False); o.hide_viewport = False
        o.select_set(o.type == 'MESH')
    bpy.context.view_layer.objects.active = meshes[0]
    bpy.ops.object.make_single_user(object=True, obdata=True)
    bpy.ops.object.parent_clear(type='CLEAR_KEEP_TRANSFORM')
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    for o in list(sc.objects):
        if o.type != 'MESH':
            bpy.data.objects.remove(o)
    # one material each
    for o in [o for o in sc.objects if len(o.material_slots) > 1]:
        bpy.ops.object.select_all(action='DESELECT')
        o.select_set(True); bpy.context.view_layer.objects.active = o
        bpy.ops.object.mode_set(mode='EDIT')
        bpy.ops.mesh.separate(type='MATERIAL')
        bpy.ops.object.mode_set(mode='OBJECT')
    for o in list(sc.objects):
        if o.type == 'MESH' and len(o.data.polygons) == 0:
            bpy.data.objects.remove(o)
    return [o for o in sc.objects if o.type == 'MESH']


def find_wheels(meshes):
    """Four wheel centres (front-left etc. not known yet) and the tyre radius, from the tyre pieces."""
    for words in (r'tire|tyre|reifen|pneu', r'wheel|' + SEP + r'rims?' + END):
        pts = [v.co.copy() for o in meshes if has((o.name + ' ' + mat(o)).lower(), words) and not has((o.name + ' ' + mat(o)).lower(), r'steer|spare')
               for v in o.data.vertices]
        if len(pts) >= 32:
            break
    else:
        return None
    lo, hi = bounds(pts)
    ext = hi - lo
    long_axis = 0 if ext.x > ext.y else 1
    c = (lo + hi) / 2
    groups = {}
    for v in pts:
        groups.setdefault((v.x > c.x, v.y > c.y), []).append(v)
    if len(groups) != 4:
        return None
    centres = []
    for vs in groups.values():
        a, b = bounds(vs)
        centres.append(((a + b) / 2, (b.z - a.z) / 2))
    return dict(centres=centres, radius=max(r for _, r in centres), long_axis=long_axis)


def probe(src, work):
    say(5, 'أفتح الموتر')
    meshes = import_model(src)
    say(40, 'أدور العجلات')
    w = find_wheels(meshes)
    if not w:
        fail('ما لقيت العجلات: لازم يكون في الموتر قطع اسمها أو خامتها فيها tire أو tyre أو wheel')
    if w['long_axis'] == 0:                                     # length along X: a quarter turn
        R = Matrix.Rotation(math.radians(90), 4, 'Z')
        for o in meshes:
            o.data.transform(R)
        w = find_wheels(meshes)
    cs = [c for c, r in w['centres']]
    ys = sorted(c.y for c in cs)
    low = [c for c in cs if c.y < (ys[1] + ys[2]) / 2]
    high = [c for c in cs if c.y >= (ys[1] + ys[2]) / 2]
    L = sum(low, Vector()) / len(low); H = sum(high, Vector()) / len(high)
    wb = H.y - L.y
    track = abs(low[0].x - low[1].x) if len(low) == 2 else 0.0
    # where the front is: headlights / front pieces versus tail lights / rear pieces
    fy, ry = [], []
    for o in meshes:
        n = (o.name + ' ' + mat(o)).lower()
        if has(n, r'head_?l|headlight|front|grill|grille|bonnet|hood'):
            fy += [v.co.y for v in sample(o, 50)]
        if has(n, r'tail_?l|taillight|rear|boot|trunk|exhaust'):
            ry += [v.co.y for v in sample(o, 50)]
    front_low = True
    if fy and ry:
        front_low = sum(fy) / len(fy) < sum(ry) / len(ry)
    say(60, 'أصنف القطع')
    roles, pieces = {}, []
    for o in meshes:
        r = role_of(o.name, mat(o))
        t = tris_of(o)
        roles[r] = roles.get(r, 0) + t
        pieces.append(dict(object=o.name, material=mat(o), role=r, tris=t, rigid=rigid_of(o.name)))
    lo, hi = bounds([v.co for o in meshes for v in sample(o, 20)])
    # doors: the door pieces by side and by front or rear half of the cabin
    mid = (L.y + H.y) / 2
    cx = (lo.x + hi.x) / 2
    doors = set()
    for o in meshes:
        if rigid_of(o.name) == 'door':
            pts = [v.co for v in sample(o, 25)]
            if pts:
                c = sum(pts, Vector()) / len(pts)
                doors.add((c.x > cx, c.y > mid))
    say(80, 'أحفظ نسخة العمل')
    bpy.ops.wm.save_as_mainfile(filepath=os.path.join(work, 'model.blend'))
    info = dict(wheelbase=wb, track=track, radius=w['radius'], front_axle=list(L if front_low else H),
                rear_axle=list(H if front_low else L), front_low=front_low, box=[list(lo), list(hi)],
                roles=roles, pieces=pieces, triangles=sum(p['tris'] for p in pieces), doors=len(doors))
    json.dump(info, open(os.path.join(work, 'probe.json'), 'w'), indent=1)
    say(100, 'خلصت الفحص')


# ---- prep --------------------------------------------------------------------------------------------
def prep(work):
    job = json.load(open(os.path.join(work, 'job.json')))
    info = json.load(open(os.path.join(work, 'probe.json')))
    say(5, 'أفتح نسخة العمل')
    bpy.ops.wm.open_mainfile(filepath=os.path.join(work, 'model.blend'))
    sc = bpy.context.scene
    meshes = [o for o in sc.objects if o.type == 'MESH']
    front_low = info['front_low'] != job.get('flip', False)
    F = Vector(info['front_axle'] if not job.get('flip') else info['rear_axle'])
    s = job['wheelbase'] / info['wheelbase']
    turn = -1 if front_low else 1
    T = Matrix.Translation(Vector((0, job['front_axle_y'], job['axle_z']))) @ Matrix.Diagonal((turn * s, turn * s, s, 1)) @ Matrix.Translation(-F)
    say(15, 'أشيل العجلات وأركب المقاس')
    for o in meshes:
        o.data.transform(T)
    centres = []
    half_track = job['track'] / 2
    for x in (-half_track, half_track):
        for y in (job['front_axle_y'], job['front_axle_y'] - job['wheelbase']):
            centres.append(Vector((x, y, job['axle_z'])))
    radius = info['radius'] * s
    zone = radius * 1.15
    for o in meshes:
        r = role_of(o.name, mat(o))
        if r in ('wheel', 'drop') or job['roles'].get(r) in (None, 'drop'):
            bpy.data.objects.remove(o); continue
        vs = o.data.vertices
        step = max(1, len(vs) // 400)
        pick = [vs[i].co for i in range(0, len(vs), step)]
        inside = sum(1 for v in pick if min((v - w).length for w in centres) < zone)
        if inside >= 0.97 * len(pick):
            bpy.data.objects.remove(o)
    meshes = [o for o in sc.objects if o.type == 'MESH']
    say(30, 'أوزع القطع وأخففها')
    load = {}
    plan = []
    for o in meshes:
        role = role_of(o.name, mat(o))
        part = job['roles'][role]
        t = tris_of(o)
        load[part] = load.get(part, 0) + t
        plan.append((o, part, rigid_of(o.name) if role not in ('interior', 'seats') else None))
    for o, part, rigid in plan:
        ratio = min(1.0, job['budget'].get(part, 20000) / max(1, load[part]))
        if ratio < 0.999:
            d = o.modifiers.new('dec', 'DECIMATE'); d.ratio = ratio; d.use_collapse_triangulate = True
        m, g = part.split('.')
        o.name = 'm%s_g%s__%s%s' % (m, g, re.sub(r'[^A-Za-z0-9]', '', o.name)[:40], ('__rigid_' + rigid) if rigid else '')
    say(55, 'أصدّر المجسم')
    bpy.ops.object.select_all(action='SELECT')
    bpy.ops.wm.obj_export(filepath=os.path.join(work, 'model.obj'), export_selected_objects=True, forward_axis='Y', up_axis='Z',
                          apply_modifiers=True, export_normals=True, export_uv=False, export_materials=False, export_triangulated_mesh=True)
    json.dump({p: min(load[p], job['budget'].get(p, 20000)) for p in load}, open(os.path.join(work, 'parts.json'), 'w'))
    # previews: the game car (grey) beside the new one, side view over it, and a three-quarter view
    say(70, 'أسوي صور المعاينة')
    ours = set(o.name for o in sc.objects)
    bpy.ops.wm.obj_import(filepath=job['stock_obj'], forward_axis='Y', up_axis='Z')
    colours = {'paint': (0.85, 0.3, 0.1, 1), 'paintdoor': (0.85, 0.3, 0.1, 1), 'trim': (0.12, 0.12, 0.12, 1), 'glass': (0.55, 0.85, 1, 1),
               'lens': (1, 0.95, 0.3, 1), 'lightinner': (1, 1, 1, 1), 'emissive': (1, 0.2, 0.2, 1), 'seats': (0.5, 0.3, 0.6, 1),
               'interior': (0.85, 0.75, 0.45, 1), 'doorinner': (0.85, 0.75, 0.45, 1)}
    part_role = {}
    for r, p in job['roles'].items():
        part_role.setdefault(p, r)
    for o in sc.objects:
        if o.type != 'MESH':
            continue
        if o.name in ours:
            m = re.match(r'm(\d+)_g(\d+)', o.name)
            o.color = colours.get(part_role.get('%s.%s' % m.groups() if m else '', 'trim'), (0.3, 0.9, 0.3, 1))
        else:
            o.color = (0.25, 0.45, 0.95, 1)
    sc.render.engine = 'BLENDER_WORKBENCH'
    sc.display.shading.color_type = 'OBJECT'
    sc.display.shading.light = 'STUDIO'
    sc.render.resolution_x, sc.render.resolution_y = 1200, 520
    sc.world = bpy.data.worlds.new('w')
    cam = bpy.data.objects.new('cam', bpy.data.cameras.new('cam')); sc.collection.objects.link(cam); sc.camera = cam
    ln = abs(job['box'][1][1] - job['box'][0][1]) + 1.2
    views = [('side', (12, 0.1, 0.25), 'ORTHO', ln), ('three', (6.5, 6.5, 3.5), 'PERSP', 0)]
    shots = []
    for name, loc, kind, osz in views:
        cam.location = Vector(loc)
        cam.rotation_euler = (Vector((0, 0.1, 0.2)) - cam.location).to_track_quat('-Z', 'Y').to_euler()
        cam.data.type = kind
        if kind == 'ORTHO':
            cam.data.ortho_scale = osz
        else:
            cam.data.lens = 40
        for o in sc.objects:
            if o.type == 'MESH' and o.name not in ours:
                o.hide_render = name != 'side'
        path = os.path.join(work, 'preview_%s.png' % name)
        sc.render.filepath = path
        bpy.ops.render.render(write_still=True)
        shots.append(path)
    say(100, 'خلصت التجهيز')


try:
    if MODE == 'probe':
        probe(argv[1], argv[2])
    elif MODE == 'prep':
        prep(argv[1])
    else:
        fail('mode?')
except SystemExit:
    raise
except Exception as e:
    import traceback
    traceback.print_exc()
    fail('خطأ في بلندر: %s' % e)
