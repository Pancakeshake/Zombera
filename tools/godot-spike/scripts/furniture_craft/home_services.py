"""Shared-material service fittings for resident rooms. Positive Z faces the approach."""
import math
from models import paint, metal, timber, polymer, textile
from retail_stock import tube, round_stock
from institution_parts import ring


def chassis_leg(m,x,z,h,finish=metal("grey")):
    m.box((x,h*.5,z),(.045,h,.045),finish)


def tray(m,x,y,z,w,d,h,finish):
    m.box((x,y,z),(w,.022,d),finish)
    for side in (-1,1):
        m.box((x+side*(w-.024)/2,y+h/2,z),(.024,h,d),finish)
        m.box((x,y+h/2,z+side*(d-.024)/2),(w-.045,h,.024),finish)


def pram(m):
    for z,r in [(-.260,.137),(.309,.099)]:
        tube(m,(-.243,r,z),(.243,r,z),.019,metal())
        for side in (-1,1):
            x=side*.241
            tube(m,(x-.026,r,z),(x+.026,r,z),r,polymer(),15)
            tube(m,(x-.028,r,z),(x+.028,r,z),r*.51,metal("grey"),12)
    for x in (-.195,.195):
        tube(m,(x,.138,-.266),(x,.647,.219),.021,metal())
        tube(m,(x,.099,.312),(x,.768,-.285),.019,metal("grey"))
        tube(m,(x,.766,-.285),(x,.963,-.364),.020,metal())
        tube(m,(x,.484,.111),(x,.618,.253),.024,polymer("charcoal"))
    tube(m,(-.217,.963,-.364),(.217,.963,-.364),.026,polymer("charcoal"))
    m.box((0,.320,0),(.337,.084,.382),textile("charcoal"),.013)
    m.box((0,.510,.025),(.378,.080,.306),textile("sagegreen"),.014)
    for i in range(4):
        m.box((0,.55+.052*i,-.122-.019*i),(.368,.063,.057),textile("sagegreen"),.008)
    m.box((0,.416,.228),(.337,.047,.151),polymer("grey"))
    # The folding hood follows an arch over the rear half of the seat.
    for i in range(10):
        a,b=math.pi*i/20,math.pi*(i+1)/20
        pts=[]
        for width,angle in [(-.214,a),(.214,a),(.214,b),(-.214,b)]:
            c,s=math.cos(angle),math.sin(angle)
            pts.append(m.point((width,.654+.214*s,-.113-.169*c),(0,s,-c),textile("sage_drab")))
        m.tri(pts[0],pts[1],pts[2]);m.tri(pts[0],pts[2],pts[3])
    for side in (-1,1):
        x=.211*side
        tube(m,(x,.637,-.118),(x,.863,-.114),.012,polymer("grey"))
    tube(m,(-.205,.624,.247),(.205,.624,.247),.019,polymer("charcoal"))


def tenant_lockers(m):
    m.box((0,.07,0),(1.21,.14,.403),metal("grey"))
    m.box((0,.894,-.019),(1.26,1.54,.437),metal("grey_green"),.011)
    for i in range(3):
        x=(i-1)*.409
        m.box((x,.887,.213),(.388,1.473,.027),paint("sage_drab"))
        for y in (.297,1.25):
            for j in range(4):
                m.box((x,y+j*.047,.230),(.244,.018,.008),metal("charcoal"))
        m.box((x+.116,.851,.239),(.052,.119,.028),metal())
        m.box((x+.117,.873,.255),(.023,.031,.007),polymer())
        m.box((x,.998,.232),(.114,.054,.009),paint("cream"))
        # Punched door numbers use broad vertical bars that read at room distance.
        for j in range(i+1):m.box((x-.029+j*.026,1.0,.241),(.012,.025,.006),paint("charcoal"))


