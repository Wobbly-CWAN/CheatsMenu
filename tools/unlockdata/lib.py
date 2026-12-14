import UnityPy,pickle,os,sys
class R:
    def __init__(s,aa,cat,idx):
        s.B=aa+'/StandaloneWindows64/'
        s.ids,s.b,s.e=pickle.load(open(cat,'rb'))
        s.K={}
        for k,ents in s.b: s.K.setdefault(k,ents)
        s.idx=pickle.load(open(idx,'rb'))
        s.cab2file={}
        for f,v in s.idx.items():
            if isinstance(v,str): continue
            for n,c in v: s.cab2file[n]=f
        s.envs={}; s.sfs={}
    def own(s,key):
        """addressable key -> (bundlefile, containerkey)"""
        x=s.K[key][0]; dk=s.e[x][2]
        bun=os.path.basename(s.ids[s.e[s.b[dk][1][0]][0]].replace('\\','/')) if dk>=0 else None
        return bun,s.ids[s.e[x][0]]
    def sf_by_cab(s,cab):
        cab=cab.split('/')[-1]
        if cab in s.sfs: return s.sfs[cab]
        f=s.cab2file.get(cab)
        if f is None: return None
        if f not in s.envs: s.envs[f]=UnityPy.load(s.B+f)
        for fl in s.envs[f].files.values():
            if hasattr(fl,'files'):
                for n,sf in fl.files.items():
                    if hasattr(sf,'objects'): s.sfs[n]=sf
        return s.sfs.get(cab)
    def asset(s,key):
        bun,ck=s.own(key)
        for n,c in s.idx[bun]:
            if ck in c:
                sf=s.sf_by_cab(n); return sf,sf.objects[c[ck]]
        raise KeyError(key)
    def deref(s,sf,ptr):
        fid=ptr['m_FileID']; pid=ptr['m_PathID']
        if pid==0: return None,None
        if fid==0: return sf,sf.objects.get(pid)
        t=s.sf_by_cab(sf.externals[fid-1].path)
        return t,(t.objects.get(pid) if t else None)
    def tt(s,o):
        try: return o.read_typetree()
        except ValueError as ex:
            # Some 1.0 / 0.9 objects end in a ManagedReferencesRegistry UnityPy cannot parse
            # ("Failed to get ref type node"). Read everything before it.
            node=o.serialized_type.node
            keep=[c for c in node.m_Children if c.m_Name!='references']
            if len(keep)==len(node.m_Children): raise
            n2=type(node)(m_Level=node.m_Level,m_Type=node.m_Type,m_Name=node.m_Name,m_ByteSize=node.m_ByteSize,
                          m_Version=node.m_Version,m_Children=keep,m_TypeFlags=node.m_TypeFlags,m_VariableCount=node.m_VariableCount,
                          m_Index=node.m_Index,m_MetaFlag=node.m_MetaFlag)
            return o.read_typetree(n2,check_read=False)
    def name(s,sf,o):
        if o is None: return None
        t=o.type.name
        try:
            d=o.read_typetree()
            return d.get('m_Name')
        except Exception as ex: return '<%s>'%ex
    def script(s,sf,o):
        d=o.read_typetree(); sf2,so=s.deref(sf,d['m_Script'])
        return so.read_typetree()['m_ClassName'] if so else None
    def guid_name(s,g):
        """addressable asset guid -> (name, type)"""
        if g not in s.K: return None,None
        sf,o=s.asset(g); d=o.read_typetree()
        return d.get('m_Name'),o.type.name
