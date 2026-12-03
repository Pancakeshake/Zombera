"""Trade-specific customer fixtures; all dimensions in metres before the registered kit fit."""
import math
import numpy as np
from models import metal, paint, polymer, textile, timber
from retail_stock import bottle, flat_shape, merchandising_shelf, printed_card, round_stock, shelf_frame, tin, tube


def chilled_counter(m):
    # Open refrigerated service deck with stepped food-safe trays and front ventilation.
    m.box((0,.10,-.01),(1.99,.20,.80),metal("charcoal"))
    m.box((0,.45,-.02),(2.12,.53,.82),paint("cream"),.021)
    m.box((0,.68,.38),(2.12,.16,.054),paint("brick_1"),.012)
    for x in (-.76,-.52,-.28,-.04,.20,.44,.68):
        m.box((x,.36,.395),(.14,.055,.012),polymer("charcoal"))
    for row in range(2):
        z=.18-row*.41;y=.742+row*.148
        m.box((0,y-.057,z),(2.11,.11,.405),metal("lightgray"))
        for col in range(4):
            x=-.76+col*.51
            m.box((x,y+.008,z),(.468,.025,.34),polymer("cream"),.014)
            for cut in range(2):
                cx=x+(.10 if cut else -.10)
                first=len(m.v)
                round_stock(m,cx,y+.022,z,[(0,.073,None),(.018,.085,paint("terracotta")),(.042,.077,paint("brick_1"))],paint("palepink"),10)
                for i in range(first,len(m.v)):
                    pos=np.array(m.v[i]); pos[2]=(pos[2]-z)*1.36+z
                    m.v[i]=pos
                    normal=np.asarray(m.n[i])*[1,1,1/1.36]
                    m.n[i]=normal/np.linalg.norm(normal)
                m.box((cx,y+.066,z),(.016,.004,.11),paint("palepink"))
    for side in (-1,1):
        x=side*1.03
        m.box((x,.91,-.21),(.043,.39,.45),metal("grey"))
        tube(m,(x,.81,.39),(x,.98,-.01),.019,metal())
    tube(m,(-1.04,.82,.40),(1.04,.82,.40),.015,metal())
    printed_card(m,0,.544,.401,.39,.15,17)


def cellar_rack(m):
    shelf_frame(m,1.52,.50,1.59)
    for tier in range(3):
        y=.18+.431*tier
        merchandising_shelf(m,1.50,.49,y)
        for j in range(7):
            bottle(m,-.60+j*.196,y+.02,.09,tier+j)
    printed_card(m,0,1.505,-.185,1.42,.17,22)


def periodicals(m):
    for x in (-.62,.62):
        flat_shape(m,[(x-.028,.08),(x+.028,.08),(x+.028,1.34),(x-.028,1.34)],-.25,.055,metal("grey"))
        m.box((x,.039,-.007),(.12,.078,.59),metal("charcoal"),.006)
    for tier in range(3):
        y=.24+tier*.335; z=.19-tier*.128
        m.box((0,y,z),(1.28,.044,.235),metal("grey"))
        m.box((0,y+.135,z-.092),(1.28,.27,.025),metal("lightgray"))
        for col in range(4):
            x=-.463+col*.307
            for behind in (1,0):
                printed_card(m,x+behind*.018,y+.186+behind*.023,z+.04-behind*.029,.253,.33,(col+tier+behind)%3+6)
        tube(m,(-.64,y+.078,z+.11),(.64,y+.078,z+.11),.012,metal("charcoal"))
    printed_card(m,0,1.385,-.25,1.24,.155,21)


def plant(m,x,y,z,r,seed):
    round_stock(m,x,y,z,[(0,r*.73,None),(.115,r,None),(.13,r*1.11,None),(.135,r*1.03,paint("brown_1"))],polymer("terracotta"),8)
    base=np.array([x,y+.138,z])
    for j in range(8):
        a=(j*.387+seed*.13)*math.tau
        d=np.array([math.cos(a),0,math.sin(a)])
        side=np.array([-d[2],0,d[0]])*r*.31
        height=.067+.019*((j+seed)%5)
        if seed%3==1:
            height*=1.55
            side*=.65
        mid=base+d*(r*.75)+[0,height,0]
        tip=base+d*(r*(1.32+(j%2)*.32))+[0,height*(.40 if seed%3==0 else .94),0]
        mat=paint(("field_green","green","sagegreen")[(j+seed)%3])
        for normal in ((0,1,0),(0,-1,0)):
            # Round shoulders, a central vein and a taper on both faces of each folded leaf.
            root=base*.47+mid*.53
            end=tip*.67+mid*.33
            shape=(base,root+side*.70,mid+side*1.23,end+side*.72,tip,end-side*.72,mid-side*1.23,root-side*.70)
            pts=[m.point(q,normal,mat) for q in shape]
            vein=m.point(mid+[0,.022,0],normal,mat)
            for k in range(len(pts)):m.tri(pts[k],pts[(k+1)%len(pts)],vein)


