"""Render the kit's business lettering from the project palette. Only the raster artwork ships as a texture."""
import argparse
import json
import math
import statistics
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont
from shop_trade_marks import trade_mark
from print_building_notices import paint_notices

PROJECT = Path(__file__).resolve().parents[1]
DEFAULT_LIBRARY = Path("A:/Condran_Game_Assets/Condran_Material_Texture/Shared_Surface_Library")
DEFAULT_CATALOG = Path("A:/Zombera/artifacts/offline-world/building-library/catalog.json")
CELL_W, CELL_H, FACE_W, COLUMNS = 512, 128, 384, 8
# Wordmark, trade line, visual family. All other public facilities use their catalog name.
TRADES = {
    "bakery": ("Flour & Field", "NEIGHBOURHOOD BAKERY", "heritage"),
    "bank": ("Union Bank", "REGIONAL BANKING", "civic"),
    "bank-2": ("Mutual Bank", "MEMBER SERVICES", "civic"),
    "bottle-shop": ("Bottle Yard", "WINE AND SPIRITS", "deco"),
    "bowling-alley": ("LANES", "TENPIN BOWLING", "deco"),
    "brewery": ("Foundry", "BREWING COMPANY", "heritage"),
    "butcher": ("GRAINGER", "FAMILY BUTCHERS", "trade"),
    "cafe": ("Juniper", "COFFEE HOUSE", "deco"),
    "clinic": ("Civic Health", "MEDICAL CLINIC", "civic"),
    "clothing-shop": ("THREAD", "CLOTHING COMPANY", "deco"),
    "corner-shop": ("Corner Stores", "GROCERY & PROVISIONS", "market"),
    "dental-surgery": ("Civic Dental", "DENTAL SURGERY", "civic"),
    "diner": ("West End", "FAMILY DINER", "deco"),
    "drive-through-food": ("Roadhouse", "GRILL & DRIVE THROUGH", "trade"),
    "garden-centre": ("Fernbank", "NURSERY & GARDEN", "market"),
    "gas-station": ("FORECOURT", "FUEL AND SERVICE", "trade"),
    "gym": ("FOUNDRY", "STRENGTH CLUB", "trade"),
    "hardware-store": ("HARTLEY", "HARDWARE & TIMBER", "trade"),
    "hotel": ("The Regent", "HOTEL", "heritage"),
    "mechanic": ("ARMSTRONG", "MOTOR REPAIRS", "trade"),
    "motel": ("Palms Motel", "MOTOR INN", "deco"),
    "neighbourhood-bar": ("The Local", "PUBLIC BAR", "heritage"),
    "newsagent": ("THE PRESS", "NEWSAGENT & STATIONERY", "market"),
    "nightclub": ("AFTER DARK", "MUSIC CLUB", "deco"),
    "pharmacy": ("Civic Pharmacy", "PRESCRIPTIONS", "civic"),
    "post-office": ("POST OFFICE", "POSTAL SERVICES", "trade"),
    "print-works": ("INKWORKS", "PRINT & LETTERPRESS", "trade"),
    "pub": ("The Exchange", "PUBLIC HOUSE", "heritage"),
    "restaurant": ("Briar", "DINING ROOM", "heritage"),
    "shopping-mall": ("The Arcade", "SHOPPING CENTRE", "deco"),
    "supermarket": ("Harvest Market", "FRESH FOOD & GROCERIES", "market"),
    "takeaway": ("Fish & Fry", "TAKEAWAY", "market"),
    "twin-cinema": ("THE ROXY", "TWIN CINEMA", "deco"),
    "vet-clinic": ("Fernbank Vets", "VETERINARY CLINIC", "market"),
    "deli": ("The Deli", "DELICATESSEN", "heritage"),
}
STYLES = {
    "heritage": ("georgiab.ttf", "brown_1", "cream", "yellow_1"),
    "market": ("georgiab.ttf", "field_green", "cream", "softyellow"),
    "trade": ("bahnschrift.ttf", "navy_1", "white", "orange_1"),
    "deco": ("georgia.ttf", "teal", "cream", "softyellow"),
    "civic": ("segoeuib.ttf", "navy_1", "white", "paleblue"),
}

