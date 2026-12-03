# Godot house kits

The city uses 105 named building assemblies. The residential collection contains 21 houses, three townhouse rows, one terrace row, one semi-detached pair and nine apartment buildings. The catalog ID, footprint and origin tie each mesh to world placement, room layouts and entry points.

## From floor plan to street

| Stage | Owner and inputs | Output |
|---|---|---|
| Architecture | `A:/Zombera/artifacts/offline-world/building-library/layouts/<id>.json` describes storeys, outlines, rooms, openings and roofs. The matching `templates/<id>.template.json` records the modular part keys, transforms and dimensions. | A saved assembly in metres under `models/<id>.obj`. The catalog records source hashes and historical geometry checks. |
| Game mesh | `scripts/orch/world-viewer/rebuild-kit-glbs.mjs` reads the assembled OBJ and architectural brief. It centers the building, converts coordinates, removes internal seams and merges coplanar faces. It fits residential window sashes and builds the leaf, jamb, panels, glazing and hardware for each door from its opening. | A GLB with named `KitSlot_*` surfaces, its entry in `kit/index.json` and the ground-floor outlines and entrance anchors in `kit/architecture.json`. A filtered build updates matching GLBs in the destination and preserves the existing index. |
| Lot placement | `BuildingKitAssigner` and `BuildingKitMatcher` select an eligible kit by use, district and dimensions, apply orientation and grading, and vary adjacent lots. `GodotKitBuildingStreamer` batches the nearby instances of each kit. | The city renders the exterior. Each authored threshold gets terrain-fitted steps, a landing or a vehicle ramp. The entry surface feeds movement height as well as rendering. The cutaway takes partitions and stairs from the full mesh. The interior subsystem furnishes the active rooms. Door interaction and collision use the same perimeter and transformed opening as the rendered kit. |
| Surface finish | `GodotKitLibrary` maps each named surface to its finish. The shared building material uses local metre-scaled coordinates, the project's palette and three mipmapped texture arrays. | Exterior, interior and cutaway meshes keep the finish after batching. Albedo uses sRGB. Normal and mask data are linear. Mask RGBA stores metallic, occlusion, tint coverage and smoothness. |

The development player resolves the geometry from `A:/ZomberaTemp/wb-par/viewer-current/kit/` on this machine. A packaged player can read the same files from `data/kit/`. Use the release script's `-IncludeKits` option to stage them. The material arrays and sign lettering atlas ship in the Godot resource pack. Signed kits supply their own shopfront. The streetscape dresser adds curb props and uses its fallback facade for older kits. The original Unity prefabs and `orch asset house` belong to the earlier Unity generation pipeline.

## Rebuild and review

Use the canonical `A:/Zombera` checkout for the assembled models. Run the exporter from either checkout that contains the updated script. The optional final argument filters kit IDs with a regular expression. Use a staging directory when comparing edits against the live catalog.

```powershell
node A:/Zombera/scripts/orch/world-viewer/rebuild-kit-glbs.mjs A:/ZomberaTemp/house-kit-review/kit
```

To add a finish, start from `Condran_Material_Texture/Shared_Surface_Library/slots.json`. The exporter resolves the registered asset-library root and writes the Godot resources and `assets/house_surfaces/layers.json`. Keep existing layer indices stable when extending the array. Match new architectural slot names in the Godot loader.

```powershell
$project = 'A:/ZomberaTemp/wt-godot-playtest/tools/godot-spike'
python "$project/scripts/ExportHouseSurfaces.py"
dotnet build "$project/ZomberaGodotSpike.csproj" -c Debug
$godot = "$env:LOCALAPPDATA/Programs/Godot/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe"
$env:ZOMBERA_REPO_ROOT = 'A:/Zombera'
$out = 'A:/ZomberaTemp/house-kit-review/captures'
& $godot --headless --path $project res://scenes/HouseKitReview.tscn -- $out
& "$project/scripts/Acquire-GodotGpuLock.ps1" -Owner house-review -Action {
    & $godot --windowed --position 16000,100 --path $project --rendering-driver d3d12 res://scenes/HouseKitReview.tscn -- $out house-cottage house-bungalow
}
```

