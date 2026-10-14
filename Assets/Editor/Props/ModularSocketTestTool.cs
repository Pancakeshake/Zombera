#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.BuildingSystem;

namespace Zombera.Editor
{
    /// <summary>
    ///     A separate scene for getting the modular lounge's SOCKETING right by hand: the kit laid out loose, three
    ///     reference runs already joined, and tools to snap any two pieces together and to read back where every
    ///     socket ended up.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY A SCENE AND NOT A NUMBER. The placer's own verification says the joints mate to 0.0 mm — and it has
    ///     said that while the assembled result looked wrong on screen. A measurement can only confirm the thing
    ///     it measures: those numbers prove the placer puts socket N on socket M, and cannot say whether socket M
    ///     was authored on the right FACE of the prefab. That question is answered by looking, so this exists to
    ///     be looked at.
    ///     </para>
    ///     <para>
    ///     THE REFERENCE RUNS ARE JOINED BY THE SAME <c>PropSnapSockets</c> CODE THE PLACER USES, so what is on
    ///     screen is what the placer builds. If a reference run looks right and a placed lounge does not, the
    ///     fault is in the placer's CHOICE of joints; if the reference run itself looks wrong, the fault is in
    ///     the prefabs' sockets and no placement change will fix it.
    ///     </para>
    ///     <para>
    ///     IT OPENS SINGLE, SO IT CLOSES WHATEVER IS OPEN, and it asks before doing that. <c>Queue</c> — the path
    ///     a job takes — refuses outright when the open scene is dirty rather than raising a dialog nothing can
    ///     answer.
    ///     </para>
    /// </remarks>
    public static class ModularSocketTestTool
    {
        private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/LivingRoom";

        private const string ScenePath = "Assets/00_Scenes/ModularSocketTest.unity";

        /// <summary>Scene-object prefix, so everything this tool makes can be found and deleted in one go.</summary>
        private const string Root = "SocketTest";

        /// <summary>The kit, by the prefix each kind is named with.</summary>
        private static readonly string[] Kinds =
        {
            "Left_End", "RunPiece", "Right_End", "Left_Corner", "Right_Corner", "Ottoman",
        };

        /// <summary>Sockets a joint may use, in the order a manual snap should prefer them.</summary>
        private static readonly string[] RunSockets =
        {
            PropSnapSockets.SocketLeft, PropSnapSockets.SocketRight,
        };

        /// <summary>Opens the test scene, asking first — this CLOSES whatever is open.</summary>
        [MenuItem(MenuPaths.WorldProps + "Modular Socket Test Scene", priority = -868)]
        private static void OpenFromMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;

            Build();
        }

        /// <summary>The job entry point. Refuses when the open scene is dirty, because nothing can answer a prompt.</summary>
        public static string Queue() =>
            EditorJobQueue.TryBegin("build modular socket test scene", Job, out var error) ? null : error;

        private static EditorJobResult Job() => EditorJobResult.Success(Build());

        public static string Build()
        {
            if (SceneManager.GetActiveScene().isDirty)
            {
                return "the open scene has unsaved changes — save it, or run " +
                       "'Tools/World/Props/Modular Socket Test Scene' from the menu so Unity can ask.";
            }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var report = new StringBuilder(4096);

            AddGround();
            LayOutKit(report);
            BuildReferenceRuns(report);

            Directory.CreateDirectory("Assets/00_Scenes");
            EditorSceneManager.SaveScene(scene, ScenePath);
            return $"wrote {ScenePath}\n{report}";
        }

        /// <summary>
        ///     Every kit piece once, in a row, unconnected — the pieces to drag together by hand.
        /// </summary>
        private static void LayOutKit(StringBuilder report)
        {
            var root = new GameObject($"{Root}_Loose").transform;
            report.AppendLine("loose pieces (row at z = 0):");

            var x = 0f;
            for (var i = 0; i < Kinds.Length; i++)
            {
                var prefab = FindKit(Kinds[i]);
                if (prefab == null)
                {
                    report.AppendLine($"  {Kinds[i],-14} NOT FOUND under {Folder}");
                    continue;
                }

                var instance = Spawn(prefab, root, new Vector3(x, 0f, 0f), 0f);
                report.AppendLine($"  {instance.name,-40} at x {x:F2}  " + Sockets(instance.transform));

                x += Width(instance) + 0.4f;
            }
        }

