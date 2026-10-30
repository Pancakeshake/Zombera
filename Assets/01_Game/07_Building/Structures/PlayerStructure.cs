// Player-built structure marker (PLAN §5.9 / §8.7): the only component save/clear may select.
using UnityEngine;
using Zombera.Building;

namespace Zombera.BuildingSystem
{
    /// <summary>
    ///     Marker on a piece the player built. Save and clear select this component and nothing else;
    ///     the <see cref="BuildPiece" /> that a piece may also carry is never the selection rule, because
    ///     158 pooled/streamed house-chunk proxies carry one too (K1 defect, PLAN §8.7).
    /// </summary>
    /// <remarks>
    ///     Registration is <see cref="OnEnable" /> / <see cref="OnDisable" /> so the static registry is
    ///     exactly the set of live, enabled markers, mirroring <see cref="DoorHealth" />'s pattern.
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class PlayerStructure : MonoBehaviour
    {
        [Header("Persistent identity")]
        [SerializeField] private long structureId;
        [SerializeField] private string defId = string.Empty;
        [SerializeField] [Range(1, 4)] private byte tier = 1;

        [Header("Streamed world location")]
        [SerializeField] private int tileX;
        [SerializeField] private int tileZ;

        [Header("Claim")]
        [SerializeField] private long baseId;

        private StructureHealth _health;

        /// <summary>Monotonic save-local id; 0 means "not assigned yet".</summary>
        public long StructureId => structureId;

        /// <summary>Catalogue id (<see cref="BuildPieceDef.Id" />).</summary>
        public string DefId => defId;

        /// <summary>Absolute material tier, 1..4.</summary>
        public byte Tier => tier;

        /// <summary>Streamed world tile that owns this piece.</summary>
        public int TileX => tileX;

        public int TileZ => tileZ;

        /// <summary>Owning claim, or 0 when unclaimed.</summary>
        public long BaseId => baseId;

        /// <summary>Health on the same object, cached after the first lookup.</summary>
        public StructureHealth Health
        {
            get
            {
                if (_health == null) _health = GetComponent<StructureHealth>();
                return _health;
            }
        }

        private void Awake()
        {
            if (_health == null) _health = GetComponent<StructureHealth>();
        }

        private void OnEnable()
        {
            PlayerStructureRegistry.Register(this);
        }

        private void OnDisable()
        {
            PlayerStructureRegistry.Unregister(this);
        }

        /// <summary>
        ///     Fills in the persistent identity. Called by the placement/fixup host that builds the
        ///     piece; the marker itself never allocates an id.
        /// </summary>
        public void Configure(long id, string definitionId, byte tierValue, int tileXValue, int tileZValue, long ownerBaseId)
        {
            var previousId = structureId;
            structureId = id < 0L ? 0L : id;
            defId = definitionId ?? string.Empty;
            tier = (byte)Mathf.Clamp(tierValue, 1, 4);
            tileX = tileXValue;
            tileZ = tileZValue;
            baseId = ownerBaseId < 0L ? 0L : ownerBaseId;

            // The registry indexed the old id in OnEnable; move it now that Configure has run.
            PlayerStructureRegistry.Reindex(this, previousId);
        }

        /// <summary>Typed view of <see cref="StructureId" /> for save code.</summary>
        public StructureId ToStructureId() => new(structureId);

        /// <summary>Typed view of <see cref="BaseId" />; null when unclaimed.</summary>
        public BaseId? ToBaseId()
        {
            if (baseId <= 0L) return null;
            return new BaseId(baseId);
        }
    }
}
