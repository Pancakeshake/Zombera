using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
///     Places all eleven zombie prefabs in a row in the OPEN scene and saves it.
/// </summary>
/// <remarks>
///     Written because the offscreen render route kept producing an empty frame while the same instances
///     measured correctly (union bounds 10.95 x 1.70 m at the expected positions). That contradiction was
///     not worth more time to chase: the open scene is already named <c>RetopoLineup</c>, so the lineup
///     belongs there anyway, and a scene view of real instances is easier to trust than a render texture.
///
///     Idempotent: an existing root named <c>ZombieLineup</c> is removed first, so re-running replaces the
///     row rather than stacking a second one beside it.
/// </remarks>
public static class PlaceZombieLineup
{
    public static string Run()
    {
        var sb = new StringBuilder(4096);

        var scene = SceneManager.GetActiveScene();
        sb.AppendLine($"active scene '{scene.name}' path='{scene.path}'");

        // Clear any previous row.
        var existing = scene.GetRootGameObjects().FirstOrDefault(r => r.name == "ZombieLineup");
        if (existing != null)
        {
            Object.DestroyImmediate(existing);
            sb.AppendLine("removed the previous ZombieLineup root");
        }

        var root = new GameObject("ZombieLineup");
        SceneManager.MoveGameObjectToScene(root, scene);

        var prefabs = Directory.GetFiles(
                Path.Combine(Directory.GetCurrentDirectory(), "Assets/01_Game/04_Zombies/Assets"),
                "Zombie_*.prefab", SearchOption.AllDirectories)
            .OrderBy(p => Path.GetFileName(p)).ToArray();

        const float spacing = 1.0f;
        var width = (prefabs.Length - 1) * spacing;
        var placed = 0;

        for (var i = 0; i < prefabs.Length; i++)
        {
            var path = prefabs[i].Replace(Directory.GetCurrentDirectory(), string.Empty)
                                  .TrimStart('\\').Replace('\\', '/');
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null)
            {
                sb.AppendLine($"  [SKIP] {path}");
                continue;
            }

            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            go.transform.SetParent(root.transform, false);
            // Facing +Z, so a camera on the -Z side sees their fronts.
            go.transform.SetPositionAndRotation(
                new Vector3(i * spacing - width * 0.5f, 0f, 0f), Quaternion.Euler(0f, 180f, 0f));

            var smr = go.GetComponentInChildren<SkinnedMeshRenderer>(true);
            sb.AppendLine($"  {go.name,-32} x={go.transform.position.x,6:F2}  " +
                          $"mesh={(smr == null || smr.sharedMesh == null ? "<MISSING>" : smr.sharedMesh.name),-8} " +
                          $"mat={(smr == null || smr.sharedMaterial == null ? "<MISSING>" : smr.sharedMaterial.name)}");
            placed++;
        }

        sb.AppendLine($"placed {placed} instance(s) under '{root.name}'");

        // Frame the Scene View on the row, so it is visible the moment the user looks.
        var view = SceneView.lastActiveSceneView;
        if (view != null)
        {
            var pivot = new Vector3(0f, 0.9f, 0f);
            var distance = width * 0.5f / (Mathf.Tan(view.camera.fieldOfView * 0.5f * Mathf.Deg2Rad) *
                                           Mathf.Max(0.2f, view.camera.aspect));
            view.pivot = pivot;
            view.rotation = Quaternion.identity;
            view.size = Mathf.Max(2f, distance * 0.55f);
            view.Repaint();
            sb.AppendLine($"scene view framed on the row (size {view.size:F2})");
        }
        else
        {
            sb.AppendLine("[WARN] no active Scene View to frame");
        }

        EditorSceneManager.MarkSceneDirty(scene);
        var saved = EditorSceneManager.SaveScene(scene);
        sb.AppendLine(saved ? $"SAVED {scene.path}" : "[WARN] scene save returned false");

        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
