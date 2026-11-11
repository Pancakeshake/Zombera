#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>Folder holding the flat/parapet roof configs used for commercial buildings.</summary>
        private const string CommercialRoofTypesFolder = "Assets/02_Shared/ScriptableObjects/Buildings/RoofTypes/Flat";

        private static string GenerateNormalized(GeneratorSettings normalizedSettings)
        {
            // Cleared HERE, at the top, so a run that fails part-way still shows the steps it reached rather
            // than leaving the previous run's timings on screen to be read as this one's.
            BeginGenerationTimings();

            using var randomScope = new UnityRandomStateScope();

            var context = CreateGenerationContext(normalizedSettings);

            using (Step("Resolve prefab dependencies"))
            {
                if (!TryResolvePrefabDependencies(context, out var dependencyError))
                    return FailGeneration(dependencyError);
            }

            using (Step("Output folder"))
                EnsureFolderExists(context.OutputFolder);

            using (Step("Plan (rooms, walls, doors)"))
            {
                if (!TryComputeGenerationPlan(context, out var planningError))
                    return FailGeneration(planningError);
            }

            // THE SKIN IS APPLIED DURING THE BUILD, not after it. See ApplySkinFromTable: the prefab is
            // written once with its materials already set, where it used to be written, reloaded and written
            // again — a round trip that measured 1095 ms against 21 ms of actual material work.
            string assetPath;
            using (Step("Build & save prefab"))
                assetPath = BuildHierarchyAndSavePrefab(context);

            if (string.IsNullOrWhiteSpace(assetPath))
            {
                EndGenerationTimings(null);
                return null;
            }

            // The ledger can only be flushed now. Every note it carries — the interior wall plan, the arch
            // spans, the per-edge accounting — is written during PlanFloorRooms and the hierarchy build,
            // both of which run after the door cells are known. Flushing at the door step wrote a file with
            // the boundary and room rows but none of the notes, which is why several rounds were spent
            // reading a ledger that could not have shown the defect it was added to show.
            using (Step("Ledger"))
                HousePlanLedger.FinishRun();

            // The proxy is NOT baked here any more. It has to be built AFTER the plan exists (the proxy stamps
            // the plan's hash) and in place when it already exists — Generate() runs that order at the end.

            EndGenerationTimings(assetPath);
            return assetPath;
        }

        /// <summary>
        ///     If <see cref="GeneratorSettings.SkinTable"/> is assigned, picks a zone-appropriate
        ///     <see cref="SkinSet"/> and applies it to the freshly-generated prefab.
        /// </summary>
        /// <summary>
        ///     Picks the zone's skin and applies it to the building WHILE IT IS STILL IN MEMORY, before it is
        ///     saved.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THIS USED TO RUN ON THE SAVED ASSET, and the round trip was the second largest cost in a run:
        ///     the prefab was written, read back with <c>LoadPrefabContents</c>, reskinned, and written AGAIN.
        ///     MEASURED on a 5x3: 80 ms to load and 1015 ms to re-save, against 21 ms to change the materials
        ///     themselves. The material work is the cheap part; the two serialisations of a large hierarchy
        ///     around it were the cost.
        ///     </para>
        ///     <para>
        ///     THE RESULT IS THE SAME HIERARCHY EITHER WAY. Reskinning walks renderers, and the room-material
        ///     passes below walk the same renderers, so neither cares whether the objects they are handed came
        ///     from a prefab load or from the build that produced them. The only thing the load added was a
        ///     prefab-instance link the save immediately re-established.
        ///     </para>
        /// </remarks>
        /// <returns>True when the skin changed anything.</returns>
        private static bool ApplySkinFromTable(GenerationContext context, GameObject root)
        {
            var table = context.Settings?.SkinTable;
            if (table == null)
            {
                Debug.Log(
                    "[ModularSingleLevelHouseGeneratorTool] No SkinTable assigned — prefab will use default kit materials. " +
                    "Assign a BuildingSkinTable in the generator's Lot Type section to auto-apply materials.");
                return false;
            }

            if (root == null)
                return false;

            var zoneName = context.BuildingCategory.ToString();
            Debug.Log(
                $"[ModularSingleLevelHouseGeneratorTool] Looking for skin zone '{zoneName}' in table '{table.name}'...");

            // Diagnostic: list available zones in the table.
            if (table.zones.Count > 0)
            {
                var zoneList = string.Join(", ", table.zones.ConvertAll(z => $"'{z.zoneName}' ({z.defaultSkins.Count} skins)"));
                Debug.Log($"[ModularSingleLevelHouseGeneratorTool] Table zones: {zoneList}");
            }
            else
            {
                Debug.LogWarning(
                    "[ModularSingleLevelHouseGeneratorTool] SkinTable has NO zone entries defined. Add zones like 'Residential', 'Commercial', etc.");
            }

            var skinSet = table.PickSkin(zoneName);
            if (skinSet == null)
            {
                Debug.LogWarning(
                    $"[ModularSingleLevelHouseGeneratorTool] No skin found for zone '{zoneName}' in SkinTable. " +
                    $"{(table.fallback != null ? $"Fallback '{table.fallback.name}' available but zone match failed." : "No fallback configured either.")} " +
                    "Prefab left with kit materials.");
                return false;
            }

            Debug.Log(
                $"[ModularSingleLevelHouseGeneratorTool] Picked skin set '{skinSet.name}' (weight: {skinSet.weight:F1}) for zone '{zoneName}'.");

            var skin = skinSet.BuildBuildingSkin(context.Random.ToSystemRandom());
            Debug.Log(
                $"[ModularSingleLevelHouseGeneratorTool] Built skin '{skin.Name}': " +
                $"WallExterior={(skin.WallExterior != null ? skin.WallExterior.name : "NULL")}, " +
                $"Default={(skin.Default != null ? skin.Default.name : "NULL")}");

            var changed = BuildingSkinReskinTool.ReskinRoot(root, skin);

            // Per-room floor materials (if configured on the table).
            // This is the sole authority for floor materials — SkinSet no longer sets Floor.
            if (table.roomFloorSkinConfig != null)
            {
                using (Step("Skin: room materials"))
                {
                    changed |= ApplyRoomFloorMaterials(root, context, table.roomFloorSkinConfig) > 0;
                    changed |= ApplyRoomInteriorWallMaterials(root, context, table.roomFloorSkinConfig);
                    changed |= ApplyRoomCeilingMaterials(root, context, table.roomFloorSkinConfig);
                }
            }

            if (changed)
                Debug.Log($"[ModularSingleLevelHouseGeneratorTool] Applied skin '{skin.Name}' (zone: {zoneName}).");
            else
                Debug.LogWarning(
                    "[ModularSingleLevelHouseGeneratorTool] ReskinRoot returned false — no renderers matched or materials unchanged. " +
                    "Check that kit prefabs have Renderer components and that SkinSet materials are assigned.");

            return changed;
        }

        private static GenerationContext CreateGenerationContext(GeneratorSettings normalizedSettings)
        {
            var randomSeed = ResolveRandomSeed(normalizedSettings);
            var random = new GenerationRandom(randomSeed);
            var activeTemplate = ResolveActiveTemplate(normalizedSettings);
            var floorCount = ResolveFloorCount(normalizedSettings, activeTemplate);

            var context = new GenerationContext
            {
                Settings = normalizedSettings,
                Random = random,
                RandomSeed = randomSeed,
                KitFolder = ResolveKitFolder(normalizedSettings),
                OutputFolder = ResolveOutputFolder(normalizedSettings),
                ActiveTemplate = activeTemplate
            };

            var (width, depth) = ResolveFootprintDimensions(normalizedSettings, activeTemplate, random);
            context.Plan.Width = width;
            context.Plan.Depth = depth;
            context.Plan.FloorCount = floorCount;

            // Commercial buildings keep flat/parapet roofs only.
            context.BuildingCategory = activeTemplate != null
                ? activeTemplate.LotType
                : normalizedSettings.BuildingCategoryOverride;
            context.ActiveRoofType = ResolveRoofType(activeTemplate, random, context.BuildingCategory);

            SetupSkyscraperContext(normalizedSettings, context, width, depth, floorCount);

            return context;
        }

        private static string ResolveKitFolder(GeneratorSettings settings)
        {
            var kitConfig = settings.KitConfig;
            var folder = kitConfig != null && !string.IsNullOrWhiteSpace(kitConfig.kitFolder)
                ? kitConfig.kitFolder : settings.KitFolder;
            return string.IsNullOrWhiteSpace(folder) ? DefaultKitFolder : folder;
        }

        private static string ResolveOutputFolder(GeneratorSettings settings)
        {
            var kitConfig = settings.KitConfig;
            var folder = kitConfig != null && !string.IsNullOrWhiteSpace(kitConfig.outputFolder)
                ? kitConfig.outputFolder : settings.OutputFolder;
            return string.IsNullOrWhiteSpace(folder) ? DefaultOutputFolder : folder;
        }

        private static int ResolveFloorCount(GeneratorSettings settings, ResidentialHouseTemplate template)
        {
            // Manual override always wins when enabled.
            if (settings.UseManualGeneration)
                return Mathf.Clamp(settings.FloorCount, 1, MaxFloors);

            // Template-driven: use the template's preferred floor count.
            if (template != null && template.PreferredFloorCount > 0)
                return Mathf.Clamp(template.PreferredFloorCount, 1, MaxFloors);

            return Mathf.Clamp(settings.FloorCount, 1, MaxFloors);
        }

        private static (int width, int depth) ResolveFootprintDimensions(
            GeneratorSettings settings, ResidentialHouseTemplate template, GenerationRandom random)
        {
            var cap = FootprintCapFor(template); // shopping-mall dispatch
            int minW, maxW, minD, maxD;

            if (template != null)
            {
                minW = Mathf.Max(MinFootprintCells, template.MinFootprintWidth);
                maxW = ClampFootprintAxis(template.MaxFootprintWidth, minW, cap); // shopping-mall dispatch

                var templateMinD = template.MinFootprintDepth > 0
                    ? template.MinFootprintDepth
                    : template.MinFootprintWidth;
                var templateMaxD = template.MaxFootprintDepth > 0
                    ? template.MaxFootprintDepth
                    : template.MaxFootprintWidth;
                minD = Mathf.Max(MinFootprintCells, templateMinD);
                maxD = ClampFootprintAxis(templateMaxD, minD, cap); // shopping-mall dispatch
            }
            else
            {
                minW = Mathf.Clamp(settings.MinCells, MinFootprintCells, cap); // shopping-mall dispatch
                maxW = Mathf.Clamp(settings.MaxCells, MinFootprintCells, cap); // shopping-mall dispatch
                if (maxW < minW) maxW = minW;
                minD = minW;
                maxD = maxW;
            }

            // Resolve each axis independently — FixedWidthCells / FixedDepthCells pin their axis.
            var fixedWidth = UsesMallProgram(template) ? MallWidth : settings.FixedWidthCells; // shopping-mall dispatch
            var fixedDepth = UsesMallProgram(template) ? MallDepth : settings.FixedDepthCells; // shopping-mall dispatch
            var width = ResolveAxisCells(fixedWidth, minW, maxW, cap, random); // shopping-mall dispatch
            var depth = ResolveAxisCells(fixedDepth, minD, maxD, cap, random); // shopping-mall dispatch
            return (width, depth);
        }

        private static int ClampFootprintAxis(int maxValue, int minValue, int cap) // shopping-mall dispatch
        {
            var clamped = maxValue > 0
                ? Mathf.Min(cap, maxValue) // shopping-mall dispatch
                : cap; // shopping-mall dispatch
            return clamped < minValue ? minValue : clamped;
        }

        private static void SetupSkyscraperContext(
            GeneratorSettings settings, GenerationContext context,
            int width, int depth, int floorCount)
        {
            if (!settings.SkyscraperMode || settings.SkyscraperShrinkStartFloor >= floorCount ||
                UsesTowerProgram(context.ActiveTemplate)) // tower dispatch: straight prism, no setbacks
            {
                context.Plan.MinFootprintWidth = width;
                context.Plan.MinFootprintDepth = depth;
                context.Plan.EffectiveStairCount = floorCount - 1;
                context.Plan.NeedsStairs = floorCount > 1;
                return;
            }

            context.Plan.SkyscraperMode = true;
            context.Plan.FloorWidths = new int[floorCount];
            context.Plan.FloorDepths = new int[floorCount];
            context.Plan.FloorOffsets = new Vector3[floorCount];

            for (var level = 0; level < floorCount; level++)
            {
                int floorW, floorD;
                if (level < settings.SkyscraperShrinkStartFloor)
                {
                    floorW = width;
                    floorD = depth;
                }
                else
                {
                    var steps = level - settings.SkyscraperShrinkStartFloor + 1;
                    const int skyscraperMinCells = 3;
                    floorW = Mathf.Max(skyscraperMinCells, width - steps * settings.SkyscraperShrinkStep);
                    floorD = Mathf.Max(skyscraperMinCells, depth - steps * settings.SkyscraperShrinkStep);
                }

                context.Plan.FloorWidths[level] = floorW;
                context.Plan.FloorDepths[level] = floorD;
                context.Plan.FloorOffsets[level] = new Vector3(
                    (width - floorW) * CellSize * 0.5f,
                    0f,
                    (depth - floorD) * CellSize * 0.5f);
            }

            context.Plan.MinFootprintWidth = context.Plan.FloorWidths[floorCount - 1];
            context.Plan.MinFootprintDepth = context.Plan.FloorDepths[floorCount - 1];
            context.Plan.EffectiveStairCount = floorCount - 1;
            context.Plan.NeedsStairs = context.Plan.EffectiveStairCount > 0;
        }

        private static int ResolveRandomSeed(GeneratorSettings settings)
        {
            if (settings.UseFixedRandomSeed)
                return settings.RandomSeed;

            return unchecked(System.Environment.TickCount ^ (int)DateTime.UtcNow.Ticks);
        }

        private static bool TryComputeGenerationPlan(GenerationContext context, out string errorMessage)
        {
            if (!string.IsNullOrWhiteSpace(context.Settings.LayoutJsonPath))
                return TryComputeLayoutGenerationPlan(context, out errorMessage);

            context.Plan.StairTransitions = Array.Empty<StairTransition>();
            context.Plan.SkipUpperLandingFloors.Clear();
            FillCutouts(context); // cutout

            if (context.Plan.NeedsStairs)
            {
                // Plan stairs within the minimum footprint so every stair cell fits on every floor,
                // including the smallest shrunken floors at the top. Cells are reused (stacked)
                // when the grid is smaller than the transition count.
                var stairPlanW = context.Plan.MinFootprintWidth;
                var stairPlanD = context.Plan.MinFootprintDepth;

                StairTransition[] stairTransitions;
                // large-program dispatch
                var plannedStairs = UsesLargeProgram(context.ActiveTemplate)
                    ? TryPlanLargeCores(context.Plan, context.ActiveTemplate, out stairTransitions)
                    : TryPlanStairLocations(stairPlanW, stairPlanD, context.Plan.EffectiveStairCount,
                        context.Random, out stairTransitions);
                if (!plannedStairs)
                {
                    var need = context.Plan.EffectiveStairCount;
                    errorMessage =
                        $"Could not place {need} stairs in {stairPlanW}x{stairPlanD} grid. Try a larger base footprint or reduce Shrink Step so the minimum floor has more cells.";
                    return false;
                }

                context.Plan.StairTransitions = stairTransitions;
            }

            DropCutoutsCoveringStairs(context); // cutout

            context.Plan.SkipUpperLandingFloors = BuildStairUpperLandingSkipSet(
                context.Plan.StairTransitions,
                context.Plan);

            // Place rooms FIRST so we can tell which perimeter cells face blocking rooms.
            // The building has no asset name yet at this point — PlanFloorRooms has not run and the
            // unique-name resolution happens at the end of this method — so the run is labelled by the
            // resolved category and grid instead.
            HousePlanLedger.BeginRun("(unnamed)", context.BuildingCategory.ToString(),
                context.Plan.Width, context.Plan.Depth, context.Plan.FloorCount);
            PlanFloorRooms(context);

            // Resolve the district category BEFORE wall planning — commercial buildings
            // swap their ground-floor storefront for shop glass (front side only).
            context.BuildingCategory = context.ActiveTemplate != null
                ? context.ActiveTemplate.LotType
                : context.Settings.BuildingCategoryOverride;

            // Pick front doors only from perimeter segments facing non-blocking room types
            // (e.g. not bedrooms). Bedrooms can still have exterior walls — just not doors.
            //
            // THE DIMENSIONS MUST BE THE GROUND FLOOR'S OWN, not context.Plan's. The segment INDEX is the
            // only thing carried from here to the wall builder, and the wall builder derives its perimeter
            // from the floor plan's grid. When the two disagreed the index silently meant a DIFFERENT cell:
            // measured on a 6x4, the picker filtered against a 6x4 ring while the walls were built on a grid
            // where segment 8 lands on cell (2,3) — so the front door shipped opening into the BATHROOM, and
            // the ledger's req2 verdict passed because it was judging the cell the picker had meant.
            var (groundWidth, groundDepth) = GroundFloorGrid(context.Plan);
            var segmentsPerLevel = 2 * groundWidth + 2 * groundDepth;
            var doorCount = Mathf.Clamp(context.Settings.GroundDoorCount, 0, segmentsPerLevel);

            var planGrids = new System.Text.StringBuilder();
            planGrids.Append("[GridTrace] plan=").Append(context.Plan.Width).Append('x').Append(context.Plan.Depth)
                     .Append(" ground=").Append(groundWidth).Append('x').Append(groundDepth)
                     .Append(" plans=").Append(context.Plan.FloorRoomPlans.Count);
            foreach (var fp in context.Plan.FloorRoomPlans)
                planGrids.Append(" L").Append(fp.Level).Append('=')
                         .Append(fp.FloorPlanWidth).Append('x').Append(fp.FloorPlanDepth)
                         .Append("(at ").Append(fp.RoomAt?.GetLength(0) ?? -1)
                         .Append('x').Append(fp.RoomAt?.GetLength(1) ?? -1).Append(')');
            planGrids.Append(" perimeter=").Append(segmentsPerLevel);
            Debug.Log(planGrids.ToString());

            context.Plan.CornerStorefront = context.BuildingCategory == CityDistrictType.Commercial
                                            && !UsesBankProgram(context.ActiveTemplate)
                                            && context.ActiveTemplate != null
                                            && context.ActiveTemplate.CornerStorefront;
            context.Plan.CornerSideIsLeft = context.Random.Value01() < 0.5f;

            if (IsCommercialSnapType(context))
            {
                if (context.Plan.CornerStorefront)
                {
                    // Corner shops pin their single door to the corner-adjacent
                    // storefront segment so the L-shaped glass reads as one entrance.
                    context.Plan.GroundDoorIndices = doorCount > 0
                        ? new HashSet<int> { context.Plan.CornerSideIsLeft ? 0 : context.Plan.Width - 1 }
                        : s_EmptyIntSet;
                }
                else
                {
                    // Snapping commercial buildings keep their ground door on the storefront
                    // row (segments 0..Width-1) so the shop-glass run always composes on
                    // the street side around the door — never on a side or back wall.
                    var storefrontSegments = new HashSet<int>();
                    var storefrontCount = Mathf.Min(context.Plan.Width, segmentsPerLevel);
                    for (var i = 0; i < storefrontCount; i++)
                        storefrontSegments.Add(i);
                    context.Plan.GroundDoorIndices = PickUniqueIndicesFromSet(
                        storefrontSegments, Mathf.Min(storefrontCount, doorCount), context.Random);
                }
            }
            else
            {
                // large-program dispatch
                var largeProgram = UsesLargeProgram(context.ActiveTemplate);
                context.Plan.GroundDoorIndices = largeProgram
                    ? PickLargeProgramDoorIndices(context.Plan, context.Settings, groundWidth, groundDepth, context.ActiveTemplate)
                    : PickNonBlockingDoorIndices(
                        doorCount, segmentsPerLevel, context.Plan, context.Settings.RoomSettings, context.Random);
            }

            // The pin is a hard side constraint on every path above (commercial storefront and
            // room-aware picker alike). It can only replace a pick; if the pinned side has no
            // perimeter segment at all, generation fails instead of quietly facing elsewhere.
            if (!TryApplyRequiredMainDoorYaw(
                    context, groundWidth, groundDepth, segmentsPerLevel, out errorMessage))
                return false;

            Debug.Log($"[ModularSingleLevelHouseGeneratorTool] Placing {context.Plan.GroundDoorIndices.Count} ground door(s) " +
                      $"(requested {doorCount}, segments={segmentsPerLevel}, requiredYaw={context.Settings.RequiredMainDoorYaw})");
            // Resolve which cell each front door opens onto. The ledger is NOT flushed here: the interior
            // wall plan, the arch decisions and the per-edge accounting all run later, and flushing this
            // early wrote a file that silently omitted every one of those notes. The flush now happens once
            // the plan and the hierarchy are both complete — see FlushLedgerAfterBuild below.
            HousePlanLedger.SaveFrontDoor(context, groundWidth, groundDepth);

            PlanPerimeterWalls(context);

            // Footprint subfolder groups buildings by grid size:
            //   <OutputFolder>/<District>/<Width>x<Depth>/<District>_N.prefab
            var footprintSubFolder = $"{context.Plan.Width}x{context.Plan.Depth}";
            var categoryOutputFolder =
                $"{context.OutputFolder.TrimEnd('/')}/{context.BuildingCategory}/{footprintSubFolder}";
            EnsureFolderExists(categoryOutputFolder);

            // In-place regeneration pins the output to an asset that already exists. Both SaveAsPrefabAsset
            // calls in Building.cs use context.AssetPath, so writing this path overwrites in place and keeps
            // the .meta/GUID. The folder is validated here: a mismatched category/size would silently write a
            // building into another archetype's tree.
            if (!string.IsNullOrWhiteSpace(context.Settings.OverwritePrefabPath))
            {
                if (!TryApplyOverwritePath(context, categoryOutputFolder, out var overwriteError))
                {
                    errorMessage = overwriteError;
                    return false;
                }

                HousePlanLedger.SetRunName(context.AssetFileName);
                errorMessage = null;
                return true;
            }

            if (context.ActiveTemplate != null)
            {
                // Template-driven names read '<District>_<Template>_<W>x<D>',
                // e.g. 'Commercial_Kitchen_5x4' or 'Residential_2_Bedroom_6x4'.
                var templateBaseName = ModularBuildingCategoryResolver.FormatTemplatePrefabBaseName(
                    context.BuildingCategory,
                    context.ActiveTemplate.DisplayName,
                    context.Plan.Width,
                    context.Plan.Depth);
                context.AssetFileName = ResolveUniqueTemplateFileName(templateBaseName, categoryOutputFolder);
            }
            else
            {
                var buildingNumber = NextRandomBuildingNumber(
                    context.OutputFolder,
                    context.BuildingCategory.ToString(),
                    footprintSubFolder,
                    context.Random);
                context.AssetFileName = ModularBuildingCategoryResolver.FormatPrefabBaseName(
                    context.BuildingCategory,
                    buildingNumber);
            }

            context.AssetPath = $"{categoryOutputFolder}/{context.AssetFileName}.prefab";

            // Now the building has a name, the ledger can write its own per-building file.
            HousePlanLedger.SetRunName(context.AssetFileName);

            errorMessage = null;
            return true;
        }

        /// <summary>
        ///     Appends _2, _3, … to <paramref name="baseName"/> until no prefab with the
        ///     resulting name exists in <paramref name="outputFolder"/>.
        /// </summary>
        private static string ResolveUniqueTemplateFileName(string baseName, string outputFolder)
        {
            var candidate = baseName;
            for (var suffix = 2; suffix <= 999; suffix++)
            {
                if (AssetDatabase.LoadMainAssetAtPath($"{outputFolder}/{candidate}.prefab") == null)
                    return candidate;
                candidate = $"{baseName}_{suffix}";
            }

            return $"{baseName}_{DateTime.UtcNow.Ticks}";
        }

        /// <summary>
        ///     Picks front door indices, preferring perimeter segments that face a room the front door is
        ///     allowed to open into (hallway or living room), then any non-blocking room, and only as a last
        ///     resort a segment facing a blocking one.
        /// </summary>
        /// <remarks>
        ///     The eligible-room pass is what makes "the front door opens into a hallway or a living room"
        ///     true BY CONSTRUCTION. Measured on a generated 5x3 before it existed, the single front door
        ///     opened onto cell (3,1), which the plan ledger reads as Dining — a room that is neither.
        /// </remarks>
        private static HashSet<int> PickNonBlockingDoorIndices(
            int doorCount, int totalSegments,
            GenerationPlan plan, RoomSettings roomSettings, GenerationRandom random)
        {
            if (doorCount <= 0 || totalSegments <= 0)
                return s_EmptyIntSet;

            var (groundWidth, groundDepth) = GroundFloorGrid(plan);
            var perimeter = BuildPerimeterSegmentsForDoors(
                plan, groundWidth, groundDepth, totalSegments, out var roomTypeAtCell);
            if (perimeter == null)
                return PickUniqueDoorIndicesExcludingCut(plan, totalSegments, groundWidth, groundDepth, doorCount, random); // cutout

            // Pass 1: a segment facing a room that may host the front door.
            var eligible = CollectFacingSegments(perimeter, totalSegments, roomTypeAtCell, roomSettings,
                eligibleOnly: true);
            if (eligible.Count > 0)
            {
                Debug.Log("[DoorPass] grid=" + groundWidth + "x" + groundDepth
                          + " lookup=" + roomTypeAtCell.GetLength(0) + "x" + roomTypeAtCell.GetLength(1)
                          + " perimeter=" + perimeter.Count + " totalSegments=" + totalSegments
                          + " PASS1 eligible=" + DescribeSegments(eligible, perimeter, roomTypeAtCell));
                var pass1 = PickUniqueIndicesFromSet(eligible, Mathf.Min(eligible.Count, doorCount), random);
                TracePick("PASS1", pass1, doorCount, totalSegments);
                return pass1;
            }

            // Pass 2: any segment facing a room that does not block the front door.
            var nonBlocking = CollectFacingSegments(perimeter, totalSegments, roomTypeAtCell, roomSettings,
                eligibleOnly: false);
            if (nonBlocking.Count > 0)
            {
                Debug.Log("[DoorPass] PASS2 nonBlocking=" + DescribeSegments(nonBlocking, perimeter, roomTypeAtCell));
                var pass2 = PickUniqueIndicesFromSet(nonBlocking,
                    Mathf.Min(nonBlocking.Count, doorCount), random);
                TracePick("PASS2", pass2, doorCount, totalSegments);
                return pass2;
            }

            // Pass 3: last-resort fallback (should be rare with proper templates).
            Debug.Log("[DoorPass] PASS3 FALLBACK — no eligible and no non-blocking segment on a "
                      + groundWidth + "x" + groundDepth + " grid, totalSegments=" + totalSegments);
            return PickUniqueDoorIndicesExcludingCut(plan, totalSegments, groundWidth, groundDepth, doorCount, random); // cutout
        }

        /// <summary>
        ///     Outward door yaw of one perimeter segment, using the same +Z=0/-Z=180/+X=270/-X=90
        ///     mapping <see cref="StampMainDoorAnchor" /> stamps and placement consumes. Perimeter walls
        ///     face inward, so the outward direction is <c>Rotation * back</c>.
        /// </summary>
        private static float SegmentDoorYawOffset(WallSegment segment)
        {
            var outward = segment.Rotation * Vector3.back;
            outward.y = 0f;
            if (outward.sqrMagnitude < 0.0001f)
                return 0f;

            outward.Normalize();
            var yaw = Mathf.Atan2(outward.x, outward.z) * Mathf.Rad2Deg;
            return ((-Mathf.Round(yaw / 90f) * 90f) % 360f + 360f) % 360f;
        }

        /// <summary>
        ///     Enforces <see cref="GeneratorSettings.RequiredMainDoorYaw" /> after the normal pick. Keeps
        ///     the picker's choice when it already sits on the pinned side; otherwise re-picks from that
        ///     side, preferring a room that may host the front door and then any non-blocking room.
        ///     Returns false (with a reason) when the side has no segment: a pinned door must not move.
        /// </summary>
        private static bool TryApplyRequiredMainDoorYaw(
            GenerationContext context, int gridWidth, int gridDepth, int totalSegments, out string error)
        {
            error = null;
            var required = context.Settings.RequiredMainDoorYaw;
            if (required < 0f)
                return true;

            if (context.Plan.GroundDoorIndices == null || context.Plan.GroundDoorIndices.Count == 0)
            {
                error = "pinned main door requires a ground door, but GroundDoorCount resolved to 0";
                return false;
            }

            var perimeter = BuildPerimeterSegmentsForDoors(
                context.Plan, gridWidth, gridDepth, totalSegments, out var roomTypeAtCell);
            if (perimeter == null)
            {
                error = "pinned main door has no ground perimeter to resolve a side on";
                return false;
            }

            var requiredYaw = NormalizeQuarterTurn(required);
            var onSide = CollectSegmentsOnDoorSide(perimeter, totalSegments, requiredYaw);
            RemoveCutFacingSegments(context.Plan, 0, gridWidth, gridDepth, onSide); // cutout
            if (onSide.Count == 0)
            {
                error = "pinned main door yaw " + requiredYaw + " has no perimeter segment on that side"
                        + " (grid " + gridWidth + "x" + gridDepth + ")";
                return false;
            }

            var kept = new HashSet<int>();
            foreach (var index in context.Plan.GroundDoorIndices)
                if (onSide.Contains(index))
                    kept.Add(index);

            if (kept.Count == 0)
            {
                var pool = PreferredDoorSidePool(
                    perimeter, totalSegments, roomTypeAtCell, context.Settings.RoomSettings, onSide);
                kept = PickUniqueIndicesFromSet(
                    pool, Mathf.Min(pool.Count, context.Settings.GroundDoorCount), context.Random);
            }

            context.Plan.GroundDoorIndices = kept;
            return true;
        }

        private static HashSet<int> CollectSegmentsOnDoorSide(
            List<WallSegment> perimeter, int totalSegments, float requiredYaw)
        {
            var result = new HashSet<int>();
            for (var i = 0; i < perimeter.Count && i < totalSegments; i++)
                if (Mathf.Abs(SegmentDoorYawOffset(perimeter[i]) - requiredYaw) < 0.1f)
                    result.Add(i);
            return result;
        }

        /// <summary>Pinned side, narrowed to eligible rooms then non-blocking rooms, else the whole side.</summary>
        private static HashSet<int> PreferredDoorSidePool(
            List<WallSegment> perimeter, int totalSegments, RoomType?[,] roomTypeAtCell,
            RoomSettings roomSettings, HashSet<int> onSide)
        {
            if (roomSettings == null || roomTypeAtCell == null)
                return onSide;

            var eligible = CollectFacingSegments(perimeter, totalSegments, roomTypeAtCell, roomSettings, true);
            var preferred = IntersectIndices(onSide, eligible);
            if (preferred.Count > 0)
                return preferred;

            var nonBlocking = CollectFacingSegments(perimeter, totalSegments, roomTypeAtCell, roomSettings, false);
            preferred = IntersectIndices(onSide, nonBlocking);
            return preferred.Count > 0 ? preferred : onSide;
        }

        private static HashSet<int> IntersectIndices(HashSet<int> left, HashSet<int> right)
        {
            var result = new HashSet<int>();
            foreach (var value in left)
                if (right.Contains(value))
                    result.Add(value);
            return result;
        }

        private static float NormalizeQuarterTurn(float yaw)
        {
            yaw = ((yaw % 360f) + 360f) % 360f;
            return Mathf.Round(yaw / 90f) * 90f % 360f;
        }

        /// <summary>Renders each candidate segment with the cell and room the picker resolved for it.</summary>
        private static string DescribeSegments(
            HashSet<int> indices, List<WallSegment> perimeter, RoomType?[,] roomTypeAtCell)
        {
            var gridW = roomTypeAtCell.GetLength(0);
            var gridD = roomTypeAtCell.GetLength(1);
            var list = new List<int>(indices);
            list.Sort();

            var parts = new List<string>(list.Count);
            foreach (var i in list)
            {
                if (i < 0 || i >= perimeter.Count)
                {
                    parts.Add(i + "=(oos)");
                    continue;
                }

                var inward = perimeter[i].Rotation * Vector3.forward;
                var pos = perimeter[i].Position;
                // SAME ROUNDING RULE AS FacingRoomType — a diagnostic that resolves the cell differently
                // from the code it reports on sends the next reader to the wrong file.
                var cx = Mathf.RoundToInt((pos.x + inward.x * CellSize * 0.5f) / CellSize);
                var cz = Mathf.RoundToInt((pos.z + inward.z * CellSize * 0.5f) / CellSize);
                var room = cx >= 0 && cx < gridW && cz >= 0 && cz < gridD
                    ? (roomTypeAtCell[cx, cz]?.ToString() ?? "null")
                    : "OOB";

                parts.Add(i + "=(pos " + pos.x.ToString("0.#") + "," + pos.z.ToString("0.#")
                          + " in " + inward.x.ToString("0.#") + "," + inward.z.ToString("0.#")
                          + " -> cell " + cx + "," + cz + " " + room + ")");
            }

            return string.Join("  ", parts);
        }

        /// <summary>
        ///     TEMPORARY DIAGNOSTIC. Records which pass produced the door and the exact index it returned, so
        ///     the index can be followed from the pick to the ring to the ledger.
        /// </summary>
        private static void TracePick(string pass, HashSet<int> picked, int doorCount, int totalSegments)
        {
            var list = new List<int>(picked);
            list.Sort();
            Debug.Log("[IndexTrace] PICK " + pass + " doorCount=" + doorCount
                      + " totalSegments=" + totalSegments
                      + " returned=" + string.Join(",", list));
        }

        /// <summary>The perimeter as a list plus its room grid, or null when there is no room plan to judge.</summary>
        private static List<WallSegment> BuildPerimeterSegmentsForDoors(
            GenerationPlan plan, int gridWidth, int gridDepth, int totalSegments,
            out RoomType?[,] roomTypeAtCell)
        {
            roomTypeAtCell = BuildRoomCellLookupForDoors(plan);
            if (roomTypeAtCell == null) return null;
            HideGroundStairCells(plan, roomTypeAtCell);
            HideCutCells(plan, 0, roomTypeAtCell); // cutout

            // The perimeter is built for the SAME grid the lookup was built for, and for the same grid the
            // caller counted its segments against. These used to be derived independently — the lookup from
            // the floor plan, the segment count from the plan — so a disagreement between the two made every
            // index mean a different cell and put the front door in a bathroom.
            var perimeter = BuildPerimeterSegments(gridWidth, gridDepth, 0f, Vector3.zero);
            return perimeter.Count >= totalSegments ? perimeter : null;
        }

        /// <summary>
        ///     Clears the ground-floor stair cell and the cell at its foot from the door lookup, so no front door
        ///     opens onto them. A cleared cell reads as "no room", which the picker already skips.
        /// </summary>
        private static void HideGroundStairCells(GenerationPlan plan, RoomType?[,] roomTypeAtCell)
        {
            var gridW = roomTypeAtCell.GetLength(0);
            var gridD = roomTypeAtCell.GetLength(1);

            foreach (var tr in plan.StairTransitions)
            {
                if (tr.LowerLevel != 0) continue;

                if (tr.Ix >= 0 && tr.Ix < gridW && tr.Iz >= 0 && tr.Iz < gridD)
                    roomTypeAtCell[tr.Ix, tr.Iz] = null;

                if (TryGetForwardNeighborCell(tr.Ix, tr.Iz, tr.RotationY, gridW, gridD, out var fx, out var fz))
                    roomTypeAtCell[fx, fz] = null;
            }
        }

        /// <summary>
        ///     The ground floor's own grid size, which is the grid every perimeter index is interpreted
        ///     against. Falls back to the plan's dimensions only when no ground floor exists yet.
        /// </summary>
        private static (int width, int depth) GroundFloorGrid(GenerationPlan plan)
        {
            foreach (var floorPlan in plan.FloorRoomPlans)
            {
                if (floorPlan.Level != 0) continue;

                return (floorPlan.FloorPlanWidth, floorPlan.FloorPlanDepth);
            }

            return (plan.Width, plan.Depth);
        }

        /// <summary>
        ///     Segments whose adjacent interior cell is a host room type, or — with
        ///     <paramref name="eligibleOnly"/> false — any type that does not block the front door.
        /// </summary>
        private static HashSet<int> CollectFacingSegments(
            List<WallSegment> perimeter, int totalSegments,
            RoomType?[,] roomTypeAtCell, RoomSettings roomSettings, bool eligibleOnly)
        {
            var result = new HashSet<int>();
            if (roomSettings == null) return result;

            var gridW = roomTypeAtCell.GetLength(0);
            var gridD = roomTypeAtCell.GetLength(1);

            for (var i = 0; i < perimeter.Count && i < totalSegments; i++)
            {
                var type = FacingRoomType(perimeter[i], roomTypeAtCell, gridW, gridD);
                if (type == null) continue;

                var keep = eligibleOnly
                    ? roomSettings.CanHostFrontDoor(type.Value)
                    : !roomSettings.BlocksFrontDoor(type.Value);

                if (keep) result.Add(i);
            }

            return result;
        }

        /// <summary>
        ///     The room type of the interior cell a perimeter segment faces, or null when the step inward
        ///     leaves the grid.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     Same half-cell step-inward <see cref="IsSegmentFacingRoom" /> uses, so the door picker and the
        ///     ledger's front-door verdict cannot disagree about which cell a segment faces.
        ///     </para>
        ///     <para>
        ///     THE CELL IS FOUND BY ROUNDING, NOT BY FLOOR — and getting this wrong is what put a front door
        ///     into a bathroom. <c>BuildPerimeterSegments</c> places each wall's MIDPOINT on a cell CENTRE, so
        ///     the stepped point lands exactly on <c>3k</c> along the run axis; flooring an exact boundary is
        ///     decided by float noise. MEASURED on a 3x3, replaying the floor form over the perimeter:
        ///     <c>seg 03</c> landed on cell (-1,1), off the grid, and <c>seg 04</c> on (0,1) where the segment
        ///     actually opens onto (1,2) — the Bathroom — with <c>seg 05</c> and <c>seg 09</c> one row/column
        ///     out in the same way. Because this method decides ELIGIBILITY, the bathroom's own north wall was
        ///     offered as a legal host for the front door, and the door opened into the bathroom.
        ///     </para>
        /// </remarks>
        private static RoomType? FacingRoomType(
            WallSegment segment, RoomType?[,] roomTypeAtCell, int gridW, int gridD)
        {
            // Perimeter walls face inward, so forward steps onto the interior cell.
            var inward = segment.Rotation * Vector3.forward;
            var pos = segment.Position;
            var cellX = Mathf.RoundToInt((pos.x + inward.x * CellSize * 0.5f) / CellSize);
            var cellZ = Mathf.RoundToInt((pos.z + inward.z * CellSize * 0.5f) / CellSize);

            if (cellX < 0 || cellX >= gridW || cellZ < 0 || cellZ >= gridD)
                return null;

            return roomTypeAtCell[cellX, cellZ];
        }

        /// <summary>
        ///     Picks <paramref name="count"/> unique random indices from the given set.
        /// </summary>
        private static HashSet<int> PickUniqueIndicesFromSet(
            HashSet<int> pool, int count, GenerationRandom random)
        {
            var result = new HashSet<int>();
            if (pool.Count == 0) return result;

            var list = new System.Collections.Generic.List<int>(pool);
            count = Mathf.Clamp(count, 0, list.Count);
            for (var pick = 0; pick < count; pick++)
            {
                var idx = random.RangeExclusive(0, list.Count);
                result.Add(list[idx]);
                list.RemoveAt(idx);
            }

            return result;
        }

        /// <summary>
        ///     Builds a per-cell RoomType lookup from the ground-floor room plan for
        ///     front-door placement decisions.
        /// </summary>
        private static RoomType?[,] BuildRoomCellLookupForDoors(GenerationPlan plan)
        {
            foreach (var floorPlan in plan.FloorRoomPlans)
            {
                if (floorPlan.Level != 0) continue;

                var gridW = floorPlan.FloorPlanWidth;
                var gridD = floorPlan.FloorPlanDepth;
                var lookup = new RoomType?[gridW, gridD];

                FillRoomLookupFromFloorPlan(floorPlan, gridW, gridD, lookup);
                DumpPickerGrid(gridW, gridD, lookup, floorPlan);
                return lookup;
            }

            return null;
        }

        /// <summary>
        ///     TEMPORARY DIAGNOSTIC. Prints the picker's own per-cell room map, plus each room's rectangle, so
        ///     the grid the door is filtered against can be compared with the grid the walls are built from.
        /// </summary>
        private static void DumpPickerGrid(int gridW, int gridD, RoomType?[,] lookup, FloorRoomPlan floorPlan)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("[PickerGrid] ").Append(gridW).Append('x').Append(gridD)
              .Append(" roomAt=").Append(floorPlan.RoomAt == null
                  ? "null"
                  : floorPlan.RoomAt.GetLength(0) + "x" + floorPlan.RoomAt.GetLength(1))
              .Append(" rooms=").Append(floorPlan.Rooms?.Count ?? -1);

            for (var iz = gridD - 1; iz >= 0; iz--)
            {
                sb.Append("\n  iz=").Append(iz).Append("  ");
                for (var ix = 0; ix < gridW; ix++)
                    sb.Append((lookup[ix, iz]?.ToString() ?? "-").PadRight(12));
            }

            sb.Append("\n  rects:");
            if (floorPlan.Rooms != null)
                for (var i = 0; i < floorPlan.Rooms.Count; i++)
                {
                    var r = floorPlan.Rooms[i];
                    sb.Append(' ').Append(i).Append('=').Append(r.RoomType)
                      .Append('[').Append(r.Ix0).Append(',').Append(r.Iz0)
                      .Append("..").Append(r.Ix1).Append(',').Append(r.Iz1).Append(']');
                }

            Debug.Log(sb.ToString());
        }

        private static void FillRoomLookupFromFloorPlan(
            FloorRoomPlan floorPlan, int gridW, int gridD, RoomType?[,] lookup)
        {            var roomAt = floorPlan.RoomAt;
            if (roomAt != null && roomAt.GetLength(0) == gridW && roomAt.GetLength(1) == gridD)
                FillRoomLookupFromGrid(floorPlan.Rooms, roomAt, gridW, gridD, lookup);
            else
                FillRoomLookupFromBounds(floorPlan.Rooms, gridW, gridD, lookup);
        }

        private static void FillRoomLookupFromGrid(
            System.Collections.Generic.List<RoomRegion> rooms,
            int[,] roomAt, int gridW, int gridD, RoomType?[,] lookup)
        {
            for (var x = 0; x < gridW; x++)
                for (var z = 0; z < gridD; z++)
                {
                    var ri = roomAt[x, z];
                    if (ri >= 0 && ri < rooms.Count)
                        lookup[x, z] = rooms[ri].RoomType;
                }
        }

        private static void FillRoomLookupFromBounds(
            System.Collections.Generic.List<RoomRegion> rooms,
            int gridW, int gridD, RoomType?[,] lookup)
        {
            for (var ri = 0; ri < rooms.Count; ri++)
            {
                var r = rooms[ri];
                for (var x = r.Ix0; x < r.Ix1; x++)
                    for (var z = r.Iz0; z < r.Iz1; z++)
                        if (x < gridW && z < gridD)
                            lookup[x, z] = r.RoomType;
            }
        }

        /// <summary>
        ///     Resolves the active <see cref="ResidentialHouseTemplate"/> from the settings'
        ///     ArchetypeLibrary and SelectedTemplateIndex. Returns null when no library is
        ///     assigned or the index is out of range (legacy mode).
        /// </summary>
        private static ResidentialHouseTemplate ResolveActiveTemplate(GeneratorSettings settings)
        {
            if (settings.ArchetypeLibrary == null)
                return null;

            var templates = settings.ArchetypeLibrary.GetTemplatesForLotType(
                settings.BuildingCategoryOverride);

            if (templates.Length == 0)
                return null;

            var idx = Mathf.Clamp(settings.SelectedTemplateIndex, 0, templates.Length - 1);
            return templates[idx];
        }

        /// <summary>
        ///     Picks a random <see cref="RoofTypeConfig"/> from the template's <see cref="ResidentialHouseTemplate.AllowedRoofTypes"/>.
        ///     Commercial buildings always resolve to a flat/parapet config (see <see cref="ResolveCommercialRoofType"/>).
        ///     Returns null when the template is null or has no allowed roof types (falls back to BuildingKitConfig defaults).
        /// </summary>
        private static RoofTypeConfig ResolveRoofType(ResidentialHouseTemplate template, GenerationRandom random, CityDistrictType category)
        {
            if (UsesPoliceProgram(template)) return ResolveCommercialRoofType(template, random); // police-station dispatch
            if (UsesWarehouseProgram(template)) return ResolveCommercialRoofType(template, random); // warehouse dispatch
            if (UsesFactoryProgram(template)) return ResolveCommercialRoofType(template, random); // factory dispatch
            if (UsesPrisonProgram(template)) return ResolveCommercialRoofType(template, random); // prison-campus dispatch
            if (UsesFireStationProgram(template)) return ResolveCommercialRoofType(template, random); // fire-station dispatch
            if (UsesHotelProgram(template)) return ResolveCommercialRoofType(template, random); // hotel dispatch
            if (UsesOfficeProgram(template)) return ResolveCommercialRoofType(template, random); // office-building dispatch
            if (UsesSchoolProgram(template)) return ResolveCommercialRoofType(template, random); // high-school dispatch
            if (category == CityDistrictType.Commercial)
                return ResolveCommercialRoofType(template, random);

            if (template == null)
                return null;

            var allowed = template.AllowedRoofTypes;
            if (allowed == null || allowed.Length == 0)
            {
                Debug.Log($"[ModularSingleLevelHouseGeneratorTool] Template '{template.DisplayName}' has no allowed roof types — using BuildingKitConfig default.");
                return null;
            }

            // Filter out null entries (unassigned slots in the inspector array).
            var valid = new System.Collections.Generic.List<RoofTypeConfig>(allowed.Length);
            for (var i = 0; i < allowed.Length; i++)
                if (allowed[i] != null)
                    valid.Add(allowed[i]);

            if (valid.Count == 0)
            {
                Debug.Log($"[ModularSingleLevelHouseGeneratorTool] Template '{template.DisplayName}' has {allowed.Length} roof type slot(s), all null — using BuildingKitConfig default.");
                return null;
            }

            var idx = Mathf.FloorToInt(random.Value01() * valid.Count);
            var picked = valid[idx];

            Debug.Log($"[ModularSingleLevelHouseGeneratorTool] Picked roof type '{picked.DisplayName}' (style={picked.Style}) — roll {idx} of {valid.Count} valid entries (from {allowed.Length} slots) for template '{template.DisplayName}'.");

            return picked;
        }

        /// <summary>
        ///     Commercial buildings only get flat or parapet roofs. Prefers the template's
        ///     flat-style entries, otherwise picks from the shared Flat roof-type folder.
        /// </summary>
        private static RoofTypeConfig ResolveCommercialRoofType(ResidentialHouseTemplate template, GenerationRandom random)
        {
            var flat = new List<RoofTypeConfig>();
            if (template != null && template.AllowedRoofTypes != null)
            {
                for (var i = 0; i < template.AllowedRoofTypes.Length; i++)
                {
                    var entry = template.AllowedRoofTypes[i];
                    if (entry != null && entry.Style == RoofStyle.Flat)
                        flat.Add(entry);
                }
            }

            if (flat.Count == 0)
            {
                var guids = AssetDatabase.FindAssets("t:RoofTypeConfig", new[] { CommercialRoofTypesFolder });
                System.Array.Sort(guids, System.StringComparer.Ordinal);
                foreach (var guid in guids)
                {
                    var cfg = AssetDatabase.LoadAssetAtPath<RoofTypeConfig>(AssetDatabase.GUIDToAssetPath(guid));
                    if (cfg != null && cfg.Style == RoofStyle.Flat)
                        flat.Add(cfg);
                }
            }

            if (flat.Count == 0)
            {
                Debug.LogWarning(
                    $"[ModularSingleLevelHouseGeneratorTool] No flat/parapet roof configs found for commercial in '{CommercialRoofTypesFolder}' — falling back to kit defaults.");
                return null;
            }

            var picked = flat[Mathf.FloorToInt(random.Value01() * flat.Count)];
            Debug.Log($"[ModularSingleLevelHouseGeneratorTool] Picked commercial roof '{picked.DisplayName}' (flat/parapet) — {flat.Count} available.");
            return picked;
        }
    }
}
#endif
