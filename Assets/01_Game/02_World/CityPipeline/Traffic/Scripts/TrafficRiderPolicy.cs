using UnityEngine;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     Bike-local size used to keep the rider anchors inside the bike. The defaults are the measured
    ///     Harley frame (2.39 m long, 0.90 m wide, 1.20 m over the tyre contact) so the same policy can run
    ///     in Unity and in the offline simulator without a scene.
    /// </summary>
    public readonly struct TrafficBikeBounds
    {
        public TrafficBikeBounds(float lengthMeters, float widthMeters, float heightMeters)
        {
            LengthMeters = Mathf.Max(0.1f, lengthMeters);
            WidthMeters = Mathf.Max(0.05f, widthMeters);
            HeightMeters = Mathf.Max(0.1f, heightMeters);
        }

        public float LengthMeters { get; }
        public float WidthMeters { get; }
        public float HeightMeters { get; }

        public static TrafficBikeBounds Default => new(2.39f, 0.90f, 1.20f);
    }

    /// <summary>
    ///     Seat, handlebar and footpeg positions in bike-local space (nose +Z, pivot at tyre contact),
    ///     plus the knee hints the IK pass pulls outward. Left/right are mirrored across X.
    /// </summary>
    public readonly struct TrafficRiderAnchors
    {
        public TrafficRiderAnchors(Vector3 seat, Vector3 leftBar, Vector3 rightBar, Vector3 leftPeg,
            Vector3 rightPeg, Vector3 leftKneeHint, Vector3 rightKneeHint)
        {
            Seat = seat;
            LeftBar = leftBar;
            RightBar = rightBar;
            LeftPeg = leftPeg;
            RightPeg = rightPeg;
            LeftKneeHint = leftKneeHint;
            RightKneeHint = rightKneeHint;
        }

        public Vector3 Seat { get; }
        public Vector3 LeftBar { get; }
        public Vector3 RightBar { get; }
        public Vector3 LeftPeg { get; }
        public Vector3 RightPeg { get; }
        public Vector3 LeftKneeHint { get; }
        public Vector3 RightKneeHint { get; }
    }

    /// <summary>
    ///     Pure rules behind "does this traffic prefab carry a rider, where do the hands and feet sit,
    ///     which body is it, and when is it culled". No scene access and no per-call allocation, so the
    ///     Unity binding, the offline simulator and the EditMode tests all read the same policy.
    /// </summary>
    /// <remarks>
    ///     The defaults come from the Harley research: seat ≈ (0, 0.70, −0.55), bars ≈ (±0.33, 0.95, 0.62),
    ///     pegs ≈ (±0.22, 0.35, 0.05) in bike-local metres. <see cref="ResolveAnchors" /> clamps them to the
    ///     supplied bike bounds, so a differently scaled bike can never place a bar or peg outside its frame.
    /// </remarks>
    [System.Serializable]
    public sealed class TrafficRiderPolicy
    {
        public const string DefaultPrefabFragment = "Harley";
        public const float DefaultCullDistanceMeters = 100f;

        [Tooltip("Prefab-name substrings (ordinal, case-insensitive) that carry a rider. Default: Harley.")]
        [SerializeField] private string[] _prefabNameFragments = { DefaultPrefabFragment };

        [Tooltip("Rider root is deactivated beyond this distance from the camera/focus.")]
        [SerializeField] [Min(0f)] private float _cullDistanceMeters = DefaultCullDistanceMeters;

        [Tooltip("Seat surface in bike-local space (x is always the centreline).")]
        [SerializeField] private Vector3 _seatOffset = new(0f, 0.70f, -0.55f);

        [Tooltip("Right-side handlebar grip; the left grip mirrors X.")]
        [SerializeField] private Vector3 _barOffset = new(0.33f, 0.95f, 0.62f);

        [Tooltip("Right-side footpeg; the left peg mirrors X.")]
        [SerializeField] private Vector3 _pegOffset = new(0.22f, 0.35f, 0.05f);

        [Tooltip("Right-side knee IK hint; the left hint mirrors X.")]
        [SerializeField] private Vector3 _kneeHintOffset = new(0.30f, 0.70f, 0.25f);

        [Tooltip("A seated UMA body's hips sit above its root, so the rider root hangs this far below " +
                 "the seat surface. 0 puts the root (feet) exactly on the seat.")]
        [SerializeField] [Min(0f)] private float _riderRootDropMeters = 0.45f;

        public TrafficRiderPolicy()
        {
        }

        /// <summary>Builds a policy with a custom prefab fragment list; the other defaults are kept.</summary>
        public TrafficRiderPolicy(string[] prefabNameFragments)
        {
            _prefabNameFragments = prefabNameFragments;
        }

        public string[] PrefabNameFragments
        {
            get => _prefabNameFragments;
            set => _prefabNameFragments = value;
        }

        public float CullDistanceMeters
        {
            get => _cullDistanceMeters;
            set => _cullDistanceMeters = Mathf.Max(0f, value);
        }

        public Vector3 SeatOffset
        {
            get => _seatOffset;
            set => _seatOffset = value;
        }

        public Vector3 BarOffset
        {
            get => _barOffset;
            set => _barOffset = value;
        }

        public Vector3 PegOffset
        {
            get => _pegOffset;
            set => _pegOffset = value;
        }

        public Vector3 KneeHintOffset
        {
            get => _kneeHintOffset;
            set => _kneeHintOffset = value;
        }

        public float RiderRootDropMeters
        {
            get => _riderRootDropMeters;
            set => _riderRootDropMeters = Mathf.Max(0f, value);
        }

        /// <summary>True when the instantiated name contains one of the configured fragments.</summary>
        public bool CarriesRider(string prefabName)
        {
            if (string.IsNullOrEmpty(prefabName)) return false;

            var fragments = _prefabNameFragments;
            if (fragments == null) return false;

            for (var i = 0; i < fragments.Length; i++)
            {
                var fragment = fragments[i];
                if (string.IsNullOrEmpty(fragment)) continue;
                if (prefabName.IndexOf(fragment, System.StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }

            return false;
        }

        /// <summary>
        ///     Seat/bar/peg/knee-hint positions in bike-local space, clamped to the supplied bounds so a
        ///     scaled bike never gets an anchor outside its own frame.
        /// </summary>
        public TrafficRiderAnchors ResolveAnchors(in TrafficBikeBounds bounds)
        {
            var halfLength = bounds.LengthMeters * 0.5f;
            var halfWidth = bounds.WidthMeters * 0.5f;
            var height = bounds.HeightMeters;

            var seat = ClampAnchor(new Vector3(0f, _seatOffset.y, _seatOffset.z), 0f, halfLength, height);
            var rightBar = ClampAnchor(_barOffset, halfWidth, halfLength, height);
            var rightPeg = ClampAnchor(_pegOffset, halfWidth, halfLength, height);
            var rightKnee = ClampAnchor(_kneeHintOffset, halfWidth, halfLength, height);

            return new TrafficRiderAnchors(seat,
                Mirror(rightBar), rightBar,
                Mirror(rightPeg), rightPeg,
                Mirror(rightKnee), rightKnee);
        }

        /// <summary>
        ///     Deterministic body index for a car id. <paramref name="preferredBodyIndex" /> (a later
        ///     explicit bodyId resolved by the catalog) wins when it is valid; otherwise the id maps into
        ///     the catalog with a non-negative modulo, so a pooled bike always gets the same body.
        /// </summary>
        public int ResolveBodyIndex(int carId, int bodyCount, int preferredBodyIndex = -1)
        {
            if (bodyCount <= 0) return -1;
            if (preferredBodyIndex >= 0 && preferredBodyIndex < bodyCount) return preferredBodyIndex;

            var index = carId % bodyCount;
            return index < 0 ? index + bodyCount : index;
        }

        /// <summary>True once the rider is past the cull distance; the edge itself is still visible.</summary>
        public bool IsBeyondCullDistance(float distanceFromCameraMeters)
        {
            return distanceFromCameraMeters > Mathf.Max(0f, _cullDistanceMeters);
        }

        /// <summary>The rider is drawn only while its bike is active and inside the cull distance.</summary>
        public bool ShouldShowRider(float distanceFromCameraMeters, bool bikeActive)
        {
            return bikeActive && !IsBeyondCullDistance(distanceFromCameraMeters);
        }

        private static Vector3 ClampAnchor(Vector3 offset, float halfWidth, float halfLength, float height)
        {
            var x = Mathf.Clamp(Mathf.Abs(offset.x), 0f, halfWidth);
            return new Vector3(x,
                Mathf.Clamp(offset.y, 0f, height),
                Mathf.Clamp(offset.z, -halfLength, halfLength));
        }

        private static Vector3 Mirror(Vector3 right) => new(-right.x, right.y, right.z);
    }
}
