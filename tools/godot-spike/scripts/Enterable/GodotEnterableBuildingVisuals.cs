// GodotEnterableBuildingVisuals.cs — Zero-allocation pooled MultiMesh visuals for G31
// enterable building cutaway interior walls, hinged doors (smooth 90-deg pivot), window frames,
// intact/shattered glass, and 1-4 timber barricade planks. All MultiMesh colors use .SrgbToLinear().

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class GodotEnterableBuildingVisuals
    {
        private const int MaxFrameInstances = 256;
        private const int MaxDoorInstances = 64;
        private const int MaxDetailInstances = 256;
        private const float WallCutHeightM = 1.25f;

        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));
        private static readonly Color ColCutWall = new(0.68f, 0.65f, 0.60f);
        private static readonly Color ColFrame = new(0.24f, 0.21f, 0.18f);
        private static readonly Color ColDoorClosed = new(0.46f, 0.30f, 0.19f);
        private static readonly Color ColDoorOpen = new(0.54f, 0.37f, 0.24f);
        private static readonly Color ColDoorLocked = new(0.32f, 0.35f, 0.40f);
        private static readonly Color ColDoorBroken = new(0.24f, 0.17f, 0.13f);
        private static readonly Color ColPlank = new(0.64f, 0.48f, 0.28f);
        private static readonly Color ColGlassIntact = new(0.46f, 0.68f, 0.80f);
        private static readonly Color ColGlassShards = new(0.76f, 0.88f, 0.96f);

        private static readonly string[] WoodDoorGlbCandidates =
        {
            "doors/wood_door_01.glb", "doors/wood_door_02.glb", "doors/wood_door_03.glb"
        };

        private Node3D _root;
        private MultiMesh _frameMesh, _doorMesh, _realDoorMesh, _detailMesh;
        private Aabb _realDoorBounds;

        public bool HasRealWoodDoorGlb => _realDoorMesh != null;

        public void Initialize(Node3D parent)
        {
            if (parent == null || _root != null) return;
            _root = new Node3D { Name = "EnterableBuildingVisuals" };
            parent.AddChild(_root);

            _frameMesh = CreatePool("EnterableFrames", MaxFrameInstances, 0.82f);
            _doorMesh = CreatePool("EnterableDoors", MaxDoorInstances, 0.72f);
            _detailMesh = CreatePool("EnterablePlanksGlass", MaxDetailInstances, 0.55f);

            var woodDoor = GodotPackGlbCache.TryLoadFirstExisting("urban-packs", WoodDoorGlbCandidates);
            if (woodDoor.HasValue)
            {
                _realDoorBounds = woodDoor.Value.Bounds;
                _realDoorMesh = GodotPackGlbCache.CreateGroundedBatch(_root, "EnterableWoodDoorsGlb", woodDoor.Value, MaxDoorInstances, out _);
            }
        }

        public void SyncProxies(IReadOnlyList<EnterableBuildingProxy> proxies)
        {
            if (_root == null || _frameMesh == null) return;
            int fCur = 0, dCur = 0, rdCur = 0, detCur = 0;
            for (var i = 0; i < proxies.Count; i++)
            {
                var p = proxies[i];
                var bRot = Basis.FromEuler(new Vector3(0f, -p.YawRad, 0f));
                if (p.RoofCutawayActive) EmitCutawayWalls(p, bRot, ref fCur);
                EmitDoors(p, bRot, ref fCur, ref dCur, ref rdCur, ref detCur);
                EmitWindows(p, bRot, ref fCur, ref detCur);
            }
            _frameMesh.VisibleInstanceCount = Math.Min(fCur, MaxFrameInstances);
            _doorMesh.VisibleInstanceCount = Math.Min(dCur, MaxDoorInstances);
            if (_realDoorMesh != null) _realDoorMesh.VisibleInstanceCount = Math.Min(rdCur, MaxDoorInstances);
            _detailMesh.VisibleInstanceCount = Math.Min(detCur, MaxDetailInstances);
        }

        public void Dispose()
        {
            if (_root != null && GodotObject.IsInstanceValid(_root))
            {
                _root.GetParent()?.RemoveChild(_root);
                _root.QueueFree();
            }
            _root = null; _frameMesh = null; _doorMesh = null; _realDoorMesh = null; _detailMesh = null;
        }

        private void EmitCutawayWalls(EnterableBuildingProxy p, Basis bRot, ref int fCur)
        {
            var hw = p.WidthM * 0.5f; var hd = p.DepthM * 0.5f;
            const float wt = 0.20f;
            var wy = 0.14f + WallCutHeightM * 0.5f;
            EmitBox(_frameMesh, MaxFrameInstances, ref fCur, bRot, p.Origin, new Vector3(0f, 0.08f, 0f), new Vector3(p.WidthM - 0.12f, 0.12f, p.DepthM - 0.12f), new Color(0.42f, 0.39f, 0.35f));
            EmitBox(_frameMesh, MaxFrameInstances, ref fCur, bRot, p.Origin, new Vector3(-hw + wt * 0.5f, wy, 0f), new Vector3(wt, WallCutHeightM, p.DepthM), ColCutWall);
            EmitBox(_frameMesh, MaxFrameInstances, ref fCur, bRot, p.Origin, new Vector3(hw - wt * 0.5f, wy, 0f), new Vector3(wt, WallCutHeightM, p.DepthM), ColCutWall);
            var segW = MathF.Max(0.8f, (p.WidthM - 1.4f) * 0.5f);
            EmitBox(_frameMesh, MaxFrameInstances, ref fCur, bRot, p.Origin, new Vector3(-hw + segW * 0.5f, wy, -hd + wt * 0.5f), new Vector3(segW, WallCutHeightM, wt), ColCutWall);
            EmitBox(_frameMesh, MaxFrameInstances, ref fCur, bRot, p.Origin, new Vector3(hw - segW * 0.5f, wy, -hd + wt * 0.5f), new Vector3(segW, WallCutHeightM, wt), ColCutWall);
            EmitBox(_frameMesh, MaxFrameInstances, ref fCur, bRot, p.Origin, new Vector3(-hw + segW * 0.5f, wy, hd - wt * 0.5f), new Vector3(segW, WallCutHeightM, wt), ColCutWall);
            EmitBox(_frameMesh, MaxFrameInstances, ref fCur, bRot, p.Origin, new Vector3(hw - segW * 0.5f, wy, hd - wt * 0.5f), new Vector3(segW, WallCutHeightM, wt), ColCutWall);
        }

        private void EmitDoors(EnterableBuildingProxy p, Basis bRot, ref int fCur, ref int dCur, ref int rdCur, ref int detCur)
        {
            for (var i = 0; i < p.Doors.Count; i++)
            {
                var d = p.Doors[i];
                var dRot = bRot * Basis.FromEuler(new Vector3(0f, d.LocalYawRad, 0f));
                var frameH = p.RoofCutawayActive ? MathF.Min(d.HeightM, WallCutHeightM + 0.15f) : d.HeightM;
                var hw = d.WidthM * 0.5f;
                EmitBox(_frameMesh, MaxFrameInstances, ref fCur, dRot, d.WorldPos, new Vector3(-hw - 0.05f, frameH * 0.5f, 0f), new Vector3(0.10f, frameH, 0.24f), ColFrame);
                EmitBox(_frameMesh, MaxFrameInstances, ref fCur, dRot, d.WorldPos, new Vector3(hw + 0.05f, frameH * 0.5f, 0f), new Vector3(0.10f, frameH, 0.24f), ColFrame);
                if (!p.RoofCutawayActive)
                    EmitBox(_frameMesh, MaxFrameInstances, ref fCur, dRot, d.WorldPos, new Vector3(0f, frameH + 0.06f, 0f), new Vector3(d.WidthM + 0.20f, 0.12f, 0.24f), ColFrame);

                if (d.State != EnterableDoorState.Broken)
                {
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
                            EnterableDoorState.Barricaded => ColDoorClosed,
                            _ => ColDoorClosed
                        };
                        EmitBox(_doorMesh, MaxDoorInstances, ref dCur, swingRot, hingeWorld, new Vector3(hw, frameH * 0.5f, 0f), new Vector3(d.WidthM - 0.04f, frameH - 0.04f, 0.08f), leafCol);
                    }
                }
                else
                {
                    EmitBox(_doorMesh, MaxDoorInstances, ref dCur, dRot, d.WorldPos, new Vector3(-hw * 0.6f, 0.22f, 0.18f), new Vector3(0.32f, 0.40f, 0.08f), ColDoorBroken);
                }

                EmitPlanks(dRot, d.WorldPos, d.WidthM + 0.14f, 0.45f, 0.28f, d.PlankCount, ref detCur);
            }
        }

        private void EmitWindows(EnterableBuildingProxy p, Basis bRot, ref int fCur, ref int detCur)
        {
            for (var i = 0; i < p.Windows.Count; i++)
            {
                var w = p.Windows[i];
                var wRot = bRot * Basis.FromEuler(new Vector3(0f, w.LocalYawRad, 0f));
                EmitBox(_frameMesh, MaxFrameInstances, ref fCur, wRot, w.WorldPos, new Vector3(0f, w.SillY, 0f), new Vector3(w.WidthM + 0.16f, 0.09f, 0.26f), ColFrame);

                if (w.State == EnterableWindowState.Intact && !p.RoofCutawayActive)
                    EmitBox(_detailMesh, MaxDetailInstances, ref detCur, wRot, w.WorldPos, new Vector3(0f, w.SillY + w.HeightM * 0.5f, 0f), new Vector3(w.WidthM - 0.08f, w.HeightM - 0.08f, 0.04f), ColGlassIntact);
                else if (w.State == EnterableWindowState.Smashed && w.GlassShardDanger)
                    EmitBox(_detailMesh, MaxDetailInstances, ref detCur, wRot, w.WorldPos, new Vector3(0f, 0.04f, 0.35f), new Vector3(w.WidthM * 0.85f, 0.03f, 0.45f), ColGlassShards);

                EmitPlanks(wRot, w.WorldPos, w.WidthM + 0.14f, w.SillY + 0.18f, 0.22f, w.PlankCount, ref detCur);
            }
        }

        private void EmitPlanks(Basis rot, Vector3 origin, float spanW, float baseY, float stepY, int count, ref int detCur)
        {
            for (var k = 0; k < count; k++)
            {
                var tilt = (k % 2 == 0 ? 0.04f : -0.04f);
                var pRot = rot * Basis.FromEuler(new Vector3(0f, 0f, tilt));
                EmitBox(_detailMesh, MaxDetailInstances, ref detCur, pRot, origin, new Vector3(0f, baseY + k * stepY, 0.12f), new Vector3(spanW, 0.14f, 0.05f), ColPlank);
            }
        }

        private MultiMesh CreatePool(string name, int capacity, float roughness)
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
