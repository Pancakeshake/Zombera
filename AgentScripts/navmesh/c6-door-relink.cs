#if UNITY_EDITOR
// c6-door-relink.cs — NavMesh c6 slot, PLAY MODE, one call, live code.
//
// door-relink-probe: HouseDoorRuntime#1493 door=1 at (9696.07, 30.68, 8064.77) reported CalculatePath(a,b)
// PathPartial, stalling 1.42 m short of b. Read the live link, replace it with a fresh one built from the door
// runtime's own parameters at the same sampled endpoints, then run the same path. A second door of the same
// house (nearest z = 8058.77) is the read-only control: measured before and after, never re-added.
//
// HouseDoorRuntime.Links.cs: bidirectional, width 0.9, costModifier -1, area 0, agent type _linkAgentTypeId.
// NavMeshLinkInstance exposes only id/valid/owner, so the stored endpoint/width/cost/area/agent type cannot be
// read back; the probe prints the runtime's intent and says so. Play mode only, one call, no scene/asset writes;
// writes artifacts/navmesh-fix/c6-door-relink.txt and restores the runtime _links handle (opened doors closed).
using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Interiors;
using Zombera.World.City.Interiors;
using Zombera.World.Interiors;

public static class C6DoorRelink
{
    private const string Out = "A:/Zombera/artifacts/navmesh-fix/c6-door-relink.txt";
    private const float FindRadius = 1f;
    private const float WithinMeters = 0.5f;
    private const string TargetLabel = "(9696.07,8064.77)";
    private const string ControlLabel = "(9696.07,8058.77)";
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private const BindingFlags StaticPrivate = BindingFlags.Static | BindingFlags.NonPublic;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly Vector3 Target = new Vector3(9696.07f, 0f, 8064.77f);
    private static readonly Vector3 Control = new Vector3(9696.07f, 0f, 8058.77f);
    private static readonly PropertyInfo LinkId =
        typeof(NavMeshLinkInstance).GetProperty("id", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

    private sealed class Door
    {
        public HouseDoorRuntime Runtime;
        public int Index;
        public Vector3 Centre, Outward;
        public float DistanceXz;
        public int AgentTypeId;
    }

    private sealed class Reading
    {
        public bool LinkValid, AFound, BFound;
        public NavMeshLinkInstance Handle;
        public Vector3 A, B;
        public PathResult Path;
    }

    private struct PathResult
    {
        public bool Calculated;
        public NavMeshPathStatus Status;
        public int Corners;
        public Vector3 End;
        public float Length, EndToB;
    }

    private sealed class RelinkResult { public bool SessionSafe = true; public bool Replaced; }

    public static string Run()
    {
        if (!Application.isPlaying) return "REFUSED: not playing";
        if (!TryFindDoorNear(Target, out var target))
            return "target door not found within " + F1(FindRadius) + " m of " + TargetLabel;
        if (LinksOf(target.Runtime) == null)
            return "target runtime has no _links array; refusing to inspect or mutate";

        var sb = new StringBuilder();
        AppendHeader(sb, target);
        if (!TryFindNearestDoor(target.Runtime, Control, target.Index, out var control))
            return "control door not found on house " + target.Runtime.HouseId;

        if (!EnsureOpen(sb, "target", target, out var targetOpened))
        {
            Emit(sb);
            return "target door could not be opened; nothing changed";
        }

        var before = ReadDoor(sb, "target-before", target);
        var controlReady = EnsureOpen(sb, "control", control, out var controlOpened);
        var controlBefore = controlReady ? ReadDoor(sb, "control-before", control) : null;
        var relink = Relink(sb, target, before);
        var after = AppendAfter(sb, "target-after", target, before, false);
        if (controlBefore != null) AppendAfter(sb, "control-after", control, controlBefore, true);

        AppendVerdict(sb, relink, before, after);
        RestoreDoor(sb, "target", target, targetOpened, relink.SessionSafe);
        if (controlBefore != null) RestoreDoor(sb, "control", control, controlOpened, true);
        sb.AppendLine("session=" + (relink.SessionSafe
            ? "can continue (runtime _links handle restored; counters consistent)"
            : "MUST END (runtime handle could not be restored)"));
        Emit(sb);
        return "house=" + target.Runtime.HouseId + " door=" + target.Index + " before=" + before.Path.Status +
               " after=" + after.Status + " -> " + Out;
    }
    // ---------------------------------------------------------------- find the doors
    private static bool TryFindDoorNear(Vector3 near, out Door best)
    {
        best = null;
        var bestDistance = FindRadius;
        var runtimes = UnityEngine.Object.FindObjectsByType<HouseDoorRuntime>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (var r = 0; r < runtimes.Length; r++)
        {
            var runtime = runtimes[r];
            if (!HasDoors(runtime)) continue;
            var doors = runtime.Instance.Plan.doors;
            for (var i = 0; i < doors.Length; i++)
            {
                if (!TryDoorWorld(runtime, i, out var centre, out var outward)) continue;
                var distance = Xz(centre, near);
                if (distance > bestDistance) continue;
                bestDistance = distance;
                best = NewDoor(runtime, i, centre, outward, distance);
            }
        }
        return best != null;
    }

    private static bool TryFindNearestDoor(HouseDoorRuntime runtime, Vector3 near, int exclude, out Door best)
    {
        best = null;
        var bestDistance = float.MaxValue;
        if (!HasDoors(runtime)) return false;
        var doors = runtime.Instance.Plan.doors;
        for (var i = 0; i < doors.Length; i++)
        {
            if (i == exclude || !TryDoorWorld(runtime, i, out var centre, out var outward)) continue;
            var distance = Xz(centre, near);
            if (distance >= bestDistance) continue;
            bestDistance = distance;
            best = NewDoor(runtime, i, centre, outward, distance);
        }
        return best != null;
    }

    private static bool HasDoors(HouseDoorRuntime runtime) =>
        runtime != null && runtime.Instance != null && runtime.Instance.Plan != null &&
        runtime.Instance.Plan.doors != null;

    private static bool TryDoorWorld(HouseDoorRuntime runtime, int index, out Vector3 centre, out Vector3 outward)
    {
        centre = Vector3.zero;
        outward = Vector3.forward;
        var doors = runtime.Instance.Plan.doors;
        if (index < 0 || index >= doors.Length || doors[index] == null || doors[index].storey != 0) return false;
        return runtime.Instance.TryGetDoorWorld(index, out centre, out outward);
    }

    private static Door NewDoor(HouseDoorRuntime runtime, int index, Vector3 centre, Vector3 outward, float distance) =>
        new Door
        {
            Runtime = runtime, Index = index, Centre = centre, Outward = outward,
            DistanceXz = distance, AgentTypeId = RuntimeAgentType(runtime),
        };
    // ---------------------------------------------------------------- open / read one door
    private static bool EnsureOpen(StringBuilder sb, string tag, Door door, out bool openedByProbe)
    {
        var houseId = door.Runtime.HouseId;
        var open = HouseRegistry.IsDoorOpen(houseId, door.Index);
        openedByProbe = false;
        sb.AppendLine(tag + " state open=" + open + " locked=" + HouseRegistry.IsDoorLocked(houseId, door.Index) +
                      " barricaded=" + HouseRegistry.IsDoorBarricaded(houseId, door.Index) + " linkValid=" +
                      LinkValid(HandleOf(door.Runtime, door.Index)) + " runtime='" + door.Runtime.name +
                      "' house=" + houseId + " door=" + door.Index + " centre=" + V(door.Centre) +
                      " distXz=" + F2(door.DistanceXz));
        if (open) return true;
        openedByProbe = HouseRegistry.TryOpenDoor(houseId, door.Index);
        sb.AppendLine(tag + " open=" + openedByProbe +
                      (openedByProbe ? " (probe opened it; restored at the end)" : " REFUSED"));
        return openedByProbe;
    }

    private static Reading ReadDoor(StringBuilder sb, string tag, Door door)
    {
        var reading = new Reading { Handle = HandleOf(door.Runtime, door.Index) };
        reading.LinkValid = AppendLink(sb, tag, door.Runtime, door.Index);
        AppendEndpoints(sb, tag, door, reading);
        if (!reading.AFound || !reading.BFound)
        {
            sb.AppendLine(tag + " path=skipped (an endpoint is off the NavMesh)");
            return reading;
        }
        reading.Path = Calculate(reading.A, reading.B, ProbeFilter());
        AppendPaths(sb, tag, reading.A, reading.B, door, reading.Path);
        return reading;
    }

    private static void AppendEndpoints(StringBuilder sb, string tag, Door door, Reading reading)
    {
        HouseDoorLinkRules.Endpoints(door.Centre, door.Outward, out var rawStart, out var rawEnd);
        var filter = ProbeFilter();
        reading.AFound = NavMesh.SamplePosition(rawStart, out var hitA, HouseDoorLinkRules.SnapRadiusMeters, filter);
        reading.BFound = NavMesh.SamplePosition(rawEnd, out var hitB, HouseDoorLinkRules.SnapRadiusMeters, filter);
        reading.A = hitA.position;
        reading.B = hitB.position;
        var aSnap = Vector3.Distance(rawStart, reading.A);
        var bSnap = Vector3.Distance(rawEnd, reading.B);
        sb.AppendLine(tag + " endpoints raw start=" + V(rawStart) + " end=" + V(rawEnd) +
                      " (ReachMeters=" + F2(HouseDoorLinkRules.ReachMeters) + ")");
        sb.AppendLine(tag + " sample start found=" + reading.AFound + " within" + F1(WithinMeters) + "m=" +
                      (reading.AFound && aSnap <= WithinMeters) + " snapDist=" + F2(aSnap) +
                      " point=" + V(reading.A) + " radius=" + F1(HouseDoorLinkRules.SnapRadiusMeters));
        sb.AppendLine(tag + " sample end found=" + reading.BFound + " within" + F1(WithinMeters) + "m=" +
                      (reading.BFound && bSnap <= WithinMeters) + " snapDist=" + F2(bSnap) +
                      " point=" + V(reading.B) + " radius=" + F1(HouseDoorLinkRules.SnapRadiusMeters));
    }

    private static bool AppendLink(StringBuilder sb, string tag, HouseDoorRuntime runtime, int index)
    {
        var handle = HandleOf(runtime, index);
        var valid = LinkValid(handle);
        sb.AppendLine(tag + " link instanceValid=" + valid + " validLinks=" + CountValid(runtime) + "/" +
                      Length(runtime) + " staticActiveLinkCount=" + StaticInt("_activeLinkCount"));
        if (!valid)
        {
            sb.AppendLine(tag + " link readable=none (invalid instance); NOT-READABLE=start/end/width/cost/" +
                          "bidirectional/area/agentType");
            AppendIntent(sb, tag, runtime);
            return false;
        }
        var owner = NavMesh.GetLinkOwner(handle);
        sb.AppendLine(tag + " link id=" + IdOf(handle) + " owner=" + (owner == null ? "none" : owner.name) +
                      " GetLinkOwner=" + (owner == null ? "none" : owner.name) +
                      " IsLinkValid=" + NavMesh.IsLinkValid(handle) + " IsLinkActive=" +
                      NavMesh.IsLinkActive(handle) + " IsLinkOccupied=" + NavMesh.IsLinkOccupied(handle));
        sb.AppendLine(tag + " link readable=id,valid,owner; NOT-READABLE=startPosition,endPosition,width," +
                      "costModifier,bidirectional,area,agentTypeID (NavMeshLinkInstance stores only id/valid/owner; " +
                      "the NavMeshLinkData passed to AddLink is not retained)");
        AppendIntent(sb, tag, runtime);
        return true;
    }

    private static void AppendIntent(StringBuilder sb, string tag, HouseDoorRuntime runtime) =>
        sb.AppendLine(tag + " link intent (runtime parameters, NOT the stored values) width=" +
                      F2(HouseDoorLinkRules.WidthMeters) + " costModifier=" +
                      F2(HouseDoorLinkRules.NeutralCostModifier) + " bidirectional=True area=" +
                      HouseDoorLinkRules.WalkableAreaIndex + " agentType=" + RuntimeAgentType(runtime));
    // ---------------------------------------------------------------- relink
    private static RelinkResult Relink(StringBuilder sb, Door door, Reading before)
    {
        var result = new RelinkResult();
        sb.AppendLine("action case=" + (before.LinkValid
            ? "VALID-LINK (replace the instance with a fresh one at the same endpoints)"
            : "NO-VALID-LINK (add one with the door runtime's own parameters)"));
        if (!before.AFound || !before.BFound)
        {
            sb.AppendLine("action=skipped (an endpoint is off the NavMesh; the runtime could not build a link either)");
            return result;
        }
        if (!TryBuildData(sb, door, before, out var start, out var end)) return result;

        var data = new NavMeshLinkData
        {
            startPosition = start, endPosition = end,
            width = HouseDoorLinkRules.WidthMeters, costModifier = HouseDoorLinkRules.NeutralCostModifier,
            bidirectional = true, area = HouseDoorLinkRules.WalkableAreaIndex, agentTypeID = door.AgentTypeId,
        };
        var fresh = NavMesh.AddLink(data);
        sb.AppendLine("action AddLink valid=" + LinkValid(fresh) + " id=" + IdOf(fresh) + " start=" +
                      V(data.startPosition) + " end=" + V(data.endPosition) + " width=" + F2(data.width) +
                      " cost=" + F2(data.costModifier) + " bidirectional=" + data.bidirectional + " area=" +
                      data.area + " agentType=" + data.agentTypeID);
        if (!LinkValid(fresh))
        {
            sb.AppendLine("action=add-rejected; the old link (if any) is left untouched");
            return result;
        }
        if (LinkValid(before.Handle))
        {
            NavMesh.RemoveLink(before.Handle);
            result.Replaced = true;
            sb.AppendLine("action removed old link id=" + IdOf(before.Handle));
        }
        else
        {
            AppendCounters(sb, door.Runtime);
        }

        var links = LinksOf(door.Runtime);
        if (links == null || door.Index < 0 || door.Index >= links.Length)
        {
            result.SessionSafe = false;
            sb.AppendLine("action writeback=FAILED (runtime _links array unavailable); session must end");
            return result;
        }
        links.SetValue(fresh, door.Index);
        sb.AppendLine("action " + (result.Replaced ? "replaced" : "added") + " handle written back to _links[" +
                      door.Index + "]; old handle no longer used by the runtime");
        return result;
    }

    private static bool TryBuildData(StringBuilder sb, Door door, Reading before, out Vector3 start, out Vector3 end)
    {
        start = before.A;
        end = before.B;
        if (before.LinkValid) return true;
        HouseDoorLinkRules.Endpoints(door.Centre, door.Outward, out var rawStart, out var rawEnd);
        var filter = FilterFor(door.AgentTypeId);
        var startFound = NavMesh.SamplePosition(rawStart, out var hitA, HouseDoorLinkRules.SnapRadiusMeters, filter);
        var endFound = NavMesh.SamplePosition(rawEnd, out var hitB, HouseDoorLinkRules.SnapRadiusMeters, filter);
        sb.AppendLine("action runtime sampling agentType=" + door.AgentTypeId + " startFound=" + startFound +
                      " endFound=" + endFound);
        if (!startFound || !endFound) return false;
        start = hitA.position;
        end = hitB.position;
        sb.AppendLine("action runtime endpoints start=" + V(start) + " end=" + V(end) + " sameAsProbeA=" +
                      (Vector3.Distance(start, before.A) < 0.001f) + " sameAsProbeB=" +
                      (Vector3.Distance(end, before.B) < 0.001f));
        return true;
    }

    private static void AppendCounters(StringBuilder sb, HouseDoorRuntime runtime)
    {
        var active = typeof(HouseDoorRuntime).GetField("_activeLinkCount", StaticPrivate);
        var linked = typeof(HouseDoorRuntime).GetField("_linkedHouseCount", StaticPrivate);
        var has = typeof(HouseDoorRuntime).GetField("_hasLink", Private);
        if (active == null || linked == null || has == null)
        {
            sb.AppendLine("action counters=not-updatable (log-only; the new link still works)");
            return;
        }
        active.SetValue(null, (int)active.GetValue(null) + 1);
        if (!(bool)has.GetValue(runtime))
        {
            has.SetValue(runtime, true);
            linked.SetValue(null, (int)linked.GetValue(null) + 1);
        }
        sb.AppendLine("action counters activeLinkCount=" + active.GetValue(null) + " hasLink=" +
                      has.GetValue(runtime) + " linkedHouseCount=" + linked.GetValue(null));
    }
    // ---------------------------------------------------------------- after / verdict / restore
    private static PathResult AppendAfter(StringBuilder sb, string tag, Door door, Reading before, bool readOnly)
    {
        sb.AppendLine(tag + " state open=" + HouseRegistry.IsDoorOpen(door.Runtime.HouseId, door.Index) +
                      " readOnly=" + readOnly);
        AppendLink(sb, tag, door.Runtime, door.Index);
        if (!before.AFound || !before.BFound)
        {
            sb.AppendLine(tag + " path=skipped (an endpoint was off the NavMesh)");
            return new PathResult { Status = NavMeshPathStatus.PathInvalid };
        }
        var path = Calculate(before.A, before.B, ProbeFilter());
        AppendPaths(sb, tag, before.A, before.B, door, path);
        return path;
    }

    private static void AppendVerdict(StringBuilder sb, RelinkResult relink, Reading before, PathResult after)
    {
        var verdict = !after.Calculated
            ? "UNKNOWN (the after path was not calculated)"
            : after.Status == NavMeshPathStatus.PathComplete
                ? "COMPLETE (a fresh link with the same parameters is traversed: the stored link instance was stale/unattached)"
                : after.Status == NavMeshPathStatus.PathPartial
                    ? "STILL_STALLS (a fresh link at the same endpoints does not help: a's isolated polygon / the border-edge endpoint is implicated)"
                    : "UNKNOWN (after status " + after.Status + ")";
        sb.AppendLine("verdict before=" + before.Path.Status + " after=" + after.Status + " beforeCalculated=" +
                      before.Path.Calculated + " replaced=" + relink.Replaced + " => " + verdict);
    }

    private static void RestoreDoor(StringBuilder sb, string tag, Door door, bool openedByProbe, bool sessionSafe)
    {
        if (!sessionSafe)
        {
            sb.AppendLine(tag + " restore=skipped (session must end)");
            return;
        }
        if (!openedByProbe)
        {
            sb.AppendLine(tag + " restore=left open (was open before the probe; link untouched/persisting)");
            return;
        }
        var closed = HouseRegistry.TryCloseDoor(door.Runtime.HouseId, door.Index);
        sb.AppendLine(tag + " restore close=" + closed + " open=" +
                      HouseRegistry.IsDoorOpen(door.Runtime.HouseId, door.Index) + " linkValid=" +
                      LinkValid(HandleOf(door.Runtime, door.Index)));
    }
    // ---------------------------------------------------------------- link handle helpers
    private static Array LinksOf(HouseDoorRuntime runtime) =>
        typeof(HouseDoorRuntime).GetField("_links", Private)?.GetValue(runtime) as Array;

    private static int Length(HouseDoorRuntime runtime) => LinksOf(runtime)?.Length ?? 0;

    private static NavMeshLinkInstance HandleOf(HouseDoorRuntime runtime, int index)
    {
        var links = LinksOf(runtime);
        if (links == null || index < 0 || index >= links.Length) return default;
        return links.GetValue(index) is NavMeshLinkInstance handle ? handle : default;
    }

    private static int CountValid(HouseDoorRuntime runtime)
    {
        var links = LinksOf(runtime);
        if (links == null) return 0;
        var count = 0;
        for (var i = 0; i < links.Length; i++)
            if (links.GetValue(i) is NavMeshLinkInstance handle && LinkValid(handle)) count++;
        return count;
    }

    private static bool LinkValid(NavMeshLinkInstance handle) => NavMesh.IsLinkValid(handle);

    private static int RuntimeAgentType(HouseDoorRuntime runtime)
    {
        var field = typeof(HouseDoorRuntime).GetField("_linkAgentTypeId", Private);
        return field != null && field.GetValue(runtime) is int id ? id : ProbeAgentTypeId;
    }

    private static int StaticInt(string name)
    {
        var field = typeof(HouseDoorRuntime).GetField(name, StaticPrivate);
        return field != null && field.GetValue(null) is int value ? value : -1;
    }

    private static int IdOf(NavMeshLinkInstance handle) =>
        LinkId != null && LinkId.GetValue(handle) is int id ? id : 0;
    // ---------------------------------------------------------------- navmesh / formatting
    private static int ProbeAgentTypeId =>
        NavMesh.GetSettingsCount() > 0 ? NavMesh.GetSettingsByIndex(0).agentTypeID : 0;

    private static NavMeshQueryFilter ProbeFilter() => FilterFor(ProbeAgentTypeId);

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
            Length = Length(path), EndToB = Vector3.Distance(end, to),
        };
    }

    private static void AppendPaths(StringBuilder sb, string tag, Vector3 a, Vector3 b, Door door, PathResult probe)
    {
        AppendPath(sb, tag, "probeAgent", ProbeAgentTypeId, probe);
        if (door.AgentTypeId == ProbeAgentTypeId) return;
        AppendPath(sb, tag, "runtimeAgent", door.AgentTypeId, Calculate(a, b, FilterFor(door.AgentTypeId)));
    }

    private static void AppendPath(StringBuilder sb, string tag, string which, int agentType, PathResult path) =>
        sb.AppendLine(tag + " path[" + which + "=" + agentType + "] calc=" + path.Calculated + " status=" +
                      path.Status + " length=" + F2(path.Length) + " corners=" + path.Corners + " end=" +
                      V(path.End) + " endToB=" + F2(path.EndToB));

    private static float Length(NavMeshPath path)
    {
        var corners = path.corners;
        var total = 0f;
        for (var i = 1; i < corners.Length; i++) total += Vector3.Distance(corners[i - 1], corners[i]);
        return total;
    }

    private static void AppendHeader(StringBuilder sb, Door target)
    {
        var probe = ProbeAgentTypeId;
        sb.AppendLine("# c6-door-relink");
        sb.AppendLine("time=" + F2(Time.time) + " frame=" + Time.frameCount + " playing=" + Application.isPlaying);
        sb.AppendLine("probeFilter agentType=" + probe + " (NavMesh.GetSettingsByIndex(0)) runtimeLinkAgent=" +
                      target.AgentTypeId + " match=" + (probe == target.AgentTypeId) + " allAreas=" + NavMesh.AllAreas);
        sb.AppendLine("target=" + TargetLabel + " control=" + ControlLabel + " findRadius=" + F1(FindRadius) +
                      " snapRadius=" + F1(HouseDoorLinkRules.SnapRadiusMeters));
        sb.AppendLine("house identity='" + IdentityName(target.Runtime.HouseId) + "' archetype='" +
                      (target.Runtime.Instance != null ? target.Runtime.Instance.ArchetypeKey : "?") + "'");
    }

    private static string IdentityName(int houseId) =>
        HouseIdentity.TryGetHouse(houseId, out var identity) && identity != null ? identity.name : "?";

    private static void Emit(StringBuilder sb)
    {
        var directory = Path.GetDirectoryName(Out);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        File.WriteAllText(Out, sb.ToString());
    }

    private static float Xz(Vector3 a, Vector3 b) =>
        Mathf.Sqrt((a.x - b.x) * (a.x - b.x) + (a.z - b.z) * (a.z - b.z));

    private static string V(Vector3 v) => "(" + F2(v.x) + "," + F2(v.y) + "," + F2(v.z) + ")";
    private static string F1(float value) => value.ToString("F1", Inv);
    private static string F2(float value) => value.ToString("F2", Inv);
}
#endif
