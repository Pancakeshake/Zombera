using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
///     Renders rebuilt zombie prefabs to PNG for visual inspection, without dirtying the open scene.
/// </summary>
/// <remarks>
///     Numbers can confirm a prefab measures 1.70 m with 24 bound joints and still be wrong - a mesh bound to
///     the right skeleton in the wrong rest pose passes every count and looks like a collapsed puppet. So
///     this instantiates each prefab into a THROWAWAY preview scene, lights it, renders it, and destroys
///     everything. It never touches the open scene: this project keeps a ~1.7 GB generated scene open and a
///     stray save is not something to risk on a screenshot.
/// </remarks>
public static class RenderRebuiltZombies
{
    private static readonly string[] Prefabs =
    {
        "Assets/01_Game/04_Zombies/Assets/Zombie_Nurse.prefab",
        "Assets/01_Game/04_Zombies/Assets/Civilian Zombie/Zombie_Civilian_Zombie.prefab",
        "Assets/01_Game/04_Zombies/Assets/Hospital patient/Zombie_Hospital_patient.prefab",
        "Assets/01_Game/04_Zombies/Assets/Military/Zombie_Military.prefab",
    };

    public static string Run()
    {
        var sb = new StringBuilder(2048);
        var outDir = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", "zombie-prefab-render");
        Directory.CreateDirectory(outDir);

        var probeScene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
        GameObject[] instances = null;
        GameObject camObj = null, keyObj = null, fillObj = null;
        RenderTexture rt = null;
        Texture2D tex = null;
        try
        {
            instances = new GameObject[Prefabs.Length];
            for (var i = 0; i < Prefabs.Length; i++)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Prefabs[i]);
                if (prefab == null)
                    continue;
                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, probeScene);
                go.transform.SetPositionAndRotation(new Vector3(i * 1.15f - 1.72f, 0f, 0f),
                                                    Quaternion.Euler(0, 180, 0));
                instances[i] = go;
                sb.AppendLine($"placed {go.name} at {go.transform.position}");
            }

            var cam = new GameObject("cam", typeof(Camera)).GetComponent<Camera>();
            camObj = cam.gameObject;
            cam.fieldOfView = 30f;
            cam.transform.position = new Vector3(0f, 1.05f, -4.6f);
            cam.transform.rotation = Quaternion.Euler(5f, 0f, 0f);
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.08f, 0.08f, 0.10f);

            keyObj = new GameObject("key", typeof(Light));
            var key = keyObj.GetComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.2f;
            keyObj.transform.rotation = Quaternion.Euler(48f, -34f, 0f);

            fillObj = new GameObject("fill", typeof(Light));
            fillObj.GetComponent<Light>().type = LightType.Directional;
            fillObj.GetComponent<Light>().intensity = 0.5f;
            fillObj.transform.rotation = Quaternion.Euler(14f, 150f, 0f);

            rt = new RenderTexture(1200, 620, 24);
            cam.targetTexture = rt;
            cam.Render();

            RenderTexture.active = rt;
            tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = null;

            var path = Path.Combine(outDir, "rebuilt-zombies.png");
            File.WriteAllBytes(path, tex.EncodeToPNG());
            sb.AppendLine($"WROTE {path}");
        }
        finally
        {
            if (camObj != null && camObj.GetComponent<Camera>() != null)
                camObj.GetComponent<Camera>().targetTexture = null;
            if (instances != null)
                foreach (var go in instances.Where(g => g != null))
                    Object.DestroyImmediate(go);
            if (camObj != null) Object.DestroyImmediate(camObj);
            if (keyObj != null) Object.DestroyImmediate(keyObj);
            if (fillObj != null) Object.DestroyImmediate(fillObj);
            if (tex != null) Object.DestroyImmediate(tex);
            if (rt != null) Object.DestroyImmediate(rt);
            UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(probeScene);
        }

        sb.AppendLine($"open scene still '{SceneManager.GetActiveScene().name}' - untouched");
        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
