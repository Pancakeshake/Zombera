// ClothesFittingBoard.cs
// Drives the Clothes Fitting review board: spawns the male and female UMA bodies on the scene's anchors and
// captures all four side cameras to PNG.
//
// WHY THE BARE BODIES FIRST. The four-camera rig cannot be trusted until something is standing in it, and the
// bare pair is the thing every later fit is judged AGAINST - scale, height, shoulder width, where a hat should
// sit. Building the baseline first means a fitted accessory later has a reference in the same frame, which is
// the same lesson the repo already learned with garments: a control in the same frame is the only way to tell
// "wrong" from "different".
//
// IT RUNS AS AN EDITORJOBQUEUE JOB. Building two UMA avatars is real work - several seconds of mesh combining -
// and AGENTS.md section 9 forbids doing that inside a tool call. The first attempt at scene work here went
// through `run_script` directly and CRASHED the editor, so this takes the queued path from the start.
//
// WHO BUILDS THE AVATAR. UmaDressedAvatar.Build, the same helper the icon capture and the worn-preview job
// use, so the board cannot drift from the pipeline. It requires a UMAGeneratorBuiltin in the OPEN scene; the
// Clothes Fitting scene carries one (UMA_GLIB, copied from Quick Play) and refuses otherwise.
//
// THE CAMERAS ARE THE SCENE'S OWN, and that is deliberate: the point of four cameras on four sides is that the
// thing you look at in the editor is produced by the same rig that produced the images.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class ClothesFittingBoard
{
    private const string SceneName = "Clothes Fitting";
    private const string MaleAnchorName = "MaleAnchor";
    private const string FemaleAnchorName = "FemaleAnchor";

    private const string CameraFront = "Camera_Front";
    private const string CameraBack = "Camera_Back";
    private const string CameraLeft = "Camera_Left";
    private const string CameraRight = "Camera_Right";

    private const string ReportRelative = "artifacts/uma-fit/fitting-board.txt";
    private const string ImageRelativeDir = "artifacts/uma-fit";
    private const string JobName = "clothes-fitting-board";

    private const int Width = 1024;
    private const int Height = 1024;

    private static readonly string[] Races = { "HumanMale", "HumanFemale" };
    private static readonly string[] CameraNames = { CameraFront, CameraBack, CameraLeft, CameraRight };

    /// <summary>MCP/console entry point: queues the capture and returns immediately.</summary>
    public static string Queue()
    {
        if (!EditorJobQueue.TryBegin(JobName, Run, out var error))
            return "refused: " + error;

        return "queued: " + JobName + ". Images: " + ImageRelativeDir + "/board-*.png";
    }

    private static EditorJobResult Run()
    {
        var sb = new StringBuilder();
        var projectRoot = Path.GetDirectoryName(Application.dataPath) ?? ".";
        var spawned = new List<GameObject>();
        var tempRoot = new GameObject("~ClothesFittingBoard");
        tempRoot.hideFlags = HideFlags.DontSave;

        try
        {
            if (!TryFindAnchors(out var maleAnchor, out var femaleAnchor, out var anchorError))
            {
                sb.AppendLine("FAILED: " + anchorError);
                Write(projectRoot, sb);
                return EditorJobResult.Failure(anchorError, sb.ToString());
            }

            var generator = UnityEngine.Object.FindFirstObjectByType<UMAGeneratorBase>(
                FindObjectsInactive.Include) as UMAGeneratorBuiltin;
            if (generator == null)
            {
                const string noGenerator =
                    "no UMAGeneratorBuiltin in the open scene. Open the Clothes Fitting scene first - it " +
                    "carries UMA_GLIB copied from Quick Play specifically so this works.";
                sb.AppendLine("FAILED: " + noGenerator);
                Write(projectRoot, sb);
                return EditorJobResult.Failure(noGenerator, sb.ToString());
            }

            sb.AppendLine("scene='" + SceneManager.GetActiveScene().name + "' generator='" + generator.name + "'");

            var anchors = new[] { maleAnchor, femaleAnchor };
            var images = new List<string>();
            var imageBytes = new List<long>();

            for (var r = 0; r < Races.Length; r++)
            {
                var race = Races[r];
                var avatar = UmaDressedAvatar.Build(anchors[r], race, race, null, generator);
                if (avatar == null)
                {
                    var fail = "failed to build the " + race + " body.";
                    sb.AppendLine("FAILED: " + fail);
                    Write(projectRoot, sb);
                    return EditorJobResult.Failure(fail, sb.ToString());
                }

                spawned.Add(avatar);
                // Print the FULL anchor position, not just x: the anchors sit on a Z-diagonal, so an x-only
                // report reads as unchanged when the layout has in fact moved.
                sb.AppendLine(race + ": built on anchor '" + anchors[r].name + "' at " +
                              F3(anchors[r].position));

                // The renderers read back only once generation has completed, which GenerateSingleUMA does
                // synchronously - so bounds here are the real merged-body bounds, not a placeholder.
                if (TryMeasure(avatar, out var height, out var widthZ))
                {
                    sb.AppendLine("  height=" + height.ToString("F3") + " m  depth=" + widthZ.ToString("F3") + " m");
                }
                else
                {
                    sb.AppendLine("  WARNING no skinned renderer bounds (nothing to measure)");
                }
            }

            Directory.CreateDirectory(Path.Combine(projectRoot,
                ImageRelativeDir.Replace('/', Path.DirectorySeparatorChar)));

            for (var c = 0; c < CameraNames.Length; c++)
            {
                var image = CaptureView(projectRoot, CameraNames[c], out var captureError, out var bytes);
                if (image == null)
                {
                    sb.AppendLine("  camera '" + CameraNames[c] + "' failed: " + captureError);
                    continue;
                }

                images.Add(image);
                imageBytes.Add(bytes);
                sb.AppendLine("wrote " + image + "  (" + (bytes / 1024) + " KB)");
            }

            // A BLANK VIEW IS A FAILED VIEW, and a PNG's size says so cheaply. Measured cause: a backdrop quad
            // that was behind the bodies for the front camera but in front of them for the back camera, which
            // produced a 15 KB image against 250 KB for the others - and still reported "4/4 captured".
            if (imageBytes.Count > 1)
            {
                var largest = 0L;
                for (var i = 0; i < imageBytes.Count; i++)
                    if (imageBytes[i] > largest)
                        largest = imageBytes[i];

                for (var i = 0; i < imageBytes.Count; i++)
                {
                    if (largest <= 0 || imageBytes[i] * 4L >= largest)
                        continue;

                    sb.AppendLine("WARNING view '" + images[i] + "' is " + (imageBytes[i] / 1024) +
                                  " KB against a largest of " + (largest / 1024) +
                                  " KB - it is probably mostly empty (something occluding, or nothing in frame).");
                }
            }

            Write(projectRoot, sb);

            if (images.Count == 0)
                return EditorJobResult.Failure("no camera produced an image", sb.ToString());

            return EditorJobResult.Success("captured " + images.Count + "/" + CameraNames.Length +
                                           " view(s) of the bare " + string.Join(" + ", Races));
        }
        catch (Exception ex)
        {
            sb.AppendLine("EXCEPTION: " + ex);
            Write(projectRoot, sb);
            return EditorJobResult.Failure(ex.GetType().Name + ": " + ex.Message, sb.ToString());
        }
        finally
        {
            // The board is a VIEW, not a saved scene: the avatars are generated artefacts and would otherwise
            // leave the scene dirty and re-generate on every open.
            for (var i = 0; i < spawned.Count; i++)
                if (spawned[i] != null)
                    UnityEngine.Object.DestroyImmediate(spawned[i]);

            UnityEngine.Object.DestroyImmediate(tempRoot);
        }
    }

    /// <summary>
    ///     Locates the two anchors in the OPEN scene. Refuses when the active scene is not the board, because
    ///     spawning bodies into some other scene is how you end up debugging the wrong thing.
    /// </summary>
    private static bool TryFindAnchors(out Transform male, out Transform female, out string error)
    {
        male = null;
        female = null;
        error = null;

        var active = SceneManager.GetActiveScene();
        if (active.name != SceneName)
        {
            error = "the active scene is '" + active.name + "', not '" + SceneName + "'. Open " +
                    "Assets/00_Scenes/03_Tooling Scenes/" + SceneName + ".unity first.";
            return false;
        }

        var roots = active.GetRootGameObjects();
        for (var i = 0; i < roots.Length; i++)
        {
            var transforms = roots[i].GetComponentsInChildren<Transform>(true);
            for (var t = 0; t < transforms.Length; t++)
            {
                var name = transforms[t].name;
                if (name == MaleAnchorName) male = transforms[t];
                else if (name == FemaleAnchorName) female = transforms[t];
            }
        }

        if (male == null || female == null)
        {
            error = "anchor(s) missing: " + (male == null ? MaleAnchorName + " " : string.Empty) +
                    (female == null ? FemaleAnchorName : string.Empty) +
                    ". Rebuild the scene with BuildClothesFittingScene.Queue().";
            return false;
        }

        return true;
    }

    private static bool TryMeasure(GameObject avatar, out float height, out float depth)
    {
        height = 0f;
        depth = 0f;

        var renderers = avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        var has = false;
        var bounds = new Bounds();

        for (var i = 0; i < renderers.Length; i++)
        {
            var renderer = renderers[i];
            if (renderer == null || renderer.sharedMesh == null)
                continue;

            // renderer.bounds is LOCAL; transform its 8 corners so the avatar's own scale/rotation is honoured.
            var local = renderer.bounds;
            for (var corner = 0; corner < 8; corner++)
            {
                var point = new Vector3(
                    local.center.x + ((corner & 1) == 0 ? -local.extents.x : local.extents.x),
                    local.center.y + ((corner & 2) == 0 ? -local.extents.y : local.extents.y),
                    local.center.z + ((corner & 4) == 0 ? -local.extents.z : local.extents.z));
                var world = renderer.transform.TransformPoint(point);
                if (!has) { bounds = new Bounds(world, Vector3.zero); has = true; }
                else bounds.Encapsulate(world);
            }
        }

        if (!has)
            return false;

        height = bounds.size.y;
        depth = bounds.size.z;
        return true;
    }

    /// <summary>Renders one of the scene's own cameras to a PNG and returns the path, or null with a reason.</summary>
    private static string CaptureView(string projectRoot, string cameraName, out string error, out long bytes)
    {
        error = null;
        bytes = 0;

        var camera = FindCamera(cameraName);
        if (camera == null)
        {
            error = "no camera named '" + cameraName + "' in the open scene.";
            return null;
        }

        var previousActive = RenderTexture.active;
        var wasEnabled = camera.enabled;
        var target = RenderTexture.GetTemporary(Width, Height, 24, RenderTextureFormat.ARGB32);
        var texture = new Texture2D(Width, Height, TextureFormat.RGB24, false);

        try
        {
            // Only the front camera is left enabled in the saved scene so the editor view is not a hall of
            // mirrors; the rest render on demand here.
            camera.enabled = true;
            camera.targetTexture = target;
            camera.Render();

            RenderTexture.active = target;
            texture.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
            texture.Apply();

            var path = Path.Combine(projectRoot, ImageRelativeDir.Replace('/', Path.DirectorySeparatorChar),
                "board-" + cameraName.Replace("Camera_", string.Empty).ToLowerInvariant() + ".png");
            File.WriteAllBytes(path, texture.EncodeToPNG());
            bytes = new FileInfo(path).Length;
            return path;
        }
        catch (Exception ex)
        {
            error = ex.GetType().Name + ": " + ex.Message;
            return null;
        }
        finally
        {
            camera.targetTexture = null;
            camera.enabled = wasEnabled;
            RenderTexture.active = previousActive;
            RenderTexture.ReleaseTemporary(target);
            UnityEngine.Object.DestroyImmediate(texture);
        }
    }

    private static Camera FindCamera(string name)
    {
        var scene = SceneManager.GetActiveScene();
        var roots = scene.GetRootGameObjects();
        for (var i = 0; i < roots.Length; i++)
        {
            var cameras = roots[i].GetComponentsInChildren<Camera>(true);
            for (var c = 0; c < cameras.Length; c++)
                if (cameras[c].name == name)
                    return cameras[c];
        }

        return null;
    }

    private static void Write(string projectRoot, StringBuilder sb)
    {
        var path = Path.Combine(projectRoot, ReportRelative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        File.WriteAllText(path, sb.ToString());
    }

    private static string F3(Vector3 v) =>
        "(" + v.x.ToString("F2") + ", " + v.y.ToString("F2") + ", " + v.z.ToString("F2") + ")";
}
