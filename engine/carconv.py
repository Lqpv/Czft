"""carconv.py: Czft's engine (Czft.exe runs it). Copyright (c) 2026 Lqpv, see LICENSE.

  carconv.py probe <model file>                      -> work folder, the model's measures, cars ranked
  carconv.py prep  <work folder> <car> [--flip]      -> the model fitted on that car, two preview pictures
  carconv.py build <work folder> [--install <bin>]   -> <car>_hi.zft (and into <bin>\\mods\\carloader)

Prints @P <percent> <message> while it works, @R <json> at the end, @E <message> on a failure.
Its files (game files read once, the work folders, settings.json) go in the data folder: CZFT_DATA, or data\
beside the program.
"""
import sys, os, json, glob, re, shutil, subprocess, struct

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import rpf9, zft, partinfo

APP = os.path.dirname(HERE)
DATA = os.environ.get('CZFT_DATA') or os.path.join(APP, 'data')
OUT = os.path.join(DATA, 'out')
WORK = os.path.join(DATA, 'work')
GROUPS = ['vehicles_cars_sedan', 'vehicles_cars_coupe', 'vehicles_cars_compact', 'vehicles_cars_suv', 'vehicles_cars_muscle',
          'vehicles_cars_super', 'vehicles_cars_pickup', 'vehicles_cars_classic', 'vehicles_trucks', 'vehicles_vans']
GENERIC = '4aa38282'


def say(pct, msg):
    print('@P %d %s' % (pct, msg), flush=True)


def result(obj):
    print('@R ' + json.dumps(obj, ensure_ascii=False), flush=True)


class Failure(Exception):
    pass


# ---- Settings -------------------------------------------------------------------------------------------
def settings():
    path = os.path.join(DATA, 'settings.json')
    s = json.load(open(path, encoding='utf-8-sig')) if os.path.exists(path) else {}
    if not s.get('blender') or not os.path.exists(s['blender']):
        found = sorted(glob.glob(r'C:\Program Files\Blender Foundation\Blender*\blender.exe'))
        if found:
            s['blender'] = found[-1]
    return s


def need(s):
    if not s.get('game') or not os.path.exists(os.path.join(s['game'], 'levels.rpf')):
        raise Failure('ما لقيت ملفات اللعبة (levels.rpf و game_scarlett_master.exe): حدد مجلدها من الإعدادات')
    if not os.path.exists(os.path.join(s['game'], 'game_scarlett_master.exe')):
        raise Failure('ما لقيت game_scarlett_master.exe في مجلد ملفات اللعبة: حدده من الإعدادات')
    if not s.get('blender') or not os.path.exists(s['blender']):
        raise Failure('ما لقيت بلندر: نزّل بلندر (4.2 أو أحدث) أو حدد مكان blender.exe من الإعدادات')


# ---- Game cars -------------------------------------------------------------------------------------------
def cars():
    """The game's cars and their measures (engine/cars.json, made by tools/measure.py)."""
    return json.load(open(os.path.join(HERE, 'cars.json')))


_archives = {}


def extract(s, car):
    """out/<car>_hi.zft.bin + .json, read from the game files once."""
    name = car['name'] + '_hi'
    bin_, meta = os.path.join(OUT, name + '.zft.bin'), os.path.join(OUT, name + '.json')
    if os.path.exists(bin_) and os.path.exists(meta):
        return name
    g = car['group']
    if g not in _archives:
        exe = rpf9.Exe(os.path.join(s['game'], 'game_scarlett_master.exe'), cache=os.path.join(DATA, 'cache', 'exe.json'))
        a = rpf9.Archive(exe, rpf9.open_file(os.path.join(s['game'], 'levels.rpf')), 0, None, 'levels.rpf')
        _archives[g] = a.nested(a.find('levels/americas/vehicles/' + g), g)
    v = _archives[g]
    x = v.find(name)
    if x is None:
        raise Failure('ما لقيت ملف السيارة %s في اللعبة' % name)
    os.makedirs(OUT, exist_ok=True)
    open(bin_, 'wb').write(v.read(x))
    json.dump({'virt': x.virt, 'size': x.size, 'rsc': x.rsc.hex(), 'chunks': x.chunks, 'fmt': x.fmt, 'cipher': None}, open(meta, 'w'))
    return name


def stock_obj(name):
    path = os.path.join(OUT, name + '.obj')
    if not os.path.exists(path):
        subprocess.run([sys.executable, '-I', os.path.join(HERE, 'export_obj.py'), os.path.join(OUT, name + '.zft.bin'),
                        os.path.join(OUT, name + '.json'), path], check=True, capture_output=True)
    return path


# ---- Which part of the game car each role goes to ------------------------------------------------------------
MECH = r'chassis|subframe|engine|link_|shock|fuel|axle|exhaust|hub|wishbone|strut|spring|diff|driveshaft|transmission|suspension'
INTERIOR = r'^(interior|steering.*|dash.*|gas|brake|clutch|shifter.*|sunvisor.*|mirror_mount|handbrake|gear.*)$'
CAPS = {'paint': 50000, 'paintdoor': 45000, 'trim': 45000, 'interior': 45000, 'seats': 25000, 'doorinner': 30000,
        'glass': 8000, 'lens': 12000, 'lightinner': 8000, 'emissive': 3000}


