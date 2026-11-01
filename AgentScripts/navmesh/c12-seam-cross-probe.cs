#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.Systems;
using Zombera.World;
public static class C12SeamCrossProbe
{
    private const string OutputFile = "c12-seam-cross.txt";
    private const string RefusedPointsRelative = "artifacts/navmesh-fix/stage-seam/c12b-refused-points.csv";
    private const double BudgetSeconds = 60d, PendingWaitSeconds = 30d, ScanSeconds = 8d;
    private const double DirectDriveSeconds = 3d, ControlSeconds = 4d, ClickTimeoutSeconds = 10d;
    private const float SampleInsetMeters = 2.5f, ClickPastMeters = 8f, ControlMinimumMeters = 6f, ControlProbeMeters = 10f;
    private const float RefusedNearMeters = 1200f, SampleRadius = 2.5f;
    private const float ScanStepMeters = 8f, ScanRangeMeters = 320f;
    private const float ControlInsetMinMeters = 12f, ControlInsetMaxMeters = 40f, ControlInsetStepMeters = 4f;
    private const int ControlInsetCount = 8;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private enum Phase { A, AFind, AWarp, BFind, BWarp, BPending, BDrive, C, DFind, DWarp, DDrive, EWarp, EDrive, Done }
    private sealed class RefusedPoint { public bool ConstantX; public float EdgeCoord, StartAlong, EndAlong, Distance; }
    private static readonly StringBuilder Report = new(8192);
    private static readonly List<string> Rows = new(24);
    private static readonly List<RefusedPoint> Refused = new(16);
    private static readonly List<float> ScanOffsets = new(96);
    private static UnitController _controller; private static NavMeshAgent _agent; private static FieldInfo _assistField;
    private static StreamingNavMeshTileService _service; private static Terrain[] _terrains;
    private static Vector3 _originalPosition, _nearStart, _farTarget, _driveStart, _controlDirection, _controlStartPos;
    private static string _controlStartKind;
    private static int _agentTypeId, _phaseFrames, _scanIndex, _refusedIndex, _playerSide = 1;
    private static int _playerCellX, _playerCellZ, _controlTried, _controlScanIndex;
    private static float _controlSeamDistance;
    private static bool _armed, _finished, _warpRequested, _constantX, _assistPresent;
    private static bool _driveOnNavMesh = true, _driveOffMeshSeen, _driveDirectEnded, _driveAssistSeen;
    private static bool _clickStatusSeen, _clickOffMeshSeen, _clickCrossed;
    private static bool _refusedStatusSeen, _refusedOffMeshSeen, _refusedCrossed;
    private static float _seamCoord, _seamDistance, _playerAlong;
    private static float _driveFurthestPast, _driveEndDistance, _driveMinDistance = 999f;
    private static float _refusedStraight, _refusedDetour = -1f;
    private static double _armedAt, _phaseAt, _clickStart, _clickElapsed = -1d;
    private static double _refusedClickStart, _refusedElapsed = -1d;
    private static Phase _phase;
    private static NavMeshPathStatus _clickFirstStatus, _refusedFirstStatus;
    private static Vector3 _clickStartPos, _clickTarget, _refusedStart, _refusedTarget, _refusedStartPos;
    private static RefusedPoint _refusedChosen;
    public static string Begin()
    {
        if (!Application.isPlaying) return "REFUSED: play mode only; this probe drives a live player";
        if (_armed) return "REFUSED: a c12 seam-cross pass is already armed";
        if (!UnitManager.HasInstance) return "REFUSED: no UnitManager (no world session)";
        var unit = UnitManager.Instance.FindFirstUnitByRole(UnitRole.Player);
        if (unit == null) return "REFUSED: no player unit";
        _controller = unit.Controller != null ? unit.Controller : unit.GetComponent<UnitController>();
        _agent = unit.GetComponent<NavMeshAgent>();
        if (_controller == null || _agent == null) return "REFUSED: player has no UnitController/NavMeshAgent";
        _service = StreamingNavMeshTileService.ResolveRuntimeAuthority();
        if (_service == null) return "REFUSED: StreamingNavMeshTileService.ResolveRuntimeAuthority() is null";
        _armed = true; _finished = false; _warpRequested = false; _playerSide = 1;
        Rows.Clear(); Report.Clear(); Refused.Clear(); ScanOffsets.Clear();
        _controlStartKind = null; _controlTried = 0; _controlScanIndex = 0; _controlSeamDistance = 0f;
        _assistField = typeof(UnitController).GetField("_directSeamAssistActive", BindingFlags.Instance | BindingFlags.NonPublic); _assistPresent = _assistField != null;
        _terrains = Terrain.activeTerrains; _agentTypeId = _agent.agentTypeID;
        _originalPosition = unit.transform.position;
        var pos = unit.transform.position;
        _playerCellX = Mathf.FloorToInt(pos.x / 1000f); _playerCellZ = Mathf.FloorToInt(pos.z / 1000f);
        var nearestX = Mathf.Round(pos.x / 1000f) * 1000f;
        var nearestZ = Mathf.Round(pos.z / 1000f) * 1000f;
        var dx = Mathf.Abs(pos.x - nearestX); var dz = Mathf.Abs(pos.z - nearestZ);
        _constantX = dx <= dz; _seamCoord = _constantX ? nearestX : nearestZ;
        _seamDistance = _constantX ? dx : dz;
        _playerAlong = _constantX ? pos.z : pos.x; _playerSide = SideOf(pos);
        BuildScanOffsets(); LoadRefusedPoints();
        _armedAt = Now; _phase = Phase.A; ArmPhase();
        EditorApplication.update -= Tick; EditorApplication.update += Tick;
        Report.AppendLine("probe=c12 seam cross (play only)");
        Report.AppendLine("utc=" + DateTime.UtcNow.ToString("o", Inv) + " unity=" + Application.unityVersion);
        Report.AppendLine("scene=" + DescribeScene() + " playMode=" + Application.isPlaying);
        Report.AppendLine("player=" + unit.name + " directDriveSpeed=" + F(_controller.DirectDriveSpeed) + " agentTypeId=" + _agentTypeId + " terrains=" + (_terrains != null ? _terrains.Length : 0) + " assistPresent=" + _assistPresent);
        Report.AppendLine("playerStart=" + V(pos) + " terrainY=" + F(TerrainYAt(pos)) + " side=" + _playerSide);
        Report.AppendLine("seamCandidates x=" + F(nearestX) + " distanceX=" + F(dx) + " z=" + F(nearestZ) + " distanceZ=" + F(dz));
        Report.AppendLine("seamChosen axis=" + (_constantX ? "x" : "z") + " coord=" + F(_seamCoord) + " distanceFromPlayer=" + F(_seamDistance) + " playerAlong=" + F(_playerAlong));
        Report.AppendLine("service=" + _service.name + " SeamLinkCount=" + _service.SeamLinkCount + " PendingSeamEdgeCount=" + _service.PendingSeamEdgeCount);
        Report.AppendLine("refusedPointsLoaded=" + Refused.Count + " nearMeters=" + F(RefusedNearMeters) + " file=" + RefusedPointsRelative);
        return "ARMED: seam " + (_constantX ? "x" : "z") + "=" + F(_seamCoord) + " at " + F(_seamDistance) + " m; output=" + OutputPath();
    }
    private static double Now => Time.realtimeSinceStartupAsDouble;
    private static void ArmPhase() { _phaseAt = Now; _phaseFrames = 0; _warpRequested = false; }
    private static void Tick()
    {
        if (!_armed || _finished) return;
        if (Now - _armedAt > BudgetSeconds) { Finish("BUDGET", "wall clock"); return; }
        try { Step(); }
        catch (Exception exception) { Finish("FAIL", "exception " + exception.GetType().Name + ": " + exception.Message); }
    }
    private static void Step()
    {
        switch (_phase)
        {
            case Phase.A: StepControl(); break; case Phase.AFind: StepFindControlStart(); break;
            case Phase.AWarp: StepWarpForControl(); break; case Phase.BFind: StepFindStation(); break;
            case Phase.BWarp: StepWarpForB(); break; case Phase.BPending: StepPending(); break;
            case Phase.BDrive: StepDirectCross(); break; case Phase.C: StepClick(); break;
            case Phase.DFind: StepFindRefused(); break; case Phase.DWarp: StepWarpForD(); break;
            case Phase.DDrive: StepRefusedClick(); break; case Phase.EWarp: StepWarpForE(); break;
            case Phase.EDrive: StepDirectRefused(); break; default: Finish("PASS", null); break;
        }
    }
    private static void StepControl()
    {
        _phaseFrames++;
        if (_phaseFrames == 1)
        {
            var origin = _controller.transform.position;
            if (!TryPickControlDirection(origin, true, out _controlDirection))
            {
                _phase = Phase.AFind; ArmPhase(); return;
            }
            _controlStartKind = "spawn"; _controlSeamDistance = _seamDistance; StartControl(origin);
        }
        StepControlDrive();
    }
    private static void StepFindControlStart()
    {
        for (var tries = 0; tries < 4; tries++)
        {
            if (Now - _phaseAt > ScanSeconds) break;
            if (!TryNextControlCandidate(out var start, out var seamDistance))
            {
                Rows.Add("phase=A controlStart=none tried=" + _controlTried + " result=no clear control direction");
                Finish("FAIL", "no clear control direction"); return;
            }
            if (!TryPickControlDirection(start, false, out _controlDirection)) continue;
            _controlStartKind = "scan"; _controlSeamDistance = seamDistance; _controlStartPos = start;
            _phase = Phase.AWarp; ArmPhase(); return;
        }
        if (Now - _phaseAt <= ScanSeconds) return;
        Rows.Add("phase=A controlStart=none tried=" + _controlTried + " seconds=" + F((float)(Now - _phaseAt)) + " result=no clear control direction");
        Finish("FAIL", "no clear control direction");
    }
    private static void StepWarpForControl()
    { if (WaitForWarp(_controlStartPos, "A")) { ArmPhase(); _phase = Phase.A; _phaseFrames = 1; StartControl(_controller.transform.position); } }
    private static void StartControl(Vector3 start)
    {
        _controlStartPos = start; _driveStart = start; _driveMinDistance = 999f;
        Report.AppendLine("controlStart=" + _controlStartKind + " start=" + V(start) + " seamDistance=" + F(_controlSeamDistance) + " tried=" + _controlTried);
        _controller.BeginDirectDrive();
    }
    private static void StepControlDrive()
    {
        if (Now - _phaseAt < ControlSeconds)
        {
            _controller.SetDirectDriveVelocity(_controlDirection * Mathf.Max(0.1f, _controller.DirectDriveSpeed));
            return;
        }
        _controller.EndDirectDrive(); _controller.Stop();
        var end = _controller.transform.position; var moved = Planar(_driveStart, end);
        Rows.Add("phase=A controlStart=" + _controlStartKind + " direction=" + V(_controlDirection) + " start=" + V(_driveStart) + " end=" + V(end) + " moved=" + F(moved) + " required=" + F(ControlMinimumMeters) + " spawnToControlPath=" + ControlPathStatus(out var detour) + " spawnToControlDetourMeters=" + F(detour) + " result=" + (moved >= ControlMinimumMeters ? "moved" : "too-short"));
        if (moved < ControlMinimumMeters) { Finish("FAIL", "control"); return; }
        _phase = Phase.BFind; ArmPhase();
    }
    private static bool TryPickControlDirection(Vector3 origin, bool verbose, out Vector3 direction)
    {
        direction = Vector3.zero;
        var driveEndMeters = Mathf.Max(ControlProbeMeters, _controller.DirectDriveSpeed * (float)ControlSeconds) + 2f;
        for (var i = 0; i < 8; i++)
        {
            var candidate = Quaternion.Euler(0f, i * 45f, 0f) * Vector3.forward;
            var blocked = NavMesh.Raycast(origin, origin + candidate * ControlProbeMeters, out var hit, Filter());
            var onTile = InCell(origin + candidate * driveEndMeters);
            if (verbose)
                Report.AppendLine("controlTry i=" + i + " direction=" + V(candidate) + " hitDistance=" + (blocked ? F(Vector3.Distance(origin, hit.position)) : "none") + " onTile=" + onTile);
            if (blocked || !onTile) continue;
            direction = candidate; return true;
        }
        return false;
    }
    private static bool TryNextControlCandidate(out Vector3 start, out float seamDistance)
    {
        start = Vector3.zero; seamDistance = 0f;
        while (_controlScanIndex < ScanOffsets.Count * ControlInsetCount)
        {
            var index = _controlScanIndex++;
            var along = _playerAlong + ScanOffsets[index / ControlInsetCount];
            var distance = ControlInsetMinMeters + (index % ControlInsetCount) * ControlInsetStepMeters;
            _controlTried++;
            if (!TrySampleStation(along, _playerSide * distance, out var hit) || !InCell(hit)) continue;
            seamDistance = Mathf.Abs(_constantX ? hit.x - _seamCoord : hit.z - _seamCoord);
            if (seamDistance < ControlInsetMinMeters || seamDistance > ControlInsetMaxMeters) continue;
            if (SideOf(hit) != _playerSide) continue;
            start = hit; return true;
        }
        return false;
    }
    private static string ControlPathStatus(out float detour)
    {
        detour = -1f; var path = new NavMeshPath();
        var connected = NavMesh.CalculatePath(_originalPosition, _controlStartPos, Filter(), path);
        if (connected && path.status == NavMeshPathStatus.PathComplete) detour = PathLength(path);
        return path.status + " connected=" + connected;
    }
    private static bool InCell(Vector3 position) =>
        Mathf.FloorToInt(position.x / 1000f) == _playerCellX && Mathf.FloorToInt(position.z / 1000f) == _playerCellZ;
    private static void BuildScanOffsets()
    { ScanOffsets.Add(0f); for (var step = ScanStepMeters; step <= ScanRangeMeters; step += ScanStepMeters) { ScanOffsets.Add(step); ScanOffsets.Add(-step); } }
    private static void StepFindStation()
    {
        if (_scanIndex >= ScanOffsets.Count || Now - _phaseAt > ScanSeconds)
        {
            Rows.Add("phase=B scan stations=" + _scanIndex + " linkedStation=absent result=did not cross");
            Finish("FAIL", "no linked station found along the seam"); return;
        }
        var along = _playerAlong + ScanOffsets[_scanIndex++];
        var nearOffset = _playerSide * SampleInsetMeters;
        if (!TrySampleStation(along, nearOffset, out var near) || !TrySampleStation(along, -nearOffset, out var far)) return;
        var path = new NavMeshPath();
        if (!NavMesh.CalculatePath(near, far, Filter(), path)) return;
        if (path.status != NavMeshPathStatus.PathComplete) return;
        if (PathLength(path) > 4f * SampleInsetMeters + 64f) return;
        _nearStart = near; _farTarget = far;
        Report.AppendLine("station found along=" + F(along) + " near=" + V(near) + " far=" + V(far) + " SeamLinkCount=" + _service.SeamLinkCount + " PendingSeamEdgeCount=" + _service.PendingSeamEdgeCount);
        _phase = Phase.BWarp; ArmPhase();
    }
    private static void StepWarpForB()
    { if (WaitForWarp(_nearStart, "B")) { _phase = Phase.BPending; ArmPhase(); } }
    private static void StepPending()
    {
        if (_service == null) { Finish("FAIL", "service lost"); return; }
        if (_service.PendingSeamEdgeCount == 0)
        {
            Report.AppendLine("pendingWaitSeconds=" + F((float)(Now - _phaseAt)) + " SeamLinkCount=" + _service.SeamLinkCount + " PendingSeamEdgeCount=" + _service.PendingSeamEdgeCount);
            _driveStart = _controller.transform.position; _driveFurthestPast = 0f; _driveMinDistance = 999f;
            _driveOnNavMesh = true; _driveOffMeshSeen = false; _driveDirectEnded = false; _driveAssistSeen = false;
            _phase = Phase.BDrive; ArmPhase(); return;
        }
        if (Now - _phaseAt > PendingWaitSeconds)
        {
            Rows.Add("phase=B pending=" + _service.PendingSeamEdgeCount + " waitedSeconds=" + F((float)(Now - _phaseAt)) + " result=did not cross");
            Finish("BUDGET", "pending seam edges");
        }
    }
    private static void StepDirectCross()
    {
        if (Now - _phaseAt < DirectDriveSeconds) { DriveFrame(_nearStart, _farTarget); return; }
        var end = _controller.transform.position;
        _driveEndDistance = Mathf.Abs(_constantX ? end.x - _seamCoord : end.z - _seamCoord);
        var endedSide = SideOf(end);
        _controller.EndDirectDrive(); _controller.Stop();
        var crossed = endedSide != _playerSide;
        Rows.Add("phase=B acceptedSeam start=" + V(_nearStart) + " end=" + V(end) + " moved=" + F(Planar(_nearStart, end)) + " endSide=" + (endedSide == _playerSide ? "start-side" : "far-side") + " furthestPast=" + F(_driveFurthestPast) + " endDistanceToSeam=" + F(_driveEndDistance) + " minDistanceDuringDrive=" + F(_driveMinDistance) + " isOnNavMesh=" + _driveOnNavMesh + " isOnOffMeshLinkSeen=" + _driveOffMeshSeen + " assistSeen=" + _driveAssistSeen + " directDriveRestarted=" + _driveDirectEnded + " stoppedWithin1m=" + (_driveEndDistance <= 1f) + " result=" + (crossed ? "crossed" : "did not cross"));
        _phase = Phase.C; ArmPhase();
    }
    private static void DriveFrame(Vector3 start, Vector3 target)
    {
        if (!_controller.IsDirectDriving) { _controller.BeginDirectDrive(); _driveDirectEnded = true; }
        var direction = target - start; direction.y = 0f;
        direction = direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector3.forward;
        _controller.SetDirectDriveVelocity(direction * Mathf.Max(0.1f, _controller.DirectDriveSpeed));
        var position = _controller.transform.position;
        var perpendicular = Mathf.Abs(_constantX ? position.x - _seamCoord : position.z - _seamCoord);
        var past = Mathf.Max(0f, -_playerSide * (_constantX ? position.x - _seamCoord : position.z - _seamCoord));
        _driveFurthestPast = Mathf.Max(_driveFurthestPast, past);
        _driveMinDistance = Mathf.Min(_driveMinDistance, perpendicular);
        _driveOnNavMesh &= _agent.isOnNavMesh; _driveOffMeshSeen |= _agent.isOnOffMeshLink; _driveAssistSeen |= AssistActive;
    }
    private static void StepClick()
    {
        _phaseFrames++;
        if (_phaseFrames == 1)
        {
            _controller.Stop(); if (_controller.IsDirectDriving) _controller.EndDirectDrive();
            if (!_agent.Warp(_nearStart))
            {
                Rows.Add("phase=C warp=refused at=" + V(_nearStart) + " result=did not cross");
                _phase = Phase.DFind; ArmPhase(); return;
            }
            _clickStartPos = _nearStart;
            _clickTarget = _farTarget + PlanarDirection() * (ClickPastMeters - SampleInsetMeters);
            if (!NavMesh.SamplePosition(_clickTarget, out var hit, SampleRadius, Filter()))
            {
                Rows.Add("phase=C target=not-on-navmesh at=" + V(_clickTarget) + " result=did not cross");
                _phase = Phase.DFind; ArmPhase(); return;
            }
            if (SideOf(hit.position) == _playerSide) hit.position = _farTarget; // no navmesh 8 m past: use the known far point
            _clickTarget = hit.position;
            _clickStatusSeen = false; _clickOffMeshSeen = false; _clickCrossed = false; _clickElapsed = -1d;
            _clickStart = Now; _controller.MoveTo(_clickTarget); return;
        }
        if (!_agent.pathPending && !_clickStatusSeen) { _clickStatusSeen = true; _clickFirstStatus = _agent.pathStatus; }
        _clickOffMeshSeen |= _agent.isOnOffMeshLink;
        var end = _controller.transform.position;
        if (SideOf(end) != _playerSide) _clickCrossed = true;
        var elapsed = Now - _clickStart;
        var settled = !_agent.pathPending && !_agent.hasPath && elapsed > 1d;
        if (!_clickCrossed && elapsed < ClickTimeoutSeconds && !settled) return;
        _controller.Stop(); _clickElapsed = elapsed;
        Rows.Add("phase=C click start=" + V(_clickStartPos) + " target=" + V(_clickTarget) + " end=" + V(end) + " moved=" + F(Planar(_clickStartPos, end)) + " pathStatus=" + _clickFirstStatus + " crossed=" + _clickCrossed + " elapsedSeconds=" + F((float)_clickElapsed) + " isOnOffMeshLinkSeen=" + _clickOffMeshSeen + " result=" + (_clickCrossed ? "crossed" : "did not cross"));
        _phase = Phase.DFind; ArmPhase();
    }
    private static void LoadRefusedPoints()
    {
        var path = Path.Combine(ProjectRoot, RefusedPointsRelative.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(path)) return;
        var lines = File.ReadAllLines(path);
        for (var i = 1; i < lines.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i])) continue;
            var p = lines[i].Split(',');
            if (p.Length < 9) continue;
            if (!float.TryParse(p[2], NumberStyles.Float, Inv, out var coord)) continue;
            if (!float.TryParse(p[3], NumberStyles.Float, Inv, out var start)) continue;
            if (!float.TryParse(p[4], NumberStyles.Float, Inv, out var end)) continue;
            if (!float.TryParse(p[8], NumberStyles.Float, Inv, out var distance)) continue;
            if (distance > RefusedNearMeters) continue;
            Refused.Add(new RefusedPoint { ConstantX = p[1].Trim() == "1", EdgeCoord = coord, StartAlong = start, EndAlong = end, Distance = distance });
        }
        Refused.Sort((a, b) => a.Distance.CompareTo(b.Distance));
    }
    private static void StepFindRefused()
    {
        if (Now - _phaseAt > ScanSeconds || _refusedIndex >= Refused.Count)
        {
            Rows.Add("phase=D refused=none-loaded searched=" + _refusedIndex + " result=did not cross");
            Rows.Add("phase=E skipped");
            Finish("PASS", null); return;
        }
        var point = Refused[_refusedIndex++];
        var along = (point.StartAlong + point.EndAlong) * 0.5f;
        var savedAxis = _constantX; var savedCoord = _seamCoord;
        _constantX = point.ConstantX; _seamCoord = point.EdgeCoord;
        var okPlus = TrySampleStation(along, SampleInsetMeters, out var plus);
        var okMinus = TrySampleStation(along, -SampleInsetMeters, out var minus);
        _constantX = savedAxis; _seamCoord = savedCoord;
        if (!okPlus || !okMinus) return;
        var start = Planar(plus, _controller.transform.position) <= Planar(minus, _controller.transform.position) ? plus : minus;
        var far = start == plus ? minus : plus;
        if (Planar(start, far) < 1f) return;
        _refusedChosen = point; _refusedStart = start;
        _refusedTarget = far + PlanarDirection(point, start, far) * (ClickPastMeters - SampleInsetMeters);
        if (!NavMesh.SamplePosition(_refusedTarget, out var hit, SampleRadius, Filter())) return;
        var targetSide = point.ConstantX ? hit.position.x - point.EdgeCoord : hit.position.z - point.EdgeCoord;
        var startSide = point.ConstantX ? start.x - point.EdgeCoord : start.z - point.EdgeCoord;
        if (targetSide * startSide > 0f) return; // snapped back to the near side
        _refusedTarget = hit.position;
        _refusedStraight = Planar(start, hit.position);
        var path = new NavMeshPath();
        _refusedDetour = NavMesh.CalculatePath(start, hit.position, Filter(), path) ? PathLength(path) : -1f;
        _phase = Phase.DWarp; ArmPhase();
    }
    private static void StepWarpForD()
    {
        _phaseFrames++;
        if (!_warpRequested)
        {
            _warpRequested = true;
            if (!_agent.Warp(_refusedStart))
            {
                Rows.Add("phase=D warp=refused at=" + V(_refusedStart) + " result=did not cross");
                Rows.Add("phase=E skipped");
                Finish("PASS", null);
            }
            return;
        }
        if (_phaseFrames < 4) return;
        if (!_agent.isOnNavMesh)
        { Rows.Add("phase=D warp=not-on-mesh isOnNavMesh=false result=did not cross"); Rows.Add("phase=E skipped"); Finish("PASS", null); return; }
        var savedAxis = _constantX; var savedCoord = _seamCoord;
        _constantX = _refusedChosen.ConstantX; _seamCoord = _refusedChosen.EdgeCoord;
        _playerSide = SideOf(_refusedStart); _constantX = savedAxis; _seamCoord = savedCoord;
        _refusedStartPos = _refusedStart;
        _refusedStatusSeen = false; _refusedOffMeshSeen = false; _refusedCrossed = false; _refusedElapsed = -1d; _refusedClickStart = Now;
        _phase = Phase.DDrive; _controller.MoveTo(_refusedTarget);
    }
    private static void StepRefusedClick()
    {
        if (!_agent.pathPending && !_refusedStatusSeen) { _refusedStatusSeen = true; _refusedFirstStatus = _agent.pathStatus; }
        _refusedOffMeshSeen |= _agent.isOnOffMeshLink;
        var end = _controller.transform.position;
        var endSide = (_refusedChosen.ConstantX ? end.x - _refusedChosen.EdgeCoord : end.z - _refusedChosen.EdgeCoord) > 0f ? 1 : -1;
        if (endSide != _playerSide) _refusedCrossed = true;
        var elapsed = Now - _refusedClickStart;
        var settled = !_agent.pathPending && !_agent.hasPath && elapsed > 1d;
        if (!_refusedCrossed && elapsed < ClickTimeoutSeconds && !settled) return;
        _controller.Stop(); _refusedElapsed = elapsed;
        var c = _refusedChosen;
        Rows.Add("phase=D refused edge=" + (c.ConstantX ? "x" : "z") + "=" + F(c.EdgeCoord) + " along=" + F((c.StartAlong + c.EndAlong) * 0.5f) + " start=" + V(_refusedStartPos) + " target=" + V(_refusedTarget) + " end=" + V(end) + " moved=" + F(Planar(_refusedStartPos, end)) + " pathStatus=" + _refusedFirstStatus + " crossed=" + _refusedCrossed + " elapsedSeconds=" + F((float)_refusedElapsed) + " isOnOffMeshLinkSeen=" + _refusedOffMeshSeen + " straightLineMeters=" + F(_refusedStraight) + " detourMeters=" + F(_refusedDetour) + " result=" + (_refusedCrossed ? "crossed" : "did not cross"));
        _constantX = c.ConstantX; _seamCoord = c.EdgeCoord;
        _phase = Phase.EWarp; ArmPhase(); return;
    }
    private static void StepWarpForE()
    {
        _phaseFrames++;
        if (!_warpRequested) { _warpRequested = true; if (!_agent.Warp(_refusedStart)) { AddERow(_refusedStart, false, false, false, 0f); Finish("PASS", null); } return; }
        if (_phaseFrames < 4) return;
        if (!_agent.isOnNavMesh || Planar(_controller.transform.position, _refusedStart) > 2f) { AddERow(_controller.transform.position, false, false, false, 0f); Finish("PASS", null); return; }
        _driveStart = _refusedStart; _driveFurthestPast = 0f; _driveMinDistance = 999f; _driveOnNavMesh = true; _driveOffMeshSeen = false; _driveDirectEnded = false; _driveAssistSeen = false;
        _phase = Phase.EDrive; ArmPhase();
    }
    private static void StepDirectRefused()
    {
        if (Now - _phaseAt < DirectDriveSeconds) { DriveFrame(_refusedStart, _refusedTarget); return; }
        _controller.EndDirectDrive(); _controller.Stop();
        AddERow(_controller.transform.position, _driveOnNavMesh, _driveOffMeshSeen, _driveAssistSeen, _driveFurthestPast);
        Finish("PASS", null);
    }
    private static void AddERow(Vector3 end, bool onNavMesh, bool offMeshSeen, bool assistSeen, float furthestPast)
    { var side = SideOf(end); Rows.Add("phase=E directRefused start=" + V(_refusedStart) + " end=" + V(end) + " moved=" + F(Planar(_refusedStart, end)) + " endSide=" + (side == _playerSide ? "start-side" : "far-side") + " furthestPast=" + F(furthestPast) + " isOnNavMesh=" + onNavMesh + " isOnOffMeshLinkSeen=" + offMeshSeen + " assistSeen=" + assistSeen + " result=" + (side != _playerSide ? "crossed" : "did not cross")); }
    private static bool AssistActive => _assistField != null && (bool)_assistField.GetValue(_controller);
    private static bool WaitForWarp(Vector3 target, string phase)
    {
        _phaseFrames++;
        if (!_warpRequested)
        {
            _warpRequested = true;
            if (!_agent.Warp(target))
            {
                Rows.Add("phase=" + phase + " warp=refused at=" + V(target) + " result=" + (phase == "A" ? "did not run" : "did not cross"));
                if (phase == "A") { Finish("FAIL", "control warp refused"); return false; }
                _phase = phase == "B" ? Phase.C : Phase.DFind; ArmPhase();
            }
            return false;
        }
        if (_phaseFrames < 4) return false;
        if (!_agent.isOnNavMesh || Planar(_controller.transform.position, target) > 2f)
        {
            Rows.Add("phase=" + phase + " warp=not-on-mesh position=" + V(_controller.transform.position) + " target=" + V(target) + " isOnNavMesh=" + _agent.isOnNavMesh + " result=" + (phase == "A" ? "did not run" : "did not cross"));
            if (phase == "A") { Finish("FAIL", "control warp not on mesh"); return false; }
            _phase = phase == "B" ? Phase.C : Phase.DFind; ArmPhase();
            return false;
        }
        return true;
    }
    private static int SideOf(Vector3 position) => (_constantX ? position.x - _seamCoord : position.z - _seamCoord) > 0f ? 1 : -1;
    private static Vector3 PlanarDirection() { var v = _farTarget - _nearStart; v.y = 0f; return v.sqrMagnitude > 0.0001f ? v.normalized : Vector3.forward; }
    private static Vector3 PlanarDirection(RefusedPoint point, Vector3 start, Vector3 far) { var v = far - start; v.y = 0f; return v.sqrMagnitude > 0.0001f ? v.normalized : Vector3.forward; }
    private static bool TrySampleStation(float along, float offset, out Vector3 hit)
    {
        hit = Vector3.zero; var x = _constantX ? _seamCoord + offset : along; var z = _constantX ? along : _seamCoord + offset;
        if (!TryTerrainY(x, z, out var terrainY)) return false;
        if (!NavMesh.SamplePosition(new Vector3(x, terrainY, z), out var sample, SampleRadius, Filter())) return false;
        hit = sample.position; return true;
    }
    private static float TerrainYAt(Vector3 position) => TryTerrainY(position.x, position.z, out var y) ? y : position.y;
    private static bool TryTerrainY(float x, float z, out float y)
    {
        y = 0f;
        if (_terrains == null) return false;
        for (var i = 0; i < _terrains.Length; i++)
        {
            var terrain = _terrains[i];
            if (terrain == null || terrain.terrainData == null) continue;
            var bounds = terrain.terrainData.bounds;
            bounds.center += terrain.transform.position;
            if (x < bounds.min.x || x > bounds.max.x || z < bounds.min.z || z > bounds.max.z) continue;
            y = terrain.SampleHeight(new Vector3(x, 0f, z)) + terrain.transform.position.y; return true;
        }
        return false;
    }
    private static NavMeshQueryFilter Filter() => new NavMeshQueryFilter { agentTypeID = _agentTypeId, areaMask = NavMesh.AllAreas };
    private static float PathLength(NavMeshPath path)
    { var corners = path.corners; var length = 0f; for (var i = 1; i < corners.Length; i++) length += Vector3.Distance(corners[i - 1], corners[i]); return length; }
    private static float Planar(Vector3 a, Vector3 b) { var dx = a.x - b.x; var dz = a.z - b.z; return Mathf.Sqrt(dx * dx + dz * dz); }
    private static string DescribeScene()
    { var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene(); return scene.name + "(" + (scene.isDirty ? "dirty" : "clean") + ")"; }
    private static void Finish(string result, string reason)
    {
        if (_finished) return;
        _finished = true; _armed = false;
        EditorApplication.update -= Tick;
        try
        {
            if (_controller != null) { if (_controller.IsDirectDriving) _controller.EndDirectDrive(); _controller.Stop(); }
            if (_agent != null && _agent.isOnNavMesh && !_agent.Warp(_originalPosition))
                _controller.transform.position = _originalPosition;
        }
        catch (Exception exception) { Report.AppendLine("restoreException=" + exception.GetType().Name + ": " + exception.Message); }
        if (result == "PASS" && _service != null && _service.PendingSeamEdgeCount != 0)
            Report.AppendLine("pendingAtEnd=" + _service.PendingSeamEdgeCount);
        Report.AppendLine("seamLinkCountEnd=" + (_service != null ? _service.SeamLinkCount : -1) + " pendingSeamEdgeCountEnd=" + (_service != null ? _service.PendingSeamEdgeCount : -1));
        Report.AppendLine("playerRestored=" + (_controller != null ? V(_controller.transform.position) : "n/a") + " original=" + V(_originalPosition));
        Report.AppendLine("elapsedSeconds=" + F((float)(Now - _armedAt)) + " rows=" + Rows.Count);
        for (var i = 0; i < Rows.Count; i++) Report.AppendLine("row " + Rows[i]);
        Report.AppendLine("cannotSee=why the engine blocks a crossing,link validity from the engine's side,other agent types,props blocking the controls");
        Report.AppendLine("sceneSaved=no probeWrites=artifacts/navmesh-fix/" + OutputFile);
        Report.AppendLine("RESULT=" + result + (reason != null ? ": " + reason : string.Empty));
        Directory.CreateDirectory(Path.GetDirectoryName(OutputPath()) ?? ProjectRoot);
        File.WriteAllText(OutputPath(), Report.ToString(), new UTF8Encoding(false));
    }
    private static string ProjectRoot => Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
    private static string OutputPath() => Path.Combine(ProjectRoot, "artifacts", "navmesh-fix", OutputFile);
    private static string F(float value) => value.ToString("F3", Inv);
    private static string V(Vector3 value) => "(" + F(value.x) + "," + F(value.y) + "," + F(value.z) + ")";
}
#endif
