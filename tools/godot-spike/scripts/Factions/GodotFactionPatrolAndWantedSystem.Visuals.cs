// GodotFactionPatrolAndWantedSystem.Visuals.cs — Outpost placement, patrol route seeding,
// batched 1-draw MultiMeshInstance3D geometry (CastShadow=Off, .SrgbToLinear()), and self-test.

using System;
using System.Collections.Generic;
using Godot;
using Zombera.Economy;
using Zombera.Wanted;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotFactionPatrolAndWantedSystem
    {
        public FactionsWantedSelfTestResult RunHeadlessSelfTest(GodotNpcDialogueOverlay overlay = null)
        {
            var outpostsOk = _outposts.Count == 4 && _outpostMm != null && _outpostMm.VisibleInstanceCount > 0;
            var basePatrols = CountBasePatrols();
            var p0Before = _patrols.Count > 0 ? _patrols[0].PositionXZ : Vector2.Zero;
            var g0Before = _outpostGuards.Count > 0 ? _outpostGuards[0].PositionXZ : Vector2.Zero;
            for (var i = 0; i < 8; i++) Tick(0.25f, new Vector3(_cityCenter.X, 0f, _cityCenter.Y));
            var patrolsMoved = _patrols.Count >= 6 && (_patrols[0].PositionXZ - p0Before).Length() > 0.25f;
            var guardsOk = _outpostGuards.Count == 16
                && (_outpostGuards[0].PositionXZ - g0Before).Length() > 0.2f
                && _guardPartsMm != null && _guardPartsMm.VisibleInstanceCount > 0
                && _torchPositions.Count == 12 && AllTorchLightsShadowless();

            var dlgOk = RunDialogueSelfTest(overlay);
            var wantedOk = RunWantedSelfTest(overlay);
            var bailOk = RunArrestAndBailSelfTest(overlay);

            var ok = outpostsOk && basePatrols == 6 && patrolsMoved && guardsOk && dlgOk && wantedOk && bailOk;
            return new FactionsWantedSelfTestResult(ok, _outposts.Count, basePatrols, dlgOk, wantedOk, bailOk);
        }

        private bool RunDialogueSelfTest(GodotNpcDialogueOverlay overlay)
        {
            var traderId = _npcs.Count > 2 ? _npcs[2].NpcId : (_npcs.Count > 0 ? _npcs[0].NpcId : "");
            if (string.IsNullOrEmpty(traderId)) return false;
            if (overlay != null)
            {
                if (!overlay.OpenDialogue(traderId)) return false;
                var r1 = overlay.SelectChoice(0);
                var r2 = overlay.SelectChoice(0);
                overlay.Close();
                return r1.Success && r2.Success && (_tradeDiscountPct > 0 || !string.IsNullOrEmpty(r2.Summary));
            }
            var step1 = ResolveDialogueChoice(traderId, "root", 0);
            var step2 = ResolveDialogueChoice(traderId, step1.NextNodeId, 0);
            return step1.Success && step2.Success;
        }

        private bool RunWantedSelfTest(GodotNpcDialogueOverlay overlay)
        {
            PayBail(allowCredit: true);
            if (!LootTheftRules.Decide(42, "", false).IsTheft) return false;
            ReportCrime(CrimeKind.ContainerTheft, "SelfTest stolen crate", _cityCenter);
            ReportCrime(CrimeKind.Assault, "SelfTest assault", _cityCenter);
            ReportCrime(CrimeKind.AssaultPolice, "SelfTest officer assault", _cityCenter);
            Tick(0.2f, new Vector3(_cityCenter.X, 0f, _cityCenter.Y));
            var midOk = _wanted.WantedLevel >= 3 && _wanted.ResponseTier >= WantedResponseTier.SWAT && _wanted.ActiveResponseUnits > 0;
            ReportCrime(CrimeKind.Murder, "SelfTest max escalation", _cityCenter);
            ReportCrime(CrimeKind.AssaultPolice, "SelfTest 5-star surge", _cityCenter);
            overlay?.UpdateHud(0.1f, new Vector3(_cityCenter.X, 0f, _cityCenter.Y), isPlaying: true, hideHud: false);
            return midOk && _wanted.WantedLevel == 5 && _wanted.ResponseTier == WantedResponseTier.NationalGuard;
        }

        private bool RunArrestAndBailSelfTest(GodotNpcDialogueOverlay overlay)
        {
            var arrested = SurrenderOrArrest(60f);
            overlay?.UpdateHud(0.1f, new Vector3(_cityCenter.X, 0f, _cityCenter.Y), isPlaying: true, hideHud: false);
            var booked = _wanted.IsImprisoned && _prisonBook.Count > 0;
            var bailed = PayBail(allowCredit: true);
            return arrested && booked && bailed && !_wanted.IsImprisoned && _wanted.WantedLevel == 0 && _wanted.BountyAmount == 0;
        }

        private void PlaceFourFactionOutposts()
        {
            var factions = new[] { FactionRoster.Government, FactionRoster.Ironhaven, FactionRoster.Traders, FactionRoster.Bandits };
            var guards = new[] { 4, 4, 3, 5 };
            var fallbackOffsets = new[] { new Vector2(46f, 22f), new Vector2(-58f, 34f), new Vector2(34f, -54f), new Vector2(-64f, -48f) };
            var cities = _scene?.Cities;

            for (var i = 0; i < 4; i++)
            {
                var city = cities != null && cities.Count > 0 ? cities[i % cities.Count] : null;
                var baseXZ = city != null ? new Vector2(city.Settlement.CenterX, city.Settlement.CenterZ) : _cityCenter;
                var offset = (city != null && i < cities.Count) ? new Vector2(42f + i * 8f, -28f + i * 14f) : fallbackOffsets[i];
                var center = baseXZ + offset;
                var campXZ = center + new Vector2(0f, 3.5f);
                var setName = string.IsNullOrWhiteSpace(city?.Settlement.Name) ? $"Sector {i + 1}" : city.Settlement.Name;

                var op = new FactionOutpostDescriptor
                {
                    OutpostId = $"OUTPOST-{i + 1}", FactionId = factions[i], SettlementName = setName,
                    CenterXZ = center, GuardCount = guards[i], BannerColor = FactionRoster.GetBannerColor(factions[i]),
                    CampfirePos = new Vector3(campXZ.X, SampleTerrainY(campXZ.X, campXZ.Y), campXZ.Y),
                    LeaderNpcId = $"npc_{factions[i].ToLowerInvariant()}_{i + 1}"
                };
                _outposts.Add(op);
                EmitOutpostGeometry(op);
            }
        }

        private void SpawnSixRoamingPatrols()
        {
            var specs = new (string Id, string Faction, bool Cruiser, float Speed, int OutpostIdx, float Radius)[]
            {
                ("PAT-GOV-1", FactionRoster.Government, true, 9.2f, 0, 75f),
                ("PAT-GOV-2", FactionRoster.Government, false, 3.8f, 0, 38f),
                ("PAT-IRN-1", FactionRoster.Ironhaven, false, 4.1f, 1, 52f),
                ("PAT-IRN-2", FactionRoster.Ironhaven, false, 3.6f, 1, 32f),
                ("PAT-BND-1", FactionRoster.Bandits, false, 4.5f, 3, 64f),
                ("PAT-TRD-1", FactionRoster.Traders, true, 7.6f, 2, 85f)
            };
            for (var i = 0; i < specs.Length; i++)
            {
                var sp = specs[i];
                var center = _outposts[sp.OutpostIdx % _outposts.Count].CenterXZ;
                var wps = BuildPatrolWaypoints(center, sp.Radius, i);
                var offsets = sp.Cruiser ? new[] { Vector2.Zero } : new[] { Vector2.Zero, new Vector2(-1.6f, -1.8f), new Vector2(1.6f, -1.8f) };
                _patrols.Add(new RoamingPatrolSquad
                {
                    PatrolId = sp.Id, FactionId = sp.Faction, IsCruiser = sp.Cruiser,
                    Waypoints = wps, MemberOffsets = offsets, PositionXZ = wps[0], SpeedMps = sp.Speed
                });
            }
        }

        private Vector2[] BuildPatrolWaypoints(Vector2 anchor, float radius, int salt)
        {
            var nearRoads = _scene?.QueryPolylinesNear(anchor.X, anchor.Y, radius * 1.5f);
            if (nearRoads != null && nearRoads.Count > 0)
            {
                var poly = nearRoads[salt % nearRoads.Count].pointsXZ;
                if (poly != null && poly.Count >= 3)
                {
                    var step = Math.Max(1, poly.Count / 4);
                    var pts = new List<Vector2>(4);
                    for (var k = 0; k < poly.Count && pts.Count < 4; k += step) pts.Add(new Vector2(poly[k].x, poly[k].y));
                    if (pts.Count >= 3) return pts.ToArray();
                }
            }
            var r = MathF.Max(22f, radius);
            return new[] { anchor + new Vector2(r, 0f), anchor + new Vector2(0f, r), anchor + new Vector2(-r, 0f), anchor + new Vector2(0f, -r) };
        }

        private void EmitOutpostGeometry(FactionOutpostDescriptor op)
        {
            var cx = op.CenterXZ.X;
            var cz = op.CenterXZ.Y;
            var y = SampleTerrainY(cx, cz);
            var poleCol = new Color(0.36f, 0.38f, 0.42f);
            var ironCol = new Color(0.20f, 0.21f, 0.24f);
            var trimCol = op.FactionId == FactionRoster.Bandits ? new Color(0.92f, 0.78f, 0.20f) : new Color(0.90f, 0.89f, 0.84f);

            // Tall faction banner flagpole + pedestal (animated swaying banner cloth emitted in OutpostGuards)
            AddStaticBox(new Vector3(cx + 0.4f, y + 0.25f, cz - 3.6f), new Vector3(0.75f, 0.50f, 0.75f), ironCol);
            AddStaticBox(new Vector3(cx + 0.4f, y + 2.95f, cz - 3.6f), new Vector3(0.16f, 5.9f, 0.16f), poleCol);

            // Checkpoint striped barrier bar + twin faction gate pennant posts
            AddStaticBox(new Vector3(cx, y + 1.15f, cz + 5.2f), new Vector3(4.2f, 0.16f, 0.16f), op.BannerColor);
            AddStaticBox(new Vector3(cx - 2.35f, y + 1.05f, cz + 5.35f), new Vector3(0.16f, 2.1f, 0.16f), ironCol);
            AddStaticBox(new Vector3(cx + 2.35f, y + 1.05f, cz + 5.35f), new Vector3(0.16f, 2.1f, 0.16f), ironCol);
            AddStaticBox(new Vector3(cx - 2.35f, y + 1.45f, cz + 5.15f), new Vector3(0.10f, 0.85f, 0.48f), op.BannerColor);
            AddStaticBox(new Vector3(cx + 2.35f, y + 1.45f, cz + 5.15f), new Vector3(0.10f, 0.85f, 0.48f), op.BannerColor);
            AddStaticBox(new Vector3(cx - 2.35f, y + 1.45f, cz + 5.10f), new Vector3(0.12f, 0.18f, 0.44f), trimCol);
            AddStaticBox(new Vector3(cx + 2.35f, y + 1.45f, cz + 5.10f), new Vector3(0.12f, 0.18f, 0.44f), trimCol);

            // Watch-torch brazier post beside central flagpole (dynamic flame core emitted in OutpostGuards)
            AddStaticBox(new Vector3(cx + 0.4f, y + 1.05f, cz - 2.55f), new Vector3(0.18f, 2.1f, 0.18f), ironCol);
            AddStaticBox(new Vector3(cx + 0.4f, y + 2.10f, cz - 2.55f), new Vector3(0.42f, 0.22f, 0.42f), ironCol);

            // Campfire ring (stone border + charred logs; animated flickering flame emitted in OutpostGuards)
            var fx = op.CampfirePos.X;
            var fy = op.CampfirePos.Y;
            var fz = op.CampfirePos.Z;
            AddStaticBox(new Vector3(fx, fy + 0.16f, fz), new Vector3(1.55f, 0.32f, 1.55f), new Color(0.30f, 0.29f, 0.28f));
            AddStaticBox(new Vector3(fx, fy + 0.28f, fz), new Vector3(0.95f, 0.22f, 0.25f), new Color(0.20f, 0.14f, 0.10f));
            AddStaticBox(new Vector3(fx, fy + 0.28f, fz), new Vector3(0.25f, 0.22f, 0.95f), new Color(0.18f, 0.12f, 0.09f));
        }

        private void AddStaticBox(Vector3 center, Vector3 size, Color col)
        {
            if (_staticBoxes.Count < MaxStaticOutpostBoxes)
                _staticBoxes.Add((new Transform3D(Basis.FromScale(size), center), col));
        }

        private void BuildOutpostMultiMesh(Node3D parent)
        {
            if (parent == null || _staticBoxes.Count == 0) return;
            _outpostMm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = Math.Max(1, _staticBoxes.Count),
                VisibleInstanceCount = _staticBoxes.Count,
                Mesh = new BoxMesh { Size = Vector3.One }
            };
            RenderingServer.MultimeshSetCustomAabb(_outpostMm.GetRid(), WorldBoundsAabb);
            for (var i = 0; i < _staticBoxes.Count; i++)
            {
                _outpostMm.SetInstanceTransform(i, _staticBoxes[i].Xform);
                _outpostMm.SetInstanceColor(i, _staticBoxes[i].Col.SrgbToLinear());
            }
            _outpostNode = new MultiMeshInstance3D
            {
                Name = "ZomberaFactionOutposts",
                Multimesh = _outpostMm,
                CustomAabb = WorldBoundsAabb,
                ExtraCullMargin = 16384f,
                IgnoreOcclusionCulling = true,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.86f, Metallic = 0.06f }
            };
            parent.AddChild(_outpostNode);
        }

        private void BuildPatrolMultiMesh(Node3D parent)
        {
            if (parent == null) return;
            _patrolMm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true,
                InstanceCount = MaxDynamicPatrolBoxes,
                VisibleInstanceCount = 0,
                Mesh = new BoxMesh { Size = Vector3.One }
            };
            RenderingServer.MultimeshSetCustomAabb(_patrolMm.GetRid(), WorldBoundsAabb);
            _patrolNode = new MultiMeshInstance3D
            {
                Name = "ZomberaFactionPatrols",
                Multimesh = _patrolMm,
                CustomAabb = WorldBoundsAabb,
                ExtraCullMargin = 16384f,
                IgnoreOcclusionCulling = true,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.80f, Metallic = 0.14f }
            };
            parent.AddChild(_patrolNode);
        }

        private void SyncDynamicPatrolMultiMesh()
        {
            if (_patrolMm == null) return;
            _patrolDynamicIdx = 0;
            for (var i = 0; i < _patrols.Count; i++) EmitPatrolVisual(_patrols[i]);
            _patrolMm.VisibleInstanceCount = _patrolDynamicIdx;
        }

        private void EmitPatrolVisual(RoamingPatrolSquad sq)
        {
            if (!sq.IsCruiser) return; // Foot patrol squads render articulated with carried weapons in OutpostGuards.cs
            var rot = new Basis(Vector3.Up, sq.YawRad);
            var col = FactionRoster.GetBannerColor(sq.FactionId);
            var y = SampleTerrainY(sq.PositionXZ.X, sq.PositionXZ.Y);
            var bodyCol = sq.IsResponseUnit ? new Color(0.12f, 0.14f, 0.18f) : col.Darkened(0.25f);
            PushDynBox(rot, new Vector3(sq.PositionXZ.X, y + 0.85f, sq.PositionXZ.Y), new Vector3(2.1f, 1.35f, 4.4f), bodyCol);
            var lightCol = ((int)(_simClockSec * 4f) % 2 == 0) ? new Color(0.95f, 0.16f, 0.20f) : new Color(0.18f, 0.52f, 0.98f);
            PushDynBox(rot, new Vector3(sq.PositionXZ.X, y + 1.68f, sq.PositionXZ.Y), new Vector3(1.1f, 0.22f, 0.35f), sq.FactionId == FactionRoster.Government ? lightCol : col);
        }

        private void PushDynBox(Basis rot, Vector3 pos, Vector3 size, Color col)
        {
            if (_patrolDynamicIdx >= MaxDynamicPatrolBoxes) return;
            _patrolMm.SetInstanceTransform(_patrolDynamicIdx, new Transform3D(rot * Basis.FromScale(size), pos));
            _patrolMm.SetInstanceColor(_patrolDynamicIdx, col.SrgbToLinear());
            _patrolDynamicIdx++;
        }
    }
}