def share(p, rx):
    total = sum(c for _, c in p['bonecount']) or 1
    return sum(c for n, c in p['bonecount'] if re.search(rx, n)) / total, sum(c for n, c in p['bonecount'] if re.search(rx, n))


def plan_parts(parts):
    by = {p['part']: p for p in parts}

    def largest(cands, key=lambda p: p['tris']):
        cands = [p for p in cands if p]
        return max(cands, key=key)['part'] if cands else None

    roles = {}
    roles['glass'] = largest([p for p in parts if p['hash'] == 'fa9cc069'])
    roles['lens'] = largest([p for p in parts if p['hash'] == '389206d1'])
    roles['lightinner'] = largest([p for p in parts if p['hash'] == '03b27476'])
    roles['emissive'] = largest([p for p in parts if p['hash'] == '29648098']) or roles['lightinner']
    gen = [p for p in parts if p['hash'] == GENERIC and p['skinned']]
    body = r'^(bodyshell|bumper_.*|bonnet.*|boot.*|wing_.*|door_[dp]side_[fr]|quarter.*|roof.*)$'
    paint = by.get('1.0') if by.get('1.0', {}).get('hash') == GENERIC else None
    roles['paint'] = paint['part'] if paint else largest(gen, key=lambda p: share(p, body)[1])
    trim = by.get('1.1') if by.get('1.1', {}).get('hash') == GENERIC else None
    roles['trim'] = trim['part'] if trim else roles['paint']
    used = {roles['paint'], roles['trim']}
    keep = set(p['part'] for p in parts if p['hash'] == '4d2b05e7')
    for p in gen:
        if p['part'] not in used and share(p, MECH)[0] > 0.35 and p['tris'] > 5000:
            keep.add(p['part'])
    free = [p for p in gen if p['part'] not in used and p['part'] not in keep]
    inter = [p for p in free if share(p, INTERIOR)[0] > 0.5]
    roles['interior'] = largest(inter, key=lambda p: share(p, INTERIOR)[1]) or roles['trim']
    seats = [p for p in free if share(p, r'^seat_')[0] > 0.5 and p['part'] != roles['interior']]
    roles['seats'] = largest(seats) or roles['interior']
    cards = [p for p in free if share(p, r'^doorcard_')[0] > 0.5 and p['part'] not in (roles['interior'], roles['seats'])]
    roles['doorinner'] = largest(cards) or roles['interior']
    pd = [p for p in free if paint and p['shader'] == paint['shader'] and share(p, r'^(door_|boot|bonnet)')[0] > 0.4
          and p['part'] not in roles.values()]
    roles['paintdoor'] = largest(pd) or roles['paint']
    for r in list(roles):
        if roles[r] is None:
            roles[r] = roles['trim']
    budget = {}
    for r, part in roles.items():
        budget[part] = min(55000, max(budget.get(part, 0), CAPS[r]))
    return roles, sorted(keep), budget


# ---- Steps -----------------------------------------------------------------------------------------------
def blender(s, *args):
    cmd = [s['blender'], '-b', '--factory-startup', '-P', os.path.join(HERE, 'bl_car.py'), '--'] + list(args)
    os.makedirs(os.path.join(DATA, 'cache'), exist_ok=True)
    proc = subprocess.Popen(cmd, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, encoding='utf-8', errors='replace')
    err, tail = None, []
    for line in proc.stdout:
        line = line.rstrip()
        tail = (tail + [line])[-15:]
        if line.startswith('@P '):
            print(line, flush=True)
        elif line.startswith('@E '):
            err = line[3:]
    proc.wait()
    if err or proc.returncode != 0:
        raise Failure(err or ('بلندر وقف بخطأ:\n' + '\n'.join(tail)))


def real_scale(wb):
    """The model's units to metres: the factor that puts its wheelbase where a car's is."""
    for f in (1, 0.01, 100, 0.0254, 0.3048, 0.1, 10, 0.001, 1000):
        if 1.8 <= wb * f <= 4.8:
            return f
    return 1


def probe(model):
    s = settings(); need(s)
    if not os.path.exists(model):
        raise Failure('الملف مو موجود')
    stem = re.sub(r'[^A-Za-z0-9_-]', '_', os.path.splitext(os.path.basename(model))[0])[:40] or 'car'
    work = os.path.join(WORK, stem)
    os.makedirs(work, exist_ok=True)
    blender(s, 'probe', model, work)
    info = json.load(open(os.path.join(work, 'probe.json')))
    f = real_scale(info['wheelbase'])
    wb, track = info['wheelbase'] * f, info['track'] * f
    doors = info.get('doors', 0)
    ranked = sorted(cars(), key=lambda c: abs(c['wb'] - wb) + 0.5 * abs(c['track'] - track) + (1.0 if doors in (2, 4) and c['doors'] != doors else 0))
    if not ranked:
        raise Failure('ما في قائمة سيارات (engine\\cars.json)')
    out = dict(work=work, wheelbase=round(wb, 3), track=round(track, 3), triangles=info['triangles'], doors=doors,
               roles={k: v for k, v in info['roles'].items()}, front_low=info['front_low'],
               cars=[dict(name=c['name'], group=c['group'], wb=c['wb'], track=c['track'], doors=c['doors'],
                          diff=round(abs(c['wb'] - wb), 3)) for c in ranked[:25]])
    json.dump(out, open(os.path.join(work, 'probe_result.json'), 'w', encoding='utf-8'), ensure_ascii=False)
    result(out)


