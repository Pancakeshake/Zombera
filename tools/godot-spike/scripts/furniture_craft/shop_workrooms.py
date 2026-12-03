"""Seven customer and service-room assemblies. Positive Z is the working aisle."""
from models import metal, paint, polymer, textile, timber
from retail_stock import round_stock, tube


def worktable(m,w,d,h,top):
    for side in (-1,1):
        for end in (-1,1):
            x=side*(w*.5-.08);z=end*(d*.5-.075)
            m.box((x,.035,z),(.087,.07,.08),polymer("charcoal"))
            m.box((x,h*.5,z),(.050,h-.06,.050),metal("grey"))
    m.box((0,h,0),(w,.055,d),top,.009)
    m.box((0,.20,0),(w-.13,.033,d-.13),metal("grey"))


def oven(m):
    # Insulated stone decks above a wheeled proving cabinet; separate vent, latches and control column.
    for x in (-.68,.68):
        for z in (-.35,.35):
            tube(m,(x-.034,.078,z),(x+.034,.078,z),.071,polymer("charcoal"),12)
            m.box((x,.14,z),(.093,.10,.089),metal())
    m.box((0,.46,0),(1.53,.56,.84),metal("grey"),.014)
    for x in (-.346,.346):
        m.box((x,.46,.426),(.65,.49,.036),polymer("charcoal"))
        for j in range(4):m.box((x,.287+j*.10,.449),(.55,.016,.015),metal("lightgray"))
        m.box((x+.261,.47,.464),(.025,.17,.035),metal())
    for level in range(2):
        y=.945+level*.377
        m.box((0,y,0),(1.63,.369,.95),metal("lightgray"),.015)
        m.box((-.13,y,.474),(1.26,.23,.035),metal("charcoal"))
        m.box((-.13,y+.003,.497),(1.10,.125,.014),polymer("brown_1"),.008)
        for j in range(4):m.box((-.54+j*.26,y-.024,.510),(.13,.029,.008),paint("tan"))
        for x in (-.66,.4):m.box((x,y+.105,.515),(.044,.054,.082),metal())
        tube(m,(-.68,y+.117,.546),(.421,y+.117,.546),.016,metal("charcoal"))
        m.box((.665,y+.052,.485),(.109,.071,.017),polymer("charcoal"))
        m.box((.662,y+.056,.498),(.075,.038,.009),paint("sagegreen"))
        for x in (.62,.71):tube(m,(x,y-.060,.481),(x,y-.060,.52),.024,polymer("charcoal"))
    m.box((0,1.581,-.071),(1.67,.101,.80),metal("grey"),.012)
    for j in range(8):m.box((-.54+j*.147,1.58,.332),(.089,.027,.008),polymer("charcoal"))


def wrapping(m):
    worktable(m,1.85,.77,.89,metal())
    # Paper unrolls from the back spindle onto a washable wrapping board.
    for x in (-.79,-.12):
        m.box((x,1.061,-.188),(.036,.28,.16),metal("grey"))
    tube(m,(-.82,1.16,-.19),(-.09,1.16,-.19),.022,metal())
    tube(m,(-.757,1.16,-.19),(-.15,1.16,-.19),.108,paint("tan"),16)
    m.box((-.456,.932,.074),(.65,.027,.41),polymer("cream"))
    tube(m,(-.79,.965,-.095),(-.12,.965,-.095),.012,metal())
    m.box((-.47,.952,.046),(.43,.007,.24),paint("beige"))
    for j in range(2):
        m.box((-.48+j*.31,.351,-.07),(.264,.262,.34),timber("tan"))
        m.box((-.48+j*.31,.485,-.07),(.051,.005,.34),paint("brown_1"))
    m.box((.45,.959,.06),(.56,.092,.44),polymer("charcoal"),.012)
    m.box((.45,1.028,.058),(.53,.036,.427),metal(),.008)
    tube(m,(.66,.93,-.18),(.66,1.235,-.18),.019,metal())
    m.box((.63,1.26,-.17),(.251,.12,.071),polymer("charcoal"),.008)
    m.box((.63,1.262,-.129),(.192,.063,.01),paint("sagegreen"))
    for i in range(3):
        y=1.06+i*.064
        m.box((.424+i*.018,y,.079),(.253,.060,.171),paint("beige"),.011)
        m.box((.424+i*.018,y+.031,.079),(.038,.004,.173),paint("cream"))


