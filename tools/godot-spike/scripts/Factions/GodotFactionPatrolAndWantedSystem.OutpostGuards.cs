// GodotFactionPatrolAndWantedSystem.OutpostGuards.cs — Animated perimeter guards carrying weapons
// around all 4 dressed military/faction outposts, swaying multi-part faction banners, and flickering
// perimeter watch-torches with pooled shadowless OmniLight3D glow (CastShadow=Off, .SrgbToLinear()).

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotFactionPatrolAndWantedSystem
    {
        private const int MaxGuardPartBoxes = 512;
        private const int MaxActiveTorchLights = 2;

        private sealed class OutpostPerimeterGuard
        {
            public int OutpostIndex;
            public string FactionId = FactionRoster.Government;
            public Vector2[] Route = Array.Empty<Vector2>();
            public int WaypointIdx;
            public Vector2 PositionXZ;
            public float YawRad;
            public float WalkPhase;
            public float ScanPauseSec;
            public float SpeedMps = 2.35f;
            public bool Alerted;
        }

        private readonly List<OutpostPerimeterGuard> _outpostGuards = new(20);
        private readonly List<Vector3> _torchPositions = new(16);
        private readonly List<OmniLight3D> _torchLights = new(MaxActiveTorchLights);

        private MultiMesh _guardPartsMm;
        private MultiMeshInstance3D _guardPartsNode;
        private int _guardPartIdx;

        public int OutpostPerimeterGuardCount => _outpostGuards.Count;
        public int OutpostTorchCount => _torchPositions.Count;
        public int ActiveTorchLightCount => _torchLights.Count;

        public bool AllTorchLightsShadowless()
        {
            for (var i = 0; i < _torchLights.Count; i++)
                if (GodotObject.IsInstanceValid(_torchLights[i]) && _torchLights[i].ShadowEnabled)
                    return false;
            return true;
        }

        private void InitializeOutpostGuardsAndTorches(Node3D parent)
        {
            DisposeOutpostGuardsAndTorches();
            SeedOutpostPerimeterGuards();
            SeedOutpostTorches();
            BuildGuardPartsMultiMesh(parent);
            BuildPooledTorchLights(parent);
        }

        private void DisposeOutpostGuardsAndTorches()
        {
            _outpostGuards.Clear();
            _torchPositions.Clear();
            if (_guardPartsNode != null && GodotObject.IsInstanceValid(_guardPartsNode))
                _guardPartsNode.QueueFree();
            _guardPartsNode = null;
            _guardPartsMm = null;
            for (var i = 0; i < _torchLights.Count; i++)
                if (_torchLights[i] != null && GodotObject.IsInstanceValid(_torchLights[i]))
                    _torchLights[i].QueueFree();
            _torchLights.Clear();
        }

        private void SeedOutpostPerimeterGuards()
        {
            for (var i = 0; i < _outposts.Count; i++)
            {
                var op = _outposts[i];
                var count = Math.Clamp(op.GuardCount, 2, 6);
                var route = BuildOutpostPerimeterRoute(op.CenterXZ, i);
                for (var g = 0; g < count; g++)
                {
                    var startIdx = g % route.Length;
                    var nextIdx = (startIdx + 1) % route.Length;
                    var frac = (g / (float)count) * 0.45f;
                    var pos = route[startIdx].Lerp(route[nextIdx], frac);
                    var dir = (route[nextIdx] - route[startIdx]).Normalized();
                    _outpostGuards.Add(new OutpostPerimeterGuard
                    {
                        OutpostIndex = i,
                        FactionId = op.FactionId,
                        Route = route,
                        WaypointIdx = nextIdx,
                        PositionXZ = pos,
                        YawRad = MathF.Atan2(dir.X, dir.Y),
                        WalkPhase = g * 1.45f + i * 0.7f,
                        SpeedMps = 2.15f + (g % 3) * 0.22f
                    });
                }
            }
        }

        private static Vector2[] BuildOutpostPerimeterRoute(Vector2 c, int idx)
        {
            var rx = 9.4f + (idx % 2) * 0.9f;
            var rz = 8.4f + ((idx + 1) % 2) * 0.8f;
            return new[]
            {
                c + new Vector2(-rx, rz),
                c + new Vector2(0f, rz + 1.4f),
                c + new Vector2(rx, rz),
                c + new Vector2(rx + 1.0f, -rz * 0.7f),
                c + new Vector2(0f, -rz - 0.8f),
                c + new Vector2(-rx - 0.8f, -rz * 0.7f)
            };
        }

        private void SeedOutpostTorches()
        {
            for (var i = 0; i < _outposts.Count; i++)
            {
                var op = _outposts[i];
                var cx = op.CenterXZ.X;
                var cz = op.CenterXZ.Y;
                AddTorchPos(cx - 2.35f, cz + 5.35f);
                AddTorchPos(cx + 2.35f, cz + 5.35f);
                AddTorchPos(cx + 0.4f, cz - 2.55f);
            }
        }

        private void AddTorchPos(float wx, float wz)
        {
            _torchPositions.Add(new Vector3(wx, SampleTerrainY(wx, wz) + 2.18f, wz));
        }

        private void BuildGuardPartsMultiMesh(Node3D parent)
        {
            if (parent == null) return;
            _guardPartsMm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = MaxGuardPartBoxes,
                VisibleInstanceCount = 0,
                Mesh = new BoxMesh { Size = Vector3.One }
            };
            RenderingServer.MultimeshSetCustomAabb(_guardPartsMm.GetRid(), WorldBoundsAabb);
            _guardPartsNode = new MultiMeshInstance3D
            {
                Name = "ZomberaFactionGuardsAndTorches",
                Multimesh = _guardPartsMm,
                CustomAabb = WorldBoundsAabb,
                ExtraCullMargin = 16384f,
                IgnoreOcclusionCulling = true,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D
                {
                    VertexColorUseAsAlbedo = true,
                    Roughness = 0.76f,
                    Metallic = 0.16f
                }
            };
            parent.AddChild(_guardPartsNode);
        }

        private void BuildPooledTorchLights(Node3D parent)
        {
            if (parent == null) return;
            for (var i = 0; i < MaxActiveTorchLights; i++)
            {
                var light = new OmniLight3D
                {
                    Name = $"OutpostTorchLight_{i}",
                    ShadowEnabled = false,
                    LightColor = new Color(1.0f, 0.62f, 0.24f),
                    LightEnergy = 1.65f,
                    OmniRange = 14.5f,
                    OmniAttenuation = 1.45f,
                    Visible = false
                };
                parent.AddChild(light);
                _torchLights.Add(light);
            }
        }

        private void TickOutpostGuards(float dt, Vector2 playerXZ)
        {
            var lawWanted = _wanted.WantedLevel > 0 && !_wanted.IsImprisoned;
            for (var i = 0; i < _outpostGuards.Count; i++)
                StepPerimeterGuard(_outpostGuards[i], dt, playerXZ, lawWanted);
        }

        private void StepPerimeterGuard(OutpostPerimeterGuard g, float dt, Vector2 playerXZ, bool lawWanted)
        {
            var toPlayer = playerXZ - g.PositionXZ;
            var distPlayer = toPlayer.Length();
            var hostile = (g.FactionId == FactionRoster.Government && lawWanted && distPlayer < 32f)
                || (g.FactionId == FactionRoster.Bandits && distPlayer < 26f);
            g.Alerted = hostile;

            if (hostile && distPlayer > 0.2f)
            {
                g.YawRad = MathF.Atan2(toPlayer.X, toPlayer.Y);
                g.WalkPhase += dt * 2.2f;
                return;
            }
            if (g.ScanPauseSec > 0f)
            {
                g.ScanPauseSec = MathF.Max(0f, g.ScanPauseSec - dt);
                g.YawRad += MathF.Sin(_simClockSec * 1.4f + g.OutpostIndex) * dt * 0.45f;
                return;
            }

            var target = g.Route[g.WaypointIdx % g.Route.Length];
            var delta = target - g.PositionXZ;
            var dist = delta.Length();
            if (dist < 0.65f)
            {
                g.WaypointIdx = (g.WaypointIdx + 1) % g.Route.Length;
                g.ScanPauseSec = 1.15f;
                return;
            }
            var dir = delta / dist;
            g.PositionXZ += dir * MathF.Min(dist, g.SpeedMps * dt);
            g.YawRad = MathF.Atan2(dir.X, dir.Y);
            g.WalkPhase += dt * g.SpeedMps * 2.9f;
        }

        private void SyncAnimatedGuardsAndTorches(Vector3 playerPos)
        {
            if (_guardPartsMm == null) return;
            _guardPartIdx = 0;

            for (var i = 0; i < _outpostGuards.Count; i++)
            {
                var g = _outpostGuards[i];
                var y = SampleTerrainY(g.PositionXZ.X, g.PositionXZ.Y);
                var stride = g.ScanPauseSec > 0f || g.Alerted ? 0f : MathF.Sin(g.WalkPhase);
                EmitArticulatedGuard(new Vector3(g.PositionXZ.X, y, g.PositionXZ.Y), g.YawRad, g.FactionId, stride, g.Alerted);
            }

            for (var i = 0; i < _patrols.Count; i++)
            {
                var sq = _patrols[i];
                if (sq.IsCruiser) continue;
                EmitFootPatrolArticulated(sq);
            }

            EmitDynamicBannersAndTorches();
            _guardPartsMm.VisibleInstanceCount = _guardPartIdx;
            UpdateNearestTorchLights(playerPos);
        }

        private void EmitFootPatrolArticulated(RoamingPatrolSquad sq)
        {
            var cos = MathF.Cos(sq.YawRad);
            var sin = MathF.Sin(sq.YawRad);
            var alerted = sq.State != PatrolSquadState.Patrol;
            for (var m = 0; m < sq.MemberOffsets.Length; m++)
            {
                var off = sq.MemberOffsets[m];
                var wx = sq.PositionXZ.X + off.X * cos + off.Y * sin;
                var wz = sq.PositionXZ.Y - off.X * sin + off.Y * cos;
                var y = SampleTerrainY(wx, wz);
                var stride = MathF.Sin(_simClockSec * (sq.SpeedMps * 2.5f) + m * 1.9f);
                EmitArticulatedGuard(new Vector3(wx, y, wz), sq.YawRad, sq.FactionId, stride, alerted);
            }
        }

        private void EmitArticulatedGuard(Vector3 feetPos, float yawRad, string factionId, float stride, bool aiming)
        {
            var rot = new Basis(Vector3.Up, yawRad);
            var facCol = FactionRoster.GetBannerColor(factionId);
            var uniform = facCol.Darkened(0.38f);
            var pants = new Color(0.16f, 0.17f, 0.20f);
            var skin = new Color(0.82f, 0.70f, 0.59f);
            var metal = new Color(0.12f, 0.13f, 0.15f);
            var bob = MathF.Abs(stride) * 0.045f;

            // Articulated striding legs
            var legSwing = stride * 0.24f;
            PushGuardPart(rot, feetPos + rot * new Vector3(-0.14f, 0.42f, legSwing), new Vector3(0.18f, 0.80f, 0.20f), pants);
            PushGuardPart(rot, feetPos + rot * new Vector3(0.14f, 0.42f, -legSwing), new Vector3(0.18f, 0.80f, 0.20f), pants);

            // Torso + distinct faction tactical vest / shoulder band
            PushGuardPart(rot, feetPos + new Vector3(0f, 1.12f + bob, 0f), new Vector3(0.46f, 0.64f, 0.28f), uniform);
            PushGuardPart(rot, feetPos + rot * new Vector3(0f, 1.24f + bob, 0.02f), new Vector3(0.50f, 0.22f, 0.31f), facCol);

            // Head + faction headgear (helmet/cap/mask)
            PushGuardPart(rot, feetPos + new Vector3(0f, 1.62f + bob, 0f), new Vector3(0.28f, 0.28f, 0.28f), skin);
            var hatCol = factionId == FactionRoster.Bandits ? new Color(0.22f, 0.08f, 0.09f) : facCol.Darkened(0.22f);
            PushGuardPart(rot, feetPos + new Vector3(0f, 1.77f + bob, 0f), new Vector3(0.32f, 0.11f, 0.34f), hatCol);

            // Carried rifle / carbine (raised forward when alerted/pursuing, ready sling when patrolling)
            var weaponPitch = aiming ? 0f : -0.34f;
            var weaponYaw = aiming ? 0f : -0.38f;
            var wRot = rot * new Basis(Vector3.Up, weaponYaw) * new Basis(Vector3.Right, weaponPitch);
            var wOffset = aiming ? new Vector3(0.20f, 1.32f + bob, 0.38f) : new Vector3(0.22f, 1.12f + bob, 0.26f);
            PushGuardPart(wRot, feetPos + rot * wOffset, new Vector3(0.08f, 0.12f, 0.82f), metal);
            PushGuardPart(wRot, feetPos + rot * (wOffset + new Vector3(0f, -0.09f, 0.08f)), new Vector3(0.06f, 0.14f, 0.08f), new Color(0.24f, 0.20f, 0.16f));
        }

        private void EmitDynamicBannersAndTorches()
        {
            for (var i = 0; i < _outposts.Count; i++)
            {
                var op = _outposts[i];
                var y = SampleTerrainY(op.CenterXZ.X, op.CenterXZ.Y);
                var sway = MathF.Sin(_simClockSec * 2.6f + i * 1.3f) * 0.24f;
                var bRot = new Basis(Vector3.Up, sway);
                var trim = op.FactionId == FactionRoster.Bandits ? new Color(0.95f, 0.82f, 0.22f) : new Color(0.92f, 0.91f, 0.86f);
                var polePos = new Vector3(op.CenterXZ.X + 0.4f, y + 4.85f, op.CenterXZ.Y - 3.6f);
                PushGuardPart(bRot, polePos + bRot * new Vector3(1.05f, 0f, 0f), new Vector3(2.1f, 1.12f, 0.07f), op.BannerColor);
                PushGuardPart(bRot, polePos + bRot * new Vector3(1.05f, 0f, 0.05f), new Vector3(1.75f, 0.24f, 0.04f), trim);

                // Campfire animated core flame
                var flick = 0.85f + 0.22f * MathF.Sin(_simClockSec * 9.5f + i * 2.1f);
                PushGuardPart(Basis.Identity, op.CampfirePos + new Vector3(0f, 0.48f * flick, 0f),
                    new Vector3(0.42f * flick, 0.62f * flick, 0.42f * flick), new Color(1.0f, 0.56f, 0.16f));
            }

            for (var i = 0; i < _torchPositions.Count; i++)
            {
                var p = _torchPositions[i];
                var f = 0.86f + 0.20f * MathF.Sin(_simClockSec * 11.2f + i * 1.7f);
                PushGuardPart(Basis.Identity, p + new Vector3(0f, 0.14f * f, 0f),
                    new Vector3(0.22f * f, 0.36f * f, 0.22f * f), new Color(1.0f, 0.66f, 0.18f));
            }
        }

        private void UpdateNearestTorchLights(Vector3 playerPos)
        {
            if (_torchLights.Count == 0 || _outposts.Count == 0) return;
            var bestA = -1; var bestB = -1;
            var dA = float.MaxValue; var dB = float.MaxValue;
            for (var i = 0; i < _outposts.Count; i++)
            {
                var d = _outposts[i].CampfirePos.DistanceSquaredTo(playerPos);
                if (d < dA) { bestB = bestA; dB = dA; bestA = i; dA = d; }
                else if (d < dB) { bestB = i; dB = d; }
            }
            ApplyTorchLightSlot(0, bestA);
            ApplyTorchLightSlot(1, bestB);
        }

        private void ApplyTorchLightSlot(int slot, int outpostIdx)
        {
            if (slot >= _torchLights.Count) return;
            var light = _torchLights[slot];
            if (light == null || !GodotObject.IsInstanceValid(light)) return;
            if (outpostIdx < 0 || outpostIdx >= _outposts.Count) { light.Visible = false; return; }
            var op = _outposts[outpostIdx];
            light.GlobalPosition = op.CampfirePos + new Vector3(0f, 1.35f, 0f);
            light.LightEnergy = 1.55f + 0.25f * MathF.Sin(_simClockSec * 8.4f + slot * 2.3f);
            light.ShadowEnabled = false;
            light.Visible = true;
        }

        private void PushGuardPart(Basis rot, Vector3 pos, Vector3 size, Color col)
        {
            if (_guardPartIdx >= MaxGuardPartBoxes) return;
            _guardPartsMm.SetInstanceTransform(_guardPartIdx, new Transform3D(rot * Basis.FromScale(size), pos));
            _guardPartsMm.SetInstanceColor(_guardPartIdx, col.SrgbToLinear());
            _guardPartIdx++;
        }
    }
}
