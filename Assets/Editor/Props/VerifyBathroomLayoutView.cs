#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.Data;

namespace Zombera.Editor
{
    /// <summary>
    ///     Stages the most recent generated building that has a bathroom, with a camera framing that
    ///     bathroom, so the furniture can be LOOKED at. Numbers cannot show a basin floating off a vanity or
    ///     a rail passing through a wall.
    /// </summary>
    /// <remarks>
    ///     Instantiates into the CURRENT scene and never saves it. That is deliberate: this project's world
    ///     scene is ~1.7 GB if written, which is why nothing here accepts a scene save prompt. Clear the
    ///     staged objects with Ctrl+Z, or open a scene you do not mind dirtying.
    /// </remarks>
    public static class VerifyBathroomLayoutView
    {
        /// <summary>Queues the preview. Returns the queueing error, or null when accepted.</summary>
        public static string Queue()
        {
            return EditorJobQueue.TryBegin("preview bathroom layout", Run, out var error) ? null : error;
        }

        /// <summary>The job body.</summary>
        public static EditorJobResult Run()
        {
            var prefab = FindMostRecentBuildingWithBathroom(out var assetPath);
            if (prefab == null)
                return EditorJobResult.Failure("No generated building prefab with a Bathroom was found.");

            var building = Object.Instantiate(prefab);
            building.name = "Preview_" + prefab.name;

            if (!TryFindBathroomBounds(building, out var roomBounds))
            {
                Object.DestroyImmediate(building);
                return EditorJobResult.Failure(
                    $"{System.IO.Path.GetFileName(assetPath)} has no Bathroom room-volume to frame.");
            }

            // Ceilings and roof ship DISABLED so the interior is readable while authoring. Turn them back on
            // here so the preview is the room as a player would meet it.
            EnableGroups(building, "Ceilings", "Roof");
            AddLight();
            var camera = BuildCamera(roomBounds);

            Selection.activeGameObject = camera.gameObject;
            SceneView.lastActiveSceneView?.FrameSelected();

            return EditorJobResult.Success(
                $"Staged {System.IO.Path.GetFileName(assetPath)} at the origin, with a camera framed on its " +
                $"bathroom (centre {roomBounds.center}, size {roomBounds.size}). " +
                "The scene is NOT saved — discard the staged objects when done.");
        }

        /// <summary>The most recently written generated building whose rooms include a Bathroom.</summary>
        private static GameObject FindMostRecentBuildingWithBathroom(out string assetPath)
        {
            assetPath = null;
            GameObject best = null;
            var bestStamp = System.DateTime.MinValue;

            foreach (var guid in AssetDatabase.FindAssets("t:Prefab",
                         new[] { "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete" }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(".prefab", System.StringComparison.OrdinalIgnoreCase))
                    continue;

                var stamp = System.IO.File.GetLastWriteTime(path);
                if (best != null && stamp <= bestStamp)
                    continue;

                var candidate = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (candidate == null || !HasBathroom(candidate))
                    continue;

                best = candidate;
                bestStamp = stamp;
                assetPath = path;
            }

            return best;
        }

        private static bool HasBathroom(GameObject building)
        {
            foreach (var v in building.GetComponentsInChildren<RoomVolume>(true))
                if (string.Equals(v.roomName, "Bathroom", System.StringComparison.OrdinalIgnoreCase))
                    return true;

            return false;
        }

        /// <summary>World-space bounds of the building's bathroom, or false when it has none.</summary>
        private static bool TryFindBathroomBounds(GameObject building, out Bounds bounds)
        {
            bounds = default;
            var found = false;

            foreach (var volume in building.GetComponentsInChildren<RoomVolume>(true))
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
                    found = true;
                }
                else
                {
                    bounds.Encapsulate(room);
                }
            }

            return found;
        }

        /// <summary>Re-activates named child groups directly under the staged building.</summary>
        private static void EnableGroups(GameObject building, params string[] names)
        {
            var wanted = new HashSet<string>(names);
            foreach (var t in building.GetComponentsInChildren<Transform>(true))
                if (wanted.Contains(t.name))
                    t.gameObject.SetActive(true);
        }

        private static void AddLight()
        {
            var go = new GameObject("BathroomPreviewLight");
            var light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.15f;
            light.transform.rotation = Quaternion.Euler(48f, -35f, 0f);
        }

        private static Camera BuildCamera(Bounds room)
        {
            var go = new GameObject("BathroomPreviewCamera");
            var camera = go.AddComponent<Camera>();
            camera.fieldOfView = 60f;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 500f;

            // The camera goes INSIDE the room, pulled back along the room's longer axis and raised until the
            // whole wall run fits. Framing from outside the building shows a roof, which is what a first
            // attempt at this did — an exterior shot proves nothing about interior furniture.
            var alongZ = room.size.z >= room.size.x;
            var span = Mathf.Max(room.size.x, room.size.z);
            var half = span * 0.5f;

            var eye = room.center;
            var drop = Mathf.Max(0.9f, span * 0.28f);
            eye.x += alongZ ? 0f : -half * 0.75f;
            eye.z += alongZ ? -half * 0.75f : 0f;
            eye.y = room.min.y + drop;

            // Keep the eye off the walls, whatever the room's size.
            eye.x = Mathf.Clamp(eye.x, room.min.x + 0.35f, room.max.x - 0.35f);
            eye.z = Mathf.Clamp(eye.z, room.min.z + 0.35f, room.max.z - 0.35f);

            var lookAt = room.center;
            lookAt.y = room.min.y + 0.8f;

            camera.transform.position = eye;
            camera.transform.LookAt(lookAt);

            // Tagged MainCamera so camera-based capture picks THIS one up. The Scene View's own camera is
            // what a scene-view capture renders, and it ignores this framing entirely — measured, by
            // capturing an exterior shot of the building after the camera had been moved inside the room.
            go.tag = "MainCamera";

            return camera;
        }
    }
}
#endif
