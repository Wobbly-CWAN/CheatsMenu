import json,base64,struct,pickle,sys
def decode(path):
    c=json.load(open(path))
    kd=base64.b64decode(c['m_KeyDataString']); bd=base64.b64decode(c['m_BucketDataString']); ed=base64.b64decode(c['m_EntryDataString'])
    ids=c['m_InternalIds']
    i32=lambda b,o: struct.unpack_from('<i',b,o)[0]
    # keys by offset
    keyat={}
    n=i32(kd,0); # count
    o=4
    keys_by_off={}
    for _ in range(n):
        start=o; t=kd[o]; o+=1
        if t in(0,1):
            l=kd[o] if False else i32(kd,o); o+=4
            s=kd[o:o+l].decode('ascii' if t==0 else 'utf-16-le','replace'); o+=l; v=s
        elif t==2: v=struct.unpack_from('<I',kd,o)[0]; o+=4
        elif t==3: v=struct.unpack_from('<H',kd,o)[0]; o+=2
        elif t==4: v=i32(kd,o); o+=4
        elif t==5: l=kd[o]; o+=1; v=kd[o:o+l].hex(); o+=l
        elif t==6: l=i32(kd,o);o+=4; v=kd[o:o+l]; o+=l
        else: raise Exception('keytype %d'%t)
        keys_by_off[start]=v
    nb=i32(bd,0); o=4; buckets=[]
    for _ in range(nb):
        ko=i32(bd,o); ec=i32(bd,o+4); o+=8
        ents=[i32(bd,o+4*j) for j in range(ec)]; o+=4*ec
        buckets.append((keys_by_off.get(ko,ko),ents))
    ne=i32(ed,0); entries=[]
    for j in range(ne):
        e=struct.unpack_from('<7i',ed,4+28*j); entries.append(e)
    return ids,buckets,entries
if __name__=='__main__':
    ids,buckets,entries=decode(sys.argv[1])
    pickle.dump((ids,buckets,entries),open(sys.argv[2],'wb'))
    print(len(ids),len(buckets),len(entries))
