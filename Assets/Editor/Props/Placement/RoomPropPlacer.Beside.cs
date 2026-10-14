#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     The ATTACHMENT phase of <see cref="RoomPropPlacer"/>: pieces that stand BESIDE another placed piece
    ///     rather than wherever there is room — a toilet-roll holder next to a toilet.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY THIS IS NOT A ROLE. A role seats one module and lets the placer choose where; a preferred group
    ///     guarantees a piece is in the ROOM. Neither can say "within 0.8 m of the toilet along the toilet's own
    ///     wall", and that is the requirement: a tissue holder across the bathroom from the toilet is not a
    ///     tissue holder for the toilet.
    ///     </para>
    ///     <para>
    ///     IT RUNS BEFORE THE OPTIONAL PASS AND THE FILL, because it needs wall that is still free and because the
    ///     stretch beside an anchor is exactly what an accessory looking for a home would otherwise take. It does
    ///     not move the anchor: an attachment that will not fit inside its reach is DROPPED and reported, which is
    ///     the same answer every other optional piece gives.
    ///     </para>
    /// </remarks>
    public static partial class RoomPropPlacer
    {
        /// <summary>How far apart the positions tried beside an anchor are, in metres.</summary>
        private const float AttachmentStep = 0.05f;

        /// <summary>Salt base for the attachment draws, kept clear of the other phases.</summary>
        private const int AttachSalt = 8209;

        /// <summary>Stands every declared attachment beside a placed anchor of its own role.</summary>
        private static void AddAttachments(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            List<RoomPropPlacement> into)
        {
            if (request.Attachments.Count == 0 || into == null || into.Count == 0)
                return;

            var runs = BuildWallRuns(request.Interior);

            for (var a = 0; a < request.Attachments.Count; a++)
            {
                var rule = request.Attachments[a];
                var anchors = 0;
                var seated = 0;

                // The anchor list is walked by INDEX and `into` grows as pieces attach, so the bound is taken
                // once: a piece attached by this rule is never itself an anchor for it.
                var anchorCount = into.Count;
                for (var i = 0; i < anchorCount; i++)
                {
                    var anchor = ModuleOf(catalog, into[i]);
                    if (!anchor.IsValid || anchor.Role != rule.AnchorRole)
                        continue;

                    anchors++;
                    if (SeatAttachment(request, catalog, rule, runs, into, i, AttachSalt + seated))
                        seated++;
                }

                if (anchors > 0 && seated == 0)
                    Debug.LogWarning($"[PropPlacement] {request.Label}: no {rule.Role} piece matching " +
                                     $"'{string.Join("|", rule.Prefixes)}' has room within {rule.Reach:F2} m of " +
                                     $"any {rule.AnchorRole} — left out rather than moved away from it.");
            }
        }

        /// <summary>One attachment, tried against one anchor, on each side of it in turn.</summary>
        private static bool SeatAttachment(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            in RoomPlacementRequest.Attachment rule,
            List<WallRun> runs,
            List<RoomPropPlacement> into,
            int anchorIndex,
            int salt)
        {
            var anchor = ModuleOf(catalog, into[anchorIndex]);

            // THE ANCHOR'S OWN WALL, and its NEAREST one — the same rule the bedside pair uses, because a piece in
            // a corner touches two walls and only one of them is the one it stands against.
            var host = HostWallOf(anchor, runs, into[anchorIndex]);
            if (host.Id < 0)
                return false;

            var matches = AttachmentCandidates(catalog, rule);
            if (matches.Count == 0)
                return false;

            var span = FootprintOf(into[anchorIndex], anchor);
            var low = host.RunsAlongX ? span.xMin : span.yMin;
            var high = host.RunsAlongX ? span.xMax : span.yMax;

            // WITHIN REACH FIRST, THEN ANYWHERE ON THE ANCHOR'S OWN WALL. The rule says "beside", so the nearest
            // position that works wins; but a holder at the far end of the TOILET'S OWN WALL is still a holder for
            // that toilet, and a bathroom with no holder at all is the worse answer — measured, a hard reach left
            // 13 of 32 bathrooms without one while every other piece of the set was seated.
            for (var pass = 0; pass < 2; pass++)
            {
                var bound = pass == 0 ? rule.Reach : float.MaxValue;

                // BEFORE THE ANCHOR FIRST, then after it: wall clutter on the near side of a toilet is where a
                // person looks for it, and a fixed order keeps a given room reproducible.
                if (TrySweepFromAnchor(request, catalog, rule, host, matches, into, low, high, true, salt, bound))
                    return true;

                if (TrySweepFromAnchor(request, catalog, rule, host, matches, into, low, high, false, salt, bound))
                    return true;
            }

            return false;
        }

        /// <summary>The modules an attachment rule accepts, smallest first.</summary>
        private static List<RoomPropModule> AttachmentCandidates(
            IReadOnlyList<RoomPropModule> catalog, in RoomPlacementRequest.Attachment rule)
        {
            var found = new List<RoomPropModule>(4);

            for (var i = 0; i < catalog.Count; i++)
                if (rule.Matches(catalog[i]))
                    found.Add(catalog[i]);

            found.Sort((a, b) =>
            {
                var byRun = a.AxisFootprint.CompareTo(b.AxisFootprint);
                return byRun != 0 ? byRun : string.CompareOrdinal(a.Prefab, b.Prefab);
            });

            return found;
        }

        /// <summary>
        ///     Sweeps outward from one side of the anchor for the nearest position that takes a piece.
        /// </summary>
        /// <remarks>
        ///     NEAREST FIRST IS THE POINT. The rule says the piece belongs BESIDE the anchor, so the search starts
        ///     at the declared gap and walks away from it; the first position that fits is the closest one that
        ///     does, rather than an arbitrary spot anywhere inside the reach. <paramref name="bound"/> is how far
        ///     out this pass may look — the declared reach, or the whole wall on the second pass.
        /// </remarks>
        private static bool TrySweepFromAnchor(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            in RoomPlacementRequest.Attachment rule,
            in WallRun host,
            List<RoomPropModule> matches,
            List<RoomPropPlacement> into,
            float anchorLow,
            float anchorHigh,
            bool before,
            int salt,
            float bound)
        {
            for (var attempt = 0; attempt < matches.Count; attempt++)
            {
                var module = matches[(salt + attempt) % matches.Count];
                var width = module.FootprintOn(host.RunsAlongX);
                if (width <= 0f)
                    continue;

                for (var gap = rule.Gap; gap <= bound; gap += AttachmentStep)
                {
                    var lowEdge = before ? anchorLow - gap - width : anchorHigh + gap;

                    // OFF THE END OF THE WALL: nothing further out can fit either, so this side is finished.
                    if (lowEdge < host.RunStart + request.EndInset - FitSlack ||
                        lowEdge + width > host.RunEnd - request.EndInset + FitSlack)
                        break;

                    if (TryAttachmentAt(request, catalog, rule, host, module, width, lowEdge, into))
                        return true;
                }
            }

            return false;
        }

        /// <summary>Tests one position for an attachment and adds it when it is clear.</summary>
        private static bool TryAttachmentAt(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            in RoomPlacementRequest.Attachment rule,
            in WallRun host,
            in RoomPropModule module,
            float width,
            float lowEdge,
            List<RoomPropPlacement> into)
        {
            // A DOORWAY'S OWN STRETCH IS NOT AN ATTACHMENT SITE either — the same interval every other phase
            // subtracts, so a holder is never mounted across an opening.
            if (TryGetDoorInterval(host, request.Doorways, request.DoorBand, out var doorFrom, out var doorTo) &&
                doorFrom < lowEdge + width && doorTo > lowEdge)
                return false;

            // WALL CLUTTER MUST NOT CROSS A WINDOW, which is the rule the optional pass already works to.
            if (module.WallBacked &&
                OverlapsWindow(host, lowEdge, lowEdge + width, request.Windows, request.WindowBand))
                return false;

            var candidate = BuildPlacement(request, module, rule.Role, host,
                lowEdge - SeatedRunMin(module, host));

            if (ClashesWithAny(request, FootprintOf(candidate, module), into, catalog))
                return false;

            into.Add(candidate);
            return true;
        }
    }
}
#endif
