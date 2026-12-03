// GodotEnterableBuildingSystem.SightAndCollision.cs — Active building sight-line occluders & window portals
// (consumed by GodotTacticalLineOfSightSystem), strict single-observer resolution, unified [E]/[F]
// exterior + interior door interaction, and zero-tunneling swept 2D wall collision solver.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotEnterableBuildingSystem
    {
        private readonly List<SightBlockerSegment> _activeSightBlockers = new(96);
        private bool _sightBlockersDirty = true;
        private bool _eKeyWasDown;
        private int _sightBlockersBuildingIdx = -2;

        public IReadOnlyList<SightBlockerSegment> ActiveSightBlockers
        {
            get
            {
                EnsureActiveSightBlockersFresh();
                return _activeSightBlockers;
            }
        }

        public int SightBlockersVersion { get; private set; }

        public void InvalidateSightBlockers()
        {
            _sightBlockersDirty = true;
            SightBlockersVersion++;
        }

        public void CollectSightBlockers(List<SightBlockerSegment> dest)
        {
            if (dest == null) return;
            EnsureActiveSightBlockersFresh();
            for (var i = 0; i < _activeSightBlockers.Count; i++) dest.Add(_activeSightBlockers[i]);
        }

        public void CollectSightBlockers(List<(Vector2 A, Vector2 B, bool IsWindow)> dest)
        {
            if (dest == null) return;
            EnsureActiveSightBlockersFresh();
            for (var i = 0; i < _activeSightBlockers.Count; i++)
            {
                var s = _activeSightBlockers[i];
                dest.Add((s.A, s.B, s.IsWindow));
            }
        }

        // Single-observer rule: strictly the single selected character, or squad leader (index 0) when multiple are selected.
        public static Vector3 ResolveActiveObserverPos(ZomberaMain host, GameSimFrame frame = null)
        {
            var pt = host?.Subsystems?.GameplaySystem as GodotPlaytestController;
            var selCount = pt?.SelectedSquadCount ?? 1;
            var selIdx = pt?.RtsOverlay?.SelectedSquadIndex ?? 0;
            var unitIdx = (selCount == 1 && selIdx > 0) ? selIdx : 0;
            var liveFrame = frame ?? host?.LastFrame;

            if (unitIdx > 0 && liveFrame?.Squad != null && unitIdx < liveFrame.Squad.Count)
            {
                var u = liveFrame.Squad[unitIdx];
                var sy = host?.WorldScene?.Terrain?.Sample(u.X, u.Z) ?? 0f;
                return new Vector3(u.X, sy, u.Z);
            }

            var pr = host?.Subsystems?.ActorSystem?.PlayerRoot;
            if (pr != null && GodotObject.IsInstanceValid(pr)) return pr.GlobalPosition;
            if (liveFrame?.Player != null)
            {
                var py = host?.WorldScene?.Terrain?.Sample(liveFrame.Player.X, liveFrame.Player.Z) ?? liveFrame.Player.Y;
                return new Vector3(liveFrame.Player.X, py, liveFrame.Player.Z);
            }
            var fallback = host?.CameraController?.TargetXZ ?? host?.CityCenter ?? Vector2.Zero;
            return new Vector3(fallback.X, host?.WorldScene?.Terrain?.Sample(fallback.X, fallback.Y) ?? 0f, fallback.Y);
        }

        private void PollDoorInteractKeyE()
        {
            var pressed = Input.IsKeyPressed(Key.E);
            var justPressed = pressed && !_eKeyWasDown;
            _eKeyWasDown = pressed;
            if (!justPressed || _host == null || _host.IsQaHudHidden) return;

            var pt = _host.Subsystems?.GameplaySystem as GodotPlaytestController;
            if (pt != null) return; // GodotInteractableContextSystem owns [E] hover/context menus + quick actions.

            var obsPos = ResolvePlayerPos();
            var extDoor = FindNearestDoor(obsPos, 2.35f, out var extProxy);
            var extDistSq = extDoor != null ? DistSqXZ(extDoor.WorldPos, obsPos) : float.MaxValue;
            var dresser = _host.Subsystems?.InteriorSystem as GodotInteriorDresser;
            var intDistSq = dresser != null ? dresser.FindNearestInteriorDoorDistSq(obsPos, 2.35f) : float.MaxValue;
            if (extDoor == null && intDistSq >= float.MaxValue) return;

            var shift = Input.IsKeyPressed(Key.Shift);
            if (intDistSq < extDistSq && dresser != null && dresser.TryToggleNearestInteriorDoor(obsPos, 2.35f, out var intToast))
            {
                PlayCue("loot_open", obsPos);
                EmitToast(intToast);
                InvalidateSightBlockers();
                return;
            }
            if (extDoor != null && InteractDoor(extProxy, extDoor, shift, out var extToast))
                EmitToast(extToast);
        }

        private bool TryInteractClosestInteriorOrExteriorDoor(Vector3 playerPos, bool shiftHeld, out string toast)
        {
            toast = "";
            var extDoor = FindNearestDoor(playerPos, InteractRadiusM, out var doorProxy);
            var extDistSq = extDoor != null ? DistSqXZ(extDoor.WorldPos, playerPos) : float.MaxValue;
            var dresser = _host?.Subsystems?.InteriorSystem as GodotInteriorDresser;
            var intDistSq = dresser != null ? dresser.FindNearestInteriorDoorDistSq(playerPos, InteractRadiusM) : float.MaxValue;

            if (!shiftHeld && intDistSq < extDistSq && dresser != null && dresser.TryToggleNearestInteriorDoor(playerPos, InteractRadiusM, out toast))
            {
                PlayCue("loot_open", playerPos);
                EmitToast(toast);
                InvalidateSightBlockers();
                return true;
            }
            if (extDoor != null)
            {
                var ok = InteractDoor(doorProxy, extDoor, shiftHeld, out toast);
                EmitToast(toast);
                return ok;
            }
            return false;
        }

        private void EnsureActiveSightBlockersFresh()
        {
            var dresser = _host?.Subsystems?.InteriorSystem as GodotInteriorDresser;
            var targetIdx = dresser != null && dresser.ActiveCutawayBuildingIndex >= 0
                ? dresser.ActiveCutawayBuildingIndex
                : PrimaryCutawayBuildingIndex;
            if (!_sightBlockersDirty && targetIdx == _sightBlockersBuildingIdx) return;

            _sightBlockersDirty = false;
            _sightBlockersBuildingIdx = targetIdx;
            _activeSightBlockers.Clear();
            if (targetIdx < 0) return;

            _activeByIdx.TryGetValue(targetIdx, out var proxy);
            if (dresser != null && dresser.ActiveCutawayBuildingIndex == targetIdx && dresser.HasActiveCutawayFrame)
            {
                dresser.PopulateActiveSightBlockers(proxy, _activeSightBlockers);
                return;
            }
            if (proxy != null)
                AppendProxyExteriorSightBlockers(proxy, -proxy.WidthM * 0.5f, proxy.WidthM * 0.5f, -proxy.DepthM * 0.5f, proxy.DepthM * 0.5f, proxy.Origin, proxy.YawRad, _activeSightBlockers);
        }

        internal static void AppendProxyExteriorSightBlockers(
            EnterableBuildingProxy proxy, float minX, float maxX, float minZ, float maxZ,
            Vector3 origin, float yawRad, List<SightBlockerSegment> dst)
        {
            if (dst == null) return;
            var bRot = Basis.FromEuler(new Vector3(0f, yawRad, 0f));
            var invRot = Basis.FromEuler(new Vector3(0f, -yawRad, 0f));
            var openings = new List<(float T0, float T1, bool IsOpenDoor, bool IsWindowPortal)>(8);
            if (proxy?.Perimeter is { HasWindowAnchors: true } perimeter)
            {
                perimeter.AppendSight(proxy, dst);
                return;
            }
            EmitFaceSightSegments(proxy, origin, bRot, invRot, minX, maxX, minZ, alongX: true, openings, dst);
            EmitFaceSightSegments(proxy, origin, bRot, invRot, minX, maxX, maxZ, alongX: true, openings, dst);
            EmitFaceSightSegments(proxy, origin, bRot, invRot, minZ, maxZ, minX, alongX: false, openings, dst);
            EmitFaceSightSegments(proxy, origin, bRot, invRot, minZ, maxZ, maxX, alongX: false, openings, dst);
        }

        private static void AddFallbackWindows(EnterableBuildingProxy proxy, float w, float d)
        {
            AddWindow(proxy, 0, new Vector3(-w * 0.5f, 0f, -d * 0.18f), Mathf.Pi * 0.5f);
            AddWindow(proxy, 1, new Vector3(w * 0.5f, 0f, -d * 0.18f), -Mathf.Pi * 0.5f);
            if (w >= 8f) { AddWindow(proxy, 2, new Vector3(-w * 0.28f, 0f, -d * 0.5f), 0f); AddWindow(proxy, 3, new Vector3(w * 0.28f, 0f, -d * 0.5f), 0f); }
        }

        private static void EmitFaceSightSegments(
            EnterableBuildingProxy proxy, Vector3 origin, Basis bRot, Basis invRot,
            float minT, float maxT, float fixedC, bool alongX,
            List<(float T0, float T1, bool IsOpenDoor, bool IsWindowPortal)> openings,
            List<SightBlockerSegment> dst)
        {
            openings.Clear();
            CollectFaceOpenings(proxy, origin, invRot, minT, maxT, fixedC, alongX, openings);
            openings.Sort((a, b) => a.T0.CompareTo(b.T0));

            var cur = minT;
            for (var i = 0; i < openings.Count; i++)
            {
                var op = openings[i];
                var t0 = MathF.Max(cur, Math.Clamp(op.T0, minT + 0.25f, maxT - 0.25f));
                var t1 = Math.Clamp(op.T1, t0, maxT - 0.25f);
                if (t0 > cur + 0.08f) AddSightSpan(origin, bRot, cur, t0, fixedC, alongX, isWindow: false, dst);
                if (op.IsWindowPortal && t1 > t0 + 0.08f)
                    AddSightSpan(origin, bRot, t0, t1, fixedC, alongX, isWindow: true, dst);
                else if (!op.IsOpenDoor && t1 > t0 + 0.08f)
                    AddSightSpan(origin, bRot, t0, t1, fixedC, alongX, isWindow: false, dst);
                if (t1 > cur) cur = t1;
            }
            if (maxT > cur + 0.08f) AddSightSpan(origin, bRot, cur, maxT, fixedC, alongX, isWindow: false, dst);
        }

        private static void CollectFaceOpenings(
            EnterableBuildingProxy proxy, Vector3 origin, Basis invRot,
            float minT, float maxT, float fixedC, bool alongX,
            List<(float T0, float T1, bool IsOpenDoor, bool IsWindowPortal)> dst)
        {
            if (proxy == null) return;
            const float faceTol = 0.85f;
            for (var i = 0; i < proxy.Doors.Count; i++)
            {
                var d = proxy.Doors[i];
                if ((MathF.Abs(MathF.Cos(d.LocalYawRad)) >= 0.7f) != alongX) continue;
                var loc = invRot * (d.WorldPos - origin);
                var perp = alongX ? MathF.Abs(loc.Z - fixedC) : MathF.Abs(loc.X - fixedC);
                if (perp > faceTol) continue;
                var c = alongX ? loc.X : loc.Z;
                if (c < minT + 0.15f || c > maxT - 0.15f) continue;
                var hw = MathF.Max(0.55f, d.WidthM * 0.5f);
                dst.Add((c - hw, c + hw, BuildingWallSegmentBuilder.IsDoorStatePassable(d.State), false));
            }
            for (var i = 0; i < proxy.Windows.Count; i++)
            {
                var w = proxy.Windows[i];
                if ((MathF.Abs(MathF.Cos(w.LocalYawRad)) >= 0.7f) != alongX) continue;
                var loc = invRot * (w.WorldPos - origin);
                var perp = alongX ? MathF.Abs(loc.Z - fixedC) : MathF.Abs(loc.X - fixedC);
                if (perp > faceTol) continue;
                var c = alongX ? loc.X : loc.Z;
                if (c < minT + 0.15f || c > maxT - 0.15f) continue;
                var hw = MathF.Max(0.60f, w.WidthM * 0.5f);
                var blockedByPlanks = w.State == EnterableWindowState.Barricaded && w.PlankCount >= 3;
                dst.Add((c - hw, c + hw, false, !blockedByPlanks));
            }
        }

        private static void AddSightSpan(
            Vector3 origin, Basis bRot, float t0, float t1, float fixedC, bool alongX,
            bool isWindow, List<SightBlockerSegment> dst)
        {
            var a3 = origin + bRot * (alongX ? new Vector3(t0, 0f, fixedC) : new Vector3(fixedC, 0f, t0));
            var b3 = origin + bRot * (alongX ? new Vector3(t1, 0f, fixedC) : new Vector3(fixedC, 0f, t1));
            dst.Add(new SightBlockerSegment(new Vector2(a3.X, a3.Z), new Vector2(b3.X, b3.Z), isWindow));
        }

        // Exact shared zero-tunneling swept 2D sliding collision solver used by GodotPlaytestController and SelfTest.
        public static void PushCircleOutOfSegmentSwept(
            ref Vector2 pos, Vector2 prev, float ax, float az, float bx, float bz, float radius)
        {
            float abx = bx - ax, abz = bz - az, lenSq = abx * abx + abz * abz;
            if (lenSq < 1e-6f) return;
            float len = MathF.Sqrt(lenSq), invLen = 1f / len;
            float ux = abx * invLen, uz = abz * invLen;
            float nx = -uz, nz = ux;

            float relPrevX = prev.X - ax, relPrevZ = prev.Y - az;
            float relPosX = pos.X - ax, relPosZ = pos.Y - az;
            float sdPrev = relPrevX * nx + relPrevZ * nz;
            float sdPos = relPosX * nx + relPosZ * nz;
            float projPos = relPosX * ux + relPosZ * uz;

            var crossed = (sdPrev > 1e-4f && sdPos <= 0f) || (sdPrev < -1e-4f && sdPos >= 0f);
            if (crossed)
            {
                var denom = sdPrev - sdPos;
                var alpha = MathF.Abs(denom) > 1e-6f ? Math.Clamp(sdPrev / denom, 0f, 1f) : 0.5f;
                float hitX = prev.X + (pos.X - prev.X) * alpha, hitZ = prev.Y + (pos.Y - prev.Y) * alpha;
                var projHit = (hitX - ax) * ux + (hitZ - az) * uz;
                if (projHit >= -0.04f && projHit <= len + 0.04f)
                {
                    var side = sdPrev >= 0f ? 1f : -1f;
                    pos = new Vector2(ax + ux * projPos + nx * (side * radius), az + uz * projPos + nz * (side * radius));
                    return;
                }
            }

            var clampedProj = Math.Clamp(projPos, 0f, len);
            float cx = ax + ux * clampedProj, cz = az + uz * clampedProj;
            float dx = pos.X - cx, dz = pos.Y - cz, d2 = dx * dx + dz * dz;
            if (d2 >= radius * radius) return;

            if (projPos >= 0f && projPos <= len && MathF.Abs(sdPrev) > 1e-4f)
            {
                var side = sdPrev >= 0f ? 1f : -1f;
                pos = new Vector2(cx + nx * (side * radius), cz + nz * (side * radius));
                return;
            }
            if (d2 > 1e-6f)
            {
                var d = MathF.Sqrt(d2);
                pos += new Vector2(dx / d, dz / d) * (radius - d);
                return;
            }
            var fallbackSide = sdPrev >= 0f ? 1f : -1f;
            pos = new Vector2(cx + nx * (fallbackSide * radius), cz + nz * (fallbackSide * radius));
        }

        public static Vector2 ResolveSweptMovementAgainstWalls(
            Vector2 prevXZ, Vector2 desiredXZ, float playerRadius, IReadOnlyList<WallCollisionSegment> walls)
        {
            if (walls == null || walls.Count == 0) return desiredXZ;
            var delta = desiredXZ - prevXZ;
            var dist = delta.Length();
            if (dist < 1e-5f) return prevXZ;
            var steps = Math.Clamp((int)MathF.Ceiling(dist / 0.15f), 1, 64);
            var stepVec = delta / steps;
            var pos = prevXZ;
            for (var s = 0; s < steps; s++)
            {
                var stepPrev = pos;
                pos += stepVec;
                for (var iter = 0; iter < 4; iter++)
                {
                    for (var i = 0; i < walls.Count; i++)
                    {
                        var w = walls[i];
                        if (w.IsDoorwayOpen) continue;
                        var halfT = MathF.Max(0.08f, w.HalfThickness);
                        PushCircleOutOfSegmentSwept(ref pos, stepPrev, w.Ax, w.Az, w.Bx, w.Bz, playerRadius + halfT);
                    }
                }
            }
            return pos;
        }

        private static float DistSqXZ(Vector3 a, Vector3 b)
        {
            float dx = a.X - b.X, dz = a.Z - b.Z;
            return dx * dx + dz * dz;
        }
    }
}
