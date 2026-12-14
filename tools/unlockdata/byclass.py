import sys; TAG=sys.argv[1]
import pickle,collections
res=pickle.load(open('scan'+TAG+'.pkl','rb'))
scripts={}
for f,s,m in res:
    scripts.update(s)
obj=collections.defaultdict(list)  # class -> [(file,cab,pid)]
miss=0
for f,s,m in res:
    for n,pid,cab,spid in m:
        c=scripts.get((cab,spid))
        if c is None: miss+=1; continue
        obj[c].append((f,n,pid))
print(len(scripts),sum(len(v) for v in obj.values()),miss)
pickle.dump(dict(obj),open('byclass'+TAG+'.pkl','wb'))
import re
for c in sorted(obj):
    if re.search(r'Catalog|WorldMission|MissionMuseum|Telephone|RewardData|Reward.*Data|AllPets|AllVeh|AllRew|AllCloth',c): print(c,len(obj[c]))
