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
            if (!RoadInfrastructureSpanUtility.TryResolveSpan(
                    crossing.EntryXZ,
                    crossing.ExitXZ,
                    crossing.DeckWorldY,
                    crossing.DeckWorldY,
                    out _,
                    out var spanRotation,
                    out _))
                return;

            var direction = (crossing.ExitXZ - crossing.EntryXZ).normalized;
            var extension = Mathf.Max(0f, settings.bridgeBankExtensionMeters);
            var entryApproachXZ = crossing.EntryXZ - direction * extension;
            var exitApproachXZ = crossing.ExitXZ + direction * extension;
            var bridgeRoot = CreateBridgeRoot(waterRoot, crossing);

            var entryAbutment = PlaceAbutment(
                settings.bridgeAbutmentPrefab,
                bridgeRoot,
                "Abutment_In",
                entryApproachXZ,
                crossing.DeckWorldY,
                spanRotation * Quaternion.Euler(0f, 180f, 0f));
            var exitAbutment = PlaceAbutment(
                settings.bridgeAbutmentPrefab,
                bridgeRoot,
                "Abutment_Out",
                exitApproachXZ,
                crossing.DeckWorldY,
                spanRotation);

            var entryDeck = RequireSocket(entryAbutment, InfrastructureKitSockets.SocketDeck);
            var exitDeck = RequireSocket(exitAbutment, InfrastructureKitSockets.SocketDeck);
            PlaceDeck(settings.bridgeMidPrefab, bridgeRoot, entryDeck, exitDeck, spanRotation);
            PlacePier(crossing, bridgeRoot, settings, spanRotation);
            PlaceGates(settings, bridgeRoot, entryApproachXZ, exitApproachXZ, crossing.DeckWorldY, spanRotation);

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
                exitApproach.position));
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
        /// </remarks>
        private static void SeatAbutmentOnGround(GameObject instance)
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

            var deckY = instance.transform.position.y;
            // Where the authored top face sat relative to the prefab root. The block is scaled about its root, so
            // this is the number that anchors the top face.
            var topOffsetFromRoot = worldBounds.max.y - deckY;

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
            // that misses the far abutment fails PlaceDeck's 0.05 m assertion. The local value is derived from the
            // desired WORLD height over the seat's scale, never by shifting the old local height.
            var deckSocket = InfrastructureKitSockets.FindSocket(instance.transform, InfrastructureKitSockets.SocketDeck);
            if (deckSocket == null)
                return;

            var socketLocal = deckSocket.localPosition;
            deckSocket.localPosition = new Vector3(socketLocal.x, seat.DeckSocketLocalY, socketLocal.z);

            // The approach socket kept local 0 at every scale before this fix, i.e. it sat at the old root height.
            // Keep that world height so the road meets a stretched abutment exactly as it does a unit-scale one.
            if (!seat.Stretched)
                return;

            var approachSocket = InfrastructureKitSockets.FindSocket(
                instance.transform,
                InfrastructureKitSockets.SocketApproach);
            if (approachSocket == null)
                return;

            var approachLocal = approachSocket.localPosition;
            approachSocket.localPosition = new Vector3(approachLocal.x, seat.ApproachSocketLocalY, approachLocal.z);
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
            var instance = SpawnPrefab(prefab, root, name, approachXZ, deckY, rotation);
            InfrastructureKitSockets.EnsureBridgeAbutmentSockets(instance);
            // Seat the block on its own ground BEFORE any socket is read, so the deck socket sits on the finished
            // (stretched) face rather than on the authored one.
            SeatAbutmentOnGround(instance);
            var socket = RequireSocket(instance, InfrastructureKitSockets.SocketApproach);
            InfrastructureKitSockets.MoveSocketToWorld(
                instance.transform,
                socket,
                new Vector3(approachXZ.x, socket.position.y, approachXZ.y));
            return instance;
        }

        private GameObject PlaceDeck(
            GameObject prefab,
            Transform root,
            Transform entryDeck,
            Transform exitDeck,
            Quaternion rotation)
        {
            var entryXZ = new Vector2(entryDeck.position.x, entryDeck.position.z);
            var instance = SpawnPrefab(prefab, root, "Deck", entryXZ, entryDeck.position.y, rotation);
            InfrastructureKitSockets.EnsureMidSockets(instance);
            var start = RequireSocket(instance, InfrastructureKitSockets.SocketStart);
            var end = RequireSocket(instance, InfrastructureKitSockets.SocketEnd);
            var length = Vector3.Distance(entryDeck.position, exitDeck.position);
            var authoredLength = InfrastructureKitSockets.LocalZLength(start, end);
            if (authoredLength < 0.1f)
                throw new InvalidOperationException("invalid_bridge_mid_sockets: Start/End overlap.");

            RoadInfrastructureSpanUtility.StretchAndTileUvs(instance, length);
            InfrastructureKitSockets.MoveSocketToWorld(instance.transform, start, entryDeck.position);
            if (Vector3.Distance(end.position, exitDeck.position) > 0.05f)
                throw new InvalidOperationException("bridge_mid_socket_alignment_failed: End did not meet abutment.");
            return instance;
        }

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
            float deckY,
            Quaternion spanRotation)
        {
            if (settings.bridgePortalGatePrefab == null)
                return;
            SpawnPrefab(
                settings.bridgePortalGatePrefab,
                root,
                "Gate_In",
                entryXZ,
                deckY,
                spanRotation * Quaternion.Euler(0f, 180f, 0f));
            SpawnPrefab(
                settings.bridgePortalGatePrefab,
                root,
                "Gate_Out",
                exitXZ,
                deckY,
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
