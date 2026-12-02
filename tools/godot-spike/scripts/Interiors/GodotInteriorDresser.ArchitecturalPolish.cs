// GodotInteriorDresser.ArchitecturalPolish.cs — Lane A16 diorama polish for 04-interior-cutaway:
// (1) Vibrant grounded retail gondola stock (cereal boxes, beverage packs, canned rows, fresh produce crates),
// (2) Detailed checkout POS terminal/conveyor/scanner/bagging ledge & ribbed entrance welcome mat,
// (3) Interior wall perimeter baseboards & distinct room floor trim (warm oak office, slate restroom,
//     terracotta-oak storage border, corridor runner) — strictly kit-clamped (>=0.08m inside walls),
//     zero extra draw calls, CastShadow=Off, inline .SrgbToLinear().

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private static readonly Color StockCrimsonBox = new(0.68f, 0.21f, 0.18f);
        private static readonly Color StockAmberBox = new(0.76f, 0.54f, 0.19f);
        private static readonly Color StockCobaltBox = new(0.20f, 0.38f, 0.58f);
        private static readonly Color StockEmeraldPack = new(0.20f, 0.48f, 0.29f);
        private static readonly Color StockCreamPack = new(0.76f, 0.71f, 0.60f);
        private static readonly Color ProduceAppleRed = new(0.66f, 0.18f, 0.15f);
        private static readonly Color ProduceLeafGreen = new(0.24f, 0.49f, 0.21f);
        private static readonly Color ProduceCitrusGold = new(0.80f, 0.53f, 0.14f);
        private static readonly Color PosScreenTeal = new(0.24f, 0.58f, 0.52f);
        private static readonly Color StorageTerracottaTrim = new(0.46f, 0.29f, 0.20f);
        private static readonly Color CorridorRunnerCharcoal = new(0.22f, 0.24f, 0.28f);
        private static readonly Color CorridorTrimBrass = new(0.50f, 0.40f, 0.25f);
        private static readonly Color RestroomMatSlate = new(0.22f, 0.30f, 0.35f);
        private static readonly Color OfficeLampAmber = new(0.88f, 0.68f, 0.32f);

        private void EmitRoomPerimeterBaseboards(
            ref int cursor, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd,
            float floorY, float limX, float limZ)
        {
            const float bh = 0.11f;
            const float bt = 0.036f;
            var by = floorY + bh * 0.5f;
            var hw = rw * 0.5f - 0.04f;
            var hd = rd * 0.5f - 0.04f;
            if (hw < 0.35f || hd < 0.35f) return;

            EmitClampedFloorSlab(ref cursor, bRot, origin, cx, by, cz - hd, rw - 0.06f, bh, bt, BaseboardDark, limX, limZ);
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx, by, cz + hd, rw - 0.06f, bh, bt, BaseboardDark, limX, limZ);
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx - hw, by, cz, bt, bh, rd - 0.06f, BaseboardDark, limX, limZ);
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx + hw, by, cz, bt, bh, rd - 0.06f, BaseboardDark, limX, limZ);
        }

        private void EmitEntranceWelcomeMatDetail(
            ref int cursor, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd,
            float floorY, float limX, float limZ)
        {
            var matW = MathF.Min(1.78f, rw * 0.32f);
            var matZ = cz - rd * 0.42f;
            // Slate rubber bevel border + deep charcoal core + 3 crisp tread ribs.
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx, floorY + 0.017f, matZ, matW + 0.10f, 0.008f, 0.90f, SteelTrim.Darkened(0.32f), limX, limZ);
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx, floorY + 0.020f, matZ, matW, 0.009f, 0.80f, EntryMatCharcoal, limX, limZ);
            for (var r = -1; r <= 1; r++)
                EmitClampedFloorSlab(ref cursor, bRot, origin, cx, floorY + 0.023f, matZ + r * 0.20f, matW - 0.18f, 0.005f, 0.07f, ConveyorRubber, limX, limZ);
            // Checkout anti-fatigue mat.
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx + rw * 0.25f, floorY + 0.018f, cz + rd * 0.36f, MathF.Min(1.64f, rw * 0.28f), 0.010f, 0.72f, ConveyorRubber, limX, limZ);
        }

        private void EmitCorridorRunnerDetail(
            ref int cursor, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd,
            float floorY, float limX, float limZ)
        {
            var alongX = rw >= rd;
            var runW = alongX ? rw * 0.86f : MathF.Min(rd * 0.42f, rw * 0.58f);
            var runD = alongX ? MathF.Min(rw * 0.42f, rd * 0.58f) : rd * 0.86f;
            if (runW < 0.35f || runD < 0.35f) return;
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx, floorY + 0.010f, cz, runW + 0.10f, 0.007f, runD + 0.10f, CorridorTrimBrass, limX, limZ);
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx, floorY + 0.013f, cz, runW, 0.007f, runD, CorridorRunnerCharcoal, limX, limZ);
        }

        private void EmitStorageTrimDetail(
            ref int cursor, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd,
            float floorY, float limX, float limZ)
        {
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx, floorY + 0.007f, cz, rw * 0.94f, 0.008f, rd * 0.94f, StorageTerracottaTrim, limX, limZ);
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx, floorY + 0.010f, cz, rw * 0.82f, 0.009f, rd * 0.82f, StorageConcrete.Darkened(0.06f), limX, limZ);
        }

        private void EmitRestroomMatDetail(
            ref int cursor, Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd,
            float floorY, float limX, float limZ)
        {
            var mw = MathF.Min(0.86f, rw * 0.42f);
            var md = MathF.Min(0.56f, rd * 0.28f);
            EmitClampedFloorSlab(ref cursor, bRot, origin, cx - rw * 0.16f, floorY + 0.014f, cz - rd * 0.14f, mw, 0.008f, md, RestroomMatSlate, limX, limZ);
        }

        private void EmitRealShelfStockDressings(
            ref int pCount, Basis basis, Vector3 worldPos, Vector3 targetSize, Vector3 local, int stockSeq)
        {
            if (pCount >= MaxRenderedProps - 24) return;
            var usableW = MathF.Min(targetSize.X * 0.78f, 1.68f);
            var usableD = MathF.Min(targetSize.Z * 0.62f, 0.44f);
            if (usableW < 0.42f || targetSize.Y < 0.85f) return;

            var yMid = targetSize.Y * 0.56f;
            var yTop = targetSize.Y * 0.84f;
            var flip = (stockSeq & 1) == 0 ? 1f : -1f;
            var zOff = usableD * 0.18f * flip;

            // Vibrant packaged cereal & snack boxes on upper bay.
            Color[] boxCols = { StockCrimsonBox, StockAmberBox, StockCobaltBox, StockCreamPack, StockEmeraldPack };
            var cols = Math.Clamp((int)(usableW / 0.26f), 2, 5);
            var span = usableW / cols;
            for (var i = 0; i < cols; i++)
            {
                var bx = -usableW * 0.5f + (i + 0.5f) * span;
                var col = boxCols[(stockSeq + i) % boxCols.Length];
                var bh = 0.17f + ((i + stockSeq) % 3) * 0.03f;
                EmitOrientedSubBox(ref pCount, basis, worldPos,
                    new Vector3(bx, yTop + bh * 0.5f, zOff),
                    new Vector3(MathF.Min(0.16f, span * 0.76f), bh, MathF.Min(0.12f, usableD * 0.48f)), col, local);
            }

            // Mid bay: beverage 6-packs + canned ration tray (high visual readability at isometric angle).
            var leftX = -usableW * 0.24f * flip;
            var rightX = usableW * 0.24f * flip;
            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(leftX, yMid + 0.035f, -zOff), new Vector3(0.30f, 0.07f, 0.16f), KraftWarm, local);
            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(leftX - 0.08f, yMid + 0.11f, -zOff), new Vector3(0.07f, 0.15f, 0.07f), StockEmeraldPack, local);
            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(leftX, yMid + 0.11f, -zOff), new Vector3(0.07f, 0.15f, 0.07f), StockCrimsonBox, local);
            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(leftX + 0.08f, yMid + 0.11f, -zOff), new Vector3(0.07f, 0.15f, 0.07f), StockAmberBox, local);

            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(rightX, yMid + 0.03f, zOff), new Vector3(0.28f, 0.06f, 0.16f), KraftDark, local);
            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(rightX - 0.07f, yMid + 0.10f, zOff), new Vector3(0.08f, 0.12f, 0.08f), TinSilver, local);
            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(rightX + 0.05f, yMid + 0.10f, zOff), new Vector3(0.08f, 0.12f, 0.08f), StockCobaltBox, local);
        }

        private void EmitCheckoutPosDetailOverlay(
            ref int pCount, Basis basis, Vector3 worldPos, Vector3 targetSize, Vector3 local)
        {
            if (pCount >= MaxRenderedProps - 12) return;
            var sx = MathF.Min(targetSize.X, 2.0f);
            var sy = MathF.Min(targetSize.Y, 1.04f);
            var sz = MathF.Min(targetSize.Z, 0.85f);
            if (sx < 0.70f || sz < 0.40f) return;

            // Conveyor belt rubber strip + chrome scanner window.
            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(sx * 0.16f, sy + 0.012f, 0.02f), new Vector3(sx * 0.44f, 0.022f, sz * 0.50f), ConveyorRubber, local);
            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(-sx * 0.06f, sy + 0.015f, 0.02f), new Vector3(0.16f, 0.020f, 0.18f), TinSilver, local);
            // Angled POS terminal body + soft emerald screen readout.
            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(-sx * 0.25f, sy + 0.11f, -sz * 0.14f), new Vector3(0.26f, 0.20f, 0.22f), GondolaSteel, local);
            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(-sx * 0.25f, sy + 0.24f, -sz * 0.18f), new Vector3(0.24f, 0.16f, 0.036f), ScreenDark, local);
            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(-sx * 0.25f, sy + 0.24f, -sz * 0.158f), new Vector3(0.19f, 0.11f, 0.012f), PosScreenTeal, local);
            // Bagging ledge + 2 standing kraft grocery bags.
            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(sx * 0.40f, sy * 0.80f, 0f), new Vector3(0.28f, 0.045f, sz * 0.78f), SteelTrim, local);
            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(sx * 0.38f, sy + 0.11f, -0.08f), new Vector3(0.16f, 0.21f, 0.12f), KraftWarm, local);
            EmitOrientedSubBox(ref pCount, basis, worldPos, new Vector3(sx * 0.34f, sy + 0.10f, 0.10f), new Vector3(0.15f, 0.19f, 0.11f), KraftPale, local);
        }

        private void EmitRetailProduceAndEndcapCrates(
            ref int pCount, int existingCount, Basis bRot, Vector3 origin,
            float cx, float cz, float rw, float rd, float maxX, float maxZ)
        {
            if (pCount >= MaxRenderedProps - 24) return;
            var crateSpots = new (float X, float Z, Color ProduceA, Color ProduceB)[]
            {
                (cx - rw * 0.04f, cz - rd * 0.28f, ProduceAppleRed, ProduceLeafGreen),
                (cx - rw * 0.34f, cz + rd * 0.18f, ProduceCitrusGold, ProduceLeafGreen)
            };

            for (var i = 0; i < crateSpots.Length; i++)
            {
                var sp = crateSpots[i];
                if (HasPropNear(existingCount, sp.X, sp.Z, 0.85f)) continue;
                // Slatted oak crate base + two produce bins brimming with vibrant fruit/veg.
                EmitPropBox(ref pCount, bRot, origin, sp.X, 0f, sp.Z, 0.86f, 0.36f, 0.56f, WoodOak, cx, cz, rw, rd, maxX, maxZ);
                EmitPropBox(ref pCount, bRot, origin, sp.X - 0.19f, 0.34f, sp.Z, 0.36f, 0.12f, 0.42f, sp.ProduceA, cx, cz, rw, rd, maxX, maxZ);
                EmitPropBox(ref pCount, bRot, origin, sp.X + 0.19f, 0.34f, sp.Z, 0.36f, 0.12f, 0.42f, sp.ProduceB, cx, cz, rw, rd, maxX, maxZ);
                EmitPropBox(ref pCount, bRot, origin, sp.X, 0.24f, sp.Z + 0.28f, 0.88f, 0.05f, 0.03f, PriceRailSlate, cx, cz, rw, rd, maxX, maxZ);
            }
        }

        private void EmitBackOfficeAccentDetails(
            ref int pCount, int existingCount, Basis bRot, Vector3 origin,
            float cx, float cz, float rw, float rd, float maxX, float maxZ)
        {
            if (pCount >= MaxRenderedProps - 12 || rw < 2.2f || rd < 2.0f) return;
            var cabX = cx + rw * 0.34f;
            var cabZ = cz - rd * 0.28f;
            if (!HasPropNear(existingCount, cabX, cabZ, 0.72f))
            {
                // Side oak credenza / filing cabinet + paper folders + warm brass desk lamp.
                EmitPropBox(ref pCount, bRot, origin, cabX, 0f, cabZ, 0.56f, 0.78f, 0.46f, WoodWalnut, cx, cz, rw, rd, maxX, maxZ);
                EmitPropBox(ref pCount, bRot, origin, cabX, 0.78f, cabZ, 0.60f, 0.04f, 0.50f, WoodOak, cx, cz, rw, rd, maxX, maxZ);
                EmitPropBox(ref pCount, bRot, origin, cabX - 0.12f, 0.82f, cabZ, 0.22f, 0.07f, 0.26f, StockCreamPack, cx, cz, rw, rd, maxX, maxZ);
                EmitPropBox(ref pCount, bRot, origin, cabX + 0.14f, 0.82f, cabZ - 0.04f, 0.12f, 0.24f, 0.12f, OfficeLampAmber, cx, cz, rw, rd, maxX, maxZ);
            }
        }

        // ---- W11-A1: Human-scale residential cutaway walls (<= 1.65 m), NPC wall-clip guard, idle GLB warmup & O(1) material polish ----
        private const float ResidentialCutawayWallMaxM = 1.65f;
        private const float ResidentialCutawayStripAboveM = 1.78f;
        private static readonly Color WorktableWarmOak = new(0.62f, 0.54f, 0.44f);
        private static readonly Color WorktableEspressoRim = new(0.24f, 0.21f, 0.18f);

        private readonly HashSet<ulong> _loweredCutawayMeshIds = new();
        private readonly HashSet<ulong> _contrastTunedPropBatches = new();
        private readonly HashSet<ulong> _workSurfaceTunedIds = new();
        private int _lastContrastChildCount, _lastWorkSurfaceChildCount;

        private void RegisterAllWarmupPropIds()
        {
            if (_loader == null) return;
            var ids = new List<string>(64);
            foreach (var kv in _loader.Props)
                if (!string.IsNullOrWhiteSpace(kv.Value?.PropId)) ids.Add(kv.Value.PropId);
            foreach (var key in RetailShelfKeys) ids.Add(_loader.ResolvePropId(key));
            _propLibrary.RegisterWarmupPropIds(ids);
        }

        private void StepIdleCutawayWarmup()
        {
            _indoorNpcs.StepFrame();
            if (ActiveCutawayBuildingIndex >= 0 || !_indoorNpcs.IsWarmupComplete || Engine.GetProcessFrames() < 10) return;
            _propLibrary.WarmupOneBatch();
        }

        private void LowerResidentialCutawayWalls(MeshInstance3D cut, Vector3 groundOrigin, float floorRelY)
        {
            if (!_activeBuildingIsResidential || _forcedMaxFloor > 0 || cut == null || cut.IsQueuedForDeletion()) return;
            if (cut.Mesh is not ArrayMesh srcMesh || !_loweredCutawayMeshIds.Add(srcMesh.GetInstanceId())) return;
            var xf = cut.GlobalTransform;
            var isId = xf == Transform3D.Identity;
            var invXf = isId ? Transform3D.Identity : xf.AffineInverse();
            float floorWorldY = groundOrigin.Y + floorRelY, cutWorldY = floorWorldY + ResidentialCutawayWallMaxM, stripAboveY = floorWorldY + ResidentialCutawayStripAboveM;
            if (!NeedsCutawayWallClamp(srcMesh, xf, isId, cutWorldY)) return;

            var lowered = new ArrayMesh();
            for (var s = 0; s < srcMesh.GetSurfaceCount(); s++)
            {
                if (srcMesh.SurfaceGetPrimitiveType(s) != Mesh.PrimitiveType.Triangles) continue;
                var arr = srcMesh.SurfaceGetArrays(s);
                if (!TryClampCutawaySurface(arr, xf, invXf, isId, cutWorldY, stripAboveY)) continue;
                lowered.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arr);
                var mat = srcMesh.SurfaceGetMaterial(s);
                if (mat != null) lowered.SurfaceSetMaterial(lowered.GetSurfaceCount() - 1, mat);
            }
            if (lowered.GetSurfaceCount() > 0) { cut.Mesh = lowered; _loweredCutawayMeshIds.Add(lowered.GetInstanceId()); }
        }

        private static bool NeedsCutawayWallClamp(ArrayMesh mesh, Transform3D xf, bool isId, float cutWorldY)
        {
            for (var s = 0; s < mesh.GetSurfaceCount(); s++)
            {
                if (mesh.SurfaceGetPrimitiveType(s) != Mesh.PrimitiveType.Triangles) continue;
                var arr = mesh.SurfaceGetArrays(s);
                if (arr == null || arr.Count <= (int)Mesh.ArrayType.Vertex) continue;
                var verts = arr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                if (verts == null) continue;
                for (var v = 0; v < verts.Length; v++)
                    if ((isId ? verts[v].Y : (xf * verts[v]).Y) > cutWorldY + 0.03f) return true;
            }
            return false;
        }

        private static bool TryClampCutawaySurface(
            Godot.Collections.Array arr, Transform3D xf, Transform3D invXf, bool isId, float cutWorldY, float stripAboveY)
        {
            if (arr == null || arr.Count <= (int)Mesh.ArrayType.Vertex) return false;
            var verts = arr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            if (verts == null || verts.Length < 3) return false;
            var origY = new float[verts.Length];
            for (var v = 0; v < verts.Length; v++)
            {
                var wp = isId ? verts[v] : xf * verts[v];
                origY[v] = wp.Y;
                if (wp.Y > cutWorldY) { wp.Y = cutWorldY; verts[v] = isId ? wp : invXf * wp; }
            }
            arr[(int)Mesh.ArrayType.Vertex] = verts;

            var idx = arr.Count > (int)Mesh.ArrayType.Index ? arr[(int)Mesh.ArrayType.Index].AsInt32Array() : null;
            var hasIdx = idx != null && idx.Length >= 3;
            var triCount = hasIdx ? idx.Length / 3 : verts.Length / 3;
            var kept = new List<int>(triCount * 3);
            var dropped = 0;
            for (var t = 0; t < triCount; t++)
            {
                int i0 = hasIdx ? idx[t * 3] : t * 3, i1 = hasIdx ? idx[t * 3 + 1] : t * 3 + 1, i2 = hasIdx ? idx[t * 3 + 2] : t * 3 + 2;
                if ((uint)i0 >= (uint)verts.Length || (uint)i1 >= (uint)verts.Length || (uint)i2 >= (uint)verts.Length) continue;
                if (MathF.Min(origY[i0], MathF.Min(origY[i1], origY[i2])) > stripAboveY) { dropped++; continue; }
                kept.Add(i0); kept.Add(i1); kept.Add(i2);
            }
            if (kept.Count < 3) return false;
            if (dropped > 0) arr[(int)Mesh.ArrayType.Index] = kept.ToArray();
            return true;
        }

        private void ClampActiveSocketsInsideFloor(Vector3 groundOrigin, Basis invRot, Basis bRot, float w, float d)
        {
            if (_activeSockets.Count == 0) return;
            float maxX = w * 0.5f - 0.36f, maxZ = d * 0.5f - 0.36f;
            float wallPad = _activeBuildingIsResidential ? 0.65f : 0.45f;
            GetInteriorPropBounds(maxX, maxZ, wallPad, out var bMinX, out var bMaxX, out var bMinZ, out var bMaxZ);
            if (bMinX >= bMaxX || bMinZ >= bMaxZ) return;
            float midX = (bMinX + bMaxX) * 0.5f, midZ = (bMinZ + bMaxZ) * 0.5f;
            var floorWorldY = groundOrigin.Y + GetPropFloorBaseY();

            for (var i = 0; i < _activeSockets.Count; i++)
            {
                var sock = _activeSockets[i];
                if (sock == null || sock.FloorLevel > _forcedMaxFloor) continue;
                var loc = invRot * (sock.WorldPosition - groundOrigin);
                float lx = Math.Clamp(loc.X, bMinX, bMaxX), lz = Math.Clamp(loc.Z, bMinZ, bMaxZ);
                if (_kitFloorTris.Count > 0 && !IsFootprintInsideKitFloor(lx, lz, 0.22f, 0.22f))
                    TryFitPropInsideFloor(ref lx, ref lz, 0.22f, 0.22f, midX, midZ, bMinX, bMaxX, bMinZ, bMaxZ, 2.5f);
                if (_activeBuildingIsResidential && sock.SocketType != GodotInteriorSocketType.Sit_WatchTV && sock.SocketType != GodotInteriorSocketType.Sit_Eat && sock.SocketType != GodotInteriorSocketType.Sit_DeskWork)
                {
                    var clear = ResolveClearOccupantLocalXZ(new Vector3(lx, 0f, lz), _placedFootprintCount, MathF.Max(MathF.Abs(bMinX), MathF.Abs(bMaxX)) + 0.65f, MathF.Max(MathF.Abs(bMinZ), MathF.Abs(bMaxZ)) + 0.65f);
                    lx = Math.Clamp(clear.X, bMinX, bMaxX); lz = Math.Clamp(clear.Z, bMinZ, bMaxZ);
                }
                sock.WorldPosition = new Vector3(groundOrigin.X, floorWorldY, groundOrigin.Z) + bRot * new Vector3(lx, 0f, lz);
            }
        }

        private void CalibrateOverbrightWorkSurfaceProps()
        {
            var container = _interiorsRoot?.GetNodeOrNull<Node3D>("InteriorRealProps");
            if (container == null) return;
            var childCount = container.GetChildCount();
            if (childCount == _lastWorkSurfaceChildCount) return;
            _lastWorkSurfaceChildCount = childCount;
            for (var i = 0; i < childCount; i++)
            {
                if (container.GetChild(i) is not MultiMeshInstance3D mmi || mmi.Multimesh?.Mesh is not ArrayMesh mesh) continue;
                if (!_workSurfaceTunedIds.Add(mmi.GetInstanceId())) continue;
                for (var s = 0; s < mesh.GetSurfaceCount(); s++)
                {
                    if (mesh.SurfaceGetMaterial(s) is not StandardMaterial3D sm) continue;
                    var lum = sm.AlbedoColor.Luminance;
                    if (sm.AlbedoTexture == null)
                    {
                        if (lum <= 0.56f) continue;
                        sm.AlbedoColor = (s & 1) == 0 ? WorktableWarmOak : WorktableEspressoRim;
                        sm.Roughness = Math.Clamp(sm.Roughness, 0.74f, 0.90f); sm.Metallic = MathF.Min(sm.Metallic, 0.14f); sm.EmissionEnabled = false;
                        continue;
                    }
                    if (lum > 0.68f)
                    {
                        sm.AlbedoColor = new Color(sm.AlbedoColor.R * WorktableWarmOak.R, sm.AlbedoColor.G * WorktableWarmOak.G, sm.AlbedoColor.B * WorktableWarmOak.B, sm.AlbedoColor.A);
                        sm.Roughness = Math.Clamp(sm.Roughness, 0.72f, 0.88f); sm.Metallic = MathF.Min(sm.Metallic, 0.15f);
                    }
                }
            }
        }

        private void EnsureRetailDisplayFixtureContrast()
        {
            var container = _interiorsRoot?.GetNodeOrNull<Node3D>("InteriorRealProps");
            if (container == null) return;
            var childCount = container.GetChildCount();
            if (childCount == _lastContrastChildCount) return;
            _lastContrastChildCount = childCount;
            for (var i = 0; i < childCount; i++)
            {
                if (container.GetChild(i) is not MultiMeshInstance3D mmi || mmi.Multimesh?.Mesh is not ArrayMesh mesh) continue;
                if (!_contrastTunedPropBatches.Add(mmi.GetInstanceId())) continue;
                var lower = mmi.Name.ToString().ToLowerInvariant();
                if (!IsRetailDisplayFixtureBatch(lower)) continue;
                ApplyRetailDisplayContrastToMesh(mesh, lower.Contains("cooler") || lower.Contains("freezer") || lower.Contains("counter") || lower.Contains("stand") || lower.Contains("case"));
            }
        }

        private static bool IsRetailDisplayFixtureBatch(string lowerName) =>
            lowerName.Contains("shelf") || lowerName.Contains("gondola") || lowerName.Contains("rack")
            || lowerName.Contains("display") || lowerName.Contains("cooler") || lowerName.Contains("freezer")
            || lowerName.Contains("counter") || lowerName.Contains("stand") || lowerName.Contains("shop_")
            || lowerName.Contains("grocery") || lowerName.Contains("drinks") || lowerName.Contains("beverage");

        private static void ApplyRetailDisplayContrastToMesh(ArrayMesh mesh, bool isCoolerOrCounter)
        {
            for (var s = 0; s < mesh.GetSurfaceCount(); s++)
            {
                if (mesh.SurfaceGetMaterial(s) is not StandardMaterial3D sm) continue;
                var lum = sm.AlbedoColor.Luminance;
                if (sm.AlbedoTexture == null)
                {
                    if (lum > 0.36f)
                    {
                        sm.AlbedoColor = (!isCoolerOrCounter && (s & 1) == 1) ? RetailWarmTimber : RetailFrameSlate;
                        sm.Metallic = isCoolerOrCounter ? 0.32f : 0.24f; sm.Roughness = 0.56f;
                    }
                    continue;
                }
                if (lum > 0.65f)
                {
                    var tint = isCoolerOrCounter ? RetailTexturedFrameTint : RetailTexturedShelfTint;
                    sm.AlbedoColor = new Color(sm.AlbedoColor.R * tint.R, sm.AlbedoColor.G * tint.G, sm.AlbedoColor.B * tint.B, sm.AlbedoColor.A);
                }
                sm.Roughness = Math.Clamp(sm.Roughness, 0.52f, 0.86f);
            }
        }

        private bool VerifyCutawayWallClampSelfTest()
        {
            var mesh = new ArrayMesh();
            var verts = new Vector3[]
            {
                new(0, 0, 0), new(2, 0, 0), new(2, 2.4f, 0),       // tall wall -> must clamp to 1.65m
                new(0, 2.1f, 0), new(1, 2.1f, 0), new(1, 2.3f, 1)  // stray lintel > 1.78m -> must strip
            };
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = verts;
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            var arr = mesh.SurfaceGetArrays(0);
            if (!TryClampCutawaySurface(arr, Transform3D.Identity, Transform3D.Identity, true, ResidentialCutawayWallMaxM, ResidentialCutawayStripAboveM)) return false;
            var outVerts = arr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var outIdx = arr[(int)Mesh.ArrayType.Index].AsInt32Array();
            if (outIdx == null || outIdx.Length != 3) return false;
            var maxY = MathF.Max(outVerts[outIdx[0]].Y, MathF.Max(outVerts[outIdx[1]].Y, outVerts[outIdx[2]].Y));
            return maxY <= ResidentialCutawayWallMaxM + 0.005f;
        }

        private void HideBaselineShellForCutaway(int idx)
        {
            if (_world == null || _world.LoadedKitCount > 0 || idx < 0 || _scene?.Buildings == null || idx >= _scene.Buildings.Count) return;
            RestoreBaselineShellIfHidden();
            var root = _interiorsRoot?.GetParent();
            var walls = root?.GetNodeOrNull<MultiMeshInstance3D>("CityBuildingWalls")?.Multimesh;
            var roofs = root?.GetNodeOrNull<MultiMeshInstance3D>("CityBuildingRoofs")?.Multimesh;
            if (walls == null || roofs == null) return;
            var b = _scene.Buildings[idx]; var mmIdx = FindBaselineMultiMeshIndex(walls, b.X, b.Z);
            if (mmIdx < 0 || mmIdx >= roofs.InstanceCount) return;
            _savedWallXform = walls.GetInstanceTransform(mmIdx); _savedRoofXform = roofs.GetInstanceTransform(mmIdx);
            var collapsed = new Transform3D(Basis.FromScale(Vector3.Zero), _savedWallXform.Origin);
            walls.SetInstanceTransform(mmIdx, collapsed); roofs.SetInstanceTransform(mmIdx, collapsed);
            _hiddenBaselineIdx = mmIdx;
        }

        private static int FindBaselineMultiMeshIndex(MultiMesh mm, float bx, float bz)
        {
            var best = -1; var bestD2 = 4.0f;
            for (var i = 0; i < mm.InstanceCount; i++)
            {
                var o = mm.GetInstanceTransform(i).Origin;
                var d2 = (o.X - bx) * (o.X - bx) + (o.Z - bz) * (o.Z - bz);
                if (d2 < bestD2) { bestD2 = d2; best = i; }
            }
            return best;
        }

        private void RestoreBaselineShellIfHidden()
        {
            if (_hiddenBaselineIdx < 0) return;
            var root = _interiorsRoot?.GetParent();
            var walls = root?.GetNodeOrNull<MultiMeshInstance3D>("CityBuildingWalls")?.Multimesh;
            var roofs = root?.GetNodeOrNull<MultiMeshInstance3D>("CityBuildingRoofs")?.Multimesh;
            if (walls != null && _hiddenBaselineIdx < walls.InstanceCount) walls.SetInstanceTransform(_hiddenBaselineIdx, _savedWallXform);
            if (roofs != null && _hiddenBaselineIdx < roofs.InstanceCount) roofs.SetInstanceTransform(_hiddenBaselineIdx, _savedRoofXform);
            _hiddenBaselineIdx = -1;
        }
    }
}
