#if UNITY_EDITOR
// StreamingNavMeshTileService.TileFingerprint.cs
// Scope: the UNITY-FACING half of the per-tile bake fingerprint - reading a source object's content (TerrainData or
// Mesh) and handing primitives to the pure fold in NavMeshTileFingerprintRules.
//
// WHY THIS SPLIT EXISTS. Deciding that "a height sample changed", "the third submesh's indices changed" or "this mesh
// is unreadable so it is a weak fingerprint" is the part that can silently be wrong. The fold and the manifest HIT rule
// live in a pure file and run under an offline NUnitLite host; this file only reads Unity objects and is the thin layer
// that could not be tested without a 881 s bake.
//
// WHAT IS DELIBERATELY NOT READ. NavMeshModifier / NavMeshModifierVolume / NavMeshObstacle, inactive objects and
// disabled colliders cannot affect this bake: BuildNavMeshData consumes the explicit `sources` list
// BuildNavMeshSources returns and nothing else. See the c2 report's coverage table for each one.

using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.World
{
    public sealed partial class StreamingNavMeshTileService
    {
        /// <summary>One source object's content hash, and whether it is a WEAK fingerprint (reported, never hidden).</summary>
        private readonly struct SourceContentHash
        {
            public readonly ulong Hash;
            public readonly bool Weak;

            public SourceContentHash(ulong hash, bool weak)
            {
                Hash = hash;
                Weak = weak;
            }
        }

        /// <summary>
        ///     The pass deciding cache reads, or null at runtime and outside a cache-policy pipeline bake.
        /// </summary>
        /// <remarks>
        ///     Null is the safety property: BakeTileDetailed is shared by play mode and the pipeline, so "no pass" must
        ///     mean the runtime cache path is byte-for-byte what it was before c2.
        /// </remarks>
        private TileFingerprintPass _tileFingerprintPass;

        /// <summary>Reused 16-float view of a source transform, consumed immediately by HashSource.</summary>
        private readonly float[] _fingerprintTransformBuffer =
            new float[NavMeshTileFingerprintRules.SourceTransformFloatCount];

        /// <summary>Starts the pass that owns one bake's manifest and decisions.</summary>
        private TileFingerprintPass BeginTileFingerprintPass()
        {
            _tileFingerprintPass = TileFingerprintPass.Begin(this);
            return _tileFingerprintPass;
        }

        /// <summary>Saves and releases the pass. Safe to call twice; safe with null.</summary>
        private void EndTileFingerprintPass(TileFingerprintPass pass)
        {
            pass?.Save();
            if (ReferenceEquals(_tileFingerprintPass, pass)) _tileFingerprintPass = null;
        }

        /// <summary>
        ///     Computes this tile's fingerprints after BuildNavMeshSources and before BuildAndRegisterInstances.
        /// </summary>
        private void TryComputeTileFingerprint(
            WorldTileCoord coord,
            Bounds planarBounds,
            List<NavMeshBuildSource> sources,
            HashSet<int> agentTypeIds)
        {
            _tileFingerprintPass?.BeginTile(coord, planarBounds, sources, agentTypeIds);
        }

        /// <summary>The source's Matrix4x4 as the 16 floats the fingerprint folds.</summary>
        private float[] TransformFloats(Matrix4x4 matrix)
        {
            for (var i = 0; i < NavMeshTileFingerprintRules.SourceTransformFloatCount; i++)
                _fingerprintTransformBuffer[i] = matrix[i];

            return _fingerprintTransformBuffer;
        }

        /// <summary>Content hash for one source object, memoised by the pass so shared meshes are read once.</summary>
        private SourceContentHash ComputeSourceContentHash(UnityEngine.Object sourceObject)
        {
            if (sourceObject is TerrainData terrainData) return HashTerrainDataContent(terrainData);
            if (sourceObject is Mesh mesh) return HashMeshContent(mesh);

            // The bake only emits TerrainData and Mesh sources. Anything else is folded by its runtime identity, so it
            // can never be served from a previous session's manifest, and reported as weak rather than silently trusted.
            var hash = NavMeshTileFingerprintRules.FoldInt(
                NavMeshTileFingerprintRules.Seed, sourceObject != null ? sourceObject.GetInstanceID() : 0);
            var typeName = sourceObject != null ? sourceObject.GetType().Name : "null";
            for (var i = 0; i < typeName.Length; i++)
                hash = NavMeshTileFingerprintRules.FoldInt(hash, typeName[i]);

            return new SourceContentHash(hash, true);
        }

        /// <summary>
        ///     Full content hash of a TerrainData: heightmap resolution, size, every height sample, and the holes.
        /// </summary>
        /// <remarks>
        ///     TREES ARE NOT FOLDED, because a <see cref="NavMeshBuildSourceShape.Terrain" /> source does not rasterise
        ///     them. Unity's own tracker records it as a known limitation ("[NavMeshSurface] Trees placed on Terrain are
        ///     not taken into account when baking NavMesh", issuetracker.unity.com/issues/
        ///     navmeshsurface-trees-placed-on-terrain-are-not-taken-into-account-when-baking-navmesh), and the installed
        ///     com.unity.ai.navigation@2.0.10 <c>NavMeshSurface.CollectSources</c> never enumerates
        ///     <c>TerrainData.treeInstances</c> - a Terrain source carries the TerrainData and its world bounds only. The
        ///     third-party "better NavMesh bake" package exists precisely because stock baking ignores terrain trees and
        ///     has to instantiate them as real objects first. So tree instances and TreePrototype.navMeshLod cannot
        ///     change this bake and are excluded; if Unity ever starts rasterising them, the Terrain shape's source data
        ///     changes and this comment is where the decision is revisited.
        /// </remarks>
        private static SourceContentHash HashTerrainDataContent(TerrainData terrainData)
        {
            var hash = NavMeshTileFingerprintRules.Seed;

            var resolution = terrainData.heightmapResolution;
            hash = NavMeshTileFingerprintRules.FoldInt(hash, resolution);

            var size = terrainData.size;
            hash = NavMeshTileFingerprintRules.FoldFloat(hash, size.x);
            hash = NavMeshTileFingerprintRules.FoldFloat(hash, size.y);
            hash = NavMeshTileFingerprintRules.FoldFloat(hash, size.z);

            if (resolution > 0)
            {
                // THE FULL ARRAY, not a sample: the footprint is one read per terrain per PASS (the pass memoises it),
                // and a sampled hash is exactly how a changed hillside would go unnoticed.
                var heights = terrainData.GetHeights(0, 0, resolution, resolution);
                var rows = heights.GetLength(0);
                var columns = heights.GetLength(1);
                hash = NavMeshTileFingerprintRules.FoldInt(hash, rows);
                hash = NavMeshTileFingerprintRules.FoldInt(hash, columns);

                for (var row = 0; row < rows; row++)
                {
                    for (var column = 0; column < columns; column++)
                        hash = NavMeshTileFingerprintRules.FoldFloat(hash, heights[row, column]);
                }
            }

            var holesResolution = terrainData.holesResolution;
            hash = NavMeshTileFingerprintRules.FoldInt(hash, holesResolution);
            if (holesResolution > 0)
            {
                var holes = terrainData.GetHoles(0, 0, holesResolution, holesResolution);
                var rows = holes.GetLength(0);
                var columns = holes.GetLength(1);
                hash = NavMeshTileFingerprintRules.FoldInt(hash, rows);
                hash = NavMeshTileFingerprintRules.FoldInt(hash, columns);

                for (var row = 0; row < rows; row++)
                {
                    for (var column = 0; column < columns; column++)
                        hash = NavMeshTileFingerprintRules.FoldBool(hash, holes[row, column]);
                }
            }

            return new SourceContentHash(hash, false);
        }

        /// <summary>
        ///     Content hash of a Mesh: vertices and every submesh's indices when readable; a weak asset-dependency or
        ///     bounds hash when the mesh cannot be read.
        /// </summary>
        /// <remarks>
        ///     A mesh imported without Read/Write is by far the common case for fences and buildings, so the weak path
        ///     is not an exception path. <c>AssetDatabase.GetAssetDependencyHash</c> still changes when the model or its
        ///     import settings change; what it cannot see is a runtime modification of an unreadable mesh, which the
        ///     editor cannot observe either. Weak fingerprints are counted and printed so the coverage is visible.
        /// </remarks>
        private static SourceContentHash HashMeshContent(Mesh mesh)
        {
            var readable = mesh.isReadable;
            var hash = NavMeshTileFingerprintRules.FoldBool(NavMeshTileFingerprintRules.Seed, readable);

            if (readable)
            {
                var vertices = mesh.vertices;
                hash = NavMeshTileFingerprintRules.FoldInt(hash, vertices.Length);
                for (var i = 0; i < vertices.Length; i++)
                {
                    var vertex = vertices[i];
                    hash = NavMeshTileFingerprintRules.FoldFloat(hash, vertex.x);
                    hash = NavMeshTileFingerprintRules.FoldFloat(hash, vertex.y);
                    hash = NavMeshTileFingerprintRules.FoldFloat(hash, vertex.z);
                }

                var subMeshCount = mesh.subMeshCount;
                hash = NavMeshTileFingerprintRules.FoldInt(hash, subMeshCount);
                for (var subMesh = 0; subMesh < subMeshCount; subMesh++)
                {
                    // GetIndices is the per-submesh index buffer BuildNavMeshData rasterises. Triangles are the same
                    // data; indices keep it independent of the topology argument.
                    var indices = mesh.GetIndices(subMesh);
                    hash = NavMeshTileFingerprintRules.FoldInt(hash, indices.Length);
                    for (var i = 0; i < indices.Length; i++)
                        hash = NavMeshTileFingerprintRules.FoldInt(hash, indices[i]);
                }

                return new SourceContentHash(hash, false);
            }

            var assetPath = AssetDatabase.GetAssetPath(mesh);
            if (!string.IsNullOrEmpty(assetPath))
            {
                var dependency = AssetDatabase.GetAssetDependencyHash(assetPath);
                var text = dependency.ToString();
                for (var i = 0; i < text.Length; i++)
                    hash = NavMeshTileFingerprintRules.FoldInt(hash, text[i]);

                return new SourceContentHash(hash, true);
            }

            // A runtime-generated, unreadable mesh cannot be inspected at all. Count and bounds are the only observable
            // identity, and the source transform + shape are already folded separately.
            hash = NavMeshTileFingerprintRules.FoldInt(hash, mesh.vertexCount);
            hash = NavMeshTileFingerprintRules.FoldInt(hash, mesh.subMeshCount);
            var bounds = mesh.bounds;
            hash = NavMeshTileFingerprintRules.FoldFloat(hash, bounds.center.x);
            hash = NavMeshTileFingerprintRules.FoldFloat(hash, bounds.center.y);
            hash = NavMeshTileFingerprintRules.FoldFloat(hash, bounds.center.z);
            hash = NavMeshTileFingerprintRules.FoldFloat(hash, bounds.size.x);
            hash = NavMeshTileFingerprintRules.FoldFloat(hash, bounds.size.y);
            hash = NavMeshTileFingerprintRules.FoldFloat(hash, bounds.size.z);

            return new SourceContentHash(hash, true);
        }
    }
}
#endif
