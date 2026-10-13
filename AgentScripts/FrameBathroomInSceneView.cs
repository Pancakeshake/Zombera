using UnityEditor;
using UnityEngine;
using Zombera.Data;

namespace AgentScripts
{
    /// <summary>
    /// Points the SCENE VIEW camera at the bathroom of the most recently generated building that has one.
    /// capture_scene_view renders the Scene View's own camera and ignores a camera added to the scene, so
    /// this is the only way to get an interior shot through the CLI. Read-only apart from the scene view's
    /// own camera state.
    /// </summary>
    public static class FrameBathroomInSceneView
    {
        private const string Root = "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete";

        public static void Run()
        {
            var view = SceneView.lastActiveSceneView;
            if (view == null)
            {
                Debug.LogError("[FrameBathroom] no active Scene View");
                return;
            }

            if (!TryFindBathroom(out var room, out var label))
            {
                Debug.LogError("[FrameBathroom] no staged building with a Bathroom volume was found");
                return;
            }

            // Stand near one end of the room looking down its LONG axis, at eye height, with a tighter lens
            // than the scene view's default. Aimed at the room centre from a corner the previous framing put
            // the camera inside a wall, because a 3 m wide room leaves no room to pull back sideways.
            //
            // BATHROOM_VIEW_END=far looks back from the far end instead, which shows the fixtures the near
            // view has behind it. A room is only judged once both directions have been seen.
            //
            // Signalled with a MARKER FILE, not an environment variable: the Editor is an already-running
            // process, so an env var set by this shell never reaches it — measured, by a capture that was
            // byte-identical to the near view.
            var alongZ = room.size.z >= room.size.x;
            var marker = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(),
                "artifacts", "bathroom-preview", "view-far");
            var fromFarEnd = System.IO.File.Exists(marker);

            var eye = room.center;
            eye.y = room.min.y + 1.55f;
            if (alongZ)
                eye.z = fromFarEnd ? room.max.z - 0.4f : room.min.z + 0.4f;
            else
                eye.x = fromFarEnd ? room.max.x - 0.4f : room.min.x + 0.4f;

            var lookAt = room.center;
            lookAt.y = room.min.y + 0.9f;

            view.pivot = lookAt;
            view.rotation = Quaternion.LookRotation(lookAt - eye, Vector3.up);
            view.orthographic = false;
            view.size = 1.5f;
            view.camera.fieldOfView = 70f;
            view.camera.transform.position = eye;
            view.camera.transform.rotation = Quaternion.LookRotation(lookAt - eye, Vector3.up);
            view.Repaint();

            Debug.Log($"[FrameBathroom] framed '{label}' eye={eye} lookAt={lookAt} " +
                      $"room x[{room.min.x:F2}..{room.max.x:F2}] z[{room.min.z:F2}..{room.max.z:F2}]");
        }

        /// <summary>World-space bounds of a Bathroom volume on an object staged in the open scene.</summary>
        private static bool TryFindBathroom(out Bounds bounds, out string label)
        {
            bounds = default;
            label = null;
            var found = false;

            foreach (var volume in Object.FindObjectsByType<RoomVolume>(FindObjectsInactive.Include,
                         FindObjectsSortMode.None))
            {
                if (!string.Equals(volume.roomName, "Bathroom", System.StringComparison.OrdinalIgnoreCase))
                    continue;

                var parent = volume.transform.parent;
                var a = parent != null ? parent.TransformPoint(volume.boundsMin) : volume.boundsMin;
                var b = parent != null ? parent.TransformPoint(volume.boundsMax) : volume.boundsMax;

                var room = new Bounds();
                room.SetMinMax(Vector3.Min(a, b), Vector3.Max(a, b));

                if (!found)
                {
                    bounds = room;
                    label = volume.transform.root.name;
                    found = true;
                }
                else
                {
                    bounds.Encapsulate(room);
                }
            }

            return found;
        }
    }
}
