// Renders from the OPEN scene's own TestCamera, so the image matches what the Game View shows.
//
// It does not move or reload anything: a temporary camera is dropped in at the TestCamera's pose, used, and
// destroyed, and the scene's dirty flag is then cleared IN MEMORY so looking at it cannot lead to a save prompt.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class RenderOpenSceneCamera
{
    private const string OutFile = "artifacts/scene-camera.png";

    public static string Run()
    {
        var report = new StringBuilder(1024);
        var scene = SceneManager.GetActiveScene();
        report.AppendLine($"active scene '{scene.name}' path='{scene.path}'");

        var source = FindRoot(scene, "TestCamera");
        if (source == null) return report.AppendLine("!! no TestCamera in the active scene").ToString();

        var sourceCamera = source.GetComponent<Camera>();
        report.AppendLine($"TestCamera pos={source.transform.position} euler={source.transform.eulerAngles} " +
                          $"fov={sourceCamera.fieldOfView}");

        var temp = new GameObject("TempCaptureCamera");
        var camera = temp.AddComponent<Camera>();
        camera.CopyFrom(sourceCamera);
        temp.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
        camera.enabled = false;

        const int width = 1280;
        const int height = 720;
        var target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
        target.Create();
        camera.targetTexture = target;
        camera.Render();

        RenderTexture.active = target;
        var image = new Texture2D(width, height, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
        image.Apply();
        RenderTexture.active = null;

        Directory.CreateDirectory("artifacts");
        File.WriteAllBytes(OutFile, image.EncodeToPNG());

        camera.targetTexture = null;
        target.Release();
        Object.DestroyImmediate(target);
        Object.DestroyImmediate(image);
        Object.DestroyImmediate(temp);

        // Looking must not be able to dirty the asset.
        var cleared = Zombera.Editor.SceneDirtiness.ClearForTests("socket scene camera capture");
        report.AppendLine($"wrote {OutFile}; dirty cleared={cleared}");

        return report.ToString();
    }

    private static GameObject FindRoot(Scene scene, string name)
    {
        foreach (var root in scene.GetRootGameObjects())
            if (root.name == name)
                return root;

        return null;
    }
}
