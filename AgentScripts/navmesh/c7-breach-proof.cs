#if UNITY_EDITOR
// c7-breach-proof.cs — the breach slot proof, PLAY MODE, on a tree with apply/breach-host.patch applied.
//
// WHAT THIS VERSION CHANGES (brief: stage-br/breach-probe-fix2.md).
// 1. The target is picked BY GEOMETRY at runtime, never from the measured wall's path or a CSV. `Before` takes
//    the player's loaded house chunk and ranks its live tagged solid walls by distance to the player. A wall
//    qualifies only when a corridor on BOTH sides contains no obstacle that is not the edge's own plan box, its
//    own wall piece, or an abutting perpendicular neighbour at the far end, and both endpoints snap to the
//    NavMesh within 0.5 m on the correct side. Tier A is 1.2 m wide x 2.0 m deep; tier B (used only when A is
//    empty) is 0.9 m x 1.6 m with a 1.55 m endpoint. No tier qualifying -> RESULT=NO_CLEAR_WALL, no damage.
// 1a. A floor you walk on is not a corridor obstacle: any collider with bounds.max.y <= FloorY + 0.35, and any
//    TerrainCollider, is ignored. Every obstacle is collected per wall (class + name), never just the first, and
//    an Overlaps buffer that fills exactly is reported as OVERFLOW rather than silently truncated.
// 1b. If the pre NavMesh.Raycast A->B is open, Before refuses to damage: target=no, a reason is printed, and no
//    later entry can fire. A control on another edge comes from the same tier; control=none is explicitly
//    "NOT measured" in AfterRebake rather than a silent fail or pass.
// 2. The wall line and normal come from the edge's own PlanEdges BoxCollider (thin axis of its local transform),
//    not from a bounds centre minus the house position. The measured fault was endpoints 53 degrees off normal.
// 3. Pre/post measurement is the walk-through itself: NavMesh.Raycast(A,B), CalculatePath(A,B), one
//    NavMesh.CalculateTriangulation() per entry counting triangle centroids in a 1.0 m box at the wall centre,
//    SamplePosition with radius 0.3 m at the wall centre, and the live NavMeshData instance ids.
// 4. `AfterRebake` reads a real completion signal instead of 0/0 counters: the request accepted at kill time,
//    the live NavMeshData identity changing (the asset-backed tile is replaced by a session copy at update
//    start), and the gap-box triangle count rising. It reports rebakeStarted/rebakeFinished/elapsedMs.
// 5. Shot rows use the true normal, 0.9 m for the solid band and a separate 1.65 m window row. passThrough is
//    only "no hit" or "accepted hit beyond the house"; a fence, furniture or another plan box is a stop and is
//    printed with its class. A raw hit under 2 m is counted as a stop and its class is printed.
// 6. Every later entry re-reads the target path and the target edge's plan box, including ReapplyCheck.
//
// One run_script call per entry; statics do not survive between calls, so the state lives in a file.
//   SampleWalls -> Before -> ShootOutside -> ShootInside -> Lethal -> AfterRebake (until finished)
//       -> Payload -> ReapplyCheck -> AfterRebake once more
// Output: artifacts/navmesh-fix/c7-breach-proof.txt and c7-breach-proof-state.txt.
// No scene/asset save, no save slot created/loaded/deleted, no agent spawned: this proves path data only.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.AI;
using Zombera.BuildingSystem;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Interiors;
using Zombera.Systems;
using Zombera.World;
using Zombera.World.Building.Navigation;
using Zombera.World.City.Interiors;

public static class C7BreachProof
{
    // Tier A: endpoints 1.2 m each side, corridor 1.2 m wide x 2.0 m deep each side. Tier B is the fallback:
    // 0.9 m wide x 1.6 m deep (2 x 0.35 m agent radius + margin), endpoint 1.2 m + 0.35 m radius.
    private const float EndpointOffset = 1.2f, EndpointSnapRadius = 0.5f;
    private const float CorridorHalfWidth = 0.6f, CorridorHalfDepth = 1.0f;
    private const float TierBHalfWidth = 0.45f, TierBHalfDepth = 0.8f, TierBEndpointOffset = 1.55f;
    private const float CorridorBottom = 0.05f, CorridorTop = 2.0f;
    private const float FloorIgnoreAboveFloor = 0.35f;
    private const float GapSampleRadius = 0.3f, ShotOffset = 3f, ShotLength = 24f;
    private const float SolidBandHeight = 0.9f, WindowRowHeight = 1.65f, NearShotDistance = 2f;
    private const float TriangleBoxHalf = 0.5f, PathLengthTolerance = 0.5f, ControlTolerance = 0.05f;
    private const float TriangleStableTolerance = 2f, PlayerChunkRange = 60f;
    private const int TriangleYRangeDown = 1, TriangleYRangeUp = 1;
    private const int HitBuffer = 64, HitLogLimit = 6, OverlapBuffer = 64, WallRowLimit = 80, WallSampleLimit = 25;
    private const int HitDamage = 40, MaxAfterCalls = 4;
    private const float OwnerPoseTolerance = 0.25f, HouseSearch = 6f;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly HouseHandle[] Houses = new HouseHandle[64];
    private static readonly RaycastHit[] RayHits = new RaycastHit[HitBuffer];
    private static readonly PlanEdgeHit[] PlanHits = new PlanEdgeHit[HitBuffer];
    private static readonly Collider[] Overlaps = new Collider[OverlapBuffer];
    private static readonly List<BoxCollider> ColliderBuffer = new List<BoxCollider>(8);
    private static readonly List<Unit> Players = new List<Unit>(4);
    private static readonly List<ChunkGroup> Groups = new List<ChunkGroup>(8);
    private static readonly List<WallRec> Recs = new List<WallRec>(64);
    private static readonly List<WallRec> Clear = new List<WallRec>(16);
    private static readonly List<Collider> IgnoredWalkOn = new List<Collider>(64);

    /// <summary>The live tile dictionary of the runtime authority, read only for the NavMeshData identity.</summary>
    private static readonly FieldInfo TilesField =
        typeof(StreamingNavMeshTileService).GetField("_tiles", BindingFlags.Instance | BindingFlags.NonPublic);

    private static string Root => Directory.GetParent(Application.dataPath).FullName;
    private static string TextPath => Path.Combine(Root, "artifacts", "navmesh-fix", "c7-breach-proof.txt");
    private static string StatePath => Path.Combine(Root, "artifacts", "navmesh-fix", "c7-breach-proof-state.txt");

    // ---------------------------------------------------------------- records

    private sealed class ChunkGroup
    {
        public Vector3 Pose;
        public Bounds Bounds;
        public bool HasBounds;
        public bool ContainsPlayer;
        public float Distance;
        public readonly List<Transform> Chunks = new List<Transform>(4);
        public readonly List<HouseWallEdge> Walls = new List<HouseWallEdge>(48);
    }

    private sealed class WallRec
    {
        public HouseWallEdge Wall;
        public HouseIdentity Identity;
        public HouseHandle Handle;
        public int Edge;
        public HouseEdgeKind Kind;
        public bool Vertical;
        public int Line, Span;
        public BoxCollider Box;
        public Vector3 Centre, Normal, Tangent, EndpointPlus, EndpointMinus;
        public float FloorY, Distance;
        public string Path;
        public string Reject;
        public string Detail = string.Empty;
        public bool ClearA, ClearB, Overflow;
        public string Tier = "none";
        public string Obstacles = "none";
    }

    /// <summary>One tier's corridor + endpoint result for one wall; carries every obstacle, not the first.</summary>
    private sealed class TierResult
    {
        public bool Clear;
        public string Why = string.Empty;
        public readonly List<Collider> Obstacles = new List<Collider>(4);
        public bool Overflow;
        public Vector3 EndpointPlus, EndpointMinus;
    }

    private struct PathFacts
    {
        public bool Calculated;
        public NavMeshPathStatus Status;
        public float Length;
        public int Corners;
        public NavMeshPath Path;
    }

    private struct TriFacts
    {
        public int InBox;
        public int Total;
        public float Ms;
    }

    private struct SideFacts
    {
        public bool AnyHit;
        public int Count;
        public int RawIndex;
        public float RawDistance;
        public bool RawIsBlocker;
        public string RawClass;
        public string RawPath;
        public float WallDistance;
        public bool RuleFound;
        public float RuleDistance;
        public string RuleClass;
        public string RulePath;
        public bool RuleIsBlocker;
        public bool RuleReachesWall;
        public bool RuleInHouse;
        public Vector3 RulePoint;
        public Collider RuleCollider;
        public bool Near;
        public bool PassThrough;
    }

    private struct GunHit
    {
        public bool Found;
        public RaycastHit Hit;
        public int BlockerHits;
        public int RawIndex;
    }

    // ---------------------------------------------------------------- entries

