"""Small institutional furniture parts. Local Z is the public/working face."""
import math
import numpy as np
from models import paint, metal


def orient(m, first, basis, origin):
    for i in range(first, len(m.v)):
        m.v[i] = basis @ m.v[i] + origin
        m.n[i] = basis @ m.n[i]


def rod(m, start, end, radius, finish, sides=10):
    a, b = np.array(start), np.array(end)
    v = b-a
    length = np.linalg.norm(v)
    y = v/length
    ref = np.array((1.,0,0)) if abs(y[0])<.80 else np.array((0.,0,1.))
    z = np.cross(ref,y)
    z /= np.linalg.norm(z)
    first = len(m.v)
    m.cylinder((0,0,0), [(0,radius,finish),(length,radius,finish)], finish, sides)
    orient(m,first,np.column_stack((np.cross(y,z),y,z)),a)


def stand(m, x, z, h, w=.28):
    m.box((x,.025,z),(w,.050,w),metal("charcoal"),.005)
    rod(m,(x,.05,z),(x,h,z),.025,metal("grey"))


def ring(m, cx,cy,cz,outer,inner,depth,front,back):
    """Open front-to-back bore with a lined inner wall and distinct trim."""
    for i in range(32):
        a,b=math.tau*i/32,math.tau*(i+1)/32
        ca,sa,cb,sb=math.cos(a),math.sin(a),math.cos(b),math.sin(b)
        def vertex(radius,c,s,z,n,finish):
            return m.point((cx+radius*c,cy+radius*s,cz+z),n,finish)
        def panel(pts):
            m.tri(pts[0],pts[1],pts[2]);m.tri(pts[0],pts[2],pts[3])
        for sz in (-1,1):
            nr=(0,0,sz); z=sz*depth*.5
            panel([vertex(r,c,s,z,nr,front) for r,c,s in [(outer,ca,sa),(outer,cb,sb),(inner,cb,sb),(inner,ca,sa)]])
        for r,sgn in ((outer,1),(inner,-1)):
            panel([vertex(r,c,s,t*depth*.5,(sgn*c,sgn*s,0),back) for c,s,t in [(ca,sa,-1),(cb,sb,-1),(cb,sb,1),(ca,sa,1)]])


def panel_lines(m,x,y,z,width,height,rows,columns=1):
    # Printed rule lines and dividers are offset from the painted board face.
    for row in range(rows):
        m.box((x,y+(row-(rows-1)/2)*height/rows,z),(width,.009,.007),paint("grey_green"))
    for col in range(1,columns):
        m.box((x-width/2+width*col/columns,y,z),(.008,height,.007),paint("grey_green"))
