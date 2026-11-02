#if UNITY_EDITOR
// c13-door-border-probe.cs — PLAY MODE only, one arming call, live code.
//
// WHAT IT ANSWERS. Door 1 of house 1493 snapped its far link endpoint onto z = 90 x 89.6 = 8064.00, the
// border between two bake tiles, and its CalculatePath(a,b) is PathPartial. The lab fix moves a sampled
// endpoint that sits within 0.2 m of a tile line 0.3 m further along its own side, then samples again.
// This probe opens that door and one passing control door through the same public route c6-door-relink
// uses (HouseRegistry.TryOpenDoor), prints both the raw and the rule-adjusted endpoints, CalculatePath in
// both directions, then issues the player click the game itself issues (UnitController.MoveTo) from a to b
// and reports whether the player reaches the far side. The door the probe opened is closed again and the
// player is warped back. No scene or asset is saved. Control door failure is RESULT=FAIL.
//
// Budget 30 s wall clock. No fallback: a refused warp, a failed sample or a missing player records a row
// and the probe moves on instead of substituting another point.
using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.Interiors;
using Zombera.Systems;
using Zombera.World.Interiors;

public static class C13DoorBorderProbe
{
    private const string Out = "A:/Zombera/artifacts/navmesh-fix/stage-door/c13-door-border-probe.txt";
    private const int TargetHouseId = 1493;
    private const int TargetDoorIndex = 1;
    private const float FindRadius = 1f;
    private const float ReachedMeters = 0.75f;
    private const double BudgetSeconds = 30d;
    private const double ClickSeconds = 6d;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly Vector3 TargetCentre = new Vector3(9696.07f, 0f, 8064.77f);
    private static readonly Vector3 ControlHint = new Vector3(9696.07f, 0f, 8058.77f);

    private enum Phase { Target, Control, Restore, Done }

    private sealed class Door
    {
        public HouseDoorRuntime Runtime;
        public int Index;
        public Vector3 Centre, Outward;
        public int AgentTypeId;
    }

    private sealed class Reading
    {
        public bool AFound, BFound;
        public Vector3 A, B, AdjustedA, AdjustedB;
        public bool AAdjusted, BAdjusted;
        public PathResult Forward, Backward;
    }

    private struct PathResult
    {
        public bool Calculated;
        public NavMeshPathStatus Status;
        public int Corners;
        public Vector3 End;
        public float Length, EndToB;
    }

    private sealed class ClickResult
    {
        public bool Started, Reached, CrossedPlane;
        public string Note;
        public Vector3 Start, Target, End;
        public float ToTarget;
        public double Seconds;
    }

    private static readonly StringBuilder Report = new(8192);
    private static Door _target, _control;
    private static Reading _targetReading, _controlReading;
    private static ClickResult _targetClick, _controlClick;
    private static UnitController _controller;
    private static NavMeshAgent _agent;
    private static Vector3 _originalPosition, _clickStart, _clickTarget;
    private static bool _armed, _finished, _targetOpened, _controlOpened, _clickArmed;
    private static double _armedAt, _clickAt;
    private static Phase _phase;

    public static string Begin()
    {
        if (!Application.isPlaying) return "REFUSED: play mode only; this probe drives a live player unit";
        if (_armed) return "REFUSED: a c13 door-border pass is already armed";
        if (!TryResolveTarget(out _target))
            return "REFUSED: house " + TargetHouseId + " door " + TargetDoorIndex + " not found within " +
                   F1(FindRadius) + " m of " + V(TargetCentre);
        if (!TryResolveControl(_target, out _control))
            return "REFUSED: no control door on house " + _target.Runtime.HouseId;
        if (!TryResolvePlayer()) return "REFUSED: no player unit with UnitController/NavMeshAgent";

        Report.Clear();
        _armed = true; _finished = false; _clickArmed = false;
        _targetReading = null; _controlReading = null; _targetClick = null; _controlClick = null;
        _targetOpened = false; _controlOpened = false;
        _originalPosition = _controller.transform.position;
        _armedAt = Now; _phase = Phase.Target; ArmPhase();
        EditorApplication.update -= Tick; EditorApplication.update += Tick;

        AppendHeader();
        if (!OpenForProbe("target", _target, out _targetOpened) ||
            !OpenForProbe("control", _control, out _controlOpened))
        {
            RestoreDoor("target", _target, _targetOpened);
            RestoreDoor("control", _control, _controlOpened);
            Report.AppendLine("RESULT=FAIL reason=door could not be opened through HouseRegistry");
            Emit();
            Detach();
            return "FAIL: a door could not be opened; see " + Out;
        }
        Report.AppendLine("probe=c13 door border (play only)");
        return "ARMED: house " + _target.Runtime.HouseId + " door " + _target.Index + "; output=" + Out;
    }

