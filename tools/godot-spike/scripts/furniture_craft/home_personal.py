"""Domestic wardrobe, changing, laundry and overnight travel furnishings."""
from models import metal, paint, polymer, textile, timber
from retail_stock import tube
from home_services import chassis_leg


def dressing(m):
    for x in (-.574,.574):m.box((x,.85,0),(.034,1.70,.39),timber())
    for y in (.077,1.68):m.box((0,y,0),(1.19,.035,.404),timber("brown_1"))
    m.box((.33,.841,-.178),(.453,1.59,.026),timber("beige"))
    m.box((.105,.807,0),(.031,1.56,.36),timber())
    for y in (.42,.84,1.20):m.box((.337,y,0),(.438,.031,.377),timber())
    tube(m,(-.55,1.572,-.01),(.10,1.572,-.01),.018,metal())
    for index,c in enumerate(("sagegreen","navy_1","cream","terracotta")):
        x=-.455+index*.137
        tube(m,(x,1.574,-.015),(x,1.494,-.015),.010,metal(),6)
        for side in (-1,1):
            tube(m,(x,1.499,-.012),(x,1.381,.133*side),.012,timber("beige"),6)
        m.box((x,1.163,-.003),(.061,.442,.241),textile(c),.012)
        m.box((x,1.377,-.003),(.066,.071,.284),textile(c),.007)
    for i,c in enumerate(("cream","paleblue","sagegreen")):
        m.box((.329,.476+i*.071,.02),(.32,.065,.246),textile(c),.009)
    for x in (.241,.397):
        m.box((x,.150,.047),(.110,.095,.202),polymer("brown_1"),.012)
    m.box((.344,1.34,-.004),(.303,.207,.266),textile("tan"),.006)


def yoga(m):
    m.box((.079,.017,.080),(.626,.026,1.52),textile("sagegreen"),.008)
    for z in (-.600,.762):
        m.box((.079,.034,z),(.585,.007,.023),textile("cream"))
    for x in (-.285,.405):
        m.box((x,.200,-.732),(.036,.383,.228),timber("wood_1"))
    m.box((.06,.061,-.738),(.70,.035,.215),timber("brown_1"))
    for i,c in enumerate(("teal","sage_drab","terracotta")):
        x=-.185+.221*i
        tube(m,(x,.165,-.782),(x,.165,-.643),.091,textile(c),18)
        tube(m,(x,.165,-.644),(x,.165,-.637),.032,textile("cream"),12)
    for x,z in ((-.358,.281),(-.353,.526)):
        m.box((x,.072,z),(.123,.132,.200),timber("beige"),.009)
    tube(m,(-.123,.107,-.349),(.288,.107,-.349),.091,textile("paleblue"),14)


def change_booth(m):
    for x in (-.419,.419):chassis_leg(m,x,-.259,1.74,metal())
    for x in (-.419,.419):
        tube(m,(x,1.72,-.265),(x,1.72,.294),.018,metal())
    tube(m,(-.417,1.72,.29),(.417,1.72,.29),.019,metal())
    m.box((0,.951,-.261),(.850,1.56,.033),paint("grey_green"))
    m.box((-.416,.922,-.006),(.028,1.49,.493),paint("sagegreen"))
    for i in range(5):
        x=-.367+i*.046
        m.box((x,.946,.273+(.018 if i%2 else 0)),(.056,1.35,.035),textile("cream"),.005)
        tube(m,(x,1.618,.282),(x,1.718,.288),.008,metal(),6)
    for x in (-.250,.277):
        for z in (-.147,.052):chassis_leg(m,x,z,.365)
    for i in range(3):m.box((.013,.400,-.139+i*.087),(.661,.041,.073),timber("beige"),.005)
    m.box((.021,1.405,-.224),(.53,.059,.026),timber())
    for x in (-.151,.020,.183):tube(m,(x,1.393,-.21),(x,1.416,-.165),.012,metal())


def airer(m):
    for x in (-.394,.394):
        tube(m,(x,.031,-.239),(x,.811,.188),.015,metal())
        tube(m,(x,.031,.242),(x,.811,-.187),.015,metal())
    for z in (-.189,.190):tube(m,(-.42,.806,z),(.42,.806,z),.018,metal())
    for i in range(6):
        x=-.342+i*.138
        tube(m,(x,.819,-.188),(x,.819,.187),.009,metal(),6)
    for x,col,length in ((-.295,"paleblue",.284),(-.097,"cream",.337),(.124,"sagegreen",.243)):
        m.box((x,.827,.042),(.047,.022,.212),textile(col),.005)
        for side in (-1,1):
            m.box((x+side*.020,.823-length/2,.04),(.013,length,.204),textile(col),.004)
            m.box((x+side*.027,.850-length,.043),(.007,.017,.189),textile("beige"))


def luggage(m):
    for x in (-.302,.302):
        tube(m,(x,.019,-.146),(x,.457,.138),.019,timber(),8)
        tube(m,(x,.018,.146),(x,.457,-.144),.019,timber(),8)
    for z in (-.150,.153):
        tube(m,(-.328,.453,z),(.328,.453,z),.016,timber("brown_1"),8)
    for x in (-.23,-.075,.075,.23):m.box((x,.456,0),(.045,.02,.305),textile("navy_1"))
    m.box((-.021,.612,.005),(.526,.298,.309),polymer("teal"),.025)
    for x in (-.187,.152):
        m.box((x,.619,.164),(.038,.247,.009),textile("brown_1"))
        m.box((x,.767,.015),(.038,.009,.280),textile("brown_1"))
        m.box((x,.672,.173),(.044,.041,.008),metal("tan"))
    m.box((-.021,.678,.184),(.119,.022,.031),polymer("charcoal"),.005)
    m.box((.172,.599,.167),(.053,.061,.006),paint("cream"))


WARDROBE={
    "home-walk-in-robe":(dressing,(1.19,1.70,.404)), "home-yoga":(yoga,(.88,.40,1.69)),
    "home-change-booth":(change_booth,(.88,1.75,.61)), "home-drying-airer":(airer,(.84,.84,.51)),
    "home-luggage-rack":(luggage,(.66,.776,.345))
}
