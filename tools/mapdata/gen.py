#!/usr/bin/env python3
"""Regenerate CheatsMenu/Data/artifacts.tsv and fish-areas.tsv.

Run:  python3 -I tools/mapdata/gen.py [--research DIR] [--places FILE] [--out DIR]

Reads tools/mapdata/places.tsv (hand-curated) and the research extracts in tools/mapdata/research/ (artifact_sources.tsv, regions.json,
fishsys.json, icons.json and the decoded fishing textures). Needs Pillow and numpy. Reads no game files, writes only the two tables.
Exit code 2: a placement rule is broken (see places.tsv's header for the rules), or an artifact GUID has no place and isn't skipped on purpose.
"""
import argparse, collections, json, math, os, sys

HERE = os.path.dirname(os.path.abspath(__file__))

try:
    import numpy as np
    from PIL import Image
except ImportError:
    sys.exit('gen.py needs Pillow and numpy (pip install pillow numpy)')

MIN_GAP = 40.0            # metres between mod icons, and from the game's vendor, museum and fishing-job icons
OFFSET = 45.0             # how far a derived fishing-artifact point is moved
MIN_ROOM = 25.0           # metres from a fish or fishing-artifact point to the nearest texture cell of another area
# Areas that get no fish icon on purpose (owner, D63): not in the fishing book, and their fish are all catchable elsewhere.
EXCLUDED_AREAS = {
    'ParadiseIslandBeach_FishAreaScriptableObject', 'Shipwreck_FishAreaScriptableObject',
    'BadFishingArea_ShallowSea_FishAreaScriptableObject', 'BadFishingArea_JungleSea_FishAreaScriptableObject',
}
GAME_SPRITES = {          # sprite name -> world; the game's icons the mod's must keep clear of
    'Minimap Icons_Treasure Hunt': 'Island',
    'Minimap Icons_Museum': 'Island',
    'Minimap Icons_Fishing Job': 'Island',
    'Space Minimap Icons_Museum': 'Space',
}
WORLD_BUNDLE = {'Island': '1f02be51', 'Space': '1c7bd468'}      # the master scene's bundle prefix in icons.json
WORLD_SCENE = {'Island': 'WobblyIsland', 'Space': 'Space'}
errors = []


def fail(msg):
    errors.append(msg)


def num(v):
    s = ('%.2f' % v).rstrip('0').rstrip('.')
    return '0' if s in ('', '-0') else s


def read_tsv(path):
    rows, header = [], None
    for line in open(path, encoding='utf-8'):
        line = line.rstrip('\r\n')
        if not line.strip() or line.startswith('#'):
            continue
        cols = line.split('\t')
        if header is None:
            header = cols
            continue
        if len(cols) != len(header):
            sys.exit('%s: %d columns, expected %d: %s' % (os.path.basename(path), len(cols), len(header), line[:80]))
        rows.append(dict(zip(header, cols)))
    return rows


class Texture:
    """One world's decoded fishing-area texture and what each colour means."""

    def __init__(self, research, world, regions, ortho, default_name):
        self.world, self.ortho, self.default = world, ortho, default_name
        im = Image.open(os.path.join(research, 'fishmap_%s.png' % WORLD_SCENE[world])).convert('RGB')
        self.size = im.size[0]
        self.px = np.asarray(im)
        flat = self.px.reshape(-1, 3)
        keys = (flat[:, 0].astype(np.int64) << 16) | (flat[:, 1].astype(np.int64) << 8) | flat[:, 2]
        counts = collections.Counter(keys.tolist())
        self.area_of = {}
        for name, a in regions.items():
            hit = [k for k, n in counts.items() if n == a['total_px']]
            if len(hit) != 1:
                sys.exit('%s: cannot tell which colour is %s (%d colours have %d pixels)' % (world, name, len(hit), a['total_px']))
            self.area_of[hit[0]] = name
        self.regions = regions
        self.scale = ortho * 2.0 / self.size
        self.ids = np.zeros(keys.shape, dtype=np.int32)
        self.names = [default_name] + sorted(regions)
        index = {n: i for i, n in enumerate(self.names)}
        lut = {k: index[n] for k, n in self.area_of.items()}
        self.ids = np.fromiter((lut.get(k, 0) for k in keys.tolist()), dtype=np.int32, count=keys.size).reshape(self.size, self.size)
        self.index = index

    def cell(self, x, z):
        """The texture cell the game reads for a world point (FishingSystem.SampleArea): row 0 is the lowest z, so the PNG is flipped."""
        n = self.size
        cx = min(max(int((x / self.ortho * 0.5 + 0.5) * n), 0), n - 1)
        cz = min(max(int((z / self.ortho * 0.5 + 0.5) * n), 0), n - 1)
        return cx, n - 1 - cz

    def area(self, x, z):
        cx, row = self.cell(x, z)
        return self.names[self.ids[row, cx]]

    def clearance(self, x, z, name, reach=80):
        """Metres from the point to the nearest cell of another area, up to reach cells."""
        cx, row = self.cell(x, z)
        r0, r1, c0, c1 = max(row - reach, 0), min(row + reach + 1, self.size), max(cx - reach, 0), min(cx + reach + 1, self.size)
        patch = self.ids[r0:r1, c0:c1]
        rr, cc = np.nonzero(patch != self.index[name])
        if rr.size == 0:
            return reach * self.scale
        d = np.hypot(rr + r0 - row, cc + c0 - cx).min()
        return float(d) * self.scale


