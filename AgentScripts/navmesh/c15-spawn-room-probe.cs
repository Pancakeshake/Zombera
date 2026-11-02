#if UNITY_EDITOR
// c15-spawn-room-probe.cs — play-only probe for the spawn room partial path in tile (9,8).
// Each door close gets a carve settle before measuring; one real MoveTo; player and doors restored.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Interiors;
using Zombera.World;
public static class C15SpawnRoomProbe
{
    private static readonly Vector3 Spawn = new Vector3(9750.004f, 30.660f, 8028.914f);
    private static readonly Vector3 Control = new Vector3(9750.004f, 30.660f, 8012.000f);
    private const float BudgetSeconds = 30f;
    private const float DriveSeconds = 14f;
    private const float ArrivalMeters = 0.65f;
    // DoorBlocker only toggles obstacle.enabled (109-116), so the carve lands on a later NavMesh update; the
    // game's own door pathing waits 1 s for exactly that (UnitController.DoorPathing.cs:141) — 0.1 s was too short.
    private const float SettleSeconds = 1f;
    // The door loop stops here: 30 s budget - 14 s drive - four 1 s settles (door, allClosed, MoveTo, final).
    private const float PreDriveDeadlineSeconds = BudgetSeconds - DriveSeconds - 4f * SettleSeconds;
    private const double WallBudgetSeconds = BudgetSeconds + 10f;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly StringBuilder Sb = new StringBuilder(8192);
    private static string Root => Directory.GetParent(Application.dataPath).FullName;
    private static string TextPath => Path.Combine(Root, "artifacts", "navmesh-fix", "c15-spawn-room-probe.txt");
    private static bool _armed, _finished, _sawOffMesh, _sawPath, _sawDirectDriveInDrive, _asFoundRecorded;
    private static Phase _phase;
    private static double _armedAt, _phaseAt, _driveStart;
    private static UnitController _controller;
    private static Transform _player;
    private static NavMeshAgent _agent;
    private static Vector3 _originalPosition, _from, _endPosition;
    private static Quaternion _originalRotation;
    private static HouseHandle _house;
    private static List<DoorInfo> _doors;
    private static List<int> _openedByProbe, _openedOnWay, _asFoundOpen;
    private static NavMeshQueryFilter _filter;
    private static int _doorIndex, _framesPrinted;
    private static float _lastDistance, _remaining;
    private static NavMeshPathStatus _pathStatus;
    private static double Now => Time.realtimeSinceStartupAsDouble;
    private enum Phase { Scan, SpawnWait, DoorStep, DoorSettle, RestoreDoors, AllClosedSettle, DriveStart, MoveToSettle, Drive, RestoreAfterDrive, FinalLog }
    private sealed class DoorInfo
    {
        public int Index; public Vector3 Centre;
        public bool Locked; public bool Barricaded;
        public bool OriginalOpen; public bool TouchesSpawnRoom;
    }
    private struct PathFacts
    {
        public bool Calculated; public NavMeshPathStatus Status;
        public float Length; public int Corners;
    }
    public static string Begin()
    {
        if (!Application.isPlaying) return "REFUSED: play mode only; this probe moves the player and opens doors";
        if (_armed) return "REFUSED: a c15 spawn-room pass is already armed";
        _armed = true; _finished = false; _doorIndex = 0; _asFoundRecorded = false;
        Sb.Clear();
        Sb.AppendLine("################ c15 spawn room partial path");
        Header(Sb);
        var directAtBegin = ResolvePlayer(out _) is UnitController atBegin && atBegin.IsDirectDriving;
        Sb.AppendLine("beginCheck IsDirectDriving=" + YesNo(directAtBegin));
        if (directAtBegin) { _armed = false; return "REFUSED: run invalid, player in direct control at Begin (IsDirectDriving=yes)"; }
        _phase = Phase.Scan; _armedAt = Now; _phaseAt = Now;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
        return "ARMED: c15 spawn room probe; IsDirectDriving=no output='" + TextPath + "'";
    }
    private static void Tick()
    {
        if (!_armed || _finished) return;
        if (!Application.isPlaying) { Finish("FAIL: play mode ended before the probe finished"); return; }
        if (Now - _armedAt > WallBudgetSeconds) { Finish("FAIL: wall-clock budget exceeded before the probe finished"); return; }
        try { Step(); }
        catch (Exception exception) { Finish("FAIL: exception " + exception.GetType().Name + ": " + exception.Message); }
    }
    private static void Step()
    {
        switch (_phase)
        {
            case Phase.Scan: StepScan(); break;
            case Phase.SpawnWait: StepSpawnWait(); break;
            case Phase.DoorStep: StepDoor(); break;
            case Phase.DoorSettle: StepDoorSettle(); break;
            case Phase.RestoreDoors: StepRestoreDoors(); break;
            case Phase.AllClosedSettle: StepAllClosedSettle(); break;
            case Phase.DriveStart: StepDriveStart(); break;
            case Phase.MoveToSettle: StepMoveToSettle(); break;
            case Phase.Drive: StepDrive(); break;
            case Phase.RestoreAfterDrive: StepRestoreAfterDrive(); break;
            case Phase.FinalLog: StepFinalLog(); break;
        }
    }
    private static void StepScan()
    {
        _controller = ResolvePlayer(out var playerNote);
        if (_controller == null) { Finish("FAIL: no player UnitController"); return; }
        _player = _controller.transform;
        _agent = _controller.GetComponent<NavMeshAgent>();
        // Recorded here, before the first guard below can call RestorePlayer with these values.
        _originalPosition = _player.position;
        _originalRotation = _player.rotation;
        Sb.AppendLine("player='" + _player.name + "' role=" + _controller.Role + " (" + playerNote + ") pos=" + V(_originalPosition));
        Sb.AppendLine("agent=" + (_agent == null ? "none" : "present enabled=" + YesNo(_agent.enabled) +
                      " onNavMesh=" + YesNo(_agent.isOnNavMesh) + " type=" + _agent.agentTypeID) +
                      " control=" + V(Control));
        // Direct drive would make the warp and every later order void, so refuse before touching anything.
        if (GuardDirectDrive("before warp")) return;
        if (_agent != null && _agent.enabled && _agent.isOnNavMesh) { _agent.ResetPath(); _agent.Warp(Spawn); }
        else _player.position = Spawn;
        _phase = Phase.SpawnWait; _phaseAt = Now;
    }
    private static void StepSpawnWait()
    {
        var waited = (float)(Now - _phaseAt);
        if (waited < SettleSeconds) return;
        _from = _player.position;
        Sb.AppendLine("spawnUsed=" + V(_from) + " distanceToControl=" + F2(Xz(_from, Control)));
        if (!TryResolveHouse(Spawn, out _house, out var houseNote))
        {
            RestorePlayer(_agent, _player, _originalPosition, _originalRotation);
            Finish("FAIL: no registered house at the spawn (" + houseNote + ")");
            return;
        }
        var instance = _house.Instance;
        var room = ResolveRoom(instance, Spawn);
        _doors = new List<DoorInfo>(8);
        CollectDoors(_house, room, _doors, Sb);
        Sb.AppendLine("house id=" + _house.Id + " key='" + (instance != null ? instance.ArchetypeKey : "?") +
                      "' pos=" + V(instance != null ? instance.Position : Vector3.zero) + " room=" + room +
                      " (" + houseNote + ") doors=" + _doors.Count);
        _filter = Filter();
        AppendPathRow(Sb, "initial", MeasurePath(_from, Control, _filter), Control, waited);
        // Record every door's as-found state before any close/open, then never re-read it as truth.
        _asFoundOpen = new List<int>(4);
        for (var i = 0; i < _doors.Count; i++)
        {
            var door = _doors[i];
            door.OriginalOpen = HouseRegistry.IsDoorOpen(_house.Id, door.Index);
            door.Locked = HouseRegistry.IsDoorLocked(_house.Id, door.Index);
            door.Barricaded = HouseRegistry.IsDoorBarricaded(_house.Id, door.Index);
            if (door.OriginalOpen) _asFoundOpen.Add(door.Index);
            Sb.AppendLine("doorAsFound i=" + door.Index + " open=" + YesNo(door.OriginalOpen) +
                          " locked=" + YesNo(door.Locked) + " barricaded=" + YesNo(door.Barricaded) +
                          " roomDoor=" + YesNo(door.TouchesSpawnRoom) + " centre=" + V(door.Centre) +
                          " distSpawn=" + F2(Xz(door.Centre, Spawn)));
        }
        _asFoundRecorded = true;
        Sb.AppendLine("doorsFoundOpen=" + DoorIndexes(_asFoundOpen));
        if (GuardDirectDrive("before closeAll")) return;
        // Closed-door case: every room door shut; the carve needs a settle before the query.
        Sb.AppendLine("closeAll tag=allClosed doors=" + _doors.Count + " " + CloseAllDoors());
        _phase = Phase.AllClosedSettle; _phaseAt = Now;
    }
    private static void StepAllClosedSettle()
    {
        var waited = (float)(Now - _phaseAt);
        if (waited < SettleSeconds) return;
        AppendPathRow(Sb, "allClosed", MeasurePath(_from, Control, _filter), Control, waited);
        _openedByProbe = new List<int>(4); _doorIndex = 0;
        _phase = Phase.DoorStep;
    }
    private static void StepDoor()
    {
        if (_doorIndex >= _doors.Count) { _phase = Phase.RestoreDoors; return; }
        if (Now - _armedAt > PreDriveDeadlineSeconds)
        {
            Sb.AppendLine("budget=doorLoopStopped at i=" + _doorIndex + " to keep DriveSeconds");
            _phase = Phase.RestoreDoors;
            return;
        }
        var door = _doors[_doorIndex];
        if (GuardDirectDrive("before openDoor i=" + door.Index)) return;
        var changed = HouseRegistry.TryOpenDoor(_house.Id, door.Index);
        Sb.AppendLine("openDoor i=" + door.Index + " try=" + YesNo(changed) + " nowOpen=" +
                      YesNo(HouseRegistry.IsDoorOpen(_house.Id, door.Index)) + " locked=" +
                      YesNo(HouseRegistry.IsDoorLocked(_house.Id, door.Index)) + " barricaded=" +
                      YesNo(HouseRegistry.IsDoorBarricaded(_house.Id, door.Index)));
        if (changed) _openedByProbe.Add(door.Index);
        _phase = Phase.DoorSettle; _phaseAt = Now;
    }
    private static void StepDoorSettle()
    {
        var waited = (float)(Now - _phaseAt);
        if (waited < SettleSeconds) return;
        AppendPathRow(Sb, "afterDoor" + _doors[_doorIndex].Index, MeasurePath(_from, Control, _filter), Control, waited);
        _doorIndex++;
        _phase = Phase.DoorStep;
    }
    private static void StepRestoreDoors()
    {
        RestoreDoorsToAsFound("restoreDoor"); _phase = Phase.DriveStart;
    }
    // ONE real order, from spawn to control with every room door closed; doors go back to as-found after.
    private static void StepDriveStart()
    {
        if (GuardDirectDrive("before closeAllForMoveTo")) return;
        Sb.AppendLine("closeAllForMoveTo target=" + V(Control) + " asFoundOpen=" + DoorIndexes(_asFoundOpen) +
                      " " + CloseAllDoors());
        _phase = Phase.MoveToSettle; _phaseAt = Now;
    }
    // The closed doors' carve must be in the mesh before the measurement and the MoveTo that follows it.
    private static void StepMoveToSettle()
    {
        var waited = (float)(Now - _phaseAt);
        if (waited < SettleSeconds) return;
        if (GuardDirectDrive("before MoveTo measure")) return;
        AppendPathRow(Sb, "allClosedBeforeMoveTo", MeasurePath(_from, Control, _filter), Control, waited);
        Sb.AppendLine("moveTo target=" + V(Control) + " doorsClosed=all settled=" + F2(waited) + "s");
        _controller.MoveTo(Control);
        _driveStart = Now;
        _lastDistance = Xz(_player.position, Control); _endPosition = _player.position;
        _pathStatus = NavMeshPathStatus.PathInvalid;
        _remaining = -1f; _sawOffMesh = false; _sawPath = false; _sawDirectDriveInDrive = false;
        _openedOnWay = new List<int>(4); _framesPrinted = 0;
        PrintDriveFrame();
        _phase = Phase.Drive;
    }
    private static void StepDrive()
    {
        TrackDrive();
        if (_framesPrinted < 3) PrintDriveFrame();
        // The drive owns its full DriveSeconds; the door loop reserved that time in advance.
        if (Now - _driveStart >= DriveSeconds)
        {
            LogDrive(); _phase = Phase.RestoreAfterDrive; _phaseAt = Now;
            return;
        }
        if (_lastDistance <= ArrivalMeters && (_agent == null || !_agent.pathPending))
        {
            LogDrive(); _phase = Phase.RestoreAfterDrive; _phaseAt = Now;
        }
    }
    private static void TrackDrive()
    {
        _lastDistance = Xz(_player.position, Control);
        _endPosition = _player.position;
        if (_controller != null && _controller.IsDirectDriving) _sawDirectDriveInDrive = true;
        if (_agent == null) return;
        if (_agent.hasPath) { _pathStatus = _agent.path.status; _sawPath = true; }
        _remaining = _agent.remainingDistance;
        _sawOffMesh |= _agent.isOnOffMeshLink;
        for (var i = 0; i < _doors.Count; i++)
            if (HouseRegistry.IsDoorOpen(_house.Id, _doors[i].Index) &&
                !_openedOnWay.Contains(_doors[i].Index)) _openedOnWay.Add(_doors[i].Index);
    }
    // One row per update for the first 3 updates after MoveTo: who owns the tick, and why.
    private static void PrintDriveFrame()
    {
        var driving = _controller != null && _controller.IsDirectDriving;
        var hasPath = _agent != null && _agent.hasPath;
        var pending = _agent != null && _agent.pathPending;
        var stopped = _agent != null && _agent.isStopped;
        var velocity = _agent != null ? _agent.velocity : Vector3.zero;
        var status = _agent != null ? _agent.path.status.ToString() : "noAgent";
        var target = _controller != null && _controller.HasMoveTarget ? V(_controller.MoveTarget) : "n/a(hasMoveTarget=false)";
        Sb.AppendLine("driveFrame f=" + _framesPrinted +
                      " sinceMoveTo=" + F2((float)(Now - _driveStart)) + "s" +
                      " IsDirectDriving=" + YesNo(driving) +
                      " hasPath=" + YesNo(hasPath) + " pathPending=" + YesNo(pending) +
                      " pathStatus=" + status + " isStopped=" + YesNo(stopped) +
                      " velocity=" + V(velocity) + " moveTarget=" + target);
        _framesPrinted++;
    }
    private static void LogDrive()
    {
        var arrived = _lastDistance <= ArrivalMeters;
        // Only a status the agent actually held; the starting PathInvalid sentinel is not a result.
        var status = _sawPath ? _pathStatus.ToString() : "none(hasPath never true)";
        Sb.AppendLine("drive result=" + (arrived ? "arrived" : "not-arrived") + " start=" + V(_from) +
                      " end=" + V(_endPosition) + " moved=" + F2(Xz(_from, _endPosition)) +
                      " endDistanceToControl=" + F2(_lastDistance) + " pathStatus=" + status +
                      " remainingDistance=" + (_remaining < 0f ? "n/a" : F2(_remaining)) +
                      " isOnOffMeshLinkSeen=" + YesNo(_sawOffMesh) +
                      " IsDirectDrivingSeen=" + YesNo(_sawDirectDriveInDrive) +
                      " elapsed=" + F1((float)(Now - _driveStart)) + "s");
        Sb.AppendLine("doorsOpenedOnWay=" + DoorIndexes(_openedOnWay) +
                      " doorsOpenedByProbeButStillOpen=" + DoorIndexes(StillOpen(_house, _openedByProbe)));
    }
    private static void StepRestoreAfterDrive()
    {
        RestoreDoorsToAsFound("restoreAfterDriveDoor");
        RestorePlayer(_agent, _player, _originalPosition, _originalRotation);
        _phase = Phase.FinalLog; _phaseAt = Now;
    }
    private static void StepFinalLog()
    {
        if (Now - _phaseAt < SettleSeconds) return;
        Sb.AppendLine("finalDoors=" + DoorStates() + " asFoundOpen=" + DoorIndexes(_asFoundOpen) +
                      " playerRestored=" + V(_player.position) + " original=" + V(_originalPosition) +
                      " elapsed=" + F1((float)(Now - _armedAt)) + "s");
        Sb.AppendLine("codePath=UnitController.NavAgentTick -> TryOpenClosedDoorOnPartialPath -> " +
                      "HouseRegistry.TryOpenDoor -> DoorBlocker carve update; HouseDoorRuntime.ApplyDoorLink only for open doors");
        Finish("PASS: probe ran");
    }
    // Returns true (and finishes FAIL) when the player is in direct control, which resets the
    // path every tick and makes the click test void. It does not try to leave direct control.
    private static bool GuardDirectDrive(string where)
    {
        var driving = _controller != null && _controller.IsDirectDriving;
        Sb.AppendLine("directDriveCheck at=" + where + " IsDirectDriving=" + YesNo(driving));
        if (!driving) return false;
        Sb.AppendLine("directDriveGuard=FAIL at=" + where + "; leaving direct control is not attempted");
        RestoreDoorsToAsFound("guardRestoreDoor");
        RestorePlayer(_agent, _player, _originalPosition, _originalRotation);
        Finish("FAIL: player in direct control; no click test");
        return true;
    }
    private static void RestoreDoorsToAsFound(string tag)
    {
        // No as-found state yet means no door may be touched: OriginalOpen defaults to false and
        // closing an open door would change the house before the probe has read it.
        if (!_asFoundRecorded || !_house.IsValid || _doors == null) { Sb.AppendLine(tag + " skipped=noAsFoundStates"); return; }
        var changed = new List<string>(_doors.Count);
        for (var i = 0; i < _doors.Count; i++)
        {
            var door = _doors[i];
            if (HouseRegistry.IsDoorOpen(_house.Id, door.Index) == door.OriginalOpen) continue;
            var ok = door.OriginalOpen
                ? HouseRegistry.TryOpenDoor(_house.Id, door.Index)
                : HouseRegistry.TryCloseDoor(_house.Id, door.Index);
            changed.Add(door.Index + ":" + (ok ? "ok" : "refused"));
        }
        Sb.AppendLine(tag + " restored=" + (changed.Count == 0 ? "none-changed" : string.Join(",", changed)) +
                      " final=" + DoorStates() + " asFoundOpen=" + DoorIndexes(_asFoundOpen));
    }
    private static string CloseAllDoors()
    {
        var closed = 0;
        for (var i = 0; i < _doors.Count; i++)
            if (HouseRegistry.TryCloseDoor(_house.Id, _doors[i].Index)) closed++;
        return "callOk=" + closed + "/" + _doors.Count;
    }
    private static void CollectDoors(HouseHandle house, int room, List<DoorInfo> doors, StringBuilder sb)
    {
        var instance = house.Instance;
        var plan = instance != null ? instance.Plan : null;
        if (plan == null || plan.doors == null) { sb.AppendLine("plan=none (no door records)"); return; }
        var allGround = 0;
        for (var i = 0; i < plan.doors.Length; i++)
        {
            var record = plan.doors[i];
            if (record == null || record.storey != 0) continue;
            allGround++;
            var touches = room < 0 || DoorTouchesRoom(plan, record, room);
            if (room >= 0 && !touches) continue;
            if (!instance.TryGetDoorWorld(i, out var centre, out _)) continue;
            doors.Add(new DoorInfo { Index = i, Centre = centre, TouchesSpawnRoom = touches });
        }
        if (doors.Count == 0 && room >= 0 && allGround > 0)
        {
            sb.AppendLine("roomDoorFilter=empty; falling back to every ground-floor door");
            for (var i = 0; i < plan.doors.Length; i++)
            {
                var record = plan.doors[i];
                if (record == null || record.storey != 0) continue;
                if (!instance.TryGetDoorWorld(i, out var centre, out _)) continue;
                doors.Add(new DoorInfo { Index = i, Centre = centre, TouchesSpawnRoom = false });
            }
        }
    }
    private static bool DoorTouchesRoom(HousePlanData plan, HouseDoorRecord door, int room)
    {
        int ax, az, bx, bz;
        if (door.vertical) { ax = door.line - 1; az = door.span; bx = door.line; bz = door.span; }
        else { ax = door.span; az = door.line - 1; bx = door.span; bz = door.line; }
        return CellRoom(plan, ax, az) == room || CellRoom(plan, bx, bz) == room;
    }
    private static int CellRoom(HousePlanData plan, int x, int z)
    {
        if (plan == null || x < 0 || z < 0 || x >= plan.width || z >= plan.depth) return -2;
        return plan.RoomAt(0, x, z);
    }
    private static int ResolveRoom(HouseInstance instance, Vector3 point)
    {
        var plan = instance != null ? instance.Plan : null;
        if (plan == null) return -1;
        var local = instance.WorldToLocal(point);
        return plan.TryLocalToCell(local, out var x, out var z) ? plan.RoomAt(0, x, z) : -1;
    }
    private static PathFacts MeasurePath(Vector3 from, Vector3 to, NavMeshQueryFilter filter)
    {
        var path = new NavMeshPath();
        var facts = new PathFacts { Calculated = NavMesh.CalculatePath(from, to, filter, path), Status = path.status };
        var corners = path.corners;
        for (var i = 1; i < corners.Length; i++) facts.Length += Vector3.Distance(corners[i - 1], corners[i]);
        facts.Corners = corners.Length;
        return facts;
    }
    private static void AppendPathRow(StringBuilder sb, string tag, PathFacts facts, Vector3 to, float settled)
    {
        sb.AppendLine("path tag=" + tag + " settled=" + F2(settled) + "s calculated=" + YesNo(facts.Calculated) +
                      " status=" + facts.Status + " length=" + F2(facts.Length) + " corners=" + facts.Corners +
                      " straight=" + F2(Xz(Spawn, to)) + " complete=" + YesNo(facts.Status == NavMeshPathStatus.PathComplete));
    }
    private static UnitController ResolvePlayer(out string note)
    {
        var controllers = UnityEngine.Object.FindObjectsByType<UnitController>(FindObjectsInactive.Exclude,
            FindObjectsSortMode.None);
        for (var i = 0; i < controllers.Length; i++)
            if (controllers[i] != null && controllers[i].Role == UnitRole.Player)
            {
                note = "role Player";
                return controllers[i];
            }
        note = controllers.Length > 0 ? "first UnitController (no Player role found)" : "none";
        return controllers.Length > 0 ? controllers[0] : null;
    }
    private static bool TryResolveHouse(Vector3 point, out HouseHandle house, out string note)
    {
        if (HouseRegistry.TryGetHouseAt(point, out house) && house.IsValid) { note = "TryGetHouseAt"; return true; }
        var houses = new HouseHandle[16];
        var count = HouseRegistry.FindHousesNear(point, 6f, houses);
        for (var i = 0; i < count; i++)
        {
            var candidate = houses[i];
            if (!candidate.IsValid || candidate.Instance == null) continue;
            if (!candidate.Instance.ContainsWorld(point, 2f, out _)) continue;
            house = candidate;
            note = "FindHousesNear";
            return true;
        }
        house = default;
        note = "none";
        return false;
    }
    private static void RestorePlayer(NavMeshAgent agent, Transform player, Vector3 position, Quaternion rotation)
    {
        if (agent != null && agent.enabled)
        {
            if (agent.hasPath) agent.ResetPath();
            if (agent.isOnNavMesh) agent.Warp(position);
            else player.position = position;
        }
        else player.position = position;
        player.rotation = rotation;
    }
    private static NavMeshQueryFilter Filter()
    {
        var service = StreamingNavMeshTileService.ResolveRuntimeAuthority();
        return new NavMeshQueryFilter
        {
            areaMask = NavMesh.AllAreas,
            agentTypeID = service != null ? service.PrimaryAgentTypeId : 0,
        };
    }
    private static List<int> StillOpen(HouseHandle house, List<int> indices)
    {
        var open = new List<int>(indices.Count);
        for (var i = 0; i < indices.Count; i++)
            if (HouseRegistry.IsDoorOpen(house.Id, indices[i])) open.Add(indices[i]);
        return open;
    }
    private static string DoorStates()
    {
        if (!_house.IsValid || _doors == null) return "none";
        var parts = new List<string>(_doors.Count);
        for (var i = 0; i < _doors.Count; i++)
            parts.Add(_doors[i].Index + ":" +
                      (HouseRegistry.IsDoorOpen(_house.Id, _doors[i].Index) ? "open" : "closed"));
        return string.Join(",", parts);
    }
    private static void Header(StringBuilder sb) =>
        sb.AppendLine("time=" + F2(Time.time) + " frame=" + Time.frameCount + " playing=" + Application.isPlaying +
                      " utc=" + DateTime.UtcNow.ToString("o", Inv));
    private static void Finish(string note)
    {
        if (_finished) return;
        _finished = true; _armed = false;
        EditorApplication.update -= Tick;
        Sb.AppendLine("RESULT=" + note);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(TextPath) ?? ".");
            File.WriteAllText(TextPath, Sb.ToString());
        }
        catch (Exception exception) { Debug.LogWarning("[c15] could not write " + TextPath + ": " + exception.Message); }
        Debug.Log("[c15] " + note);
    }
    // Door indexes are always spelled as the key's value, so no bare list can be misread.
    private static string DoorIndexes(List<int> indexes) =>
        indexes == null || indexes.Count == 0 ? "doorIndexes(none)" : "doorIndexes(" + string.Join(",", indexes) + ")";
    private static string YesNo(bool value) => value ? "yes" : "no";
    private static float Xz(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;
    private static string F1(float value) => value.ToString("F1", Inv);
    private static string F2(float value) => value.ToString("F2", Inv);
    private static string V(Vector3 v) => "(" + F2(v.x) + "," + F2(v.y) + "," + F2(v.z) + ")";
}
#endif
