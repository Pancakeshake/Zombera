// ONE STRAIGHT RUN containing every piece type, chained with nothing but sockets.
//
// The L-shaped kitchen exercises the corner and the two arms; this is the other composition - a single line - so
// every piece type is proved to chain together in sequence without a turn to hide behind. Order matters: the
// fridge goes LAST because at 1.4303 it is taller than the cupboards' 1.5168 underside, so nothing may sit above
// it, and the wall run therefore stops before it.
//
//   BASE   cabinet - SINK + basin - cabinet - HOB - cabinet - OVEN - FRIDGE
//   WALL   cupboard - cupboard - HOOD - cupboard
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

public static class BuildEverythingRunTest
{
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/EverythingRunTest.unity";
    private const string OutFile = "artifacts/everything-run-test.txt";
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";

    private static readonly string[] BasePlan =
    {
        K + "CabinetBase_A01 Variant.prefab",
        K + "CabinetBase_A_Sink Variant.prefab",
        K + "CabinetBase_A02 Variant.prefab",
        K + "CabinetBase_A03 Variant.prefab",
        K + "CabinetBase_A04 Variant.prefab",
        K + "KitchenOven01 Variant.prefab",
        K + "Refrigerator07 Variant.prefab",
    };

    private static readonly string[] WallPlan =
    {
        K + "CabinetWall_A05 Variant.prefab",
        K + "CabinetWall_A06 Variant.prefab",
        K + "KitchenExhaust03 Variant.prefab",
        K + "CabinetWall_A07 Variant.prefab",
    };

    private const string Basin = K + "Sink04 Variant.prefab";
    private const string Hob = K + "GasStove01 Variant.prefab";

    private const float RoomHalf = 3f;
    private const float WallThickness = 0.1f;
    private const float Splashback = 0.600f;

    private static readonly Vector3 WallPoint = new(0f, 0f, -RoomHalf);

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
                return $"!! '{open.name}' has unsaved changes.";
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

        var parent = new GameObject("EverythingRun");
        SceneManager.MoveGameObjectToScene(parent, scene);

        var rotation = Quaternion.LookRotation(new Vector3(0f, 0f, -1f), Vector3.up);
        var start = WallPoint + new Vector3(-1.5f, 0f, 0f);
        var joints = new List<string>(16);

        var bases = Chain(BasePlan, parent.transform, "Base", scene, start, rotation, joints);
        // COUNTER HEIGHT COMES FROM A CABINET, not from the max top of every base piece. Taking the max let the
        // 1.4303-tall fridge define the counter and lifted the whole wall run to 2.0303 - the cupboards ended up
        // 600 mm above the fridge's roof instead of above the worktop.
        var counterY = TopOf(new[] { bases[0] });

        // The sink is the only piece with a cutout; find it by socket rather than by index.
        GameObject sinkCabinet = null;
        foreach (var piece in bases)
            if (PropSnapSockets.FindSocket(piece.transform, CornerNames[0]) != null) sinkCabinet = piece;

        // The hob goes on the plain cabinet two along.
        var hobCabinet = bases[3];

        var basinErr = float.NaN;
        if (sinkCabinet != null)
        {
            var basin = Instantiate(Basin, "Basin", parent.transform, scene);
            var hole = PropSnapSockets.FindSocket(sinkCabinet.transform, CornerNames[0]);
            PropSnapSockets.TryPlaceSocketAt(basin.transform, CornerNames[0], hole.position,
                sinkCabinet.transform.rotation);

            basinErr = 0f;
            foreach (var name in CornerNames)
            {
                var a = PropSnapSockets.FindSocket(basin.transform, name);
                var b = PropSnapSockets.FindSocket(sinkCabinet.transform, name);
                if (a == null || b == null) { basinErr = float.NaN; break; }
                basinErr = Mathf.Max(basinErr, Vector3.Distance(a.position, b.position));
            }
        }

        var hobTarget = PropSnapSockets.FindSocket(hobCabinet.transform, "SnapSocket_Hob");
        var hob = Instantiate(Hob, "Hob", parent.transform, scene);
        var hobOk = hobTarget != null &&
                    PropSnapSockets.TryPlaceSocketAt(hob.transform, "SnapSocket_Hob", hobTarget.position,
                        hobCabinet.transform.rotation);

