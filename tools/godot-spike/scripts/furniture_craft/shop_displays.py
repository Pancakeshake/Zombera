"""Shop displays authored in metres. Package goods, hardware and stock in a single surface."""

import math
from models import metal, paint, polymer, timber


def loaf(m, x, y, z, w, h, d, crust):
    rings = []
    for t in range(5):
        angle = (-0.25 + t * 0.25) * math.pi / 2
        row = []
        for n in range(12):
            a = n * math.tau / 12
            nx, ny, nz = math.cos(a) * math.cos(angle), math.sin(angle), math.sin(a) * math.cos(angle)
            row.append(m.point((x + nx*w/2, y + h*(0.26+ny*0.73), z + nz*d/2),
                               (nx/w, ny/h, nz/d), crust))
        if rings:
            for i in range(12):
                j = (i+1)%12
                m.tri(rings[-1][i], rings[-1][j], row[j])
                m.tri(rings[-1][i], row[j], row[i])
        rings.append(row)
    cap = m.point((x,y+0.99*h,z),(0,1,0),crust)
    for i in range(12):
        m.tri(rings[-1][i], rings[-1][(i+1)%12], cap)
    # Pale scoring follows the crown, with a slight normal offset above the crust.
    for t in (-0.24, 0, 0.24):
        cut = []
        for u, v in ((-0.10,-0.045), (-0.03,-0.045), (0.10,0.18), (0.03,0.18)):
            a, b = (t+u)*2, v*2
            cut.append(m.point((x + (t+u)*w, y + h*(0.278+0.73*math.sqrt(max(0,1-a*a-b*b))), z+v*d),
                               (a/w, 1/h, b/d), paint("beige")))
        m.tri(cut[0], cut[1], cut[2])
        m.tri(cut[0], cut[2], cut[3])


def bread_stand(m):
    for x in (-0.75, 0.75):
        for z in (-0.21, 0.21):
            m.box((x, 0.49, z), (0.055, 0.98, 0.055), metal("charcoal"))
    m.box((0, 0.21, 0), (1.61, 0.13, 0.56), timber("brown_1"), 0.009)
    for tier in range(2):
        y, z = (0.52, 0.075) if tier == 0 else (0.90, -0.095)
        m.box((0, y, z), (1.65, 0.046, 0.48), timber())
        for x in (-0.82, 0, 0.82):
            m.box((x, y+0.055, z), (0.026, 0.11, 0.48), timber("brown_1"))
        m.box((0, y+0.042, z+0.231), (1.65, 0.087, 0.032), timber("brown_1"))
        m.box((0, y+0.052, z-0.23), (1.65, 0.108, 0.032), timber("wood_1"))
        for col in range(4):
            for row in range(2):
                x = (col-1.5)*0.39 + (0.018 if row else 0)
                loaf(m, x, y+0.054, z+(row-0.5)*0.19, 0.34, 0.13 if tier else 0.105,
                     0.15 if tier else 0.17, paint(("tan","orange_1","terracotta","tan")[(col+row+tier)%4]))
        for x in (-0.37, 0.42):
            m.box((x, y+0.043, z+0.252), (0.11,0.051,0.006), paint("cream"))
            m.box((x, y+0.043, z+0.256), (0.066,0.009,0.006), paint("charcoal"))


def apothecary(m):
    m.box((0, 0.09, 0), (1.64, 0.18, 0.47), paint("sagegreen"))
    m.box((0, 0.50, 0), (1.70, 0.70, 0.48), paint("white"), 0.016)
    for i in range(3):
        for j in range(2):
            x, y = (i-1)*0.55, 0.345+j*0.265
            m.box((x,y,0.25), (0.53,0.245,0.032), paint("cream"), 0.008)
            m.box((x,y+0.028,0.278), (0.15,0.016,0.032), metal("grey"))
    m.box((0,0.86,0), (1.75,0.056,0.53), metal("lightgray"), 0.01)
    m.box((0,1.23,-0.212), (1.69,0.69,0.032), paint("mint"))
    for x in (-0.839,0.839):
        m.box((x,1.25,-0.075), (0.035,0.76,0.335), paint("white"))
    for j in range(2):
        y=0.895+j*0.285
        if j: m.box((0,y-0.017,-0.038),(1.68,0.034,0.35),metal("lightgray"))
        for i in range(7):
            x=(i-3)*0.225
            tint=("teal","blue_1","sagegreen")[(i//2+j)%3]
            if j and i%3==0:
                profile=[(0,.054,polymer("brown_1")),(.036,.055,polymer("brown_1")),
                         (.050,.056,paint("cream")),(.14,.056,paint("cream")),
                         (.15,.047,polymer("brown_1")),(.17,.039,polymer("brown_1")),
                         (.174,.044,paint("white")),(.20,.044,paint("white"))]
                m.cylinder((x,y,0.05),profile,polymer("brown_1"),10)
                continue
            h=.15+((i+j)%3)*.023
            m.box((x,y+h/2,0.025),(.177,h,.086),paint("white"))
            m.box((x,y+h*.28,.071),(.176,.036,.006),paint(tint))
            for line in range(2):
                m.box((x-.022,y+h*(.70+.1*line),.071),(.092-.024*line,.009,.005),paint("charcoal"))
    m.box((0,1.59,-.075),(1.73,.085,.34),paint("teal"),.008)
    for w,h in ((.14,.047),(.046,.125)):
        m.box((-.61,1.562,.103),(w,h,.008),paint("white"))

def otc_gondola(m):
    """Low double-sided island for public packaged pharmacy stock."""
    m.box((0,.07,0),(1.58,.14,.64),paint("sagegreen"))
    m.box((0,.55,0),(1.50,.90,.033),paint("mint"))
    for x in (-.75,.75):
        m.box((x,.49,0),(.038,.88,.065),metal("grey"))
    for tier in range(3):
        y=.18+tier*.30
        m.box((0,y,0),(1.59,.030,.58),metal("lightgray"))
        for sign in (-1,1):
            m.box((0,y+.012,sign*.278),(1.61,.050,.024),paint("teal"))
            for i in range(6):
                x=(i-2.5)*.246
                if (i+tier+sign)%11==0:
                    continue
                tone=("paleblue","teal","terracotta","sagegreen")[(i//2+tier)%4]
                h=.145+((i+tier)%3)*.023
                m.box((x,y+.016+h/2,sign*.145),(.20,h,.096),paint("cream"))
                m.box((x,y+.016+h*.4,sign*.196),(.198,.048,.007),paint(tone))
                for line in range(2):
                    m.box((x-.016,y+.016+h*(.68+.13*line),sign*.196),(.116-.026*line,.008,.008),paint("navy_1"))
            for x in (-.55,0,.55):
                m.box((x,y+.01,sign*.294),(.096,.028,.004),paint("white"))
    m.box((0,.955,0),(1.55,.095,.04),paint("teal"))
