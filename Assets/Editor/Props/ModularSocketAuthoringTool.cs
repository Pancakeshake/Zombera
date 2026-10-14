#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.BuildingSystem;

namespace Zombera.Editor
{
    /// <summary>
    ///     Authors the snap sockets that let the modular sofa pieces join into a run.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     IT USES THE KITCHEN RUN'S CONVENTION UNCHANGED, because that convention is already the right shape for
    ///     this and has been proved on a hundred cabinets. Left and Right sit on the SAME TWO DATUMS — the floor
    ///     plane and the back plane — so mating one piece's Left onto its neighbour's Right lines them up along
    ///     the run and flat against the wall in one operation, and the mate works at any yaw, so a piece turned to
    ///     follow a wall round a corner needs no special case.
    ///     </para>
    ///     <para>
    ///     THE BACK PLANE IS MAX Z, NOT MIN. This pack's seating is authored facing local −Z, which is the same
    ///     trap the kitchen cabinets are documented under — the door slab is at min Z there and here the seat runs
    ///     out to −Z with the backrest at +Z. A socket put on min Z would sit in the front of the sofa and every
    ///     joint would be a piece out of place.
    ///     </para>
    ///     <para>
    ///     THE OTTOMANS GET NOTHING, by instruction: they butt against a run rather than continuing it, so a run
    ///     socket on one would invite a joint that leaves a step.
    ///     </para>
    ///     <para>
    ///     THE CORNERS GET THE FULL SET AND LET THE PLACEMENT CHOOSE. A corner turns the run through ninety
    ///     degrees, so it offers a joint on an X face AND one on a Z face, and WHICH of each applies depends on
    ///     which way the L turns — a fact about the arrangement, not about the prefab. That is exactly why the
    ///     kitchen corners carry Left, Right and a front pair rather than one socket: the placer picks the pair
    ///     that applies.
    ///     </para>
    /// </remarks>
    public static class ModularSocketAuthoringTool
    {
        private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/LivingRoom";

        /// <summary>Sides whose name marks them as part of the modular set.</summary>
        private static readonly string[] ModularPrefixes =
        {
            "RunPiece", "Left_End", "Right_End", "Left_Corner", "Right_Corner",
        };

        /// <summary>Pieces deliberately left without run sockets, and why, so the report can say so.</summary>
        private static readonly string[] NoRunSockets = { "Ottoman" };

        /// <summary>Sockets cleared before a write, so a renamed piece cannot keep a stale joint.</summary>
        private static readonly string[] AuthoredNames =
        {
            PropSnapSockets.SocketLeft, PropSnapSockets.SocketRight, PropSnapSockets.SocketBack,
            PropSnapSockets.SocketFrontLeft, PropSnapSockets.SocketFrontRight,
        };

        public static string Queue() =>
            EditorJobQueue.TryBegin("author modular sockets", Job, out var error) ? null : error;

        private static EditorJobResult Job() => EditorJobResult.Success(Apply());

        [MenuItem(MenuPaths.WorldProps + "Add Modular Sofa Sockets", priority = -876)]
        private static void AddFromMenu()
        {
            Debug.Log(Apply());
        }

        public static string Apply()
        {
            var report = new StringBuilder(8192);
            var jointed = 0;
            var corners = 0;
            var skipped = 0;

            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Folder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var name = Path.GetFileNameWithoutExtension(path);

                if (IsSkipped(name))
                {
                    skipped++;
                    continue;
                }

                var isCorner = name.StartsWith("Left_Corner", System.StringComparison.Ordinal) ||
                               name.StartsWith("Right_Corner", System.StringComparison.Ordinal);
                var isJointed = isCorner || StartsWithAny(name, ModularPrefixes);

                if (!isJointed) continue;

                if (Author(path, name, isCorner, report))
                {
                    jointed++;
                    if (isCorner) corners++;
                }
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            report.Insert(0, $"[ModularSocketAuthoringTool] {jointed} piece(s) jointed, {corners} of them " +
                             $"corners; {skipped} ottoman(s) left plain.\n");
            Directory.CreateDirectory("artifacts");
            File.WriteAllText("artifacts/modular-sockets.txt", report.ToString());
            return $"wrote artifacts/modular-sockets.txt ({jointed} jointed)";
        }

        private static bool IsSkipped(string name) => StartsWithAny(name, NoRunSockets);

        private static bool StartsWithAny(string name, string[] prefixes)
        {
            for (var i = 0; i < prefixes.Length; i++)
                if (name.StartsWith(prefixes[i], System.StringComparison.Ordinal))
                    return true;

            return false;
        }

