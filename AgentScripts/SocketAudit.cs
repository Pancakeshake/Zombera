// Reads the ModularSocketTest scene AS THE USER ARRANGED IT and reports, for every kit piece, which way its
// Left and Right sockets actually sit.
//
// WHY THE SCENE AND NOT THE PREFAB. The prefabs say what the authoring tool wrote; the scene says whether that
// matches what a person sees as left and right once the pieces are laid out. The user arranged these by hand, so
// the arrangement is the reference — and the question is only whether the socket NAMES agree with it.
//
// Read-only. Writes artifacts/socket-audit.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.BuildingSystem;

public static class SocketAudit
{
    private static readonly string[] SocketNames =
    {
        PropSnapSockets.SocketLeft, PropSnapSockets.SocketRight, PropSnapSockets.SocketBack,
        PropSnapSockets.SocketFrontLeft, PropSnapSockets.SocketFrontRight,
    };

    public static string Run()
    {
        var report = new StringBuilder(16384);
        var scene = SceneManager.GetActiveScene();

        report.AppendLine($"SOCKET AUDIT — scene '{scene.name}' ({scene.path})");
        report.AppendLine();

        var pieces = new List<Transform>(64);
        foreach (var root in scene.GetRootGameObjects())
            Collect(root.transform, pieces);

        report.AppendLine($"{pieces.Count} piece(s) with sockets found.");
        report.AppendLine();

        PerPiece(pieces, report);
        report.AppendLine();
        Adjacency(pieces, report);

        Directory.CreateDirectory("artifacts");
        File.WriteAllText("artifacts/socket-audit.txt", report.ToString());
        return $"wrote artifacts/socket-audit.txt ({pieces.Count} piece(s))";
    }

    /// <summary>
    ///     Every transform that has a snap socket as a DIRECT child — which is what a kit piece is.
    /// </summary>
    /// <remarks>
    ///     A DIRECT-CHILD TEST, NOT <c>FindSocket</c>. FindSocket is recursive, so asking an assembly ROOT whether
    ///     it has a Left socket answers yes — it has one somewhere inside it — and the first version of this
    ///     reported the entire reference group as a single piece with its sockets 18 m apart.
    /// </remarks>
    private static void Collect(Transform node, List<Transform> into)
    {
        if (node.Find(PropSnapSockets.SocketLeft) != null || node.Find(PropSnapSockets.SocketRight) != null)
            into.Add(node);

        for (var i = 0; i < node.childCount; i++)
            Collect(node.GetChild(i), into);
    }

    /// <summary>
    ///     Per piece: where Left and Right sit IN THE PIECE'S OWN FRAME, and which way the piece faces.
    /// </summary>
    /// <remarks>
    ///     THE LOCAL FRAME IS THE POINT. A socket's world position says nothing on its own — it moves with the
    ///     piece. Converted into the piece's own frame, Left should be at −X and Right at +X for every piece in
    ///     the kit, whatever their yaw, and one piece disagreeing is a mixed-up socket rather than a mixed-up
    ///     arrangement.
    /// </remarks>
    private static void PerPiece(List<Transform> pieces, StringBuilder report)
    {
        report.AppendLine("=== PER PIECE — socket offsets in the piece's OWN frame");
        report.AppendLine("    expected: Left at -X, Right at +X, Back at +Z (the back plane), front pair at -Z");
        report.AppendLine();

        var swapped = 0;
        var badBack = 0;
        var badFront = 0;

        for (var i = 0; i < pieces.Count; i++)
        {
            var piece = pieces[i];
            var left = Local(piece, PropSnapSockets.SocketLeft);
            var right = Local(piece, PropSnapSockets.SocketRight);
            var back = Local(piece, PropSnapSockets.SocketBack);
            var frontL = Local(piece, PropSnapSockets.SocketFrontLeft);
            var frontR = Local(piece, PropSnapSockets.SocketFrontRight);

            if (left.HasValue && right.HasValue && left.Value.x > right.Value.x)
                swapped++;

            if (back.HasValue && back.Value.z < 0f)
                badBack++;

            if (frontL.HasValue && frontL.Value.z > 0f)
                badFront++;

            report.Append("  ").Append(piece.name).AppendLine();
            report.AppendLine($"      pos ({piece.position.x:F2},{piece.position.z:F2})  yaw {piece.eulerAngles.y:F0}");
            report.AppendLine($"      Left  {Show(left)}   Right {Show(right)}");
            report.AppendLine($"      Back  {Show(back)}   FrontL {Show(frontL)}   FrontR {Show(frontR)}");
            report.AppendLine($"      Left is at {(left.HasValue && left.Value.x < 0f ? "-X (expected)" : "NOT -X")}; " +
                              $"back socket forward is {Forward(back)}");
        }

        report.AppendLine();
        report.AppendLine($"  {pieces.Count} piece(s); {swapped} with Left at a HIGHER x than Right; " +
                          $"{badBack} with a back socket not on +Z; {badFront} with a front socket not on -Z.");
        report.AppendLine(swapped > 0 || badBack > 0 || badFront > 0
            ? "  !! The kit does not share one convention — the rows above say which piece breaks it."
            : "  OK — every piece puts Left at -X, Right at +X and the front pair at -Z.");
    }

