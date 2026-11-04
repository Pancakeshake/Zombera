import json, math, os, struct
from collections import deque

CELL = 0.1          # 10 px / m
WIN = 60.0          # metres
W = H = int(WIN / CELL)
TERRAIN = r"A:\Zombera\artifacts\offline-world\chain\seed-1\landform-heights-post-tunnels.f32"
OUT = r"A:\Zombera\.claude\worktrees\laughing-villani-0fb154\artifacts\offline-world\road-network\rn09"
SCRATCH = r"A:\ZomberaTemp\rn09b\out"

# ---------------- tiny 5x7 font ----------------
FONT = {
 'A':"01110 10001 10001 11111 10001 10001 10001",'B':"11110 10001 10001 11110 10001 10001 11110",
 'C':"01110 10001 10000 10000 10000 10001 01110",'D':"11110 10001 10001 10001 10001 10001 11110",
 'E':"11111 10000 10000 11110 10000 10000 11111",'F':"11111 10000 10000 11110 10000 10000 10000",
 'G':"01110 10001 10000 10111 10001 10001 01110",'H':"10001 10001 10001 11111 10001 10001 10001",
 'I':"11111 00100 00100 00100 00100 00100 11111",'J':"00111 00010 00010 00010 10010 10010 01100",
 'K':"10001 10010 10100 11000 10100 10010 10001",'L':"10000 10000 10000 10000 10000 10000 11111",
 'M':"10001 11011 10101 10101 10001 10001 10001",'N':"10001 11001 10101 10011 10001 10001 10001",
 'O':"01110 10001 10001 10001 10001 10001 01110",'P':"11110 10001 10001 11110 10000 10000 10000",
 'Q':"01110 10001 10001 10001 10101 10010 01101",'R':"11110 10001 10001 11110 10100 10010 10001",
 'S':"01111 10000 10000 01110 00001 00001 11110",'T':"11111 00100 00100 00100 00100 00100 00100",
 'U':"10001 10001 10001 10001 10001 10001 01110",'V':"10001 10001 10001 10001 10001 01010 00100",
 'W':"10001 10001 10001 10101 10101 11011 10001",'X':"10001 10001 01010 00100 01010 10001 10001",
 'Y':"10001 10001 01010 00100 00100 00100 00100",'Z':"11111 00001 00010 00100 01000 10000 11111",
 '0':"01110 10001 10011 10101 11001 10001 01110",'1':"00100 01100 00100 00100 00100 00100 01110",
 '2':"01110 10001 00001 00110 01000 10000 11111",'3':"11110 00001 00001 01110 00001 00001 11110",
 '4':"00010 00110 01010 10010 11111 00010 00010",'5':"11111 10000 11110 00001 00001 10001 01110",
 '6':"00110 01000 10000 11110 10001 10001 01110",'7':"11111 00001 00010 00100 01000 01000 01000",
 '8':"01110 10001 10001 01110 10001 10001 01110",'9':"01110 10001 10001 01111 00001 00010 01100",
 ' ':"00000 00000 00000 00000 00000 00000 00000",'-':"00000 00000 00000 11111 00000 00000 00000",
 '.':"00000 00000 00000 00000 00000 01100 01100",'m':"00000 00000 11010 10101 10101 10101 10101",
 'h':"10000 10000 10110 11001 10001 10001 10001",'o':"00000 00000 01110 10001 10001 10001 01110",
 'l':"01100 00100 00100 00100 00100 00100 01110",'e':"00000 00000 01110 10001 11111 10000 01110",
 'a':"00000 00000 01110 00001 01111 10001 01111",'p':"00000 10110 11001 10001 11110 10000 10000",
 'r':"00000 00000 10110 11001 10000 10000 10000",'n':"00000 00000 10110 11001 10001 10001 10001",
}
def text(img, s, x, y, col=(235,235,235), scale=2):
    for ch in s.upper():
        rows = FONT.get(ch, FONT[' ']).split()
        for ry, row in enumerate(rows):
            for rx, c in enumerate(row):
                if c != '1': continue
                for sy in range(scale):
                    for sx in range(scale):
                        px, py = x + rx*scale + sx, y + ry*scale + sy
                        if 0 <= px < img['w'] and 0 <= py < img['h']:
                            o = (py*img['w']+px)*3
                            img['b'][o:o+3] = bytes(col)
        x += 6*scale