def face(name, trade, style, palette, fonts, aspect, profile):
    family, ground, ink, accent = STYLES[style]
    width = round(CELL_H * aspect)
    face = Image.new("RGB", (width, CELL_H), palette[ground])
    mark = trade_mark(profile, palette[ground], palette[ink], palette[accent])
    draw = ImageDraw.Draw(face)
    def type_at(words, xy, family, size, limit, color):
        while size > 8:
            font = ImageFont.truetype(str(fonts/family), size)
            if draw.textlength(words, font=font) <= limit: break
            size -= 1
        draw.text(xy, words, font=font, fill=palette[color], anchor="mm")
    if style in ("heritage", "deco"):
        for y in (9, 118): draw.line((16,y,width-16,y),fill=palette[accent],width=2)
    elif style == "trade":
        draw.rectangle((9,14,16,113),fill=palette[accent])
    if trade and aspect >= 4.7:
        split = round(width * .64)
        inset = 89 if mark is not None else 0
        if mark is not None: face.paste(mark.resize((96,96),Image.Resampling.LANCZOS),(3,16))
        type_at(name,((split+inset)/2,64),family,78,split-inset-54,ink)
        draw.line((split,28,split,99),fill=palette[accent],width=2)
        words = trade.split(" ")
        pivot = max(1, len(words)//2)
        for y,phrase in ((48,words[:pivot]), (80,words[pivot:])):
            type_at(" ".join(phrase),((width+split)/2,y),"segoeuib.ttf",28,width-split-24,ink)
    else:
        type_at(name,(width/2,54 if trade else 65),family,64,width-36,ink)
        if trade: type_at(trade,(width/2,94),"segoeuib.ttf",18,width-36,ink)
    art = Image.new("RGB", (CELL_W, CELL_H), palette[ground])
    art.paste(face.resize((FACE_W,CELL_H), Image.Resampling.LANCZOS))
    draw = ImageDraw.Draw(art)
    monogram = ''.join(w[0] for w in name.split() if w.lower() not in ('the','and','&'))[:2].upper()
    draw.rounded_rectangle((FACE_W+8,8,CELL_W-9,119), radius=15, outline=palette[accent], width=3)
    if mark is None:
        type_at(monogram,(FACE_W+64,62),family,56,95,ink)
    else:
        art.paste(mark.crop((16,16,112,112)),(FACE_W+16,16))
    return art

def main():
    parser=argparse.ArgumentParser()
    parser.add_argument('--library',type=Path,default=DEFAULT_LIBRARY)
    parser.add_argument('--catalog',type=Path,default=DEFAULT_CATALOG)
    parser.add_argument('--fonts',type=Path,default=Path('C:/Windows/Fonts'))
    parser.add_argument('--architecture',type=Path,default=Path('A:/ZomberaTemp/wb-par/viewer-current/kit/architecture.json'))
    args=parser.parse_args()
    architecture=json.loads(args.architecture.read_text())['kits']
    defs=json.loads((args.library/'palette.json').read_text())
    palette={p['name']:tuple(p['rgb']) for p in defs}
    catalog=json.loads(args.catalog.read_text())['models']
    # Dwelling kits receive signs only where their source contains a real face, such as an apartment lobby.
    profiles=sorted(set(catalog)|set(TRADES))
    height=2**math.ceil(math.log2(math.ceil(len(profiles)/COLUMNS)*CELL_H))
    atlas=Image.new('RGB',(COLUMNS*CELL_W,height))
    metrics={}
    for i,k in enumerate(profiles):
        fallback = ' '.join(w.title() for w in k.split('-') if not w.isdigit())
        name,trade,style=TRADES.get(k,(fallback,'','civic'))
        fascias=[s['width']/s['height'] for s in architecture.get(k,{}).get('signs',[]) if s['kind']=='fascia']
        aspect=round(min(9,max(1.2,statistics.median(fascias))),3) if fascias else 3
        metrics[k]=[i,aspect]
        atlas.paste(face(name,trade,style,palette,args.fonts,aspect,k),(i%COLUMNS*CELL_W,i//COLUMNS*CELL_H))
    # The last two rows hold high-resolution floor numbers for communal stair landings.
    if len(profiles) > 106 or atlas.size != (4096,2048):
        raise ValueError('Shop and landing artwork need disjoint regions in the registered atlas')
    draw=ImageDraw.Draw(atlas)
    large=ImageFont.truetype(str(args.fonts/'bahnschrift.ttf'),90)
    small=ImageFont.truetype(str(args.fonts/'segoeuib.ttf'),30)
    for level in range(32):
        x, y = level%16*256, 1792+level//16*128
        draw.rectangle((x,y,x+255,y+111),fill=palette['navy_1'])
        draw.rectangle((x+6,y+10,x+14,y+100),fill=palette['softyellow'])
        draw.text((x+66,y+54),'FLOOR',font=small,fill=palette['cream'],anchor='mm')
        draw.text((x+178,y+54),f'{level:02}' if level else 'G',font=large,fill=palette['white'],anchor='mm')
    paint_notices(atlas, PROJECT, palette, args.fonts)
    out=PROJECT/'assets/house_surfaces'
    atlas.save(out/'shop-lettering.png',optimize=True)
    (out/'shop-lettering.json').write_text(json.dumps(metrics,indent=2)+'\n')
if __name__=='__main__': main()
