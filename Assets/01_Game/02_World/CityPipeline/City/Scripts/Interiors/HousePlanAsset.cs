// Shared baked data for one source building, referenced by every instance (source prefab and proxy) of that
// building: the floor plan plus the storey-chunk prefabs the interior swap service loads (design §1.1, §9).
// The plan is a plain [Serializable] class, so it serializes inline in this asset.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Interiors;

namespace Zombera.World.City.Interiors
{
    /// <summary>One archetype's plan and pre-split storey chunks. Read-only at runtime.</summary>
    [CreateAssetMenu(menuName = "World/House Interiors/House Plan", fileName = "HousePlan")]
    public sealed class HousePlanAsset : ScriptableObject
    {
        [SerializeField] private HousePlanData _plan;
        [SerializeField] private string _archetypeKey;
        [SerializeField] private string _sourceHash;
        [SerializeField] private int _bakerVersion;
        [SerializeField] private GameObject[] _storeyChunks;
        [SerializeField] private GameObject _roofChunk;

        /// <summary>Index = storey, last entry = roof (matches <see cref="StoreyChunks"/> + <see cref="RoofChunk"/>).</summary>
        [SerializeField] private int[] _chunkWeights;

        public HousePlanData Plan => _plan;

        public string ArchetypeKey => _archetypeKey;

        /// <summary>Hash of the source prefab's dependencies at the last successful bake.</summary>
        public string SourceHash => _sourceHash;

        /// <summary>Baker output version at the last successful bake.</summary>
        public int BakerVersion => _bakerVersion;

        /// <summary>Chunk prefab per storey. A storey with no parts has a null entry.</summary>
        public IReadOnlyList<GameObject> StoreyChunks => _storeyChunks ?? Array.Empty<GameObject>();

        public GameObject RoofChunk => _roofChunk;

        /// <summary>Transform counts per chunk; index 0..storeyCount-1 = storeys, last = roof.</summary>
        public IReadOnlyList<int> ChunkWeights => _chunkWeights ?? Array.Empty<int>();

#if UNITY_EDITOR
        /// <summary>Bake-time only: the plan is a plain class, which SerializedObject cannot assign as a reference.</summary>
        public void EditorSetPlan(HousePlanData plan) => _plan = plan;

        /// <summary>Bake-time only: stamps the source hash and baker version after a successful bake.</summary>
        public void EditorSetFreshness(string sourceHash, int bakerVersion)
        {
            _sourceHash = sourceHash;
            _bakerVersion = bakerVersion;
        }
#endif
    }
}
