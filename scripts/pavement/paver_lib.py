"""Shared field generation for the Zombera pavement texture pack.

WHY A LATTICE INSTEAD OF RANDOM NOISE: every map in this pack must tile. The
sidewalk band is the largest mesh in the world and its material scale is tuned so
one texture tile is exactly 2.0 m along the path, so a visible seam would repeat
every 2 m down every street. Perlin/simplex noise tiles only if the frequency is
an integer and the permutation table wraps; a value-noise lattice that indexes its
corners modulo the grid size tiles for the same reason and is far cheaper to
reason about. Every noise call here therefore takes its lattice period from the
texture size, and NO feature is ever drawn across a tile edge without also being
drawn on the opposite edge.

GEOMETRY, IN METRES, IS THE UNIT OF THIS FILE. Nothing is specified in pixels
except the final resolution. A caller declares its texture's real-world size and
every distance below is converted once. That is what keeps a 10 mm expansion joint
10 mm at 1K, 2K and 4K - the failure mode of a pixel-specified pack is that the
joint silently scales with resolution.

Distances are computed as exact distance-to-a-periodic-line rather than by
rasterising a shape, so a joint is analytically sharp and the antialiasing is
driven by a real coverage width rather than by supersampling.
"""

import math

# The renderer writes 8-bit PNGs and Unity imports them; these are the two byte
# magnitudes everything below is written against.
BYTE_MAX = 255.0


# ---------------------------------------------------------------------------
# Tileable value noise
# ---------------------------------------------------------------------------

def _hash2(ix, iy, period, seed):
    """Deterministic hash of a lattice cell, wrapped to the tile period.

    The modulo is the whole point: it is what makes the noise seamless. A cell
    one step off the right edge hashes identically to the cell one step inside
    the left edge, so the interpolation across the seam is continuous.
    """
    x = (ix % period) & 0xFFFF
    y = (iy % period) & 0xFFFF
    h = (x * 374761393 + y * 668265263 + seed * 1442695040888963407) & 0xFFFFFFFF
    h = (h ^ (h >> 13)) & 0xFFFFFFFF
    h = (h * 1274126177) & 0xFFFFFFFF
    return ((h ^ (h >> 16)) & 0xFFFFFF) / float(0xFFFFFF)


def value_noise(x, y, period, seed=0):
    """Bilinear value noise on a wrapping lattice, in [0,1].

    `period` is the number of lattice cells across the texture, so it must be an
    integer for the wrap to be exact.
    """
    x0 = math.floor(x)
    y0 = math.floor(y)
    fx = x - x0
    fy = y - y0

    # Smoothstep, not linear: linear interpolation leaves visible lattice
    # creases at every cell boundary, which on a concrete surface reads as a
    # regular grid rather than as aggregate.
    sx = fx * fx * (3.0 - 2.0 * fx)
    sy = fy * fy * (3.0 - 2.0 * fy)

    n00 = _hash2(x0, y0, period, seed)
    n10 = _hash2(x0 + 1, y0, period, seed)
    n01 = _hash2(x0, y0 + 1, period, seed)
    n11 = _hash2(x0 + 1, y0 + 1, period, seed)

    a = n00 + (n10 - n00) * sx
    b = n01 + (n11 - n01) * sx
    return a + (b - a) * sy


def fbm(u, v, base_period, octaves, seed=0, gain=0.5, lacunarity=2):
    """Fractal sum of tileable value noise over normalised tile coords [0,1].

    Each octave doubles the lattice period, so every octave wraps independently
    and the sum does too. `base_period` must be a positive integer.
    """
    total = 0.0
    norm = 0.0
    amp = 1.0
    period = max(1, int(base_period))
    for o in range(octaves):
        total += value_noise(u * period, v * period, period, seed + o * 101) * amp
        norm += amp
        amp *= gain
        period *= lacunarity
    return total / norm if norm > 0.0 else 0.0


def ridged(u, v, base_period, octaves, seed=0):
    """fbm folded to a ridge field - the crack and broom-streak primitive."""
    n = fbm(u, v, base_period, octaves, seed)
    return 1.0 - abs(n * 2.0 - 1.0)


# ---------------------------------------------------------------------------
# Periodic geometry: joints, grooves, domes
# ---------------------------------------------------------------------------

def periodic_line_dist(coord, spacing, offset=0.0):
    """Shortest distance from `coord` to any line of a periodic family.

    Exact, and continuous across the tile edge - which is the property a raster
    implementation of "draw a joint at v=0 and v=1" does not have, and which
    shows up as a doubled or broken joint at the seam.
    """
    d = (coord - offset) % spacing
    return min(d, spacing - d)


def band_mask(dist, half_width, softness):
    """Antialiased mask that is 1 inside a band of `half_width` and 0 outside.

    `softness` is the coverage falloff in the SAME units as `dist`, so it should
    be derived from metres-per-texel and therefore shrinks as resolution rises.
    Clamped so a caller cannot produce a negative-width transition.
    """
    s = max(softness, 1e-9)
    return _smoothstep(half_width + s, half_width - s, dist)


