// Scope: four-contact ground sampling and the smoothed contact-plane pose that keeps the horse on the terrain.
using UnityEngine;
using Zombera.Characters;
using Zombera.Riding;
using Zombera.World.Traffic;

namespace Zombera.World.Riding
{
    public sealed partial class RideableHorse
    {
        private const float ContactInset = 0.8f;
        private const float GroundingIntervalSeconds = 0.05f;
        private const float GroundingMoveSpeed = 0.1f;
        private const float GroundRayHeight = 500f;
        private const float GroundRayLength = 1000f;
        private const int GroundHitCapacity = 32;
        private const float MaxStepUp = 0.75f;

        private readonly RaycastHit[] _groundHits = new RaycastHit[GroundHitCapacity];
        private readonly float[] _groundHeights = new float[GroundHitCapacity];

        private TrafficCarGrounding.State _grounding;
        private float _groundingTimer;
        private bool _groundKnown;

        /// <summary>True when all four contacts resolved a height; a false sample blocks the model.</summary>
        public bool GroundKnown => _groundKnown;

        private void SnapGrounding()
        {
            var target = SampleGroundingTarget();
            TrafficCarGrounding.Snap(ref _grounding, in target);
            _groundingTimer = GroundingIntervalSeconds;
            WritePose();
        }

        private void TickGrounding(float deltaSeconds)
        {
            // A horse with no known ground must keep sampling even at a standstill, or it can never unblock.
            if (_state.Speed < GroundingMoveSpeed && _groundKnown) return;

            _groundingTimer -= deltaSeconds;
            if (_groundingTimer > 0f) return;

            _groundingTimer = GroundingIntervalSeconds;
            var target = SampleGroundingTarget();
            TrafficCarGrounding.Smooth(
                ref _grounding,
                in target,
                GroundingIntervalSeconds,
                TrafficCarGrounding.DefaultSmoothingSeconds);
        }

        private TrafficCarGrounding.Target SampleGroundingTarget()
        {
            var sin = Mathf.Sin(_state.YawDegrees * Mathf.Deg2Rad);
            var cos = Mathf.Cos(_state.YawDegrees * Mathf.Deg2Rad);
            var front = _halfLength * ContactInset;
            var side = _halfWidth * ContactInset;

            SampleGround(front, -side, sin, cos, out var frontLeft, out var frontLeftKnown);
            SampleGround(front, side, sin, cos, out var frontRight, out var frontRightKnown);
            SampleGround(-front, -side, sin, cos, out var rearLeft, out var rearLeftKnown);
            SampleGround(-front, side, sin, cos, out var rearRight, out var rearRightKnown);

            _groundKnown = frontLeftKnown && frontRightKnown && rearLeftKnown && rearRightKnown;

            return TrafficCarGrounding.FromContacts(
                frontLeft,
                frontRight,
                rearLeft,
                rearRight,
                front * 2f,
                side * 2f);
        }

        private void SampleGround(
            float forward,
            float right,
            float sin,
            float cos,
            out float height,
            out bool known)
        {
            var x = _state.X + (sin * forward) + (cos * right);
            var z = _state.Z + (cos * forward) - (sin * right);
            var fallbackY = _grounding.Initialized ? _grounding.Y : transform.position.y;
            var referenceY = fallbackY;

            // One unfiltered top-down ray sees the horse's own root box, its rider and any unit standing on
            // it, so every hit is filtered before a height is chosen. Results are unordered by contract.
            var origin = new Vector3(x, GroundRayHeight, z);
            var count = Physics.RaycastNonAlloc(
                origin,
                Vector3.down,
                _groundHits,
                GroundRayLength,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);
            var usable = CollectGroundHeights(count);

            if (usable > 0 && GroundPick.Choose(_groundHeights, usable, referenceY, MaxStepUp, out var picked))
            {
                height = picked;
                known = true;
                return;
            }

            // No usable collider: the terrain is still authoritative when one is active, and the last
            // smoothed height is the last resort.
            var terrain = Terrain.activeTerrain;
            if (terrain != null)
            {
                height = terrain.SampleHeight(new Vector3(x, 0f, z)) + terrain.transform.position.y;
                known = true;
                return;
            }

            height = fallbackY;
            known = false;
        }

        /// <summary>Copies the heights of hits that are neither the horse, its children nor any unit.</summary>
        private int CollectGroundHeights(int count)
        {
            var written = 0;
            for (var i = 0; i < count; i++)
            {
                var collider = _groundHits[i].collider;
                if (collider == null) continue;

                var hitTransform = collider.transform;
                if (hitTransform == transform || hitTransform.IsChildOf(transform)) continue;
                if (collider.GetComponentInParent<Unit>() != null) continue;

                _groundHeights[written++] = _groundHits[i].point.y;
            }

            return written;
        }
    }
}