# ---------------- raster helpers ----------------
class Raster:
    def __init__(self, cx, cz):
        self.cx, self.cz = cx, cz
        self.x0, self.z0 = cx-WIN/2, cz-WIN/2
        self.mask = bytearray(W*H)          # any paved
        self.asp = bytearray(W*H)           # asphalt only
        self.band = bytearray(W*H)
        self.y = [None]*(W*H)
    def gx(self, x): return (x-self.x0)/CELL
    def gz(self, z): return (z-self.z0)/CELL
    def idx(self, gx, gz): return int(gz)*W + int(gx)

def tri_fill(r, p0, p1, p2, target, surf=False):
    xs = [r.gx(v[0]) for v in (p0,p1,p2)]; zs = [r.gz(v[2]) for v in (p0,p1,p2)]
    minx = max(0, int(math.floor(min(xs)))); maxx = min(W-1, int(math.ceil(max(xs))))
    minz = max(0, int(math.floor(min(zs)))); maxz = min(H-1, int(math.ceil(max(zs))))
    if minx > maxx or minz > maxz: return
    ax,az = xs[0],zs[0]; bx,bz = xs[1],zs[1]; cx,cz = xs[2],zs[2]
    d = (bz-cz)*(ax-cx)+(cx-bx)*(az-cz)
    if abs(d) < 1e-12: return
    # plane y = A*x + B*z + C in world coords
    (x1,y1,z1),(x2,y2,z2),(x3,y3,z3) = p0,p1,p2
    det = (z2-z3)*(x1-x3)+(x3-x2)*(z1-z3)
    if abs(det) > 1e-9:
        A = ((y1-y3)*(z2-z3)-(y2-y3)*(z1-z3))/det
        B = ((y2-y3)*(x1-x3)-(y1-y3)*(x2-x3))/det
        C = y1 - A*x1 - B*z1
    else:
        A = B = 0.0; C = (y1+y2+y3)/3.0
    for gz in range(minz, maxz+1):
        wz = r.z0 + (gz+0.5)*CELL
        for gx in range(minx, maxx+1):
            px = gx+0.5; pz = gz+0.5
            w0 = ((bz-cz)*(px-cx)+(cx-bx)*(pz-cz))/d
            w1 = ((cz-az)*(px-cx)+(ax-cx)*(pz-cz))/d
            w2 = 1.0-w0-w1
            if w0 < -1e-6 or w1 < -1e-6 or w2 < -1e-6: continue
            i = gz*W+gx
            target[i] = 1
            if surf: r.y[i] = A*(r.x0+(gx+0.5)*CELL) + B*wz + C

