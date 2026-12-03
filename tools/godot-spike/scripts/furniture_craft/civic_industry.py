"""Workshop, emergency, fitness and production equipment in metres."""
from models import metal, paint, polymer, timber, textile
from institution_parts import rod, ring


def turnout(m):
    from civic_fixtures import disc
    m.box((0,.095,0),(1.46,.19,.53),paint("charcoal"))
    m.box((0,.98,-.23),(1.44,1.72,.032),paint("grey_green"))
    for x in (-.72,0,.72):
        m.box((x,1.0,0),(.037,1.77,.56),paint("grey"))
    for y in (.25,1.51,1.85):
        m.box((0,y,0),(1.46,.036,.55),paint("grey"))
    for x in (-.36,.36):
        # Issued turnout coat, reflective bands, boots and helmets in open bays.
        m.box((x,1.02,-.07),(.36,.63,.18),textile("tan"),.018)
        for side in (-1,1):
            m.box((x+side*.207,1.00,-.04),(.084,.48,.12),textile("tan"),.011)
            m.box((x+side*.207,.87,.024),(.085,.044,.01),paint("softyellow"))
            m.box((x+side*.12,.37,.02),(.15,.22,.24),polymer("charcoal"),.018)
        m.box((x,.816,.027),(.35,.056,.014),paint("softyellow"))
        disc(m,x,1.536,0,.138,.024,paint("yellow_1"))
        m.cylinder((x,1.558,0),[(0,.112,None),(.061,.109,None),(.100,.075,None),(.115,.018,None)],paint("yellow_1"),12)


def workbench(m):
    from civic_fixtures import four_legs
    four_legs(m,0,0,1.47,.56,.88,.065,metal("charcoal"))
    m.box((0,.27,0),(1.52,.037,.56),paint("grey_green"))
    m.box((0,.91,0),(1.70,.076,.72),timber("tan"),.013)
    m.box((0,1.28,-.327),(1.62,.61,.04),paint("grey_green"))
    for i in range(6):
        x=-.53+i*.20
        rod(m,(x,1.17,-.296),(x,1.43,-.296),.013,metal("lightgray"))
        rod(m,(x,1.18,-.296),(x,1.10,-.296),.025,polymer("terracotta" if i%3==0 else "charcoal"))
    m.box((-.50,.996,.24),(.31,.09,.26),paint("blue_1"),.009)
    for z in (.14,.32):
        m.box((-.50,1.074,z),(.25,.11,.062),paint("blue_1"))
        m.box((-.50,1.131,z),(.26,.023,.056),metal("lightgray"))
    rod(m,(-.50,1.02,.32),(-.50,1.02,.45),.025,metal("lightgray"))
    rod(m,(-.625,1.02,.45),(-.375,1.02,.45),.012,metal("lightgray"))


def spin_bike(m):
    for z in (-.43,.47):
        rod(m,(-.26,.055,z),(.26,.055,z),.043,metal("charcoal"))
    rod(m,(0,.12,-.45),(0,.12,.48),.043,metal("charcoal"))
    rod(m,(0,.14,-.40),(0,.71,-.15),.041,paint("terracotta"))
    rod(m,(0,.71,-.15),(0,.31,.22),.033,paint("terracotta"))
    rod(m,(0,.31,.22),(0,1.03,.40),.030,metal("grey"))
    rod(m,(0,.67,-.17),(0,.89,-.21),.022,metal("grey"))
    m.pad((0,.925,-.24),(.226,.071,.31),polymer("charcoal"))
    rod(m,(-.058,.34,.23),(.058,.34,.23),.244,metal("grey"),24)
    rod(m,(-.069,.34,.23),(.069,.34,.23),.124,paint("charcoal"),16)
    rod(m,(-.18,1.03,.40),(.18,1.03,.40),.019,metal("grey"))
    for sign in (-1,1):
        rod(m,(sign*.18,1.03,.40),(sign*.18,1.10,.29),.021,polymer("charcoal"))
        m.box((sign*.14,.31+sign*.065,-.04),(.12,.032,.075),polymer("charcoal"))


def weight_rack(m):
    for x in (-.84,.84):
        m.box((x,.022,0),(.17,.044,.61),metal("charcoal"))
        rod(m,(x,.034,-.19),(x,.92,.11),.034,metal("grey"))
        rod(m,(x,.036,.23),(x,.92,.11),.034,metal("grey"))
    for tier in range(2):
        y=.36+tier*.42
        z=.10-tier*.19
        for d in (-.09,.09): m.box((0,y,z+d),(1.78,.051,.052),metal("grey"))
        for idx in range(5):
            x=(idx-2)*.321
            r=.067+(4-idx)*.009
            rod(m,(x,y+r,z-.17),(x,y+r,z+.17),.018,metal("lightgray"))
            for sign in (-1,1):
                rod(m,(x,y+r,z+sign*.097),(x,y+r,z+sign*.172),r,polymer("charcoal"),8)


