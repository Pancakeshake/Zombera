using UnityEngine;
using Zombera.Props;

namespace Zombera.Inventory
{
    /// <summary>
    ///     Baked identity of one prop in a house: where it sits, what it is for, and what container it holds.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE INDEX IS THE CONTAINER ID. <c>ContainerIds.House(houseStableKey, propIndex)</c> is the runtime
    ///     key for this prop's inventory, so the index must survive a re-bake of an unchanged house. It is
    ///     assigned by <c>PropIndexAssigner</c> from the finished layout, not from placement order.
    ///     </para>
    ///     <para>
    ///     THE COMPONENT IS BAKED INTO THE PREFAB, so it must be serialised: every field below is private and
    ///     <c>_camelCase</c>, with public read accessors. <c>Configure</c> is the only writer and is
    ///     idempotent — calling it twice with the same values leaves the same state.
    ///     </para>
    ///     <para>
    ///     <c>containerKind</c> is a STRING, not the enum, because the runtime enum lives in Core and this
    ///     component must keep reading sensibly if a kind is removed or renamed. Empty means "not a
    ///     container", which is also the default for every prop that is only furniture.
    ///     </para>
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class HousePropTag : MonoBehaviour
    {
        [SerializeField] private int _propIndex;
        [SerializeField] private int _roomIndex;
        [SerializeField] private string _roomType = string.Empty;
        [SerializeField] private HousePropRole _role;
        [SerializeField] private string _containerKind = string.Empty;
        [SerializeField] private float _volumeOverrideL;

        /// <summary>Stable, house-wide index used in <c>ContainerIds.House</c>.</summary>
        public int PropIndex => _propIndex;

        /// <summary>Index of the room in the house's scanned room list.</summary>
        public int RoomIndex => _roomIndex;

        /// <summary>Room type name, e.g. <c>Kitchen</c>.</summary>
        public string RoomType => _roomType ?? string.Empty;

        /// <summary>What the prop contributes to its room.</summary>
        public HousePropRole Role => _role;

        /// <summary>Container kind name, or empty when this prop is not a container.</summary>
        public string ContainerKind => _containerKind ?? string.Empty;

        /// <summary>Per-prop volume in litres; 0 means use the kind's default.</summary>
        public float VolumeOverrideL => _volumeOverrideL;

        /// <summary>
        ///     Writes the baked identity. Idempotent: the same arguments leave the same field values, and
        ///     calling it again never adds another component.
        /// </summary>
        /// <param name="propIndex">Stable index within the house; negative values are clamped to 0.</param>
        /// <param name="roomIndex">Index of the room in the house's scanned room list.</param>
        /// <param name="roomType">Room type name; null becomes empty.</param>
        /// <param name="role">Role mirror value.</param>
        /// <param name="containerKind">Container kind name; null or blank means not a container.</param>
        /// <param name="volumeOverrideL">Per-prop volume in litres; 0 uses the kind default.</param>
        public void Configure(
            int propIndex, int roomIndex, string roomType, HousePropRole role,
            string containerKind, float volumeOverrideL = 0f)
        {
            _propIndex = propIndex < 0 ? 0 : propIndex;
            _roomIndex = roomIndex < 0 ? 0 : roomIndex;
            _roomType = roomType ?? string.Empty;
            _role = role;
            _containerKind = containerKind ?? string.Empty;
            _volumeOverrideL = volumeOverrideL < 0f ? 0f : volumeOverrideL;
        }
    }
}
