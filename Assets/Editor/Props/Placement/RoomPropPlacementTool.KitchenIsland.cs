#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.BuildingSystem;

namespace Zombera.Editor
{
    /// <summary>
    ///     Builds the island: a line of base cabinets standing clear of the run, with stools along its far side.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE CABINETS ARE CHAINED SOCKET TO SOCKET, exactly as a wall arm is, so an island's joints come out at the
    ///     same 0.001 mm and its worktop is continuous. They carry the run's own door-style family, because a
    ///     kitchen is one finish, and they are TURNED TO FACE THE WALL so their doors open onto the working aisle
    ///     between the island and the run.
    ///     </para>
    ///     <para>
    ///     EVERYTHING IS PLACED BY MEASUREMENT. The chain builds the line wherever its own pivot conventions leave
    ///     it and the whole thing is then slid so its MEASURED centre lands on the planned one; the stools are slid
    ///     until their MEASURED near edge clears the island's MEASURED far face. That is the same correction the
    ///     wall runs use, and it is what keeps a pivot on the back-left corner of one prefab from quietly putting
    ///     the island half a metre off centre.
    ///     </para>
    ///     <para>
    ///     THE STOOLS ARE CHOSEN BY HEIGHT. The pack's six chairs run from 0.77 m to 1.10 m overall and the palette
    ///     carries no height field, so each candidate is instantiated, MEASURED against the island's own worktop,
    ///     and either kept or destroyed — a dining chair at a breakfast bar has its seat below the worktop with
    ///     nowhere for a person's legs to go.
    ///     </para>
    /// </remarks>
    public static partial class RoomPropPlacementTool
    {
        /// <summary>How far clear of the island's side a stool's near edge stands, in metres.</summary>
        /// <remarks>
        ///     A stool is tucked under a bar, not pushed against it: the seat overhangs the carcass and the knees go
        ///     underneath. 0.05 leaves the stool's near edge just clear of the island's face.
        /// </remarks>
        private const float StoolTuck = 0.05f;

        /// <summary>The shortest overall height that reads as a breakfast-bar stool, in metres.</summary>
        /// <remarks>
        ///     THE ISLAND'S WORKTOP IS AT 0.92 m, so a stool's seat wants to be around 0.65 and the back carries the
        ///     overall height past a metre. Measured on this pack: four chairs at 0.77-0.78 m and two at 1.04 and
        ///     1.10. The two are the stools; the four are dining chairs whose seats sit below the worktop.
        /// </remarks>
        private const float MinStoolHeight = 0.95f;

        /// <summary>Bar length one stool needs to sit at without its neighbour's elbows in the way, in metres.</summary>
        private const float StoolPitch = 0.58f;

        /// <summary>Builds the planned island and its stools, returning everything placed.</summary>
        private static List<GameObject> PlaceIsland(
            Transform container, RoomPropPalette palette, List<RoomPropModule> modules,
            in RoomPropPlacer.PlannedIsland island, in RoomPlacementRequest request, RoomScan.RoomCandidate room,
            Transform root, int seed, List<string> seams)
        {
            var made = new List<GameObject>(island.Cabinets.Count + island.StoolCount);

            // THE ROOM-LOCAL FRAME IS THE REQUEST'S, not the room candidate's: `Interior` there is absolute, and a
            // wall run built from it comes out at the wrong coordinates on every prefab whose kitchen is not at the
            // building origin.
            var runs = RoomPropPlacer.BuildWallRuns(request.Interior);
            var wallRun = WallRunById(runs, island.WallId);
            if (wallRun.Id != island.WallId)
            {
                seams.Add($"  !! island wall {island.WallId} is not this room's");
                return made;
            }

            var axis = root.rotation * (wallRun.RunsAlongX ? Vector3.right : Vector3.forward);
            var across = root.rotation * new Vector3(wallRun.InwardNormal.x, 0f, wallRun.InwardNormal.y);
            var centre = room.ToWorld(root,
                AcrossPoint(wallRun, island.CentreAlong, island.CentreAcross));

            // THE ISLAND FACES THE WALL, so its doors open onto the working aisle. The half-turn is the run's own
            // rotation plus 180: this pack's kitchen modules are authored with local +Z toward the wall, which is
            // what `FacingFlipDegrees` corrects for on the wall run.
            var islandRotation = root.rotation *
                                 Quaternion.Euler(0f, wallRun.Yaw + FacingFlipDegrees + 180f, 0f);

            var previous = (GameObject)null;
            var cursor = centre + axis * (island.Length * 0.5f);

            foreach (var index in island.Cabinets)
            {
                var module = modules[index];
                var instance = InstantiateProp(container, palette, module);
                if (instance == null)
                {
                    seams.Add($"  !! could not resolve island cabinet '{module.Prefab}'");
                    continue;
                }

                if (previous == null)
                {
                    if (!PropSnapSockets.TryPlaceSocketAt(instance.transform, PropSnapSockets.SocketLeft, cursor,
                            islandRotation))
                    {
                        seams.Add($"  !! island cabinet '{module.Prefab}' has no Left socket");
                        Object.DestroyImmediate(instance);
                        continue;
                    }
                }
                else
                {
                    var target = PropSnapSockets.FindSocket(previous.transform, PropSnapSockets.SocketLeft);
                    if (target == null || !PropSnapSockets.TryMateTo(instance.transform,
                            PropSnapSockets.SocketRight, target))
                    {
                        seams.Add($"  !! could not mate island cabinet '{module.Prefab}'");
                        Object.DestroyImmediate(instance);
                        continue;
                    }
                }

                made.Add(instance);
                previous = instance;
            }

            if (made.Count == 0)
            {
                seams.Add("  !! the island built nothing");
                return made;
            }

            // CENTRED IN PLAN ONLY. The planned centre is a point ON THE FLOOR and the built box's centre is half a
            // carcass above it, so subtracting one from the other drops the island by that half — measured, a
            // 0.92 m island with its worktop at 0.658 instead of 1.117, half a cabinet sunk into the slab. Height
            // is not this correction's business: the cabinets were seated on the floor by their socket chain.
            var box = BoundsOfAll(made);
            var slide = centre - box.center;
            slide.y = 0f;

            foreach (var piece in made)
                piece.transform.position += slide;

            box = BoundsOfAll(made);
            seams.Add($"  island: {made.Count} cabinet(s) over {Mathf.Abs(Vector3.Dot(box.size, axis)):F3} m, " +
                      $"worktop y {box.max.y:F3}, at along {Vector3.Dot(box.center, axis):F3} " +
                      $"across {Vector3.Dot(box.center, across):F3}");

            var stools = PlaceStools(container, palette, modules, island, box, axis, across, room, root, seed,
                seams);
            made.AddRange(stools);
            return made;
        }