def mop_sink(m):
    tray(m,-.18,.104,.038,.59,.493,.18,paint("lightgray"))
    m.box((-.18,.094,.038),(.551,.177,.443),paint("lightgray"))
    m.box((-.113,.122,.089),(.105,.009,.105),metal("grey"))
    m.box((-.185,.79,-.196),(.643,1.20,.037),paint("paleblue"))
    tube(m,(-.221,.690,-.166),(-.221,.690,-.032),.020,metal())
    tube(m,(-.221,.688,-.032),(-.221,.622,-.032),.020,metal())
    for x in (-.335,-.081):
        m.box((x,.679,-.157),(.057,.045,.039),polymer("teal"))
    m.box((.30,1.15,-.171),(.378,.071,.054),timber())
    for x,c in ((.21,"grey_green"),(.38,"blue_1")):
        tube(m,(x,.181,.115),(x,1.35,-.119),.015,metal("beige"))
        if x<.3:
            m.box((x,.172,.115),(.144,.043,.084),polymer("grey"))
            for j in range(6):
                tube(m,(x-.058+j*.021,.159,.111),(x-.073+j*.029,.044,.152),.014,textile("cream"),5)
        else:m.box((x,.141,.10),(.186,.087,.073),polymer(c),.010)


def hot_water(m):
    shell=paint("greige")
    round_stock(m,-.119,.050,0,[(0,.222,None),(.042,.246,None),(.094,.254,None),(1.36,.254,None),
               (1.407,.241,None),(1.435,.203,None)],shell,24)
    for y in (.269,1.229):round_stock(m,-.119,y,0,[(0,.257,None),(.025,.257,None)],metal("grey"),24)
    m.box((-.117,.803,.248),(.152,.206,.022),paint("white"),.007)
    m.box((-.117,.839,.268),(.093,.059,.008),polymer("navy_1"))
    for x in (-.159,-.114,-.074):m.box((x,.756,.267),(.021,.018,.009),paint("grey_green"))
    for i,(x,c) in enumerate([(.224,"red"),(.297,"blue")]):
        tube(m,(x,.053,-.142),(x,1.616,-.142),.022,metal("tan"))
        tube(m,(x,1.58,-.142),(x-.305,1.58,-.142),.022,metal("tan"))
        tube(m,(x-.305,1.58,-.142),(x-.305,1.485,-.142),.021,metal("tan"))
        m.box((x,.956+i*.194,-.095),(.105,.020,.062),paint(c))
    m.box((-.123,.038,0),(.486,.071,.459),metal("charcoal"),.008)


def potting(m):
    for x in (-.538,.538):
        for z in (-.217,.217):chassis_leg(m,x,z,.85,timber("brown_1"))
    for i in range(6):m.box((-.462+i*.185,.323,0),(.17,.039,.463),timber())
    m.box((0,.844,0),(1.18,.060,.54),timber("beige"),.006)
    m.box((0,1.008,-.247),(1.18,.30,.035),timber("wood_1"))
    clay=paint("terracotta")
    for x,y,z,sz in ((-.40,.873,.038,.11),(-.122,.873,.061,.087),(-.29,.345,.019,.102)):
        round_stock(m,x,y,z,[(0,sz*.61,None),(.023,sz*.68,None),(.133,sz,None),(.146,sz*1.09,None),(.166,sz*1.09,None)],clay,12)
        round_stock(m,x,y+.163,z,[(0,sz*.87,None),(.006,sz*.85,None)],timber("brown_1"),12)
    m.box((.301,.914,.047),(.331,.077,.228),polymer("grey_green"))
    for x in (.208,.302,.394):
        for z in (-.006,.078):
            tube(m,(x,.95,z),(x+.013,1.04,z),.006,paint("field_green"),5)
            tube(m,(x+.006,.982,z),(x-.023,1.013,z+.006),.011,paint("sagegreen"),5)
    m.box((.022,.455,.017),(.316,.214,.259),textile("tan"),.014)


SERVICES={
    "home-pram-bay":(pram,(.56,1.00,.85)), "home-tenant-lockers":(tenant_lockers,(1.26,1.67,.47)),
    "home-mop-sink":(mop_sink,(1.02,1.38,.55)), "home-hot-water":(hot_water,(.75,1.64,.51)),
    "home-potting":(potting,(1.18,1.16,.54)),
}
