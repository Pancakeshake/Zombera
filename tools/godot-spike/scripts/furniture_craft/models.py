"""Beds and living-room upholstery assembled from the same dimensional kit parts."""


def textile(tint="cream", style=0):
    return (0, tint, style)


def timber(tint="wood_1"):
    return (1, tint, 0)


def metal(tint="lightgray"):
    return (2, tint, 0)


def polymer(tint="charcoal"):
    return (3, tint, 0)


def paint(tint):
    return (4, tint, 0)


def feet(m, w, d, y):
    for a in (-1, 1):
        for b in (-1, 1):
            m.box((a * w / 2, y / 2, b * d / 2), (0.074, y, 0.074), timber("brown_1"))


def bed(m, single):
    w = 0.99 if single else 1.55
    feet(m, w - 0.16, 1.85, 0.19)
    m.box((0, 0.26, 0), (w, 0.19, 2.04), timber(), 0.025)
    m.box((0, 0.56, -1.00), (w + 0.03, 0.88, 0.09), timber("brown_1"), 0.035)
    m.box((0, 0.70, -0.942), (w - 0.12, 0.44, 0.043), textile("greige", 5), 0.019)
    for x in (-0.25, 0, 0.25):
        m.box((x * w, 0.70, -0.908), (0.012, 0.35, 0.012), textile("greige", 6))
    m.pad((0, 0.43, 0.018), (w - 0.03, 0.21, 2.00), textile("white"), textile("greige"))
    m.pad(
        (0, 0.558, 0.22),
        (w + 0.045, 0.14, 1.64),
        textile("greige", 1),
        textile("cream", 6),
    )
    m.pad(
        (0, 0.63, -0.45), (w + 0.042, 0.072, 0.265), textile("white"), textile("greige")
    )
    m.pad(
        (0, 0.635, 0.70),
        (w + 0.060, 0.073, 0.46),
        textile("teal", 3),
        textile("cream", 6),
    )
    for x in [0] if single else [-0.25 * w, 0.25 * w]:
        m.pad(
            (x, 0.592, -0.74),
            (0.66 if single else 0.65, 0.16, 0.36),
            textile("cream"),
            textile("white"),
            -3 if x < 0 else 3,
        )


def sofa(m, seats):
    w = {1: 0.90, 2: 1.70, 3: 2.24}[seats]
    feet(m, w - 0.20, 0.65, 0.16)
    m.box((0, 0.20, 0), (w - 0.09, 0.15, 0.78), timber("brown_1"), 0.021)
    m.pad(
        (0, 0.30, 0.015),
        (w - 0.08, 0.20, 0.82),
        textile("greige", 5),
        textile("greige", 6),
    )
    m.box((0, 0.49, -0.32), (w - 0.10, 0.44, 0.18), textile("greige", 5), 0.055)
    for sign in [-1, 1]:
        m.pad(
            (sign * (w / 2 - 0.085), 0.49, 0.01),
            (0.17, 0.37, 0.86),
            textile("greige", 5),
            textile("greige", 6),
        )
    pitch = (w - 0.36) / seats
    for i in range(seats):
        x = (i - (seats - 1) / 2) * pitch
        m.pad(
            (x, 0.443, 0.103),
            (pitch - 0.029, 0.185, 0.62),
            textile("greige", 5),
            textile("greige", 6),
        )
        m.pad(
            (x, 0.675, -0.207),
            (pitch - 0.045, 0.195, 0.43),
            textile("greige", 5),
            textile("greige", 6),
            lean=74,
        )
    for sign in [-1, 1] if seats > 1 else [1]:
        m.pad(
            (sign * (w / 2 - 0.345), 0.59, -0.095),
            (0.31, 0.14, 0.33),
            textile("sagegreen", 3),
            textile("cream"),
            sign * 14,
            lean=62,
        )


def checkout(m):
    m.box((0, 0.055, 0), (1.84, 0.11, 0.71), polymer())
    m.box((0, 0.47, -0.12), (1.82, 0.74, 0.49), paint("greige"), 0.014)
    m.box((-0.57, 0.46, 0.14), (0.65, 0.77, 0.40), timber(), 0.015)
    m.box((0.40, 0.76, 0.22), (0.87, 0.15, 0.31), metal(), 0.012)
    m.box((0, 0.90, 0), (1.93, 0.12, 0.79), metal(), 0.022)
    m.box((0.34, 0.962, 0), (1.07, 0.026, 0.56), polymer("charcoal"), 0.012)
    m.box((-0.57, 0.967, -0.02), (0.53, 0.034, 0.54), timber("wood_1"), 0.012)
    for x in (-0.43, 0.45):
        m.box((x, 0.52, -0.375), (0.82, 0.48, 0.014), timber(), 0.005)
    m.box((0, 0.73, -0.39), (1.80, 0.035, 0.025), metal())
    for x in (-0.82, 0.82):
        m.box((x, 0.45, -0.39), (0.035, 0.68, 0.027), metal())


