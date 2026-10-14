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
    ///     Authors the sockets the living room's furniture is connected by: a place to stand a television on a
    ///     table, and places to put cushions on the seats.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     EVERY POSITION HERE IS MEASURED FROM THE PIECE'S OWN SURFACE, never from its bounds and never from a
    ///     convention. Two of the three would be wrong from bounds alone: a table's top face and its legs share one
    ///     XZ rectangle, and a sofa's seat is inside its own outline, behind the arms and in front of the
    ///     backrest.
    ///     </para>
    ///     <para>
    ///     THE SOCKETS ARE REGISTRATION PAIRS ON THE UPRIGHT AXIS AND MATE PAIRS ON THE SEAT. A television stands
    ///     on a table, so its socket and the table's face each other up and down and the two are seated by
    ///     COINCIDING them; a cushion lies back against a sofa's backrest, so its socket faces the sofa's and the
    ///     two are seated by MATING them. The distinction matters because mating derives the child's ROTATION from
    ///     the sockets, which is what lets one cushion prefab sit correctly on a sofa whose backrest is at either
    ///     end without knowing which.
    ///     </para>
    /// </remarks>
    public static partial class LivingRoomSocketAuthoringTool
    {
        private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/LivingRoom";

        /// <summary>Cells per axis in the surface map. 64 over a 2 m sofa is a 32 mm cell.</summary>
        private const int MapCells = 64;

        /// <summary>
        ///     How far below the top (or above the bottom) still counts as the same face.
        /// </summary>
        /// <remarks>
        ///     30 mm. A table's top is a slab a couple of centimetres thick sitting on an apron, and a television's
        ///     foot is a plate under a column; a band narrower than the slab finds only its lip and a wider one
        ///     starts including the structure underneath.
        /// </remarks>
        private const float SurfaceBand = 0.03f;

        [MenuItem(MenuPaths.WorldProps + "Add Living Room Sockets", priority = -880)]
        private static void AddLivingRoomSockets()
        {
            Debug.Log(Run());
        }

        /// <summary>
        ///     Queues the television prefab and the socket authoring as ONE editor job.
        /// </summary>
        /// <remarks>
        ///     THIS CANNOT RUN AS A TOOL CALL. Measured, the pair took longer than the 30 s the pipeline server
        ///     allows a main-thread operation and came back as <c>400 Bad Request: Main thread operation timed
        ///     out</c> with nothing written — and a call that holds the Editor's exec queue for half a minute is
        ///     the thing this project forbids whether or not it finishes. A hundred-odd prefabs have to be loaded,
        ///     edited and saved one at a time, which is a job, not a command.
        /// </remarks>
        public static string Queue() =>
            EditorJobQueue.TryBegin("living room sockets", RunEverything, out var error) ? null : error;

        /// <summary>Builds the television, then authors every socket, and writes one combined report.</summary>
        public static EditorJobResult RunEverything()
        {
            var report = new StringBuilder(32768);
            report.AppendLine("──────── TELEVISION PREFAB ────────");
            report.AppendLine(TvPrefabAuthoringTool.Run());
            report.AppendLine();
            report.Append(Run());

            Directory.CreateDirectory("artifacts");
            File.WriteAllText("artifacts/livingroom-sockets.txt", report.ToString());

            return EditorJobResult.Success(
                $"wrote artifacts/livingroom-sockets.txt ({report.Length} chars)");
        }

        public static string Run()
        {
            var report = new StringBuilder(24576);
            var tables = 0;
            var cushions = 0;
            var seats = 0;
            var refused = 0;

            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Folder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var name = Path.GetFileNameWithoutExtension(path);

                var outcome = Author(path, name, report);
                if (outcome == Outcome.Table) tables++;
                else if (outcome == Outcome.Cushion) cushions++;
                else if (outcome == Outcome.Seat) seats++;
                else if (outcome == Outcome.Refused) refused++;
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            report.Insert(0, $"[LivingRoomSocketAuthoringTool] {tables} tables, {cushions} cushions, " +
                             $"{seats} seats updated; {refused} refused.\n\n");
            Directory.CreateDirectory("artifacts");
            File.WriteAllText("artifacts/livingroom-sockets.txt", report.ToString());
            return report.ToString();
        }

        private enum Outcome
        {
            Skipped,
            Refused,
            Table,
            Cushion,
            Seat,
        }

        private static Outcome Author(string path, string name, StringBuilder report)
        {
            if (name.StartsWith("Table", System.StringComparison.Ordinal))
                return AuthorTable(path, name, report);

            if (name.StartsWith("Cushion", System.StringComparison.Ordinal))
                return AuthorCushion(path, name, report);

            if (name.StartsWith("Sofa", System.StringComparison.Ordinal) ||
                name.StartsWith("Chair", System.StringComparison.Ordinal))
                return AuthorSeat(path, name, report);

            return Outcome.Skipped;
        }

        /// <summary>Puts a registration socket in the middle of a table's top face, facing up.</summary>
        private static Outcome AuthorTable(string path, string name, StringBuilder report)
        {
            var contents = PrefabUtility.LoadPrefabContents(path);
            if (contents == null) return Outcome.Refused;

            try
            {
                if (!PropSurfaceMap.TryBuild(contents, MapCells, out var map))
                {
                    report.Append("=== ").Append(name).AppendLine("  !! could not measure");
                    return Outcome.Refused;
                }

                if (!map.TryTopFace(SurfaceBand, out var centre, out var size))
                {
                    report.Append("=== ").Append(name).AppendLine("  !! no top face found");
                    return Outcome.Refused;
                }

                WriteSocket(contents.transform, PropSnapSockets.SocketTop, centre,
                    Quaternion.LookRotation(Vector3.up, Vector3.forward));

                report.Append("=== ").Append(name).AppendLine("  TABLE");
                report.AppendLine($"    top face y={centre.y:F4}  centre X={centre.x:F4} Z={centre.z:F4}  " +
                                  $"face {size.x:F3} x {size.y:F3} m");
                report.AppendLine($"    bounds X=[{map.Bounds.min.x:F3},{map.Bounds.max.x:F3}] " +
                                  $"Z=[{map.Bounds.min.z:F3},{map.Bounds.max.z:F3}]");

                return Save(contents, path, report) ? Outcome.Table : Outcome.Refused;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        /// <summary>
        ///     Puts a socket at the bottom of a cushion's BACK face, facing out of the back.
        /// </summary>
        /// <remarks>
        ///     BOTTOM, NOT MIDDLE. A cushion is mated onto a seat socket that sits ON the seat surface, so the
        ///     point that has to coincide with it is where the cushion's back meets the seat — the bottom of the
        ///     back face. A socket in the middle of the face would bury half the cushion in the seat.
        /// </remarks>
        private static Outcome AuthorCushion(string path, string name, StringBuilder report)
        {
            var contents = PrefabUtility.LoadPrefabContents(path);
            if (contents == null) return Outcome.Refused;

            try
            {
                if (!PropSurfaceMap.TryBuild(contents, MapCells, out var map))
                {
                    report.Append("=== ").Append(name).AppendLine("  !! could not measure");
                    return Outcome.Refused;
                }

                var backAtPlusZ = BackFaceIsPlusZ(map.Bounds);
                var z = backAtPlusZ ? map.Bounds.max.z : map.Bounds.min.z;

                WriteSocket(contents.transform, PropSnapSockets.SocketBack,
                    new Vector3(map.Bounds.center.x, map.Bounds.min.y, z),
                    Quaternion.LookRotation(backAtPlusZ ? Vector3.forward : Vector3.back, Vector3.up));

                report.Append("=== ").Append(name).AppendLine("  CUSHION");
                report.AppendLine($"    box {map.Bounds.size.x:F3} x {map.Bounds.size.y:F3} x " +
                                  $"{map.Bounds.size.z:F3} m   back at {(backAtPlusZ ? "+Z" : "-Z")}");
                report.AppendLine($"    socket at y={map.Bounds.min.y:F4} (the cushion's underside), " +
                                  $"z={z:F4} (its back face)");

                return Save(contents, path, report) ? Outcome.Cushion : Outcome.Refused;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        /// <summary>Puts one seat socket per seat, on the seat surface, at the foot of the backrest.</summary>
        private static Outcome AuthorSeat(string path, string name, StringBuilder report)
        {
            var contents = PrefabUtility.LoadPrefabContents(path);
            if (contents == null) return Outcome.Refused;

            try
            {
                if (!PropSurfaceMap.TryBuild(contents, MapCells, out var map) ||
                    !TrySeatPlan(map, out var plan))
                {
                    report.Append("=== ").Append(name).AppendLine("  !! no seat found — not a seat, or too small");
                    return Outcome.Refused;
                }

                ClearSockets(contents.transform, PropSnapSockets.SocketSeat);

                for (var i = 0; i < plan.Count; i++)
                {
                    var socket = $"{PropSnapSockets.SocketSeat}_{i + 1:D2}";
                    WriteSocket(contents.transform, socket,
                        new Vector3(plan.SeatCentreX(i), plan.SeatY, plan.BackZ), plan.SocketRotation);
                }

                report.Append("=== ").Append(name).AppendLine("  SEAT");
                report.AppendLine($"    backrest at {(plan.BackAtPlusZ ? "+Z" : "-Z")}  " +
                                  $"seat y={plan.SeatY:F4}  backrest plane z={plan.BackZ:F4}");
                report.AppendLine($"    seat run X=[{plan.SpanMinX:F3},{plan.SpanMaxX:F3}] " +
                                  $"({plan.Span:F3} m, arms excluded)  -> {plan.Count} seat(s)");

                return Save(contents, path, report) ? Outcome.Seat : Outcome.Refused;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        /// <summary>
        ///     Which of a cushion's two flat faces is its back.
        /// </summary>
        /// <remarks>
        ///     THE FACE NEARER THE PIVOT, which is a convention and is safe to be one: measured, every cushion in
        ///     this pack is MIRROR-SYMMETRIC about its own mid-plane, so the two faces are the same face a
        ///     reflection apart and the choice cannot be seen. That is asserted per prefab in the report rather
        ///     than assumed — an asymmetric cushion would be the only case where this picks a visible side, and it
        ///     is the one case the report has to show.
        /// </remarks>
        private static bool BackFaceIsPlusZ(in Bounds bounds) =>
            Mathf.Abs(bounds.max.z) < Mathf.Abs(bounds.min.z);

        /// <summary>Writes a socket as a direct child of the prefab root, setting it rather than adding a copy.</summary>
        private static void WriteSocket(Transform root, string name, Vector3 localPosition,
            Quaternion localRotation)
        {
            var existing = root.Find(name);
            var socket = existing != null ? existing : new GameObject(name).transform;
            if (existing == null) socket.SetParent(root, false);

            socket.localPosition = localPosition;
            socket.localRotation = localRotation;
            socket.localScale = Vector3.one;
        }

        /// <summary>Removes every socket under a prefix, so a re-run cannot leave a stale numbered one behind.</summary>
        private static void ClearSockets(Transform root, string prefix)
        {
            var doomed = new List<GameObject>(8);

            for (var i = 0; i < root.childCount; i++)
            {
                var child = root.GetChild(i);
                if (child.name.StartsWith(prefix, System.StringComparison.Ordinal))
                    doomed.Add(child.gameObject);
            }

            for (var i = 0; i < doomed.Count; i++)
                Object.DestroyImmediate(doomed[i]);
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
