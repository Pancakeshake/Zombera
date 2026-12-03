"""Education, hospitality, municipal and plant-room fixtures from registered shared surfaces."""
import math
from models import metal, paint, polymer, timber, textile
from institution_parts import rod
from civic_fixtures import chair, disc, four_legs


def computer_pod(m):
    four_legs(m,0,-.12,1.35,.52,.72,.047,metal("grey"))
    m.box((0,.747,-.12),(1.55,.049,.67),timber("beige"),.010)
    for x in (-.39,.39):
        chair(m,x,.40,1)
        m.box((x,.792,-.27),(.21,.031,.15),polymer("charcoal"))
        m.box((x,.89,-.282),(.041,.17,.044),metal("grey"))
        m.box((x,1.071,-.286),(.49,.29,.041),polymer("charcoal"),.009)
        m.box((x,1.074,-.261),(.447,.251,.01),paint("blue_1"))
        m.box((x,1.094,-.253),(.30,.134,.005),paint("paleblue"))
        m.box((x-.037,.789,.055),(.31,.028,.12),polymer("charcoal"))
        for j in range(4):m.box((x-.04,.806,.013+j*.026),(.264,.005,.006),paint("grey"))
        m.box((x+.17,.791,.059),(.05,.032,.077),polymer("grey"),.010)


def copier(m):
    for x in (-.283,.283):
        for z in (-.23,.23):disc(m,x,0,z,.044,.078,polymer("charcoal"))
    m.box((-.04,.43,0),(.64,.72,.59),paint("lightgray"),.019)
    for i in range(3):
        y=.20+i*.18
        m.box((-.04,y,.302),(.578,.151,.025),paint("cream"),.005)
        m.box((-.04,y+.039,.320),(.22,.024,.012),polymer("grey"))
    m.box((-.15,.85,-.08),(.43,.24,.45),polymer("charcoal"),.012)
    m.box((.223,.86,.015),(.16,.25,.57),paint("white"),.009)
    m.box((-.03,.99,-.03),(.70,.095,.62),paint("cream"),.011)
    m.box((-.10,1.065,-.074),(.49,.075,.43),paint("white"),.012)
    m.box((-.11,1.112,-.14),(.408,.028,.25),polymer("grey"))
    m.box((-.11,1.13,-.14),(.29,.008,.19),paint("cream"))
    m.box((.244,1.017,.274),(.17,.053,.16),polymer("charcoal"),.007)
    m.box((.244,1.047,.274),(.135,.009,.12),paint("paleblue"))
    m.box((-.315,.807,.014),(.35,.025,.38),polymer("grey"))
    m.box((-.316,.829,.014),(.261,.018,.29),paint("cream"))


def linen_cart(m):
    for x in (-.42,.42):
        for z in (-.22,.22):
            disc(m,x,0,z,.052,.079,polymer("charcoal"))
            rod(m,(x,.08,z),(x,1.22,z),.017,metal("grey"))
    for y in (.16,.53,.91):
        m.box((-.12,y,0),(.67,.035,.50),paint("cream"))
    for row in range(3):
        for i in range(2):
            for j in range(3):
                m.box((-.29+i*.30,.21+row*.375+j*.049,0),(.259,.042,.405),textile(("white","cream","paleblue")[row]),.011)
    m.box((.328,.60,0),(.23,.68,.42),textile("greige"),.019)
    rod(m,(.43,1.18,-.23),(.43,1.18,.23),.021,metal("grey"))


def linen_press(m):
    m.box((0,.07,0),(1.18,.14,.53),metal("grey"))
    for x in (-.54,.54):
        m.box((x,.47,0),(.18,.74,.51),paint("lightgray"),.016)
    rod(m,(-.46,.78,-.035),(.46,.78,-.035),.151,textile("cream"),24)
    m.box((0,.928,-.105),(1.11,.071,.25),paint("paleblue"),.012)
    m.box((0,.744,.242),(1.13,.035,.37),metal("lightgray"))
    m.box((-.12,.77,.231),(.61,.014,.34),textile("white"))
    m.box((.52,.87,.144),(.15,.061,.13),polymer("charcoal"))
    for i in range(2):disc(m,.485+i*.06,.902,.143,.018,.012,paint(("teal","terracotta")[i]))


def delegate_pair(m):
    four_legs(m,0,-.06,1.27,.48,.73,.052,timber("wood_1"))
    m.box((0,.78,-.05),(1.46,.063,.60),timber("tan"),.008)
    m.box((0,.54,-.31),(1.36,.41,.035),timber("wood_1"))
    for x in (-.37,.37):
        chair(m,x,.41,1)
        m.box((x,.821,-.034),(.24,.014,.23),paint("cream"))
        m.box((x,.858,-.234),(.19,.078,.022),metal("tan"))
        m.box((x+.114,.831,.053),(.06,.034,.066),polymer("charcoal"))
        rod(m,(x+.114,.842,.044),(x+.114,.968,.008),.009,polymer("charcoal"),6)
        rod(m,(x+.114,.968,.008),(x+.092,.992,-.037),.014,polymer("charcoal"),8)


