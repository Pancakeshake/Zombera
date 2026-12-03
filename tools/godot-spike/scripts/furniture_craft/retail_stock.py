"""Shared parts of the specialist retail fixtures. Positive Z faces the customer aisle."""
import math
import numpy as np
from models import metal, paint, polymer, timber


def tube(m, a, b, radius, mat, sides=8):
    """Round tube or bar between two points, including the exposed ends."""
    a, b = np.array(a), np.array(b)
    n = b-a
    n = n/np.linalg.norm(n)
    lateral = np.cross(n, [0,1,0] if abs(n[1])<.9 else [1,0,0])
    lateral /= np.linalg.norm(lateral)
    other = np.cross(n,lateral)
    rings=[]
    for c in [a,b]:
        ring=[]
        for i in range(sides):
            angle=math.tau*i/sides
            radial=lateral*math.cos(angle)+other*math.sin(angle)
            ring.append(m.point(c+radial*radius,radial,mat))
        rings.append(ring)
    for i in range(sides):
        j=(i+1)%sides
        m.tri(rings[0][i],rings[0][j],rings[1][j])
        m.tri(rings[0][i],rings[1][j],rings[1][i])
    for k,(end,normal) in enumerate(((a,-n),(b,n))):
        mid=m.point(end,normal,mat)
        for i in range(sides): m.tri(mid,rings[k][i],rings[k][(i+1)%sides])


def round_stock(m,x,y,z,profile,mat,sides=10):
    m.cylinder((x,y,z),[(height,radius,finish or mat) for height,radius,finish in profile],mat,sides)


def tin(m,x,y,z,body):
    round_stock(m,x,y,z,[(0,.100,None),(.012,.108,None),(.021,.104,body),(.21,.104,body),(.224,.109,None),(.231,.098,None)],metal(),12)
    m.label(x,y+.113,z+.105,.123,.106,11)


def bottle(m,x,y,z,variant=0):
    body=polymer(("field_green","brown_1","olive_drab")[variant%3])
    foil=metal(("brick_1","tan","navy_1")[variant%3])
    round_stock(m,x,y,z,[(0,.041,None),(.02,.049,None),(.19,.049,None),(.225,.023,None),(.276,.018,None),(.29,.021,foil),(.306,.021,foil)],body,9)
    m.label(x,y+.12,z+.049,.069,.09,9+variant%2)


def shelf_frame(m,width,depth,height,front=0):
    """Rear posts support shelves which are cantilevered toward the aisle."""
    for side in (-1,1):
        x=side*(width*.5-.035)
        m.box((x,height*.5,-depth*.5+.035),(.055,height,.07),metal("grey"))
        m.box((x,.045,front),(.09,.09,depth),metal("charcoal"),.006)
    m.box((0,height*.50,-depth*.5+.012),(width-.09,height-.16,.025),paint("greige"))


def merchandising_shelf(m,width,depth,y,z=0):
    m.box((0,y,z),(width,.038,depth),metal("lightgray"))
    m.box((0,y-.014,z+depth*.5),(width,.054,.022),paint("cream"))
    for side in (-1,1):
        tube(m,(side*(width/2-.1),y-.16,z-depth*.43),(side*(width/2-.1),y-.024,z+depth*.28),.014,metal())


def flat_shape(m,points,z,depth,mat):
    """Closed relief silhouette triangulated from its interior for convex/star-shaped outlines."""
    center=np.mean(points,axis=0)
    front=[]; back=[]
    for x,y in points:
        front.append(m.point((x,y,z+depth/2),(0,0,1),mat))
        back.append(m.point((x,y,z-depth/2),(0,0,-1),mat))
    f=m.point((*center,z+depth/2),(0,0,1),mat)
    b=m.point((*center,z-depth/2),(0,0,-1),mat)
    for i,(x,y) in enumerate(points):
        j=(i+1)%len(points)
        m.tri(f,front[i],front[j]);m.tri(b,back[j],back[i])
        dx,dy=points[j][0]-x,points[j][1]-y
        n=np.array([dy,-dx,0])
        if np.dot(n[:2],np.array([x,y])-center)<0:n=-n
        a=m.point((x,y,z-depth/2),n,mat)
        c=m.point((*points[j],z-depth/2),n,mat)
        e=m.point((*points[j],z+depth/2),n,mat)
        d=m.point((x,y,z+depth/2),n,mat)
        m.tri(a,c,e);m.tri(a,e,d)


def printed_card(m,x,y,z,w,h,style):
    m.box((x,y,z),(w,h,.013),paint("cream"))
    uv=(0,111/256,1,145/256) if style in (21,22,23) else (0,0,1,1)
    m.label(x,y,z+.0075,w*.98,h*.98,style,uv)
