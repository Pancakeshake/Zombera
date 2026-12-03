// GodotInteriorDresser.RoomVisibility.cs — Per-room visibility / fog-of-sight occlusion (strict single-observer
// rule, open-door BFS flood-fill, opaque #0e1014 dark architectural room shrouds), indoor occupant visibility
// filtering, and zero-alloc reactive per-tick cutaway refresh.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private const int MaxShroudBoxes = 64;
        private static readonly Color ShroudCoreCol = new(0.055f, 0.063f, 0.078f); // #0e1014 opaque charcoal-slate
        private static readonly Color ShroudRimCol = new(0.095f, 0.110f, 0.138f);  // #181c23 subtle blueprint cap

        internal struct CutawayRoomInfo
        {
            public int Index;
            public string RoomId, Role;
            public float MinX, MaxX, MinZ, MaxZ;
            public bool IsVisible;
            public float CenterX => 0.5f * (MinX + MaxX);
            public float CenterZ => 0.5f * (MinZ + MaxZ);
            public float Width => MaxX - MinX;
            public float Depth => MaxZ - MinZ;
            public bool Contains(float x, float z, float pad = 0f) =>
                x >= MinX - pad && x <= MaxX + pad && z >= MinZ - pad && z <= MaxZ + pad;
        }

        internal struct CutawayInteriorWall
        {
            public BuildingWallSegmentBuilder.LocalWallLine Line;
            public int RoomA, RoomB, DoorIndex;
        }

        internal struct CutawayInteriorDoor
        {
            public int Index, RoomA, RoomB;
            public float LocalX, LocalZ, WidthM;
            public bool AlongX, IsOpen;
            public HouseDoorLeafAsset AuthoredLeaf;
            public float? LocalYaw, AuthoredBaseY;
            public float HeightM;
            public Vector3 WorldPos;
            public string Label;
        }

        private readonly List<CutawayRoomInfo> _activeRooms = new(16);
        private readonly List<CutawayInteriorWall> _activeInteriorWalls = new(24);
        private readonly List<CutawayInteriorDoor> _activeInteriorDoors = new(24);
        private readonly Dictionary<(int Building, int Storey), bool[]> _persistedInteriorDoors = new(32);
        private readonly List<GodotResolvedNpcSocket> _visibleSocketsBuf = new(16);
        private readonly List<SightBlockerSegment> _dresserSightBuf = new(96);
        private int[] _bfsQueue = Array.Empty<int>();
        private bool[] _lastRoomVisibility = Array.Empty<bool>();

        private MultiMesh _roomShroudMesh;
        private Vector3 _activeGroundOrigin;
        private float _activeYawRad, _activeW, _activeD, _activeStoreyH = 3.0f;
        private string _activeArchetype = "";
        private Vector2 _activeCenterXZ;
        private MeshInstance3D _activeCutNode;

        private uint _lastDoorStateMask;
        private int _lastObserverRoomIdx = -2;
        private bool _roomVisibilityDirty, _ignoreRoomVisibilityForAudit, _activeIsKitBuilding, _activeUsingKitDoors;

        public bool HasActiveCutawayFrame => ActiveCutawayBuildingIndex >= 0 && _activeRooms.Count > 0;
        public int ActiveRoomCount => _activeRooms.Count;
        public int ActiveInteriorDoorCount => _activeInteriorDoors.Count;
        public int ActiveVisibleRoomCount => CountVisibleRooms();
        public int ActiveHiddenRoomCount => _activeRooms.Count - CountVisibleRooms();

        private void BuildRoomShroudPool()
        {
            if (_interiorsRoot == null || _roomShroudMesh != null) return;
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = MaxShroudBoxes,
                VisibleInstanceCount = 0,
                Mesh = new BoxMesh { Size = Vector3.One }
            };
            RenderingServer.MultimeshSetCustomAabb(mm.GetRid(), WorldBoundsAabb);
            var mat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true,
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Roughness = 1.0f,
                Metallic = 0f
            };
            _interiorsRoot.AddChild(new MultiMeshInstance3D
            {
                Name = "InteriorRoomFogShrouds",
                Multimesh = mm,
                MaterialOverride = mat,
                CustomAabb = WorldBoundsAabb,
                ExtraCullMargin = 16384f,
                IgnoreOcclusionCulling = true,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
            _roomShroudMesh = mm;
        }

        private void ClearRoomVisibilityState()
        {
            _activeRooms.Clear(); _activeInteriorWalls.Clear(); _activeInteriorDoors.Clear();
            _activeCutNode = null; _authoredKitId = ""; _hasAuthoredPassages = false; _openRoomLinks.Clear(); Array.Clear(_lastRoomVisibility); _lastObserverRoomIdx = -2;
            _lastCutawayCamYawRad = float.NaN; _roomVisibilityDirty = false;
            _activeIsKitBuilding = false; _activeUsingKitDoors = false;
            if (_roomShroudMesh != null) _roomShroudMesh.VisibleInstanceCount = 0;
        }

        private void BuildActiveRoomGraph(
            int buildingIdx, Vector3 groundOrigin, float yawRad, float w, float d, float storeyH,
            IReadOnlyDictionary<string, InteriorRectXZ[]> rects, Vector2 centerXZ, string archetype, MeshInstance3D cut)
        {
            _activeGroundOrigin = groundOrigin; _activeYawRad = yawRad; _activeW = w; _activeD = d;
            _activeStoreyH = storeyH; _activeArchetype = archetype ?? ""; _activeCenterXZ = centerXZ; _activeCutNode = cut;
            _activeIsKitBuilding = cut != null; _activeUsingKitDoors = false;
            _activeRooms.Clear(); _activeInteriorWalls.Clear(); _activeInteriorDoors.Clear();

            ResolveEffectiveOrchRooms(w, d, archetype, rects, centerXZ, out var effRects, out var effCenter, out var roleMap, out _);
            float bMinX = _hasKitBounds ? _kitMinX : -w * 0.5f, bMaxX = _hasKitBounds ? _kitMaxX : w * 0.5f;
            float bMinZ = _hasKitBounds ? _kitMinZ : -d * 0.5f, bMaxZ = _hasKitBounds ? _kitMaxZ : d * 0.5f;
            var authored = ReferenceEquals(rects, _kitRoomRects);
            var minCellSize = authored ? 0.10f : 0.85f;
            var minClippedSize = MathF.Max(0.04f, minCellSize - 0.10f);
            foreach (var kv in effRects)
            {
                if (IsUpperFloorRoom(kv.Key) || kv.Value.Length == 0) continue;
                var r = kv.Value[0];
                if (r.Width < minCellSize || r.Depth < minCellSize) continue;
                float x0 = r.XMin - effCenter.X, x1 = r.XMax - effCenter.X, z0 = effCenter.Y - r.ZMax, z1 = effCenter.Y - r.ZMin;
                if (!authored)
                {
                    x0 = Math.Clamp(x0, bMinX, bMaxX); x1 = Math.Clamp(x1, bMinX, bMaxX);
                    z0 = Math.Clamp(z0, bMinZ, bMaxZ); z1 = Math.Clamp(z1, bMinZ, bMaxZ);
                }
                if (x1 - x0 < minClippedSize || z1 - z0 < minClippedSize) continue;
                _activeRooms.Add(new CutawayRoomInfo
                {
                    Index = _activeRooms.Count, RoomId = kv.Key, Role = ResolveRoomRole(kv.Key, roleMap),
                    MinX = x0, MaxX = x1, MinZ = z0, MaxZ = z1, IsVisible = true
                });
            }

            if (_bfsQueue.Length < _activeRooms.Count) Array.Resize(ref _bfsQueue, _activeRooms.Count);
            if (_lastRoomVisibility.Length < _activeRooms.Count) Array.Resize(ref _lastRoomVisibility, _activeRooms.Count);
            BuildPassageGraph();
            var bRot = Basis.FromEuler(new Vector3(0f, yawRad, 0f));
            if (cut != null)
            {
                var floorY = GetRoomFloorSurfaceY();
                if (ScanOrReuseKitInteriorDoors(buildingIdx, cut, bRot.Inverse(), groundOrigin, w, d, floorY))
                {
                    _activeUsingKitDoors = true;
                    PopulateActiveKitInteriorDoors(buildingIdx, groundOrigin, bRot, bMinX, bMaxX, bMinZ, bMaxZ, floorY);
                }
            }
            else ExtractActiveInteriorWallsAndDoors(buildingIdx, groundOrigin, bRot, bMinX, bMaxX, bMinZ, bMaxZ);
            RecomputeActiveRoomVisibility(_host?.LastFrame);
            SyncRoomFogShrouds();
        }

        private void ExtractActiveInteriorWallsAndDoors(
            int buildingIdx, Vector3 groundOrigin, Basis bRot, float bMinX, float bMaxX, float bMinZ, float bMaxZ)
        {
            var doorW = GodotResidentialLayoutScaler.ResolveInteriorDoorwayWidth(_activeBuildingIsResidential);
            var floorY = GetRoomFloorSurfaceY();
            _persistedInteriorDoors.TryGetValue((buildingIdx, ActiveStoreyIndex), out var savedOpen);
            for (var i = 0; i < _activeRooms.Count; i++)
                for (var j = i + 1; j < _activeRooms.Count; j++)
                    TryRegisterSharedRoomPartition(_activeRooms[i], _activeRooms[j], bMinX, bMaxX, bMinZ, bMaxZ, doorW, floorY, groundOrigin, bRot, savedOpen);
        }

        private void TryRegisterSharedRoomPartition(
            in CutawayRoomInfo a, in CutawayRoomInfo b, float bMinX, float bMaxX, float bMinZ, float bMaxZ,
            float doorW, float floorY, Vector3 groundOrigin, Basis bRot, bool[] savedOpen)
        {
            if (MathF.Abs(a.MaxX - b.MinX) <= 0.42f || MathF.Abs(b.MaxX - a.MinX) <= 0.42f)
            {
                var vx = MathF.Abs(a.MaxX - b.MinX) <= 0.42f ? 0.5f * (a.MaxX + b.MinX) : 0.5f * (b.MaxX + a.MinX);
                var ov0 = MathF.Max(MathF.Max(a.MinZ, b.MinZ), bMinZ + 0.16f);
                var ov1 = MathF.Min(MathF.Min(a.MaxZ, b.MaxZ), bMaxZ - 0.16f);
                if (ov1 - ov0 >= 1.25f && vx > bMinX + 0.35f && vx < bMaxX - 0.35f)
                    AddActiveInteriorPartition(a.Index, b.Index, new(vx, ov0, vx, ov1), false, doorW, floorY, groundOrigin, bRot, savedOpen);
            }
            if (MathF.Abs(a.MaxZ - b.MinZ) <= 0.42f || MathF.Abs(b.MaxZ - a.MinZ) <= 0.42f)
            {
                var hz = MathF.Abs(a.MaxZ - b.MinZ) <= 0.42f ? 0.5f * (a.MaxZ + b.MinZ) : 0.5f * (b.MaxZ + a.MinZ);
                var ov0 = MathF.Max(MathF.Max(a.MinX, b.MinX), bMinX + 0.16f);
                var ov1 = MathF.Min(MathF.Min(a.MaxX, b.MaxX), bMaxX - 0.16f);
                if (ov1 - ov0 >= 1.25f && hz > bMinZ + 0.35f && hz < bMaxZ - 0.35f)
                    AddActiveInteriorPartition(a.Index, b.Index, new(ov0, hz, ov1, hz), true, doorW, floorY, groundOrigin, bRot, savedOpen);
            }
        }

        private void AddActiveInteriorPartition(
            int roomA, int roomB, BuildingWallSegmentBuilder.LocalWallLine ln, bool alongX,
            float doorW, float floorY, Vector3 groundOrigin, Basis bRot, bool[] savedOpen)
        {
            for (var i = 0; i < _activeInteriorWalls.Count; i++)
            {
                var e = _activeInteriorWalls[i].Line;
                if (MathF.Abs(e.Ax - ln.Ax) < 0.22f && MathF.Abs(e.Az - ln.Az) < 0.22f
                    && MathF.Abs(e.Bx - ln.Bx) < 0.22f && MathF.Abs(e.Bz - ln.Bz) < 0.22f)
                    return;
            }
            var doorIdx = _activeInteriorDoors.Count;
            float dcx = 0.5f * (ln.Ax + ln.Bx), dcz = 0.5f * (ln.Az + ln.Bz);
            var isOpen = savedOpen != null && doorIdx < savedOpen.Length && savedOpen[doorIdx];
            var lbl = $"{FormatRoomShortName(_activeRooms[roomB].RoomId, _activeRooms[roomB].Role)} Door";
            _activeInteriorWalls.Add(new CutawayInteriorWall { Line = ln, RoomA = roomA, RoomB = roomB, DoorIndex = doorIdx });
            _activeInteriorDoors.Add(new CutawayInteriorDoor
            {
                Index = doorIdx, RoomA = roomA, RoomB = roomB, LocalX = dcx, LocalZ = dcz,
                WidthM = doorW, AlongX = alongX, IsOpen = isOpen, Label = lbl,
                WorldPos = groundOrigin + bRot * new Vector3(dcx, floorY, dcz)
            });
        }

        private static string FormatRoomShortName(string roomId, string role) =>
            !string.IsNullOrWhiteSpace(role) ? role : (string.IsNullOrWhiteSpace(roomId) ? "Interior" : roomId.Replace("l0_", "", StringComparison.OrdinalIgnoreCase));

        private Vector2 ResolveActiveObserverLocalXZ(Basis invRot, Vector3 groundOrigin, GameSimFrame frame = null)
        {
            var obsWorld = GodotEnterableBuildingSystem.ResolveActiveObserverPos(_host, frame);
            var loc = invRot * (obsWorld - groundOrigin);
            return new Vector2(loc.X, loc.Z);
        }

        private bool RecomputeActiveRoomVisibility(GameSimFrame frame)
        {
            if (_activeRooms.Count == 0) return false;
            if (IsInspectingOtherStorey) return RevealInspectedStorey();
            var invRot = Basis.FromEuler(new Vector3(0f, -_activeYawRad, 0f));
            var obsWorld = GodotEnterableBuildingSystem.ResolveActiveObserverPos(_host, frame);
            var obsLoc = invRot * (obsWorld - _activeGroundOrigin);
            EnterableBuildingProxy proxy = null;
            _host?.EnterableBuildings?.TryGetActiveProxy(ActiveCutawayBuildingIndex, out proxy);
            proxy = _selectedUpperProxy ?? proxy;
            return RecomputeRoomVisibilityFromObserverLocal(new Vector2(obsLoc.X, obsLoc.Z), obsWorld, proxy);
        }

        internal bool RecomputeRoomVisibilityFromObserverLocal(Vector2 obsLocXZ, Vector3 obsWorld, EnterableBuildingProxy proxy)
        {
            if (_activeRooms.Count == 0) return false;
            for (var i = 0; i < _activeRooms.Count; i++) { var r = _activeRooms[i]; r.IsVisible = false; _activeRooms[i] = r; }

            var head = 0; var tail = 0;
            var insideRoom = FindRoomContainingLocalXZ(obsLocXZ.X, obsLocXZ.Y, 0.20f);
            if (insideRoom < 0 && IsInsideActiveOuterBounds(obsLocXZ.X, obsLocXZ.Y, 0.15f))
                insideRoom = FindNearestRoomLocalXZ(obsLocXZ.X, obsLocXZ.Y);

            if (insideRoom >= 0) MarkRoomVisible(insideRoom, ref tail);
            else if (TryFindPeeredEntryRoom(obsWorld, proxy, out var entryRoom)) MarkRoomVisible(entryRoom, ref tail);
            else if (_pinnedExternalBuildingIdx >= 0 || _forceCutaway || _externalCutawayActive)
            {
                var qaEntry = FindLargestEntryRoomIndex();
                if (qaEntry < 0) qaEntry = FindNearestRoomLocalXZ(obsLocXZ.X, obsLocXZ.Y);
                if (qaEntry >= 0) MarkRoomVisible(qaEntry, ref tail);
            }

            // Flood-fill STRICTLY through OPEN interior doors (closed doors and solid walls block visibility!).
            while (head < tail)
            {
                var cur = _bfsQueue[head++];
                if (_openRoomLinks.TryGetValue(cur, out var linked))
                    foreach (var next in linked) MarkRoomVisible(next, ref tail);
                for (var i = 0; i < _activeInteriorDoors.Count; i++)
                {
                    var d = _activeInteriorDoors[i];
                    if (!d.IsOpen) continue;
                    var next = d.RoomA == cur ? d.RoomB : (d.RoomB == cur ? d.RoomA : -1);
                    if (next >= 0 && next < _activeRooms.Count && !_activeRooms[next].IsVisible)
                        MarkRoomVisible(next, ref tail);
                }
            }

            if (!_hasAuthoredPassages && _activeIsKitBuilding && tail > 0) FloodOpenPlanKitRooms(ref tail);

            bool changed = false;
            for (var i = 0; i < _activeRooms.Count; i++)
            {
                changed |= _lastRoomVisibility[i] != _activeRooms[i].IsVisible;
                _lastRoomVisibility[i] = _activeRooms[i].IsVisible;
            }
            _lastObserverRoomIdx = insideRoom;
            return changed;
        }

        private void MarkRoomVisible(int roomIdx, ref int tail)
        {
            if (roomIdx < 0 || roomIdx >= _activeRooms.Count || _activeRooms[roomIdx].IsVisible) return;
            var r = _activeRooms[roomIdx]; r.IsVisible = true; _activeRooms[roomIdx] = r;
            if (tail < _bfsQueue.Length) _bfsQueue[tail++] = roomIdx;
        }

        private bool TryFindPeeredEntryRoom(Vector3 obsWorld, EnterableBuildingProxy proxy, out int roomIdx)
        {
            roomIdx = -1;
            if (proxy == null) return false;
            var invRot = Basis.FromEuler(new Vector3(0f, -_activeYawRad, 0f));
            var bestD2 = 3.5f * 3.5f;
            for (var i = 0; i < proxy.Doors.Count; i++)
            {
                var d = proxy.Doors[i];
                if (!BuildingWallSegmentBuilder.IsDoorStatePassable(d.State)) continue;
                float dx = d.WorldPos.X - obsWorld.X, dz = d.WorldPos.Z - obsWorld.Z, d2 = dx * dx + dz * dz;
                if (d2 > bestD2) continue;
                bestD2 = d2;
                var loc = invRot * (d.WorldPos - _activeGroundOrigin);
                var inward = new Vector2(-loc.X, -loc.Z);
                var step = inward.LengthSquared() > 1e-4f ? inward.Normalized() * 0.85f : Vector2.Zero;
                float px = loc.X + step.X, pz = loc.Z + step.Y;
                roomIdx = FindRoomContainingLocalXZ(px, pz, 0.25f);
                if (roomIdx < 0) roomIdx = FindNearestRoomLocalXZ(px, pz);
            }
            return roomIdx >= 0;
        }

        private bool IsInsideActiveOuterBounds(float lx, float lz, float pad)
        {
            float minX = _hasKitBounds ? _kitMinX : -_activeW * 0.5f, maxX = _hasKitBounds ? _kitMaxX : _activeW * 0.5f;
            float minZ = _hasKitBounds ? _kitMinZ : -_activeD * 0.5f, maxZ = _hasKitBounds ? _kitMaxZ : _activeD * 0.5f;
            return lx >= minX - pad && lx <= maxX + pad && lz >= minZ - pad && lz <= maxZ + pad;
        }

        private int FindRoomContainingLocalXZ(float lx, float lz, float pad = 0.05f)
        {
            for (var i = 0; i < _activeRooms.Count; i++) if (_activeRooms[i].Contains(lx, lz, pad)) return i;
            return -1;
        }

        private int FindNearestRoomLocalXZ(float lx, float lz)
        {
            var best = -1; var bestD2 = float.MaxValue;
            for (var i = 0; i < _activeRooms.Count; i++)
            {
                var r = _activeRooms[i];
                var cx = Math.Clamp(lx, r.MinX, r.MaxX); var cz = Math.Clamp(lz, r.MinZ, r.MaxZ);
                var d2 = (lx - cx) * (lx - cx) + (lz - cz) * (lz - cz);
                if (d2 < bestD2) { bestD2 = d2; best = i; }
            }
            return best;
        }

        private int FindLargestEntryRoomIndex()
        {
            var best = -1; var bestArea = -1f;
            for (var i = 0; i < _activeRooms.Count; i++)
            {
                var r = _activeRooms[i];
                var area = r.Width * r.Depth;
                var bonus = r.Role != null && (r.Role.Contains("living", StringComparison.OrdinalIgnoreCase) || r.Role.Contains("entry", StringComparison.OrdinalIgnoreCase) || r.Role.Contains("shop", StringComparison.OrdinalIgnoreCase)) ? 12f : 0f;
                if (area + bonus > bestArea) { bestArea = area + bonus; best = i; }
            }
            return best;
        }

        private bool IsLocalPointInVisibleRoom(float lx, float lz)
        {
            if (_ignoreRoomVisibilityForAudit || _activeRooms.Count == 0) return true;
            var idx = FindRoomContainingLocalXZ(lx, lz, 0.12f);
            if (idx < 0) idx = FindNearestRoomLocalXZ(lx, lz);
            return idx < 0 || _activeRooms[idx].IsVisible;
        }

        private bool IsDoorConnectedToAnyVisibleRoom(in CutawayInteriorDoor door)
        {
            if (_ignoreRoomVisibilityForAudit || _activeRooms.Count == 0) return true;
            var visA = door.RoomA >= 0 && door.RoomA < _activeRooms.Count && _activeRooms[door.RoomA].IsVisible;
            var visB = door.RoomB >= 0 && door.RoomB < _activeRooms.Count && _activeRooms[door.RoomB].IsVisible;
            return visA || visB;
        }

        private void SyncRoomFogShrouds()
        {
            if (_roomShroudMesh == null) return;
            if (_ignoreRoomVisibilityForAudit || _activeRooms.Count == 0) { _roomShroudMesh.VisibleInstanceCount = 0; return; }
            var bRot = Basis.FromEuler(new Vector3(0f, _activeYawRad, 0f));
            var floorY = GetRoomFloorSurfaceY();
            if (_roomShroudMesh.InstanceCount < _activeRooms.Count * 2) _roomShroudMesh.InstanceCount = _activeRooms.Count * 2;
            const float veilH = 0.24f;
            var cur = 0;
            for (var i = 0; i < _activeRooms.Count && cur + 1 < _roomShroudMesh.InstanceCount; i++)
            {
                var r = _activeRooms[i];
                if (r.IsVisible) continue;
                var sx = MathF.Max(0.35f, r.Width - 0.16f);
                var sz = MathF.Max(0.35f, r.Depth - 0.16f);
                var corePos = _activeGroundOrigin + bRot * new Vector3(r.CenterX, floorY + veilH * 0.5f + 0.02f, r.CenterZ);
                _roomShroudMesh.SetInstanceTransform(cur, new Transform3D(bRot * Basis.FromScale(new Vector3(sx, veilH, sz)), corePos));
                _roomShroudMesh.SetInstanceColor(cur++, ShroudCoreCol.SrgbToLinear());

                var rimPos = _activeGroundOrigin + bRot * new Vector3(r.CenterX, floorY + veilH + 0.03f, r.CenterZ);
                _roomShroudMesh.SetInstanceTransform(cur, new Transform3D(bRot * Basis.FromScale(new Vector3(sx, 0.02f, sz)), rimPos));
                _roomShroudMesh.SetInstanceColor(cur++, ShroudRimCol.SrgbToLinear());
            }
            _roomShroudMesh.VisibleInstanceCount = cur;
        }

        private void SyncIndoorNpcRoomVisibility()
        {
            var npcRoot = _interiorsRoot?.GetNodeOrNull<Node3D>("LivingIndoorNpcs");
            if (npcRoot == null || !GodotObject.IsInstanceValid(npcRoot) || _activeRooms.Count == 0) return;
            var invRot = Basis.FromEuler(new Vector3(0f, -_activeYawRad, 0f));
            for (var i = 0; i < npcRoot.GetChildCount(); i++)
            {
                if (npcRoot.GetChild(i) is not Node3D slot || !slot.Name.ToString().StartsWith("IndoorNpc_", StringComparison.Ordinal)) continue;
                var loc = invRot * (slot.GlobalPosition - _activeGroundOrigin);
                if (!IsLocalPointInVisibleRoom(loc.X, loc.Z) && slot.Visible) slot.Visible = false;
            }
        }

        private void StepActiveCutawayVisibilityAndCamera(GameSimFrame frame)
        {
            if (!HasActiveCutawayFrame) return;
            var camCtrl = _host?.CameraController;
            var isFp = IsFirstPersonCameraActive();
            var camYaw = camCtrl?.YawRad ?? 0f;
            var invRot = Basis.FromEuler(new Vector3(0f, -_activeYawRad, 0f));
            var obsLoc = ResolveActiveObserverLocalXZ(invRot, _activeGroundOrigin, frame);
            var obsRoom = FindRoomContainingLocalXZ(obsLoc.X, obsLoc.Y, 0.20f);
            var doorMask = ComputeCombinedDoorOpenMask();

            if (_roomVisibilityDirty || obsRoom != _lastObserverRoomIdx || doorMask != _lastDoorStateMask)
            {
                _roomVisibilityDirty = false;
                _lastDoorStateMask = doorMask;
                var maskChanged = RecomputeActiveRoomVisibility(frame);
                SyncRoomFogShrouds();
                if (maskChanged || _activeInteriorDoors.Count > 0) RefreshVisiblePropsAndOccupantsOnly();
                else SyncIndoorNpcRoomVisibility();
            }

            var camYawChanged = isFp != _lastCutawayFirstPerson || float.IsNaN(_lastCutawayCamYawRad)
                || MathF.Abs(Mathf.AngleDifference(_lastCutawayCamYawRad, camYaw)) >= CameraCutawayYawStepRad;
            var obsShifted = float.IsNaN(_lastCutawayObsLocalXZ.X) || obsLoc.DistanceSquaredTo(_lastCutawayObsLocalXZ) >= 1.44f;
            if (camYawChanged || (obsShifted && !isFp && !_activeIsKitBuilding))
            {
                _lastCutawayCamYawRad = camYaw; _lastCutawayFirstPerson = isFp; _lastCutawayObsLocalXZ = obsLoc;
                RefreshDirectionalWallsOnly();
            }
        }

        private uint ComputeCombinedDoorOpenMask()
        {
            uint m = 0;
            for (var i = 0; i < _activeInteriorDoors.Count && i < 24; i++) if (_activeInteriorDoors[i].IsOpen) m |= (1u << i);
            if (_host?.EnterableBuildings != null && _host.EnterableBuildings.TryGetActiveProxy(ActiveCutawayBuildingIndex, out var p))
                for (var i = 0; i < p.Doors.Count && i < 8; i++)
                    if (BuildingWallSegmentBuilder.IsDoorStatePassable(p.Doors[i].State)) m |= (1u << (24 + i));
            return m;
        }

        private void RefreshDirectionalWallsOnly()
        {
            if (!HasActiveCutawayFrame) return;
            if (_world != null && _world.LoadedKitCount > 0 && _activeCutNode != null && GodotObject.IsInstanceValid(_activeCutNode)
                && _cutCache.TryGetValue(ActiveCutawayBuildingIndex, out var cache))
                ApplyDirectionalKitCutawayMesh(cache, _activeCutNode, _activeGroundOrigin, _activeYawRad, _activeW, _activeD, _activeStoreyH);
            else
                BuildCutawayArchitecture(_activeGroundOrigin, _activeYawRad, _activeW, _activeD, _authoredKitId.Length > 0 ? _kitRoomRects : _roomRectBuffer, _activeCenterXZ, _activeArchetype);
            if (_activeInteriorDoors.Count > 0) RefreshVisiblePropsAndOccupantsOnly();
        }

        private void RefreshVisiblePropsAndOccupantsOnly()
        {
            if (!HasActiveCutawayFrame) return;
            UploadActivePropsSocketsAndOccupants(_activeGroundOrigin, _activeYawRad, _activeW, _activeD, _authoredKitId.Length > 0 ? _kitRoomRects : _roomRectBuffer, _activeCenterXZ, _activeArchetype, _activeCutNode);
            SyncIndoorNpcRoomVisibility();
        }

        private int CountVisibleRooms()
        {
            var c = 0;
            for (var i = 0; i < _activeRooms.Count; i++) if (_activeRooms[i].IsVisible) c++;
            return c;
        }
    }
}
