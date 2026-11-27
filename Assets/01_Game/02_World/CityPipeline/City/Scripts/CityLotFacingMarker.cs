using UnityEngine;

namespace Zombera.World.City
{
    /// <summary>
    ///     Lightweight marker placed on residential lot GameObjects during subdivision.
    ///     Stores the <see cref="BlockFace"/> of the street-facing (open) edge so
    ///     downstream systems don't need to re-derive it from mesh bounds.
    /// </summary>
    public sealed class CityLotFacingMarker : MonoBehaviour
    {
        public BlockFace streetFace;
        [SerializeField, HideInInspector] private bool _hasResolvedFrontage;
        [SerializeField, HideInInspector] private Rect _frontageBuildableBounds;
        [SerializeField, HideInInspector] private Vector2 _frontageStart;
        [SerializeField, HideInInspector] private Vector2 _frontageEnd;

        internal bool HasResolvedFrontage
        {
            get => _hasResolvedFrontage;
            set => _hasResolvedFrontage = value;
        }

        /// <summary>Commercial styling variant (residential lots ignore this).</summary>
        public CommercialLotKind commercialKind = CommercialLotKind.Auto;

        public bool isCornerLot;
        public bool isCurvedLot;

        internal void SetResidentialFrontage(Rect buildableBounds, Vector2 start, Vector2 end)
        {
            var offset = ResolveWorldOffset();
            _frontageBuildableBounds = new Rect(buildableBounds.position - offset, buildableBounds.size);
            _frontageStart = start - offset;
            _frontageEnd = end - offset;
        }

        internal bool TryGetFrontageBuildableBounds(out Rect bounds)
        {
            bounds = default;
            if (_frontageBuildableBounds.width <= 0f || _frontageBuildableBounds.height <= 0f)
                return false;

            bounds = new Rect(_frontageBuildableBounds.position + ResolveWorldOffset(), _frontageBuildableBounds.size);
            return true;
        }

        internal bool TryGetResidentialFrontage(out (Vector2 Start, Vector2 End) edge)
        {
            edge = default;
            if (_frontageBuildableBounds.width <= 0f || (_frontageEnd - _frontageStart).sqrMagnitude <= 0.001f)
                return false;

            var offset = ResolveWorldOffset();
            edge = (_frontageStart + offset, _frontageEnd + offset);
            return true;
        }

        private Vector2 ResolveWorldOffset()
        {
            var position = transform.position;
            return new Vector2(position.x, position.z);
        }
    }
}
