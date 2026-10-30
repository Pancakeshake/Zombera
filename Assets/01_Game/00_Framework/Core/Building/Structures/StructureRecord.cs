// Persisted structure row (PLAN §8.2). Field names and meanings match the save contract exactly.
using System;

namespace Zombera.Building
{
    /// <summary>
    /// One structure inside a tile. <see cref="LocalPos"/> is tile-local: tile origin + XZ offset,
    /// with the world Y kept absolute. <see cref="BaseId"/> is null when the piece is outside every claim.
    /// </summary>
    public sealed class StructureRecord
    {
        public StructureId StructureId { get; set; }

        public string DefId { get; set; }

        /// <summary>Absolute material tier, 1..4.</summary>
        public byte Tier { get; set; }

        public Vec3 LocalPos { get; set; }

        public float YawDeg { get; set; }

        /// <summary>Absolute HP, not a fraction (PLAN §8.2).</summary>
        public float Hp { get; set; }

        /// <summary>Site / Building / Complete / Broken; Ghost is never persisted.</summary>
        public StructureState State { get; set; }

        public float Progress { get; set; }

        /// <summary>True once the build job consumed the reserved materials.</summary>
        public bool Consumed { get; set; }

        /// <summary>Only meaningful while <see cref="Consumed"/> is false.</summary>
        public ItemCost[] ReservedMaterials { get; set; }

        /// <summary>Container id such as <c>bld:3</c>, or null.</summary>
        public string ContainerId { get; set; }

        /// <summary>Our station id registered with Crafting, or null.</summary>
        public string StationId { get; set; }

        /// <summary>Owning base, or null when unclaimed.</summary>
        public BaseId? BaseId { get; set; }

        /// <summary>Gate open state (authoritative for gates, PLAN §5.8).</summary>
        public bool Opened { get; set; }

        public StructureRecord()
        {
            DefId = string.Empty;
            ReservedMaterials = Array.Empty<ItemCost>();
            State = StructureState.Site;
        }

        public StructureRecord(
            StructureId structureId,
            string defId,
            byte tier,
            Vec3 localPos,
            float yawDeg,
            float hp,
            StructureState state,
            float progress,
            bool consumed,
            ItemCost[] reservedMaterials,
            string containerId,
            string stationId,
            BaseId? baseId,
            bool opened)
        {
            StructureId = structureId;
            DefId = defId ?? string.Empty;
            Tier = tier;
            LocalPos = localPos;
            YawDeg = yawDeg;
            Hp = hp;
            State = state;
            Progress = progress;
            Consumed = consumed;
            ReservedMaterials = reservedMaterials ?? Array.Empty<ItemCost>();
            ContainerId = containerId;
            StationId = stationId;
            BaseId = baseId;
            Opened = opened;
        }
    }
}
