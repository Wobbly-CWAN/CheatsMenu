"""Extract shop catalogs, clothes/vehicle registries and reward lists for one game version.
usage (cwd = work dir holding cat/idx/byclass pickles): python -I extract.py <aa dir> <tag>
Writes ex_<tag>.json."""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import json, pickle
from collections import Counter
from lib import R

aa, tag = sys.argv[1], sys.argv[2]
r = R(aa, 'cat%s.pkl' % tag, 'idx%s.pkl' % tag)
by = pickle.load(open('byclass%s.pkl' % tag, 'rb'))
# (cab, path id) -> script class, from the scan. Some 1.0 objects carry [SerializeReference] data UnityPy
# cannot read, so the class must not depend on reading the whole MonoBehaviour.
scache = {(n, pid): c for c, lst in by.items() for f, n, pid in lst}

def cls_of(sf, o):
    return scache.get((sf.name, o.path_id))

def objs(cls):
    for f, n, pid in by.get(cls, []):
        sf = r.sf_by_cab(n)
        yield f, sf, sf.objects[pid]

ncache = {}
def name_of(key):
    if not key:
        return None
    if key in ncache:
        return ncache[key]
    v = None
    if key in r.K:
        sf, o = r.asset(key)
        try:
            v = r.tt(o).get('m_Name')
        except Exception as ex:
            v = '<%s>' % ex
    ncache[key] = v
    return v

gcache = {}
gextra = {}
def prefab_guid(key):
    """guidString of the FIRST GUIDComponent on the prefab root. ClothingPiece.GetGuid / PlayerVehicle.GetGuid use
    GetComponent<GUIDComponent>(), which returns the first one in component order. Extra ones are kept in gextra."""
    if key in gcache:
        return gcache[key]
    v = None
    try:
        sf, o = r.asset(key)
        if o.type.name == 'GameObject':
            for c in r.tt(o)['m_Component']:
                p = c['component']
                if p['m_FileID'] != 0:
                    continue
                co = sf.objects.get(p['m_PathID'])
                if co is not None and co.type.name == 'MonoBehaviour' and cls_of(sf, co) == 'GUIDComponent':
                    g = r.tt(co).get('guidString')
                    if v is None:
                        v = g
                    else:
                        gextra.setdefault(key, []).append(g)
    except Exception as ex:
        v = None
    gcache[key] = v
    return v

out = dict(tag=tag)
TYPES = {0: 'none', 1: 'hat', 2: 'top', 3: 'bottom', 4: 'outfit'}

# registries
sf, o = r.asset('Game/ScriptableObject/Data/AllClothingAssetReferences.asset')
out['clothes_all'] = [dict(guid=c['clothingGuidStr'], key=c['clothingPrefab']['reference']['m_AssetGUID'],
                           type=TYPES.get(c['selectionType'], c['selectionType']),
                           name=name_of(c['clothingPrefab']['reference']['m_AssetGUID']))
                      for c in r.tt(o)['clothings']]
out['vehicles_all'] = []
for w in ['Game', 'Space']:
    k = '%s/ScriptableObject/Data/AllVehiclesAssetReferences.asset' % w
    if k not in r.K:
        continue
    sf, o = r.asset(k)
    for v in r.tt(o)['vehicleAssetReferences']:
        g = v['prefab']['m_AssetGUID']
        out['vehicles_all'].append(dict(world=w, guid=v['guidStr'], key=g, name=name_of(g)))

# shop catalogs
shop = []
for cls, sub in [('ShopClothesHatCatalog', 'hat'), ('ShopClothesTopCatalog', 'top'),
                 ('ShopClothesBottomCatalog', 'bottom'), ('ShopClothesOutfitCatalog', 'outfit')]:
    for f, sf, o in objs(cls):
        d = r.tt(o)
        shop.append(dict(cls=cls, sub=sub, file=f, pid=o.path_id, name=d['m_Name'],
                         keys=[x['clothingPrefabReference']['m_AssetGUID'] for x in d['clothingPieces']]))
for f, sf, o in objs('ShopVehiclesCatalog'):
    d = r.tt(o)
    shop.append(dict(cls='ShopVehiclesCatalog', sub='vehicle', file=f, pid=o.path_id, name=d['m_Name'],
                     keys=[x['vehiclePrefab']['m_AssetGUID'] for x in d['vehicles']]))
out['shop'] = shop