Headless review checks the material assignment of every vertex on the batched exterior, full mesh and ground-floor cutaway. It also checks the camera-facing cutaway and verifies that each exported entrance releases its own collision span on a rotated, nonuniformly scaled lot. A graphical run additionally writes one PNG per requested kit. Omit the IDs to capture the entire catalog. After the output path use `--entrance` for the closed entry, `--open-entrance` for the hinged interaction, `--inside` for the ground-floor plan, or `--storefront` for the signed facade. For geometry changes, compare kit bounds, doorway and window anchors, entry stair profiles and architectural checks against the source catalog as well.

Use `--approach` to frame the whole landing, flight or vehicle apron and `--distant` to inspect the reduced exterior. The headless review checks both exterior representations, including the printable faces. The distance meshes live in `kit/lod/` alongside the full catalog. The player defaults to detailed exteriors throughout the kit streaming radius. Two measured city views on the target RX 6800 XT had lower frame times with that configuration. Set `ZOMBERA_BUILDING_DISTANCE_LOD=1` before launch to enable the reduced tier. In that configuration the city chooses each instance's mesh by lot size and distance. The active cutaway always uses the full kit. The player uses one exterior batch per kit and detail level by default. On an RX 6800 XT, splitting large groups into 128 m cells reduced submitted primitives in two occupied districts, improved frame times at a cottage and increased frame times at a shop. Set ZOMBERA_BUILDING_SPATIAL_BATCHES=1 before launch to use that mode. Both modes use the fitted exterior bounds and preserve cutaway instance ownership.

The ground-floor dresser uses the assigned kit's rooms, connections and exterior openings. Bedrooms reserve room for beds, living rooms for seating, and shops for a sales floor, checkout and back-of-house fixtures. Moving or rotating a lot moves those rooms with it. Preserve room and opening IDs when editing an existing plan so saved interactions keep their referents.

## Extending a store or house

The exporter fits projecting masonry sills to eligible openings, flashing to real parapet edges and screened vents to solid gable panels. The stepped apartment recovers its seven terrace membranes from the roof schedule. Its index distinguishes the completed crown height from the fit height used to place existing lots.

`kit-entry-lights.mjs` places powder-coated lanterns and opal bulkheads against a solid wall panel beside an entrance. It checks backing, projection, nearby glazing, signs and canopy posts before emitting geometry. Residential buttons use the same backing check. A fully glazed storefront can take a recessed downlight where a canopy slab provides a measured underside. The lens shares the building material and follows the window night setting. Each emitted fixture also records its diffuser position, normal and outward offset in the optional entryLights array. At night the streamer projects light onto nearby doors and steps from the four closest fixtures within 26 m of the camera target. Each light fades with distance, reaches 3.8 m and uses no shadow map. Daytime and distant views use the existing mesh batch. A lamp adds geometry to the detailed mesh and uses the existing batch. Use `--entry-light` and optionally `--dusk` in the Godot kit review to inspect a fixture.

Add the room functions and circulation to the layout, then assemble the modular shell and export it through the same GLB builder. Label doors, windows, stairs and sign boards in their source modules. The adjacent architecture file records these openings and rooms in kit-local metres. Instancing applies the same scale and rotation to their geometry and gameplay anchors.

Retail lettering is printed into the existing kit mesh. Face normals determine which side reads from the street. Projecting signs carry a separate mark on each face. To add a shop identity, edit the trade entry in `scripts/ExportShopLettering.py`. Rebuild the atlas from the exported sign sizes and the library palette, then import the texture in Godot.

```powershell
python "$project/scripts/ExportShopLettering.py" --architecture A:/ZomberaTemp/wb-par/viewer-current/kit/architecture.json
& $godot --headless --import --path $project
```
