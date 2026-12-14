"""Blender 5.1 · FourBiomesWorld. Units are metres. X east, Y north, Z up.
Run in a dedicated background Blender process, see README.md.
"""
from math import sin,cos,pi,sqrt
from mathutils.bvhtree import BVHTree
from pathlib import Path
import math, random, os, sys, json, bpy
from mathutils import Vector as V

src=Path(__file__).resolve().parent
repo=src.parents[3]
production=repo/"sanguo/Assets/Game/Content/Shared/Frontier/Resources/FourBiomesFrontier"
target=Path(os.environ.get("FRONTIER_TARGET",production))
target.mkdir(parents=True,exist_ok=True)
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.context.preferences.filepaths.save_version=0
bpy.context.scene.unit_settings.system='METRIC'
rng=random.Random(8403)
U=rng.uniform
X,Y,Z=V((1,0,0)),V((0,1,0)),V((0,0,1))
# UV slots, bottom-left first. Opaque, single shared material.
ASHLAR,WALK,PLASTER,TIMBER,ROOF,CLAY,CREAM,BRASS,GRASS,CLIFF,EARTH,BOULDER,FLAG,DOOR,COURT,STAIR=range(16)
rect=((0,0),(1,0),(1,1),(0,1))
key_light=V((.57,.31,.84)).normalized()
small_tiles=(PLASTER,TIMBER,CREAM,BRASS)
def texcoord(slot,x,y):
    # Four 128 px joinery swatches share a cell, freeing a 512 px area for the yard.
    u,v,w=(slot%4)*256,(slot//4)*256,256
    if slot==COURT:u,v,w=512,0,512
    if slot in small_tiles:
        i=small_tiles.index(slot)
        u,v,w=512+128*(i%2),768+128*(i//2),128
    return ((u+6.5+(w-13)*x)/1024,(v+6.5+(w-13)*y)/1024)
def start():
    global pts,uvs,indices,shades,lookup
    pts,uvs,indices,shades,lookup=[],[],[],[],{}

def face(v,slot,k=1.,uv=None):
    if uv is None:uv=rect[:len(v)]
    if len(uv)!=len(v): raise ValueError(v)
    ids=[]
    for p in v:
        key=tuple(round(f,5) for f in p)
        if key not in lookup:
            lookup[key]=len(pts)
            pts.append(tuple(p))
        ids.append(lookup[key])
    if len(set(ids))!=len(ids):return
    indices.append(ids)
    for n,(x,y) in enumerate(uv):
        # 6-pixel gutters at each slot edge, plus half a texel.
        uvs.append(texcoord(slot,x,y))
        shades.append(k[n] if isinstance(k,(tuple,list)) else k)

def quad(a,b,c,d,tex,k=1.,uv=None): face((a,b,c,d),tex,k,uv)
def radial(a):return X*cos(a)+Y*sin(a)
def rectuv(x0,y0,x1,y1):return [(x0,y0),(x1,y0),(x1,y1),(x0,y1)]
def polygon(vertices,tex,k=1.,uv=None):
    if uv is None:
        p=sum(vertices,V((0,0,0)))/len(vertices)
        r=max((v-p).length for v in vertices)
        uv=[(.5+(v.x-p.x)/2/r,.5+(v.y-p.y)/2/r) for v in vertices]
    face(vertices,tex,k,uv)

def box(p,w,d,h,tex,k=1,axis=X,lid=None,base=False):
    a=axis*w*.5
    b=Z.cross(axis)*d*.5
    lo=[p-a-b,p+a-b,p+a+b,p-a+b]
    hi=[q+Z*h for q in lo]
    for i in range(4):
        j=(i+1)%4
        quad(lo[i],lo[j],hi[j],hi[i],tex,k)
    face(hi,tex if lid is None else lid,k)
    if base:face(lo[::-1],tex,k*.6)

def beam(a,b,w,h,tex,k=1):
    t=b-a
    n=Z.cross(t).normalized()*w*.5
    if n.length<.001:n=X*w*.5
    rise=Z*h
    lo=[a-n,b-n,b+n,a+n]
    hi=[q+rise for q in lo]
    for i in range(4):
        j=(i+1)%4
        quad(lo[i],lo[j],hi[j],hi[i],tex,k)
    face(hi,tex,k)

def frustum(p,w,d,topw,topd,h,tex,k=1,axis=X):
    def ring(a,b):return [axis*(x*a*.5)+Z.cross(axis)*(y*b*.5) for x,y in [(-1,-1),(1,-1),(1,1),(-1,1)]]
    lo=[p+x for x in ring(w,d)]
    hi=[p+x+Z*h for x in ring(topw,topd)]
    for i in range(4):
        j=(i+1)%4
        quad(lo[i],lo[j],hi[j],hi[i],tex,k)
    face(hi,tex,k)

def footprint(bvh,fort,layout=None):
    # Project the actual geometry, including the roofs. Skip hidden interior cells.
    # Keep only triangles in the penumbra or shadow. No extra renderer or shadow map.
    def sample(i,j):
        p=V((i*.46,j*.46,.034))
        if layout:
            if layout.outside(p)<-.64:return p,0.
        elif fort and max(abs(p.y),abs(p.x)*.866+abs(p.y)*.5)<8.45:return p,0.
        if not fort and max(abs(p.x*.866+p.y*.5),abs(p.y*.866-p.x*.5))<3:return p,0.
        alpha=0.
        for dx,dy in [(-.14,0),(.14,0),(0,.14),(0,-.14)]:
            d=bvh.ray_cast(p+V((dx,dy,0)),key_light,12)[3]
            if d is not None and d>.067:alpha+=.078+.053*max(0,1.-d/2.1)
        return p,alpha
    size=math.ceil((layout.extent+8)/.46) if layout else (37 if fort else 28)
    row=None
    for j in range(-size,size+1):
        prev,row=row,[sample(i,j) for i in range(-size,size+1)]
        if prev is None:continue
        for i in range(1,len(row)):
            corners=[prev[i-1],prev[i],row[i],row[i-1]]
            if not any(a for p,a in corners):continue
            face([p for p,a in corners],PLASTER,[-1.-a for p,a in corners],[(.5,.65)]*4)

def finish(name,layout=None):
    global city_rays
    bvh=BVHTree.FromPolygons(pts,indices)
    if name=='Citadel':city_rays=bvh
    if name!='Door':footprint(bvh,name=='Citadel',layout)
    mesh=bpy.data.meshes.new(name)
    mesh.from_pydata(pts,[],indices)
    mesh.update()
    uv=mesh.uv_layers.new(name='Atlas')
    assert len(uv.data)==len(uvs)
    for item,p in zip(uv.data,uvs): item.uv=p
    # Bake a warm key from the same side as the trees. Corner occlusion is static.
    color=mesh.color_attributes.new(name="Light",type='BYTE_COLOR',domain='CORNER')
    sun=key_light
    for poly in mesh.polygons:
        n=poly.normal
        light=.55+.57*max(n.dot(sun),0)+.10*n.z+.07*n.x
        for li in poly.loop_indices:
            if shades[li]<0:
                color.data[li].color=(.037,.042,.065,-1-shades[li])
                continue
            v=mesh.vertices[mesh.loops[li].vertex_index].co
            if name=='Citadel' and abs(v.z-.075)<.0001 and n.z>.99:
                color.data[li].color=(.75,.73,.70,1)
                continue
            q=v.lerp(poly.center,.13)+n*.024
            shade=1.
            if n.dot(sun)>.02 and bvh.ray_cast(q,sun,7)[0] is not None:shade=.74
            if v.z<.19 and n.z<.48:shade*=.73
            a=min(1,shades[li]*light*shade*.76)
            color.data[li].color=(a,a*(.98+(.91-a)*.028),a*(.92+(.95-a)*.16),1)
    obj=bpy.data.objects.new(name,mesh)
    bpy.context.scene.collection.objects.link(obj)
    mesh.calc_loop_triangles()
    print('MODEL',name,len(mesh.vertices),len(mesh.loop_triangles),flush=True)
    return obj

def roof(p,w,d,h,axis=X,tile=ROOF):
    # Swept hipped roofs. The eave corners lift and the tiles follow their fall.
    left=Z.cross(axis)
    W,D=w/2,d/2
    tip=max(.08*W,W-D*.84)
    def edge(u,v):
        return p+axis*(W*u)+left*(D*v)+Z*(h*.30*abs(u*v)**4)
    def row(u,v,t):
        e=edge(u,v)
        ridge=p+axis*(tip*u)+Z*(h*(1+.13*abs(u)**4))
        return e.lerp(ridge,t)-Z*(.14*h*sin(pi*t))
    stops=[-1,-.68,0,.68,1]
    for sign in (-1,1):
        for i,(a,b) in enumerate(zip(stops,stops[1:])):
            if sign>0:a,b=b,a
            l,r=edge(a,sign),edge(b,sign)
            for j,(t,tn) in enumerate(((0,.42),(.42,1))):
                quad(row(a,sign,t),row(b,sign,t),row(b,sign,tn),row(a,sign,tn),tile,
                     1 if j else .93,rectuv(0,t,1,tn))
            quad(l-Z*.095,r-Z*.095,r,l,TIMBER,.84)
            beam(l,r,.068,.065,CREAM,1.03)
        # End gables and upturned diagonal ridge caps.
        mid=edge(sign,0)
        apex=row(sign,0,1)
        for sy in (-1,1):
            a,b=mid,edge(sign,sy)
            if sy*sign<0:a,b=b,a
            face([a,b,apex],tile,.92,[(0,0),(1,0),(0,1)])
            quad(a-Z*.09,b-Z*.09,b,a,TIMBER)
            beam(a,b,.065,.06,CREAM)
            beam(edge(sign,sy),apex,.085,.072,CREAM)
            box(edge(sign,sy)+Z*.045,.075,.075,.105,BRASS,1,axis)
    for sign in (-1,1):
        a=p+Z*h
        b=row(sign,0,1)+axis*(sign*.08)
        beam(a,b,.16,.115,CREAM)
        beam(b,b+axis*(sign*.11)+Z*.10,.14,.1,BRASS)
    # underside visible past the upper room
    box(p-Z*.145,w*.83,d*.82,.12,TIMBER,.68,axis,base=True)

def pavilion(p,w,d,h,axis=X,tile=ROOF,major=False):
    across=Z.cross(axis)
    box(p,w,d,h,PLASTER,1,axis)
    for k in (-1,1):
        s=p+across*(k*(d*.5+.015))
        box(s+Z*(h*.16),w*.98,.055,h*.66,TIMBER,.79,axis)
        for j in (-1,0,1):
            post=s+axis*(j*w*.45)
            box(post,.104,.12,h*.97,CLAY,.94,axis)
            box(post+Z*(h*.81),.195,.23,.115,BRASS,.95,axis)
        if major:
            for j in (-1,1):
                box(s+axis*(j*w*.22)+across*(k*.036)+Z*(h*.28),w*.26,.046,h*.4,DOOR,.9,axis)
    box(p+Z*(h*.82),w+.20,d+.19,h*.12,TIMBER,1,axis)
    box(p+Z*(h*.93),w+.36,d+.33,.072,BRASS,.99,axis)
    roof(p+Z*h,w+.91,d+.88,min(w,d)*.43+.15,axis,tile)

def banner(q,axis=X,sz=1):
    box(q,.056,.056,1.6*sz,TIMBER,1,axis)
    box(q+Z*(1.6*sz),.09,.09,.10,BRASS)
    top=q+Z*(1.47*sz)
    tip=top+axis*(sz*.70)+Y*.045
    mid=top.lerp(tip,.52)+Z*.064-Y*.115
    for a,b,u,v in [(top,mid,0,.52),(mid,tip,.52,1)]:
        quad(a-Z*(.47*sz),b-Z*(.47*sz),b,a,FLAG,1.35,rectuv(u,0,v,1))

def steps(a,b,w,count,dirt=False):
    # Treads fit inside the original strip, with a continuous shallow ramp on the ridge.
    n=Z.cross(b-a).normalized()
    l=n*w*.5
    v=(b-a)/count
    for i in range(count):
        p=a+v*i
        q=p+v
        if dirt:
            quad(p-l,p+l,q+l,q-l,EARTH,U(.93,1.03),rectuv(0,0,1,.65))
        else:
            lift=Z*v.z
            quad(p-l,p-l+lift,p+l+lift,p+l,STAIR,.65)
            quad(p-l+lift,q-l,q+l,p+l+lift,STAIR,U(.94,1.07))
    for side in (-1,1):
        k=l*side
        quad(a+k-Z*.24,b+k-Z*(b.z+.23),b+k,a+k,CLIFF if dirt else ASHLAR,.9)
        beam(a+k,b+k,.15,.085,CREAM,.96)
        if not dirt:
            for i in (0,.5,1):
                p=a.lerp(b,i)+k
                box(p,.15,.15,.31,CREAM)
                box(p+Z*.30,.19,.19,.065,BRASS)
    return n
def make_fort(region=None):
    start()
    plan=json.loads((repo/'sanguo/Assets/Game/Content/Definitions/SystemCity/Frontier.json').read_text('utf8'))
    ri=(plan['innerRadius']+.5)*sqrt(.75)
    ro=ri+plan['wallRings']*sqrt(.75)
    aperture=plan['gateWidth']*.5
    pier=aperture+.55
    layout=region.layout if region else None
    if layout:ri,ro=layout.edges[0][2:4]
    gate_radii=ri,ro
    # Courtyard: connected earth and paving, laid on a grid so it can follow the heightfield.
    def paving(q):
        if layout:return (.5+.5*q.x/layout.width,.5+.5*q.y/layout.depth)
        return ((q.x/ro*.5+.5),(q.y/ro*.5+.5))
    for i in range(len(layout.edges) if layout else 6):
        if layout:
            t,n,ri,ro,al,a,bl,b=layout.edges[i]
        else:
            t=radial(i*pi/3)
            n=t.cross(Z)
            a,b=ri/sqrt(3),ro/sqrt(3)
            al,bl=-a,-b
        def point(v,r,h=0):return t*v+n*r+Z*h
        # flagstone promenade, packed earth core, shaded skirting
        divisions=math.ceil(a-al) if layout else 8
        for k in range(divisions):
            u=al+(a-al)*k/divisions
            v=al+(a-al)*(k+1)/divisions
            for r,s in [(0,.32),(.32,.65),(.65,.92),(.92,1.018)]:
                p=point(u*r,ri*r,.075)
                q=point(v*r,ri*r,.075)
                x=point(v*s,ri*s,.075)
                y=point(u*s,ri*s,.075)
                verts=[p,y,x] if r==0 else [p,y,x,q]
                polygon(verts,COURT,1,[paving(m) for m in verts])
        # Outer faces, batter, capstones and split parapets.
        bands=[(al,-pier,bl,-pier),(pier,a,pier,b)] if i==0 else [(al,a,bl,b)]
        for il,ir,ol,orr in bands:
            def strip(u,r,h):
                return point(((il+(ir-il)*u)*(1-r)+(ol+(orr-ol)*u)*r),ri+(ro-ri)*r,h)
            segments=math.ceil((orr-ol)/2.3)
            for k in range(segments):
                u=k/segments
                v=(k+1)/segments
                for r,reverse in [(1,False),(0,True)]:
                    l,h=(v,u) if reverse else (u,v)
                    for j,(low,hi) in enumerate([(-.32,.40),(.40,3.40),(3.40,3.77),(3.77,4)]):
                        ext=(1 if r else -1)
                        # Panels stop at the structural plane. Caps overhang via separate bands.
                        quad(strip(l,r,low),strip(h,r,low),strip(h,r,hi),strip(l,r,hi),
                             (BOULDER,ASHLAR,STAIR,CREAM)[j],(.82,1,.94,1.04)[j])
                    for elev,height,off,mat in ((.27,.18,.06,BOULDER),(3.74,.22,.055,CREAM)):
                        beam(strip(u,r,elev)+n*ext*off,strip(v,r,elev)+n*ext*off,.15,height,mat)
                quad(strip(u,1,4),strip(v,1,4),strip(v,0,4),strip(u,0,4),WALK)
            for r in (0,1):
                l,r2=strip(r,0,0),strip(r,1,0)
                quad(l,r2,r2+4*Z,l+4*Z,ASHLAR)
            count=round((orr-ol)/.97)
            box(point((ol+orr)*.5,ro-.095,3.99),orr-ol,.22,.19,CREAM,1,t)
            for j in range(count):
                x=ol+(orr-ol)*(j+.5)/count
                p=point(x,ro-.117,4.16)
                box(p,.56,.25,.31,STAIR,.93,t)
                box(p+Z*.3,.62,.32,.085,CREAM,1.08,t)
            # Pilaster breaks at the seam of long wall runs.
            for j in range(1,segments):
                q=strip(j/segments,1,.02)
                box(q,.21,.20,3.7,STAIR,.84,t)
        # Stone corner buttress and small roofed watch loft outside the playable walk.
        axis=t if layout else radial(i*pi/3-pi/3)
        q=point(b,ro)
        if region:
            region.corner(q,axis,i)
        else:
            frustum(q,1.33,1.40,1.10,1.14,4.18,ASHLAR,.92,axis)
            box(q+Z*4.14,1.32,1.38,.20,CREAM,1.09,axis)
            pavilion(q+Z*4.34,1.0,1.01,.86,axis)
            if i in (1,3,5):banner(q+Z*5.84,axis,.71)
        if i in (layout.stairs if layout else (1,5)):
            shift=layout.stairs[i] if layout else plan['stairShift']*(1 if i==1 else -1)
            steps(point(shift,ri-plan['stairLength'],.065),point(shift,ri,4.002),plan['stairWidth'],18)
    # Open central span, two red timber-framed gate piers and separate leaves.
    ri,ro=gate_radii
    y=-(ri+ro)/2
    for s in (-1,1):
        p=X*(s*(pier+aperture)/2)+Y*y
        box(p-Z*.25,.55,ro-ri+.18,4.27,ASHLAR)
        for front in (-1,1):
            q=p+Y*front*((ro-ri)*.5+.14)
            box(q,.25,.22,3.5,CLAY,1.04)
            box(q,.42,.36,.49,BOULDER)
            for j in (.53,2.97,3.32):box(q+Z*j,.34,.30,.10,BRASS)
            box(q+Z*3.34,.52,.45,.16,TIMBER)
    base=Y*y
    box(base+3.50*Z,pier*2+.28,ro-ri+.43,.54,TIMBER,.97,base=True)
    box(base+3.95*Z,4.07,2.35,.19,CREAM,1.05)
    box(base+Y*(-1.109)+Z*3.58,1.18,.065,.35,BRASS)
    box(base+Y*(-1.153)+Z*3.62,1.06,.05,.27,ROOF,.57)
    if region:
        region.gate(base+Z*4.12)
    else:
        pavilion(base+Z*4.12,3.45,1.98,1.19,X,CLAY,True)
        for side in (-1,1):banner(base+X*side*2.28+Z*4.03,X*side,1.02)
    # A compact two-storey hall above the three-cell foundation.
    hall=V((.5,4.33,.07))
    frustum(hall,2.28,2.10,2.05,1.92,.44,BOULDER)
    box(hall+.42*Z,2.25,2.04,.16,CREAM)
    if region:
        region.hall(hall+Z*.58)
    else:
        pavilion(hall+Z*.58,1.97,1.66,1.15,X,CLAY,True)
        pavilion(hall+Z*2.27,1.57,1.33,.81,X,CLAY)
    for j in range(3):box(hall+Y*(-1.29+j*.115)+Z*j*.16,1.07,.23,.19,STAIR)
    fort=finish("Citadel",layout)
    start()
    for side in (-1,1):
        p=base-Y*.65+X*side*.60
        box(p-Z*.12,1.2,.24,3.65,DOOR)
        for f in (-1,1):
            for h in (.2,1.49,3.17):
                box(p+Y*f*.133+Z*h,1.19,.068,.104,TIMBER,.8)
                for xx in (-.41,.41):
                    box(p+X*xx+Y*f*.171+Z*(h+.01),.083,.065,.083,BRASS)
            box(p+X*(-side*.35)+Y*(f*.15)+Z*1.67,.17,.08,.22,BRASS)
    return fort,finish('Door')

def rock(p,w,d,h,top=BOULDER,count=6):
    rings=[]
    turn=U(0,1)
    for r,z in [(1,-.18),(.8,.61),(.56,.94)]:
        ring=[]
        for i in range(count):
            a=turn+i*2*pi/count
            ring.append(p+V((cos(a)*w*r*U(.81,1.11),sin(a)*d*r*U(.8,1.08),h*(z+U(-.06,.06)))))
        rings.append(ring)
    for j in range(2):
        for i in range(count):
            a,b=rings[j],rings[j+1]
            tex=BOULDER if h<1.5 else CLIFF
            quad(a[i-1],a[i],b[i],b[i-1],tex,U(.85,1.18))
    polygon(rings[-1],top,1.02)

def tuft(q,scale):
    # A few broad ochre blades at the rock seams. Pebbles stay in the painted turf.
    for j in range(7):
        axis=radial(j*2.4)
        side=axis.cross(Z)*.088*scale
        root=q+scale*(axis*.065-Z*.055)
        tip=root+scale*(axis*U(.13,.42)+Z*U(.22,.58))
        middle=root.lerp(tip,.42)+Z*.072*scale
        a,b=middle+side,middle-side
        uv=[(.18,.65),(.23,.68),(.17,.76)]
        face([root,a,b],GRASS,[.35,.85,.70],uv)
        face([b,a,tip],GRASS,[.70,.93,1.46],uv)

def make_ridge():
    start()
    t=radial(pi/6)
    n=Z.cross(t)
    def at(x,y,z):return x*t+y*n+Z*z
    # Cut off only the two paths. The playing surface remains an exact octagon.
    ring=[(-3,-4),(-2,-4),(1,-4),(3,-4),(4,-3),(4,3),(3,4),(2,4),(-1,4),(-3,4),(-4,3),(-4,-3)]
    upper=[]
    for i,(x,y) in enumerate(ring):
        a=at(x,y,3)
        b=at(*ring[(i+1)%len(ring)],3)
        edge=b-a
        axis=edge.normalized()
        out=axis.cross(Z)
        if i in (1,7):
            upper.append(a)
            continue
        count=max(1,round(edge.length/.99))
        # Vertical broken strata, deliberately tapered feet, narrow warm rim.
        cols=[]
        for j in range(count+1):
            end=j==0 or j==count
            pos=a+edge*(j/count)
            lip=pos if end else pos+out*U(.025,.30)
            shoulder=lip-Z*(.23 if end else U(.18,.39))
            mid=pos-Z*(1.40 if end else U(.91,2.13))
            foot=pos-Z*3.41
            if not end:
                mid+=out*U(.05,.47)+axis*U(-.22,.22)
                foot+=out*U(.33,.86)+axis*U(-.32,.32)
            cols.append([foot,mid,shoulder,lip])
            if j<count:upper.append(lip)
        for j in range(count):
            l,r=cols[j:j+2]
            k=U(.70,1.23)
            for h in range(3):
                tex=EARTH if h==2 else CLIFF
                shade=k*(.82 if h==0 else 1.04)
                if h==2:
                    quad(l[h],r[h],r[h+1],l[h+1],tex,shade)
                else:
                    face([l[h],r[h],r[h+1]],tex,shade,[(0,0),(1,0),(1,1)])
                    face([l[h],r[h+1],l[h+1]],tex,shade*U(.93,1.05),[(0,0),(1,1),(0,1)])
            if rng.random()<.59:
                q=(l[0]+r[0])*.5+Z*.38
                rock(q,U(.34,.78),U(.37,.72),U(.49,1.56),EARTH)
    def topuv(q):return (.5+q.dot(t)/8.8,.5+q.dot(n)/8.8)
    def cap(q):
        return V((q.x,q.y,3))
    for i,b in enumerate(upper):
        a=upper[i-1]
        for j in range(4):
            p,q=cap(a*(j/4)),cap(a*((j+1)/4))
            s,r=cap(b*(j/4)),cap(b*((j+1)/4))
            v=[p,q,r,s] if j else [p,q,r]
            polygon(v,GRASS,1,[topuv(e) for e in v])
    for sign in (-1,1):
        a,b=at(sign*.5,10*sign,.047),at(sign*.5,4*sign,3)
        # Long earthen ramps with worn flags set into the ground, no stair risers.
        outer=Z.cross(b-a).normalized()
        for j in range(9):
            lo,hi=j/9,(j+1)/9
            c=a.lerp(b,lo)
            d=a.lerp(b,hi)
            for k in range(3):
                x=outer*(k-1.5)
                u=c+x
                quad(u,d+x,d+x+outer,u+outer,EARTH,U(.95,1.05),rectuv(lo,k/3,hi,(k+1)/3))
            for side in (-1,1):
                e=outer*1.5*side
                c0,d0=c+e,d+e
                quad(cap(c0)-Z*3.27,cap(d0)-Z*3.27,d0,c0,CLIFF,U(.84,1.11))
                if j>0:
                    beam(c0,d0,.14,U(.036,.12),BOULDER,.99)
                    if j in (1,5,7):rock(c0+outer*(.15*side),.24,.28,U(.23,.52))
        for j in (1,3,4,7):
            c=a.lerp(b,j/9)+outer*U(-.85,.85)-Z*.047
            beam(c-.41*outer,c+.45*outer,.15,.088,STAIR,.90)
    rock(at(7.42,0,-.04),1.77,2.16,4.15,GRASS,7)
    rock(at(6.59,-.9,-.08),.96,1.22,2.2,EARTH)
    rock(at(8.46,.76,-.06),.77,1.17,1.51)
    for x,y in [(7,-1.8),(6.1,-.5),(7.9,1.73),(8.54,-.7)]:
        rock(at(x,y,-.06),.56,.5,U(.55,.96))
    for x,y in [(-3.48,-1.9),(-3.25,-2.16),(2.44,-3.76),(3.51,-2.45),
                (3.62,1.13),(-2.75,3.61),(-2.38,3.66),(3.17,3.09)]:
        tuft(at(x,y,3),U(.69,1.14))
    for x,y in [(-4.5,-2.7),(-4.94,-2.46),(2.84,-4.89),(3.22,-4.48),
                (4.62,-1.84),(6.53,-2.04),(7.92,-1.58),(5.93,-1.32),(-3.9,3.8)]:
        tuft(at(x,y,0),U(1.,1.77))
    return finish('Terrace')

def export(name,objects,region=None):
    folder=src/'Regions' if region else src
    # Stage one ends here. Rebuild the UV atlas only after all meshes exist.
    if "--geometry-only" not in sys.argv:
        import runpy
        atlas=runpy.run_path(str(src/'paint_atlas.py'))["paint"](target/(name+"Paint.png"),city_rays,key_light,region)
        mat=bpy.data.materials.new(name+" · baked")
        mat.use_nodes=True
        graph=mat.node_tree
        graph.nodes.clear()
        out=graph.nodes.new("ShaderNodeOutputMaterial")
        out.location=(680,0)
        lit=graph.nodes.new("ShaderNodeEmission")
        lit.location=(480,0)
        tint=graph.nodes.new("ShaderNodeVertexColor")
        tint.layer_name="Light"
        tint.location=(-160,-220)
        diffuse=graph.nodes.new("ShaderNodeTexImage")
        diffuse.image=atlas
        diffuse.location=(-290,180)
        mix=graph.nodes.new("ShaderNodeMixRGB")
        mix.blend_type='MULTIPLY'
        mix.inputs[0].default_value=1.
        mix.location=(180,0)
        graph.links.new(diffuse.outputs[0],mix.inputs[1])
        graph.links.new(tint.outputs[0],mix.inputs[2])
        graph.links.new(mix.outputs[0],lit.inputs[0])
        lit.inputs[1].default_value=1.32
        alpha_mix=graph.nodes.new("ShaderNodeMixShader")
        alpha_mix.location=(740,0)
        transparent=graph.nodes.new("ShaderNodeBsdfTransparent")
        transparent.location=(480,160)
        out.location=(940,0)
        graph.links.new(tint.outputs['Alpha'],alpha_mix.inputs[0])
        graph.links.new(transparent.outputs[0],alpha_mix.inputs[1])
        graph.links.new(lit.outputs[0],alpha_mix.inputs[2])
        graph.links.new(alpha_mix.outputs[0],out.inputs[0])
        atlas.pack()
        atlas.filepath=bpy.path.relpath(str(production/(name+"Paint.png")),start=str(folder))
        for obj in objects:obj.data.materials.append(mat)
        bpy.context.scene.view_settings.view_transform='Standard'
        bpy.context.scene.view_settings.look='None'
        # Separate the two landmarks in the working scene. Export objects at local origins.
        if not region: objects[2].location.x=-23
        for screen in bpy.data.screens:
            for area in screen.areas:
                if area.type=='VIEW_3D':
                    area.spaces.active.region_3d.view_distance=29 if region else 39
                    area.spaces.active.region_3d.view_location=(0,0,2) if region else (-10,0,1)
                    area.spaces.active.shading.type='MATERIAL'
        bpy.ops.wm.save_as_mainfile(filepath=str(folder/(name+'.blend')),compress=True,relative_remap=False)
        if not region: objects[2].location.x=0
        for obj in objects:obj.data.materials.clear()
    bpy.ops.export_scene.fbx(filepath=str(target/(name+'.fbx')),object_types={'MESH'},
        use_mesh_modifiers=False,bake_anim=False,use_triangles=True,add_leaf_bones=False,
        apply_unit_scale=True,apply_scale_options='FBX_SCALE_UNITS',use_space_transform=True,
        bake_space_transform=True,axis_forward='-Z',axis_up='Y',colors_type='LINEAR',
        use_custom_props=False,path_mode='STRIP')

if __name__=="__main__":
    export("Frontier",[*make_fort(),make_ridge()])
