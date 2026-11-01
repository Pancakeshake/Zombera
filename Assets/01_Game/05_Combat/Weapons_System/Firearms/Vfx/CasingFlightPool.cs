// Pooled, physics-free casing flight: 64 fixed slots, one downward raycast at spawn, an arc drawn
// from a precomputed landing, then a merge into the pile table. No Rigidbody, no collider, no
// per-frame raycast, no allocation. When nothing is in flight Update returns immediately.
using UnityEngine;
using Zombera.Characters;

namespace Zombera.Combat.Firearms
{
    public sealed class CasingFlightPool : MonoBehaviour
    {
        private const int MaxProbeHits = 8;

        private struct Flight
        {
            public bool Active;
            public CasingCaliber Caliber;
            public float Delay;
            public float Elapsed;
            public float Duration;
            public Vector3 Start;
            public Vector3 Land;
            public Vector3 Normal;
            public bool HardSurface;
            public bool PublishSound;
        }

        private static CasingFlightPool _shared;

        public static CasingFlightPool Shared
        {
            get
            {
                if (_shared != null)
                {
                    return _shared;
                }

                var host = new GameObject("CasingFlightPool");
                DontDestroyOnLoad(host);
                _shared = host.AddComponent<CasingFlightPool>();
                return _shared;
            }
        }

        private readonly Flight[] _flights = new Flight[64];
        private readonly CasingProbeHit[] _probe = new CasingProbeHit[MaxProbeHits];
        private readonly RaycastHit[] _hits = new RaycastHit[MaxProbeHits];
        private Transform _view;
        private int _active;

        public int Active => _active;
        public long FlightsDropped { get; private set; }
        public long NoFlight { get; private set; }
        public long Landed { get; private set; }

        private void Awake()
        {
            if (_shared != null && _shared != this)
            {
                Destroy(gameObject);
                return;
            }

            _shared = this;
        }

        /// <summary>
        /// Called once per consumed round. Delay is the approved shotgun 0.10 s; everything else is 0.
        /// A flight past the 60 m cull or with no free slot lands immediately: no casing is lost.
        /// </summary>
        public void Spawn(CasingCaliber caliber, Vector3 port, Vector3 direction, float delay)
        {
            var landing = ResolveLanding(port);
            var landingPoint = new Vector3(landing.X, landing.Y, landing.Z);
            var landingNormal = new Vector3(landing.NormalX, landing.NormalY, landing.NormalZ);
            var settings = CasingPiles.Settings;
            var view = ResolveView();
            var culled = view != null && SettingsDistance(view, landing) > settings.drawRadius;
            if (culled || _active >= _flights.Length)
            {
                if (culled) NoFlight++;
                else FlightsDropped++;
                CasingPiles.ReportLanded(caliber, landingPoint, landingNormal, landing.HardSurface, !culled);
                Landed++;
                return;
            }

            var slot = FindFreeSlot();
            _flights[slot] = new Flight
            {
                Active = true,
                Caliber = caliber,
                Delay = delay < 0f ? 0f : delay,
                Duration = landing.FlightSeconds,
                Start = port + (Vector3.Normalize(direction.sqrMagnitude > 0.0001f ? direction : Vector3.up) * 0.02f),
                Land = landingPoint,
                Normal = landingNormal,
                HardSurface = landing.HardSurface,
                PublishSound = true
            };
            _active++;
        }

        private int FindFreeSlot()
        {
            for (var i = 0; i < _flights.Length; i++)
            {
                if (!_flights[i].Active)
                {
                    return i;
                }
            }

            return 0;
        }

        private Transform ResolveView()
        {
            if (_view == null)
            {
                var camera = Camera.main;
                _view = camera != null ? camera.transform : null;
            }

            return _view;
        }

        private static float SettingsDistance(Transform view, CasingLandingResult result)
        {
            return Vector2.Distance(new Vector2(view.position.x, view.position.z),
                new Vector2(result.X, result.Z));
        }

        private CasingLandingResult ResolveLanding(Vector3 port)
        {
            var count = Physics.RaycastNonAlloc(port, Vector3.down, _hits, CasingLandingSolver.MaxProbeDistance,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (var i = 0; i < count; i++)
            {
                var hit = _hits[i];
                _probe[i] = new CasingProbeHit
                {
                    Distance = hit.distance,
                    PointY = hit.point.y,
                    NormalX = hit.normal.x,
                    NormalY = hit.normal.y,
                    NormalZ = hit.normal.z,
                    Reject = IsRejected(hit),
                    IsTerrain = hit.collider != null && hit.collider is TerrainCollider
                };
            }

            var terrain = Terrain.activeTerrain;
            var hasTerrain = terrain != null;
            var terrainHeight = hasTerrain ? terrain.SampleHeight(port) + terrain.transform.position.y : 0f;
            return CasingLandingSolver.Resolve(port.x, port.y, port.z, _probe, count, hasTerrain, terrainHeight);
        }

        /// <summary>A casing never rests on a unit or on a moving (vehicle) body.</summary>
        private static bool IsRejected(RaycastHit hit)
        {
            if (hit.collider == null)
            {
                return true;
            }

            if (hit.rigidbody != null && !hit.rigidbody.isKinematic)
            {
                return true;
            }

            return hit.collider.GetComponentInParent<Unit>() != null;
        }

        private void Update()
        {
            if (_active == 0)
            {
                return;
            }

            var dt = Time.deltaTime;
            for (var i = 0; i < _flights.Length; i++)
            {
                if (!_flights[i].Active)
                {
                    continue;
                }

                _flights[i].Elapsed += dt;
                if (_flights[i].Elapsed - _flights[i].Delay < _flights[i].Duration)
                {
                    continue;
                }

                CasingPiles.ReportLanded(_flights[i].Caliber, _flights[i].Land, _flights[i].Normal,
                    _flights[i].HardSurface, _flights[i].PublishSound);
                _flights[i].Active = false;
                _active--;
                Landed++;
            }
        }

        /// <summary>Appends the in-flight matrices for one mesh class; no allocation, no transform churn.</summary>
        public int WriteMatrices(int meshClass, Matrix4x4[] target, int start)
        {
            if (_active == 0)
            {
                return 0;
            }

            var count = 0;
            for (var i = 0; i < _flights.Length; i++)
            {
                if (!_flights[i].Active || (int)CasingSpec.MeshClass(_flights[i].Caliber) != meshClass)
                {
                    continue;
                }

                var flight = _flights[i];
                var t = flight.Duration <= 0f ? 1f : Mathf.Clamp01((flight.Elapsed - flight.Delay) / flight.Duration);
                CasingLandingSolver.SampleArc(flight.Start.x, flight.Start.y, flight.Start.z,
                    flight.Land.x, flight.Land.y, flight.Land.z, t, out var x, out var y, out var z);
                var dimensions = CasingSpec.Dimensions(flight.Caliber);
                var yaw = (i * 37f) + (t * 540f);
                var rotation = Quaternion.Euler(90f, yaw, 0f);
                target[start + count] = Matrix4x4.TRS(new Vector3(x, y, z), rotation,
                    new Vector3(dimensions.DiameterMeters, dimensions.LengthMeters, dimensions.DiameterMeters));
                count++;
            }

            return count;
        }
    }
}
