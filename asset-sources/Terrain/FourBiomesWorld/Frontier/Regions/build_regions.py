"""Blender 5.1. Rebuild one regional city from the shared Frontier foundation."""
from math import pi, sin, cos, sqrt
import json
from pathlib import Path
import sys
import numpy as np

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import build_frontier as kit
from build_frontier import (X, Y, Z, ASHLAR, WALK, PLASTER, TIMBER, ROOF, CLAY, CREAM, BRASS,
                            GRASS, CLIFF, EARTH, BOULDER, FLAG, DOOR, STAIR, beam, box, face,
                            quad, banner, polygon, frustum, radial, rectuv)


class Layout:
    """Project corresponding inner and outer corner pairs onto each wall's local axes."""
    @classmethod
    def from_city(cls, city):
        outer = [X*point["x"]+Y*point["y"] for point in city["outer"]]
        count = len(outer)
        normals = [(outer[(i+1)%count]-v).normalized().cross(Z) for i,v in enumerate(outer)]
        # Intersect two adjacent lines, each offset by sqrt(3) along its own inward normal.
        inner = []
        for i, corner in enumerate(outer):
            n,m = normals[i-1], normals[i]
            inner.append(corner-(n+m)*(sqrt(3)/(1+n.dot(m))))
        stairs = {}
        for side in (-1,1):
            i = (side*city["stairSide"])%count
            a,b = inner[i],inner[(i+1)%count]
            stairs[i] = ((a+b)*.5).dot((b-a).normalized())+side*city["stairShift"]
        return cls(inner,outer,stairs)

    def __init__(self, inner, outer, stairs):
        self.edges = []
        self.stairs = stairs
        self.width = 1.045*max(abs(v.x) for v in inner)
        self.depth = 1.045*max(abs(v.y) for v in inner)
        self.extent = max(max(abs(v.x),abs(v.y)) for v in outer)
        if len(inner)!=len(outer) or len(stairs)!=2:
            raise ValueError("Each inner corner needs a matching outer corner and each city needs two stairs")
        for i, a in enumerate(inner):
            j = (i+1)%len(inner)
            b, c, d = inner[j], outer[i], outer[j]
            t = (b-a).normalized()
            n = t.cross(Z)
            ri, ro = n.dot(a), n.dot(c)
            if not 0<ri<ro or abs(n.dot(d)-ro)>1e-4 or t.dot(d-c)<=0:
                raise ValueError("Wall contours must run CCW and parallel at edge "+str(i))
            self.edges.append((t,n,ri,ro,t.dot(a),t.dot(b),t.dot(c),t.dot(d)))
        if (self.edges[0][0]-X).length>1e-5:
            raise ValueError("First edge must be the south wall")

    def inner_distance(self,x,y):
        return np.maximum.reduce([n.x*x+n.y*y-ri for _,n,ri,*_ in self.edges])

    def outside(self,p):
        return max(n.dot(p)-ro for _,n,_,ro,*_ in self.edges)

    def check_meshes(self, city, door, plan):
        """Catch a misplaced wall, stair landing or door before writing any production files."""
        verts = [v.co for v in city.data.vertices]
        def need(p):
            if not any((v-p).length<.00005 for v in verts):
                raise ValueError("Missing wall or stair vertex at "+str(p))
        for i,(t,n,ri,ro,al,ar,bl,br) in enumerate(self.edges):
            for v,r in ((al,ri),(ar,ri),(bl,ro),(br,ro)):
                need(t*v+n*r+Z*4)
            if i in self.stairs:
                for sign in (-1,1):
                    p = t*(self.stairs[i]+sign*plan["stairWidth"]*.5)+n*ri
                    need(p+Z*4.002)
                    need(p-n*plan["stairLength"]+Z*.065)
        _,_,ri,ro,*_ = self.edges[0]
        for sign in (-1,1):
            for r in (ri,ro):
                need(X*(sign*(plan["gateWidth"]*.5+.55))-Y*r+Z*4)
        y = [v.co.y for v in door.data.vertices]
        if abs((min(y)+max(y)+ri+ro)*.5+.65)>.00005:
            raise ValueError("Door does not match south gate")


def band(p, low, high, z, h, tex, sides=12, turn=0, shade=1, cap=True):
    """Tapered drum. Each face is a full-width swatch, top shares one projection."""
    a = [radial(turn+i*2*pi/sides) for i in range(sides)]
    bot = [p+t*low+Z*z for t in a]
    top = [p+t*high+Z*(z+h) for t in a]
    for j in range(sides):
        quad(bot[j-1], bot[j], top[j], top[j-1], tex, shade)
    if cap:
        polygon(top, tex, shade)


