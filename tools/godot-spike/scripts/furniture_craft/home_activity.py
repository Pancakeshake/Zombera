"""Household work, recreation, mobility and bathing assemblies. Front faces local +Z."""
import math
from institution_parts import ring
from retail_stock import tube
from models import metal, paint, polymer, textile, timber


def bike(m):
    # A full step-through bicycle leans against an anchored inverted-U rack.
    for x in (-.54,.54):
        ring(m,x,.335,.021,.331,.300,.040,polymer(),polymer())
        ring(m,x,.335,.021,.301,.287,.027,metal(),metal())
        for i in range(12):
            a=math.tau*i/12
            tube(m,(x,.335,.021),(x+.287*math.cos(a),.335+.287*math.sin(a),.021),.004,metal(),5)
    crank=(-.105,.32,.034);seat=(-.28,.71,.034);head=(.389,.70,.034)
    for a,b,color in [((-.54,.335,.034),crank,"teal"),((-.54,.335,.034),seat,"teal"),(seat,crank,"teal"),
                      (crank,head,"teal"),(seat,(.302,.625,.034),"teal"),(head,(.54,.335,.034),"grey"),
                      (head,(.374,.85,.034),"grey"),((-.28,.71,.034),(-.33,.83,.034),"grey")]:
        tube(m,a,b,.022,metal(color),8)
    m.box((-.345,.837,.034),(.205,.045,.12),polymer(),.013)
    tube(m,(.372,.855,-.138),(.372,.855,.198),.016,metal(),8)
    for z in (-.145,.195):m.box((.393,.855,z),(.103,.035,.035),polymer(),.007)
    ring(m,-.104,.319,.070,.094,.078,.026,metal("grey"),metal())
    tube(m,(-.104,.319,.095),(-.165,.237,.102),.013,metal(),6)
    m.box((-.165,.235,.146),(.083,.020,.089),polymer())
    for x in (-.28,.28):
        m.box((x,.028,-.171),(.134,.051,.17),metal("grey"))
        tube(m,(x,.039,-.17),(x,.765,-.17),.028,metal(),8)
    tube(m,(-.28,.765,-.17),(.28,.765,-.17),.029,metal(),8)


def workbench(m):
    for x in (-.66,.66):
        for z in (-.238,.238):m.box((x,.43,z),(.061,.86,.06),metal("grey_green"))
    m.box((0,.865,0),(1.47,.085,.58),timber("wood_1"),.009)
    m.box((0,1.206,-.265),(1.40,.594,.043),timber("tan"))
    for ix in range(14):
        for iy in range(4):
            m.box((-.62+.095*ix,.97+.145*iy,-.241),(.014,.015,.006),paint("brown_1"))
    for i in range(4):
        x=-.53+i*.134
        tube(m,(x,1.10,-.210),(x+.022,1.335,-.210),.011,metal(),6)
        m.box((x,1.072,-.210),(.045,.095,.035),polymer(("red","charcoal")[i%2]),.007)
    for i in range(3):
        x=.11+i*.126
        tube(m,(x,1.038,-.215),(x,1.27,-.215),.015,metal(),6)
        ring(m,x,1.284,-.215,.032,.015,.019,metal(),metal())
    m.box((-.386,.386,0),(.48,.561,.409),paint("grey_green"),.008)
    for i in range(3):
        m.box((-.386,.199+i*.175,.212),(.440,.145,.018),paint("sage_drab"))
        m.box((-.386,.227+i*.175,.228),(.181,.017,.025),metal())
    m.box((.432,.944,.145),(.282,.080,.199),metal("navy_1"),.009)
    for x in (.349,.510):
        m.box((x,1.010,.139),(.067,.128,.163),metal("navy_1"),.007)
        m.box((x,1.080,.139),(.080,.023,.172),metal())
    tube(m,(.484,.99,.146),(.636,.99,.146),.018,metal(),8)
    tube(m,(.630,.932,.146),(.630,1.057,.146),.010,metal(),8)


def easel(m):
    for side in (-1,1):
        tube(m,(side*.36,.023,.124),(side*.148,1.56,-.101),.030,timber(),6)
    tube(m,(0,.018,-.40),(0,1.53,-.107),.032,timber("brown_1"),6)
    m.box((0,1.045,-.059),(.66,.69,.045),timber("brown_1"))
    m.box((0,1.052,-.032),(.625,.651,.015),textile("cream"))
    m.box((0,1.122,-.019),(.566,.419,.010),paint("paleblue"))
    m.box((0,.917,-.011),(.566,.178,.009),paint("sagegreen"))
    for x,y,w,h,c in [(-.175,1.034,.171,.056,"grey_green"),(-.018,.998,.16,.098,"olive_drab"),
                        (.127,.971,.149,.158,"terracotta"),(.168,1.066,.118,.036,"brown_1")]:
        m.box((x,y,-.004),(w,h,.010),paint(c))
    m.box((0,.679,.025),(.82,.045,.14),timber())
    for i,c in enumerate(("blue","red","softyellow")):
        x=-.28+i*.073
        m.cylinder((x,.703,.034),[(0,.029,paint(c)),(.061,.029,paint(c)),(.071,.026,metal())],metal(),9)
    tube(m,(.243,.704,.047),(.28,.901,.047),.008,timber(),6)


