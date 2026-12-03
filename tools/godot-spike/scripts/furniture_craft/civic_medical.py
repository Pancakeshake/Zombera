"""Healthcare furniture with shaped patient supports, accessible working sides and closed cabinetry."""
from models import metal, paint, polymer, timber, textile
from institution_parts import rod
from civic_fixtures import disc


def wheel(m,x,z,r=.07):
    rod(m,(x-.028,r,z),(x+.028,r,z),r,polymer("charcoal"),12)
    m.box((x,r*1.8,z),(.046,r,.047),metal("grey"))


def arm(m,points,r,finish):
    for a,b in zip(points,points[1:]): rod(m,a,b,r,finish,12)


def dental(m):
    m.box((-.12,.053,0),(.71,.106,1.08),paint("lightgray"),.015)
    m.box((-.12,.32,.04),(.29,.48,.38),paint("cream"),.03)
    m.pad((-.12,.652,.08),(.54,.15,.57),paint("teal"))
    m.pad((-.12,.485,.54),(.43,.095,.57),paint("teal"),lean=24)
    m.pad((-.12,.90,-.33),(.48,.12,.74),paint("teal"),lean=-56)
    m.pad((-.12,1.20,-.60),(.29,.11,.27),paint("mint"),lean=-48)
    for x in (-.39,.15):
        arm(m,[(x,.55,.11),(x,.78,.11),(x,.78,-.11)],.022,metal("grey"))
        m.box((x,.788,-.015),(.062,.035,.23),paint("cream"),.008)
    x=.33
    m.box((x,.43,-.30),(.26,.72,.40),paint("white"),.022)
    disc(m,x,.79,-.27,.135,.05,paint("paleblue"))
    arm(m,[(x,.72,-.42),(x,1.49,-.42),(.15,1.65,-.42),(-.075,1.58,-.37)],.024,metal("lightgray"))
    m.box((-.12,1.55,-.36),(.32,.088,.14),paint("cream"),.025)
    m.box((-.12,1.501,-.36),(.234,.018,.100),paint("softyellow"))
    rod(m,(.30,.82,-.17),(.31,.86,.12),.019,metal("grey"))
    m.box((.315,.873,.16),(.32,.025,.23),metal("lightgray"),.006)


def kennel(m):
    # One large lower enclosure and two independent upper carriers.
    m.box((0,.10,0),(1.65,.20,.71),paint("grey_green"))
    m.box((0,.85,-.34),(1.62,1.45,.035),paint("mint"))
    for x in (-.83,.83):
        m.box((x,.86,0),(.046,1.47,.72),paint("lightgray"))
    for y in (.21,.85,1.55):m.box((0,y,0),(1.66,.041,.72),metal("lightgray"))
    m.box((0,1.17,0),(.039,.66,.72),metal("lightgray"))
    for x,y,w,h in ((0,.52,1.58,.57),(-.415,1.20,.75,.61),(.415,1.20,.75,.61)):
        for edge in (-1,1):
            m.box((x+edge*w/2,y,.34),(.025,h,.026),metal("grey"))
            m.box((x,y+edge*h/2,.34),(w,.025,.026),metal("grey"))
        n=int(w/.108)
        for i in range(n):rod(m,(x+(i-(n-1)*.5)*.107,y-h/2,.335),(x+(i-(n-1)*.5)*.107,y+h/2,.335),.007,metal("grey"),6)
        m.box((x+w*.39,y,.359),(.085,.031,.016),metal("tan"))
        m.box((x-w*.30,y+h*.35,.357),(.11,.062,.013),paint("cream"))
        m.box((x,y-h*.44,-.04),(w*.68,.038,.40),textile("sagegreen"),.013)


def stretcher(m):
    for x in (-.26,.26):
        for z in (-.64,.64):wheel(m,x,z)
        arm(m,[(x,.15,-.64),(x,.69,.63)],.029,paint("yellow_1"))
        arm(m,[(x,.15,.64),(x,.69,-.63)],.029,paint("yellow_1"))
        rod(m,(x,.68,-.87),(x,.68,.87),.023,metal("grey"))
        arm(m,[(x,.69,-.40),(x,.85,-.40),(x,.85,.30),(x,.69,.30)],.017,metal("grey"))
    m.box((0,.70,0),(.61,.057,1.82),polymer("charcoal"),.012)
    m.pad((0,.773,.14),(.575,.117,1.50),paint("terracotta"))
    m.pad((0,.818,-.72),(.54,.124,.27),paint("cream"))
    for z in (-.34,.39):m.box((0,.841,z),(.56,.018,.07),polymer("charcoal"))