def _smoothstep(edge1, edge0, x):
    """1 when x <= edge0, 0 when x >= edge1, smooth in between."""
    if edge1 <= edge0:
        return 1.0 if x <= edge0 else 0.0
    t = (x - edge0) / (edge1 - edge0)
    if t <= 0.0:
        return 1.0
    if t >= 1.0:
        return 0.0
    return 1.0 - (t * t * (3.0 - 2.0 * t))


def dome_height(dx, dy, radius):
    """Height of a spherical cap at offset (dx,dy), or 0 outside it.

    Tactile paving domes are specified by RADIUS AND HEIGHT separately, so the
    cap is a scaled sphere rather than a hemisphere - a hemisphere would make
    every dome as tall as it is wide, which is why procedural tactile paving
    usually reads as bubbles instead of as truncated domes.
    """
    r2 = dx * dx + dy * dy
    if r2 >= radius * radius:
        return 0.0
    return math.sqrt(max(0.0, 1.0 - r2 / (radius * radius)))


# ---------------------------------------------------------------------------
# Height -> maps
# ---------------------------------------------------------------------------

def normals_from_height(height, w, h, metres_per_texel, strength, flip_green=False):
    """Tangent-space normal map from a height field, via central differences.

    Central differences rather than forward: a forward difference biases every
    slope by half a texel, which on a symmetric groove shows as the two walls
    having different widths. The wrap indices are what keep the normal map
    seamless - the tile edge is differentiated against the opposite edge, exactly
    as the height field intends.

    `flip_green` exists because the G channel convention is a property of the
    target renderer, not of the data. It is a parameter rather than a constant so
    it can be settled by looking at a render instead of by arguing about it.
    """
    out = bytearray(w * h * 3)
    inv = 0.5 / metres_per_texel
    for j in range(h):
        jm = (j - 1) % h
        jp = (j + 1) % h
        row = j * w
        row_m = jm * w
        row_p = jp * w
        for i in range(w):
            im = (i - 1) % w
            ip = (i + 1) % w
            dzdx = (height[row + ip] - height[row + im]) * inv
            dzdy = (height[row_p + i] - height[row_m + i]) * inv

            nx = -dzdx * strength
            ny = dzdy * strength if flip_green else -dzdy * strength
            nz = 1.0
            ln = math.sqrt(nx * nx + ny * ny + nz * nz)
            o = (row + i) * 3
            out[o + 0] = _byte(nx / ln * 0.5 + 0.5)
            out[o + 1] = _byte(ny / ln * 0.5 + 0.5)
            out[o + 2] = _byte(nz / ln * 0.5 + 0.5)
    return out


def ao_from_height(height, w, h, metres_per_texel, radius_m, strength):
    """Cheap ambient occlusion: height deficit against a wide local average.

    A proper AO bake is a horizon search per texel; this is a blurred-height
    comparison. It is chosen deliberately because the features that matter here
    are shallow grooves and pits, and for those the two agree - the blur radius
    is simply set wider than the feature so a groove always reads as lower than
    its surroundings.
    """
    blurred = _box_blur_wrapped(height, w, h, max(1, int(radius_m / metres_per_texel)))
    out = bytearray(w * h)
    for p in range(w * h):
        deficit = blurred[p] - height[p]
        occ = 1.0 - max(0.0, deficit) * strength
        out[p] = _byte(max(0.0, min(1.0, occ)))
    return out


def _box_blur_wrapped(src, w, h, radius):
    """Separable box blur with wrapped edges, so AO does not darken the seam."""
    tmp = [0.0] * (w * h)
    span = 2 * radius + 1
    for j in range(h):
        row = j * w
        acc = 0.0
        for k in range(-radius, radius + 1):
            acc += src[row + (k % w)]
        for i in range(w):
            tmp[row + i] = acc / span
            acc -= src[row + ((i - radius) % w)]
            acc += src[row + ((i + radius + 1) % w)]

    out = [0.0] * (w * h)
    for i in range(w):
        acc = 0.0
        for k in range(-radius, radius + 1):
            acc += tmp[((k % h) * w) + i]
        for j in range(h):
            out[j * w + i] = acc / span
            acc -= tmp[((j - radius) % h) * w + i]
            acc += tmp[((j + radius + 1) % h) * w + i]
    return out


# ---------------------------------------------------------------------------
# Bytes, colour, and writing
# ---------------------------------------------------------------------------

def _byte(x):
    """Clamp to [0,1] and quantise. One place, so rounding is consistent."""
    if x <= 0.0:
        return 0
    if x >= 1.0:
        return 255
    return int(x * BYTE_MAX + 0.5)


def srgb_to_linear(c):
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4


def linear_to_srgb(c):
    if c <= 0.0:
        return 0.0
    if c >= 1.0:
        return 1.0
    return c * 12.92 if c <= 0.0031308 else 1.055 * (c ** (1.0 / 2.4)) - 0.055


def mix(a, b, t):
    return a + (b - a) * t


