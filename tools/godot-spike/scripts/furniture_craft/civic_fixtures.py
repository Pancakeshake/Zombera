"""Civic room fixtures in metres, built in the registered furniture swatches and palette."""

from models import metal, paint, polymer, textile, timber


def disc(m, x, y, z, radius, h, finish, sides=16):
    m.cylinder((x,y,z), [(0,radius,finish),(h,radius,finish)], finish, sides)


def four_legs(m, x, z, width, depth, h, stock, finish):
    for side in (-1, 1):
        for end in (-1, 1):
            m.box((x+side*width/2,h/2,z+end*depth/2),(stock,h,stock),finish)


def chair(m, x, z, sign, child=False):
    w, d, h = (.30,.28,.31) if child else (.40,.39,.45)
    frame = timber("wood_1") if child else metal("charcoal")
    four_legs(m,x,z,w*.74,d*.73,h,.035,frame)
    m.box((x,h,z),(w,.044,d),timber("wood_1"),.016)
    for side in (-1,1):
        m.box((x+side*w*.37,h+.12,z+sign*d*.38),(.033,.25,.034),frame)
    m.box((x,h+.21,z+sign*d*.40),(w,.13,.045),paint(("sagegreen","softyellow","paleblue")[(int(x*100)+sign)%3]) if child else timber("wood_1"),.015)


