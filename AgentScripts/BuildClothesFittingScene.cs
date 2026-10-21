// BuildClothesFittingScene.cs
// Creates Assets/00_Scenes/03_Tooling Scenes/Clothes Fitting.unity - the review board for fitted accessories.
//
// IT RUNS AS AN EDITORJOBQUEUE JOB, AND THAT IS NOT OPTIONAL. The first version exposed Run() directly through
// `unity command run_script` and CRASHED THE EDITOR: the command is a pipeline-server request that the server
// awaits, and NewScene(Single) destroys the scene that request is bound to, so the server's continuation threw
// and the process went down ("A crash has been intercepted by the crash handler"). AGENTS.md section 9 states
// this directly - no tool call may do real work on the main thread; scene surgery is queued. A job runs from
// EditorApplication.update with no request in flight, which is the whole difference.
//
// WHY A SCENE AND NOT ANOTHER RENDER JOB. UmaWornPreviewJob already renders a garment to PNG, but it builds a
// throwaway hierarchy and destroys it, so the only artefact is a picture. A persistent scene can be opened and
// judged directly, and it shows the SAME source fitted to BOTH races - which is the question that decides an
// item, because a garment binds to one race's skeleton and not the other (UmaContentContext.SourceRace: male
// and female differ in all 19 bones of a torso garment, and there is no single alignment that serves both).
//
// THE GENERATOR IS NOT WHERE IT LOOKS. Measured: no scene and no prefab in this project contains
// UMAGeneratorBuiltin by name, yet every UMA editor path refuses without one (UmaIconRegenerator.cs:52,
// UmaDressedAvatar.cs:208-210). It lives on a GameObject named "UMA_GLIB" in 03_Tooling Scenes/Quick Play.unity
// as UMA.UMAGenerator - which derives from UMAGeneratorBuiltin, so those `as UMAGeneratorBuiltin` casts
// succeed - and the same object backs UMAContextBase.Instance. So this scene COPIES that object rather than
// constructing one: UmaRaceBodyExporter's header records that AddComponent on a generator NREs deep inside
// TextureProcessPRO "naming neither the generator nor the caller".
//
// THE DIRTY-SCENE GUARD IS NOT DECORATION. NewScene in Single mode discards unsaved edits with no prompt, and
// this project has hit that repeatedly. This refuses instead and names the dirty scene.
//
// Re-runnable: the output is rewritten each time. It is NOT added to build settings - it is an editor review
// surface, not a shipping scene.
using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class BuildClothesFittingScene
{
    private const string OutputPath = "Assets/00_Scenes/03_Tooling Scenes/Clothes Fitting.unity";

    /// <summary>Where the project's real UMA generator + context live. See the file header.</summary>
    private const string GeneratorScenePath = "Assets/00_Scenes/03_Tooling Scenes/Quick Play.unity";
    private const string GeneratorRootName = "UMA_GLIB";

    private const string OutFile = "artifacts/uma-fit/clothes-fitting-scene.txt";
    private const string JobName = "build-clothes-fitting-scene";

    /// <summary>
    ///     Separation between the two bodies, in metres, on EACH of the X and Z axes (they sit on a diagonal).
    ///     0.95 rather than a wider gap because a side camera sees one body nearer and therefore magnified;
    ///     measured at 1.15 the nearer body was pushed past the edge of frame and clipped.
    /// </summary>
    private const float BodySeparation = 0.95f;

    /// <summary>MCP/console entry point: queues the build and returns immediately.</summary>
    public static string Queue()
    {
        if (!EditorJobQueue.TryBegin(JobName, Run, out var error))
            return "refused: " + error;

        return "queued: " + JobName + ". Output: " + OutputPath +
               " (details in artifacts/jobs/last-job.txt, report in " + OutFile + ")";
    }

    private static EditorJobResult Run()
    {
        var sb = new StringBuilder();
        var projectRoot = Path.GetDirectoryName(Application.dataPath) ?? ".";

        try
        {
            if (!GuardOpenScenes(out var guardMessage))
            {
                sb.AppendLine("REFUSED: " + guardMessage);
                Write(projectRoot, sb);
                return EditorJobResult.Failure("refused: " + guardMessage, sb.ToString());
            }

            // ORDER IS LOAD-BEARING: the new scene exists FIRST. NewScene(Single) closes every other open scene,
            // which both discards nothing (the guard above proved them clean) and closes the generator's own
            // scene, so the additive open below cannot collide with an already-open copy of it.
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            sb.AppendLine("created empty scene");

            var generator = CloneGenerator(scene, out var generatorName, out var cloneError);
            if (generator == null)
            {
                // Do not leave the editor stranded on an unnamed scene: reopening the generator's own scene keeps
                // UMA usable for every other tool that needs it, instead of reporting a failure and walking away.
                sb.AppendLine("FAILED: " + cloneError);
                sb.AppendLine("reopening " + GeneratorScenePath + " so the editor is not left on an empty scene");
                EditorSceneManager.OpenScene(GeneratorScenePath, OpenSceneMode.Single);
                Write(projectRoot, sb);
                return EditorJobResult.Failure(cloneError, sb.ToString());
            }

            sb.AppendLine("placed generator '" + generatorName + "' from " + GeneratorScenePath);

            BuildRig(scene, sb);

            EditorSceneManager.MarkSceneDirty(scene);
            var saved = EditorSceneManager.SaveScene(scene, OutputPath);
            sb.AppendLine("saved=" + saved + " path=" + OutputPath);

            Write(projectRoot, sb);

            if (!saved)
                return EditorJobResult.Failure("SaveScene returned false for " + OutputPath, sb.ToString());

            return EditorJobResult.Success("saved " + OutputPath + " (generator='" + generatorName + "')");
        }
        catch (Exception ex)
        {
            sb.AppendLine("EXCEPTION: " + ex);
            Write(projectRoot, sb);
            return EditorJobResult.Failure(ex.GetType().Name + ": " + ex.Message, sb.ToString());
        }
    }

    /// <summary>
    ///     Refuses when any open scene has unsaved changes, because NewScene(Single) would discard them
    ///     silently. A scene with no path (never saved) counts as dirty.
    /// </summary>
    private static bool GuardOpenScenes(out string message)
    {
        message = null;

        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (!scene.isLoaded)
                continue;

            if (scene.isDirty)
            {
                message = "scene '" + scene.name + "' has unsaved changes (path='" + scene.path +
                          "'). Save or discard it first - building the fitting scene opens a new scene in " +
                          "Single mode, which would throw those edits away without prompting.";
                return false;
            }
        }

        return true;
    }

    /// <summary>
    ///     Instantiates the project's UMA generator/context object out of its own scene, so the fitting scene
    ///     inherits a WORKING one instead of a hand-built one.
    /// </summary>
    private static GameObject CloneGenerator(Scene target, out string name, out string error)
    {
        name = null;
        error = null;

        if (!File.Exists(Absolute(GeneratorScenePath)))
        {
            error = "generator source scene missing: " + GeneratorScenePath;
            return null;
        }

        var source = EditorSceneManager.OpenScene(GeneratorScenePath, OpenSceneMode.Additive);
        if (!source.IsValid())
        {
            error = "could not open " + GeneratorScenePath + " additively.";
            return null;
        }

        try
        {
            GameObject subject = null;
            var roots = source.GetRootGameObjects();
            var names = new StringBuilder();

            for (var i = 0; i < roots.Length; i++)
            {
                names.Append(roots[i].name).Append(i == roots.Length - 1 ? string.Empty : ", ");

                // UMA_GLIB is NOT a root - measured, it is nested under one of the [SYSTEMS]-style hubs, so a
                // root-only search reports "missing" for an object that is plainly there.
                var transforms = roots[i].GetComponentsInChildren<Transform>(true);
                for (var t = 0; t < transforms.Length; t++)
                {
                    if (transforms[t].name == GeneratorRootName)
                    {
                        subject = transforms[t].gameObject;
                        break;
                    }
                }

                if (subject != null)
                    break;
            }

            if (subject == null)
            {
                error = "no object named '" + GeneratorRootName + "' anywhere in " + GeneratorScenePath +
                        " (searched roots and all descendants). Roots present: " + names;
                return null;
            }

            var clone = UnityEngine.Object.Instantiate(subject);
            clone.name = subject.name;
            name = clone.name;

            // Park it in the TARGET scene before the source scene closes, or it is destroyed with it.
            SceneManager.MoveGameObjectToScene(clone, target);
            return clone;
        }
        finally
        {
            EditorSceneManager.CloseScene(source, true);
        }
    }

    /// <summary>Cameras on 4 sides, a two-light rig matching the icon scene, a backdrop, and two body anchors.</summary>
    private static void BuildRig(Scene scene, StringBuilder sb)
    {
        var rig = new GameObject("FittingRig");
        SceneManager.MoveGameObjectToScene(rig, scene);
        var rigTransform = rig.transform;

        // --- body anchors: the review board parents a generated avatar under each and applies that race's fit.
        //
        // PLACED ON A Z-DIAGONAL, NOT SIDE BY SIDE ON X, AND THAT IS A MEASURED FIX. Separated only along X,
        // the pair is side-by-side for the front and back cameras but sits directly behind one another for the
        // left and right cameras - measured, the side view rendered the male and almost completely hid the
        // female (only her feet showed). Separating on a diagonal puts a lateral offset on BOTH axes, so all
        // four orthogonal cameras see two distinct bodies. The front/back views keep the same lateral
        // separation as before, so the framing is unchanged.
        CreateAnchor(rigTransform, "MaleAnchor", new Vector3(-BodySeparation, 0f, -BodySeparation));
        CreateAnchor(rigTransform, "FemaleAnchor", new Vector3(BodySeparation, 0f, BodySeparation));
        sb.AppendLine("anchors on a Z-diagonal at (+/-" + BodySeparation.ToString("F2") + ", 0, +/-" +
                      BodySeparation.ToString("F2") + ") so no camera axis runs through both bodies");

        // --- 4 side cameras. UMA avatars face +Z (recorded in UmaWornPreviewJob), so +Z is the FRONT view.
        // 5.5 m rather than 4.6: a side camera looks along X, so the near body sits 0.95 m closer and is
        // magnified by the inverse-square of distance - at 4.6 it ran off the edge of frame.
        const float distance = 5.5f;
        const float height = 1.05f;

        CreateCamera(rigTransform, "Camera_Front", new Vector3(0f, height, distance));
        CreateCamera(rigTransform, "Camera_Back", new Vector3(0f, height, -distance));
        CreateCamera(rigTransform, "Camera_Left", new Vector3(-distance, height, 0f));
        CreateCamera(rigTransform, "Camera_Right", new Vector3(distance, height, 0f));
        sb.AppendLine("4 cameras at distance " + distance.ToString("F1") + ", fov 40, aimed at (0, 1.05, 0)");

        // --- lighting copied from InventoryIconRender.unity's measured values, so the review board reads like
        // the item icons. A different rig would make a fit look different for reasons unrelated to the fit.
        CreateLight(rigTransform, "KeyLight", new Vector3(42f, 324f, 0f), 1.15f, new Color(1f, 0.97f, 0.92f));
        CreateLight(rigTransform, "FillLight", new Vector3(18f, 135f, 0f), 0.35f, new Color(0.85f, 0.90f, 1f));
        sb.AppendLine("2 lights (key 42/324 @1.15, fill 18/135 @0.35) - copied from the icon scene");

        // --- NO BACKDROP, and that is a measured correction rather than an omission.
        // A single backdrop quad can only ever be behind the subjects for ONE camera. Placed at z=-2.2 it was
        // behind the bodies for the front camera and IN FRONT of them for the back camera, which rendered a
        // near-blank image (15 KB against 250 KB for the other views). Four cameras around a group means four
        // directions, so a static backdrop is the wrong tool: each camera's own clear colour already gives a
        // neutral ground, and it is the same tone the backdrop was using.
        sb.AppendLine("no backdrop (4 cameras face 4 ways; camera clear colour is the neutral ground)");
    }

    private static void CreateAnchor(Transform parent, string name, Vector3 localPosition)
    {
        var anchor = new GameObject(name);
        anchor.transform.SetParent(parent, false);
        anchor.transform.localPosition = localPosition;
    }

    private static void CreateCamera(Transform parent, string name, Vector3 position)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.position = position;
        go.transform.LookAt(new Vector3(0f, 1.05f, 0f));

        var camera = go.AddComponent<Camera>();
        // ORTHOGRAPHIC, because this is a measurement view, not a beauty shot. Measured with a perspective
        // camera: the body nearer the camera rendered about 20% larger, which makes it impossible to compare a
        // hat's size across the two races - the whole point of standing them together. With no perspective
        // falloff both bodies render at identical scale at any depth.
        camera.orthographic = true;
        // 1.5 rather than a snug 1.35: at 1.35 the hands sat within ~45 px of the frame edge, so a backpack or
        // a hat brim - the exact things this board exists to judge - would have been clipped.
        camera.orthographicSize = 1.5f;
        camera.nearClipPlane = -10f;
        camera.farClipPlane = 100f;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.13f, 0.13f, 0.15f, 1f);

        // Only one camera may render to the screen at a time; the others stay for on-demand captures.
        var isFront = name == "Camera_Front";
        camera.enabled = isFront;
        camera.depth = isFront ? 0 : -1;
    }

    private static void CreateLight(Transform parent, string name, Vector3 euler, float intensity, Color color)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localRotation = Quaternion.Euler(euler);

        var light = go.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = intensity;
        light.color = color;
    }

    private static string Absolute(string assetPath) =>
        Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".",
            assetPath.Replace('/', Path.DirectorySeparatorChar));

    private static void Write(string projectRoot, StringBuilder sb)
    {
        var outPath = Path.Combine(projectRoot, OutFile.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(outPath) ?? ".");
        File.WriteAllText(outPath, sb.ToString());
    }
}
