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
        private const int MaxDoorInstances = 64;
        private const int MaxDetailInstances = 448;
        private const float WallCutHeightM = 1.25f;

        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));
        private static readonly Color ColCutWall = new(0.68f, 0.65f, 0.60f);
        private static readonly Color ColCutRim = new(0.14f, 0.13f, 0.15f);
        private static readonly Color ColCutFloor = new(0.44f, 0.37f, 0.30f);
        private static readonly Color ColEntryMat = new(0.32f, 0.20f, 0.16f);
        private static readonly Color ColFrame = new(0.24f, 0.21f, 0.18f);
        private static readonly Color ColDoorClosed = new(0.46f, 0.30f, 0.19f);
        private static readonly Color ColDoorOpen = new(0.54f, 0.37f, 0.24f);
        private static readonly Color ColDoorLocked = new(0.32f, 0.35f, 0.40f);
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
        private Aabb _realDoorBounds;

        public bool HasRealWoodDoorGlb => _realDoorMesh != null;
        public int ActiveShardCount => _glassBurst.ActiveShardCount;
        public int TotalShardsSpawned => _glassBurst.TotalShardsSpawned;
        public int LastPlankDetailCount { get; private set; }

        public void Initialize(Node3D parent)
        {
            if (parent == null || _root != null) return;
            _root = new Node3D { Name = "EnterableBuildingVisuals" };
            parent.AddChild(_root);

            _frameMesh = CreatePool("EnterableFrames", MaxFrameInstances, 0.82f, castShadows: true);
            _doorMesh = CreatePool("EnterableDoors", MaxDoorInstances, 0.72f, castShadows: true);
            _detailMesh = CreatePool("EnterablePlanksGlass", MaxDetailInstances, 0.52f, castShadows: false);
            _glassBurst.Initialize(_root);

            var woodDoor = GodotPackGlbCache.TryLoadFirstExisting("urban-packs", WoodDoorGlbCandidates);
            if (woodDoor.HasValue)
            {
                _realDoorBounds = woodDoor.Value.Bounds;
                _realDoorMesh = GodotPackGlbCache.CreateGroundedBatch(_root, "EnterableWoodDoorsGlb", woodDoor.Value, MaxDoorInstances, out _);
            }
        }

        public void TickEffects(float dt) => _glassBurst.Tick(dt);

        public void SpawnGlassShatterBurst(Vector3 origin, Vector3 outwardDir, float windowWidthM, float groundY) =>
            _glassBurst.SpawnBurst(origin, outwardDir, windowWidthM, groundY);

        public void ResetEffects() => _glassBurst.Reset();

        public void SyncProxies(IReadOnlyList<EnterableBuildingProxy> proxies)
        {
            if (_root == null || _frameMesh == null) return;
            int fCur = 0, dCur = 0, rdCur = 0, detCur = 0, plankDet = 0;
            for (var i = 0; i < proxies.Count; i++)
            {
                var p = proxies[i];
                var bRot = Basis.FromEuler(new Vector3(0f, -p.YawRad, 0f));
                var cutBlend = p.CutawayBlend > 0.01f ? p.CutawayBlend : (p.RoofCutawayActive ? 1f : 0f);
                if (cutBlend > 0.01f) EmitCutawayWalls(p, bRot, cutBlend, ref fCur);
                EmitDoors(p, bRot, cutBlend, ref fCur, ref dCur, ref rdCur, ref detCur, ref plankDet);
                EmitWindows(p, bRot, cutBlend, ref fCur, ref detCur, ref plankDet);
            }
            LastPlankDetailCount = plankDet;
            _frameMesh.VisibleInstanceCount = Math.Min(fCur, MaxFrameInstances);
            _doorMesh.VisibleInstanceCount = Math.Min(dCur, MaxDoorInstances);
            if (_realDoorMesh != null) _realDoorMesh.VisibleInstanceCount = Math.Min(rdCur, MaxDoorInstances);
            _detailMesh.VisibleInstanceCount = Math.Min(detCur, MaxDetailInstances);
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
        }

        private void EmitCutawayWalls(EnterableBuildingProxy p, Basis bRot, float cutBlend, ref int fCur)
        {
            var smooth = cutBlend * cutBlend * (3f - 2f * cutBlend);
            var wallH = MathF.Max(0.20f, WallCutHeightM * smooth);
            var hw = p.WidthM * 0.5f; var hd = p.DepthM * 0.5f;
            const float wt = 0.20f;
            var wy = 0.14f + wallH * 0.5f;
            var rimY = 0.14f + wallH + 0.03f;

            EmitBox(_frameMesh, MaxFrameInstances, ref fCur, bRot, p.Origin, new Vector3(0f, 0.08f, 0f), new Vector3(p.WidthM - 0.12f, 0.12f, p.DepthM - 0.12f), ColCutFloor);
            EmitBox(_frameMesh, MaxFrameInstances, ref fCur, bRot, p.Origin, new Vector3(0f, 0.145f, -hd + 0.72f), new Vector3(1.15f, 0.02f, 0.70f), ColEntryMat);

            EmitWallAndRim(bRot, p.Origin, new Vector3(-hw + wt * 0.5f, wy, 0f), new Vector3(wt, wallH, p.DepthM), rimY, ref fCur);
            EmitWallAndRim(bRot, p.Origin, new Vector3(hw - wt * 0.5f, wy, 0f), new Vector3(wt, wallH, p.DepthM), rimY, ref fCur);

            var segW = MathF.Max(0.8f, (p.WidthM - 1.4f) * 0.5f);
            EmitWallAndRim(bRot, p.Origin, new Vector3(-hw + segW * 0.5f, wy, -hd + wt * 0.5f), new Vector3(segW, wallH, wt), rimY, ref fCur);
            EmitWallAndRim(bRot, p.Origin, new Vector3(hw - segW * 0.5f, wy, -hd + wt * 0.5f), new Vector3(segW, wallH, wt), rimY, ref fCur);
            EmitWallAndRim(bRot, p.Origin, new Vector3(-hw + segW * 0.5f, wy, hd - wt * 0.5f), new Vector3(segW, wallH, wt), rimY, ref fCur);
            EmitWallAndRim(bRot, p.Origin, new Vector3(hw - segW * 0.5f, wy, hd - wt * 0.5f), new Vector3(segW, wallH, wt), rimY, ref fCur);
        }

        private void EmitWallAndRim(Basis bRot, Vector3 origin, Vector3 wallPos, Vector3 wallSize, float rimY, ref int fCur)
        {
            EmitBox(_frameMesh, MaxFrameInstances, ref fCur, bRot, origin, wallPos, wallSize, ColCutWall);
            EmitBox(_frameMesh, MaxFrameInstances, ref fCur, bRot, origin, new Vector3(wallPos.X, rimY, wallPos.Z), new Vector3(wallSize.X + 0.04f, 0.06f, wallSize.Z + 0.04f), ColCutRim);
        }

        private void EmitDoors(
            EnterableBuildingProxy p, Basis bRot, float cutBlend,
            ref int fCur, ref int dCur, ref int rdCur, ref int detCur, ref int plankDet)
        {
            var cutaway = cutBlend > 0.35f;
            for (var i = 0; i < p.Doors.Count; i++)
            {
                var d = p.Doors[i];
                var dRot = bRot * Basis.FromEuler(new Vector3(0f, d.LocalYawRad, 0f));
                var frameH = cutaway ? MathF.Min(d.HeightM, WallCutHeightM + 0.15f) : d.HeightM;
                var hw = d.WidthM * 0.5f;
                EmitBox(_frameMesh, MaxFrameInstances, ref fCur, dRot, d.WorldPos, new Vector3(-hw - 0.05f, frameH * 0.5f, 0f), new Vector3(0.10f, frameH, 0.24f), ColFrame);
                EmitBox(_frameMesh, MaxFrameInstances, ref fCur, dRot, d.WorldPos, new Vector3(hw + 0.05f, frameH * 0.5f, 0f), new Vector3(0.10f, frameH, 0.24f), ColFrame);
                if (!cutaway)
                    EmitBox(_frameMesh, MaxFrameInstances, ref fCur, dRot, d.WorldPos, new Vector3(0f, frameH + 0.06f, 0f), new Vector3(d.WidthM + 0.20f, 0.12f, 0.24f), ColFrame);

                EmitDoorLeaf(d, dRot, hw, frameH, ref dCur, ref rdCur, ref detCur);
                EmitPlanks(dRot, d.WorldPos, d.WidthM + 0.16f, 0.42f, 0.30f, d.PlankCount, ref detCur, ref plankDet);
            }
        }

        private void EmitDoorLeaf(
            EnterableDoorRecord d, Basis dRot, float hw, float frameH,
            ref int dCur, ref int rdCur, ref int detCur)
        {
            if (d.State == EnterableDoorState.Broken)
            {
                EmitBox(_doorMesh, MaxDoorInstances, ref dCur, dRot, d.WorldPos, new Vector3(-hw * 0.6f, 0.22f, 0.18f), new Vector3(0.32f, 0.40f, 0.08f), ColDoorBroken);
                return;
            }

            var hingeWorld = d.WorldPos + dRot * new Vector3(-hw, 0f, 0f);
            var swingRot = dRot * Basis.FromEuler(new Vector3(0f, d.CurrentAngleRad, 0f));
            if (_realDoorMesh != null && rdCur < MaxDoorInstances)
            {
                var fit = GodotPackGlbCache.ComputeFitScale(_realDoorBounds, new Vector3(d.WidthM - 0.04f, frameH - 0.04f, 0.08f));
                var leafWorld = hingeWorld + swingRot * new Vector3(hw, 0.02f, 0f);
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
                EmitBox(_doorMesh, MaxDoorInstances, ref dCur, swingRot, hingeWorld, new Vector3(hw, frameH * 0.5f, 0f), new Vector3(d.WidthM - 0.04f, frameH - 0.04f, 0.08f), leafCol);
            }

            if (d.State == EnterableDoorState.Locked)
                EmitBox(_detailMesh, MaxDetailInstances, ref detCur, swingRot, hingeWorld, new Vector3(d.WidthM - 0.16f, frameH * 0.48f, 0.06f), new Vector3(0.08f, 0.15f, 0.05f), ColBrassLock);
        }

        private void EmitWindows(
            EnterableBuildingProxy p, Basis bRot, float cutBlend,
            ref int fCur, ref int detCur, ref int plankDet)
        {
            var cutaway = cutBlend > 0.35f;
            for (var i = 0; i < p.Windows.Count; i++)
            {
                var w = p.Windows[i];
                var wRot = bRot * Basis.FromEuler(new Vector3(0f, w.LocalYawRad, 0f));
                EmitBox(_frameMesh, MaxFrameInstances, ref fCur, wRot, w.WorldPos, new Vector3(0f, w.SillY, 0f), new Vector3(w.WidthM + 0.16f, 0.09f, 0.26f), ColFrame);

                if (w.State == EnterableWindowState.Intact && !cutaway)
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

        private MultiMesh CreatePool(string name, int capacity, float roughness, bool castShadows)
        {
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = capacity,
                VisibleInstanceCount = 0,
                Mesh = new BoxMesh { Size = Vector3.One }
            };
            var mmi = new MultiMeshInstance3D
            {
                Name = name,
                Multimesh = mm,
                CustomAabb = WorldBoundsAabb,
                CastShadow = castShadows ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off,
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