        /// <summary>
        ///     Three runs joined SOCKET TO SOCKET by the placer's own mate, one per shape worth checking.
        /// </summary>
        /// <remarks>
        ///     THE THREE ARE CHOSEN TO EXPOSE DIFFERENT JOINTS. A straight run only ever uses Left onto Right; the
        ///     corner run adds a corner's LEFT socket and a return off its FRONT socket; the chaise run is the one
        ///     that has been failing, and is the reason this scene exists.
        /// </remarks>
        private static void BuildReferenceRuns(StringBuilder report)
        {
            var root = new GameObject($"{Root}_Reference").transform;
            report.AppendLine();
            report.AppendLine("reference runs (joined by PropSnapSockets.TryMateTo):");

            StraightRun(root, "A_straight_Orange", "080x070x080_Orange", "059x069x080_Orange_b",
                "080x070x080_Orange_c", report);

            StraightRun(root, "B_straight_White", "082x148x069_White", "065x082x071_White_b",
                "082x148x069_White_c", report);

            CornerRun(root, report);
        }

        private static void StraightRun(
            Transform root, string label, string endLeft, string middle, string endRight, StringBuilder report)
        {
            var head = FindKitName(EndOf("Left_End", endLeft));
            var run = FindKitName(EndOf("RunPiece", middle));
            var tail = FindKitName(EndOf("Right_End", endRight));

            if (head == null || run == null || tail == null)
            {
                report.AppendLine($"  {label}: a prefab is missing");
                return;
            }

            var origin = new Vector3(0f, 0f, 6f + root.childCount * 2.2f);
            var a = Spawn(head, root, origin, 0f);

            var b = Spawn(run, root, origin, 0f);
            var gapB = Join(b.transform, PropSnapSockets.SocketLeft, a.transform, PropSnapSockets.SocketRight);

            var c = Spawn(run, root, origin, 0f);
            var gapC = Join(c.transform, PropSnapSockets.SocketLeft, b.transform, PropSnapSockets.SocketRight);

            var d = Spawn(tail, root, origin, 0f);
            var gapD = Join(d.transform, PropSnapSockets.SocketLeft, c.transform, PropSnapSockets.SocketRight);

            report.AppendLine($"  {label}: {a.name} -> {b.name} -> {c.name} -> {d.name}");
            report.AppendLine($"      joint gaps: {gapB * 1000f:F3} mm, {gapC * 1000f:F3} mm, {gapD * 1000f:F3} mm");
        }

        /// <summary>
        ///     A run with a corner and a return off its front — the join that has been going wrong.
        /// </summary>
        private static void CornerRun(Transform root, StringBuilder report)
        {
            var head = FindKitName(EndOf("Left_End", "082x148x069_White"));
            var run = FindKitName(EndOf("RunPiece", "065x082x071_White_b"));
            var corner = FindKitName(EndOf("Left_Corner", "082x082x071_White_d"));
            var end = FindKitName(EndOf("Right_End", "082x148x069_White_c"));

            if (head == null || run == null || corner == null || end == null)
            {
                report.AppendLine("  C_corner_White: a prefab is missing");
                return;
            }

            var origin = new Vector3(0f, 0f, 6f + root.childCount * 2.2f);
            var a = Spawn(head, root, origin, 0f);

            var b = Spawn(run, root, origin, 0f);
            var gapB = Join(b.transform, PropSnapSockets.SocketLeft, a.transform, PropSnapSockets.SocketRight);

            var c = Spawn(corner, root, origin, 0f);
            var gapC = Join(c.transform, PropSnapSockets.SocketLeft, b.transform, PropSnapSockets.SocketRight);

            // THE RETURN, off the corner's front socket — the joint this scene exists to judge. It joins by the
            // OPPOSITE hand: the corner's FrontRight takes the return's Left socket.
            var d = Spawn(run, root, origin, 0f);
            var gapD = Join(d.transform, PropSnapSockets.SocketLeft, c.transform, PropSnapSockets.SocketFrontRight);

            var e = Spawn(end, root, origin, 0f);
            var gapE = Join(e.transform, PropSnapSockets.SocketRight, d.transform, PropSnapSockets.SocketLeft);

            report.AppendLine($"  C_corner_White: {a.name} -> {b.name} -> {c.name} -> [front] {d.name} -> {e.name}");
            report.AppendLine($"      joint gaps: {gapB * 1000f:F3}, {gapC * 1000f:F3}, {gapD * 1000f:F3}, " +
                              $"{gapE * 1000f:F3} mm");
            report.AppendLine($"      the return's back plane faces " + BackFacing(d.transform));
        }

        // ------------------------------------------------------------------ hand tools