        private static bool Author(string path, string name, bool isCorner, StringBuilder report)
        {
            var contents = PrefabUtility.LoadPrefabContents(path);
            if (contents == null) return false;

            try
            {
                if (!TryFrame(contents, out var frame))
                {
                    report.Append("=== ").Append(name).AppendLine("  !! no geometry to measure");
                    return false;
                }

                ClearSockets(contents.transform);

                var up = Vector3.up;

                // The run ends, on the back plane and the floor. Forward points OUT along the run, so a mate
                // faces the two sockets at each other.
                Write(contents.transform, PropSnapSockets.SocketLeft,
                    new Vector3(frame.MinX, frame.Floor, frame.BackZ),
                    Quaternion.LookRotation(Vector3.left, up));

                Write(contents.transform, PropSnapSockets.SocketRight,
                    new Vector3(frame.MaxX, frame.Floor, frame.BackZ),
                    Quaternion.LookRotation(Vector3.right, up));

                // The wall face. Forward points out of the back, at the plaster.
                Write(contents.transform, PropSnapSockets.SocketBack,
                    new Vector3(frame.CentreX, frame.Floor, frame.BackZ),
                    Quaternion.LookRotation(Vector3.forward, up));

                if (isCorner) WriteCornerFronts(contents.transform, frame, up);

                report.Append("=== ").Append(name).AppendLine(isCorner ? "  CORNER" : "  RUN PIECE");
                report.AppendLine($"    run X=[{frame.MinX:F4},{frame.MaxX:F4}]  floor y={frame.Floor:F4}  " +
                                  $"back plane z={frame.BackZ:F4}");
                return Save(contents, path, report);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        /// <summary>
        ///     The perpendicular pair on a corner's FRONT face, one at each end of it.
        /// </summary>
        /// <remarks>
        ///     A corner's second joint is on the face the returning run comes back along, and for this pack that
        ///     is the front — the seating faces −Z, so the arm that turns the corner runs forward of the piece
        ///     rather than behind it. Two of them because the L can turn either way, and the placement knows which
        ///     applies while the prefab cannot.
        /// </remarks>
        private static void WriteCornerFronts(Transform root, in Frame frame, Vector3 up)
        {
            Write(root, PropSnapSockets.SocketFrontLeft, new Vector3(frame.MinX, frame.Floor, frame.FrontZ),
                Quaternion.LookRotation(Vector3.back, up));

            Write(root, PropSnapSockets.SocketFrontRight, new Vector3(frame.MaxX, frame.Floor, frame.FrontZ),
                Quaternion.LookRotation(Vector3.back, up));
        }

        /// <summary>The datums a run joint sits on, in the prefab root's own frame.</summary>
        private readonly struct Frame
        {
            public readonly float MinX, MaxX, CentreX;
            public readonly float FrontZ, BackZ, Floor;

            public Frame(float minX, float maxX, float frontZ, float backZ, float floor)
            {
                MinX = minX;
                MaxX = maxX;
                CentreX = (minX + maxX) * 0.5f;
                FrontZ = frontZ;
                BackZ = backZ;
                Floor = floor;
            }
        }

        /// <summary>
        ///     Measures the piece in root-local space, with the back taken as MAX Z.
        /// </summary>
        /// <remarks>
        ///     Read from vertices rather than from <c>Renderer.bounds</c>: those are axis-aligned in WORLD space
        ///     and grow when the object is rotated, which a prefab loaded for editing does not promise to be free
        ///     of. A bounds that changes with rotation is not a datum.
        /// </remarks>
        private static bool TryFrame(GameObject prefab, out Frame frame)
        {
            frame = default;

            var toRoot = prefab.transform.worldToLocalMatrix;
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            var any = false;

            foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = filter.sharedMesh;
                if (mesh == null) continue;

                var matrix = toRoot * filter.transform.localToWorldMatrix;
                var vertices = mesh.vertices;

                for (var i = 0; i < vertices.Length; i++)
                {
                    var v = matrix.MultiplyPoint3x4(vertices[i]);
                    min = Vector3.Min(min, v);
                    max = Vector3.Max(max, v);
                    any = true;
                }
            }

            if (!any) return false;

            frame = new Frame(min.x, max.x, min.z, max.z, min.y);
            return true;
        }

        private static void ClearSockets(Transform root)
        {
            var doomed = new List<GameObject>(4);

            for (var i = 0; i < root.childCount; i++)
            {
                var child = root.GetChild(i);
                for (var n = 0; n < AuthoredNames.Length; n++)
                    if (child.name == AuthoredNames[n]) doomed.Add(child.gameObject);
            }

            for (var i = 0; i < doomed.Count; i++) Object.DestroyImmediate(doomed[i]);
        }

        private static void Write(Transform root, string name, Vector3 localPosition, Quaternion localRotation)
        {
            var existing = root.Find(name);
            var socket = existing != null ? existing : new GameObject(name).transform;
            if (existing == null) socket.SetParent(root, false);

            socket.localPosition = localPosition;
            socket.localRotation = localRotation;
            socket.localScale = Vector3.one;
        }

        private static bool Save(GameObject contents, string path, StringBuilder report)
        {
            PrefabUtility.SaveAsPrefabAsset(contents, path, out var ok);
            if (!ok) report.AppendLine("    !! save failed");
            return ok;
        }
    }
}
#endif