def joinery(p, w, d, h, axis=X, panes=3):
    # Wide, high contrast panels survive reduction to the portrait map.
    lateral = Z.cross(axis)
    box(p, w, d, h, TIMBER, .85, axis)
    for t, length, across, count in ((axis, w, d, panes), (lateral, d, w, 2)):
        for side in (-1, 1):
            center = p+Z.cross(t)*(side*(across*.5+.013))
            lit = center+Z*h*.19
            for i in range(count):
                v = t*((i+.5)/count-.5)*length
                box(lit+v, .74*length/count, .036, h*.57, EARTH, 1.34, t)
            box(center+Z*h*.11, length+.04, .078, h*.074, CLAY, 1, t)
    box(p+Z*(h-.09), w+.16, d+.16, .13, TIMBER, .88, axis)


def tint(rgb, value):
    return np.frombuffer(bytes.fromhex(rgb), dtype='uint8').astype('f') * np.asarray(value)[..., None]


def mix(a, b, t):
    return a+(b-a)*np.clip(t, 0, 1)[..., None]


class Snow:
    def roof(self, p, w, d, h, axis=X, peak=.12):
        # Steep four-way fall, navy fascia, thick snow drifts and copper ridge.
        side = Z.cross(axis)
        def slope(x, y, t):
            return (p+axis*x*(w*(1-t)+peak*t)*.5+side*y*(d*(1-t)+.09*t)*.5
                    + Z*(t*h+.09*abs(x*y)*(1-t)))
        corners = [(-1,-1),(1,-1),(1,1),(-1,1)]
        for i, (x,y) in enumerate(corners):
            x2,y2 = corners[i-1]
            a,b = slope(x2,y2,0),slope(x,y,0)
            beam(a-Z*.13,b-Z*.13,.075,.14,TIMBER,.83)
            for low,high,tex in ((0,.19,ROOF),(.19,.24,CLAY),(.24,.33,ROOF),(.33,1,GRASS)):
                quad(slope(x2,y2,low),slope(x,y,low),slope(x,y,high),slope(x2,y2,high),
                     tex,1.05,rectuv(0,low,1,high))
            for j in range(3):
                u,v = .07+.31*j,.21+.31*j
                drift = a.lerp(b,(u+v)/2)+Z*(.14*h)
                face([drift+Z*.025, slope(x2,y2,.36).lerp(slope(x,y,.36),v),
                      slope(x2,y2,.36).lerp(slope(x,y,.36),u)], GRASS, 1.13)
            beam(b,slope(x,y,1),.039,.052,CREAM,1.05)
        box(p+Z*h, peak+.15,.16,.10,BRASS,1.12,axis)
        if peak<.2:
            band(p,.094,.015,h+.08,.39,BRASS,6)

    def corner(self,p,axis,i):
        frustum(p,1.37,1.36,1.08,1.09,4.22,ASHLAR,.99,axis)
        box(p+Z*4.18,1.32,1.31,.15,CREAM,1.07,axis)
        joinery(p+Z*4.31,1.01,1.0,1.23,axis,2)
        self.roof(p+Z*5.53,1.79,1.78,2.16,axis)

    def gate(self,p):
        joinery(p,3.39,1.83,1.16,panes=7)
        self.roof(p+Z*1.13,4.40,2.49,1.13,peak=2.54)
        joinery(p+Z*1.80,2.41,1.25,1.16,panes=5)
        self.roof(p+Z*2.94,3.16,2.18,2.03,peak=1.36)
        for s in (-1,1):
            banner(p+X*(2.31*s)+Y*.3,s*X,1.4)
            box(p+X*(.72*s)+Z*4.99,.095,.125,.33,BRASS)

    def hall(self,p):
        for i in range(3):
            w = 2.10-.34*i
            floor = p+Z*(i*1.91)
            joinery(floor,w,w*.94,1.39,panes=4-i)
            self.roof(floor+Z*1.37,w+.90,w+.76,2.48 if i==2 else 1.24)

    def swatches(self,s,stone,tiles,wood,ground,b,x,y):
        s[ASHLAR] = stone('7792ad','455872',3,6)
        s[WALK] = stone('b2c4d4','8497ae',3,3,.82)
        s[STAIR] = stone('dce0ec','879bb5',4,1,.91)
        s[BOULDER] = stone('6a7788','394562',4,3)
        s[CREAM] = tint('dceeff',1+.04*b)
        s[TIMBER] = wood('593635','322e40')
        s[ROOF] = tiles('162342','244e75')
        s[GRASS] = ground('f2faff','e8f4ff','c7dff1')
        s[EARTH] = tint('ffba50',.96+.12*y+.06*b-.24*(abs(x-.5)<.065))
        s[CLAY] = wood('e47232','a7391f',2)

    def yard(self,ground,stone,brush,grain,x,y,lane,edge):
        frost = ground('dce9f5','c3d4df','e1e8f0')
        flag = stone('98b3cb','667e9c',18,24,.83)
        radius = np.hypot(x,y)
        pattern = np.minimum.reduce([abs(x*cos(i*pi/3)+y*sin(i*pi/3)) for i in range(3)])
        compass = ((abs(radius-1.65)<.083)|((pattern<.067)&(radius<1.6)))
        flag = mix(flag,tint('e0f3ff',1+brush*.06),compass)
        path = np.minimum(lane-1.08,radius-1.84)
        return mix(flag,frost,.5+4*(path+.17*brush))*(1+grain[...,None])