def propagation_bench(m):
    for x in (-.79,.79):
        for z in (-.36,.36):m.box((x,.29,z),(.064,.58,.064),timber("brown_1"))
    for tier in range(2):
        y=.53+tier*.275;z=.21-tier*.43
        m.box((0,y,z),(1.77,.089,.43),timber("wood_1"))
        for i in range(7):plant(m,-.735+i*.244,y+.045,z,.078,i+tier*4)
    printed_card(m,0,.515,.435,.64,.081,23)


def paint_counter(m):
    m.box((0,.10,0),(1.90,.20,.61),metal("charcoal"))
    m.box((0,.50,0),(1.98,.64,.64),paint("sagegreen"),.012)
    m.box((0,.84,0),(2.04,.057,.70),metal())
    for j in range(3):tin(m,.30+j*.205,.87,.074,paint(("cream","navy_1","terracotta")[j]))
    # Front-loading tint mixer with crossbar, two gripping pads and visible can.
    m.box((-.54,.94,.012),(.67,.14,.52),metal("grey"),.012)
    for x in (-.81,-.26):m.box((x,1.24,-.12),(.082,.60,.22),metal("navy_1"))
    m.box((-.54,1.51,-.074),(.66,.123,.35),paint("navy_1"),.016)
    round_stock(m,-.532,1.01,.035,[(0,.157,None),(.024,.157,None)],metal("charcoal"))
    tin(m,-.53,1.033,.035,paint("cream"))
    m.box((-.54,1.306,.034),(.31,.045,.29),metal("grey"))
    tube(m,(-.54,1.329,.034),(-.54,1.48,.034),.026,metal())
    printed_card(m,.52,.53,.328,.61,.30,18)


def hanging_shirt(m,col,hem):
    cloth=textile(col)
    previous=None
    for y,width,depth in ((hem,.169,.044),(hem+.065,.175,.048),(.98,.152,.058),(1.22,.177,.067),(1.326,.196,.061),(1.397,.064,.035)):
        ring=[]
        for i in range(14):
            angle=i*math.tau/14
            x,z=math.cos(angle),math.sin(angle)
            folds=1+.15*math.sin(x*12+y*2)
            ring.append(m.point((width*x,y,depth*z*folds),(x*.44,.08,z),cloth))
        if previous:
            for i in range(len(ring)):
                j=(i+1)%len(ring);m.tri(previous[i],previous[j],ring[j]);m.tri(previous[i],ring[j],ring[i])
        previous=ring
    for side in (-1,1):
        sleeve=[(.144,1.338),(.204,1.335),(.297,1.169),(.217,1.121),(.143,1.236)]
        flat_shape(m,[(x*side,y) for x,y in sleeve],0,.070,cloth)
        tube(m,(side*.215,1.123,.03),(side*.295,1.17,.03),.006,cloth,6)
    for y in (.96,1.07,1.18,1.29):m.box((0,y,.067),(.011,.011,.008),paint("cream"))
    tube(m,(-.056,1.398,.016),(0,1.35,.054),.008,cloth,6)
    tube(m,(0,1.35,.054),(.056,1.398,.016),.008,cloth,6)


def garment_rail(m):
    frame=metal("grey")
    for x in (-.81,.81):
        m.box((x,.038,0),(.12,.076,.68),frame,.012)
        tube(m,(x,.067,0),(x,1.57,0),.026,frame)
    tube(m,(-.84,1.55,0),(.84,1.55,0),.023,frame)
    # Hang each piece perpendicular to the rail. A quarter turn exposes shoulders and sleeves.
    for j,col in enumerate(("cream","sagegreen","navy_1","terracotta","paleblue","navy_1","cream","field_green")):
        first=len(m.v)
        cut=1 if j in (1,5,7) else 0
        hanging_shirt(m,col,.61+cut*.12)
        tube(m,(-.195,1.338,0),(0,1.443,0),.01,timber())
        tube(m,(0,1.443,0),(.195,1.338,0),.01,timber())
        tube(m,(0,1.443,0),(0,1.555,0),.006,frame)
        angle=math.radians(-53-j%3*7);cs,sn=math.cos(angle),math.sin(angle)
        rot=np.array([[cs,0,sn],[0,1,0],[-sn,0,cs]])
        for i in range(first,len(m.v)):
            m.v[i]=rot@np.asarray(m.v[i])+[-.63+j*.18,0,0]
            m.n[i]=rot@m.n[i]
    printed_card(m,.814,1.24,.042,.18,.155,19)
