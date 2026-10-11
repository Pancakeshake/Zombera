#region

using System;
using UnityEngine;

#endregion

namespace Zombera.BuildingSystem
{
    // ReSharper disable UnusedMember.Global
    public enum BuildPieceCategory
    {
        Wall,
        Floor,
        Roof,
        Utility,
        Other
    }

    public enum WallPieceType
    {
        Full,
        Window,
        Door,
        /// <summary>
        ///     An opening spanned by a head — an archway or arcade bay. Distinct from
        ///     <see cref="Door" /> because a door is a hole with a leaf in it and an arch
        ///     is a hole under a load-bearing head; code that wants "can I walk through
        ///     this" should treat Door and Arch together, while code that wants "does this
        ///     have a door" must not.
        /// </summary>
        /// <remarks>
        ///     Added AFTER Door so no existing serialized value moves. Unity writes enums
        ///     as raw ints into .prefab and .unity files, so inserting this at position 2
        ///     would have silently turned every Door in the project into an Arch. The only
        ///     member after it is <c>Damaged</c>, which nothing assigns or reads anywhere
        ///     in the codebase, so nothing shifts in practice either.
        /// </remarks>
        Arch,
        Damaged
    }
    // ReSharper restore UnusedMember.Global

    /// <summary>
    ///     Shared metadata component for modular build pieces.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BuildPiece : MonoBehaviour
    {
        [Header("Piece Identity")] [SerializeField]
        private BuildPieceCategory category = BuildPieceCategory.Wall;

        [SerializeField] private WallPieceType wallType = WallPieceType.Full;

        [Header("Optional Snap Points")] [SerializeField]
        private Transform[] snapPoints = Array.Empty<Transform>();

        [Header("Health")] [SerializeField] private StructureHealth structureHealth;

        // ReSharper disable once UnusedMember.Global
        public BuildPieceCategory Category => category;

        // ReSharper disable once UnusedMember.Global
        public WallPieceType WallType => wallType;
        // ReSharper disable once UnusedMember.Global
        public Transform[] SnapPoints => snapPoints;
        // ReSharper disable once UnusedMember.Global
        public StructureHealth Health => structureHealth;

        private void Awake()
        {
            EnsureReferences();
        }

        private void OnValidate()
        {
            EnsureReferences();
        }

        // ReSharper disable once UnusedMember.Global
        public void SetCategory(BuildPieceCategory newCategory)
        {
            category = newCategory;
        }

        // ReSharper disable once UnusedMember.Global
        public void SetWallType(WallPieceType newWallType)
        {
            wallType = newWallType;
        }

        // ReSharper disable once UnusedMember.Global
        public void TakeDamage(float amount, GameObject source = null)
        {
            if (structureHealth == null) return;

            structureHealth.TakeDamage(amount, source);
        }

        private void EnsureReferences()
        {
            if (structureHealth == null) structureHealth = GetComponent<StructureHealth>();
        }
    }
}