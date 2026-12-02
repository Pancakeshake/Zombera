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
        private static readonly Color CorridorSlate = new(0.32f, 0.34f, 0.38f), BaseboardDark = new(0.36f, 0.35f, 0.33f);
        private static readonly Color OfficeCarpetBlue = new(0.24f, 0.30f, 0.38f), StorageConcrete = new(0.46f, 0.45f, 0.42f), RestroomTileBlue = new(0.30f, 0.39f, 0.43f);
        private static readonly Color SofaCharcoal = new(0.34f, 0.37f, 0.42f), CushionLinen = new(0.64f, 0.59f, 0.52f), LinenWhite = new(0.62f, 0.54f, 0.44f);
        private static readonly Color DuvetNavy = new(0.18f, 0.27f, 0.39f), CoolerGlass = new(0.18f, 0.28f, 0.36f);
        private static readonly Color ScreenDark = new(0.18f, 0.22f, 0.28f), StockOlive = new(0.28f, 0.32f, 0.24f), CardboardTan = new(0.45f, 0.36f, 0.25f);

        private readonly HashSet<ulong> _darkFurnitureLiftedIds = new();
        private int _shelfCategorySeq;

        private float GetRoomFloorSurfaceY() => _activeFloorDeckRelY + 0.018f;
        private float GetPropFloorBaseY() => _activeFloorDeckRelY + 0.022f;

        private void EmitFunctionalRoomFloors(
            ref int cursor, Basis bRot, Vector3 origin, float w, float d,
            IReadOnlyDictionary<string, InteriorRectXZ[]> rects, Vector2 centerXZ, string archetype)
        {
            HideSalesFloorTiledOverlays();
            var floorY = GetRoomFloorSurfaceY();
            var edgeInset = _hasKitBounds ? 0.28f : 0.16f;
            var limX = w * 0.5f - edgeInset; var limZ = d * 0.5f - edgeInset;
            var isShop = archetype == "corner-shop" || archetype == "clinic";
            var idx = 0;
            foreach (var kv in rects)
            {
                if (IsUpperFloorRoom(kv.Key) || kv.Value.Length == 0) continue;
                var r = kv.Value[0];
                if (r.Width < 1.0f || r.Depth < 1.0f) continue;

                var fn = ClassifyRoomFunction(kv.Key, r.Width, r.Depth, archetype, idx++, isShop);
                var lcx = r.CenterX - centerXZ.X; var lcz = -(r.CenterZ - centerXZ.Y);
                var rw = MathF.Min(r.Width - 0.16f, w - 0.56f);
                var rd = MathF.Min(r.Depth - 0.16f, d - 0.56f);
                if (rw < 0.75f || rd < 0.75f) continue;

                if (rw >= 4.4f && rd >= 3.6f)
                { EmitSalesFloorTerrazzo(ref cursor, bRot, origin, lcx, lcz, rw, rd, floorY, limX, limZ); EmitRoomPerimeterBaseboards(ref cursor, bRot, origin, lcx, lcz, rw, rd, floorY, limX, limZ); continue; }
                if (fn == RoomFunction.Corridor)
                { EmitCorridorLinoleum(ref cursor, bRot, origin, lcx, lcz, rw, rd, floorY, limX, limZ); EmitCorridorRunnerDetail(ref cursor, bRot, origin, lcx, lcz, rw, rd, floorY, limX, limZ); EmitRoomPerimeterBaseboards(ref cursor, bRot, origin, lcx, lcz, rw, rd, floorY, limX, limZ); continue; }
                if (fn == RoomFunction.Restroom)
                { EmitRestroomBlueTiles(ref cursor, bRot, origin, lcx, lcz, rw, rd, floorY, limX, limZ); EmitRestroomMatDetail(ref cursor, bRot, origin, lcx, lcz, rw, rd, floorY, limX, limZ); EmitRoomPerimeterBaseboards(ref cursor, bRot, origin, lcx, lcz, rw, rd, floorY, limX, limZ); continue; }
                if (fn == RoomFunction.Storage)
                { EmitClampedFloorSlab(ref cursor, bRot, origin, lcx, floorY, lcz, rw, 0.016f, rd, StorageConcrete, limX, limZ); EmitStorageTrimDetail(ref cursor, bRot, origin, lcx, lcz, rw, rd, floorY, limX, limZ); EmitRoomPerimeterBaseboards(ref cursor, bRot, origin, lcx, lcz, rw, rd, floorY, limX, limZ); continue; }

                var (floorCol, carpetCol) = PickRoomFloorColors(fn);
                EmitClampedFloorSlab(ref cursor, bRot, origin, lcx, floorY, lcz, rw, 0.016f, rd, floorCol, limX, limZ);
                if (carpetCol.A > 0.1f && rw >= 1.8f && rd >= 1.8f)
                {
                    var cw = MathF.Min(rw * 0.68f, 3.4f); var cd = MathF.Min(rd * 0.66f, 2.8f);
                    EmitClampedFloorSlab(ref cursor, bRot, origin, lcx, floorY + 0.008f, lcz, cw, 0.010f, cd, carpetCol.Darkened(0.18f), limX, limZ);
                    EmitClampedFloorSlab(ref cursor, bRot, origin, lcx, floorY + 0.013f, lcz, cw - 0.18f, 0.009f, cd - 0.18f, carpetCol, limX, limZ);
                }
                EmitRoomPerimeterBaseboards(ref cursor, bRot, origin, lcx, lcz, rw, rd, floorY, limX, limZ);
            }
        }

        private void EmitSalesFloorTerrazzo(
            ref int cursor, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd,
            float floorY, float limX, float limZ)
        {
            var minX = _hasKitBounds ? MathF.Max(-limX, _kitMinX + 0.34f) : -limX + 0.08f;
            var maxX = _hasKitBounds ? MathF.Min(limX, _kitMaxX - 0.34f) : limX - 0.08f;
            var minZ = _hasKitBounds ? MathF.Max(-limZ, _kitMinZ + 0.34f) : -limZ + 0.08f;
            var maxZ = _hasKitBounds ? MathF.Min(limZ, _kitMaxZ - 0.34f) : limZ - 0.08f;
            var x0 = MathF.Max(minX, cx - rw * 0.5f); var x1 = MathF.Min(maxX, cx + rw * 0.5f);
            var z0 = MathF.Max(minZ, cz - rd * 0.5f); var z1 = MathF.Min(maxZ, cz + rd * 0.5f);
            if (TryClipRectToKitFloor(ref x0, ref x1, ref z0, ref z1, rw, rd))
            {
                var cw = x1 - x0; var cd = z1 - z0;
                if (cw >= 0.4f && cd >= 0.4f)
                {
                    var midX = (x0 + x1) * 0.5f; var midZ = (z0 + z1) * 0.5f;
                    EmitSlab(ref cursor, bRot, origin, new Vector3(midX, floorY, midZ), new Vector3(cw, 0.014f, cd), TerrazzoLight);
                    PlaceSalesFloorTiledOverlay(bRot, origin, new Vector3(midX, floorY + 0.011f, midZ), cw, cd);
                }
            }
            EmitEntranceWelcomeMatDetail(ref cursor, bRot, origin, cx, cz, rw, rd, floorY, limX, limZ);
        }

        private void EmitCorridorLinoleum(
            ref int cursor, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd,
            float floorY, float limX, float limZ)
        {
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx, floorY, cz, rw, 0.016f, rd, CorridorSlate, limX, limZ);
            var ox = rw >= rd ? 0f : rw * 0.46f; var oz = rw >= rd ? rd * 0.46f : 0f;
            var sw = rw >= rd ? rw : 0.10f; var sd = rw >= rd ? 0.10f : rd;
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx - ox, floorY + 0.008f, cz - oz, sw, 0.010f, sd, BaseboardDark, limX, limZ);
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx + ox, floorY + 0.008f, cz + oz, sw, 0.010f, sd, BaseboardDark, limX, limZ);
        }

        private void EmitRestroomBlueTiles(
            ref int cursor, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd,
            float floorY, float limX, float limZ)
        {
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx, floorY, cz, rw, 0.016f, rd, RestroomTileBlue, limX, limZ);
            var cols = Math.Clamp((int)MathF.Round(rw / 0.85f), 2, 4);
            var rows = Math.Clamp((int)MathF.Round(rd / 0.85f), 2, 4);
            var tw = rw / cols; var td = rd / rows;
            for (var c = 0; c < cols; c++)
                for (var r = 0; r < rows; r++)
                    if (((c + r) & 1) == 0)
                        EmitClampedFloorSlab(ref cursor, bRot, origin, cx - rw * 0.5f + (c + 0.5f) * tw, floorY + 0.007f, cz - rd * 0.5f + (r + 0.5f) * td, tw - 0.04f, 0.009f, td - 0.04f, RestroomTileBlue.Lightened(0.10f), limX, limZ);
        }

        private void EmitClampedFloorSlab(
            ref int cursor, Basis bRot, Vector3 origin, float lx, float ly, float lz,
            float sx, float sy, float sz, Color col, float limX, float limZ)
        {
            var minX = _hasKitBounds ? MathF.Max(-limX, _kitMinX + 0.30f) : -limX;
            var maxX = _hasKitBounds ? MathF.Min(limX, _kitMaxX - 0.30f) : limX;
            var minZ = _hasKitBounds ? MathF.Max(-limZ, _kitMinZ + 0.30f) : -limZ;
            var maxZ = _hasKitBounds ? MathF.Min(limZ, _kitMaxZ - 0.30f) : limZ;
            var x0 = MathF.Max(minX, lx - sx * 0.5f); var x1 = MathF.Min(maxX, lx + sx * 0.5f);
            var z0 = MathF.Max(minZ, lz - sz * 0.5f); var z1 = MathF.Min(maxZ, lz + sz * 0.5f);
            if (!TryClipRectToKitFloor(ref x0, ref x1, ref z0, ref z1, sx, sz)) return;
            if (x1 - x0 <= 0.02f || z1 - z0 <= 0.02f) return;
            EmitSlab(ref cursor, bRot, origin, new Vector3((x0 + x1) * 0.5f, ly, (z0 + z1) * 0.5f), new Vector3(x1 - x0, sy, z1 - z0), col);
        }

        private void EmitDetailedCanonicalProp(ref int pCount, GodotResolvedInteriorProp p, Vector3 pos, Vector3 local)
        {
            if (pCount == 0) _shelfCategorySeq = 0;
            var k = $"{p.PropKey} {p.Role}".ToLowerInvariant();
            var sx = Math.Clamp(p.EffectiveSize.X, 0.42f, 2.2f);
            var sy = Math.Clamp(p.EffectiveSize.Y, 0.40f, 1.8f);
            var sz = Math.Clamp(p.EffectiveSize.Z, 0.42f, 2.2f);
            var basis = p.WorldBasis;

            if (k.Contains("counter") || k.Contains("desk") || k.Contains("table") || k.Contains("recept") || k.Contains("cash") || k.Contains("bench"))
            { EmitCanonicalCheckoutCounter(ref pCount, basis, pos, sx, sy, sz, local); return; }
            if (k.Contains("shelf") || k.Contains("rack") || k.Contains("cabinet") || k.Contains("locker") || k.Contains("book") || k.Contains("store") || k.Contains("display"))
            { EmitCanonicalShelfUnit(ref pCount, basis, pos, sx, sy, sz, local); return; }
            if (k.Contains("fridge") || k.Contains("freez") || k.Contains("stove") || k.Contains("wash"))
            {
                EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, sy * 0.5f, 0f), new Vector3(sx, sy, sz), MetalDark, local);
                EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, sy * 0.54f, sz * 0.49f), new Vector3(sx * 0.86f, sy * 0.72f, 0.04f), CoolerGlass, local);
                EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(sx * 0.36f, sy * 0.52f, sz * 0.52f), new Vector3(0.05f, 0.36f, 0.04f), SteelTrim, local);
                return;
            }

            // Realistic weathered display counter / stock crate base (no saturated green block).
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, sy * 0.44f, 0f), new Vector3(sx * 0.92f, sy * 0.86f, sz * 0.90f), WoodEspresso, local);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, sy * 0.90f, 0f), new Vector3(sx, 0.06f, sz), CounterSlate, local);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(0f, sy * 0.50f, 0f), new Vector3(sx * 0.96f, 0.05f, sz * 0.94f), MetalDark, local);
            EmitOrientedSubBox(ref pCount, basis, pos, new Vector3(-sx * 0.16f, sy * 0.93f + 0.09f, 0f), new Vector3(MathF.Min(0.32f, sx * 0.42f), 0.18f, MathF.Min(0.26f, sz * 0.52f)), KraftWarm, local);
        }

        private void EmitOrientedSubBox(
            ref int pCount, Basis basis, Vector3 baseWorld, Vector3 localOffset, Vector3 size, Color col, Vector3 roomLocal)
        {
            if (pCount >= MaxRenderedProps) return;
            _propMesh.SetInstanceTransform(pCount, new Transform3D(basis * Basis.FromScale(size), baseWorld + basis * localOffset));
            _propMesh.SetInstanceColor(pCount, col.SrgbToLinear());
            RecordPlacedFootprint(roomLocal.X, roomLocal.Z);
            pCount++;
        }

        private void EmitSupplementalRoomFurnishing(
            ref int pCount, Basis bRot, Vector3 origin, float w, float d, float maxX, float maxZ,
            IReadOnlyDictionary<string, InteriorRectXZ[]> rects, Vector2 centerXZ, string archetype)
        {
            var canonicalCount = _placedFootprintCount;
            var isShop = archetype == "corner-shop" || archetype == "clinic";
            var roomIdx = 0;
            foreach (var kv in rects)
            {
                if (pCount >= MaxRenderedProps - 20) break;
                if (IsUpperFloorRoom(kv.Key) || kv.Value.Length == 0) continue;
                var r = kv.Value[0];
                var narrowAlcove = MathF.Min(r.Width, r.Depth) >= 1.02f && MathF.Max(r.Width, r.Depth) >= 2.6f;
                if ((r.Width < 1.6f || r.Depth < 1.6f) && !narrowAlcove) continue;

                var fn = ClassifyRoomFunction(kv.Key, r.Width, r.Depth, archetype, roomIdx++, isShop);
                if (fn == RoomFunction.Corridor) continue;

                var lcx = r.CenterX - centerXZ.X; var lcz = -(r.CenterZ - centerXZ.Y);
                var rw = MathF.Min(r.Width, w - 0.50f); var rd = MathF.Min(r.Depth, d - 0.50f);

                if (rw >= 4.4f && rd >= 3.6f)
                {
                    if (!TryFurnishRetailHallReal(ref pCount, canonicalCount, bRot, origin, lcx, lcz, rw, rd, maxX, maxZ))
                        FurnishMainRetailHall(ref pCount, canonicalCount, bRot, origin, lcx, lcz, rw, rd, maxX, maxZ);
                    EmitRetailProduceAndEndcapCrates(ref pCount, _placedFootprintCount, bRot, origin, lcx, lcz, rw, rd, maxX, maxZ);
                    continue;
                }
                if (r.Width < 1.6f || r.Depth < 1.6f)
                {
                    if (!HasPropNear(_placedFootprintCount, lcx, lcz, 0.90f))
                        EmitRearAlcoveBenchAndCabinet(ref pCount, bRot, origin, lcx, lcz, rw, rd, maxX, maxZ);
                    continue;
                }
                if (fn == RoomFunction.Study)
                    EmitBackOfficeAccentDetails(ref pCount, _placedFootprintCount, bRot, origin, lcx, lcz, rw, rd, maxX, maxZ);
                if (CountExistingProps(canonicalCount, lcx, lcz, rw, rd) < 5)
                {
                    if (!TryFurnishZoneReal(bRot, origin, lcx, lcz, rw, rd, maxX, maxZ, fn))
                        FurnishZone(ref pCount, bRot, origin, lcx, lcz, rw, rd, maxX, maxZ, fn);
                }
                if ((fn == RoomFunction.Study || fn == RoomFunction.Living) && !HasPropNear(_placedFootprintCount, lcx, lcz, 0.95f))
                    EmitWaitingLoungeGrouping(ref pCount, bRot, origin, lcx, lcz, rw, rd, maxX, maxZ);
            }
            LiftNearBlackRealFurnitureMaterials();
        }

        // Lifts near-black rear-office desk, chair, and bookcase GLB albedos into warm walnut/oak/slate
        // so desk panels, chair backs, and bookcase shelf compartments read crisply in cutaway (04 #9).
        private void LiftNearBlackRealFurnitureMaterials()
        {
            var container = _interiorsRoot?.GetNodeOrNull<Node3D>("InteriorRealProps");
            if (container == null) return;
            for (var i = 0; i < container.GetChildCount(); i++)
            {
                if (container.GetChild(i) is not MultiMeshInstance3D mmi || mmi.Multimesh?.Mesh is not ArrayMesh mesh) continue;
                var lower = mmi.Name.ToString().ToLowerInvariant();
                if (!IsDarkOfficeFurnitureBatch(lower) || !_darkFurnitureLiftedIds.Add(mmi.GetInstanceId())) continue;
                ApplyWarmDarkFurnitureLift(mesh, lower.Contains("chair") || lower.Contains("sofa"));
            }
        }

        private static bool IsDarkOfficeFurnitureBatch(string n) =>
            !n.Contains("shop_") && (n.Contains("desk") || n.Contains("book") || n.Contains("chair") || n.Contains("table") || n.Contains("cabinet") || n.Contains("shelf"));

        private static void ApplyWarmDarkFurnitureLift(ArrayMesh mesh, bool isSeating)
        {
            for (var s = 0; s < mesh.GetSurfaceCount(); s++)
            {
                if (mesh.SurfaceGetMaterial(s) is not StandardMaterial3D sm) continue;
                var odd = (s & 1) == 1;
                sm.Roughness = Math.Clamp(sm.Roughness, 0.56f, 0.80f);
                sm.Metallic = MathF.Min(sm.Metallic, 0.14f);
                if (sm.AlbedoTexture == null)
                {
                    if (sm.AlbedoColor.Luminance < 0.30f)
                        sm.AlbedoColor = isSeating ? new Color(0.36f, 0.38f, 0.42f) : (odd ? new Color(0.46f, 0.35f, 0.24f) : new Color(0.33f, 0.24f, 0.17f));
                    continue;
                }
                sm.AlbedoColor = new Color(MathF.Max(sm.AlbedoColor.R, 0.90f), MathF.Max(sm.AlbedoColor.G, 0.86f), MathF.Max(sm.AlbedoColor.B, 0.80f), sm.AlbedoColor.A);
                sm.EmissionEnabled = true;
                sm.Emission = isSeating ? new Color(0.16f, 0.17f, 0.19f) : (odd ? new Color(0.30f, 0.23f, 0.16f) : new Color(0.22f, 0.16f, 0.11f));
                sm.EmissionEnergyMultiplier = 0.26f;
            }
        }

        private void EmitWaitingLoungeGrouping(
            ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float maxX, float maxZ)
        {
            var benchW = MathF.Min(1.48f, rw * 0.52f); var bz = cz - rd * 0.16f;
            EmitPropBox(ref pCount, bRot, origin, cx - rw * 0.06f, 0f, bz, benchW, 0.38f, 0.54f, SofaCharcoal, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx - rw * 0.06f, 0.38f, bz - 0.21f, benchW, 0.36f, 0.12f, SofaCharcoal.Darkened(0.14f), cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx - rw * 0.06f, 0.38f, bz + 0.04f, benchW * 0.88f, 0.07f, 0.42f, CushionLinen, cx, cz, rw, rd, maxX, maxZ);
            EmitLeggedTable(ref pCount, bRot, origin, cx - rw * 0.04f, cz + rd * 0.18f, MathF.Min(0.86f, rw * 0.34f), 0.44f, 0.48f, WoodWalnut, cx, cz, rw, rd, maxX, maxZ);
            var px = cx + rw * 0.32f; var pz = cz - rd * 0.20f;
            EmitPropBox(ref pCount, bRot, origin, px, 0f, pz, 0.38f, 0.40f, 0.38f, WoodOak, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, px, 0.40f, pz, 0.46f, 0.34f, 0.46f, new Color(0.19f, 0.34f, 0.18f), cx, cz, rw, rd, maxX, maxZ);
        }

        private void EmitRearAlcoveBenchAndCabinet(
            ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float maxX, float maxZ)
        {
            var alongX = rw >= rd; var span = alongX ? rw : rd;
            var slim = MathF.Min(0.44f, (alongX ? rd : rw) * 0.42f);
            var cabLen = MathF.Min(1.25f, span * 0.32f); var off = span * 0.24f;
            var ox = alongX ? off : 0f; var oz = alongX ? 0f : off;
            var cw = alongX ? cabLen : slim; var cd = alongX ? slim : cabLen;
            var pw = alongX ? 0.42f : slim; var pd = alongX ? slim : 0.42f;
            var fw = alongX ? 0.46f : slim; var fd = alongX ? slim : 0.46f;
            EmitPropBox(ref pCount, bRot, origin, cx - ox, 0f, cz - oz, cw, 0.78f, cd, WoodWalnut, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx - ox, 0.78f, cz - oz, cw + 0.04f, 0.05f, cd + 0.04f, CounterSlate, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx + ox, 0f, cz + oz, pw, 0.42f, pd, WoodOak, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx + ox, 0.42f, cz + oz, fw, 0.32f, fd, new Color(0.19f, 0.34f, 0.18f), cx, cz, rw, rd, maxX, maxZ);
        }

        private void FurnishMainRetailHall(
            ref int pCount, int canonicalCount, Basis bRot, Vector3 origin,
            float cx, float cz, float rw, float rd, float maxX, float maxZ)
        {
            var leftX = cx - rw * 0.27f; var rightX = cx + rw * 0.27f;
            var shelfW = MathF.Min(2.15f, rw * 0.35f);
            var rowZ1 = cz - rd * 0.20f; var rowZ2 = cz + rd * 0.04f;
            if (!HasPropNear(canonicalCount, leftX, rowZ1, 1.15f)) EmitOpenRetailGondola(ref pCount, bRot, origin, leftX, rowZ1, shelfW, 0, cx, cz, rw, rd, maxX, maxZ);
            if (!HasPropNear(canonicalCount, leftX, rowZ2, 1.15f)) EmitOpenRetailGondola(ref pCount, bRot, origin, leftX, rowZ2, shelfW, 1, cx, cz, rw, rd, maxX, maxZ);
            if (!HasPropNear(canonicalCount, rightX, rowZ1, 1.15f)) EmitOpenRetailGondola(ref pCount, bRot, origin, rightX, rowZ1, shelfW, 2, cx, cz, rw, rd, maxX, maxZ);
            if (!HasPropNear(canonicalCount, rightX, rowZ2, 1.15f)) EmitOpenRetailGondola(ref pCount, bRot, origin, rightX, rowZ2, shelfW, 3, cx, cz, rw, rd, maxX, maxZ);
            var backWallZ = cz - rd * 0.42f;
            if (!HasPropNear(canonicalCount, leftX, backWallZ, 0.95f)) EmitWallCooler(ref pCount, bRot, origin, leftX, backWallZ, MathF.Min(1.75f, rw * 0.30f), cx, cz, rw, rd, maxX, maxZ);
            if (!HasPropNear(canonicalCount, rightX, backWallZ, 0.95f)) EmitWallCooler(ref pCount, bRot, origin, rightX, backWallZ, MathF.Min(1.75f, rw * 0.30f), cx, cz, rw, rd, maxX, maxZ);
            var frontZ = cz + rd * 0.32f;
            if (!HasPropNear(canonicalCount, leftX, frontZ, 1.10f))
            {
                var tw = MathF.Min(1.38f, rw * 0.26f);
                EmitLeggedTable(ref pCount, bRot, origin, leftX, frontZ, tw, 0.74f, 0.80f, WoodWalnut, cx, cz, rw, rd, maxX, maxZ);
                EmitChair(ref pCount, bRot, origin, leftX - tw * 0.32f, frontZ - 0.56f, -1f, cx, cz, rw, rd, maxX, maxZ);
                EmitChair(ref pCount, bRot, origin, leftX + tw * 0.32f, frontZ - 0.56f, -1f, cx, cz, rw, rd, maxX, maxZ);
            }
            if (!HasPropNear(canonicalCount, rightX, frontZ, 1.25f)) EmitLShapedCheckoutCounter(ref pCount, bRot, origin, rightX, frontZ, MathF.Min(2.05f, rw * 0.35f), cx, cz, rw, rd, maxX, maxZ);
            if (!HasPropNear(pCount, cx, cz + rd * 0.16f, 0.95f)) EmitSalesFloorEndcapPallet(ref pCount, bRot, origin, cx, cz + rd * 0.16f, cx, cz, rw, rd, maxX, maxZ);
        }

        private void FurnishZone(
            ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd,
            float maxX, float maxZ, RoomFunction fn)
        {
            switch (fn)
            {
                case RoomFunction.Storage: FurnishStockroom(ref pCount, bRot, origin, cx, cz, rw, rd, maxX, maxZ); break;
                case RoomFunction.Restroom: FurnishRestroom(ref pCount, bRot, origin, cx, cz, rw, rd, maxX, maxZ); break;
                case RoomFunction.BedroomA:
                case RoomFunction.BedroomB: FurnishBedroom(ref pCount, bRot, origin, cx, cz, rw, rd, maxX, maxZ, fn == RoomFunction.BedroomB); break;
                case RoomFunction.Kitchen: FurnishKitchenDining(ref pCount, bRot, origin, cx, cz, rw, rd, maxX, maxZ); break;
                case RoomFunction.Study: FurnishStudyClinic(ref pCount, bRot, origin, cx, cz, rw, rd, maxX, maxZ); break;
                default: FurnishLivingLounge(ref pCount, bRot, origin, cx, cz, rw, rd, maxX, maxZ); break;
            }
        }

        private void FurnishStockroom(
            ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float maxX, float maxZ)
        {
            EmitOpenRetailGondola(ref pCount, bRot, origin, cx, cz - rd * 0.24f, MathF.Min(1.85f, rw * 0.62f), 2, cx, cz, rw, rd, maxX, maxZ);
            // Wood pallet + stacked cardboard & olive supply cartons.
            EmitPropBox(ref pCount, bRot, origin, cx - rw * 0.18f, 0f, cz + rd * 0.22f, 0.96f, 0.12f, 0.86f, WoodOak, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx - rw * 0.24f, 0.12f, cz + rd * 0.22f, 0.44f, 0.40f, 0.42f, CardboardTan, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx - rw * 0.04f, 0.12f, cz + rd * 0.24f, 0.42f, 0.34f, 0.38f, StockOlive, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx - rw * 0.22f, 0.52f, cz + rd * 0.22f, 0.36f, 0.30f, 0.36f, CardboardTan.Lightened(0.08f), cx, cz, rw, rd, maxX, maxZ);
        }

        private void FurnishRestroom(
            ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float maxX, float maxZ)
        {
            EmitPropBox(ref pCount, bRot, origin, cx - rw * 0.22f, 0f, cz - rd * 0.24f, 0.68f, 0.82f, 0.46f, CounterSlate, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx - rw * 0.22f, 0.82f, cz - rd * 0.24f, 0.54f, 0.06f, 0.36f, LinenWhite, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx + rw * 0.24f, 0f, cz + rd * 0.18f, 0.42f, 0.44f, 0.56f, LinenWhite, cx, cz, rw, rd, maxX, maxZ);
        }

        private void FurnishBedroom(
            ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd,
            float maxX, float maxZ, bool altPalette)
        {
            var bedW = MathF.Min(1.38f, rw * 0.50f); var bedD = MathF.Min(1.92f, rd * 0.62f);
            var bx = cx - rw * 0.12f; var bz = cz - rd * 0.10f;
            var blanket = altPalette ? new Color(0.28f, 0.42f, 0.34f) : DuvetNavy;
            EmitPropBox(ref pCount, bRot, origin, bx, 0f, bz, bedW, 0.34f, bedD, WoodWalnut, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, bx, 0.34f, bz - bedD * 0.46f, bedW, 0.58f, 0.09f, WoodWalnut, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, bx, 0.34f, bz, bedW * 0.94f, 0.16f, bedD * 0.92f, LinenWhite, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, bx, 0.46f, bz + bedD * 0.14f, bedW * 0.96f, 0.08f, bedD * 0.60f, blanket, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, bx - bedW * 0.22f, 0.50f, bz - bedD * 0.30f, bedW * 0.34f, 0.10f, 0.30f, LinenWhite, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, bx + bedW * 0.22f, 0.50f, bz - bedD * 0.30f, bedW * 0.34f, 0.10f, 0.30f, LinenWhite, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, bx + bedW * 0.72f, 0f, bz - bedD * 0.30f, 0.48f, 0.54f, 0.44f, WoodOak, cx, cz, rw, rd, maxX, maxZ);
        }

        private void FurnishLivingLounge(
            ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float maxX, float maxZ)
        {
            var sofaW = MathF.Min(2.10f, rw * 0.64f); var sz = cz - rd * 0.22f;
            EmitPropBox(ref pCount, bRot, origin, cx, 0f, sz, sofaW, 0.40f, 0.80f, SofaCharcoal, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx, 0.40f, sz - 0.30f, sofaW, 0.44f, 0.20f, SofaCharcoal.Darkened(0.14f), cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx - sofaW * 0.24f, 0.42f, sz - 0.14f, 0.36f, 0.24f, 0.14f, CushionLinen, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx + sofaW * 0.24f, 0.42f, sz - 0.14f, 0.36f, 0.24f, 0.14f, BoxClay, cx, cz, rw, rd, maxX, maxZ);
            EmitLeggedTable(ref pCount, bRot, origin, cx, cz + 0.18f, MathF.Min(1.16f, rw * 0.42f), 0.42f, 0.64f, WoodWalnut, cx, cz, rw, rd, maxX, maxZ);
        }

        private void FurnishKitchenDining(
            ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float maxX, float maxZ)
        {
            var backZ = cz - rd * 0.32f; var cntW = MathF.Min(2.05f, rw * 0.60f);
            EmitPropBox(ref pCount, bRot, origin, cx - rw * 0.08f, 0f, backZ, cntW, 0.86f, 0.58f, WoodOak, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx - rw * 0.08f, 0.86f, backZ, cntW + 0.04f, 0.06f, 0.62f, CounterSlate, cx, cz, rw, rd, maxX, maxZ);
            var tz = cz + rd * 0.16f; var tw = MathF.Min(1.42f, rw * 0.48f);
            EmitLeggedTable(ref pCount, bRot, origin, cx, tz, tw, 0.74f, 0.86f, WoodWalnut, cx, cz, rw, rd, maxX, maxZ);
            EmitChair(ref pCount, bRot, origin, cx - tw * 0.32f, tz - 0.58f, -1f, cx, cz, rw, rd, maxX, maxZ);
            EmitChair(ref pCount, bRot, origin, cx + tw * 0.32f, tz + 0.58f, 1f, cx, cz, rw, rd, maxX, maxZ);
        }

        private void FurnishStudyClinic(
            ref int pCount, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd, float maxX, float maxZ)
        {
            var deskW = MathF.Min(1.44f, rw * 0.54f);
            EmitLeggedTable(ref pCount, bRot, origin, cx, cz - rd * 0.16f, deskW, 0.74f, 0.68f, WoodOak, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, cx, 0.74f, cz - rd * 0.22f, 0.52f, 0.36f, 0.06f, ScreenDark, cx, cz, rw, rd, maxX, maxZ);
            EmitChair(ref pCount, bRot, origin, cx, cz + rd * 0.18f, 1f, cx, cz, rw, rd, maxX, maxZ);
            var bkX = cx - rw * 0.32f; var bkZ = cz + rd * 0.18f; var bkD = MathF.Min(1.15f, rd * 0.42f);
            EmitPropBox(ref pCount, bRot, origin, bkX, 0f, bkZ, 0.40f, 1.18f, bkD, WoodWalnut, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, bkX + 0.04f, 0.42f, bkZ, 0.36f, 0.04f, bkD - 0.08f, WoodOak, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, bkX + 0.04f, 0.80f, bkZ, 0.36f, 0.04f, bkD - 0.08f, WoodOak, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, bkX + 0.05f, 0.46f, bkZ - bkD * 0.20f, 0.26f, 0.24f, bkD * 0.26f, StockCrimsonBox, cx, cz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, bkX + 0.05f, 0.84f, bkZ + bkD * 0.16f, 0.26f, 0.22f, bkD * 0.28f, StockCobaltBox, cx, cz, rw, rd, maxX, maxZ);
        }

        private void EmitLeggedTable(
            ref int pCount, Basis bRot, Vector3 origin, float tx, float tz, float tw, float th, float td, Color topCol,
            float rCx, float rCz, float rw, float rd, float maxX, float maxZ)
        {
            EmitPropBox(ref pCount, bRot, origin, tx, th - 0.095f, tz, tw + 0.03f, 0.030f, td + 0.03f, WoodEspresso, rCx, rCz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, tx, th - 0.065f, tz, tw, 0.065f, td, topCol, rCx, rCz, rw, rd, maxX, maxZ);
            var lx = tw * 0.44f; var lz = td * 0.42f; var lh = th - 0.07f;
            for (var sx = -1; sx <= 1; sx += 2)
                for (var sz = -1; sz <= 1; sz += 2)
                    EmitPropBox(ref pCount, bRot, origin, tx + sx * lx, 0f, tz + sz * lz, 0.07f, lh, 0.07f, MetalDark, rCx, rCz, rw, rd, maxX, maxZ);
        }

        private void EmitChair(
            ref int pCount, Basis bRot, Vector3 origin, float x, float z, float backSignZ,
            float rCx, float rCz, float rw, float rd, float maxX, float maxZ)
        {
            EmitPropBox(ref pCount, bRot, origin, x, 0f, z, 0.42f, 0.44f, 0.42f, SofaCharcoal, rCx, rCz, rw, rd, maxX, maxZ);
            EmitPropBox(ref pCount, bRot, origin, x, 0.44f, z + backSignZ * 0.17f, 0.42f, 0.40f, 0.08f, WoodWalnut, rCx, rCz, rw, rd, maxX, maxZ);
        }

        private void EmitPropBox(
            ref int pCount, Basis bRot, Vector3 origin, float lx, float baseY, float lz,
            float sx, float sy, float sz, Color col,
            float rCx, float rCz, float rw, float rd, float maxX, float maxZ)
        {
            if (pCount >= MaxRenderedProps) return;
            GetInteriorPropBounds(maxX, maxZ, KitPropWallInsetM, out var bMinX, out var bMaxX, out var bMinZ, out var bMaxZ);
            var rMinX = MathF.Max(rCx - rw * 0.5f + 0.28f, bMinX); var rMaxX = MathF.Min(rCx + rw * 0.5f - 0.28f, bMaxX);
            var rMinZ = MathF.Max(rCz - rd * 0.5f + 0.28f, bMinZ); var rMaxZ = MathF.Min(rCz + rd * 0.5f - 0.28f, bMaxZ);
            var x = lx; var z = lz;
            if (!TryFitPropInsideFloor(ref x, ref z, sx * 0.5f, sz * 0.5f, rCx, rCz, rMinX, rMaxX, rMinZ, rMaxZ, 0.90f)) return;
            var worldPos = origin + bRot * new Vector3(x, GetPropFloorBaseY() + baseY + sy * 0.5f, z);
            _propMesh.SetInstanceTransform(pCount, new Transform3D(bRot * Basis.FromScale(new Vector3(sx, sy, sz)), worldPos));
            _propMesh.SetInstanceColor(pCount, col.SrgbToLinear());
            RecordPlacedFootprint(x, z);
            pCount++;
        }

        private bool HasPropNear(int count, float x, float z, float radiusM)
        {
            var rSq = radiusM * radiusM;
            for (var i = 0; i < count; i++)
                if ((_placedPropLocalXZ[i].X - x) * (_placedPropLocalXZ[i].X - x) + (_placedPropLocalXZ[i].Y - z) * (_placedPropLocalXZ[i].Y - z) <= rSq) return true;
            return false;
        }

        private int CountExistingProps(int currentCount, float cx, float cz, float rw, float rd)
        {
            var hw = rw * 0.5f; var hd = rd * 0.5f; var hits = 0;
            for (var i = 0; i < currentCount; i++)
                if (MathF.Abs(_placedPropLocalXZ[i].X - cx) <= hw && MathF.Abs(_placedPropLocalXZ[i].Y - cz) <= hd) hits++;
            return hits;
        }

        private static bool IsUpperFloorRoom(string roomId) =>
            roomId != null && (roomId.StartsWith("l1", StringComparison.OrdinalIgnoreCase) || roomId.StartsWith("l2", StringComparison.OrdinalIgnoreCase));

        private static RoomFunction ClassifyRoomFunction(string roomId, float rw, float rd, string archetype, int index, bool isShop)
        {
            var k = (roomId ?? "").ToLowerInvariant();
            var aspect = MathF.Max(rw, rd) / MathF.Max(0.5f, MathF.Min(rw, rd));
            if (k.Contains("corr") || k.Contains("hall") || k.Contains("stair") || (aspect >= 2.7f && MathF.Min(rw, rd) < 2.4f)) return RoomFunction.Corridor;
            if (k.Contains("bath") || k.Contains("rest") || k.Contains("wc") || k.Contains("util") || (rw < 2.6f && rd < 2.6f)) return RoomFunction.Restroom;
            if (k.Contains("store") || k.Contains("stock") || k.Contains("back") || k.Contains("ware")) return RoomFunction.Storage;
            if (k.Contains("office") || k.Contains("study") || k.Contains("exam") || k.Contains("consult")) return RoomFunction.Study;
            if (k.Contains("kitch") || k.Contains("din") || k.Contains("break")) return RoomFunction.Kitchen;
            if (k.Contains("bed") || k.Contains("ward") || k.Contains("sleep")) return (index & 1) == 0 ? RoomFunction.BedroomA : RoomFunction.BedroomB;
            if (k.Contains("living") || k.Contains("lounge") || k.Contains("wait") || k.Contains("shop")) return RoomFunction.Living;
            if (isShop) return (index % 4) switch { 0 => RoomFunction.Storage, 1 => RoomFunction.Study, 2 => RoomFunction.Restroom, _ => RoomFunction.Study };
            return (index % 5) switch { 0 => RoomFunction.BedroomA, 1 => RoomFunction.Study, 2 => RoomFunction.Kitchen, 3 => RoomFunction.BedroomB, _ => RoomFunction.Living };
        }

        private static (Color Floor, Color Carpet) PickRoomFloorColors(RoomFunction fn) => fn switch
        {
            RoomFunction.Study => (new Color(0.45f, 0.34f, 0.22f), OfficeCarpetBlue),
            RoomFunction.Living => (new Color(0.36f, 0.26f, 0.18f), new Color(0.34f, 0.15f, 0.14f)),
            RoomFunction.BedroomA => (new Color(0.31f, 0.24f, 0.17f), new Color(0.18f, 0.23f, 0.30f)),
            RoomFunction.BedroomB => (new Color(0.34f, 0.27f, 0.20f), new Color(0.20f, 0.27f, 0.22f)),
            RoomFunction.Kitchen => (new Color(0.38f, 0.39f, 0.37f), Colors.Transparent),
            _ => (StorageConcrete, Colors.Transparent)
        };
    }
}
