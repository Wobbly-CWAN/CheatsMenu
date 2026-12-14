import UnityPy,glob,os,pickle,sys,struct
from multiprocessing import Pool
def one(f):
    try:
        env=UnityPy.load(f); scripts={}; mbs=[]
        for fl in env.files.values():
            if not hasattr(fl,'files'): continue
            for n,sf in fl.files.items():
                if not hasattr(sf,'objects'): continue
                ext=[x.path.split('/')[-1] for x in sf.externals]
                for pid,o in sf.objects.items():
                    t=o.type.name
                    if t=='MonoScript':
                        d=o.read_typetree(check_read=False); scripts[(n,pid)]=d['m_ClassName']
                    elif t=='MonoBehaviour':
                        r=o.get_raw_data()
                        sfid,spid=struct.unpack_from('<iq',r,16)
                        cab=n if sfid==0 else (ext[sfid-1] if sfid-1<len(ext) else '?')
                        mbs.append((n,pid,cab,spid))
        return os.path.basename(f),scripts,mbs
    except Exception as ex:
        return os.path.basename(f),str(ex),[]
if __name__=='__main__':
    fs=sorted(glob.glob(sys.argv[1]+'/*.bundle'))
    with Pool(20) as p: res=p.map(one,fs,chunksize=8)
    pickle.dump(res,open(sys.argv[2],'wb'))
    print(len(res), sum(isinstance(v,str) for _,v,_ in res))
