"""Project-owned shelf labels. Graphics are printed over the shared carton or polymer surface."""

from PIL import Image, ImageDraw, ImageFont
from retail_art import HEADERS, PRODUCT_ART, add_retail_art

PRODUCTS = [
    ("PANTRY", "ROLLED OATS", "cream", "olive_drab"),
    ("HARVEST", "PENNE", "yellow_1", "terracotta"),
    ("MARKET", "GARDEN PEAS", "sagegreen", "green"),
    ("COAST", "TUNA FLAKES", "paleblue", "navy_1"),
    ("CITRUS", "ORANGE SODA", "softyellow", "orange"),
    ("SPRING", "MINERAL WATER", "cream", "teal"),
]


def draw_labels(output, colors):
    palette = {item["name"]: tuple(item["rgb"]) for item in colors}
    image = Image.new("RGB", (768, 256*((len(PRODUCTS)+len(PRODUCT_ART)+len(HEADERS)+2)//3)))
    for i, (name, description, base, ink) in enumerate(PRODUCTS):
        tile = Image.new("RGB", (256, 256), palette[base])
        draw = ImageDraw.Draw(tile)
        draw.rectangle((0, 0, 256, 30), fill=palette[ink])
        draw.rectangle((0, 197, 256, 255), fill=palette[ink])
        draw.text(
            (128, 61),
            name,
            anchor="mm",
            font=ImageFont.load_default(size=42),
            fill=palette["charcoal"],
        )
        draw.text(
            (128, 178),
            description,
            anchor="mm",
            font=ImageFont.load_default(size=23),
            fill=palette["charcoal"],
        )
        if i in (0, 1):
            for x in range(75, 175, 18):
                draw.ellipse((x, 91, x + 13, 135), fill=palette[ink])
                draw.line((x + 6, 94, x + 6, 151), fill=palette[ink], width=3)
        elif i in (2, 4):
            for x, y in ((84, 118), (119, 103), (151, 123)):
                draw.ellipse(
                    (x - 18, y - 18, x + 18, y + 18),
                    fill=palette[ink],
                    outline=palette["white"],
                    width=2,
                )
        elif i == 3:
            draw.ellipse((77, 96, 159, 134), fill=palette[ink])
            draw.polygon(((151, 114), (178, 92), (178, 139)), fill=palette[ink])
        else:
            draw.polygon(
                ((128, 84), (107, 116), (107, 130), (127, 141), (147, 129), (148, 116)),
                fill=palette[ink],
            )
        draw.text(
            (15, 225),
            "GENERAL PROVISIONS",
            anchor="lm",
            font=ImageFont.load_default(size=13),
            fill=palette["white"],
        )
        for x in range(175, 238, 4):
            draw.line((x, 214, x, 238), fill=palette["white"], width=1 + x % 3)
        image.paste(tile, ((i % 3) * 256, (i // 3) * 256))
    add_retail_art(image,palette)
    image.save(output)
