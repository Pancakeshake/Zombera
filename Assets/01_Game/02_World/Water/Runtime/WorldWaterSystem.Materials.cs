using UnityEngine;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// Material ownership and re-binding for generated water hosts.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY BINDING IS NOT A BUILD-ONLY CONCERN. <see cref="WaterMaterialSet" /> builds its three materials at
    ///     runtime with <c>HideFlags.HideAndDontSave</c>, so they are never serialized, and
    ///     <see cref="ClearAll" /> destroys them on every teardown. The generated hosts, by contrast, ARE saved -
    ///     the world scene ships <c>OceanRing_*</c>, <c>Lake_*</c> and <c>River_*</c> objects with a live
    ///     <c>MeshFilter</c> and a NULL material. Reopening the scene or reloading the domain therefore leaves
    ///     every host without a material, and Unity draws them with its error shader: flat magenta water.
    ///     </para>
    ///     <para>
    ///     WHY IT CANNOT LIVE IN THE BUILD PATH. Assigning the material inside the mesh materializer only covers
    ///     hosts as they are CREATED. A host that already exists is reused on the fingerprint path and never
    ///     re-enters the materializer - and in the shipped configuration the world is built by the editor pipeline
    ///     and merely LOADED at runtime, so the water build stages never run at all. Repair therefore has to
    ///     enumerate the scene, not the reconciler's bookkeeping, and has to run from a lifecycle hook.
    ///     </para>
    /// </remarks>
    public sealed partial class WorldWaterSystem
    {
        /// <summary>
        ///     Re-assigns the family material to any generated host that lost it, and returns how many were
        ///     repaired.
        /// </summary>
        /// <remarks>
        ///     Deliberately narrow: a renderer that already carries a material is left completely alone, so a
        ///     material assigned on purpose is never clobbered and the pass is a cheap no-op once the scene is
        ///     healthy.
        /// </remarks>
        private int EnsureHostMaterials()
        {
            if (!TryEnsureMaterialsForRepair()) return 0;

            var repaired = RepairMaterialsOnTrackedBodies();
            repaired += RepairMaterialsInGeneratedFolders();

            if (repaired > 0)
                Debug.Log(
                    "[WorldWater] Re-bound the water material on " + repaired + " host(s) whose material was lost " +
                    "(runtime water materials are not serialized, so saved water content reloads without one).",
                    this);

            return repaired;
        }

        /// <summary>
        ///     Establishes the runtime materials if this component has a profile but has not been bound yet.
        /// </summary>
        /// <remarks>
        ///     Repair runs from a lifecycle hook, which can precede the pipeline's <c>BindProfile</c>. Building the
        ///     set here is safe because it is a pure function of the profile - the same reason the set exists at all
        ///     - and it keeps a loaded world's appearance from depending on a generation stage running.
        /// </remarks>
        private bool TryEnsureMaterialsForRepair()
        {
            if (_materials == null)
            {
                if (_waterProfile == null) return false;
                BindProfile(_waterProfile, _hydrologyProfile);
            }

            // Without the owned shader there is no water look to restore, and the fallback would silently replace
            // every material the scene already carries. Leave the content as authored rather than making it worse.
            return _materials != null && _materials.UsesOwnedShader;
        }

        /// <summary>
        ///     Re-binds lost water materials for an editor session, where no runtime lifecycle hook can run.
        /// </summary>
        /// <remarks>
        ///     Exists so <c>WorldWaterSystemEditorRepair</c> can drive the same narrow repair the play session uses,
        ///     without duplicating the folder walk. Deliberately not public API for gameplay: it only forwards to
        ///     <see cref="EnsureHostMaterials" />, which is already idempotent and leaves live materials untouched.
        /// </remarks>
        internal int RepairHostMaterialsInEditor() => EnsureHostMaterials();

        private int RepairMaterialsOnTrackedBodies()
        {
            var repaired = 0;

            for (var i = 0; i < _bodies.Count; i++)
            {
                var body = _bodies[i];
                if (body == null) continue;

                if (TryAssignFamilyMaterial(body.MeshHost, body.Kind))
                    repaired++;
            }

            return repaired;
        }

        /// <summary>
        ///     Walks the generated folders and repairs every host found there.
        /// </summary>
        /// <remarks>
        ///     The folder name is what identifies the family, because these hosts exist precisely when the
        ///     reconciler is NOT tracking them - so there is no body to ask. Names come from the same fields the
        ///     builders parent under, so the two cannot drift.
        /// </remarks>
        private int RepairMaterialsInGeneratedFolders()
        {
            var parent = ResolveWaterRoot();
            if (parent == null) return 0;

            var repaired = 0;

            for (var i = 0; i < parent.childCount; i++)
            {
                var folder = parent.GetChild(i);
                if (folder == null) continue;

                var kind = ResolveKindForFolderName(folder.name);
                if (!kind.HasValue) continue;

                var renderers = folder.GetComponentsInChildren<MeshRenderer>(true);
                for (var r = 0; r < renderers.Length; r++)
                {
                    if (TryAssignFamilyMaterial(renderers[r], kind.Value))
                        repaired++;
                }
            }

            return repaired;
        }

        private WaterBodyKind? ResolveKindForFolderName(string folderName)
        {
            if (folderName == _oceanFolderName) return WaterBodyKind.Ocean;
            if (folderName == _lakeFolderName) return WaterBodyKind.Lake;
            if (folderName == _riverFolderName) return WaterBodyKind.River;
            return null;
        }

        private bool TryAssignFamilyMaterial(GameObject host, WaterBodyKind kind)
        {
            if (host == null) return false;

            var renderer = host.GetComponent<MeshRenderer>();
            return TryAssignFamilyMaterial(renderer, kind);
        }

        private bool TryAssignFamilyMaterial(MeshRenderer renderer, WaterBodyKind kind)
        {
            if (renderer == null || renderer.sharedMaterial != null) return false;

            var material = ResolveFamilyMaterial(kind);
            if (material == null) return false;

            renderer.sharedMaterial = material;
            return true;
        }

        private Material ResolveFamilyMaterial(WaterBodyKind kind)
        {
            return kind switch
            {
                WaterBodyKind.Ocean => _materials.OceanMaterial,
                WaterBodyKind.Lake => _materials.LakeMaterial,
                _ => _materials.RiverMaterial
            };
        }
    }
}