        /// <summary>Stands the stools along the island's far long side, each measured and height-checked.</summary>
        private static List<GameObject> PlaceStools(
            Transform container, RoomPropPalette palette, List<RoomPropModule> modules,
            in RoomPropPlacer.PlannedIsland island, Bounds islandBox, Vector3 axis, Vector3 across,
            RoomScan.RoomCandidate room, Transform root, int seed, List<string> seams)
        {
            var stools = new List<GameObject>(island.StoolCount);
            if (island.StoolCount <= 0)
                return stools;

            var candidates = RoomPropPlacer.StoolCandidates(modules);
            if (candidates.Count == 0)
            {
                seams.Add("  no seating module in the palette, so no stools were placed");
                return stools;
            }

            // THE SEATING SIDE IS THE ONE THE ISLAND'S DOORS DO NOT FACE. The island is turned to open onto the
            // working aisle, which lies between it and the wall, so the stools go on the FAR side — the one
            // `across` points at, because `across` is the wall's inward normal and the wall is behind the aisle.
            //
            // Getting this backwards puts the stools in the working aisle, standing in front of the doors they are
            // meant to be opposite, with the seating strip behind the bar left empty. Measured: 1.85 m off the wall
            // on a 3.25 m island centre, which is the aisle side.
            var seatSide = across;
            var farFace = Vector3.Dot(islandBox.center, seatSide) +
                          Mathf.Abs(Vector3.Dot(islandBox.extents, seatSide));
            var barAlong = Vector3.Dot(islandBox.center, axis);

            // WHAT THE BAR CAN ACTUALLY SEAT, re-derived from the built island rather than the plan, so a cabinet
            // that failed to resolve cannot leave a stool hanging past the end.
            var builtLength = Mathf.Abs(Vector3.Dot(islandBox.size, axis));
            var seatable = Mathf.Clamp(Mathf.FloorToInt(builtLength / StoolPitch), 0, island.StoolCount);
            if (seatable <= 0)
            {
                seams.Add($"  the island is {builtLength:F2} m long, too short for a stool");
                return stools;
            }

            // FACING BACK AT THE BAR, which is the opposite of the way the stools are offset from it.
            var facing = -across;

            // ONE MODEL FOR THE WHOLE ROW. The seeded offset is taken ONCE and the chair it lands on is the chair
            // for every stool at this island: a bar with a different chair at each place reads as a mistake rather
            // than as variety, which is what it was when each stool drew its own.
            var start = RoomPropPlacer.StoolStartIndex(seed, candidates.Count);
            var first = (GameObject)null;
            var stoolModule = default(RoomPropModule);

            for (var k = 0; k < candidates.Count && first == null; k++)
            {
                var index = candidates[(start + k) % candidates.Count];
                var probe = InstantiateProp(container, palette, modules[index]);
                if (probe == null)
                    continue;

                // THE HEIGHT TEST IS A MEASUREMENT, because the palette carries no height: a chair whose overall
                // height is below the band has its seat under the worktop, which is a dining chair at a bar.
                if (BoundsOf(probe).size.y < MinStoolHeight)
                {
                    Object.DestroyImmediate(probe);
                    continue;
                }

                first = probe;
                stoolModule = modules[index];
            }

            if (first == null)
            {
                seams.Add($"  no stool suited a {islandBox.max.y:F2} m bar — the pack's chairs are measured " +
                          $"against {MinStoolHeight:F2} m overall");
                return stools;
            }

            // WHICH WAY THE CHAIR FACES IS MEASURED FROM ITS OWN SHAPE, not read from the palette's front flag.
            // A chair's tallest part is its BACKREST, so the sitter faces away from wherever the model is tallest —
            // and `FacingYaw` orients the module's declared front, which for a seat is the back. Trusting the flag
            // put every stool with its back to the bar it was sitting at.
            var yaw = FacingAwayFromTheTallEnd(first, facing);

            for (var i = 0; i < seatable; i++)
            {
                var instance = i == 0 ? first : InstantiateProp(container, palette, stoolModule);
                if (instance == null)
                    continue;

                var box = BoundsOf(instance);

                // ON THE FLOOR FIRST, then turned: a prefab's pivot is not necessarily its base, so the chair is
                // seated by its own measured underside rather than assumed to be standing at zero.
                instance.transform.position += Vector3.up * (room.FloorY - box.min.y);
                instance.transform.rotation = root.rotation * Quaternion.Euler(0f, yaw, 0f);

                // ITS OWN SLICE OF THE BAR, then measured into place: a stool whose pivot is at its back rather
                // than its centre still lands with its near edge the tuck clear of the island's face.
                var slice = (i + 0.5f) / seatable - 0.5f;
                var along = barAlong + slice * builtLength;

                box = BoundsOf(instance);
                var nearFace = Vector3.Dot(box.center, seatSide) -
                               Mathf.Abs(Vector3.Dot(box.extents, seatSide));
                instance.transform.position += seatSide * (farFace + StoolTuck - nearFace);

                box = BoundsOf(instance);
                instance.transform.position += axis * (along - Vector3.Dot(box.center, axis));

                stools.Add(instance);
            }

            seams.Add($"{stools.Count} stool(s) of one model ({stoolModule.Prefab}) on the far side of the " +
                      $"island at yaw {yaw:F0} deg, facing back at the bar");
            return stools;
        }

