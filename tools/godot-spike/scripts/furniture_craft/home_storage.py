"""Fitted household storage and resident service assemblies, measured in metres."""
from models import metal, paint, polymer, product, textile, timber
from retail_stock import tube


def open_cabinet(m,w,h,d,shelves):
    for x in (-w/2+.018,w/2-.018):
        m.box((x,h/2,0),(.036,h,d),timber("brown_1"))
    m.box((0,h*.50,-d/2+.013),(w-.06,h-.04,.026),timber("beige"))
    for y in shelves:
        m.box((0,y,0),(w,.036,d),timber("wood_1"))


def boot_bench(m):
    open_cabinet(m,1.15,.48,.42,[.08,.46])
    for x in (-.49,.49):
        m.box((x,1.03,-.183),(.065,1.10,.052),timber("brown_1"))
    m.box((0,1.51,-.162),(1.16,.13,.055),timber())
    for x in (-.44,-.14,.14,.44):
        tube(m,(x,1.50,-.126),(x,1.55,-.065),.016,metal())
    for x in (-.43,-.30,-.04,.095):
        m.box((x,.152,.025),(.108,.102,.224),polymer("brown_1"),.018)
        m.box((x,.248,-.04),(.112,.145,.117),polymer("charcoal"),.012)
        m.box((x,.319,-.04),(.075,.007,.079),paint("dark"))
    for i in range(3):
        m.box((-.14+.005*i,1.465-i*.141,-.061+i*.009),(.135,.185,.025),textile("navy_1"),.005)
    m.box((.34,.499,.008),(.30,.034,.295),textile("sagegreen"),.007)


def mailbox(m):
    m.box((0,.826,-.043),(1.36,1.56,.30),metal("charcoal"),.014)
    for i in range(4):
        for j in range(3):
            x,y=(i-1.5)*.322,.76+j*.29
            m.box((x,y,.115),(.307,.275,.024),paint("grey_green"),.005)
            m.box((x,y+.067,.13),(.211,.018,.009),polymer("charcoal"))
            m.box((x-.040,y-.038,.131),(.093,.036,.010),paint("cream"))
            m.box((x+.099,y-.058,.138),(.016,.020,.012),metal())
    m.box((0,.399,.035),(1.36,.043,.46),timber("brown_1"))
    for x,w,h in [(-.39,.34,.20),(.16,.50,.24)]:
        m.box((x,.42+h/2,.094),(w,h,.245),paint("tan"))
        m.box((x,.422+h,.094),(.046,.005,.245),paint("beige"))
        m.box((x-w*.17,.453+h*.45,.219),(w*.26,.050,.005),paint("white"))


def recycling(m):
    for x,colour in [(-.31,"yellow_1"),(.31,"army_green")]:
        for side in (-1,1):
            tube(m,(x+side*.213,.11,-.185),(x+side*.264,.11,-.185),.101,polymer(),12)
        m.box((x,.447,-.006),(.48,.755,.476),polymer("grey_green"),.022)
        for side in (-1,1):
            m.box((x+side*.158,.48,.236),(.027,.57,.018),polymer("army_green"))
        m.box((x,.857,0),(.533,.082,.547),polymer(colour),.018)
        m.box((x,.876,-.267),(.44,.043,.060),polymer("charcoal"),.008)
        m.box((x,.887,.222),(.136,.023,.087),polymer(colour),.005)
        m.box((x,.636,.246),(.197,.128,.013),paint("cream"))
        if x < 0:
            for a,b in [((-.058,.605),(.057,.605)),((.057,.605),(0,.680)),((0,.680),(-.058,.605))]:
                tube(m,(x+a[0],a[1],.256),(x+b[0],b[1],.256),.009,paint("field_green"),5)
        else:
            m.box((x,.630,.257),(.064,.057,.006),paint("charcoal"))
            m.box((x,.666,.257),(.089,.008,.007),paint("charcoal"))


def pantry(m):
    open_cabinet(m,1.00,1.60,.37,[.071,.48,.88,1.22,1.59])
    for i in range(4):
        x=-.345+.224*i
        product(m,x,.092,.035,.17,.25+(i%2)*.06,0,("cream","terracotta","sagegreen","tan")[i],i)
        product(m,x,.499,.045,.16,.19,1,("blue_2","terracotta","olive_drab","cream")[i],4+i)
        product(m,x,.899,.013,.15,.22+(i%2)*.045,2,("brown_1","cream","rust_1","grey_green")[i],8+i)
    for x in (-.30,-.066,.166):
        m.box((x,1.33,0),(.194,.184,.220),timber("beige"))
        m.box((x,1.351,.113),(.120,.050,.006),paint("cream"))


def linen(m):
    open_cabinet(m,.85,1.43,.38,[.065,.48,.89,1.419])
    for offset in (-.196,.196):
        m.box((offset,.230,.008),(.31,.264,.267),timber("tan"),.009)
        for row in range(3):
            m.box((offset,.15+row*.060,.146),(.31,.012,.007),timber("beige"))
        m.box((offset,.271,.148),(.104,.034,.008),paint("brown_1"))
    for level,y in enumerate((.517,.928)):
        for stack,x in enumerate((-.20,.18)):
            for i in range(3 if stack==0 else 2):
                colour=("cream","sagegreen","paleblue")[(level+stack+i//2)%3]
                m.box((x+.007*i,y+i*.074,.012),(.313,.072,.267),textile(colour),.013)
                m.box((x+.007*i,y+.007+i*.074,.148),(.249,.012,.007),textile("beige"))


STORAGE = {
    "home-boot-bench":(boot_bench,(1.16,1.58,.42)), "home-mailboxes":(mailbox,(1.36,1.61,.46)),
    "home-recycling":(recycling,(1.16,.91,.58)), "home-pantry":(pantry,(1,1.61,.37)),
    "home-linen":(linen,(.85,1.44,.38)),
}