def product(m, x, y, z, w, h, kind, tint, label):
    if kind == 0:
        m.box((x, y + h / 2, z), (w, h, w * 0.71), paint(tint))
        m.box(
            (x, y + h * 0.66, z + w * 0.36), (w * 0.85, h * 0.20, 0.005), paint("cream")
        )
        m.box(
            (x, y + h * 0.36, z + w * 0.36),
            (w * 0.54, h * 0.065, 0.006),
            paint("charcoal"),
        )
        m.label(x, y + h * 0.53, z + w * 0.37, w * 0.87, h * 0.82, label)
        if label in (0, 1):
            m.box((x, y + h + 0.01, z), (w * 0.95, 0.02, w * 0.5), paint(tint))
    else:
        r = w * 0.42
        if kind == 1:
            profile = [
                (0, r, None),
                (0.08 * h, r, metal()),
                (0.12 * h, r, paint(tint)),
                (0.67 * h, r, paint(tint)),
                (0.71 * h, r, paint("cream")),
                (0.86 * h, r, paint("cream")),
                (h, r, metal()),
            ]
        else:
            profile = [
                (0, r, polymer(tint)),
                (0.18 * h, r, polymer(tint)),
                (0.22 * h, r, paint("cream")),
                (0.60 * h, r, paint(tint)),
                (0.68 * h, r, polymer(tint)),
                (0.84 * h, r * 0.49, polymer(tint)),
                (h, r * 0.47, paint("cream")),
            ]
        m.cylinder((x, y, z), profile, paint(tint), sides=8)
        m.label(x, y + h * 0.46, z + r * 1.012, w * 0.58, h * 0.44, label)


def shelves(m, variant):
    refrigerated = variant in (4, 5)
    w = 1.32 if variant == 4 else 1.75
    h = 1.66 if refrigerated else 1.38
    d = 0.68 if refrigerated else 0.58
    m.box((0, 0.095, 0), (w, 0.19, d), paint("greige"), 0.018)
    m.box((0, h * 0.51, -d * 0.40), (w, h * 0.9, 0.055), paint("lightgray"))
    for sign in (-1, 1):
        m.box(
            (sign * (w / 2 - 0.03), h * 0.52, -d * 0.35),
            (0.056, h * 0.92, 0.075),
            metal(),
        )
        if refrigerated:
            m.box(
                (sign * (w / 2 - 0.04), h * 0.51, 0),
                (0.075, h, 0.95 * d),
                paint("greige"),
                0.012,
            )
    for lev in range(4):
        y = 0.21 + lev * (h - 0.33) / 3.6
        m.box((0, y, -0.01), (w - 0.05, 0.036, d * 0.91), metal())
        m.box((0, y - 0.005, d * 0.46), (w - 0.06, 0.043, 0.025), paint("greige"))
        for col in range(6):
            if (col + 2 * lev + variant) % 11 == 0:
                continue
            x = (col - 2.5) * w * 0.145
            tint = [
                "terracotta",
                "cream",
                "olive_drab",
                "teal",
                "yellow_1",
                "blue_1",
                "red",
                "greige",
            ][(col // 2 + lev * 2 + variant) % 8]
            kind = 0 if variant == 1 and lev != 2 else (variant + lev // 2) % 3
            label = (col // 2 + lev // 2 + variant) % 6
            product(
                m,
                x,
                y + 0.021,
                d * 0.16,
                w * 0.121,
                0.16 + 0.047 * ((col // 2 + variant + lev) % 3),
                kind,
                tint,
                label,
            )
            if col % 2 == 0:
                m.box((x, y - 0.002, d * 0.486), (0.11, 0.027, 0.007), paint("cream"))
    if refrigerated:
        m.box((0, h + 0.02, 0), (w, 0.16, d), paint("greige"), 0.02)
        m.box((0, h + 0.002, d * 0.51), (w * 0.86, 0.065, 0.012), paint("teal"))
    else:
        m.box((0, h - 0.065, -d * 0.39), (w, 0.09, 0.06), metal())


def wardrobe(m, compact):
    w, h, d = (0.88, 1.0, 0.44) if compact else (1.42, 1.95, 0.58)
    frame = timber("brown_1" if compact else "wood_1")
    front = timber("wood_1" if compact else "brown_1")
    z = d * 0.5
    m.box((0, 0.06, 0), (w - 0.10, 0.12, d - 0.10), front)
    m.box((0, (h + 0.10) / 2, -0.015), (w, h - 0.10, d - 0.03), frame, 0.012)
    m.box((0, h - 0.025, 0), (w + 0.030, 0.05, d + 0.025), front, 0.009)
    for sign in (-1, 1):
        x = sign * w * 0.248
        m.box((x, h * 0.52, z), (w * 0.484, h - 0.19, 0.034), front, 0.007)
        m.box((x, h * 0.55, z + 0.022), (w * 0.398, h * 0.65, 0.014), frame, 0.005)
        pull = sign * 0.080
        for y in (h * 0.49, h * 0.49 + 0.105):
            m.box((pull, y, z + 0.052), (0.018, 0.017, 0.044), metal("lightgray"))
        m.box((pull, h * 0.49 + 0.0525, z + 0.073), (0.017, 0.121, 0.017), metal("lightgray"))