def theatre(m):
    m.box((0,.08,0),(.68,.15,1.23),metal("lightgray"),.022)
    for y,w,d,h in ((.31,.35,.53,.39),(.57,.29,.42,.20),(.715,.33,.87,.11)):
        m.box((0,y,0),(w,h,d),metal("grey"),.013)
    for z,d in ((-.731,.32),(-.283,.53),(.214,.42),(.666,.41)):
        m.pad((0,.828,z),(.50,.107,d),paint("grey_green"))
    m.pad((0,.899,-.75),(.277,.073,.23),paint("cream"))
    for x in (-.27,.27):rod(m,(x,.753,-.61),(x,.753,.67),.017,metal("grey"))
    # Freestanding articulating surgical light with five recessed lenses.
    disc(m,.64,0,-.60,.225,.055,paint("lightgray"))
    arm(m,[(.64,.056,-.60),(.64,1.76,-.60),(.46,1.98,-.60),(.08,1.92,-.38)],.026,paint("cream"))
    disc(m,.08,1.842,-.38,.204,.081,paint("cream"),20)
    for x,z in ((0,0),(.096,.046),(-.096,.046),(.06,-.081),(-.06,-.081)):
        disc(m,.08+x,1.831,-.38+z,.042,.012,paint("paleblue"),10)


def scrub(m):
    m.box((0,.61,-.17),(1.50,.13,.23),metal("grey"),.008)
    for x in (-.54,.54):m.box((x,.71,-.10),(.046,.35,.36),metal("grey"))
    m.box((0,.86,-.02),(1.48,.036,.46),metal("lightgray"))
    for z in (-.249,.208):m.box((0,.948,z),(1.52,.158,.033),metal("lightgray"))
    for x in (-.744,.744):m.box((x,.94,-.021),(.035,.18,.46),metal("lightgray"))
    m.box((0,1.21,-.264),(1.52,.49,.027),paint("mint"))
    for x in (-.39,.39):
        disc(m,x,.88,-.021,.032,.008,polymer("charcoal"))
        arm(m,[(x,1.15,-.259),(x,1.20,-.168),(x,1.20,-.035),(x,1.149,-.035)],.017,metal("grey"))
        m.box((x+.16,1.28,-.218),(.086,.17,.061),paint("cream"),.009)
        m.box((x+.16,.79,.236),(.20,.09,.020),paint("grey_green"))


def inpatient(m):
    for x in (-.39,.39):
        for z in (-.77,.77): wheel(m,x,z,.064)
    m.box((0,.27,0),(.59,.26,1.35),metal("lightgray"),.022)
    m.box((0,.51,0),(.91,.105,1.94),paint("cream"),.017)
    m.pad((0,.613,.03),(.86,.17,1.87),textile("cream"))
    m.pad((0,.721,.27),(.882,.085,1.31),textile("paleblue"))
    m.pad((0,.737,-.67),(.52,.12,.31),textile("white"))
    for sign in (-1,1):
        m.box((0,.68,sign*.96),(.90,.39,.055),paint("lightgray"),.023)
        m.box((0,.78,sign*.99),(.50,.095,.018),paint("mint"),.006)
        x=sign*.45
        arm(m,[(x,.53,-.56),(x,.83,-.56),(x,.83,-.04),(x,.53,-.04)],.020,metal("lightgray"))
    # Cantilever tray runs over the mattress from one open side.
    m.box((.49,.087,.40),(.23,.045,.42),metal("grey"))
    rod(m,(.55,.11,.40),(.55,.91,.40),.027,metal("lightgray"))
    m.box((.30,.944,.40),(.64,.042,.38),timber("tan"),.009)
    disc(m,.41,.968,.42,.044,.074,polymer("cream"))


def nursing(m):
    m.box((0,.10,0),(1.39,.20,.52),paint("grey_green"))
    m.box((0,.54,0),(1.48,.72,.59),paint("lightgray"),.011)
    m.box((0,.918,0),(1.55,.054,.65),timber("beige"),.011)
    for x in (-.47,0,.47):
        m.box((x,.57,.306),(.43,.50,.026),paint("mint"))
        m.box((x,.745,.329),(.14,.014,.031),metal("grey"))
    m.box((-.31,.984,0),(.21,.045,.15),polymer("charcoal"))
    m.box((-.31,1.115,-.022),(.040,.238,.040),metal("grey"))
    m.box((-.31,1.275,-.035),(.48,.31,.047),polymer("charcoal"),.008)
    m.box((-.31,1.275,-.007),(.431,.255,.01),paint("paleblue"))
    for j in range(4):m.box((-.32,1.35-j*.047,0),(.30-.036*(j%3),.010,.005),paint("teal"))
    for i in range(5):
        x=.20+i*.064
        m.box((x,1.104,-.05),(.054,.30,.21),paint(("sagegreen","navy_1","terracotta")[i%3]))
        m.box((x,1.162,.059),(.035,.051,.008),paint("cream"))
    m.box((-.27,.951,.195),(.34,.019,.12),polymer("charcoal"))


MEDICAL = {
    'dental-unit':(dental,[.97,1.66,1.62]), 'holding-kennel':(kennel,[1.70,1.58,.72]),
    'stretcher-dock':(stretcher,[.63,.89,1.83]), 'theatre-table':(theatre,[1.15,2.01,1.88]),
    'scrub-trough':(scrub,[1.52,1.46,.54]), 'ward-bed':(inpatient,[1.11,.99,2.00]),
    'chart-station':(nursing,[1.55,1.44,.65])
}