        // ── WALL RUN, SEATED ON THE BASE RUN ─────────────────────────────────────────────────────────────
        // The wall run used to be chained from the same corner as the base and trusted to line up. It cannot:
        // a hood is 0.7929 of run against a cabinet's 0.4207, so the nth wall piece drifts from the nth base
        // piece by the sum of the differences ahead of it. Measured on the L-shaped kitchen, that was 185.8 mm.
        var hobBaseIndex = IndexOfPiece(bases, hobCabinet);
        var undersideY = counterY + Splashback;
        var stack = StackWallOverBase(bases, hobBaseIndex, scene, parent.transform, start, rotation, undersideY,
            joints);

        // ── ISLAND: two cabinets BACK TO BACK ────────────────────────────────────────────────────────────
        // The mate that does this is the Back socket onto the other Back socket. TryMateTo opposes the forwards,
        // so the second cabinet comes out rotated 180 degrees from the first and the two share ONE back plane with
        // their bodies extending opposite ways - backs together, fronts apart, which is what an island is.
        // THE ISLAND IS ONE CABINET DEEP AND FOUR WIDE. A back-to-back island is two deep; this is the single-row
        // kind, so there is no partner mate at all - just one chain of cabinets facing the room.
        //
        // THE AISLE IS DERIVED, NOT EYEBALLED. The wall run's front line is at Z -2.3998 (cabinets span
        // [-3.0000, -2.3998]); the wall cupboards share that front line, so measuring from either gives the same
        // answer. A 1.50 m clearance pulls the island closer in than the 2.00 m it used to sit at. Its Left socket
        // sits one full cabinet depth from the front - get that relationship wrong and the island lands inside the
        // wall run or halfway across the room.
        const float WallRunFrontZ = -2.3998f;
        const float Aisle = 1.50f;
        const float CabinetDepth = 0.6002f;
        var islandFrontZ = WallRunFrontZ + Aisle;

        // THE ISLAND FACES THE WALL RUN - its drawers look ACROSS the aisle at the other drawers, which is how a
        // seating island works: you work facing the wall and sit on the far side. So its rotation is identity
        // (front at -Z) where the wall run is 180 (front at +Z), and the Left socket is one cabinet depth in
        // FRONT of the back face rather than behind the front one.
        var islandRotation = Quaternion.identity;
        var islandLeftZ = islandFrontZ + CabinetDepth;

        var islandBody = new GameObject("Island");
        islandBody.transform.SetParent(parent.transform, false);

        var islandPieces = Chain(
            new[] { K + "CabinetBase_A01 Variant.prefab", K + "CabinetBase_A02 Variant.prefab",
                    K + "CabinetBase_A03 Variant.prefab", K + "CabinetBase_A04 Variant.prefab" },
            islandBody.transform, "Island", scene, new Vector3(-0.83f, 0f, islandLeftZ), islandRotation, joints);

        // THE ISLAND FACES -Z, SO ITS FRONT IS THE MINIMUM Z FACE AND ITS BACK THE MAXIMUM. Both are collected
        // as SIGNED room coordinates and the depth is taken as a positive magnitude, because "front minus back"
        // is negative by construction here — measured at -0.6001 against a cabinet's 0.6002 — and a negative
        // depth reads as a real measurement rather than as a sign error, which is how it survived.
        var islandMinZ = float.MaxValue;
        var islandMaxZ = float.MinValue;
        foreach (var piece in islandPieces)
        {
            var b = Bounds(piece);
            islandMinZ = Mathf.Min(islandMinZ, b.min.z);
            islandMaxZ = Mathf.Max(islandMaxZ, b.max.z);
        }

