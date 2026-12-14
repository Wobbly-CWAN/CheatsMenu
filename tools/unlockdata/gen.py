#!/usr/bin/env python3
"""Regenerate CheatsMenu/Data/shop-items-<ver>.tsv for every game version.

Run with a Python that has UnityPy:  <venv>/bin/python -I gen.py [--work DIR] [--out DIR] [--force]
See README.md. Never writes to the game folders.
"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import argparse, datetime, json, re, subprocess

HERE = os.path.dirname(os.path.abspath(__file__))
# Game folders, from the environment (see README.md): the Steam game (1.2) and a folder of older builds.
STEAM_GAME = os.environ.get('UNLOCKDATA_STEAM_GAME', '')       # .../steamapps/common/Wobbly Life
COPIES = os.environ.get('UNLOCKDATA_OLD_BUILDS', '')           # holds dl-0.9.6.5, dl-1.0.0.3, dl-1.1.0.0
STEAM = os.path.join(STEAM_GAME, 'SharedAssets/aa')
# version -> (work tag, aa folder holding catalog.json and StandaloneWindows64)
VERSIONS = {
    '0.9.6.5': ('0965', COPIES + '/dl-0.9.6.5/Wobbly Life_Data/StreamingAssets/aa'),
    '1.0.0.3': ('1003', COPIES + '/dl-1.0.0.3/Wobbly Life_Data/StreamingAssets/aa'),
    '1.1.0.0': ('1100', COPIES + '/dl-1.1.0.0/SharedAssets/aa'),
    '1.2.0.0': ('1200', STEAM),
}
REWARD_VERSIONS = ['1.0.0.3', '1.1.0.0', '1.2.0.0']
# Sanity floors so an extraction that silently read nothing cannot produce an empty reward union
# (1.2 has 69 WorldMissionReward entries with clothes/vehicle/pet items and 18 museum ones).
MIN_MISSION_REWARD_ITEMS = 40
MIN_MUSEUM_REWARD_ITEMS = 10

DEFAULT_WORK = os.environ.get('UNLOCKDATA_WORK') or os.path.expanduser('~/.cache/cheatsmenu-unlockdata')


def die(msg):
    sys.stderr.write('\nGATE FAILED: %s\n' % msg)
    sys.exit(2)


def run(script, args, cwd):
    # -I: the game folders are downloaded data, never let them (or cwd) feed sys.path
    cmd = [sys.executable, '-I', os.path.join(HERE, script)] + args
    print('  $', ' '.join(os.path.basename(c) if c == cmd[2] else c for c in cmd), flush=True)
    subprocess.run(cmd, cwd=cwd, check=True)


def prepare(ver, work, force):
    tag, aa = VERSIONS[ver]
    bundles = aa + '/StandaloneWindows64'
    if not os.path.isdir(bundles) or not os.path.isfile(aa + '/catalog.json'):
        sys.exit('missing game folder for %s: %s' % (ver, aa))
    def need(name): return force or not os.path.exists(os.path.join(work, name))
    if need('cat%s.pkl' % tag): run('cat.py', [aa + '/catalog.json', 'cat%s.pkl' % tag], work)
    if need('idx%s.pkl' % tag): run('idx.py', [bundles, 'idx%s.pkl' % tag], work)
    if need('scan%s.pkl' % tag): run('scan.py', [bundles, 'scan%s.pkl' % tag], work)
    if need('byclass%s.pkl' % tag): run('byclass.py', [tag], work)
    run('extract.py', [aa, tag], work)
    return json.load(open(os.path.join(work, 'ex_%s.json' % tag))), bundles


def norm(g):
    """Guid string -> 32 lowercase hex (System.Guid 'N' format)."""
    h = g.replace('-', '').lower()
    if not re.fullmatch(r'[0-9a-f]{32}', h):
        return None
    return h


def resolve(ex):
    """Per version: asset key -> (kind, game guid, sub-or-world, prefab name)."""
    m = {}
    for c in ex['clothes_all']:
        g = norm(c['guid'] or '')
        m[c['key']] = ('clothes', g, c['type'], c['name'])
    for v in ex['vehicles_all']:
        g = norm(v['guid'] or '')
        if v['key'] not in m:
            m[v['key']] = ('vehicle', g, v['world'], v['name'])
    return m


def shop_items(ex, reg, problems):
    """-> {guid: dict(kind, sub, name, key)} for the shop catalogs of one version."""
    items = {}
    for cat in ex['shop']:
        for key in cat['keys']:
            if not key:
                continue
            ent = reg.get(key)
            kind = 'vehicle' if cat['cls'] == 'ShopVehiclesCatalog' else 'clothes'
            if ent is None or ent[1] is None or ent[0] != kind:
                problems.append('shop item %s (%s) in %s is not in the %s registry' % (key, ex['names'].get(key), cat['name'], kind))
                continue
            _, g, sub, name = ent
            pg = norm(ex['prefab_guid'].get(key) or '')
            if pg != g:
                problems.append('prefab GUIDComponent %s differs from registry guid %s for %s' % (pg, g, name))
                continue
            if kind == 'clothes':
                if sub != cat['sub']:
                    problems.append('%s: catalog %s says %s, registry says %s' % (name, cat['name'], cat['sub'], sub))
                    continue
            if g in items and (items[g]['sub'], items[g]['kind']) != (sub, kind):
                problems.append('guid %s listed under two subs' % g)
                continue
            items[g] = dict(kind=kind, sub=sub, name=name, key=key, guid=g, pguid=pg, catalogs=set())
            items[g]['catalogs'].add(cat['name'])
    return items


def reward_union(exs, regs):
    """Primary rewards (the ones the auto-complete check counts) over the reward versions."""
    guids, keys, pguids, names = {}, {}, {}, {}
    stats = {}
    for ver in REWARD_VERSIONS:
        ex, reg = exs[ver], regs[ver]
        n_m = n_c = 0
        for rw in ex['rewards']:
            if rw['comp'] == 'WorldMissionReward':
                n_m += len(rw['keys'])
            elif rw['comp'] == 'MissionMuseumCollectionData':
                n_c += len(rw['keys'])
            else:
                continue
            for key in rw['keys']:
                ent = reg.get(key)
                tag = '%s %s %s' % (ver, rw['comp'], rw['mission'])
                if ent is None or ent[1] is None:
                    # reward points at something the registry does not know: keep it by AssetGUID/prefab GUID/name
                    pass
                else:
                    guids.setdefault(ent[1], []).append(tag)
                keys.setdefault(key, []).append(tag)
                pg = norm(ex['prefab_guid'].get(key) or '')
                if pg:
                    pguids.setdefault(pg, []).append(tag)
                nm = ex['names'].get(key)
                if nm:
                    names.setdefault(nm, []).append(tag)
        stats[ver] = (n_m, n_c)
        if n_m < MIN_MISSION_REWARD_ITEMS or n_c < MIN_MUSEUM_REWARD_ITEMS:
            die('%s: only %d mission and %d museum reward items were read (floors %d / %d); '
                'the reward union would be incomplete' % (ver, n_m, n_c, MIN_MISSION_REWARD_ITEMS, MIN_MUSEUM_REWARD_ITEMS))
    return guids, keys, pguids, names, stats


def write_tsv(path, ver, bundles, rows):
    head = ('# Cheats Menu shop items for game %s. Generated by tools/unlockdata/gen.py on %s from %s. '
            'Shop items minus every mission and museum reward of 1.0.0.3, 1.1.0.0 and 1.2.0.0.\n'
            % (ver, datetime.date.today().isoformat(), bundles.replace(STEAM_GAME, '<steam game>').replace(COPIES, '<old builds>')))
    with open(path, 'w', encoding='utf-8', newline='\n') as f:
        f.write(head)
        f.write('kind\tsub\tguid\tname\n')
        for r in rows:
            f.write('%s\t%s\t%s\t%s\n' % (r['kind'], r['sub'], r['guid'], r['name']))


def read_tsv(path):
    rows = []
    for ln in open(path, encoding='utf-8').read().split('\n'):
        if not ln or ln.startswith('#') or ln.startswith('kind\t'):
            continue
        k, s, g, n = ln.split('\t')
        rows.append(dict(kind=k, sub=s, guid=g, name=n))
    return rows


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--work', default=DEFAULT_WORK, help='scratch dir for pickles/json (outside the repo and the game folders)')
    ap.add_argument('--out', default=os.path.join(HERE, '..', '..', 'CheatsMenu', 'Data'), help='where the .tsv files go')
    ap.add_argument('--force', action='store_true', help='rebuild the bundle indexes even if cached')
    a = ap.parse_args()
    if not STEAM_GAME or not COPIES:
        sys.exit('Set UNLOCKDATA_STEAM_GAME (the Steam "Wobbly Life" folder, game 1.2) and UNLOCKDATA_OLD_BUILDS '
                 '(the folder holding dl-0.9.6.5, dl-1.0.0.3 and dl-1.1.0.0). See README.md.')
    work = os.path.abspath(a.work); out = os.path.abspath(a.out)
    for d in (work, out):
        os.makedirs(d, exist_ok=True)
    for ver, (tag, aa) in VERSIONS.items():
        for g in (work, out):
            if os.path.abspath(g).startswith(os.path.abspath(aa)):
                sys.exit('refusing to write inside a game folder: %s' % g)

    exs, regs, bund = {}, {}, {}
    for ver in VERSIONS:
        print('== %s' % ver, flush=True)
        exs[ver], bund[ver] = prepare(ver, work, a.force)
        regs[ver] = resolve(exs[ver])

    ug, uk, up, un, rstats = reward_union(exs, regs)
    print('reward union: %d guids, %d asset keys, %d prefab guids, %d names; per version (mission, museum) items %s'
          % (len(ug), len(uk), len(up), len(un), rstats))

    facts = dict(reward_stats=rstats, versions={})
    outputs = {}
    for ver in VERSIONS:
        ex, reg = exs[ver], regs[ver]
        problems = []
        items = shop_items(ex, reg, problems)
        dropped = []
        keep = []
        for g, it in items.items():
            if g in ug:
                dropped.append(dict(it, why=ug[g][:3], catalogs=sorted(it['catalogs'])))
            else:
                keep.append(it)
        rows = sorted(keep, key=lambda r: (r['kind'], r['sub'], r['name'], r['guid']))
        outputs[ver] = rows
        path = os.path.join(out, 'shop-items-%s.tsv' % ver)
        write_tsv(path, ver, bund[ver], rows)
        # informational: kept shop items that appear in other reward paths
        prim = set(ug)
        other = {}
        for ro in list(ex['reward_objects']) + [r for r in ex['rewards'] if r['comp'] == 'MissionCommonComponentReward']:
            for key in ro['keys']:
                e = reg.get(key)
                if e and e[1] and e[1] not in prim:
                    other.setdefault(e[1], set()).add('%s:%s' % (ro.get('comp', ro['cls']), ro.get('mission') or ro['name']))
        facts['versions'][ver] = dict(
            clothes=sum(r['kind'] == 'clothes' for r in rows), vehicles=sum(r['kind'] == 'vehicle' for r in rows),
            by_sub={s: sum(1 for r in rows if r['sub'] == s) for s in sorted({r['sub'] for r in rows})},
            shop_total=len(items), dropped=[dict(name=d['name'], kind=d['kind'], sub=d['sub'], guid=d['guid'], catalogs=d['catalogs'], why=d['why']) for d in dropped],
            problems=problems,
            also_other_rewards=[dict(name=r['name'], kind=r['kind'], sub=r['sub'], guid=r['guid'], via=sorted(other[r['guid']])) for r in rows if r['guid'] in other],
            catalogs=sorted({(c['cls'], c['name']) for c in ex['shop']}),
        )
        print('%s: %d clothes, %d vehicles (%d shop items, %d dropped as rewards, %d problems)' % (
            ver, facts['versions'][ver]['clothes'], facts['versions'][ver]['vehicles'], len(items), len(dropped), len(problems)))
        for p in problems:
            print('  WARN', p)
    json.dump(facts, open(os.path.join(work, 'gen-facts.json'), 'w'), indent=1, default=list)

    # ---- the safety gate: re-read the files that were just written and check them against the reward union ----
    bad = []
    for ver in VERSIONS:
        for p in facts['versions'][ver]['problems']:
            bad.append('%s: shop item not written: %s' % (ver, p))
        path = os.path.join(out, 'shop-items-%s.tsv' % ver)
        rows = read_tsv(path)
        if len(rows) != len(outputs[ver]):
            bad.append('%s: file has %d rows, expected %d' % (ver, len(rows), len(outputs[ver])))
        seen = set()
        for r in rows:
            g = r['guid']
            if not re.fullmatch(r'[0-9a-f]{32}', g):
                bad.append('%s: malformed guid %r (%s)' % (ver, g, r['name']))
            if g in seen:
                bad.append('%s: duplicate guid %s (%s)' % (ver, g, r['name']))
            seen.add(g)
            if g in ug:
                bad.append('%s: %s %s %s is a reward (%s)' % (ver, r['kind'], r['sub'], r['name'], ug[g][:3]))
            if g in up:
                bad.append('%s: %s prefab GUID %s is a reward (%s)' % (ver, r['name'], g, up[g][:3]))
        for it in outputs[ver]:
            if it['pguid'] in ug or it['pguid'] in up:
                bad.append('%s: %s prefab GUIDComponent %s is a reward (%s)' % (ver, it['name'], it['pguid'], (ug.get(it['pguid']) or up[it['pguid']])[:3]))
            if it['key'] in uk:
                bad.append('%s: %s AssetGUID %s is a reward (%s)' % (ver, it['name'], it['key'], uk[it['key']][:3]))
            if it['name'] in un:
                bad.append('%s: %s has the same prefab name as a reward (%s)' % (ver, it['name'], un[it['name']][:3]))
    if bad:
        for b in bad:
            sys.stderr.write('  ' + b + '\n')
        for ver in VERSIONS:   # never leave files that failed the gate behind
            try: os.remove(os.path.join(out, 'shop-items-%s.tsv' % ver))
            except OSError: pass
        die('%d reward item(s) or malformed rows in the output; the .tsv files were deleted' % len(bad))
    print('GATE PASSED: no output GUID, prefab GUID, AssetGUID or prefab name is in the reward union.')


if __name__ == '__main__':
    main()
