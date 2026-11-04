#if UNITY_EDITOR
// LandscapingL3Probe.NavMesh.cs
// The optional sixth measurement. The region-rebake API is resolved by its REAL signature on
// Zombera.World.StreamingNavMeshTileService (assembly Zombera.World):
//   int RequestRegionRebake(Bounds, NavMeshRegionReason)  +  event Action<NavMeshRegionResult> RegionRebakeCompleted
//
// API presence and SERVICE presence are separate facts: the type/signature check is compile-time truth,
// while a runtime instance only exists in a live world session. That is what lets the report say
// "skipped (API absent)" (never true in this tree) versus "not reached (no service instance; step not run)"
// (the r2 slot) versus "pending"/"complete". If no authority is in the scene the block never hard-fails.
//
// The forwarder keeps its OWN facts reference and guards a missing one, because the handler emits a region
// rebake the moment a dig crosses into its second pass - long before NavMeshBegin runs. Dereferencing the
// probe's static field there was the r2 NullReferenceException.

using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Landscaping;
using Zombera.NavMeshRegions;
using Zombera.World;

namespace Zombera.Editor.Landscaping
{
    public static partial class LandscapingL3Probe
    {
        private sealed class NavMeshFacts
        {
            public bool apiPresent;
            public bool servicePresent;
            public string serviceType;
            public string serviceAssembly;
            public string apiSignature;
            public string eventSignature;
            public int digRebakeRequests;
            public bool requested;
            public int requestId = -1;
            public bool rebakeCompleted;
            public double requestAtMs;
            public double completedAtMs;
            public float latencyMs;
            public bool sampleComplete;
            public float sampleHeight;
            public float terrainHeight;
            public float sampleDeltaM;
            public string pathStatus;
            public string status;
            public bool done;
            public double deadlineMs;
        }

        private const string RegionRebakeStatusNotReached = "not reached (service instance absent; step not run)";

        private sealed class NavRegionForwarder : INavRegionPort
        {
            private StreamingNavMeshTileService _service;
            private NavMeshFacts _facts;
            private bool _subscribed;

            public int Requests { get; private set; }

            public void ProbeApi()
            {
                _facts = CreateFacts();
                _navFacts = _facts;
                _service = StreamingNavMeshTileService.ResolveRuntimeAuthority();
                _facts.servicePresent = _service != null;
                _facts.status = _facts.apiPresent
                    ? (_service != null ? "not reached (step not run)" : RegionRebakeStatusNotReached)
                    : "skipped (API absent)";
                if (_service == null)
                    return;

                _service.RegionRebakeCompleted += NoteRegionRebakeCompleted;
                _subscribed = true;
            }

            public void RequestRegionRebake(WorldAabb bounds)
            {
                Requests++;
                if (_facts == null)
                {
                    // A dig can cross into its second pass before ProbeApi has run. Never dereference a
                    // missing facts object: name the guard and drop this request only.
                    NoteGuard("nav-facts-null");
                    return;
                }

                _facts.digRebakeRequests++;
                if (_service == null)
                {
                    // Not an exception and not a failure of the terrain edit: the service simply is not
                    // in this session. Keep the label honest instead of throwing an NRE.
                    SetStatus(_facts, _facts.apiPresent ? RegionRebakeStatusNotReached : "skipped (API absent)");
                    return;
                }

                try
                {
                    var requestId = _service.RequestRegionRebake(ToBounds(bounds),
                                                                 NavMeshRegionReason.TerrainEdit);
                    if (requestId < 0)
                    {
                        SetStatus(_facts, "FAIL: RequestRegionRebake refused (-1)");
                        return;
                    }

                    _facts.requestId = requestId;
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                    RecordFailure(exception, StepNavMesh);
                    NoteGuard("nav-request-threw");
                    SetStatus(_facts, "FAIL: RequestRegionRebake threw " + exception.GetType().Name + ": " +
                                      exception.Message);
                }
            }

