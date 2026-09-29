#if UNITY_EDITOR
// TerrainTreeColliderSanitizer.cs
// One rule, in one place: a Terrain TREE PROTOTYPE prefab must not carry a MeshCollider.
//
// WHY. Unity builds a physics collider per tree INSTANCE from the tree PROTOTYPE's prefab, and the only types
// it can build are box, capsule and sphere. The check is visible in Unity.dll's string table for
// unity\unity\Modules\TerrainPhysics\TerrainCollider.cpp:
//
//     colliderType == TypeOf<BoxCollider>() || TypeOf<CapsuleCollider>() || TypeOf<SphereCollider>()
//     "TerrainCollider: %s is not supported on terrain at the moment."
//
// A MeshCollider draws that warning once per prototype per terrain - measured 1107 lines per world load
// (9 prototypes x 123 terrains), which buries everything else in the console and in the log file.
//
// WHY IT IS NOT ENOUGH TO FIX ONE GENERATOR. Two tools produce tree prototype prefabs and they do NOT share a
// base: FixTerrainTreeSoftOcclusionWarning builds the base TerrainLod prefabs as variants of the Nature
// variants, while TerrainTreeSizeVariantTool loads those prefabs' CONTENTS and re-saves them, which COLLAPSES
// the intermediate variant so the size classes inherit the MeshCollider straight from the third-party model
// prefab. Stripping in only one of them leaves the other half of the prototypes still warning. Both call here.
//
// WHY STRIPPING IS BEHAVIOUR-NEUTRAL. Unity REFUSES the MeshCollider, so today a terrain tree gets no collider
// at all - the warning is the sound of a collider that is never built. Removing an unsupported component cannot
// remove collision that exists. If solid trees are ever wanted, add a CapsuleCollider (supported) rather than
// restoring the MeshCollider.

using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Strips collider types that a Terrain tree prototype cannot use.</summary>
    /// <remarks>
    ///     PUBLIC, not internal, and that is deliberate: the two generators that need it live in DIFFERENT
    ///     assemblies. CityPipeline/ is compiled into Zombera.World.City.Editor by its own asmdef, while
    ///     Assets/Editor/FixTerrainTreeSoftOcclusionWarning.cs sits in the predefined Assembly-CSharp-Editor.
    ///     An internal helper is invisible across that boundary and fails with CS0122.
    /// </remarks>
    public static class TerrainTreeColliderSanitizer
    {
        /// <summary>
        ///     Destroys every MeshCollider under <paramref name="root"/> and returns how many were removed.
        /// </summary>
        /// <remarks>
        ///     Searches CHILDREN, not just the root, and that is the whole subtlety. The third-party tree models add
        ///     their MeshCollider to a stripped CHILD GameObject (SM_Tree_A.prefab does this), so a root-only
        ///     <c>GetComponent&lt;MeshCollider&gt;()</c> finds nothing, reports success, and changes nothing.
        /// </remarks>
        public static int StripUnsupportedColliders(GameObject root)
        {
            if (root == null) return 0;

            var meshColliders = root.GetComponentsInChildren<MeshCollider>(true);
            for (var i = 0; i < meshColliders.Length; i++)
            {
                if (meshColliders[i] == null) continue;
                Object.DestroyImmediate(meshColliders[i], true);
            }

            return meshColliders.Length;
        }
    }
}
#endif
