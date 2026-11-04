using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Vfx
{
    /// <summary>
    ///     One placed prop as the Finalize stage sees it. This is the adapter contract: World Lab maps its
    ///     existing placed-prop records (prefab name, world pose, tile coord) into these fields. BurningCity is
    ///     true when the prop carries <see cref="AmbientVfxAnchorRules.BurningCityTag" />; no scene reference is
    ///     stored, so the record is plain data.
    /// </summary>
    public readonly struct AmbientVfxPlacedProp
    {
        public readonly string Name;
        public readonly Vector3 Position;
        public readonly float Yaw;
        public readonly AmbientVfxTileKey TileKey;
        public readonly bool BurningCity;

        public AmbientVfxPlacedProp(
            string name,
            Vector3 position,
            float yaw,
            AmbientVfxTileKey tileKey,
            bool burningCity = false)
        {
            Name = name;
            Position = position;
            Yaw = yaw;
            TileKey = tileKey;
            BurningCity = burningCity;
        }
    }

    /// <summary>
    ///     Data-only stage body for <c>PlaceAmbientVfxAnchors = 56</c> in Finalize, before
    ///     <c>GroupContentByWorldTile</c>. Execute is pure: the same props always produce the same catalog,
    ///     and nothing here touches a scene, a registry or a runner. World Lab owns the thin stage adapter and
    ///     the registration; this class is not registered anywhere.
    /// </summary>
    public sealed class PlaceAmbientVfxAnchorsStage
    {
        /// <summary>Builds a fresh catalog from the placed props, preserving their input order.</summary>
        public AmbientVfxAnchorCatalog Execute(IReadOnlyList<AmbientVfxPlacedProp> props)
        {
            var catalog = new AmbientVfxAnchorCatalog();
            Execute(props, catalog);
            return catalog;
        }

        /// <summary>Writes into an existing catalog, so the stage adapter can hand back a serialized output.</summary>
        public void Execute(IReadOnlyList<AmbientVfxPlacedProp> props, AmbientVfxAnchorCatalog target)
        {
            if (props == null || target == null) return;
            for (var i = 0; i < props.Count; i++)
            {
                var prop = props[i];
                PlaceOne(target, in prop);
            }
        }

        /// <summary>Convenience for tests and one-shot callers.</summary>
        public static AmbientVfxAnchorCatalog Build(IReadOnlyList<AmbientVfxPlacedProp> props) =>
            new PlaceAmbientVfxAnchorsStage().Execute(props);

        private static void PlaceOne(AmbientVfxAnchorCatalog target, in AmbientVfxPlacedProp prop)
        {
            if (!AmbientVfxAnchorRules.TryClassify(prop.Name, prop.BurningCity, out var kind)) return;
            var list = target.GetOrAdd(prop.TileKey);
            var anchor = new AmbientVfxAnchor(prop.Position, prop.Yaw, kind, prop.TileKey);
            AmbientVfxAnchorRules.TryPlace(list, in anchor);
        }
    }
}