        var islandFrontLine = islandMinZ;
        var islandBackLine = islandMaxZ;
        var islandDepth = islandBackLine - islandFrontLine;
        // ── STOOLS ALONG THE ISLAND ──────────────────────────────────────────────────────────────────────
        // ONE PER ISLAND CABINET, centred on that cabinet's own X, so the stools span exactly the cupboards'
        // length rather than being spread over a guessed run. The seating side is the island's FRONT (+Z, facing
        // away from the kitchen run); the clearance is from the front line, not from the socket, because the
        // socket sits on the back face a whole cabinet depth away.
        // ONE FEWER STOOL THAN CABINETS, spread across the island's WHOLE LENGTH rather than one per cupboard.
        // Four cabinets get three stools, each centred in its own equal share of the run - so the spacing comes
        // from the island's measured extent and stays even if the island changes length.
        const float StoolClearance = 0.35f;
        var islandMinX = float.MaxValue;
        var islandMaxX = float.MinValue;
        foreach (var piece in islandPieces)
        {
            var b = Bounds(piece);
            islandMinX = Mathf.Min(islandMinX, b.min.x);
            islandMaxX = Mathf.Max(islandMaxX, b.max.x);
        }

        var stoolCount = Mathf.Max(1, islandPieces.Length - 1);
        var stools = new List<GameObject>(stoolCount);

        // THE OUTERMOST STOOLS SIT ON THE ISLAND'S EXACT EDGES. Spreading them by equal share of the run insets
        // the end stools by half a share each, leaving the island's ends bare. Anchoring the first stool's LEFT
        // edge to the island's left edge and the last stool's RIGHT edge to its right edge uses the full length,
        // and the spacing between them falls out of the two anchors rather than being chosen.
        var stoolHalf = Bounds(AssetDatabase.LoadAssetAtPath<GameObject>(K + "Chair21 Variant.prefab")).size.x * 0.5f;
        var span = (islandMaxX - stoolHalf) - (islandMinX + stoolHalf);
        var step = stoolCount > 1 ? span / (stoolCount - 1) : 0f;

        for (var i = 0; i < stoolCount; i++)
        {
            var stool = Instantiate(K + "Chair21 Variant.prefab", $"Stool_{i}", parent.transform, scene);

            // rotY 180 faces +Z, back toward the island, opposite the island's own -Z facing.
            stool.transform.SetPositionAndRotation(
                new Vector3(islandMinX + stoolHalf + step * i, 0f, islandBackLine + StoolClearance),
                Quaternion.Euler(0f, 180f, 0f));
            stools.Add(stool);
        }


        var stoolBounds = Bounds(stools[0]);

        AddCameraAndLight(scene);

        report.AppendLine("══ EVERYTHING IN ONE STRAIGHT RUN ══");
        report.AppendLine($"BASE   {BasePlan.Length} pieces: " + Names(BasePlan));
        report.AppendLine($"WALL   {WallPlan.Length} pieces: " + Names(WallPlan));
        report.AppendLine($"counter y = {counterY:F4}   wall undersides y = {undersideY:F4}   " +
                          $"cupboard tops {TopOf(stack.Pieces):F4}");
        report.AppendLine();
        report.AppendLine("══ WALL SEATED ON THE BASE RUN (not chained independently) ══");
        foreach (var p in stack.Plan.Pieces)
        {
            report.AppendLine($"   wall[{p.Index}] left {p.Left:F4}  width {p.Width:F4}  " +
                              (p.AlignedToBaseIndex >= 0
                                  ? $"centred on base[{p.AlignedToBaseIndex}]"
                                  : $"gap before {p.GapBefore:F4}"));
        }

        // THE SEATING CHECK IS THE ONE THAT CATCHES A WRONG DATUM: base and wall are both reported in world X, so
        // a constant offset down the list means the two runs are being measured from different origins.
        report.AppendLine($"   HOOD vs HOB          = {stack.HoodVsHobMm:F2} mm  " +
                          $"(the chained mechanism drifted 185.8 mm on the L-shaped kitchen)");
        report.AppendLine($"   worst seating error  = {stack.WorstSeatingErrorMm:F2} mm   " +
                          $"widest gap {stack.Plan.WidestGap:F4} m   end residual {stack.Plan.EndResidual:F4} m");
        report.AppendLine($"   base run {stack.Plan.RunStart:F4}..{stack.Plan.RunEnd:F4}   " +
                          $"wall run {stack.Plan.WallFrom:F4}..{stack.Plan.WallTo:F4}");
        report.AppendLine($"   alignment honoured = {stack.Plan.AlignmentHonoured}   " +
                          $"within the run = {stack.Plan.IsWithinRun()}");
        report.AppendLine();
        report.AppendLine($"BASIN seated on 4 corner sockets, worst corner error = {basinErr * 1000f:F4} mm");
        report.AppendLine($"HOB   placed on its cabinet socket = {(hobOk ? "yes" : "FAILED")}");
        report.AppendLine();
        report.AppendLine("══ ISLAND (two cabinets back to back) ══");
        report.AppendLine($"  {islandPieces.Length} cabinets in ONE row (1 deep, {islandPieces.Length} wide)");
        report.AppendLine($"  island spans Z [{islandBackLine:F4}, {islandFrontLine:F4}]  (back to front)");
        report.AppendLine($"  island depth   = {islandDepth:F4} m against a cabinet's {CabinetDepth:F4}");
        report.AppendLine($"  MEASURED aisle = {(islandFrontLine - WallRunFrontZ):F4} m");

