// Builds the socket-snap test scene that places these two cabinets at random and joins them ONLY by sockets, so
// the socket convention can be looked at. Nothing about the join is hardcoded: the run's length decides how many
// cabinets fit, each cabinet is chosen at random, and every cabinet after the first is positioned by mating its
// LEFT socket onto its neighbour's RIGHT socket.
//
// Four runs go on the four walls of a square room, at four different yaws, because a socket mate that only works
// along one world axis would pass a single-wall test and fail a real kitchen.
//
// THE CABINETS FACE LOCAL -Z. Their door mesh is the slab at the min-Z end, so the room normal has to be put on
// the cabinet's -Z, not its +Z. Pointing +Z into the room — the obvious reading of "a prop faces +Z" — seats
// every run with its doors against the plaster, which is exactly the symptom this scene exists to catch.
//
// BUILT IN PLACE, and that is not a stylistic choice. Saving a SEPARATE scene over the target path fails
// whenever that path is already loaded — SaveScene returns false and the rebuild reports the new build while the
// OLD file stays on disk. Closing the loaded scene first does not fix it either, because Unity refuses to close
// the LAST loaded scene, and it also refuses to create a scene additively while an untitled one is unsaved. So:
// open the target, clear it, build into it, and save the scene that is already open, which always works.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.BuildingSystem;

