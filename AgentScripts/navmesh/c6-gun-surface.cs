#if UNITY_EDITOR
// c6-gun-surface.cs — NavMesh c6 slot, PLAY MODE, live code (NOTHING from apply/breach-host.patch).
//
// "after destroying a wall with a gun i cant walk through the empty wall that it blew up". The measured world has
// no proxy swaps at all (proxySwap total=0) and only 29 HouseWallEdge chunk walls, 25 of them carrying a
// same-object StructureHealth. So the only wall a bullet can destroy here is surface 3: a storey-chunk wall from
// HouseInteriorViewService, tagged with HouseWallEdge and its own StructureHealth. This probe targets exactly
// that surface and asks what the bullet meets first, because the proxy's per-edge blocker BoxColliders
// (HouseWallEdgeBlockers, ~32 per house) sit where those walls are.
//
// Play mode, one run_script call per entry, STATICS RESET BETWEEN CALLS, so the target lives in a state file.
//   C6GunSurface.Before -> Shoot40 -> After -> ShootLethal -> After (one frame or more later)
// Output: artifacts/navmesh-fix/c6-gun-surface.txt (Before truncates, the rest append) plus
// c6-gun-surface-state.txt (the exact target and rays, so later calls re-cast them). No scene/asset save.
using System;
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
using Zombera.World.City;
using Zombera.World.City.Interiors;

