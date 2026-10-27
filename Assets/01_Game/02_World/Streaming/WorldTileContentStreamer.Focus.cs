// Partial scope: gathers the reused focus-point buffer (squad members, player fallback, camera
// ground point) that drives every distance test. No allocation per tick: buffers are fields.
using UnityEngine;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Systems;

namespace Zombera.World
{
    public sealed partial class WorldTileContentStreamer
    {
        private int FocusPointLimit => Mathf.Max(1, _maxFocusPoints);

        private void GatherFocusPoints()
        {
            _focusPoints.Clear();
            AddSquadFocus();
            if (_focusPoints.Count == 0) AddPlayerUnitFocus();
            AddCameraGroundFocus();
            AppendSweepFocusPoint();
        }

        private void AddSquadFocus()
        {
            if (!SquadManager.HasInstance) return;

            var members = SquadManager.Instance.SquadMembers;
            if (members == null) return;

            var limit = FocusPointLimit;
            for (var i = 0; i < members.Count && _focusPoints.Count < limit; i++)
            {
                var member = members[i];
                if (member == null) continue;

                var controller = member.UnitController;
                if (controller == null) continue;

                _focusPoints.Add(controller.transform.position);
            }
        }

        private void AddPlayerUnitFocus()
        {
            if (!UnitManager.HasInstance) return;

            UnitManager.Instance.GetUnitsByRole(UnitRole.Player, _unitBuffer);

            var limit = FocusPointLimit;
            for (var i = 0; i < _unitBuffer.Count && _focusPoints.Count < limit; i++)
            {
                var unit = _unitBuffer[i];
                if (unit == null) continue;
                _focusPoints.Add(unit.transform.position);
            }
        }

        /// <summary>
        ///     Adds the point where the viewport-centre ray meets the horizontal plane at the first focus
        ///     point's height. No physics; skipped when the ray points up or there is no camera.
        /// </summary>
        private void AddCameraGroundFocus()
        {
            if (_focusPoints.Count == 0 || _focusPoints.Count >= FocusPointLimit) return;

            var camera = CameraRegistry.Main;
            if (camera == null) return;

            var ray = camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            if (ray.direction.y >= -0.0001f) return;

            var planeY = _focusPoints[0].y;
            var distance = (planeY - ray.origin.y) / ray.direction.y;
            if (distance <= 0f) return;

            _focusPoints.Add(ray.origin + ray.direction * distance);
        }
    }
}
