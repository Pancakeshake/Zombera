"""Education, civic services and ceremonial furniture fitted to authored public rooms."""
from models import metal, paint, polymer, textile, timber
from institution_parts import rod, stand, ring, panel_lines


def student_pair(m):
    from civic_fixtures import chair, four_legs
    four_legs(m,0,-.10,1.11,.48,.72,.038,metal("grey"))
    m.box((0,.735,-.10),(1.26,.044,.57),timber("beige"),.008)
    for x in (-.32,.32):
        chair(m,x,.32,1)
        m.box((x,.764,-.07),(.23,.014,.28),paint("cream"))
        m.box((x-.115,.772,-.07),(.014,.018,.28),paint("teal"))
        m.box((x+.08,.775,-.03),(.008,.009,.13),paint("terracotta"))


def teaching_board(m):
    for x in (-.84,.84):
        stand(m,x,0,1.52,.31)
    m.box((0,1.32,0),(2.08,1.03,.066),metal("grey"),.008)
    m.box((0,1.32,.038),(2.00,.94,.016),paint("field_green"))
    m.box((0,.81,.077),(2.06,.035,.13),metal("lightgray"))
    for a,b in [((-.8,1.09,.052),(-.8,1.65,.052)),((-.8,1.09,.052),(-.13,1.09,.052)),((-.75,1.13,.052),(-.19,1.55,.052))]:
        rod(m,a,b,.009,paint("white"),6)
    for j in range(3):
        m.box((.43,1.55-.13*j,.052),(.64-.12*j,.014,.006),paint("cream"))


def wet_bench(m):
    from civic_fixtures import disc
    m.box((0,.08,0),(1.78,.16,.75),paint("grey_green"))
    m.box((0,.425,0),(1.87,.55,.80),paint("paleblue"),.014)
    for x in (-.47,.47):
        m.box((x,.49,.411),(.875,.58,.029),paint("lightgray"),.005)
        rod(m,(x-.07,.69,.447),(x+.07,.69,.447),.013,metal("grey"))
    # Countertop is physically open above the pressed bowl. The drain lies below the lip.
    x,z=-.43,-.06
    cut_x,cut_z=.26,.205
    for lo,hi in ((-.99,x-cut_x),(x+cut_x,.99)):
        m.box(((lo+hi)/2,.854,0),(hi-lo,.060,.92),polymer("charcoal"))
    for lo,hi in ((-.46,z-cut_z),(z+cut_z,.46)):
        m.box((x,.854,(lo+hi)/2),(cut_x*2,.060,hi-lo),polymer("charcoal"))
    m.box((x,.725,z),(.43,.016,.32),metal("lightgray"))
    rim=[(-1,-1),(1,-1),(1,1),(-1,1)]
    for i,(sx,sz) in enumerate(rim):
        tx,tz=rim[(i+1)%4]
        normal=(-(sx+tx)*.5,.30,-(sz+tz)*.5)
        corners=[(sx,sz,.884,cut_x,cut_z),(tx,tz,.884,cut_x,cut_z),
                 (tx,tz,.733,.215,.16),(sx,sz,.733,.215,.16)]
        ids=[m.point((x+kx*w,y,z+kz*d),normal,metal("lightgray")) for kx,kz,y,w,d in corners]
        m.tri(ids[0],ids[1],ids[2]);m.tri(ids[0],ids[2],ids[3])
    disc(m,x,.735,z,.032,.005,metal("charcoal"))
    rod(m,(x,.88,-.32),(x,1.17,-.32),.018,metal("grey"))
    rod(m,(x,1.17,-.32),(x,1.17,-.15),.018,metal("grey"))
    rod(m,(x,1.17,-.15),(x,1.13,-.15),.018,metal("grey"))
    m.box((.50,.907,.04),(.45,.036,.25),timber("tan"))
    for i in range(4):
        cx=.36+i*.095
        disc(m,cx,.925,.04,.029,.13,paint("paleblue" if i%2 else "mint"))


def ct_gantry(m):
    m.box((0,.17,-.64),(1.97,.34,.76),paint("lightgray"),.045)
    ring(m,0,1.17,-.66,1.01,.44,.57,paint("cream"),paint("lightgray"))
    ring(m,0,1.17,-.364,.47,.435,.027,paint("teal"),paint("mint"))
    m.box((.68,1.39,-.326),(.25,.17,.044),polymer("charcoal"),.012)
    m.box((.68,1.39,-.300),(.19,.12,.010),paint("paleblue"))
    m.box((0,.09,.78),(.54,.18,1.31),paint("lightgray"),.016)
    m.box((0,.48,.78),(.35,.64,.82),paint("white"),.021)
    m.box((0,.87,.48),(.45,.095,1.97),paint("white"),.022)
    m.pad((0,.949,.46),(.41,.068,1.80),paint("paleblue"))
    m.pad((0,1.001,-.25),(.28,.065,.29),paint("cream"))


def luggage_cart(m):
    from civic_fixtures import disc
    for x in (-.45,.45):
        for z in (-.27,.27):
            rod(m,(x-.04,.095,z),(x+.04,.095,z),.086,polymer("charcoal"))
            m.box((x,.17,z),(.060,.11,.07),metal("grey"))
    m.box((0,.225,0),(1.05,.075,.67),textile("brick_1"),.016)
    for x in (-.47,.47):
        for z in (-.27,.27):
            rod(m,(x,.25,z),(x,1.41,z),.025,metal("tan"))
            rod(m,(x,1.41,z),(x*.69,1.58,z*.35),.025,metal("tan"))
    rod(m,(-.33,1.58,0),(.33,1.58,0),.03,metal("tan"))
    for x,w,h,tone in ((-.25,.40,.58,"navy_1"),(.19,.39,.43,"terracotta")):
        m.box((x,.267+h/2,0),(w,h,.42),textile(tone),.024)
        for side in (-1,1):
            m.box((x+side*w*.31,.267+h/2,.214),(.024,h,.014),polymer("brown_1"))
        m.box((x,.28+h,0),(.12,.033,.030),polymer("charcoal"))