def piano(m):
    m.box((0,.658,-.176),(1.36,1.29,.325),timber("brown_1"),.013)
    m.box((0,.232,.006),(1.23,.412,.233),timber("wood_1"))
    m.box((0,.997,-.010),(1.25,.41,.048),timber("wood_1"),.005)
    m.box((0,1.329,-.174),(1.40,.051,.39),timber("brown_1"),.008)
    m.box((0,.703,.094),(1.38,.080,.268),timber("brown_1"),.009)
    for i in range(35):
        x=(i-17)*.034
        m.box((x,.765,.105),(.032,.044,.180),paint("cream"))
        if i%7 in (0,1,3,4,5) and i<34:
            m.box((x+.017,.794,.069),(.022,.034,.110),polymer("charcoal"))
    for x in (-.645,.645):
        m.box((x,.359,.168),(.078,.647,.087),timber("brown_1"))
        m.box((x,.043,.094),(.125,.072,.289),timber("brown_1"),.007)
    for x in (-.061,0,.061):m.box((x,.102,.120),(.023,.019,.131),metal("tan"),.005)
    for x in (-.25,.25):
        for z in (.135,.300):m.box((x,.235,z),(.039,.456,.039),timber("brown_1"))
    m.box((0,.476,.216),(.579,.085,.225),textile("charcoal"),.018)


def treadmill(m):
    m.box((0,.132,.006),(.75,.164,1.48),metal("grey"),.018)
    m.box((0,.218,.073),(.53,.022,1.26),polymer("charcoal"),.006)
    for side in (-1,1):
        m.box((side*.329,.225,.067),(.071,.028,1.327),polymer("grey"))
        tube(m,(side*.304,.233,-.516),(side*.285,1.011,-.44),.035,metal(),8)
        tube(m,(side*.286,.985,-.438),(side*.284,.881,-.028),.028,polymer(),8)
    m.box((0,.309,-.626),(.707,.199,.216),polymer("grey_green"),.026)
    m.box((0,1.055,-.450),(.603,.182,.117),polymer("charcoal"),.016)
    m.box((0,1.066,-.387),(.289,.118,.014),polymer("navy_1"))
    for i,v in enumerate((.04,.065,.035,.078,.056)):
        m.box((-.105+i*.047,1.025+v*.5,-.376),(.023,v,.007),paint("mint"))
    m.box((.216,1.025,-.380),(.061,.033,.007),paint("red"))


def transfer_shower(m):
    m.box((0,.015,0),(1.04,.030,.85),paint("lightgray"),.006)
    m.box((0,1.01,-.408),(1.04,2.00,.035),paint("paleblue"))
    m.box((-.509,.940,-.059),(.031,1.86,.72),paint("cream"))
    for x in (-.355,.315):
        tube(m,(x,.949,-.382),(x,.949,-.306),.022,metal(),8)
    tube(m,(-.354,.949,-.306),(.315,.949,-.306),.026,metal(),10)
    tube(m,(.315,.949,-.306),(.315,1.423,-.306),.026,metal(),10)
    tube(m,(-.440,.745,-.315),(-.440,.745,.201),.026,metal(),10)
    for z in (-.314,.201):tube(m,(-.491,.745,z),(-.44,.745,z),.023,metal())
    for x in (-.294,-.063):
        tube(m,(x,.207,-.375),(x,.457,-.031),.022,metal(),8)
    for i in range(5):
        m.box((-.176,.477,-.266+i*.064),(.385,.036,.055),timber("beige"),.006)
    tube(m,(.139,1.077,-.369),(.139,1.853,-.369),.012,metal())
    tube(m,(.139,1.702,-.363),(.180,1.831,-.307),.021,polymer("white"))
    m.box((.182,1.839,-.302),(.092,.074,.051),metal(),.010)
    m.box((.096,.837,-.375),(.183,.052,.045),metal(),.005)
    m.box((.188,.034,.166),(.089,.008,.098),metal())
    for i in range(4): m.box((.158+i*.020,.040,.166),(.006,.004,.067),polymer())


def play_shelf(m):
    m.box((0,.312,-.119),(.62,.611,.026),timber("wood_1"))
    for x in (-.296,.296,0):
        m.box((x,.269,0),(.028,.509,.269),timber("beige"))
    for y in (.049,.278,.532):
        m.box((0,y,0),(.624,.029,.288),timber("wood_1"))
    for i,c in enumerate(("teal","terracotta","softyellow","sagegreen")):
        m.box((-.25+i*.050,.143,.013),(.043,.13+i*.012,.139),paint(c))
    m.box((.148,.136,.014),(.204,.136,.185),polymer("sagegreen"),.010)
    m.box((.148,.154,.109),(.061,.028,.005),paint("cream"))
    for i,c in enumerate(("navy_1","terracotta","olive_drab")):
        m.box((-.18+i*.138,.338,.023),(.085,.087,.084),timber(c),.005)
    for i,c in enumerate(("teal","softyellow","terracotta")):
        x=.149
        m.cylinder((x,.549+i*.045,.013),[(0,.085-.015*i,paint(c)),(.045,.085-.015*i,paint(c))],paint(c),14)
    for x in (-.196,-.095):
        m.box((x,.591,.024),(.082,.081,.081),timber("tan"),.004)


ACTIVITY = {
    "home-cycle-rack":(bike,(1.75,.90,.40)), "home-repair-bench":(workbench,(1.47,1.51,.58)),
    "home-easel":(easel,(.82,1.55,.55)), "home-upright-piano":(piano,(1.4,1.36,.714)),
    "home-treadmill":(treadmill,(.75,1.15,1.49)), "home-transfer-shower":(transfer_shower,(1.04,2.01,.85)),
    "home-play-shelf":(play_shelf,(.624,.69,.288)),
}
