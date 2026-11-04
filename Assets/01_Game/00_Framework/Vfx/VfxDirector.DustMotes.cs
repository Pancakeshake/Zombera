using UnityEngine;

namespace Zombera.Vfx.Runtime
{
    public sealed partial class VfxDirector
    {
        private const float DustMotesForwardOffset = 2f;
        private const float DustMotesGroundProbe = 500f;
        private const float DustMotesNoGroundHeight = 9999f;

        private VfxKey _dustMotesKey;
        private VfxHandle _dustMotesHandle;
        private float _dustMotesHeight = -1f;

        /// <summary>
        ///     Keeps at most one motes handle, attached to Camera.main, while the camera is low. Runs on the 4 Hz
        ///     director tick and allocates nothing: one downward raycast plus handle move/acquire/release.
        /// </summary>
        private void TickDustMotes()
        {
            if (!VfxQualityState.SpawningEnabled)
            {
                ReleaseDustMotes();
                return;
            }

            var camera = _camera;
            if (camera == null)
            {
                ReleaseDustMotes();
                return;
            }

            var cameraTransform = camera.transform;
            var position = cameraTransform.position;
            _dustMotesHeight = MeasureHeightAboveGround(position);
            var shown = _dustMotesHandle.IsValid;
            if (!VfxDustMotesRule.ShouldShow(_dustMotesHeight, shown, _settings.DustMotesHeightThreshold))
            {
                ReleaseDustMotes();
                return;
            }

            var point = position + cameraTransform.forward * DustMotesForwardOffset;
            if (shown) Move(_dustMotesHandle, point, Quaternion.identity);
            else AcquireDustMotes(point);
        }

        private void AcquireDustMotes(Vector3 position)
        {
            var handle = Acquire(_dustMotesKey, position, Quaternion.identity, VfxPriority.Ambient, null);
            if (handle.IsValid) _dustMotesHandle = handle;
        }

        private void ReleaseDustMotes()
        {
            if (!_dustMotesHandle.IsValid) return;
            Release(_dustMotesHandle, 0.5f);
            _dustMotesHandle = default;
        }

        private void ClearDustMotesHandle()
        {
            _dustMotesHandle = default;
            _dustMotesHeight = -1f;
        }

        private static float MeasureHeightAboveGround(Vector3 position)
        {
            if (!Physics.Raycast(
                    position + Vector3.up * 0.1f,
                    Vector3.down,
                    out var hit,
                    DustMotesGroundProbe,
                    ~0,
                    QueryTriggerInteraction.Ignore))
            {
                return DustMotesNoGroundHeight;
            }

            return position.y - hit.point.y;
        }
    }
}
