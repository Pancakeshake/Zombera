// GodotDestructibleBuildingProxy.cs — Milestone G24: Lightweight on-demand destructible building
// proxy spawned strictly for damaged buildings (<= 64 cap). Models exact-footprint 4 exterior walls,
// lower-HP street entry door, roof/upper floor deck, live StaticBody3D colliders that disable upon
// breach so zombies/players walk through openings, pooled falling debris chunks, and collapsed rubble.

using System;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotDestructibleBuildingProxy : Node3D
    {
        private const int DebrisPoolSize = 10;
        private const float WallThickness = 0.28f;

        private readonly MeshInstance3D[] _intactParts = new MeshInstance3D[BuildingDestructionState.PartCount];
        private readonly Node3D[] _breachStubs = new Node3D[4];
        private readonly CollisionShape3D[] _partColliders = new CollisionShape3D[BuildingDestructionState.PartCount];
        private readonly MeshInstance3D[] _debrisMeshes = new MeshInstance3D[DebrisPoolSize];
        private readonly Vector3[] _debrisVel = new Vector3[DebrisPoolSize];
        private readonly Vector3[] _debrisSpin = new Vector3[DebrisPoolSize];
        private readonly bool[] _debrisActive = new bool[DebrisPoolSize];

        private StandardMaterial3D _wallIntactMat, _wallDamagedMat, _roofMat, _doorMat, _rubbleMat, _foundationMat;
        private Node3D _rubbleMound;
        private float _w, _d, _h;
        private int _floors, _debrisCursor;
        private bool _hasActiveDebris;

        public int BuildingIndex { get; private set; }
        public float Width => _w;
        public float Depth => _d;
        public float Height => _h;
        public bool HasActiveDebris => _hasActiveDebris;
        public double LastTouchedSec { get; set; }

        public void BuildForBuilding(int buildingIndex, WorldSimBuildingMeta meta, BuildingMaterialKind material, float groundY)
        {
            BuildingIndex = buildingIndex;
            Name = $"DestructibleProxy_{buildingIndex}";
            _w = Math.Clamp(meta?.Width ?? 10f, 4f, 65f);
            _d = Math.Clamp(meta?.Depth ?? 9f, 4f, 65f);
            _floors = BuildingMaterialRules.EstimateFloors(meta);
            _h = Math.Clamp(meta != null && meta.Height > 0.5f ? meta.Height : _floors * 3.2f, 3.8f, 34f);

            GlobalPosition = new Vector3(meta?.X ?? 0f, groundY, meta?.Z ?? 0f);
            Rotation = new Vector3(0f, -(meta?.YawRad ?? 0f), 0f);

            BuildMaterials(material);
            BuildFoundation();
            BuildExteriorWallsAndDoor();
            BuildRoofAndUpperFloor();
            BuildCollapsedRubbleMound();
            BuildDebrisPool();
        }

        public void ApplyVisualState(BuildingDestructionState st)
        {
            if (st == null) return;
            for (var i = 0; i < BuildingDestructionState.PartCount; i++)
            {
                var collapsed = st.IsFullyCollapsed || st.PartCollapsed[i];
                var hpRatio = st.PartMaxHp[i] > 0f ? st.PartHp[i] / st.PartMaxHp[i] : 0f;

                if (_intactParts[i] != null)
                {
                    _intactParts[i].Visible = !collapsed;
                    if (!collapsed && i < 4)
                        _intactParts[i].MaterialOverride = hpRatio < 0.58f ? _wallDamagedMat : _wallIntactMat;
                }
                if (_partColliders[i] != null) _partColliders[i].Disabled = collapsed;
                if (i < 4 && _breachStubs[i] != null) _breachStubs[i].Visible = collapsed && !st.IsFullyCollapsed;
            }
            if (_rubbleMound != null) _rubbleMound.Visible = st.IsFullyCollapsed || st.CollapsedWallCount >= 2;
        }

        public bool IsColliderDisabled(StructuralPartKind part)
        {
            var idx = (int)part;
            return idx >= 0 && idx < _partColliders.Length && (_partColliders[idx]?.Disabled ?? true);
        }

        public void SpawnDebrisBurst(Vector3 localOrigin, int count, bool catastrophic)
        {
            var n = Math.Clamp(count, 2, DebrisPoolSize);
            for (var i = 0; i < n; i++)
            {
                var slot = _debrisCursor++ % DebrisPoolSize;
                var m = _debrisMeshes[slot];
                if (m == null) continue;
                var ang = (slot * 2.39996f) + i * 0.45f;
                var spd = catastrophic ? (3.8f + (i % 4) * 1.15f) : (2.2f + (i % 3) * 0.95f);
                m.Position = new Vector3(
                    localOrigin.X + MathF.Cos(ang) * (catastrophic ? _w * 0.22f : 0.45f),
                    MathF.Max(0.45f, localOrigin.Y + (catastrophic ? _h * 0.55f : 0.35f)),
                    localOrigin.Z + MathF.Sin(ang) * (catastrophic ? _d * 0.22f : 0.45f));
                m.Scale = Vector3.One * (catastrophic ? (0.48f + (i % 3) * 0.22f) : (0.28f + (i % 3) * 0.12f));
                m.Visible = true;
                _debrisVel[slot] = new Vector3(MathF.Cos(ang) * spd, catastrophic ? (3.6f + (i % 3) * 1.4f) : (2.4f + (i % 2) * 1.1f), MathF.Sin(ang) * spd);
                _debrisSpin[slot] = new Vector3(3.2f + (i % 3), 2.5f - (i % 2) * 4f, 2.8f);
                _debrisActive[slot] = true;
            }
            _hasActiveDebris = true;
        }

        public void TickDebris(float dt)
        {
            if (!_hasActiveDebris || dt <= 0f) return;
            var any = false;
            for (var i = 0; i < DebrisPoolSize; i++)
            {
                if (!_debrisActive[i]) continue;
                var m = _debrisMeshes[i];
                if (m == null) { _debrisActive[i] = false; continue; }
                _debrisVel[i].Y -= 14.5f * dt;
                var next = m.Position + _debrisVel[i] * dt;
                if (next.Y <= 0.16f)
                {
                    next.Y = 0.16f;
                    _debrisVel[i] = new Vector3(_debrisVel[i].X * 0.35f, -_debrisVel[i].Y * 0.20f, _debrisVel[i].Z * 0.35f);
                    if (MathF.Abs(_debrisVel[i].Y) < 0.45f && (_debrisVel[i].X * _debrisVel[i].X + _debrisVel[i].Z * _debrisVel[i].Z) < 0.25f)
                    { _debrisActive[i] = false; m.Position = next; continue; }
                }
                m.Position = next;
                m.Rotation += _debrisSpin[i] * dt;
                any = true;
            }
            _hasActiveDebris = any;
        }

        public StructuralPartKind ResolveImpactedPart(Vector3 worldHitPos, BuildingDestructionState state)
        {
            var local = ToLocal(worldHitPos);
            if (local.Y >= _h * 0.82f && !state.PartCollapsed[(int)StructuralPartKind.Roof])
                return StructuralPartKind.Roof;

            // Prioritize lower-HP street entry door on the South (+Z) facade if still intact.
            if (!state.PartCollapsed[(int)StructuralPartKind.DoorEntry]
                && local.Z > _d * 0.22f && MathF.Abs(local.X) < MathF.Max(2.2f, _w * 0.26f))
                return StructuralPartKind.DoorEntry;

            var nx = local.X / MathF.Max(1f, _w * 0.5f);
            var nz = local.Z / MathF.Max(1f, _d * 0.5f);
            if (MathF.Abs(nz) >= MathF.Abs(nx))
                return nz < 0f ? StructuralPartKind.WallNorth : StructuralPartKind.WallSouth;
            return nx >= 0f ? StructuralPartKind.WallEast : StructuralPartKind.WallWest;
        }

        public Vector3 GetPartLocalCenter(StructuralPartKind part) => part switch
        {
            StructuralPartKind.WallNorth => new Vector3(0f, _h * 0.5f, -_d * 0.5f),
            StructuralPartKind.WallSouth => new Vector3(0f, _h * 0.5f, _d * 0.5f),
            StructuralPartKind.WallEast => new Vector3(_w * 0.5f, _h * 0.5f, 0f),
            StructuralPartKind.WallWest => new Vector3(-_w * 0.5f, _h * 0.5f, 0f),
            StructuralPartKind.Roof => new Vector3(0f, _h, 0f),
            StructuralPartKind.DoorEntry => new Vector3(0f, 1.15f, _d * 0.5f),
            _ => new Vector3(0f, _h * 0.55f, 0f)
        };

        private void BuildMaterials(BuildingMaterialKind mat)
        {
            var (baseCol, roofCol) = mat switch
            {
                BuildingMaterialKind.WoodFrame => (new Color(0.56f, 0.49f, 0.40f), new Color(0.28f, 0.22f, 0.19f)),
                BuildingMaterialKind.BrickMasonry => (new Color(0.48f, 0.30f, 0.24f), new Color(0.24f, 0.24f, 0.25f)),
                BuildingMaterialKind.SheetMetal => (new Color(0.42f, 0.46f, 0.50f), new Color(0.32f, 0.35f, 0.38f)),
                _ => (new Color(0.52f, 0.51f, 0.48f), new Color(0.30f, 0.30f, 0.31f))
            };
            _wallIntactMat = MakeMat(baseCol, 0.84f, mat == BuildingMaterialKind.SheetMetal ? 0.35f : 0.04f);
            _wallDamagedMat = MakeMat(baseCol.Darkened(0.26f), 0.94f, 0.02f);
            _roofMat = MakeMat(roofCol, 0.88f, 0.06f);
            _doorMat = MakeMat(new Color(0.34f, 0.23f, 0.15f), 0.78f, 0.08f);
            _rubbleMat = MakeMat(baseCol.Lerp(new Color(0.27f, 0.25f, 0.23f), 0.55f), 0.96f, 0.02f);
            _foundationMat = MakeMat(new Color(0.36f, 0.36f, 0.35f), 0.92f, 0.02f);
        }

        private void BuildFoundation()
        {
            AddChild(new MeshInstance3D
            {
                Name = "FoundationSlab", Mesh = new BoxMesh { Size = new Vector3(_w + 0.16f, 1.60f, _d + 0.16f) },
                Position = new Vector3(0f, -0.64f, 0f), MaterialOverride = _foundationMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
            // Interior dark floor + central cross-partition visible through breached exterior walls!
            var floorMat = MakeMat(new Color(0.24f, 0.23f, 0.22f), 0.94f, 0.02f);
            AddChild(new MeshInstance3D
            {
                Name = "InteriorFloorDeck", Mesh = new BoxMesh { Size = new Vector3(_w - 0.36f, 0.06f, _d - 0.36f) },
                Position = new Vector3(0f, 0.18f, 0f), MaterialOverride = floorMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
        }

        private void BuildExteriorWallsAndDoor()
        {
            BuildWallSegment(StructuralPartKind.WallNorth, new Vector3(0f, _h * 0.5f, -_d * 0.5f), new Vector3(_w, _h, WallThickness), true);
            BuildWallSegment(StructuralPartKind.WallSouth, new Vector3(0f, _h * 0.5f, _d * 0.5f), new Vector3(_w, _h, WallThickness), true);
            BuildWallSegment(StructuralPartKind.WallEast, new Vector3(_w * 0.5f, _h * 0.5f, 0f), new Vector3(WallThickness, _h, _d), false);
            BuildWallSegment(StructuralPartKind.WallWest, new Vector3(-_w * 0.5f, _h * 0.5f, 0f), new Vector3(WallThickness, _h, _d), false);

            var doorW = Math.Clamp(_w * 0.22f, 1.5f, 2.4f);
            var doorH = MathF.Min(2.35f, _h * 0.76f);
            var doorPos = new Vector3(0f, doorH * 0.5f + 0.14f, _d * 0.5f + 0.08f);
            var doorSize = new Vector3(doorW, doorH, 0.22f);
            CreatePartWithCollider(StructuralPartKind.DoorEntry, "DoorEntry", doorPos, doorSize, _doorMat);
        }

        private void BuildWallSegment(StructuralPartKind kind, Vector3 center, Vector3 size, bool alongX)
        {
            CreatePartWithCollider(kind, kind.ToString(), center, size, _wallIntactMat);

            // Jagged breached framing stubs (left/right pillars + low sill + rubble spill -> walkable center gap!).
            var stubRoot = new Node3D { Name = $"{kind}_BreachedFrame", Position = new Vector3(center.X, 0f, center.Z), Visible = false };
            var span = alongX ? _w : _d;
            var pillarW = MathF.Max(0.55f, span * 0.22f);
            var off = span * 0.5f - pillarW * 0.5f;
            var pSizeL = alongX ? new Vector3(pillarW, _h * 0.78f, WallThickness + 0.04f) : new Vector3(WallThickness + 0.04f, _h * 0.78f, pillarW);
            var pSizeR = alongX ? new Vector3(pillarW, _h * 0.62f, WallThickness + 0.04f) : new Vector3(WallThickness + 0.04f, _h * 0.62f, pillarW);
            stubRoot.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = pSizeL }, Position = alongX ? new Vector3(-off, pSizeL.Y * 0.5f, 0f) : new Vector3(0f, pSizeL.Y * 0.5f, -off), MaterialOverride = _wallDamagedMat });
            stubRoot.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = pSizeR }, Position = alongX ? new Vector3(off, pSizeR.Y * 0.5f, 0f) : new Vector3(0f, pSizeR.Y * 0.5f, off), MaterialOverride = _wallDamagedMat });
            var spillSize = alongX ? new Vector3(span * 0.54f, 0.24f, 1.35f) : new Vector3(1.35f, 0.24f, span * 0.54f);
            stubRoot.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = spillSize }, Position = new Vector3(0f, 0.14f, 0f), MaterialOverride = _rubbleMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            AddChild(stubRoot);
            _breachStubs[(int)kind] = stubRoot;
        }

        private void BuildRoofAndUpperFloor()
        {
            CreatePartWithCollider(StructuralPartKind.Roof, "RoofSlab",
                new Vector3(0f, _h + 0.14f, 0f), new Vector3(_w + 0.30f, 0.28f, _d + 0.30f), _roofMat);
            if (_floors >= 2)
                CreatePartWithCollider(StructuralPartKind.UpperFloor, "UpperFloorDeck",
                    new Vector3(0f, _h * 0.50f, 0f), new Vector3(_w - 0.36f, 0.22f, _d - 0.36f), _foundationMat);
        }

        private void BuildCollapsedRubbleMound()
        {
            _rubbleMound = new Node3D { Name = "CollapsedRubbleMound", Visible = false };
            _rubbleMound.AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(_w * 0.86f, 0.72f, _d * 0.86f) },
                Position = new Vector3(0f, 0.42f, 0f), MaterialOverride = _rubbleMat,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
            _rubbleMound.AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(_w * 0.56f, 0.58f, _d * 0.52f) },
                Position = new Vector3(_w * 0.10f, 0.86f, -_d * 0.08f), Rotation = new Vector3(0.09f, 0.24f, -0.07f),
                MaterialOverride = _wallDamagedMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
            _rubbleMound.AddChild(new MeshInstance3D
            {
                Mesh = new BoxMesh { Size = new Vector3(_w * 0.48f, 0.34f, _d * 0.42f) },
                Position = new Vector3(-_w * 0.16f, 0.66f, _d * 0.14f), Rotation = new Vector3(-0.14f, -0.32f, 0.16f),
                MaterialOverride = _roofMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off
            });
            // Jagged broken corner stubs + timber beams so collapsed footprints unmistakably read as demolished ruins.
            var hw = _w * 0.48f; var hd = _d * 0.48f;
            var stubs = new[]
            {
                (new Vector3(-hw, 0.68f, -hd), new Vector3(1.1f, 1.35f, 0.42f)),
                (new Vector3(hw, 0.52f, hd), new Vector3(0.42f, 1.04f, 1.2f)),
                (new Vector3(-hw, 0.44f, hd), new Vector3(0.95f, 0.88f, 0.38f)),
                (new Vector3(hw, 0.60f, -hd), new Vector3(0.38f, 1.20f, 0.95f))
            };
            for (var i = 0; i < stubs.Length; i++)
                _rubbleMound.AddChild(new MeshInstance3D
                {
                    Mesh = new BoxMesh { Size = stubs[i].Item2 }, Position = stubs[i].Item1,
                    MaterialOverride = (i & 1) == 0 ? _wallDamagedMat : _rubbleMat
                });
            AddChild(_rubbleMound);
        }

        private void BuildDebrisPool()
        {
            var chunkMesh = new BoxMesh { Size = new Vector3(0.62f, 0.40f, 0.54f) };
            for (var i = 0; i < DebrisPoolSize; i++)
            {
                var mi = new MeshInstance3D
                {
                    Name = $"Debris_{i}", Mesh = chunkMesh, MaterialOverride = (i & 1) == 0 ? _rubbleMat : _wallDamagedMat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Visible = false
                };
                AddChild(mi);
                _debrisMeshes[i] = mi;
            }
        }

        private void CreatePartWithCollider(StructuralPartKind kind, string name, Vector3 pos, Vector3 size, Material mat)
        {
            var idx = (int)kind;
            var mesh = new MeshInstance3D { Name = name, Mesh = new BoxMesh { Size = size }, Position = pos, MaterialOverride = mat };
            AddChild(mesh);
            _intactParts[idx] = mesh;

            var body = new StaticBody3D { Name = $"{name}_Body", Position = pos };
            var col = new CollisionShape3D { Name = $"{name}_Col", Shape = new BoxShape3D { Size = size } };
            body.AddChild(col);
            AddChild(body);
            _partColliders[idx] = col;
        }

        private static StandardMaterial3D MakeMat(Color col, float roughness, float metallic) =>
            new() { AlbedoColor = col, Roughness = roughness, Metallic = metallic };
    }
}
