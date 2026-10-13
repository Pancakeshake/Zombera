# Prop Classification — what each prop is for

**What this is.** The measurer guesses a prop's ROLE from its prefab name and can tell nothing else about it —
not whether it belongs indoors, not which room, not whether it is finished. This file is the register of what
each prop actually is, and it is the source of truth when the guess and the intent disagree.

**How it is used.** The machine-readable half is the exclusion list in
[`AgentScripts/CreateRoomPalettes.cs`](../../../AgentScripts/CreateRoomPalettes.cs) — a token list that switches
entries off inside indoor room palettes. Add a row here, add the token there, re-run that script. Nothing is
ever deleted: an excluded prop stays in its palette with `enabled = false`, so the decision is visible and one
tick to reverse.

**Why it matters more than it looks.** A palette that carries a wrong prop does not fail loudly — the prop is
simply placed, and an outdoor skip in a hallway reads as a broken tool. Worse, `Place` refuses a room outright
when a palette fails validation, so an entry the author rejected has to be *disabled* rather than flagged, or
the room gets nothing at all.

---

## Confirmed

| Prop / folder | Verdict | Where it was found | What was done |
|---|---|---|---|
| `Skip*` (municipal skip) | **Outdoor** | `Tables_0` — filed among tables | Token `Skip` excluded from every indoor palette |
| `Bench*`, the whole `Benches` folder (incl. `Broken`) | **Outdoor** (park benches) | drawn from by Hallway | Folder dropped from every palette |

## Suspected — tell me and I will move these to Confirmed

| Prop / folder | Suspected | Why |
|---|---|---|
| `Bins/Dumpsters/*` | Outdoor | A dumpster is a yard container; only `Bins/Trash Bins` is used, by Hallway |
| `SM_Dustbin*`, `SM_Dumpster*` | Outdoor or Storage, not Accessory | They measure as `Accessory` with `mountHeight 0`, i.e. a floor prop wearing a wall prop's role |
| `Closet*` | **Storage**, not Accessory | 50 entries in Bedroom; a wardrobe is floor-standing furniture, and the name-guesser filed it as wall clutter |
| `GasStove*`, cookers, ovens | **Appliance** | 21 entries in Kitchen; same mis-guess, and it matters because Kitchen *requires* Appliance |
| `Living Modular` folder | Not usable yet — misnamed or unfinished | No palette draws from it; 5 of its props are bad exports whose geometry sits 3.1–3.8 m from their own origin |

## Notes that affect placement rather than classification

| Thing | Detail |
|---|---|
| `Tables` folder is **two things** | Coffee and side tables (0.61–1.0 m) mixed with dining tables (1.18–1.94 m). Dining disables the `Table` entries under 1.10 m so a dining room is not dressed around a coffee table |
| `Cushioins` (folder name is misspelt) | Cushions measure as `Accessory` with `mountHeight 0`, i.e. floor props. A non-zero `MountHeight` means **wall-mounted** in this model, so typing a height would float one against a wall. `Cushion01` is attached to the **Seating role** at 0.45 m instead, and the floor entries are disabled |
| `Tables_0` is a mixed folder | It held a skip alongside tables; treat its contents as unvetted |

---

## The palettes as they stand

| Room type | Draws from | Required roles | Optional |
|---|---|---|---|
| `Bathroom` | `Bathroom` (hand-authored, 12 entries) | Bathing, Sanitary, Washing | Accessory |
| `LivingRoom` | `Sofas`, `Chairs`, `Tables`, `Cushioins` (200) | Seating, Table | — (the cushion rides on a seat) |
| `Bedroom` | `Beds`, `Closets`, `Drawers` (150) | Sleeping, Storage | Accessory |
| `Kitchen` | `Kitchen` (112) | Counter, Appliance | Washing, Accessory |
| `Dining` | `Tables`, `Chairs` (100) | Table | — (chairs fill around the table) |
| `Hallway` | `Tables_0`, `Bins/Trash Bins` (5) | — | Table, Accessory |

Every palette validates with **0 problems**, and every room type of the 4x6 residential packs: LivingRoom 2,
Hallway 2, Kitchen 4 (both orientations), Bedroom 3, Dining 1, Bathroom 4.

`Hallway` has almost no content that belongs in one — 5 entries after the outdoor ones came out, so it dresses
thinly. It needs props authored for it rather than a different mapping.