def mix_rgb(a, b, t):
    return (a[0] + (b[0] - a[0]) * t,
            a[1] + (b[1] - a[1]) * t,
            a[2] + (b[2] - a[2]) * t)


def grey(v):
    """A single byte value to an RGB triple."""
    return (v, v, v)


class Canvas:
    """An RGB byte buffer plus its real-world size.

    Holding metres-per-texel here rather than at each call site is what makes the
    'geometry is in metres' rule enforceable: every helper that needs a distance
    asks the canvas, and there is exactly one place where the conversion lives.
    """

    def __init__(self, width, height, metres_x, metres_y):
        self.w = width
        self.h = height
        self.metres_x = metres_x
        self.metres_y = metres_y
        # Two scale factors, not one. A pack whose texture covers a
        # non-square patch of ground has anisotropic texel density, and using a
        # single average would make a circular dome elliptical.
        self.m_per_texel_x = metres_x / width
        self.m_per_texel_y = metres_y / height
        self.data = bytearray(width * height * 3)

    def u(self, i):
        """Normalised tile coordinate of column i, at the texel CENTRE.

        The half-texel offset matters: sampling at i/w puts every feature half a
        texel off centre, which at a 10 mm joint is a visible asymmetry between
        the two walls of the groove.
        """
        return (i + 0.5) / self.w

    def v(self, j):
        return (j + 0.5) / self.h

    def x_m(self, i):
        """Distance in metres from the tile's left edge to column i's centre."""
        return (i + 0.5) * self.m_per_texel_x

    def y_m(self, j):
        return (j + 0.5) * self.m_per_texel_y

    def set(self, i, j, rgb):
        o = (j * self.w + i) * 3
        self.data[o + 0] = _byte(rgb[0])
        self.data[o + 1] = _byte(rgb[1])
        self.data[o + 2] = _byte(rgb[2])

    def set_byte(self, i, j, r, g, b):
        o = (j * self.w + i) * 3
        self.data[o + 0] = r
        self.data[o + 1] = g
        self.data[o + 2] = b


def write_png(path, width, height, data, colour_type=2, level=6):
    """Minimal PNG writer - deterministic, no imaging library required.

    Kept identical in spirit to scripts/blender/make_chainlink_texture.py so the
    pack has one dependency surface (zlib) rather than two, and so a generated
    texture is byte-reproducible from its script and seed alone.

    `level` defaults to 6, NOT zlib's maximum of 9. Measured on this pack, level
    9 made every write several times slower to save ~10% of file size, and on a
    2048x2048 normal map that is around 4 MB of raw data per call - a cost paid
    once per map for a benefit nobody sees. Raise it only for a final shipping
    bake where the extra minutes buy real bytes.
    """
    import struct
    import zlib

    def chunk(tag, payload):
        return (struct.pack(">I", len(payload)) + tag + payload +
                struct.pack(">I", zlib.crc32(tag + payload) & 0xFFFFFFFF))

    bpp = 4 if colour_type == 6 else 3
    stride = width * bpp
    raw = bytearray()
    rows = bytearray(stride * height)
    rows[:] = data[:stride * height]
    for y in range(height):
        raw.append(0)  # filter: none
        raw.extend(rows[y * stride:(y + 1) * stride])

    out = b"\x89PNG\r\n\x1a\n"
    out += chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, colour_type, 0, 0, 0))
    out += chunk(b"IDAT", zlib.compress(bytes(raw), level))
    out += chunk(b"IEND", b"")
    with open(path, "wb") as fh:
        fh.write(out)


def height_to_grey_bytes(height):
    """Height field [0,1] to a single-channel grey RGB buffer (for previews)."""
    out = bytearray(len(height) * 3)
    for p, hgt in enumerate(height):
        b = _byte(hgt)
        o = p * 3
        out[o] = b
        out[o + 1] = b
        out[o + 2] = b
    return out


def height_to_bytes(height):
    """Metre-valued height field to an 8-bit grey buffer, plus the span it used.

    Rescaled across the field's OWN range so the full 0-255 range is used. An
    absolute metre scale would squeeze a 20 mm relief into about 2% of the range
    and quantise it to a handful of levels, which shows up as visible terracing
    on a groove wall.

    Returns (bytes, span_metres). The span is returned rather than inferred by
    the caller because it is what a displacement node must multiply by to get
    metres back, and recomputing it from the quantised bytes would lose the
    precision the float field had.
    """
    if not height:
        return bytes(0), 0.0
    lo = min(height)
    hi = max(height)
    span = hi - lo
    out = bytearray(len(height) * 3)
    if span <= 1e-12:
        return bytes(out), 0.0
    inv = 1.0 / span
    for p, h in enumerate(height):
        b = _byte((h - lo) * inv)
        o = p * 3
        out[o] = b
        out[o + 1] = b
        out[o + 2] = b
    return bytes(out), span


def write_height_png(path, height, w, h):
    """Write a height field as a grey PNG and return the metre span it encodes."""
    data, span = height_to_bytes(height)
    write_png(path, w, h, data, 2)
    return span