def main():
    ap = argparse.ArgumentParser(description=__doc__.split('\n')[0])
    ap.add_argument('--research', default=os.path.join(HERE, 'research'), help='the research extracts (default: next to this script)')
    ap.add_argument('--places', default=os.path.join(HERE, 'places.tsv'))
    ap.add_argument('--out', default=os.path.join(HERE, '..', '..', 'CheatsMenu', 'Data'), help='where artifacts.tsv and fish-areas.tsv go')
    args = ap.parse_args()

    # ---- the research ----
    sources = read_tsv(os.path.join(args.research, 'artifact_sources.tsv'))
    arts = {}      # full guid -> dict(world, collection, internal name)
    for r in sources:
        arts.setdefault(r['guid'], {'world': r['world'], 'collection': r['collection'], 'internal': r['artifact']})
    by_prefix = {}
    for g in arts:
        by_prefix.setdefault(g[:8], []).append(g)
    if any(len(v) > 1 for v in by_prefix.values()):
        sys.exit('two artifact GUIDs share an 8-digit prefix')

    regions_all = json.load(open(os.path.join(args.research, 'regions.json')))
    fishsys = json.load(open(os.path.join(args.research, 'fishsys.json')))
    icons = json.load(open(os.path.join(args.research, 'icons.json')))
    textures = {}
    for key, sysd in fishsys.items():
        world = 'Space' if sysd['scene'].startswith('Space') else 'Island'
        textures[world] = Texture(args.research, world, regions_all[sysd['scene']], sysd['ortho'], sysd['default']['name'])
    # The mapping check: the interior point of every region must sample to its own area.
    for world, tex in textures.items():
        for name, a in tex.regions.items():
            for g in a['regions']:
                x, z = g['interior']
                got = tex.area(x, z)
                if got != name:
                    sys.exit('%s: texture mapping check failed: the interior point (%s, %s) of %s samples to %s' % (world, x, z, name, got))

    game_icons = collections.defaultdict(list)
    for i in icons:
        w = GAME_SPRITES.get(i['sprite'])
        if w and i['f'].startswith(WORLD_BUNDLE[w]):
            game_icons[w].append((i['sprite'], i['pos'][0], i['pos'][2]))
    for w in WORLD_BUNDLE:
        if not game_icons[w]:
            sys.exit('no game icons found for %s in icons.json' % w)

    # ---- the places ----
    rows = read_tsv(args.places)
    collections_ = {r['place']: r['hint'] for r in rows if r['table'] == 'collection'}
    exempt = {}     # place id -> (minimum room accepted, reason)
    for r in rows:
        if r['table'] == 'exempt':
            exempt[r['place']] = (float(r['extra']), r['hint'])
    skipped = set()
    for r in rows:
        if r['table'] == 'skip':
            for p in r['extra'].split(';'):
                if p not in by_prefix:
                    fail('skip %s: unknown artifact prefix %s' % (r['place'], p))
                else:
                    skipped.add(by_prefix[p][0])

    placed = []     # artifact places, in file order
    seen_ids = set()
    covered = collections.defaultdict(list)     # guid -> [place ids]
    for r in rows:
        if r['table'] != 'artifact':
            continue
        pid, world = r['place'], r['world']
        if ('artifact', pid) in seen_ids:
            fail('duplicate artifact place id %s' % pid)
        seen_ids.add(('artifact', pid))
        if world not in textures:
            fail('%s: unknown world %s' % (pid, world))
            continue
        if r['kind'] not in ('item', 'entrance', 'grate', 'fishing', 'vendor'):
            fail('%s: kind %s' % (pid, r['kind']))
        x, y, z = float(r['x']), float(r['y']), float(r['z'])
        derive = r['derive']
        if derive.startswith('in@') or derive.startswith('offset45@'):
            tex = textures[world]
            want = derive.split('@', 1)[1]
            if want not in tex.index:
                fail('%s: unknown fishing area %s' % (pid, want))
                continue
            if derive.startswith('in@'):
                got = tex.area(x, z)
                if got != want:
                    fail('%s: (%s, %s) samples to %s, not %s' % (pid, num(x), num(z), got, want))
            else:
                best = None
                for k, (dx, dz) in enumerate([(1, 0), (-1, 0), (0, 1), (0, -1), (.7071, .7071), (-.7071, .7071), (.7071, -.7071), (-.7071, -.7071)]):
                    cx, cz = x + dx * OFFSET, z + dz * OFFSET
                    if tex.area(cx, cz) != want:
                        continue
                    room = tex.clearance(cx, cz, want)
                    if best is None or room > best[0] + 1e-9:
                        best = (room, round(cx, 1), round(cz, 1))
                if best is None:
                    fail('%s: no point %d m from (%s, %s) lies inside %s' % (pid, OFFSET, num(x), num(z), want))
                    continue
                x, z = best[1], best[2]
        elif derive != '-':
            fail('%s: derive %s' % (pid, derive))
        since = r.get('since', '-')
        if since != '-' and not all(c.isdigit() or c == '.' for c in since):
            fail('%s: since %s' % (pid, since))
        area_name = derive.split('@', 1)[1] if '@' in derive else '-'
        guids, names, colls = [], [], []
        for item in r['extra'].split(';'):
            prefix, _, name = item.partition('=')
            if prefix not in by_prefix or not name:
                fail('%s: bad artifact entry "%s"' % (pid, item))
                continue
            g = by_prefix[prefix][0]
            if arts[g]['world'] != world:
                fail('%s: %s belongs to %s' % (pid, name, arts[g]['world']))
            if g in covered and r['kind'] != 'fishing':
                fail('%s: %s is already at %s' % (pid, name, covered[g]))
            covered[g].append(pid)
            guids.append(g)
            names.append(name)
            colls.append(collections_.get(arts[g]['collection'], arts[g]['collection']))
            if g in skipped:
                fail('%s: %s is also in a skip row' % (pid, name))
        if not guids:
            continue
        placed.append({'place': pid, 'world': world, 'x': x, 'y': y, 'z': z, 'kind': r['kind'], 'hint': r['hint'], 'area': area_name, 'since': since,
                       'guids': guids, 'names': names, 'colls': colls})

    fish = []
    for r in rows:
        if r['table'] != 'fish':
            continue
        pid, world = r['place'], r['world']
        if ('fish', pid) in seen_ids:
            fail('duplicate fish place id %s' % pid)
        seen_ids.add(('fish', pid))
        if world != 'Island':
            fail('%s: fish icons are for the island only' % pid)
            continue
        tex = textures[world]
        x, y, z = float(r['x']), float(r['y']), float(r['z'])
        area = r['extra']
        if area not in tex.index:
            fail('%s: unknown fishing area %s' % (pid, area))
            continue
        if area in EXCLUDED_AREAS:
            fail('%s: %s is left off on purpose (EXCLUDED_AREAS)' % (pid, area))
        if r['derive'] != 'in@' + area:
            fail('%s: a fish row needs derive in@%s' % (pid, area))
        got = tex.area(x, z)
        if got != area:
            fail('%s: (%s, %s) samples to %s, not %s' % (pid, num(x), num(z), got, area))
        fish.append({'place': pid, 'world': world, 'x': x, 'y': y, 'z': z, 'area': area, 'hint': r['hint']})

    # ---- the spacing rules ----
    for world in textures:
        mine = [(p['place'], p['x'], p['z']) for p in placed if p['world'] == world] + [('fish:' + f['place'], f['x'], f['z']) for f in fish if f['world'] == world]
        for i in range(len(mine)):
            a = mine[i]
            for b in mine[i + 1:]:
                d = math.hypot(a[1] - b[1], a[2] - b[2])
                if d < MIN_GAP - 1e-6:
                    fail('%s: %s and %s are %.1f m apart (need %d)' % (world, a[0], b[0], d, MIN_GAP))
            for sprite, gx, gz in game_icons[world]:
                d = math.hypot(a[1] - gx, a[2] - gz)
                if d < MIN_GAP - 1e-6:
                    fail('%s: %s is %.1f m from the game\'s "%s" icon (need %d)' % (world, a[0], d, sprite, MIN_GAP))

    # ---- room: how far each fish and fishing-artifact point is from the nearest cell of another area ----
    print('Room (m to the nearest cell of another area):')
    rooms = []
    for f in fish:
        rooms.append(('fish:' + f['place'], f['place'], textures[f['world']], f['x'], f['z'], f['area']))
    for p in placed:
        if p['area'] != '-':
            rooms.append((p['place'], p['place'], textures[p['world']], p['x'], p['z'], p['area']))
    for label, pid, tex, x, z, area in rooms:
        room = tex.clearance(x, z, area)
        note = ''
        if room < MIN_ROOM:
            if pid in exempt and room >= exempt[pid][0] - 1e-6:
                note = '  exempt: ' + exempt[pid][1]
            else:
                note = '  TOO LITTLE'
                fail('%s has %.1f m of room in %s (need %d, or an exempt row with a lower floor and a reason)' % (label, room, area, MIN_ROOM))
        print('  %-26s %6.1f%s' % (label, room, note))
    for pid in exempt:
        if not any(r[1] == pid for r in rooms):
            fail('exempt row for %s matches no fish or fishing point' % pid)

    # ---- coverage: every island area the fishing book shows has a fish point ----
    for key, sysd in fishsys.items():
        if sysd['scene'].startswith('Space'):
            continue
        have = {f['area'] for f in fish}
        for a in sysd['areas']:
            if a['book'] and a['name'] not in EXCLUDED_AREAS and a['name'] not in have:
                fail('the fishing book shows %s but no fish point is in it' % a['name'])

    # ---- who has no place ----
    missing = collections.defaultdict(list)
    for g, a in arts.items():
        if g not in covered and g not in skipped:
            missing[a['world']].append((g, a['internal']))
    if missing:
        print('\nArtifacts with no place:')
        for w in sorted(missing):
            for g, n in missing[w]:
                print('  %-6s %s  %s' % (w, g, n))
        fail('%d artifacts have no place yet' % sum(len(v) for v in missing.values()))

    if errors:
        sys.stderr.write('\nGATE FAILED:\n  ' + '\n  '.join(errors) + '\n')
        sys.exit(2)

    # ---- the tables ----
    os.makedirs(args.out, exist_ok=True)
    with open(os.path.join(args.out, 'artifacts.tsv'), 'w', encoding='utf-8', newline='\n') as f:
        f.write('# Cheats Menu museum artifact places. Generated by tools/mapdata/gen.py from tools/mapdata/places.tsv; edit that, not this.\n')
        f.write('# One row per icon. guids, names and collections are parallel lists joined by ";"; area is the fishing area of a fishing place, else none; since is the first game version that has the artifact (none = all). Positions are world metres; y greys the icon on the minimap.\n')
        f.write('place\tworld\tx\ty\tz\tkind\thint\tguids\tnames\tcollections\tarea\tsince\n')
        for p in placed:
            f.write('\t'.join([p['place'], p['world'], num(p['x']), num(p['y']), num(p['z']), p['kind'], p['hint'],
                               ';'.join(p['guids']), ';'.join(p['names']), ';'.join(p['colls']), p['area'], p['since']]) + '\n')
    with open(os.path.join(args.out, 'fish-areas.tsv'), 'w', encoding='utf-8', newline='\n') as f:
        f.write('# Cheats Menu uncaught-fish icon points, island only. Generated by tools/mapdata/gen.py from tools/mapdata/places.tsv; edit that, not this.\n')
        f.write('# area is the game\'s FishAreaScriptableObject name. The species come from the game at run time.\n')
        f.write('place\tworld\tx\ty\tz\tarea\thint\n')
        for p in fish:
            f.write('\t'.join([p['place'], p['world'], num(p['x']), num(p['y']), num(p['z']), p['area'], p['hint']]) + '\n')

    for w in textures:
        n = [p for p in placed if p['world'] == w]
        n_art = sum(len(p['guids']) for p in n)
        print('%s: %d artifact icons (%d artifact entries), %d fish icons' % (w, len(n), n_art, len([x for x in fish if x['world'] == w])))
    print('wrote artifacts.tsv and fish-areas.tsv to', os.path.normpath(args.out))


if __name__ == '__main__':
    main()
