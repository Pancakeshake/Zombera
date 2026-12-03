// GodotEnterableBuildingVisuals.cs — Zero-allocation pooled MultiMesh visuals for G31
// enterable buildings: smooth roof-cutaway walls + cap trim, R23b wood_door_01.glb hinged doors,
// nailed 1-4 timber plank barricades (+ diagonal brace & iron nail heads), intact/shattered glass
// + pooled sparkling glass-shard burst. All MultiMesh colors use .SrgbToLinear() inline.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class GodotEnterableBuildingVisuals
    {
        private const int MaxFrameInstances = 384;
        private const int MaxDoorInstances = 96;
        private const int MaxDetailInstances = 448;
        private const float ForegroundCutawaySillM = 0.55f;
        private const float DoorLeafWidthM = 0.95f;
        private const float DoorLeafHeightM = 2.08f;
        private const float DoorLeafThickM = 0.08f;

        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));
        private static readonly Color ColFrame = new(0.24f, 0.21f, 0.18f);
        private static readonly Color ColDoorClosed = new(0.36f, 0.23f, 0.14f);
        private static readonly Color ColDoorOpen = new(0.40f, 0.26f, 0.16f);
        private static readonly Color ColDoorLocked = new(0.30f, 0.22f, 0.16f);
        private static readonly Color ColDoorBroken = new(0.24f, 0.17f, 0.13f);
        private static readonly Color ColBrassLock = new(0.84f, 0.68f, 0.26f);
        private static readonly Color ColPlankLight = new(0.68f, 0.51f, 0.31f);
        private static readonly Color ColPlankMid = new(0.58f, 0.42f, 0.24f);
        private static readonly Color ColPlankDark = new(0.48f, 0.34f, 0.20f);
        private static readonly Color ColNailIron = new(0.20f, 0.21f, 0.24f);
        private static readonly Color ColGlassIntact = new(0.46f, 0.68f, 0.80f);
        private static readonly Color ColGlassShards = new(0.80f, 0.92f, 0.99f);
        private static readonly Color ColGlassTooth = new(0.70f, 0.86f, 0.95f);

        private static readonly string[] WoodDoorGlbCandidates =
        {
            "doors/wood_door_01.glb", "doors/wood_door_02.glb", "doors/wood_door_03.glb"
        };

        private readonly GodotGlassShatterBurst _glassBurst = new();
        private Node3D _root;
        private MultiMesh _frameMesh, _doorMesh, _realDoorMesh, _detailMesh;
        private MultiMeshInstance3D _frameInst, _doorInst, _realDoorInst, _detailInst;
        private MeshInstance3D _cutawayApronNode;
        private Aabb _realDoorBounds;
        private bool _apronLookupTried;

        // Per-proxy emit cache so a roof-cutaway toggle re-emits ONLY the changed building (pooled slots persist),
        // keeping CutawayTransitionMs a pure cursor flip instead of a full re-marshal of every active proxy.
        private struct ProxyEmitCache { public int Sig, Bf, Bd, Brd, Bdet, Bpl, Af, Ad, Ard, Adet, Apl; }
        private ProxyEmitCache[] _emitCache;

        public bool HasRealWoodDoorGlb => _realDoorMesh != null;
        public int ActiveShardCount => _glassBurst.ActiveShardCount;
        public int TotalShardsSpawned => _glassBurst.TotalShardsSpawned;
        public int LastPlankDetailCount { get; private set; }
        public int LastFrameCount { get; private set; }

        public void Initialize(Node3D parent)
        {
            if (parent == null || _root != null) return;
            _root = new Node3D { Name = "EnterableBuildingVisuals" };
            parent.AddChild(_root);

            _frameMesh = CreatePool("EnterableFrames", MaxFrameInstances, 0.82f, out _frameInst);
            _doorMesh = CreatePool("EnterableDoors", MaxDoorInstances, 0.72f, out _doorInst);
            _detailMesh = CreatePool("EnterablePlanksGlass", MaxDetailInstances, 0.52f, out _detailInst);
            _glassBurst.Initialize(_root);

            var woodDoor = GodotPackGlbCache.TryLoadFirstExisting("urban-packs", WoodDoorGlbCandidates);
            if (woodDoor.HasValue)
            {
                _realDoorBounds = woodDoor.Value.Bounds;
                _realDoorMesh = GodotPackGlbCache.CreateGroundedBatch(_root, "EnterableWoodDoorsGlb", woodDoor.Value, MaxDoorInstances, false, 75f, out _realDoorInst);
                if (_realDoorInst != null)
                {
                    _realDoorInst.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                    _realDoorInst.Visible = false;
                    _realDoorInst.MaterialOverride = new StandardMaterial3D
                    {
                        AlbedoColor = ColDoorClosed,
                        Roughness = 0.76f,
                        Metallic = 0.02f
                    };
                }
            }
            _cutawayApronNode = parent.GetNodeOrNull<MeshInstance3D>("ZomberaWalkableInteriors/CutawayConcreteApron");
        }

        public void TickEffects(float dt) => _glassBurst.Tick(dt);

        public void SpawnGlassShatterBurst(Vector3 origin, Vector3 outwardDir, float windowWidthM, float groundY) =>
            _glassBurst.SpawnBurst(origin, outwardDir, windowWidthM, groundY);

        public void ResetEffects() => _glassBurst.Reset();

        public void SyncProxies(
            IReadOnlyList<EnterableBuildingProxy> proxies, bool hasKitWorld = false,
            Vector3? cameraWorldPos = null, bool isFirstPerson = false)
        {
            if (_root == null || _frameMesh == null) return;
            if (_emitCache == null || _emitCache.Length != proxies.Count) _emitCache = new ProxyEmitCache[proxies.Count];
            int fCur = 0, dCur = 0, rdCur = 0, detCur = 0, plankDet = 0;
            var anyCutaway = false;
            for (var i = 0; i < proxies.Count; i++)
            {
                var p = proxies[i];
                var cutBlend = p.CutawayBlend > 0.01f ? p.CutawayBlend : (p.RoofCutawayActive ? 1f : 0f);
                if (cutBlend > 0.01f) anyCutaway = true;
                var toCamXZ = ResolveToCameraDirXZ(p.Origin, cameraWorldPos, out var hasCam);
                var camSector = cutBlend > 0.35f && hasCam && !isFirstPerson
                    ? (int)MathF.Floor((MathF.Atan2(toCamXZ.X, toCamXZ.Y) + Mathf.Pi) / (Mathf.Tau / 24f))
                    : (isFirstPerson ? -2 : -1);
                var sig = ComputeProxyEmitSig(p, cutBlend, hasKitWorld, camSector);
                ref var c = ref _emitCache[i];
                // Unchanged proxy at the same cursor range: its pooled instances are already correct, skip the re-marshal.
                if (sig == c.Sig && fCur == c.Bf && dCur == c.Bd && rdCur == c.Brd && detCur == c.Bdet && plankDet == c.Bpl)
                {
                    fCur = c.Af; dCur = c.Ad; rdCur = c.Ard; detCur = c.Adet; plankDet = c.Apl;
                    continue;
                }
                c.Sig = sig; c.Bf = fCur; c.Bd = dCur; c.Brd = rdCur; c.Bdet = detCur; c.Bpl = plankDet;
                var bRot = Basis.FromEuler(new Vector3(0f, p.YawRad, 0f));
                // Never emit a duplicate white perimeter box over the real kit building or GodotInteriorDresser shell (R2 #09).
                EmitDoors(p, bRot, cutBlend, hasKitWorld, hasCam && !isFirstPerson, toCamXZ, ref fCur, ref dCur, ref rdCur, ref detCur, ref plankDet);
                EmitWindows(p, bRot, cutBlend, hasKitWorld, ref fCur, ref detCur, ref plankDet);
                c.Af = fCur; c.Ad = dCur; c.Ard = rdCur; c.Adet = detCur; c.Apl = plankDet;
            }
            if (anyCutaway) SuppressLawnConcreteApron();
            LastPlankDetailCount = plankDet;
            LastFrameCount = Math.Min(fCur, MaxFrameInstances);
            CommitPool(_frameInst, _frameMesh, LastFrameCount);
            CommitPool(_doorInst, _doorMesh, Math.Min(dCur, MaxDoorInstances));
            if (_realDoorMesh != null) CommitPool(_realDoorInst, _realDoorMesh, Math.Min(rdCur, MaxDoorInstances));
            CommitPool(_detailInst, _detailMesh, Math.Min(detCur, MaxDetailInstances));
        }

        public void Dispose()
        {
            _glassBurst.Dispose();
            if (_root != null && GodotObject.IsInstanceValid(_root))
            {
                _root.GetParent()?.RemoveChild(_root);
                _root.QueueFree();
            }
            _root = null; _frameMesh = null; _doorMesh = null; _realDoorMesh = null; _detailMesh = null;
            _frameInst = null; _doorInst = null; _realDoorInst = null; _detailInst = null;
            _cutawayApronNode = null; _apronLookupTried = false;
        }

        private void SuppressLawnConcreteApron()
        {
            if (!_apronLookupTried && (_cutawayApronNode == null || !GodotObject.IsInstanceValid(_cutawayApronNode)))
            {
                _apronLookupTried = true;
                _cutawayApronNode = _root?.GetParent()?.GetNodeOrNull<MeshInstance3D>("ZomberaWalkableInteriors/CutawayConcreteApron");
            }
            if (_cutawayApronNode != null && GodotObject.IsInstanceValid(_cutawayApronNode) && _cutawayApronNode.Visible)
                _cutawayApronNode.Visible = false;
        }

        private static void CommitPool(MultiMeshInstance3D inst, MultiMesh mm, int visCount)
        {
            if (mm != null && mm.VisibleInstanceCount != visCount) mm.VisibleInstanceCount = visCount;
            var show = visCount > 0;
            if (inst != null && GodotObject.IsInstanceValid(inst) && inst.Visible != show) inst.Visible = show;
        }

        // Hash of every input EmitDoors/EmitWindows read for this proxy. Cutaway affects emit ONLY via the
        // cutBlend > 0.35f boolean and quantized 15-deg camera sector, avoiding per-frame re-marshals.
        private static int ComputeProxyEmitSig(EnterableBuildingProxy p, float cutBlend, bool hasKitWorld, int camSector)
        {
            var h = new HashCode();
            h.Add(hasKitWorld);
            h.Add(cutBlend > 0.35f);
            h.Add(camSector);
            h.Add(MathF.Round(p.YawRad * 128f));
            for (var i = 0; i < p.Doors.Count; i++)
            {
                var d = p.Doors[i];
                h.Add((int)d.State); h.Add(d.PlankCount);
                h.Add(MathF.Round(d.CurrentAngleRad * 128f));
                h.Add(d.WorldPos); h.Add(MathF.Round(d.LocalYawRad * 128f));
                h.Add(d.WidthM); h.Add(d.HeightM);
            }
            for (var i = 0; i < p.Windows.Count; i++)
            {
                var w = p.Windows[i];
                h.Add((int)w.State); h.Add(w.PlankCount);
                h.Add(w.WorldPos); h.Add(MathF.Round(w.LocalYawRad * 128f));
                h.Add(w.SillY); h.Add(w.WidthM); h.Add(w.HeightM);
            }
            return h.ToHashCode();
        }

        private static Vector2 ResolveToCameraDirXZ(Vector3 origin, Vector3? camWorldPos, out bool hasCam)
        {
            hasCam = false;
            if (!camWorldPos.HasValue) return Vector2.Zero;
            var dx = camWorldPos.Value.X - origin.X;
            var dz = camWorldPos.Value.Z - origin.Z;
            var d2 = dx * dx + dz * dz;
            if (d2 < 0.04f) return Vector2.Zero;
            hasCam = true;
            var inv = 1f / MathF.Sqrt(d2);
            return new Vector2(dx * inv, dz * inv);
        }

        private void EmitDoors(
            EnterableBuildingProxy p, Basis bRot, float cutBlend, bool hasKitWorld,
            bool directionalCut, Vector2 toCamXZ,
            ref int fCur, ref int dCur, ref int rdCur, ref int detCur, ref int plankDet)
        {
            var cutaway = cutBlend > 0.35f;
            for (var i = 0; i < p.Doors.Count; i++)
            {
                var d = p.Doors[i];
                var interacted = d.State != EnterableDoorState.Closed || d.PlankCount > 0 || MathF.Abs(d.CurrentAngleRad) > 0.02f;
                if (hasKitWorld && !interacted) continue;

                var dRot = bRot * Basis.FromEuler(new Vector3(0f, d.LocalYawRad, 0f));
                var outDir = dRot * Vector3.Forward;
                var lowerForCam = cutaway && directionalCut && (outDir.X * toCamXZ.X + outDir.Z * toCamXZ.Y) > 0.12f;
                var frameH = lowerForCam ? ForegroundCutawaySillM : DoorLeafHeightM;
                var leafW = MathF.Min(DoorLeafWidthM, MathF.Max(0.82f, d.WidthM - 0.04f));
                var hw = leafW * 0.5f;
                if (!hasKitWorld)
                {
                    EmitBox(_frameMesh, MaxFrameInstances, ref fCur, dRot, d.WorldPos, new Vector3(-hw - 0.05f, frameH * 0.5f, 0f), new Vector3(0.10f, frameH, 0.24f), ColFrame);
                    EmitBox(_frameMesh, MaxFrameInstances, ref fCur, dRot, d.WorldPos, new Vector3(hw + 0.05f, frameH * 0.5f, 0f), new Vector3(0.10f, frameH, 0.24f), ColFrame);
                    if (!lowerForCam)
                        EmitBox(_frameMesh, MaxFrameInstances, ref fCur, dRot, d.WorldPos, new Vector3(0f, frameH + 0.06f, 0f), new Vector3(leafW + 0.20f, 0.12f, 0.24f), ColFrame);
                }

                EmitDoorLeaf(d, dRot, leafW, frameH, ref dCur, ref rdCur, ref detCur);
                EmitPlanks(dRot, d.WorldPos, leafW + 0.16f, 0.42f, 0.30f, d.PlankCount, ref detCur, ref plankDet);
            }
        }

        private void EmitDoorLeaf(
            EnterableDoorRecord d, Basis dRot, float leafW, float frameH,
            ref int dCur, ref int rdCur, ref int detCur)
        {
            var hw = leafW * 0.5f;
            if (d.State == EnterableDoorState.Broken)
            {
                EmitBox(_doorMesh, MaxDoorInstances, ref dCur, dRot, d.WorldPos, new Vector3(-hw * 0.6f, 0.20f, 0.18f), new Vector3(0.32f, 0.40f, DoorLeafThickM), ColDoorBroken);
                return;
            }

            // Always swing INWARD (+Z in local door space via negative yaw) so an open door never protrudes into the yard.
            var inwardAngle = -MathF.Abs(d.CurrentAngleRad);
            var hingeWorld = d.WorldPos + dRot * new Vector3(-hw, 0f, 0f);
            var swingRot = dRot * Basis.FromEuler(new Vector3(0f, inwardAngle, 0f));
            var leafH = MathF.Min(DoorLeafHeightM, frameH);
            if (_realDoorMesh != null && rdCur < MaxDoorInstances)
            {
                var fit = GodotPackGlbCache.ComputeFitScale(_realDoorBounds, new Vector3(leafW, leafH, DoorLeafThickM));
                var leafWorld = hingeWorld + swingRot * new Vector3(hw, 0f, 0f);
                _realDoorMesh.SetInstanceTransform(rdCur++, new Transform3D(swingRot * Basis.FromScale(fit), leafWorld));
            }
            else
            {
                var leafCol = d.State switch
                {
                    EnterableDoorState.Open => ColDoorOpen,
                    EnterableDoorState.Locked => ColDoorLocked,
                    _ => ColDoorClosed
                };
                EmitBox(_doorMesh, MaxDoorInstances, ref dCur, swingRot, hingeWorld, new Vector3(hw, leafH * 0.5f, 0f), new Vector3(leafW, leafH, DoorLeafThickM), leafCol);
            }

            if (d.State == EnterableDoorState.Locked)
                EmitBox(_detailMesh, MaxDetailInstances, ref detCur, swingRot, hingeWorld, new Vector3(leafW - 0.12f, leafH * 0.48f, 0.06f), new Vector3(0.08f, 0.15f, 0.05f), ColBrassLock);
        }

        private void EmitWindows(
            EnterableBuildingProxy p, Basis bRot, float cutBlend, bool hasKitWorld,
            ref int fCur, ref int detCur, ref int plankDet)
        {
            var cutaway = cutBlend > 0.35f;
            for (var i = 0; i < p.Windows.Count; i++)
            {
                var w = p.Windows[i];
                if (hasKitWorld && w.State == EnterableWindowState.Intact && w.PlankCount == 0) continue;
                var wRot = bRot * Basis.FromEuler(new Vector3(0f, w.LocalYawRad, 0f));
                if (!hasKitWorld)
                    EmitBox(_frameMesh, MaxFrameInstances, ref fCur, wRot, w.WorldPos, new Vector3(0f, w.SillY, 0f), new Vector3(w.WidthM + 0.16f, 0.09f, 0.26f), ColFrame);

                if (w.State == EnterableWindowState.Intact && !cutaway && !hasKitWorld)
                {
                    EmitBox(_detailMesh, MaxDetailInstances, ref detCur, wRot, w.WorldPos, new Vector3(0f, w.SillY + w.HeightM * 0.5f, 0f), new Vector3(w.WidthM - 0.08f, w.HeightM - 0.08f, 0.04f), ColGlassIntact);
                    EmitBox(_frameMesh, MaxFrameInstances, ref fCur, wRot, w.WorldPos, new Vector3(0f, w.SillY + w.HeightM * 0.5f, 0.02f), new Vector3(0.04f, w.HeightM - 0.06f, 0.05f), ColFrame);
                }
                else if (w.State == EnterableWindowState.Smashed && w.GlassShardDanger)
                {
                    EmitSmashedWindowTeeth(wRot, w, ref detCur);
                }

                EmitPlanks(wRot, w.WorldPos, w.WidthM + 0.16f, w.SillY + 0.16f, 0.24f, w.PlankCount, ref detCur, ref plankDet);
            }
        }

        private void EmitSmashedWindowTeeth(Basis wRot, EnterableWindowRecord w, ref int detCur)
        {
            EmitBox(_detailMesh, MaxDetailInstances, ref detCur, wRot, w.WorldPos, new Vector3(0f, 0.03f, 0.36f), new Vector3(w.WidthM * 0.88f, 0.025f, 0.48f), ColGlassShards);
            var toothRotL = wRot * Basis.FromEuler(new Vector3(0f, 0f, 0.34f));
            var toothRotR = wRot * Basis.FromEuler(new Vector3(0f, 0f, -0.38f));
            EmitBox(_detailMesh, MaxDetailInstances, ref detCur, toothRotL, w.WorldPos, new Vector3(-w.WidthM * 0.34f, w.SillY + 0.12f, 0.02f), new Vector3(0.18f, 0.20f, 0.03f), ColGlassTooth);
            EmitBox(_detailMesh, MaxDetailInstances, ref detCur, toothRotR, w.WorldPos, new Vector3(w.WidthM * 0.33f, w.SillY + 0.11f, 0.02f), new Vector3(0.16f, 0.18f, 0.03f), ColGlassTooth);
        }

        private void EmitPlanks(
            Basis rot, Vector3 origin, float spanW, float baseY, float stepY,
            int count, ref int detCur, ref int plankDet)
        {
            if (count <= 0) return;
            var nailHalfX = spanW * 0.43f;
            for (var k = 0; k < count; k++)
            {
                var tilt = (k % 2 == 0 ? 0.052f : -0.058f) * (1f + k * 0.08f);
                var xJitter = (k % 2 == 0 ? -0.025f : 0.025f);
                var y = baseY + k * stepY;
                var pRot = rot * Basis.FromEuler(new Vector3(0f, 0f, tilt));
                var col = (k % 3) switch { 0 => ColPlankLight, 1 => ColPlankMid, _ => ColPlankDark };
                var boardW = spanW * (0.96f + (k % 2) * 0.06f);

                EmitBox(_detailMesh, MaxDetailInstances, ref detCur, pRot, origin, new Vector3(xJitter, y, 0.13f), new Vector3(boardW, 0.15f, 0.052f), col);
                EmitBox(_detailMesh, MaxDetailInstances, ref detCur, pRot, origin, new Vector3(-nailHalfX, y, 0.162f), new Vector3(0.032f, 0.032f, 0.022f), ColNailIron);
                EmitBox(_detailMesh, MaxDetailInstances, ref detCur, pRot, origin, new Vector3(nailHalfX, y, 0.162f), new Vector3(0.032f, 0.032f, 0.022f), ColNailIron);
                plankDet += 3;
            }

            if (count >= 4)
            {
                var diagRot = rot * Basis.FromEuler(new Vector3(0f, 0f, 0.56f));
                var midY = baseY + stepY * 1.5f;
                EmitBox(_detailMesh, MaxDetailInstances, ref detCur, diagRot, origin, new Vector3(0f, midY, 0.185f), new Vector3(spanW * 1.08f, 0.13f, 0.045f), ColPlankDark);
                EmitBox(_detailMesh, MaxDetailInstances, ref detCur, diagRot, origin, new Vector3(0f, midY, 0.212f), new Vector3(0.036f, 0.036f, 0.024f), ColNailIron);
                plankDet += 2;
            }
        }

        private MultiMesh CreatePool(string name, int capacity, float roughness, out MultiMeshInstance3D mmi)
        {
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = capacity,
                VisibleInstanceCount = 0,
                Mesh = new BoxMesh { Size = Vector3.One }
            };
            mmi = new MultiMeshInstance3D
            {
                Name = name,
                Multimesh = mm,
                CustomAabb = WorldBoundsAabb,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                VisibilityRangeEnd = 75f,
                Visible = false,
                MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = roughness }
            };
            _root.AddChild(mmi);
            return mm;
        }

        private static void EmitBox(
            MultiMesh mm, int cap, ref int cursor, Basis rot, Vector3 origin, Vector3 localPos, Vector3 size, Color col)
        {
            if (cursor >= cap) return;
            mm.SetInstanceTransform(cursor, new Transform3D(rot * Basis.FromScale(size), origin + rot * localPos));
            mm.SetInstanceColor(cursor, col.SrgbToLinear());
            cursor++;
        }
    }
}