# rewards
def reward_items(sf, ptr):
    t, ro = r.deref(sf, ptr)
    if ro is None:
        return dict(cls='UNRESOLVED', keys=[])
    cls = cls_of(t, ro)
    rd = r.tt(ro)
    if cls == 'RewardClothesData' and 'clothingPiecesRef' not in rd:
        return dict(cls=cls, name=rd.get('m_Name'), keys=[], legacy=True)   # 0.9 stores PPtrs, not AssetReferences
    if cls == 'RewardClothesData':
        return dict(cls=cls, name=rd.get('m_Name'), keys=[x['m_AssetGUID'] for x in rd['clothingPiecesRef']])
    if cls == 'RewardVehicleData':
        return dict(cls=cls, name=rd.get('m_Name'), keys=[rd['vehiclePrefab']['m_AssetGUID']])
    if cls == 'RewardPetData':
        return dict(cls=cls, name=rd.get('m_Name'), keys=[], pet=rd['petPrefab']['m_AssetGUID'])
    return dict(cls=cls, name=rd.get('m_Name'), keys=[], fields=[k for k in rd if k not in ('m_GameObject', 'm_Enabled', 'm_Script', 'm_Name')])

def root_name(sf, go):
    seen = 0
    while seen < 50:
        seen += 1
        gd = r.tt(go); par = None
        for c in gd['m_Component']:
            co = sf.objects.get(c['component']['m_PathID']) if c['component']['m_FileID'] == 0 else None
            if co is not None and co.type.name in ('Transform', 'RectTransform'):
                par = r.tt(co)['m_Father']['m_PathID']
        if not par:
            return gd['m_Name']
        go = sf.objects[r.tt(sf.objects[par])['m_GameObject']['m_PathID']]
    return '?'

rew = []   # one row per reward entry
for cls, fields in [('WorldMissionReward', ['rewardDatas', 'rewardDatasOnlyOnce']),
                    ('MissionMuseumCollectionData', ['rewards']),
                    ('MissionCommonComponentReward', None)]:
    for f, sf, o in objs(cls):
        d = r.tt(o)
        go = sf.objects[d['m_GameObject']['m_PathID']]
        src = root_name(sf, go)
        if fields is None:   # componentRewardDatas[].rewards  (secondary payout path)
            lists = [('componentRewardDatas.rewards', [q for cd in d['componentRewardDatas'] for q in cd['rewards']])]
        else:
            lists = [(fl, d[fl]) for fl in fields]
        for fl, ptrs in lists:
            for q in ptrs:
                it = reward_items(sf, q)
                rew.append(dict(comp=cls, field=fl, mission=src, **it))
out['rewards'] = rew

# every RewardClothesData / RewardVehicleData object in the bundles (any reward path, informational)
anyr = []
for cls in ['RewardClothesData', 'RewardVehicleData']:
    for f, sf, o in objs(cls):
        d = r.tt(o)
        if cls == 'RewardClothesData':
            ks = [x['m_AssetGUID'] for x in d['clothingPiecesRef']] if 'clothingPiecesRef' in d else []
        else:
            ks = [d['vehiclePrefab']['m_AssetGUID']] if 'vehiclePrefab' in d else []
        anyr.append(dict(cls=cls, name=d.get('m_Name'), keys=ks, file=f, pid=o.path_id))
out['reward_objects'] = anyr

# AllRewards.asset (registry, informational)
allr = []
for w in ['Game', 'Space']:
    k = '%s/ScriptableObject/Data/AllRewards.asset' % w
    if k not in r.K:
        continue
    sf, o = r.asset(k)
    for q in r.tt(o)['rewardDatas']:
        allr.append(dict(world=w, **reward_items(sf, q)))
out['allrewards'] = allr

# prefab-level GUIDs for every key we may report
keys = set()
for s in shop: keys.update(s['keys'])
for x in rew: keys.update(x['keys'])
for x in anyr: keys.update(x['keys'])
out['prefab_guid'] = {k: prefab_guid(k) for k in sorted(keys)}
out['prefab_guid_extra'] = gextra
out['names'] = {k: name_of(k) for k in sorted(keys)}
json.dump(out, open('ex_%s.json' % tag, 'w'), indent=1)
print(tag, 'clothes_all', len(out['clothes_all']), 'veh_all', len(out['vehicles_all']), 'shops', len(shop), 'rewards', len(rew),
      Counter((x['comp'], x['cls']) for x in rew))
