"""How much road is really under water, from the heights: python -I road_water_check.py <module folder name> <scene> <out.pkl>.
countryside_status.py's "road length with a water plane on its centre line" has no heights, and most of it is plane hidden under
dry ground (planes run on under their banks). Prints km by depth and the worst runs off bridge decks. Scene terrain only, 12.7 m."""
import os
import sys
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'navmesh'))
import re,math,pickle,collections
import numpy as np, terrain_bin as tb, countryside_status as cs
MODS='C:/Program Files (x86)/Steam/steamapps/common/Mount & Blade II Bannerlord/Modules/'
mod,scene,out=sys.argv[1:4]; M=MODS+mod
sd=M+'/SceneObj/'+scene
xs=open(sd+'/scene.xscene',encoding='utf-8').read()
t=re.search(r'<terrain [^>]*>',xs).group(0); g=lambda k:re.search(k+r'="([-\d.]+)"',t).group(1)
nx,ny,ns=int(g('node_dimension_x')),int(g('node_dimension_y')),float(g('node_size')); lo,hi=float(g('min_height')),float(g('max_height'))
d=tb.read(sd+'/terrain.bin',nx*ny); HG=d['chunks']['HGHT']['nodes']
cache={}
def node(a,b):
    k=b*nx+a
    if k not in cache: cache[k]=np.array(tb.node_pngs(HG[k]),dtype=np.float32)/65535*(hi-lo)+lo
    return cache[k]
def h(x,y):
    a,b=min(int(x//ns),nx-1),min(int(y//ns),ny-1)
    H=node(a,b); n=H.shape[0]-1
    u,v=(x-a*ns)/ns*n,(y-b*ns)/ns*n
    i,j=min(int(v),n-1),min(int(u),n-1); s,r=u-j,v-i
    return float((H[i,j]*(1-s)+H[i,j+1]*s)*(1-r)+(H[i+1,j]*(1-s)+H[i+1,j+1]*s)*r)
B=collections.defaultdict(list)
for r in cs.tsv(M+f'/water_planes_{scene}.tsv'):
    x,y,z,sx,sy=(float(v) for v in r[:5])
    for bi in range(int((x-sx/2)//200),int((x+sx/2)//200)+1):
        for bj in range(int((y-sy/2)//200),int((y+sy/2)//200)+1):
            B[bi,bj].append((x-sx/2,x+sx/2,y-sy/2,y+sy/2,z))
def water(x,y):
    w=None
    for a,b,c,e,z in B.get((int(x//200),int(y//200)),()):
        if a<=x<=b and c<=y<=e and (w is None or z>w): w=z
    return w
segs,_=cs.load_roads(M,scene)
br=[(a,b,n) for n,a,b in cs.bridges_in_scene(M,scene)]
bx=np.array([(a,b) for a,b,_ in br])
sett=[]
for l in open(M+f'/native_settlements_{scene}.tsv',encoding='utf-8'):
    r=l.rstrip('\n').split('\t')
    if len(r)>7 and r[0] and not r[0].startswith('#'):
        try: sett.append((r[0],float(r[2]),float(r[3]),float(r[7])))
        except: pass
sxy=np.array([(a,b) for _,a,b,_ in sett]); srad=np.array([s[3] for s in sett])
STEP=4.0; rows=[]; runs=[]
for si,s in enumerate(segs):
    p,_d=cs.resample(s['pts'],STEP)
    cur=None
    for k,(x,y) in enumerate(p):
        w=water(x,y)
        wet=False
        if w is not None:
            gz=h(x,y); dep=w-gz
            rows.append((si,s['tier'],x,y,w,gz,dep))
            if dep>0.05:
                wet=True
                if cur is None: cur=dict(seg=si,tier=s['tier'],k0=k,pts=[],dep=[],w=w)
                cur['pts'].append((x,y)); cur['dep'].append(dep); cur['k1']=k
        if not wet and cur is not None:
            if k-cur['k1']>2: runs.append(cur); cur=None
    if cur is not None: runs.append(cur)
for r in runs:
    P=np.array(r['pts']); mid=P[len(P)//2]
    r['len']=(r['k1']-r['k0']+1)*STEP; r['max']=max(r['dep']); r['mean']=float(np.mean(r['dep'])); r['x'],r['y']=float(mid[0]),float(mid[1])
    dB=np.hypot(*(bx-mid).T); r['bridge']=float(dB.min()); r['bname']=br[int(dB.argmin())][2]
    # on a deck: most of the run within 30 m of a bridge piece
    dd=np.array([np.hypot(*(bx-q).T).min() for q in P]); r['ondeck']=float((dd<30).mean())
    dS=np.hypot(*(sxy-mid).T); j=int((dS-srad).argmin()); r['sett']=sett[j][0]; r['sin']=float(dS[j]-srad[j])
pickle.dump(dict(rows=rows,runs=runs),open(out,'wb'),protocol=4)
A=np.array([(q[1]=='T1' or q[1]==1,q[6]) for q in rows],dtype=float) if rows else np.zeros((0,2))
dep=np.array([q[6] for q in rows]); print(scene,'road length with a plane over it km',round(len(rows)*STEP/1000,1))
for a,b in ((-1e9,0.0),(0,0.05),(0.05,0.3),(0.3,0.8),(0.8,1.5),(1.5,3),(3,1e9)):
    print(f'  depth {a:7.2f}..{b:7.2f}: {((dep>a)&(dep<=b)).sum()*STEP/1000:6.2f} km')
print(' runs depth>0.05',len(runs),'km',round(sum(r['len'] for r in runs)/1000,2),'not on deck km',round(sum(r['len']*(1-r['ondeck']) for r in runs)/1000,2))
for T in ('T1','T2','T3'):
    R=[r for r in runs if r['tier']==T and r['ondeck']<0.5]
    print(' ',T,'off deck runs',len(R),'km',round(sum(r['len'] for r in R)/1000,2),'over 0.8 m:',round(sum(sum(1 for v in r['dep'] if v>0.8)*STEP for r in R)/1000,2),'km')
for r in sorted([r for r in runs if r['ondeck']<0.5],key=lambda r:-(r['len']*(r['max'])))[:40]:
    print(f"  {r['tier']} ({r['x']:.0f},{r['y']:.0f}) len {r['len']:.0f} m mean {r['mean']:.2f} max {r['max']:.2f} deck {r['ondeck']:.2f} bridge {r['bridge']:.0f} {r['sett']} {r['sin']:.0f}")
Q=((25468,25727),(21750,20217),(22505,24100),(24608,26341))
for q in Q:
    near=[r for r in rows if math.hypot(r[2]-q[0],r[3]-q[1])<60]
    print(q,'samples',len(near),'tier',{r[1] for r in near},'water',round(near[0][4],2) if near else None,'ground min/max',(round(min(r[5] for r in near),2),round(max(r[5] for r in near),2)) if near else None,'max depth',round(max(r[6] for r in near),2) if near else None)