        /// <summary>
        ///     The yaw that points a seat's SITTING side along <paramref name="facing" />.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE TALLEST PART OF A CHAIR IS ITS BACKREST, so the sitter faces the other way. That is measured from
        ///     the mesh rather than taken from <see cref="RoomPropModule.FacingYaw" />, which orients the module's
        ///     DECLARED front — and for a seat the declared front is the back, because the front was measured from
        ///     the shape the same way, by finding the tall end. Orienting the declared front put every stool with
        ///     its back to the bar: the row faced the room instead of the counter.
        ///     </para>
        ///     <para>
        ///     THE TOP OF THE MODEL IS AVERAGED over every vertex in its top 15%, not read off the single highest
        ///     one: a finial or a cushion button would otherwise decide which way a chair faces.
        ///     </para>
        /// </remarks>
        private static float FacingAwayFromTheTallEnd(GameObject seat, Vector3 facing)
        {
            var yaw = Mathf.Atan2(facing.x, facing.z) * Mathf.Rad2Deg;
            return TopOfModelLocalZ(seat) > 0f ? yaw + 180f : yaw;
        }

        /// <summary>
        ///     Where the highest part of a model sits on its own LOCAL Z axis — positive when the back is at local
        ///     +Z, which means the sitter faces local -Z.
        /// </summary>
        private static float TopOfModelLocalZ(GameObject piece)
        {
            var highest = float.NegativeInfinity;
            var samples = new List<(float Y, float Z)>(256);

            foreach (var filter in piece.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = filter.sharedMesh;
                if (mesh == null)
                    continue;

                var toPiece = piece.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                var vertices = mesh.vertices;
                foreach (var vertex in vertices)
                {
                    var local = toPiece.MultiplyPoint3x4(vertex);
                    samples.Add((local.y, local.z));
                    if (local.y > highest)
                        highest = local.y;
                }
            }

            if (samples.Count == 0 || float.IsNegativeInfinity(highest))
                return 0f;

            var cut = highest - Mathf.Max(0.05f, Mathf.Abs(highest) * 0.15f);
            var total = 0f;
            var count = 0;
            foreach (var sample in samples)
            {
                if (sample.Y < cut)
                    continue;

                total += sample.Z;
                count++;
            }

            return count == 0 ? 0f : total / count;
        }

        /// <summary>The world bounds of a whole list of pieces, as one box.</summary>
        private static Bounds BoundsOfAll(List<GameObject> pieces)
        {
            var box = new Bounds();
            var any = false;

            foreach (var piece in pieces)
            {
                if (piece == null)
                    continue;

                var one = BoundsOf(piece);
                if (!any) { box = one; any = true; }
                else box.Encapsulate(one);
            }

            return box;
        }
    }
}
#endif
