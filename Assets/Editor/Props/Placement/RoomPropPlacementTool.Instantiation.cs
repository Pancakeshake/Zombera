// Instantiates room props and mates child props to their sockets.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.BuildingSystem;
using Zombera.Data;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacementTool
    {
        /// <summary>
        ///     Called with each instance the moment it is positioned, so a caller can re-seat it by its sockets.
        /// </summary>
        /// <remarks>
        ///     THE FITTED RUN NEEDS THIS because a socket chain is the only thing that makes a run continuous: each
        ///     piece's Left socket mates the previous piece's Right socket, which is exact to 0.0005 mm, whereas
        ///     placing pivots from summed widths accumulates the joint overlap into a visible gap. The hook is a
        ///     callback rather than a second instantiation path so the prefab resolution, the source-folder hint
        ///     and the child spawning stay in one place.
        /// </remarks>
        public delegate void PlacedHook(int index, in RoomPropPlacement placement, GameObject instance);

        private static int InstantiateAll(
            Transform container, Transform root, RoomScan.RoomCandidate room,
            RoomPropPalette palette, List<RoomPropPlacement> placements, PlacedHook afterPlace = null)
        {
            var made = 0;

            // Resolved once per place, not once per prop: the mapping from a prop's name to the folder the
            // palette listed it in is what lets a prop that exists in two sets resolve to the right one.
            var sourceFolders = BuildSourceFolderLookup(palette);

            for (var i = 0; i < placements.Count; i++)
            {
                var p = placements[i];
                sourceFolders.TryGetValue(p.Prefab, out var hint);
                var prefab = ResolveProp(palette, p.Prefab, p.Guid, hint);
                if (prefab == null)
                {
                    Debug.LogWarning($"[PropPlacement] Missing prop prefab '{p.Prefab}'.");
                    continue;
                }

                var world = room.ToWorld(root, p.Pivot);
                var rotation = root.rotation * Quaternion.Euler(0f, p.Yaw, 0f);

                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, container);
                instance.transform.SetPositionAndRotation(world, rotation);
                instance.name = p.Prefab;
                made++;

                // The hook runs BEFORE the children are spawned, so a child placed off its parent follows the
                // parent's final socket-seated pose rather than the pose it was briefly in.
                afterPlace?.Invoke(i, in p, instance);

                made += InstantiateChildren(container, root, room, palette, p, rotation, instance.transform);
            }

            return made;
        }

        /// <summary>
        ///     Spawns the children a placed prop owns — a basin on a vanity — at their authored height.
        /// </summary>
        private static int InstantiateChildren(
            Transform container, Transform root, RoomScan.RoomCandidate room,
            RoomPropPalette palette, in RoomPropPlacement parent, Quaternion rotation,
            Transform parentInstance)
        {
            var rules = palette.ChildrenFor(parent.Prefab);

            // A ROLE RULE IS LOOKED UP TOO, so a cushion can be placed on any seat. Kept as a second list rather
            // than merged into ChildrenFor: that one answers "does this exact prefab take a child", which is a
            // different question from "does anything you sit on take one".
            rules.AddRange(palette.ChildrenForRole(parent.Role));
            var made = 0;

            for (var i = 0; i < rules.Count; i++)
            {
                var rule = rules[i];
                var variants = ResolveChildVariants(palette, rule);
                if (variants.Count == 0)
                {
                    Debug.LogWarning($"[PropPlacement] Missing child prefab '{rule.prefabName}' " +
                                     $"for '{parent.Prefab}'.");
                    continue;
                }

                var childPrefab = variants[0];

                if (HasSocketPair(rule))
                {
                    made += InstantiateSocketChildren(container, parentInstance, parent, rule, variants);
                    continue;
                }

                // The child inherits the parent's XZ and yaw but takes its own authored height, which is
                // what makes a basin's floating origin correct rather than an approximation.
                var local = ChildRoomLocal(palette, parent, childPrefab, rule.height);
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(childPrefab, container);
                instance.transform.SetPositionAndRotation(room.ToWorld(root, local), rotation);
                instance.name = rule.prefabName;
                made++;
            }

            return made;
        }

        /// <summary>True when a child rule connects by sockets rather than by an authored height.</summary>
        private static bool HasSocketPair(RoomPropPaletteChild rule) =>
            !string.IsNullOrEmpty(rule.parentSocket) && !string.IsNullOrEmpty(rule.childSocket);

        /// <summary>
        ///     Connects a child to EVERY socket on its parent whose name starts with the rule's socket name, and
        ///     mates each one onto it.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     ONE CHILD PER SOCKET IS THE WHOLE POINT OF THE NUMBERED ONES. A three-seat sofa carries
        ///     <c>SnapSocket_Seat_01</c> to <c>_03</c>, and a rule naming <c>SnapSocket_Seat</c> dresses all
        ///     three; a rule that took only the first would leave two seats bare and look like a bug in the
        ///     sofa rather than in the rule.
        ///     </para>
        ///     <para>
        ///     THE MATE GIVES THE CHILD ITS ROTATION AS WELL AS ITS POSITION, which is what an authored height
        ///     cannot do. A cushion's socket points OUT of its back and a seat's points OUT of the seat, so
        ///     mating them turns the cushion to face the room whichever way round its sofa was authored — and it
        ///     is the sofa that decides that, not this code.
        ///     </para>
        /// </remarks>
        private static int InstantiateSocketChildren(
            Transform container, Transform parentInstance, in RoomPropPlacement parent,
            RoomPropPaletteChild rule, List<GameObject> variants)
        {
            if (parentInstance == null)
                return 0;

            var sockets = new List<Transform>(4);
            PropSnapSockets.FindSocketsByPrefix(parentInstance, rule.parentSocket, sockets);

            if (sockets.Count == 0)
            {
                Debug.LogWarning($"[PropPlacement] '{parentInstance.name}' has no {rule.parentSocket} socket, " +
                                 $"so '{rule.prefabName}' has nothing to connect to.");
                return 0;
            }

            // ONE VARIANT FOR THE WHOLE LOUNGE. Cycling per socket — which is what this did — put a different
            // cushion on every seat of the same sofa, and a different one again on the next sofa of the same
            // run. See VariantFor.
            var made = 0;
            var pick = VariantFor(parent, parentInstance, variants.Count, rule.prefabName);

            for (var i = 0; i < sockets.Count; i++)
            {
                var childPrefab = variants[pick];
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(childPrefab, container);
                instance.name = childPrefab.name;

                if (!TryMateChild(instance.transform, rule.childSocket, sockets[i]))
                {
                    Object.DestroyImmediate(instance);
                    break;
                }

                made++;
            }

            return made;
        }

        /// <summary>Which variant dresses a prop's seats — ONE PER LOUNGE, not one per seat.</summary>
        /// <remarks>
        ///     A LOUNGE IS ONE PIECE OF FURNITURE however many props it is made of. Every seat in one lounge
        ///     therefore draws the same cushion, and two lounges draw independently — which is the difference
        ///     between a sofa set and a jumble sale. A prop in no lounge falls back to its own position, so a
        ///     loose chair still differs from the chair beside it.
        /// </remarks>
        private static int VariantFor(
            in RoomPropPlacement parent, Transform parentInstance, int count, string key)
        {
            if (count <= 1)
                return 0;

            if (parent.Group != 0)
                return (parent.Group & 0x7FFFFFFF) % count;

            return VariantOffset(parentInstance.position, count, key);
        }

        /// <summary>
        ///     Every prefab a child rule may draw from, by PREFIX, most specific first.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A RULE THAT NAMES ONE PREFAB DRESSES EVERY SEAT THE SAME, which is what shipped: the living-room
        ///     palette named <c>Cushion01 Variant</c> and every seat in every lounge came out with that one
        ///     cushion. A rule naming a STEM — <c>Cushion</c> — dresses all fifty.
        ///     </para>
        ///     <para>
        ///     IT READS THE PALETTE'S OWN ENTRIES rather than scanning the folder, so the variants are exactly
        ///     the prefabs this palette already measured and resolved, and a cushion that was moved or renamed
        ///     is reported as missing rather than silently skipped. DISABLED entries count here: the fifty
        ///     cushions are disabled so the placer never seats one ON ITS OWN, which says nothing about whether
        ///     one may be put on a sofa.
        ///     </para>
        /// </remarks>
        private static List<GameObject> ResolveChildVariants(RoomPropPalette palette, RoomPropPaletteChild rule)
        {
            var found = new List<GameObject>(4);
            if (palette == null || string.IsNullOrEmpty(rule.prefabName))
                return found;

            var entries = palette.entries;
            if (entries != null)
                for (var i = 0; i < entries.Count; i++)
                {
                    var entry = entries[i];
                    if (entry == null || string.IsNullOrEmpty(entry.prefabName))
                        continue;

                    if (!entry.prefabName.StartsWith(rule.prefabName, System.StringComparison.Ordinal))
                        continue;

                    var prefab = ResolveProp(palette, entry.prefabName, entry.guid, entry.sourceFolder);
                    if (prefab != null)
                        found.Add(prefab);
                }

            // AN EXACT NAME IS ALWAYS A PREFIX OF ITSELF, so a rule that names one prefab still resolves to that
            // one — and one whose name is in no entry at all falls back to a plain lookup.
            if (found.Count == 0)
            {
                var single = ResolveProp(palette, rule.prefabName, null);
                if (single != null)
                    found.Add(single);
            }

            found.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            return found;
        }

        /// <summary>Which variant a seat starts at, from the parent's position so it is stable and varied.</summary>
        private static int VariantOffset(Vector3 position, int count, string key)
        {
            if (count <= 1)
                return 0;

            unchecked
            {
                // Quantised to a centimetre so a float wobble cannot reshuffle the cushions between two runs of
                // the same placement, and salted with the rule's own name so a second rule on the same prop does
                // not start on the same variant as the first.
                var hash = Mathf.RoundToInt(position.x * 100f) * 73856093 ^
                           Mathf.RoundToInt(position.z * 100f) * 19349663 ^
                           (key?.Length ?? 0) * 83492791;

                return (hash & 0x7FFFFFFF) % count;
            }
        }

        /// <summary>Mates an instantiated child's socket onto a parent's, using the child's authored pose.</summary>
        private static bool TryMateChild(Transform child, string childSocketName, Transform parentSocket)
        {
            var socket = PropSnapSockets.FindSocket(child, childSocketName);
            if (socket == null)
            {
                Debug.LogWarning($"[PropPlacement] '{child.name}' has no {childSocketName} socket.");
                return false;
            }

            // Read BEFORE the move: both are properties of the child's AUTHORED pose, which the mate replaces.
            var offset = child.InverseTransformPoint(socket.position);
            var localRotation = Quaternion.Inverse(child.rotation) * socket.rotation;

            return PropSnapSockets.TryMate(offset, localRotation, parentSocket.position,
                parentSocket.rotation, out var position, out var rotation) &&
                   SetPose(child, position, rotation);
        }

        private static bool SetPose(Transform child, Vector3 position, Quaternion rotation)
        {
            child.SetPositionAndRotation(position, rotation);
            return true;
        }

    }
}
#endif