def draught_bar(m):
    m.box((0,.09,0),(2.02,.18,.65),timber("brown_1"))
    m.box((0,.61,0),(2.12,.88,.70),timber("wood_1"),.015)
    for i in range(4):
        x=-.766+i*.510
        m.box((x,.59,.358),(.446,.65,.026),timber("brown_1"))
        m.box((x,.59,.376),(.367,.557,.014),timber())
    m.box((0,1.07,0),(2.24,.078,.83),timber("brown_1"),.018)
    for x in (-.90,.90):
        tube(m,(x,.214,.35),(x,.214,.49),.024,metal("tan"))
    tube(m,(-1,.214,.495),(1,.214,.495),.023,metal("tan"),14)
    m.box((0,1.118,.081),(.87,.021,.28),metal("grey"))
    for i in range(10):m.box((-.38+i*.083,1.13,.077),(.013,.006,.218),polymer("charcoal"))
    for x in (-.277,.277):tube(m,(x,1.108,-.11),(x,1.48,-.11),.046,metal("tan"),12)
    tube(m,(-.39,1.462,-.11),(.39,1.462,-.11),.052,metal("tan"),12)
    for i,col in enumerate(("brick_1","cream","field_green","navy_1")):
        x=-.272+i*.182
        tube(m,(x,1.46,-.094),(x,1.435,.051),.025,metal())
        tube(m,(x,1.44,.035),(x,1.371,.078),.018,metal())
        tube(m,(x,1.451,.030),(x,1.528,.014),.012,metal())
        tube(m,(x,1.519,.014),(x,1.624,-.011),.022,polymer(col),10)
    for x in (-.84,.83):
        round_stock(m,x,1.108,.052,[(0,.051,None),(.010,.058,None)],polymer("grey"))
        round_stock(m,x,1.12,.052,[(0,.028,None),(.107,.039,None),(.119,.038,None)],polymer("greige"))


def tailoring(m):
    worktable(m,1.69,.70,.756,timber("wood_1"))
    m.box((-.32,.801,.05),(.68,.039,.342),metal("cream"),.011)
    # The machine throat stays open between the needle and drive housing.
    m.box((-.09,.963,-.024),(.166,.303,.242),paint("sagegreen"),.033)
    m.box((-.302,1.107,-.021),(.565,.116,.232),paint("sagegreen"),.026)
    m.box((-.553,1.041,.016),(.122,.141,.155),paint("sagegreen"),.018)
    tube(m,(-.551,.989,.044),(-.551,.849,.044),.006,metal("charcoal"))
    m.box((-.551,.847,.061),(.043,.013,.064),metal())
    tube(m,(.004,1.07,-.039),(.065,1.07,-.039),.082,polymer("charcoal"),16)
    for j,c in enumerate(("cream","brick_1","teal")):
        x=.221+j*.172
        tube(m,(x,.79,-.10),(x,1.07,-.10),.012,metal())
        round_stock(m,x,.796,-.10,[(0,.048,None),(.016,.051,textile(c)),(.131,.046,textile(c)),(.141,.051,None)],timber())
    m.box((.46,.796,.087),(.59,.023,.235),textile("navy_1"))
    for i in range(9):m.box((.235+i*.047,.812,.162),(.005,.004,.037 if i%2==0 else .021),paint("cream"))
    tube(m,(-.48,.13,.011),(-.48,.72,-.13),.013,metal())
    m.box((-.46,.113,.09),(.206,.043,.202),polymer("charcoal"),.009)
    for j in range(3):m.box((.42,.248+j*.045,-.03),(.57,.044,.37),textile(("cream","teal","navy_1")[j]))


