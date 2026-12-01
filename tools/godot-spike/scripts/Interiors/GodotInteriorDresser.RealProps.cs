// GodotInteriorDresser.RealProps.cs — Milestone G26: Batched real game-ready .glb prop emission
// for both canonical interior-prop-bindings.json placements and supplemental Floor-0 rooms
// (supermarket gondolas, coolers, checkout counter/POS, stockroom racks/crates, office desks,
// chairs, monitors, restrooms, bedrooms, living rooms, kitchens) with graceful BoxMesh fallback.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private static readonly string[] RetailShelfKeys =
            { "shop_shelf_grocery", "shop_shelf_assorted", "shop_shelf_bagged", "shop_shelf_beverages" };

        private readonly GodotInteriorPropLibrary _propLibrary = new();
        private readonly HashSet<ulong> _contrastTunedPropBatches = new();
        private static readonly Color RetailFrameSlate = new(0.29f, 0.314f, 0.345f); // #4A5058 mid-dark slate metal
        private static readonly Color RetailWarmTimber = new(0.46f, 0.33f, 0.21f);
        private static readonly Color RetailTexturedFrameTint = new(0.42f, 0.45f, 0.49f);
        private static readonly Color RetailTexturedShelfTint = new(0.56f, 0.52f, 0.47f);
        private int _placedFootprintCount;
        private int _realPropsMatched;
        private int _fallbackBoxProps;

        public int RealPropsMatchedCount => _realPropsMatched;
        public int RealPropsGlbTypes => _propLibrary.LastFlushedGlbTypes;
        public int AvailableRealPropGlbs => _propLibrary.AvailableGlbCount;

        private void InitializeRealPropLibrary() =>
            _propLibrary.Initialize(_interiorsRoot, _paths?.InteriorPropsDir);

        private void ClearRealPropsVisible() => _propLibrary.ClearVisible();

        private void LogCatalogRealPropStatus()
        {
            var matchedDefs = _propLibrary.CountMatchedCatalogDefs(_loader?.Props);
            var totalDefs = _loader?.Props?.Count ?? 0;
            GD.Print($"[Interiors] RealPropsCatalog={matchedDefs}/{totalDefs} GlbAvailable={_propLibrary.AvailableGlbCount}");
        }

        private void RecordPlacedFootprint(float lx, float lz)
        {
            if (_placedFootprintCount < _placedPropLocalXZ.Length)
                _placedPropLocalXZ[_placedFootprintCount++] = new Vector2(lx, lz);
        }

        private int UploadActiveRealAndFallbackProps(
            Vector3 groundOrigin, Basis invRot, Basis bRot, float w, float d, float maxX, float maxZ,
            IReadOnlyDictionary<string, InteriorRectXZ[]> rects, Vector2 centerXZ, string archetype)
        {
            _placedFootprintCount = 0;
            _realPropsMatched = 0;
            _fallbackBoxProps = 0;
            _propLibrary.BeginBatch();

            var pCount = 0;
            var floorBaseWorldY = groundOrigin.Y + GetPropFloorBaseY();
            for (var i = 0; i < _activeProps.Count && pCount < MaxRenderedProps - 8; i++)
            {
                var p = _activeProps[i];
                if (p.FloorLevel > _forcedMaxFloor) continue;
                var local = invRot * (p.WorldPosition - groundOrigin);
                var halfSpan = MathF.Max(p.EffectiveSize.X, p.EffectiveSize.Z) * 0.45f;
                if (MathF.Abs(local.X) + halfSpan > maxX || MathF.Abs(local.Z) + halfSpan > maxZ) continue;

                var relAboveFloor = MathF.Max(0f, p.LocalPosition.Y - 0.12f);
                var worldPos = new Vector3(p.WorldPosition.X, floorBaseWorldY + relAboveFloor, p.WorldPosition.Z);
                var targetSize = new Vector3(
                    p.EffectiveSize.X,
                    MathF.Min(p.EffectiveSize.Y, p.Role == "shelf" ? 1.56f : 1.85f),
                    p.EffectiveSize.Z);

                if (_propLibrary.TryEnqueueProp(p.PropId, worldPos, p.WorldBasis, targetSize, p.PropYawOffsetDeg))
                {
                    RecordPlacedFootprint(local.X, local.Z);
                    var keyLower = $"{p.PropKey} {p.Role}".ToLowerInvariant();
                    if (keyLower.Contains("shelf") || keyLower.Contains("gondola"))
                        EmitRealShelfStockDressings(ref pCount, p.WorldBasis, worldPos, targetSize, local, _shelfCategorySeq++);
                    else if (keyLower.Contains("counter") || keyLower.Contains("checkout"))
                        EmitCheckoutPosDetailOverlay(ref pCount, p.WorldBasis, worldPos, targetSize, local);
                    _realPropsMatched++;
                    continue;
                }

                EmitDetailedCanonicalProp(ref pCount, p, local);
                _fallbackBoxProps++;
            }

            EmitSupplementalRoomFurnishing(ref pCount, bRot, groundOrigin, w, d, maxX, maxZ, rects, centerXZ, archetype);
            EmitCutawayInteriorDoors(ref pCount, invRot, bRot, groundOrigin, w, d, rects, centerXZ);
            _propLibrary.FlushBatches(out var totalReal, out var glbTypes);
            EnsureRetailDisplayFixtureContrast();
            _realPropsMatched = totalReal;
            _propMesh.VisibleInstanceCount = pCount;

            GD.Print($"[Interiors] RealProps={totalReal}/{totalReal + _fallbackBoxProps} GlbTypes={glbTypes} FallbackBox={_fallbackBoxProps}");
            return _placedFootprintCount;
        }

        private void EnsureRetailDisplayFixtureContrast()
        {
            var container = _interiorsRoot?.GetNodeOrNull<Node3D>("InteriorRealProps");
            if (container == null) return;

            for (var i = 0; i < container.GetChildCount(); i++)
            {
                if (container.GetChild(i) is not MultiMeshInstance3D mmi || mmi.Multimesh?.Mesh is not ArrayMesh mesh)
                    continue;
                var id = mmi.GetInstanceId();
                if (!_contrastTunedPropBatches.Add(id)) continue;

                var lower = mmi.Name.ToString().ToLowerInvariant();
                if (!IsRetailDisplayFixtureBatch(lower)) continue;
                var isCoolerOrCounter = lower.Contains("cooler") || lower.Contains("freezer")
                    || lower.Contains("counter") || lower.Contains("stand") || lower.Contains("case");
                ApplyRetailDisplayContrastToMesh(mesh, isCoolerOrCounter);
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
                        sm.Metallic = isCoolerOrCounter ? 0.32f : 0.24f;
                        sm.Roughness = 0.56f;
                    }
                    continue;
                }

                if (lum > 0.65f)
                {
                    var tint = isCoolerOrCounter ? RetailTexturedFrameTint : RetailTexturedShelfTint;
                    sm.AlbedoColor = new Color(
                        sm.AlbedoColor.R * tint.R,
                        sm.AlbedoColor.G * tint.G,
                        sm.AlbedoColor.B * tint.B,
                        sm.AlbedoColor.A);
                }
                sm.Roughness = Math.Clamp(sm.Roughness, 0.52f, 0.86f);
            }
        }

        private bool TryEmitRealPropInRoom(
            string propKey, Basis bRot, Vector3 origin, float lx, float baseY, float lz,
            float localYawDeg, Vector3 maxSize, float rCx, float rCz, float rw, float rd, float maxX, float maxZ)
        {
            if (_propLibrary.AvailableGlbCount == 0 || _loader == null) return false;
            var def = _loader.TryGetPropDef(propKey);
            var propId = def != null ? def.PropId : propKey;
            if (!_propLibrary.HasPropGlb(propId)) return false;

            var tgt = def != null
                ? new Vector3(
                    MathF.Min(maxSize.X, def.EffectiveSize.X),
                    MathF.Min(maxSize.Y, def.EffectiveSize.Y),
                    MathF.Min(maxSize.Z, def.EffectiveSize.Z))
                : maxSize;
            var loX = MathF.Max(rCx - rw * 0.5f + 0.24f + tgt.X * 0.5f, -maxX + tgt.X * 0.5f);
            var hiX = MathF.Min(rCx + rw * 0.5f - 0.24f - tgt.X * 0.5f, maxX - tgt.X * 0.5f);
            var loZ = MathF.Max(rCz - rd * 0.5f + 0.24f + tgt.Z * 0.5f, -maxZ + tgt.Z * 0.5f);
            var hiZ = MathF.Min(rCz + rd * 0.5f - 0.24f - tgt.Z * 0.5f, maxZ - tgt.Z * 0.5f);
            if (loX > hiX || loZ > hiZ) return false;

            var x = Math.Clamp(lx, loX, hiX);
            var z = Math.Clamp(lz, loZ, hiZ);
            var worldPos = origin + bRot * new Vector3(x, GetPropFloorBaseY() + baseY, z);
            var basis = MathF.Abs(localYawDeg) > 0.01f
                ? bRot * Basis.FromEuler(new Vector3(0f, Mathf.DegToRad(localYawDeg), 0f))
                : bRot;
            var yawOff = def?.YawOffsetDeg ?? 0f;
            if (!_propLibrary.TryEnqueueProp(propId, worldPos, basis, tgt, yawOff)) return false;

            RecordPlacedFootprint(x, z);
            return true;
        }

        private bool TryFurnishRetailHallReal(
            ref int pCount, int canonicalCount, Basis bRot, Vector3 origin,
            float cx, float cz, float rw, float rd, float maxX, float maxZ)
        {
            if (_propLibrary.AvailableGlbCount == 0) return false;
            var leftX = cx - rw * 0.27f; var rightX = cx + rw * 0.27f;
            var shelfW = MathF.Min(2.05f, rw * 0.34f);
            var rowZ1 = cz - rd * 0.20f; var rowZ2 = cz + rd * 0.04f;
            var placed = 0;

            var slots = new[]
            {
                (leftX, rowZ1, 0), (leftX, rowZ2, 1), (rightX, rowZ1, 2), (rightX, rowZ2, 3)
            };
            for (var i = 0; i < slots.Length; i++)
            {
                var yaw = (i & 1) == 0 ? 0f : 180f;
                var sz = new Vector3(shelfW, 1.54f, 0.58f);
                if (!HasPropNear(canonicalCount, slots[i].Item1, slots[i].Item2, 1.15f)
                    && TryEmitRealPropInRoom(RetailShelfKeys[slots[i].Item3], bRot, origin,
                        slots[i].Item1, 0f, slots[i].Item2, yaw, sz, cx, cz, rw, rd, maxX, maxZ))
                {
                    var placedLocal = _placedFootprintCount > 0 ? _placedPropLocalXZ[_placedFootprintCount - 1] : new Vector2(slots[i].Item1, slots[i].Item2);
                    var wPos = origin + bRot * new Vector3(placedLocal.X, GetPropFloorBaseY(), placedLocal.Y);
                    var b = yaw > 1f ? bRot * Basis.FromEuler(new Vector3(0f, Mathf.Pi, 0f)) : bRot;
                    EmitRealShelfStockDressings(ref pCount, b, wPos, sz, new Vector3(placedLocal.X, 0f, placedLocal.Y), _shelfCategorySeq++);
                    placed++;
                }
            }

            var backZ = cz - rd * 0.42f;
            if (!HasPropNear(canonicalCount, leftX, backZ, 0.95f)
                && TryEmitRealPropInRoom("shop_multideck_cooler", bRot, origin, leftX, 0f, backZ, 0f,
                    new Vector3(MathF.Min(1.70f, rw * 0.30f), 1.64f, 0.72f), cx, cz, rw, rd, maxX, maxZ))
                placed++;
            if (!HasPropNear(canonicalCount, rightX, backZ, 0.95f)
                && TryEmitRealPropInRoom("shop_single_cooler", bRot, origin, rightX, 0f, backZ, 0f,
                    new Vector3(0.80f, 1.64f, 0.62f), cx, cz, rw, rd, maxX, maxZ))
                placed++;

            var frontZ = cz + rd * 0.32f;
            if (!HasPropNear(canonicalCount, leftX, frontZ, 1.10f)
                && TryEmitRealPropInRoom("shop_drinks_stand", bRot, origin, leftX, 0f, frontZ, 180f,
                    new Vector3(1.18f, 1.48f, 0.54f), cx, cz, rw, rd, maxX, maxZ))
                placed++;

            var counterSz = new Vector3(MathF.Min(1.85f, rw * 0.34f), 1.04f, 0.80f);
            if (!HasPropNear(canonicalCount, rightX, frontZ, 1.25f)
                && TryEmitRealPropInRoom("shop_counter", bRot, origin, rightX, 0f, frontZ, 180f,
                    counterSz, cx, cz, rw, rd, maxX, maxZ))
            {
                placed++;
                var cLocal = _placedFootprintCount > 0 ? _placedPropLocalXZ[_placedFootprintCount - 1] : new Vector2(rightX, frontZ);
                var cPos = origin + bRot * new Vector3(cLocal.X, GetPropFloorBaseY(), cLocal.Y);
                EmitCheckoutPosDetailOverlay(ref pCount, bRot * Basis.FromEuler(new Vector3(0f, Mathf.Pi, 0f)), cPos, counterSz, new Vector3(cLocal.X, 0f, cLocal.Y));
                TryEmitRealPropInRoom("cash_register", bRot, origin, rightX - 0.28f, 0.94f, frontZ, 180f,
                    new Vector3(0.68f, 0.42f, 0.52f), cx, cz, rw, rd, maxX, maxZ);
                TryEmitRealPropInRoom("pos_terminal", bRot, origin, rightX + 0.32f, 0.94f, frontZ, 180f,
                    new Vector3(0.42f, 0.52f, 0.36f), cx, cz, rw, rd, maxX, maxZ);
            }

            var endcapX = cx; var endcapZ = cz + rd * 0.16f;
            if (!HasPropNear(_placedFootprintCount, endcapX, endcapZ, 0.95f))
                TryEmitRealPropInRoom("storage_boxes", bRot, origin, endcapX, 0f, endcapZ, 12f,
                    new Vector3(0.92f, 0.74f, 0.72f), cx, cz, rw, rd, maxX, maxZ);

            return placed > 0;
        }

        private bool TryFurnishZoneReal(
            Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd,
            float maxX, float maxZ, RoomFunction fn)
        {
            if (_propLibrary.AvailableGlbCount == 0) return false;
            var ok = false;
            switch (fn)
            {
                case RoomFunction.Storage:
                    ok |= TryEmitRealPropInRoom("shop_shelf_bagged", bRot, origin, cx, 0f, cz - rd * 0.24f, 0f, new Vector3(MathF.Min(1.65f, rw * 0.56f), 1.54f, 0.56f), cx, cz, rw, rd, maxX, maxZ);
                    ok |= TryEmitRealPropInRoom("storage_boxes", bRot, origin, cx - rw * 0.18f, 0f, cz + rd * 0.20f, 8f, new Vector3(0.96f, 0.75f, 0.74f), cx, cz, rw, rd, maxX, maxZ);
                    return ok;
                case RoomFunction.Restroom:
                    ok |= TryEmitRealPropInRoom("washbasin", bRot, origin, cx - rw * 0.22f, 0.54f, cz - rd * 0.24f, 0f, new Vector3(0.74f, 0.36f, 0.50f), cx, cz, rw, rd, maxX, maxZ);
                    ok |= TryEmitRealPropInRoom("toilet", bRot, origin, cx + rw * 0.22f, 0f, cz + rd * 0.16f, 180f, new Vector3(0.42f, 0.78f, 0.62f), cx, cz, rw, rd, maxX, maxZ);
                    return ok;
                case RoomFunction.Study:
                    ok |= TryEmitRealPropInRoom("office_desk", bRot, origin, cx, 0f, cz - rd * 0.16f, 0f, new Vector3(MathF.Min(1.48f, rw * 0.56f), 0.80f, 0.74f), cx, cz, rw, rd, maxX, maxZ);
                    TryEmitRealPropInRoom("monitor", bRot, origin, cx, 0.76f, cz - rd * 0.22f, 0f, new Vector3(0.54f, 0.42f, 0.26f), cx, cz, rw, rd, maxX, maxZ);
                    ok |= TryEmitRealPropInRoom("office_chair", bRot, origin, cx, 0f, cz + rd * 0.22f, 180f, new Vector3(0.64f, 0.98f, 0.64f), cx, cz, rw, rd, maxX, maxZ);
                    TryEmitRealPropInRoom("bookcase", bRot, origin, cx - rw * 0.32f, 0f, cz + rd * 0.16f, 90f, new Vector3(1.05f, 1.50f, 0.42f), cx, cz, rw, rd, maxX, maxZ);
                    return ok;
                case RoomFunction.BedroomA:
                case RoomFunction.BedroomB:
                    ok |= TryEmitRealPropInRoom("bed_double", bRot, origin, cx - rw * 0.10f, 0f, cz - rd * 0.08f, 0f, new Vector3(MathF.Min(1.65f, rw * 0.54f), 0.95f, MathF.Min(2.05f, rd * 0.66f)), cx, cz, rw, rd, maxX, maxZ);
                    TryEmitRealPropInRoom("nightstand", bRot, origin, cx + rw * 0.34f, 0f, cz - rd * 0.28f, 0f, new Vector3(0.54f, 0.58f, 0.48f), cx, cz, rw, rd, maxX, maxZ);
                    return ok;
                case RoomFunction.Kitchen:
                    ok |= TryEmitRealPropInRoom("kitchen_counter", bRot, origin, cx - rw * 0.08f, 0f, cz - rd * 0.32f, 0f, new Vector3(MathF.Min(2.05f, rw * 0.60f), 0.94f, 0.64f), cx, cz, rw, rd, maxX, maxZ);
                    ok |= TryEmitRealPropInRoom("dining_table", bRot, origin, cx, 0f, cz + rd * 0.16f, 0f, new Vector3(MathF.Min(1.50f, rw * 0.50f), 0.80f, 0.92f), cx, cz, rw, rd, maxX, maxZ);
                    TryEmitRealPropInRoom("dining_chair", bRot, origin, cx - 0.42f, 0f, cz + rd * 0.16f - 0.62f, 0f, new Vector3(0.52f, 0.88f, 0.52f), cx, cz, rw, rd, maxX, maxZ);
                    TryEmitRealPropInRoom("dining_chair", bRot, origin, cx + 0.42f, 0f, cz + rd * 0.16f + 0.62f, 180f, new Vector3(0.52f, 0.88f, 0.52f), cx, cz, rw, rd, maxX, maxZ);
                    return ok;
                default:
                    ok |= TryEmitRealPropInRoom("sofa_3seat", bRot, origin, cx, 0f, cz - rd * 0.22f, 0f, new Vector3(MathF.Min(2.15f, rw * 0.64f), 0.88f, 0.90f), cx, cz, rw, rd, maxX, maxZ);
                    ok |= TryEmitRealPropInRoom("coffee_table", bRot, origin, cx, 0f, cz + 0.22f, 0f, new Vector3(MathF.Min(1.18f, rw * 0.42f), 0.46f, 0.66f), cx, cz, rw, rd, maxX, maxZ);
                    return ok;
            }
        }
    }
}
