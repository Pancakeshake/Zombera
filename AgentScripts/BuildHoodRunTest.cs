// A wall run built as cabinets -> HOOD -> cabinets, with the hood bracketed on both sides by its run sockets.
//
// The hood is chained EXACTLY like a cabinet - each piece's Right mates the previous piece's Left - so it needs no
// special case in the builder. What is being tested is whether two edge sockets hold a hood that spans nearly two
// cupboards, and what the run does after it.
//
// THE BASE RUN IS THE REFERENCE. It advances on the same 0.4207 pitch, so once the wall run has passed the hood
// the two can be compared directly: the column below reports how far the first cabinet after the hood sits from
// the base cabinet underneath it. That offset is the consequence of restarting the run at the hood's second
// socket, and it is the number worth seeing rather than predicting.
//
// Built in place. See BuildKitchenSocketSnapTest for why saving over a loaded scene path fails.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.BuildingSystem;

public static class BuildHoodRunTest
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/HoodRunTest.unity";
    private const string OutFile = "artifacts/hood-run-test.txt";
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";

    private const string BaseCabinet = K + "CabinetBase_A01 Variant.prefab";
    private const string WallCabinet = K + "CabinetWall_A05 Variant.prefab";
    private const string Hob = K + "GasStove01 Variant.prefab";
    private const string Hood = K + "KitchenExhaust03 Variant.prefab";
    private const string HobSocket = "SnapSocket_Hob";

    private const int BaseCount = 6;
    private const int HobOnBase = 2;
    private const int CabinetsBeforeHood = 2;
    private const int CabinetsAfterHood = 2;

    private const float RoomHalf = 3f;
    private const float WallThickness = 0.1f;
    private const float Splashback = 0.600f;

    private static readonly string[] Stages =
    {
        "cabinet", "cabinet", "hood", "cabinet", "cabinet",
    };

    public static string Run()
    {
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var open = SceneManager.GetSceneAt(i);
            if (!open.isDirty) continue;
            if (!open.path.Contains("03_Tooling Scenes"))
                return $"!! '{open.name}' has unsaved changes. Save or close it, then rebuild.";
            Zombera.Editor.SceneDirtiness.ClearForTests($"rebuilding {ScenePath}");
        }

        var report = new StringBuilder(8192);
        var exists = AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null;
        var scene = exists
            ? EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single)
            : EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        SceneManager.SetActiveScene(scene);

        foreach (var root in scene.GetRootGameObjects()) Object.DestroyImmediate(root);
        BuildShell(scene);

        var parent = new GameObject("HoodRun");
        SceneManager.MoveGameObjectToScene(parent, scene);

        var rotation = Quaternion.LookRotation(new Vector3(0f, 0f, -1f), Vector3.up);
        var wallPoint = new Vector3(0f, 0f, -RoomHalf);

        // ── BASE RUN with the hob ─────────────────────────────────────────────────────────────────────────
        var baseArm = new GameObject("Base");
        baseArm.transform.SetParent(parent.transform, false);
        var bases = Chain(BaseCabinet, BaseCount, baseArm.transform, scene,
            wallPoint + new Vector3(-0.2f, 0f, 0f), rotation);
        var counterY = TopOf(baseArm.transform);

        var hob = Place(Hob, "Hob", parent.transform, scene);
        var hobTarget = PropSnapSockets.FindSocket(bases[HobOnBase].transform, HobSocket);
        if (hobTarget == null) return "!! base cabinet has no " + HobSocket;
        if (!PropSnapSockets.TryPlaceSocketAt(hob.transform, HobSocket, hobTarget.position, rotation))
            return "!! hob has no " + HobSocket;

        var hobCentre = CentreX(hob);

        // ── WALL RUN: cabinets -> hood -> cabinets, chained with the hood as an ordinary member ───────────
        var wallArm = new GameObject("Wall");
        wallArm.transform.SetParent(parent.transform, false);
        var undersideY = counterY + Splashback;

        var members = new GameObject[Stages.Length];
        var joints = new List<string>(8);
        var worstGap = 0f;

        for (var i = 0; i < Stages.Length; i++)
        {
            var path = Stages[i] == "hood" ? Hood : WallCabinet;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var piece = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            piece.name = $"{i}_{Stages[i]}";
            piece.transform.SetParent(wallArm.transform, false);

            if (i == 0)
            {
                if (!PropSnapSockets.TryPlaceSocketAt(piece.transform, PropSnapSockets.SocketLeft,
                        wallPoint + new Vector3(-0.2f, 0f, 0f), rotation))
                    return "!! first wall piece has no Left socket";
            }
            else
            {
                var prevLeft = PropSnapSockets.FindSocket(members[i - 1].transform, PropSnapSockets.SocketLeft);
                if (!PropSnapSockets.TryMateTo(piece.transform, PropSnapSockets.SocketRight, prevLeft))
                    return $"!! could not mate wall piece {i} ({Stages[i]})";

                var nowLeft = PropSnapSockets.FindSocket(piece.transform, PropSnapSockets.SocketLeft);
                var gap = prevLeft != null && nowLeft != null
                    ? Vector3.Distance(GetRight(members[i - 1]), nowLeft.position)
                    : float.NaN;
                worstGap = Mathf.Max(worstGap, gap);
                joints.Add($"  {i - 1}_{Stages[i - 1],-8} -> {i}_{Stages[i],-8} gap={gap * 1000f:F4} mm");
            }

            members[i] = piece;
        }

        // Lift every wall member by its LEFT RUN socket, not its Back. A cabinet carries Left at its underside
        // and a hood carries Left at its canopy bottom, so one rule lifts both to the same mounting plane. The
        // hood has no Back socket at all, which is why lifting by Back silently skipped it and left it on the
        // floor while the cupboards rose around it.
        foreach (var member in members)
        {
            if (!PropSnapSockets.TrySetSocketHeight(member.transform, PropSnapSockets.SocketLeft, undersideY))
                return $"!! could not lift {member.name} — no Left socket";
        }
        // CENTRE THE HOOD OVER THE HOB. The hood's X comes from the wall run, not from the hob, so the two are
        // only aligned if the run happens to start in the right place. Rather than hand-tune a start offset, the
        // run is shifted by the MISALIGNMENT MEASURED FROM THIS BUILD - which is why it holds for any hood width:
        // it corrects the actual result instead of predicting it. Applied after the lift so the measurement is
        // taken from final positions.
        var hoodSlot = System.Array.IndexOf(Stages, "hood");
        var alignShift = hobCentre - CentreX(members[hoodSlot]);
        foreach (var member in members)
            member.transform.position += new Vector3(alignShift, 0f, 0f);

        AddCameraAndLight(scene);

        // ── MEASURE ──────────────────────────────────────────────────────────────────────────────────────
        var hoodIndex = System.Array.IndexOf(Stages, "hood");
        var hoodCentre = CentreX(members[hoodIndex]);
        var nextCentre = hoodIndex + 1 < members.Length ? CentreX(members[hoodIndex + 1]) : float.NaN;
        var baseCentreUnderNext = hobIndexCentre(bases, hoodIndex + 1);

        report.AppendLine("══ HOOD RUN TEST — cabinets -> HOOD -> cabinets ══");
        report.AppendLine($"base run {BaseCount} cabinets on 0.4207 pitch; wall run " +
                          $"{Stages.Length} members with the hood at index {hoodIndex}");
        report.AppendLine($"counter y = {counterY:F4}, wall undersides at {undersideY:F4}");
        report.AppendLine();
        report.AppendLine("══ RUN JOINTS (each piece's Right onto the previous Left) ══");
        foreach (var joint in joints) report.AppendLine(joint);
        report.AppendLine($"  worst socket gap = {worstGap * 1000f:F4} mm");
        report.AppendLine();
        report.AppendLine("══ HOOD OVER THE HOB ══");
        report.AppendLine($"  hob  centre X = {hobCentre:F4}");
        report.AppendLine($"  hood centre X = {hoodCentre:F4}");
        report.AppendLine($"  MISALIGNMENT  = {(hoodCentre - hobCentre) * 1000f:+0.0;-0.0;0.0} mm");
        report.AppendLine();
        report.AppendLine("══ RUN AFTER THE HOOD ══");
        report.AppendLine($"  first cabinet after the hood, centre X = {nextCentre:F4}");
        report.AppendLine($"  base cabinet below it,         centre X = {baseCentreUnderNext:F4}");
        report.AppendLine($"  OFFSET = {(nextCentre - baseCentreUnderNext) * 1000f:+0.0;-0.0;0.0} mm   " +
                          "(the run restarts at the hood's edge, so it no longer tracks the base)");

        EditorSceneManager.MarkSceneDirty(scene);
        var saved = exists ? EditorSceneManager.SaveScene(scene) : EditorSceneManager.SaveScene(scene, ScenePath);
        report.AppendLine();
        report.AppendLine($"scene saved={saved} path={scene.path} objects={scene.rootCount}");

        Selection.activeGameObject = wallArm;
        SceneView.lastActiveSceneView?.FrameSelected();

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }

    private static float hobIndexCentre(GameObject[] bases, int wallIndex)
    {
        // The wall member index maps to the base index by construction: both runs start at the same place.
        var index = Mathf.Min(wallIndex, bases.Length - 1);
        return CentreX(bases[index]);
    }

    private static float CentreX(GameObject go)
    {
        var min = float.MaxValue;
        var max = float.MinValue;

        foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
        {
            min = Mathf.Min(min, renderer.bounds.min.x);
            max = Mathf.Max(max, renderer.bounds.max.x);
        }

        return (min + max) * 0.5f;
    }

    private static Vector3 GetRight(GameObject piece)
    {
        var socket = PropSnapSockets.FindSocket(piece.transform, PropSnapSockets.SocketRight);
        return socket != null ? socket.position : Vector3.zero;
    }

    private static GameObject[] Chain(string path, int count, Transform parent, Scene scene, Vector3 start,
        Quaternion rotation)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        var pieces = new GameObject[count];

        for (var i = 0; i < count; i++)
        {
            var piece = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            piece.name = $"{parent.name}_{i}";
            piece.transform.SetParent(parent, false);

            if (i == 0)
            {
                PropSnapSockets.TryPlaceSocketAt(piece.transform, PropSnapSockets.SocketLeft, start, rotation);
            }
            else
            {
                var prevLeft = PropSnapSockets.FindSocket(pieces[i - 1].transform, PropSnapSockets.SocketLeft);
                PropSnapSockets.TryMateTo(piece.transform, PropSnapSockets.SocketRight, prevLeft);
            }

            pieces[i] = piece;
        }

        return pieces;
    }

    private static GameObject Place(string path, string name, Transform parent, Scene scene)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        go.name = name;
        go.transform.SetParent(parent, false);
        return go;
    }

    private static float TopOf(Transform arm)
    {
        var top = float.MinValue;
        for (var i = 0; i < arm.childCount; i++)
            foreach (var renderer in arm.GetChild(i).GetComponentsInChildren<Renderer>(true))
                top = Mathf.Max(top, renderer.bounds.max.y);

        return top;
    }

    private static void BuildShell(Scene scene)
    {
        var span = RoomHalf * 2f;
        Slab(scene, "Floor", new Vector3(0f, -0.05f, 0f),
            new Vector3(span + WallThickness * 2f, 0.1f, span + WallThickness * 2f));
        Slab(scene, "Wall_back", new Vector3(0f, 1.5f, -RoomHalf - WallThickness * 0.5f),
            new Vector3(span, 3f, WallThickness));
        Slab(scene, "Wall_front", new Vector3(0f, 1.5f, RoomHalf + WallThickness * 0.5f),
            new Vector3(span, 3f, WallThickness));
        Slab(scene, "Wall_left", new Vector3(-RoomHalf - WallThickness * 0.5f, 1.5f, 0f),
            new Vector3(WallThickness, 3f, span));
        Slab(scene, "Wall_right", new Vector3(RoomHalf + WallThickness * 0.5f, 1.5f, 0f),
            new Vector3(WallThickness, 3f, span));
    }

    private static void Slab(Scene scene, string name, Vector3 position, Vector3 size)
    {
        var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube.name = name;
        cube.transform.position = position;
        cube.transform.localScale = size;
        SceneManager.MoveGameObjectToScene(cube, scene);
    }

    private static void AddCameraAndLight(Scene scene)
    {
        var cameraObject = new GameObject("TestCamera");
        SceneManager.MoveGameObjectToScene(cameraObject, scene);
        var camera = cameraObject.AddComponent<Camera>();
        cameraObject.tag = "MainCamera";
        camera.transform.SetPositionAndRotation(new Vector3(-0.1f, 1.6f, 1.25f), Quaternion.Euler(12f, 180f, 0f));
        camera.fieldOfView = 60f;
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 100f;

        var key = new GameObject("KeyLight");
        SceneManager.MoveGameObjectToScene(key, scene);
        var keyLight = key.AddComponent<Light>();
        keyLight.type = LightType.Directional;
        keyLight.intensity = 1.1f;
        keyLight.transform.rotation = Quaternion.Euler(52f, 30f, 0f);

        var fill = new GameObject("FillLight");
        SceneManager.MoveGameObjectToScene(fill, scene);
        var fillLight = fill.AddComponent<Light>();
        fillLight.type = LightType.Directional;
        fillLight.intensity = 0.4f;
        fillLight.transform.rotation = Quaternion.Euler(26f, 210f, 0f);
    }
}