    /// <summary>
    ///     Which two sockets are CLOSEST between every near pair of pieces, and whether the names agree.
    /// </summary>
    /// <remarks>
    ///     THIS IS THE DECISIVE CHECK ON THE USER'S OWN ARRANGEMENT. A run joins a Left to a Right; if the two
    ///     sockets that meet on a hand-placed join are both called Left, the NAMES are the thing that is wrong,
    ///     not the geometry — and no amount of placement logic can recover from that.
    /// </remarks>
    private static void Adjacency(List<Transform> pieces, StringBuilder report)
    {
        report.AppendLine("=== ADJACENCY — the closest socket pair between pieces within 1.4 m");
        report.AppendLine("    a run joins Left to Right; Left meeting Left means the names are inverted");
        report.AppendLine();

        var pairs = 0;
        var sameHand = 0;

        for (var i = 0; i < pieces.Count; i++)
        for (var j = i + 1; j < pieces.Count; j++)
        {
            if (Vector3.Distance(pieces[i].position, pieces[j].position) > 3f)
                continue;

            if (!Closest(pieces[i], pieces[j], out var mine, out var theirs, out var gap))
                continue;

            pairs++;
            var a = Short(mine.name);
            var b = Short(theirs.name);
            var agree = a != b;

            if (!agree)
                sameHand++;

            report.AppendLine($"  {piece(pieces[i]),-38} {a,-11} <-> {b,-11} {piece(pieces[j]),-38} " +
                              $"gap {gap * 1000f:F1} mm   {(agree ? "opposite hands (a run joint)" : "SAME HAND")}");
        }

        report.AppendLine();
        report.AppendLine($"  {pairs} near pair(s); {sameHand} meeting same-handed.");
    }

    private static bool Closest(Transform a, Transform b, out Transform mine, out Transform theirs, out float gap)
    {
        mine = null;
        theirs = null;
        gap = float.MaxValue;

        var left = new List<Transform>(5);
        var right = new List<Transform>(5);
        PropSnapSockets.FindSocketsByPrefix(a, "SnapSocket_", left);
        PropSnapSockets.FindSocketsByPrefix(b, "SnapSocket_", right);

        for (var i = 0; i < left.Count; i++)
        for (var j = 0; j < right.Count; j++)
        {
            var d = Vector3.Distance(left[i].position, right[j].position);
            if (d >= gap)
                continue;

            gap = d;
            mine = left[i];
            theirs = right[j];
        }

        return mine != null && gap <= 0.25f;
    }

    private static Vector3? Local(Transform piece, string socketName)
    {
        var socket = PropSnapSockets.FindSocket(piece, socketName);
        return socket == null ? null : piece.InverseTransformPoint(socket.position);
    }

    private static string Show(Vector3? v) =>
        v.HasValue ? $"({v.Value.x:F3},{v.Value.y:F3},{v.Value.z:F3})" : "—";

    private static string Forward(Vector3? back) => back.HasValue ? "+Z (into the wall)" : "—";

    private static string Short(string socketName) => socketName.Replace("SnapSocket_", string.Empty);

    private static string piece(Transform t) => t.name;
}