            public void Detach()
            {
                if (!_subscribed || _service == null)
                    return;

                _service.RegionRebakeCompleted -= NoteRegionRebakeCompleted;
                _subscribed = false;
            }

            private static Bounds ToBounds(WorldAabb bounds)
            {
                return new Bounds(
                    new Vector3((bounds.MinX + bounds.MaxX) * 0.5f,
                        (bounds.MinY + bounds.MaxY) * 0.5f,
                        (bounds.MinZ + bounds.MaxZ) * 0.5f),
                    new Vector3(bounds.Width, bounds.Height, bounds.Depth));
            }
        }

        /// <summary>Resolves the API by the exact signature this tree ships; assembly Zombera.World.</summary>
        private static NavMeshFacts CreateFacts()
        {
            var type = typeof(StreamingNavMeshTileService);
            var facts = new NavMeshFacts
            {
                serviceType = type.FullName,
                serviceAssembly = type.Assembly.GetName().Name,
                apiSignature = "int RequestRegionRebake(Bounds worldBounds, NavMeshRegionReason reason)",
                eventSignature = "event Action<NavMeshRegionResult> RegionRebakeCompleted",
                apiPresent = HasRegionRebakeApi(type)
            };
            return facts;
        }

        private static bool HasRegionRebakeApi(Type type)
        {
            try
            {
                MethodInfo method = type.GetMethod(
                    nameof(StreamingNavMeshTileService.RequestRegionRebake),
                    BindingFlags.Public | BindingFlags.Instance, null,
                    new[] { typeof(Bounds), typeof(NavMeshRegionReason) }, null);
                return method != null && method.ReturnType == typeof(int);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                RecordFailure(exception, StepNavMesh);
                return false;
            }
        }

        /// <summary>Keeps a FAIL the service already reported; only replaces a non-failure label.</summary>
        private static void SetStatus(NavMeshFacts facts, string status)
        {
            if (facts == null)
                return;
            if (facts.status != null && facts.status.StartsWith("FAIL", StringComparison.Ordinal) &&
                !status.StartsWith("FAIL", StringComparison.Ordinal))
                return;

            facts.status = status;
        }

        private static void NoteRegionRebakeCompleted(NavMeshRegionResult result)
        {
            if (_navFacts == null || !_navFacts.requested)
                return;
            if (_navFacts.requestId >= 0 && result.RequestId != _navFacts.requestId)
                return;

            _navFacts.rebakeCompleted = true;
            _navFacts.completedAtMs = NowMs();
            _navFacts.latencyMs = (float)(_navFacts.completedAtMs - _navFacts.requestAtMs);
            if (result.Status != NavMeshRegionStatus.Succeeded)
            {
                _navFacts.status = "FAIL: " + result.Status +
                                   (string.IsNullOrEmpty(result.FailureReason)
                                       ? string.Empty
                                       : " " + result.FailureReason);
            }
        }

        private static NavMeshFacts NavMeshBegin()
        {
            var facts = _navFacts;
            if (facts == null)
            {
                NoteGuard("nav-facts-missing");
                facts = new NavMeshFacts
                {
                    status = "not reached (facts object missing at the NavMesh step)",
                    done = true
                };
                _navFacts = facts;
                return facts;
            }

            if (!facts.apiPresent)
            {
                facts.status = "skipped (API absent)";
                facts.done = true;
                return facts;
            }

            var point = PitCentre();
            // Region-rebake bounds are world-space; SampleHeight alone would put them 200 m too high.
            var ground = TerrainWorldGround.WorldY(_terrain, point.x, point.z);
            var bounds = LandscapeL3Verdicts.RebakeBounds(point.x, point.z, ground);
            facts.requested = true;
            facts.requestAtMs = NowMs();
            facts.deadlineMs = facts.requestAtMs + 15000d;
            _nav.RequestRegionRebake(bounds);

            // A refused request will never raise RegionRebakeCompleted, so do not spend the 15 s deadline
            // waiting for an event that cannot come.
            if (facts.status != null && facts.status.StartsWith("FAIL", StringComparison.Ordinal))
            {
                facts.done = true;
                _nav.Detach();
                return facts;
            }

            // No request id means the request was never accepted (no service instance in this session); a
            // fixed settle is the honest fallback, and the summary says the latency is unavailable rather
            // than inventing one.
            if (!facts.rebakeCompleted && facts.requestId < 0)
                facts.deadlineMs = facts.requestAtMs + 2500d;
            return facts;
        }