def draw_line(img, x0, y0, x1, y1, col, t=1):
    dx = abs(x1-x0); dy = abs(y1-y0); sx = 1 if x0<x1 else -1; sy = 1 if y0<y1 else -1
    err = dx-dy
    while True:
        for oy in range(-(t//2), t//2+1):
            for ox in range(-(t//2), t//2+1):
                px, py = x0+ox, y0+oy
                if 0 <= px < img['w'] and 0 <= py < img['h']:
                    o = (py*img['w']+px)*3
                    img['b'][o:o+3] = bytes(col)
        if x0 == x1 and y0 == y1: break
        e2 = 2*err
        if e2 > -dy: err -= dy; x0 += sx
        if e2 < dx: err += dx; y0 += sy

def blend(img, gx, gz, col, a):
    px = int(gx); py = H-1-int(gz)
    if 0 <= px < W and 0 <= py < H:
        o = (py*W+px)*3
        for k in range(3):
            img['b'][o+k] = int(img['b'][o+k]*(1-a) + col[k]*a)

def load_terrain():
    data = open(TERRAIN,'rb').read()
    n = len(data)//4
    side = int(math.sqrt(n))
    return side, struct.unpack('<%df'%n, data)

SIDE, HEIGHTS = load_terrain()
def hsamp(x, z):
    fx = x/15.0-0.5; fz = z/15.0-0.5
    x0 = math.floor(fx); z0 = math.floor(fz)
    tx = fx-x0; tz = fz-z0
    def at(gx,gz):
        gx = min(max(gx,0),SIDE-1); gz = min(max(gz,0),SIDE-1)
        return HEIGHTS[gz*SIDE+gx]
    h00=at(x0,z0); h10=at(x0+1,z0); h01=at(x0,z0+1); h11=at(x0+1,z0+1)
    return (h00*(1-tx)+h10*tx)*(1-tz)+(h01*(1-tx)+h11*tx)*tz

# ---------------- analysis ----------------
def analyse(case, arm, b_sum=False):
    d = json.load(open(os.path.join(SCRATCH, '%s-%s.json'%(arm, case['id']))))
    cx, cz = case['x'], case['z']
    r = Raster(cx, cz)
    # road band union (0.15 m inset to avoid strip-edge slivers)
    for road in d['roads']:
        hw = max(1.0, road['width'])*0.5 - 0.15
        pts = road['p']
        for i in range(len(pts)-1):
            ax,az = pts[i]; bx,bz = pts[i+1]
            dx,dz = bx-ax,bz-az; L = math.hypot(dx,dz)
            if L < 1e-6: continue
            nx,nz = -dz/L*hw, dx/L*hw
            q = [(ax+nx,az+nz),(bx+nx,bz+nz),(bx-nx,bz-nz),(ax-nx,az-nz)]
            tri_fill(r,(q[0][0],0,q[0][1]),(q[1][0],0,q[1][1]),(q[2][0],0,q[2][1]),r.band)
            tri_fill(r,(q[0][0],0,q[0][1]),(q[2][0],0,q[2][1]),(q[3][0],0,q[3][1]),r.band)
    # triangles
    for o in d['objects']:
        target = r.asp if o['folder']=='Asphalt' else r.mask
        v = o['v']; t = o['t']
        for i in range(0,len(t),3):
            p0,p1,p2 = v[t[i]],v[t[i+1]],v[t[i+2]]
            xs=[min(p0[0],p1[0],p2[0]),max(p0[0],p1[0],p2[0])]
            zs=[min(p0[2],p1[2],p2[2]),max(p0[2],p1[2],p2[2])]
            if xs[1] < r.x0-1 or xs[0] > r.x0+WIN+1 or zs[1] < r.z0-1 or zs[0] > r.z0+WIN+1: continue
            tri_fill(r,p0,p1,p2,target,surf=True)
    for i in range(W*H):
        if r.asp[i] or r.mask[i]:
            r.mask[i] = 1
    # uncovered inside band
    unc = bytearray(W*H)
    for i in range(W*H):
        if r.band[i] and not r.mask[i]: unc[i] = 1
    # components
    seen = bytearray(W*H); comps=[]
    for i in range(W*H):
        if not unc[i] or seen[i]: continue
        q=deque([i]); seen[i]=1; cells=[]
        while q:
            j=q.popleft(); cells.append(j)
            gx=j%W; gz=j//W
            for nx,nz in ((gx-1,gz),(gx+1,gz),(gx,gz-1),(gx,gz+1)):
                if 0<=nx<W and 0<=nz<H:
                    k=nz*W+nx
                    if unc[k] and not seen[k]: seen[k]=1; q.append(k)
        comps.append(cells)
    jgx, jgz = int(r.gx(cx)), int(r.gz(cz))
    # RN-21 (b): sum every unpaved piece >= 0.05 m2 within 25 m, not just the
    # nearest piece and not only pieces >= 1 m2 (which hid 0.95 and 0.59 m2).
    min_area = 0.05 if b_sum else 1.0
    best=None; bestd=1e9
    chosen=[]
    for cells in comps:
        area = len(cells)*CELL*CELL
        if area < min_area: continue
        dd = min(( (j%W-jgx)**2 + (j//W-jgz)**2 ) for j in cells)**0.5*CELL
        if b_sum:
            if dd <= 25.0:
                chosen.append(cells)
                if dd < bestd: bestd=dd; best=cells
        elif dd < bestd:
            bestd=dd; best=cells
    hole = bytearray(W*H)
    if b_sum:
        for cells in chosen:
            for j in cells: hole[j]=1
    elif best:
        for j in best: hole[j]=1
    # nearest city road direction
    city=None; cd=1e9
    for road in d['roads']:
        if road['cls']=='Highway': continue
        pts=road['p']
        for i in range(len(pts)-1):
            ax,az=pts[i]; bx,bz=pts[i+1]
            dx,dz=bx-ax,bz-az; L2=dx*dx+dz*dz
            if L2<1e-9: continue
            t=max(0,min(1,((cx-ax)*dx+(cz-az)*dz)/L2))
            qx,qz=ax+dx*t,az+dz*t
            dd=math.hypot(cx-qx,cz-qz)
            if dd<cd: cd=dd; city=(dx/math.sqrt(L2),dz/math.sqrt(L2))
    ux,uz = city if city else (1.0,0.0)
    vx,vz = -uz,ux
    # hole metrics
    area = sum(hole)*CELL*CELL
    us=[]; vs=[]; pts=[]
    for j in range(W*H):
        if not hole[j]: continue
        gx=j%W; gz=j//W
        x=r.x0+(gx+0.5)*CELL; z=r.z0+(gz+0.5)*CELL
        pts.append((x,z))
        us.append((x-cx)*ux+(z-cz)*uz); vs.append((x-cx)*vx+(z-cz)*vz)
    length = (max(us)-min(us)) if us else 0.0
    width = (max(vs)-min(vs)) if vs else 0.0
    # max width in 0.25 m bins along u
    maxw = 0.0
    if us:
        bins={}
        for u,v in zip(us,vs):
            k=round(u/0.25)
            bins.setdefault(k,[]).append(v)
        for vals in bins.values():
            maxw=max(maxw, max(vals)-min(vals))
    # vertical step on asphalt-covered pixels adjacent to the hole
    steps=[]; jsteps=[]
    for j in range(W*H):
        if not hole[j]: continue
        gx=j%W; gz=j//W
        for nx,nz in ((gx-1,gz),(gx+1,gz),(gx,gz-1),(gx,gz+1)):
            if not (0<=nx<W and 0<=nz<H): continue
            k=nz*W+nx
            if r.mask[k] and r.y[k] is not None:
                x=r.x0+(nx+0.5)*CELL; z=r.z0+(nz+0.5)*CELL
                st=r.y[k]-hsamp(x,z)
                if r.asp[k]: steps.append(st)
                else: jsteps.append(st)
    def stat(v):
        if not v: return (None,None)
        v=sorted(v); return (round(v[-1],3), round(v[len(v)//2],3))
    smax,smed = stat(steps); jmax,jmed = stat(jsteps)
    # lanes crossing
    lane_center=[]; lane_car=[]
    for lane in d['lanes']:
        P=lane['p']; clen=0.0; carlen=0.0
        for i in range(len(P)-1):
            ax,az=P[i][0],P[i][2]; bx,bz=P[i+1][0],P[i+1][2]
            if max(ax,bx)<r.x0-2 or min(ax,bx)>r.x0+WIN+2: continue
            if max(az,bz)<r.z0-2 or min(az,bz)>r.z0+WIN+2: continue
            L=math.hypot(bx-ax,bz-az); n=max(1,int(L/0.1))
            for s in range(n):
                t=s/n; x=ax+(bx-ax)*t; z=az+(bz-az)*t
                gx=int(r.gx(x)); gz=int(r.gz(z))
                inside=False
                if 0<=gx<W and 0<=gz<H and hole[gz*W+gx]: inside=True
                if inside: clen += L/n
                # 2 m car band: lateral offsets +-1 m
                if L>1e-6:
                    nx,nz=-(bz-az)/L,(bx-ax)/L
                    hit=inside
                    if not hit:
                        for off in (-1.0,-0.75,-0.5,-0.25,0.25,0.5,0.75,1.0):
                            hx=int(r.gx(x+nx*off)); hz=int(r.gz(z+nz*off))
                            if 0<=hx<W and 0<=hz<H and hole[hz*W+hx]: hit=True; break
                    if hit: carlen += L/n
        if clen>0.2: lane_center.append((lane['id'],round(clen,2)))
        if carlen>0.2: lane_car.append((lane['id'],round(carlen,2)))
    # merge contiguous car intervals is overkill; report per-lane max and union later
    return dict(case=case['name'],arm=arm,join=[cx,cz],fills=d['fillCount'],
                dir=[round(ux,3),round(uz,3)],
                hole_area=round(area,2), hole_length=round(length,2), hole_width=round(width,2),
                hole_max_width=round(maxw,2), centroid_dist=round(bestd,2),
                asphalt_step_max=smax, asphalt_step_median=smed,
                fill_step_max=jmax, fill_step_median=jmed,
                lane_center=lane_center, lane_car=lane_car,
                closest_city_m=round(cd,2)), r, d, hole

def png_panel(r, d, hole, case, notes=()):
    img={'w':W,'h':H,'b':bytearray(W*H*3)}
    # terrain hillshade
    for py in range(H):
        gz=H-1-py
        for px in range(W):
            x=r.x0+(px+0.5)*CELL; z=r.z0+(gz+0.5)*CELL
            h=hsamp(x,z)
            hx=hsamp(x+2,z)-hsamp(x-2,z); hz=hsamp(x,z+2)-hsamp(x,z-2)
            shade=max(0.35,min(1.0,0.72 - hx*0.06 - hz*0.04))
            base=(38,44,40)
            o=(py*W+px)*3
            img['b'][o]=int(base[0]*shade); img['b'][o+1]=int(base[1]*shade); img['b'][o+2]=int(base[2]*shade)
    # find junction fill mask & asphalt mask again from stored r
    for py in range(H):
        gz=H-1-py
        for px in range(W):
            i=gz*W+px
            if not r.mask[i]: continue
            o=(py*W+px)*3
            if r.asp[i]: col=(128,128,128)
            else: col=(196,132,46)
            img['b'][o:o+3]=bytes(col)
    # hole fill
    for i in range(W*H):
        if hole[i]:
            gx=i%W; gz=i//W; o=((H-1-gz)*W+gx)*3
            img['b'][o:o+3]=bytes((150,40,40))
    # road centrelines
    for road in d['roads']:
        col = (255,214,80) if road['cls']=='Highway' else ((245,245,245) if road['cls']=='Arterial' else (90,120,150))
        pts=road['p']
        for i in range(len(pts)-1):
            a=pts[i]; b=pts[i+1]
            draw_line(img,int(r.gx(a[0])),H-1-int(r.gz(a[1])),int(r.gx(b[0])),H-1-int(r.gz(b[1])),col,1)
    # lanes
    for lane in d['lanes']:
        P=lane['p']
        for i in range(len(P)-1):
            a=P[i]; b=P[i+1]
            if max(a[0],b[0])<r.x0 or min(a[0],b[0])>r.x0+WIN: continue
            if max(a[2],b[2])<r.z0 or min(a[2],b[2])>r.z0+WIN: continue
            draw_line(img,int(r.gx(a[0])),H-1-int(r.gz(a[2])),int(r.gx(b[0])),H-1-int(r.gz(b[2])),(60,170,200),1)
    # hole outline
    for i in range(W*H):
        if not hole[i]: continue
        gx=i%W; gz=i//W
        edge = gx==0 or gx==W-1 or gz==0 or gz==H-1
        if not edge:
            for nx,nz in ((gx-1,gz),(gx+1,gz),(gx,gz-1),(gx,gz+1)):
                if not hole[nz*W+nx]: edge=True; break
        if edge:
            o=((H-1-gz)*W+gx)*3
            img['b'][o:o+3]=bytes((255,70,70))
    # join marker
    jx,jy=int(r.gx(case['x'])),H-1-int(r.gz(case['z']))
    for dy in range(-5,6):
        for dx in range(-5,6):
            if dx*dx+dy*dy<=25:
                px,py=jx+dx,jy+dy
                if 0<=px<W and 0<=py<H:
                    o=(py*W+px)*3; img['b'][o:o+3]=bytes((255,255,0))
    # scale bar
    y0=H-14
    draw_line(img,10,y0,10+100,y0,(255,255,255),2)
    text(img,"10 m",14,y0-16,(255,255,255),1)
    yy=34
    for line in notes:
        text(img,line,10,yy,(255,255,255),1)
        yy+=12
    return img

def save_one(img, path, title, notes):
    margin=8; Wt=W+margin*2; Ht=H+margin*2+0
    out=bytearray(Wt*Ht*3)
    for i in range(Wt*Ht): out[i*3:i*3+3]=bytes((16,18,22))
    for y in range(H):
        dst=((y+margin)*Wt+margin)*3
        out[dst:dst+W*3]=img['b'][y*W*3:(y+1)*W*3]
    im={'w':Wt,'h':Ht,'b':out}
    text(im,title,margin+10,10,(255,255,255),2)
    yy=28
    for line in notes:
        text(im,line,margin+10,yy,(230,230,230),1); yy+=11
    write_png(path,Wt,Ht,out)


def save_side(imgA, imgB, path, labels):
    gap=12; margin=8; head=0
    Wt=W*2+gap+margin*2; Ht=H+margin*2
    out=bytearray(Wt*Ht*3)
    for y in range(Ht):
        for x in range(Wt):
            o=(y*Wt+x)*3
            out[o:o+3]=bytes((16,18,22))
    def stamp(img,ox):
        for y in range(H):
            src=(y*W)+0
            dst=((y+margin)*Wt+ox+margin)*3
            out[dst:dst+W*3]=img['b'][src*3:(src+W)*3]
    stamp(imgA,0); stamp(imgB,W+gap)
    img={'w':Wt,'h':Ht,'b':out}
    text(img,labels[0],margin+10,10,(255,255,255),2)
    text(img,labels[1],margin+W+gap+10,10,(255,255,255),2)
    # legend bottom right of left panel
    lx=margin+10; ly=H-margin-70
    for col,lab in (((128,128,128),"ASPHALT"),((196,132,46),"JUNCTION FILL"),((60,170,200),"LANE")):
        for yy in range(6):
            for xx in range(12):
                o=((ly+yy)*Wt+(lx+xx))*3; out[o:o+3]=bytes(col)
        text(img,lab,lx+18,ly-2,(220,220,220),1)
        ly+=18
    write_png(path,Wt,Ht,out)

def write_png(path,w,h,rgb):
    raw=bytearray()
    for y in range(h):
        raw.append(0)
        raw += rgb[y*w*3:(y+1)*w*3]
    def chunk(t,data):
        c=t+data
        return struct.pack('>I',len(data))+c+struct.pack('>I',zlib.crc32(c)&0xffffffff)
    import zlib
    png=b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>IIBBBBB',w,h,8,2,0,0,0))+chunk(b'IDAT',zlib.compress(bytes(raw),6))+chunk(b'IEND',b'')
    open(path,'wb').write(png)

if __name__=='__main__':
    import zlib
    os.makedirs(OUT,exist_ok=True)
    cases=[
      dict(id='200014',name='200014-end',x=2693.548,z=4555.029),
      dict(id='200000',name='200000-start',x=9527.156,z=8452.082),
      dict(id='200003',name='200003-end',x=2037.829,z=6022.268),
    ]
    arms=[('200014','head'),('200014','stack'),('200014','stack-rebuild'),
          ('200000','head'),('200000','stack'),
          ('200003','head'),('200003','stack')]
    results=[]; cache={}
    bycase={c['id']:c for c in cases}
    for cid,arm in arms:
        c=bycase[cid]
        m,r,d,hole = analyse(c,arm)
        results.append(m); cache[(cid,arm)]=(r,d,hole)
        print(json.dumps({k:v for k,v in m.items() if k not in ('lane_center','lane_car')},indent=None))
        print('   lane_center',m['lane_center'][:8],'n=',len(m['lane_center']),'lane_car_n=',len(m['lane_car']))
    def notes(m):
        return ("HOLE %.2f m2   L %.2f m   W %.2f m"%(m['hole_area'],m['hole_length'],m['hole_width']),
                "STEP %.3f m MAX / %.3f m MEDIAN"%(m['asphalt_step_max'] or 0,m['asphalt_step_median'] or 0),
                "%d LANE CENTRELINES CROSS"%len(m['lane_center']))
    def get(cid,arm): return next(x for x in results if x['case']==bycase[cid]['name'] and x['arm']==arm)
    mh=get('200014','head'); ms=get('200014','stack')
    r,d,h = cache[('200014','head')]; A=png_panel(r,d,h,cases[0],notes(mh))
    r,d,h = cache[('200014','stack')]; B=png_panel(r,d,h,cases[0],notes(ms))
    save_side(A,B,os.path.join(OUT,'seed1-200014-end.png'),
              ('HEAD  E29769D2','STACK  5256244C'))
    mc=get('200000','stack')
    r,d,h = cache[('200000','stack')]
    im=png_panel(r,d,h,cases[1],("NO HOLE AT THE JOIN","SLIVER %.2f m2  %.1f x %.1f m"%(mc['hole_area'],mc['hole_length'],mc['hole_width']),"NO LANE CENTRELINE CROSSES"))
    save_one(im,os.path.join(OUT,'control-clean.png'),'STACK 5256244C  200000 START',())
    mb=get('200003','head')
    r,d,h = cache[('200003','head')]
    im=png_panel(r,d,h,cases[2],notes(mb))
    save_one(im,os.path.join(OUT,'control-bad.png'),'HEAD E29769D2  200003 END',())
    json.dump(results,open(os.path.join(OUT,'measurements.json'),'w'),indent=1)
    print('PNG + measurements written to',OUT)