def book_stack(m):
    m.box((0,.11,0),(1.61,.16,.55),timber("brown_1"))
    m.box((0,.88,0),(1.59,1.55,.035),timber("wood_1"))
    for x in (-.8,.8):
        m.box((x,.86,0),(.048,1.72,.57),timber(),.006)
    colors=("navy_1","terracotta","sagegreen","tan","grey_green","brick_1","teal","brown_1")
    for shelf in range(4):
        y=.19+.365*shelf
        m.box((0,y,0),(1.61,.035,.57),timber())
        for sign in (-1,1):
            x=-.765
            for j in range(15):
                n=j+5*shelf+(1 if sign>0 else 0)
                w=.055+(7*n%6)*.009
                if j in (5,11): x+=.105
                h=.21+(n*11%9)*.012
                d=.17+(n%3)*.014
                z=sign*(d/2+.027)
                m.box((x+w/2,y+.018+h/2,z),(w,h,d),paint(colors[(n+n//4)%len(colors)]))
                if j%3==1:
                    m.box((x+w/2,y+.065,sign*(d+.030)),(w*.75,.022,.005),paint("cream"))
                x+=w+.008
    m.box((0,1.69,0),(1.66,.055,.60),timber("brown_1"),.008)


def reading_carrel(m):
    for x in (-.57,.57):
        m.box((x,.37,-.17),(.045,.74,.58),timber("wood_1"))
        m.box((x,.87,-.17),(.042,.35,.60),timber("wood_1"),.012)
    m.box((0,.73,-.18),(1.20,.050,.68),timber(),.012)
    m.box((0,.87,-.49),(1.17,.32,.045),textile("sagegreen"))
    chair(m,0,.34,1)
    for sign in (-1,1):
        m.box((sign*.103,.767,-.1),(.198,.02,.28),paint("cream"))
        for line in range(5):
            m.box((sign*.104,.780,-.18+line*.036),(.12-(line%2)*.025,.002,.006),paint("greige"))
    disc(m,.355,.756,-.31,.089,.024,metal("charcoal"))
    disc(m,.355,.780,-.31,.013,.26,metal("grey"))
    m.box((.30,1.04,-.31),(.29,.05,.10),metal("field_green"),.012)


def exam_couch(m):
    # Drawer pedestal, articulated upholstered patient support, roll and a tread fixed to the base.
    m.box((0,.095,-.09),(1.43,.19,.48),paint("grey_green"),.012)
    m.box((0,.395,-.09),(1.55,.47,.55),paint("cream"),.017)
    for x in (-.41,.39):
        for j in range(2):
            y=.286+.195*j
            m.box((x,y,.198),(.74,.178,.027),paint("white"),.008)
            m.box((x,y+.049,.222),(.19,.018,.034),metal("grey"),.003)
    m.box((0,.64,-.075),(1.89,.067,.66),metal("lightgray"),.012)
    m.pad((.235,.722,-.075),(1.40,.13,.66),paint("teal"),paint("sagegreen"))
    # Separate higher headrest and hygienic paper cover at the head of the couch.
    m.pad((-.704,.772,-.075),(.42,.19,.66),paint("teal"),paint("sagegreen"))
    m.box((-.704,.873,-.075),(.356,.008,.52),paint("white"),.002)
    m.box((.23,.082,.315),(.47,.14,.20),metal("grey"))
    m.box((.23,.161,.315),(.51,.036,.26),polymer("charcoal"),.005)
    for j in range(4):
        m.box((.23,.18,.225+j*.052),(.44,.006,.009),polymer("grey"))


def instrument_cart(m):
    for x in (-.25,.25):
        for z in (-.16,.16):
            disc(m,x,0,z,.045,.067,polymer("charcoal"))
            disc(m,x,.067,z,.014,.80,metal("grey"))
    for y in (.22,.57,.82):
        m.box((0,y,0),(.58,.035,.39),paint("lightgray"),.009)
        for z in (-.183,.183): m.box((0,y+.034,z),(.58,.053,.012),metal("lightgray"))
    m.box((-.106,.87,-.035),(.23,.075,.14),paint("mint"),.005)
    for i in range(2):
        x=.095+i*.081
        disc(m,x,.84,.05,.032,.099,polymer("cream"))
        disc(m,x,.939,.05,.034,.023,polymer("teal"))


def cafe_pair(m):
    disc(m,0,.012,0,.25,.045,metal("charcoal"))
    disc(m,0,.057,0,.042,.65,metal("charcoal"))
    disc(m,0,.707,0,.40,.037,timber("tan"),32)
    for sign in (-1,1):
        chair(m,0,sign*.56,sign)
        x,z=sign*.07,sign*.215
        disc(m,x,.745,z,.082,.009,paint("cream"))
        m.cylinder((x,.754,z),[(0,.032,None),(.069,.044,None),(.073,.044,None),(.069,.036,paint("brown_1"))],paint("cream"),16)
        m.box((x+.045,.795,z),(.041,.032,.013),paint("cream"),.004)
    m.box((.18,.80,0),(.085,.11,.017),paint("terracotta"))
    m.box((.18,.755,0),(.105,.017,.055),timber())


def cinema_row(m):
    m.box((0,.285,-.01),(2.26,.115,.09),metal("charcoal"))
    for x in (-.82,.82):
        m.box((x,.14,0),(.095,.28,.13),metal("grey"))
        m.box((x,.025,0),(.20,.05,.37),metal("charcoal"))
    for i in range(4):
        x=(i-1.5)*.56
        m.pad((x,.455,-.047),(.49,.14,.45),textile("brick_1"),textile("brown_1"))
        m.pad((x,.710,.171),(.48,.125,.52),textile("brick_1"),textile("rust_1"),lean=-84)
        m.box((x,.73,.256),(.445,.385,.035),polymer("charcoal"),.016)
    for i in range(5):
        x=(i-2)*.56
        m.box((x,.445,.017),(.045,.27,.15),metal("charcoal"))
        m.box((x,.601,0),(.070,.052,.37),polymer("dark"),.015)


def cinema_screen(m):
    for x in (-2.43,2.43):
        m.box((x,.24,0),(.065,.48,.09),metal("charcoal"))
        m.box((x,.024,0),(.26,.048,.34),metal("black_1"))
    m.box((0,1.43,0),(5.6,2.10,.13),textile("charcoal"))
    m.box((0,1.43,.074),(5.39,1.92,.025),paint("white"))


def activity_table(m):
    w,d=1.10,.63
    four_legs(m,0,0,w-.12,d-.12,.51,.048,timber())
    m.box((0,.53,0),(w,.045,d),timber("beige"),.024)
    for sign in (-1,1):
        for x in (-.29,.29):
            chair(m,x,sign*.447,sign,True)
    # Low trays of manipulatives and a sheet at each workstation.
    for x in (-.30,.27):
        m.box((x,.558,.08),(.26,.008,.18),paint("cream"))
    for i in range(5):
        m.box((-.42+i*.059,.578,.11-(i%3)*.051),(.029,.034,.029),paint(("teal","terracotta","softyellow")[i%3]))
    m.box((0,.567,-.145),(.32,.026,.15),timber("brown_1"))
    for i in range(3):
        disc(m,-.102+i*.098,.581,-.15,.028,.054,paint(("orange_1","blue_1","sagegreen")[i]),8)


CIVIC_PIECES = {
    "civic-book-stack": (book_stack, [1.66,1.72,.60]),
    "civic-reading-carrel": (reading_carrel, [1.20,1.07,1.06]),
    "civic-exam-couch": (exam_couch, [1.91,.88,.85]),
    "civic-instrument-cart": (instrument_cart, [.58,.962,.39]),
    "civic-cafe-pair": (cafe_pair, [.80,.855,1.51]),
    "civic-cinema-row": (cinema_row, [2.31,.96,.58]),
    "civic-cinema-screen": (cinema_screen, [5.60,2.48,.34]),
    "civic-activity-table": (activity_table, [1.10,.59,1.20]),
}
# Institutional and industrial modules enter the same rebuild as the original civic fixtures.
from civic_institution import INSTITUTION
from civic_industry import TRADE
CIVIC_PIECES.update({"civic-" + key: entry for key, entry in (INSTITUTION | TRADE).items()})
from civic_medical import MEDICAL
from civic_facility import FACILITY
CIVIC_PIECES.update({"civic-" + key: entry for key, entry in (MEDICAL | FACILITY).items()})
