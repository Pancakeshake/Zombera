# Biome visual descriptions — for image generation

Derived from `WorldBiomePalette.asset` (surface stacks + authored elevation response) and the
`LandShareRanges` table. Colours are **indicative hex** to keep generated images consistent; the
in-game colour comes from the MicroSplat texture array, not from these values.

Share = authored share of allocatable land.

---

## World layout preamble (paste this first)

> Top-down orthographic satellite map of a fictional 12 km-wide continent, photorealistic terrain,
> subtle hillshading, no text or labels. The equator runs horizontally across the middle of the map
> with a hot wet band; temperature falls toward the top and bottom edges into cold boreal forest and
> finally polar ice. A dry subtropical belt sits either side of the equatorial band. Mountain ranges
> run in broken chains, with dry terrain on their lee side and wetter terrain on the windward side.
> Irregular coastlines with pale sandy beaches, turquoise shallow shelf, then deep blue ocean.

---

## Order to place them (north pole → south pole)

`Snow / AlpineSnow → Taiga → Forest, Wetland, Swamp → Plains, Hills, Mountains → Savanna, Scrubland → Badlands, Desert, Dunes → equatorial Forest/Swamp → mirror back down`

---

## 1. Ocean — 28 % of map
Deep blue open water. Shallow turquoise shelf near every coast, sandy floor visible in the shallows.
Surface: `Sand 0.7 / WetSand 0.2 / Dirt 0.1`. Hex `#123a5e`, shallows `#2f7fa8`.

## 2. Shore — ~2 % of map
Narrow pale beach band hugging every coastline, fusing into whatever biome sits behind it (a desert
coast is desert sand, an ashlands coast is black sand). Wet dark sand at the waterline fading to dry
pale sand inland. Surface: `Sand 0.7 / BlackSand 0.15 / Dirt 0.15`. Hex `#d8c9a0`.

## 3. Plains — 8–14 %
Bright rolling grassland, low and gently undulating, no rock, no trees. Yellow-green in drier
patches, richer green in wetter ones. Surface: `GrassGreen 0.55 / GrassYellow 0.45`.
Cliffs: dark grey rock, shading to *lighter* grey higher up. No snow. Hex `#7fa84e`.

## 4. Hills — 8–14 %
Same grassland palette but distinctly hilly and hummocky, with sparse dry grass on the steeper
faces and occasional dark grey rock outcrops breaking through. Surface: `GrassGreen 0.50 /
GrassYellow 0.35 / SparseGrass 0.15`. Cliffs: dark grey → lighter grey high. No snow. Hex `#6f9a46`.

## 5. Forest — 8–14 %
Dense closed-canopy woodland, mid-to-deep green, textured with leaf litter and dark soil showing in
clearings and on steep ground. Flat to gently rolling. Surface: `JungleFloor 0.50 / GrassGreen 0.35 /
Dirt 0.15`. Cliffs: dark grey → lighter grey. No snow. Hex `#3f6b39`.

## 6. Mountains — 4–10 %
Barren grey rock, sharply ridged and steeply faceted, snow-capped on the highest summits. Bare
exposed stone with snow-rock transition bands and dark shadowed cliffs. This is the only biome that
reliably carries a snow cap besides Snow/AlpineSnow. Surface: `CliffDark 0.45 / SnowRock 0.35 /
Snow 0.20`. Hex rock `#6f6961`, snow `#f2f6f8`.

## 7. Desert — 4–10 %
Hot ochre and tan sand plains, dune ripples, cracked dry ground. Critically: **no snow at any
elevation**, and where it rises into high ground the rock is **yellow-pink cliff** shading into
**red canyon rock** — not grey alpine rock. Surface: `DesertSand 0.60 / Sand 0.30 / SandCracks 0.10`.
Hex `#d9b26a`, canyon `#a8503c`, yellow rock `#c9a06a`.