def service_pass(m):
    worktable(m,2.13,.74,.923,metal("lightgray"))
    for x in (-.93,.93):tube(m,(x,.95,-.207),(x,1.555,-.207),.027,metal())
    m.box((0,1.55,-.105),(2.06,.070,.37),metal("grey"),.014)
    for x in (-.60,0,.60):
        round_stock(m,x,1.366,-.04,[(0,.135,metal("tan")),(.032,.142,metal("grey")),(.151,.050,None)],metal(),12)
        round_stock(m,x,.954,.068,[(0,.115,None),(.014,.14,None),(.029,.145,None)],paint("cream"),16)
        for j in range(2):
            round_stock(m,x-.046+j*.08,.987,.07,[(0,.037,None),(.016,.041,None),(.033,.028,None)],paint(("terracotta","sagegreen")[j]))
    for j in range(7):
        x=-.81+j*.266
        m.box((x,1.492,.066),(.065,.059,.020),metal("charcoal"))
        m.box((x,1.431,.068),(.093,.101,.007),paint("cream"))
        for row in range(3):m.box((x,1.456-row*.017,.074),(.057-row*.012,.006,.004),paint("grey"))
    for i in range(2):
        for j in range(4):
            round_stock(m,-.55+i*.42,.223+j*.018,.045,[(0,.12,None),(.015,.145,None)],paint("cream"),12)


def packing_line(m):
    worktable(m,1.98,.72,.897,metal())
    for x in (-.79,-.08,.38,.79):
        m.box((x,1.115,-.178),(.025,.376,.219),metal("grey"))
    m.box((0,1.294,-.18),(1.62,.033,.234),paint("cream"))
    for i in range(4):
        x=-.644+i*.305;y=.925
        m.box((x,y+.125,-.13),(.181,.248,.136),paint("tan"))
        for s in (-1,1):
            tube(m,(x+s*.044,y+.24,-.081),(x+s*.044,y+.298,-.081),.005,paint("brown_1"),6)
        tube(m,(x-.044,y+.295,-.081),(x+.044,y+.295,-.081),.005,paint("brown_1"),6)
    for i in range(3):
        for j in range(4):
            m.box((.48+i*.12,.941+j*.027,.109),(.116,.027,.14),polymer("cream"),.005)
    tube(m,(-.61,1.307,-.21),(-.61,1.48,-.21),.02,metal())
    m.box((-.60,1.54,-.19),(.40,.204,.046),polymer("charcoal"),.008)
    for n in range(3):
        m.box((-.62,1.597-.043*n,-.163),(.238-n*.027,.016,.005),paint(("sagegreen","softyellow","white")[n]))
    for j in range(2):
        m.box((-.43+j*.75,.381,0),(.60,.317,.39),paint("tan"))
        m.box((-.43+j*.75,.542,0),(.091,.008,.392),paint("brown_1"))


def produce_island(m):
    # Three removable slatted market crates over a timber plinth.
    m.box((0,.16,0),(1.95,.30,.69),timber("brown_1"))
    for side in (-1,1):m.box((side*.914,.40,-.01),(.077,.36,.69),timber())
    m.box((0,.564,0),(2.04,.094,.78),timber("wood_1"))
    for i,color in enumerate(("brick_1","orange","sagegreen")):
        x=(i-1)*.652
        m.box((x,.622,0),(.609,.024,.646),timber("brown_1"))
        for corner in (-1,1):
            for end in (-1,1):m.box((x+corner*.284,.73,end*.292),(.039,.205,.042),timber())
        for side in (-1,1):
            for h in (.680,.759):
                m.box((x,h,side*.313),(.616,.057,.025),timber("tan"))
                m.box((x+side*.298,h,0),(.025,.057,.59),timber("wood_1"))
        for row in range(3):
            for col in range(4):
                cx=x+(col-1.5)*.136+.012*(row%2);cz=(row-1)*.165
                h=.722+((row+col)%2)*.012
                round_stock(m,cx,h,cz,[(0,.039,None),(.021,.061,None),(.061,.066,None),(.091,.046,None),(.101,.019,None)],paint(color),8)
                tube(m,(cx,h+.099,cz),(cx+.010,h+.118,cz+.004),.003,timber("brown_1"),5)
        m.box((x,.695,.336),(.168,.081,.014),polymer("charcoal"))
        m.box((x,.696,.346),(.112,.010,.004),paint("cream"))


WORKROOMS={"deck-oven":oven,"wrapping-counter":wrapping,"draught-bar":draught_bar,"alterations":tailoring,
           "service-pass":service_pass,"packing-line":packing_line,"produce-island":produce_island}