def printing_press(m):
    from civic_fixtures import disc
    m.box((0,.11,0),(2.76,.22,1.02),paint("charcoal"))
    for i in range(3):
        x=(i-1)*.71
        m.box((x,.71,-.23),(.61,1.02,.48),paint("grey_green"),.022)
        for side in (-1,1):
            m.box((x+side*.24,1.14,.045),(.075,.47,.40),paint("mint"),.012)
        for j in range(2):
            y=1.00+.18*j
            rod(m,(x-.24,y,.076),(x+.24,y,.076),.088,polymer(("charcoal","blue_1","terracotta")[i]) if j else metal("grey"),16)
        m.box((x,.71,.172),(.60,.54,.45),paint("grey_green"),.012)
        m.box((x,.72,.404),(.47,.31,.025),paint("lightgray"))
    m.box((1.09,.66,0),(.57,.053,.76),metal("lightgray"))
    for j in range(4):
        m.box((1.09,.70+j*.026,0),(.43,.021,.60),paint("cream"))
    m.box((-1.14,1.0,0),(.23,.67,.36),paint("grey"))
    m.box((-1.14,1.35,.032),(.32,.18,.27),polymer("charcoal"),.009)
    m.box((-1.14,1.35,.17),(.24,.12,.010),paint("paleblue"))


def fermentation(m):
    from civic_fixtures import disc
    for x,z in ((-.43,.25),(.43,.25),(0,-.47)):
        rod(m,(x,.02,z),(x,.94,z),.043,metal("grey"))
        disc(m,x,0,z,.09,.030,metal("grey"))
    m.cylinder((0,.32,0),[(0,.103,None),(.07,.13,None),(.58,.57,None),(.70,.615,None),
        (1.63,.615,None),(1.74,.57,None),(1.91,.37,None),(1.99,.097,None)],metal("lightgray"),28)
    disc(m,0,2.30,0,.115,.050,metal("grey"))
    for j in range(2):
        disc(m,0,1.08+j*.62,0,.624,.035,metal("grey"))
    rod(m,(0,1.50,.56),(0,1.50,.63),.158,metal("grey"),20)
    rod(m,(0,1.50,.63),(0,1.50,.646),.116,paint("grey_green"),20)
    rod(m,(0,.40,.06),(0,.40,.64),.038,metal("grey"))
    rod(m,(0,.39,.48),(0,.52,.48),.012,metal("grey"))
    m.box((0,.53,.48),(.16,.022,.033),paint("terracotta"))
    rod(m,(.44,.50,.42),(.44,2.12,.42),.017,metal("lightgray"))
    rod(m,(.44,2.12,.42),(.30,2.12,.32),.017,metal("lightgray"))


def witness(m):
    from civic_fixtures import chair
    m.box((0,.14,0),(1.15,.28,.89),timber("tan"))
    for x in (-.53,.53):
        m.box((x,.57,.14),(.055,.62,.49),timber("wood_1"))
    m.box((0,.81,-.36),(1.10,.10,.085),timber("wood_1"))
    for x in (-.49,-.25,0,.25,.49):
        m.box((x,.56,-.36),(.04,.48,.04),timber("wood_1"))
    m.box((0,.47,.18),(.38,.34,.36),timber("wood_1"))
    m.box((0,.665,.18),(.43,.075,.39),textile("navy_1"))
    m.box((0,.88,.345),(.42,.39,.045),timber("tan"))


def lectern(m):
    m.box((0,.05,0),(.61,.10,.52),timber("brown_1"),.013)
    m.box((0,.56,0),(.26,.94,.23),timber("tan"),.010)
    m.box((0,1.06,0),(.64,.072,.43),timber("wood_1"),.011)
    for x in (-.117,.117):
        m.box((x,1.109,-.02),(.224,.023,.27),paint("cream"))
        for j in range(4): m.box((x,1.123,-.103+j*.05),(.124,.004,.006),paint("grey_green"))


def public_bench(m):
    for x in (-.85,.85):
        m.box((x,.232,0),(.08,.455,.43),timber("wood_1"))
    m.box((0,.465,0),(1.94,.09,.45),textile("field_green"),.024)
    m.box((0,.68,-.17),(1.94,.35,.062),timber("tan"),.012)
    for x in (-.90,.90):
        m.box((x,.53,-.17),(.065,.58,.072),timber("wood_1"))


TRADE = {
    "turnout-locker":(turnout,[1.46,1.87,.56]), "vise-bench":(workbench,[1.70,1.59,.82]),
    "spin-bike":(spin_bike,[.59,1.12,1.04]), "dumbbell-rack":(weight_rack,[1.80,1.01,.64]),
    "sheet-press":(printing_press,[2.76,1.45,1.02]), "fermenter":(fermentation,[1.25,2.35,1.29]),
    "public-bench":(public_bench,[1.94,.89,.45]), "witness-stand":(witness,[1.15,1.08,.89]), "lectern":(lectern,[.64,1.13,.52])
}
