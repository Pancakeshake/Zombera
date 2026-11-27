using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Socket-aligns and fuses one modular bridge kit per water crossing.</summary>
    public sealed class BridgeMeshPlacer
    {
        private readonly List<GameObject> _spawned = new();
        private readonly List<ResolvedBridgeApproach> _resolved = new();

        public IReadOnlyList<ResolvedBridgeApproach> Place(
            IReadOnlyList<WaterCrossing> crossings,
            Transform parent,
            RoadNetworkSettings settings)
        {
            Clear();
            if (crossings == null || crossings.Count == 0 || settings == null || parent == null)
                return _resolved;
            ValidateKit(crossings, settings);

            var root = EnsureChild(parent, "WaterCrossings");
            for (var i = 0; i < crossings.Count; i++)
            {
                var crossing = crossings[i];
                if (!IsBridge(crossing.Policy))
                    continue;
                PlaceOne(crossing, root, settings);
            }

            if (_resolved.Count > 0)
                Debug.Log($"[BridgeMeshPlacer] Placed {_resolved.Count} fused bridge kit(s).");
            return _resolved;
        }

        public void Clear()
        {
            for (var i = 0; i < _spawned.Count; i++)
            {
                if (_spawned[i] != null)
                    UnityEngine.Object.Destroy(_spawned[i]);
            }

            _spawned.Clear();
            _resolved.Clear();
        }

        private static void ValidateKit(
            IReadOnlyList<WaterCrossing> crossings,
            RoadNetworkSettings settings)
        {
            if (!RequiresBridgeKit(crossings))
                return;
            if (settings.bridgeAbutmentPrefab == null)
                throw new InvalidOperationException("missing_bridge_abutment: Bridges require an abutment prefab.");
            if (settings.bridgeMidPrefab == null)
                throw new InvalidOperationException("missing_bridge_mid: Bridges require a bridge-mid prefab.");
        }

        private void PlaceOne(
            WaterCrossing crossing,
            Transform waterRoot,
            RoadNetworkSettings settings)
        {
            // THE DECK'S PITCH COMES FROM THE TWO ABUTMENT SOCKETS, NEVER FROM THE CROSSING. The abutments
            // stand bridgeBankExtensionMeters outside the waterline and their sockets sit inboard again, so the
            // deck's span is longer than the scanned span; PlaceDeck derives its own rotation from the sockets
            // it actually has to land on. The abutments and gates stay upright, so they use the yaw only.
            var direction = (crossing.ExitXZ - crossing.EntryXZ).normalized;
            var yawRotation = Quaternion.LookRotation(
                new Vector3(direction.x, 0f, direction.y),
                Vector3.up);
            var extension = Mathf.Max(0f, settings.bridgeBankExtensionMeters);
            var entryApproachXZ = crossing.EntryXZ - direction * extension;
            var exitApproachXZ = crossing.ExitXZ + direction * extension;
            var bridgeRoot = CreateBridgeRoot(waterRoot, crossing);

            var entryAbutment = PlaceAbutment(
                settings.bridgeAbutmentPrefab,
                bridgeRoot,
                "Abutment_In",
                entryApproachXZ,
                crossing.EntryDeckWorldY,
                yawRotation * Quaternion.Euler(0f, 180f, 0f));
            var exitAbutment = PlaceAbutment(
                settings.bridgeAbutmentPrefab,
                bridgeRoot,
                "Abutment_Out",
                exitApproachXZ,
                crossing.ExitDeckWorldY,
                yawRotation);

            var entryDeck = RequireSocket(entryAbutment, InfrastructureKitSockets.SocketDeck);
            var exitDeck = RequireSocket(exitAbutment, InfrastructureKitSockets.SocketDeck);
            PlaceDeck(settings.bridgeMidPrefab, bridgeRoot, entryDeck, exitDeck);
            PlacePier(crossing, bridgeRoot, settings, yawRotation);
            PlaceGates(
                settings,
                bridgeRoot,
                entryApproachXZ,
                exitApproachXZ,
                crossing.EntryDeckWorldY,
                crossing.ExitDeckWorldY,
                yawRotation);

            var entryApproach = PromoteSocket(
                bridgeRoot,
                RequireSocket(entryAbutment, InfrastructureKitSockets.SocketApproach),
                InfrastructureKitSockets.SocketApproachIn);
            var exitApproach = PromoteSocket(
                bridgeRoot,
                RequireSocket(exitAbutment, InfrastructureKitSockets.SocketApproach),
                InfrastructureKitSockets.SocketApproachOut);

            if (!InfrastructureMeshCombiner.FuseIntoRoot(
                    bridgeRoot.gameObject,
                    $"Bridge_R{crossing.RoadId}_{crossing.StableId:X}_Combined"))
                throw new InvalidOperationException($"combine_bridge_failed: {bridgeRoot.name}");

            _resolved.Add(new ResolvedBridgeApproach(
                crossing.StableId,
                crossing.RoadId,
                crossing.RoadClass,
                entryApproach.position,
                exitApproach.position,
                crossing.EntryRampMeters,
                crossing.ExitRampMeters,
                crossing.EntryRampProfile,
                crossing.ExitRampProfile));
        }

        /// <summary>
        ///     Seats one abutment on the ground it actually stands on, stretched up to meet the deck.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE ABUTMENT IS 4.15 m TALL AND THE UNDERCROFT IS NOT. The prefab is authored
        ///     <c>localBoundsY -3.00..1.15</c> around a root that carries the deck socket, and this used to seat that
        ///     root at DECK height - which is only correct when the ground happens to sit exactly 3 m below the deck.
        ///     Measured on seed 1 the bank under one crossing was 12.3 m below its deck, so the whole kit sank into
        ///     the hillside: 204 of 408 vertices below ground, worst 6.49 m.
        ///     </para>
        ///     <para>
        ///     STRETCHED BANKS SPAN GROUND .. DECK TOP. Where the ground is more than 3 m below the deck the block is
        ///     stretched so its base lands on the ground and its top face stays at deck level. At authored scale the
        ///     old root and socket positions are kept exactly, because those are the bridges that already ship.
        ///     </para>
        ///     <para>
        ///     SOCKET HEIGHTS ARE WORLD HEIGHTS. The sockets are children of the stretched root, so a world height
        ///     written straight into <c>localPosition.y</c> is multiplied by the stretch again - live crossing 200003
        ///     put its deck sockets tens of metres high that way. <see cref="BridgeAbutmentSeat" /> does the algebra
        ///     and converts both socket heights back into the root's scaled space.
        ///     </para>
        ///     <para>
        ///     EACH ABUTMENT IS SOLVED FOR ITS OWN DECK END. The deck is sloped, so the two blocks get different
        ///     deck heights and different ground gaps; sharing one height is what kept the span level. The spawn
        ///     height only exists so the prefab's top offset can be measured - the solve replaces it.
        ///     </para>
        ///     <para>
        ///     THE APPROACH SOCKET SITS AT THE DECK END, not at the old root height. The road blend targets this
        ///     socket, so putting it anywhere else reintroduces the step the road is supposed to land on. This is
        ///     also why a unit-scale seat no longer keeps local 0.
        ///     </para>
        /// </remarks>
        private static void SeatAbutmentOnGround(GameObject instance, float deckTopWorldY)
        {
            if (instance == null)
                return;

            var filter = instance.GetComponentInChildren<MeshFilter>(true);
            if (filter == null || filter.sharedMesh == null)
                return;

            // MEASURE THE PREFAB IN WORLD SPACE, DO NOT PREDICT IT FROM LOCAL NUMBERS. Reconstructing the mesh's
            // local Y extent from `bounds * localScale + localPosition` ignores the parent chain - the first attempt
            // at this read a 4.15 m abutment as 1.15 m, so the required stretch came out 19x and the root was flung
            // to y=-1328. The renderer's world bounds already include every parent transform and rotation.
            var renderer = filter.GetComponent<MeshRenderer>();
            instance.transform.localScale = Vector3.one;
            if (renderer == null)
                return;

            var worldBounds = renderer.bounds;
            var authoredHeight = worldBounds.size.y;
            if (authoredHeight <= 0.01f)
                return;

            // Where the authored top face sat relative to the prefab root. The block is scaled about its root, so
            // this is the number that anchors the top face. It is independent of the spawn Y.
            var topOffsetFromRoot = worldBounds.max.y - instance.transform.position.y;
            var deckY = deckTopWorldY - topOffsetFromRoot;

            var groundY = SampleGroundUnder(instance.transform.position);
            if (float.IsNaN(groundY))
                return;

            // The seat math is pure and covered by tools\offline-world\tests\BridgeAbutmentSeatTests.cs. It returns
            // WORLD heights, so a stretched root can never turn a socket's local Y into a world offset.
            var seat = BridgeAbutmentSeat.Solve(deckY, groundY, authoredHeight, topOffsetFromRoot);

            var scale = instance.transform.localScale;
            scale.y = seat.ScaleY;
            instance.transform.localScale = scale;
            instance.transform.position = new Vector3(
                instance.transform.position.x,
                seat.RootY,
                instance.transform.position.z);

            // THE DECK SOCKET MUST STAY AT DECK HEIGHT. The deck mates its own Start socket to this one, so a socket
            // that misses the far abutment fails PlaceDeck's assertion. The local value is derived from the
            // desired WORLD height over the seat's scale, never by shifting the old local height.
            var deckSocket = InfrastructureKitSockets.FindSocket(instance.transform, InfrastructureKitSockets.SocketDeck);
            if (deckSocket == null)
                return;

            var socketLocal = deckSocket.localPosition;
            deckSocket.localPosition = new Vector3(socketLocal.x, seat.DeckSocketLocalY, socketLocal.z);

            // The rod meets the bridge here, so the approach socket has to be at the deck end, not at root height.
            var approachSocket = InfrastructureKitSockets.FindSocket(
                instance.transform,
                InfrastructureKitSockets.SocketApproach);
            if (approachSocket == null)
                return;

            var approachWorld = approachSocket.position;
            approachSocket.position = new Vector3(approachWorld.x, deckTopWorldY, approachWorld.z);
        }

        /// <summary>
        ///     Baked terrain height at a world XZ, or NaN when no active terrain covers it.
        /// </summary>
        /// <remarks>
        ///     Uses SampleHeight (bilinear) rather than a raycast: the abutment is seated against the surface the
        ///     road and the carve were both computed from, and the rendered-triangle difference across one 1.95 m cell
        ///     was measured at 0.037 m worst, which is far inside the tolerance this seat needs.
        /// </remarks>
        private static float SampleGroundUnder(Vector3 world)
        {
            var terrains = Terrain.activeTerrains;
            for (var i = 0; i < terrains.Length; i++)
            {
                var terrain = terrains[i];
                if (terrain == null || terrain.terrainData == null)
                    continue;

                var position = terrain.transform.position;
                var size = terrain.terrainData.size;
                if (world.x < position.x || world.z < position.z ||
                    world.x > position.x + size.x || world.z > position.z + size.z)
                    continue;

                return terrain.SampleHeight(new Vector3(world.x, 0f, world.z)) + position.y;
            }

            return float.NaN;
        }

        private GameObject PlaceAbutment(
            GameObject prefab,
            Transform root,
            string name,
            Vector2 approachXZ,
            float deckY,
            Quaternion rotation)
        {
            // THE ABUTMENT STANDS AT THE JOINT, SO THE JOINT IS THE FLOOR. A deck end sampled from a road on a
            // falling bank can sit below the ground the block has to stand on: seating it there would bury the
            // top face and sink the deck. Raising that ONE end to the bank ground is the smallest valid move; it
            // shows up as a step at that joint and is reported in the log rather than ramped.
            var groundAtJoint = SampleGroundUnder(new Vector3(approachXZ.x, 0f, approachXZ.y));
            if (!float.IsNaN(groundAtJoint) && deckY < groundAtJoint)
            {
                Debug.LogWarning(
                    $"[BridgeMeshPlacer] {name} deck end {deckY:F2} is below the bank ground " +
                    $"{groundAtJoint:F2}; raised to the ground. That joint steps up by " +
                    $"{groundAtJoint - deckY:F2} m.");
                deckY = groundAtJoint;
            }

            var instance = SpawnPrefab(prefab, root, name, approachXZ, deckY, rotation);
            InfrastructureKitSockets.EnsureBridgeAbutmentSockets(instance);
            // Seat the block on its own ground BEFORE any socket is read, so the deck socket sits on the finished
            // (stretched) face rather than on the authored one.
            SeatAbutmentOnGround(instance, deckY);
            var socket = RequireSocket(instance, InfrastructureKitSockets.SocketApproach);
            InfrastructureKitSockets.MoveSocketToWorld(
                instance.transform,
                socket,
                new Vector3(approachXZ.x, socket.position.y, approachXZ.y));
            return instance;
        }

        /// <summary>
        ///     Pitches the deck along its span and lands both sockets on the two abutments.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE ROTATION IS DERIVED FROM THE TWO DECK SOCKETS, not from the water crossing. Those sockets are
        ///     the points the deck has to meet, and their span is longer than the scanned span because each
        ///     abutment stands <c>bridgeBankExtensionMeters</c> outside the waterline and its socket sits inboard
        ///     again. Using the crossing's span gave a shallower pitch than the deck span needs: harmless on a
        ///     level deck (pitch zero either way) and metres wrong on the sloped decks this rule now produces -
        ///     the live seed-1 build failed here with <c>bridge_mid_socket_alignment_failed</c>.
        ///     </para>
        ///     <para>
        ///     <see cref="BridgeDeckSocketChain" /> is the same chain as pure arithmetic and is what the offline
        ///     lab runs; the live assertion still measures the real transforms as well, so the model can never
        ///     disagree with the scene silently. The 0.02 m tolerance is unchanged.
        ///     </para>
        /// </remarks>
        private GameObject PlaceDeck(
            GameObject prefab,
            Transform root,
            Transform entryDeck,
            Transform exitDeck)
        {
            var entry = entryDeck.position;
            var exit = exitDeck.position;
            var delta = exit - entry;
            if (delta.magnitude < 0.5f)
                throw new InvalidOperationException("invalid_bridge_mid_sockets: abutments overlap.");

            var rotation = Quaternion.LookRotation(delta.normalized, Vector3.up);
            var entryXZ = new Vector2(entry.x, entry.z);
            var instance = SpawnPrefab(prefab, root, "Deck", entryXZ, entry.y, rotation);
            InfrastructureKitSockets.EnsureMidSockets(instance);
            var start = RequireSocket(instance, InfrastructureKitSockets.SocketStart);
            var end = RequireSocket(instance, InfrastructureKitSockets.SocketEnd);
            var length = delta.magnitude;
            var authoredLength = InfrastructureKitSockets.LocalZLength(start, end);
            if (authoredLength < 0.1f)
                throw new InvalidOperationException("invalid_bridge_mid_sockets: Start/End overlap.");

            var chain = BridgeDeckSocketChain.Place(
                entry.x, entry.y, entry.z,
                exit.x, exit.y, exit.z,
                start.localPosition.x, start.localPosition.y, start.localPosition.z,
                end.localPosition.x, end.localPosition.y, end.localPosition.z,
                RoadInfrastructureSpanUtility.AuthoredModuleLengthMeters);

            RoadInfrastructureSpanUtility.StretchAndTileUvs(instance, length);
            InfrastructureKitSockets.MoveSocketToWorld(instance.transform, start, entry);
            if (chain.ResidualMeters > BridgeDeckSocketChain.SocketToleranceMeters ||
                Vector3.Distance(end.position, exit) > BridgeDeckSocketChain.SocketToleranceMeters)
                throw new InvalidOperationException("bridge_mid_socket_alignment_failed: End did not meet abutment. " + root.name
                    + $" deck={length:F2}m socketSpan={end.localPosition.z - start.localPosition.z:F5} residual={chain.ResidualMeters:F4}"
                    + $" endMiss={Vector3.Distance(end.position, exit):F4} entry={entry} exit={exit}");
            return instance;
        }

        /// <summary>
        ///     Re-seats the pier under the sloped deck: it is spawned at the span's mid-height, which is exactly where
        ///     a straight line between the two deck ends passes over the pier's XZ. The pier's authored Socket_Top
        ///     offset below its pivot is unchanged, so no new literal is introduced.
        /// </summary>
        private void PlacePier(
            WaterCrossing crossing,
            Transform root,
            RoadNetworkSettings settings,
            Quaternion rotation)
        {
            if (settings.bridgePierPrefab == null ||
                crossing.WidthMeters <= RoadInfrastructureSpanUtility.AuthoredModuleLengthMeters * 2.5f)
                return;

            var pier = SpawnPrefab(
                settings.bridgePierPrefab,
                root,
                "Pier",
                crossing.PositionXZ,
                crossing.DeckWorldY,
                rotation);
            InfrastructureKitSockets.EnsureBridgePierSocket(pier);
        }

        private void PlaceGates(
            RoadNetworkSettings settings,
            Transform root,
            Vector2 entryXZ,
            Vector2 exitXZ,
            float entryDeckY,
            float exitDeckY,
            Quaternion spanRotation)
        {
            if (settings.bridgePortalGatePrefab == null)
                return;
            SpawnPrefab(
                settings.bridgePortalGatePrefab,
                root,
                "Gate_In",
                entryXZ,
                entryDeckY,
                spanRotation * Quaternion.Euler(0f, 180f, 0f));
            SpawnPrefab(
                settings.bridgePortalGatePrefab,
                root,
                "Gate_Out",
                exitXZ,
                exitDeckY,
                spanRotation);
        }

        private Transform CreateBridgeRoot(Transform parent, WaterCrossing crossing)
        {
            var go = new GameObject($"Bridge_R{crossing.RoadId}_{crossing.StableId:X}");
            go.transform.SetParent(parent, false);
            _spawned.Add(go);
            return go.transform;
        }

        private static Transform PromoteSocket(Transform parent, Transform source, string name)
        {
            var socket = new GameObject(name).transform;
            socket.SetParent(parent, false);
            socket.SetPositionAndRotation(source.position, source.rotation);
            return socket;
        }

        private static Transform RequireSocket(GameObject root, string socketName)
        {
            var socket = InfrastructureKitSockets.FindSocket(root.transform, socketName);
            if (socket == null)
                throw new InvalidOperationException($"missing_bridge_socket: {root.name}/{socketName}");
            return socket;
        }

        private static GameObject SpawnPrefab(
            GameObject prefab,
            Transform root,
            string name,
            Vector2 xz,
            float y,
            Quaternion rotation)
        {
            var go = UnityEngine.Object.Instantiate(prefab, root);
            go.name = name;
            go.transform.SetPositionAndRotation(new Vector3(xz.x, y, xz.y), rotation);
            return go;
        }

        private static bool RequiresBridgeKit(IReadOnlyList<WaterCrossing> crossings)
        {
            for (var i = 0; i < crossings.Count; i++)
            {
                if (IsBridge(crossings[i].Policy))
                    return true;
            }
            return false;
        }

        private static bool IsBridge(WaterCrossingPolicy policy) =>
            policy == WaterCrossingPolicy.Bridge || policy == WaterCrossingPolicy.Causeway;

        private static Transform EnsureChild(Transform parent, string name)
        {
            var existing = parent.Find(name);
            if (existing != null)
                return existing;
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }
    }
}
