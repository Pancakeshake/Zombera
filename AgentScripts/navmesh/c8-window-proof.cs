#if UNITY_EDITOR
// c8-window-proof.cs — play-mode window gate proof; Sample and Shoot are one run_script call each.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Zombera.BuildingSystem;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Interiors;
using Zombera.Systems;
using Zombera.World;
using Zombera.World.Building.Navigation;
using Zombera.World.City.Interiors;
public static partial class C8WindowProof
{
    private const float Offset = 3f, Range = 24f, SolidY = 0.9f, WindowY = 1.65f, LowY = 0.6f, HighY = 2.4f;
    private const float NearStop = 2f, Search = 6f, FrameStart = 1.2f, HoleProbe = 0.9f;
    private const float FrameTolerance = 0.01f, BudgetSeconds = 15f;
    private const int Buffer = 64, WallLimit = 25, WindowSides = 8, SolidSides = 8;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly RaycastHit[] Hits = new RaycastHit[Buffer];
    private static readonly PlanEdgeHit[] Plans = new PlanEdgeHit[Buffer];
    private static readonly HouseHandle[] Houses = new HouseHandle[64];
    private static readonly List<BoxCollider> Boxes = new List<BoxCollider>(8);
    private static readonly List<Unit> Players = new List<Unit>(4);
    private static readonly List<WallRec> Walls = new List<WallRec>(64);
    private static readonly List<Transform> LiveChunks = new List<Transform>(64);
    private static string Root => Directory.GetParent(Application.dataPath).FullName;
    private sealed class WallRec
    {
        public HouseIdentity Id; public HouseHandle Handle; public HouseWallEdge Wall; public BreakableWindow Pane;
        public int Edge; public HouseEdgeKind Kind; public BoxCollider Box; public MeshCollider Frame;
        public Vector3 Centre, Normal; public float FloorY; public string Path;
    }
    private struct Facts
    {
        public bool Any, RawBlocker, Found, RuleBlocker, Passed, Near, PassThrough;
        public bool FrameBeforeBlocker, FrameInsideHole, FrameStopsShot;
        public float RawDistance, NextRawDistance, RuleDistance, EdgeFrameDistance, BlockerDistance;
        public string RawClass, RuleClass, NextRawClass, RawHits;
    }
    /// <summary>Read-only geometry proof, bounded by a wall-clock budget (see Phase/Budgeted).</summary>
    public static string Sample()
    {
        var sb = new StringBuilder();
        var clock = Stopwatch.StartNew(); var mark = 0L;
        sb.AppendLine("################ c8 Sample time=" + Time.realtimeSinceStartup.ToString("R", Inv) + " frame=" + Time.frameCount + " scene=" + UnityEngine.SceneManagement.SceneManager.GetActiveScene().name + " budgetMs=" + (int)(BudgetSeconds * 1000f));
        if (!Application.isPlaying) return Done(sb, "sample", "not in play mode", false);
        var player = Player(out var who);
        sb.AppendLine("player=" + V(player) + " (" + who + ") windowY=" + F2(WindowY) + " controls=" + F2(LowY) + "/" + F2(HighY) + " solidY=" + F2(SolidY));
        if (Phase(sb, "player", clock, ref mark)) return Budgeted(sb, clock, "player");
        // One scene-wide wall scan feeds the chunk pick and the proxy live-chunk test. The old probe called
        // FindAll<HouseWallEdge>() once per HouseIdentity inside Proxy; that nested scan is the likely cost
        // read from the code (not measured - this task ran no Unity).
        var sceneWalls = FindAll<HouseWallEdge>();
        BuildLiveChunks(sceneWalls);
        if (Phase(sb, "sceneScan walls=" + sceneWalls.Length + " chunks=" + LiveChunks.Count, clock, ref mark)) return Budgeted(sb, clock, "sceneScan");
        if (!PickChunk(player, out var id, out var handle, out var chunk)) return Done(sb, "sample", "FAIL: no live house chunk within " + F1(Search) + "m", false);
        if (Phase(sb, "pickChunk", clock, ref mark)) return Budgeted(sb, clock, "pickChunk");
        Walls.Clear();
        var walls = Collect(id, handle, chunk);
        sb.AppendLine("chunk=" + V(chunk.position) + " house=" + id.name + " key='" + HouseWallBreachHost.HouseKeyFor(id) + "' walls=" + walls);
        if (Phase(sb, "collect", clock, ref mark)) return Budgeted(sb, clock, "collect");
        var windowSides = 0; var windowPassed = 0; var solidSides = 0; var solidPassed = 0;
        var startRows = 0; var startBefore = 0; var startInsideHole = 0; var startAfterPass = 0;
        var holeRows = 0; var holeBefore = 0; var holeInsideHole = 0;
        WallRec firstWindow = null;
        for (var i = 0; i < Walls.Count; i++)
        {
            var rec = Walls[i];
            if (rec.Kind == HouseEdgeKind.Window && firstWindow == null) firstWindow = rec;
            if (rec.Kind == HouseEdgeKind.Window && windowSides < WindowSides)
                for (var s = 0; s < 2 && windowSides < WindowSides; s++)
                {
                    var sign = s == 0 ? 1f : -1f; var side = s == 0 ? "+" : "-";
                    var f = Cast(rec, sign, WindowY, out var passed);
                    windowSides++; if (f.Passed) windowPassed++;
                    sb.AppendLine("window side=" + side + " edge=" + rec.Edge + " wall='" + rec.Path + "' " + Show(f, passed) + "\nrawHits window edge=" + rec.Edge + " side=" + side + " y=" + F2(WindowY) + " [" + f.RawHits + "]");
                    // 1.20 m is inside the plan band but outside SM_Window's 2.0 m hole, so the frame is hit.
                    var frame = Cast(rec, sign, WindowY, out var framePassed, FrameStart);
                    startRows++; if (frame.FrameBeforeBlocker) startBefore++; if (frame.FrameInsideHole) startInsideHole++;
                    if (s == 0 && frame.Passed && frame.FrameStopsShot) startAfterPass++;
                    sb.AppendLine("frameProbe edge=" + rec.Edge + " side=" + side + " along=" + F2(FrameStart) + " " + Show(frame, framePassed) + "\nrawHits frameProbe edge=" + rec.Edge + " side=" + side + " along=" + F2(FrameStart) + " [" + frame.RawHits + "]");
                    // 0.90 m is inside the hole: the frame mesh must not be hit on this ray at all.
                    var hole = Cast(rec, sign, WindowY, out var holePassed, HoleProbe);
                    holeRows++; if (hole.FrameBeforeBlocker) holeBefore++; if (hole.FrameInsideHole) holeInsideHole++;
                    sb.AppendLine("frameProbe edge=" + rec.Edge + " side=" + side + " along=" + F2(HoleProbe) + " " + Show(hole, holePassed) + "\nrawHits frameProbe edge=" + rec.Edge + " side=" + side + " along=" + F2(HoleProbe) + " [" + hole.RawHits + "]");
                }
            if (rec.Kind == HouseEdgeKind.Solid && solidSides < SolidSides)
                for (var s = 0; s < 2 && solidSides < SolidSides; s++)
                {
                    var f = Cast(rec, s == 0 ? 1f : -1f, SolidY, out var passed);
                    solidSides++; if (f.PassThrough) solidPassed++;
                    sb.AppendLine("solid side=" + (s == 0 ? "+" : "-") + " edge=" + rec.Edge + " wall='" + rec.Path + "' " + Show(f, passed));
                }
            if (clock.Elapsed.TotalSeconds > BudgetSeconds) return Budgeted(sb, clock, "rows");
        }
        if (Phase(sb, "rows windows=" + windowSides + " solids=" + solidSides, clock, ref mark)) return Budgeted(sb, clock, "rows");
        sb.AppendLine("frameSummary along=" + F2(FrameStart) + " rows=" + startRows + " frameBeforeBlocker=" + startBefore + " frameInsideHole=" + startInsideHole + " frameAfterPass(+ only)=" + startAfterPass);
        sb.AppendLine("frameSummary along=" + F2(HoleProbe) + " rows=" + holeRows + " frameBeforeBlocker=" + holeBefore + " frameInsideHole=" + holeInsideHole);
        var controlsStop = true;
        if (firstWindow != null)
        {
            var low = Cast(firstWindow, 1f, LowY, out var lp); var high = Cast(firstWindow, 1f, HighY, out var hp);
            // A control stops when the rule still ends on a hit and no window was passed: at 0.60/2.40 the
            // ray lands on the wall mesh behind the (unpassed) blocker.
            controlsStop = Stops(low) && Stops(high);
            sb.AppendLine("control y=" + F2(LowY) + " " + Show(low, lp) + " expected=stop");
            sb.AppendLine("control y=" + F2(HighY) + " " + Show(high, hp) + " expected=stop");
            sb.AppendLine("controlsStop=" + Yn(controlsStop) + " lowFound=" + Yn(low.Found) + " lowPassed=" + Yn(low.Passed) + " highFound=" + Yn(high.Found) + " highPassed=" + Yn(high.Passed));
        }
        if (Phase(sb, "controls", clock, ref mark)) return Budgeted(sb, clock, "controls");
        var proxyPass = 0; var proxyStop = 0;
        if (Proxy(id.transform.position, clock, out var pw, out var ps))
        {
            if (pw != null)
            {
                var f = Cast(pw, 1f, WindowY, out var p); if (p.IsValid) proxyPass++;
                sb.AppendLine("proxy-window edge=" + pw.Edge + " " + Show(f, p) + " pane=" + (pw.Pane != null ? "live" : "none"));
                sb.AppendLine("rawHits proxy-window edge=" + pw.Edge + " [" + f.RawHits + "]");
            }
            if (ps != null)
            {
                var f = Cast(ps, 1f, SolidY, out var p); if (!f.Found || f.RuleBlocker) proxyStop++;
                sb.AppendLine("proxy-solid edge=" + ps.Edge + " " + Show(f, p) + " expected=stop");
            }
        }
        else sb.AppendLine("proxy=NOT FOUND (no registered proxy with PlanEdges and no live chunk near it)");
        if (Phase(sb, "proxy pass=" + proxyPass + " stop=" + proxyStop, clock, ref mark)) return Budgeted(sb, clock, "proxy");
        MeshBand(sb, firstWindow);
        Phase(sb, "meshBand", clock, ref mark);
        var pass = windowSides == WindowSides && windowPassed == windowSides && solidSides > 0 && solidPassed == 0 && proxyPass > 0 && proxyStop > 0 && controlsStop && holeRows > 0 && holeInsideHole == holeRows;
        return Done(sb, "sample", pass
            ? "PASS: window passed=8/8, solid passThrough=0, proxy window passed, proxy solid stopped, controls stopped, hole probe inside=8/8"
            : "FAIL: windowPassed=" + windowPassed + "/" + windowSides + " solidPassed=" + solidPassed + " proxyPass=" + proxyPass + " proxyStop=" + proxyStop + " controlsStop=" + Yn(controlsStop) + " holeInside=" + holeInsideHole + "/" + holeRows, false);
    }
    /// <summary>One live shot through a window and the post-checks.</summary>
    public static string Shoot()
    {
        var sb = new StringBuilder();
        sb.AppendLine("################ c8 Shoot time=" + Time.realtimeSinceStartup.ToString("R", Inv) + " frame=" + Time.frameCount + " scene=" + UnityEngine.SceneManagement.SceneManager.GetActiveScene().name);
        if (!Application.isPlaying) return Done(sb, "shot", "not in play mode", false);
        var player = Player(out var who);
        sb.AppendLine("player=" + V(player) + " (" + who + ")");
        var walls = FindAll<HouseWallEdge>(); BuildLiveChunks(walls);
        if (!PickChunk(player, out var id, out var handle, out var chunk)) return Done(sb, "shot", "FAIL: no live house chunk", false);
        Walls.Clear(); Collect(id, handle, chunk);
        WallRec target = null;
        for (var i = 0; i < Walls.Count; i++) if (Walls[i].Kind == HouseEdgeKind.Window && Walls[i].Pane != null) { target = Walls[i]; break; }
        if (target == null) return Done(sb, "shot", "FAIL: no live window pane in the player chunk", false);
        var pane = target.Pane; var paneId = pane.GetInstanceID();
        var key = HouseWallBreachHost.HouseKeyFor(id);
        var host = HouseWallBreachHost.Instance;
        var service = StreamingNavMeshTileService.ResolveRuntimeAuthority();
        var before = host != null ? host.GetBreachedEdges(key) : Array.Empty<int>();
        var total = CountEdge(id, target.Edge, out var enabled);
        sb.AppendLine("target edge=" + target.Edge + " paneId=" + paneId + " brokenBefore=" + Yn(pane.IsBroken) + " paneHealth=" + F1(Health(pane)) + " rootHealth=" + F1(RootHealth(pane)) + " edgeColliders=" + enabled + "/" + total + " breachedBefore=" + (before.Length == 0 ? "none" : string.Join(",", before)) + " pendingBefore=" + (service != null ? service.PendingRegionRebakeCount.ToString(Inv) : "n/a"));
        if (pane.IsBroken) return Done(sb, "shot", "FAIL: the selected pane was already broken", false);
        var origin = target.Centre + (target.Normal * Offset) + (Vector3.up * WindowY);
        var dir = -target.Normal;
        var weapon = Weapon(out var weaponNote);
        var fired = weapon != null && weapon.TryFireAt(target.Centre + (Vector3.up * WindowY) - (target.Normal * 0.5f), false);
        sb.AppendLine("gunPath=" + (fired ? "WeaponSystem.TryFireAt" : "product fallback") + " weapon=" + weaponNote + " origin=" + V(origin) + " dir=" + V(dir));
        if (!fired)
        {
            var count = Physics.RaycastNonAlloc(origin, dir, Hits, Range, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            var selected = PlanEdgeHitResolver.Select(Hits, count, Plans, Range, origin, dir, out var passed);
            sb.AppendLine("product select=" + selected + " passedWindow=" + (passed.IsValid ? "yes(edge=" + passed.EdgeIndex + ")" : "none"));
            if (passed.IsValid)
            {
                var found = BreakableWindow.FindForOpening(passed.EdgeIndex, passed.Point);
                if (found != null) found.BreakFromShot(); else sb.AppendLine("product paneLookup=none (the shot still passed)");
            }
            return Done(sb, "shot", "FAIL: fallback, no real gun fired", false);
        }
        var broken = pane.IsBroken; var second = pane.BreakFromShot();
        var totalAfter = CountEdge(id, target.Edge, out var enabledAfter);
        var after = host != null ? host.GetBreachedEdges(key) : Array.Empty<int>();
        var pending = service != null ? service.PendingRegionRebakeCount : -1;
        var inFlight = service != null ? service.InFlightRegionRebakeCount : -1;
        var paneHealth = Health(pane); var rootHealth = RootHealth(pane);
        var alive = pane != null && pane.gameObject.activeInHierarchy;
        var blockerOn = totalAfter == total && enabledAfter == total;
        var noBreach = !Contains(after, target.Edge);
        sb.AppendLine("firstShot broken=" + Yn(broken) + " secondReturn=" + Yn(second) + " brokenAfterSecond=" + Yn(pane.IsBroken) + " paneIdStill=" + (pane.GetInstanceID() == paneId));
        sb.AppendLine("health pane=" + F1(paneHealth) + " root=" + F1(rootHealth) + " rootAlive=" + Yn(alive));
        sb.AppendLine("edgeColliders=" + enabledAfter + "/" + totalAfter + " stillEnabled=" + Yn(blockerOn));
        sb.AppendLine("pending=" + pending + " inFlight=" + inFlight + " breachedAfter=" + (after.Length == 0 ? "none" : string.Join(",", after)) + " windowEdgeInBreachList=" + Yn(!noBreach));
        MeshBand(sb, target);
        var pass = broken && !second && pane.IsBroken && pane.GetInstanceID() == paneId && blockerOn && pending == 0 && noBreach && alive && paneHealth > 0f && rootHealth > 0f;
        return Done(sb, "shot", pass ? "PASS: one shot broke the pane, the second was a no-op, the blocker stayed on, no breach recorded" : "FAIL: see the post-check lines", false);
    }
    private static Facts Cast(WallRec rec, float sign, float y, out PassedWindow passed, float along = 0f)
    {
        var origin = rec.Centre + (rec.Normal * (sign * Offset)) + (Vector3.up * y);
        if (along != 0f) origin += Along(rec.Normal) * along;
        var dir = -rec.Normal * sign;
        var f = new Facts(); var count = Physics.RaycastNonAlloc(origin, dir, Hits, Range, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        passed = default;
        if (count <= 0) { f.PassThrough = true; return f; }
        f.Any = true; f.RawHits = HitList(count);
        var raw = 0;
        for (var i = 1; i < count; i++) if (Hits[i].distance < Hits[raw].distance) raw = i;
        f.RawDistance = Hits[raw].distance; f.RawClass = Cls(Hits[raw].collider); f.RawBlocker = PlanEdgeHitResolver.IsBlocker(Hits[raw].collider);
        f.Near = f.RawDistance < NearStop;
        f.NextRawDistance = f.EdgeFrameDistance = f.BlockerDistance = float.PositiveInfinity;
        for (var i = 0; i < count; i++)
        {
            var collider = Hits[i].collider;
            if (PlanEdgeHitResolver.IsBlocker(collider)) { if (Hits[i].distance < f.BlockerDistance) f.BlockerDistance = Hits[i].distance; }
            else if (IsEdgeFrame(collider, rec.Edge) && Hits[i].distance < f.EdgeFrameDistance) f.EdgeFrameDistance = Hits[i].distance;
            if (Hits[i].distance <= f.RawDistance || Hits[i].distance >= f.NextRawDistance) continue;
            f.NextRawDistance = Hits[i].distance; f.NextRawClass = Cls(collider);
        }
        // A bare < called 2.90 vs 2.90 a frame-first stop on float noise; only a real gap counts.
        f.FrameBeforeBlocker = f.BlockerDistance < float.PositiveInfinity && f.EdgeFrameDistance + FrameTolerance < f.BlockerDistance;
        f.FrameInsideHole = rec.Frame != null && !rec.Frame.Raycast(new Ray(origin, dir), out _, Range);
        var selected = PlanEdgeHitResolver.Select(Hits, count, Plans, Range, origin, dir, out passed);
        if (selected >= 0)
        {
            var hit = Hits[selected];
            f.Found = true; f.RuleDistance = hit.distance; f.RuleClass = Cls(hit.collider); f.RuleBlocker = PlanEdgeHitResolver.IsBlocker(hit.collider);
            f.FrameStopsShot = IsEdgeFrame(hit.collider, rec.Edge);
        }
        f.Passed = passed.IsValid;
        f.PassThrough = rec.Kind == HouseEdgeKind.Window ? f.Passed : f.Found && !f.RuleBlocker && Mathf.Abs(f.RuleDistance - f.RawDistance) > 0.25f;
        return f;
    }
    private static string Show(Facts f, PassedWindow passed) =>
        "raw=" + (f.Any ? "'" + f.RawClass + "' dist=" + F2(f.RawDistance) + " blocker=" + Yn(f.RawBlocker) : "none") + " passedWindow=" + (passed.IsValid ? "yes(edge=" + passed.EdgeIndex + ")" : "none") +
        " next=" + (f.Found ? "'" + f.RuleClass + "' dist=" + F2(f.RuleDistance) + " blocker=" + Yn(f.RuleBlocker) : "none") + " nextRaw=" + (f.NextRawDistance < float.PositiveInfinity ? "'" + f.NextRawClass + "' dist=" + F2(f.NextRawDistance) : "none") +
        " nearStop=" + Yn(f.Near) + " passThrough=" + Yn(f.PassThrough) + " frameBeforeBlocker=" + Yn(f.FrameBeforeBlocker) + " frameInsideHole=" + Yn(f.FrameInsideHole) + " frameStopsShot=" + Yn(f.FrameStopsShot) +
        " (frame=" + Raw(f.EdgeFrameDistance) + " blocker=" + Raw(f.BlockerDistance) + ")";
    private static string Raw(float d) => d < float.PositiveInfinity ? d.ToString("R", Inv) : "none";
    private static string HitList(int count)
    {
        var parts = new string[count];
        for (var i = 0; i < count; i++)
        {
            var c = Hits[i].collider;
            parts[i] = F2(Hits[i].distance) + "='" + Cls(c) + "'" + (c != null ? " name='" + c.name + "'" : "");
        }
        return string.Join(", ", parts);
    }
    private static bool IsEdgeFrame(Collider c, int edge)
    {
        if (c == null || c.name.IndexOf("SM_Window", StringComparison.OrdinalIgnoreCase) < 0) return false;
        var tag = c.GetComponentInParent<HouseWallEdge>();
        return tag != null && tag.EdgeIndex == edge;
    }
    private static bool Stops(Facts f) => f.Found && !f.Passed && !f.RuleBlocker;
    private static Vector3 Along(Vector3 n) { var v = Vector3.Cross(Vector3.up, n); return v.sqrMagnitude > 0.0001f ? v.normalized : Vector3.right; }
    private static bool Phase(StringBuilder sb, string name, Stopwatch clock, ref long mark)
    {
        var now = clock.ElapsedMilliseconds;
        sb.AppendLine("phase " + name + " ms=" + (now - mark) + " totalMs=" + now);
        mark = now;
        return clock.Elapsed.TotalSeconds > BudgetSeconds;
    }
    private static string Budgeted(StringBuilder sb, Stopwatch clock, string phase)
    {
        sb.AppendLine("budgetStop phase=" + phase + " elapsedMs=" + clock.ElapsedMilliseconds + " limitMs=" + (int)(BudgetSeconds * 1000f));
        return Done(sb, "sample", "BUDGET: stopped at " + phase + " after " + clock.ElapsedMilliseconds + "ms", false);
    }
    private static void BuildLiveChunks(HouseWallEdge[] walls)
    {
        LiveChunks.Clear();
        for (var i = 0; i < walls.Length; i++)
        {
            var wall = walls[i]; if (wall == null || !wall.gameObject.activeInHierarchy || wall.EdgeIndex < 0) continue;
            if (!ChunkRoot(wall.transform, out var chunk)) continue;
            var seen = false;
            for (var j = 0; j < LiveChunks.Count; j++) if (LiveChunks[j] == chunk) { seen = true; break; }
            if (!seen) LiveChunks.Add(chunk);
        }
    }
    private static bool PickChunk(Vector3 player, out HouseIdentity id, out HouseHandle handle, out Transform chunk)
    {
        id = null; handle = default; chunk = null; var best = float.MaxValue;
        for (var i = 0; i < LiveChunks.Count; i++)
        {
            var d = Xz(player, LiveChunks[i].position); if (d >= best) continue;
            best = d; chunk = LiveChunks[i];
        }
        return chunk != null && best <= Search && ResolveHouse(chunk.position, out id, out handle);
    }
    private static int Collect(HouseIdentity id, HouseHandle handle, Transform chunk)
    {
        var plan = id.Plan != null ? id.Plan.Plan : null;
        if (plan == null) return 0;
        var walls = chunk.GetComponentsInChildren<HouseWallEdge>(true);
        for (var i = 0; i < walls.Length && Walls.Count < WallLimit; i++)
        {
            var wall = walls[i]; if (wall == null || wall.EdgeIndex < 0) continue;
            var rec = Describe(wall, id, handle, plan); if (rec != null) Walls.Add(rec);
        }
        return Walls.Count;
    }
    private static WallRec Describe(HouseWallEdge wall, HouseIdentity id, HouseHandle handle, HousePlanData plan)
    {
        if (!HouseWallEdges.TryDecode(plan, wall.EdgeIndex, out var vertical, out var line, out var span)) return null;
        var kind = vertical ? plan.GetVEdge(0, line, span) : plan.GetHEdge(0, line, span);
        if (kind != HouseEdgeKind.Window && kind != HouseEdgeKind.Solid) return null;
        if (!EdgeBox(id, wall.EdgeIndex, out var box)) return null;
        var rec = Make(id, handle, wall.EdgeIndex, kind, box, plan, vertical, line, span);
        rec.Wall = wall; rec.Pane = kind == HouseEdgeKind.Window ? BreakableWindow.FindForOpening(rec.Edge, rec.Centre) : null;
        rec.Frame = kind == HouseEdgeKind.Window ? FrameCollider(wall) : null;
        return rec;
    }
    private static MeshCollider FrameCollider(HouseWallEdge wall)
    {
        var colliders = wall.GetComponentsInChildren<MeshCollider>(true);
        for (var i = 0; i < colliders.Length; i++)
            if (colliders[i] != null && colliders[i].name.IndexOf("SM_Window", StringComparison.OrdinalIgnoreCase) >= 0) return colliders[i];
        return null;
    }
    private static WallRec Make(HouseIdentity id, HouseHandle handle, int edge, HouseEdgeKind kind, BoxCollider box, HousePlanData plan, bool vertical, int line, int span)
    {
        var rec = new WallRec { Id = id, Handle = handle, Edge = edge, Kind = kind, Box = box, Path = PathOf(box.transform), FloorY = id.transform.TransformPoint(plan.originLocal).y };
        var world = box.transform.TransformPoint(box.center); rec.Centre = new Vector3(world.x, rec.FloorY, world.z);
        var thin = Mathf.Abs(box.size.x) <= Mathf.Abs(box.size.z) ? Vector3.right : Vector3.forward;
        var n = Horizontal(box.transform.TransformDirection(thin));
        rec.Normal = Vector3.Dot(n, Outward(plan, id, vertical, line, span)) < 0f ? -n : n;
        return rec;
    }
    private static bool Proxy(Vector3 player, Stopwatch clock, out WallRec window, out WallRec solid)
    {
        window = null; solid = null;
        var ids = FindAll<HouseIdentity>();
        var best = float.MaxValue;
        for (var i = 0; i < ids.Length; i++)
        {
            if ((i & 31) == 0 && clock.Elapsed.TotalSeconds > BudgetSeconds) return window != null || solid != null;
            var id = ids[i];
            if (id == null || id.HouseId == 0 || id.Plan == null || id.Plan.Plan == null) continue;
            if (!HouseRegistry.TryGetHouse(id.HouseId, out var handle)) continue;
            if (id.GetComponentsInChildren<HouseWallEdgeBlockers>(true).Length == 0) continue;
            if (LiveChunkNear(id.transform.position)) continue;
            var d = Xz(player, id.transform.position);
            if (d >= best) continue;
            best = d;
            var plan = id.Plan.Plan;
            var we = FindEdge(plan, HouseEdgeKind.Window);
            var se = FindEdge(plan, HouseEdgeKind.Solid);
            window = we >= 0 ? DescribeProxy(id, handle, plan, we) : null;
            solid = se >= 0 ? DescribeProxy(id, handle, plan, se) : null;
        }
        return window != null || solid != null;
    }
    private static WallRec DescribeProxy(HouseIdentity id, HouseHandle handle, HousePlanData plan, int edge)
    {
        if (!HouseWallEdges.TryDecode(plan, edge, out var vertical, out var line, out var span)) return null;
        var kind = vertical ? plan.GetVEdge(0, line, span) : plan.GetHEdge(0, line, span);
        return EdgeBox(id, edge, out var box) ? Make(id, handle, edge, kind, box, plan, vertical, line, span) : null;
    }
    private static int FindEdge(HousePlanData plan, HouseEdgeKind wanted)
    {
        for (var line = 0; line <= plan.width; line++)
        for (var span = 0; span < plan.depth; span++)
            if (plan.GetVEdge(0, line, span) == wanted) { var e = HouseWallEdges.EdgeIndex(plan, true, line, span); if (e >= 0) return e; }
        for (var line = 0; line <= plan.depth; line++)
        for (var span = 0; span < plan.width; span++)
            if (plan.GetHEdge(0, line, span) == wanted) { var e = HouseWallEdges.EdgeIndex(plan, false, line, span); if (e >= 0) return e; }
        return -1;
    }
    private static bool LiveChunkNear(Vector3 pose)
    {
        for (var i = 0; i < LiveChunks.Count; i++) if (Xz(LiveChunks[i].position, pose) <= Search) return true;
        return false;
    }
    private static void MeshBand(StringBuilder sb, WallRec rec)
    {
        if (rec == null) { sb.AppendLine("meshBand=NOT MEASURED (no window)"); return; }
        var pane = rec.Pane != null ? Renderer(rec.Pane.transform, "Window_Modular_Closed") : null; var frame = rec.Wall != null ? Renderer(rec.Wall.transform, "SM_Window") : null;
        var pl = pane != null ? pane.bounds.min.y - rec.FloorY : float.NaN; var ph = pane != null ? pane.bounds.max.y - rec.FloorY : float.NaN; var fl = frame != null ? frame.bounds.min.y - rec.FloorY : float.NaN; var fh = frame != null ? frame.bounds.max.y - rec.FloorY : float.NaN;
        var inside = !float.IsNaN(pl) && pl >= 0.89f && ph <= 2.11f;
        sb.AppendLine("meshBand SM_Window y=[" + F2(fl) + "," + F2(fh) + "] closedPane y=[" + F2(pl) + "," + F2(ph) + "] planBand=[0.90,2.10] paneInsideBand=" + Yn(inside));
    }
    private static Renderer Renderer(Transform root, string token)
    {
        var rs = root.GetComponentsInChildren<Renderer>(true);
        for (var i = 0; i < rs.Length; i++) if (rs[i] != null && rs[i].name.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0) return rs[i];
        return null;
    }
    private static Vector3 Player(out string note)
    {
        var manager = UnitManager.Instance;
        if (manager != null)
        {
            Players.Clear(); var units = manager.GetUnitsByRole(UnitRole.Player, Players);
            if (units != null && units.Count > 0 && units[0] != null) { note = "UnitManager player"; return units[0].transform.position; }
        }
        var cam = Camera.main; note = cam != null ? "Camera.main fallback" : "world origin fallback";
        return cam != null ? cam.transform.position : Vector3.zero;
    }
    private static WeaponSystem Weapon(out string note)
    {
        var systems = FindAll<WeaponSystem>();
        for (var i = 0; i < systems.Length; i++)
        {
            var s = systems[i]; if (s == null || !s.HasFirearmEquipped) continue;
            note = "equipped rounds=" + s.LoadedRounds; return s.LoadedRounds > 0 ? s : null;
        }
        note = "none"; return null;
    }
    private static bool ResolveHouse(Vector3 pose, out HouseIdentity id, out HouseHandle handle)
    {
        id = null; handle = default; var best = float.MaxValue;
        var count = HouseRegistry.FindHousesNear(pose, Search, Houses);
        for (var i = 0; i < count; i++)
        {
            var c = Houses[i]; if (!c.IsValid) continue;
            var d = Xz(pose, c.Instance.Position); if (d >= best) continue;
            best = d; handle = c;
        }
        id = handle.IsValid && handle.Id != 0 && HouseIdentity.TryGetHouse(handle.Id, out var found) ? found : null;
        return id != null;
    }
    private static bool ChunkRoot(Transform wall, out Transform chunk)
    {
        for (var c = wall; c != null; c = c.parent) if (c.parent != null && c.parent.name == "HouseInteriorChunks") { chunk = c; return true; }
        chunk = null; return false;
    }
    private static bool EdgeBox(HouseIdentity id, int edge, out BoxCollider box)
    {
        box = null;
        var blockers = id.GetComponentsInChildren<HouseWallEdgeBlockers>(true);
        for (var b = 0; b < blockers.Length; b++)
        {
            if (blockers[b] == null) continue; Boxes.Clear(); var count = blockers[b].GetColliders(edge, Boxes);
            for (var i = 0; i < count; i++)
            {
                if (Boxes[i] == null) continue;
                if (Boxes[i].enabled) { box = Boxes[i]; return true; }
                if (box == null) box = Boxes[i];
            }
        }
        return box != null;
    }
    private static int CountEdge(HouseIdentity id, int edge, out int enabled)
    {
        enabled = 0; var total = 0;
        if (id == null) return 0;
        var blockers = id.GetComponentsInChildren<HouseWallEdgeBlockers>(true);
        for (var b = 0; b < blockers.Length; b++)
        {
            if (blockers[b] == null) continue; Boxes.Clear();
            var count = blockers[b].GetColliders(edge, Boxes);
            for (var i = 0; i < count; i++) { if (Boxes[i] == null) continue; total++; if (Boxes[i].enabled) enabled++; }
        }
        return total;
    }
    private static Vector3 Outward(HousePlanData plan, HouseIdentity id, bool vertical, int line, int span)
    {
        var neg = vertical ? plan.IsOccupied(0, line - 1, span) : plan.IsOccupied(0, span, line - 1);
        var pos = vertical ? plan.IsOccupied(0, line, span) : plan.IsOccupied(0, span, line);
        var s = neg && !pos ? 1f : -1f;
        return Horizontal(id.transform.TransformDirection(vertical ? new Vector3(s, 0f, 0f) : new Vector3(0f, 0f, s)));
    }
    private static float Health(BreakableWindow p) { var h = p != null ? p.GetComponentInChildren<StructureHealth>(true) : null; return h != null ? h.CurrentHealth : 0f; }
    private static float RootHealth(BreakableWindow p) { var h = p != null ? p.GetComponent<StructureHealth>() : null; return h != null ? h.CurrentHealth : 0f; }
    private static T[] FindAll<T>() where T : Component => UnityEngine.Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None);
    private static string Cls(Collider c)
    {
        if (c == null) return "none";
        var b = c.GetComponent<HouseWallEdgeBlockers>();
        if (b != null && b.TryGetEdge(c, out var e, out var p)) return "planBox(edge=" + e + (p == HouseWallEdges.WholeEdgePart ? "" : ",part=" + p) + ")";
        var tag = c.GetComponentInParent<HouseWallEdge>();
        if (tag != null) return "wall(edge=" + tag.EdgeIndex + ")";
        return c.gameObject.layer == PlanEdgeBlockerRules.NavMeshBlockerLayer ? "layer7-blocker" : "other(layer=" + c.gameObject.layer + ")";
    }
    private static string PathOf(Transform leaf)
    {
        var sb = new StringBuilder(64);
        for (var c = leaf; c != null; c = c.parent) { if (sb.Length > 0) sb.Insert(0, '/'); sb.Insert(0, c.name); }
        return sb.ToString();
    }
    private static Vector3 Horizontal(Vector3 v) { v.y = 0f; return v.sqrMagnitude > 0.0001f ? v.normalized : Vector3.zero; }
    private static bool Contains(int[] values, int value) { for (var i = 0; i < values.Length; i++) if (values[i] == value) return true; return false; }
    private static string Done(StringBuilder sb, string entry, string verdict, bool final)
    {
        sb.AppendLine("RESULT=" + verdict);
        var path = Path.Combine(Root, "artifacts", "navmesh-fix", "c8-window-proof-" + entry + ".txt");
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? Root);
        File.WriteAllText(path, sb.ToString());
        UnityEngine.Debug.Log("[c8-window-proof] " + verdict + " -> " + path);
        return sb.ToString();
    }
    private static float Xz(Vector3 a, Vector3 b) => Mathf.Sqrt((a.x - b.x) * (a.x - b.x) + (a.z - b.z) * (a.z - b.z));
    private static string F1(float v) => float.IsNaN(v) ? "NaN" : v.ToString("0.0", Inv);
    private static string F2(float v) => float.IsNaN(v) ? "NaN" : v.ToString("0.00", Inv);
    private static string V(Vector3 v) => "(" + F2(v.x) + "," + F2(v.y) + "," + F2(v.z) + ")";
    private static string Yn(bool v) => v ? "yes" : "no";
}
#endif