        /// <summary>Snaps the SECOND selected piece onto the first, socket to socket.</summary>
        /// <remarks>
        ///     THE SOCKETS ARE CHOSEN FROM WHERE THE PIECE ALREADY IS: a piece dragged to the +X side of its host
        ///     joins Left onto Right, one dragged to the −X side joins Right onto Left, and one dragged behind it
        ///     joins Back onto Back. That is how a person expects a snap to behave, and it means the pieces can be
        ///     positioned roughly and then clicked.
        /// </remarks>
        [MenuItem(MenuPaths.WorldProps + "Socket Test/Snap Selected Together", priority = -860)]
        private static void SnapSelected()
        {
            var selected = Selection.gameObjects;
            if (selected.Length < 2)
            {
                Debug.LogWarning("[SocketTest] Select the host first and the piece to snap onto it second.");
                return;
            }

            for (var i = 1; i < selected.Length; i++)
            {
                var note = Snap(selected[i].transform, selected[i - 1].transform);
                Debug.Log($"[SocketTest] {selected[i].name} onto {selected[i - 1].name}: {note}");
            }
        }

        /// <summary>
        ///     Reports, for the selection, every socket's world position and the distance to the nearest socket on
        ///     any OTHER selected piece — the number that says whether a join is closed.
        /// </summary>
        [MenuItem(MenuPaths.WorldProps + "Socket Test/Report Selected Sockets", priority = -859)]
        private static void ReportSelected()
        {
            var selected = Selection.gameObjects;
            if (selected.Length == 0)
            {
                Debug.LogWarning("[SocketTest] Nothing selected.");
                return;
            }

            var report = new StringBuilder(2048);
            report.AppendLine("[SocketTest] sockets of the selection, and the nearest socket on another piece:");

            for (var i = 0; i < selected.Length; i++)
            {
                var from = Sockets(selected[i].transform);
                var nearest = NearestOther(selected, i, out var otherName, out var otherSocket, out var distance);
                var note = string.IsNullOrEmpty(otherSocket)
                    ? "  (no other selected piece carries a socket)"
                    : $"  nearest other: {otherName} {otherSocket} at {distance * 1000f:F1} mm";

                report.AppendLine($"  {selected[i].name}: {from}")
                      .AppendLine(note);
            }

            Debug.Log(report.ToString());
        }

        /// <summary>Drops a coloured marker on every socket of the selection, to be seen rather than measured.</summary>
        [MenuItem(MenuPaths.WorldProps + "Socket Test/Mark Selected Sockets", priority = -858)]
        private static void MarkSelected()
        {
            var selected = Selection.gameObjects;
            if (selected.Length == 0)
            {
                Debug.LogWarning("[SocketTest] Nothing selected.");
                return;
            }

            var root = new GameObject($"{Root}_Markers").transform;

            for (var i = 0; i < selected.Length; i++)
                Mark(selected[i].transform, root);

            Debug.Log($"[SocketTest] marked the sockets of {selected.Length} piece(s) under '{root.name}'. " +
                      "Delete that object when done — the markers are editor gizmos, not part of any prefab.");
        }

        private static void Mark(Transform piece, Transform root)
        {
            var found = new List<Transform>(5);
            PropSnapSockets.FindSocketsByPrefix(piece, "SnapSocket_", found);

            for (var i = 0; i < found.Count; i++)
            {
                var marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                marker.name = $"{piece.name}_{found[i].name}";
                marker.transform.SetParent(root, true);
                marker.transform.position = found[i].position;
                marker.transform.localScale = Vector3.one * 0.05f;

                var colour = ColourFor(found[i].name);
                marker.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Unlit/Color"))
                {
                    color = colour,
                };
            }
        }

        /// <summary>Red Left, green Right, blue Back, magenta the front pair — so a look says which is which.</summary>
        private static Color ColourFor(string socketName)
        {
            if (socketName.StartsWith(PropSnapSockets.SocketLeft, System.StringComparison.Ordinal))
                return new Color(0.9f, 0.2f, 0.2f);
            if (socketName.StartsWith(PropSnapSockets.SocketRight, System.StringComparison.Ordinal))
                return new Color(0.2f, 0.9f, 0.2f);
            if (socketName.StartsWith(PropSnapSockets.SocketBack, System.StringComparison.Ordinal))
                return new Color(0.2f, 0.4f, 1f);

            return new Color(1f, 0.2f, 1f);
        }

        // ------------------------------------------------------------------ machinery

        private static string Snap(Transform mover, Transform host)
        {
            var local = host.InverseTransformPoint(mover.position);

            // WHICH PAIR IS DECIDED BY WHERE THE PIECE ALREADY IS, in the host's own frame so it holds at any
            // yaw. And the REMAINING GAP IS REPORTED, not just the fact of joining: a mate that leaves daylight
            // between two sockets is the whole complaint this scene exists to settle, and "joined" would hide it.
            if (Mathf.Abs(local.x) >= Mathf.Abs(local.z))
            {
                var left = local.x >= 0f;
                var gap = Join(mover, left ? PropSnapSockets.SocketLeft : PropSnapSockets.SocketRight,
                    host, left ? PropSnapSockets.SocketRight : PropSnapSockets.SocketLeft);

                return $"joined {(left ? "Left onto Right" : "Right onto Left")}, gap {gap * 1000f:F3} mm";
            }

            if (local.z >= 0f)
                return "joined Back onto Back, gap " +
                       $"{Join(mover, PropSnapSockets.SocketBack, host, PropSnapSockets.SocketBack) * 1000f:F3} mm";

            return "joined FrontLeft onto FrontLeft, gap " +
                   $"{Join(mover, PropSnapSockets.SocketFrontLeft, host, PropSnapSockets.SocketFrontLeft) * 1000f:F3} mm";
        }