    private static double Now => Time.realtimeSinceStartupAsDouble;
    private static void ArmPhase() { _clickAt = Now; _clickArmed = false; }
    private static void Detach() => EditorApplication.update -= Tick;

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
            case Phase.Target: StepDoor("target", _target, _targetReading, ref _targetClick, Phase.Control); break;
            case Phase.Control: StepDoor("control", _control, _controlReading, ref _controlClick, Phase.Restore); break;
            case Phase.Restore: Finish(Verdict(), null); break;
            default: Finish(Verdict(), null); break;
        }
    }

    // ---------------------------------------------------------------- one door: measure, then player click
    private static void StepDoor(string tag, Door door, Reading reading, ref ClickResult click, Phase next)
    {
        if (!_clickArmed)
        {
            reading = Measure(tag, door);
            if (tag == "target") _targetReading = reading; else _controlReading = reading;
            click = new ClickResult { Note = "not started" };
            if (!reading.AFound || !reading.BFound)
            {
                click.Note = "an endpoint is off the NavMesh; no click issued";
                Report.AppendLine(tag + " click=skipped (" + click.Note + ")");
                _phase = next; ArmPhase(); return;
            }

            _clickStart = reading.A;
            _clickTarget = reading.B;
            if (!_agent.Warp(_clickStart))
            {
                click.Note = "NavMeshAgent.Warp refused " + V(_clickStart);
                Report.AppendLine(tag + " click=skipped (" + click.Note + ")");
                _phase = next; ArmPhase(); return;
            }
            click.Started = true; click.Start = _controller.transform.position; click.Target = _clickTarget;
            _controller.Stop();
            _controller.MoveTo(_clickTarget);
            Report.AppendLine(tag + " click=issued from=" + V(click.Start) + " to=" + V(click.Target) +
                               " route=UnitController.MoveTo (the same call a ground click issues)");
            _clickArmed = true; _clickAt = Now;
            return;
        }

        var end = _controller.transform.position;
        var elapsed = Now - _clickAt;
        var settled = !_agent.pathPending && !_agent.hasPath && elapsed > 1d;
        if (elapsed < ClickSeconds && !settled) return;

        _controller.Stop();
        click.End = end;
        click.Seconds = elapsed;
        click.ToTarget = Planar(end, _clickTarget);
        click.Reached = click.ToTarget <= ReachedMeters;
        var startSide = Mathf.Sign(SignedPlane(_clickStart, door));
        var endSide = Mathf.Sign(SignedPlane(end, door));
        click.CrossedPlane = startSide != endSide && Mathf.Abs(SignedPlane(end, door)) > 0.05f;
        Report.AppendLine(tag + " click=done end=" + V(end) + " moved=" + F2(Planar(_clickStart, end)) +
                          " toTarget=" + F2(click.ToTarget) + " reached=" + click.Reached +
                          " crossedDoorPlane=" + click.CrossedPlane + " seconds=" + F2((float)click.Seconds) +
                          " settled=" + settled);
        _phase = next; ArmPhase();
    }

    private static Reading Measure(string tag, Door door)
    {
        var reading = new Reading();
        HouseDoorLinkRules.Endpoints(door.Centre, door.Outward, out var rawA, out var rawB);
        var filter = FilterFor(door.AgentTypeId);
        reading.AFound = NavMesh.SamplePosition(rawA, out var hitA, HouseDoorLinkRules.SnapRadiusMeters, filter);
        reading.BFound = NavMesh.SamplePosition(rawB, out var hitB, HouseDoorLinkRules.SnapRadiusMeters, filter);
        reading.A = hitA.position; reading.B = hitB.position;
        Report.AppendLine(tag + " door house=" + door.Runtime.HouseId + " index=" + door.Index +
                          " centre=" + V(door.Centre) + " outward=" + V(door.Outward) +
                          " open=" + HouseRegistry.IsDoorOpen(door.Runtime.HouseId, door.Index) +
                          " linkValid=" + LinkValid(LinkHandle(door)) + " agentType=" + door.AgentTypeId);
        Report.AppendLine(tag + " raw endpoints start=" + V(rawA) + " end=" + V(rawB) +
                          " reach=" + F2(HouseDoorLinkRules.ReachMeters) + " width=" +
                          F2(HouseDoorLinkRules.WidthMeters));
        Report.AppendLine(tag + " sampled start found=" + reading.AFound + " point=" + V(reading.A) +
                          " end found=" + reading.BFound + " point=" + V(reading.B) +
                          " snapRadius=" + F2(HouseDoorLinkRules.SnapRadiusMeters));
        if (!reading.AFound || !reading.BFound) return reading;

        var tileMeters = ResolveBakeTileMeters();
        reading.AAdjusted = HouseDoorLinkBorderRules.TryAdjust(
            reading.A.x, reading.A.z, -door.Outward.x, -door.Outward.z, tileMeters,
            HouseDoorLinkBorderRules.BorderToleranceMeters, HouseDoorLinkBorderRules.NudgeMeters,
            out var ax, out var az);
        reading.BAdjusted = HouseDoorLinkBorderRules.TryAdjust(
            reading.B.x, reading.B.z, door.Outward.x, door.Outward.z, tileMeters,
            HouseDoorLinkBorderRules.BorderToleranceMeters, HouseDoorLinkBorderRules.NudgeMeters,
            out var bx, out var bz);
        reading.AdjustedA = reading.A; reading.AdjustedB = reading.B;
        if (reading.AAdjusted && NavMesh.SamplePosition(new Vector3(ax, reading.A.y, az), out var reA,
                HouseDoorLinkRules.SnapRadiusMeters, filter)) reading.AdjustedA = reA.position;
        if (reading.BAdjusted && NavMesh.SamplePosition(new Vector3(bx, reading.B.y, bz), out var reB,
                HouseDoorLinkRules.SnapRadiusMeters, filter)) reading.AdjustedB = reB.position;
        Report.AppendLine(tag + " link endpoints tileMeters=" + F2(tileMeters) + " tolerance=" +
                          F2(HouseDoorLinkBorderRules.BorderToleranceMeters) + " nudge=" +
                          F2(HouseDoorLinkBorderRules.NudgeMeters) + " startAdjusted=" + reading.AAdjusted +
                          " endAdjusted=" + reading.BAdjusted);
        Report.AppendLine(tag + " link endpoints start=" + V(reading.AdjustedA) + " end=" +
                          V(reading.AdjustedB) + " (the runtime uses these; the NavMeshLinkInstance does not expose them)");

        reading.Forward = Calculate(reading.AdjustedA, reading.AdjustedB, filter);
        reading.Backward = Calculate(reading.AdjustedB, reading.AdjustedA, filter);
        AppendPath(tag, "forward", reading.AdjustedA, reading.AdjustedB, reading.Forward);
        AppendPath(tag, "backward", reading.AdjustedB, reading.AdjustedA, reading.Backward);
        return reading;
    }

    // ---------------------------------------------------------------- resolution
    private static bool TryResolveTarget(out Door door)
    {
        door = null;
        if (!HouseDoorRuntime.TryGet(TargetHouseId, out var runtime) || !HasDoors(runtime) ||
            TargetDoorIndex < 0 || TargetDoorIndex >= runtime.Instance.Plan.doors.Length) return false;
        if (!TryDoorWorld(runtime, TargetDoorIndex, out var centre, out var outward)) return false;
        if (Planar(centre, TargetCentre) > FindRadius) return false;
        door = NewDoor(runtime, TargetDoorIndex, centre, outward);
        return true;
    }

    private static bool TryResolveControl(Door target, out Door door)
    {
        door = null;
        var best = float.MaxValue;
        var doors = target.Runtime.Instance.Plan.doors;
        for (var i = 0; i < doors.Length; i++)
        {
            if (i == target.Index || !TryDoorWorld(target.Runtime, i, out var centre, out var outward)) continue;
            var distance = Planar(centre, ControlHint);
            if (distance >= best) continue;
            best = distance;
            door = NewDoor(target.Runtime, i, centre, outward);
        }
        return door != null;
    }

    private static bool TryResolvePlayer()
    {
        if (!UnitManager.HasInstance) return false;
        var unit = UnitManager.Instance.FindFirstUnitByRole(UnitRole.Player);
        if (unit == null) return false;
        _controller = unit.Controller != null ? unit.Controller : unit.GetComponent<UnitController>();
        _agent = unit.GetComponent<NavMeshAgent>();
        return _controller != null && _agent != null && _agent.isOnNavMesh;
    }

    private static bool HasDoors(HouseDoorRuntime runtime) =>
        runtime != null && runtime.Instance != null && runtime.Instance.Plan != null &&
        runtime.Instance.Plan.doors != null;

    private static bool TryDoorWorld(HouseDoorRuntime runtime, int index, out Vector3 centre, out Vector3 outward)
    {
        centre = Vector3.zero; outward = Vector3.forward;
        var doors = runtime.Instance.Plan.doors;
        if (index < 0 || index >= doors.Length || doors[index] == null || doors[index].storey != 0) return false;
        return runtime.Instance.TryGetDoorWorld(index, out centre, out outward);
    }

    private static Door NewDoor(HouseDoorRuntime runtime, int index, Vector3 centre, Vector3 outward) =>
        new Door
        {
            Runtime = runtime, Index = index, Centre = centre, Outward = outward,
            AgentTypeId = RuntimeAgentType(runtime),
        };

    private static bool OpenForProbe(string tag, Door door, out bool openedByProbe)
    {
        var open = HouseRegistry.IsDoorOpen(door.Runtime.HouseId, door.Index);
        openedByProbe = false;
        Report.AppendLine(tag + " open-before=" + open + " locked=" + HouseRegistry.IsDoorLocked(
            door.Runtime.HouseId, door.Index) + " barricaded=" + HouseRegistry.IsDoorBarricaded(
            door.Runtime.HouseId, door.Index));
        if (open) return true;
        openedByProbe = HouseRegistry.TryOpenDoor(door.Runtime.HouseId, door.Index);
        return openedByProbe;
    }

    // ---------------------------------------------------------------- result / restore
    private static string Verdict()
    {
        var targetOk = _targetClick != null && _targetClick.Started && _targetClick.Reached;
        var controlOk = _controlClick != null && _controlClick.Started && _controlClick.Reached;
        var targetPath = _targetReading != null && _targetReading.Forward.Calculated &&
                         _targetReading.Forward.Status == NavMeshPathStatus.PathComplete;
        var controlPath = _controlReading != null && _controlReading.Forward.Calculated &&
                          _controlReading.Forward.Status == NavMeshPathStatus.PathComplete;
        var result = !controlOk ? "FAIL"
            : targetOk ? "PASS"
            : "TARGET_STILL_BLOCKED";
        Report.AppendLine("controls targetPathComplete=" + targetPath + " controlPathComplete=" + controlPath +
                          " targetClickReached=" + targetOk + " controlClickReached=" + controlOk);
        return result;
    }

    private static void Finish(string result, string note)
    {
        if (_finished) return;
        _finished = true;
        if (_controller != null)
        {
            _controller.Stop();
            if (_controller.IsDirectDriving) _controller.EndDirectDrive();
        }
        RestoreDoor("target", _target, _targetOpened);
        RestoreDoor("control", _control, _controlOpened);
        if (_controller != null && !_agent.Warp(_originalPosition))
            Report.AppendLine("player restore=WARP-REFUSED original=" + V(_originalPosition));
        if (_controller != null) Report.AppendLine("player restore position=" +
            V(_controller.transform.position) + " original=" + V(_originalPosition));
        Report.AppendLine("RESULT=" + result + (string.IsNullOrEmpty(note) ? "" : " note=" + note));
        Report.AppendLine("utc=" + DateTime.UtcNow.ToString("o", Inv) + " elapsedSeconds=" +
                          F2((float)(Now - _armedAt)));
        Emit();
        Detach();
    }

    private static void RestoreDoor(string tag, Door door, bool openedByProbe)
    {
        if (door == null) return;
        if (!openedByProbe)
        {
            Report.AppendLine(tag + " restore=left-open (was open before the probe)");
            return;
        }
        var closed = HouseRegistry.TryCloseDoor(door.Runtime.HouseId, door.Index);
        Report.AppendLine(tag + " restore close=" + closed + " open=" +
                          HouseRegistry.IsDoorOpen(door.Runtime.HouseId, door.Index) + " linkValid=" +
                          LinkValid(LinkHandle(door)));
    }

    // ---------------------------------------------------------------- link / navmesh / formatting
    private static int RuntimeAgentType(HouseDoorRuntime runtime)
    {
        var field = typeof(HouseDoorRuntime).GetField("_linkAgentTypeId",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        return field != null && field.GetValue(runtime) is int id ? id : ProbeAgentTypeId;
    }

    private static NavMeshLinkInstance LinkHandle(Door door)
    {
        var field = typeof(HouseDoorRuntime).GetField("_links",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        if (field == null || !(field.GetValue(door.Runtime) is Array links)) return default;
        if (door.Index < 0 || door.Index >= links.Length) return default;
        return links.GetValue(door.Index) is NavMeshLinkInstance handle ? handle : default;
    }

    private static bool LinkValid(NavMeshLinkInstance handle) => NavMesh.IsLinkValid(handle);

    private static int ProbeAgentTypeId =>
        NavMesh.GetSettingsCount() > 0 ? NavMesh.GetSettingsByIndex(0).agentTypeID : 0;

    private static NavMeshQueryFilter FilterFor(int agentTypeId) =>
        new NavMeshQueryFilter { agentTypeID = agentTypeId, areaMask = NavMesh.AllAreas };

    private static PathResult Calculate(Vector3 from, Vector3 to, NavMeshQueryFilter filter)
    {
        var path = new NavMeshPath();
        var calculated = NavMesh.CalculatePath(from, to, filter, path);
        var corners = path.corners;
        var end = corners.Length > 0 ? corners[corners.Length - 1] : Vector3.zero;
        return new PathResult
        {
            Calculated = calculated, Status = path.status, Corners = corners.Length, End = end,
            Length = PathLength(path), EndToB = Planar(end, to),
        };
    }

    private static float PathLength(NavMeshPath path)
    {
        var corners = path.corners;
        var total = 0f;
        for (var i = 1; i < corners.Length; i++) total += Vector3.Distance(corners[i - 1], corners[i]);
        return total;
    }

    private static void AppendPath(string tag, string direction, Vector3 from, Vector3 to, PathResult path) =>
        Report.AppendLine(tag + " calculatePath " + direction + " from=" + V(from) + " to=" + V(to) +
                          " calc=" + path.Calculated + " status=" + path.Status + " length=" +
                          F2(path.Length) + " corners=" + path.Corners + " end=" + V(path.End) +
                          " endToB=" + F2(path.EndToB));

    private static float ResolveBakeTileMeters()
    {
        var profile = MovementGroundingSettings.Active;
        if (profile == null) return HouseDoorLinkBorderRules.DefaultTileSizeMeters;
        var tileMeters = profile.NavMeshTileSize * profile.NavMeshVoxelSize;
        return tileMeters > 0f ? tileMeters : HouseDoorLinkBorderRules.DefaultTileSizeMeters;
    }

    private static void AppendHeader()
    {
        Report.AppendLine("# c13-door-border-probe");
        Report.AppendLine("time=" + F2(Time.time) + " frame=" + Time.frameCount + " playing=" +
                          Application.isPlaying + " agentType=" + ProbeAgentTypeId);
        Report.AppendLine("target=house " + TargetHouseId + " door " + TargetDoorIndex + " near " +
                          V(TargetCentre) + " findRadius=" + F1(FindRadius));
        Report.AppendLine("player='" + _controller.name + "' agentType=" + _agent.agentTypeID +
                          " start=" + V(_originalPosition));
        Report.AppendLine("tileMetersResolved=" + F2(ResolveBakeTileMeters()) + " (profile tile voxels x voxel size)");
    }

    private static void Emit()
    {
        var directory = Path.GetDirectoryName(Out);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        File.WriteAllText(Out, Report.ToString());
    }

    private static float SignedPlane(Vector3 point, Door door)
    {
        var dx = point.x - door.Centre.x; var dz = point.z - door.Centre.z;
        return dx * door.Outward.x + dz * door.Outward.z;
    }

    private static float Planar(Vector3 a, Vector3 b) =>
        Mathf.Sqrt((a.x - b.x) * (a.x - b.x) + (a.z - b.z) * (a.z - b.z));

    private static string V(Vector3 v) => "(" + F2(v.x) + "," + F2(v.y) + "," + F2(v.z) + ")";
    private static string F1(float value) => value.ToString("F1", Inv);
    private static string F2(float value) => value.ToString("F2", Inv);
}
#endif