class Dune:
    def crown(self,p,r,z):
        band(p,r*.95,r,z,.17,BRASS)
        band(p,r*.95,r*.94,z+.15,.23,ROOF)
        # One continuous roof surface. Overlapping disk caps intersect when the game
        # projects their vertices onto uneven terrain below the tower.
        band(p,r,r,z+.38,.10,CREAM,cap=False)
        center = p+Z*(z+.48)
        rim = [center+radial(i*pi/6)*r for i in range(12)]
        floor = [center+radial(i*pi/6)*r*.87 for i in range(12)]
        for i in range(12):
            quad(rim[i-1],rim[i],floor[i],floor[i-1],CREAM)
        polygon(floor,PLASTER,.7)
        for i in range(10):
            dir = radial(2*pi*i/10)
            v = p+dir*r*.82+Z*(z+.47)
            frustum(v,.32*r,.24*r,.26*r,.2*r,.38,ASHLAR,1,Z.cross(dir))
            box(v+Z*.37,.29*r,.23*r,.052,CREAM,1,Z.cross(dir))

    def corner(self,p,axis,i):
        band(p,.83,.68,-.20,4.37,ASHLAR)
        band(p,.82,.78,.06,.52,BOULDER)
        band(p,.72,.81,4.08,.20,CREAM)
        band(p,.78,.73,4.26,.96,PLASTER)
        for k in range(8):
            dir = radial(k*pi/4)
            box(p+dir*.736+Z*4.4,.127,.065,.62,TIMBER,.47,Z.cross(dir))
        self.crown(p,.94,5.12)

    def tower(self,p):
        frustum(p,1.13,1.91,.97,1.71,2.01,PLASTER)
        box(p+Z*1.67,1.10,1.84,.25,ROOF)
        box(p+Z*1.93,1.18,1.97,.20,CREAM)
        box(p+Z*2.135,.76,1.56,.026,ASHLAR,.67)
        for sy in (-1,1):
            for sx in (-1,0,1):
                box(p+Y*sy*.85+X*sx*.45+Z*2.10,.22,.25,.48,ASHLAR)
            for i in (-1,1):
                box(p+X*i*.16+Y*sy*.933+Z*.48,.16,.055,.84,TIMBER,.54)
            for y in (-.27,.27):
                box(p+X*sy*.46+Y*y+Z*2.10,.25,.27,.48,ASHLAR)

    def gate(self,p):
        for sign in (-1,1):
            self.tower(p+X*1.41*sign)
        box(p,1.81,1.52,.81,PLASTER)
        box(p+Z*.74,1.86,1.72,.23,ROOF)
        box(p+Z*.96,1.85,1.86,.14,CREAM)
        self.dome(p+1.10*Z,.735)
        for i in (-1,1):
            pos = p+X*i*1.40-Y*.96
            box(pos+Z*.13,.70,.08,.27,ROOF)
            box(pos+Z*.17,.20,.095,.21,BRASS)

    def dome(self,p,r):
        # Tiled turquoise dome over a deep drum with gold ribs and a finial.
        band(p,r*.9,r,0,.31*r,PLASTER,16)
        band(p,r,r,.30*r,.12*r,BRASS,16)
        meridian = [(1,.42),(1.06,.75),(.95,1.11),(.69,1.42),(.38,1.63),(.07,1.86)]
        for index,((lo,z),(hi,top)) in enumerate(zip(meridian,meridian[1:])):
            band(p,r*lo,r*hi,z*r,(top-z)*r,GRASS,16,shade=.85+.067*index,cap=False)
            for j in range(8):
                direction = radial(j*pi/4)
                a,b = p+r*(direction*lo+Z*z),p+r*(direction*hi+Z*top)
                beam(a,b,.024*r,.025*r,BRASS,1.13)
        band(p,.14*r,.04*r,1.82*r,.25*r,BRASS,8)
        band(p,.03*r,.15*r,2.04*r,.18*r,BRASS,8)
        band(p,.15*r,.015*r,2.22*r,.30*r,BRASS,8)

    def hall(self,p):
        box(p,1.98,1.79,1.54,PLASTER)
        for i in range(4):
            n=radial(i*pi*.5)
            for k in (-1,0,1):
                a=p+n*(1 if i%2==0 else .9)+n.cross(Z)*k*.54
                box(a,.37,.052,.86,TIMBER,.62,n.cross(Z))
                frustum(a+Z*.85,.37,.052,.06,.052,.29,TIMBER,.62,n.cross(Z))
        box(p+Z*1.31,2.29,2.04,.20,ROOF)
        box(p+Z*1.50,2.40,2.18,.18,CREAM)
        self.dome(p+Z*1.66,1.05)
        for s in (-1,1):
            for t in (-1,1):
                q=p+X*s*.98+Y*t*.87
                band(q,.195,.165,0,2.10,ASHLAR,8)
                band(q,.21,.21,2.10,.11,BRASS,8)
                band(q,.19,.01,2.21,.52,GRASS,8)

    def swatches(self,s,stone,tiles,wood,ground,b,x,y):
        s[ASHLAR] = stone('db8345','aa4823',3,6,.61)
        s[WALK] = stone('f2c17e','c48a4f',2,3,.64)
        s[STAIR] = stone('edb86c','b2703f',3,1,.73)
        s[BOULDER] = stone('994426','682722',3,3)
        s[CREAM] = tint('ffc277',.94+.072*b)
        s[PLASTER] = tint('da733b',.94+.08*b+.06*y)
        s[DOOR] = wood('386264','143838',4)
        s[TIMBER] = wood('683d28','3e2224',5)
        border = (abs((x*6)%1-.5)+abs(y-.5)*1.32)
        s[ROOF] = mix(tint('125361',1+.045*b),tint('efac4a',1+.07*b),
                      (abs(border-.30)<.046)|(y>.91)|(y<.09))
        s[GRASS] = tint('189696',.92+.08*b+.16*y+.10*((x*3)%1>.86)-.12*((y*2)%1<.055))
        s[CLAY] = stone('e08b43','ac502b',3,3,.55)

    def yard(self,ground,stone,brush,grain,x,y,lane,edge):
        dust = ground('e0a454','cf7e40','f2bb69')
        road = stone('fec57a','dc9354',15,20,.73)
        floor = mix(road,dust,.5+3*(lane-1.19+.08*brush))
        # Terracotta courtyard inlay. Keep the two stair landings clear.
        w = np.maximum(abs(x),abs(y))
        star = np.minimum(w,(abs(x)+abs(y))/sqrt(2))
        floor = mix(floor,tint('97552e',1+.06*brush),(abs(star-1.56)<.096)|(star<1.21))
        floor = mix(floor,tint('207478',1+.15*brush),(star<.96)&(star>.54))
        return floor*(1+grain[...,None]-.08*edge[...,None])