def prep(work, car_name, flip=False, scale=1.0):
    s = settings(); need(s)
    car = next((c for c in cars() if c['name'] == car_name), None)
    if not car:
        raise Failure('السيارة %s مو في القائمة' % car_name)
    say(2, 'أطلع ملف %s من اللعبة' % car_name)
    name = extract(s, car)
    say(6, 'أعرف قطع %s' % car_name)
    parts = partinfo.parts(name, DATA)
    roles, keep, budget = plan_parts(parts)
    sobj = stock_obj(name)
    budget = {k: int(v * scale) for k, v in budget.items()}
    job = dict(car=car_name, name=name, wheelbase=car['wb'], track=car['track'], front_axle_y=car['front_y'], axle_z=car['axle_z'],
               box=car['box'], roles=roles, keep=keep, budget=budget, flip=flip, stock_obj=sobj, scale=scale)
    json.dump(job, open(os.path.join(work, 'job.json'), 'w'), indent=1)
    blender(s, 'prep', work)
    previews = [os.path.join(work, 'preview_side.png'), os.path.join(work, 'preview_three.png')]
    result(dict(previews=previews, roles=roles, keep=keep, parts=json.load(open(os.path.join(work, 'parts.json')))))


def build(work, install=None):
    import import_obj
    job = json.load(open(os.path.join(work, 'job.json')))
    name = job['name']
    paint = job['roles']['paint']
    mid_y = (job['box'][0][1] + job['box'][1][1]) / 2
    flat_parts = sorted({paint, job['roles']['paintdoor']})
    flat = ['%s@%s@0,%.3f,5' % (','.join(flat_parts), paint, mid_y)]
    out = os.path.join(work, name + '.zft')
    say(10, 'أحوّل إلى ملف اللعبة (يطول شوي)')
    tries = 0
    while True:
        try:
            import_obj.main(os.path.join(OUT, name + '.zft.bin'), os.path.join(OUT, name + '.json'), os.path.join(work, 'model.obj'), out,
                            keep=set(job['keep']), flat=flat)
            break
        except ValueError as e:
            tries += 1
            if tries > 3 or 'at most' not in str(e):
                raise Failure('التحويل وقف: %s' % e)
            say(10, 'قطعة طلعت أكبر من حد اللعبة: أخففها أكثر وأعيد')
            job_scale = job.get('scale', 1.0) * 0.7
            prep_quiet(work, job, job_scale)
            job = json.load(open(os.path.join(work, 'job.json')))
    done = dict(file=out, size=os.path.getsize(out), car=job['car'])
    if install:
        say(95, 'أركبها في اللعبة')
        mods = os.path.join(install, 'mods')
        if not os.path.isdir(mods):
            raise Failure('ما لقيت مجلد mods في: %s' % install)
        os.makedirs(os.path.join(mods, 'carloader'), exist_ok=True)
        shutil.copyfile(out, os.path.join(mods, 'carloader', name + '.zft'))
        dll = os.path.join(APP, 'carloader.dll')
        if not os.path.exists(dll):
            raise Failure('ما لقيت carloader.dll جنب البرنامج')
        target = os.path.join(mods, 'carloader.dll')
        if not os.path.exists(target) or open(target, 'rb').read() != open(dll, 'rb').read():
            shutil.copyfile(dll, target)
        done['installed'] = os.path.join(mods, 'carloader', name + '.zft')
    say(100, 'خلص')
    result(done)


def prep_quiet(work, job, scale):
    s = settings()
    job['budget'] = {k: int(v * scale / job.get('scale', 1.0)) for k, v in job['budget'].items()}
    job['scale'] = scale
    json.dump(job, open(os.path.join(work, 'job.json'), 'w'), indent=1)
    blender(s, 'prep', work)


def main(argv):
    try:
        if argv[0] == 'probe':
            probe(argv[1])
        elif argv[0] == 'prep':
            prep(argv[1], argv[2], '--flip' in argv)
        elif argv[0] == 'build':
            build(argv[1], argv[argv.index('--install') + 1] if '--install' in argv else None)
        elif argv[0] == 'settings':
            print('@R ' + json.dumps(settings(), ensure_ascii=False))
        else:
            raise Failure('أمر غير معروف')
    except Failure as e:
        print('@E ' + str(e), flush=True)
        sys.exit(2)
    except Exception as e:
        import traceback
        traceback.print_exc()
        print('@E خطأ: %s' % e, flush=True)
        sys.exit(1)


if __name__ == '__main__':
    sys.stdout.reconfigure(encoding='utf-8')
    main(sys.argv[1:])
