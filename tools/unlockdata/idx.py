import UnityPy,glob,os,pickle,sys
from multiprocessing import Pool
def one(f):
    try:
        env=UnityPy.load(f)
        out=[]
        for fl in env.files.values():
            if hasattr(fl,'files'):
                for n,sf in fl.files.items():
                    if hasattr(sf,'objects'):
                        cont={}
                        for pid,o in sf.objects.items():
                            if o.type.name=='AssetBundle':
                                d=o.read_typetree()
                                cont={k:v['asset']['m_PathID'] for k,v in d['m_Container']}
                        out.append((n,cont))
        return os.path.basename(f),out
    except Exception as ex:
        return os.path.basename(f),str(ex)
if __name__=='__main__':
    root=sys.argv[1]; fs=sorted(glob.glob(root+'/*.bundle'))
    with Pool(16) as p: res=p.map(one,fs,chunksize=8)
    pickle.dump(dict(res),open(sys.argv[2],'wb'))
    print(len(res), sum(isinstance(v,str) for _,v in res))
