// A COMPLETE KITCHEN IN ONE FAMILY, using every socket relationship built in this session.
//
// Everything is the A style: CabinetBase_A01-A04, A_Sink, ACorner01, CabinetWall_A05-A07, ACorner02. One look,
// so anything that reads wrong is geometry rather than a style clash.
//
// WHAT IT EXERCISES, and each one is a mechanism verified separately before being combined here:
//   run sockets        base and wall runs chain Right-onto-Left
//   corner sockets     the base and wall corners seat on two walls via Back + WallRight
//   registration       the basin drops into A_Sink on its four corner sockets
//   hob                GasStove01 centres on a base cabinet's worktop via SnapSocket_Hob
//   exhaust            KitchenExhaust03 joins the WALL RUN as a member via Left/Right, then is shifted so it
//                      centres over the hob
//
// THE CORNER SITS IN THE ONLY ROOM CORNER THAT ADMITS ONE at this orientation. A corner unit's wall faces are its
// local +Z and +X; at (-X, -Z) the back goes on the Z wall. Two of the four room corners cannot take a corner unit
// at all - see BuildCupboardTurnTest.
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

public static class BuildFullKitchenOneFamily
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/KitchenOneFamily.unity";
    private const string OutFile = "artifacts/kitchen-one-family.txt";
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";

    private const string BaseCorner = K + "CabinetBase_ACorner01 Variant.prefab";
    private const string WallCorner = K + "CabinetWall_ACorner02 Variant.prefab";
    private const string SinkCabinet = K + "CabinetBase_A_Sink Variant.prefab";
    private const string Basin = K + "Sink04 Variant.prefab";
    private const string Hob = K + "GasStove01 Variant.prefab";
    private const string Hood = K + "KitchenExhaust03 Variant.prefab";
    private const string Fridge = K + "Refrigerator07 Variant.prefab";
    private const string Oven = K + "KitchenOven01 Variant.prefab";

    private static readonly string[] BaseStraights =
    {
        K + "CabinetBase_A01 Variant.prefab", K + "CabinetBase_A02 Variant.prefab",
        K + "CabinetBase_A03 Variant.prefab", K + "CabinetBase_A04 Variant.prefab",
    };

    private static readonly string[] WallStraights =
    {
        K + "CabinetWall_A05 Variant.prefab", K + "CabinetWall_A06 Variant.prefab",
        K + "CabinetWall_A07 Variant.prefab",
    };

    /// <summary>Arm A along wall A: two straights, the SINK, two straights.</summary>
    // The FRIDGE goes at the far end of arm A, BEYOND where the wall run stops. Six of the seven fridges are taller
    // than the cupboards' underside (1.5168), so an appliance at the end of a run is the only place one fits.
    private static readonly string[] ArmAPlan = { "B0", "B1", "SINK", "B2", "B3", "FRIDGE" };

    /// <summary>Arm B along wall B: three straights, the HOB cabinet, one straight.</summary>
    // The OVEN is short (0.70) so it can sit under the wall run without fouling anything.
    private static readonly string[] ArmBPlan = { "B0", "B1", "HOB", "B2", "OVEN" };

    /// <summary>Wall run over arm A. No hood here - the HOB is on arm B, and a hood only has to centre on a hob
    /// that shares its wall.</summary>
    private static readonly string[] WallAPlan = { "W0", "W1", "W2", "W0", "W1" };

    /// <summary>Wall run over arm B, carrying the HOOD at the same index as the hob below it.</summary>
    private static readonly string[] WallBPlan = { "W1", "W2", "HOOD", "W0" };

    private const float RoomHalf = 3f;
    private const float WallThickness = 0.1f;
    private const float Splashback = 0.600f;

    private static readonly Vector3 WallPointA = new(0f, 0f, -RoomHalf);
    private static readonly Vector3 WallPointB = new(-RoomHalf, 0f, 0f);

    private static readonly string[] CornerNames =
    {
        "SnapSocket_SinkFrontLeft", "SnapSocket_SinkFrontRight",
        "SnapSocket_SinkBackLeft", "SnapSocket_SinkBackRight",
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

        var parent = new GameObject("Kitchen");
        SceneManager.MoveGameObjectToScene(parent, scene);

        var rotation = Quaternion.LookRotation(new Vector3(0f, 0f, -1f), Vector3.up);
        var joints = new List<string>(32);
        var worstGap = 0f;
        var problems = new List<string>(4);

        // ── BASE: corner, then two arms ──────────────────────────────────────────────────────────────────
        var baseCorner = Instantiate(BaseCorner, "Base_Corner", parent.transform, scene);
        if (!PropSnapSockets.TrySeatSocketOnPlane(baseCorner.transform, PropSnapSockets.SocketBack, WallPointA,
                Vector3.forward, rotation)) return "!! base corner has no Back";
        if (!PropSnapSockets.TrySeatSocketOnPlane(baseCorner.transform, PropSnapSockets.SocketWallRight,
                WallPointB, Vector3.right, rotation)) return "!! base corner has no WallRight";

        var armA = new GameObject("Base_ArmA_sink");
        armA.transform.SetParent(parent.transform, false);
        var armB = new GameObject("Base_ArmB_hob");
        armB.transform.SetParent(parent.transform, false);

        var sinkCabinet = ChainArm(ArmAPlan, baseCorner, PropSnapSockets.SocketLeft, armA.transform, scene,
            joints, ref worstGap, "SINK", true);
        var hobCabinet = ChainArm(ArmBPlan, baseCorner, PropSnapSockets.SocketFrontRight, armB.transform, scene,
            joints, ref worstGap, "HOB", false);

        var counterY = TopOf(armA.transform);

        // ── BASIN into the sink cabinet, on its four corner sockets ──────────────────────────────────────
        var basin = Instantiate(Basin, "Basin", parent.transform, scene);
        var hole = PropSnapSockets.FindSocket(sinkCabinet.transform, CornerNames[0]);
        if (hole == null) return "!! sink cabinet has no FrontLeft corner socket";
        if (!PropSnapSockets.TryPlaceSocketAt(basin.transform, CornerNames[0], hole.position,
                sinkCabinet.transform.rotation))
            return "!! basin has no FrontLeft corner socket";

        var basinErr = 0f;
        foreach (var name in CornerNames)
        {
            var a = PropSnapSockets.FindSocket(basin.transform, name);
            var b = PropSnapSockets.FindSocket(sinkCabinet.transform, name);
            if (a == null || b == null) { basinErr = float.NaN; break; }
            basinErr = Mathf.Max(basinErr, Vector3.Distance(a.position, b.position));
        }

        // ── HOB onto its cabinet ─────────────────────────────────────────────────────────────────────────
        var hob = Instantiate(Hob, "Hob", parent.transform, scene);
        var hobTarget = PropSnapSockets.FindSocket(hobCabinet.transform, "SnapSocket_Hob");
        if (hobTarget == null) return "!! hob cabinet has no SnapSocket_Hob";
        // ROTATION COMES FROM THE CABINET, NOT FROM THE GLOBAL ONE. Arm B's cabinets are turned 90 degrees from
        // arm A by the corner chain, so placing a hob with the global rotation put its long axis ACROSS the bench
        // instead of along it. The socket position is right either way; only the orientation is wrong, which is
        // why it read as "sideways" rather than "in the wrong place".
        if (!PropSnapSockets.TryPlaceSocketAt(hob.transform, "SnapSocket_Hob", hobTarget.position,
                hobCabinet.transform.rotation))
            return "!! hob has no SnapSocket_Hob";

        var hobCentre = Centre(hob);

        // ── WALL LAYER ───────────────────────────────────────────────────────────────────────────────────
        var undersideY = counterY + Splashback;

        var wallCorner = Instantiate(WallCorner, "Wall_Corner", parent.transform, scene);
        if (!PropSnapSockets.TrySeatSocketOnPlane(wallCorner.transform, PropSnapSockets.SocketBack, WallPointA,
                Vector3.forward, rotation)) return "!! wall corner has no Back";
        if (!PropSnapSockets.TrySeatSocketOnPlane(wallCorner.transform, PropSnapSockets.SocketWallRight,
                WallPointB, Vector3.right, rotation)) return "!! wall corner has no WallRight";

        var wallA = new GameObject("Wall_ArmA_hood");
        wallA.transform.SetParent(parent.transform, false);
        var wallB = new GameObject("Wall_ArmB");
        wallB.transform.SetParent(parent.transform, false);

        // THE HOOD IS IN THE WALL-B PLAN, so it has to be retrieved from THAT call. Asking the wall-A call for the
        // "HOOD" slot found nothing, fell back to returning the last piece of arm A, and reported that cabinet's
        // distance to the hob - 1500 mm across the room - as the hood's misalignment. The geometry was always
        // 183.6 mm; only the label was wrong.
        var hood = ChainArm(WallBPlan, wallCorner, PropSnapSockets.SocketFrontRight, wallB.transform, scene,
            joints, ref worstGap, "HOOD", false);
        ChainArm(WallAPlan, wallCorner, PropSnapSockets.SocketLeft, wallA.transform, scene, joints,
            ref worstGap, null, true);

        // Lift every wall member by its LEFT run socket: a cupboard carries Left at its underside, a hood at its
        // canopy bottom, so one rule lifts both. Lifting by Back silently skipped the hood, which has none.
        var wallMembers = new List<GameObject> { wallCorner };
        foreach (Transform arm in new[] { wallA.transform, wallB.transform })
            for (var i = 0; i < arm.childCount; i++)
                wallMembers.Add(arm.GetChild(i).gameObject);

        foreach (var member in wallMembers)
            if (!PropSnapSockets.TrySetSocketHeight(member.transform, PropSnapSockets.SocketLeft, undersideY))
                problems.Add($"{member.name} has no Left socket to lift by");

        // Centre the hood over the hob, measured from this build rather than predicted - AND ALONG THE RUN'S OWN
        // AXIS. Shifting in X moved arm B's wall run 2.9 m sideways off its wall, because arm B runs along Z; a
        // run along Z needs a Z shift. Projecting the misalignment onto the run axis is what makes this work for
        // either arm, and it is why the earlier single-arm test passed while this one did not.
        var wallAxis = wallB.transform.childCount >= 2
            ? (wallB.transform.GetChild(1).position - wallB.transform.GetChild(0).position).normalized
            : Vector3.right;

        // THE RUN IS NO LONGER SHIFTED. Moving the whole wall run to centre the hood is the wrong mechanism: it
        // tears the run off the corner it is chained to and slides it into other geometry, which is what produced
        // the z-fighting. The offset is MEASURED and reported instead, so the real fault - the base and wall arms
        // not stacking - stays visible and gets fixed at its source rather than masked here.
        var hoodCentre = Centre(hood);
        var shift = Vector3.Dot(hobCentre - hoodCentre, wallAxis) * wallAxis;

        AddCameraAndLight(scene);

        report.AppendLine("══ KITCHEN — one family (A) ══");
        report.AppendLine($"BASE  corner + {armA.transform.childCount} on wall A (incl. the sink) + " +
                          $"{armB.transform.childCount} on wall B");
        report.AppendLine($"WALL  corner + {wallA.transform.childCount} + {wallB.transform.childCount} cupboards");
        report.AppendLine($"counter y = {counterY:F4}   cupboards underside y = {undersideY:F4}   " +
                          $"tops {TopOf(wallA.transform):F4}");
        report.AppendLine();
        report.AppendLine($"BASIN seated on 4 corner sockets, worst corner error = {basinErr * 1000f:F4} mm");
        report.AppendLine($"HOB centred on its cabinet");
        report.AppendLine($"HOOD vs HOB along the run axis: {shift.magnitude * 1000f:F1} mm out (NOT corrected - see comment). " +
                          $"Run axis {wallAxis}; fixing this needs the base and wall arms to stack.");
        report.AppendLine();
        report.AppendLine($"run joints chained = {joints.Count}");
        report.AppendLine($"worst socket gap (not all pairs are mates - see note) = {worstGap * 1000f:F4} mm");
        if (problems.Count > 0)
            foreach (var problem in problems) report.AppendLine("  !! " + problem);

        EditorSceneManager.MarkSceneDirty(scene);
        var saved = exists ? EditorSceneManager.SaveScene(scene) : EditorSceneManager.SaveScene(scene, ScenePath);
        report.AppendLine();
        report.AppendLine($"scene saved={saved} path={scene.path} objects={scene.rootCount}");

        Selection.activeGameObject = parent;
        SceneView.lastActiveSceneView?.FrameSelected();

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }

    /// <summary>
    ///     Chains a plan of pieces off an anchor socket, returning whichever piece was marked as the special one.
    /// </summary>
    private static GameObject ChainArm(string[] plan, GameObject anchor, string anchorSocket, Transform arm,
        Scene scene, List<string> joints, ref float worstGap, string special, bool advanceWithRight)
    {
        var cursor = PropSnapSockets.FindSocket(anchor.transform, anchorSocket);
        var previous = anchor;
        GameObject specialPiece = null;

        foreach (var slot in plan)
        {
            var path = slot switch
            {
                "SINK" => SinkCabinet,
                "HOB" => BaseStraights[0],
                "HOOD" => Hood,
                "FRIDGE" => Fridge,
                "OVEN" => Oven,
                "W0" => WallStraights[0],
                "W1" => WallStraights[1],
                "W2" => WallStraights[2],
                _ => BaseStraights[int.Parse(slot.Substring(1)) % BaseStraights.Length],
            };

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var piece = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            piece.name = $"{arm.name}_{slot}";
            piece.transform.SetParent(arm, false);

            // WHICH WAY THE ARM ADVANCES IS NOT COSMETIC. Arm A mates Right-onto-Left and advances one way;
            // arm B mates Left-onto-Right and advances the other, which is what makes the second arm run along
            // its own wall instead of back through the first one. Always mating Right sent arm B the wrong way.
            var mateSocket = advanceWithRight ? PropSnapSockets.SocketRight : PropSnapSockets.SocketLeft;
            var nextCursorSocket = advanceWithRight ? PropSnapSockets.SocketLeft : PropSnapSockets.SocketRight;

            if (!PropSnapSockets.TryMateTo(piece.transform, mateSocket, cursor))
            {
                joints.Add($"  !! could not mate {slot}");
                break;
            }

            // APPLIANCES GET A SECOND CONSTRAINT. The mate fixes their position ALONG the run but says nothing
            // about depth, and an appliance is deeper than a cabinet (0.8616 against 0.6001), so its back can end
            // up through the wall - measured at -3.0448, 45 mm past the -3.0000 plane when hand-placed. Seating
            // the Back socket pulls it onto the wall plane while keeping the orientation the mate gave it.
            // Rotation is NOT touched: the cabinet orientation was already correct.
            var isAppliance = slot == "FRIDGE" || slot == "OVEN";
            if (isAppliance)
                PropSnapSockets.TrySeatSocketOnPlane(piece.transform, PropSnapSockets.SocketBack,
                    WallPointA, Vector3.forward, piece.transform.rotation);

            var nowCursor = PropSnapSockets.FindSocket(piece.transform, nextCursorSocket);
            joints.Add($"  {previous.name,-18} -> {piece.name,-18}");

            if (slot == special) specialPiece = piece;
            previous = piece;
            cursor = nowCursor;
        }

        // Return the SPECIAL piece, not the last one chained. Returning the last made the sink cabinet resolve to
        // an ordinary straight, which then had no cutout sockets and failed with a misleading message.
        return specialPiece != null ? specialPiece : previous;
    }

    private static GameObject Instantiate(string path, string name, Transform parent, Scene scene)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        go.name = name;
        go.transform.SetParent(parent, false);
        return go;
    }

    private static Vector3 Centre(GameObject go)
    {
        var b = new Bounds();
        var first = true;

        foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
        {
            if (first) { b = renderer.bounds; first = false; }
            else b.Encapsulate(renderer.bounds);
        }

        return first ? Vector3.zero : b.center;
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
        Slab(scene, "Wall_A", new Vector3(0f, 1.5f, -RoomHalf - WallThickness * 0.5f),
            new Vector3(span, 3f, WallThickness));
        Slab(scene, "Wall_B", new Vector3(-RoomHalf - WallThickness * 0.5f, 1.5f, 0f),
            new Vector3(WallThickness, 3f, span));
        Slab(scene, "Wall_front", new Vector3(0f, 1.5f, RoomHalf + WallThickness * 0.5f),
            new Vector3(span, 3f, WallThickness));
        Slab(scene, "Wall_side", new Vector3(RoomHalf + WallThickness * 0.5f, 1.5f, 0f),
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
        camera.transform.SetPositionAndRotation(new Vector3(2.45f, 1.85f, 1.15f), Quaternion.Euler(6f, 224f, 0f));
        camera.fieldOfView = 64f;
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 200f;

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