def deposit_bank(m):
    m.box((0,.085,0),(1.62,.17,.40),metal("grey"))
    m.box((0,1.02,0),(1.70,1.80,.45),paint("grey_green"),.010)
    for row in range(7):
        for col in range(5):
            x=(col-2)*.321;y=.31+row*.238
            m.box((x,y,.231),(.301,.217,.024),paint("lightgray"))
            m.box((x-.06,y+.034,.249),(.112,.045,.006),metal("tan"))
            rod(m,(x+.072,y,.239),(x+.072,y,.260),.020,metal("charcoal"),8)
            m.box((x+.072,y,.263),(.005,.018,.004),paint("grey"))


def judge_bench(m):
    from civic_fixtures import chair
    m.box((0,.15,0),(2.49,.30,1.29),timber("wood_1"),.018)
    m.box((0,.75,-.18),(2.41,.89,.62),timber("brown_1"),.016)
    for x in (-.78,0,.78):
        m.box((x,.76,-.50),(.68,.67,.035),timber("tan"),.009)
        m.box((x,.76,-.524),(.58,.56,.028),timber("wood_1"),.008)
    m.box((0,1.216,-.18),(2.52,.077,.71),timber("brown_1"),.013)
    # High-backed magistrate chair faces the court, behind the bench.
    m.box((0,.47,.38),(.48,.33,.44),timber())
    m.pad((0,.67,.38),(.51,.10,.44),textile("navy_1"))
    m.box((0,1.00,.59),(.49,.61,.08),textile("navy_1"),.025)
    m.box((.66,1.27,-.18),(.23,.021,.29),paint("cream"))


def station_bench(m):
    for x in (-.76,.76):
        stand(m,x,0,.42,.29)
    for i in range(5):
        m.box((0,.442,-.17+i*.08),(2.14,.056,.059),timber("tan"),.008)
    for i in range(3):
        m.box((0,.61+i*.11,-.20),(2.14,.074,.048),timber("tan"),.008)
    for x in (-.9,0,.9):
        rod(m,(x,.34,-.22),(x,.88,-.22),.021,metal("charcoal"))
        rod(m,(x,.44,.11),(x,.60,.11),.023,metal("grey"))
        rod(m,(x,.60,.11),(x,.60,-.14),.023,metal("grey"))


def departure_board(m):
    for x in (-.43,.43):
        stand(m,x,0,1.43,.22)
    m.box((0,1.37,0),(1.06,.91,.068),metal("grey"),.009)
    m.box((0,1.36,.039),(.97,.80,.012),paint("cream"))
    m.box((0,1.67,.049),(.96,.108,.010),paint("navy_1"))
    panel_lines(m,0,1.29,.05,.92,.55,7,4)
    for i in range(6):
        m.box((-.34,1.51-i*.077,.056),(.16,.02,.006),paint(("terracotta","blue_1","field_green")[i%3]))
        for j in range(3):
            m.box((-.08+j*.222,1.51-i*.077,.056),(.09+(i+j)%3*.016,.014,.005),paint("grey"))


def pew(m):
    for x in (-1.07,1.07):
        m.box((x,.40,0),(.072,.78,.54),timber("wood_1"),.020)
        m.box((x,.775,.01),(.093,.066,.59),timber("tan"),.015)
    m.box((0,.452,0),(2.16,.062,.46),timber("tan"),.012)
    m.box((0,.705,-.17),(2.15,.41,.075),timber("wood_1"),.012)
    m.box((0,.56,-.246),(2.13,.096,.084),timber("brown_1"))
    for x in (-.74,0,.74):
        m.box((x,.585,-.272),(.19,.12,.034),paint("brick_1"))


def altar(m):
    from civic_fixtures import four_legs
    four_legs(m,0,0,1.43,.58,.84,.09,timber("wood_1"))
    m.box((0,.88,0),(1.64,.09,.77),timber("tan"),.014)
    m.box((0,.938,0),(.70,.022,.78),textile("cream"))
    m.box((0,.73,.392),(.70,.424,.014),textile("cream"))
    for w,h in ((.18,.026),(.027,.22)):
        m.box((0,.75,.402),(w,h,.008),paint("tan"))
    for x in (-.66,.66):
        rod(m,(x,.927,0),(x,.985,0),.062,metal("tan"))
        rod(m,(x,.985,0),(x,1.19,0),.026,paint("cream"))
    m.box((0,.951,0),(.31,.019,.195),paint("brown_1"))


INSTITUTION = {
    "school-desk":(student_pair,[1.26,.80,.90]), "teaching-board":(teaching_board,[2.08,1.84,.31]),
    "wet-bench":(wet_bench,[1.98,1.18,.92]), "ct-gantry":(ct_gantry,[2.02,2.19,2.68]),
    "luggage-cart":(luggage_cart,[1.05,1.61,.67]), "deposit-bank":(deposit_bank,[1.70,1.92,.45]),
    "judicial-bench":(judge_bench,[2.52,1.32,1.29]), "station-bench":(station_bench,[2.14,.90,.46]),
    "departure-board":(departure_board,[1.06,1.83,.24]), "pew":(pew,[2.24,.92,.59]),
    "altar":(altar,[1.64,1.19,.79])
}