        private static void NavMeshTick()
        {
            if (_navFacts == null)
            {
                NoteGuard("nav-facts-missing");
                _navFacts = new NavMeshFacts
                {
                    status = "not reached (facts object missing at the NavMesh step)",
                    done = true
                };
                return;
            }

            if (_navFacts.done)
                return;

            var timedOut = NowMs() >= _navFacts.deadlineMs;
            // Wait for the result, or for the short fallback deadline when the request was never accepted.
            // Never "evaluate" immediately: a session with no service instance must report NOT REACHED, not
            // a stale NavMesh that happens to pass the geometry sample.
            if (!_navFacts.rebakeCompleted && !timedOut)
                return;

            EvaluateNavMesh(timedOut);
            _navFacts.done = true;
            _nav.Detach();
        }

        private static void EvaluateNavMesh(bool timedOut)
        {
            var facts = _navFacts;
            var point = PitCentre();
            // NavMesh.SamplePosition returns a world Y; the ground it is compared against must be world too.
            var ground = TerrainWorldGround.WorldY(_terrain, point.x, point.z);
            facts.terrainHeight = ground;
            facts.sampleComplete = NavMesh.SamplePosition(point, out var sample, 3f, NavMesh.AllAreas);
            if (facts.sampleComplete)
            {
                facts.sampleHeight = sample.position.y;
                facts.sampleDeltaM = Mathf.Abs(sample.position.y - ground);
            }

            var start = new Vector3(point.x + 10f, point.y, point.z);
            var hasStart = NavMesh.SamplePosition(start, out var startSample, 8f, NavMesh.AllAreas);
            if (!hasStart)
                startSample = sample;
            if (facts.sampleComplete && hasStart)
            {
                var path = new NavMeshPath();
                var calculated = NavMesh.CalculatePath(startSample.position, point, NavMesh.AllAreas, path);
                facts.pathStatus = calculated ? path.status.ToString() : "CalculatePath=false";
            }
            else
            {
                facts.pathStatus = "no-navmesh";
            }

            var ok = facts.sampleComplete && facts.sampleDeltaM <= 0.5f &&
                     string.Equals(facts.pathStatus, nameof(NavMeshPathStatus.PathComplete),
                         StringComparison.Ordinal);

            // Keep a failure the service already reported; a stale NavMesh can still pass the geometry
            // sample, and overwriting "FAIL: ..." with "complete" would hide exactly that.
            if (facts.status != null && facts.status.StartsWith("FAIL:", StringComparison.Ordinal))
                return;

            if (timedOut)
            {
                facts.status = ok
                    ? "complete (latency unavailable: RegionRebakeCompleted not seen)"
                    : facts.requestId < 0
                        ? RegionRebakeStatusNotReached + "; geometry " + (ok ? "ok" : "FAIL")
                        : "FAIL (timed out)";
            }
            else
            {
                facts.status = ok ? "complete" : "FAIL";
            }
        }

        private static Vector3 PitCentre()
        {
            // NavMesh queries are world-space, so this point needs the tile's base Y, not SampleHeight alone.
            var y = TerrainWorldGround.WorldY(_terrain, _spot.x, _spot.y);
            return new Vector3(_spot.x, y, _spot.y);
        }
    }
}
#endif
