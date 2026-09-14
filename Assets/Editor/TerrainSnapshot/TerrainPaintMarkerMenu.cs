// TerrainPaintMarkerMenu.cs
// Manual entry points for terrain paint markers: create a correctly-set-up marker, run the audit, open the report.

using UnityEditor;
using UnityEngine;
using Zombera.World.TerrainMarkers;

namespace Zombera.Editor.TerrainSnapshot
{
    internal static class TerrainPaintMarkerMenu
    {
        private const string Root = "Tools/Zombera/Terrain Paint Markers/";
        private const float DefaultFootprint = 25f;

        [MenuItem(Root + "Create Marker At Scene Pivot", priority = 1)]
        private static void CreateAtPivot()
        {
            var pivot = SceneView.lastActiveSceneView != null
                ? SceneView.lastActiveSceneView.pivot
                : Vector3.zero;
            CreateMarker(pivot);
        }

        [MenuItem(Root + "Create Marker At Selected Object", priority = 2)]
        private static void CreateAtSelection()
        {
            if (Selection.activeTransform == null)
            {
                Debug.LogWarning("[TerrainPaintMarker] select an object first");
                return;
            }
            CreateMarker(Selection.activeTransform.position);
        }

        [MenuItem(Root + "Audit Markers (all, incl. inactive)", priority = 20)]
        private static void AuditAll()
        {
            Debug.Log("[TerrainPaintMarker] " + TerrainPaintMarkerAudit.Run(TerrainPaintMarkerAudit.DefaultPrefix, true));
        }

        [MenuItem(Root + "Audit Markers (active only)", priority = 21)]
        private static void AuditActive()
        {
            Debug.Log("[TerrainPaintMarker] " + TerrainPaintMarkerAudit.Run(TerrainPaintMarkerAudit.DefaultPrefix, false));
        }

        [MenuItem(Root + "Open Markers Report Folder", priority = 40)]
        private static void OpenFolder()
        {
            TerrainSnapshotIO.EnsureDirectory(TerrainSnapshotIO.MarkersDir);
            EditorUtility.RevealInFinder(TerrainSnapshotIO.MarkersDir);
        }

        private static void CreateMarker(Vector3 position)
        {
            var marker = GameObject.CreatePrimitive(PrimitiveType.Cube);

            // Removing the collider keeps markers out of NavMesh bakes and physics queries.
            var collider = marker.GetComponent<Collider>();
            if (collider != null)
                Object.DestroyImmediate(collider);

            marker.name = TerrainPaintMarkerAudit.DefaultPrefix + "new_marker";
            marker.transform.SetPositionAndRotation(position, Quaternion.identity);
            marker.transform.localScale = new Vector3(DefaultFootprint, 5f, DefaultFootprint);
            marker.AddComponent<TerrainPaintMarker>();

            var root = FindOrCreateRoot();
            if (root != null)
                marker.transform.SetParent(root.transform, true);

            Undo.RegisterCreatedObjectUndo(marker, "Create terrain paint marker");
            Selection.activeGameObject = marker;
            EditorGUIUtility.PingObject(marker);
        }

        private static GameObject FindOrCreateRoot()
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name == TerrainPaintMarkerAudit.RootObjectName)
                    return root;
            }

            var created = new GameObject(TerrainPaintMarkerAudit.RootObjectName);
            Undo.RegisterCreatedObjectUndo(created, "Create paint marker root");
            return created;
        }
    }
}
