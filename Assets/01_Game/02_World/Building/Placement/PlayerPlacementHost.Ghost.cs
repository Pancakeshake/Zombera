// Ghost instance, ghost material and green/red tint. Header: PlayerPlacementHost.cs.
using System;
using UnityEngine;
using UnityEngine.Rendering;
using Zombera.Building;

namespace Zombera.World.Placement
{
    public sealed partial class PlayerPlacementHost
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int SurfaceId = Shader.PropertyToID("_Surface");
        private static readonly int BlendId = Shader.PropertyToID("_Blend");
        private static readonly int ZWriteId = Shader.PropertyToID("_ZWrite");
        private static readonly int SrcBlendId = Shader.PropertyToID("_SrcBlend");
        private static readonly int DstBlendId = Shader.PropertyToID("_DstBlend");

        private GameObject _ghostInstance;
        private Renderer[] _ghostRenderers = Array.Empty<Renderer>();
        private Material _runtimeGhostMaterial;
        private MaterialPropertyBlock _propertyBlock;
        private bool _ghostUsesBaseColor;
        private bool _ghostUsesColor;
        private int _resolvedGhostLayer = -1;

        /// <summary>
        /// Resolves the ghost layer once: 6 Socket or 2 Ignore Raycast. Layer 7 is the NavMesh blocker that
        /// feeds the tile bake (StreamingNavMeshBlockerSources), so a ghost there would change the bake.
        /// </summary>
        private void RebuildGhostLayer()
        {
            if (_ghostLayer == StreamingNavMeshTileService.NavMeshBlockerLayer || _ghostLayer < 0 || _ghostLayer > 31)
            {
                if (!_loggedGhostLayerFixup)
                {
                    _loggedGhostLayerFixup = true;
                    Debug.LogWarning(
                        "[PlayerPlacementHost] Ghost layer " + _ghostLayer +
                        " is not allowed (7 is the NavMesh blocker). Falling back to 2 Ignore Raycast.", this);
                }

                _ghostLayer = 2;
            }

            _resolvedGhostLayer = _ghostLayer;
        }

        /// <summary>Instantiates the selected piece visual as the ghost and strips everything that can act.</summary>
        private void RebuildGhost()
        {
            DestroyGhost();
            if (_selectedDef == null)
            {
                return;
            }

            if (!_visuals.TryGet(_selectedDef.Id, out var prefab))
            {
                LogMissingVisualOnce();
                return;
            }

            _ghostInstance = Instantiate(prefab, _ghostRoot != null ? _ghostRoot : transform);
            _ghostInstance.name = prefab.name + "_PlacementGhost";
            _ghostInstance.transform.SetPositionAndRotation(_currentPose.Position.ToVector3(), Quaternion.identity);
            SetLayerRecursively(_ghostInstance, _resolvedGhostLayer);
            DisableGhostBehaviours(_ghostInstance);
            DisableGhostPhysics(_ghostInstance);

            _ghostRenderers = _ghostInstance.GetComponentsInChildren<Renderer>(true);
            var material = ResolveGhostMaterial();
            for (var i = 0; i < _ghostRenderers.Length; i++)
            {
                PrepareGhostRenderer(_ghostRenderers[i], material);
            }

            BuildCandidateSockets();
            ApplyGhostTint(false);
            _ghostInstance.SetActive(false);
        }

        private void DestroyGhost()
        {
            if (_ghostInstance != null)
            {
                Destroy(_ghostInstance);
                _ghostInstance = null;
            }

            _ghostRenderers = Array.Empty<Renderer>();
            _candidateSockets = null;
        }

        /// <summary>B3 seam: the bootstrap hands over the authored URP transparent ghost material.</summary>
        public void SetGhostMaterialAsset(Material material)
        {
            if (material != null)
            {
                _ghostMaterialAsset = material;
            }
        }

        /// <summary>Releases the runtime fallback material (the assigned asset is never ours to destroy).</summary>
        private void DestroyRuntimeGhostMaterial()
        {
            if (_runtimeGhostMaterial == null)
            {
                return;
            }

            Destroy(_runtimeGhostMaterial);
            _runtimeGhostMaterial = null;
        }

        private void LogMissingVisualOnce()
        {
            if (_loggedMissingVisual)
            {
                return;
            }

            _loggedMissingVisual = true;
            Debug.LogWarning(
                "[PlayerPlacementHost] No piece visual bound for '" + _selectedDef.Id +
                "'. Placement still validates and confirms, but no ghost is drawn. Add a row to _pieceVisuals.",
                this);
        }

        private static void DisableGhostBehaviours(GameObject root)
        {
            var behaviours = root.GetComponentsInChildren<Behaviour>(true);
            for (var i = 0; i < behaviours.Length; i++)
            {
                if (behaviours[i] != null)
                {
                    behaviours[i].enabled = false;
                }
            }
        }

