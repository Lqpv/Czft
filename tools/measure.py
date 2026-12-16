"""measure.py <game files folder>: remakes engine/cars.json, the measures of the game's cars that Czft can replace.

Reads the vehicle archives of levels.rpf (keys from the game's own exe) and keeps every named _hi car model:
wb = wheelbase, track, front_y / axle_z = front wheel centre, box = the model's box (metres), doors,
seat = the driver's seat bone (y, z). wheel_r, the wheel's radius, is measured by another tool from the car's far
file: the values the list already has are kept.
Copyright (c) 2026 Lqpv, see LICENSE.
"""
import sys, os, re, struct, json

ENGINE = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'engine')
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import rpf9, zft

GROUPS = ['vehicles_cars_sedan', 'vehicles_cars_coupe', 'vehicles_cars_compact', 'vehicles_cars_suv', 'vehicles_cars_muscle',
          'vehicles_cars_super', 'vehicles_cars_pickup', 'vehicles_cars_classic', 'vehicles_trucks', 'vehicles_vans']


def measure(archive, group):
    rows = []
    for x in archive.entries:
        if x.ty != 3 or not x.rsc:
            continue
        if (struct.unpack_from('<I', x.rsc, 0)[0] & ~0xF) < 0x40000:   # the _hi models are the big ones
            continue
        d = archive.read(x)
        r = zft.Res(d, x.virt)
        try:
            dr = zft.drawables(r)[0]
            bs = {n: p for n, par, p, q in zft.bones(r, dr)}
            lo, hi = r.f32(dr + 0x30, 3), r.f32(dr + 0x40, 3)
        except Exception:
            continue
        if 'wheel_lf' not in bs or 'wheel_rf' not in bs or 'wheel_lr' not in bs:
            continue
        name = re.search(rb'([a-z0-9_]+)_hi\x00', d[:x.virt])
        if not name:
            continue
        lf, lr, rf = bs['wheel_lf'], bs['wheel_lr'], bs['wheel_rf']
        rows.append(dict(name=name.group(1).decode(), group=group, wb=round(lf[1] - lr[1], 3), track=round(rf[0] - lf[0], 3),
                         front_y=round(lf[1], 3), axle_z=round(lf[2], 3), box=[[round(t, 2) for t in lo], [round(t, 2) for t in hi]],
                         doors=sum(1 for k in ('door_dside_f', 'door_dside_r', 'door_pside_f', 'door_pside_r') if k in bs)))
        if 'seat_dside_f' in bs:
            rows[-1]['seat'] = [round(bs['seat_dside_f'][1], 3), round(bs['seat_dside_f'][2], 3)]
        print(group, rows[-1]['name'], 'wb', rows[-1]['wb'], flush=True)
    return rows


def main(game):
    exe = rpf9.Exe(os.path.join(game, 'game_scarlett_master.exe'))
    levels = rpf9.Archive(exe, rpf9.open_file(os.path.join(game, 'levels.rpf')), 0, None, 'levels.rpf')
    cars = []
    for g in GROUPS:
        cars += measure(levels.nested(levels.find('levels/americas/vehicles/' + g), g), g)
    cars.sort(key=lambda c: (c['group'], c['name']))
    path = os.path.join(ENGINE, 'cars.json')
    old = {c['name']: c for c in json.load(open(path))} if os.path.exists(path) else {}
    for c in cars:
        if 'wheel_r' in old.get(c['name'], {}):
            c['wheel_r'] = old[c['name']]['wheel_r']
    text = '[\n' + ',\n'.join(json.dumps(c, separators=(',', ':')) for c in cars) + '\n]\n'
    open(os.path.join(ENGINE, 'cars.json'), 'w', newline='\n').write(text)
    print(len(cars), 'cars')


if __name__ == '__main__':
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    main(sys.argv[1])