## 8. Wetland — 4–10 %
Flat, very wet, murky olive and brown. Waterlogged mud mixed with wet pale sand and patches of
saturated grass. Low elevation, often adjacent to rivers or lakes. Surface: `SwampMud 0.45 /
WetSand 0.30 / GrassGreen 0.25`. Cliffs: dark wet rock. No snow. Hex `#6b7a54`.

## 9. Badlands — 4–10 %
Dramatic eroded badlands: dark **red canyon rock** in layered, sharply eroded formations, with black
scree and cracked dry ground between. The only biome whose ground is genuinely red. Surface:
`BlackDirt 0.40 / CliffRed 0.35 / SandCracks 0.25`. Cliffs: red canyon rock, pink accent high. No
snow. Hex `#8a3f32`, black ground `#2b2622`.

## 10. Savanna — 4–10 %
Dry golden-yellow grassland, sparse and open, with scattered dark red rock outcrops on the hills.
Warm and semi-arid. Surface: `MeadowGrass 0.60 / SparseGrass 0.40`. Cliffs: red rock, light grey
high. No snow. Hex `#a89f57`.

## 11. Taiga — 4–10 %
Cold northern coniferous forest. Dark olive and brown-green, needle-littered ground, sparse
scrubby undergrowth, low rolling terrain. Surface: `DryForestFloor 0.60 / SparseGrass 0.40`.
Cliffs: dark grey → light grey. Light snow cap on the highest ground only. Hex `#4a6b4d`, litter
`#5d5a3c`.

## 12. Snow — 2–7 %
High-altitude cold terrain: mostly white snowfields with exposed grey snow-rock and dark rock
showing through on the steepest faces. Surface: `Snow 0.50 / SnowRock 0.35 / CliffDark 0.15`.
Full snow cap. Hex `#eef2f5`.

## 13. Dunes — 2–7 %
The hottest, driest terrain: rolling wind-sculpted sand dunes in warm tan and pale gold, deep dune
ridges, crescent slip faces. **No snow**, and high ground stays sandy rather than turning to rock.
Surface: `DesertSand 0.70 / Sand 0.25 / SandCracks 0.05`. Hex `#e3c489`.

## 14. AlpineSnow — 2–7 %
Highest, coldest terrain. Nearly pure white snowfields over high rock, only the steepest faces
showing dark stone. Reads as glaciated summits. Surface: `Snow 0.60 / SnowRock 0.30 /
CliffDark 0.10`. Full snow cap. Hex `#f7fafc`.

## 15. Scrubland — 4–10 %
Semi-arid low scrub: dry sparse grass over dark soil, patchy and thin, with red-brown rock showing
through. Warmer and drier than plains, greener than badlands. Surface: `SparseGrass 0.40 /
MeadowGrass 0.30 / BlackDirt 0.30`. Cliffs: red rock / dark rock. No snow. Hex `#93904f`.

## 16. Swamp — 2–7 %
The wettest terrain: dark stagnant black-brown mud, dense wet vegetation, standing water, low and
flat. Surface: `SwampMud 0.70 / JungleFloor 0.30`. Cliffs: dark wet rock. No snow. Hex `#4b5740`.

## 17. Ashlands — 1–3 %
Volcanic. **Black ground** — black volcanic soil and black sand — with glowing orange-red lava
cracked across the steep faces and lava pooled as bright molten rock on the high ridges. Dark
volcanic rock flanks, no snow, no vegetation. Rare and isolated. Surface: `BlackDirt 0.45 /
BlackSand 0.20 / LavaGround 0.20 / LavaRock 0.15`. Hex ground `#241f1d`, lava `#d1481f`.

---

## Rules the generator must not break

- Only **Mountains, Snow, AlpineSnow** (and lightly Taiga) may show snow. **Desert, Dunes,
  Badlands, Ashlands never cap with snow** at any elevation.
- **Red canyon rock** belongs to **Badlands**; **yellow-pink rock** to **Desert/Dunes**;
  **grey alpine rock** to Mountains/Snow/AlpineSnow.
- **Lava only appears in Ashlands.**
- Ashlands ground is **black**, with lava as an accent — not a solid lava field.
- Coastal sand matches the biome behind it.