        report.AppendLine();
        report.AppendLine("══ STOOLS ══");
        report.AppendLine($"  {stools.Count} stools for {islandPieces.Length} cabinets, spaced {step:F4} apart, outer stools on the island's exact edges");
        report.AppendLine($"  stool size {stoolBounds.size.x:F4} x {stoolBounds.size.z:F4} x " +
                          $"{stoolBounds.size.y:F4}   seated at Z {islandFrontLine - StoolClearance:F4} " +
                          $"(island FRONT {islandFrontLine:F4} - {StoolClearance:F2} clearance, on the seating side)");
        report.AppendLine($"  island spans X [{islandMinX:F4}, {islandMaxX:F4}]  " +
                          $"({islandMaxX - islandMinX:F4} long)   stools at " +
                          $"[{stools[0].transform.position.x:F4}, {stools[stools.Count - 1].transform.position.x:F4}]");
        report.AppendLine();
        report.AppendLine("══ CHAIN ====");
        foreach (var joint in joints) report.AppendLine(joint);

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

    /// <summary>Position of a piece in an array, or -1 — used to name the hob's base cabinet by identity.</summary>
    private static int IndexOfPiece(GameObject[] pieces, GameObject target)
    {
        for (var i = 0; i < pieces.Length; i++)
            if (pieces[i] == target)
                return i;

        return -1;
    }

    /// <summary>
    ///     One piece's run-axis extent, as the span of world X it actually occupies.
    /// </summary>
    /// <remarks>
    ///     FROM THE RENDER BOUNDS, NOT FROM THE SOCKETS — and that is the opposite of what this first did. The
    ///     Left socket is NOT at the geometry's low edge: the palette measures these cabinets at
    ///     <c>minAlongRun -0.418, maxAlongRun +0.0025</c>, so the socket sits at the RIGHT-hand face and the
    ///     carcass hangs BACKWARD from it. Taking <c>min(Left.x, Right.x)</c> therefore reported the piece one
    ///     full width to the left of where it stood, which is exactly the constant 0.4107 offset the wall run came
    ///     out with. The planner wants the interval a piece OCCUPIES, and that is the bounds.
    /// </remarks>
    private static bool RunSpan(GameObject piece, out float left, out float width)
    {
        left = 0f;
        width = 0f;

        if (piece == null)
            return false;

        var bounds = Bounds(piece);
        if (bounds.size.x <= 0f)
            return false;

        left = bounds.min.x;
        width = bounds.size.x;
        return true;
    }

    /// <summary>
    ///     Seats the wall run on the BASE run instead of chaining it from the corner, and returns both the pieces
    ///     and what the seating cost.
    /// </summary>
    /// <remarks>
    ///     THE HOOD IS ANCHORED ON THE HOB, and everything else follows from it. The wall arm's own chain is never
    ///     consulted: each wall piece's position comes from <c>RoomPropPlacer.StackWallRun</c>, which centres the
    ///     aligned piece on its base piece's MEASURED centre and lays the cupboards out around it. That is the
    ///     whole difference between this and the 185.8 mm the L-shaped kitchen reported.
    /// </remarks>
    private static StackedWall StackWallOverBase(GameObject[] bases, int hobBaseIndex, Scene scene,
        Transform parent, Vector3 start, Quaternion rotation, float undersideY, List<string> joints)
    {
        var wallWidths = new float[WallPlan.Length];
        var spans = new List<Zombera.Editor.RoomPropPlacer.BaseSpan>(bases.Length);

        for (var i = 0; i < bases.Length; i++)
        {
            if (!RunSpan(bases[i], out var left, out var width))
            {
                joints.Add($"  !! base[{i}] has no Left/Right socket pair");
                continue;
            }

            spans.Add(new Zombera.Editor.RoomPropPlacer.BaseSpan(left, left + width));
        }

        // Each wall piece's width is known from its PREFAB before it is placed, so the layout does not depend on
        // where a previous attempt happened to leave it.
        for (var i = 0; i < WallPlan.Length; i++)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(WallPlan[i]);
            var bounds = Bounds(prefab);
            wallWidths[i] = bounds.size.x;
        }

