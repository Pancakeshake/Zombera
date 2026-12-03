// GodotInteriorDresser.Furnishing.cs — Distinct room-specific Floor-0 finish overlays (+0.018 m
// above measured kit floor deck, CastShadow=Off, strictly interior-clamped: terrazzo tile sales floor,
// entrance & checkout rubber mats, slate-gray corridor runner, blue office carpets, concrete stockroom,
// pale-blue ceramic restroom) + open steel retail gondolas, L-shaped POS counter, and wall coolers.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private enum RoomFunction { Corridor, Living, BedroomA, BedroomB, Kitchen, Study, Storage, Restroom }

        private static readonly Color WoodEspresso = new(0.32f, 0.23f, 0.16f), WoodWalnut = new(0.39f, 0.28f, 0.19f), WoodOak = new(0.49f, 0.37f, 0.25f);
        private static readonly Color CounterSlate = new(0.28f, 0.31f, 0.35f), GondolaSteel = new(0.31f, 0.335f, 0.365f), MetalDark = new(0.30f, 0.32f, 0.36f), SteelTrim = new(0.42f, 0.45f, 0.49f);
        private static readonly Color EntryMatCharcoal = new(0.14f, 0.14f, 0.15f), TerrazzoBase = new(0.32f, 0.31f, 0.29f);
        private static readonly Color TerrazzoLight = new(0.52f, 0.51f, 0.48f), TerrazzoMid = new(0.46f, 0.45f, 0.43f);
        private static readonly Color CorridorSlate = new(0.32f, 0.34f, 0.38f), BaseboardDark = new(0.36f, 0.35f, 0.33f), HallwayWarmOak = new(0.46f, 0.39f, 0.30f);
        private static readonly Color OfficeCarpetBlue = new(0.24f, 0.30f, 0.38f), StorageConcrete = new(0.46f, 0.45f, 0.42f), RestroomTileBlue = new(0.30f, 0.39f, 0.43f);
        private static readonly Color SofaCharcoal = new(0.34f, 0.37f, 0.42f), CushionLinen = new(0.64f, 0.59f, 0.52f), LinenWhite = new(0.62f, 0.54f, 0.44f);
        private static readonly Color DuvetNavy = new(0.18f, 0.27f, 0.39f), CoolerGlass = new(0.18f, 0.28f, 0.36f);
        private static readonly Color ScreenDark = new(0.18f, 0.22f, 0.28f), StockOlive = new(0.28f, 0.32f, 0.24f), CardboardTan = new(0.45f, 0.36f, 0.25f);

        private readonly HashSet<ulong> _darkFurnitureLiftedIds = new();
        private readonly GodotBuildingLayoutLibrary _orchLayouts = new();
        private readonly Dictionary<string, InteriorRectXZ[]> _orchRectBuf = new(32, StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _orchRoleBuf = new(32, StringComparer.OrdinalIgnoreCase);
        private readonly List<OrchPropGroup> _orchGroupBuf = new(8);
        private readonly List<OrchPropBox> _orchBoxBuf = new(32);
        private int _shelfCategorySeq, _lastDarkLiftChildCount;
        private bool _activeBuildingIsResidential;

        public GodotBuildingLayoutLibrary BuildingLayoutLibrary => _orchLayouts;
        public OrchLayoutSelfTestResult LastOrchLayoutSelfTest { get; private set; }

        private float GetRoomFloorSurfaceY() => _activeFloorDeckRelY + 0.018f;
        private float GetPropFloorBaseY() => _activeFloorDeckRelY + 0.022f;
        private float ResolvePropWallInsetM() => _activeBuildingIsResidential ? 0.45f : KitPropWallInsetM;

        private static bool IsRetailArchetype(string archetype) =>
            string.Equals(archetype, "corner-shop", StringComparison.OrdinalIgnoreCase);

        private static bool IsResidentialBuilding(string archetype, string buildingUse, string layoutId = "")
        {
            if (IsRetailArchetype(archetype)) return false;
            var s = $"{buildingUse} {archetype} {layoutId}".ToLowerInvariant();
            if (s.Contains("shop") || s.Contains("store") || s.Contains("market") || s.Contains("retail")
                || s.Contains("clinic") || s.Contains("hospital") || s.Contains("police") || s.Contains("bank")
                || s.Contains("prison") || s.Contains("pub") || s.Contains("cafe") || s.Contains("diner")
                || s.Contains("restaurant") || s.Contains("hotel") || s.Contains("office") || s.Contains("warehouse")) return false;
            return s.Contains("house") || s.Contains("resid") || s.Contains("home") || s.Contains("apart")
                || s.Contains("cottage") || s.Contains("bungalow") || s.Contains("duplex") || s.Contains("townhouse") || string.IsNullOrWhiteSpace(s);
        }

        private void EmitFunctionalRoomFloors(ref int cursor, Basis bRot, Vector3 origin, float w, float d, IReadOnlyDictionary<string, InteriorRectXZ[]> rects, Vector2 centerXZ, string archetype)
        {
            HideSalesFloorTiledOverlays();
            ResolveEffectiveOrchRooms(w, d, archetype, rects, centerXZ, out var effRects, out var effCenter, out var roleMap, out var layoutId);
            var isRes = IsResidentialBuilding(archetype, ResolveActiveBuildingUse(), layoutId);
            float floorY = GetRoomFloorSurfaceY(), edgeInset = isRes ? 0.45f : (_hasKitBounds ? 0.32f : 0.24f), limX = w * 0.5f - edgeInset, limZ = d * 0.5f - edgeInset;
            var isShop = !isRes && (IsRetailArchetype(archetype) || GodotBuildingLayoutLibrary.IsRetailLayoutOrRole(layoutId, ""));
            var idx = 0;
            foreach (var kv in effRects)
            {
                if (IsUpperFloorRoom(kv.Key) || kv.Value.Length == 0) continue;
                var r = kv.Value[0]; if (r.Width < 1.0f || r.Depth < 1.0f) continue;
                var role = ResolveRoomRole(kv.Key, roleMap);
                var fn = ResolveRoomFunctionWithRole(role, kv.Key, r.Width, r.Depth, archetype, idx++, isShop);
                float lcx = r.CenterX - effCenter.X, lcz = -(r.CenterZ - effCenter.Y), rw = MathF.Min(r.Width - 0.16f, w - 0.56f), rd = MathF.Min(r.Depth - 0.16f, d - 0.56f);
                if (rw < 0.75f || rd < 0.75f || (isRes && (rw < 1.35f || rd < 1.35f))) continue;
                var emitBaseboard = !(isRes && _hasKitBounds);
                if (EmitIconicRoomFloorFinish(ref cursor, bRot, origin, lcx, lcz, rw, rd, floorY, limX, limZ, role)) continue;
                if (isShop && rw >= 4.4f && rd >= 3.6f) { EmitSalesFloorTerrazzo(ref cursor, bRot, origin, lcx, lcz, rw, rd, floorY, limX, limZ); EmitRoomPerimeterBaseboards(ref cursor, bRot, origin, lcx, lcz, rw, rd, floorY, limX, limZ); continue; }
                if (fn == RoomFunction.Corridor)
                {
                    if (isRes) EmitClampedFloorSlab(ref cursor, bRot, origin, lcx, floorY, lcz, rw, 0.014f, rd, HallwayWarmOak, limX, limZ);
                    else { EmitCorridorLinoleum(ref cursor, bRot, origin, lcx, lcz, rw, rd, floorY, limX, limZ); EmitCorridorRunnerDetail(ref cursor, bRot, origin, lcx, lcz, rw, rd, floorY, limX, limZ); EmitRoomPerimeterBaseboards(ref cursor, bRot, origin, lcx, lcz, rw, rd, floorY, limX, limZ); }
                    continue;
                }
                if (fn == RoomFunction.Restroom) { EmitRestroomBlueTiles(ref cursor, bRot, origin, lcx, lcz, rw, rd, floorY, limX, limZ); EmitRestroomMatDetail(ref cursor, bRot, origin, lcx, lcz, rw, rd, floorY, limX, limZ); if (emitBaseboard) EmitRoomPerimeterBaseboards(ref cursor, bRot, origin, lcx, lcz, rw, rd, floorY, limX, limZ); continue; }
                if (fn == RoomFunction.Storage) { EmitClampedFloorSlab(ref cursor, bRot, origin, lcx, floorY, lcz, rw, 0.016f, rd, StorageConcrete, limX, limZ); EmitStorageTrimDetail(ref cursor, bRot, origin, lcx, lcz, rw, rd, floorY, limX, limZ); if (emitBaseboard) EmitRoomPerimeterBaseboards(ref cursor, bRot, origin, lcx, lcz, rw, rd, floorY, limX, limZ); continue; }
                var (floorCol, carpetCol) = PickRoomFloorColors(fn);
                EmitClampedFloorSlab(ref cursor, bRot, origin, lcx, floorY, lcz, rw, 0.016f, rd, floorCol, limX, limZ);
                if (carpetCol.A > 0.1f && rw >= 1.8f && rd >= 1.8f)
                {
                    float cw = MathF.Min(rw * 0.68f, 3.4f), cd = MathF.Min(rd * 0.66f, 2.8f);
                    EmitClampedFloorSlab(ref cursor, bRot, origin, lcx, floorY + 0.008f, lcz, cw, 0.010f, cd, carpetCol.Darkened(0.18f), limX, limZ);
                    EmitClampedFloorSlab(ref cursor, bRot, origin, lcx, floorY + 0.013f, lcz, cw - 0.18f, 0.009f, cd - 0.18f, carpetCol, limX, limZ);
                }
                if (emitBaseboard) EmitRoomPerimeterBaseboards(ref cursor, bRot, origin, lcx, lcz, rw, rd, floorY, limX, limZ);
            }
        }

        private void EmitSalesFloorTerrazzo(ref int cursor, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float floorY, float limX, float limZ)
        {
            var minX = _hasKitBounds ? MathF.Max(-limX, _kitMinX + 0.34f) : -limX + 0.08f; var maxX = _hasKitBounds ? MathF.Min(limX, _kitMaxX - 0.34f) : limX - 0.08f;
            var minZ = _hasKitBounds ? MathF.Max(-limZ, _kitMinZ + 0.34f) : -limZ + 0.08f; var maxZ = _hasKitBounds ? MathF.Min(limZ, _kitMaxZ - 0.34f) : limZ - 0.08f;
            var x0 = MathF.Max(minX, cx - rw * 0.5f); var x1 = MathF.Min(maxX, cx + rw * 0.5f);
            var z0 = MathF.Max(minZ, cz - rd * 0.5f); var z1 = MathF.Min(maxZ, cz + rd * 0.5f);
            if (TryClipRectToKitFloor(ref x0, ref x1, ref z0, ref z1, rw, rd) && x1 - x0 >= 0.4f && z1 - z0 >= 0.4f)
            {
                var midX = (x0 + x1) * 0.5f; var midZ = (z0 + z1) * 0.5f;
                EmitSlab(ref cursor, bRot, origin, new Vector3(midX, floorY, midZ), new Vector3(x1 - x0, 0.014f, z1 - z0), TerrazzoLight);
                PlaceSalesFloorTiledOverlay(bRot, origin, new Vector3(midX, floorY + 0.011f, midZ), x1 - x0, z1 - z0);
            }
            EmitEntranceWelcomeMatDetail(ref cursor, bRot, origin, cx, cz, rw, rd, floorY, limX, limZ);
        }

        private void EmitCorridorLinoleum(ref int cursor, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float floorY, float limX, float limZ)
        {
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx, floorY, cz, rw, 0.016f, rd, CorridorSlate, limX, limZ);
            var ox = rw >= rd ? 0f : rw * 0.46f; var oz = rw >= rd ? rd * 0.46f : 0f;
            var sw = rw >= rd ? rw : 0.10f; var sd = rw >= rd ? 0.10f : rd;
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx - ox, floorY + 0.008f, cz - oz, sw, 0.010f, sd, BaseboardDark, limX, limZ);
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx + ox, floorY + 0.008f, cz + oz, sw, 0.010f, sd, BaseboardDark, limX, limZ);
        }

        private void EmitRestroomBlueTiles(ref int cursor, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float floorY, float limX, float limZ)
        {
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx, floorY, cz, rw, 0.016f, rd, RestroomTileBlue, limX, limZ);
            int cols = Math.Clamp((int)MathF.Round(rw / 0.85f), 2, 4), rows = Math.Clamp((int)MathF.Round(rd / 0.85f), 2, 4);
            float tw = rw / cols, td = rd / rows;
            for (var c = 0; c < cols; c++)
                for (var r = 0; r < rows; r++)
                    if (((c + r) & 1) == 0)
                        EmitClampedFloorSlab(ref cursor, bRot, origin, cx - rw * 0.5f + (c + 0.5f) * tw, floorY + 0.007f, cz - rd * 0.5f + (r + 0.5f) * td, tw - 0.04f, 0.009f, td - 0.04f, RestroomTileBlue.Lightened(0.10f), limX, limZ);
        }

        private void EmitClampedFloorSlab(ref int cursor, Basis bRot, Vector3 origin, float lx, float ly, float lz, float sx, float sy, float sz, Color col, float limX, float limZ)
        {
            var pad = _activeBuildingIsResidential ? 0.45f : 0.30f;
            float minX = _hasKitBounds ? MathF.Max(-limX, _kitMinX + pad) : -limX, maxX = _hasKitBounds ? MathF.Min(limX, _kitMaxX - pad) : limX;
            float minZ = _hasKitBounds ? MathF.Max(-limZ, _kitMinZ + pad) : -limZ, maxZ = _hasKitBounds ? MathF.Min(limZ, _kitMaxZ - pad) : limZ;
            float x0 = MathF.Max(minX, lx - sx * 0.5f), x1 = MathF.Min(maxX, lx + sx * 0.5f), z0 = MathF.Max(minZ, lz - sz * 0.5f), z1 = MathF.Min(maxZ, lz + sz * 0.5f);
            if (!TryClipRectToKitFloor(ref x0, ref x1, ref z0, ref z1, sx, sz) || x1 - x0 <= 0.02f || z1 - z0 <= 0.02f) return;
            EmitSlab(ref cursor, bRot, origin, new Vector3((x0 + x1) * 0.5f, ly, (z0 + z1) * 0.5f), new Vector3(x1 - x0, sy, z1 - z0), col);
        }

        private void EmitDetailedCanonicalProp(ref int pCount, GodotResolvedInteriorProp p, Vector3 pos, Vector3 local, bool isShop)
        {
            if (pCount == 0) _shelfCategorySeq = 0;
            var k = $"{p.PropKey} {p.Role}".ToLowerInvariant();
            float sx = Math.Clamp(p.EffectiveSize.X, 0.42f, 2.2f), sy = Math.Clamp(p.EffectiveSize.Y, 0.40f, 1.8f), sz = Math.Clamp(p.EffectiveSize.Z, 0.42f, 2.2f);
            var basis = p.WorldBasis;
            if (k.Contains("counter") || k.Contains("desk") || k.Contains("table") || k.Contains("recept") || k.Contains("cash") || k.Contains("bench"))
            { if (isShop) EmitCanonicalCheckoutCounter(ref pCount, basis, pos, sx, sy, sz, local); else EmitResidentialTableOrCounter(ref pCount, basis, pos, sx, sy, sz, local); return; }
            if (k.Contains("shelf") || k.Contains("rack") || k.Contains("cabinet") || k.Contains("locker") || k.Contains("book") || k.Contains("store") || k.Contains("display"))
            { if (isShop) EmitCanonicalShelfUnit(ref pCount, basis, pos, sx, sy, sz, local); else EmitResidentialBookcase(ref pCount, basis, pos, sx, sy, sz, local); return; }
            if (k.Contains("fridge") || k.Contains("freez") || k.Contains("stove") || k.Contains("wash"))
            {
                EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, sy * 0.5f, 0f), new Vector3(sx, sy, sz), MetalDark, local);
                EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, sy * 0.54f, sz * 0.49f), new Vector3(sx * 0.86f, sy * 0.72f, 0.04f), CoolerGlass, local);
                EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(sx * 0.36f, sy * 0.52f, sz * 0.52f), new Vector3(0.05f, 0.36f, 0.04f), SteelTrim, local);
                return;
            }
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, sy * 0.44f, 0f), new Vector3(sx * 0.92f, sy * 0.86f, sz * 0.90f), WoodEspresso, local);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, sy * 0.90f, 0f), new Vector3(sx, 0.06f, sz), CounterSlate, local);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, sy * 0.50f, 0f), new Vector3(sx * 0.96f, 0.05f, sz * 0.94f), MetalDark, local);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(-sx * 0.16f, sy * 0.93f + 0.09f, 0f), new Vector3(MathF.Min(0.32f, sx * 0.42f), 0.18f, MathF.Min(0.26f, sz * 0.52f)), KraftWarm, local);
        }

        private void EmitOrientedSubBox(ref int pCount, Basis basis, Vector3 baseWorld, Vector3 localOffset, Vector3 size, Color col, Vector3 roomLocal)
        {
            if (pCount >= MaxRenderedProps) return;
            _propMesh.SetInstanceTransform(pCount, new Transform3D(basis * Basis.FromScale(size), baseWorld + basis * localOffset));
            _propMesh.SetInstanceColor(pCount, col.SrgbToLinear());
            pCount++;
        }

        private void EmitSupplementalRoomFurnishing(ref int pCount, Basis bRot, Vector3 origin, float w, float d, float maxX, float maxZ, IReadOnlyDictionary<string, InteriorRectXZ[]> rects, Vector2 centerXZ, string archetype)
        {
            var canonicalCount = _placedFootprintCount;
            ResolveEffectiveOrchRooms(w, d, archetype, rects, centerXZ, out var effRects, out var effCenter, out var roleMap, out var layoutId);
            var isRes = IsResidentialBuilding(archetype, ResolveActiveBuildingUse(), layoutId);
            var isShop = !isRes && (IsRetailArchetype(archetype) || GodotBuildingLayoutLibrary.IsRetailLayoutOrRole(layoutId, ""));
            var roomIdx = 0;
            foreach (var kv in effRects)
            {
                if (pCount >= MaxRenderedProps - 20) break;
                if (IsUpperFloorRoom(kv.Key) || kv.Value.Length == 0) continue;
                var r = kv.Value[0];
                var narrowAlcove = MathF.Min(r.Width, r.Depth) >= 1.02f && MathF.Max(r.Width, r.Depth) >= 2.4f;
                if ((r.Width < 1.35f || r.Depth < 1.35f) && !narrowAlcove) continue;
                var role = ResolveRoomRole(kv.Key, roleMap);
                var fn = ResolveRoomFunctionWithRole(role, kv.Key, r.Width, r.Depth, archetype, roomIdx++, isShop);
                if (fn == RoomFunction.Corridor) continue;
                float lcx = r.CenterX - effCenter.X, lcz = -(r.CenterZ - effCenter.Y), rw = MathF.Min(r.Width, w - 0.50f), rd = MathF.Min(r.Depth, d - 0.50f);
                var roomRetail = isShop && !isRes && !layoutId.StartsWith("house", StringComparison.OrdinalIgnoreCase);

                if (TryFurnishIconicOrchRoom(ref pCount, bRot, origin, lcx, lcz, rw, rd, maxX, maxZ, role)) { TryAppendOrchRoomSocket(bRot, origin, lcx, lcz, kv.Key, role, layoutId); continue; }
                if (roomRetail && (role == "Sales" || (rw >= 4.4f && rd >= 3.6f)))
                {
                    if (!TryFurnishRetailHallReal(ref pCount, canonicalCount, bRot, origin, lcx, lcz, rw, rd, maxX, maxZ)) FurnishMainRetailHall(ref pCount, canonicalCount, bRot, origin, lcx, lcz, rw, rd, maxX, maxZ);
                    EmitRetailProduceAndEndcapCrates(ref pCount, _placedFootprintCount, bRot, origin, lcx, lcz, rw, rd, maxX, maxZ);
                    TryAppendOrchRoomSocket(bRot, origin, lcx, lcz, kv.Key, string.IsNullOrEmpty(role) ? "Sales" : role, layoutId); continue;
                }
                if (r.Width < 1.35f || r.Depth < 1.35f)
                { if (!HasPropNear(_placedFootprintCount, lcx, lcz, 0.90f) && TryClaimFurnitureSpot(lcx, lcz, 0.45f, 0.45f)) EmitRearAlcoveBenchAndCabinet(ref pCount, bRot, origin, lcx, lcz, rw, rd, maxX, maxZ); continue; }
                var existingInRoom = CountExistingProps(canonicalCount, lcx, lcz, rw, rd);
                if (fn == RoomFunction.Study && (roomRetail || existingInRoom < 2)) EmitBackOfficeAccentDetails(ref pCount, _placedFootprintCount, bRot, origin, lcx, lcz, rw, rd, maxX, maxZ);
                if (existingInRoom < (roomRetail ? 5 : 3) && !TryFurnishZoneReal(bRot, origin, lcx, lcz, rw, rd, maxX, maxZ, fn, roomRetail)) FurnishZone(ref pCount, bRot, origin, lcx, lcz, rw, rd, maxX, maxZ, fn, roomRetail);
                if ((roomRetail || role == "Waiting") && (fn == RoomFunction.Study || fn == RoomFunction.Living) && !HasPropNear(_placedFootprintCount, lcx, lcz, 0.95f)) EmitWaitingLoungeGrouping(ref pCount, bRot, origin, lcx, lcz, rw, rd, maxX, maxZ);
                TryAppendOrchRoomSocket(bRot, origin, lcx, lcz, kv.Key, string.IsNullOrEmpty(role) ? MapFnToRole(fn) : role, layoutId);
            }
        }

        private void LiftNearBlackRealFurnitureMaterials()
        {
            var container = _interiorsRoot?.GetNodeOrNull<Node3D>("InteriorRealProps");
            if (container == null) return;
            var childCount = container.GetChildCount();
            if (childCount == _lastDarkLiftChildCount) return;
            _lastDarkLiftChildCount = childCount;
            for (var i = 0; i < childCount; i++)
            {
                if (container.GetChild(i) is not MultiMeshInstance3D mmi || mmi.Multimesh?.Mesh is not ArrayMesh mesh) continue;
                var lower = mmi.Name.ToString().ToLowerInvariant();
                if (!IsDarkOfficeFurnitureBatch(lower, _activeBuildingIsResidential) || !_darkFurnitureLiftedIds.Add(mmi.GetInstanceId())) continue;
                ApplyWarmDarkFurnitureLift(mesh, lower.Contains("chair") || lower.Contains("sofa"), lower.Contains("shelf") || lower.Contains("book") || lower.Contains("cabinet") || lower.Contains("cubby") || lower.Contains("cupboard") || lower.Contains("pantry") || lower.Contains("wardrobe") || lower.Contains("closet") || lower.Contains("dresser"));
            }
        }

        private static bool IsDarkOfficeFurnitureBatch(string n, bool residential) =>
            residential ? (!n.Contains("shop_") && !n.Contains("tv") && !n.Contains("monitor") && !n.Contains("stove") && !n.Contains("oven"))
            : !n.Contains("shop_") && (n.Contains("desk") || n.Contains("book") || n.Contains("chair") || n.Contains("table") || n.Contains("cabinet") || n.Contains("shelf")
                || n.Contains("cupboard") || n.Contains("wardrobe") || n.Contains("closet") || n.Contains("pantry") || n.Contains("dresser"));

        private static void ApplyWarmDarkFurnitureLift(ArrayMesh mesh, bool isSeating, bool isShelving)
        {
            for (var s = 0; s < mesh.GetSurfaceCount(); s++)
            {
                if (mesh.SurfaceGetMaterial(s) is not StandardMaterial3D sm) continue;
                var odd = (s & 1) == 1;
                sm.Roughness = Math.Clamp(sm.Roughness, 0.56f, 0.80f); sm.Metallic = MathF.Min(sm.Metallic, 0.14f);
                if (isShelving && sm.AlbedoTexture != null) { sm.AlbedoTexture = null; sm.AlbedoColor = odd ? new Color(0.62f, 0.46f, 0.30f) : new Color(0.52f, 0.38f, 0.24f); sm.Roughness = 0.66f; sm.Metallic = 0.04f; sm.EmissionEnabled = false; continue; }
                if (sm.AlbedoTexture == null)
                {
                    if (sm.AlbedoColor.Luminance < 0.34f)
                        sm.AlbedoColor = isSeating ? new Color(0.36f, 0.38f, 0.42f) : (odd ? new Color(0.56f, 0.42f, 0.28f) : new Color(0.45f, 0.33f, 0.21f));
                    continue;
                }
                sm.AlbedoColor = new Color(MathF.Max(sm.AlbedoColor.R, 0.90f), MathF.Max(sm.AlbedoColor.G, 0.86f), MathF.Max(sm.AlbedoColor.B, 0.80f), sm.AlbedoColor.A);
                sm.EmissionEnabled = true; sm.EmissionEnergyMultiplier = 0.32f;
                sm.Emission = isSeating ? new Color(0.16f, 0.17f, 0.19f) : (odd ? new Color(0.30f, 0.23f, 0.16f) : new Color(0.22f, 0.16f, 0.11f));
            }
        }

        private void FurnishMainRetailHall(ref int pCount, int canonicalCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float maxX, float maxZ)
        {
            float leftX = cx - rw * 0.27f, rightX = cx + rw * 0.27f, shelfW = MathF.Min(2.15f, rw * 0.35f), rowZ1 = cz - rd * 0.20f, rowZ2 = cz + rd * 0.04f;
            if (!HasPropNear(canonicalCount, leftX, rowZ1, 1.15f) && TryClaimFurnitureSpot(leftX, rowZ1, shelfW * 0.5f, 0.29f)) EmitOpenRetailGondola(ref pCount, bRot, origin, leftX, rowZ1, shelfW, 0, cx, cz, rw, rd, maxX, maxZ);
            if (!HasPropNear(canonicalCount, leftX, rowZ2, 1.15f) && TryClaimFurnitureSpot(leftX, rowZ2, shelfW * 0.5f, 0.29f)) EmitOpenRetailGondola(ref pCount, bRot, origin, leftX, rowZ2, shelfW, 1, cx, cz, rw, rd, maxX, maxZ);
            if (!HasPropNear(canonicalCount, rightX, rowZ1, 1.15f) && TryClaimFurnitureSpot(rightX, rowZ1, shelfW * 0.5f, 0.29f)) EmitOpenRetailGondola(ref pCount, bRot, origin, rightX, rowZ1, shelfW, 2, cx, cz, rw, rd, maxX, maxZ);
            if (!HasPropNear(canonicalCount, rightX, rowZ2, 1.15f) && TryClaimFurnitureSpot(rightX, rowZ2, shelfW * 0.5f, 0.29f)) EmitOpenRetailGondola(ref pCount, bRot, origin, rightX, rowZ2, shelfW, 3, cx, cz, rw, rd, maxX, maxZ);
            float backWallZ = cz - rd * 0.42f, coolW = MathF.Min(1.75f, rw * 0.30f), frontZ = cz + rd * 0.32f, tw = MathF.Min(1.38f, rw * 0.26f), chkW = MathF.Min(2.05f, rw * 0.35f);
            if (!HasPropNear(canonicalCount, leftX, backWallZ, 0.95f) && TryClaimFurnitureSpot(leftX, backWallZ, coolW * 0.5f, 0.28f)) EmitWallCooler(ref pCount, bRot, origin, leftX, backWallZ, coolW, cx, cz, rw, rd, maxX, maxZ);
            if (!HasPropNear(canonicalCount, rightX, backWallZ, 0.95f) && TryClaimFurnitureSpot(rightX, backWallZ, coolW * 0.5f, 0.28f)) EmitWallCooler(ref pCount, bRot, origin, rightX, backWallZ, coolW, cx, cz, rw, rd, maxX, maxZ);
            if (!HasPropNear(canonicalCount, leftX, frontZ, 1.10f) && TryClaimFurnitureSpot(leftX, frontZ, tw * 0.5f, 0.42f))
            {
                EmitLeggedTable(ref pCount, bRot, origin, leftX, frontZ, tw, 0.74f, 0.80f, WoodWalnut, cx, cz, rw, rd, maxX, maxZ);
                EmitChair(ref pCount, bRot, origin, leftX - tw * 0.32f, frontZ - 0.56f, -1f, cx, cz, rw, rd, maxX, maxZ);
                EmitChair(ref pCount, bRot, origin, leftX + tw * 0.32f, frontZ - 0.56f, -1f, cx, cz, rw, rd, maxX, maxZ);
            }
            if (!HasPropNear(canonicalCount, rightX, frontZ, 1.25f) && TryClaimFurnitureSpot(rightX, frontZ, chkW * 0.5f, 0.40f)) EmitLShapedCheckoutCounter(ref pCount, bRot, origin, rightX, frontZ, chkW, cx, cz, rw, rd, maxX, maxZ);
            if (!HasPropNear(pCount, cx, cz + rd * 0.16f, 0.95f) && TryClaimFurnitureSpot(cx, cz + rd * 0.16f, 0.46f, 0.37f)) EmitSalesFloorEndcapPallet(ref pCount, bRot, origin, cx, cz + rd * 0.16f, cx, cz, rw, rd, maxX, maxZ);
        }

        private void FurnishZone(ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float maxX, float maxZ, RoomFunction fn, bool isShop)
        {
            switch (fn)
            {
                case RoomFunction.Storage: FurnishStockroom(ref pCount, bRot, origin, cx, cz, rw, rd, maxX, maxZ, isShop); break;
                case RoomFunction.Restroom: FurnishRestroom(ref pCount, bRot, origin, cx, cz, rw, rd, maxX, maxZ); break;
                case RoomFunction.BedroomA: case RoomFunction.BedroomB: FurnishBedroom(ref pCount, bRot, origin, cx, cz, rw, rd, maxX, maxZ, fn == RoomFunction.BedroomB); break;
                case RoomFunction.Kitchen: FurnishKitchenDining(ref pCount, bRot, origin, cx, cz, rw, rd, maxX, maxZ); break;
                case RoomFunction.Study: FurnishStudyClinic(ref pCount, bRot, origin, cx, cz, rw, rd, maxX, maxZ); break;
                default: FurnishLivingLounge(ref pCount, bRot, origin, cx, cz, rw, rd, maxX, maxZ); break;
            }
        }

        private void FurnishStockroom(ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float maxX, float maxZ, bool isShop)
        {
            GetInteriorPropBounds(maxX, maxZ, ResolvePropWallInsetM(), out var bMinX, out var bMaxX, out var bMinZ, out var bMaxZ);
            var rackW = isShop ? MathF.Min(1.85f, rw * 0.60f) : MathF.Min(1.30f, rw * 0.48f);
            if (TrySnapWallFurnitureToSolidWall(cx, cz, rw, rd, rackW, 0.48f, bMinX, bMaxX, bMinZ, bMaxZ, 0, out var rx, out var rz, out _, out var ex, out var ez) && TryClaimFurnitureSpot(rx, rz, ex, ez))
            {
                if (isShop && ex >= ez) EmitOpenRetailGondola(ref pCount, bRot, origin, rx, rz, rackW, 2, cx, cz, rw, rd, maxX, maxZ);
                else EmitPropBox(ref pCount, bRot, origin, rx, 0f, rz, ex * 2f, 1.32f, ez * 2f, WoodWalnut, cx, cz, rw, rd, maxX, maxZ);
            }
            if (TrySnapWallFurnitureToSolidWall(cx, cz, rw, rd, 0.92f, 0.82f, bMinX, bMaxX, bMinZ, bMaxZ, 2, out var px, out var pz, out _, out var pex, out var pez) && TryClaimFurnitureSpot(px, pz, pex, pez))
            {
                EmitPropBox(ref pCount, bRot, origin, px, 0f, pz, pex * 2f, 0.12f, pez * 2f, WoodOak, cx, cz, rw, rd, maxX, maxZ);
                EmitPropBox(ref pCount, bRot, origin, px - 0.14f, 0.12f, pz, 0.40f, 0.40f, 0.40f, CardboardTan, cx, cz, rw, rd, maxX, maxZ);
                EmitPropBox(ref pCount, bRot, origin, px + 0.16f, 0.12f, pz, 0.38f, 0.34f, 0.36f, StockOlive, cx, cz, rw, rd, maxX, maxZ);
            }
        }

        private void FurnishRestroom(ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float maxX, float maxZ)
        {
            GetInteriorPropBounds(maxX, maxZ, ResolvePropWallInsetM(), out var bMinX, out var bMaxX, out var bMinZ, out var bMaxZ);
            if (TrySnapWallFurnitureToSolidWall(cx, cz, rw, rd, 0.68f, 0.46f, bMinX, bMaxX, bMinZ, bMaxZ, 0, out var vx, out var vz, out _, out var vex, out var vez) && TryClaimFurnitureSpot(vx, vz, vex, vez))
            {
                EmitPropBox(ref pCount, bRot, origin, vx, 0f, vz, vex * 2f, 0.82f, vez * 2f, CounterSlate, cx, cz, rw, rd, maxX, maxZ);
                EmitPropBox(ref pCount, bRot, origin, vx, 0.82f, vz, vex * 1.6f, 0.06f, vez * 1.5f, LinenWhite, cx, cz, rw, rd, maxX, maxZ);
            }
            if (TrySnapWallFurnitureToSolidWall(cx, cz, rw, rd, 0.42f, 0.56f, bMinX, bMaxX, bMinZ, bMaxZ, 3, out var tx, out var tz, out _, out var tex, out var tez) && TryClaimFurnitureSpot(tx, tz, tex, tez))
                EmitPropBox(ref pCount, bRot, origin, tx, 0f, tz, tex * 2f, 0.44f, tez * 2f, LinenWhite, cx, cz, rw, rd, maxX, maxZ);
        }

        private void FurnishBedroom(ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float maxX, float maxZ, bool altPalette)
        {
            GetInteriorPropBounds(maxX, maxZ, ResolvePropWallInsetM(), out var bMinX, out var bMaxX, out var bMinZ, out var bMaxZ);
            float bedW = MathF.Min(1.38f, rw * 0.48f), bedD = MathF.Min(1.88f, rd * 0.60f);
            var blanket = altPalette ? new Color(0.28f, 0.42f, 0.34f) : DuvetNavy;
            if (TrySnapWallFurnitureToSolidWall(cx, cz, rw, rd, bedW, bedD, bMinX, bMaxX, bMinZ, bMaxZ, 0, out var bx, out var bz, out _, out var bex, out var bez) && TryClaimFurnitureSpot(bx, bz, bex, bez))
            {
                float sw = bex * 2f, sd = bez * 2f;
                EmitPropBox(ref pCount, bRot, origin, bx, 0f, bz, sw, 0.34f, sd, WoodWalnut, cx, cz, rw, rd, maxX, maxZ);
                EmitPropBox(ref pCount, bRot, origin, bx, 0.34f, bz, sw * 0.94f, 0.16f, sd * 0.92f, LinenWhite, cx, cz, rw, rd, maxX, maxZ);
                EmitPropBox(ref pCount, bRot, origin, bx, 0.46f, bz, sw * 0.92f, 0.08f, sd * 0.58f, blanket, cx, cz, rw, rd, maxX, maxZ);
            }
            if (TrySnapWallFurnitureToSolidWall(cx, cz, rw, rd, 0.48f, 0.44f, bMinX, bMaxX, bMinZ, bMaxZ, 3, out var nx, out var nz, out _, out var nex, out var nez) && TryClaimFurnitureSpot(nx, nz, nex, nez, 0.10f))
                EmitPropBox(ref pCount, bRot, origin, nx, 0f, nz, nex * 2f, 0.54f, nez * 2f, WoodOak, cx, cz, rw, rd, maxX, maxZ);
        }

        private void FurnishLivingLounge(ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float maxX, float maxZ)
        {
            GetInteriorPropBounds(maxX, maxZ, ResolvePropWallInsetM(), out var bMinX, out var bMaxX, out var bMinZ, out var bMaxZ);
            var sofaW = MathF.Min(2.05f, rw * 0.60f);
            if (TrySnapWallFurnitureToSolidWall(cx, cz, rw, rd, sofaW, 0.80f, bMinX, bMaxX, bMinZ, bMaxZ, 0, out var sx, out var sz, out _, out var sex, out var sez) && TryClaimFurnitureSpot(sx, sz, sex, sez))
            {
                EmitPropBox(ref pCount, bRot, origin, sx, 0f, sz, sex * 2f, 0.40f, sez * 2f, SofaCharcoal, cx, cz, rw, rd, maxX, maxZ);
                EmitPropBox(ref pCount, bRot, origin, sx, 0.40f, sz, sex * 1.9f, 0.32f, sez * 0.7f, CushionLinen, cx, cz, rw, rd, maxX, maxZ);
            }
            if (TryPlaceCenterRoomItem(cx, cz, rw, rd, MathF.Min(1.12f, rw * 0.38f), 0.62f, bMinX, bMaxX, bMinZ, bMaxZ, out var tw, out var td)
                && TryClaimFurnitureSpot(cx, cz, tw * 0.5f, td * 0.5f, 0.12f, allowCenterCorridor: true))
                EmitLeggedTable(ref pCount, bRot, origin, cx, cz, tw, 0.42f, td, WoodWalnut, cx, cz, rw, rd, maxX, maxZ);
        }

        private void FurnishKitchenDining(ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float maxX, float maxZ)
        {
            GetInteriorPropBounds(maxX, maxZ, ResolvePropWallInsetM(), out var bMinX, out var bMaxX, out var bMinZ, out var bMaxZ);
            var cntW = MathF.Min(2.00f, rw * 0.58f);
            if (TrySnapWallFurnitureToSolidWall(cx, cz, rw, rd, cntW, 0.58f, bMinX, bMaxX, bMinZ, bMaxZ, 0, out var kx, out var kz, out _, out var kex, out var kez) && TryClaimFurnitureSpot(kx, kz, kex, kez))
            {
                EmitPropBox(ref pCount, bRot, origin, kx, 0f, kz, kex * 2f, 0.86f, kez * 2f, WoodOak, cx, cz, rw, rd, maxX, maxZ);
                EmitPropBox(ref pCount, bRot, origin, kx, 0.86f, kz, kex * 2f + 0.04f, 0.06f, kez * 2f + 0.04f, CounterSlate, cx, cz, rw, rd, maxX, maxZ);
            }
            if (TryPlaceCenterRoomItem(cx, cz, rw, rd, MathF.Min(1.38f, rw * 0.44f), 0.82f, bMinX, bMaxX, bMinZ, bMaxZ, out var tw, out var td)
                && TryClaimFurnitureSpot(cx, cz, tw * 0.5f, td * 0.5f, 0.12f, allowCenterCorridor: true))
                EmitLeggedTable(ref pCount, bRot, origin, cx, cz, tw, 0.74f, td, WoodWalnut, cx, cz, rw, rd, maxX, maxZ);
        }

        private void FurnishStudyClinic(ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float maxX, float maxZ)
        {
            GetInteriorPropBounds(maxX, maxZ, ResolvePropWallInsetM(), out var bMinX, out var bMaxX, out var bMinZ, out var bMaxZ);
            var deskW = MathF.Min(1.42f, rw * 0.52f);
            if (TrySnapWallFurnitureToSolidWall(cx, cz, rw, rd, deskW, 0.68f, bMinX, bMaxX, bMinZ, bMaxZ, 0, out var dx, out var dz, out _, out var dex, out var dez) && TryClaimFurnitureSpot(dx, dz, dex, dez))
            {
                EmitLeggedTable(ref pCount, bRot, origin, dx, dz, dex * 2f, 0.74f, dez * 2f, WoodOak, cx, cz, rw, rd, maxX, maxZ);
                EmitPropBox(ref pCount, bRot, origin, dx, 0.74f, dz, MathF.Min(0.50f, dex * 1.4f), 0.34f, 0.06f, ScreenDark, cx, cz, rw, rd, maxX, maxZ);
            }
            var bkLen = MathF.Min(1.12f, MathF.Max(rw, rd) * 0.38f);
            if (TrySnapWallFurnitureToSolidWall(cx, cz, rw, rd, bkLen, 0.40f, bMinX, bMaxX, bMinZ, bMaxZ, 2, out var bx, out var bz, out _, out var bex, out var bez) && TryClaimFurnitureSpot(bx, bz, bex, bez, 0.10f))
                EmitPropBox(ref pCount, bRot, origin, bx, 0f, bz, bex * 2f, 1.18f, bez * 2f, WoodWalnut, cx, cz, rw, rd, maxX, maxZ);
        }

        private void EmitLeggedTable(ref int pCount, Basis bRot, Vector3 origin, float tx, float tz, float tw, float th, float td, Color topCol, float rCx, float rCz, float rw, float rd, float maxX, float maxZ)
        {
            EmitPropBox(ref pCount, bRot, origin, tx, th - 0.095f, tz, tw + 0.03f, 0.030f, td + 0.03f, WoodEspresso, rCx, rCz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, tx, th - 0.065f, tz, tw, 0.065f, td, topCol, rCx, rCz, rw, rd, maxX, maxZ);
            float lx = tw * 0.44f, lz = td * 0.42f, lh = th - 0.07f;
            for (var sx = -1; sx <= 1; sx += 2)
                for (var sz = -1; sz <= 1; sz += 2)
                    EmitPropBox(ref pCount, bRot, origin, tx + sx * lx, 0f, tz + sz * lz, 0.07f, lh, 0.07f, MetalDark, rCx, rCz, rw, rd, maxX, maxZ);
        }

        private void EmitChair(ref int pCount, Basis bRot, Vector3 origin, float x, float z, float backSignZ, float rCx, float rCz, float rw, float rd, float maxX, float maxZ)
        { EmitPropBox(ref pCount, bRot, origin, x, 0f, z, 0.42f, 0.44f, 0.42f, SofaCharcoal, rCx, rCz, rw, rd, maxX, maxZ); EmitPropBox(ref pCount, bRot, origin, x, 0.44f, z + backSignZ * 0.17f, 0.42f, 0.40f, 0.08f, WoodWalnut, rCx, rCz, rw, rd, maxX, maxZ); }

        private void EmitPropBox(ref int pCount, Basis bRot, Vector3 origin, float lx, float baseY, float lz, float sx, float sy, float sz, Color col, float rCx, float rCz, float rw, float rd, float maxX, float maxZ)
        {
            if (pCount >= MaxRenderedProps) return;
            GetInteriorPropBounds(maxX, maxZ, ResolvePropWallInsetM(), out var bMinX, out var bMaxX, out var bMinZ, out var bMaxZ);
            float rMinX = MathF.Max(rCx - rw * 0.5f + 0.18f, bMinX), rMaxX = MathF.Min(rCx + rw * 0.5f - 0.18f, bMaxX);
            float rMinZ = MathF.Max(rCz - rd * 0.5f + 0.18f, bMinZ), rMaxZ = MathF.Min(rCz + rd * 0.5f - 0.18f, bMaxZ);
            float x = lx, z = lz;
            if (!TryFitPropInsideFloor(ref x, ref z, sx * 0.5f, sz * 0.5f, rCx, rCz, rMinX, rMaxX, rMinZ, rMaxZ, 0.55f)) return;
            if (OverlapsAnyDoorClearance(x, z, sx * 0.5f, sz * 0.5f)) return;
            if (x - sx * 0.5f < bMinX - 0.02f || x + sx * 0.5f > bMaxX + 0.02f || z - sz * 0.5f < bMinZ - 0.02f || z + sz * 0.5f > bMaxZ + 0.02f) _lastWallClipViolations++;
            RecordPlacedFootprint(x, z);
            if (!IsLocalPointInVisibleRoom(x, z)) return;
            var worldPos = origin + bRot * new Vector3(x, GetPropFloorBaseY() + baseY + sy * 0.5f, z);
            _propMesh.SetInstanceTransform(pCount, new Transform3D(bRot * Basis.FromScale(new Vector3(sx, sy, sz)), worldPos));
            _propMesh.SetInstanceColor(pCount, col.SrgbToLinear());
            pCount++;
        }

        private void ResolveEffectiveOrchRooms(
            float w, float d, string archetype, IReadOnlyDictionary<string, InteriorRectXZ[]> fallbackRects, Vector2 fallbackCenter,
            out IReadOnlyDictionary<string, InteriorRectXZ[]> effRects, out Vector2 effCenter, out Dictionary<string, string> roleMap, out string layoutId)
        {
            effRects = fallbackRects; effCenter = fallbackCenter; roleMap = null; layoutId = archetype ?? "";
            if (_orchLayouts.IndexedLayoutCount == 0 || (_hasKitBounds && IsRetailArchetype(archetype))) return;
            var useOrKind = ActiveCutawayBuildingIndex >= 0 && _scene?.Buildings != null && ActiveCutawayBuildingIndex < _scene.Buildings.Count
                ? (_scene.Buildings[ActiveCutawayBuildingIndex].Use ?? _scene.Buildings[ActiveCutawayBuildingIndex].Kind.ToString()) : archetype;
            if (!_orchLayouts.TryResolveRoomMap(useOrKind, Math.Max(0, ActiveCutawayBuildingIndex), w, d, out var resolvedId, _orchRectBuf, _orchRoleBuf, out _)) return;
            layoutId = resolvedId; roleMap = _orchRoleBuf;
            if (!_hasKitBounds) { effRects = _orchRectBuf; effCenter = Vector2.Zero; }
        }

        private static string ResolveRoomRole(string roomKey, Dictionary<string, string> roleMap) =>
            roleMap != null && roleMap.TryGetValue(roomKey, out var r) && !string.IsNullOrEmpty(r) ? r : GodotBuildingLayoutLibrary.InferRoleFromRoomKey(roomKey);

        private static RoomFunction ResolveRoomFunctionWithRole(string role, string roomId, float rw, float rd, string arch, int idx, bool isShop) => role switch
        {
            "Hallway" => RoomFunction.Corridor, "Bathroom" => RoomFunction.Restroom, "Storage" or "Evidence" => RoomFunction.Storage,
            "Office" or "Briefing" or "Interview" or "ExamRoom" => RoomFunction.Study, "Kitchen" or "Dining" => RoomFunction.Kitchen,
            "Bedroom" => (idx & 1) == 0 ? RoomFunction.BedroomA : RoomFunction.BedroomB, "LivingRoom" or "Waiting" => RoomFunction.Living,
            _ => ClassifyRoomFunction(roomId, rw, rd, arch, idx, isShop)
        };

        private static string MapFnToRole(RoomFunction fn) => fn switch
        {
            RoomFunction.Living => "LivingRoom", RoomFunction.Kitchen => "Kitchen", RoomFunction.BedroomA or RoomFunction.BedroomB => "Bedroom",
            RoomFunction.Study => "Office", RoomFunction.Storage => "Storage", _ => ""
        };

        private bool EmitIconicRoomFloorFinish(ref int cursor, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float floorY, float limX, float limZ, string role)
        {
            if (!GodotBuildingLayoutLibrary.TryGetIconicFloorColor(role, out var col)) return false;
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx, floorY, cz, rw, 0.016f, rd, col, limX, limZ);
            EmitRoomPerimeterBaseboards(ref cursor, bRot, origin, cx, cz, rw, rd, floorY, limX, limZ);
            return true;
        }

        private bool TryFurnishIconicOrchRoom(ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float maxX, float maxZ, string role)
        {
            if (string.IsNullOrEmpty(role) || !GodotBuildingLayoutLibrary.TryBuildIconicRoomProps(role, rw, rd, _orchGroupBuf, _orchBoxBuf)) return false;
            for (var g = 0; g < _orchGroupBuf.Count; g++)
            {
                var grp = _orchGroupBuf[g];
                if (!TryClaimFurnitureSpot(cx + grp.FootX, cz + grp.FootZ, grp.HalfW, grp.HalfD, 0.08f)) continue;
                for (var i = 0; i < grp.BoxCount; i++)
                { var b = _orchBoxBuf[grp.BoxStart + i]; EmitPropBox(ref pCount, bRot, origin, cx + b.Lx, b.BaseY, cz + b.Lz, b.Sx, b.Sy, b.Sz, b.Col, cx, cz, rw, rd, maxX, maxZ); }
            }
            return true;
        }

        private void TryAppendOrchRoomSocket(Basis bRot, Vector3 origin, float cx, float cz, string roomKey, string role, string layoutId)
        {
            if (_activeSockets.Count >= MaxRenderedSockets) return;
            var sockType = GodotBuildingLayoutLibrary.ResolveSocketTypeForRole(role);
            if (sockType == GodotInteriorSocketType.Unknown) return;
            var worldPos = origin + bRot * new Vector3(cx, GetPropFloorBaseY(), cz);
            for (var i = 0; i < _activeSockets.Count; i++) if (_activeSockets[i].WorldPosition.DistanceSquaredTo(worldPos) < 1.44f) return;
            _activeSockets.Add(new GodotResolvedNpcSocket
            {
                SocketId = $"orch_{layoutId}_{roomKey}_{_activeSockets.Count}", BuildingIndex = ActiveCutawayBuildingIndex,
                BuildingId = layoutId, RoomId = roomKey, FloorLevel = 0, SocketType = sockType, RawKind = sockType.ToString(),
                Sex = (_activeSockets.Count & 1) == 0 ? "male" : "female", WorldPosition = worldPos, WorldForward = (bRot * Vector3.Back).Normalized()
            });
        }

        private void RunOrchLayoutSelfTest()
        {
            var res = _orchLayouts.RunSelfTest();
            LastOrchLayoutSelfTest = res;
            GD.Print($"[Interiors] OrchLayoutsSelfTest={(res.Ok ? "PASS" : "FAIL")} {res.Summary}");
            if (!res.Ok && _orchLayouts.IndexedLayoutCount > 0) GD.PushError($"[Interiors] OrchLayoutsSelfTest FAILED: {res.Summary}");
        }

        private bool HasPropNear(int count, float x, float z, float radiusM)
        {
            var rSq = radiusM * radiusM;
            for (var i = 0; i < count; i++) if ((_placedPropLocalXZ[i].X - x) * (_placedPropLocalXZ[i].X - x) + (_placedPropLocalXZ[i].Y - z) * (_placedPropLocalXZ[i].Y - z) <= rSq) return true;
            return false;
        }

        private int CountExistingProps(int currentCount, float cx, float cz, float rw, float rd)
        {
            float hw = rw * 0.5f, hd = rd * 0.5f; var hits = 0;
            for (var i = 0; i < currentCount; i++) if (MathF.Abs(_placedPropLocalXZ[i].X - cx) <= hw && MathF.Abs(_placedPropLocalXZ[i].Y - cz) <= hd) hits++;
            return hits;
        }
    }
}
