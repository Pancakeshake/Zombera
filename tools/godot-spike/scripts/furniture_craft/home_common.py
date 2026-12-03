"""Working faces, equipment and furniture for shared residential rooms."""
from models import metal, paint, polymer, textile, timber
from retail_stock import tube, round_stock
from home_services import chassis_leg, tray


def concierge(m):
    m.box((0,.084,.007),(1.28,.166,.46),timber("brown_1"))
    m.box((0,.500,0),(1.34,.77,.48),timber())
    for i in range(15):m.box((-.621+i*.088,.50,.249),(.021,.712,.017),timber("brown_1"))
    m.box((0,.909,0),(1.42,.063,.55),paint("greige"),.008)
    # Numbered pigeonholes, room keys on hooks and a working-side shelf.
    m.box((-.136,1.238,-.212),(.92,.563,.060),timber("brown_1"))
    m.box((-.136,1.238,-.177),(.872,.509,.016),paint("sagegreen"))
    for i in range(4):
        x=-.449+i*.201
        for y in (1.13,1.36):
            m.box((x,y+.049,-.155),(.091,.031,.009),paint("cream"))
            tube(m,(x,y,-.155),(x,y-.046,-.132),.010,metal("tan"),6)
            m.box((x,y-.061,-.127),(.041,.036,.012),polymer("brick_1"),.002)
    m.box((-.278,.954,.082),(.301,.028,.193),timber("navy_1"))
    m.box((-.277,.975,.075),(.278,.008,.164),paint("cream"))
    for row in range(5):m.box((-.277,.983,.023+row*.025),(.210,.003,.003),paint("grey"))
    round_stock(m,.456,.942,.099,[(0,.070,None),(.016,.070,None),(.019,.054,metal("tan")),
                (.046,.048,metal("tan")),(.059,.024,metal("tan")),(.066,.010,metal("tan"))],metal("grey"),16)
    m.box((.205,.966,.069),(.16,.032,.137),polymer("charcoal"),.005)
    m.box((.204,1.004,.047),(.119,.052,.030),paint("paleblue"))


def scullery(m):
    for x in (-.545,.545):chassis_leg(m,x,0,.828,metal())
    m.box((-.257,.458,-.017),(.554,.803,.482),metal("grey"))
    m.box((-.256,.434,.233),(.536,.616,.019),metal("lightgray"),.006)
    m.box((-.256,.751,.242),(.537,.104,.024),paint("greige"))
    m.box((-.271,.721,.261),(.268,.020,.032),polymer("charcoal"))
    m.box((-.084,.766,.257),(.104,.044,.009),polymer("navy_1"))
    for i in range(3):m.box((-.397+i*.038,.771,.257),(.014,.014,.006),paint("teal"))
    m.box((0,.865,0),(1.16,.050,.546),metal())
    for j in range(7):m.box((.052+j*.068,.898,0),(.014,.014,.40),metal("grey"))
    m.box((0,1.063,-.251),(1.14,.344,.030),paint("paleblue"))
    for x in (.029,.473):tube(m,(x,.911,-.111),(x,.911,.143),.012,metal(),6)
    for j in range(6):
        x=.059+j*.073
        tube(m,(x,.94,-.119),(x,.94,.149),.009,metal(),6)
        tube(m,(x,.934,-.114),(x,.991,-.114),.009,metal(),6)
        tube(m,(x,.934,.145),(x,.991,.145),.009,metal(),6)
    for x in (.121,.264,.402):
        tube(m,(x-.010,1.025,.009),(x+.010,1.025,.009),.096,paint("cream"),16)
    tray(m,-.266,.907,.015,.34,.248,.032,metal("grey"))
    m.box((.230,.421,-.023),(.491,.045,.378),timber("brown_1"))
    for x in (.13,.35):m.box((x,.505,-.04),(.150,.128,.206),paint("greige"),.004)


def games(m):
    m.box((0,.738,-.023),(.687,.066,.639),timber("brown_1"),.011)
    for x in (-.252,.252):
        for z in (-.259,.215):chassis_leg(m,x,z,.709,timber())
    size=.041
    for row in range(8):
        for col in range(8):
            m.box(((col-3.5)*size,.776,(row-3.5)*size-.025),(size,.009,size),
                  timber("beige" if (row+col)%2==0 else "brown_1"))
    # An in-progress position with pawn, rook, king and queen silhouettes.
    for col,row,kind,side in [(0,0,1,0),(2,2,0,0),(3,2,0,0),(4,0,2,0),(5,3,0,0),(6,1,3,0),
                              (0,7,1,1),(1,5,0,1),(3,4,0,1),(4,7,2,1),(6,5,0,1),(7,6,3,1)]:
        x,z=(col-3.5)*size,(row-3.5)*size-.025
        material=paint("cream" if side==0 else "charcoal")
        h=(.036,.046,.062,.052)[kind]
        round_stock(m,x,.783,z,[(0,.014,None),(.005,.015,None),(.013,.008,None),(h-.014,.006,None),(h-.008,.011,None),(h,.008,None)],material,7)
    for side in (-1,1):
        x=.523*side
        for dx in (-.113,.113):
            for z in (-.133,.122):chassis_leg(m,x+dx,z,.405,timber("brown_1"))
        m.box((x,.425,0),(.293,.066,.346),textile("sagegreen"),.008)
        for z in (-.133,.122):m.box((x+side*.128,.559,z),(.029,.315,.029),timber("brown_1"))
        m.box((x+side*.128,.679,0),(.037,.185,.320),timber("wood_1"),.006)


COMMON={"home-concierge":(concierge,(1.42,1.52,.55)),"home-scullery":(scullery,(1.16,1.24,.546)),
        "home-game-table":(games,(1.36,.85,.66))}