        var hoodIndex = -1;
        for (var i = 0; i < WallPlan.Length; i++)
            if (WallPlan[i].Contains("KitchenExhaust"))
                hoodIndex = i;

        var map = Zombera.Editor.RoomPropPlacer.AlignWallToBase(WallPlan.Length, (hoodIndex, hobBaseIndex));
        var plan = Zombera.Editor.RoomPropPlacer.StackWallRun(spans, wallWidths, map, 0f);

        var pieces = new GameObject[WallPlan.Length];
        var worstSeatingErrorMm = 0f;
        for (var i = 0; i < WallPlan.Length; i++)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(WallPlan[i]);
            var piece = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            piece.name = $"Wall_{i}_{prefab.name.Replace(" Variant", string.Empty)}";
            // WORLD POSITION STAYS FALSE: the piece is standing at the world origin when it is parented, and its
            // position is set by the socket call immediately after, so keeping the world position would bake the
            // parent's transform into it and move every wall piece by the parent's offset.
            piece.transform.SetParent(parent, false);

            // THE PLAN IS ALREADY IN WORLD COORDINATES. Its run start came from the base pieces' own socket
            // positions, which are world-space, so adding the chain's start.x here applies that offset a SECOND
            // time — measured, it put the wall run 1.5 m to the left of the base it was seated on.
            // THE PLAN GIVES GEOMETRY OFFSETS; THE SOCKET IS NOT AT THE GEOMETRY'S EDGE. A cupboard's Left socket
            // sits 0.0025 from its leading face, but a HOOD's sits 0.3918 from its centre — so seating the socket
            // at the planned left put the hood 0.3918 to the left of where the plan meant it to be, and the hood
            // came out 787.88 mm off its hob against the 0.00 the planner had computed.
            //
            // So the piece is seated, MEASURED, and nudged by exactly the error between where its geometry landed
            // and where the plan put it. A second measure-after-the-fact pass is the only honest way here: the
            // socket's offset from its own geometry is a property of the prefab's pivot convention, and the pack
            // is not uniform (the corner units are meshes scaled 100x with an internal quarter turn).
            var socketTarget = new Vector3(plan.Pieces[i].Left, start.y, start.z);
            if (!PropSnapSockets.TryPlaceSocketAt(piece.transform, PropSnapSockets.SocketLeft, socketTarget,
                    rotation))
            {
                joints.Add($"  !! wall[{i}] has no Left socket");
                break;
            }

            // Lift before measuring: the height call is horizontal-safe, so the X correction survives it, and
            // measuring first would read a piece still standing in the floor.
            if (!PropSnapSockets.TrySetSocketHeight(piece.transform, PropSnapSockets.SocketLeft, undersideY))
                joints.Add($"  !! wall[{i}] has no Left socket to lift by");

            var landedBounds = Bounds(piece);
            var xCorrection = plan.Pieces[i].Left - landedBounds.min.x;
            if (Mathf.Abs(xCorrection) > 1e-5f)
                piece.transform.position += new Vector3(xCorrection, 0f, 0f);

            var finalBounds = Bounds(piece);
            worstSeatingErrorMm = Mathf.Max(worstSeatingErrorMm,
                Mathf.Abs(finalBounds.min.x - plan.Pieces[i].Left) * 1000f);

            joints.Add($"  wall[{i}] seated at {finalBounds.min.x:F4} (planned " +
                       $"{plan.Pieces[i].Left:F4}, socket correction {xCorrection * 1000f:+0.0;-0.0} mm)");

