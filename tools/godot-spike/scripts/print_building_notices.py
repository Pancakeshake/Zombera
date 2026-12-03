"""Draw enamel door plaques and commercial opening times in the shared building atlas."""
import json
from PIL import ImageDraw, ImageFont


def paint_notices(atlas, project, palette, fonts):
    records = json.loads((project / "assets/house_surfaces/building-notices.json").read_text(encoding="utf-8"))
    if len(records) > 24:
        raise ValueError("Door notices exceed the 24 reserved print cells")
    draw = ImageDraw.Draw(atlas)
    title = ImageFont.truetype(str(fonts / "bahnschrift.ttf"), 26)
    caption = ImageFont.truetype(str(fonts / "segoeuib.ttf"), 15)
    exit_type = ImageFont.truetype(str(fonts / "bahnschrift.ttf"), 50)
    for i, (code, heading, detail) in enumerate(records):
        x, y = 1024 + i % 12 * 256, 1664 + i // 12 * 64
        hours = code in {"BAKE", "CHEM", "MARKET", "CAFE", "RETAIL"}
        ground = palette["field_green" if code == "EXIT" else "cream" if hours else "navy_1"]
        ink = palette["navy_1" if hours else "white"]
        draw.rectangle((x,y,x+255,y+63),fill=ground)
        draw.rectangle((x+4,y+4,x+251,y+59),outline=ink,width=2)
        if code == "EXIT":
            draw.text((x+128,y+32),heading,font=exit_type,fill=ink,anchor="mm")
        else:
            draw.text((x+128,y+23),heading,font=title,fill=ink,anchor="mm")
            draw.text((x+128,y+46),detail,font=caption,fill=ink,anchor="mm")
