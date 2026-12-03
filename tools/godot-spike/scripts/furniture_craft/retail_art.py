"""Original trade labels and editorial covers, drawn from the registered palette."""
from PIL import Image,ImageDraw,ImageFont

# Same 256 px cell size and first six original package styles throughout the atlas.
PRODUCT_ART = [
    ("WEEKENDER","CITY EDITION","paleblue","navy_1","skyline"),
    ("FORM","BUILT ENVIRONMENT","cream","terracotta","building"),
    ("GROW","GARDEN QUARTERLY","mint","field_green","leaf"),
    ("VALLEY","CELLAR SELECTION","cream","brick_1","hills"),
    ("ORCHARD","SMALL BATCH CIDER","softyellow","field_green","apple"),
    ("TRADE COLOUR","INTERIOR FINISH","cream","teal","swatch"),
    ("NURSERY","SEEDLING TRAYS","cream","field_green","leaf"),
    ("PARCEL POST","WEIGH & DISPATCH","cream","red","parcel"),
    ("PAY HERE","LANE OPEN","sagegreen","navy_1","arrow"),
    ("DINER","COUNTER MENU","cream","brick_1","plate"),
    ("FRESH BREW","TAKEAWAY COFFEE","tan","brown_1","cup"),
    ("BUTCHER","FRESH SELECTION","cream","brick_1","stamp"),
    ("COLOUR BAR","MIXED TO ORDER","paleblue","grey","swatch"),
    ("FIELD GOODS","DAILY WEAR","cream","navy_1","stripe"),
    ("LOCAL GROWER","PLANT CARE","mint","green","leaf"),
]
HEADERS = [("PERIODICALS","navy_1","cream"),("CELLAR SELECTION","brick_1","cream"),("NURSERY SEEDLINGS","field_green","cream")]

def font(size):
    try:return ImageFont.truetype("DejaVuSans-Bold.ttf",size)
    except OSError:return ImageFont.load_default(size=size)


def tile(title,sub,base,ink,mark,pal):
    im=Image.new("RGB",(256,256),pal[base]);d=ImageDraw.Draw(im)
    c=pal[ink]; light=pal["white"]; line=pal["charcoal"]
    d.rectangle((0,0,255,14),fill=c)
    size=40
    while d.textlength(title,font=font(size))>231:size-=1
    d.text((12,17),title,font=font(size),fill=c)
    d.line((13,76,243,76),fill=c,width=2)
    if mark in ("skyline","building"):
        for i,h in enumerate([43,71,49,88,59,36]):
            x=18+i*37; d.polygon([(x,179),(x,179-h),(x+22,166-h),(x+29,172-h),(x+29,179)],fill=c)
            for y in range(178-h+12,169,13):d.line((x+4,y,x+15,y),fill=light,width=2)
    elif mark in ("leaf","apple"):
        for x,y in ((65,124),(125,142),(177,108)):
            d.ellipse((x-23,y-19,x+23,y+18),fill=c)
            d.line((x-25,y+30,x+19,y-17),fill=line,width=3)
        d.line((86,177,177,101),fill=c,width=4)
    elif mark in ("hills","stripe"):
        for i in range(4):d.line([(14,143+i*10),(85,102+i*10),(132,132+i*10),(188,98+i*10),(242,126+i*10)],fill=c,width=5)
    elif mark=="swatch":
        for i,tint in enumerate(("sagegreen","teal","navy_1","terracotta","softyellow")):
            d.polygon(((19+i*43,111),(54+i*43,104),(54+i*43,164),(19+i*43,171)),fill=pal[tint],outline=line)
    elif mark=="parcel":
        d.polygon([(71,111),(126,90),(186,114),(135,138)],fill=c)
        d.polygon([(71,116),(132,143),(132,185),(72,158)],fill=c)
        d.polygon([(138,143),(186,120),(186,161),(138,184)],fill=c)
    elif mark=="cup":
        d.rounded_rectangle((76,112,154,164),radius=15,fill=c);d.arc((140,113,183,149),260,100,fill=c,width=8);d.line((66,175,174,175),fill=c,width=5)
    elif mark=="arrow":
        d.polygon([(62,123),(144,123),(144,98),(185,138),(144,177),(144,152),(62,152)],fill=c)
    else:
        d.ellipse((66,88,191,181),outline=c,width=8);d.ellipse((79,98,177,170),outline=c,width=3)
        d.line((99,144,119,154,156,120),fill=c,width=5)
    d.rectangle((0,195,256,256),fill=c); d.text((12,203),sub,font=font(19),fill=light)
    d.line((13,241,102,241),fill=light,width=2)
    for i in range(17):d.line((168+i*4,235,168+i*4,248),fill=light,width=1+i%2)
    return im


def add_retail_art(atlas,palette):
    for i,art in enumerate(PRODUCT_ART,6):
        atlas.paste(tile(*art,palette),((i%3)*256,(i//3)*256))
    for i,(name,bg,ink) in enumerate(HEADERS,len(PRODUCT_ART)+6):
        im=Image.new("RGB",(256,256),palette[bg]); d=ImageDraw.Draw(im)
        d.line((6,112,249,112),fill=palette[ink],width=1); d.line((6,143,249,143),fill=palette[ink],width=1)
        d.text((128,128),name,font=font(20),fill=palette[ink],anchor="mm")
        atlas.paste(im,((i%3)*256,(i//3)*256))