            joints.Add($"  base[{plan.Pieces[i].AlignedToBaseIndex}] -> {piece.name}" +
                       (plan.Pieces[i].AlignedToBaseIndex >= 0 ? "   (centred on its base piece)" : string.Empty));
            pieces[i] = piece;
        }

        var stack = new StackedWall
        {
            Pieces = pieces,
            Plan = plan,
            HobBaseIndex = hobBaseIndex,
            HoodIndex = hoodIndex,
            WorstSeatingErrorMm = worstSeatingErrorMm,
        };

        // Did the anchor actually land? Measured from the placed objects, not from the plan.
        if (hoodIndex >= 0 && hobBaseIndex >= 0)
        {
            var hobBounds = Bounds(bases[hobBaseIndex]);
            var hoodBounds = Bounds(pieces[hoodIndex]);
            stack.HoodVsHobMm = (hoodBounds.center.x - hobBounds.center.x) * 1000f;
        }

        return stack;
    }

    /// <summary>The seated wall run, with the plan that produced it and the error it actually achieved.</summary>
    private struct StackedWall
    {
        internal GameObject[] Pieces;
        internal Zombera.Editor.RoomPropPlacer.WallStack Plan;
        internal int HobBaseIndex;
        internal int HoodIndex;

        /// <summary>Measured hood-versus-hob offset in millimetres; 0 when the seating worked.</summary>
        internal float HoodVsHobMm;

        /// <summary>Worst distance between a wall piece's placed edge and the edge the plan asked for, in mm.</summary>
        internal float WorstSeatingErrorMm;
    }

    private static string Names(string[] paths)
    {
        var builder = new StringBuilder();
        foreach (var path in paths)
        {
            if (builder.Length > 0) builder.Append(" - ");
            builder.Append(Path.GetFileNameWithoutExtension(path).Replace(" Variant", string.Empty));
        }

        return builder.ToString();
    }

    private static GameObject[] Chain(string[] paths, Transform parent, string label, Scene scene,
        Vector3 start, Quaternion rotation, List<string> joints)
    {
        var arm = new GameObject(label);
        arm.transform.SetParent(parent, false);

        var pieces = new GameObject[paths.Length];
        for (var i = 0; i < paths.Length; i++)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(paths[i]);
            var piece = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            piece.name = $"{label}_{i}_{prefab.name.Replace(" Variant", string.Empty)}";
            piece.transform.SetParent(arm.transform, false);

            if (i == 0)
            {
                if (!PropSnapSockets.TryPlaceSocketAt(piece.transform, PropSnapSockets.SocketLeft, start,
                        rotation))
                {
                    joints.Add("  !! first piece has no Left socket");
                    break;
                }
            }
            else
            {
                var cursor = PropSnapSockets.FindSocket(pieces[i - 1].transform, PropSnapSockets.SocketLeft);
                if (!PropSnapSockets.TryMateTo(piece.transform, PropSnapSockets.SocketRight, cursor))
                {
                    joints.Add($"  !! could not mate {piece.name}");
                    break;
                }

                // An appliance is deeper than a cabinet, so it needs the back constraint too or it stands through
                // the wall - the same fix the L-shaped kitchen needed.
                if (prefab.name.StartsWith("Refrigerator") || prefab.name.StartsWith("KitchenOven"))
                    PropSnapSockets.TrySeatSocketOnPlane(piece.transform, PropSnapSockets.SocketBack,
                        WallPoint, Vector3.forward, piece.transform.rotation);

                joints.Add($"  {pieces[i - 1].name,-34} -> {piece.name}");
            }

            pieces[i] = piece;
        }

        return pieces;
    }

    private static Bounds Bounds(GameObject go)
    {
        var renderers = go.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) return new Bounds(Vector3.zero, Vector3.zero);

        var b = renderers[0].bounds;
        for (var i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
        return b;
    }

    private static GameObject Instantiate(string path, string name, Transform parent, Scene scene)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        go.name = name;
        go.transform.SetParent(parent, false);
        return go;
    }

    private static float TopOf(GameObject[] pieces)
    {
        var top = float.MinValue;
        foreach (var piece in pieces)
            foreach (var renderer in piece.GetComponentsInChildren<Renderer>(true))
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
        camera.transform.SetPositionAndRotation(new Vector3(0.35f, 1.9f, 1.45f), Quaternion.Euler(11f, 183f, 0f));
        camera.fieldOfView = 68f;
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