        /// <summary>Colliders off (the thing that actually keeps a ghost harmless) and no falling rigidbody.</summary>
        private static void DisableGhostPhysics(GameObject root)
        {
            var colliders = root.GetComponentsInChildren<Collider>(true);
            for (var i = 0; i < colliders.Length; i++)
            {
                if (colliders[i] != null)
                {
                    colliders[i].enabled = false;
                }
            }

            var bodies = root.GetComponentsInChildren<Rigidbody>(true);
            for (var i = 0; i < bodies.Length; i++)
            {
                if (bodies[i] == null)
                {
                    continue;
                }

                bodies[i].useGravity = false;
                bodies[i].isKinematic = true;
            }
        }

        private void PrepareGhostRenderer(Renderer renderer, Material material)
        {
            if (renderer == null)
            {
                return;
            }

            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            if (material == null)
            {
                return;
            }

            var materials = renderer.sharedMaterials;
            if (materials.Length == 0)
            {
                renderer.sharedMaterial = material;
                return;
            }

            for (var i = 0; i < materials.Length; i++)
            {
                materials[i] = material;
            }

            renderer.sharedMaterials = materials;
        }

        /// <summary>
        /// Ghost material: the authored URP/Lit transparent asset when one is assigned, else a runtime
        /// fallback built once. The fallback logs once because B3 should ship the asset (Shader.Find is
        /// fragile in a build).
        /// </summary>
        private Material ResolveGhostMaterial()
        {
            if (_ghostMaterialAsset != null)
            {
                CacheTintProperties(_ghostMaterialAsset);
                return _ghostMaterialAsset;
            }

            if (_runtimeGhostMaterial != null)
            {
                return _runtimeGhostMaterial;
            }

            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
            {
                shader = Shader.Find("Standard");
            }

            if (shader == null)
            {
                Debug.LogWarning(
                    "[PlayerPlacementHost] No URP/Lit or Standard shader found; the ghost keeps its own materials.",
                    this);
                return null;
            }

            _runtimeGhostMaterial = new Material(shader) { name = "PlayerPlacementGhost_Runtime" };
            MakeTransparent(_runtimeGhostMaterial);
            CacheTintProperties(_runtimeGhostMaterial);
            Debug.LogWarning(
                "[PlayerPlacementHost] No ghost material asset assigned; using a runtime URP transparent " +
                "material. B3 should author one and assign _ghostMaterialAsset.", this);
            return _runtimeGhostMaterial;
        }

        private static void MakeTransparent(Material material)
        {
            material.SetFloat(SurfaceId, 1f);
            material.SetFloat(BlendId, 0f);
            material.SetFloat(ZWriteId, 0f);
            material.SetInt(SrcBlendId, (int)BlendMode.SrcAlpha);
            material.SetInt(DstBlendId, (int)BlendMode.OneMinusSrcAlpha);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.renderQueue = (int)RenderQueue.Transparent;
        }

        private void CacheTintProperties(Material material)
        {
            _ghostUsesBaseColor = material.HasProperty(BaseColorId);
            _ghostUsesColor = material.HasProperty(ColorId);
        }

        /// <summary>Green/red per renderer through a lazily created <see cref="MaterialPropertyBlock"/>.</summary>
        private void ApplyGhostTint(bool valid)
        {
            if (_ghostRenderers.Length == 0)
            {
                return;
            }

            // NOT a field initializer: a field-initialised MaterialPropertyBlock once aborted construction
            // of a scene component, so it is created on first use here.
            _propertyBlock ??= new MaterialPropertyBlock();
            var tint = valid ? _validTint : _invalidTint;

            for (var i = 0; i < _ghostRenderers.Length; i++)
            {
                var renderer = _ghostRenderers[i];
                if (renderer == null)
                {
                    continue;
                }

                _propertyBlock.Clear();
                if (_ghostUsesBaseColor)
                {
                    _propertyBlock.SetColor(BaseColorId, tint);
                }

                if (_ghostUsesColor)
                {
                    _propertyBlock.SetColor(ColorId, tint);
                }

                renderer.SetPropertyBlock(_propertyBlock);
            }
        }

        private void ApplyGhostPose(in PiecePose pose)
        {
            if (_ghostInstance == null)
            {
                return;
            }

            if (!_ghostInstance.activeSelf)
            {
                _ghostInstance.SetActive(true);
            }

            _ghostInstance.transform.SetPositionAndRotation(
                pose.Position.ToVector3(),
                Quaternion.Euler(0f, pose.YawDegrees, 0f));
        }

        private void HideGhost()
        {
            if (_ghostInstance != null && _ghostInstance.activeSelf)
            {
                _ghostInstance.SetActive(false);
            }

            ClearPose();
        }

        private static void SetLayerRecursively(GameObject root, int layer)
        {
            if (root == null || layer < 0)
            {
                return;
            }

            root.layer = layer;
            var transform = root.transform;
            for (var i = 0; i < transform.childCount; i++)
            {
                SetLayerRecursively(transform.GetChild(i).gameObject, layer);
            }
        }
    }
}
