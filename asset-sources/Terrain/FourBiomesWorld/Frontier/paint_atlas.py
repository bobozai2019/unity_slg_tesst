"""Bake 16 hand-directed material swatches after the Blender meshes & UVs exist.
Values below are the sRGB palette. No external textures, fonts or plug-ins.
"""
import bpy
import numpy as np

def paint(output_file,city_rays,key_light,region=None):
    rng=np.random.default_rng(8306)
    size=244
    y,x=np.mgrid[0:size,0:size].astype('f')/(size-1)
    def clamp(a):return np.clip(a,0,1)
    def color(hexcode):return np.array(list(bytes.fromhex(hexcode)),dtype='f')
    def gain(c,a):return c*np.asarray(a)[...,None]
    def mix(c,d,t):return c+gain(d-c,clamp(t))
    def smooth(a,b,x):
        v=clamp((x-a)/(b-a))
        return v*v*(3.-2.*v)
    def noise(nx,ny):
        raw=rng.uniform(-1,1,(ny+1,nx+1))
        u,v=x*nx,y*ny
        i=np.minimum(u.astype(int),nx-1)
        j=np.minimum(v.astype(int),ny-1)
        fx=smooth(0,1,u-i)
        fy=smooth(0,1,v-j)
        return ((1-fx)*raw[j,i]+fx*raw[j,i+1])*(1-fy)+((1-fx)*raw[j+1,i]+fx*raw[j+1,i+1])*fy
    brush=noise(14,30)*.38+noise(42,54)*.33+noise(85,115)*.19+noise(4,7)*.35
    grain=noise(200,210)*.025
    def fleck(u,v):return np.mod(np.sin(u*52.982+v*23.79)*4132.731,1)
    def stone(light,shadow,cols,rows,strength=1):
        u,v=x*cols+.022*brush,y*rows+.021*brush
        j=np.floor(v)
        u+=.48*(j%2)+.37*fleck(2,j)
        i=np.floor(u)
        s,t=u%1,v%1
        r=fleck(i,j)
        edge=np.minimum(np.minimum(s,1-s)*1.5,np.minimum(t,1-t))
        edge=np.minimum(edge,(np.minimum(s,1-s)+np.minimum(t,1-t))-.05*fleck(j,i))
        tile=mix(color(shadow),color(light),.23+r*.67+.34*brush)
        top=smooth(.86,.99,t)-smooth(0,.13,.13-t)
        bevel=.21*top+.08*smooth(.90,1,s)-.13*(1-smooth(0,.12,t))
        return gain(tile,1+strength*(bevel-.36*(1-smooth(.004,.042,edge)))+grain)
    def tiles(c,d):
        a=x*6+.008*brush
        b=y*4+.08*abs((a%1)-.5)
        rib=a%1
        t=b%1
        base=mix(color(c),color(d),.5+.34*brush+.37*fleck(np.floor(a),np.floor(b)))
        base=gain(base,.89+.13*t+.11*(1-y)+.09*smooth(.70,.96,t)-.15*(t<.061))
        base=gain(base,1-.24*(rib<.16)+.25*smooth(.19,.25,rib)*(1-smooth(.36,.44,rib))+.065*brush)
        return gain(base,1-.21*smooth(.75,1,y))
    def wood(base,shadow,stripes=7):
        u=x*stripes+.04*noise(5,4)
        tone=noise(70,3)*.10+noise(18,2)*.16+brush*.12
        col=mix(color(base),color(shadow),.58*fleck(np.floor(u),3)-tone)
        return gain(col,1-.28*(u%1<.044)+.11*(u%1>.90)+grain)
    def rock(light,mid,dark):
        p=noise(6,6)+.44*noise(18,11)+.08*brush
        bed=noise(8,3)+.37*noise(20,6)+.08*brush
        f=np.floor((.40*p+bed*.48)*4)/4
        tint=mix(color(mid),color(light),f*.68+y*.28+.16*brush)
        blot=mix(tint,color(dark),clamp(-f)*.57+.25*(1-y))
        return gain(blot,1+grain+.035*brush+.045*(p>.62))
    def ground(a,b,c):
        v=noise(7,5)*.22+noise(16,21)*.12+brush*.18
        return mix(mix(color(a),color(b),.46+v),color(c),.3+v*.44)
    def chips(base,colors,num,region,scale):
        for j in range(num):
            u,v=rng.random(2)
            if not region(u,v):continue
            angle=rng.uniform(-1.1,1.1)
            r=rng.uniform(.003,.017)*scale
            t=rng.uniform(.36,.82)
            m=(x-u)*np.cos(angle)+(y-v)*np.sin(angle)
            n=(y-v)*np.cos(angle)-(x-u)*np.sin(angle)
            edge=np.maximum(abs(m)*.67+abs(n/t)*.75,np.maximum(abs(m),abs(n/t)))
            mask=clamp((r-edge)*360)
            tone=color(rng.choice(colors))
            base=mix(base,gain(tone,np.where(n<0,.83,1.07)),mask*.82)
        return base
    # Mixed natural turf with dirt pushed through the centre between the two ramps.
    lane=abs((x-.50)-.112*(y-.5)+brush*.043)
    edge=np.maximum(abs(x-.5),abs(y-.5))
    top=ground('919049','b4ae58','b2a15c')
    top=mix(top,ground('d1ae72','bf9e5d','ddc081'),
            (1-smooth(.085,.31,lane+noise(5,5)*.092))*.88)
    top=gain(top,1+.07*brush+.10*smooth(.39,.48,edge)+grain)
    top=chips(top,['89774e','d3b878','848446','ddd18e','96984a'],280,lambda a,b:abs(a-.5)>.16,.91)
    path=ground('d9b577','c6a069','edd197')
    path=mix(path,ground('ae8c56','c89161','bba766'),smooth(.28,.50,abs(y-.5)+brush*.06))
    path=chips(path,['b8965b','e5c48a','bc8c54','a37d48'],185,lambda a,b:True,.93)
    cliff=rock('e2b986','b58b65','83614c')
    flag=gain(color('ad3b27'),.88+.14*noise(6,2)+.10*x+.05*brush)
    diamond=abs(x-.51)+abs(y-.5)*.76
    flag=mix(flag,color('f2c578'),((abs(diamond-.21)<.023)|(diamond<.087)|(y<.065)|(y>.935)|(x>.94)).astype(float))
    gold=gain(color('daa34e'),1+.11*brush+.15*y-.18*(y<.13)+.10*(y>.87))
    timber=wood('85472c','512e24',6)
    gate=wood('b4492e','74231e',6)
    gate=mix(gate,color('dab064'),(np.hypot((x*4)%1-.5,((y*9)%1-.5)*1.25)<.106).astype(float))
    plaster=gain(color('ebcd9e'),.96+.06*brush+grain-.11*(1-y))
    cream=gain(color('e7cca2'),1+.055*brush+grain-.1*(y<.11)+.05*y)
    swatches=[
        stone('c8af8c','918071',3,6),stone('e0bf90','b99a79',3,3,.76),plaster,timber,
        tiles('35484a','67746c'),tiles('80372a','ba583c'),cream,gold,
        top,cliff,path,rock('c4aea0','998873','745f50'),
        flag,gate,None,stone('d8be95','ac9275',4,1,.72)]
    if region:
        region.swatches(swatches,stone,tiles,wood,ground,brush,x,y)
    atlas=np.ones((1024,1024,4),dtype='f')
    def put(c,u,v):
        width=len(c)+12
        atlas[v:v+width,u:u+width,:3]=np.pad(np.clip(c/255,0,1),((6,6),(6,6),(0,0)),mode='edge')
    small=(2,3,6,7)
    for i,c in enumerate(swatches):
        if c is None:continue
        if i in small:
            j=small.index(i)
            put(c[6:-6:2,6:-6:2],512+128*(j%2),768+128*(j//2))
        else:put(c,256*(i%4),256*(i//4))
    # Bake the yard in model space, including the actual shadow of the hall and stairs.
    size=500
    y,x=np.mgrid[0:size,0:size].astype('f')/(size-1)
    brush=noise(48,57)*.44+noise(15,15)*.3+noise(104,85)*.24
    grain=noise(350,380)*.047
    court=gain(ground('dbbe8c','bf995d','d8ba86'),1.+.15*brush+grain)
    if region:
        shape=region.layout
        dx,dy=(x-.5)*2*shape.width,(y-.5)*2*shape.depth
        # Signed distance to the actual courtyard. No hex mask on a rectangular court.
        wall=shape.inner_distance(dx,dy)
        edge=smooth(-1.7,0,wall+.4*brush)
        cutoff=.34
    else:
        dx,dy=(x-.5)*21*np.sqrt(.75),(y-.5)*21*np.sqrt(.75)
        wall=np.maximum(abs(dy),abs(dx)*.866+abs(dy)*.5)
        edge=smooth(5.7,7.4,wall+.4*brush)
        cutoff=7.7
    court=mix(court,ground('a69959','c4a06d','937d51'),edge*.84)
    lane=np.minimum(abs(dx),abs(dy-3.6)+np.maximum(0,abs(dx)-3.2))
    pavement=stone('e5d1ac','ad9171',18,24,1.15)
    court=mix(court,pavement,1-smooth(1.01,1.36,lane+.09*brush))
    court=chips(court,['a18261','c59760','f2d393','d4b676'],610,lambda a,b:abs(a-.5)>.07,.44)
    if region:
        court=region.yard(ground,stone,brush,grain,dx,dy,lane,edge)
    mask=np.zeros_like(x)
    for j in range(size):
        for i in range(size):
            if wall[j,i]>cutoff:continue
            d=city_rays.ray_cast((dx[j,i],dy[j,i],.103),key_light,12)[3]
            if d is not None:mask[j,i]=.225+.175*max(0,1-d*.45)
    for _ in range(3):
        mask=(mask*2+sum(np.roll(mask,t,a) for t in (-1,1) for a in (0,1)))/6
    put(gain(court,1-mask-.12*edge),512,0)
    image=bpy.data.images.new(output_file.stem,width=1024,height=1024,alpha=False,float_buffer=False)
    image.colorspace_settings.name='sRGB'
    image.pixels.foreach_set(atlas.ravel())
    image.filepath_raw=str(output_file)
    image.file_format='PNG'
    image.save()
    print('ATLAS',output_file,flush=True)
    return image
