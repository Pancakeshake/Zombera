// Prefab port for fortification visuals (PLAN §3.2). B2 ships no fortification prefabs, so the host only poses
// records; B3 drops the real door_barricade / window_boards / wall_plate prefabs on the resolver below and every
// existing record starts spawning with no host change.

using UnityEngine;
using Zombera.Building;

namespace Zombera.World.Building
{
    /// <summary>Resolves the visual prefab for one fortification kind. Null means "record only".</summary>
    public interface IFortificationPieceResolver
    {
        bool TryResolve(OpeningKind kind, out GameObject prefab);
    }

    /// <summary>Serialized prefab table; the only B3 touch point for fortification art.</summary>
    [DisallowMultipleComponent]
    public sealed class PrefabFortificationPieceResolver : MonoBehaviour, IFortificationPieceResolver
    {
        [SerializeField] private GameObject _doorBarricadePrefab;
        [SerializeField] private GameObject _windowBoardsPrefab;
        [SerializeField] private GameObject _wallPlatePrefab;

        public bool TryResolve(OpeningKind kind, out GameObject prefab)
        {
            switch (kind)
            {
                case OpeningKind.Door:
                    prefab = _doorBarricadePrefab;
                    break;
                case OpeningKind.Window:
                    prefab = _windowBoardsPrefab;
                    break;
                case OpeningKind.WallSegment:
                    prefab = _wallPlatePrefab;
                    break;
                default:
                    prefab = null;
                    break;
            }

            return prefab != null;
        }

        /// <summary>Runtime/testing override for one kind; a null prefab clears it.</summary>
        public void SetPrefab(OpeningKind kind, GameObject prefab)
        {
            if (kind == OpeningKind.Door) _doorBarricadePrefab = prefab;
            else if (kind == OpeningKind.Window) _windowBoardsPrefab = prefab;
            else if (kind == OpeningKind.WallSegment) _wallPlatePrefab = prefab;
        }
    }
}
