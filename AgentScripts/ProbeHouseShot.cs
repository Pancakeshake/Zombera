using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
///     Opens a generated house in a clean scene with its roof, ceilings and props hidden, and captures the
///     Game view from above, so the layout can be LOOKED at.
/// </summary>
/// <remarks>
///     Numbers cannot show whether an opening reads as an arch or as a gap between columns, and that was the
///     user's actual complaint. The roof and ceiling are switched off for the same reason the generator has
///     HideInteriorRoofAndCeilingGroups: they hide the thing being judged.
/// </remarks>
public static class ProbeHouseShot
{
    private const string Prefab =
        "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/6x5/Residential_1_Bedroom_6x5.prefab";

    private const string ScenePath = "Assets/00_Scenes/__ProbeHouseShot.unity";

    public static void Run()
    {
        var report = new System.Text.StringBuilder();

        var source = AssetDatabase.LoadAssetAtPath<GameObject>(Prefab);
        if (source == null)
        {
            File.WriteAllText("artifacts/probe-houshot.txt", "prefab not found: " + Prefab);
            return;
        }

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        _ = scene;

        var instance = (GameObject)PrefabUtility.InstantiatePrefab(source);
        instance.transform.position = Vector3.zero;

        var hidden = 0;
        foreach (var t in instance.GetComponentsInChildren<Transform>(true))
        {
            var n = t.name;
            var hide = n.IndexOf("Roof", System.StringComparison.OrdinalIgnoreCase) >= 0
                       || n.IndexOf("Ceiling", System.StringComparison.OrdinalIgnoreCase) >= 0
                       || n.IndexOf("Prop", System.StringComparison.OrdinalIgnoreCase) >= 0;
            if (!hide || !t.gameObject.activeSelf) continue;

            t.gameObject.SetActive(false);
            hidden++;
        }

        report.AppendLine("hiddenGroups=" + hidden);

        foreach (var r in instance.GetComponentsInChildren<Renderer>(true))
        {
            var b = r.bounds;
            report.AppendLine("  bounds " + r.transform.root.name + " x[" + b.min.x.ToString("0.0") + ".." +
                              b.max.x.ToString("0.0") + "] y[" + b.min.y.ToString("0.0") + ".." +
                              b.max.y.ToString("0.0") + "] z[" + b.min.z.ToString("0.0") + ".." +
                              b.max.z.ToString("0.0") + "]");
            break;
        }

        var bounds = new Bounds(instance.transform.position, Vector3.one);
        var first = true;
        foreach (var r in instance.GetComponentsInChildren<Renderer>(true))
        {
            if (first)
            {
                bounds = r.bounds;
                first = false;
            }
            else
            {
                bounds.Encapsulate(r.bounds);
            }
        }

        var centre = bounds.center;
        var extent = Mathf.Max(bounds.extents.x, bounds.extents.z);

        var camGo = new GameObject("ProbeCam");
        var cam = camGo.AddComponent<Camera>();
        cam.orthographic = true;
        cam.orthographicSize = extent * 1.15f;
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = 200f;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.08f, 0.09f, 0.11f);
        camGo.transform.position = new Vector3(centre.x, bounds.max.y + 40f, centre.z);
        camGo.transform.rotation = Quaternion.Euler(90f, 0f, 0f);

        report.AppendLine("bounds centre=" + centre + " extent=" + extent.ToString("0.0"));
        File.WriteAllText("artifacts/probe-houshot.txt", report.ToString());

        EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(), ScenePath);
        Debug.Log("ProbeHouseShot built scene " + ScenePath + " and camera at " + camGo.transform.position);
    }
}