        /// <summary>Mates two sockets and returns the distance that REMAINS between them, which should be zero.</summary>
        private static float Join(Transform mover, string moverSocket, Transform host, string hostSocket)
        {
            var target = PropSnapSockets.FindSocket(host, hostSocket);
            if (target == null)
            {
                Debug.LogWarning($"[SocketTest] '{host.name}' has no {hostSocket}.");
                return float.NaN;
            }

            if (!PropSnapSockets.TryMateTo(mover, moverSocket, target))
            {
                Debug.LogWarning($"[SocketTest] '{mover.name}' has no {moverSocket}.");
                return float.NaN;
            }

            var moved = PropSnapSockets.FindSocket(mover, moverSocket);
            return Vector3.Distance(moved.position, target.position);
        }

        private static string Sockets(Transform piece)
        {
            var found = new List<Transform>(5);
            PropSnapSockets.FindSocketsByPrefix(piece, "SnapSocket_", found);

            if (found.Count == 0)
                return "(no sockets)";

            var names = new List<string>(found.Count);
            for (var i = 0; i < found.Count; i++)
                names.Add(found[i].name.Replace("SnapSocket_", string.Empty));

            PropSnapSockets.TryGetRunPitch(piece, out var pitch);
            return $"[{string.Join(",", names)}] pitch {pitch:F3} m";
        }

        /// <summary>Which way a piece's BACK plane faces, in words, so a return's orientation can be read.</summary>
        private static string BackFacing(Transform piece)
        {
            var back = PropSnapSockets.FindSocket(piece, PropSnapSockets.SocketBack);
            if (back == null)
                return "nowhere (no back socket)";

            var f = back.forward;
            var axis = Mathf.Abs(f.x) > Mathf.Abs(f.z)
                ? (f.x > 0f ? "+X" : "-X")
                : (f.z > 0f ? "+Z" : "-Z");

            return axis;
        }

        private static bool NearestOther(
            GameObject[] selected, int index, out string otherName, out string socket, out float distance)
        {
            otherName = string.Empty;
            socket = string.Empty;
            distance = float.MaxValue;

            var mine = new List<Transform>(5);
            PropSnapSockets.FindSocketsByPrefix(selected[index].transform, "SnapSocket_", mine);

            for (var j = 0; j < selected.Length; j++)
            {
                if (j == index)
                    continue;

                var theirs = new List<Transform>(5);
                PropSnapSockets.FindSocketsByPrefix(selected[j].transform, "SnapSocket_", theirs);

                for (var a = 0; a < mine.Count; a++)
                for (var b = 0; b < theirs.Count; b++)
                {
                    var d = Vector3.Distance(mine[a].position, theirs[b].position);
                    if (d >= distance)
                        continue;

                    distance = d;
                    otherName = selected[j].name;
                    socket = theirs[b].name;
                }
            }

            return distance < float.MaxValue;
        }

        private static GameObject Spawn(GameObject prefab, Transform parent, Vector3 at, float yaw)
        {
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            instance.transform.SetPositionAndRotation(at, Quaternion.Euler(0f, yaw, 0f));
            instance.name = prefab.name;
            return instance;
        }

        private static float Width(GameObject instance)
        {
            var renderers = instance.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0)
                return 1f;

            var bounds = renderers[0].bounds;
            for (var i = 1; i < renderers.Length; i++)
                bounds.Encapsulate(renderers[i].bounds);

            return bounds.size.x;
        }

        private static void AddGround()
        {
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = $"{Root}_Ground";
            ground.transform.localScale = new Vector3(6f, 1f, 6f);
        }

        /// <summary>The first prefab in the kit folder whose name starts with a prefix.</summary>
        private static GameObject FindKit(string prefix) => FindKitName(prefix);

        /// <summary>Matches a kind by prefix and a size/colour token, so a rename inside a kind still resolves.</summary>
        private static string EndOf(string prefix, string token) => $"{prefix}_{token}";

        private static GameObject FindKitName(string prefix)
        {
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Folder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var name = Path.GetFileNameWithoutExtension(path);
                if (!name.StartsWith(prefix, System.StringComparison.Ordinal))
                    continue;

                return AssetDatabase.LoadAssetAtPath<GameObject>(path);
            }

            return null;
        }
    }
}
#endif