def bier(m):
    # The closed six-sided shell is raised on a hardwood and brass display carriage.
    for x in (-.24,.24):
        for z in (-.62,.62):m.box((x,.237,z),(.065,.475,.067),timber("brown_1"))
    m.box((0,.47,0),(.63,.073,1.70),timber("tan"),.012)
    outline=[(-.20,-.86),(-.365,-.48),(-.255,.85),(.255,.85),(.365,-.48),(.20,-.86)]
    rings=[(.53,.86),(.57,.94),(.73,1.0),(.75,1.035),(.825,.91),(.854,.82)]
    for (h0,s0),(h1,s1) in zip(rings,rings[1:]):
        finish=timber("brown_1" if h0==.73 else "wood_1")
        for i,(x,z) in enumerate(outline):
            xx,zz=outline[(i+1)%len(outline)]
            norm=(z-zz,.25,xx-x)
            if norm[0]*(x+xx)+norm[2]*(z+zz)<0:norm=(-norm[0],norm[1],-norm[2])
            ids=[m.point((px*sc,h,pz*sc),norm,finish) for px,pz,h,sc in [(x,z,h0,s0),(xx,zz,h0,s0),(xx,zz,h1,s1),(x,z,h1,s1)]]
            m.tri(ids[0],ids[1],ids[2]);m.tri(ids[0],ids[2],ids[3])
    c=m.point((0,.854,0),(0,1,0),timber("tan"))
    face=[m.point((x*.82,.854,z*.82),(0,1,0),timber("tan")) for x,z in outline]
    for i,v in enumerate(face):m.tri(c,v,face[(i+1)%len(face)])
    for sign in (-1,1):
        for z in (-.35,.32):
            x=sign*(.338 if z<0 else .291)
            rod(m,(x,.64,z-.095),(x,.64,z+.095),.013,metal("tan"))
            for end in (-1,1):m.box((x*.97,.65,z+end*.11),(.044,.055,.037),metal("tan"))


def pump_skid(m):
    m.box((0,.085,0),(1.61,.17,1.13),metal("grey"),.009)
    for x in (-.43,.43):
        m.box((x,.224,-.15),(.43,.11,.64),metal("charcoal"))
        rod(m,(x,.403,-.48),(x,.403,-.04),.164,paint("teal"),16)
        for i in range(5):
            rod(m,(x,.403,-.39+i*.063),(x,.403,-.377+i*.063),.181,paint("grey_green"),16)
        rod(m,(x,.404,-.025),(x,.404,.201),.204,paint("teal"),20)
        rod(m,(x,.407,.20),(x,.407,.41),.077,metal("grey"))
        rod(m,(x,.407,.286),(x,.407,.315),.119,metal("lightgray"),12)
        rod(m,(x,.55,.09),(x,.788,.09),.035,metal("grey"))
        rod(m,(x,.79,.047),(x,.79,.125),.078,metal("grey"),16)
        rod(m,(x,.79,.126),(x,.79,.139),.064,paint("cream"),16)
        rod(m,(x,.79,.144),(x+.026,.82,.144),.005,polymer("charcoal"),6)
    rod(m,(-.71,.407,.44),(.71,.407,.44),.088,paint("blue_1"))
    for x in (-.70,.70):rod(m,(x-.018,.407,.44),(x+.018,.407,.44),.134,metal("grey"),16)


def tenpin_lane(m):
    # One continuous lane, approach to backstop, so the owning fitter can reserve its full run.
    m.box((0,.046,0),(1.49,.092,21.7),timber("tan"))
    for i in range(12):
        x=(i-5.5)*.088
        m.box((x,.096,0),(.087,.010,21.6),timber(("tan","beige","wood_1","beige")[i%4]))
    for x in (-.64,.64):
        m.box((x,.098,0),(.18,.012,21.63),polymer("grey"))
        m.box((x+math.copysign(.081,x),.129,0),(.022,.074,21.67),timber("brown_1"))
    m.box((0,.103,7.80),(1.055,.005,.052),paint("charcoal"))
    for i in range(7):
        x=(i-3)*.122
        z=4.1+abs(i-3)*.135
        vertices=[m.point((x+dx,.106,z+dz),(0,1,0),timber("brown_1")) for dx,dz in ((-.030,.061),(.030,.061),(0,-.060))]
        m.tri(*vertices)
    for row in range(4):
        for i in range(row+1):
            x=(i-row*.5)*.27;z=-9.14-row*.228
            m.cylinder((x,.10,z),[(0,.036,None),(.035,.049,None),(.078,.062,None),(.144,.053,None),
              (.236,.024,None),(.252,.026,paint("red")),(.266,.026,None),(.285,.023,paint("red")),
              (.31,.034,None),(.335,.032,None),(.36,.010,None)],paint("cream"),10)
    m.box((0,.44,-10.725),(1.49,.75,.21),paint("navy_1"),.01)
    for y in (.30,.53):m.box((0,y,-10.61),(1.32,.046,.018),paint("terracotta"))


FACILITY = {
    'computer-pod':(computer_pod,[1.55,1.24,1.04]),'faculty-copier':(copier,[.86,1.14,.65]),
    'linen-cart':(linen_cart,[.89,1.24,.51]),'flatwork-press':(linen_press,[1.29,.97,.71]),
    'delegate-console':(delegate_pair,[1.46,1.01,.98]),'viewing-bier':(bier,[.77,.86,1.80]),
    'pump-skid':(pump_skid,[1.61,.87,1.16]),'tenpin-lane':(tenpin_lane,[1.49,.82,21.70])
}
