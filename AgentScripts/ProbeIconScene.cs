// ProbeIconScene.cs
// Read-only inspection of the tooling scene that already owns a WORKING UMA generator, so the Clothes
// Fitting scene can copy that rig instead of hand-building one.
//
// WHY THIS MATTERS: UmaDressedAvatar and UmaWornPreviewJob both locate a UMAGeneratorBuiltin in the OPEN
// scene, and the repo already established that a hand-built generator fails - UmaRaceBodyExporter's header
// records that AddComponent on a generator NREs inside TextureProcessPRO "naming neither the generator nor
// the caller". So the fitting scene has to inherit the real, wired instance.
//
// Opens the scene ADDITIVELY (the current scene is left alone), dumps the hierarchy and every UMA-relevant
// component, then closes it again. Writes artifacts/uma-fit/icon-scene-probe.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class ProbeIconScene
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/InventoryIconRender.unity";
    private const string OutFile = "artifacts/uma-fit/icon-scene-probe.txt";

    public static string Run()
    {
        var sb = new StringBuilder();
        var projectRoot = Path.GetDirectoryName(Application.dataPath) ?? ".";
        var outPath = Path.Combine(projectRoot, OutFile.Replace('/', Path.DirectorySeparatorChar));
        var summary = "unknown";

        try
        {
            summary = Dump(sb);
        }
        catch (Exception ex)
        {
            sb.AppendLine("EXCEPTION: " + ex);
            summary = "EXCEPTION: " + ex.GetType().Name + ": " + ex.Message;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(outPath) ?? ".");
        File.WriteAllText(outPath, sb.ToString());
        return summary + " -> wrote " + OutFile;
    }

    private static string Dump(StringBuilder sb)
    {
        sb.AppendLine("=== " + ScenePath + " ===");

        if (!File.Exists(Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", ScenePath)))
        {
            sb.AppendLine("  MISSING on disk");
            return "scene missing";
        }

        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
        if (!scene.IsValid())
        {
            sb.AppendLine("  OpenScene returned an invalid scene");
            return "invalid scene";
        }

        try
        {
            sb.AppendLine("  name=" + scene.name + " path=" + scene.path + " rootCount=" + scene.rootCount);
            sb.AppendLine();

            var roots = scene.GetRootGameObjects();
            for (var i = 0; i < roots.Length; i++)
                DumpTransform(sb, roots[i].transform, 1);

            sb.AppendLine();
            sb.AppendLine("=== UMA-relevant components in this scene ===");
            var found = 0;
            var all = scene.GetRootGameObjects();
            for (var i = 0; i < all.Length; i++)
            {
                var behaviours = all[i].GetComponentsInChildren<Component>(true);
                for (var c = 0; c < behaviours.Length; c++)
                {
                    var component = behaviours[c];
                    if (component == null)
                        continue;

                    var type = component.GetType();
                    var full = type.FullName ?? type.Name;
                    if (!IsRelevant(full))
                        continue;

                    found++;
                    sb.AppendLine("  " + TransformPath(component.transform) + "  <-  " + full);
                }
            }

            sb.AppendLine("  total=" + found);

            // Cameras and lights are what the fitting scene has to reproduce, so list them explicitly.
            sb.AppendLine();
            sb.AppendLine("=== cameras / lights (framing the initial rig) ===");
            for (var i = 0; i < all.Length; i++)
            {
                var cameras = all[i].GetComponentsInChildren<Camera>(true);
                for (var c = 0; c < cameras.Length; c++)
                {
                    var cam = cameras[c];
                    sb.AppendLine("  Camera " + cam.name + " at " + TransformPath(cam.transform) +
                                  " pos=" + F3(cam.transform.position) +
                                  " rot=" + F3(cam.transform.eulerAngles) +
                                  " fov=" + cam.fieldOfView.ToString("F1") +
                                  " clear=" + cam.clearFlags + " enabled=" + cam.enabled);
                }

                var lights = all[i].GetComponentsInChildren<Light>(true);
                for (var l = 0; l < lights.Length; l++)
                {
                    var light = lights[l];
                    sb.AppendLine("  Light " + light.name + " type=" + light.type +
                                  " intensity=" + light.intensity.ToString("F2") +
                                  " rot=" + F3(light.transform.eulerAngles) +
                                  " pos=" + F3(light.transform.position));
                }
            }
        }
        finally
        {
            EditorSceneManager.CloseScene(scene, true);
        }

        return "dumped";
    }

    private static bool IsRelevant(string fullName)
    {
        return fullName.StartsWith("UMA.", StringComparison.Ordinal) ||
               fullName.IndexOf("UMAGenerator", StringComparison.Ordinal) >= 0 ||
               fullName.IndexOf("DynamicCharacterAvatar", StringComparison.Ordinal) >= 0 ||
               fullName.IndexOf("UmaGlobalLibraryService", StringComparison.Ordinal) >= 0 ||
               fullName.IndexOf("AnimationController", StringComparison.Ordinal) >= 0;
    }

    private static void DumpTransform(StringBuilder sb, Transform transform, int depth)
    {
        var type = transform.GetType();
        sb.AppendLine(new string(' ', depth * 2) + transform.name +
                      "  components=[" + Count(transform) + "]  active=" + transform.gameObject.activeSelf);

        for (var i = 0; i < transform.childCount; i++)
            DumpTransform(sb, transform.GetChild(i), depth + 1);

        if (depth > 6)
            sb.AppendLine(new string(' ', depth * 2) + "... deeper children elided");
    }

    private static int Count(Transform transform)
    {
        var components = transform.gameObject.GetComponents<Component>();
        var n = 0;
        for (var i = 0; i < components.Length; i++)
            if (components[i] != null)
                n++;
        return n;
    }

    private static string TransformPath(Transform transform)
    {
        var path = transform.name;
        var current = transform.parent;
        var guard = 0;
        while (current != null && guard++ < 12)
        {
            path = current.name + "/" + path;
            current = current.parent;
        }

        return path;
    }

    private static string F3(Vector3 v) =>
        "(" + v.x.ToString("F2") + ", " + v.y.ToString("F2") + ", " + v.z.ToString("F2") + ")";
}