public static class C6GunSurface
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    private const float RayOffset = 3f, RayLen = 24f, SampleRadius = 2f, HouseSearchRadius = 6f, HitDamage = 40f;
    private const int HitBuffer = 64, HitLogLimit = 10, ExposureCandidates = 6, HouseBuffer = 128;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly HouseHandle[] Houses = new HouseHandle[HouseBuffer];
    private static readonly List<Unit> Players = new List<Unit>(4);
    private static readonly RaycastHit[] RayHits = new RaycastHit[HitBuffer];
    private static readonly List<BoxCollider> EdgeColliders = new List<BoxCollider>(8);
    private static readonly List<Candidate> Candidates = new List<Candidate>(32);

    /// <summary>The one target: a live chunk wall, its plan edge, its house and the exact rays.</summary>
    private sealed class Stored
    {
        public string WallPath, HousePath, HitOutside, HitInside;
        public int EdgeIndex, HouseId, Healths, PlanEnabled, PlanTotal;
        public Vector3 WallCentre, WallSize, WallPivot, HousePos, Outward, Outside, Inside;
    }

    /// <summary>A live HouseWallEdge + same-object StructureHealth whose house resolves in the registry.</summary>
    private sealed class Candidate
    {
        public HouseWallEdge Wall;
        public HouseIdentity Identity;
        public Vector3 Centre, Size, HousePos, Outward;
        public float Dist, HouseDist;
    }

    private static string Root => Directory.GetParent(Application.dataPath).FullName;
    private static string TextPath => Path.Combine(Root, "artifacts", "navmesh-fix", "c6-gun-surface.txt");
    private static string StatePath => Path.Combine(Root, "artifacts", "navmesh-fix", "c6-gun-surface-state.txt");

    // ---------------------------------------------------------------- entries

    /// <summary>Census, plan-edge accounting, then the nearest live chunk wall and both 3 m rays.</summary>
    public static string Before()
    {
        var sb = new StringBuilder();
        sb.AppendLine("################ Before");
        Header(sb);
        if (!Application.isPlaying) return Finish(sb, "not in play mode; nothing cast", false);

        var player = ResolvePlayer(out var playerNote);
        sb.AppendLine("player=" + V(player) + " (" + playerNote + ")");
        Census(sb);
        AppendPlanEdgeGlobal(sb);

        var target = TryPickTarget(player, out var note);
        sb.AppendLine("target pick=" + note);
        if (target == null)
            return Finish(sb, "no live HouseWallEdge with same-object StructureHealth on a registered house", false);

        AppendPlanEdgeHouses(sb, target.Identity);
        var stored = CaptureTarget(sb, target, player);
        SaveState(stored);
        sb.AppendLine("captured=1 edge=" + stored.EdgeIndex + " state=" + StatePath);
        return Finish(sb, null, false);
    }

    /// <summary>40 through the gun's own call, along the stored outside ray; repeats from inside if that misses.</summary>
    public static string Shoot40()
    {
        var sb = new StringBuilder();
        sb.AppendLine("################ Shoot40");
        Header(sb);
        if (!Application.isPlaying) return Finish(sb, "not in play mode; nothing shot", true);

        var stored = LoadState(out var note);
        sb.AppendLine("state=" + note);
        if (stored == null) return Finish(sb, "no target state; run Before first", true);

        TryResolveTargetWall(stored, out var wall);
        sb.AppendLine("targetWall alive=" + (wall != null) + " path=" + stored.WallPath);
        var reached = ShootAt(sb, stored, "outside", stored.Outside, Dir(stored.Outside, stored.WallCentre),
            HitDamage, wall);
        if (!reached)
            ShootAt(sb, stored, "inside", stored.Inside, Dir(stored.Inside, stored.WallCentre), HitDamage, wall);
        return Finish(sb, null, true);
    }

    /// <summary>Current health straight into the target wall's StructureHealth, so the gap state is reached.</summary>
    public static string ShootLethal()
    {
        var sb = new StringBuilder();
        sb.AppendLine("################ ShootLethal");
        Header(sb);
        if (!Application.isPlaying) return Finish(sb, "not in play mode; nothing shot", true);

        var stored = LoadState(out var note);
        sb.AppendLine("state=" + note);
        if (stored == null) return Finish(sb, "no target state; run Before first", true);

        sb.AppendLine("  rayReach outside=" + RayReach(sb, "outside", stored.Outside, stored.WallCentre, stored.WallPath));
        sb.AppendLine("  rayReach inside=" + RayReach(sb, "inside", stored.Inside, stored.WallCentre, stored.WallPath));

        if (!TryResolveTargetWall(stored, out var wall))
        {
            sb.AppendLine("  direct=none (target wall already gone; nothing to kill)");
            return Finish(sb, null, true);
        }

        var health = wall.GetComponent<StructureHealth>();
        if (health == null)
        {
            sb.AppendLine("  direct=none (wall has no StructureHealth)");
            return Finish(sb, null, true);
        }

        var amount = health.CurrentHealth;
        sb.AppendLine("  direct damage to TARGET wall path='" + PathOf(wall.transform) + "' edge=" + stored.EdgeIndex +
                      " healthBefore=" + F1(amount) + " amount=" + F1(amount) + " (this one is direct, not a ray)");
        DamageSystem.ApplyDamage(health, amount, (UnitStats)null, DamageType.Ranged, null);
        sb.AppendLine("  applied=" + F1(amount) + " type=Ranged direct=yes healthAfter=" + F1(health.CurrentHealth) +
                      " destroyed=" + health.IsDestroyed + " (Destroy deferred to end of frame)");
        return Finish(sb, null, true);
    }

    /// <summary>Wall alive or destroyed, the same blocker list, both rays, rebakes and the same NavMesh picture.</summary>
    public static string After()
    {
        var sb = new StringBuilder();
        sb.AppendLine("################ After");
        Header(sb);
        var stored = LoadState(out var note);
        sb.AppendLine("state=" + note);
        if (stored == null) return Finish(sb, "no target state; run Before first", true);

        var service = StreamingNavMeshTileService.ResolveRuntimeAuthority();
        sb.AppendLine("rebake service=" + (service == null
            ? "none"
            : "pending=" + service.PendingRegionRebakeCount + " inFlight=" + service.InFlightRegionRebakeCount));
        AppendAfterTarget(sb, stored);
        return Finish(sb, null, true);
    }

    // ---------------------------------------------------------------- census (kept)

    private static void Census(StringBuilder sb)
    {
        sb.AppendLine("-- census");
        var swaps = FindAll<StreamedCityBuildingProxySwap>();
        int active = 0, withPrefab = 0, swapped = 0, onDamage = 0;
        var distances = new List<float>(8);
        for (var i = 0; i < swaps.Length; i++)
        {
            var swap = swaps[i];
            if (swap == null) continue;
            if (swap.gameObject.activeInHierarchy) active++;
            if (ReadField<GameObject>(swap, "fullBuildingPrefab", null) != null) withPrefab++;
            if (ReadField(swap, "swapOnFirstDamage", false)) onDamage++;
            if (ReadField(swap, "_swapped", false)) swapped++;
            AddDistinct(distances, ReadField(swap, "swapDistanceMeters", 0f));
        }

        distances.Sort();
        sb.AppendLine("proxySwap total=" + swaps.Length + " active=" + active + " fullPrefabSet=" + withPrefab +
                      " fullPrefabMissing=" + (swaps.Length - withPrefab) + " swappedFlag=" + swapped + "/" +
                      swaps.Length + " swapOnFirstDamage=" + onDamage + "/" + swaps.Length + " swapDistances=" +
                      JoinFloats(distances));

        sb.AppendLine("houseIdentity total=" + FindAll<HouseIdentity>().Length + " registered=" + HouseRegistry.HouseCount);

        var edges = FindAll<HouseWallEdge>();
        int withHealth = 0, withDoorOnly = 0;
        for (var i = 0; i < edges.Length; i++)
        {
            if (edges[i] == null) continue;
            if (edges[i].GetComponent<StructureHealth>() != null) withHealth++;
            else if (edges[i].GetComponent<DoorHealth>() != null) withDoorOnly++;
        }

        sb.AppendLine("houseWallEdge total=" + edges.Length + " withStructureHealth=" + withHealth +
                      " withDoorHealthOnly=" + withDoorOnly);

        var blockers = FindAll<HouseWallEdgeBlockers>();
        int total = 0, enabled = 0;
        for (var i = 0; i < blockers.Length; i++) CountPlan(blockers[i], ref total, ref enabled);
        sb.AppendLine("houseWallEdgeBlockers objects=" + blockers.Length + " colliders=" + total + " enabled=" + enabled);

        var healths = FindAll<StructureHealth>();
        int live = 0, dead = 0, onProxy = 0, onHouse = 0;
        for (var i = 0; i < healths.Length; i++)
        {
            var h = healths[i];
            if (h == null) continue;
            if (h.IsDestroyed) dead++;
            else live++;
            if (h.GetComponent<StreamedCityBuildingProxySwap>() != null) onProxy++;
            if (h.GetComponent<HouseIdentity>() != null) onHouse++;
        }

        sb.AppendLine("structureHealth total=" + healths.Length + " live=" + live + " destroyed=" + dead +
                      " onProxyRoot=" + onProxy + " onHouseRoot=" + onHouse);
    }

    // ---------------------------------------------------------------- plan-edge accounting (read-only)

    /// <summary>Why 61% of plan-edge colliders are disabled: split by whether the collider's host is active.</summary>
    private static void AppendPlanEdgeGlobal(StringBuilder sb)
    {
        sb.AppendLine("-- plan-edge collider accounting (read-only)");
        var blockers = FindAll<HouseWallEdgeBlockers>();
        int total = 0, enabled = 0, disabledActive = 0, disabledInactive = 0, enabledInactive = 0;
        for (var i = 0; i < blockers.Length; i++)
        {
            var blocker = blockers[i];
            if (blocker == null) continue;
            for (var c = 0; c < blocker.Count; c++)
            {
                var collider = blocker.GetCollider(c);
                if (collider == null) continue;
                total++;
                var hostActive = collider.gameObject.activeInHierarchy;
                if (collider.enabled)
                {
                    enabled++;
                    if (!hostActive) enabledInactive++;
                    continue;
                }

                if (hostActive) disabledActive++;
                else disabledInactive++;
            }
        }

        var disabled = total - enabled;
        var effective = enabled - enabledInactive;
        sb.AppendLine("planEdge colliders=" + total + " enabled=" + enabled + "(" + Percent(enabled, total) +
                      "%) disabled=" + disabled + "(" + Percent(disabled, total) + "%) effectiveEnabled=" +
                      effective + "(" + Percent(effective, total) + "%) objects=" + blockers.Length);
        sb.AppendLine("planEdge disabled hostActive=" + disabledActive + "(" + Percent(disabledActive, disabled) +
                      "%) hostInactive=" + disabledInactive + "(" + Percent(disabledInactive, disabled) +
                      "%) enabledButHostInactive=" + enabledInactive);
        sb.AppendLine("planEdge census definition: census enabled counts collider.enabled AND host active; this " +
                      "section reports the enabled flag and the host split separately");
    }

    /// <summary>Per-house totals for the target house and the two nearest other registered houses.</summary>
    private static void AppendPlanEdgeHouses(StringBuilder sb, HouseIdentity target)
    {
        AppendHousePlanEdges(sb, "target", target);
        var anchor = target != null ? target.transform.position : Vector3.zero;
        HouseIdentity otherA = null, otherB = null;
        var bestA = float.MaxValue;
        var bestB = float.MaxValue;
        var identities = FindAll<HouseIdentity>();
        for (var i = 0; i < identities.Length; i++)
        {
            var identity = identities[i];
            if (identity == null || identity == target) continue;
            var distance = Xz(anchor, identity.transform.position);
            if (distance < bestA)
            {
                otherB = otherA;
                bestB = bestA;
                otherA = identity;
                bestA = distance;
            }
            else if (distance < bestB)
            {
                otherB = identity;
                bestB = distance;
            }
        }

        AppendHousePlanEdges(sb, "other1", otherA);
        AppendHousePlanEdges(sb, "other2", otherB);
    }

    private static void AppendHousePlanEdges(StringBuilder sb, string tag, HouseIdentity identity)
    {
        if (identity == null)
        {
            sb.AppendLine("planEdge " + tag + "=none");
            return;
        }

        var blockers = identity.GetComponentsInChildren<HouseWallEdgeBlockers>(true);
        var doorEdges = new List<int>(4);
        int total = 0, enabled = 0, doorColliders = 0, doorEnabled = 0;
        for (var b = 0; b < blockers.Length; b++)
        {
            var blocker = blockers[b];
            if (blocker == null) continue;
            for (var c = 0; c < blocker.Count; c++)
            {
                var collider = blocker.GetCollider(c);
                if (collider == null) continue;
                total++;
                if (collider.enabled) enabled++;
                if (!blocker.TryGetPart(c, out var edge, out var part) || part == HouseWallEdges.WholeEdgePart) continue;
                doorColliders++;
                if (collider.enabled) doorEnabled++;
                if (!doorEdges.Contains(edge)) doorEdges.Add(edge);
            }
        }

        sb.AppendLine("planEdge " + tag + " id=" + identity.HouseId + " name=" + identity.name + " total=" + total +
                      " enabled=" + enabled + " disabled=" + (total - enabled) + " doorColliders=" + doorColliders +
                      " doorEnabled=" + doorEnabled + " doorEdges=" + doorEdges.Count +
                      " blockersObjects=" + blockers.Length);
    }

    // ---------------------------------------------------------------- target selection

    /// <summary>
    ///     Nearest live HouseWallEdge with a same-object StructureHealth, preferring (among the first few) a wall
    ///     whose nearest hit from both sides is the wall itself — i.e. open ground on the far side of it.
    /// </summary>
    private static Candidate TryPickTarget(Vector3 player, out string note)
    {
        Candidates.Clear();
        var walls = FindAll<HouseWallEdge>();
        var houseIds = new List<int>(4);
        int live = 0, withHealth = 0;
        for (var i = 0; i < walls.Length; i++)
        {
            var wall = walls[i];
            if (wall == null || !wall.gameObject.activeInHierarchy) continue;
            live++;
            var health = wall.GetComponent<StructureHealth>();
            if (health == null || health.IsDestroyed || wall.EdgeIndex < 0) continue;
            withHealth++;
            if (!TryWallBounds(wall, out var centre, out var size)) continue;
            if (!TryChunkPose(wall.transform, out var chunkPose)) continue;
            if (!TryResolveHouse(chunkPose, out var identity, out var handle, out var ownerDist)) continue;
            var outward = Horizontal(centre - handle.Instance.Position);
            if (outward.sqrMagnitude < 0.0001f) continue;

            Candidates.Add(new Candidate
            {
                Wall = wall, Identity = identity, Centre = centre, Size = size,
                HousePos = handle.Instance.Position, Outward = outward, Dist = Xz(player, centre),
                HouseDist = ownerDist,
            });
            if (!houseIds.Contains(handle.Id)) houseIds.Add(handle.Id);
        }

        if (Candidates.Count == 0)
        {
            note = "none: liveWalls=" + live + " withSameObjectHealth=" + withHealth +
                   " (need a collider-bounded wall whose house is registered)";
            return null;
        }

        SortCandidates();
        note = "candidates=" + Candidates.Count + " houses=" + houseIds.Count + " nearestDistXZ=" +
               F1(Candidates[0].Dist);
        for (var i = 0; i < Candidates.Count && i < ExposureCandidates; i++)
        {
            if (!IsExposed(Candidates[i])) continue;
            note += " exposedRank=" + i;
            return Candidates[i];
        }

        note += " noCandidateExposedBothWaysWithin=" + ExposureCandidates + " nearestUsed";
        return Candidates[0];
    }

    private static void SortCandidates()
    {
        for (var i = 1; i < Candidates.Count; i++)
        {
            var item = Candidates[i];
            var j = i - 1;
            while (j >= 0 && Candidates[j].Dist > item.Dist)
            {
                Candidates[j + 1] = Candidates[j];
                j--;
            }

            Candidates[j + 1] = item;
        }
    }

    /// <summary>True when a 3 m ray from each side reaches the wall's own collider before anything else.</summary>
    private static bool IsExposed(Candidate candidate)
    {
        var outside = candidate.Centre + candidate.Outward * RayOffset;
        var inside = candidate.Centre - candidate.Outward * RayOffset;
        var outsideHit = Physics.Raycast(outside, -candidate.Outward, out var outHit, RayLen,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        var insideHit = Physics.Raycast(inside, candidate.Outward, out var inHit, RayLen,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        return outsideHit && outHit.collider.transform.IsChildOf(candidate.Wall.transform) &&
               insideHit && inHit.collider.transform.IsChildOf(candidate.Wall.transform);
    }

    /// <summary>Union of the wall's own collider bounds; null when the wall has no collider to shoot.</summary>
    private static bool TryWallBounds(HouseWallEdge wall, out Vector3 centre, out Vector3 size)
    {
        centre = wall.transform.position;
        size = Vector3.zero;
        var colliders = wall.GetComponentsInChildren<Collider>(true);
        var has = false;
        var bounds = new Bounds();
        for (var i = 0; i < colliders.Length; i++)
        {
            var collider = colliders[i];
            if (collider == null) continue;
            if (!has)
            {
                bounds = collider.bounds;
                has = true;
            }
            else
            {
                bounds.Encapsulate(collider.bounds);
            }
        }

        if (!has) return false;
        centre = bounds.center;
        size = bounds.size;
        return true;
    }

    /// <summary>
    ///     The chunk instance is instantiated at the owning house's pose, so the ancestor whose world position equals a
    ///     registered house position names the owner even when row houses share the wall.
    /// </summary>
    private static bool TryChunkPose(Transform wall, out Vector3 pose)
    {
        pose = wall.position;
        for (var current = wall; current != null; current = current.parent)
        {
            var count = HouseRegistry.FindHousesNear(current.position, 0.5f, Houses);
            for (var i = 0; i < count; i++)
            {
                var candidate = Houses[i];
                if (!candidate.IsValid) continue;
                if (Xz(candidate.Instance.Position, current.position) > 0.25f) continue;
                pose = current.position;
                return true;
            }
        }

        return false;
    }

    private static bool TryResolveHouse(
        Vector3 chunkPose, out HouseIdentity identity, out HouseHandle handle, out float ownerDistXZ)
    {
        identity = null;
        handle = default;
        ownerDistXZ = float.MaxValue;
        var count = HouseRegistry.FindHousesNear(chunkPose, HouseSearchRadius, Houses);
        for (var i = 0; i < count; i++)
        {
            var candidate = Houses[i];
            if (!candidate.IsValid) continue;
            var distance = Xz(chunkPose, candidate.Instance.Position);
            if (distance >= ownerDistXZ) continue;
            ownerDistXZ = distance;
            handle = candidate;
        }

        if (!handle.IsValid) return false;
        identity = HouseIdentityOf(handle);
        return identity != null;
    }

    // ---------------------------------------------------------------- before: capture the target

    private static Stored CaptureTarget(StringBuilder sb, Candidate candidate, Vector3 player)
    {
        var identity = candidate.Identity;
        var stored = new Stored
        {
            EdgeIndex = candidate.Wall.EdgeIndex,
            WallPath = PathOf(candidate.Wall.transform),
            WallCentre = candidate.Centre,
            WallSize = candidate.Size,
            WallPivot = candidate.Wall.transform.position,
            HouseId = identity.HouseId,
            HousePath = PathOf(identity.transform),
            HousePos = candidate.HousePos,
            Outward = candidate.Outward,
            Outside = candidate.Centre + candidate.Outward * RayOffset,
            Inside = candidate.Centre - candidate.Outward * RayOffset,
            Healths = CountHealth(identity.gameObject),
        };
        CountPlan(identity.gameObject, out stored.PlanTotal, out stored.PlanEnabled);

        sb.AppendLine("---- target wall path='" + stored.WallPath + "' edge=" + stored.EdgeIndex + " centre=" +
                      V(stored.WallCentre) + " bounds=c" + V(stored.WallCentre) + " s" + V(stored.WallSize) +
                      " distPlayerXZ=" + F1(candidate.Dist) + " outward=" + V(stored.Outward) +
                      " houseDistXZ=" + F1(candidate.HouseDist));
        sb.AppendLine("  house id=" + stored.HouseId + " name=" + identity.name + " pos=" + V(stored.HousePos) +
                      " path='" + stored.HousePath + "' plan=" + ArchetypeKey(identity) + " storeys=" +
                      StoreysOf(identity));
        sb.AppendLine("  house healths=" + stored.Healths + " planEdges=" + stored.PlanEnabled + "/" +
                      stored.PlanTotal + " player=" + V(player));
        AppendRootFacts(sb, "  ", identity);
        AppendBlockers(sb, "  ", identity, stored.EdgeIndex, "blockers");

        stored.HitOutside = AppendRay(sb, "ray OUTSIDE", stored.Outside, Dir(stored.Outside, stored.WallCentre),
            stored.WallPath);
        stored.HitInside = AppendRay(sb, "ray INSIDE", stored.Inside, Dir(stored.Inside, stored.WallCentre),
            stored.WallPath);
        AppendNav(sb, "before", stored);
        return stored;
    }

    /// <summary>Every plan-edge collider of the target edge, with the exact state that decides whether it blocks.</summary>
    private static int AppendBlockers(
        StringBuilder sb, string indent, HouseIdentity identity, int edgeIndex, string tag)
    {
        if (identity == null)
        {
            sb.AppendLine(indent + tag + "=none (house identity missing)");
            return 0;
        }

        var blockers = identity.GetComponentsInChildren<HouseWallEdgeBlockers>(true);
        if (blockers.Length == 0)
        {
            sb.AppendLine(indent + tag + "=none (house has no HouseWallEdgeBlockers; no plan-edge boxes)");
            return 0;
        }

        var enabledForEdge = 0;
        var effectiveForEdge = 0;
        var totalForEdge = 0;
        for (var b = 0; b < blockers.Length; b++)
        {
            var blocker = blockers[b];
            if (blocker == null) continue;
            EdgeColliders.Clear();
            blocker.GetColliders(edgeIndex, EdgeColliders);
            sb.AppendLine(indent + tag + " object='" + PathOf(blocker.transform) + "' count=" + blocker.Count +
                          " hostActive=" + blocker.gameObject.activeInHierarchy + " compEnabled=" +
                          blocker.enabled + " layer=" + LayerOf(blocker.gameObject) + " edgeColliders=" +
                          EdgeColliders.Count);
            for (var c = 0; c < EdgeColliders.Count; c++)
            {
                var collider = EdgeColliders[c];
                if (collider == null) continue;
                totalForEdge++;
                if (collider.enabled) enabledForEdge++;
                if (collider.enabled && collider.gameObject.activeInHierarchy) effectiveForEdge++;
                sb.AppendLine(indent + "  blocker[" + c + "] path='" + PathOf(collider.transform) + "' enabled=" +
                              collider.enabled + " hostActive=" + collider.gameObject.activeInHierarchy +
                              " layer=" + LayerOf(collider.gameObject) + " bounds=c" +
                              V(collider.bounds.center) + " s" + V(collider.bounds.size));
            }
        }

        sb.AppendLine(indent + tag + " edge=" + edgeIndex + " colliders=" + totalForEdge + " enabled=" +
                      enabledForEdge + " effectivelyEnabled=" + effectiveForEdge);
        return effectiveForEdge;
    }

    private static void AppendRootFacts(StringBuilder sb, string indent, HouseIdentity identity)
    {
        if (identity == null)
        {
            sb.AppendLine(indent + "houseRoot=none");
            return;
        }

        var root = identity.gameObject;
        var obstacle = root.GetComponent<NavMeshObstacle>();
        var swap = root.GetComponent<StreamedCityBuildingProxySwap>();
        sb.AppendLine(indent + "houseRoot name=" + root.name + " proxy=" + (swap != null ? "yes" : "no") +
                      " obstacle=" + (obstacle != null
                          ? "yes carving=" + obstacle.carving + " size=" + V(obstacle.size) + " enabled=" +
                            obstacle.enabled
                          : "no") + " rootHealth=" + (root.GetComponent<StructureHealth>() != null ? "yes" : "none"));
    }

    // ---------------------------------------------------------------- rays

    /// <summary>
    ///     One ray with the gun's exact settings (DefaultRaycastLayers, triggers ignored, nearest non-self first):
    ///     the ordered hits, and the IDamageable the nearest hit resolves to. Returns the nearest collider path.
    /// </summary>
    private static string AppendRay(StringBuilder sb, string tag, Vector3 origin, Vector3 dir, string wallPath)
    {
        var count = Physics.RaycastNonAlloc(origin, dir, RayHits, RayLen, Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);
        SortHits(count);
        sb.AppendLine(tag + " origin=" + V(origin) + " dir=" + V(dir) + " len=" + F1(RayLen) + " hits=" + count);
        if (count == 0) return null;

        string nearestPath = null;
        IDamageable nearest = null;
        for (var i = 0; i < count && i < HitLogLimit; i++)
        {
            var hit = RayHits[i];
            var victim = hit.collider.GetComponentInParent<IDamageable>();
            var victimComponent = victim as Component;
            sb.AppendLine("  " + tag + "[" + i + "] dist=" + F2(hit.distance) + " collider='" +
                          PathOf(hit.collider.transform) + "' layer=" + LayerOf(hit.collider.gameObject) +
                          " enabled=" + hit.collider.enabled + " trigger=" + hit.collider.isTrigger +
                          " goActive=" + hit.collider.gameObject.activeInHierarchy + " absorb=" +
                          (victimComponent == null
                              ? "none"
                              : victim.GetType().Name + "@" + PathOf(victimComponent.transform)) +
                          " isTargetWall=" + IsUnder(hit.collider.transform, wallPath) +
                          (i == 0 ? " NEAREST" : ""));
            if (i != 0) continue;
            nearest = victim;
            nearestPath = PathOf(hit.collider.transform);
        }

        if (count > HitLogLimit) sb.AppendLine("  " + tag + " ... +" + (count - HitLogLimit) + " further hits");
        var nearestComponent = nearest as Component;
        sb.AppendLine(tag + " nearestCollider='" + nearestPath + "' nearestIDamageable=" +
                      (nearest == null
                          ? "none"
                          : ClassifySurface(nearestComponent != null ? nearestComponent.gameObject : null) +
                            " path=" + PathOf(nearestComponent != null ? nearestComponent.transform : null) +
                            " health=" + F1(HealthOf(nearest))));
        return nearestPath;
    }

    private static void SortHits(int count)
    {
        for (var i = 1; i < count; i++)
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

    private static bool IsUnder(Transform leaf, string wallPath)
    {
        if (string.IsNullOrEmpty(wallPath)) return false;
        var path = PathOf(leaf);
        return path == wallPath || path.StartsWith(wallPath + "/", StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------- navigation at the wall

    private static NavMeshPathStatus AppendNav(StringBuilder sb, string tag, Stored stored)
    {
        var service = StreamingNavMeshTileService.ResolveRuntimeAuthority();
        var agentTypeId = service != null ? service.PrimaryAgentTypeId : 0;
        var filter = new NavMeshQueryFilter { areaMask = NavMesh.AllAreas, agentTypeID = agentTypeId };
        var wallFound = NavMesh.SamplePosition(stored.WallCentre, out var wallSample, 1f, filter);
        sb.AppendLine(tag + " nav agentType=" + agentTypeId + " sampleWall found=" + wallFound + " point=" +
                      V(wallSample.position) + " (r=1)");

        var insideFound = NavMesh.SamplePosition(stored.Inside, out var insideSample, SampleRadius, filter);
        var outsideFound = NavMesh.SamplePosition(stored.Outside, out var outsideSample, SampleRadius, filter);
        var from = insideFound ? insideSample.position : stored.Inside;
        var to = outsideFound ? outsideSample.position : stored.Outside;

        var path = new NavMeshPath();
        var calculated = NavMesh.CalculatePath(from, to, filter, path);
        var corners = path.corners;
        var end = corners.Length > 0 ? corners[corners.Length - 1] : Vector3.zero;
        sb.AppendLine(tag + " nav sampleInside found=" + insideFound + " snapDist=" +
                      F1(Vector3.Distance(stored.Inside, from)) + " point=" + V(from) + " (r=2)");
        sb.AppendLine(tag + " nav sampleOutside found=" + outsideFound + " snapDist=" +
                      F1(Vector3.Distance(stored.Outside, to)) + " point=" + V(to) + " (r=2)");
        sb.AppendLine(tag + " nav path calc=" + calculated + " status=" + path.status + " length=" +
                      F2(PathLength(path)) + " corners=" + corners.Length + " end=" + V(end) + " " +
                      JoinCorners(path) + " straight=" + F1(Vector3.Distance(from, to)));
        return path.status;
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
        var corners = path.corners;
        var sb = new StringBuilder(96);
        for (var i = 0; i < corners.Length && i < 10; i++) sb.Append(V(corners[i])).Append(' ');
        if (corners.Length > 10) sb.Append("...");
        return sb.ToString();
    }

    // ---------------------------------------------------------------- shooting

    /// <summary>One gun ray, then 40 through the gun's own call to whatever it resolves to.</summary>
    private static bool ShootAt(
        StringBuilder sb, Stored stored, string side, Vector3 origin, Vector3 dir, float damage, HouseWallEdge wall)
    {
        sb.AppendLine("-- shoot " + side + " origin=" + V(origin) + " dir=" + V(dir) + " amount=" + F1(damage));
        if (!Physics.Raycast(origin, dir, out var hit, RayLen, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore))
        {
            sb.AppendLine("  hit=none (ray missed) damage=skipped reachedTargetWall=False");
            return false;
        }

        var victim = hit.collider.GetComponentInParent<IDamageable>();
        var victimComponent = victim as Component;
        var targetHealth = wall != null ? wall.GetComponent<StructureHealth>() : null;
        var reached = victim != null
            ? ReferenceEquals(victim, targetHealth)
            : wall != null && hit.collider.transform.IsChildOf(wall.transform);
        sb.AppendLine("  hit='" + PathOf(hit.collider.transform) + "' layer=" + LayerOf(hit.collider.gameObject) +
                      " dist=" + F2(hit.distance) + " surface=" +
                      ClassifySurface(victimComponent != null ? victimComponent.gameObject : null) +
                      " reachedTargetWall=" + reached + " absorbsTargetWallHealth=" +
                      (targetHealth != null && victimComponent != null && targetHealth.gameObject == victimComponent.gameObject));
        if (victim == null)
        {
            sb.AppendLine("  damage=skipped (nearest hit has no IDamageable)");
            return reached;
        }

        if (victim.IsDead)
        {
            sb.AppendLine("  damage=skipped (victim already dead)");
            return reached;
        }

        var before = HealthOf(victim);
        DamageSystem.ApplyDamage(victim, damage, (UnitStats)null, DamageType.Ranged, null);
        sb.AppendLine("  applied=" + F1(damage) + " type=Ranged victim=" + victim.GetType().Name + "@" +
                      PathOf(victimComponent != null ? victimComponent.transform : null) + " healthBefore=" + F1(before) +
                      " healthAfter=" + F1(HealthOf(victim)) + " dead=" + victim.IsDead +
                      " (Destroy deferred to end of frame)");
        return reached;
    }

    /// <summary>Does the stored ray reach the target wall itself (its collider, not a blocker/proxy shell)?</summary>
    private static bool RayReach(
        StringBuilder sb, string side, Vector3 origin, Vector3 wallCentre, string wallPath)
    {
        var dir = Dir(origin, wallCentre);
        if (!Physics.Raycast(origin, dir, out var hit, RayLen, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore))
        {
            sb.AppendLine("  reach " + side + " hit=none reachedTargetWall=False");
            return false;
        }

        var reached = IsUnder(hit.collider.transform, wallPath);
        var victim = hit.collider.GetComponentInParent<IDamageable>();
        var victimComponent = victim as Component;
        sb.AppendLine("  reach " + side + " nearest='" + PathOf(hit.collider.transform) + "' layer=" +
                      LayerOf(hit.collider.gameObject) + " absorb=" + (victimComponent == null
                          ? "none"
                          : victim.GetType().Name + "@" + PathOf(victimComponent.transform)) +
                      " reachedTargetWall=" + reached);
        return reached;
    }

    // ---------------------------------------------------------------- after: wall, blockers, rays, nav

    private static void AppendAfterTarget(StringBuilder sb, Stored stored)
    {
        sb.AppendLine("-- target wall path='" + stored.WallPath + "' edge=" + stored.EdgeIndex + " beforeCentre=" +
                      V(stored.WallCentre) + " beforeBounds=c" + V(stored.WallCentre) + " s" + V(stored.WallSize) +
                      " houseId=" + stored.HouseId + " beforeHealths=" + stored.Healths + " beforePlanEdges=" +
                      stored.PlanEnabled + "/" + stored.PlanTotal + " beforeHits=outside:" + Text(stored.HitOutside) +
                      " inside:" + Text(stored.HitInside));

        var wall = TryResolveTargetWall(stored, out var found) ? found : null;
        var health = wall != null ? wall.GetComponent<StructureHealth>() : null;
        var active = wall != null && wall.gameObject.activeInHierarchy;
        sb.AppendLine("  wall found=" + (wall != null) + " active=" + active + (health != null
            ? " health=" + F1(health.CurrentHealth) + "/" + F1(health.MaxHealth) + " destroyed=" + health.IsDestroyed
            : " health=none (wall GameObject is gone)"));
        if (wall == null) sb.AppendLine("  wall object gone (destroyed by lethal damage)");
        else if (!active) sb.AppendLine("  wall object inactive (chunk pooled/released, NOT destroyed)");

        HouseIdentity.TryGetHouse(stored.HouseId, out var identity);
        sb.AppendLine("  house found=" + (identity != null) + " id=" + stored.HouseId + " path='" +
                      stored.HousePath + "' pos=" + V(stored.HousePos));
        AppendRootFacts(sb, "  ", identity);
        var enabled = AppendBlockers(sb, "  ", identity, stored.EdgeIndex, "blockers");

        AppendRay(sb, "ray OUTSIDE", stored.Outside, Dir(stored.Outside, stored.WallCentre), stored.WallPath);
        AppendRay(sb, "ray INSIDE", stored.Inside, Dir(stored.Inside, stored.WallCentre), stored.WallPath);
        var status = AppendNav(sb, "after", stored);

        var bug = wall == null && enabled > 0 && status != NavMeshPathStatus.PathComplete;
        sb.AppendLine("  verdict wallFound=" + (wall != null) + " edgeBlockersEnabled=" + enabled + " pathStatus=" +
                      status + " => openGapWithEnabledBlockersAndNoPath=" + (bug ? "YES (reported bug shape)" : "no"));
    }

    private static bool TryResolveTargetWall(Stored stored, out HouseWallEdge wall)
    {
        wall = null;
        HouseWallEdge inactive = null;
        var walls = FindAll<HouseWallEdge>();
        for (var i = 0; i < walls.Length; i++)
        {
            var candidate = walls[i];
            if (candidate == null || candidate.EdgeIndex != stored.EdgeIndex) continue;
            if (PathOf(candidate.transform) != stored.WallPath) continue;
            if (Xz(candidate.transform.position, stored.WallPivot) > 2f) continue;
            if (candidate.gameObject.activeInHierarchy)
            {
                wall = candidate;
                return true;
            }

            if (inactive == null) inactive = candidate;
        }

        wall = inactive;
        return wall != null;
    }

    // ---------------------------------------------------------------- state

    private static void SaveState(Stored stored)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# c6-gun-surface state v2: label, edge, wallCentre(3), wallSize(3), wallPivot(3), houseId, " +
                      "housePos(3), outward(3), outside(3), inside(3), healths, planEnabled, planTotal, housePath, " +
                      "wallPath, hitOutside, hitInside");
        sb.Append("TARGET").Append('\t').Append(stored.EdgeIndex).Append('\t')
            .Append(Triple(stored.WallCentre)).Append('\t')
            .Append(Triple(stored.WallSize)).Append('\t')
            .Append(Triple(stored.WallPivot)).Append('\t')
            .Append(stored.HouseId).Append('\t')
            .Append(Triple(stored.HousePos)).Append('\t')
            .Append(Triple(stored.Outward)).Append('\t')
            .Append(Triple(stored.Outside)).Append('\t')
            .Append(Triple(stored.Inside)).Append('\t')
            .Append(stored.Healths).Append('\t')
            .Append(stored.PlanEnabled).Append('\t')
            .Append(stored.PlanTotal).Append('\t')
            .Append(stored.HousePath).Append('\t')
            .Append(stored.WallPath).Append('\t')
            .Append(stored.HitOutside).Append('\t')
            .Append(stored.HitInside).AppendLine();
        Directory.CreateDirectory(Path.GetDirectoryName(StatePath));
        File.WriteAllText(StatePath, sb.ToString());
    }

    private static Stored LoadState(out string note)
    {
        if (!File.Exists(StatePath))
        {
            note = "no state file (run Before first)";
            return null;
        }

        var lines = File.ReadAllLines(StatePath);
        for (var i = 0; i < lines.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i]) || lines[i][0] == '#') continue;
            if (TryParseState(lines[i].Split('\t'), out var stored))
            {
                note = "target edge=" + stored.EdgeIndex + " house=" + stored.HouseId;
                return stored;
            }

            note = "malformed state line " + (i + 1);
            return null;
        }

        note = "state file holds no target";
        return null;
    }

    private static bool TryParseState(string[] parts, out Stored stored)
    {
        stored = null;
        if (parts.Length < 31) return false;
        if (!int.TryParse(parts[1], NumberStyles.Integer, Inv, out var edge)) return false;
        if (!TryVec(parts, 2, out var centre) || !TryVec(parts, 5, out var size)) return false;
        if (!TryVec(parts, 8, out var pivot)) return false;
        if (!int.TryParse(parts[11], NumberStyles.Integer, Inv, out var houseId)) return false;
        if (!TryVec(parts, 12, out var housePos) || !TryVec(parts, 15, out var outward)) return false;
        if (!TryVec(parts, 18, out var outside) || !TryVec(parts, 21, out var inside)) return false;
        if (!int.TryParse(parts[24], NumberStyles.Integer, Inv, out var healths)) return false;
        if (!int.TryParse(parts[25], NumberStyles.Integer, Inv, out var planEnabled)) return false;
        if (!int.TryParse(parts[26], NumberStyles.Integer, Inv, out var planTotal)) return false;
        stored = new Stored
        {
            EdgeIndex = edge, WallCentre = centre, WallSize = size, WallPivot = pivot, HouseId = houseId,
            HousePos = housePos, Outward = outward, Outside = outside, Inside = inside, Healths = healths,
            PlanEnabled = planEnabled, PlanTotal = planTotal, HousePath = parts[27], WallPath = parts[28],
            HitOutside = NullText(parts[29]), HitInside = NullText(parts[30]),
        };
        return true;
    }

    private static bool TryVec(string[] parts, int index, out Vector3 value)
    {
        value = Vector3.zero;
        if (parts.Length < index + 3 || !float.TryParse(parts[index], NumberStyles.Float, Inv, out var x) ||
            !float.TryParse(parts[index + 1], NumberStyles.Float, Inv, out var y) ||
            !float.TryParse(parts[index + 2], NumberStyles.Float, Inv, out var z)) return false;
        value = new Vector3(x, y, z);
        return true;
    }

    private static string NullText(string value) => string.IsNullOrEmpty(value) ? "none" : value;

    private static string Text(string value) => string.IsNullOrEmpty(value) ? "none" : "'" + value + "'";

    // ---------------------------------------------------------------- small helpers

    private static void Header(StringBuilder sb) =>
        sb.AppendLine("time=" + F2(Time.time) + " frame=" + Time.frameCount + " playing=" + Application.isPlaying);

    private static string Finish(StringBuilder sb, string note, bool append)
    {
        if (note != null) sb.AppendLine("RESULT=" + note);
        Emit(sb, append);
        return sb.ToString();
    }

    private static void CountPlan(HouseWallEdgeBlockers blocker, ref int total, ref int enabled)
    {
        if (blocker == null) return;
        for (var i = 0; i < blocker.Count; i++)
        {
            total++;
            var collider = blocker.GetCollider(i);
            if (collider != null && collider.enabled && collider.gameObject.activeInHierarchy) enabled++;
        }
    }

    private static void CountPlan(GameObject root, out int total, out int enabled)
    {
        total = 0;
        enabled = 0;
        if (root == null) return;
        var blockers = root.GetComponentsInChildren<HouseWallEdgeBlockers>(true);
        for (var i = 0; i < blockers.Length; i++) CountPlan(blockers[i], ref total, ref enabled);
    }

    private static int CountHealth(GameObject root) =>
        root != null ? root.GetComponentsInChildren<StructureHealth>(true).Length : 0;

    private static string ClassifySurface(GameObject victimRoot)
    {
        if (victimRoot == null) return "none";
        if (victimRoot.GetComponent<HouseWallEdge>() != null) return "chunk-wall(HouseWallEdge)";
        if (victimRoot.GetComponent<StreamedCityBuildingProxySwap>() != null) return "proxy-root";
        if (victimRoot.GetComponent<HouseIdentity>() != null) return "full-building-root";
        return victimRoot.GetComponent<StructureHealth>() != null ? "structure-root(other)" : "other";
    }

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

    private static HouseIdentity HouseIdentityOf(HouseHandle handle) =>
        handle.Id != 0 && HouseIdentity.TryGetHouse(handle.Id, out var identity) ? identity : null;

    private static T[] FindAll<T>() where T : Component =>
        UnityEngine.Object.FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None);

    private static T ReadField<T>(object target, string name, T fallback)
    {
        var field = target != null ? target.GetType().GetField(name, Any) : null;
        if (field == null) return fallback;
        var value = field.GetValue(target);
        return value is T typed ? typed : fallback;
    }

    private static float HealthOf(IDamageable victim) => victim switch
    {
        StructureHealth structure => structure.CurrentHealth,
        UnitHealth unit => unit.CurrentHealth,
        _ => 0f,
    };

    private static string ArchetypeKey(HouseIdentity identity) =>
        identity == null ? "?" : identity.Plan != null && !string.IsNullOrEmpty(identity.Plan.ArchetypeKey)
            ? identity.Plan.ArchetypeKey
            : identity.gameObject.name;

    private static int StoreysOf(HouseIdentity identity)
    {
        var planAsset = identity != null ? identity.Plan : null;
        var plan = planAsset != null ? planAsset.Plan : null;
        return plan != null ? plan.storeyCount : 0;
    }

    private static Vector3 Dir(Vector3 from, Vector3 to)
    {
        var dir = to - from;
        return dir.sqrMagnitude < 0.0001f ? Vector3.forward : dir.normalized;
    }

    private static Vector3 Horizontal(Vector3 value)
    {
        value.y = 0f;
        return value.normalized;
    }

    private static float Xz(Vector3 a, Vector3 b)
    {
        var dx = a.x - b.x;
        var dz = a.z - b.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    private static string LayerOf(GameObject go) =>
        go.layer + "(" + LayerMask.LayerToName(go.layer) + ")";

    private static string PathOf(Transform leaf)
    {
        if (leaf == null) return "?";
        var parts = new List<string>(8);
        for (Transform current = leaf; current != null; current = current.parent) parts.Add(current.name);
        var sb = new StringBuilder(64);
        for (var i = parts.Count - 1; i >= 0; i--)
        {
            if (sb.Length > 0) sb.Append('/');
            sb.Append(parts[i]);
        }

        return sb.ToString();
    }

    private static void AddDistinct(List<float> values, float value)
    {
        for (var i = 0; i < values.Count; i++)
            if (Mathf.Abs(values[i] - value) < 0.001f) return;
        values.Add(value);
    }

    private static string JoinFloats(List<float> values)
    {
        if (values == null || values.Count == 0) return "none";
        var sb = new StringBuilder(48);
        for (var i = 0; i < values.Count; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(F1(values[i]));
        }

        return sb.ToString();
    }

    private static void Emit(StringBuilder sb, bool append)
    {
        var directory = Path.GetDirectoryName(TextPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        if (append) File.AppendAllText(TextPath, sb.ToString());
        else File.WriteAllText(TextPath, sb.ToString());
    }

    private static string Triple(Vector3 v) =>
        v.x.ToString("R", Inv) + "\t" + v.y.ToString("R", Inv) + "\t" + v.z.ToString("R", Inv);

    private static string V(Vector3 v) => "(" + F2(v.x) + "," + F2(v.y) + "," + F2(v.z) + ")";

    private static string Percent(int part, int total) => total > 0 ? F1(part * 100f / total) : "0.0";

    private static string F1(float value) => value.ToString("F1", Inv);

    private static string F2(float value) => value.ToString("F2", Inv);
}
#endif
