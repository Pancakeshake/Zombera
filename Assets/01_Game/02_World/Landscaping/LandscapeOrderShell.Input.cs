// Scope: input for the L4 order shell. This is the FALLBACK branch the neighbouring squad-order code uses
// (PlayerInputController.Utility.cs:300-307): an InputActionReference when the map has one, otherwise
// Keyboard.current. No shared input asset is edited here, so the slot must decide whether to add the actions
// named in l4/REPORT.md and bind them to these keys.
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using Zombera.Landscaping;

namespace Zombera.World.Landscaping
{
    public sealed partial class LandscapeOrderShell
    {
        private static bool Pressed(Key key)
        {
            return Keyboard.current != null && Keyboard.current[key].wasPressedThisFrame;
        }

        private static bool PlacePressed()
        {
            return Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
        }

        private static bool ConfirmPressed()
        {
            return Pressed(Key.Enter) || Pressed(Key.NumpadEnter);
        }

        /// <summary>
        ///     Same ground-resolution shape as SelectionManager.Selection.cs:62-74: camera ray against the
        ///     ground, but only a TerrainCollider is accepted so a unit/building in front never places the brush.
        /// </summary>
        private bool TryGetGroundPoint(out Vector3 point)
        {
            point = default;
            if (_camera == null)
            {
                _camera = Camera.main;
                if (_camera == null)
                {
                    return false;
                }
            }

            Pointer pointer = Pointer.current;
            if (pointer == null)
            {
                return false;
            }

            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            {
                return false;
            }

            Ray ray = _camera.ScreenPointToRay(pointer.position.ReadValue());
            int count = Physics.RaycastNonAlloc(ray, _hits, 2000f, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                if (_hits[i].collider is TerrainCollider)
                {
                    point = _hits[i].point;
                    return true;
                }
            }

            return false;
        }

        /// <summary>The brush minimum for the default placement; also the decal's first shape.</summary>
        private static BrushShape DefaultBrush(Vector3 point)
        {
            return BrushShape.Circle(point.x, point.z, DefaultCircleRadius, DefaultFalloffMeters);
        }
    }
}
