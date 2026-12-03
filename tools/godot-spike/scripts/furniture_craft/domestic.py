"""Domestic fixtures expressed in metres, with fronts facing local +Z."""
from models import metal, paint, polymer, timber, textile


def disc(m, x, y, z, radius, depth, material):
    first = len(m.v)
    m.cylinder((0,0,0), [(0,radius,material),(depth,radius,material)], material, sides=24)
    for i in range(first,len(m.v)):
        a,b,c = m.v[i]
        m.v[i] = (x+a, y-c, z+b)
        nx,ny,nz=m.n[i]
        m.n[i]=(nx,-nz,ny)


def hob(m):
    # A single finish kit wraps the original catalog oven. Its body supplies the door
    # viewport, handle and enamel side cladding while the raised lid supplies four zones.
    for x in (-.326,.326):
        m.box((x,-.341,0),(.009,.761,.466),paint("greige"))
    m.box((0,-.341,.239),(.657,.760,.015),paint("greige"))
    m.box((0,-.064,.251),(.642,.129,.017),metal("lightgray"))
    for x in (-.23,.23):
        disc(m,x,-.062,.260,.034,.018,polymer("charcoal"))
    m.box((0,-.064,.265),(.118,.044,.008),polymer("charcoal"))
    for x in (-.037,-.012,.013,.038):
        m.box((x,-.063,.271),(.012,.017,.003),paint("mint"))
    m.box((0,-.429,.255),(.606,.542,.026),polymer("charcoal"),.009)
    m.box((0,-.419,.271),(.478,.333,.007),polymer("navy_1"),.002)
    for x in (-.231,.231):
        m.box((x,-.196,.276),(.033,.022,.071),metal("lightgray"))
    m.box((0,-.192,.306),(.503,.026,.026),metal("lightgray"),.006)
    m.box((0,.032,0),(.655,.064,.47),metal("grey"),.010)
    m.box((0,.066,0),(.638,.012,.456),polymer("charcoal"),.005)
    for x in (-.159,.159):
        for z in (-.098,.092):
            r = .086 if x*z > 0 else .068
            m.cylinder((x,.072,z),[(0,r,metal("grey")),(.007,r,metal("grey"))],metal("grey"),20)
            m.cylinder((x,.080,z),[(0,r-.010,polymer("charcoal")),(.004,r-.010,polymer("charcoal"))],polymer("charcoal"),20)
    for i in range(4):
        m.box((-.10+i*.055,.074,.20),(.028,.004,.009),paint("lightgray"))


def shower(m):
    m.box((0,.055,0),(.90,.11,.90),paint("white"),.016)
    m.box((0,.10,0),(.80,.035,.80),paint("lightgray"),.013)
    for x in (-.428,.428):
        m.box((x,.14,0),(.042,.10,.90),paint("cream"),.007)
    m.box((0,.14,.427),(.82,.10,.044),paint("cream"),.007)
    m.box((0,1.09,-.422),(.88,1.99,.040),paint("paleblue"))
    m.box((-.428,.86,-.05),(.037,1.47,.76),paint("cream"))
    m.box((-.09,1.48,-.379),(.020,1.12,.02),metal("grey"))
    m.box((-.09,2.03,-.282),(.024,.025,.211),metal("grey"))
    m.cylinder((-.09,1.987,-.198),[(0,.09,metal()),(.041,.08,metal())],metal("grey"),18)
    m.box((-.09,1.02,-.366),(.28,.074,.069),metal(),.012)
    m.box((.244,.94,-.368),(.20,.026,.094),metal())
    m.box((.245,1.02,-.367),(.068,.13,.04),polymer("teal"),.010)
    m.box((.245,1.10,-.367),(.04,.025,.03),polymer("white"))
    m.box((.21,.121,.19),(.102,.007,.102),metal("grey"))
    for i in range(4):
        m.box((.178+.02*i,.126,.19),(.007,.003,.075),polymer("charcoal"))


def washer(m):
    m.box((0,.443,0),(.634,.854,.60),paint("white"),.017)
    m.box((0,.044,0),(.58,.07,.54),polymer("charcoal"))
    m.box((0,.869,0),(.646,.035,.616),paint("cream"),.008)
    m.box((0,.757,.304),(.61,.164,.02),paint("lightgray"))
    m.box((-.20,.764,.323),(.155,.069,.02),paint("white"),.006)
    m.box((-.20,.775,.337),(.091,.011,.008),polymer("grey"))
    disc(m,.075,.772,.318,.048,.031,metal())
    m.box((.207,.77,.319),(.105,.052,.010),polymer("charcoal"))
    for i in range(3):
        m.box((.18+i*.026,.774,.327),(.013,.016,.004),paint("mint"))
    for z,r,d,mat in [(.302,.221,.025,polymer("grey")),(.331,.197,.019,metal("lightgray")),
                      (.352,.164,.017,polymer("charcoal")),(.371,.137,.004,polymer("navy_1"))]:
        disc(m,0,.400,z,r,d,mat)
    m.box((.127,.43,.377),(.036,.093,.016),metal("grey"),.008)
    for i in range(5):
        m.box((-.21+i*.024,.16,.304),(.011,.034,.007),polymer("grey"))
    # Two folded towels leave the other half of the worktop clear for sorting.
    for i in range(2):
        m.box((-.134,.901+i*.038,-.054),(.26,.038,.22),textile("sagegreen" if i else "cream"),.009)

def counter(m):
    m.box((0,.052,0),(.807,.104,.55),polymer("charcoal"))
    m.box((0,.452,-.011),(.866,.727,.573),timber("wood_1"),.010)
    m.box((0,.837,0),(.90,.062,.620),paint("greige"),.010)
    for x in (-.212,.212):
        m.box((x,.436,.278),(.404,.635,.024),timber("brown_1"),.006)
        m.box((x,.402,.292),(.354,.477,.014),timber("wood_1"),.005)
        m.box((x,.655,.324),(.117,.014,.034),metal("lightgray"))
    m.box((-.217,.872,-.044),(.284,.014,.215),timber("beige"),.012)

def sink_cabinet(m):
    m.box((0,.050,0),(.703,.10,.43),polymer("charcoal"))
    for x in (-.361,.361):
        m.box((x,.435,-.012),(.032,.686,.459),timber("wood_1"),.006)
    m.box((0,.435,-.227),(.704,.686,.028),timber("wood_1"))
    m.box((0,.253,-.012),(.695,.025,.400),timber("wood_1"))
    for side in (-1,1):
        x=side*.189
        m.box((x,.440,.224),(.360,.64,.023),timber("brown_1"),.005)
        m.box((x,.419,.239),(.316,.501,.011),timber("wood_1"),.003)
        m.box((side*.048,.688,.255),(.046,.015,.026),metal("lightgray"))
    for x in (-.370,.370):
        m.box((x,.783,-.004),(.030,.026,.474),metal("lightgray"),.003)
