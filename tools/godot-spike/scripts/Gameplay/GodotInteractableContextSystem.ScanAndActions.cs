// GodotInteractableContextSystem.ScanAndActions.cs — Zero-GC cursor raycast & proximity
// candidate scanner (Doors, Windows, strictly same-room Loot Containers, Parked & Traffic Vehicles)
// plus concrete Door / Window / Climb-Through / Loot / Vehicle context action executors.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteractableContextSystem
    {
        private struct ScanState
        {
            public Vector3 PlayerPos, RayOrig, RayDir;
            public Vector2 FwdXZ;
            public bool IgnoreFacing, FoundRay, FoundProx;
            public float BestRayScore, BestProxDist;
            public InteractableTarget RayBest, ProxBest;
        }

        private void ExecuteOption(InteractableActionId actionId, in InteractableTarget target)
        {
            switch (actionId)
            {
                case InteractableActionId.DoorToggleOpen: ExecuteDoorToggle(in target); break;
                case InteractableActionId.DoorToggleLock: ExecuteDoorLock(in target); break;
                case InteractableActionId.DoorBarricade: ExecuteDoorBarricade(in target); break;
                case InteractableActionId.WindowToggleOpen: ExecuteWindowToggle(in target); break;
                case InteractableActionId.WindowBreak: ExecuteWindowBreak(in target); break;
                case InteractableActionId.WindowClimbThrough: StartWindowClimb(in target); break;
                case InteractableActionId.WindowBarricade: ExecuteWindowBarricade(in target); break;
                case InteractableActionId.LootSingle: ExecuteLootSingle(in target); break;
                case InteractableActionId.LootAreaRoom: StartRoomAreaLoot(); break;
                case InteractableActionId.VehicleEnter: _owner.EnterSpecificVehicleFromContext(in target.VehicleCandidate); break;
                case InteractableActionId.VehicleInspect: ExecuteVehicleInspect(in target); break;
            }
        }

        private void ExecuteDoorToggle(in InteractableTarget target)
        {
            if (target.DoorIsInterior)
            {
                if (_owner.HostMain?.Subsystems?.InteriorSystem is not GodotInteriorDresser dresser) return;
                var nextOpen = !target.DoorIsOpen;
                dresser.SetInteriorDoorOpen(target.DoorIndex, nextOpen);
                _owner.AudioBridge?.PlaySpatialCue(nextOpen ? "loot_open" : "ui_click", target.BaseWorldPos);
                _owner.SetInteractToast($"{target.DisplayName} {(nextOpen ? "opened" : "closed")}");
                return;
            }
            var eb = _owner.HostMain?.EnterableBuildings;
            if (eb != null && target.BuildingProxy != null && target.ExteriorDoor != null
                && eb.InteractDoor(target.BuildingProxy, target.ExteriorDoor, shiftHeld: false, out var toast))
                _owner.SetInteractToast(toast);
        }

        private void ExecuteDoorLock(in InteractableTarget target)
        {
            var eb = _owner.HostMain?.EnterableBuildings;
            if (eb == null || target.BuildingProxy == null || target.ExteriorDoor == null) return;
            var shift = target.ExteriorDoor.State != EnterableDoorState.Locked;
            if (eb.InteractDoor(target.BuildingProxy, target.ExteriorDoor, shiftHeld: shift, out var toast))
                _owner.SetInteractToast(toast);
        }

        private void ExecuteDoorBarricade(in InteractableTarget target)
        {
            var eb = _owner.HostMain?.EnterableBuildings;
            if (eb == null || target.BuildingProxy == null || target.ExteriorDoor == null) return;
            if (target.ExteriorDoor.State is EnterableDoorState.Open or EnterableDoorState.Closed)
                eb.InteractDoor(target.BuildingProxy, target.ExteriorDoor, shiftHeld: true, out _);
            if (eb.InteractDoor(target.BuildingProxy, target.ExteriorDoor, shiftHeld: true, out var toast))
                _owner.SetInteractToast(toast);
        }

        private void ExecuteWindowToggle(in InteractableTarget target)
        {
            var eb = _owner.HostMain?.EnterableBuildings;
            if (eb != null && target.BuildingProxy != null && target.WindowRecord != null
                && eb.InteractWindow(target.BuildingProxy, target.WindowRecord, shiftHeld: false, out var toast))
                _owner.SetInteractToast(toast);
        }

        private void ExecuteWindowBreak(in InteractableTarget target)
        {
            var eb = _owner.HostMain?.EnterableBuildings;
            if (eb != null && target.BuildingProxy != null && target.WindowRecord != null
                && eb.SmashWindow(target.BuildingProxy, target.WindowRecord, out var toast))
                _owner.SetInteractToast(toast);
        }

        private void ExecuteWindowBarricade(in InteractableTarget target)
        {
            var eb = _owner.HostMain?.EnterableBuildings;
            if (eb != null && target.BuildingProxy != null && target.WindowRecord != null
                && eb.InteractWindow(target.BuildingProxy, target.WindowRecord, shiftHeld: true, out var toast))
                _owner.SetInteractToast(toast);
        }

        private void StartWindowClimb(in InteractableTarget target)
        {
            if (target.WindowRecord == null || _owner.HostMain?.EnterableBuildings?.CanUseOpening(target.BuildingProxy) != true) return;
            var proxy = target.BuildingProxy;
            var win = target.WindowRecord;
            if (!win.Operable) { _owner.SetInteractToast("Fixed glazing"); return; }
            if (!win.HasExteriorLanding) { _owner.SetInteractToast("No landing outside this window"); return; }
            if (!win.CanClimbThrough) { _owner.SetInteractToast("Open or break window first"); return; }

            var axz = _owner.GetInteractAnchorXZ();
            var isInside = proxy.ContainsXZ(axz, marginM: 0.05f);
            var outNormal = new Basis(Vector3.Up, win.LocalYawRad) * Vector3.Forward;
            var destWorld = proxy.LocalToWorld(win.LocalPos + outNormal * (isInside ? 1.15f : -1.15f));

            _climbStartXZ = axz;
            _climbEndXZ = new Vector2(destWorld.X, destWorld.Z);
            _climbElapsed = 0f;
            _climbActive = true;
            _owner.AudioBridge?.PlaySpatialCue(win.GlassShardDanger ? "melee_hit" : "ui_click", win.WorldPos);
            _owner.SetInteractToast(win.GlassShardDanger
                ? "Climbing through smashed window (glass shard risk!)"
                : "Climbing through window...");
        }

        private void StepWindowClimb(float dt)
        {
            _climbElapsed += Math.Clamp(dt, 0.001f, 0.10f);
            var t = Math.Clamp(_climbElapsed / WindowClimbDurationSec, 0f, 1f);
            var smooth = t * t * (3f - 2f * t);
            var xz = _climbStartXZ.Lerp(_climbEndXZ, smooth);
            var liftY = MathF.Sin(t * MathF.PI) * 0.58f;
            var done = t >= 1f;
            _owner.ApplyWindowClimbPose(xz, done ? 0f : liftY, commitSimTeleport: done);
            if (!done) return;

            _climbActive = false;
            var gy = _owner.SampleGroundYForInteract(xz.X, xz.Y);
            _owner.HostMain?.EnterableBuildings?.RefreshProximity(new Vector3(xz.X, gy, xz.Y));
        }

        private void ExecuteLootSingle(in InteractableTarget target)
        {
            var loot = _owner.HostMain?.WorldLoot;
            if (loot == null || target.LootContainer == null) return;
            var opened = loot.OpenContainerById(target.LootContainer.Id);
            if (opened != null) _owner.LootPanel.OpenContainer(opened);
        }

        private void ExecuteVehicleInspect(in InteractableTarget target)
        {
            var c = target.VehicleCandidate;
            var hp = target.VehicleHealthPct > 0f ? target.VehicleHealthPct : 100f;
            var status = c.IsOccupiedCivilian ? "Occupied Civilian (Steal raises Wanted)" : "Unoccupied / Drivable";
            _owner.AudioBridge?.PlayCue("ui_click");
            _owner.SetInteractToast($"{c.DisplayName} · Fuel {c.FuelPct:F0}% · Condition {hp:F0}% · {status}");
        }

        private void UpdateHoverScan(Vector3 playerPos, float dt)
        {
            var camCtrl = _owner.CameraCtrl;
            var cam = camCtrl?.Camera;
            var vp = cam?.GetViewport();
            if (cam == null || vp == null)
            {
                _hasHoverTarget = false;
                _ui.SetHoverBadge(false, "", false, Vector2.Zero, false);
                _ui.UpdateHighlight3D(false, default, false, dt);
                return;
            }

            var isFpCaptured = camCtrl.IsFirstPersonMouseCaptured;
            var cursorPx = isFpCaptured ? vp.GetVisibleRect().Size * 0.5f : vp.GetMousePosition();
            var scan = new ScanState
            {
                PlayerPos = playerPos,
                RayOrig = cam.ProjectRayOrigin(cursorPx),
                RayDir = cam.ProjectRayNormal(cursorPx),
                FwdXZ = new Vector2(MathF.Sin(_owner.PlayerFacingYawRad), MathF.Cos(_owner.PlayerFacingYawRad)),
                BestRayScore = float.MaxValue,
                BestProxDist = MaxFallbackRangeM
            };

            ScanAllCandidates(ref scan);

            if (scan.FoundRay) { _hasHoverTarget = true; _hoverFromMouseRay = true; _hoverTarget = scan.RayBest; }
            else if (scan.FoundProx) { _hasHoverTarget = true; _hoverFromMouseRay = false; _hoverTarget = scan.ProxBest; }
            else _hasHoverTarget = false;

            if (!_hasHoverTarget)
            {
                _ui.SetHoverBadge(false, "", false, Vector2.Zero, false);
                _ui.UpdateHighlight3D(false, default, false, dt);
                return;
            }

            _ui.SetHoverBadge(true, $"{_hoverTarget.DisplayName} · [E] Actions", _hoverTarget.IsWarning, cursorPx, anchorAtCursor: _hoverFromMouseRay && !isFpCaptured);
            var pose = BuildHighlightPose(in _hoverTarget);
            _ui.UpdateHighlight3D(true, in pose, _hoverTarget.IsWarning, dt);
        }

        private bool TryFindNearestInteractable(Vector3 playerPos, float maxRangeM, out InteractableTarget best)
        {
            var scan = new ScanState
            {
                PlayerPos = playerPos,
                RayOrig = playerPos + Vector3.Up * 99f,
                RayDir = Vector3.Up,
                IgnoreFacing = true,
                BestRayScore = float.MaxValue,
                BestProxDist = maxRangeM
            };
            ScanAllCandidates(ref scan);
            best = scan.ProxBest;
            return scan.FoundProx;
        }

        private void ScanAllCandidates(ref ScanState scan)
        {
            _extDoorPosScratch.Clear();
            ScanExteriorProxies(ref scan);
            ScanInteriorDoors(ref scan);
            ScanLootContainers(ref scan);
            ScanParkedVehicles(ref scan);
            ScanTrafficVehicles(ref scan);
        }

        private void ScanExteriorProxies(ref ScanState scan)
        {
            var proxies = _owner.HostMain?.EnterableBuildings?.ActiveProxies;
            if (proxies == null) return;
            for (var p = 0; p < proxies.Count; p++)
            {
                var proxy = _owner.HostMain.EnterableBuildings.InteractionProxy(proxies[p]);
                if (proxy == null) continue;
                ScanProxyDoors(proxy, ref scan);
                ScanProxyWindows(proxy, ref scan);
            }
        }

        private void ScanProxyDoors(EnterableBuildingProxy proxy, ref ScanState scan)
        {
            for (var i = 0; i < proxy.Doors.Count; i++)
            {
                var d = proxy.Doors[i];
                var dist = DistXZ(scan.PlayerPos, d.WorldPos);
                if (dist > MaxHoverRangeM || MathF.Abs(d.WorldPos.Y - scan.PlayerPos.Y) > 2.8f) continue;
                _extDoorPosScratch.Add(new Vector2(d.WorldPos.X, d.WorldPos.Z));
                var leafCenter = InteractableHighlightPose.ComputeExteriorDoorLeafTransform(proxy, d).Origin;
                var cand = new InteractableTarget
                {
                    Kind = InteractableKind.Door, DisplayName = string.IsNullOrWhiteSpace(d.Label) ? "Door" : d.Label,
                    Subtitle = FormatExteriorDoorSubtitle(d), BaseWorldPos = d.WorldPos,
                    RayCenterPos = d.WorldPos + new Vector3(0f, MathF.Min(2.12f, d.HeightM) * 0.5f, 0f),
                    YawRad = proxy.YawRad + d.LocalYawRad, IsWarning = d.State == EnterableDoorState.Locked,
                    PlayerDistM = dist, DoorIsInterior = false, DoorIndex = d.DoorIndex,
                    DoorIsOpen = d.State == EnterableDoorState.Open, DoorState = d.State,
                    BarricadePlanks = d.PlankCount, BuildingProxy = proxy, ExteriorDoor = d
                };
                EvaluateCandidate(in cand, DefaultRayRadiusM, ref scan, hasAltRay: true, altRay: leafCenter);
            }
        }

        private void ScanProxyWindows(EnterableBuildingProxy proxy, ref ScanState scan)
        {
            for (var i = 0; i < proxy.Windows.Count; i++)
            {
                var w = proxy.Windows[i];
                var dist = DistXZ(scan.PlayerPos, w.WorldPos);
                if (dist > MaxHoverRangeM || MathF.Abs(w.WorldPos.Y - scan.PlayerPos.Y) > 2.8f) continue;
                var cand = new InteractableTarget
                {
                    Kind = InteractableKind.Window, DisplayName = "Window", Subtitle = FormatWindowSubtitle(w),
                    BaseWorldPos = w.WorldPos, RayCenterPos = w.WorldPos + new Vector3(0f, w.SillY + w.HeightM * 0.5f, 0f),
                    YawRad = proxy.YawRad + w.LocalYawRad, IsWarning = w.GlassShardDanger, PlayerDistM = dist,
                    BarricadePlanks = w.PlankCount, BuildingProxy = proxy, WindowRecord = w,
                    WindowState = w.State, WindowGlassDanger = w.GlassShardDanger
                };
                EvaluateCandidate(in cand, DefaultRayRadiusM, ref scan);
            }
        }

        private void ScanInteriorDoors(ref ScanState scan)
        {
            if (_owner.HostMain?.Subsystems?.InteriorSystem is not GodotInteriorDresser dresser) return;
            _doorInfoScratch.Clear();
            dresser.CollectNearbyInteractiveDoors(scan.PlayerPos, MaxHoverRangeM, _doorInfoScratch);
            for (var i = 0; i < _doorInfoScratch.Count; i++)
            {
                var d = _doorInfoScratch[i];
                if (!d.IsInterior && HasNearPosXZ(_extDoorPosScratch, d.WorldPos.X, d.WorldPos.Z, 0.85f)) continue;
                var dist = DistXZ(scan.PlayerPos, d.WorldPos);
                if (dist > MaxHoverRangeM) continue;
                var leafCenter = InteractableHighlightPose.ComputeInteriorDoorLeafTransform(
                    d.WorldPos, d.YawRad, d.WidthM, d.HeightM, d.WallThickM, d.SwingSide, d.IsOpen).Origin;
                var cand = new InteractableTarget
                {
                    Kind = InteractableKind.Door, DisplayName = string.IsNullOrWhiteSpace(d.Label) ? "Interior Door" : d.Label,
                    Subtitle = d.IsOpen ? "Open · Interior" : (d.IsLocked ? "Locked · Interior" : "Closed · Interior"),
                    BaseWorldPos = d.WorldPos, RayCenterPos = d.WorldPos + new Vector3(0f, MathF.Max(0.45f, d.HeightM) * 0.5f, 0f),
                    YawRad = d.YawRad, IsWarning = d.IsLocked, PlayerDistM = dist, DoorIsInterior = d.IsInterior,
                    DoorIndex = d.DoorIndex, DoorIsOpen = d.IsOpen, DoorWidthM = d.WidthM, DoorHeightM = d.HeightM,
                    DoorSwingSide = d.SwingSide, DoorWallThickM = d.WallThickM,
                    DoorState = d.IsOpen ? EnterableDoorState.Open : EnterableDoorState.Closed, BarricadePlanks = d.BarricadePlanks
                };
                EvaluateCandidate(in cand, DefaultRayRadiusM, ref scan, hasAltRay: true, altRay: leafCenter);
            }
        }

        private void ScanLootContainers(ref ScanState scan)
        {
            var loot = _owner.HostMain?.WorldLoot;
            if (loot == null) return;
            var eb = _owner.HostMain?.EnterableBuildings;
            loot.CollectHoverableContainers(scan.PlayerPos, MaxHoverRangeM, MaxOutdoorLootRangeM, _lootScratch);
            for (var i = 0; i < _lootScratch.Count; i++)
            {
                var c = _lootScratch[i];
                var dist = DistXZ(scan.PlayerPos, c.WorldPos);
                var status = !c.LootGenerated ? "Unsearched"
                    : (c.Container.Contents.Count == 0 ? "Empty" : $"{c.Container.Contents.Count} stacks");
                var yaw = (c.BuildingIndex >= 0 && eb != null && eb.TryGetActiveProxy(c.BuildingIndex, out var bp) && bp != null) ? bp.YawRad : 0f;
                var halfH = ResolveLootContainerSize(c).Y * 0.5f;
                var cand = new InteractableTarget
                {
                    Kind = InteractableKind.LootContainer,
                    DisplayName = string.IsNullOrWhiteSpace(c.DisplayName) ? "Container" : c.DisplayName,
                    Subtitle = c.TheftDecision.IsTheft ? $"{status} · THEFT WARNING" : status,
                    BaseWorldPos = c.WorldPos, RayCenterPos = c.WorldPos + new Vector3(0f, halfH, 0f),
                    YawRad = yaw, IsWarning = c.TheftDecision.IsTheft, PlayerDistM = dist, LootContainer = c
                };
                EvaluateCandidate(in cand, DefaultRayRadiusM, ref scan);
            }
        }

        private void ScanParkedVehicles(ref ScanState scan)
        {
            var parked = _owner.DriveController.ParkedVehicles;
            for (var i = 0; i < parked.Count; i++)
            {
                var v = parked[i];
                if (v.IsCurrentlyDriven) continue;
                var dist = DistXZ(scan.PlayerPos, v.Position);
                if (dist > MaxHoverRangeM) continue;
                var vehCand = new VehicleEnterCandidate(
                    EnterableVehicleSource.ParkedRegistry, v.Id, i, v.Position, v.YawRad,
                    v.Kind, v.DisplayName, v.BodyColor, v.FuelPct, false, false, MathF.Max(0f, dist - 1.5f));
                var cand = new InteractableTarget
                {
                    Kind = InteractableKind.Vehicle, DisplayName = v.DisplayName,
                    Subtitle = $"Fuel {v.FuelPct:F0}% · Condition {v.HealthPct:F0}%",
                    BaseWorldPos = v.Position, RayCenterPos = v.Position + new Vector3(0f, 0.85f, 0f),
                    YawRad = v.YawRad, PlayerDistM = dist, VehicleCandidate = vehCand, VehicleHealthPct = v.HealthPct
                };
                EvaluateCandidate(in cand, VehicleRayRadiusM, ref scan);
            }

            if ((_owner.ActorSys as GodotRealActorSystem)?.WalkableSurface is not { } surface) return;
            if (!surface.TryFindNearestParkedVehicle(scan.PlayerPos.X, scan.PlayerPos.Z, MaxHoverRangeM, preferVan: false, out var lotCar)
                || lotCar.IsDynamicTraffic) return;
            var lotPos = new Vector3(lotCar.Cx, _owner.SampleGroundYForInteract(lotCar.Cx, lotCar.Cz), lotCar.Cz);
            var lotDist = DistXZ(scan.PlayerPos, lotPos);
            if (lotDist > MaxHoverRangeM) return;
            var lotYaw = MathF.Atan2(lotCar.FwdX, lotCar.FwdZ);
            var lotKind = lotCar.IsVan ? "svp_microbus1" : "svp_sedan1";
            var lotName = GodotMountedDrivingController.FormatVehicleDisplayName(lotKind);
            var lotVeh = new VehicleEnterCandidate(
                EnterableVehicleSource.StaticLotVehicle, 0, -1, lotPos, lotYaw,
                lotKind, lotName, new Color(0.72f, 0.74f, 0.78f, 1f), 42f, false, false, MathF.Max(0f, lotDist - 1.5f));
            var lotCand = new InteractableTarget
            {
                Kind = InteractableKind.Vehicle, DisplayName = lotName, Subtitle = "Parked · Fuel 42% · Condition 100%",
                BaseWorldPos = lotPos, RayCenterPos = lotPos + new Vector3(0f, 0.85f, 0f),
                YawRad = lotYaw, PlayerDistM = lotDist, VehicleCandidate = lotVeh, VehicleHealthPct = 100f
            };
            EvaluateCandidate(in lotCand, VehicleRayRadiusM, ref scan);
        }

        private void ScanTrafficVehicles(ref ScanState scan)
        {
            var agents = _owner.HostMain?.AutonomousTraffic?.Agents;
            if (agents != null)
            {
                for (var i = 0; i < agents.Count; i++)
                {
                    var a = agents[i];
                    var pos = new Vector3(a.X, MathF.Abs(a.Y) > 0.001f ? a.Y : scan.PlayerPos.Y, a.Z);
                    var dist = DistXZ(scan.PlayerPos, pos);
                    if (dist > MaxHoverRangeM) continue;
                    var fuel = 52f + Math.Abs(a.AgentId * 13) % 38;
                    var name = GodotMountedDrivingController.FormatVehicleDisplayName(a.VehicleKind);
                    var vehCand = new VehicleEnterCandidate(
                        EnterableVehicleSource.AutonomousTraffic, a.AgentId, i, pos, a.YawRad,
                        a.VehicleKind, name, a.BodyTint, fuel, true, a.IsEmergency, MathF.Max(0f, dist - 1.5f));
                    var cand = new InteractableTarget
                    {
                        Kind = InteractableKind.Vehicle, DisplayName = name,
                        Subtitle = $"Occupied Civilian · Fuel {fuel:F0}%",
                        BaseWorldPos = pos, RayCenterPos = pos + new Vector3(0f, 0.85f, 0f),
                        YawRad = a.YawRad, IsWarning = true, PlayerDistM = dist, VehicleCandidate = vehCand, VehicleHealthPct = 100f
                    };
                    EvaluateCandidate(in cand, VehicleRayRadiusM, ref scan);
                }
            }

            var simCars = _owner.HostMain?.LastFrame?.Cars;
            if (simCars == null) return;
            for (var i = 0; i < simCars.Count; i++)
            {
                var c = simCars[i];
                if (_owner.DriveController.IsSimCarSuppressed(c.Id)) continue;
                var pos = new Vector3(c.X, MathF.Abs(c.Y) > 0.001f ? c.Y : scan.PlayerPos.Y, c.Z);
                var dist = DistXZ(scan.PlayerPos, pos);
                if (dist > MaxHoverRangeM) continue;
                var fuel = 48f + Math.Abs(c.Id * 17) % 42;
                var name = GodotMountedDrivingController.FormatVehicleDisplayName(c.Kind);
                var isEmerg = c.Kind != null && (c.Kind.Contains("special", StringComparison.OrdinalIgnoreCase) || c.Kind.Contains("police", StringComparison.OrdinalIgnoreCase));
                var vehCand = new VehicleEnterCandidate(
                    EnterableVehicleSource.SimTrafficCar, c.Id, i, pos, c.Yaw,
                    c.Kind, name, new Color(0.66f, 0.58f, 0.48f, 1f), fuel, true, isEmerg, MathF.Max(0f, dist - 1.5f));
                var cand = new InteractableTarget
                {
                    Kind = InteractableKind.Vehicle, DisplayName = name,
                    Subtitle = $"Occupied Civilian · Fuel {fuel:F0}%",
                    BaseWorldPos = pos, RayCenterPos = pos + new Vector3(0f, 0.85f, 0f),
                    YawRad = c.Yaw, IsWarning = true, PlayerDistM = dist, VehicleCandidate = vehCand, VehicleHealthPct = 100f
                };
                EvaluateCandidate(in cand, VehicleRayRadiusM, ref scan);
            }
        }

        private static void EvaluateCandidate(
            in InteractableTarget cand, float rayRadiusM, ref ScanState scan, bool hasAltRay = false, Vector3 altRay = default)
        {
            var rayDist = RayPointDist(cand.RayCenterPos, scan.RayOrig, scan.RayDir);
            if (hasAltRay) rayDist = MathF.Min(rayDist, RayPointDist(altRay, scan.RayOrig, scan.RayDir));
            if (rayDist <= rayRadiusM)
            {
                var score = rayDist + cand.PlayerDistM * 0.04f;
                if (score < scan.BestRayScore) { scan.BestRayScore = score; scan.RayBest = cand; scan.FoundRay = true; }
            }

            if (cand.PlayerDistM >= scan.BestProxDist) return;
            if (!scan.IgnoreFacing && cand.PlayerDistM > 1.5f && scan.FwdXZ.LengthSquared() > 0.01f)
            {
                var toXZ = new Vector2(cand.BaseWorldPos.X - scan.PlayerPos.X, cand.BaseWorldPos.Z - scan.PlayerPos.Z);
                if (toXZ.LengthSquared() > 1e-4f && toXZ.Normalized().Dot(scan.FwdXZ) < 0.20f) return;
            }
            scan.BestProxDist = cand.PlayerDistM; scan.ProxBest = cand; scan.FoundProx = true;
        }

        private static float RayPointDist(Vector3 pt, Vector3 rayOrig, Vector3 rayDir)
        {
            var t = (pt - rayOrig).Dot(rayDir);
            return t > 0.2f ? (pt - (rayOrig + rayDir * t)).Length() : float.MaxValue;
        }

        private static float DistXZ(Vector3 a, Vector3 b) =>
            MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

        private static bool HasNearPosXZ(List<Vector2> list, float x, float z, float tol)
        {
            var tolSq = tol * tol;
            for (var i = 0; i < list.Count; i++)
            {
                var dx = list[i].X - x; var dz = list[i].Y - z;
                if (dx * dx + dz * dz <= tolSq) return true;
            }
            return false;
        }

        private static string FormatExteriorDoorSubtitle(EnterableDoorRecord d) => d.State switch
        {
            EnterableDoorState.Open => "Open · Exterior",
            EnterableDoorState.Locked => "Locked · Exterior",
            EnterableDoorState.Barricaded => $"Barricaded ({d.PlankCount}/4 planks)",
            EnterableDoorState.Broken => "Broken Frame",
            _ => "Closed · Exterior"
        };

        private static string FormatWindowSubtitle(EnterableWindowRecord w) => w.State switch
        {
            EnterableWindowState.Open => "Open · Climbable",
            EnterableWindowState.Smashed => w.GlassShardDanger ? "Smashed · Glass Shards" : "Smashed · Climbable",
            EnterableWindowState.Barricaded => $"Barricaded ({w.PlankCount}/4 planks)",
            _ => "Intact Glass"
        };
    }
}