    /// <summary>
    ///     Read-only, no damage. Samples the player chunk's solid walls in the 0.9 m band and its window edges in
    ///     the 1.65 m row, both from both sides along the wall's true normal, and prints one row per side.
    /// </summary>
    public static string SampleWalls()
    {
        var sb = new StringBuilder();
        sb.AppendLine("################ SampleWalls");
        Header(sb);
        if (!Application.isPlaying) return Finish(sb, "not in play mode; nothing sampled", false);

        var player = ResolvePlayer(out var playerNote);
        sb.AppendLine("player=" + V(player) + " (" + playerNote + ") rule=PlanEdgeHitResolver.Select tolerance=" +
                      F2(PlanEdgeBlockerRules.WallBehindBlockerTolerance) + "m solidBand=" + F2(SolidBandHeight) +
                      "m windowRow=" + F2(WindowRowHeight) + "m nearStop=<" + F2(NearShotDistance) + "m");
        var group = PickPlayerChunk(player, sb, out var chunkNote);
        sb.AppendLine("chunk " + chunkNote);
        if (group == null || group.Walls.Count == 0)
            return Finish(sb, "FAIL: no live tagged wall in a loaded house chunk", false);
        if (!TryResolveHouse(group.Pose, out var identity, out var handle))
            return Finish(sb, "FAIL: the chunk pose resolves no registered house", false);

        var walls = 0;
        var solidSides = 0;
        var solidNear = 0;
        var solidReach = 0;
        var solidBlockerFirst = 0;
        var solidOtherStop = 0;
        var solidPass = 0;
        var windowSides = 0;
        var windowNear = 0;
        var windowBlockerStops = 0;
        var windowReachWall = 0;
        var windowPass = 0;
        for (var i = 0; i < group.Walls.Count && walls < WallSampleLimit; i++)
        {
            var rec = DescribeWall(group.Walls[i], identity, handle, player);
            if (rec.Reject != null)
            {
                sb.AppendLine("  shot skipped wall='" + rec.Path + "' edge=" + rec.Edge + " reason=" + rec.Reject +
                              (rec.Detail.Length > 0 ? " [" + rec.Detail + "]" : string.Empty));
                continue;
            }

            if (rec.Kind != HouseEdgeKind.Solid && rec.Kind != HouseEdgeKind.Window) continue;
            walls++;
            var solid = rec.Kind == HouseEdgeKind.Solid;
            var height = solid ? SolidBandHeight : WindowRowHeight;
            for (var s = 0; s < 2; s++)
            {
                var sign = s == 0 ? 1f : -1f;
                var origin = rec.Centre + (rec.Normal * (sign * ShotOffset)) + (Vector3.up * height);
                var direction = -rec.Normal * sign;
                var facts = CastSide(origin, direction, rec);
                if (solid)
                {
                    solidSides++;
                    if (facts.Near) solidNear++;
                    if (facts.RuleReachesWall) solidReach++;
                    if (facts.RuleReachesWall && facts.RawIsBlocker) solidBlockerFirst++;
                    if (facts.PassThrough) solidPass++;
                    else if (!facts.RuleReachesWall && !facts.Near) solidOtherStop++;
                }
                else
                {
                    windowSides++;
                    if (facts.Near) windowNear++;
                    if (facts.RuleFound && facts.RuleIsBlocker) windowBlockerStops++;
                    if (facts.RuleReachesWall) windowReachWall++;
                    if (facts.PassThrough) windowPass++;
                }

                sb.AppendLine("  shot kind=" + rec.Kind + " height=" + F2(height) + " side=" + (sign > 0f ? "+" : "-") +
                              " wall='" + rec.Path + "' edge=" + rec.Edge + " " + DescribeSide(facts));
            }
        }

        var measurable = solidSides - solidNear;
        sb.AppendLine("totals walls=" + walls + " solidSides=" + solidSides + " solidNearStops=" + solidNear +
                      " solidRuleReachesWall=" + solidReach + "/" + measurable + " solidBlockerFirstRaw=" +
                      solidBlockerFirst + " solidOtherStops=" + solidOtherStop + " solidPassThrough=" + solidPass);
        sb.AppendLine("window sides=" + windowSides + " nearStops=" + windowNear + " blockerStops=" +
                      windowBlockerStops + "/" + (windowSides - windowNear) + " reachesWall=" + windowReachWall +
                      " passThrough=" + windowPass);
        var pass = walls > 0 && solidSides > 0 && solidPass == 0 && windowPass == 0;
        SaveState(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["stage"] = "sample",
            ["sampleWalls"] = "done",
            ["sampleSolidSides"] = solidSides.ToString(Inv),
            ["sampleSolidReach"] = solidReach.ToString(Inv),
            ["sampleSolidBlockerFirst"] = solidBlockerFirst.ToString(Inv),
            ["sampleSolidPass"] = solidPass.ToString(Inv),
            ["sampleWindowSides"] = windowSides.ToString(Inv),
            ["sampleWindowBlockerStops"] = windowBlockerStops.ToString(Inv),
        });
        return Finish(sb, pass
            ? "PASS: solid rule-reach=" + solidReach + "/" + measurable + " (blocker-first raw=" + solidBlockerFirst +
              "), solid passThrough=0; window blocker-stops=" + windowBlockerStops + "/" + (windowSides - windowNear) +
              ", window passThrough=0"
            : "FAIL: see rows above (solid passThrough=" + solidPass + ", window passThrough=" + windowPass + ")", false);
    }

    /// <summary>
    ///     Picks the player chunk's wall by geometry (corridor clearance and snapped endpoints on both sides),
    ///     records the walk-through facts, and records a second qualifying wall as the untouched control.
    /// </summary>
    public static string Before()
    {
        var sb = new StringBuilder();
        sb.AppendLine("################ Before");
        Header(sb);
        var prior = LoadState(out _);
        var append = prior != null && prior.ContainsKey("sampleWalls");
        if (!Application.isPlaying) return Finish(sb, "not in play mode; nothing captured", append);

        var player = ResolvePlayer(out var playerNote);
        sb.AppendLine("player=" + V(player) + " (" + playerNote + ")");
        sb.AppendLine("selection=geometry only (no CSV, no measured path): tier A 1.2 m wide x 2.0 m deep, tier B " +
                      "0.9 m x 1.6 m, endpoints " + F2(EndpointOffset) + "/" + F2(TierBEndpointOffset) +
                      " m snapped within " + F2(EndpointSnapRadius) + " m on the correct side");

        var group = PickPlayerChunk(player, sb, out var chunkNote);
        sb.AppendLine("chunk " + chunkNote);
        var state = new Dictionary<string, string>(StringComparer.Ordinal) { ["stage"] = "before", ["target"] = "no" };
        if (append) state["sampleWalls"] = "done";
        if (group == null || group.Walls.Count == 0)
        {
            SaveState(state);
            return Finish(sb, "NO_CLEAR_WALL: " + chunkNote + "; no damage was dealt and no blocked wall is used", append);
        }

        if (!TryResolveHouse(group.Pose, out var identity, out var handle))
        {
            SaveState(state);
            return Finish(sb, "NO_CLEAR_WALL: the chunk pose resolves no registered house; no damage was dealt", append);
        }

        var filter = Filter();
        AppendFloorCheck(sb, identity, player, filter);
        Recs.Clear();
        Clear.Clear();
        IgnoredWalkOn.Clear();
        var qualifiedA = 0;
        var qualifiedB = 0;
        var overflow = false;
        for (var i = 0; i < group.Walls.Count && Recs.Count < WallRowLimit; i++)
        {
            var rec = DescribeWall(group.Walls[i], identity, handle, player);
            if (rec.Reject == null) EvaluateClear(rec, filter);
            if (rec.ClearA) qualifiedA++;
            if (rec.ClearB) qualifiedB++;
            overflow |= rec.Overflow;
            Recs.Add(rec);
            AppendWallRow(sb, rec);
        }

        sb.AppendLine("wallsInChunk=" + group.Walls.Count + " rows=" + Recs.Count + " qualifiedA=" + qualifiedA +
                      " qualifiedB=" + qualifiedB + " obstacleFloorsIgnored=" + IgnoredWalkOn.Count +
                      " overlapsOverflow=" + YesNo(overflow));
        state["qualifiedA"] = qualifiedA.ToString(Inv);
        state["qualifiedB"] = qualifiedB.ToString(Inv);
        state["obstacleFloorsIgnored"] = IgnoredWalkOn.Count.ToString(Inv);
        if (qualifiedA == 0 && qualifiedB == 0)
        {
            SaveState(state);
            return Finish(sb, "NO_CLEAR_WALL: no solid wall in the player chunk has a clear corridor on both sides at " +
                              "tier A (1.2 x 2.0 m) or tier B (0.9 x 1.6 m) with both endpoints within " +
                              F2(EndpointSnapRadius) + " m of the mesh; no damage was dealt and no blocked wall is used",
                append);
        }

        var tier = qualifiedA > 0 ? "A" : "B";
        for (var i = 0; i < Recs.Count; i++)
            if (TierClears(Recs[i], tier)) Clear.Add(Recs[i]);
        SortClear();
        var target = Clear[0];
        var control = PickControl(target, tier);
        state["tier"] = tier;
        state["target"] = "no"; // stays no until the pre-ray proves the test meaningful
        state["wallPath"] = target.Path;
        state["edge"] = target.Edge.ToString(Inv);
        state["kind"] = target.Kind.ToString();
        state["vertical"] = YesNo(target.Vertical);
        state["line"] = target.Line.ToString(Inv);
        state["span"] = target.Span.ToString(Inv);
        state["centre"] = Triple(target.Centre);
        state["normal"] = Triple(target.Normal);
        state["tangent"] = Triple(target.Tangent);
        state["wallPivot"] = Triple(target.Wall.transform.position);
        state["floorY"] = target.FloorY.ToString("R", Inv);
        state["distancePlayerXZ"] = target.Distance.ToString("R", Inv);
        state["houseId"] = identity.HouseId.ToString(Inv);
        state["houseKey"] = HouseWallBreachHost.HouseKeyFor(identity);
        state["housePos"] = Triple(identity.transform.position);
        state["A"] = Triple(target.EndpointPlus);
        state["B"] = Triple(target.EndpointMinus);
        state["straight"] = Vector3.Distance(target.EndpointPlus, target.EndpointMinus).ToString("R", Inv);
        state["capturedAt"] = Time.realtimeSinceStartup.ToString("R", Inv);
        state["capturedFrame"] = Time.frameCount.ToString(Inv);

        var targetTotal = CountEdgeColliders(identity, target.Edge, out var targetEnabled);
        var otherEnabled = CountOtherEdgesEnabled(identity, target.Edge);
        state["targetTotal"] = targetTotal.ToString(Inv);
        state["targetEnabled"] = targetEnabled.ToString(Inv);
        state["otherEnabled"] = otherEnabled.ToString(Inv);
        state["controlPresent"] = YesNo(control != null);
        sb.AppendLine("---- selected tier=" + tier + " edge=" + target.Edge + " kind=" + target.Kind + " wall='" +
                      target.Path + "' centre=" + V(target.Centre) + " normal=" + V(target.Normal) + " tangent=" +
                      V(target.Tangent) + " distPlayerXZ=" + F1(target.Distance));
        sb.AppendLine("  house id=" + identity.HouseId + " key='" + state["houseKey"] + "' name=" + identity.name +
                      " pos=" + V(identity.transform.position) + " plan=" + ArchetypeKey(identity));
        sb.AppendLine("  endpoints A(+)=" + V(target.EndpointPlus) + " B(-)=" + V(target.EndpointMinus) +
                      " straight=" + F2(Float(state, "straight")) + " planBox='" + PathOf(target.Box.transform) +
                      "' enabled=" + YesNo(target.Box.enabled) + " colliders=" + targetTotal + " enabled=" +
                      targetEnabled + " otherEdgesEnabled=" + otherEnabled);
        sb.AppendLine("  control=" + (control == null
            ? "none (no second qualifying wall on another edge at tier " + tier + "; the control is NOT measured)"
            : "edge=" + control.Edge + " tier=" + tier + " wall='" + control.Path + "' distPlayerXZ=" +
              F1(control.Distance)));

        AppendRay(sb, "OUTSIDE", ShotOrigin(target, 1f), -target.Normal, target.Path);
        AppendRay(sb, "INSIDE", ShotOrigin(target, -1f), target.Normal, target.Path);

        var rayBlocked = NavRaycast(target.EndpointPlus, target.EndpointMinus, filter, out var rayPoint);
        state["preRayBlocked"] = YesNo(rayBlocked);
        state["preRayHit"] = Triple(rayPoint);
        sb.AppendLine("pre NavMesh.Raycast A->B blocked=" + YesNo(rayBlocked) + " hitPoint=" + V(rayPoint) +
                      (rayBlocked ? string.Empty : "  ** THE TEST PROVES NOTHING: the pre ray is not blocked at the wall **"));
        if (!rayBlocked)
        {
            SaveState(state);
            return Finish(sb, "REFUSED: the pre NavMesh.Raycast A->B is open at the selected wall, so the walk-through " +
                              "test would prove nothing; no damage was dealt and target=no (this is NOT " +
                              "NO_CLEAR_WALL: " + (qualifiedA > 0 ? qualifiedA : qualifiedB) +
                              " wall(s) qualified at tier " + tier + ")", append);
        }

        state["target"] = "yes";
        SaveState(state);
        var prePath = MeasurePath(target.EndpointPlus, target.EndpointMinus, filter);
        state["prePathCalculated"] = YesNo(prePath.Calculated);
        state["prePathStatus"] = ((int)prePath.Status).ToString(Inv);
        state["prePathLength"] = prePath.Length.ToString("R", Inv);
        state["prePathCorners"] = prePath.Corners.ToString(Inv);
        sb.AppendLine("pre CalculatePath status=" + prePath.Status + " length=" + F2(prePath.Length) + " corners=" +
                      prePath.Corners + " straight=" + F2(Float(state, "straight")) + " " + JoinCorners(prePath.Path));

        var preGap = SampleGap(target.Centre, target.FloorY, filter);
        state["preGapFound"] = YesNo(preGap.Found);
        state["preGapPoint"] = Triple(preGap.Point);
        state["preGapDistance"] = preGap.Distance.ToString("R", Inv);
        sb.AppendLine("pre SamplePosition centre r=" + F2(GapSampleRadius) + " hit=" + YesNo(preGap.Found) +
                      " point=" + V(preGap.Point) + " dist=" + (preGap.Found ? F2(preGap.Distance) : "none"));

        var tri = MeasureTriangles(target.Centre, target.FloorY);
        state["trisBefore"] = tri.InBox.ToString(Inv);
        state["trisTotalBefore"] = tri.Total.ToString(Inv);
        state["trisMsBefore"] = tri.Ms.ToString("R", Inv);
        sb.AppendLine("pre triangles in 1.0 m box=" + tri.InBox + " of " + tri.Total + " (CalculateTriangulation " +
                      F1(tri.Ms) + " ms)");

        var dataIds = TileDataIds(target.Centre, out var dataCount);
        state["tileDataBefore"] = dataIds;
        sb.AppendLine("live NavMeshData ids covering the wall=" + dataIds + " (count=" + dataCount + ")");

        if (control != null) CaptureControl(sb, state, identity, control, filter);
        else sb.AppendLine("control capture=none");

        SaveState(state);
        sb.AppendLine("captured=1 state=" + StatePath);
        return Finish(sb, null, append);
    }

    /// <summary>40 damage through the product rule from the plan-outward side; kept separate from the direct kill.</summary>
    public static string ShootOutside() => Shoot("OUTSIDE");

    /// <summary>40 damage through the product rule from the plan-inward side; kept separate from the direct kill.</summary>
    public static string ShootInside() => Shoot("INSIDE");

    /// <summary>Direct damage for whatever the ray shots left. Records the kill and the rebake request state.</summary>
    public static string Lethal()
    {
        var sb = new StringBuilder();
        sb.AppendLine("################ Lethal");
        Header(sb);
        var state = LoadState(out var note);
        sb.AppendLine("state=" + note);
        if (state == null) return Finish(sb, "no state; run Before first", true);
        if (!TargetPresent(state)) return Finish(sb, "NO_CLEAR_WALL: Before picked no target; no damage", true);
        if (!Application.isPlaying) return Finish(sb, "not in play mode; nothing shot", true);

        sb.AppendLine(TargetReRead(state));
        if (!TryResolveWall(state, out var wall))
        {
            sb.AppendLine("target wall is gone; killedBy=" + StateValue(state, "killedBy") + " rebake=" + RebakeLine(state));
            return Finish(sb, null, true);
        }

        var health = wall.GetComponent<StructureHealth>();
        if (health == null) return Finish(sb, "target wall has no StructureHealth", true);
        if (health.IsDestroyed)
        {
            sb.AppendLine("direct=none (already destroyed by " + StateValue(state, "killedBy") + "); rebake=" +
                          RebakeLine(state));
            return Finish(sb, null, true);
        }

        var amount = health.CurrentHealth;
        sb.AppendLine("direct damage to TARGET wall path='" + PathOf(wall.transform) + "' edge=" + wall.EdgeIndex +
                      " healthBefore=" + F1(amount) + " amount=" + F1(amount) + " (direct, not a ray)");
        DamageSystem.ApplyDamage(health, amount, (UnitStats)null, DamageType.Ranged, null);
        sb.AppendLine("applied=" + F1(amount) + " healthAfter=" + F1(health.CurrentHealth) + " destroyed=" +
                      health.IsDestroyed + " (Destroy is deferred to the end of the frame)");
        sb.AppendLine(RecordKill(state, health, "direct"));
        return Finish(sb, null, true);
    }

    /// <summary>
    ///     Called after the rebake settles. Until a real completion is observed it reports the counts and asserts
    ///     nothing. On completion it records the walk-through facts, the control and the pass rule.
    /// </summary>
    public static string AfterRebake()
    {
        var sb = new StringBuilder();
        sb.AppendLine("################ AfterRebake");
        Header(sb);
        var state = LoadState(out var note);
        sb.AppendLine("state=" + note);
        if (state == null) return Finish(sb, "no state; run Before first", true);
        if (!TargetPresent(state)) return Finish(sb, "NO_CLEAR_WALL: Before picked no target; no rebake to prove", true);

        var call = Int(state, "afterCalls") + 1;
        state["afterCalls"] = call.ToString(Inv);
        var settleCall = state.ContainsKey("afterEvaluated");
        var prevRayBlocked = Bool(state, "afterRayBlocked");
        var prevPathStatus = Int(state, "afterPathStatus");
        var prevPathLength = Float(state, "afterPathLength");
        var prevGapFound = Bool(state, "afterGapFound");
        var prevGapPoint = state.ContainsKey("afterGapPoint") ? V3(state["afterGapPoint"]) : Vector3.zero;
        var prevTris = Int(state, "trisAfter");
        sb.AppendLine("call=" + call + " settleCall=" + YesNo(settleCall) + " killedBy=" + StateValue(state, "killedBy") +
                      " rebakeStarted=" + YesNo(Bool(state, "rebakeStarted")) + " rebakeFinished=" +
                      YesNo(Bool(state, "rebakeFinished")));
        sb.AppendLine(TargetReRead(state));

        var keyNow = RecomputeKey(state, out var identity);
        var edge = Int(state, "edge");
        var service = StreamingNavMeshTileService.ResolveRuntimeAuthority();
        var pending = service != null ? service.PendingRegionRebakeCount : -1;
        var inFlight = service != null ? service.InFlightRegionRebakeCount : -1;
        sb.AppendLine("rebake service=" + (service == null ? "none" : "present") + " pending=" + pending +
                      " inFlight=" + inFlight + " agentType=" + (service != null ? service.PrimaryAgentTypeId : 0));
        sb.AppendLine("house keyBefore='" + StateValue(state, "houseKey") + "' keyNow='" + keyNow + "'");
        if (service == null) return Finish(sb, "FAIL: no StreamingNavMeshTileService", true);
        if (pending != 0 || inFlight != 0)
        {
            if (pending > 0 || inFlight > 0) state["rebakeStarted"] = "yes";
            SaveState(state);
            return Finish(sb, "waiting: rebake running (pending=" + pending + " inFlight=" + inFlight + ")", true);
        }

        var tri = MeasureTriangles(V3(state["centre"]), Float(state, "floorY"));
        var dataNow = TileDataIds(V3(state["centre"]), out var dataCount);
        var dataBefore = StateValue(state, "tileDataBefore");
        var trisBefore = Int(state, "trisBefore");
        var started = Bool(state, "rebakeStarted") ||
                      !string.Equals(dataNow, dataBefore, StringComparison.Ordinal) || tri.InBox != trisBefore;
        if (started) state["rebakeStarted"] = "yes";
        var elapsedMs = ElapsedMs(state);
        state["trisAfter"] = tri.InBox.ToString(Inv);
        state["trisTotalAfter"] = tri.Total.ToString(Inv);
        state["trisMsAfter"] = tri.Ms.ToString("R", Inv);
        state["tileDataAfter"] = dataNow;
        state["rebakeElapsedMs"] = elapsedMs.ToString("R", Inv);
        var finished = tri.InBox > trisBefore;
        state["rebakeFinished"] = YesNo(finished);
        sb.AppendLine("rebake started=" + YesNo(started) + " finished=" + YesNo(finished) + " elapsed=" +
                      F1(elapsedMs) + " ms triangles before/after=" + trisBefore + "/" + tri.InBox + " (total=" +
                      tri.Total + ", CalculateTriangulation " + F1(tri.Ms) + " ms) dataBefore=" + dataBefore +
                      " dataAfter=" + dataNow + " (count=" + dataCount + ")");
        if (!started)
        {
            SaveState(state);
            if (call >= MaxAfterCalls)
                return Finish(sb, "FAIL: no rebake observed after " + call + " calls (the request was refused or " +
                                  "the start failed; 0/0 alone is ambiguous)", true);
            return Finish(sb, "waiting: no rebake observed yet (NavMeshData identity and box triangles unchanged)", true);
        }

        if (!finished)
        {
            SaveState(state);
            if (call >= MaxAfterCalls)
                return Finish(sb, "FAIL: rebake started but the gap box gained no triangles after " + call + " calls", true);
            return Finish(sb, "waiting: rebake started, gap-box triangles unchanged yet", true);
        }

        var filter = Filter();
        var a = V3(state["A"]);
        var b = V3(state["B"]);
        var straight = Float(state, "straight");
        var blocked = NavRaycast(a, b, filter, out var rayPoint);
        var path = MeasurePath(a, b, filter);
        var gap = SampleGap(V3(state["centre"]), Float(state, "floorY"), filter);
        var targetTotal = CountEdgeColliders(identity, edge, out var targetEnabled);
        var otherEnabled = CountOtherEdgesEnabled(identity, edge);
        var host = HouseWallBreachHost.Instance;
        var breached = host != null ? host.GetBreachedEdges(state["houseKey"]) : Array.Empty<int>();
        var controlMeasured = state.ContainsKey("controlPath");
        var controlOk = CheckControl(sb, state, identity, filter);
        var onlyEdge = targetTotal > 0 && targetTotal == Int(state, "targetTotal") && targetEnabled == 0;
        var others = otherEnabled == Int(state, "otherEnabled");
        var breach = Contains(breached, edge);
        var preRay = Bool(state, "preRayBlocked");
        var rayOk = !blocked;
        var pathOk = path.Status == NavMeshPathStatus.PathComplete && Mathf.Abs(path.Length - straight) <= PathLengthTolerance;
        var triOk = tri.InBox > trisBefore;
        var pass = preRay && rayOk && pathOk && gap.Found && triOk && onlyEdge && others && controlOk && breach;

        sb.AppendLine("after NavMesh.Raycast A->B blocked=" + YesNo(blocked) + " hitPoint=" + V(rayPoint));
        sb.AppendLine("after CalculatePath status=" + path.Status + " length=" + F2(path.Length) + " straight=" +
                      F2(straight) + " delta=" + F2(Mathf.Abs(path.Length - straight)) + " corners=" + path.Corners +
                      " " + JoinCorners(path.Path));
        sb.AppendLine("after SamplePosition centre r=" + F2(GapSampleRadius) + " hit=" + YesNo(gap.Found) +
                      " point=" + V(gap.Point) + " dist=" + (gap.Found ? F2(gap.Distance) : "none"));
        sb.AppendLine("after targetEdge colliders=" + targetTotal + "/" + StateValue(state, "targetTotal") +
                      " enabled=" + targetEnabled + " otherEdgesEnabled=" + otherEnabled + "/" +
                      StateValue(state, "otherEnabled") + " breachRecorded=" + YesNo(breach) + " breachedEdges=" +
                      Join(breached));
        sb.AppendLine("pass inputs preRayBlocked=" + YesNo(preRay) + " afterRayOpen=" + YesNo(rayOk) +
                      " pathCompleteNearStraight=" + YesNo(pathOk) + " gapHitAt0.3m=" + YesNo(gap.Found) +
                      " trianglesIncreased=" + YesNo(triOk) + " onlyEdgeDisabled=" + YesNo(onlyEdge) +
                      " otherEdgesUnchanged=" + YesNo(others) + " controlMeasured=" + YesNo(controlMeasured) +
                      " controlUnchanged=" + YesNo(controlOk) + " breachRecorded=" + YesNo(breach));

        if (settleCall)
        {
            var stable = prevRayBlocked == blocked && prevPathStatus == (int)path.Status &&
                         Mathf.Abs(prevPathLength - path.Length) <= ControlTolerance &&
                         prevGapFound == gap.Found &&
                         (!gap.Found || Vector3.Distance(prevGapPoint, gap.Point) <= ControlTolerance) &&
                         Mathf.Abs(prevTris - tri.InBox) <= TriangleStableTolerance;
            var settlePass = Bool(state, "walkPass") && stable;
            var settleControlNote = controlMeasured
                ? string.Empty
                : "; the control was NOT measured (Before found only one qualifying wall at tier " +
                  StateValue(state, "tier") + "), so that clause is unproved";
            sb.AppendLine("settle stable=" + YesNo(stable) + " ray " + YesNo(prevRayBlocked) + "->" + YesNo(blocked) +
                          " pathStatus " + prevPathStatus + "->" + (int)path.Status + " pathLengthDelta=" +
                          F2(Mathf.Abs(prevPathLength - path.Length)) + " gapDelta=" +
                          (gap.Found && prevGapFound ? F2(Vector3.Distance(prevGapPoint, gap.Point)) : "n/a") +
                          " trisDelta=" + Mathf.Abs(prevTris - tri.InBox));
            sb.AppendLine("unproved=real save-slot write/read and a fresh world session; no agent was spawned or " +
                          "moved, so this proves NavMesh path data only.");
            return Finish(sb, (settlePass
                ? "PASS: walk-through open and the four values unchanged after the payload reapply"
                : "FAIL: the walk-through values moved after the payload reapply") + settleControlNote, true);
        }

        state["afterRayBlocked"] = YesNo(blocked);
        state["afterRayHit"] = Triple(rayPoint);
        state["afterPathStatus"] = ((int)path.Status).ToString(Inv);
        state["afterPathLength"] = path.Length.ToString("R", Inv);
        state["afterGapFound"] = YesNo(gap.Found);
        state["afterGapPoint"] = Triple(gap.Point);
        state["walkPass"] = YesNo(pass);
        state["afterEvaluated"] = "yes";
        SaveState(state);
        sb.AppendLine("unproved=real save-slot write/read and a fresh world session; no agent was spawned or moved, " +
                      "so this proves NavMesh path data only.");
        var controlNote = controlMeasured
            ? string.Empty
            : "; the control was NOT measured (Before found only one qualifying wall at tier " +
              StateValue(state, "tier") + "), so that clause is unproved";
        return Finish(sb, (pass
            ? "PASS: after the breach the navmesh ray A->B is open, the path is PathComplete within 0.5 m of " +
              "straight, the centre is walkable at 0.3 m, the gap box gained triangles, only that edge's colliders " +
              "are off and the control is unchanged"
            : "FAIL: see the pass-inputs line above") + controlNote, true);
    }

    /// <summary>Prints the host's SavePayload text verbatim and keeps a base64 copy for ReapplyCheck.</summary>
    public static string Payload()
    {
        var sb = new StringBuilder();
        sb.AppendLine("################ Payload");
        Header(sb);
        var state = LoadState(out var note);
        sb.AppendLine("state=" + note);
        if (state == null) return Finish(sb, "no state; run Before first", true);
        if (!TargetPresent(state)) return Finish(sb, "NO_CLEAR_WALL: no target, no payload", true);
        sb.AppendLine(TargetReRead(state));

        var host = HouseWallBreachHost.Instance;
        if (host == null) return Finish(sb, "no HouseWallBreachHost: run Lethal first", true);

        var payload = host.SavePayload();
        state["payload"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(payload ?? string.Empty));
        SaveState(state);
        sb.AppendLine("payloadBytes=" + (payload != null ? payload.Length : 0) +
                      " breachedEdges=" + Join(host.GetBreachedEdges(state["houseKey"])));
        sb.AppendLine("payload-begin");
        sb.AppendLine(string.IsNullOrEmpty(payload) ? "(empty)" : payload);
        sb.AppendLine("payload-end");
        return Finish(sb, null, true);
    }

    /// <summary>Parses the payload afresh and LoadPayloads it on the live host: no destruction, no save slot.</summary>
    public static string ReapplyCheck()
    {
        var sb = new StringBuilder();
        sb.AppendLine("################ ReapplyCheck");
        Header(sb);
        var state = LoadState(out var note);
        sb.AppendLine("state=" + note);
        if (state == null) return Finish(sb, "no state; run Before first", true);
        if (!TargetPresent(state)) return Finish(sb, "NO_CLEAR_WALL: no target to reapply", true);
        if (!state.TryGetValue("payload", out var encoded)) return Finish(sb, "no payload; run Payload first", true);
        sb.AppendLine(TargetReRead(state));

        var host = HouseWallBreachHost.Instance;
        if (host == null) return Finish(sb, "no HouseWallBreachHost", true);

        var payload = Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
        var accepted = host.LoadPayload(payload);
        RecomputeKey(state, out var identity);
        var edge = Int(state, "edge");
        var breached = host.GetBreachedEdges(state["houseKey"]);
        var total = CountEdgeColliders(identity, edge, out var enabled);
        var service = StreamingNavMeshTileService.ResolveRuntimeAuthority();
        var pending = service != null ? service.PendingRegionRebakeCount : -1;

        state["reapplyAt"] = Time.realtimeSinceStartup.ToString("R", Inv);
        state["reapplyAccepted"] = YesNo(accepted);
        SaveState(state);
        sb.AppendLine("freshParse=yes accepted=" + accepted + " destroyedNothing=yes saveSlotTouched=no pendingAfter=" +
                      pending);
        sb.AppendLine("breachedEdges=" + Join(breached) + " containsEdge=" + YesNo(Contains(breached, edge)));
        sb.AppendLine("edge colliders=" + total + " enabled=" + enabled + " identityFound=" + (identity != null));
        sb.AppendLine("control=" + CheckControl(sb, state, identity, Filter()));
        var pass = accepted && identity != null && Contains(breached, edge) && total > 0 && enabled == 0;
        var controlNote = state.ContainsKey("controlPath")
            ? string.Empty
            : "; the control was NOT measured (Before found only one qualifying wall at tier " +
              StateValue(state, "tier") + "), so that clause is unproved";
        return Finish(sb, (pass ? "PASS: fresh payload parse re-applied the breach and the edge is still disabled"
            : "FAIL: see lines above") + controlNote, true);
    }

    // ---------------------------------------------------------------- shooting the product rule

    private static string Shoot(string sideTag)
    {
        var sb = new StringBuilder();
        sb.AppendLine("################ Shoot" + char.ToUpperInvariant(sideTag[0]) + sideTag.Substring(1).ToLowerInvariant());
        Header(sb);
        var state = LoadState(out var note);
        sb.AppendLine("state=" + note);
        if (state == null) return Finish(sb, "no state; run Before first", true);
        if (!TargetPresent(state)) return Finish(sb, "NO_CLEAR_WALL: Before picked no target; nothing shot", true);
        if (!Application.isPlaying) return Finish(sb, "not in play mode; nothing shot", true);
        sb.AppendLine(TargetReRead(state));

        if (!TryResolveWall(state, out var wall)) return Finish(sb, "target wall is gone", true);
        var health = wall.GetComponent<StructureHealth>();
        var sign = sideTag == "OUTSIDE" ? 1f : -1f;
        var anchor = V3(sideTag == "OUTSIDE" ? state["A"] : state["B"]);
        var origin = new Vector3(anchor.x, Float(state, "floorY") + SolidBandHeight, anchor.z);
        var dir = Dir(origin, V3(state["centre"]));
        sb.AppendLine("-- shoot " + sideTag + " side=" + (sign > 0f ? "+" : "-") + " origin=" + V(origin) + " dir=" +
                      V(dir) + " amount=" + F1(HitDamage));
        AppendRay(sb, sideTag, origin, dir, state["wallPath"]);

        var gun = TraceGunRule(origin, dir);
        sb.AppendLine("gunRule blockerHits=" + gun.BlockerHits + " nearestFound=" + gun.Found);
        if (gun.RawIndex >= 0)
        {
            sb.AppendLine("  gunRule rawNearest='" + PathOf(RayHits[gun.RawIndex].collider.transform) + "' dist=" +
                          F2(RayHits[gun.RawIndex].distance) + " blocker=" +
                          YesNo(PlanEdgeHitResolver.IsBlocker(RayHits[gun.RawIndex].collider)) + " class=" +
                          ClassOf(RayHits[gun.RawIndex].collider));
        }

        if (!gun.Found)
        {
            sb.AppendLine("  damage=skipped (no accepted hit)");
            return Finish(sb, null, true);
        }

        var victim = gun.Hit.collider.GetComponentInParent<IDamageable>();
        var reached = health != null && ReferenceEquals(victim, health);
        sb.AppendLine("  accepted='" + PathOf(gun.Hit.collider.transform) + "' layer=" +
                      LayerOf(gun.Hit.collider.gameObject) + " class=" + ClassOf(gun.Hit.collider) + " dist=" +
                      F2(gun.Hit.distance) + " victim=" + (victim == null ? "none" : victim.GetType().Name) +
                      " reachedTargetWall=" + reached);
        if (victim == null)
        {
            sb.AppendLine("  damage=skipped (accepted hit has no IDamageable)");
            return Finish(sb, null, true);
        }

        if (victim.IsDead)
        {
            sb.AppendLine("  damage=skipped (victim already dead)");
            return Finish(sb, null, true);
        }

        var before = HealthOf(victim);
        DamageSystem.ApplyDamage(victim, HitDamage, (UnitStats)null, DamageType.Ranged, null);
        sb.AppendLine("  applied=" + F1(HitDamage) + " healthBefore=" + F1(before) + " healthAfter=" +
                      F1(HealthOf(victim)) + " destroyed=" + victim.IsDead);
        if (victim is StructureHealth structure && structure.IsDestroyed && ReferenceEquals(structure, health))
            sb.AppendLine("kill: " + RecordKill(state, structure, "gun-" + sideTag));
        else SaveState(state);
        return Finish(sb, null, true);
    }

    /// <summary>The product rule: the same PlanEdgeHitResolver.Select call the guns, launcher and Projectile make.</summary>
    private static GunHit TraceGunRule(Vector3 origin, Vector3 direction)
    {
        var result = new GunHit { RawIndex = -1 };
        var count = Physics.RaycastNonAlloc(origin, direction, RayHits, ShotLength, Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);
        for (var i = 0; i < count; i++)
        {
            if (PlanEdgeHitResolver.IsBlocker(RayHits[i].collider)) result.BlockerHits++;
            if (result.RawIndex < 0 || RayHits[i].distance < RayHits[result.RawIndex].distance) result.RawIndex = i;
        }

        var selected = PlanEdgeHitResolver.Select(RayHits, count, PlanHits, ShotLength);
        if (selected < 0) return result;
        result.Hit = RayHits[selected];
        result.Found = true;
        return result;
    }

    // ---------------------------------------------------------------- target selection

    private static ChunkGroup PickPlayerChunk(Vector3 player, StringBuilder sb, out string note)
    {
        note = "no live tagged wall under a HouseInteriorChunks root";
        Groups.Clear();
        var walls = FindAll<HouseWallEdge>();
        for (var i = 0; i < walls.Length; i++)
        {
            var wall = walls[i];
            if (wall == null || !wall.gameObject.activeInHierarchy || wall.EdgeIndex < 0) continue;
            if (!TryChunkRoot(wall.transform, out var chunk)) continue;
            var group = FindOrAddGroup(chunk.position);
            group.Walls.Add(wall);
            if (!ContainsTransform(group.Chunks, chunk))
            {
                group.Chunks.Add(chunk);
                EncapsulateChunkBounds(group, chunk);
            }
        }

        if (Groups.Count == 0) return null;

        var best = (ChunkGroup)null;
        var bestDistance = float.MaxValue;
        for (var i = 0; i < Groups.Count; i++)
        {
            var g = Groups[i];
            g.ContainsPlayer = XzWithin(g.Bounds, player);
            g.Distance = g.ContainsPlayer ? 0f : XzToBounds(g.Bounds, player);
            sb.AppendLine("  chunk pose=" + V(g.Pose) + " chunks=" + g.Chunks.Count + " taggedWalls=" +
                          g.Walls.Count + " boundsC=" + V(g.Bounds.center) + " size=" + V(g.Bounds.size) +
                          " containsPlayer=" + YesNo(g.ContainsPlayer) + " distXZ=" + F1(g.Distance));
            if (g.Distance >= bestDistance) continue;
            bestDistance = g.Distance;
            best = g;
        }

        if (best == null) return null;
        if (bestDistance > PlayerChunkRange)
        {
            note = "nearest live house chunk is " + F1(bestDistance) + " m from the player (limit " +
                   F1(PlayerChunkRange) + " m)";
            return null;
        }

        note = "'" + best.Chunks[0].name + "' pose=" + V(best.Pose) + " chunks=" + best.Chunks.Count +
               " containsPlayer=" + YesNo(best.ContainsPlayer) + " distXZ=" + F1(bestDistance);
        return best;
    }

    private static ChunkGroup FindOrAddGroup(Vector3 pose)
    {
        for (var i = 0; i < Groups.Count; i++)
        {
            if (Xz(Groups[i].Pose, pose) > OwnerPoseTolerance) continue;
            if (Mathf.Abs(Groups[i].Pose.y - pose.y) > 1f) continue;
            return Groups[i];
        }

        var group = new ChunkGroup { Pose = pose };
        Groups.Add(group);
        return group;
    }

    private static void EncapsulateChunkBounds(ChunkGroup group, Transform chunk)
    {
        var renderers = chunk.GetComponentsInChildren<Renderer>(true);
        var has = group.HasBounds;
        for (var i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] == null) continue;
            if (!has)
            {
                group.Bounds = renderers[i].bounds;
                has = true;
            }
            else group.Bounds.Encapsulate(renderers[i].bounds);
        }

        if (!has)
        {
            group.Bounds = new Bounds(chunk.position, Vector3.zero);
            has = true;
        }

        group.HasBounds = has;
    }

    private static WallRec DescribeWall(HouseWallEdge wall, HouseIdentity identity, HouseHandle handle, Vector3 player)
    {
        var rec = new WallRec
        {
            Wall = wall,
            Identity = identity,
            Handle = handle,
            Edge = wall.EdgeIndex,
            Path = PathOf(wall.transform),
            Distance = Xz(player, wall.transform.position),
        };
        if (wall.GetComponent<StructureHealth>() == null)
        {
            rec.Reject = "no same-object StructureHealth";
            return rec;
        }

        var plan = identity.Plan != null ? identity.Plan.Plan : null;
        if (plan == null)
        {
            rec.Reject = "house has no baked plan";
            return rec;
        }

        if (!HouseWallEdges.TryDecode(plan, rec.Edge, out rec.Vertical, out rec.Line, out rec.Span))
        {
            rec.Reject = "edge does not decode";
            return rec;
        }

        rec.Kind = rec.Vertical ? plan.GetVEdge(0, rec.Line, rec.Span) : plan.GetHEdge(0, rec.Line, rec.Span);
        if (!TryEdgeBox(identity, rec.Edge, out rec.Box))
        {
            rec.Reject = "no PlanEdges box for the edge";
            return rec;
        }

        if (!rec.Box.enabled)
        {
            rec.Reject = "PlanEdges box already disabled";
            return rec;
        }

        rec.FloorY = FloorY(identity);
        var world = rec.Box.transform.TransformPoint(rec.Box.center);
        rec.Centre = new Vector3(world.x, rec.FloorY, world.z);
        rec.Distance = Xz(player, rec.Centre);
        var thin = Mathf.Abs(rec.Box.size.x) <= Mathf.Abs(rec.Box.size.z) ? Vector3.right : Vector3.forward;
        var normal = Horizontal(rec.Box.transform.TransformDirection(thin));
        if (normal.sqrMagnitude < 0.0001f)
        {
            rec.Reject = "degenerate box thin axis";
            return rec;
        }

        rec.Tangent = Horizontal(Vector3.Cross(Vector3.up, normal));
        var outward = PlanOutward(plan, identity, rec.Vertical, rec.Line, rec.Span);
        var alignment = Vector3.Dot(normal, outward);
        if (Mathf.Abs(alignment) < 0.5f)
        {
            rec.Reject = "box normal not parallel to the plan outward";
            rec.Detail = "dot=" + F2(alignment);
            return rec;
        }

        rec.Normal = alignment < 0f ? -normal : normal;
        return rec;
    }

    private static void EvaluateClear(WallRec rec, NavMeshQueryFilter filter)
    {
        if (rec.Reject != null) return;
        if (rec.Kind == HouseEdgeKind.Door)
        {
            rec.Reject = "door";
            return;
        }

        if (rec.Kind == HouseEdgeKind.Window)
        {
            rec.Reject = "window";
            return;
        }

        if (rec.Kind != HouseEdgeKind.Solid)
        {
            rec.Reject = "kind=" + rec.Kind;
            return;
        }

        var a = EvaluateTier(rec, CorridorHalfWidth, CorridorHalfDepth, EndpointOffset, filter);
        var b = EvaluateTier(rec, TierBHalfWidth, TierBHalfDepth, TierBEndpointOffset, filter);
        rec.ClearA = a.Clear;
        rec.ClearB = b.Clear;
        rec.Overflow = a.Overflow || b.Overflow;
        rec.Obstacles = ObstacleText(a.Obstacles);
        if (a.Clear)
        {
            rec.Tier = "A";
            rec.EndpointPlus = a.EndpointPlus;
            rec.EndpointMinus = a.EndpointMinus;
            return;
        }

        if (b.Clear)
        {
            rec.Tier = "B";
            rec.EndpointPlus = b.EndpointPlus;
            rec.EndpointMinus = b.EndpointMinus;
            return;
        }

        rec.Reject = "corridor";
        rec.Detail = "A:" + a.Why + "; B:" + b.Why;
    }

    /// <summary>Both corridor sides and both endpoints for one tier; every obstacle is kept, never the first.</summary>
    private static TierResult EvaluateTier(WallRec rec, float halfWidth, float halfDepth, float endpointOffset,
        NavMeshQueryFilter filter)
    {
        var result = new TierResult();
        for (var s = 0; s < 2; s++)
        {
            var sign = s == 0 ? 1f : -1f;
            if (CorridorClear(rec, sign, halfWidth, halfDepth, result)) continue;
            if (result.Why.Length == 0) result.Why = "corridor" + (sign > 0f ? "+" : "-");
        }

        for (var s = 0; s < 2; s++)
        {
            var sign = s == 0 ? 1f : -1f;
            if (!TryEndpoint(rec, sign, endpointOffset, filter, out var snapped, out var why))
            {
                if (result.Why.Length == 0) result.Why = "endpoint" + (sign > 0f ? "+" : "-") + " [" + why + "]";
                continue;
            }

            if (sign > 0f) result.EndpointPlus = snapped;
            else result.EndpointMinus = snapped;
        }

        result.Clear = result.Why.Length == 0;
        return result;
    }

    /// <summary>True only when nothing but this edge's own box / far-end perpendicular neighbours is in the corridor.</summary>
    private static bool CorridorClear(WallRec rec, float sign, float halfWidth, float halfDepth, TierResult result)
    {
        var centre = rec.Centre + (rec.Normal * (halfDepth * sign));
        centre.y = rec.FloorY + ((CorridorBottom + CorridorTop) * 0.5f);
        var half = new Vector3(halfWidth, (CorridorTop - CorridorBottom) * 0.5f, halfDepth);
        var rotation = Quaternion.LookRotation(rec.Normal, Vector3.up);
        var layer7 = 1 << PlanEdgeBlockerRules.NavMeshBlockerLayer;
        if (ScanCorridor(centre, half, rotation, layer7, rec, result)) return false;
        return !ScanCorridor(centre, half, rotation, 1, rec, result);
    }

    /// <summary>Adds every distinct obstacle in one box pass; an exactly-full buffer is reported, never silent.</summary>
    private static bool ScanCorridor(Vector3 centre, Vector3 half, Quaternion rotation, int layerMask, WallRec rec,
        TierResult result)
    {
        var found = Physics.OverlapBoxNonAlloc(centre, half, Overlaps, rotation, layerMask,
            QueryTriggerInteraction.Ignore);
        if (found >= Overlaps.Length) result.Overflow = true;
        var blocked = false;
        for (var i = 0; i < found && i < Overlaps.Length; i++)
        {
            var candidate = Overlaps[i];
            Overlaps[i] = null;
            if (!ClassifyCorridor(candidate, rec, out _)) continue;
            if (!result.Obstacles.Contains(candidate)) result.Obstacles.Add(candidate);
            blocked = true;
        }

        return blocked;
    }

    /// <summary>A floor, foundation, low step or terrain is what the agent walks on, not a corridor obstacle.</summary>
    private static bool IsWalkOn(Collider candidate, WallRec rec) =>
        candidate is TerrainCollider || candidate.bounds.max.y <= rec.FloorY + FloorIgnoreAboveFloor;

    /// <summary>Every obstacle on one row: class + object name, de-duplicated, in scan order.</summary>
    private static string ObstacleText(List<Collider> obstacles)
    {
        if (obstacles.Count == 0) return "none";
        var sb = new StringBuilder(64);
        for (var i = 0; i < obstacles.Count; i++)
        {
            var candidate = obstacles[i];
            if (i > 0) sb.Append("; ");
            sb.Append(ClassOf(candidate)).Append(" '").Append(candidate.gameObject.name).Append('\'');
        }

        return sb.ToString();
    }

    /// <summary>False = ignore (own box, own wall piece, far-end perpendicular neighbour); true = obstacle.</summary>
    private static bool ClassifyCorridor(Collider candidate, WallRec rec, out string why)
    {
        why = string.Empty;
        if (candidate == null || !candidate.enabled || !candidate.gameObject.activeInHierarchy) return false;
        if (IsWalkOn(candidate, rec))
        {
            if (!IgnoredWalkOn.Contains(candidate)) IgnoredWalkOn.Add(candidate);
            return false;
        }

        if (ReferenceEquals(candidate, rec.Box)) return false;

        if (TryEdgeOf(candidate, out _, out var edge, out var part))
        {
            if (edge == rec.Edge) return false;
            if (IsPerpendicularEnd(rec, edge, candidate.bounds.center)) return false;
            why = "planBox(edge=" + edge + ",part=" + part + ") '" + PathOf(candidate.transform) + "'";
            return true;
        }

        var tag = candidate.GetComponentInParent<HouseWallEdge>();
        if (tag != null)
        {
            if (tag.EdgeIndex == rec.Edge) return false;
            if (IsPerpendicularEnd(rec, tag.EdgeIndex, candidate.bounds.center)) return false;
            why = "wall(edge=" + tag.EdgeIndex + ") '" + PathOf(candidate.transform) + "'";
            return true;
        }

        why = ClassOf(candidate) + " '" + PathOf(candidate.transform) + "'";
        return true;
    }

    private static bool IsPerpendicularEnd(WallRec rec, int edge, Vector3 point)
    {
        var plan = rec.Identity != null && rec.Identity.Plan != null ? rec.Identity.Plan.Plan : null;
        if (plan == null || !HouseWallEdges.TryDecode(plan, edge, out var vertical, out _, out _)) return false;
        if (vertical == rec.Vertical) return false;
        var offset = Mathf.Abs(Vector3.Dot(point - rec.Centre, rec.Tangent));
        return offset >= WallHalfLength(rec) - 0.3f;
    }

    private static float WallHalfLength(WallRec rec) =>
        Mathf.Max(rec.Box.size.x, rec.Box.size.z) * 0.5f *
        Mathf.Max(Mathf.Abs(rec.Box.transform.lossyScale.x), Mathf.Abs(rec.Box.transform.lossyScale.z));

    private static bool TryEndpoint(WallRec rec, float sign, float endpointOffset, NavMeshQueryFilter filter,
        out Vector3 snapped, out string why)
    {
        snapped = rec.Centre;
        var query = rec.Centre + (rec.Normal * (endpointOffset * sign));
        query.y = rec.FloorY + 0.05f;
        if (!NavMesh.SamplePosition(query, out var hit, EndpointSnapRadius, filter))
        {
            why = "no mesh within " + F2(EndpointSnapRadius) + " m";
            return false;
        }

        var flat = hit.position - rec.Centre;
        flat.y = 0f;
        var offset = Vector3.Dot(flat, rec.Normal);
        if (sign > 0f ? offset <= 0.1f : offset >= -0.1f)
        {
            why = "snapped on the wrong side (offset=" + F2(offset) + " m)";
            return false;
        }

        snapped = hit.position;
        why = "snap=" + F2(Vector3.Distance(query, hit.position)) + " m sideOffset=" + F2(offset) + " m";
        return true;
    }

    private static bool TryEdgeBox(HouseIdentity identity, int edge, out BoxCollider box)
    {
        box = null;
        if (identity == null) return false;

        var blockers = identity.GetComponentsInChildren<HouseWallEdgeBlockers>(true);
        for (var b = 0; b < blockers.Length; b++)
        {
            if (blockers[b] == null) continue;
            for (var i = 0; i < blockers[b].Count; i++)
            {
                if (!blockers[b].TryGetPart(i, out var candidateEdge, out _) || candidateEdge != edge) continue;
                var candidate = blockers[b].GetCollider(i);
                if (candidate == null) continue;
                if (candidate.enabled) { box = candidate; return true; }
                if (box == null) box = candidate;
            }
        }

        return box != null;
    }

    private static Vector3 PlanOutward(HousePlanData plan, HouseIdentity identity, bool vertical, int line, int span)
    {
        var negative = vertical ? plan.IsOccupied(0, line - 1, span) : plan.IsOccupied(0, span, line - 1);
        var positive = vertical ? plan.IsOccupied(0, line, span) : plan.IsOccupied(0, span, line);
        var sign = negative && !positive ? 1f : -1f;
        var local = vertical ? new Vector3(sign, 0f, 0f) : new Vector3(0f, 0f, sign);
        return Horizontal(identity.transform.TransformDirection(local));
    }

    private static Vector3 ShotOrigin(WallRec rec, float sign) =>
        rec.Centre + (rec.Normal * (sign * ShotOffset)) + (Vector3.up * SolidBandHeight);

    private static WallRec PickControl(WallRec target, string tier)
    {
        for (var i = 0; i < Clear.Count; i++)
        {
            var candidate = Clear[i];
            if (ReferenceEquals(candidate, target)) continue;
            if (candidate.Identity == null || target.Identity == null) continue;
            if (candidate.Identity.HouseId != target.Identity.HouseId) continue;
            if (candidate.Edge == target.Edge) continue;
            if (!TierClears(candidate, tier)) continue;
            return candidate;
        }

        return null;
    }

    private static bool TierClears(WallRec rec, string tier) => tier == "A" ? rec.ClearA : rec.ClearB;

    private static void CaptureControl(StringBuilder sb, Dictionary<string, string> state, HouseIdentity identity,
        WallRec control, NavMeshQueryFilter filter)
    {
        var a = control.EndpointPlus;
        var b = control.EndpointMinus;
        var straight = Vector3.Distance(a, b);
        var blocked = NavRaycast(a, b, filter, out var rayPoint);
        var path = MeasurePath(a, b, filter);
        var total = CountEdgeColliders(identity, control.Edge, out var enabled);

        state["controlPath"] = control.Path;
        state["controlEdge"] = control.Edge.ToString(Inv);
        state["controlPivot"] = Triple(control.Wall.transform.position);
        state["controlA"] = Triple(a);
        state["controlB"] = Triple(b);
        state["controlStraight"] = straight.ToString("R", Inv);
        state["controlRayBlocked"] = YesNo(blocked);
        state["controlRayHit"] = Triple(rayPoint);
        state["controlPathStatus"] = ((int)path.Status).ToString(Inv);
        state["controlPathLength"] = path.Length.ToString("R", Inv);
        state["controlTotal"] = total.ToString(Inv);
        state["controlEnabled"] = enabled.ToString(Inv);
        sb.AppendLine("control edge=" + control.Edge + " wall='" + control.Path + "' A/B=(" + V(a) + "," + V(b) +
                      ") straight=" + F2(straight) + " rayBlocked=" + YesNo(blocked) + " hitPoint=" + V(rayPoint) +
                      " pathStatus=" + path.Status + " pathLength=" + F2(path.Length) + " colliders=" + total +
                      " enabled=" + enabled);
    }

    private static bool CheckControl(StringBuilder sb, Dictionary<string, string> state, HouseIdentity identity,
        NavMeshQueryFilter filter)
    {
        if (!state.ContainsKey("controlPath"))
        {
            sb.AppendLine("control=NOT MEASURED (Before found only one qualifying wall at tier " +
                          StateValue(state, "tier") + "; the control clause is unproved)");
            return false;
        }

        var controlWall = FindWall(state["controlPath"], Int(state, "controlEdge"), V3(state["controlPivot"]));
        var a = V3(state["controlA"]);
        var b = V3(state["controlB"]);
        var blocked = NavRaycast(a, b, filter, out var rayPoint);
        var path = MeasurePath(a, b, filter);
        var total = CountEdgeColliders(identity, Int(state, "controlEdge"), out var enabled);
        var sameRay = blocked == Bool(state, "controlRayBlocked") &&
                      (!blocked || Vector3.Distance(rayPoint, V3(state["controlRayHit"])) <= ControlTolerance);
        var samePath = (int)path.Status == Int(state, "controlPathStatus") &&
                       Mathf.Abs(path.Length - Float(state, "controlPathLength")) <= ControlTolerance;
        var sameColliders = total == Int(state, "controlTotal") && enabled == Int(state, "controlEnabled");
        sb.AppendLine("control wallAlive=" + YesNo(controlWall != null) + " rayBlocked=" + YesNo(blocked) + "/" +
                      YesNo(Bool(state, "controlRayBlocked")) + " hitDelta=" +
                      (blocked ? F2(Vector3.Distance(rayPoint, V3(state["controlRayHit"]))) : "n/a") +
                      " pathStatus=" + path.Status + "/" + (NavMeshPathStatus)Int(state, "controlPathStatus") +
                      " pathLengthDelta=" + F2(Mathf.Abs(path.Length - Float(state, "controlPathLength"))) +
                      " colliders=" + total + "/" + StateValue(state, "controlTotal") + " enabled=" + enabled +
                      "/" + StateValue(state, "controlEnabled"));
        return controlWall != null && sameRay && samePath && sameColliders;
    }

    // ---------------------------------------------------------------- shot facts

    /// <summary>One cast reduced to raw nearest, nearest wall hit, and the PRODUCT rule's pick and class.</summary>
    private static SideFacts CastSide(Vector3 origin, Vector3 direction, WallRec rec)
    {
        var facts = new SideFacts { WallDistance = float.PositiveInfinity };
        var count = Physics.RaycastNonAlloc(origin, direction, RayHits, ShotLength, Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);
        if (count <= 0)
        {
            facts.PassThrough = true;
            return facts;
        }

        facts.AnyHit = true;
        facts.Count = count;
        facts.RawIndex = 0;
        for (var i = 1; i < count; i++)
        {
            if (RayHits[i].distance < RayHits[facts.RawIndex].distance) facts.RawIndex = i;
        }

        facts.RawDistance = RayHits[facts.RawIndex].distance;
        facts.RawIsBlocker = PlanEdgeHitResolver.IsBlocker(RayHits[facts.RawIndex].collider);
        facts.RawClass = ClassOf(RayHits[facts.RawIndex].collider);
        facts.RawPath = PathOf(RayHits[facts.RawIndex].collider.transform);
        facts.Near = facts.RawDistance < NearShotDistance;
        for (var i = 0; i < count; i++)
        {
            if (RayHits[i].collider == null || !IsUnder(RayHits[i].collider.transform, rec.Path)) continue;
            if (RayHits[i].distance < facts.WallDistance) facts.WallDistance = RayHits[i].distance;
        }

        var selected = PlanEdgeHitResolver.Select(RayHits, count, PlanHits, ShotLength);
        if (selected >= 0)
        {
            var hit = RayHits[selected];
            facts.RuleFound = true;
            facts.RuleCollider = hit.collider;
            facts.RuleDistance = hit.distance;
            facts.RuleClass = ClassOf(hit.collider);
            facts.RulePath = PathOf(hit.collider.transform);
            facts.RuleIsBlocker = PlanEdgeHitResolver.IsBlocker(hit.collider);
            facts.RuleReachesWall = IsUnder(hit.collider.transform, rec.Path);
            facts.RuleInHouse = InsideHouse(rec.Handle, hit.point, 0.5f);
            facts.RulePoint = hit.point;
        }

        facts.PassThrough = !facts.RuleFound || !facts.RuleInHouse;
        return facts;
    }

    private static string DescribeSide(SideFacts facts)
    {
        var raw = facts.AnyHit
            ? "raw='" + facts.RawClass + "' dist=" + F2(facts.RawDistance) + " blocker=" + YesNo(facts.RawIsBlocker) +
              " path='" + facts.RawPath + "'"
            : "raw=none";
        var wall = facts.WallDistance < float.PositiveInfinity ? F2(facts.WallDistance) : "none";
        var gap = facts.RawIsBlocker && facts.WallDistance < float.PositiveInfinity
            ? F2(facts.WallDistance - facts.RawDistance)
            : "none";
        var rule = facts.RuleFound
            ? "rule='" + facts.RuleClass + "' dist=" + F2(facts.RuleDistance) + " blocker=" +
              YesNo(facts.RuleIsBlocker) + " reachesWall=" + YesNo(facts.RuleReachesWall) + " inHouse=" +
              YesNo(facts.RuleInHouse) + " path='" + facts.RulePath + "'"
            : "rule=none";
        return raw + " wallDist=" + wall + " gap=" + gap + " " + rule + " nearStop=" + YesNo(facts.Near) +
               " passThrough=" + YesNo(facts.PassThrough);
    }

    /// <summary>The class of a collider, so a stop is never silently blamed on the wrong thing.</summary>
    private static string ClassOf(Collider candidate)
    {
        if (candidate == null) return "none";
        if (TryEdgeOf(candidate, out _, out var edge, out var part))
            return "planBox(edge=" + edge + (part == HouseWallEdges.WholeEdgePart ? "" : ",part=" + part) + ")";
        var tag = candidate.GetComponentInParent<HouseWallEdge>();
        if (tag != null) return "wall(edge=" + tag.EdgeIndex + ")";
        var name = candidate.gameObject.name;
        if (name.StartsWith("NavBlocker", StringComparison.Ordinal)) return "furniture-blocker";
        if (candidate.gameObject.layer == PlanEdgeBlockerRules.NavMeshBlockerLayer) return "layer7-blocker";
        if (candidate.gameObject.layer == 0) return "furniture/prop";
        return "other(layer=" + candidate.gameObject.layer + ")";
    }

    private static bool TryEdgeOf(Collider candidate, out HouseWallEdgeBlockers blockers, out int edge, out char part)
    {
        blockers = candidate != null ? candidate.GetComponent<HouseWallEdgeBlockers>() : null;
        edge = -1;
        part = HouseWallEdges.WholeEdgePart;
        if (blockers == null) return false;

        for (var i = 0; i < blockers.Count; i++)
        {
            if (!ReferenceEquals(blockers.GetCollider(i), candidate)) continue;
            return blockers.TryGetPart(i, out edge, out part);
        }

        return false;
    }

    // ---------------------------------------------------------------- measurement

    private static TriFacts MeasureTriangles(Vector3 centre, float floorY)
    {
        var facts = new TriFacts();
        var clock = Time.realtimeSinceStartup;
        var triangulation = NavMesh.CalculateTriangulation();
        facts.Ms = (Time.realtimeSinceStartup - clock) * 1000f;
        var vertices = triangulation.vertices;
        var indices = triangulation.indices;
        facts.Total = indices != null ? indices.Length / 3 : 0;
        if (vertices == null || indices == null) return facts;

        var y0 = floorY - TriangleYRangeDown;
        var y1 = floorY + TriangleYRangeUp;
        for (var i = 0; i + 2 < indices.Length; i += 3)
        {
            var a = vertices[indices[i]];
            var b = vertices[indices[i + 1]];
            var c = vertices[indices[i + 2]];
            var x = (a.x + b.x + c.x) / 3f;
            var y = (a.y + b.y + c.y) / 3f;
            var z = (a.z + b.z + c.z) / 3f;
            if (x < centre.x - TriangleBoxHalf || x > centre.x + TriangleBoxHalf) continue;
            if (z < centre.z - TriangleBoxHalf || z > centre.z + TriangleBoxHalf) continue;
            if (y < y0 || y > y1) continue;
            facts.InBox++;
        }

        return facts;
    }

    private static PathFacts MeasurePath(Vector3 from, Vector3 to, NavMeshQueryFilter filter)
    {
        var facts = new PathFacts();
        var path = new NavMeshPath();
        facts.Calculated = NavMesh.CalculatePath(from, to, filter, path);
        facts.Status = path.status;
        facts.Length = PathLength(path);
        facts.Corners = path.corners.Length;
        facts.Path = path;
        return facts;
    }

    private static float PathLength(NavMeshPath path)
    {
        var corners = path.corners;
        var length = 0f;
        for (var i = 1; i < corners.Length; i++) length += Vector3.Distance(corners[i - 1], corners[i]);
        return length;
    }

    private static string JoinCorners(NavMeshPath path)
    {
        if (path == null) return string.Empty;
        var sb = new StringBuilder(96);
        var corners = path.corners;
        for (var i = 0; i < corners.Length && i < 10; i++) sb.Append(V(corners[i])).Append(' ');
        if (corners.Length > 10) sb.Append("...");
        return sb.ToString();
    }

    private static bool NavRaycast(Vector3 from, Vector3 to, NavMeshQueryFilter filter, out Vector3 blockedAt)
    {
        if (NavMesh.Raycast(from, to, out var hit, filter))
        {
            blockedAt = hit.position;
            return true;
        }

        blockedAt = to;
        return false;
    }

    private struct GapFacts
    {
        public bool Found;
        public Vector3 Point;
        public float Distance;
    }

    private static GapFacts SampleGap(Vector3 centre, float floorY, NavMeshQueryFilter filter)
    {
        var facts = new GapFacts();
        var query = new Vector3(centre.x, floorY + 0.02f, centre.z);
        facts.Found = NavMesh.SamplePosition(query, out var hit, GapSampleRadius, filter);
        facts.Point = facts.Found ? hit.position : query;
        facts.Distance = facts.Found ? Vector3.Distance(query, hit.position) : float.NaN;
        return facts;
    }

    /// <summary>Live NavMeshData instance ids covering the wall: the tile's data object, read only if available.</summary>
    private static string TileDataIds(Vector3 point, out int count)
    {
        count = 0;
        try
        {
            var service = StreamingNavMeshTileService.ResolveRuntimeAuthority();
            if (service == null || TilesField == null) return "unreadable";
            if (!(TilesField.GetValue(service) is IDictionary tiles)) return "unreadable";

            var ids = new List<int>(4);
            foreach (DictionaryEntry tile in tiles)
            {
                var datas = DatasOf(tile.Value);
                if (datas == null) continue;
                for (var i = 0; i < datas.Count; i++)
                {
                    if (!(datas[i] is NavMeshData data) || data == null) continue;
                    var bounds = data.sourceBounds;
                    if (point.x < bounds.min.x || point.x > bounds.max.x) continue;
                    if (point.z < bounds.min.z || point.z > bounds.max.z) continue;
                    ids.Add(data.GetInstanceID());
                    count++;
                }
            }

            if (ids.Count == 0) return "none";
            ids.Sort();
            var sb = new StringBuilder(32);
            for (var i = 0; i < ids.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(ids[i]);
            }

            return sb.ToString();
        }
        catch (Exception exception)
        {
            return "unreadable(" + exception.GetType().Name + ")";
        }
    }

    private static IList DatasOf(object entry)
    {
        if (entry == null) return null;
        var field = entry.GetType().GetField("Datas",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        return field != null ? field.GetValue(entry) as IList : null;
    }

    private static bool InsideHouse(HouseHandle handle, Vector3 point, float margin)
    {
        if (!handle.IsValid) return true;
        var bounds = handle.WorldBounds;
        if (bounds.size == Vector3.zero) return true;
        return point.x >= bounds.min.x - margin && point.x <= bounds.max.x + margin &&
               point.y >= bounds.min.y - margin && point.y <= bounds.max.y + margin &&
               point.z >= bounds.min.z - margin && point.z <= bounds.max.z + margin;
    }

    private static float ElapsedMs(Dictionary<string, string> state)
    {
        if (!state.TryGetValue("lethalAt", out var value)) return float.NaN;
        return (Time.realtimeSinceStartup - Float(value)) * 1000f;
    }

    // ---------------------------------------------------------------- capture / compare helpers

    private static void AppendWallRow(StringBuilder sb, WallRec rec)
    {
        sb.AppendLine("  wall='" + rec.Path + "' edge=" + rec.Edge + " kind=" + rec.Kind + " vertical=" +
                      YesNo(rec.Vertical) + " planBox=" + (rec.Box != null ? "yes" : "no") + " distPlayerXZ=" +
                      F1(rec.Distance) + " tier=" + rec.Tier + " A=" + YesNo(rec.ClearA) + " B=" +
                      YesNo(rec.ClearB) + " obstacles=" + rec.Obstacles +
                      (rec.Overflow ? " OVERFLOW" : string.Empty) + " " +
                      (rec.Reject == null
                          ? "QUALIFIED"
                          : "REJECT " + rec.Reject + (rec.Detail.Length > 0 ? " [" + rec.Detail + "]" : string.Empty)));
    }

    private static void SortClear()
    {
        for (var i = 1; i < Clear.Count; i++)
        {
            var item = Clear[i];
            var j = i - 1;
            while (j >= 0 && Clear[j].Distance > item.Distance)
            {
                Clear[j + 1] = Clear[j];
                j--;
            }

            Clear[j + 1] = item;
        }
    }

    private static void AppendRay(StringBuilder sb, string tag, Vector3 origin, Vector3 dir, string wallPath)
    {
        var count = Physics.RaycastNonAlloc(origin, dir, RayHits, ShotLength, Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);
        SortHits(count);
        sb.AppendLine("ray " + tag + " origin=" + V(origin) + " dir=" + V(dir) + " hits=" + count);
        for (var i = 0; i < count && i < HitLogLimit; i++)
        {
            var hit = RayHits[i];
            sb.AppendLine("  " + tag + "[" + i + "] dist=" + F2(hit.distance) + " class=" + ClassOf(hit.collider) +
                          " collider='" + PathOf(hit.collider.transform) + "' layer=" +
                          LayerOf(hit.collider.gameObject) + " isBlocker=" +
                          YesNo(PlanEdgeHitResolver.IsBlocker(hit.collider)) + " isTargetWall=" +
                          YesNo(IsUnder(hit.collider.transform, wallPath)));
        }

        if (count > HitLogLimit) sb.AppendLine("  " + tag + " ... +" + (count - HitLogLimit) + " further hits");
    }

    private static void SortHits(int count)
    {
        for (var i = 1; i < count && i < RayHits.Length; i++)
        {
            var item = RayHits[i];
            var j = i - 1;
            while (j >= 0 && RayHits[j].distance > item.distance)
            {
                RayHits[j + 1] = RayHits[j];
                j--;
            }

            RayHits[j + 1] = item;
        }
    }

    // ---------------------------------------------------------------- house / collider helpers

    private static bool TryChunkRoot(Transform wall, out Transform chunk)
    {
        for (var current = wall; current != null; current = current.parent)
        {
            if (current.parent != null && current.parent.name == "HouseInteriorChunks")
            {
                chunk = current;
                return true;
            }
        }

        chunk = null;
        return false;
    }

    private static bool ContainsTransform(List<Transform> list, Transform candidate)
    {
        for (var i = 0; i < list.Count; i++) if (list[i] == candidate) return true;
        return false;
    }

    private static bool TryResolveHouse(Vector3 chunkPose, out HouseIdentity identity, out HouseHandle handle)
    {
        identity = null;
        handle = default;
        var best = float.MaxValue;
        var count = HouseRegistry.FindHousesNear(chunkPose, HouseSearch, Houses);
        for (var i = 0; i < count; i++)
        {
            var candidate = Houses[i];
            if (!candidate.IsValid) continue;
            var distance = Xz(chunkPose, candidate.Instance.Position);
            if (distance >= best) continue;
            best = distance;
            handle = candidate;
        }

        if (!handle.IsValid) return false;
        identity = handle.Id != 0 && HouseIdentity.TryGetHouse(handle.Id, out var found) ? found : null;
        return identity != null;
    }

    private static bool IsUnder(Transform leaf, string wallPath)
    {
        if (string.IsNullOrEmpty(wallPath)) return false;
        var path = PathOf(leaf);
        return path == wallPath || path.StartsWith(wallPath + "/", StringComparison.Ordinal);
    }

    private static int CountEdgeColliders(HouseIdentity identity, int edge, out int enabled)
    {
        enabled = 0;
        var total = 0;
        if (identity == null) return 0;

        var blockers = identity.GetComponentsInChildren<HouseWallEdgeBlockers>(true);
        for (var b = 0; b < blockers.Length; b++)
        {
            if (blockers[b] == null) continue;
            ColliderBuffer.Clear();
            var count = blockers[b].GetColliders(edge, ColliderBuffer);
            for (var i = 0; i < count; i++)
            {
                if (ColliderBuffer[i] == null) continue;
                total++;
                if (ColliderBuffer[i].enabled) enabled++;
            }
        }

        return total;
    }

    private static int CountOtherEdgesEnabled(HouseIdentity identity, int edge)
    {
        if (identity == null) return 0;

        var enabled = 0;
        var blockers = identity.GetComponentsInChildren<HouseWallEdgeBlockers>(true);
        for (var b = 0; b < blockers.Length; b++)
        {
            if (blockers[b] == null) continue;
            for (var i = 0; i < blockers[b].Count; i++)
            {
                if (!blockers[b].TryGetPart(i, out var partEdge, out _) || partEdge == edge) continue;
                var collider = blockers[b].GetCollider(i);
                if (collider != null && collider.enabled) enabled++;
            }
        }

        return enabled;
    }

    private static float FloorY(HouseIdentity identity)
    {
        var plan = identity != null ? identity.Plan : null;
        var data = plan != null ? plan.Plan : null;
        return data != null
            ? identity.transform.TransformPoint(new Vector3(0f, data.StoreyBaseLocalY(0), 0f)).y
            : identity.transform.position.y;
    }

    /// <summary>
    ///     Says what FloorY actually is next to the baked mesh height and the floor collider top, so a corridor box
    ///     that dips into the slab is visible in the log instead of looking like a wall defect.
    /// </summary>
    private static void AppendFloorCheck(StringBuilder sb, HouseIdentity identity, Vector3 player,
        NavMeshQueryFilter filter)
    {
        var floorY = FloorY(identity);
        var meshFound = SampleMeshHeight(player, floorY, filter, out var meshY);
        var topFound = FloorTopNear(player, floorY, out var floorTop);
        var bottom = floorY + CorridorBottom;
        sb.AppendLine("floorY=" + F2(floorY) + " meshY=" + (meshFound ? F2(meshY) : "none") + " floorTop=" +
                      (topFound ? F2(floorTop) : "none") + " corridorBottom=" + F2(bottom) +
                      (meshFound ? " meshFloorDelta=" + F2(meshY - floorY) : string.Empty) +
                      (topFound ? " topFloorDelta=" + F2(floorTop - floorY) + " bottomBelowTop=" +
                                  F2(floorTop - bottom) : string.Empty));
    }

    private static bool SampleMeshHeight(Vector3 point, float floorY, NavMeshQueryFilter filter, out float meshY)
    {
        meshY = 0f;
        var query = new Vector3(point.x, floorY + CorridorBottom, point.z);
        if (!NavMesh.SamplePosition(query, out var hit, 2f, filter)) return false;
        meshY = hit.position.y;
        return true;
    }

    /// <summary>Highest floor-slab collider top within a short downward probe at the point; false when none is hit.</summary>
    private static bool FloorTopNear(Vector3 point, float floorY, out float top)
    {
        top = 0f;
        var found = false;
        var origin = new Vector3(point.x, floorY + 0.6f, point.z);
        var count = Physics.RaycastNonAlloc(origin, Vector3.down, RayHits, 1.4f, Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);
        for (var i = 0; i < count; i++)
        {
            var candidate = RayHits[i].collider;
            if (candidate == null) continue;
            if (PathOf(candidate.transform).IndexOf("/Floors/", StringComparison.Ordinal) < 0) continue;
            var candidateTop = candidate.bounds.max.y;
            if (!found || candidateTop > top)
            {
                top = candidateTop;
                found = true;
            }
        }

        return found;
    }

    private static string ArchetypeKey(HouseIdentity identity) =>
        identity == null ? "?" : identity.Plan != null && !string.IsNullOrEmpty(identity.Plan.ArchetypeKey)
            ? identity.Plan.ArchetypeKey
            : identity.gameObject.name;

    private static Vector3 ResolvePlayer(out string note)
    {
        var manager = UnitManager.Instance;
        if (manager != null)
        {
            Players.Clear();
            var units = manager.GetUnitsByRole(UnitRole.Player, Players);
            if (units != null && units.Count > 0 && units[0] != null)
            {
                note = "UnitManager player";
                return units[0].transform.position;
            }
        }

        var camera = Camera.main;
        note = camera != null ? "Camera.main fallback" : "world origin fallback";
        return camera != null ? camera.transform.position : Vector3.zero;
    }

    private static T[] FindAll<T>() where T : Component =>
        UnityEngine.Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None);

    private static NavMeshQueryFilter Filter()
    {
        var service = StreamingNavMeshTileService.ResolveRuntimeAuthority();
        return new NavMeshQueryFilter
        {
            areaMask = NavMesh.AllAreas,
            agentTypeID = service != null ? service.PrimaryAgentTypeId : 0,
        };
    }

    private static bool TryResolveWall(Dictionary<string, string> state, out HouseWallEdge wall)
    {
        wall = FindWall(state["wallPath"], Int(state, "edge"), V3(state["wallPivot"]));
        return wall != null;
    }

    private static HouseWallEdge FindWall(string path, int edge, Vector3 pivot)
    {
        HouseWallEdge inactive = null;
        var walls = FindAll<HouseWallEdge>();
        for (var i = 0; i < walls.Length; i++)
        {
            var candidate = walls[i];
            if (candidate == null || candidate.EdgeIndex != edge) continue;
            if (PathOf(candidate.transform) != path || Xz(candidate.transform.position, pivot) > 2f) continue;
            if (candidate.gameObject.activeInHierarchy) return candidate;
            if (inactive == null) inactive = candidate;
        }

        return inactive;
    }

    private static string TargetReRead(Dictionary<string, string> state)
    {
        var wall = FindWall(state["wallPath"], Int(state, "edge"), V3(state["wallPivot"]));
        var identity = HouseIdentity.TryGetHouse(Int(state, "houseId"), out var found) ? found : null;
        var hasBox = TryEdgeBox(identity, Int(state, "edge"), out var box);
        return "target re-read wall=" + (wall != null ? "present" : "gone") + " path='" + state["wallPath"] +
               "' planBox=" + (hasBox ? "'" + PathOf(box.transform) + "' enabled=" + YesNo(box.enabled) : "absent");
    }

    private static string RecomputeKey(Dictionary<string, string> state, out HouseIdentity identity)
    {
        identity = HouseIdentity.TryGetHouse(Int(state, "houseId"), out var found) ? found : null;
        return identity != null ? HouseWallBreachHost.HouseKeyFor(identity) : string.Empty;
    }

    private static string RecordKill(Dictionary<string, string> state, StructureHealth health, string how)
    {
        var identity = HouseIdentity.TryGetHouse(Int(state, "houseId"), out var found) ? found : null;
        var service = StreamingNavMeshTileService.ResolveRuntimeAuthority();
        var pending = service != null ? service.PendingRegionRebakeCount : -1;
        var inFlight = service != null ? service.InFlightRegionRebakeCount : -1;
        var host = HouseWallBreachHost.Instance;
        var breached = host != null ? host.GetBreachedEdges(state["houseKey"]) : Array.Empty<int>();
        var total = CountEdgeColliders(identity, Int(state, "edge"), out var enabled);

        state["killedBy"] = how;
        state["lethalAt"] = Time.realtimeSinceStartup.ToString("R", Inv);
        state["lethalFrame"] = Time.frameCount.ToString(Inv);
        state["pendingAfterKill"] = pending.ToString(Inv);
        state["inFlightAfterKill"] = inFlight.ToString(Inv);
        if (pending > 0 || inFlight > 0) state["rebakeStarted"] = "yes";
        state["breachedAtKill"] = Join(breached);
        state["targetEnabledAtKill"] = enabled.ToString(Inv);
        state["targetTotalAtKill"] = total.ToString(Inv);
        SaveState(state);
        return "killedBy=" + how + " destroyed=" + YesNo(health != null && health.IsDestroyed) +
               " breachRecorded=" + YesNo(Contains(breached, Int(state, "edge"))) + " collidersEnabled=" + enabled +
               "/" + total + " rebakePending=" + pending + " inFlight=" + inFlight;
    }

    private static string RebakeLine(Dictionary<string, string> state) =>
        "started=" + YesNo(Bool(state, "rebakeStarted")) + " finished=" + YesNo(Bool(state, "rebakeFinished")) +
        " elapsedMs=" + F1(ElapsedMs(state));

    private static string StateValue(Dictionary<string, string> state, string key) =>
        state.TryGetValue(key, out var value) ? value : "?";

    private static bool TargetPresent(Dictionary<string, string> state) =>
        state.TryGetValue("target", out var value) && value == "yes";

    // ---------------------------------------------------------------- state file

    private static void SaveState(Dictionary<string, string> state)
    {
        var keys = new List<string>(state.Keys);
        keys.Sort(StringComparer.Ordinal);
        var sb = new StringBuilder();
        for (var i = 0; i < keys.Count; i++) sb.Append(keys[i]).Append('=').Append(state[keys[i]]).Append('\n');
        Directory.CreateDirectory(Path.GetDirectoryName(StatePath) ?? ".");
        File.WriteAllText(StatePath, sb.ToString());
    }

    private static Dictionary<string, string> LoadState(out string note)
    {
        note = "no state file (run Before first)";
        if (!File.Exists(StatePath)) return null;

        var state = new Dictionary<string, string>(StringComparer.Ordinal);
        var lines = File.ReadAllLines(StatePath);
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (string.IsNullOrEmpty(line) || line[0] == '#') continue;
            var equals = line.IndexOf('=');
            if (equals <= 0) continue;
            state[line.Substring(0, equals)] = line.Substring(equals + 1);
        }

        if (!state.ContainsKey("stage") && !state.ContainsKey("sampleWalls")) return null;
        note = state.ContainsKey("target")
            ? "target=" + state["target"] + " wall=" + StateValue(state, "wallPath") + " edge=" +
              StateValue(state, "edge") + " house=" + StateValue(state, "houseId")
            : "sample-walls marker";
        return state;
    }

    // ---------------------------------------------------------------- small helpers

    private static void Header(StringBuilder sb) =>
        sb.AppendLine("time=" + F2(Time.time) + " frame=" + Time.frameCount + " playing=" + Application.isPlaying);

    private static string Finish(StringBuilder sb, string note, bool append)
    {
        if (note != null) sb.AppendLine("RESULT=" + note);
        var text = sb.ToString();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(TextPath) ?? ".");
            if (append) File.AppendAllText(TextPath, text);
            else File.WriteAllText(TextPath, text);
        }
        catch (Exception exception)
        {
            return text + "\nRESULT=could not write " + TextPath + ": " + exception.Message;
        }

        return text;
    }

    private static int Int(Dictionary<string, string> state, string key) =>
        state.TryGetValue(key, out var value) && int.TryParse(value, NumberStyles.Integer, Inv, out var parsed)
            ? parsed
            : -1;

    private static float Float(Dictionary<string, string> state, string key) =>
        state.TryGetValue(key, out var value) && float.TryParse(value, NumberStyles.Float, Inv, out var parsed)
            ? parsed
            : float.NaN;

    private static bool Bool(Dictionary<string, string> state, string key) =>
        state.TryGetValue(key, out var value) && value == "yes";

    private static Vector3 V3(string value)
    {
        var parts = (value ?? string.Empty).Split('|');
        return parts.Length != 3 ? Vector3.zero : new Vector3(Float(parts[0]), Float(parts[1]), Float(parts[2]));
    }

    private static float Float(string value) =>
        float.TryParse(value, NumberStyles.Float, Inv, out var parsed) ? parsed : 0f;

    private static string Join(int[] values) => values == null || values.Length == 0 ? "none" : string.Join(",", values);

    private static bool Contains(int[] values, int edge)
    {
        if (values == null) return false;
        for (var i = 0; i < values.Length; i++) if (values[i] == edge) return true;
        return false;
    }

    private static string YesNo(bool value) => value ? "yes" : "no";

    private static Vector3 Dir(Vector3 from, Vector3 to) => Horizontal(to - from).normalized;

    private static Vector3 Horizontal(Vector3 value)
    {
        value.y = 0f;
        return value.sqrMagnitude < 0.0001f ? Vector3.zero : value.normalized;
    }

    private static float Xz(Vector3 a, Vector3 b) =>
        Mathf.Sqrt((a.x - b.x) * (a.x - b.x) + (a.z - b.z) * (a.z - b.z));

    private static bool XzWithin(Bounds bounds, Vector3 point) =>
        point.x >= bounds.min.x && point.x <= bounds.max.x && point.z >= bounds.min.z && point.z <= bounds.max.z;

    private static float XzToBounds(Bounds bounds, Vector3 point)
    {
        var dx = point.x < bounds.min.x ? bounds.min.x - point.x
            : point.x > bounds.max.x ? point.x - bounds.max.x : 0f;
        var dz = point.z < bounds.min.z ? bounds.min.z - point.z
            : point.z > bounds.max.z ? point.z - bounds.max.z : 0f;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    private static string LayerOf(GameObject go) => go.layer + "(" + LayerMask.LayerToName(go.layer) + ")";

    private static string PathOf(Transform leaf)
    {
        if (leaf == null) return "?";
        var parts = new List<string>(8);
        for (var current = leaf; current != null; current = current.parent) parts.Add(current.name);
        var sb = new StringBuilder(64);
        for (var i = parts.Count - 1; i >= 0; i--)
        {
            if (sb.Length > 0) sb.Append('/');
            sb.Append(parts[i]);
        }

        return sb.ToString();
    }

    private static string Triple(Vector3 v) =>
        v.x.ToString("R", Inv) + "|" + v.y.ToString("R", Inv) + "|" + v.z.ToString("R", Inv);

    private static string V(Vector3 v) => "(" + F2(v.x) + "," + F2(v.y) + "," + F2(v.z) + ")";

    private static string F1(float value) => value.ToString("F1", Inv);

    private static string F2(float value) => value.ToString("F2", Inv);

    private static float HealthOf(IDamageable victim) => victim switch
    {
        StructureHealth structure => structure.CurrentHealth,
        UnitHealth unit => unit.CurrentHealth,
        _ => 0f,
    };
}
#endif
