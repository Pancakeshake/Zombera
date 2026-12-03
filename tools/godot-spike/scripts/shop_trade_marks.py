"""Original two-ink trade marks for the projecting and painted shop signs."""
from PIL import Image, ImageDraw


def trade_mark(profile, ground, ink, accent):
    size = 384
    art = Image.new("RGB", (size, size), ground)
    draw = ImageDraw.Draw(art)

    def box(coords):
        return tuple(round(v*3) for v in coords)

    def line(points, color=ink, width=4):
        draw.line([box(pt) for pt in points], fill=color, width=width*3, joint="curve")

    def oval(bounds, color):
        draw.ellipse(box(bounds), fill=color)

    def poly(points, fill):
        draw.polygon([box(pt) for pt in points], fill=fill)

    if profile == "bakery":
        line([(44,95),(66,68),(82,32)], width=4)
        for x,y in [(52,82),(59,70),(66,58),(73,46)]:
            poly([(x,y),(x-12,y-5),(x-15,y-17),(x-5,y-12)], ink)
            poly([(x+1,y),(x+13,y-1),(x+20,y-13),(x+9,y-10)], accent)
        line([(32,93),(47,102),(59,88)],accent,3)
    elif profile == "cafe":
        draw.arc(box((76,55,102,78)), 263, 92, fill=ink, width=15)
        draw.rounded_rectangle(box((31,53,83,83)), radius=24, fill=ink)
        draw.rectangle(box((31,53,83,64)),fill=ink)
        line([(29,89),(89,89),(82,94),(38,94)], accent,3)
        for x in (46,61,75): line([(x,48),(x-3,42),(x+2,36),(x+1,29)], accent,2)
    elif profile == "butcher":
        points=[(29,79),(30,63),(43,44),(63,35),(86,38),(97,50),(94,67),(82,79),(61,90),(42,92)]
        poly(points,ink)
        line([(40,76),(41,63),(52,51),(68,45),(80,47)],ground,4)
        oval((68,52,82,65),accent);oval((72,55,78,61),ground)
        line([(51,78),(59,68),(69,66)],ground,3)
    elif profile == "corner-shop":
        line([(44,64),(61,39),(67,39),(86,64)],accent,5)
        poly([(27,61),(101,61),(90,91),(38,91)],ink)
        for x in (46,60,75):line([(x,68),(x+2,83)],ground,3)
        line([(26,59),(101,59)],ink,5)
    elif profile == "newsagent":
        poly([(32,33),(88,38),(88,49),(98,50),(94,93),(27,85)],ink)
        line([(86,51),(83,86),(94,88)],ground,3)
        line([(40,44),(78,47)],ground,5)
        poly([(38,52),(52,54),(51,68),(37,66)],accent)
        for y in (55,62,69):line([(58,y),(77,y+2)],ground,2)
        for y in (73,78):line([(36,y),(77,y+4)],ground,2)
    elif profile == "pharmacy":
        line([(72,60),(91,34)],accent,9)
        draw.pieslice(box((28,31,95,84)),0,180,fill=ink)
        line([(26,56),(97,56)],ink,5)
        poly([(57,80),(69,80),(69,86),(79,91),(48,91),(57,85)],ink)
    elif profile == "clothing-shop":
        draw.arc(box((55,34,71,51)),185,460,fill=accent,width=10)
        line([(63,50),(63,58),(30,77),(30,82),(96,82),(96,77),(64,58)],ink,4)
        line([(43,91),(83,91)],accent,2)
    elif profile == "takeaway":
        poly([(24,65),(38,49),(57,43),(73,46),(88,57),(103,46),(100,65),(103,82),(88,72),(72,83),(52,85),(37,79)],ink)
        draw.arc(box((33,46,59,81)),284,70,fill=ground,width=10)
        oval((36,58,41,63),ground)
        for x in (58,67):line([(x,55),(x+6,63),(x,72)],accent,2)
    else:
        return None
    return art.resize((128,128),Image.Resampling.LANCZOS)