public static class BuildKitchenSocketSnapTest
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/KitchenSocketSnapTest.unity";
    private const string OutFile = "artifacts/kitchen-socket-test.txt";

    /// <summary>Fixed seed: the layout is random but reproducible, so a report can be re-checked.</summary>
    private const int Seed = 20260214;

    private const float RoomHalf = 3f;
    private const float WallThickness = 0.1f;
    private const float ShortestRun = 1.2f;
    private const float LongestRun = 2.6f;

    private static readonly string[] CabinetPaths =
    {
        "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/CabinetBase_A01 Variant.prefab",
        "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/CabinetBase_A02 Variant.prefab",
    };

    /// <summary>Wall normal, pointing INTO the room. The run direction is derived from the rotation, not listed.</summary>
    private static readonly Vector3[] WallNormals =
    {
        new(0f, 0f, 1f),   // wall at -Z
        new(-1f, 0f, 0f),  // wall at +X
        new(0f, 0f, -1f),  // wall at +Z
        new(1f, 0f, 0f),   // wall at -X
    };

    public static string Run()
    {
        var prefabs = new GameObject[CabinetPaths.Length];
        for (var i = 0; i < CabinetPaths.Length; i++)
        {
            prefabs[i] = AssetDatabase.LoadAssetAtPath<GameObject>(CabinetPaths[i]);
            if (prefabs[i] == null) return "!! missing prefab " + CabinetPaths[i];
        }

        // Opening in Single mode discards whatever is open, so refuse outright rather than destroy work.
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var open = SceneManager.GetSceneAt(i);
            if (!open.isDirty) continue;
            return $"!! '{open.name}' has unsaved changes. Save or close it, then rebuild — this would " +
                   "otherwise discard them.";
        }

        if (!File.Exists(ScenePath)) return "!! scene asset missing at " + ScenePath;
        if (!AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath))
            return "!! " + ScenePath + " is not a scene asset";

        var report = new StringBuilder(4096);
        var random = new System.Random(Seed);

        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        SceneManager.SetActiveScene(scene);

        foreach (var root in scene.GetRootGameObjects())
            Object.DestroyImmediate(root);

        BuildShell(scene);

        var runs = new GameObject("KitchenRuns");
        SceneManager.MoveGameObjectToScene(runs, scene);

        report.AppendLine($"seed={Seed}  roomInnerHalf={RoomHalf}  runs=4");
        report.AppendLine();

        var totalJoints = 0;
        var worstSocketGap = 0f;
        var minJointOverlap = float.MaxValue;
        var maxJointOverlap = float.MinValue;
        var worstFacingError = 0f;
        var worstBackOffWall = 0f;

        for (var wall = 0; wall < 4; wall++)
        {
            var runLength = Mathf.Lerp(ShortestRun, LongestRun, (float)random.NextDouble());
            var picks = PickCabinets(prefabs, runLength, random, out var actualLength);

            var normal = WallNormals[wall];
            var wallPoint = -normal * RoomHalf;

            // The cabinet's FRONT is -Z, so -Z must point into the room along the wall normal.
            var rotation = Quaternion.LookRotation(-normal, Vector3.up);
            var direction = rotation * Vector3.right;

            var container = new GameObject($"Run{wall}_{picks.Count}x");
            container.transform.SetParent(runs.transform, false);

            // The run is centred on the wall, so its left end is half the ACTUAL length back along d.
            var cursor = wallPoint + direction * (-actualLength * 0.5f);

            report.AppendLine($"RUN {wall}: targetLength={runLength:F3} actualLength={actualLength:F3} " +
                              $"count={picks.Count} dir={direction} wallPoint={wallPoint}");
            report.AppendLine($"  composition: {Composition(picks)}");

            GameObject previous = null;

            for (var i = 0; i < picks.Count; i++)
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(picks[i], scene);
                instance.name = $"Cab_{wall}_{i:D2}_{picks[i].name.Replace(" Variant", string.Empty)}";
                instance.transform.SetParent(container.transform, false);

                if (previous == null)
                {
                    // First piece: anchored to the wall by its own LEFT socket, which sits on the back and
                    // floor datums, so this also sets the piece on the floor and against the wall.
                    if (!PropSnapSockets.TryPlaceSocketAt(instance.transform, PropSnapSockets.SocketLeft,
                            cursor, rotation))
                        return "!! could not place first socket on run " + wall;
                }
                else
                {
                    var target = PropSnapSockets.FindSocket(previous.transform, PropSnapSockets.SocketRight);
                    if (target == null) return "!! previous cabinet has no right socket";

                    if (!PropSnapSockets.TryMateTo(instance.transform, PropSnapSockets.SocketLeft, target))
                        return "!! mate failed on run " + wall;

                    totalJoints++;
                    var joint = MeasureJoint(previous, instance, direction);
                    worstSocketGap = Mathf.Max(worstSocketGap, joint.SocketGap);
                    minJointOverlap = Mathf.Min(minJointOverlap, joint.GeometryGap);
                    maxJointOverlap = Mathf.Max(maxJointOverlap, joint.GeometryGap);
                    worstFacingError = Mathf.Max(worstFacingError, joint.FacingError);

                    report.AppendLine(
                        $"  joint {i - 1}->{i}: socketGap={joint.SocketGap * 1000f:F4} mm  " +
                        $"overlap={-joint.GeometryGap * 1000f:F3} mm  facingError={joint.FacingError:F4} deg");
                }

                worstBackOffWall = Mathf.Max(worstBackOffWall, DistanceOffWall(instance, wallPoint, normal));
                previous = instance;
            }

            report.AppendLine($"  back socket furthest off the wall: " +
                              $"{DistanceOffWall(container, wallPoint, normal) * 1000f:F3} mm");
            report.AppendLine();
        }

        AddCameraAndLight(scene);

        report.AppendLine("=== WORST ACROSS ALL RUNS ===");
        report.AppendLine($"joints={totalJoints}");
        report.AppendLine($"worst socket gap     = {worstSocketGap * 1000f:F4} mm   (mate accuracy)");
        report.AppendLine($"joint overlap        = {-maxJointOverlap * 1000f:F3} .. {-minJointOverlap * 1000f:F3} mm   " +
                          "(interpenetration; run-axis sockets are inset 5 mm each for 10.000 mm)");
        report.AppendLine($"worst facing error   = {worstFacingError:F5} deg");
        report.AppendLine($"worst back off wall  = {worstBackOffWall * 1000f:F3} mm   " +
                          "(all three sockets share the back plane)");

        EditorSceneManager.MarkSceneDirty(scene);
        var saved = EditorSceneManager.SaveScene(scene);
        report.AppendLine();
        report.AppendLine($"scene saved={saved} path={scene.path} objects={scene.rootCount}");

        Selection.activeGameObject = runs;
        SceneView.lastActiveSceneView?.FrameSelected();

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }

    /// <summary>
    ///     How far a cabinet's BACK socket sits off the wall face. The socket shares the back plane with Left
    ///     and Right, so a run seated by those should put Back exactly on the plaster — which is what makes Back
    ///     usable on its own for a single piece.
    /// </summary>
    private static float DistanceOffWall(GameObject cabinet, Vector3 wallPoint, Vector3 normal)
    {
        var back = PropSnapSockets.FindSocket(cabinet.transform, PropSnapSockets.SocketBack);
        if (back == null) return float.NaN;
        return Mathf.Abs(Vector3.Dot(back.position - wallPoint, normal));
    }

    private static float DistanceOffWall(Transform container, Vector3 wallPoint, Vector3 normal)
    {
        var worst = 0f;
        for (var i = 0; i < container.childCount; i++)
            worst = Mathf.Max(worst, DistanceOffWall(container.GetChild(i).gameObject, wallPoint, normal));

        return worst;
    }

    /// <summary>
    ///     Greedily fills the run from randomly chosen cabinets until the next one would not fit. Returns the
    ///     chosen prefabs and the length they actually add up to — which is what the run is then built to.
    /// </summary>
    private static List<GameObject> PickCabinets(GameObject[] prefabs, float runLength,
        System.Random random, out float actualLength)
    {
        var picks = new List<GameObject>(8);
        actualLength = 0f;

        for (var guard = 0; guard < 64; guard++)
        {
            var candidate = prefabs[random.Next(prefabs.Length)];
            if (!PropSnapSockets.TryGetRunPitch(candidate.transform, out var pitch)) break;
            if (actualLength + pitch > runLength + 0.001f) break;

            picks.Add(candidate);
            actualLength += pitch;
        }

        if (picks.Count == 0 && prefabs.Length > 0)
        {
            picks.Add(prefabs[0]);
            PropSnapSockets.TryGetRunPitch(prefabs[0].transform, out actualLength);
        }

        return picks;
    }

    private static string Composition(List<GameObject> picks)
    {
        var counts = new Dictionary<string, int>();
        foreach (var pick in picks)
        {
            counts.TryGetValue(pick.name, out var n);
            counts[pick.name] = n + 1;
        }

        var sb = new StringBuilder();
        foreach (var pair in counts) sb.Append(pair.Key).Append('×').Append(pair.Value).Append("  ");
        return sb.ToString().TrimEnd();
    }

    private readonly struct Joint
    {
        public readonly float SocketGap;
        public readonly float GeometryGap;
        public readonly float FacingError;

        public Joint(float socketGap, float geometryGap, float facingError)
        {
            SocketGap = socketGap;
            GeometryGap = geometryGap;
            FacingError = facingError;
        }
    }

    /// <summary>
    ///     Two independent checks on one joint. The socket gap proves the mate maths landed the sockets on top
    ///     of each other; the geometry gap proves the CARCASSES are actually interpenetrating, which is the
    ///     thing the eye would catch and the sockets alone would not.
    /// </summary>
    private static Joint MeasureJoint(GameObject previous, GameObject next, Vector3 direction)
    {
        var rightSocket = PropSnapSockets.FindSocket(previous.transform, PropSnapSockets.SocketRight);
        var leftSocket = PropSnapSockets.FindSocket(next.transform, PropSnapSockets.SocketLeft);

        var socketGap = Vector3.Distance(rightSocket.position, leftSocket.position);
        var facingError = Mathf.Abs(180f - Vector3.Angle(rightSocket.forward, leftSocket.forward));

        var geometryGap = 0f;
        if (TryGetExtentAlong(previous, direction, out _, out var previousMax) &&
            TryGetExtentAlong(next, direction, out var nextMin, out _))
            geometryGap = nextMin - previousMax;

        return new Joint(socketGap, geometryGap, facingError);
    }

    /// <summary>
    ///     Exact extent of a prop along an arbitrary axis. The ORIENTED local bounds are walked through each
    ///     renderer's own matrix, so a prop turned away from the world axes measures its true depth rather than
    ///     the inflated extent of a world-space AABB — which is what makes the overlap number trustworthy on
    ///     the rotated runs.
    /// </summary>
    private static bool TryGetExtentAlong(GameObject root, Vector3 axis, out float min, out float max)
    {
        min = float.MaxValue;
        max = float.MinValue;

        var renderers = root.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) return false;

        foreach (var renderer in renderers)
        {
            var local = renderer.localBounds;
            var toWorld = renderer.transform.localToWorldMatrix;

            for (var corner = 0; corner < 8; corner++)
            {
                var point = new Vector3(
                    (corner & 1) == 0 ? local.min.x : local.max.x,
                    (corner & 2) == 0 ? local.min.y : local.max.y,
                    (corner & 4) == 0 ? local.min.z : local.max.z);

                var along = Vector3.Dot(toWorld.MultiplyPoint3x4(point), axis);
                if (along < min) min = along;
                if (along > max) max = along;
            }
        }

        return true;
    }

    /// <summary>
    ///     Floor plus four walls. Each wall is placed from ITS OWN normal, so wall i backs run i — an earlier
    ///     version offset the slab along the inward normal, which put wall i on the opposite side of the room
    ///     from its own run and only worked because slabs existed on all four sides anyway.
    /// </summary>
    private static void BuildShell(Scene scene)
    {
        var span = RoomHalf * 2f;

        Slab(scene, "Floor", new Vector3(0f, -0.05f, 0f), new Vector3(span, 0.1f, span));

        for (var wall = 0; wall < 4; wall++)
        {
            var normal = WallNormals[wall];
            var size = Mathf.Abs(normal.x) > 0.5f
                ? new Vector3(WallThickness, 3f, span)
                : new Vector3(span, 3f, WallThickness);

            // Inner face exactly on the wall line, slab thickness taken OUTWARD from it.
            var centre = -normal * (RoomHalf + WallThickness * 0.5f) + Vector3.up * 1.5f;
            Slab(scene, $"Wall_{wall}", centre, size);
        }
    }

    private static void Slab(Scene scene, string name, Vector3 position, Vector3 size)
    {
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.name = name;
        cube.transform.position = position;
        cube.transform.localScale = size;
        SceneManager.MoveGameObjectToScene(cube, scene);
    }

    /// <summary>
    ///     Adds the scene's own camera and lights.
    /// </summary>
    /// <remarks>
    ///     THE CAMERA GOES INSIDE THE ROOM. It was first parked at z = -8.5, which is 5.5 m behind a wall that
    ///     spans the whole room, so opening this scene and looking through the Game View showed the OUTSIDE of a
    ///     grey box. A corner eye inside the room sees the two far runs and reads as a kitchen.
    /// </remarks>
    private static void AddCameraAndLight(Scene scene)
    {
        var eye = new Vector3(2.35f, 2.45f, 2.35f);
        var look = new Vector3(-0.90f, 0.30f, -0.90f);

        var cameraObject = new GameObject("TestCamera");
        SceneManager.MoveGameObjectToScene(cameraObject, scene);
        var camera = cameraObject.AddComponent<Camera>();
        cameraObject.tag = "MainCamera";
        camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(look - eye, Vector3.up));
        camera.fieldOfView = 70f;
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 200f;

        var lightObject = new GameObject("KeyLight");
        SceneManager.MoveGameObjectToScene(lightObject, scene);
        var light = lightObject.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1.2f;
        light.transform.rotation = Quaternion.Euler(48f, 36f, 0f);

        var fillObject = new GameObject("FillLight");
        SceneManager.MoveGameObjectToScene(fillObject, scene);
        var fill = fillObject.AddComponent<Light>();
        fill.type = LightType.Directional;
        fill.intensity = 0.35f;
        fill.transform.rotation = Quaternion.Euler(28f, 220f, 0f);
    }
}
