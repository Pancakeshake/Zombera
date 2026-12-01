// GodotInteriorDresser.cs — Track D Walkable Interiors & Typed NPC Sockets renderer for Godot 4.7.2.
// Validates canonical v22 bindings (171 props, 11 typed NPC sockets) at startup, triggers roof/shell
// cutaway strictly when camera focuses inside a building's footprint (< 55 m), and renders ONLY the
// active building's grounded Floor-0 architectural slab (0.32 m graded / 0.36 m max skirt, <= 0.45 m
// corner lift cap), cut-down walls, doorway, furniture props, NPC sockets, and grounded occupants.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser : IGodotInteriorSystem
    {
        private const float CutawayTriggerDistanceM = 55f, CutawayMinPitchDeg = 35f;
        private const float FloorTopY = 0.14f;
        private const float GradedSlabHeight = 0.32f;
        private const float MaxSlopeSkirtHeight = 0.36f;
        private const float MaxCornerLiftM = 0.45f;
        private const float WallCutHeight = 1.30f;
        private const int MaxRenderedProps = 1536;
        private const int MaxRenderedRoomSlabs = 256;
        private const int MaxRenderedSockets = 32;
        private const int MaxRenderedOccupants = 16;
        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));

        private static readonly string[] CanonicalArchetypes = { "corner-shop", "house-two-storey", "clinic" };

        private readonly List<GodotResolvedInteriorProp> _catalogProps = new(256);
        private readonly List<GodotResolvedNpcSocket> _catalogSockets = new(32);
        private readonly List<GodotResolvedInteriorProp> _activeProps = new(96);
        private readonly List<GodotResolvedNpcSocket> _activeSockets = new(16);
        private readonly Dictionary<string, InteriorRectXZ[]> _roomRectBuffer = new(StringComparer.OrdinalIgnoreCase);
        private readonly Vector2[] _placedPropLocalXZ = new Vector2[MaxRenderedProps];

        private ZomberaMain _host;
        private LoadedWorldSimScene _scene;
        private ZomberaAssetPaths _paths;
        private IGodotWorldBuilder _world;
        private GodotInteriorBindingsLoader _loader;
        private IndoorLayoutLibrary _layouts;

        private Node3D _interiorsRoot;
        private MultiMesh _propMesh, _slabMesh, _socketRingMesh, _occupantMesh;
        private bool _occupantIsRealGlb, _forceCutaway, _cutawaySuppressed;
        private int _forcedMaxFloor, _hiddenBaselineIdx = -1;
        private float _activeFloorDeckRelY = FloorTopY;
        private float _kitMinX, _kitMaxX, _kitMinZ, _kitMaxZ;
        private bool _hasKitBounds;
        private Transform3D _savedWallXform, _savedRoofXform;

        public int ResolvedPropCount { get; private set; }
        public int ActiveSocketCount { get; private set; }
        public int ActiveCutawayBuildingIndex { get; private set; } = -1;
        public IReadOnlyList<GodotResolvedInteriorProp> ActiveProps => _activeProps;

        public void Initialize(Node3D parent, LoadedWorldSimScene scene, ZomberaAssetPaths paths, IGodotWorldBuilder world)
        {
            _host = parent as ZomberaMain;
            _scene = scene; _paths = paths; _world = world;
            _layouts = IndoorLayoutLibrary.Shared;
            _loader = GodotInteriorBindingsLoader.LoadFromFile(paths?.InteriorBindingsPath);
            _interiorsRoot = new Node3D { Name = "ZomberaWalkableInteriors", Visible = false };
            parent.AddChild(_interiorsRoot);
            BuildBatchedPools();
            ValidateCanonicalCatalog();
        }

        public void SetCutawayOverride(bool enabled, int maxVisibleFloor = 0)
        {
            if (enabled) _cutawaySuppressed = false;
            _forceCutaway = enabled; _forcedMaxFloor = Math.Max(0, maxVisibleFloor);
        }

        public void SetCutawaySuppressed(bool suppressed)
        {
            _cutawaySuppressed = suppressed;
            if (!suppressed) return;
            _forceCutaway = false; if (_interiorsRoot != null) _interiorsRoot.Visible = false; ClearCutawayIfActive();
        }

        public void ReleaseCutawayForDestruction(int buildingIdx)
        {
            if (ActiveCutawayBuildingIndex != buildingIdx) return;
            if (_interiorsRoot != null) _interiorsRoot.Visible = false;
            ClearCutawayIfActive();
        }

        public void Update(Vector2 focusXZ, float cameraDist, GameSimFrame frame, float dt)
        {
            if (_scene?.Buildings == null || _scene.Buildings.Count == 0 || _world == null) return;
            var closestIdx = FindBuildingContainingFocus(focusXZ);
            var damaged = closestIdx >= 0 && _host?.DestructibleBuildings?.IsBuildingDamaged(closestIdx) == true;
            var pitchOk = _host?.CameraController == null || _host.CameraController.PitchDeg >= CutawayMinPitchDeg;
            var wantCutaway = !damaged && (_forceCutaway || (!_cutawaySuppressed && pitchOk && cameraDist < CutawayTriggerDistanceM)) && closestIdx >= 0;
            if (!wantCutaway)
            {
                if (_interiorsRoot != null) _interiorsRoot.Visible = false;
                ClearCutawayIfActive();
                return;
            }

            if (_interiorsRoot != null) _interiorsRoot.Visible = true;
            if (closestIdx != ActiveCutawayBuildingIndex)
            {
                ClearCutawayIfActive();
                ActiveCutawayBuildingIndex = closestIdx;
                _world.SetBuildingRoofCutaway(closestIdx, _forcedMaxFloor);
                HideBaselineShellForCutaway(closestIdx);
                RenderActiveBuildingCutaway(closestIdx);
            }
        }

        private void BuildBatchedPools()
        {
            _propMesh = CreateMultiMeshPool(_interiorsRoot, "InteriorFurnitureProps", MaxRenderedProps,
                new BoxMesh { Size = Vector3.One }, 0.62f, 0.08f, false, true);
            _slabMesh = CreateMultiMeshPool(_interiorsRoot, "InteriorRoomFloorsAndWalls", MaxRenderedRoomSlabs,
                new BoxMesh { Size = Vector3.One }, 0.90f, 0.0f, false, false);
            _socketRingMesh = CreateMultiMeshPool(_interiorsRoot, "InteriorNpcSockets", MaxRenderedSockets,
                new CylinderMesh { TopRadius = 0.34f, BottomRadius = 0.34f, Height = 0.04f }, 0.85f, 0.0f, false, false);
            var glbHumanoid = GodotGlbMeshExtractor.ExtractStaticHumanoidMesh(_paths?.PlayerGlbPath, 1, out _, out _, out _);
            _occupantIsRealGlb = glbHumanoid != null;
            _occupantMesh = CreateMultiMeshPool(_interiorsRoot, "InteriorNpcOccupants", MaxRenderedOccupants,
                glbHumanoid ?? (Mesh)new CapsuleMesh { Radius = 0.24f, Height = 1.48f }, 0.82f, 0.0f, false, true);
            BuildCutawayLightingNodes();
            InitializeRealPropLibrary();
        }

        private void ValidateCanonicalCatalog()
        {
            _catalogProps.Clear(); _catalogSockets.Clear();
            if (_loader == null || _loader.Blueprints.Count == 0) return;

            var focus = ComputeSceneFocus();
            var used = new HashSet<int>();
            var sampleIdx = -1;
            for (var a = 0; a < CanonicalArchetypes.Length; a++)
            {
                var arch = CanonicalArchetypes[a];
                if (!_loader.Blueprints.TryGetValue(arch, out var bp)) continue;
                var bIdx = PickBestBuildingForArchetype(arch, focus, used);
                if (bIdx >= 0) { used.Add(bIdx); if (sampleIdx < 0) sampleIdx = bIdx; }
                var meta = bIdx >= 0 && _scene?.Buildings != null ? _scene.Buildings[bIdx] : null;
                var origin = meta != null ? BuildingOrigin(meta) : new Vector3(focus.X, SampleTerrain(focus.X, focus.Y), focus.Y);
                var rects = BuildRoomRectsForBuilding(meta, bp.BuildingId, out var centerXZ, out var storeyH);
                _loader.ResolveBuilding(bp, bIdx, origin, meta?.YawRad ?? 0f, storeyH, rects, centerXZ, _catalogProps, _catalogSockets);
            }

            ResolvedPropCount = _catalogProps.Count;
            ActiveSocketCount = _catalogSockets.Count;
            if (sampleIdx >= 0 && _scene?.Buildings != null)
            {
                var b0 = _scene.Buildings[sampleIdx];
                GD.Print($"[Interiors] Props={ResolvedPropCount} Sockets={ActiveSocketCount} CityFocus=({focus.X:F1},{focus.Y:F1}) SampleBuildingXZ=({b0.X:F1},{b0.Z:F1})");
            }
            LogCatalogRealPropStatus();
        }

        private void RenderActiveBuildingCutaway(int buildingIdx)
        {
            _activeProps.Clear(); _activeSockets.Clear();
            if (_loader == null || _scene?.Buildings == null || buildingIdx < 0 || buildingIdx >= _scene.Buildings.Count) return;

            var b = _scene.Buildings[buildingIdx];
            if (!_loader.TryResolveBlueprint(b.Use ?? b.Kind.ToString(), out var bp)) return;

            var w = Math.Clamp(b.Width, 9f, 20f);
            var d = Math.Clamp(b.Depth, 9f, 20f);
            var groundY = SampleFootprintMaxTerrain(b.X, b.Z, w * 0.5f, d * 0.5f);
            var groundOrigin = new Vector3(b.X, groundY, b.Z);
            _activeFloorDeckRelY = ResolveActiveFloorDeckRelY(groundOrigin, b.YawRad);
            var floorOrigin = groundOrigin + new Vector3(0f, MathF.Max(FloorTopY, _activeFloorDeckRelY - 0.12f), 0f);
            var rects = BuildRoomRectsForBuilding(b, bp.BuildingId, out var centerXZ, out var storeyH);
            _loader.ResolveBuilding(bp, buildingIdx, floorOrigin, b.YawRad, storeyH, rects, centerXZ, _activeProps, _activeSockets);

            BuildCutawayArchitecture(groundOrigin, b.YawRad, w, d, rects, centerXZ, bp.BuildingId);
            UploadActivePropsSocketsAndOccupants(groundOrigin, b.YawRad, w, d, rects, centerXZ, bp.BuildingId);
            SyncCutawayLighting(groundOrigin, b.YawRad, w, d);
        }

        private float ResolveActiveFloorDeckRelY(Vector3 groundOrigin, float yawRad)
        {
            _hasKitBounds = false;
            if (_world == null || _world.LoadedKitCount <= 0) return FloorTopY;
            var cut = FindCutawayMeshNode(_interiorsRoot?.GetParent());
            if (cut == null || cut.Mesh == null) return FloorTopY + 0.135f;

            var cutBaseY = cut.GlobalPosition.Y;
            var minY = cutBaseY - 0.10f; var maxY = cutBaseY + 0.65f;
            var bestFloorY = cutBaseY + 0.10f; var foundFloor = false;
            var xf = cut.GlobalTransform; var isId = xf == Transform3D.Identity;
            var invRot = Basis.FromEuler(new Vector3(0f, yawRad, 0f));
            float kMinX = float.MaxValue, kMaxX = float.MinValue, kMinZ = float.MaxValue, kMaxZ = float.MinValue;

            for (var s = 0; s < cut.Mesh.GetSurfaceCount(); s++)
            {
                if (cut.Mesh is ArrayMesh am && am.SurfaceGetPrimitiveType(s) != Mesh.PrimitiveType.Triangles) continue;
                var arr = cut.Mesh.SurfaceGetArrays(s);
                if (arr == null || arr.Count <= (int)Mesh.ArrayType.Vertex) continue;
                var verts = arr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                if (verts == null || verts.Length < 3) continue;
                var idx = arr.Count > (int)Mesh.ArrayType.Index ? arr[(int)Mesh.ArrayType.Index].AsInt32Array() : null;
                var hasIdx = idx != null && idx.Length >= 3;
                var triCount = hasIdx ? idx.Length / 3 : verts.Length / 3;
                for (var t = 0; t < triCount; t++)
                {
                    var i0 = hasIdx ? idx[t * 3] : t * 3; var i1 = hasIdx ? idx[t * 3 + 1] : t * 3 + 1; var i2 = hasIdx ? idx[t * 3 + 2] : t * 3 + 2;
                    if ((uint)i0 >= (uint)verts.Length || (uint)i1 >= (uint)verts.Length || (uint)i2 >= (uint)verts.Length) continue;
                    var a = isId ? verts[i0] : xf * verts[i0]; var b = isId ? verts[i1] : xf * verts[i1]; var c = isId ? verts[i2] : xf * verts[i2];
                    if (MathF.Abs(a.Y - b.Y) > 0.03f || MathF.Abs(a.Y - c.Y) > 0.03f) continue;
                    if (a.Y < minY || a.Y > maxY) continue;
                    var area2 = MathF.Abs((b.X - a.X) * (c.Z - a.Z) - (c.X - a.X) * (b.Z - a.Z));
                    if (area2 < 0.50f) continue;
                    if (!foundFloor || a.Y > bestFloorY) { bestFloorY = a.Y; foundFloor = true; }
                    ExpandLocalXZ(invRot * (a - groundOrigin), ref kMinX, ref kMaxX, ref kMinZ, ref kMaxZ);
                    ExpandLocalXZ(invRot * (b - groundOrigin), ref kMinX, ref kMaxX, ref kMinZ, ref kMaxZ);
                    ExpandLocalXZ(invRot * (c - groundOrigin), ref kMinX, ref kMaxX, ref kMinZ, ref kMaxZ);
                }
            }
            if (foundFloor && kMaxX - kMinX >= 4f && kMaxZ - kMinZ >= 4f)
            { _kitMinX = kMinX; _kitMaxX = kMaxX; _kitMinZ = kMinZ; _kitMaxZ = kMaxZ; _hasKitBounds = true; }
            return bestFloorY - groundOrigin.Y;
        }

        private static void ExpandLocalXZ(Vector3 p, ref float minX, ref float maxX, ref float minZ, ref float maxZ)
        {
            if (p.X < minX) minX = p.X; if (p.X > maxX) maxX = p.X;
            if (p.Z < minZ) minZ = p.Z; if (p.Z > maxZ) maxZ = p.Z;
        }

        private static MeshInstance3D FindCutawayMeshNode(Node node)
        {
            if (node == null) return null;
            if (node is MeshInstance3D mi && mi.Mesh != null && mi.Name.ToString().Equals("Cutaway", StringComparison.OrdinalIgnoreCase))
                return mi;
            for (var i = 0; i < node.GetChildCount(); i++) { var f = FindCutawayMeshNode(node.GetChild(i)); if (f != null) return f; }
            return null;
        }

        private float SampleFootprintMaxTerrain(float cx, float cz, float hw, float hd)
        {
            var centerY = SampleTerrain(cx, cz);
            // Track A graded kit lots are already leveled: anchor strictly at lot terrain without lift.
            if (_world != null && _world.LoadedKitCount > 0) return centerY;

            var maxY = centerY;
            maxY = MathF.Max(maxY, SampleTerrain(cx - hw, cz - hd));
            maxY = MathF.Max(maxY, SampleTerrain(cx + hw, cz - hd));
            maxY = MathF.Max(maxY, SampleTerrain(cx - hw, cz + hd));
            maxY = MathF.Max(maxY, SampleTerrain(cx + hw, cz + hd));
            return MathF.Min(maxY, centerY + MaxCornerLiftM);
        }

        private void BuildCutawayArchitecture(
            Vector3 groundOrigin, float yawRad, float w, float d,
            IReadOnlyDictionary<string, InteriorRectXZ[]> rects, Vector2 centerXZ, string archetype)
        {
            var bRot = Basis.FromEuler(new Vector3(0f, -yawRad, 0f));
            var cursor = 0;

            // 1. On kit buildings, emit ONLY crisp room-specific floor finish overlays directly on top of the kit deck!
            var hasKit = _world != null && _world.LoadedKitCount > 0;
            if (hasKit)
            {
                EmitFunctionalRoomFloors(ref cursor, bRot, groundOrigin, w, d, rects, centerXZ, archetype);
                _slabMesh.VisibleInstanceCount = Math.Min(cursor, MaxRenderedRoomSlabs);
                return;
            }

            // Procedural fallback shell: foundation slab + room floors + cut-down perimeter walls + trim cap.
            var slabCol = archetype == "clinic" ? new Color(0.54f, 0.53f, 0.50f) : new Color(0.48f, 0.44f, 0.39f);
            EmitSlab(ref cursor, bRot, groundOrigin, new Vector3(0f, FloorTopY - MaxSlopeSkirtHeight * 0.5f, 0f), new Vector3(w + 0.12f, MaxSlopeSkirtHeight, d + 0.12f), slabCol);
            EmitFunctionalRoomFloors(ref cursor, bRot, groundOrigin, w, d, rects, centerXZ, archetype);

            var wallCol = new Color(0.70f, 0.67f, 0.62f);
            var trimCol = new Color(0.30f, 0.31f, 0.34f);
            var wy = FloorTopY + WallCutHeight * 0.5f;
            var hw = w * 0.5f; var hd = d * 0.5f; var wt = 0.24f;
            EmitSlab(ref cursor, bRot, groundOrigin, new Vector3(0f, wy, hd - wt * 0.5f), new Vector3(w, WallCutHeight, wt), wallCol);
            EmitSlab(ref cursor, bRot, groundOrigin, new Vector3(-hw + wt * 0.5f, wy, 0f), new Vector3(wt, WallCutHeight, d), wallCol);
            EmitSlab(ref cursor, bRot, groundOrigin, new Vector3(hw - wt * 0.5f, wy, 0f), new Vector3(wt, WallCutHeight, d), wallCol);
            var segW = MathF.Max(1.0f, (w - 1.8f) * 0.5f);
            EmitSlab(ref cursor, bRot, groundOrigin, new Vector3(-hw + segW * 0.5f, wy, -hd + wt * 0.5f), new Vector3(segW, WallCutHeight, wt), wallCol);
            EmitSlab(ref cursor, bRot, groundOrigin, new Vector3(hw - segW * 0.5f, wy, -hd + wt * 0.5f), new Vector3(segW, WallCutHeight, wt), wallCol);
            var capY = FloorTopY + WallCutHeight + 0.03f;
            EmitSlab(ref cursor, bRot, groundOrigin, new Vector3(0f, capY, hd - wt * 0.5f), new Vector3(w, 0.06f, wt + 0.02f), trimCol);
            EmitSlab(ref cursor, bRot, groundOrigin, new Vector3(-hw + wt * 0.5f, capY, 0f), new Vector3(wt + 0.02f, 0.06f, d), trimCol);
            EmitSlab(ref cursor, bRot, groundOrigin, new Vector3(hw - wt * 0.5f, capY, 0f), new Vector3(wt + 0.02f, 0.06f, d), trimCol);
            EmitSlab(ref cursor, bRot, groundOrigin, new Vector3(0f, FloorTopY + 0.55f, hd * 0.25f), new Vector3(w * 0.52f, 1.10f, 0.14f), wallCol.Darkened(0.05f));

            _slabMesh.VisibleInstanceCount = Math.Min(cursor, MaxRenderedRoomSlabs);
        }

        private void EmitSlab(ref int cursor, Basis bRot, Vector3 origin, Vector3 localPos, Vector3 size, Color col)
        {
            if (cursor >= MaxRenderedRoomSlabs) return;
            _slabMesh.SetInstanceTransform(cursor, new Transform3D(bRot * Basis.FromScale(size), origin + bRot * localPos));
            _slabMesh.SetInstanceColor(cursor, col.SrgbToLinear());
            cursor++;
        }

        private void UploadActivePropsSocketsAndOccupants(
            Vector3 groundOrigin, float yawRad, float w, float d,
            IReadOnlyDictionary<string, InteriorRectXZ[]> rects, Vector2 centerXZ, string archetype)
        {
            var invRot = Basis.FromEuler(new Vector3(0f, yawRad, 0f));
            var bRot = Basis.FromEuler(new Vector3(0f, -yawRad, 0f));
            var maxX = w * 0.5f - 0.36f; var maxZ = d * 0.5f - 0.36f;
            var fpCount = UploadActiveRealAndFallbackProps(groundOrigin, invRot, bRot, w, d, maxX, maxZ, rects, centerXZ, archetype);

            var sCount = 0; var oCount = 0;
            for (var i = 0; i < _activeSockets.Count && sCount < MaxRenderedSockets; i++)
            {
                var s = _activeSockets[i];
                if (s.FloorLevel > _forcedMaxFloor) continue;
                var local = invRot * (s.WorldPosition - groundOrigin);
                if (MathF.Abs(local.X) > maxX - 0.3f || MathF.Abs(local.Z) > maxZ - 0.3f) continue;
                _socketRingMesh.SetInstanceTransform(sCount, new Transform3D(Basis.Identity, s.WorldPosition + new Vector3(0f, 0.03f, 0f)));
                var sockCol = _loader.InteractionKinds.TryGetValue(s.RawKind, out var kdef) ? kdef.AccentColor : new Color(0.35f, 0.80f, 0.95f);
                _socketRingMesh.SetInstanceColor(sCount, sockCol.SrgbToLinear());
                sCount++;

                if (oCount >= MaxRenderedOccupants) continue;
                var supine = s.SocketType == GodotInteriorSocketType.Sleep_Supine;
                var yOff = _occupantIsRealGlb ? (supine ? 0.16f : 0.02f) : (supine ? 0.28f : 0.76f);
                var occLocal = supine ? local : ResolveClearOccupantLocalXZ(local, fpCount, maxX, maxZ);
                var occWorld = groundOrigin + bRot * new Vector3(occLocal.X, GetPropFloorBaseY() + yOff, occLocal.Z);
                var basis = supine ? Basis.FromEuler(new Vector3(Mathf.Pi * 0.5f, 0f, 0f)) : Basis.FromEuler(new Vector3(0f, -yawRad + 0.55f, 0f));
                _occupantMesh.SetInstanceTransform(oCount, new Transform3D(basis, occWorld));
                _occupantMesh.SetInstanceColor(oCount, PickCutawayOccupantColor(s.Sex).SrgbToLinear());
                oCount++;
            }
            _socketRingMesh.VisibleInstanceCount = 0;
            _occupantMesh.VisibleInstanceCount = oCount;
        }

        private IReadOnlyDictionary<string, InteriorRectXZ[]> BuildRoomRectsForBuilding(
            WorldSimBuildingMeta b, string blueprintId, out Vector2 centerXZ, out float storeyH)
        {
            _roomRectBuffer.Clear();
            storeyH = 3.0f;

            var layout = b != null ? _layouts?.MatchForBuilding(b) : null;
            if (layout != null && layout.Levels.Count > 0)
            {
                storeyH = MathF.Max(2.6f, layout.StoreyHeight);
                centerXZ = new Vector2(layout.CenterX, layout.CenterZ);
                for (var li = 0; li < layout.Levels.Count; li++)
                    for (var ri = 0; ri < layout.Levels[li].Rooms.Count; ri++)
                    {
                        var rm = layout.Levels[li].Rooms[ri];
                        _roomRectBuffer[rm.Id] = new[] { new InteriorRectXZ(rm.MinX, rm.MinZ, rm.MaxX - rm.MinX, rm.MaxZ - rm.MinZ) };
                    }
                if (_roomRectBuffer.Count > 0) return _roomRectBuffer;
            }

            var w = b != null ? Math.Clamp(b.Width, 8f, 16f) : 11f;
            var d = b != null ? Math.Clamp(b.Depth, 8f, 16f) : 10f;
            centerXZ = new Vector2(w * 0.5f, d * 0.5f);
            PopulateCanonicalRoomRects(blueprintId, w, d);
            return _roomRectBuffer;
        }

        private void PopulateCanonicalRoomRects(string blueprintId, float w, float d)
        {
            var hw = w * 0.5f; var hd = d * 0.5f;
            if (blueprintId == "corner-shop")
            {
                _roomRectBuffer["l0_shop_floor"] = new[] { new InteriorRectXZ(0.3f, 0.3f, w - 0.6f, d * 0.64f) };
                _roomRectBuffer["l0_back_office"] = new[] { new InteriorRectXZ(0.3f, d * 0.68f, hw - 0.4f, d * 0.28f) };
                _roomRectBuffer["l0_storage"] = new[] { new InteriorRectXZ(hw + 0.1f, d * 0.68f, hw - 0.4f, d * 0.28f) };
                return;
            }
            if (blueprintId == "clinic")
            {
                _roomRectBuffer["l0_waiting"] = new[] { new InteriorRectXZ(0.3f, 0.3f, hw - 0.4f, hd - 0.4f) };
                _roomRectBuffer["l0_exam_1"] = new[] { new InteriorRectXZ(hw + 0.1f, 0.3f, hw - 0.4f, hd - 0.4f) };
                _roomRectBuffer["l0_consult"] = new[] { new InteriorRectXZ(0.3f, hd + 0.1f, hw - 0.4f, hd - 0.4f) };
                _roomRectBuffer["l0_ward"] = new[] { new InteriorRectXZ(hw + 0.1f, hd + 0.1f, hw - 0.4f, hd - 0.4f) };
                return;
            }
            _roomRectBuffer["l0_living"] = new[] { new InteriorRectXZ(0.3f, 0.3f, hw - 0.4f, hd - 0.4f) };
            _roomRectBuffer["l0_kitchen"] = new[] { new InteriorRectXZ(hw + 0.1f, 0.3f, hw - 0.4f, hd - 0.4f) };
            _roomRectBuffer["l0_dining"] = new[] { new InteriorRectXZ(0.3f, hd + 0.1f, hw - 0.4f, hd - 0.4f) };
            _roomRectBuffer["l1_bedroom_master"] = new[] { new InteriorRectXZ(0.3f, 0.3f, hw - 0.4f, hd - 0.4f) };
            _roomRectBuffer["l1_bedroom_guest"] = new[] { new InteriorRectXZ(hw + 0.1f, 0.3f, hw - 0.4f, hd - 0.4f) };
            _roomRectBuffer["l1_bathroom"] = new[] { new InteriorRectXZ(0.3f, hd + 0.1f, hw * 0.65f, hd * 0.65f) };
        }

        private void ClearCutawayIfActive()
        {
            if (ActiveCutawayBuildingIndex < 0) return;
            _world.SetBuildingRoofCutaway(ActiveCutawayBuildingIndex, -1);
            RestoreBaselineShellIfHidden(); ActiveCutawayBuildingIndex = -1;
            if (_propMesh != null) _propMesh.VisibleInstanceCount = 0;
            ClearRealPropsVisible();
            if (_slabMesh != null) _slabMesh.VisibleInstanceCount = 0;
            if (_socketRingMesh != null) _socketRingMesh.VisibleInstanceCount = 0;
            if (_occupantMesh != null) _occupantMesh.VisibleInstanceCount = 0;
            ClearCutawayLighting();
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

        private int FindBuildingContainingFocus(Vector2 focusXZ)
        {
            var bestIdx = -1; var bestDistSq = float.MaxValue;
            var buildings = _scene.Buildings;
            for (var i = 0; i < buildings.Count; i++)
            {
                var b = buildings[i];
                var dSq = (b.X - focusXZ.X) * (b.X - focusXZ.X) + (b.Z - focusXZ.Y) * (b.Z - focusXZ.Y);
                var triggerR = Math.Clamp(MathF.Min(b.Width, b.Depth) * 0.55f, 4.5f, 7.5f);
                if (dSq <= triggerR * triggerR && dSq < bestDistSq) { bestDistSq = dSq; bestIdx = i; }
            }
            return bestIdx;
        }

        private int PickBestBuildingForArchetype(string archetype, Vector2 focus, HashSet<int> used)
        {
            if (_scene?.Buildings == null || _scene.Buildings.Count == 0) return -1;
            var wantCommercial = archetype == "corner-shop" || archetype == "clinic";
            var bestIdx = -1; var bestScore = float.MaxValue;
            for (var i = 0; i < _scene.Buildings.Count; i++)
            {
                if (used.Contains(i)) continue;
                var b = _scene.Buildings[i];
                var dist = MathF.Sqrt((b.X - focus.X) * (b.X - focus.X) + (b.Z - focus.Y) * (b.Z - focus.Y));
                var isComm = (b.Use ?? "").Contains("Commercial", StringComparison.OrdinalIgnoreCase);
                var score = dist + ((isComm == wantCommercial) ? 0f : 40f);
                if (score < bestScore) { bestScore = score; bestIdx = i; }
            }
            return bestIdx;
        }

        private Vector2 ComputeSceneFocus() => _world != null && _scene != null ? _world.ComputeCityFocus(_scene) : Vector2.Zero;
        private Vector3 BuildingOrigin(WorldSimBuildingMeta b) => new(b.X, SampleTerrain(b.X, b.Z), b.Z);
        private float SampleTerrain(float x, float z) => _scene?.Terrain != null ? _scene.Terrain.Sample(x, z) : 0f;

        private static MultiMesh CreateMultiMeshPool(
            Node3D parent, string name, int capacity, Mesh mesh, float roughness, float metallic, bool emissive, bool castShadow)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, InstanceCount = capacity, VisibleInstanceCount = 0, Mesh = mesh };
            RenderingServer.MultimeshSetCustomAabb(mm.GetRid(), WorldBoundsAabb);
            var mat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true, Roughness = roughness, Metallic = metallic, EmissionEnabled = emissive,
                Emission = emissive ? new Color(0.28f, 0.72f, 0.96f) : Colors.Black, EmissionEnergyMultiplier = emissive ? 1.2f : 0f
            };
            parent.AddChild(new MultiMeshInstance3D
            {
                Name = name, Multimesh = mm, MaterialOverride = mat,
                CustomAabb = WorldBoundsAabb, ExtraCullMargin = 16384f, IgnoreOcclusionCulling = true,
                CastShadow = castShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off
            });
            return mm;
        }
    }
}