class Grove:
    def roof(self,p,r,h):
        # An eight-sided swept green roof. Gold ribs rise to pointed corners.
        for j in range(8):
            a,b = radial(j*pi/4),radial((j+1)*pi/4)
            lo = [p+r*a+Z*.30*h,p+.50*r*(a+b),p+r*b+Z*.30*h]
            mid = [p+.48*r*a+Z*.39*h,p+.22*r*(a+b)+Z*.30*h,p+.48*r*b+Z*.39*h]
            top = p+Z*h
            for k in (0,1):
                quad(lo[k],lo[k+1],mid[k+1],mid[k],ROOF,1.06,rectuv(0,0,1,.56))
                face([mid[k],mid[k+1],top],ROOF,1,[(0,.56),(1,.56),(.5,1)])
                beam(lo[k]-Z*.082,lo[k+1]-Z*.082,.049,.095,TIMBER)
            beam(lo[0],mid[0],.044,.05,CREAM)
            beam(mid[0],top,.039,.038,CREAM)
            box(lo[0]-Z*.115,.084,.084,.20,BRASS,1.05)
        band(p,.097,.035,h*.94,.40,BRASS,8)

    def corner(self,p,axis,i):
        frustum(p,1.27,1.34,1.14,1.19,4.13,ASHLAR,.96,axis)
        band(p,.73,.83,4.12,.24,TIMBER,8)
        band(p,.84,.84,4.36,.105,CREAM,8)
        for j in range(8):
            a,b = radial(j*pi/4),radial((j+1)*pi/4)
            post = p+.56*a+Z*4.39
            box(post,.095,.095,1.2,TIMBER,1.12,axis)
            box(post+Z*.96,.16,.16,.11,CLAY,1.15,axis)
            beam(post+Z*.32,p+.56*b+Z*4.71,.065,.08,TIMBER)
        band(p,.63,.75,5.49,.14,CLAY,8)
        self.roof(p+Z*5.61,1.21,1.12)

    def gate(self,p):
        # Long timber balcony with paired lanterns under a broad flared eave.
        box(p,3.86,1.94,.14,TIMBER)
        for side in (-1,1):
            for i in range(-2,3):
                q=p+X*i*.82+Y*.79*side
                box(q,.134,.134,1.17,TIMBER)
                box(q+Z*.84,.28,.23,.137,CLAY)
                box(q+Z*.97,.395,.365,.128,BRASS)
            box(p+Y*side*.90+Z*.37,3.68,.095,.105,CLAY)
            q = p+X*side*1.55-Y*1.091
            band(q,.084,.16,.27,.125,CLAY,8)
            band(q,.16,.16,.395,.285,FLAG,8)
            band(q,.16,.084,.68,.116,CLAY,8)
            band(q,.082,.082,.796,.16,BRASS,8)
            banner(p+X*side*2.24-Y*.94,X*side,1.4)
        box(p+Z*1.04,3.97,2.08,.15,TIMBER)
        kit.roof(p+Z*1.19,5.46,2.49,1.53,X,ROOF)
        for side in (-1,1):
            v=p+X*side*1.81+Z*2.97
            beam(v,v+X*side*.43+Z*.22,.11,.13,BRASS)

    def hall(self,p):
        band(p,.97,1.01,0,.28,TIMBER,8)
        for z,r in ((.24,1.),(2.10,.765)):
            band(p,r*.82,r*.82,z,1.36,PLASTER,8)
            for j in range(8):
                outside=radial(j*pi/4)
                box(p+Z*z+outside*r*.88,.12,.12,1.55,TIMBER)
                box(p+Z*(z+1.18)+outside*r*.88,.215,.215,.23,CLAY,1.14)
            band(p,r*.96,r*1.03,z+1.31,.16,TIMBER,8)
            self.roof(p+Z*(z+1.44),r*1.61,1.76 if z>1 else 1.29)
        box(p-Y*.773+Z*.27,.59,.138,1.04,DOOR)
        for side in (-1,1):
            banner(p+X*side*1.27-Y*.95,X*side,1.35)

    def swatches(self,s,stone,tiles,wood,ground,b,x,y):
        s[ASHLAR] = stone('a69f7b','666e62',3,5,.84)
        s[STAIR] = stone('d4ba89','917f60',4,1,.71)
        s[WALK] = stone('e7d5a4','a4a375',3,3,.68)
        s[BOULDER] = stone('6f7959','465d43',3,3)
        s[ROOF] = tiles('164d38','539046')
        s[CLAY] = wood('cb4729','982b1f',2)
        s[CREAM] = tint('dfb966',.96+.046*b)
        s[TIMBER] = wood('7b4724','472118',6)
        s[DOOR] = wood('944525','562320',7)
        s[PLASTER] = tint('ead19b',1+.04*b-.3*(y<.21))

    def yard(self,ground,stone,brush,grain,x,y,lane,edge):
        lawn = ground('8ba645','a9b356','729347')
        walk = stone('ccc497','969569',17,22,.91)
        # Arcaded garden route is painted flush on the walkable courtyard.
        circle = abs(np.hypot(x*.73,y)-2.68)
        path = np.minimum(lane-.92,circle-.39)
        yard = mix(walk,lawn,.5+5*(path+.16*brush))
        return yard*(1+grain[...,None]-.08*edge[...,None])


if __name__ == "__main__":
    key = sys.argv[sys.argv.index("--")+1]
    theme = {"Snow": Snow, "Dune": Dune, "Grove": Grove}[key]()
    plan = json.loads((kit.repo/"sanguo/Assets/Game/Content/Definitions/SystemCity/Frontier.json").read_text("utf-8-sig"))
    theme.layout = Layout.from_city(next(c for c in plan["regionalCities"] if c["art"]==key))
    meshes = kit.make_fort(theme)
    theme.layout.check_meshes(*meshes,plan)
    kit.export(key, meshes, theme)
